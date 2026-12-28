"""Disassembles a stat calculator (or any function) with the stat names of the keys it passes in edx, and names the
calculator getters (Agents/docs/poe2-offence-calc.md).

    python scripts/re/poe2/calc_disasm.py <hex va> [...]

The getters, all taking (context, key): 0x1422073c0 the value (cached in the context), 0x142207440 the value ≠ 0,
0x1426c23a0 the stats object's own lookup. Floating-point constants loaded rip-relative are printed with their value.
"""
import os
import re
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
if not os.environ.get('POE2_EXE'):
    sys.exit('set POE2_EXE to the unpatched PathOfExileSteam.exe')
import dat  # noqa: E402
from pe2 import disasm, fmt, func_bounds, md, read, rip_target  # noqa: E402

GETTERS = {0x1422073c0: 'GET', 0x142207440: 'FLAG', 0x1426c23a0: 'LOOKUP', 0x141979980: 'isqrt?'}

_stats = None


def stat(k):
    global _stats
    if _stats is None:
        _stats = [r['Id'] for r in dat.table('Stats')]
    return _stats[k - 1] if 0 < k <= len(_stats) else f'?{k:#x}'


def annotate(insn):
    s = fmt(insn)
    m = re.match(r'mov e(dx|8d|cx|ax|9d), (0x[0-9a-f]+|\d+)$', f'{insn.mnemonic} {insn.op_str}')
    if m:
        k = int(m.group(2), 0)
        if 0 < k < 0x6aa4:
            s += f'   ; {stat(k)}'
    if insn.mnemonic == 'call':
        try:
            t = int(insn.op_str, 16)
            s += f'   ; {GETTERS.get(t, "")}'
        except ValueError:
            pass
    t = rip_target(insn)
    if t and ('xmm' in insn.op_str or insn.mnemonic.startswith(('mulss', 'addss', 'subss', 'divss', 'comiss', 'mulsd',
                                                                    'addsd', 'divsd', 'subsd', 'comisd', 'cvt', 'movss', 'movsd'))):
        try:
            raw = read(t, 8)
            if 'sd' in insn.mnemonic:
                s += f'   ; = {struct.unpack("<d", raw)[0]!r}'
            else:
                s += f'   ; = {struct.unpack("<f", raw[:4])[0]!r}'
        except ValueError:
            pass
    return s


def flow(start, limit=0x8000):
    """Recursive descent from start: every instruction reachable by fall-through and direct jumps (calls not followed),
    so a calculator split over several .pdata fragments comes out whole."""
    seen, todo = {}, [start]
    while todo:
        a = todo.pop()
        while a not in seen and start - limit <= a < start + limit:
            insn = next(md.disasm(read(a, 16), a, count=1), None)
            if insn is None:
                break
            seen[a] = insn
            m = insn.mnemonic
            if m.startswith('j'):
                try:
                    todo.append(int(insn.op_str, 16))
                except ValueError:
                    pass
                if m == 'jmp':
                    break
            if m in ('ret', 'int3', 'ud2'):
                break
            a += insn.size
    return [seen[k] for k in sorted(seen)]


def main():
    for a in sys.argv[1:]:
        addr = int(a, 16)
        print(f'== {addr:x}')
        prev = None
        for i in flow(addr):
            if prev is not None and i.address != prev:
                print('   ...')
            print(annotate(i))
            prev = i.address + i.size


if __name__ == '__main__':
    main()
