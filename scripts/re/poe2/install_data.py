"""Generate PoE2 server-side JSON into a fresh local stage. Never install it over live data.

From the repository root, build the two tools in Release and run npm ci in Tools/ooz first.
    python scripts/re/poe2/install_data.py --check
    python scripts/re/poe2/install_data.py --stage artifacts/trial --through experience_levels --keep
    python scripts/re/poe2/install_data.py --stage artifacts/full
    python scripts/re/poe2/install_data.py --verify artifacts/full

Use --bundles or POE2_BUNDLES for a different Steam library. POE2_STEAMDUMP and
POE2_LEVELGEN override the built executables. Review the stage's manifest and logs
before using any output. Extracted files are local to this installation.

Only the supported client is read (1.0.1, Steam build 27643583); a stage of another build is refused.
buff-lists.json fits that client too. To measure it again and name the file:
    python scripts/re/poe2/buffs.py --lists-only artifacts/buff-lists.json      (POE2_BUNDLES, POE2_EXE)
    python scripts/re/poe2/install_data.py --stage artifacts/full --buff-lists artifacts/buff-lists.json
"""
import argparse
import contextlib
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import shutil
import sys
import tempfile
import time
import traceback

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[2]
OOZ = REPO / "Tools/ooz"
SCHEMA = REPO / "data/schema/schema.min.json"
BOSSES = REPO / "src/GameServer.Core/Protocol/Instance/Bosses"
FORMATS = REPO / "src/GameServer.Gateway/data-formats.json"
# Dependencies run first. server_objects uses the same private cache and extractor.
STEPS = ["experience_levels", "passives", "mods", "mod_skills", "buffs", "quests", "chests", "stash_layouts", "item_types", "arrow_looks", "side_stream", "gems",
         "bosses", "monster_tags", "monster_varieties", "monster_mods", "monster_skills", "monster_heals", "monster_weapons", "monster_resistances", "monster_speeds",
         "animation_clips",
         "player_clips", "server_objects", "supports", "ground_effects", "monster_emerge", "room_monsters", "quest_objects",
         "passive_tree", "jewel_sockets", "crafting", "strongboxes", "essence_prisons", "shrines", "supply_camps", "bosses_late", "voice_lines", "monster_hit_types", "mtx", "mtx_looks", "mystery_boxes", "timeless_jewels", "unique_jewels",
         "client_constants"]
LATER_STEPS = {
    "monster_varieties_later": ("monster_varieties", {"POE2_LATER_ACTS": "1"}),
    "monster_varieties_strongbox": ("monster_varieties", {"POE2_STRONGBOX": "1"}),
    "server_objects_later": ("server_objects", {"POE2_EXTRA_OBJECTS": "campaign-npcs"}),
}
ENDGAME_STEPS = {"monster_varieties_endgame": ("monster_varieties", {"POE2_ENDGAME": "1"})}
# The files made from every variety file there is (variety_files.py), written again after the steps above.
# monster_hit_types reads monster-skills.json too.
AGAIN = ["monster_weapons", "monster_mods", "monster_skills", "monster_hit_types", "monster_emerge", "animation_clips"]
# voice_lines reads the clips of every boss, so it comes after animation-clips.json is whole.
AGAIN_STEPS = {name + "_again": (name, {}) for name in [*AGAIN, "voice_lines"]}
OPTIONAL_STEPS = {**LATER_STEPS, **ENDGAME_STEPS, **AGAIN_STEPS}
# Steps whose file is not poe2/<step name>.json.
OUTPUTS = {"experience_levels": "tables/ExperienceLevels.json",
           **{name + "_again": f"poe2/{name.replace('_', '-')}.json" for name in [*AGAIN, "voice_lines"]}}
EXTRA_OUTPUTS = {"monster_varieties_later": ["monster-packs-later"],
                 "monster_varieties_strongbox": ["monster-packs-strongbox"],
                 "monster_varieties_endgame": ["monster-packs-endgame"],
                 "passives": ["gold-respec-prices", "flat-physical-damage"], "mods": ["words", "mod-experiments"],
                 "monster_varieties": ["default-monster-stats", "monster-packs"]}
