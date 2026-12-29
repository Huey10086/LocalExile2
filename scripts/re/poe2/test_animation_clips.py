"""Self-check of animation_clips.py's ACT reader on the Flesh Larva's ACT (no game files needed).

    python scripts/re/poe2/test_animation_clips.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")

HuhuGrubLarvaeLarge.act (build 26744644, trimmed): its SpellProjectile exists only in `stance stance2`, the stance
MonsterVarieties gives the ranged larva (HuhuGrubLarvaeRanged1 Stance "stance2"); the client creates it in that stance.
"""
import os
import sys
import unittest
from unittest.mock import patch

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
_argv, sys.argv = sys.argv, sys.argv[:1]
import animation_clips as clips  # noqa: E402
import player_clips as player  # noqa: E402
sys.argv = _argv


class TravelTest(unittest.TestCase):
    def test_full_clip_uses_rig_frames_and_interpolates_each_variant(self):
        rig = '"slam"\nonce\n1\n0\n3 0 10 40\n"slam_step"\nloop\n1\n0\n2 0 60'
        anims = {name: dict(begin=None, end=None, of=None) for name in ("slam", "slam_step")}
        with patch.dict(player._travel, clear=True), patch.object(clips, "read_text", return_value=rig):
            travel = player.travel_of(anims, "test.amd", "slam")
        self.assertEqual([0, 5, 10, 25, 40], travel["still"][::5])
        self.assertEqual([3 * i for i in range(21)], travel["step"])
        self.assertNotIn("moving", travel)

    def test_sliced_or_short_clips_do_not_inherit_full_travel(self):
        with patch.object(player, "amd_travel", return_value={"long": [0, 40], "short": [0, 5]}):
            for name, end in (("long", 0.5), ("short", None)):
                anims = {"slam": dict(begin=None, end=end, of=name)}
                self.assertIsNone(player.travel_of(anims, "test.amd", "slam"))


LARVA_ACT = '''animated_object "Metadata/Monsters/HuhuGrub/HuhuGrubLarvaeBig.ao"
{
	// mobile stance
	movement_speed 300
	Idle = "mobile_idle_01";
	Run = "mobile_walk_01";
	Melee = "mobile_attack_03_large";
	SpellAreaOfEffect = "static_flinch_01";

	stance stance2
	{
		// stationary stance
		movement_speed 0
		Idle = "static_idle_01";
		Run = "@Idle";
		SpellProjectile = "static_spell_projectile_01";
		SpellAreaOfEffect = "static_to_mobile_01_01";
	}

	stance stance3 "*"
	{
		Idle = "other_idle";
	}
}
'''


def keys_of(text, stance):
    toks = clips.tokens(text)
    keys, stance_keys = {}, {}
    clips.act_block(toks, toks.index("{") + 1, keys, stance, stance_keys)
    keys.update(stance_keys)
    return keys


class ActStances(unittest.TestCase):
    def test_without_a_stance_the_top_level_keys_only(self):
        keys = keys_of(LARVA_ACT, None)
        self.assertEqual(keys["Idle"]["pool"], [{"clip": "mobile_idle_01"}])
        self.assertEqual(keys["SpellAreaOfEffect"]["pool"], [{"clip": "static_flinch_01"}])
        self.assertNotIn("SpellProjectile", keys)

    def test_the_varietys_stance_replaces_its_keys_and_keeps_the_others(self):
        keys = keys_of(LARVA_ACT, "stance2")
        self.assertEqual(keys["SpellProjectile"]["pool"], [{"clip": "static_spell_projectile_01"}])
        self.assertEqual(keys["Idle"]["pool"], [{"clip": "static_idle_01"}])
        self.assertEqual(keys["SpellAreaOfEffect"]["pool"], [{"clip": "static_to_mobile_01_01"}])
        self.assertEqual(keys["Melee"]["pool"], [{"clip": "mobile_attack_03_large"}])   # inherited from outside the block
        self.assertEqual(keys["Run"].get("ref"), "Idle")

    def test_another_stance_block_with_a_wildcard_is_skipped(self):
        self.assertEqual(keys_of(LARVA_ACT, "stance2")["Idle"]["pool"], [{"clip": "static_idle_01"}])
        self.assertEqual(keys_of(LARVA_ACT, "stance3")["Idle"]["pool"], [{"clip": "other_idle"}])

    def test_what_each_other_stance_plays_otherwise(self):
        def acts(stance):
            with patch.object(clips, "fetch"), patch.object(clips, "read_text", return_value=LARVA_ACT):
                return clips.stance_acts(["larva.act"], stance, clips.act_all(["larva.act"], stance))
        plain = acts(None)
        self.assertEqual(sorted(plain), ["stance2", "stance3"])
        self.assertEqual(plain["stance3"], {"Idle": {"pool": [{"clip": "other_idle"}]}})
        self.assertEqual(sorted(plain["stance2"]), ["Idle", "Run", "SpellAreaOfEffect", "SpellProjectile"])     # replaced and added
        # Out of the stance it is created in: the top level again, without what that stance adds.
        larva = acts("stance2")
        self.assertEqual(sorted(larva), ["stance1", "stance3"])
        self.assertEqual(larva["stance1"]["Idle"], {"pool": [{"clip": "mobile_idle_01"}]})
        self.assertIsNone(larva["stance1"]["SpellProjectile"])
        self.assertIn("mobile_idle_01", clips.clips_of(larva["stance1"]))


