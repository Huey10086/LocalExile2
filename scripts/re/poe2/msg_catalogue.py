"""The PoE2 client's whole instance message catalogue, both directions, from the client's code
(Agents/docs/poe2-client-messages.md, "The full catalogue"; PORTING-POE2.md, wave 110).

    python scripts/re/poe2/msg_catalogue.py            # would write the JSON, the markdown section and the C# layouts
    python scripts/re/poe2/msg_catalogue.py --print    # prints the analysis only

**C→S.** Every message class has a vtable whose slot 1 is its writer (the send helper 0x14212f0f0 calls `[rax+8]`), and
every writer starts by byte-swapping the u16 id at `+8` (`movzx ecx, word ptr [rcx+8]; call [htons]`). So the classes
are found by scanning .rdata for vtables (an RTTI locator at -8) whose slot 1 is such a writer, not by the send sites:
that also finds classes built outside the helper. Each `lea` of a class vtable in .text is a construction site; the id
is the u16 stored 8 bytes after the vtable store (an immediate, a register loaded with one, or a constructor's
argument: then each caller's `edx`). The writer's writes are listed in code order with the object offset each one
reads, the byte swap, and the branches (`?` forward, `[`…`]` a loop), so a straight writer is its own layout.

**S→C.** The main factory 0x142180510 (switch on id − 0xd, dword table 0x14218320c) and the world factory 0x142197070
are run in unicorn for every id; the object they return gives the class vtable, and its slot 2 the reader, whose reads
are listed like the writer's (raw 0x1421a82d0, object header 0x141f5a300, compact u32 0x1408746f0, compact i32
0x141d09160, wstr 0x141d08540).

**Layouts and notes.** `msg_notes.py` holds what was decoded by hand: a name, the layout in the framing language of
`Poe2ClientLayouts` (C→S), the meaning, the UI action, and the server's handling. The script checks each hand layout
against the writer (the fixed byte count of a straight writer must match) and writes:

- `Agents/docs/poe2-messages.json`: everything, machine-readable;
- the "## The catalogue" section of Agents/docs/poe2-client-messages.md (the C→S table) and "## The S→C catalogue";
- `src/GameServer.Core/Protocol/Instance/Poe2ClientLayouts.g.cs`: code id → layout for every C→S message, which the
  Gateway's split uses for any id no handler frames itself.

Addresses are Steam build 26744644's, and wire ids from 0x2f1 up are the code's + 3 there. The committed layouts are the supported
client's (1.0.1): read from 27491293, with the ids of `Poe2WireIds.Client`. So this script only prints until its addresses and ids
are those of 1.0.1.
"""
import json
import os
import struct
import sys
from collections import defaultdict

import capstone
import numpy as np

from pe2 import BASE, SECTIONS, _text, _tv, _tvs, _pd, data, disasm, func_bounds, md, read, rip_target

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))

SEND = 0x14212f0f0
RAW_W, U32_W, WSTR_W = 0x1421a8400, 0x141cfc050, 0x141d08330
HTONS, HTONL = 0x142e9dfa0, 0x142e9dea8
SWAPS = {HTONS, HTONL, 0x142e9dec0, 0x142e9dfc8}   # the import slots: htons, htonl, ntohl, ntohs
RAW_R, HDR_R, CU32_R, CI32_R, WSTR_R = 0x1421a82d0, 0x141f5a300, 0x1408746f0, 0x141d09160, 0x141d08540
MAIN_FACTORY, MAIN_TABLE, WORLD_FACTORY = 0x142180510, 0x14218320c, 0x142197070
ALLOC = 0x142bccf40

RDATA_LO = BASE + SECTIONS['.rdata'][0]
RDATA_HI = RDATA_LO + SECTIONS['.rdata'][1]
TEXT_LO, TEXT_HI = BASE + _tv, BASE + _tv + _tvs


def code_to_wire(cid):
    return cid + 3 if cid >= 0x2f1 else cid


def wire_to_code(wid):
    if wid >= 0x2f4: return wid - 3
    if wid >= 0x2f1: return None   # the three ids 0.5.5f inserted have no code number
    return wid


# ---------------------------------------------------------------------------------------------------------- functions

