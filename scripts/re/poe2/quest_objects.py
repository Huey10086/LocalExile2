"""Writes data/poe2/quest-objects.json: the quest objects of Acts 1 (wave 102) and 2 the server can create, with the components
the client deserializes for them, in the same row shape as data/poe2/server-objects.json (scripts/re/poe2/server_objects.py).

    python scripts/re/poe2/quest_objects.py ["C:/Program Files (x86)/Steam/steamapps/common/Path of Exile 2/Bundles2"]

- The types: TYPES below. Where the level puts each one (build 26744644):
  - CraftingBenchEzomyte: a room line of the camp's town_1.arm (the camp capture has it). Its row is written but not
    served from here: the Gateway's Poe2QuestObjects.Merge leaves it out, and Poe2Benches (wave 106, Game_POE2_BENCHES=1)
    serves the bench;
  - QuestChestBase (the Red Vale's rust obelisks): room lines of 1_5's encounter_N.arm rooms;
  - TreeOfSoulsNailStake1-3 (the rune stakes): Woods/GrimTangle/areatransitions/grimtangletransitiondown_02.tmd, a tile's
    objects (GameServer.Data AreaObjects.Poe2QuestTiles);
  - ExecutionerFemaleNPC (Leitis in Ogham Village): Woods/Village/Huts/villagearena_02.tmd, a tile's objects;
  - 1_6 SummonAlly (the Grim Tangle's summon point): a room line;
  - Metadata/NPC/Four_Act1/UnaGrimTangleSummon (NPCs row 288, Una with "Fey Spirits" ...): no level line; the server
    summons her at the SummonAlly. Created under the NPCs Id, as the Tree's Una below (her .ot's on_state_sing_1 names
    it: PlayTextAudio( UnaNewAfterSinging, 'Metadata/NPC/Four_Act1/UnaGrimTangleSummon' )), with the components of
    Metadata/Monsters/NPC/UnaGrimTangleSummon.ot (her Metadata column); before, she was created under the .ot path,
    which no NPCs row has as its Id, so the client had no options to offer;
  - 1_4 SummonAlly (the Tree of Souls' "Summon Una" point, ControllerObjectDisplayTextSummonUna): a room line of
    1_4/Rooms/tree_of_souls.arm (the G1_4 capture: (1255, 539), model player_portal/rig.ao). Its .ot preloads
    Metadata/NPC/Four_Act1/UnaTreeSummon and its MinimapIcon hides with UnaSummonAllySummoned;
  - Metadata/NPC/Four_Act1/UnaTreeSummon (NPCs row 286, Una with "The Hooded One", "Gather the Runes" ...): no level
    line; the server summons her at that point. Created under the NPCs Id (the client keys her dialogue on it, and her
    .ot's scripts name it: PlayTextAudio( …, 'Metadata/NPC/Four_Act1/UnaTreeSummon' )) with the components of the .ot
    her Metadata column names (Metadata/Monsters/NPC/UnaTreeSummon.ot; server_objects.ot_of). Her shared timer
    (stabthetree) is written as StateMachine's u32 + u8 (client reader 0x141e3ee40; "sharedTimers");
  - 1_11 SummonFinn, 1_12 SummonFinn, 1_12 SummonFinnBoss (the "Summon Finn" points, display_text
    ControllerObjectDisplayTextSummonFinn, model player_portal/rig.ao): room lines of the ritual rooms, each beside its
    ritual altar (1_11 ritual_01..05.arm, which tags it "finn_summon"; 1_12 ritual_N_0M.arm; the boss point in
    arena_bloodsparrow.arm beside CanopyBossRitualAltar). Their .ot preloads the Finn they bring;
  - Metadata/NPC/Four_Act1/FinnHuntingGrounds and FinnCanopy (NPCs rows 292, 293; NPCTalk 208-209 and 210-212): no
    level line; the server summons each at its point (Poe2QuestObjects.Summons);
  - QuestObjects/Four_Act1/GrimTangleRootsBlocking (the Grim Tangle's roots blocker: Positioned object_size 6, blocking,
    unblock_quest_flag GrimTangleRootsUnblocked, model Tools/Blocker_Proj_1_1_01.ao): four room lines of
    1_6/Rooms/entrance_1.arm, by the area's waypoint and SummonAlly. The Grim Tangle Una's "Fey Spirits" (NPCTalk 162)
    sets the flag (triggerer.Delay( 8.0, {SetQuestFlag(GrimTangleRootsUnblocked);}));
  - 1_7 GraveyardArenaDoorBlocker (the memorial gate's blockers: object_size 6, blocking, unblock_quest_flag_all
    GraveyardKeysUsed) and 1_7 GraveyardArenaExitDoor (the arena's exit door: object_size 3, blocking,
    unblock_quest_flag_all BitterGuyDestroyed; Transitionable: create_transitioned idle_open, on_transition open): room
    lines of the Cemetery's arena;
  - 1_4 HoodedMentorController (Positioned, Transitionable, an empty StateMachine; server_only): the object the fallen
    Hooded One's Preload names. No room line places it; the server spawns it by him and links them (S→C 0x2fe,
    Poe2MentorController).
  - 1_1 TutorialNPCZombie (the wounded man of the Riverbank): a tile's object (ZombieIntroFeature.tmd, cell (7, 18)). Before
    2026-12-23 only server-objects-later.json had him, so he was missing without Game_POE2_LATER_ACTS=1.
  - QuestObjects/Four_Act2/WaterGoddess_BurnInteract ("Ignite the Goddess", Act 2, used only with
    Game_POE2_LATER_ACTS=1): a room line of 2_4_2/Rooms/Unique/boss_01.arm, on the Water Goddess in the Buried Shrines.
    WaterGoddess_Fire (the Everburning Cinders), which her options' script names, is placed by no generated level.
  Each row gets "blocking" (Positioned object_size and its quest-flag keys) when the type blocks by a flag, and "body" as in
  server_objects.py.
- CLIENT_MADE below, with "clientMade": blockers the client makes itself (BaseEvents no_serialise, not server_only). The
  Gateway never sends them; it stops its own walk where they close the way (Poe2QuestBlocking.Held). Used only with
  Game_POE2_LATER_ACTS=1:
  - 2_town CaravanBlocker (block_quest_flag CaravanStopping), CaravanBlocker2 (unblock_quest_flag A2PerennialKingSlain) and
    CaravanUnblocker (block_quest_flag_all Visited-G3_1), object_size 10: room lines of 2_town's town_Worship.arm, all at
    (386, 351) across the caravan's side ramp, the way down to the Hooded One's reveal.
  The quest chests (Una/Lutebox and 1_13_2 BlacksmithChest: named points of 1_13_1's Road/feature_una_quest_01.arm and
  1_13's Unique/blacksmith.arm, "x y angle type" lines after the room's -1) are Chests rows, which chests.py writes to
  data/poe2/chests.json with their models; the Gateway takes them from there.
- The components: ot_components.py's merge of the .ot chain, as server_objects.py, up to the client's "read" count. Preload
  is kept: it carries no creation data, and the 1.0 client gives it a component index (0.5.5's builds none; the server
  leaves it out of the indexes there, MonsterObjectPoe2.NotBuilt).
- "baseEvents": the chain's serialisation_start_flag, as server_objects.py writes it (since 2026-12-23). Without it the
  Gateway leaves out every type with a Preload: the summon points (1_4 / 1_6 SummonAlly, SummonFinn, SummonFinnBoss).
- "talk": an NPC's NPCTalk rows, by the NPCs row whose Id or Metadata is the type (UnaGrimTangleSummon's row Id is
  Metadata/NPC/Four_Act1/UnaGrimTangleSummon, its Metadata the Monsters/NPC type); each option as server_objects.py's
  talk_option writes it ("sets", "voiced").

Left out, with the reason printed: the ritual altars (Buffs and Life components, which no server object writes), Lachlann
(Monsters/NPC/BitterGuy: a monster with NPC, Transitionable, SectorEvents and a shared timer) and the memorial gate
(1_7 GraveyardArenaDoor: no room line, point or tile object of build 26744644 places it).
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, os.path.dirname(HERE))
sys.path.insert(0, HERE)
BUNDLES = sys.argv[1] if len(sys.argv) > 1 else os.environ.get("POE2_BUNDLES")
sys.argv = sys.argv[:1] + ([BUNDLES] if BUNDLES else [])
import dat  # noqa: E402
import ot_components  # noqa: E402
import monster_varieties  # noqa: E402
from server_objects import (BLOCK_KEYS, base_events, body, interaction, monster_bases, ot_candidates, ot_of,  # noqa: E402
                            switches_collision, talk_option)

# QUEST_OBJECTS_OUT writes elsewhere (to compare a new output with the one in data/poe2 first).
OUT = os.environ.get("QUEST_OBJECTS_OUT") or os.path.join(REPO, "data", "poe2", "quest-objects.json")
TYPES = [
    # The wounded man of the Riverbank (NPCs row 683): placed by a tile, no room line.
    "Metadata/Terrain/Gallows/Act1/1_1/Objects/TutorialNPCZombie",
    "Metadata/Terrain/Gallows/Act1/1_town_ExileEncampment/Objects/CraftingBenchEzomyte",
    "Metadata/Terrain/Gallows/Act1/1_5/Objects/QuestChestBase",
    "Metadata/Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake1",
    "Metadata/Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake2",
    "Metadata/Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake3",
    "Metadata/Terrain/Gallows/Act1/1_6/Objects/SummonAlly",
    "Metadata/NPC/Four_Act1/UnaGrimTangleSummon",
    "Metadata/NPC/Four_Act1/ExecutionerFemaleNPC",
    "Metadata/Terrain/Gallows/Act1/1_4/Objects/SummonAlly",
    "Metadata/NPC/Four_Act1/UnaTreeSummon",
    "Metadata/Terrain/Gallows/Act1/1_11/Objects/SummonFinn",
    "Metadata/Terrain/Gallows/Act1/1_12/Objects/SummonFinn",
    "Metadata/Terrain/Gallows/Act1/1_12/Objects/SummonFinnBoss",
    "Metadata/NPC/Four_Act1/FinnHuntingGrounds",
    "Metadata/NPC/Four_Act1/FinnCanopy",
    "Metadata/QuestObjects/Four_Act1/GrimTangleRootsBlocking",
    "Metadata/Terrain/Gallows/Act1/1_7/Objects/GraveyardArenaDoorBlocker",
    "Metadata/Terrain/Gallows/Act1/1_7/Objects/GraveyardArenaExitDoor",
    "Metadata/Terrain/Gallows/Act1/1_4/Objects/HoodedMentorController",
    # Renly's toolbox in Ogham Village (1_13's blacksmith.arm): his tools lie by it.
    "Metadata/Terrain/Gallows/Act1/1_13/Objects/RenlysTools",
    # Sekhemas approach and trial rooms. The real altar and the introduction dummy share one cell.
    # Not SanctumProxGoal, the goal of the gauntlets: the client makes that one itself.
    "Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumRelicDevice",
    "Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumRelicDeviceDummy",
    "Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumMapDevice",
    "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumAscendancyDeviceFloor1",
    "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumEncounterTimerLever",
    "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumGenericLever",
    "Metadata/Monsters/MarakethSanctumTrial/Hazards/HourglassLethal",
    "Metadata/Monsters/MarakethSanctumTrial/Hazards/PortalRitual",
    # 2026-12-05: the Everburning Cinders by the Water Goddess (2_4_2 room line in G2_4_3, Keth's Buried Shrines):
    # Transitionable (create_untransitioned DisableTargetable, on_transition EnableTargetable), InteractionAction 32,
    # Render display_text G2WaterGoddessBurn. Served only with Game_POE2_LATER_ACTS=1 (its area) and the quest objects.
    "Metadata/QuestObjects/Four_Act2/WaterGoddess_BurnInteract",
    # Where the Horn of the Vastiri is blown (G2_town's town_Worship.arm; G2_town, Game_POE2_LATER_ACTS=1).
    "Metadata/Terrain/Gallows/Act2/2_town/Objects/ClearSandstorm",
    # Risu's cage in the Mawdun Mine (G2_10_2; Game_POE2_LATER_ACTS=1).
    "Metadata/Terrain/Gallows/Act2/2_10_2/Objects/RisuCage",
    # The Stone Altar that opens The Matlan Waterways and the lever at their end (G3_3, G3_2_2; Game_POE2_LATER_ACTS=1).
    "Metadata/Terrain/Gallows/Act3/3_2_1/Objects/WaterwaysUnlockControl",
    "Metadata/Terrain/Gallows/Act3/3_2_2/Objects/WaterLevelLever_FinalLever",
    # The door to the Temple of Kopec and the point that summons Alva in its arena (G3_town, G3_12).
    "Metadata/Terrain/Gallows/Act3/3_town/Objects/SunkenDoor",
    "Metadata/Terrain/Gallows/Act3/3_12/Objects/SummonAlva",
    # The other summon points of Acts 3 and 4 (G3_3, G3_2_2, G3_6_1, G3_6_2, G3_8, G4_2_2).
    "Metadata/Terrain/Gallows/Act3/3_2_1/Objects/SummonAlly",
    "Metadata/Terrain/Gallows/Act3/3_2_2/Objects/SummonAlly",
    "Metadata/Terrain/Gallows/Act3/3_6_1/Objects/SummonAlly",
    "Metadata/Terrain/Gallows/Act3/3_6_2/Objects/SummonAlly",
    "Metadata/Terrain/Gallows/Act3/3_9/Objects/SummonAlly",
    "Metadata/Terrain/Gallows/Act4/4_2_2/Objects/SummonAlly",
    # The door before the Beast's arena (G6_6_2 boss_transition.arm): a click opens it and the way behind it.
    "Metadata/Terrain/Gallows/Act6/6_6_2/Objects/BeastArenaDoor",
    # The sluice gate's lever above Mektul's arena (G3_9 boss.arm): a click pulls it and opens the lift down to him.
    "Metadata/Monsters/VaalForgeMaster/Objects/VaalForgeMasterSluceLever",
    # The secret doors of the Mausoleum of the Praetor and their switches (G1_8, tiles' objects).
    *(f"Metadata/Terrain/Maps/Crypt/Objects/CryptSecretDoor{t}" for t in ("", "Switch")),
    *(f"Metadata/Terrain/Gallows/Act1/1_8/Objects/MausoleumSecret{t}" for t in ("DoorSwitch", "Entrance")),
    # The Crowbell's arenas (G1_11): his two gates, his bell, the way out of the last one (a tile's object).
    *(f"Metadata/Terrain/Gallows/Act1/1_11/Objects/{t}" for t in ("EinharTrapGate1", "EinharTrapGate2", "BellCrowBell", "BossRootDoor")),
    # The way out behind the Executioner (G1_13_2), shut until he falls.
    "Metadata/Monsters/GuillotineExecutioner/Objects/StageBlocking",
    # The ballistas of the Prisoner's arena and their levers (G4_5_2): only their bolts end his phases.
    "Metadata/Terrain/Gallows/Act4/4_5_2/Objects/PrisonerBossArenaBallista",
    "Metadata/Terrain/Gallows/Act4/4_5_2/Objects/PrisonerBossArenaBallistaButton",
    # The cages Matiki is held in (G4_1_2, opened by a click once Krutog is dead; G4_7, scenery: its client script has no click).
    "Metadata/Terrain/Gallows/Act4/4_1_2/Objects/KaruiElderCage",
    "Metadata/Terrain/Gallows/Act4/4_7/Objects/KaruiElderCage",
    # The Eye of Hinekora (G4_4_1): the Well of Passing, the barrier it opens, and Navali's body.
    "Metadata/Terrain/Gallows/Act4/4_4_2/Objects/TOTA_Bowl",
    "Metadata/Terrain/Gallows/Act4/4_4_1/Objects/EntranceSpiritBarrier",
    "Metadata/Terrain/Gallows/Act4/4_4_1/Objects/EntranceSpiritBarrierBlocker",
    "Metadata/Terrain/Gallows/Act4/4_4_1/Objects/NavaliCorpse",
    # The places of Acts 2 and 3 with a reward for good: the shrine of the Sisters of Garukhan (G2_9_2, a tile's object) and its map
    # icon, the relic altar (G2_6, a tile's object), the two halves of Aggorat's altar (G3_16 boss_01.arm).
    "Metadata/Terrain/Gallows/Act2/2_9_2/Objects/KinarhaActivator",
    "Metadata/Terrain/Gallows/Act2/2_9_2/Objects/KinarhaMinimapIcon",
    "Metadata/Terrain/Gallows/Act2/2_6/Objects/MedallionUI",
    # The totems of Freya's prison at Journey's End (G4_2_2), the bells of Arastas (G4_8b) and of the Domes (G5_15), the Waterwheel
    # of the Cisterns (G5_3_1) with the nests on it and its map icon.
    "Metadata/Terrain/Gallows/Act4/4_2_2/Objects/KaruiPrisonStatue",
    *(f"Metadata/Terrain/Gallows/Act4/4_8b/Objects/Bell{b}" for b in ("Exalted", "Regal", "CosmeticAnimated")),
    *(f"Metadata/Terrain/Gallows/Act5/5_15/Objects/Bell{b}" for b in ("Chance", "Alchemy", "Regal", "CosmeticAnimated")),
    *(f"Metadata/Terrain/Gallows/Act5/5_3_1/Objects/WaterWheel{o}" for o in ("Cosmetic", "BlockerCosmetic", "MinimapIcon")),
    # Clicked once for a reward: the Gallows' hanged man (G1_14), the three urns of the Elemental Offering (G2_4_3), the
    # Trialmaster's Gift (G3_14).
    "Metadata/Terrain/Gallows/Act1/1_14/Objects/HangingBody",
    # The Blood Basin of G1_8 (vampire_landmark.arm) and the coffin that opens when it is used.
    "Metadata/Terrain/Gallows/Act1/1_8/Objects/BloodBasinLandmark",
    "Metadata/Terrain/Gallows/Act1/1_8/Objects/CoffinLandmark",
    "Metadata/Terrain/Gallows/Act2/2_4_2/Objects/MarakethOfferingFire",
    "Metadata/Terrain/Gallows/Act2/2_4_2/Objects/MarakethOfferingCold",
    "Metadata/Terrain/Gallows/Act2/2_4_2/Objects/MarakethOfferingLightning",
    "Metadata/Terrain/Gallows/Act3/3_14/Objects/UltimatumKey",
    # The golden idols of Utzaal and Aggorat ("Peculiar Fortunes"), each taken by a click.
    *(f"Metadata/Terrain/Gallows/Act3/{'3_14' if n <= 3 else '3_16'}/Objects/GoldIdol{n}" for n in range(1, 7)),
    # The Goddess of Justice of the Abandoned Prison's chapel (G4_5_1 chapel_01.arm).
    "Metadata/Terrain/Gallows/Act4/4_5_2/Objects/GoddessOfJusticeUI",
    "Metadata/Terrain/Gallows/Act3/3_16/Objects/SacrificialHeartPlace",
    "Metadata/Terrain/Gallows/Act3/3_16/Objects/SacrificialHeartDestroy",
    # The Cradle of the Nine (G5_13 arena.arm): the choosing ceremony's cast, seen from above through the arena's opening
    # (choosing_sequence 1 with Act5CradleFoundCeremony), and the sarcophagus the player uses after the fight.
    "Metadata/NPC/Four_Act5/5_13/ChoosingCeremonyCradleNPC",
    "Metadata/NPC/Four_Act5/5_13/ClericCradleA",
    "Metadata/NPC/Four_Act5/5_13/ClericCradleB",
    "Metadata/NPC/Four_Act5/5_13/ClericCradleC",
    "Metadata/NPC/Four_Act5/5_13/ClericCradleD",
    "Metadata/NPC/Four_Act5/5_13/CradleChildA",
    "Metadata/NPC/Four_Act5/5_13/CradleChildB",
    "Metadata/Terrain/Gallows/Act5/5_13/Objects/CradleSarcophagus",
    # The Halani Gates (G2_3): the first two gates and their mechanisms.
    *(f"Metadata/QuestObjects/Four_Act2/Gates_{t}" for t in ("Switch", "Switch2", "Gate1", "Gate2")),
    # The stone altar of Jiquani's Machinarium (G3_6_1).
    "Metadata/Terrain/Gallows/Act3/3_6_1/Objects/KeyPedestal_Entrance",
    # The Domes (G5_15): the Sea Gate and its lever.
    "Metadata/Terrain/Gallows/Act5/5_15/Objects/SeaGateLever",
    "Metadata/Terrain/Gallows/Act5/5_15/Objects/ExitGate",
    # The cross Cedrus is tied to in the Harbour (G5_1): enabled 1 makes it a target.
    "Metadata/Terrain/Gallows/Act5/5_1/Objects/CedrusCrossInteract",
    # Act 5's summon points: "Summon Cedrus" in the Plaza of Patrons and the Cradle, with Elwynian in the Fallen Estates, with
    # the Hooded One in the Eternal Pantheon. Their .ot files preload whom they bring.
    "Metadata/Terrain/Gallows/Act5/5_5/Objects/SummonAlly",
    "Metadata/Terrain/Gallows/Act5/5_7/Objects/SummonAlly",
    "Metadata/Terrain/Gallows/Act5/5_10/Objects/SummonAlly",
    "Metadata/Terrain/Gallows/Act5/5_13/Objects/SummonAlly",
    # The High Templar's Estate (G5_11): the four busts and their plinths.
    *(f"Metadata/Terrain/Gallows/Act5/5_11/Objects/{t}{n}" for t in ("KeyBustDispenser", "KeySocket") for n in (1, 2, 3, 4)),
    # The cocoons Asala, Doryani and Tavakai are freed from in their dreams (G6_2, G6_3, G6_4).
    "Metadata/Terrain/Gallows/Act6/6_2/Objects/AsalaDreamCocoon",
    "Metadata/Terrain/Gallows/Act6/6_3/Objects/DoryaniDreamCocoon",
    "Metadata/Terrain/Gallows/Act6/6_4/Objects/TavakaiDreamCocoon",
    # The Deserted Post below Plunder's Point (G4_13, Game_POE2_DESERTED_POST=1): the Verisium and its well.
    *(f"Metadata/Terrain/Gallows/Leagues/Expedition/SubArea_Kalguur/Objects/{t}" for t in ("VerisiumObjectAct4", "WellVerisiumAct4", "SummonAllyAct4")),
    # Plunder's Point's explosives (Game_POE2_EXPLOSIVES=1).
    *(f"Metadata/MiscellaneousObjects/Expedition/{t}" for t in ("ExpeditionDetonatorTreasureIsland", "ExpeditionExplosive", "ExpeditionMarker")),
    "Metadata/Terrain/Gallows/Leagues/Expedition/Objects/ExpeditionPlundersPointDoor",
]
CLIENT_MADE = [
    "Metadata/Terrain/Gallows/Act2/2_town/Objects/CaravanBlocker",
    "Metadata/Terrain/Gallows/Act2/2_town/Objects/CaravanBlocker2",
    "Metadata/Terrain/Gallows/Act2/2_town/Objects/CaravanUnblocker",
]
LEFT_OUT = {
    "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyRitualAltar": "Buffs and Life components",
    "Metadata/Terrain/Gallows/Act1/1_12/Objects/CanopyBossRitualAltar": "Buffs and Life components",
    "Metadata/Terrain/Gallows/Act1/1_11/Objects/HuntingGroundsRitualAltar": "Buffs and Life components",
    "Metadata/Monsters/NPC/BitterGuy": "a monster (Actor, Monster, Inventories, SectorEvents) with a shared timer",
    "Metadata/Terrain/Gallows/Act1/1_7/Objects/GraveyardArenaDoor": "nothing in build 26744644 places it",
}
WRITABLE = {"Positioned", "BaseEvents", "Animated", "InteractionAction", "NPC", "MinimapIcon", "Stats", "Pathfinding",
            "Transitionable", "StateMachine", "Functions", "ControlZone", "Preload", "TriggerableBlockage"}


def object_row(type_id, merged, talk, npc_row, ot=None, switched=False):
    """One type's row, from its merged .ot chain (ot_components.merge); None when the server cannot write a component."""
    components = merged["components"][:merged["read"]]
    # As server_objects.py: a type that is no monster has its Life and Actor written with its base_maximum_life.
    living = {"Life", "Actor", "Buffs"} if merged.get("maximum_life") else set()
    if any(c not in WRITABLE | living for c in components):
        return None
    npc = "NPC" in components
    row = {"id": type_id, "components": components, "model": merged["animated_object"],
           "sharedStates": merged["shared_states"], "questFlagStates": merged["quest_flag_states"],
           "talk": talk.get(npc_row, []) if npc else [], "npcRow": npc_row if npc else None,
           "baseEvents": base_events(merged)}
    if living & set(components):
        row["maximumLife"] = merged["maximum_life"]
    if "InteractionAction" in components:
        row["interaction"] = interaction(merged)
    if merged["shared_timers"]:
        # define_shared_timer entries: StateMachine's data carries a u32 + u8 per timer after the states (the client
        # throws unless the counts match the type; reader 0x141e3ee40, InstanceEntities.StateMachineData).
        row["sharedTimers"] = len(merged["shared_timers"])
    if ot and ot != type_id:
        row["ot"] = ot
    if blocking := blocking_of(merged["positioned"]):
        row["blocking"] = blocking
    if stands := body(merged, switched):
        row["body"] = stands
    return row


