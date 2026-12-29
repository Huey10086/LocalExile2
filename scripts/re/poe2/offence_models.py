"""Python models of the client's offence formulas (Steam build 26744644), each checked against the client's own code run
under unicorn (calc_emu.py), and the test vectors of tests/GameServer.Core.Tests/Data/poe2-offence-vectors-100.json
(Agents/docs/poe2-offence-calc.md). Poe2OffenceCalc.cs is the C# port of these models; its tests replay the vectors.

    python scripts/re/poe2/offence_models.py --registry calcs.json [--check N] [--vectors out.json]

--check runs N random cases per model against the emulator and stops at the first difference; --vectors writes the
vectors (the emulator's results, not the models'). calcs.json is stat_calculators.py --out.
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


def f32(x):
    return struct.unpack('<f', struct.pack('<f', x))[0]


def rnd(x):
    """The calculators' rounding: x ± 0.5 in single precision, truncated (half away from zero)."""
    return int(f32(x - 0.5)) if x < 0 else int(f32(x + 0.5))


def factor(v, base=100):
    """max(0, (base + v) / base) in single precision (0x1401528b0 is the max)."""
    return max(0.0, f32(f32(float(base + v)) / float(base)))


# ---- the hit damage of one type (30 calculators: main_hand_/off_hand_/spell_ × minimum/maximum × type) ------------

def damage_layout(reg, name):
    """The stats of one damage calculator in the order it reads them (all inputs set, so every branch reads)."""
    deps = reg[name]['deps']
    order = emu.reads(int(reg[name]['calculator'], 16), {d: 1 for d in deps if not d.startswith('deal_no')})
    own = next(t for t in TYPES if name.endswith(f'_{t}_damage'))
    conv = {}
    for n in order:
        if '_permyriad_as_' in n:
            conv[n.split('total_')[1].split('_damage')[0]] = n
    return {
        'name': name, 'calculator': reg[name]['calculator'], 'type': own,
        'dealNo': next(n for n in order if n.startswith('deal_no')),
        'lost': next(n for n in order if 'lost_to_conversion' in n),
        'conversion': {t: conv[t] for t in TYPES if t in conv},
        'base': [n for n in order if '_total_' in n and '_base_' in n and 'base_attack' not in n],
        'added': [n for n in order if '_total_' in n and '_added_' in n],
        'baseEffectiveness': 'active_skill_base_attack_damage_final_+permyriad' if 'active_skill_base_attack_damage_final_+permyriad' in order else None,
        'addedEffectiveness': 'combined_all_added_damage_+%_final',
        'increases': [n for n in order if n.startswith('combined_') and 'final' not in n],
        'mores': [n for n in order if 'final' in n and n not in ('combined_all_added_damage_+%_final', 'active_skill_base_attack_damage_final_+permyriad')],
        'unscalable': [n for n in order if n.startswith('unscalable')],
    }


def damage(layout, s):
    g = lambda n: s.get(n, 0)  # noqa: E731
    if g(layout['dealNo']):
        return 0
    conv = {t: max(0.0, f32(f32(float(g(n))) / 10000.0)) for t, n in layout['conversion'].items()}
    conv[layout['type']] = max(0.0, f32(f32(float(10000 - g(layout['lost']))) / 10000.0))

    def typed_sum(names):
        acc = None
        for n in names:
            t = next(x for x in TYPES if f'_{x}_damage' in n)
            v = f32(float(g(n)) * conv[t])
            acc = v if acc is None else f32(acc + v)
        return acc or 0.0
    base, added = typed_sum(layout['base']), typed_sum(layout['added'])
    beff = factor(g(layout['baseEffectiveness']), 10000) if layout['baseEffectiveness'] else 1.0
    aeff = factor(g(layout['addedEffectiveness']))
    total = f32(f32(added * aeff) + f32(base * beff))
    more = None
    for n in layout['mores']:
        f = factor(g(n), 10000 if 'permyriad' in n else 100)
        more = f if more is None else f32(more * f)
    total = f32(f32(total * factor(sum(g(n) for n in layout['increases']))) * (more if more is not None else 1.0))
    return max(0, rnd(total) + sum(g(n) for n in layout['unscalable']))


