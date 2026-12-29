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


class AreaKinds(unittest.TestCase):
    CHESTS = ["Metadata/Chests/ForestCache/ForestCache01", "Metadata/Chests/ForestCache/ForestCache02", "Metadata/Chests/EzomyteChest_01",
              "Metadata/Chests/EzomyteStatueGreen6", "Metadata/Chests/FlameUrn01"]
    CLUSTERS = {"MossyBoulders", "FigurineGreen"}
    TEXT = """version 2
0.01 {second} 0 60
3 "ForestCache/ForestCache01, forestcache/ForestCache02"
1 "EzomyteChest_01"

5 "EzomyteStatueGreen6"

2 "MossyBoulders"

"FirePots" 1.0
1 "FlameUrn01"
"""

    def test_a_line_s_weight_is_shared_and_a_later_list_goes_with_the_clusters(self):
        kinds = chests.area_kinds(self.TEXT.format(second="0.1").replace("\n", "\r\n"), self.CHESTS, self.CLUSTERS)
        self.assertEqual((self.CHESTS[:3], [3, 3, 2], [self.CHESTS[3], "MossyBoulders"], [5, 2]), kinds)

    def test_a_list_whose_number_is_0_is_off(self):
        self.assertEqual(([], []), chests.area_kinds(self.TEXT.format(second="0.0"), self.CHESTS, self.CLUSTERS)[2:])

    def test_a_kind_of_neither_table_is_an_error(self):
        with self.assertRaises(ValueError):
            chests.area_kinds('version 2\n1 1 0 0\n1 "Unknown"', self.CHESTS, self.CLUSTERS)

    def test_a_file_name_is_taken_from_the_folder_of_the_file_that_has_it(self):
        self.assertEqual("Metadata/Terrain/1_2/chests.cht", chests.beside("Metadata/Terrain/1_2/master.tsi", "chests.cht"))
        self.assertEqual("Metadata/Terrain/Maps/chests.cht", chests.beside("Metadata/Terrain/1_9/master.tsi", "Metadata/Terrain/Maps/chests.cht"))


if __name__ == "__main__":
    unittest.main()
