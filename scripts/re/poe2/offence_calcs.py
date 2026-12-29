"""The client's offence calculators (Steam build 26744644) as the server ports them (Agents/docs/poe2-offence-calc.md).

From the calculator registry (stat_calculators.py) it takes the closure of the offence roots below, runs each
calculator under unicorn (calc_emu.py) and sorts it:

* "sum": the result is a weighted sum of some of its inputs (each input alone gives weight × value, and random mixes
  of those inputs give the sum exactly); the inputs that give 0 alone are conditions or terms that need a condition (a
  charge count, "recently", a weapon type) and are left out;
* "more": the result is round_half_away(100 × Π max(0, (100 + x) / 100) − 100) over some inputs, in single precision
  (the client's "_final" combiners, e.g. combined_physical_damage_+%_final 0x1422859d0);
* "custom": anything else; the formulas the server needs are ported by hand in Poe2OffenceCalc.cs and checked against
  the vectors this script writes.

    python scripts/re/poe2/offence_calcs.py --registry calcs.json [--cs out.cs] [--vectors out.json]

--cs writes src/GameServer.Core/World/Poe2StatCalculatorTable.cs (the sums and mores), --vectors the test vectors of
tests/GameServer.Core.Tests/Data/poe2-stat-sum-vectors-100.json (every sum and more, and the hand-ported calculators).
"""
import json
import os
import random
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import calc_emu as emu  # noqa: E402

TYPES = ['physical', 'fire', 'cold', 'lightning', 'chaos']
ROOTS = (
    [f'{h}_{m}_{t}_damage' for h in ('main_hand', 'off_hand', 'spell') for m in ('minimum', 'maximum') for t in TYPES]
    + ['main_hand_critical_strike_chance', 'off_hand_critical_strike_chance', 'spell_critical_strike_chance',
       'main_hand_critical_hit_damage_bonus', 'off_hand_critical_hit_damage_bonus', 'spell_critical_hit_damage_bonus',
       'main_hand_accuracy_rating', 'off_hand_accuracy_rating', 'virtual_accuracy_rating_+%_final_at_max_distance_scaled',
       'main_hand_attack_speed_+%', 'off_hand_attack_speed_+%', 'base_skill_attack_time_main_hand', 'spell_cast_time_ms',
       'cast_speed_+%_for_scaling_and_display',
       'virtual_total_main_hand_chance_to_ignite_on_hit_%', 'virtual_total_spell_chance_to_ignite_on_hit_%',
       'virtual_ignite_effect_+%_final', 'virtual_bleeding_effect_+%_final', 'virtual_poison_effect_+%_final',
       'virtual_shock_effect_+%', 'virtual_chill_effect_+%', 'virtual_penetrate_elemental_resistances_%']
)
# Calculators ported by hand (Poe2OffenceCalc.cs): their own vectors are written, and the closure stops at them only
# where the server feeds their inputs itself.
CUSTOM = {}

_float = lambda v: struct.unpack('<f', struct.pack('<f', v))[0]  # noqa: E731


def f32(x):
    return struct.unpack('<f', struct.pack('<f', x))[0]


def more_model(values, permyriad=False):
    """The client's '_final' combiner: 100 × Π max(0, (100 + x) / 100) − 100, single precision, half away from 0; a
    permyriad combiner starts from 10000, and its permyriad inputs are (10000 + x) / 10000. values: x or (x, is
    permyriad)."""
    one = 10000.0 if permyriad else 100.0
    p = f32(one)
    for v in values:
        x, pm = v if isinstance(v, tuple) else (v, False)
        base = 10000.0 if pm else 100.0
        p = f32(p * max(0.0, f32(f32(base + x) / f32(base))))
    p = f32(p - one)
    return int(f32(p - 0.5)) if p < 0 else int(f32(p + 0.5))


