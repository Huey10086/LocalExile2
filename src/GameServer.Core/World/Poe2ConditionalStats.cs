namespace GameServer.Core.World;

/// <summary>
/// The player's stats that count only while a condition holds ("{0}% increased Armour while Bleeding"), outside the hit damage,
/// critical hit, accuracy and speed calculators (those are Poe2OffenceStats'). Each row is what a calculator of the 1.0 client
/// does with the stat (scripts/re/poe2/stat_conditions.py runs them): it adds the stat to the same sum as its plain counterpart
/// while the client's own state stat is not 0 (or, for <see cref="Row.Not"/>, while it is 0). The states are the session's
/// (InstanceSessionPoe2.PlayerStates.cs), under the client's names.
/// </summary>
public static class Poe2ConditionalStats
{
    /// <param name="Stat">The conditional stat.</param>
    /// <param name="Plain">The stat of the server's sums that it adds to.</param>
    /// <param name="State">The client's name of the condition.</param>
    /// <param name="Not">Whether it counts while the state does not hold.</param>
    /// <param name="Times">What one point is worth in <paramref name="Plain"/>.</param>
    /// <param name="Cap">The stat that says the most it adds in all.</param>
    /// <param name="Per">Whether it counts once for each of the state's number, at most <paramref name="Most"/> in all.</param>
    /// <param name="Of">With <paramref name="Per"/>: how much of the state's number one count is ("per 10 Dexterity").</param>
    /// <param name="Whole">Whether only whole counts matter; else the parts of one do too, and the result loses its fraction.</param>
    /// <param name="Fixed">Whether the state is a quantity of the character (attributes, what is worn) and not of the moment.</param>
    public sealed record Row(string Stat, string Plain, string State, bool Not = false, int Times = 1, bool Per = false, int Most = int.MaxValue,
        int Of = 1, bool Whole = true, bool Fixed = false, string? Cap = null);

    public const string Movement = "base_movement_velocity_+%";

    /// <summary>The evasion rating's "more" from stats (the client's combined_evasion_rating_+%_final has them as its inputs).</summary>
    public const string EvasionFinal = "combined_evasion_rating_+%_final";

    /// <summary>How much Corrupted Blood the player's hits removed recently: a number of the server's own, the client has no stat for it.</summary>
    public const string BloodRemoved = "corrupted_blood_removed_by_hits_recently";
    const string OwnCompanions = "number_of_own_companions_in_presence";
    const string LifeFlat = "base_life_regeneration_rate_per_minute", Sprinting = "is_sprinting", CorruptedItems = "number_of_equipped_corrupted_items";

    // In the skills' records, which follow when the condition comes or goes (InstanceSessionPoe2.ConditionalSpeedTick).
    const string Attack = "attack_speed_+%", Cast = "base_cast_speed_+%", Skill = "skill_speed_+%", Both = "attack_and_cast_speed_+%", AttackArea = "attack_area_of_effect_+%", Area = "base_skill_area_of_effect_+%",
        ManaEfficiency = "base_mana_cost_efficiency_+%", AttackEfficiency = "base_attack_skill_cost_efficiency_+%", Cost = "base_cost_+%";

    /// <summary>The mana cost's "more" from conditions (the client's calculator 0x142765e60 multiplies by it).</summary>
    public const string ManaCostFinal = "combined_mana_cost_+%_final";

    static readonly string[] Records = [Attack, Cast, Skill, Both, AttackArea, Area, ManaEfficiency, AttackEfficiency, Cost, ManaCostFinal, Poe2PassiveStats.MeleeRange];

    const string Armour = "physical_damage_reduction_rating_+%", Evasion = "evasion_rating_+%", ArmourEvasion = "evasion_and_physical_damage_reduction_rating_+%",
        Deflection = "deflection_rating_+%", LifeRate = "life_regeneration_rate_+%", LifePercent = "life_regeneration_rate_per_minute_%", ManaRate = "mana_regeneration_rate_+%",
        StunThreshold = "stun_threshold_+%", ShieldDelay = "energy_shield_delay_-%", Block = "block_chance_+%",
        Moving = "is_moving", Surrounded = "virtual_is_surrounded", HitTimes = "number_of_times_have_been_hit_recently", FullLife = "virtual_on_full_life",
        LowLife = "virtual_on_low_life", LifeFlask = "number_of_life_flasks_used_in_past_8_seconds", Totems = "number_of_active_totems",
        Ignited = "is_ignited", Channelling = "is_channelling", Rage = "effective_rage_for_per_rage_effects", StunnedRecently = "have_been_stunned_recently";

