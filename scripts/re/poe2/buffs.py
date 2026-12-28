"""Writes data/poe2/buffs.json: PoE2's BuffDefinitions rows as the S->C 0x1eb add-buff message needs them (K0's skill
engine; InstanceBuffsPoe2, Poe2Buffs).

    python scripts/re/poe2/buffs.py
    python scripts/re/poe2/buffs.py --lists     # after a client update: measure buff-lists.json again (POE2_EXE)
    python scripts/re/poe2/buffs.py --lists-only FILE    # the same, into FILE alone (install_data.py --buff-lists)

{"client": the client the lists were measured on, "checked": the rows whose need is known (all, or nothing is written), "rows": [...]}:
the server withholds every buff with an implementation when the first two do not fit (Poe2Buffs.Load). One entry per row: "id", "row" (what 0x1eb sends), "invisible", "visual" (BuffVisuals row), "values" (how many u32
values 0x1eb must carry: the GrantedStats count when the row's bool at +0x7c, the schema's IsRecovery, is set, else 0),
"extra" (the row's bool at +0xfe: 0x1eb then carries one more u16), "stats" (the row's Stats by Stats Id, what the
buff grants), "implementation" (BuffDefinitions.Implementation) and "list" (how many u32s of 0x1eb's trailing list the
client's object for that implementation needs, from buff-lists.json; 0 when it reads none, null when no
length makes it safe), "category" (BuffDefinitions.BuffCategory: 1 a buff, 2 a debuff, 3 charges, 4 flasks ...). The reader 0x141f7a960 (build 26744644) reads exactly these. After a client update run it once with --lists and
POE2_EXE set: that measures buff-lists.json anew (buff_impls.py), and put its "client" into Poe2Buffs.Client. A buff-lists.json that
does not fit the installed client is an error: zeros in its place turn the crash guard off. Files come from the Steam
bundles through steamdump, cached in Tools/re/out/poe2.
"""
import hashlib
import json
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import dat  # noqa: E402

OUT = os.path.join(REPO, "data", "poe2", "buffs.json")
# Implementation -> how many u32s its object reads, found by buff_impls.py in the client's code: kept here so that making
# buffs.json needs neither the exe nor a disassembler. --lists measures them again (after a client update).
# {"client", "definitions": of BuffDefinitions.datc64, "none": the implementations that were looked at and need no list, "lists": the others}.
LISTS = os.path.join(HERE, "buff-lists.json")
STALE = "Measure it on this client: buffs.py --lists with POE2_EXE set (buff_impls.py). Nothing was written."


EXTRA = "_43"   # the unnamed bool at +0xfe, the third of the four after ConditionStats


def client_of(exe):
    """The build of a client: its linker's time and image size, which a patched copy keeps. None without the file."""
    if not os.path.isfile(exe):
        return None
    with open(exe, "rb") as f:
        head = f.read(4096)
    pe = struct.unpack_from("<I", head, 0x3c)[0]
    return f"{struct.unpack_from('<I', head, pe + 8)[0]:x}-{struct.unpack_from('<I', head, pe + 24 + 56)[0]:x}"


def load_lists(definitions):
    """({implementation: its need}, client) of buff-lists.json, when it was measured on the installed client."""
    made = json.load(open(LISTS, encoding="utf-8"))
    if not isinstance(made.get("lists"), dict) or not made["lists"] or not made.get("none") or not made.get("client"):
        raise SystemExit(f"{LISTS} does not say which client and implementations it was measured on. {STALE}")
    if made.get("definitions") != definitions:
        raise SystemExit(f"{LISTS} was measured with other buff definitions than those of {dat.BUNDLES}. {STALE}")
    installed = client_of(os.path.join(os.path.dirname(os.path.abspath(dat.BUNDLES)), "PathOfExileSteam.exe"))
    if installed and installed != made["client"]:
        raise SystemExit(f"{LISTS} was measured on client {made['client']}, installed is {installed}. {STALE}")
    return {**dict.fromkeys(made["none"], 0), **made["lists"]}, made["client"]


def measured(names):
    """({implementation: its need}, client) from the client's code (POE2_EXE), for these implementations. The client must
    be the one the bundles belong to."""
    import buff_impls
    import pe2
    client = client_of(pe2.EXE)
    installed = client_of(os.path.join(os.path.dirname(os.path.abspath(dat.BUNDLES)), "PathOfExileSteam.exe"))
    if installed and installed != client:
        raise SystemExit(f"POE2_EXE is client {client}, the bundles belong to {installed}. Nothing was written.")
    regs = buff_impls.registrations()
    lists = {name: buff_impls.needs(name, regs) for name in sorted(names)}
    if not any(lists.values()):
        raise SystemExit("No implementation reads a list: buff_impls.py does not fit this client. Nothing was written.")
    return lists, client


def definitions(rows, stat_ids, lists):
    """buffs.json's entries for BuffDefinitions rows, with each implementation's need from lists (None: no length makes it
    safe, or it is not in them; the server never sends such a buff)."""
    out = []
    for r in rows:
        impl = r["Implementation"] or ""
        out.append({"id": r["Id"], "row": r["_row"], "invisible": bool(r["Invisible"]), "visual": r["BuffVisual"],
                    "values": len(r["GrantedStats"] or []) if r["IsRecovery"] else 0, "extra": bool(r[EXTRA]),
                    "stats": [stat_ids[k] for k in r["Stats"] or []], "implementation": impl,
                    "list": lists.get(impl) if impl else 0,
                    "category": r["BuffCategory"]})
    return out


def main():
    rows = dat.table("BuffDefinitions")
    stat_ids = [s["Id"] for s in dat.table("Stats")]
    raw = open(dat.cached("Data/Balance/BuffDefinitions.datc64"), "rb").read()
    only = sys.argv[sys.argv.index("--lists-only") + 1] if "--lists-only" in sys.argv else None
    measure = only or "--lists" in sys.argv
    stamp = hashlib.sha256(raw).hexdigest()[:16]
    names = {r["Implementation"] for r in rows if r["Implementation"]}
    if measure:
        lists, client = measured(names)
    else:
        lists, client = load_lists(stamp)
    unknown = sorted(names - lists.keys())
    if unknown:
        raise SystemExit(f"{LISTS} has nothing about {', '.join(unknown[:5])} ({len(unknown)} implementations). {STALE}")
    out = definitions(rows, stat_ids, lists)
    if measure:
        with open(only or LISTS, "w", encoding="utf-8", newline="\n") as f:
            json.dump({"client": client, "definitions": stamp, "none": [k for k, v in sorted(lists.items()) if v == 0],
                       "lists": {k: v for k, v in sorted(lists.items()) if v != 0}}, f, indent=1)
            f.write("\n")
    if only:
        print(f"{len(names)} implementations of client {client} -> {only}", file=sys.stderr)
        return
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        f.write(f'{{"client":"{client}","checked":{len(out)},"rows":[\n'
                + ",\n".join(" " + json.dumps(b, separators=(",", ":"), ensure_ascii=False) for b in out) + "\n]}\n")
    print(f"{len(out)} buffs -> {OUT}", file=sys.stderr)


if __name__ == "__main__":
    main()
