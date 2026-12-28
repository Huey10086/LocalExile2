import struct
import unittest

import voice_lines as vl

CLIPS = {"slam_01": {"length": 2500, "events": {"audio": [300, 900]}}, "sweep_01": {"length": 1000}}


class VoiceLines(unittest.TestCase):
    def test_the_length_is_the_last_pages_samples_over_the_rate(self):
        page = b"OggS\0\4" + struct.pack("<q", 88200)
        self.assertEqual(vl.seconds(b"OggS\0\2" + b"\0" * 8 + b"\x01vorbis" + struct.pack("<IBI", 0, 1, 44100) + page), 2.0)
        self.assertIsNone(vl.seconds(b"RIFF"))

    def test_handlers_are_read_without_comments(self):
        text = """on_slam_01 = { PlayTextAudio( SlamRandom, 'Me', 250 ); }
            // on_sweep_01 = { PlayTextAudio( Gone, 'Me' ); }
            /* on_sweep_01 = { PlayTextAudio( Gone, 'Me' ); } */
            on_effect_start_Curse = "Roll( 1, 4, (){ Delay( 0.5, { PlayTextAudio( CurseRandom, Me ); } ); } );" """
        self.assertEqual([(e, list(vl.calls(b))) for e, b in vl.handlers(text)],
                         [("on_slam_01", [("SlamRandom", "Me", 250, 1.0)]), ("on_effect_start_Curse", [("CurseRandom", "Me", 500, 0.25)])])

    def test_an_event_stands_for_a_clip_or_a_skill(self):
        for event, at in {"on_slam_01": [("clips", "slam_01", 0)], "on_effect_start_Curse": [("effects", "Curse", 0)],
                          "on_event_audio_for_slam_01": [("clips", "slam_01", 900)], "on_event_audio": [("clips", "slam_01", 900)],
                          "on_event_audio_for_sweep_01": None, "on_end_slam_01": [("clips", "slam_01", 2500)], "on_death": []}.items():
            self.assertEqual(vl.starts(event, CLIPS), at, event)

    def test_a_random_line_has_the_numbered_ones_after_it(self):
        rows = {k: k for k in ("SlamRandom", "Slam2", "Slam3", "Slam5", "Cry")}
        self.assertEqual(vl.picks("SlamRandom", rows), ["SlamRandom", "Slam2", "Slam3"])
        self.assertEqual((vl.picks("Cry", rows), vl.picks("None", rows)), (["Cry"], []))


if __name__ == "__main__":
    unittest.main()
