"""A player's computed stats as the client works them out, whole: every calculator a stat depends on is run as the client's own
machine code (calc_emu.py), its inputs first, over a table of base stats of our choosing. The conditional inputs (a projectile's
increases, a weapon's) count as they do in the client, which the tables of offence_calcs.py leave out.

    import client_calc
    client_calc.value("main_hand_minimum_lightning_damage", {"skill_is_attack": 1, ...})
    python scripts/re/poe2/client_calc.py main_hand_minimum_lightning_damage '{"skill_is_attack": 1}'
    python scripts/re/poe2/client_calc.py --live combined_all_damage_+% '{"is_projectile": 1}'     # which inputs count, and how

Build 27491293 only. Needs the registry: stat_calculators.py --out FILE with POE2_CALCS=FILE.
"""
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import calc_emu as emu  # noqa: E402

emu.LOOKUP, emu.GET, emu.FLAG = 0x142b74a70, 0x1426397e0, 0x142639860
_registry = {r['name']: (int(r.get('calc') or r['calculator'], 16), r['deps'])
             for r in json.load(open(os.environ['POE2_CALCS'], encoding='utf-8'))}
failed = {}   # calculators the emulator could not run (they read the game's objects): their stat keeps its base value


def value(stat, bag, memo=None):
    memo = {} if memo is None else memo
    return _value(stat, bag, memo, set())


def _value(stat, bag, memo, busy):
    if stat in memo:
        return memo[stat]
    fn, deps = _registry.get(stat, (0, []))
    if not fn or stat in busy:
        return bag.get(stat, 0)
    busy.add(stat)
    table = {d: _value(d, bag, memo, busy) for d in deps}
    try:
        while True:   # a calculator reads more than its registration names (skill_is_attack, the charges)
            v = emu.run(fn, {k: x for k, x in table.items() if x})
            more = [n for n in {emu.name(k) for k in emu._read} if n in emu.KEY and n not in table]
            if not more:
                break
            table.update({n: _value(n, bag, memo, busy) for n in more})
    except Exception as e:  # noqa: BLE001
        failed[stat] = str(e)
        v = bag.get(stat, 0)
    busy.discard(stat)
    memo[stat] = v
    return v


def live(stat, conditions, v=37):
    """The inputs of one calculator that change it under these conditions, with the result for each alone."""
    fn, deps = _registry[stat]
    base = emu.run(fn, conditions)
    return base, {d: r for d in dict.fromkeys(deps) if d not in conditions and (r := emu.run(fn, {**conditions, d: v})) != base}


if __name__ == '__main__':
    args = [a for a in sys.argv[1:] if a != '--live']
    given = json.loads(args[1]) if len(args) > 1 else {}
    if '--live' in sys.argv:
        print(live(args[0], given))
    else:
        print(value(args[0], given))
        if failed:
            print('not run:', failed, file=sys.stderr)
