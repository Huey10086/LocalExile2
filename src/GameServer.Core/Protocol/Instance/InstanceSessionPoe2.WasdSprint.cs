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
    public const double SprintCoastSeconds = 1.1, SprintCoastCells = 23;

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
        if (RealSprint) _sprintStunFrom = Math.Max(_sprintStunFrom, rolledAt + rollSeconds + WasdSprintLeastAfterRoll);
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
            (_sprintTurns, _sprintFast) = (turns, fast);
            sent = [.. SheetUpdate(SprintStats(true))];
        }
        if (_sprintHeldOn && now >= ends + WasdSprintLeastAfterRoll)
        {
            _sprintHeldOn = false;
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
        // The client's own cell corrects the estimate.
        if (move.X != 0 || move.Y != 0)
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
        _coastMove = move.IsStop ? null : move;
        return move.IsStop ? [InstanceMovementPoe2.DirectionMoveEcho(PlayerId, 0, 0, at.X, at.Y, move.Flag != 0)] : [];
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
