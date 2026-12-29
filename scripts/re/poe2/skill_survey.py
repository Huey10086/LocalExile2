"""Agents/docs/poe2-skill-survey.md from what the survey test measured.

    Game_POE2_SURVEY_OUT=<survey.json> dotnet test tests/GameServer.Core.Tests --filter FullyQualifiedName~SkillSurvey
    python scripts/re/poe2/skill_survey.py <survey.json> [--gap gap.json] [--out page.md]

The verdicts are the test's measurements (SkillSurveyPoe2Tests), joined with the client's tables: the class is the section
of the gem window (SkillGems.CraftingTypes -> SkillCraftingData.Character), the level is the DropLevel of the uncut gem
that can be cut to the skill, and an effect is called missing when the client has an English text for the stat and taking
the stat away changed nothing in the server's world in any of the fights. --gap: {stat: [effect id]} of stats the client's
action class reads, for the mark of skills whose record lacks one.
"""
import argparse
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import dat  # noqa: E402
import stat_descriptions  # noqa: E402

ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
TEXTS = tuple(f"data/statdescriptions/{n}.csd" for n in
              ("skill_stat_descriptions", "active_skill_gem_stat_descriptions", "gem_stat_descriptions", "stat_descriptions"))


def own_texts(gems):
    """{gem id: texts}: the general texts under those of the skill's own files, which only its ActiveSkills row names
    (StatDescription: one file, or statset_0.csd, statset_1.csd ... for its stat sets)."""
    general = stat_descriptions.descriptions(TEXTS)
    file = {r["Id"]: (r["StatDescription"] or "").lower() for r in dat.table("ActiveSkills")}
    want = {}
    for g in gems:
        path = file.get(g["effect"].get("activeSkill"), "")
        if "specific_skill_stat_descriptions" in path:
            sets = len(g["effect"].get("sets") or [])
            want[g["id"]] = [re.sub(r"statset_0\.csd$", f"statset_{k}.csd", path) for k in range(sets)] if path.endswith("statset_0.csd") else [path]
    dat.fetch(sorted({f for fs in want.values() for f in fs}))
    out = {}
    for g in gems:
        found = [f for f in want.get(g["id"], []) if os.path.exists(dat.cached(f))]
        out[g["id"]] = {**general, **stat_descriptions.descriptions(found)} if found else general
    return out


def skill_keys():
    """{stat id: key} of the skill record keys (Poe2SkillStatKeys.cs, skill_stat_keys.py)."""
    text = open(os.path.join(ROOT, "src/GameServer.Core/World/Poe2SkillStatKeys.cs"), encoding="utf-8-sig").read()
    return {m[1]: int(m[2], 16) for m in re.finditer(r'\["([^"]+)"\] = 0x([0-9a-fA-F]+)', text)}


def levels():
    """{(kind, tier): character level at which the uncut gem first drops}."""
    bases = dat.table("BaseItemTypes")
    out = {}
    for r in dat.table("UncutGemTiers"):
        base = bases[r["BaseItemTypes"]]
        kind = "support" if "Support" in base["Id"] else "spirit" if "Spirit" in base["Id"] or "Reservation" in base["Id"] else "skill"
        out[kind, r["Tier"]] = base["DropLevel"]
    return out


def classes():
    """{SkillGems row: [class names]}."""
    names = [r["Name"] for r in dat.table("Characters")]
    sections = [names[r["Character"]] for r in dat.table("SkillCraftingData")]
    return {i: [sections[t] for t in r["CraftingTypes"]] for i, r in enumerate(dat.table("SkillGems"))}


# Skills the real client was seen to play without a crash (the lab's runs of 2026-12-25): what their records lack is no
# reason to warn of another skill. Temper Weapon and Blazing Vortex are ascendancy gems, not in the table.
PLAYED = {"LightningArrowPlayer", "ElectrocutingArrowPlayer", "LightningRodPlayer", "TornadoShotPlayer", "HeraldOfThunderPlayer",
          "ExplosiveSpearPlayer", "StormLancePlayer", "ToxicGrowthPlayer", "ThrashingVinesPlayer"}

