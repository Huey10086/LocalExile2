# PoE2 level generation

The Gateway uses `ServerLevelsPoe2` and `Poe2Level.Generate` with Steam `Bundles2`. The [1.0 setup guide](../poe2-1.0.md#generate-a-private-trial-dataset) covers the required local installation, .NET 10, Node.js and the locked decoder dependency. Run from the repository root. Set `LEVELGEN_POE2_BUNDLES` for a custom library.

```powershell
dotnet build scripts/re/levelgen/LevelGen.csproj -c Release
dotnet scripts/re/levelgen/bin/Release/net10.0/LevelGen.dll poe2 level 1 G1_town G1_2 G1_4
```

## A reproducible starting point

Steam build 27491293 with the 1.0 profile generated these three areas from seed 1 in the PoE2-only build.

| Area | Tile hash | Walkable cells | Placed objects |
|---|---:|---:|---:|
| G1_town | 892597717 | 21,190 | 81 |
| G1_2 | 13315637 | 520,562 | 30 |
| G1_4 | 326038131 | 911,636 | 51 |

Compare the same build, area and seed. A matching tile hash alone cannot establish that a quest object is reachable, that exits are paired correctly or that a player can return. Use the [Clearfell route](../poe2-1.0.md#run-the-clearfell-route) and [multi-seed task](https://ehco.github.io/ExileX2/#WORLD-01) for those checks.

Use `scripts/re/levelgen/lg.ps1 poe2 files G1_town` to inspect the terrain files and identify missing or unparseable entries.
Use `scripts/re/levelgen/lg.ps1 poe2 graph G1_town` to inspect the topology, including room slots and edges.

## The two tile indexes

The client files every tile twice per tag (1.0 `0x1421855a0`): under its key, and, when a corner whose ground lacks flag 1
has a height, again under the key with those corner heights at 0. A lookup (`0x142185fb0`) tries the first index, the
second, then both again with the key's own free corner heights at 0. Without the second index, shared borders stop with
`Could not find matching overlap tile` where a wall meets a ledge: G1_8 seed 2, G4_8b and G6_6_2 seed 1.

A tile whose file is not found is left out of the store without a word, and the slots only it fits stop with `no tile for
slot`. The tile sets, graphs and rooms hold paths with a doubled slash (`4_2_2/tiles.tst`, `3_14/Graphs`): the client's path
routine `0x1425831c0` leaves one separator for a run of them, and so does our file lookup (`GameIndex.Normal`). Before that a third of
G4_2_2's seeds stopped; seeds 1 to 24 generate.

## Ways between and inside areas

`Poe2Transitions` reads which graph description a transition line serves:

- the line's own option, `transition="entrance3"` (the Cemetery arena's way to the Hunting Grounds);
- else the room's `entranceK` / `teleportN` descriptions in order, when there are as many as lines without an option.

`entranceK` is the area's K-th WorldAreas connection. `teleportN` leads to the level's `telepadN` point, which is how
Ogham Manor's stairs and boss elevator work. `teleportN disabled…` is closed when the level starts: an arena's door
during the fight, or a secret room. It is never an exit.

One room's graphs name its ways against the order of its lines and points: Jamanra's arena in the Halani Gates (G2_3
`boss_endcap.arm`, `Poe2Transitions.InLineOrder`). That is inferred from where the ways end.

Every type that extends `AreaTransition` is such a way: ladders, `PortalTransition`, `BossTransition_*`, the wetlands'
`ChimeralWetlandsTransition`. A room with one entrance point has its entrance at the line nearest to that point; the other
lines take the other descriptions in order. When a way opens is read from its .ot (`Poe2Transitions.OpeningOf`):
`serialisation_start_flag` or `per_player_quest_flag_state_(visible|targetable|unlocked)_1` names the quest flag, and the
server creates the exit when the character has it.

Not served, because no game file says when it opens: a type with a `Transitionable` component or the state `unlocked`
(`AreaTransition_Animate_Toggleable`, `PortalToggleable`, `ExitTransition_*`, the Mausoleum's secret chamber) and the Act 6
dreams' `BossExitTeleport`. Portals with `disable_auto` are clicked, which the server answers for the transitions it serves as exits.
`Poe2ScriptedWays` names the ones the server opens all the same, each with what the opening is inferred from:

- G6_5, into Oriana's arena (`BossRoomTeleport`), the only way on: with `A6LumeriusChildDissolved`, which her dialogue sets.
  She can be spoken to once the player comes near her (`A6OrianasDreamOrianaSeen`, `Poe2QuestMarkers`).
- G6_6_1 to G6_6_2, the only way on: with `NexusOfNightmareEntranceSeen`, which the marker before it sets.
- G6_6_2, into the Beast's arena, the only way there: a click on `BeastArenaDoor` in front of it.
- G6_6_2, from the first arena to the second (`PortalToggleableNew`): with the death of the Beast's first phase. The level's
  boss points put phase 1 in the first arena and phase 2 in the second.
- G1_13_2 to G1_14, behind the Executioner (`entrance2disabled`): with `ExecutionerFemaleNPCFreed`. Recorded on the official server (28 Dec, 1.0.1, once): it
  is created in the frame Leitis is released, not at his death. `Game_POE2_CAPTIVES_WAY=0` serves it from the start;
  so must a server without `Game_POE2_QUEST_OBJECTS`, which has no captive.
- G2_3, from Jamanra's arena into the canyon behind it (`teleport1disabled`): with `OpenTheDesertGatesKilledBoss`, where
  Asala's path goes on.

A way that a boss's death opens is open again for a character who enters the same instance later: the boss is not placed there
a second time. The ones a click opens are clicked again.

In the later acts on seed 1 this keeps closed the way back out of G6_5's arena, G6_6_2's last way to the Ziggurat Refuge, the dreams' way back in G6_2,
G6_3 and G6_4, the time portals of G3_town, G3_3's one-way exit, G5_4 to G5_12 and back, and G5_13 to G5_12. The lift to
the forgemaster in G3_9 (`teleport2disabled-Arena`) is closed too.

## Sweeping the seeds

```powershell
dotnet scripts/re/levelgen/bin/Release/net10.0/LevelGen.dll poe2 audit 1 50
```

generates every Act 1 area for seeds 1 to 50 as the Gateway serves it. It checks the exits, the arrivals, the waypoint,
the bosses' spots, the NPCs and the quest objects, and whether a player can walk to each. Area ids limit it, `--later` takes every area past Act 1, and
`--out file.jsonl` keeps a row per level. Each problem has a class: `not-generated` (with the seed the Gateway takes instead, or
the town), `arrival-cut-off`, `missing-exit`, `out-of-reach`, `missing-object`; `opens-later` and `not-served` are no faults and
only counted. A connection reached by the caravan or a town's World panel is no missing exit (`Poe2Travel.WayTo`), and the caravan's way
out is checked at every stop. Not run yet over the later acts in this form: `poe2 audit 1 20 --later --out later.jsonl`; the test
in the next section covers their exits and arrivals. Which of their seeds stop is known, see "The campaign over 100 seeds".

Act 1 on seeds 1 to 50 (17 areas, 850 levels, Steam build 27491293): 848 generate, G1_4 stops on seeds 30 and 33. In the
848, every exit, waypoint, NPC a player uses and quest object is present and reachable, and every boss but two has a spot.

| Reported | Levels | Cause |
|---|---|---|
| G1_4 does not generate | 2 | open, see below |
| G1_5: no spot for the Rust King | 50 | no room marks one; he comes out of the ground in the real fight |
| G1_10: no spot for the Rotten Druid | 50 | no room of Root Hollow has a boss point, path or icon |
| G1_7 and G1_8: an in-area way that cannot be walked to | 100 | the optional secret rooms, closed at the start; the script that opens them is not served |
| Two townspeople in the camp 18 and 23 cells from the ground | 50 | scenery |

## The later acts as the Gateway serves them

A Gateway test, off without `LE2_LATER_SEEDS`, makes every later area on the seeds named and enters it as a login does (the
test and its idea after upstream 7e2888790). It needs the [private stage](../poe2-1.0.md#run-the-clearfell-route), about a minute
a seed and, over six seeds, 6 GB. `LE2_LATER_AREAS=G4_12,G4_town` takes some areas only, `LE2_LATER_OUT` names a file for its lines.

```powershell
$env:LE2_LATER_SEEDS = '1,2'
dotnet test tests/GameServer.Gateway.Tests -c Release --filter FullyQualifiedName~Audit_later_areas --logger 'console;verbosity=detailed'
```

An `AUDIT` line has the seed, the area, the exits to other areas a player can walk to of those there are (ways inside the area
taken), the seed served in place of one that stops, the rescue town of an area without a level, and by name each connection with no
way to it and each exit or arrival cut off. The test fails only when an area without a level has no other town to go to. Boats,
scripts, the server's own blockers and what a real client does are not covered.

Steam build 27491293, seeds 1 to 6, 93 areas each (Act 2: 20, Act 3: 20, Act 4: 25, Act 5: 19, Act 6: 9; no P area is
served, so P3_1 is not either):

- Every area has a level and an arrival on walkable ground, so no rescue was needed. The next seeds served G2_1 (seed 5),
  G4_11_1b (1), G4_12 (2, 4) and G6_3 (4, 5).
- In 80 of the 93 an exit to another area can be walked to, and all of them in 71 (seeds 1 and 2) or 72. G2_7 has its one
  exit, G3_12 its four. No arrival from a neighbour is cut off.
- Exits cut off: from the eight Act 4 islands with a ship to Kingsmarch (its ladder is on the ship's deck; G4_7, G4_11_1a and G4_14
  have no other), G5_1 to Kingsmarch (out at sea), G5_town to G5_1 (the ladder leads up only), G3_10 to its airlock, and G2_1 to
  Act 1 on seeds 1 and 2.
- No exit at all: G2_12, G3_15, G4_6, G4_8a, G4_10, G4_ship, G4_town (left by the World panel), G5_3_2, G5_16 and G6_7.
- Connections with no way (some are the closed ways above): G2_3, G2_12 and G3_1 to the caravan; G3_10_Airlock to G3_10; G3_6_1 to G3_5;
  G4_4_1, G4_5_1, G4_6, G4_8a and G4_8b to Kingsmarch; G4_10 to G4_8b; G5_3_1 to G5_2; G5_4 and G5_12 to each other; G5_5 to G5_3_1;
  G5_12 to G5_11; G5_13 to G5_12; G5_14 to G5_13; G5_16 to G5_15; G6_6_1 to G6_5.

The way on through Acts 2 to 6 is played on seed 1 by `CampaignChainPoe2Tests`. `LaterActsPoe2Tests` has the audit's classes on made-up
levels, and an area and its rescue town that both stop: the player is never sent back to the area he comes from.

## A dungeon's pre-unique room

1.0 (`0x14247a8e0`) shuffles the fill records and puts the RoomSet's first `preunique` room on the first accessible one
with free ground where it fits. Older builds tried single entries. That put Ogham Village's `story_glyph_01.arm` off the
3 × 3 lattice: the fill stopped on 6 of 50 seeds, and the glyph stood in closed fields on 37 of the other 44. Tile graphs
still try single entries (`0x14249d2c0`).

## Seeds that stop the generator

Every area uses seed 1 unless `Game_SEED` names another, so these seeds reach a player only through that switch or a
seed asked for by name. With later acts enabled, `Poe2Areas.CampaignSeed` overrides the seed-1 layouts of G4_8b, G5_15 and G6_6_2 before the
Gateway receives the ticket. `Game_POE2_RANDOM_SEEDS=1` (Auth; off, and `Game_SEED` wins) gives each new instance its own seed
as in the game: off until the client's tile hashes of the campaign's areas are known on several seeds, since a wrong layout
does not stop. A hideout, which no player can enter yet, would then change at each visit too. On Steam build 27491293, 12 of G1_4's seeds 1 to 240 stop: 11 with `Mismatching ground types` (30,
54, 87, 92, 96, 97, 114, 139, 178, 192, 206) and seed 33 with `Failed to find suitable fill tile/room`. The merged generator on
1.0.1's files (Steam build 27643583) counts the same twelve, with the same messages (2026-12-29). Three larger seeds
stop with the first message too. (Before the merge of 1.0.1 its main line counted 8 of 240 random seeds of G1_4, six and two by message,
and none of G1_2.) Each in a fresh process:

```powershell
dotnet scripts/re/levelgen/bin/Release/net10.0/LevelGen.dll poe2 level 1090313099 G1_4
dotnet scripts/re/levelgen/bin/Release/net10.0/LevelGen.dll poe2 level 1397430462 G1_4
dotnet scripts/re/levelgen/bin/Release/net10.0/LevelGen.dll poe2 level 252594745 G1_4
```

`Mismatching ground types` comes from an edge path's tile (`EdgeTiling.Place`) on a vertex that an earlier tile left
without ground. Seed 33 stops where the pre-unique `BurnTheWitch` tile leaves a gap that only 3 × 3 fill tiles could close.
The port's tile placement, ground check, fill and opening search were compared with 1.0's code and agree.

**The client cannot build seed 30 either, and no step differs.** The client was run on it and stopped at the port's place with
the port's message (the end of "Other areas" below lists the runs). The path of its river was then compared with
1.0.1's code, read from the program's file, and agrees from the router to the ground check:

| Step | 1.0.1 | Port |
|---|---|---|
| Router: noise, borders, occupied cells, rounds, failed edges again | `0x1424c0bd0` | `EdgeRouter.Run` |
| Router: raise along an edge; points of a route | `0x1424c1330`, `0x1424bfd60`; `0x1424c0400` | `EdgeRouter` |
| Router: search, neighbours, order of the open set | `0x1424c00b0`, `0x1424bff60`, `0x1424ca520` | `EdgeRouter` |
| Tiling: shuffle and order of the edges, failed paths again | `0x1424a9710`, `0x1424ca060` | `EdgeTiling.Distribute` |
| Tiling: chain, both ends in neighbouring rooms, extra point, record | `0x1424a8cf0`, `0x1424a6f70`, `0x1424a7170`, `0x1424a72d0` | `Process`, `WithinRooms`, `ExtraPoint`, `Record` |
| Tiling: cells of a path, going back | `0x1424a8010` | `Tilise` |
| Tiling: search, block cost, step cost, neighbours, path | `0x14229b440`, `0x14229b270`, `0x14229ba10`, `0x14229bcb0`, `0x14229c0c0` | `Search`, `BlockCost`, `Relax`, `Neighbours`, `Reconstruct` |
| Tiling: one tile per cell | `0x1424aacf0` | `Place` |
| Ground check of a vertex | `0x1421961a0`, `0x14218a450` | `TileGrid.SetGround` |

Not read again in 1.0.1: the steps between the two (`EdgeShaping`, `EdgeSplitting`, `LinkMerge`), and the curve and corner
grounds `Place` asks for. Seed 30's stop in the client speaks against a difference there.

The cause is in the rules themselves. The search keeps a path off cells that hold a tile (`0x1421958f0`), but not off cells that
only touch one, and an edge tile gives its ground to all its vertices on that side. All eleven stop at a vertex the edge tile
shares with a tile already there, which holds it without ground:

| Seeds | Edge | Vertex | Edge tile's cell | The tile it touches |
|---|---|---|---|---|
| 30, 87, 96 | river | (33, 67) | (30, 66) | `forced_blank`, 1 × 1 at (33, 66) |
| 54, 92, 139, 178 | river | (42, 54) | (39, 51) | `OldForestToGrimTangle_02_metatile`, 10 × 10 at (41, 54) |
| 97 | river | (36, 61) | (36, 60) | `BurnTheWitch_01`, 9 × 6 at (27, 55) |
| 192 | river | (36, 63) | (36, 63) | `PlantBoss_01`, 9 × 9 at (27, 54) |
| 114 | woods | (31, 18) | (30, 15) | `BurnTheWitch_01`, 9 × 6 at (22, 18) |
| 206 | woods | (39, 27) | (36, 27) | `GrimtangleTransitionDown_02`, 4 × 4 at (39, 23) |

The tile hash of 22 of 22 levels recorded on the official server is ours too. So the generator needs no change for them, and a level of our own there would be one the client does not have. When an area's seed
stops, the Gateway takes the next seed that has a level, before it tells the client the seed (S→C 0x1e), and logs it
(`ServerLevelsPoe2.PlayableSeed`): the client builds the same level, and everyone who enters that instance gets it. Only
when the next eight stop too does the player go back to town (`Poe2LaterRescue`), with an `ERROR: … CANNOT BE ENTERED` line in the Gateway's log.
Of G1_4's twelve only seed 30 was run in the client; the other eleven are expected to stop there too, by the same code.
**The client does not go on by itself in a campaign area** (read in 1.0.1, build 27643583; the messages are the client's own). `SetGround`
(`0x1421961a0`) throws a TerrainGenerationException. The generator's run (`0x142469200`) catches it and asks its owner what to do (vtable `+0x78`): 1 throws
it on, 0 ends, 2 seeds the generator with its own next random number (`0x14240be10`) and starts again, "Retrying with seed: {}". The answer is 2 only for a
world map, up to 30 times (`0x1417dd290`, area type 0x21); for every other area it is 1. So the server has to send a seed that works. The area stat
`map_num_terrain_failures` (row 8112) tells the client how many were tried before: it only names the seed in its log, and from five on it leaves out one
step (`0x14246708a`). No recorded area had that stat. `PlayableSeed` is therefore the game's own way, but that the official server draws the
next seed as the world map does is not known. That way back begins once the
client is in the area, so it works only when the client can build the level. `Game_POE2_RESCUE_FIRST` (Gateway; on;
the client has not been seen to bear it) looks for the level before the client is sent on, and sends it to the first of the
area's towns that has one (`Poe2Travel.RescueTowns`: those it connects to, its act's, the camp). The client then waits up to nine
generations for its 0x29, which names another area than the 0x2f1 before it. A login has no such check: Auth has chosen its
area. Tests: `LaterActsPoe2Tests` (Core, Gateway).

### The campaign over 100 seeds

`poe2 census --seeds 1-100` on every area of Acts 1 to 6 (110 with the towns and the unused ones). These stop; every other
area has a level on all 100. The next seed that works is at most 5 further (G6_3; 2 for the rest), so the eight tries of
`PlayableSeed` catch them all, but for G4_12, which nothing leads to.

| Area | Seeds of 1 to 100 that stop |
|---|---|
| G6_3 | 25: 4, 5, 7, 8, 10, 14, 17, 28, 29, 31, 37, 45, 49, 51 to 55, 60, 68, 78, 87, 89, 91, 95 |
| G4_11_1b | 1, 31, 32, 36, 37, 47, 49, 54, 75, 80, 84, 93, 99 |
| G1_4 | 30, 33, 54, 87, 92, 96, 97 |
| G2_1 | 5, 18, 67, 75, 99 |
| G2_11 | 34, 36, 47, 71, 97 |
| G1_1 | 71, 78, 83, 88 |
| G4_1_1 | 30, 57, 62, 64 |
| G1_5; G3_1; G5_11 | 88, 94; 61, 82; 23, 63 |
| G1_7; G1_9; G2_2; G2_7; G2_9_1 | 87; 82; 24; 14; 92 |
| G4_2_2; G5_1; G5_8_2; G5_9; G5_16 | 98; 66; 7; 67; 80 |
| G3_3 | 33, 64 (no room for the "incursion" node) |
| G4_12 (`DNT-UNUSED`) | 29 |

**G6_3** stops when the cell above the boss arena takes `1x1_quad_03.arm` in any orientation but 2 and 6 (seeds 1 to 40).
The file gives that room the same door on all four sides, but not every side has the open 1 × 1 slots in its middle that
the arena's `forcedblank` column needs: a 3 × 3 alleyway slot meets one placed tile, "partial overlap". The client counts
the taken entries the same way (`0x14247e3a0`), and stops at the same place (seen on seed 4).

**Terrain plugins** (1.0; `WorldAreas` +0x1cc → `TerrainPlugins`, made by name in `0x142180000`). The generator calls their
hook +0x20 (`0x14244e670`) before the graph's own `subarea=` entries and the league rows. **ShipPlugin** (G4_1_1, G4_2_1,
G4_3_1, G4_7, G4_9_, G4_11_1a, G4_11_1b, G4_13, G4_14) adds the world area `G4_ship` there (`0x14228f100`), the ship's
interior beside the island, with a sub-area's draws. Ported; the client's hashes agree in all nine (G4_2_1 and G4_9_
needed the `.gft` rule below too). On G4_11_1b seed 1 both stop: no overlap tile at (45, 108).
**UltimatumPlugin** (G3_10; `0x1422e7720` size, `0x1422e6f10` graph) lays the first graph out from the trial rooms the
instance was given (the row's +8 tag, its length in cells). The Gateway gives none, and then only the end changes: below
area level 75 it is "end_lowlevel" without "teleport1". With trial rooms the graph is not ported.
**DominusEstatePlugin** (G5_11, MapDomicile; `EstatePlugin.cs`) fits the lower floor (record 2) to the upper one (record 1)
through the masters' `filegroups.fgp`, whose groups `Left_xxxx` / `Right_xxxx` hold the rooms of a projection key. Before
the lower layout, but after the graph is turned (`0x142444e72`, `0x142444f19`), each upper room of a group gives it a node
of its size (`0x142286360`); after the layout the room below is drawn anew from the lower rooms whose turned key and doors
are the upper room's (`0x142286b80`, `0x1422877a0`). The client's hashes of G3_10 and G5_11 agree on seeds 1 to 3;
MapDomicile has not been compared.

**Rules the campaign's client hashes gave** (1.0; each read in the client's code, areas that need it in brackets):

- The `.toy` header's third switch runs a third overlay pass (`0x142450f60`) over the finished record, after the
  walkability and before the border (G3_11). A `.tgr` sub-graph that asks for it stops the port.
- A room gives its open vertices its own ground when its `.arm` has fewer than two dictionary entries (`0x1423f37a0`),
  else only as a fill room by the tag the reader keeps: a "special…" room has none left, so it is one (G3_2_1, G4_4_1).
- A `.gft` line may name several orientations; the reader (`0x142db1650`) keeps the last ("I FI R180 FR180" is FR180;
  G4_1_2, G4_2_1, G4_9_, G5_3_1, G5_8_1).
- A `.tdt` over a base tile whose flags have bit 1 names its own `.tmd` (`0x142d93f40`), and an empty name is none: the
  Gardens' `_blank` lawn tiles lose the base tile's spawner, and with it the rule that drops a mirror (`0x1423fadd0`; G5_9).
- The topologies and orientations that fit the world map are a set sorted by the topology's row, then by orientation
  (`0x1424066b0`, filled by `0x142405410`), not in the area's own order (G2_9_1, G2_9_2, G3_7).
- A `.tdt` over a base tile with a key of its own has its own vertices, and where the file gives none they are empty
  (`0x142d949b3`, `0x1421813e0`): the base tile's do not show through (G5_11's `StatueNoShadow_01.tdt`).
