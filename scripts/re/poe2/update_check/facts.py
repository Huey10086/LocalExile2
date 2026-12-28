"""The protocol facts of one client executable: every message with its layout, its builders and the code that handles it,
as fingerprints (Agents/docs/poe2-update-check.md). Uses msg_catalogue.py's walkers with the addresses discover.py found.
"""
from collections import Counter, defaultdict
import re
import struct

import numpy as np

import discover
import msg_catalogue as m
from index import digest, scan, shingles, string_at
from pe2 import BASE, _text, _tv, md, read, rip_target

IDS = range(0xd, 0x500)
BLOCK = 60      # instructions of a handler case that are fingerprinted


# ------------------------------------------------------------------------------------------------------------ layouts

class Layouts:
    """Layouts as field tokens in code order, with the serialising helpers expanded: `u8 u16 u32 u64 bN` a raw write of
    that size, `b?` one whose size is computed, `cu ci wstr hdr` the shared primitives, `(..)` a helper's own fields,
    `*` in a loop, `?` behind a forward branch."""

    def __init__(self, prims):
        self.prims, self.memo = dict(prims), {}

    def of(self, func, depth=0):
        if func in self.memo: return self.memo[func]
        self.memo[func] = []                  # a recursive helper
        out = self._of(func, depth)
        if depth == 0 or out: self.memo[func] = out
        return out

    def _of(self, func, depth):
        events, jumps = m.walk(func, self.prims)
        loops = [(t, s) for s, t in jumps if func <= t <= s]
        forward = [(s, t) for s, t in jumps if t > s]
        out = []
        for n, e in enumerate(events):
            at = e['at']
            mark = '*' if any(t <= at <= s for t, s in loops) else '?' if n and any(s < at < t for s, t in forward) else ''
            if e['kind'] == 'raw':
                token = {1: 'u8', 2: 'u16', 4: 'u32', 8: 'u64', None: 'b?'}.get(e['size'], f"b{e['size']}")
            elif e['kind'] != 'call':
                token = {'cu32': 'cu', 'ci32': 'ci', 'u32be': 'u32'}.get(e['kind'], e['kind'])
            else:
                t = e['target']
                if depth >= 4 or not discover.TEXT[0] <= t < discover.TEXT[1]: continue
                inner = self.of(t, depth + 1)
                if not inner: continue        # nothing written: an error path, a copy, a resize
                token = inner[0] if len(inner) == 1 else '(' + ' '.join(inner) + ')'
            out.append(mark + token)
        return out


def compact_writers(callees):
    """The compact integer writers, by their bounds: 0x7f / 0x3fff unsigned, -0x40 / 0x40 signed."""
    cu, ci = Counter(), Counter()
    for t, n in callees.items():
        sizes, swaps, ins = discover._raw_calls(t, m.RAW_W, m)
        if swaps or len(sizes) < 3 or set(sizes) - {1}: continue
        ops = [i.op_str for i in ins[:60] if i.mnemonic == 'cmp']
        if any(o.endswith(', 0x7f') for o in ops) and any(o.endswith(', 0x3fff') for o in ops): cu[t] += n
        if any(o.endswith(', -0x40') for o in ops) and any(o.endswith(', 0x40') for o in ops): ci[t] += n
    return {**{t: 'cu32' for t in cu}, **{t: 'ci32' for t in ci}}


# ---------------------------------------------------------------------------------------------------------- C→S sites

def catalogue_with_sites():
    """msg_catalogue's C→S rows and unresolved sites, with the code addresses each id was found at."""
    sites = defaultdict(set)
    at_site, from_callers = m.id_at_site, m.ids_from_callers

    def id_at_site(lea_at, vtable):
        got = at_site(lea_at, vtable)
        if isinstance(got, int): sites[got].add(lea_at)
        return got

    def ids_from_callers(func, reg):
        got = from_callers(func, reg)
        for mid, site in got: sites[mid].add(site)
        return got
    m.id_at_site, m.ids_from_callers = id_at_site, ids_from_callers
    try:
        rows, unresolved, _ = m.cs_catalogue()
    finally:
        m.id_at_site, m.ids_from_callers = at_site, from_callers
    return rows, unresolved, sites


def scanned_ids(vtables, known):
    """Ids msg_catalogue does not list because one function builds several messages of a class: right before or after
    `lea reg, [vtable]`, a constant that the next instruction stores as a word (`mov eax, id; mov word ptr [..], ax`),
    in a function that calls the send helper. {id: [(vtable, site)]}."""
    out = defaultdict(list)
    sends = np.array(sorted(m.callers(m.SEND)), dtype=np.int64)
    store = rb'[\xb8-\xbf](..)\x00\x00\x66\x89.{2,6}?'
    for vt in vtables:
        for site in m.lea_sites(vt):
            start = m.primary_start(site)
            if not start: continue
            k = int(np.searchsorted(sends, start))
            if k >= len(sends) or sends[k] >= m.body_end(start): continue
            x = re.search(store + rb'\Z', read(site - 14, 14), re.S) or re.match(rb'.{0,5}?' + store, read(site + 7, 20), re.S)
            v = struct.unpack('<H', x[1])[0] if x else 0
            if min(IDS) <= v <= max(IDS) and v not in known: out[v].append((vt, site))
    return out