def _unwind_chain_parent(i):
    """The primary RUNTIME_FUNCTION index of a chained .pdata fragment (UNW_FLAG_CHAININFO)."""
    for _ in range(8):
        unwind = int(_pd[i, 2])
        if unwind & 1: return i
        try:
            hdr = read(BASE + unwind, 4)
        except ValueError:
            return i
        flags, count = hdr[0] >> 3, hdr[2]
        if not flags & 4: return i
        at = BASE + unwind + 4 + 2 * (count + (count & 1))
        begin = struct.unpack('<I', read(at, 4))[0]
        j = int(np.searchsorted(_pd[:, 0], begin))
        if j >= len(_pd) or int(_pd[j, 0]) != begin: return i
        i = j
    return i


def primary_start(addr):
    rva = addr - BASE
    i = int(np.searchsorted(_pd[:, 0], rva, side='right')) - 1
    if i < 0 or not (_pd[i, 0] <= rva < _pd[i, 1]): return None
    return BASE + int(_pd[_unwind_chain_parent(i), 0])


def all_calls():
    """call rel32 sites → targets, for the whole .text."""
    n = _tvs - 5
    e8 = np.nonzero(_text[:n] == 0xE8)[0]
    rel = (_text[e8 + 1].astype(np.int64) | _text[e8 + 2].astype(np.int64) << 8 | _text[e8 + 3].astype(np.int64) << 16
           | _text[e8 + 4].astype(np.int64) << 24)
    rel = np.where(rel >= 1 << 31, rel - (1 << 32), rel)
    return BASE + _tv + e8, BASE + _tv + e8 + 5 + rel


def all_rip_leas():
    """lea r64, [rip + disp32] sites → targets (REX.W 48 / 4C, opcode 8D, modrm mod 00 rm 101)."""
    n = _tvs - 7
    t = _text
    m = ((t[:n] == 0x48) | (t[:n] == 0x4C)) & (t[1:n + 1] == 0x8D) & ((t[2:n + 2] & 0xC7) == 0x05)
    at = np.nonzero(m)[0]
    disp = (t[at + 3].astype(np.int64) | t[at + 4].astype(np.int64) << 8 | t[at + 5].astype(np.int64) << 16
            | t[at + 6].astype(np.int64) << 24)
    disp = np.where(disp >= 1 << 31, disp - (1 << 32), disp)
    return BASE + _tv + at, BASE + _tv + at + 7 + disp


_CALL_SITES, _CALL_DST = all_calls()
_LEA_SITES, _LEA_DST = all_rip_leas()


def callers(target):
    return [int(s) for s in _CALL_SITES[_CALL_DST == target]]


def lea_sites(target):
    return [int(s) for s in _LEA_SITES[_LEA_DST == target]]


def qword(addr):
    return struct.unpack('<Q', read(addr, 8))[0]


def is_text(a):
    return TEXT_LO <= a < TEXT_HI


def is_rdata(a):
    return RDATA_LO <= a < RDATA_HI


# --------------------------------------------------------------------------------------------- serialiser walk (shared)

R32 = {'al': 'eax', 'ax': 'eax', 'eax': 'eax', 'rax': 'eax', 'cl': 'ecx', 'cx': 'ecx', 'ecx': 'ecx', 'rcx': 'ecx',
       'dl': 'edx', 'dx': 'edx', 'edx': 'edx', 'rdx': 'edx', 'bl': 'ebx', 'bx': 'ebx', 'ebx': 'ebx', 'rbx': 'ebx',
       'sil': 'esi', 'si': 'esi', 'esi': 'esi', 'rsi': 'esi', 'dil': 'edi', 'di': 'edi', 'edi': 'edi', 'rdi': 'edi',
       'bpl': 'ebp', 'bp': 'ebp', 'ebp': 'ebp', 'rbp': 'ebp'}
for _r in range(8, 16):
    for _s in ('', 'd', 'w', 'b'):
        R32[f'r{_r}{_s}'] = f'r{_r}d'


def _mem_off(op_str):
    """'byte ptr [rbx + 0x10]' → ('rbx', 0x10)."""
    if '[' not in op_str: return None
    inner = op_str[op_str.index('[') + 1:op_str.index(']')]
    parts = inner.replace(' ', '').replace('-', '+-').split('+')
    base, off = parts[0], 0
    for p in parts[1:]:
        if '*' in p: return None
        try: off += int(p, 0)
        except ValueError: return None
    return base, off


