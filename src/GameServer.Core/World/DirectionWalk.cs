namespace GameServer.Core.World;

/// <summary>
/// Server-side estimate of a PoE2 player walking in a direction (C→S 0x63, PORTING-POE2.md waves 12 and 14): in lockstep
/// the client walks in a straight line at its walking speed from the cell of the server's last echo until the next one,
/// and the next echo (S→C 0x64) must carry the cell it reached, or the client is put back there. Where a wall or a body is
/// ahead the client walks its own path search's way, which <see cref="Steer"/> answers. Without that (no walk values for the
/// area) a blocked step slides along the wall on the free axis, and a step with no free axis waits there; the client does neither.
/// </summary>
public sealed class DirectionWalk
{
    /// <summary>The client's walking speed in grid cells per second (PoE1's measured ~37; PoE2 matched it live,
    /// 2026-11-03: about 3.7 cells per 100 ms along an axis).</summary>
    public const double DefaultSpeed = 37;

    /// <summary>The client's re-path timer for an object with a Player component (<c>0x141e50c3a</c>).</summary>
    public const double RepathSeconds = 0.05;

    /// <summary>The time between two searches: <see cref="RepathSeconds"/>, which a client rounds up to its frames (0.067 s at 30 a second).</summary>
    public double RepathEvery { get; init; } = RepathSeconds;

    /// <summary>The time to the next search after one that gave no way: the client asks again in every frame then.</summary>
    public double RepathWithoutWay { get; init; } = RepathSeconds;

    /// <summary>Asked every <see cref="RepathEvery"/> of a walk in a direction, with the walker's cell, where it is while it walks
    /// (in cells, a cell's middle at the whole number; null when it stood), its way and the time:
    /// the cells to head for one after the other, none when there is no way (it stands), null to walk straight on.</summary>
    public Func<(int X, int Y), (double X, double Y)?, (double X, double Y), double, IReadOnlyList<(int X, int Y)>?>? Steer { get; init; }

    /// <summary>Whether a step from a cell into another is refused on a way <see cref="Steer"/> gave: by a body, as the client's step
    /// check does. The walker then goes on along one axis, as at a closed cell's corner.</summary>
    public Func<(int X, int Y), (int X, int Y), bool>? Refuses { get; init; }
    private double _steerUntil = double.NegativeInfinity;
    private IReadOnlyList<(int X, int Y)>? _steer;
    private int _leg;
    private bool _noWay;
    // Whether it walks a leg now, somewhere between two cells.
    private bool _moves;

    // The longest step checked against the walkability, in cells: short enough not to cross a one-cell wall corner.
    private const double MaxStep = 0.25;

    private double _speed;
    private double _slowdown;   // 0: none
    // Cells a second with the slowdown of an action performed while walking.
    private double Going => _speed * (1 - _slowdown);
    private double _remaining = double.PositiveInfinity;
    private (int X, int Y)? _clickGoal;
    private bool _finishingClick;
    // While walking straight, the side of a corner is chosen per spatial step, independent of tick boundaries.
    private double _stepLeft, _stepX, _stepY;
    private readonly Func<int, int, bool>? _walkable;
    private double _x, _y, _since, _dx, _dy, _pausedUntil = double.NegativeInfinity;
    // The way walked now: the direction, unless a turn limit makes the walker come round to it. Degrees a second.
    private double _headX, _headY;
    private double? _turnRate;
    // The places of the last moments, for Passed; none in Peek's copy.
    private List<(double At, double X, double Y)>? _past = [];
    private const double PastSeconds = 0.5;
    // The cosine from which the client takes the new direction at once (0x1421ff9b3).
    private const double TurnDone = 0.99;

    /// <summary>Starts standing in cell (<paramref name="x"/>, <paramref name="y"/>), at its centre. Without
    /// <paramref name="walkable"/> the walk goes through everything.</summary>
    public DirectionWalk(int x, int y, double speed = DefaultSpeed, Func<int, int, bool>? walkable = null)
    {
        if (!(speed > 0) || double.IsInfinity(speed)) throw new ArgumentOutOfRangeException(nameof(speed));
        (_x, _y, _speed, _walkable, _named) = (x + 0.5, y + 0.5, speed, walkable, (x, y));
    }

