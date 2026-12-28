import unittest

import cooldowns


class Groups(unittest.TestCase):
    def test_a_group_of_its_own_is_kept(self):
        self.assertEqual(cooldowns.group_of({"Cooldown": 4000, "CooldownGroup": 2}), 2)

    def test_group_66_no_cooldown_and_no_row_share_nothing(self):
        for row in ({"Cooldown": 4000, "CooldownGroup": 66}, {"Cooldown": 0, "CooldownGroup": 2}, {"Cooldown": 1, "CooldownGroup": None}, None):
            self.assertEqual(cooldowns.group_of(row), 0)


if __name__ == "__main__":
    unittest.main()
