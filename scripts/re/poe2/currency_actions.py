"""The client's use checks of the currencies (build 27491293): every CurrencyItems action it registers, its class's virtual
functions, and the ClientStrings its check can answer with. The check runs before the client sends UseItemOn (0x8f), so
it says what an item may be used on; the server applies the same rules.

    python scripts/re/poe2/currency_actions.py [action ...]        (POE2_EXE, POE2_BUNDLES)

An action is a static object: its constructor 0x14214a790 gets the action's name, then the class's vtable is stored.
Slot 0 is the check. The errors are the immediates in the check (and, one level down, in the functions only checks
call) that name a ClientStrings row, counted from 1 (0: no error); the order is the code's.
"""
import re
import struct
import sys

import dat
import pe2
from pe2 import disasm, func_bounds, read

REGISTER = 0x14214a790
SLOTS = 7


def text(addr):
    raw = pe2.data[pe2.off(addr):pe2.off(addr) + 200]
    return raw.decode("utf-16le", errors="ignore").split("\0")[0]


def actions():
    """{action: (object, vtable)}"""
    import numpy as np
    from pe2 import BASE, _text, _tv, _tvs
    n = _tvs - 5
    e8 = np.nonzero(_text[:n] == 0xE8)[0]
    rel = _text[e8 + 1].astype(np.int64) | _text[e8 + 2].astype(np.int64) << 8 | _text[e8 + 3].astype(np.int64) << 16 | _text[e8 + 4].astype(np.int64) << 24
    rel = np.where(rel >= 1 << 31, rel - (1 << 32), rel)
    out = {}
    for i in np.nonzero(BASE + _tv + e8 + 5 + rel == REGISTER)[0]:
        bounds = func_bounds(BASE + _tv + int(e8[i]))
        leas = []
        for insn in disasm(*bounds):
            m = re.match(r"(\w+), \[rip ([+-]) (0x[0-9a-f]+)\]", insn.op_str) if insn.mnemonic == "lea" else None
            if m:
                leas.append((m[1], insn.address + insn.size + int(m[3], 16) * (1 if m[2] == "+" else -1)))
        name = next((text(a) for r, a in leas if r == "rdx"), None)
        obj = next((a for r, a in leas if r == "rcx"), None)
        table = next((a for r, a in leas if r == "rax"), None)
        out[name] = (obj, table)
    return out


def errors_of(addr, rows, depth=1, seen=None):
    seen = seen if seen is not None else set()
    bounds = func_bounds(addr)
    if addr in seen or not bounds:
        return []
    seen.add(addr)
    found = []
    for insn in disasm(*bounds):
        m = re.match(r"(?:e|r)\w+, (0x[0-9a-f]+)$", insn.op_str) if insn.mnemonic == "mov" else None
        if m and 0x500 <= int(m[1], 16) <= len(rows) and int(m[1], 16) not in found:
            found.append(int(m[1], 16))
        if depth and insn.mnemonic in ("call", "jmp") and insn.op_str.startswith("0x14"):
            callee = int(insn.op_str, 16)
            if 0x142100000 <= callee < 0x142300000:
                found += [e for e in errors_of(callee, rows, depth - 1, seen) if e not in found]
    return found


def main():
    rows = dat.table("ClientStrings")
    wanted = sys.argv[1:]
    for name, (obj, table) in sorted(actions().items(), key=lambda p: str(p[0])):
        if wanted and name not in wanted:
            continue
        slots = struct.unpack(f"<{SLOTS}Q", read(table, 8 * SLOTS)) if table else ()
        print(f"{name}  vtable {table or 0:x}  " + " ".join(f"{s:x}" for s in slots))
        for e in errors_of(slots[0], rows) if slots else []:
            print(f"    {e:#x} {rows[e - 1]['Id']}: {rows[e - 1]['Text']}")


if __name__ == "__main__":
    main()