    /// <summary>The way so far in cells, from cell to cell, by whatever moved the walker: as the client adds up its player's cells
    /// for <c>skill_unusable_until_moved_X_distance</c> (0x142469530, once a frame).</summary>
    public double Moved { get; private set; }

    /// <summary>Whether <see cref="Cell"/> is the last cell whose middle was reached (env <c>Game_POE2_CELL_AT_MIDDLE</c>; on unless "0"), as the
    /// official server names the cell of what moves (recorded there, 28 Dec, 1.0.1: starts of a walk within one cell 88 % of 359, 57 % with the
    /// nearest cell). The exact place goes on through a turn; a walk from standing begins in the middle of its cell.</summary>
    public static bool CellAtMiddle { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CELL_AT_MIDDLE") != "0";

    // The last cell whose middle was reached. What stops a step goes by the cell the walker is in (Here).
    private (int X, int Y) _named;
    private (int X, int Y) Named => CellAtMiddle ? _named : Here;

    // The rule of Poe2WalkCell for a way of small steps, with turns and slides in between (WalkCellPoe2Tests holds both to the same cells).
    // On its way from the place it has to another: the longer axis of the way decides, the other is rounded where the way passes that middle.
    // It never goes back: after a turn the cell stays until the next middle.
    private void Reach(double x, double y)
    {
        double dx = x - _x, dy = y - _y;
        bool across = Math.Abs(dy) > Math.Abs(dx);
        double from = (across ? _y : _x) - 0.5, way = across ? dy : dx, side = across ? _x : _y, sideWay = across ? dx : dy;
        if (way == 0) return;
        // On a middle itself (a waypoint) it is that cell, by whichever axis it came: else the next search led back to the waypoint for good.
        double midX = Math.Floor(x) + 0.5, midY = Math.Floor(y) + 0.5;
        if (Math.Abs(x - midX) <= EdgeTolerance && Math.Abs(y - midY) <= EdgeTolerance)
        {
            _named = ((int)Math.Floor(x), (int)Math.Floor(y));
            return;
        }
        int before = across ? _named.Y : _named.X;
        int middle = way > 0 ? (int)Math.Floor(from + way + EdgeTolerance) : (int)Math.Ceiling(from + way - EdgeTolerance);
        if (way > 0 ? middle <= before : middle >= before) return;
        int beside = (int)Math.Floor(side + sideWay * Math.Clamp((middle - from) / way, 0, 1) + EdgeTolerance);
        _named = across ? (beside, middle) : (middle, beside);
    }

    // Put there, not walked.
    private void PutAt(double x, double y)
    {
        MoveTo(x, y);
        _named = Here;
    }

    private void MoveTo(double x, double y)
    {
        var from = Here;
        Reach(x, y);
        _moves = true;
        (_x, _y) = (x, y);
        var to = Here;
        if (to == from) return;
        double dx = to.X - from.X, dy = to.Y - from.Y;
        Moved += Math.Sqrt(dx * dx + dy * dy);
    }

    public bool Walking => _dx != 0 || _dy != 0;

    /// <summary>The walker's own reports say where it is (<see cref="SetCell"/>): the walk keeps its direction and does not go
    /// on by itself between two of them. A <see cref="Peek"/> past the present still looks ahead, straight on.</summary>
    public bool ByRecords { get; set; }

    /// <summary>How long a held direction may stay without a report before the walk goes on by itself, from the place and time of the last one: five times
    /// the longest gap between two of 85,838 of the patched client's (19.8 ms), so a slow frame or a server beat (33 ms) handing them on changes nothing.
    /// Counted from the end of an action that holds the walk: in a roll the client reports on (6 with the key held, 582 reports, no gap over 8.7 ms), of a dash,
    /// a leap and a channel there is no recording.</summary>
    public const double RecordsSilentAfter = 0.1;
    private double _recordSeen = double.NegativeInfinity;
    private bool _silent;      // the walk goes on by itself since the reports stay away
    public void RecordSeen(double now) => (_recordSeen, _silent) = (Math.Max(_recordSeen, now), false);

    /// <summary>Whether reports lead the walk at <paramref name="now"/>: they have, and the last one, or the start of the direction, is not long ago.</summary>
    public bool LedByRecords(double now) => ByRecords && now - Math.Max(_recordSeen, _pausedUntil) <= RecordsSilentAfter;

    /// <summary>Its reports name one cell although the direction is held: something holds the walker there, so a <see cref="Peek"/> ahead does not go on
    /// either. A new direction ends it.</summary>
    public bool StandsByRecords { get; set; }

    /// <summary>The direction walked (a unit vector; 0, 0 when standing), kept while the walk is paused.</summary>
    public (double X, double Y) Direction => (_dx, _dy);

    /// <summary>The way walked right now: the direction, or with a turn limit how far it has turned to it.</summary>
    public (double X, double Y) Heading => _turnRate is null || !Walking ? Direction : (_headX, _headY);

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

    /// <summary>From <paramref name="now"/> a new direction turns the walk by at most this many degrees a second (a
    /// sprint; client 0x1421ff900: each frame the walk turns towards the direction by the rate, the shorter way, and
    /// takes it once within acos 0.99); null: at once.</summary>
    public void LimitTurn(double? degreesPerSecond, double now)
    {
        Advance(now);
        _turnRate = degreesPerSecond;
        if (degreesPerSecond is null) (_headX, _headY) = (_dx, _dy);
    }

    /// <summary>The way the walker faces when a turn limit begins (the direction itself without one).</summary>
    public void Head(double dx, double dy)
    {
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length > 0) (_headX, _headY) = (dx / length, dy / length);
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
        return Named;
    }

