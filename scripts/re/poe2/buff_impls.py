"""The client's buff Implementation registry (BuffDefinitions.Implementation -> factory) and what each implementation
reads of the add-buff message's trailing u32 list (S->C 0x1eb, 1.0: 0x200; buff +0xa0; PORTING-POE2.md "Contagion crash").

    python scripts/re/poe2/buff_impls.py [-v] [Implementation ...]

The Buffs component's add (26744644: 0x141dc3180) hashes the row's Implementation string (FNV-1a over the UTF-16 bytes)
and looks it up in the registry; a hit calls the entry's +0x30 factory with the new buff. Registrations are
`REGISTER(registry, &out, name)` followed by a store of the (factory, NOP) pair at the entry's +0x30. The two addresses are
the build's: 0x141d84680 / 0x14010c9b0 on 26744644, 0x1420bd900 / 0x140132d40 on 27491293; registrations() finds them
from ContagionDebuff's registration, so a client update does not need them again.

For each factory the script follows its direct calls and jumps (depth 5, the fragments of a split function with it) and every
vtable it stores, and lists the offsets read from `[x + 0xa0]` (the buff's copy of the list), so the length the
implementation needs is known. ContagionDebuff's constructor (27491293: 0x1418aba70) reads `[buff + 0xa0]` + 8 and + 0x10
without a length check, as on 26744644. Heuristic: a register that holds `[r + 0xa0]` is taken as the list in that
function, and so is a copy of it. It can count another object's field too; a buff is then withheld that need not be. A read
that a check of the list's length (its end is at +0xa8) skips for an empty list is no need (Chill, Ghostflame). A read by an
index held in a register has no length to give: UNBOUNDED, and needs() says None for it (buffs.json: list null, never sent).
"""
import bisect
import re
import struct
import sys

import numpy as np

from pe2 import (BASE, SECTIONS, _begins, _pd, _text, _tv, _tvs, confirm, data, disasm, func_bounds, md, read, rip_refs,
                 rip_target, va)

TEXT, RDATA = [(BASE + SECTIONS[name][0], BASE + SECTIONS[name][0] + SECTIONS[name][1]) for name in ('.text', '.rdata')]
MIN_REGISTRATIONS = 100   # build 26744644 had 198
REGISTER = NOP = None     # this build's, once registrations() has found them (_anchor)
UNBOUNDED = -1
# Implementations that read the list but live with an empty one, each read followed by hand in 27491293's code.
# Every other one that reads it reads through a null pointer when it is empty, and the client ends.
SAFE_EMPTY = {
    # 0x1420bee96: the first element only when begin (+0xa0) and end (+0xa8) differ.
    'BloodBoilImpl',
    # 0x141b1d98f: the same.
    'Ghostflame',
    # 0x141b47c61: all three reads only when the list has exactly 16 bytes (0x141b47c76).
    'ParriedDebuff',
    # 0x141899839: the constructor leaves before its reads (0x1418998b6) when the buff's +0x2c is 0, and for the owner's
    # own buff; that is how the server sends the banners (source the player, source skill 0). Sent 26 times to the
    # real client with an empty list, which played on for minutes after each.
    'ActiveBanner',
    # The one read found is five calls deep; 160 curses went to the real client with an empty list, and it played on.
    'CurseDebuff',
    # 0x141b39789: only when the list has exactly 4 bytes.
    'InternecineDrawReservation',
    # 0x141b244fd: only when the list has an element.
    'WyvernSwipeEmpoweredBuff',
    # 0x141adf65d..: the constructor leaves when begin and end are the same.
    'GenericPlayerAura',
    # The same function, 0x141adf5f0.
    'CriticalChanceAgainstAura',
    # Their one read is 0x142088d51, in a function many objects share: another object's list of 0x20-byte entries, read
    # from begin to end.
    'VoodooKingPunishment',
    # Its one read is 0x142312190, in a search (0x142312030) of another object's table of 0x58-byte entries by a key.
    'RunicBoostSpender',
}
# Released by the measured table, not verified: the one read of each is said to be 0x142088d51 too (see
# VoodooKingPunishment), but nobody has checked that or seen one in the real client. Nothing sends them today, so they stay
# withheld with the count they had.
UNVERIFIED = dict.fromkeys(('GolemBallPet', 'PenanceBrandCharge', 'DelveAntiLightAura', 'VaalRighteousFireDurationBuff',
                            'StormBarrierBuff', 'MtxCorpsebloomVisuals', 'VaalRejuvenationTotemBuff'), 1)
