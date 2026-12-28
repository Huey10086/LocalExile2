namespace GameServer.Core.World;

/// <summary>
/// The ground under the force field of a boss's arena (InstanceSessionPoe2.ArenaDoors.cs), which the client closes and gives back with the
/// door's TriggerableBlockage: the cells its model's Hull lowers in a session's own grids, open and shut. The first grid is the walk grid.
/// </summary>
public sealed class Poe2FieldGround
{
    readonly IReadOnlyList<(byte[] Grid, int Cell, byte Open, byte Shut)> _cells;
    readonly HashSet<int> _walk;

    /// <summary>The door's cell, by which the session finds its field.</summary>
    public (int X, int Y) At { get; }

    /// <summary>From the door through the field to one side of it; the other side is as far the other way. Who stands where the field comes up is
    /// put on the way to the nearer of the two (<c>0x142245270</c>, build 27643583): the longer side of the field's bounds, across it.</summary>
    public (int X, int Y) Across { get; }

    public byte[] Walk { get; }
    public int Width { get; }
    public bool Closed { get; private set; }

    Poe2FieldGround((int X, int Y) at, (int X, int Y) across, byte[] walk, int width, IReadOnlyList<(byte[], int, byte, byte)> cells)
    {
        (At, Across, Walk, Width, _cells) = (at, across, walk, width, cells);
        _walk = [.. _cells.Where(c => ReferenceEquals(c.Grid, walk)).Select(c => c.Cell)];
    }

    /// <summary>The field of the door at <paramref name="at"/>, still open: <paramref name="close"/> lays it over copies of the
    /// <paramref name="grids"/> (the walk grid first), which stay as they are. <paramref name="longer"/>: <see cref="Across"/>'s length.</summary>
    public static Poe2FieldGround Of((int X, int Y) at, float angle, int longer, int width, IReadOnlyList<byte[]> grids, Action<IReadOnlyList<byte[]>> close)
    {
        IReadOnlyList<byte[]> shut = [.. grids.Select(g => (byte[])g.Clone())];
        close(shut);
        var cells = new List<(byte[], int, byte, byte)>();
        for (int g = 0; g < grids.Count; g++)
            for (int i = 0; i < grids[g].Length; i++)
                if (shut[g][i] < grids[g][i]) cells.Add((grids[g], i, grids[g][i], shut[g][i]));
        var (sin, cos) = Math.SinCos(angle);
        return new(at, ((int)Math.Round(-longer * sin), (int)Math.Round(longer * cos)), grids[0], width, cells);
    }

    /// <summary>Whether the field lowers the cell's walk value.</summary>
    public bool Covers(int x, int y) => x >= 0 && x < Width && _walk.Contains(y * Width + x);

    /// <summary>Raises or lowers the field. <paramref name="others"/> that are up keep the cells they share with it closed.</summary>
    public void Set(bool closed, IEnumerable<Poe2FieldGround> others)
    {
        Closed = closed;
        if (!closed) foreach (var (grid, cell, open, _) in _cells) grid[cell] = open;
        foreach (var field in closed ? [this] : others.Where(f => f.Closed))
            foreach (var (grid, cell, _, shut) in field._cells) grid[cell] = Math.Min(grid[cell], shut);
    }

    /// <summary>The cells joined to <paramref name="from"/> as the walk grid is now; none when that cell is closed itself.</summary>
    public bool[] Joined((int X, int Y) from)
    {
        int height = Walk.Length / Width;
        var seen = new bool[Walk.Length];
        if (from.X < 0 || from.Y < 0 || from.X >= Width || from.Y >= height || Walk[from.Y * Width + from.X] == 0) return seen;
        var next = new Stack<int>([from.Y * Width + from.X]);
        seen[next.Peek()] = true;
        while (next.TryPop(out int at))
        {
            int x = at % Width, y = at / Width;
            for (int ny = Math.Max(0, y - 1); ny <= Math.Min(height - 1, y + 1); ny++)
                for (int nx = Math.Max(0, x - 1); nx <= Math.Min(Width - 1, x + 1); nx++)
                    if (ny * Width + nx is var n && !seen[n] && Walk[n] != 0) { seen[n] = true; next.Push(n); }
        }
        return seen;
    }
}
