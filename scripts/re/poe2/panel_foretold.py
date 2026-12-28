"""Which of the character panel's totals lead on to a speed, a cost or a count in the 1.0 client (build 27491293), and with which
stats only (InstanceSessionPoe2.SheetTotals.cs, AddForetoldTotals).

    POE2_CALCS=calcs.json POE2_EXE=... POE2_BUNDLES=... python scripts/re/poe2/panel_foretold.py [key ...]

1. The graph: a calculator's inputs are those the registry names (stat_calculators.py --out with the 1.0 registrar 0x1426398f0)
   and those its machine code looks up (`mov edx, <key>` before a call to a lookup, over all parts of the function). The code
   counts: some 300 calculators read more than the registry names.
2. From each total every way to a stat named after a speed, a cost, a time or a count; another total ends the way, for it is sent
   as well.
3. The first calculator on each such way is run with every GATE stat at 0, the total at several values and all other inputs at
   many: the result must stay ("holds"), and must change with a gate set ("opens"). "BROKEN" names an input GATES misses.
A calculator that finds its keys without a constant is listed at the end: the graph can miss an input of those.
"""
import itertools
import json
import os
import random
import re
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import calc_emu as emu  # noqa: E402
import dat  # noqa: E402
import pefile  # noqa: E402

emu.LOOKUP, emu.GET, emu.FLAG = 0x142b74a70, 0x1426397e0, 0x142639860
CHARGES = r'charge.*(at_max|equal_to_max|charges_full|per_maximum)|(at_max|equal_to_max|per_maximum).*charge|minimum_.*charges'
ITEMS = r'hollow_palm|barkskin|_armour_items|base_armour_on_'
# is_at_maximum_rage (0x49db), uncapped_block_% (0x3555) and overcapped_block_% (0x3553) are not sent: a total goes into them without a gate, so
# the gates are asked for behind them. ENDS are sent by the server anyway: what comes of them does not hang on these totals.
TOTALS = {0xa04: CHARGES, 0xa05: CHARGES, 0xa06: CHARGES, 0x2ac7: r'speed.*_rage$', 0x49db: 'at_maximum_rage', 0x3557: 'overcapped_block', 0x3555: 'overcapped_block', 0x3553: 'overcapped_block',
          0x4a5d: ITEMS, 0x5865: ITEMS, 0x5866: ITEMS}
ENDS = {0x3ad, 0xec, 0x115}   # block_%, armour, evasion_rating
FORETOLD = re.compile(r'speed|cost|cooldown|velocity|attack_duration|cast_time|attack_time|_time_ms|distance|projectiles|chains')

R = json.load(open(os.environ['POE2_CALCS'], encoding='utf-8'))
st = [x['Id'] for x in dat.table('Stats')]
fn = {r['name']: int(r['calculator'], 16) for r in R}


def code_reads():
    raw = open(os.environ['POE2_EXE'], 'rb').read()
    pe = pefile.PE(data=raw, fast_load=True)
    base = pe.OPTIONAL_HEADER.ImageBase
    text, pdata = (next(s for s in pe.sections if s.Name.startswith(n)) for n in (b'.text', b'.pdata'))
    code, at = raw[text.PointerToRawData:text.PointerToRawData + text.SizeOfRawData], text.VirtualAddress
    offset = lambda r: next(s.PointerToRawData + r - s.VirtualAddress for s in pe.sections  # noqa: E731
                            if s.VirtualAddress <= r < s.VirtualAddress + s.SizeOfRawData)
    parts = {}
    for i in range(pdata.PointerToRawData, pdata.PointerToRawData + pdata.Misc_VirtualSize - 11, 12):
        b, e, u = part = struct.unpack_from('<III', raw, i)
        while b and raw[offset(u)] >> 3 & 4:   # chained unwind data: a part of an earlier function
            b, _, u = struct.unpack_from('<III', raw, offset(u) + 4 + 2 * ((raw[offset(u) + 2] + 1) & ~1))
        if b:
            parts.setdefault(b, []).append(part[:2])
    out, blind = {}, []
    for name, f in fn.items():
        keys = set()
        for b, e in parts.get(f - base, []) if f else []:
            c = code[b - at:e - at]
            for i in range(len(c) - 4):
                if c[i] != 0xe8 or base + b + i + 5 + struct.unpack_from('<i', c, i + 1)[0] not in (emu.LOOKUP, emu.GET, emu.FLAG):
                    continue
                j, k = i, 0
                while j >= 0 and not 0 < k <= len(st):
                    j = c.rfind(b'\xba', max(0, i - 40), j)
                    k = struct.unpack_from('<I', c, j + 1)[0] if j >= 0 else 0
                keys.add(k if j >= 0 else 0)
        if 0 in keys or f and f - base not in parts:
            blind.append(name)
        out[name] = {st[k - 1] for k in keys if k}
    return out, blind


code, blind = code_reads()
inputs = {r['name']: (set(r['deps']) | code[r['name']]) - {r['name']} for r in R}
used = {}
for name, ds in inputs.items():
    for d in ds:
        used.setdefault(d, set()).add(name)
sent = {st[k - 1] for k in {*TOTALS, *ENDS}}


def ways(first):
    """The stats named after a speed and so on behind `first`, each with the way there."""
    path, turn, found = {first: None}, [first], []
    for x in turn:
        if FORETOLD.search(x):
            w = [x]
            while path[w[-1]]:
                w.append(path[w[-1]])
            found.append(' < '.join(w))
        for u in sorted(used.get(x, ())):
            if u not in path and u not in sent:
                path[u] = x
                turn.append(u)
    return found


def tried(total, reader, gate):
    f, others = fn[reader], sorted(inputs[reader] - {total})
    gates = [d for d in others if gate.search(d)]
    free = [d for d in others if d not in gates]
    values, seen = (0, 1, 3, 5, 40), 0

    def run(table, v):
        nonlocal seen
        out = emu.run(f, {**table, total: v})
        seen += emu.KEY[total] in emu._read
        return out
    rng = random.Random(1)
    tables = [{}] + [{d: v} for d in free for v in values[1:]] + [dict.fromkeys(free, v) for v in values[1:]]
    tables += [{d: v for d in free if d != out} for out in free for v in values[1:]]
    tables += [{d: rng.choice(values) for d in free} for _ in range(200)]
    for t in tables:
        if len({run(t, v) for v in values}) > 1:
            for d in list(t):   # only what it takes
                less = {k: v for k, v in t.items() if k != d}
                if len({run(less, v) for v in values}) > 1:
                    t = less
            return f'BROKEN by {t}'
    held = seen
    opens = [g for g in gates if any(len({run({**t, g: w}, v) for v in values}) > 1 for t, w in itertools.product(tables[::3], (1, 40)))]
    return f'holds ({len(tables)} tables, total read {held} times), opens with {opens or gates or "nothing"}'


only = [int(a, 16) for a in sys.argv[1:]]
for key, gate in TOTALS.items():
    if only and key not in only:
        continue
    total, gate = st[key - 1], re.compile(gate)
    print(f'== {key:#x} {total}')
    for reader in sorted(used.get(total, ())):
        if reader in sent or not (w := ways(reader)):
            continue
        what = tried(total, reader, gate) if fn[reader] else 'only noted' + ('' if gate.search(reader) else ', NO GATE')
        print(f'   {reader}: {what}\n      {len(w)} ways, one: {min(w, key=len)[:200]}')
print(f'{len(blind)} calculators with a key the graph cannot see:', ' '.join(b for b in blind if FORETOLD.search(b)))
