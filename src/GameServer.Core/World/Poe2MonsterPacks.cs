using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The monster packs the server spreads over a PoE2 area (data/poe2/monster-packs.json, written by
/// scripts/re/poe2/monster_varieties.py from MonsterPacks and MonsterPackEntries). The level generation places only the
/// scripted monsters (Clearfell's capture has three zombies, Grelwood's none); the real server spawns the packs itself.
/// How many packs, and where, is ours: one per <see cref="CellsPerPack"/> walkable cells, on open ground, away from the
/// arrival and the exits and from each other. Which row each pack is, and what it is made of, is the data's
/// (PORTING-POE2.md, wave 66): a row by its weight in the area, MinCount–MaxCount members by entry weight, its leader
/// (BossMonsters) at BossMonsterSpawnChance percent, and its AdditionalMonsters.
/// </summary>
public static class Poe2MonsterPacks
{
    public const string DefaultPath = "data/poe2/monster-packs.json";

    /// <summary>A pack row's leader: <see cref="Count"/> of <see cref="Varieties"/> (each picked evenly) at
    /// <see cref="Chance"/> percent (MonsterPacks BossMonsterSpawnChance, BossCount, BossMonsters).</summary>
    public sealed record Leader(int Chance, int Count, IReadOnlyList<string> Varieties);

    /// <summary>A MonsterPacks row: between Min and Max members, each a variety picked by weight; its weight among the
    /// area's rows, its leader, the additional members (AdditionalMonsters × AdditionalCounts, <see cref="AdditionalRule"/>), and whether
    /// it can be magic or rare (<see cref="Upgrade"/>: the row's bool at +0xa6, false on big single monsters, patrols
    /// and formations).</summary>
    public sealed record Pack(string Id, int Min, int Max, IReadOnlyList<(string Variety, int Weight)> Entries,
        int Weight = 1, Leader? Leader = null, IReadOnlyList<(string Variety, int Count)>? Additional = null, bool Upgrade = true);

    /// <summary>Walkable cells per pack, and the bounds of the count (ours; Clearfell gets about 20).</summary>
    public const int CellsPerPack = 12000, MinimumPacks = 4, MaximumPacks = 40;

    /// <summary>
    /// Whether the packs keep out of the rooms whose file says so (env <c>Game_POE2_QUIET_ROOMS</c>, on unless "0"): the .arm header's random monster
    /// flag, 0 in entrances, bosses' arenas and the like. Recorded on the official server, 27 and 28 Dec, 1.0.1: of 2412 monsters in packs of 20 levels
    /// of Act 1 29 stood in such rooms, where their share of the ground would have had 299. A graph node's "killzone=N" is not such a rule: packs stood
    /// 8 to 50 cells from rooms whose N tiles would be 92 or 138.
    /// </summary>
    public static bool QuietRooms { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_QUIET_ROOMS") != "0";

    /// <summary>
    /// The number of monsters in an area's packs, by its row's <paramref name="number"/>. The Riverbank (G1_1) has 27, not 60: seen once, in 18 packs,
    /// 28 Dec, 1.0.1, and exact, as the server numbers a pack's members one after another. Why is not known: 13 other levels had 0.85 to 1.11 of theirs,
    /// and the rooms its packs keep out of are less than a quarter of its ground.
    /// </summary>
    public static int MonstersOf(string? area, int number) => RiverbankPacks && area == "G1_1" && number > 0 ? Math.Min(27, number) : number;

    /// <summary>Env <c>Game_POE2_RIVERBANK_PACKS</c>, on unless "0": <see cref="MonstersOf"/>.</summary>
    public static bool RiverbankPacks { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RIVERBANK_PACKS") != "0";

    /// <summary>How far a pack starts from the arrival and the exits, from another pack, and how far its members
    /// stand from its centre (cells).</summary>
    public const int ClearOfArrival = 60, ClearOfPacks = 35, PackRadius = 6;

    /// <summary>Whether the packs lie as the official server's do (env <c>Game_POE2_PACK_SPREAD</c>, on unless "0": within <see cref="PackRadius"/>
    /// cells to each side, <see cref="ClearOfPacks"/> from each other).</summary>
    public static bool Spread { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PACK_SPREAD") != "0";

    /// <summary>Each member's distance from the middle of its pack is even between 0 and <see cref="SpreadRadius"/> cells, in any direction, with
    /// <see cref="MembersApart"/> cells or more between any two. Fitted to 398 whole packs of two to ten recorded on the official server (28 and
    /// 27 Dec, 1.0.1, area levels 2 to 13): 2,619 distances between two members differ from it by 0.04 at most (Kolmogorov-Smirnov; the
    /// next best, evenly over a disc of 21 cells, 0.07), and the least of them is 6.0. The middles of 607 packs were 16 cells apart or more in
    /// 99 of 100. No table of the client has the numbers; packs with a PackFormation were not among those.</summary>
    public const int SpreadRadius = 26, MembersApart = 6, SpreadClearOfPacks = 16;

    /// <summary>Whether an area has as many monsters as its row says (<see cref="Poe2MonsterRarity.AreaRules.Monsters"/>; env
    /// <c>Game_POE2_PACK_NUMBER</c>, on unless "0": by its size alone).</summary>
    public static bool ByAreaNumber { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PACK_NUMBER") != "0";

    /// <summary>Whether packs get their leaders and additional members (<c>Game_POE2_PACK_EXTRAS=0</c>: only the
    /// MinCount–MaxCount entries, as before wave 66).</summary>
    public static bool Extras { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PACK_EXTRAS") != "0";

    /// <summary>What a row's AdditionalMonsters and AdditionalCounts mean (<c>Game_POE2_PACK_EXTRAS</c> = all, one or none). The table
    /// speaks against All: 352 of the 375 rows with a leader chance of 1-99 % name that leader here again, whole rosters stand
    /// here with 10 at one kind and 1 at the others, and 36 rows name a monster twice with other numbers, as weights would
    /// (PORTING-POE2.md, wave 66). When the draw is made is in no table. None is what the official server showed
    /// (recorded once, 27 Dec 2026): in 73 ordinary packs whose rows have some there was never one, and both rares of such rows were one.</summary>
    public enum AdditionalRule
    {
        /// <summary>Every pack has all of them, each as often as its number says.</summary>
        All,
        /// <summary>One, drawn by the numbers as weights, joins every pack.</summary>
        One,
        /// <summary>The one drawn is the rare monster of a pack that gets one; other packs have none. A row without random members is
        /// the one drawn.</summary>
        None,
    }

    public static AdditionalRule Additions { get; set; } = RuleOf(Environment.GetEnvironmentVariable("Game_POE2_PACK_EXTRAS"));
    public static AdditionalRule RuleOf(string? setting) => setting?.Trim().ToLowerInvariant() switch
    {
        "all" => AdditionalRule.All,
        "none" => AdditionalRule.None,
        "one" or "1" => AdditionalRule.One,
        _ => AdditionalRule.None,
    };

    /// <summary>The packs by WorldAreas id; empty without the file.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<Pack>> Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return new Dictionary<string, IReadOnlyList<Pack>>();
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var areas = new Dictionary<string, IReadOnlyList<Pack>>();
        foreach (var area in doc.RootElement.EnumerateObject())
            areas[area.Name] = [.. area.Value.EnumerateArray().Select(Read)];
        return areas;
    }

    /// <summary>The later acts' packs (wave 99: `POE2_LATER_ACTS=1 monster_varieties.py` writes them apart), read only
    /// with Game_POE2_LATER_ACTS=1.</summary>
    public const string LaterPath = "data/poe2/monster-packs-later.json";

    /// <summary>The endgame maps' packs (EndgameMaps.MonsterPacks; `POE2_ENDGAME=1 monster_varieties.py`), read only with
    /// Game_POE2_ENDGAME=1.</summary>
    public const string EndgamePath = "data/poe2/monster-packs-endgame.json";

    /// <summary>Act 1's packs with the later file's areas added; an area both have keeps Act 1's.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<Pack>> WithLater(IReadOnlyDictionary<string, IReadOnlyList<Pack>> act1,
        IReadOnlyDictionary<string, IReadOnlyList<Pack>> later)
    {
        var merged = new Dictionary<string, IReadOnlyList<Pack>>(act1);
        foreach (var (area, packs) in later) merged.TryAdd(area, packs);
        return merged;
    }

    internal static Pack Read(JsonElement p)
    {
        static string MemberId(JsonElement value)
        {
            string? id = value.GetString();
            return !string.IsNullOrWhiteSpace(id) ? id : throw new JsonException("A pack member needs a variety id.");
        }

        var entries = p.GetProperty("entries");
        if (entries.GetArrayLength() == 0) throw new JsonException("A monster pack needs at least one entry.");
        Leader? leader = p.TryGetProperty("leader", out var l)
            ? new(l.GetProperty("chance").GetInt32(), l.GetProperty("count").GetInt32(),
                [.. l.GetProperty("varieties").EnumerateArray().Select(MemberId)])
            : null;
        IReadOnlyList<(string, int)>? additional = p.TryGetProperty("additional", out var a)
            ? [.. a.EnumerateArray().Select(e => (MemberId(e[0]), e[1].GetInt32()))]
            : null;
        return new(p.GetProperty("id").GetString()!, p.GetProperty("min").GetInt32(), p.GetProperty("max").GetInt32(),
            [.. entries.EnumerateArray().Select(e => (MemberId(e[0]), e[1].GetInt32()))],
            p.TryGetProperty("weight", out var w) ? w.GetInt32() : 1, leader, additional,
            !p.TryGetProperty("upgrade", out var u) || u.GetBoolean());
    }

    /// <summary>The packs' members as placed objects, which <see cref="Poe2Monsters.InArea"/> makes monsters of.</summary>
    /// <param name="walkableCells">The walk map's walkable cell count: the number of packs follows it.</param>
    /// <param name="clear">The arrival and the exits: no pack starts near them.</param>
    /// <param name="packOf">Filled, when given, with each placed member's pack (0, 1, ... in placing order).</param>
    /// <param name="rows">Filled, when given, with each pack's row (by pack index).</param>
    /// <param name="keepOut">Where no pack's centre may be (<see cref="Poe2IntroClear"/>).</param>
    /// <param name="sizeOf">A variety's body size: no member starts inside another's body, where the client would refuse it
    /// every step (<see cref="Poe2Bodies.Blocks"/>). A pack too large for its radius stands that much wider.</param>
    /// <param name="companions">Filled, when given, with whether each placed member is the additional one drawn for its pack
    /// (never with <see cref="AdditionalRule.All"/>). With <see cref="AdditionalRule.None"/> the caller then keeps it only in a
    /// pack with a rare (<see cref="Poe2MonsterRarity.Companions"/>); without the list it is left out here.</param>
    /// <param name="monsters">How many monsters the packs have together (<see cref="Poe2MonsterRarity.AreaRules.Monsters"/>): packs are added until
    /// there are as many; 0: by the walkable cells.</param>
    /// <remarks>Every rule draws the same dice: what One and None leave out is placed like the rest and then taken away, so a
    /// fixed seed has the same packs, rows, members and places under each.</remarks>
    public static List<Poe2Areas.PlacedObject> Place(IReadOnlyList<Pack> packs, Func<int, int, bool> walkable, int width,
        int height, int walkableCells, IReadOnlyList<(int X, int Y)> clear, Random random, List<int>? packOf = null,
        List<Pack>? rows = null, Func<int, int, bool>? keepOut = null, Func<string, int>? sizeOf = null,
        List<bool>? companions = null, int monsters = 0)
    {
        var placed = new List<Poe2Areas.PlacedObject>();
        if (packs.Count == 0 || width <= 0 || height <= 0) return placed;
        int count = monsters > 0 ? Math.Max(monsters, MinimumPacks) : Math.Clamp(walkableCells / CellsPerPack, MinimumPacks, MaximumPacks), there = 0;
        var centres = new List<(int X, int Y)>();
        var stays = new List<(int Pack, bool Stays, bool Companion)>();
        for (int tries = 0; (monsters > 0 ? there < monsters : centres.Count < count) && tries < count * 400; tries++)
        {
            var c = (X: random.Next(width), Y: random.Next(height));
            if (!Open(walkable, c, 3) || clear.Any(p => Near(p, c, ClearOfArrival)) || centres.Any(p => Near(p, c, Spread ? SpreadClearOfPacks : ClearOfPacks))
                || keepOut?.Invoke(c.X, c.Y) == true)
                continue;
            centres.Add(c);
            var pack = PickRow(packs, random);
            rows?.Add(pack);
            var members = Everyone(pack, random, out int own);
            int drawn = Drawn(pack, own, Salt(c)), before = placed.Count;
            for (int m = 0, spots = 0; m < members.Count && spots < members.Count * 30; spots++)
            {
                int radius = (Spread ? SpreadRadius : PackRadius) + (sizeOf is null ? 0 : spots / 10), size = sizeOf?.Invoke(members[m]) ?? 0;
                (int X, int Y) at;
                if (Spread)
                {
                    double far = random.NextDouble() * radius, angle = random.NextDouble() * Math.Tau;
                    at = (c.X + (int)Math.Round(Math.Cos(angle) * far), c.Y + (int)Math.Round(Math.Sin(angle) * far));
                    // The centre keeps its distance from the arrival and from closed ground for a pack of PackRadius: a farther member does itself.
                    if (clear.Any(p => Near(p, at, ClearOfArrival - PackRadius)) || keepOut?.Invoke(at.X, at.Y) == true) continue;
                    // On narrow ground, where no such place is found, only the bodies count.
                    if (spots < members.Count * 20 && placed.Skip(before).Any(o => Near((o.X, o.Y), at, MembersApart))) continue;
                }
                else at = (c.X + random.Next(-radius, radius + 1), c.Y + random.Next(-radius, radius + 1));
                if (!Open(walkable, at, 1) || placed.Any(o => o.X == at.X && o.Y == at.Y
                    || sizeOf is not null && Poe2Bodies.Blocks(at, size, new(o.X, o.Y, sizeOf(o.Type))))) continue;
                placed.Add(new(members[m], null, null, at.X, at.Y, (float)(random.NextDouble() * Math.Tau)));
                bool companion = Additions != AdditionalRule.All && m == drawn;
                stays.Add((centres.Count - 1, Additions == AdditionalRule.All || m < own || companion && (Additions == AdditionalRule.One || own == 0 || companions is not null), companion));
                m++;
                if (stays[^1].Stays && !(companion && Additions == AdditionalRule.None && own > 0)) there++;
            }
        }
        packOf?.AddRange(stays.Where(s => s.Stays).Select(s => s.Pack));
        companions?.AddRange(stays.Where(s => s.Stays).Select(s => s.Companion));
        return [.. placed.Where((_, i) => stays[i].Stays)];
    }

    /// <summary>The walk map of what a player who comes in at <paramref name="from"/> reaches on foot and by the
    /// <paramref name="ways"/> within the area, each once its near end is reached. Who takes a way, or comes in beside the
    /// ground, stands on the walkable cell nearest to it.</summary>
    public static Func<int, int, bool> Reached(Func<int, int, bool> walkable, int width, int height, (int X, int Y) from,
        IEnumerable<((int X, int Y) From, (int X, int Y) To)> ways, out int cells)
    {
        var reached = new bool[width * height];
        var next = new Queue<(int X, int Y)>();
        int count = 0;
        void Visit(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height || reached[y * width + x] || !walkable(x, y)) return;
            reached[y * width + x] = true;
            count++;
            next.Enqueue((x, y));
        }
        bool Reaches((int X, int Y) c) => c.X >= 0 && c.Y >= 0 && c.X < width && c.Y < height && reached[c.Y * width + c.X];
        (int X, int Y) Ground((int X, int Y) c) => InstanceSessionPoe2.ExitTrigger(c.X, c.Y, walkable);
        var left = ways.Select(w => (From: Ground(w.From), To: Ground(w.To))).ToList();
        for ((int X, int Y)? start = Ground(from); start is { } s;)
        {
            Visit(s.X, s.Y);
            while (next.TryDequeue(out var c))
            {
                Visit(c.X + 1, c.Y); Visit(c.X - 1, c.Y); Visit(c.X, c.Y + 1); Visit(c.X, c.Y - 1);
            }
            int way = left.FindIndex(w => Reaches(w.From));
            start = way < 0 ? null : left[way].To;
            if (way >= 0) left.RemoveAt(way);
        }
        cells = count;
        return (x, y) => Reaches((x, y));
    }

    /// <summary>One pack's varieties: MinCount–MaxCount entries by weight (none when both are 0: G1-mudgolem is
    /// its additional member alone), then (with <see cref="Extras"/>) its leader at its chance and its additional
    /// members, by <see cref="Additions"/>.</summary>
    /// <param name="salt">Where the pack stands (<see cref="Salt"/>): draws the additional one without a die of
    /// <paramref name="random"/>, so what is rolled after it stays the same under each rule.</param>
    public static List<string> Members(Pack pack, Random random, uint salt = 0)
    {
        var all = Everyone(pack, random, out int own);
        if (Additions == AdditionalRule.All || own == all.Count) return all;
        int drawn = Drawn(pack, own, salt);
        return Additions == AdditionalRule.One || own == 0 ? [.. all.Take(own), all[drawn]] : [.. all.Take(own)];
    }

    /// <summary>A place as the salt of a draw, well mixed: neighbours differ in every bit.</summary>
    public static uint Salt((int X, int Y) at, int number = 0)
    {
        uint h = unchecked((uint)at.X * 73856093u ^ (uint)at.Y * 19349663u ^ (uint)number * 83492791u);
        h = unchecked((h ^ h >> 16) * 0x45d9f3bu);
        h = unchecked((h ^ h >> 16) * 0x45d9f3bu);
        return h ^ h >> 16;
    }

    // The index, among the members, of the additional one the weights draw; -1 without any.
    static int Drawn(Pack pack, int own, uint salt)
    {
        int total = Extras ? pack.Additional?.Sum(a => a.Count) ?? 0 : 0;
        return total <= 0 ? -1 : own + (int)(salt % (uint)total);
    }

    // As AdditionalRule.All has them: the random members and the leader (own of them), then every additional one.
    static List<string> Everyone(Pack pack, Random random, out int own)
    {
        int n = random.Next(pack.Min, Math.Max(pack.Min, pack.Max) + 1);
        var members = new List<string>();
        for (int i = 0; i < n; i++) members.Add(Pick(pack.Entries, random));
        own = members.Count;
        if (!Extras) return members;
        if (pack.Leader is { Varieties.Count: > 0 } leader && random.Next(100) < leader.Chance)
            for (int i = 0; i < leader.Count; i++) members.Add(leader.Varieties[random.Next(leader.Varieties.Count)]);
        own = members.Count;
        foreach (var (variety, extra) in pack.Additional ?? [])
            for (int i = 0; i < extra; i++) members.Add(variety);
        return members;
    }

    static Pack PickRow(IReadOnlyList<Pack> packs, Random random)
    {
        int total = packs.Sum(p => Math.Max(0, p.Weight));
        if (total <= 0) return packs[random.Next(packs.Count)];
        int roll = random.Next(total);
        foreach (var p in packs)
            if ((roll -= Math.Max(0, p.Weight)) < 0) return p;
        return packs[^1];
    }

    // Walkable around the cell (radius r): not against a wall, where the client would push the monster out.
    internal static bool Open(Func<int, int, bool> walkable, (int X, int Y) c, int r)
    {
        for (int dy = -r; dy <= r; dy++)
            for (int dx = -r; dx <= r; dx++)
                if (!walkable(c.X + dx, c.Y + dy)) return false;
        return true;
    }

    static bool Near((int X, int Y) a, (int X, int Y) b, int distance) =>
        (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y) < (long)distance * distance;

    static string Pick(IReadOnlyList<(string Variety, int Weight)> entries, Random random)
    {
        int roll = random.Next(entries.Sum(e => e.Weight));
        foreach (var (variety, weight) in entries)
            if ((roll -= weight) < 0) return variety;
        return entries[^1].Variety;
    }
}