# {effect id: what a check of the row against the client's data and code, or a live run, found}.
CHECKED = {
    "RagingSpiritsPlayer": "open: no fight casts a fire spell, which it needs",
    "ShieldChargePlayer": "confirmed: was refused with a shield; hits with the shield's own values now",
    "ResonatingShieldPlayer": "confirmed: was refused with a shield and broke no armour; hits with the shield's own values and breaks armour now",
    "ShieldWallPlayer": "confirmed: was refused with a shield; hits now, but places no walls",
    "ArmourBreakerPlayer": "confirmed: broke no armour; does now",
    "IntimidatePlayer": "confirmed: had no code; built",
    "BarragePlayer": "confirmed: had no code; built",
    "WhispersOfTheDamnedPlayer": "confirmed: had no code; built",
    "WolfArcticHowlPlayer": "confirmed: had no code; built, without the change of shape",
    "ShrapnelTrapThrowPlayer": "confirmed: the throw was refused; the trap goes off now, without its impales",
    "FreezingTrapThrowPlayer": "confirmed: the throw was refused; built",
    "ConcussiveTrapThrowPlayer": "confirmed: the throw was refused; built without the fire cone and the gas clouds",
    "FireTrapThrowPlayer": "confirmed: the throw was refused; built",
    "TemporalChainsPlayer": "confirmed: the curse took no monster from gem level 18 on; fixed",
    "EnfeeblePlayer": "confirmed: the curse took no monster from gem level 18 on; fixed",
    "DespairPlayer": "confirmed: the curse took no monster from gem level 18 on; fixed",
    "ElementalWeaknessPlayer": "confirmed: the curse took no monster from gem level 18 on; fixed",
    "VulnerabilityPlayer": "confirmed: the curse took no monster from gem level 18 on; fixed",
}

HEAD = """# Which skills work: the survey of the 1.0 skill gems

Generated by `scripts/re/poe2/skill_survey.py` from the measurements of `SkillSurveyPoe2Tests`; do not edit by hand.
Every skill gem a player can cut is used once through a server session, at its first and its last level, with a weapon it
can be used with, in six fights (a pack; dying, frozen, shocked, stunned monsters; monsters that attack), and compared with
the same fight without the gem. Then each of its stats and damage parts is taken out of the data and the fights are run
again. Level: the character level at which the uncut gem that can be cut to it first drops. Class: its section in the
client's gem window.

- **works**: used, and every stat with a text in the client changes something in the server's world.
- **lacks**: used and has an effect, but taking away what stands under "Missing" changed nothing in the world in any
  fight. An effect that needs something none of the fights has is listed here too, so the column says where to look and is
  not a proof of a fault. Texts that only limit a skill ("Cannot ...") are left out.
- **plain weapon hit only**: the server had no code for the skill, and on a monster it was a hit of the weapon; since then such a skill does its action alone.
- **no effect**: the server has no code for the skill; the client is told of the use (or that it is on), and no damage followed.
- **does nothing**: the server has code for it, but nothing happened in any fight.
- **refused**: the server does not answer the use.

The three marks of a gem come from the teams' files `scripts/re/poe2/skill_checks_*.json`:

- **Server**: tests that use the gem in a fight at its first and last level and find the amounts of its data and text.
- **Client**: what the lab saw or traced in the real client.
- **Open**: what of its text is not proven or not built, and why. A gem with an entry here counts as open, whatever else it has.

"Checked" is what an earlier look at the row found: confirmed, cleared (a false alarm of the measurement) or open.

"Client: record lacks" is a mark for tests with the real client, not a found fault: stats the client's action class reads
which the skill's record does not have, less those also missing from skills the real client has played without a crash.

"""


# Texts that limit or explain a skill instead of adding an effect: nothing of the fights can show whether they hold.
LIMITS = re.compile(r"^(Cannot |Can't |Modifiers to |Number of Projectiles cannot|Projectiles cannot|Spends a Cooldown|DNT)|cannot be modified|for client", re.I)


