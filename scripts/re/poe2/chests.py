"""Writes data/poe2/chests.json: the PoE2 chest types (Chests.datc64 rows and the .ot types with a Chest component the
area captures place), with the components the client deserializes for them, and the breakable clusters
(ChestClusters.datc64). PORTING-POE2.md, "Wave 68 — chests and breakables".

    python scripts/re/poe2/chests.py ["C:/Program Files (x86)/Steam/steamapps/common/Path of Exile 2/Bundles2"]

- The object type: the client's GameObjectRegister (loader 0x141e83130 on Steam build 26744644) walks the Chests rows
  (stride 0x19a) and files each row's Id on its InheritsFrom (+0xd1) .ot, as it files NPCs rows (+0x10). So a row
  without an .ot of its own (MossyBoulder1, the Ezomyte figurines) is created as ObjectTypeHash(Id) with the components
  of InheritsFrom's chain (Metadata/Chests/Chest: Positioned, BaseEvents, Animated, Chest, Stats,
  ObjectMagicProperties, InteractionAction). A row whose Id has an .ot of its own is built from that one: the 1.0 client
  read a StateMachine for the Grelwood's HagCauldron, which its own .ot adds and its InheritsFrom (Chest) lacks, and
  ended with "Buffer Underflow" on the data without it (2026-12-24, 3 of 3 entries). Its model is the row's first AOFiles entry (Chest.ot has none).
- The row's columns as read here (the schema names few of them; the rest is a reading of the values, see the wave):
  * `drops` = column _6: 1 for an urn, 0 for its "Empty" twin, 2 for a boulder or a figurine, 4 for a basket, 6 for an
    effigy, 10 for a chest or a strongbox, 20 for a large strongbox; column _42 is 100 x _6 on every ordinary row
    (an item quantity in percent). The server rolls a monster's drop that many times.
  * `breakable` = column _8: true for the urns, boulders, baskets, figurines, barrels (broken by a hit), false for the
    chests, strongboxes and the tutorial chest (opened by a click).
  * `itemRarity` = the sum of chest_item_rarity_+% of the row's own mods (ModsKeys: 700 to 10000 on the strongboxes and
    league chests), x their chest_item_rarity_+%_final_from_mod; in percent, null without one. chest_hidden_item_rarity_+%
    is left out: what it does is not known.
  * `closesGround`, written where true: the chest is a wall as long as it stands, opened or not (closes_ground below).
    Column _1 (byte 8) is "opening destroys it": the client takes it for its opening_destroys (0x1420cd630).
  * `blocks`: its body stops the player's walk (Chest.ot's Positioned is blocking, size 1); `destroyed`: column _1.
  * `minLevel` / `maxLevel`; `effects` the ChestEffects Id (61 "RareChest" on the mossy chests: rarity glows);
    `rarity` the .ot Chest section's rarity (Magic, Rare), "magicOrRare" for the *MagicAndRare rows.
- Clusters: ChestClusters Id, chests, weights (_2, often empty: equal), min / max count (_3, _4), spread (_5, cells).
- Areas (Act 1): the kinds scattered over an area. WorldAreas.Topologies -> the graph's MasterFile (.tsi) -> its ChestData
  (.cht), which lists Chests rows and ChestClusters rows with weights (area_kinds below). The client keeps the .cht's name
  and never opens it (1.0.1, 0x142404bf0), so nothing in it says what the numbers of the header mean.

Files come from the Steam bundles through scripts/re/poe2/steamdump and are cached in Tools/re/out/poe2.
"""
import glob
import json
import math
import os
import re
import sys
from fractions import Fraction

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, os.path.dirname(HERE))
sys.path.insert(0, HERE)
BUNDLES = sys.argv[1] if len(sys.argv) > 1 else None
sys.argv = sys.argv[:1] + ([BUNDLES] if BUNDLES else [])
import dat  # noqa: E402
import ot_components  # noqa: E402
import monster_varieties  # noqa: E402  (fetch and load of .ot chains from the Steam bundles)
from server_objects import body  # noqa: E402

