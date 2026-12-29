namespace GameServer.Core.World;

/// <summary>
/// The server's estimate of a monster (or minion) the client walks from direction moves (S→C 0x64), and the moves that
/// keep the client on it (PORTING-POE2.md, "Monster positions"). The client walks the object (wave 85: as a Move action
/// to a point 16.6 cells ahead, which its pathfinder routes round other bodies and starts again from where it got to,
/// 0x141e5e000) along the last
/// direction at its own speed until a stop; a 0x64 whose cell is under 46 cells from where the client has the object
/// does not put it there but turns it towards a point 180 units (16.6 cells) ahead of that cell on the sent direction
/// (world handler 0x142159271 on Steam build 26744644, with patch_position.py), so a move sent again with the server's
/// current cell pulls a client that drifted off the line back onto it without a snap. So, while walking, the move is sent
/// again every <see cref="CorrectionSeconds"/>, not only when the direction changes, and the estimate keeps a fractional
/// position (each re-plan rounding to whole cells walked it off the client's by up to half a cell).
/// </summary>
public sealed class MonsterWalk
{
    /// <summary>The longest direction sent (the client's own, wave 12). A target nearer than that gets a direction that ends on
    /// it (<see cref="DirectionTo"/>): the client makes the Move's aim of it.</summary>
    public const int DirectionLength = 180;

    /// <summary>A walking object's move is sent again at least this often (seconds), to correct the client's.</summary>
    public const double CorrectionSeconds = 0.25;

    /// <summary>A change of direction smaller than this (summed over both axes) is not sent before the correction is due.</summary>
    public const int TurnThreshold = 12;

    /// <summary>A direction move or a stop (0, 0) for the S→C 0x64, from the cell (X, Y).</summary>
    public readonly record struct Order(int Dx, int Dy, int X, int Y)
    {
        public bool IsStop => Dx == 0 && Dy == 0;
    }

    private double _fromX, _fromY;
    private double _lastSent = double.NegativeInfinity;

    public MonsterWalk(int x, int y, double speed)
    {
        (_fromX, _fromY, To, Speed, _seen) = (x, y, (x, y), speed, (x, y));
    }

    /// <summary>Cells per second.</summary>
    public double Speed { get; set; }

    /// <summary>The leg in progress: from the position at Start to To at Arrive.</summary>
    public (int X, int Y) To { get; private set; }
    public double Start { get; private set; }
    public double Arrive { get; private set; }

    /// <summary>Told to walk in a direction, not yet to stop.</summary>
    public bool Walking { get; private set; }

    /// <summary>Under way at <paramref name="now"/>: it walks, be it on one cell for a while, or a glide (a push, a leap) moves it.</summary>
    public bool UnderWay(double now) => Walking || Start < now && now < Arrive;

    public (int X, int Y) Direction { get; private set; }
    private (int X, int Y) _goal;      // the cell the last leg leads to
    private (int X, int Y) _heading;   // the direction at full length, to tell a turn from a target come nearer

    /// <summary>How the client turns a direction into the Move's aim: Actor own cell + floor(direction × 0.092)
    /// (0x1421a36c0, constant 0x143622a04, floor 0x140168860): 180 units is 16 cells.</summary>
    public const float UnitsToCells = 0.092f;

    /// <summary>The client's re-path timer for an object without a Player component (Actor +0x3dc, set to 0.25 s by
    /// 0x141e50b10, 0x141e50c3a: 0x143622afc): it aims the Move again from where the object got to.</summary>
    public const double RepathSeconds = 0.25;

    /// <summary>
    /// The client's own path search for this object, when set (PORTING-POE2.md, "The client's monster path search"):
    /// given the time, the cell it walks from and the Move's aim, the waypoints the client walks (start first; empty: it
    /// stands). With it, a walking estimate is the client's walk: every direction move the server sends re-paths at
    /// once from the object's cell to cell + the direction (<see cref="UnitsToCells"/>), and again every
    /// <see cref="RepathSeconds"/> from where it got to; between, it walks the path's waypoints at <see cref="Speed"/>
    /// and stands at a path's end (a short path, round a wall or a body). The server's leg (<see cref="To"/>,
    /// <see cref="Arrive"/>) stays its own plan: when the stop goes out the estimate stands where the client's walk got to.
    /// </summary>
    public Func<double, (int X, int Y), (int X, int Y), IReadOnlyList<(int X, int Y)>>? ClientPath { get; set; }

