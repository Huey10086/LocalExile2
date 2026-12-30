using System.Buffers.Binary;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Wave 102, Act 1 quest interactions:
/// <list type="bullet">
/// <item>The quest objects' uses and the proximity triggers (<see cref="Poe2QuestObjects"/>; the Gateway places them only
/// with Game_POE2_QUEST_OBJECTS=1, and gives <see cref="QuestTriggers"/> with it or Game_POE2_QUEST_KILLS=1).</item>
/// <item>The quest reward window (<see cref="RewardWindow"/>; the Gateway's default since 2026-12-01,
/// Game_POE2_REWARD_WINDOW=0 turns it off): every offer that is not the direct hand-over of one quest item (Renly's
/// single gem, TheOutcast's three charms) opens S→C 0xa8 on a manager-1 inventory of the choices. The client picks
/// one with 0xa9 (1.0's wire 0xb6) or 0xad. Off: the first item is given (wave 97).</item>
/// <item>An NPCTalk script's SendOpenScreen (<see cref="OpenScreens"/>, Game_POE2_OPEN_SCREENS=1): S→C 0x98 with the
/// screen's kind (<see cref="Poe2Screens"/>): the Hooded One's respec opens the passive tree with 1, Finn's currency
/// exchange its window.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Offers of several items open the reward window (S→C 0xa8) instead of giving the first.</summary>
    public bool RewardWindow { get; init; }

    /// <summary>NPCTalk scripts' SendOpenScreen opens the named screen (S→C 0x98).</summary>
    public bool OpenScreens { get; init; }

    /// <summary>The quest objects are served (Game_POE2_QUEST_OBJECTS=1): Renly's option 24 then also takes the tools the
    /// Blacksmith's Chest gave (<see cref="DeliverBenchTools"/>, wave 106's hand-in), even without the benches.</summary>
    public bool QuestObjectsOn { get; init; }

    /// <summary>The area's proximity triggers (the memorial gate, the skipped bosses' spots).</summary>
    public IReadOnlyList<Poe2QuestObjects.Trigger> QuestTriggers { get; init; } = [];

    private readonly HashSet<int> _firedTriggers = [];

    // ---- The quest objects ------------------------------------------------------------------------------------------

    // A click on a quest object, once the player is in reach: an obelisk opens and drops its rune, a stake or the summon
    // point sets its flags.
    internal IEnumerable<byte[]> UseQuestObject(int i, double now)
    {
        var o = _objects[i];
        if (CanDetonate(i))
        {
            foreach (var m in Detonate(i, now)) yield return m;
            yield break;
        }
        if (Poe2BloodBasin.IsBasin(o.TypePath))
        {
            foreach (var m in UseBloodBasin(now)) yield return m;
            yield break;
        }
        if (string.Equals(o.TypePath, Poe2QuestObjects.Obelisk, StringComparison.OrdinalIgnoreCase))
        {
            int k = Poe2QuestObjects.NextRune(HadQuestItem);
            if (o.TransitionState == 2 || k < 0 || i == _guardedObelisk || ObeliskFightsAt(i) || ObeliskWaits(i)) yield break;
            if (RustKingOf(i) is var king and >= 0)
            {
                (_guardedObelisk, _guardingKing) = (i, king);
                _objects[i] = Poe2QuestObjects.ObeliskGuarded(o);
                // In place: created again it would not play "activate" and not glow (on_state_activate_1 only comes with a change); it glows until he is dead.
                foreach (var m in InPlaceUpdates(i, o, _objects[i])) yield return m;
                foreach (var m in SetQuestFlags([Poe2QuestObjects.ObeliskFlags[k], Poe2QuestTriggers.RunesSeen])) yield return m;
                foreach (var m in WakeDormant(king, (_monsters[king].Object.GridX, _monsters[king].Object.GridY), now)) yield return m;
                yield break;
            }
            foreach (var m in StartObeliskFight(i, k, now) ?? OpenObelisk(i, k)) yield return m;
            yield break;
        }
        if (Poe2QuestObjects.Summons.GetValueOrDefault(o.TypePath) is { } summon)
        {
            // A summon point ("Summon Finn", "Summon Una"): it goes (activated 1, its StateMachine update 0x2f9 runs
            // on_state_activated_1, the portal), its ally is created at its cell coming out of the portal (state 0),
            // shown at the clip's end (state 1, SummonTick), and the point's flag (if any) is set.
            int ally = Poe2QuestObjects.AllyOf(_objects, i);
            if (!Poe2QuestObjects.CanSummon(o, _questFlags) || ally < 0 || !_objects[ally].AwaitsSummon) yield break;
            (_objects[i], _objects[ally]) = Poe2QuestObjects.Summoned(o, _objects[ally].ForFlags(_questFlags), emerging: true);
            if (_objects[i].ComponentIndex("StateMachine") is >= 0 and var component)
                yield return InstanceProgressionPoe2.ComponentUpdate(ServerObjectId(i), (byte)component, _objects[i].StateMachineData());
            if (_objects[ally].Present(_questFlags))
            {
                yield return InstanceProtocolPoe2.CreateObject(ServerObjectId(ally), InstanceEntities.ObjectTypeHash(_objects[ally].CreationPath), _objects[ally].Blob());
                if (summon.EmergeMs > 0) _emerging.Add((ally, summon.State, now + summon.EmergeMs / 1000.0));
            }
            if (summon.Flag is { } flag) foreach (var m in SetQuestFlags([flag])) yield return m;
            yield break;
        }
        if (string.Equals(o.TypePath, Poe2QuestObjects.BallistaLever, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var m in PullBallistaLever(i, now)) yield return m;
            yield break;
        }
        if (Poe2SwitchDoors.Of(o.TypePath) is { } pair)
        {
            foreach (var m in UseSwitch(i, pair)) yield return m;
            yield break;
        }
        if (Poe2ScriptedWays.Openables.GetValueOrDefault(o.TypePath) is { } state)
        {
            if (o.State(state) != 0) yield break;
            _objects[i] = o.WithState(state, 1);
            foreach (var m in InPlaceUpdates(i, o, _objects[i])) yield return m;
            foreach (var m in OpenWays(o.TypePath)) yield return m;
            yield break;
        }
        if (Poe2QuestObjects.Uses.GetValueOrDefault(o.TypePath) is not { } use
            || !use.Requires.All(_questFlags.Contains) || use.Excludes.Any(_questFlags.Contains)) yield break;
        if (use.Drop is not null && !LaterActsQuests) yield break;   // "Ignite the Goddess" (Poe2LaterQuests.GoddessBurn): only with the later acts
        // The Cradle's sarcophagus: spawned 1 first, whose event plays the entrance; the flag's 2 shows the icons.
        if (string.Equals(o.TypePath, Poe2QuestObjects.CradleSarcophagus, StringComparison.OrdinalIgnoreCase))
            for (int k = 0; k < _objects.Length; k++)
                if (_objects[k].TypePath is Poe2QuestObjects.InnocenceCradle or Poe2QuestObjects.HoodedMentorCradle && _objects[k].State("spawned") == 0)
                {
                    var before = _objects[k];
                    _objects[k] = before.WithState("spawned", 1);
                    foreach (var m in InPlaceUpdates(k, before, _objects[k])) yield return m;
                }
        if (string.Equals(o.TypePath, Poe2QuestObjects.RisuCage, StringComparison.OrdinalIgnoreCase))
        {
            if (o.State("open") != 0) yield break;
            _objects[i] = o.WithHeldState("open", 1);
            foreach (var m in InPlaceUpdates(i, o, _objects[i])) yield return m;
            int risu = Array.FindIndex(_objects, r => string.Equals(r.TypePath, Poe2QuestObjects.Risu, StringComparison.OrdinalIgnoreCase));
            if (risu < 0) yield break;
            var caged = _objects[risu];
            _objects[risu] = caged.WithHeldState("freed", 1);
            foreach (var m in InPlaceUpdates(risu, caged, _objects[risu])) yield return m;
            if (Poe2ClientFunctions.Of(caged.TypePath, "enable_targetable") is { } enable)
                foreach (var m in CallClientFunction(ServerObjectId(risu), enable)) yield return m;
            yield break;
        }
        // The Waterways' lever goes through water_level 1 (its lights go out) to 2, the flag's.
        if (string.Equals(o.TypePath, Poe2QuestObjects.WaterwaysLever, StringComparison.OrdinalIgnoreCase))
        {
            _objects[i] = o.WithState("water_level", 1);
            foreach (var m in InPlaceUpdates(i, o, _objects[i])) yield return m;
        }
        // The Sea Gate's lever: on_state_activated_2 plays the pull. Its 1 has a create event only, so the state is not in place by
        // its name (Poe2QuestTriggers.PlayedInPlace).
        if (string.Equals(o.TypePath, Poe2QuestObjects.SeaGateLever, StringComparison.OrdinalIgnoreCase))
        {
            _objects[i] = o.WithState("activated", 2);
            foreach (var m in InPlaceUpdates(i, o, _objects[i])) yield return m;
        }
        foreach (var m in DropUseReward(o, now)) yield return m;
        foreach (var m in SwingBell(o)) yield return m;
        if (Poe2QuestObjects.IdolOf(o.TypePath) is { } idol) foreach (var m in TakeIdol(idol)) yield return m;
        StartArenaTest(o.TypePath);
        foreach (var m in SetQuestFlags(use.Sets)) yield return m;
        if (use.Drop is not null)
        {
            _usedForDrop = true;
            yield return InstanceProtocolPoe2.RemoveObject(ServerObjectId(i));
            if (_objects.Any(g => Poe2LaterQuests.Goddesses.Contains(g.TypePath, StringComparer.OrdinalIgnoreCase) && g.State("burned") == 1))
                _useDropAt = now + Poe2LaterQuests.GoddessBurnMs / 1000.0;
        }
        if (string.Equals(o.TypePath, Poe2QuestObjects.WellOfPassing, StringComparison.OrdinalIgnoreCase))
            _laterFunctions.Add((i, ["EndInteractionReal", "ShowWeapons"], now + Poe2QuestObjects.WellSeconds));
        var after = Poe2QuestObjects.AfterUse(_questFlags);
        if (after.Count > 0 && Poe2QuestObjects.TreeTimes)
        {
            var gone = DeliverQuestItems(after);   // the spikes go with the last of them, and their held flag
            foreach (var m in gone) yield return m;
            if (gone.Count > 0)
            {
                _onQuestFlags?.Invoke([.. _questFlags]);
                if (_quests.FlagCount > 0) yield return InstanceQuestsPoe2.PlayerQuestFlags(PlayerId, _quests.FlagRows(_questFlags));
            }
            DelayFlags([.. after.Select(f => (f, Poe2QuestObjects.ReleaseSeconds)),
                (Poe2QuestObjects.TreeWayOpen, Poe2QuestObjects.ReleaseSeconds + Poe2QuestObjects.WayOpenSeconds)], now);
        }
        else foreach (var m in SetQuestFlags(after)) yield return m;
        foreach (var m in StartBeastEnd(i, now)) yield return m;
    }

    // An idol into the main inventory; it stays where it is without room for it.
    private IReadOnlyList<byte[]> TakeIdol(string id)
    {
        if (HadQuestItem(id) || !_itemTypes.TryGetValue(id, out var type) || _quests.QuestItemOf(id) is not { } quest) return [];
        if (_mainInventory.Add(Poe2Items.Create(type, 1), type.Width, type.Height, type.MaxStack) is not { } added) return [InventoryFull()];
        using var together = SaveTogether();   // the idol and its held flag
        ItemsChanged();
        return [added, .. SetQuestFlags([quest.Held])];
    }

    private bool IsIdol(Item item) =>
        _itemTypesByHash.GetValueOrDefault(item.TypeHash)?.Id.StartsWith(Poe2QuestObjects.IdolItem, StringComparison.Ordinal) == true;

    // The idols among sold items: used, no longer held.
    private IEnumerable<byte[]> IdolsSold(IEnumerable<Item> sold)
    {
        foreach (var item in sold)
        {
            if (_itemTypesByHash.GetValueOrDefault(item.TypeHash) is not { } type || !type.Id.StartsWith(Poe2QuestObjects.IdolItem, StringComparison.Ordinal)
                || _quests.QuestItemOf(type.Id) is not { Used: { } used } quest) continue;
            _questFlags.Remove(quest.Held);
            foreach (var m in SetQuestFlags([used])) yield return m;
        }
    }

    // The bell beside the clicked one swings (BellCosmeticAnimated: on_state_active_1).
    private IEnumerable<byte[]> SwingBell(ServerObjectPoe2 o)
    {
        if (Poe2GemRewards.Bells.All(b => b.Bell != o.TypePath)) yield break;
        string swinging = o.TypePath[..(o.TypePath.LastIndexOf("/Bell", StringComparison.Ordinal) + "/Bell".Length)] + Poe2QuestObjects.SwingingBell;
        int near = Enumerable.Range(0, _objects.Length).Where(k => string.Equals(_objects[k].TypePath, swinging, StringComparison.OrdinalIgnoreCase))
            .DefaultIfEmpty(-1).MinBy(k => k < 0 ? 0 : Distance((_objects[k].GridX, _objects[k].GridY), (o.GridX, o.GridY)));
        if (near < 0) yield break;
        var before = _objects[near];
        _objects[near] = before.WithState("active", 1);
        foreach (var m in InPlaceUpdates(near, before, _objects[near])) yield return m;
    }

    // The one-time reward of a clicked object (Poe2GemRewards), as a chest gives its own.
    private IEnumerable<byte[]> DropUseReward(ServerObjectPoe2 o, double now)
    {
        if (MapRun is null && Poe2GemRewards.Bells.FirstOrDefault(b => b.Bell == o.TypePath) is { } bell && _itemTypes.TryGetValue(bell.Item, out var orb))
        {
            var at = _walkable?.Invoke(o.GridX, o.GridY) == false ? Walk.Cell(now) : (o.GridX, o.GridY);
            var orbs = bell.Flags.Select(f => (Flag: f, Item: Poe2Items.Create(orb, 1))).ToList();
            LogDrops(o.TypePath, "quest object", ChestLevel, [.. orbs.Select(b => b.Item)]);
            foreach (var ((flag, item), cell) in orbs.Zip(DropCells((at.Item1, at.Item2), [.. orbs.Select(b => b.Item)])))
            {
                var ground = new WorldItemObjectPoe2(cell.X, cell.Y, item);
                uint id = _nextItemId++;
                _groundItems[id] = ground;
                _gemRewards[id] = flag;
                foreach (var m in GroundItemMessage(id, ground)) yield return m;
            }
            yield break;
        }
        var rewards = GemRewards(o.TypePath, ChestLevel);
        if (rewards.Count == 0) yield break;
        var (x, y) = _walkable?.Invoke(o.GridX, o.GridY) == false ? Walk.Cell(now) : (o.GridX, o.GridY);
        List<Item> drops = [.. rewards.Select(r => r.Item)];
        LogDrops(o.TypePath, "quest object", ChestLevel, drops);
        foreach (var (item, cell) in drops.Zip(DropCells((x, y), drops)))
        {
            var ground = new WorldItemObjectPoe2(cell.X, cell.Y, item);
            uint id = _nextItemId++;
            _groundItems[id] = ground;
            if (rewards.FirstOrDefault(r => ReferenceEquals(r.Item, item)).Flag is { } once) _gemRewards[id] = once;
            foreach (var m in GroundItemMessage(id, ground)) yield return m;
        }
    }

    // Whether what the area's used object leaves (Poe2QuestObjects.Use.Drop) has been looked after on this visit.
    private bool _useDropSettled;
    private bool _usedForDrop;    // used on this visit: what it leaves falls now
    private double? _useDropAt;   // not before this: the goddess burns

    // The Water Goddess' Essence of Water, once her cinders were used and the player is near. One left on the ground is gone
    // with the visit and its click does nothing more, so a later visit drops it again until the character has had it.
    private IEnumerable<byte[]> UseDropTick(double now)
    {
        if (!LaterActsQuests || _useDropSettled || _pausedAt is not null || now < _useDropAt) yield break;
        if (Array.Find(_objects, o => Poe2QuestObjects.Uses.GetValueOrDefault(o.TypePath)?.Drop is not null) is not { } from)
        {
            _useDropSettled = true;
            yield break;
        }
        var use = Poe2QuestObjects.Uses[from.TypePath];
        if (!use.Excludes.Any(_questFlags.Contains) || !_itemTypes.ContainsKey(use.Drop!)) yield break;
        var player = Walk.Cell(now);
        double dx = player.X - from.GridX, dy = player.Y - from.GridY, distance = Math.Sqrt(dx * dx + dy * dy);
        if (distance > Poe2LaterQuests.EssenceRadius) yield break;
        _useDropSettled = true;
        // She stands on an altar: the first walkable cell from her towards the player, else the player's own.
        var at = player;
        for (int step = 0; step < distance; step++)
        {
            int x = from.GridX + (int)Math.Round(dx * step / distance), y = from.GridY + (int)Math.Round(dy * step / distance);
            if (!WalkableCell(x, y)) continue;
            at = (x, y);
            break;
        }
        // Not used on this visit: it fell on an earlier one.
        foreach (var m in DropQuestItemAt(at.X, at.Y, use.Drop!, falls: _usedForDrop)) yield return m;
    }

    // The obelisk whose Rust King fights, and he among the monsters.
    internal int _guardedObelisk = -1, _guardingKing = -1;

    private IEnumerable<byte[]> OpenObelisk(int i, int k)
    {
        var o = _objects[i];
        _objects[i] = Poe2QuestObjects.ObeliskUsed(o, k);
        foreach (var m in InPlaceUpdates(i, o, _objects[i])) yield return m;      // (it opens, on_transition; created again it stood there opened)
        foreach (var m in DropQuestItemAt(o.GridX, o.GridY, Poe2QuestObjects.Runes[k])) yield return m;
        foreach (var m in SetQuestFlags([Poe2QuestObjects.ObeliskFlags[k]])) yield return m;
        foreach (var m in ClearQuestFlags(_obeliskFights.Count > 0 ? [Poe2QuestTriggers.RustKingActive] : [Poe2QuestTriggers.RustKingActive, Poe2QuestTriggers.ObeliskFightActive])) yield return m;
    }

    // The Rust King the i-th obelisk calls (the nearest one kept back), or -1: only the area's last closed one does, and
    // not for a character that has slain him (it left the rune behind).
    private int RustKingOf(int i)
    {
        bool Closed(ServerObjectPoe2 o) => string.Equals(o.TypePath, Poe2QuestObjects.Obelisk, StringComparison.OrdinalIgnoreCase) && o.TransitionState != 2;
        if (_objects.Count(Closed) != 1 || _questFlags.Contains(Poe2QuestObjects.RustKingSlain)) return -1;
        return DormantOf(Poe2QuestObjects.RustKing).DefaultIfEmpty(-1)
            .MinBy(k => k < 0 ? 0 : Distance((_monsters[k].Object.GridX, _monsters[k].Object.GridY), (_objects[i].GridX, _objects[i].GridY)));
    }

    // After a boss's death: the Rust King's obelisk opens and gives the final rune.
    private IEnumerable<byte[]> GuardedObeliskFreed(int monster)
    {
        if (monster != _guardingKing || _guardedObelisk < 0) return [];
        int i = _guardedObelisk, k = Poe2QuestObjects.NextRune(HadQuestItem);
        (_guardedObelisk, _guardingKing) = (-1, -1);
        return k < 0 ? [] : OpenObelisk(i, k);
    }

    // The summoned allies coming out of their portal: the object, its state (emerged / spawned) and when it goes to 1.
    private readonly List<(int Object, string State, double At)> _emerging = [];

    // A summoned ally out of its portal: its state 1 in place (on_or_create_state_*_1: idle, minimap icon, targetable).
    private IEnumerable<byte[]> SummonTick(double now)
    {
        for (int k = 0; k < _emerging.Count; k++)
        {
            var (i, state, at) = _emerging[k];
            if (now < at) continue;
            _emerging.RemoveAt(k--);
            var before = _objects[i];
            _objects[i] = before.WithState(state, 1);
            foreach (var m in InPlaceUpdates(i, before, _objects[i])) yield return m;
        }
    }

    // The client Functions of an object still to be called.
    private readonly List<(int Object, string[] Names, double At)> _laterFunctions = [];

    private IEnumerable<byte[]> LaterFunctions(double now)
    {
        foreach (var due in _laterFunctions.Where(f => now >= f.At).ToList())
        {
            _laterFunctions.Remove(due);
            foreach (string name in due.Names)
                if (Poe2ClientFunctions.Of(_objects[due.Object].TypePath, name) is { } function)
                    foreach (var m in CallClientFunction(ServerObjectId(due.Object), function)) yield return m;
        }
    }

    // A quest item on the ground at a cell, unless the character has had it.
    private IEnumerable<byte[]> DropQuestItemAt(int x, int y, string typeId, bool falls = true)
    {
        if (HadQuestItem(typeId) || !_itemTypes.TryGetValue(typeId, out var type)) yield break;
        var item = Poe2Items.Create(type, 1);
        var cell = DropCell((x, y), item);
        var ground = new WorldItemObjectPoe2(cell.X, cell.Y, item);
        uint id = _nextItemId++;
        _groundItems[id] = ground;
        foreach (var m in GroundItemMessage(id, ground, falls)) yield return m;
        foreach (var m in QuestItemDropped(typeId)) yield return m;
    }

    // A quest item now on the ground: its "dropped" flag, if it has one (the tracker's "Pick up ...").
    private IEnumerable<byte[]> QuestItemDropped(string typeId) =>
        Poe2QuestTriggers.DroppedFlags.TryGetValue(typeId, out var flag) ? SetQuestFlags([flag]) : [];

    // Each trigger once: in reach with its flags, it sets its flags and drops its item there.
    private IEnumerable<byte[]> QuestTriggerTick(double now)
    {
        if (QuestTriggers.Count == 0) yield break;
        var (x, y) = Walk.Cell(now);
        for (int i = 0; i < QuestTriggers.Count; i++)
        {
            var t = QuestTriggers[i];
            if (_firedTriggers.Contains(i) || Math.Abs(t.X - x) > t.Radius || Math.Abs(t.Y - y) > t.Radius) continue;
            if (!t.Requires.All(_questFlags.Contains) || t.Excludes.Any(_questFlags.Contains)) continue;
            _firedTriggers.Add(i);
            if (t.Drop is { } drop) foreach (var m in DropQuestItemAt(t.X, t.Y, drop, falls: !t.Lies)) yield return m;
            foreach (var m in SetQuestFlags(t.Sets)) yield return m;
            if (t.Later is { } later) DelayFlags([later], now);
            foreach (string flag in t.Sets)
                if (Poe2ClientFunctions.WithFlag.TryGetValue(flag, out var call) && Poe2ClientFunctions.Of(call.Owner, call.Name) is { } function
                    && Array.FindIndex(_objects, o => string.Equals(o.TypePath, call.Owner, StringComparison.OrdinalIgnoreCase)) is >= 0 and var owner)
                    foreach (var m in CallClientFunction(ServerObjectId(owner), function)) yield return m;
        }
    }

    // ---- The quest items ordinary monsters carry, and the clan relics -----------------------------------------------------

    /// <summary>The level's places of quest items an ordinary monster drops (<see cref="Poe2QuestObjects.DropMarkers"/>).</summary>
    public IReadOnlyList<Poe2Areas.PlacedObject> QuestDropMarkers { get; init; } = [];

    private Dictionary<int, List<string>>? _questCarriers;

    // The quest items this monster's death brings, each until the character has had it.
    private IEnumerable<Item> CarriedQuestItems(int monster)
    {
        if (!LaterActsQuests || QuestDropMarkers.Count == 0) yield break;
        _questCarriers ??= FindQuestCarriers();
        foreach (string id in _questCarriers.GetValueOrDefault(monster) ?? [])
            if (!HadQuestItem(id) && _itemTypes.TryGetValue(id, out var type)) yield return Poe2Items.Create(type);
    }

    // The nearest monster to each marker that fights, drops items and is there from the start: not a boss, whose drops are its own.
    private Dictionary<int, List<string>> FindQuestCarriers()
    {
        var carriers = new Dictionary<int, List<string>>();
        var able = Enumerable.Range(0, _monsters.Count).Where(k => _monsters[k] is { Dormant: false, Attack: not null } m && BossTable.Find(m.VarietyId) is null
            && !_noRewards.Contains(k) && (m.Rolled is not { } mods || mods[Poe2ItemFind.NoDrops] == 0 && mods[Poe2ItemFind.NoDropsOrExperience] == 0)).ToList();
        if (able.Count == 0) return carriers;
        foreach (var marker in QuestDropMarkers)
        {
            if (!Poe2QuestObjects.DropMarkers.TryGetValue(marker.Type, out var item)) continue;
            int nearest = able.MinBy(k => Distance((_monsters[k].Object.GridX, _monsters[k].Object.GridY), (marker.X, marker.Y)));
            if (!carriers.TryGetValue(nearest, out var items)) carriers[nearest] = items = [];
            if (!items.Contains(item)) items.Add(item);
        }
        return carriers;
    }

    /// <summary>C→S code 0x2d5 (1.0's wire 0x2f6): u8 route, u8 1 for the Kabala Clan Relic, 0 for the Sun Clan Relic: a slot of the
    /// relic window clicked (built at 0x140fb8840, writer 0x141815010, build 27491293; not seen live).</summary>
    public const ushort RelicChoiceId = 0x2d5;

    // The relic goes into the altar (its used flag takes the item) and becomes the one in use; the other's bonus ends. Null for
    // any other message; nothing away from the altar or without the relic.
    private IReadOnlyList<byte[]>? ChooseRelic(ReadOnlySpan<byte> message, double now)
    {
        if (message.Length < 4 || BinaryPrimitives.ReadUInt16BigEndian(message) != RelicChoiceId) return null;
        var (relic, other) = message[3] != 0 ? (Poe2QuestObjects.SerpentRelic, Poe2QuestObjects.HyenaRelic) : (Poe2QuestObjects.HyenaRelic, Poe2QuestObjects.SerpentRelic);
        // HadQuestItem also counts drops still on the ground. Only carried or already installed relics
        // can be selected, and only while still in reach of a present altar.
        var from = Walk.Cell(now);
        if (message[3] > 1 || !_quests.HadItem(relic.Item, _questFlags) || _questFlags.Contains(relic.Active) ||
            !_objects.Any(o => string.Equals(o.TypePath, Poe2QuestObjects.RelicAltar, StringComparison.OrdinalIgnoreCase) &&
                o.Present(_questFlags) && InInteractionRange(from, (o.GridX, o.GridY), o.InteractionSize, o.InteractionDistance))) return [];
        NoteSheetKeys();
        _questFlags.Remove(other.Active);
        return [.. SetQuestFlags([relic.Used, "OneMedallionUsed", "MedallionsUsedMaster", relic.Active]), PassivesMessage()];
    }

    /// <summary>C→S code 0x2d6 (1.0's wire 0x2f7): u8 route, u8 1 for the left side, the mana, 0 for the right, the life: a side of the
    /// Goddess of Justice's window (built at 0x140fac5d0; the left is the first widget, whose node is 0xe088: 0x140fac2da and
    /// 0x140fad8d2, build 27491293; not seen live).</summary>
    public const ushort JusticeChoiceId = 0x2d6;

    // One of the two is in use; nothing away from her or for the one that is.
    private IReadOnlyList<byte[]>? ChooseJustice(ReadOnlySpan<byte> message)
    {
        if (message.Length < 4 || BinaryPrimitives.ReadUInt16BigEndian(message) != JusticeChoiceId) return null;
        var (scale, other) = message[3] != 0 ? (Poe2QuestObjects.ManaScale, Poe2QuestObjects.LifeScale) : (Poe2QuestObjects.LifeScale, Poe2QuestObjects.ManaScale);
        if (!_objects.Any(o => string.Equals(o.TypePath, Poe2QuestObjects.JusticeStatue, StringComparison.OrdinalIgnoreCase))
            || _questFlags.Contains(scale.Active)) return [];
        NoteSheetKeys();
        _questFlags.Remove(other.Active);
        return [.. SetQuestFlags([Poe2QuestObjects.JusticePowered, scale.Active]), PassivesMessage()];
    }

    /// <summary>Whether the tree (0x3a) names the relic in use, so that the altar's window shows it: on unless Game_POE2_RELIC_NODE=0. Read in
    /// build 27491293: the choice goes with its node only (0x1422d8ca0 drops a choice whose node is not allocated). The node needs no
    /// connection (+0x1eb, 0x1422b3b88) and costs no point (free and +0x1eb: 0x1422b6e64), but its quest flag must be in the tree's own
    /// set, which 0x3a fills (<see cref="InstancePassivesPoe2.CharacterPassives"/>): without it the client drops the node, "Removing 1
    /// invalid/unconnected passive skill ... id: 22820" (live 2026-12-29).
    /// A tree with more points spent than the character has is an exception in the client (0x1422b29b3), at every login.</summary>
    public static bool RelicInTree { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RELIC_NODE") != "0";

    // The relic and the scale in use, each as its node and the choice of it.
    private IEnumerable<(ushort Node, ushort Choice)> RelicInUse() => !RelicInTree ? [] :
        new[] { Poe2QuestObjects.SerpentRelic, Poe2QuestObjects.HyenaRelic }.Where(r => _questFlags.Contains(r.Active)).Take(1)
            .Select(r => (Poe2QuestObjects.RelicNode, r.Node))
            .Concat(new[] { Poe2QuestObjects.LifeScale, Poe2QuestObjects.ManaScale }.Where(s => _questFlags.Contains(s.Active)).Take(1)
                .Select(s => (Poe2QuestObjects.JusticeNode, s.Node)));

    // ---- The reward window --------------------------------------------------------------------------------------------

    // The open window's choices by item id, and its offer.
    private readonly Dictionary<uint, (Poe2Items.ItemType Type, Item Item)> _rewardChoices = [];
    private (NpcTalk Talk, Poe2Quests.RewardOffer Offer)? _rewardOffer;

    /// <summary>The item ids of the open reward window's choices (empty when none is open).</summary>
    public IReadOnlyCollection<uint> RewardChoices { get { lock (_lock) return [.. _rewardChoices.Keys]; } }

    /// <summary>Whether a QuestReward option with this offer is taken in the reward window: every offer with items, however many
    /// (Renly's TheMiller, one gem), and also one that is a single quest item (<see cref="Poe2Quests.RewardOffer.Direct"/>): recorded
    /// on the official server, 28 Dec, 1.0.1, for the Rune Spikes (row 2) and Una's book (row 3, twice).
    /// <c>Game_POE2_TALK_GOES_ON=0</c>: such an item goes straight into the bag, as until then.</summary>
    private bool TakenInWindow(Poe2Quests.RewardOffer? offer) =>
        RewardWindow && offer is { Row: >= 0, Rewards.Count: > 0 } && (TalkGoesOn || !offer.Direct || offer.Rewards.Count > 1);

    // 1.0.1 has these offers but no NPC option for them. Local collection point on a fresh click only,
    // after the mentor's normal dialogue. Never send an invented option to the client or auto-pick a reward.
    private static readonly (string Kill, string Offer)[] IslandOffers =
    [
        ("G4_7ScourgeKilled", "Act4ScourgeSkies"),
        ("G4_3_2SirenBossKilled", "Act4KillSiren"),
        ("G4_5_2PrisonerBossKilled", "Act4KillPrisoner"),
    ];

    private List<byte[]> IslandReward(ServerObjectPoe2 npc)
    {
        if (!LaterActsQuests || !RewardWindow || _rewardOffer is not null || _area?.Id != "G4_town" ||
            npc.TypePath != "Metadata/NPC/Four_Act4/HoodedMentorKingsmarch") return [];
        foreach (var (kill, id) in IslandOffers)
        {
            if (!_questFlags.Contains(kill) || _quests.Offer(id) is not { Taken: { } taken } ||
                _questFlags.Contains(taken) || npc.Talks.Values.Any(t => t.Offer == id)) continue;
            var gate = new NpcTalk(-1, "QuestReward", Requires: [kill], Excludes: [taken], Offer: id, Areas: ["G4_town"]);
            if (OpenRewardWindow(gate) is { Count: > 0 } messages) return messages;
        }
        return [];
    }

    // A QuestReward option whose offer is taken in the window: the choices in the reward inventory (0xdf, 0xde, manager 1),
    // then 0xa8 with the offer's row. Empty when the offer was taken already or none of its items is known; null when
    // the offer is not taken in the window (a direct hand-over, or the window off: given at once, as before).
    private List<byte[]>? OpenRewardWindow(NpcTalk talk)
    {
        if (_quests.Offer(talk.Offer) is not { } offer || !TakenInWindow(offer)) return null;
        if (offer.Taken is { } taken && _questFlags.Contains(taken)) return [];
        _rewardChoices.Clear();
        uint inventory = InstanceNpcsPoe2.RewardInventoryId;
        var slot = InstanceNpcsPoe2.ShopTabSlot;
        var grid = new Poe2Inventory(inventory, slot.Width, slot.Height, InstanceNpcsPoe2.ShopManager);
        var items = new List<InventoryItem>();
        for (int n = 0; n < offer.Rewards.Count; n++)
        {
            if (RewardItem(offer.Rewards[n], offer.RarityOf(n)) is not var (type, item) || grid.FreeCell(type.Width, type.Height) is not { } cell) continue;
            grid.Restore(item, type.Width, type.Height, cell.X, cell.Y);
            uint id = _nextShopItemId++;
            items.Add(new(id, cell.X, cell.Y, item));
            _rewardChoices[id] = (type, item);
        }
        if (items.Count == 0) return [];
        _rewardOffer = (talk, offer);
        return
        [
            InstanceInventoriesPoe2.AddInventory(inventory, slot, InstanceNpcsPoe2.ShopManager),
            InstanceInventoriesPoe2.InventoryChange(inventory, 1, [], items, InstanceNpcsPoe2.ShopManager),
            InstanceNpcsPoe2.QuestRewardWindow(inventory, (ushort)offer.Row),
        ];
    }

    // 0xa9 (1.0's wire 0xb6, live 2026-12-19) or 0xad on a choice: it goes to the main inventory with the offer's gold and taken flags, the window's
    // inventory is emptied (PoE1's window then finishes and closes) and the dialogue ends. Null for any other item id.
    // The choices sit in a manager-1 grid like a shop tab's. The method that places a held item taken from such
    // a grid (0x14047c3c0, a slot of 24 vtables from 0x142feefa8 on) builds 0xa9 with the held item's id (+0x6f0), the
    // target inventory and cell; the grids' Ctrl + click (0x140476f80) builds 0xad with the item alone. That the reward
    // panel's grid (game UI +0x860, opened by 0x140ddbce0 from the +0x12d0 listener 0x140ff0780) goes through them is
    // PoE1's rule (its 0x88 / 0x8a, seen live there), unverified on 0.5.5. Both placement messages use the chosen cell of
    // the main inventory when that is free, else (and for 0xad) at the first free cell.
    private IReadOnlyList<byte[]>? ClaimReward(uint itemId, uint? inventory = null, byte x = 0, byte y = 0)
    {
        if (TrialsEnabled && TrialSaves is not null && _rewardChoices.TryGetValue(itemId, out var candidate) &&
            candidate.Type.Id is SekhemasQuestKey or World.Poe2ChaosTrial.Key)
            return SaveTrial(() => ClaimRewardCore(itemId, inventory, x, y));
        return ClaimRewardCore(itemId, inventory, x, y);
    }

    private IReadOnlyList<byte[]>? ClaimRewardCore(uint itemId, uint? inventory, byte x, byte y)
    {
        if (_rewardOffer is not { } open || !_rewardChoices.TryGetValue(itemId, out var choice)) return null;
        string[] taken = open.Offer.Taken is { } flag ? [flag]
            : [.. (open.Talk.Excludes ?? []).Where(f => f.EndsWith("RewardTaken", StringComparison.Ordinal))];
        // The character's flags can change after the window opens. Expire the old choice
        // before creating an item or paying out gold, also for offers using dialogue flags.
        byte[] EmptyGrid() => InstanceInventoriesPoe2.InventoryChange(InstanceNpcsPoe2.RewardInventoryId, 2,
            [.. _rewardChoices.Keys], [], InstanceNpcsPoe2.ShopManager);
        if (taken.Any(_questFlags.Contains)) return [EmptyGrid(), .. EndDialogue()];
        if (inventory is uint into && !IsBag(into)) return [];
        byte[]? placed = inventory is not null && choice.Type.MaxStack <= 1
            ? BagOf(inventory.Value).Restore(choice.Item, choice.Type.Width, choice.Type.Height, x, y) : null;
        if ((placed ?? _mainInventory.Add(choice.Item, choice.Type.Width, choice.Type.Height, choice.Type.MaxStack)) is not { } added) return [InventoryFull()];
        var sent = new List<byte[]> { added };
        using var together = SaveTogether();   // the item, its gold and the flag that closes the offer
        ItemsChanged();
        if (open.Offer.Gold > 0)
        {
            _gold = (uint)Math.Min(uint.MaxValue, (ulong)_gold + (ulong)open.Offer.Gold);
            sent.Add(GoldMessage());
            ProgressChanged();
        }
        sent.Add(EmptyGrid());
        CloseRewardWindow();
        if (TalkGoesOn) taken = [.. taken, .. SeenFlags(open.Talk)];
        var quest = _quests.QuestItemOf(choice.Type.Id);
        sent.AddRange(SetQuestFlags(quest is null ? taken : [.. taken, quest.Held]));
        if (!TalkGoesOn) sent.AddRange(EndDialogue());
        else
        {
            sent.AddRange(NextTalk(observationTime));
            sent.Add(InstanceInventoriesPoe2.RemoveInventory(InstanceNpcsPoe2.RewardInventoryId, InstanceNpcsPoe2.ShopManager));
        }
        return sent;
    }

    // The reward window closed without a pick ("Choose Later"): the list of options again, and the window's inventory goes. Recorded
    // once, 6121.89 (Una's book). The offer counts as seen from here, as after a pick.
    private List<byte[]> LeaveRewardWindow()
    {
        string[] seen = _rewardOffer is var (talk, _) ? SeenFlags(talk) : [];
        CloseShop();      // one open under the reward window: the client shows the options now
        CloseRewardWindow();
        return [.. SetQuestFlags(seen), InstanceNpcsPoe2.Talk(_talkingTo),
            InstanceInventoriesPoe2.RemoveInventory(InstanceNpcsPoe2.RewardInventoryId, InstanceNpcsPoe2.ShopManager)];
    }

    // The "...Seen" flags of a reward option, set when its window ends (recorded: MillerRewardSeen, UnasLuteRewardSeen and
    // RenlyTreeOfSoulsRunesForgedSeen, none while the window was open). Not those that close the option: the item's own.
    private static string[] SeenFlags(NpcTalk talk) => [.. talk.StartFlags.Except(talk.Excludes ?? [])];

    private void CloseRewardWindow()
    {
        _rewardChoices.Clear();
        _rewardOffer = null;
    }

    // ---- SendOpenScreen -----------------------------------------------------------------------------------------------

    private IEnumerable<byte[]> OpenScreen(NpcTalk talk, int npc)
    {
        if (Poe2Screens.Parse(talk.Script, ServerObjectId(npc)) is not { } screen) yield break;
        if (OpenScreens && ExplainOfflineShopFailures && screen.Kind == Poe2Screens.Kinds["HideoutSelectionWindow"])
        {
            yield return PanelNotice("Offline hideout selection and travel are unavailable. Saved ownership is unchanged.",
                "离线版暂不支持选择和进入藏身处，已有购买记录保留。");
            yield break;
        }
        if (screen is { Kind: InstanceWaypointsPoe2.WorldPanelUi, B: InstanceWaypointsPoe2.ShipMode }) _shipPanelAt = Walk.Cell(observationTime);
        bool bench = Benches && screen.Kind is InstanceBenchesPoe2.GemReshapingUi or InstanceBenchesPoe2.InstillingUi
            or InstanceBenchesPoe2.AnvilUi;
        if (bench) (_salvageBench, _benchUi, _revealed) = (0, screen.Kind, []);
        if (OpenScreens || bench)
            yield return InstanceWaypointsPoe2.OpenUi(screen.Kind, screen.A, screen.B, screen.C);
    }
}
