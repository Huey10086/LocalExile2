namespace GameServer.Core.World;

/// <summary>
/// What a skill's hit is for the client's calculators (<see cref="Poe2OffenceConditions100"/>), as stats: the flag of each of its
/// ActiveSkillTypes (that table's FlagStat, build 27491293), its stat set's own flags, and what the client works out of them.
/// is_projectile (0x142707980): the set's base_is_projectile, or arrows from a bow; attack_is_melee (0x142707ab0): an attack that
/// is no projectile with a weapon that is not a ranged one, unarmed too. So Lightning Arrow's hits are a projectile's and no area
/// damage, although the skill has the type Area.
/// </summary>
public static class Poe2SkillFlags
{
    /// <summary>ActiveSkillType → the stat it sets, for those the damage, critical and speed calculators ask for.</summary>
    public static readonly IReadOnlyDictionary<string, string> OfType = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Attack"] = "skill_is_attack", ["Spell"] = "casting_spell", ["Projectile"] = "skill_is_projectile_skill",
        ["Area"] = "skill_is_area_skill", ["ShieldSkill"] = "skill_is_shield_skill", ["Melee"] = "skill_is_melee_skill",
        ["Strike"] = "skill_is_strike_skill", ["Physical"] = "skill_is_physical_skill", ["Fire"] = "skill_is_fire_skill",
        ["Cold"] = "skill_is_cold_skill", ["Lightning"] = "skill_is_lightning_skill", ["TriggeredByTrap"] = "skill_is_triggered_by_trap",
        ["Movement"] = "skill_is_movement_skill", ["Vaal"] = "skill_is_vaal_skill", ["Chaos"] = "skill_is_chaos_skill",
        ["Channel"] = "skill_is_channelled", ["Herald"] = "skill_is_herald_skill", ["ProjectileNumber"] = "skill_is_projectile_skill",
        ["Warcry"] = "is_warcry", ["Brand"] = "skill_is_brand_skill", ["AppliesCurse"] = "skill_is_curse",
        ["Banner"] = "skill_is_banner_skill", ["Slam"] = "skill_is_slam_skill", ["Hex"] = "skill_is_hex_skill",
        ["Mark"] = "skill_is_mark_skill", ["Link"] = "skill_is_link_skill", ["CrossbowSkill"] = "skill_is_crossbow_skill",
        ["Offering"] = "skill_is_offering_skill", ["Grenade"] = "skill_is_grenade_skill", ["CreatesFissure"] = "skill_is_fissure_skill",
        ["Bow"] = "skill_is_bow_skill", ["Spear"] = "skill_is_spear_skill", ["Plant"] = "skill_is_plant_skill",
        ["Fragment"] = "skill_is_fragment_skill", ["IceFragment"] = "skill_is_ice_fragment_skill", ["Bone"] = "skill_is_bone_skill",
        ["Detonator"] = "skill_is_detonator_skill", ["Persistent"] = "skill_is_persistent",
    };

    // The WieldableClasses with which attack_is_melee gives 1 for an attack that is no projectile (0: unarmed); the calculator
    // run for each class from 0 to 32.
    internal static readonly int[] Melee = [0, 1, 3, 4, 5, 8, 9, 10, 12, 14, 15, 16, 17, 20, 21, 26, 28, 29];

    /// <summary>Puts them into the stats of a hit. <paramref name="weapon"/>: the main hand's WieldableClasses row, 0 for none.</summary>
    public static void Apply(IDictionary<string, int> stats, IEnumerable<string>? types, IEnumerable<string> flags, int weapon)
    {
        foreach (string type in types ?? []) if (OfType.TryGetValue(type, out string? stat)) stats[stat] = 1;
        // A flag counts one in its stat's sum: a further set's -1 takes the main set's away (Falling Thunder's bolts, is_area_damage).
        foreach (string flag in flags) if (stats.TryGetValue(flag, out int v) ? v <= 0 : true) stats[flag] = v + 1;
        bool Has(string stat) => stats.TryGetValue(stat, out int v) && v != 0;
        bool projectile = !Has("is_not_projectile_override") && (Has("base_is_projectile") || Has("skill_can_fire_arrows") && weapon == Poe2Items.BowWieldable);
        stats["is_projectile"] = projectile ? 1 : 0;
        // 0x142781fa0: a stat set with is_hazard (a trap thrown, the field of Spearfield), or what a trap sets off.
        if (Has("is_hazard") || Has("skill_is_triggered_by_trap")) stats["damage_counts_as_hazard_damage"] = 1;
        // virtual_skill_is_detonator_skill's calculator: the type, or a node's word for fire areas that do not last.
        if (Has("skill_is_detonator_skill") || Has("non_persistent_area_fire_skills_are_detonators") && Has("skill_is_fire_skill")
            && Has("skill_is_area_skill") && !Has("skill_is_persistent")) stats["virtual_skill_is_detonator_skill"] = 1;
        stats["attack_is_melee"] = Has("attack_is_melee_override")
            || Has("skill_is_attack") && !projectile && !Has("attack_is_not_melee_override") && Melee.Contains(weapon) ? 1 : 0;
    }
}
