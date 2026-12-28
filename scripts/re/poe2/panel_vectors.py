"""Writes tests/GameServer.Core.Tests/Data/poe2-panel-vectors.json for PanelTotalsPoe2Tests: the character panel's rows
(CharacterPanelStats, those that are not of a skill) with the stats they show, and what the 1.0 client's own stat calculators
(build 27491293) make of two characters: the Deadeye preset and a level 1 character without anything.

    Game_POE2_PANEL_BAGS=<folder> dotnet test tests/GameServer.Core.Tests --filter PanelTotals     writes the two characters' stats
    POE2_EXE=... POE2_BUNDLES=... python scripts/re/poe2/stat_calculators.py --out calcs.json      (with the 1.0 registrar 0x1426398f0)
    POE2_CALCS=calcs.json POE2_EXE=... POE2_BUNDLES=... python scripts/re/poe2/panel_vectors.py <folder>

The calculators of each shown stat and of every stat they read run under unicorn (client_calc.py). The totals the server already sent
(life, mana, attributes, armour, evasion, block) are given to them as they are; what Character.ot gives a player is added here.
"""
import json
import os
import struct
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import client_calc  # noqa: E402
import dat  # noqa: E402
from calc_emu import EXTRA_HOOKS, mu  # noqa: E402

# The GameConstants the calculators read (getter 0x142b19330): row n at 4 * n, a whole number, or the fraction where it has a divisor
# (0x1d4 BaseRageLossDelayMs 4000, 0x168 PlayerAilmentThresholdLifeFactor 0.5).
CONSTANTS = 0x7000_0000
mu.mem_map(CONSTANTS, 0x1000)
for n, c in enumerate(dat.table('GameConstants')):
    mu.mem_write(CONSTANTS + 4 * n, struct.pack('<i', c['Value']) if c['Divisor'] == 1 else struct.pack('<f', c['Value'] / c['Divisor']))
EXTRA_HOOKS[0x142b19330] = lambda uc: CONSTANTS

OUT = os.path.join(HERE, '..', '..', '..', 'tests', 'GameServer.Core.Tests', 'Data', 'poe2-panel-vectors.json')
# Metadata/Characters/Character.ot and GameConstants, as the server's constants name them (Poe2CombatRules, SkillChargesPoe2); the most Rage and its loss are constants.
OT = {'character_inherent_mana_regeneration_rate_per_minute_%': 240, 'energy_shield_recharge_rate_per_minute_%': 750, 'is_player': 1,
      'object_inherent_base_maximum_block_%_from_ot': 50, 'max_endurance_charges': 3, 'max_frenzy_charges': 3, 'max_power_charges': 3}
GIVEN = ['maximum_life', 'maximum_mana', 'maximum_energy_shield', 'strength', 'dexterity', 'intelligence', 'armour', 'evasion_rating', 'block_%']
# What the server sends and the client's calculators can say; the item defences are checked by hand below (their stats are the items').
CHECKED = """mana_recovery_per_minute total_mana_recovery_per_minute_from_regeneration life_recovery_per_minute
total_life_recovery_per_minute_from_regeneration energy_shield_recharge_rate_per_minute virtual_total_energy_shield_recharge_delay_ms ailment_threshold
display_armour_applying_to_physical display_armour_applying_to_fire display_armour_applying_to_cold display_armour_applying_to_lightning
display_armour_applying_to_chaos should_display_block_chance
damage_taken_goes_to_life_over_4_seconds_% damage_taken_goes_to_mana_%
thorns_minimum_total_damage thorns_maximum_total_damage thorns_minimum_physical_damage thorns_maximum_physical_damage thorns_minimum_fire_damage
thorns_maximum_fire_damage thorns_minimum_cold_damage thorns_maximum_cold_damage thorns_minimum_lightning_damage thorns_maximum_lightning_damage
thorns_minimum_chaos_damage thorns_maximum_chaos_damage virtual_rage_loss_delay_ms virtual_inherent_rage_loss_per_minute
immune_to_ignite immune_to_chill immune_to_freeze immune_to_shock virtual_immune_to_bleeding virtual_immune_to_poison
display_self_ignite_duration display_self_freeze_duration display_self_shock_duration self_chill_duration_-% combined_bleeding_duration_on_self_+%
combined_poison_duration_on_self_+% flask_life_to_recover_+% flask_mana_to_recover_+% flask_life_recovery_rate_+% flask_mana_recovery_rate_+%
charm_duration_+% generate_x_charges_for_charms_per_minute virtual_maximum_block_% virtual_maximum_endurance_charges virtual_maximum_frenzy_charges
virtual_maximum_power_charges virtual_maximum_rage""".split()
NOT_SENT = """energy_shield_recovery_per_minute total_energy_shield_recovery_per_minute_from_recharge total_life_recovery_per_minute_from_flasks
total_life_recovery_per_minute_from_leech total_mana_recovery_per_minute_from_flasks total_mana_recovery_per_minute_from_leech
stun_recovery_+% virtual_block_recovery_+% cannot_be_stunned cannot_be_frozen flask_charges_used_+% charm_charges_used_+%""".split()

stats = [r['Id'] for r in dat.table('Stats')]
key = {n: i + 1 for i, n in enumerate(stats)}
rows = []
for r in dat.table('CharacterPanelStats'):
    names = [stats[k] for k in r['StatsKeys1']]
    if any(n in CHECKED for n in names):
        rows.append({'id': r['Id'], 'shows': [[n, key[n]] for n in names]})

characters = {}
for who, level in (('deadeye', 88), ('bare', 1)):
    bag = json.load(open(os.path.join(sys.argv[1], who + '.json'), encoding='utf-8'))
    pinned = {n: bag[n] for n in GIVEN}
    pinned['post_intermediary_maximum_life_for_thresholds'] = bag['maximum_life']
    base = {**{k: v for k, v in bag.items() if k not in pinned}, 'level': level}
    for n, v in OT.items():
        base[n] = base.get(n, 0) + v
    client, memo = {}, dict(pinned)
    for n in CHECKED:
        client[n] = client_calc.value(n, base, memo)
        print(who, n, client[n], flush=True)
    lost = {n: e for n, e in client_calc.failed.items() if n in client}
    if lost:
        sys.exit(f'the emulator could not run: {lost}')
    shown = sum(n in client for r in rows for n, _ in r['shows'])
    characters[who] = {'bag': bag, 'client': client, 'shown': shown}
json.dump({'rows': rows, 'characters': characters, 'notSent': [{'stat': n, 'key': key[n]} for n in NOT_SENT]},
          open(OUT, 'w', encoding='utf-8', newline='\n'), indent=1)
