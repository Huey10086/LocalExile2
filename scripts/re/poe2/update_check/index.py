"""Fingerprints of every function of the client (Agents/docs/poe2-update-check.md).

A function's code is reduced to its instructions with every number, address and displacement masked, and hashed:
`l0` is that hash, `l1` adds the l0 of what it calls and the hashes of the strings it uses, `l2` adds the l1 of what it
calls. An update that only moves code keeps all three; a changed callee keeps l0. A fingerprint only counts as an
identity when exactly one function of the whole executable has it, so the counts are kept too.

`shingles` (functions a message touches only) are hashes of every four consecutive mnemonics, for a function whose code
changed a little. No code is kept: everything stored is a truncated hash.
"""
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
import hashlib
import os
import pickle
import re

import pe2
from pe2 import BASE, SECTIONS, _pd, _tv, _tvs, md, read

NUMBER = re.compile(r'0x[0-9a-f]+|\b\d+\b')
TEXT = BASE + _tv, BASE + _tv + _tvs
VERSION = 1


def digest(parts, size=8):
    return hashlib.blake2b('\n'.join(parts).encode(), digest_size=size).hexdigest()


def string_at(addr):
    """The printable narrow or wide string at an .rdata address, or None."""
    va, vs, _, rs = SECTIONS['.rdata']
    if not BASE + va <= addr < BASE + va + min(vs, rs) - 8: return None
    blob = read(addr, min(120, BASE + va + min(vs, rs) - addr))
    for step in (1, 2):
        raw = blob[::step]
        if step == 2 and any(blob[1:12:2]): continue
        end = raw.find(b'\0')
        end = len(raw) if end < 0 else end
        if end >= 5 and all(32 <= c < 127 for c in raw[:end]): return raw[:end].decode()
    return None


def scan(begin, end):
    """(masked instruction lines, direct call / jump targets out of the function, strings) of one code range."""
    lines, calls, strings = [], [], []
    for a, size, mnemonic, op in md.disasm_lite(read(begin, end - begin), begin):
        if (mnemonic == 'call' or mnemonic[0] == 'j') and op.startswith('0x'):
            t = int(op, 16)
            if not begin <= t < end: calls.append(t)
            lines.append(mnemonic)
            continue
        if '[rip' in op:
            i = op.index('[rip')
            j = op.index(']', i)
            t = a + size + int(op[i + 4:j].replace(' ', '') or '0', 0)
            if mnemonic == 'lea':
                s = string_at(t)
                if s: strings.append(s)
                elif TEXT[0] <= t < TEXT[1]: calls.append(t)
            op = op[:i] + '[R]' + op[j + 1:]
        lines.append(f"{mnemonic} {NUMBER.sub('#', op)}")
    return lines, calls, strings


def _chunk(bounds):
    out = {}
    for b, e in bounds:
        lines, calls, strings = scan(b, e)
        out[b] = len(lines), digest(lines), calls, [digest([s]) for s in strings]
    return out


def shingles(lines, limit=400):
    """Hashes (32 bits) of each four consecutive mnemonics; the smallest `limit` of them for a long function."""
    names = [l.split(' ', 1)[0] for l in lines]
    all_ = {int(digest(names[i:i + 4], 4), 16) for i in range(max(1, len(names) - 3))}
    return sorted(all_)[:limit]


class Index:
    """{function start: [instructions, l0, l1, l2]} with the number of functions sharing each fingerprint."""

    def __init__(self, functions):
        l0 = {a: f[1] for a, f in functions.items()}
        l1 = {a: digest([f[1]] + [l0.get(t, '-') for t in f[2]] + f[3]) for a, f in functions.items()}
        l2 = {a: digest([l1[a]] + [l1.get(t, '-') for t in f[2]]) for a, f in functions.items()}
        self.of = {a: (f[0], l0[a], l1[a], l2[a]) for a, f in functions.items()}
        self.counts = Counter(h for x in self.of.values() for h in set(x[1:]))
        self.functions = functions

    @classmethod
    def build(cls, cache=None, workers=4):
        if cache and os.path.exists(cache):
            with open(cache, 'rb') as f:
                version, functions = pickle.load(f)
            if version == VERSION: return cls(functions)
        bounds = [(BASE + int(b), BASE + int(e)) for b, e, _ in _pd.tolist() if e > b]
        parts = [bounds[i::workers * 8] for i in range(workers * 8)]
        functions = {}
        with ProcessPoolExecutor(workers) as pool:
            for got in pool.map(_chunk, parts): functions.update(got)
        if cache:
            os.makedirs(os.path.dirname(os.path.abspath(cache)), exist_ok=True)
            with open(cache, 'wb') as f: pickle.dump((VERSION, functions), f)
        return cls(functions)

    def fingerprint(self, addr, end=None):
        """The stored form of one function: size, hashes with their counts, shingles."""
        got = self.of.get(addr)
        lines = scan(addr, end)[0] if end else []
        if got is None:
            if not lines: return None
            h = digest(lines)      # a leaf without a .pdata entry: known by its own code only
            return dict(n=len(lines), l0=h, c0=0, sh=shingles(lines))
        n, a, b, c = got
        return dict(n=n, l0=a, l1=b, l2=c, c0=self.counts[a], c1=self.counts[b], c2=self.counts[c],
                    **({'sh': shingles(lines)} if lines else {}))
