"""Writes data/poe2/shrines.json: the shrines of PoE2, what each gives the player, and how often an area has one.

    python scripts/re/poe2/shrines.py

- shrines: the Shrines rows whose Id is one of PoE2's fourteen (rows 53 to 66 of build 27491293; the Vampire ones ask for a stat a map
  gives) with a draw weight: "row" (the client reads it in the component Shrine, 0x1421047e0), "buff" (BuffDefinitions Id of
  Player_ShrineBuffsKey), "stats" ([Stats Id, sheet key = row + 1, value], BuffTemplates Buff_StatValues), "weight" (column _4;
  that it is the weight is inferred: 60 / 45 / 30 / 5, the rarest the Divine one) and "seconds" (Duration).
- areas: WorldAreaLeagueChances by area: "chance" (_5) and "repeat" (_6), in percent, as essence_prisons.py has them for its own.
- object: Metadata/Shrines/Shrine as quest_objects.py writes a type. Its look: ShrineVarieties go by tags no WorldAreas row carries, so
  every shrine has the General one (ours).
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

OUT = os.path.join(dat.REPO, "data", "poe2", "shrines.json")
OBJECT, MODEL = "Metadata/Shrines/Shrine", "Metadata/Shrines/CultureShrines/General_shrine.ao"


def main():
    stats, templates, buffs = dat.table("Stats"), dat.table("BuffTemplates"), dat.table("BuffDefinitions")
    shrines = []
    for r in dat.table("Shrines"):
        # PoE2's ones have the player's buff "shrine_<name>_2"; a row with an EnableStat waits for a map's stat.
        if r["Player_ShrineBuffsKey"] is None or not r["_4"] or r["EnableStat"]:
            continue
        template = templates[r["Player_ShrineBuffsKey"]]
        buff = buffs[template["BuffDefinition"]]
        if not buff["Id"].endswith("_2"):
            continue
        ids, values = buff["GrantedStats"], template["Buff_StatValues"]
        if len(ids) != len(values):
            raise SystemExit(f"{r['Id']}: {len(ids)} stats, {len(values)} values")
        shrines.append({"row": r["_row"], "id": r["Id"], "name": buff["Name"], "buff": buff["Id"], "weight": r["_4"], "seconds": r["Duration"],
                        "stats": [[stats[i]["Id"], i + 1, v] for i, v in zip(ids, values)]})
    chances, areas = dat.table("WorldAreaLeagueChances"), {}
    for a in dat.table("WorldAreas"):
        row = a["LeagueChances"]
        if row is not None and row < len(chances) and chances[row]["_5"] > 0:
            areas[a["Id"]] = {"chance": chances[row]["_5"], "repeat": chances[row]["_6"]}
    quest_objects.WRITABLE.update(["Shrine", "Buffs", "Life", "ObjectMagicProperties"])
    made = quest_objects.object_row(OBJECT, ot_components.merge(OBJECT, monster_varieties.load([OBJECT]), {}), {}, None)
    if made is None:
        raise SystemExit("the shrine has a component the server cannot write")
    made["model"] = MODEL
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump({"shrines": shrines, "areas": areas, "objects": [made]}, f, separators=(",", ":"))
    print(f"{len(shrines)} shrines, {len(areas)} areas -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
