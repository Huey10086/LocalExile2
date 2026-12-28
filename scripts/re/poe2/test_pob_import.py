"""pob_import.py on small made-up builds (no game files needed): python scripts/re/poe2/test_pob_import.py"""
import base64
import os
import tempfile
import unittest
import zlib

import pob_import

XML = '<PathOfBuilding2><Build className="Ranger" level="5"/><Import lastAccountHash="secret"/></PathOfBuilding2>'
CSD = '\ndescription\n\t1 attack_speed_+%\n\t1\n\t\t# "{0}% increased Attack Speed"\n'
BOW = {"id": "Metadata/Bow", "name": "Test Bow", "tags": ["bow"], "implicits": []}


class Rows:
    """mods.json with one row, of 5 to 10 % attack speed."""
    def find(self, reading, kinds, domain, tags):
        if [s for s, _ in reading] != ["attack_speed_+%"] or "prefix" not in kinds:
            return None
        value = reading[0][1]
        return {"id": "Speed1", "hash": 7, "stats": [["attack_speed_+%", 5, 10]]}, 5 <= value <= 10, 0


class ImportTests(unittest.TestCase):
    def read(self, text):
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "build.txt")
            with open(path, "w", encoding="utf-8") as f:
                f.write(text)
            return pob_import.read_build(path)

    def item(self, text):
        said = []
        item = pob_import.import_item(text, [BOW], {BOW["name"]: BOW}, Rows(), pob_import.descriptions(CSD),
                                      lambda what, thing, why: said.append((what, thing)))
        return item, said

    def test_the_saved_file_and_the_export_code_are_the_same_build(self):
        code = base64.urlsafe_b64encode(zlib.compress(XML.encode())).decode().rstrip("=")
        for text in (XML, code, code[:20] + "\n" + code[20:]):
            self.assertEqual("5", self.read(text).find("Build").get("level"))
        with self.assertRaises(SystemExit):
            self.read("not a code")

    def test_an_item_keeps_its_mods_and_names_what_it_cannot_map(self):
        item, said = self.item("Rarity: RARE\nStorm Song\nTest Bow\nItem Level: 80\nQuality: 20\nImplicits: 0\n"
                               "8% increased Attack Speed\nShoots cheese")
        self.assertEqual((80, 20, "Storm Song"), (item["itemLevel"], item["quality"], item["name"]))
        self.assertEqual([(7, [8])], [(m["hash"], m["values"]) for m in item["mods"]])
        self.assertEqual([("mods", "Test Bow: Shoots cheese")], said)

    def test_a_value_outside_the_range_is_kept_and_named(self):
        item, said = self.item("Rarity: RARE\nStorm Song\nTest Bow\nImplicits: 0\n12% increased Attack Speed")
        self.assertEqual([12], item["mods"][0]["values"])
        self.assertEqual(["approximate"], [what for what, _ in said])

    def test_an_unknown_base_is_named(self):
        self.assertEqual((None, [("items", "Storm Song")]), self.item("Rarity: RARE\nStorm Song\nNo Such Bow\nImplicits: 0"))


if __name__ == "__main__":
    unittest.main()
