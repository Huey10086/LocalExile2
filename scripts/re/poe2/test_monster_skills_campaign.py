"""The later campaign is opt-in and only grants kits to real pack members."""
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parent))
import monster_skills  # noqa: E402
import ot_components  # noqa: E402


class MonsterSkillsCampaignTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.data = Path(temp.name)
        self.write("monster-varieties", [{"id": "Original"}])

    def write(self, name, value):
        (self.data / (name + ".json")).write_text(json.dumps(value), encoding="utf-8")

    def test_hit_shares_preserve_physical_remainder_and_normalize_mixed_spells(self):
        self.assertEqual({}, monster_skills.hit_shares({}, {}))
        self.assertEqual({"physical": 40, "fire": 60}, monster_skills.hit_shares(
            {}, {"active_skill_physical_damage_%_to_convert_to_fire": 60}))
        split = monster_skills.hit_shares({"spell_minimum_base_fire_damage": 1,
                                            "spell_maximum_base_fire_damage": 3,
                                            "spell_minimum_base_chaos_damage": 1}, {})
        self.assertEqual({"fire": 67, "chaos": 33}, split)
        self.assertEqual(100, sum(monster_skills.hit_shares(
            {f"spell_maximum_base_{t}_damage": 1 for t in ("fire", "cold", "chaos")}, {}).values()))

    def test_default_needs_no_later_input_and_ignores_stale_files(self):
        self.assertEqual(monster_skills.campaign_ids(self.data, False), (["Original"], []))
        self.write("monster-varieties-later", [{"id": "Stale"}])
        self.assertEqual(monster_skills.campaign_ids(self.data, False), (["Original"], []))

    def test_only_members_of_new_campaign_areas_are_added_in_catalog_order(self):
        self.write("monster-packs", {"Act1": []})
        self.write("monster-packs-later", {
            "Act1": [{"entries": [["Overridden", 1]]}],
            "Act2": [{"entries": [["Original", 1], ["Mob", 1], ["Mob", 3], ["Absent", 1]],
                      "leader": {"varieties": ["Leader"]}, "additional": [["Add", 2]]}],
        })
        self.write("monster-packs-endgame", {"Map": [{"entries": [["MapOnly", 1]]}]})
        self.write("monster-varieties-later", [
            {"id": vid} for vid in ["Original", "Overridden", "Add", "Summon", "Leader", "Mob", "Leader", "MapOnly"]
        ])
        self.assertEqual(monster_skills.campaign_ids(self.data, True), (["Original"], ["Add", "Leader", "Mob"]))

    def test_later_requires_the_paired_catalog(self):
        self.write("monster-packs", {"Act1": []})
        self.write("monster-packs-later", {"Act2": []})
        with self.assertRaises(FileNotFoundError):
            monster_skills.campaign_ids(self.data, True)


class MonsterComponentTests(unittest.TestCase):
    def test_commented_out_server_and_client_blocks_do_not_create_components(self):
        # A later campaign monster disables both transition scripts as a single block.
        text = """
        extends "Parent"
        Transitionable {}
        /*server { Monster { on_aggro = { Transition(); } } }
        client { Transitionable { on_transition = { } } }
        extends "Disabled" */
        Stats {} // Life {}
        """
        parsed = ot_components.parse(text)
        self.assertEqual(parsed["sections"], ["Transitionable", "Stats"])
        self.assertEqual(parsed["server"], [])
        self.assertEqual(parsed["client"], [])
        self.assertEqual(parsed["extends"], ["Parent"])
        self.assertEqual(ot_components.extends_of(text), ["Parent"])

    def test_comment_markers_in_strings_are_literal(self):
        text = """Actor { a = "x//y" b = 'x/*y*/z' }"""
        self.assertEqual(ot_components.without_comments(text), text)


if __name__ == "__main__":
    unittest.main()
