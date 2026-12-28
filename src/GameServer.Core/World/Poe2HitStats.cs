using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The increases of a hit's ailments and stun, and the thorns' damage, as the 1.0 client's stat calculators sum them (build
/// 27491293). Each takes the stats by Stats Id: the player's, the skill's and its supports' together, as the client adds
/// them in one skill context.
/// </summary>
public static class Poe2HitStats
{
    /// <summary>The percent increase of an ailment's chance (ignite: its Flammability; freeze and electrocute: their
    /// build-up). virtual_ailment_chance_+% (0x142801960) is ailment_chance_+% and, on a projectile, its projectile_ form; the
    /// elemental ones add elemental_ailment_chance_+% (0x14277ee90). Shock 0x14277ef50, ignite 0x14277e230, bleeding
    /// 0x1427b7490, poison 0x1427b8710, freeze 0x1427e4d50, electrocute 0x14277db10. Chill has no
    /// chance.</summary>
    public static int AilmentIncrease(AilmentPoe2 ailment, Func<string, int> stat, bool projectile)
    {
        int all = stat("ailment_chance_+%") + (projectile ? stat("projectile_ailment_chance_+%") : 0);
        int elemental = stat("elemental_ailment_chance_+%");
        return ailment switch
        {
            AilmentPoe2.Shock => all + elemental + stat("shock_chance_+%"),
            AilmentPoe2.Ignite => all + elemental + stat("ignite_chance_+%"),
            // The freeze calculator reads the elemental sum, not the general one.
            // With "{0}% increased Immobilisation Buildup", in the same sum in combined_X_hit_damage_freeze_multiplier_+%_including_final (and the
            // stun's, PlayerStunFactor). Inferred for electrocute: its calculator does not read the sum, but none reads its own increase
            // (hit_damage_electrocute_multiplier_+%) either, and KeywordPopups Immobilised names Electrocuted beside Frozen, Pinned and Heavy Stunned.
            AilmentPoe2.Freeze => elemental + stat("hit_damage_freeze_multiplier_+%") + stat("hit_damage_immobilisation_multiplier_+%"),
            AilmentPoe2.Electrocute => all + elemental + stat("hit_damage_electrocute_multiplier_+%") + stat("hit_damage_immobilisation_multiplier_+%"),
            AilmentPoe2.Bleed => all + stat("bleed_chance_+%"),
            AilmentPoe2.Poison => all,
            _ => 0,
        };
    }

    /// <summary>The percent increase of an ailment's duration beside its own <c>X_duration_+%</c>, which
    /// <c>SkillModifiers.AilmentDurationIncrease</c> holds: ignite 0x142784260, shock 0x142784ae0, chill 0x142785810,
    /// bleeding 0x142789ac0, poison 0x14278a630 (their conditional parts are not in it).</summary>
    public static int DurationIncrease(AilmentPoe2 ailment, Func<string, int> stat, bool bow)
    {
        if (ailment is AilmentPoe2.Bleed or AilmentPoe2.Poison)
            return stat("base_all_ailment_duration_+%") + stat("skill_effect_and_damaging_ailment_duration_+%") + stat("damaging_ailment_duration_+%")
                + (bow ? stat("status_ailments_you_inflict_duration_+%_with_bows") : 0);
        if (ailment is AilmentPoe2.Freeze)      // virtual_freeze_duration_+%
            return stat("base_elemental_status_ailment_duration_+%") + stat("base_all_ailment_duration_+%") + stat("chill_and_freeze_duration_+%")
                + stat("cold_ailment_duration_+%") + (bow ? stat("status_ailments_you_inflict_duration_+%_with_bows") : 0);
        if (ailment is not (AilmentPoe2.Ignite or AilmentPoe2.Shock or AilmentPoe2.Chill)) return 0;
        int shared = stat("base_elemental_status_ailment_duration_+%") + stat("base_all_ailment_duration_+%")
            + stat("ignite_shock_chill_duration_+%") + (bow ? stat("status_ailments_you_inflict_duration_+%_with_bows") : 0);
        return shared + ailment switch
        {
            AilmentPoe2.Ignite => stat("fire_ailment_duration_+%") + stat("skill_effect_and_damaging_ailment_duration_+%") + stat("damaging_ailment_duration_+%"),
            AilmentPoe2.Shock => stat("lightning_ailment_duration_+%"),
            _ => stat("chill_and_freeze_duration_+%") + stat("cold_ailment_duration_+%"),
        };
    }

