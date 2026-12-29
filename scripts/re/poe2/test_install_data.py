"""Staging must not inherit output paths from standalone data generators."""
import contextlib
import hashlib
import io
import json
import os
from pathlib import Path
import re
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
import client_constants  # noqa: E402
import install_data  # noqa: E402


class InstallDataTests(unittest.TestCase):
    def test_unreadable_object_identifies_the_asset_and_stops_staging(self):
        import monster_varieties

        with tempfile.TemporaryDirectory() as folder, patch.object(monster_varieties, "CACHE", folder), \
                patch.object(monster_varieties, "fetch") as fetch:
            Path(folder, "Metadata_Chests_Sample.ot").write_bytes(b"bad" + b"\xff\xfe")
            with self.assertRaisesRegex(ValueError, "Metadata/Chests/Sample.ot as utf-8 at byte 3"):
                monster_varieties.load(["Metadata/Chests/Sample"])
            fetch.assert_called_once_with(["Metadata/Chests/Sample.ot"])

    def test_only_the_supported_build_is_staged(self):
        with patch.dict(os.environ, Game_POE2_BUILD=""), \
                patch.object(sys, "argv", ["install_data.py", "--check"]), \
                patch.object(install_data, "preflight", return_value=[]), \
                patch.object(install_data, "steam_build", side_effect=["27643583", "27491293", "unknown"]), \
                contextlib.redirect_stdout(io.StringIO()) as out:
            install_data.main()
            with self.assertRaisesRegex(SystemExit, "is Steam build 27491293. Only client 1.0.1 .Steam build 27643583. is supported"):
                install_data.main()
            with self.assertRaisesRegex(SystemExit, "cannot be told. Only client 1.0.1"):
                install_data.main()
        self.assertIn("Profile 1.0.1, Steam build 27643583", out.getvalue())

    def test_an_installation_is_known_by_its_index_or_by_steams_manifest(self):
        with tempfile.TemporaryDirectory() as tmp:
            bundles = Path(tmp) / "steamapps/common/poe2/Bundles2"
            bundles.mkdir(parents=True)
            (bundles / "_.index.bin").write_bytes(b"index")
            self.assertEqual("unknown", install_data.steam_build(bundles))
            (Path(tmp) / "steamapps/appmanifest_2694490.acf").write_text('"installdir" "poe2" "buildid" "200"')
            self.assertEqual("200", install_data.steam_build(bundles))
            with patch.object(install_data, "INDEX", hashlib.sha256(b"index").hexdigest()):
                self.assertEqual("27643583", install_data.steam_build(bundles))

    def verify(self, manifest, steam='"installdir" "poe2" "buildid" "27643583"', files=("poe2/a.json",), profile=""):
        """Runs --verify on a stage and an installation made of temporary files. Returns what it prints."""
        with tempfile.TemporaryDirectory() as tmp:
            stage, bundles = Path(tmp) / "stage", Path(tmp) / "steamapps/common/poe2/Bundles2"
            bundles.mkdir(parents=True)
            (bundles / "_.index.bin").touch()
            if steam is not None:
                (Path(tmp) / "steamapps/appmanifest_2694490.acf").write_text(steam)
            for name in files:
                (stage / "data" / name).parent.mkdir(parents=True, exist_ok=True)
                (stage / "data" / name).write_text("[1]")
            if manifest is not None:
                (stage / "manifest.json").write_text(manifest if isinstance(manifest, str) else json.dumps(manifest))
            before = sorted(Path(tmp).rglob("*"))
            out = io.StringIO()
            with patch.dict(os.environ, Game_POE2_BUILD=profile), \
                    patch.object(sys, "argv", ["install_data.py", "--verify", str(stage), "--bundles", str(bundles)]), \
                    contextlib.redirect_stdout(out):
                try:
                    install_data.main()
                finally:
                    self.assertEqual(before, sorted(Path(tmp).rglob("*")))
            return out.getvalue()

    STAGE = {"profile": "1.0.1", "steamBuild": "27643583", "partial": False, "steps": ["passives"], "files": ["poe2/a.json"]}

    def test_verify_accepts_a_whole_stage_of_the_installed_build(self):
        self.assertIn("both Steam build 27643583", self.verify(self.STAGE))

    def test_the_profile_reaches_the_generator_and_manifest(self):
        with tempfile.TemporaryDirectory() as tmp:
            for n, value in enumerate(("", " 1.0.1 ")):
                stage, bundles = Path(tmp) / f"stage{n}", self.bundles(Path(tmp) / f"game{n}")

                def generate(root, stage, steps, build):
                    self.assertEqual(os.environ["Game_POE2_BUILD"], "1.0.1")
                    (root / "data/poe2").mkdir(parents=True)
                    (root / "data/poe2/a.json").write_text("[1]")
                    return ["poe2/a.json"]

                with patch.dict(os.environ, Game_POE2_BUILD=value), \
                        patch.object(sys, "argv", ["install_data.py", "--stage", str(stage), "--bundles", str(bundles)]), \
                        patch.object(install_data, "preflight", return_value=[]), \
                        patch.object(install_data, "steam_build", return_value="27643583"), \
                        patch.object(install_data, "generate", generate):
                    install_data.main()
                manifest = json.loads((stage / "manifest.json").read_text())
                self.assertEqual("1.0.1", manifest["profile"])
                self.assertIn("both Steam build 27643583", self.verify(manifest, files=manifest["files"], profile=value))

    def test_another_build_setting_stops(self):
        for value in ("1.0", "1.0.0", "0.5.5", "1.1"):
            with self.subTest(value), self.assertRaisesRegex(SystemExit, f"Game_POE2_BUILD={value}: only client 1.0.1"):
                self.verify(self.STAGE, profile=value)

    def test_verify_stops_on_a_stage_that_does_not_fit(self):
        for change, message in (({"steamBuild": "27491293"}, "Steam build is 27491293, only 27643583"),
                                ({"steamBuild": "unknown"}, "Steam build is unknown"), ({"steamBuild": None}, "Steam build is None"),
                                ({"profile": "1.0"}, "profile is 1.0, expected 1.0.1"), ({"profile": None}, "profile is None"),
                                ({"partial": True}, "partial"), ({"partial": None}, "partial"),
                                ({"files": ["poe2/a.json", "poe2/gone.json"]}, "1 of its 2 files: poe2/gone.json"),
                                ({"files": []}, "misses"), ({"steps": None}, "no steps")):
            with self.subTest(change), self.assertRaisesRegex(SystemExit, message):
                self.verify(self.STAGE | change)
        for manifest, message in ((None, "No manifest.json"), ("{", "Unreadable"), ("[]", "no steps")):
            with self.subTest(manifest), self.assertRaisesRegex(SystemExit, message):
                self.verify(manifest)

    def test_verify_stops_on_another_installation(self):
        with self.assertRaisesRegex(SystemExit, "the installation is build 27491293"):
            self.verify(self.STAGE, '"installdir" "poe2" "buildid" "27491293"')

    def test_verify_says_when_a_build_cannot_be_compared(self):
        for steam in (None, '"installdir" "poe2"', '"installdir" "another copy" "buildid" "100"'):
            with self.subTest(steam):
                self.assertIn("installation's build is not available", self.verify(self.STAGE, steam))

    def test_a_test_copy_is_the_build_its_folder_names(self):
        for folder, build in (("PoE2-1.0.1-27643583", "27643583"), ("PoE2-copy", "unknown"), ("Path of Exile 2", "unknown")):
            with self.subTest(folder), tempfile.TemporaryDirectory() as tmp:
                self.assertEqual(install_data.steam_build(Path(tmp) / "a/b" / folder / "Bundles2"), build)

    def test_every_script_a_step_imports_goes_into_the_stage(self):
        # Imported from the checkout instead, a helper reads and writes the checkout's data/poe2.
        copied = {*install_data.STEPS, *install_data.HELPERS}
        elsewhere = {"buff_impls", "pe2", "calc_emu", "client_calc"}     # behind options no step uses
        for name in sorted(copied):
            text = (install_data.HERE / (name + ".py")).read_text(encoding="utf-8")
            for line in re.findall(r"^\s*(?:import|from) (.+)", text, re.M):
                for module in re.findall(r"\w+", line.split(" import ")[0]):
                    if (install_data.HERE / (module + ".py")).is_file():
                        self.assertIn(module, copied | elsewhere, name)

    def test_checkout_contains_all_inputs_for_a_full_stage(self):
        # Stub the private bundles and installed prerequisites. All generator
        # scripts, boss sources and the schema must come from this checkout.
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            bundles = root / "common" / "poe2" / "Bundles2"
            ooz = root / "Tools" / "ooz"
            steamdump = root / "bin" / "SteamDump"
            levelgen = root / "bin" / "LevelGen"
            for stub in (bundles / "_.index.bin", steamdump, levelgen,
                         ooz / "ooz_worker.mjs", ooz / "node_modules" / "ooz-wasm" / "package.json"):
                stub.parent.mkdir(parents=True, exist_ok=True)
                stub.touch()
            args = SimpleNamespace(bundles=bundles, stage=root / "stage")
            with patch.object(install_data, "OOZ", ooz), patch.object(install_data.shutil, "which", return_value="node"):
                sources = install_data.preflight(args, install_data.STEPS, steamdump, levelgen)
            self.assertIn(install_data.HERE.parent / "ot_components.py", sources)
            self.assertTrue((install_data.REPO / "Tools/ooz/ooz_worker.mjs").is_file())

    def test_the_client_table_is_found_by_its_code_and_checked(self):
        # A PE file of one section: the loop that XORs the table into the key, then the table.
        table = bytes(range(64))
        code = (b"\x90" * 16 + b"\x48\x8d\x0d" + (0x100 - 0x10 - 7).to_bytes(4, "little") + b"\x4c\x8d\x05" + bytes(4)
                + b"\x0f\x1f\x00" + b"\x0f\xb6\x01\x30\x02")
        section = b".text\0\0\0" + b"".join(n.to_bytes(4, "little") for n in (0x200, 0x1000, 0x200, 0x200)) + bytes(16)
        head = bytearray(b"MZ" + bytes(0x3a) + (0x40).to_bytes(4, "little") + b"PE\0\0" + bytes(20) + section)
        head[0x46:0x48] = (1).to_bytes(2, "little")
        exe = bytes(head).ljust(0x200, b"\0") + code.ljust(0x100, b"\0") + table.ljust(0x100, b"\0")
        with patch.object(client_constants, "SHA256", hashlib.sha256(table).hexdigest()):
            self.assertEqual(client_constants.hnc_mask(exe), table)
        with self.assertRaisesRegex(SystemExit, "not found"):
            client_constants.hnc_mask(exe)

    def test_the_client_table_needs_the_program_beside_the_bundles(self):
        with tempfile.TemporaryDirectory() as tmp, contextlib.redirect_stdout(io.StringIO()) as out:
            bundles = Path(tmp) / "Bundles2"
            rest = [step for step in install_data.STEPS[:-1] if step != "side_stream"]
            self.assertEqual("client_constants", install_data.STEPS[-1])
            self.assertEqual(rest, install_data.without_client(install_data.STEPS, bundles))
            self.assertIn("left out", out.getvalue())
            (Path(tmp) / "PathOfExileSteam.exe").touch()
            self.assertEqual(install_data.STEPS, install_data.without_client(install_data.STEPS, bundles))
            self.assertEqual(["passives"], install_data.without_client(["passives"], bundles))

    def test_the_side_stream_reads_the_program_beside_the_bundles_named(self):
        import side_stream
        with tempfile.TemporaryDirectory() as tmp:
            program, out = Path(tmp) / "PathOfExile.exe", Path(tmp) / "made.json"
            program.write_bytes(b"named")
            with patch.dict(os.environ, POE2_BUNDLES=str(Path(tmp) / "Bundles2")), patch.object(side_stream, "OUT", str(out)), \
                    patch.object(side_stream, "sections", lambda exe: [exe]), contextlib.redirect_stderr(io.StringIO()), \
                    patch.object(side_stream, "find", lambda found: {"mask": found[0].decode(), "swaps": []}):
                os.environ.pop("POE2_EXE", None)
                side_stream.main()
            self.assertEqual("named", json.loads(out.read_text())["mask"])

    def test_client_tables_reject_reordered_rows(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "poe2/client-tables").mkdir(parents=True)
            (root / "poe2/client-tables.json").write_text('{"rows":{"Quest":2}}')
            table = root / "poe2/client-tables/Quest.json"
            table.write_text('[{"_row":0},{"_row":1}]')
            self.assertEqual(len(install_data.validate(root, "client_tables", "unknown")), 2)
            table.write_text('[{"_row":1},{"_row":0}]')
            with self.assertRaisesRegex(ValueError, "Incomplete"):
                install_data.validate(root, "client_tables", "unknown")

    def test_later_and_endgame_stages_require_their_catalogues(self):
        with tempfile.TemporaryDirectory() as tmp:
            data = Path(tmp)
            (data / "poe2").mkdir()
            for name in ("monster-varieties-later", "server-objects-later", "monster-varieties-endgame", "monster-varieties-strongbox", "monster-weapons"):
                (data / f"poe2/{name}.json").write_text("[1]")
            with self.assertRaises(FileNotFoundError):
                install_data.validate(data, "monster_varieties_later", "unknown")
            with self.assertRaises(FileNotFoundError):
                install_data.validate(data, "monster_varieties_endgame", "unknown")
            with self.assertRaises(FileNotFoundError):
                install_data.validate(data, "monster_varieties_strongbox", "unknown")
            for name in ("later", "endgame", "strongbox"):
                (data / f"poe2/monster-packs-{name}.json").write_text("[1]")
            outputs = [path for step in (*install_data.LATER_STEPS, *install_data.ENDGAME_STEPS, "monster_weapons_again")
                       for path in install_data.validate(data, step, "unknown")]
            self.assertEqual(outputs, ["poe2/monster-varieties-later.json", "poe2/monster-packs-later.json",
                                       "poe2/monster-varieties-strongbox.json", "poe2/monster-packs-strongbox.json",
                                       "poe2/server-objects-later.json", "poe2/monster-varieties-endgame.json",
                                       "poe2/monster-packs-endgame.json", "poe2/monster-weapons.json"])

    def test_every_catalogue_the_server_reads_is_generated(self):
        # The DefaultPath constants of the server's loaders. uniques.json has its own step in the notes (poe2-1.0.md).
        read = {name for source in (install_data.REPO / "src").rglob("*.cs")
                for name in re.findall(r'DefaultPath = "data/(poe2/[a-z0-9-]+\.json)"', source.read_text(encoding="utf-8"))}
        self.assertIn("poe2/monster-weapons.json", read)
        made = {f"poe2/{stem}.json" for step in install_data.STEPS
                for stem in (step.replace("_", "-"), *install_data.EXTRA_OUTPUTS.get(step, []),
                             *install_data.SHOP_OUTPUTS.get(step, []))}
        self.assertEqual(read - made, {"poe2/uniques.json"})

    def test_shop_files_need_the_clients_cached_catalogue(self):
        with tempfile.TemporaryDirectory() as tmp:
            data, shop = Path(tmp) / "data", Path(tmp) / "ShopData"
            (data / "poe2").mkdir(parents=True)
            shop.mkdir()
            (data / "poe2/mtx.json").write_text("[1]")
            with patch.object(install_data, "SHOP_DATA", shop):
                self.assertEqual(install_data.validate(data, "mtx", "unknown"), ["poe2/mtx.json"])
                (shop / "catalogue.json").write_text("{}")
                with self.assertRaises(FileNotFoundError):
                    install_data.validate(data, "mtx", "unknown")

    @staticmethod
    def bundles(tmp):
        bundles = Path(tmp) / "common/poe2/Bundles2"
        bundles.mkdir(parents=True)
        (bundles / "_.index.bin").write_bytes(b"index")
        return bundles

    BASE = [s for s in install_data.STEPS if s not in install_data.PROGRAM_STEPS]     # the steps without the client's program

    def staged_steps(self, shop, options=("--later-acts",)):
        steps = []
        with tempfile.TemporaryDirectory() as tmp:
            stage = Path(tmp) / "stage"

            def generate(root, stage, chosen, build):
                steps.extend(chosen)
                (root / "data").mkdir()
                return []

            with patch.dict(os.environ, Game_POE2_BUILD="1.0.1"), \
                    patch.object(sys, "argv", ["install_data.py", "--stage", str(stage), *options,
                                               "--bundles", str(self.bundles(tmp))]), \
                    patch.object(install_data, "preflight", return_value=[]), \
                    patch.object(install_data, "steam_build", return_value="27643583"), \
                    patch.object(install_data, "has_shop_catalogue", return_value=shop), \
                    patch.object(install_data, "generate", generate), contextlib.redirect_stdout(io.StringIO()):
                install_data.main()
            self.assertIs(json.loads((stage / "manifest.json").read_text())["partial"], False)
        return steps

    def test_a_stage_without_a_shop_catalogue_is_still_whole(self):
        later = [*self.BASE, *install_data.LATER_STEPS, *install_data.AGAIN_STEPS]
        self.assertEqual(self.staged_steps(True), later)
        self.assertEqual(self.staged_steps(False), [s for s in later if s != "mystery_boxes"])

    def test_the_files_made_from_every_variety_come_after_the_last_varieties(self):
        self.assertEqual(self.staged_steps(True, ("--endgame",)),
                         [*self.BASE, *install_data.ENDGAME_STEPS, *install_data.AGAIN_STEPS])
        self.assertEqual(self.staged_steps(True, ("--later-acts", "--endgame")),
                         [*self.BASE, *install_data.LATER_STEPS, *install_data.ENDGAME_STEPS, *install_data.AGAIN_STEPS])
        # Each script that reads the variety files (variety_files.py) is one of those steps.
        readers = {p.stem for p in install_data.HERE.glob("*.py")
                   if "variety_files.load" in p.read_text(encoding="utf-8") and not p.stem.startswith("test_")}
        self.assertEqual(readers, set(install_data.AGAIN))

    def test_a_script_leaves_no_arguments_for_the_next(self):
        with tempfile.TemporaryDirectory() as tmp:
            root, stage = Path(tmp), Path(tmp) / "stage"
            scripts = root / "scripts/re/poe2"
            scripts.mkdir(parents=True)
            (stage / "logs").mkdir(parents=True)
            (root / "data/poe2").mkdir(parents=True)
            body = ("import sys\nassert len(sys.argv) == 1\nsys.argv = ['x', 'left behind']\n"
                    "open({!r}, 'w').write('[1]')\n")
            for name in ("supports", "crafting"):
                (scripts / (name + ".py")).write_text(body.format(str(root / f"data/poe2/{name}.json")))
            with patch.object(sys, "argv", ["install_data.py", "--stage", "x"]), patch.object(sys, "path", sys.path[:]), \
                    contextlib.redirect_stdout(io.StringIO()):
                outputs = install_data.generate(root, stage, ["supports", "crafting"], "unknown")
            self.assertEqual(outputs, ["poe2/supports.json", "poe2/crafting.json"])

    def test_endgame_stage_requires_both_indexes_and_a_full_base(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "poe2").mkdir()
            step = "monster_varieties_endgame"
            (root / "poe2/monster-varieties-endgame.json").write_text("[1]")
            with self.assertRaises(FileNotFoundError):
                install_data.validate(root, step, "unknown")
            (root / "poe2/monster-packs-endgame.json").write_text("{}")
            with self.assertRaisesRegex(ValueError, "Empty"):
                install_data.validate(root, step, "unknown")
            (root / "poe2/monster-packs-endgame.json").write_text('{"Test":[1]}')
            self.assertEqual(install_data.validate(root, step, "unknown"),
                             ["poe2/monster-varieties-endgame.json", "poe2/monster-packs-endgame.json"])
            with patch.object(sys, "argv", ["install_data.py", "--endgame", "--through", "passives"]), \
                    contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
                install_data.main()

    def test_late_boss_records_require_a_full_stage_and_nonempty_output(self):
        with patch.object(sys, "argv", ["install_data.py", "--late-bosses", "--through", "passives"]), \
                contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            install_data.main()
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            path = root / "poe2/bosses-late.json"
            path.parent.mkdir()
            path.write_text("[]")
            with self.assertRaisesRegex(ValueError, "Empty"):
                install_data.validate(root, "bosses_late", "unknown")
            path.write_text('[{"id":"Test"}]')
            self.assertEqual(install_data.validate(root, "bosses_late", "unknown"), ["poe2/bosses-late.json"])

    def test_optional_stages_are_independent(self):
        with tempfile.TemporaryDirectory() as tmp:
            for n, args in enumerate([[], ["--later-acts"], ["--endgame"], ["--late-bosses"],
                                      ["--later-acts", "--endgame"], ["--later-acts", "--endgame", "--client-tables", "--late-bosses"]]):
                stage = Path(tmp) / str(n)

                def generate(root, stage, steps, build):
                    self.assertEqual("monster_varieties_endgame" in steps, "--endgame" in args)
                    self.assertEqual("monster_varieties_later" in steps, "--later-acts" in args)
                    if "--later-acts" in args:
                        self.assertLess(steps.index("monster_varieties_later"), steps.index("monster_skills_again"))
                    self.assertIn("bosses_late", steps)     # every full stage has them, with or without --late-bosses
                    self.assertNotIn("POE2_ENDGAME", os.environ)
                    (root / "data").mkdir()
                    return []

                with patch.dict(os.environ, Game_POE2_BUILD="1.0.1", POE2_ENDGAME="1"), \
                        patch.object(sys, "argv", ["install_data.py", "--stage", str(stage), *args,
                                                   "--bundles", str(self.bundles(Path(tmp) / f"game{n}"))]), \
                        patch.object(install_data, "preflight", return_value=[]), \
                        patch.object(install_data, "steam_build", return_value="27643583"), \
                        patch.object(install_data, "generate", generate):
                    install_data.main()

    def test_quest_output_override_is_ignored_while_staging(self):
        with tempfile.TemporaryDirectory() as tmp:
            live = Path(tmp) / "live.json"
            live.write_text("original")
            stage = Path(tmp) / "stage"

            def generate(root, stage, steps, build):
                self.assertIn("quest_objects", steps)
                default = root / "data/poe2/quest-objects.json"
                default.parent.mkdir(parents=True)
                Path(os.environ.get("QUEST_OBJECTS_OUT", default)).write_text("staged")
                return ["poe2/quest-objects.json"]

            with patch.dict(os.environ, Game_POE2_BUILD="1.0.1", QUEST_OBJECTS_OUT=str(live)), \
                    patch.object(sys, "argv", ["install_data.py", "--stage", str(stage),
                                               "--bundles", str(self.bundles(tmp))]), \
                    patch.object(install_data, "preflight", return_value=[]), \
                    patch.object(install_data, "steam_build", return_value="27643583"), \
                    patch.object(install_data, "generate", generate):
                install_data.main()
            self.assertEqual(live.read_text(), "original")
            self.assertEqual((stage / "data/poe2/quest-objects.json").read_text(), "staged")
            # What the Gateway compares at its start goes along with the data.
            made = json.loads((stage / "data/poe2/stage.json").read_text())
            self.assertEqual(("1.0.1", "27643583", hashlib.sha256(b"index").hexdigest()), (made["profile"], made["steamBuild"], made["index"]))
            self.assertEqual({"poe2/quest-objects.json": hashlib.sha256(b"staged").hexdigest()}, made["files"])
            self.assertEqual({"poe2/quest-objects.json": install_data.formats()["poe2/quest-objects.json"]}, made["formats"])
            self.assertIn("poe2/stage.json", json.loads((stage / "manifest.json").read_text())["files"])

    def test_every_format_number_is_of_a_file_the_stage_makes(self):
        steps = [*install_data.STEPS, *install_data.OPTIONAL_STEPS]
        made = {install_data.OUTPUTS.get(name) or f"poe2/{name.replace('_', '-')}.json" for name in steps}
        made |= {f"poe2/{stem}.json" for stems in install_data.EXTRA_OUTPUTS.values() for stem in stems}
        self.assertEqual(set(), set(install_data.formats()) - made)
        listed = json.loads(install_data.FORMATS.read_text(encoding="utf-8"))
        self.assertEqual([], [name for name, entry in listed.items() if entry["format"] < 2 or not entry["older"]])

    def test_the_clip_scripts_name_the_build_they_read(self):
        for name, build in (("animation_clips", "steam_build(Path(dat.BUNDLES))"), ("player_clips", "ac.BUILD")):
            source = (install_data.HERE / (name + ".py")).read_text(encoding="utf-8")
            self.assertIn(f"\nBUILD = {build}\n", source)


if __name__ == "__main__":
    unittest.main()