# ---- combiners ----------------------------------------------------------------------------------------------------

def more(values):
    """A '_final' combiner (combined_physical_damage_+%_final 0x1422859d0 and the like): round(100 × Π f − 100)."""
    p = f32(100.0)
    for v in values:
        p = f32(p * factor(v))
    return rnd(f32(p - 100))


# ---- conversion (0x1422265a0, 0x14222ea00, 0x142227030, 0x1422302d0, 0x142231200 and their siblings) --------------

def conversion_unscaled(values):
    """active_skill_unscaled_damage_%_converted_from_X (0x1422265a0): the sum of the positive conversions."""
    return sum(max(0, v) for v in values)


def conversion_scaled(value, unscaled):
    """active_skill_X_damage_%_to_convert_to_Y (0x14222xxxx): scaled down to a total of 100."""
    if unscaled <= 100:
        return value
    return rnd(f32(f32(float(value) * 100.0) / float(unscaled)))


def conversion_lost(unscaled, gain_same):
    """X_damage_%_lost_to_{active_skill,non_skill}_conversion (0x142227030): the share converted away (at most 100)
    less the share gained as the same type."""
    return max(0, min(100, unscaled)) - gain_same


def total_lost(skill_lost, non_skill_lost, skill_as, non_skill_back):
    """total_X_damage_permyriad_lost_to_conversion (0x1422302d0): 10000 + (Ls − 100)(100 − Ln) − Σ skill X→Z ×
    non-skill Z→X."""
    return 10000 + (skill_lost - 100) * (100 - non_skill_lost) - sum(a * b for a, b in zip(skill_as, non_skill_back))


def total_as(skill_x_as_y, non_skill_lost_y, skill_lost_x, non_skill_x_as_y, skill_x_as_z, non_skill_z_as_y):
    """total_X_damage_permyriad_as_Y (0x142231200): skill X→Y × (100 − Ln(Y)) + (100 − Ls(X)) × non-skill X→Y + Σ over
    the other types Z of skill X→Z × non-skill Z→Y."""
    return (skill_x_as_y * (100 - non_skill_lost_y) + (100 - skill_lost_x) * non_skill_x_as_y
            + sum(a * b for a, b in zip(skill_x_as_z, non_skill_z_as_y)))


# ---- critical hits ------------------------------------------------------------------------------------------------

def attack_critical_chance(base, additional, increased, final, maximum=0):
    """intermediary_main_hand_critical_strike_chance (0x1422eeca0), permyriad: the base (the weapon's, else the unarmed
    one) plus the additional chances, × max(0, 1 + inc) × max(0, 1 + more), rounded, at most the maximum (10000)."""
    total = base + additional
    if total <= 0:
        return 0
    v = rnd(f32(f32(float(total) * factor(increased)) * factor(final)))
    return min(v, maximum if maximum else 10000)


def spell_critical_chance(base, additional, increased, final, maximum=0):
    """spell_critical_strike_chance (0x1422f01e0): as the attack's, from base_spell_critical_strike_chance."""
    return attack_critical_chance(base, additional, increased, final, maximum)


def critical_bonus(base, local, multiplier, final):
    """main_hand_critical_hit_damage_bonus (0x1422fa580) / spell_ (0x1422fa9e0): (base + local) × max(0, 1 +
    critical damage bonus +%) × max(0, 1 + final), rounded, at least 0."""
    return max(0, rnd(f32(f32(float(base + local) * factor(multiplier)) * factor(final))))


# ---- accuracy and the chance to hit -------------------------------------------------------------------------------

def accuracy(weapon_type_flat, base, global_flat, increased, final):
    """main_hand_accuracy_rating (0x1422bf0e0): (weapon-type flat + weapon or unarmed base + global flat) ×
    max(0, 1 + inc) × max(0, 1 + more), rounded, at least 0."""
    s = f32(f32(f32(float(weapon_type_flat)) + f32(float(base))) + f32(float(global_flat)))
    return max(0, rnd(f32(f32(factor(increased) * s) * factor(final))))


