# PoE2 Act 1 and Act 2 main quests, step by step (Steam build 26744644)

Ancient Vows (1.0.1) now starts with the first relic picked up. Selection requires a carried or
installed relic and interaction range at a present altar. The equipment reward remains exclusive
on changing the active relic. The route simulator leaves the first trial ticket for its encounter.

Every step of the Act 1 and Act 2 main quests (Quest Type 0) as the client's QuestStates table lists them, what each
step needs, what sets it on our server, and its status. The overview, the reward window and the side quests are in
[poe2-quests.md](poe2-quests.md); the NPCs and their options in [poe2-npcs.md](poe2-npcs.md).

**How to read it.** The client shows the step with the lowest Order whose FlagsPresent it has and whose FlagsMissing it
lacks (no tracker message; [poe2-quests.md](poe2-quests.md) "How a quest moves"). Steps are listed from the start of the
quest (highest Order) to its end; "n" is the QuestStates row. "Set by" is what `scripts/re/poe2/quest_audit.py` finds
(below) and the server code that carries it out. Acts 3, 4 and the interludes are in
[poe2-quests-act3-4.md](poe2-quests-act3-4.md).

Source (2026-12-05): where the setter's facts come from.
- **client**: the client's tables and scripts (an NPCTalk option, WorldAreas, QuestItems, QuestRewardOffers, a boss's
  kill flag, an `.ot` event);
- **client names + web**: a server-only quest marker the rooms place, paired with its flag by the client's own names
  and QuestStates texts, the step described on poe2wiki.net as reached by walking up to the place
  (`Poe2QuestMarkers`; the radius is ours where the files have none);
- **web**: a fact only the community references give (labelled `web:<site>` in the code);
- **none**: nothing sets it.