PROGRAM_STEPS = ["side_stream", "client_constants"]
# What the steps import and is no step itself.
HELPERS = ["dat", "extractor", "geometry_attacks", "spawned_objects", "variety_files", "room_monster_names", "cooldowns", "projectile_art", "spell_growth", "install_data"]
# No game table has the shop's bundles and box contents: both come from the catalogue the client caches when its shop is
# opened. Without one, mtx writes no mtx-bundles.json and mystery_boxes does not run.
SHOP_DATA = Path(os.getenv("LOCALAPPDATA", "")) / "Path of Exile 2/ShopData"
SHOP_STEP = "mystery_boxes"
SHOP_OUTPUTS = {"mtx": ["mtx-bundles"]}
# The one supported client (Agents/ClientBuild.md), and the SHA-256 of its unchanged Bundles2/_.index.bin.
PROFILE, BUILD = "1.0.1", "27643583"
INDEX = "54e351e41af084d7a425dd2566285ece5ff8f0ceed04c5207e1c4e489e69e59f"


def tool(name, project):
    exe = name + (".exe" if os.name == "nt" else "")
    return Path(os.getenv("POE2_" + name.upper()) or project / "bin/Release/net10.0" / exe).resolve()


def preflight(args, steps, steamdump, levelgen):
    errors = []
    if args.stage and os.path.lexists(args.stage):
        errors.append(f"Stage already exists: {args.stage}. Choose a new directory.")
    destination = (args.stage or REPO / "artifacts").resolve()
    if args.bundles.parent in (destination, *destination.parents):
        errors.append("Choose a stage outside the game installation.")
    if not (args.bundles / "_.index.bin").is_file():
        errors.append(f"No _.index.bin in {args.bundles}. Set --bundles to the Steam Bundles2 directory.")
    if not steamdump.is_file():
        errors.append(f"Missing {steamdump}. Run dotnet build scripts/re/poe2/steamdump/SteamDump.csproj -c Release")
    if "server_objects" in steps and not levelgen.is_file():
        errors.append(f"Missing {levelgen}. Run dotnet build scripts/re/levelgen/LevelGen.csproj -c Release")
    if not shutil.which("node"):
        errors.append("Node.js is required on PATH.")
    # SteamDump looks for Tools/ooz by walking upwards from its binary.
    if not (OOZ / "node_modules/ooz-wasm/package.json").is_file():
        errors.append("Missing ooz-wasm. Run npm ci in Tools/ooz.")
    if not any((p / "Tools/ooz/ooz_worker.mjs").is_file() for p in steamdump.parents):
        errors.append("Build SteamDump inside the checkout containing Tools/ooz/ooz_worker.mjs.")
    inputs = [HERE / (name + ".py") for name in STEPS + HELPERS]
    if "client_tables" in steps:
        inputs.append(HERE / "client_tables.py")
    inputs.extend([HERE.parent / "ot_components.py", HERE / "buff-lists.json"])
    if (HERE / "poe2db-mods.json").is_file():
        inputs.append(HERE / "poe2db-mods.json")
    if "mods" in steps:
        inputs.append(HERE / "mod-experiments.json")
    if "monster_varieties" in steps:
        inputs.extend(list(BOSSES.glob("*.cs")) or [HERE / "boss-script-monsters.json"])
    for path in [*inputs, SCHEMA, OOZ / "ooz_worker.mjs"]:
        if not path.is_file():
            errors.append(f"Missing {path}")
    if errors:
        raise SystemExit("\n".join(errors))
    return inputs


def steam_build(bundles):
    """The Steam build of an installation: by its index, which a copy has too, else what Steam lists for the folder."""
    index = bundles / "_.index.bin"
    if index.is_file() and sha256(index) == INDEX:
        return BUILD
    manifest = bundles.parent.parent.parent / "appmanifest_2694490.acf"
    if manifest.is_file():
        text = manifest.read_text(encoding="utf-8", errors="replace")
        folder = re.search(r'"installdir"\s+"([^"]+)"', text)
        match = re.search(r'"buildid"\s+"(\d+)"', text)
        # A copy kept beside the Steam installation is not the build Steam lists.
        if match and (not folder or folder[1].casefold() == bundles.parent.name.casefold()):
            return match[1]
    # A test copy has no manifest of its own: its folder names version and build (PoE2-1.0.1-27643583).
    copy = re.fullmatch(r"PoE2-[\d.]+-(\d{8})", bundles.parent.name, re.I)
    return copy[1] if copy else "unknown"


