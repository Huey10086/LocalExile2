"""Self-check of server_objects.py's NPC rules on hand-made NPCs rows (no game files needed).

    python scripts/re/poe2/test_server_objects.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")

The rows are build 26744644's (scripts/re/poe2/dat.py NPCs 283-301), cut down to the columns the rules read.
"""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import server_objects as so  # noqa: E402

NPCS = [
    {"Id": "Metadata/NPC/Four_Act1/HoodedMentor", "Metadata": "", "_10": None},                       # 279
    {"Id": "Metadata/NPC/Four_Act1/HoodedMentorAfterIronCount", "Metadata": "", "_10": 0},            # 280
    {"Id": "Metadata/NPC/Four_Act1/HoodedMentorOldForestInTree",                                       # 300
     "Metadata": "Metadata/NPC/Four_Act1/HoodedMentorOldForestInTree", "_10": None},
    {"Id": "Metadata/NPC/Four_Act1/UnaTreeSummonKneeling",                                             # 287
     "Metadata": "Metadata/Monsters/NPC/UnaTreeSummonKneeling", "_10": None},
    {"Id": "Metadata/NPC/Four_Act2/MarakethMatriarchWalk",                                             # build 27491293: 335
     "Metadata": "Metadata/NPC/Four_Act2/MarakethMatriarchCouncil", "_10": None},
    {"Id": "Metadata/NPC/Four_Act1/Finn", "Metadata": "", "_10": None},                               # build 27643583: 289
    {"Id": "Metadata/NPC/Four_Act1/FinnHoodedMentorInjured", "Metadata": "", "_10": 5},               # build 27643583: 292
    {"Id": "Metadata/NPC/League/Expedition/SagaHideout", "Metadata": "", "_10": 8},                   # build 27643583: 175
    {"Id": "Metadata/NPC/League/Expedition/Saga", "Metadata": "", "_10": None},
]
ROWS = {r["Id"]: i for i, r in enumerate(NPCS)}
TALK = {0: [{"index": 0, "category": "Gossip"}], 3: [{"index": 4, "category": "Quests"}],
        5: [{"index": 18, "category": "BuyItems"}, {"index": 19, "category": "CurrencyExchange"}],
        6: [{"index": 17, "category": "BuyItems"}, {"index": 18, "category": "CurrencyExchange"}]}


