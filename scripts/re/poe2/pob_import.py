"""A Path of Building (PoE2) build as a character preset of the tests (tests/GameServer.Core.Tests/Data/Presets).

    python scripts/re/poe2/pob_import.py <build.xml | code.txt> <preset.json> --name <neutral-name>

The input is Path of Building's saved XML or its export code (base64url of the zlib-packed XML) in a text file. The input
is only read. The preset holds the build alone: class, level, ascendancy, nodes, gems and items; nothing of the XML's
Import section (account, character name) nor its notes is copied.

Every item, mod line, gem or node that has no counterpart in the 1.0 data is listed under "unmapped" and printed: nothing
is dropped silently. An item's mod lines become Mods rows through the client's own texts (stat_descriptions.csd): the
line's template gives the stats and values, and the row is the one of the item's domain that rolls exactly those stats
with the values in its range. A value outside every row's range (an item from before a balance change) keeps its value on
the nearest row and is listed under "approximate".
"""
import argparse
import base64
import itertools
import json
import os
import re
import sys
import xml.etree.ElementTree as ET
import zlib

import dat

REPO = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))

SLOTS = {"Weapon 1": "weapon1", "Weapon 2": "offhand1", "Weapon 1 Swap": "weapon2", "Weapon 2 Swap": "offhand2",
         "Helmet": "helmet", "Body Armour": "body", "Gloves": "gloves", "Boots": "boots", "Amulet": "amulet",
         "Ring 1": "ring1", "Ring 2": "ring2", "Belt": "belt", "Flask 1": "flask1", "Flask 2": "flask2",
         "Charm 1": "charm1", "Charm 2": "charm2", "Charm 3": "charm3"}

# What a description's handler does to a stat before it is shown, undone: shown -> stat.
HANDLERS = {
    "negate": lambda v: -v, "negate_and_double": lambda v: -v / 2,
    "per_minute_to_per_second": lambda v: v * 60, "per_minute_to_per_second_0dp": lambda v: v * 60,
    "per_minute_to_per_second_1dp": lambda v: v * 60, "per_minute_to_per_second_2dp": lambda v: v * 60,
    "per_minute_to_per_second_2dp_if_required": lambda v: v * 60,
    "milliseconds_to_seconds": lambda v: v * 1000, "milliseconds_to_seconds_0dp": lambda v: v * 1000,
    "milliseconds_to_seconds_1dp": lambda v: v * 1000, "milliseconds_to_seconds_2dp": lambda v: v * 1000,
    "milliseconds_to_seconds_2dp_if_required": lambda v: v * 1000,
    "divide_by_one_hundred": lambda v: v * 100, "divide_by_one_hundred_2dp": lambda v: v * 100,
    "divide_by_one_hundred_2dp_if_required": lambda v: v * 100,
    "divide_by_ten_0dp": lambda v: v * 10, "divide_by_ten_1dp": lambda v: v * 10, "divide_by_ten_1dp_if_required": lambda v: v * 10,
    "deciseconds_to_seconds": lambda v: v * 10, "divide_by_two_0dp": lambda v: v * 2,
    "permyriad_per_minute_to_%_per_second": lambda v: v * 6000,
}
NUMBER = r"([+-]?\d+(?:\.\d+)?)"


def plain(text):
    """A text without the client's keyword markup, in one line."""
    text = re.sub(r"\[(?:[^\]|]*\|)?([^\]]*)\]", r"\1", text)
    return re.sub(r"\s+", " ", text.replace("\\n", " ")).strip()


def read_build(path):
    raw = open(path, "rb").read()
    text = raw.decode("utf-8-sig").strip()
    if text.startswith("<"):
        return ET.fromstring(text)
    try:
        code = re.sub(r"\s+", "", text)
        return ET.fromstring(zlib.decompress(base64.urlsafe_b64decode(code + "=" * (-len(code) % 4))))
    except Exception as e:
        raise SystemExit(f"{path}: neither Path of Building XML nor an export code ({e})") from e


