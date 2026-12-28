using System.Runtime.CompilerServices;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

// The PoE2 endgame (PORTING-POE2.md, wave 105): env Game_POE2_ENDGAME=1 serves The Ziggurat Refuge and the endgame maps
// (Poe2EndgameData from the game's WorldAreas, EndgameMaps, EndgameMapLocations, EndgameMapBiomes and MapTiers), each
// character's Atlas and open map (Poe2Atlas, saved with "set_atlas" by Poe2AtlasSaves and with "set_items"), the waystone runs and the map objectives (Poe2Endgame,
// InstanceSessionPoe2.Endgame.cs). Off by default: none of it has been seen live. Game_POE2_ENDGAME_OPEN=1 opens the hub to
// any character (a test aid; otherwise the campaign's flags open it).
partial class Program
{
    internal static readonly bool Poe2EndgameOn = Environment.GetEnvironmentVariable("Game_POE2_ENDGAME") == "1";

    // Optional map tables supplement whichever campaign tables were enabled. Keep campaign rows on shared IDs.
    internal static IReadOnlyDictionary<string, Poe2Monsters.Variety> Poe2EndgameVarieties(
        IReadOnlyDictionary<string, Poe2Monsters.Variety> campaign, string path = Poe2Monsters.EndgamePath, bool? on = null)
    {
        if (!(on ?? Poe2EndgameOn)) return campaign;
        if (ReadMapTable(path, Poe2Monsters.Load) is not { Count: > 0 } maps)
        {
            Console.WriteLine($"[gateway] Game_POE2_ENDGAME: no varieties of the maps in {path}: the maps are empty (POE2_ENDGAME=1 scripts/re/poe2/monster_varieties.py)");
            return campaign;
        }
        var merged = Poe2Monsters.WithLater(campaign, maps);
        Console.WriteLine($"[gateway] Game_POE2_ENDGAME: {merged.Count - campaign.Count} additional monster varieties");
        return merged;
    }

    internal static IReadOnlyDictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>> Poe2EndgamePacks(
        IReadOnlyDictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>> campaign, string path = Poe2MonsterPacks.EndgamePath,
        bool? on = null)
    {
        if (!(on ?? Poe2EndgameOn) || ReadMapTable(path, Poe2MonsterPacks.Load) is not { Count: > 0 } maps) return campaign;
        var merged = Poe2MonsterPacks.WithLater(campaign, maps);
        Console.WriteLine($"[gateway] Game_POE2_ENDGAME: packs for {merged.Count - campaign.Count} additional areas");
        return merged;
    }

    // An unreadable supplement must not fault the shared Lazy<T> for every campaign session.
    static IReadOnlyDictionary<string, T>? ReadMapTable<T>(string path, Func<string, IReadOnlyDictionary<string, T>> load)
    {
        try { return load(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
                                   or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException
                                   or IndexOutOfRangeException)
        {
            Console.WriteLine($"[gateway] Game_POE2_ENDGAME: ignoring {Path.GetFileName(path)} ({e.GetType().Name})");
            return null;
        }
    }

    static void StartPoe2Endgame()
    {
        if (Poe2EndgameOn) Console.WriteLine($"[gateway] {TryPoe2Endgame(ServerLevelsPoe2.ReadGameFile)}");
    }

    /// <summary><see cref="UsePoe2Endgame"/>; without the endgame, and the line saying so, when the tables cannot be read.</summary>
    internal static string TryPoe2Endgame(Func<string, byte[]?> read)
    {
        try { return UsePoe2Endgame(read); }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                                   or System.ComponentModel.Win32Exception)
        {
            return $"Game_POE2_ENDGAME: the game's tables could not be read ({e.GetType().Name}: {e.Message.Split('\n')[0]}); no endgame";
        }
    }

    /// <summary>Serves the endgame read through <paramref name="read"/>; the line logged.</summary>
    internal static string UsePoe2Endgame(Func<string, byte[]?> read)
    {
        if (Poe2EndgameData.Load(read) is not { } endgame) return "Game_POE2_ENDGAME: no WorldAreas or EndgameMaps in the game files; no endgame";
        int nodes = Poe2Atlas.Generate(endgame.Rules, 1).Nodes.Count;   // before anything is served: it fails on rules it cannot use
        Poe2Areas.ServeEndgame(endgame.Areas);
        (Poe2Endgame.Rules, Poe2Endgame.Tiers, Poe2Endgame.Enabled) = (endgame.Rules, endgame.Tiers, true);
        Poe2Endgame.OpenToAll = Environment.GetEnvironmentVariable("Game_POE2_ENDGAME_OPEN") == "1";
        return $"Game_POE2_ENDGAME: hub {endgame.Rules.Hub}, {endgame.Areas.Count} endgame areas served, {endgame.Rules.Maps.Count} maps on " +
               $"{endgame.Rules.Biomes.Count} biomes ({string.Join(", ", endgame.Rules.Biomes)}); an Atlas has {nodes} nodes" +
               (nodes > 1 ? "" : "; WARNING: no map has a biome weight (EndgameMapLocations, EndgameMapBiomes), so the Atlas is only the hub") +
               (Poe2Endgame.OpenToAll ? "; the hub is open to every character (Game_POE2_ENDGAME_OPEN)" : "") +
               (Poe2Bosses.Enabled ? "" : "; WARNING: no bosses without Game_POE2_BOSSES=1, so the maps that have one cannot be run");
    }

