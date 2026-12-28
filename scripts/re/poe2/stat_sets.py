"""What the data's rule for further stat sets changed against the server's older readings, by gem and level.

    python scripts/re/poe2/stat_sets.py [--all] [--markdown]

A further stat set has every stat and flag of the main set but its IgnoredStats (gems.json "ignores"), and its own value of
the same stat adds to the inherited one (Poe2Gems.Effect.Stat). Before 2026-12-25 the server read
  - an attack's areas, times and counts as the set's own value, else the main one's;
  - all that goes into an attack's damage (conversions, the calculators' stats) and every flag as both together;
  - a spell's further set as its own values alone (a hit's ailments: own, else the main one's).
This prints each stat for which that gives another number, "before -> now", for level 1 and the last level when they differ.
Without --all only the stats and flags the server's code names. It also checks the rule of the shares: a set with a share of
the weapon's damage at some level has its own at every level (LevelSet.OwnShare), against UseSetAttackMulti (needs dat.py's
environment; left out without it).
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
ALL = "--all" in sys.argv
gems = json.load(open(os.path.join(REPO, "data", "poe2", "gems.json"), encoding="utf-8"))
code, calculators = "", ""
for folder, _, files in os.walk(os.path.join(REPO, "src", "GameServer.Core")):
    if os.sep + "obj" in folder or os.sep + "bin" in folder:
        continue
    for f in files:
        # The tables of the client's reads and keys name every stat and say nothing of what the server reads.
        if f.endswith(".cs") and not f.startswith(("Poe2ActionStatReads", "Poe2SkillStatKeys", "Poe2SkillObjects")):
            text = open(os.path.join(folder, f), encoding="utf-8-sig", errors="replace").read()
            code += text
            if f.startswith(("Poe2StatCalculator", "Poe2Offence")):
                calculators += text
named = set(re.findall(r'"([^"\s]+)"', code))
in_damage = set(re.findall(r'"([^"\s]+)"', calculators))
AILMENTS = ("chill", "freeze", "shock", "ignite", "poison", "bleed", "electrocute")


def bag(sets, made, k):
    constant, level = sets[k].get("stats") or {}, made.get(k, {})
    return {n: constant.get(n, 0) + level.get(n, 0) for n in {**constant, **level}}


def before(kind, stat, own, main):
    if kind == "spell":
        return own.get(stat, main.get(stat, 0)) if any(a in stat for a in AILMENTS) else own.get(stat, 0)
    if "_damage_%_to_convert_to_" in stat or stat in in_damage:
        return own.get(stat, 0) + main.get(stat, 0)
    return own.get(stat, main.get(stat, 0))


found = {}
for e in gems["skills"] + gems["triggered"]:
    effect = e.get("effect") or {}
    sets, types = effect.get("sets") or [], effect.get("types") or []
    if len(sets) < 2 or "UNUSED" in e["name"] or "DNT" in e["name"] or "Playtest" in e["name"]:
        continue
    kind = "attack" if "Attack" in types else "spell" if "Spell" in types else "other"
    rows = {}
    levels = [l for l in e["levels"] if len(l) > 3]
    for level in levels[:1] + levels[1:][-1:]:
        made = {s["set"]: s.get("stats") or {} for s in level[3].get("sets") or []}
        main = bag(sets, made, 0)
        for k in range(1, len(sets)):
            own, ignored = bag(sets, made, k), set(sets[k].get("ignores") or [])
            for n in {**main, **own}:
                now, was = own.get(n, 0) + (0 if n in ignored else main.get(n, 0)), before(kind, n, own, main)
                if now != was and (ALL or n in named):
                    rows.setdefault((sets[k]["id"], n), []).append(f"{was} -> {now}")
    for k in range(1, len(sets)):
        inherited, ignored = set(sets[0]["flags"]) - set(sets[k]["flags"]), set(sets[k].get("ignores") or [])
        for flag in sorted(inherited & ignored if kind != "spell" else inherited - ignored):
            if ALL or flag in named:
                rows[(sets[k]["id"], flag)] = ["yes -> no" if kind != "spell" else "no -> yes"]
    if rows:
        found[(e["name"], effect["id"], kind)] = rows
for (name, effect, kind), rows in found.items():
    print(f"{name} ({effect}, {kind})")
    for (part, stat), values in rows.items():
        print(f"    {part}  {stat}  " + " ... ".join(dict.fromkeys(values)))
print(f"{len(found)} gems", file=sys.stderr)
try:
    import dat
    flags = {r["Id"]: r["UseSetAttackMulti"] for r in dat.table("GrantedEffectStatSets")}
except Exception as x:
    sys.exit(f"UseSetAttackMulti not checked: {x}")
for e in gems["skills"] + gems["triggered"]:
    sets = (e.get("effect") or {}).get("sets") or []
    shares = {k: {l[0]: s.get("multiplier") or 0 for l in e["levels"] if len(l) > 3 for s in l[3].get("sets") or [] if s["set"] == k} for k in range(len(sets))}
    for k in range(1, len(sets)):
        own = any(shares[k].values())
        for level, share in shares[k].items():
            by_rule = share if share or own else shares[0].get(level, 0)
            by_flag = share if share or flags.get(sets[k]["id"]) else shares[0].get(level, 0)
            if by_rule != by_flag:
                print(f"share: {e['name']} {sets[k]['id']} level {level}: {by_rule} by the rule, {by_flag} by the flag")
