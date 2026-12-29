"""Writes data/poe2/passive-tree.json: the PoE2 passive tree's shape and the rules the client's point counts follow
(PORTING-POE2.md, wave 101). passives.json (passives.py) keeps the nodes' stats; this file adds what the server needs to
check an allocation the way the client does.

    python scripts/re/poe2/passive_tree.py

- "roots": the class start nodes, graph id -> Characters rows (the Metadata/PassiveSkillGraph.psg roots, each a
  PassiveSkills row whose Characters list names the classes that start there).
- "nodes": per node of the graph, its neighbours (the .psg's connections made undirected) and the PassiveSkills flags the
  client counts (0x141eaf090 on allocation): "asc" the Ascendancy row (+0x66: costs an ascendancy point, not a passive
  point), "ascStart" IsAscendancyStartingNode (+0x76: a root when it is the character's ascendancy, 0x141eafea0),
  "weaponPoints" WeaponPointsGranted (+0x151, added to the weapon set points), "points" SkillPointsGranted (+0x87),
  "free" IsFree (+0x155), "option" IsMultipleChoiceOption (+0x8c: no point), "multipleChoice" IsMultipleChoice (+0x8b),
  "jewel" IsJewelSocket, "attribute" IsAttribute. And what the client's tree check (0x1422b3b60, build 27491293) removes a
  node for: "unlockedBy" UnlockedBy (+0x147, 0x1422b3f81: the graph ids that must all be allocated or be a chosen
  option), "flag" QuestFlag (+0x1b7, 0x1422b40a7: the QuestFlags Id that must be set), "onSet" column _70 (+0x1d8,
  0x1422b46ab: an ascendancy node that may be on a weapon set) and "setOnly" column _73 (+0x1ea, 0x1422b3d39: a node that
  may not be on the main tree, one per weapon set: the Weapon Masteries).
- "ascendancies": the Ascendancy rows: Id, Name, Character (Characters row), ClassNo (the class byte's bits 5-7) and
  Disabled; BaseAscendancy for a variant (Abyssal Lich).
- "overrides": AscendancyPassiveSkillOverrides by Ascendancy row: the base ascendancy's node (its id stays the one on the
  wire) -> the node whose stats count instead (0x1422bde80).
- "classOverrides": the same of ClassPassiveSkillOverrides by Characters row, for every node of the main tree that is another
  one for some classes (0x1422d7900 looks here after the ascendancy's).
- "ascendancyPointFlags": QuestStaticRewards column _5 by quest flag (AscendancyPoints1..4: 2 each, the trials').
- "ascendancyRespecCost": GameConstants AscendancyRespecCost, how many times another's an ascendancy node's refund costs
  (0x1422cb420). A node with IsExpansion has a factor of its own, "refundFactor" (column _24, +0x92).

The .psg (version 3, PoE2): u8 version, u8 kind, u8 n + n orbit sizes, u32 n roots of (u32 node, u32), u32 n groups of
(f32 x, f32 y, u32, u32, u8, u32 n nodes of (u32 id, u32 orbit, u32 index, u32 n connections of (u32 id, i32 curve))).
The node ids are the PassiveSkillGraphIds the client allocates (C->S 0x3c).
"""
import json
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

OUT = os.path.join(REPO, "data", "poe2", "passive-tree.json")
GRAPH = "Metadata/PassiveSkillGraph.psg"


def read_graph(d):
    p = 0

    def take(fmt):
        nonlocal p
        v = struct.unpack_from(fmt, d, p)
        p += struct.calcsize(fmt)
        return v[0] if len(v) == 1 else v

    version, _kind, orbits = take("<BBB")
    if version != 3:
        raise SystemExit(f"{GRAPH}: version {version}, expected 3")
    p += orbits
    roots = [take("<II")[0] for _ in range(take("<I"))]
    edges = {}
    for _ in range(take("<I")):
        take("<ffIIB")
        for _ in range(take("<I")):
            node, _orbit, _index = take("<III")
            edges.setdefault(node, set())
            for _ in range(take("<I")):
                other, _curve = take("<Ii")
                edges[node].add(other)
                edges.setdefault(other, set()).add(node)
    if p != len(d):
        raise SystemExit(f"{GRAPH}: {len(d) - p} trailing bytes")
    return roots, edges


