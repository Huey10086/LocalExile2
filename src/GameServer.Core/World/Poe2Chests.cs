using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The PoE2 chests and breakable containers of an area (PORTING-POE2.md, wave 68), from data/poe2/chests.json
/// (scripts/re/poe2/chests.py: the Chests rows and the captured .ot types with a Chest component, and ChestClusters).
/// Where they come from:
/// <list type="bullet">
/// <item><b>The level</b>: an .arm room line or a tile's .tmd record whose type is a chest. Clearfell's capture has one,
/// <c>Metadata/Terrain/Gallows/Act1/1_2/Objects/CampsiteChest</c> ("Abandoned Stash", room <c>campsite_03.arm</c>);
/// the Grelwood's the HagCauldron. Act 1
/// tiles hold a few more as .tmd records (the Grim Tangle's boulders, the canopy's wicker baskets and Ezomyte chests),
/// which the capture does not record (it hooks room lines only) and the generator will give
/// (<see cref="FromLevel"/>).</item>
/// <item><b>Scattered by the server</b> (<see cref="Scatter"/>): the kinds are the client's, from the .cht that the master
/// file of the area's graphs names (<see cref="Table.Areas"/>, Act 1). How many there are is as recorded on the official server
/// (<see cref="Seen"/>); in an area without a recording it is ours, as the unit of that file's numbers is not known: one chest per
/// <see cref="CellsPerChest"/> and one breakable cluster per <see cref="CellsPerCluster"/> walkable cells, on open ground away from the arrival and the exits.</item>
/// </list>
/// </summary>
public static class Poe2Chests
{
    public const string DefaultPath = "data/poe2/chests.json";

    /// <summary>A chest type as chests.py writes it.</summary>
    public sealed record ChestType(string Id, string[] Components, string? Model = null, string? Name = null, int? Row = null,
        int Drops = 1, bool Breakable = false, int MinLevel = 0, int MaxLevel = 100, string? Effects = null, string? Rarity = null,
        int ObjectSize = 1, bool OpensDestroys = false, JsonElement[][]? SharedStates = null, string[]? Ambiguous = null,
        JsonElement[][]? QuestFlagStates = null, int? ItemRarity = null, bool ClosesGround = false,
        bool Blocks = false, bool? Destroyed = null)
    {
        public IReadOnlyList<(string Name, int Value)> States =>
            [.. (SharedStates ?? []).Select(s => (s[0].GetString()!, s[1].GetInt32()))];

        /// <summary>The .ot chain's per_player_quest_flag_state_&lt;state&gt;_&lt;value&gt; rules (chests.py's
        /// "questFlagStates", written since 2026-12-03), or <see cref="KnownRules"/> for a file written before.</summary>
        public IReadOnlyList<(string State, int Value, string Flag)> Rules =>
            QuestFlagStates is { } rules ? [.. rules.Select(r => (r[0].GetString()!, r[1].GetInt32(), r[2].GetString()!))]
            : KnownRules.GetValueOrDefault(Id) ?? [];
    }

    /// <summary>The quest-flag state rules of the Act 1 chests that have one, for a chests.json written before
    /// "questFlagStates": Una's Lute Box (<c>Metadata/Chests/QuestChests/Una/Lutebox.ot</c>:
    /// <c>per_player_quest_flag_state_open_1 = "UnaLuteQuestDeliveredLute"</c>). The camp's and the Blacksmith's
    /// <c>open</c> (CampsiteChest.ot, BlacksmithChest.ot) are <c>define_shared_checkpoint_state</c>s with no rule.</summary>
    public static readonly IReadOnlyDictionary<string, (string State, int Value, string Flag)[]> KnownRules =
        new Dictionary<string, (string, int, string)[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Metadata/Chests/QuestChests/Una/Lutebox"] = [("open", 1, "UnaLuteQuestDeliveredLute")],
        };

    /// <summary>A ChestClusters row: between Min and Max of its chests (by weight, equal without), within Spread cells.</summary>
    public sealed record Cluster(string Id, string[] Chests, int[]? Weights = null, int Min = 1, int Max = 1, int Spread = 8);