    /// <summary>The percent increase of an ailment's magnitude beside its own <c>X_effect_+%</c>, which
    /// <c>SkillModifiers.AilmentEffectIncrease</c> holds: ignite 0x142787980, bleeding 0x142786e30, poison 0x142788eb0 with
    /// the damaging ailments' 0x142786600; chill 0x1427883d0 and shock 0x142788840 with the others' 0x142786a90. The
    /// conditional parts are not in it.</summary>
    public static int EffectIncrease(AilmentPoe2 ailment, Func<string, int> stat, bool critical = false)
    {
        // "with Critical Hits": no calculator reads them; in the one sum with the others (inferred).
        int OfCritical(string id) => critical ? stat(id) : 0;
        int Damaging() => stat("ailment_effect_+%") + stat("base_damaging_ailment_effect_+%") + OfCritical("critical_hit_damaging_ailment_effect_+%");
        int Others() => stat("ailment_effect_+%") + stat("non_damaging_ailment_effect_+%") + OfCritical("non_damaging_ailment_effect_+%_with_critical_strikes") + stat("elemental_ailment_magnitude_+%");
        return ailment switch
        {
            AilmentPoe2.Ignite => Damaging() + stat("base_ignite_effect_+%") + stat("elemental_ailment_magnitude_+%"),
            AilmentPoe2.Bleed => Damaging() + stat("base_bleeding_effect_+%") + OfCritical("critical_hit_bleeding_effect_+%"),
            AilmentPoe2.Poison => Damaging() + stat("base_poison_effect_+%"),
            AilmentPoe2.Chill => Others() + stat("cold_ailment_effect_+%") + stat("debuff_slow_magnitude_+%") + stat("base_debuff_slow_magnitude_+%"),
            AilmentPoe2.Shock => Others() + stat("lightning_ailment_effect_+%") + OfCritical("shock_effect_+%_with_critical_strikes"),
            _ => 0,
        };
    }

    /// <summary>The player's freeze threshold from its maximum life: the flat additions (0x1427e8600) and the increases
    /// (0x1427e86f0: freeze_threshold_+% and the ailment threshold's; the build-up of a chilled one lowers it).</summary>
    public static double FreezeThreshold(IReadOnlyDictionary<string, int> s, double maximumLife, int dexterity, int maximumEnergyShield, bool chilled)
    {
        int S(string id) => s.GetValueOrDefault(id);
        double flat = S("freeze_threshold_+") + S("ailment_threshold_+_per_dexterity") * dexterity
            + maximumEnergyShield * (S("add_%_maximum_energy_shield_to_freeze_threshold") + S("add_%_maximum_energy_shield_to_ailment_threshold")) / 100.0;
        double increase = S("freeze_threshold_+%") + S("ailment_threshold_+%");
        double faster = chilled ? Math.Max(0, 1 + S("freeze_buildup_+%_if_chilled") / 100.0) : 1;
        return Math.Max(1, (maximumLife + flat) * Math.Max(0, 1 + increase / 100) / Math.Max(0.01, faster));
    }

    // ---- Thorns -------------------------------------------------------------------------------------------------------

    static readonly Dictionary<string, Poe2OffenceCalc.DamageLayout> Layouts =
        new[] { "minimum", "maximum" }.SelectMany(m => Poe2OffenceCalc.Types.Select(t => Layout(m, t))).ToDictionary(l => l.Name);