def global_accuracy_flat(accuracy_rating, per_level, level, from_attributes):
    """combined_global_accuracy_rating_+ (0x1422bea40) with its unconditional terms: accuracy_rating + per level ×
    (level − 1) + accuracy_+_from_attribute_inherent_bonus."""
    return accuracy_rating + per_level * (level - 1) + from_attributes


def accuracy_from_dexterity(dexterity):
    """accuracy_+_from_attribute_inherent_bonus (0x1423bc490): 6 a point of dexterity."""
    return 6 * dexterity


def distance_scaled(base, range_penalty, scaled_penalty):
    """virtual_accuracy_rating_+%_final_at_max_distance_scaled (0x1422bfcd0): min(0, round((base − penalty) ×
    max(0, 1 + scaled penalty)))."""
    return min(0, rnd(f32(float(base - range_penalty) * factor(scaled_penalty))))


def accuracy_at_distance(acc, scaled, d2):
    """The in-game accuracy at a squared grid distance d2 (0x141e7c4c0): within 20 cells as it is; beyond,
    × (1 + scaled × min((√d2 − 20) / 100, 1) / 100), rounded down from + 0.5 (0x1405258b0), at least 0."""
    if d2 <= 400 or scaled == 0:
        return acc
    t = min(f32(f32(f32(d2 ** 0.5) - 20.0) / 100.0), 1.0)
    f = f32(f32(f32(float(scaled) * t) * f32(0.01)) + 1.0)
    v = f32(float(acc) * f)
    r = int(f32(v + 0.5))
    if f32(float(r)) != f32(v + 0.5) and f32(v + 0.5) < 0:
        r -= 1
    return max(0, r)


def hit_chance(acc, evasion, max_evade, uncapped=False, against_player=False):
    """The chance to hit (0x1426fe180 against a monster, 0x1426fe260 against a player or a player's minion), 0–1 in
    single precision: 1.25 A / (A + 0.3 E), or 1 − 0.95 E / (E + 4 A) against a player; clamped to [1 − max evade /
    100, 1] (no upper clamp with chance_to_hit_uncapped); 0.75 with no accuracy and no evasion."""
    if acc == 0 and evasion == 0:
        return f32(0.75)
    if against_player:
        raw = f32(1.0 - f32(f32(float(evasion) * f32(0.95)) / f32(f32(float(acc) * 4.0) + float(evasion))))
    else:
        raw = f32(f32(float(acc) * 1.25) / f32(f32(float(evasion) * f32(0.3)) + float(acc)))
    lo = f32(1.0 - min(max(f32(float(max_evade) / 100.0), 0.0), 1.0))
    hi = float('inf') if uncapped else 1.0
    return min(max(raw, lo), hi)


# ---- speed --------------------------------------------------------------------------------------------------------

def attack_speed(increased, final, hand_final):
    """main_hand_attack_speed_+% (0x1422c44a0): max(−99, round((100 + inc) × max(0, 1 + final) × max(0, 1 + hand
    final) − 100))."""
    return max(-99, rnd(f32(f32(f32(float(100 + increased) * factor(final)) * factor(hand_final)) - 100.0)))


def attack_time(duration, skill_final):
    """base_skill_attack_time_main_hand (0x1422c4db0): the weapon's (or unarmed) attack duration / max(0, 1 + the
    skill's active_skill_attack_speed_+%_final), rounded; 2^31 − 1 at −100 % or less."""
    if skill_final <= -100:
        return 0x7fffffff
    return rnd(f32(float(duration) / factor(skill_final)))


def cast_speed(increased, final):
    """cast_speed_+%_for_scaling_and_display (0x1422c8160): max(−99, round((100 + inc) × max(0, 1 + final) − 100))."""
    return max(-99, rnd(f32(f32(float(100 + increased) * factor(final)) - 100.0)))


def cast_time(base, speed, added_ms):
    """spell_cast_time_ms (0x142307f50): round(base / max(0, 1 + speed)) + total_cast_time_+_ms."""
    return rnd(f32(float(base) / factor(speed))) + added_ms


