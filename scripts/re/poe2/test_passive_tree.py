"""Self-check of passive_tree.py's refund prices on hand-made rows (no game files needed).

    python scripts/re/poe2/test_passive_tree.py
"""
import contextlib
import io
import json
import os
import sys
import tempfile
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import passive_tree  # noqa: E402


def skill(row, graph, expansion):
    return {"_row": row, "PassiveSkillGraphId": graph, "Ascendancy": None, "Characters": [], "IsExpansion": expansion, "_24": 3}


TABLES = {
    "PassiveSkills": [skill(0, 100, False), skill(1, 101, True)], "QuestFlags": [], "Ascendancy": [],
    "AscendancyPassiveSkillOverrides": [], "ClassPassiveSkillOverrides": [{"CharacterToOverrideFor": 1, "SkillToOverride": 0, "Override": 1}], "QuestStaticRewards": [],
    "GameConstants": [{"Id": "Other", "Value": 1, "Divisor": 1}, {"Id": "AscendancyRespecCost", "Value": 7, "Divisor": 1}],
}


class RefundPrices(unittest.TestCase):
    def test_the_constant_and_an_expansion_nodes_own_factor_are_written(self):
        with tempfile.TemporaryDirectory() as d:
            graph, out = os.path.join(d, "graph.psg"), os.path.join(d, "passive-tree.json")
            open(graph, "wb").close()
            with mock.patch.object(passive_tree.dat, "table", TABLES.__getitem__), mock.patch.object(passive_tree.dat, "fetch"), \
                    mock.patch.object(passive_tree.dat, "cached", return_value=graph), mock.patch.object(passive_tree, "OUT", out), \
                    mock.patch.object(passive_tree, "read_graph", return_value=([100], {100: {101}, 101: {100}})), \
                    contextlib.redirect_stderr(io.StringIO()):
                passive_tree.main()
            with open(out, encoding="utf-8") as f:
                tree = json.load(f)
        self.assertEqual(7, tree["ascendancyRespecCost"])
        self.assertEqual({"101": 3}, {g: n["refundFactor"] for g, n in tree["nodes"].items() if "refundFactor" in n})
        self.assertEqual({"1": {"100": 101}}, tree["classOverrides"])


if __name__ == "__main__":
    unittest.main()
