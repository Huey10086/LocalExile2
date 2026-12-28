import os
import sys
import tempfile
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mtx_looks  # noqa: E402


class UnconvertedTests(unittest.TestCase):
    """Which cosmetics are still fitted to PoE1's bodies, on made-up model files."""

    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = folder.name
        for name, version in (("old", 2), ("new", 5)):
            self.write(f"{name}.smd", b"\0" * 9 + b"DOLm" + bytes([version]) + b"\0" * 8)
            self.write(f"{name}.sm", f'version 5\nSkinnedMeshData "{name}.smd"\n'.encode("utf-16"))
            self.write(f"{name}.ao", f'SkinMesh\n{{\n\tskin = "{name}.sm"\n}}\n'.encode("utf-16"))
        for target, new in (("cached", lambda p: os.path.join(self.folder, p)), ("fetch", lambda paths: None)):
            patch = mock.patch.object(mtx_looks.dat, target, new)
            patch.start()
            self.addCleanup(patch.stop)

    def write(self, name, data):
        with open(os.path.join(self.folder, name), "wb") as f:
            f.write(data)

    @staticmethod
    def visual(poe2=None, poe1=None):
        return {c: v for a, b in mtx_looks.BODIES for c, v in ((a, poe2), (b, poe1))}

    def test_every_body_in_poe1s_shape_is_unconverted(self):
        self.assertEqual({1}, mtx_looks.unconverted({1: self.visual(poe1=["old.ao"]), 2: self.visual(poe1=["new.ao"])}))

    def test_poe2s_own_model_files_win(self):
        self.assertEqual(set(), mtx_looks.unconverted({1: self.visual(poe2=["new.sm"], poe1=["old.ao"])}))

    def test_one_converted_body_is_enough(self):
        row = self.visual(poe1=["old.ao"])
        row["_50"] = ["new.ao"]
        self.assertEqual(set(), mtx_looks.unconverted({1: row}))

    def test_no_or_missing_files_say_nothing(self):
        self.assertEqual(set(), mtx_looks.unconverted({1: self.visual(), 2: self.visual(poe1=["gone.ao"])}))


if __name__ == "__main__":
    unittest.main()
