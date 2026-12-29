"""The ledger of the keystones and ascendancy nodes: Agents/docs/poe2-keystones-ascendancies.md.

    python scripts/re/poe2/keystone_ledger.py [--check]

Three separate marks a node:
  server  a test uses it in play and the result differs from without it by what its text says. Named here (SERVER) by the
          test's class and method; the script stops when the method does not exist. A stat's name in the source is no mark.
  client  seen in the real game (CLIENT: what was seen, with the date).
  open    everything without a server mark: the reason from OPEN, else whether a source names all its stats.
Reads data/poe2/passives.json and passive-tree.json, and the texts from the client's stat descriptions (POE2_BUNDLES).
--check prints the counts and writes nothing.
"""
import collections
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
OUT = os.path.join(ROOT, "Agents", "docs", "poe2-keystones-ascendancies.md")
sys.path.insert(0, HERE)
import stat_descriptions as sd  # noqa: E402

K, D, A = "KeystonesPoe2Tests.", "DeadeyeAscendancyPoe2Tests.", "AscendanciesPoe2Tests."

# graph id -> the test that uses the node in play; a list where the text has parts with a test each.
# Nodes with a test that build 1.0.1 has no longer: Shaper of Winter.
GONE = {18849}

SERVER = {
    17788: "TreeJewelsPoe2Tests.The_phylactery_doubles_its_jewel_and_the_leylines_widen_a_radius",
    32905: "TreeJewelsPoe2Tests.Entwined_Realities_opens_the_passives_around_an_allocated_keystone",
    36891: "TreeJewelsPoe2Tests.The_phylactery_doubles_its_jewel_and_the_leylines_widen_a_radius",
    110: "AscendancyAgainstYouPoe2Tests.Internal_Layer_takes_it_all_in_a_normal_body_armour",
    25092: "AscendancyAgainstYouPoe2Tests.Critical_Damage_Bonus_on_You_takes_an_eighth_off_what_critical_hits_add",
    30996: "AscendancyAgainstYouPoe2Tests.Gem_Studded_leaves_critical_hits_no_bonus_while_red_supports_are_most_numerous",
    32637: "AscendancyAgainstYouPoe2Tests.Stay_Light_Use_Cover_makes_far_enemies_miss",
    1894: "AscendancyAgainstYouPoe2Tests.Blind_Effect_raises_what_the_players_blind_takes",
    27091: "AscendancyAgainstYouPoe2Tests.Stolen_Sight_gives_accuracy_evasion_and_critical_chance_while_a_blinded_enemy_is_in_the_presence",
    4991: "AscendancyAgainstYouPoe2Tests.Impale_Effect_makes_an_impale_store_more",
    37563: "AscendancyAgainstYouPoe2Tests.Impale_Effect_makes_an_impale_store_more",
    33215: "DeadeyeAscendancyPoe2Tests.Mark_effect_raises_the_electrocution_a_mark_adds",
    16433: "AscendancyTreePoe2Tests.Path_Seeker_opens_the_other_classes_nodes_beside_its_paths",
    12795: "AscendancyTreePoe2Tests.Path_Seeker_opens_the_other_classes_nodes_beside_its_paths",
    57253: "AscendancyTreePoe2Tests.Path_Seeker_opens_the_other_classes_nodes_beside_its_paths",
    53403: "AscendancyTreePoe2Tests.A_node_behind_a_quest_flag_needs_it",
    34785: [f"ThirdRingPoe2Tests.{t}" for t in ("A_third_ring_counts_with_the_node_only", "It_is_put_on_and_taken_off_and_saved", "Only_a_ring_goes_there", "Thiefs_Torment_disables_it_and_does_so_from_there", "A_rings_skill_works_from_the_third_slot", "The_character_screen_leaves_it_out")],
    60634: [f"TitanChestPoe2Tests.{t}" for t in ("With_a_full_inventory_twenty_things_more_can_be_carried", "What_is_taken_goes_to_the_main_inventory_while_it_has_room", "An_item_is_moved_there_and_back_and_saved_there", "Without_the_passive_the_chest_keeps_its_things_out_of_reach", "A_ring_is_put_on_from_the_chest_and_the_one_worn_takes_its_cell", "The_chests_items_have_ids_of_their_own")],
    39552: [f"TattoosPoe2Tests.{t}" for t in ("A_desert_rune_on_the_body_gives_the_fire_resistance_of_an_armours", "Without_the_passive_nothing_goes_there_and_what_is_there_counts_for_nothing", "The_clients_rules_say_what_goes_in", "A_rune_in_its_place_replaces_the_old_one_which_is_gone", "A_masterwork_rune_makes_the_next_tier", "A_rune_cannot_be_taken_out", "The_limit_of_a_rune_holds_for_the_body_too")],
    30233: [f"RitualSacrificePoe2Tests.{t}" for t in ("The_corpse_of_a_rare_monster_gives_all_its_modifiers_for_82_seconds", "The_next_corpse_replaces_the_modifiers_of_the_one_before", "Without_a_corpse_only_the_node_lets_him_stab_himself_for_a_fifth_of_his_life", "A_second_stab_replaces_the_first_and_leaves_the_corpses_modifiers", "A_magic_monsters_corpse_is_not_taken")],
    38813: [f"QueensProcessionPoe2Tests.{t}" for t in ("The_node_grants_it", "The_swarm_hits_all_around_every_three_tenths_of_a_second_of_the_sprint", "Its_hit_has_the_weapons_damage_and_impales_twice", "He_is_hit_once_each_time_the_swarm_hits_and_gains_a_stack", "The_stacks_and_the_build_up_stay_until_four_seconds_after_the_sprint", "Another_hit_does_not_fell_him_while_he_sprints_but_his_own_do_in_the_end", "The_client_is_told_and_the_roll_goes_further")],
    7040: [f"LiberatorsChariotPoe2Tests.{t}" for t in ("He_rides_at_his_movement_speed_until_let_go", "Without_its_Glory_he_stays", "Each_enemy_on_his_way_is_hit_once", "It_explodes_where_it_crashes", "Let_go_near_an_enemy_it_explodes", "He_turns_ninety_degrees_a_second", "The_banner_goes_along_and_stays_behind", "His_Standard_works_twice_as_fast_while_he_rides")],
    1988: [f"SupportingFirePoe2Tests.{t}" for t in ("Six_volleys_pass_over_the_place", "Strength_is_damage_and_dexterity_is_area", "The_flare_goes_with_its_enemy", "The_command_waits_for_its_cooldown", "One_squad_stands_still_and_cannot_be_hurt")],
    18684: K + "Avatar_of_Fire_converts_75_percent_to_fire_and_deals_nothing_else",
    42680: K + "Blackflame_Covenant_turns_a_fire_spells_damage_and_its_ignite_to_chaos",
    9085: K + "Crimson_Assaults_bleeding_is_aggravated_lasts_a_second_and_is_half_again_as_strong",
    19288: K + "Glancing_Blows_makes_evading_unlucky_and_deflecting_lucky",
    34497: K + "Heartstopper_halves_damage_over_time_for_a_second_then_adds_half",
    56605: K + "Bulwark_takes_30_percent_less_from_hits_while_rolling",
    47759: K + "Whispers_of_Doom_allows_a_second_curse_after_twice_the_delay",
    49547: [K + "Scarred_Faith_recoups_prevented_physical_damage_as_energy_shield_and_stops_its_recharge", K + "Zealots_Oath_fills_life_before_the_shield_and_Scarred_Faith_lets_none_through"],
    49363: K + "Wildsurge_Incantation_changes_storm_and_plant_spells_only",
    55208: K + "Arcane_Archery_halves_what_the_wand_beside_the_bow_gives",
    39935: K + "Necromantic_Talisman_gives_the_amulets_bonuses_to_the_minions",
    45202: K + "Ancestral_Bond_doubles_the_totem_limit_for_75_spirit_each",
    44017: K + "Resolute_Technique_doubles_accuracy_and_no_hit_is_critical",
    56349: K + "Chaos_Inoculation_has_one_life_and_takes_no_chaos_damage_or_bleeding",
    51749: K + "Blood_Magic_pays_with_life_and_Eldritch_Battery_pays_double_from_a_larger_pool",
    57513: K + "Blood_Magic_pays_with_life_and_Eldritch_Battery_pays_double_from_a_larger_pool",
    45918: K + "Mind_Over_Matter_loses_mana_first_and_recovers_it_half_as_fast",
    52: [K + "Zealots_Oath_regenerates_the_shield_and_stops_its_recharge", K + "Zealots_Oath_fills_life_before_the_shield_and_Scarred_Faith_lets_none_through"],
    25520: K + "Resonance_turns_the_charges_round_and_Conduit_keeps_none",
    33979: K + "Resonance_turns_the_charges_round_and_Conduit_keeps_none",
    33404: [K + "Eternal_Youth_recharges_life_instead_of_the_shield", "PassiveStatsPoe2Tests.Vaal_Pact_Oasis_and_Eternal_Youth_change_leech_and_flasks"],
    33369: [K + "Vaal_Pact_leeches_half_again_as_much_in_three_times_the_time_and_nothing_else_heals", K + "Vaal_Pact_keeps_its_leech_while_life_is_full"],
    32349: K + "Giants_Blood_holds_two_handed_maces_in_one_hand_for_three_times_the_strength",
    16498: K + "Indomitable_Will_adds_mana_to_the_thresholds",
    14793: K + "Embrace_the_Night_has_no_spirit_and_reserves_nightguard_for_the_damage",
    59451: K + "Withering_Disintegration_deals_no_damage_over_time_and_withered_raises_chaos_hits",
    61942: K + "Lord_of_the_Wilds_has_half_the_spirit_and_a_sceptre_beside_a_talisman",
    14540: K + "Unwavering_Stance_is_not_light_stunned_and_sprints_half_as_much_faster",
    55048: K + "Pain_Attunement_deals_20_percent_more_for_8_seconds_after_a_hit_on_low_life",
    25100: K + "Oasis_recovers_30_percent_more_from_flasks_without_charms_and_Eternal_Youth_half_the_life",
    33420: K + "Trarthan_Ingenuity_throws_grenades_with_a_bow_for_ten_mana_flask_charges",
    59542: D + "The_projectile_specialisations_follow_the_distance_flown",
    41875: D + "The_projectile_specialisations_follow_the_distance_flown",
    46854: D + "Projectile_speed_shortens_the_flight",
    61461: D + "Projectile_speed_shortens_the_flight",
    12033: D + "Skill_speed_and_the_added_projectile_are_in_the_attack",
    3987: D + "Skill_speed_and_the_added_projectile_are_in_the_attack",
    24295: D + "Frenzy_charges_last_25_percent_longer_for_each_node",
    35801: D + "Frenzy_charges_last_25_percent_longer_for_each_node",
    37336: D + "Avidity_gives_another_frenzy_charge_half_the_time",
    30: D + "Gathering_Winds_gives_tailwind_on_a_skill_use",
    23508: D + "Thrilling_Chase_doubles_what_frenzy_charges_give_half_the_time",
    29871: D + "Mark_effect_raises_the_electrocution_a_mark_adds",
    49165: D + "Mark_effect_raises_the_electrocution_a_mark_adds",
    24226: D + "Bullseye_leaves_ten_critical_weakness_where_a_mark_is_consumed",
    59913: D + "Called_Shots_marks_an_unmarked_enemy_every_five_seconds",
    60913: A + "A_normal_body_armour_grants_life_strength_spirit_and_fire_resistance",
    49340: A + "A_normal_body_armour_grants_life_strength_spirit_and_fire_resistance",
    22908: A + "A_normal_body_armour_grants_life_strength_spirit_and_fire_resistance",
    61039: A + "A_normal_body_armour_grants_life_strength_spirit_and_fire_resistance",
    8525: A + "Leather_Bindings_regenerates_3_percent_of_life_a_second",
    9997: A + "Molten_Symbol_takes_a_quarter_of_physical_hits_as_fire",
    64962: A + "Armour_applies_to_the_damage_the_node_names",
    13772: A + "Armour_applies_to_the_damage_the_node_names",
    25438: [A + "Heatproofing_leaves_damaging_ailments_without_damage", A + "Each_notable_of_Smiths_Masterwork_adds_200_armour"],
    20195: A + "Spiked_Plates_doubles_thorns",
    9988: [A + "Smiths_Masterwork_refuses_a_body_armour_that_is_not_normal", A + "Each_notable_of_Smiths_Masterwork_adds_200_armour"],
    24807: A + "Stone_Skin_gives_half_the_body_armours_armour_more",
    30115: A + "Hulking_Form_grows_small_passives_only",
    59372: A + "Crushing_Impacts_heavy_stuns_a_primed_enemy_and_hits_it_25_percent_harder",
    39640: A + "Shaper_of_Storms_and_of_Winter_let_all_damage_shock_and_chill",
    18849: A + "Shaper_of_Storms_and_of_Winter_let_all_damage_shock_and_chill",
    53592: [A + "Chayulas_weaving_lets_chaos_damage_contribute", A + "Damage_that_also_contributes_counts_as_much_as_the_ailments_own"],
    48096: [A + "Chayulas_weaving_lets_chaos_damage_contribute", A + "Damage_that_also_contributes_counts_as_much_as_the_ailments_own"],
    63530: [A + "Chayulas_weaving_lets_chaos_damage_contribute", A + "Damage_that_also_contributes_counts_as_much_as_the_ailments_own"],
    2857: A + "Strike_Twice_holds_two_shocks_each_a_quarter_weaker",
    29074: A + "Overwhelming_Toxicity_doubles_the_poisons_and_halves_their_time",
    59: A + "Incessant_Cacophony_allows_another_curse_and_none_ends",
    30071: A + "Curse_nodes_strengthen_and_widen_a_curse",
    8611: A + "Curse_nodes_strengthen_and_widen_a_curse",
    62797: A + "Curse_nodes_strengthen_and_widen_a_curse",
    31223: A + "Crimson_Power_adds_the_body_armours_energy_shield_to_life",
    63254: A + "Stalking_Panther_doubles_the_gloves_evasion_and_halves_the_body_armours",
    12799: A + "Reapers_Touch_deals_15_percent_more_to_rare_and_unique_enemies",
    18348: A + "Damage_taken_as_fire_meets_fire_resistance",
    59759: A + "Chayulas_Gift_doubles_chaos_resistance_and_raises_its_maximum",
    57959: A + "Coal_Stoker_and_Forged_in_Flame_give_fire_resistance_to_the_other_elements",
    48537: A + "Coal_Stoker_and_Forged_in_Flame_give_fire_resistance_to_the_other_elements",
    28153: A + "Phased_Form_takes_30_percent_less_and_30_percent_of_it_four_seconds_later",
    56162: A + "Grasping_Wounds_loses_a_quarter_of_the_life_over_four_seconds",
    33570: A + "Soulless_Form_regenerates_mana_from_life_and_lets_a_tenth_past_the_shield",
    2810: A + "Varashtas_Intuition_takes_elemental_damage_from_mana",
    30904: A + "Harmony_Within_takes_a_hit_from_the_larger_mana",
    46091: A + "The_Fourth_Teaching_recharges_a_second_sooner_and_faster_when_low",
    23005: A + "Renlys_Training_and_Turtle_Charm_change_the_block",
    52068: A + "Renlys_Training_and_Turtle_Charm_change_the_block",
    34313: A + "The_Lesser_Harm_makes_enemy_damage_unlucky",
    5817: "DeadeyeSkillsPoe2Tests.Firing_leaves_a_mirage_that_shoots_for_its_time_and_comes_again_after_its_cooldown",
    37484: K + "Primal_Hunger_doubles_the_most_rage_takes_its_effect_and_gives_back_what_was_spent",
    64601: "KeystonesPoe2Tests.Hollow_Palm_hits_with_the_skill_levels_damage_and_the_armours_evasion_and_energy_shield",
    46742: K + "Elemental_Equilibrium_turns_the_infusion_remnants_round",
    11230: K + "Ritual_Cadence_triggers_every_two_seconds_for_half_the_energy_and_gathers_none_meanwhile",
    61991: K + "Hits_while_sprinting_fell_by_the_nodes",
    39723: D + "Projectile_damage_is_increased_by_12_percent",
    23416: A + "Vitality_Siphon_leeches_a_fifth_of_spell_damage",
    42275: "AscendancySlamsPoe2Tests.Earthbreaker_gives_the_slams_the_client_rolls_an_aftershock",
    3762: "AscendancySlamsPoe2Tests.Ancestral_Empowerment_boosts_every_second_slam",
    59540: "AscendancySlamsPoe2Tests.Mountain_Splitter_gives_every_third_slam_three_aftershocks_to_each_side",
    58704: "AscendancySlamsPoe2Tests.Anvils_Weight_breaks_armour_by_a_tenth_of_the_damage",
    56857: "AscendancyBodiesPoe2Tests.Sacred_Rituals_adds_three_fifths_of_the_energy_shield_to_the_armour_of_a_physical_hit",
    65173: "AscendancyBodiesPoe2Tests.Protect_me_from_Harm_counts_a_quarter_less_evasion_as_armour_too",
    40: "AscendancyBodiesPoe2Tests.Sustainable_Practices_takes_elemental_hits_with_three_fifths_of_the_evasion",
    58591: "AscendancyBodiesPoe2Tests.Enhanced_Effectiveness_doubles_what_a_fifth_less_attributes_give",
    16204: "AscendancyBodiesPoe2Tests.Sacred_Flow_gives_forty_spirit_for_each_empty_charm_slot",
    8143: "AscendancyBodiesPoe2Tests.Lead_me_through_Grace_takes_spirit_from_the_body_armour_only",
    25781: "AscendancyBodiesPoe2Tests.Life_leeches_from_the_damage_the_node_names",
    3065: "AscendancyBodiesPoe2Tests.Life_leeches_from_the_damage_the_node_names",
    30474: "AscendancyBodiesPoe2Tests.Banner_nodes_widen_and_lengthen_the_banner",
    42845: "AscendancyBodiesPoe2Tests.Banner_nodes_widen_and_lengthen_the_banner",
    3731: "AscendancyBodiesPoe2Tests.Banner_nodes_widen_and_lengthen_the_banner",
    37972: "AscendancyBodiesPoe2Tests.Charm_nodes_give_more_charges_a_kill",
    60859: "AscendancyBodiesPoe2Tests.Charm_nodes_give_more_charges_a_kill",
    4891: "AscendancyBodiesPoe2Tests.Intricate_Sigils_opens_another_charm_slot",
    56933: "AscendancyBodiesPoe2Tests.Druidic_Champion_raises_spells_by_a_percent_for_two_rage",
    41619: "AscendancyBodiesPoe2Tests.Enduring_Elixirs_keeps_a_life_flask_running_at_full_life",
    10371: "AscendancyBodiesPoe2Tests.Whoever_Pays_Best_gives_banners_five_glory_a_second_and_twice_the_store",
    1718: "AscendancyBodiesPoe2Tests.Vaal_Artefacts_aggravates_bleeding_at_one_attack_hit_in_ten",
    34882: "AscendancyGemsPoe2Tests.Skill_gem_quality_nodes_make_every_skill_two_percent_better",
    45248: "AscendancyGemsPoe2Tests.Skill_gem_quality_nodes_make_every_skill_two_percent_better",
    55582: "AscendancyGemsPoe2Tests.Skill_gem_quality_nodes_make_every_skill_two_percent_better",
    36728: "AscendancyGemsPoe2Tests.Thaumaturgical_Infusion_raises_a_maximum_for_every_third_support_of_its_colour",
    57819: "AscendancyGemsPoe2Tests.Integrated_Efficiency_raises_damage_by_a_fifth_for_each_connected_red_support",
    36564: "AscendancyGemsPoe2Tests.Beidats_nodes_reserve_a_third_of_the_life_for_more_of_another_pool",
    24039: "AscendancyGemsPoe2Tests.Beidats_nodes_reserve_a_third_of_the_life_for_more_of_another_pool",
    46644: "AscendancyGemsPoe2Tests.Beidats_nodes_reserve_a_third_of_the_life_for_more_of_another_pool",
    40915: "AscendancyGemsPoe2Tests.Wooden_Wall_lets_the_nearest_totem_take_three_tenths_of_a_hit",
    26085: "AscendancyStatesPoe2Tests.Necromantic_Conduit_gives_three_tenths_as_extra_chaos_until_mana_is_low_and_burns_a_twentieth_a_second",
    2516: "AscendancyStatesPoe2Tests.Price_of_Power_takes_a_power_charge_for_two_fifths_more_spell_damage",
    28431: "AscendancyStatesPoe2Tests.Eternal_Life_holds_the_life_while_there_is_energy_shield",
    49049: "AscendancyStatesPoe2Tests.Apex_of_the_Moment_slows_enemies_in_the_presence_by_a_fifth",
    62523: "AscendancyStatesPoe2Tests.Turning_of_the_Seasons_exposes_enemies_in_the_presence",
    17646: "AscendancyStatesPoe2Tests.Decimating_strikes_take_a_share_of_the_life_with_an_opening_blow",
    54838: "AscendancyStatesPoe2Tests.Right_Where_We_Want_Them_keeps_the_pinned_from_acting",
    61985: "AscendancyStatesPoe2Tests.Heavy_Snows_lays_two_chills_of_at_most_35_percent",
    14514: "AscendancyStatesPoe2Tests.Abundance_lets_leech_overfill_the_life_by_half_at_a_fifth_of_the_speed",
    35762: "AscendancyStatesPoe2Tests.Furious_Wellspring_makes_skills_cost_rage_and_gives_a_sixteenth_of_the_most_each_second",
    13065: "AscendancySmallPoe2Tests.Triggered_spells_deal_sixteen_percent_more_of_their_base",
    61973: "AscendancySmallPoe2Tests.Pitiless_Killer_culls_with_every_hit",
    12488: "AscendancySmallPoe2Tests.Remnants_are_collected_from_a_quarter_farther_away",
    44484: "AscendancySmallPoe2Tests.Remnants_are_collected_from_a_quarter_farther_away",
    770: "AscendancySmallPoe2Tests.Minions_revive_a_tenth_sooner",
    3084: ["AscendancySmallPoe2Tests.Requirements_of_gems_and_equipment_fall_by_four_percent", "AscendancySmallPoe2Tests.Requirements_of_equipment_fall_by_four_percent"],
    18146: ["AscendancySmallPoe2Tests.Requirements_of_gems_and_equipment_fall_by_four_percent", "AscendancySmallPoe2Tests.Requirements_of_equipment_fall_by_four_percent"],
    53762: ["AscendancySmallPoe2Tests.Requirements_of_gems_and_equipment_fall_by_four_percent", "AscendancySmallPoe2Tests.Requirements_of_equipment_fall_by_four_percent"],
    53108: "AscendancySmallPoe2Tests.Adaptive_Capability_lets_the_highest_attribute_satisfy_gems",
    15275: "AscendancySmallPoe2Tests.Totems_attack_a_twentieth_faster",
    15044: "AscendancyRulesPoe2Tests.A_Solid_Plan_halves_what_persistent_buffs_reserve",
    38578: "AscendancyRulesPoe2Tests.Multiplying_Squalls_adds_two_to_an_elemental_skills_limit",
    47312: "AscendancyRulesPoe2Tests.Azmeri_Brew_makes_a_flask_recover_the_other_pool_too",
    9294: "AscendancyRulesPoe2Tests.Critical_Strike_turns_the_chance_to_hit_over_a_hundred_into_critical_chance",
    41008: "AscendancyRulesPoe2Tests.Penetrate_adds_a_quarter_of_the_weapons_accuracy_as_physical_damage",
    7068: "AscendancyRulesPoe2Tests.Mystic_Attunement_raises_the_bonuses_of_rings_and_amulet_only",
    42522: "AscendancyRulesPoe2Tests.Refracted_Infusion_gives_another_different_infusion",
    49189: "AscendancyRulesPoe2Tests.Storms_Recollection_brings_a_remnant_back_once_and_from_half_as_far_again",
    41751: "AscendancyRulesPoe2Tests.Martial_Adept_gains_another_Combo_and_shortens_the_recharge_delay_by_what_is_spent",
    61586: "AscendancyRulesPoe2Tests.Martial_Master_gains_Combo_from_any_attack_and_keeps_it_over_a_weapon_swap",
    55135: "AscendancyRulesPoe2Tests.Forced_Outcome_makes_every_hit_critical_and_halves_the_bonus_for_each_failed_roll",
    58646: "AscendancyRulesPoe2Tests.Adaptations_take_a_tenth_each_off_the_hits_of_their_type_and_Avatar_of_Evolution_doubles_them",
    61983: "AscendancyRulesPoe2Tests.Adaptations_take_a_tenth_each_off_the_hits_of_their_type_and_Avatar_of_Evolution_doubles_them",
    3704: "AscendancyRulesPoe2Tests.Witchbane_breaks_Concentration_and_No_Mercy_deals_more_by_what_is_missing",
    46535: "AscendancyRulesPoe2Tests.Witchbane_breaks_Concentration_and_No_Mercy_deals_more_by_what_is_missing",
    58932: "AscendancyRulesPoe2Tests.Eldritch_Empowerment_sacrifices_energy_shield_for_more_spell_damage",
    51546: "AscendancyRulesPoe2Tests.Way_of_the_Mountain_gains_teachings_by_power_and_they_do_what_they_say",
    62804: ["AscendancyRulesPoe2Tests.Wildwood_Persistence_raises_life_recovery_by_a_tenth_for_every_twentieth_missing", A + "Damage_that_also_contributes_counts_as_much_as_the_ailments_own"],
    2877: "AscendancyRulesPoe2Tests.Blackened_Heart_raises_Unholy_Might_by_the_maximum_mana",
    10731: "AscendancyRulesPoe2Tests.Sands_of_Time_trade_skill_speed_for_area_every_ten_seconds",
    42427: "AscendancyRulesPoe2Tests.Unravelling_lets_chaos_damage_freeze_ignite_or_shock_another_every_two_seconds",
    6127: "AscendancyRulesPoe2Tests.Jade_builds_up_each_second_and_becomes_guard",
    18280: "AscendancyRulesPoe2Tests.Mind_Phylacteries_trigger_a_charm_without_charges_for_a_fifth_of_the_mana",
    52374: "AscendancyRulesPoe2Tests.Unnamed_Heartwood_lets_a_totem_stand_six_seconds_after_its_last_life",
    37523: "AscendancyRulesPoe2Tests.Cannons_Ready_makes_totems_answer_the_players_shots_and_faster",
    16249: "AscendancyRulesPoe2Tests.Watch_How_I_Do_It_gives_allies_a_quarter_of_the_weapons_damage",
    10694: "AscendancyGrantsPoe2Tests.Loyal_Pack_summons_a_second_hound",
    10987: "AscendancyRulesPoe2Tests.Now_and_Again_echoes_a_fifth_of_the_cascadable_spells",
    26638: ["AscendancyGrantsPoe2Tests.Temporal_Rift_goes_back_to_where_and_how_the_player_was_four_seconds_ago", "AscendancyGrantsPoe2Tests.Temporal_Rift_removes_the_damage_Phased_Form_put_off"],
    12876: "AscendancyGrantsPoe2Tests.Meditate_recharges_twice_as_fast_without_the_delay_past_the_maximum_and_ends_on_damage",
    58747: ["AscendancyGrantsPoe2Tests.Time_Freeze_stops_the_enemies_within_ten_metres_for_three_seconds",
        "AscendancyGrantsPoe2Tests.Time_Freeze_lasts_half_as_long_for_each_time_in_thirty_seconds"],
    60556: ["AscendancyGrantsPoe2Tests.Covenant_of_Beidat_costs_mana_for_spell_damage_and_mana_on_kill",
        "AscendancyGrantsPoe2Tests.Tribute_of_Beidat_pins_and_adds_physical_damage_for_each_undead_minion"],
    10155: "AscendancyGrantsPoe2Tests.Covenant_of_KTash_costs_energy_shield_for_minion_damage_and_souls",
    65518: "AscendancyGrantsPoe2Tests.Dominate_curses_and_raises_the_slain_for_a_time_with_half_their_damage",
    5571: "AscendancyTreePoe2Tests.The_Unseen_Path_opens_the_passives_only_an_Oracle_can_take",
    14429: "AscendancyGrantsPoe2Tests.Advanced_Thaumaturgy_lets_gem_quality_give_its_second_effect",
    46454: "AscendanciesPoe2Tests.Travellers_Wisdom_offers_three_more_choices_to_attribute_nodes",
    3605: "AscendancyGrantsPoe2Tests.Time_Snap_ends_the_cooldowns_of_the_other_skills",
    12882: "AscendancyGrantsPoe2Tests.Tempest_Caller_leaves_a_storm_of_the_hits_element_on_a_critical_hit",
    17356: "AscendancyGrantsPoe2Tests.Hollow_Resonance_rings_on_a_critical_hit_and_strikes_all_around_the_player",
    52448: "AscendancyGrantsPoe2Tests.Elemental_Expression_comes_with_a_melee_critical_hit_by_the_attributes",
    64031: "AscendancyGrantsPoe2Tests.Unbound_Fury_comes_from_elemental_ailments_and_a_hundred_of_it_make_elements_half_again_as_strong",
    25239: "AscendancyGrantsPoe2Tests.Demon_Form_gathers_Demonflame_for_spell_damage_and_life",
    61267: "AscendancyGrantsPoe2Tests.Mastered_Darkness_lets_Demonflame_grow_past_ten",
    50098: "AscendancyGrantsPoe2Tests.Into_the_Breach_lets_flames_of_three_colours_appear",
    56331: "AscendancyGrantsPoe2Tests.A_Choice_makes_all_flames_one_colour_and_half_again_as_strong",
    26283: "AscendancyGrantsPoe2Tests.A_Choice_makes_all_flames_one_colour_and_half_again_as_strong",
    664: "AscendancyGrantsPoe2Tests.A_Choice_makes_all_flames_one_colour_and_half_again_as_strong",
    27667: A + "Whispers_of_the_Flesh_reserves_15_percent_of_a_cursed_enemys_life",
    8415: "AscendancyGrantsPoe2Tests.A_granted_skill_does_from_its_node_what_its_gem_does",
    52703: "AscendancyGrantsPoe2Tests.A_granted_skill_does_from_its_node_what_its_gem_does",
    38601: "AscendancyGrantsPoe2Tests.A_granted_skill_does_from_its_node_what_its_gem_does",
    11641: "AscendancyGrantsPoe2Tests.A_granted_skill_does_from_its_node_what_its_gem_does",
    37046: "AscendancyGrantsPoe2Tests.A_granted_skill_does_from_its_node_what_its_gem_does",
    19370: "AscendancyGrantsPoe2Tests.A_granted_skill_does_from_its_node_what_its_gem_does",
    17754: "AscendancyGrantsPoe2Tests.A_granted_skill_does_from_its_node_what_its_gem_does",
    34419: "AscendancyGrantsPoe2Tests.A_granted_skill_does_from_its_node_what_its_gem_does",
    42035: "AscendancyGrantsPoe2Tests.A_granted_skill_does_from_its_node_what_its_gem_does",
    4197: "AscendancyGrantsPoe2Tests.A_granted_skill_does_from_its_node_what_its_gem_does",
    26282: "AscendancyGrantsPoe2Tests.A_granted_skill_does_from_its_node_what_its_gem_does",
    6935: "AscendancyGrantsPoe2Tests.Ceremonial_Ablution_lets_the_granted_ward_take_physical_and_chaos_hits",
    34817: "AscendancyGrantsPoe2Tests.Herald_of_the_Dreamer_explodes_for_the_Decay_its_attack_hits_left",
    16276: ["AscendanciesPoe2Tests.Kitavan_Imprint_has_a_normal_body_armour_generate_more_glory", "AscendanciesPoe2Tests.Each_notable_of_Smiths_Masterwork_adds_200_armour"],
    7979: ["AscendancyGrantsPoe2Tests.Elemental_Surge_gains_one_of_each_type_for_a_charge_up_to_six_for_fifteen_seconds", "AscendancyGrantsPoe2Tests.A_projectile_attack_consumes_a_surge_of_each_type_for_three_blasts_at_its_end"],
    42441: "AscendancyGrantsPoe2Tests.Elemental_Surge_gains_one_of_each_type_for_a_charge_up_to_six_for_fifteen_seconds",
    18940: ["PathfinderConcoctionsPoe2Tests.Shattering_Concoction_exposes_what_it_hits_to_every_element", "PathfinderConcoctionsPoe2Tests.A_concoction_takes_five_charges_of_the_mana_flask_and_is_not_thrown_without"],
    56618: ["PathfinderConcoctionsPoe2Tests.Fulminating_Concoction_has_three_times_the_chance_to_shock_and_half_more_shock", "PathfinderConcoctionsPoe2Tests.A_concoction_takes_five_charges_of_the_mana_flask_and_is_not_thrown_without"],
    38004: ["PathfinderConcoctionsPoe2Tests.Explosive_Concoction_has_twice_the_chance_to_ignite_and_throws_at_four_ignited_enemies", "PathfinderConcoctionsPoe2Tests.A_concoction_takes_five_charges_of_the_mana_flask_and_is_not_thrown_without"],
    9710: ["PathfinderConcoctionsPoe2Tests.Bleeding_Concoction_always_bleeds_and_aggravates_it", "PathfinderConcoctionsPoe2Tests.A_concoction_takes_five_charges_of_the_mana_flask_and_is_not_thrown_without"],
    58379: ["PathfinderConcoctionsPoe2Tests.Acidic_Concoction_makes_necrotic_poison_and_a_cloud_of_the_poisons_it_finds", "PathfinderConcoctionsPoe2Tests.A_concoction_takes_five_charges_of_the_mana_flask_and_is_not_thrown_without"],
    60298: "AscendancyGrantsPoe2Tests.Temper_Weapon_empowers_three_attacks_a_strike_up_to_twelve_and_each_combusts_once",
    28745: ["AscendancyGrantsPoe2Tests.Apocalypse_triggers_one_of_three_elemental_skills_every_three_quarters_of_a_second", "AscendancyGrantsPoe2Tests.Apocalypse_gets_the_monsters_power_in_glory_from_an_elemental_hit"],
    22541: ["AscendancyGrantsPoe2Tests.Heat_of_the_Forge_casts_the_fire_spell_in_its_socket_from_melee_hits", "NodeSpiritGemsPoe2Tests.Melee_hits_gather_three_energy_and_cast_the_socketed_fire_spell_for_no_mana"],
    42253: ["BondedStatsPoe2Tests.The_notable_has_the_stat", "BondedStatsPoe2Tests.A_runes_bonded_stats_count_with_the_notable_only_and_with_the_runes_effect"],
    # The Master at Arms, Infiltrator, Assassin, Disciple of Varashta and Spirit Walker.
    30998: "StealthPoe2Tests.Ambush_Damage_of_the_Assassin_adds_a_fifth",
    25344: "StealthPoe2Tests.Reduced_Enemy_Detection_Range_takes_fifteen_off",
    40007: "StealthPoe2Tests.Movement_Speed_while_Stealthed_holds_in_stealth_alone",
    7897: "StealthPoe2Tests.Veil_of_Night_and_Elusive_Shade_keep_the_hit_player_hidden",
    176: "StealthPoe2Tests.Veil_of_Night_and_Elusive_Shade_keep_the_hit_player_hidden",
    22050: "AssassinPoe2Tests.Lethal_Venom_brings_half_the_poisons_back_for_sixteen_seconds",
    20159: "AssassinPoe2Tests.Assassins_Mark_lets_a_hit_immobilise_a_primed_enemy_and_is_consumed_for_critical_weakness",
    29307: "KillstreakPoe2Tests.Each_milestone_gives_its_own",
    25284: "MasterAtArmsPoe2Tests.Bait_and_Switch_deflects_the_first_hit_of_four_seconds_and_gives_a_frenzy_charge",
    60964: "MasterAtArmsPoe2Tests.Restraint_weakens_the_rage",
    29066: "MasterAtArmsPoe2Tests.From_the_Ashes_spreads_ignites_to_enemies_within_a_metre_and_a_half_for_half_a_second",
    9029: ["AscendancyGrantsPoe2Tests.The_Storm_Lord_electrocutes_with_lightning_and_shocks_only_so", "MasterAtArmsPoe2Tests.The_Storm_Lord_electrocutes_with_lightning_and_shocks_only_so"],
    30726: "MasterAtArmsTreePoe2Tests.A_selection_gives_the_skill_of_the_option_and_no_other",
    635: "MasterAtArmsTreePoe2Tests.A_selection_gives_the_skill_of_the_option_and_no_other",
    34566: "MasterAtArmsTreePoe2Tests.Traditions_of_Combat_opens_one_of_three_cultures",
    65349: "MasterAtArmsTreePoe2Tests.A_warband_reveals_its_own_four_passives",
    2714: "MasterAtArmsTreePoe2Tests.A_warband_reveals_its_own_four_passives",
    56149: "MasterAtArmsTreePoe2Tests.A_warband_reveals_its_own_four_passives",
    36093: "MasterAtArmsTreePoe2Tests.A_warband_reveals_its_own_four_passives",
    54987: "MasterAtArmsPoe2Tests.One_with_Winter_lets_a_freeze_be_consumed_once_more",
    13437: "MasterAtArmsPoe2Tests.Conviction_rolls_physical_damage_twice",
    46444: "MasterAtArmsPoe2Tests.Determination_boosts_a_strike_every_six_seconds",
    49122: "MasterAtArmsPoe2Tests.Pinpoint_makes_ignites_last_a_fifth_longer",
    32805: "MasterAtArmsPoe2Tests.Ruin_makes_strikes_splash_a_metre_and_a_half",
    49874: "MasterAtArmsPoe2Tests.Karui_Artefacts_adds_fifteen_percent_of_an_attacks_life_cost",
    18378: "MasterAtArmsPoe2Tests.Bombardment_repeats_a_fifth_of_the_repeatable_attacks_as_the_client_rolls",
    49529: "MasterAtArmsPoe2Tests.Blood_of_the_Arena_makes_hits_cause_blood_loss_and_leeches_it",
    19496: "YouthSkillsPoe2Tests.Blackguard_Training_raises_a_blade_for_each_two_and_a_half_square_metres",
    52303: "YouthSkillsPoe2Tests.Sand_of_the_Dunes_spins_a_disk_where_an_enemy_is_heavy_stunned",
    50042: "ThirdWeaponSetPoe2Tests.A_third_set_can_be_filled_and_held",
    19007: "WarbandSkillsPoe2Tests.A_slam_on_the_sphere_makes_it_erupt",
    52449: "WarbandSkillsPoe2Tests.Forged_in_Pain_gives_a_stack_for_an_eruption_that_hits",
    15479: "WarbandSkillsPoe2Tests.Heat_Mirage_echoes_the_strike_that_consumed_a_stack",
    15234: "WarbandSkillsPoe2Tests.A_thrown_weapon_adds_thirty_percent_of_its_element",
    38214: "WarbandSkillsPoe2Tests.A_thrown_weapon_adds_thirty_percent_of_its_element",
    62321: "WarbandSkillsPoe2Tests.A_thrown_weapon_adds_thirty_percent_of_its_element",
    19993: "WarbandSkillsPoe2Tests.A_slam_on_the_tempest_bursts_under_every_enemy_in_it",
    40578: "WarbandSkillsPoe2Tests.Myriad_Flurry_makes_three_weaker_tempests_that_copy_nothing",
    26959: "WarbandSkillsPoe2Tests.Avalanche_bursts_under_the_enemies_when_a_projectile_destroys_the_tempest",
    20051: "WarbandSkillsPoe2Tests.Striking_the_conduit_raises_a_living_conduit_with_three_bolts",
    2349: "WarbandSkillsPoe2Tests.Deadly_Current_makes_two_conduits_and_one_more_chain",
    5252: "WarbandSkillsPoe2Tests.Lightning_Strikes_sets_off_arcs_when_a_strike_is_used_in_its_radius",
    20701: "EquipmentNodesPoe2Tests.Instruments_of_Power_lets_a_staff_go_with_a_focus_of_half_the_bonuses",
    29322: "InfiltratorPoe2Tests.Spectral_impales_come_out_as_chaos_and_burst_and_paralyse",
    15108: "InfiltratorPoe2Tests.Maligaros_Perfection_extracts_one_impale_more_and_grants_the_skill",
    38263: "InfiltratorPoe2Tests.A_hazard_that_goes_off_releases_a_cross_of_darts",
    15622: "InfiltratorPoe2Tests.Cadigans_Forge_gives_ward_from_the_body_armour_and_a_stolen_skill_that_reserves_nothing",
    53147: "InfiltratorPoe2Tests.A_leyline_gives_more_damage_and_takes_ward",
    51605: "InfiltratorPoe2Tests.Remnants_of_Kalguur_come_from_kills_and_immobilising_and_overflow",
    9043: "InfiltratorPoe2Tests.Conductive_Runes_lie_in_the_cone_arm_and_burst_once",
    53928: "InfiltratorPoe2Tests.Fragments_of_the_Past_erupts_and_goes_on_firing_for_half_the_ward",
    42117: "InfiltratorPoe2Tests.Izaros_Prototype_holds_the_hazards_and_its_pulse_sets_them_off_and_leaves_them",
    11312: "AssassinPoe2Tests.Into_the_Shadows_hides_the_player_who_is_hit_and_dulls_who_is_near",
    19530: "AssassinPoe2Tests.Bloodstalker_hides_for_eight_seconds_and_the_preys_death_heals",
    63282: "ShadowPassivesPoe2Tests.Dark_Fortune_regenerates_three_Darkness_a_second",
    10414: "ShadowPassivesPoe2Tests.Darkness_Effect_counts_eight_percent_more",
    1053: "AssassinCoinsPoe2Tests.Two_coins_can_be_worn_and_give_their_stats_with_the_node",
    1226: "ShadowPassivesPoe2Tests.Perfect_Crime_leaves_a_Shade_that_takes_a_fifth_of_the_hits",
    60377: "ShadowPassivesPoe2Tests.Shade_Life_gives_the_Shades_a_fifth_more",
    8478: "ShadowPassivesPoe2Tests.Malice_raises_the_maximum_Darkness_by_five",
    52001: "InfiltratorPoe2Tests.Leave_No_Trace_makes_area_fire_skills_detonators_that_deal_more",
    32705: "DjinnPoe2Tests.Naviras_bubble_absorbs_seventy_percent_from_outside_up_to_its_life",
    34207: "DjinnPoe2Tests.Ruzhan_strikes_after_a_damaging_skill_and_exposes",
    13289: "DjinnPoe2Tests.Kelaris_knives_erupt_and_maim",
    10561: "DjinnPoe2Tests.Naviras_Fracturing_breaks_the_chilled_ground_under_enemies",
    43426: "DjinnPoe2Tests.Naviras_Well_starts_the_recharge_at_once_and_hastens_it",
    23265: "DjinnPoe2Tests.Kelaris_blast_hits_harder_while_a_clone_stands",
    25653: "DjinnPoe2Tests.Kelaris_blades_grow_with_the_channel",
    36109: "DjinnPoe2Tests.Corpse_Beetles_come_from_corpses_and_explode",
    64591: "DjinnPoe2Tests.Ruzhans_Gambit_lays_eight_runes_that_erupt_under_an_enemy",
    25683: "DjinnPoe2Tests.Ruzhans_Reckoning_strikes_on_arrival_and_with_its_wave",
    14131: "DjinnPoe2Tests.Ruzhans_Fury_fires_two_volleys_of_ten",
    37: "YouthSkillsPoe2Tests.Maraketh_Artefacts_lets_cold_damage_ignite_as_fire_does",
    18262: "YouthSkillsPoe2Tests.Consideration_makes_fissures_branch_once_more",
    41401: "WildspeakerPoe2Tests.Vivid_Stampede_gains_a_wisp_per_ten_metres_and_an_attack_spends_them_all",
    27773: "WildspeakerPoe2Tests.Cathas_Guidance_gives_a_wisp_back_and_twenty_percent_more_damage_a_leap",
    46070: "WildspeakerPoe2Tests.A_roll_spends_a_feather_and_the_next_projectile_skill_has_two_more_projectiles",
    4367: "WildspeakerPoe2Tests.Feathers_come_every_four_seconds_up_to_three_and_the_gift_makes_them_half_again_as_fast",
    54955: ["CadigansMasterworkPoe2Tests.An_area_has_one_two_or_three_modifiers",
        "CadigansMasterworkPoe2Tests.They_stay_for_the_area_and_every_one_comes",
        "CadigansMasterworkPoe2Tests.Each_modifier_gives_its_stats",
        "CadigansMasterworkPoe2Tests.Enraging_comes_for_five_of_every_ten_seconds",
        "CadigansMasterworkPoe2Tests.Arcane_bursts_and_builds_up_stun_when_the_shield_is_gone",
        "CadigansMasterworkPoe2Tests.A_shock_or_chill_is_reflected",
        "CadigansMasterworkPoe2Tests.A_monsters_curse_is_reflected_at_its_own_strength",
        "CadigansMasterworkPoe2Tests.A_rare_monster_slain_by_an_attack_leaves_one_modifier_for_twenty_seconds",
        "CadigansMasterworkPoe2Tests.Opulent_raises_the_rarity_of_what_a_kill_drops",
        "CadigansMasterworkPoe2Tests.Momentum_halves_the_slows_on_the_player",
        "CadigansMasterworkPoe2Tests.Cold_damage_poisons_or_ignites_with_the_rune"],
    28492: ["KeystonesPoe2Tests.Iron_Reflexes_converts_before_the_increases",
        "KeystonesPoe2Tests.Iron_Reflexes_makes_the_evasion_armour"],
    41861: ["CompanionsPoe2Tests.The_limit_is_the_clients",
        "CompanionsPoe2Tests.Trusted_Kinship_favours_companion_skills"],
    33255: ["CompanionStatsPoe2Tests.Emergency_Aid_a_companion_drinks_when_it_reaches_low_life",
        "CompanionStatsPoe2Tests.Emergency_Aid_gives_the_companion_what_the_flask_gives_the_player"],
    36659: ["ArmourBreakPoe2Tests.Armour_can_be_broken_below_zero_down_to_the_monsters_own",
        "SupportConsumePoe2Tests.Fully_broken_armour_counts_once_for_a_type_whatever_applies_it"],
    47097: ["UniqueArmourAttacksPoe2Tests.Warcries_explode_the_corpses_in_their_area"],
    23352: ["SupportTriggers2Poe2Tests.Slain_cursed_enemies_explode_for_a_quarter_of_their_life"],
    37078: ["AscendancyGrantsPoe2Tests.Zealous_Inquisition_lets_a_slain_enemy_explode_for_its_whole_life"],
    55796: ["AscendancyGrantsPoe2Tests.Predatory_Instinct_reveals_45_percent_of_a_rare_enemys_life_in_three_or_four_segments",
        "AscendancyGrantsPoe2Tests.Predatory_Instinct_deals_more_while_the_life_is_in_a_weakness"],
    35187: ["AscendancyGrantsPoe2Tests.In_for_the_Kill_speeds_up_while_an_enemy_with_an_open_weakness_is_in_the_presence"],
    39595: ["UniquesArmourPoe2Tests.Gloves_are_fists_of_stone_while_worn_with_the_passive_alone",
        "UniquesArmourPoe2Tests.Way_of_the_Stonefist_needs_no_attributes_for_gloves"],
    15395: ["CompanionsPoe2Tests.Damage_and_attack_speed_are_one_sum_with_the_minions_own"],
    45228: ["CompanionsPoe2Tests.The_life_stat_raises_a_companion_and_no_other_minion",
        "CompanionStatsPoe2Tests.A_companions_areas_are_larger"],
    765: ["CompanionStatsPoe2Tests.A_companions_attack_gains_a_share_of_the_main_hand_weapon"],
    21519: ["CompanionsPoe2Tests.Damage_and_attack_speed_are_one_sum_with_the_minions_own",
        "PlayerStatCasesPoe2Tests.Each_stat_does_what_its_text_says"],
    37769: ["CompanionsPoe2Tests.Damage_and_attack_speed_are_one_sum_with_the_minions_own",
        "PlayerStatCasesPoe2Tests.Each_stat_does_what_its_text_says"],
    45602: ["DjinnPoe2Tests.Naviras_Oasis_recoups_damage",
        "DjinnPoe2Tests.Naviras_Oasis_overgrows_plants"],
    28254: ["WildspeakerPoe2Tests.Sacred_Unitys_stags_turn_to_an_enemy_within_sixty_degrees_of_their_way",
        "WildspeakerPoe2Tests.Sacred_Unitys_central_projectile_leaves_soaring_ground_after_a_feather",
        "CompanionStatsPoe2Tests.Sacred_Unity_regenerates_the_Wild_Protector",
        "CompanionStatsPoe2Tests.A_companion_takes_its_share_of_a_hit_before_the_player"],
    62743: ["CompanionsPoe2Tests.A_companion_comes_with_its_gem_and_fights"],
    56489: ["EquipmentNodesPoe2Tests.Idolatry_counts_the_idols_and_the_other_augments",
        "CompanionStatsPoe2Tests.Idols_and_immobilised_enemies_add_to_a_companions_increases"],
    39210: ["HonourboundPoe2Tests.Valour_comes_every_two_seconds_beside_a_rare_or_unique_monster",
        "HonourboundPoe2Tests.Ten_glory_consumed_give_four_valour",
        "HonourboundPoe2Tests.An_Honourbound_strike_takes_five_valour_and_launches_a_wave"],
    14460: ["HonourboundPoe2Tests.Oathsworn_gives_a_shrines_buff_for_twenty_seconds"],
    31116: ["GrantedByNodePoe2Tests.Grasp_of_the_Voids_Shade_explodes_when_it_is_destroyed"],
    18826: ["GrantedByNodePoe2Tests.What_the_node_calls_uses_its_skills_by_itself"],
    47184: ["GrantedByNodePoe2Tests.What_the_node_calls_uses_its_skills_by_itself", "CompanionMovesPoe2Tests.A_manifested_weapon_has_the_attack_of_its_type",
            "CompanionMovesPoe2Tests.A_manifested_swords_three_clones_swing_at_its_target", "CompanionMovesPoe2Tests.A_manifested_swords_clones_rupture_a_bleeding"],
    13174: ["GrantedByNodePoe2Tests.What_the_node_calls_uses_its_skills_by_itself"],
    37782: ["GrantedByNodePoe2Tests.What_the_node_calls_uses_its_skills_by_itself"],
    1739: ["GrantedByNodePoe2Tests.Hollow_Form_Techniques_images_strike_while_it_is_channelled"],
    55212: ["GrantedByNodePoe2Tests.A_Bannerlords_Standard_stands_at_the_planted_banner"],
    4106: ["GrantedByNodePoe2Tests.A_Bannerlords_Standard_stands_at_the_planted_banner"],
    21650: ["GrantedByNodePoe2Tests.A_Bannerlords_Standard_stands_at_the_planted_banner"],
    20710: ["GrantedByNodePoe2Tests.A_Bannerlords_Standard_stands_at_the_planted_banner"],
    44073: ["GrantedByNodePoe2Tests.A_Bannerlords_Standard_stands_at_the_planted_banner"],
}

