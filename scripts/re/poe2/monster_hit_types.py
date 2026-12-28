"""The damage types and ailment stats of each monster variety's hits, and the levels' poise and ailment thresholds
(PORTING-POE2.md, wave 92). Writes data/poe2/monster-hit-types.json:

    {"levels": [{"level": 1, "poise": 40, "ailment": 20}, ...],          DefaultMonsterStats PoiseThreshold / AilmentThreshold
     "varieties": {"<MonsterVarieties Id>": {"poise": 0,                   MonsterVarieties.PoiseThreshold (0: none)
         "critical": 500,                                                  MonsterVarieties.AttackCrit in 1/100 % (absent: 0)
         "melee": {"effect": "MeleeAtAnimationSpeedFire", "types": {"physical": 60, "fire": 40}, "stats": {...}},
         "ranged": {...}, "mods": {...}}},                                its mods' ailment stats, in both hits already
     "effects": {"<GrantedEffects Id>": {"types": {...}, "stats": {...}}}}  the hit of every skill the monsters use;
    Every hit has "attack": true (it takes the variety's "critical"; no monster skill has an AttackCritChance) or, of any other
    skill with one, "critical": its SpellCritChance (absent: it never scores one). "dodge": true when a dodge roll avoids it
    (roll_avoids: the client's skill_can_be_avoided_by_dodge_roll).

A hit's types: the shares of the spell / attack base damage float stats on the effect's first level row, or physical without
any; then converted in the client's two steps (KeywordPopups "Conversion"; Poe2OffenceCalc.TotalAs, 0x142231200): the skill's own
"active_skill_base_<type>_damage_%_to_convert_to_<type>", then "non_skill_base_..." of its stat set and the variety's mods
(those only in "melee" and "ranged": no variety with such a mod has other skills).
"stats": the ailment stats of the effect's main stat set (constant and implicit) and of the variety's mods (Mods, Mods2,
Special_Mods): bleed and poison on hit, freeze / chill / shock / ignite chances and multipliers.
The varieties are those of data/poe2/monster-varieties*.json (variety_files.py; their "attackEffect" and "ranged.effect"
rows, and the part of a harmless shot). The skills are theirs and those of bosses.json, bosses-late.json and
monster-skills.json, without the ones that deal no hit: no base damage of their own and not an attack with a weapon's
(base_deal_no_damage, an empty action that only plays a clip).

    python scripts/re/poe2/monster_hit_types.py
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402
import variety_files  # noqa: E402

DATA = os.path.join(REPO, "data", "poe2")
OUT = os.path.join(DATA, "monster-hit-types.json")
TYPES = ("physical", "fire", "cold", "lightning", "chaos")
CONVERT = re.compile(r"^(active_skill|non_skill)_base_(physical|fire|cold|lightning|chaos|elemental)_damage_%_to_convert_to_(physical|fire|cold|lightning|chaos)$")
BASE = re.compile(r"^(?:spell|attack|secondary)_(minimum|maximum)_(?:base|added)_(physical|fire|cold|lightning|chaos)_damage")
AILMENT = re.compile(r"bleed|poison|freeze|chill|shock|ignite|electrocut|maim|blind|hinder|corrupted_blood|armour_break|wither|inflict_exposure")


NOT_DODGED = {"base_skill_cannot_be_avoided_by_dodge_roll", "base_skill_cannot_be_avoided_by_dodge_roll_or_blocked",
              "base_skill_cannot_be_avoided_by_dodge_roll_or_evaded_or_blocked"}


def roll_avoids(stats, types):
    """The client's skill_can_be_avoided_by_dodge_roll (0x1427f9fc0): none of the three stats that forbid it, and one of
    base_skill_can_be_avoided_by_dodge_roll, skill_is_strike_skill (the flag of the skill type Strike) and is_projectile
    (0x142707980: base_is_projectile without is_not_projectile_override; its other way in, a skill that fires the
    projectiles of a wand in the main hand, is one of strike skills only)."""
    if stats & NOT_DODGED:
        return False
    return "base_skill_can_be_avoided_by_dodge_roll" in stats or "skill_is_strike_skill" in stats or "Strike" in types \
        or "base_is_projectile" in stats and "is_not_projectile_override" not in stats


def data(name, missing):
    path = os.path.join(DATA, name)
    return json.load(open(path, encoding="utf-8")) if os.path.exists(path) else missing


def convert(shares, stats, stage):
    """The shares of the damage types after one step of conversion (stage: active_skill or non_skill). The conversions from
    one type are scaled down to 100 % in all."""
    out = dict.fromkeys(TYPES, 0.0)
    for x in TYPES:
        to = dict.fromkeys(TYPES, 0)
        for stat, value in stats.items():
            if (m := CONVERT.match(stat)) and m.group(1) == stage and m.group(3) != x \
                    and (m.group(2) == x or m.group(2) == "elemental" and x in ("fire", "cold", "lightning")):
                to[m.group(3)] += value
        to = {y: max(0, v) for y, v in to.items()}
        total = sum(to.values())
        for y, v in to.items():
            out[y] += shares[x] * v / max(100, total)
        out[x] += shares[x] * (1 - min(100, total) / 100)
    return out


def hit_types(base, skill_stats, mod_stats=None):
    """The hit's percentages by type, summing to 100. base: damage by type (empty: the weapon's, physical)."""
    total = sum(base.values())
    shares = {t: 100 * base.get(t, 0) / total for t in TYPES} if total > 0 else {t: 100.0 * (t == "physical") for t in TYPES}
    other = dict(skill_stats)
    for stat, value in (mod_stats or {}).items():
        other[stat] = other.get(stat, 0) + value
    shares = convert(convert(shares, skill_stats, "active_skill"), other, "non_skill")
    # Whole percentages: what the rounding down leaves goes to the largest remainders.
    types = {t: int(v + 1e-9) for t, v in shares.items()}
    for t in sorted(TYPES, key=lambda t: types[t] - shares[t])[:100 - sum(types.values())]:
        types[t] += 1
    return {t: v for t, v in types.items() if v > 0}


def main():
    varieties = variety_files.load(folder=DATA)
    mv, mods, stats = dat.table("MonsterVarieties"), dat.table("Mods"), dat.table("Stats")
    ge, ss, sspl = dat.table("GrantedEffects"), dat.table("GrantedEffectStatSets"), dat.table("GrantedEffectStatSetsPerLevel")
    name = lambda s: stats[s]["Id"]

    def effect_entry(effect, levels, mod_stats=None):
        g = ge[effect]
        found, conversions = {}, {}
        if g.get("StatSet") is not None:
            row = ss[g["StatSet"]]
            for s, v in zip(row.get("ConstantStats") or [], row.get("ConstantStatsValues") or []):
                n = name(s)
                if CONVERT.match(n):
                    conversions[n] = conversions.get(n, 0) + v
                elif AILMENT.search(n):
                    found[n] = found.get(n, 0) + v
            for s in row.get("ImplicitStats") or []:
                if AILMENT.search(name(s)):
                    found[name(s)] = found.get(name(s), 1)
        base = {t: 0.0 for t in TYPES}
        for lv in levels or []:
            if len(lv) < 3 or lv[2] is None or lv[2] < 0 or lv[2] >= len(sspl):
                continue
            r = sspl[lv[2]]
            for s, v in zip(r.get("FloatStats") or [], r.get("FloatStatsValues") or []):
                if (m := BASE.match(name(s))):
                    base[m.group(2)] += v
            for s, v in zip(r.get("AdditionalStats") or [], r.get("AdditionalStatsValues") or []):
                if AILMENT.search(name(s)) and name(s) not in found:
                    found[name(s)] = v
            break
        types = hit_types(base, conversions, mod_stats)
        return {"effect": g["Id"], "types": types, **({"stats": found} if found else {})}

    first_level = {}
    for i, r in enumerate(sspl):
        if r["StatSet"] is not None and (r["StatSet"] not in first_level or r["GemLevel"] < sspl[first_level[r["StatSet"]]]["GemLevel"]):
            first_level[r["StatSet"]] = i
    active, skill_types = dat.table("ActiveSkills"), [r["Id"] for r in dat.table("ActiveSkillType")]

    def is_attack(g):
        a = active[g["ActiveSkill"]] if g.get("ActiveSkill") is not None else None
        return a is not None and "Attack" in {skill_types[t] for t in a["ActiveSkillTypes"] or []}

    def dodge_of(e):
        """{"dodge": True} for a skill whose hit a dodge roll avoids, by its main stat set and that one's first level."""
        g = ge[e]
        row = ss[g["StatSet"]] if g.get("StatSet") is not None else {}
        level = sspl[first_level[g["StatSet"]]] if g.get("StatSet") in first_level else {}
        stats_on = {name(s) for r in (row, level) for c in ("ImplicitStats", "ConstantStats", "AdditionalStats", "AdditionalFlags") for s in r.get(c) or []}
        a = active[g["ActiveSkill"]] if g.get("ActiveSkill") is not None else None
        return {"dodge": True} if roll_avoids(stats_on, {skill_types[t] for t in (a or {}).get("ActiveSkillTypes") or []}) else {}

    def critical_of(e):
        g = ge[e]
        if is_attack(g):
            return {"attack": True}
        chance = sspl[first_level[g["StatSet"]]].get("SpellCritChance") if g.get("StatSet") in first_level else None
        return {"critical": chance} if (chance or 0) > 0 else {}

    def deals_hit(g, levels):
        """Whether the skill's main stat set makes a hit: base damage of its own, or an attack with the weapon's."""
        row = ss[g["StatSet"]] if g.get("StatSet") is not None else {}
        if any(name(s) == "base_deal_no_damage" for s in row.get("ImplicitStats") or []):
            return False
        r = sspl[levels[0][2]] if levels else {}
        if any(v > 0 and BASE.match(name(s)) for s, v in zip(r.get("FloatStats") or [], r.get("FloatStatsValues") or [])):
            return True
        return is_attack(g) and not active[g["ActiveSkill"]]["Id"].startswith("empty_action")

    used = {v["attackEffect"] for v in varieties if v.get("attackEffect") is not None} | {v["ranged"]["effect"] for v in varieties if v.get("ranged")}
    # A harmless shot's damage is its part's (monster_varieties.py), so the part's hit counts.
    parts = {v["ranged"]["part"]["id"] for v in varieties if (v.get("ranged") or {}).get("part")}
    used |= {i for i, g in enumerate(ge) if g["Id"] in parts}
    used |= {s["effect"] for b in data("bosses.json", {"bosses": []})["bosses"] for s in b["skills"]}
    used |= {s["effect"] for m in data("monster-skills.json", {"monsters": []})["monsters"] for s in m["skills"]}
    used |= {s["row"] for b in data("bosses-late.json", []) for s in b.get("skills") or []}
    rows_by_id = {g["Id"]: i for i, g in enumerate(ge)}
    effects = {}
    for e in sorted(used):
        g = ge[e]
        levels = [[1, -1, first_level[g["StatSet"]]]] if g.get("StatSet") in first_level else []
        if deals_hit(g, levels):
            effects[g["Id"]] = {k: v for k, v in effect_entry(e, levels).items() if k != "effect"}
            effects[g["Id"]].update(critical_of(e), **dodge_of(e))

    out = {}
    for v in varieties:
        if v["id"] in out:
            continue
        r = mv[v["row"]]
        mod_stats = {}
        for col in ("Mods", "Mods2", "Special_Mods"):
            for m in r.get(col) or []:
                mm = mods[m]
                for i in range(1, 9):
                    s = mm.get(f"Stat{i}")
                    if s is None or not (AILMENT.search(name(s)) or CONVERT.match(name(s))):
                        continue
                    val = mm.get(f"Stat{i}Value")
                    mod_stats[name(s)] = val[0] if isinstance(val, list) else val
        ailments = {s: v for s, v in mod_stats.items() if AILMENT.search(s)}
        entry = {}
        if r.get("PoiseThreshold"):
            entry["poise"] = r["PoiseThreshold"]
        if (critical := round((r.get("AttackCrit") or 0) * 10000)) > 0:
            entry["critical"] = critical
        if v.get("attackEffect") is not None:
            entry["melee"] = effect_entry(v["attackEffect"], v.get("attackLevels"), mod_stats)
        if v.get("ranged"):
            entry["ranged"] = effect_entry(v["ranged"]["effect"], v["ranged"].get("levels"), mod_stats)
        # A harmless shot's damage is its part's, and so are the critical hit and what a roll avoids.
        part = ((v.get("ranged") or {}).get("part") or {}).get("id")
        for kind, e in (("melee", v.get("attackEffect")), ("ranged", rows_by_id[part] if part else (v.get("ranged") or {}).get("effect"))):
            if kind in entry:
                entry[kind].update(critical_of(e), **dodge_of(e))
        for kind in ("melee", "ranged"):
            if kind in entry and ailments:
                entry[kind]["stats"] = {**ailments, **entry[kind].get("stats", {})}
        if ailments:
            entry["mods"] = ailments
        if entry:
            out[v["id"]] = entry
    levels = [{"level": i + 1, "poise": row["PoiseThreshold"], "ailment": row["AilmentThreshold"]}
              for i, row in enumerate(dat.table("DefaultMonsterStats"))]
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump({"levels": levels, "varieties": out, "effects": effects}, f, separators=(",", ":"))
    typed = sum(1 for e in out.values() for k in ("melee", "ranged") if k in e and e[k]["types"] != {"physical": 100})
    print(f"{len(out)} varieties ({typed} typed hits), {len(effects)} skills, {len(levels)} levels -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    dat.refuse_arguments(__doc__)
    main()
