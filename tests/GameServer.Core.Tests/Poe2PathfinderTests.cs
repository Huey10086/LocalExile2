using System.Text.Json;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>
/// The PoE2 client's path search (<see cref="Poe2Pathfinder"/>, 0x141edeb10) against the client's own machine code: the
/// vectors in <see cref="Poe2PathfinderVectors"/> are the client's search run under an emulator on generated walk grids
/// (scripts/re/poe2/pathfind_vectors.py, Steam build 26744644), the grid from the case's seed (<see cref="Grid"/>, the
/// script's generator), the start, goal, mover size, the bodies and the terrain's largest body; the client's waypoints,
/// its reached flag and its result. PORTING-POE2.md, "The client's monster path search".
/// </summary>
public class Poe2PathfinderTests
{
    /// <summary>pathfind_vectors.py's Lcg.</summary>
    sealed class Lcg(ulong seed)
    {
        ulong _x = unchecked(seed * 0x9E3779B97F4A7C15UL + 1);
        public int Next(int n)
        {
            _x = unchecked(_x * 6364136223846793005UL + 1442695040888963407UL);
            return (int)((_x >> 33) % (ulong)n);
        }
    }

    /// <summary>pathfind_vectors.py's grid: open ground (5) with rectangles of walls (0) and narrow ground (1–4).</summary>
    internal static byte[] Grid(int seed, int tiles)
    {
        var r = new Lcg((ulong)seed);
        int w = tiles * 23, h = w;
        var cells = new byte[w * h];
        Array.Fill(cells, (byte)5);
        int n = r.Next(40) + 30;
        for (int i = 0; i < n; i++)
        {
            int x0 = r.Next(w), y0 = r.Next(h), rw = r.Next(14) + 1, rh = r.Next(14) + 1, v = r.Next(9);
            if (v >= 5) v = 0;
            for (int y = y0; y < Math.Min(h, y0 + rh); y++)
                for (int x = x0; x < Math.Min(w, x0 + rw); x++)
                    cells[y * w + x] = (byte)v;
        }
        return cells;
    }

    internal sealed record Case(int Seed, int Tiles, int Size, int Gather, int[] Start, int[] Goal, BodyCase[] Bodies, Outcome Out);
    internal sealed record BodyCase(int X, int Y, int Size, int Secondary);
    internal sealed record Outcome(int Ok, int Reached, int[][] Path, int Fallback);

    internal static IReadOnlyList<Case> Cases()
    {
        var json = Environment.GetEnvironmentVariable("POE2_PATH_VECTORS") is { Length: > 0 } file ? File.ReadAllText(file) : Poe2PathfinderVectors.Json;
        return [.. JsonSerializer.Deserialize<Case[]>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!.Where(c => c.Out is not null)];
    }

    static Poe2Pathfinder.Result Run(Case c)
    {
        int w = c.Tiles * 23;
        var area = Poe2Pathfinder.Area.FromGrid(Grid(c.Seed, c.Tiles), w, w, c.Gather);
        var bodies = c.Bodies.Select(b => new Poe2Pathfinder.Body(b.X, b.Y, Math.Max(b.Size, b.Secondary))).ToList();
        return Poe2Pathfinder.Find(area, (c.Start[0], c.Start[1]), (c.Goal[0], c.Goal[1]), c.Size, c.Size, bodies);
    }

    static string Describe(IEnumerable<(int X, int Y)> path) => string.Join(" ", path.Select(p => $"{p.X},{p.Y}"));

    [Fact]
    public void JumpPointSearchMatchesTheClient() => Compare(c => c.Out.Fallback == 0);

    [Fact]
    public void OlderSearchMatchesTheClient() => Compare(c => c.Out.Fallback != 0);

    static void Compare(Func<Case, bool> which)
    {
        var bad = new List<string>();
        int n = 0;
        foreach (var c in Cases().Where(which))
        {
            n++;
            var got = Run(c);
            var want = c.Out.Path.Select(p => (p[0], p[1])).Reverse().ToList();
            if (got.Fallback != (c.Out.Fallback != 0) || !got.Waypoints.SequenceEqual(want) || got.Reached != (c.Out.Reached != 0) || got.Found != (c.Out.Ok != 0))
                bad.Add($"seed {c.Seed} {c.Start[0]},{c.Start[1]} -> {c.Goal[0]},{c.Goal[1]} size {c.Size}: want {Describe(want)} " +
                        $"reached {c.Out.Reached} ok {c.Out.Ok}, got {Describe(got.Waypoints)} reached {got.Reached} ok {got.Found} fallback {got.Fallback}");
        }
        Assert.True(n > 0);
        Assert.True(bad.Count == 0, $"{bad.Count} of {n}:\n" + string.Join("\n", bad.Take(15)));
    }