class NpcRules(unittest.TestCase):
    def test_an_id_is_built_from_its_own_ot_else_from_its_metadata_column(self):
        # The .ot files the bundles have (1.0 client's loader 0x142b0e6c0: "<Id>.ot" first, then the register's base).
        files = {"Metadata/Monsters/NPC/UnaTreeSummonKneeling": {}, "Metadata/NPC/Four_Act1/HoodedMentor": {},
                 "Metadata/MiscellaneousObjects/Stash": {}, "Metadata/NPC/NPC": {}, "Metadata/NPC/Four_Act6/AsalaExpanse": {}}
        # 1.0's row 1053: its Metadata is NPC.ot, but its own .ot adds a Transitionable and a StateMachine (G6_1's
        # "Buffer Underflow", 2026-12-24).
        npcs = NPCS + [{"Id": "Metadata/NPC/Four_Act6/AsalaExpanse", "Metadata": "Metadata/NPC/NPC", "_10": None}]
        rows = {r["Id"]: i for i, r in enumerate(npcs)}
        for built, type_id in (("Metadata/Monsters/NPC/UnaTreeSummonKneeling", "Metadata/NPC/Four_Act1/UnaTreeSummonKneeling"),
                               ("Metadata/NPC/Four_Act1/HoodedMentor", "Metadata/NPC/Four_Act1/HoodedMentor"),
                               ("Metadata/MiscellaneousObjects/Stash", "Metadata/MiscellaneousObjects/Stash"),
                               ("Metadata/NPC/Four_Act6/AsalaExpanse", "Metadata/NPC/Four_Act6/AsalaExpanse")):
            self.assertEqual(built, so.ot_of(npcs, rows, type_id, files))
            self.assertIn(built, so.ot_candidates(npcs, rows, [type_id]))

    def test_an_npc_that_is_also_a_monster_variety_is_built_from_that_rows_base(self):
        # The register files the varieties after the NPCs, under the same Id: 1.0's Dannig has a StateMachine and a Preload.
        dannig, base = "Metadata/Monsters/LeagueExpedition/NPC/ExpeditionDannig", "Metadata/Monsters/LeagueExpedition/NPC/Dannig"
        npcs = [{"Id": dannig, "Metadata": "Metadata/NPC/NPC", "_10": None}]
        files = {"Metadata/NPC/NPC": {}, base: {}}
        self.assertEqual(base, so.ot_of(npcs, {dannig: 0}, dannig, files, {dannig: base}))
        self.assertIn(base, so.ot_candidates(npcs, {dannig: 0}, [dannig], {dannig: base}))
        self.assertEqual(dannig, so.ot_of(npcs, {dannig: 0}, dannig, {**files, dannig: {}}, {dannig: base}))

    def test_an_npcs_id_is_built_from_its_own_ot_else_from_its_metadatas(self):
        una, una_ot = "Metadata/NPC/Four_Act1/UnaTreeSummonKneeling", "Metadata/Monsters/NPC/UnaTreeSummonKneeling"
        walk, council = "Metadata/NPC/Four_Act2/MarakethMatriarchWalk", "Metadata/NPC/Four_Act2/MarakethMatriarchCouncil"
        hooded, stash = "Metadata/NPC/Four_Act1/HoodedMentor", "Metadata/MiscellaneousObjects/Stash"
        self.assertEqual(sorted([una, una_ot, walk, council, hooded, stash]),
                         so.ot_candidates(NPCS, ROWS, [una, walk, hooded, stash]))
        files = dict.fromkeys([una_ot, walk, council, hooded, stash], {})   # the game has no .ot under Una's Id
        self.assertEqual(una_ot, so.ot_of(NPCS, ROWS, una, files))
        self.assertEqual(walk, so.ot_of(NPCS, ROWS, walk, files))
        self.assertEqual(hooded, so.ot_of(NPCS, ROWS, hooded, files))
        self.assertEqual(stash, so.ot_of(NPCS, ROWS, stash, files))
        # Neither file: the row's name (then reported as missing), never a type the row does not name.
        self.assertEqual(council, so.ot_of(NPCS, ROWS, walk, {}))
        self.assertEqual(hooded, so.ot_of(NPCS, ROWS, hooded, {}))

    def test_a_base_npcs_options_come_before_the_rows_own(self):
        # The injured Finn has NPCTalk rows of his own in another order; the client lists Finn's and sends their indices.
        finn = "Metadata/NPC/Four_Act1/Finn"
        self.assertEqual({"talkFrom": finn}, so.talk_fields(NPCS, 5, TALK))
        self.assertEqual({"talk": TALK[5], "talkFrom": finn}, so.talk_fields(NPCS, 6, TALK))
        # A base without rows: no option, also for a row with some of its own.
        self.assertEqual({"talk": [], "talkFrom": None}, so.talk_fields(NPCS, 7, TALK))
        self.assertEqual({"talk": [], "talkFrom": None}, so.talk_fields(NPCS, 7, {**TALK, 7: TALK[0]}))

    def test_options_are_its_base_columns_else_the_rows_own_else_none(self):
        self.assertEqual({"talkFrom": "Metadata/NPC/Four_Act1/HoodedMentor"}, so.talk_fields(NPCS, 0, TALK))
        self.assertEqual({"talk": TALK[0], "talkFrom": "Metadata/NPC/Four_Act1/HoodedMentor"}, so.talk_fields(NPCS, 1, TALK))
        # The Hooded One in the Grelwood's tree: no rows, no base. A name prefix would have given him the camp's options.
        self.assertEqual({"talkFrom": None}, so.talk_fields(NPCS, 2, TALK))
        self.assertEqual({"talkFrom": "Metadata/NPC/Four_Act1/UnaTreeSummonKneeling"}, so.talk_fields(NPCS, 3, TALK))

    def test_the_generation_lists_room_lines_tile_npcs_and_the_tile_sets_npcs(self):
        # `lg.ps1 poe2 objects` lines as Poe2.cs prints them (Root Hollow, seed 1, 2026-12-01).
        out = ("== G1_10\n"
               "   2 Metadata/MiscellaneousObjects/Checkpoint first (500, 400)\n"
               "   quest tile Metadata/Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake1 (1260, 632)\n"
               "   tile npc Metadata/NPC/Four_Act1/GrimTangleGlyph1 (849, 846)\n"
               "   tileset npc Metadata/NPC/Four_Act1/GrimTangleGlyph3\n")
        self.assertEqual({"Metadata/MiscellaneousObjects/Checkpoint", "Metadata/NPC/Four_Act1/GrimTangleGlyph1",
                          "Metadata/NPC/Four_Act1/GrimTangleGlyph3"}, so.objects_types(out))

    def test_a_monster_shaped_npc_has_its_monster_varieties_row(self):
        # Hand-made MonsterVarieties rows (the columns read); in build 26744644 Lachlann's NPCs Id is row 198's Id.
        rows = [{"Id": "Metadata/Monsters/Other", "LifeMultiplier": 150, "ObjectSize": 2}, {"Id": "Metadata/Monsters/NPC/BitterGuy", "LifeMultiplier": 100, "ObjectSize": 3}]
        varieties = so.monster_rows(rows)
        self.assertEqual({"row": 1, "lifeMultiplier": 100, "objectSize": 3}, varieties["Metadata/Monsters/NPC/BitterGuy"])
        self.assertNotIn("Metadata/NPC/Four_Act1/Finn", varieties)

    def test_only_a_type_whose_ot_sets_it_is_a_boss_checkpoint(self):
        # Checkpoint_Endgame_Boss.ot and the ordinary checkpoints of build 27491293, cut down to what is read.
        import ot_components
        parse = ot_components.parse
        files = {"Boss": parse('version 3\nextends "nothing"\nBaseEvents\n{\n\tserver_only = true\n\tset_boss_checkpoint = true\n}\n'
                               'StateMachine\n{\n\tdefine_shared_checkpoint_state = "checkpoint_state;"\n'
                               '\tdefine_shared_state = "reveal_minimap;"\n}\n'),
                 "Base": parse('version 3\nextends "nothing"\nBaseEvents\n{\n\tserver_only = true\n}\n'),
                 "Off": parse('version 3\nextends "Boss"\nBaseEvents\n{\n\tset_boss_checkpoint = false\n}\n'),
                 "Conquerors": parse('version 3\nextends "Boss"\n'), "CheckpointBoss": parse('version 3\nextends "Base"\n')}
        events = {t: so.base_events(ot_components.merge(t, files, {})) for t in files}
        self.assertEqual({"serialisationStartFlag": None, "bossCheckpoint": True}, events["Boss"])
        self.assertEqual(events["Boss"], events["Conquerors"])            # inherited
        for ordinary in ("Base", "Off", "CheckpointBoss"):                # the name says nothing
            self.assertEqual({"serialisationStartFlag": None}, events[ordinary])
        self.assertEqual([["checkpoint_state", 0], ["reveal_minimap", 0]], ot_components.merge("Boss", files, {})["shared_states"])

    def test_the_maps_checkpoints_are_the_two_endgame_rows_and_the_boss_areas_own(self):
        folder = "Metadata/MiscellaneousObjects/"
        rows = [{"Id": "Checkpoint", "EffectVirtualPath": folder + "Checkpoint"},
                {"Id": "EndgameCheckpoint", "EffectVirtualPath": folder + "Checkpoints/Checkpoint_Endgame"},
                {"Id": "EndgameBossCheckpoint", "EffectVirtualPath": folder + "Checkpoints/Checkpoint_Endgame_Boss"},
                {"Id": "KalguuranCheckpoint", "EffectVirtualPath": folder + "Checkpoints/Checkpoint_Kalguuran"}]
        self.assertEqual([folder + "Checkpoints/" + t for t in ("Checkpoint_Endgame", "Checkpoint_Endgame_Boss",
                          "CheckpointBoss_PinnacleAsh", "CheckpointBoss_VoodooKing")], so.map_checkpoints(rows))

    def test_the_interaction_sizes_come_from_the_whole_chain(self):
        import ot_components
        files = {"A": ot_components.parse('version 3\nextends "nothing"\nPositioned\n{\n\tobject_size = 4\n}\nInteractionAction\n{\n\tinteraction_distance_override = 15\n}\n'),
                 "B": ot_components.parse('version 3\nextends "A"\nPositioned\n{\n\tobject_size = 5\n}\n'),
                 "C": ot_components.parse('version 3\nextends "nothing"\nInteractionAction\n{\n}\n')}
        self.assertEqual({"size": 5, "distance": 15}, so.interaction(ot_components.merge("B", files, {})))
        self.assertEqual({"size": 0}, so.interaction(ot_components.merge("C", files, {})))

    def test_a_body_is_a_blocking_type_that_is_not_static(self):
        import ot_components
        def body(positioned, extra="", **more):
            files = {"A": ot_components.parse('version 3\nextends "nothing"\nPositioned\n{\n' + positioned + '\n}\n' + extra)}
            return so.body(ot_components.merge("A", files, {}), **more)
        self.assertEqual({"size": 3}, body("object_size = 3\nblocking = true"))
        self.assertEqual({"size": 3, "block_league_flag": "HaveGuild", "unblock_league_flag": "B"},
                         body('object_size = 3\nblocking = true\nblock_league_flag = "HaveGuild"\nunblock_league_flag = "B"'))
        self.assertEqual({"size": 2}, body("blocking = true", size=2))            # a monster-shaped one: its row's
        self.assertIsNone(body("object_size = 8\nblocking = true\nstatic = true"))  # its hull closes the ground
        self.assertIsNone(body("object_size = 5\nblocking = false"))
        self.assertIsNone(body("object_size = 7"))
        self.assertIsNone(body("object_size = 4\nblocking = true", switched=True))

    def test_a_script_that_switches_the_collision_is_found_in_the_whole_chain(self):
        texts = {"A.ot": "StateMachine { on_state_hide_1 = { RemoveCollidability(); } }", "B.ot": 'extends "A"', "C.ot": "Positioned { }"}
        self.assertTrue(so.switches_collision(["A", "B"], texts.get))
        self.assertFalse(so.switches_collision(["C", "missing"], texts.get))

    def test_base_events_start_flag_is_read_from_the_server_part_of_the_chain(self):
        # FarrowTreeOfSoulsSummon.ot's BaseEvents (build 26744644), cut down; the fallen Hooded One's has none.
        import ot_components
        farrow = ot_components.parse('version 3\nextends "nothing"\nBaseEvents\n{\n\tserver_only = true\n\n'
                                     '\tserialisation_start_flag = "ExpeditionQuestCatacombsUnlocked"\n}\nPreload\n{\n}\n')
        fallen = ot_components.parse('version 3\nextends "nothing"\nBaseEvents\n{\n}\nPreload\n{\n}\n')
        files = {"F": farrow, "H": fallen}
        self.assertEqual("ExpeditionQuestCatacombsUnlocked",
                         ot_components.merge("F", files, {})["base_events"].get("serialisation_start_flag"))
        self.assertIsNone(ot_components.merge("H", files, {})["base_events"].get("serialisation_start_flag"))

    def test_only_a_type_whose_ot_sets_it_is_a_boss_checkpoint(self):
        # Checkpoint_Endgame_Boss.ot and the ordinary checkpoints of build 27491293, cut down to what is read.
        import ot_components
        boss = ot_components.parse('version 3\nextends "nothing"\nBaseEvents\n{\n\tserver_only = true\n'
                                   '\tset_boss_checkpoint = true\n}\nStateMachine\n{\n'
                                   '\tdefine_shared_checkpoint_state = "checkpoint_state;"\n\tdefine_shared_state = "reveal_minimap;"\n}\n')
        base = ot_components.parse('version 3\nextends "nothing"\nBaseEvents\n{\n\tserver_only = true\n}\n')
        off = ot_components.parse('version 3\nextends "Boss"\nBaseEvents\n{\n\tset_boss_checkpoint = false\n}\n')
        files = {"Boss": boss, "Base": base, "Off": off,
                 "Conquerors": ot_components.parse('version 3\nextends "Boss"\n'),
                 "CheckpointBoss": ot_components.parse('version 3\nextends "Base"\n')}
        events = {t: so.base_events(ot_components.merge(t, files, {})) for t in files}
        self.assertEqual({"serialisationStartFlag": None, "bossCheckpoint": True}, events["Boss"])
        self.assertEqual(events["Boss"], events["Conquerors"])            # inherited
        for ordinary in ("Base", "Off", "CheckpointBoss"):                # the name says nothing
            self.assertEqual({"serialisationStartFlag": None}, events[ordinary])
        self.assertEqual([["checkpoint_state", 0], ["reveal_minimap", 0]], ot_components.merge("Boss", files, {})["shared_states"])

    def test_the_maps_checkpoints_are_the_two_endgame_rows(self):
        rows = [{"Id": "Checkpoint", "EffectVirtualPath": "Metadata/MiscellaneousObjects/Checkpoint"},
                {"Id": "EndgameCheckpoint", "EffectVirtualPath": "Metadata/MiscellaneousObjects/Checkpoints/Checkpoint_Endgame"},
                {"Id": "EndgameBossCheckpoint", "EffectVirtualPath": "Metadata/MiscellaneousObjects/Checkpoints/Checkpoint_Endgame_Boss"},
                {"Id": "KalguuranCheckpoint", "EffectVirtualPath": "Metadata/MiscellaneousObjects/Checkpoints/Checkpoint_Kalguuran"}]
        self.assertEqual(["Metadata/MiscellaneousObjects/Checkpoints/Checkpoint_Endgame",
                          "Metadata/MiscellaneousObjects/Checkpoints/Checkpoint_Endgame_Boss",
                          *so.BOSS_AREA_CHECKPOINTS], so.map_checkpoints(rows))

    def test_an_option_names_its_other_flags_and_whether_it_is_voiced(self):
        # NPCTalk 208 (Finn in the Hunting Grounds, "Ominous Altars"), cut to the columns read; QuestFlags rows renumbered.
        flags = ["NEVER_SET", "CanopyQuestReceived", "FinnHuntingGroundIntroduced"]
        row = {"_1": None, "_3": [], "_4": [1], "_5": [2, 1], "QuestFlags1": [2], "QuestFlag2": 2, "Category": 0,
               "Script": "triggerer.FinishNPCChat(); SetStateTo(depart, 1);", "NPCTextAudioKeys": [7638],
               "QuestRewardOffersKey": None}
        option = so.talk_option(row, ["Quests"], flags, [])
        self.assertEqual(["CanopyQuestReceived"], option["sets"])
        self.assertTrue(option["voiced"])
        self.assertEqual(("FinnHuntingGroundIntroduced", ["FinnHuntingGroundIntroduced"]), (option["finish"], option["start"]))
        # NPCTalk 88 (Renly's Tools): _18 holds league flags, of which the known ones take the option away.
        self.assertEqual(["CanopyQuestReceived", "CraftingBenchToolsUsed"], so.talk_option(dict(row, _18=[4026, 112]), ["Quests"], flags, [])["excludes"])
        # A story glyph: start and finish NEVER_SET, its Read flag only in _5; no NPCTextAudio, no "voiced".
        glyph = dict(row, _4=[], _5=[1], QuestFlags1=[0], QuestFlag2=0, Script="", NPCTextAudioKeys=[])
        option = so.talk_option(glyph, ["Gossip"], flags, [])
        self.assertEqual((None, [], ["CanopyQuestReceived"]), (option["finish"], option["start"], option["sets"]))
        self.assertNotIn("voiced", option)
        self.assertEqual("", option["text"])
        # NPCTalk 1627 (the wounded man), whose words are a TalkDialogue.
        self.assertTrue(so.talk_option(dict(glyph, TalkDialogue=[494]), ["Quests"], flags, [])["voiced"])

    def test_an_option_names_the_areas_it_is_offered_in(self):
        row = {"_1": 1, "_3": [], "_4": [], "_5": [], "QuestFlags1": [], "QuestFlag2": None, "Category": 0, "Script": "",
               "NPCTextAudioKeys": [], "QuestRewardOffersKey": None, "WorldArea1": [1]}
        self.assertEqual(["G4_3_2"], so.talk_option(row, ["Quests"], [], [], ["G4_1_2", "G4_3_2"])["areas"])
        self.assertNotIn("areas", so.talk_option(dict(row, WorldArea1=[]), ["Quests"], [], [], ["G4_1_2"]))

    def test_an_option_carries_the_line_the_client_writes_without_markup(self):
        row = {"_1": 20, "_3": [], "_4": [], "_5": [], "QuestFlags1": [], "QuestFlag2": None, "Category": 0, "Script": "",
               "NPCTextAudioKeys": [], "QuestRewardOffersKey": None, "DialogueOption": "<italic>{Lioneye}"}
        self.assertEqual("Lioneye", so.talk_option(row, ["Music"], [], [])["text"])
        self.assertEqual("Buy or Sell items", so.talk_option(dict(row, DialogueOption="Buy or Sell items"), ["BuyItems"], [], [])["text"])


    def test_a_quest_object_row_has_its_base_events(self):
        # 1_6 SummonAlly (build 27491293), cut down: without "baseEvents" the Gateway leaves a Preload type out.
        import quest_objects
        merged = {"components": ["Positioned", "BaseEvents", "Preload", "StateMachine"], "read": 4, "animated_object": None,
                  "shared_states": [["activated", 0]], "quest_flag_states": [], "shared_timers": [], "positioned": {},
                  "base_events": {}}
        row = quest_objects.object_row("Metadata/A", merged, {}, None)
        self.assertEqual({"serialisationStartFlag": None}, row["baseEvents"])
        merged["base_events"] = {"serialisation_start_flag": "TreeOfSoulsMentorReleased"}
        self.assertEqual({"serialisationStartFlag": "TreeOfSoulsMentorReleased"},
                         quest_objects.object_row("Metadata/A", merged, {}, None)["baseEvents"])
        merged["components"] = ["Positioned", "Buffs"]
        self.assertIsNone(quest_objects.object_row("Metadata/A", merged, {}, None))

    def test_the_arena_doors_and_the_boss_checkpoints_are_served(self):
        # BossForceFieldDoor.ot has no InteractionAction; a type without it is otherwise the client's own.
        door = ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"]
        self.assertTrue(so.served("Metadata/MiscellaneousObjects/BossForceFieldDoor", door))
        self.assertFalse(so.served("Metadata/Terrain/Doodads/Torch", door))
        self.assertTrue(so.served("Metadata/MiscellaneousObjects/CheckpointBoss", ["Positioned", "InteractionAction"]))
        # No NPCs row lists them, so the "campaign-npcs" run (install_data.py) has to name them.
        self.assertIn("Metadata/MiscellaneousObjects/CheckpointBoss", so.LATER_OBJECTS)
        # Nor the ship's waypoint of Act 4 (4_town/Objects/WaypointBoat.ot), which stands in neither of the folders.
        self.assertIn("Metadata/Terrain/Gallows/Act4/4_town/Objects/WaypointBoat", so.TOWN_WAYPOINTS)


if __name__ == "__main__":
    unittest.main()
