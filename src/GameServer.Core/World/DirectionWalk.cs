namespace GameServer.Core.World;

/// <summary>
/// Server-side estimate of a PoE2 player walking in a direction (C→S 0x63, PORTING-POE2.md waves 12 and 14): in lockstep
/// the client walks in a straight line at its walking speed from the cell of the server's last echo until the next one,
/// and the next echo (S→C 0x64) must carry the cell it reached, or the client is put back there. With the area's
/// walkability the walk stops at walls the way the client's does: a blocked step slides along the wall on the free axis
/// (live 2026-11-03: a held diagonal walk ran on along x at full speed), and a step with no free axis waits there.
/// </summary>
public sealed class DirectionWalk
{
    /// <summary>The client's walking speed in grid cells per second (PoE1's measured ~37; PoE2 matched it live,
    /// 2026-11-03: about 3.7 cells per 100 ms along an axis).</summary>
    public const double DefaultSpeed = 37;

    // The longest step checked against the walkability, in cells: short enough not to cross a one-cell wall corner.
    private const double MaxStep = 0.25;

    // Accumulated path length after the last public update, excluding position corrections.
    internal double Travelled { get; private set; }

    private double _speed;
    private double _slowdown;   // 0: none
    private double _remaining = double.PositiveInfinity;
    private (int X, int Y)? _clickGoal;
    private bool _finishingClick;
    // A timing sample can cut a collision step in two. Keep the rest of that
    // step so the next frame uses the same slide decision and spatial grid.
    private double _stepLeft, _stepX, _stepY;
    private readonly Func<int, int, bool>? _walkable;
    private double _x, _y, _since, _dx, _dy, _pausedUntil = double.NegativeInfinity;

    /// <summary>Starts standing in cell (<paramref name="x"/>, <paramref name="y"/>), at its centre. Without
    /// <paramref name="walkable"/> the walk goes through everything.</summary>
    public DirectionWalk(int x, int y, double speed = DefaultSpeed, Func<int, int, bool>? walkable = null)
    {
        if (!(speed > 0) || double.IsInfinity(speed)) throw new ArgumentOutOfRangeException(nameof(speed));
        (_x, _y, _speed, _walkable) = (x + 0.5, y + 0.5, speed, walkable);
    }

    public bool Walking => _dx != 0 || _dy != 0;

    /// <summary>The direction walked (a unit vector; 0, 0 when standing), kept while the walk is paused.</summary>
    public (double X, double Y) Direction => (_dx, _dy);

    /// <summary>The walking speed in grid cells per second.</summary>
    public double Speed => _speed;

    /// <summary>Walks on at another speed from <paramref name="now"/> (a sprint starting or ending): the way so far is
    /// taken at the old speed.</summary>
    public void SetSpeed(double speed, double now)
    {
        if (!(speed > 0) || double.IsInfinity(speed)) throw new ArgumentOutOfRangeException(nameof(speed));
        Advance(now);
        _speed = speed;
    }

    /// <summary>Walks <paramref name="slowdown"/> (0 to below 1) slower than <see cref="Speed"/> from <paramref name="now"/>:
    /// the penalty of an action performed while walking, apart from the speed itself.</summary>
    public void SetSlowdown(double slowdown, double now)
    {
        if (!(slowdown >= 0 && slowdown < 1)) throw new ArgumentOutOfRangeException(nameof(slowdown));
        if (slowdown == _slowdown) return;
        Advance(now);
        _slowdown = slowdown;
    }

    /// <summary>The cell reached at <paramref name="now"/> (seconds, any monotonic clock).</summary>
    public (int X, int Y) Cell(double now)
    {
        Advance(now);
        return Here;
    }