def main():
    dat.fetch([GRAPH])
    roots, edges = read_graph(open(dat.cached(GRAPH), "rb").read())
    by_graph = {r["PassiveSkillGraphId"]: r for r in dat.table("PassiveSkills") if r["PassiveSkillGraphId"] is not None}
    by_row = {r["_row"]: r["PassiveSkillGraphId"] for r in dat.table("PassiveSkills")}
    flags = [q["Id"] for q in dat.table("QuestFlags")]
    nodes = {}
    for g in sorted(edges):
        r = by_graph.get(g)
        e = {"adj": sorted(edges[g] - {g})}
        if r is not None:
            if r["Ascendancy"] is not None:
                e["asc"] = r["Ascendancy"]
            for key, col in (("ascStart", "IsAscendancyStartingNode"), ("free", "IsFree"), ("option", "IsMultipleChoiceOption"),
                             ("multipleChoice", "IsMultipleChoice"), ("jewel", "IsJewelSocket"), ("attribute", "IsAttribute"),
                             ("onSet", "_70"), ("setOnly", "_73")):
                if r.get(col):
                    e[key] = True
            for key, col in (("weaponPoints", "WeaponPointsGranted"), ("points", "SkillPointsGranted")):
                if r.get(col):
                    e[key] = r[col]
            if r.get("IsExpansion"):   # its own price (0x1422cb420 reads the i32 before the flag, +0x92 and +0x96)
                e["refundFactor"] = r["_24"]
            if r.get("UnlockedBy"):
                e["unlockedBy"] = [by_row[u] for u in r["UnlockedBy"]]
            if isinstance(r.get("QuestFlag"), int):
                e["flag"] = flags[r["QuestFlag"]]
        nodes[str(g)] = e
    root_rows = {str(g): list(by_graph[g]["Characters"] or []) for g in roots if g in by_graph}
    ascendancies = []
    for r in dat.table("Ascendancy"):
        a = {"row": r["_row"], "id": r["Id"], "name": r["Name"] or "", "character": r["Character"], "classNo": r["ClassNo"]}
        if r.get("Disabled"):
            a["disabled"] = True
        if r.get("BaseAscendancy") is not None:
            a["base"] = r["BaseAscendancy"]
        ascendancies.append(a)
    overrides = {}
    for r in dat.table("AscendancyPassiveSkillOverrides"):
        overrides.setdefault(str(r["AscendancyToOverrideFor"]), {})[str(by_row[r["SkillToOverride"]])] = by_row[r["Override"]]
    class_overrides = {}
    for r in dat.table("ClassPassiveSkillOverrides"):
        class_overrides.setdefault(str(r["CharacterToOverrideFor"]), {})[str(by_row[r["SkillToOverride"]])] = by_row[r["Override"]]
    points = {}
    for r in dat.table("QuestStaticRewards"):
        if r.get("_5") and isinstance(r.get("QuestFlag"), int):
            points[flags[r["QuestFlag"]]] = r["_5"]
    out = {"roots": root_rows, "nodes": nodes, "ascendancies": ascendancies, "overrides": overrides,
           "classOverrides": class_overrides, "ascendancyPointFlags": points,
           "ascendancyRespecCost": next(r["Value"] for r in dat.table("GameConstants") if r["Id"] == "AscendancyRespecCost")}
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump(out, f, separators=(",", ":"), ensure_ascii=False)
        f.write("\n")
    print(f"{len(nodes)} graph nodes, {len(root_rows)} class starts, {len(ascendancies)} ascendancies, "
          f"{len(points)} ascendancy point flags -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    dat.refuse_arguments(__doc__)
    main()