    // The client's walk since the last direction move: each re-path's time, position, path and speed.
    // Due: when the client searches again: after RepathSeconds, or as soon as it has reached the Move's aim, from where it walks on in the
    // same direction without a stop (recorded with build 27491293: in range, stop, re-path and the next Move in one frame).
    private readonly record struct Plan(double T, double X, double Y, (int X, int Y) Cell, IReadOnlyList<(int X, int Y)> Path, double Speed, double Due);
    private readonly List<Plan> _plans = [];

    private bool Simulating => _plans.Count > 0;

    private static (int X, int Y) CellOf(double x, double y) => ((int)Math.Round(x), (int)Math.Round(y));

    // The client's aim from its cell: the direction turned into cells.
    private (int X, int Y) AimFrom((int X, int Y) cell) =>
        (cell.X + (int)MathF.Floor(Direction.X * UnitsToCells), cell.Y + (int)MathF.Floor(Direction.Y * UnitsToCells));

    /// <summary>It walks by the orders S→C 0x1c8, as the official server's monsters do: a leg is a Move to a fixed cell, a chase its attack at whoever
    /// it goes for (<see cref="Follow"/>). Else by direction moves (0x64).</summary>
    public bool ByOrder { get; set; }

    /// <summary>The client keeps an attack order it has not begun: it walks for it by itself until that attack's range holds, whatever 0x64 says
    /// (1.0.1 0x14222f220: a direction changes a Move only). The next order takes its place.</summary>
    public bool HoldsOrder { get; private set; }

    /// <summary>The way the order leads: given the time, the place and the cell there, the waypoints (the first where it stands; none: it stands).</summary>
    public delegate IReadOnlyList<(int X, int Y)> OrderedWay(double t, (double X, double Y) place, (int X, int Y) cell);

    private OrderedWay? _ordered;

    /// <summary>Walks for an attack order until it is told otherwise: along <paramref name="way"/> from where it is, searched anew by every order
    /// and by the client's own timer.</summary>
    public void Follow(OrderedWay way, double now)
    {
        TrackDrift(now);
        var (x, y) = Position(now);
        var at = Cell(now);
        if (!Walking || !Simulating) _entered = at;
        (_ordered, Walking, HoldsOrder) = (way, true, true);
        _plans.Clear();
        _plans.Add(PlanAt(now, x, y, at));
        var path = _plans[^1].Path;
        (_fromX, _fromY, To, Start, Arrive) = (x, y, path.Count > 0 ? path[^1] : at, now, double.PositiveInfinity);
    }

    private bool Follows => Walking && HoldsOrder;

    /// <summary>The attack order has begun or another order has taken its place.</summary>
    public void OrderOver() => HoldsOrder = false;

    /// <summary>It walks for an order and has got as far as its way goes for now.</summary>
    public bool WaitsForAWay(double now)
    {
        if (!Follows || !Simulating) return false;
        var path = _plans[^1].Path;
        return path.Count < 2 || Cell(now) == path[^1];
    }

    // `cell`: the one it has there (Poe2WalkCell), which the client searches from; the walk goes on from the place itself.
    private Plan PlanAt(double t, double x, double y, (int X, int Y) cell)
    {
        if (_ordered is { } ordered) return new(t, x, y, cell, ordered(t, (x, y), cell), Speed, t + RepathSeconds);
        var aim = AimFrom(cell);
        var path = ClientPath!(t, cell, aim);
        double due = RepathSeconds;
        if (aim != cell && path.Count > 1 && path[^1] == aim) due = Math.Min(due, Length(x, y, path) / Math.Max(0.1, Speed));
        return new(t, x, y, cell, path, Speed, t + due);
    }

    // The way from (x, y) along a path's cells after the first.
    private static double Length(double x, double y, IReadOnlyList<(int X, int Y)> path)
    {
        double length = 0;
        foreach (var (wx, wy) in path.Skip(1))
        {
            length += Math.Sqrt((wx - x) * (wx - x) + (wy - y) * (wy - y));
            (x, y) = (wx, wy);
        }
        return length;
    }

    // The direction whose cells (AimFrom) are exactly (dx, dy): floor(direction × 0.092) gives them back for either sign.
    private static (int X, int Y) DirectionTo(int dx, int dy) =>
        ((int)MathF.Ceiling(dx / UnitsToCells), (int)MathF.Ceiling(dy / UnitsToCells));

