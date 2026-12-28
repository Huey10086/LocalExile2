namespace GameServer.Core.World;

/// <summary>Where a leap or a charge ends near a wall, as the client works it out (1.0: the clamp <c>0x141c11ff0</c> →
/// <c>0x1422fe230</c> of about 65 actions, <c>0x141d2bd70</c> for a dash to a target): a Bresenham walk from the mover's cell to
/// the wanted one, the mover's own included.</summary>
public static class Poe2MoveEnd
{
    /// <summary>The last cell of the line that <paramref name="lands"/> accepts (the walk layer at the mover's size + 1) before
    /// the first that <paramref name="crosses"/> refuses (the projectile layer). A cell only <paramref name="lands"/> refuses is
    /// crossed: a leap goes over a gap and never ends in it. The mover's own cell when there is none.</summary>
    public static (int X, int Y) Of((int X, int Y) from, (int X, int Y) to, Func<int, int, bool> lands, Func<int, int, bool> crosses)
    {
        int dx = Math.Abs(to.X - from.X), dy = Math.Abs(to.Y - from.Y), sx = Math.Sign(to.X - from.X), sy = Math.Sign(to.Y - from.Y);
        bool steep = dy > dx;   // x is the longer axis on a tie
        int longer = Math.Max(dx, dy), shorter = Math.Min(dx, dy), error = -(longer / 2);
        var (cell, end) = (from, from);
        for (int step = 0; ; step++)
        {
            if (!crosses(cell.X, cell.Y)) return end;
            if (lands(cell.X, cell.Y)) end = cell;
            if (step == longer) return end;
            error += shorter;
            bool aside = error > 0;
            if (aside) error -= longer;
            if (steep || aside) cell.Y += sy;
            if (!steep || aside) cell.X += sx;
        }
    }

    /// <summary>How far (cells) the client steps to its target as a melee attack's clip begins (0x142334321): nothing within
    /// <paramref name="reach"/> (the action's slot +0x288 less the step, 0x14233451e) and the target's targeting size, else towards three quarters of
    /// that (0x142334546), at most <paramref name="step"/> (the action's step distance, 0x141d853e0).</summary>
    public static double Step(double distance, int reach, int step, int targetingSize)
    {
        int within = reach + targetingSize;
        return step <= 0 || distance <= within ? 0 : Math.Min(step, distance - 0.75 * within);
    }

    /// <summary>How far (cells) the client carries the player over a <see cref="Poe2PlayerClips.Glide"/> (0x141ed54e0): the way in whole
    /// cells; a faster action goes less far, a slower one no farther (byte +0x78 of its settings, the event's +0xd0: the fifth of the clip's ten
    /// flags, set in every player clip). By a target <paramref name="distance"/> away
    /// (null: at the ground) it ends 0.6 of <paramref name="maximum"/> (the action's maximum distance) or the event's cells short of it,
    /// but goes at least a third of the way.</summary>
    public static int Glide(Poe2PlayerClips.Carried carried, double? distance, int maximum)
    {
        var way = carried.Way;
        int cells = (int)(way.Units / (250 / 23.0));
        cells = Math.Min(cells, Math.Max(1, (int)Math.Round(cells / carried.Rate)));
        if (distance is not double far || way.End == Poe2PlayerClips.GlideEnd.DontPlace) return cells;
        double rest = far - (way.End == Poe2PlayerClips.GlideEnd.Specified ? way.Cells : 0.6 * maximum);
        return Math.Min(cells, Math.Max((int)rest, cells / 3));
    }

    /// <summary>The curve itself, added up over the first <paramref name="time"/> of the glide's time (shares of it): what it weighs, as the
    /// client leads from one speed to another by it (0x141ed75a0).</summary>
    public static double Weight(IReadOnlyList<(double At, double Value)> curve, double time)
    {
        double sum = 0;
        for (int i = 1; i < curve.Count; i++)
        {
            var (a, b) = (curve[i - 1], curve[i]);
            double span = b.At - a.At, part = Math.Clamp(time - a.At, 0, span);
            if (part > 0) sum += (a.Value + (b.Value - a.Value) * part / span / 2) * part;
        }
        return sum;
    }

    /// <summary>The share of a glide's way behind the player after the share <paramref name="time"/> of its time by the course of the clip's root,
    /// evenly spaced shares of its own way. Where the root turns back for a moment he stands still until it is past that place (ours: a
    /// carried way only goes on).</summary>
    public static double Course(IReadOnlyList<double> course, double time)
    {
        double at = Math.Clamp(time, 0, 1) * (course.Count - 1), most = 0;
        int k = Math.Min((int)at, course.Count - 2);
        for (int i = 0; i <= k; i++) most = Math.Max(most, course[i]);
        return Math.Min(1, Math.Max(most, course[k] + (course[k + 1] - course[k]) * (at - k)));
    }

    /// <summary>The same as the root itself goes, back as well as on.</summary>
    public static double Root(IReadOnlyList<double> course, double time)
    {
        double at = Math.Clamp(time, 0, 1) * (course.Count - 1);
        int k = Math.Min((int)at, course.Count - 2);
        return course[k] + (course[k + 1] - course[k]) * (at - k);
    }

    /// <summary>The share of a glide's way behind the player after the share <paramref name="time"/> of its time: its speed runs straight from
    /// point to point of the curve (0x141ed75a0).</summary>
    public static double Share(IReadOnlyList<(double At, double Value)> curve, double time)
    {
        if (curve.Count < 2) return Math.Clamp(time, 0, 1);
        double whole = 0, done = 0;
        for (int i = 1; i < curve.Count; i++)
        {
            var (a, b) = (curve[i - 1], curve[i]);
            double span = b.At - a.At, part = Math.Clamp(time - a.At, 0, span);
            whole += (a.Value + b.Value) / 2 * span;
            if (part > 0) done += (a.Value + (b.Value - a.Value) * part / span / 2) * part;
        }
        return whole > 0 ? Math.Clamp(done / whole, 0, 1) : Math.Clamp(time, 0, 1);
    }
}
