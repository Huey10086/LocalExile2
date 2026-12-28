"""Writes Agents/docs/poe2-gear-stats.md: every stat a mod, a unique, a rune or an implicit can put on worn gear and how
far it is confirmed.

    python scripts/re/poe2/gear_stat_coverage.py [--out PATH] [--ref GIT_REF ...] [--show-read] [--level N]

The marks of a stat (it can be both server and client):
- "server": the Core suite measures it. Either a case of player-stat-cases.tsv or item-stat-cases*.tsv (all in
  tests/GameServer.Core.Tests/Data) names it, or a "server" line of item-stat-marks*.tsv names the test that does;
- "client": a "client" line of item-stat-marks*.tsv says where its sight in the real client is written down;
- "text": shows a text and does nothing (TEXT_ONLY). A stat with display in its name is not text for that: "Trigger Lightning Bolt
  Skill on Critical Hit" is one, so all others count as open until a test measures what they say;
- "not obtainable": not measured, and no player can have an item with it (not_obtainable below says which carriers count so);
- "open": neither. The reason is its "open" line in item-stat-marks*.tsv, else whether the source names it.
Two teams can work at once: each writes its own item-stat-cases-<team>.tsv and item-stat-marks-<team>.tsv, and the page is
only ever written by this script (after a merge conflict in it: run the script again).
A line of a marks file: stat (a regular expression for the whole name between slashes, or the name), mark, proof or reason,
  and if the rule behind the proof is inferred, what is not proven about it.

Inputs: data/poe2/mods.json, uniques.json, unique-jewels.json (pools of single uniques) and item-types.json (implicits, socketables), the client's English stat
descriptions (stat_descriptions.py) and the server's source: the working tree and, with --ref, a branch's too.

A stat counts as read (which proves nothing about what it does) when a C# string of src/GameServer.Core names it: whole, or put together by an interpolated string
($"base_{name}_damage_resistance_%" is any word in the hole). A name used only for monsters, crafting or as a key (NOT_PLAYER) does
not count. So "read" can still be wrong where code names a stat without applying it; "not read" is what the list is for.
--show-read prints the read ones with their files, to check that by hand.
--level N writes nothing: it prints the unread ones that normal, magic and rare items up to item level N can have, the likeliest
first. The number is the chance that one prefix or suffix rolled by weight (Poe2ModTable.Candidates' rules) carries the stat,
averaged over an item class's bases and summed over the classes; a stat only implicits have shows 0 and their bases.
"""
import argparse
import collections
import glob
import json
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import stat_descriptions  # noqa: E402

# Files whose stat names are a monster's, a boss's or the crafting's, or a table of client keys: no reader of a worn item's stat.
NOT_PLAYER = re.compile(r"Monster|Boss|Crafting|Uniques\.cs|ModTable|SkillStatKeys")
STRING = re.compile(r'(\$?)"((?:[^"\\\n]|\\.)*)"')
# The themes of the unread stats, for an overview: the first that matches counts.
THEMES = [("minions, companions, totems", r"minion|companion|totem|skeleton|zombie|spectre|offering"),
          ("allies in the presence, auras, banners", r"allies|presence|aura|banner"),
          ("levels of gems", r"gem_level|gem_quality"), ("stun and ailment thresholds, ailments on the player", r"threshold|self_|on_you|stun"),
          ("curses and marks", r"curse|mark_"), ("runic ward, deflection, block, parry", r"ward|deflect|block|parr"),
          ("rarity and gold found", r"found|gold_"), ("on kill, on hit, recoup, leech", r"on_enemy_death|per_target|on_kill|on_hit|goes_to|leech|recoup"),
          ("rage, glory, combo, charges, infusions, remnants", r"rage|glory|combo|charge|infusion|remnant"),
          ("grenades, traps, crossbows, warcries, slams, projectiles", r"grenade|trap|bolt|warcry|slam|projectile|crossbow|arrow"),
          ("flasks and charms", r"flask|charm"), ("jewels' passives in radius", r"jewel|radius|passive")]
GEM_LEVEL_TAGS = re.compile(r"LevelTags\w* = new\([^)]*\)\s*\{(.*?)\};", re.S)
HOLE = re.compile(r"\\\{[^}]*\\\}")


