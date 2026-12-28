"""Writes data/poe2/uniques.json: every PoE2 unique item with its base type, its fixed mods (Mods.datc64 rows with their
HASH16 and roll ranges), its name word and its art (PORTING-POE2.md, wave 70).

    python scripts/re/poe2/uniques.py [--offline]
    python scripts/re/poe2/uniques.py --echo-only artifacts/poe2-trial/data/poe2/uniques.json

--echo-only creates a new one-item catalog beside a staged item-types.json. It uses only local game
tables, without downloading pages. The full import uses the same native Reflection grant lookup.

The client's data names the uniques (Words wordlist 6) and their art (UniqueStashLayout -> ItemVisualIdentity) but not
their bases or mods: unique mods are ordinary Mods rows (GenerationType 3, "Unique..." Ids) that no table ties to a
unique. The list and each unique's mods come from poe2db.tw (one page per unique: the popup's lines and, per mod, its
family, domain, generation type and stats with their ranges); each mod is then matched to the Mods row with the same
generation type, domain, family, stats in order and ranges. Pages are cached in Tools/re/out/poe2db (--offline reads the
cache only).

Per unique: name, word (Words HASH32, the item data's name), base (BaseItemTypes Id), visualIdentity (the stash layout's
ItemVisualIdentity HASH16; the base's when the unique has no layout row), gold (UniqueGoldPrices Price for the name word,
0 without a row; POE2_UNIQUES_OUT writes elsewhere), stash (UniqueStashTypes Id), level and the
attribute requirements poe2db shows, section (poe2db's Weapon / Armour / Other / Cultivated), release (the league it came
with), legacy (no UniqueStashLayout row: not in this client's unique collection), mods [{id, hash, text, stats [{id, min,
max}]}] in the tooltip's order (the base's own implicits are left out: the server rolls them from the type), unmatched
(lines no Mods row matched; the server leaves them off), webAugmentSockets (the number of poe2db's line "Has N Augment Sockets
(Hidden)", a WEB value: no Mods row or .it file of the client has it, and whether it is what a drop has or the most it can have
is not known; the line stays among the unmatched), and for gloves wraps: the mods they have as Fists of Stone, what the
Martial Artist's Way of the Stonefist makes of worn gloves, the implicits of that base among them. A "source" added by hand ({"monster": MonsterVarieties Id} or
{"area": WorldAreas Id}: the only place the unique drops) is kept; without one it drops anywhere.
"""
import argparse
import html
import json
import os
import re
import sys
import time
import urllib.parse
import urllib.request
from pathlib import Path

import dat
import passive_tree

OUT = os.environ.get("POE2_UNIQUES_OUT") or os.path.join(dat.REPO, "data", "poe2", "uniques.json")
WEB = os.path.join(dat.REPO, "Tools", "re", "out", "poe2db")
SITE = "https://poe2db.tw"
LIST = "/us/Unique_item"
OFFLINE = False


def page(path):
    """A poe2db page, from the cache or fetched (with a pause between fetches)."""
    os.makedirs(WEB, exist_ok=True)
    f = os.path.join(WEB, re.sub(r"[^A-Za-z0-9_.%-]", "_", path.strip("/")) + ".html")
    if os.path.exists(f):
        return open(f, encoding="utf-8").read()
    if OFFLINE:
        raise SystemExit(f"{path}: not cached (--offline)")
    req = urllib.request.Request(SITE + path, headers={"User-Agent": "Mozilla/5.0 (item data generator)"})
    for attempt in range(3):
        try:
            body = urllib.request.urlopen(req, timeout=60).read().decode("utf-8")
            break
        except Exception as e:  # noqa: BLE001 (network errors of any kind: retry, then stop)
            if attempt == 2:
                raise SystemExit(f"{path}: {e}")
            time.sleep(5)
    open(f, "w", encoding="utf-8").write(body)
    time.sleep(0.4)
    return body


