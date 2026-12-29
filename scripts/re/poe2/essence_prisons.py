"""Writes data/poe2/essence-prisons.json: the monsters imprisoned in essences, how often an area has one and what they hold.

    python scripts/re/poe2/essence_prisons.py

- essences: the Essences rows with a weight: the item type, "hash" (HASH32, by which the crystal's creation data names an essence and the
  client finds its row: 0x141914fd0, build 27491293), "tier" (its place in the UpgradeResult chain, 0 the lowest), "levels" and "weights"
  (columns DropLevel and _4, paired: from that area level on it has that weight; that they are paired so is inferred) and the
  modifiers its monster gets ("mod", "tank": the client reads both from the row and shows them).
- areas: WorldAreaLeagueChances by area: "chance" (+0x38, _10) and "repeat" (+0x3c, _11), in percent, as the client reads them for
  its CoreLeagues row 6, Essences (0x14225cd40).
- varietyHashes: MonsterVarieties HASH16 by row, by which the crystal names its monster (0x141914fd0).
- objects: the prison (Monolith), the small one of each other monster round it (MiniMonolith) and the two that rooms place (Monolith_Landmark), as quest_objects.py writes a type. The component
  Monolith's creation data is in ServerObjectPoe2.cs, MonolithPart.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import dat  # noqa: E402
import monster_varieties  # noqa: E402
import ot_components  # noqa: E402
import quest_objects  # noqa: E402

OUT = os.path.join(dat.REPO, "data", "poe2", "essence-prisons.json")
OBJECTS = ["Metadata/MiscellaneousObjects/Monolith", "Metadata/MiscellaneousObjects/MiniMonolith", "Metadata/Terrain/Gallows/Act2/2_6/Objects/QuestEssence",
           "Metadata/Terrain/Gallows/Act2/2_10_2/Objects/QuestEssence"]


def main():
    bases, mods, rows = dat.table("BaseItemTypes"), dat.table("Mods"), dat.table("Essences")
    below = {r["UpgradeResult"]: i for i, r in enumerate(rows) if r["UpgradeResult"] is not None}

    def tier(i):
        n = 0
        while i in below:
            i, n = below[i], n + 1
        return n

    essences = []
    for i, r in enumerate(rows):
        if not any(r["_4"]):
            continue
        if len(r["DropLevel"]) != len(r["_4"]):
            raise SystemExit(f"Essences row {i}: {r['DropLevel']} levels, {r['_4']} weights")
        essences.append({"type": bases[r["BaseItemType"]]["Id"], "name": bases[r["BaseItemType"]]["Name"], "hash": r["HASH32"],
                         "tier": tier(i), "levels": r["DropLevel"], "weights": r["_4"], "mod": mods[r["MonsterMod"]]["Id"],
                         "tank": [mods[m]["Id"] for m in r["MonsterTankMods"]]})
    chances, areas = dat.table("WorldAreaLeagueChances"), {}
    for a in dat.table("WorldAreas"):
        row = a["LeagueChances"]
        if row is not None and row < len(chances) and chances[row]["_10"] > 0:
            areas[a["Id"]] = {"chance": chances[row]["_10"], "repeat": chances[row]["_11"]}
    quest_objects.WRITABLE.add("Monolith")
    files = monster_varieties.load(OBJECTS)
    objects = [quest_objects.object_row(t, ot_components.merge(t, files, {}), {}, None) for t in OBJECTS]
    if None in objects:
        raise SystemExit("a prison has a component the server cannot write")
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump({"essences": essences, "areas": areas, "objects": objects, "varietyHashes": [r["HASH16"] for r in dat.table("MonsterVarieties")]}, f, separators=(",", ":"))
    print(f"{len(essences)} essences, {len(areas)} areas, {len(objects)} objects -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