def blocking_of(positioned):
    """Positioned's quest-flag blocking (the client applies it to its own walk; the server's estimate follows it), or None."""
    if str(positioned.get("blocking", "false")).lower() != "true" or not any(k in positioned for k in BLOCK_KEYS):
        return None
    return {"size": int(positioned.get("object_size", 0)), **{k: positioned[k] for k in BLOCK_KEYS if k in positioned}}


def client_made(types, files):
    """The rows of blockers the client makes itself. A type that the server would have to send, or that blocks nothing, is
    left out: holding it closed without the client doing the same would only pull the two walks apart."""
    rows = []
    for t in types:
        m = ot_components.merge(t, files, {})
        events, blocking = m["base_events"], blocking_of(m["positioned"])
        why = (f".ot missing for {', '.join(m['missing'])}" if m["missing"]
               else "not made by the client" if events.get("no_serialise") != "true" or events.get("server_only") == "true"
               else "no quest-flag blocking" if blocking is None else None)
        if why:
            print(f"{t}: left out ({why})", file=sys.stderr)
            continue
        rows.append({"id": t, "components": m["components"][:m["read"]], "clientMade": True, "blocking": blocking})
        print(f"{t}: made by the client, {blocking}", file=sys.stderr)
    return rows


def main():
    npcs = dat.table("NPCs")
    npc_ids = {r["Id"]: i for i, r in enumerate(npcs)}
    bases = monster_bases()
    files = monster_varieties.load(sorted(set(ot_candidates(npcs, npc_ids, TYPES, bases)) | set(LEFT_OUT) | set(CLIENT_MADE)))
    ots = {t: ot_of(npcs, npc_ids, t, files, bases) for t in TYPES}
    npc_rows = {}
    for i, r in enumerate(npcs):
        for key in (r["Id"], r.get("Metadata")):
            if key:
                npc_rows.setdefault(key, i)
    categories = [r["Id"] for r in dat.table("NPCTalkCategory")]
    flag_ids = [r["Id"] for r in dat.table("QuestFlags")]
    area_ids = [r["Id"] for r in dat.table("WorldAreas")]
    offer_ids = [r["Id"] for r in dat.table("QuestRewardOffers")]

    talk = {}
    for r in dat.table("NPCTalk"):
        if r["NPCKey"] is not None and r["Category"] is not None:
            talk.setdefault(r["NPCKey"], []).append(talk_option(r, categories, flag_ids, offer_ids, area_ids))
    for t, why in LEFT_OUT.items():
        print(f"{t}: left out ({why})", file=sys.stderr)
    rows = []
    for t in TYPES:
        m = ot_components.merge(ots[t], files, {})
        if m["missing"]:
            print(f"{t}: .ot missing for {', '.join(m['missing'])}", file=sys.stderr)
            continue
        row = object_row(t, m, talk, npc_rows.get(t), ots[t], switches_collision(m["chain"], monster_varieties.read_text))
        if row is None:
            print(f"{t}: left out (components {[c for c in m['components'][:m['read']] if c not in WRITABLE]})", file=sys.stderr)
            continue
        rows.append(row)
        print(f"{t}: {', '.join(row['components'])}", file=sys.stderr)
    rows += client_made(CLIENT_MADE, files)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        f.write("[\n" + ",\n".join(" " + json.dumps(r, separators=(",", ":")) for r in rows) + "\n]\n")
    print(f"{len(rows)} types -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
