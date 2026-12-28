"""Runs the client's stat calculators (Steam build 26744644) under unicorn on a stat table of our choosing
(Agents/docs/poe2-offence-calc.md). A calculator takes one context: [+0] the value cache (4 bytes a key), [+8] its
valid bits (one a key), [+0xb0] the stats object. With both cleared, every read goes through the stats object's lookup
0x1426c23a0 (or the getters 0x1422073c0 / 0x142207440, which fall back to it), which are hooked to answer from the table.
The calculator's own arithmetic (single precision, its rounding, its helpers) runs as the client's machine code.

    import calc_emu
    calc_emu.run(0x142247d40, {"main_hand_total_minimum_base_physical_damage": 10})   # -> int
    calc_emu.reads(0x142247d40, {...})                                                # -> the keys it read

Needs unicorn and pefile; POE2_EXE is the unpatched exe, POE2_BUNDLES the Bundles2 folder (stat names).
"""
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
if not os.environ.get('POE2_EXE'):
    sys.exit('set POE2_EXE to the unpatched PathOfExileSteam.exe')
import pefile  # noqa: E402
from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE  # noqa: E402
from unicorn.x86_const import (UC_X86_REG_RAX, UC_X86_REG_RSP, UC_X86_REG_RIP, UC_X86_REG_EDX, UC_X86_REG_RCX,  # noqa: E402
                               UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9, UC_X86_REG_XMM0)

import dat  # noqa: E402

EXE = os.environ['POE2_EXE']
BASE = 0x140000000
LOOKUP, GET, FLAG = 0x1426c23a0, 0x1422073c0, 0x142207440
STACK, HEAP, RET = 0x10000000, 0x20000000, 0x30000000
CTX, CACHE, BITS, SOURCE = HEAP, HEAP + 0x1000, HEAP + 0x40000, HEAP + 0x48000

_stats = [r['Id'] for r in dat.table('Stats')]
KEY = {n: i + 1 for i, n in enumerate(_stats)}


def name(k):
    return _stats[k - 1] if 0 < k <= len(_stats) else f'?{k:#x}'


_pe = pefile.PE(EXE, fast_load=True)
mu = Uc(UC_ARCH_X86, UC_MODE_64)
mu.mem_map(BASE, (_pe.OPTIONAL_HEADER.SizeOfImage + 0xfff) & ~0xfff)
mu.mem_write(BASE, _pe.header)
for _s in _pe.sections:
    _d = _s.get_data()
    mu.mem_write(BASE + _s.VirtualAddress, _d[:max(0, min(len(_d), _s.Misc_VirtualSize or len(_d)))])
mu.mem_map(STACK, 0x100000)
mu.mem_map(HEAP, 0x100000)
mu.mem_map(RET, 0x1000)
mu.mem_write(RET, b'\xc3')

_table = {}
_read = []
EXTRA_HOOKS = {}   # address -> fn(uc) returning the value to return (stubs a call)


def _ret(uc, value):
    sp = uc.reg_read(UC_X86_REG_RSP)
    uc.reg_write(UC_X86_REG_RAX, value & 0xffffffffffffffff)
    uc.reg_write(UC_X86_REG_RIP, struct.unpack('<Q', uc.mem_read(sp, 8))[0])
    uc.reg_write(UC_X86_REG_RSP, sp + 8)


def _hook(uc, address, size, _):
    if address in (LOOKUP, GET):
        k = uc.reg_read(UC_X86_REG_EDX) & 0xffffffff
        _read.append(k)
        _ret(uc, _table.get(k, 0) & 0xffffffff)
    elif address == FLAG:
        k = uc.reg_read(UC_X86_REG_EDX) & 0xffffffff
        _read.append(k)
        _ret(uc, 1 if _table.get(k, 0) else 0)
    elif address in EXTRA_HOOKS:
        _ret(uc, EXTRA_HOOKS[address](uc))


mu.hook_add(UC_HOOK_CODE, _hook, begin=BASE, end=BASE + _pe.OPTIONAL_HEADER.SizeOfImage)


def _keys(stats):
    out = {}
    for k, v in stats.items():
        out[KEY[k] if isinstance(k, str) else k] = int(v)
    return out


def run(fn, stats, rcx=None, rdx=0):
    """The calculator's result (a signed 32-bit int) for this stat table."""
    _table.clear()
    _table.update(_keys(stats))
    _read.clear()
    mu.mem_write(CACHE, b'\0' * 0x3f000)
    mu.mem_write(BITS, b'\0' * 0x8000)
    mu.mem_write(CTX, struct.pack('<QQ', CACHE, BITS))
    mu.mem_write(CTX + 0xb0, struct.pack('<Q', SOURCE))
    sp = STACK + 0x80000
    mu.mem_write(sp, struct.pack('<Q', RET))
    mu.reg_write(UC_X86_REG_RSP, sp)
    mu.reg_write(UC_X86_REG_RCX, CTX if rcx is None else rcx)
    mu.reg_write(UC_X86_REG_EDX, rdx)
    mu.emu_start(fn, RET, timeout=20_000_000)
    return struct.unpack('<i', struct.pack('<I', mu.reg_read(UC_X86_REG_RAX) & 0xffffffff))[0]


def call(fn, rcx=0, rdx=0, r8=0, r9=0, stack=()):
    """A plain function of the client (no stat table): its integer arguments in rcx, rdx, r8, r9 and the stack (the
    fifth at [rsp + 0x28]); returns (eax as a signed int, xmm0's low float)."""
    sp = STACK + 0x80000
    mu.mem_write(sp, struct.pack('<Q', RET))
    for i, a in enumerate(stack):
        mu.mem_write(sp + 0x28 + 8 * i, struct.pack('<Q', a & 0xffffffffffffffff))
    mu.reg_write(UC_X86_REG_RSP, sp)
    for reg, v in ((UC_X86_REG_RCX, rcx), (UC_X86_REG_RDX, rdx), (UC_X86_REG_R8, r8), (UC_X86_REG_R9, r9)):
        mu.reg_write(reg, v & 0xffffffffffffffff)
    mu.emu_start(fn, RET, timeout=20_000_000)
    eax = struct.unpack('<i', struct.pack('<I', mu.reg_read(UC_X86_REG_RAX) & 0xffffffff))[0]
    x = mu.reg_read(UC_X86_REG_XMM0) & 0xffffffff
    return eax, struct.unpack('<f', struct.pack('<I', x))[0]


def reads(fn, stats):
    """The stat names the calculator read for this table, in order."""
    run(fn, stats)
    return [name(k) for k in _read]


if __name__ == '__main__':
    import json
    fn = int(sys.argv[1], 16)
    st = json.loads(sys.argv[2]) if len(sys.argv) > 2 else {}
    print(run(fn, st))
    print(reads(fn, st))
