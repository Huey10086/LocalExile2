"""Build an audited unique catalog beside its report. Never change the input files.

python scripts/re/poe2/unique_catalog.py --data data/poe2 --output artifacts/checked/uniques.json --offline

The local client knows the art, names and roll ranges, but not which modifiers
belong together on an item. Use the separate item pages already used by uniques.py
for those relationships, then require exact matches in the selected client.
No raw page or client asset is copied into the catalog. No guessed affix rolls.

Only public pages with no displayed source restriction are default local world
drops. This is a policy for the offline server, not a list of official drop
weights. Unresolved source restrictions are never removed. The five unique
relics have no collection slot, so check the icon against ItemVisualIdentity
and restrict all of them to Zarokh. See poe2wiki.net/wiki/Unique_relic.
"""
import argparse
from collections import Counter, defaultdict
import csv
import json
from pathlib import Path
import re

import dat
import uniques as site

# The wiki's Sekhema's Resolve version history documents the renames. Require
# the matching client-side icon, variant-specific socket stat and matching rolls.
RINGS = {
    "Sekhema's Resolve Fire": ("Safrin's Resolve", "ruby", "UniqueLoreweaveSekhemasResolveRuby1"),
    "Sekhema's Resolve Cold": ("Eshtera's Path", "sapphire", "UniqueLoreweaveSekhemasResolveSapphire1"),
    "Sekhema's Resolve Lightning": ("Zaida's Longevity", "emerald", "UniqueLoreweaveSekhemasResolveEmerald1"),
}


def fields(body):
    result = {}
    for k, v in re.findall(r'<div class="name">(.*?)</div>\s*<div class="value">(.*?)</div>', body, re.S):
        result.setdefault(site.text(k), site.text(v))
    return result


def rolls(mod, stats):
    result = []
    for i in range(1, 9):
        key = mod[f"Stat{i}"]
        if key is not None:
            x, y = mod[f"Stat{i}Value"]
            result.append((stats[key]["Id"], min(x, y), max(x, y)))
    return result


def card_key(gen, domain, ranges):
    return gen, domain, tuple(sorted((s.replace("_", " "), min(a, b), max(a, b)) for s, a, b in ranges))


def match(card, index, families):
    candidates = index.get(card_key(card["generation"], card["domain"], card["stats"]), [])
    by_family = [pair for pair in candidates if card["family"] in
                 {families[f]["Id"] for f in pair[0]["Families"] or []}]
    # A unique match with a different family can have very different effects.
    # With equivalent fields, keep the same preference/order as uniques.py.
    if not by_family:
        if card["family"] or len(candidates) != 1:
            return None
        return candidates[0]
    return max(by_family, key=lambda p: p[0]["Id"].startswith("Unique"))


def darkness(mods, stats):
    # Version 0.2.0 replaced the old percentage life/mana and changed
    # Against the Darkness to Medium. The public tooltip still includes
    # duplicate generic radius cards. Use this build's explicit Medium row.
    # https://poe2db.tw/us/Against_the_Darkness
    fixed, choices = [], []
    for mod in mods:
        if mod["GenerationType"] != 3 or mod["Domain"] != 11:
            continue
        medium = mod["Id"] == "JewelRadiusImplicitMedium"
        if not medium and (not mod["Id"].startswith("UniqueJewelRadius")
                           or mod["RadiusJewelType"] not in (1, 2)
                           or mod["Id"] in ("UniqueJewelRadiusMana", "UniqueJewelRadiusLife")):
            continue
        ranges = rolls(mod, stats)
        if not ranges or len(mod["Families"]) != 1:
            return [], []
        row = {"id": mod["Id"], "hash": mod["HASH16"],
               "stats": [{"id": s, "min": lo, "max": hi} for s, lo, hi in ranges]}
        if medium:
            fixed.append({**row, "implicit": True})
        else:
            choices.append({**row, "family": mod["Families"][0]})
    return fixed, choices