# graph id -> what of a node with a server mark is inferred or not done.
PARTLY = {
    39210: "inferred: the wave's angle (the server's usual cone of 60 degrees; the client's is a parameter not found), Valour for each full ten Glory of one use; the wave is not drawn: its message needs the height of the ground, which the server does not have",
    14460: "inferred: the shrines are those The Hammer of Faith picks from, each as likely",
    23352: "inferred: the explosion reaches 2 metres, as the game's text of a like explosion says",
    37078: "inferred: the explosion reaches 2 metres, as the game's text of a like explosion says; nothing names an effect for it, so it is not shown",
    47097: "inferred: each corpse's explosion has the area of Detonate Dead, and nothing of the player's raises a share of a corpse's life",
    55796: "that there are three or four segments is from the web (poe2wiki); inferred: either is as likely, they are equally long and anywhere on the bar",
    35187: "what a Weakness is: see Predatory Instinct (55796)",
    36659: "inferred: a break below 0 does not start the fifteen seconds anew; the client's own debuff for it is not sent",
    39595: "inferred: a mod keeps its share of the roll in its new range",
    62743: "its numbers: CompanionMovesPoe2Tests, CompanionClipMovesPoe2Tests",
    4106: "its numbers, as the other Standards': StandardsPoe2Tests",
    31116: "its numbers: VoidIllusionPoe2Tests",
    18826: "its numbers: KeeperOfTheFlamePoe2Tests",
    47184: "inferred: when it uses its additional attack (as soon as that is ready and reaches), that the quarterstaff's sweep hits once, and that a sword's clones turn to where the target is as they appear; not seen in the client: the sword's clones",
    13174: "its numbers: DemonMagusPoe2Tests",
    37782: "its numbers: AlignFatePoe2Tests",
    1739: "its numbers: HollowFormPoe2Tests",
    54955: "inferred: the runes are equally likely; Enraging begins with the area; the nova has the player's level and is no damage of the player's; what is reflected has its strength before the player's own modifiers. The Sentry and the icon were seen in the client on 2026-12-27 (one buff, Game_POE2_MASTERWORK_BUFF=0 leaves it out), its tooltip with the runes not",
    60964: "the life loss: Restraint_spreads_the_life_a_hit_takes_by_the_rage",
    32905: "that an opened passive does not lead on to others is inferred",
    18678: "the client is told the plain seconds: its own clock runs the buff slower (0x14230babe)",
    63002: "the client is told the plain seconds: its own clock runs the buff slower (0x14230babe)",
    30996: "costs under blue and the walk penalty under green supports: AscendancyGemsPoe2Tests",
    32637: "the accuracy penalty is the client's (0x142314f7e); that deflection uses it too is inferred",
    27091: "fewer critical hits of the blinded: Stolen_Sight_makes_the_enemies_the_player_blinded_score_fewer_critical_hits",
    33215: "acts on Voltaic Mark only",
    53403: "unfinished in the client ([DNT]): the data give it no effect, so only its quest flag is a rule",
    64601: "the default unarmed attack (no gem) keeps the class's fist damage; bonuses 'with Quarterstaves' are not counted",
    37484: "only a warcry's Rage cost spends Rage on this server so far",
    11230: "inferred: the first spells come with the use, and an Invocation still triggering is not used again",
    61991: "both halves are tested; the smaller movement penalty in DeadeyeAscendancyPoe2Tests.Running_Assault_takes_40_percent_of_the_penalty_away",
    5817: "the skill in play; that the node grants it is a test of its own (AscendancySkillsPoe2Tests)",
    18348: "hits only: damage over time on the player keeps its type",
    59759: "the physical damage taken as chaos: hits only",
    28153: "the later damage is 30% of what the hit dealt after mitigation, and is not mitigated again: inferred",
    33570: "that increases of mana regeneration count for the regeneration from life is inferred",
    2810: "after the energy shield, what is left keeps the hit's ratio of types: inferred",
    34313: "no monster's hit is critical on this server, so the unlucky critical chance has nothing to act on",
    59913: "inferred: the reapplication of a consumed mark waits five seconds too (the text says \"a few\"), the nearest enemy comes first, "
           "the triggered mark pays its cost; only Voltaic Mark is consumed on this server; how the client draws it is not seen",
    33979: "the player keeps no charge and the allies in the presence gain it (tested, AllyItemsPoe2Tests)",
    55048: "no monster's hit is critical on this server, so the 50% more critical damage taken has nothing to act on",
    16498: "the stun threshold (tested); the ailment threshold has no test",
    2857: "the two shocks add up: inferred",
    29871: "acts on Voltaic Mark only",
    49165: "acts on Voltaic Mark only",
    41875: "attacks only: not on a spell's projectiles",
    56605: "the dodge roll itself avoids nothing on this server",
    34497: "\"started\" inferred: from no damage over time to some",
    49547: "what counts as prevented is inferred",
    55208: "the rounding of the halved values is inferred",
    45202: "a totem without its Spirit is not placed: inferred",
    30115: "the rounding of the grown values is inferred",
    9988: "a body armour worn before the node is allocated stays on and grants nothing",
    1718: "each line has a test of its own (Life_leeches_…, Vaal_Artefacts_lowers_…); inferred: an attack hit that aggravates counts the bleeding it inflicts itself too",
    4891: "the charges a kill: Charm_nodes_give_more_charges_a_kill",
    57819: "speed and critical hits: Integrated_Efficiency_raises_speed_for_each_green_and_criticals_for_each_blue_support",
    26085: "the allies' part is in, without a test; its extra damage keeps the hit's own element",
    61985: "inferred: the 35% is each chill's, and the two add up",
    17646: "inferred: the share is of the maximum life, a whole percent each of the range alike",
    35762: "inferred: a skill cannot be used without the Rage",
    36564: "inferred: how the reserved life is rounded",
    24039: "inferred: how the reserved life is rounded",
    46644: "inferred: how the reserved life is rounded",
    52374: "Cost Efficiency of the skills totems use: a totem of this server pays no cost",
    62804: "no monster of this server inflicts Corrupted Blood on the player, so the immunity has nothing to act on",
    37523: "inferred: one use for each shot of the player's",
    3704: "inferred: a monster's cooldown takes the rate it has when it begins; the client is not told of the lost focus",
    55135: "inferred: the 50% less multiplies for each failed roll",
    58646: "inferred: one Adaptation more than the most replaces the oldest",
    10987: "the draw is the client's own (0x141daf971); the 20% for repeated spells to repeat once more is open: the server repeats no spell",
    51546: "inferred: which of the server's states count as Immobilised (freeze, electrocution, heavy stun, pin)",
    26638: "the client is told of no afterimage: which message draws them is not known",
    12876: "that the recharge begins with the channel, without its delay, is inferred",
    60556: "that the circle is round the player is inferred",
    10155: "that the circle is round the player is inferred",
    65518: "that 50 % is the share of its damage a raised monster deals is inferred from the client's wording; whether a unique monster rises is not known, so none does",
    64031: "the higher ailment chance and Immobilisation build-up while Unbound are open: their values are not in the data found",
    50098: "inferred: each colour is as likely, and a new purple flame renews all of them",
    27667: "inferred: the life falls to 85% when the curse lands and does not come back; no monster of this server regenerates life, so the second line has nothing to act on",
    34817: "Dreamer's Wrath, which sets the explosions off without a kill, is not there; whether the killing hit itself leaves Decay is inferred (it does not)",
    9029: "how strong the shock of an electrocution is is inferred (as any shock)",
    7979: "that an attack consumes one surge of each type, and that a gain starts the time of all of that type again, is inferred",
    18940: "that the charges used stats change its five as a grenade's is inferred; freezing what is primed and the 20% longer freeze have no test of this skill",
    56618: "that the charges used stats change its five as a grenade's is inferred",
    38004: "that the charges used stats change its five as a grenade's is inferred; how near an ignited enemy must be and how long the smaller flasks fly is not in the data, and the client is sent no flask for them",
    9710: "that the charges used stats change its five as a grenade's is inferred",
    58379: "that the charges used stats change its five as a grenade's is inferred; the cloud counts the poisons of all targets together (inferred); its 30% more damage a poison and its explosion by a Detonator skill have no test of this skill",
    60298: "that an attack combusts once, at the first enemy it hits, is inferred; the buff that shows the attacks left was not found",
    28745: "that the three skills are equally likely, where they fall and when Crash Lightning's pulses come is inferred",
    15275: "the attack speed half; no totem of this server casts spells yet, so the cast speed half does nothing",
    # The Master at Arms, Infiltrator, Assassin, Disciple of Varashta and Spirit Walker.
    12799: "its stacks and the death of lesser enemies: KillstreakPoe2Tests.Slain_rares_and_uniques_give_Reapers_Touch_which_kills_the_lesser",
    40578: "inferred: a projectile still uses up one of a tempest's hits",
    53147: "inferred: skill_leylines_density_per_myriad counts Leylines per 10,000 square metres, one in each square of that share; all dissipate together",
    9043: "inferred: where the runes lie that are in front of no enemy",
    38263: "inferred: the cross lies along the axes of the grid; Hazard skills of other files call ReleaseDarts themselves",
    42117: "inferred: it holds the hazards its Pulse reaches, and their time stands still",
    29322: "inferred: whole percents of Neurotoxin",
    15108: "the skill: The_extraction_takes_from_four_targets_..., The_extraction_stops_at_fifty_..., A_blade_deals_its_levels_share_...; inferred: a blade reaches the arm at 300 cells a second; the arm as a worn item and the blades' look are for the lab",
    49874: "the Guard of mana flasks is built with the item stats",
    46444: "the Intimidation: Determination_intimidates_the_presence_on_a_kill",
    13437: "the leech and the final strike: Conviction_leeches_a_fifth_of_the_blood_loss_on_a_killing_blow, Conviction_performs_a_final_strike_twice",
    32705: "the summon and its invulnerability: A_Barya_summons_its_djinn_whom_nothing_hurts; allies inside the bubble are not covered",
    34207: "the brand: Ruzhans_brand_explodes_after_three_seconds_three_at_most; inferred: where he emerges",
    13289: "inferred: the knives erupt half a second after they land",
    64591: "inferred: the runes' pattern",
    25653: "inferred: a stage each of Kelari's cast times",
    37: "strength and the sand disks' wind blades: Maraketh_Artefacts_makes_sand_disks_inflict_wind_blades",
    18262: "block and Spirit: Consideration_gives_block_and_spirit; the branch's angle and side are the client's rolls (0x141c24d50); ours: Storm Wave's branches run over what is left of its length; Glacial Cascade does not branch",
    41401: "inferred: the clip starts anew after the second landing; the stags' look is for the lab",
    30233: "a modifier whose daemon deals damage or lays ground gives nothing, as with Behead; ours: the random modifier is one that does something for a player here, by the weights of a monster without a tag of its own",
    7040: "ours: a banner that stood goes when the ride begins; its own standard is not drawn in the client (no message for it is known)",
    1988: "ours: the squad stands on the player's own cell at the Command; the volleys' look is for the lab",
    46070: "the levels: The_empowerment_has_its_levels_speed_and_cold_...; inferred: how long the empowerment lasts",
    4367: "Soaring Ground: The_central_arrow_of_an_empowered_skill_leaves_soaring_ground; allies on it are not covered",
}