FROG_ACT = '''animated_object "Metadata/Monsters/Frog/Frog.ao"
{
	Idle = "idle";
	Melee = "attack1";
	then "attack2";

	LeapSlam = "leapslam" ;
	SpellAreaOfEffectFire = "@SpellAreaOfEffect";
	SpellAreaOfEffect = "attack2";
}
movement_speed 240
action_set monster
'''

PROWLER_ACT = '''animated_object "Metadata/Monsters/Werewolves/WerewolfProwler.ao"
{
	movement_speed 400
	Run = "run_01" ;
	stance stance2
	{
		movement_speed 800
		Run = "charge_01";
	}
}
'''

PROWLER_AO = '''AnimationController
{
	metadata = "Art/Models/MONSTERS/WerewolfProwler/rig.amd"
	view_of = "run_01"
		view_name = "temp_strafe_left_01"
		view_begin = 220
		view_end = 999
		view_blend_in_time = 250
	view_of = "charge_01"
		view_name = "temp_charge_end_01"
		view_end = 528
	view_of = "howl_01"
		view_name = "howl_01b"
	animations = '[ { "name": "howl_01a", "events": [] } ]'
}
'''

CASTER_AO = '''AnimationController
{
	metadata = "caster/rig.amd"
	view_of = "attack_01"
		view_name = "attack_enrage_01"
		view_exclude_event = "SoundEvent"
	view_of = "attack_01"
		view_name = "attack_late_01"
		view_begin = 100
	view_of = "attack_01"
		view_name = "attack_silent_01"
		view_exclude_event = "StandardEvent"
	animations = '[ { "name": "attack_01", "events": [ { "type": "StandardEventType", "time": 0.535, "name": "contact" } ] } ]'
}
'''