    /// <summary>An area's scattered kinds as chests.py reads them from its .cht (<paramref name="Source"/>), with their weights.</summary>
    public sealed record AreaKinds(string Id, string[] Chests, int[] ChestWeights, string[] Clusters, int[] ClusterWeights, string? Source = null);

    /// <summary>The chests.json: <paramref name="Areas"/> is null in a file written before 2026-12-29 (<see cref="Pools"/> then).</summary>
    public sealed record Table(IReadOnlyDictionary<string, ChestType> Types, IReadOnlyDictionary<string, Cluster> Clusters,
        IReadOnlyDictionary<string, Pool>? Areas = null)
    {
        public static readonly Table Empty = new(new Dictionary<string, ChestType>(), new Dictionary<string, Cluster>());
    }

    sealed record File_(ChestType[] Types, Cluster[] Clusters, AreaKinds[]? Areas = null);

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The table, or <see cref="Table.Empty"/> without the file.</summary>
    public static Table Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Table.Empty;
        var f = JsonSerializer.Deserialize<File_>(File.ReadAllText(path), JsonOptions);
        return f is null ? Table.Empty : Parse(f.Types, f.Clusters, f.Areas);
    }

    public static Table Parse(IEnumerable<ChestType> types, IEnumerable<Cluster> clusters, IEnumerable<AreaKinds>? areas = null) => new(
        types.GroupBy(t => t.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase),
        clusters.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First()),
        areas?.ToDictionary(a => a.Id, a => new Pool(a.Chests, a.Clusters, a.ChestWeights, a.ClusterWeights)));

    /// <summary>The chest of a type at a cell: its model the placed one when given, else the type's.</summary>
    public static ChestObjectPoe2 Of(ChestType type, int x, int y, float rotation = 0, string? model = null, byte rarity = 0) =>
        new(type.Id, x, y, type.Components, rotation, model ?? type.Model)
        {
            // Mark the named landmark only when opened. Keep the ordinary chest, its position and its loot.
            QuestFlags = type.Id switch
            {
                "Metadata/Terrain/Gallows/Act5/5_3_1/Objects/StolenArtLandmarkChest" => ["Act5CisternStolenArtChestLooted"],
                "Metadata/Terrain/Gallows/Act5/5_8_2/Objects/SarcophagusLandmarkChest_Rare" => ["Act5BlightedCryptSarcophagusLooted"],
                _ => [],
            },
            ItemRarity = type.ItemRarity ?? 0, Breakable = type.Breakable, Drops = Math.Max(0, type.Drops), ObjectSize = Math.Max(1, type.ObjectSize),
            States = type.States, StateDefaults = type.States, Rarity = rarity, StateRules = type.Rules,
            BodySize = type.Blocks && !type.ClosesGround ? Math.Max(1, type.ObjectSize) : 0, OpeningDestroys = type.Destroyed ?? true,
        };

    /// <summary>A type's own rarity: Magic 1, Rare 2 (the .ot's Chest rarity), a *MagicAndRare row magic or rare (70/30,
    /// ours), else normal.</summary>
    public static byte RarityOf(ChestType type, Random random) => type.Rarity?.ToLowerInvariant() switch
    {
        "magic" => 1,
        "rare" => 2,
        "magicorrare" => (byte)(random.Next(100) < 70 ? 1 : 2),
        _ => 0,
    };

    /// <summary>Whether the server writes chests of this type: its components are known, and its .ot does not disagree
    /// with its InheritsFrom (HagCauldron).</summary>
    public static bool Writable(ChestType type) => ChestObjectPoe2.CanSerialize(type.Components) && type.Ambiguous is null;

    static readonly System.Text.RegularExpressions.Regex NamedPoint = new("^(?:force:)?(?:(magic|rare)[: ]?)?(Metadata/.+)$");

    /// <summary>What a room's named point places: its type and the rarity written before it, null without one. The rooms write
    /// "magic:Metadata/…", "magic Metadata/…" and "magicMetadata/…" alike, and so for rare. A point that names no object has no type.</summary>
    public static (string? Type, byte? Rarity) Named(string point) => NamedPoint.Match(point) is { Success: true } m
        ? (m.Groups[2].Value, m.Groups[1].Value switch { "magic" => 1, "rare" => 2, _ => null }) : (null, null);

    /// <summary>The level's chests: the placed objects (a capture's room lines, or the generator's room and tile objects) and the
    /// rooms' named points (<see cref="Named"/>) whose type is a writable chest, each once on its cell; one note per type left out.</summary>
    public static List<ChestObjectPoe2> FromLevel(IReadOnlyList<Poe2Areas.PlacedObject> objects, Table table, Random random,
        List<string>? notes = null)
    {
        var placed = new List<ChestObjectPoe2>();
        var skipped = new HashSet<string>();
        foreach (var o in objects)
        {
            var (named, given) = Named(o.Type);
            // The quest's own chests come with their item (Poe2QuestObjects.ChestsIn, Poe2TutorialChests).
            if (named is null || !table.Types.TryGetValue(named, out var t) || Poe2QuestObjects.Chests.ContainsKey(named)
                || named is Poe2TutorialChests.Offhand or Poe2TutorialChests.SkillGem) continue;
            if (placed.Any(c => c.TypePath == t.Id && c.GridX == o.X && c.GridY == o.Y)) continue;
            // A room's own strongbox (Landmark, StaticSpawns): its guards are the room's, which nothing here wakes.
            if (t.Components.Contains("TriggerableBlockage"))
            {
                if (skipped.Add(t.Id)) notes?.Add($"{t.Id}: a room's strongbox, left out (its guards are not known)");
                continue;
            }
            if (!Writable(t))
            {
                if (skipped.Add(t.Id)) notes?.Add(t.Ambiguous is not null
                    ? $"{t.Id}: its .ot ({string.Join(", ", t.Ambiguous)}) and InheritsFrom disagree; left out"
                    : $"{t.Id}: components {string.Join(", ", t.Components)} not written");
                continue;
            }
            placed.Add(Of(t, o.X, o.Y, o.Rotation, o.Model, given ?? RarityOf(t, random)) with { Height = o.Height, Pose = o.Pose });
        }
        return placed;
    }

    /// <summary>The placed chests whose model's Hull closes the ground, the quest's own among them: chests.py's "closesGround", the client's
    /// rule for a chest type (<c>0x1420cd210</c>, build 27491293). Opened or not, they stay; no pool scatters one of them.</summary>
    public static IEnumerable<ChestObjectPoe2> ClosingGround(IEnumerable<ChestObjectPoe2> chests, Table table) =>
        chests.Where(c => c.Model is not null && table.Types.TryGetValue(c.TypePath, out var t) && t.ClosesGround).DistinctBy(c => (c.TypePath, c.GridX, c.GridY));

    /// <summary>A room of the generated level (cells), to scatter in: the generator's .arm rooms when it gives them.</summary>
    public sealed record Room(int X, int Y, int Width, int Height);

    /// <summary>An area's scatter pool: the chests, and the breakable clusters (a ChestClusters row, or a chest type that stands alone), equally
    /// likely without weights.</summary>
    public sealed record Pool(IReadOnlyList<string> Chests, IReadOnlyList<string> Clusters,
        IReadOnlyList<int>? ChestWeights = null, IReadOnlyList<int>? ClusterWeights = null);

    /// <summary>The Act 1 outdoor pool: the mossy chests and trunks (their *MagicAndRare twins one time in five), the
    /// mossy boulders and the green Ezomyte figurines (ChestClusters MossyBoulders, FigurineGreen). Ours, for a chests.json
    /// without the areas' own kinds.</summary>
    public static readonly Pool Woods = new(
        ["Metadata/Chests/MossyChest11", "Metadata/Chests/MossyChest13", "Metadata/Chests/MossyChest14", "Metadata/Chests/MossyChest17",
         "Metadata/Chests/MossyChest20", "Metadata/Chests/MossyChest21", "Metadata/Chests/MossyChest26"],
        ["MossyBoulders", "FigurineGreen"]);

    /// <summary>The pools by WorldAreas Id without <see cref="Table.Areas"/> (areas not listed get no scattered chests).</summary>
    public static readonly IReadOnlyDictionary<string, Pool> Pools = new Dictionary<string, Pool>
    {
        ["G1_2"] = Woods, ["G1_4"] = Woods, ["G1_5"] = Woods, ["G1_6"] = Woods, ["G1_7"] = Woods,
    };

    /// <summary>Walkable cells per scattered chest and per breakable cluster, and the bounds of the counts, in an area that is not in
    /// <see cref="Seen"/> (ours).</summary>
    public const int CellsPerChest = 100000, CellsPerCluster = 40000, MaximumChests = 8, MaximumClusters = 16;

    /// <summary>A place a room names for a chest (<paramref name="List"/> <see cref="ChestList"/>) or a breakable cluster (<see cref="ClusterList"/>):
    /// a point without a name in that one of its lists. <paramref name="Room"/> is the room's ground.</summary>
    public readonly record struct Place(int X, int Y, float Angle, int List, Room Room);

    /// <summary>The lists of a room's points. Recorded on the official server (28 Dec, 1.0.1; the Grimtangle, the Cemetery, the Mausoleum, the
    /// Tomb of the Consort, Freythorn): the area's chests stand on points of the one, its pots round points of the other.</summary>
    public const int ChestList = 1, ClusterList = 2;

    /// <summary>What was seen of an area on the official server: <paramref name="Chests"/> and <paramref name="Clusters"/> on <paramref name="Cells"/>
    /// walkable cells that came into sight; or, <paramref name="ChestPlaces"/> given, on so many of the rooms' places in sight.</summary>
    public sealed record Sighting(int Chests, int Clusters, int Cells = 0, int ChestPlaces = 0, int ClusterPlaces = 0)
    {
        public bool AtPlaces => ChestPlaces > 0;
    }

    /// <summary>The areas recorded on the official server (27 and 28 Dec, 1.0.1), by WorldAreas Id. Things the level places itself are not
    /// counted, nor places in a room with an arrival or an exit: none of those held anything. G1_2 (three visits), G1_3, G1_4, G1_5 and G1_13_1
    /// (two) are sums, the others one visit. G1_4's two are nothing, and 2 chests and 3 clusters: one low density can give both. Not in it is what was not
    /// recorded: G1_10, G1_14 (its first steps only) and G1_15.</summary>
    public static readonly IReadOnlyDictionary<string, Sighting> Seen = new Dictionary<string, Sighting>
    {
        ["G1_2"] = new(6, 11, 1_867_532),
        ["G1_3"] = new(2, 0, 309_010),
        ["G1_4"] = new(2, 3, 1_253_426),
        ["G1_5"] = new(16, 17, 1_051_003),
        ["G1_6"] = new(4, 7, ChestPlaces: 18, ClusterPlaces: 19),
        ["G1_7"] = new(4, 1, ChestPlaces: 7, ClusterPlaces: 4),
        ["G1_8"] = new(4, 18, ChestPlaces: 18, ClusterPlaces: 40),
        ["G1_9"] = new(4, 24, ChestPlaces: 11, ClusterPlaces: 31),
        ["G1_11"] = new(0, 1, 690_300),
        ["G1_12"] = new(8, 0, ChestPlaces: 8, ClusterPlaces: 10),
        ["G1_13_1"] = new(2, 3, 1_243_649),
        ["G1_13_2"] = new(1, 0, 445_650),
    };

    /// <summary>How far a scattered chest stays from the arrival and the exits, and from another one (cells).</summary>
    public const int ClearOfArrival = 40, ClearOfChests = 20;

    /// <summary>The chance (percent) of a scattered chest being its *MagicAndRare twin (ours), where the area's kinds do not name the twin themselves.</summary>
    public const int MagicTwinPercent = 20;

    /// <summary>Scatters an area's pool over its walkable ground (inside <paramref name="rooms"/> when given): chests and
    /// breakable clusters, clear of <paramref name="clear"/> (the arrival, the exits) and of <paramref name="taken"/>
    /// (the level's own chests, the monsters). A kind that is a wall (Ogham Manor's chests) is left out: the server closes the ground under the
    /// level's own chests only. With <paramref name="seen"/> there are as many for the ground as were recorded, and where they stood
    /// at the rooms' <paramref name="places"/>, as large a share of these.</summary>
    public static List<ChestObjectPoe2> Scatter(Pool pool, Table table, Func<int, int, bool> walkable, int width, int height,
        int walkableCells, IReadOnlyList<(int X, int Y)> clear, Random random, IReadOnlyList<Room>? rooms = null,
        IReadOnlyList<(int X, int Y)>? taken = null, Sighting? seen = null, IReadOnlyList<Place>? places = null)
    {
        var placed = new List<ChestObjectPoe2>();
        if (width <= 0 || height <= 0) return placed;
        var others = new List<(int X, int Y)>(taken ?? []);
        ChestType? Loose(string id) => table.Types.GetValueOrDefault(id) is { ClosesGround: false } t && Writable(t) ? t : null;
        var chestTypes = Weighted(pool.Chests, pool.ChestWeights, Loose);
        var clusters = Weighted(pool.Clusters, pool.ClusterWeights, id => table.Clusters.GetValueOrDefault(id) ?? (Loose(id) is null ? null : new Cluster(id, [id])));

        (int X, int Y)? Spot(int radius, int clearOfOthers)
        {
            for (int tries = 0; tries < 400; tries++)
            {
                (int X, int Y) c;
                if (rooms is { Count: > 0 })
                {
                    var r = rooms[random.Next(rooms.Count)];
                    c = (r.X + random.Next(Math.Max(1, r.Width)), r.Y + random.Next(Math.Max(1, r.Height)));
                }
                else c = (random.Next(width), random.Next(height));
                if (!Open(walkable, c, radius) || clear.Any(p => Near(p, c, ClearOfArrival)) || others.Any(p => Near(p, c, clearOfOthers)))
                    continue;
                return c;
            }
            return null;
        }

        static int Share(int of, int part, int whole) => whole <= 0 ? 0 : (int)Math.Round((double)of * part / whole, MidpointRounding.AwayFromZero);
        // A level without places (none is known) falls back on the numbers of an area that was not recorded.
        bool atPlaces = seen is { AtPlaces: true } && places is { Count: > 0 };
        Place[] Filled(int list, int part, int whole)
        {
            Place[] free = [.. places!.Where(p => p.List == list && !clear.Any(c => c.X >= p.Room.X && c.X < p.Room.X + p.Room.Width && c.Y >= p.Room.Y && c.Y < p.Room.Y + p.Room.Height))];
            random.Shuffle(free);
            return free[..Math.Min(free.Length, Share(free.Length, part, whole))];
        }
        Place[] chestPlaces = atPlaces ? Filled(ChestList, seen!.Chests, seen.ChestPlaces) : [], clusterPlaces = atPlaces ? Filled(ClusterList, seen!.Clusters, seen.ClusterPlaces) : [];
        bool byGround = seen is { AtPlaces: false };

        int chests = chestTypes.Count == 0 ? 0 : atPlaces ? chestPlaces.Length : byGround ? Share(walkableCells, seen!.Chests, seen.Cells)
            : Math.Clamp(walkableCells / CellsPerChest, 1, MaximumChests);
        for (int i = 0; i < chests; i++)
        {
            if ((atPlaces ? (chestPlaces[i].X, chestPlaces[i].Y) : Spot(2, ClearOfChests)) is not { } c) break;
            var type = Pick(chestTypes, random);
            if (random.Next(100) < MagicTwinPercent && table.Types.GetValueOrDefault(type.Id + "MagicAndRare") is { } twin && Writable(twin)
                && !pool.Chests.Contains(twin.Id))
                type = twin;
            placed.Add(Of(type, c.X, c.Y, atPlaces ? chestPlaces[i].Angle : (float)(random.NextDouble() * Math.Tau), rarity: RarityOf(type, random)));
            others.Add(c);
        }
        int count = clusters.Count == 0 ? 0 : atPlaces ? clusterPlaces.Length : byGround ? Share(walkableCells, seen!.Clusters, seen.Cells)
            : Math.Clamp(walkableCells / CellsPerCluster, 1, MaximumClusters);
        for (int i = 0; i < count; i++)
        {
            var cluster = Pick(clusters, random);
            // A member left out loses its weight.
            var members = Weighted(cluster.Chests, cluster.Weights, Loose);
            if (members.Count == 0 || (atPlaces ? (clusterPlaces[i].X, clusterPlaces[i].Y) : Spot(2, ClearOfChests)) is not { } c) continue;
            others.Add(c);
            int n = random.Next(Math.Max(1, cluster.Min), Math.Max(cluster.Min, cluster.Max) + 1);
            // Round a room's place they lie as far off as the row's spread (recorded in the Mausoleum and the Tomb of the Consort).
            int spread = atPlaces ? Math.Clamp(cluster.Spread, 2, 14) : Math.Clamp(cluster.Spread / 2, 2, 8);
            for (int m = 0, tries = 0; m < n && tries < n * 30; tries++)
            {
                var at = (X: c.X + random.Next(-spread, spread + 1), Y: c.Y + random.Next(-spread, spread + 1));
                if (!Open(walkable, at, 1) || placed.Any(p => Math.Abs(p.GridX - at.X) < 2 && Math.Abs(p.GridY - at.Y) < 2)) continue;
                var type = Pick(members, random);
                placed.Add(Of(type, at.X, at.Y, (float)(random.NextDouble() * Math.Tau), rarity: RarityOf(type, random)));
                m++;
            }
        }
        return placed;
    }

    /// <summary>What <paramref name="ids"/> stand for, with the weights that line up with them (1 without); one that stands for nothing is left out.</summary>
    static List<(T Item, int Weight)> Weighted<T>(IReadOnlyList<string> ids, IReadOnlyList<int>? weights, Func<string, T?> find) where T : class =>
        [.. ids.Select((id, k) => (Item: find(id)!, Weight: weights is { Count: > 0 } && k < weights.Count ? Math.Max(0, weights[k]) : 1)).Where(e => e.Item is not null)];

    static T Pick<T>(IReadOnlyList<(T Item, int Weight)> of, Random random)
    {
        int total = of.Sum(e => e.Weight);
        if (total <= 0) return of[random.Next(of.Count)].Item;
        int roll = random.Next(total);
        foreach (var (item, weight) in of)
            if ((roll -= weight) < 0) return item;
        return of[^1].Item;
    }

    static bool Open(Func<int, int, bool> walkable, (int X, int Y) c, int r)
    {
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
                if (!walkable(c.X + dx, c.Y + dy)) return false;
        return true;
    }

    static bool Near((int X, int Y) a, (int X, int Y) b, int distance) =>
        (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y) < (long)distance * distance;

    /// <summary>An area's chests: the level's (<see cref="FromLevel"/>), then the pool scattered round them
    /// (<see cref="Scatter"/>) when the area has one and a walk map. The entry point for the captures now and for the
    /// generator's room and tile objects (with its rooms) later.</summary>
    public static List<ChestObjectPoe2> InArea(string areaId, IReadOnlyList<Poe2Areas.PlacedObject> objects, Table table,
        Func<int, int, bool>? walkable, int width, int height, int walkableCells, IReadOnlyList<(int X, int Y)> clear, Random random,
        IReadOnlyList<Room>? rooms = null, IReadOnlyList<(int X, int Y)>? taken = null, List<string>? notes = null, bool scatter = true,
        IReadOnlyList<Place>? places = null)
    {
        var chests = FromLevel(objects, table, random, notes);
        if (scatter && walkable is not null && (table.Areas ?? Pools).TryGetValue(areaId, out var pool))
            chests.AddRange(Scatter(pool, table, walkable, width, height, walkableCells, clear, random, rooms,
                [.. taken ?? [], .. chests.Select(c => (c.GridX, c.GridY))], Seen.GetValueOrDefault(areaId), places));
        return chests;
    }
}