    /// <summary>Takes a new direction at <paramref name="now"/> (0, 0 stops) and returns the cell the walk reached,
    /// which the echo carries. Only the direction counts, not its length.</summary>
    public (int X, int Y) Turn(int dx, int dy, double now)
    {
        var here = Cell(now);
        _clickGoal = null;
        _remaining = double.PositiveInfinity;
        double length = Math.Sqrt((double)dx * dx + (double)dy * dy);
        (double X, double Y) direction = length > 0 ? (dx / length, dy / length) : (0d, 0d);
        // Proportional input vectors can normalise a few ulps apart. Changing
        // their magnitude must not restart the current collision step.
        if (Math.Abs(direction.X - _dx) < 1e-14 && Math.Abs(direction.Y - _dy) < 1e-14) return here;
        _stepLeft = 0;
        (_dx, _dy) = direction;
        return here;
    }

    /// <summary>The walk does not advance before <paramref name="until"/>, while the direction stays: the player's own
    /// action holds the client's walk (Actor 0x141e5e000: a direction move during an action that cannot be performed
    /// while moving, not against its facing, waits; the client tries the stored direction again each frame,
    /// 0x141e516f8-0x141e5171b, and walks once the action has ended). <paramref name="until"/> at or before now ends
    /// the pause.</summary>
    public void PauseUntil(double until) => _pausedUntil = until;

    /// <summary>When the walk may advance again (<see cref="PauseUntil"/>).</summary>
    public double PausedUntil => _pausedUntil;

    /// <summary>Puts the walker in a cell at <paramref name="now"/>, keeping its direction (an action's start cell, which
    /// the client takes without stopping the stored direction walk). The same cell keeps the walker where it is in it.</summary>
    public void SetCell(int x, int y, double now)
    {
        if (Cell(now) == (x, y)) return;
        _stepLeft = 0;
        (_x, _y, _since) = (x + 0.5, y + 0.5, Math.Max(_since, now));
        if (Walking && _clickGoal is { } goal) AimAt(goal.X, goal.Y);
    }

    /// <summary>Puts the walker in a cell, standing (e.g. the client reported where it is).</summary>
    public void Place(int x, int y, double now)
    {
        _clickGoal = null;
        _stepLeft = 0;
        (_x, _y, _since, _dx, _dy) = (x + 0.5, y + 0.5, now, 0, 0);
    }

    // A delayed tick must never carry a click past its waypoint. Keyboard turns stay unbounded.
    public void WalkTo(int x, int y, double now)
    {
        Advance(now);
        _clickGoal = (x, y);
        _finishingClick = false;
        AimAt(x, y);
    }

    private void AimAt(int x, int y)
    {
        _stepLeft = 0;
        double dx = x + 0.5 - _x, dy = y + 0.5 - _y;
        _remaining = Math.Sqrt(dx * dx + dy * dy);
        (_dx, _dy) = _remaining > 0 ? (dx / _remaining, dy / _remaining) : (0, 0);
    }

    // Fractional sampling can put an exact grid boundary a few ulps below
    // its integer. Use one convention for both occupancy and collision tests.
    private static int CellIndex(double value) => (int)Math.Floor(value + 1e-10);

    private (int X, int Y) Here => (CellIndex(_x), CellIndex(_y));

    private void Advance(double now)
    {
        double elapsed = now - Math.Max(_since, _pausedUntil);
        _since = Math.Max(_since, now);
        if (elapsed <= 0 || !Walking) return;
        double distance = _speed * (1 - _slowdown) * elapsed;
        if (!double.IsFinite(distance)) return;
        double leg = Math.Min(distance, _remaining);
        _remaining -= leg;
        bool completed = AdvanceDistance(leg);
        if (_remaining > 0 && completed) return;
        // A slide consumes distance without advancing along the original line.
        // Finish at most one adjacent open cell, paying for the actual walk.
        // Never skip a blocked corner or continue a leg stopped by a wall.
        if (completed && !_finishingClick && _clickGoal is { } goal && Here != goal && _walkable is not null
            && Math.Abs((long)goal.X - Here.X) <= 1 && Math.Abs((long)goal.Y - Here.Y) <= 1
            && _walkable(goal.X, goal.Y) && CanEnter(goal.X, goal.Y))
        {
            _finishingClick = true;
            AimAt(goal.X, goal.Y);
            double last = Math.Min(distance - leg, _remaining);
            _remaining -= last;
            if (AdvanceDistance(last) && _remaining > 0) return;
        }
        if (!double.IsFinite(_remaining)) return; // keep a held direction against a wall
        _remaining = _stepLeft = 0;
        _clickGoal = null;
        (_dx, _dy) = (0, 0);
    }

