# PoE2: objects that only the tiles place

A tile's .tmd file can name objects that no room line (.arm) has. A walk-map capture records room lines only, so a type
found only here is missing on the server unless it is added by name. The client creates the `no_serialise` and
`client_only` types itself; the types below are the server's to send. Made from build 27491293 with
`scripts/re/levelgen` (`poe2 tileobjects act1 --seeds 3`, `poe2 tileobjects later --seeds 1`): another seed can place
further types, since a tile set holds more tiles than one level uses.

Served today: the relic altar (MedallionUI), the shrine (KinarhaActivator), the wounded man, Leitis (ExecutionerFemaleNPC) and the three TreeOfSoulsNailStakes (`Poe2QuestTileTypes`),
the glyphs and other NPC types that are in server-objects.json (`Poe2TileNpcs`; GargoyleGlyph with them), the chests, the secret doors of G1_8 with their switches (`Poe2SwitchDoors`, below) and the way out of the Crowbell's last arena (BossRootDoor of G1_11, `Poe2CrowbellArena`:
[his fight](poe2-act1-bosses.md) shuts it), the medallions under the bosses of G1_8 and G1_9, and the monsters of three kinds of spawner (`Poe2RoomSpawners`, below). The rest falls into these groups:

- **Chests** (`Metadata/Chests/...`, T2_WeaponDrop, LandmarkSwordChest): served since 2026-12-24 (`Poe2TileChests`),
  with the model the client holds for the record ([poe2-npcs.md](poe2-npcs.md), "Where the client gets the model").
- **Doors, gates and barriers** (TriggerableBlockage): each needs its opening condition first. One that never opens
  blocks the level.
- **Parts of a boss fight or an event** (NormalMedallion, StoneCircle, BeastCage, MudGolemWallAnimated, RoofTarget,
  ArenaCrystal ...): need that fight's script.
- **Switches and quest objects** (KnightGraveSword, TitanValley_Switch, WaterGoddess ...): need the action behind the click.
- **Spawners** (MudGolemSpawnerBase, ExplodingPigSpawner, SmallScarabSpawner, TombWallSpawner ...): the object itself is
  server_only, nothing to draw. The monster it brings is the server's to send ("Monster spawners", below).
- **Markers** (TargetMarker1 ...): server-side only, nothing to draw.
- The TombWallCoffins of G1_9 stayed shut on the official server (28 Dec 2026, 1.0.1), the nearest at 38 cells: how near one opens is not known, so they are not built.

## Monster spawners