def classify(name, fn, deps, rng):
    v = 37
    alone = {}
    for d in dict.fromkeys(deps):
        try:
            alone[d] = emu.run(fn, {d: v})
        except Exception:
            return {'kind': 'custom', 'why': 'emulation failed'}
    base = emu.run(fn, {})
    live = {d: r for d, r in alone.items() if r != base}
    if base != 0:
        return {'kind': 'custom', 'why': f'constant {base}'}
    # per-level terms: X_per_level × (level − 1) or × level (accuracy_rating_per_level in
    # combined_global_accuracy_rating_+ 0x1422bea40 is × (level − 1)); alone, X gives −X or 0.
    levelled = {}
    if 'level' in deps:
        for d in deps:
            if 'per_level' in d and d in alone:
                r1 = emu.run(fn, {d: v, 'level': 11})
                if r1 == v * 10:
                    levelled[d] = -1
                elif r1 == v * 11:
                    levelled[d] = 0
        for d in levelled:
            live.pop(d, None)
    # sum
    if all(r % v == 0 for r in live.values()):
        weights = {d: r // v for d, r in live.items()}
        ok = True
        for _ in range(12):
            case = {d: rng.randint(0, 120) for d in weights}
            lv = rng.randint(1, 100)
            for d in levelled:
                case[d] = rng.randint(0, 20)
            want = sum(weights[d] * x for d, x in case.items() if d in weights) + sum(case[d] * (lv + o) for d, o in levelled.items())
            if levelled:
                case['level'] = lv
            if emu.run(fn, case) != want:
                ok = False
                break
        if ok:
            return {'kind': 'sum', 'terms': weights, 'perLevel': levelled}
    # more, in the order the calculator reads its terms: the inputs that give their own value alone (percent; in a
    # permyriad combiner, a percent input gives 100 × its value and a permyriad one its value); the others (a keystone's
    # fixed value, a per-charge input) are left out with the conditions.
    permyriad = 'permyriad' in name
    pct = {d for d, r in live.items() if r == (v * 100 if permyriad and 'permyriad' not in d else v)}
    if pct and not levelled:
        order = [emu.name(k) for k in dict.fromkeys(emu.KEY[n] for n in emu.reads(fn, {d: 1 for d in pct}))]
        order = [d for d in order if d in pct]
        # Sparse cases (one or two inputs set, as a build has few of a combiner's many inputs): with three or more
        # factors the client's own multiplication order (not always its read order) can move the last bit.
        ok = True
        for _ in range(16):
            chosen = rng.sample(sorted(pct), min(len(pct), rng.randint(1, 2)))
            case = {d: rng.randint(-60, 120) if 'permyriad' not in d else rng.randint(-6000, 12000) for d in chosen}
            if emu.run(fn, case) != more_model([(case[d], 'permyriad' in d) for d in order if d in case], permyriad):
                ok = False
                break
        if ok:
            return {'kind': 'more', 'terms': order, 'permyriad': permyriad, 'skipped': sorted(set(live) - pct)}
    return {'kind': 'custom', 'why': 'not a sum or a more', 'alone': live}


def main():
    args = sys.argv[1:]
    reg = json.load(open(args[args.index('--registry') + 1], encoding='utf-8'))
    by = {r['name']: r for r in reg if r['calculator'] != '0x0'}
    rng = random.Random(20261205)
    out = {}
    todo = list(ROOTS)
    seen = set()
    while todo:
        n = todo.pop()
        if n in seen or n not in by:
            continue
        seen.add(n)
        r = by[n]
        c = classify(n, int(r['calculator'], 16), r['deps'], rng)
        c['calculator'] = r['calculator']
        out[n] = c
        if c['kind'] == 'custom' or n in ROOTS:
            todo += [d for d in r['deps'] if d in by]
        else:
            todo += [d for d in c['terms'] if d in by]
    kinds = {}
    for n, c in out.items():
        kinds.setdefault(c['kind'], []).append(n)
    for k, ns in kinds.items():
        print(k, len(ns))
    if '--json' in args:
        json.dump(out, open(args[args.index('--json') + 1], 'w', encoding='utf-8'), indent=1, sort_keys=True)
    if '--cs' in args:
        write_cs(out, args[args.index('--cs') + 1])
    if '--vectors' in args:
        write_vectors(out, args[args.index('--vectors') + 1], rng)


def cs(x):
    return '"' + x.replace('"', '\\"') + '"'


def write_cs(out, path):
    sums = {n: c for n, c in sorted(out.items()) if c['kind'] == 'sum'}
    mores = {n: c for n, c in sorted(out.items()) if c['kind'] == 'more'}
    lines = [
        "// Generated by scripts/re/poe2/offence_calcs.py from the client's stat calculators (Steam build 27491293); do not edit.",
        'namespace GameServer.Core.World;', '',
        "/// <summary>The client's offence stat calculators that are plain sums or \"_final\" combiners, found by running each one",
        '/// under an emulator (scripts/re/poe2/offence_calcs.py; Agents/docs/poe2-offence-calc.md). A sum lists the inputs that',
        '/// count on their own (with their weight) and the per-level ones (× (level + offset)); inputs that need a condition',
        '/// (charges, "recently", a weapon type) are left out. A combiner lists its inputs in the order it multiplies them.</summary>',
        'public static class Poe2StatCalculatorTable', '{',
        '    /// <summary>Sum calculators: stat → (input, weight).</summary>',
        '    public static readonly IReadOnlyDictionary<string, (string Stat, int Weight)[]> Sums =',
        '        new Dictionary<string, (string Stat, int Weight)[]>(StringComparer.Ordinal)',
        '        {',
    ]
    for n, c in sums.items():
        terms = ', '.join(f'({cs(d)}, {w})' for d, w in sorted(c['terms'].items()))
        lines.append(f'            [{cs(n)}] = [{terms}], // {c["calculator"]}')
    lines += ['        };', '',
              '    /// <summary>Per-level inputs of the sums: stat → (input, offset), counted as input × (level + offset).</summary>',
              '    public static readonly IReadOnlyDictionary<string, (string Stat, int Offset)[]> PerLevel =',
              '        new Dictionary<string, (string Stat, int Offset)[]>(StringComparer.Ordinal)',
              '        {']
    for n, c in sums.items():
        if c.get('perLevel'):
            terms = ', '.join(f'({cs(d)}, {o})' for d, o in sorted(c['perLevel'].items()))
            lines.append(f'            [{cs(n)}] = [{terms}],')
    lines += ['        };', '',
              '    /// <summary>"_final" combiners: stat → inputs in multiplication order.</summary>',
              '    public static readonly IReadOnlyDictionary<string, string[]> Mores =',
              '        new Dictionary<string, string[]>(StringComparer.Ordinal)',
              '        {']
    for n, c in mores.items():
        skipped = f' (left out: {", ".join(c["skipped"])})' if c.get('skipped') else ''
        lines.append(f'            [{cs(n)}] = [{", ".join(cs(d) for d in c["terms"])}], // {c["calculator"]}{skipped}')
    lines += ['        };', '',
              '    /// <summary>The combiners whose result is a permyriad (they start from 10000; an input named "permyriad" is one).</summary>',
              '    public static readonly IReadOnlySet<string> PermyriadMores = new HashSet<string>(StringComparer.Ordinal)',
              '    {']
    for n, c in mores.items():
        if c.get('permyriad'):
            lines.append(f'        {cs(n)},')
    lines += ['    };', '}', '']
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(lines))
    print(f'{path}: {len(sums)} sums, {len(mores)} combiners')


def write_vectors(out, path, rng):
    cases = []
    for n, c in sorted(out.items()):
        if c['kind'] not in ('sum', 'more'):
            continue
        fn = int(c['calculator'], 16)
        for _ in range(2):
            terms = list(c['terms']) + list(c.get('perLevel', {}))
            if c['kind'] == 'more':   # sparse, as classify() checked them
                terms = rng.sample(sorted(terms), min(len(terms), rng.randint(1, 2)))
            st = {d: (rng.randint(0, 120) if c['kind'] == 'sum' else rng.randint(-6000, 12000) if 'permyriad' in d else rng.randint(-60, 120))
                  for d in terms}
            if c.get('perLevel'):
                st['level'] = rng.randint(1, 100)
            cases.append({'kind': c['kind'], 'name': n, 'calculator': c['calculator'], 'stats': st, 'value': emu.run(fn, st)})
    json.dump({'cases': cases}, open(path, 'w', encoding='utf-8', newline='\n'), separators=(',', ':'))
    print(f'{path}: {len(cases)} cases')


if __name__ == '__main__':
    main()
