"""Writes data/poe2/monster-resistances.json: the resistances each PoE2 monster variety has of its own.

    python scripts/re/poe2/monster_resistances.py

MonsterVarieties MonsterType -> MonsterTypes MonsterResistances -> MonsterResistances. A MonsterResistances row (1.0: 0x208 bytes)
has for fire, cold, lightning and chaos four pairs of lists: values, and the levels they stand at. The pairs are taken as the
rarities normal, magic, rare and unique. That is inferred: Path of Building names them so, and only the fourth changes with the
level (MajorFireResist: 75 / 60 / 50 / 30, 30, 50, 90 at levels 0, 45, 64, 76); the client only loads the table.

{"rows": {row Id: [element][rarity] -> [[level, value], ...]}, "monsters": {variety Id: [row Ids]}}, for every variety that names a
row with a value. Its rows add up (Poe2MonsterResistances).
POE2_MONSTER_RESISTANCES_OUT writes elsewhere.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

OUT = os.environ.get("POE2_MONSTER_RESISTANCES_OUT") or os.path.join(REPO, "data", "poe2", "monster-resistances.json")
ELEMENTS = ("Fire", "Cold", "Lightning", "Chaos")


def pairs(row):
    """[element][rarity] -> [[level, value], ...], from the 32 lists after the Id in their order in the row."""
    names = list(row)
    lists = names[names.index("Id") + 1:]
    out = []
    for e, element in enumerate(ELEMENTS):
        eight = lists[8 * e:8 * e + 8]
        if eight[0] != element + "1":
            raise SystemExit(f"MonsterResistances: {eight[0]} where {element}1 should be: the schema changed")
        out.append([])
        for p in range(4):
            values, levels = row[eight[2 * p]], row[eight[2 * p + 1]]
            if len(values) != len(levels) or levels != sorted(levels):
                raise SystemExit(f"MonsterResistances {row['Id']} {element} pair {p + 1}: {values} at {levels}")
            out[-1].append([list(x) for x in zip(levels, values)])
    return out


def main():
    table = [dict(r) for r in dat.table("MonsterResistances")]
    types = dat.table("MonsterTypes")
    rows = {r["Id"]: pairs(r) for r in table}
    rows = {k: v for k, v in rows.items() if any(value for element in v for pair in element for _, value in pair)}
    monsters = {}
    for v in dat.table("MonsterVarieties"):
        if v["MonsterType"] is None:
            continue
        own = [table[r]["Id"] for r in types[v["MonsterType"]]["MonsterResistances"] or [] if r is not None]
        if own := [r for r in own if r in rows]:
            monsters[v["Id"]] = own
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        f.write('{"rows": {\n' + ",\n".join(f" {json.dumps(k)}: {json.dumps(v, separators=(',', ':'))}" for k, v in rows.items())
                + '\n},\n"monsters": {\n' + ",\n".join(f" {json.dumps(k)}: {json.dumps(v)}" for k, v in monsters.items()) + "\n}}\n")
    print(f"{len(monsters)} varieties with resistances, {len(rows)} rows -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
