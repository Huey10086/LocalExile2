using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Spiral Volley and Cluster Grenade's small grenades:
/// <list type="bullet">
/// <item>Spiral Volley: "fire them in a circle as you spin forward, firing directly at targets if possible. Consumes Frenzy Charges to
/// cause the arrows to deal more damage and Chain to other targets. Each target can only be Hit once." The arrows leave between the
/// clip's contact_start and contact_end; each charge adds its chains to the skill's (0x141f88230). Inferred: that they leave evenly and
/// turn once round, that each goes to the nearest enemy within the area radius that no arrow was sent at yet, that all charges are
/// consumed, and that the two "more" (for any charge, and for each) multiply. He glides on
/// the way he faces while he turns once round, clockwise, in the same time (SpiralTrack): inferred from ten uses of the real client
/// (2026-12-27): with the course of the clip's root 2 cells off at most, at the end, where the client stops at 5 cells and he here at 7 (not known why); evenly,
/// without that course in the data, 4 off; the other way round more. That an arrow without a target flies the way he then faces is
/// inferred from it.</item>
/// <item>Cluster Grenade: "throwing out a ring of mini Grenades that explode when they come to a stop": their number and fuse are the
/// second set's. They come to rest as the client's volley without a target sends its projectiles (0x141d13b10, 0x141d09bf0): evenly round,
/// each turned by up to half of projectile_angle_variance either way, at an even roll within projectile_distance_variance about the 150 units
/// such a volley flies (from one unit at least). Inferred: that this volley is theirs (the variance of 300 is just 150 either way), and
/// that each hits on its own.</item>
/// </list>
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const string SpiralVolley = "SpiralVolleyPlayer", ClusterMinis = "ClusterGrenadeMiniPlayer";

    // What the arrows of one use share.
    private sealed class Spiral
    {
        public VolleyHitsPoe2 Hits { get; } = new();
        public HashSet<int> Aimed { get; } = [];
    }

    private int TakeSpiralCharges(Poe2Gems.Gem gem, uint skillId, double now)
    {
        if (!HitDebuffs || gem.Effect.Id is not (SpiralVolley or RainOfArrows or WindSerpents) || ConsumesNoCharges(skillId)) return 0;
        _stormMessages.AddRange(ConsumeCharges(ChargeTypePoe2.Frenzy, gem.Effect.Id == RainOfArrows ? 1 : int.MaxValue, now, out int taken, GemModifiers(skillId).Stat(KeepsCharges)));
        return ChargeBenefit(ChargeTypePoe2.Frenzy, taken, skillId);
    }

    private static double SpiralMore(AttackUse use) => use.SpiralCharges <= 0 ? 1
        : (1 + use.Value(0, "spiral_volley_damage_+%_final_when_frenzy_charges_consumed") / 100.0)
            * (1 + use.SpiralCharges * use.Value(0, "spiral_volley_damage_+%_final_per_frenzy_charge_consumed") / 100.0);

    // Spreads a use's arrows over the clip's window (without its times: all at the contact).
    private void SpinArrows(IReadOnlyList<SkillProjectile> arrows, double swing, double seconds)
    {
        var spiral = new Spiral();
        var window = PlayerClips.VolleyWindow(ClassRow.ObjectType, SpiralVolley, MainHand?.Stance, OffHand?.Stance, seconds);
        for (int k = 0; k < arrows.Count; k++)
        {
            var p = arrows[k];
            if (window is var (first, last)) p.Release = swing + first + (last - first) * k / Math.Max(1, arrows.Count - 1);
            (p.Spiral, p.Hits, p.Geometry, p.Target) = (spiral, spiral.Hits, null, null);
            p.Continuation?.Share(spiral.Hits);
        }
    }

    // The way of an arrow at its release.
    private (double X, double Y) SpiralWay(SkillProjectile p, (int X, int Y) from)
    {
        double radius = SetRadius(p.Use!, 0);
        int at = Enumerable.Range(0, _monsters.Count).Where(i => _monsterLife[i] > 0 && !p.Spiral!.Hits.Struck.Contains(i) && !p.Spiral.Aimed.Contains(i)
            && MonsterCell(i, p.Release) != from && Distance(MonsterCell(i, p.Release), from) <= radius + MonsterBody(i).TargetingSize)
            .OrderBy(i => Distance(MonsterCell(i, p.Release), from)).FirstOrDefault(-1);
        if (at < 0)
        {
            double angle = Math.Atan2(p.AimCell.Y - p.UseFrom.Y, p.AimCell.X - p.UseFrom.X) - 2 * Math.PI * p.VolleyIndex / p.VolleyCount;
            return (Math.Cos(angle), Math.Sin(angle));
        }
        p.Spiral!.Aimed.Add(at);
        var to = MonsterCell(at, p.Release);
        double length = Distance(to, from);
        return ((to.X - from.X) / length, (to.Y - from.Y) / length);
    }

    // His way as he spins, in the frames of CarriedTrack: from a place at a time on, first the way `way`, `gone` cells by a time, turning once round
    // between the two times. A wall or a body holds him while he faces it (inferred).
    private (double X, double Y)[] SpiralTrack((double X, double Y) at, (double X, double Y) way, Func<double, double> gone, double from, double end,
        (double From, double To) turn, List<Poe2Pathfinder.Body> bodies)
    {
        int frames = Math.Max(1, (int)Math.Round((end - from) * RollFrames));
        var track = new (double X, double Y)[frames + 1];
        track[0] = at;
        double faces = Math.Atan2(way.Y, way.X);
        for (int i = 1; i <= frames; i++)
        {
            double before = from + (end - from) * (i - 1) / frames, now = from + (end - from) * i / frames, step = gone(now) - gone(before);
            double angle = faces - 2 * Math.PI * Math.Clamp(((before + now) / 2 - turn.From) / (turn.To - turn.From), 0, 1);
            var next = (X: at.X + step * Math.Cos(angle), Y: at.Y + step * Math.Sin(angle));
            var cell = CellOf(next);
            if (_playerWalkable?.Invoke(cell.X, cell.Y) != false && !StepsInto(bodies, CellOf(at), cell)) at = next;
            track[i] = at;
        }
        return track;
    }

    private void ThrowMinis(AttackUse use, int set, (int X, int Y) centre, (double X, double Y) way, double now)
    {
        int count = use.Value(set, "base_number_of_projectiles");
        double facing = way == (0, 0) ? 0 : Math.Atan2(way.Y, way.X), turned = use.Value(set, "projectile_angle_variance") / 2.0 * Math.PI / 180,
            spread = use.Value(set, "projectile_distance_variance"), least = Math.Max(1, UntargetedVolleyUnits - spread / 2);
        double fuse = FuseMs(use.Modifiers, use.Value(set, "base_skill_detonation_time"),
            Poe2PassiveStats.Enabled ? S(PassiveStatBag(), "grenade_fuse_duration_+%") : 0) / 1000.0;
        for (int k = 0; k < count; k++)
        {
            double angle = facing + 2 * Math.PI * k / count + (2 * DebuffRandom.NextDouble() - 1) * turned,
                far = (least + DebuffRandom.NextDouble() * spread) / UnitsPerCell;
            (int X, int Y) cell = ((int)Math.Round(centre.X + far * Math.Cos(angle)), (int)Math.Round(centre.Y + far * Math.Sin(angle)));
            var mini = new MiniGrenade(cell);
            mini.Burst = t =>
            {
                if (!_minis.Remove(mini)) return [];                     // set off before
                return AttackArea(use, set, cell, SetRadius(use, set), t);
            };
            _minis.Add(mini);
            Schedule(now + fuse, mini.Burst);
        }
    }

    private sealed class MiniGrenade((int X, int Y) cell)
    {
        public (int X, int Y) Cell => cell;
        public Func<double, IEnumerable<byte[]>> Burst = _ => [];
    }

    // The small grenades that lie and have not burst.
    private readonly List<MiniGrenade> _minis = [];

    /// <summary>Where the small grenades lie, in the order they were thrown.</summary>
    public IReadOnlyList<(int X, int Y)> SmallGrenades => [.. _minis.Select(m => m.Cell)];

    // How far a volley all round flies without a target (0x143bd6780, read at 0x141d13ba3).
    private const double UntargetedVolleyUnits = 150;
}