OUT = os.path.join(REPO, "data", "poe2", "chests.json")
# The two chests of the Conquerors league's supply camps: their TriggerableBlockage is written as a strongbox's (Poe2SupplyCamps.cs).
SUPPLIES = {"Metadata/Chests/Conquerors/SuppliesChestCampaign", "Metadata/Chests/Conquerors/SmallChest"}
# The components ChestObjectPoe2 writes.
WRITABLE = {"Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction",
            "StateMachine", "MinimapIcon", "Transitionable"}


def chest_section(text):
    """The `key = value` pairs of the .ot's top-level Chest section."""
    m = re.search(r"^Chest\s*\{(.*?)^\}", text or "", re.S | re.M)
    out = {}
    for line in (m.group(1).splitlines() if m else []):
        k, sep, v = line.strip().partition("=")
        if sep:
            out[k.strip()] = v.strip().strip("\"'")
    return out


def has_hull(model, text):
    """Whether an .ao has a Hull section, its own or one of a parent's (extends)."""
    seen, todo = set(), [model]
    while todo:
        path = todo.pop()
        if path in seen:
            continue
        seen.add(path)
        body = text(path) or ""
        if re.search(r"^\s*Hull\s*\{", body, re.M):
            return True
        todo += [p if p.endswith(".ao") else p + ".ao" for p in re.findall(r'^\s*extends\s+"([^"]+)"', body, re.M) if p != "nothing"]
    return False


def closes_ground(components, static, destroyed, hulls):
    """The client's rule for a chest type (1.0 build 27491293, 0x1420cd210): it becomes static when opening does not
    destroy it, it has no TriggerableBlockage and every one of its models has a Hull. A static object without a
    TriggerableBlockage lays its model's Hull on the ground, whatever its state is (0x1421df5c0, 0x14218be80)."""
    return "TriggerableBlockage" not in components and (static or not destroyed) and bool(hulls) and all(hulls)


def area_kinds(text, chest_ids, cluster_ids):
    """The scattered kinds of a .cht: (chests, their weights, clusters, their weights).

        version 2
        0.01 0.1 0 60                                   the header
        3 "ForestCache/ForestCache01, ForestCache/..."  a weight and the kinds that share it

        5 "EzomyteStatueGreen6, EzomyteStatueGreen8"    a later list: single figurines and boulders
        2 "MossyBoulders"                               ChestClusters rows, written the same way
        "WoodsTrim" 0.06 0.18 0 80                      a named ground with lists of its own: left out

    A reading of the 312 files, not of a program: a line's weight is shared by its kinds, a later list goes with the
    clusters, and the header's first two numbers belong to the chests and to the clusters. Of the 30 files whose
    second number is 0, 19 list no cluster at all, as 34 of the 282 others do; the other eleven switch theirs off.
    What the numbers count, and what the later ones are, is not known."""
    lines = [line.strip() for line in text.lstrip("\ufeff").splitlines()]
    header = [float(n) for n in lines[1].split()]
    known = {i.lower(): i for i in chest_ids}
    found, later = {"chest": {}, "cluster": {}}, False
    for line in lines[2:]:
        if line.startswith('"'):
            break
        later = later or not line and any(found.values())
        if not (m := re.match(r'([\d.]+)\s+"([^"]*)"', line)):
            continue
        names = [n.strip() for n in m[2].split(",") if n.strip()]
        for n in names:
            chest = known.get(f"metadata/chests/{n}".lower())
            if chest is None and n not in cluster_ids:
                raise ValueError(f"neither a chest nor a cluster: {n}")
            kinds = found["chest" if chest and not later else "cluster"]
            kinds[chest or n] = kinds.get(chest or n, 0) + Fraction(m[1]) / len(names)

    def lists(kinds, on):
        if not on or not kinds:
            return [], []
        whole = math.lcm(*(w.denominator for w in kinds.values()))
        return list(kinds), [int(w * whole) for w in kinds.values()]
    return *lists(found["chest"], header[0]), *lists(found["cluster"], header[1])


