namespace GameServer.Core.World;

/// <summary>
/// A path on an area's walk map for the server's monsters (PORTING-POE2.md, "A later client"). The client walks a monster
/// told a direction (S→C 0x64) with its own collision; a server that sent it straight at the player had it stop at walls
/// the server's estimate went through, and the two drifted apart (a Rotting Guard stuck on a wall, 79 cells off, live
/// 2026-11-29). So the server routes round the walls, a little away from them, and sends the direction to the farthest
/// point of the route it can see in a straight line.
/// </summary>
public static class GridPath
{
    const int Straight = 10, Diagonal = 14, NearWall = 8;

    /// <summary>The cell to walk to next on the way from <paramref name="from"/> to within <paramref name="stop"/> cells of
    /// <paramref name="to"/>: the farthest cell of the route, at most <paramref name="lookAhead"/> steps on, in a clear
    /// straight line from <paramref name="from"/>. <paramref name="from"/> itself when it is already there or no route is
    /// found within <paramref name="maxNodes"/> expansions (the route towards the nearest cell reached then). With a
    /// <paramref name="body"/> radius (cells) the line is clear only when the body's two sides pass as well: the client
    /// collides the whole body, so a line that grazes a corner stopped it there.</summary>
    public static (int X, int Y) Next(Func<int, int, bool> walkable, (int X, int Y) from, (int X, int Y) to, double stop,
        int lookAhead = 16, int maxNodes = 12000, double body = 0)
    {
        var route = Route(walkable, from, to, stop, maxNodes);
        if (route.Count < 2) return from;
        var best = route[1];
        for (int k = 2; k < route.Count && k <= lookAhead; k++)
        {
            if (!Clear(walkable, from, route[k]) || body > 0 && !ClearSides(walkable, from, route[k], body)) break;
            best = route[k];
        }
        return best;
    }

