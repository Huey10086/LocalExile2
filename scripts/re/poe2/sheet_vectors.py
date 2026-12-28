"""Writes tests/GameServer.Core.Tests/Data/poe2-sheet-vectors-100.json: the character sheet's attributes, life, mana and
energy shield as the 1.0 client's own stat calculators give them (Steam build 27491293), for the server's port
(Poe2CharacterStats.For, Agents/docs/poe2-passive-tree.md "The sheet's formulas"); and poe2-spirit-vectors-100.json beside it,
the Spirit pool the same way (Poe2Spirit.Of), where a modifier may also be a count the equipment gives.

    POE2_EXE=<1.0 PathOfExileSteam.exe> POE2_BUNDLES=<1.0 Bundles2> python scripts/re/poe2/sheet_vectors.py

Each case is a level, a Characters row's attributes and a table of modifiers. The calculators of the six stats and of every
virtual stat they read are run one after another under unicorn (calc_emu.py), found in the client's registry
(stat_calculators.py) with the addresses of that build. A few minutes.
"""
import json
import os
import random
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import calc_emu as emu  # noqa: E402
import stat_calculators  # noqa: E402

emu.LOOKUP, emu.GET, emu.FLAG = 0x142b74a70, 0x1426397e0, 0x142639860
stat_calculators.REGISTRAR = 0x1426398f0
OUT = os.path.join(HERE, '..', '..', '..', 'tests', 'GameServer.Core.Tests', 'Data', 'poe2-sheet-vectors-100.json')
SPIRIT_OUT = os.path.join(os.path.dirname(OUT), 'poe2-spirit-vectors-100.json')
ROOTS = ['strength', 'dexterity', 'intelligence', 'maximum_life', 'maximum_mana', 'maximum_energy_shield']

ATTRIBUTES = [p + a for p in ('base_', 'additional_') for a in (
    'strength', 'dexterity', 'intelligence', 'strength_and_dexterity', 'strength_and_intelligence', 'dexterity_and_intelligence', 'all_attributes')]
ATTRIBUTE_PERCENT = ['strength_+%', 'dexterity_+%', 'intelligence_+%', 'strength_and_dexterity_+%', 'strength_and_intelligence_+%',
                     'dexterity_and_intelligence_+%', 'all_attributes_+%']
FLAT = ['base_maximum_life', 'base_maximum_mana', 'base_maximum_energy_shield']
PERCENT = ['maximum_life_+%', 'maximum_mana_+%', 'maximum_energy_shield_+%', 'maximum_life_mana_and_energy_shield_+%',
           'global_armour_evasion_energy_shield_+%', 'maximum_life_%_to_convert_to_maximum_energy_shield']
MORE = [('gemling_all_attributes_+%_final', -20), ('titan_maximum_life_+%_final', 15), ('oracle_maximum_life_+%_final', -15),
        ('oracle_maximum_mana_+%_final', -15)]
FLAGS = ['keystone_chaos_inoculation', 'keystone_blood_magic', 'keystone_eldritch_battery', 'keystone_giants_blood',
         'gemling_double_basic_attribute_bonuses']
PER_LIFE = [('ascendancy_beidats_gaze_mana_+_per_X_maximum_life', 6), ('ascendancy_beidats_hand_energy_shield_+_per_X_maximum_life', 8)]


# What the Spirit pool reads (0x1427f4340, 0x1427f4a00, 0x1427f4900), with a value of the size the data have.
SPIRIT = [('base_spirit', 100), ('base_spirit_from_equipment', 61), ('base_spirit_per_socketed_idol', 3), ('spirit_+_per_2_levels', -1),
          ('+1_spirit_per_X_evasion_rating_on_body_armour', 20), ('+1_spirit_per_X_energy_shield_on_body_armour', 8),
          ('ascendancy_beidats_will_spirit_+_per_X_maximum_life', 25), ('unique_prism_guardian_spirit_+_per_X_maximum_life', 50),
          ('spirit_+_if_at_least_200_strength', 10), ('spirit_+_if_at_least_200_dexterity', 11), ('spirit_+_if_at_least_200_intelligence', 12),
          ('spirit_+_per_empty_charm_slot', 15), ('spirit_+%', 33), ('spirit_+%_if_you_have_at_least_100_tribute', 20),
          ('spirit_+%_per_equipped_corrupted_item', 1), ('vivisection_spirit_+%_final', -30), ('keystone_lord_of_the_wilds', 1)]