# graph id -> seen in the real game.
CLIENT = {}

# graph id -> why a node without a server mark is open.
OPEN = {
    39411: "one totem more is in and tested (AscendanciesPoe2Tests.Answered_Call_allows_one_totem_more); the Ancestral Spirit that comes with a totem is not summoned: which monster it is, its level and how long it stays are in no table found (AncestralSpiritsPlayer has no minion type)",
    41076: "Flame Training's 4% as extra chaos and its 5 stacks are in the data; how long a stack lasts is neither in the buff (chayulas_teachings), nor in its text, nor in the client's code found",
    24868: "the server slows nothing of the player's itself: the client works the speed out, so this is for the lab",
    23587: "the radius of the chilled ground is not in the data found",
    7621: "the radius of the shocked ground is not in the data found",
    14424: "its circle, life loss, damage over time and life on kill are in and tested (AscendancyGrantsPoe2Tests.Covenant_of_Ghorr_costs_life_for_damage_over_time_and_life_on_kill); the swarms of Bloatflies are not: how many come is not in the data found",
    4086: "the amounts are known (KeywordPopups TacticianTotemBuff, buffs tactician_*_aura); how far an aura reaches is not in the data found, so none is given",
    34567: "the skill has no duration in the data found",
    # The Master at Arms, Infiltrator, Assassin, Disciple of Varashta and Spirit Walker.
    39887: "capture, the limit of one and the movement speed are built on fix/companions (TameBeastPoe2Tests.The_Natural_Order_...); which Azmeri Spirits possess the beast, and what each gives, is in no table found",
    52006: "the Squire comes, wears equipment and fights with Game_POE2_SQUIRE=1 (SquirePoe2Tests, SquireFightsPoe2Tests); not seen in the client yet",
}