def check_setting():
    """Game_POE2_BUILD may name the supported client or be unset, as for the servers."""
    value = os.getenv("Game_POE2_BUILD", "").strip()
    if value not in ("", PROFILE):
        raise SystemExit(f"Game_POE2_BUILD={value}: only client {PROFILE} (Steam build {BUILD}) is supported. "
                         f"Set it to {PROFILE} or leave it unset.")


def check_build(build, bundles):
    if build != BUILD:
        found = "cannot be told" if build == "unknown" else f"is Steam build {build}"
        raise SystemExit(f"The client in {bundles} {found}. Only client {PROFILE} (Steam build {BUILD}) is supported: "
                         "name its Bundles2 with --bundles or POE2_BUNDLES.")


def without_client(steps, bundles):
    """The steps this installation can run: PROGRAM_STEPS read the client's program, which a copy of the bundles lacks."""
    if not any(step in steps for step in PROGRAM_STEPS):
        return steps
    from client_constants import beside
    if beside(bundles):
        return steps
    print(f"{' and '.join(PROGRAM_STEPS)} left out: they need the client's program beside Bundles2. "
          "Only the client's F1 network graph depends on it.", flush=True)
    return [step for step in steps if step not in PROGRAM_STEPS]


def verify_stage(stage, build):
    """Check a finished stage against the supported and the installed Steam build. Returns what could be compared, exits on a mismatch.

    The Gateway tests' LocalStage applies the same rules before a private route.
    """
    again = "Generate a new stage from the selected installation."
    try:
        manifest = json.loads((stage / "manifest.json").read_text(encoding="utf-8"))
    except FileNotFoundError:
        raise SystemExit(f"No manifest.json in {stage}. It is written last, so the run did not finish. {again}") from None
    except ValueError as exc:
        raise SystemExit(f"Unreadable manifest.json in {stage}: {exc}. {again}") from None
    if not isinstance(manifest, dict) or not all(isinstance(manifest.get(k), list) for k in ("steps", "files")):
        raise SystemExit(f"The manifest.json in {stage} lists no steps or files. {again}")
    check_setting()
    if manifest.get("profile") != PROFILE:
        raise SystemExit(f"The stage's profile is {manifest.get('profile')}, expected {PROFILE}. {again}")
    if manifest.get("partial") is not False:
        raise SystemExit(f"The stage is partial ({len(manifest['steps'])} steps). Run the generator without --through.")
    missing = [name for name in manifest["files"] if not (stage / "data" / name).is_file()]
    if missing or not manifest["files"]:
        raise SystemExit(f"The stage misses {len(missing)} of its {len(manifest['files'])} files: {', '.join(missing[:3])}. {again}")
    staged = manifest.get("steamBuild")
    if staged != BUILD:
        raise SystemExit(f"The stage's Steam build is {staged}, only {BUILD} is supported. {again}")
    if build == "unknown":
        return f"The stage is from Steam build {staged}. The installation's build is not available. Not compared."
    if staged != build:
        raise SystemExit(f"The stage is from Steam build {staged}, the installation is build {build}. {again}")
    return f"The stage and the installation are both Steam build {build}."


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as source:
        while block := source.read(1 << 20):
            digest.update(block)
    return digest.hexdigest()


def formats():
    """The format number of each file of poe2/ whose content has changed since numbers were kept (data-formats.json; any other file has 1).
    A change to what a generator writes raises its file's number there and says what goes wrong in play with the older file."""
    return {f"poe2/{name}": entry["format"] for name, entry in json.loads(FORMATS.read_text(encoding="utf-8")).items()}


def stamp(data, build, bundles, files):
    """Leaves poe2/stage.json with the data: what it was made from, and in which format each file is. It goes along when the data is
    copied, and the Gateway compares it at its start with the client files it opens and the formats it was built for
    (Program.Poe2Stage.cs). Returns its name."""
    name = "poe2/stage.json"
    made = {"profile": PROFILE, "steamBuild": build, "index": sha256(bundles / "_.index.bin"),
            "files": {relative: sha256(data / relative) for relative in files},
            "formats": {relative: number for relative, number in formats().items() if relative in files}}
    (data / name).parent.mkdir(exist_ok=True)
    (data / name).write_text(json.dumps(made, indent=1) + "\n", encoding="utf-8")
    return name


