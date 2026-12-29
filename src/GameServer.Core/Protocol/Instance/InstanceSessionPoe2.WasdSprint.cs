using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A sprint with WASD or a gamepad. The client turns its roll into a real sprint, which faces the way it runs, only while the server has
/// told it that the key is held (S→C 0x2e7) and with is_sprinting there at the roll's sprint_start; without them the stats
/// alone gave a faster walk that still strafed. When the sprint ends the client plays SprintEnd: it runs out along its last
/// way for about a second and starts no walk meanwhile. An S→C 0x64 with a direction puts it on the message's cell, which
/// cuts that short, so a direction pressed then is answered when it is over; a stop never moves it and is answered at once.
/// Measured on the 1.0.1 client and on recordings of the real game (2026-12-25); the run-out's rules also in the WaystoneWorks
/// 0.5.5h notes (docs/protocol/movement.md, "Coasting after a sprint"). Measured with WASD; that a gamepad is the same is
/// taken from the client's code, which asks for no device there. Nor does it for click-to-move, where the client itself makes the way:
/// each frame it has is_sprinting and the key is held, it goes from the player to the cursor and sends that as a direction, 0x63
/// (27643583: 0x1401d9ab0; seen live 2026-12-28).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>S→C 0x2e7 (1.0.1 wire 0x308): whether the sprint key is held, the answer to a 0x2e6 (object header, u8).</summary>
    public const ushort SprintStateId = 0x2e7;

    public static byte[] SprintState(uint objectId, bool held) =>
        new LoginWriter().U16(SprintStateId).U32(objectId).U32(0).U8(0).U16(0).U8(held ? (byte)1 : (byte)0).ToArray();

    /// <summary>
    /// The sprint's stats go out in steps round the roll it comes from. Measured with rolls of 0.75 s (their sprint_start at 0.375
    /// s, seen 0.39 to 0.42 s after the action): is_sprinting this long before the sprint_start, or the client ends the sprint
    /// there; the turn limit, which turns a backward roll round, for the frame before it; the speed when the roll is over; and
    /// the sprint lasts at least until so long after the roll. That the same leads fit this server's longer rolls is ours.
    /// </summary>
    public const double WasdSprintLead = 0.075, WasdSprintTurnLead = 0.012, WasdSprintLeastAfterRoll = 0.125;

    /// <summary>The turn rate the client is sent with WASD: twice <see cref="SprintTurnRate"/>. Sent 150, it turned at some 75 degrees
    /// a second, where the real game's turns at 150 (the ground's movement on a recording of each, 2026-12-28). Why it halves the rate
    /// was not found; sent 300, it turns as the real game does by eye.</summary>
    public const int WasdSprintTurnRateSent = 2 * SprintTurnRate;

    /// <summary>How long the run-out lasts and how far it goes, from the walking speed to a stop: 1.1 s and 23 to 25 cells on two
    /// recordings of the real 1.0.1 game (2026-12-25).</summary>
    public static double SprintCoastSeconds => RunoutAsRecorded ? 31 * FrameMs / 1000.0 : 1.1;
    public static double SprintCoastCells => RunoutAsRecorded ? 20 : 23;

    /// <summary>The run-out as recorded (env <c>Game_POE2_RUNOUT_AS_RECORDED</c>; on unless "0"): 1.02 s and 20 cells, and a direction pressed in it is
    /// echoed at once with the cell she is on (38 run-outs on the official server, 28 Dec, 1.0.1; the client's own in the lab, 32, are the same at
    /// another walking speed). Before: the numbers above, and the echo only at its end.</summary>
    public static bool RunoutAsRecorded { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RUNOUT_AS_RECORDED") != "0";

    /// <summary>
    /// The sprint told as the official server tells it (env <c>Game_POE2_SPRINT_TOLD_WHOLE</c>; on unless "0"). Recorded on the official
    /// server, 28 Dec, 1.0.1, 64 sprints: with is_sprinting, in one frame, the buffs minimum_sprint_period, post_dodge_roll_sprint and
    /// sprint_heavy_stunnable and the stats of <see cref="SprintFlags"/>, must_sprint and all_hits_stun_you among them; as the roll ends the
    /// speed, and the first two buffs again, the least time now with 0.1 s to run; and <see cref="SprintLeastAfterRollTold"/> after the roll
    /// must_sprint goes off. Before, must_sprint was never told and all_hits_stun_you came alone in the middle of the sprint.
    /// </summary>
    public static bool SprintToldWhole { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SPRINT_TOLD_WHOLE") != "0";

    /// <summary>How long after the roll's end must_sprint goes off: 5 frames (0.658 s after the sprint's start, which is 0.493 s before the
    /// roll's end; medians of 69 and 66, recorded on the official server, 28 Dec, 1.0.1).</summary>
    public const double SprintLeastAfterRollTold = 5 * FrameMs / 1000.0;

    /// <summary>What <c>minimum_sprint_period</c> has to run when it is told again at the roll's end: Character.ot
    /// dodge_roll_sprint_minimum_time_ms, and the recorded message's number.</summary>
    private const double LeastSprintBuffSeconds = 0.1;

    private const string LeastSprintBuff = "minimum_sprint_period", SprintBuff = "post_dodge_roll_sprint", SprintFallBuff = "sprint_heavy_stunnable";

    /// <summary>Told as 1 from the sprint's start to its end beside is_sprinting and the turn limit: sprint_blend_time_override_ms,
    /// virtual_skill_ignore_namelocking_dynamically, have_sprinted_recently, get_sprinting_benefits.</summary>
    public static readonly uint[] SprintFlags = [0x563du, 0x5dabu, 0x6a1bu, 0x6ed5u];

    /// <summary>virtual_effective_sprint_movement_speed_+%: told with the speed.</summary>
    public static uint EffectiveSprintSpeedStat => 0x6ed7u;

    private bool TellsSprintWhole => SprintToldWhole && RealSprint;
    private bool _sprintToldWhole, _mustSprint;      // how the sprint under way was told, and whether the client has must_sprint
    private double SprintLeastAfterRoll => _sprintToldWhole ? SprintLeastAfterRollTold : WasdSprintLeastAfterRoll;

    // Recorded without a source, and in its place when it is there already.
    private IEnumerable<byte[]> TellBuff(string buff, double now, double seconds = double.PositiveInfinity) =>
        ApplyBuff(PlayerId, buff, seconds, now, inPlace: true, sourceless: true);

    // The buffs of the sprint's start; the stats go with them.
    private IEnumerable<byte[]> TellSprintBuffs(double now)
    {
        _sprintToldWhole = _mustSprint = TellsSprintWhole;
        if (!_sprintToldWhole) return [];
        _allHitsStunShown = SprintCanFell(now);
        return [.. TellBuff(LeastSprintBuff, now), .. TellBuff(SprintBuff, now),
            .. _allHitsStunShown ? TellBuff(SprintFallBuff, now) : []];
    }

    // At the roll's end: the same two buffs again, in their places. The least time ends with must_sprint, not at its own 0.1 s.
    private IEnumerable<byte[]> TellSprintBuffsAgain(double now, double leastEnds)
    {
        if (!_sprintToldWhole) return [];
        List<byte[]> sent = [.. TellBuff(SprintBuff, now)];
        if (!_mustSprint) return sent;
        sent.AddRange(TellBuff(LeastSprintBuff, now, LeastSprintBuffSeconds));
        if (Buffs.Find(LeastSprintBuff) is { } def && _buffs.TryGetValue((PlayerId, def.Row), out var state)) state.Ends = leastEnds + 1;
        return sent;
    }

    private IEnumerable<byte[]> EndMustSprint(double now)
    {
        if (!_mustSprint) return [];
        _mustSprint = false;
        return [.. HideBuff(PlayerId, LeastSprintBuff, now), .. InstanceCombatPoe2.PlayerStatsUpdate(PlayerId, [(StunPoe2.MustSprintKey, 0)])];
    }

    // Whether the client is told of the key and makes the sprint itself. A client that has named no input mode gets the stats alone.
    private bool RealSprint => MovesByDirection || ClicksToMove;

    private bool _sprintKeyShown;            // the key as the client was last told it

    // The roll the sprint came from, which of the sprint's stats the client has, whether the sprint is in its least time, and
    // whether its key went up during that.
    private double _sprintRollBegan, _sprintRollSeconds;
    private bool _sprintTurns = true, _sprintFast = true, _sprintHeldOn, _sprintLetGo;

    // When a release that waits is told, and when the last one was.
    private double? _sprintKeyUpAt;
    private double _sprintKeyToldUp = double.NegativeInfinity;

    // The key let go. The client turns a roll into a sprint at its sprint_start only while the key is held and was so from the roll's start
    // on (Actor +0x2b2 bit 5 and +0x935 on 27643583: 0x141eef3f5; the roll's start sets the second, 0x14222a1a0, and a release told clears it
    // for the rest of the roll, 0x14223d07c). So a release in a roll is told just before that, and one taken back by then is not told at all.
    private IEnumerable<byte[]> SprintKeyUp(double now)
    {
        if (!_sprinting && _sprintKeyShown && RollsOn(now) && SprintStartOf(_roll!) - WasdSprintLead is var due && now < due)
        {
            _sprintKeyUpAt = due;
            return [];
        }
        _sprintKeyToldUp = now;
        return ShowSprintKey(false);
    }

    private IEnumerable<byte[]> SprintKeyTick(double now)
    {
        if (_sprintKeyUpAt is not double due || now < due && RollsOn(now)) return [];
        _sprintKeyToldUp = now;
        return ShowSprintKey(false);
    }

    private IEnumerable<byte[]> ShowSprintKey(bool held)
    {
        _sprintKeyUpAt = null;
        if (_sprintKeyShown == held) return [];
        _sprintKeyShown = held;
        return [SprintState(PlayerId, held)];
    }

    private void BeginWasdSprint(double rolledAt, double rollSeconds)
    {
        (_sprintRollBegan, _sprintRollSeconds) = (rolledAt, rollSeconds);
        (_sprintTurns, _sprintFast, _sprintHeldOn, _sprintLetGo) = (!RealSprint, !RealSprint, RealSprint, false);
        // A hit fells him once the least time is over.
        if (RealSprint) _sprintStunFrom = Math.Max(_sprintStunFrom, rolledAt + rollSeconds + SprintLeastAfterRoll);
    }

    // The next step of the sprint's stats, and the end of its least time.
    private IEnumerable<byte[]> WasdSprintStep(double now)
    {
        if (!_sprinting) return [];
        double starts = _sprintRollBegan + _sprintRollSeconds * SprintStartDelay / DodgeRollSeconds, ends = _sprintRollBegan + _sprintRollSeconds;
        bool turns = _sprintTurns || now >= starts - WasdSprintTurnLead, fast = _sprintFast || now >= ends;
        IEnumerable<byte[]> sent = [];
        if ((turns, fast) != (_sprintTurns, _sprintFast))
        {
            bool faster = fast && !_sprintFast;
            (_sprintTurns, _sprintFast) = (turns, fast);
            sent = [.. SheetUpdate(SprintStats(true)), .. faster ? TellSprintBuffsAgain(now, ends + SprintLeastAfterRoll) : []];
        }
        if (_sprintHeldOn && now >= ends + SprintLeastAfterRoll)
        {
            _sprintHeldOn = false;
            sent = [.. sent, .. EndMustSprint(now)];
            if (_sprintLetGo) return [.. sent, .. ReleaseSprint(now)];
        }
        return sent;
    }

    // The key let go, or a stop: the sprint ends now, or once it has lasted its least time.
    private IEnumerable<byte[]> ReleaseSprint(double now)
    {
        if (_sprinting && _sprintHeldOn)
        {
            _sprintLetGo = true;
            return [];
        }
        bool sprinted = _sprinting;
        var way = Walk.Heading;
        List<byte[]> sent = [.. EndSprint(now)];
        if (sprinted) BeginCoast(way, now);
        return sent;
    }

    private sealed record SprintCoast((double X, double Y) From, (double X, double Y) Way, double Start);

    private SprintCoast? _coast;
    private ((int X, int Y) Cell, double At)? _coastSeen;             // the client's cell in its last message of the run-out
    private InstanceMovementPoe2.DirectionMove? _coastMove;           // the last direction pressed in it, still to be answered

    // The cells run out after a time: evenly slower.
    private static double CoastCells(double seconds)
    {
        double t = Math.Clamp(seconds / SprintCoastSeconds, 0, 1);
        return SprintCoastCells * (2 * t - t * t);
    }

    private void BeginCoast((double X, double Y) way, double now)
    {
        if (!RealSprint || way == (0, 0) || _playerLife <= 0 || RollKeepsMove(now) || PlayerStunBlocks(now)) return;     // a new roll goes its own way
        var at = Walk.Cell(now);
        _coast = new(at, way, now);
        (_coastMove, _coastSeen) = (null, null);
        Walk.PauseUntil(Math.Max(now + SprintCoastSeconds, WalkHeldUntil));
    }

    private (int X, int Y) CoastCell(SprintCoast c, double now)
    {
        double gone = CoastCells(now - c.Start);
        return TraceRoll(((int)Math.Round(c.From.X), (int)Math.Round(c.From.Y)),
            ((int)Math.Round(c.From.X + c.Way.X * gone), (int)Math.Round(c.From.Y + c.Way.Y * gone)), out _);
    }

    private void CoastTo((int X, int Y) at, double pausedUntil, double now)
    {
        Walk.SetCell(at.X, at.Y, now);
        Walk.PauseUntil(Math.Max(pausedUntil, WalkHeldUntil));
    }

    // A direction or a stop while the player runs out; null when he does not.
    private IReadOnlyList<byte[]>? MoveDuringCoast(InstanceMovementPoe2.DirectionMove move, double now)
    {
        if (_coast is not { } c || now >= c.Start + SprintCoastSeconds) return null;
        // As recorded both sides count the run-out from the key and the client's cell changes nothing: in the lab (29 Dec) it ran out in 6 of 6 tries
        // with another direction pressed at once, 0.96 s and 20 cells, while the guard below had the server turn off at once, up to 57 cells away.
        // Without the recorded run-out the client's own cell corrects the estimate.
        if (!RunoutAsRecorded && (move.X != 0 || move.Y != 0))
        {
            // Held back only when the client's cells show it running on since its last message: to wait without the run-out
            // locks the player in place (live 2026-12-25). That 0.4 of the way due is enough is ours.
            if (!move.IsStop && !(_coastSeen is { } seen && CoastCells(now - c.Start) - CoastCells(seen.At - c.Start) is > 0 and var due
                && Distance(seen.Cell, (move.X, move.Y)) >= due * 0.4))
            {
                (_coast, _coastMove) = (null, null);
                CoastTo((move.X, move.Y), now, now);
                return null;
            }
            _coastSeen = ((move.X, move.Y), now);
            double gone = CoastCells(now - c.Start);
            _coast = c = c with { From = (move.X - c.Way.X * gone, move.Y - c.Way.Y * gone) };
        }
        var at = CoastCell(c, now);
        CoastTo(at, c.Start + SprintCoastSeconds, now);
        Walk.Turn(move.Dx, move.Dy, now);
        _coastMove = move.IsStop || RunoutAsRecorded ? null : move;
        return RunoutAsRecorded ? [InstanceMovementPoe2.DirectionMoveEcho(PlayerId, move.Dx, move.Dy, at.X, at.Y, move.Flag != 0)]
            : move.IsStop ? [InstanceMovementPoe2.DirectionMoveEcho(PlayerId, 0, 0, at.X, at.Y, move.Flag != 0)] : [];
    }

    // The walk estimate along the run-out, first thing in each message and frame.
    private IReadOnlyList<byte[]> CoastTick(double now)
    {
        if (_coast is not { } c) return [];
        var at = CoastCell(c, now);
        // Put somewhere else meanwhile (a checkpoint, a teleport): nothing of it is left.
        if (Distance(Walk.Cell(now), at) > SprintCoastCells)
        {
            (_coast, _coastMove) = (null, null);
            Walk.PauseUntil(Math.Max(now, WalkHeldUntil));
            return [];
        }
        if (_playerLife <= 0 || PlayerStunBlocks(now) || now >= c.Start + SprintCoastSeconds) return EndCoast(now);
        CoastTo(at, c.Start + SprintCoastSeconds, now);
        return [];
    }

    // The run-out is over, or an action ends it: the direction still held is answered from there.
    private IReadOnlyList<byte[]> EndCoast(double now)
    {
        if (_coast is not { } c) return [];
        var (at, move) = (CoastCell(c, now), _coastMove);
        (_coast, _coastMove) = (null, null);
        CoastTo(at, now, now);
        return move is null || _playerLife <= 0 ? [] : [InstanceMovementPoe2.DirectionMoveEcho(PlayerId, move.Dx, move.Dy, at.X, at.Y, move.Flag != 0)];
    }
}