    /// <summary>The walk may still step through bodies: its search began inside one or on too narrow ground
    /// (<see cref="Poe2Bodies.WalkUntilBlocked"/>, wayOut; set by <see cref="ClientPath"/>, which has the bodies of that moment), and
    /// it has not been on a free cell since.</summary>
    public bool WayOut { get; set; }

    // The last cell the walk was let into (KeepOff).
    private (int X, int Y) _entered;

    /// <summary>The last cell <see cref="KeepOff"/> let the walk into (at its start, the cell it began on).</summary>
    public (int X, int Y) LetInto => _entered;

    /// <summary>The cell the object stands on for the others: the last one <see cref="KeepOff"/> let it into while it walks
    /// along a client path, else the estimate's.</summary>
    public (int X, int Y) StandsOn(double now) => Walking && Simulating ? _entered : Cell(now);

    /// <summary>
    /// The client's check of every cell the walk enters (0x141dea180 → 0x141dea740): the cells entered since the last call are
    /// asked in turn, and at the first that <paramref name="inBody"/> says is inside another's body, the object stands on the
    /// one before until its next re-path. A path is searched round the bodies as they were then; this is what keeps two
    /// objects that walk at the same time apart. With <see cref="WayOut"/> it steps through bodies
    /// until its first free cell.
    /// </summary>
    public void KeepOff(double now, Func<(int X, int Y), bool> inBody) => KeepOff(now, (_, enters) => inBody(enters));

    /// <summary>The same asked with the cell the step leaves and the one it enters.</summary>
    public void KeepOff(double now, Func<(int X, int Y), (int X, int Y), bool> refused)
    {
        if (!(Walking && Simulating)) return;
        var cell = Cell(now);
        if (cell == _entered) return;
        foreach (var next in Poe2Projectiles.LineCells(_entered, cell))
        {
            if (!refused(_entered, next)) WayOut = false;
            else if (!WayOut)
            {
                double timer = _plans[^1].T;
                _plans.Clear();
                _plans.Add(new(timer, _entered.X, _entered.Y, _entered, [_entered], Speed, timer + RepathSeconds));
                return;
            }
            _entered = next;
        }
    }

    // Starts the client's walk again from (x, y) at `now` (a direction move went out, or the object was put elsewhere).
    private void Replan(double x, double y, (int X, int Y) cell, double now)
    {
        if (!Simulating) _entered = cell;
        _plans.Clear();
        if (Walking && (_ordered is not null || ClientPath is not null && Direction != (0, 0))) _plans.Add(PlanAt(now, x, y, cell));
    }

    // Where a plan's walk has the object `dt` seconds on: along its waypoints at its speed, standing at the last.
    private static (double X, double Y) Along(Plan plan, double dt) => Along(plan, dt, out _);

    private static (double X, double Y) Along(Plan plan, double dt, out (int X, int Y) cell)
    {
        double left = Math.Max(0, dt) * plan.Speed, x = plan.X, y = plan.Y;
        cell = plan.Cell;
        for (int k = 1; k < plan.Path.Count; k++)
        {
            var (wx, wy) = plan.Path[k];
            double sx = wx - x, sy = wy - y, seg = Math.Sqrt(sx * sx + sy * sy);
            if (left <= seg)
            {
                if (seg > 0) (x, y) = (x + sx * left / seg, y + sy * left / seg);
                cell = Poe2WalkCell.Reached(cell, (wx, wy), x, y);
                return (x, y);
            }
            left -= seg;
            (x, y) = (wx, wy);
            cell = (wx, wy);
        }
        if (!Poe2WalkCell.Enabled) cell = CellOf(x, y);
        return (x, y);
    }

    // The client's walk at `now`: the re-paths due by then are made (lazily, once each), then the last one walked on.
    private (double X, double Y) Simulated(double now) => Simulated(now, out _);

    private (double X, double Y) Simulated(double now, out (int X, int Y) cell)
    {
        while (now >= _plans[^1].Due)
        {
            var last = _plans[^1];
            double t = last.Due;
            var (x, y) = Along(last, t - last.T, out var at);
            _plans.Add(PlanAt(t, x, y, at));
        }
        return Known(now, out cell);
    }

    // Where the plans already made have it, and its cell there.
    private (double X, double Y) Known(double now, out (int X, int Y) cell)
    {
        for (int k = _plans.Count - 1; k >= 0; k--)
            if (_plans[k].T <= now) return Along(_plans[k], now - _plans[k].T, out cell);
        return Along(_plans[0], 0, out cell);
    }

