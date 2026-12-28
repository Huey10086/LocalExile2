"""Writes data/poe2/timeless-jewels.json: what the timeless jewels (Heroic Tragedy, Undying Hate) make of the passives in
their radius.

    python scripts/re/poe2/timeless_jewels.py [out.json]
    python scripts/re/poe2/timeless_jewels.py --vectors      the client's own random numbers, for the test (needs unicorn)

- "versions": every AlternateTreeVersions row, by the row offsets the client reads (0x1422c8dc0, build 27491293): whether the
  small attribute (+8) and the other small passives (+9) are replaced, how many additions the attribute (+0xa), the small (+0x12)
  and the notable passives (+0x1a) get, each as [min, max], and the percent of notables replaced (+0x22). The shared schema has
  the names of +0x12 and +0x1a the other way round.
- "skills": AlternatePassiveSkills, the passives that stand in: version, types (1 attribute, 2 small, 3 notable, 4 keystone),
  weight, conqueror (0 any), the additions they get and the jewel revisions they belong to, both as [min, max], and the stats.
- "additions": AlternatePassiveAdditions, the same.
- "extra": AlternateTreeExtraAdditionsFromJewelStats: the jewel's stat, the stat every passive of the type gets by it.

Files come from the Steam bundles through scripts/re/poe2/steamdump and are cached in Tools/re/out/poe2.
"""
import json
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402


def make():
    stats = [r["Id"] for r in dat.table("Stats")]

    def ranges(row, count):
        return [[stats[s], *row[f"Stat{i + 1}"]] for i, s in enumerate(row["Stats"][:count])]

    versions = [{"row": r["_row"], "name": r["ConquerorType"], "attributes": r["SmallAttributeReplaced"], "small": r["SmallNormalPassiveReplaced"],
                 "attributeAdditions": r["SmallAttributePassiveSkillAdditions"], "smallAdditions": r["NotableAdditions"],
                 "notableAdditions": r["SmallNormalPassiveSkillAdditions"], "notableWeight": r["NotableReplacementSpawnWeight"]}
                for r in dat.table("AlternateTreeVersions")]
    skills = [{"id": r["Id"], "version": r["AlternateTreeVersion"], "name": r["Name"], "types": r["PassiveType"], "weight": r["SpawnWeight"],
               "conqueror": r["ConquerorIndex"], "additions": [r["Random"], r["_unknown124"]],
               "revisions": [r["ConquerorVersion"], r["ConquerorSpawnWeight"]], "stats": ranges(r, 6)}
              for r in dat.table("AlternatePassiveSkills")]
    additions = [{"id": r["Id"], "version": r["AlternateTreeVersion"], "types": r["PassiveType"], "weight": r["SpawnWeight"],
                  "conqueror": r["_8"], "stats": ranges(r, 3)} for r in dat.table("AlternatePassiveAdditions")]
    extra = [{"jewel": stats[r["Id"]], "stat": stats[r["Stat"]], "type": r["NodeType"], "version": r["JewelType"]}
             for r in dat.table("AlternateTreeExtraAdditionsFromJewelStats")]
    return {"versions": versions, "skills": skills, "additions": additions, "extra": extra}


def vectors():
    """The client's generator (0x1407a3d30 from three seeds) and its draws in a range (0x14063b190), run as its machine code."""
    import calc_emu as emu
    state, seeds = emu.HEAP + 0x60000, emu.HEAP + 0x60100
    for node, seed in ((3251, 0), (9217, 0), (65535, 8000), (1, 30977)):
        emu.mu.mem_write(state, b"\0" * 32)
        emu.mu.mem_write(seeds, struct.pack("<III", node, seed, 12345))
        emu.call(0x1407a3d30, state, seeds)
        out = [emu.call(0x14063b190, 0, state, lo & 0xffffffff, hi & 0xffffffff)[0] for lo, hi in ((0, 100), (0, 100), (5, 9), (-20, -10), (0, 999999), (1, 1500000000), (0, 1))]
        print(f"        [InlineData({node}, {seed}, new[] {{ {', '.join(map(str, out))} }})]")


def main():
    if "--vectors" in sys.argv:
        return vectors()
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(REPO, "data", "poe2", "timeless-jewels.json")
    made = make()
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        f.write("{" + ",\n".join(f'"{k}":[\n' + ",\n".join(json.dumps(r, separators=(",", ":"), ensure_ascii=False) for r in v) + "\n]" for k, v in made.items()) + "}\n")
    print(", ".join(f"{len(v)} {k}" for k, v in made.items()), "->", out, file=sys.stderr)


if __name__ == "__main__":
    main()
