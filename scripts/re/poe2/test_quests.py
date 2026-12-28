"""quests.py's quest item texts (no game files needed): python scripts/re/poe2/test_quests.py"""
import unittest

import quests


class ItemStatsTests(unittest.TestCase):
    def test_the_texts_of_the_1_0_client_become_stats(self):
        for text, stats in [
            ("Grants +40 to Maximum Spirit", [("base_spirit", 40)]),
            ("Grants 5% increased maximum Life and Mana", [("maximum_life_+%", 5), ("maximum_mana_+%", 5)]),
            ("Grants 30% increased Global [Armour], [Evasion] and [EnergyShield|Energy Shield]",
             [("global_armour_evasion_energy_shield_+%", 30)]),
            ("Grants 15% of [Armour] also applies to [ElementalDamage|Elemental Damage]\r\n"
             "Gain [Deflect|Deflection Rating] equal to 12% of [Evasion|Evasion Rating]\r\n"
             "12% [FasterESRechargeStart|faster start of Energy Shield recharge]\r\n",
             [("armour_%_applies_to_fire_cold_lightning_damage", 15), ("base_deflection_rating_%_of_evasion_rating", 12),
              ("energy_shield_delay_-%", 12)]),
            ("Grants two [WeaponSetPassiveSkillPoints|Weapon Set Passive Skill Points]", []),
            ("[DNT-UNUSED] Grants 4% increased Attack Speed", []),
        ]:
            self.assertEqual((stats, []), quests.item_stats(text), text)

    def test_a_text_that_is_not_understood_is_named(self):
        self.assertEqual(([], ["10% more Cheese"]), quests.item_stats("Grants 10% more Cheese"))

    def test_only_a_flag_without_real_stats_takes_the_text(self):
        rows = {"base_spirit": 7, "base_maximum_life": 9}
        rewards = {"Finn": {"points": 0, "weaponSet": 0, "stats": [["base_maximum_life", 10, 10]]}}
        out = quests.with_item_stats(rewards, [("Finn", "Grants +20 to Maximum Life"), ("Skull", "Grants +30 to Maximum Spirit")], rows)
        self.assertEqual([["base_maximum_life", 10, 10]], out["Finn"]["stats"])
        self.assertEqual([["base_spirit", 8, 30]], out["Skull"]["stats"])


if __name__ == "__main__":
    unittest.main()