def beside(path, name):
    """A file named in another one: a whole path, or one from that file's folder."""
    return name if name.lower().startswith("metadata/") else path.rsplit("/", 1)[0] + "/" + name


def named_files(paths, key):
    """What each file names after `key`, as whole paths; a file without the key is left out."""
    monster_varieties.fetch(paths)
    found = {p: re.search(rf'^\s*{key}:?\s+"([^"]+)"', monster_varieties.read_text(p) or "", re.M) for p in paths}
    return {p: beside(p, m[1]) for p, m in found.items() if m}


def areas(prefix, chest_ids, cluster_ids):
    """The scattered kinds of the areas whose Id starts with `prefix`; an area without a .cht is left out."""
    topologies = dat.table("Topologies")
    graphs = {a["Id"]: [topologies[t]["DGRFile"] for t in a["Topologies"]] for a in dat.table("WorldAreas") if a["Id"].startswith(prefix)}
    masters = named_files(sorted({g for files in graphs.values() for g in files}), "MasterFile")
    sources = named_files(sorted(set(masters.values())), "ChestData")
    monster_varieties.fetch(sorted(set(sources.values())))
    out = []
    for area, files in graphs.items():
        named = {sources.get(masters.get(g)) for g in files} - {None}
        if not named:
            continue
        if len(named) > 1:
            raise ValueError(f"{area}: its graphs name different chest files: {sorted(named)}")
        source = named.pop()
        chests, chest_weights, clusters, cluster_weights = area_kinds(monster_varieties.read_text(source), chest_ids, cluster_ids)
        out.append({"id": area, "source": source, "chests": chests, "chestWeights": chest_weights,
                    "clusters": clusters, "clusterWeights": cluster_weights})
    return out