def sources(refs):
    core = "src/GameServer.Core"
    for root, _, files in os.walk(os.path.join(REPO, core)):
        if os.sep + "obj" in root or os.sep + "bin" in root:
            continue
        for f in files:
            if f.endswith(".cs"):
                yield f, open(os.path.join(root, f), encoding="utf-8", errors="replace").read()
    for ref in refs:
        names = subprocess.run(["git", "ls-tree", "-r", "--name-only", ref, core], cwd=REPO, capture_output=True, text=True, check=True).stdout
        for path in names.split("\n"):
            if path.endswith(".cs"):
                blob = subprocess.run(["git", "show", f"{ref}:{path}"], cwd=REPO, capture_output=True, check=True).stdout
                yield os.path.basename(path), blob.decode("utf-8", "replace")


def readers(refs):
    exact, patterns = collections.defaultdict(set), collections.defaultdict(set)
    for name, text in sources(refs):
        if NOT_PLAYER.search(name):
            continue
        text = re.sub(r"(?m)^\s*//.*$", "", text)
        for dollar, s in STRING.findall(text):
            if not dollar or "{" not in s:
                exact[s].add(name)
                continue
            rx = HOLE.sub("(?:(?:endurance|frenzy|power)_charge|main_hand|off_hand|critical_strike|[a-z]+)", re.escape(s))
            # A pattern has to have a stat's own words outside its holes.
            if len(re.findall(r"[a-z]{3,}", re.sub(r"\{[^}]*\}", " ", s))) >= 1 and "_" in s and " " not in s and "/" not in s:
                patterns[re.compile("^" + rx + "$")].add(name)
        # Poe2SkillKinds.GemLevelsAdded splits "<tags>_skill_gem_level_+" at its words instead of naming the stats.
        if tags := GEM_LEVEL_TAGS.search(text):
            word = "(?:" + "|".join(["all", "elemental", *re.findall(r'\["([a-z]+)"\]', tags.group(1))]) + ")"
            patterns[re.compile(rf"^{word}(?:_{word})*_skill_gem_level_\+$")].add(name)
    return exact, patterns


def carriers(maps=False):
    """stat -> source -> the ids of what carries it."""
    load = lambda f: json.load(open(os.path.join(REPO, "data", "poe2", f), encoding="utf-8-sig"))  # noqa: E731
    out = collections.defaultdict(lambda: collections.defaultdict(set))
    for m in load("mods.json"):
        for s in m["stats"]:
            out[s[0]]["mod"].add(m["id"])
    uniques = load("uniques.json")
    for u in uniques if isinstance(uniques, list) else uniques["uniques"]:
        for m in u["mods"]:
            for s in m["stats"]:
                out[s["id"]]["unique"].add(m["id"])
    # What uniques.json cannot name: the modifiers that a unique rolls from a pool of its own, or hatches into (unique_jewels.py).
    pools = load("unique-jewels.json")
    for pool in [*(g for groups in pools["rolls"].values() for g in groups), *pools["hatches"].values()]:
        for m in pool["mods"]:
            for s in m["stats"]:
                out[s["id"]]["unique"].add(m["id"])
    types = load("item-types.json")
    for t in types if isinstance(types, list) else types["types"]:
        for m in t.get("implicits") or []:
            for s in m["stats"]:
                out[s["id"]]["implicit"].add(m["id"])
        for e in (t.get("socketable") or {}).get("effects", []):
            for s in e["stats"]:
                out[s["id"]]["rune"].add(t["id"])
    # A unique tablet's or waystone's stats are the map's; only unique_lines.py lists them.
    return {stat: by for stat, by in out.items() if maps or not stat.startswith("map_")}


