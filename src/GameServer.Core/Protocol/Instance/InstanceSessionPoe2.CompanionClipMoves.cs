using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Actions by which the client moves a companion or a monster itself, without a walk message (PORTING-POE2.md, "A clip that moves its actor"):
/// the "move" events of an action's clip (the Azmerian Wolf's dash and lunge, the raven's everyday attack) and the leaps. The server's
/// estimate goes the same way. Ordinary monsters: InstanceSessionPoe2.MonsterClipMoves.cs; bosses and other minions stand.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    // How often a move looks again (the client: each frame), and how far ahead of it the estimate is taken: as far as a queued hit is sent.
    private const double ClipMoveStep = 1 / 30.0, ClipMoveAhead = QueuedHitLeadSeconds;

    /// <summary>Something that its action's clip moves: a companion or a monster. The way is straight on along the facing, which is the
    /// action's aim (a turn on the way is not followed), to the events' length times the model's scale.</summary>
    private sealed class ClipMover(MonsterWalk walk, Poe2Monsters.Variety? variety, (double X, double Y) way, IReadOnlyList<Poe2AnimationClips.Move> moves)
    {
        public readonly MonsterWalk Walk = walk;
        public readonly Poe2Monsters.Variety? Variety = variety;
        public readonly (double X, double Y) Way = way;
        public readonly IReadOnlyList<Poe2AnimationClips.Move> Moves = moves;
        /// <summary>Milliseconds of the clip that pass in a second now: 0 while it is frozen.</summary>
        public required Func<double, double> Rate { get; init; }
        /// <summary>Whether the action still runs.</summary>
        public required Func<double, bool> Going { get; init; }
        /// <summary>The other bodies round a cell.</summary>
        public required Func<(int X, int Y), double, List<Poe2Pathfinder.Body>> Bodies { get; init; }
        /// <summary>How far it gets from a cell to another with those it may shove put aside; null: it shoves nobody.</summary>
        public Func<(int X, int Y), (int X, int Y), double, (int X, int Y)>? Shoves { get; init; }
        public Func<int, int, bool>? Lands { get; init; }
        /// <summary>The cell the action aims at, where a move that goes to its target ends.</summary>
        public (int X, int Y) Aim { get; init; }

        private double Model => Variety is { ModelSizeMultiplier: > 0 } v ? v.ModelSizeMultiplier / 100.0 : 1;
        // How much of the clip has played, and up to when that is counted.
        public double Played, At, RateNow;
        // The move under way, where it began, how much of its way was over by then, and how far it can go.
        public Poe2AnimationClips.Move? Running;
        public (int X, int Y) From;
        public double Gone, Reach;
        // The cell it had come to when it was last asked whom it shoves.
        public (int X, int Y) Came;

        /// <summary>The cells a move has carried it by a time of the clip.</summary>
        public double Carried(Poe2AnimationClips.Move move, double ms)
        {
            var p = move.Path;
            double units = p[^1][1];
            for (int k = 0; k < p.Length; k++)
                if (ms <= p[k][0])
                {
                    units = k == 0 ? p[0][1] : p[k - 1][1] + (p[k][1] - p[k - 1][1]) * (ms - p[k - 1][0]) / (p[k][0] - p[k - 1][0]);
                    break;
                }
            return units * Model / UnitsPerCell;
        }
    }

    // The moves of a clip that are followed: the modes Nothing and LeapOver are not, nor those that go by the action's own step.
    private static IReadOnlyList<Poe2AnimationClips.Move> FollowedMoves(Poe2AnimationClips.Clip? clip) =>
        clip?.Moves is { Length: > 0 } moves ? [.. moves.Where(m => m.Path[^1][1] != 0 && !m.Dash && m.Mode is "Everything" or "Terrain")] : [];

    // Moves it as its clip's events do; whether there are any.
    private bool MinionClipMoves(Minion m, Poe2AnimationClips.SwingTiming swing, (int X, int Y) at, (int X, int Y) aim, double more, ushort sequence, double now)
    {
        m.MovesIn = sequence;
        double dx = aim.X - at.X, dy = aim.Y - at.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0 || FollowedMoves(AnimationClips.ClipOf(swing.Ao, swing.Clip)) is not { Count: > 0 } moves) return false;
        double rate = swing is { LengthMs: > 0, DurationSeconds: > 0 } ? swing.LengthMs / swing.DurationSeconds * more : 1000 * more;
        StartClipMoves(new(m.Walk, m.Monster.Variety, (dx / length, dy / length), moves)
        {
            Rate = _ => rate, Going = _ => m.MovesIn == sequence && m.Life > 0 && _minions.Contains(m),
            Bodies = (cell, t) => BodiesRound(m, cell, t), Lands = MinionLands(m), Aim = aim,
        }, now);
        return true;
    }

    private void StartClipMoves(ClipMover c, double now)
    {
        (c.At, c.RateNow) = (now, c.Rate(now));
        Schedule(now, t => ClipMoveOn(c, t));
    }

    // It looks again a frame later, or before that when a move begins or ends in between.
    private void NextClipMove(ClipMover c, double now)
    {
        double next = double.PositiveInfinity;
        foreach (var move in c.Moves)
            next = Math.Min(next, c.Played < move.From - 1e-6 ? move.From - c.Played : c.Played < move.To - 1e-6 ? move.To - c.Played : double.PositiveInfinity);
        if (double.IsPositiveInfinity(next)) return;
        double wait = c.RateNow > 0 ? Math.Min(ClipMoveStep, next / c.RateNow) : ClipMoveStep;
        Schedule(now + wait, t => ClipMoveOn(c, t));
    }

    private List<byte[]> ClipMoveOn(ClipMover c, double now)
    {
        if (!c.Going(now)) return [];
        c.Played += (now - c.At) * c.RateNow;
        (c.At, c.RateNow) = (now, c.Rate(now));
        foreach (var move in c.Moves)
        {
            if (c.Played < move.From - 1e-6 || c.Played > move.To + 1e-6) continue;
            double total = c.Carried(move, move.To), gone = c.Carried(move, c.Played);
            // A way back (the total below 0) goes against the facing.
            var way = total < 0 ? (-c.Way.X, -c.Way.Y) : c.Way;
            if (c.Running != move && c.Played < move.To - 1e-6 && ClipMoveEnd(c, way, Math.Abs(total - gone), move.Mode == "Everything", now) is { } end)
                (c.Came, c.Running, c.From, c.Gone, c.Reach) = (c.Walk.Cell(now), move, c.Walk.Cell(now), gone,
                    Math.Min(Distance(c.Walk.Cell(now), end), move.ToTarget ? Distance(c.Walk.Cell(now), c.Aim) : double.PositiveInfinity));
            if (c.Running != move) continue;
            if (move.Mode == "Everything" && c.Shoves is { } shoves && c.Walk.Cell(now) is var came && came != c.Came)
            {
                c.Came = shoves(c.Came, came, now);
                if (c.Came != came)
                {
                    // Somebody who cannot get out of its way (a wall behind her) stops it there.
                    c.Reach = Distance(c.From, c.Came);
                    c.Walk.Place(c.Came, now);
                }
            }
            double ahead = Math.Min(c.Played + c.RateNow * ClipMoveAhead, move.To);
            // A clip that draws back first (the dash, 3 cells) does not take it backwards: ours.
            double far = Math.Clamp((c.Carried(move, ahead) - c.Gone) * Math.Sign(total), 0, c.Reach);
            if (c.RateNow > 0) c.Walk.Glide(Ahead(c.From, way, far), now, now + (ahead - c.Played) / c.RateNow);
            else c.Walk.Place(c.Walk.Cell(now), now);
        }
        NextClipMove(c, now);
        return [];
    }

    private static (int X, int Y) Ahead((int X, int Y) from, (double X, double Y) way, double cells) =>
        (from.X + (int)Math.Floor(way.X * cells + 0.5), from.Y + (int)Math.Floor(way.Y * cells + 0.5));

    // Where a move of `cells` ends (0x1423323e0): the last cell of the line the walk layer opens for its object size + 1 (0x142336950),
    // then before the first body the walk's own step rule refuses, a moving body having no size of its own (as in the player's roll).
    // Null: it does not start, as a body closes one of the line's first two cells (0x142336a30, by both sizes).
    private static (int X, int Y)? ClipMoveEnd(ClipMover c, (double X, double Y) way, double cells, bool bodies, double now)
    {
        var from = c.Walk.Cell(now);
        var to = Ahead(from, way, cells);
        if (c.Lands is { } lands) to = Poe2MoveEnd.Of(from, to, lands, lands);
        if (to == from) return null;
        if (!bodies) return to;
        var others = c.Bodies(from, now);
        int size = c.Variety?.Body.Size ?? 0;
        if (Poe2Projectiles.LineCells(from, to).Take(2).Any(cell => others.Any(b => Poe2Bodies.Blocks(cell, size, b)))) return null;
        return Poe2Bodies.WalkUntilBlocked([from, to], 0, others)[^1];
    }

    // The bodies in a companion's way: the monsters', the player's and the other minions'.
    private List<Poe2Pathfinder.Body> BodiesRound(Minion m, (int X, int Y) at, double now)
    {
        var bodies = BodiesNear(at, now, standing: false);   // its walk does not go round what stands yet, so it may be inside
        if (!PlayerBodiesEnabled) return bodies;
        var player = Walk.Cell(now);
        bodies.Add(new(player.X, player.Y, Poe2ClientReach.Player.Size));
        foreach (var other in _minions)
            if (other != m && !other.Ridden && other.Life > 0 && other.Spike is null && other.Monster.Variety is { } v && MinionCell(other, now) is var c) bodies.Add(new(c.X, c.Y, v.Body.Size));
        return bodies;
    }

    private Func<int, int, bool>? MinionLands(Minion m)
    {
        if (WalkArea is not { } area) return _walkable;
        int need = (m.Monster.Variety?.ObjectSize ?? 0) + 1;
        return (x, y) => area.Walk(x, y) >= need;
    }

    // What a manifested weapon's clip moves it by: its dash, or a step ahead.
    private void ClipCarries(Minion m, CompanionMove move, CompanionClip clip, int target, (int X, int Y) aim, double rate, ushort sequence, double now)
    {
        m.MovesIn = sequence;
        Schedule(now + clip.MovesFromMs * rate, t =>
        {
            if (m.MovesIn != sequence || m.Life <= 0 || !_minions.Contains(m)) return [];
            var from = m.Walk.Cell(t);
            (int X, int Y) to;
            if (clip.Cells > 0)
            {
                double dx = aim.X - from.X, dy = aim.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
                if (length == 0) return [];
                to = (from.X + (int)Math.Round(dx / length * clip.Cells), from.Y + (int)Math.Round(dy / length * clip.Cells));
            }
            else to = BossBodyMovesPoe2.DashDestination(from, target >= 0 && MonsterAlive(target) ? MonsterCell(target, t) : aim, move.Skill.Stat("leap_slam_minimum_distance"),
                move.Skill.Stat("skill_maximum_travel_distance"), move.Skill.Stat("walk_emerge_extra_distance"));
            if (MinionLands(m) is { } lands) to = Poe2MoveEnd.Of(from, to, lands, lands);
            m.Walk.Glide(to, t, t + (clip.MovesToMs - clip.MovesFromMs) * rate);
            return [];
        });
    }

    // A companion's leap; when it lands. It is in the air from the clip's leave_ground to its hit_ground (a clip the data does not have,
    // the bear's: from the start to the contact). Leap Slam (the wolves') lands on the cell the action aims at (0x141ed4550), dash_to_target
    // (the bear's) on the one the target has as it leaves the ground (0x141b0e240): the last one on the way it can stand on.
    private double CompanionLeaps(Minion m, CompanionMove move, Poe2AnimationClips.SwingTiming? swing, int target, (int X, int Y) aim, double contact, double more,
        ushort sequence, double now)
    {
        m.MovesIn = sequence;
        double leave = 0, land = contact;
        if (swing is not null && AnimationClips.ClipOf(swing.Ao, swing.Clip)?.Events is { } events && events.GetValueOrDefault(BossBodyMovesPoe2.LeaveGround) is [var up, ..]
            && events.GetValueOrDefault(BossBodyMovesPoe2.HitGround)?.FirstOrDefault(e => e >= up) is > 0 and var down && swing.LengthMs > 0)
            (leave, land) = (up * swing.DurationSeconds / swing.LengthMs / more, down * swing.DurationSeconds / swing.LengthMs / more);
        bool dash = BossBodyMovesPoe2.KindOf(move.Skill.Active) == BossBodyMoveKind.DashToTarget;
        Schedule(now + leave, t =>
        {
            if (m.MovesIn != sequence || m.Life <= 0 || !_minions.Contains(m)) return [];
            var from = m.Walk.Cell(t);
            var to = dash && target >= 0 && MonsterAlive(target) ? MonsterCell(target, t) : aim;
            if (dash) to = BossBodyMovesPoe2.DashDestination(from, to, move.Skill.Stat("leap_slam_minimum_distance"), move.Skill.Stat("skill_maximum_travel_distance"),
                move.Skill.Stat("walk_emerge_extra_distance"));
            if (MinionLands(m) is { } lands)
            {
                int need = dash ? (m.Monster.Variety?.ObjectSize ?? 0) + 1 : 1;
                to = Poe2MoveEnd.Of(from, to, lands, ProjectileLayer is { } layer ? (x, y) => layer.Walk(x, y) >= need : lands);
            }
            m.Walk.Glide(to, t, now + land);
            return [];
        });
        return land;
    }
}
