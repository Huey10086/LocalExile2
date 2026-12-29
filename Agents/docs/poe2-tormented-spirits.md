# Tormented spirits (PoE2)

One spirit is built: the Spirit of the Stag in the Hunting Grounds (G1_11), Delwyn's hunt. Code: `InstanceSessionPoe2.TormentedSpirits.cs`,
`Program.Poe2TormentedSpirits.cs`; switch `Game_POE2_TORMENTED_SPIRIT` (on). Tests: `TormentedSpiritPoe2Tests`.
Source of every number: **one** hunt recorded on the official server, 28 Dec 2026, build 1.0.1. "Ours" marks what it does not say.

## What happens

| When | What | On the line |
|---|---|---|
| with the area | the spirit waits: `MiscellaneousObjects/Torment/TormentedSpiritPlacedGrelwood`, beside Delwyn | 0x2f7 (BaseEvents, Animated, StateMachine) |
| Delwyn's talk ends | flag `DelwynHuntBegins` (his NPCTalk row) | 0x2f9 |
| +0.67 s | the waiting one: states `fade` 1, `wisp` 1, a frame later `fade` 2; removed at +3.54 | 0x2f9, 0x1d2, 0x2fa |
| +1.56 s | `TormentedSpiritoftheStagVividIntro`; basic action at +1.75; Delwyn `chase_state` 1 | 0x2f7, 0x1c8 |
| +3.77 s | it runs, some 28 cells/s, in legs of about 12 cells, for 51 s | 0x1c8 (Move) every 0.2 s |
| on the way | touches monsters (below); stops when she is more than 53 cells behind (five of six stops: 52 to 68, once 47) and goes on when she is near again (13 to 58) | |
| its anger | variable `burst` (its .ot drives the glow with it), a float in every server frame while it flees: from 0 up by 0.0025 a frame while it waits, down by 0.033 when she comes, at most 0.63 (recorded once; `Game_POE2_SPIRIT_ANGER`) | 0x2fe |
| its pace (open) | officially it slows down over up to four seconds before it stops and is some 25 cells further within one order when it goes on; ours stops and goes on at full speed | 0x1c8 |
| its way | one course from the start to the rare monster it enters, 685 cells from where it waited, past packs 20 to 60 cells beside it (recorded once; `SpiritPrey`, `Game_POE2_SPIRIT_WAY`; that it is the rare one nearest to that distance is ours; with no rare one in the area it goes from pack to pack, and once its 51 s are up it enters the nearest magic one, else the nearest plain one: ours, so that the hunt always ends) | |
| then | its Haunt at a rare monster 40 cells off; that one gets `hidden_monster` for 2.78 s; flag `TormentNPCChaseSucceeded` | 0x1eb |
| +1.99 s | the spirit is gone; the host has `tormented_spirit_power`; `...VividPossesedDaemon` stands beside it; `chase_state` 3 | 0x2fa, 0x1eb, 0x2f7 |
| until the host dies | the helper is set on the host's cell in every frame, 30 a second, standing or not | 0x1dd |
| from +2.8 s | the helper calls a `SpiritStag` every 10.1 to 11.9 s (its data: 10 s) | 0x1c8, 0x1f9 |
| the host dies | `HuntedMonsterDefeated`, `DelwynHuntedMonsterDefeatedTemp`, `DelwynFirstSuccessHeard`; `chase_state` 4 | 0x2f9 |

## Touched, and the power

- A touched monster has +20 % of all skill speeds and of walking and +30 % of all elemental resistances; the mod `SpiritOfTheStagTouched` adds a tenth of its
  damage as lightning. All 42 counted monsters had been told these stats before they died. 25 of 44 touches came at 43 to 53 cells from the spirit, the rest at up to 86,
  mostly in groups: ours is 50 cells for each.
- **Its power grows with kills, not with touches**: each touched monster killed before the spirit enters one adds its kind's experience multiplier
  (MonsterVarieties; ten kinds, 42 of 42 kills). `spirit_boost_tracker_buff` on the player shows the sum.
- The power is the host's drop rarity in hundredths of a percent (`from_league_item_rarity_+%_permyriad`): 4060 is 40.6 %.
- The host: +20 % skill speed, +30 % walking, +30 % resistances, a fifth of its damage as lightning (`SpiritOfTheStagPossessed`).

## The stag

`EASSpiritOfTheStagSlam`, 3.0 s. From 1.86 s on `GTSpiritOfTheStagSlam` and `...Slam2` (GeometryTrigger 635 and 636) lay eight waves in 1.2 s, 10 to 70 cells
out, 25 degrees to either side: `GSSpiritOfTheStagLightningStrike`, 10 cells, base effectiveness 3.75. The two parts themselves are told
once each in the frame of the first strikes, with the clip's contact (`0x1fa`: clip 0, 1.85 s, 83.7 units ahead, at the stag's own cell; four stags of four;
`Game_POE2_PART_EVENT`=0 sends a plain `0x1f9`). Gone after 4.03 s. It stands where the four recorded ones did, in their order (`StagPlaces`, recorded once): 41, 9, 45
and 48 cells from her, at -33, -153, 20 and 125 degrees from the direction in which the host stands from her (`Game_POE2_SPIRIT_WAY`=0: 45 cells from her, towards the host).

## Delwyn in the hunt

`InstanceSessionPoe2.DelwynFollows.cs`, part of `Game_POE2_TORMENTED_SPIRIT`. Recorded once.

- He runs from 1.08 s after the spirit's first action, at his variety's 39 cells/s, to a point some 18 cells short of the player (14 to 23), and is set 8 cells beside
  her (`0x1dd`) when he is far behind: at some 130 cells, not at 112 (the server: 120).
- He strikes at monsters (`Game_POE2_DELWYN_FIGHTS`; recorded: 30 blows that struck, no arrow): his one skill, `MeleeAtAnimationSpeed`. He turns to one up to 60 cells
  off, strikes from 19 cells, it lands 0.42 s later (0.35 to 0.65) for 14 to 25 at level 10, the next follows after 1.05 s. A blow strikes at most one more
  monster, in 8 of 12 cases the nearest other one within 25 cells. The server gives his object the skill record of a monster; not seen in the game yet.
- His lines (`0x1f2`, NPCs 724): "Try an' keep up!" (16498) with `chase_state` 1; "Stay on it!" (16269) 14.85 s later and again after 19.93 s; "It's gettin' away!"
  (16428, `SacredWispTurnsRed`) when the spirit had stood waiting for 4.85 s, only the first time (a later wait of 13 s brought none); "Spirit's picked its prey"
  (16362) with `chase_state` 3.

## Not built

- Where Delwyn stands on a later visit.
- The hunt that fails (`TormentNPCChaseFailed`): not seen.
- The other beasts' spirits (the client has their varieties and mods) and spirits in other areas: the recording has none.
