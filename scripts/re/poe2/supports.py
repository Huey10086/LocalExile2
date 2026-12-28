"""Writes data/poe2/supports.json: what PoE2's support gems do and which skills they can support (PORTING-POE2.md,
wave 46 follow-up).

    python scripts/re/poe2/supports.py

"supports": one entry per SkillGems row of GemType 1 whose first GemEffects has a granted effect: the base item's
BaseItemTypes row (the key of data/poe2/gems.json), its name, the GrantedEffects Id, SkillGems CraftingLevel (the
Uncut Support Gem level that can cut it; 0: cannot be cut, a lineage or quest support) and Tier, the type expressions
AllowedActiveSkillTypes, AddedActiveSkillTypes and ExcludedActiveSkillTypes (ActiveSkillType Ids; "AND", "OR" and "NOT"
are postfix operators), SupportsGemsOnly, IgnoreMinionTypes, SupportGems IsLineage ("lineage", only when
set) and, per gem level, [level, GEPL CostMultiplier, {stat Id:
value}]: the StatSet's constant stats, the level's additional stats, and each implicit stat as 1; and as a fourth value
GEPL ReservationMultiplier (percent) where it is not 100 (Hulking Minions 130), or where a cooldown follows it: GEPL
Cooldown (ms) and StoredUses, for the ten supports that give their skill one (Burst Nova 4000 and 1).
"skills": one entry per non-support gem: its BaseItemTypes row, the ActiveSkills ActiveSkillTypes and
MinionActiveSkillTypes (Ids), and GrantedEffects CannotBeSupported.

The server (Poe2Supports, SupportsPoe2) applies the stats it knows and refuses a support the expressions reject.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

OUT = os.path.join(REPO, "data", "poe2", "supports.json")
PREFIXES = ("Metadata/Items/Gems/", "Metadata/Items/Gem/")
GEM_PATHS = tuple(p.casefold() for p in PREFIXES)


def main():
    bases, gems, effects = dat.table("BaseItemTypes"), dat.table("SkillGems"), dat.table("GrantedEffects")
    gem_effects, active = dat.table("GemEffects"), dat.table("ActiveSkills")
    types = [t["Id"] for t in dat.table("ActiveSkillType")]
    stat_ids = [s["Id"] for s in dat.table("Stats")]
    stat_sets = dat.table("GrantedEffectStatSets")
    lineage = {s["SkillGem"] for s in dat.table("SupportGems") if s["IsLineage"]}
    # Where a player gets a support no uncut gem becomes: the lineage gems of the currency exchange, the rewards of the Expedition recipes.
    source = {**{r["Reward"]: "expedition" for r in dat.table("Expedition2Recipes")}, **{r["Item"]: "exchange" for r in dat.table("CurrencyExchange")}}
    # The limits of the client's socket check (0x1405383a0). SupportGems' second column (+0x10): 0 asks for no attribute (0x14290c0e0);
    # its last bool (+0x5d): one per character (0x140535bb9). The tag's hash 0x424e9f87 is "runeforged".
    rules = {s["SkillGem"]: s for s in dat.table("SupportGems")}
    families = [f["Id"] for f in dat.table("SupportGemFamily")]
    kalguuran = next(t["_row"] for t in dat.table("Tags") if t["Id"] == "runeforged")

    def limits(gem, base):
        rule, out = rules.get(gem["_row"]), {}
        if rule is None:
            return out
        if rule["_1"] and gem["GemColour"] in (1, 2, 3):
            out["attribute"] = gem["GemColour"]
        if rule["Family"]:
            out["family"] = [families[f] for f in rule["Family"]]
        if rule["_8"]:
            out["oncePerCharacter"] = True
        if kalguuran in (base["Tags"] or []):
            out["kalguuran"] = True
        return out

    per_set = {}
    for r in dat.table("GrantedEffectStatSetsPerLevel"):
        per_set[(r["StatSet"], r["GemLevel"])] = r
    gepl = {}
    for r in dat.table("GrantedEffectsPerLevel"):
        gepl.setdefault(r["GrantedEffect"], {})[r["Level"]] = r

    def names(rows):
        return [types[t] for t in rows or []]

    requirements = dat.table("ActiveSkillWeaponRequirement")

    def effect_types(e):
        skill = active[e["ActiveSkill"]] if e["ActiveSkill"] is not None else None
        return {"effect": e["Id"], "types": names(skill and skill["ActiveSkillTypes"]) + names(e["AddedActiveSkillTypes"]),
                "minionTypes": names(skill and skill["MinionActiveSkillTypes"]) + names(e["AddedMinionActiveSkillTypes"]),
                "cannotBeSupported": bool(e["CannotBeSupported"]),
                **({"weapons": requirements[skill["WeaponRequirements"]]["WieldableClasses"] or []} if skill and skill["WeaponRequirements"] is not None else {})}

    supports, skills = [], []
    for g in gems:
        base = bases[g["BaseItemType"]]
        if not base["Id"].casefold().startswith(GEM_PATHS) or not g["GemEffects"]:
            continue
        fx = gem_effects[g["GemEffects"][0]]
        if fx["GrantedEffect"] is None:
            continue
        e = effects[fx["GrantedEffect"]]
        if not e["IsSupport"]:
            # The client asks the gem's effect and then each of its AdditionalGrantedEffects (0x142b62fd0): "more".
            more = [effect_types(effects[x]) for x in fx["AdditionalGrantedEffects"] or [] if not effects[x]["IsSupport"]]
            skills.append({"row": base["_row"], **effect_types(e), **({"more": more} if more else {})})
            continue
        st = stat_sets[e["StatSet"]]
        constant = {stat_ids[k]: v for k, v in zip(st["ConstantStats"] or [], st["ConstantStatsValues"] or [])}
        implicit = {stat_ids[k]: 1 for k in st["ImplicitStats"] or []}
        levels = []
        for level, row in sorted(gepl.get(e["_row"], {}).items()):
            r = per_set.get((e["StatSet"], level))
            added = {stat_ids[k]: v for k, v in zip(r["AdditionalStats"] or [], r["AdditionalStatsValues"] or [])} if r else {}
            levels.append([level, row["CostMultiplier"] or 100, {**implicit, **constant, **added}]
                          + ([row["ReservationMultiplier"]] if row["ReservationMultiplier"] != 100 or row["Cooldown"] else [])
                          + ([row["Cooldown"], row["StoredUses"]] if row["Cooldown"] else []))
        if not levels:
            continue
        supports.append({"row": base["_row"], "name": base["Name"], "effect": e["Id"],
                         "craftingLevel": g["CraftingLevel"], "tier": g["Tier"],
                         "allowed": names(e["AllowedActiveSkillTypes"]), "added": names(e["AddedActiveSkillTypes"]),
                         "excluded": names(e["ExcludedActiveSkillTypes"]),
                         "gemsOnly": bool(e["SupportsGemsOnly"]), "ignoreMinionTypes": bool(e["IgnoreMinionTypes"]),
                         **({"lineage": True} if g["_row"] in lineage else {}), **limits(g, base),
                         **({"source": source[base["_row"]]} if not g["CraftingLevel"] and base["_row"] in source else {}),
                         **({"weapons": e["SupportWeaponRestrictions"]} if e["SupportWeaponRestrictions"] else {}),
                         "levels": levels})
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        f.write('{"supports":[\n' + ",\n".join(" " + json.dumps(s, separators=(",", ":"), ensure_ascii=False) for s in supports)
                + '\n],"skills":[\n' + ",\n".join(" " + json.dumps(s, separators=(",", ":")) for s in skills)
                + '\n],"kalguuranLimits":' + json.dumps([[r["Level"], r["SupportCount"]] for r in dat.table("KalguuranSupportGemLimitPerLevel")]) + "}\n")
    print(f"{len(supports)} supports, {len(skills)} skills -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    dat.refuse_arguments(__doc__)
    main()