def body_end(func):
    """The end of a function's code: its .pdata entry may stop before a chained fragment (an epilogue with a tail `jmp`),
    so the body runs on through the chained entries that follow it, or to the int3 padding when there is no entry."""
    fb = func_bounds(func)
    if not fb:
        blob = read(func, 0x400)
        k = 0
        while k < len(blob) and blob[k] != 0xCC: k += 1
        return func + k
    end = fb[1]
    for _ in range(8):
        rva = end - BASE
        j = int(np.searchsorted(_pd[:, 0], rva))
        if j < len(_pd) and int(_pd[j, 0]) == rva:
            if _unwind_chain_parent(j) == j: return end            # the next function
            end = BASE + int(_pd[j, 1])
            continue
        blob = read(end, 0x100)
        k = 0
        while k < len(blob) and blob[k] != 0xCC: k += 1
        return end + k
    return end


def walk(func, prims, this_regs=('rcx',)):
    """The serialiser calls of func in code order. prims: {address: kind}. Each event: dict(at, kind, size, src, swap,
    branch marks). src is the object offset read for the value (through the register holding `this`)."""
    end = body_end(func)
    try:
        insns = disasm(func, end)
    except Exception:
        return [], []
    this = set(this_regs)
    events, jumps = [], []
    last_load = {}      # reg32 → (offset, size)
    pending_swap = None
    r8 = None
    for i in insns:
        op = i.op_str
        mn = i.mnemonic
        # this-register aliases in the prologue ("mov rbx, rcx")
        if mn == 'mov' and ', ' in op:
            dst, src = op.split(', ', 1)
            if src in this and dst.startswith('r') and not dst.startswith('r8') and len(dst) <= 3:
                this.add(dst)
            if dst in this and src not in this and dst != 'rcx':
                this.discard(dst)
            if dst == 'r8d':
                try: r8 = int(src, 0)
                except ValueError: r8 = None
            elif dst in ('r8', 'r8w'):
                r8 = None
        if mn in ('mov', 'movzx', 'movsx', 'movsxd', 'movss', 'movsd', 'movq', 'movd') and ', ' in op:
            dst, src = op.split(', ', 1)
            mo = _mem_off(src)
            if mo and mo[0] in this:
                last_load[R32.get(dst, dst)] = mo[1]
        if mn.startswith('j') and mn != 'jmp' and op.startswith('0x'):
            jumps.append((i.address, int(op, 16)))
        elif mn == 'jmp' and op.startswith('0x'):
            if func <= int(op, 16) < end: jumps.append((i.address, int(op, 16)))
            else: mn = 'call'           # a tail call: the rest of the serialiser is another function
        if mn == 'call':
            t = rip_target(i)
            if t is None and op.startswith('0x') and int(op, 16) in SWAPS: t = HTONS
            if t in SWAPS:
                pending_swap = last_load.get('ecx')
                last_load['eax'] = pending_swap
                continue
            if op.startswith('0x'):
                t = int(op, 16)
            if t is None: continue
            kind = prims.get(t)
            if kind == 'raw':
                ev = dict(at=i.address, kind='raw', size=r8, src=last_load.get('eax'))
            elif kind is not None:
                ev = dict(at=i.address, kind=kind, size=None, src=last_load.get('edx'))
            else:
                ev = dict(at=i.address, kind='call', size=None, target=t)
            events.append(ev)
            r8 = None
        if mn == 'ret':
            pass
    return events, jumps


def render(events, jumps, func):
    """A compact signature: sizes and kinds in code order, '?' before a write behind a forward branch, '[' ']' around a
    loop body. Offsets are given as @off."""
    if not events: return ''
    loops = [(t, s) for s, t in jumps if func <= t <= s]
    first_ev = events[0]['at']
    fwd = [(s, t) for s, t in jumps if t > s]
    out = []
    for ev in events:
        a = ev['at']
        looped = any(t <= a <= s for t, s in loops)
        cond = any(s < a < t for s, t in fwd if s > first_ev or a != first_ev)
        tok = {'raw': str(ev['size']) if ev['size'] else '?', 'wstr': 'wstr', 'cu32': 'cu32', 'ci32': 'ci32',
               'hdr': 'hdr', 'u32be': 'u32', 'str8': 'str'}.get(ev['kind'], f"c{ev.get('target', 0):x}")
        if ev.get('src') is not None and ev['kind'] == 'raw' and ev['src'] >= 0x10:
            tok += f"@{ev['src']:x}"
        out.append(('*' if looped else '') + ('?' if cond and not looped else '') + tok)
    return ' '.join(out)


