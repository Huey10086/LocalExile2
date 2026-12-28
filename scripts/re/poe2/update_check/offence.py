"""Replays the committed offence test vectors (tests/GameServer.Core.Tests/Data) on another build's stat calculators, and
compares the calculator registry with the reference's (Agents/docs/poe2-offence-calc.md, poe2-update-check.md).

The vectors are this project's own inputs with the known build's results. A calculator is found by its stat's name in
the new build's registry, and runs under the emulator (calc_emu.py), never in the client.
"""
import json
import os

from index import digest

VECTORS = 'poe2-offence-vectors', 'poe2-stat-sum-vectors'


def vectors(repo, base):
    """The committed files with the base build's results: 1.0 has its own."""
    folder = os.path.join(repo, 'tests', 'GameServer.Core.Tests', 'Data')
    later = [os.path.join(folder, f'{v}-100.json') for v in VECTORS]
    return later if base != '26744644' and all(map(os.path.exists, later)) else [os.path.join(folder, f'{v}.json') for v in VECTORS]


def registry(functions):
    """[{key, calculator, deps}] of this executable, with the registrar at the address found for it."""
    import stat_calculators
    stat_calculators.REGISTRAR = functions['stat registrar']
    return stat_calculators.registry()


def snapshot(index, rows, names):
    """{hash of the stat's name: [hash of its calculator's code, hash of its inputs' names]}."""
    def name(k): return names[k - 1] if 0 < k <= len(names) else f'?{k:#x}'
    out = {}
    for r in rows:
        code = index.of.get(r['calculator'])
        out[digest([name(r['key'])], 5)] = [code[1][:10] if code else '-', digest(sorted(name(d) for d in r['deps']), 5)]
    return out


def compare(old, new, names):
    called = {digest([n], 5): n for n in names}
    both = set(old) & set(new)
    changed = [k for k in both if old[k] != new[k]]
    return dict(calculators=[len(old), len(new)], same=len(both) - len(changed),
                codeChanged=sorted(called.get(k, k) for k in changed if old[k][0] != new[k][0]),
                inputsChanged=sorted(called.get(k, k) for k in changed if old[k][1] != new[k][1]),
                added=sorted(called.get(k, k) for k in set(new) - set(old)), removed=len(set(old) - set(new)))


def replay(paths, functions, rows, names):
    """The vectors on this build: {"same": n, "different": {...}, "not run": {...}}."""
    import calc_emu as emu
    emu.LOOKUP, emu.GET, emu.FLAG = (functions[k] for k in ('stat lookup', 'stat get', 'stat flag'))
    at = {names[r['key'] - 1]: r['calculator'] for r in rows if 0 < r['key'] <= len(names) and r['calculator']}
    same, different, skipped = {}, {}, {}
    for path in paths:
        with open(path, encoding='utf-8') as f: cases = json.load(f)
        for c in cases['cases'] if isinstance(cases, dict) else cases:
            n = c['name']
            gone = sorted(s for s in c['stats'] if s not in emu.KEY)
            if n not in at or gone:
                skipped.setdefault(n, 'not a registered stat' if n not in at else 'inputs without a stat of that name: ' + ', '.join(gone))
                continue
            try:
                got = emu.run(at[n], c['stats'])
            except Exception as e:      # unicorn's UcError and a bad read: one calculator, not the run
                skipped.setdefault(n, f'the emulator stopped ({type(e).__name__})')
                continue
            if got == c['value']: same[n] = same.get(n, 0) + 1
            else: different.setdefault(n, []).append(dict(stats=c['stats'], known=c['value'], now=got))
    return dict(vectors=[os.path.basename(p) for p in paths], same=len(set(same) - set(different)), cases=sum(same.values()),
                different={n: dict(cases=len(l), example=l[0]) for n, l in sorted(different.items())}, notRun=dict(sorted(skipped.items())))
