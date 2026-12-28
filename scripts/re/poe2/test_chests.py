"""The chests that close the ground (chests.py's closesGround)."""
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
with patch.object(sys, "argv", sys.argv[:1]):
    import chests  # noqa: E402

PLAIN = ["Positioned", "Chest"]


class ClosesGround(unittest.TestCase):
    def test_a_chest_that_opening_leaves_standing_is_a_wall(self):
        self.assertTrue(chests.closes_ground(PLAIN, False, False, [True]))      # a tomb of Keth
        self.assertFalse(chests.closes_ground(PLAIN, False, True, [True]))      # a boulder: its Hull, but it breaks
        self.assertTrue(chests.closes_ground(PLAIN, True, True, [True]))        # its .ot says static

    def test_every_model_must_have_a_hull(self):
        self.assertFalse(chests.closes_ground(PLAIN, False, False, [True, False]))
        self.assertFalse(chests.closes_ground(PLAIN, False, False, []))

    def test_a_blockage_that_can_be_switched_is_not_this_rule(self):
        self.assertFalse(chests.closes_ground([*PLAIN, "TriggerableBlockage"], True, False, [True]))

    def test_a_hull_counts_from_a_parent_too(self):
        files = {"own.ao": 'extends "Metadata/Parent"\nHull\n{\n\twalk_tri = "1 2 3 4 5 6"\n}\n',
                 "child.ao": 'extends "own"\n', "bare.ao": 'extends "nothing"\nAnimationController\n{\n}\n', "loop.ao": 'extends "loop"\n'}
        self.assertEqual([True, True, False, False], [chests.has_hull(p, files.get) for p in ("own.ao", "child.ao", "bare.ao", "loop.ao")])


if __name__ == "__main__":
    unittest.main()