# ---- armour -------------------------------------------------------------------------------------------------------

def armour_reduction(armour, additional, maximum, penalty, damage):
    """0x1426fe100: min(max / 100, additional / 100 + A / (|A| + 10 D)) − penalty / 100 (0 when A + D is 0)."""
    r = 0.0
    if armour + damage != 0:
        a = f32(float(armour))
        r = f32(a / f32(abs(a) + f32(float(damage) * 10.0)))
    v = min(f32(float(maximum) / 100.0), f32(f32(float(additional) / 100.0) + r))
    return f32(v - f32(float(penalty) / 100.0))


# ---- checks against the client's code -----------------------------------------------------------------------------

def checks(reg, rng, n):
    """(name, calculator, stats, model value) cases; the caller compares each with the emulator."""
    out = []
    fn = lambda name: int(reg[name]['calculator'], 16)  # noqa: E731
    for h in ('main_hand', 'off_hand', 'spell'):
        for m in ('minimum', 'maximum'):
            for t in TYPES:
                name = f'{h}_{m}_{t}_damage'
                lay = damage_layout(reg, name)
                for _ in range(n):
                    s = {}
                    for d in lay['base'] + lay['added']:
                        s[d] = rng.randint(0, 120)
                    for d in [lay['lost']] + list(lay['conversion'].values()):
                        s[d] = rng.choice([0, 0, 2500, 5000, 3333, 10000])
                    if lay['baseEffectiveness']:
                        s[lay['baseEffectiveness']] = rng.randint(-5000, 15000)
                    s[lay['addedEffectiveness']] = rng.randint(-80, 60)
                    for d in lay['increases']:
                        s[d] = rng.randint(-40, 150)
                    for d in lay['mores']:
                        s[d] = rng.randint(-3000, 9000) if 'permyriad' in d else rng.randint(-50, 90)
                    for d in lay['unscalable']:
                        s[d] = rng.randint(0, 9)
                    out.append(('damage', name, fn(name), s, damage(lay, s), lay))
    for _ in range(n):
        a = {'virtual_active_skill_base_physical_damage_%_to_convert_to_fire': rng.randint(-20, 90),
             'virtual_active_skill_base_physical_damage_%_to_convert_to_cold': rng.randint(-20, 90),
             'virtual_active_skill_base_physical_damage_%_to_convert_to_lightning': rng.randint(0, 60),
             'virtual_active_skill_base_physical_damage_%_to_convert_to_chaos': rng.randint(0, 40)}
        out.append(('conversion_unscaled', 'active_skill_unscaled_damage_%_converted_from_physical',
                    fn('active_skill_unscaled_damage_%_converted_from_physical'), a, conversion_unscaled(a.values()), None))
        v, u = rng.randint(0, 100), rng.randint(0, 300)
        s = {'virtual_active_skill_base_physical_damage_%_to_convert_to_fire': v, 'active_skill_unscaled_damage_%_converted_from_physical': u}
        out.append(('conversion_scaled', 'active_skill_physical_damage_%_to_convert_to_fire',
                    fn('active_skill_physical_damage_%_to_convert_to_fire'), s, conversion_scaled(v, u), None))
        u, gsame = rng.randint(-20, 200), rng.randint(0, 60)
        s = {'active_skill_unscaled_damage_%_converted_from_physical': u, 'active_skill_physical_damage_%_to_gain_as_physical': gsame}
        out.append(('conversion_lost', 'physical_damage_%_lost_to_active_skill_conversion',
                    fn('physical_damage_%_lost_to_active_skill_conversion'), s, conversion_lost(u, gsame), None))
        ls, ln = rng.randint(0, 100), rng.randint(0, 100)
        sk = [rng.randint(0, 100) for _ in range(4)]
        nb = [rng.randint(0, 100) for _ in range(4)]
        s = {'physical_damage_%_lost_to_active_skill_conversion': ls, 'physical_damage_%_lost_to_non_skill_conversion': ln}
        for t, a, b in zip(TYPES[1:], sk, nb):
            s[f'active_skill_physical_damage_%_as_{t}'] = a
            s[f'non_skill_{t}_damage_%_as_physical'] = b
        out.append(('total_lost', 'total_physical_damage_permyriad_lost_to_conversion',
                    fn('total_physical_damage_permyriad_lost_to_conversion'), s, total_lost(ls, ln, sk, nb), None))
        s = {'active_skill_physical_damage_%_as_fire': rng.randint(0, 100), 'fire_damage_%_lost_to_non_skill_conversion': rng.randint(0, 100),
             'physical_damage_%_lost_to_active_skill_conversion': rng.randint(0, 100), 'non_skill_physical_damage_%_as_fire': rng.randint(0, 100)}
        zs = []
        for t in ('cold', 'lightning', 'chaos'):
            a, b = rng.randint(0, 100), rng.randint(0, 100)
            s[f'active_skill_physical_damage_%_as_{t}'] = a
            s[f'non_skill_{t}_damage_%_as_fire'] = b
            zs.append((a, b))
        out.append(('total_as', 'total_physical_damage_permyriad_as_fire', fn('total_physical_damage_permyriad_as_fire'), s,
                    total_as(s['active_skill_physical_damage_%_as_fire'], s['fire_damage_%_lost_to_non_skill_conversion'],
                             s['physical_damage_%_lost_to_active_skill_conversion'], s['non_skill_physical_damage_%_as_fire'],
                             [a for a, _ in zs], [b for _, b in zs]), None))
        base, add, inc, fin = rng.choice([500, 700, 800, 1100, 0]), rng.randint(0, 300), rng.randint(-50, 300), rng.randint(-30, 80)
        mx = rng.choice([0, 0, 5000, 8000])
        s = {'main_hand_base_crit_chance_from_weapon': base, 'additional_base_critical_strike_chance': add,
             'combined_main_hand_crit_chance_+%': inc, 'combined_main_hand_crit_chance_+%_final': fin, 'virtual_maximum_critical_strike_chance': mx}
        out.append(('attack_critical_chance', 'intermediary_main_hand_critical_strike_chance',
                    fn('intermediary_main_hand_critical_strike_chance'), s, attack_critical_chance(base, add, inc, fin, mx), None))
        si = rng.randint(-50, 200)
        s = {'base_spell_critical_strike_chance': base, 'additional_base_critical_strike_chance': add, 'virtual_spell_critical_strike_chance_+%': si,
             'combined_critical_strike_chance_+%': inc, 'combined_critical_strike_chance_+%_final': fin, 'virtual_maximum_critical_strike_chance': mx}
        out.append(('spell_critical_chance', 'spell_critical_strike_chance', fn('spell_critical_strike_chance'), s,
                    spell_critical_chance(base, add, si + inc, fin, mx), None))
        b, l, mu, fi = rng.choice([100, 30, 0]), rng.randint(0, 50), rng.randint(-60, 150), rng.randint(-30, 50)
        s = {'base_critical_hit_damage_bonus': b, 'main_hand_local_critical_strike_multiplier_+': l, 'main_hand_critical_strike_multiplier_+': mu,
             'combined_critical_strike_multiplier_+%_final': fi}
        out.append(('critical_bonus', 'main_hand_critical_hit_damage_bonus', fn('main_hand_critical_hit_damage_bonus'), s,
                    critical_bonus(b, l, mu, fi), None))
        s = {'base_critical_hit_damage_bonus': b, 'spell_critical_strike_multiplier_+': mu, 'combined_critical_strike_multiplier_+%_final': fi}
        out.append(('critical_bonus', 'spell_critical_hit_damage_bonus', fn('spell_critical_hit_damage_bonus'), s, critical_bonus(b, 0, mu, fi), None))
        wa, gf, ai, af = rng.randint(0, 400), rng.randint(0, 900), rng.randint(-50, 200), rng.randint(-40, 60)
        s = {'main_hand_weapon_accuracy_rating': wa, 'has_main_hand_weapon_stats': 1, 'combined_global_accuracy_rating_+': gf,
             'virtual_main_hand_accuracy_rating_+%': ai, 'virtual_accuracy_rating_+%_final': af}
        out.append(('accuracy', 'main_hand_accuracy_rating', fn('main_hand_accuracy_rating'), s, accuracy(0, wa, gf, ai, af), None))
        ar, pl, lv, dx = rng.randint(0, 300), rng.choice([0, 6]), rng.randint(1, 100), rng.randint(0, 300)
        s = {'accuracy_rating': ar, 'accuracy_rating_per_level': pl, 'level': lv, 'accuracy_+_from_attribute_inherent_bonus': 6 * dx}
        out.append(('global_accuracy_flat', 'combined_global_accuracy_rating_+', fn('combined_global_accuracy_rating_+'), s,
                    global_accuracy_flat(ar, pl, lv, 6 * dx), None))
        out.append(('accuracy_from_dexterity', 'accuracy_+_from_attribute_inherent_bonus', fn('accuracy_+_from_attribute_inherent_bonus'),
                    {'dexterity': dx}, accuracy_from_dexterity(dx), None))
        bp, rp, sp = rng.choice([-90, -50, 0]), rng.randint(-30, 30), rng.randint(-80, 100)
        s = {'accuracy_rating_+%_final_at_max_distance_scaled': bp, 'accuracy_range_penalty_+%': rp, 'distance_scaled_accuracy_rating_penalty_+%': sp}
        out.append(('distance_scaled', 'virtual_accuracy_rating_+%_final_at_max_distance_scaled',
                    fn('virtual_accuracy_rating_+%_final_at_max_distance_scaled'), s, distance_scaled(bp, rp, sp), None))
        i, f, hf = rng.randint(-80, 200), rng.randint(-50, 80), rng.randint(-30, 30)
        s = {'combined_main_hand_attack_speed_+%': i, 'combined_attack_speed_+%_final': f, 'main_hand_attack_speed_+%_final': hf}
        out.append(('attack_speed', 'main_hand_attack_speed_+%', fn('main_hand_attack_speed_+%'), s, attack_speed(i, f, hf), None))
        dur, sf = rng.choice([1000, 1200, 833, 1500, 666]), rng.randint(-99, 150)
        s = {'main_hand_base_weapon_attack_duration_ms': dur, 'has_main_hand_weapon_stats': 1, 'active_skill_attack_speed_+%_final': sf}
        out.append(('attack_time', 'base_skill_attack_time_main_hand', fn('base_skill_attack_time_main_hand'), s, attack_time(dur, sf), None))
        s = {'combined_cast_speed_+%': i, 'combined_cast_speed_+%_final': f}
        out.append(('cast_speed', 'cast_speed_+%_for_scaling_and_display', fn('cast_speed_+%_for_scaling_and_display'), s, cast_speed(i, f), None))
        bt, cs, am = rng.choice([600, 700, 800, 1000, 1250]), rng.randint(-90, 250), rng.choice([0, 0, 100])
        s = {'virtual_base_spell_cast_time_ms': bt, 'cast_speed_+%_for_scaling_and_display': cs, 'total_cast_time_+_ms': am}
        out.append(('cast_time', 'spell_cast_time_ms', fn('spell_cast_time_ms'), s, cast_time(bt, cs, am), None))
    for _ in range(n * 3):
        a, e = rng.choice([0, rng.randint(0, 5000)]), rng.choice([0, rng.randint(0, 20000)])
        mx, unc = rng.choice([95, 95, 75, 100, 0, 120]), rng.random() < 0.2
        out.append(('hit_chance', 'monster', 0x1426fe180, {'accuracy': a, 'evasion': e, 'maxEvade': mx, 'uncapped': int(unc)},
                    hit_chance(a, e, mx, unc, False), None))
        out.append(('hit_chance', 'player', 0x1426fe260, {'accuracy': a, 'evasion': e, 'maxEvade': mx, 'uncapped': int(unc)},
                    hit_chance(a, e, mx, unc, True), None))
        ar, ad, m, pe, d = rng.choice([0, rng.randint(0, 40000), -rng.randint(0, 500)]), rng.choice([0, 0, 5, 20]), rng.choice([75, 90, 50]), rng.choice([0, 0, 10]), rng.choice([0, rng.randint(1, 3000)])
        out.append(('armour', 'armour', 0x1426fe100, {'armour': ar, 'additional': ad, 'maximum': m, 'penalty': pe, 'damage': d},
                    armour_reduction(ar, ad, m, pe, d), None))
    return out


