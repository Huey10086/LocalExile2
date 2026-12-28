"""Self-check of bosses.py's areas on hand-made rows (no game files needed).

    python scripts/re/poe2/test_bosses.py          (or: python -m unittest discover scripts/re/poe2 -p "test_*.py")
"""
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import bosses  # noqa: E402
import monster_mods  # noqa: E402


def area(name, level, rows, is_map=False):
    return {"Id": name, "AreaLevel": level, "IsMapArea": is_map, "Bosses_MonsterVarietiesKeys": rows}


AREAS = [area("G1_5", 5, [40, 40, 40]), area("G1_12", 12, [50]), area("MapCrypt", 65, [40], is_map=True), area("G1_town", 15, None)]
SECOND_FORM = "Metadata/Monsters/VoodooKing/VoodooKingBoss3"
BY_ID = {"Metadata/Monsters/VoodooKing/VoodooKingBoss2": 50, SECOND_FORM: 51}


class Areas(unittest.TestCase):
    def test_an_area_that_names_a_boss_three_times_is_listed_three_times(self):
        red_vale = {"area": "G1_5", "level": 5}
        self.assertEqual([red_vale] * 3, bosses.boss_areas(AREAS, BY_ID, with_maps=False)[40])
        self.assertEqual([red_vale] * 3 + [{"area": "MapCrypt", "level": 65}], bosses.boss_areas(AREAS, BY_ID)[40])

    def test_a_second_form_is_added_once_to_the_firsts_area(self):
        freythorn = [{"area": "G1_12", "level": 12}]
        self.assertEqual(freythorn, bosses.boss_areas(AREAS, BY_ID)[50])
        self.assertEqual(freythorn, bosses.boss_areas(AREAS, BY_ID)[51])

    def test_a_boss_only_the_arena_s_room_places_has_that_area(self):
        # QuestStates row 190 needs his death beside Ekbab's; WorldAreas G2_5_2 names Ekbab alone.
        iktab = "Metadata/Monsters/BoneCultists/BoneCultist_Necromancer/BoneCultist_NecromancerBoss"
        areas = [*AREAS, area("G2_5_2", 22, [718])]
        found = bosses.boss_areas(areas, {**BY_ID, iktab: 830})
        self.assertEqual([{"area": "G2_5_2", "level": 22}], found[830])
        self.assertEqual([{"area": "G2_5_2", "level": 22}], found[718])
        self.assertEqual(["Ekbab", iktab], monster_mods.unique_bosses(areas[-1], {718: {"Id": "Ekbab"}}))
        self.assertEqual([], monster_mods.unique_bosses(area("G2_5_1", 22, None), {}))

    def test_a_part_of_a_boss_has_no_area(self):
        tail = "Metadata/Monsters/MudBurrower/MudBurrowerTailBoss_"
        self.assertEqual([], bosses.boss_areas(AREAS, {**BY_ID, tail: 60})[60])


class ObjectTypes(unittest.TestCase):
    FILES = {
        "Child": 'extends "Metadata/Base"\nStats\n{\n\tset_monster_delay_item_drops_millis = 5500\n}\nclient\n{\n}\n',
        "Metadata/Base": 'extends "nothing"\nActor\n{\n\tleveled_starting_effects = "CTS1BossFightStart"\n}\n'
                         'Stats\n{\n\tset_monster_delay_item_drops_millis = 100\n}\n',
        "ClientOnly": "client\n{\n\tset_monster_delay_item_drops_millis = 7\n}\n",
    }

    def setUp(self):
        self.read, bosses.ot_text = bosses.ot_text, lambda path: self.FILES.get(path[:-3])

    def tearDown(self):
        bosses.ot_text = self.read

    def test_the_childs_drop_delay_wins_and_the_client_block_is_not_read(self):
        self.assertEqual([5500, 100, None], [bosses.drop_delay([t]) for t in ("Child", "Metadata/Base", "ClientOnly")])
        self.assertEqual(["CTS1BossFightStart"], bosses.starting_effects(["Child"]))


class Types(unittest.TestCase):
    def test_a_variety_is_built_from_its_own_ot_else_from_its_base_and_then_its_other_types(self):
        cached = {"Own.ot"}
        row = lambda i, base, more: {"Id": i, "BaseMonsterTypeIndex": base, "InheritsFrom": more}
        with mock.patch.object(bosses.dat, "fetch"), mock.patch.object(bosses.dat, "cached", side_effect=lambda p: p), \
                mock.patch.object(bosses.dat.os.path, "exists", side_effect=lambda p: p in cached):
            roots = bosses.dat.ot_roots([row("Own", "Base", ["Buff"]), row("Vine", "Base", ["Immobile", "nothing"]), row("Bare", "", None)])
        self.assertEqual({"Own": ["Own"], "Vine": ["Base", "Immobile"], "Bare": []}, roots)

    def test_the_effects_of_every_type_are_granted_the_last_types_first(self):
        texts = {"Base.ot": 'Actor { leveled_starting_effects = "A;B" }', "Buff.ot": 'Actor { leveled_starting_effects = "C, A" }'}
        with mock.patch.object(bosses, "ot_text", side_effect=texts.get):
            self.assertEqual(["C", "A", "B"], bosses.starting_effects(["Base", "Buff"]))


class Projectiles(unittest.TestCase):
    TABLES = {
        "Projectiles": [{"Id": "Plain", "ProjectileSpeed": 1, "CollisionRadius": 1, "UseTargetLocation": False},
                        {"Id": "Yama", "ProjectileSpeed": 700, "CollisionRadius": 2, "UseTargetLocation": False}],
        "ProjectilesArtVariations": [{"Id": "soulrend", "Variant": 0, "Projectiles": [0]}, {"Id": "soulrend", "Variant": 1003, "Projectiles": [1]}],
        "SkillArtVariations": [{"ProjectileArt": [0], "ActiveSkill": [7], "Stat": 0}],
    }

    def test_a_soulrend_takes_the_projectile_of_its_art_variation(self):
        with mock.patch.object(bosses.projectile_art.dat, "table", side_effect=self.TABLES.get):
            shot = bosses.projectile_art.resolver(["skill_art_variation"])
        self.assertEqual({"id": "Yama", "speed": 700, "radius": 2, "useTarget": False}, shot({"ActiveSkill": 7, "_22": 1003}, {}))
        self.assertEqual("Plain", shot({"ActiveSkill": 7, "_22": 0}, {})["id"])
        self.assertIsNone(shot({"ActiveSkill": 8, "_22": 1003}, {}))

    def test_the_types_are_the_skills_with_the_added_and_without_the_excluded_ones(self):
        e = {"ActiveSkill": 0, "AddedActiveSkillTypes": [2], "ExcludedActiveSkillTypes": [1]}
        self.assertEqual(["Spell", "Area"], bosses.projectile_art.types_of(e, [{"ActiveSkillTypes": [0, 1]}], ["Spell", "Attack", "Area"]))


if __name__ == "__main__":
    unittest.main()