    /// <summary>The place reached at <paramref name="now"/>, within its cell.</summary>
    public (double X, double Y) Position(double now)
    {
        Advance(now);
        return (_x, _y);
    }

    /// <summary>The cell <see cref="Cell"/> would give at <paramref name="now"/> and whether the walk still goes on
    /// there, without walking on: asked by a reader, the walk's own steps stay as they were.</summary>
    public ((int X, int Y) Cell, bool Walking) Peek(double now)
    {
        var copy = (DirectionWalk)MemberwiseClone();
        copy._past = null;
        return (copy.Cell(now), copy.Walking);
    }

    /// <summary><see cref="Peek"/> with the fraction of the cell.</summary>
    public ((double X, double Y) Position, bool Walking) PeekPosition(double now)
    {
        var copy = (DirectionWalk)MemberwiseClone();
        copy._past = null;
        return (copy.Position(now), copy.Walking);
    }

    /// <summary>The cell for who reads a time that may lie ahead of <see cref="Clock"/>: <see cref="Peek"/> then, else <see cref="Cell"/>.</summary>
    public (int X, int Y) Look(double now) => Clock is not null && now > Clock() + AheadTolerance ? Peek(now).Cell : Cell(now);

    /// <summary>Takes a new direction at <paramref name="now"/> (0, 0 stops) and returns the cell the walk reached,
    /// which the echo carries. Only the direction counts, not its length.</summary>
    public (int X, int Y) Turn(int dx, int dy, double now)
    {
        var here = Cell(now);
        (_remaining, _stopping) = (double.PositiveInfinity, false);
        _clickGoal = null;
        _steerUntil = double.NegativeInfinity;   // a new direction searches at once
        StandsByRecords = false;
        RecordSeen(now);
        double length = Math.Sqrt((double)dx * dx + (double)dy * dy);
        if (CellAtMiddle && length > 0 && !Walking && (_x, _y) != (_named.X + 0.5, _named.Y + 0.5)) (_x, _y) = (_named.X + 0.5, _named.Y + 0.5);
        bool turns = _turnRate is not null && Walking && length > 0;
        if (length == 0 || Math.Abs(dx / length - _dx) >= 1e-14 || Math.Abs(dy / length - _dy) >= 1e-14)
            _stepLeft = 0;
        (_dx, _dy) = length > 0 ? (dx / length, dy / length) : (0, 0);
        if (!turns) (_headX, _headY) = (_dx, _dy);
        if (length == 0) _moves = false;
        return here;
    }

    /// <summary>The key let go, as the official server takes it (recorded there, 28 Dec, 1.0.1): it names the cell reached, and she walks on for one more
    /// <paramref name="beat"/> the old way (within a cell of the next one named in 91 to 95 % of 207 stops in the open, 16 to 29 % without it).
    /// A start and a turn act at once.</summary>
    public (int X, int Y) StopOnTheBeat(double now, double beat)
    {
        var here = Cell(now);
        if (_stopping) return here;
        if (!Walking || _noWay || now < _pausedUntil || now < _since) return Turn(0, 0, now);
        // The way it goes now: to the next waypoint, or along its heading.
        double wayX = _headX, wayY = _headY;
        if (_turnRate is null && _steer is not null && _leg < _steer.Count)
        {
            double x = _steer[_leg].X + 0.5 - _x, y = _steer[_leg].Y + 0.5 - _y, far = Math.Sqrt(x * x + y * y);
            if (far > 1e-9) (wayX, wayY) = (x / far, y / far);
        }
        (_dx, _dy, _headX, _headY, _stepLeft, _clickGoal) = (wayX, wayY, wayX, wayY, 0, null);
        (_remaining, _stopping) = (Going * beat, true);
        return here;
    }