    /// <summary>The route (from first) by A* over 8 neighbours: no corner cutting, cells next to a wall cost more. Ends
    /// within <paramref name="stop"/> cells of <paramref name="to"/>, or at the cell nearest to it reached.</summary>
    public static List<(int X, int Y)> Route(Func<int, int, bool> walkable, (int X, int Y) from, (int X, int Y) to, double stop,
        int maxNodes = 12000)
    {
        var cells = t_cells ??= new();
        cells.Begin(walkable);
        int H((int X, int Y) c)
        {
            int dx = Math.Abs(c.X - to.X), dy = Math.Abs(c.Y - to.Y);
            return Straight * Math.Max(dx, dy) + (Diagonal - Straight) * Math.Min(dx, dy);
        }
        bool Done((int X, int Y) c) => Math.Sqrt((double)(c.X - to.X) * (c.X - to.X) + (double)(c.Y - to.Y) * (c.Y - to.Y)) <= stop;

        ref var first = ref cells.At(from.X, from.Y);
        (first.Cost, first.State) = (0, (byte)(first.State | Reached));
        var open = t_open ??= new();
        open.Clear();
        open.Enqueue(from, H(from));
        var nearest = from;
        int nearestH = H(from), expanded = 0;
        (int X, int Y)? end = null;
        while (open.TryDequeue(out var c, out _) && expanded++ < maxNodes)
        {
            if (Done(c)) { end = c; break; }
            int h = H(c);
            if (h < nearestH) (nearest, nearestH) = (c, h);
            int g = cells.At(c.X, c.Y).Cost;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = c.X + dx, ny = c.Y + dy;
                    if (!cells.Open(nx, ny)) continue;
                    if (dx != 0 && dy != 0 && !(cells.Open(c.X + dx, c.Y) && cells.Open(c.X, c.Y + dy))) continue;
                    int ng = g + (dx != 0 && dy != 0 ? Diagonal : Straight) + (cells.NextToWall(nx, ny) ? NearWall : 0);
                    ref var n = ref cells.At(nx, ny);
                    if ((n.State & Reached) != 0 && n.Cost <= ng) continue;
                    n.Cost = ng;
                    n.State |= Reached | HasParent;
                    (n.ParentX, n.ParentY) = ((sbyte)-dx, (sbyte)-dy);
                    open.Enqueue((nx, ny), ng + H((nx, ny)));
                }
        }
        var route = new List<(int X, int Y)>();
        for (var c = end ?? nearest; ;)
        {
            route.Add(c);
            ref var n = ref cells.At(c.X, c.Y);
            if (c == from || (n.State & HasParent) == 0) break;
            c = (c.X + n.ParentX, c.Y + n.ParentY);
        }
        route.Reverse();
        return route;
    }

    // What a search knows of a cell, asked of the map once: a pack's chase looks at the same cells over and over.
    const byte Asked = 1, Walkable = 2, AskedWall = 4, ByWall = 8, Reached = 16, HasParent = 32;

    struct Cell { public int Cost; public byte State; public sbyte ParentX, ParentY; }

    // The cells of one search, in pages used again by the next. The pages wrap at 4096 cells, more than any area is wide.
    sealed class Cells
    {
        const int PageBits = 6, PageSide = 1 << PageBits, Pages = 64;
        readonly Cell[]?[] _pages = new Cell[Pages * Pages][];
        readonly int[] _usedIn = new int[Pages * Pages];
        int _search;
        Func<int, int, bool> _walkable = null!;

        public void Begin(Func<int, int, bool> walkable) => (_search, _walkable) = (_search + 1, walkable);

        public ref Cell At(int x, int y)
        {
            int p = (y >> PageBits & Pages - 1) * Pages + (x >> PageBits & Pages - 1);
            var page = _pages[p] ??= new Cell[PageSide * PageSide];
            if (_usedIn[p] != _search)
            {
                _usedIn[p] = _search;
                Array.Clear(page);
            }
            return ref page[(y & PageSide - 1) * PageSide + (x & PageSide - 1)];
        }

        public bool Open(int x, int y)
        {
            ref var c = ref At(x, y);
            if ((c.State & Asked) == 0) c.State |= (byte)(_walkable(x, y) ? Asked | Walkable : Asked);
            return (c.State & Walkable) != 0;
        }

        public bool NextToWall(int x, int y)
        {
            ref var c = ref At(x, y);
            if ((c.State & AskedWall) == 0)
            {
                bool wall = false;
                for (int dy = -1; dy <= 1 && !wall; dy++)
                    for (int dx = -1; dx <= 1 && !wall; dx++)
                        wall = !Open(x + dx, y + dy);
                c.State |= (byte)(wall ? AskedWall | ByWall : AskedWall);
            }
            return (c.State & ByWall) != 0;
        }
    }

    [ThreadStatic] static Cells? t_cells;
    [ThreadStatic] static PriorityQueue<(int X, int Y), int>? t_open;

    // Every cell on the straight line between two cells is walkable (sampled every half cell).
    internal static bool Clear(Func<int, int, bool> walkable, (int X, int Y) a, (int X, int Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt(dx * dx + dy * dy);
        int steps = Math.Max(1, (int)Math.Ceiling(length * 2));
        for (int s = 1; s <= steps; s++)
        {
            double t = (double)s / steps;
            if (!walkable((int)Math.Floor(a.X + 0.5 + dx * t), (int)Math.Floor(a.Y + 0.5 + dy * t))) return false;
        }
        return true;
    }

    // The two lines a body of radius r sweeps beside a → b (its start left out: a body may stand by a wall).
    static bool ClearSides(Func<int, int, bool> walkable, (int X, int Y) a, (int X, int Y) b, double r)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0) return true;
        double nx = -dy / length * r, ny = dx / length * r;
        int steps = Math.Max(1, (int)Math.Ceiling(length * 2));
        foreach (int side in (int[])[1, -1])
            for (int s = 1; s <= steps; s++)
            {
                double t = (double)s / steps;
                if (t * length < r) continue;
                if (!walkable((int)Math.Floor(a.X + 0.5 + dx * t + side * nx), (int)Math.Floor(a.Y + 0.5 + dy * t + side * ny)))
                    return false;
            }
        return true;
    }
}
