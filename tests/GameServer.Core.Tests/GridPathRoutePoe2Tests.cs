using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The chase's route search keeps what it knows of the map's cells (PORTING-POE2.md, "The chase's route"): the routes
/// stay those of the plain search written out here, and the map is asked once a cell.</summary>
public class GridPathRoutePoe2Tests
{
    [Fact]
    public void The_routes_are_the_plain_searchs()
    {
        var random = new Random(7);
        for (int map = 0; map < 40; map++)
        {
            const int Side = 90;
            var open = new bool[Side, Side];
            for (int x = 0; x < Side; x++) for (int y = 0; y < Side; y++) open[x, y] = random.Next(100) >= map % 4 * 12;
            bool Walkable(int x, int y) => (uint)x < Side && (uint)y < Side && open[x, y];
            for (int k = 0; k < 10; k++)
            {
                var (from, to, stop) = ((random.Next(Side), random.Next(Side)), (random.Next(-5, Side + 5), random.Next(-5, Side + 5)), random.Next(10));
                int nodes = random.Next(3) == 0 ? 200 : 12000;
                Assert.Equal(Plain(Walkable, from, to, stop, nodes), GridPath.Route(Walkable, from, to, stop, nodes));
            }
        }
    }

    [Fact]
    public void A_search_that_finds_no_way_asks_the_map_once_a_cell()
    {
        int asked = 0;
        var seen = new HashSet<(int, int)>();
        // The target stands behind a wall, so the search goes on to its last expansion.
        GridPath.Route((x, y) => { asked++; seen.Add((x, y)); return x != 50; }, (0, 0), (60, 0), 1);
        Assert.InRange(asked, 1_000, 20_000);
        Assert.Equal(seen.Count, asked);
    }

    static List<(int X, int Y)> Plain(Func<int, int, bool> walkable, (int X, int Y) from, (int X, int Y) to, double stop, int maxNodes)
    {
        int H((int X, int Y) c)
        {
            int dx = Math.Abs(c.X - to.X), dy = Math.Abs(c.Y - to.Y);
            return 10 * Math.Max(dx, dy) + 4 * Math.Min(dx, dy);
        }
        var around = (from dy in Enumerable.Range(-1, 3) from dx in Enumerable.Range(-1, 3) select (X: dx, Y: dy)).ToList();
        var cost = new Dictionary<(int X, int Y), int> { [from] = 0 };
        var parent = new Dictionary<(int X, int Y), (int X, int Y)>();
        var open = new PriorityQueue<(int X, int Y), int>();
        open.Enqueue(from, H(from));
        var nearest = from;
        for (int expanded = 0; expanded < maxNodes && open.TryDequeue(out var c, out _); expanded++)
        {
            if (Math.Sqrt((c.X - to.X) * (c.X - to.X) + (c.Y - to.Y) * (c.Y - to.Y)) <= stop) { nearest = c; break; }
            if (H(c) < H(nearest)) nearest = c;
            foreach (var (dx, dy) in around)
            {
                var n = (X: c.X + dx, Y: c.Y + dy);
                bool diagonal = dx != 0 && dy != 0;
                if (n == c || !walkable(n.X, n.Y) || diagonal && !(walkable(n.X, c.Y) && walkable(c.X, n.Y))) continue;
                int g = cost[c] + (diagonal ? 14 : 10) + (around.Any(a => !walkable(n.X + a.X, n.Y + a.Y)) ? 8 : 0);
                if (cost.TryGetValue(n, out int old) && old <= g) continue;
                (cost[n], parent[n]) = (g, c);
                open.Enqueue(n, g + H(n));
            }
        }
        var route = new List<(int X, int Y)> { nearest };
        while (route[^1] != from && parent.TryGetValue(route[^1], out var p)) route.Add(p);
        route.Reverse();
        return route;
    }
}