- A room whose door type is virtual (`.et` +0x48 flag 4) is filed under the type's first edge too (`0x1423f72f0`), and the
  filing of a fill room is part of that (`0x1423f5630`): it counts twice (G3_12).
- A number in a list file ends at a quote: `1"Metadata/…"` has the weight 1. 14 lines are written so (G4_4_1, G5_5,
  `Conquerors_Castle_Maraketh`).

### Other areas

Seeds 1 to 20 (`poe2 census <seed>`), the areas that stop on some of them:

| Area | Seeds | Stop |
|---|---|---|
| ExpeditionLogBook_Heath | 13 | a node over another node |
| G4_12 (`DNT-UNUSED`) | 7 (seed 1 generates) | partial overlap of a shared border tile |
| ExpeditionLogBook_Peninsula | 5 | no fill tile |
| MapForge, MapPrecipice | 4 each | shared border tile: none matches, or two sizes meet |
| MapAsylum | 4 (seed 1 too) | shared border tile: none matches |
| ExpeditionLogBook_Basin | 1 | shared border tile: none matches |
| MapCircuit | 2 | partial overlap of a shared border tile |
| RitualLeagueBoss | 1 | two border tiles of different sizes meet |

**ExpeditionLogBook_Heath** stops on every quarter turn of its graph (orientations 1, 3, 5, 7: 28 of seeds 1 to 60) and on
no other. Its 2 × 1 rune room has the node's orientation lock, and the free cell beside it lies to its right; after a quarter
turn that cell is above or below, and the room, still flat, covers a neighbour's. The client turns nodes the same way
(`0x142190b80`: orientation +0x40, left alone when the lock +0x41 is set) and stops at the same place (seen on seed 2).

