namespace GameServer.Core.World;

/// <summary>
/// How a pushed body gets past the others (client build 27491293: 0x1420f99d0 -> 0x1420f8500 -> 0x1420f7e60). Every body its way
/// touches, its start included, steps aside a cell at a time until it is clear of the whole way. One whose pushiness is 0 or not more than 9
/// below the pushed one's does not (0x1420f75bb), nor one another body owns (a minion, 0x1420f7642), nor one that would step onto ground too
/// narrow for it (0x1420f77f2): the way is then closed. One that steps into a further body shoves that one before it (0x1420f7a20).
/// </summary>
public static class Poe2Shove
{
    /// <summary>Character.ot: base_pushiness 30.</summary>
    public const int PlayerPushiness = 30;

    /// <summary>How much more pushiness than the other's a shove needs: more than this (0x1420f75c4).</summary>
    public const int Margin = 9;

    // 0x1420f81be: the client gives the way up after so many steps.
    private const int MostSteps = 1000;

    /// <summary>A body: the larger of its two sizes, its pushiness, the cells it can stand on (null: all) and whose it is (null: nobody's).</summary>
    public readonly record struct Body(int Id, (int X, int Y) Cell, int Size, int Pushiness, Func<int, int, bool>? Lands = null, int? Owner = null);

    /// <summary>The direction of a mover's push where it is not that of a knockback: MovementPushDirection of client 1.0.1 (0x142107d50: Away 0, Forward 1,
    /// Sideways 2, ForwardDiagonal 3) with the whole way of the move, which may not be shorter than two cells.</summary>
    public readonly record struct Push(int Direction, (int X, int Y) Way);

    /// <summary>Where the bodies stand once <paramref name="pushed"/> has gone to <paramref name="to"/>: those that had to move, or null when one cannot.</summary>
    public static IReadOnlyList<(int Id, (int X, int Y) Cell)>? Aside(Body pushed, (int X, int Y) to, IReadOnlyList<Body> bodies, Push? push = null)
    {
        var way = new Way(pushed, to, bodies, push);
        for (int k = 0; k < bodies.Count; k++)
            while (way.Touches(k))
                if (++way.Steps > MostSteps || !way.Step(k, way.Out(k), 0)) return null;
        return [.. bodies.Select((b, k) => (b.Id, way.Cells[k])).Where((b, k) => b.Item2 != bodies[k].Cell)];
    }

    /// <summary>The same for one step of a mover (a walk, a clip that moves, a charge) onto <paramref name="cell"/>: whom it touches there steps away from that cell, not from the
    /// one it leaves. Head on the first step decides on which side of it a body ends. Replayed on recorded cells (a rhoa's charges into a player who stood; 28 Dec 2026 on the official server,
    /// and our own client): 0 cells from where she was in 7 of 9, up to 13 by the cell it leaves.</summary>
    public static IReadOnlyList<(int Id, (int X, int Y) Cell)>? Before(Body mover, (int X, int Y) cell, IReadOnlyList<Body> bodies, Push? push = null) =>
        Aside(mover with { Cell = cell }, cell, bodies, push);

    /// <summary>The step (one cell, diagonal too) of a body at <paramref name="at"/> in a direction (0x1420f7400): along its longer axis or
    /// diagonally, by a hash of the cell and the direction, so that the steps follow it on the whole.</summary>
    public static (int X, int Y) Unit((int X, int Y) at, (int X, int Y) way)
    {
        int ax = Math.Abs(way.X), ay = Math.Abs(way.Y);
        if (ax == 0 && ay == 0) return (0, 0);
        bool alongX = ax > ay || ax == ay && at.X % 2 == 0;
        int major = Math.Max(ax, ay), minor = Math.Min(ax, ay);
        if (major == minor) major++;
        else if (minor == 0) minor = 1;
        int hash = Math.Abs(unchecked(at.Y * 0x377 + at.X * 0x1d3 + ay * 0x1c1 + ax * 0x97) % major);
        int sx = way.X > 0 ? 1 : -1, sy = way.Y > 0 ? 1 : -1;
        return hash < minor ? (sx, sy) : alongX ? (sx, 0) : (0, sy);
    }

    private sealed class Way(Body pushed, (int X, int Y) to, IReadOnlyList<Body> bodies, Push? push)
    {
        public readonly (int X, int Y)[] Cells = [.. bodies.Select(b => b.Cell)];
        private readonly HashSet<(int X, int Y)>?[] _closed = new HashSet<(int X, int Y)>?[bodies.Count];
        private readonly bool[] _steps = new bool[bodies.Count];
        public int Steps;