    /// <summary>Where the estimate has the object at <paramref name="now"/>, in fractional cells.</summary>
    public (double X, double Y) Position(double now)
    {
        if (Walking && Simulating) return Simulated(now);
        if (now >= Arrive || Arrive <= Start) return (To.X, To.Y);
        double t = Math.Max(0, (now - Start) / (Arrive - Start));
        return (_fromX + (To.X - _fromX) * t, _fromY + (To.Y - _fromY) * t);
    }

    /// <summary>The cell the estimate has the object on at <paramref name="now"/>.</summary>
    public (int X, int Y) Cell(double now)
    {
        if (Walking && Simulating)
        {
            Simulated(now, out var cell);
            return cell;
        }
        var (x, y) = Position(now);
        return CellOf(x, y);
    }

    /// <summary>The cell at <paramref name="now"/> on the client paths already made, without making the re-paths due
    /// by then: another object's path search asks this for the bodies round it (a re-path here would search again
    /// and could ask the first object back).</summary>
    public (int X, int Y) KnownCell(double now)
    {
        if (!(Walking && Simulating)) return Cell(now);
        Known(now, out var cell);
        return cell;
    }

    /// <summary><see cref="KnownCell"/> with its fraction: a reading, no re-path is made.</summary>
    public (double X, double Y) KnownPosition(double now)
    {
        if (!(Walking && Simulating)) return Position(now);
        return Known(now, out _);
    }

    /// <summary>The cell the object will have at <paramref name="then"/> if nothing new is sent after <paramref name="now"/>:
    /// on along the client path it walks at <paramref name="now"/>, up to the leg's end. Makes no re-path.</summary>
    public (int X, int Y) CellAhead(double now, double then)
    {
        if (!(Walking && Simulating)) return Cell(then);
        Position(now);
        return KnownCell(Math.Max(now, Math.Min(then, Arrive)));
    }


    // Where Drift was last brought up to date.
    private (double X, double Y)? _driftAt;

    /// <summary>How far (cells) the client's object may be from the estimate, as far as the server can tell (wave 85):
    /// a share of every cell walked since the last hard set (<see cref="MonsterCrowd.SpeedTolerance"/>: a correction
    /// bends the client back onto the line but does not fix a lag along it). <see cref="Synced"/> clears it.</summary>
    public double Drift { get; private set; }

    // The cell the object was last seen on, and how often it was another than the time before.
    private (int X, int Y) _seen;
    private int _steps;

    private void See((int X, int Y) cell)
    {
        if (cell == _seen) return;
        (_seen, _steps) = (cell, _steps + 1);
    }

    /// <summary>A count that grows whenever the object has moved to another cell since it was last asked for or the walk last
    /// turned, stopped or was put elsewhere: two equal ones mean that it stood still between, also when its cell is the same again.</summary>
    public int Steps(double now)
    {
        See(Cell(now));
        return _steps;
    }

    // Adds the walk since the last update to Drift.
    private void TrackDrift(double now)
    {
        var p = Position(now);
        See(Cell(now));
        if (_driftAt is { } last)
            Drift += Math.Sqrt((p.X - last.X) * (p.X - last.X) + (p.Y - last.Y) * (p.Y - last.Y)) * MonsterCrowd.SpeedTolerance;
        _driftAt = p;
    }

    /// <summary>The client was put on the estimate (a teleport, a create): no drift.</summary>
    public void Synced(double now) => (Drift, _driftAt) = (0, Position(now));

    /// <summary>
    /// Puts the estimate where the client shows the object (<paramref name="cell"/>, from a C→S 0x1a5 that names it as
    /// its target: the builder 0x14211ef20, called from 0x14211ee50, writes the object's own grid cell
    /// <c>[entity +0x98] +0x444</c>), without a message: the client is already there. A walking estimate goes on from
    /// that cell to the leg's end at the same speed, so the next correction is sent from the client's own cell and bends
    /// nothing. The client's own position clears <see cref="Drift"/>.
    /// </summary>
    public void Anchor((int X, int Y) cell, double now)
    {
        See(Cell(now));
        _seen = cell;   // the estimate is set right, the object did not move
        var (x, y) = ((double)cell.X, (double)cell.Y);
        if (Walking && now < Arrive)
        {
            double dx = To.X - x, dy = To.Y - y;
            (_fromX, _fromY, Start, Arrive) = (x, y, now, Follows ? Arrive : now + Math.Sqrt(dx * dx + dy * dy) / Math.Max(0.1, Speed));
        }
        else (_fromX, _fromY, To, Start, Arrive) = (x, y, cell, now, now);
        _entered = cell;
        if (Simulating) Replan(x, y, cell, now);
        (Drift, _driftAt) = (0, (x, y));
    }

