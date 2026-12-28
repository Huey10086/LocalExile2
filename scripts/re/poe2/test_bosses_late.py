"""Self-check of bosses_late.py's scope and stance clips on hand-made rows (no game files needed).

    python scripts/re/poe2/test_bosses_late.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")
"""
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
_argv, sys.argv = sys.argv, sys.argv[:1]
import bosses_late  # noqa: E402
sys.argv = _argv

ACT = '''animated_object "Boss.ao"
{
	Melee = "attack_01";
	BossAttack1 = "banner_slam_01"; // first form
	stance stance3
	{
		BossAttack1 = "phase2_dash_attack_01, phase2_dash_attack_02";
		stance stance4
		{
			BossAttack1 = "donut_01";
		}
	}
}
action_set monster
'''
BOSS = {"ACTFiles": ["Boss.act"], "AOFiles": []}


def area(name, act, is_map=False):
    return {"Id": name, "Act": act, "IsMapArea": is_map}


class Kinds(unittest.TestCase):
    def test_every_later_act_has_a_kind_and_the_first_three_have_none(self):
        kinds = {a["Id"]: bosses_late.kind_of(a) for a in (
            area("G3_1", 3), area("G4_1_1", 4), area("G5_1", 5), area("G5_16", 5), area("G6_2", 6), area("G3_10", 3),
            area("MapWharf", 5, is_map=True), area("MapUberBoss_Monolith", 5, is_map=True))}
        self.assertEqual({"G3_1": None, "G4_1_1": "act4", "G5_1": "act5", "G5_16": "act5", "G6_2": "interlude",
                          "G3_10": "trial", "MapWharf": "map", "MapUberBoss_Monolith": "pinnacle"}, kinds)


class StanceClips(unittest.TestCase):
    def clips(self, key, effect):
        with mock.patch.object(bosses_late.mvs, "fetch"), mock.patch.object(bosses_late.animation_clips, "fetch"), \
                mock.patch.object(bosses_late.mvs, "read_text", return_value=ACT), \
                mock.patch.object(bosses_late.animation_clips, "read_text", return_value=ACT):
            return bosses_late.clips_of(BOSS, key, effect)

    def test_a_second_form_s_skill_has_the_clip_of_its_stance(self):
        self.assertEqual(["banner_slam_01"], self.clips("BossAttack1", "EAALumeriusBossInwardsDonutSlam"))
        self.assertEqual(["phase2_dash_attack_01", "phase2_dash_attack_02"], self.clips("BossAttack1", "MAASLumeriusBossP2DashStrike"))

    def test_a_key_the_stance_lacks_is_the_one_outside_it(self):
        self.assertEqual(["attack_01"], self.clips("Melee", "MAASLumeriusBossP2"))
        self.assertEqual([], self.clips("SpellAreaOfEffect", "EDSLumeriusBossP2DescryClapImpact"))

    def test_every_stance_s_clip_comes_with_its_events(self):
        rig = {"banner_slam_01": {"length": 2400, "events": {"audio": [0], "bb_turn": [3], "spawn_rings": [450]}},
               "phase2_dash_attack_01": {"length": 900}}
        with mock.patch.object(bosses_late.animation_clips, "fetch"), \
                mock.patch.object(bosses_late.animation_clips, "read_text", return_value=ACT), \
                mock.patch.object(bosses_late, "rig_clips", return_value=rig):
            clips = bosses_late.stance_clips({"ACTFiles": ["Boss.act"], "AOFiles": ["Boss.ao"]}, "BossAttack1")
        self.assertEqual({"clip": "banner_slam_01", "ms": 2400, "events": {"spawn_rings": [450]}}, clips[0])
        self.assertEqual({"stance": "stance3", "clip": "phase2_dash_attack_01", "pool": 2, "ms": 900}, clips[1])


if __name__ == "__main__":
    unittest.main()
