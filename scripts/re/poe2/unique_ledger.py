r"""Writes Agents/docs/poe2-uniques-weapons.md: every unique weapon and off-hand item, line by line, and how far each works.

    python scripts/re/poe2/unique_ledger.py [--out PATH] [--open]

One table by unique, unlike poe2-gear-stats.md, which goes by stat; the marks of the stats are that script's (its
item-stat-cases*.tsv and item-stat-marks*.tsv), so a line is written once and counts in both pages:
- "server": the Core suite measures every stat of the line, by the amount the text says;
- "text": the line only describes (display_*, dummy_*) and changes nothing by itself;
- "look": a colour or another model that only the client draws for the item; the server has nothing to do, and only the game can
  show it (the list for the lab);
- "skill": the line, or the base, grants a skill that no test has used through the worn item (unique-skill-tests.tsv has those
  that one has); the column says when the server refuses it;
- "open": at least one of its stats is not measured. The column says whether the server's source names it at all.
A unique "grants an untested skill" when one of its lines is "skill", whatever the others are; it is complete when none of its lines, its
base's implicits and skill included, is open; in part when at least one line that is its own is measured; else open. One without a name in this client's Words cannot be made ("not in this client"). --open prints the open lines, lowest level first, and writes nothing.
"""
import argparse
import json
import os
import re

import gear_stat_coverage as gear

CLASSES = {"weapons": ["Dagger", "Wand", "One Hand Sword", "One Hand Mace", "Spear", "Two Hand Sword", "Two Hand Mace", "Staff",
                       "Warstaff", "Bow", "Crossbow", "Talisman"],
           "off-hand items": ["Quiver", "TowerShield", "CrestShield", "Buckler", "Targe", "Focus", "Sceptre"]}
# The skills that a base gives by an implicit without stats, which the data give no text for: (text, mark, proof or reason).
IMPLICIT_SKILLS = {
    "SpearImplicitDisplaySpearThrow1": ("Grants Skill: Spear Throw", "server", "SpearThrowPoe2Tests.It_hits_a_monster_far_out_of_the_stabs_reach_once_with_the_spears_damage"),
    "BucklerImplicitDisplayParry1": ("Grants Skill: Parry", "server", "SkillsEastAct1Poe2Tests.Parry_blocks_a_blow_strikes_back_and_leaves_the_monster_Parried"),
    "SwordImplicitDisplayOffHandParry1": ("Grants Skill: Parry (in the off hand)", "server",
                                         "UniqueWeaponOthersPoe2Tests.A_sword_in_the_off_hand_parries_with_its_own_damage"),
    "ShieldImplicitDisplayRaiseShield1": ("Grants Skill: Raise Shield", "server",
                                          "UniqueGrantedSkillsPoe2Tests.A_raised_unique_shield_blocks_what_strikes_from_the_front"),
}
TEXT_ONLY = re.compile(r"^(display|dummy)_|_display(_|$)")
# What only the client draws or handles for the item it has got: a colour, another model of a skill. rathpith_surge has no text, and
# no function of the client names it.
LOOK = re.compile(r"art_variation|_glows?_|^visual_|_epk$|_are_blue$|^play_.*_effects_|^local_sheath_displays|^enable_grand_design_clip_handling$|^rathpith_surge$")

# A unique without a name in this client's Words (Splinter of Lorrata): an item of it cannot be made, so it is neither done nor open.
ABSENT = "not in this client"


def load(name):
    data = json.load(open(os.path.join(gear.REPO, "data", "poe2", name), encoding="utf-8-sig"))
    return data if isinstance(data, list) else next(iter(data.values()))


