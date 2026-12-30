# PoE2 Act 3, Act 4 and interlude quests, step by step (Steam build 26744644)

> **Build:** the addresses, table rows and wire ids on this page are for Steam build 26744644 (0.5.5) unless a line
> names another build. Check them on 1.0 before use: [message ids](poe2-client-messages.md), [1.0 notes](poe2-1.0.md).

Every step of the Act 3, Act 4 and interlude quests (the main quests and the side quests with steps; Quest rows 26,
28–37, 39–43, 86–89, 91–97) as the client's QuestStates table lists them, the flag each needs, what sets it on our
server, where that fact comes from and its status. Acts 1 and 2 are in [poe2-quests-act1-2.md](poe2-quests-act1-2.md),
which explains how the tracker picks a step; the overview is [poe2-quests.md](poe2-quests.md). All of Act 3, Act 4 and
the interludes is served only with `Game_POE2_LATER_ACTS=1` (**L**), and none of it has been seen live.

The tables are generated (`python scripts/re/poe2/quest_audit.py --markdown <rows>`, from the server data files and the
PoE2 code's string literals; rerun after a change) and one line is written per flag a step needs ("″": the same step).

- **Source**: `client` (an NPCTalk option of a served NPC, an area's FlagOnEntered or the flags entering it grants, a
  quest item's held / used flag, an offer's QuestFlag, a boss's kill flag), `client names + web` (a quest marker,
  below), `server code` (a rule in the server's code: the Act 2/3 bosses' seen and kill flags of `Poe2LaterQuests`,
  the caravan's stops), `none`.
- **Status**: `works (data)` (a generic mechanism with tests on other rows), `works (marker, tests)`
  (`QuestMarkersPoe2Tests`), `works (code)`, `open` (nothing sets it; the tracker skips the step, and an NPC option
  that needs the flag stays hidden).

## What the gap fill added here (2026-12-05)

| Change | Steps | Evidence | Switch |
|---|---|---|---|
| Quest markers (`Poe2QuestMarkers`, see [poe2-quests-act1-2.md](poe2-quests-act1-2.md)) | Act 3: G3_Town_Water_Seen (Ziggurat Encampment `Four_Act3/TownWaterSeen`), AggoratEntranceSeen (The Drowned City `3_8/AggoratProximityTrigger`), AggoratEntranceSeenPast (Utzaal `3_14/AggoratProximityTrigger`), AlvaG3GeneratorsSeen (Jiquani's Sanctum `3_6_2/GeneratorSeen`). Act 4: VolcanicWarrensEntranceSeen (radius 80, the marker's own client trigger), JourneysEndEntranceSeen, HeartOfTheTribeEntranceSeen. Interludes: AltarToTheFirstOnes-, Blackwood-, Holten-, HoltenEstate-, GalaiGates-, PoolsOfKhatal-, SelKhariSanctuary-, KriarVillage-, HowlingCavesEntranceSeen, P2_1TowerEntranceSeen, SkullmawStairwayEntranceQuestFlag | Each marker's name (`…EntranceQuestFlag` / `…ProximityTrigger`, server_only, no data) against the QuestStates step that needs the flag ("Enter the Volcanic Warrens." …); `SkullmawStairwayEntranceQuestFlag` is a QuestFlags row of the marker's own name. web:poe2wiki.net walkthroughs. Radius 50 (ours) unless the files give one | **M** `Game_POE2_QUEST_MARKERS` (on) + L |
| A quest item's own reward flag (QuestItems QuestFlagUsed) | Servi's potions (SnakeLadyPotionUsed1–3: +25% stun threshold / +30% ailment threshold / +25% mana regeneration), the Halls of the Dead tattoos (Tattoo1Used … Tattoo3_2Used: +5 attribute or +5% resistance), Tribal Medicine's totems (Act4KaomTotemUsed, Act4RakiataTotemUsed) | Client: QuestItems QuestFlagUsed and QuestStaticRewards; web:poe2wiki.net "Quest reward" and poe2db.tw `/us/Act` list the same choices | always (rerun `quests.py`) |

## Permanent rewards (QuestStaticRewards) in Acts 3–4 and the interludes

The flags whose QuestStaticRewards row grants points or stats, and what sets them. The rewards' amounts are the
client's; the web pages (web:poe2wiki.net "Quest reward", web:poe2db.tw `/us/Act`) were used to find the gaps and
agree with the client where both have a value. The interludes' (Interlude…, QuadrillaBossDropUsed) are not obtainable in 1.0: its WorldAreas has none of
their areas (build 27491293; Act 4's town leads straight to G5_1), and Maxroll says 1.0 removed them. The flags are still in the client.

| Reward flag | Grants (client) | What the web says gives it | Set on our server | Status |
|---|---|---|---|---|
| SnakeLadyPotionUsed1–3 | +25% stun threshold / +30% ailment threshold / +25% mana regeneration | deliver the Corpse-snake Venom to Servi, one of three | using the chosen potion (QuestFlagUsed) | **fixed** (rerun quests.py) |
| Tattoo1Used, Tattoo2Used, Tattoo3Used, Tattoo1_2Used, Tattoo2_2Used, Tattoo3_2Used | +5 Dex / Int / Str or +5% lightning / cold / fire resistance | the ancestral tattoos of the Halls of the Dead | using the chosen tattoo (QuestFlagUsed) | **fixed** (rerun quests.py) |
| Act4KaomTotemUsed, Act4RakiataTotemUsed | 30% increased Armour, Evasion and ES / the Rakiata set | Tribal Medicine, one of two | using the chosen totem (QuestFlagUsed) | **fixed** (rerun quests.py) |
| SoulCoreConsumableUsed | +10% fire resistance | Blackjaw, the Remnant | the item's used flag | works (tests): Blackjaw drops it |
| SerpentClanCasterBossDropUsed | 2 + 2 points | Mighty Silverfist | the item's used flag | works (data) |
| SpiritDraught2Used, GemcrustSkullUsed | +30 / +40 spirit | Ignagduk, the Bog Witch: +30; the Blighted Revulsion, Blighted Crypt: +40 | the items' used flags (SpiritDraught2, SpiritDraught3) | works (tests): each drops its own; the Revulsion's fight is partly ours (PORTING-POE2.md, "Open, later acts") |
| SacrificialHeartDestroyed | 2 + 2 points | Aggorat: sacrifice the Sacrificial Heart at the altar | the second click, with the dagger from the room's chest | works (tests) |
| G4_1_1-DigestedSulphitePotionUsed | +10% lightning resistance | The Blind Beast | the item's used flag | works (data); the offer Act4KillGoblinBeast (the potion) has no NPCTalk row (open) |
| A4BlindBeastSkillBookUsed, A4Tattoo4Used | 2 + 2 points | Dark Mists; the Trial of the Ancestors (Hinekora) | the items' used flags | works (data) |
| NavaliCorpseActivated | 5% increased maximum mana | Navali's Rest, Eye of Hinekora | a click on her body (NavaliCorpse) | works (tests) |
| JusticeScaleActive1 / 2 | 30% increased life / mana recovery from flasks | the Goddess of Justice, Abandoned Prison | her window's choice (C→S `0x2d6`), exchangeable | works (tests); the window shows the one in use with `Game_POE2_RELIC_NODE` (on) |
| MedicineWomanConsumableUsed | 5% increased maximum life | – (no item names it) | – | open |
| InterludeP2_1TitansHeadUsed | 5% increased maximum life | The Khari Crossing, Molten Shrine | the item's used flag | not obtainable in 1.0 |
| InterludeP2Sekhemas_01–07 | one of seven (+5% resistances, 3% movement speed …) | Qimah, Kochai's Pillar | – | not obtainable in 1.0 |
| InterludePart2SkillBookUsed, IceTusksSkillBookUsed, InterludeFrozenPrisonerBossSkillBookUsed, QuadrillaBossSkillBookUsed, InterludeFinalSkillBookUsed | 2 + 2 points | the interlude bosses' books (the web lists Oswin, Akthi and Anundr, the Abominable Yeti, and all interludes done) | the items' used flags | not obtainable in 1.0 |
| QuadrillaBossDropUsed | +10 strength | – | the item's used flag | not obtainable in 1.0 |
| PoEM_ACT3_CutsceneComplete | −30% to all resistances and chaos resistance | – | – | open: the act penalty flag; the combat rules apply the elemental penalty by area level already (wave 104), the chaos part is not served |

## Hammer hand-in and Trials of Chaos (1.0.1)

The four Oswald variants mark both the boss topic and the hammer hand-in with the same delivery flag.
The boss topic must not deliver a hammer or unlock a reward. The actual hand-in checks inventory before
running the bench script. See Act2And3QuestsPoe2Tests and ReforgingPoe2Tests.

The campaign simulation includes the Chimeral Wetlands encounter's key when trial routes are enabled.
The key alone is not credit for the trial. The actual challenge and reward checks live in ChaosTrialTests.

## Island rewards and local prompts

The 1.0.1 quest rows have no speaker for the Scourge, Siren or Prisoner offers. Our local pickup point is the
Hooded One in Kingsmarch after the regular dialogue, one offer per new interaction. This uses the existing
reward window and requires the matching kill and an unclaimed offer. Cancelling keeps the offer available.
This choice of speaker is unconfirmed. The generic gem rows and the Blind Beast potion are not handed out here.

The Prisoner fight shows the ballista instruction (1.0.1 QuestStates 433) only during a lever opportunity.
A hit, timeout, fight reset or a new area session removes the prompt.

## Rewards without a client dialogue row

QuestRewardOffers rows no NPCTalk row names (client): GraveyardFight, TheIronCount (Act 1; see
[poe2-quests-act1-2.md](poe2-quests-act1-2.md)), Act4KillGoblinBeast (the Sulphite Potion), Act4ScourgeSkies (four
rings), Act4KillSiren (an uncut skill gem), Act4KillPrisoner (three amulets) and Act4GenericGemReward1–4 (an uncut
skill gem each). poe2db.tw's quest table (web:poe2db.tw `/us/Quest`) lists each with these items (Shrike Island
"Ruby Ring (iLv45) … Uncut Skill Gem Level 12 (iLv48)"): it reads them from the same table and shows no giver either.
Open: who hands them over (likely the boss's death or an NPC's generic reward option on the real server; no file says).

## Still open (by kind)

- **Summon points of Acts 3–4**: `Act4DannigSummonedTreasureIsland` (4_13) is not served. The Hooded One's four `…Summon` types have no
  point in the rooms: he comes to the middle of the boss's room with its death and leaves after the talk about the piece the
  character has by then (`Poe2QuestObjects.PieceMentors`; ours). The others are served (`Poe2QuestObjects.Summons`); their allies
  are there at once, the way out of the portal (their `Emerge` action) is not played.
- **A town's destinations keep their WorldAreas RequiredFlags** (`Poe2Travel.Gate`, the town's waypoint and world map): Arastas needs
  G4CaptainSpearPiecesAcquiredSeen, the talk after the weapon pieces. Ours: a character that has been in the area, behind it or in a later
  act is let through without the flag. Open, for the server never sets their flags, so travel is let through and logged:
  ExpeditionSubArea_Kalguur_Act2 (the three ExpeditionQuest...Complete flags of Act 2's Expedition quests, not built) and G2_11 (NEVER_SET).
- **The ambush in the church of Arastas**: played as a test like the Karui's (`Poe2ArenaTests`: the soldiers, casters and officer named
  `…ChurchAmbush`, from the church's spawners, once the commotion is heard; numbers and order ours). Not served: the preacher's
  walk and the force field (`ChurchForceFieldDoor`, `TwilightOrderBarrierSegment`), whose step comes with the ambush.
- **Machine and lever quests**: Jiquani's Machinarium has no item for its small and medium Soul Cores (QuestItems) and no known object
  for them, so the small one is had at a `VaalKeyGem` marker, the altar's click opens the door, and each generator runs once the
  player comes near its marker (`Poe2QuestMarkers.Generators`; ours). The Titan Valley's seals and the caravan at the Halani
  Gates are not served either; their steps come at the markers ([poe2-quests-act1-2.md](poe2-quests-act1-2.md)).
- **Boss "seen" / "just now" flags of the interludes** (ThaneAndLadySeen, P3_7BossSeen …): not set. Those of Acts 4 to 6
  in 1.0 are (`Poe2LaterQuests.Bosses`: seen at the fight's start, the kill flag at the last form's death). When the real
  server clears a "…JustNow" flag is not known: they stay set. The Blighted Crypt's second boss (the Blighted Revulsion,
  QuestStates 655–657) is not served.
- **Plunder's Point** (G4_13; The Runeseeker from row 479 on): the four torn maps lie where the levels put them (the Isle of Kin
  and Kedge Bay as chests; Whakapanu's `MapPieceChestSpawner` and Shrike Island's `MapPieceNest`, whose Preload names the chest),
  Dannig takes them and the captain opens the island's pin. There the expedition (explosives, detonator, the door of the
  Deserted Post) is the league's mechanic, which is not served; the way back is the map.
