"""Self-check of gems.py on hand-made rows (no game files needed): level requirements, prices, attack times, quality, stat sets.

    python scripts/re/poe2/test_gems.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")
"""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import gems  # noqa: E402


class AddedAttackTime(unittest.TestCase):
    def test_the_stat_of_0_5_5_is_kept(self):
        values = gems.combat([{"ConstantStats": [0], "ConstantStatsValues": [550], "ImplicitStats": []}],
                             ["total_attack_time_+_ms"], {}, [0], [None])
        self.assertEqual(550, gems.added_attack_ms(values, {}))

    def test_the_level_row_of_1_0_gives_it(self):
        values = gems.combat([{"ConstantStats": [], "ConstantStatsValues": [], "ImplicitStats": []}], [], {}, [0], [None])
        self.assertEqual(650, gems.added_attack_ms(values, {"_23": 650}))
        self.assertEqual(0, gems.added_attack_ms(values, {"_23": 0}))


class Quality(unittest.TestCase):
    def test_each_effect_has_its_stats_and_the_sets_they_apply_to(self):
        rows = [{"GrantedEffect": 7, "Stats": [1], "StatsValuesPermille": [750], "ApplyToStatSets": [1]},
                {"GrantedEffect": 8, "Stats": [0], "StatsValuesPermille": [2000], "ApplyToStatSets": []},
                {"GrantedEffect": 9, "Stats": [], "StatsValuesPermille": [], "ApplyToStatSets": []}]
        self.assertEqual({7: [["b", 750, [1]]], 8: [["a", 2000, [0]]]}, gems.quality_stats(rows, ["a", "b"]))


class StatSetRows(unittest.TestCase):
    def test_a_set_with_one_row_has_it_at_every_level_and_one_with_several_only_at_its_own(self):
        rows, by_set = {("main", 1): 10, ("main", 2): 11, ("once", 1): 20}, {"main": [10, 11], "once": [20]}
        self.assertEqual(11, gems.stat_set_row(rows, by_set, "main", 2))
        self.assertEqual(20, gems.stat_set_row(rows, by_set, "once", 2))      # Ice Nova's second set
        self.assertIsNone(gems.stat_set_row(rows, by_set, "main", 3))
        self.assertIsNone(gems.stat_set_row(rows, by_set, "none", 1))


class GemKind(unittest.TestCase):
    def kind(self, support=False, **gem):
        return gems.gem_kind(gem, {"IsSupport": support})

    def test_1_0_goes_by_the_spirit_flag(self):
        self.assertEqual("spirit", self.kind(GemType=0, _33=True))    # Herald of Ash
        self.assertEqual("spirit", self.kind(GemType=2, _33=True))    # Blasphemy
        self.assertEqual("skill", self.kind(GemType=2, _33=False))    # Pounce, Spell Totem
        self.assertEqual("skill", self.kind(GemType=0, _33=False))
        self.assertEqual("support", self.kind(support=True, GemType=1, _33=False))

    def test_0_5_5_goes_by_the_gem_type(self):
        self.assertEqual("spirit", self.kind(GemType=2))
        self.assertEqual("skill", self.kind(GemType=0))


class ExperienceLists(unittest.TestCase):
    def test_a_type_of_one_level_has_its_experience_up_to_it(self):
        def row(t, level, experience):
            return {"ItemExperienceType": t, "ItemCurrentLevel": level, "Experience": experience}
        self.assertEqual({0: [0, 768], 44: [0] * 14}, gems.experience_lists([row(0, 1, 0), row(0, 2, 768), row(44, 14, 0)]))


class Triggered(unittest.TestCase):
    def test_each_is_named_once(self):       # the server finds them by this id
        self.assertEqual(len(gems.TRIGGERED), len(set(gems.TRIGGERED)))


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