def strings():
    found = set()
    for f in glob.glob(os.path.join(ROOT, "src", "GameServer.Core", "**", "*.cs"), recursive=True):
        if os.sep + "obj" + os.sep in f or os.path.basename(f).startswith("Poe2SkillStatKeys"):
            continue
        with open(f, encoding="utf-8", errors="replace") as h:
            found.update(re.findall(r'"([^"\\\n]+)"', h.read()))
    return found


def tests():
    found = set()
    for f in glob.glob(os.path.join(ROOT, "tests", "GameServer.Core.Tests", "*.cs")):
        with open(f, encoding="utf-8", errors="replace") as h:
            for name in re.findall(r"public (?:async Task|void) (\w+)\(", h.read()):
                found.add(os.path.basename(f)[:-3] + "." + name)
    return found


def load(name):
    with open(os.path.join(ROOT, "data", "poe2", name), encoding="utf-8") as h:
        return json.load(h)


# What belongs to the whole tree and to no single node: (what, text, tests, what is open).
P, S = "PassiveRulesPoe2Tests.", "PassiveStatsPoe2Tests."
RULES = [
    ("Jewel sockets", "a jewel in an allocated socket gives its stats, reaches the passives in its radius and is saved",
     ["TreeJewelsPoe2Tests.A_jewel_goes_into_an_allocated_socket_counts_there_and_is_saved_with_its_cell",
      "TreeJewelsPoe2Tests.A_socket_takes_only_what_the_clients_check_lets_in",
      "TreeJewelsPoe2Tests.A_radius_jewel_reaches_as_far_as_the_clients_multiplier_lets_it",
      "TreeJewelsPoe2Tests.The_effect_of_passives_in_the_radius_raises_what_they_have_and_what_the_jewel_adds",
      "TreeJewelsPoe2Tests.The_Adorned_raises_corrupted_magic_jewels_and_Grand_Spectrum_counts_its_kind",
      "TreeJewelsPoe2Tests.A_jewel_opens_unconnected_passives_in_its_radius_and_stays_while_one_is_taken",
      "TreeJewelsPoe2Tests.Split_Personality_lets_the_tree_grow_from_another_start",
      "TreeJewelsPoe2Tests.A_jewel_in_the_tree_raises_the_damage_of_a_hit"],
     "the right click that takes a jewel out; the uniques that change the tree (poe2-passive-tree.md, \"Jewel sockets\")"),
    ("Attribute choice", "+5 of the attribute chosen, changed for the same point",
     [S + "Every_attribute_node_gives_five_of_the_attribute_chosen_and_nothing_without_a_choice",
      S + "The_presets_attribute_nodes_change_their_choice_in_the_session",
      P + "An_attribute_node_takes_an_attribute_and_later_another_for_the_same_point"], ""),
    ("Weapon set points", "a node of a weapon set counts only while that set is in use",
     [P + "With_the_rules_a_weapon_set_node_is_kept_echoed_and_saved",
      P + "A_weapon_set_nodes_stats_count_only_while_its_set_is_in_use",
      P + "The_client_counts_weapon_set_nodes_once_for_both_sets_and_ascendancy_nodes_apart",
      P + "Without_weapon_set_points_a_weapon_set_node_is_refused"], ""),
]