Which monster a spawner brings is in the client's `Data/Balance/TableMonsterSpawners` (321 rows, build 27643583; `python
scripts/re/poe2/dat.py TableMonsterSpawners`): the spawner's type, an area level, the MonsterVarieties rows, two scripts for the monster, and
columns without a name. It holds for the one spawner recorded on the official server: rows 93 to 97 name the Mud Burrow's
MudGolemWetEncased1 and, for each of the five spawner types, the stance that was recorded.

| Spawner | Area | Row | Monster | How it comes out | On the server |
|---|---|---|---|---|---|
| `1_3/…/MudGolemSpawnerBase…` | G1_3 | 93 to 97 | MudGolemWetEncased1 (Mud Simulacrum), 1 | `ChangeToStance1` out of its own stance | waits frozen, in sight |
| `1_13/Objects/ExplodingPigSpawner` | G1_13_2 | 114 | KaruiBoar/ExplosivePigOnFire (Volatile Boar), 1 | `DoAction( WalkEmergeExplodingPig )`: skill 8915, cast time 0.8 s, `walk_emerge_distance` 450 | kept back until she is near (`Poe2RoomSpawners.Pigs`) |
| `2_4/Objects/SmallScarabSpawner` | G2_4_1, G2_4_2, G2_4_3 | 23 | EtchedBeetles/SmallEtchedBeetleArmoured (Adorned Beetle), 2 | `DoAction( Emerge )`: `emerge_01`, 0.83 s | created as it comes out, the second after the first |
| `1_9/Objects/TombWallSpawner` | G1_9 | none | not known | not known | not served |

- **From the client's files:** the monster, the action, and that neither the boar nor the beetle has a state that hides it (no
  Transitionable, no hiding shared state). So they are not in the world until they come out.
- **Inferred from the unnamed columns' values over all rows:** how many (`_33` and `_34`, 1 for the golems and the boar, 2 for the scarabs),
  0.75 s before the first scarab (`_3`) and 0.25 to 1.25 s before the next (`_6`, `_7`).
- **Recorded once (official server, 2026-12-28, 1.0.1):** a boar came as she was 69 cells from its spawner; five spawners that she passed at 124 cells or
  more brought none. The server takes 70. It ran at her 0.82 s after it came, as the walk's 0.8 s say.
- **Inferred from the golems:** that the scarabs come out once she is within 30 cells. No column gives a distance.
- **Its way, recorded once too** (`InstanceSessionPoe2.BurningPigs.cs`, `Game_POE2_PIG_RECORDED`): created in its walk-in, from 0.81 s on ordered at her
  every 0.2 s (MoveForced, no charge skill), its burst at 1.40 s. The burst did not end it: it was still alive 1.19 s later, and she killed it then.
- **Read in the client (1.0.1, 0x141c78a00 and its slots):** a WalkEmerge action plays Run for its cast time and never changes its user's cell: the distance is only
  drawn. That it is drawn from behind the spawner up to it, and not away from it, is inferred: the boars' spawners stand in the houses'
  doorways, with closed ground behind them.
- A monster comes out at the spawner's cell, or at the nearest open one. In the levels of G2_4_1 checked (seeds 1 to 3) four of the eight scarab spawners stand in
  closed ground 40 cells or more from any open cell, so they are never woken.
- Generated levels (seeds 1 to 3): G1_13_2 33, 25 and 28 spawners, G2_4_1 8 each, G2_4_2 300, 281 and 348, G2_4_3 64, 85 and 52.
- They need `monster-varieties.json`, `monster-skills.json` and `animation-clips.json` written with the boar and the beetle, and `Game_POE2_MONSTER_SKILLS=1` for
  the boar's walk. `Game_POE2_BURNING_PIGS=0` leaves the boars out, `Game_POE2_ROOM_SPAWNERS=0` the others.

**The Tomb of the Consort's TombWallSpawner names no monster.** Searched on build 27643583: TableMonsterSpawners and every other table of
`Data/Balance` (the path as a string and the .ot's name in 3,497 files), and all 12,772 .ot and .act types. Found: its own .ot (extends
"nothing", server_only, object_size 0) and `TombWallCoffin.ot` (server_only, an InteractionAction, a Transitionable whose `on_transition` plays
its animation, the display text TombCoffinAmbush = "Coffin"). In seeds 1 to 3 of G1_9 there are 22, 8 and 20 spawners and as many
TombWallCoffins 7 to 9 cells behind them in the wall. That a click on a coffin starts the ambush fits both, but which monster comes is
only on the official server: a recording of one opened coffin there would tell. No monster is guessed.

### The prison's spawners (G4_5_1)

The Abandoned Prison's tiles place five spawner types, the four `PrisonSpawner…` and `TortureSpawnerGround`. All are server_only and not served. "(inf.)" marks
an inferred cell; the rest is read from the client's files or measured in the generated levels of seeds 1 to 3 (build 27643583).

| Type | Seeds 1, 2, 3 | Room | Monster (row) | How it comes out | Its door | Trigger |
|---|---|---|---|---|---|---|
| `PrisonSpawnerGround` | 30, 22, 18 | `chattersaw_01` 9 a level; the boss room 2; `4open_mid_01`, `_02` and cell-block rooms | one of PrisonSkeletonUnarmed, …OneHandSword, …OneHandSwordShield (Risen Rattler), PrisonZombieUnarmed_, …OneHandAxe (Eternal Prisoner) (54); 1 to 3 (inf.) | `DoAction( WalkEmerge )`, turned and moved aside a little at random | a `PrisonDoorClosed` 8 to 17 cells behind it (inf.) | not in the client; she comes near (inf.) |
| `PrisonSpawnerUpper` | 13, 14, 8 | `chattersaw_01` 6 a level; the boss room 2; `4open_mid_01`, `_02` | PrisonZombieUnarmed_ or …OneHandAxe (Eternal Prisoner) (55); 1 to 3 (inf.) | `DoAction( Emerge2 )`: `emerge_prison_unarmed_01`, 5.53 s | a `PrisonTallWallDoorClosed_0` 24 cells behind it, 315 units over the ground (inf.) | not in the client; with the ground spawner beside it (inf.) |
| `PrisonSpawnerProwler` | 4, 2, 2 | `chattersaw_01` 2 a level; `4open_mid_01` | SkeletonProwler_ (Prowling Skeleton) (56); 1 (inf.) | `DoAction( Emerge2 )`: `emerge_prison_01`, 2.33 s | none: the nearest is 21 cells off or more, and another spawner's (inf.) | not in the client; she comes near (inf.) |
| `PrisonSpawnerProx` | 79, 60, 66 | most rooms: `prison_gate_01`, the `2open` to `6open` ones; never `chattersaw_01` or the boss room | no row of its own; it preloads `PrisonSpawnerProx01` and `02` and becomes one of them (inf.): PrisonZombieProxEmerge_ (Eternal Prisoner) (238), 1 (inf.), or PrisonSkeletonUnarmed (Risen Rattler) (239), 1 or 2 (inf.) | 01: waits with NoAI; `ChangeToStance2` out of stance 3, `prison_idle_01` to `prison_emerge_02` (inf.). 02: `DoAction( WalkEmerge )` | a `PrisonDoorProx` 9 cells behind it, one each (inf.) | not in the client; she comes near, after both names (inf.) |
| `TortureSpawnerGround` | 5, 7, 7 | the boss room only (`boss_01`, `boss_02`) | row 54's five (236); 4 (inf.), the first after 1.5 s (inf.) | as `PrisonSpawnerGround` | a `PrisonDoorClosed` 16 cells behind it, a `PrisonTallWallDoorClosed_0` 28 behind (inf.) | the room's `TortureLever`, by its `TortureEncounterController` (inf.) |

- **Sources:** monster and script from `TableMonsterSpawners`; states, blockage and preloads from the types' `.ot`; clips from the monsters' `.act`;
  numbers, rooms and doors from the generated levels (`PrisonSpawnersPoe2Tests` holds the numbers and the doors). Rows 236 and 237 are the torture
  room's, not the prison spawners'. No level places 237, `TortureSpawnerUpper`: `TortureSpawnerGround` preloads it, and has a tall door over its own
  as the upper spawners do. Its row names row 55's two monsters.
- **Which door is whose** is inferred from their places. In all three seeds each spawner but the prowlers' faces straight away from its door, at the same distance for its
  tile, and no two of a type share one. Upper and ground spawners stand in pairs, 4 cells apart, before the same ground door. That door is
  one of two models: `DoorF` 8 cells straight behind, `DoorG` 9 to 10 behind and 13 to 14 aside.
- **What the doors do:** `PrisonDoorClosed` has a TriggerableBlockage with `start_blocked = true`; `PrisonDoorProx` and the tall ones have none, so they block
  nothing by themselves. All are Transitionable: the clip stands at its start until the transition plays it. That the spawner's script sends it is inferred.
  All stand on closed ground, so none opens a way for the player. Two `PrisonDoorClosed` and two `PrisonTallWallDoorClosed_270` a level have no spawner within reach.
- **WalkEmerge** is `PrisonSkeletonWalkEmerge` (skill 8850, 1.77 s) or `PrisonZombieWalkEmerge` (8849, 2.57 s), both `walk_emerge_distance` 195, 18 cells: the walk is
  drawn from behind the door. The scripts also set the monster's shared state `emerge` to 1 and give it the buff `hidden_monster`, with no end.
- **`PrisonSpawnerProx02` is seen:** it has a prisoner's body, stands in `prison_idle_01`, and its state `active` 1 plays `prison_emerge_01` and leaves the body on the floor.
- **The area's packs bring the same monsters:** the skeletons are G4-necromancerskeletons and …-landmark (MonsterPacks 399, 400), the prisoners
  G4-necromancerzombies (403), the prowler G4-skeletonprowlers (404). PrisonZombieProxEmerge_ is in no pack of the area. None of its other packs
  (torturers, rats, gibbets, guards) shares a monster with a spawner.
- **Searched for a trigger:** every table of `Data/Balance` (3,497 files) and all 12,772 .ot and .act types name these spawners only in the rows above, their own types and
  MiscObjects 810 (`PrisonSpawnerProx02`). None gives a distance or an event. A recording of one opened door on the official server would.

## The secret doors of G1_8

Two switches, each with its door, in every generated level of the Mausoleum of the Praetor (seeds 1 to 10, build 27643583; one of
each type a level). `Poe2SwitchDoors` pairs them:

| Switch (its state, from the .ot) | Door | What is closed until the click |
|---|---|---|
| `CryptSecretDoorSwitch`: `enabled` 1 → 0 | `CryptSecretDoor`, `start_blocked = true` | the ground: the model's Hull shuts off 5,701 to 5,747 cells |
| `MausoleumSecretDoorSwitch`: `open` 0 → 1 | `MausoleumSecretEntrance`, `start_blocked = false` | the way `teleport1disabled` beside it (`Poe2ScriptedWays`), to telepad 1 in the secret room |

- **From the client's files:** the states, that both switches take a click and lose their target once used, both `start_blocked`
  values, and that each door's `on_transition` plays its opening.
- **Inferred:** which switch opens which door. No client file holds the script. The names match, and each switch stands 46 to 74 cells
  from its door and more than 500 from the other. That the ground opens at the click, not at the end of the clip, is inferred too.
- **On the server:** a shut door closes the walk and shot grids of the session; the click gives those cells back. The used switches are
  kept for the instance while the Gateway runs, as the shrines are. Another player who is already in the instance sees the change only
  on entering it again. `Game_POE2_QUEST_BLOCKERS=0` leaves the crypt's door open for both sides.
- The four are sent at their record's height: both switches stand 134 units off the terrain.
- They need a `quest-objects.json` written with these types; with an older one the level is as before.

Open: the tomb's own Hull (two blocks beside the opening) may be switched on once it has opened; nothing read says so, so it stays off.
`MausoleumSecretRoomController` and the room's `SecretRoomMinimapIcon` are not served.

Live (2026-12-28, build 27643583, seed 1, packs and chests off): the crypt's door stopped the player until its switch was clicked, then
let them through without a pull back. The tomb opened and its way worked in both directions. After a visit to G1_7 both were still open
in the same instance, and neither used switch took a second click. Not tried live: other seeds and two players.

## Off the terrain

A record has a height of its own. A tile NPC more than 20 world units off the terrain is served at it (`Game_POE2_TILE_HEIGHTS`,
on; the same field as the cinders' and the boss objects'). That the real server does so too is inferred. All of them, from the
generated levels of every served area (`TileNpcHeightsPoe2Tests.OffTheGround`, compared by `ServedModelsPoe2Tests`), with how far they are over the terrain:

| Area | NPC | Over the terrain |
|---|---|---|
| G1_4, G1_15, G1_town | OldForestGlyph1, GargoyleGlyph, ClearfellPosting1 | 74, -94, 152 |
| G2_4_3 | WaterGoddessNamed and WaterGoddessUnnamed, KethHalaniGlyph | 95, 147 |
| G2_10_1, G4_1_1, G4_5_2 | JamanraQuarryGlyph, IsleOfKinGlyph01, WardenGlyph | 91, -117, 120 |
| MapUberBoss_Monolith | MonolithEntranceGlyph | -63 |
| MapUberBoss_Ritual | LunarisGlyph, SolarisGlyph, ViridiGlyph | -76, -79, -33 |

The Water Goddess had no body in the client (lab 2026-12-27) because of it: `WaterGoddess.sm`'s box reaches 36.9 over her own
place, her `.ao` scales it by 2.01, so on the terrain she ends 74 units up, inside an altar 95 high. No state of hers hides her.

Open: chests and quest objects of tiles are still sent on the terrain. Off it by their records are, among others, the coffins of
G5_14 and MapMezzanine (ProcessionChest, 50 to 120), TombWallChest_01 (G1_9, 83), T2_WeaponDrop (G1_5, 100), CisternBlockedGrate01
(-180) and LandmarkSwordChest (G2_7, 1555: the sword a titan holds).

## Act 1 (seeds 1 to 3)

| Area | Types |
|---|---|
| G1_1 | `MiscellaneousObjects/TargetMarker1`, `Terrain/Gallows/Act1/1_1/Objects/EncampmentSpikeLadder`, `Terrain/Gallows/Act1/1_1/Objects/TutorialNPCZombie` |
| G1_3 | `Monsters/MudGolem/MudGolemWallAnimated`, `Terrain/Gallows/Act1/1_3/Objects/MudGolemSpawners/MudGolemSpawnerBase01_02`, `Terrain/Gallows/Act1/1_3/Objects/MudGolemSpawners/MudGolemSpawnerBase01_06`, `Terrain/Gallows/Act1/1_3/Objects/MudGolemSpawners/MudGolemSpawnerBase02_011`, `Terrain/Gallows/Act1/1_3/Objects/MudGolemSpawners/MudGolemSpawnerBase02_03`, `Terrain/Gallows/Act1/1_3/Objects/MudGolemSpawners/MudGolemSpawnerBase04_01` |
| G1_4 | `NPC/Four_Act1/OldForestGlyph1`, `QuestObjects/Four_Act1/TreeOfSoulsRoots`, `Terrain/Gallows/Act1/1_4/Objects/BossRootDoor`, `Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake1`, `Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake2`, `Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake3` |
| G1_5 | `Terrain/Gallows/Act1/1_5/Objects/T2_WeaponDrop` |
| G1_6, G1_10 | `Chests/GrimTangleBoulder1`, `Chests/GrimTangleBoulder2`, `Chests/GrimTangleBoulder3`, `Chests/GrimTangleBoulder4`, `Chests/GrimTangleBoulder5`, `Chests/GrimTangleBoulder6` |
| G1_6 | `QuestObjects/Four_Act1/GrimTangleRoots` |
| G1_7 | `Terrain/Gallows/Act1/1_7/Objects/GraveyardArenaDoor`, `Terrain/Gallows/Act1/1_7/Objects/KnightGraveKnight`, `Terrain/Gallows/Act1/1_7/Objects/KnightGraveSword`, `Terrain/Gallows/Act1/1_7/Objects/Monument` |
| G1_8 | `Terrain/Doodads/Woods/GraveyardDungeons/BossMedallions/BossMedallion`, `Terrain/Gallows/Act1/1_8/Objects/MausoleumSecretDoorSwitch`, `Terrain/Gallows/Act1/1_8/Objects/MausoleumSecretEntrance`, `Terrain/Maps/Crypt/Objects/CryptSecretDoor`, `Terrain/Maps/Crypt/Objects/CryptSecretDoorSwitch` |
| G1_8, G1_9 | `Terrain/Doodads/Woods/GraveyardDungeons/BossMedallions/NormalMedallion` |
| G1_9 | `Chests/GraveyardDungeonDungeonChests/TombWallChest_01`, `Terrain/Doodads/Woods/GraveyardDungeons/BossMedallions/BossMedallionTomb`, `Terrain/Gallows/Act1/1_9/Objects/TombWallCoffin`, `Terrain/Gallows/Act1/1_9/Objects/TombWallSpawner` |
| G1_11 | `Terrain/Gallows/Act1/1_11/Objects/BossRootDoor` |
| G1_12 | `Chests/CarverTribeWickerBasket01`, `Chests/CarverTribeWickerBasket02`, `Chests/CarverTribeWickerBasket03`, `Chests/EzomyteChest_01`, `Chests/EzomyteChest_02` |
| G1_13_2 | `Monsters/GuillotineExecutioner/Objects/TortureDevice`, `NPC/Four_Act1/ExecutedMaleNPC`, `NPC/Four_Act1/ExecutionerFemaleNPC`, `Terrain/Gallows/Act1/1_13/Objects/ExplodingPigSpawner` |
| G1_15 | `MiscellaneousObjects/Door`, `Monsters/Gargoyle/GargoyleBoss/GargoyleGlyph`, `Terrain/Gallows/Act1/1_15/Objects/BeastCage`, `Terrain/Gallows/Act1/1_15/Objects/StoneCircle` |
| G1_town | `NPC/Four_Act1/ClearfellPosting1` |

## Acts 2 to 4 and the interludes (seed 1)

| Area | Types |
|---|---|
| G2_1 | `MiscellaneousObjects/HealingWell`, `Terrain/Gallows/Act2/2_1/Objects/DropRamp` |
| G2_2 | `QuestObjects/Four_Act2/WraithEventChest`, `Terrain/Gallows/Act2/2_2/Objects/BossChainAnchor_1`, `Terrain/Gallows/Act2/2_2/Objects/BossChainAnchor_2`, `Terrain/Gallows/Act2/2_2/Objects/BossChainAnchor_3`, `Terrain/Gallows/Act2/2_2/Objects/BossDoor`, `Terrain/Gallows/Act2/2_2/Objects/SmashableProps` |
| G2_3 | `Terrain/Gallows/Act2/2_3/Objects/AsalaPushStart` |
| G2_4_1, G2_4_2, G2_4_3 | `Terrain/Gallows/Act2/2_4/Objects/SmallScarabSpawner` |
| G2_4_2, G3_4, G3_6_1, G3_6_2, G3_11, G3_15, G4_5_2 | `MiscellaneousObjects/Door` |
| G2_4_3 | `NPC/Four_Act2/KethHalaniGlyph`, `NPC/Four_Act2/WaterGoddessNamed`, `NPC/Four_Act2/WaterGoddessUnnamed`, `QuestObjects/Four_Act2/WaterGoddess_Fire`, `QuestObjects/Four_Act2/WaterGoddess_Flame`, `Terrain/Gallows/Act2/2_4_2/Objects/BossDoor`, `Terrain/Gallows/Act2/2_4_2/Objects/BossDoorOpen` |
| G2_5_1 | `Monsters/BoneCultists/OgTheMangler/Objects/OgTheManglerEffigy` |
| G2_5_1, G2_5_2 | `Terrain/Gallows/Act2/2_5_2/Objects/BossEntranceRune` |
| G2_6 | `QuestObjects/Four_Act2/TitanValley_Switch`, `QuestObjects/Four_Act2/TitanValley_Switch2`, `QuestObjects/Four_Act2/TitanValley_Switch3`, `QuestObjects/Four_Act2/TitanValley_TitanActive1`, `QuestObjects/Four_Act2/TitanValley_TitanActive2`, `QuestObjects/Four_Act2/TitanValley_TitanActive3`, `QuestObjects/Four_Act2/TitanValley_TitanHands`, `Terrain/Gallows/Act2/2_6/Objects/MedallionUI` |
| G2_7, G3_town, G4_3_2, G4_4_3 | `MiscellaneousObjects/Doodad_Distant_Max` |
| G2_7 | `Monsters/TitanBoss/Objects/shatter1blocking`, `Monsters/TitanBoss/Objects/shatter2blocking`, `Monsters/TitanBoss/Objects/shatter3blocking`, `Monsters/TitanBoss/Objects/shatter4blocking`, `Monsters/TitanBoss/RoofTarget1`, `Monsters/TitanBoss/RoofTarget2`, `Monsters/TitanBoss/RoofTarget3`, `Monsters/TitanBoss/RoofTarget4`, `Terrain/Gallows/Act2/2_7/Objects/LandmarkSwordChest` |
| G2_9_1, G2_9_2 | `Monsters/Kinarha/KinarhaSpawner` |
| G2_9_1 | `Terrain/Gallows/Act2/2_9/Objects/DoorOpen`, `Terrain/Gallows/Act2/2_9/Objects/DoorRandom` |
| G2_9_2 | `Monsters/MudBurrower/SpiresBurrower`, `Terrain/Gallows/Act2/2_9_2/Objects/CorpsePileDevourer`, `Terrain/Gallows/Act2/2_9_2/Objects/KinarhaActivationPoint`, `Terrain/Gallows/Act2/2_9_2/Objects/KinarhaActivator` |
| G2_10_1 | `NPC/Four_Act2/JamanraQuarryGlyph` |
| G2_10_2 | `Terrain/Doodads/Desert/Foundry/FoundryBossDoor/FoundryBossDoor`, `Terrain/Gallows/Act2/2_10_2/Objects/Foundry_ExplodableWall` |
| G2_12 | `NPC/Four_Act2/TheCountess`, `Terrain/Gallows/Act2/2_12_2/Objects/ArenaCart`, `Terrain/Gallows/Act2/2_12_2/Objects/ArenaCartFront`, `Terrain/Gallows/Act2/2_12_2/Objects/BeastChained` |
| G2_13 | `Terrain/Gallows/Act2/2_13/Objects/EntranceDoor`, `Terrain/Gallows/Act2/2_13/Objects/SanctumEntranceAltar` |
| G3_2_1, G3_2_2, G3_3, G3_4, G3_5, G3_6_2 | `MiscellaneousObjects/LeagueIncursionNew/IncursionPedestalCrystal_1`, `MiscellaneousObjects/LeagueIncursionNew/IncursionPedestalCrystal_2`, `MiscellaneousObjects/LeagueIncursionNew/IncursionPedestalCrystal_3`, `MiscellaneousObjects/LeagueIncursionNew/IncursionPedestalCrystal_4`, `MiscellaneousObjects/LeagueIncursionNew/IncursionPedestalCrystal_5`, `MiscellaneousObjects/LeagueIncursionNew/IncursionPedestalCrystal_6`, `MiscellaneousObjects/LeagueIncursionNew/IncursionPedestalEncounter` |
| G3_2_2 | `Terrain/Gallows/Act3/3_2_2/Objects/BossEntranceDoor`, `Terrain/Gallows/Act3/3_2_2/Objects/BossExitDoor` |
| G3_2_2, G3_3 | `Terrain/Jungle/JungleExterior/Waterway/Water/Jungle_Water`, `Terrain/Jungle/JungleExterior/Waterway/Water/Jungle_Water_Control_SluiceDam_Helper` |
| G3_3 | `Terrain/Gallows/Act3/3_3/Objects/SlitheringSnakes` |
| G3_4, G3_6_1, G3_6_2, G3_11, G3_15 | `Terrain/Jungle/VaalInterior/BreakableArchways/BreakableArchways` |
| G3_6_1, G3_15 | `MiscellaneousObjects/ServerDoodadHidden` |
| G3_6_1 | `Terrain/Gallows/Act3/3_6_1/Objects/BossKeyDoor`, `Terrain/Gallows/Act3/3_6_1/Objects/KeyDoor` |
| G3_6_2 | `Terrain/Gallows/Act3/3_6_2/Objects/BossWallDebris`, `Terrain/Gallows/Act3/3_6_2/Objects/MachinariumArenaGate`, `Terrain/Gallows/Act3/3_6_2/Objects/MachinariumGenerator`, `Terrain/Gallows/Act3/3_6_2/Objects/MachinariumGeneratorButton` |
| G3_9 | `Monsters/VaalForgeMaster/Objects/ForgeMasterDam`, `Terrain/Gallows/Act3/3_9/Objects/FlowGate`, `Terrain/Gallows/Act3/3_9/Objects/FlowingMetal`, `Terrain/Jungle/VaalInterior/Doors/BrutalistDoor` |
| G3_10 | `Terrain/Gallows/Act3/3_10/Objects/DoorTrialmaster` |
| G3_10_Airlock | `Terrain/Gallows/Act3/3_10/Objects/DoorUltimatum`, `Terrain/Gallows/Act3/3_10/Objects/UltimatumEntrancePedestal` |
| G3_12 | `Monsters/BloodBathers/SunAura/SunAura`, `Monsters/BloodBathers/SunAura/SunAuraUpperFloor`, `Terrain/Dungeon/Ziggurat/Rubble/ZigguratDirectionalRubble`, `Terrain/Gallows/Act3/3_12/Objects/TimePortalLift` |
| G3_17 | `Chests/DoryaniFloorChest_01`, `Chests/DoryaniFloorChest_03`, `Chests/DoryaniWallChest`, `Terrain/Gallows/Act3/3_17/Objects/AlvaDissectionTable`, `Terrain/Gallows/Act3/3_17/Objects/ArenaCrystal`, `Terrain/Gallows/Act3/3_17/Objects/BridgeAuto`, `Terrain/Gallows/Act3/3_17/Objects/DoorAuto`, `Terrain/Gallows/Act3/3_17/Objects/DoryaniArenaCrystalMechanism`, `Terrain/Gallows/Act3/3_17/Objects/DoryaniArenaPlatform`, `Terrain/Gallows/Act3/3_17/Objects/WalkwayAuto`, `Terrain/Gallows/Act3/3_17/Objects/WalkwayAutoBossEntry` |
| G3_town | `Terrain/Gallows/Act3/3_town/Objects/SunkenDoor`, `Terrain/Gallows/Act3/3_town/Objects/Water_Plane_Town` |
| G3_town, G3_14 | `Terrain/Gallows/Act3/3_town/Objects/SunkenDoorPast` |
| G4_1_1 | `Monsters/Goblins/objects/ArenaBackDoor`, `Monsters/Goblins/objects/ArenaFrontDoor`, `NPC/Four_Act4/IsleOfKinGlyph01`, `Terrain/Gallows/Act4/4_1_1/Objects/BeastEncounterGate`, `Terrain/Gallows/Act4/4_1_1/Objects/GoblinMinerSpawner`, `Terrain/Gallows/Act4/4_1_1/Objects/RhoaEncounterGate`, `Terrain/Gallows/Act4/4_1_1/Objects/SulphiteObelisk` |
| G4_2_1, G4_2_2 | `MiscellaneousObjects/Environment/Wave_BreakingSprayEmitterPoint` |
| G4_2_2 | `Monsters/Pirates/objects/BarrelPlacedSecondary`, `Terrain/Gallows/Act4/4_2_2/Objects/DestructibleFlotsam`, `Terrain/Gallows/Act4/4_2_2/Objects/ExplodingShip`, `Terrain/Gallows/Act4/4_2_2/Objects/KaruiPrison` |
| G4_2_2, G4_5_1, G4_6 | `Terrain/Gallows/Act4/4_2_2/Objects/RopeConnector` |
| G4_3_1 | `Critters/Swallow/NestLoops/FlyRandom`, `Terrain/Gallows/Act4/4_3_1/Objects/ElephantSpawner` |
| G4_3_1, G4_8b | `MiscellaneousObjects/AntiTallWallDoodad` |
| G4_3_2 | `Chests/SirenCoralChest01` |
| G4_4_1 | `Terrain/Gallows/Act4/4_4_1/Objects/LandmarkChestController`, `Terrain/Gallows/Act4/4_4_1/Objects/Landmark_Chest`, `Terrain/Gallows/Act4/4_4_1/Objects/SecretRoomMinimapIcon` |
| G4_4_1, G4_4_2, G4_4_3 | `Terrain/Gallows/Act4/4_4_1/Objects/TotemWall` |
| G4_4_1, G4_4_2 | `Terrain/Gallows/Act4/4_4_1/Objects/TotemWall_Trigger` |
| G4_5_1 | `Terrain/Gallows/Act4/4_5_1/Objects/PrisonDoorClosed`, `Terrain/Gallows/Act4/4_5_1/Objects/PrisonDoorProx`, `Terrain/Gallows/Act4/4_5_1/Objects/PrisonSpawnerGround`, `Terrain/Gallows/Act4/4_5_1/Objects/PrisonSpawnerProwler`, `Terrain/Gallows/Act4/4_5_1/Objects/PrisonSpawnerProx`, `Terrain/Gallows/Act4/4_5_1/Objects/PrisonSpawnerUpper`, `Terrain/Gallows/Act4/4_5_1/Objects/PrisonTallWallDoorClosed_0`, `Terrain/Gallows/Act4/4_5_1/Objects/PrisonTallWallDoorClosed_270`, `Terrain/Gallows/Act4/4_5_1/Objects/TortureSpawnerGround`, `Terrain/Gallows/Act4/4_5_2/Objects/JusticeDoorLocked` |
| G4_5_1, G4_5_2 | `Terrain/Gallows/Act4/4_5_1/Objects/PrisonTorchWall` |
| G4_5_2 | `NPC/Four_Act4/WardenGlyph`, `Terrain/Gallows/Act4/4_5_2/Objects/PrisonBossDoor`, `Terrain/Gallows/Act4/4_5_2/Objects/SecretRoomMinimapIcon` |
| G4_6 | `Terrain/Gallows/Act4/4_6/Objects/BridgeBuilder_Anchor`, `Terrain/Gallows/Act4/4_6/Objects/RopeConnector` |
| G4_7 | `Critters/Seagull/SeagullNew` |
| G4_8a, G4_8b | `Terrain/Gallows/Act4/4_8b/Objects/ChurchBackDoor`, `Terrain/Gallows/Act4/4_8b/Objects/ChurchFrontDoor` |
| G4_8b | `Terrain/Gallows/Act4/4_8b/Objects/BellCosmeticAnimated`, `Terrain/Gallows/Act4/4_8b/Objects/BellExalted`, `Terrain/Gallows/Act4/4_8b/Objects/BellRegal`, `Terrain/Gallows/Act4/4_8b/Objects/BossRoomScaffolding/Scaffolding` |
| G4_9_ | `MiscellaneousObjects/Environment/WaveSprayEmitterLong`, `MiscellaneousObjects/Environment/WaveSprayEmitterMedium` |
| G4_10 | `Terrain/Gallows/Act4/4_12/Objects/PrecursorForge` |
| G4_town, G4_ship | `Terrain/Gallows/Act4/4_town/Objects/ShipHelm` |
| G4_town | `Terrain/Gallows/Act4/4_town/Objects/WakaHourua`, `Terrain/Gallows/Act4/4_town/Objects/WakaHourua_ActEnd` |
