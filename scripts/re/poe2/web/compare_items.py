"""Compares poe2db.tw's modifier tables (poe2db_items.py's data/web/poe2db/parsed-mods.json) with what our generator
extracts from the client (data/poe2/mods.json, scripts/re/poe2/mods.py) (Agents/docs/poe2-items-crafting.md).

    python scripts/re/poe2/web/compare_items.py [--mods PATH] [--details]

Per item class page and pool it matches each poe2db row to a mods.json row by what both show: the affix name, the
level, the kind (generation type 1 prefix, 2 suffix) and the families, and then checks
- ranges: the poe2db line's numbers against the row's stat ranges (as multisets of [min, max]: poe2db prints a stat
  once per number in its line, "Adds (1-2) to (3-4)" is two stats; a line whose number is a per-minute or per-mille
  conversion of the stat shows as a mismatch and is listed with --details);
- weight: poe2db's DropChance against our weight for the first of the row's spawn tags the page's base has (a weight of
  0 or 1 on poe2db is its "not known");
- the pool: the rows the page's tags can roll in our table but poe2db does not list, and the reverse.
The client is the authority for everything but the weights (the client's are all 0 or 1): a range, level or family
difference is reported, never copied.
"""
import collections
import json
import os
import sys

import webcache

PARSED = os.path.join(webcache.WEB, "poe2db", "parsed-mods.json")
MODS = os.path.join(webcache.REPO, "data", "poe2", "mods.json")
KIND = {1: "prefix", 2: "suffix", 3: "corrupted", 5: "corrupted"}
POOL = {"normal": "regular", "corrupted": "corrupted", "desecrated": "desecrated", "corruption_upgrade": "corruption_upgrade"}


def arg(name, default):
    return sys.argv[sys.argv.index(name) + 1] if name in sys.argv else default


def first_tag(row, tags):
    for w in row["spawnWeights"]:
        if w[0] in tags:
            return w
    return None


def shown(pair, scale):
    """A stat range as the tooltip shows it: negative values as "reduced" (positive), divided by the stat's display
    scale (per mille / per cent / per minute), rounded as poe2db rounds (two decimals)."""
    lo, hi = sorted(abs(v) / scale for v in pair)
    return [round(lo, 2), round(hi, 2)]


SCALES = (1, 10, 100, 60, 1000)


def agrees(ours, theirs):
    """Whether every one of our ranges is among poe2db's numbers at one display scale; a flag stat (1 to 1) may be
    unprinted ("Cannot be Blinded")."""
    theirs = [[round(a, 2), round(b, 2)] for a, b in theirs]
    return all(p == [1, 1] or any(shown(p, s) in theirs for s in SCALES) for p in ours)


CRAFTING = os.path.join(webcache.REPO, "data", "poe2", "crafting.json")
TYPES = os.path.join(webcache.REPO, "data", "poe2", "item-types.json")


def essences_and_sockets(pages, mods):
    """poe2db's essence / perfect_essence rows against crafting.json's EssenceMods (the essence by name, the row for the
    page's class: the same family and ranges), and its socketable rows against SoulCoreStats (the rune by name, a
    category for the class, the same numbers)."""
    crafting = json.load(open(CRAFTING, encoding="utf-8"))
    names = {t["name"]: t["id"] for t in json.load(open(TYPES, encoding="utf-8"))}
    by_id = {m["id"]: m for m in mods}
    essences = {e["id"]: e for e in crafting["essences"]}
    cores = {c["id"]: c for c in crafting["soulCores"]}
    checked, bad, s_checked, s_bad = 0, [], 0, []
    for p in pages:
        klass = p["class"]
        for section in ("essence", "perfect_essence"):
            for r in p["sections"].get(section) or []:
                checked += 1
                e = essences.get(names.get(r["name"], ""))
                rows = [m for m in (e or {}).get("mods", []) if klass in m["classes"]]
                ids = [i for m in rows for i in ([m["mod"]] if m["mod"] else m["outcomes"])]
                ok = any(by_id.get(i) and sorted(by_id[i]["families"]) == sorted(r["families"])
                         and agrees(sorted([s[1], s[2]] for s in by_id[i]["stats"]), sorted([min(a, b), max(a, b)] for a, b in r["ranges"]))
                         for i in ids)
                if not ok:
                    bad.append((p["page"], r["name"], ids, r["text"]))
        for r in p["sections"].get("socketable") or []:
            core = cores.get(names.get(r["name"], ""))
            if core is None:
                s_bad.append((p["page"], r["name"], "no SoulCores row", r["text"]))
                continue
            s_checked += 1
            values = [[abs(v), abs(v)] for st in core["stats"] if klass in st["classes"] or not st["classes"] for _, v in st["stats"]]
            theirs = [[round(a, 2), round(b, 2)] for a, b in r["ranges"]]
            if theirs and not any(shown(v, s) in theirs for v in values for s in SCALES):
                s_bad.append((p["page"], r["name"], values, r["text"]))
    return (checked, bad), (s_checked, s_bad)