    /// <summary>Whether the server can make a map at a seed so that it can be completed: its level, and in it a place for a boss
    /// the game lists. The rare monsters that stand in elsewhere are rolled on entry only (InstanceSessionPoe2.GiveMapBack).</summary>
    internal static bool Poe2MapGenerates(string area, uint seed) => Poe2MapGenerates(ServerLevelsPoe2.Shared, area, seed);

    internal static bool Poe2MapGenerates(ServerLevelsPoe2 levels, string area, uint seed)
    {
        // With the generation off Serves says yes to everything.
        if (!levels.Serves(area, seed) || levels.Load(area, seed).GetAwaiter().GetResult() is not { Source: not "none" } level) return false;
        if (Poe2Endgame.Rules?.BossesOf(area) is not { Count: > 0 } listed) return true;
        var layout = levels.WithPoints(level, area, seed).GetAwaiter().GetResult();
        if (Poe2BossStands(Poe2BossTable.Value, area, listed, layout, Poe2Varieties.Value)) return true;
        Console.WriteLine($"[gateway] {area} seed {seed}: no place for its boss, not opened");
        return false;
    }

    /// <summary>Whether this server puts in a map what completes it (InstanceSessionPoe2.SetObjective).</summary>
    internal static bool Poe2MapHasEnemies(string area) => Poe2HasEnemies(Poe2Endgame.Rules?.BossesOf(area) ?? [],
        Poe2Bosses.Enabled ? [.. Poe2BossTable.Value.InArea(area).Select(b => b.Id)] : [], Poe2PacksOn && Poe2Packs.Value.ContainsKey(area));

    /// <summary>A map the game lists a boss for needs one of those among the <paramref name="served"/> (none without
    /// Game_POE2_BOSSES=1): its packs do not complete it. Any other needs packs.</summary>
    internal static bool Poe2HasEnemies(IReadOnlyList<string> listed, IReadOnlyList<string> served, bool packs) =>
        listed.Count == 0 ? packs : listed.Intersect(served, StringComparer.OrdinalIgnoreCase).Any();

    /// <summary>The character's Atlas and open map are loaded (Poe2Endgame.Load), and in the area of its open map the map's
    /// waystone run, the instance noted for its portals; null elsewhere, in an older map of the same area (another
    /// <paramref name="seed"/>) or with the endgame off. Both go by
    /// <paramref name="key"/> (null: the name).</summary>
    internal static Poe2Waystones.MapRun? Poe2EndgameRun(string remote, string character, SavedAtlasPoe2? saved, ushort hash, uint seed, ulong instance,
        string? key = null)
    {
        if (!Poe2Endgame.Enabled) return null;
        key ??= character;
        var state = Poe2Endgame.Load(key, saved, character);
        if (Poe2Endgame.Entered(key, hash, seed, instance) is not { } map) return null;
        Console.WriteLine($"[gateway] {remote} endgame: {character} in node {map.Node} {map.Area} (instance {instance}), {map.Run.Describe()}; " +
                          $"Atlas seed {state?.Seed}");
        return map.Run;
    }

    // Keep the accepted layout and roll together on the open map. Neither eviction from the level cache nor a second
    // random pack roll can turn a paid run into a map with no targets.
    internal sealed record PreparedMap(ServerLevelsPoe2.AreaData Layout, (int X, int Y) Entry, IReadOnlyList<Poe2Monster> Roll)
        : Poe2MapEncounter(Layout.Cells!, Layout.Width, Layout.Height, Entry, Roll);

    internal static PreparedMap? PreparedFor(string character, ushort hash, uint seed, ulong instance) =>
        Poe2Endgame.RunIn(character, hash, seed) is { Encounter: PreparedMap prepared } map &&
            (map.Instance == 0 || map.Instance == instance) ? prepared : null;

    // What a checked roll placed beside its monsters (Poe2PlacedStrongboxes, Poe2PlacedPrisons), under this key until its instance is known.
    static string PreparedKey(ushort hash, uint seed) => $"new-map|{hash:x4}|{seed}";

