"""Writes data/poe2/unique-jewels.json: the modifiers three unique jewels, a charm and a body armour roll, the affinities of one of them, and what Serpent's Egg hatches into.

    python scripts/re/poe2/unique_jewels.py [another file to write]

- "rolls": the unique's name -> groups [{"min", "max", "mods": [{id, hash, stats [{id, min, max}]}]}]; an item has min to max
  modifiers of each group. Pale Sovereign's Demand: UniqueConquerorJewel*, "Grants a random Lesser Affinity", "... Moderate ...",
  "(0-1) random Greater Affinity". Against the Darkness: two of the Mods rows UniqueJewelRadius* ("[2 Random Jewel Modifiers]"; WEB:
  poe2db lists 25 for it, and the client has 25). Heart of the Well: two prefixes and two suffixes of its own pools (the Mods rows
  UniqueHeartPrefix* and UniqueHeartSuffix*, domain 28; two of each is inferred from copies people show). Rite of Passage: one of the
  nine Spirits (UniqueCharm*Possess1; the row of a random one is of no known item: inferred from the published text, which names
  one Spirit). Morior Invictus: three of the fourteen rows Unique*PerSocketable1 ("[3 Random Socket Modifiers]" is the published
  text). The client has no weights for any of them.
- "hatches": the unique's name -> {"kills", "mods"}: it gets one of the modifiers after so many kills while it is worn. The mods are the
  client's (UniqueHatchedSerpentsEgg*), which has no weights and not the count: WEB, the patch note on poe2db's page of Serpent's Egg,
  "After killing 1000 monsters while the amulet is equipped, it will hatch. Existing items will sadly remain unhatchable."
- "affinities": [{"tier" (AffinityTiers), "number" (what the jewel's ..._affinity_selection stat holds), "id", "type",
  "stats": [[Stats Id, Stats key, value]]}]: the first bonus with one item, the next with the second and so on (KeywordPopups
  AffinityModifier and ModerateGlacialAffinity: "sequentially for each Equipped Item"). Columns of Affinities: AffinityTier,
  _1 the number, _3 the AffinityTypes row, Stat1 .. Stat7, and _11 .. _17 their values.
- "types": AffinityTypes in order: the mod tag, and the two stats that tell the client the count and that it is asked for.
- "tiers": per AffinityTiers row the stat that selects (AffinityStats).
- "modTypes": HASH16 -> the types (bits, by row) of every item modifier whose ImplicitTags have one of those tags.

A key is the Stats row from one, as everywhere on the wire. Flasks, charms and jewels are never equipped (KeywordPopups Equipped),
so their domains (2 and 11) are left out of modTypes.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

OUT = os.path.join(REPO, "data", "poe2", "unique-jewels.json")
# Equipment's own modifiers, and the desecrated, Conqueror and Assassin's ones an equipped item can have.
EQUIPMENT_DOMAINS = {1, 27, 28, 30, 40}
SOVEREIGN = [("UniqueConquerorJewelLesserAffinity1", 1, 1), ("UniqueConquerorJewelModerateAffinity1", 1, 1),
             ("UniqueConquerorJewelGreaterAffinity1", 0, 1)]
EGG, EGG_MODS, EGG_KILLS = "UniqueHatchedSerpentsEgg", 5, 1000
HEART_PREFIX, HEART_SUFFIX, HEART_ROLLS = "UniqueHeartPrefix", "UniqueHeartSuffix", 2
SPIRITS = ["Owl", "Serpent", "Primate", "Bear", "Boar", "Ox", "Wolf", "Stag", "Cat"]
DARKNESS, DARKNESS_MODS, DARKNESS_ROLLS = "UniqueJewelRadius", 25, 2
PER_SOCKET, PER_SOCKET_MODS, PER_SOCKET_ROLLS = "_per_rune_or_soul_core", 14, 3


def main():
    stats, tags, mods = dat.table("Stats"), [r["Id"] for r in dat.table("Tags")], dat.table("Mods")
    by_id = {m["Id"]: m for m in mods}

    def mod(row):
        return {"id": row["Id"], "hash": row["HASH16"],
                "stats": [{"id": stats[row[f"Stat{i}"]]["Id"], "min": row[f"Stat{i}Value"][0], "max": row[f"Stat{i}Value"][1]}
                          for i in range(1, 9) if row[f"Stat{i}"] is not None]}

    darkness = [mod(m) for m in mods if m["Id"].startswith(DARKNESS)]
    if len(darkness) != DARKNESS_MODS:
        raise SystemExit(f"{len(darkness)} modifiers {DARKNESS}*, expected {DARKNESS_MODS}: look at Against the Darkness again")
    egg = [mod(m) for m in mods if m["Id"].startswith(EGG)]
    if len(egg) != EGG_MODS:
        raise SystemExit(f"{len(egg)} modifiers {EGG}*, expected {EGG_MODS}")
    hearts = [[mod(m) for m in mods if m["Id"].startswith(kind)] for kind in (HEART_PREFIX, HEART_SUFFIX)]
    if not all(hearts):
        raise SystemExit("no modifiers of Heart of the Well")
    sockets = [m for m in (mod(m) for m in mods if m["Id"].startswith("Unique")) if m["stats"] and m["stats"][0]["id"].endswith(PER_SOCKET)]
    if len(sockets) != PER_SOCKET_MODS:
        raise SystemExit(f"{len(sockets)} modifiers ...{PER_SOCKET}, expected {PER_SOCKET_MODS}: look at Morior Invictus again")
    types = dat.table("AffinityTypes")
    bit = {r["_0"]: 1 << i for i, r in enumerate(types)}
    affinities = []
    for r in dat.table("Affinities"):
        granted = [[stats[r[f"Stat{i}"]]["Id"], r[f"Stat{i}"] + 1, r[f"_{10 + i}"]] for i in range(1, 8) if r[f"Stat{i}"] is not None]
        affinities.append({"tier": r["AffinityTier"], "number": r["_1"], "id": r["Id"], "type": r["_3"], "stats": granted})
    selects = {r["_1"]: stats[r["_0"]]["Id"] for r in dat.table("AffinityStats")}
    tiers = dat.table("AffinityTiers")
    for i, tier in enumerate(tiers):
        mine = [a for a in affinities if a["tier"] == i]
        if sorted(a["number"] for a in mine) != list(range(1, tier["_2"] + 1)) or any(len(a["stats"]) != tier["_1"] for a in mine):
            raise SystemExit(f"tier {tier['Id']}: not {tier['_2']} affinities of {tier['_1']} bonuses")
    tagged = {str(m["HASH16"]): sum({bit[t] for t in m["ImplicitTags"] if t in bit}) for m in mods if m["Domain"] in EQUIPMENT_DOMAINS}

    def named(row, column):
        return [stats[row[column]]["Id"], row[column] + 1]

    out = {
        "rolls": {"Pale Sovereign's Demand": [{"min": low, "max": high, "mods": [mod(by_id[i])]} for i, low, high in SOVEREIGN],
                  "Against the Darkness": [{"min": DARKNESS_ROLLS, "max": DARKNESS_ROLLS, "mods": darkness}],
                  "Heart of the Well": [{"min": HEART_ROLLS, "max": HEART_ROLLS, "mods": pool} for pool in hearts],
                  "Rite of Passage": [{"min": 1, "max": 1, "mods": [mod(by_id[f"UniqueCharm{s}Possess1"]) for s in SPIRITS]}],
                  "Cursecarver": [{"min": 1, "max": 1, "mods": [mod(by_id[f"Unique{curse}GemLevel1"]) for curse in
                                                                  ("ElementalWeakness", "Vulnerability", "Despair", "Enfeeble", "TemporalChains")]}],
                  "Morior Invictus": [{"min": PER_SOCKET_ROLLS, "max": PER_SOCKET_ROLLS, "mods": sockets}]},
        "hatches": {"Serpent's Egg": {"kills": EGG_KILLS, "mods": egg}},
        "tiers": [selects[i] for i in range(len(tiers))],
        "types": [{"tag": tags[r["_0"]], "count": named(r, "Stat1"), "asked": named(r, "Stat2")} for r in types],
        "affinities": affinities,
        "modTypes": {h: b for h, b in tagged.items() if b},
    }
    path = sys.argv[1] if len(sys.argv) > 1 else OUT
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, separators=(",", ":"), ensure_ascii=False)
        f.write("\n")
    print(f"{len(affinities)} affinities of {len(types)} types, {len(out['modTypes'])} tagged modifiers -> {path}", file=sys.stderr)


if __name__ == "__main__":
    main()