# Measures every ascendancy node whose every stat has a case in player-stat-cases.tsv, and which grants no skill, by those cases.
WALKED = "AscendancyTreePoe2Tests.Every_node_is_taken_from_its_start_gives_its_stats_and_choices_and_comes_back"
PLAIN = "PlayerStatCasesPoe2Tests.Each_plain_ascendancy_node_does_what_its_text_says"


def cases():
    with open(os.path.join(ROOT, "tests", "GameServer.Core.Tests", "Data", "player-stat-cases.tsv"), encoding="utf-8") as h:
        return {l.split("\t")[0] for l in h if l.strip() and l[0] != "#"}


def named_tests(mark):
    return [mark] if isinstance(mark, str) else mark


def main():
    have, measured = tests(), cases()
    missing = {t for t in [*(n for m in SERVER.values() for n in named_tests(m)), PLAIN, WALKED, *(n for r in RULES for n in r[2])] if t not in have}
    if missing:
        sys.exit("no such test: " + ", ".join(sorted(missing)))
    passives = {e["graphId"]: e for e in load("passives.json")}
    tree = load("passive-tree.json")
    rows = {a["row"]: a for a in tree["ascendancies"]}
    named, table = strings(), sd.descriptions()
    groups = collections.OrderedDict([("Keystones", [])])
    for a in sorted(rows.values(), key=lambda a: a["name"]):
        if not a.get("disabled") and "DNT" not in a["name"]:
            groups[a["name"]] = []
    for key, n in tree["nodes"].items():
        e = passives.get(int(key))
        if e is None:
            continue
        if "asc" in n:
            if rows[n["asc"]]["name"] in groups:
                groups[rows[n["asc"]]["name"]].append(e)
                # The options of a multiple choice, which the tree lists without their ascendancy.
                groups[rows[n["asc"]]["name"]] += [passives[c] for c in e.get("choices") or []
                                                   if c in passives and "asc" not in tree["nodes"].get(str(c), {})]
        elif e.get("keystone") and "UNUSED" not in e["name"] and not any(s[0].startswith(("atlas_", "map_", "dummy_")) for s in e["stats"]):
            groups["Keystones"].append(e)

    unknown = set(SERVER) | set(OPEN) | set(PARTLY) | set(CLIENT)
    lines, counts = [], []
    for name, nodes in groups.items():
        if not nodes:
            continue
        server = client = 0
        lines += ["", f"## {name}", "", "| Node | Graph id | Text | Server | Client | Open |", "|---|---|---|---|---|---|"]
        for e in sorted(nodes, key=lambda e: (e["name"], e["graphId"])):
            g = e["graphId"]
            unknown.discard(g)
            text = " / ".join(dict.fromkeys(sd.english(s[0], table).replace("{0}", str(s[2])).replace("{}", str(s[2])).replace("{0:+d}", f"{s[2]:+d}")
                                            or f"`{s[0]}` {s[2]}" for s in e["stats"]))
            if e.get("grantedGem"):
                text = " / ".join(x for x in (f"Grants Skill: {e['grantedGem'].split('/')[-1]}", text) if x)
            mark, seen = SERVER.get(g), CLIENT.get(g)
            if (mark is None and g not in OPEN and e["stats"] and not e.get("grantedGem") and e["id"].startswith("Ascendancy")
                    and all(s[0] in measured for s in e["stats"])):
                mark = PLAIN
            # The nodes that are a start, a choice or points and nothing else: walked by the test for every ascendancy.
            if (mark is None and g not in OPEN and not e["stats"] and not e.get("grantedGem") and e["id"].startswith("Ascendancy")
                    and (e.get("ascendancy") or e.get("choices") or e.get("points") or tree["nodes"].get(str(g), {}).get("weaponPoints"))):
                mark = WALKED
            server += mark is not None
            client += seen is not None
            if mark:
                why = PARTLY.get(g, "each choice has its own row" if mark == WALKED and e.get("choices") else "")
            elif g in OPEN:
                why = OPEN[g]
            elif not e["stats"] and not e.get("grantedGem"):
                why = "no stat: a start, a choice or points; needs a test of the tree's rules"
            else:
                lacking = [s[0] for s in e["stats"] if s[0] not in named]
                why = "no source reads " + ", ".join(f"`{s}`" for s in lacking) if lacking else "no test in play yet"
            cell = (lambda s: s.replace("|", "\\|"))
            lines.append(f"| {cell(e['name']) or '-'} | {g} | {cell(text)} | {'<br>'.join(f'`{m}`' for m in named_tests(mark)) if mark else ''} | {cell(seen or '')} | {cell(why)} |")
        counts.append((name, len(nodes), server, client, len(nodes) - server))
    unknown -= GONE
    if unknown:
        sys.exit("not a keystone or ascendancy node of this build: " + ", ".join(map(str, sorted(unknown))))

    total = [sum(c[i] for c in counts) for i in range(1, 5)]
    print("nodes %d, server %d, client %d, open %d" % tuple(total))
    if "--check" in sys.argv:
        return
    head = ["# Keystones and ascendancy nodes: what is confirmed", "",
            "Written by `scripts/re/poe2/keystone_ledger.py`; change the script's tables, not this file.", "",
            "- **Server**: a test uses the node in play, and the result differs from without it by what the text says.",
            "- **Client**: seen in the real game.",
            "- **Open**: no server mark yet, with the reason; beside a server mark, what of the node is inferred or not done.",
            "  \"No test in play yet\" means that a source names every stat, which proves nothing about the effect.",
            "- **Text**: the client's text with the data's raw value, so per minute, in milliseconds or in hundredths where the",
            "  client shows seconds or percent, and with the sign of the stat where the client writes \"less\" or \"reduced\".", "",
            "| Group | Nodes | Server | Client | Open |", "|---|---|---|---|---|"]
    head += [f"| {n} | {a} | {s} | {c} | {o} |" for n, a, s, c, o in counts] + ["| **All** | %d | %d | %d | %d |" % tuple(total)]
    head += ["", "## The whole tree", "", "| Rule | What it does | Server | Client | Open |", "|---|---|---|---|---|"]
    head += [f"| {n} | {x} | {'<br>'.join(f'`{m}`' for m in names)} | | {o} |" for n, x, names, o in RULES]
    with open(OUT, "w", encoding="utf-8", newline="\n") as h:
        h.write("\n".join(head + lines) + "\n")


if __name__ == "__main__":
    main()