        private static long Squared((int X, int Y) a, (int X, int Y) b) => (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y);

        // The squared distance to the whole cell of the way that is nearest.
        private long FromWay((int X, int Y) cell)
        {
            long vx = to.X - pushed.Cell.X, vy = to.Y - pushed.Cell.Y, whole = vx * vx + vy * vy;
            if (whole == 0) return Squared(cell, pushed.Cell);
            double share = Math.Clamp(((cell.X - pushed.Cell.X) * vx + (cell.Y - pushed.Cell.Y) * vy) / (double)whole, 0, 1);
            return Squared(cell, ((int)Math.Floor(pushed.Cell.X + vx * share + 0.5), (int)Math.Floor(pushed.Cell.Y + vy * share + 0.5)));
        }

        // Whether a body is in the pushed one's way or start (0x142118ae0).
        public bool Touches(int k)
        {
            long reach = pushed.Size + bodies[k].Size;
            return FromWay(Cells[k]) < reach * reach || Squared(Cells[k], pushed.Cell) < reach * reach;
        }

        // The step that takes a body out of it: across it on the body's own side (0x142118c60), or, when the way is shorter than two cells, away from its
        // start (0x142118d00; chosen once for the push, 0x1420f9b27).
        public (int X, int Y) Out(int k)
        {
            var at = Cells[k];
            if (push is { Direction: not 0, Way: var whole } p && whole.X * whole.X + whole.Y * whole.Y >= 4)
            {
                // (0x141c52f80: her side of the way; dead ahead it is the way's left.)
                bool left = (long)(at.Y - pushed.Cell.Y) * whole.X >= (long)(at.X - pushed.Cell.X) * whole.Y;
                (int X, int Y) side = left ? (-whole.Y, whole.X) : (whole.Y, -whole.X);
                return Unit(at, p.Direction switch { 1 => whole, 2 => side, _ => (whole.X + side.X, whole.Y + side.Y) });
            }
            (int X, int Y) way = (to.X - pushed.Cell.X, to.Y - pushed.Cell.Y), off = (at.X - pushed.Cell.X, at.Y - pushed.Cell.Y);
            if (way.X * way.X + way.Y * way.Y < 4) return off == (0, 0) ? Unit(at, way) : Unit(at, off);
            return Unit(at, (long)off.Y * way.X >= (long)off.X * way.Y ? (-way.Y, way.X) : (way.Y, -way.X));
        }

        public bool Step(int k, (int X, int Y) step, int depth)
        {
            var body = bodies[k];
            if (step == (0, 0) || depth > bodies.Count || body.Owner is not null || body.Pushiness == 0 || pushed.Pushiness <= body.Pushiness + Margin || _closed[k]?.Contains(step) == true) return false;
            var old = Cells[k];
            (int X, int Y) cell = (old.X + step.X, old.Y + step.Y);
            if (body.Lands?.Invoke(cell.X, cell.Y) == false)
            {
                (_closed[k] ??= []).Add(step);
                return false;
            }
            Cells[k] = cell;
            _steps[k] = true;
            bool free = !RunsInto(pushed.Cell, body.Size + pushed.Size, cell, old);
            for (int j = 0; free && j < bodies.Count; j++)
                if (j != k && bodies[j].Owner != body.Id) free = Clears(j, k, cell, old, step, depth);
            _steps[k] = false;
            if (free) _closed[k]?.Clear();
            else
            {
                Cells[k] = old;
                (_closed[k] ??= []).Add(step);
            }
            return free;
        }

        // The body that stepped from `old` to `cell` against one that is itself on its way: it may not come nearer.
        private static bool RunsInto((int X, int Y) other, long reach, (int X, int Y) cell, (int X, int Y) old) =>
            Squared(other, cell) < reach * reach && Squared(other, cell) < Squared(other, old);

        // Moves the j-th body out of the k-th's new cell, away from its old one.
        private bool Clears(int j, int k, (int X, int Y) cell, (int X, int Y) old, (int X, int Y) step, int depth)
        {
            long reach = bodies[j].Size + bodies[k].Size;
            if (_steps[j]) return !RunsInto(Cells[j], reach, cell, old);
            while (Squared(Cells[j], cell) < reach * reach)
            {
                (int X, int Y) off = (Cells[j].X - old.X, Cells[j].Y - old.Y);
                if (++Steps > MostSteps || !Step(j, off == (0, 0) ? step : Unit(Cells[j], off), depth + 1)) return false;
            }
            return true;
        }
    }
}
