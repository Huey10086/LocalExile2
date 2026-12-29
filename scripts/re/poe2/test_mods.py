"""Item modifier table regression checks, without a client, generated files or network access: the weights, the experiments and
what an essence grants."""
import contextlib
import io
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
import mods  # noqa: E402


def mod(row, name, weight=0):
    return {"_row": row, "Id": name, "HASH16": row, "Name": "", "GenerationType": 2, "Domain": 1, "Level": 1, "ModType": 0,
            "IsUnscalable": False, "Families": [0], "SpawnWeight_Tags": [0], "SpawnWeight_Values": [weight],
            "ImplicitTags": [], "Tags": [], "Stat1": 0, "Stat1Value": [7, 10], "Stat2": None}


class EssenceModTests(unittest.TestCase):
    def generate(self, essence_mods, converted=False):
        tables = {
            "Tags": [{"Id": "default"}], "Stats": [{"Id": "test_stat"}], "ModFamily": [{"Id": "TestFamily"}],
            "GoldModPrices": [], "Words": [],
            "Mods": [mod(0, "Named"), mod(1, "ChoiceA"), mod(2, "ChoiceB"), mod(3, "Spawns", 1), mod(4, "Unused")],
            "BaseItemTypes": [{"Id": "test/Essence"}], "Essences": [{"BaseItemType": 0}],
            "ItemClasses": [{"Id": "Ring"}, {"Id": "Amulet"}],
            "EssenceTargetItemCategories": [{"ItemClasses": [0]}, {"ItemClasses": [1]}], "EssenceMods": essence_mods, "LiquidEmotionOutcomes": [],
            "Expedition2ElementalModConversions": [{"FireMod": 3, "ColdMod": 4, "LightningMod": None, "ChaosMod": None}] if converted else [],
        }
        with tempfile.TemporaryDirectory() as folder:
            out, none = Path(folder) / "mods.json", Path(folder) / "none.json"
            none.write_text('{"weights": [], "tags": []}', encoding="utf-8")
            with patch.object(mods.dat, "table", tables.__getitem__), patch.object(mods, "load_poe2db", return_value=[]), \
                    patch.object(mods, "EXPERIMENTS", str(none)), patch.object(mods, "EXPERIMENTS_OUT", str(none)), \
                    patch.object(mods, "OUT", str(out)), patch.object(mods, "WORDS_OUT", str(Path(folder) / "words.json")), \
                    contextlib.redirect_stderr(io.StringIO()):
                mods.main()
            return {m["id"]: m for m in json.loads(out.read_text(encoding="utf-8"))}

    def test_what_a_rune_of_aldur_makes_is_in_the_table_and_never_rolls(self):
        out = self.generate([], converted=True)
        self.assertEqual({"Spawns": "regular", "Unused": "converted"}, {i: m["source"] for i, m in out.items()})
        self.assertEqual([["default", 0]], out["Unused"]["spawnWeights"])

    def test_every_mod_an_essence_can_choose_is_in_the_table(self):
        out = self.generate([{"Essence": 0, "TargetItemCategory": 0, "Mod": 0, "OutcomeMods": []},
                             {"Essence": 0, "TargetItemCategory": 1, "Mod": None, "OutcomeMods": [1, 2, 3]}])
        self.assertEqual({"Named", "ChoiceA", "ChoiceB", "Spawns"}, set(out))
        self.assertEqual([["test/Essence", ["Ring"]]], out["Named"]["essences"])
        for name in ("ChoiceA", "ChoiceB", "Spawns"):
            self.assertEqual([["test/Essence", ["Amulet"]]], out[name]["essences"])
        self.assertEqual(("essence", [["default", 0]]), (out["ChoiceA"]["source"], out["ChoiceA"]["spawnWeights"]))
        self.assertEqual("regular", out["Spawns"]["source"])

    def test_rows_without_a_mod_or_a_target_add_nothing(self):
        out = self.generate([{"Essence": 0, "TargetItemCategory": 0, "Mod": None, "OutcomeMods": []},
                             {"Essence": 0, "TargetItemCategory": None, "Mod": 0, "OutcomeMods": [1]},
                             {"Essence": None, "TargetItemCategory": 0, "Mod": 0, "OutcomeMods": [1]}])
        self.assertEqual({"Spawns"}, set(out))
        self.assertNotIn("essences", out["Spawns"])


