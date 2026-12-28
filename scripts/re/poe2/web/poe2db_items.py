"""Fetches poe2db.tw's item, modifier and crafting pages into data/web/poe2db/ and parses the modifier tables
(Agents/docs/poe2-items-crafting.md, "Web sources").

    python scripts/re/poe2/web/poe2db_items.py             fetch (cached) and write data/web/poe2db/parsed-mods.json
    python scripts/re/poe2/web/poe2db_items.py --offline   the cache only

Pages: every item class page of poe2db_mods.PAGES (each embeds `new ModsView({...})` with one list per pool:
"normal" the regular prefixes and suffixes, "corrupted", "desecrated", "essence", "perfect_essence",
"corruption_upgrade", "socketable" ...), the crafting pages (Crafting, Desecrated_Modifiers, Essence, Catalysts,
Liquid_Emotions, Reforging_Bench), each currency and omen page the Crafting page links, and the unique list
(Unique_item). Since late 2026 a row's hover link is an opaque token (`?s=...`), not the Mods Id, so a row is named
by what it shows: its affix name, level, generation type (1 prefix, 2 suffix, 5 corrupted ...), families, weight
(`DropChance`) and the stat line with its ranges. compare_items.py matches them to data/poe2/mods.json.

The output is a derived table of community data for comparison; it stays under data/web (gitignored) with the pages.
"""
import html as htmllib
import json
import os
import re
import sys

import webcache

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from poe2db_mods import PAGES  # noqa: E402  (the class pages and their tags, wave 69)

OUT = os.path.join(webcache.WEB, "poe2db", "parsed-mods.json")
CRAFTING = ["Crafting", "Desecrated_Modifiers", "Essence", "Catalysts", "Liquid_Emotions", "Reforging_Bench",
            "Unique_item", "Items", "Splinter"]
CURRENCY = ["Vaal_Orb", "Divine_Orb", "Orb_of_Scouring", "Orb_of_Alteration", "Blessed_Orb", "Sacred_Orb",
            "Fracturing_Orb", "Mirror_of_Kalandra", "Hinekoras_Lock", "Artificers_Orb", "Blacksmiths_Whetstone",
            "Armourers_Scrap", "Arcanists_Etcher", "Glassblowers_Bauble", "Gemcutters_Prism", "Lesser_Jewellers_Orb",
            "Greater_Jewellers_Orb", "Perfect_Jewellers_Orb", "Scroll_of_Wisdom", "Omen_of_Corruption",
            "Omen_of_the_Blessed", "Omen_of_Sanctification", "Omen_of_Catalysing_Exaltation", "Blazing_Flux",
            "Chilling_Flux", "Crackling_Flux", "Void_Flux", "Architects_Orb", "Orb_of_Extraction",
            "Vaal_Cultivation_Orb", "Core_Destabiliser", "Vaal_Armourers_Infuser", "Yaomacs_Orb_of_Sacrifice",
            "Vaal_Siphoner", "Flesh_Catalyst", "Diluted_Liquid_Ire", "Runic_Alloy", "Essence_of_Hysteria",
            "Perfect_Essence_of_the_Body", "Lesser_Essence_of_the_Body"]
SECTIONS = ("normal", "corrupted", "desecrated", "essence", "perfect_essence", "corruption_upgrade", "socketable",
            "breach_otherworldly", "breach_minion", "breach_caster", "incursion", "liquid", "enchant")

RANGE = re.compile(r"\((-?\d+(?:\.\d+)?)\D{1,3}?(-?\d+(?:\.\d+)?)\)|(?<![\w.])(-?\d+(?:\.\d+)?)(?![\w.])")


def text(fragment):
    """The visible text of an HTML fragment, the range dash as "-"."""
    t = re.sub(r"<span class=\"ndash\">.*?</span>", "-", fragment or "")
    t = re.sub(r"<br\s*/?>", " / ", t)
    return htmllib.unescape(re.sub(r"<[^>]+>", "", t)).strip()


def ranges(line):
    """The numbers of a stat line as [min, max] pairs, in order ("+(5-8) to Strength" -> [[5, 8]])."""
    out = []
    for m in re.finditer(r"\((-?\d+(?:\.\d+)?)-(-?\d+(?:\.\d+)?)\)|(?<![\w.(])(-?\d+(?:\.\d+)?)(?![\w.])", line):
        if m.group(1) is not None:
            out.append([float(m.group(1)), float(m.group(2))])
        else:
            v = float(m.group(3))
            out.append([v, v])
    return out


def view(html):
    i = html.find("new ModsView(")
    if i < 0:
        return None
    return json.JSONDecoder().raw_decode(html[i + len("new ModsView("):])[0]


def rows(v, section):
    out = []
    for e in v.get(section) or []:
        line = text(e.get("str"))
        out.append({
            "name": text(e.get("Name")), "level": int(e.get("Level") or 0),
            "gen": int(e.get("ModGenerationTypeID") or 0), "families": e.get("ModFamilyList") or [],
            "weight": int(e.get("DropChance") or 0), "text": line, "ranges": ranges(line),
            "spawn": e.get("spawn_no") or [], "modTags": [re.sub(r"<[^>]+>", "", t).strip() for t in e.get("mod_no") or []],
            "adds": e.get("adds_no") or [],
        })
    return out


def main():
    for p in CRAFTING + CURRENCY:
        webcache.poe2db(p)
    pages = []
    for name, tags in PAGES.items():
        html = webcache.poe2db(name)
        v = view(html) if html else None
        if v is None:
            print(f"{name}: no ModsView", file=sys.stderr)
            continue
        sections = {s: rows(v, s) for s in SECTIONS if v.get(s)}
        pages.append({"page": name, "class": v["opt"].get("ItemClassesCode"), "domain": v["opt"].get("ModDomainsID"),
                      "tags": tags, "sections": sections})
        print(f"{name}: " + ", ".join(f"{k} {len(r)}" for k, r in sections.items()), file=sys.stderr)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        json.dump(pages, f, ensure_ascii=False, indent=0)
    print(f"{len(pages)} pages -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
