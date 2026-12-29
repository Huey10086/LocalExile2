using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// What supports change of the time to a detonation and of the ground surfaces a skill leaves: Short Fuse, Long Fuse, Persistent
// Ground, Encroaching Ground, with the durations' supports.
public sealed partial class InstanceSessionPoe2
{
    // Adhesive Grenades II. The 1.0.0 patch notes and the gem text both specify whole seconds despite the
    // stat names. The server's first landing is the same estimate used by detonators to find a resting grenade.
    private static AttackUse StationaryGrenade(AttackUse use, double down, double burst)
    {
        var m = use.Modifiers;
        int each = m.Stat("grenade_hit_damage_+%_final_per_500_ms_stopped_up_to_cap");
        if (each <= 0 || m.Stat("grenade_skill_does_not_bounce_off_ground") == 0) return use;
        double seconds = Math.Floor(Math.Max(0, burst - down) + 1e-9);
        int bonus = (int)Math.Min(m.Stat("grenade_hit_damage_+%_final_per_500_ms_stopped_cap"), each * seconds);
        if (bonus <= 0) return use;
        var copy = m.Copy();
        copy.More.Add(new(bonus, Scope: HitScopePoe2.Hit, Condition: SupportsPoe2.Conditions.Detonation));
        return use with { Modifiers = copy };
    }

    // The time to an attack's detonation, ms: skill_detonation_time, as the client counts it (Poe2SkillRecordStats.DetonationMs).
    private int FuseMs(SkillModifiers m, int own, int increase = 0)
    {
        if (Poe2PassiveStats.Enabled) increase += S(PassiveStatBag(), "skill_detonation_time_+%");       // the player's, in the one sum
        return Poe2SkillRecordStats.DetonationMs(n => n == "base_skill_detonation_time" ? own : m.Stat(n) + (n == "skill_detonation_time_+%" ? increase : 0));
    }

    // A hit's damage by type with what its supports ask of it; a detonation's meets "Detonations from supported Skills".
    private DamagePoe2 SupportedTypes(AttackUse use, int i, DamagePoe2 types) => WithWay(use.Way, () => TypesOfHit(use, i, types));

    private DamagePoe2 TypesOfHit(AttackUse use, int i, DamagePoe2 types)
    {
        bool hazard = use.Gem.Is("TriggeredByTrap") || use.Has(0, "is_hazard") || use.Hazards;      // damage_counts_as_hazard_damage, 0x142781fa0
        if (!use.Detonates && !use.Perfect && !use.Vampiric && !hazard) return ConditionalDamage(use.Modifiers, i, types);
        var outer = _hitConditions;
        var met = new HashSet<string>(outer ?? new HashSet<string>());
        if (use.Detonates) met.Add(SupportsPoe2.Conditions.Detonation);
        if (use.Perfect) met.Add(SupportsPoe2.Conditions.Perfect);
        if (use.Vampiric) met.Add(SupportsPoe2.Conditions.Vampiric);
        if (hazard) met.Add(SupportsPoe2.Conditions.Hazard);
        _hitConditions = met;
        try { return ConditionalDamage(use.Modifiers, i, types); }
        finally { _hitConditions = outer; }
    }

    private static readonly IReadOnlySet<string> DetonationOnly = new HashSet<string> { SupportsPoe2.Conditions.Detonation };

    /// <summary>How long a ground surface lasts by its skill's supports, as a factor: skill_ground_effect_duration adds
    /// ground_effect_duration_+% to the increases of the skill's own duration (0x142731230) and takes the same "more".</summary>
    internal static double GroundDuration(SkillModifiers m) =>
        Math.Max(0, 1 + (m.DurationIncrease + m.Stat("ground_effect_duration_+%")) / 100.0) * m.DurationMore;

    // What of it a spell's ground still lacks: its data has the skill's duration with the supports already (SupportMechanicsPoe2.WithDuration, at the use).
    private static double GroundLonger(SkillModifiers m) => m.DurationMultiplier is > 0 and var had ? GroundDuration(m) / had : 1;

    /// <summary>How much a ground surface's radius grows a second and at most: the skill's own times the support's
    /// (virtual_ground_effect_radius_+%_final_per_second 0x14281d040, ..._max 0x14281d190), as whole percents.</summary>
    internal static (double PerSecond, double Most) GroundGrowth(SkillModifiers m, int own, int most)
    {
        static double Of(int a, int b) => Math.Round((100.0 + a) * (100 + b) / 100 - 100, MidpointRounding.AwayFromZero) / 100;
        return (Of(own, m.Stat("support_ground_effect_radius_+%_final_per_second")), Of(most, m.Stat("support_ground_effect_radius_+%_final_per_second_max")));
    }
}