# -------------------------------------------------------------------------------------------------- handler dispatches

class Switches:
    """The client's switches on a message id: `movzx r32, word ptr [message + 8]`, compares and jump tables. Each is run
    for every id with a small interpreter; the ids that do not end at the default have a case."""

    def __init__(self, known):
        self.known, self.cache = known, {}

    def ins(self, addr):
        if addr not in self.cache: self.cache[addr] = next(md.disasm(read(addr, 16), addr, count=1))
        return self.cache[addr]

    def starts(self):
        raw, base = _text.tobytes(), BASE + _tv
        for x in re.finditer(rb'\x0f\xb7[\x40-\x43\x45-\x4b\x4d-\x53\x55-\x5b\x5d-\x63\x65-\x6b\x6d-\x73\x75-\x7b\x7d-\x7f]\x08', raw):
            at = base + x.start()
            if raw[x.start() - 1] in (0x41, 0x44, 0x45): at -= 1
            lines = list(md.disasm(raw[at - base:at - base + 40], at))[:6]
            if not lines or lines[0].mnemonic != 'movzx': continue
            reg = lines[0].op_str.split(',')[0]
            for i in lines[1:]:
                if i.mnemonic in ('cmp', 'sub') and i.op_str.startswith(reg + ', 0x'):
                    if 0xd <= int(i.op_str.split(', ')[1], 16) < 0x500: yield at
                    break
                if i.mnemonic in ('call', 'ret', 'jmp') or reg == i.op_str.split(',')[0]: break

    def run(self, start, mid):
        """The address the switch at start takes this id to."""
        pc, regs, flags, loaded = start, {'r11d': BASE}, None, False
        for _ in range(200):
            x = self.ins(pc)
            op, mn, after = x.op_str, x.mnemonic, pc + x.size
            ops = op.split(', ') if op else []

            def value(s):
                try: return int(s, 0)
                except ValueError: return regs.get(m.R32.get(s, s))
            if mn in ('nop', 'cdqe'):
                pc = after
                continue
            if mn == 'lea':
                d, t = m.R32.get(ops[0]), rip_target(x)
                if d is None or ('[rip' not in op and loaded and '+ 8]' not in op): return pc
                regs[d] = t
                pc = after
                continue
            if mn in ('mov', 'movzx', 'movsxd') and len(ops) == 2:
                d = m.R32.get(ops[0])
                if '[' in ops[1]:
                    if not loaded and '+ 8]' in op and 'word' in op and '*' not in op:
                        regs[d], loaded, pc = mid, True, after
                        continue
                    if d is None or not ('*' in op or op.count('+') == 2): return pc
                    total = 0
                    for part in op[op.index('[') + 1:op.index(']')].split(' + '):
                        name, _, scale = part.partition('*')
                        v = value(name)
                        if v is None: return pc
                        total += v * int(scale or 1)
                    try:
                        regs[d] = read(total, 1)[0] if 'byte' in op else struct.unpack('<I', read(total, 4))[0]
                    except (ValueError, struct.error):
                        return pc
                    pc = after
                    continue
                v = value(ops[1])
                if d is None or v is None: return pc
                regs[d], pc = v, after
                continue
            if mn in ('add', 'sub', 'cmp', 'test', 'dec'):
                a, b = value(ops[0]), value(ops[1]) if len(ops) > 1 else 1
                if '[' in op or a is None or b is None: return pc
                d = m.R32.get(ops[0])
                if mn == 'cmp': flags = a, b
                elif mn == 'test': flags = a & b, 0
                elif mn == 'add': regs[d] = a + b if a + b >= BASE else (a + b) & 0xffffffff
                else: flags, regs[d] = (a & 0xffffffff, b), (a - b) & 0xffffffff
                pc = after
                continue
            if mn == 'jmp':
                t = int(op, 16) if op.startswith('0x') else regs.get(m.R32.get(op))
                if t is None or not discover.TEXT[0] <= t < discover.TEXT[1]: return pc
                pc = t
                continue
            if mn[0] == 'j' and flags:
                a, b = flags
                taken = {'je': a == b, 'jne': a != b, 'ja': a > b, 'jbe': a <= b, 'jb': a < b, 'jae': a >= b}.get(mn)
                if taken is None: return pc
                pc = int(op, 16) if taken else after
                continue
            return pc
        return pc

    def block(self, pc):
        """The masked lines, callees and strings of the code a case runs, through unconditional jumps."""
        lines, calls, strings, seen = [], [], [], set()
        while len(lines) < BLOCK and pc not in seen:
            seen.add(pc)
            x = self.ins(pc)
            if x.mnemonic == 'jmp' and x.op_str.startswith('0x'):
                pc = int(x.op_str, 16)
                continue
            if x.mnemonic in ('jmp', 'ret', 'int3'): break
            got = scan(pc, pc + x.size)
            lines += got[0]
            calls += got[1] if x.mnemonic == 'call' else []
            strings += [digest([s]) for s in got[2]]
            pc += x.size
        return lines, calls, strings

    def all(self):
        """[(start, {id: case address})] of the switches whose ids are the server's messages."""
        out = {}
        for start in self.starts():
            try:
                to = {i: self.run(start, i) for i in IDS}
            except (ValueError, StopIteration, struct.error):
                continue
            default = Counter(to.values()).most_common(1)[0][0]
            cases = {i: a for i, a in to.items() if a != default}
            if len(cases) < 4 or len(cases) > 400: continue
            if sum(i in self.known for i in cases) < 0.8 * len(cases): continue
            out[start] = cases
        return out