# What a unique has besides the mods of uniques.json, and is not there yet: (text, reason).
MISSING = {
    "The Unborn Lich": ("A desecrated prefix of its own that grants a skill: His Grave Command", "Grave Command has no server code, so this "
                        "one of its eleven never rolls; the other ten do"),
}
# The granted skills that no test has shown to do all they say, and why. The first two groups are refused: the item grants nothing.
# ModSkillsPoe2Tests.Every_skill_a_unique_weapon_grants_plays_or_is_named_here keeps their list.
UNPLAYED = {e + "Player": why for effects, why in (
    ("AzmerianSwarm BloodHarvestReservation CrossbowRequiemAmmo GravenStakesAmmo HarbingerOfMadness KineticOverload LightlessStalker"
     " MetaCastLightningSpellOnHit NightfallSoaringMidnight SanguineRevelry StarbornOnslaught SummonSpiritOfNgamahu"
     " TheStarsAnswer", "needs rules of its own: refused with a log line"),
    ("BatwingBrume FangsOfAgnarDivide PerfectDraw ShatteringSpite SiegeOfSands TasaliosCharge TearThroughReality",
     "needs rules of its own beyond its hits, which GrantedSkillsPoe2Tests measures: refused until Game_POE2_UNTRIED opens it"),
    ("RighteousDescent", "built (UniqueGrantedSkillsPoe2Tests uses it through the spear), but no client has been sent it: refused until Game_POE2_UNTRIED opens it"),
    ("BloodSacrifice", "built (BloodSacrificePoe2Tests), but no client has been sent it: refused until Game_POE2_UNTRIED opens it"),
    ("InfernalStep MoltenCrash Stormhunt", "needs rules of its own beyond its hits, which GrantedSkillsPoe2Tests measures"),
    ("MirrorOfRefraction", "needs rules of its own: the use is answered and does nothing"),
    ("Unleash", "built, but no client has been sent it: refused until Game_POE2_UNTRIED opens it"),
) for e in effects.split()}
UNTESTED = "grants an untested skill"
STATES = ("complete", "in part", UNTESTED, "open", ABSENT)


def skill_tests():
    """effect -> the test that uses it through a worn item (unique-skill-tests.tsv: effect, test)."""
    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "unique-skill-tests.tsv"), encoding="utf-8") as f:
        return dict(line.rstrip("\n").split("\t")[:2] for line in f if line.strip() and not line.startswith("#"))


