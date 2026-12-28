"""Self-check of gems.py's level requirement on hand-made rows (no game files needed).

    python scripts/re/poe2/test_gems.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")
"""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import gems  # noqa: E402


class SupportRecordTests(unittest.TestCase):
    def test_only_known_record_keys_use_the_order_of_the_supplied_build(self):
        pin = "virtual_pinned_art_variation"
        mark = "active_skill_show_overload_range"
        self.assertEqual({mark: 1, pin: 3}, gems.support_record_keys([mark, "unused", pin]))
        self.assertEqual({pin: 1}, gems.support_record_keys([pin]))
        self.assertFalse(gems.support_record_keys([]))


class SpellCritTest(unittest.TestCase):
    def test_crit_is_per_payload_and_optional_on_old_tables(self):
        row = dict(AdditionalStats=[], AdditionalStatsValues=[], FloatStats=[], BaseResolvedValues=[], BaseMultiplier=0)
        sets = gems.level_sets([], [], [row, dict(row, SpellCritChance=750)], [1, 2], [0, 1])
        self.assertNotIn("spellCrit", sets[0])
        self.assertEqual(750, sets[1]["spellCrit"])


class ReadiedSkillTest(unittest.TestCase):
    def test_flat_bonus_stays_on_buff_and_tempest_has_a_continuous_cost(self):
        key = "charged_staff_attack_minimum_added_lightning_damage_per_stack"
        row = dict(AdditionalStats=[], AdditionalStatsValues=[], FloatStats=[0], BaseResolvedValues=[7], BaseMultiplier=0)
        self.assertEqual(7, gems.level_sets([], [key], [row], [1], [0])[0]["stats"][key])
        self.assertEqual(60, gems.active_costs("ManaTempestPlayer", ["ManaPercentPerMinute"], [0], [60])["manaPercentPerMinute"])

    def test_active_child_uses_the_matching_effect_level_and_its_own_stats(self):
        key = "active_skill_base_area_of_effect_radius"
        child = dict(Id="ChargedStaffShockwavePlayer", StatSet=0, AdditionalStatSets=[], CastTime=300)
        main = dict(ConstantStats=[0], ConstantStatsValues=[15], ImplicitStats=[])
        row = dict(AdditionalStats=[0], AdditionalStatsValues=[23], FloatStats=[], BaseResolvedValues=[], BaseMultiplier=7500)
        result = gems.active_child("ChargedStaffPlayer", [None, 0, 1], [dict(Id="Other"), child], 2,
                                   {1: {1: 10, 2: 11}}, [main], [key], [row], {(0, 2): 0}, {0: 7500}, {0: {key: 23}})
        self.assertEqual((1, 11, [0]), (result["effect"], result["gepl"], result["rows"]))
        self.assertEqual(23, result["stats"][key])
        self.assertEqual([7500, 23], result["hits"][0][:2])

    def test_a_missing_child_does_not_copy_the_lower_level(self):
        child = dict(Id="ChargedStaffShockwavePlayer", StatSet=5, AdditionalStatSets=[])
        result = gems.active_child("ChargedStaffPlayer", [0], [child], 2, {0: {1: 10}}, [], [], [], {(5, 1): 7}, {}, {})
        self.assertIsNone(result)