    private bool AdvanceDistance(double distance)
    {
        if (_walkable is null)
        {
            Travelled += distance;
            (_x, _y) = (_x + _dx * distance, _y + _dy * distance);
            return true;
        }
        while (distance > 0)
        {
            if (_stepLeft > 0)
            {
                double used = Math.Min(distance, _stepLeft);
                double t = used / _stepLeft;
                double x = used == _stepLeft ? _stepX : _x + (_stepX - _x) * t;
                double y = used == _stepLeft ? _stepY : _y + (_stepY - _y) * t;
                // A door or quest blocker may have changed since the preview.
                if (!CanEnter(CellIndex(x), CellIndex(y)))
                {
                    _stepLeft = 0;
                    continue;
                }
                (_x, _y) = (x, y);
                _stepLeft -= used;
                distance -= used;
                Travelled += used;
                continue;
            }
            double step = Math.Min(MaxStep, distance + _remaining);
            double startX = _x, startY = _y;
            if (!TryStep(_dx * step, _dy * step) && !Slide(step))
            {
                // A blocked preview must not stop short just because a sample
                // ended before contact. Clamp to the same side of the first
                // grid boundary for both a single long tick and many short ones.
                var cell = Here;
                double limit = Math.Min(ToEdge(_x, _dx, cell.X), ToEdge(_y, _dy, cell.Y));
                if (distance >= limit)
                {
                    double contact = Math.Min(step, limit) - 1e-9;
                    if (contact > 1e-10 && TryStep(_dx * contact, _dy * contact))
                        Travelled += contact;
                    return false;
                }
                if (!TryStep(_dx * distance, _dy * distance)) return false;
                step = distance;
            }
            if (step > distance)
            {
                (_stepX, _stepY, _stepLeft) = (_x, _y, step - distance);
                double t = distance / step;
                (_x, _y) = (startX + (_x - startX) * t, startY + (_y - startY) * t);
                step = distance;
            }
            distance -= step;
            Travelled += step;
        }
        return true;
    }

    private static double ToEdge(double at, double direction, int cell) =>
        direction > 0 ? (cell + 1d - at) / direction :
        direction < 0 ? (cell - at) / direction : double.PositiveInfinity;

    // Against a wall: the free axis at full speed, the walk's larger component first.
    private bool Slide(double step)
    {
        (double X, double Y) along = (Math.Sign(_dx) * step, 0), across = (0, Math.Sign(_dy) * step);
        if (Math.Abs(_dy) > Math.Abs(_dx)) (along, across) = (across, along);
        return (along != (0, 0) && TryStep(along.X, along.Y)) || (across != (0, 0) && TryStep(across.X, across.Y));
    }

    // A step into a cell that is not walkable is refused, and so is a diagonal step between two blocked cells (a wall
    // corner), unless the walker already stands on a blocked cell (a spawn or an echo off the walkable ground): there it
    // walks freely until it is back on walkable ground.
    private bool TryStep(double dx, double dy)
    {
        double x = _x + dx, y = _y + dy;
        if (!CanEnter(CellIndex(x), CellIndex(y))) return false;
        (_x, _y) = (x, y);
        return true;
    }

    private bool CanEnter(int nextX, int nextY)
    {
        var here = Here;
        if (_walkable!(here.X, here.Y))
        {
            if ((nextX, nextY) != here && !_walkable(nextX, nextY)) return false;
            if (nextX != here.X && nextY != here.Y && !(_walkable(nextX, here.Y) && _walkable(here.X, nextY))) return false;
        }
        return true;
    }
}