def main():
    details = "--details" in sys.argv
    pages = json.load(open(PARSED, encoding="utf-8"))
    mods = json.load(open(arg("--mods", MODS), encoding="utf-8"))
    by_id = {m["id"]: m for m in mods}
    index = collections.defaultdict(list)
    for m in mods:
        index[(m["name"], m["level"], m["kind"], tuple(sorted(m["families"])))].append(m)

    totals = collections.Counter()
    weight_diffs, range_diffs, unmatched, missing = [], [], [], []
    for p in pages:
        tags = set(p["tags"]) | {"default"}
        for section, source in POOL.items():
            rows = p["sections"].get(section) or []
            seen = set()
            for r in rows:
                kind = KIND.get(r["gen"])
                # An implicit (corrupted, corruption upgrade) has no affix name: poe2db shows its Mods Id there.
                cands = [by_id[r["name"]]] if r["name"] in by_id else \
                    [m for m in index.get((r["name"], r["level"], kind, tuple(sorted(r["families"]))), []) if m["source"] == source]
                if not cands:
                    unmatched.append((p["page"], section, r["name"], r["level"], r["text"]))
                    totals["unmatched"] += 1
                    continue
                # Several rows with the same name, level and family: the one whose ranges agree.
                ours = [sorted([s[1], s[2]] for s in m["stats"]) for m in cands]
                theirs = sorted([min(a, b), max(a, b)] for a, b in r["ranges"])
                # Same text on several rows (a quiver's own critical hit row beside the gloves' one): the row whose
                # spawn tags the page's base has.
                fits = [m for m, o in zip(cands, ours) if agrees(o, theirs)] or cands
                pick = next((m for m in fits if (first_tag(m, tags) or [0, 0])[1] > 0), fits[0])
                seen.add(pick["id"])
                totals["matched"] += 1
                o = sorted([s[1], s[2]] for s in pick["stats"])
                if not agrees(o, theirs):
                    totals["range"] += 1
                    range_diffs.append((p["page"], pick["id"], o, theirs, r["text"]))
                w = first_tag(pick, tags)
                if w is None:
                    totals["no tag"] += 1
                elif r["weight"] > 1 and w[1] != r["weight"]:
                    totals["weight"] += 1
                    weight_diffs.append((p["page"], pick["id"], w[0], w[1], len(w) > 2, r["weight"]))
            if source == "regular":
                domain = p.get("domain") or 1
                for m in mods:
                    if m["source"] != source or m["domain"] != domain or m["id"] in seen:
                        continue
                    w = first_tag(m, tags)
                    if w and w[1] > 0 and m["kind"] in ("prefix", "suffix"):
                        missing.append((p["page"], m["id"], m["level"], w[0], w[1]))
                        totals["ours only"] += 1

    essence_diffs, socket_diffs = essences_and_sockets(pages, mods)
    print(f"essences: {essence_diffs[0]} poe2db rows checked, {len(essence_diffs[1])} without the same mod in crafting.json; "
          f"socketables: {socket_diffs[0]} rows checked, {len(socket_diffs[1])} whose values differ from SoulCoreStats")
    if details:
        for d in essence_diffs[1]:
            print("ESSENCE", *d)
        for d in socket_diffs[1]:
            print("SOCKETABLE", *d)
    print("poe2db rows matched to mods.json: %d; unmatched %d; range differences %d; weight differences %d; "
          "rows only we can roll %d" % (totals["matched"], totals["unmatched"], totals["range"], totals["weight"],
                                       totals["ours only"]))
    stale = [d for d in weight_diffs if not d[4]]
    print(f"  weight differences on weights we hold as known (stale poe2db-mods.json): {len(stale)}; on guesses: "
          f"{len(weight_diffs) - len(stale)}")
    if details:
        for d in unmatched:
            print("UNMATCHED", *d)
        for d in range_diffs:
            print("RANGE", *d)
        for d in weight_diffs:
            print("WEIGHT", *d)
        for d in missing:
            print("OURS-ONLY", *d)


if __name__ == "__main__":
    main()