# Lengths read by hand. CorruptedBlood's constructor (0x14245bb50) follows the buff's +0x160 without a check, but only when
# the list is empty. Else it is [amount, hundredths, hundredths]: 0x14245bcf5 takes [1] or [2] by its caller's bool, and
# 0x14245be70 takes [0] + [2] / 100. Neither reads farther.
BY_HAND = {'CorruptedBlood': 3}


def _anchor():
    """(REGISTER, NOP) of this build, from the function that registers ContagionDebuff."""
    name = 'ContagionDebuff\0'.encode('utf-16le')
    p = data.find(name)
    while p >= 0:
        for d, _, t in rip_refs(va(p), va(p) + 1):
            fb = func_bounds(d)
            if not confirm(d, t) or not fb:
                continue
            ins = disasm(*fb)
            at = next(i for i, x in enumerate(ins) if x.address + x.size > d)
            calls = [x for x in ins[at:] if x.mnemonic == 'call']
            leas = [rip_target(x) for x in ins[:at] if x.mnemonic == 'lea' and x.op_str.startswith('rax')]
            if len(calls) >= 2 and len(leas) >= 2:   # the string's constructor, then the registry's
                return int(calls[1].op_str, 16), leas[-1]
        p = data.find(name, p + 2)
    raise SystemExit('ContagionDebuff is not registered the known way: find REGISTER by hand')



def _calls_to(target):
    n = _tvs - 5
    e8 = np.nonzero(_text[:n] == 0xE8)[0]
    rel = (_text[e8 + 1].astype(np.int64) | _text[e8 + 2].astype(np.int64) << 8 | _text[e8 + 3].astype(np.int64) << 16
           | _text[e8 + 4].astype(np.int64) << 24)
    rel = np.where(rel >= 1 << 31, rel - (1 << 32), rel)
    dst = BASE + _tv + e8 + 5 + rel
    return [BASE + _tv + int(e8[i]) for i in np.nonzero(dst == target)[0]]


def _wstr(t):
    return read(t, 200).decode('utf-16le', 'replace').split('\x00')[0]


def _code(a):
    return TEXT[0] <= a < TEXT[1]


def _rdata(x):
    """The .rdata address a `lea` takes, or None."""
    t = rip_target(x) if x.mnemonic == 'lea' else None
    return t if t and RDATA[0] <= t < RDATA[1] else None


def registrations():
    """{Implementation name: [factories]}. 54 names are registered twice, by a function of their own and by one that
    registers a hundred (27491293: 0x1420b9ab0), with different factories. The real client used the first one's for
    TempestBellComboTracker (crash 0x141b0d2eb, 2026-12-26: factory 0x1418a8640, not 0x1420be880), so every factory of
    a name counts. A registration names its string with `lea rdx` just before the call; a few
    helpers (one per templated class, e.g. 0x141661570) take the name in rcx instead: their callers' `lea rcx` names it
    (read from the caller's start: from the middle of an instruction DamageAbsorptionBuff was missed, and its empty list ended
    the client, 0x14245c46b)."""
    global REGISTER, NOP
    if REGISTER is None:
        REGISTER, NOP = _anchor()
    out = {}
    for start, end in sorted({func_bounds(site) for site in _calls_to(REGISTER)} - {None}):
        name = factory = None
        for x in disasm(start, end):
            t = rip_target(x) if x.mnemonic == 'lea' else None
            if t and x.op_str.startswith('rax') and _code(t) and t != NOP:
                factory = t
            elif _rdata(x) and x.op_str.startswith('rdx'):
                name = _wstr(t)
            if x.mnemonic != 'call' or x.op_str != hex(REGISTER):
                continue
            if name:
                out.setdefault(name, []).append(factory)
                name = None
                continue
            # A helper taking the name in rcx: each caller's last `lea rcx, [string]` before the call.
            for call in _calls_to(start):
                bounds = func_bounds(call)
                named = [y for y in disasm(*bounds) if y.address < call and _rdata(y) and y.op_str.startswith('rcx')] if bounds else []
                if named:
                    out.setdefault(_wstr(rip_target(named[-1])), []).append(factory)
    if len(out) < MIN_REGISTRATIONS:
        raise SystemExit(f'Only {len(out)} buff implementations found in the client: this build registers them another '
                         'way (see the top of buff_impls.py). Nothing was measured.')
    return out