def has_shop_catalogue():
    return any(SHOP_DATA.glob("*.json"))


def validate(data, name, build):
    extra = EXTRA_OUTPUTS.get(name, []) + (SHOP_OUTPUTS.get(name, []) if has_shop_catalogue() else [])
    outputs = [OUTPUTS.get(name) or f"poe2/{name.replace('_', '-')}.json", *(f"poe2/{stem}.json" for stem in extra)]
    for relative in outputs:
        path = data / relative
        with path.open(encoding="utf-8") as source:
            rows = json.load(source)
        if not isinstance(rows, (dict, list)) or not rows:
            raise ValueError(f"Empty or invalid output: {relative}")
        if name in ("animation_clips", "animation_clips_again", "player_clips", "voice_lines", "voice_lines_again"):
            # The build this stage names, whatever the script found.
            rows["build"] = build
            with path.open("w", encoding="utf-8") as output:
                json.dump(rows, output, separators=(",", ":"))
    if name == "client_tables":
        for table, expected in rows["rows"].items():
            if not table.isalnum():
                raise ValueError("Invalid table name")
            relative = f"poe2/client-tables/{table}.json"
            with (data / relative).open(encoding="utf-8") as source:
                records = json.load(source)
            if len(records) != expected or any(r["_row"] != i for i, r in enumerate(records)):
                raise ValueError(f"Incomplete client table: {table}")
            outputs.append(relative)
    return outputs


def generate(root, stage, steps, build):
    # The standalone scripts derive their output directories from __file__. Only
    # the selected source inputs exist here, with no previous JSON or area captures.
    scripts = root / "scripts/re/poe2"
    paths = sys.path[:]
    sys.path.insert(0, str(scripts))
    argv = sys.argv[:1]
    import dat
    dat.SCHEMA = str(SCHEMA)
    # Nothing more from the checkout, whose copy of a helper would read the checkout's data: one missing from HELPERS stops its step.
    sys.path[:] = [p for p in sys.path if Path(p or ".").resolve() != HERE]
    outputs = []
    try:
        for done, name in enumerate(steps, 1):
            start = time.monotonic()
            log_path = stage / "logs" / (name + ".log")
            with log_path.open("w", encoding="utf-8") as log:
                try:
                    with contextlib.redirect_stdout(log), contextlib.redirect_stderr(log):
                        try:
                            script, settings = OPTIONAL_STEPS.get(name, (name, {}))
                            os.environ.update(settings)
                            sys.argv = argv[:]  # Some scripts read an output or bundle path here, or leave one behind.
                            try:
                                runpy.run_path(str(scripts / (script + ".py")), run_name="__main__")
                            finally:
                                for key in settings:
                                    del os.environ[key]
                        except SystemExit as exc:
                            if exc.code not in (0, None):
                                raise
                        outputs.extend(validate(root / "data", name, build))
                except (Exception, SystemExit) as exc:
                    traceback.print_exc(file=log)
                    raise SystemExit(f"{name} failed: {exc}. See {log_path}") from exc
            print(f"{done}/{len(steps)} {name} {time.monotonic() - start:.0f}s", flush=True)
    finally:
        sys.path[:] = paths
        dat.extractor.close()
    return list(dict.fromkeys(outputs))