def verdict(r, texts):
    """(verdict, [(stat or part, how)]): how is what taking it away changed: the record or messages the client gets, or nothing."""
    missing = [(f"damage of {p}", how) for p, how in r.get("parts", {}).items() if how != "world"]
    missing += [(s, how) for s, how in r.get("stats", {}).items()
                if how != "world" and (t := stat_descriptions.english(s, texts)) and not LIMITS.search(t)]
    if not r["answered"] and not r["answeredHigh"]:
        return "refused", missing
    if r["path"] is None:
        # GemCoveragePoe2.HandlerOf: no code for it. On a monster an attack's record makes it a plain hit of the weapon.
        hits = max(*r["damage"].values(), *r["damageHigh"].values()) > 0
        return "plain weapon hit only" if hits and r.get("fallback") == "weapon swing" else "no effect", missing
    if not r["changes"]:
        return "does nothing", missing
    return ("lacks", missing) if missing else ("works", [])


def words(name, texts):
    text = stat_descriptions.english(name, texts).replace("\\n", " ").replace("|", "/").strip()
    return re.sub(r"\{\d*(:\+?d)?\}", "#", text) or f"`{name}`"


def checks(effects, known=()):
    """{effect id: {"server": [test], "client": str, "open": str, "note": str}} of every team's file, without the known gems
    that no uncut gem gives (a weapon's, a trigger's). Refuses an effect that is neither, one in two files, an unknown field, and a test that is not in the test project."""
    tests = set()
    for path in glob.glob(os.path.join(ROOT, "tests/GameServer.Core.Tests/*.cs")):
        text = open(path, encoding="utf-8-sig").read()
        marks = [(m.start(), m[1]) for m in re.finditer(r"\bclass (\w+)", text)]
        for m in re.finditer(r"\[(?:Fact|Theory)\b[^\n]*\n(?:\s*(?:\[[^\n]*|//[^\n]*)\n)*\s*public (?:async )?(?:void|Task) (\w+)", text):
            for at, name in marks:
                if at < m.start():
                    tests.add(f"{name}.{m[1]}")
    out, errors = {}, []
    for path in sorted(glob.glob(os.path.join(HERE, "skill_checks_*.json"))):
        for effect, c in json.load(open(path, encoding="utf-8")).items():
            where = f"{os.path.basename(path)}: {effect}"
            if effect in out:
                errors.append(f"{where}: also in another file")
            if effect not in effects and effect not in known:
                errors.append(f"{where}: not a surveyed gem")
            if extra := set(c) - {"server", "client", "open", "note"}:
                errors.append(f"{where}: unknown {sorted(extra)}")
            errors += [f"{where}: no test {t}" for t in c.get("server", []) if t not in tests]
            out[effect] = c
    if errors:
        sys.exit("\n".join(errors))
    return {e: c for e, c in out.items() if e in effects}


def state(c):
    """confirmed, server, client, open or unchecked."""
    if not c or not any(c.get(k) for k in ("server", "client", "open")):
        return "unchecked"
    if c.get("open"):
        return "open"
    return "confirmed" if c.get("server") and c.get("client") else "server only" if c.get("server") else "client only"


STATES = ("confirmed", "server only", "client only", "open", "unchecked")


def progress(out, marks):
    """The counts per class, skill gems only and then the spirit gems."""
    rows = {}
    for _, cls, r, _, _, _ in out:
        key = "spirit gems" if r["kind"] == "spirit" else cls
        rows.setdefault(key, dict.fromkeys(STATES, 0))[state(marks.get(r["effect"]))] += 1
    total = {s: sum(v[s] for v in rows.values()) for s in STATES}
    lines = [f"| Gems | {' | '.join(STATES)} | all |", "|---" * (len(STATES) + 2) + "|"]
    for key, v in [*sorted(rows.items(), key=lambda x: (x[0] == "spirit gems", x[0])), ("**all**", total)]:
        lines.append(f"| {key} | {' | '.join(str(v[s]) for s in STATES)} | {sum(v.values())} |")
    return "\n".join(lines) + "\n\n"


def left_out(gems, of):
    """The gems the survey does not use, as a list."""
    skills = [g for g in gems.values() if g["kind"] != "support"]
    unused = [g for g in skills if "DNT" in g["name"]]
    soon = [g for g in skills if g["name"] == "Coming Soon"]
    uncut = sorted({g["name"] for g in skills if g["tier"] == 0 and g not in unused and g not in soon})
    where = sorted({c for g in soon for c in of[g["skillGemsRow"]]})
    return ("\n## Not surveyed\n\n"
            f"- {len(soon)} placeholders named \"Coming Soon\" (sections {', '.join(where)}).\n"
            f"- {len(unused)} gems marked \"[DNT-UNUSED]\".\n"
            f"- No uncut gem gives these {len(uncut)} (ascendancy, item, weapon and further skills): {', '.join(uncut)}.\n")