VERBOSE = False
VTABLE_SLOTS = 80
DEPTH = 5   # how many calls or vtables away from the factory
VOLATILE = {'rax', 'rcx', 'rdx', 'r8', 'r9', 'r10', 'r11'}   # a call may change them
_starts = None
_scanned = {}


def _vtable_start(a):
    """Whether an instruction takes the .rdata address a (a lea of a vtable). The client is built without RTTI
    locators between vtables, so a vtable ends where the next one some code takes begins."""
    global _starts
    if _starts is None:
        _starts = {}
        for d, _, t in rip_refs(*RDATA):
            _starts.setdefault(t, []).append(d)
    return any(confirm(d, a) for d in _starts.get(a, []))


def _function(fn):
    """(start, end) of the function at fn with the fragments that continue it: the compiler splits a long function into
    several .pdata entries, each but the first marked as chained (UNW_FLAG_CHAININFO) and starting where the last ends."""
    fb = func_bounds(fn)
    if not fb:
        return None
    start, end = fb
    i = bisect.bisect_right(_begins, start - BASE)
    while i < len(_begins) and _begins[i] == end - BASE and read(BASE + int(_pd[i, 2]), 1)[0] >> 3 & 4:
        end = BASE + int(_pd[i, 1])
        i += 1
    return start, end


def _reg64(r):
    """rax for eax / ax / al, r8 for r8d / r8w / r8b."""
    m = re.match(r'r(\d+)[dwb]?$', r)
    if m:
        return f'r{m.group(1)}'
    base = {'al': 'ax', 'bl': 'bx', 'cl': 'cx', 'dl': 'dx', 'sil': 'si', 'dil': 'di', 'bpl': 'bp'}.get(r, r)
    return 'r' + base[-2:] if len(base) >= 2 else r


def _stores(x):
    """Whether the instruction writes to its memory operand."""
    return bool(re.match(r'(?:byte|word|dword|xmmword) ptr', x.op_str)) and x.mnemonic not in ('cmp', 'test', 'push', 'mul', 'imul', 'div', 'idiv')


class _Length:
    """Which addresses of a function an empty list never reaches: a comparison of the list's begin with its end, or of
    its length with a number, followed by a jump forward that is taken when there is nothing in the list."""

    def __init__(self):
        self.ends, self.sizes, self.empty_jumps, self.until = set(), set(), (), 0

    def step(self, x, text, lists):
        if self.empty_jumps:
            if x.mnemonic in self.empty_jumps and x.op_str.startswith('0x'):
                self.until = max(self.until, int(x.op_str, 16))
            self.empty_jumps = ()
        m = re.match(r'(\w+) (\w+), (.+)$', text)
        if not m:
            if x.mnemonic == 'call':
                self.ends -= VOLATILE
                self.sizes -= VOLATILE
            return
        op, a, b = m.groups()
        begin_and_end = a in lists and (b in self.ends or re.match(r'qword ptr \[\w+ \+ 0xa8\]$', b)) or a in self.ends and b in lists
        if op == 'cmp' and begin_and_end:
            self.empty_jumps = ('je',)
        elif op == 'test' and a == b and a in self.sizes:
            self.empty_jumps = ('je',)
        elif op == 'cmp' and a in self.sizes and re.match(r'(0x[0-9a-f]+|\d+)$', b):
            self.empty_jumps = ('jb', 'jbe', 'jne') if int(b, 0) else ('je', 'jbe')
        elif op == 'sub' and a in self.ends and b in lists:
            self.ends.discard(a)
            self.sizes.add(a)
        elif op == 'mov' and re.match(r'qword ptr \[(?!rsp)\w+ \+ 0xa8\]$', b):
            self.sizes.discard(a)
            self.ends.add(a)
        elif op not in ('cmp', 'test') and not (op in ('sar', 'and') and a in self.sizes):
            self.ends.discard(_reg64(a))   # written: something else
            self.sizes.discard(_reg64(a))


