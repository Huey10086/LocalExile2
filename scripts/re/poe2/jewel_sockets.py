"""Writes data/poe2/jewel-sockets.json: the jewel sockets of the PoE2 passive tree and what a jewel in one reaches.

    python scripts/re/poe2/jewel_sockets.py

- "slots": the PassiveJewelSlots rows in order; the row number is the cell x of the inventory PassiveJewels1 the jewel lies in.
  "node" is the socket's graph id, "rarities" column _6 (16: any; else the rarities allowed as bits: 1 normal, 2 magic,
  4 rare, 8 unique; client 0x140b15880), "sinister" SinisterJewelSocket. "near": [graph id, distance] for the passives
  around it, the nearest first, from the client's own Data/PassiveJewelDistanceList.pjd. Left out are the passives a radius
  jewel never reaches: jewel sockets, class starts and ascendancy passives (0x1422becd6 .. 0x1422bed4b).
- "keystones": the same lists around the keystones (graph id -> list).
- "radii": PassiveJewelRadii: Radius (a jewel without a ring), RingInnerRadius and RingOuterRadius, by row.
- "distanceScale": GameConstants PassiveTreeJewelDistanceMultiplier: every one of those radii, and a jewel's own
  (local_jewel_effect_base_radius), times it is compared with the distances (0x142b732c5).
- "limits": UniqueJewelLimits by the unique's name (Words.Text).
- "radiusMods": Mods Id -> 1 or 2 (Mods.RadiusJewelType) for the jewel mods that every small (1) or notable (2) passive in
  the radius grants (0x1422c4c52); the others, 3, count for the socket.
- "unscalable": the Stats a passive or jewel has that no "increased effect" changes: IsScalable off, or a flag (Semantic 4)
  (0x1422b9612, 0x1422c6740).

The .pjd: u16 sockets, u16 keystones, u16 entries; per socket and per keystone u16 graph id, u16 first entry, u16 entries;
per entry f32 distance, u16 graph id, u16 zero (loader 0x142ba6ef0, build 27491293).
"""
import json
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

OUT = os.path.join(REPO, "data", "poe2", "jewel-sockets.json")
DISTANCES = "Data/PassiveJewelDistanceList.pjd"
JEWEL_DOMAIN = 11


def read_distances(d):
    counts = struct.unpack_from("<3H", d)
    heads = [struct.unpack_from("<3H", d, 6 + 6 * i) for i in range(counts[0] + counts[1])]
    at = 6 + 6 * len(heads)
    if at + 8 * counts[2] != len(d):
        raise SystemExit(f"{DISTANCES}: {len(d)} bytes, expected {at + 8 * counts[2]}")
    entries = [struct.unpack_from("<fH", d, at + 8 * i) for i in range(counts[2])]
    lists = [(g, entries[first:first + n]) for g, first, n in heads]
    return lists[:counts[0]], lists[counts[0]:]


def main():
    dat.fetch([DISTANCES])
    with open(dat.cached(DISTANCES), "rb") as f:
        sockets, keystones = read_distances(f.read())
    passives = dat.table("PassiveSkills")
    by_graph = {r["PassiveSkillGraphId"]: r for r in passives if r["PassiveSkillGraphId"] is not None}
    stats = dat.table("Stats")
    words = dat.table("Words")

    def reached(entries):
        return [[g, float(f"{distance:.9g}")] for distance, g in entries
                if g in by_graph and not by_graph[g]["IsJewelSocket"] and not by_graph[g]["Characters"] and by_graph[g]["Ascendancy"] is None]

    slots = []
    for row, (graph, entries) in zip(dat.table("PassiveJewelSlots"), sockets, strict=True):
        node = passives[row["Slot"]]["PassiveSkillGraphId"]
        if node != graph:
            raise SystemExit(f"{DISTANCES}: socket {row['_row']} is {graph}, PassiveJewelSlots has {node}")
        slot = {"node": node, "rarities": row["_6"], "near": reached(entries)}
        if row["SinisterJewelSocket"]:
            slot["sinister"] = True
        slots.append(slot)
    mods = dat.table("Mods")
    used = {s for r in passives for s in r["Stats"] or []}
    used |= {m[f"Stat{i}"] for m in mods for i in range(1, 9) if m["Domain"] == JEWEL_DOMAIN or m["Id"].startswith("UniqueJewel")}
    scale = next(r for r in dat.table("GameConstants") if r["Id"] == "PassiveTreeJewelDistanceMultiplier")
    out = {
        "slots": slots,
        "keystones": {str(g): reached(entries) for g, entries in keystones},
        "radii": [{"id": r["ID"], "radius": r["Radius"], "inner": r["RingInnerRadius"], "outer": r["RingOuterRadius"]}
                  for r in dat.table("PassiveJewelRadii")],
        "distanceScale": scale["Value"] / scale["Divisor"],
        "limits": {words[r["JewelName"]]["Text"]: r["Limit"] for r in dat.table("UniqueJewelLimits")},
        "radiusMods": {m["Id"]: m["RadiusJewelType"] for m in mods if m["RadiusJewelType"] in (1, 2)},
        "unscalable": sorted(stats[s]["Id"] for s in used if s is not None and (not stats[s]["IsScalable"] or stats[s]["Semantic"] == 4)),
    }
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump(out, f, separators=(",", ":"), ensure_ascii=False)
        f.write("\n")
    print(f"{len(slots)} jewel sockets, {len(keystones)} keystones, {len(out['radiusMods'])} radius mods, "
          f"{len(out['unscalable'])} unscalable stats -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
