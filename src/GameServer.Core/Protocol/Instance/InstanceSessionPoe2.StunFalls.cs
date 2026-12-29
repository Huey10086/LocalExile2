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
    // The way of the fall that runs or ran in this stun: from a cell along Unit, Gone cells by a time, Lead more when she walked into it.
    private sealed record StunFall((int X, int Y) From, (double X, double Y) Unit, Func<double, double> Gone, double Lead, double Start, double End);
    private StunFall? _fall;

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

    // The way she walks, while nothing else moves or holds her; null when she stands.
    private (double X, double Y)? WalkOf(double now)
    {
        if (!ClipMoves || !Walk.Walking || now < Walk.PausedUntil || _roll is not null || _slamTravel is not null || _backflip is not null) return null;
        var (x, y) = Walk.Direction;
        double length = Math.Sqrt(x * x + y * y);
        return length == 0 ? null : (x / length, y / length);
    }

    // A light stun has no way of its own, but her client walks on until the hit reaches it: recorded 4 and 5 cells beyond the server's, 7 with the
    // cell before it. Its records from that short stretch are taken, the ones beyond are not.
    private void FollowIntoStun((double X, double Y) unit, double now) =>
        _fall = new(Walk.Cell(now), unit, _ => 0, Walk.Speed * ClientTrailSeconds, now, _playerPoise.StunnedUntil);

    private void BeginFall((double X, double Y) facing, bool forward, double now)
    {
        _fall = null;
        double end = _playerPoise.StunnedUntil, lasts = end - now;
        if (PlayerClips.StunWay(ClassRow.ObjectType, forward, MainHand?.Stance, OffHand?.Stance, lasts) is not { } way) return;
        double whole = way(lasts) / UnitsPerCell;
        if (whole < 0) facing = (-facing.X, -facing.Y);
        double Gone(double t) => Math.Abs(way(t)) / UnitsPerCell;
        var from = Walk.Cell(now);
        _fall = new(from, facing, Gone, Walk.Walking ? Walk.Speed * ClientTrailSeconds : 0, now, end);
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

    // A record in the stun: her client's cell on the way of the fall says where it has her. It is behind the server's course by the
    // message's time, ahead of it when she walked into the stun, and in both staggers recorded it lay still 2 to 3 cells short of the clip's end
    // (why is not known). A cell beside the way, or further on than the clip has come, is not taken.
    private bool TakeFallRecord((int X, int Y) cell, double now)
    {
        if (_fall is not { } fall || now >= fall.End) return false;
        double dx = cell.X - fall.From.X, dy = cell.Y - fall.From.Y;
        double along = dx * fall.Unit.X + dy * fall.Unit.Y, side = Math.Abs(dx * fall.Unit.Y - dy * fall.Unit.X);
        double most = fall.Gone(now - fall.Start) + fall.Lead + RecordRounding;
        if (side > 2 * RecordRounding || along < -RecordRounding || along > most || _playerWalkable?.Invoke(cell.X, cell.Y) == false) return false;
        var before = Walk.Cell(now);
        Walk.SetCell(cell.X, cell.Y, now);
        (_recordAt, _recordSpeed, _recordSpare, _refusedSince) = (now, Walk.Speed, 0, null);
        if (_backflip is { OfClip: true, Followed: false } flip) _backflip = flip with { Followed = true };
        WalkRecordsTaken++;
        WalkRecordSeen?.Invoke(new(cell, before, Distance(before, cell), most, WalkRecordResult.Taken, System.Diagnostics.Stopwatch.GetTimestamp()));
        return true;
    }
}