class TagsPutRight(unittest.TestCase):
    MOD = {"id": "PuppetMasterChance1", "spawnWeights": [["scepter", 1000, "guess"]]}

    def left(self, mod):
        made = {"weights": [], "tags": [{"id": "PuppetMasterChance1", "tag": "scepter", "becomes": "sceptre"}]}
        with contextlib.redirect_stderr(io.StringIO()):
            mods.check_experiments(made, [mod])
        return len(made["tags"])

    def test_a_tag_the_game_put_right_itself_needs_no_experiment(self):
        self.assertEqual(1, self.left(self.MOD))
        self.assertEqual(0, self.left({**self.MOD, "spawnWeights": [["sceptre", 1000, "guess"]]}))
        with self.assertRaisesRegex(ValueError, "out of date"):
            self.left({**self.MOD, "spawnWeights": [["wand", 1000, "guess"]]})


class Weights(unittest.TestCase):
    def test_pages_that_agree_give_one_weight(self):
        self.assertEqual((800, {}), mods.agreed({"Rings": 800, "Belts": 800}))
        self.assertEqual((500, {}), mods.agreed({"Daggers": 500}))
        self.assertEqual((500, {}), mods.agreed({"Daggers": 500, "Claws": 500}))

    def test_the_daggers_get_their_own_tag_beside_the_shared_one(self):
        for pages in ({"One_Hand_Maces": 750, "Daggers": 375}, {"Daggers": 375, "One_Hand_Maces": 750}):
            self.assertEqual((750, {"dagger": 375}), mods.agreed(pages))

    def test_any_other_disagreement_stops_the_run(self):
        with self.assertRaises(ValueError):
            mods.agreed({"Claws": 375, "One_Hand_Maces": 750})


class Evidence(unittest.TestCase):
    """poe2db-mods.json, the pages of patch 1.0.0c."""

    @classmethod
    def setUpClass(cls):
        cls.pages = {p["page"]: p for p in mods.load_poe2db()}

    def weights(self, page):
        return {m[0]: m[2] for m in self.pages[page]["mods"]["normal"]}

    def test_the_shields_are_three_classes(self):
        self.assertEqual(["TowerShield", "Targe", "CrestShield"], [self.pages[p]["class"] for p in ("Tower_Shields", "Targes", "Crest_Shields")])

    def test_the_daggers_have_numbers(self):
        daggers, maces = self.weights("Daggers"), self.weights("One_Hand_Maces")
        ids = [f"GlobalMeleeSkillGemLevelWeapon{i}" for i in (2, 3, 4, 5)]
        self.assertEqual([375, 250, 125, 50], [daggers[i] for i in ids])
        self.assertEqual([750, 500, 250, 100], [maces[i] for i in ids])
        self.assertEqual((500, 800, 80), (daggers["Dexterity1"], daggers["LocalAddedColdDamage1"], daggers["LocalAddedColdDamage10__"]))


class Experiments(unittest.TestCase):
    ROWS = [{"id": "M", "spawnWeights": [["bow", 1000, "guess"], ["spear", 750], ["default", 0]]}]

    def test_an_experiment_is_only_about_a_guess_of_its_number(self):
        good = {"id": "M", "tag": "bow", "before": 1000, "weight": 500, "source": "s"}
        mods.check_experiments({"weights": [good], "tags": [{"id": "M", "tag": "bow", "becomes": "sceptre"}]}, self.ROWS)
        for change in ({"before": 900}, {"tag": "spear", "before": 750}, {"tag": "axe"}, {"id": "N"}):
            with self.assertRaises(ValueError):
                mods.check_experiments({"weights": [{**good, **change}], "tags": []}, self.ROWS)
        with self.assertRaises(ValueError):
            mods.check_experiments({"weights": [], "tags": [{"id": "M", "tag": "bow", "becomes": "spear"}]}, self.ROWS)


if __name__ == "__main__":
    unittest.main()