def run_case(kind, fn, s):
    """The client's value for one case: a calculator's result, or a plain function's (a float as its bits' value)."""
    if kind == 'hit_chance':
        return emu.call(fn, s['accuracy'], s['evasion'], s['uncapped'], s['maxEvade'])[1]
    if kind == 'armour':
        return emu.call(fn, s['armour'], s['additional'], s['maximum'], s['penalty'], stack=(s['damage'],))[1]
    return emu.run(fn, s)


def write_layouts(layouts, path):
    """Poe2OffenceLayouts.cs: the 30 hit damage calculators' inputs in the order each reads them."""
    q = lambda x: 'null' if x is None else '"' + x + '"'  # noqa: E731
    arr = lambda xs: '[' + ', '.join(q(x) for x in xs) + ']'  # noqa: E731
    lines = [
        "// Generated by scripts/re/poe2/offence_models.py from the client's hit damage calculators (Steam build 27491293); do not edit.",
        'namespace GameServer.Core.World;', '',
        "/// <summary>The inputs of the client's 30 hit damage calculators (main_hand_ / off_hand_ / spell_ × minimum / maximum",
        '/// × type) in the order each reads them, for <see cref="Poe2OffenceCalc.Damage"/>.</summary>',
        'public static class Poe2OffenceLayouts', '{',
        '    public static readonly IReadOnlyDictionary<string, Poe2OffenceCalc.DamageLayout> ByName =',
        '        new Dictionary<string, Poe2OffenceCalc.DamageLayout>(StringComparer.Ordinal)',
        '        {',
    ]
    for name in sorted(layouts):
        lay = layouts[name]
        conv = ', '.join(f'["{t}"] = "{n}"' for t, n in lay['conversion'].items())
        lines.append(
            f'            ["{name}"] = new("{name}", "{lay["calculator"]}", "{lay["type"]}", "{lay["dealNo"]}", "{lay["lost"]}",\n'
            f'                new Dictionary<string, string>(StringComparer.Ordinal) {{ {conv} }},\n'
            f'                {arr(lay["base"])},\n                {arr(lay["added"])},\n'
            f'                {q(lay["baseEffectiveness"])}, "{lay["addedEffectiveness"]}",\n'
            f'                {arr(lay["increases"])},\n                {arr(lay["mores"])},\n                {arr(lay["unscalable"])}),')
    lines += ['        };', '}', '']
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('\n'.join(lines))
    print(f'{path}: {len(layouts)} layouts')


def main():
    args = sys.argv[1:]
    reg = {r['name']: r for r in json.load(open(args[args.index('--registry') + 1], encoding='utf-8')) if r['calculator'] != '0x0'}
    n = int(args[args.index('--check') + 1]) if '--check' in args else 6
    rng = random.Random(20261205)
    cases = checks(reg, rng, n)
    bad = 0
    vectors = {'layouts': {}, 'cases': []}
    for kind, name, fn, s, model, lay in cases:
        client = run_case(kind, fn, s)
        if client != model and not (isinstance(client, float) and f32(client) == f32(model)):
            bad += 1
            print(f'DIFF {kind} {name} client={client} model={model} {s}')
        if lay:
            vectors['layouts'][name] = lay
        vectors['cases'].append({'kind': kind, 'name': name, 'calculator': hex(fn), 'stats': s, 'value': client})
    print(f'{len(cases)} cases, {bad} differences')
    if '--cs' in args:
        write_layouts(vectors['layouts'], args[args.index('--cs') + 1])
    if '--vectors' in args:
        json.dump({'cases': vectors['cases']}, open(args[args.index('--vectors') + 1], 'w', encoding='utf-8', newline='\n'), indent=None, separators=(',', ':'))


if __name__ == '__main__':
    main()