    // The last beat of a walk whose key is up.
    private bool _stopping;

    private void EndStop() => (_stopping, _remaining, _dx, _dy, _moves) = (false, double.PositiveInfinity, 0, 0, false);

    /// <summary>The walk does not advance before <paramref name="until"/>, while the direction stays: the player's own
    /// action holds the client's walk (Actor 0x141e5e000: a direction move during an action that cannot be performed
    /// while moving, not against its facing, waits; the client tries the stored direction again each frame,
    /// 0x141e516f8-0x141e5171b, and walks once the action has ended). <paramref name="until"/> at or before now ends
    /// the pause.</summary>
    public void PauseUntil(double until)
    {
        _pausedUntil = until;
        if (_stopping && until > _since) EndStop();     // held in its last beat: nothing of it is walked afterwards
    }

    /// <summary>When the walk may advance again (<see cref="PauseUntil"/>).</summary>
    public double PausedUntil => _pausedUntil;

    /// <summary>Puts the walker in a cell at <paramref name="now"/>, keeping its direction (an action's start cell, which
    /// the client takes without stopping the stored direction walk). The same cell keeps the walker where it is in it.</summary>
    public void SetCell(int x, int y, double now)
    {
        if (Cell(now) == (x, y)) return;
        _steerUntil = double.NegativeInfinity;
        PutAt(x + 0.5, y + 0.5);
        _moves = false;
        _since = Math.Max(_since, now);
        _stepLeft = 0;
        if (Walking && _clickGoal is { } goal) AimAt(goal.X, goal.Y);
        Remember(now);
    }

    /// <summary>A walker that stands goes on <paramref name="cells"/> in a direction, as far as the ground allows, and stands there.</summary>
    public void GoOn(int dx, int dy, double cells, double now)
    {
        Turn(dx, dy, now);
        AdvanceDistance(cells);
        Turn(0, 0, now);
        Remember(now);
    }

    /// <summary>Moves the walker over, and the way it came with it: it was beside the way it was thought to go.</summary>
    public void MoveOver(double dx, double dy, double now)
    {
        Advance(now);
        for (int i = 0; i < (_past?.Count ?? 0); i++) _past![i] = (_past[i].At, _past[i].X + dx, _past[i].Y + dy);
        PutAt(_x + dx, _y + dy);
        _stepLeft = 0;
        if (Walking && _clickGoal is { } goal) AimAt(goal.X, goal.Y);
        _moves = false;
        _since = Math.Max(_since, now);
        Remember(now);
    }

    /// <summary>Whether the walker was in a cell, or beside it, during the last <paramref name="seconds"/>.</summary>
    public bool Passed(int x, int y, double seconds, double now) => BesideWay(x, y, seconds, now) is var (dx, dy) && Math.Max(Math.Abs(dx), Math.Abs(dy)) <= 1;

    /// <summary>How far a cell's middle lies from the nearest place the walker was in during the last <paramref name="seconds"/>.</summary>
    public (double X, double Y) BesideWay(int x, int y, double seconds, double now)
    {
        Advance(now);
        double cx = x + 0.5, cy = y + 0.5;
        if (_past is not [.., var last]) return (cx - _x, cy - _y);
        (double X, double Y) least = (double.PositiveInfinity, double.PositiveInfinity);
        for (int i = _past.Count - 1; ; i--)
        {
            // The straight way between two of its places, as far as it is recent.
            var from = i > 0 ? _past[i - 1] : _past[i];
            double dx = last.X - from.X, dy = last.Y - from.Y, square = dx * dx + dy * dy;
            double oldest = last.At > from.At ? Math.Clamp((now - seconds - from.At) / (last.At - from.At), 0, 1) : 0;
            double t = square > 0 ? Math.Clamp(((cx - from.X) * dx + (cy - from.Y) * dy) / square, oldest, 1) : 1;
            (double X, double Y) off = (cx - from.X - dx * t, cy - from.Y - dy * t);
            if (Math.Max(Math.Abs(off.X), Math.Abs(off.Y)) < Math.Max(Math.Abs(least.X), Math.Abs(least.Y))) least = off;
            if (i <= 0 || from.At <= now - seconds) return least;
            last = from;
        }
    }

