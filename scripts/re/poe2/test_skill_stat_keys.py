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
    """A Stats table with the two stats that tell the clients apart at their rows (key - 1) and the others in the gaps."""
    rows = [{"Id": f"unused_{i}"} for i in range(0x2000)]
    for name, key in guards.items():
        rows[key - 1] = {"Id": name}
    for i, name in enumerate(sorted(set(names) - set(guards))):
        rows[i] = {"Id": name}
    return rows


GUARDS = {"monster_projectile_variation": 0x328, "geometry_attack_arc_angle": 0x1915}


class Keys(unittest.TestCase):
    def generate(self, guards=GUARDS, without=()):
        with tempfile.TemporaryDirectory() as folder:
            folder = Path(folder)
            for file, key in (("monster-skills.json", "monsters"), ("bosses.json", "bosses")):
                skills = [{"stats": {f"{key}_stat": 1}, "flags": [f"{key}_flag"]}]
                (folder / file).write_text(json.dumps({key: [{"skills": skills}]}), encoding="utf-8")
            used = skill_stat_keys.names(str(folder))
            table = stats(guards, used - set(without))
            with mock.patch.object(skill_stat_keys.dat, "table", return_value=table), \
                    mock.patch.object(skill_stat_keys, "WORLD", str(folder)), \
                    mock.patch.object(sys, "argv", ["x", "--data-dir", str(folder)]), \
                    contextlib.redirect_stdout(io.StringIO()):
                skill_stat_keys.main()
            return (folder / "Poe2SkillStatKeys.cs").read_text(encoding="utf-8"), {r["Id"]: i + 1 for i, r in enumerate(table)}

    def test_every_stat_the_data_name_has_its_key(self):
        text, keys = self.generate()
        for name in ["monsters_stat", "bosses_flag", "geometry_attack_arc_angle", *skill_stat_keys.EXTRA]:
            self.assertIn(f'["{name}"] = 0x{keys[name]:x},', text)

    def test_another_clients_table_stops_the_run(self):
        # 1.0.0's and 0.5.5's keys of the two.
        for keys in ((0x328, 0x1914), (0x329, 0x1962)):
            with self.subTest(keys), self.assertRaisesRegex(SystemExit, "not client 1.0.1's"):
                self.generate(dict(zip(GUARDS, keys)))

    def test_a_name_the_client_does_not_have_stops_the_run(self):
        with self.assertRaisesRegex(SystemExit, "not in Stats.datc64"):
            self.generate(without=["monsters_stat"])


if __name__ == "__main__":
    unittest.main()