def straight(events, jumps, func):
    """Whether every write runs once: no loop around any write and no forward branch skipping one (after the id)."""
    if not events: return False
    first = events[0]['at']
    for s, t in jumps:
        if t <= s and t >= func and any(t <= e['at'] <= s for e in events): return False
        if t > s and s > first and any(s < e['at'] < t for e in events): return False
        if t > s and s < first and any(s < e['at'] < t for e in events[1:]): return False
    return all(e['kind'] != 'call' and (e['kind'] != 'raw' or e['size']) for e in events)


WRITE_PRIMS = {RAW_W: 'raw', U32_W: 'u32be', WSTR_W: 'wstr'}
READ_PRIMS = {RAW_R: 'raw', HDR_R: 'hdr', CU32_R: 'cu32', CI32_R: 'ci32', WSTR_R: 'wstr'}


def fixed_size(events):
    n = 0
    for e in events:
        if e['kind'] == 'raw' and e['size']: n += e['size']
        elif e['kind'] == 'u32be': n += 4
        elif e['kind'] == 'hdr': n += 11
        else: return None
    return n


# -------------------------------------------------------------------------------------------------------------- C→S

def writer_vtables():
    """{vtable: writer} for every .rdata vtable whose slot 1 is a message writer."""
    n = (SECTIONS['.rdata'][1] // 8) * 8
    raw = np.frombuffer(read(RDATA_LO, n), dtype='<u8')
    idx = np.nonzero((raw[1:] >= TEXT_LO) & (raw[1:] < TEXT_HI) & (raw[:-1] >= TEXT_LO) & (raw[:-1] < TEXT_HI))[0]
    heads = {}
    for i in idx:
        f = int(raw[i + 1])
        if f in heads: continue
        try: heads[f] = list(md.disasm(read(f, 0x60), f))[:14]
        except Exception: heads[f] = []
    writers = {f for f, head in heads.items()
               if any(h.mnemonic == 'movzx' and 'word ptr [rcx + 8]' in h.op_str for h in head)
               and any(h.mnemonic == 'call' and rip_target(h) == HTONS for h in head)}
    # A derived class's writer calls its base's writer first (`mov rcx, this; call base`), then writes its own fields.
    while True:
        more = set()
        for f, head in heads.items():
            if f in writers: continue
            first = next((h for h in head if h.mnemonic in ('call', 'jmp') and h.op_str.startswith('0x')), None)
            if first and int(first.op_str, 16) in writers: more.add(f)
        if not more: break
        writers |= more
    out = {}
    for i in idx:
        vt, f = RDATA_LO + 8 * int(i), int(raw[i + 1])
        if f in writers and len(_LEA_DST[_LEA_DST == vt]): out[vt] = f   # a vtable some code loads
    return out


def _imm(s):
    try: return int(s, 0)
    except ValueError: return None


def function_start(addr):
    """The start of the function holding addr: its primary .pdata entry, or, for a leaf without one, the byte after
    the int3 / ret padding before it."""
    p = primary_start(addr)
    if p: return p
    blob = read(addr - 0x800, 0x800)
    for k in range(len(blob) - 1, 0, -1):
        if blob[k] == 0xCC and blob[k - 1] in (0xCC, 0xC3):
            return addr - 0x800 + k + 1
    return addr - 0x200


def _decode_through(start, end, must):
    """Instructions from start to end, decoding from the nearest start that passes through must."""
    for s0 in [start] + ([func_bounds(must)[0]] if func_bounds(must) else []):
        try:
            insns = disasm(s0, end)
        except Exception:
            continue
        if any(i.address == must for i in insns): return insns
    return []


def _path_after(at, count=60):
    """The instructions run after the one at `at`, following unconditional jumps (a shared send tail), up to a call of
    the send helper, a ret or count instructions."""
    out, pc = [], at
    first = True
    while len(out) < count:
        try:
            i = next(md.disasm(read(pc, 16), pc, count=1))
        except StopIteration:
            break
        if not first: out.append(i)
        first = False
        if i.mnemonic == 'ret': break
        if i.mnemonic == 'jmp' and i.op_str.startswith('0x'):
            pc = int(i.op_str, 16)
            continue
        if i.mnemonic == 'call' and i.op_str == f'{SEND:#x}': break
        pc = i.address + i.size
    return out


def id_at_site(lea_at, vtable):
    """The u16 id stored 8 bytes after the vtable at a construction site, or ('arg', reg) when the constructor takes it
    as a parameter, or None. Walks the function from its start to the lea, then on along the path that follows
    unconditional jumps (a send tail shared by several branches), else straight on for 0x100 bytes; stack slots addressed
    through r11 (`mov r11, rsp` in the prologue) or rbp are put on rsp's footing."""
    start = max(function_start(lea_at), lea_at - 0x1400)
    before = [i for i in _decode_through(start, lea_at + 0x110, lea_at)]
    upto = [i for i in before if i.address <= lea_at]
    linear = [i for i in before if i.address > lea_at]
    got = _id_from(upto + _path_after(lea_at), lea_at)
    if isinstance(got, int): return got
    again = _id_from(upto + linear, lea_at)
    return again if again is not None else got


def _id_from(insns, lea_at):
    regs = {}
    depth, frame = 0, {}       # bytes pushed / reserved so far; frame register → depth when it took rsp
    vt_reg, vt_mem = None, None
    pending_ids = {}           # (base, off) → id stored
    after = False

    def norm(mo):
        if mo and mo[0] in frame: return ('rsp', mo[1] + depth - frame[mo[0]])
        return mo

    for i in insns:
        op, mn = i.op_str, i.mnemonic
        if mn == 'push': depth += 8
        elif mn == 'sub' and op.startswith('rsp, '): depth += _imm(op.split(', ')[1]) or 0
        elif mn == 'mov' and op in ('r11, rsp', 'rbp, rsp', 'rax, rsp'): frame[op.split(',')[0]] = depth
        elif mn == 'lea' and op.startswith('rbp, [rsp'):
            mo = _mem_off(op.split(', ', 1)[1])
            if mo: frame['rbp'] = depth - mo[1]
        if mn in ('mov', 'movzx') and ', ' in op:
            dst, src = op.split(', ', 1)
            v = _imm(src)
            if '[' not in dst and dst in R32:
                if v is not None: regs[R32[dst]] = v
                elif src in R32 and R32[src] in regs and mn == 'mov': regs[R32[dst]] = regs[R32[src]]
                else: regs.pop(R32[dst], None)
            if dst.startswith(('word ptr [', 'dword ptr [')):
                mo = norm(_mem_off(dst))
                val = v if v is not None else (regs.get(R32.get(src)) if src in R32 else None)
                if val is not None: val &= 0xffff
                if mo: pending_ids[mo] = val if val is not None else ('reg', src)
        if i.address == lea_at:
            vt_reg = op.split(', ')[0]
            after = True
            continue
        if vt_reg and mn == 'mov' and op.endswith(', ' + vt_reg) and op.startswith('qword ptr ['):
            vt_mem = norm(_mem_off(op.split(', ')[0]))
            vt_reg = None
        if after and vt_mem and isinstance(pending_ids.get((vt_mem[0], vt_mem[1] + 8)), int):
            return pending_ids[(vt_mem[0], vt_mem[1] + 8)]
        if i.address == lea_at: after = True
    if vt_mem and (vt_mem[0], vt_mem[1] + 8) in pending_ids:
        idv = pending_ids[(vt_mem[0], vt_mem[1] + 8)]
        if isinstance(idv, tuple): return ('arg', idv[1])
    return None


def ids_from_callers(func, reg):
    """Immediate values of reg (dx / edx / r8w …) at each call of func."""
    want = R32.get(reg, reg)
    out = []
    for site in callers(func):
        fb = func_bounds(site)
        start = max(fb[0] if fb else site - 0x80, site - 0x80)
        try:
            ins = [i for i in disasm(start, site + 1) if i.address < site][-12:]
        except Exception:
            continue
        val = None
        for i in ins:
            if i.mnemonic == 'mov' and ', ' in i.op_str:
                d, s = i.op_str.split(', ', 1)
                if R32.get(d) == want: val = _imm(s)
        if val is not None: out.append((val, site))
    return out


def sender_of(lea_at):
    p = primary_start(lea_at)
    return p if p else lea_at


_SEND_SITES = None


def sends_after(site):
    """Whether a call of the send helper follows site in its function (within 0x400 bytes): the site builds a C→S
    message. Classes shared with S→C messages are also built by the factories and other readers, which never send."""
    global _SEND_SITES
    if _SEND_SITES is None: _SEND_SITES = np.array(sorted(callers(SEND)), dtype=np.int64)
    fb = func_bounds(site)
    end = fb[1] if fb else site + 0x400
    j = int(np.searchsorted(_SEND_SITES, site))
    return j < len(_SEND_SITES) and _SEND_SITES[j] < min(end + 0x400, site + 0x400)


def cs_catalogue():
    vts = writer_vtables()
    rows = defaultdict(lambda: dict(vtables=set(), writers=set(), builders=set()))
    unresolved = []
    for vt, w in vts.items():
        sites = lea_sites(vt)
        for s in sites:
            if not sends_after(s): continue
            got = id_at_site(s, vt)
            if isinstance(got, tuple):
                ctor = primary_start(s)
                found = ids_from_callers(ctor, got[1]) if ctor else []
                for mid, call_site in found:
                    r = rows[mid]
                    r['vtables'].add(vt); r['writers'].add(w); r['builders'].add(sender_of(call_site))
                if not found: unresolved.append((s, vt, w, f'ctor arg {got[1]}'))
                continue
            if got is None:
                unresolved.append((s, vt, w, 'no id'))
                continue
            r = rows[got]
            r['vtables'].add(vt); r['writers'].add(w); r['builders'].add(sender_of(s))
    return rows, unresolved, vts


# -------------------------------------------------------------------------------------------------------------- S→C

def sc_catalogue():
    """{id: (vtable, reader)} from running each factory in unicorn."""
    from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED, UcError
    from unicorn.x86_const import (UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9,
                                   UC_X86_REG_RSP, UC_X86_REG_RIP)
    mu = Uc(UC_ARCH_X86, UC_MODE_64)
    img = max(v + max(vs, rs) for v, vs, ro, rs in SECTIONS.values())
    mu.mem_map(BASE, (img + 0xfff) & ~0xfff)
    for name, (va_, vs, ro, rs) in SECTIONS.items():
        mu.mem_write(BASE + va_, data[ro:ro + min(rs, vs)])
    STACK, HEAP, OUT = 0x10000000, 0x20000000, 0x30000000
    mu.mem_map(STACK, 0x100000)
    mu.mem_map(HEAP, 0x4000000)
    mu.mem_map(OUT, 0x1000)
    RET = 0x31000000
    mu.mem_map(RET, 0x1000)
    mu.mem_write(RET, b'\xc3')
    heap = [HEAP]

    def hook(uc, addr, size, _):
        if addr == ALLOC:
            n = uc.reg_read(UC_X86_REG_RCX)
            p = heap[0]
            heap[0] = (heap[0] + max(n, 16) + 0x3f) & ~0xf
            uc.mem_write(p, b'\0' * max(n, 16))
            uc.reg_write(UC_X86_REG_RAX, p)
            rsp = uc.reg_read(UC_X86_REG_RSP)
            ret = struct.unpack('<Q', uc.mem_read(rsp, 8))[0]
            uc.reg_write(UC_X86_REG_RSP, rsp + 8)
            uc.reg_write(UC_X86_REG_RIP, ret)

    def unmapped(uc, access, addr, size, value, _):
        return False

    mu.hook_add(UC_HOOK_CODE, hook, begin=ALLOC, end=ALLOC + 1)
    mu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped)
    out = {}
    for factory, kind in ((MAIN_FACTORY, 'main'), (WORLD_FACTORY, 'world')):
        for mid in range(0x0, 0x500):
            heap[0] = HEAP
            mu.mem_write(OUT, b'\0' * 16)
            rsp = STACK + 0x80000
            mu.mem_write(rsp, struct.pack('<Q', RET))
            mu.reg_write(UC_X86_REG_RSP, rsp)
            mu.reg_write(UC_X86_REG_RCX, 0)
            mu.reg_write(UC_X86_REG_RDX, OUT)
            mu.reg_write(UC_X86_REG_R8, mid)
            mu.reg_write(UC_X86_REG_R9, 0)
            try:
                mu.emu_start(factory, RET, count=20000)
            except UcError:
                pass
            obj = struct.unpack('<Q', mu.mem_read(OUT, 8))[0]
            if not obj: continue
            try:
                vt = struct.unpack('<Q', mu.mem_read(obj, 8))[0]
                oid = struct.unpack('<H', mu.mem_read(obj + 8, 2))[0]
            except UcError:
                continue
            if not is_rdata(vt): continue
            out.setdefault(mid, []).append(dict(factory=kind, vtable=vt, reader=qword(vt + 16), writer=qword(vt + 8),
                                                stored_id=oid))
    return out


