"""Which finals a player skill's action class reads from the skill's record that Poe2ActionStatReads100 does not have (client
build 27643583, 1.0.1).

    python scripts/re/poe2/action_finals.py            writes src/GameServer.Core/World/Poe2ActionFinals101.cs
    python scripts/re/poe2/action_finals.py --all      prints every such final instead, built or not (POE2_EXE, POE2_BUNDLES)

A final is a stat the client works out of a skill's own (the number of Spearfield's spears of its radius and spacing). It works
none out from the record, so a record without it reads 0: no spears are drawn. Found as action_stat_reads.py finds its stats,
by the calculator of each stat the class reads. Written are only those Poe2SkillRecordStats.Final makes (BUILT).
"""
import collections
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import action_stat_reads as reads_of  # noqa: E402
import dat  # noqa: E402

REGISTER = 0x141c357e0   # action_stat_reads.REGISTER in this build
OUT = os.path.join(reads_of.ROOT, "src/GameServer.Core/World/Poe2ActionFinals101.cs")
BUILT = {
    "spear_wall_num_spears",                                # 0x14280e1f0: 10 x the final radius / spear_wall_cm_per_spear
    "virtual_fungal_terrain_number_of_mushrooms_per_use",   # 0x142810310: a limit
    "number_of_allowed_bone_storm_projectiles",             # 0x142776d50: its base
    "virtual_vine_arrow_pod_limit",                         # 0x14280f730: a limit
    "virtual_geyser_limit",                                 # 0x14280edb0: a limit
    "solar_orb_pulse_frequency_ms",
    "active_skill_area_of_effect_radius", "active_skill_base_area_of_effect_radius",
    "buff_effect_duration",
    "unleash_the_elements_trigger_frequency_ms",            # 0x1427d5ab0: its base / (1 + its increase)
    "skill_summons_totems", "number_of_totems_allowed",     # 0x1427df8d0, 0x142780ac0: non_modifiable_totem_limit first
}


# Read from the record by the code all projectiles share (0x141d091b0): a skill's record has them where its main set does.
PROJECTILE = ("number_of_additional_chains_to_add_after_hitting_the_first_poisoned_target", "projectiles_can_chain_off_to_a_random_direction")
# Read by the object a skill's projectile is: Pestilent Volley's knife (0x141fabb00, 0x141fabde0).
OBJECT = {"PestilentVolleyPlayer": ("skill_detonation_time", "active_skill_area_of_effect_radius", "active_skill_base_area_of_effect_radius",
                                    "pestilent_volley_explosion_radius_+_if_target_poisoned"),
          # The action a Storm Lance's flight starts for the lodged spear (0x141fa8b40, 0x141fa92b0, 0x141fa81f0). It adds the frequency to
          # its timer until that is above 0: without one in the record the client never leaves the loop (deadlock of its simulation).
          "StormLancePlayer": ("skill_effect_duration", "overcharged_spear_base_frequency_ms", "overcharged_spear_detonated_duration_ms",
                               "overcharged_spear_detonate_number_of_beams", "active_skill_area_of_effect_radius", "active_skill_base_area_of_effect_radius",
                               "active_skill_secondary_area_of_effect_radius", "active_skill_base_secondary_area_of_effect_radius")}


def finals():
    """{effect id: [(final, the gem's stats it is made of)]}, without what the other table has."""
    reads_of.REGISTER = REGISTER
    names, registry = reads_of.names, reads_of.registry()
    text = open(os.path.join(reads_of.ROOT, "src/GameServer.Core/World/Poe2ActionStatReads100.cs"), encoding="utf-8").read()
    have = collections.defaultdict(set)
    for m in re.finditer(r'\["(\w+)"\] = \[(.*?)\],', text):
        have[m[1]] |= set(re.findall(r'"([^"]+)"', m[2]))
    methods = {n: {*reads_of.slots(v), f} for n, (f, v, _) in registry.items()}
    users = collections.Counter(f for fs in methods.values() for f in fs)
    parts, callers = {n: {f for f in fs if users[f] <= reads_of.SHARED} for n, fs in methods.items()}, collections.defaultdict(set)
    last = {n: set(fs) for n, fs in parts.items()}
    for _ in range(reads_of.DEPTH):
        called = {n: {c for f in fs for c in reads_of.calls(f)} for n, fs in last.items()}
        for n, fs in called.items():
            for c in fs:
                callers[c].add(n)
        last = {n: {c for c in fs if len(callers[c]) <= reads_of.SHARED} - parts[n] for n, fs in called.items()}
        for n, fs in last.items():
            parts[n] |= fs
    action = {v: r["Id"] for r in dat.table("ActionTypes") for v in (r["_1"],)}
    gems = json.load(open(os.path.join(reads_of.ROOT, "data/poe2/gems.json"), encoding="utf-8-sig"))["skills"]
    out = {}
    for g in gems:
        e = g.get("effect") or {}
        name = action.get(e.get("action"))
        if g["kind"] == "support" or "DNT" in g["name"] or not e.get("sets") or name not in parts or e["id"] in out:
            continue
        main = e["sets"][0]
        has = {*main["flags"], *main["stats"]} | {k for lv in g["levels"] for s in lv[3].get("sets", []) if s["set"] == 0 for k in s["stats"]}
        found = []
        for key in set().union(*[reads_of.reads(f) for f in parts[name]]):
            if names[key - 1] in have[e["id"]]:
                continue
            by, todo, done = set(), [key], set()
            while todo:
                k = todo.pop()
                if k in done or len(done) > 60:
                    continue
                done.add(k)
                if names[k - 1] in has:
                    by.add(names[k - 1])
                todo += reads_of.inputs(k)
            if by:
                found.append((names[key - 1], sorted(by)))
        found += [(n, [n]) for n in PROJECTILE if n in has and n not in have[e["id"]]]
        found += [(n, [n]) for n in OBJECT.get(e["id"], ()) if n not in have[e["id"]] and n not in dict(found)]
        if found:
            out[e["id"]] = sorted(found)
    return out


def main():
    found = finals()
    if "--all" in sys.argv:
        for e, fs in sorted(found.items()):
            print(e, "; ".join(f"{n} < {', '.join(by)}" for n, by in fs))
        return
    kept = {e: ns for e, fs in found.items() if (ns := [n for n, _ in fs if n in BUILT or n in PROJECTILE or n in OBJECT.get(e, ())])}
    lines = ["namespace GameServer.Core.World;", "",
             "/// <summary>Generated by scripts/re/poe2/action_finals.py from the client of build 27643583; do not edit. Per skill the finals",
             "/// its action class reads from the record that <see cref=\"Poe2ActionStatReads100\"/> does not have. Keys of 1.0.1.</summary>",
             "public static class Poe2ActionFinals101", "{", "    public static readonly IReadOnlyDictionary<string, uint> Keys = new Dictionary<string, uint>", "    {"]
    lines += [f'        ["{n}"] = {hex(reads_of.names.index(n) + 1)},' for n in sorted({n for ns in kept.values() for n in ns})]
    lines += ["    };", "", "    public static readonly IReadOnlyDictionary<string, string[]> ByEffect = new Dictionary<string, string[]>", "    {"]
    lines += [f'        ["{e}"] = [{", ".join(chr(34) + n + chr(34) for n in ns)}],' for e, ns in sorted(kept.items())]
    lines += ["    };", "}", ""]
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines))
    print(f"{len(kept)} skills")


if __name__ == "__main__":
    main()
