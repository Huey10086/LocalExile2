using System.Collections.Concurrent;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// PoE2 chests and breakables (PORTING-POE2.md, wave 68): the level's own (the capture's room lines now, the generator's
// room and tile objects later) and the area's pool scattered by the server, from data/poe2/chests.json
// (scripts/re/poe2/chests.py). Their blob is not seen live yet, so they are sent only with Game_POE2_CHESTS=1.
partial class Program
{
    /// <summary>Game_POE2_CHESTS=1 sends the area's chests; off (the default) none, so an unverified blob cannot stop the
    /// area loading. Game_POE2_CHEST_SCATTER=0 keeps only the level's own chests; Game_POE2_CHEST_RARITY=1 writes a magic or rare chest's rarity in its
    /// ObjectMagicProperties.</summary>
    static bool Poe2ChestsOn = Environment.GetEnvironmentVariable("Game_POE2_CHESTS") == "1";
    static bool Poe2ChestScatter = Environment.GetEnvironmentVariable("Game_POE2_CHEST_SCATTER") != "0";
    static bool Poe2ChestRarity = Environment.GetEnvironmentVariable("Game_POE2_CHEST_RARITY") == "1";

    static readonly Lazy<Poe2Chests.Table> Poe2ChestTable = new(() => Poe2Chests.Load());

    // The chests of each area instance as its first entry rolled them, and the opened ones by type and cell, kept while the Gateway
    // runs. Rolled again they would differ: they keep clear of the arrival and the monsters, which change from entry to entry. The
    // quest chests come to the list at each entry by the character's flags, so an opened one is not known by its position.
    static readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<ChestObjectPoe2>>> Poe2RolledChests = new();
    static readonly ConcurrentDictionary<string, HashSet<(string Type, int X, int Y)>> Poe2OpenedChests = new();

    /// <summary>The instance's chests: what <paramref name="roll"/> gave at its first entry.</summary>
    internal static IReadOnlyList<ChestObjectPoe2> Poe2InstanceChests(string instanceKey, Func<IReadOnlyList<ChestObjectPoe2>> roll) =>
        Poe2RolledChests.GetOrAdd(instanceKey, _ => new(roll)).Value;

    /// <summary>The positions in <paramref name="chests"/> of those opened in the instance before.</summary>
    internal static int[] Poe2OpenedOf(string instanceKey, IReadOnlyList<ChestObjectPoe2> chests) =>
        Poe2OpenedChests.TryGetValue(instanceKey, out var opened) ? [.. Enumerable.Range(0, chests.Count).Where(i => opened.Contains(Poe2ChestAt(chests[i])))] : [];

    internal static void Poe2KeepOpened(string instanceKey, IReadOnlyList<ChestObjectPoe2> chests, IEnumerable<int> opened) =>
        Poe2OpenedChests[instanceKey] = [.. opened.Select(i => Poe2ChestAt(chests[i]))];

    static (string, int, int) Poe2ChestAt(ChestObjectPoe2 c) => (c.TypePath, c.GridX, c.GridY);

    // An area instance in this process's memories. When it was made is in it because an Auth that started again counts its
    // instances from 1 again.
    static string Poe2InstanceKey(ushort area, ulong instance, long created) => $"{area:x4}|{instance}|{created}";

    /// <summary>Everything of a level that can be a chest: its objects, its tiles' chests and its rooms' named points (most landmark
    /// chests are such a point, often with a rarity before it).</summary>
    internal static IReadOnlyList<Poe2Areas.PlacedObject> Poe2ChestPlaces(IReadOnlyList<Poe2Areas.PlacedObject> objects, ServerLevelsPoe2.AreaData layout) =>
        [.. Poe2Areas.WithTileNpcs(objects, layout.TileChests),
            .. layout.Points.Select(p => new Poe2Areas.PlacedObject(p.Name, null, p.Room, p.X, p.Y, p.Angle))];

    /// <summary>The area instance's chests: none unless Game_POE2_CHESTS=1. The server scatters its own over the level it serves.</summary>
    static IReadOnlyList<ChestObjectPoe2> Poe2AreaChests(string remote, ushort hash, uint seed, ulong instance,
        IReadOnlyList<Poe2Areas.PlacedObject> objects, ServerLevelsPoe2.AreaData layout, IReadOnlyList<(int X, int Y)> clear,
        IReadOnlyList<(int X, int Y)> taken, IReadOnlyList<Poe2Chests.Room>? rooms = null)
    {
        if (!Poe2ChestsOn) return [];
        string id = Poe2AreaId(hash);
        var table = Poe2ChestTable.Value;
        if (table.Types.Count == 0)
        {
            Console.WriteLine($"[gateway] {remote} no {Poe2Chests.DefaultPath}: no chests (scripts/re/poe2/chests.py)");
            return [];
        }
        var notes = new List<string>();
        var chests = Poe2RollChests(id, objects, layout, table, clear, new Random(ServerRandom.Seed(hash, seed, instance)), rooms, taken ?? [], notes, Poe2ChestScatter);
        if (Poe2ChestRarity) chests = [.. chests.Select(c => c with { SendRarity = true })];
        foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {id}: {note}");
        Console.WriteLine($"[gateway] {remote} {id}: {chests.Count} chests " +
            string.Join(", ", chests.Select(c => $"{c.TypePath.Split('/')[^1]}{(c.Rarity switch { 1 => " (magic)", 2 => " (rare)", _ => "" })} ({c.GridX}, {c.GridY})")));
        return chests;
    }

    /// <summary>The chests of a level: its own and those scattered over its walkable cells.</summary>
    internal static List<ChestObjectPoe2> Poe2RollChests(string id, IReadOnlyList<Poe2Areas.PlacedObject> objects, ServerLevelsPoe2.AreaData layout, Poe2Chests.Table table,
        IReadOnlyList<(int X, int Y)> clear, Random random, IReadOnlyList<Poe2Chests.Room>? rooms, IReadOnlyList<(int X, int Y)> taken, List<string>? notes, bool scatter)
    {
        int cells = layout.Cells?.Count(c => c >= 1) ?? 0;
        return Poe2Chests.InArea(id, objects, table, layout.Walkable, layout.Width, layout.Height, cells, clear, random, rooms, taken, notes, scatter && cells > 0,
            [.. layout.Points.Where(p => p.Name.Length == 0).Select(p => new Poe2Chests.Place(p.X, p.Y, p.Angle, p.Section, new(p.Ground.X, p.Ground.Y, p.Ground.Width, p.Ground.Height)))]);
    }
}
