"""Build an audited unique catalog beside its report. Never change the input files.

python scripts/re/poe2/unique_catalog.py --data data/poe2 --output artifacts/checked/uniques.json --offline

The local client knows the art, names and roll ranges, but not which modifiers
belong together on an item. Use the separate item pages already used by uniques.py
for those relationships, then require exact matches in the selected client.
No raw page or client asset is copied into the catalog. No guessed affix rolls.

Only public pages with no displayed source restriction are default local world
drops. This is a policy for the offline server, not a list of official drop
weights. Items with unresolved source restrictions are manual-only. The five unique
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


# The 1.0.1 Words and public index spell these names differently. In addition
# to the named crosswalk, require the exact client visual and all roll ranges.
SPELLINGS = {
    "Brynabas": "Byrnabas",
    "Horns of Bynden": "Horns of Brynden",
    "Splinter of Loratta": "Splinter of Lorrata",
}


# Hidden sockets are not Mods rows. Check both the displayed count and the
# 1.0.1 base/name before creating a fixed socket layout.
SOCKETS = {
    "Tabula Rasa": (1397708555, 1815270994, 6, "Jewel"),
    "Greymake": (3611229916, 1428502334, 4, "Augment"),
    "Darkness Enthroned": (1242526827, 342158463, 2, "Augment"),
    "The Bringer of Rain": (1363245311, 2556040080, 4, "Augment"),
    "Runeseeker's Call": (3882511831, 3342182255, 5, "Augment"),
}

# Subset of 1.0.1 grants where the separate implicit names the skill but the
# public cards omit the grant or show only its visible stats.
GRANTS = {
    "Alpha's Howl": ("UniqueWerewolfPackSkill1", 1390, "Werewolf Pack", 14),
    "Brynabas": ("UniqueByrnabasLightningVariation1", 1172, "Storm Caster", 5),
    "Corpsewade": ("UniqueTriggerDecomposeOnStep1", 681, "Decompose", 13),
    "Duskblight": ("UniqueImpuritySkill1", 91, "Impurity", 14),
    "Forgotten Warden": ("UniqueSpiritVesselSkill1", 1184, "Spirit Vessel", 16),
    "Gatecrasher": ("UniqueKineticOverloadSkill1", 1203, "Kinetic Overload", 4),
    "Horror's Flight": ("UniqueCrushingFearSkill1", 264, "Crushing Fear", 15),
    "Runeseeker's Call": ("UniqueTheStarsAnswerSkill1", 1131, "The Stars Answer", 15),
    "The Auspex": ("UniqueMistRavenCompanionSkill1", 132, "Mist Raven", 14),
    "The Fallen Formation": ("UniqueEnduringLegacySkill1", 1268, "Enduring Legacy", 13),
}

# Only the audited client rows may omit the indicated *fixed* field on the
# public card. In particular, never drop a zero skill/keystone identifier:
# zero there can be an unresolved placeholder for the actual selected skill.
OMITTED = {
    "UniquePackleader1": ("dummy_stat_display_nothing", 1, 1),
    "UniqueSpiritVesselSkill1": ("dummy_stat_display_nothing", 1, 1),
    "UniqueKineticOverloadSkill1": ("dummy_stat_display_nothing", 1, 1),
    "UniqueBloodMagic1": ("dummy_stat_display_nothing", 0, 0),
    "UniqueBloodMagic2": ("dummy_stat_display_nothing", 0, 0),
    "FreezeDurationUnique__1": ("chill_duration_+%", 0, 0),
    "UniqueJewelAlternateTreeInRadiusKalguur": ("local_unique_jewel_break_timeless_jewel_calculators", 0, 0),
    "UniqueJewelAlternateTreeInRadiusAbyssal": ("local_unique_jewel_break_timeless_jewel_calculators", 0, 0),
}


def hidden_match(card, fixed, families):
    # Keep the full client order and arity for serialization. Two Blood Magic
    # rows have equivalent effects. Reject any new difference between them.
    candidates = []
    for row, ranges in fixed:
        extra = OMITTED[row["Id"]]
        if ranges.count(extra) != 1 or {families[f]["Id"] for f in row["Families"]} != {card["family"]}:
            continue
        visible = [s for s in ranges if s != extra]
        if card_key(row["GenerationType"], row["Domain"], visible) == card_key(
                card["generation"], card["domain"], card["stats"]):
            candidates.append((row, ranges))
    effects = [{k: v for k, v in row.items() if k not in ("Id", "HASH16", "HASH32", "_row")}
               for row, _ in candidates]
    return candidates[0] if effects and all(e == effects[0] for e in effects) else None


def split_cards(name, body, primary):
    # These pages put the primary variant's card table after the preview
    # of a different variant. Use only one complete table, matching every
    # line against the FIRST preview. Do not merge partial card tables.
    if name not in {"Brynabas", "Horror's Flight", "The Auspex", "The Vertex", "The Fallen Formation", "Voices"}:
        return primary, {}
    matches = []
    for part in body.split("UniquePopup")[2:]:
        block, meta = popup("UniquePopup" + part)
        if not meta or any(primary[k] != block[k] for k in ("attributes", "level", "implicit")):
            continue
        cards = block["mods"]
        if name == "Brynabas" and any(c["family"] and c["text"] ==
                                    "+(30-40)% to Lightning Resistance\nCannot be Shocked" for c in cards):
            # Lightning resistance and immunity are already one variant row.
            cards = [c for c in cards if c["text"] != "Cannot be Shocked"]
        shown = [{"text": v} for v in primary["explicit"] + primary["implicit"]]
        if not missing_lines(primary["explicit"], cards) and not missing_lines([c["text"] for c in cards], shown):
            matches.append(({**primary, "mods": cards}, meta))
    return matches[0] if len(matches) == 1 else (primary, {})


def grant_card(name, data, matched, by_id, stats, grants, skills):
    mod_id, skill, label, level = GRANTS[name]
    mod = by_id.get(mod_id)
    if (not mod or f"Grants Skill: Level {level} {label}" not in data["implicit"]
            or grants.get(mod["_row"]) != [skill] or skills.get(skill) != label):
        return False
    if not any(m["id"] == mod_id for m in matched):
        ranges = rolls(mod, stats)
        if len(ranges) != 1 or ranges[0][0] != "dummy_stat_display_nothing" or ranges[0][1] != ranges[0][2]:
            return False
        s, lo, hi = ranges[0]
        matched.append({"id": mod_id, "hash": mod["HASH16"], "stats": [{"id": s, "min": lo, "max": hi}]})
    return True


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

    def family_names(pair):
        return {families[f]["Id"] for f in pair[0]["Families"] or []}

    if ", " in card["family"]:
        # The page joins multiple families into one label. Require all of
        # them and reject rows that differ in anything except their identity.
        required = set(card["family"].split(", "))
        matches = [pair for pair in candidates if family_names(pair) == required]

        def effect(pair):
            return {k: v for k, v in pair[0].items() if k not in ("Id", "HASH16", "HASH32", "_row")}

        if not matches or any(effect(p) != effect(matches[0]) for p in matches[1:]):
            return None
        return matches[0]
    by_family = [pair for pair in candidates if card["family"] in family_names(pair)]
    # A unique match with a different family can have very different effects.
    # With equivalent fields, keep the same preference/order as uniques.py.
    if not by_family:
        if card["family"] or len(candidates) != 1:
            return None
        return candidates[0]
    return max(by_family, key=lambda p: p[0]["Id"].startswith("Unique"))


def popup(body):
    """Use one self-contained popup, never the union of variant and legacy cards."""
    start = body.find("UniquePopup")
    if start == -1:
        return None, {}
    end = body.find("UniquePopup", start + 1)
    if end != -1:
        body = body[:end]
    data, meta = site.parse(body), fields(body)
    if not meta.get("Icon") or not meta.get("BaseType") or not data["mods"]:
        return data, {}
    return data, meta


def base_ranges(base):
    return {card_key(None, None, [(s["id"], s["min"], s["max"]) for s in mod["stats"]])
            for mod in base.get("implicits", []) if mod.get("stats")}


def select_base(candidates, data):
    if len(candidates) <= 1:
        return next(iter(candidates), None)
    # Shared base names can denote rings with different implicits, sceptres
    # with different granted skills, or an older tier with different requirements.
    granted = {v.removeprefix("Grants Skill: ") for v in data["implicit"]
               if v.startswith("Grants Skill: ") and not v.startswith("Grants Skill: Level ")}
    implicit = {card_key(None, None, c["stats"]) for c in data["mods"]
                if c["text"] in data["implicit"] and c["stats"]}
    if granted and any(b.get("grants") for b in candidates):
        candidates = [b for b in candidates if b.get("grants", {}).get("name") in granted]
    if implicit and any(base_ranges(b) for b in candidates):
        candidates = [b for b in candidates if implicit <= base_ranges(b)]
    if len(candidates) > 1 and data["attributes"]:
        fields = {"Str": "strength", "Dex": "dexterity", "Int": "intelligence"}
        candidates = [b for b in candidates if b.get("dropLevel") == data["level"] and
                      all(b.get("requirements", {}).get(k, 0) == data["attributes"].get(a, 0)
                          for a, k in fields.items())]
    return candidates[0] if len(candidates) == 1 else None


def repeated_explicit(card, data, base):
    # The page can print one card twice for a single explicit line. A shared
    # implicit must already be present on the base; preserve both actual rolls.
    text = card["text"]
    if data["mods"].count(card) != 2 or data["explicit"].count(text) != 1:
        return False
    if text not in data["implicit"]:
        return True
    return (data["implicit"].count(text) == 1 and
            card_key(None, None, card["stats"]) in base_ranges(base))


def missing_lines(explicit, cards):
    # Popup rendering can split one multiline card into two multiline fields.
    lines = Counter(line for c in cards for line in c["text"].splitlines())
    return Counter(line for v in explicit for line in v.splitlines()) - lines


def resolve_source(limit, existing, by_monster):
    source = existing.get("source")
    if source:
        return source, bool(existing.get("manualOnly"))
    # A missing source label on re-export must not turn restricted items
    # into world drops. Only map a newly confirmed, unique monster identity.
    if limit:
        label = re.fullmatch(r"「([^」]+)」Dropped by", limit)
        candidates = by_monster.get(label[1], []) if label else []
        if len(candidates) == 1:
            return {"monster": candidates[0]}, False
        return None, True
    return None, bool(existing.get("manualOnly"))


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
    previous = {r["name"]: r for r in old}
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

    by_id = {m["Id"]: m for m in mods}
    fixed = [(m, rolls(m, stats)) for m in mods if m["Id"] in OMITTED]
    grants = defaultdict(list)
    for row in dat.table("ModGrantedSkills"):
        grants[row["Mod"]].append(row["Skill"])
    skill_file = args.data / "gems.json"
    skills = {g["skillGemsRow"]: g["name"] for g in json.loads(skill_file.read_bytes())["skills"]
              if "skillGemsRow" in g and "name" in g} if skill_file.is_file() else {}
    index = defaultdict(list)
    for mod in mods:
        ranges = rolls(mod, stats)
        if ranges:
            index[card_key(mod["GenerationType"], mod["Domain"], ranges)].append((mod, ranges))
    listing = {n: (path, b, s) for n, path, b, s in site.unique_list()}
    report, items = [], []

    def build(name, rec):
        ring = RINGS.get(name)
        public_name = ring[0] if ring else SPELLINGS.get(name, name)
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
        data, meta = popup(body)
        if data is None:
            return "missing-popup"
        tabula = name == "Tabula Rasa"
        if tabula and body.count("UniquePopup") == 1 and not data["mods"] and not data["implicit"]:
            meta = fields(body)
        if not meta:
            data, meta = split_cards(name, body, data)
        if not meta.get("Icon") or not meta.get("BaseType"):
            return "missing-cards"
        base = select_base(by_name[meta["BaseType"]], data)
        if not base:
            return "ambiguous-base"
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
            if (visual.get("DDSFile") or "").lower() != (meta["Icon"] + ".dds").lower():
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
            result = match(card, index, families) or hidden_match(card, fixed, families)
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
            repeated = repeated_explicit(card, data, base)
            if any(x["hash"] == mod["HASH16"] for x in matched):
                if repeated:
                    continue
                return "duplicate-mod"
            implicit = not repeated and any(card["text"].split("\n")[0] == line.split("\n")[0] for line in data["implicit"])
            matched.append({"id": mod["Id"], "hash": mod["HASH16"],
                            **({"implicit": True} if implicit else {}),
                            "stats": [{"id": s, "min": lo, "max": hi} for s, lo, hi in ranges]})
        if name in GRANTS and not grant_card(name, data, matched, by_id, stats, grants, skills):
            return "unconfirmed-skill"
        if (not matched and not tabula) or not data["explicit"]:
            return "no-explicit"
        explicit = [line for line in data["explicit"] if not (ring and line == "Has 1 Jewel Socket (Hidden)")]
        if name in SOCKETS:
            base_hash, word_hash, count, kind = SOCKETS[name]
            hidden = f"Has {count} {kind} Sockets (Hidden)"
            if (base["hash"] != base_hash or word["HASH32"] != word_hash or "Sockets" not in base["components"]
                    or explicit.count(hidden) != 1 or tabula and (matched or len(explicit) != 1)):
                return "unconfirmed-sockets"
            explicit.remove(hidden)
        if name in GRANTS:
            grant = "Grants Skill: " + GRANTS[name][2]
            if grant in explicit:
                explicit.remove(grant)
        if name == "Rathpith Globe" and "rathpith surge [3]" in explicit:
            surge = [s for m in matched for s in m["stats"] if s["id"] == "rathpith_surge"]
            if len(surge) == 3 and all(s["min"] == s["max"] == 1 for s in surge):
                explicit.remove("rathpith surge [3]")
        if ring and not any(m["id"] == ring[2] for m in matched):
            return "missing-jewel-type"
        if not choices and any(re.match(r"\[.*Random .*\]", line) for line in explicit):
            return "random-mods"
        # One Mods row may render several tooltip lines. Only treat it as
        # multiple lines when every displayed line is accounted for.
        # Previously checked entries may aggregate two rolls into one line.
        # Do not infer such arithmetic for newly discovered entries.
        fewer_rows = len(explicit) > sum(not m.get("implicit") for m in matched)
        if not choices and (name not in previous or fewer_rows) and missing_lines(explicit, data["mods"]):
            return "missing-explicit"
        rec["limit"] = meta.get("Limit", "")
        source, manual = resolve_source(rec["limit"], previous.get(name, {}), by_monster)
        if (relic or choices) and source != {"monster": "Metadata/Monsters/ApparitionBoss/SilentSpiresApparition"}:
            return "unconfirmed-relic-source"
        level = 64 if relic else data["level"]
        item = {"name": name, "word": word["HASH32"], "base": base["id"], "visualIdentity": visual["HASH16"],
                "stash": category, "level": level, "attributes": data["attributes"], "section": section,
                "gold": gold.get(word["_row"], 0), "mods": matched}
        if name in SOCKETS:
            item["fixedSockets"] = SOCKETS[name][2]
        # Variants, trial rewards and items whose build-changing effects are
        # unavailable should not enter the player drop/chance pool by mistake.
        if name in {"Brynabas", "Heroic Tragedy", "Undying Hate", "Voices", "The Bringer of Rain"}:
            manual = True
        if manual:
            # Retain the relationship in the private audit only. ManualOnly
            # excludes these from the world pool and chance crafting.
            item["manualOnly"] = True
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
        if manual and not source:
            return "restricted-manual"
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