def main():
    rows = dat.table("Chests")
    effects = [r["Id"] for r in dat.table("ChestEffects")]
    clusters = dat.table("ChestClusters")
    captured = sorted({o["type"] for f in glob.glob(os.path.join(REPO, "data", "walkability", "*.objects.json"))
                       for o in json.load(open(f, encoding="utf-8"))})
    by_id = {r["Id"]: r for r in rows}
    for r in rows:   # one row's InheritsFrom starts with a line break
        r["InheritsFrom"] = (r["InheritsFrom"] or "").strip()
    bases = sorted({r["InheritsFrom"] or r["Id"] for r in rows} | set(captured))
    files = monster_varieties.load(sorted(set(bases) | set(by_id)))
    out_types = []

    def chest_fields(chain):
        fields = {}
        for p in chain:
            fields.update(chest_section(monster_varieties.read_text(p + ".ot")))
        return fields

    # A strongbox also has Functions (no data) and TriggerableBlockage (written as not blocking); no other chest is let in by them.
    strongboxes = {s["ChestsKey"] for s in dat.table("Strongboxes")}
    mods, stat_ids = dat.table("Mods"), [r["Id"] for r in dat.table("Stats")]

    def item_rarity(row):
        plain, final = 0, 1.0
        for m in (mods[k] for k in (row["ModsKeys"] if row is not None else None) or []):
            for i in range(1, 9):
                if m[f"Stat{i}"] is None:
                    break
                stat, value = stat_ids[m[f"Stat{i}"]], m[f"Stat{i}Value"][0]
                if stat == "chest_item_rarity_+%":
                    plain += value
                elif stat == "chest_item_rarity_+%_final_from_mod":
                    final *= max(0, 1 + value / 100)
        return round(((1 + plain / 100) * final - 1) * 100) or None

    def entry(type_id, base, row):
        m = ot_components.merge(base, files, {})
        comps = m["components"][:m["read"]]
        if m["missing"] or "Chest" not in comps or not set(comps) <= (WRITABLE | {"TriggerableBlockage", "Functions"} if row is not None and (row["_row"] in strongboxes or row["Id"] in SUPPLIES) else WRITABLE):
            return None
        fields = chest_fields(m["chain"])
        rarity = fields.get("rarity", "").capitalize() or None
        if row is not None and row["Id"].endswith("MagicAndRare"):
            rarity = "MagicOrRare"
        size = m["positioned"].get("object_size")
        e = {"id": type_id, "components": comps,
             "model": (row["AOFiles"][0] if row is not None and row["AOFiles"] else m["animated_object"]),
             "name": row["Name"] if row is not None else None,
             "row": row["_row"] if row is not None else None,
             "drops": row["_6"] if row is not None else 1,
             "breakable": bool(row["_8"]) if row is not None else False,
             "minLevel": row["MinLevel"] if row is not None else 0,
             "maxLevel": row["MaxLevel"] if row is not None else 100,
             "effects": effects[row["ChestEffectsKey"]] if row is not None and row["ChestEffectsKey"] is not None else None,
             "rarity": rarity, "itemRarity": item_rarity(row), "objectSize": int(size) if size and size.isdigit() else 1,
             # The player's walk stops at it (server_objects.body); opening destroys it, and the body with it.
             "blocks": body(m) is not None,
             "destroyed": bool(row["_1"]) if row is not None else fields.get("opening_destroys", "false").lower() == "true",
             "opensDestroys": fields.get("opening_destroys", "false").lower() == "true",
             "sharedStates": m["shared_states"]}
        # Row byte 8 (_1) takes the place of the .ot's opening_destroys in the client (0x1420cd630).
        models = row["AOFiles"] if row is not None and row["AOFiles"] else [m["animated_object"]] if m["animated_object"] else []
        monster_varieties.fetch(models)
        if closes_ground(comps, m["positioned"].get("static") == "true", row["_1"] if row is not None else e["opensDestroys"],
                         [has_hull(p, monster_varieties.read_text) for p in models]):
            e["closesGround"] = True
        # The per_player_quest_flag_state rules (Una's Lute Box: open 1 with UnaLuteQuestDeliveredLute): those states
        # follow the player's flags, not the opening (ChestObjectPoe2.Open / ForFlags).
        if m["quest_flag_states"]:
            e["questFlagStates"] = m["quest_flag_states"]
        return e

    seen = set()
    for r in rows:
        e = entry(r["Id"], r["Id"] if files.get(r["Id"]) else r["InheritsFrom"] or r["Id"], r)
        if e:
            out_types.append(e)
            seen.add(r["Id"])
    # Captured types with a Chest component that are no Chests row (the Grelwood's HagCauldron).
    for t in captured:
        if t in seen or t not in files:
            continue
        e = entry(t, t, by_id.get(t))
        if e:
            out_types.append(e)
            print(f"{t}: captured chest type, no Chests row", file=sys.stderr)
    ids = {r["_row"]: r["Id"] for r in rows}
    out_clusters = [{"id": c["Id"], "chests": [ids[i] for i in c["ChestsKeys"] if i in ids], "weights": c["_2"],
                     "min": c["_3"], "max": c["_4"], "spread": c["_5"]} for c in clusters if c["ChestsKeys"]]
    out_areas = areas("G1_", [r["Id"] for r in rows], {c["Id"] for c in clusters})
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        f.write('{\n "types": [\n' + ",\n".join("  " + json.dumps(e, separators=(",", ":")) for e in out_types)
                + '\n ],\n "clusters": [\n' + ",\n".join("  " + json.dumps(c, separators=(",", ":")) for c in out_clusters)
                + '\n ],\n "areas": [\n' + ",\n".join("  " + json.dumps(a, separators=(",", ":")) for a in out_areas)
                + "\n ]\n}\n")
    print(f"{len(out_types)} chest types, {len(out_clusters)} clusters, {len(out_areas)} areas -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
