"""The conditional inputs of the client's offence calculators (build 27491293), which offence_calcs.py leaves out: an increase that
counts for a projectile, with a bow, for each charge, "recently" ... Each calculator in the closure of the damage, critical hit,
accuracy and speed stats is run as machine code (calc_emu.py). An input that does nothing alone is run again with all the others set
to one value; where it then counts, the set is halved until only what it needs is left. Each needed stat is one condition:

    flag    not 0
    in      one of these values (a weapon's type)
    least   at least N
    per     once for every N of it, in whole steps; share: value x condition / N, cut toward 0
    upto    as per, at most so much
    part    value x condition / 100, to the nearest
    over    one for every (the input's own value) of it, whatever the input's name says ("+1% per X armour")

Every rule is run again with random values and written only if it gives the calculator's result; the rest is in "odd" of the JSON.
What has to be absent ("if you have not been hit recently", "while stationary") is looked for by --from: an input that counts is run
again with every other one the calculator reads (absent()). Not found: a rule that needs two different values at once.

    POE2_EXE=... POE2_BUNDLES=... POE2_CALCS=registry.json python scripts/re/poe2/offence_conditions.py --json FILE [--again FILE]
    ... --from FILE --cs src/GameServer.Core/World/Poe2OffenceConditions100.cs --vectors tests/GameServer.Core.Tests/Data/poe2-condition-vectors-100.json

--again takes an earlier result and works out only what that one left in "odd" with the stats it needs.
"""
import json
import multiprocessing
import os
import random
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import client_calc as cc  # noqa: E402
import offence_calcs as oc  # noqa: E402

emu = cc.emu
V = 100
VALUES = (1, 1000, *range(2, 41))   # the weapon types are small numbers
STEPS = (1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 15, 16, 20, 25, 30, 40, 50, 60, 75, 80, 100, 120, 150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 750, 1000)
# The pools, defences and costs are worked out elsewhere in the server (Poe2CharacterStats, Poe2ItemProperties ...): their
# calculators are not written, and they count here only as the value a rule reads.
ELSEWHERE = re.compile(r'armour|evasion|energy_shield|maximum_life|maximum_mana|_life_|ward|block|distance|duration|reservation|_cost|'
                       r'resist|tribute|strength|dexterity|intelligence|area_of_effect|fortif|detonation|light_radius|presence|manaweave')
ROOTS = [r for r in oc.ROOTS if not r.startswith('off_hand')]


def run(fn, table):
    try:
        return emu.run(fn, table)
    except Exception:  # noqa: BLE001
        return None


def closure():
    seen, todo = {}, list(ROOTS)
    while todo:
        n = todo.pop()
        if n in seen or not cc._registry.get(n, (0, []))[0] or ELSEWHERE.search(n):
            continue
        seen[n] = cc._registry[n]
        todo += seen[n][1]
    return seen


def modifier(n):
    return '%' in n or '_+' in n or 'permyriad' in n


def read(fn, d, deps):
    """The calculator's inputs, with those it reads beside its registered ones while d is set (skill_is_attack, the charges)."""
    known = list(deps)
    for k in (0, 1, 1000):
        while run(fn, {d: V, **{c: k for c in known if k and c != d and not modifier(c)}}) is not None:
            new = [n for n in dict.fromkeys(emu.name(x) for x in emu._read) if n in emu.KEY and n not in known]
            if not new:
                break
            known += new
    return known


def gives(fn, d, v, table):
    a, b = run(fn, {**table, d: v}), run(fn, table)
    return None if a is None or b is None else a - b


