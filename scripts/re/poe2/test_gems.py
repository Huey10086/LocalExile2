"""Self-check of gems.py's level requirement on hand-made rows (no game files needed).

    python scripts/re/poe2/test_gems.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")
"""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import gems  # noqa: E402


class VariationTest(unittest.TestCase):
    def test_secondary_rows_keep_their_slots_when_only_the_primary_levels_up(self):
        effect = {"StatSet": 3, "AdditionalStatSets": [4, 5]}
        rows = {(3, 1): 7, (3, 2): 8, (4, 1): 0, (5, 1): 11, (5, 2): 12}
        self.assertEqual([8, 0, 12], gems.part_rows(effect, 2, rows))
        self.assertIsNone(gems.part_rows(effect, 3, rows)[0])

    def test_action_defaults_preserve_explicit_hit_art(self):
        row = {"Id": "Test", "ImplicitStats": [], "ConstantStats": [0], "ConstantStatsValues": [91]}
        parts = gems.gem_sets([row], ["damage_hit_effect_index"], [0, 0], {"SkillID": 5, "_22": 4, "_23": 30})
        self.assertEqual({"skill_behaviour_variation": 5, "skill_art_variation": 4,
                          "damage_hit_effect_index": 91}, parts[0]["stats"])
        self.assertEqual({"damage_hit_effect_index": 91}, parts[1]["stats"])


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


if __name__ == "__main__":
    unittest.main()
