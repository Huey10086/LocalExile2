"""Exercise the walk record helper on made-up files. No client or game files needed."""
from contextlib import redirect_stdout
import io
from pathlib import Path
import struct
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
import patch_position as position  # noqa: E402
import patch_walk_record as record  # noqa: E402


def fixture(prepared=True, changed=0, code=None):
    """The headers a program needs to be found by address, one small section for each place, and the position patch's code."""
    header = bytearray(0x400)
    struct.pack_into("<I", header, 0x3C, 0x40)
    pe, optional = 0x40, 0xF0
    struct.pack_into("<H", header, pe + 6, len(record.SITES))
    struct.pack_into("<H", header, pe + 20, optional)
    struct.pack_into("<Q", header, pe + 24 + 24, 0x140000000)
    body = b""
    for i, (name, address, old, new) in enumerate(record.SITES):
        now = (code or {}).get(name, new if i < changed else old)
        struct.pack_into("<IIII", header, pe + 24 + optional + 40 * i + 8,
                         len(now), address - 0x140000000, len(now), len(header) + len(body))
        body += now + b"\xcc" * 16
    _, before, jump, after, replacement = next(s for s in position.SITES if s[0] == "position")
    return bytes(header) + body + before + ((replacement or position.NOP * len(jump)) if prepared else jump) + after


def target(code, address, at, size):
    """Where the jump or call of `size` bytes at `at` in the code goes."""
    return address + at + size + struct.unpack_from("<i", code, at + size - 4)[0]


class WalkRecordTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.copy = Path(tmp.name) / "walk-fixture.bin"
        self.backup = Path(str(self.copy) + ".before-walk-record")

    def apply(self, *flags, exe=None):
        with patch.object(sys, "argv", ["patch_walk_record.py", str(exe or self.copy), *flags]), redirect_stdout(io.StringIO()):
            record.main()

    def refused(self, data, *flags):
        self.copy.write_bytes(data)
        with self.assertRaises(SystemExit) as why:
            self.apply(*flags)
        self.assertIsInstance(why.exception.code, str)
        self.assertEqual(data, self.copy.read_bytes())
        self.assertEqual([self.copy], list(self.copy.parent.iterdir()))
        return why.exception.code

    def test_check_patch_again_and_undo(self):
        data, patched = fixture(), fixture(changed=4)
        self.copy.write_bytes(data)
        self.apply("--check")
        self.apply("--undo")
        self.assertEqual(data, self.copy.read_bytes())
        self.assertFalse(self.backup.exists())
        self.apply()
        self.apply()
        self.assertEqual(patched, self.copy.read_bytes())
        self.assertEqual(data, self.backup.read_bytes())
        self.apply("--undo")
        self.assertEqual(data, self.copy.read_bytes())
        self.apply()
        self.assertEqual(patched, self.copy.read_bytes())
        self.assertEqual(data, self.backup.read_bytes())

    def test_undo_keeps_what_another_patch_changed_since(self):
        self.copy.write_bytes(fixture())
        self.apply()
        self.copy.write_bytes(self.copy.read_bytes() + b"later")
        self.apply("--undo")
        self.assertEqual(fixture() + b"later", self.copy.read_bytes())

    def test_a_copy_without_the_position_patch_is_refused(self):
        self.assertIn("patch_position.py", self.refused(fixture(prepared=False)))

    def test_another_build_or_file_is_refused(self):
        for name, _, old, _ in record.SITES:
            with self.subTest(place=name):
                self.assertIn(record.BUILD, self.refused(fixture(code={name: old[:-1] + b"\xa5"})))
        for data in (b"", b"no program at all", bytes(0x1000)):
            self.assertIn(record.BUILD, self.refused(data))

    def test_a_half_patched_copy_can_only_go_back(self):
        self.refused(fixture(changed=2))
        self.apply("--undo")
        self.assertEqual(fixture(), self.copy.read_bytes())

    def test_the_installs_own_exe_is_refused(self):
        for name in ("PathOfExileSteam.exe", "pathofexile.exe"):
            exe = self.copy.with_name(name)
            exe.write_bytes(fixture())
            with self.assertRaises(SystemExit):
                self.apply(exe=exe)
            self.assertEqual(fixture(), exe.read_bytes())
            self.assertFalse(Path(str(exe) + ".before-walk-record").exists())

    def test_an_existing_backup_is_not_overwritten(self):
        self.copy.write_bytes(fixture())
        self.backup.write_bytes(b"earlier copy")
        with self.assertRaises(SystemExit):
            self.apply()
        self.assertEqual(fixture(), self.copy.read_bytes())
        self.assertEqual(b"earlier copy", self.backup.read_bytes())

    def test_the_update_check_finds_the_places_wherever_they_went(self):
        self.assertEqual({"found once"}, set(record.places(fixture()).values()))
        self.assertEqual({"found once, already patched"}, set(record.places(fixture(changed=4)).values()))
        moved = record.places(b"\xcc" * 0x40 + b"".join(old[:-4] + b"\x01\x02\x03\x04" if name in ("repeat", "use") else old
                                                       for name, _, old, _ in record.SITES))
        self.assertEqual({"repeat", "signal", "use"}, set(moved))
        self.assertTrue(all(v.startswith("moved to file offset") for v in moved.values()), moved)
        self.assertEqual("2 matches", record.places(fixture() + record.SITES[0][2])["repeat"])

    def test_every_jump_and_call_goes_where_it_should(self):
        sites = {name: (address, old, new) for name, address, old, new in record.SITES}
        address, old, new = sites["repeat"]
        self.assertEqual(record.DONE, target(old, address, 21, 6))
        self.assertEqual(record.DONE, target(new, address, 12, 6))
        self.assertEqual(record.QUEUE, target(new, address, 20, 5))
        address, old, new = sites["signal"]
        self.assertEqual(record.SIGNAL, target(old, address, 17, 5))
        self.assertEqual(record.SIGNAL, target(new, address, 17, 5))
        self.assertEqual(record.DONE, address + len(new))
        address, old, new = sites["use"]
        self.assertEqual(record.SIGNAL, target(old, address, 7, 5))
        self.assertEqual(record.CAVE, target(new, address, 0, 5))
        address, _, new = sites["use-code"]
        self.assertEqual(record.SENDER, target(new, address, 32, 5))
        self.assertEqual(record.SIGNAL, target(new, address, 44, 5))


if __name__ == "__main__":
    unittest.main()
