"""The clip events player_clips.py reads (no game files needed)."""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import player_clips as pc  # noqa: E402


def anim(of=None, inherit=(), events=(), begin=None, end=None):
    return {"of": of, "begin": begin, "end": end, "exclude": [], "inherit": list(inherit), "events": list(events), "melee": {}}


class InheritedEvents(unittest.TestCase):
    RIG = {"long": (1500, []), "short": (500, [])}
    CONTACT = {"id": 1, "name": "contact", "time": 0.99}
    LOCK = {"id": 2, "name": "lock_cancelling", "time": 0.9, "end_time": 1.5}

    def times(self, anims, name):
        return {e["name"]: (round(e["time"], 6), e.get("end_time")) for e in pc.events_of(anims, name, rig=self.RIG)}

    def test_they_are_stretched_by_the_clips_lengths(self):
        anims = {"base": anim("long", events=[self.CONTACT, self.LOCK]), "fast": anim("short", ["base"]), "faster": anim("short", ["fast"])}
        self.assertEqual(self.times(anims, "fast"), {"contact": (0.33, None), "lock_cancelling": (0.3, 0.5)})
        self.assertEqual(self.times(anims, "faster"), self.times(anims, "fast"))
        self.assertEqual(self.times(anims, "base")["contact"], (0.99, None))

    def test_an_own_event_keeps_its_time(self):
        anims = {"base": anim("long", events=[self.CONTACT]), "fast": anim("short", ["base"], [{"id": 1, "time": 0.25}])}
        self.assertEqual(self.times(anims, "fast")["contact"], (0.25, None))


class StunRoots(unittest.TestCase):
    """The client plays a heavy stun's clip by its rig's root motion, also a clip that no timeline names."""

    def setUp(self):
        self.kept = dict(pc._atl), dict(pc._amd), dict(pc._motion)
        pc._atl["t"] = ({"view": anim("fall"), "part": anim("fall", begin=100, end=200)}, "rig")
        pc._amd["rig"] = {"stagger": (3000, []), "fall": (1000, []), "still": (500, [])}
        pc._motion["rig"] = {"stagger": [1.0, -2.0, -5.0, -5.0], "fall": [0.0, 30.0], "still": [0.0, 0.0]}

    def tearDown(self):
        for table, kept in zip((pc._atl, pc._amd, pc._motion), self.kept):
            table.clear()
            table.update(kept)

    def test_a_clip_no_timeline_names_is_the_rigs_for_a_stun_only(self):
        self.assertEqual(pc.clip_timing("t", "stagger", unnamed=True), ({"length": 3000}, None))
        self.assertIsNone(pc.clip_timing("t", "stagger")[0])
        self.assertIsNone(pc.clip_timing("t", "nowhere", unnamed=True)[0])

    def test_its_way_is_counted_from_its_start(self):
        self.assertEqual(pc.root_of("t", "stagger"), [0, -3, -6, -6])
        self.assertEqual(pc.root_of("t", "view"), [0, 30])
        self.assertIsNone(pc.root_of("t", "part"))
        self.assertIsNone(pc.root_of("t", "still"))


class Moves(unittest.TestCase):
    def setUp(self):
        pc._motion["way"] = {"lean": [0.0, -30.0, -60.0, -60.0, -60.0], "nod": [0.0, 5.0]}

    def tearDown(self):
        pc._motion.pop("way")

    def test_one_without_a_way_of_its_own_has_its_roots_way_and_course(self):
        event = {"type": "MoveEventType", "time": 0, "end_time": 1.0, "data": "0 1 0 Terrain 0 0 NoOverride 1.0 0 0"}
        (*move, course), = pc.moves_of([event], "way", ("lean", 1000), 0, 1000)
        self.assertEqual(move, [0, 1000, 0.0, 60.0, "Terrain", "way"])
        self.assertEqual((course[0], course[6], course[12], course[24]), (0, 0.5, 1, 1))
        self.assertEqual(len(pc.moves_of([event], "way", ("nod", 1000), 0, 1000)[0]), 6)      # hardly moves
        (*move, course), = pc.moves_of([{**event, "position": [0, 60.001, 0]}], "way", ("lean", 1000), 0, 1000)
        self.assertEqual((move[3], course[6]), (60.001, 0.5))       # its own way is the root's
        self.assertEqual(len(pc.moves_of([{**event, "position": [0, -80, 0]}], "way", ("lean", 1000), 0, 1000)[0]), 6)


class Melee(unittest.TestCase):
    def test_a_whole_view_has_the_patterns_of_what_it_views(self):
        anims = {"source": {**anim(), "melee": {"damage_patterns": [1]}}, "view": anim(of="source"), "again": anim(of="view"),
                 "part": anim(of="source", begin=100), "own": {**anim(of="source"), "melee": {"damage_patterns": [2]}}, "ring": anim(of="ring")}
        self.assertEqual(pc.melee_of(anims, "view"), {"damage_patterns": [1]})
        self.assertEqual(pc.melee_of(anims, "again"), {"damage_patterns": [1]})
        self.assertEqual(pc.melee_of(anims, "own"), {"damage_patterns": [2]})
        self.assertEqual(pc.melee_of(anims, "part"), {})
        self.assertEqual(pc.melee_of(anims, "ring"), {})


if __name__ == "__main__":
    unittest.main()
