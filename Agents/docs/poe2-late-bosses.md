# Late bosses: from record to place

What the server does with the bosses of Act 4, the interludes, the trials and the pinnacle arenas. Traced on Steam build
27491293 with a private stage, generated levels and a private `bosses-late.json`. Nothing here was seen in a live client.

A late boss needs four things, each of which can fail alone:

1. **An area the Gateway serves.** `Game_POE2_LATER_ACTS=1` serves the `G4_`, `G6_` and `G3_10` areas,
   `Game_POE2_ENDGAME=1` the arenas in `EndgameMaps`. `Sanctum_1` to `Sanctum_4`
   are served by neither.
2. **A place.** With `Game_POE2_BOSSES=1` the Gateway takes the room points named exactly `mapboss`, then the
   `BossRoomMinimapIcon` objects. Without one it logs `no spot for …: not placed`.
3. **A variety it can write.** The boss must be in `monster-varieties.json` with components the server writes.
4. **A script.** `RegisterLate` makes one from `bosses-late.json`, keeps a script that is already registered and skips a record
   without a move to pick. Such a boss, and without that file every boss with no script of its own, plays the moves of `bosses.json` in one phase.

## Samples

Seed 1. "Usable move" is the first of the first phase.

| Area | Boss Id (under `Metadata/Monsters/`) | Script, moves per phase | Usable move | Without `bosses-late.json` | Placement | Result |
|---|---|---|---|---|---|---|
| `G4_7` (Act 4) | `Bird2/MutantBird2NOUltimatum` | late: 19, 20, 23 | `EAAMutantBirdVomitPeck` | 29 moves | `mapboss` | created |
| `G4_4_2` (Act 4) | `YamaBoss/YamaBoss` | late: 6, 9, 12, 14 | `MeleeAtAnimationSpeedChaos` | 18 moves | `mapboss` | **not created**: its components include `InteractionAction`, `NPC` and `MinimapIcon` |
| `G6_2` (interlude) | `Asala/AsalaDreamBoss` | late: 16 | `MAASAsalaSwordCombo` | 29 moves | `mapboss` | created |
| `G3_10` (trial) | `Ultimatum/ChimeraUltimatumBoss__` | late: 12 | `GAChimeraBossGroundslam` | 24 moves | **none**: the room's point is `mapboss4` | not placed, like the area's other three bosses |
| `MapUberBoss_Monolith` (pinnacle) | `AtlasBosses/DemonClawBoss/DemonClawBoss` | late: 12, 22 | `MPSDemonClawBossFireball` | 49 moves | `mapboss` | **not created**: no variety record |

Of the other bosses, `SirenMonster/SirenBoss` (`G4_3_2`) and `RitualWendigo/RitualWendigoBoss` (`MapUberBoss_Ritual`) also have
components the server does not write. "Created" means that the server can build the monster object, not that the fight was played.

## Missing records

- By default the generator leaves out `bosses-late.json`. Use `install_data.py --late-bosses` to stage the late scripts.
- `monster_varieties.py` leaves out the bosses of map areas (`boss_varieties`). The pinnacle arenas are map areas, so 25 of
  their 28 bosses have no variety, and `POE2_LATER_ACTS=1` does not add them.

## Fallback

Of 409 late records 396 get a script and 13 have no move to pick. Only one of the 13 has an
area: the Core of the Blight, in two maps. The fallback plays every skill `bosses.json` counts as a move, so it has more moves than the
late script, and no phases or adds.

## Missing room points

These areas have a boss point under another name and no icon, so nothing is placed (seed 1):

| Point | Areas |
|---|---|
| `mapboss1` | `MapMothersoul_Female`, `MapMothersoul_Male` and their `_Quest` areas, `MapUberBoss_IronCitadel`, `MapUberBoss_IronCitadel_Quest`, `RitualLeagueBoss` |
| `mapboss1`, `mapboss2` | `ChayulaLeague_TowerBoss`, `MapUberBoss_StoneCitadel`, `MapUberBoss_StoneCitadel_Quest` |
| `mapboss4` | `G3_10` |
| `mapbossWG`, `mapboss1WG` | `ExpeditionSubArea_OlrothBoss`, `ExpeditionLeagueBoss`; `MapUberBoss_JadeCitadel` |
| `force:mapboss` | `ExpeditionSubArea_MedvedBoss` |