def text(fragment):
    """Visible text of an HTML fragment: tags dropped, entities decoded, the range dash as "-", spaces collapsed."""
    t = re.sub(r"<br\s*/?>", "\n", fragment)
    t = re.sub(r"<[^>]+>", "", t)
    t = html.unescape(t).replace("\u2014", "-").replace("\u2013", "-").replace("\ufffd", "-")
    return "\n".join(re.sub(r"\s+", " ", line).strip() for line in t.split("\n")).strip()


HANDS = ">Fists of Stone<"

SECTIONS = {"WeaponUnique": "weapon", "ArmourUnique": "armour", "OtherUnique": "other", "CultivatedUniques": "cultivated"}


def kept_sources(path):
    """The hand-entered "source" of each unique in the file about to be rewritten, by name."""
    if not os.path.exists(path):
        return {}
    with open(path, encoding="utf-8") as f:
        return {u["name"]: u["source"] for u in json.load(f) if u.get("source") is not None}


def unique_list():
    """[(name, page path, base name, section)] in the list page's order, each name once."""
    body = page(LIST)
    marks = sorted((m.start(), SECTIONS[m.group(1)]) for m in re.finditer(r'id="(' + "|".join(SECTIONS) + r')"', body))
    out, seen = [], set()
    for m in re.finditer(r'href="(/us/[^"]+)"><span class="uniqueName">([^<]*)</span>\s*<span class="uniqueTypeLine">([^<]*)', body):
        name = html.unescape(m.group(2)).strip()
        section = next((s for at, s in reversed(marks) if at < m.start()), "other")
        if name in seen:
            continue
        seen.add(name)
        out.append((name, m.group(1), html.unescape(m.group(3)).strip(), section))
    return out


def cards_of(body):
    """The mod cards of a page's form, in the tooltip's order."""
    mods = []
    for head, table in re.findall(r'<h5 class="card-header">((?:(?!</h5>).)*)</h5>\s*<table[^>]*>(.*?)</table>', body, re.S):
        rows = dict((text(k), v) for k, v in re.findall(r"<tr><th>(.*?)<td>(.*?)(?=<tr>|$)", table, re.S))
        if "GenerationType" not in rows or "Stats" not in rows:
            continue
        stats = []
        for li in re.findall(r"<li>(.*?)</li>", rows["Stats"], re.S):
            # "spell damage +% <badge>60 <ndash>-</ndash> 100</badge> <badge>Global</badge>": the badge holds the range
            # (one number for a fixed value), the dash in a span of its own.
            m = re.match(r"\s*(.*?)\s*<span class=\"badge bg-primary\">", li, re.S)
            if not m:
                continue
            r = re.match(r"\s*(-?\d+)(?:\s*-\s*(-?\d+))?", text(li[m.end():]))
            if not r:
                continue
            lo = int(r.group(1))
            stats.append((text(m.group(1)), lo, int(r.group(2)) if r.group(2) else lo))
        gen = re.search(r"\((\d+)\)", text(rows["GenerationType"]))
        dom = re.search(r"\((\d+)\)", text(rows.get("Domains", "")))
        mods.append({"text": text(head), "family": text(rows.get("Family", "")), "generation": int(gen.group(1)) if gen else None,
                     "domain": int(dom.group(1)) if dom else None, "stats": stats})
    return mods


