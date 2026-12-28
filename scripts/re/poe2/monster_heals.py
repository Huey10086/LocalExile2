"""data/poe2/monster-heals.json: the skills that let monsters regenerate life, for World/Poe2MonsterHeals.

An `execute_geal` skill's SkillID is the Id of its ExecuteGEAL row, whose script names the buff and its values:
"triggerer.AddBuff( monster_mod_rejuvenation, 4, 330 );" is 4 seconds of life_regeneration_rate_per_minute_% 330 (the first
of the buff's own stats). Column _5 is the radius (read as the units of the other areas), _25 the side it reaches (2: allies,
1: enemies; read from the 357 rows).

- heals: per skill {buff, radius, seconds, perMinute, self (its script does not leave its owner out), unique (what a monster
  with monster_rarity 3 gets instead), cures (the buffs it removes)};
- after: the move whose landing makes a heal that no other data links to it (by the names, inferred);
- nova: MonsterHealingNova1's daemon: its heal, its debuff on enemies, the charge-up's cast and cooldown.

Run: POE2_BUNDLES=... python scripts/re/poe2/monster_heals.py [output]
"""
import json
import os
import re
import sys

import dat

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
OUT = os.path.join(REPO, "data", "poe2", "monster-heals.json")
REGENERATION = "life_regeneration_rate_per_minute_%"
NOVA = "Metadata/Monsters/MonsterMods/HealingNova"
# MMSCenobiteMortarHeal fires the projectile CenobiteMortarHeal; which part its landing triggers is the server AI's.
AFTER = {"MMSCenobiteMortarHeal": "EGCenobiteMushroomHealing"}
# Its regeneration belongs to the pulse that makes the pack immune, which the server does not have.
LEFT_OUT = {"EGMonsterModPeriodImmune2", "EGPlayerMonsterModPeriodImmune2"}


def main(out=OUT):
    stats = [r["Id"] for r in dat.table("Stats")]
    first = {b["Id"]: stats[b["Stats"][0]] for b in dat.table("BuffDefinitions") if b["Stats"]}
    effects, active = dat.table("GrantedEffects"), dat.table("ActiveSkills")
    scripts = {r["Id"]: r for r in dat.table("ExecuteGEAL")}
    used = {e for v in dat.table("MonsterVarieties") for e in v["GrantedEffects"] or []}

    def buffs(script):
        return [(name, float(seconds), int(value)) for name, seconds, value in
                re.findall(r"AddBuff\(\s*(\w+)\s*,\s*([\d.]+)\s*,\s*(-?\d+)", script)]

    def row(effect):
        return scripts.get(str(effect["SkillID"])) if active[effect["ActiveSkill"]]["Id"] == "execute_geal" else None

    heals = {}
    for i in sorted(used):
        e = effects[i]
        if e["Id"] in LEFT_OUT or e["ActiveSkill"] is None or not (r := row(e)):
            continue
        given = [b for b in buffs(r["ScriptCommand"]) if first.get(b[0]) == REGENERATION]
        if not given or r["_25"] != 2:
            continue
        unique = None
        if "IfStat( monster_rarity, 3" in r["ScriptCommand"]:
            unique, given = given[0], given[1:]
        if len(given) != 1:
            raise SystemExit(f"{e['Id']}: {r['ScriptCommand']}")
        name, seconds, value = given[0]
        heals[e["Id"]] = {"buff": name, "radius": r["_5"], "seconds": seconds, "perMinute": value,
                          "self": "this.owner == triggerer, {}" not in r["ScriptCommand"],
                          "unique": {"seconds": unique[1], "perMinute": unique[2]} if unique else None,
                          "cures": re.findall(r"RemoveBuff\(\s*(\w+)", r["ScriptCommand"])}
    daemon = next(v for v in dat.table("MonsterVarieties") if v["Id"] == NOVA)
    own = {effects[i]["Id"]: (i, effects[i]) for i in daemon["GrantedEffects"]}
    heal = next(i for i in own if i in heals)
    against = next(e for _, e in own.values() if (r := row(e)) and r["_25"] == 1)
    charge, cast = next((i, e) for i, e in own.values() if not row(e))
    name, seconds, value = buffs(row(against)["ScriptCommand"])[0]
    level = next(r for r in dat.table("GrantedEffectsPerLevel") if r["GrantedEffect"] == charge)
    nova = {"mod": next(m["Id"] for m in dat.table("Mods") if m["Id"] == "MonsterHealingNova1"), "heal": heal,
            "debuff": {"buff": name, "radius": row(against)["_5"], "seconds": seconds, "stat": first[name], "value": value},
            "castMs": cast["CastTime"], "cooldownMs": level["Cooldown"]}
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as f:
        json.dump({"heals": heals, "after": {k: v for k, v in AFTER.items() if v in heals}, "nova": nova}, f, indent=1)
        f.write("\n")
    print(f"{len(heals)} healing skills of monsters -> {out}", file=sys.stderr)


if __name__ == "__main__":
    main(*sys.argv[1:])
