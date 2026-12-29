# PoE2 1.0.1 development

The server supports one client, **1.0.1**: [Steam build 27643583](../ClientBuild.md). Notes below that name build 27491293 or 27353744 are
findings on 1.0 from before the move.

## What this branch includes

- The corrected [0.5.5 release commit](https://github.com/Ehco/ExileX2/commit/d89dac53bb497819fa11606cd73f6fd51a1a772b), including the inventory and stash fixes and [@fdarkam's early port](https://github.com/Ehco/ExileX2/pull/1).
- [@sealils](https://github.com/sealils/LocalExile2/tree/49d4914c4825b6070fb9654db6052d138ce8591e) contributed PR #5 and the following 224 commits covering simulation, bosses, combat, areas and progression. The merge retains that history.
- [@overabstractor](https://github.com/overabstractor/LocalExile2/tree/c70a7e49c576598fd641d34f2182122f5e1f7e7f) contributed the 1.0 message mappings, layouts, stat changes, terrain variant and data tools used here. Their fork covers Steam builds 27347227 and 27353744. This branch leaves out viewer integration, automatic pickup, automatic ground cleanup and the client preparation package.

Both servers run PoE2 only. Leave `Game_CLIENT` unset or set it to `poe2`.
Keep `Game_BIND` on loopback. Local sessions share a development identity.
Leave `Game_POE2_BUILD` unset or set it to `1.0.1`; any other value stops both servers.
Leave `Game_POE2_ID_SHIFTS` unset to use the built-in mapping. Both servers print the selected profile at startup.
If using a custom `Game_GATEWAY_PORT`, set it in both environments so the login assignment matches the listener.

Both servers write their log from a thread of its own, whole and in order, so a slow console or disk does not hold up the
game. It is written as soon as something waits and, when the server ends by itself or by an unhandled exception, to the
last line. A server killed from outside can lose what was logged since the last write, normally the lines of about the last
millisecond (more when the PC is overloaded). `Game_LOG_QUEUE=0` writes each line before the server goes on; a kill then loses none.

`Game_POE2_KEPT_CHECK=16` compares every 16th value that the server keeps from one use of a skill to the next (the supports'
modifiers, combat and weapon values, the nodes' and jewels' stats, the offence stats) with one made anew, `1` each. The log
then says `kept-check: N compared, M different` every ten seconds while values are compared, and shows each new difference. It is off without the
switch, costs time, and changes nothing in the game.

When the PC's memory is nearly full, the .NET runtime stops the whole server for a full garbage collection, over 100 ms, soon after an
area was loaded. The server therefore makes that collection itself before a character's first frame, only when nobody else plays and
only when memory is that short. `Game_POE2_REST_COLLECTION=0` turns it off.

`Game_POE2_BEAT_LOG=1` measures the server's beat in the frame loop itself. Every ten seconds the log gets the share of beats sent
30 to 37 ms after the one before and up to five of the worst others, each with how late it started, its tick, its sending, the
player's due work before it and the garbage collection's pause. Messages between two beats (hits at their own time, answers to the
client) are no beats; counting them from the log's lines makes the beat look less even than it is.

## Renly and moving attacks

This release adapts [osmnbtrclk’s PR #8](https://github.com/Ehco/ExileX2/pull/8) to the Echo build.

- After the Miller quest, choose Renly's reward and place it in an empty backpack cell. The 1.0 client
  uses the same message for reward picks and vendor purchases. The server assigns fresh item IDs across
  windows so a delayed reward click cannot spend gold at the next shop.
- Hold a direction and fire a bow or use Lightning Arrow. The server continues walking during a ranged
  basic attack or a skill marked `UsableWhileMoving`. Turning or stopping preserves the pending shot.
  Explicit movement restrictions take priority. An action's own slowdown is applied as the client
  does (`Poe2ActionPace`: a bow shot walks at 30 % until half of its clip, reached and left by 160 % a second;
  with the key held to its end, see "The answers to the skill keys" in PORTING-POE2.md).
  The client takes the slowdown from the skill's record only, so the record carries its four stats
  (`Poe2SkillRecordStats.PlayerPaceStats`), and the server slows the walk by the record. Cyclone is slowed until its channel is finished.
- The optional movement helper knows the six places of client 1.0.1. The last two address action snapback and the weapon stance after
  area travel. The server never runs this helper automatically. Its `--check` mode is read-only.
  A partial upgrade creates a separate `.before-position-upgrade` backup and preserves the first backup.

**Lightning Arrow walk speed (COMBAT-07).** In the 1.0 server simulation, a Ranger walking east
from (200,200) covered 37 cells in one second with or without a single shot. With identical steering
and no position reports, all 2,501 paired samples per route matched at 1 ms intervals through 2.5 s.
`MovingAttacksPoe2Tests` uses an 800 ms synthetic bow and no clip data. Both runs share the cells below.
The final column gives the projectile spawn, distinct from the archer's cell at release.

| Input | 100 ms | 400 ms | 1 s | Spawn at 400 ms |
|---|---|---|---|---|
| East | (204,200) | (215,200) | (237,200) | (218,200) |
| Turn north at 100 ms | (204,200) | (204,211) | (204,233) | (206,209) |
| Block x ≥ 211 | (204,200) | (210,200) | (210,200) | (210,200) |
| Roll at 200 ms | (204,200) | (216,200) | (244,200) | Cancelled |

After the roll, x went from 264 to 301 between 1.5 and 2.5 s in both runs. Repeating the comparison
with local 1.0 data also gave 10,004 matching cell pairs. The straight shot first appeared at 209 ms
with the archer at (208,200) and the projectile at (215,200). Release timing depends on the data.
These samples measure the server estimate for one skill. A live client's speed may differ.

The contributor reported the live Ranger and reward results. Integration checks used simulated sessions
for the reward, shop, held shots, collision and steering, plus a read-only client layout check.
Run `python -B scripts/re/poe2/test_patch_position.py` to check the helper against synthetic fixtures.

The client exe that ships to an install must carry those patches: run
`python -B scripts/re/poe2/patch_position.py data/poe2/PathOfExileSteam.patched.exe` (six sites: position, echo,
action-lockstep, action-distance, action-never, stance) before copying it into the Steam install as
`PathOfExileSteam_le2.exe`. An unpatched copy rubber-bands on walks and rolls in a straight line.

### Optional: the client tells the server its place while walking

While you hold a walk key, the client normally tells the server only when the direction changes. In between the server has to
work out where you are, and in a pack of monsters it can be wrong: it then has you walk on while the client holds you, or the other
way round, and the monsters go for the wrong place. With this patch the client says its place in every frame, and the
server takes it from there.

    python -B scripts/re/poe2/patch_walk_record.py data/poe2/PathOfExileSteam.patched.exe
    python -B scripts/re/poe2/patch_walk_record.py data/poe2/PathOfExileSteam.patched.exe --check
    python -B scripts/re/poe2/patch_walk_record.py data/poe2/PathOfExileSteam.patched.exe --undo

- **It is optional.** The server notices by itself whether a client does this (`Game_POE2_WALK_RECORDS`, on). Without the patch
  everything still works; you only keep the calculated place described above.
- **It is for walking with the keys.** A walk by mouse is calculated by the server with the patch and without it. While you stand the client says nothing:
  if monsters push you then, the server may have you a few cells off until you press the next key.
- **Only on the prepared copy**, after `patch_position.py` and before the copy goes into the install. It refuses the install's own exe, a copy without
  the position patch, and every build but 27643583.
- `--check` only says what is patched. The first run keeps the copy as it was as `<copy>.before-walk-record`; `--undo` takes back
  this patch alone and leaves the others in.
- `python -B scripts/re/poe2/test_patch_walk_record.py` checks the helper on made-up files.

How it works: "The held walk as a contract" in `PORTING-POE2.md`.

## Ordinary gear candidates

`Poe2Drops.GearBases` reuses a read-only list for the same loaded item table and level through 100.
Higher levels are filtered on demand. Loading a new table gives it independent lists. Eligibility,
row order and random selection stay the same. The pool test in `DropsPoe2Tests` checks level
boundaries, order, sharing and table isolation.

## Equipment quality (ITEM-05)

See the [weapon and listed-item checks](poe2-weapon-quality.md) for build 27643583.

These are measurements of the 1.0 server. The [graphical client check](poe2-weapon-quality.md#graphical-client-check) shows the same sword values.

| Rarity | Server rule | Armourer's Scrap on a level 30 cuirass | Blacksmith's Whetstone on a level 90 two-handed sword |
| --- | --- | --- | --- |
| Normal | +5 | 0 to 5 | 0 to 5 |
| Magic | +2 | 0 to 2 | 0 to 2 |
| Rare | +1 | 1 to 2 | 0 to 1 |
| Unique | +1 | 1 to 2 | 0 to 1 |

`CraftingPoe2Tests.Armour_quality_spends_one_scrap_per_change_and_survives_a_reload`
uses a synthetic unique and runs each armour case up to 20. Each accepted use spends one Scrap.
The test checks the saved quality and restores a fresh session after every use.
At 19 even a +5 or +2 gain stops at 20. At 20 or on a wand, a Scrap produces no change or save.

The sword column is a separate one-use replay with local 1.0 data, a Corroded Longsword
at the first three rarities and Echo of Kalandra (Primordial Blade) for unique.
Each sword rejected a Scrap, spent one Whetstone and retained its quality after a JSON save and reload.
Neither run establishes the official gains. The client states the 20% maximum but no gain per use, so the
constants stay provisional.

## Minion Mastery on area entry

A compatible mastery can raise a minion skill's effective gem row. Its item keeps the socketed level.
Area entry registers both the original and raised monster levels. The saved-warrior cases in
`MinionsPoe2TestsSupports` verify the levels of spawned units with and without mastery. They do
not cover replacing a support on an already active summon.

## Summons after a gem change

The server registers the monster rows and levels that socketed gems and uncut gem tiers can reach on area entry.
A cut or upgrade reconciles persistent summons before the next queued spawn. Only the changed slot replaces its
summons. If the new monster definition is missing, the slot stays inactive without reserving Spirit. Unearth
also requires the requested level when the gem specifies one.

[SkillKindsPoe2Tests](../../tests/GameServer.Core.Tests/SkillKindsPoe2Tests.cs) compares a mid-area change with
a fresh entry and checks the missing definition, the other slot's pending summons and Spirit priority.
These are server tests. The client's handling of the expanded area-entry list still needs a live check.

## Support multipliers on hits and ailments

Faster burning raises ignite damage per second and shortens the burn in the same proportion before
tick rounding. Swift Affliction scales damaging ailments. Overpower scales stun damage on supported
weapon hits without increasing the hit's life damage. See `AilmentSupportScalingTests` for the
stat checks. These checks do not measure rendered effects or final tick rounding.

## Reproduce the offline tests

Use the [offline checks](../GettingStarted.md#offline-checks) from a clean checkout. The contributor queue and proof for individual checks are in the [feature tracker](https://ehco.github.io/ExileX2/).

The [build compatibility matrix](poe2-compatibility.md) lists dated results and untested cases for each Steam build.
The [v1.0.6 test report](../releases/v1.0.6.md#verification) separates offline tests,
private map tests and contributor playtests. Rerun the checks for each change.

[LocalSessionPoe2Tests](../../tests/GameServer.Core.Tests/LocalSessionPoe2Tests.cs) exercises both directions of the
login codec, character listing, Play, area entry, movement, inventory changes and rejoining. It uses synthetic
messages, an in-memory account store and a deterministic area assignment.
[CombatRoutePoe2Tests](../../tests/GameServer.Core.Tests/CombatRoutePoe2Tests.cs) checks that a kill only gives
one reward, a scroll stays on the ground until picked up, and a stash deposit survives rejoining.
[EndgamePoe2Tests](../../tests/GameServer.Core.Tests/EndgamePoe2Tests.cs) uses synthetic monsters and instance memory
to check a town portal out of a map and an Atlas portal back into it. The last target grants completion once across
overlapping visits. A named boss takes priority over other rare targets. Prepared waystone encounters
retain their kills across portals even with `Game_POE2_PROGRESSION_RULES` off.
[AttackEffectsPoe2Tests](../../tests/GameServer.Core.Tests/AttackEffectsPoe2Tests.cs) compares mana leech with
0%, 80% and 100% physical damage conversion. It also checks that supports can prevent guaranteed bleeding and ignite.
[JewelSocketsPoe2Tests](../../tests/GameServer.Core.Tests/JewelSocketsPoe2Tests.cs) exercises jewel insertion and
removal on a Primordial Blade in the main hand and backpack. It also checks rejected clicks and reloads a rolled jewel.
[ReflectionPoe2Tests](../../tests/GameServer.Core.Tests/ReflectionPoe2Tests.cs) checks the innate skill, its supports,
the double's attacks and their contact times, Cyclone release, weapon changes and the two animation requests using synthetic data.

[Poe2EndgameDataTests](../../tests/GameServer.Data.Tests/Poe2EndgameDataTests.cs) checks sparse Atlas tables in memory.
An empty weight list gives each biome weight 100. A short list gives omitted entries weight zero.
If a biome has no candidates, the Atlas draws from maps with a positive weight elsewhere. If none qualify, only
the hub remains. Missing or invalid tier levels fall back to 64 plus the tier unless a valid row exists.
A table that is cut or whose lists or strings point outside it is refused, and the Gateway starts without the endgame.

The Bejewelled base implicit selects jewel sockets. A new Primordial Blade has two. To exercise the server path,
pick up a jewel, place it in an empty socket, and remove it with the cursor empty. On build 27491293, the socket
panel sends **put** as code `0x39` (wire `0x3e`, 18 bytes) and **take** as code `0x38` (wire `0x3d`, 19 bytes).
`InstanceGemsPoe2.ReadSocketClick` reverses the legacy socket directions for 1.0. Grid pickup and placement
remain code `0x2a` and `0x2c` (1.0 wire `0x2f` and `0x31`).

The Sockets component's byte per socket is `kind << 1 | filled` (reader `0x1429101ff`). The kind says what the client
lets into the socket; its test `0x14290f9b0` runs before it sends **put**, and a refused click sends nothing:

| Kind | Takes | Sent for |
| --- | --- | --- |
| 1 | support gems | skill gems, a weapon's granted skill (`Poe2Items.SupportSocketColour`) |
| 2 | jewels | Bejewelled bases (`Poe2Items.JewelSocketColour`) |
| 3 | runes, soul cores, idols | every other weapon and armour (`Poe2Crafting.AugmentSocketColour`) |

The skill panel (`0x140c01390`) and the gem cutting window with a chosen skill gem (`0x140b84510`) both ask it through
`0x14213dc10`.

After the route byte, both socket requests carry the inventory ID, item ID and zero-based socket index.
The third byte from the end (`m[^3]`) selects the host's own sockets (`0xff`) or an inherent skill's support
sockets (`0` for Echo's Reflection). A successful change replaces the host with a
fresh item ID, updates the cursor and refreshes equipped stats. A refused click leaves both items in place.
`SavedCraft.Sockets` still holds type hashes with zero for an empty socket. `SavedCraft.Jewels` stores full jewel
records by socket index, preserving mods, item level, corruption and names across reloads.

A socketed jewel, augment or support whose item type, jewel class or unique the loaded data lacks stays with its socket
(`ItemSocket.Kept`). The client is sent an empty socket, it gives no bonus, and nothing can be put there or put over it. The
save keeps its hash and record, so it is back once the data has it again. A loose gem with such a socket is refused by the
skill slots. A gem in a skill slot, or a support in it, whose item type alone is missing stays in play and keeps its quality,
corruption and sockets. Selling, disenchanting or destroying the host still takes everything in it.

A rune, soul core or idol is picked up with a left click and goes into the socket that is left-clicked, in the backpack
or worn (`0x140513f20`; **put**, one per click from a held stack). The client refuses it by itself on an unidentified item,
on a class, unique, jewellery or corrupted item the augment does not allow, over the same augment and over a socket-bound
one. It asks first when the socket is taken or the augment is socket-bound. Augments are replaced, never taken out. The
server applies the same rules, and still answers the item-on-item request (`0x8f`), which names no socket. The crafting rules check `crafting.json`
first. When that table lacks the core, the server can use the effects and jewellery flag from `item-types.json`
to fill a compatible empty augment socket. Only the full crafting table records whether a core fits unique items,
or corrupted and sanctified ones, so the fallback excludes them. Both paths reject Bejewelled bases.

Build 27491293 has 95 essences with 180 class rows. A row with a text of its own is a special effect, not a guaranteed
modifier, and the server refuses it before anything changes, even when the row names a modifier:

| Essence | Eligible targets | Effect | Server |
|---|---|---|---|
| `CurrencyCorruptedEssenceDelirium` | rare body armours | Allocates a random notable passive; its modifier has the value 0 in the data | refused: which passives can come is not known |
| `CurrencyCorruptedEssenceAbyss` | rare items of its 29 classes | Mark of the Abyssal Lord, a prefix or suffix for desecration to replace | refused: the server has no such desecration step |
| `CurrencyPerfectEssenceAttribute` (no text) | rare amulets | 7–10% increased strength, dexterity or intelligence | removes a modifier and adds one of the three |

The last one needs a `mods.json` written by the current `mods.py`: earlier ones lack its three modifiers, and the essence
is refused. Where several modifiers of a row fit an item, each is as likely. That is the server's choice, not a confirmed rule.

A loopback check ran Auth and Gateway as separate processes with a disposable SQLite database and a local password
account. It verified login, character selection, movement and all 134 inventory grids. The harness moved seven scrolls
from (0,0) to (3,2) and verified the position by reconnecting. Camp and Clearfell both passed using simulated input.

The [Core portal tests](../../tests/GameServer.Core.Tests/EndgamePoe2Tests.cs) cover six entries per waystone
and reject late completion after the same map opens again. Clicking the hub's return portal and using
`/atlas enter` draw from the same six entries. A return click must match the current cast, run, area and instance.
Replacing the portal during the walk leaves the new portal and the entry count intact.
The [Gateway tests](../../tests/GameServer.Gateway.Tests/EndgamePoe2Tests.cs)
hold the first assignment open to check that a second portal waits for the same instance. These checks use
simulated sessions. Live portal travel still needs verification.

## Generate a private trial dataset

The staged generator reads the [frozen client build](../ClientBuild.md), 1.0.1. It needs a local Steam copy of it, Python 3,
Node.js with npm and .NET 10. For a non-default Steam library, pass `--bundles` with the path to its `Bundles2` directory.
Run the following from the repository root.

```powershell
$env:Game_POE2_BUILD = '1.0.1'
dotnet build scripts/re/poe2/steamdump/SteamDump.csproj -c Release
dotnet build scripts/re/levelgen/LevelGen.csproj -c Release
npm ci --prefix Tools/ooz --ignore-scripts --no-audit --no-fund
python -B scripts/re/poe2/install_data.py --check
python -B scripts/re/poe2/install_data.py --stage artifacts/poe2-trial --later-acts --endgame --client-tables
```

The Clearfell route alone does without the last three options. The other private Gateway tests need `--later-acts` and
`--client-tables`, and `ObjectLayoutsPoe2Tests` also `--endgame`, for the maps' monsters.

The generator reads this client only and stops on another one. The Gateway and the test suites refuse data that name another build, or none
(`Poe2DataBuild`): generate them again.

The generator defaults to a fresh directory under `artifacts/`. It writes a manifest with the Steam build and filenames,
logs for each stage, and a private `data/` tree. Use `--stage` for a specific new directory. An existing destination
is rejected. Nothing is installed over active data. Only use output from a completed run with `partial` set to
`false`. Keep the generated files out of Git. During staging the generator ignores `QUEST_OBJECTS_OUT`,
so a standalone output override cannot overwrite an existing quest catalogue.

The data holds `poe2/stage.json`: the profile, the Steam build, and the SHA-256 of `Bundles2/_.index.bin` and of every
generated file. It is copied with the data, and the Gateway compares it at its start with the client files it opens
(`Program.Poe2Stage.cs`), in one line beginning `poe2 data:`. `ERROR` is data from other client files, after a Steam
update for example. `WARNING` names files written again by a single script since, or gone. Data without the file, from a stage made
before 2026-12-26, is "not known". None of these stops the server, only another build does. `uniques.json`
is not covered, for the stage does not write it. Tests: `DataStagePoe2Tests`, `test_install_data.py`.

**After an update of the server**, look at the Gateway's first lines. Data made before a change to a generator still loads, but
something in play is then missing or wrong. The Gateway names those files and what goes wrong with each:

```text
[gateway] WARNING: 1 file of data/poe2 is older than this server. Run scripts/re/poe2/install_data.py and put its files in place. Until then:
[gateway]   player-clips.json: arrows start one cell too far out
```

Generate a new stage as above and copy its `data/` over yours. The numbers behind it stand in
[data-formats.json](../../src/GameServer.Gateway/data-formats.json): the stage writes them into `stage.json`, and the Gateway has the same
list built in. A file that is not listed has 1, as have all files of a stage from before the numbers. A change to what a
generator writes raises the number of its file, and of every file made from that one, and says what goes wrong in play with the
older file. A file written again by a single script is not judged; the line beginning `poe2 data:` names it.

The last step, `client_constants`, reads the 64-byte table of the client's latency side channel from the program beside
`Bundles2` (`Poe2LatencyAnswers.cs`). It and `side_stream`, which reads the program too, are left out, with a note, when only the bundles are
there. To add the file to existing data, run `python -B scripts/re/poe2/client_constants.py`; without it the Gateway
works as before, but the client's F1 network graph climbs.

On Steam build **27491293**, all 23 steps produced 27 JSON files. Build detection worked with `Game_POE2_BUILD` unset. The staged Clearfell round trip passed,
and the seed-1 tile hashes for G1_town, G1_2 and G1_4 matched the values in the [level generation notes](re/011-level-generation.md).
With `--later-acts --client-tables`, the generator now produces 209 files in 32 steps on the same build. The added files are
`monster-weapons.json`, `bosses-late.json`, `mtx.json`, `mtx-bundles.json`, `mtx-looks.json` and `mystery-boxes.json`.
Later steps are not in those counts: `side_stream` adds `side-stream.json` (for the answer to the client's heartbeat), `timeless_jewels` adds `timeless-jewels.json`, `arrow_looks` adds `arrow-looks.json` (the arrow the model holds beside a bow), and
`monster_resistances` adds `monster-resistances.json` (what each monster type resists of itself).
An `animation-clips.json` without `stanceActs` (what a monster's clips are after a change of stance) or `at` (where a clip's events are)
works as before; for bosses that change stance run `animation_clips` and `voice_lines` again.
The bundles and mystery boxes need the shop catalogue the client caches in
`%LOCALAPPDATA%\Path of Exile 2\ShopData`, which is only read; without it the stage skips both files.
Stages made before the monster projectile fix lack most ranged attacks. In 1.0 the projectile's table Id is only in
`GrantedEffects.SkillID`; the `monster_projectile_variation` constant is gone from those skills. In the same way a skill's added
attack time moved from the stat `total_attack_time_+_ms` to `GrantedEffectsPerLevel` column `_23`. The client
adds it to the weapon's time before the attack speed (`0x1427110c0`), so the speed shortens it too; the server does the same and
sends the sum in the skill record's `main_hand_total_base_attack_duration_ms` and its off hand's. Regenerate older stages
in a new folder for the Riverbank checks. They require quest definitions and the updated weapon stances.

On Steam build **27353744**, the first 17 steps completed and produced 21 JSON files, including 52 server-object types.
All 134 inventory definitions matched the installed table. The plain topology variant changes from 57 to 58.
Selecting the older variant on the new build prevented Clearfell Encampment from generating.

### Run the complete private suite

After building the tools above, generate a new stage with all optional inputs. On Steam build
**27643583**, this produced 206 files in 28 steps. Run from the repository root.

```powershell
$env:Game_POE2_BUILD = '1.0.1'
python -B scripts/re/poe2/install_data.py --stage artifacts/full --later-acts --endgame --client-tables --late-bosses
if ($LASTEXITCODE) { throw 'Stage generation failed' }
python -B scripts/re/poe2/install_data.py --verify artifacts/full
if ($LASTEXITCODE) { throw 'Stage verification failed' }
$env:LE2_STAGE = (Resolve-Path 'artifacts/full').Path
$env:LE2_LATER_SEEDS = '1'
dotnet test GameServer.slnx -c Release
```

`--late-bosses` adds [late boss records](poe2-late-bosses.md) for the script checks.
`LE2_LATER_SEEDS` opts into the slower serial audit. To repeat a subset, set
`LE2_LATER_AREAS` to a comma-separated list such as `G4_8b,G6_6_2,G5_15`. Leave it
unset to audit all later campaign areas. An audit can pass when a layout is missing
if the server offers a valid rescue destination. Read the area summary for coverage.

### Include endgame encounters in the private stage

Add `--endgame` to a full generation to include the optional map monster tables.
It works independently of `--later-acts`. For a fresh combined stage, run

```powershell
python -B scripts/re/poe2/install_data.py --stage artifacts/poe2-maps --later-acts --endgame
python -B scripts/re/poe2/install_data.py --verify artifacts/poe2-maps
```

The generator follows both the map's pack references and the pack's area references.
It writes `monster-varieties-endgame.json` and `monster-packs-endgame.json` under
the stage's `data/poe2`. The Gateway reads them from its corresponding private
data directory with `Game_POE2_ENDGAME=1`. Existing campaign rows take priority.
The additional tables do not grant hub access. A pack reference alone cannot
establish that a layout is reachable or that its objective can be completed.

### Generate the Echo catalogue

The private stage includes `mods.json` and `item-types.json`. The optional unique catalogue is a separate
step. For an Echo-only trial on build **27491293**, run the following after staging. Use the same local
`POE2_BUNDLES` path as the stage if Steam is installed elsewhere.

```powershell
$stage = (Resolve-Path 'artifacts/poe2-trial').Path
$env:POE2_CACHE = Join-Path $stage 'cache'
python -B scripts/re/poe2/uniques.py --echo-only "$stage/data/poe2/uniques.json"
if ($LASTEXITCODE) { throw 'Echo catalogue generation failed' }
```

This reads the staged `item-types.json` beside the destination and the local game tables. It creates a new
file with one unique and refuses to overwrite an existing file. It uses the eleven `IterExsilium` rolls,
matches the full import's equivalent mod IDs for save compatibility and omits website-only descriptive text.
Both import paths retain Bejewelled and resolve `UniqueGrantsReflection1` through `ModGrantedSkills` to
the Reflection gem. On this build the two implicit hashes are 28411 and 61743. The grant also has a
lookup-only row in `mods.json` and cannot roll as a random affix.

For the **full catalogue** instead, set `$env:POE2_UNIQUES_OUT` to a separate unused output path and run
`python -B scripts/re/poe2/uniques.py`. This path fetches the poe2db index and one page per unique.
On build 27491293 the import produced 515 uniques, 20 of whose mod lines matched no mod. Add `--offline` if those pages are already cached in `Tools/re/out/poe2db`. Clear the temporary
`POE2_UNIQUES_OUT` and `POE2_CACHE` settings after generation.

The Gateway reads `data/poe2/uniques.json` in its working directory. For a new test setup, copy the chosen
catalogue there alongside the matching staged data before starting the server. Keep a populated catalogue
intact when trying the one-item version in a separate setup. Run `python -B scripts/re/poe2/test_echo_catalog.py`
to check the lookup and overwrite guards with synthetic tables.

## Spell effect duration

For ground damage, walls, storms, orbs and timed bombs, the duration multiplier applies once to the
lifetime. The pulse interval and the orb hit cap stay independent. The duration cases in
`SpellsPoe2Tests` compare shorter and longer lifetimes in simulated sessions.

## Compare quest and skill data with the client

Run the normal private stage with `--later-acts --client-tables` for a full data comparison.
The first option adds monster varieties, packs and NPCs with their dialogue variants.
NPC definitions come from the NPC and dialogue tables, including variants absent from
a single generated map. This catalogue does not certify that every layout generates.
The second option adds `data/poe2/client-tables.json` and table files under
`data/poe2/client-tables/`. The manifest records undecoded names separately.
Keep these files private and install only a validated stage that matches the client.

`--endgame` adds the endgame maps: `monster-varieties-endgame.json` and `monster-packs-endgame.json`, from the packs of
each map's `EndgameMaps` row and the bosses of its `WorldAreas` row. The Gateway loads both with `Game_POE2_ENDGAME=1`;
without them the maps are empty. With `--later-acts` or `--endgame` the six files made from the varieties (weapons, hit
types, modifiers, skills, emerging, animation clips) are written a second time, once every variety is known. To write the
two files alone, run `scripts/re/poe2/monster_varieties.py` with `POE2_ENDGAME=1`, then those six scripts.

The Gateway loads quest definitions and their ordered stages from `quests.json`.
QuestStates columns _13 and _14 are a stage's needed and forbidden league quest flags, by the client's ids (Finding the
Forge: 4026, CraftingBenchToolsUsed): `leaguePresent` and `leagueMissing`.
A session's QuestStage checks required and excluded flags without awarding progress.
The client draws its tracker from the flags. SkillGems, GemEffects and GrantedEffects
keep their original row numbers. The skill engine can resolve weapon grants by the
linked ActiveSkills id when no effect-specific handler exists. Additional rows are
available through Poe2ClientTables. A data row alone does not implement an encounter,
NPC action or skill mechanic.

Use `Game_POE2_LATER_ACTS=1` on both processes. Enable `Game_POE2_QUEST_OBJECTS=1`,
`Game_POE2_QUEST_TRAVEL=1`, `Game_POE2_BOSSES=1`, `Game_POE2_GEMS=1` and
`Game_POE2_REWARD_WINDOW=1` on the Gateway. `Game_POE2_LATER_OBJECTS=live`
would leave out the later NPCs whose component layout Act 1 lacks. Leave proximity kill credit
off. With the local default seed, G4_8b uses 2 and G6_6_2 uses 3 to avoid overlap
failures. G5_15 uses seed 2 for a route through Noble Terraces. The Cradle of the Nine
(G5_13) needs in-area travel enabled (the default) to reach its arena. See the
[Act 5 terrain checks](re/011-level-generation.md#act-5-arena-and-terraces).

## Combo Finisher on gem attacks

A melee gem with the Combo Finisher requirement and damage stats keeps its own counter in the area.
A damaging melee hit from another Strike adds one while the finisher can use the active weapon.
An accepted finisher spends its counter once, before the swing. A rejected attempt costs no mana,
and failed payment preserves the counter. A held repeat checks again. A real weapon-set change or
six seconds without a new Strike resets progress. Changing supports resets that slot.

The requirement and multiplier come from the equipped support. The timeout and weapon-set reset
follow the Combo keyword. This covers the native gem attack path, including ground and targeted uses.
One counter serves it and the skills with a combo of their own ([gem mechanics](poe2-gem-mechanics.md)). Run the server regression with
`dotnet test tests/GameServer.Core.Tests -c Release --filter FullyQualifiedName~ComboFinisherPoe2Tests`.

## Support gem sockets

The code of a socket (the Sockets component's byte is code × 2, plus 1 when it holds an item) says what the client puts
in it. Its check for a support gem (build 27491293, `0x14290f9b0`, called from `0x14213dc10`) wants **code 1**. In any
other socket it shows "This support can't be socketed into this skill" and sends nothing. The server sent 4, so no
support could be placed in any skill, although each gem's tooltip listed the skills it supports.
`Poe2Items.SupportSocketColour` now gives code 1 to cut skill gems, Jeweller's Orbs and Echo's Reflection.
Jewel sockets keep code 2.

Tried with client 1.0.0c in standalone mode, a local account and loopback listeners, with scripted mouse input: a
level 12 Witch with Echo and two Rubies in the main hand.

| Action on Reflection | Client | Server |
|---|---|---|
| Rapid Casting I into socket 1 | Drawn in the socket, capacity Int 1/3 | `0x3e` taken, the skill record lists one support |
| A second Rapid Casting I into socket 2 | "You already have 1 support of this category socketed in this skill." The gem stays on the cursor. | No request |
| Feeding Frenzy I into socket 2 | "This support can't be socketed into this skill". The gem stays on the cursor. | No request |
| Efficiency I into socket 5 | Drawn, Str 1/1 | `0x3e` taken, two supports in the record |
| Take Rapid Casting I out, put it into socket 3 | On the cursor, then in the socket | `0x3d`, then `0x3e` |
| Save, restart the servers, log in again | Supports in sockets 3 and 5, both Rubies in the sword | Loaded from the save |
| Take Efficiency I out after that | In the backpack | `0x3d`, one support in the record |

On the same client a Rusted Cuirass with an empty augment socket showed no ring with code 3 or 4, and a rune could not
be placed. What that socket needs is not known yet.

A support in a skill slot keeps its quality and corruption. The character's gem list stores them in a second entry
(`Poe2Gems.EncodeSupportState`), because the support's own 32-bit entry is full. The save format is unchanged: old saves
load with quality 0, and an older server drops the extra entries. Quality lost before this change cannot be recovered.
Covered by unit tests only, not tried with a client.

## Time Snap

A registered Time Snap cast restores other stored skill uses when the cast completes. The caster
still pays mana and keeps Time Snap's cooldown. The Time Snap cases in `SkillCooldownsPoe2Tests`
use a two-charge skill and cover insufficient mana. This does not grant the ascendancy skill to a
character or change weapon reload timers.

## Mouse movement

Generate item-types.json and player-clips.json from the same build. Use the
ItemClasses.ItemStance foreign key for weapons and shields. A Wooden Club uses
OneHandSword (row 3). The active mace record in 0x324 needs the stance name and
refresh byte on login and equipment changes. The default stance lacks DoubleSlam.
RealWorldPoe2Tests checks the Warrior's record, Rolling Slam contacts and every
Melee animation variant. Ordinary attack combo order is still estimated.

Rolling Slam checks the player's walkable cells through the last contact and sends one
stationary direction at recovery. A new movement command supersedes the pending stop.
For a live check, aim into a wall, release, then click along the wall during recovery.
The carry distance is the clip's own way at the attack's speed (about 13 cells), as in two recorded
uses. That his slams also hit what he has rolled past is inferred. See AreaAttackPoe2Tests and
ClipMovesPoe2Tests for the offline cases.

In click-to-move mode, select Move on the skill bar and bind it to the left mouse button.
The server lists the built-in Move action on entry, stores the binding across areas and
rejoins, and walks toward the clicked cell after release. A new click redirects the route.
Long clicks refresh their direction after eight cells. Short clicks aim at the target
cell. Switching to direction input keeps the position reached during the click.
The existing direction controls remain available. The packed slot value uses 0xff2909
for Move so its wire id 0x20002909 fits the existing 24-bit skill field.

## Carried gems and flask charges

A loose skill gem saves supports under `InherentSupports`. Older socket hashes and complete records in
`Jewels` or `GemSupports` are combined only when they agree. If two records claim the same socket or
the layout cannot be read, the character can still enter and move the gem. Its sockets remain inactive
and the original crafting record is written back unchanged. The gem cannot be equipped, sold or crafted
while its layout is unresolved. See [the save round trips](../../tests/GameServer.Core.Tests/SavedGemFormsPoe2Tests.cs).
A separate row-based format paired a level-15 fallback with a tagged high support level. Only a matching
row, skill slot and socket qualify for that import.

A flask without a saved count still starts full on the bar and empty elsewhere. An explicit zero stays empty.
The Gateway queues changed charges with the inventory before transfer and after the last frame on disconnect.
A flask missing its data stays in the save until it can be restored.

## Characters from 0.5.5

BaseItemTypes rows moved in 1.0: of the 1188 gem rows of 0.5.5, 934 name another gem and 248 none. The item hash
(HASH32 of the Id) is the same in both, so `Character.SkillGems` keeps gems by hash. The older `Character.Gems`, by row,
is never changed any more. When Auth starts, `SqliteAccountStore.NameGems` fills `SkillGems` for characters without it:

- An item record without the `GemExperience` key was last written before the server knew 1.0: its rows are 0.5.5's
  (`Poe2GemRows055`).
- Otherwise a row that is no gem of its kind in one of the two tables rules that build out.
- When nothing decides, the character is left alone, its rows are read as the loaded data's, and Auth logs it.

1.0 has 278 of the 2699 mods of 0.5.5 no more, and the client stops on an unknown one. Such mods, enchants and implicits
are not sent or counted, but stay in the item's record (`KeptMods`). A rare without a known mod shows as a normal
item and is still saved as the rare. What the official game does with these items is not known.
Gems, item types and uniques that the loaded data lacks are kept aside and saved again. If the place of an item, a worn
item, a tree jewel, a flask or a charm was filled meanwhile, it comes back in the backpack, or stays aside while that is
full. A stash item takes a free cell of a stash tab. A skill gem whose slot was filled comes back in the backpack with its
supports, a support whose socket was filled alone, on entering and while there is room (ours). The save names the gem that
a support kept aside belongs to (`Host`), so another gem in the slot never gets it.

The starting weapon and flasks go only to a character whose items were never saved (`Items` null).

## A held stack across a reconnect

Checked live on 2026-12-24: the Steam client, build 27491293, against `main` at `d48fa20f`, a disposable character whose
save held 7 Orbs of Transmutation in the first stash tab and full stacks of 40 Scrolls of Wisdom in the bag. Each reconnect
is "Exit to character selection" and Play. The numbers are the same on the client and in the save. On 2026-12-28 build
27643583 gave the same results with a full bag and with room in it ([Live Clearfell route](#live-clearfell-route)).

| Step | 60 cells full | One cell free |
|---|---|---|
| Before | stash 7, bag 2400 | stash 7, bag 2360 |
| Orbs picked up from the stash | cursor 7, bag 2400 | cursor 7, bag 2360 |
| First reconnect | cursor 7, bag 2400 | the 7 orbs in the free cell, bag 2360 |
| Put back into the stash | stash 7 | stash 7 |
| Second reconnect | stash 7, once; bag 2400 | stash 7, once; bag 2360, the cell free again |

A click on the ground with the stack held does not drop it in the camp. The client asks whether to keep or destroy it.
The save lists an orb stack that came back into the bag as held until the next move of an item.

## Start at the Riverbank

Use the generated 1.0 data, a matching Bundles2 directory and the Node decoder. Set
`Game_POE2_CAMPAIGN_START=1` and `Game_POE2_BOSSES=1` for both servers before launching.
Leave `Game_POE2_START_AREA`, `Game_POE2_SPAWN` and `Game_POE2_ARRIVE` unset. Explicit test overrides take precedence.

Fresh characters start in G1_1 at the introduction room's first walkable default point.
Campaign login restores saved gems only, including after travel or removing the last gem.
Movement, dodge and the equipped weapon's attacks remain available. After MillerDefeated,
Renly offers one level 1 SkillGemUncutQuest1. Cutting it grants the chosen skill.
Characters.StartSkillGem and the uncut test grant apply only outside campaign mode.
Existing saved gems have no provenance and are preserved ([their rows](#characters-from-055)).

Upgrading a socketed skill requires a row for the exact base level of the uncut gem.
If that row is missing, both gems and the linked supports stay in place. Equipment
bonuses affect the active skill while the saved gem keeps its base level.
The client adds "+N to Level of all … Skills" to the level it shows itself, from the player's Stats component
and by the gem's GemTags (1.0.1: tooltip 0x142adb0bb, total 0x142921a50, global modifiers 0x142922820). A raised gem
shows the total and "+1 Level from Global Modifiers". Worn items' and passives' level stats therefore go out with the
sheet (`Poe2GemLevelStats`, keys from the GemTags client table), and the skill record counts them by the same tags.
The stats of corrupted gems (`corrupted_skill_gem_level_+`, `corrupted_spell_skill_gem_level_+`) are neither sent nor counted.
The campaign exit and town portal require MillerDefeated with bosses enabled. Rejoining
before the kill returns to the Riverbank. Characters with camp progress and no saved area retain camp entry.
Riverbank entry grants SamuelDyingWords for TheMiller stage 6 until the opening cinematic
is implemented.

The wounded man (TutorialNPCZombie) needs only `Game_POE2_QUEST_OBJECTS=1`. He is the one object of the
tile that entrance_intro.arm asks for with its `intro_feature` slot:
`Art/Models/Terrain/Woods/Tiles/MudStreambank/ZombieIntroFeature.tmd`, cell (7, 18), angle -1.77948, his back to
the tile's rock. That is 153 to 175 cells from the start and before TutorialBlocker1 on seeds 1 to 50.
His option calls the server's `StabSequence`, which the client files do not hold. Sent from their values
(`Poe2WoundedMan`): SamuelZombieAttackSeen sets his `active` and `disabled` to 1 in place, so his
`intro_01` and the attached zombie's play; the player is put at his locator `player` (0x1dd) and held 6 s in
IntroZombieStab, Animation row 797 (0x1fc). Meanwhile neither hits nor damage over time reach the player
(`InScene`): BuffDefinitions 6 `grace_period` ("You can't be damaged") and 7 `cutscene_grace_period` hold
base_cannot_be_damaged, but no file says which of them, if any, this scene has; his .ot only interrupts the player
and holds no monsters. Monsters still come and swing. Who enters later finds him dead and not targetable. Not seen live.
The hint "Talk to the wounded man" is a tutorial of its own (vtable 0x143660300), not FirstWeaponTutorial. It ends only
with the quest flag CompletedFirstNPCTutorial, which the client never reports with 0x23d. Without the flag the hint came
back after a resurrection. The server sets it with SamuelZombieAttackSeen, also at entry (`Poe2QuestTriggers.Implied`):
the two stand in the same 33 of 98 rows of CharacterStartQuestState. The official moment is not known.

A new character does not wear its starting weapon in the Riverbank: it falls at him 5.8 s into the scene
(`spike_dropped` of his `intro_01`, chosen: no file names the weapon's moment) and is picked up from the ground.
Evidence: the client's FirstWeaponTutorial runs only in G1_1 (0x1410fbeb0), has a step for a weapon on the
ground and is done at once when the weapon slot is filled. The server's own flag name FirstWeaponOwed remembers
it until the pickup. Who leaves first finds it by him again, or has it on entering any other area (our choice).
Characters that already hold their weapon, or any equipment without that flag, are unchanged.

**His words, and when the first quest comes** (official server, 28 Dec, 1.0.1; seen once): NPCTextAudio 12113 as the player comes
within 90 cells (his .ot's radius; heard at 87), 12115 in the scene, 12116 with a delay of 1300 ms at its end, each an `0x1f2`; the
weapon falls 5.6 s into the scene; `SamuelDyingWords`, which starts "Find Clearfell", comes 4.7 s after the last line. The server
sends them and waits with the flag (`Poe2WoundedMan`, `Game_POE2_WOUNDED_MAN_WORDS`); an area without him gives the flag at entry.
`WashedUp` came with her first step and `G1_1AudioStandUp` 2.0 s later (`Game_POE2_ARRIVAL_FLAGS`).

Still missing in the intro: the opening cinematic and the four barriers.

**The Drowned near him** are packs the server spreads over the Riverbank (`Poe2MonsterPacks.Place`; how many and where is
ours). They keep 60 cells from the arrival point and the exits and know nothing of him, 153 cells on. Over seeds 1 to 20
with 25 rolls each, 73 % of the levels have a monster within 105 cells of him, the nearest 6 cells away, and 58 % have
one before TutorialBlocker1. 105 cells is their MaxAgroRange (MonsterVarieties), so they come for the player who stands
unarmed at him. The game files do not say whether official monsters stand there. His room, entrance_intro.arm, places
none. The level graph gives the room of the arrival point `killzone=5` and master.tsi `DefaultKillZone 11`; the client
reads the second (0x142d9da90) and does not know the first, so neither its meaning nor its unit is in the client.
`killzone=N` stands on arrival points, exits, NPC places and boss rooms in many areas, often smaller than the area's
DefaultKillZone and 0 at a boss arena's entrance. That would fit a radius without monsters round such points, but
nothing proves it, and even in tiles of 23 cells 5 would not reach him.

**Recorded on the official server** (28 December 2026, one visit): 18 packs with 27 monsters, none in entrance_intro.arm. That comes from the room's own
file: a flag in the head of an .arm says whether random monsters may stand there. In 20 recorded levels 29 of 2412 pack monsters stood in rooms where it is 0,
where 299 would by their share of the ground. The server keeps packs out of such rooms (`Game_POE2_QUIET_ROOMS`). `killzone` is no such rule: packs stood
8 to 50 cells from points where it asks for 92 and 138. Why the Riverbank has 27 and not the table's 60 is not known (`Game_POE2_RIVERBANK_PACKS`).

`Game_POE2_INTRO_CLEAR=1` (`Poe2IntroClear`, **off by default, our choice, not sourced**) places no packs before
TutorialBlocker1 nor within 105 cells of him; the area's number of packs stays, they stand elsewhere. It waits for the
word of somebody who knows the official area.

**The barriers** (`Metadata/Terrain/Gallows/Act1/1_1/Objects/TutorialBlocker1` to `4`; not served, so the way is open
from the start). Room lines: 1 in entrance_intro.arm, 2 in tutorial1*.arm, 3 in tutorial2*.arm, 4 in the arena_*.arm
rooms by their "entrance" point. All four only extend TutorialBlockerBase.ot: TriggerableBlockage (start_blocked,
save_as_diff) and Transitionable, no quest flag and no opening condition; the client part only flashes the wall and
stops doing so once it is transitioned. The opener is server code that is not shipped. What the client shows:

- 2 is named only in FirstOffhandTutorial and 3 only in the two FirstSkillGemTutorials, each beside its chest (1 and 2).
  The text TutorialFirstOffhandOpenChestTutorial is "Open the Large Chest to continue.". That suggests, but does not
  prove, that the chest opens the barrier; it may also need the item to be picked up or equipped.
- 1 and 4 are not named in the client's code or in the extracted tables. The wounded man stands before 1, but no link
  to him or to the weapon was found (neither FirstWeaponTutorial nor the hint to talk to him names it). Open.
  It matters: on seed 2 two Porcupine Crabs (MonsterPacks G1-quillcrab, home (900,468)) came through the open way and
  killed an unarmed level 1 character at the wounded man from 33 cells, within their range of 40. With 1 shut there is
  no way on foot from there to him.

**The chests** (`Metadata/Chests/GallowsTutorialChest1`, `2`, "Large Chest"; served, `Poe2TutorialChests`). They are named points of the
tutorial1* and tutorial2* rooms and are in chests.json with drops 0. The contents come from the client's tutorials:

- 1: FirstOffhandTutorial (0x1410db390) runs only when Characters `StartingWeapon` (+0x254) is set and looks for an item
  of that base (0x14111f560): Marauder FourOneHandAxe1, Witch FourSceptre1, Ranger FourQuiver1, Duelist
  FourOneHandSword1, Shadow FourTrap1, Templar FourShieldStrInt1, Warrior FourShieldStr1, Huntress FourShieldDex1, Druid
  Talisman1. Sorceress, Mercenary and Monk have none; what the chest gives them is open, so they do not get this chest.
- 2: FirstSkillGemTutorial looks for the class's `StartSkillGem` (+0x68, 0x14111f2a0). The Marauder's
  and the Templar's are "[DNT-UNUSED]" gems (1.0 does not offer these classes); they do not get this chest. `LoginGemGrants`
  gives a campaign character no gem.
  Its hint "Press Q to use your new skill" (ClientStrings TutorialFirstSkillgemBound; the code's text numbers are the
  row + 1) is state 9 of the tutorial (+0x590, drawn by 0x1410eae90, build 27491293). No key and no message ends it:
  only the quest flag CompletedSkillGemTutorial (HASH32 0xd46b4b6f, 0x1410eacc0) does, or leaving the area. The server
  sets the flag at the first accepted use of a gem's skill (`FirstGemSkillUsed`). When the official server sets it is not
  known. A skill with a Ready Stance has two further texts (states 9 and 10); the second is not reached that way.
- Both have define_checkpoint_state "open". The server's opened chests last only as long as the area
  instance, so picking the item up sets a server-side name among the character's flags (TutorialChest1Taken, 2Taken).
  Without it the chest is closed again for a player who comes back; with it, it stands open. A character from before the
  chests has neither name and can still open both.

Tile files (.tmd) hold objects that no room line has (the wounded man was one, the glyphs of `Poe2TileNpcs` others). The
list for all campaign areas is in [poe2-tile-objects.md](poe2-tile-objects.md).

Without campaign mode the standard development login still enters camp directly.

On build 27491293, separate Auth and Gateway processes handled two logins each for a fresh
campaign character and a character with the Miller reward already claimed. The first retained
the introduction at the Riverbank. The second returned to camp with the reward flag intact.
Both retained the moved inventory stack. These checks used disposable saves and simulated input.

### Leaving and coming back

Exit to Character Selection sends C→S `0x173` (wire `0x185`) and leaves the connection to the server (`0x1425069c0`, kind 1).
Once everything is saved the Gateway answers with S→C `0x28` (wire `0x2d`: u8 route, u16 code, wstr text) and closes.
The client shows "Abnormal disconnect: " and a text for every end of a connection (`0x1411d3150`) but one with code
`0x2e3` and no text (`0x1411ce070`). A close without the message counts as code `0xf`, "An unexpected disconnection
occurred." This is read from the client's code. It has not been seen live, and no capture shows what the official server sends.

With campaign mode a login enters the area the character left, with the same seed. On the official servers
32 of 32 observed logins did so, nine of them outside towns and hideouts. The Gateway saves the area once the
client has loaded it (`set_last_area`), unless the server has no level for it or does not serve it (`Game_POE2_LATER_ACTS` or
`Game_POE2_ENDGAME` off): such an area has no way out, so the player goes to the camp at once. The character starts at the area's way in.
Items left on the ground lie there again as long as the instance lives (8 to 15 minutes after the last player left).
In an instance that has expired, they are gone and killed monsters are back. An open endgame map is saved with the Atlas, so a map entered again
after a Gateway restart has its waystone run, with its monsters back.
`Game_POE2_START_AREA` overrides all of it. Auth reads it to choose the area. Set it for the Gateway too when the area is not
served, or the Gateway sends the player to the camp.

What the servers remember of a character while they run goes by the character's id, not its name: the last instance of each
area (Auth), the open town portal, the Atlas and its open map, the items left on the ground and the vendors' stocks (Gateway). A
renamed character keeps all of it, and a new character with a deleted one's name starts without it. A new Atlas still takes
its layout from the name. The caravan's stop is saved with the character (`set_caravan_stop`), so a restart keeps it too. The
Merchant's tab earnings and Sales History are saved with the account.

A ticket that Auth does not resolve, also when asked a second time, starts no session: the Gateway closes the connection and
tells Auth that the character left. By the reading above the client then shows "An unexpected disconnection occurred."; not seen live.

New names follow BackendErrors row 21: letters and underscores. Characters with a digit or hyphen in their name keep it.

### The order of the entry, and the old connection

Recorded over 60 area changes on the official server (28 Dec, 1.0.1). Its enter area message `0x23` comes after the skills, the gold,
the waypoints and the objects near the arrival, not first; the server does so since (`InstanceSessionPoe2.Entering.cs`,
`Game_POE2_ENTER_AREA_LAST=0`: first again; "near" is 200 cells here, ours). The connection to the area left gets an `0x28` once the
new one stands (`Poe2OldConnections`, `Game_POE2_OLD_CONNECTION_END`). Seventeen kinds the official server sends at an entry are not
sent: 0x22, 0x43, 0x45, 0xc4, 0xc6, 0x14d, 0x130, 0x18b, 0x1a3, 0x233, 0x237, 0x271, 0x2d8, 0x31d, 0x320, 0x325 and 0x358 (the recorder's
numbers of 1.0.1). By their handlers they fill lists of players, maps and counters, and none is needed to enter; the recording kept
their kinds, not what was in them.

**Death.** Resurrect at Checkpoint loads the area again (one death recorded): `0x6c`, then the change of area to the same area, a new
connection, and the character stands at the checkpoint; no life, teleport or hide of the death screen before. The server does so
where the session has an instance of its own to return to (`ReloadAtCheckpoint`, `Game_POE2_DEATH_RELOADS=0`: on the spot, as in a map).

### Where a player arrives in an area

`Poe2Areas.Arrival` puts a player who comes by an exit at the point that the exit's own room names for it: `entranceK` for the
line's entrance K, else `entrance`. Without one it is the arrival marker by the exit, then walkable ground beside it. 326 of the 336 ways
out of the campaign's areas have such a point, and all of them are walkable. That the official server uses these points is inferred from
their names. In G2_3 the marker (855, 3925) is walkable but in a corridor below a high cliff, which hides the character from the camera;
at `entrance` (863, 3943) it is in full view (real client).

A checkpoint may stand 7 to 11 cells from any ground; a player revived there lands on the first ring with ground, up to 20 cells away.
`ArrivalCellsPoe2Tests` checks the arrivals of every campaign area on the real levels (`LE2_STAGE`; `LE2_ARRIVALS` writes the list).

### Riverbank to Clearfell Encampment

A gate transfer from G1_1 to G1_town uses the town room's walkable entrance1.
The town has no exit back to the Riverbank: in 31 visits recorded on the official server (27 and 28 Dec, 1.0.1) its exits were the
three gates only, and she arrived at (143, 369), beside entrance1. The lumbermill transition of the room is not served
(`Game_POE2_NO_WAY_TO_RIVERBANK=0` serves it). All three gates are served (`Game_POE2_ALL_TOWN_GATES`); she left by the north one (383, 398) both
times she came from the Riverbank. One arrives from Clearfell at the east gate (`Poe2Areas.MainExit`): ours, no such arrival was recorded.

An exit is created as the type its room places (`Game_POE2_EXITS_ANIMATE`): the official server names `AreaTransition_Animate`, 2 bytes longer than the
plain type (its StateMachine), and only that type's scripts light the exit's model up under the pointer. The record holds the creations' sizes,
not their bytes: 38 exits of Act 1 were compared. An arena's teleport is 2 bytes longer still: its label is
a ClientStrings row ("Arena") and not the area. Officially it is there from the start, ours comes when it opens: two 0x2f9 at the fight's end and start change components 3 and 7, but
what a shut one is created with is not known. `ExitTransition_Tomb` and `_Mausoleum`
(`Game_POE2_PORTAL_EXITS`) are there from the start too, hidden: 1 byte longer than the plain type (Transitionable, 1 closed, 2 open), opened
by 0x2f9 (component 8, state 2) 3.16 s after Draven's death and 3.50 s after Asinia's (once each).
A capture without this marker uses the waypoint arrival or the usual camp spawn.
RealWorldPoe2Tests walks from the post-Miller landing to RenlyIntro and checks
that no return transfer fires. Waypoint and portal travel retain their own rules.

## Run the Clearfell route

The [real-map test](../../tests/GameServer.Gateway.Tests/RealWorldPoe2Tests.cs) uses the staged tables and the
installed bundles. The commands assume the stage path above. If that path already exists, generate to a new one
or check the existing stage against the installation first:

```powershell
python -B scripts/re/poe2/install_data.py --verify artifacts/poe2-trial
```

It stops on an unfinished or partial stage, missing files, and on any Steam build other than 27643583, of the stage or of the installation.
If Steam's `appmanifest_2694490.acf` is not in the library, or describes another folder, it says that the builds were not
compared. The test applies the same rules before it plays a session. A private test that needs a file of `--later-acts`,
`--endgame` or `--client-tables` fails with the missing option's name when the stage was made without it, and one of the
items without `uniques.json` names the [script that writes it](#generate-the-echo-catalogue). Two do not: the
routes of `RealWorldPoe2Tests` that can do without the later acts leave them out, and `ServedModelsPoe2Tests` checks the
models in the files the stage has. All of them read their tables from the stage and none from `data/poe2`. Keep optional gameplay switches at their defaults.

```powershell
$env:Game_POE2_BUILD = '1.0.1'
$env:LE2_STAGE = (Resolve-Path 'artifacts/poe2-trial').Path
dotnet test tests/GameServer.Gateway.Tests -c Release --logger 'console;verbosity=detailed'
```

For a non-default Steam library, set `Game_POE2_BUNDLES` to the same `Bundles2` path used during staging.
With the stage enabled, all 33 PoE2 Gateway tests passed on build 27353744. On seed 1, the test spoke to Renly,
walked to Clearfell, defeated a level-two monster in five attacks, collected four gold manually and returned
to camp with 18 XP. The simulated character finished the fight with 86 of 100 life. The monster filter
of that build skipped the Rotten Wolf variant with a Preload component, which left 99 monsters of 133 pack members. A Preload or a
ControlZone no longer needs `Game_POE2_BOSSES=1` (MonsterPacksPoe2Tests). The nearest monster is now one of a pack of three Rotten Wolves,
which kill the character of 100 life; the route gives it 1000.

`RealWorldPoe2TestsPacks` makes monsters of the same pack members with the scripted bosses off and on (build 27491293,
area seed 1, pack seed 100). Before a Preload was accepted without `Game_POE2_BOSSES=1`, every member with one was skipped
in the off column, and nothing else was. Now both runs serve every member; the counts are of the test with all additional members
of a pack (`Game_POE2_PACK_EXTRAS=all`).

| Area | Members | Off, before | On | Packs short / empty | Varieties with a Preload (index of Preload, StateMachine, Transitionable) |
|---|---|---|---|---|---|
| G1_2 | 134 | 100 | 134 | 12 / 12 of 40 | RottenWolf1_ (12, none, none) |
| G1_6 | 181 | 168 | 181 | 3 / 0 of 26 | FungalWolf1_ (12, none, none) |
| G1_12 | 224 | 192 | 224 | 12 / 0 of 29 | PictMaleAxe (14, 12, 13), PictMaleAxeShield and PictMaleAxeAxe (13, none, 12), PictMaleAxeDagger (12, none, 13) |
| G1_13_1 | 278 | 202 | 278 | 17 / 0 of 40 | InfectedMercenaryCrossbow (14, 12, 13) |
| G1_13_2 | 154 | 142 | 154 | 10 / 1 of 40 | InfectedMercenaryCrossbowIncin (14, 12, 13) |
| G1_14 | 184 | 171 | 184 | 5 / 0 of 40 | InfectedMercenaryCrossbow (14, 12, 13) |

The other Act 1 areas with packs have no such variety. The index was read in the live 1.0 client from a boss (the
Devourer), not from a pack monster.

A second route in the same file goes from camp through Clearfell to the Grelwood (G1_4) and back, with wild areas from seeds
1, 2 and 1234567890. It checks the exits against the level graph, the way to every NPC and waypoint except wall notices, the talk with Una at
the Tree of Souls, and the layout, items, gold and experience on the way back after another seed was generated. Only one
Clearfell monster is placed. A failure names the area and seed. [Some other seeds](re/011-level-generation.md#seeds-that-stop-the-generator) cannot be generated yet.

These are server checks. Separate live checks on Steam build 27491293 covered login, the character list,
Clearfell Encampment, movement and sword combat. Quest progression past Renly still needs live verification.

### Live Clearfell route

Played on 2026-12-28 with the frozen Steam client, [build 27643583](../ClientBuild.md), against `main` at `1b5ccd15`:
seed 1, default switches, no mods, loopback, a server and save of their own. RouteOne is a new level 1 Duelist. RouteFull
is another, whose save got 60 full stacks of 40 Scrolls of Wisdom. The account's first stash tab got 7 Orbs of Transmutation.

| Step | Client | Save |
|---|---|---|
| RouteOne: Renly | dialogue, reward taken | the reward's flags and its uncut gem |
| Walks past the camp's exit for 14 seconds, 1.4 cells away at the nearest | stays in the camp | unchanged |
| Camp to Clearfell, by a click | arrives at (1004, 506) every time | unchanged |
| Nine kills with the starting sword, two drops picked up | Felled Greatclub, Broadhead Quiver | both, 156 experience, 0 gold: none dropped |
| Clearfell to camp, by a click | arrives at (440, 287) every time | the same items and experience |
| Exit to character selection holding the 7 orbs from the stash, bag with room | the 7 orbs are in the bag, the stash is empty | 7, once |
| The orbs back in the stash, Clearfell again, one pile of 3 gold | goes in by itself, without a click | 3 gold |
| Back to camp, then a reconnect | 3 gold, both items, 7 orbs in the stash | the same, 408 experience |
| RouteFull: the same exit with 60 full cells | the 7 orbs stay on the cursor | 7 held, 2400 scrolls, stash empty |
| Orbs back in the stash, reconnect | 7 in the stash, bag full | 7, once; 2400 scrolls |
| Walks past Clearfell's exit for 8 seconds, 3 cells away at the nearest, then clicks it with the full bag | stays, then arrives in the camp | unchanged |

The tile hashes of client and server agree in both areas (892597717 and 13315637). RouteOne died twice in Clearfell
and came back at the checkpoint. Nothing was lost, doubled or blocked, and neither server wrote an error. A click on the ground
with the orbs held asks whether to keep or destroy them, as before. Not repeated here: crossing an exit with a stack held.

The first record is of 2026-12-24, on build 27491293 against `d48fa20f`, with a Witch. Exits were still taken by walking
into them and gold by a click. It had the same results, and also crossed both exits with the orbs held and the bag full.

**Contagion crash on `d48fa20f`.** On that revision the generated buff table lacked the 1.0 list lengths.
The client closed within four seconds on both attempts when the server sent debuff row 497 with an empty list.
With the measured lengths from [CLIENT-02](https://ehco.github.io/ExileX2/#CLIENT-02), the server withheld
the incomplete message. The same cast killed its targets and the client kept running. The first record used Chaos Bolt.
Regenerate the buff table when upgrading to v1.0.5.

### Ogham Manor stairs (WORLD-05)

`InAreaStairsPoe2Tests.Each_manor_stair_lands_once_and_rearms_after_walking_away` drives two
synthetic stair pairs in both directions. Each run walks onto the trigger, sends a ground move,
blocks the destination cell, or redirects a pending chest interaction with a ground move.
The test ticks for 2.5 seconds per leg, checks the arrival and stays in the same session.
It then moves 14 cells away and approaches the landing again to take the stairs back.

Each stair leads to its telepad point beside the partner. On the seed 1 G1_15 floor of 1.0.1
(tile hash 3278178045):

| Stair | Landing |
|---|---|
| S1 (1664,494) | (582,345) |
| S2 (572,343) | (1682,494) |
| S3 (390,1305) | (549,2544) |
| S4 (551,2553) | (392,1282) |

The [seed-1 replay](../../tests/GameServer.Gateway.Tests/RealWorldPoe2TestsStairs.cs) on Steam build
27643583 compares walking with a simulated object interaction on every generated stair.
After each arrival the character walked 14 cells away and used the partner to return in
the same session. All eight round trips produced exactly two transitions and ended at
the original stair. Server-side object clicks now path to the exit trigger by entity ID.
The offline tests also cover stale cursor coordinates, a cancelled chest interaction and a landing
with no walkable cell within the search radius. In that last case the player stays on the source floor.

The graphical client was then checked on the same seed-1 floor (client 1.0.0c, build 27491293, closed
network, disposable account). A click on a stair's label is an ordinary interaction: C→S `01B7` with
skill `0x2000C266`, the stair's entity ID and its cell. The client does not move itself and waits for
the server's walk and position set.

- Each of the four stairs was taken by click and, under the rule of that time, by the held move key. Every
  action gave one `0x1dd` to the partner's own cell, where that version put the player, without an area change or an automatic return. After walking away the
  partner led back in the same session.
- With (551,2553) made unwalkable in a test-only server build, the click landed on (551,2552).
- A click on a checkpoint, followed by a click on the stair during that walk, took the stair once.
  Passing the checkpoint lit it, but its map did not open.
- While the move key stays down through a stair, the client sends new move orders from the landing and
  the player walks on. That is new input, not a second arrival.

The same holds for the player's own actions: behind a leap, a dash, a charge, a warp or a channel let go early the client walks on in the direction
held, without a new `0x63`, and so does the server (`Game_POE2_HELD_WALK_GOES_ON`; tested on the server only).

The first live click exposed a fault: the server ended its own walk but never told the client. The client
keeps its stored direction through `0x1dd`, so the character walked off the landing into the stairwell
while the server had it standing still. `EndActionsForTeleport` now returns a `0x64` stop at the old cell,
which stairs and checkpoint travel send before the `0x1dd` when the player is walking. A lift ride arrives
standing and needs none. With the stop, the picture and the server's cell agreed after every arrival.
Checkpoint travel was seen live only from a standstill; travel during a walk is covered by
`CheckpointTravelPoe2Tests`.

**Live on 1.0.1** (Steam build 27643583, server `1b5ccd15`, 2026-12-28, loopback only, disposable character,
seed 1, no monsters). The results come from the server's log and the client's message log.

- Nine clicks were followed to an arrival: S1 three times, S2, S3 and S4 twice each. Every one gave one `0x1dd`
  to the landing above in the same instance, and no second transfer in the next five seconds. Both directions of
  both pairs were taken again after walking away.
- Seven began out of reach. The `0x64` stop went out before the `0x1dd`, and the server had the player standing
  on the landing. The two clicks in reach (8 and 17 cells) sent no stop.
- Walking over a stair took nothing: S1, S2 and S3 at least twice each, S4 once.
- S1 clicked 0.42 s after a checkpoint: one arrival, and the checkpoint's map did not open. The checkpoint
  clicked 0.56 s after S1: no transfer, and the map opened.
- With (1682,494) closed to the player, S2 landed once on (1681,494). The aid was a quest blocker in the private
  data that the client is not told of, so this shows the server's choice of cell only.
- Two clicks on S1 had no arrival, because the client sent a press of the move button on open ground 0.07 s and
  0.59 s after them. The server followed the later order. Why the first came so soon is not known.

**The player's own ice on the landing.** In a server replay with a simulated player, a stair did nothing while a
crystal of the player's Frost Wall stood on its landing cell. The server lets the player walk through that ice,
but the last check before the arrival counted it. It no longer does, and the player arrives on the usual cell.
`InAreaStairClicksPoe2Tests` covers this and a walk order that follows a click. Not seen in a client: whether it
lets the player walk out of a crystal.

## Waystone recovery

The [first waystone replay](poe2-first-waystone.md) checks the hub unlock, Crypt objective,
portal count and SQLite reload with a staged character.

With the optional endgame enabled, `/atlas run <node>` prepares the layout and monsters before spending the waystone.
If generation fails or the entrance cannot reach every required target, the player stays in the hub with the waystone
and any earlier portals intact. Retry the command for a fresh seed. A successful run reuses the checked layout and
monsters on re-entry. The [server tests](../../tests/GameServer.Core.Tests/EndgamePoe2Tests.cs) use synthetic encounters
and check four-direction walk-grid connectivity. One map was [walked and completed in the client](poe2-first-waystone.md#graphical-client-run).
Other layouts still need live verification.

If a map boss marker is blocked, preparation can place that boss one cell north, south, east or west on open
ground. The entrance must still reach the resulting position. A valid marker stays in place. This adjustment
leaves campaign placements and the underlying terrain unchanged.

After preparation, the Gateway waits for Auth to confirm the inventory write before publishing the new map.
A rejected save leaves the previous run intact. If the reply was lost, reconnect to check the stored inventory.
The Gateway cannot tell whether Auth committed the debit in that case and does not retry it. Open maps live
in memory, so the debit and map creation cannot survive every process failure as a single transaction.

If a new map replaces a pending transfer, the Gateway releases the discarded destination with its own ticket.
The test uses the Auth instance registry to verify that the abandoned instance is empty and can expire.

Generated hub exits and the World panel pin require endgame travel to be enabled for the session
and use the same access check as `/atlas hub`. A saved waypoint alone cannot unlock the hub.
`EndgamePoe2Tests` covers loaded quest flags, stale waypoints and the development override.
It also closes and reopens a temporary SQLite database after a synthetic dialogue. Fresh sessions
can use both routes only if the dialogue finished and its quest flag was saved.
When testing hub access, check the earned flag before the first hub entry with the override off.
Entering the hub can itself add flags that allow return visits. Check access again after reconnecting.

## Before a playable release

1. Repeat the [live Clearfell route](#live-clearfell-route), with camp exits in both directions and a reconnect, after a
   change to travel, items or saves. Last done on [build 27643583](../ClientBuild.md) on 2026-12-28.
2. Verify message boundaries marked as estimates in `Poe2WireIds`. The variable message for scripted
   events and links between quest objects goes out on 1.0 too (code `0x2fe`, wire `0x322`: read from build 27491293, not
   seen live). The fallen Hooded One and his controller are linked by default whenever the player enters their area. A live
   check of 2026-12-24 saw his sequence work [without that link](poe2-npcs.md#the-release-on-the-10-client); with it a live check
   is still to do. If entering the Grelwood fails, compare with `Game_POE2_MENTOR_CONTROLLER=0`.
   Recheck the measured buff list lengths on each new client build before enabling additional effects.
3. Check world generation with repeated seeds, NPC placement, objectives and save recovery in a second area.
   Compare with the older regression fixtures when they are available. Keep old saves backed up.
4. Publish a compatibility claim only for builds with recorded live results.

## Optional Windows Waypoint profile

This section applies to deployments that already have the external Waypoint launcher
and a server batch file. A source checkout includes only the adapter. The build and
server tests above run independently of this launcher.

The Windows deployment uses Waypoint/Waypoint.exe with a sibling poe2.profile marker.
Its server root is the parent of that folder. Build Waypoint/Waypoint.slnx in Release
and publish Waypoint/src/Waypoint for win-x64. Keep scripts/dev/live.ps1 and the existing
启动服务端.bat at the server root in their respective paths. The adapter reads literal
Game_ settings from the batch file, fixes loopback ports 21265 and 6112 and starts only
Auth and Gateway. Stop after disconnecting. It signals only processes from this root.
Use the original console controls if you started with the batch file.

Run Waypoint.exe --check to exercise the profile and temporary settings round trip.
Use scripts/dev/live.ps1 -Action Check for server prerequisites without launching anything.
