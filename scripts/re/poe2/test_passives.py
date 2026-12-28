"""Self-check of passives.py's node choices on hand-made rows (no game files needed).

    python scripts/re/poe2/test_passives.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")
"""
import contextlib
import io
import json
import os
import sys
import tempfile
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import passives  # noqa: E402

EXTRA = "display_travellers_wisdom_extra_attribute_options"


def skill(row, graph, name, stats=(), variant=None, attribute=False):
    return {"_row": row, "PassiveSkillGraphId": graph, "Id": name, "Name": name, "IsJustIcon": False, "Stats": list(stats),
            "Stat1Value": 5, "SkillPointsGranted": 0, "IsAttribute": attribute, "Ascendancy": None, "VariantType": variant, "GrantedSkill": None, "_72": None}


TABLES = {
    "Stats": [{"Id": "base_strength"}, {"Id": EXTRA}],
    "PassiveSkills": [
        skill(0, 100, "attributes1", variant=0, attribute=True), skill(1, 101, "years", variant=2), skill(2, 102, "plain", [0]),
        skill(3, 103, "wisdom", [1]), skill(4, 200, "strength", [0]), skill(5, 201, "dexterity"), skill(6, 202, "damage"),
        skill(7, 203, "blackguard"),
    ],
    "PassiveSkillVariantTypes": [{"_row": 0, "Id": "GenericAttribute"}, {"_row": 1, "Id": "PathfinderAlternateAttribute"},
                                 {"_row": 2, "Id": "SkillSelection"}],
    "PassiveSkillVariants": [{"Type": 0, "Variant": 4}, {"Type": 0, "Variant": 5}, {"Type": 1, "Variant": 6}, {"Type": 2, "Variant": 7}],
    "SkillGems": [], "BaseItemTypes": [],
    "GoldRespecPrices": [{"Level": 1, "Cost": 15}],
    "AttackSkillDamageScalingType": [{"_row": 0, "Id": "Low"}, {"_row": 1, "Id": "Standard"}],
    "FlatPhysicalDamageValues": [{"ScalingType": 1, "GemLevel": 2, "MinPhys": 18, "MaxPhys": 27}, {"ScalingType": 0, "GemLevel": 1, "MinPhys": 1, "MaxPhys": 2},
                                 {"ScalingType": 1, "GemLevel": 1, "MinPhys": 11, "MaxPhys": 17}],
}


class Choices(unittest.TestCase):
    def test_a_node_lists_the_variants_of_its_type_and_travellers_wisdom_the_alternate_attributes(self):
        with tempfile.TemporaryDirectory() as d:
            out = os.path.join(d, "passives.json")
            with mock.patch.object(passives.dat, "table", TABLES.__getitem__), mock.patch.object(passives, "OUT", out), \
                    mock.patch.object(passives, "PRICES_OUT", os.path.join(d, "prices.json")), \
                    mock.patch.object(passives, "FLAT_DAMAGE_OUT", os.path.join(d, "damage.json")), contextlib.redirect_stderr(io.StringIO()):
                passives.main()
            with open(out, encoding="utf-8") as f:
                nodes = {n["graphId"]: n for n in json.load(f)}
            with open(os.path.join(d, "damage.json"), encoding="utf-8") as f:
                self.assertEqual([[1, 11, 17], [2, 18, 27]], json.load(f))
        self.assertEqual({100: [200, 201], 101: [203]}, {g: n["choices"] for g, n in nodes.items() if "choices" in n})
        self.assertEqual({103: [202]}, {g: n["attributeChoices"] for g, n in nodes.items() if "attributeChoices" in n})
        self.assertEqual([["base_strength", 1, 5]], nodes[102]["stats"])


if __name__ == "__main__":
    unittest.main()