def parse(body):
    """The unique page's popup (requirements, implicit and explicit lines, flavour), name-value cards and mod cards."""
    # A unique with several forms has a tab with popup and cards for each; the first is the item itself. The gloves' last is
    # "Fists of Stone", what the Way of the Stonefist makes of them (HANDS below): its mods are not the unique's.
    first = body.find("UniquePopup")
    second = body.find("UniquePopup", first + 1)
    hands = next((m.start() for m in re.finditer("UniquePopup", body) if HANDS in body[m.start():m.start() + 3000]), -1)
    wraps = body[hands:] if hands > first else ""
    if hands > first:
        body = body[:hands]
    if 0 < second < len(body) and "GenerationType" in body[first:second]:
        body = body[:second]
    pop = body[first:]
    pop = pop[:pop.find('class="itemboximage"')]
    req = re.search(r'class="requirements">(.*?)</div>', pop, re.S)
    req = text(req.group(1)) if req else ""
    level = re.search(r"Level (\d+)", req)
    attrs = {k: int(v) for v, k in re.findall(r"(\d+) (Str|Dex|Int)", req)}
    implicit = [text(x) for x in re.findall(r'<div class="implicitMod">(.*?)</div>', pop, re.S)]
    explicit = [text(x) for x in re.findall(r'<div class="explicitMod">(.*?)</div>', pop, re.S)]
    flavour = re.search(r'<div class="FlavourText">(.*?)</div>', pop, re.S)
    # The first card of a name is the item's own; a skill gem it grants has a BaseType card too (Briarpatch, Idle Hands).
    cards = {}
    for k, v in re.findall(r'<div class="name">(.*?)</div>\s*<div class="value">(.*?)</div>', body, re.S):
        cards.setdefault(text(k), text(v))
    return {"level": int(level.group(1)) if level else 1, "attributes": attrs, "implicit": implicit, "explicit": explicit,
            "flavour": text(flavour.group(1)) if flavour else None, "release": cards.get("Release Version"),
            "baseType": cards.get("BaseType"), "mods": cards_of(body), "wraps": cards_of(wraps), "corrupted": bool(re.search(r">Corrupted</span></div>", pop))}


def picks():
    """{stat id: the values the game picks one of when it makes the item}: for the stats that say 0 to 0 and name a passive (by its
    graph id) or a skill (by SkillGemsForUniqueStat's Index), and that table as {index: the gems' BaseItemTypes Ids}."""
    dat.fetch([passive_tree.GRAPH])
    tree = passive_tree.read_graph(open(dat.cached(passive_tree.GRAPH), "rb").read())[1]
    rows = [r for r in dat.table("PassiveSkills") if r["PassiveSkillGraphId"] in tree and r["Ascendancy"] is None]
    notables = sorted(r["PassiveSkillGraphId"] for r in rows if r["IsNotable"])
    keystones = sorted(r["PassiveSkillGraphId"] for r in rows if r["IsKeystone"])
    items = {r["_row"]: r["Id"] for r in dat.table("BaseItemTypes")}
    gems = {r["_row"]: items[r["BaseItemType"]] for r in dat.table("SkillGems")}
    skills = {r["Index"]: [gems[g] for g in r["SkillGems"]] for r in dat.table("SkillGemsForUniqueStat")}
    return {**{f"unique_jewel_grants_notable_hash_{i}": notables for i in (1, 2, 3)},
            "local_unique_jewel_disconnected_passives_can_be_allocated_around_keystone_hash": keystones,
            "unique_jewel_specific_skill_level_+_skill": sorted(skills)}, skills


def echo_page(output, mods, families, stats_of):
    """The 1.0 sword's own IterExsilium rows supply the ranges without a web page."""
    with output.with_name("item-types.json").open(encoding="utf-8") as source:
        blade = next((b for b in json.load(source) if b["id"].endswith("/FourTwoHandSwordUnique3")), None)
    if not blade:
        raise ValueError("Echo needs the 1.0 Primordial Blade in the staged item-types.json")
    req = blade["requirements"]
    cards = []
    # Feed the usual matcher in tooltip order. Some older unique rows share these rolls.
    # Keeping the same tie-breaking as the full import also preserves existing saves.
    for m in reversed(mods):
        if m["Id"].startswith("IterExsilium"):
            cards.append({"text": "", "generation": m["GenerationType"], "domain": m["Domain"],
                          "family": families[m["Families"][0]] if m["Families"] else "",
                          "stats": [(s.replace("_", " "), lo, hi) for s, lo, hi in stats_of(m)]})
    if len(cards) != 11:
        raise ValueError(f"Expected 11 Echo modifiers, found {len(cards)}. Check the client build.")
    return {"baseType": blade["name"], "level": blade["dropLevel"], "release": None,
            "attributes": {"Str": req["strength"], "Dex": req["dexterity"]}, "implicit": [], "explicit": [c["text"] for c in cards], "mods": cards, "wraps": []}