def needs(fn, d, others, k):
    """The smallest part of the others, all at k, with which d counts."""
    ok = lambda cs: bool(gives(fn, d, V, {c: k for c in cs}))  # noqa: E731
    if not ok(others):
        return None
    left, size = list(others), max(1, len(others) // 2)
    while True:
        i, cut = 0, False
        while i < len(left):
            rest = left[:i] + left[i + size:]
            if ok(rest):
                left, cut = rest, True
            else:
                i += size
        if size == 1 and not cut:
            return left
        size = max(1, size // 2)


def nearest(x):
    return int(x + 0.5)


def kind(fn, d, c, rest, unit):
    """How d counts with the value of c, the other conditions standing at rest; unit: what 1 of d gives."""
    at = lambda v, k: gives(fn, d, v, {**rest, c: k})  # noqa: E731
    small = [k for k in range(1, 32) if at(V, k)]
    if c.endswith(('_weapon_type', '_wieldable_type')):   # there are no others, and some calculators look the type up in a table
        return ['in', small] if small and all(at(V, k) == V * unit for k in small) else None
    if all(at(V, k) in (0, V * unit) for k in (*small, 32, 60, 1000)) and (small or at(V, 1000)):
        steps = [k for k in range(1, 61) if at(V, k)]
        if at(V, 1000) and (not steps or steps == list(range(steps[0], 61))):
            if steps:
                return ['flag', []] if steps[0] == 1 else ['least', [steps[0]]]
            low, high = 60, 1000
            while high - low > 1:
                mid = (low + high) // 2
                low, high = (low, mid) if at(V, mid) else (mid, high)
            return ['least', [high]]
        if small:
            return ['in', small]   # a bit test: 1000 stands for 1000 % 32
    for name, want in (('per', lambda v, k, n: v * (k // n)), ('share', lambda v, k, n: int(v * k / n))):
        for n in STEPS:
            if all(at(v, k) == unit * want(v, k, n) for v, k in ((100, n), (3, 1000), (7, 333), (1, 77), (11, 59), (10, 2 * n))):
                return [name, [n]]
    if all(at(v, k) == unit * nearest(v * k / 100) for v, k in ((100, 7), (3, 50), (3, 1000), (7, 333), (11, 59), (1, 49))):
        return ['part', []]
    cap = at(V, 1000)
    if cap and 0 < cap * unit < 1000 * V:
        for n in STEPS:
            if all(at(v, k) == unit * min(abs(cap), v * (k // n)) for v, k in ((1, n), (1, 7 * n), (2, 5 * n), (3, 2 * n - 1), (50, 30 * n))):
                return ['upto', [n, abs(cap)]]
    if all(at(v, k) == unit * (k // v) for v, k in ((100, 1000), (7, 333), (3, 100), (50, 49), (11, 59))):
        return ['over', []]   # one for every (the stat's own value) of the condition
    return None


def holds(fn, d, conditions, unit, rng):
    for _ in range(6):
        v, table, want = rng.randint(1, 60), {}, None
        want = float(v)
        for c, (how, args) in conditions:
            k = (1 if how == 'flag' else rng.choice(args) if how == 'in' else args[0] + rng.randint(0, 3) if how == 'least'
                 else rng.randint(0, 2000) if how in ('over', 'part') else rng.randint(0, 5) * args[0] + rng.randint(0, args[0] - 1))
            table[c] = k
            want = want * (k // args[0]) if how == 'per' else want * k / args[0] if how == 'share' else (k // v if how == 'over'
                    else nearest(want * k / 100) if how == 'part' else min(args[1], want * (k // args[0])) if how == 'upto' else want)
        if gives(fn, d, v, table) != unit * int(want + 1e-9):
            return False
    return True


def judge(n, fn, d, need, k, rng):
    unit = 100 if n.endswith('permyriad_final') and 'permyriad' not in d else 1
    if gives(fn, d, V, {c: k for c in need}) < 0:
        unit = -unit
    kinds = [(c, kind(fn, d, c, {x: k for x in need if x != c}, unit)) for c in need]
    ok = all(q for _, q in kinds) and holds(fn, d, kinds, unit, rng)
    rule = {'input': d, 'when': [[c, q[0], q[1]] for c, q in kinds if q]}
    if unit < 0:
        rule['minus'] = True
    return ok, rule, {'input': d, 'needs': need, 'at': k, 'kinds': kinds}


def rules(item):
    n, fn, deps, known = item
    rng = random.Random(n)
    deps = list(dict.fromkeys(d for d in deps if d in emu.KEY))
    found, odd = [], []
    if known:   # only the ones an earlier run could not name
        for o in known:
            ok, rule, left = judge(n, fn, o['input'], o['needs'], o['at'], rng)
            (found if ok else odd).append(rule if ok else left)
        return n, found, odd
    for d in deps:
        if not modifier(d) or gives(fn, d, V, {}) != 0:
            continue
        others = [c for c in read(fn, d, deps) if c != d and not modifier(c)]
        tried = False
        for k in VALUES:
            need = needs(fn, d, others, k)
            if need is None:
                continue
            tried = True
            ok, rule, left = judge(n, fn, d, need, k, rng)
            if not ok:
                odd.append(left)
                break
            if rule not in found:
                found.append(rule)
            others = [c for c in others if c not in need]   # it may count another way too
        if not tried:
            odd.append({'input': d})
    return n, found, odd


# A sum but for the fixed values of the daggers' old implicits, which no item of this build has.
CONSTANTS = {'stable_combined_critical_strike_chance_+%'}
# Worked out by hand in the session, where the state behind them is.
BY_HAND = {'elemental_damage_+%_final_per_50_resonance', 'empower_barrage_damage_-%_final_with_repeated_projectiles'}


def needed(fn, rule, rng):
    """The rule without the conditions it counts without: halving the set can leave one that only looked needed."""
    when = rule['when']
    for w in list(when):
        rest = {**rule, 'when': [x for x in when if x != w]}
        if not rest['when']:
            break
        state = met(rest, rng)
        with_it, without = run(fn, {**state, rule['input']: 20}), run(fn, state)
        if None not in (with_it, without) and with_it != without:
            when = rest['when']
    return {**rule, 'when': when}


def written(result):
    """The rules the evaluator needs, and the calculators only reached by one of them."""
    registry, rng = {n: v for n, v in cc._registry.items() if v[0]}, random.Random(20261225)
    classes, wanted, todo = {}, {}, list(ROOTS)
    while todo:
        n = todo.pop()
        if n in classes or n not in registry or ELSEWHERE.search(n):
            continue
        fn, deps = registry[n]
        # A damage calculator is a product that an increase alone leaves at 0; Poe2OffenceCalc.Damage has it.
        classes[n] = c = {'kind': 'custom'} if n.endswith('_scaled_damage') else oc.classify(n, fn, deps, rng)
        if n in CONSTANTS:
            c.update(kind='sum', terms={})
        c['calculator'] = hex(fn)
        todo += list(c.get('terms', {})) if c['kind'] in ('sum', 'more') else deps
        if c['kind'] == 'custom':
            continue   # its formula is Poe2OffenceStats' own, or none
        keep = [r for r in result['rules'].get(n, []) if r['input'] not in BY_HAND and not r.get('minus') and r['input'] not in c.get('perLevel', {}) and all(w[0] in emu.KEY for w in r['when'])]
        if keep:
            wanted[n] = keep = [needed(fn, r, rng) for r in keep]
            todo += [r['input'] for r in keep]
    return classes, wanted


def absent_of(item):
    n, fn, deps, inputs = item
    out = []
    for d, states in inputs:
        whole = gives(fn, d, V, states)
        if not whole:
            continue
        off = []
        for o in read(fn, d, [x for x in deps if x in emu.KEY]):
            if o == d or o in states or modifier(o) or o not in emu.KEY:
                continue
            at = (1, 3, 6, 10, 16) if o.endswith(('_weapon_type', '_wieldable_type')) else (1, 2, 1000)
            if all(gives(fn, d, V, {**states, o: k}) == 0 for k in at):
                off.append(o)
        # "While at maximum power charges" compares two of them.
        same = [(a, b) for i, a in enumerate(off) for b in off[i + 1:] if all(gives(fn, d, V, {**states, a: k, b: k}) == whole for k in (1, 3, 7))]
        for a, b in same:
            off = [o for o in off if o not in (a, b)]
        if off or same:
            out.append((d, states, off, same))
    return n, out


def absent(classes, wanted):
    """{(calculator, input): (states of which none may hold, pairs that must be equal)} of the inputs that count without them."""
    todo = []
    for n, c in sorted(classes.items()):
        if c['kind'] not in ('sum', 'more'):
            continue
        inputs = [(d, {}) for d in c['terms']] + [(r['input'], met(r, random.Random(n + r['input']))) for r in wanted.get(n, [])]
        todo.append((n, *cc._registry[n], inputs))
    found = {}
    with multiprocessing.Pool(16) as pool:
        for n, out in pool.imap_unordered(absent_of, todo):
            by = {}
            for d, _, off, same in out:
                by.setdefault(d, []).append((off, same))
            for d, several in by.items():
                # Several rules of one input: what turns each of them off.
                off = [o for o in several[0][0] if all(o in s[0] for s in several)]
                same = [p for p in several[0][1] if all(p in s[1] for s in several)]
                if off or same:
                    found[n, d] = (off, same)
    return dict(sorted(found.items()))


def write_cs(classes, wanted, path, off):
    q = oc.cs
    table = open(os.path.join(HERE, '..', '..', '..', 'src', 'GameServer.Core', 'World', 'Poe2StatCalculatorTable100.cs'), encoding='utf-8').read()
    new = {n: c for n, c in sorted(classes.items()) if c['kind'] in ('sum', 'more') and f'[{q(n)}] = [' not in table}
    one = lambda w: f'new({q(w[0])}, Need.{w[1].capitalize()}{"".join(f", {a}" for a in w[2])})'  # noqa: E731
    lines = [
        "// Generated by scripts/re/poe2/offence_conditions.py from the client's stat calculators (Steam build 27491293); do not edit.",
        'namespace GameServer.Core.World;', '',
        '/// <summary>The inputs of the client\'s offence calculators that count only under a condition: "with bows", a projectile\'s, for',
        '/// each frenzy charge, "recently" (scripts/re/poe2/offence_conditions.py; Agents/docs/poe2-damage-order.md). In a sum they are',
        '/// added to the rest, in a combiner each is one more factor. <see cref="Sums"/> and <see cref="Mores"/> are the calculators',
        '/// that only such an input reaches (as in <see cref="Poe2StatCalculatorTable100"/>).</summary>',
        'public static class Poe2OffenceConditions100', '{',
        '    /// <summary>How the value of a condition counts: not 0; at least a; one of the values; once for every a of it; its share of a, cut;',
        '    /// once for every a, at most b in all; that percentage of it, to the nearest; once for every (the input\'s value) of it.</summary>',
        '    public enum Need { Flag, Least, In, Per, Share, Upto, Part, Over }', '',
        '    public readonly record struct When(string Stat, Need How, params int[] Values);', '',
        '    /// <summary>Calculator → its conditional inputs, each with all the conditions it needs.</summary>',
        '    public static readonly IReadOnlyDictionary<string, (string Stat, When[] When)[]> Rules =',
        '        new Dictionary<string, (string Stat, When[] When)[]>(StringComparer.Ordinal)', '        {']
    for n, rules in sorted(wanted.items()):
        lines.append(f'            [{q(n)}] =')
        lines.append('            [')
        lines += [f'                ({q(r["input"])}, [{", ".join(map(one, r["when"]))}]),' for r in sorted(rules, key=lambda r: (r['input'], str(r['when'])))]
        lines.append('            ],')
    lines += ['        };', '', '    /// <summary>(Calculator, input) with several rules of which any one is enough: it counts one time, not once for each.</summary>',
              '    public static readonly IReadOnlySet<(string Calculator, string Stat)> Once = new HashSet<(string, string)>', '    {']
    lines += [f'        ({q(n)}, {q(d)}),' for n, d in once(wanted)[0]] + ['    };']
    lines += ['', '    /// <summary>The calculators that <see cref="Sums"/> or the general table has as a sum, and that multiply their inputs.</summary>',
              '    public static readonly IReadOnlySet<string> Multiplied = new HashSet<string>(StringComparer.Ordinal)', '    {']
    lines += [f'        {q(n)},' for n in pairs(classes, wanted)[0]] + ['    };']
    lines += ['', '    /// <summary>(Calculator, input) → the states of which none may hold: "if you have not been hit recently", "while stationary".</summary>',
              '    public static readonly IReadOnlyDictionary<(string Calculator, string Stat), string[]> Unless = new Dictionary<(string, string), string[]>', '    {']
    lines += [f'        [({q(n)}, {q(d)})] = [{", ".join(map(q, states))}],' for (n, d), (states, _) in off.items() if states] + ['    };']
    lines += ['', '    /// <summary>(Calculator, input) → two values that must be the same: "while at maximum power charges".</summary>',
              '    public static readonly IReadOnlyDictionary<(string Calculator, string Stat), (string A, string B)[]> WhileEqual =',
              '        new Dictionary<(string, string), (string, string)[]>', '    {']
    lines += [f'        [({q(n)}, {q(d)})] = [{", ".join(f"({q(a)}, {q(b)})" for a, b in same)}],' for (n, d), (_, same) in off.items() if same] + ['    };']
    lines += ['', '    public static readonly IReadOnlyDictionary<string, (string Stat, int Weight)[]> Sums =',
              '        new Dictionary<string, (string Stat, int Weight)[]>(StringComparer.Ordinal)', '        {']
    lines += [f'            [{q(n)}] = [{", ".join(f"({q(d)}, {w})" for d, w in sorted(c["terms"].items()))}], // {c["calculator"]}'
              for n, c in new.items() if c['kind'] == 'sum']
    lines += ['        };', '', '    public static readonly IReadOnlyDictionary<string, string[]> Mores =',
              '        new Dictionary<string, string[]>(StringComparer.Ordinal)', '        {']
    lines += [f'            [{q(n)}] = [{", ".join(map(q, c["terms"]))}], // {c["calculator"]}' for n, c in new.items() if c['kind'] == 'more']
    lines += ['        };', '}', '']
    assert not any(c.get('permyriad') or c.get('perLevel') for c in new.values())
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(lines))
    print(f'{path}: {sum(map(len, wanted.values()))} rules in {len(wanted)} calculators, {len(new)} calculators more')


def met(rule, rng):
    """Values with which the conditions of a rule hold."""
    return {c: 1 if how == 'flag' else rng.choice(a) if how == 'in' else a[0] + rng.randint(0, 2) if how == 'least'
            else a[0] * rng.randint(1, 4) + rng.randint(0, a[0] - 1) if how in ('per', 'share', 'upto') else rng.randint(100, 900)
            for c, how, a in rule['when']}


def once(wanted):
    """The inputs with several rules that the calculator takes one time although all of them hold ("if the skill costs life", now or
    per minute), with a vector for each input of several rules."""
    rng, names, cases = random.Random(20261225), [], []
    for n, rules in sorted(wanted.items()):
        fn = cc._registry[n][0]
        for d in sorted({r['input'] for r in rules}):
            several = [r for r in rules if r['input'] == d]
            if len(several) < 2:
                continue
            each = [met(r, rng) for r in several]
            states = {k: v for m in each for k, v in m.items()}
            alone = [run(fn, {**m, d: 10}) - run(fn, m) for m in ({k: states[k] for k in m} for m in each)]
            together = run(fn, {**states, d: 10}) - run(fn, states)
            assert together in (sum(alone), max(alone)), (n, d, alone, together)
            if together != sum(alone):
                names.append((n, d))
            cases.append({'kind': 'condition', 'name': n, 'calculator': hex(fn), 'stats': {**states, d: 10}, 'value': run(fn, {**states, d: 10})})
    return names, cases


def pairs(classes, wanted):
    """The calculators taken for a sum that multiply two different inputs ("more" twice): one input alone looks the same in both.
    With a vector for two inputs of each calculator that hold at once."""
    rng, names, cases = random.Random(20261224), [], []
    for n, rules in sorted(wanted.items()):
        fn, first = cc._registry[n][0], {}
        for r in rules:
            first.setdefault(r['input'], met(r, rng))
        c = classes[n]
        inputs = list(first.items()) + [(d, {}) for d, w in sorted(c['terms'].items() if c['kind'] == 'sum' else [(d, 1) for d in c['terms']]) if w == 1 and d not in first]
        found = 0
        for (a, x), (b, y) in ((p, q) for i, p in enumerate(inputs) for q in inputs[i + 1:]):
            state = {**x, **y}
            values = [run(fn, {**state, **t}) for t in ({}, {a: 40}, {b: 50}, {a: 40, b: 50})]
            if None in values or values[0] != 0 or not values[1] or not values[2]:
                continue
            product = c['kind'] == 'sum' and values[3] != values[1] + values[2]
            if product and round((100 + values[1]) * (100 + values[2]) / 100 - 100) != values[3]:
                continue   # neither: another formula
            if product and n not in names:
                names.append(n)
            cases.append({'kind': 'condition', 'name': n, 'calculator': hex(fn), 'stats': {**state, a: 40, b: 50}, 'value': values[3]})
            found += 1
            if found == 6:
                break
    return names, cases


def absent_cases(classes, wanted, off):
    cases = []
    for (n, d), (states, same) in off.items():
        fn = cc._registry[n][0]
        base = next((met(r, random.Random(n + d)) for r in wanted.get(n, []) if r['input'] == d), {})
        for more in [{}] + [{s: 1} for s in states] + [{a: k, b: 3} for a, b in same for k in (2, 3)]:
            t = {**base, d: 30, **more}
            if (value := run(fn, t)) is not None:
                cases.append({'kind': 'condition', 'name': n, 'calculator': hex(fn), 'stats': t, 'value': value})
    return cases


def write_vectors(classes, wanted, path, off):
    """For each rule: the calculator's own result with the input and its conditions met, and with the first one not met."""
    rng, cases = random.Random(20261226), []
    for n, rules in sorted(wanted.items()):
        fn = cc._registry[n][0]
        for r in rules:
            stats = {**met(r, rng), r['input']: rng.randint(2, 60)}
            for t in (stats, {**stats, r['when'][0][0]: 0}):
                if (value := run(fn, t)) is not None:
                    cases.append({'kind': 'condition', 'name': n, 'calculator': hex(fn), 'stats': t, 'value': value})
    cases += once(wanted)[1] + pairs(classes, wanted)[1] + absent_cases(classes, wanted, off)
    json.dump({'cases': cases}, open(path, 'w', encoding='utf-8', newline='\n'), separators=(',', ':'))
    print(f'{path}: {len(cases)} cases')


def main():
    args = sys.argv[1:]
    if '--from' in args:
        classes, wanted = written(json.load(open(args[args.index('--from') + 1])))
        off = absent(classes, wanted)
        write_cs(classes, wanted, args[args.index('--cs') + 1], off)
        write_vectors(classes, wanted, args[args.index('--vectors') + 1], off)
        print(f'{len(off)} inputs with a state that must be absent or equal')
        print(sorted({w[0] for v in wanted.values() for r in v for w in r['when']}))
        print('minus:', [(n, r['input'], r['when']) for n in classes for r in json.load(open(args[args.index('--from') + 1]))['rules'].get(n, []) if r.get('minus')])
        print('left out:', sorted({(n, r['input']) for n in classes for r in json.load(open(args[args.index('--from') + 1]))['odd'].get(n, []) if 'needs' in r}))
        return
    again = json.load(open(args[args.index('--again') + 1])) if '--again' in args else None
    todo = [(n, fn, deps, None) for n, (fn, deps) in sorted(closure().items())
            if not (n.endswith('_scaled_damage') or 'conver' in n or '_damage_permyriad_as_' in n or '_damage_%_as_' in n or n in ROOTS and n.endswith('_damage'))]
    out, odd = {}, {}
    if again:
        out = again['rules']
        odd = {n: [o for o in v if 'needs' not in o] for n, v in again['odd'].items()}
        todo = [(n, fn, deps, [o for o in again['odd'].get(n, []) if 'needs' in o]) for n, fn, deps, _ in todo]
        todo = [t for t in todo if t[3]]
    with multiprocessing.Pool(16) as pool:
        for n, found, left in pool.imap_unordered(rules, todo):
            if found:
                out[n] = out.get(n, []) + found
            if left:
                odd[n] = odd.get(n, []) + left
            print(n, len(found), len(left), file=sys.stderr, flush=True)
    json.dump({'rules': out, 'odd': odd}, open(args[args.index('--json') + 1], 'w'), indent=1, sort_keys=True)


if __name__ == '__main__':
    main()