    /// <summary>Moves the estimate in a straight line from where it is at <paramref name="now"/> to <paramref name="cell"/>,
    /// arriving at <paramref name="arrive"/>, walking nowhere (no message: the client's own action moves the object, a
    /// boss's leap: <see cref="Protocol.Instance.BossBodyMovesPoe2"/>).</summary>
    public void Glide((int X, int Y) cell, double now, double arrive)
    {
        TrackDrift(now);
        var (x, y) = Position(now);
        (_fromX, _fromY, To, Start, Arrive, Walking) = (x, y, cell, now, Math.Max(now, arrive), false);
        _ordered = null;
        _plans.Clear();
        _driftAt = (x, y);
    }

    private const int JumpCells = 6;
    private const double JumpTold = 0.3;    // ours: more than a message's way there, the client's frame and the way back
    private ((int X, int Y) From, double At)? _jumped;

    /// <summary>Whether <paramref name="cell"/>, told by the client as the object's own, is still from before the estimate was put elsewhere: it was sent
    /// while the message that moves the object was on its way.</summary>
    public bool FromBeforeAJump((int X, int Y) cell, double now)
    {
        if (_jumped is not { } j || now - j.At > JumpTold) return false;
        var at = Cell(now);
        double Off((int X, int Y) a) => Math.Pow(a.X - cell.X, 2) + Math.Pow(a.Y - cell.Y, 2);
        return Off(j.From) < Off(at);
    }

    /// <summary>Puts the estimate on <paramref name="cell"/> at once, walking nowhere (no message; the caller sends any).</summary>
    public void Place((int X, int Y) cell, double now)
    {
        var from = Cell(now);
        if (Math.Abs(from.X - cell.X) + Math.Abs(from.Y - cell.Y) >= JumpCells) _jumped = (from, now);
        TrackDrift(now);
        (_fromX, _fromY, To, Start, Arrive, Walking) = (cell.X, cell.Y, cell, now, now, false);
        _ordered = null;
        _plans.Clear();
        _driftAt = (cell.X, cell.Y);
        See(cell);
    }

    /// <summary>A push has put it on <paramref name="cell"/>. The client's walk outlasts one and goes on from there at once in its direction (the lab's
    /// Titan, build 27491293, 2026-12-27, 16:09:36: pushed 1.4 cells back in 0.12 s, then on at full speed, while the server's stood until its next
    /// decision, ten cells behind); one that does not walk stands there. No message.</summary>
    public void PushedTo((int X, int Y) cell, double now)
    {
        if (!Walking)
        {
            Place(cell, now);
            return;
        }
        double drift = Drift;       // (nothing was heard of the client's own place)
        Anchor(cell, now);
        Drift = drift;
    }

    /// <summary>Another speed from now on, also for the leg in progress: a client that is told a stat takes it at its next step. No message.</summary>
    public void Pace(double speed, double now)
    {
        if (Math.Abs(speed - Speed) < 1e-9) return;
        TrackDrift(now);
        var (x, y) = Position(now);
        var at = Cell(now);
        bool goes = Walking && now < Arrive;
        Speed = speed;
        if (!goes) return;
        double dx = To.X - x, dy = To.Y - y;
        (_fromX, _fromY, Start, Arrive) = (x, y, now, Follows ? Arrive : now + Math.Sqrt(dx * dx + dy * dy) / Math.Max(0.1, Speed));
        if (Simulating) Replan(x, y, at, now);
    }

    private double _pausedUntil = double.NegativeInfinity;

    /// <summary>Whether it stands still on its way (<see cref="Pause"/>).</summary>
    public bool Paused(double now) => Walking && now < _pausedUntil;

    /// <summary>Stands until <paramref name="until"/> and then walks on the same way: the client keeps an object's walk through a flinch. No message.</summary>
    public void Pause(double now, double until)
    {
        if (!Walking || until <= now) return;
        TrackDrift(now);
        var (x, y) = Position(now);
        var at = Cell(now);
        double left = Math.Max(0, Arrive - Math.Max(now, Start));
        (_fromX, _fromY, Start, Arrive, _pausedUntil) = (x, y, until, until + left, until);
        if (Simulating) Replan(x, y, at, until);
    }