class ActStatementsAndViews(unittest.TestCase):
    def test_a_statement_then_is_a_further_part_of_the_key_before_it(self):
        keys = clips.act_keys_of_text(FROG_ACT)
        self.assertEqual(keys["Melee"]["pool"], [{"clip": "attack1"}])
        self.assertEqual(keys["Melee"]["then"], [[{"clip": "attack2"}]])
        self.assertNotIn("then", keys["LeapSlam"])
        self.assertEqual(keys["SpellAreaOfEffectFire"]["pool"], [{"clip": "attack2"}])   # @ resolved after the block

    def test_movement_speed_in_and_after_the_block_and_per_stance(self):
        self.assertEqual(clips.act_movement_speed(FROG_ACT), 240.0)
        self.assertEqual(clips.act_movement_speed(PROWLER_ACT), 400.0)
        self.assertEqual(clips.act_movement_speed(PROWLER_ACT, "stance2"), 800.0)
        self.assertEqual(clips.act_movement_speed(PROWLER_ACT, "stance3"), 400.0)

    def test_statement_views_in_ms(self):
        views = clips.text_views(clips.block(PROWLER_AO, "AnimationController"))
        self.assertEqual(views["temp_strafe_left_01"], {"of": "run_01", "begin": 220, "end": 999})
        self.assertEqual(views["temp_charge_end_01"], {"of": "charge_01", "end": 528})
        self.assertEqual(views["howl_01b"], {"of": "howl_01"})
        self.assertNotIn("howl_01a", views)

    def test_a_view_keeps_the_events_its_source_has_in_the_ao_but_the_types_it_leaves_out(self):
        amd = '5\n1\n"attack_01"\nonce\n1333\n0\n0\n0\n'
        texts = {"caster.ao": CASTER_AO, "caster/rig.amd": amd}
        fetch, read = clips.fetch, clips.read_text
        try:
            clips.fetch, clips.read_text = lambda paths: None, texts.get
            found, _, notes = clips.rig("caster.ao")
        finally:
            clips.fetch, clips.read_text = fetch, read
        self.assertEqual(notes, [])
        self.assertEqual(found["attack_enrage_01"], {"length": 1333, "events": {"contact": [535]}})
        self.assertEqual(found["attack_late_01"], {"length": 1233, "events": {"contact": [435]}})
        self.assertEqual(found["attack_silent_01"], {"length": 1333})

    def test_a_view_takes_over_both_ends_and_cuts_an_end_time(self):
        events = [{"type": "StandardEventType", "time": s, "name": n} for s, n in ((0.099, "a"), (0.1, "b"), (0.5, "c"), (0.501, "d"))]
        events.append({"type": "MeleeTrailEventType", "time": 0.2, "end_time": 0.9})
        found = clips.inherited_events(events, 100, 500, ["SoundEvent"])
        self.assertEqual([(e.get("name"), round(e["time"], 3), round(e.get("end_time", 0), 3)) for e in found],
                         [("b", 0.0, 0), ("c", 0.4, 0), (None, 0.1, 0.4)])
        self.assertEqual([e["type"] for e in clips.inherited_events(events, 100, 500, ["MeleeTrailEvent"])], ["StandardEventType"] * 2)
        self.assertEqual(clips.inherited_events(events, 100, 500, ["StandardEvent"]), [])

    def test_a_view_takes_over_a_move_unless_it_leaves_it_out(self):
        view = '\tview_of = "attack_01"\n\t\tview_name = "%s"\n%s'
        ao = 'AnimationController\n{\n\tmetadata = "m/rig.amd"\n' + "".join(view % (name, "".join(
            f'\t\t{line}\n' for line in lines)) for name, lines in (
                ("moves_01", ["view_begin = 100", "view_end = 500"]), ("no_move_01", ['view_exclude_event = "MoveEvent"']),
                ("no_standard_01", ['view_exclude_event = "StandardEvent"']))) + """\tanimations = '[ { "name": "attack_01", "events": [
            { "type": "MoveEventType", "time": 0.2, "end_time": 0.4, "name": "", "data": "0 0 0 Everything 0 0 0 1", "position": [0, -80, 0] }
        ] } ]'\n}\n"""
        texts = {"mover.ao": ao, "m/rig.amd": '5\n1\n"attack_01"\nonce\n1000\n0\n0\n0\n'}
        fetch, read = clips.fetch, clips.read_text
        try:
            clips.fetch, clips.read_text = lambda paths: None, texts.get
            found, _, notes = clips.rig("mover.ao")
        finally:
            clips.fetch, clips.read_text = fetch, read
        self.assertEqual(notes, [])
        self.assertEqual(found["attack_01"]["moves"], [{"from": 200, "to": 400, "mode": "Everything", "path": [[200, 0.0], [400, 80.0]]}])
        self.assertEqual(found["moves_01"]["moves"], [{"from": 100, "to": 300, "mode": "Everything", "path": [[100, 0.0], [300, 80.0]]}])
        self.assertNotIn("moves", found["no_move_01"])
        self.assertNotIn("moves", found["no_standard_01"])

    def test_a_stat_set_back_with_set_is_the_same_stat(self):
        stat = "action_attack_or_cast_time_uses_animation_length"
        monster = "Stats\n{\n\t" + stat + " = 1\n}\n"
        self.assertEqual(clips.ot_stat(["Stats\n{\n\tset_" + stat + " = 0\n}\n", monster], stat), 0)
        self.assertEqual(clips.ot_stat(["Stats\n{\n\t//set_" + stat + " = 0\n}\n", monster], stat), 1)

    def test_a_glide_has_its_way_its_end_and_its_speed(self):
        def glide(data, time=0.0, end=1.0, samples=(0, 100, 200), length=1000, begin=0):
            found = clips.glide_of({"time": time, "end_time": end, "data": data}, list(samples), length, begin)
            self.assertEqual(len(found.pop("course")), clips.COURSE + 1)
            return found
        self.assertEqual(glide("0.0 0 Away 0 0 0 0 1 1 1 0 1 0 2 0 1 Linear 1.5 0 Linear DontPlace 0"),
                         {"from": 0, "to": 1000, "units": 200.0, "end": "DontPlace", "curve": [[0.0, 1.0], [1.0, 0.0]], "conditional": True})
        self.assertEqual(glide("0.0 0 Away 0 0 1 0 1 0 1 1 1 0 FaceAway 3 0 1 Linear 0.5 0 Linear 2 0 Linear Specified 80 20", samples=(0, -50, -100)),
                         {"from": 0, "to": 1000, "units": 100.0, "end": "Specified", "cells": 80, "curve": [[0.0, 1.0], [0.25, 0.0], [1.0, 0.0]], "back": True})
        self.assertEqual(glide("580.0 0 Away 0 0 0 0 1 0 1 0 0 0 ThreatRange", 0.2, 0.7), {"from": 200, "to": 700, "units": 580.0, "end": "ThreatRange"})
        self.assertEqual(glide("0.0 0 Away 0 0 0 0 1 0 1 0 0 0 DontPlace", 0.0, 0.5, begin=500)["units"], 100.0)

    def test_a_glide_has_the_course_of_its_root(self):
        event = {"time": 0.0, "end_time": 1.0, "data": "580.0 0 Away 0 0 0 0 1 0 1 0 0 0 DontPlace"}
        slow_then_fast = clips.glide_of(event, [0, -20, -100], 1000, 0)["course"]     # back or ahead: shares of its own way
        self.assertEqual((slow_then_fast[0], slow_then_fast[clips.COURSE // 2], slow_then_fast[-1]), (0.0, 0.2, 1.0))
        self.assertNotIn("course", clips.glide_of(event, [0, 5], 1000, 0))

    def test_a_glide_that_cannot_be_read_is_said_and_one_without_a_way_is_none(self):
        for data in ("", "0.0 0 Away 0 0", "0.0 0 Away 0 0 0 0 1 1 1 0 1 0 2 0 1 Linear", "0.0 0 Away 0 0 0 0 1 1 1 0 0 0 Elsewhere"):
            with self.assertRaises(ValueError):
                clips.glide_of({"time": 0, "end_time": 1, "data": data}, [0, 100], 1000)
        self.assertIsNone(clips.glide_of({"time": 0, "end_time": 1, "data": "0.0 0 Away 0 0 0 0 1 1 1 0 0 0 DontPlace"}, [], 0))   # no way at all

    def test_a_contacts_position_goes_with_its_time(self):
        ao = """AnimationController
{
	metadata = "tail/rig.amd"
	animations = '[ { "name": "attack_01", "events": [
		{ "type": "StandardEventType", "time": 0.9, "name": "contact" },
		{ "type": "StandardEventType", "time": 0.4967530369758606, "name": "contact", "position": [ 0.0, -323.27099609375, -30.0 ] },
		{ "type": "StandardEventType", "time": 0.515625, "name": "bug_trigger", "position": [ 0.0, -434.5, 0.0 ] },
		{ "type": "StandardEventType", "time": 0.8, "name": "bug_trigger", "position": [ 1.0, 2.0, 0.0 ], "contact_ref": [ 3.0, -4.5, 0.0 ] },
		{ "type": "StandardEventType", "time": 0.7, "name": "bug_trigger" }, { "type": "StandardEventType", "time": 0.7, "name": "bang" } ] },
		{ "name": "attack_02", "events": [ { "type": "StandardEventType", "time": 0.5, "name": "contact" } ] } ]'
}
"""
        chain, amd = clips.ao_chain, clips.amd_clips
        clips.ao_chain = lambda path: [(path, ao)]
        clips.amd_clips = lambda path: {"attack_01": (1500, [], []), "attack_02": (1500, [], [])}
        try:
            rig, _, _ = clips.rig("tail.ao")
        finally:
            clips.ao_chain, clips.amd_clips = chain, amd
        self.assertEqual(rig["attack_01"]["events"]["contact"], [497, 900])
        self.assertEqual(rig["attack_01"]["contactAt"], [[0.0, -323.27099609375], None])
        self.assertNotIn("contactAt", rig["attack_02"])
        self.assertEqual(rig["attack_01"]["contactUp"], [30.0, None])
        self.assertNotIn("contactUp", rig["attack_02"])
        # A named event's place, with its second point; null for the time that has none.
        self.assertEqual(rig["attack_01"]["events"]["bug_trigger"], [516, 700, 800])
        self.assertEqual(rig["attack_01"]["at"], {"bug_trigger": [[0.0, -434.5], None, [1.0, 2.0, 3.0, -4.5]]})
        self.assertNotIn("at", rig["attack_02"])

    def test_a_turn_to_the_target_without_an_end_of_its_own_ends_at_the_next_end_event_or_with_the_clip(self):
        ao = """AnimationController
{
	metadata = "tail/rig.amd"
	animations = '[ { "name": "attack_01", "events": [
		{ "type": "MoveEventType", "time": 0.0, "end_time": 1.5, "name": "move", "position": [ 0.0, -248.0, 0.0 ], "data": "1 1 0 Everything 0 0 Away 1.000000" },
		{ "type": "StartFaceEventType", "time": 0.147, "name": "start_face", "data": "30 0 120" },
		{ "type": "EndFaceEventType", "time": 0.303, "name": "end_face" },
		{ "type": "StartFaceEventType", "time": 1.073, "name": "start_face", "data": "120 0 30" } ] } ]'
}
"""
        chain, amd = clips.ao_chain, clips.amd_clips
        clips.ao_chain = lambda path: [(path, ao)]
        clips.amd_clips = lambda path: {"attack_01": (1500, [], [])}
        try:
            rig, _, _ = clips.rig("tail.ao")
        finally:
            clips.ao_chain, clips.amd_clips = chain, amd
        self.assertEqual([(t["at"], t["end"], t["kind"], t["data"]) for t in rig["attack_01"]["turns"]],
                         [(147, 303, "face", [30.0, 0.0, 120.0]), (1073, 1500, "face", [120.0, 0.0, 30.0])])
        self.assertNotIn("faces", rig["attack_01"])

    def test_a_face_event_is_kept_for_a_clip_that_moves_nobody(self):
        ao = """AnimationController
{
	metadata = "king/rig.amd"
	animations = '[ { "name": "sword_rain_01", "events": [
		{ "type": "StartFaceEventType", "time": 0.314, "name": "start_face", "data": "100 0 -1" },
		{ "type": "EndFaceEventType", "time": 0.978, "name": "end_face" } ] } ]'
}
"""
        chain, amd = clips.ao_chain, clips.amd_clips
        clips.ao_chain = lambda path: [(path, ao)]
        clips.amd_clips = lambda path: {"sword_rain_01": (2500, [], [])}
        try:
            rig, _, _ = clips.rig("king.ao")
        finally:
            clips.ao_chain, clips.amd_clips = chain, amd
        self.assertEqual(rig["sword_rain_01"]["faces"], [[314, 978, 100.0, 0.0, -1.0]])

    def test_a_target_update_that_takes_the_aim_along_is_kept(self):
        ao = """AnimationController
{
	metadata = "tail/rig.amd"
	animations = '[ { "name": "attack_01", "events": [
		{ "type": "StartTargetUpdateEventType", "time": 0.0, "end_time": 1.2, "name": "start_target_update", "data": "180 0 1" },
		{ "type": "StartTargetUpdateEventType", "time": 1.3, "end_time": 1.4, "name": "start_target_update", "data": "90 0 0" },
		{ "type": "StandardEventType", "time": 1.0, "name": "contact" } ] },
		{ "name": "idle_01", "events": [
		{ "type": "StartTargetUpdateEventType", "time": 0.0, "end_time": 1.2, "name": "start_target_update", "data": "180 0 1" } ] } ]'
}
"""
        chain, amd = clips.ao_chain, clips.amd_clips
        clips.ao_chain = lambda path: [(path, ao)]
        clips.amd_clips = lambda path: {"attack_01": (1500, [], []), "idle_01": (1500, [], [])}
        try:
            rig, _, _ = clips.rig("tail.ao")
        finally:
            clips.ao_chain, clips.amd_clips = chain, amd
        self.assertEqual(rig["attack_01"]["aims"], [[0, 1200, 180.0, 0.0]])
        self.assertNotIn("turns", rig["attack_01"])
        # (Without a "contact" too: a melee swing strikes by its patterns.)
        self.assertEqual(rig["idle_01"]["aims"], [[0, 1200, 180.0, 0.0]])


if __name__ == "__main__":
    unittest.main()