    // thorns_minimum_physical_scaled_damage 0x1426a4b00, fire 0x1426a5ff0, cold 0x1426a75f0, lightning 0x1426a8bf0, chaos
    // 0x1426aa1f0; the layout gave the client's own results under the emulator (300 random tables each). No attack share.
    static Poe2OffenceCalc.DamageLayout Layout(string m, string type)
    {
        string[] others = [.. Poe2OffenceCalc.Types.Where(t => t != type)];
        string[] elemental = type is "fire" or "cold" or "lightning" ? ["combined_elemental_damage_+%"] : [];
        string[] increases = ["combined_all_damage_+%", "combined_hit_all_damage_+%", .. elemental, $"combined_{type}_damage_+%", "combined_thorns_all_damage_+%"];
        return new($"{m}_{type}", "", type, $"deal_no_thorns_{type}_damage", $"total_{type}_damage_permyriad_lost_to_conversion",
            others.ToDictionary(o => o, o => $"total_{o}_damage_permyriad_as_{type}"),
            [.. Poe2OffenceCalc.Types.Select(t => $"virtual_thorns_total_{m}_base_{t}_damage")],
            [$"thorns_total_{m}_added_physical_damage", .. Poe2OffenceCalc.Types.Skip(1).Select(t => $"global_total_{m}_added_{t}_damage")],
            null, "combined_all_added_damage_+%_final", increases, [.. increases.Select(i => i + "_final")], []);
    }

    /// <summary>Whether the stats give any thorns: a base damage of a type (the global added damage alone is none).</summary>
    public static bool HasThorns(IReadOnlyDictionary<string, int> s) =>
        Poe2OffenceCalc.Types.Any(t => s.GetValueOrDefault($"thorns_maximum_base_{t}_damage") > 0) || s.GetValueOrDefault("thorns_maximum_fire_damage_per_100_life") > 0
        || s.GetValueOrDefault("gain_maximum_physical_thorns_damage_equal_to_x%_of_maximum_life") > 0;

    /// <summary>The thorns' hit range of one type from the player's offence stats. The virtual bases are the plain
    /// thorns_minimum_base_X_damage (0x14267e0b0, without the shapeshift's shares of the life), and
    /// combined_thorns_all_damage_+% is thorns_damage_+% (0x1426c8f20, without its conditional ones).</summary>
    public static (int Minimum, int Maximum) Thorns(IReadOnlyDictionary<string, int> bag, string type) => Thorns(bag, type, null);

    internal static (int Minimum, int Maximum) Thorns(IReadOnlyDictionary<string, int> bag, string type, Protocol.Instance.SharedOffencePoe2? shared)
    {
        var t = new Dictionary<string, int>(bag, StringComparer.Ordinal);
        foreach (string m in new[] { "minimum", "maximum" })
            foreach (string x in Poe2OffenceCalc.Types)
                t[$"virtual_thorns_total_{m}_base_{x}_damage"] = bag.GetValueOrDefault($"thorns_{m}_base_{x}_damage")
                    // The share of the maximum life, to the nearest (0x14267e181, 0x14267e391).
                    + (x == "physical" ? (int)Math.Round(bag.GetValueOrDefault("maximum_life") * (long)bag.GetValueOrDefault($"gain_{m}_physical_thorns_damage_equal_to_x%_of_maximum_life") / 100.0, MidpointRounding.AwayFromZero) : 0);
        // "{0} to {1} Fire Thorns damage per 100 maximum Life": in the base, for whole hundreds (0x14267e4d0).
        if (type == "fire")
            foreach (string m in new[] { "minimum", "maximum" })
                t[$"virtual_thorns_total_{m}_base_fire_damage"] += bag.GetValueOrDefault("maximum_life") / 100 * bag.GetValueOrDefault($"thorns_{m}_fire_damage_per_100_life");
        t["combined_thorns_all_damage_+%"] = bag.GetValueOrDefault("thorns_damage_+%");
        // All types but fire have the same base stats, so with a shared table they are worked out together.
        var s = shared?.Of(t) ?? new Poe2OffenceStats(n => t.GetValueOrDefault(n));
        int low = Poe2OffenceCalc.Damage(Layouts[$"minimum_{type}"], s.Get);
        return (low, Math.Max(low, Poe2OffenceCalc.Damage(Layouts[$"maximum_{type}"], s.Get)));
    }
}