    private void Remember(double now)
    {
        if (_past is null) return;
        while (_past.Count > 1 && _past[1].At < now - PastSeconds) _past.RemoveAt(0);
        _past.Add((now, _x, _y));
    }

    /// <summary>Puts the walker in a cell, standing (e.g. the client reported where it is).</summary>
    public void Place(int x, int y, double now)
    {
        PutAt(x + 0.5, y + 0.5);
        _moves = false;
        _stepLeft = 0;
        _clickGoal = null;
        if (_stopping) EndStop();
        (_since, _dx, _dy) = (now, 0, 0);
        Remember(now);
    }

    /// <summary>Puts the walker in a cell without an end to its walk: another body shoved it there.</summary>
    public void Shift(int x, int y, double now)
    {
        Advance(now);
        PutAt(x + 0.5, y + 0.5);
        _stepLeft = 0;
        if (Walking && _clickGoal is { } goal) AimAt(goal.X, goal.Y);
        Remember(now);
    }

    // A delayed tick must never carry a click past its waypoint. Keyboard turns stay unbounded.
    public void WalkTo(int x, int y, double now)
    {
        Advance(now);
        _stopping = false;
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
        (_headX, _headY) = (_dx, _dy);
    }

    /// <summary>The share of the speed walked while the player acts (<see cref="Poe2ActionPace"/>), null for all of it.</summary>
    /// <remarks>A pace carries the one before it, so taking a new one does not change the way so far.</remarks>
    public Poe2ActionPace? Pace { get; set; }

    private (int X, int Y) Here => CellOf(_x, _y);

    // The way to a cell's edge adds up a hair short of it or past it, depending on the times the walk was asked at: a place that
    // close to the edge is in the next cell either way, so looking ahead gives the cell the walk itself gets to.
    private static (int X, int Y) CellOf(double x, double y) => ((int)Math.Floor(x + EdgeTolerance), (int)Math.Floor(y + EdgeTolerance));
    private const double EdgeTolerance = 1e-6;

    /// <summary>The owner's time while it works, infinite otherwise. Asking the walk for a later one walks it there, so the next
    /// echo puts the player ahead of the client: who looks ahead uses <see cref="Peek"/>.</summary>
    public Func<double>? Clock { get; init; }

    /// <summary>Told of a walk asked for more than a frame later than <see cref="Clock"/>; the tests set <see cref="ThrowAhead"/> instead.</summary>
    public Action<string>? AskedAhead { get; set; }
    public static bool ThrowAhead { get; set; }
    private const double AheadTolerance = 1 / 30.0;

    private void NoteAhead(double now)
    {
        if (_past is null || Clock is null || Clock() is var clock && !(now > clock + AheadTolerance)) return;
        if (!ThrowAhead && AskedAhead is null) return;
        var callers = new System.Diagnostics.StackTrace(2, false).GetFrames().Select(f => f.GetMethod()?.Name).Take(6);
        string text = FormattableString.Invariant($"the player's walk was asked {now - clock:0.000} s ahead: {string.Join(" < ", callers)}");
        if (ThrowAhead) throw new InvalidOperationException(text);
        AskedAhead!(text);
    }

    private void Advance(double now)
    {
        NoteAhead(now);
        if (_past is { Count: 0 }) Remember(Math.Min(_since, now));
        Move(now);
        if (_past is [.., var last] && (now > last.At || (_x, _y) != (last.X, last.Y))) Remember(now);
    }

