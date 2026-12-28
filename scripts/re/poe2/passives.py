"""Writes data/poe2/passives.json: the PoE2 passive skill tree's nodes with their stats (PORTING-POE2.md, wave 28).

    python scripts/re/poe2/passives.py ["G:/SteamLibrary/steamapps/common/Path of Exile 2/Bundles2"]

One entry per PassiveSkills row with a PassiveSkillGraphId (the id the client allocates with C->S 0x3c and the server
lists in S->C 0x3a): the graph id, the row's Id and Name, its stats as [Stats Id, client key (Stats row + 1), value]
(StatNValue goes with the N-th entry of Stats), SkillPointsGranted, and whether it is a keystone, a notable, an
attribute node (the +5 attribute of the player's choice) or a jewel socket. The server adds the stats of the allocated
nodes to the player's (Poe2CharacterStats) and sends them in its Stats component.

"choices" are the graph ids a node must be allocated as one of: the PassiveSkillVariants of its VariantType (every
attribute node's GenericAttribute: Strength, Dexterity, Intelligence; some ascendancy notables). "attributeChoices", on
Traveller's Wisdom, are those of PathfinderAlternateAttribute, which no node has as its type: that notable's stat offers
them on every attribute node.

"grantedGem" is the BaseItemTypes Id of the gem whose skill the node grants (GrantedSkill, a SkillGems row): most of
the ascendancies' skills.

Also writes data/poe2/gold-respec-prices.json from GoldRespecPrices.datc64: [[level, gold], ...], what a refund of one
node costs at each level (the client refuses the refund click when the character's gold is short).

And data/poe2/flat-physical-damage.json from FlatPhysicalDamageValues.datc64: [[skill level, minimum, maximum], ...] of the
scaling type "Standard", what the client's flat_minimum / maximum_physical_damage_from_gem_level (1.0: 0x1427683f0,
0x1427686e0) look up: Hollow Palm Technique's unarmed base damage. They cap the level at the table's last, 40.

Files come from the Steam bundles through scripts/re/poe2/steamdump and are cached in Tools/re/out/poe2 (dat.py).
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

OUT = os.path.join(REPO, "data", "poe2", "passives.json")
PRICES_OUT = os.path.join(REPO, "data", "poe2", "gold-respec-prices.json")
FLAT_DAMAGE_OUT = os.path.join(REPO, "data", "poe2", "flat-physical-damage.json")
EXTRA_ATTRIBUTES = "display_travellers_wisdom_extra_attribute_options"


def main():
    stats = [r["Id"] for r in dat.table("Stats")]
    skills = dat.table("PassiveSkills")
    types = {r["Id"]: r["_row"] for r in dat.table("PassiveSkillVariantTypes")}
    choices = {}
    for v in dat.table("PassiveSkillVariants"):
        choices.setdefault(v["Type"], []).append(skills[v["Variant"]]["PassiveSkillGraphId"])
    gems, items = dat.table("SkillGems"), dat.table("BaseItemTypes")
    rows = []
    for r in skills:
        if r["PassiveSkillGraphId"] is None or r["IsJustIcon"]:
            continue
        values = [r.get(f"Stat{i}Value") or 0 for i in range(1, 8)]
        entry = {"graphId": r["PassiveSkillGraphId"], "id": r["Id"], "name": r["Name"] or "",
                 "stats": [[stats[s], s + 1, values[i] if i < len(values) else 0] for i, s in enumerate(r["Stats"] or [])],
                 "points": r["SkillPointsGranted"] or 0}
        for key, flag in (("keystone", "IsKeystone"), ("notable", "IsNotable"), ("attribute", "IsAttribute"),
                          ("jewelSocket", "IsJewelSocket"), ("ascendancy", "IsAscendancyStartingNode")):
            if r.get(flag):
                entry[key] = True
        if r["Ascendancy"] is not None:
            entry["ascendancyRow"] = r["Ascendancy"]
        if r["VariantType"] is not None:
            entry["choices"] = choices.get(r["VariantType"], [])
        if any(s[0] == EXTRA_ATTRIBUTES for s in entry["stats"]):
            entry["attributeChoices"] = choices.get(types["PathfinderAlternateAttribute"], [])
        if r["GrantedSkill"] is not None:
            entry["grantedGem"] = items[gems[r["GrantedSkill"]]["BaseItemType"]]["Id"]
        elif r["_72"] is not None:
            # The item the node gives (Maligaro's Perfection's arm): the skill it has by itself, and what its implicit mods do.
            # has_incursion_limb only tells the client which limb is replaced.
            for inherent in dat.table("ItemInherentSkills"):
                if inherent["BaseItemType"] == r["_72"] and inherent["SkillsGranted"]:
                    entry["grantedGem"] = items[gems[inherent["SkillsGranted"][0]]["BaseItemType"]]["Id"]
            mods = dat.table("Mods")
            for m in items[r["_72"]]["Implicit_Mods"] or []:
                for k in range(1, 9):
                    s = mods[m].get(f"Stat{k}")
                    if s is not None and stats[s] != "has_incursion_limb":
                        entry["stats"].append([stats[s], s + 1, mods[m][f"Stat{k}Value"][0]])
        rows.append(entry)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        f.write("[\n" + ",\n".join(" " + json.dumps(e, separators=(",", ":"), ensure_ascii=False) for e in rows) + "\n]\n")
    print(f"{len(rows)} nodes -> {OUT}", file=sys.stderr)
    prices = sorted((r["Level"], r["Cost"]) for r in dat.table("GoldRespecPrices"))
    with open(PRICES_OUT, "w", encoding="utf-8") as f:
        f.write("[" + ",".join(f"[{level},{cost}]" for level, cost in prices) + "]\n")
    print(f"{len(prices)} respec prices -> {PRICES_OUT}", file=sys.stderr)
    standard = {r["Id"]: r["_row"] for r in dat.table("AttackSkillDamageScalingType")}["Standard"]
    damage = sorted((r["GemLevel"], r["MinPhys"], r["MaxPhys"]) for r in dat.table("FlatPhysicalDamageValues") if r["ScalingType"] == standard)
    with open(FLAT_DAMAGE_OUT, "w", encoding="utf-8") as f:
        f.write("[" + ",".join(f"[{level},{low},{high}]" for level, low, high in damage) + "]\n")
    print(f"{len(damage)} levels of flat physical damage -> {FLAT_DAMAGE_OUT}", file=sys.stderr)


if __name__ == "__main__":
    dat.refuse_arguments(__doc__)
    main()