SPIRIT_NONE = ['spirit_does_not_exist', 'keystone_darkness', 'cannot_gain_spirit_from_equipment']
SPIRIT_COUNTS = {'num_socketed_idols': 4, 'number_of_equipped_corrupted_items': 7, 'virtual_num_empty_charm_slots': 2,
                 'base_body_armour_evasion_rating': 1234, 'base_body_armour_maximum_energy_shield': 321, 'base_tribute': 90, 'tribute_+%': 15}


def spirit_cases():
    rng = random.Random(3)
    base = {'base_spirit': 100, 'base_spirit_from_equipment': 61}
    yield {}
    for s, v in SPIRIT:
        yield {s: v}
        yield {**base, **SPIRIT_COUNTS, s: v}
    for s in SPIRIT_NONE:
        yield {**base, s: 1}
    for all_attributes in (170, 185, 193, 200):
        yield {'base_all_attributes': all_attributes, **{s: v for s, v in SPIRIT if 'at_least_200' in s}}
    for percent in (-150, -100, -25, 1, 50):
        yield {**base, 'spirit_+%': percent}
    yield {'base_spirit': 5, 'spirit_+_per_2_levels': -1}
    for _ in range(80):
        c = {s: rng.randint(1, 120) for s in rng.sample(list(SPIRIT_COUNTS), 4)}
        for s, v in rng.sample(SPIRIT, 6):
            c[s] = v if v in (1, -1) else rng.randint(min(v, 1), max(v, 1))
        c['base_spirit_from_equipment'] = rng.randint(1, 200)
        if rng.random() < 0.1:
            c[rng.choice(SPIRIT_NONE)] = 1
        yield c


def cases():
    rng = random.Random(1)
    yield {}
    for s in ATTRIBUTES:
        yield {s: 5}
    for s in ATTRIBUTE_PERCENT:
        yield {s: 6, 'base_all_attributes': 40}
    for s in PERCENT:
        yield {s: 5, 'base_maximum_energy_shield': 77}
    for s, v in MORE + PER_LIFE:
        yield {s: v, 'base_maximum_energy_shield': 77}
    for s in FLAGS:
        yield {s: 1, 'base_maximum_energy_shield': 77, 'maximum_energy_shield_+%': 25, 'maximum_mana_+%': 20,
               'maximum_life_%_to_convert_to_maximum_energy_shield': 5}
    for _ in range(80):
        c = {}
        for s in rng.sample(ATTRIBUTES, 3) + rng.sample(FLAT, 2):
            c[s] = rng.randint(1, 120)
        for s in rng.sample(ATTRIBUTE_PERCENT, 2) + rng.sample(PERCENT, 3):
            c[s] = rng.randint(1, 60)
        for s, v in rng.sample(MORE + PER_LIFE, 1):
            c[s] = v
        if rng.random() < 0.5:
            c[rng.choice(FLAGS)] = 1
        yield c


def main():
    names = emu._stats
    registry = {names[r['key'] - 1]: r for r in stat_calculators.registry() if 0 < r['key'] <= len(names) and r['calculator']}

    def sheet(given, roots):
        known, busy = dict(given), set()

        def value(name):
            if name in known or name in busy or name not in registry:
                return known.get(name, 0)
            busy.add(name)
            for d in registry[name]['deps']:
                value(emu.name(d))
            known[name] = emu.run(registry[name]['calculator'], {k: v for k, v in known.items() if v and k in emu.KEY})
            return known[name]
        return [value(r) for r in roots]

    write(OUT, 'sheet', cases(), lambda given: sheet(given, ROOTS))
    write(SPIRIT_OUT, 'spirit', spirit_cases(), lambda given: sheet(given, ['spirit'])[0])


def write(path, name, all_cases, values):
    rng, out = random.Random(2), []
    for modifiers in all_cases:
        level, attributes = rng.choice([1, 13, 40, 90]), rng.choice([[15, 7, 7], [7, 7, 15], [11, 7, 11]])
        given = {'level': level, 'is_player': 1, 'life_per_level': 12, 'mana_per_level': 4}
        given.update(zip(('starting_attribute_strength', 'starting_attribute_dexterity', 'starting_attribute_intelligence'), attributes))
        given.update(modifiers)
        given['base_maximum_life'] = 16 + modifiers.get('base_maximum_life', 0)
        given['base_maximum_mana'] = 30 + modifiers.get('base_maximum_mana', 0)
        out.append({'level': level, 'attributes': attributes, 'modifiers': modifiers, name: values(given)})
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write('[\n' + ',\n'.join(' ' + json.dumps(c, separators=(',', ':')) for c in out) + '\n]\n')
    print(f'{len(out)} cases -> {os.path.normpath(path)}')


if __name__ == '__main__':
    main()
