"""Self-check of gems.py's skill costs on hand-made rows (no game files needed).

    python scripts/re/poe2/test_gem_costs.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")
"""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import gems  # noqa: E402

TYPES = ["Mana", "Life", "ManaPercent", "ManaPerMinute", "LifePerMinute"]


class CostsTest(unittest.TestCase):
    def test_blood_rage_retains_its_flat_life_cost_without_leaking_it_to_other_effects(self):
        self.assertEqual({"lifeCost": 33, "mana": 4},
                         gems.active_costs("BloodRagePlayer", TYPES, [4, 1, 0], [300, 33, 4]))
        self.assertEqual({"mana": 4}, gems.active_costs("OtherPlayer", TYPES, [1, 0], [33, 4]))
        self.assertEqual({}, gems.active_costs("BloodRagePlayer", TYPES, [None, 4], [33, 300]))

    def test_a_use_and_a_minute_of_a_channel_are_told_apart(self):
        self.assertEqual({"mana": 18}, gems.costs(TYPES, [0], [18]))
        self.assertEqual({"manaPerMinute": 438}, gems.costs(TYPES, [3], [438]))

    def test_each_amount_belongs_to_the_type_at_its_place(self):
        self.assertEqual({"mana": 7, "manaPerMinute": 60}, gems.costs(TYPES, [1, 3, 0], [5, 60, 7]))

    def test_other_resources_and_missing_values_give_nothing(self):
        self.assertEqual({}, gems.costs(TYPES, [1, 2, 4, None], [5, 6, 7, 8]))
        self.assertEqual({}, gems.costs(TYPES, None, None))
        self.assertEqual({}, gems.costs(TYPES, [0], []))


if __name__ == "__main__":
    unittest.main()