    public static readonly IReadOnlyList<Row> Rows =
    [
        // item_found_rarity_+% (0x142769e50)
        new(Poe2ItemFind.LowLifeFound, Poe2ItemFind.BaseFound, LowLife),
        // combined_armour_+% (0x14272a260)
        new("armour_+%_while_surrounded", Armour, Surrounded),
        new("armour_+%_while_stationary", Armour, Moving, Not: true),
        new("armour_+%_while_bleeding", Armour, "is_bleeding"),
        new("life_regeneration_rate_+%_per_hazard_triggered_last_8_seconds_up_to_30%", LifeRate, "number_of_hazard_triggered_last_8_seconds", Per: true, Most: 30),
        new("mana_regeneration_rate_+%_per_hazard_triggered_last_8_seconds_up_to_30%", ManaRate, "number_of_hazard_triggered_last_8_seconds", Per: true, Most: 30),
        new("additional_maximum_all_elemental_resistances_%_while_totem_active", "additional_maximum_all_elemental_resistances_%", Totems),
        new("armour_and_evasion_rating_+%_per_active_totem_in_presence", ArmourEvasion, "number_of_active_totems_in_presence", Per: true),
        // By their texts: "if you've Blocked a Hit with a Blocking Skill Recently", "for each time you've Blocked in the past 10 seconds" (its id says 4).
        new("block_chance_+%_if_blocked_with_active_block_recently", Block, "have_blocked_with_active_block_recently"),
        new("movement_speed_+%_for_4_seconds_on_block", Movement, "times_blocked_in_past_10_seconds", Per: true),
        // "per Glory consumed for 6 seconds, up to 60%": the text's cap, the id says 100.
        new("%_attack_damage_per_glory_consumed_for_6_seconds_up_to_100", "attack_damage_+%", "glory_consumed_in_past_6_seconds", Per: true, Most: 60),
        new("damage_penetrates_x%_of_elemental_resistances_per_glory_skill_used_in_last_6_seconds", "base_penetrate_elemental_resistances_%", "number_of_glory_skills_used_in_last_6_seconds", Per: true),
        new("armour_+%_while_ignited", Armour, Ignited),
        new("physical_damage_reduction_rating_while_frozen", "base_physical_damage_reduction_rating", "is_frozen"),
        // By their texts: "for Attacks per Enemy you've Ignited in the past 8 seconds, up to 40%", "Skill Effect Duration per Enemy you've Frozen ...".
        new("attack_area_of_effect_+%_per_enemy_ignited_last_8_seconds", AttackArea, "enemies_ignited_in_past_8_seconds", Per: true, Most: 40),
        new("armour_+%_if_consumed_endurance_charge_in_past_8_seconds", Armour, "number_of_endurance_charges_consumed_in_past_8_seconds"),
        new("armour_+%_if_have_been_hit_recently", Armour, HitTimes),
        new("armour_+%_if_hit_enemy_with_melee_attack_recently", Armour, "have_hit_with_melee_attack_recently"),
        new("armour_+%_if_you_havent_been_hit_recently", Armour, HitTimes, Not: true),
        // By the weapon held. Inferred: no calculator of the client reads the accuracy ones; their text says "with Quarterstaves".
        new("armour_evasion_energy_shield_+%_while_wielding_quarterstaff", "global_armour_evasion_energy_shield_+%", "wielding_quarterstaff"),
        new("armour_evasion_energy_shield_+%_while_channelling", "global_armour_evasion_energy_shield_+%", Channelling),
        new("quarterstaff_accuracy_rating_+%", "accuracy_rating_+%", "wielding_quarterstaff"),
        new("spear_accuracy_rating_+%", "accuracy_rating_+%", "wielding_spear"),
        new("bow_accuracy_rating_+%", "accuracy_rating_+%", "wielding_bow"),
        new("armour_+%_per_rage", Armour, Rage, Per: true),
        new("stun_threshold_+%_per_rage", StunThreshold, Rage, Per: true),
        // combined_armour_and_evasion_rating_+%
        new("armour_evasion_+%_while_leeching", ArmourEvasion, "is_leeching"),
        new("armour_and_evasion_on_low_life_+%", ArmourEvasion, LowLife),
        // combined_evasion_rating_+% (0x1427258b0)
        new("evasion_rating_+%_while_moving", Evasion, Moving),
        new("evasion_rating_+%_if_sprinting", Evasion, "is_sprinting"),
        // Affinities of Pale Sovereign's Demand (0x142724e80, 0x142653330, 0x142799050; the ally's life by its text).
        new("evasion_rating_+_if_you_have_deflected_a_hit_recently", "base_evasion_rating", "number_of_times_have_deflected_a_hit_recently"),
        new("evasion_rating_+_per_50_lightning_damage_taken_from_enemy_hits_recently", "base_evasion_rating", "lightning_damage_taken_from_enemy_hits_recently", Per: true, Of: 50),
        new("mana_regeneration_rate_+%_per_10%_missing_mana", ManaRate, "amount_of_missing_10%_mana_chunks", Per: true),
        new("mana_regeneration_rate_+%_while_ally_in_presence", ManaRate, "number_of_allies_in_presence"),
        new("life_regeneration_rate_per_minute_%_while_ally_in_presence", LifePercent, "number_of_allies_in_presence"),
        new("energy_shield_recharge_rate_+%_per_5%_missing_energy_shield", "energy_shield_recharge_rate_+%", "amount_of_missing_5%_energy_shield_chunks", Per: true),
        new("evasion_rating_+%_when_recently_broken_stealth", Evasion, "has_broken_stealth_recently"),
        new("deflection_rating_%_of_evasion_rating_if_broken_stealth_recently", "base_deflection_rating_%_of_evasion_rating", "has_broken_stealth_recently"),
        new("energy_shield_delay_-%_if_stealth_broken_recently", ShieldDelay, "has_broken_stealth_recently"),
        new("energy_shield_recharge_rate_+%_while_in_stealth", "energy_shield_recharge_rate_+%", "in_stealth"),
        new("mana_regeneration_+%_while_in_stealth", ManaRate, "in_stealth"),
        // Inferred, as the accuracy ones: no calculator reads the critical damage bonuses named after a weapon.
        new("spear_critical_strike_multiplier_+", "attack_critical_strike_multiplier_+", "wielding_spear"),
        new("bow_critical_strike_multiplier_+", "attack_critical_strike_multiplier_+", "wielding_bow"),
        new("quarterstaff_critical_strike_multiplier_+", "attack_critical_strike_multiplier_+", "wielding_quarterstaff"),
        new("critical_strike_multiplier_with_dagger_+", "attack_critical_strike_multiplier_+", "wielding_dagger"),
        // skill_area_of_effect_+% has it among its increases.
        new("area_of_effect_+%_if_enemy_stunned_with_two_handed_melee_weapon_recently", Area, "enemy_stunned_with_two_handed_melee_weapon_recently"),
        new("regenerate_%_life_over_1_second_when_stunned", LifePercent, "stunned_in_the_past_second", Times: 60),   // per minute
        new("crossbow_critical_strike_multiplier_+", "attack_critical_strike_multiplier_+", "wielding_crossbow"),
        new("evasion_rating_+%_while_surrounded", Evasion, Surrounded),
        new("evasion_rating_+%_per_rage", Evasion, Rage, Per: true),
        new("evasion_+%_per_10_intelligence", Evasion, "intelligence", Per: true, Of: 10, Fixed: true),
        new("evasion_+%_if_hit_recently", Evasion, HitTimes),
        new("evasion_rating_+%_if_have_not_been_hit_recently", Evasion, HitTimes, Not: true),
        new("evasion_rating_+%_if_you_have_hit_an_enemy_recently", Evasion, "have_hit_an_enemy_recently"),
        new("evasion_rating_+%_while_you_have_energy_shield", Evasion, "currently_has_no_energy_shield", Not: true),
        new("evasion_rating_+%_when_on_full_life", Evasion, FullLife),
        new("evasion_rating_+%_if_used_life_flask_in_past_8_seconds", Evasion, LifeFlask),
        new("evasion_rating_+%_when_on_low_life", Evasion, LowLife),
        new("evasion_rating_+%_if_you_dodge_rolled_recently", Evasion, "have_dodge_rolled_recently"),
        // combined_evasion_rating_+%_final
        new("double_evasion_rating_if_you_havent_been_hit_recently", EvasionFinal, HitTimes, Not: true, Times: 100),
        new("double_evasion_rating_while_sprinting", EvasionFinal, Sprinting, Times: 100),
        // Runic Ward: combined_ward_regeneration_rate_+% (0x142658770), combined_armour_and_evasion_rating_+%, virtual_stun_threshold and
        // deflection_rating (whole tens). The attack speed and the damage while missing it are Poe2OffenceConditions100's.
        new("ward_regeneration_rate_+%_while_sprinting", "ward_regeneration_rate_+%", Sprinting),
        new("ward_regeneration_rate_+%_if_have_crit_recently", "ward_regeneration_rate_+%", "have_crit_recently"),
        new("armour_and_evasion_rating_+%_while_on_low_ward", ArmourEvasion, "on_low_ward"),
        new("stun_threshold_+_per_10_maximum_ward", "stun_threshold_+", "maximum_ward", Per: true, Of: 10),
        new("+_deflection_rating_per_10_maximum_ward", "additional_deflection_rating", "maximum_ward", Per: true, Of: 10),
        // total_base_armour_not_from_item_defence (0x142728590)
        new("gain_armour_equal_to_strength", "base_physical_damage_reduction_rating", "strength", Per: true, Fixed: true),
        new("block_chance_+X%_per_100_base_armour_on_armours", Block, "base_armour_on_equipped_armour_items", Per: true, Of: 100, Fixed: true),
        new("fire_and_cold_resist_+_per_equipped_item_with_a_lightning_resistance_mod", "fire_and_cold_damage_resistance_%", "number_of_equipped_items_with_lightning_resistance_mods", Per: true, Fixed: true),   // 0x142720106
        new("cold_and_lightning_resist_+_per_equipped_item_with_a_fire_resistance_mod", "cold_and_lightning_damage_resistance_%", "number_of_equipped_items_with_fire_resistance_mods", Per: true, Fixed: true),   // 0x1427204e4
        new("fire_and_lightning_resist_+_per_equipped_item_with_a_cold_resistance_mod", "fire_and_lightning_damage_resistance_%", "number_of_equipped_items_with_cold_resistance_mods", Per: true, Fixed: true),
        // 0x14264a567, a percent of it
        new("gain_maximum_energy_shield_equal_to_%_total_strength_requirement_of_equipped_armour_items", "base_maximum_energy_shield", "total_strength_requirement_of_equipped_armour_items", Per: true, Of: 100, Whole: false, Fixed: true),
        new("armour_+_per_1_spirit", "base_physical_damage_reduction_rating", "spirit", Per: true, Fixed: true),
        new("armour_%_also_applies_to_chaos_damage_while_at_full_es", "base_armour_%_applies_to_chaos_damage", "on_full_energy_shield"),
        // deflection_rating
        new("deflection_rating_+%_while_surrounded", Deflection, Surrounded),
        new("deflection_rating_+%_while_moving", Deflection, Moving),
        // uncapped_block_%
        new("additional_block_%_per_10%_current_mana", "additional_block_%", "amount_of_10%_mana_chunks", Per: true),   // 0x14263b1ec
        new("block_chance_+%_while_surrounded", Block, Surrounded),
        new("block_chance_+%_while_sprinting", Block, Sprinting),
        // stable_combined_attack_speed_+%, virtual_skill_speed_+%, stable_skill_area_of_effect_+%, combined_global_accuracy_rating_+
        new("attack_speed_+%_per_10_dex", "attack_speed_+%", "dexterity", Per: true, Of: 10, Fixed: true),
        new("attack_speed_+%_per_20_dex", "attack_speed_+%", "dexterity", Per: true, Of: 20, Fixed: true),
        // main_hand_total_maximum_added_lightning_damage (0x1426772c0): whole twenties
        new("minimum_added_lightning_damage_to_attacks_per_20_intelligence", "attack_minimum_added_lightning_damage", "intelligence", Per: true, Of: 20, Fixed: true),
        new("maximum_added_lightning_damage_to_attacks_per_20_intelligence", "attack_maximum_added_lightning_damage", "intelligence", Per: true, Of: 20, Fixed: true),
        // spell_damage_+%_from_iron_will (0x14276a690), projectile_attack_damage_+%_from_iron_grip (0x14276a5f0): whole twos
        new("keystone_iron_will", "spell_damage_+%", "strength", Per: true, Of: 2, Fixed: true),
        new("keystone_iron_grip", "projectile_attack_damage_+%", "strength", Per: true, Of: 2, Fixed: true),
        new("chaos_damage_+%_per_equipped_corrupted_item", "chaos_damage_+%", CorruptedItems, Per: true, Fixed: true),
        new("skill_speed_+%_per_equipped_corrupted_item", "skill_speed_+%", CorruptedItems, Per: true, Fixed: true),
        new("attack_area_of_effect_+%_per_10_int", "attack_area_of_effect_+%", "intelligence", Per: true, Of: 10, Whole: false, Fixed: true),
        new("accuracy_rating_+_per_evasion_rating_on_helmet", "accuracy_rating", "base_helmet_evasion_rating", Per: true, Fixed: true),
        // combined_life_regeneration_rate_+%, total_base_life_regeneration_rate_per_minute_%
        new("life_regeneration_rate_per_minute_%_when_on_low_life", LifePercent, LowLife),
        new("life_regeneration_rate_+%_while_stationary", LifeRate, Moving, Not: true),
        new("life_regeneration_rate_+%_while_moving", LifeRate, Moving),
        new("life_regeneration_rate_+%_per_soul_eater_stack", LifeRate, "num_soul_eater_stacks", Per: true),   // 0x142650d33
        new("life_regeneration_rate_+%_while_on_low_life", LifeRate, LowLife),
        new("life_regeneration_rate_+%_while_ignited", LifeRate, Ignited),
        new("life_regeneration_rate_+%_if_used_life_flask_in_past_8_seconds", LifeRate, LifeFlask),
        new("life_regeneration_rate_+%_while_using_life_flask", LifeRate, "using_life_flask"),   // 0x1426509be
        // Inferred from the text: no calculator has it.
        new("recover_%_life_per_minute_while_you_have_picked_up_a_remnant_recently", LifePercent, "have_picked_up_a_remnant_recently"),
        new("life_regeneration_rate_per_minute_%_while_stationary", LifePercent, Moving, Not: true),
        new("life_regeneration_rate_per_minute_%_while_affected_by_damaging_ailment", LifePercent, "virtual_has_a_damaging_ailment"),
        new("life_regeneration_rate_per_minute_%_if_have_been_hit_recently", LifePercent, HitTimes),
        new("life_regenerate_rate_per_second_%_while_totem_active", LifePercent, Totems, Times: 60),
        new("life_regeneration_per_minute_%_while_ignited", LifePercent, Ignited),
        new("life_regeneration_rate_per_minute_%_if_used_life_flask_in_past_10_seconds", LifePercent, "life_flask_used_in_the_past_10_seconds"),
        new("life_regeneration_rate_per_minute_%_while_surrounded", LifePercent, Surrounded),
        // total_base_life_regeneration_rate_per_minute
        new("base_life_regeneration_rate_per_minute_per_10_intelligence", LifeFlat, "intelligence", Per: true, Of: 10, Fixed: true),
        new("base_life_regeneration_rate_per_minute_per_rage", LifeFlat, Rage, Per: true),   // 0x14264e724
        new("life_regeneration_rate_per_minute_if_cast_spell_recently", LifeFlat, "have_cast_spell_recently"),   // 0x14264e4bb
        new("life_regeneration_per_minute_per_10_corrupted_blood_removed_by_hits_recently", LifeFlat, BloodRemoved, Per: true, Of: 10),
        new("life_regeneration_per_minute_per_maximum_energy_shield", LifeFlat, "maximum_energy_shield", Per: true),
        // combined_mana_regeneration_rate_+% (0x142653330)
        new("mana_regeneration_rate_+%_per_10_reserved_spirit", ManaRate, "spirit_reserved", Per: true, Of: 10),
        new("mana_regeneration_rate_+%_while_stationary", ManaRate, Moving, Not: true),
        new("mana_regeneration_rate_+%_while_moving", ManaRate, Moving),
        new("mana_regeneration_rate_+%_while_not_on_low_mana", ManaRate, "on_low_mana", Not: true),
        new("mana_regeneration_rate_+%_while_shocked", ManaRate, "is_shocked"),
        new("mana_regeneration_rate_+%_on_full_life", ManaRate, "on_full_life"),
        new("life_and_mana_regeneration_rate_+%", LifeRate, "always"), new("life_and_mana_regeneration_rate_+%", ManaRate, "always"),   // 0x1426507e0
        new("mana_regeneration_rate_+%_if_crit_recently", ManaRate, "have_crit_recently"),
        new("mana_regeneration_rate_+%_if_enemy_shocked_recently", ManaRate, "number_of_enemies_shocked_recently"),
        // virtual_stun_threshold_+% (0x1427e0150)
        new("stun_threshold_+%_when_not_stunned_recently", StunThreshold, StunnedRecently, Not: true),
        new("stun_threshold_+%_if_stunned_recently", StunThreshold, StunnedRecently),
        new("damage_+%_while_blade_pillar_in_presence", "damage_+%", "number_of_blade_pillars_in_presence"),
        new("parry_stun_threshold_+%_during_parry", StunThreshold, "is_parrying"), new("parry_evasion_rating_+%_during_parry", Evasion, "is_parrying"),
        new("parry_movement_speed_+%_if_youve_parried_recently", Movement, "have_successfully_parried_recently"),
        new("parry_attack_speed_+%_if_youve_parried_recently", Attack, "have_successfully_parried_recently"),
        new("stun_threshold_+%_during_empowered_attacks", StunThreshold, "in_empowered_attack"),
        new("stun_threshold_+%_while_channelling", StunThreshold, Channelling),
        new("stun_threshold_+%_when_on_full_life", StunThreshold, FullLife),
        new("stun_threshold_+%_for_each_time_hit_recently_up_to_100%", StunThreshold, HitTimes, Per: true, Most: 100),
        new("stun_threshold_+%_per_number_of_times_stunned_recently", StunThreshold, "number_of_times_stunned_recently", Per: true),
        new("stun_and_ailment_threshold_+%_while_surrounded", StunThreshold, Surrounded),
        new("stun_and_ailment_threshold_+%_while_surrounded", "ailment_threshold_+%", Surrounded),
        // virtual_energy_shield_delay_-%, virtual_energy_shield_recharge_rate_+%
        new("energy_shield_delay_-%_when_not_on_full_life", ShieldDelay, FullLife, Not: true),
        // The player's recoveries: "if you've used a Mana (Life) Flask in the past 8 seconds", "while using a Charm".
        new("mana_recovery_rate_+%_if_used_mana_flask_in_past_8_seconds", "mana_recovery_rate_+%", "number_of_mana_flasks_used_in_past_8_seconds"),
        new("leech_amount_+%_if_used_life_flask_in_past_8_seconds", "base_life_leech_amount_+%", LifeFlask),
        new("flask_life_and_mana_recovery_+%_while_using_charm", "flask_life_and_mana_to_recover_+%", "using_charm"),
        new("evasion_rating_+%_if_energy_shield_recharge_started_in_past_2_seconds", Evasion, "energy_shield_recharge_started_in_past_2_seconds"),
        // The sums the player's own effects ask for (InstanceSessionPoe2.PlayerAilments.cs OnSelf; slow_potency_+%, 0x1427929c0).
        new("shock_duration_on_self_+%_while_totem_active", "self_shock_duration_+%", Totems), new("ignite_duration_on_self_+%_while_totem_active", "self_ignite_duration_+%", Totems),
        new("chill_duration_on_self_+%_while_totem_active", "self_chill_duration_+%", Totems), new("slow_potency_+%_while_totem_active", "base_slow_potency_+%", Totems),
        // By what is worn, the attributes and the supports socketed (0x142728590, 0x142724e80, 0x1427dfb10, 0x14274e8b0, 0x142751960,
        // 0x1426aec40, 0x14271da10, 0x14271df60, 0x14271e5c0, 0x14271eb00, 0x14274f490, 0x1427512f0, 0x14274fe60).
        new("armour_+_per_1_boots_energy_shield", "base_physical_damage_reduction_rating", "base_boots_maximum_energy_shield", Per: true, Fixed: true),
        new("armour_+_from_%_strength_requirements_from_boots_gloves_helmets", "base_physical_damage_reduction_rating",
            "base_strength_requirement_on_equipped_boots_gloves_and_helmet", Per: true, Of: 100, Whole: false, Fixed: true),
        new("evasion_rating_+_per_1_armour_on_gloves", "base_evasion_rating", "base_gloves_armour", Per: true, Fixed: true),
        new("evasion_rating_+_per_1_helmet_energy_shield", "base_evasion_rating", "base_helmet_maximum_energy_shield", Per: true, Fixed: true),
        new("add_%_base_armour_on_equipment_to_stun_threshold", "stun_threshold_+", "base_armour_on_equipped_armour_items", Per: true, Of: 100, Whole: false, Fixed: true),
        new("immune_to_bleeding_if_helmet_grants_higher_armour_than_evasion", "immune_to_bleeding", "helmet_armour_above_evasion", Fixed: true),
        new("immune_to_poison_if_helmet_grants_higher_evasion_than_armour", "immune_to_poison", "helmet_evasion_above_armour", Fixed: true),
        new("damage_+%_per_5_of_your_lowest_attribute", "damage_+%", "lowest_attribute", Per: true, Of: 5, Fixed: true),
        new("additional_maximum_all_elemental_resistances_%_if_at_least_5_red_green_blue_supports_socketed", "additional_maximum_all_elemental_resistances_%", "at_least_5_supports_of_each_colour", Fixed: true),
        new("maximum_fire_resistance_+%_if_at_least_5_red_supports_socketed", "base_maximum_fire_damage_resistance_%", "at_least_5_red_supports", Fixed: true),
        new("maximum_cold_resistance_+%_if_at_least_5_blue_supports_socketed", "base_maximum_cold_damage_resistance_%", "at_least_5_blue_supports", Fixed: true),
        new("maximum_lightning_resistance_+%_if_at_least_5_green_supports_socketed", "base_maximum_lightning_damage_resistance_%", "at_least_5_green_supports", Fixed: true),
        new("immune_to_ignite_if_majority_red_supports_socketed", "base_cannot_be_ignited", "most_supports_red", Fixed: true),
        new("immune_to_shock_if_majority_green_supports_socketed", "base_cannot_be_shocked", "most_supports_green", Fixed: true),
        new("immune_to_chill_if_majority_blue_supports_socketed", "base_cannot_be_chilled", "most_supports_blue", Fixed: true),
        // By their texts: no calculator reads these two.
        new("attack_damage_+%_when_no_remaining_life_flask_uses", "attack_damage_+%", "have_no_life_flask_uses"),
        new("attack_damage_+%_for_4_seconds_on_cast", "attack_damage_+%", "num_unique_spells_cast_recently"),
        new("recover_%_mana_per_minute_while_you_have_picked_up_a_remnant_recently", "mana_regeneration_rate_per_minute_%", "have_picked_up_a_remnant_recently"),
        // The lowest of a piece's own two defences.
        new("stun_threshold_+_from_lowest_of_base_helmet_evasion_rating_and_armour", "stun_threshold_+", "lowest_of_base_helmet_evasion_rating_and_armour", Per: true, Fixed: true),
        new("ailment_threshold_+_from_lowest_of_base_boots_evasion_rating_and_armour", "ailment_threshold_+", "lowest_of_base_boots_evasion_rating_and_armour", Per: true, Fixed: true),
        // cannot_be_ignited (0x14274f040), cannot_be_chilled (0x14274fad0), cannot_be_frozen (0x1427504a0), immune_to_shock (0x1427512f0),
        // virtual_immune_to_bleeding (0x14274e8b0), virtual_energy_shield_delay_-% (0x142798b10) and _recharge_rate_+% (0x142799050).
        new("immune_to_ignite_while_archon", "base_cannot_be_ignited", "have_archon"),
        new("immune_to_freeze_chill_while_archon", "base_cannot_be_chilled_or_frozen", "have_archon"),
        new("immune_to_shock_while_archon", "base_cannot_be_shocked", "have_archon"),
        new("immune_to_bleeding_while_archon", "immune_to_bleeding", "have_archon"),
        new("energy_shield_delay_-%_while_affected_by_archon", ShieldDelay, "have_archon"),
        new("energy_shield_recharge_rate_+%_while_affected_by_archon", "energy_shield_recharge_rate_+%", "have_archon"),
        new("energy_shield_delay_-%_if_stunned_recently", ShieldDelay, StunnedRecently),
        new("energy_shield_recharge_rate_+%_if_blocked_recently", "energy_shield_recharge_rate_+%", "have_blocked_recently"),
        // the resistances' additions
        new("fire_damage_resistance_%_while_totem_active", "base_fire_damage_resistance_%", Totems),
        new("cold_damage_resistance_%_while_totem_active", "base_cold_damage_resistance_%", Totems),
        new("lightning_damage_resistance_%_while_totem_active", "base_lightning_damage_resistance_%", Totems),
        new("chaos_damage_resistance_%_while_totem_active", "base_chaos_damage_resistance_%", Totems),
        new("base_maximum_fire_damage_resistance_%_while_ignited", "base_maximum_fire_damage_resistance_%", Ignited),
        new("fire_damage_resistance_%_when_on_low_life", "base_fire_damage_resistance_%", LowLife),
        new("base_chaos_damage_resistance_%_per_equipped_corrupted_item", "base_chaos_damage_resistance_%", CorruptedItems, Per: true, Fixed: true),
        // damage_removed_from_mana_before_life_% (0x142780800)
        new("damage_removed_from_mana_before_life_%_if_used_mana_flask_in_past_8_seconds", "base_damage_removed_from_mana_before_life_%", "number_of_mana_flasks_used_in_past_8_seconds"),
        // armour_%_applies_to_fire_cold_lightning_damage
        new("x%_of_armour_applies_to_elemental_damage_while_totem_active", "armour_%_applies_to_fire_cold_lightning_damage", Totems),
        // combined_movement_speed_+% (0x14263dc90): in the sheet, for the client walks with it
        new("movement_speed_+%_while_you_have_energy_shield", Movement, "currently_has_no_energy_shield", Not: true),
        new("movement_speed_+%_if_enemy_killed_recently", Movement, "have_killed_recently"),
        new("movement_speed_+%_if_pinned_enemy_recently", Movement, "have_pinned_an_enemy_recently"),
        // "Gain 0% to {0}% increased Movement Speed at random when Hit, until Hit again": the last hit's roll in percent (ours).
        new("maximum_random_movement_velocity_+%_when_hit", Movement, "random_movement_speed_share", Per: true, Of: 100, Whole: false),
        // "Alternating every 5 seconds": the armour first (ours).
        new("has_alternating_armour_and_evasion_+%", Armour, "alternates_to_evasion", Not: true), new("has_alternating_armour_and_evasion_+%", Evasion, "alternates_to_evasion"),
        new("movement_speed_+%_if_used_a_mark_recently", Movement, "have_used_a_mark_recently"),
        new("movement_speed_+%_while_surrounded", Movement, Surrounded),
        new("movement_speed_+%_while_in_stealth", Movement, "in_stealth"),
        new("movement_speed_+%_while_using_charm", Movement, "using_charm"),
        new("movement_speed_+%_while_dual_wielding", Movement, "object_is_dual_wielding"),
        new("movement_velocity_+%_when_on_low_life", Movement, LowLife),
        new("movement_velocity_+%_when_on_full_life", Movement, FullLife),
        new("resist_all_elements_%_per_power_charge", "base_resist_all_elements_%", "current_power_charges", Per: true),
        new("movement_velocity_+%_per_frenzy_charge", Movement, "current_frenzy_charges", Per: true),
        new("area_of_effect_+%_while_totem_active", Area, Totems),
        new("skill_area_of_effect_+%_if_used_from_readied", Area, "is_readied_or_skill_used_from_readied"),       // by its text
        // leech_amount_+%, virtual_bleeding_effect_+%, virtual_energy_generated_+%, virtual_impale_magnitude_+%.
        new("base_leech_amount_+%_if_used_from_readied", "base_leech_amount_+%", "is_readied_or_skill_used_from_readied"),
        new("base_bleeding_effect_+%_if_used_from_readied", "base_bleeding_effect_+%", "is_readied_or_skill_used_from_readied"),
        new("energy_generated_+%_if_crit_recently", "energy_generated_+%", "have_crit_recently"),
        new("impale_magnitude_+%_per_impale_extracted_last_8_seconds_up_to_40%", "impale_magnitude_+%", "number_of_impales_extracted_in_past_8_seconds", Per: true, Most: 40),
        new("parry_heavy_stun_poise_decay_rate_+%_if_youve_successfully_parried_recently", "heavy_stun_poise_decay_rate_+%", "have_successfully_parried_recently"),
        new("area_of_effect_+%_while_you_have_arcane_surge", Area, "has_arcane_surge"),
        new("skill_area_of_effect_+%_if_enemy_killed_recently", Area, "have_killed_recently"),
        new("area_of_effect_+%_if_have_stunned_an_enemy_recently", Area, "have_stunned_an_enemy_recently"),
        // While a companion is in the Presence (the client's virtual_..._from_presence_of_companion, 0x142801c60 to 0x142801e40)
        new("attack_speed_+%_while_in_presence_of_companion", Attack, OwnCompanions),
        new("global_armour_evasion_energy_shield_while_in_presence_of_companion_+%", "global_armour_evasion_energy_shield_+%", OwnCompanions),
        new("life_recovery_rate_while_in_presence_of_companion_+%", "life_recovery_rate_+%", OwnCompanions),
        new("block_chance_+%_while_companion_in_presence", Block, OwnCompanions),
        new("mana_recovery_rate_+%_while_companion_in_presence", "mana_recovery_rate_+%", OwnCompanions),   // 0x1428020f7
        // combined_attack_speed_+%
        new("attack_speed_+%_if_used_flask_in_past_8_seconds", Attack, "virtual_number_of_flasks_used_in_past_8_seconds"),
        new("attack_speed_+%_while_totem_active", Attack, Totems),
        new("attack_speed_+%_if_rare_or_unique_enemy_nearby", Attack, "rare_or_unique_enemy_in_presence"),
        new("attack_speed_+%_if_have_been_hit_recently", Attack, HitTimes),
        new("attack_speed_+%_while_leeching", Attack, "is_leeching"),
        new("attack_speed_+%_per_enemy_in_close_range", Attack, "number_of_enemies_in_close_range", Per: true),
        new("attack_speed_+%_if_enemy_killed_recently", Attack, "have_killed_recently"),
        new("attack_speed_+%_while_surrounded", Attack, Surrounded),
        new("attack_speed_+%_while_not_on_low_mana", Attack, "on_low_mana", Not: true),
        // The text says per 20 Dexterity; the client's own calculator (stable_combined_attack_speed_+%) steps every 25: 24 gives none, 25 one, 300 twelve.
        new("attack_speed_+%_per_20_dex_up_to_12%", Attack, "twenty_fives_of_dexterity", Per: true, Most: 12),
        new("sword_notable_attack_speed_+%_per_enemy_killed_recently_with_cap", Attack, "enemies_killed_recently_with_a_sword", Per: true, Cap: "sword_notable_attack_speed_+%_per_enemy_killed_recently_cap"),
        // Read by no calculator; by their text (inferred: in the attacks' one sum of area).
        new("sword_notable_area_of_effect_+%_per_enemy_killed_recently_with_cap", AttackArea, "enemies_killed_recently_with_a_sword", Per: true, Cap: "sword_notable_area_of_effect_+%_per_enemy_killed_recently_cap"),
        new("attack_and_cast_speed_+%_on_placing_totem", Both, "have_summoned_a_totem_recently"),
        new("cast_speed_+%_for_4_seconds_on_attack", Cast, "have_attacked_recently"),
        // intermediary_combined_cast_speed_+%
        new("cast_speed_+%_when_on_full_life", Cast, FullLife),
        new("cast_speed_+%_when_on_low_life", Cast, LowLife),
        new("cast_speed_+%_while_ignited", Cast, Ignited),
        new("cast_speed_+%_while_chilled", Cast, "is_chilled"),
        new("cast_speed_+%_while_on_full_mana", Cast, "on_full_mana"),
        new("cast_speed_+%_if_have_crit_recently", Cast, "have_crit_recently"),
        new("cast_speed_+%_if_you_have_used_a_mana_flask_in_past_8_seconds", Cast, "number_of_mana_flasks_used_in_past_8_seconds"),
        new("cast_speed_+%_per_num_unique_spells_cast_in_last_8_seconds", Cast, "num_unique_spells_cast_in_last_8_seconds", Per: true),
        new("cast_speed_+%_per_spell_echoed_recently_up_to_30%", Cast, "number_of_spells_echoed_recently", Per: true, Most: 30),
        new("cast_speed_+%_per_num_unique_spells_cast_recently", Cast, "num_unique_spells_cast_recently", Per: true),
        // The text says "during any Flask Effect"; the calculator (0x142712150) counts it with using_mana_flask, and only with that.
        new("cast_speed_+%_during_mana_flask_effect", Cast, "using_mana_flask"),
        new("attack_speed_+%_while_missing_ward", Attack, "missing_ward"),
        new("attack_speed_+%_if_have_blocked_recently", Attack, "have_blocked_recently"),
        // combined_mana_cost_efficiency_+% (0x142766900), cost_+% (0x1427659c0: whole 200s)
        new("mana_cost_efficiency_+%_if_dodge_rolled_recently", ManaEfficiency, "have_dodge_rolled_recently"),
        // Inferred: no calculator of the client reads it; the reverse of the one above.
        new("mana_cost_efficiency_+%_if_not_dodge_rolled_recently", ManaEfficiency, "have_dodge_rolled_recently", Not: true),
        new("life_regeneration_per_minute_%_if_used_a_command_skill_recently", LifePercent, "have_used_a_command_skill_recently"),
        new("base_mana_cost_efficiency_+%_while_on_low_mana", ManaEfficiency, "on_low_mana"),
        new("attack_mana_cost_efficiency_+%_if_used_mana_flask_in_past_8_seconds", AttackEfficiency, "number_of_mana_flasks_used_in_past_8_seconds"),
        new("mana_cost_+%_per_200_mana_spent_recently", Cost, "total_mana_spent_recently", Per: true, Of: 200),
        // The Crystalline Phylactery's "50% more Mana Cost of Skills if you have no Energy Shield" (0x142765f0f).
        new("lich_mana_cost_+%_final_if_you_have_no_energy_shield", ManaCostFinal, "currently_has_no_energy_shield"),
        // No calculator has it: "to Melee Strike Range", as melee_range_+_with_sword's text (inferred).
        new("melee_strike_range_+_if_youve_dealt_projectile_attack_hit_recently", Poe2PassiveStats.MeleeRange, "have_hit_with_projectile_attack_damage_in_past_8_seconds"),
        // virtual_skill_speed_+%
        new("skill_speed_+%_while_on_full_mana", Skill, "on_full_mana"),
        new("skill_speed_+%_while_in_storm_skills_you_use_yourself", Skill, "you_are_inside_X_of_your_storms"),
        new("skill_speed_+%_if_consumed_frenzy_charge_recently", Skill, "number_of_frenzy_charges_consumed_recently"),
        new("skill_speed_+%_if_consumed_frenzy_charge_in_past_8_seconds", Skill, "number_of_frenzy_charges_consumed_in_past_8_seconds"),
    ];

