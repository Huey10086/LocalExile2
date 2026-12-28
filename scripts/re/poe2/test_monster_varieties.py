"""Self-check of monster_varieties.py's pack rows and endgame packs on hand-made tables (no game files needed).

    python scripts/re/poe2/test_monster_varieties.py
"""
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
_argv, sys.argv = sys.argv, sys.argv[:1]
import monster_varieties  # noqa: E402
sys.argv = _argv

GOLEM, SOLDIER = 0, 1


def pack(name, count, additional=(), formation=None):
    return {"Id": name, "WorldAreas": [0], "MinCount": count, "MaxCount": count, "BossMonsterSpawnChance": 0, "BossCount": 0,
            "BossMonsters": [], "_8": [3], "_18": False, "PackFormation": formation,
            "AdditionalMonsters": list(additional), "AdditionalCounts": [1] * len(additional)}


TABLES = {"EndgameMaps": [], "WorldAreas": [{"Id": "G1_3"}], "MonsterVarieties": [{"Id": "Golem"}, {"Id": "Soldier"}],
          "MonsterPacks": [pack("crowd", 2), pack("golem", 0, [GOLEM]), pack("nothing", 0), pack("patrol", 0, [GOLEM], formation=25),
                           pack("line", 3, formation=20)],
          "MonsterPackEntries": [{"MonsterPacksKey": i, "MonsterVarietiesKey": GOLEM if i == 1 else SOLDIER, "Weight": 1} for i in range(5)]}


class Packs(unittest.TestCase):
    def test_a_row_with_only_additional_monsters_is_kept(self):
        with mock.patch.object(monster_varieties.dat, "table", TABLES.__getitem__):
            rows = {r["id"]: r for r in monster_varieties.packs(["G1_3"])["G1_3"]}
        self.assertEqual({"crowd", "golem", "line"}, set(rows))      # "nothing" has no member; the tables do not settle the patrol's
        self.assertEqual((0, 0, [["Golem", 1]]), tuple(rows["golem"][k] for k in ("min", "max", "additional")))


def world(name, town=False, topologies=(1,), bosses=()):
    return {"Id": name, "IsTown": town, "Topologies": list(topologies), "Bosses_MonsterVarietiesKeys": list(bosses)}


def map_pack(name, areas, weights=()):
    return {"Id": name, "MinCount": 3, "MaxCount": 5, "WorldAreas": areas, "_8": list(weights), "_18": True, "BossMonsters": None,
            "BossMonsterSpawnChance": 0, "BossCount": 0, "AdditionalMonsters": None, "AdditionalCounts": None}


MAP_TABLES = {
    "WorldAreas": [world("G_Endgame_Town", town=True), world("MapBloomingField", bosses=[0, 1]), world("MapOther"), world("MapUnmade", topologies=())],
    "EndgameMaps": [{"WorldArea": 0, "MonsterPacks": []}, {"WorldArea": 1, "MonsterPacks": [0]}, {"WorldArea": 2, "MonsterPacks": []},
                    {"WorldArea": 3, "MonsterPacks": [0]}, {"WorldArea": None, "MonsterPacks": [1]}],
    # As in the game: the maps' own packs name only the hub in WorldAreas.
    "MonsterPacks": [map_pack("chaos-bloomserpent", [0], [40]), map_pack("pool", [0], [7]), map_pack("named", [2], [9])],
    "MonsterPackEntries": [{"MonsterPacksKey": p, "MonsterVarietiesKey": 0, "Weight": 1} for p in range(3)],
    "MonsterVarieties": [{"Id": "CrowBell", "Name": "Crowbell"}, {"Id": "DogTrader_", "Name": "[DNT-UNUSED] Dog Trader"}],
}


class EndgamePacks(unittest.TestCase):
    def setUp(self):
        patcher = mock.patch.object(monster_varieties.dat, "table", lambda name: MAP_TABLES.get(name, []))
        patcher.start()
        self.addCleanup(patcher.stop)

    def test_a_map_has_the_packs_endgamemaps_lists_for_it(self):
        links = monster_varieties.endgame_pack_links()
        found = monster_varieties.packs(sorted(links), links)
        self.assertEqual(["chaos-bloomserpent"], [p["id"] for p in found["MapBloomingField"]])
        self.assertEqual([("named", 9)], [(p["id"], p["weight"]) for p in found["MapOther"]])

    def test_the_hub_and_maps_without_a_level_get_none(self):
        self.assertEqual({"MapBloomingField", "MapOther"}, set(monster_varieties.endgame_pack_links()))

    def test_the_unused_placeholder_is_no_boss(self):
        self.assertEqual({"CrowBell"}, monster_varieties.bosses(["MapBloomingField"]))


if __name__ == "__main__":
    unittest.main()