def _scan(fn):
    """One function's own part: (the list offsets it reads, UNBOUNDED for a read by an index; the functions it goes on to,
    as (address, the vtable it stands in or None))."""
    if fn in _scanned:
        return _scanned[fn]
    fb = _function(fn)
    insns = list(disasm(*fb)) if fb else list(md.disasm(read(fn, 0x300), fn))
    found, onward, lists, length = set(), [], set(), _Length()
    framed = any(x.mnemonic in ('lea', 'mov') and re.match(r'rbp, (\[?rsp|r11)', x.op_str) for x in insns[:30])
    for x in insns:
        text = f'{x.mnemonic} {x.op_str}'
        length.step(x, text, lists)
        m = re.match(r'mov (\w+), qword ptr \[(\w+) \+ 0xa0\]', text)
        if m and not (m.group(2) == 'rsp' or framed and m.group(2) == 'rbp'):   # not the function's own stack
            lists.add(m.group(1))
            continue
        m = re.match(r'mov (\w+), (\w+)$', text)
        if m and m.group(2) in lists:
            lists.add(m.group(1))
            continue
        # Any read: a float's `movd` / `movss`, a `cmp` and a sign extension too, but no store or reference count.
        m = re.search(r'\b(?:byte|word|dword|xmmword) ptr \[(\w+)(?: \+ (\w+)\*4)?(?: \+ (0x[0-9a-f]+|\d+))?\]', text)
        if m and x.mnemonic != 'lea' and (m.group(1) in lists or m.group(2) in lists) and not _stores(x):
            checked = x.address < length.until
            wide = 12 if 'xmmword' in text else 0   # four elements at once: the last one's offset
            if not checked:
                found.add(UNBOUNDED if m.group(2) else int(m.group(3) or '0', 0) + wide)
            if VERBOSE:
                print(f'    {x.address:x}: {text}  (in {fn:x})' + (', behind a length check' if checked else ''))
        if x.mnemonic not in ('cmp', 'test', 'push') and re.match(r'\w+,', x.op_str):
            lists.discard(_reg64(x.op_str.split(',')[0]))   # written: no longer the list
        if x.mnemonic == 'call':
            lists -= VOLATILE
        if x.mnemonic[0] in 'cj' and x.op_str.startswith('0x'):   # a call, or a jump out of the function
            t = int(x.op_str, 16)
            if _code(t) and t != NOP and (x.mnemonic == 'call' or fb and not fb[0] <= t < fb[1]):
                onward.append((t, None))
        t = _rdata(x)
        if t:   # maybe a vtable a constructor stores: follow its slots
            for k in range(VTABLE_SLOTS):
                slot = struct.unpack('<Q', read(t + 8 * k, 8))[0]
                if not _code(slot) or (k and _vtable_start(t + 8 * k)):
                    break   # not code, or the next vtable: this one ends
                if slot != NOP:
                    onward.append((slot, t))
        if not fb and x.mnemonic in ('ret', 'jmp'):
            break
    _scanned[fn] = found, onward
    return _scanned[fn]


def list_reads(fn, depth=DEPTH):
    """The list offsets a factory's code reads: its own, then what it goes on to, the nearest first, so that a function
    reached both ways counts by the shorter."""
    found, seen, now = set(), {fn}, [fn]
    for _ in range(depth + 1):
        after = []
        for f in now:
            reads, onward = _scan(f)
            found |= reads
            for t, _vtable in onward:
                if t not in seen:
                    seen.add(t)
                    after.append(t)
        now = after
    return found


def needs(name, regs=None):
    """The u32 count the trailing list must have for this Implementation (0: not read, or SAFE_EMPTY, or not
    registered by the client: no object is made), or None when its code reads the list by an index (UNBOUNDED) or no
    list is known to be enough."""
    regs = regs if regs is not None else registrations()
    if not regs.get(name) or name in SAFE_EMPTY:
        return 0
    if None in regs[name]:
        raise SystemExit(f'{name} is registered, but its factory was not found: its need is not known.')
    if name in UNVERIFIED:
        return UNVERIFIED[name]
    if name in BY_HAND:
        return BY_HAND[name]
    reads = set().union(*(list_reads(f) for f in set(regs[name])))
    return None if UNBOUNDED in reads else max(reads) // 4 + 1 if reads else 0


if __name__ == '__main__':
    args = sys.argv[1:]
    if args and args[0] == '-v':
        VERBOSE, args = True, args[1:]
    regs = registrations()
    for n in args or sorted(regs):
        if n not in regs:
            print(f'{n}: not registered')
        for f in sorted(set(regs.get(n, []))):
            print(f'{n}: factory {f:x}, list reads {[hex(r) for r in sorted(list_reads(f))]}')
        if n in regs:
            print(f'{n}: -> {needs(n, regs)} u32')