    static readonly Row[] FixedRows = [.. Rows.Where(r => r.Fixed)];
    static readonly ILookup<string, Row> ByStat = Rows.ToLookup(r => r.Stat, StringComparer.Ordinal);

    /// <summary>The rows of the conditional stats among <paramref name="stats"/> that change the skills' records.</summary>
    public static List<(Row Row, int Value)> OfRecords(IReadOnlyDictionary<string, int> stats) =>
        [.. stats.Where(s => s.Value != 0).SelectMany(s => ByStat[s.Key].Where(r => !r.Fixed && Records.Contains(r.Plain))
            .Select(r => (r.Cap is { } cap ? r with { Most = stats.GetValueOrDefault(cap) } : r, s.Value)))];

    /// <summary>The rows of the conditional stats among <paramref name="stats"/>: movement's, or all the others but the records'.</summary>
    public static List<(Row Row, int Value)> Of(IReadOnlyDictionary<string, int> stats, bool movement)
    {
        var found = new List<(Row, int)>();
        foreach (var (id, value) in stats)
            if (value != 0)
                foreach (var row in ByStat[id])
                    if (!row.Fixed && row.Plain == Movement == movement && !Records.Contains(row.Plain)) found.Add((row, value));
        return found;
    }

    /// <summary>The rows among <paramref name="stats"/> that count by a quantity of the character.</summary>
    public static List<(Row Row, int Value)> FixedOf(IReadOnlyDictionary<string, int> stats) =>
        [.. FixedRows.Where(r => stats.GetValueOrDefault(r.Stat) != 0).Select(r => (r, stats[r.Stat]))];

    /// <summary>What a row adds to its plain stat with the state at <paramref name="state"/>.</summary>
    public static int Adds(Row row, int value, int state)
    {
        if (state != 0 == row.Not) return 0;
        long sum = (long)value * row.Times * (!row.Per ? 1 : row.Whole ? state / row.Of : state) / (row.Whole ? 1 : row.Of);
        return (int)Math.Clamp(sum, -(long)row.Most, row.Most);
    }
}
