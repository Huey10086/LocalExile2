"""The monster varieties monster_varieties.py wrote, for the generators that add to them (weapons, skills, hit types, mods,
clips, emerge): Act 1's file, then the later acts', the endgame maps' and the strongbox guards' when they were made."""
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
DATA = os.path.join(os.path.dirname(os.path.dirname(os.path.dirname(HERE))), "data", "poe2")
NAMES = ["monster-varieties.json", "monster-varieties-later.json", "monster-varieties-endgame.json",
         "monster-varieties-strongbox.json"]


def load(names=None, folder=DATA):
    """The rows of every file there is, one per Id: the first file's, as the Gateway takes them."""
    rows = {}
    for name in names or NAMES:
        path = os.path.join(folder, name)
        if os.path.exists(path):
            with open(path, encoding="utf-8") as f:
                for row in json.load(f):
                    rows.setdefault(row["id"], row)
    return list(rows.values())
