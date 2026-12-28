namespace GameServer.Core.World;

/// <summary>
/// A table_charge action as the client runs it (recorded 2026-12-26, Siro's four; PORTING-POE2.md, "A charge from the table"):
/// <list type="number">
/// <item>ChargeStart with its own moves, when the row has it, towards where the target was at the action's start;</item>
/// <item>the run the same way at the actor's own speed (cells a second) with the row's haste, or at the row's speed without it, until a wall or a body is in the way or the aim is reached
/// (<c>past</c> cells beyond the target);</item>
/// <item>ChargeEnd with its own move. The facing stays that of the start.</item>
/// </list>
/// <paramref name="moves"/>: the actor's movement speed as a factor of its own (stance, slows, the skill's own share); the haste is added to it.
/// With <paramref name="through"/> bodies do not stop the run and it ends on the aim itself (a drive_by_charge).
/// </summary>
public sealed class Poe2TableCharge(Poe2AnimationClips.Clip? start, Poe2AnimationClips.Clip end, (int X, int Y) at, (int X, int Y) aim,
    double scale, Poe2AnimationClips.TableCharge row, bool through = false, double own = 0, Func<double>? moves = null) : Poe2ClipMove(start ?? end, at, aim, scale)
{
    private const double StepSeconds = 1 / 120.0;
    private const int Far = 200;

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

    public override (int X, int Y) Cell => _ends?.Cell ?? (_running is { } r ? ((int)Math.Round(r.X), (int)Math.Round(r.Y)) : _begins?.Cell ?? _from);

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
                var from = Cell;
                var (x, y) = _running ??= (from.X, from.Y);
                double way = RunSpeed(step) * step;
                double nx = x + Math.Cos(Facing) * way, ny = y + Math.Sin(Facing) * way;
                (int X, int Y) next = ((int)Math.Round(nx), (int)Math.Round(ny));
                // A row without a speed (an older file, or one rounded to 0) goes nowhere: its end plays at once. No such row is known.
                bool reached = !(way > 0) || Math.Pow(nx - _from.X, 2) + Math.Pow(ny - _from.Y, 2) > _length * _length;
                if (!reached && (next == from || free(from, next, through ? "Terrain" : "Everything"))) _running = (nx, ny);
                else _ends = new(end, from, (from.X + (int)Math.Round(Math.Cos(Facing) * Far), from.Y + (int)Math.Round(Math.Sin(Facing) * Far)), _scale);
            }
        }
    }
}