`G4_11_2` (`mapbossWG`), `G4_3_2` and `G6_3` (`force:mapboss`) place their boss at the icon. `G4_11_2` has one place for three
listed bosses, the stages of one fight. What the suffixes, the numbers and `force:` mean is not known, so the server does not
use these points yet. Some seeds of some areas cannot be generated at all
([level generation](re/011-level-generation.md#seeds-that-stop-the-generator)).

## The walk to the bosses of Acts 4 and 5

`RealWorldPoe2TestsLateBosses.A_melee_character_can_walk_up_to_the_boss`, client build 27643583, generated levels of seeds 1 and 2.
Steps are counted up, down, left and right on the walk map, from the arrival or from the end of the area's last door, to where the
two bodies touch: the boss's targeting size + 1 + the player's 4 cells, the least any melee attack reaches. The test asks for the
place of the boss alone. It does not ask whether the server can build it or open the doors and force fields on the way.

| Area | Boss | Reach | Steps, seed 1 | Steps, seed 2 |
|---|---|---|---|---|
| `G4_1_1` | The Blind Beast (`ArenaBeastBoss`) | 16 | 2330 | 2748 |
| `G4_1_2` | Krutog, Lord of Kin (`GoblinGiantBoss`) | 10 | 3756 | 3109 |
| `G4_2_2` | Captain Hartlin (`CaptainRothBoss`) | 10 | 4551 | 3573 |
| `G4_3_1` | Great White One (`GreatWhiteOne`) | 15 | 2481 | 2403 |
| `G4_4_2` | Yama The White (`YamaBoss`) | 10 | 3979 | 3951 |
| `G4_5_2` | The Prisoner (`PrisonerBoss`) | 10 | 4983 | 4695 |
| `G4_7` | Scourge of the Skies (`MutantBird2NOUltimatum`) | 11 | 8361 | 6365 |
| `G4_8b` | Torvian, Hand of the Saviour (`TwilightOrderGuardBoss`) | 9 | 5357 | 5621 |
| `G4_10` | Benedictus, First Herald of Utopia (`TwilightOrderOverlord`) | 11 | 3619 | 3995 |
| `G4_11_2` | Tavakai, the Chieftain (`KaruiCaptainBoss`) | 9 | 3775 | 4569 |
| `G5_1` | Odyg, the Watch Sergeant (`HarbourGuardBoss`) | 13 | 4589 | 4443 |
| `G5_2` | Ursea, Matron of the Slumborn (`MidwifeBoss`) | 11 | 3786 | 3772 |
| `G5_3_1` | The Vermin Lord (`RatKing`) | 35 | 3959 | 4033 |
| `G5_3_2` | Ice Wendigo (`IceWendigo`) | 9 | 2347 | 1513 |
| `G5_4` | Armando, the Showman (`DwarvenPipeBoss`) | 12 | 2748 | 2350 |
| `G5_5` | The Profane Colossus (`FountainStatueBoss`) | 23 | 2485 | 2485 |
| `G5_6` | Thrax, Cyclops of Trarthus (`CyclopsBoss_`) | 14 | 5049 | 5071 |
| `G5_7` | Phanos, Last Disciple of Auria (`FallenGodMiniboss_`) | 11 | 2119 | 2184 |
| `G5_8_2` | Heart of the Blight (`PrimordialBlightedCore`) | 13 | 3511 | 3469 |
| `G5_11` | Siro, the Tortured Beast (`GemlingBoss`) | 17 | 530 | 530 |
| `G5_13` | Paulius, Protector of the Nine (`EssiePaulius_Paulius`) | 11 | 92 (door) | 92 (door) |
| `G5_14` | Nero, Pontifex of Utopia (`TwilightOrderHighPriestBoss`) | 10 | 2793 | 2795 |
| `G5_15` | Magnus, Gavel of the Saviour (`TwilightOrderTenderizer`) | 13 | 6877 | 7389 |
| `G5_16` | Lumerius, the Saviour (`LumeriusBoss`) | 11 | 7335 | 7265 |

The door in `G5_13` opens with `Act5CradleFoundCeremony`. The Heart of the Blight's own cell is not open ground; the cells around it are.

Nobody can walk up to these on entering. The test lists each with its reason and fails if one of them changes:

| Area | Boss | Why |
|---|---|---|
| `G4_11_2` | Tavakai's `KaruiCaptainBoss_2` and `KaruiCaptainBoss_3` | not placed: later forms of the fight, which come where the first stood |
| `G5_8_2` | Blighted Revulsion (`PrimordialBlightBoss`) | not placed: the second form of the Heart of the Blight's fight |
| `G4_3_2` | Diamora (`SirenBoss`) | **placed out of reach (open)**: `bossman_new.arm` puts her in the middle of a pool closed to walking. The nearest ground is 42 cells away and her reach is 12. No client file found opens the pool or brings her ashore |
| `G5_8_1` | Caelus (`ImperialGraveyardKnight`) | **not placed (open)**: no room of the level names a place for him. `boss_yard.arm` has no `mapboss` point and no `BossRoomMinimapIcon` |

## Repeat the check

`BossesLateScriptsPoe2Tests` needs no private data. For the samples, follow the
[private data guide](poe2-1.0.md#generate-a-private-trial-dataset) and include `--late-bosses`
when generating a fresh stage. The generator verifies `data/poe2/bosses-late.json` and records
it in the stage manifest. Set `LE2_STAGE` to that folder before running the Gateway tests.
Without this file, the placement tests still run and the script cases skip.
