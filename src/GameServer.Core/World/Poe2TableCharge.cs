namespace GameServer.Core.World;

/// <summary>
/// A table_charge action as the client runs it (recorded 2026-12-26, Siro's four; PORTING-POE2.md, "A charge from the table"):
/// <list type="number">
/// <item>ChargeStart with its own moves, when the row has it, towards where the target was at the action's start;</item>
/// <item>the run the same way at the actor's own speed (cells a second) with the row's haste, or at the row's speed without it, until a wall or a body is in the way or the aim is reached
/// (<c>past</c> cells beyond the target); a row that goes onward then runs on until the loop of its clip is over, <see cref="OnwardCells"/> at most;</item>
/// <item>ChargeEnd with its own move. The facing stays that of the start.</item>
/// </list>
/// <paramref name="moves"/>: the actor's movement speed as a factor of its own (stance, slows, the skill's own share); the haste is added to it.
/// <paramref name="loop"/>: the length of the run's clip, seconds, and <paramref name="paced"/> the actor's speed that it goes by: its kind's own, without its speed roll, over its
/// size. The client reckons r = _1 x _2 / speed (0x141ca00c0) and plays the clip in r seconds; but a run that no ChargeStart precedes takes r for the clip's pace until its
/// speed changes, which begins the clip anew (28 Dec: the Rhoas' 0.5378 and, hasted, 0.4812 = r; 1.1077 = 0.533 / r once hasted on the way; the Miller's 0.9328 = 0.533 / r).
/// With <paramref name="through"/> bodies do not stop the run and it ends on the aim itself (a drive_by_charge).
/// </summary>
public sealed class Poe2TableCharge(Poe2AnimationClips.Clip? start, Poe2AnimationClips.Clip end, (int X, int Y) at, (int X, int Y) aim,
    double scale, Poe2AnimationClips.TableCharge row, bool through = false, double own = 0, Func<double>? moves = null, double loop = 0, double paced = 0) : Poe2ClipMove(start ?? end, at, aim, scale)
{
    private const double StepSeconds = 1 / 120.0;
    private const int Far = 200;

    /// <summary>How far past its goal the client lets a run go on (0x141c9f690: a second goal, 100 cells on the same way).</summary>
    public const double OnwardCells = 100;

    /// <summary>Whether a run whose row says so goes on past its goal, and one that hits its target stops there (env <c>Game_POE2_CHARGE_ONWARD</c>, on unless "0").</summary>
    public static bool GoesOnward { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHARGE_ONWARD") != "0";

    /// <summary>Whether its run goes from cell to cell on the client's line (env <c>Game_POE2_CHARGE_CELL_LINE</c>, on unless "0"): the Bresenham line to its goal and, onward,
    /// another one to a second goal (0x141c9f690: the whole way's direction, 100 long, from the cell it stands on). Off: every cell a straight ray touches, also the corners
    /// the client never enters. Seen in the client, 29 Dec: a Rhoa left 907,1122 (room 4, its own) by 906,1121, 904,1120; the ray touches 904,1121 (room 3), where ours
    /// ended the run at once and stood 26 cells apart.</summary>
    public static bool CellLine { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CHARGE_CELL_LINE") != "0";

    // The run's present line, how far along it is (cells as the crow flies, of its whole length) and the cell it has come to.
    private (int X, int Y)[] _line = [];
    private double _gone, _long;
    private int _on;
    private (int X, int Y) _starts;

    private void Lay((int X, int Y) from, (int X, int Y) to)
    {
        _line = [.. ClientPathfinder.Line(from, to)];
        (_long, _on) = (Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2)), 0);
    }

    // A step of the run on its line; whether it is over.
    private bool RunsOn(double way, bool looped, Free free)
    {
        if (_running is null)
        {
            var at = _starts = Cell;
            _running = (at.X, at.Y);
            Lay(at, (_from.X + (int)Math.Round(Math.Cos(Facing) * _length), _from.Y + (int)Math.Round(Math.Sin(Facing) * _length)));
        }
        if (_struck || !(way > 0)) return true;
        _gone += way;
        if (_past >= 0) _past += way;
        if (_past < 0 && _gone > _long)
        {
            if (!GoTo(_line.Length - 1)) return true;
            if (!(row.Onward && GoesOnward && loop > 0)) return true;
            _past = _gone -= _long;
            var goal = _line[^1];
            var (dx, dy) = goal == _starts ? (Math.Cos(Facing), Math.Sin(Facing)) : (goal.X - _starts.X, (double)(goal.Y - _starts.Y));
            double k = OnwardCells / Math.Sqrt(dx * dx + dy * dy);
            Lay(goal, (goal.X + (int)Math.Floor(dx * k + 0.5), goal.Y + (int)Math.Floor(dy * k + 0.5)));
        }
        if (_past >= 0 && (looped || _past > OnwardCells)) return true;
        return !GoTo(_long > 0 ? Math.Min(_line.Length - 1, (int)Math.Round(_gone / _long * (_line.Length - 1))) : 0);

        bool GoTo(int cell)
        {
            for (; _on < cell; _on++)
            {
                if (!free(_line[_on], _line[_on + 1], through || PassesBodies ? "Terrain" : "Everything")) return false;
                _running = (_line[_on + 1].X, _line[_on + 1].Y);
            }
            return true;
        }
    }

    private double _clip, _past = -1, _faster = -1;    // how much of the clip's loop has played (0 to 1), how far past the goal it is (-1: before it), and its last speed
    private bool _restarted = start is not null;
    private bool _struck;

    /// <summary>Whether bodies do not stop its run.</summary>
    public bool PassesBodies => GoesOnward && row.Passes;

    /// <summary>Its hit has met the target it names: the run is over there, unless the row goes through.</summary>
    public void Struck() => _struck = GoesOnward && row.Through == false;

    private readonly (int X, int Y) _from = at;
    private readonly double _scale = scale;

    private readonly Poe2ClipMove? _begins = start is null ? null : new(start, at, aim, scale);
    private readonly double _length = Math.Max(0, Math.Sqrt(Math.Pow(aim.X - at.X, 2) + Math.Pow(aim.Y - at.Y, 2)) + row.Past);
    private Poe2ClipMove? _ends;

    /// <summary>Whether the run is over and its end plays: it stands for a second first, wherever the run took it.</summary>
    public bool Ending => _ends is not null;

    private (double X, double Y)? _running;
    private double _haste = row.Haste ?? 0;

    // Cells a second (0x141c90130). One without a speed of its own to go by (an older file) runs at the row's.
    private double RunSpeed(double step)
    {
        if (row.Haste is null) return row.Speed * MonsterWalk.UnitsToCells;
        if (row.HasteASecond != 0) _haste = Math.Min(row.HasteMost, _haste + row.HasteASecond * step);
        return own * ((moves?.Invoke() ?? 1) + _haste / 100);
    }

    // Plays the run's clip on; whether its loop ends in this step.
    private bool Loops(double step)
    {
        double faster = moves?.Invoke() ?? 1;
        if (_faster >= 0 && Math.Abs(faster - _faster) > 1e-6) (_clip, _restarted) = (0, true);
        _faster = faster;
        double takes = row.Length * row.Takes * MonsterWalk.UnitsToCells / (paced * (faster + _haste / 100));
        if (!(loop > 0) || !(takes > 0) || double.IsInfinity(takes)) return false;
        _clip += step / (_restarted ? takes : loop / takes);
        if (_clip < 1) return false;
        _clip -= 1;
        return true;
    }

    public override (int X, int Y) Cell => _ends?.Cell ?? (_running is { } r ? ((int)Math.Round(r.X), (int)Math.Round(r.Y)) : _begins?.Cell ?? _from);

    /// <summary>What its run pushes in: the row's direction along the run's whole way (null: straight away, as its start and its end do).</summary>
    public Poe2Shove.Push? Push => row.Push != 0 && _running is not null && _ends is null
        ? new(row.Push, ((int)Math.Round(Math.Cos(Facing) * _length), (int)Math.Round(Math.Sin(Facing) * _length))) : null;

    /// <summary>Whether its run has begun (its start's own leap passes bodies by).</summary>
    public bool Began => _running is not null;

    public override bool Over => _ends is { Over: true };

    public override bool Played => _ends is { Played: true };

    /// <summary>The least it still takes, seconds.</summary>
    public double Left { get; private set; } = (start?.Length ?? 0) / 1000.0 + end.Length / 1000.0;

    public override void Step(double seconds, (int X, int Y) target, Free free)
    {
        for (double step; seconds > 1e-9; seconds -= step)
        {
            step = Math.Min(seconds, StepSeconds);
            if (_ends is not null) (_, Left) = (Do(_ends), Math.Max(0, Left - step));
            else if (_begins is { Played: false }) (_, Left) = (Do(_begins), Math.Max(end.Length / 1000.0, Left - step));
            else Run();

            bool Do(Poe2ClipMove part) { part.Pace = Pace; part.Step(step, target, free); return true; }

            void Run()
            {
                if (CellLine)
                {
                    if (RunsOn(RunSpeed(step) * step, Loops(step), free)) End(Cell);
                    return;
                }
                var from = Cell;
                var (x, y) = _running ??= (from.X, from.Y);
                double way = RunSpeed(step) * step;
                double nx = x + Math.Cos(Facing) * way, ny = y + Math.Sin(Facing) * way;
                (int X, int Y) next = ((int)Math.Round(nx), (int)Math.Round(ny));
                // A row without a speed (an older file, or one rounded to 0) goes nowhere: its end plays at once. No such row is known.
                bool reached = !(way > 0) || Math.Pow(nx - _from.X, 2) + Math.Pow(ny - _from.Y, 2) > _length * _length;
                bool looped = Loops(step);
                if (reached && way > 0 && row.Onward && GoesOnward && loop > 0)
                {
                    _past = Math.Max(0, _past) + way;
                    reached = looped || _past > OnwardCells;
                }
                if (_struck) reached = true;
                if (!reached && (next == from || free(from, next, through || PassesBodies ? "Terrain" : "Everything"))) _running = (nx, ny);
                else End(from);
            }

            void End((int X, int Y) at) =>
                _ends = new(end, at, (at.X + (int)Math.Round(Math.Cos(Facing) * Far), at.Y + (int)Math.Round(Math.Sin(Facing) * Far)), _scale);
        }
    }
}
