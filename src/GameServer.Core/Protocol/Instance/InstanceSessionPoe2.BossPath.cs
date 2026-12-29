using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// A boss that goes round his arena on its path (Poe2BossPath): the Vermin Lord in his square tunnel. His .ot has basic_action = "FollowPath" and
// lock_orientation_to_path; the checks of its section "Skill AI Checks" are the official server's own and not in the client. That a move needs its
// whole way on open ground is therefore ours.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The way round the arena that the level's markers show.</summary>
    public Poe2BossPath? BossPath { get; init; }

    private Poe2BossPath? PathOf(BossState b) => Poe2BossPath.Enabled && b.Script.KeepsHeading ? BossPath : null;

    // How far off the path's direction he may face and still begin a move (ours: a walk's whole cells are up to 7 degrees off).
    private static readonly double AlongPath = Math.Cos(12 * Math.PI / 180);

    // How many of the path's cells one walk of his covers at most (ours).
    private const int PathLeg = 4;

    // Where his entrance leaves him, with nothing in its way: the emerge clip takes him 55.2 cells ahead, 86 at his 156 % size, and his spot lies 86 (G5_3_1)
    // and 84 (MapSeptic) before the path.
    private (int X, int Y) EntranceEnd(int i, BossState b)
    {
        if (b.EntersAt is { } known) return known;
        double facing = _monsters[i].Object.Rotation - Math.PI / 2;
        (int X, int Y) aim = (b.Spawn.X + (int)Math.Round(Math.Cos(facing) * TurnCells), b.Spawn.Y + (int)Math.Round(Math.Sin(facing) * TurnCells));
        int ms = AnimationClips.KeyLengthMs(_monsters[i].VarietyId, "ChangeToStance1") is { } length ? (int)length : 0;
        var end = b.Spawn;
        if (IntroClipMoves && ms > 0 && ClipMoveFor(i, "ChangeToStance1", b.Spawn, aim, ms, NoActionSequence, steer: false) is { } made)
        {
            made.Move.Step(ms / 1000.0 + 1, aim, (_, _, _) => true);
            end = made.Move.Cell;
        }
        b.EntersAt = end;
        return end;
    }

    // From where the two sides of his arena's field are taken: where his entrance leaves him, not where he waits.
    private (int X, int Y) StandsForField(int i, BossState b) => PathOf(b) is null ? b.Spawn : EntranceEnd(i, b);

    // Whether he is still on his way in through his own field, which therefore stays down.
    private bool StillEnters(int i, bool[] inside, double now) =>
        _bosses.TryGetValue(i, out var b) && PathOf(b) is not null && !On(inside, MonsterCell(i, now));

    // His entrance ends with a quarter turn to the left (turn_left_90_01_emerge): along the path.
    private void EntersOntoPath(int i, BossState b)
    {
        if (PathOf(b) is null || _monsterStates[i].ClipMove is null) return;
        double facing = _monsters[i].Object.Rotation - Math.PI / 2;
        b.Heading = (Math.Cos(facing), Math.Sin(facing));
        b.Turned = (-b.Heading.Value.Y, b.Heading.Value.X);
    }

    // The direction along the path he has to take before a move, or null when he faces along it.
    private (double X, double Y)? OffPath(BossState b, Poe2BossPath path, (int X, int Y) at)
    {
        if (b.Heading is not { } way) return null;
        var along = path.Along(at, way);
        return along.X * way.X + along.Y * way.Y >= AlongPath ? null : along;
    }

    // Whether the clip of a move, begun here, keeps him on open ground all its way; a turn also has to leave him facing along the path.
    private bool HasRoom(int i, BossState b, Poe2BossPath path, BossMovePoe2 move, (int X, int Y) at)
    {
        if (b.Heading is not { } way || SkillOf(b, move) is not { } skill || (KeyOfSkill(i, skill, false) ?? DefaultMeleeKey) is not { } key) return true;
        way = path.Along(at, way);
        double seconds = move.ActionSeconds ?? skill.CastMs / 1000.0;
        var end = at;
        if (ClipMoveFor(i, key, at, Along(at, way, 50), (int)Math.Round(seconds * 1000), UpcomingSequence(MonsterId(i)), steer: false) is { } made)
        {
            var lands = MonsterLands(i);
            for (double t = 0; t < 10 && !made.Move.Over; t += 0.05)
            {
                made.Move.Step(0.05, Along(at, way, 50), (_, _, _) => true);
                end = made.Move.Cell;
                if (lands is not null && !lands(end.X, end.Y)) return false;
            }
        }
        if (move.TurnsDegrees == 0) return true;
        var (sin, cos) = Math.SinCos(move.TurnsDegrees * Math.PI / 180);
        (double X, double Y) turned = (way.X * cos - way.Y * sin, way.X * sin + way.Y * cos);
        var along = path.Along(end, turned);
        return along.X * turned.X + along.Y * turned.Y >= AlongPath;
    }

    // On along the path: the shorter way round to her, and past her when she stands beside him; to the end of the straight at most.
    private byte[]? WalkPath(int i, BossState b, Poe2BossPath path, (int X, int Y) at, (int X, int Y) player, double speed, double now)
    {
        var s = _monsterStates[i];
        int k = path.Nearest(at), side = path.Side(at, player), most = PathLeg;
        if (side != 0) most = Math.Clamp(path.Steps(at, player), 1, PathLeg);
        else side = b.Heading is { } way && path.Towards(k, 1) is var on && on.X * way.X + on.Y * way.Y < 0 ? -1 : 1;
        var straight = path.Towards(k, side);
        int legs = 1;
        while (legs < most && path.Towards(k + side * legs, side) is var next && next.X * straight.X + next.Y * straight.Y > 0.99) legs++;
        s.Walk.Speed = speed;
        if (s.Walk.Go(path[k + side * legs], now, MonsterCorrectionSeconds, onlyWithAWay: true) is not { } order) return null;
        b.MayDiffer = true;
        return SendWalk(MonsterId(i), s.Walk, order, now);
    }
}
