"""How a monster placed by a room's plain point waits, read from its scripts."""
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
_argv, sys.argv = sys.argv, sys.argv[:1]
import room_monsters as rm  # noqa: E402
from room_monster_names import FIGHTERS, OTHERS  # noqa: E402
sys.argv = _argv

STATUE = """client
{
\tTransitionable
\t{
\t\tcreate_untransitioned = { PlayAnimation( sickle_shield_emerge_01 ); PauseAnimation(); }
\t}
}"""
VASE = """client
{
\tStateMachine
\t{
\t\tcreate_state_emerge_0 = { HideMeshSegments( mainShape ); }
\t}
}"""


class RoomMonsterTests(unittest.TestCase):
    def test_names_are_listed_once(self):
        self.assertEqual(len(FIGHTERS + OTHERS), len({n.lower() for n in FIGHTERS + OTHERS}))

    def test_a_statue_rises_with_its_emerge_action(self):
        entry = rm.wait_of([STATUE], "", ["Emerge"], [])
        self.assertEqual((entry["action"], entry["via"], entry["hidden"]), ("Emerge", "transitionable", False))

    def test_a_pose_ends_with_change_to_stance_1(self):
        entry = rm.wait_of([""], "stance2", ["ChangeToStance1"], [])
        self.assertEqual((entry["action"], entry["via"], entry["state"]), ("ChangeToStance1", "pose", None))
        self.assertIsNone(rm.wait_of([""], "stance2", ["ChangeToStance3"], []))
        self.assertIsNone(rm.wait_of([""], "", ["ChangeToStance1"], []))

    def test_a_vase_also_shows_what_is_in_it(self):
        entry = rm.wait_of([VASE], "stance2", ["ChangeToStance1"], ["emerge"])
        self.assertEqual((entry["via"], entry["state"]), ("state", "emerge"))

    def test_allies_objects_and_bosses_are_left_out(self):
        self.assertIn("team 1", rm.left_out(rm.M + "A", [rm.M + "A"], ["Positioned\n{\n\tteam = 1\n}"]))
        self.assertIn("object", rm.left_out(rm.M + "A", ["Metadata/Utility/InanimateObject"], [""]))
        self.assertIn("boss", rm.left_out(rm.M + "A", [rm.M + "BossBaseStandAlone"], [""]))
        self.assertIsNone(rm.left_out(rm.M + "A", [rm.M + "A"], ["Positioned\n{\n\tteam = 0\n}"]))


if __name__ == "__main__":
    unittest.main()