    // Small rooms of 69 x 69 cells, open where a rectangle is cut out of the rock.
    static byte[] Rooms(params (int X, int Y, int W, int H)[] open)
    {
        var cells = new byte[69 * 69];
        foreach (var (x0, y0, w, h) in open) for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) cells[y * 69 + x] = 5;
        return cells;
    }

    static HashSet<(int X, int Y)> Reachable(byte[] cells, (int X, int Y) from)
    {
        bool Open(int x, int y) => x >= 0 && y >= 0 && x < 69 && y < 69 && cells[y * 69 + x] != 0;
        var seen = new HashSet<(int X, int Y)> { from };
        var next = new Queue<(int X, int Y)>([from]);
        while (next.TryDequeue(out var c))
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (Open(c.X + dx, c.Y + dy) && Open(c.X + dx, c.Y) && Open(c.X, c.Y + dy) && seen.Add((c.X + dx, c.Y + dy))) next.Enqueue((c.X + dx, c.Y + dy));
        return seen;
    }

    [Fact]
    public void Both_searches_reach_in_narrow_dead_ends_what_a_full_flood_reaches()
    {
        var cases = new (string Name, byte[] Cells, (int X, int Y) Start, (int X, int Y) Goal)[]
        {
            // A corridor three cells wide into a dead end with one pocket to turn in, and back out of it to a side arm.
            ("pocket", Rooms((10, 30, 30, 3), (36, 26, 8, 11), (18, 30, 3, 20)), (42, 28), (19, 47)),
            ("into the pocket", Rooms((10, 30, 30, 3), (36, 26, 8, 11), (18, 30, 3, 20)), (19, 47), (42, 28)),
            ("sealed", Rooms((10, 30, 20, 3), (34, 28, 8, 8)), (12, 31), (38, 32)),
            ("detour", Rooms((10, 30, 12, 3), (24, 30, 12, 3), (18, 30, 3, 14), (18, 42, 12, 3), (27, 30, 3, 14)), (12, 31), (34, 31)),
            ("no detour", Rooms((10, 30, 12, 3), (24, 30, 12, 3)), (12, 31), (34, 31)),
        };
        int stopped = 0;
        foreach (var (name, cells, start, goal) in cases)
        {
            var flood = Reachable(cells, start);
            bool there = flood.Contains(goal);
            var area = Poe2Pathfinder.Area.FromGrid(cells, 69, 69);
            Poe2Pathfinder.Result Checked(Poe2Pathfinder.Result r)
            {
                Assert.Equal(start, r.Waypoints[0]);
                Assert.All(r.Waypoints.Zip(r.Waypoints.Skip(1)).SelectMany(l => Poe2Projectiles.LineCells(l.First, l.Second)), c => Assert.Contains(c, flood));
                if (r.Reached) Assert.Equal(goal, r.Waypoints[^1]);
                return r;
            }
            Assert.True(there == Checked(Poe2Pathfinder.Find(area, start, goal, 1, 1, monster: false)).Reached, name);
            Assert.True(there == Checked(Poe2Pathfinder.Find(area, start, goal, 1, 1)).Reached, name);
            Assert.True(there == Checked(Poe2Pathfinder.Older(area, start, goal, 1, 1, [], false, -1)).Reached, name);
            // A normal monster's older search ends after 100 steps: short of a goal it could reach, never at one it could not.
            bool near = Checked(Poe2Pathfinder.OlderSearch(area, start, goal, 1, 1, [], false)).Reached;
            Assert.True(there || !near, name);
            if (there && !near) stopped++;
        }
        Assert.Equal(3, stopped);
    }

    /// <summary>The searches keep the bodies by tile in arrays that are used again. They give what a table made anew gives, in the same order: for every tile round the
    /// start and far from it, for bodies everywhere, and after a search with more bodies than this one.</summary>
    [Fact]
    public void The_bodies_of_a_tile_are_those_of_a_table_made_anew()
    {
        var r = new Random(5);
        int seen = 0, far = 0;
        for (int round = 0; round < 300; round++)
        {
            var start = (X: r.Next(2000), Y: r.Next(2000));
            int around = round % 3 == 0 ? 2000 : 150;
            var bodies = Enumerable.Range(0, r.Next(200)).Select(_ => new Poe2Pathfinder.Body(Math.Max(0, start.X + r.Next(-around, around)), Math.Max(0, start.Y + r.Next(-around, around)), r.Next(12))).ToList();
            var table = bodies.ToLookup(b => (b.X / 23, b.Y / 23));
            var tiles = Poe2Pathfinder.TileBodies.Of(bodies, start);
            Assert.Equal(bodies.Count, tiles.Count);
            var asked = table.Select(g => g.Key).Concat(from x in Enumerable.Range(-12, 25) from y in Enumerable.Range(-12, 25) select (start.X / 23 + x, start.Y / 23 + y));
            foreach (var (tx, ty) in asked)
            {
                var found = new List<Poe2Pathfinder.Body>();
                for (int one = tiles.First(tx, ty); one != 0; one = tiles.Next(one, tx, ty)) found.Add(tiles[one]);
                Assert.Equal(table[(tx, ty)], found);
                seen += found.Count;
                if (Math.Abs(tx - start.X / 23) > 16) far += found.Count;
            }
        }
        Assert.True(seen > 10_000 && far > 1000, $"{seen}, {far}");
    }

    /// <summary>The searches' own line is the client's line, cell for cell.</summary>
    [Fact]
    public void The_cells_of_a_line_are_the_line()
    {
        for (int x = -40; x <= 40; x++)
            for (int y = -40; y <= 40; y++)
            {
                var cells = new List<(int X, int Y)>();
                foreach (var c in ClientPathfinder.Cells((7, 9), (7 + x, 9 + y))) cells.Add(c);
                Assert.Equal(ClientPathfinder.Line((7, 9), (7 + x, 9 + y)), cells);
            }
    }
}