def main(args):
    site.OFFLINE = args.offline
    if args.pages:
        site.WEB = str(args.pages)
    if args.output.exists():
        raise SystemExit(f"Choose a new output path, file already exists: {args.output}")
    types = json.loads((args.data / "item-types.json").read_bytes())
    monsters = json.loads((args.data / "monster-varieties.json").read_bytes())
    source_file = args.data / "uniques.json"
    old = json.loads(source_file.read_bytes()) if source_file.is_file() else []
    sources = {r["name"]: r["source"] for r in old if r.get("source") is not None}
    bases = dat.table("BaseItemTypes")
    mods, stats, families = dat.table("Mods"), dat.table("Stats"), dat.table("ModFamily")
    names = dat.table("Words")
    layout, stash = dat.table("UniqueStashLayout"), dat.table("UniqueStashTypes")
    visuals = dat.table("ItemVisualIdentity")
    gold = {r["Name"]: r["Price"] for r in dat.table("UniqueGoldPrices")}
    by_name, by_text, by_icon, by_monster, slots = (defaultdict(list) for _ in range(5))
    for base in types:
        if "Base" in base["components"] and "Mods" in base["components"]:
            if bases[base["row"]]["Id"] != base["id"]:
                raise SystemExit(f"Base index mismatch at {base['id']}, check POE2_CACHE")
            # The export can repeat starting weapons. Mirror Poe2Items.Load
            # (first occurrence of each Id); variants with distinct IDs stay distinct.
            if not any(t["id"].casefold() == base["id"].casefold() for t in by_name[base["name"]]):
                by_name[base["name"]].append(base)
    for word in names:
        if word["Wordlist"] == 6:
            by_text[word["Text"]].append(word)
    for art in visuals:
        if art["DDSFile"]:
            by_icon[art["DDSFile"].lower()].append(art)
    for m in monsters:
        by_monster[m.get("name")].append(m["id"])
    for r in layout:
        if not r["IsAlternateArt"] and r["RenamedVersion"] is None and r["WordsKey"] is not None:
            slots[names[r["WordsKey"]]["Text"]].append(r)

    index = defaultdict(list)
    for mod in mods:
        ranges = rolls(mod, stats)
        if ranges:
            index[card_key(mod["GenerationType"], mod["Domain"], ranges)].append((mod, ranges))
    listing = {n: (path, b, s) for n, path, b, s in site.unique_list()}
    report, items = [], []

    def build(name, rec):
        ring = RINGS.get(name)
        public_name = ring[0] if ring else name
        if public_name not in listing:
            return "no-public-mapping"
        path, base_name, section = listing[public_name]
        rec["path"] = site.SITE + path
        if not by_name[base_name]:
            return "unknown-base"
        relic = any(b.get("className") == "Relic" for b in by_name[base_name])
        if not relic and not slots[name]:
            return "not-in-collection"
        if len(slots[name]) > 1:
            return "multiple-variants"
        try:
            body = site.page(path)
        except (SystemExit, OSError):
            return "page-unavailable"
        # A glove page can contain a second, legacy popup with its own mod
        # cards. Combining both would double the item's properties.
        start = body.find("UniquePopup")
        if start == -1:
            return "missing-popup"
        end = body.find("UniquePopup", start + 1)
        if end != -1:
            body = body[:end]
        data, meta = site.parse(body), fields(body)
        if not meta.get("Icon") or not meta.get("BaseType") or not data["mods"]:
            return "missing-cards"
        possible = by_name[meta["BaseType"]]
        if len(possible) != 1:
            return "ambiguous-base"
        base = possible[0]
        rec["base"] = base["id"]
        if relic:
            art = by_icon[(meta["Icon"] + ".dds").lower()]
            if len(art) != 1 or len(by_text[name]) != 1:
                return "ambiguous-relic"
            word, visual, category = by_text[name][0], art[0], None
        else:
            row = slots[name][0]
            word = names[row["WordsKey"]]
            if row["ItemVisualIdentityKey"] is None or word["Wordlist"] != 6:
                return "missing-art-or-word"
            visual = visuals[row["ItemVisualIdentityKey"]]
            if ring and visual["DDSFile"].lower() != (meta["Icon"] + ".dds").lower():
                return "wrong-variant-art"
            category = stash[row["UniqueStashTypesKey"]]["Id"] if row["UniqueStashTypesKey"] is not None else None
        if not word["HASH32"] or not visual["HASH16"]:
            return "missing-art-or-word"
        if base.get("className") == "Relic" and not relic:
            return "unexpected-relic"
        own = {mods[i]["HASH16"] for i in bases[base["row"]]["Implicit_Mods"] or []}
        matched, choices = [], []
        if name == "Against the Darkness":
            matched, choices = darkness(mods, stats)
            if (base["id"] != "Metadata/Items/Jewels/JewelRadiusDiamond" or word["HASH32"] != 1113144135
                    or data["explicit"] != ["[2 Random Jewel Modifiers]"]
                    or len(matched) != 1 or matched[0]["hash"] != 25584 or len(choices) != 21):
                return "unresolved-darkness"
        for card in ([] if choices else data["mods"]):
            result = match(card, index, families)
            if ring and card["family"] == "OnlySocketSpecificJewel" and card["stats"] == [
                    (f"local can only socket {ring[1]} gems", 1, 1)]:
                row = next((m for m in mods if m["Id"] == ring[2]), None)
                if row and rolls(row, stats) == [(f"local_can_socket_x_{ring[1]}_jewels_exclude_disallowed_types", 1, 1)]:
                    result = row, rolls(row, stats)
            if not result:
                return "unmatched-mod"
            mod, ranges = result
            if mod["HASH16"] in own:
                continue
            if any(x["hash"] == mod["HASH16"] for x in matched):
                return "duplicate-mod"
            implicit = any(card["text"].split("\n")[0] == line.split("\n")[0] for line in data["implicit"])
            matched.append({"id": mod["Id"], "hash": mod["HASH16"],
                            **({"implicit": True} if implicit else {}),
                            "stats": [{"id": s, "min": lo, "max": hi} for s, lo, hi in ranges]})
        if not matched or not data["explicit"]:
            return "no-explicit"
        explicit = [line for line in data["explicit"] if not (ring and line == "Has 1 Jewel Socket (Hidden)")]
        if ring and not any(m["id"] == ring[2] for m in matched):
            return "missing-jewel-type"
        if not choices and any(re.match(r"\[.*Random .*\]", line) for line in explicit):
            return "random-mods"
        # One Mods row may render several tooltip lines. Only treat it as
        # multiple lines when every displayed line is accounted for.
        lines = [line for card in data["mods"] for line in card["text"].splitlines()]
        if not choices and len(explicit) > sum(not m.get("implicit") for m in matched) and any(line not in lines for line in explicit):
            return "missing-explicit"
        rec["limit"] = meta.get("Limit", "")
        source = sources.get(name)
        if rec["limit"] and not source:
            limit = re.fullmatch(r"「([^」]+)」Dropped by", rec["limit"])
            candidates = by_monster[limit[1]] if limit else []
            if len(candidates) != 1:
                return "unresolved-source"
            # Zarokh's gear requires applying a particular unique relic, not
            # merely killing the boss. Do not mix it into his ordinary pool.
            source = {"monster": candidates[0]}
        if (relic or choices) and source != {"monster": "Metadata/Monsters/ApparitionBoss/SilentSpiresApparition"}:
            return "unconfirmed-relic-source"
        level = 64 if relic else data["level"]
        item = {"name": name, "word": word["HASH32"], "base": base["id"], "visualIdentity": visual["HASH16"],
                "stash": category, "level": level, "attributes": data["attributes"], "section": section,
                "gold": gold.get(word["_row"], 0), "mods": matched}
        if choices:
            item["randomPair"] = choices
        if source:
            item["source"] = source
            # The trial reward action, not an ordinary kill of the same monster,
            # is responsible for checking the ticket and active relic.
            if source.get("monster") == "Metadata/Monsters/ApparitionBoss/SilentSpiresApparition":
                item["manualOnly"] = True
        items.append(item)
        rec["mods"] = len(matched) + (2 if choices else 0)
        return "relic" if relic else "requires-relic" if item.get("manualOnly") else "source" if source else "world"

    # Preserve the locally validated Reflection skill grant exactly, including
    # the base implicit. Its public mod cards do not carry the skill link.
    for entry in old:
        if entry["name"] == "Echo of Kalandra" and entry["word"] == 2584912558 and entry["base"].endswith("/FourTwoHandSwordUnique3"):
            if any(m["id"] == "UniqueGrantsReflection1" for m in entry["mods"]):
                items.append(entry)
    for name in sorted(set(listing) | set(slots)):
        rec = {"name": name, "slotCount": len(slots[name]), "path": "", "base": "", "limit": "", "mods": 0}
        if any(x["name"] == name for x in items):
            rec.update(status="preserved", mods=len(items[0]["mods"]))
        else:
            rec["status"] = build(name, rec)
        report.append(rec)
    if not items or len({x["word"] for x in items}) != len(items):
        raise SystemExit("Empty result or duplicate name word, no catalog written")
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.with_suffix(".audit.csv").open("x", encoding="utf-8-sig", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=report[0])
        writer.writeheader()
        writer.writerows(report)
    with args.output.open("x", encoding="utf-8") as f:
        json.dump(items, f, ensure_ascii=False, separators=(",", ":"))
        f.write("\n")
    print(f"{len(items)} entries from {len(listing)} public names and {sum(map(len,slots.values()))} local slots.")
    print(Counter(r["status"] for r in report))


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--data", type=Path, required=True, help="Staged game data for this client")
    cli.add_argument("--output", type=Path, required=True, help="New catalog in a separate directory")
    cli.add_argument("--pages", type=Path, help="Location of the existing uniques.py public page cache")
    cli.add_argument("--offline", action="store_true", help="Do not request missing item pages")
    main(cli.parse_args())