def descriptions(text):
    """[(stat ids, regex, {placeholder: handlers}, limits)] of a .csd file's English lines."""
    out = []
    for block in re.split(r"\r?\ndescription\b", text)[1:]:
        lines = [l.strip() for l in block.split("lang ")[0].splitlines() if l.strip()]
        head = next((i for i, l in enumerate(lines) if re.match(r"\d+\s+\S", l)), None)
        if head is None:
            continue
        ids = lines[head].split()[1:]
        for line in lines[head + 1:]:
            m = re.match(r'((?:\S+\s+)*?)"(.*)"\s*(.*)$', line)
            if not m or "table_only" in m.group(1):
                continue
            limits = [x for x in m.group(1).split() if x not in ("gem_quality",)][:len(ids)]
            parts, order = [], []
            for piece in re.split(r"(\{\d*(?::[^}]*)?\})", plain(m.group(2))):
                if re.fullmatch(r"\{\d*(?::[^}]*)?\}", piece):
                    order.append(int(re.match(r"\{(\d*)", piece).group(1) or len(order)))
                    parts.append(NUMBER)
                else:
                    parts.append(re.escape(piece))
            words, handlers = m.group(3).split(), {}
            for a, b in zip(words, words[1:]):
                if b.isdigit() and not a.isdigit():
                    handlers.setdefault(int(b) - 1, []).append(a)
            out.append((ids, re.compile("".join(parts), re.I), order, handlers, limits))
    return out


def within(limit, value):
    if limit == "#":
        return True
    if limit.startswith("!"):
        return value != int(limit[1:])
    low, _, high = limit.partition("|")
    high = high or low
    return (low == "#" or value >= int(low)) and (high == "#" or value <= int(high))


def line_stats(line, table):
    """Every reading of a mod line: ((stat id, value), ...)."""
    found = []
    for ids, pattern, order, handlers, limits in table:
        m = pattern.fullmatch(line)
        if not m:
            continue
        values = {}
        for index, shown in zip(order, m.groups()):
            v = float(shown)
            for h in reversed(handlers.get(index, [])):
                v = HANDLERS.get(h, lambda x: x)(v)
            values[index] = round(v)
        for i, limit in enumerate(limits):       # a stat the text does not print: its limit names it
            if i not in values:
                number = re.fullmatch(r"(-?\d+)(?:\|.*)?", limit)
                values[i] = int(number.group(1)) if number else 1 if len(ids) == 1 else 0
        if any(not within(l, values[i]) for i, l in enumerate(limits)):
            continue
        reading = tuple((ids[i], v) for i, v in sorted(values.items()) if i < len(ids) and v)
        if reading and reading not in found:
            found.append(reading)
    return found


# The flags of a finished campaign that quests.json's passiveRewards has: the twelve skill books (24 points), the trials'
# ascendancy points, the three spirit skulls and the rewards without a choice.
CAMPAIGN = ["UnaSkillBookUsed", "CrowbellSkillBookUsed", "FinalLetterSkillBookUsed", "SerpentClanCasterBossDropUsed",
            "QuadrillaBossSkillBookUsed", "SacrificialHeartDestroyed", "A4BlindBeastSkillBookUsed", "A4Tattoo4Used",
            "CyclopsBoss-InterludePart1SkillBookUsed", "DwarvenPipeBoss-InterludePart2SkillBookUsed",
            "Oriana-InterludePart3SkillBookUsed", "BeastKilled-InterludeFinalSkillBookUsed",
            "AscendancyPoints1", "AscendancyPoints2", "AscendancyPoints3", "AscendancyPoints4", "HaveAscendancy",
            "SpiritDraught1Used", "SpiritDraught2Used", "GemcrustSkullUsed",
            "FinnPotionUsed", "ManorGargoyleUsed", "CroneDropUsed", "SoulCoreConsumableUsed",
            "G4_1_1-DigestedSulphitePotionUsed"]