A path is looked up as the client does it (`0x1425831c0`, `GameIndex.Normal`): `\` is `/` and a doubled separator counts
once. The tile keeps the name its list writes. One list needs it: 4_2_2's `tiles.tst` has a tile under
`…/JourneysEnd/Shipwrecks//`, and without that tile seven of G4_2_2's cliff edge rooms cannot be built (35 of seeds 1 to 100
stopped, now one: seed 98, no overlap tile). The client's tile hash has the `//` too (seeds 1 to 4).

The client was run on eleven of these seeds and stopped on each at the port's place, with its message: G6_3 4, G1_4 30,
G2_1 5, G2_11 34, G1_1 71, G3_1 61, G5_11 23, G4_2_2 98, MapForge 2 and 12, ExpeditionLogBook_Heath 2. The map device tries five seeds and then refuses, and the
waystone is kept; campaign areas use `Game_SEED` (1).

## The model of a waypoint a tile places

A tile's `.tmd` record can hold a name, a mesh and an `.ao` of its own. The server sends a waypoint or a transition with
the record's `.ao` when there is one, else, by the client's code, with the one it builds, `<mesh>;<.tdt folder>/<name>.ao` (without a mesh the .ao alone)
(`TileObject.ClientModel`, `LevelGenerationTests.A_waypoint_a_tile_places_has_its_records_own_model`).