    private void Move(double now)
    {
        double from = Math.Max(_since, _pausedUntil), elapsed = now - from;
        _since = Math.Max(_since, now);
        if (elapsed <= 0 || !Walking) return;
        if (ByRecords && double.IsPositiveInfinity(_remaining))
        {
            // (Who looks ahead asks for a later time than has come: that alone is no silence.)
            if (Math.Min(now, Clock?.Invoke() ?? now) - Math.Max(_recordSeen, _pausedUntil) <= RecordsSilentAfter)
            {
                if (!StandsByRecords && _past is null && Clock?.Invoke() is double clock && now > clock) AdvanceDistance(Going * (now - Math.Max(from, clock)));
                return;
            }
            // The reports of a held direction stay away: she goes on as for a client that never sends one, from where and when the last one came.
            if (!_silent) (_silent, from) = (true, Math.Max(_recordSeen, _pausedUntil));
            elapsed = now - from;
            StandsByRecords = false;
        }
        if (Steer is not null && double.IsPositiveInfinity(_remaining))
        {
            for (double t = from; t < now && Walking;)
            {
                if (t >= _steerUntil)
                {
                    (_steer, _steerUntil) = (Steer(Named, _moves ? (_x - 0.5, _y - 0.5) : null, (_headX, _headY), t), t + RepathEvery);
                    _leg = 0;
                    if (_steer is not null) _stepLeft = 0;
                    _noWay = _steer is { Count: 0 };
                    if (_noWay) (_moves, _steerUntil) = (false, t + RepathWithoutWay);
                }
                double until = Math.Min(now, _steerUntil), way = Going * (Pace?.Seconds(t, until) ?? until - t);
                double part = 1;
                if (_steer is not null)
                {
                    part = HeadFor(way);
                    if ((_headX, _headY) != (_dx, _dy)) TurnHead((until - t) * part);
                }
                else AdvanceDistance(way);
                t = part >= 1 ? until : t + (until - t) * part;
            }
            return;
        }
        double distance = Going * (Pace?.Seconds(from, now) ?? elapsed);
        if (!double.IsFinite(distance)) return;
        double leg = Math.Min(distance, _remaining);
        _remaining -= leg;
        bool completed = AdvanceDistance(leg);
        if (_remaining > 0) return;
        // A slide can spend the last part of a click beside its waypoint. Pay for at most one
        // adjacent, open leg. A blocked corner never gains a free step or another retry.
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
        _stepLeft = 0;
        if (_clickGoal is not null) _named = Here;      // at its end: a slide can bring it there beside the middle
        _clickGoal = null;
        (_dx, _dy) = (0, 0);
        if (_stopping) EndStop();
    }

    // From waypoint to waypoint: the part of the distance until the last one, from where the way on is searched at once.
    private double HeadFor(double distance)
    {
        if (_noWay || !(distance > 0)) return 1;
        for (double left = distance; left > 1e-9;)
        {
            var cell = _steer![_leg];
            double dx = cell.X + 0.5 - _x, dy = cell.Y + 0.5 - _y, far = Math.Sqrt(dx * dx + dy * dy);
            if (far <= 1e-9)
            {
                if (++_leg < _steer.Count) continue;
                _steerUntil = double.NegativeInfinity;
                return 1 - left / distance;
            }
            double step = Math.Min(Math.Min(left, MaxStep), far);
            left -= step;
            (dx, dy) = (dx / far * step, dy / far * step);
            if (_walkable is null && Refuses is null) MoveTo(_x + dx, _y + dy);
            // The client goes from cell to cell of its line; this straight way can touch the corner of a closed one beside it.
            else if (!Go(dx, dy) && !(Math.Abs(dx) >= Math.Abs(dy) ? Part(dx, 0) || Part(0, dy) : Part(0, dy) || Part(dx, 0))) return 1;
        }
        return 1;

        bool Part(double x, double y) => (x != 0 || y != 0) && Go(x, y);
        bool Go(double x, double y)
        {
            var next = CellOf(_x + x, _y + y);
            if (Refuses is not null && next != Here && Refuses(Here, next)) return false;
            if (_walkable is not null) return TryStep(x, y);
            MoveTo(_x + x, _y + y);
            return true;
        }
    }

    private bool AdvanceDistance(double distance)
    {
        if (_walkable is not null && (_headX, _headY) == (_dx, _dy))
        {
            if (AdvanceStraight(distance)) return true;
            if (double.IsFinite(_remaining)) _remaining = 0;
            return false;
        }
        _stepLeft = 0;
        while (distance > 0)
        {
            bool turning = (_headX, _headY) != (_dx, _dy);
            double step = _walkable is null && !turning ? distance : Math.Min(distance, MaxStep);
            distance -= step;
            if (turning) TurnHead(step / Going);
            if (_walkable is null) MoveTo(_x + _headX * step, _y + _headY * step);
            else if (!TryStep(_headX * step, _headY * step) && !Slide(step))
            {
                // A click has a finite destination. Stop on contact instead of walking in
                // place until its distance budget runs out. WASD keeps the held direction.
                if (double.IsFinite(_remaining)) _remaining = 0;
                // A walker still coming round to its direction turns on against the wall: the client turns by its frame
                // time (0x1421ffa01, set at 0x14220028a), not by the way gone.
                else if (turning) continue;
                return false;
            }
        }
        return true;
    }