# Path of Building's quest choices by what they grant, as the flag whose item's text says the same.
QUEST_CHOICES = {
    ("questAct 2Valley of the TitansMedallion", "30% increased Charm Effect Duration +1 Charm Slot"): ["MedallionHyenaActive"],
    ("questAct 2Valley of the TitansMedallion", "30% increased Charm Charges gained +1 Charm Slot"): ["MedallionSerpentActive"],
    ("questAct 4Abandoned PrisonGoddess of Justice", "30% increased Life Recovery from Flasks"): ["JusticeScaleActive1"],
    ("questAct 4Abandoned PrisonGoddess of Justice", "30% increased Mana Recovery from Flasks"): ["JusticeScaleActive2"],
    ("questAct 3Venom CryptsVenom Draught", "25% increased Stun Threshold"): ["SnakeLadyPotionUsed1"],
    ("questAct 3Venom CryptsVenom Draught", "30% increased Elemental Ailment Threshold"): ["SnakeLadyPotionUsed2"],
    ("questAct 3Venom CryptsVenom Draught", "25% increased Mana Regeneration Rate"): ["SnakeLadyPotionUsed3"],
    ("questAct 4Eye of HinekoraTribal Medicine", "30% increased Global Armour, Evasion and Energy Shield"): ["Act4KaomTotemUsed"],
    ("questAct 4Halls Of The DeadNgamahu's Test", "+5% to Fire Resistance"): ["Tattoo3_2Used"],
    ("questAct 4Halls Of The DeadTasalio's Test", "+5% to Cold Resistance"): ["Tattoo2_2Used"],
    ("questAct 4Halls Of The DeadTawhoa's Test", "+5% to Lightning Resistance"): ["Tattoo1_2Used"],
}
LOCAL_WEAPON = re.compile(r"local_(attack_speed|critical|minimum_added|maximum_added|physical_damage_\+|accuracy)")
LOCAL_ARMOUR = re.compile(r"local_(energy_shield|evasion|physical_damage_reduction_rating|base_evasion|base_physical_damage_reduction)")


class Mods:
    def __init__(self, server, full):
        self.rows = {}
        for r in list(server) + [f for f in full if f["id"] not in {s["id"] for s in server}]:
            key = tuple(sorted(s[0] for s in r["stats"]))
            self.rows.setdefault(key, []).append(r)

    def find(self, stats, kind, domain, tags):
        """The best row that has exactly these stats: (row, whether the values are in its range)."""
        want = dict(stats)
        best = None
        for r in self.rows.get(tuple(sorted(want)), []):
            off = sum(max(lo - want[s], 0, want[s] - hi) for s, lo, hi in (x[:3] for x in r["stats"]))
            weight = next((w[1] for w in r.get("spawnWeights", []) if w[0] in tags), 0)
            # "10% increased Attack Speed" is the weapon's own (local) stat on a weapon, the character's anywhere else.
            misplaced = any(pattern.match(x[0]) and where not in tags or where in tags and pattern.match("local_" + x[0].removeprefix("base_maximum_").removeprefix("base_"))
                            for x in r["stats"] for pattern, where in ((LOCAL_WEAPON, "weapon"), (LOCAL_ARMOUR, "armour")))
            score = (misplaced, r["kind"] not in kind, off > 0, r["domain"] != domain, not r.get("server", True), weight == 0, off, r["level"])
            if best is None or score < best[0]:
                best = (score, r, off == 0)
        return best and (best[1], best[2], best[0][0] or best[0][1])


def full_mods():
    """The Mods rows as mods.json's, for the rows the server's file does not have."""
    stats = [r["Id"] for r in dat.table("Stats")]
    kinds = {1: "prefix", 2: "suffix", 3: "implicit", 5: "corrupted"}
    for r in dat.table("Mods"):
        given = []
        for n in range(1, 7):
            s = r.get(f"Stat{n}")
            if isinstance(s, int):
                value = r.get(f"Stat{n}Value") or [r.get(f"Stat{n}Min", 0), r.get(f"Stat{n}Max", 0)]
                given.append([stats[s], min(value), max(value)])
        if given and not r["Id"].startswith("Monster"):
            yield {"id": r["Id"], "hash": r["HASH16"], "kind": kinds.get(r["GenerationType"], str(r["GenerationType"])),
                   "domain": r["Domain"], "level": r["Level"], "stats": given, "server": False}


