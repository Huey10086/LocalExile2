using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Monsters whose action's clip moves them (InstanceSessionPoe2.ClipMoves.cs): the Mutewind's leap, a Prowler's lunge, a roll. The client moves
/// the monster itself, without a walk message, and so does the estimate; a hit is judged from where the monster is then. A damage pattern's
/// sweep goes with it, but for the few that stay (<see cref="Poe2AnimationClips.Pattern.Stays"/>).
/// <para>Not here: the bosses (their fights are scripted), the modes Nothing and LeapOver. A clip that turns on the way, goes up to its target or
/// has a root motion and no move of its own is followed by the bosses' rule (<see cref="NeedsTheWholeRule"/>).</para>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether ordinary monsters go their clips' way (env <c>Game_POE2_MONSTER_CLIP_MOVES=0</c> leaves them standing).</summary>
    public bool MonsterClipMovesOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_CLIP_MOVES") != "0";

    /// <summary>Whether ordinary monsters go by the bosses' rule where the straight moves here do not do (env
    /// <c>Game_POE2_MONSTER_CLIP_RULE=0</c>: not). The client has one rule for all: recorded for bosses, <em>inferred</em> for the others.</summary>
    public bool MonsterClipRule { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_CLIP_RULE") != "0";

    // A clip the straight moves here would miss: no move of its own but a root motion, a turn, or a move up to the target. (Not a step
    // aside alone: the films' dodges mostly stood, which is not understood.)
    private static bool NeedsTheWholeRule(Poe2AnimationClips.Clip clip)
    {
        var moves = clip.BodyMoves ?? [];
        return moves.Length == 0 || moves.Any(m => m.Y != 0) && (clip.Turns is { Length: > 0 } || moves.Any(m => m.ToTarget));
    }

    // Starts the moves of the clip its action plays; whether there are any. `speed`: the action's speed at a time (0 while it stands still).
    private bool MonsterClipMoves(int i, string? key, double attackSeconds, (int X, int Y) at, (int X, int Y) aim, ushort sequence, Func<double, double> speed, double now,
        (double Leave, double Land)? air = null)
    {
        var s = _monsterStates[i];
        s.MovesIn = null;
        if (s.ClipMove is { Settles: false } whole && whole.Sequence == sequence && !_bosses.ContainsKey(i))
        {
            s.MovesIn = sequence;
            return true;
        }
        double dx = aim.X - at.X, dy = aim.Y - at.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (!MonsterClipMovesOn || !Poe2AnimationClips.Enabled || key is null || length == 0 || _bosses.ContainsKey(i) || s.ClipMove?.Sequence == sequence || _monsters[i].Variety is not { } v
            || AnimationClips.PlayedClip(Stanced(i, key), key, sequence, _monsters[i].Object.Model, attackSeconds) is not { Seconds: > 0 } played
            || FollowedMoves(played.Clip) is not { Count: > 0 } moves) return false;
        double rate = played.Clip.Length / played.Seconds;
        // Not while a leap has it in the air.
        if (air is { } up)
            moves = [.. moves.Where(m => m.To <= up.Leave * rate * speed(now) + 1 || m.From >= up.Land * rate * speed(now) - 1)];
        if (moves.Count == 0) return false;
        s.MovesIn = sequence;
        StartClipMoves(new(s.Walk, v, (dx / length, dy / length), moves)
        {
            Rate = t => IsMonsterFrozen(i, t) ? 0 : rate * speed(t),
            Going = t => s.MovesIn == sequence && MonsterAlive(i) && !MonsterStunned(i, t),
            Bodies = (_, t) => BodiesRound(i, t), Lands = MonsterLands(i), Aim = aim,
            Shoves = (from, to, t) => ShovesTo(i, from, to, t),
        }, now);
        return true;
    }

    // Where the i-th monster is at a time close by while its clip moves it, else where its action began.
    private (int X, int Y) ActionCell(int i, (int X, int Y) began, ushort sequence, double then) =>
        _monsterStates[i].MovesIn == sequence ? _monsterStates[i].Walk.Cell(then) : began;

    // Where a melee hit is measured from: a swing's sweep from the cell it began on, or with a pattern that goes with the monster from the
    // nearer of that and its present one; a contact from where it is then.
    private (int X, int Y) StrikesFrom(int i, (int X, int Y) struck, double then)
    {
        var s = _monsterStates[i];
        var present = ActionCell(i, s.SwingFrom, s.SwingSequence, then);
        if (s.Sweep is not { } sweep) return present;
        return sweep.Follows.Contains(true) && (!sweep.Follows.Contains(false) || Distance(present, struck) < Distance(s.SwingFrom, struck)) ? present : s.SwingFrom;
    }

    // When a dash's clip takes it off the ground and puts it down again (seconds from its start), if it does.
    private (double Leave, double Land)? AirOf(int i, MonsterMove move, double slow, ushort sequence)
    {
        if (!MonsterClipMovesOn || !Poe2AnimationClips.Enabled || move.Animation is not { } key || _monsters[i].Variety is not { } v
            || AnimationClips.PlayedClip(Stanced(i, key), key, sequence, _monsters[i].Object.Model, move.ActionSeconds) is not { Clip: { Events: { } events, Length: > 0 } clip } played
            || events.GetValueOrDefault(BossBodyMovesPoe2.LeaveGround) is not [var up, ..]
            || events.GetValueOrDefault(BossBodyMovesPoe2.HitGround)?.FirstOrDefault(e => e >= up) is not (> 0 and var down)) return null;
        double each = played.Seconds / clip.Length / slow;
        return (up * each, down * each);
    }

    // Where an action aims from the cell it has come to: its target's cell, or, once that is behind it, straight on (ours).
    private static (int X, int Y) StillAhead((int X, int Y) began, (int X, int Y) aim, (int X, int Y) at) =>
        at == began || (aim.X - at.X) * (aim.X - began.X) + (aim.Y - at.Y) * (aim.Y - began.Y) > 0 ? aim : Facing(began, aim, at);

    // The same facing from another cell.
    private static (int X, int Y) Facing((int X, int Y) began, (int X, int Y) aim, (int X, int Y) at) => (aim.X + at.X - began.X, aim.Y + at.Y - began.Y);
}
