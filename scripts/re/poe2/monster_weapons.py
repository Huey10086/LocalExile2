"""Writes data/poe2/monster-weapons.json: what each PoE2 monster variety holds (PORTING-POE2.md, "Monster weapons").

    python scripts/re/poe2/monster_weapons.py

A monster's Inventories component reads its slots from the creation data only (component builder 0x141d8ffb0, reader
0x141d90280): the server names what the monster holds. The client's own routine for that, 0x141da1630 (a variety
change), reads these MonsterVarieties columns (row size 1030), and so does this script:

- "weapon1" / "weapon2": Weapon1_ItemVisualIdentity (+0x124) / Weapon2_ItemVisualIdentity (+0x134), the HASH16 of each
  ItemVisualIdentity row in column order (the client takes one of them by rand() % n, 0x14102ec20);
- "back" / "helmet": Back_ItemVisualIdentity (+0x144) / Helmet_ItemVisualIdentity (+0x174), a HASH16;
- "mainClass" / "offClass": MainHand_ItemClass (+0x154) / OffHand_ItemClass (+0x164), the ItemClasses row (the hand
  record's type is the row + 1, 0x1425c0b80);
- "mainWieldable": the WieldableClasses row whose ItemClass is the main hand's class: the value of the stat
  main_hand_weapon_type (key 3), which the client's skill_projectiles_are_arrows calculator (0x14230aaf0) compares
  with 6, the Bow row.

A variety with none of these is left out. "itemClassStances" is the ItemStance column (+0x5e) of every ItemClasses row
(-1: none), which 0x141d912c0 puts into the record of an item of that class.

The monsters: every variety of data/poe2/monster-varieties*.json (variety_files.py).
POE2_MONSTER_WEAPONS_OUT writes elsewhere.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402
import variety_files  # noqa: E402

OUT = os.environ.get("POE2_MONSTER_WEAPONS_OUT") or os.path.join(REPO, "data", "poe2", "monster-weapons.json")


def main():
    ids = [v["id"] for v in variety_files.load()]
    by_id = {r["Id"]: r for r in dat.table("MonsterVarieties")}
    identity = [r["HASH16"] for r in dat.table("ItemVisualIdentity")]
    classes = dat.table("ItemClasses")
    wieldable = {r["ItemClass"]: i for i, r in enumerate(dat.table("WieldableClasses")) if r["ItemClass"] is not None}
    rows = []
    for variety in ids:
        r = by_id.get(variety)
        if r is None:
            continue
        entry = {"id": variety}
        for key, column in (("weapon1", "Weapon1_ItemVisualIdentity"), ("weapon2", "Weapon2_ItemVisualIdentity")):
            if r[column]:
                entry[key] = [identity[k] for k in r[column]]
        for key, column in (("back", "Back_ItemVisualIdentity"), ("helmet", "Helmet_ItemVisualIdentity")):
            if r[column] is not None:
                entry[key] = identity[r[column]]
        for key, column in (("mainClass", "MainHand_ItemClass"), ("offClass", "OffHand_ItemClass")):
            if r[column] is not None:
                entry[key] = r[column]
        if r["MainHand_ItemClass"] in wieldable:
            entry["mainWieldable"] = wieldable[r["MainHand_ItemClass"]]
        if len(entry) > 1:
            rows.append(entry)
    stances = [c["ItemStance"] if c["ItemStance"] is not None else -1 for c in classes]
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        f.write("{\"itemClassStances\": " + json.dumps(stances, separators=(",", ":")) + ",\n\"monsters\": [\n"
                + ",\n".join(" " + json.dumps(m, separators=(",", ":")) for m in rows) + "\n]}\n")
    bows = sum(1 for m in rows if m.get("mainClass") is not None and classes[m["mainClass"]]["Id"] == "Bow")
    print(f"{len(rows)} of {len(ids)} varieties hold something ({bows} with a bow) -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    dat.refuse_arguments(__doc__)
    main()
