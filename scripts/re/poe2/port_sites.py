"""Finds a function of one PoE2 client build in another build by its content, and maps addresses and structure offsets.

    python scripts/re/poe2/port_sites.py <old exe> <new exe> <hex va of the old build>...  [--offsets] [--json out.json]

An address may be inside a function (a hook in its middle): it is mapped through the aligned instructions. For each
address the tool compares the old function with every function of the new build and prints the best and second best
candidates. The score is the share of the old function's instruction 4-grams (registers and mnemonics, numbers masked),
weighted by how rare each is in the new build, that the candidate holds: 1.0 is the same code. The two builds' numbers are
then compared over the aligned instructions; --offsets prints how each structure offset moved and how often.
A candidate is only evidence: confirm it by its strings, its callers or its class before using it. Needs capstone, numpy.
Reads both files only.
"""
import argparse
import collections
import difflib
import json
import math
import re
import struct
import sys

import capstone

IMAGE = 0x140000000
_hex = re.compile(r'0x[0-9a-f]+|\b\d+\b')
_rip = re.compile(r'\[rip [+-] 0x[0-9a-f]+\]')


class Image:
    def __init__(self, path):
        self.data = d = open(path, 'rb').read()
        pe = struct.unpack_from('<I', d, 0x3c)[0]
        count, optional = struct.unpack_from('<H', d, pe + 6)[0], struct.unpack_from('<H', d, pe + 20)[0]
        self.sections = {}
        for i in range(count):
            o = pe + 24 + optional + 40 * i
            vs, rva, rs, raw = struct.unpack_from('<IIII', d, o + 8)
            self.sections[d[o:o + 8].rstrip(b'\0').decode()] = (rva, vs, raw, rs)
        rva, size, raw, _ = self.sections['.pdata']
        rows = [struct.unpack_from('<III', d, raw + k) for k in range(0, size - 11, 12)]
        self.functions = []
        for b, e, u in sorted(r for r in rows if r[0]):
            # A chained entry continues the function before it (UNW_FLAG_CHAININFO).
            o = self.offset(IMAGE + u)
            if o is not None and d[o] >> 3 & 4 and self.functions and self.functions[-1][1] == IMAGE + b:
                self.functions[-1][1] = IMAGE + e
            else:
                self.functions.append([IMAGE + b, IMAGE + e])
        self.md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)

    def offset(self, va):
        rva = va - IMAGE
        for v, vs, raw, rs in self.sections.values():
            if v <= rva < v + min(vs, rs):
                return raw + rva - v
        return None

    def read(self, va, n):
        o = self.offset(va)
        return self.data[o:o + n]

    def function(self, va):
        for b, e in self.functions:
            if b <= va < e:
                return b, e
        # A leaf function has no .pdata: up to the padding after its last instruction.
        o = self.offset(va)
        end = self.data.find(b'\xcc\xcc', o, o + 0x1000)
        return va, va + (end - o if end > 0 else 0x100)

    def lines(self, bounds):
        b, e = bounds
        return [(a, m, o) for a, _, m, o in self.md.disasm_lite(self.read(b, e - b), b)]


def token(m, o):
    if o.startswith('0x'):
        return m
    return m + ' ' + _hex.sub('#', _rip.sub('[rip]', o))


def grams(tokens):
    return {hash(tuple(tokens[i:i + 4])) for i in range(len(tokens) - 3)} or {hash(tuple(tokens))}


def align(old, new):
    """Pairs of equal instructions (indexes) of two disassembled functions."""
    a, b = [token(m, o) for _, m, o in old], [token(m, o) for _, m, o in new]
    for s in difflib.SequenceMatcher(None, a, b, autojunk=False).get_matching_blocks():
        for k in range(s.size):
            yield s.a + k, s.b + k


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument('old'); ap.add_argument('new'); ap.add_argument('va', nargs='+')
    ap.add_argument('--offsets', action='store_true'); ap.add_argument('--json')
    args = ap.parse_args()
    old, new = Image(args.old), Image(args.new)
    wanted = [int(v, 16) for v in args.va]
    bounds = {va: old.function(va) for va in wanted}
    targets = {b: old.lines(b) for b in set(bounds.values())}
    want = {b: grams([token(m, o) for _, m, o in t]) for b, t in targets.items()}
    every = set().union(*want.values())
    print(f'{len(new.functions)} functions in the new build, {len(targets)} to find', file=sys.stderr)

    # One pass over the new build: only the grams of the wanted functions are kept.
    cache, seen, frequency = {}, {}, collections.Counter()
    for n, f in enumerate(new.functions):
        tokens = []
        for _, _, m, o in new.md.disasm_lite(new.read(f[0], f[1] - f[0]), f[0]):
            key = (m, o)
            t = cache.get(key)
            if t is None:
                t = token(m, o)
                if len(cache) < 2_000_000:
                    cache[key] = t
            tokens.append(t)
        hit = grams(tokens) & every
        if hit:
            seen[n] = (hit, max(1, len(tokens) - 3))
            frequency.update(hit)
    total = len(new.functions)
    weight = {g: math.log(total / frequency[g]) if frequency[g] else math.log(total) for g in every}

    result = {}
    for b, tokens in targets.items():
        w = want[b]
        full = sum(weight[g] for g in w)
        ranked = []
        for n, (hit, size) in seen.items():
            common = hit & w
            if common:
                share = sum(weight[g] for g in common) / full
                # A candidate much larger than the function holds it by chance (or it was inlined there).
                ranked.append((share * min(1, len(w) / size) ** 0.25, share, n))
        ranked.sort(reverse=True)
        result[b] = [(round(r[0], 3), round(r[1], 3), new.functions[r[2]]) for r in ranked[:3]]

    report = []
    for va in wanted:
        b = bounds[va]
        top = result[b]
        row = {'old': hex(va), 'function': hex(b[0]), 'size': b[1] - b[0]}
        if top:
            best = tuple(top[0][2])
            a, c = targets[b], new.lines(best)
            pairs = list(align(a, c))
            at = {a[i][0]: c[k][0] for i, k in pairs}
            row.update(new=hex(at[va]) if va in at else None if va != b[0] else hex(best[0]), candidate=hex(best[0]), new_size=best[1] - best[0],
                       score=top[0][0], second=top[1][0] if len(top) > 1 else 0, runner_up=hex(top[1][2][0]) if len(top) > 1 else None,
                       aligned=round(len(pairs) / max(1, len(a)), 3), bytes=new.read(at.get(va, best[0]), 24).hex())
            if args.offsets:
                moved = collections.Counter()
                for i, k in pairs:
                    if 'rip' in a[i][2] or a[i][2].startswith('0x') or 'rsp' in a[i][2] or 'rbp' in a[i][2]:
                        continue
                    for x, y in zip(_hex.findall(a[i][2]), _hex.findall(c[k][2])):
                        if int(x, 0) >= 0x20:
                            moved[(x, y)] += 1
                row['offsets'] = {f'{x}->{y}': n for (x, y), n in sorted(moved.items(), key=lambda p: int(p[0][0], 0))}
        report.append(row)
        print(json.dumps(row))
    if args.json:
        json.dump(report, open(args.json, 'w'), indent=1)


if __name__ == '__main__':
    main()