def main():
    sys.dont_write_bytecode = True
    sys.path.insert(0, str(HERE))  # Embedded Python may omit the script directory.
    from extractor import DEFAULT_BUNDLES
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--check", action="store_true", help="Check paths and prerequisites without writing or extracting")
    parser.add_argument("--verify", type=Path, metavar="STAGE", help="Compare an existing stage with the installation, writing nothing")
    parser.add_argument("--bundles", type=Path, default=DEFAULT_BUNDLES)
    parser.add_argument("--stage", type=Path, help="New directory, default artifacts/poe2-<random>")
    parser.add_argument("--through", choices=STEPS, default=STEPS[-1], help="Stop after this step for a partial trial")
    parser.add_argument("--keep", action="store_true", help="Keep extracted files in the stage's cache directory")
    parser.add_argument("--later-acts", action="store_true", help="Include campaign monsters, packs and NPCs beyond Act 1")
    parser.add_argument("--endgame", action="store_true", help="Include the monsters, packs and bosses of the endgame maps")
    parser.add_argument("--late-bosses", action="store_true", help="Late boss records, which every full stage has")
    parser.add_argument("--buff-lists", type=Path, metavar="FILE", help="Use this buff-lists.json, measured on the installed client")
    parser.add_argument("--client-tables", action="store_true", help="Preserve all decoded quest and skill rows")
    args = parser.parse_args()
    args.bundles = args.bundles.resolve()
    if args.buff_lists and not args.buff_lists.is_file():
        parser.error(f"No file {args.buff_lists}")
    if args.verify:
        if args.stage or args.check:
            parser.error("--verify takes no --stage or --check")
        if not (args.bundles / "_.index.bin").is_file():
            raise SystemExit(f"No _.index.bin in {args.bundles}. Set --bundles to the Steam Bundles2 directory.")
        print(verify_stage(args.verify.resolve(), steam_build(args.bundles)))
        return
    full = args.through == STEPS[-1]
    steps = STEPS[:STEPS.index(args.through) + 1]
    if SHOP_STEP in steps and not has_shop_catalogue():
        steps.remove(SHOP_STEP)
        print(f"No shop catalogue in {SHOP_DATA}: mystery-boxes.json and mtx-bundles.json are left out", flush=True)
    for wanted, option, more in ((args.later_acts, "--later-acts", LATER_STEPS), (args.endgame, "--endgame", ENDGAME_STEPS)):
        if wanted and not full:
            parser.error(f"{option} requires the full base stage")
        if wanted:
            steps.extend(more)
    if args.later_acts or args.endgame:
        steps.extend(AGAIN_STEPS)
    if args.client_tables:
        steps.append("client_tables")
    if args.late_bosses and not full:
        parser.error("--late-bosses requires the full base stage")
    steamdump = tool("SteamDump", HERE / "steamdump")
    levelgen = tool("LevelGen", HERE.parent / "levelgen")
    inputs = preflight(args, steps, steamdump, levelgen)
    build = steam_build(args.bundles)
    check_setting()
    check_build(build, args.bundles)
    steps = without_client(steps, args.bundles)
    print(f"Profile {PROFILE}, Steam build {build}, {args.bundles}, {len(steps)} steps", flush=True)
    if args.check:
        return
    if args.stage:
        stage = args.stage.resolve()
        stage.mkdir(parents=True, exist_ok=False)
    else:
        (REPO / "artifacts").mkdir(exist_ok=True)
        stage = Path(tempfile.mkdtemp(dir=REPO / "artifacts", prefix="poe2-"))
    print(f"Stage: {stage}", flush=True)
    (stage / "logs").mkdir()
    with tempfile.TemporaryDirectory(dir=stage, prefix=".work-") as temp:
        root = Path(temp)
        for source in inputs:
            dest = root / source.relative_to(REPO)
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(args.buff_lists if args.buff_lists and source.name == "buff-lists.json" else source, dest)
        # Ignore output redirects and debug flags inherited from standalone tools.
        for key in list(os.environ):
            if key.startswith(("POE2_", "LEVELGEN_")) or key == "QUEST_OBJECTS_OUT":
                del os.environ[key]
        os.environ.update(Game_POE2_BUILD=PROFILE, POE2_BUNDLES=str(args.bundles), POE2_STEAMDUMP=str(steamdump), POE2_LEVELGEN=str(levelgen),
                          POE2_CACHE=str((stage if args.keep else root) / "cache"), POE2_STRICT_GENERATION="1",
                          LEVELGEN_POE2_BUNDLES=str(args.bundles), LEVELGEN_OOZ=str(OOZ / "ooz_worker.mjs"))
        outputs = generate(root, stage, steps, build)
        outputs.append(stamp(root / "data", build, args.bundles, outputs))
        manifest = {"profile": PROFILE, "steamBuild": build, "partial": not full, "steps": steps, "files": outputs}
        (stage / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
        (root / "data").rename(stage / "data")
    print(f"Staged {len(outputs)} files in {stage / 'data'}. Live data is unchanged.")


if __name__ == "__main__":
    main()