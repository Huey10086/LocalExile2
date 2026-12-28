"""Writes data/poe2/mod-skills.json: the skills that item modifiers grant.

- mods: each ModGrantedSkills row as {id, hash, gem, effect}: the Mods row's Id and HASH16 (what an item's data names the
  modifier by), the granted SkillGems row's item (BaseItemTypes HASH32) and its first GrantedEffects Id;
- sockets: GrantedSkillSocketNumbers as [skill level, support sockets].

Run: POE2_BUNDLES=... python scripts/re/poe2/mod_skills.py [output]
"""
import json
import os
import sys

import dat

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
OUT = os.path.join(REPO, "data", "poe2", "mod-skills.json")


def main(out=OUT):
    mods, gems, bases = dat.table("Mods"), dat.table("SkillGems"), dat.table("BaseItemTypes")
    gem_effects, effects = dat.table("GemEffects"), dat.table("GrantedEffects")
    rows = []
    for g in dat.table("ModGrantedSkills"):
        if g["Mod"] is None or g["Skill"] is None:
            continue
        gem = gems[g["Skill"]]
        effect = effects[gem_effects[gem["GemEffects"][0]]["GrantedEffect"]]["Id"]
        rows.append({"id": mods[g["Mod"]]["Id"], "hash": mods[g["Mod"]]["HASH16"],
                     "gem": bases[gem["BaseItemType"]]["HASH32"], "effect": effect})
    sockets = sorted([s["Level"], s["Sockets"]] for s in dat.table("GrantedSkillSocketNumbers"))
    if not rows or not sockets:
        raise SystemExit("ModGrantedSkills or GrantedSkillSocketNumbers is empty")
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as f:
        json.dump({"mods": rows, "sockets": sockets}, f, separators=(",", ":"))
        f.write("\n")
    print(f"{len(rows)} modifiers that grant a skill -> {out}", file=sys.stderr)


if __name__ == "__main__":
    main(*sys.argv[1:])