Ogham Manor's waypoint (`Manor_Entrance_01.tmd`) has all three. With any other name the 1.0 client logs
"… is non-virtual and does not have a physical file" and stays on the loading screen. Tried on build 27491293, seed 1:

| Model sent | Client |
|---|---|
| `…/Features/Manor_Entrance_01_exact_Waypoint.ao`, the virtual name | Stays on the loading screen |
| the mesh, `;` and that name | Stays on the loading screen |
| the mesh, `;` and `…/Waypoints/Manor_Waypoint_01.ao` | Stays on the loading screen |
| `Metadata/Terrain/Doodads/Waypoints/Manor_Waypoint_01.ao`, the record's own | Loads. The waypoint is drawn and opens its panel |

Of the 13,476 `.tmd` files in that build, two more have a waypoint of this form, `waypoint_machinarium.tmd` and
`waypoint_doryani.tmd`. They were not tried.

## WORLD-08 later-area audit

Use the [verified private stage](../poe2-1.0.md#run-the-clearfell-route) and its matching installation. For a custom library, set `Game_POE2_BUNDLES` to the same `Bundles2` folder. Run from the repository root without spawn overrides.

```powershell
$env:Game_POE2_BUILD = '1.0.1'
$env:LE2_STAGE = (Resolve-Path 'artifacts/poe2-trial').Path
$env:LE2_LATER_SEEDS = '1,2'
$env:LE2_LATER_AREAS = $null
dotnet test tests/GameServer.Gateway.Tests -c Release --filter FullyQualifiedName~Audit_later_areas --logger 'console;verbosity=detailed'
```

The audit accepts one to eight distinct seeds and runs serially. Allow several minutes for the full run. Set `$env:LE2_LATER_AREAS = 'G4_12,G4_town'` for a smaller replay or unset `LE2_LATER_SEEDS` to skip the audit. A passing audit verifies each missing layout selected a town other than the failed area. Read the `AUDIT` lines for individual outcomes and `SUMMARY` for totals.

**v1.0.5, Steam build 27643583.** The G5_1 return gate to G4_town is offshore. The old arrival search
returned its blocked origin when it ran out of walkable candidates. The Gateway now falls back to the boat
landing if this gate would put a player on blocked terrain. On seeds 1 through 5 the arrival was walkable
and reached one of the two gates. The other gate remains offshore.

### Act 5 arena and terraces

- G5_13 has no continuous walk-grid path to G5_14. On generated layouts the Gateway pairs the
  telepads next to the two arena transitions using the existing in-area travel mechanism.
  An incomplete pair adds neither direction. Setting `Game_POE2_IN_AREA=0` disables it.
  The direct walk audit still reports this layout as disconnected because it excludes stairs.
- G5_15 has a narrow entrance seam and two harbour boundaries where the water grounds differ.
  The generator extends the neighbouring blank into the seam and retries the original border
  key for those two edge types. These are local approximations. Client tile parity is unverified.
  The campaign changes configured seed 1 to 2 before issuing the ticket. Raw seed 1 generates
  but only reaches the return gate. Seed 2 reaches both G5_14 and G5_16. Other custom seeds
  are preserved and may have a disconnected boss room.

With a matching private stage and bundles, run the Gateway tests with
`--filter "FullyQualifiedName~Act_five_campaign|FullyQualifiedName~ActFiveRoutesTests"`.
The checks cover configured seeds 1 and 2, both sides of the arena link, both Terraces gates
and an in-process transfer on a synthetic grid. They do not validate a live boss encounter,
quest state or client rendering.

### Earlier measurements

Steam build 27491293, profile 1.0, served 93 areas across G2 (20), G3 (20), G4 (25), G5 (19) and G6 (9). No P-prefixed interludes were served. The historical `P3_1` row was absent from WorldAreas. Both seeds reached the only gate in `G2_7`. At `G3_12` the terrain connected six of seven gates on seed 1 and one of seven on seed 2.

| Seed selection | Areas | Missing terrain | Unusable arrival | Walkable arrival | No external gate | At least one reachable gate |
|---|---:|---:|---:|---:|---:|---:|
| Raw 1 | 93 | 3 | 1 | 89 | 17 | 71 |
| Campaign 1 | 93 | 1 | 1 | 91 | 18 | 72 |
| Raw and campaign 2 | 93 | 5 | 1 | 87 | 17 | 69 |

Each walkable arrival has a free neighbouring cell. A reachable gate has a cardinal path from the default login to the Gateway trigger region. On both seeds `G5_1` had an unusable arrival, `G5_13` had a walkable arrival disconnected from its gate and eight areas reached only some gates. This terrain check excludes scripted travel, boats, town panels, stairs and live client behaviour.

- Both seeds failed to fill terrain in `G5_15`, selecting `G5_town` for rescue.
- Seed 2 also selected `G4_town` for `G4_12`, `G4_2_2` and `G4_3_2`, and `G6_town` for `G6_6_2`.
- Raw seed 1 failed at `G4_8b` and `G6_6_2`, selecting `G4_town` and `G6_town`. Campaign tickets use seeds 2 and 3 respectively. The former reached all three gates. The latter had a walkable arrival without an external gate.

[LaterActsPoe2Tests](../../../tests/GameServer.Gateway.Tests/LaterActsPoe2Tests.cs) reproduces the `G4_12` seed-dependent failure at the generator boundary. A simulated failure of the rescue town itself selects `G1_town` even when the town lists itself as a connection.

## Comparing local traces

- **PoE2 trace diff:** `lg.ps1 poe2 diff <area> <seed> [trace]` (`Poe2Diff.cs`, `Poe2Trace.cs`) runs the port on PoE2's
  files with `LevelRandom.Poe2Log` on. That log records the PoE2 kinds: `n`, `g` for Range with its lo, `i` for a direct
  Uniform (the shuffles), `r` for a direct raw draw, and `l` for one LcgBelow(n) per pick (840 for the orientation).
  The command compares the port's draws with the trace's and reports, in order:
  - the client draws made before the port's first, skipped (the world-map pre-pass);
  - the first divergence: index, kind, caller VA, argument and result, with the port's `Type.Method:line` and stage;
  - the rest as resynced difference blocks;
  - then the graph snapshots, the tiles, the tile hash, the doodads (order and set) and the walk grid.

  `u`/`g`/`i` compare as one family, and a kind-only difference is reported apart. `L` records are skipped, and `r`
  records too unless `--raw` is given. The `LEVELGEN_POE2_*` switches apply. Options: `--from N`, `--no-align`,
  `--around N`, `--blocks N`, `--all`. Tests: `Poe2TraceDiffTests` (made-up traces). G1_town seed 1 matches the
  client's 1205 draws, its tiles and its tile hash. The port draws one orientation `l(840)` that the client does not,
  and the client makes 646 more draws after the doodads.
- **What the PoE2 Gateway serves:** `lg.ps1 poe2 level [seed] [area…]` (all of Act 1 without areas) runs
  `Poe2Level.Generate` with no switches, as the Gateway does, and prints per area the time, size, doodads, objects,
  tile hash, each exit's room and entrance index, and the self-check against a capture. `lg.ps1 poe2 <area> <seed>`
  and `poe2 all` compare the objects through `Poe2Objects` too, and list the league lines left out; without a capture
  they still build the walk grid and the objects. `poe2 all` runs the four captured areas: G1_town, G1_2, G1_3 (the
  Mud Burrow, a `.dgr`, recorded 2026-11-29) and G1_4.

- **How long a level takes:** `lg.ps1 poe2 time [seed] [area…]` (Act 1 and all later acts without areas) prints per area the
  first generation with nothing of the game files kept, the second with all of it kept, the reads, and a digest of the
  whole `Poe2Level`. Compare the digests of two builds after a change that should only be faster. Reading was four fifths
  of the time: every one of a level's 1000 to 1500 files copied its whole bundle and unpacked its chunks anew. Now only
  the chunks asked for are read, and the last 256 unpacked ones are kept (`GameFileSystem`): seed 1 of the 109 campaign areas
  takes 0.9 s on average and 4 s at most, for 5.1 s and 12.5 s before (measured one after the other on a busy PC).

- **What endgame maps place:** `lg.ps1 poe2 mappoints [seed] [regex]` prints one JSON line per area: its bosses, the
  rooms' named points, its arrival portal and the ground there. `lg.ps1 poe2 clientlog <Client.txt> [regex]` generates
  the areas and seeds a client log names and compares the logged tile hash. Official messages carry league content that
  ours do not, so a difference there does not prove a fault. `--conquerors` also tries the site of the Conquerors league,
  `--chances` with it other outcomes of the Breach and stone circle rolls (slow).

### Endgame maps

The league feature `StoneCircle` is an `ExtraTerrainFeatures` row with tiles of its own. They belong in the pool's tile
store (generator `+0xd0`, pool `+0x90`; 1.0 `0x1423e7390`), which a fill room falls back to in a `.dgr` and a `.tgr`
level (`0x1423ea47f`): one draw, and the tile goes in whatever the slot already holds. Of the 188 areas named `Map…`, seed 2, which
rolls it, now generates 180 instead of 53; seed 1 keeps every tile hash. Whether such a level equals the client's is not
checked: that needs the tile hash of a real client.

### Tile files over a base tile, and the outer fill height

- The client reads a .tdt front to back (1.0 `0x142d93f40`); `TileWalk.VerticesAt` does the same. The vertex block comes
  right after the sub-tile records, and a tile over a base tile has one only with a key of its own (own flags bit 3).
  Behind it follow the .tmd (bit 1), a string (bit 2), the unique-mesh data (bit 5), cell maps (bit 4) and, from version
  15, a list of string pairs that the client drops (bit 6). `poe2 tdtscan` checks the block of every tile against its
  key: all 30,520 of build 27491293 agree. Oriath's DomesRoofTopAbyss tiles (G5_15) need this.
- A master's `OuterFillHeightOverride N` (`0x142da0c16`: master +0x155 = N, +0x164 = 1) lays the outer ground at height N
  and skips the height fixing (`0x14242b5da`), also for N = 0. 15 masters have it, among them 3_10, Ravine, Mesa, Spring,
  Marrow, Cenotes (1) and UniqueSelenite.

### The client's own hashes

The client sends its tile hash on entering an area (C→S `0x9a`). When it is not that of the generated level, the Gateway logs
`WARNING <area> seed <seed>: the client's level differs from the generated one` with both hashes: walls, objects and monsters
are then not where the player sees them. An area served from a capture is not compared.

The client logs "Generating level … area … with seed …", "Tile hash" and "Doodad hash" for each area. `poe2 clientlog
<Client.txt> .` generates each pair and compares the tile hash (the generator has no doodad hash). A generator change
must not lose a pair that agreed. A difference says something only on the generator's own build (27491293, revision 334594
in the log's "Build Revision" line) and on this server's seeds, since official messages can carry league content. Of 418
pairs:

| Client and seeds | Agree | Differ |
|---|---|---|
| 1.0, this server's seeds (64 campaign, 13 hideouts and the like, 1 map) | 78 | 0 |
| 1.0, official seeds (G2_13, the Abyss, towers, bosses and citadels agree; 136 pairs of 72 maps and 6 of Sanctum differ) | 22 | 142 |
| older clients, official seeds | 27 | 149 |

Without the league's site almost no ordinary map of official play agrees; with it most do. The official server gives a map the
stat `map_conquerors_league`, and the client's first league roll (`0x142451719`) then adds a supply site to the terrain
features, without a draw. Of 167 official pairs of maps (150 of revision 334594):

| Tried | Agree |
|---|---|
| as this server generates it, or with `ConquerorsSuppliesNoMonsters` or `ConquerorsSuppliesEzomyte` | 92 |
| of the rest, with the site and other outcomes of the Breach and stone circle rolls | 36 |
| not found | 37 |
| the generator stops | 2 |

The second row is a search: it shows that the generator can make the client's level, not that it would roll it, since what
raised those chances on the official server is not in the log. The 37 (33 of revision 334594) are open: other league content,
a server input not tried, or a generator fault. MapAzmerianRanges, MapCabaret, MapLoftySummit, MapPlaza, MapRockpools,
MapSteppe and MapSuburb are among them more than once. The two stops: MapRiverhold seed 1086324518 (edge tiles with heights in the
outer buffer are not ported) and MapRockpools seed 2659948724 (no overlap tile matches).

This server does not send the stat, so its maps have no site and the client generates none either. What the league would need
is in `PORTING-POE2.md` ("The Conquerors league").

A tour of the areas of Acts 2 to 6 with the 1.0 client on seeds 1 to 3 gave 252 pairs: 251 agree, and on the last,
G4_11_1b seed 1, the generator stops at the cell where the client does. The rules above came from those seeds, so they do not
show that others agree.

`poe2 layouts <first-last seed> [area regex] --out FILE` writes each level's tile hash and a digest of its objects:
a diff of two generators' files names the levels that changed.

Some "force:" boss points are not on walkable ground (`mappoints`, seed 1, cells to the nearest ground): MapChasm 35,
MapRugosa 34, MapBackwash 24, MapHiddenGrotto 19, MapForge, MapPrecipice and MapMarrow 16. In the campaign Zalmarath (G2_7)
and Tor Gul (G2_9_2) stand 14 cells off it (seed 2; `mappoints 2 none G2_7 G2_9_2`: campaign areas are named by their whole
id). The boss stands there now; how the game brings it into the fight is not known.

### Overlays (.toy)

A pass finds the spots where one of its rooms' keys fits the finished tiles, closes what other rooms hold, and draws the
rooms by weight. Three things decided G1_11 and G3_1 (addresses of build 27491293; draw recordings of G1_11 seeds 1 to 3
and G3_1 seed 1 agree in every draw of the generator and in the tile hash):

- *The view* is the subgraph's rectangle inside its margins (`0x142444d10`, passed on at `0x14247b296`), not the whole
  record. The Gateway's private `A_layout_keeps_its_tiles` (G3_1 seed 1) covers this; no unit test does.
- *A side on the map's own border* must match too: the overlays call the key match `0x1423f9cf0` with a margin of 1
  (`0x1423fe505`).
- *A room tagged "special…"* has no tag once its number is read (`0x142da7a41`), so it does not close its cells to overlays
  (G1_11's DeadBull, Barrow and Landmark rooms). 26744644 does the same.

New in this build, the placer also clears the height of the vertices inside the spot (`0x1423ff8e0`).

For implementation history of the shared terrain algorithms, consult the [archived generator notes](https://github.com/Ehco/ExileX2/blob/965c2b49796275cbb06e1e192415cb5a9aea9ae3/Agents/docs/re/011-level-generation.md). The active generator reads PoE2 files only.

`poe2 which <area> <seed> <tile hash>` generates the area with each of its topologies in each orientation and says which
gives the client's hash. With none, the layout itself is generated differently, whatever the world map chose. Then a
draw recording of the client shows where: `python scripts/walkmaps/poe2_walkmap.py --out <folder>` attached to the client
before it loads the area writes `<area>_seed<seed>.gen.json` (`poe2-gentrace.js`, build 27491293), and
`poe2 diff <area> <seed> <that file>` prints the first draw that differs.
