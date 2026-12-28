"""Writes data/poe2/monster-tags.json: which of the monster categories each PoE2 monster variety is tagged with.

    python scripts/re/poe2/monster_tags.py

MonsterCategories names six (Eldritch, Demon, Construct, Undead, Beast, Humanoid), each by a Tags row; a variety's own Tags
column holds one, two or three of them, and its MonsterCategory column the one the client shows. The stats "against Undead
enemies" and the like go by the tags (the client's calculators of them are named ..._requires_tags, 0x1427aa270, 0x1427aa210), so
all of them are written: {"<variety id>": ["undead", "humanoid"], ...}. A variety with none is left out.
POE2_MONSTER_TAGS_OUT writes elsewhere.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

OUT = os.environ.get("POE2_MONSTER_TAGS_OUT") or os.path.join(REPO, "data", "poe2", "monster-tags.json")


def main():
    categories = {r["Tag"]: r["Name"].lower() for r in dat.table("MonsterCategories")}
    tags = {r["Id"]: [categories[t] for t in r["Tags"] or [] if t in categories] for r in dat.table("MonsterVarieties")}
    tags = {k: v for k, v in tags.items() if v}
    if not tags:
        sys.exit("no variety has a category's tag: the tables' columns moved")
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("{\n" + ",\n".join(f"{json.dumps(k)}: {json.dumps(v)}" for k, v in sorted(tags.items())) + "\n}\n")
    print(f"{len(tags)} varieties -> {OUT}")


if __name__ == "__main__":
    main()
