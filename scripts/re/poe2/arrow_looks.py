"""Writes data/poe2/arrow-looks.json: the arrow the model holds beside a bow.

    python scripts/re/poe2/arrow_looks.py

The 1.0 client's function that dresses a model from inventories (0x142b85980, build 27491293) puts an arrow in the off
hand's visual slot beside a bow: the row of Data/Balance/ArrowSpearOverrides whose first column is the look of the
quiver, else that of the bow, else the table's first row; the arrow is the ItemVisualIdentity (+0x30) of the row's
ProjectileOverrides. A row whose ProjectileOverrides has no ItemVisualIdentity (the spears) gives no arrow and is left out.

{"default": HASH16 of the first row's arrow, "arrows": {"<HASH16 of the look>": HASH16 of its arrow},
 "rows": {"<HASH16 of the look>": its ProjectileOverrides row, which an arrow in the ground (Lightning Rod's) is drawn by}}
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

OUT = os.environ.get("POE2_ARROW_LOOKS_OUT") or os.path.join(REPO, "data", "poe2", "arrow-looks.json")


def main():
    identity = [r["HASH16"] for r in dat.table("ItemVisualIdentity")]
    overrides = [r["ItemVisualIdentity"] for r in dat.table("ProjectileOverrides")]
    rows = [(identity[r["ItemVisual"]], overrides[r["Override"]], r["Override"]) for r in dat.table("ArrowSpearOverride")]
    arrows = {str(look): identity[arrow] for look, arrow, _ in rows if arrow is not None}
    grounded = {str(look): row for look, arrow, row in rows if arrow is not None}
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"default": identity[rows[0][1]], "arrows": arrows, "rows": grounded}, f, indent=0)
        f.write("\n")
    print(f"{len(arrows)} looks with an arrow of {len(rows)} -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    dat.refuse_arguments(__doc__)
    main()