# ---------------------------------------------------------------------------------------------------------------- facts

def functions_of(index):
    memo = {}

    def key(addr):
        """The stored name of a function (its address, for a person's use), with its fingerprint filed."""
        name = f'{addr:x}'
        if name not in memo: memo[name] = index.fingerprint(addr, m.body_end(addr))
        return name
    return key, memo


def collect(index):
    found, vtables = discover.run(m)
    key, functions = functions_of(index)
    writers_callees = discover._callees(sorted(set(vtables.values())))
    write = Layouts({**m.WRITE_PRIMS, **compact_writers(writers_callees)})
    read_ = Layouts(m.READ_PRIMS)
    rows, unresolved, sites = catalogue_with_sites()
    hi = max(IDS)
    sent = {}
    for mid, r in sorted(rows.items()):
        if 0 < mid <= hi: sent[mid] = dict(writers=set(r['writers']), builders=set(r['builders']), found='site')
    for mid, l in scanned_ids(vtables, sent).items():
        sent[mid] = dict(writers={vtables[v] for v, _ in l}, builders={m.sender_of(s) for _, s in l}, found='constant')
        for _, s in l: sites[mid].add(s)
    order = {}

    def position(site):
        """Which instruction of its function builds the message: the same number in two functions of one fingerprint."""
        f = m.sender_of(site)
        if f not in order:
            order[f] = {a: n for n, (a, *_) in enumerate(md.disasm_lite(read(f, m.body_end(f) - f), f))}
        return order[f].get(site)
    built = Counter(b for r in sent.values() for b in r['builders'])
    cs = {}
    for mid, r in sorted(sent.items()):
        out = []
        for w in sorted(r['writers']):
            events, jumps = m.walk(w, write.prims)
            straight = m.straight(events, jumps, w)
            out.append(dict(f=key(w), layout=' '.join(write.of(w)), bytes=m.fixed_size(events) if straight else None))
        cs[mid] = dict(found=r['found'], writers=out, builders=[
            dict(f=key(b), messages=built[b], at=sorted(p for p in (position(s) for s in sites[mid] if m.sender_of(s) == b) if p is not None))
            for b in sorted(r['builders'])])

    sc = {}
    objects = m.sc_catalogue()
    for mid, l in sorted(objects.items()):
        sc[mid] = [dict(factory=o['factory'], f=key(o['reader']) if m.is_text(o['reader']) else None,
                        layout=' '.join(read_.of(o['reader'])) if m.is_text(o['reader']) else None) for o in l]

    switches = Switches(set(sc))
    cases = defaultdict(list)
    starts = switches.all()
    for start, to in starts.items():
        shared = Counter(to.values())
        for mid, addr in to.items():
            lines, calls, strings = switches.block(addr)
            names = [index.of.get(discover.through_jump(t)) for t in calls]
            cases[mid].append(dict(at=f'{addr:x}', ids=shared[addr], n=len(lines), l0=digest(lines), sh=shingles(lines, 80),
                                   calls=[[f[1], index.counts[f[1]]] for f in names if f], strings=strings))
    return dict(
        primitives={k: dict(f=key(a), votes=v) if discover.TEXT[0] <= a < discover.TEXT[1] else dict(f=None, votes=v)
                    for k, (a, v) in found.items()},
        cs=cs, sc=sc, cases={i: cases[i] for i in sorted(cases)},
        switches={f'{a:x}': len(c) for a, c in starts.items()},
        unresolved=sorted({f'{s:x}' for s, *_ in unresolved}), functions=functions), found
