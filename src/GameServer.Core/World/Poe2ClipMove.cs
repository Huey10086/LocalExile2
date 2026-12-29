namespace GameServer.Core.World;

/// <summary>
/// Where a clip that moves its object has it (PORTING-POE2.md, "A clip that moves its monster"): the .ao's MoveEventTypes
/// along the object's facing, and its turn events, which turn that facing to the target meanwhile.
/// </summary>
/// <para>A clip without such an event may have a root motion instead (its rig's .amd): the object follows it along the facing it
/// started with (0x141cc5790 → Positioned 0x1420f5ac0; the cell's step 0x1421adb50, the drawn body's 0x1421af910);
/// the first step that is refused, by a wall or by a body, ends that movement for the rest of the clip (its stepper
/// 0x1420f4150 → 0x1420fe550, which takes the mover's speed away), also when the way is free again a moment later.</para>
/// <param name="scale">The actor's scale (ModelSizeMultiplier / 100, Positioned +0x474 / +0x478).</param>
public class Poe2ClipMove(Poe2AnimationClips.Clip clip, (int X, int Y) at, (int X, int Y) aim, double scale)
{
    /// <summary>Whether an object may go from a cell to the next with what stops the move.</summary>
    public delegate bool Free((int X, int Y) here, (int X, int Y) there, string stops);

    private const double ToRadians = Math.PI / 180;

