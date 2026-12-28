"""skill_stat_keys.py without a client or game files: a made-up Stats table and made-up skill data.

    python scripts/re/poe2/test_skill_stat_keys.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")
"""
import contextlib
import io
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest import mock

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import skill_stat_keys  # noqa: E402


def stats(guards, names):
    """A Stats table with the two stats that tell the builds apart at their rows (key - 1) and the others in the gaps."""
    rows = [{"Id": f"unused_{i}"} for i in range(0x2000)]
    for name, key in guards.items():
        rows[key - 1] = {"Id": name}
    for i, name in enumerate(sorted(set(names) - set(guards))):
        rows[i] = {"Id": name}
    return rows


GUARDS = {"1.0": {"monster_projectile_variation": 0x328, "geometry_attack_arc_angle": 0x1914},
          "0.5.5": {"monster_projectile_variation": 0x329, "geometry_attack_arc_angle": 0x1962}}


class Keys(unittest.TestCase):
    def generate(self, build, without=()):
        with tempfile.TemporaryDirectory() as folder:
            folder = Path(folder)
            for file, key in (("monster-skills.json", "monsters"), ("bosses.json", "bosses")):
                skills = [{"stats": {f"{key}_stat": 1}, "flags": [f"{key}_flag"]}]
                (folder / file).write_text(json.dumps({key: [{"skills": skills}]}), encoding="utf-8")
            used = skill_stat_keys.names(str(folder)) | set(skill_stat_keys.LATER)
            table = stats(GUARDS[build], used - set(without))
            with mock.patch.object(skill_stat_keys.dat, "table", return_value=table), \
                    mock.patch.object(skill_stat_keys, "WORLD", str(folder)), \
                    mock.patch.object(sys, "argv", ["x", "--build", build, "--data-dir", str(folder)]), \
                    contextlib.redirect_stdout(io.StringIO()):
                skill_stat_keys.main()
            name = "Poe2SkillStatKeys100.cs" if build == "1.0" else "Poe2SkillStatKeys.cs"
            return (folder / name).read_text(encoding="utf-8"), {r["Id"]: i + 1 for i, r in enumerate(table)}

    def test_a_stat_only_a_later_build_uses_is_in_the_1_0_table(self):
        text, keys = self.generate("1.0")
        for name in [*skill_stat_keys.LATER, "monsters_stat", "bosses_flag"]:
            self.assertIn(f'["{name}"] = 0x{keys[name]:x},', text)

    def test_the_older_table_does_not_ask_for_it(self):
        text, _ = self.generate("0.5.5", without=skill_stat_keys.LATER)
        for name in skill_stat_keys.LATER:
            self.assertNotIn(name, text)
        self.assertIn('["monsters_stat"]', text)

    def test_a_later_name_the_client_does_not_have_stops_the_run(self):
        with self.assertRaisesRegex(SystemExit, "not in Stats.datc64"):
            self.generate("1.0", without=skill_stat_keys.LATER)


if __name__ == "__main__":
    unittest.main()
