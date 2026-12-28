"""What each stat does in the 1.0 client's own stat calculators (Steam build 27491293), and under which condition.

    POE2_EXE=<1.0 PathOfExileSteam.exe> POE2_BUNDLES=<1.0 Bundles2> python scripts/re/poe2/stat_conditions.py --out rules.json [--stats FILE]

For every stat (default: the ones of the passive tree's nodes and of the item mods) and every calculator of the client's registry
(stat_calculators.py) that names it among its inputs, the calculator is run under unicorn (calc_emu.py) with the stat alone,
then with the stat and one other input, then with two others. The result is a list of rules per stat:

    {"into": the virtual stat the calculator gives, "at": its address, "when": the other inputs it needs ([] for none),
     "gives": what a value of 100 changes the result by}

"when" {name: 1} is a flag or a count of one, {name: 100} an input that had to be large; a name with 0 is one that has to be absent
is not looked for. "gives" 100 is the plain sum the stats called "increased" make. A calculator whose result is a product
(a "_final") is run on a neutral table, so its rule says that the stat has a part in it, not the whole formula.
A stat with no rule in any calculator is one the client leaves to the server: its calculators do not read it, or need more.
"""
import argparse
import collections
import itertools
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, HERE)
import calc_emu as emu  # noqa: E402
import stat_calculators  # noqa: E402

emu.LOOKUP, emu.GET, emu.FLAG = 0x142b74a70, 0x1426397e0, 0x142639860
stat_calculators.REGISTRAR = 0x1426398f0
MOST_PAIRS, MOST_DEPS = 25, 60   # pairs are only tried in calculators this small


def wanted(path):
    if path:
        return [line.strip() for line in open(path, encoding="utf-8") if line.strip()]
    found = set()
    for e in json.load(open(os.path.join(REPO, "data", "poe2", "passives.json"), encoding="utf-8")):
        found |= {s[0] for s in e["stats"]}

    def walk(x):
        if isinstance(x, dict):
            for k, v in x.items():
                if isinstance(k, str) and k in emu.KEY:
                    found.add(k)
                walk(v)
        elif isinstance(x, list):
            for v in x:
                walk(v)
        elif isinstance(x, str) and x in emu.KEY:
            found.add(x)
    walk(json.load(open(os.path.join(REPO, "data", "poe2", "mods.json"), encoding="utf-8")))
    return sorted(found)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--stats")
    args = ap.parse_args()
    registry = [r for r in stat_calculators.registry() if r["calculator"] and 0 < r["key"] <= len(emu._stats)]
    readers = collections.defaultdict(list)
    for r in registry:
        for d in set(r["deps"]):
            readers[d].append(r)
    failed = collections.Counter()

    def run(fn, table):
        try:
            return emu.run(fn, table)
        except Exception as ex:   # an address the emulator does not have: a calculator that needs more than stats
            failed[f"{fn:#x}: {ex}"] += 1
            return None

    out = {}
    for stat in wanted(args.stats):
        if stat not in emu.KEY:
            continue
        rules, seen = [], []
        for r in readers.get(emu.KEY[stat], []):
            fn, into = r["calculator"], emu.name(r["key"])
            seen.append(into)

            def gives(others):
                a, b = run(fn, {**others, stat: 100}), run(fn, others)
                return None if a is None or b is None or a == b else a - b

            def rule(others):
                g = gives(others)
                if g is None:
                    return False
                rules.append({"into": into, "at": f"{fn:#x}", "when": others, "gives": g})
                return True

            if rule({}):
                continue
            deps = [emu.name(d) for d in r["deps"] if d != emu.KEY[stat] and 0 < d <= len(emu._stats)]
            if not any([rule({d: v}) for d in deps for v in (1, 100)]):
                # Only inputs the calculator reads at all with the stat set can be part of its condition.
                run(fn, {stat: 100})
                if len(deps) > MOST_DEPS:
                    continue
                near = [n for n in dict.fromkeys(emu.name(k) for k in emu._read) if n != stat][:MOST_PAIRS]
                for a in near:
                    for b in deps:
                        if a != b and rule({a: 1, b: 1}):
                            break
        out[stat] = {"readers": seen, "rules": rules}
        if len(out) % 50 == 0:
            print(len(out), stat, flush=True)
    json.dump(out, open(args.out, "w", encoding="utf-8", newline="\n"), indent=1)
    print(f"{len(out)} stats: {sum(1 for v in out.values() if v['rules'])} with a rule, "
          f"{sum(1 for v in out.values() if v['readers'] and not v['rules'])} read without one found, "
          f"{sum(1 for v in out.values() if not v['readers'])} read by no calculator; {len(failed)} emulator failures", file=sys.stderr)


if __name__ == "__main__":
    main()