def echo_implicits(base, mods, bases):
    # The level-20 grant is a popup line without a mod card. Its dummy stat alone also
    # matches unrelated grants. Verify the relationship through ModGrantedSkills instead.
    gems = dat.table("SkillGems")
    grant = next((mods[g["Mod"]] for g in dat.table("ModGrantedSkills")
                  if g["Mod"] is not None and mods[g["Mod"]]["Id"] == "UniqueGrantsReflection1"
                  and g["Skill"] is not None and bases[gems[g["Skill"]]["BaseItemType"]]["Id"]
                  == "Metadata/Items/Gems/SkillGemReflection"), None)
    if not grant:
        raise ValueError("Missing UniqueGrantsReflection1 -> SkillGemReflection in the local tables")
    # Unique implicits replace all the base implicits in Poe2Uniques.Create and Restore.
    jewel = next((mods[i] for i in base["Implicit_Mods"] or [] if mods[i]["Id"] == "SwordImplicitBejewelledDummyStat1"), None)
    if not jewel:
        raise ValueError("Missing Bejewelled implicit on the Primordial Blade")
    return [(jewel, "Bejewelled"), (grant, "Grants Skill: Level 20 Reflection")]


# Lines of a unique's popup that are no modifier of it, and what makes them instead.
NOT_MODS = [
    (r"Has \(1-3\) Charm Slots$", "the belt base"), (r"Used when you ", "the charm base"), (r"local jewel effect base radius \[", "the jewel base"),
    (r"Adds .* to a Map$|Empowers the Map Boss of a Map$", "the tablet base"),
    (r"Grants Skill: (Parry|Raise Shield|Spear Throw)$", "the item's class"),
    (r"\[(Custom|Lich's) Desecrated (prefix|suffix)\]$", "Poe2Uniques.Desecrated"),
]


def web_augment_sockets(lines):
    """N of poe2db's "Has N Augment Sockets (Hidden)", 0 without the line. A web value (see the head of this file)."""
    return next((int(m.group(1)) for x in lines if (m := re.match(r"Has (\d+) Augment Sockets? \(Hidden\)$", x))), 0)


def untraced(p, granted_lines, inherent):
    """The popup's lines that no modifier card, granted skill, sum of cards or base explains: nothing may be dropped without a word."""
    def split(line):
        numbers = [float(x) for x in re.findall(r"(?<![\d)])-?\d+(?:\.\d+)?", line)]
        return re.sub(r"\d+(?:\.\d+)?", "#", line), numbers

    cards = [x for c in p["mods"] for x in c["text"].split("\n")]
    left = []
    for section in ("implicit", "explicit"):
        for line in p[section]:
            head = line.split("\n")[0]
            if line in granted_lines or any(x in cards for x in line.split("\n")):
                continue
            skill = re.match(r"Grants Skill: (?!Level \d)(.+)$", head)
            if skill and skill.group(1) in inherent:
                continue
            # The popup adds up equal lines: +(30-50) of a hybrid and +(30-50) alone show as +(60-100) (Dreamer's Benediction).
            shape, numbers = split(head)
            parts = [split(c)[1] for c in cards if split(c)[0] == shape]
            if len(parts) > 1 and numbers and [sum(n) for n in zip(*parts)] == numbers:
                continue
            if section == "implicit" and any(re.match(rule, head) for rule, _ in NOT_MODS) or re.match(NOT_MODS[-1][0], head):
                continue
            left.append(line)
    return left


# The art of a unique without a UniqueStashLayout row, by the file that has its name (ItemVisualIdentity Id).
ART = {"Goldshaper": "FourUniqueOneHandMace8"}


