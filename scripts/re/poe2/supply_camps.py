"""Writes data/poe2/supply-camps.json: the monster packs of the Conquerors league's camps in the campaign areas.

    python scripts/re/poe2/supply_camps.py

- areas: ConquerorsHumanPacksPerArea by area: "guards" (_1) and "natives" (_2), each a MonsterPacks row as monster_varieties.py's
  pack_row writes it, or null. That a supply camp (GenericGuardWerewolfSpawner) brings both packs of its area's row is inferred, from
  three camps recorded on the official server (2026-12-27, 1.0.1): the Mud Burrow's row has no guards and there were none, the
  Grelwood's and the Red Vale's have, and all kinds and numbers are the rows'.
- skeletonCamp: the rows conq-skeletonguardcamp-guards and conq-skeletonguardcamp-skeletons, for the Red Vale's
  G1_5SkeletonCountGuardCamp. No table links them: by their names and the one camp recorded.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import dat  # noqa: E402
import monster_varieties  # noqa: E402

OUT = os.path.join(dat.REPO, "data", "poe2", "supply-camps.json")


def camps(rows, packs, areas, pack):
    """{area id: {"guards", "natives"}} of the ConquerorsHumanPacksPerArea rows; pack(i) is the MonsterPacks row i as written."""
    def of(i):
        return pack(i) if i is not None and 0 <= i < len(packs) else None
    out = {}
    for r in rows:
        if r["_0"] is not None and (r["_1"] is not None or r["_2"] is not None):
            out[areas[r["_0"]]["Id"]] = {"guards": of(r["_1"]), "natives": of(r["_2"])}
    return out


def main():
    columns, packs = dat.table("MonsterVarieties"), dat.table("MonsterPacks")
    entries = monster_varieties.pack_entries(columns)

    def pack(i):
        row = monster_varieties.pack_row(packs[i], entries.get(i, []), columns, 1)
        return row if monster_varieties.places_monsters(row) else None

    named = {r["Id"]: i for i, r in enumerate(packs)}
    areas = camps(dat.table("ConquerorsHumanPacksPerArea"), packs, dat.table("WorldAreas"), pack)
    skeletons = {"guards": pack(named["conq-skeletonguardcamp-guards"]), "natives": pack(named["conq-skeletonguardcamp-skeletons"])}
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump({"areas": areas, "skeletonCamp": skeletons}, f, separators=(",", ":"))
    print(f"{len(areas)} areas -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