def not_obtainable():
    """stat -> why no player can have an item with it, for the stats all of whose carriers are out of the game: a unique the client
    has no name for (uniques.py: no Words row; an older or removed one), or a base of a weapon class 1.0 does not use
    (Poe2Items.UnreleasedClasses), its implicits and the mods that spawn on such bases alone. A unique's "legacy" is not enough: relics and
    tablets are in no unique collection at all, and Caged Mammoth has a name and a price."""
    load = lambda f: json.load(open(os.path.join(REPO, "data", "poe2", f), encoding="utf-8-sig"))  # noqa: E731
    source = open(os.path.join(REPO, "src", "GameServer.Core", "World", "Poe2Items.cs"), encoding="utf-8-sig").read()
    unreleased = set(re.findall(r'"([^"]+)"', re.search(r"UnreleasedClasses = [^{]*\{(.*?)\}", source, re.S).group(1)))
    types = load("item-types.json")
    types = types if isinstance(types, list) else types["types"]
    tagged = collections.defaultdict(set)
    for t in types:
        for tag in t["tags"]:
            tagged[tag].add(t.get("className"))
    can, cannot = set(), collections.defaultdict(set)
    for t in types:
        out = t.get("className") in unreleased
        for m in t.get("implicits") or []:
            for s in m["stats"]:
                cannot[s["id"]].add(f"only on the class {t['className']}, which 1.0 does not use") if out else can.add(s["id"])
        for e in (t.get("socketable") or {}).get("effects", []):
            can.update(s["id"] for s in e["stats"])
    for m in load("mods.json"):
        on = set().union(*(tagged[w[0]] for w in m["spawnWeights"] if w[1]))
        for s in m["stats"]:
            cannot[s[0]].add(f"only on the class {', '.join(sorted(on))}, which 1.0 does not use") if on and on <= unreleased else can.add(s[0])
    uniques = load("uniques.json")
    for u in uniques if isinstance(uniques, list) else uniques["uniques"]:
        for m in u["mods"]:
            for s in m["stats"]:
                cannot[s["id"]].add(f"only on {u['name']}, which this client has no name for") if u["word"] is None else can.add(s["id"])
    return {s: "; ".join(sorted(why)) for s, why in cannot.items() if s not in can}


DATA = os.path.join(REPO, "tests", "GameServer.Core.Tests", "Data")


# They have no text, or one that only names what other stats of the same item do.
TEXT_ONLY = {"dummy_stat_display_nothing", "dummy_display_stat_bejewelled_base", "local_jewel_display_radius_change",
             "display_additional_socketable_mods_for_idols", "local_display_facebreaker_damage_imitation_weapon",
             "local_display_grants_level_X_molten_shower"}


def lines(pattern):
    for path in sorted(glob.glob(os.path.join(DATA, pattern))):
        for line in open(path, encoding="utf-8"):
            if line.strip() and not line.startswith("#"):
                yield os.path.basename(path), line.rstrip("\r\n").split("\t")


def confirmed(found):
    """stat -> what measures it, stat -> where it was seen in the client, stat -> why it is open. Stops at a line that is wrong."""
    server, client, reasons = (collections.defaultdict(list) for _ in range(3))
    for pattern in ("player-stat-cases.tsv", "item-stat-cases*.tsv"):
        for path, (stat, _, probe, scene, without, _) in lines(pattern):
            if stat in found:
                what = probe + ("" if scene == "plain" and without == "-" else f" ({scene})")
                if what not in server[stat]:
                    server[stat].append(what)
            elif path != "player-stat-cases.tsv":
                sys.exit(f"{path}: no item carries {stat}")
    tests = collections.defaultdict(str)   # by the class, whose parts can be in several files, and by the file
    for root, _, files in os.walk(os.path.join(REPO, "tests")):
        if not re.search(r"[\\/](obj|bin)([\\/]|$)", root):
            for f in files:
                if f.endswith(".cs"):
                    text = open(os.path.join(root, f), encoding="utf-8", errors="replace").read()
                    for name in {f[:-3], *re.findall(r"\bclass (\w+)", text)}:
                        tests[name] += text
    for path, (stat, mark, proof, *inferred) in lines("item-stat-marks*.tsv"):
        rx = re.compile(stat[1:-1] if stat.startswith("/") else re.escape(stat))
        names = [s for s in found if rx.fullmatch(s)]
        if not names and stat.startswith("map_"):
            continue
        if not names:
            sys.exit(f"{path}: no item carries {stat}")
        if mark == "server":
            name, _, method = proof.partition(".")
            if not re.search(rf"\bvoid {re.escape(method)}\(|\bTask {re.escape(method)}\(", tests.get(name, "")):
                sys.exit(f"{path}: there is no test {proof}")
        for s in names:
            {"server": server, "client": client, "open": reasons}[mark][s].append(proof + "".join(f" (inferred: {note})" for note in inferred))
    return server, client, reasons