def import_item(text, types, by_name, mods, table, report):
    lines = [l.strip() for l in text.strip().splitlines() if l.strip()]
    rarity = lines[0].split(":")[1].strip().lower()
    name = lines[1]
    # A magic item's only line is "Prefix Base of Suffix"; a rare or unique one has its base on the next line.
    if rarity in ("magic", "normal"):
        base = max((n for n in by_name if re.search(rf"\b{re.escape(n)}\b", name)), key=len, default=None)
        body = lines[2:]
    else:
        base, body = lines[2] if lines[2] in by_name else None, lines[3:]
    if base is None:
        report("items", name, "no base item type of this name")
        return None
    type_ = by_name[base]
    item = {"base": type_["id"], "baseName": base, "rarity": rarity, "itemLevel": 1, "quality": 0, "corrupted": False, "mods": [], "sockets": []}
    if rarity in ("rare", "unique"):
        item["name"] = name
    domain = 2 if "flask" in type_["tags"] or "utility_flask" in type_["tags"] else 1
    base_lines, waiting, implicits, seen = [], [], 0, 0
    for l in body:
        if l == "Corrupted":
            item["corrupted"] = True
        elif m := re.fullmatch(r"Item Level: (\d+)", l):
            item["itemLevel"] = int(m[1])
        elif m := re.fullmatch(r"Quality: (\d+)", l):
            item["quality"] = int(m[1])
        elif m := re.fullmatch(r"Rune: (.+)", l):
            rune = by_name.get(m[1])
            if rune is None:
                report("runes", f"{base}: {m[1]}", "no such rune in the item types")
            elif m[1] != "None":
                item["sockets"].append({"base": rune["id"], "name": m[1]})
        elif m := re.fullmatch(r"Implicits: (\d+)", l):
            implicits = int(m[1])
        elif re.match(r"(Unique ID|LevelReq|Sockets|Armour|Evasion|Energy Shield|Spirit|Charm Slots|Radius|Limited to|Prefix|Suffix|Crafted|Selected Variant|Variant|League|Source):", l):
            pass
        else:
            tags = set(re.findall(r"\{([a-z]+)\}", l))
            shown = plain(re.sub(r"\{[^}]*\}", "", l))
            implicit, seen = seen < implicits, seen + 1
            if shown == "Has 1 Charm Slot":
                continue        # what every belt has without a mod (0x142b9dd30)
            if "rune" in tags:
                continue        # what the item's own runes give, added again by the rune itself
            section = "enchant" if "enchant" in tags else "implicit" if implicit else "explicit"
            waiting.append((section, tags, shown, line_stats(shown, table)))
    done = set()
    order = range(len(waiting))
    own = [{"id": i["id"], "hash": i["hash"], "stats": [[x["id"], x["min"], x["max"]] for x in i["stats"]]} for i in type_.get("implicits", [])]
    want_tags = list(type_["tags"])

    def add(section, tags, row, values, exact, shown):
        item["mods"].append({"section": section, "id": row["id"], "hash": row["hash"],
                             "values": [values.get(s[0], s[1]) for s in row["stats"]], "text": shown,
                             **({"fractured": True} if "fractured" in tags else {})})
        if not exact:
            report("approximate", f"{base}: {shown}", f"outside {row['id']}'s range {[s[1:3] for s in row['stats']]}; the value is kept")
        if row.get("server") is False:
            report("notInServerTable", f"{base}: {shown}", f"{row['id']} is in the client's Mods but not in the server's mods.json")

    def kinds(section):
        return {"implicit": ("implicit",), "enchant": ("corrupted",)}.get(section, ("prefix", "suffix"))

    def pairs(candidates):
        for i, j in candidates:
            if i in done or j in done or waiting[i][0] != waiting[j][0]:
                continue
            for a, b in itertools.product(waiting[i][3], waiting[j][3]):
                h = mods.find(a + b, kinds(waiting[i][0]), domain, want_tags)
                if h and h[1] and not h[2]:
                    add(waiting[i][0], waiting[i][1] | waiting[j][1], h[0], dict(a + b), True, waiting[i][2] + " / " + waiting[j][2])
                    done.update((i, j))
                    break

    # A line no row has alone is half of a mod with two lines ("Companions have 14% increased Attack Speed").
    halves = [i for i in order if waiting[i][3] and not any(mods.find(r, kinds(waiting[i][0]), domain, want_tags) for r in waiting[i][3])]
    pairs((i, j) for i in halves for j in order if j != i)
    for loose in (False, True):
        # Single lines whose row rolls the value, then two lines of one row, then the nearest row.
        for i in order:
            if i in done:
                continue
            section, tags, shown, readings = waiting[i]
            base_row = next(((r, dict(v)) for r in own for v in readings if section == "implicit" and {x[0] for x in r["stats"]} == set(dict(v))), None)
            if base_row:        # the base's own implicit
                off = any(not x[1] <= base_row[1][x[0]] <= x[2] for x in base_row[0]["stats"])
                add(section, tags, base_row[0], base_row[1], not off, shown)
                done.add(i)
                continue
            hits = [(h, dict(r)) for r in readings if (h := mods.find(r, kinds(section), domain, want_tags)) and (loose or (h[1] and not h[2]))]
            if hits:
                (row, exact, _), values = min(hits, key=lambda h: (h[0][2], not h[0][1]))
                add(section, tags, row, values, exact, shown)
                done.add(i)
        if loose:
            break
        pairs(list(itertools.combinations([i for i in order if i not in done], 2)))
    for i in order:
        if i not in done:
            section, _, shown, readings = waiting[i]
            if section == "implicit" and re.match(r"(Used when|Gains .* per Second|Has \d+ Charm Slot)", shown):
                continue        # the base's own text, not a mod: it comes with the base
            report("mods", f"{base}: {shown}", "no text of the client matches" if not readings
                   else f"no Mods row has {[s for s, _ in readings[0]]}")
    return item