def withheld():
    """The stats whose triggered skill is off until a client has shown it: those of the server's ItemSkills whose effect is in
    ItemSkillsUnseen and not in ReadAgainstTheClient. A name in the lists is a text or a constant of any file of the session."""
    folder = os.path.join(gear.REPO, "src", "GameServer.Core", "Protocol", "Instance")
    files = {n: open(os.path.join(folder, n), encoding="utf-8-sig").read() for n in os.listdir(folder) if n.startswith("InstanceSessionPoe2")}
    consts = dict(re.findall(r'(?:const string |, |^\s+)(\w+) = "([^"]*)"(?=[,;])', "\n".join(files.values()), re.M))

    def names(code):
        code = re.sub(r"//.*", "", code)
        return [text if quoted else consts[name] for quoted, text, name in re.findall(r'(")([^"]*)"|\b(\w+)\b', code) if quoted or name in consts]

    untried = files["InstanceSessionPoe2.Untried.cs"]
    unseen = set(names(re.search(r"ItemSkillsUnseen = \[(.*?)\];", untried, re.S)[1]))
    opened = set(names(re.search(r"ReadAgainstTheClient =\s*\[(.*?)\n    \];", untried, re.S)[1]))
    table = re.search(r"\bAll =\s*\[(.*?)\n        \];", files["InstanceSessionPoe2.UniqueWeaponTriggers.cs"], re.S)[1]
    entries = re.findall(r"^\s*(\(.*?\)),", table, re.M)
    pairs = [names(e) for e in entries]
    if not pairs or any(len(p) != 2 for p in pairs):
        raise SystemExit(f"a triggered skill of InstanceSessionPoe2.UniqueWeaponTriggers.cs is not read: {[e for e, p in zip(entries, pairs) if len(p) != 2]}")
    return {stat for stat, effect in pairs if stat and effect in unseen - opened}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default=os.path.join(gear.REPO, "Agents", "docs", "poe2-uniques-weapons.md"))
    ap.add_argument("--open", action="store_true")
    args = ap.parse_args()
    found = gear.carriers()
    exact, patterns = gear.readers([])
    server, _, reasons = gear.confirmed(found)
    desc = gear.stat_descriptions.descriptions()
    types = {t["id"]: t for t in load("item-types.json")}
    kind = {c: k for k, cs in CLASSES.items() for c in cs}

    def named(stat):
        return sorted(set(exact.get(stat, ())) | {n for rx, names in patterns.items() if rx.match(stat) for n in names})

    def mark(stat):
        return "server" if stat in server else "text" if TEXT_ONLY.search(stat) else "look" if LOOK.search(stat) else "open"

    def proof(stat):
        if stat in server:
            return "; ".join(server[stat])
        if stat in reasons:
            return "; ".join(reasons[stat])
        if mark(stat) == "text":
            return ""
        if mark(stat) == "look":
            return "the client's own look, not seen in the game yet"
        return f"named in {', '.join(named(stat))}, not measured" if named(stat) else "nothing reads it"

    off = withheld()
    granted = {m["id"]: m["effect"] for m in load("mod-skills.json")}
    tested, names = skill_tests(), {g["effect"]["id"]: g["name"] for g in load("gems.json")}

    def skill(effect):     # (mark, proof or reason) of a granted skill
        return ("server", tested[effect]) if effect in tested else ("skill", UNPLAYED.get(effect, "not used through the worn item by any test"))

    items = []
    for u in load("uniques.json"):
        base = types.get(u["base"], {})
        if base.get("className") not in kind:
            continue
        lines = [("implicit", m.get("text") or " / ".join(gear.stat_descriptions.english(s["id"], desc) for s in m["stats"]), m["stats"])
                 for m in base.get("implicits") or [] if m["stats"]]
        lines += [("", m["text"] or " / ".join(gear.stat_descriptions.english(s["id"], desc) for s in m["stats"]), m["stats"], granted.get(m["id"]))
                  for m in u["mods"]]
        bare = [m["id"] for m in base.get("implicits") or [] if not m["stats"]]
        rows = [("implicit", IMPLICIT_SKILLS[i][0], [], *IMPLICIT_SKILLS[i][1:]) for i in bare]   # an unknown one stops the script
        if base.get("grants"):
            effect = base["grants"]["id"]
            rows.append(("implicit", f"Grants Skill: {names.get(effect, effect)}", [], *skill(effect)))
        for origin, text, stats, *effect in lines:
            marks = [mark(s["id"]) for s in stats]
            worst = "open" if "open" in marks else "server" if "server" in marks else "look" if "look" in marks else "text"
            rows.append((origin, text.replace("|", "/").replace("\n", " / "), [s["id"] for s in stats], worst))
            if any(effect) and "skill" not in text.lower():     # uniques.py gave the line of another stat of the modifier
                rows[-1] = (origin, f"Grants Skill: {names.get(effect[0], effect[0])} ({rows[-1][1]})", *rows[-1][2:])
            if any(effect):     # the skill's own mark stands in for the line's, unless the line is open for another reason
                own_mark, why = skill(effect[0])
                rows[-1] = (*rows[-1][:3], "open" if worst == "open" else own_mark, why)
            if any(s["id"] in off for s in stats):
                rows[-1] = (*rows[-1], "off by default: no client has been sent the skill it triggers (Game_POE2_UNTRIED)")
        # A line of the client's own card that uniques.py found no modifier for: not on the item, so not complete.
        rows += [("", line.replace("|", "/").replace("\n", " / "), [], "open", "uniques.json names no modifier for this line") for line in u.get("unmatched") or []]
        if u["name"] in MISSING:
            rows.append(("", MISSING[u["name"]][0], [], "open", MISSING[u["name"]][1]))
        own = [r[3] for r in rows if not r[0]]
        state = ABSENT if u.get("word") is None else UNTESTED if any(r[3] == "skill" for r in rows) else "complete" if rows and all(r[3] != "open" for r in rows) else "in part" if "server" in own else "open"
        items.append((u["level"], u["name"], u["baseName"], base["className"], state, rows, u["release"],
                      {*([base["grants"]["id"]] if base.get("grants") else []), *(granted[m["id"]] for m in u["mods"] if m["id"] in granted)}))
    items.sort(key=lambda i: (i[0], i[1]))

    if args.open:
        for level, name, base, cls, state, rows, *_ in items:
            for origin, text, stats, m, *why in rows:
                if m in ("open", "skill"):
                    left = [s for s in stats if mark(s) == "open"]
                    print(f"{level}\t{name}\t{cls}\t{origin}\t{text}\t" + ("; ".join(f"{s} [{proof(s)}]" for s in left) or why[0]))
        return

    w = ["# PoE2 unique weapons and off-hand items, line by line (generated)", "",
         "Generated by `python scripts/re/poe2/unique_ledger.py` from `data/poe2/uniques.json`, `item-types.json` and the same marks as "
         "[poe2-gear-stats.md](poe2-gear-stats.md). Do not edit by hand. **server**: a Core test measures the line by its amount; **text**: "
         "text only; **look**: what only the client draws, not seen in the game yet; **skill**: grants a skill that no test has used through the worn item; **open**: not measured, with the reason. A line may say that it is off by default: its test opens the switch. A unique is complete when no line is open, its base's implicits included. "
         "That each unique can be created, worn, taken off and saved is measured for all that have a name in this client by `UniqueWeaponsPoe2Tests`.", "",
         "| | Uniques | Complete | In part | Grants an untested skill | Open | Not in this client | Lines | Lines open | Skills untested |", "|---|---|---|---|---|---|---|---|---|---|"]
    groups = [(k, [i for i in items if kind[i[3]] == k]) for k in CLASSES]
    groups += [("all", items)]
    for name, own in groups:
        rows = [r for i in own for r in i[5]]
        w.append(f"| {name} | {len(own)} | " + " | ".join(str(sum(i[4] == s for i in own)) for s in STATES)
                 + f" | {len(rows)} | {sum(r[3] == 'open' for r in rows)} | {sum(r[3] == 'skill' for r in rows)} |")
    w += ["", "## By level", "", "| Level | Unique | Class | State | Lines | Open |", "|---|---|---|---|---|---|"]
    w += [f"| {i[0]} | {i[1]} | {i[3]} | {i[4]} | {len(i[5])} | {sum(r[3] in ('open', 'skill') for r in i[5])} |" for i in items]
    w += ["", "## Line by line"]
    for level, name, base, cls, state, rows, *_ in items:
        w += ["", f"### {name} ({base}, {cls}, level {level}): {state}", "", "| Line | Stats | Mark | Proof, or the reason |", "|---|---|---|---|"]
        for origin, text, stats, m, *why in rows:
            w.append(f"| {'(implicit) ' if origin else ''}{text} | " + ", ".join(f"`{s}`" for s in stats) + f" | {m} | "
                     + "; ".join(dict.fromkeys([*why, *(p for p in map(proof, stats) if p)])) + " |")
    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(w) + "\n")
    used = {(names.get(e, e), e) for i in items if i[4] != ABSENT for e in i[7]}
    print(f"{len(used)} skills: {sum(e in tested for _, e in used)} tested through the item, " + str(sum(e in UNPLAYED for _, e in used)) + " with rules missing or not opened, "
          + "neither: " + (", ".join(sorted(n for n, e in used if e not in tested and e not in UNPLAYED)) or "none"))
    held = [i for i in items if any(set(r[2]) & off for r in i[5])]
    print(f"{len(held)} uniques trigger a skill that is off by default, {sum(i[4] == 'complete' for i in held)} of them complete: " + ", ".join(i[1] for i in held))
    print(f"{len(items)} uniques: " + ", ".join(f"{sum(i[4] == s for i in items)} {s}" for s in STATES) + f" -> {args.out}")


if __name__ == "__main__":
    main()