def without_code(out):
    """The spirit gems that hold no Spirit when they are socketed: the server has no code for them."""
    names = [r["name"] for _, _, r, _, _, _ in out if r["kind"] == "spirit" and not any(s.startswith("reserves ") for s in r["seen"])]
    return (f"\n## Spirit gems without server code\n\nThese {len(names)} do nothing yet, and reserve no Spirit on the server (measured; "
            "the ones with code do), by level: " + ", ".join(names) + ".\n")


def main():
    p = argparse.ArgumentParser()
    p.add_argument("survey")
    p.add_argument("--gap")
    p.add_argument("--out")
    a = p.parse_args()
    rows = json.load(open(a.survey, encoding="utf-8"))
    level, of, keys = levels(), classes(), skill_keys()
    gems = {g["id"]: g for g in json.load(open(os.path.join(ROOT, "data/poe2/gems.json"), encoding="utf-8-sig"))["skills"]}
    own = own_texts([gems[r["id"]] for r in rows])
    gap = {}
    for stat, effects in (json.load(open(a.gap, encoding="utf-8")) if a.gap else {}).items():
        for e in effects:
            gap.setdefault(e, set()).add(stat)
    out, harmless = [], set()
    def lacks(r):
        record = set(r["record"] or [])
        return {s for s in gap.get(r["effect"], ()) if keys.get(s) not in record}
    for r in rows:
        if r["effect"] in PLAYED:
            harmless |= lacks(r)
    for r in rows:
        g = gems[r["id"]]
        r["types"] = g["effect"].get("types") or []
        v, missing = verdict(r, own[r["id"]])
        numbers = {s for x in g["effect"].get("sets") or [] for s in x["stats"]} | {s for l in g["levels"] for x in l[3].get("sets", []) for s in x["stats"]}
        client = sorted(s for s in lacks(r) - harmless if s in numbers)
        if not r["record"]:
            client.insert(0, "no stats in the record")
        out.append((level.get((r["kind"], r["tier"]), 0), "/".join(of[g["skillGemsRow"]]) or "-", r, v, missing, client))
    out.sort(key=lambda x: (x[0], x[1], x[2]["name"]))
    marks = checks({r["effect"] for r in rows}, {g["effect"]["id"] for g in gems.values() if g.get("effect")})
    lines = ["| Level | Class | Skill | State | Server | Client | Open | Verdict | Missing | Checked | Client: record lacks |", "|---" * 11 + "|"]
    for lv, cls, r, v, missing, client in out:
        # Without code for the skill everything is missing.
        what = "everything" if r["path"] is None else "; ".join(dict.fromkeys(words(s, own[r["id"]]) for s, _ in missing))
        c = marks.get(r["effect"], {})
        cells = [state(c), ", ".join(c.get("server", [])), c.get("client", ""), " ".join(x for x in (c.get("open", ""), c.get("note", "")) if x)]
        lines.append(f"| {lv} | {cls} | {r['name']} | {' | '.join(x.replace('|', '/') for x in cells)} | {v} | {what} | {CHECKED.get(r['effect'], '')} | {', '.join(client)} |")
    tally = {}
    for x in out:
        tally[x[3]] = tally.get(x[3], 0) + 1
    text = (HEAD + progress(out, marks) + "Measured: " + ", ".join(f"{n} {v}" for v, n in sorted(tally.items(), key=lambda t: -t[1])) + f"; {len(out)} in all.\n\n"
            + "\n".join(lines) + "\n" + without_code(out) + left_out(gems, of))
    if a.out:
        open(a.out, "w", encoding="utf-8", newline="\n").write(text)
    else:
        sys.stdout.reconfigure(encoding="utf-8")
        print(text)
    print(tally, file=sys.stderr)


if __name__ == "__main__":
    main()
