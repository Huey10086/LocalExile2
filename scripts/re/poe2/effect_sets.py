"""Prints what skills deal by the game's tables: each GrantedEffects row whose Id matches, with its kind, cooldown and stat sets.

    python scripts/re/poe2/effect_sets.py <regular expression> [...]

Per stat set: BaseEffectiveness, DamageIncrementalEffectiveness, BaseMultiplier (more damage, 1/10000), the first level's float
and additional stats, and the constant stats. A boss script's spell values and multipliers are read off this.
"""
import os
import re
import sys

patterns, sys.argv = sys.argv[1:], sys.argv[:1]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import dat  # noqa: E402


def main():
    effects, sets, kinds, stats = (dat.table(t) for t in ("GrantedEffects", "GrantedEffectStatSets", "ActiveSkills", "Stats"))
    levels, cooldowns = {}, {}
    for r in dat.table("GrantedEffectStatSetsPerLevel"):
        levels.setdefault(r["StatSet"], r)
    for r in dat.table("GrantedEffectsPerLevel"):
        cooldowns.setdefault(r["GrantedEffect"], r["Cooldown"])

    def named(ids, values):
        return {stats[i]["Id"]: round(v, 4) for i, v in zip(ids or [], values or []) if i is not None}

    for g in effects:
        if not any(re.search(p, g["Id"]) for p in patterns):
            continue
        kind = kinds[g["ActiveSkill"]]["Id"] if g["ActiveSkill"] is not None else None
        print(g["Id"], kind, "cooldown", cooldowns.get(g["_row"]))
        for s in [g["StatSet"], *(g["AdditionalStatSets"] or [])]:
            if s is None:
                continue
            row, level = sets[s], levels.get(s, {})
            print("   ", row["Id"], "effectiveness", round(row["BaseEffectiveness"], 4), "incremental",
                  round(row["DamageIncrementalEffectiveness"], 5), "multiplier", level.get("BaseMultiplier"),
                  named(level.get("FloatStats"), level.get("FloatStatsValues")),
                  named(level.get("AdditionalStats"), level.get("AdditionalStatsValues")),
                  named(row["ConstantStats"], row["ConstantStatsValues"]))


if __name__ == "__main__":
    main()