class TriggerTest(unittest.TestCase):
    def test_natures_exchange_requires_both_the_guard_and_the_cold_thorns_range(self):
        effect = "TriggeredMorrigansInsightPlayer"
        stats = ["morrigan_ward_gain_X_guard", "morrigan_ward_thorns_maximum_base_cold_damage",
                 "morrigan_ward_thorns_minimum_base_cold_damage"]
        rows = [dict(StatSet=5, GemLevel=1, FloatStats=[0, 2, 1], BaseResolvedValues=[16, 3, 5]),
                dict(StatSet=5, GemLevel=2, FloatStats=[1, 2], BaseResolvedValues=[6, 4])]
        self.assertEqual({effect: {1: {"guard": 16, "min": 3, "max": 5}}},
                         gems.trigger_damage([{"Id": effect, "StatSet": 5}], rows, stats))

    def test_static_shocks_keeps_attack_and_spell_ranges_separate(self):
        spell = "TriggeredStaticShocksPlayer"
        attack = "TriggeredStaticShocksAttackPlayer"
        effects = [{"Id": spell, "StatSet": 1}, {"Id": attack, "StatSet": 2}]
        stats = ["main_hand_weapon_minimum_lightning_damage", "main_hand_weapon_maximum_lightning_damage",
                 "spell_minimum_base_lightning_damage", "spell_maximum_base_lightning_damage"]
        rows = [{"StatSet": i, "GemLevel": 7, "FloatStats": [3, 2, 1, 0], "BaseResolvedValues": [18, 4, 30, 9]}
                for i in (1, 2)]
        rows.append({"StatSet": 2, "GemLevel": 8, "FloatStats": [2, 3], "BaseResolvedValues": [1, 3]})
        self.assertEqual({spell: {7: {"min": 4, "max": 18}}, attack: {7: {"min": 9, "max": 30}}},
                         gems.trigger_damage(effects, rows, stats))

    def test_physical_spire_and_slicing_use_distinct_child_scaling(self):
        effects = [{"Id": "TriggeredBoneSpirePlayer", "StatSet": 8}, {"Id": "TriggeredSupportDismemberPlayer", "StatSet": 9}]
        rows = [{"StatSet": 8, "GemLevel": 3, "FloatStats": [1, 0], "BaseResolvedValues": [27, 17]},
                {"StatSet": 9, "GemLevel": 4, "BaseMultiplier": -4600}]
        names = ["spell_minimum_base_physical_damage", "spell_maximum_base_physical_damage"]
        self.assertEqual({"TriggeredBoneSpirePlayer": {3: {"min": 17, "max": 27}},
                          "TriggeredSupportDismemberPlayer": {4: {"scale": 5400}}}, gems.trigger_damage(effects, rows, names))

    def test_children_read_exact_levels_and_named_damage_in_either_order(self):
        effects = [{"Id": "LivingLightningZapSpell", "StatSet": 7},
                   {"Id": "TriggeredArmourExplosionPlayer", "StatSet": 3}]
        rows = [{"StatSet": 7, "GemLevel": 3, "FloatStats": [1, 0], "BaseResolvedValues": [17, 4]},
                {"StatSet": 3, "GemLevel": 2, "BaseMultiplier": -2500},
                {"StatSet": 7, "GemLevel": 2, "FloatStats": [1], "BaseResolvedValues": [12]},
                {"StatSet": 9, "GemLevel": 1}]
        stats = ["spell_minimum_base_lightning_damage", "spell_maximum_base_lightning_damage"]
        self.assertEqual({"LivingLightningZapSpell": {3: {"min": 4, "max": 17}},
                          "TriggeredArmourExplosionPlayer": {2: {"scale": 7500}}},
                         gems.trigger_damage(effects, rows, stats))


class SupportTest(unittest.TestCase):
    def test_fork_penalty_is_not_an_unconditional_damage_multiplier(self):
        names = ["support_fork_forked_projectile_damage_+%_final", "support_test_damage_+%_final"]
        sets = [{"ConstantStats": [0, 1], "ConstantStatsValues": [-30, 20]}]
        self.assertEqual(20, gems.support(sets, names, 0, {"CostMultiplier": 110})["more"])


class AttackTimeTest(unittest.TestCase):
    def test_per_level_attack_time_keeps_the_speed_multiplier(self):
        row = {"AttackSpeedMultiplier": -20, "_23": 1000}
        level, _ = gems.attack_skill({}, None, row, [], {})
        self.assertEqual({"speed": -20, "attackMs": 1000}, level)

    def test_zero_or_missing_attack_time_leaves_the_stat_set_in_effect(self):
        for extra in ({}, {"_23": 0}):
            level, _ = gems.attack_skill({}, None, {"AttackSpeedMultiplier": 0, **extra}, [], {})
            self.assertNotIn("attackMs", level)


class RequiredLevelsTest(unittest.TestCase):
    def test_the_progressions_level_wins_and_the_effects_fills_in_where_it_is_zero(self):
        self.assertEqual([[1, 1], [2, 3], [3, 6]], gems.required_levels({3: 6, 1: 0, 2: 3}, {1: 1.0, 2: 9.0, 3: 9.0}))

    def test_a_single_level_gem_takes_the_whole_part_of_its_effects_level(self):
        self.assertEqual([[1, 65]], gems.required_levels({1: 0}, {1: 65.9}))

    def test_a_fixed_level_gem_has_only_its_own_level(self):
        self.assertEqual([[8, 26]], gems.required_levels({8: 26}, {1: 1.0}))

    def test_a_level_without_a_row_needs_nothing(self):
        self.assertEqual([[1, 0]], gems.required_levels({1: 0}, {}))
        self.assertEqual([], gems.required_levels({}, {1: 5.0}))


class InherentGoldTest(unittest.TestCase):
    def test_prices_are_listed_by_skill_level(self):
        rows = [{"Skill": 7, "Level": 2, "Price": 52}, {"Skill": 7, "Level": 1, "Price": 28}, {"Skill": 9, "Level": 1, "Price": 40}]
        self.assertEqual({7: [28, 52], 9: [40]}, gems.inherent_gold(rows))

    def test_a_missing_level_is_refused(self):
        with self.assertRaises(ValueError):
            gems.inherent_gold([{"Skill": 7, "Level": 1, "Price": 28}, {"Skill": 7, "Level": 3, "Price": 99}])


if __name__ == "__main__":
    unittest.main()
