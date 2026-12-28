using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The endgame (PORTING-POE2.md wave 105, <see cref="Poe2Endgame"/>; only with Game_POE2_ENDGAME=1): the way to the hub,
/// a waystone run into a node's map, and the map's objective completing the node.
/// <para>The client's own Atlas panel is not driven. Its nodes are named by Locations (PORTING-POE2.md, "The Atlas panel's
/// Locations"), which the server's layout does not share, and most of them get their map from seeds the server would have
/// to send. So a node picked on the panel (<see cref="InstanceAtlasPoe2.TraverseId"/>) names no server node: it is
/// answered with a chat line and never opens a map or takes a waystone. The server's side is driven by chat commands:</para>
/// <list type="bullet">
/// <item><c>/atlas</c>: the Atlas's state, the nodes a waystone can run, the open map;</item>
/// <item><c>/atlas hub</c>: to The Ziggurat Refuge (once the campaign opened it, <see cref="Poe2Endgame.UnlockFlags"/>);</item>
/// <item><c>/atlas run N</c> (in the hub): the first waystone of the main inventory opens node N's map;</item>
/// <item><c>/atlas enter</c> (in the hub): into the open map again.</item>
/// </list>
/// A World panel pin of the hub (C→S 0x5b with its HASH16) travels there too, as the endgame's town button would.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the endgame's commands and travel work (Game_POE2_ENDGAME=1).</summary>
    public bool EndgameOn { get; init; }

    /// <summary>The key of the character's Atlas and open map: its id, which the Gateway gives (<see cref="Poe2Endgame.StateOf"/>).</summary>
    public string? EndgameCharacter { get; init; }

    /// <summary>The waystone run of the map this session serves (null outside a map run): its drops get the run's item
    /// quantity and rarity.</summary>
    public Poe2Waystones.MapRun? MapRun { get; init; }

    /// <summary>The seed of that run's map (<see cref="Poe2Endgame.OpenMap"/>), which names the run; 0 outside a map run.</summary>
    public uint MapSeed { get; init; }

    /// <summary>What a variety's own mods add to its kill (MonsterMapBossT1 to T3, on some of the map bosses).</summary>
    public Func<string, Poe2BossesLate.Rewards?> BossRewards { get; init; } = BossScripts.RewardsOf;

    // A killed boss's own waystone chance and experience, in a waystone's map only (ours: the table does not say which of its two
    // lists of mods they come from, Special_Mods or Endgame_Mods, and two of these bosses stand in trials of the campaign). A
    // fight of several forms gives them with its last. Their item quantity and rarity are not applied here.
    private Poe2BossesLate.Rewards? MapBossRewards(int monster) =>
        MapRun is not null && BossRewards(_monsters[monster].VarietyId) is { } rewards
        && ScriptFor(_monsters[monster].VarietyId)?.NextVariety is null ? rewards : null;

    /// <summary>Roll the actual encounter before any portal or inventory changes. Null in standalone simulations.</summary>
    public Func<Poe2Endgame.OpenMap, Poe2MapEncounter?>? PrepareMap { get; init; }

    /// <summary>Confirm the inventory debit before publishing a map. Standalone sessions use the ordinary item callback.</summary>
    public Func<IReadOnlyList<SavedItem>, bool>? CommitWaystone { get; init; }

    /// <summary>Called with the character's Atlas to save after a node is completed.</summary>
    public Action<SavedAtlasPoe2>? OnAtlas { get; init; }

    /// <summary>Called with the Atlas when a waystone was spent on a map or given back: the item save that follows at once takes
    /// it along, in one write, so that neither is kept without the other.</summary>
    public Action<SavedAtlasPoe2>? OnAtlasWithItems { get; init; }

    private void SaveAtlas(Action<SavedAtlasPoe2>? to)
    {
        if (EndgameCharacter is { } who && Poe2Endgame.Save(who) is { } atlas) to?.Invoke(atlas);
    }

    /// <summary>Endgame lines for the Gateway's log.</summary>
    public Action<string>? EndgameLog { get; set; }

    /// <summary>The map the player is leaving for through a portal (a new instance when its Instance is 0), set with the
    /// change area; null otherwise.</summary>
    public Poe2Endgame.OpenMap? EnteringMap { get; private set; }

    /// <summary>Whether the server can make a map's level, with its boss, at a seed (<see cref="Poe2Endgame.PickSeed"/>), asked off
    /// the session's lock; null: not asked.</summary>
    public Func<string, uint, bool>? MapGenerates { get; init; }

    /// <summary>Whether an area has anything to defeat on this server (a boss or packs); null: not asked. Without, its
    /// node could never be completed, and the waystone is kept.</summary>
    public Func<string, bool>? MapHasEnemies { get; init; }

    /// <summary>What completes the map. <see cref="MapBoss"/>: the area's bosses (KeywordPopups row 392: "To complete a Map,
    /// defeat the Boss."). <see cref="AllMonsters"/>: a hideout's (<see cref="Poe2Atlas.HideoutObjective"/>).
    /// <see cref="RareMonsters"/>: ours, for the other areas the game lists no boss for: their own objectives
    /// (EndgameMaps ObjectiveDescription: runed megaliths, a commander, …) are not served, and without a stand-in the node
    /// could never be completed.</summary>
    public enum MapObjective { None, MapBoss, AllMonsters, RareMonsters }

    private MapObjective _objective;
    private HashSet<int> _objectiveLeft = [];
    private bool _objectiveSet;

    private IReadOnlyList<byte[]>? HandleEndgame(ReadOnlySpan<byte> message)
    {
        if (EndgameOn && InstanceAtlasPoe2.ReadTraverse(message) is { } location) return RefuseAtlasPin(location);
        if (!EndgameOn || InstanceShopPoe2.ReadChat(message) is not { } text) return null;
        string t = text.Trim();
        if (!t.StartsWith("/atlas", StringComparison.OrdinalIgnoreCase) || (t.Length > 6 && !char.IsWhiteSpace(t[6]))) return null;
        var args = t[6..].Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return (args.FirstOrDefault()?.ToLowerInvariant()) switch
        {
            null => AtlasSummary(),
            "hub" => [.. ToHub()],
            "run" when args.Length > 1 && int.TryParse(args[1], out int node) => RunNode(node),
            "enter" => EnterOpenMap(),
            _ => [Say("/atlas: show the Atlas; /atlas hub; /atlas run <node> (a waystone in the inventory); /atlas enter")],
        };
    }

    // The Traverse button of the client's own Atlas. Nothing tells which of the server's nodes is meant, whatever numbers
    // the Location has, so it must not reach RunNode: a guess would spend the waystone on another map.
    private IReadOnlyList<byte[]> RefuseAtlasPin(InstanceAtlasPoe2.Location location)
    {
        EndgameLog?.Invoke($"Atlas panel: Location ({location.X}, {location.Y}) picked, not linked to a node of the server's Atlas");
        return [Say("This Atlas node is not linked to the server's Atlas: no map was opened and no waystone used. See /atlas.")];
    }

    private static byte[] Say(string line) => InstanceShopPoe2.ChatLine(line);

    private IReadOnlyList<byte[]> AtlasSummary()
    {
        if (EndgameCharacter is not { } who || Poe2Endgame.StateOf(who) is not { } state) return [Say("The Atlas is not loaded.")];
        var lines = new List<byte[]>
        {
            Say($"Atlas (seed {state.Seed}): {state.Completed.Count - 1} maps completed, {state.Runnable.Count} to run" +
                (Poe2Endgame.Unlocked(_questFlags) ? "" : "; the hub opens once the campaign is done")),
        };
        foreach (var n in state.Runnable.OrderBy(n => Poe2Atlas.Distance(n.Q, n.R, 0, 0)).ThenBy(n => n.Id).Take(12))
            lines.Add(Say($"  node {n.Id}: {n.Area} ({n.Biome}, {Poe2Atlas.Distance(n.Q, n.R, 0, 0)} from the hub)"));
        if (Poe2Endgame.OpenOf(who) is { } open)
            lines.Add(Say($"Open map: node {open.Node} {open.Area}, {open.Run.Describe()}" +
                          (open.Completed ? ", completed" : "")));
        return lines;
    }

    // To the hub: the change area, arriving by its waypoint.
    private IEnumerable<byte[]> ToHub()
    {
        if (LeavingTo is not null) yield break;
        if (Poe2Endgame.Hub is not { } hub) { yield return Say("The endgame is not served."); yield break; }
        if (!Poe2Endgame.Unlocked(_questFlags)) { yield return Say("The Ziggurat Refuge opens once the campaign is done."); yield break; }
        if (_area?.Hash == hub.Hash) { yield return Say("You are in The Ziggurat Refuge."); yield break; }
        (LeavingTo, LeavingAtWaypoint) = (hub.Hash, true);
        EndgameLog?.Invoke($"to the hub {hub.Id}");
        yield return InstanceProtocolPoe2.ChangeArea(hub.Hash);
    }

    // Doryani's "Travel to Utzaal": the option has no line of its own, so it ends the dialogue and leaves at once. The exit
    // its script uses is not created; the player arrives by the hub's waypoint, as from the World panel.
    private bool TravelsToHub(NpcTalk talk) =>
        EndgameOn && Poe2QuestTriggers.UsesEndgameTransition(talk.Script) && Poe2Endgame.Hub is not null && Poe2Endgame.Unlocked(_questFlags);

    // C→S 0x5b of the hub's pin: the endgame's town button.
    private IReadOnlyList<byte[]>? EndgameTravel(InstanceWaypointsPoe2.Travel travel) =>
        EndgameOn && Poe2Endgame.IsHub(travel.AreaHash16) && Poe2Endgame.Unlocked(_questFlags) ? [.. ToHub()] : null;

    private IReadOnlyList<byte[]> RunNode(int node)
    {
        if (EndgameCharacter is not { } who) return [];
        if (LeavingTo is not null) return [];
        if (_opening is not null) return [Say("A map is being made already.")];
        if (_area is null || !Poe2Endgame.IsHub(_area.Hash)) return [Say("Waystones are run from the map device in The Ziggurat Refuge (/atlas hub).")];
        var waystone = _mainInventory.Items.FirstOrDefault(e => _itemTypesByHash.TryGetValue(e.Item.TypeHash, out var t) && t.WaystoneTier is not null);
        if (waystone is null) return [Say("Put a waystone in your inventory first.")];
        if (Poe2Endgame.StateOf(who)?.Layout.At(node) is { } target && MapHasEnemies?.Invoke(target.Area) == false)
            return [Say($"Cannot run node {node}: this server has nothing to defeat in {target.Area} yet, so it could not be completed.")];
        if (MapGenerates is not { } generates || Poe2Endgame.WhyNot(who, node) is not null) return OpenNode(who, node, waystone);
        // The level is made aside: the session's frames go on, and OpeningTick opens the map.
        _opening = (node, waystone.Id, Task.Run(() => Poe2Endgame.PickSeed(who, node, generates)));
        return [Say($"Node {node}: its map is being made ...")];
    }

    // The map being made for a waystone: its node, the waystone's item id and the seed to come (0: none can be made). A player
    // who leaves the hub meanwhile has spent nothing.
    private (int Node, uint Waystone, Task<uint> Seed)? _opening;

    private IReadOnlyList<byte[]> OpeningTick()
    {
        if (_opening is not { } opening || !opening.Seed.IsCompleted || EndgameCharacter is not { } who) return [];
        _opening = null;
        if (opening.Seed.Exception?.InnerException is { } fault)
        {
            EndgameLog?.Invoke($"node {opening.Node} not opened ({fault.GetType().Name}: {fault.Message})");
            return [Say($"Cannot run node {opening.Node}: its map could not be made.")];
        }
        return _mainInventory.Items.FirstOrDefault(e => e.Id == opening.Waystone) is { } waystone
            ? OpenNode(who, opening.Node, waystone, opening.Seed.Result)
            : [Say($"Cannot run node {opening.Node}: its waystone is no longer in your inventory.")];
    }

    private IReadOnlyList<byte[]> OpenNode(string who, int node, Poe2Inventory.Entry waystone, uint? seed = null)
    {
        int tier = _itemTypesByHash[waystone.Item.TypeHash].WaystoneTier!.Value;
        var run = Poe2Waystones.Run(tier, Poe2Waystones.StatsOf(waystone.Item.Mods, _modTable), Poe2Endgame.Tiers);
        bool unconfirmed = false;
        bool Pay(Poe2Endgame.OpenMap opening)
        {
            if (CommitWaystone is null) return true;
            // Preview Take without changing the live grid, ids, revision or overflow on a rejected write.
            var rest = _mainInventory.Items.Where(e => e.Id != waystone.Id);
            if (waystone.Item.StackSize > 1)
                rest = rest.Append(waystone with { Item = waystone.Item with { StackSize = (ushort)(waystone.Item.StackSize - 1) } });
            // The map goes out with the items: a lost write or a restart keeps both the waystone and the map or neither.
            if (Poe2Endgame.Save(who, opening) is { } atlas) OnAtlasWithItems?.Invoke(atlas);
            unconfirmed = !CommitWaystone(SaveItems(rest));
            return !unconfirmed;
        }
        var (map, why) = Poe2Endgame.Activate(who, node, run, PrepareMap, Pay,
            waystone: Saved(_mainInventory.InventoryId, waystone with { Item = waystone.Item with { StackSize = 1 } }), seed: seed);
        if (unconfirmed) return [Say("Waystone save unconfirmed. Reconnect to check your inventory.")];
        if (map is null) return [Say($"Cannot run node {node}: {why}. You kept your waystone. Try again.")];
        var sent = new List<byte[]>();
        if (_mainInventory.Take(waystone.Id) is { } taken) sent.Add(taken);
        CloseRunPortal();
        if (CommitWaystone is null)
        {
            SaveAtlas(OnAtlasWithItems);
            ItemsChanged();
        }
        else if (measure is not null) MeasureLoadout();
        EndgameLog?.Invoke($"node {node} {map.Area} opened: {run.Describe()}");
        sent.Add(Say($"Node {node}: {map.Area} opened ({run.Describe()})."));
        sent.AddRange(EnterOpenMap(map.Run));
        return sent;
    }

    // The town portal of the run that was open closes with it: ours, the client does not say what becomes of it.
    private void CloseRunPortal()
    {
        if (Poe2TownPortals.Of(PortalKey) is { FromMap: not null } portal) Poe2TownPortals.Close(PortalKey, portal);
    }

    private IReadOnlyList<byte[]> EnterOpenMap(Poe2Waystones.MapRun? expected = null)
    {
        if (EndgameCharacter is not { } who || LeavingTo is not null) return [];
        if (_area is null || !Poe2Endgame.IsHub(_area.Hash)) return [Say("The map's portals are in The Ziggurat Refuge.")];
        if (Poe2Endgame.TakePortal(who, expected) is not { } map) return [Say("No map is open.")];
        (LeavingTo, LeavingAtWaypoint, EnteringMap) = (map.Hash, false, map);
        EndgameLog?.Invoke($"through a portal into {map.Area} ({(map.Instance == 0 ? $"new instance, seed {map.Seed}" : $"instance {map.Instance}")})");
        return [InstanceProtocolPoe2.ChangeArea(map.Hash)];
    }

    // The map's objective, set on the first kill: the area's bosses, every placed one (none when they are missing: that is
    // a fault of ours, which no other kill makes good), a fight of several forms by its last (Count Geonor hides, his wolf
    // dies); in an area the game lists no boss for, all monsters or the rares.
    private void SetObjective()
    {
        _objectiveSet = true;
        if (MapRun is null || _area is null || Poe2Endgame.Rules is not { } rules) return;
        (_objective, _objectiveLeft) = FindObjective(_area.Id);
        EndgameLog?.Invoke(_objective == MapObjective.None
            ? $"{_area.Id}: {(rules.BossesOf(_area.Id).Count > 0 ? "its map boss is not placed" : "no map boss and no rare monster")}, the node cannot be completed here" +
              (rules.ObjectiveOf(_area.Id) is { } game ? $" (the game's objective: {game})" : "")
            : $"{_area.Id}: objective {_objective}, {_objectiveLeft.Count} to defeat");
    }

    private (MapObjective Objective, HashSet<int> Left) FindObjective(string area) =>
        Poe2MapEncounter.ObjectiveFor(area, _monsters, i => _dormant[i], _respawned.Contains, _monsters.Count);

    // On entering a map nothing can complete (its boss has no place, or an area without a boss rolled no rare monster): the
    // waystone goes back where it was, the map closes and the player returns to the hub. Ours: the game has no such map.
    private IReadOnlyList<byte[]> GiveMapBack()
    {
        if (EndgameCharacter is not { } who || MapRun is null || _area is null || Poe2Endgame.Rules is null
            || FindObjective(_area.Id).Objective != MapObjective.None
            || Poe2Endgame.GiveBack(who, MapSeed) is not { } waystone) return [];
        var sent = new List<byte[]>();
        if (_itemTypesByHash.GetValueOrDefault(waystone.TypeHash) is { } type && Restored(type, waystone) is var item
            && (_mainInventory.Restore(item, type.Width, type.Height, waystone.X, waystone.Y)
                ?? _mainInventory.Add(item, type.Width, type.Height, type.MaxStack)) is { } back) sent.Add(back);
        else _itemOverflow.Add(waystone);   // no room: the next entry tries again
        CloseRunPortal();
        SaveAtlas(OnAtlasWithItems);
        ItemsChanged();
        EndgameLog?.Invoke($"{_area.Id} has nothing that completes it: the waystone goes back, the map closes");
        sent.Add(Say($"{_area.Id} has nothing on this server that completes it: your waystone is back, and the map is closed."));
        sent.AddRange(ToHub());
        return sent;
    }

    // Whether the i-th monster is one of those an objective without a boss asks for.
    private bool CountsFor(MapObjective objective, int i) => Poe2MapEncounter.Counts(objective, _monsters[i]);

    // Resurrect at Checkpoint brought the i-th monster back: it is to be defeated again, as after leaving and coming back
    // ("Area progress will be reset", ClientStrings 7573; that a map's objective is meant too is inferred).
    private void ObjectiveRespawned(int i) { if (CountsFor(_objective, i)) _objectiveLeft.Add(i); }

    /// <summary>The map's objective (after the first kill; None outside a map run).</summary>
    public MapObjective Objective { get { lock (_lock) { if (!_objectiveSet) SetObjective(); return _objective; } } }

    // A monster died: when it was the objective's last, the node is completed and its neighbours revealed.
    private IEnumerable<byte[]> MapObjectiveKill(int i)
    {
        if (MapRun is null || EndgameCharacter is not { } who) yield break;
        if (!_objectiveSet) SetObjective();
        if (_objective == MapObjective.None || !_objectiveLeft.Remove(i) || _objectiveLeft.Count > 0) yield break;
        var open = Poe2Endgame.OpenOf(who);
        if (Poe2Endgame.Complete(who, MapRun) is not { } revealed) yield break;
        EndgameLog?.Invoke($"map objective done: node {open?.Node} completed, revealed {string.Join(", ", revealed)}");
        SaveAtlas(OnAtlas);
        yield return Say(_objective switch
        {
            MapObjective.MapBoss => "Map Boss Defeated: the map is complete.",
            MapObjective.AllMonsters => "All monsters defeated: the map is complete.",
            _ => "All Rare Monsters Defeated: the map is complete.",
        });
        if (revealed.Count > 0) yield return Say($"Revealed on the Atlas: nodes {string.Join(", ", revealed)}.");
    }
}
