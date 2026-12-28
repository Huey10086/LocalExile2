"""Dumps the client's stat calculator registry (Steam build 26744644): every virtual stat the client computes itself,
with its calculator function and the stats it depends on (Agents/docs/poe2-offence-calc.md, "The calculator registry").

Each registration is a small function that loads the stat key into edx, the calculator into r8 and a span of
dependency keys (begin, end) into r9, and calls the registrar 0x1422074d0 (4492 direct call sites). This script runs
every such function under unicorn with the registrar hooked and writes what it was given.

    python scripts/re/poe2/stat_calculators.py [--out file.json] [--grep substring]

Without --out it prints one line per calculator: key, name, calculator, dependencies. Needs unicorn, capstone, numpy,
pefile; POE2_EXE is the unpatched exe, POE2_BUNDLES the Steam Bundles2 folder (for the stat names).
"""
import json
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
if not os.environ.get('POE2_EXE'):
    sys.exit('set POE2_EXE to the unpatched PathOfExileSteam.exe')
import numpy as np  # noqa: E402
import pefile  # noqa: E402
from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE, UcError  # noqa: E402
from unicorn.x86_const import UC_X86_REG_RAX, UC_X86_REG_RSP, UC_X86_REG_RIP, UC_X86_REG_EDX, UC_X86_REG_R8, UC_X86_REG_R9  # noqa: E402

import dat  # noqa: E402
from pe2 import BASE, EXE, _text, _tv, _tvs, func_bounds  # noqa: E402

REGISTRAR = 0x1422074d0


def sites(target):
    n = _tvs - 5
    e8 = np.nonzero(_text[:n] == 0xE8)[0]
    rel = (_text[e8 + 1].astype(np.int64) | _text[e8 + 2].astype(np.int64) << 8 | _text[e8 + 3].astype(np.int64) << 16
           | _text[e8 + 4].astype(np.int64) << 24)
    rel = np.where(rel >= 1 << 31, rel - (1 << 32), rel)
    dst = BASE + _tv + e8 + 5 + rel
    return [BASE + _tv + int(e8[i]) for i in np.nonzero(dst == target)[0]]


def emulator():
    pe = pefile.PE(EXE, fast_load=True)
    mu = Uc(UC_ARCH_X86, UC_MODE_64)
    mu.mem_map(BASE, (pe.OPTIONAL_HEADER.SizeOfImage + 0xfff) & ~0xfff)
    mu.mem_write(BASE, pe.header)
    for s in pe.sections:
        d = s.get_data()
        mu.mem_write(BASE + s.VirtualAddress, d[:max(0, min(len(d), s.Misc_VirtualSize or len(d)))])
    return mu


STACK, RET = 0x10000000, 0x30000000


def registry():
    mu = emulator()
    mu.mem_map(STACK, 0x100000)
    mu.mem_map(RET, 0x1000)
    mu.mem_write(RET, b'\xc3')
    found = []
    current = {}

    def ret0(uc):
        sp = uc.reg_read(UC_X86_REG_RSP)
        uc.reg_write(UC_X86_REG_RAX, 0)
        uc.reg_write(UC_X86_REG_RIP, struct.unpack('<Q', uc.mem_read(sp, 8))[0])
        uc.reg_write(UC_X86_REG_RSP, sp + 8)

    def hook(uc, address, size, _):
        if address == REGISTRAR:
            key = uc.reg_read(UC_X86_REG_EDX) & 0xffffffff
            fn = uc.reg_read(UC_X86_REG_R8)
            span = uc.reg_read(UC_X86_REG_R9)
            deps = []
            try:
                b, e = struct.unpack('<QQ', uc.mem_read(span, 16))
                if 0 <= e - b <= 0x1000 and (e - b) % 4 == 0:
                    deps = list(struct.unpack(f'<{(e - b) // 4}I', uc.mem_read(b, e - b)))
            except UcError:
                pass
            found.append({'key': key, 'calculator': fn, 'deps': deps, 'registeredAt': current['fn']})
            ret0(uc)
        elif not (current['lo'] <= address < current['hi']) and address != RET:
            ret0(uc)   # anything else the registration calls (guards, atexit): skipped

    mu.hook_add(UC_HOOK_CODE, hook)
    funcs = sorted({func_bounds(s) for s in sites(REGISTRAR) if func_bounds(s)})
    for lo, hi in funcs:
        current.update(fn=lo, lo=lo, hi=hi)
        sp = STACK + 0x80000
        mu.mem_write(sp, struct.pack('<Q', RET))
        mu.reg_write(UC_X86_REG_RSP, sp)
        try:
            mu.emu_start(lo, RET, timeout=1_000_000, count=100_000)
        except UcError as ex:
            print(f'{lo:x}: {ex}', file=sys.stderr)
    return found


def main():
    args = sys.argv[1:]
    out = args[args.index('--out') + 1] if '--out' in args else None
    grep = args[args.index('--grep') + 1] if '--grep' in args else None
    stats = [r['Id'] for r in dat.table('Stats')]

    def name(k):
        return stats[k - 1] if 0 < k <= len(stats) else f'?{k:#x}'

    rows = []
    for r in registry():
        rows.append({'key': r['key'], 'name': name(r['key']), 'calculator': f"0x{r['calculator']:x}",
                     'registeredAt': f"0x{r['registeredAt']:x}", 'deps': [name(d) for d in r['deps']]})
    rows.sort(key=lambda r: r['key'])
    if out:
        json.dump(rows, open(out, 'w', encoding='utf-8'), indent=1)
        print(f'{out}: {len(rows)} calculators')
        return
    for r in rows:
        if grep and grep not in r['name']:
            continue
        print(f"{r['key']:#06x} {r['name']} {r['calculator']} (at {r['registeredAt']}) <- {', '.join(r['deps'])}")


if __name__ == '__main__':
    main()
