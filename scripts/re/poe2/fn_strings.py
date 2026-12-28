"""The strings a function refers to (rip-relative loads of ASCII or UTF-16 text in .rdata / .data), and the same for its
callers up to a depth: a quick way to name what a C→S builder or an S→C handler belongs to (a UI panel's element
names, ClientStrings ids, sounds, option names). PORTING-POE2.md, wave 110.

    python scripts/re/poe2/fn_strings.py [--up N] <hex va>...

Each line: the function (its primary start, chained .pdata fragments followed), the referencing instruction, and the
text. --up N also lists the callers' strings, N levels up (default 1).
"""
import sys

from msg_catalogue import body_end, callers, primary_start
from pe2 import BASE, SECTIONS, disasm, read, rip_target

DATA_LO = BASE + SECTIONS['.rdata'][0]
DATA_HI = BASE + SECTIONS['.data'][0] + SECTIONS['.data'][1]


def text_at(addr):
    try:
        raw = read(addr, 160)
    except ValueError:
        return None
    # UTF-16LE: printable characters in the even bytes, zeros in the odd ones
    if len(raw) > 7 and all(32 <= raw[k] < 127 and raw[k + 1] == 0 for k in range(0, 8, 2)):
        out = []
        for k in range(0, len(raw) - 1, 2):
            if raw[k + 1] or not 32 <= raw[k] < 127: break
            out.append(chr(raw[k]))
        return 'L"' + ''.join(out) + '"'
    out = []
    for b in raw:
        if not 32 <= b < 127: break
        out.append(chr(b))
    return '"' + ''.join(out) + '"' if len(out) >= 4 and raw[len(out)] == 0 else None


def strings_of(func):
    start = primary_start(func) or func
    out = []
    try:
        insns = disasm(start, body_end(start))
    except Exception:
        return out
    for i in insns:
        t = rip_target(i)
        if t and DATA_LO <= t < DATA_HI:
            s = text_at(t)
            if s: out.append((i.address, t, s))
    return out


def show(func, up, depth=0, seen=None):
    seen = seen if seen is not None else set()
    start = primary_start(func) or func
    if start in seen: return
    seen.add(start)
    pad = '  ' * depth
    print(f'{pad}== {start:x}')
    for at, t, s in strings_of(start):
        print(f'{pad}  {at:x} -> {t:x} {s}')
    if depth < up:
        for c in sorted(set(primary_start(s) or s for s in callers(start)))[:12]:
            show(c, up, depth + 1, seen)


if __name__ == '__main__':
    args = sys.argv[1:]
    up = 1
    if args and args[0] == '--up':
        up = int(args[1]); args = args[2:]
    for a in args:
        show(int(a, 16), up)
