"""data/poe2/monster-speeds.json: what makes a monster's attacks and walk faster or slower than its variety's row, for World/Poe2MonsterSpeeds.

- "skills": per monster attack (GrantedEffects Id) its GrantedEffectsPerLevel AttackSpeedMultiplier, percent (the first level's; all levels carry the
  same), and by its row in "rows". Attacks only (ActiveSkillTypes has Attack): the client times a spell by its cast speed.
- "attack": per variety the sum of active_skill_attack_speed_+%_final in its Mods, Mods2 and Special_Mods (MonsterAttackSpeedPenalties10: -10).
- "stances": per variety stance_movement_speed_+%_final of its Mods2, one entry a stance (the first is stance1), none when all are 0.

Seen on the official server (1.0.1, 27 Dec 2026): a clip plays at 1 + (skill + variety) / 100, and movement_velocity_+permyriad has the stance's percent.

Run: POE2_BUNDLES=... python scripts/re/poe2/monster_speeds.py [output]
"""
import json
import os
import sys

import dat

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
OUT = os.path.join(REPO, "data", "poe2", "monster-speeds.json")
ATTACK, STANCE = "active_skill_attack_speed_+%_final", "stance_movement_speed_+%_final"


def main(out=OUT):
    stats = [r["Id"] for r in dat.table("Stats")]
    mods, varieties = dat.table("Mods"), dat.table("MonsterVarieties")
    effects, active, types = dat.table("GrantedEffects"), dat.table("ActiveSkills"), dat.table("ActiveSkillType")
    attack_type = next(r["_row"] for r in types if r["Id"] == "Attack")

    def value(mod, stat):
        row = mods[mod]
        return sum(row[f"Stat{n}Value"][0] for n in range(1, 9)
                   if isinstance(row.get(f"Stat{n}"), int) and stats[row[f"Stat{n}"]] == stat)

    speed = {}
    for r in dat.table("GrantedEffectsPerLevel"):
        speed.setdefault(r["GrantedEffect"], r["AttackSpeedMultiplier"])
    used = {e for v in varieties for e in v["GrantedEffects"] or []}
    skills = {effects[e]["Id"]: speed[e] for e in sorted(used)
              if speed.get(e) and effects[e]["ActiveSkill"] is not None
              and attack_type in (active[effects[e]["ActiveSkill"]]["ActiveSkillTypes"] or [])}
    rows = {str(e): skills[effects[e]["Id"]] for e in sorted(used) if effects[e]["Id"] in skills}
    attack, stances = {}, {}
    for v in varieties:
        own = sum(value(m, ATTACK) for column in ("Mods", "Mods2", "Special_Mods") for m in v[column] or [])
        if own:
            attack[v["Id"]] = own
        by_stance = [value(m, STANCE) for m in v["Mods2"] or []]
        if any(by_stance):
            stances[v["Id"]] = by_stance
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as f:
        json.dump({"skills": skills, "rows": rows, "attack": attack, "stances": stances}, f, indent=0, sort_keys=True)
    print(f"{len(skills)} skills, {len(attack)} varieties with an attack speed, {len(stances)} with stance speeds -> {out}")


if __name__ == "__main__":
    main(*sys.argv[1:2])