    /// <summary>Stands where the estimate is at <paramref name="now"/>; the stop to send when it was walking.</summary>
    public Order? Stop(double now)
    {
        var at = Cell(now);
        bool was = Walking || HoldsOrder;
        Place(at, now);
        return was ? new Order(0, 0, at.X, at.Y) : null;
    }

    /// <summary>The stop at the end of the leg, once it is reached.</summary>
    public Order? Tick(double now)
    {
        if (!Walking || now < Arrive) return null;
        TrackDrift(now);
        if (Simulating)
        {
            // The client stops where its own walk got to (a stop never moves the object).
            var (x, y) = Simulated(now, out var stands);
            (_fromX, _fromY, To, Start, Arrive) = (x, y, stands, now, now);
            _plans.Clear();
        }
        Walking = false;
        if (_ordered is not null)
        {
            // An ordered Move that has come to its cell is over in the client too.
            _ordered = null;
            if (To == _goal) return null;
        }
        return new Order(0, 0, To.X, To.Y);
    }

    /// <summary>Whether the walk has got anywhere since its last leg was planned (half a cell; a body or a wall can hold it).</summary>
    public bool CameOn(double now)
    {
        var (x, y) = Position(now);
        return Math.Abs(x - _fromX) + Math.Abs(y - _fromY) >= 0.5;
    }

    /// <summary>It does not leave its place before this time (a pinned monster).</summary>
    public double HeldUntil { get; set; } = double.NegativeInfinity;

    /// <summary>Walks on to <paramref name="target"/> from where the estimate is at <paramref name="now"/>; the move to send
    /// (a new or turned direction, a correction, or a stop when already there), or null. A correction is due every
    /// <paramref name="correction"/> seconds (infinity: only on a turn). With <paramref name="onlyWithAWay"/> it stands, and
    /// nothing but a stop is sent, while <see cref="ClientPath"/> finds no way for the order: a client whose object is a cell
    /// beside the estimate may find one, and walks off alone.</summary>
    public Order? Go((int X, int Y) target, double now, double correction = CorrectionSeconds, bool onlyWithAWay = false)
    {
        if (now < HeldUntil) return Stop(now);
        TrackDrift(now);
        var (x, y) = Position(now);
        var at = Cell(now);
        double dx = target.X - x, dy = target.Y - y, length = Math.Sqrt(dx * dx + dy * dy);
        if (target == at || length < 0.5) return Stop(now);
        bool over = Walking && now >= Arrive;
        if (ByOrder && Walking && !over && !HoldsOrder && target == _goal && (!Simulating || _plans[^1].Speed == Speed)) return null;     // it is on its way there
        (_fromX, _fromY, To, Start, Arrive) = (x, y, target, now, now + length / Math.Max(0.1, Speed));
        var heading = ((int)Math.Round(dx * DirectionLength / length), (int)Math.Round(dy * DirectionLength / length));
        bool turned = Math.Abs(heading.Item1 - _heading.X) + Math.Abs(heading.Item2 - _heading.Y) >= TurnThreshold;
        if (!ByOrder && Walking && !turned && !over && now - _lastSent < correction - 1e-9) return null;
        // The client searches a way to the aim, not to the target: one past a target nearer than the longest direction made
        // it look for a way through or round whoever stands there.
        var direction = DirectionTo(target.X - at.X, target.Y - at.Y);
        if ((long)direction.X * direction.X + (long)direction.Y * direction.Y > DirectionLength * DirectionLength) direction = heading;
        bool walked = Walking;
        (Walking, Direction, _heading, _lastSent, _goal) = (true, direction, heading, now, target);
        _ordered = ByOrder && ClientPath is { } way ? (t, _, cell) => way(t, cell, target) : null;
        Replan(x, y, at, now);
        // Round a wall or a body it takes longer than straight on.
        if (_ordered is not null && _plans[^1].Path is { Count: > 1 } path) Arrive = now + Length(x, y, path) / Math.Max(0.1, Speed);
        if (onlyWithAWay && Simulating && _plans[^1].Path.Count < 2)
        {
            Walking = walked;
            return Stop(now);
        }
        return new Order(direction.X, direction.Y, at.X, at.Y);
    }
}