def main():
    p = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    p.add_argument("build")
    p.add_argument("preset")
    p.add_argument("--name", required=True, help="the preset's own name (never the character's)")
    p.add_argument("--choose", default="", help="the options taken on nodes with a choice, by node id, comma separated")
    p.add_argument("--campaign", action="store_true", help="the quest rewards of a finished campaign (CAMPAIGN)")
    p.add_argument("--bar", default="", help="the skill bar: slot=skill name, comma separated (slot 0 is the left mouse button)")
    p.add_argument("--quest-flags", default="", help="more quest flags, comma separated")
    a = p.parse_args()
    root = read_build(a.build)
    load = lambda f: json.load(open(os.path.join(REPO, "data", "poe2", f), encoding="utf-8"))
    types = load("item-types.json")
    by_name = {}
    for t in types:
        if t.get("name") and "components" in t:
            by_name.setdefault(t["name"], t)
    nodes = {n["graphId"]: n for n in load("passives.json")}
    gems = load("gems.json")
    unmapped = {}

    def report(what, thing, why):
        unmapped.setdefault(what, []).append({"what": thing, "why": why})

    path = "data/statdescriptions/stat_descriptions.csd"
    dat.fetch([path])
    table = descriptions(open(dat.cached(path), "rb").read().decode("utf-16"))
    mods = Mods(load("mods.json"), full_mods())

    build, spec = root.find("Build"), root.find("Tree/Spec")
    preset = {"name": a.name, "class": build.get("className"), "level": int(build.get("level")),
              "ascendancy": build.get("ascendClassName") if build.get("ascendClassName") != "None" else None,
              "source": "Path of Building", "tree": spec.get("treeVersion")}

    roots = load("passive-tree.json")["roots"]
    choose = {int(x) for x in a.choose.split(",") if x}
    chosen = {}
    for o in spec.iter("AttributeOverride"):
        for attribute in ("str", "dex", "int"):
            for n in (o.get(f"{attribute}Nodes") or "").split(","):
                if n:
                    chosen[int(n)] = attribute
    preset["nodes"] = []
    for n in (int(x) for x in (spec.get("nodes") or "").split(",") if x):
        node = nodes.get(n)
        if str(n) in roots or (node or {}).get("ascendancy"):
            continue            # the class's and the ascendancy's start: not allocated, every character has them
        if node is None:
            report("nodes", str(n), "not in the 1.0 tree")
        else:
            entry = {"id": n, "name": node["name"]}
            if node.get("attribute"):
                entry["attribute"] = chosen.get(n)
                if n not in chosen:
                    report("nodes", f"{n} {node['name']}", "an attribute node without a chosen attribute")
            elif node.get("choices"):
                taken = next((c for c in node["choices"] if c in choose), None)
                if taken is None:
                    report("nodes", f"{n} {node['name']}", "Path of Building's file does not say which option is taken: "
                           + ", ".join(f"{c} {nodes[c]['name']}" for c in node["choices"]) + " (--choose)")
                else:
                    entry["choice"] = taken
                    preset.setdefault("assumptions", []).append(
                        f"{node['name']}: {nodes[taken]['name']} was chosen at the import, the build's file does not say which option is taken")
            preset["nodes"].append(entry)

    by_effect = {g["effect"]["id"]: g for k in gems.values() if isinstance(k, list) for g in k if isinstance(g, dict) and g.get("effect")}
    by_id = {}
    for k in gems.values():
        for g in k if isinstance(k, list) else []:
            if isinstance(g, dict) and "id" in g:
                by_id.setdefault(g["id"], []).append(g)
    active = root.find("Skills").get("activeSkillSet") or "1"
    skill_set = next((s for s in root.findall("Skills/SkillSet") if s.get("id") == active), root.find("Skills"))
    preset["skills"] = []
    for s in skill_set.findall("Skill"):
        group = []
        for g in s.findall("Gem"):
            wanted = (g.get("gemId") or "").replace("Items/Gem/", "Items/Gems/")
            same = by_id.get(wanted) or by_id.get(g.get("gemId")) or []
            gem = next((x for x in same if (x.get("effect") or {}).get("id") == g.get("skillId")), None) or by_effect.get(g.get("skillId")) \
                or next(iter(same), None)
            entry = {"name": g.get("nameSpec"), "skill": g.get("skillId"), "level": int(g.get("level")), "quality": int(g.get("quality") or 0)}
            if gem is None:
                if not s.get("source"):
                    report("gems", entry["name"], f"{g.get('gemId')} / {g.get('skillId')} is not in gems.json")
                elif not s.get("source").startswith("Tree"):
                    continue        # Bow Shot and thorns: every character's own, nothing to socket
                else:
                    report("gems", entry["name"], f"granted by {s.get('source')}, not in gems.json")
            else:
                entry["gem"] = gem["id"]
            group.append(entry)
        if group:
            preset["skills"].append({**({"grantedBy": s.get("source")} if s.get("source") else {}), "gems": group})

    items = root.find("Items")
    texts = {i.get("id"): i.text for i in items.findall("Item")}
    worn = next((s for s in items.findall("ItemSet") if s.get("id") == items.get("activeItemSet")), items.find("ItemSet"))
    preset["items"] = []
    for slot in worn.findall("Slot"):
        if slot.get("itemId") in (None, "0"):
            continue
        if slot.get("name") not in SLOTS:
            report("items", slot.get("name"), "a slot the server does not have")
            continue
        if item := import_item(texts[slot.get("itemId")], types, by_name, mods, table, report):
            preset["items"].append({"slot": SLOTS[slot.get("name")], **item})
    if any(True for _ in root.iter("Socket") if _.get("itemId") not in (None, "0")):
        report("items", "jewels in the tree", "jewel sockets are not imported yet")

    preset["questFlags"] = (CAMPAIGN if a.campaign else []) + [f for f in a.quest_flags.split(",") if f]
    for config in root.iter("Input"):
        if config.get("name", "").startswith("quest"):
            flags = QUEST_CHOICES.get((config.get("name"), " ".join((config.get("string") or "").split())))
            if flags:
                preset["questFlags"] += flags
            elif config.get("string"):
                report("quests", config.get("name")[5:] + ": " + " ".join(config.get("string").split()), "no quest item of the 1.0 data grants it")
    if a.bar:
        preset["bar"] = dict(x.split("=", 1) for x in a.bar.split(","))
    preset["unmapped"] = unmapped
    with open(a.preset, "w", encoding="utf-8", newline="\n") as f:
        json.dump(preset, f, indent=1, ensure_ascii=False)
        f.write("\n")
    print(f"{a.preset}: level {preset['level']} {preset['ascendancy'] or preset['class']}, {len(preset['nodes'])} nodes, "
          f"{sum(len(s['gems']) for s in preset['skills'])} gems, {len(preset['items'])} items, "
          f"{sum(len(i['mods']) for i in preset['items'])} mods")
    for what, things in unmapped.items():
        for t in things:
            print(f"  {what}: {t['what']}: {t['why']}")


if __name__ == "__main__":
    main()
