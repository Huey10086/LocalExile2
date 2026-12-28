using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Stampede (build 27491293, the client's class at vtable 0x1438f1f90): "Charge forward, cracking the earth and leaving a patch of Jagged
/// Ground with every footstep. At the end of your charge, a massive leaping Slam damages enemies and causes all nearby patches of Jagged
/// Ground to explode, damaging enemies standing on them."
/// <list type="bullet">
/// <item>Its start clip takes the attack's time (the gem's own 270 ms, active_skill_base_attack_time_override); then the run's clip plays once, whatever
/// the aim, and the end's follows (0x141e81e30; seen in the real client with an aim 5 and one 12 cells away).</item>
/// <item>It runs shield_charge_base_movement_speed cells a second with the player's movement speed, and its run's clip plays as much
/// faster (0x141e82740): so the steps, the clip's events footstepright and footstepleft (0x141e80f50), fall at the same places.</item>
/// <item>Each step hits round it with the main set and lays the ground (0x141e81080), whichever clip plays: 0x141e80f50 asks for none, so the start
/// clip's footstepleft does it too, where he stands (the event seen in the real client, its hit inferred).</item>
/// <item>The end's clip plays at its own pace (0x141e81cf0) and moves him all of its way unless a wall or a body stops him; the slam is where
/// its contact event is, ahead of where he is by then (0x141e80dc0 asks 0x1420fe960). That the damage is dealt there too is as every slam's.</item>
/// </list>
/// The cursor does not steer the run: the class has no re-aim of its own (its slot +0x128 does nothing). It seeks its path along his facing
/// (0x141e81850), so that a body in the way can turn him; not here: the server lets him run straight.
/// shield_charge_extra_distance is not read by the class. Inferred, for the server alone decides it: a patch explodes when the area of 3.2 metres round the slam or round an exploded patch touches
/// it, all at the slam, and is gone then. It passes through enemies (it only makes the player harder to push).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string StampedeEffect = "StampedePlayer";

    // The clips stampede_start_*, stampede_loop_* and stampede_end_* (the same in every stance): the start clip's step as a share of it (0.4618 of
    // 0.5 s), then their lengths, the steps, the slam, how far the end moves.
    private const double StartStep = 0.4618 / 0.5, RunLoop = 0.666, RightStep = 0.2084, LeftStep = 0.5665, LeapLasts = 1.25, LeapSlams = 0.4977, LeapUnits = 263.963;

    private double AddStampede(AttackUse use, (int X, int Y) from, (int X, int Y) aim, double begins, double starts)
    {
        double swing = begins + starts;
        double pace = use.Value(0, "shield_charge_base_movement_speed"), speed = pace * Math.Max(1000, 10000 + MovementPermyriad) / 10000;
        double length = Math.Sqrt((double)aim.X * aim.X + (double)aim.Y * aim.Y), leap = LeapUnits / UnitsPerCell;
        // Without a speed (a gem file without the value) it does not run: its steps would never pass the end.
        double run = pace <= 0 || length == 0 ? 0 : RunLoop * pace;
        var end = run > 0 ? PlayerMoveEnd(from, Ahead((0, 0), aim, run), run + 1) : from;
        // At a wall he runs on the spot: the clip plays to its end.
        double lasts = run > 0 ? run / speed : 0, free = Distance(from, end);
        foreach (var (falls, cells) in run > 0 ? new[] { (begins + starts * StartStep, 0.0), (swing + RightStep * pace / speed, RightStep * pace), (swing + LeftStep * pace / speed, LeftStep * pace) } : [])
        {
            var step = Ahead(from, aim, Math.Min(cells, free));
            if (use.Modifiers.Stat("support_stomping_ground") != 0) Stomp(use, falls, step);
            Schedule(falls, t =>
            {
                Walk.Place(step.X, step.Y, t);
                double radius = SetRadius(use, 0);
                return [.. AttackArea(use, 0, step, radius, t),
                    .. LayJagged(use, step, radius, use.Value(0, "skill_jagged_ground_base_duration_ms") / 1000.0 * GroundDuration(use.Modifiers), t)];
            }, cancellable: true);
        }
        double leaps = swing + lasts, slams = leaps + LeapSlams;
        Schedule(leaps, t =>
        {
            Walk.Place(end.X, end.Y, t);
            var at = end;
            if (length > 0)
            {
                BeginClipMove(end, (aim.X / length, aim.Y / length), leap, leaps, new(0, LeapLasts, 0, -LeapUnits, Leaps: false, Bodies: true, Poe2PlayerClips.MoveEnd.Way));
                if (_backflip is { OfClip: true } flip) at = Toward(end, (flip.To.X - end.X, flip.To.Y - end.Y), leap * LeapSlams / LeapLasts);
            }
            var centre = Ahead(at, aim, SlamReach(use, StampedeEffect + "|end", LeapLasts));
            var (min, max) = use.Damage(1);
            _skillHits.Add(new(slams, centre, null, SetRadius(use, 1) + AreaSlack, false, min, max, use.Combat?.Hits is [var hit, ..] ? hit.Stun : 0, null, 0, null, use, 1));
            Schedule(slams, now => ExplodeJagged(use, centre, now), cancellable: true);
            return [];
        }, cancellable: true);
        return leaps + LeapLasts;
    }

    // The patches near the slam explode, and those near them.
    private List<byte[]> ExplodeJagged(AttackUse use, (int X, int Y) slam, double now)
    {
        double near = AreaCells(use.Value(0, "active_skill_base_secondary_area_of_effect_radius")) * use.Modifiers.RadiusMultiplier;
        var (left, reached) = (_grounds.Where(g => g.Spec.Key.StartsWith(JaggedKey, StringComparison.Ordinal)).ToList(), new Queue<(double X, double Y)>([(slam.X, slam.Y)]));
        var (sent, (min, max)) = (new List<byte[]>(), use.Damage(2));
        while (reached.TryDequeue(out var at))
            foreach (var g in left.Where(g => Math.Sqrt(Math.Pow(g.Spec.Centre.X - at.X, 2) + Math.Pow(g.Spec.Centre.Y - at.Y, 2)) <= near + g.Radius(now)).ToList())
            {
                left.Remove(g);
                reached.Enqueue(g.Spec.Centre);
                for (int i = 0; i < _monsters.Count; i++)
                    if (_monsterLife[i] > 0 && Covers(g, MonsterCell(i, now), now))
                        sent.AddRange(HitMonster(i, min, max, 0, ((int)g.Spec.Centre.X, (int)g.Spec.Centre.Y), melee: false, now, use, 2));
                sent.AddRange(EndGround(g, now, fade: false));
            }
        return sent;
    }
}