- **Areas nobody enters**: "[DNT] Ship" (G4_ship), "[DNT-UNUSED] Precursor Forge" (G4_12), "[DNT-UNUSED] Ice Cistern" (G5_3_2),
  "[DNT] Endgame Transition" (G6_7) and the Library of Kamasa (G3_15: no connection, its access flag is NEVER_SET).
- **Trials** (SanctumAscendancyTrialBegun, AscendancyDevice1Used, HaveAscendancy): the Trial of the Sekhemas and the
  Trial of Chaos are served as [local routes](poe2-trials-local.md); `Game_POE2_ASCENDANCY=1` sets an ascendancy by command (wave 101).
- Steps with a marker-like name and no marker in the rooms: Act4SingingCavernsEntranceSeen,
  Act4SolitaryConfinementEntranceSeen (Abandoned Prison has `IzarosPrisonProximityTrigger`, whose QuestFlags namesake
  is `VisitedIzarosPrisonAudio`, an audio flag, so it is not paired), HallsOfTheDeadEntranceSeen, RavineEntranceSeen.

## The steps

### Legacy of the Vaal (Quest 26, SearchForTheVaalRepository)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 291 | Speak to the Hooded One about what do to next. | Visited-G3_1 | enter:G3_1 | client | works (data) |
| 290 | Only one seat of Vaal civilisation remains unlooted: the Sunken City of Utzaal. Explore… | MetHoodedOneSandsweptMarsh | later:HoodedMentorSandsweptMarsh#0; later:HoodedMentorSandsweptMarsh#0 script | client | works (data) |
| 289 | You have found a group of treasure hunters already camped on a ziggurat in the middle o… | Visited-G3_town | enter:G3_town | client | works (data) |
| 288 | The Sunken City of Utzaal appears to live up to its name. Ask the Hooded One about pote… | G3_Town_Water_Seen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 287 | The Sunken City of Utzaal appears to live up to its name. Ask the Hooded One about pote… | G3_TownAlvaIntroduction | later:AlvaZigguratEncampment#0; later:AlvaZigguratEncampment#19 | client | works (data) |
| 287 | ″ | OswaldG3IntroSeen | later:OswaldIntro#0; later:OswaldIntro#0 script | client | works (data) |
| 286 | Somewhere in the region are canals that could potentially be used to lower the water an… | MentorG3WaterLevelSeen | later:HoodedMentorZigguratEncampmentWater#0 | client | works (tests) |
| 285 | Somewhere in the region are canals that could potentially be used to lower the water an… | Visited-G3_3 | enter:G3_3 | client | works (data) |
| 284 | You have discovered a stone altar that seems to be a control mechanism for a canal. Sum… | G3_2_2EntranceSeenNoCrystal | Poe2QuestMarkers: coming near the summon point | ours: the event | works (marker, tests) |
| 283 | You have discovered a stone altar that seems to be a control mechanism for a canal. Ask… | SummonedAlvaWaterways | the point's click (`Poe2QuestObjects.Summons`) | client: its .ot | works (tests) |
| 282 | The stone altar in Infested Barrens requires a large Soul Core for power. Ask Servi if … | AlvaG3TheSearchSeen | later:AlvaWaterwaysSummon__#0 | client | works (playthrough) |
| 281 | Servi has told you the tale of a ruin where a large Soul Core might be found. Find the … | ServiG3TheSearchSeen | later:ServiZigguratEncampment#10; later:ServiZigguratEncampmentAfterTimePortalEntered#10 | client | works (data) |
| 280 | Servi has told you the tale of a ruin where a large Soul Core might be found. Search fo… | Visited-G3_5 | enter:G3_5 | client | works (data) |
| 279 | A massive beast seems to be guarding the entrance to the Machinarium. Defeat it. | ChimeralWetlandBossSeen | Poe2LaterQuests | server code | works (code) |
| 278 | You have defeated the Machinarium's guardian chimera. Enter the facility. | ChimeralWetlandsBossDefeated | Poe2LaterQuests | server code | works (code) |
| 277 | You have found an ancient Vaal facility. Search within for a large Soul Core. | Visited-G3_6_1 | enter:G3_6_1 | client | works (data) |
| 276 | You have discovered another stone altar. Summon Alva for advice about how to activate it. | AlvaG3MachinariumSummonAllySeen | Poe2QuestMarkers: coming near the summon point | ours: the event | works (marker, tests) |
| 275 | You have discovered another stone altar. Ask Alva for advice about how to activate it. | AlvaG3MachinariumSummonAllySummoned | the point's click (`Poe2QuestObjects.Summons`) | client: its .ot | works (tests) |
| 274 | Your way is blocked by a massive stone door. The operating mechanism requires a small S… | AlvaG3MachinariumSeen | later:AlvaMachinarium1Summon_#0 | client | works (playthrough) |
| 273 | You have found a small Soul Core. Take it to the Stone Altar to proceed deeper into the… | SmallSoulCoreHeld | coming near a `3_6_1/Objects/VaalKeyGem` | ours | works (tests) |
| 272 | You have found a small Soul Core and opened the door of the Machinarium. Proceed deeper… | UpperMachinariumDoorOpen | granted:G3_6_2 | client | works (data) |
| 271 | You have found Jiquani's Sanctum. Explore it in search of the large Soul Core. | Visited-G3_6_2 | enter:G3_6_2 | client | works (data) |
| 270 | You've found a mysterious symbol on the floor. Summon Alva to learn more about what is … | AlvaG3_6_2SummonAlvaSeen | Poe2QuestMarkers: coming near the summon point | ours: the event | works (marker, tests) |
| 269 | You've found a mysterious symbol on the floor. Speak to Alva to learn more about what i… | AlvaG3_6_2SummonAlvaSummoned | the point's click (`Poe2QuestObjects.Summons`) | client: its .ot | works (tests) |
| 268 | To retrieve the large Soul Core you need, Alva has advised you that you must find two m… | AlvaG3GeneratorsSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 267 | The Large Soul Core near Alva is now retrievable. Collect it. | MachinariumAll3GeneratorsActive | Poe2QuestTriggers.Implied: both generators' flags, each by coming near its marker | ours | works (tests) |
| 266 | Defeat Zicoatl, Warden of the Core to obtain the Large Soul Core. | MachinariumBossSeen | Poe2LaterQuests | server code | works (code) |
| 265 | You have defeated Zicoatl, Warden of the Core. Pick up the Large Soul Core. | MachinariumBossDefeated | Poe2LaterQuests | server code | works (code) |
| 264 | You have retrieved the large Soul Core. Return to Jungle Ruins and activate the Stone A… | VaalCrystalHeld | held:VaalSoulGem | client | works (data) |
| 263 | You have gained access to The Matlan Waterways. Enter the area, find the control mechan… | G3_2_2EntranceOpened | the Stone Altar (`3_2_1/Objects/WaterwaysUnlockControl`), clicked with VaalCrystalHeld; used:VaalSoulGem; granted:G3_2_2 | client | works (tests) |
| 262 | You have gained access to The Matlan Waterways. Find the control mechanisms and drain t… | Visited-G3_2_2 | enter:G3_2_2 | client | works (data) |
| 261 | You have lowered the water and revealed the Sunken City of Utzaal. Return to town and g… | WaterLevelLowered | the last lever (`3_2_2/Objects/WaterLevelLever_FinalLever`), at the click | client: the lever; ours: which event sets the flag | works (tests); the lever's own movement (the .ot's server part plays it) is not sent (open) |
| 260 | The entrance to the Temple of the Sun God is locked. Search for a key in the Aggorat be… | AlvaG3BarrierQuestSeen | AlvaTownFollow option 0, whose script also opens the way to G3_8 below the stairs (`3_town/Objects/SunkenCityEntrance`, `Poe2ScriptedWays`); entering G3_8 or G3_11 grants it too | client | works (tests) |
| 259 | The entrance to the Temple of the Sun God is locked. Search for a key in the Aggorat be… | Visited-G3_8 | enter:G3_8 | client | works (data) |
| 258 | You have found the entrance to Aggorat. Enter it and seek out a key to unlock the entra… | AggoratEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 257 | Explore Aggorat in search of a key to unlock the entrance to the Temple of the Sun God. | Visited-G3_11 | enter:G3_11 | client | works (data) |
| 256 | You have found the Queen of Filth. Defeat her as she may contain the key you are lookin… | QueenOfFilthSeen | Poe2LaterQuests | server code | works (code) |
| 255 | You have defeated the Queen of Filth and she has dropped a Temple Door Idol. It looks l… | QueenOfFilthDefeated | granted:G3_12 | client | works (data) |
| 254 | You have found a key to the Temple of Kopec underneath the treasure hunter encampment. … | ZigguratDoorKeyHeld | held:ZigguratDoorKey; it falls at the BossLootProxy of the Queen's room, she stands out of reach | client | works (data) |
| 253 | You have shown the Temple Door Idol to Alva. She wants you to open the door to the Temp… | AlvaG3ZigguratDoorKeySeen | later:AlvaZigguratEncampment#14; later:AlvaZigguratEncampmentAfterTimePortalEntered#14 | client | works (data) |
| 252 | You have used the key to open the entrance to the Temple of Kopec. Enter it and seek ou… | G3_12EntranceOpened | a click on the town's SunkenDoor with ZigguratDoorKeyHeld; used:ZigguratDoorKey; granted:G3_12. The way behind the door opens with it (ZigguratEntranceUnlocked, LowerDoorTransition.ot; set by no client file: our choice) | client | works (tests) |
| 251 | You have finally gained access to the Temple of Kopec. Explore it in search of the Vaal… | Visited-G3_12 | enter:G3_12 | client | works (data) |
| 250 | Defeat Ketzuli, High Priest of the Sun. | SunWorshipperBossSeen | Poe2LaterQuests | server code | works (code) |
| 249 | Alva may have an interest in what happened in the Temple of Kopec. Summon her and let h… | G3_12KilledBoss | Poe2LaterQuests | server code | works (code) |
| 248 | Complete the Ritual before summoning Alva. | G3_12KilledBoss | Poe2LaterQuests | server code | works (code) |
| 248 | ″ | InRitualGroupLeague | – | none | open |
| 247 | Speak to Alva about the significance of this chamber. | ZigguratSummonedAlva | a click on `3_12/Objects/SummonAlva`, shown by G3_12KilledBoss | client | works (tests) |
| 246 | Alva has activated an elevator that appears to go up into Ziggurat Encampment. Ride it up. | MakeTimePortalVisible | her option 0 (`CallOnBoth(activate_lift)`). 32 s later (the .ot's Delay 30 and its 2 s fade) who stands within 35 cells of the arena's middle is taken to the town's `entrance6`, by the time portal; the way stays. The lift itself (`TimePortalLift`) is placed by no room: nothing rises. The arena's other unlabelled ways to the town are closed (ours) | client; time and range from the .ot files | works (tests) |
| 245 | Enter the Time Portal to go back in time to the past. | TimePortalSeen | 18.5 s (Alva's elevator_g3_town_01) after coming within 50 cells of the portal with the flag above, which sets Act3TownAlvaPortalRising | names from her .ot; the event is our choice | works (tests) |
| 244 | You have entered the Time Portal and have been taken back in time. Enter Utzaal. | TimePortalEntered | the way through the portal, open with TimePortalSeen; sets G3InThePast too, and the way back in the past takes that back; granted:G3_14 | client (`3_12/Objects/TimePortal`); the setter is our choice | works (tests) |
| 243 | You have somehow traveled to the past! You are no longer looking for an ancient reposit… | Visited-G3_14 | enter:G3_14 | client | works (data) |
| 242 | Viper Napuatzi has had Alva taken to Doryani. Defeat Viper Napuatzi to open the path fo… | ViperNapuatziSeen | Poe2LaterQuests | server code | works (code) |
| 241 | Alva has been taken to Aggorat. Find her before it's too late. | ViperNapuatziKilled | granted:G3_16; granted:G3_17 | client | works (data) |
| 240 | You have found Aggorat. Enter it and seek out the Black Chambers to free Alva. | AggoratEntranceSeenPast | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 239 | Fight your way through Aggorat and find the Black Chambers to free Alva. | Visited-G3_16 | enter:G3_16 | client | works (data) |
| 238 | Doryani was the Vaal's foremost expert on the Beast and corruption. Find him and free A… | Visited-G3_17 | enter:G3_17 | client | works (data) |
| 237 | Doryani was the Vaal's foremost expert on the Beast and corruption. Capture him, so tha… | DoryaniSeen | Poe2LaterQuests | server code | works (code) |
| 236 | Speak to Doryani in Ziggurat Encampment. | DoryaniDefeated | Poe2LaterQuests | server code | works (code) |
| 236 | ″ | G3InThePast | granted:G3_14; granted:G3_16 | client | works (data) |
| 235 | Use the Gateway in the Ziggurat Encampment to travel to the Past. | DoryaniDefeated | Poe2LaterQuests | server code | works (code) |
| 234 | Survive the Cataclysm. | DoryaniGoToZigguratPresentSeen | coming near DoryaniZigguratEndgameSequence in the past with DoryaniDefeated; granted:G4_ship; granted:G4_town | ours | works (tests); the cataclysm is not served |
| 234 | ″ | G3InThePast | granted:G3_14; granted:G3_16 | client | works (data) |
| 233 | Use the Gateway in the Ziggurat Encampment to travel to the Present. | A3CataclysmStop | later:DoryaniZigguratEndgameSequence#0 | client | works (data) |
| 233 | ″ | G3InThePast | granted:G3_14; granted:G3_16 | client | works (data) |
| 232 | Speak to Doryani. | DoryaniGoToZigguratPresentSeen | granted:G4_ship; granted:G4_town | client | works (data) |
| 231 | Speak to Alva. | DoryaniPresentRuinedUtzaalSeen | later:DoryaniZigguratEncampment#0 | client | works (data) |
| 230 | You have captured the foremost Vaal expert on the Beast, and brought him to the present… | AlvaA3GoToAct4Unlock | later:AlvaZigguratEncampment#15; later:AlvaZigguratEncampmentAfterTimePortalEntered#15 | client | works (data) |
| 229 | Quest Complete - You have captured the foremost Vaal expert on the Beast, and brought h… | Visited-G4_Town | enter:G4_town | client | works (data) |

### The Slithering Dead (Quest 28, CleanseTheSnakePit)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 301 | Servi has told you about the Orok. Search for the source of their poison. | ServiG3AzakhKulSeen | later:ServiZigguratEncampment#6; later:ServiZigguratEncampmentAfterTimePortalEntered#6 | client | works (data) |
| 300 | Servi may find uses for materials found in The Venom Crypts. Explore it in search of so… | Visited-G3_4 | enter:G3_4 | client | works (data) |
| 299 | You have discovered a corpse in The Venom Crypts. Search it. | CrazySnakeLadySeen | the corpse's opening (`Poe2QuestObjects.SnakeCorpse`; that seeing it comes no earlier is ours) | server | **fixed** |
| 298 | Pick up the Corpse-snake Venom you found in The Venom Crypts. | CrazySnakeLadyChestOpened | the corpse's opening, which drops the venom | server | **fixed** |
| 297 | Return to Servi and ask her about the venom vial you found. | CrazySnakeLadyPotionAcquired | held:SnakeLadyPotion | client | works (data) |
| 296 | Take a Venom Draught from Servi. | CrazySnakeLadyPotionDelivered | later:ServiZigguratEncampment#7; later:ServiZigguratEncampmentAfterTimePortalEntered#7 | client | works (data) |
| 295 | Consume the Venom Draught that Servi made for you. | SnakeLadyPotionHeld3 | held:SnakeLadyPotionConsumable3 | client | works (data) |
| 294 | Consume the Venom Draught that Servi made for you. | SnakeLadyPotionHeld2 | held:SnakeLadyPotionConsumable2 | client | works (data) |
| 293 | Consume the Venom Draught that Servi made for you. | SnakeLadyPotionHeld | held:SnakeLadyPotionConsumable | client | works (data) |
| 292 | Quest Complete - You have found a venom vial in the The Venom Crypts and Servi has rewa… | SnakeLadyPotionUsedMaster | used:SnakeLadyPotionConsumable; used:SnakeLadyPotionConsumable2 | client | works (data) |

### Treasures of Utzaal (Quest 29, RaidTheTreasureVault)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 319 | Oswald has told you to keep a look out for buildings with Monkey statues on them. Searc… | RaidTheTreasureVaultQuestStarted | later:OswaldIntro#10; later:OswaldZigguratEncampment#10 | client | works (data) |
| 318 | You have spotted some monkey statues just ahead. Summon Oswald and speak to him for mor… | TreasureVaultOswaldSummonAllySeen | – | none | open |
| 317 | You have spotted the monkey statues that Oswald spoke about just ahead. Summon Oswald a… | TreasureVaultOswaldSummonAllySeen | – | none | open |
| 317 | ″ | RaidTheTreasureVaultQuestStarted | later:OswaldIntro#10; later:OswaldZigguratEncampment#10 | client | works (data) |
| 316 | Speak to Oswald about the monkey statues. | TreasureVaultSummonedOswald | the point's click (`Poe2QuestObjects.Summons`) | client: its .ot | works (tests) |
| 315 | Oswald wants you to enter The Molten Vault and clear it out, looking for riches while y… | TreasureVaultOswaldLoreHeard | – | none | open |
| 314 | You have entered The Molten Vault. Clear it out in search of riches. | Visited-G3_9 | enter:G3_9 | client | works (data) |
| 313 | You have encountered the forgemaster, Mektul. Defeat him. | TreasureVaultBossSeen | Poe2LaterQuests; his arena is reached by the lift alone (BossLiftTransitionDown, closed at the start), which the click on the sluice gate's lever opens (Poe2ScriptedWays, our choice) | server code | works (code) |
| 312 | The Forgemaster has dropped a Hammer. This could be of interest to Oswald. Pick it up a… | TreasureVaultBossDefeatedJustNow | Poe2LaterQuests | server code | works (code) |
| 311 | You have defeated the Forgemaster. Return to Ziggurat Encampment and speak to Oswald. | TreasureVaultBossDefeated | Poe2LaterQuests | server code | works (code) |
| 310 | The Hammer of Kamasa could be of interest to Oswald. Bring it back to him in Ziggurat E… | TreasureVaultHamerHeld | held:VaalForgermasterHammer | client | works (data) |
| 309 | Quest Complete - You have delivered The Hammer of Kamasa to Oswald and have been reward… | TreasureVaultHamerDelivered | Oswald #11 with the hammer in the bag. #12 stays a conversation | local guard | covered |

### Tribal Vengeance (Quest 30, KillTheBogWitch)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 308 | Servi has asked you to slay Ignagduk, the Bog Witch and free the spirits of her tribe's… | ServiG3TheCrazakhSeen | later:ServiZigguratEncampment#3; later:ServiZigguratEncampmentAfterTimePortalEntered#3 | client | works (data) |
| 307 | Servi has asked you to enter the Azak Village and slay Ignagduk, the Bog Witch and free… | ServiG3MoragQuestSeen | – | none | open |
| 306 | You have found Ignagduk, the Bog Witch. Slay her and free the spirits of the children s… | BogWitchSeen | Poe2LaterQuests | server code | works (code) |
| 305 | Ignagduk's Ghastly Spear would serve well as proof that you've killed her. Pick it up. | BogWitchKilled | Poe2LaterQuests | server code | works (code) |
| 304 | You have slain Ignagduk, the Bog Witch and freed the spirits of the children she stole.… | BogWitchBroomHeld | held:BogWitchBroom | client | works (data) |
| 303 | Take the Reward from Servi. | BogWitchBroomGiven | later:ServiZigguratEncampment#15; later:ServiZigguratEncampment#8 | client | works (data) |
| 302 | Quest Complete - You have slain Ignagduk, the Bog Witch and have been rewarded with a F… | KillTheBogWitchRewardTaken | offer:KillTheBogWitch | client | works (data) |

### The Search (Quest 31, FindTheSpearPieces)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 376 | You have arrived in Kingsmarch. Talk to Doryani to learn more about why you've come here. | Visited-G4_Town | enter:G4_town | client | works (data) |
| 375 | Doryani has told you about the search that you must undertake. Meet up with Alva to fin… | KingsmarchDoryaniTheSearchSeen | later:DoryaniTown#0; later:DoryaniTownKingsmarchIntro#0 | client | works (data) |
| 374 | Speak to Alva about selling your artefacts. | KingsmarchIntroFollowAlva | coming near AlvaKingsmarchIntroOverBridge with KingsmarchDoryaniTheSearchSeen | ours | works (tests) |
| 373 | Rog is offering you a Boat Charter. Take it and show it to Makoru to gain access to the… | AlvaKingsmarchCharterGiveSeen | later:AlvaKingsmarchIntroOverBridge#0 | client | works (data) |
| 372 | Speak to Makoru to hire her ship. | BoatCharterHeld | held:BoatCharter | client | works (data) |
| 371 | Makoru can take you wherever you'd like to go. Pick an island and set sail. | MakoruSetSail | granted:G4_11_1a; granted:G4_12 | client | works (data) |
| 370 | Explore the Islands in search of Weapon Pieces. | MakoruHaveSetSail | Poe2QuestTriggers.Implied: the first island reached | ours: the event | works (tests) |
| 369 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedSingingCaverns | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 368 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedShrikeIsland | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 367 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedSolitaryConfinement | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 366 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedVolcanicWarrens | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 365 | You have obtained a weapon piece. Speak to Makoru to travel to a new island. | Act4WeaponPiecesObtained1 | `Poe2LaterQuests.WeaponPieces`: one per death of Krutog, the Prisoner, Scourge of the Skies and Diamora (the QuestStates rows pair them) | server code | works (tests) |
| 364 | Speak to the Hooded One. | Act4WeaponPiecesObtained1 | as above, with SpearPieceBossKilledFirstTime | server code | works (tests) |
| 364 | ″ | SpearPieceBossKilledFirstTime | Poe2LaterQuests.WeaponPieces: the first of the four bosses' deaths | ours | works (tests) |
| 363 | You have obtained a weapon piece. Speak to Makoru to travel to a new island. | Act4HoodedMentorSummonFirstPieceConvoSeen | – | none | open |
| 362 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedSingingCaverns | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 362 | ″ | Act4SirenKilledJustNow | – | none | open |
| 362 | ″ | Act4WeaponPiecesObtained1 | – | none | open |
| 361 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedShrikeIsland | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 361 | ″ | G4_7-ScourgeSkiesTrophyKilledJustNow | – | none | open |
| 361 | ″ | Act4WeaponPiecesObtained1 | – | none | open |
| 360 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedSolitaryConfinement | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 360 | ″ | Act4PrisonerKilledJustNow | – | none | open |
| 360 | ″ | Act4WeaponPiecesObtained1 | – | none | open |
| 359 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedVolcanicWarrens | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 359 | ″ | Act4GoblinGiantBossKilledJustNow | – | none | open |
| 359 | ″ | Act4WeaponPiecesObtained1 | – | none | open |
| 358 | You have obtained two weapon pieces. Speak to Makoru to travel to a new island. | Act4WeaponPiecesObtained2 | as above, the second | server code | works (tests) |
| 357 | Speak to the Hooded One. | Act4WeaponPiecesObtained2 | as above, with SpearPieceBossKilledFirstTime | server code | works (tests) |
| 357 | ″ | SpearPieceBossKilledFirstTime | Poe2LaterQuests.WeaponPieces: the first of the four bosses' deaths | ours | works (tests) |
| 356 | You have obtained a weapon piece. Speak to Makoru to travel to a new island. | Act4HoodedMentorSummonSecondPieceConvoSeen | – | none | open |
| 355 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedSingingCaverns | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 355 | ″ | Act4SirenKilledJustNow | – | none | open |
| 355 | ″ | Act4WeaponPiecesObtained2 | – | none | open |
| 354 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedShrikeIsland | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 354 | ″ | G4_7-ScourgeSkiesTrophyKilledJustNow | – | none | open |
| 354 | ″ | Act4WeaponPiecesObtained2 | – | none | open |
| 353 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedSolitaryConfinement | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 353 | ″ | Act4PrisonerKilledJustNow | – | none | open |
| 353 | ″ | Act4WeaponPiecesObtained2 | – | none | open |
| 352 | You have summoned The Hooded One and notified them of the weapon piece. Watch as they g… | Act4HoodedMentorSummonedVolcanicWarrens | the boss's death (Poe2QuestObjects.PieceFlags) | ours | works (tests) |
| 352 | ″ | Act4GoblinGiantBossKilledJustNow | – | none | open |
| 352 | ″ | Act4WeaponPiecesObtained2 | – | none | open |
| 351 | You have obtained all weapon pieces. Return to Kingsmarch and speak to The Hooded One. | Act4WeaponPiecesObtained3 | as above, the third | server code | works (tests) |
| 350 | Speak to the Hooded One. | Act4WeaponPiecesObtained3 | as above, with SpearPieceBossKilledFirstTime | server code | works (tests) |
| 350 | ″ | SpearPieceBossKilledFirstTime | Poe2LaterQuests.WeaponPieces: the first of the four bosses' deaths | ours | works (tests) |
| 349 | The Hooded One has suggested that you should speak to Makoru in Kingsmarch and pay clos… | Act4HoodedMentorSummonThirdPieceConvoSeen | later:HoodedMentorKingsmarch#2 | client | works (data) |
| 348 | The Hooded One has suggested that you should speak to Makoru and pay close attention in… | Act4HoodedMentorSummonThirdPieceConvoSeen | later:HoodedMentorKingsmarch#2 | client | works (data) |
| 347 | Travel to Arastas. | G4CaptainSpearPiecesAcquiredSeen | granted:G4_10; granted:G4_8b | client | works (data) |
| 346 | Ask someone about the Weapon. | Visited-G4_8b | enter:G4_8b | client | works (data) |
| 345 | Follow the Preacher. | TwilightOrderOnTheSpearSeen | Poe2QuestTriggers.Implied: with the preacher's greeting (TwilightOrderIslandWelcomeSeen) | ours | works (tests) |
| 344 | Investigate the commotion outside the church. | TwilightOrderCommotionHeard | coming near `4_8b/Objects/ChurchEncounterPriestTrigger` | ours | works (tests) |
| 343 | Attack and destroy the forcefield. | TwilightOrderDoorOpen | the ambush's start (Poe2ArenaTests) | ours | works (tests) |
| 342 | Survive the ambush. | ArastasAmbushStartedTemp | the ambush's start (Poe2ArenaTests) | ours | works (tests) |
| 341 | Search for a way to reforge the Weapon. | AratasAmbushComplete | the ambush's last monster dead (Poe2ArenaTests), or Torvian met (ArastasGuardBossSeen) | ours: the event | works (tests) |
| 340 | Defeat Torvian, Hand of the Saviour. | ArastasGuardBossSeen | – | none | open |
| 339 | Enter the Excavation. | ArastasGuardBossKilled | – | none | open |
| 338 | Search for a way to reforge the Weapon. | Visited-G4_10_1 | enter:G4_10 | client | works (data) |
| 337 | Confront Kanu and the First Herald. | ExcavationBossArenaEntered | coming near the arena's middle (`TwilightOrderExcavationOverlord/Objects/ArenaMiddle`) | marker | works (tests) |
| 336 | Defeat Benedictus, First Herald of Utopia. | ExcavationFirstHeraldSeen | – | none | open |
| 335 | Enter the Excavated Site. | ExcavationFirstHeraldDefeated | – | none | open |
| 334 | Return to Kingsmarch. | ExcavationHoodedMentorWeaponForged | 17.2 s later, as his last line starts (his .ot); he can be spoken to then. granted:G4_11_1b, G4_11_2 | the time is our choice | works (tests); the forge, the elevator and the companions are not served |
| 333 | Speak to Rhodri. | ExcavationHoodedMentorWeaponForged | granted:G4_11_1b; granted:G4_11_2 | client | works (data) |
| 332 | Witness the Hooded One reforge the Weapon. | ExcavationHoodedMentorSeen | within 50 cells of HoodedMentorDigsite after the First Herald's death: he appears and speaks (`exists` 1) | names; the event is our choice | works (tests) |
| 331 | Speak to The Hooded One. | ExcavationHoodedMentorWeaponForged | granted:G4_11_1b; granted:G4_11_2 | client | works (data) |
| 331 | ″ | ExcavationHoodedMentorSeen | – | none | open |
| 330 | Return to Kingsmarch. | ExcavationHoodedMentorWeaponForgedSeen | later:HoodedMentorDigsite#0 | client | works (data) |
| 329 | Speak to Rhodri. | ExcavationHoodedMentorWeaponForgedSeen | later:HoodedMentorDigsite#0 | client | works (data) |
| 328 | Speak to Rhodri to sail to Ngakanu. | G4RhodriOnTheWeaponSeen | later:LilyRothsCrewBrawn#0; later:LilyRothsCrewBrawnBoatNoTravel#0 | client | works (data) |
| 327 | Find the Heart of the Tribe. | Visited-G4_11_1b | enter:G4_11_1b | client | works (data) |
| 326 | Enter the Heart of the Tribe. | HeartOfTheTribeEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 325 | Find Tavakai. | Visited-G4_11_2 | enter:G4_11_2 | client | works (data) |
| 324 | Defeat Tavakai. | Act4BossSeen | the fight's start | server | works |
| 323 | Witness Sin cure Tavakai and Makoru. | Act4BossDefeatedJustNow | the Consumed's death | server | works (the scene is not played) |
| 322 | Return to Kingsmarch. | Act4CompleteGoToInterlude | with the Consumed's death: the cure is not served | ours | works (tests) |
| 321 | Speak to the Hooded One. | Act4CompleteGoToInterlude | as above | ours | works (tests) |
| 320 | Quest Complete - You have helped the Hooded One reforge the Weapon. Tavakai has been cu… | Act4HoodedMentorOnTavakaiCured | later:HoodedMentorKingsmarch#3 | client | works (data) |

### The Blind Beast (Quest 32, Act4KillGoblinBeast)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|

### Shrike Island (Quest 33, Act4ScourgeSkies)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 406 | Explore Shrike Island. | Visited-G4_7 | enter:G4_7; granted:G4_town | client | works (data) |
| 405 | You have found the Scourge of the Skies. Slay it. | G4_7-ScourgeSkiesTrophySeen | – | none | open |
| 404 | Quest Complete - You have killed The Scourge of the Skies. | G4_7ScourgeKilled | boss:MutantBird2NOUltimatum | client | works (data) |

### Land of the Kin (Quest 34, Act4KillGoblinGiant)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 411 | There is something dark at the heart of the Isle of Kin. Search it for an answer. | Visited-G4_1_1 | enter:G4_1_1 | client | works (data) |
| 410 | Enter the Volcanic Warrens. | VolcanicWarrensEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 409 | You have found Volcanic Warrens on the Isle of Kin. Explore them. | Visited-G4_1_2 | enter:G4_1_2 | client | works (data) |
| 408 | Slay Krutog, the Kin Tyrant. | G4_1_2-GoblinGiantSpearMainSeen | – | none | open |
| 407 | Quest Complete - You have slain Krutog. | G4_1_2GoblinGiantBossKilled | boss:GoblinGiantBoss | client | works (data) |

### Utopia (Quest 35, Act4VisitArastas)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 414 | Travel to Arastas. | TwilightOrderOnThisIslandSeen | later:TwilightOrder#9 | client | works (data) |
| 413 | Explore Arastas. | Visited-G4_8a | enter:G4_8a; granted:G4_town | client | works (data) |
| 412 | Quest Complete - You have explored Arastas and have found nothing of interest... for now. | ArastasClericSeen | ClericArastas introduction | ours | covered |

### Whakapanu Island (Quest 36, Act4KillSiren)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 419 | This island seems to be quite lush. Explore Whakapanu Island. | Visited-G4_3_1 | enter:G4_3_1 | client | works (data) |
| 418 | Enter the Singing Caverns. | Act4SingingCavernsEntranceSeen | – | none | open |
| 417 | Something is very wrong within this island's secret cave. Explore it in search of an an… | Visited-G4_3_2 | enter:G4_3_2 | client | works (data) |
| 416 | You have encountered a Siren within the Singing Caverns! Kill her immediately. | Act4SirenSeen | – | none | open |
| 415 | Quest Complete - You have slain Diamora. | G4_3_2SirenBossKilled | boss:SirenBoss; boss:SirenBossPretty | client | works (data) |

### Abandoned Prison (Quest 37, Act4KillPrisoner)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 425 | You have found a prison built by the Eternal Empire. Something is very wrong here. Expl… | Visited-G4_5_1 | enter:G4_5_1 | client | works (data) |
| 424 | Enter Solitary Confinement. | Act4SolitaryConfinementEntranceSeen | – | none | open |
| 423 | Something dark is hidden at the heart of this place. Find it. | Visited-G4_5_2 | enter:G4_5_2 | client | works (data) |
| 422 | Open the Fortified Door. | Act4SolitaryConfinementFortifiedDoorSeen | – | none | open |
| 421 | The Prisoner has been held here for centuries. Kill him... if you can. | Act4PrisonerSeen | – | none | open |
| 420 | Quest Complete - You have slain the Prisoner. | G4_5_2PrisonerBossKilled | boss:PrisonerBoss | client | works (data) |

### Tribal Medicine (Quest 39, Act4RescueMedicineWoman)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 441 | Explore Ngakanu. | Visited-G4_11_1a | enter:G4_11_1a; granted:G4_town | client | works (data) |
| 440 | Speak to Kaimana. | Act4MedicineWomanSeen | – | none | open |
| 439 | Kaimana has requested that you obtain a Shark Fin. Travel to Whakapanu Island and searc… | Act4MedicineWomanSharkFinRequired | later:KaruiMedicineWoman#2; later:KaruiMedicineWomanKingsmarch#2 | client | works (data) |
| 438 | Explore Whakapanu Island in search of a Shark Fin. | Visited-G4_3_1 | enter:G4_3_1 | client | works (data) |
| 438 | ″ | Act4MedicineWomanSharkFinRequired | later:KaruiMedicineWoman#2; later:KaruiMedicineWomanKingsmarch#2 | client | works (data) |
| 437 | Defeat the Great White One for its Shark Fin. | Act4GreatWhiteOneSeen | – | none | open |
| 437 | ″ | Act4MedicineWomanSharkFinRequired | later:KaruiMedicineWoman#2; later:KaruiMedicineWomanKingsmarch#2 | client | works (data) |
| 436 | You have defeated the Great White One. Pick up its Shark Fin. | Act4GreatWhiteOneDefeated | – | none | open |
| 436 | ″ | Act4MedicineWomanSharkFinRequired | later:KaruiMedicineWoman#2; later:KaruiMedicineWomanKingsmarch#2 | client | works (data) |
| 435 | Find a use for the Shark Fin. | GreatWhiteOneDropHeld | held:GreatWhiteOneDrop | client | works (data) |
| 434 | You have obtained the Shark Fin that Kaimana requested. Return it to her in Ngakanu. | GreatWhiteOneDropHeld | held:GreatWhiteOneDrop | client | works (data) |
| 434 | ″ | Act4MedicineWomanSharkFinRequired | later:KaruiMedicineWoman#2; later:KaruiMedicineWomanKingsmarch#2 | client | works (data) |
| 433 | You have obtained the Shark Fin that Kaimana requested. Return it to her in Kingsmarch. | GreatWhiteOneDropHeld | held:GreatWhiteOneDrop | client | works (data) |
| 433 | ″ | Act4MedicineWomanSharkFinRequired | later:KaruiMedicineWoman#2; later:KaruiMedicineWomanKingsmarch#2 | client | works (data) |
| 433 | ″ | Act4CompleteGoToInterlude | – | none | open |
| 432 | Await Kaimana's return to Kingsmarch. | Act4MedicineWomanRewardSeen | later:KaruiMedicineWoman#6; later:KaruiMedicineWomanKingsmarch#6 | client | works (data) |
| 432 | ″ | ExcavationHoodedMentorWeaponForged | granted:G4_11_1b; granted:G4_11_2 | client | works (data) |
| 431 | As a token of her gratitude, Kaimana has offered you a reward for bringing her a Shark … | Act4MedicineWomanRewardSeen | later:KaruiMedicineWoman#6; later:KaruiMedicineWomanKingsmarch#6 | client | works (data) |
| 430 | As a token of her gratitude, Kaimana has offered you a reward for bringing her a Shark … | Act4MedicineWomanRewardSeen | later:KaruiMedicineWoman#6; later:KaruiMedicineWomanKingsmarch#6 | client | works (data) |
| 430 | ″ | Act4CompleteGoToInterlude | – | none | open |
| 429 | Use Rakiata's Lesson to receive her Blessing. | Act4RakiataTotemHeld | held:RakiataTotem | client | works (data) |
| 428 | Use Kaom's Lesson to receive his Blessing. | Act4KaomTotemHeld | held:KaomTotem | client | works (data) |
| 427 | Quest Complete - You have obtained a Shark Fin for Kaimana and have been given a reward… | Act4MedicineWomanTotemUsedMaster | used:KaomTotem; used:RakiataTotem | client | works (data) |

### Dark Mists (Quest 40, Act4DeliriumUnlock)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 460 | Speak to Makoru to travel to Kedge Bay. | A4DarkMistsQuestStarted | later:Tujen#0; later:Tujen#1 | client | works (data) |
| 459 | Something is very wrong on the mist-covered island. Explore in search of an answer. | Visited-G4_2_1 | enter:G4_2_1 | client | works (data) |
| 458 | Enter Journey's End. | JourneysEndEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 457 | Explore Journey's End. | Visited-G4_2_2 | enter:G4_2_2 | client | works (data) |
| 456 | Summon Tujen. | JourneysEndFreyaSeen | – | none | open |
| 455 | Speak to Tujen. | SummonedTujenJourneysEnd | the point's click (`Poe2QuestObjects.Summons`) | client: its .ot | works (tests) |
| 454 | Find Captain Hartlin. | TujenJE_IntroSeen | – | none | open |
| 453 | Captain Hartlin has, unfortunately, died and become an undead horror. Slay him and put … | Act4CaptainHartlinSeen | – | none | open |
| 452 | Captain Hartlin is dead, but you have found the Verisium Ingots needed to release Freya… | Act4CaptainHartlinKilledJustNow | – | none | open |
| 451 | You have found the Verisium Ingots needed to release Freya from her trap. Take them to … | Act4KalguuranVerisiumHeld | held:Verisium | client | works (data) |
| 450 | Dannig has forged the Verisium Ingots you found into Verisium Spikes that can hopefully… | Act4KalguuranVerisiumGiven | later:Dannig#9; used:Verisium | client | works (data) |
| 449 | Dannig has forged the Verisium Ingots you found into runed spikes that can hopefully re… | Act4DannigRuneSpikesHeld | held:VerisiumSpikes | client | works (data) |
| 448 | Use the runed Verisium spikes to free Freya Hartlin. | Act4FreyaSpokenToWithRuneSpikes | – | none | open |
| 447 | Freya Hartlin was not all that she appeared to be. Survive the madness. | Act4DeliriumEncounterStarted | used:VerisiumSpikes | client | works (data) |
| 446 | Speak to Tujen in Kingsmarch. | Act4DeliriumEncounterComplete | – | none | open |
| 445 | Tujen is offering you a reward for helping clear the mists. | TujenA4DarkMistsCompleteSeen | later:Tujen#4; later:TujenKingsmarchIntro#4 | client | works (data) |
| 445 | ″ | A4BlindBeastSkillBookUsed | used:BlindBeastSkillBook | client | works (data) |
| 444 | Tujen is offering you rewards for helping clear the mists. | TujenA4DarkMistsCompleteSeen | later:Tujen#4; later:TujenKingsmarchIntro#4 | client | works (data) |
| 443 | Use the Mist-shrouded Tome. | BlindBeastSkillBookHeld | held:BlindBeastSkillBook | client | works (data) |
| 443 | ″ | Act4DeliriumUnlockRewardsTaken | offer:Act4DeliriumUnlockEmotions2 | client | works (data) |
| 442 | Quest Complete - You have survived the mist and slain Omniphobia, Fear Manifest. | TujenA4DarkMistsCompleteSeen | later:Tujen#4; later:TujenKingsmarchIntro#4 | client | works (data) |
| 442 | ″ | A4BlindBeastSkillBookUsed | used:BlindBeastSkillBook | client | works (data) |
| 442 | ″ | Act4DeliriumUnlockRewardsTaken | offer:Act4DeliriumUnlockEmotions2 | client | works (data) |

### Dark Mists (Quest 41, Act4DeliriumUnlockEmotions)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|

### The Runeseeker (Quest 42, Act4TreasureMapExpedition)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 508 | Speak to Farrow. | Visited-G4_Town | enter:G4_town | client | works (data) |
| 507 | Investigate the region for Runic Knowledge. | Visited-G4_Town | enter:G4_town | client | works (data) |
| 507 | ″ | Met-Farrow | met:NPCs 181; met:NPCs 182 | client | works (data) |
| 506 | Investigate the region for clues about the location of Verisium. | ExpeditionKingsmarchIntroductionSeen | later:FarrowTown_Sitting_Kingsmarch#42 | client | works (data) |
| 505 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment1Held | held:MapFragment1 | client | works (data) |
| 504 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment2Held | held:MapFragment2 | client | works (data) |
| 503 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment3Held | held:MapFragment3 | client | works (data) |
| 502 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment4Held | held:MapFragment4 | client | works (data) |
| 501 | You have found the first piece of a Treasure Map. Find additional pieces and bring them… | Act4TreasureMapsTurnedIn1 | Poe2LaterQuests.Counted: as many pieces as Dannig has taken | client | works (tests) |
| 500 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment1Held | held:MapFragment1 | client | works (data) |
| 499 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment2Held | held:MapFragment2 | client | works (data) |
| 498 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment3Held | held:MapFragment3 | client | works (data) |
| 497 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment4Held | held:MapFragment4 | client | works (data) |
| 496 | You have found the second piece of a Treasure Map. Find additional pieces and bring the… | Act4TreasureMapsTurnedIn2 | Poe2LaterQuests.Counted: as many pieces as Dannig has taken | client | works (tests) |
| 495 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment1Held | held:MapFragment1 | client | works (data) |
| 494 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment2Held | held:MapFragment2 | client | works (data) |
| 493 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment3Held | held:MapFragment3 | client | works (data) |
| 492 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment4Held | held:MapFragment4 | client | works (data) |
| 491 | You have found the third piece of a Treasure Map. Find the final piece and bring it bac… | Act4TreasureMapsTurnedIn3 | Poe2LaterQuests.Counted: as many pieces as Dannig has taken | client | works (tests) |
| 490 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment1Held | held:MapFragment1 | client | works (data) |
| 489 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment2Held | held:MapFragment2 | client | works (data) |
| 488 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment3Held | held:MapFragment3 | client | works (data) |
| 487 | You have found a piece of a Treasure Map. Dannig should know more about this. Return to… | Act4MapFragment4Held | held:MapFragment4 | client | works (data) |
| 486 | You have found the final piece of a Treasure Map. Dannig has instructed you to speak to… | Act4TreasureMapsTurnedIn4 | Poe2LaterQuests.Counted: as many pieces as Dannig has taken | client | works (tests) |
| 485 | You have found the final piece of a Treasure Map. Dannig has instructed you to speak to… | Act4TreasureMapsTurnedIn4 | Poe2LaterQuests.Counted: as many pieces as Dannig has taken | client | works (tests) |
| 485 | ″ | AratasAmbushComplete | the ambush's last monster dead (Poe2ArenaTests), or Torvian met (ArastasGuardBossSeen) | ours: the event | works (tests) |
| 484 | You have found the final piece of a Treasure Map. Dannig has instructed you to speak to… | Act4TreasureMapsTurnedIn4 | Poe2LaterQuests.Counted: as many pieces as Dannig has taken | client | works (tests) |
| 484 | ″ | Act4BossDefeated | – | none | open |
| 483 | You have found the final piece of a Treasure Map. Dannig has instructed you to speak to… | Act4TreasureMapsTurnedIn4 | Poe2LaterQuests.Counted: as many pieces as Dannig has taken | client | works (tests) |
| 483 | ″ | Act4BossDefeated | – | none | open |
| 482 | You have found the final piece of a Treasure Map. Speak to Makoru to sail to Plunder's … | Act4PlundersPointRevealSeen | later:BoatCaptainFemale#2; later:BoatCaptainFemaleTavakaiDefeated#2 | client | works (data) |
| 481 | You have found the final piece of a Treasure Map. Speak to Rhodri to sail to Plunder's … | Act4PlundersPointRevealSeen | later:BoatCaptainFemale#2; later:BoatCaptainFemaleTavakaiDefeated#2 | client | works (data) |
| 481 | ″ | AratasAmbushComplete | the ambush's last monster dead (Poe2ArenaTests), or Torvian met (ArastasGuardBossSeen) | ours: the event | works (tests) |
| 480 | You have found the final piece of a Treasure Map. Speak to Makoru to sail to Plunder's … | Act4PlundersPointRevealSeen | later:BoatCaptainFemale#2; later:BoatCaptainFemaleTavakaiDefeated#2 | client | works (data) |
| 480 | ″ | Act4BossDefeated | – | none | open |
| 479 | You have made it to Plunder's Point. You're not quite sure why you're here, but it's wo… | Visited-G4_13 | enter:G4_13; granted:G4_town | client | works (data) |
| 479 | ″ | IsMapOwner | – | none | open |
| 478 | Summon Dannig to learn more about what you have found. | TreasureIslandEncampmentSeen | – | none | open |
| 478 | ″ | IsMapOwner | – | none | open |
| 477 | Speak to Dannig to learn more about what you have found. | Act4DannigSummonedTreasureIsland | – | none | open |
| 477 | ″ | IsMapOwner | – | none | open |
| 476 | Place the Explosives throughout Plunder's Point to unearth monsters and treasure. | Act4DannigExpeditionTreasureIslandSeen | later:DannigTreasureIslandSummon#0 | client | works (data) |
| 476 | ″ | IsMapOwner | – | none | open |
| 475 | Return to Dannig to Detonate the Explosives. | ExpeditionTutorialPrimed | the last explosive placed, or the detonation (Poe2Expedition) | ours: the event | works (switch off) |
| 474 | Survive the Expedition Encounter. | Act4TreasureDestinationExpeditionEncounterDetonated | a click on the detonator (Poe2Expedition) | ours: the event | works (switch off) |
| 473 | Enter the Deserted Post. | Act4PlundersPointExpeditionComplete | every monster the blasts woke dead (Poe2Expedition) | ours: the event | works (switch off) |
| 472 | Explore the Deserted Post. | Act4PlundersPointExpeditionDungeonEntered | marker:SubareaEntranceQuestFlag | server | works (switch off) |
| 471 | Summon Farrow. | Act4ExpeditionDungeonFarrowSummonSeen | marker:SummonAllyAct4 | server | works (switch off) |
| 470 | Witness Farrow. | Act4ExpeditionDungeonFarrowSummoned | use:SummonAllyAct4 | server | works (switch off) |
| 470 | ″ | NotExpeditionLeague | – | none | open |
| 469 | Speak to Farrow about the Tome. | Act4ExpeditionDungeonFarrowSummoned | – | none | open |
| 468 | Obtain the Runesmithing Knowledge. | Act4FarrowTomeSeen | – | none | open |
| 467 | Quest Complete - You have found and uncovered the buried secrets of Plunder's Point. | ExpeditionAct4QuestComplete | – | none | open |
| 466 | Speak to Farrow. | Act4ExpeditionDungeonVerisiumComplete | server:Poe2DesertedPost | server | works (switch off) |
| 465 | Take the Verisium from Farrow. | ExpeditionAct1DungeonVerisiumRewardOfferSeen | later:FarrowTown_Sitting_Kingsmarch#2; later:FarrowTown_Sitting_Kingsmarch#45 | client | works (data) |
| 464 | Listen to Farrow. | ExpeditionAct1DungeonVerisiumCollected | offer:Expedition2Act1Verisium; offer:Expedition2Act4Verisium | client | works (data) |
| 463 | Use the Verisium Anvil to Reforge an Armour. | ExpeditionFarrowAct1CraftingBenchP3Seen | later:FarrowTown_Sitting_Kingsmarch#3; later:FarrowTown_Sitting_Kingsmarch#46 | client | works (data) |
| 462 | Speak to Farrow. | ExpeditionFarrowAct1CraftingBenchUsed | – | none | open |
| 461 | Quest Complete - You have recovered powerful Verisium and unlocked the Verisium Anvil. | ExpeditionAct4QuestCompleteFinal | later:FarrowTown_Sitting_Kingsmarch#47 | client | works (data) |

**The Deserted Post** is no area of its own in play. The graph of Plunder's Point (`4_13/Graphs/atoll_02.dgr`) has one node
`entrance_league` with `"teleport1" "telepad2" "link" "subarea=ExpeditionSubArea_Kalguur_Act4"`, so its level holds the sub-area as a
sub-scene, beside the ship's (`telepad1`).

- **The way down** is the transition in the watchtower, behind the wall `ExpeditionPlundersPointDoor`. Both its room and the sub-area's
  entrance room carry `link`, which no other node of the game's graphs has but those of sub-areas; the server pairs them
  (`Poe2Transitions.Link`), arriving at the room's telepad nearest to the transition, or its `default` point. Before, the server read the
  room's `teleport1` as this transition's way and sent the player to the ship.
- **It opens** with `Act4TreasureDestinationExpeditionEncounterDetonated` (`Poe2ScriptedWays`; inferred from the wall's state
  `expedition_detonated`). Only the detonation sets that flag (`Game_POE2_EXPLOSIVES`), so it stays shut in normal play. The way up is always open.
- **The last room** has objects of three leagues at the same places, by `league_category`: "Standard" (`VerisiumObjectAct4` in
  `WellVerisiumAct4`), "ForbiddenRites" (the same two again) and "Expedition2" (the tome and the knowledge stone, steps 469 to 467). The
  server stands for Standard (`Poe2Objects.League`) and creates its two types (and the summon point with Farrow, which carry no league) with `Game_POE2_DESERTED_POST=1`, off until the real client
  has shown them. They are the only two "Standard" types of the client's 10,397 `.ot` files. The area message must name
  that league too (`AreaInstancePoe2.LeagueOf`): a type that is in none of the client's tables is known to it only when its own level
  holds an object of it, and it leaves out those of another league. With 0x3c (no league) the well ended the client: "Unknown object type
  serialized by server: 1309605550" (2026-12-27). What else the client does with a level of that league is not checked.
- **Its monsters** are the two packs of the sub-area's own WorldAreas row (the Runed Knight and the Risen Ostiary lead; Sea Urchins,
  Runecasters and Unearthed Soldiers follow), with the same switch. They stand only on the ground the way down leads to
  (`Poe2DesertedPost.Ground`), counted by its cells, 60 cells clear of the Verisium (ours). The Runecaster's and the Knight's bolts have
  no Animation key; the monster starts them itself because its `.act` has the action class's clip (`monster_skills.py`, inferred). Known
  gap: the Soldier throws its axe and never swings it, as the kit keeps every "ranged" monster at a distance.
- **Farrow's scene** (`InstanceSessionPoe2.DesertedPost.cs`, same switch): the point `SummonAllyAct4` brings him; he walks to the room's
  two markers (`FarrowMovementMarker`, `FarrowMovementMarker2`) and says his four lines (`wild` 1 to 4), the Verisium pulses and falls
  (`activated` 2, 3), it goes and the well splashes (`activated` 1), and `Act4ExpeditionDungeonVerisiumComplete` is set. The states,
  lines, markers and clip are the client's; the order and the pauses are ours, as is that the server sets the flag there: no client file
  says who sets it. Left in the middle, the scene starts again at the next visit. He has no options of his own (those he borrows from
  Act 1's dungeon are the tomes', the other league's). Open: nothing sets `Act4PlundersPointDungeonComplete`, which shows the boat for
  the way back; the way up works without it.
- **The explosives** (steps 476 to 474): placing, taking back and the detonation are built (`Game_POE2_EXPLOSIVES`, on; `Poe2Expedition`,
  `InstanceExpeditionPoe2`, `InstanceSessionPoe2.Expedition.cs`), off until the real client has shown them. Ours:
  15 explosives (web:maxroll.gg/poe2/resources/expedition gives 15 for a Grand Expedition), number 1, and the rectangle.
  The chain lasts as long as the session; the fuse between two explosives is not drawn. C→S code id `0x337` (sender `0x142536850`, writer `0x1421704c0`): u8 route, u16
  ruleset number, u16 length, then for placing u8 0, u8 player index, i32 x, i32 y, u8 explosives left (`0x1419eeeb0`), for taking back
  u8 2, u8 player index, u8 explosives left (`0x1419eeda0`). The server's side
  (1.0 wire ids, factory `0x14255a7c0`, dispatcher `0x1425094f0`): `0x25` (reader `0x14253b710`: u8 route, u8 Rulesets row, u32 the
  ruleset's number; case `0x14250a9ed`) adds a ruleset by its Rulesets row (`ExpeditionRules` 51,
  `Expedition2Rules` 95; Plunder's Point's own is 75, `SailAwayRules`), and `0x336` (reader `0x142170710`: u8 route, u8 the number,
  u16 length, bytes; case `0x14250ca90`) hands its bytes to the ruleset of
  the number it names, for `ClientExpedition` the reader `0x1419dc2b0`. It keeps a list of
  dig sites (0x70 bytes each); the client takes the one whose end of the chain is nearest to the player (`0x1419d9ed0`), and that is the u8
  after the kind in its own messages. Places are two little-endian i32, x and y in cells.
  - kind 0, the full state: u8 sites; each u8 state (1 = placing), place, u8 A, u8 B, and in state 1: place = end of the chain, u8
    explosives in all, u8 n, n places. Kind 1, the placements: u8 sites; each u8 A, u8 B, place = end of the chain, u8 n, n places. A is
    subtracted from the number placed (`0x1419dc74e`); what A, B and the first place are is not established.
  - kind 2: one u8 for the panel (`0x1419e9a00`); 3 and 7 values per site; 4 and 5 lists of three bytes; 6 four u16 it skips; 8 two
    places, the corners of a rectangle the player must be within 120 cells of (`0x1419da050`).
  - The client lets a player place in state 1, with explosives left (`0x1419da0e0`), within 180 cells of the end of the chain
    (`0x1419d9fd0`: 32400 squared) and more than 20 cells from every one placed (`0x1419da700`: 400 squared).

  - Plunder's Point is `ExpeditionRules` 51: `ClientExpedition`'s own radius function (`0x1419da230`) names the area (WorldAreas
    HASH16 `0x1c03` = G4_13).
  - The blast's radius, by the same function: 37 cells there, in the logbook areas (WorldAreas `_42` = 28) and in their sub-areas
    (39), 30 elsewhere; times √(1 + `map_expedition_explosion_area_of_effect_+%`) and (1 + `map_expedition_explosion_radius_+%`),
    cut to a whole cell, 255 at the most. (The Basin logbook adds 8 cells for each relic of one kind in reach.) The circle at the
    cursor (`dynamic_marker/marker.ao`) is scaled to it. The client marks a target (`in_range`)
    whose distance to a placed explosive is no more than that (`0x1419da340`); a type with the state `expedition_detonated` (the
    encased monster) gets its own size on top.
  - What a blast changes, by the types' own scripts: the detonator and the explosive `activated` 1, the fuse `activated` 1, an
    encased monster `expedition_detonated` 1, a relic `exploded` 1, a chest `encounter` 1 (it emerges) and then 2 (it can be
    clicked). `inherent_explosion_radius` of a target is a blast of its own that the client draws in the same way.

  **The detonation.** A click on the detonator, once Dannig has spoken (its `required_quest_flag`) and at least one explosive lies (ours),
  sets the flag of step 474, closes the dig site (kind 0 with state 0: the client tests the state for 1 only, `0x1419dc3df`) and fires the
  chain in the order it was placed (web:maxroll.gg/poe2/resources/expedition). A blast sets its explosive `activated` 1 and digs up what
  lies within 37 cells. When all that woke is dead, step 473's flag is set.

  | What | Value | Source |
  |---|---|---|
  | Radius of a blast | 37 cells | client `0x1419da230` |
  | Order | as placed | web: maxroll, 1.0, 2026-12-11 |
  | Time from one to the next; a chest's way up | 0.5 s; 2 s | ours |
  | Markers' models | `ExpeditionMarkersCommon`: RegularMonster, EliteMonster, TreasureDestinationChest | client |
  | Number and places of the markers | 12, 4 and 5; 50 to 700 cells from the detonator, 45 apart | ours: no client file has them |
  | Monsters of a marker | `MonsterPacks` `expedition-fodder1` to `5`; under an elite marker `expedition-faction1` to `4-elite…` | client; which marker has which: inferred from the names |
  | Chest | `Chests/LeaguesExpedition/TreasureDestination` | client; inferred from its name and its marker's |
  | How a monster comes up | `emerge` 1, `effect` 1, basic action `Emerge` | client: `ExpeditionMonsterEmerge.ot`, `ExpeditionMonsterBase.ot`; the order is inferred |
  | The watchtower's wall | falls with the flag, wherever the explosives lie | ours |

  Known gaps: `fodder6`, `fodder7` and `faction5` are left out (the Expedition2 league's monsters); of `fodder3` and `fodder4` the
  `ExpeditionZombieHusk_` and the `ExpeditionRat` are missing in monster-varieties; the barrels and strongboxes of the "exploding fill"
  rooms are not created; no blast hurts the player (no source); the monsters are of normal rarity. A visit left in the middle does not come
  back: at the next entry nothing is buried and the step is done (ours).

  To be seen with the real client before the switch goes on (`Game_POE2_QUEST_OBJECTS`, `Game_POE2_DESERTED_POST`,
  `Game_POE2_EXPLOSIVES` and `Game_POE2_BOSSES` = 1, the last because without it no Unearthed Soldier and no Black Scythe Arbalest is
  made (their types have a Preload) and a marker of theirs is empty; quest-objects.json made anew, for the marker and the wall; a character whose
  flag `Act4TreasureDestinationExpeditionEncounterDetonated` is not set, and flag `Act4DannigExpeditionTreasureIslandSeen` is):
  the area loads (if not, stop); placing and taking back; the markers show and light up inside the circle (their places are in the Gateway's
  log, "monsters buried; markers: …"); the plunger goes down and the explosives go off in order; monsters rise out of the dust; a chest comes
  up and opens; the wall at the watchtower falls and the way down opens; the tracker says "Survive…" and then "Enter the Deserted Post".
  Seed 2: detonator (1019, 1063), stand at (1019, 1080); way down (977, 1169).

  Open: what kinds 2 to 5 and 7 mean, and the meaning of `ExpeditionBalancePerLevel` (its first row, level 53, is the island's level: 22, 13,
  15, 25, 25, 135 …; the columns have no names).

### Trial of the Ancestors (Quest 43, Act4KaruiElder)

Matiki sits in three places: a cage in the Volcanic Warrens (a click once Krutog is dead), the Singing Caverns and Shrike Island
(free with the boss's death: the island's cage has no click in its script). Each has its own "Eye of Hinekora" row by NPCTalk's
WorldArea1 and its flag; the first one frees him and the client hides him in the others, so only one of the rows 528 to 530's
"Speak to Matiki" ever shows. The tests (`Poe2ArenaTests`): the rooms place the controller, two kinds of spawner, the rare one's and
the totem; which monsters, how many and in which order is ours (in the Halls the nine `LeagueAncestral/Standalone…` varieties that
no pack has, in the Eye the area's own three packs). Navali's body is beyond the third arena.

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 530 | There was a trapped man named Matiki nearby. Defeating the Siren has freed him. Speak t… | G4_3_2SirenBossKilled | boss:SirenBoss; boss:SirenBossPretty | client | works (data) |
| 529 | The Karui Elder will guide your ship to the Eye of Hinekora. Travel there. | G4AscendancyIslandRevealed | later:KaruiElder#0; later:KaruiElder#1 | client | works (data) |
| 528 | Meet up with Matiki. | Visited-G4_4_1 | enter:G4_4_1 | client | works (data) |
| 527 | Speak to Matiki. | EyeOfHinekoraNavaliSeen | within 50 cells of Navali, beside him (Poe2QuestMarkers) | ours: the event | works (tests) |
| 526 | Peer into the Well of Passing. | NavaliFirstGreetingSeen | later:KaruiElder#3; later:KaruiElderTrappedShrikeIsland#3 | client | works (data) |
| 525 | Complete Kaom's Test of Mettle. Complete Maata's Test of Mettle. Complete Rakiata's Tes… | HinekoraEyeBarrierUnlocked | a click on the Well of Passing (TOTA_Bowl); the barrier opens with it (EntranceSpiritBarrier.ot) | client | works (tests) |
| 524 | Complete Maata's Test of Mettle. Complete Rakiata's Test of Mettle. | EyeOfHinekoraKaomTrialSuccess | Poe2ArenaTests: the last monster of the test | ours: its monsters and waves | works (tests) |
| 523 | Complete Rakiata's Test of Mettle. | EyeOfHinekoraMaataTrialSuccess | Poe2ArenaTests: the last monster of the test (Kiloava's arena) | ours: its monsters and waves | works (tests) |
| 522 | Locate the Halls of the Dead. | EyeOfHinekoraRakiataTrialSuccess | Poe2ArenaTests: the last monster of the test | ours: its monsters and waves | works (tests) |
| 521 | Enter the Halls of the Dead. | HallsOfTheDeadEntranceSeen | near the entrance in sinkhole_01.arm | ours: the event | works (tests) |
| 520 | Explore the Halls of the Dead. | Visited-G4_4_2 | enter:G4_4_2 | client | works (data) |
| 519 | Defeat Yama the White. | HallsOfDeadYamaTransformSeen | boss:YamaBoss | client | works (tests) |
| 518 | Pick up the Silver Coin. | HallsOfDeadYamaDefeated | boss:YamaBoss | client | works (tests) |
| 517 | Explore further into the Halls of the Dead. | HallsOfDeadContinueForward | with Yama's coin (BlankTattoo4Held) | ours: the event | works (tests) |
| 516 | Enter the portal to meet the Mother. | HallsOfDeadEnterDeathRealm | near the AncestorPortal, with the row above | ours: the event | works (tests) |
| 515 | Speak to Navali. | Visited-G4_4_3 | enter:G4_4_3 | client | works (data) |
| 514 | Obtain a Silver Coin from Yama the White. | NavaliAncestralArenaSeen | later:NavaliHallsOfTheDead#0 | client | works (data) |
| 513 | Speak to Navali for a Reward. | NavaliAncestralArenaSeen | later:NavaliHallsOfTheDead#0 | client | works (data) |
| 513 | ″ | BlankTattoo4Held | held:BlankTattoo4 | client | works (data) |
| 512 | Take the Reward from Navali. | BlankTattoo4Given | later:NavaliHallsOfTheDead#2 | client | works (data) |
| 511 | You have freed Matiki and completed the Trial of the Ancestors. Navali has rewarded you… | Tattoo4Held | held:Tattoo4 | client | works (data) |
| 510 | Quest Complete - You have freed Matiki and completed the Trial of the Ancestors. You al… | HallsOftheDeadQuest_CruelComplete | – | none | open |
| 509 | Quest Complete - You have freed Matiki and completed the Trial of the Ancestors. Navali… | Tattoo4Used | with A4Tattoo4Used, the tattoo's own used flag | client | works (tests) |

### Tawhoa's Test (Quest 86, HallsOfTheDeadBlankTattoo1)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 385 | Complete Tawhoa's Test. | G4_4_2_TawhoasTrialStarted | within 50 cells of ArenaController_Fight_01 | ours: the event | works (tests) |
| 384 | Pick up the Blank Tattoo of Tawhoa. | G4_4_2_TawhoasTrialCompleted | Poe2ArenaTests: the last monster of the test; its tattoo falls at the controller | ours: its monsters and waves | works (tests) |
| 383 | Turn in the Blank Tattoo of Tawhoa to the Hinekora Totem. | BlankTattoo1Held | held:BlankTattoo1 | client | works (data) |
| 382 | Take a Reward from the Hinekora Totem. | BlankTattoo1Given | later:ArenaTotem#0; later:NavaliHallsOfTheDead#6 | client | works (data) |
| 381 | Turn in the Blank Tattoo of Tawhoa to Navali. | BlankTattoo1Held | held:BlankTattoo1 | client | works (data) |
| 381 | ″ | Visited-G4_4_3 | enter:G4_4_3 | client | works (data) |
| 380 | Take a Reward from Navali. | BlankTattoo1Given | later:ArenaTotem#0; later:NavaliHallsOfTheDead#6 | client | works (data) |
| 380 | ″ | Visited-G4_4_3 | enter:G4_4_3 | client | works (data) |
| 379 | Use the Tattoo of Tawhoa. | Tattoo1_2Held | held:Tattoo1_2 | client | works (data) |
| 378 | Use the Tattoo of Tawhoa. | Tattoo1Held | held:Tattoo1 | client | works (data) |
| 377 | Quest Complete - You have passed Tawhoa's Test and have been rewarded justly. | Tattoo1UsedMaster | used:Tattoo1; used:Tattoo1_2 | client | works (data) |

### Tasalio's Test (Quest 87, HallsOfTheDeadBlankTattoo2)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 394 | Complete Tasalio's Test. | G4_4_2_TasaliosTrialStarted | within 50 cells of ArenaController_Fight_02 | ours: the event | works (tests) |
| 393 | Pick up the Blank Tattoo of Tasalio. | G4_4_2_TasaliosTrialCompleted | Poe2ArenaTests: the last monster of the test; its tattoo falls at the controller | ours: its monsters and waves | works (tests) |
| 392 | Turn in the Blank Tattoo of Tasalio. | BlankTattoo2Held | held:BlankTattoo2 | client | works (data) |
| 391 | Take a Reward from the Hinekora Totem. | BlankTattoo2Given | later:ArenaTotem#2; later:NavaliHallsOfTheDead#8 | client | works (data) |
| 390 | Turn in the Blank Tattoo of Tasalio to Navali. | BlankTattoo2Held | held:BlankTattoo2 | client | works (data) |
| 390 | ″ | Visited-G4_4_3 | enter:G4_4_3 | client | works (data) |
| 389 | Take a Reward from Navali. | BlankTattoo2Given | later:ArenaTotem#2; later:NavaliHallsOfTheDead#8 | client | works (data) |
| 389 | ″ | Visited-G4_4_3 | enter:G4_4_3 | client | works (data) |
| 388 | Use the Tattoo of Tasalio. | Tattoo2Held | held:Tattoo2 | client | works (data) |
| 387 | Use the Tattoo of Tasalio. | Tattoo2_2Held | held:Tattoo2_2 | client | works (data) |
| 386 | Quest Complete - You have passed Tasalio's Test and have been rewarded justly. | Tattoo2UsedMaster | used:Tattoo2; used:Tattoo2_2 | client | works (data) |

### Ngamahu's Test (Quest 88, HallsOfTheDeadBlankTattoo3)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 403 | Complete Ngamahu's Test. | G4_4_2_NgakamusTrialStarted | within 50 cells of ArenaController_Fight_03 | ours: the event | works (tests) |
| 402 | Pick up the Blank Tattoo of Ngamahu. | G4_4_2_NgakamusTrialCompleted | Poe2ArenaTests: the last monster of the test; its tattoo falls at the controller | ours: its monsters and waves | works (tests) |
| 401 | Turn in the Blank Tattoo of Ngamahu. | BlankTattoo3Held | held:BlankTattoo3 | client | works (data) |
| 400 | Take a Reward from the Hinekora Totem. | BlankTattoo3Given | later:ArenaTotem#4; later:NavaliHallsOfTheDead#10 | client | works (data) |
| 399 | Turn in the Blank Tattoo of Ngamahu to Navali. | BlankTattoo3Held | held:BlankTattoo3 | client | works (data) |
| 399 | ″ | Visited-G4_4_3 | enter:G4_4_3 | client | works (data) |
| 398 | Take a Reward from Navali. | BlankTattoo3Given | later:ArenaTotem#4; later:NavaliHallsOfTheDead#10 | client | works (data) |
| 398 | ″ | Visited-G4_4_3 | enter:G4_4_3 | client | works (data) |
| 397 | Use the Tattoo of Ngamahu. | Tattoo3Held | held:Tattoo3 | client | works (data) |
| 396 | Use the Tattoo of Ngamahu. | Tattoo3_2Held | held:Tattoo3_2 | client | works (data) |
| 395 | Quest Complete - You have passed Ngamahu's Test and have been rewarded justly. | Tattoo3UsedMaster | used:Tattoo3; used:Tattoo3_2 | client | works (data) |

### Siren Pearl (Quest 89, Act4SirenPearl)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|

### Recruit the Ezomytes (Quest 91, InterludePart1)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 558 | Speak to the Hooded One to travel to Ogham. | Act4HoodedMentorOnTavakaiCured | later:HoodedMentorKingsmarch#3 | client | works (data) |
| 557 | Speak to Renly. | Visited-P1_Town | enter:P1_Town | client | works (data) |
| 556 | Travel to the Scorched Farmlands. | P1RenlyIntroAcceptQuestSeen | later:Renly#1 | client | works (data) |
| 555 | Explore the Scorched Farmlands. | Visited-P1_1 | enter:P1_1 | client | works (data) |
| 554 | Defeat Isolde of the White Shroud and Heldra of the Black Pyre. | P1_1BossesSeen | – | none | open |
| 553 | Approach the Darkness. | P1_1BossesDefeated | – | none | open |
| 552 | Find a way through the Darkness. | BlackwoodEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 551 | Enter the Stones of Serle. | AltarToTheFirstOnesEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 550 | Seek the help of the Fey Spirits to clear the way to the Blackwood. | Visited-P1_2 | enter:P1_2 | client | works (data) |
| 549 | Find a way to activate the Altar. | AltarToTheFirstOnesBossAltarSeen | – | none | open |
| 548 | Activate the Runed Megalith. | P1_2RunedMonolithSeen | – | none | open |
| 547 | Activate the remaining Megaliths. | P1_2RunedMonolithActivated | – | none | open |
| 546 | Find what the Megaliths are powering. | P1_2RunedMonolithsAllActivated | – | none | open |
| 545 | Approach the Altar. | P1_2RunedMonolithsAllActivated | – | none | open |
| 545 | ″ | AltarToTheFirstOnesBossAltarSeen | – | none | open |
| 544 | Defeat Siora, Blade of the Mists. | EzomyteReaperBossSeen | – | none | open |
| 543 | Await Una's arrival. | EzomyteReaperBossDefeatedJustNow | – | none | open |
| 542 | Speak to Una. | P1_2UnaSummoned | – | none | open |
| 541 | Return to the Darkness in Scorched Farmlands. | BlackwoodEntranceBuffObtained | – | none | open |
| 540 | Enter the Blackwood. | BlackwoodEntranceOpened | granted:P1_3; granted:P1_4 | client | works (data) |
| 539 | Find your way through the Blackwood. | Visited-P1_3 | enter:P1_3 | client | works (data) |
| 538 | Enter Holten. | HoltenEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 537 | Explore Holten. | Visited-P1_4 | enter:P1_4 | client | works (data) |
| 536 | Enter Holten Estate. | HoltenEstateEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 535 | Find the Thane and Lady. | Visited-P1_6 | enter:P1_6 | client | works (data) |
| 534 | Defeat the Thane and Lady. | ThaneAndLadySeen | – | none | open |
| 533 | Return to Renly in Ogham. | ThaneAndLadyDefeated | – | none | open |
| 532 | Quest Complete - You have convinced the Ezomytes to join you through your actions. | RenlyEndOfInterludePart1Seen | later:Renly#2 | client | works (data) |

### Recruit the Maraketh (Quest 92, InterludePart2)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 591 | Speak to the Hooded One to travel to the Bazaar. | Act4HoodedMentorOnTavakaiCured | later:HoodedMentorKingsmarch#3 | client | works (data) |
| 590 | Speak to Asala. | Visited-P2_Town | enter:P2_Town | client | works (data) |
| 589 | Speak to Zarka. | P2AsalaEnvoyIsLateSeen | later:MarakethMatriarch#1 | client | works (data) |
| 588 | Travel to The Khari Crossing and locate the tower of Ab Binayi to help guide your path … | P2ZarkaOnSelKhariSeen | later:MarakethMystic#0; later:MarakethMysticJadoArrived#0 | client | works (data) |
| 587 | Locate the Sel Khari Sanctuary. | Visited-P2_1 | enter:P2_1 | client | works (data) |
| 586 | Ascend the tower of Ab Binayi. | P2_1TowerEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 585 | Use the Wayfinder. | P2_1FirstGuideSeen | – | none | open |
| 584 | Follow the guide to locate other Wayfinders. | P2_1TowersActivated1 | – | none | open |
| 583 | Follow the guide to locate the final Wayfinder. | P2_1TowersActivated2 | – | none | open |
| 582 | Follow the guide to the Temple of the Water Guard. | P2_1TowersActivated3 | – | none | open |
| 581 | Enter the Pools of Khatal. | PoolsOfKhatalEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 580 | Explore the Pools of Khatal. | Visited-P2_2 | enter:P2_2 | client | works (data) |
| 579 | Enter the Sel Khari Sanctuary. | SelKhariSanctuaryEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 578 | Search for the Water Guard Envoy and Grand Barya. | Visited-P2_3 | enter:P2_3 | client | works (data) |
| 577 | Defeat Elzarah, the Cobra Lord. | CaptainSandstormSeen | – | none | open |
| 576 | Speak to Asala. | PartTwoInterludeSerpentClanBossKilled | boss:CaptainSandstorm_ | client | works (data) |
| 575 | Explore the Khari Crossing in search of the Galai Gates. | AsalaInterludeTempleSeen | – | none | open |
| 574 | Enter the Galai Gates. | GalaiGatesEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 574 | ″ | AsalaInterludeTempleSeen | – | none | open |
| 573 | Traverse the Galai Gates. | Visited-P2_5 | enter:P2_5 | client | works (data) |
| 573 | ″ | AsalaInterludeTempleSeen | – | none | open |
| 572 | Defeat Vornas, the Fell Flame. | PartTwoInterludeFireBeastBossSeen | – | none | open |
| 572 | ″ | AsalaInterludeTempleSeen | – | none | open |
| 571 | Enter Qimah. | PartTwoInterludeFireBeastBossKilled | boss:FireBeastBoss; granted:P2_6 | client | works (data) |
| 571 | ″ | AsalaInterludeTempleSeen | – | none | open |
| 570 | Explore Qimah in search of the Ceremony Site. | Visited-P2_6 | enter:P2_6 | client | works (data) |
| 570 | ″ | AsalaInterludeTempleSeen | – | none | open |
| 569 | Locate the Sel Khari Sanctuary. | PartTwoInterludeJadoSeenWithoutSerpentClanBossKilled | – | none | open |
| 568 | Explore the Pools of Khatal. | Visited-P2_2 | enter:P2_2 | client | works (data) |
| 568 | ″ | PartTwoInterludeJadoSeenWithoutSerpentClanBossKilled | – | none | open |
| 567 | Search for the Water Guard Envoy and Grand Barya. That may provide a way to access to t… | Visited-P2_3 | enter:P2_3 | client | works (data) |
| 567 | ″ | PartTwoInterludeJadoSeenWithoutSerpentClanBossKilled | – | none | open |
| 566 | Summon Jado. | P2InterludeQimahSummonDjinnSeen | – | none | open |
| 566 | ″ | AsalaInterludeTempleSeen | – | none | open |
| 565 | Speak to Jado. | P2InterludeQimahDjinnSummoned | – | none | open |
| 565 | ″ | AsalaInterludeTempleSeen | – | none | open |
| 564 | Enter Qimah Reservoir. | P2InterludeQimahReservoirDoorOpen | granted:P2_7 | client | works (data) |
| 563 | Explore Qimah Reservoir. | Visited-P2_7 | enter:P2_7 | client | works (data) |
| 562 | Defeat Azmadi, the Faridun Prince. | P2InterludeQimahReservoirBossSeen | – | none | open |
| 561 | Interact with the Grand Barya. | P2_7BossDefeatedJustNow | – | none | open |
| 560 | Speak to Jado. | P2GrandBaryaInteractedWith | – | none | open |
| 559 | Quest Complete - You have defeated the Faridun Prince and disrupted the ritual. The Mar… | P2DjinnOrderAzmadiKilledSeen | – | none | open |

### Recruit the Vaal (Quest 93, InterludePart3)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 612 | Speak to the Hooded One to travel to Mount Kriar. | Act4HoodedMentorOnTavakaiCured | later:HoodedMentorKingsmarch#3 | client | works (data) |
| 611 | Speak to Doryani. | Visited-P3_Town | enter:P3_Town | client | works (data) |
| 610 | Ascend Mount Kriar beginning by travelling through the Ashen Forest. | P3DoryaniOnCuachicVaultSeen | later:Doryani#0 | client | works (data) |
| 609 | Explore the Ashen Forest. | Visited-P3_1 | enter:P3_1 | client | works (data) |
| 608 | Enter Kriar Village. | KriarVillageEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 607 | Explore Kriar Village. | Visited-P3_2 | enter:P3_2 | client | works (data) |
| 606 | Defeat the Crazed Azmeri. | P3_2BossSeen | – | none | open |
| 605 | Enter the Glacial Tarn. | P3_2BossDefeated | granted:P3_3; granted:P3_4 | client | works (data) |
| 604 | Explore the Glacial Tarn. | Visited-P3_3 | enter:P3_3 | client | works (data) |
| 603 | Defeat Rakkar, the Frozen Talon. | P3_3BossSeen | – | none | open |
| 602 | Enter the Kriar Peaks. | P3_3BossDefeated | granted:P3_5; granted:P3_6 | client | works (data) |
| 601 | Explore the Kriar Peaks. | Visited-P3_5 | enter:P3_5 | client | works (data) |
| 600 | Enter the Etched Ravine. | RavineEntranceSeen | – | none | open |
| 599 | Explore the Etched Ravine. | Visited-P3_6 | enter:P3_6 | client | works (data) |
| 598 | Defeat Stormgore. | P3_6BossSeen | – | none | open |
| 597 | Enter the Cuachic Vault. | P3_6BossDefeated | granted:P3_7 | client | works (data) |
| 596 | Explore the Cuachic Vault. | Visited-P3_7 | enter:P3_7 | client | works (data) |
| 595 | Defeat Zolin and Zelina. | P3_7BossSeen | – | none | open |
| 594 | Summon Doryani. | P3_7BossDefeatedJustNow | – | none | open |
| 593 | Speak to Doryani. | DoryaniSummonedCauchicVault | – | none | open |
| 592 | Quest Complete - You have convinced the Vaal to aid you. | DoryaniEndOfInterludePart3Seen | – | none | open |

### Siege of Oriath (Quest 94, InterludeToEndgameConnector)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 618 | Speak to Hooded One in Kingsmarch. | RenlyEndOfInterludePart1Seen | later:Renly#2 | client | works (data) |
| 618 | ″ | P2DjinnOrderAzmadiKilledSeen | – | none | open |
| 618 | ″ | DoryaniEndOfInterludePart3Seen | – | none | open |
| 617 | Take the Reward from Hooded One. | Act4HoodedMentorOnInterludesReturnedToNPC | later:HoodedMentorKingsmarch#9 | client | works (data) |
| 616 | Use the Book of Specialisation. | InterludeFinalSkillBookHeld | held:InterludeFinalSkillBook | client | not obtainable in 1.0 |
| 615 | Speak to Hooded One in Kingsmarch to travel to Oriath. | Act4HoodedMentorOnInterludesCompleteAndRewarded | – | none | open |
| 614 | Quest Complete - You have recruited the aid of the Ezomytes, Maraketh and Vaal but have… | Visited-G_Endgame_Town | enter:G_Endgame_Town | client | works (data) |
| 614 | ″ | Act4HoodedMentorOnInterludesCompleteAndRewarded | – | none | open |
| 613 | Quest Complete - You have recruited the aid of the Ezomytes, Maraketh and Vaal but have… | Act4HoodedMentor_InterludeComplete | – | none | open |

### Hostile Takeover (Quest 95, HideoutUnlock)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 868 | Find a suitable location to establish a Hideout. | AngeOnHostileTakeoverSeen | later:AngeKingsmarch#1 | client | works (data) |
| 867 | Speak to someone in Kingsmarch about the Singing Caverns. | G4_3_2SirenBossKilled | boss:SirenBoss; boss:SirenBossPretty | client | works (data) |
| 866 | Return to Ange. | G4_3_2SirenBossKilled | boss:SirenBoss; boss:SirenBossPretty | client | works (data) |
| 866 | ″ | Met-Ange | met:NPCs 548; met:NPCs 549 | client | works (data) |
| 865 | Speak to Ange to travel to Shoreline Hideout. | AngeOnSingingCavernsSeen | later:AngeKingsmarch#2 | client | works (data) |
| 864 | Clear the Shoreline. | HideoutShorelineClaimableEntered | enter:MapHideoutShoreline_Claimable; granted:G4_town | client | works (data) |
| 863 | Speak to Ange. | ShorelineHideoutClaimableCleared | – | none | open |
| 862 | Travel to your Hideout and speak to Ange. | AngeOnWhakapanuHideoutSeen | – | none | open |
| 861 | Speak to Ange in your Hideout. | ThisIsMyHideout | – | none | open |
| 861 | ″ | ShorelineHideoutClaimableCleared | – | none | open |
| 860 | Quest Complete - You have cleared the Shoreline and unlocked the Shoreline Hideout. | Visited-G4_Town | enter:G4_town | client | works (data) |
| 859 | Quest Complete - You have cleared the Shoreline and unlocked the Shoreline Hideout. | Visited-G4_Town | enter:G4_town | client | works (data) |

### Clearing the Way (Quest 96, InterludePart2ScorpionAndWorm)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 876 | Travel to the Khari Crossing. | P2InterludeScorpionAndWormQuestSeen | later:Risu#3 | client | works (data) |
| 875 | Find the Scorpion and Sandworm. | Visited-P2_1 | enter:P2_1 | client | works (data) |
| 874 | Defeat Akthi and Anundr. | P2InterludeScorpionAndWormSeen | – | none | open |
| 873 | Return to Risu in the Khari Bazaar. | PartTwoInterludeSandsDuoBossKilled | – | none | open |
| 872 | Take the Book of Specialisation from Risu. | P2InterludeScorpionAndWormQuestReturnedToNPC | later:Risu#4 | client | works (data) |
| 871 | Use the Book of Specialisation. | InterludePart2SkillBookHeld | held:InterludePart2SkillBook | client | not obtainable in 1.0 |
| 870 | Quest Complete - You have defeated the great scorpion and massive sandworm, opening the… | P2InterludeScorpionAndWormQuest_CruelComplete | – | none | open |
| 869 | Quest Complete - You have defeated the great scorpion and massive sandworm, opening the… | P2InterludeScorpionAndWormQuestRewardUsed | – | none | open |

### Howling Winds (Quest 97, InterludePart3YetiQuadrilla)

| n | Step | Needs | Set by | Source | Status |
|---|---|---|---|---|---|
| 886 | Find the Howling Caves. | Part3InterludeYetiQuestStarted | later:MonsterHunter#1 | client | works (data) |
| 885 | Enter the Howling Caves. | HowlingCavesEntranceSeen | Poe2QuestMarkers | client names + web | works (marker, tests) |
| 884 | Find the Yeti. | Visited-P3_4 | enter:P3_4 | client | works (data) |
| 883 | Defeat the Yeti. | P3_4YetiSeen | – | none | open |
| 882 | Pick up the Ice Tusks. | PartThreeInterludeArcticQuadrillaBossKilled | boss:IcyQuadrillaBoss | client | works (data) |
| 881 | Return the Ice Tusks to Hilda. | P3InterludeIceTusksHeld | held:IceTusks | client | works (data) |
| 880 | Take the Reward from Hilda. | P3InterludeIceTusksGiven | later:MonsterHunter#3; used:IceTusks | client | works (data) |
| 879 | Use the Book of Specialisation. | IceTusksSkillBookHeld | held:IceTusksSkillBook | client | works (data) |
| 878 | Quest Complete - You have defeated the Yeti and returned the Ice Tusks to Hilda. You al… | IceTusksQuest_CruelComplete | – | none | open |
| 877 | Quest Complete - You have defeated the Yeti and returned the Ice Tusks to Hilda. She ha… | IceTusksSkillBookComplete | – | none | open |
