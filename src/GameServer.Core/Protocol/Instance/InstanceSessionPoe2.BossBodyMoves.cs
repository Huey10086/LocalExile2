using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The bosses' body moves on the framework (<see cref="BossBodyMovesPoe2"/>; Agents/docs/poe2-act1-bosses.md, "Body
/// moves"): a move marked <see cref="BossMovePoe2.BodyMove"/> whose skill is a DashToTarget or Teleport action moves the
/// server's estimate of the boss as the client's action moves the boss, with no walk message (the client moves it
/// itself from the 0x1c8), and its circle or line hit lands where the boss lands.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>A body move's plan before its action starts: the class, its window in the clip (seconds from the start,
    /// already at the action's speed), and the target cell the 0x1c8 names.</summary>
    private sealed record BossBodyPlan(BossBodyMoveKind Kind, double Leave, double Land, (int X, int Y) Aim)
    {
        /// <summary>A ShieldCharge's end cell and speed (cells/s), worked out at its start.</summary>
        public (int X, int Y)? End { get; init; }
        public double Speed { get; init; }
        /// <summary>A teleport's rule (skill_behaviour_variation) when the client works its end out from the object the action names.</summary>
        public int Variation { get; init; }
    }

    // Whether a clip the skill may play moves the boss itself.
    private bool ClipCarries(int i, Poe2Bosses.Skill skill) =>
        _monsters[i].Variety is { } variety && KeyOfSkill(i, skill, true) is { } key
        && AnimationClips.Played(Stanced(i, key), key, UpcomingSequence(MonsterId(i)), _monsters[i].Object.Model, 1) is { } t
        && AnimationClips.ClipOf(t.Ao, t.Clip) is { BodyMoves.Length: > 0 } or { Root.Length: > 1 };

    // The plan of a body move (null: none, or the clip lacks the events its class times on).
    private BossBodyPlan? PlanBodyMove(int i, BossState b, BossMovePoe2 move, Poe2Bosses.Skill? skill, (int X, int Y) at,
        (int X, int Y) player, double slow)
    {
        if (!move.BodyMove || !BossBodyMovesPoe2.Enabled || skill is null) return null;
        if (move.UnlessClipMoves && ClipCarries(i, skill)) return null;
        var kind = BossBodyMovesPoe2.KindOf(skill.Active);
        var ctx = Context(i);
        var goes = move.Goes?.Invoke(ctx, at);
        if (goes is { } place) player = place;
        if (skill.Active == "minotaur_burrow")
        {
            if (goes is not { } up) return null;
            double land = (BurrowDiveSeconds + Math.Max(0, Distance(at, up) - BurrowDiveCells) / BurrowCellsPerSecond) / slow;
            return new BossBodyPlan(BossBodyMoveKind.Burrow, 0, land, up) { End = up };
        }
        switch (kind)
        {
            case BossBodyMoveKind.DashToTarget:
            {
                var effect = move.Effect ?? move.Name;
                if (BossBodyMovesPoe2.DashWindow(ctx.SkillEventSeconds(effect, BossBodyMovesPoe2.LeaveGround),
                        ctx.SkillEventSeconds(effect, BossBodyMovesPoe2.HitGround)) is not { } window) return null;
                return new BossBodyPlan(kind, window.Leave / slow, window.Land / slow, player);
            }
            case BossBodyMoveKind.Teleport:
            {
                // The first contact of its clip puts the boss on the 0x1c8's target cell, or where its variation says (TeleportCell).
                if (skill.SkillId > 5 || skill.SkillId is 1 or 3 or 4 && skill.Stat(TeleportDistance) == 0) return null;
                if (ctx.SkillEventSeconds(move.Effect ?? move.Name, BossBodyMovesPoe2.Contact) is not [var contact, ..]) return null;
                return new BossBodyPlan(kind, contact / slow, contact / slow, player) { Variation = skill.SkillId };
            }
            case BossBodyMoveKind.ShieldCharge:
            {
                // The run starts with the action (variation 0) towards the target object's cell then, past it by the
                // extra distance, at the action's speed (0x141c7b370 → 0x141c7bc20, 0x141a7ee30). The speed's divisor
                // (the action's vtable +0x6f0) is taken as 1: a boss at its normal action speed.
                var end = BossBodyMovesPoe2.ShieldChargeEnd(at, player, skill.Stat("shield_charge_extra_distance"),
                    MonsterLands(i), MonsterCrosses(i, leap: false));
                double speed = ShieldChargeCellsPerSecond(i, skill);
                double run = speed > 0 ? Distance(at, end) / speed : 0;
                return new BossBodyPlan(kind, 0, run, player) { End = end, Speed = speed };
            }
            default:
                return null;
        }
    }

    // The Devourer's burrow, recorded once on the official server, 27 Dec, 1.0.1 (nine dives of 60 to 118 cells, each within 0.03 s of this): the dive's
    // clip carries him 20 cells, then he goes 60 cells a second; he comes up with a clip of 1 s, whose contact is its blow.
    internal const double BurrowDiveSeconds = 0.65, BurrowDiveCells = 20, BurrowCellsPerSecond = 60, BurrowEmergeSeconds = 1.0, BurrowContactSeconds = 0.218;

    // When such a move has him under the ground, by its clip's own events; a burrow, from the end of the dive until he is up (emerge_01's
    // start_collidable is its contact). Recorded: she walked over his place, 4.7 cells from his middle, until the eruption's 3.0 s.
    private (double From, double Until) Submerged(int i, BossMovePoe2 move, BossBodyPlan? body, double now, double slow)
    {
        if (body is { Kind: BossBodyMoveKind.Burrow }) return (now + BurrowDiveSeconds / slow, now + body.Land + BurrowContactSeconds / slow);
        var ctx = Context(i);
        string effect = move.Effect ?? move.Name;
        return ctx.SkillEventSeconds(effect, "stop_collidable") is [var from, ..] && ctx.SkillEventSeconds(effect, "start_collidable") is [.., var until] && until > from
            ? (now + from / slow, now + until / slow) : (double.PositiveInfinity, double.NegativeInfinity);
    }

    /// <summary>A ShieldCharge's speed for the i-th monster (<see cref="BossBodyMovesPoe2.ShieldChargeSpeed"/>): its
    /// variety's MovementSpeed as the base, the skill's record stats for the rest.</summary>
    private double ShieldChargeCellsPerSecond(int i, Poe2Bosses.Skill skill) =>
        BossBodyMovesPoe2.ShieldChargeSpeed(Math.Max(1, _monsters[i].Variety?.MovementSpeed ?? 1) * MonsterSpeedScale,
            skill.Stat(BossBodyMovesPoe2.BaseMovementPercent) * 100, skill.Stat("virtual_action_speed_+%"), skill.Stat("movement_velocity_cap"));

    // After the 0x1c8: the estimate follows the client's action. A leap's end is worked out when it leaves the ground, from
    // the player's cell then (the 0x1c8 names the player as its target object) and the skill's stats, as the client's.
    private void StartBodyMove(int i, BossState b, BossMoveCastPoe2 cast, BossBodyPlan plan, Poe2Bosses.Skill skill, double now)
    {
        var body = cast.Body!;
        var ctx = Context(i);
        body.LandAt = now + plan.Land;
        switch (plan.Kind)
        {
            case BossBodyMoveKind.DashToTarget:
                ctx.Schedule(now + plan.Leave, t =>
                {
                    if (!MonsterAlive(i) || b.Current != cast) return [];
                    var from = MonsterCell(i, t);
                    var target = cast.Move.Aim == BossAim.Target ? Walk.Cell(t) : cast.At;
                    var end = BossBodyMovesPoe2.DashDestination(from, target, skill.Stat("leap_slam_minimum_distance"),
                        skill.Stat("skill_maximum_travel_distance"), skill.Stat("walk_emerge_extra_distance"),
                        MonsterLands(i), MonsterCrosses(i, leap: true));
                    (body.From, body.Landing, body.Target) = (from, end, target);
                    _monsterStates[i].Walk.Glide(end, t, body.LandAt = t + plan.Land - plan.Leave);
                    return [];
                });
                break;
            case BossBodyMoveKind.Teleport:
                (int X, int Y)? End((int X, int Y) from, (int X, int Y) target, double t) => BossBodyMovesPoe2.TeleportCell(plan.Variation,
                    skill.Stat(TeleportDistance), from, target, MonsterBody(i).ObjectSize, Poe2ClientReach.Player.ObjectSize, _walkedSince ?? _facedLast,
                    cast.Sequence, cell => TeleportFree(i, from, cell, target, t));
                body.Landing = plan.Variation is 2 or 5 ? null : End(cast.From, plan.Aim, now);
                ctx.Schedule(now + plan.Land, t =>
                {
                    if (!MonsterAlive(i) || b.Current != cast) return [];
                    if ((body.Landing ??= End(MonsterCell(i, t), Walk.Cell(t), t)) is not { } end) return [];
                    _monsterStates[i].Walk.Place(end, t);
                    _monsterStates[i].Walk.Synced(t);
                    return [];
                });
                break;
            case BossBodyMoveKind.Burrow when plan.End is { } up:
                (body.From, body.Landing, body.Target) = (cast.From, up, up);
                // The client's action (1.0.1: class table 0x1438917c0) never moves him: it plays the dive, counts the way left down under the ground
                // (0x141d6e2c0) and plays the coming up. Recorded: his place jumps twice, at the dive's end and as he comes up. The first has to be
                // there before the dive ends, as the client measures the way left from it then (0x141d6e0f0): in its last frame that begins before
                // that, counted from the frame that carries his action.
                double far = Distance(cast.From, up), own = BurrowDiveSeconds + Math.Max(0, far - BurrowDiveCells) / BurrowCellsPerSecond;
                double on = far > BurrowDiveCells ? BurrowDiveCells / far : 1;
                (int X, int Y) dived = ((int)Math.Round(cast.From.X + (up.X - cast.From.X) * on), (int)Math.Round(cast.From.Y + (up.Y - cast.From.Y) * on));
                IEnumerable<byte[]> Placed((int X, int Y) cell, double t)
                {
                    if (!MonsterAlive(i) || b.Current != cast) return [];
                    _monsterStates[i].Walk.Place(cell, t);
                    _monsterStates[i].Walk.Synced(t);
                    return [InstanceMovementPoe2.Teleport(MonsterId(i), cell.X, cell.Y)];
                }
                ScheduleBehind(FrameBegins() + BurrowDiveSeconds * plan.Land / own - FrameMs / 1000.0, () => Placed(dived, observationTime));
                if (far > BurrowDiveCells) ctx.Schedule(now + plan.Land, t => Placed(up, t));
                break;
            case BossBodyMoveKind.ShieldCharge when plan.End is { } end:
                (body.From, body.Landing, body.Target) = (cast.From, end, end);
                if (end != cast.From) _monsterStates[i].Walk.Glide(end, now, now + plan.Land);
                break;
        }
    }

    private const string TeleportDistance = "teleport_additional_distance_between_self_and_target";

    // Whether the client lets a teleport end on a cell (0x141e46100): room for his body, no other body there, and a line to it in the projectile layer.
    private bool TeleportFree(int i, (int X, int Y) from, (int X, int Y) cell, (int X, int Y) player, double now)
    {
        int need = Math.Min(MonsterBody(i).ObjectSize + 1, 5);
        if (WalkArea is { } area ? area.Walk(cell.X, cell.Y) < need : _walkable?.Invoke(cell.X, cell.Y) == false) return false;
        bool Clear((int X, int Y) other, int size) => Distance(other, cell) >= size + need - 1;
        if (!Clear(player, Poe2ClientReach.Player.Size)) return false;
        for (int k = 0; k < _monsters.Count; k++)
            if (k != i && MonsterAliveInWorld(k) && !Clear(MonsterCell(k, now), MonsterBody(k).Size)) return false;
        if (ProjectileLayer is not { } layer) return true;
        foreach (var (x, y) in ClientPathfinder.Line(from, cell))
            if (layer.Walk(x, y) < need) return false;
        return true;
    }
}