def client_columns(words, layout, stash_types, visuals, unique_gold):
    """What the client's tables say of a unique, by its name. The name a player reads is Words.Text2; Text is the one it was made
    with (Infernoclasp for Molten Tenet, renamed in 1.0), and eleven uniques differ."""
    by_name = {}
    for column in ("Text2", "Text"):
        for w in words:
            if w["Wordlist"] == 6:
                by_name.setdefault(w[column], w)
    by_word = {}
    for r in layout:
        if not r["IsAlternateArt"] and r["RenamedVersion"] is None:
            by_word.setdefault(r["WordsKey"], r)
    art = {v["Id"]: v["HASH16"] for v in visuals}

    def of(name):
        word = by_name.get(name)
        row = by_word.get(word["_row"]) if word else None
        visual = visuals[row["ItemVisualIdentityKey"]]["HASH16"] if row and row["ItemVisualIdentityKey"] is not None else art.get(ART.get(name))
        return {"word": word["HASH32"] if word else None, "visualIdentity": visual,
                "stash": stash_types[row["UniqueStashTypesKey"]]["Id"] if row and row["UniqueStashTypesKey"] is not None else None,
                "gold": unique_gold.get(word["_row"], 0) if word else 0, "legacy": row is None}
    return of


def rolls_again(name, entry, row, stat_ids):
    """What an update changed of a unique's modifier: its hash and stats as this client's Mods row has them. The line's text stays the page's."""
    if row is None:
        raise SystemExit(f"{name}: this client has no modifier {entry['id']}. Read its page again (without --refresh).")
    stats = [(stat_ids[row[f"Stat{i}"]], *row[f"Stat{i}Value"]) for i in range(1, 9) if row.get(f"Stat{i}") is not None]
    if row["HASH16"] == entry["hash"] and sorted(stats) == sorted((s["id"], s["min"], s["max"]) for s in entry["stats"]):
        return {}
    picks = {s["id"]: s for s in entry["stats"] if "pick" in s}
    print(f"{name}: {entry['id']} ({entry['text']!r}) is now {stats}", file=sys.stderr)
    return {"hash": row["HASH16"], "stats": [picks.get(s) or {"id": s, "min": lo, "max": hi} for s, lo, hi in stats]}


def refresh(path):
    """The client's columns and the rolls of an existing uniques.json written again, without the web."""
    client = client_columns(dat.table("Words"), dat.table("UniqueStashLayout"), dat.table("UniqueStashTypes"), dat.table("ItemVisualIdentity"),
                            {r["Name"]: r["Price"] for r in dat.table("UniqueGoldPrices")})
    mods, stat_ids = {m["Id"]: m for m in dat.table("Mods")}, [s["Id"] for s in dat.table("Stats")]
    rows = json.loads(Path(path).read_text(encoding="utf-8"))
    changed = []
    for r in rows:
        for m in r["mods"] + r.get("wraps", []):
            m.update(rolls_again(r["name"], m, mods.get(m["id"]), stat_ids))
        columns = client(r["name"])
        if not columns.pop("legacy"):
            r.pop("legacy", None)
        else:
            r["legacy"] = True
        if any(r.get(k) != v for k, v in columns.items()):
            changed.append(r["name"])
        r.update(columns)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("[\n" + ",\n".join(" " + json.dumps(r, ensure_ascii=False, separators=(",", ":")) for r in rows) + "\n]\n")
    print(f"{len(changed)} of {len(rows)} uniques changed: {', '.join(changed)}", file=sys.stderr)