    // The guards and prisoners of the roll wait for these boxes and prisons in the instance entered. Copied, not moved: an expired
    // instance is made again with the same roll.
    static void Poe2KeepPlaced(string prepared, string instanceKey)
    {
        if (Poe2PlacedStrongboxes.TryGetValue(prepared, out var boxes)) Poe2PlacedStrongboxes.TryAdd(instanceKey, boxes);
        if (Poe2PlacedPrisons.TryGetValue(prepared, out var prisons)) Poe2PlacedPrisons.TryAdd(instanceKey, prisons);
    }

    static Poe2MapEncounter? PreparePoe2Map(string remote, Poe2Endgame.OpenMap map, CharacterClass? @class = null)
    {
        if (Poe2TourState.Value is not null) return null; // no monsters during a capture tour
        try
        {
            var layout = LoadPoe2Layout(map.Area, map.Seed).GetAwaiter().GetResult();
            if (layout.Source == "none" || layout.Cells is null || layout.Objects is null ||
                layout.Width <= 0 || layout.Height <= 0 || (long)layout.Width * layout.Height != layout.Cells.Length) return null;
            var (exits, objects) = Poe2Layout(remote, map.Hash, map.Seed, layout);
            var walkable = layout.Walkable!;
            var arrival = Poe2Areas.Arrival(Poe2Endgame.Hub!.Hash, exits, objects, walkable)
                ?? Poe2Travel.FallbackArrival(objects, exits, walkable);
            if (arrival is not { } spawn || !walkable(spawn.X, spawn.Y)) return null;
            var monsters = Poe2AreaMonsters(remote, map.Hash, map.Seed, objects, layout, spawn, exits, PreparedKey(map.Hash, map.Seed), map.Run,
                @class: @class);
            return new PreparedMap(layout, spawn, monsters);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                                   or System.ComponentModel.Win32Exception or ArgumentException or OverflowException
                                   or IndexOutOfRangeException or System.Text.Json.JsonException)
        {
            Console.WriteLine($"[gateway] {remote} could not prepare {map.Area} seed {map.Seed}: {e.GetType().Name}");
            return null;
        }
    }

    // A second portal can be taken while Auth is still assigning the first instance. Serialize the assignments
    // for this run only, and use the current instance rather than the one recorded when the portal was taken.
    static readonly ConditionalWeakTable<Poe2Waystones.MapRun, SemaphoreSlim> MapTransfers = new();

    internal static async Task<ControlResponse> TransferPoe2Map(string character, uint ticket, Poe2Endgame.OpenMap portal,
        Func<ControlRequest, Task<ControlResponse>> send)
    {
        var gate = MapTransfers.GetValue(portal.Run, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            if (Poe2Endgame.OpenOf(character) is not { } active || !ReferenceEquals(active.Run, portal.Run))
                return new() { Error = "map has been replaced" };
            var destination = await send(new()
            {
                Op = "transfer", Ticket = ticket, Area = active.Hash, Instance = active.Instance,
                New = active.Instance == 0, Seed = active.Instance == 0 ? active.Seed : 0
            });
            // The instance has expired: the same level again. Only when Auth says so: after any other failure (no answer in time)
            // the one left may still be there.
            if (destination.InstanceGone && active.Instance != 0)
                destination = await send(Poe2AfterExpiry(ticket, active.Hash, active.Seed));
            if (!destination.Ok) return destination;
            if (destination.Area != active.Hash || destination.Seed != active.Seed
                || Poe2Endgame.Entered(character, active.Hash, active.Seed, destination.Instance) is not { } current
                || !ReferenceEquals(current.Run, active.Run))
            {
                // Auth has already joined this instance. No client will receive its ticket to leave on disconnect.
                // Use the discarded destination's ticket so Auth can protect a newer visit to the same instance.
                if (destination.Ticket != 0 && !(await send(new() { Op = "leave", Ticket = destination.Ticket })).Ok)
                    Console.WriteLine("[gateway] could not release a superseded map assignment");
                return new() { Error = "map instance no longer matches this portal" };
            }
            return destination;
        }
        finally { gate.Release(); }
    }

    /// <summary>An endgame map the server could not generate sends the player back to the hub at once (wave 91 left 11 of
    /// the 154 maps failing), and the hub itself to the Act 1 camp; null elsewhere.</summary>
    internal static ushort? Poe2EndgameRescue(string remote, ushort hash, ServerLevelsPoe2.AreaData layout)
    {
        if (!Poe2Endgame.Enabled || layout.Source != "none" || !Poe2Areas.EndgameAreas.Any(a => a.Hash == hash)) return null;
        if ((Poe2Endgame.IsHub(hash) ? Poe2Areas.ById("G1_town") : Poe2Endgame.Hub) is not { } to) return null;
        Console.WriteLine($"[gateway] {remote} {Poe2AreaId(hash)} was not generated: sending the player to {to.Id}");
        return to.Hash;
    }
}