    private bool AdvanceStraight(double distance)
    {
        while (distance > 0)
        {
            if (_stepLeft <= 0)
            {
                double step = Math.Min(MaxStep, distance + _remaining);
                if (!Plan(_headX, _headY, step))
                {
                    var (a, b) = ((Math.Sign(_headX), 0), (0, Math.Sign(_headY)));
                    if (Math.Abs(_headY) > Math.Abs(_headX)) (a, b) = (b, a);
                    if (!Plan(a.Item1, a.Item2, step) && !Plan(b.Item1, b.Item2, step))
                    {
                        // A sample short of a closed door may move right up to it. Stay on this
                        // side of the grid's rounding tolerance, even when the next frame is late.
                        var cell = Here;
                        double edge = Math.Min(ToEdge(_x, _headX, cell.X), ToEdge(_y, _headY, cell.Y));
                        if (distance < edge) return TryStep(_headX * distance, _headY * distance);
                        double contact = Math.Min(step, edge) - 1e-9;
                        if (contact > 0) TryStep(_headX * contact, _headY * contact);
                        return false;
                    }
                }
            }
            double used = Math.Min(distance, _stepLeft);
            double x = used == _stepLeft ? _stepX : _x + (_stepX - _x) * (used / _stepLeft);
            double y = used == _stepLeft ? _stepY : _y + (_stepY - _y) * (used / _stepLeft);
            var next = CellOf(x, y);
            // Recheck a planned partial step: quest doors and blockers can change between updates.
            if (!CanEnter(next.X, next.Y)) { _stepLeft = 0; continue; }
            MoveTo(x, y);
            _stepLeft -= used;
            distance -= used;
        }
        return true;

        static double ToEdge(double at, double heading, int cell) =>
            heading == 0 ? double.PositiveInfinity : (cell + (heading > 0 ? 1d : 0) - EdgeTolerance - at) / heading;

        bool Plan(double dx, double dy, double step)
        {
            if (dx == 0 && dy == 0) return false;
            var next = CellOf(_x + dx * step, _y + dy * step);
            if (!CanEnter(next.X, next.Y)) return false;
            (_stepX, _stepY, _stepLeft) = (_x + dx * step, _y + dy * step, step);
            return true;
        }
    }

    private void TurnHead(double seconds)
    {
        double dot = _headX * _dx + _headY * _dy, turn = (_turnRate ?? double.PositiveInfinity) * Math.PI / 180 * seconds;
        if (dot > TurnDone || turn >= Math.Acos(Math.Max(dot, -1)))
        {
            (_headX, _headY) = (_dx, _dy);
            return;
        }
        var (sin, cos) = Math.SinCos(_headX * _dy - _headY * _dx < 0 ? -turn : turn);
        (_headX, _headY) = (_headX * cos - _headY * sin, _headX * sin + _headY * cos);
    }

    // Against a wall: the free axis at full speed, the walk's larger component first.
    private bool Slide(double step)
    {
        (double X, double Y) along = (Math.Sign(_headX) * step, 0), across = (0, Math.Sign(_headY) * step);
        if (Math.Abs(_headY) > Math.Abs(_headX)) (along, across) = (across, along);
        return (along != (0, 0) && TryStep(along.X, along.Y)) || (across != (0, 0) && TryStep(across.X, across.Y));
    }

    // A step into a cell that is not walkable is refused, and so is a diagonal step between two blocked cells (a wall
    // corner), unless the walker already stands on a blocked cell (a spawn or an echo off the walkable ground): there it
    // walks freely until it is back on walkable ground.
    private bool TryStep(double dx, double dy)
    {
        double x = _x + dx, y = _y + dy;
        var next = CellOf(x, y);
        if (!CanEnter(next.X, next.Y)) return false;
        MoveTo(x, y);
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