def main(echo_only=None):
    if echo_only and echo_only.exists():
        raise SystemExit(f"Refusing to replace {echo_only} with a one-item catalog")
    bases = dat.table("BaseItemTypes")
    mods, stat_ids = dat.table("Mods"), [r["Id"] for r in dat.table("Stats")]
    families = [r["Id"] for r in dat.table("ModFamily")]
    words = dat.table("Words")
    layout = dat.table("UniqueStashLayout")
    stash_types = dat.table("UniqueStashTypes")
    visuals = dat.table("ItemVisualIdentity")
    # The gold a unique adds to its base's value (client 0x1426fb140: UniqueGoldPrices looked up by the item's name word,
    # its Price + the base's GoldBaseTypePrices cost; no row: the base alone). Its Name column is the Words row.
    unique_gold = {r["Name"]: r["Price"] for r in dat.table("UniqueGoldPrices")}

    # Bases by name: PoE2's own ("/Four" files) before PoE1's leftovers of the same name.
    by_name = {}
    for r in sorted(bases, key=lambda r: "/Four" not in r["Id"]):
        if r["Name"]:
            by_name.setdefault(r["Name"], r)
    client = client_columns(words, layout, stash_types, visuals, unique_gold)

    def stats_of(m):
        out = []
        for i in range(1, 9):
            k = m[f"Stat{i}"]
            if k is None:
                break
            lo, hi = m[f"Stat{i}Value"]
            out.append((stat_ids[k], min(lo, hi), max(lo, hi)))
        return out

    # Mods rows by (generation type, domain, stat ids with spaces, sorted): the poe2db card names stats so, in its own
    # order (Adds 10-14 to 16-20: maximum before minimum); the item data keeps the row's order (stats_of).
    def spaced(stat):
        return stat.replace("_", " ")

    index = {}
    for m in mods:
        st = stats_of(m)
        if st:
            # A stat whose range is 0 to 0 is one the game fills in when it makes the item (the passive a jewel grants) or none at
            # all: the card shows another number for it or leaves it out.
            for names in {tuple(sorted(spaced(s[0]) for s in st)), tuple(sorted(spaced(s[0]) for s in st if s[1:] != (0, 0)))} - {()}:
                index.setdefault((m["GenerationType"], m["Domain"], names), []).append((m, st))

    # A row with more stats than its card shows: the page leaves out those of value 0 and some without a text
    # (can_have_unlimited_pack_companions). Only within the card's family, and only when the rows left say the same.
    def hidden(card, want):
        left = []
        for (generation, domain, _), rows in index.items():
            if not want or (generation, domain) != (card["generation"], card["domain"]):
                continue
            for m, st in rows:
                ranges = {spaced(s): (lo, hi) for s, lo, hi in st}
                if card["family"] in {families[f] for f in m["Families"] or []} and all(ranges.get(s) == r for s, r in want.items()):
                    left.append((any(r != (0, 0) for s, r in ranges.items() if s not in want), not m["Id"].startswith("Unique"), m, st))
        if not left:
            return None
        best = min(x[:2] for x in left)
        left = [x for x in left if x[:2] == best]
        return (4, left[0][2], left[0][3]) if all(x[3] == left[0][3] for x in left) else None

    def match(card, prefer=()):
        key = (card["generation"], card["domain"], tuple(sorted(s[0] for s in card["stats"])))
        want = {name: (min(lo, hi), max(lo, hi)) for name, lo, hi in card["stats"]}
        found = []
        for m, st in index.get(key, []):
            ranges = {spaced(s): (lo, hi) for s, lo, hi in st}
            fams = {families[f] for f in m["Families"] or []}
            open_stats = {spaced(s) for s, lo, hi in st if (lo, hi) == (0, 0)}
            fits = {s: r for s, r in ranges.items() if s not in open_stats} == {s: r for s, r in want.items() if s not in open_stats}
            score = fits * 4 + (ranges == want) * 4 + (card["family"] in fams) * 2 + m["Id"].startswith("Unique") + (m["HASH16"] in prefer) * 2
            found.append((score, m, st))
        if not found:
            return hidden(card, want)
        found.sort(key=lambda x: -x[0])
        best = found[0]
        return best if best[0] >= 4 else hidden(card, want)  # the ranges must agree

    pick, skills = ({}, {}) if echo_only else picks()

    def stat_entry(s, lo, hi):
        if (lo, hi) != (0, 0) or s not in pick:
            return {"id": s, "min": lo, "max": hi}
        return {"id": s, "min": lo, "max": hi, "pick": pick[s], **({"gems": [skills[i] for i in pick[s]]} if s.endswith("_+_skill") else {})}

    hands = {m["HASH16"] for m in mods if m["Id"].startswith("HandWraps")}

    # The skill a unique's own modifier grants: such a card has no stats, and its line names the skill and its level. The Mods row
    # is the unique one that ModGrantedSkills ties to a gem of that name (HandWraps...: the form as Fists of Stone).
    gems, gem_effects = dat.table("SkillGems"), dat.table("GemEffects")
    effects, active = dat.table("GrantedEffects"), dat.table("ActiveSkills")

    def names_of(gem):
        skill = effects[gem_effects[gems[gem]["GemEffects"][0]]["GrantedEffect"]]["ActiveSkill"]
        return {active[skill]["DisplayedName"], bases[gems[gem]["BaseItemType"]]["Name"]}

    inherent = {r["BaseItemType"]: set().union(*map(names_of, r["SkillsGranted"])) for r in dat.table("ItemInherentSkills") if r["SkillsGranted"]}
    grants = {}
    for g in dat.table("ModGrantedSkills"):
        m = mods[g["Mod"]] if g["Mod"] is not None and g["Skill"] is not None else None
        if m and m["GenerationType"] == 3 and not m["Id"].startswith("HandWraps"):
            for shown in names_of(g["Skill"]):
                grants.setdefault(shown, []).append(m)

    def granted(p, have, own_skills):
        """The modifiers of the lines "Grants Skill: Level 14 Batwing Brume" that no card with stats gave, the lines without one, and
        those that a modifier (these or one of `have`) grants.
        The tooltip shows them above the separator, but they are no implicits: the base keeps its own (Belmund's Bane)."""
        rows, lost, known = [], [], set()
        for line in dict.fromkeys(p["implicit"] + p["explicit"]):
            hit = re.match(r"Grants Skill: (Level \d+ )?(.+)$", line.split("\n")[0])
            # Without a level it is the base's own, or a modifier's all the same (The Pandemonius; Penance's is the ammunition skill
            # "Load Graven Stakes").
            if not hit or not hit.group(1) and (hit.group(2) in own_skills or not (grants.get(hit.group(2)) or grants.get("Load " + hit.group(2)))):
                continue
            named = grants.get(hit.group(2)) or grants.get("Load " + hit.group(2), [])
            if any(m["Id"] in have for m in named):
                known.add(line)
                continue
            if len(named) != 1:
                lost.append(line)
                continue
            have.add(named[0]["Id"])
            known.add(line)
            rows.append({"id": named[0]["Id"], "hash": named[0]["HASH16"], "text": line,
                         "stats": [{"id": s, "min": lo, "max": hi} for s, lo, hi in stats_of(named[0])]})
        return rows, lost, known

    out, misses = [], 0
    entries = [("Echo of Kalandra", None, "Primordial Blade", "weapon")] if echo_only else unique_list()
    for name, path, base_name, section in entries:
        p = echo_page(echo_only, mods, families, stats_of) if echo_only else parse(page(path))
        base = by_name.get(p["baseType"] or base_name) or by_name.get(base_name)
        # Bases that share a name and differ in the skill they grant (the four Shrine Sceptres): the one whose skill the popup shows.
        shown_skills = {x[len("Grants Skill: "):] for x in p["implicit"] if x.startswith("Grants Skill: ")}
        if base and len(same := [b for b in bases if b["Name"] == base["Name"] and "/Four" in b["Id"]]) > 1:
            base = next((b for b in same if inherent.get(b["_row"], set()) & shown_skills), base)
        own_skills = inherent.get(base["_row"], set()) if base else set()
        columns = client(name)
        row = not columns["legacy"]
        echo = name == "Echo of Kalandra" and base and base["Id"].endswith("/FourTwoHandSwordUnique3")
        if echo_only and not (echo and row):
            raise ValueError("Missing Echo of Kalandra base, name or unique stash layout in this client")
        own = {mods[k]["HASH16"] for k in (base["Implicit_Mods"] if base else []) or []}
        entry_mods, unmatched = [], []
        first_line = lambda t: t.split("\n")[0]  # noqa: E731
        lines = [first_line(x) for x in p["implicit"]]
        shown = lines + [first_line(x) for x in p["explicit"]]
        seen_cards = {}
        for card in p["mods"]:
            first = first_line(card["text"])
            # The cards come in the tooltip's order: of a line shown above and below the separator the first card is the
            # implicit (Surefooted Sigil's Dexterity), and a card more often than its line is shown is the page's repeat.
            nth = seen_cards[first] = seen_cards.get(first, 0) + 1
            if nth > max(1, shown.count(first)):
                continue
            implicit = nth <= lines.count(first)
            # The base's own implicit, not a unique's row with the same stats and ranges.
            hit = match(card, own if implicit else ())
            if hit is None:
                unmatched.append(card["text"])
                continue
            _, m, st = hit
            if (m["HASH16"] in own and (implicit or echo or not lines)) or (echo and any(s[0] == "dummy_stat_display_nothing" for s in st)):
                continue
            # A line the popup shows among the implicits (above the separator) is one of the unique's own implicits.
            entry_mods.append({"id": m["Id"], "hash": m["HASH16"], "text": card["text"], **({"implicit": True} if implicit else {}),
                               "stats": [stat_entry(s, lo, hi) for s, lo, hi in st]})
        if echo_only and (unmatched or len(entry_mods) != 11):
            raise ValueError("Could not match all eleven Echo modifiers")
        if echo:
            for m, label in echo_implicits(base, mods, bases):
                entry_mods.append({"id": m["Id"], "hash": m["HASH16"], "text": label, "implicit": True,
                                   "stats": [{"id": s, "min": lo, "max": hi} for s, lo, hi in stats_of(m)]})
        # The form as Fists of Stone: a HandWraps... row each, but for the few lines it keeps and those of the base Fists of Stone.
        wraps, lost = [], []
        for card in p["wraps"]:
            hit = match(card, hands) if card["stats"] else None
            if hit is None or card["generation"] is None:
                lost += [card["text"]] if card["stats"] else []
            elif not any(w["hash"] == hit[1]["HASH16"] for w in wraps):
                wraps.append({"id": hit[1]["Id"], "hash": hit[1]["HASH16"], "text": card["text"],
                              "stats": [{"id": s, "min": lo, "max": hi} for s, lo, hi in hit[2]]})
        if lost:
            print(f"{name} as Fists of Stone: no mod for {lost}", file=sys.stderr)
        if not echo:   # its Reflection is among echo_implicits
            rows, lost, known = granted(p, {m["id"] for m in entry_mods}, own_skills)
            entry_mods, unmatched = rows + entry_mods, unmatched + lost
            missing = untraced(p, known | set(lost), own_skills)
            for line in missing:
                print(f"{name}: no modifier for the line {line!r}", file=sys.stderr)
            unmatched = unmatched + missing
        misses += len(unmatched)
        out.append({"name": name, "word": columns["word"], "base": base["Id"] if base else None,
                    "baseName": p["baseType"] or base_name, "visualIdentity": columns["visualIdentity"],
                    "stash": columns["stash"],
                    "level": p["level"], "gold": columns["gold"], "attributes": p["attributes"], "section": section, "release": p["release"],
                    **({"legacy": True} if not row else {}), **({"corrupted": True} if p.get("corrupted") else {}), "mods": entry_mods,
                    **({"unmatched": unmatched} if unmatched else {}),
                    **({"webAugmentSockets": n} if (n := web_augment_sockets(unmatched)) else {}), **({"wraps": wraps} if wraps else {})})
    output = echo_only or OUT
    sources = {} if echo_only else kept_sources(OUT)
    for u in out:
        if u["name"] in sources:
            u["source"] = sources.pop(u["name"])
    if sources:
        print(f"sources of uniques no longer listed, dropped: {', '.join(sorted(sources))}", file=sys.stderr)
    with open(output, "x" if echo_only else "w", encoding="utf-8") as f:
        f.write("[\n" + ",\n".join(" " + json.dumps(r, ensure_ascii=False, separators=(",", ":")) for r in out) + "\n]\n")
    print(f"{len(out)} uniques ({sum(1 for u in out if u['base'] is None)} without a base, "
          f"{sum(1 for u in out if u['word'] is None)} without a name word, {misses} mod lines unmatched) -> {output}", file=sys.stderr)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--offline", action="store_true", help="Use only cached poe2db pages")
    parser.add_argument("--echo-only", type=Path, metavar="NEW_FILE", help="Generate only Echo from local tables")
    parser.add_argument("--refresh", type=Path, metavar="FILE", help="Write only the client's columns of an existing uniques.json again")
    args = parser.parse_args()
    OFFLINE = args.offline
    refresh(args.refresh) if args.refresh else main(args.echo_only)