def reachable(level):
    """stat -> item class -> the mean chance per rolled affix, and stat -> item class -> bases with it as an implicit."""
    load = lambda f: json.load(open(os.path.join(REPO, "data", "poe2", f), encoding="utf-8-sig"))  # noqa: E731
    types = load("item-types.json")
    classes = collections.defaultdict(list)
    affixes = [m for m in load("mods.json") if m["source"] == "regular" and m["kind"] in ("prefix", "suffix") and m["level"] <= level]
    for t in types if isinstance(types, list) else types["types"]:
        tags = set(t.get("tags") or ["default"])
        if "not_for_sale" in tags or t["dropLevel"] > level or "/QuestItems/" in t["id"] or t.get("className") == "HiddenItem":
            continue
        domain = 2 if "flask" in tags else 11 if "jewel" in tags else 1
        chance = collections.Counter()
        for kind in ("prefix", "suffix"):
            weights = [(m, next((w[1] for w in m["spawnWeights"] if w[0] in tags), 0)) for m in affixes if m["kind"] == kind and m["domain"] == domain]
            total = sum(w for _, w in weights)
            for m, w in weights:
                for s in m["stats"] if w else ():
                    chance[s[0]] += w / total
        implicit = {s["id"] for m in t.get("implicits") or [] for s in m["stats"]}
        if chance or implicit:
            classes[t.get("className")].append((chance, implicit))
    rolled, implicits = collections.defaultdict(dict), collections.defaultdict(collections.Counter)
    for name, bases in classes.items():
        for chance, implicit in bases:
            for s, p in chance.items():
                rolled[s][name] = rolled[s].get(name, 0) + p / len(bases)
            for s in implicit:
                implicits[s][name] += 1
    return rolled, implicits


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=os.path.join(REPO, "Agents", "docs", "poe2-gear-stats.md"))
    ap.add_argument("--ref", action="append", default=[])
    ap.add_argument("--show-read", action="store_true")
    ap.add_argument("--level", type=int)
    args = ap.parse_args()
    exact, patterns = readers(args.ref)
    found = carriers()

    def where(stat):
        files = set(exact.get(stat, ()))
        for rx, names in patterns.items():
            if rx.match(stat):
                files |= names
        return files

    kinds = ("mod", "unique", "rune", "implicit")
    rows = []
    for stat, by in found.items():
        rows.append((sum(len(by[k]) for k in kinds), stat, [len(by[k]) for k in kinds], where(stat)))
    rows.sort(key=lambda r: (-r[0], r[1]))
    if args.show_read:
        for n, stat, _, files in rows:
            if files:
                print(n, stat, ", ".join(sorted(files)))
        return
    desc = stat_descriptions.descriptions()
    if args.level:
        rolled, implicits = reachable(args.level)
        stats = set(rolled) | set(implicits)
        left = [s for s in stats if not where(s) and s not in TEXT_ONLY]
        chance = lambda s: sum(rolled.get(s, {}).values())  # noqa: E731
        print(f"{len(stats)} stats up to level {args.level}, {len(left)} not read: {100 * sum(map(chance, left)) / sum(map(chance, stats)):.2f} % of the rolls")
        for s in sorted(left, key=lambda s: (-chance(s), -sum(implicits.get(s, {}).values()), s)):
            by = sorted(rolled.get(s, {}).items(), key=lambda c: -c[1])[:4]
            print(f"{chance(s):.3f} {s} | {stat_descriptions.english(s, desc)[:80]!r} | " + ", ".join(f"{c} {p:.3f}" for c, p in by)
                  + (f" | implicit: {dict(implicits[s])}" if s in implicits else ""))
        return
    server, client, reasons = confirmed(found)
    out_of_game = not_obtainable()

    def mark(stat):
        return ("server" if stat in server else "client" if stat in client else "text" if stat in TEXT_ONLY
                else "not obtainable" if stat in out_of_game else "open")

    def what(stat, files):
        if stat in server:
            return "; ".join(server[stat])
        if mark(stat) == "not obtainable":
            return out_of_game[stat]
        if stat in reasons:
            return "; ".join(reasons[stat])
        return "" if stat in client or stat in TEXT_ONLY else f"named in {', '.join(sorted(files))}, not measured" if files else "nothing reads it"

    unread = [r for r in rows if mark(r[1]) == "open" and not r[3]]
    w = ["# PoE2 gear: every stat an item can carry and what confirms it (generated)", "",
         "Generated by `python scripts/re/poe2/gear_stat_coverage.py" + "".join(f" --ref {r}" for r in args.ref) + "` from "
         "`data/poe2/mods.json`, `uniques.json`, `item-types.json`, the client's English stat descriptions, the case and mark "
         "files in `tests/GameServer.Core.Tests/Data` and the server's source. Do not edit by hand; the script's head says how "
         "to add a stat.", "",
         "**server**: the Core suite measures that the stat does what its text says, by that amount. **client**: seen or traced in "
         "the real client. **text**: text only. **not obtainable**: not measured, and no player can have an item with it, by the data. **open**: neither, with the reason; a name in the source is not a proof. That a "
         "worn item hands its stats on, and taken off no longer does, is measured for all of them by `ItemStatCarriersPoe2Tests`. "
         "A stat several kinds of item have counts in each kind's column.", "",
         "| Mark | Stats | Carriers | On mods | On uniques | On runes | On implicits |", "|---|---|---|---|---|---|---|"]
    for name, test in [(m, lambda s, m=m: mark(s) == m) for m in ("server", "text", "not obtainable", "open")] + [("client", lambda s: s in client), ("all", lambda s: True)]:
        rs = [r for r in rows if test(r[1])]
        w.append(f"| {name} | {len(rs)} | {sum(r[0] for r in rs)} | " + " | ".join(str(sum(bool(r[2][k]) for r in rs)) for k in range(4)) + " |")
    w += ["", f"Of the open ones, the source names {sum(1 for r in rows if mark(r[1]) == 'open' and r[3])} without a measurement and nothing reads "
          f"{len(unread)}. Those by theme, by the words in their names:", "", "| Theme | Stats | Carriers | Most carried |", "|---|---|---|---|"]
    themes = collections.defaultdict(list)
    for r in unread:
        themes[next((name for name, rx in THEMES if re.search(rx, r[1])), "everything else")].append(r)
    for name, rs in sorted(themes.items(), key=lambda t: -sum(r[0] for r in t[1])):
        w.append(f"| {name} | {len(rs)} | {sum(r[0] for r in rs)} | " + ", ".join(f"`{r[1]}` {r[0]}" for r in rs[:3]) + " |")
    uniques = json.load(open(os.path.join(REPO, "data", "poe2", "uniques.json"), encoding="utf-8-sig"))
    lacking = []
    for u in uniques if isinstance(uniques, list) else uniques["uniques"]:
        stats = {s["id"] for m in u["mods"] for s in m["stats"] if not s["id"].startswith("map_")}
        if stats:
            lacking.append((u["level"], u["name"], u["baseName"], len(stats), sorted(s for s in stats if mark(s) == "open")))
    lacking.sort()
    w += ["", f"## Uniques, by level: {sum(not u[4] for u in lacking)} of {len(lacking)} have no open stat of their own", "",
          "A base's implicit is not counted here. Left out below: the finished ones.", "",
          "| Level | Unique | Base | Stats | Open | Which |", "|---|---|---|---|---|---|"]
    w += [f"| {level} | {name} | {base} | {n} | {len(left)} | " + ", ".join(f"`{s}`" for s in left) + " |" for level, name, base, n, left in lacking if left]
    w += ["", "## Every stat", "", "| Stat | Mark | Client | Measured, or the reason | All | Mods | Uniques | Runes | Implicits | Text |", "|---|---|---|---|---|---|---|---|---|---|"]
    for n, stat, counts, files in rows:
        text = stat_descriptions.english(stat, desc).replace("|", "/").replace("\n", " / ")
        w.append(f"| `{stat}` | {mark(stat)} | {'; '.join(client.get(stat, []))} | {what(stat, files)} | {n} | " + " | ".join(str(c) if c else "" for c in counts)
                 + f" | {text[:107] + '...' if len(text) > 110 else text} |")
    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(w) + "\n")
    print(f"{len(rows)} stats: {dict(collections.Counter(mark(r[1]) for r in rows))}, {len(unread)} not read -> {args.out}")


if __name__ == "__main__":
    main()
