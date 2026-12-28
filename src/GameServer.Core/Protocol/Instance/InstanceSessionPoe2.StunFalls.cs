using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A heavy stun moves the player (PORTING-POE2.md, "The heavy stun's own way"): the client plays the reaction clip by its root motion,
/// a stagger back from where she faces, or a fall ahead when she is struck from behind or sprints. It does so by itself, so
/// nothing is sent; the server had held her where the stun met her, 11 to 23 cells from the client's place.
/// Thrown off the Rhoa she stays on her cell: the client plays the fall ahead there too (row 252) and did not move at all, in both falls
/// recorded (with a bow). Why is inferred: the first step is refused by the Rhoa, which the end of the ride puts back among the bodies on her
/// own cell (0x142222037), and a refused step ends a root motion. That the stagger back and a spear do the same is inferred too.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // Which way she faces and falls (0x142223a90: ahead when the blow's direction lies within 90 degrees of the facing, or while she
    // sprints). An action turns her to its aim; else she faces the way she walks or last walked. Null when no facing is known.
    private ((double X, double Y) Facing, bool Forward)? FallOf(int monster, double now)
    {
        if (!ClipMoves || Shapeshifted || _roll is not null) return null;   // an animal's own reaction clips are not read
        (double X, double Y) facing = PlayerActionInProgress(now) ? _actionFacing : Walk.Walking ? Walk.Direction : _walkedSince ?? _actionFacing;
        double length = Math.Sqrt(facing.X * facing.X + facing.Y * facing.Y);
        if (length == 0) return null;
        var (at, by) = (Walk.Cell(now), monster >= 0 && monster < _monsters.Count ? MonsterCell(monster, now) : ((int X, int Y)?)null);
        bool behind = by is { } m && m != at && (at.X - m.X) * facing.X + (at.Y - m.Y) * facing.Y >= 0;
        return ((facing.X / length, facing.Y / length), _sprinting || behind);
    }

    private void BeginFall((double X, double Y) facing, bool forward, double now)
    {
        double end = _playerPoise.StunnedUntil, lasts = end - now;
        if (PlayerClips.StunWay(ClassRow.ObjectType, forward, MainHand?.Stance, OffHand?.Stance, lasts) is not { } way) return;
        double whole = way(lasts) / UnitsPerCell;
        if (whole < 0) facing = (-facing.X, -facing.Y);
        double Gone(double t) => Math.Abs(way(t)) / UnitsPerCell;
        var from = Walk.Cell(now);
        var to = ClipReach(from, facing, Math.Abs(whole), BodiesNear(from, now, pushed: true));   // the first refused step ends a root motion
        double far = Distance(from, to);
        if (far == 0) return;
        int all = Math.Max(1, (int)Math.Ceiling(lasts * RollFrames)), frames = all;
        while (frames > 1 && Gone(lasts * (frames - 1) / all) >= Math.Min(far, Math.Abs(whole))) frames--;   // she lies still for the rest
        double moves = lasts * frames / all;
        var (a, b) = (Centre(from), Centre(to));
        var track = Enumerable.Range(0, frames + 1).Select(i => Math.Min(1, Gone(moves * i / frames) / far))
            .Select(s => (a.X + (b.X - a.X) * s, a.Y + (b.Y - a.Y) * s)).ToArray();
        _backflip = new(from, to, now, now + moves, OfClip: true, Track: track);
    }
}