Status:
- **works (tests)**: a setter exists and a unit test covers it (test class named; not seen live unless noted);
- **works (data)**: set by a generic mechanism (an NPCTalk option's flags, an area's FlagOnEntered, a quest item's
  held / used flag, an offer's QuestFlag) whose tests use other rows; the row is the data's;
- **fixed**: changed in an audit (2026-12-04 or 2026-12-05, said where);
- **open**: nothing on our server sets it, with the reason. A step whose flag is never set is skipped by the tracker
  (the next matching step shows); it blocks nothing unless a later step or an NPC option needs it.

Switches: **O** `Game_POE2_QUEST_OBJECTS=1`, **B** `Game_POE2_BOSSES=1` (or **K** `Game_POE2_QUEST_KILLS=1` for the kill
flags without the fight), **L** `Game_POE2_LATER_ACTS=1`. These are opt-in (our test server runs
them on). **T** `Game_POE2_QUEST_TRAVEL` is on by default since 2026-12-26. The 2026-12-04 additions are on by default: `Game_POE2_QUEST_BLOCKERS`, `Game_POE2_MENTOR_CONTROLLER`,
`Game_POE2_INTERACTION_START` (`=0` turns each off), and the 2026-12-05 one, `Game_POE2_QUEST_MARKERS` (**M**).

## What the gap fill changed (2026-12-05)

| Change | Evidence | Switch |
|---|---|---|
| **Quest markers.** The rooms place server-only markers with no data of their own (`1_7/Objects/TombProximityTrigger`, `MausoleumProximityTrigger`, `1_4/Objects/GrimTangleSeen`, `1_15/Objects/CountFirstSighting`, `2_3a/Objects/LockedGateProximityTrigger`, `2_3/Objects/SandstormProximityTrigger`, `2_5/Objects/LightlessPassageEntranceQuestFlag`, `AbyssHub/Objects/WellOfSoulsEntranceQuestFlag`, and the Act 3 / Act 4 / interlude ones of [poe2-quests-act3-4.md](poe2-quests-act3-4.md)); the real server's script on each sets a step's "seen" / "nearby" / "entrance" flag. Each placed marker is now a proximity trigger (the session's trigger tick) that sets its flag once. A capture has no such line (no_serialise objects are never sent), so a captured area takes its generation's markers (`AreaData.QuestMarkers`). Also the Tree of Souls (TreeOfSoulsTreeSeen at the in-tree Hooded One) and the Grim Tangle's roots (GrimTangleRootsSeen at their blockers while they block) | The pairing is by the client's names and texts (each row of `Poe2QuestMarkers.All` says which); the radius is the marker's own client ProximityTrigger (Volcanic Warrens 80), the client trigger at the same thing (the Hooded One's title card, 50), for the Tomb (55) and the Mausoleum (64) her distance when the flag came on the official server (28 Dec, 1.0.1, seen once each;), else ours: 50, the radius of 26 of the 63 client title-card ProximityTriggers of Acts 1–4 and the interludes. web:poe2wiki.net walkthroughs: each step is reached by walking to the place | **M** `Game_POE2_QUEST_MARKERS` (on) |
| **Leitis freed.** QuestStates 100 "Free her" → 99 "You have freed the Executioner's prisoner. Talk to her." (ExecutionerFemaleNPCFreed): set when her dialogue opens after ExecutionerSlain | No client file sets it; web:poe2wiki.net "The Trail of Corruption" ("Free the Prisoner", then "Talk to Leitis") | **M** |
| **A quest item's own reward flag.** QuestItems has two "used" columns: QuestComplete (what quests.json had as "used") and QuestFlagUsed. For Servi's potions, the tattoos and the Kaom / Rakiata totems they differ: the potions share SnakeLadyPotionUsedMaster (one may be drunk) while each one's stats are on its own QuestStaticRewards flag (SnakeLadyPotionUsed1–3, Tattoo1Used …, Act4KaomTotemUsed). Using one now sets both, so its permanent stat is granted (it never was) | Client: QuestItems QuestFlagUsed (11 rows), QuestStaticRewards. quests.py writes `"reward"` | always |
| **The Water Goddess' Everburning Cinders.** `QuestObjects/Four_Act2/WaterGoddess_BurnInteract` (a 2_4_2 room line in G2_4_3) is served: transitioned (targetable) with WaterGoddessPleaMade, its click sets WaterGoddessBurned and removes them, and the Essence of Water falls with WaterGoddessEssenceDropped. The goddess burns first (seen in our lab on 2026-12-27; `Game_POE2_GODDESS_BURN=0` leaves it out): her state burned 1 goes out in place and plays burn_01, a later visit finds her charred, and the Essence waits for the clip's 10 s (the clip and the states are upstream's reading of build 27491293, 1e54b51e9; the wait is ours). With the switch at 0 the Essence falls at the click. Since 2026-12-26 it falls on the first walkable cell from her towards the player, once they are within 50 cells (both ours: she stands on an altar), and again on every later visit until the character has had it: one left on the ground was lost for good, and Act 2 with it. Since 2026-12-27 she lies at her tile record's height (-95), as before she stood on the terrain, inside the altar, where the client did not show her (lab; the sizes in her files explain it, [poe2-tile-objects.md](poe2-tile-objects.md) "Off the terrain"; not seen yet) | Client: its `.ot` (create_untransitioned DisableTargetable, on_transition EnableTargetable, InteractionAction 32, display_text G2WaterGoddessBurn), QuestStates 179 → 177. web:poe2wiki.net "The City of Seven Waters" ("Use the nearby Everburning Cinders") | **O** + **L** |
| The references: `scripts/re/poe2/web/quests_web.py` caches poe2wiki.net (every Act 1–4 and interlude quest page, the act pages, "Quest reward") and poe2db.tw (`/us/Quest`, `/us/Act`) in `data/web/` and writes `data/web/quests-digest.txt`. `quest_audit.py --markdown` writes the act 3–4 tables | | |

Tests: `QuestMarkersPoe2Tests` (Core), `ServerLevelsPoe2Tests.The_quest_markers_come_with_a_generated_level_and_a_captures_generation` (Gateway).

**Web against client.** The wiki's reward lines are older than build 26744644 in places: "Sorrow Among Stones: Level 3
Uncut Skill Gem" and "The Mad Wolf of Ogham: Level 1 Uncut Support Gem" against the client's offers GraveyardFight
(Uncut Support Gem, level 8) and TheIronCount (Uncut Support Gem, level 15); poe2db.tw's quest table agrees with the
client (iLv8, iLv15). The client wins. Neither site says who hands those two rewards over (no NPCTalk row offers them).

## What the first audit changed (2026-12-04)

| Change | Evidence | Switch |
|---|---|---|
| **Quest blockers.** The Grim Tangle's roots (4 × `QuestObjects/Four_Act1/GrimTangleRootsBlocking`, `1_6/Rooms/entrance_1.arm`), the memorial gate (3 × `1_7/Objects/GraveyardArenaDoorBlocker`, `arena_gate.arm`) and the Cemetery arena's exit gate (`1_7/Objects/GraveyardArenaExitDoor`, `arena(_flip).arm`, model `GraveyardExitGate.ao`) were never sent: the player walked through the roots before Una cleared them and out of the Cemetery before Lachlann's fight, and the exit gate was not drawn. They are server_only objects whose Positioned blocks by quest flag (GrimTangleRootsUnblocked, GraveyardKeysUsed, BitterGuyDestroyed). Now sent (quest-objects.json), and the server's walk estimate stops at their footprint (Chebyshev ≤ object_size: 6, 6, 3) while they block. The exit gate opens in place with BitterGuyDestroyed (its on_transition `open`). A blocker whose unblock flag this server cannot set in its configuration is not sent (the roots and the gate need O, the exit gate B or K) | Client: Positioned keys parsed by `0x141de43f0`; evaluated per entry by `0x141de0e60` (player flag test `0x141de0a20` against the entry's unblock byte), called from the collision test `0x141ee0180` on each query, so a flag set later opens the way at once. `Poe2QuestBlocking`, `InstanceSessionPoe2.QuestBlockers.cs` | `Game_POE2_QUEST_BLOCKERS` (on) |
| **Lachlann's click path.** His `.ot` has a client Function `bitterguy_interaction_start` (talking 1, ControlZone radius 15, `idle_01_01`) that no client script calls; his ControlZone `on_exit` undoes it. Shambrin (`MarakethTrader.ot`) has the same pair (`shambrin_interaction_start`). They are the only two `*_interaction_start` Functions of the build. The server now calls the NPC's one (S→C `0x2ba`) when its dialogue opens. Lachlann is also placed by the rooms as a monster type with a level (`arena_gate.arm`: `"Metadata/Monsters/NPC/BitterGuy@0"`, `entrance_grimtangle.arm`: `…BitterGuy@9`), which supports serving him as `"<Id>@<level>"` (wave of 2026-12-01) | `Poe2ClientFunctions.InteractionStart`, `InstanceSessionPoe2.Npcs.cs` (TalkTick) | `Game_POE2_INTERACTION_START` (on) |
| **HoodedMentorController link.** The fallen Hooded One's `create_transitioned` calls `controller.IfState( questcomplete, … )`; the controller (`1_4/Objects/HoodedMentorController`, server_only, Positioned/Transitionable/empty StateMachine) is placed by no room line. The server now spawns it at his cell and links the two as object variables: S→C `0x2fe` with an object value (`controller` on him, `mentor` on it). Decoded: the value reader `0x141e8d110` takes type 1 itself, u8 count, u8 1, count × u32 **little-endian** entity ids (an id not yet known is resolved when its object arrives, `0x141e81850`). An unprefixed script name compiles to opcode `0x1b` (`0x14273b230`), looked up by `0x142202c80`: locals, the object's own variables, its parents, then globals, so the variable set on him is found. The controller stays untransitioned: which flag makes the real server transition it (its questcomplete would hide him) is in no client file | `InstanceGealPoe2.SetValues`, `Poe2MentorController`, `InstanceSessionPoe2.ObjectLinks.cs` | `Game_POE2_MENTOR_CONTROLLER` (on) |
| The audit itself: `scripts/re/poe2/quest_audit.py` (setters per step); `quest_objects.py` writes the new types and each row's `"blocking"`; `ot_components.py` keeps the Positioned quest-flag keys | | |

Coverage lives in `QuestWalkthroughPoe2Tests` (Core) and the [metadata parser tests](../../scripts/re/poe2/test_ot_components.py).

## Act 1

### Reaching Clearfell (Quest 0, TheMiller)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 6 | The wounded man's words | SamuelDyingWords | G1_1 entry before MillerSeen | none, ours | server fallback for the missing prologue, sent in the initial player flags |
| 5 | Kill the Bloated Miller | MillerSeen | the Miller's fight start (`Poe2QuestTriggers.SeenFlags`), B | client | works (tests: `BossesAct1Poe2Tests`) |
| 4, 3 | Miller slain; spend a passive point | MillerDefeated | the camp grants it (Auth enters the camp; quests.json "granted") | client | works (data) |
| 2 | Talk to the Blacksmith | MillerDefeated, Visited-G1_town | entering the camp | client | works (tests: `Act1QuestsPoe2Tests` Renly hidden until met, at the forge after) |
| 1 | Take Renly's reward | MillerRewardSeen | Renly / RenlyIntro option 1 (QuestReward) | client | works (tests: `QuestRewardWindowPoe2Tests`); live 2026-12-01 the official client opened the window for this offer |
| 0 | Complete | MillerRewardTaken | the pick in the reward window (offer TheMiller: Uncut Skill Gem) | client | works (tests: `QuestRewardWindowPoe2Tests`) |

### Secrets in the Dark (Quest 2, TreeOfSouls)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 44, 43 | To the Grelwood | TreeOfSoulsQuestReceived (+ Visited-G1_4) | Una option 13 (Quests); entering G1_4 | client | works (tests: `NpcSessionPoe2Tests`) |
| 42 | The Tree of Souls found; summon Una | TreeOfSoulsTreeSeen | within 50 cells of the in-tree Hooded One (his client ProximityTrigger's radius, the one that shows the title card), M | client names + web | **fixed** 2026-12-05 (tests: `QuestMarkersPoe2Tests`) |
| – | The bound Hooded One | – | room line with fixed height z −192 (25d5e48); no option (NPCs 300, in 1.0 299, has none); bark 7704–7706 (1.0: 7624–7626) on approach | client | works (tests: `TreeOfSoulsReleasePoe2Tests`, `BarksPoe2Tests`); "only Goodbye" is the data's |
| – | Summon Una at the tree | UnaSummonAllySummoned (point's click) | 1_4 SummonAlly, O | client | works (tests: `Act1QuestObjectsPoe2Tests` tree summon point) |
| 41 | Gather the runes | UnaTreeQuestGiveSeen | the summoned Una's option 1 "Gather the Runes" (also the kneeling Una's), O | client | works (tests: `Act1QuestObjectsPoe2Tests`, `NpcDialoguePoe2Tests`) |
| 36, 34–28 | Loot the runes | TreeOfSoulsRedValeRunesSeen | the first Runed Artifact on the ground (`Poe2QuestTriggers.DroppedFlags`), O | inferred from the stages' texts and order | works (tests: `Act1QuestObjectsPoe2Tests` runes seen) |
| 40–38, 33–31, 27, 26 | The Red Vale received / guardians' fight | TreeOfSoulsRedValeReceived, …FightActive | – | client (film, 27 Dec 2026) | …FightActive works: on during the first two obelisks' fights ([poe2-act1-bosses.md](poe2-act1-bosses.md), "The first two obelisks' fights"). …Received: open, no row or `.ot` sets it |
| 37, 35 | Activate the obelisks | TreeOfSoulsRedValeObeliskSeen | the first obelisk's click (1_5 QuestChestBase), O | client | works (tests: obelisks open in turn) |
| 28–25 | Collect the runes | TreeOfSoulsRedValeRunesPickedUp1–3 | the Runed Artifacts' held flags (each obelisk drops one), O | client | works (tests: `Act1QuestObjectsPoe2Tests` walkthrough). An artifact left on the ground comes out of an obelisk again on the next entry, never twice. The first also sets TreeOfSoulsRedValeRunesPickedUp, all three TreeOfSoulsRedValeAllRunesPickedUp (`Poe2QuestTriggers.Implied`): Una's "Gather more Runes" and "Forge the Runes" (NPCTalk 144/154, 145/155). With a dropped artifact the count goes back (`Outdated`; ours), after the forging it stays |
| 26 | Destroy the Rust King | TreeOfSoulsRedValeBossActive | the Rust King boss's fight start, B | client | works (tests: `BossesAct1Poe2Tests`); the last obelisk calls him and gives its rune at his death |
| 24 | Take the spikes from Renly | TreeOfSoulsRedValeRunesForged | Renly option 19 (the runes leave the inventory) | client | works (tests: `Act1QuestObjectsPoe2Tests`); needs all three, and a right-click on one does not forge them (its QuestItems row has no Script) |
| 23, 22 | Return to the Grelwood | TreeOfSoulsRunesTakenFromRenly | Renly option 20 (offer TreeOfSouls, direct: the Spikes, held flag) | client | works (tests: `QuestRewardWindowPoe2Tests` direct offer) |
| 21–16 | Stab the rune stakes | TreeOfSoulsRuneOne/Two/ThreeSpiked | each stake's click with the spikes (1_4 TreeOfSoulsNailStake1–3), O | client | works (tests: the three rune stakes) |
| 15 | Released; speak to Una | TreeOfSoulsMentorReleased | 4.1 s after the third stake (the spikes go at once); UnaWalkUnblock 0.8 s later. Recorded on the official server, 28 Dec, 1.0.1, seen once (`Game_POE2_TREE_TIMES`) | client | works (tests: release in place, `TreeOfSoulsReleasePoe2Tests`); live 2026-12-24 |
| – | The fallen Hooded One | – | placed (row 301), descends in place; created transitioned on a later visit; controller linked | client | **fixed** (controller link, `QuestWalkthroughPoe2Tests`); **live** 2026-12-24 on 27491293, [without the controller link](poe2-npcs.md#the-release-on-the-10-client); not seen live with it. Open: the controller's transition flag (questcomplete) |
| 14 | Return to Una in Clearfell | TreeOfSoulsReturnToUnaInClearfell | the kneeling Una's "The Wound" (option 4) or UnaHoodedOneInjured option 0 | client | works (data); `Act1QuestObjectsPoe2Tests` covers the kneeling Una's lines; "The Wound" live 2026-12-24 |
| 13 | Complete | UnaHoodedOneInjuredGoToGrimTangle | UnaHoodedOneInjured option 0 (camp) | client | works (data); live 2026-12-24 |

### The Mysterious Shade (Quest 4, ReviveHoodedMentor)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 55, 51 | Roots block the way | GrimTangleRootsSeen | within 50 cells (ours, the title-card radius) of a roots blocker while GrimTangleRootsUnblocked is missing, M | client names + web | **fixed** 2026-12-05 (tests: `QuestMarkersPoe2Tests`); the roots' own objects carry no flag |
| 54–52 | Through the Grim Tangle | UnaHoodedOneInjuredGoToGrimTangle (+ Visited-G1_6 / GrimTangleEntranceSeen) | Una; entering G1_6; GrimTangleEntranceSeen at the Grelwood's `1_4/Objects/GrimTangleSeen` marker (50, ours), M | client; marker: client names + web | works (data); the marker **fixed** 2026-12-05 (tests: `ServerLevelsPoe2Tests`, the capture of G1_4 takes it from its generation) |
| – | **The roots block the path** | until GrimTangleRootsUnblocked | 4 roots blockers (G1_6), O | client | **fixed** (were not sent; `QuestWalkthroughPoe2Tests`) |
| 50 | Speak to Una about the roots | UnaGrimTangleSummonAllySummoned | the 1_6 SummonAlly click with TreeOfSoulsMentorReleased (0.5.5: UnaHoodedOneInjuredGoToGrimTangle), O | client | **fixed** 2026-12-23: `quest_objects.py` wrote no `"baseEvents"`, so the Gateway left out every summon point (tests: `Act1QuestObjectDataPoe2Tests`; not seen live). Regenerate `quest-objects.json` |
| 49 | Roots cleared | UnaGrimTangleOpenRoots | the Grim Tangle Una's option 0 "Fey Spirits" (her song in place); its script sets GrimTangleRootsUnblocked 8 s later (NPCTalk 163 of 1.0: `Delay( 8.0, …SetQuestFlag )`; `NpcTalk.DelayedFlags`; a player who leaves before that gets it on the next entry) | client | works (tests: sings in place, `QuestWalkthroughPoe2TestsSong`); the visual roots (`QuestObjects/Four_Act1/GrimTangleRoots`, open with UnaGrimTangleOpenRoots) are open: no room line of 1_6 or Grim Tangle tile places them |
| 48 | Find Lachlann's grave | Visited-G1_7 | entering G1_7 | client | works (data) |
| 48 | Pick up the ring | RingOfTheCountDropped | the ring on the ground (`Poe2QuestTriggers.DroppedFlags`), B | client | works (tests: `BossesAct1Poe2Tests` ring dropped) |
| 47 | Bring the ring | RingOfTheCountHeld | the ring's held flag (Lachlann's boss drop), B | client | works (data; boss drops: `BossesAct1Poe2Tests`) |
| 46 | Una revives him | RingOfTheCountUsed | UnaHoodedOneInjured option 1 "Use Ring" (DirtyStateMachine: the convulse in place) | client | works (tests: use ring convulses in place) |
| 45 | Complete | UnaFindTheSeedSeen | UnaHoodedOneInjured option 4 | client | works (data) |

### Sorrow Among Stones (Quest 7, GraveyardFight)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 91 | Lachlann's request | BitterGuyQuestReceived | Lachlann's option 0 (script SetQuestFlag) | client | works (tests: `MonsterNpcPoe2Tests` a click talks) |
| – | **Lachlann's click** | – | a click walks up, his `bitterguy_interaction_start` (S→C `0x2ba`), then his options. In 1.0 he waits at the gate as `NPC/Four_Act1/BitterGuyGate` until GraveyardKeysUsed; the monster-shaped `BitterGuy` on the same cell is shown from then on and cannot be clicked | client | **fixed** (the Function call; `BitterGuyGate`, left out before because of its ControlZone; `QuestWalkthroughPoe2Tests`); his options showing for a `@level` type: to check live |
| 90, 75, 85, 80 | Tomb / Mausoleum nearby | BitterGuyTombNearby, BitterGuyMausoleumNearby | the Cemetery's server-only `TombProximityTrigger` / `MausoleumProximityTrigger` markers (no_serialise, no data), 50 cells (ours), M | client names + web | **fixed** 2026-12-05 (tests: `QuestMarkersPoe2Tests`); the real radius is server script |
| 89, 74, 84, 79 | Visit the Tomb / Mausoleum | Visited-G1_9 / Visited-G1_8 | entering | client | works (data) |
| 88, 73, 83, 78 | Asinia / Draven found | BitterGuyWifeSeen / BitterGuyHusbandSeen | the fights' start, B | client | works (tests: `BossesAct1Poe2Tests`) |
| 87, 72, 82, 77 | Pick up the key piece | …WifeDefeated / …HusbandDefeated | the bosses' deaths, B | client | works (tests) |
| 86, 81, 76, 71 | Key pieces held | GraveyardKey1Held, GraveyardKey2Held | the pieces' held flags | client | works (tests: memorial gate) |
| 70 | Gate opened; follow Lachlann | GraveyardKeysUsed | coming within 20 cells of the gate's blockers with both pieces (`Poe2QuestObjects.GateTriggers`), O; Lachlann's "The Gate" (option 12) sets BitterGuyGraveyardGateOpened | client | works (tests: near the memorial gate with both keys). The gate object itself (`GraveyardArenaDoor`) is placed by nothing in the build (open) |
| – | **The memorial gate blocks the arena** | until GraveyardKeysUsed | 3 blockers, O | client | **fixed** (sent; the walk estimate stops at them) |
| 69 | The reunion goes wrong | BitterGuyTransformationConversationHad | the start of his boss's fight, B; Lachlann's option 7 has it with `DoAction( Transform )` | client | works (tests: `Act1QuestsPoe2Tests`). His walk to his family, that talk and the transformation are open: nothing readable says who sets BitterGuyReadyToTransform |
| 68 | Complete | BitterGuyDestroyed | Lachlann's boss's death (`BossesAct1` KillFlags), B or K | client | works (tests: `BossesAct1Poe2Tests` quest flags on death) |
| – | **The arena's exit gate** | until BitterGuyDestroyed | `GraveyardArenaExitDoor`, opens in place, B or K | client | **fixed** (sent, drawn, blocks, opens; `QuestWalkthroughPoe2Tests`) |
| – | Reward | offer GraveyardFight (Uncut Support Gem, level 8) | – | none | not given: no NPCTalk row offers it, no other readable 1.0 table refers to it and Quest.NormalReward is empty; web:poe2wiki.net says "Level 3 Uncut Skill Gem" (older), poe2db.tw "Uncut Support Gem (iLv8)", neither who gives it |

### The Trail of Corruption (Quest 9, TheExecutioner)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 105 | Through the Hunting Grounds | UnaFindTheSeedSeen | UnaHoodedOneInjured option 4 | client | works (data) |
| 104–102 | Hunting Grounds, Farmlands, Village | Visited-G1_11 / G1_13_1 / G1_13_2 | entering | client | works (data) |
| 101 | The Executioner spotted | ExecutionerSeen | the fight's start, B | client | works (tests) |
| 100 | Free the woman | ExecutionerSlain | his death, B or K | client | works (tests) |
| 99 | Talk to her | ExecutionerFemaleNPCFreed | opening her dialogue with ExecutionerSlain (`Poe2QuestMarkers.OnInteract`), M; she is released by ExecutionerSlain (server rule, `Poe2QuestObjects.ServerRules`), O | web | **fixed** 2026-12-05 (tests: `QuestMarkersPoe2Tests`); no client file sets it |
| 98 | She returns to Clearfell | ExecutionerFemaleNPCReturnToClearfell | Leitis option 1 (DirtyTransition: her portal in place), O | client | works (tests: Leitis leaves through her portal) |
| 97 | Complete (reward) | ExecutionerFemaleNPCIntroductionTown | the camp Leitis' option 1 (QuestReward, offer TheExecutioner: Uncut Skill Gem level 15) | client | works (data; reward window tested generically) |

### The Mad Wolf of Ogham (Quest 10, TheIronCount)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 113 | Leitis' request | LeitisIronCountQuestGivenSeen | the camp Leitis' option 2 | client | works (data) |
| 112 | The Manor | Visited-G1_15 | entering | client | works (data) |
| 111 | The Count spotted below | ManorSeenCountBelow | Ogham Manor's `CountFirstSighting` marker, 50 cells (ours), M | client names + web | **fixed** 2026-12-05 (the flag); open: calling Count Geonor's `first_encounter` Function there (S→C `0x2ba`, `/geal` test aid) needs him placed in the pit, and the marker's real ControlZone radius is server script |
| 110, 109 | The arena; face him | IronCountArenaEntered, IronCountSeen | the start of the Count's fight (`SeenFlags` of the wolf's kill flag: `FightKillFlags`), B | client | works (tests: The quest has seen a boss when his first form's fight starts) |
| 108 | Slain | IronCountKilled | his (and the Putrid Wolf's) death, B or K | client | works (tests: Count Geonor turns into the Putrid Wolf …) |
| 107 | Speak to the Hooded One | HoodedOneEndOfActGossipSeen | HoodedMentor option 6 / 7 | client | works (tests: `Act1QuestsPoe2Tests`) |
| 106 | Complete | TravelledToPlainsOfVastiri | HoodedMentor option 8: EnableWaypoint(G2_1), AreaTransitionTo(G2_1) with T and L; entering G2_1 grants it | client | works (tests: the travel east activates the Vastiri waypoint and travels when Act 2 is served). It arrives at the dock, by the way in from Act 1, not at the caravan's waypoint 320 cells away: inferred from steps 121 and 120, not seen in the official game |
| – | Reward | offer TheIronCount (Uncut Support Gem, level 15) | – | none | not given: no NPCTalk row offers it, no other readable 1.0 table refers to it and Quest.NormalReward is empty; web:poe2wiki.net "Level 1 Uncut Support Gem" (older), poe2db.tw "Uncut Support Gem (iLv15)", neither who gives it |

### Act 1 gates

| Gate | Rule (data) | Server | Status |
|---|---|---|---|
| Camp → Clearfell (G1_2) and the Grelwood areas | WorldAreas RequiredFlags MillerDefeated | granted on entering the camp | works (data) |
| Grim Tangle → Cemetery (G1_7) | RequiredFlags UnaGrimTangleOpenRoots; the roots blockers until GrimTangleRootsUnblocked | blockers sent (O) | **fixed** |
| Cemetery → arena | the memorial gate blockers until GraveyardKeysUsed | sent (O) | **fixed** |
| Cemetery arena → Hunting Grounds (G1_11 …) | RequiredFlags BitterGuyDestroyed + GraveyardKeysUsed; the exit gate until BitterGuyDestroyed | sent (B or K) | **fixed** |
| Ogham Village → Manor (G1_14, G1_15) | RequiredFlags ExecutionerSlain; the client hides the exit in the Executioner's arena (`hide_teleports`, PORTING-POE2.md) | his death shows it (`FixedStates`); on a later visit it is walked into (`InstanceSessionPoe2.ArenaExits.cs`) | **fixed**: hidden after two kills, named and clicked after the change (live 2026-12-29) |
| Root Hollow (G1_10) | RequiredFlags IronCountKilled | – | works (data) |
| Waypoints | an area's waypoint activates when walked up to; the World panel lists the activated ones | `InstanceSessionPoe2.Quests.cs` | works (live, wave 27) |
| Note | entering an area grants its RequiredFlags (`Poe2LaterQuests.Granted`, for characters Auth drops in): an exit the client lets through skips the steps those flags stand for. The blockers above are what holds a player back in the official game too | | open: whether the official server refuses a transfer into an area whose RequiredFlags the character lacks is not in the client files |

## Act 2 (L; not seen live)

### Earning Passage (Quest 16, CaravanRescue)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 120 | Speak to the Hooded One | Visited-G2_1 | entering G2_1 | client | works (data) |
| 119 | Find a caravan | HoodedOneDockA2Intro | HoodedMentorDock option 0 | client | works (data) |
| 118 | Hyenic raiders | MarakethMysticVastiriOutskirtsIntroHeard | MarakethVastiriOutskirts option 0 | client | works (data) |
| 117, 116 | Rathbreaker seen / defeated | RathbreakerSeen, RathbreakerDefeated | his fight and death, B + L | client | works (tests: `Act2And3QuestsPoe2Tests`) |
| 115 | Enter the caravan | …ArduraCaravanUnlocked | MarakethVastiriOutskirts option 1 | client | works (data) |
| 114 | Complete | Visited-G2_town | entering | client | works (data) |

### The Trail of Corruption (Quest 17, OpenTheDesertGates)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 163, 162 | Boarded; speak to the Hooded One | Visited-G2_town, HoodedOneA2OurNextMoveOneSeen | entering; HoodedMentorCaravan option 0 | client | works (data) |
| 161, 160 | Consult Asala; scouts | CaravanMatriarchSeen, AsalaA2PursuingTheBeastSeen | Asala's met flag / option 0; MatriarchCouncil option 2 | client | works (data) |
| 159, 150 | The Halani Gates closed | LockedGateSeen | Risu option 1 (RisuCaravan / RisuCouncil); the Halani Gates' `2_3a/Objects/LockedGateProximityTrigger` marker, M | client; marker: client names + web | works (data); the sighting **fixed** 2026-12-05 |
| 158–155 | Mawdun Quarry, Mine | AsalaClosedGatesChatSeen, Visited-G2_10 / G2_10_2 | MatriarchCouncil option 6 / 23; entering, by the crane (`2_10_1/Objects/QuarryCrane_ExitPortal`, an own AreaTransition component instead of the usual base type) | client | works (data; tests: the campaign played over the installed data). A2FoundryEntranceSeen (156): coming near the crane (`Poe2QuestMarkers`, our choice) |
| 154, 153 | Rudja seen / defeated | RudjaFoundrySeen, RudjaFoundryDefeated | his fight and death, B + L | client | works (tests: quest bosses set seen and kill flags) |
| 152, 151 | Question the defector | DefectorTalkedToAtGates | Risu option 0 script, once his cage (`2_10_2/Objects/RisuCage`) is opened after Rudja's death; the caravan's Risu (`RisuCaravan`, `RisuCouncil`) appears with this flag (`Game_POE2_RISU_FREED_FIRST`; the journal's state 153 brings the defector back to the caravan with it) | client; ours: when he appears, read from the journal | works (tests) |
| 149–147 | Traitor's Passage | RisuRevealedTraitorsPassage, AsalaResponseAboutBurialSpiresSeen, Visited-G2_2 | Risu option 2; MatriarchCouncil option 8; entering | client | works (data) |
| 146–143 | The Halani Gates' mechanisms | Visited-G2_3; G2_3FirstGateOpened, …SecondGateOpened, …ThirdGateBrokenSeen | entering; click on `Gates_Switch`; coming near `Gates_Switch2` (no interaction of its own); coming near `G2_3_Gate3Trigger`, a named point of `boss_endcap.arm` (the pairing by its name; its radius is ours) | client (first), ours | works (tests); the caravan's drive and the third gate are not served. The gates' order and conditions: [poe2-halani-gates.md](poe2-halani-gates.md) |
| 142, 141 | Jamanra; the sandstorm | OpenTheDesertGatesSeenBoss, DesertSandstormSeen | his first fight (`Poe2LaterQuests`), B + L; DesertSandstormSeen also at the `2_3/Objects/SandstormProximityTrigger` marker, M | client; marker: client names + web | works (tests); the marker **fixed** 2026-12-05 (QuestStates 141 "You have found a desert sandstorm"). It stands in the canyon behind the arena, whose way opens with his death (`Poe2ScriptedWays`; inferred, not seen in the client yet). Until then his death sets DesertSandstormSeen as well |
| 140, 139 | Recreate the Horn | ZarkaHornQuestGiven, AsalaA2HornOfVastiriQuestGiveSeen | granted entering Keth / the Badlands / the Valley; MatriarchCouncil option 11 | client | works (data) |
| 138 | Everything provided | EyeOfTheTitanUsed, EssenceOfTheWaterGodUsed, MastodonTusksUnavailable | Zarka's QuestReward options 19–21 (the items handed over) | client | works (tests: giving Zarka the flame ruby) |
| 137 | The Horn | AncientGateKeyHeld | the key's held flag (Zarka's direct offer) | client | works (data) |
| 136 | Back in the sandstorm | InSandstormTown | the caravan going to its stop 3, G2_3s, which is no level: the player stays aboard (`Poe2Travel.StaysAboard`). The client sends that stop for the gates' pin while AncientGateKeyHeld is held (`0x141815a90`) | client; ours: when it goes | works (tests); the caravan's `2_town/Objects/ClearSandstorm` is sent from this flag on. The flag goes when the caravan drives on or is entered at another stop (`Poe2Travel.Caravan.FlagsLeft`), InQuarry likewise: inferred from the map table's "Travel to the Sandstorm", offered without the flag only. In the storm nobody leaves on foot: a click on the way out drawn at the entry is refused, and none is made on a later entry. Open: whether the client shows a way out there |
| 135 | The sandstorm dispelled | SandstormHornUsed | a click on ClearSandstorm with InSandstormTown and the horn (AncientGateKeyHeld); the horn goes. Also granted entering G2_8 / G2_9 | client | works (live: the storm fades 2 s after the click); the click sets SandstormHornBeingUsed too, its state visible 0, which takes the label "Sound the Horn" away. Its client Function `ClearTheSand` only shows the marker and is not called. The light stayed dim for 30 s; no file names a cause |
| 134–131 | Deshar, the Spires | MatriarchSpiresGossipSeen, Visited-G2_8 / G2_9_1 / G2_9_2 | MatriarchCouncil option 16; entering | client | works (data) |
| 130–128 | Jamanra flees; Tor Gul | PerennialKingFleeSeen, GiantSkeletonSnakeBossSeen / …Defeated | the fights, B + L | client | works (tests) |
| 127, 126 | The Dreadnought | MatriarchGrantedArea_G2_12_1, Visited-G2_12_2 | MatriarchCouncil option 18; entering G2_12 | client | works (data) |
| 125, 124 | Defeat Jamanra | PerennialKingFinalSeen, A2PerennialKingSlain | the final fight and death, B + L | client | works (tests) |
| 123 | Going the wrong way | EndOfA2GoingWrongWay | coming near the camp's `CaravanBlocker` with A2PerennialKingSlain | ours | works (tests) |
| 122 | Speak to the Hooded One | HoodedOneA2Revealed | HoodedMentorReveal options 3 / 4. Options 0–2 open his dialogue again by themselves (`TriggerInteraction`, after 4 s, 6 s and at once); the client keeps him from being clicked in between | client; ours: a player who left half way is spoken to again when he comes near | works (tests) |
| 121 | Complete | TravelledToAct3 | granted entering G3_1 | client | works (data) |

### The City of Seven Waters (Quest 18, BurnTheWaterGoddess)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 185–182 | Keth, the Lost City, the Shrines | AsalaA2HornOfVastiriQuestGiveSeen, Visited-G2_4_1/2/3 | MatriarchCouncil option 11; entering | client | works (data) |
| 181, 180 | Azarian seen / killed | ForsakenSonSeen, ForsakenSonKilled | his fight and death, B + L | client | works (tests: quest bosses' flags) |
| 179 | Her plea | WaterGoddessPleaMade | the Water Goddess' options 2 / 3 | client | works (data) |
| 178, 177 | Burn her; the Essence | WaterGoddessBurned, WaterGoddessEssenceDropped | the Everburning Cinders' click (`QuestObjects/Four_Act2/WaterGoddess_BurnInteract`, the room line of G2_4_3; transitioned, so targetable, with WaterGoddessPleaMade), O + L | client (the object) + web (what it sets) | **fixed** 2026-12-05, again 2026-12-26 (tests: `QuestMarkersPoe2Tests`: an Essence left behind falls again, on walkable ground); "Witness the Water Goddess being put to rest" lasts as long as she burns; open: how she looks, and whether it can be picked up in the real shrine (not seen live). `WaterGoddess_Fire` is placed by nothing |
| 176 | Return to the caravan | EssenceOfTheWaterGodHeld | the Essence's held flag (it drops by the cinders) | client | works (data) since 2026-12-05 |
| 175, 174 | Reward | EssenceOfTheWaterGodRewardSeen / …Taken | Zarka option 20; the offer | client | works (data) |

**The burning** (build 27491293; `Poe2LaterQuests.GoddessBurn`). The tracker and her options' script speak of the
Everburning Cinders (`QuestObjects/Four_Act2/WaterGoddess_Fire`), but none of 24 generated Buried Shrines levels places
them. Each places one `QuestObjects/Four_Act2/WaterGoddess_BurnInteract` ("Ignite the Goddess") on the goddess instead, a
room line of `2_4_2/Rooms/Unique/boss_01.arm`.

- From the files: the object is not targetable until it transitions, and its interaction distance is 32. The goddess'
  `burned` state plays `burn_01` (10 s) and leaves her charred; she stands on an altar, 25 cells from walkable ground.
- Ours: her plea transitions the object; the click sets WaterGoddessBurned and removes it; the Essence falls when `burn_01`
  ends, on the first walkable cell from her towards the player, once they are within 50 cells, and sets
  WaterGoddessEssenceDropped. An Essence never picked up falls again on a later visit; one the character has had does not.
- Open: `drop_item` and `late` of her states and the `WaterGoddessFailed` object beside her are not used. The level's tiles
  place her twice on one cell (WaterGoddessUnnamed, WaterGoddessNamed) and both are served; no file says when one replaces
  the other.

### A Theft of Ivory (Quest 19, StealTheMastodonTusks)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 193–191 | The Badlands, the Bone Pits | AsalaA2HornOfVastiriQuestGiveSeen, Visited-G2_5_1 / G2_5_2 | option 11; entering | client | works (data) |
| 190, 189 | Ekbab and Iktab | MastodonTusksBossSeen, MastodonTusksBossKilled, BonePitsNecromancerBossKilled | their fights and deaths, B + L | client | works (tests: quest bosses' flags) |
| 188–186 | The Tusks to Zarka; reward | MastodonTusksHeld, …RewardSeen, …RewardTaken | the drop's held flag; Zarka option 21; the offer | client | works (data) |

### A Crown of Stone (Quest 20, PryTheFlameRuby)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 173, 172 | The Valley of the Titans | AsalaA2HornOfVastiriQuestGiveSeen, Visited-G2_6 | option 11; entering | client | works (data) |
| 171 | The Ancient Seals | TitanValleySealActivated | coming near one of `2_6/Objects/AncientSeal1–3Title` | ours: no client file names the flag, one seal is enough | works (tests); the seals are not served |
| 170, 169 | The Titan Grotto | TitanGrottoEntranceOpen, Visited-G2_7 | coming near `TitanValleyQuestController` with a seal activated (ours), granted entering G2_7; entering | client | works (data); the grotto is reachable without the seals |
| 168, 167 | Zalmarath | FlameRubyBossSeen, TitanQuestBossKilled | the Rite of Flame fight and death, B + L | client | works (tests: quest bosses' flags); the altar that invokes the Rite is not served |
| 166–164 | The Flame Ruby; reward | FlameRubyHeld, EyeOfTheTitanRewardSeen / …Taken | held flag; Zarka option 19; the offer | client | works (tests: giving Zarka the flame ruby) |

### Act 2 gates

| Gate | Rule (data) | Status |
|---|---|---|
| The caravan's stops | WorldAreas RequiredFlags (RisuRevealedTraitorsPassage, ZarkaHornQuestGiven, SandstormHornUsed, GiantSkeletonSnakeBossDefeated …); a click on the Desert Map (`2_town/Objects/MapTable`) opens the World panel in its caravan mode (S→C `0x98` kind 0, the table, 1), whose pins send C→S `0x143` (`Poe2Travel`); the lines spoken on departure are not played. The stop taken is saved with the character (`Poe2CaravanStop`, the stop's area; `set_caravan_stop`): the way out leads there, unless the player comes back from another stop's area | works (tests; the mode from the client's code) |
| The caravan's ramps | `2_town/Objects/CaravanBlocker` (block CaravanStopping), `CaravanBlocker2` (unblock A2PerennialKingSlain), `CaravanUnblocker` (block_all Visited-G3_1), object_size 10, all at (386, 351) across the side ramp: open from A2PerennialKingSlain until Visited-G3_1, the way down to the Hooded One. They are `no_serialise` without `server_only`, so the client makes them itself and the server must not send them. The side ramp leads down to the Hooded One's reveal ((378, 800)); MiniQuestStates row 13 ("Sin Reveal") has the same two flags | works with `Game_POE2_LATER_ACTS=1` (tests; seen live on 1.0): the server's walk stops at them (`Poe2QuestBlocking.ClientMade`) and never sends them; the way out to the parked stop is always the council ramp's. The client draws the ramp lowered only in MiniQuestStates row 13's scene: the server names it in `0x1e` and `0x134` (seen in our lab on 2026-12-27; `Game_POE2_TOWN_SCENE=0` leaves it out). CaravanStopping is never set ([poe2-client-messages.md](poe2-client-messages.md), the caravan's stop travel). A town served from a capture has no blockers |
| The Halani Gates (G2_3) | the gate mechanisms and their blocker doors (`Gates/BlockerDoor`): two on the bridges ([poe2-halani-gates.md](poe2-halani-gates.md)) | the first two open by their switches; the third gate and the caravan's drive are not served. The way into the canyon is hidden in Jamanra's arena until he flees (`hide_teleports`, PORTING-POE2.md, "Eight later arenas"): his flight shows it, not seen live |
| The Titan Grotto (G2_7) | RequiredFlags TitanGrottoEntranceOpen (the seals) | open: granted on entering |

## Regenerating

```bash
python scripts/re/poe2/quest_audit.py             # Act 1 and Act 2 (Quest rows 0–25)
python scripts/re/poe2/quest_audit.py 7,10        # chosen Quest rows
python scripts/re/poe2/quest_audit.py --markdown 26,28   # as table rows with Source and Status (poe2-quests-act3-4.md)
python scripts/re/poe2/web/quests_web.py           # the poe2wiki.net / poe2db.tw pages into data/web (cached; --offline)
```

It reads `data/poe2/server-objects*.json`, `quest-objects.json`, `quests.json`, `bosses*.json` and the PoE2 server code's
string literals, and needs `POE2_BUNDLES` for QuestStates / QuestFlags. Rerun `quest_objects.py` first for the 2026-12-04
types (`QUEST_OBJECTS_OUT` writes elsewhere to compare).
