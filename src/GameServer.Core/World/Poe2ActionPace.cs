using System.Collections.Immutable;

namespace GameServer.Core.World;

/// <summary>
/// The share of the free walking speed the client moves an actor at while it acts (1.0, build 27491293: Actor +0x450, run
/// every frame at 0x142214b57 towards +0x458 by +0x454 a second). For an action performed while moving, with
/// movement_speed_+%_final_while_performing_action m (0x141c21c50) and
/// movement_speed_acceleration_+%_per_second_while_performing_action a (0x141c21d20):
/// <list type="bullet">
/// <item>its start sends the share towards 1 + m by a a second (0x142212690);</item>
/// <item>its contact puts it at the share it is going to (0x141d7be90);</item>
/// <item>from movement_speed_while_performing_action_locked_duration_% of the clip on (0x142214974), and at its end
/// (0x142216473), it goes back towards 1 by a a second (0x1422127f0).</item>
/// </list>
/// Without an acceleration the share changes at once.
/// </summary>
public sealed class Poe2ActionPace
{
    // The share at each time, linear between them; two at one time are a jump. Before the first and after the last: theirs.
    readonly ImmutableArray<(double Time, double Share)> _points;

    Poe2ActionPace(ImmutableArray<(double, double)> points) => _points = points;

    /// <summary>The share at a time, that after a jump.</summary>
    public double At(double time)
    {
        if (time < _points[0].Time) return _points[0].Share;
        for (int i = _points.Length - 1; i >= 0; i--)
        {
            if (_points[i].Time > time) continue;
            if (i == _points.Length - 1) return _points[i].Share;
            var (a, b) = (_points[i], _points[i + 1]);
            return a.Share + (b.Share - a.Share) * (time - a.Time) / (b.Time - a.Time);
        }
        return 1;
    }

    /// <summary>The seconds of free walking that the time from <paramref name="from"/> to <paramref name="to"/> is worth.</summary>
    public double Seconds(double from, double to)
    {
        double sum = 0, at = from, share = At(from);
        foreach (var (time, next) in _points)
        {
            if (time <= from) continue;
            if (time >= to) break;
            sum += (time - at) * (share + Before(time)) / 2;
            (at, share) = (time, At(time));
        }
        return sum + (to - at) * (share + Before(to)) / 2;
    }

    // The share just before a time (that before a jump).
    double Before(double time)
    {
        for (int i = 0; i < _points.Length; i++)
        {
            if (_points[i].Time < time) continue;
            if (i == 0) return _points[0].Share;
            var (a, b) = (_points[i - 1], _points[i]);
            return a.Share + (b.Share - a.Share) * (time - a.Time) / (b.Time - a.Time);
        }
        return _points[^1].Share;
    }

    /// <summary>The pace of an action from <paramref name="start"/> to <paramref name="end"/>, after what went before.</summary>
    /// <param name="end">The action's end; infinite for a channelled one until <see cref="EndedAt"/>.</param>
    /// <param name="change">movement_speed_+%_final_while_performing_action.</param>
    /// <param name="acceleration">The acceleration stat, % a second.</param>
    /// <param name="lockedPercent">The locked duration stat, 0 without: then only the end lets the share go back.</param>
    public static Poe2ActionPace Action(Poe2ActionPace? before, double start, double contact, double end, double change,
        int acceleration, int lockedPercent) =>
        ActionFreeFrom(before, start, contact, end, change, acceleration, FreeFrom(start, end, lockedPercent));

    /// <summary>When the share of an action goes back towards 1 with no key held: the locked duration's share of it, its end without one.</summary>
    public static double FreeFrom(double start, double end, int lockedPercent) =>
        lockedPercent > 0 ? Math.Min(end, start + (end - start) * lockedPercent / 100) : end;

    /// <summary>The same with the time <paramref name="free"/> from which the share goes back.</summary>
    public static Poe2ActionPace ActionFreeFrom(Poe2ActionPace? before, double start, double contact, double end, double change, int acceleration, double free)
    {
        double low = Math.Clamp(1 + change / 100.0, 0, 1), rate = Math.Abs(acceleration) / 100.0;
        var points = Until(before, start);
        if (contact >= start && contact < end)
        {
            if (contact < free)
            {
                Go(points, contact, low, rate);
                points.Add((contact, low));
                Go(points, free, low, rate);
            }
            else
            {
                Go(points, free, low, rate);
                Go(points, contact, 1, rate);
                points.Add((contact, 1));
            }
        }
        else Go(points, free, low, rate);
        if (double.IsFinite(end)) Go(points, double.PositiveInfinity, 1, rate);
        return new([.. points]);
    }

    /// <summary>The same pace when its action ends at <paramref name="now"/> already.</summary>
    public Poe2ActionPace EndedAt(double now, int acceleration)
    {
        var points = Until(this, now);
        Go(points, double.PositiveInfinity, 1, Math.Abs(acceleration) / 100.0);
        return new([.. points]);
    }

    static List<(double Time, double Share)> Until(Poe2ActionPace? before, double time)
    {
        if (before is null) return [(time, 1)];
        // What lies further back than any reader asks for (a tick, a late message) goes.
        var points = before._points.Where(p => p.Time < time && p.Time > time - 10).ToList();
        points.Add((time, before.Before(time)));
        if (before.At(time) != before.Before(time)) points.Add((time, before.At(time)));
        return points;
    }

    // From the last point towards a share, at most until a time.
    static void Go(List<(double Time, double Share)> points, double until, double share, double rate)
    {
        var (time, now) = points[^1];
        if (until <= time) return;
        double there = rate > 0 ? time + Math.Abs(share - now) / rate : time;
        if (there <= until) points.Add((there, share));
        else points.Add((until, now + Math.Sign(share - now) * rate * (until - time)));
        if (there < until && double.IsFinite(until)) points.Add((until, share));
    }
}
