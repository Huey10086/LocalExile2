"""Writes data/poe2/strongboxes.json: which strongboxes an area can have, how often, and their modifiers. The boxes' own object
types are in chests.json (chests.py), their guards in monster-varieties-strongbox.json and monster-packs-strongbox.json
(POE2_STRONGBOX=1 monster_varieties.py).

    python scripts/re/poe2/strongboxes.py

- boxes: the Strongboxes rows with a weight (SpawnWeight) that are no Expedition's: the chest type, its levels (Chests MinLevel,
  MaxLevel), its packs (number_of_packs_to_summon of its own mods), its tags and "items" (column _2: 5 for the kinds that hold one
  sort of item, 7, and 12 for the Large Strongbox, "contains more items"; taken as the number of items: inferred).
- areas: WorldAreaLeagueChances by area: "chance" (+0x5c, _19) and "repeat" (+0x60, _20), in percent, as the client reads them
  for its CoreLeagues row 1, Strongboxes (0x14225cd40), and "rarities", column _4: four weights taken as normal, magic, rare and
  unique (inferred: no read of them was found). "guards": the groups of guards (StrongboxPacks Id) with their weights: the last number
  of the area's ContentCultures rows (WorldAreas +_73, weights _74). Found by the act each group's monsters live in (1 Ezomyte, 4
  Maraketh, 2 Vaal, 9 Karui, 11 Twilight Order, 12 Oriath, 13 Gemling, 14 beasts), and all three boxes recorded on the official
  server (28 Dec, 1.0.1, Ezomyte areas) had group 1. Without a culture the entry has none.
- mods: the Mods of domain 5 that a box can roll (generation 1 prefix, 2 suffix) with their weights by tag, and each box's own
  ("implicits").
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

OUT = os.path.join(REPO, "data", "poe2", "strongboxes.json")


def main():
    mods, chests = dat.table("Mods"), dat.table("Chests")
    stats, tags = [r["Id"] for r in dat.table("Stats")], [r["Id"] for r in dat.table("Tags")]

    def mod(m):
        values = [[stats[m[f"Stat{i}"]], *m[f"Stat{i}Value"][:2]] for i in range(1, 9) if m.get(f"Stat{i}") is not None]
        return {"id": m["Id"], "hash": m["HASH16"], "name": m["Name"], "level": m["Level"], "generation": m["GenerationType"],
                "families": m["Families"], "stats": values,
                "weights": [[tags[t], w] for t, w in zip(m["SpawnWeight_Tags"], m["SpawnWeight_Values"])]}

    boxes = []
    for s in dat.table("Strongboxes"):
        c = chests[s["ChestsKey"]]
        own = [mod(mods[k]) for k in c["ModsKeys"]]
        packs = next((v[1:] for m in own for v in m["stats"] if v[0] == "number_of_packs_to_summon"), None)
        if s["SpawnWeight"] <= 0 or packs is None or c["Id"].endswith("Expedition"):
            continue
        boxes.append({"type": c["Id"], "name": c["Name"], "weight": s["SpawnWeight"], "items": s["_2"], "minLevel": c["MinLevel"],
                      "maxLevel": c["MaxLevel"], "packs": packs, "tags": [tags[t] for t in c["TagsKeys"]], "implicits": own})
    chances = dat.table("WorldAreaLeagueChances")
    cultures = dat.table("ContentCultures")
    areas = {}
    for a in dat.table("WorldAreas"):
        row = a["LeagueChances"]
        if row is not None and row < len(chances) and chances[row]["_19"] > 0:
            areas[a["Id"]] = {"chance": chances[row]["_19"], "repeat": chances[row]["_20"], "rarities": chances[row]["_4"]}
            guards = {}
            for c, w in zip(a["_73"], a["_74"]):
                guards[cultures[c]["_7"]] = guards.get(cultures[c]["_7"], 0) + w
            if guards:
                areas[a["Id"]]["guards"] = [[str(g), w] for g, w in guards.items()]
    pool = [mod(m) for m in mods if m["Domain"] == 5 and m["GenerationType"] in (1, 2) and any(w > 0 for w in m["SpawnWeight_Values"])]
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump({"boxes": boxes, "areas": areas, "mods": pool}, f, separators=(",", ":"))
    print(f"{len(boxes)} strongboxes, {len(areas)} areas, {len(pool)} modifiers -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