# ------------------------------------------------------------------------------------------------------------- output

def auto_frame(events):
    """The framing layout of a straight writer: its writes after the u16 id, as types."""
    out = []
    for e in events[1:]:
        if e['kind'] == 'u32be': out.append('u32')
        elif e['kind'] == 'wstr': out.append('wstr')
        elif e['kind'] != 'raw': return None
        elif e['size'] == 1 and e.get('src') == 0x10 and not out: out.append('route:u8')
        else: out.append({1: 'u8', 2: 'u16', 4: 'u32', 8: 'u64'}.get(e['size'], f"b{e['size']}"))
    return ' '.join(out)


def analyse():
    rows, unresolved, vts = cs_catalogue()
    cs = {}
    for mid in sorted(rows):
        r = rows[mid]
        if not 0 < mid < 0x400: continue
        sigs = []
        for w in sorted(r['writers']):
            ev, jm = walk(w, WRITE_PRIMS)
            ok = straight(ev, jm, w)
            sigs.append(dict(writer=w, signature=render(ev, jm, w), straight=ok, fixed=fixed_size(ev) if ok else None,
                             frame=auto_frame(ev) if ok else None))
        cs[mid] = dict(vtables=sorted(r['vtables']), builders=sorted(r['builders']), writers=sigs)
    sc = sc_catalogue()
    sc_rows = {}
    for mid, objs in sorted(sc.items()):
        lst = []
        for o in objs:
            ev, jm = walk(o['reader'], READ_PRIMS) if is_text(o['reader']) else ([], [])
            lst.append(dict(o, signature=render(ev, jm, o['reader']), straight=straight(ev, jm, o['reader']),
                            fixed=fixed_size(ev) if straight(ev, jm, o['reader']) else None))
        sc_rows[mid] = lst
    return cs, unresolved, sc_rows


def main():
    if '--print' not in sys.argv:
        sys.exit("The addresses here are Steam build 26744644's: writing would put its layouts and ids back. Use --print, or move them to 1.0.1 first.")
    cs, unresolved, sc = analyse()
    if '--print' in sys.argv:
        for mid, r in cs.items():
            for w in r['writers']:
                print(f"C>S {mid:#06x} vt={','.join(f'{v:x}' for v in r['vtables'])} w={w['writer']:x} "
                      f"b={','.join(f'{b:x}' for b in r['builders'][:4])}{'+' if len(r['builders']) > 4 else ''} "
                      f"{'=' + str(w['fixed']) if w['fixed'] else '~'} : {w['signature']}")
        for s, vt, w, why in unresolved:
            print(f'C>S ? site={s:x} vt={vt:x} w={w:x} {why}')
        for mid, lst in sc.items():
            for o in lst:
                print(f"S>C {mid:#06x} {o['factory']} vt={o['vtable']:x} r={o['reader']:x} id={o['stored_id']:#x} "
                      f"{'=' + str(o['fixed']) if o['fixed'] else '~'} : {o['signature']}")
        return
    import msg_output
    msg_output.write(cs, unresolved, sc)


if __name__ == '__main__':
    main()