    /// <summary>
    /// Whether bodies stop a clip's move event only until a part of it has come to no cell (env <c>Game_POE2_CLIP_PASS=1</c>; off). A trial, not a finding:
    /// the lab's places of 2026-12-27 that show Jamanra, Geonor and Micata go through the player are the client's exact places (Positioned +0x4b4),
    /// and those come back to the server's cell. The client's cells (+0x44c), recorded before for the same clip of Geonor's, stop at her.
    /// Until both are read side by side the server keeps to the cells.
    /// </summary>
    public static bool PassesAfterPause { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CLIP_PASS") == "1";

    /// <summary>The same for this move alone.</summary>
    public bool Passes { get; init; } = PassesAfterPause;

    /// <summary>
    /// Whether a target update whose third word is 0 leaves the object's facing alone (env <c>Game_POE2_CLIP_TURN_FOLLOW</c>, on unless "0"). *Read* in the
    /// client 1.0.1: the event's start keeps that word (+0x70) as the action's "follows its target" (+0x294, 0x141c2c700); without it the
    /// tick (0x141c25de0) is given no cell to aim at (+0x2a0) and turns nobody. Seven clip windows have it, one is the King in the Mists' shot (spellcast_01).
    /// </summary>
    public static bool FollowsOnlyWhenTold { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CLIP_TURN_FOLLOW") != "0";

    private static bool Follows(Poe2AnimationClips.Turn turn) => !FollowsOnlyWhenTold || turn.Kind != "update" || turn.Data.Length < 3 || turn.Data[2] != 0;

    // How long a curve that had moved must stand for a part that comes to no cell of its own. (Ours: the records' stand 400 ms; a curve's turning
    // point can stand a frame or two by its rounding.)
    private const double PauseMs = 50;

    // From the first body it went through on, the move goes one cell at a time and is laid out anew after each, a world step of the client's later.
    // (Inferred: recorded are 17 to 19 cells of 32, 11 to 13 of 38 and 24 of 43, also past the body; this gives as many within a few.)
    private const double AnewSeconds = 1 / 60.0;

    /// <summary>The sizes of the object and of its target together. (Inferred: nearer than this a target does not turn it; Jamanra beyond her went on
    /// ahead in one window of his turns, and came back to her in the next one from 17 cells away.)</summary>
    public int Touch { get; init; }

    private bool _through;      // such a part has come: bodies no longer stop this move
    private bool _went;         // it has gone through one
    private double _anewAt;
    private double _pausedAt = double.PositiveInfinity;     // (ms) when the curve of this move stands for the first time after it has moved

    private static double PausedAt(Poe2AnimationClips.BodyMove move)
    {
        if (move.Path is not { } path) return double.PositiveInfinity;
        for (int a = 1, b; a < path.Length - 1; a = b)
        {
            for (b = a + 1; b < path.Length && path[b][1] == path[a][1]; ) b++;
            if (path[a][1] != 0 && b < path.Length && path[b - 1][0] - path[a][0] >= PauseMs) return path[a][0];
        }
        return double.PositiveInfinity;
    }

    private readonly Poe2AnimationClips.BodyMove[] _moves = clip.BodyMoves ?? [];
    private readonly Poe2AnimationClips.Turn[] _turns = clip.Turns ?? [];
    private readonly double[] _rotateTo = [.. (clip.Turns ?? []).Select(_ => double.NaN)];
    private double _x = at.X, _y = at.Y, _time;
    private Poe2AnimationClips.BodyMove? _current;

    /// <summary>The seconds of a step. (A root motion hangs on the client's frames a little, see MoveAlong; a record is played at its own.)</summary>
    public double Frame { get; init; } = 1 / 120.0;

    /// <summary>The seconds of the clip that play in one second. The turns to the target go by the second, not by the clip: its rates are
    /// degrees a second however fast it plays (Count Geonor's combo at 1.9, recorded: 49 to 58 degrees, 52 by the second, 102 by the clip).</summary>
    public double Pace { get; set; } = 1;

    /// <summary>Its facing, radians (the action's start turns it to its aim).</summary>
    public double Facing { get; protected set; } = at == aim ? Math.PI / 2 : Math.Atan2(aim.Y - at.Y, aim.X - at.X);

    public virtual (int X, int Y) Cell => ((int)Math.Round(_x), (int)Math.Round(_y));

    /// <summary>
    /// The action has no target object, so the clip's target updates turn it only to the direction it was last given
    /// (S→C 0x1cb: Actor vtable +0x138, <c>0x14222d890</c> → <c>0x141c1fe80</c>, which keeps the cell less the object's own,
    /// +0x298; all 82 action classes say relative, vtable +0x140). Each window begins and ends without one.
    /// </summary>
    public bool Steered { get; init; }

    // From this event on the target updates turn it away from the target (the clip's own name for it; recorded twice for the Arbiter of Divinity's
    // swooping_dash_01, the only clip that has it: he dashes past her and slides back to her, his back first). To the clip's end: inferred.
    private readonly double _awayFrom = clip.Events?.GetValueOrDefault("bb_invert_target_tracking") is [var ms, ..] ? ms / 1000.0 : double.PositiveInfinity;

    private double? _wanted;
    private int _window = -1;

    /// <summary>The target update that runs now (its index), -1 for none.</summary>
    public int Window => Array.FindIndex(_turns, t => t.Kind == "update" && _time >= t.At / 1000.0 && _time < t.End / 1000.0);

    /// <summary>Whether a move starts inside a target update that has a rate: its direction hangs on how far the object has
    /// turned by then.</summary>
    public bool TurnsIntoMoves => _moves.Any(m => _turns.Any(t => t.Kind == "update" && Word(t, 0) > 0 && m.At > t.At && m.At < t.End));

    /// <summary>Whether the first move has begun, and the seconds of the clip to the next one in this window.</summary>
    public (bool Moving, double? Next) Ahead(int window) => (_moves.Any(m => _time >= m.At / 1000.0),
        _moves.Where(m => m.At / 1000.0 > _time && m.At < _turns[window].End).Select(m => (double?)(m.At / 1000.0 - _time)).Min());

    /// <summary>A re-aim that reaches the object: taken in a target update only (else the client's base action ignores the cell).</summary>
    public void Steer(double direction)
    {
        if (Window >= 0) (_wanted, _window) = (direction, Window);
    }

    /// <summary>The facing <paramref name="seconds"/> of turning to <paramref name="target"/> lead to, the side kept while the
    /// target is behind: <paramref name="side"/> is 0 before one is chosen.</summary>
    public double Towards((int X, int Y) target, int window, double seconds, ref int side)
    {
        var cell = Cell;
        if (target == cell || seconds <= 0) return Facing;
        double rest = Math.IEEERemainder(Math.Atan2(target.Y - cell.Y, target.X - cell.X) - Facing, 2 * Math.PI);
        if (Math.Abs(rest) <= Math.PI / 2) side = 0;
        else if (side == 0) side = rest < 0 ? -1 : 1;
        else if (Math.Sign(rest) != side) rest += side * 2 * Math.PI;
        var turn = _turns[window];
        double rate = Math.Abs(Word(turn, 0) + Word(turn, 1) * (_time - turn.At / 1000.0) / ((turn.End - turn.At) / 1000.0));
        double most = rate * ToRadians * seconds / Pace;
        return Facing + Math.Clamp(rest, -most, most);
    }

    /// <summary>Whether the last move has ended.</summary>
    public virtual bool Over => _moves.Length > 0 || _root.Length == 0 ? _moves.All(m => _time >= m.End / 1000.0) : _time >= _rootEnd - 1e-9 && (_refused || _part >= 1);

    /// <summary>Whether the clip has played to its end.</summary>
    public virtual bool Played => _time >= clip.Length / 1000.0;

    private readonly float[] _root = clip.BodyMoves is { Length: > 0 } ? [] : clip.Root ?? [];
    private readonly Stretch[] _stretches = Stretches(clip);
    private readonly double _rootEnd = RootEnd(clip, scale);
    private bool _refused;      // a step of the root motion was: it is over
    private int _stretch = -1;                  // of the root motion: the one that plays,
    private double _along, _part;               // the seconds of the curve read so far, the part of this stretch's way gone,
    private double _wayX = at.X, _wayY = at.Y;  // where the curve has it at the stretch's end,
    private (int X, int Y) _from, _goal;        // and its cells

    /// <summary>Whether the clip takes its object anywhere: a move of its own, or a root motion of a cell or more.</summary>
    public bool Goes => _moves.Length > 0 || _root.Length > 1 && (_root.Max() - _root.Min()) * MonsterWalk.UnitsToCells * scale >= 1;

    // When the root motion stays within half a cell of its end.
    private static double RootEnd(Poe2AnimationClips.Clip clip, double scale)
    {
        if (clip.Root is not { Length: > 1 } root) return 0;
        int last = Array.FindLastIndex(root, r => Math.Abs(r - root[^1]) * MonsterWalk.UnitsToCells * scale > 0.5);
        return (last + 1) * clip.Length / 1000.0 / (root.Length - 1);
    }

    // A piece of the root motion that goes one way only, ahead or back: seconds, units.
    private readonly record struct Stretch(double At, double End, double Way);

    // The client cuts the curve at its turning points (inferred from the records' 0x102: ends 233, 300, 467, 1333, 1466 and 1833 ms, a
    // whole of 486 units there and back at Positioned +0x2b0).
    private static Stretch[] Stretches(Poe2AnimationClips.Clip clip)
    {
        if (clip.BodyMoves is { Length: > 0 } || clip.Root is not { Length: > 1 } root) return [];
        var list = new List<Stretch>();
        double each = clip.Length / 1000.0 / (root.Length - 1);
        for (int i = 1, a = 0; i < root.Length; i++)
        {
            if (i < root.Length - 1 && ((double)root[i + 1] - root[i]) * ((double)root[i] - root[a]) >= 0) continue;
            list.Add(new(a * each, i * each, (double)root[i] - root[a]));
            a = i;
        }
        return [.. list];
    }

    // The part of a stretch's way that is gone when the curve is read at a moment of it.
    private double Part(int stretch, double time)
    {
        var s = _stretches[stretch];
        if (s.Way == 0) return 1;
        double at = Math.Clamp(time / (clip.Length / 1000.0), 0, 1) * (_root.Length - 1);
        int n = Math.Min((int)at, _root.Length - 2);
        double units = _root[n] + (_root[n + 1] - _root[n]) * (at - n), before = _root[(int)Math.Round(s.At / (clip.Length / 1000.0) * (_root.Length - 1))];
        return Math.Clamp((units - before) / s.Way, 0, 1);
    }

    // The client's stepper of the cell (Positioned +0x210, 0x1421adb50 -> 0x1421ba700, read): each stretch is a move of its own to a cell,
    // in the stretch's time. The curve is read at a moment of its own (+0x2d0), which goes on by the read stretch's length for the
    // playing one's time, and not at all while a stretch comes to no cell. So after one that rounds to nothing the next is read from the
    // curve's part before it, and goes evenly where the curve would start slowly; its end is reached at its time all the same.
    // What a frame reads past a stretch's end is carried over, so the client's own way hangs a little on its frame rate; ours is 120.
    private void MoveAlong(double step, Free free)
    {
        if (_refused) return;
        int now = Array.FindLastIndex(_stretches, s => _time >= s.At - 1e-9);
        var playing = _stretches[now];
        if (now != _stretch)
        {
            // To the cell the curve comes to from the first one's middle (inferred from the records), not from the last stretch's cell.
            (_stretch, _part, _lost, _from) = (now, 0, 0, Cell);
            _wayX += Math.Cos(Facing) * playing.Way * MonsterWalk.UnitsToCells * scale;
            _wayY += Math.Sin(Facing) * playing.Way * MonsterWalk.UnitsToCells * scale;
            _goal = ((int)Math.Floor(_wayX + 0.5), (int)Math.Floor(_wayY + 0.5));
        }
        int dx = _goal.X - _from.X, dy = _goal.Y - _from.Y, cells = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (cells == 0) { _part = 1; return; }
        int read = Math.Max(0, Array.FindLastIndex(_stretches, s => _along >= s.At - 1e-9));
        var from = _stretches[read];
        var rate = _stretches[Math.Min(read, now)];
        double next = Math.Min(clip.Length / 1000.0, _along + step * (rate.End - rate.At) / (playing.End - playing.At));
        // (Past the read stretch's end its length still counts, as in the client: 0x1421baa63 divides by the first one's.)
        double gone = Part(read, next) - Part(read, _along);
        for (int n = read + 1; n < _stretches.Length && _stretches[n].At < next; n++) gone += from.Way == 0 ? 0 : Part(n, next) * Math.Abs(_stretches[n].Way / from.Way);
        int Gone() => (int)Math.Floor((_lost < 1 ? (_part - _lost) / (1 - _lost) : 1) * cells + 1e-6);
        int before = Gone();
        (_along, _part) = (next, _time + step >= playing.End - 1e-9 ? 1 : Math.Min(1, _part + gone));
        int after = Gone();
        for (int n = before + 1; n <= after; n++)
        {
            (int X, int Y) there = (_from.X + (int)Math.Round((double)dx * n / cells), _from.Y + (int)Math.Round((double)dy * n / cells));
            if (there != Cell && !free(Cell, there, "Everything")) { _refused = true; return; }
            (_x, _y) = there;
        }
    }

    /// <summary>
    /// The object is pushed while its clip plays, until <paramref name="seconds"/> later: the clip goes on and turns it, but what it would have
    /// moved it meanwhile is lost. Recorded 2026-12-27 (look-join-mid11-hits1, 18:16:30.18): her Wind Dancer pushed Count Geonor one cell just as
    /// the 80 units of his thrust began (ice_stab_01, 1461 to 1567 ms); he stayed there and then made the curve's later -11, +15 and -24 units from
    /// the cell the push had put him on.
    /// </summary>
    /// <returns>False when a move of the clip begins meanwhile: that one takes the push over (recorded three times, 18:16:45 and later: pushed 40 ms
    /// before the thrust, he goes ahead from the cell the push had put him on).</returns>
    public bool Wait(double seconds, (int X, int Y) target)
    {
        if (_moves.Any(m => m.At / 1000.0 > _time && m.At / 1000.0 <= _time + seconds)) return false;
        for (double step; seconds > 1e-9; seconds -= step)
        {
            step = Math.Min(seconds, Frame);
            Turn(target, step);
            _time += step;
        }
        return true;
    }

    /// <summary>The push is over and has put it on <paramref name="cell"/>: what is left of the clip's way starts there, in the direction it faces now.
    /// (Recorded for a stretch that was under way too: the Count's combo_01 went on ahead, 18:16:47.95.)</summary>
    public void PushedTo((int X, int Y) cell)
    {
        (_x, _y) = cell;
        (_again, _rest, _refused) = (true, 0, false);
        if (_stretches.Length == 0) return;
        _stretch = Math.Max(0, Array.FindLastIndex(_stretches, s => _time >= s.At - 1e-9));
        (_along, _from, _lost) = (_time, cell, Part(_stretch, _time));
        _part = _lost;
        double left = _stretches[_stretch].Way * (1 - _lost) * MonsterWalk.UnitsToCells * scale;
        (_wayX, _wayY) = (cell.X + Math.Cos(Facing) * left, cell.Y + Math.Sin(Facing) * left);
        _goal = ((int)Math.Floor(_wayX + 0.5), (int)Math.Floor(_wayY + 0.5));
    }

    private double _lost;       // the part of this stretch's way that was gone when a push ended

    /// <summary>Plays <paramref name="seconds"/> of the clip with the target on <paramref name="target"/>.</summary>
    public virtual void Step(double seconds, (int X, int Y) target, Free free)
    {
        for (double step; seconds > 1e-9; seconds -= step)
        {
            step = Math.Min(seconds, Frame);
            Turn(target, step);
            Move(step, free);
            _time += step;
        }
    }

    // The client's action update (0x141c16110): from the object's cell to the target's, the shorter way round, by the event's rate.
    private void Turn((int X, int Y) target, double step)
    {
        var cell = Cell;
        if (Steered && Window != _window) (_wanted, _window) = (null, Window);
        for (int n = 0; n < _turns.Length; n++)
        {
            var turn = _turns[n];
            double begin = turn.At / 1000.0, end = turn.End / 1000.0;
            if (_time < begin || _time >= end) continue;
            double first = Word(turn, 0), second = Word(turn, 1), third = Word(turn, 2);
            if (turn.Kind == "rotate")
            {
                if (double.IsNaN(_rotateTo[n])) _rotateTo[n] = Facing + first * ToRadians;
                By(_rotateTo[n] - Facing, Math.Abs(first) / (end - begin), step);     // (over the event, so by the clip)
                continue;
            }
            double dx = target.X - cell.X, dy = target.Y - cell.Y;
            bool given = Steered && turn.Kind == "update";
            if (given ? _wanted is null : dx == 0 && dy == 0 || !Follows(turn)) continue;
            if (!given && Passes && _went && dx * dx + dy * dy < Touch * Touch) continue;
            double rest = Math.IEEERemainder((given ? _wanted!.Value : Math.Atan2(dy, dx) + (turn.Kind == "update" && _time >= _awayFrom ? Math.PI : 0)) - Facing, 2 * Math.PI);
            if (turn.Kind == "face")
            {
                if (second > 0 && dx * dx + dy * dy > second * second) continue;
                double other = third == -1 ? first : third;
                By(rest, first == 0 && other == 0 ? null : rest < 0 ? first : other, step / Pace);
            }
            else if (Word(turn, 5) is var left && Word(turn, 6) is var right && (left > 0 || right > 0))
            {
                // A rate to each side, instead of the first one; to a side without one it goes the other way round (0x141c16c4d).
                if (rest > 0 && right == 0) rest -= 2 * Math.PI;
                else if (rest <= 0 && left == 0) rest += 2 * Math.PI;
                By(rest, rest > 0 ? right : left, step / Pace);
            }
            else By(rest, first == 0 && second == 0 ? null : first + second * (_time - begin) / (end - begin), step / Pace);
        }
    }

    private static double Word(Poe2AnimationClips.Turn turn, int n) => n < turn.Data.Length ? turn.Data[n] : 0;

    // Turns by the rest, at most the rate's part of it (degrees a second; null: at once).
    private void By(double rest, double? rate, double step)
    {
        double most = rate is { } r ? Math.Abs(r) * ToRadians * step : double.PositiveInfinity;
        Facing += Math.Clamp(rest, -most, most);
    }

    private void Move(double step, Free free)
    {
        if (_root.Length > 1)
        {
            MoveAlong(step, free);
            return;
        }
        // (Of two at one time the later: its start takes the mover over.)
        var move = _moves.LastOrDefault(m => _time >= m.At / 1000.0 && _time < m.End / 1000.0);
        bool starts = move != _current;
        _current = move;
        if (move is null) return;
        if (starts) (_rest, _through, _went, _anewAt, _pausedAt) = (0, false, false, 0, PausedAt(move));
        if (Passes && _time * 1000 >= _pausedAt) _through = true;
        if (_time < _anewAt - 1e-9) return;
        // (One to the target that does not steer keeps its first direction past a body that was in the way for a moment, wherever the object
        // has turned meanwhile: recorded, Morwyn's spear_attack_jump_move_01.)
        if (starts || _again || move.Steers && Math.Abs(Math.IEEERemainder(Facing - _wayFacing, 2 * Math.PI)) >= NewWayRadians)
            Plan(move, free, !starts && move.ToTarget && !move.Steers ? _wayFacing : Facing, starts || _again ? _time * 1000 : Kept(move));
        double ms = Math.Min((_time + step) * 1000, move.End);
        for (; _piece < _way.Count; _piece++)
        {
            var piece = _way[_piece];
            if (ms <= piece.At) return;
            double whole = Curve(move, piece.End) - Curve(move, piece.At);
            // (Never back within one, also where the curve of a move with a vector of its own goes back a little before it goes on.)
            _gone = ms >= piece.End - 1e-6 ? 1
                : Math.Max(_gone, Math.Abs(whole) > 1e-6 ? (Curve(move, ms) - Curve(move, piece.At)) / whole : (ms - piece.At) / (piece.End - piece.At));
            int dx = piece.To.X - piece.From.X, dy = piece.To.Y - piece.From.Y, cells = Math.Max(Math.Abs(dx), Math.Abs(dy));
            if (cells == 0 && _way.Count > 1 && Passes) _through = true;
            double part = cells == 0 ? 0 : Math.Floor(_gone * cells + 1e-6) / cells;
            if (!WalkTo((piece.From.X + (int)Math.Round(dx * part), piece.From.Y + (int)Math.Round(dy * part)), move.Stops, free))
            {
                // (Kept by a body to a part's end, a next part shorter than a cell is one that comes to no cell. Inferred from Jamanra's dash, 0.98
                // cells back between its two runs; Geonor's combo_01, 1.7 cells back there, stays stopped.)
                if (Passes && _again && ms >= piece.End - 1e-6 && Cell == piece.From && _piece + 1 < _way.Count && _way[_piece + 1] is var next
                    && Math.Abs(Curve(move, next.End) - Curve(move, next.At)) * MonsterWalk.UnitsToCells * scale < 1) _through = true;
                return;
            }
            if (ms < piece.End - 1e-6) return;
            _gone = 0;
        }
    }

    // Cell by cell; false when something is in the way. At a wall it stands until its way leads elsewhere, as the client's way is cut at the
    // last cell before one that is closed to its size (0x142336950) and timed for the whole all the same; for a body it asks anew.
    private bool WalkTo((int X, int Y) goal, string stops, Free free)
    {
        while (Cell != goal)
        {
            (int X, int Y) there = (Cell.X + Math.Sign(goal.X - Cell.X), Cell.Y + Math.Sign(goal.Y - Cell.Y));
            if (stops is "Everything" or "Terrain" && !free(Cell, there, "Terrain")) return false;
            if (stops is "Everything" or "ObjectsOnly" && !free(Cell, there, "ObjectsOnly"))
            {
                if (!_through)
                {
                    (_again, _rest) = (true, 0);
                    return false;
                }
                _went = true;
            }
            (_x, _y) = there;
            if (_went)
            {
                (_again, _rest, _anewAt) = (true, 0, _time + Frame + AnewSeconds);
                return false;
            }
        }
        return true;
    }

    // The client lays a move's way out again when its object has turned this far since (0x142332cc0: Positioned +0x454 against the last
    // one's, 0x143bd56d8); one that a turn does not steer keeps its own.
    private const double NewWayRadians = 0.05;

    // A piece of a move's way: the clip's ms, the cells.
    private readonly record struct Piece(double At, double End, (int X, int Y) From, (int X, int Y) To);

    private readonly List<Piece> _way = [];
    private int _piece;
    private double _wayFacing, _gone, _rest;    // the facing it was laid out at, the part of the piece gone, and what whole cells left over
    private bool _again;                        // nothing could be gone: it is laid out anew at the next step

    // The moment (ms) a way laid out anew goes on from. With pieces still to come the part of a cell gone since the last whole one is lost: the
    // client's row of pieces clears its mover's progress (0x1420fc3d0: +0x298, +0x2a0). A curve with one piece left goes by the plain mover instead
    // (the same place, "cmp rbp, 1"), and keeps it: inferred from the records (Morwyn's spear_cyclone_start_01 and Micata's double_slam_01 lose
    // nothing while they turn, Connal's frontal_slam_01 and Torvian's rock_toss_01 all of it). A move with a vector of its own loses it too (recorded).
    private double Kept(Poe2AnimationClips.BodyMove move)
    {
        double now = _time * 1000;
        if (move.Path is null || _way.Count != 1 || now <= _way[0].At) return now;
        var piece = _way[0];
        int cells = Math.Max(Math.Abs(piece.To.X - piece.From.X), Math.Abs(piece.To.Y - piece.From.Y));
        double whole = Curve(move, piece.End) - Curve(move, piece.At);
        if (cells == 0) return piece.At;
        if (Math.Abs(whole) < 1e-6) return now;
        double share = Math.Floor(_gone * cells + 1e-6) / cells, low = piece.At, high = Math.Min(now, piece.End);
        for (int n = 0; n < 30; n++)
        {
            double middle = (low + high) / 2;
            if ((Curve(move, middle) - Curve(move, piece.At)) / whole >= share) high = middle;
            else low = middle;
        }
        return high;
    }

    // A move's way as the client lays it out (0x142333080): from the cell the object is on (two integers, +0x44c, not the part of a cell it
    // has come to: on a wall's corner that decides whether the first step is into the wall) to the cell the rest of the move leads to in the
    // facing it has now, 0x1420fe630. What the whole cells leave over goes on to the next way of the same move. A move without a vector of
    // its own is a row of pieces (0x142335780), each to the cell the curve comes to from that first cell; that they end where the curve
    // turns is inferred, as for a root motion (see Stretches).
    private void Plan(Poe2AnimationClips.BodyMove move, Free free, double facing, double since)
    {
        double now = Math.Max(since, move.At), scaled = MonsterWalk.UnitsToCells * scale, cos = Math.Cos(facing), sin = Math.Sin(facing), rest = _rest;
        var here = Cell;
        double left = (move.End - now) / (move.End - move.At);
        double ahead = Carry((move.Path is null ? -move.Y * left : move.Ahead(move.End) - move.Ahead(now)) * scaled), side = move.X * left * scaled;
        var last = To(ahead, side);
        _rest = Math.Sqrt(ahead * ahead + side * side) - Math.Sqrt(Math.Pow(last.X - here.X, 2) + Math.Pow(last.Y - here.Y, 2));
        (_wayFacing, _gone, _piece) = (facing, 0, 0);
        _way.Clear();
        double at = now;
        var from = here;
        if (move.Path is { } path)
        {
            double begun = move.Ahead(now), turned = begun, before = begun, time = now;
            foreach (var point in path.Where(p => p[0] > now && p[0] < move.End).Append([move.End, move.Ahead(move.End)]))
            {
                if ((point[1] - before) * (before - turned) < 0)
                {
                    var there = To(Carry((before - begun) * scaled), move.X * (time - now) / (move.End - move.At) * scaled);
                    _way.Add(new(at, time, from, there));
                    (at, from, turned) = (time, there, before);
                }
                (before, time) = (point[1], point[0]);
            }
        }
        _way.Add(new(at, move.End, from, last));
        int cells = Math.Max(Math.Abs(last.X - here.X), Math.Abs(last.Y - here.Y));
        _again = cells > 0 && move.Stops is "Everything" or "Terrain"
            && !free(here, (here.X + (int)Math.Round((double)(last.X - here.X) / cells), here.Y + (int)Math.Round((double)(last.Y - here.Y) / cells)), "Terrain");
        if (_again) _rest = 0;

        double Carry(double way) => way < 0 ? way - rest : way + rest;
        (int X, int Y) To(double way, double off) => ((int)Math.Floor(here.X + 0.5 + cos * way - sin * off), (int)Math.Floor(here.Y + 0.5 + sin * way + cos * off));
    }

    // The curve a move is timed by, at a time of the clip (ms): the clip's root motion, also for one that has a vector of its own (the
    // client's timer is +0x2b0, set from the clip for either, 0x1420f5ac0); 0 throughout, so evenly, where the clip has none.
    private double Curve(Poe2AnimationClips.BodyMove move, double ms)
    {
        if (move.Path is not null) return move.Ahead(ms);
        if (clip.Root is not { Length: > 1 } root) return 0;
        double at = Math.Clamp(ms / clip.Length, 0, 1) * (root.Length - 1);
        int n = Math.Min((int)at, root.Length - 2);
        return root[n] + ((double)root[n + 1] - root[n]) * (at - n);
    }
}
