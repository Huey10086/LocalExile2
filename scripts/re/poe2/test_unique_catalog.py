"""Private-data-free checks for the audited unique catalog builder."""
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
import unique_catalog as cat  # noqa: E402


class CatalogTests(unittest.TestCase):
    def setUp(self):
        self.card = {"text": "Health", "stats": [("base health", 1, 5)]}
        self.data = {"mods": [self.card], "explicit": ["Health"], "implicit": [],
                     "level": 18, "attributes": {"Dex": 6}}
        self.ring = {"implicits": [{"stats": [{"id": "base_health", "min": 5, "max": 1}]}]}

    def test_ring_requires_the_whole_range(self):
        self.data["implicit"] = ["Health"]
        other = {"implicits": [{"stats": [{"id": "base_health", "min": 1, "max": 4}]}]}
        self.assertIs(cat.select_base([other, self.ring], self.data), self.ring)
        self.assertIsNone(cat.select_base([other, {}], self.data))

    def test_grant_must_exactly_match_the_base(self):
        a, b = ({"grants": {"name": name}} for name in ("Fire", "Ice"))
        self.data["implicit"] = ["Grants Skill: Ice"]
        self.assertIs(cat.select_base([a, b], self.data), b)
        for name in ("Ice II", "Level 11 Ice"):
            self.data["implicit"] = ["Grants Skill: " + name]
            self.assertIsNone(cat.select_base([a, b], self.data))

    def test_tier_needs_level_and_every_attribute(self):
        a = {"dropLevel": 18, "requirements": {"dexterity": 6}}
        b = {"dropLevel": 18, "requirements": {"dexterity": 6, "strength": 3}}
        self.assertIs(cat.select_base([a, b], self.data), a)
        self.assertIsNone(cat.select_base([a, a], self.data))
        self.data["level"] = 19
        self.assertIsNone(cat.select_base([a, b], self.data))

    def test_joint_family_rejects_partial_and_divergent_rows(self):
        card = dict(self.card, family="A, B", generation=3, domain=1)
        key = cat.card_key(3, 1, card["stats"])
        row = {"Families": [1, 0], "Id": "A", "HASH16": 1}
        families = [{"Id": "A"}, {"Id": "B"}, {"Id": "C"}]
        idx = {key: [(row, []), (dict(row, Id="B", HASH16=2), [])]}
        self.assertEqual(cat.match(card, idx, families), (row, []))
        idx[key][1][0]["Effect"] = "Extra"
        self.assertIsNone(cat.match(card, idx, families))
        for family in ([0], [0, 1, 2]):
            self.assertIsNone(cat.match(card, {key: [(dict(row, Families=family), [])]}, families))

    def test_repeated_cards_preserve_distinct_implicit(self):
        self.data["mods"].append(self.card)
        self.assertTrue(cat.repeated_explicit(self.card, self.data, {}))
        self.data["implicit"] = ["Health"]
        self.assertFalse(cat.repeated_explicit(self.card, self.data, {}))
        self.assertTrue(cat.repeated_explicit(self.card, self.data, self.ring))
        self.data["explicit"].append("Health")
        self.assertFalse(cat.repeated_explicit(self.card, self.data, self.ring))

    def test_multiline_requires_every_line_and_multiplicity(self):
        cards = [{"text": "A\nB\nC"}]
        self.assertFalse(cat.missing_lines(["A\nB", "C"], cards))
        self.assertTrue(cat.missing_lines(["A", "B", "B", "C"], cards))
        self.assertTrue(cat.missing_lines(["A", "B", "D"], cards))

    def test_partial_popup_rejects_later_variant_cards(self):
        bare = dict(self.data, mods=[])
        with patch.object(cat.site, "parse", return_value=bare) as parse:
            self.assertEqual(cat.popup("UniquePopup x UniquePopup y"), (bare, {}))
            parse.assert_called_once_with("UniquePopup x ")
        self.assertEqual(cat.popup("empty"), (None, {}))

    def test_unresolved_sources_never_fall_back_to_world_drops(self):
        for limit in ("Unknown", "「Boss」Dropped by"):
            self.assertEqual(cat.resolve_source(limit, {}, {"Boss": ["a", "b"]}), (None, True))
        self.assertEqual(cat.resolve_source("", {"manualOnly": True}, {}), (None, True))
        self.assertEqual(cat.resolve_source("", {}, {}), (None, False))
        limit = "「Boss」Dropped by"
        self.assertEqual(cat.resolve_source(limit, {}, {"Boss": ["a"]}), ({"monster": "a"}, False))
        previous = {"source": {"monster": "z"}, "manualOnly": True}
        self.assertEqual(cat.resolve_source(limit, previous, {"Boss": ["a"]}), (previous["source"], True))


if __name__ == "__main__":
    unittest.main()
