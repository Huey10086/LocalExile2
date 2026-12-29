# PoE2 offence calculation (Steam build 26744644)

> **Build:** the addresses, table rows and wire ids on this page are for Steam build 26744644 (0.5.5) unless a line
> names another build. Check them on 1.0 before use: [message ids](poe2-client-messages.md), [1.0 notes](poe2-1.0.md).

How the client computes hit damage, critical hits, accuracy, the chance to hit, armour and speed, and how the server
follows it. Every formula below was read from the client's machine code and checked by running that code under an
emulator (unicorn) against our port; the vectors are in `tests/GameServer.Core.Tests/Data/` and replayed by
`OffenceCalcPoe2Tests`. Web pages are cross-references only and are labelled `web:`.

Code: `src/GameServer.Core/World/Poe2OffenceCalc.cs` (the formulas), `Poe2OffenceStats.cs` (the evaluator),
`Poe2StatCalculatorTable.cs` and `Poe2OffenceLayouts.cs` (generated), `Protocol/Instance/InstanceSessionPoe2.Offence.cs`
(the session), `Poe2Monsters.HitOf` (the monster base damage).

## The calculator registry

The client computes its "virtual" stats itself (the character sheet's numbers and most combat stats). Each one is
registered once at start-up: a small function loads the stat key (Stats row + 1) into `edx`, the calculator into `r8`
and a span of dependency keys into `r9`, and calls the registrar **`0x1422074d0`**, which stores the calculator in a
table at `[0x1445e4980]` (0x50 bytes a key: `+0` the calculator, `+8` the dependents, `+0x20` the dependencies). There
are **4492 registrations** (773 with no calculator: dependency-only entries).

A calculator takes one context: `[+0]` a value cache (4 bytes a key), `[+8]` its valid bits, `[+0xb0]` the stats
object. It reads inputs through `0x1422073c0` (the value), `0x142207440` (value ≠ 0) or inline through the stats
object's lookup `0x1426c23a0` (a binary search of its sorted list, then its parent). An input that is itself virtual is
read as the value already stored, so each calculator is a pure function of its inputs and can be run alone.

Tools (`scripts/re/poe2/`):
- `stat_calculators.py --out calcs.json` runs every registration function under unicorn and writes key, name,
  calculator and dependencies (about a minute).
- `calc_disasm.py <va>` disassembles a calculator following its jumps (they span several `.pdata` fragments), with the
  stat names of the keys and the float constants.
- `calc_emu.py` runs a calculator on a stat table of our choosing (`run`, `reads`) or a plain client function (`call`).
- `offence_calcs.py --registry calcs.json --cs … --vectors …` sorts the offence closure into sums, "_final" combiners
  and custom calculators by running them, and writes `Poe2StatCalculatorTable.cs` and
  `Data/poe2-stat-sum-vectors-100.json` (about five minutes).
- `offence_models.py --registry calcs.json --check N --cs … --vectors …` checks the Python models of the custom
  formulas against the client's code and writes `Poe2OffenceLayouts.cs` and `Data/poe2-offence-vectors-100.json`.

### Sums and combiners (generated)

For each calculator in the closure of the offence roots, `offence_calcs.py` sets each input alone (37) and then
random mixes:
- **Sum**: the result is Σ weight × input over the inputs that count alone (`combined_physical_damage_+%` 0x142284fd0 =
  `physical_damage_+%`; `combined_main_hand_crit_chance_+%` 0x1422edd30 = `attack_critical_strike_chance_+%` +
  `combined_critical_strike_chance_+%`). Per-level inputs are input × (level + offset): `accuracy_rating_per_level` ×
  (level − 1) in `combined_global_accuracy_rating_+` 0x1422bea40. Inputs that give 0 alone need a condition (a charge
  count, "recently", a weapon type) and are left out: the server does not track them, and with them at 0 the client
  gives the same. An input with a condition that is true at 0 ("…_when_not_on_low_life") counts, as in the client.
- **"_final" combiner** (`combined_physical_damage_+%_final` 0x1422859d0 and 29 others): round(100 × Π max(0, (100 +
  x) / 100) − 100) in single precision, factors in read order; a permyriad combiner
  (`combined_attack_all_damage_+permyriad_final` 0x142280e50) starts from 10000 and takes a permyriad input as (10000 +
  x) / 10000. Checked with one or two inputs set (a build sets few of a combiner's 50+ inputs); with three or more,
  the client's multiplication order can move the last bit.
- Result at this build: 425 sums, 30 combiners, the rest custom. Every sum and combiner has two vectors.

## Hit damage (30 calculators)

`main_hand_` / `off_hand_` / `spell_` × `minimum_` / `maximum_` × type `_damage`; `main_hand_minimum_physical_damage`
is **`0x142247d40`**. All 30 share one shape (Poe2OffenceCalc.Damage; their inputs in read order are
`Poe2OffenceLayouts`):

1. 0 with `deal_no_main_hand_physical_damage` (and the like).
2. Each type's share that is (or becomes) this type: own = max(0, (10000 − `total_X_damage_permyriad_lost_to_conversion`)
   / 10000), others max(0, `total_Y_damage_permyriad_as_X` / 10000).
3. base = Σ over types of `…_total_minimum_base_Y_damage` × share; added = the same over `…_total_minimum_added_Y_damage`.
4. total = added × max(0, 1 + `combined_all_added_damage_+%_final` / 100) + base × max(0, 1 +
   `active_skill_base_attack_damage_final_+permyriad` / 10000) (the second factor for attacks only, on the weapon's base alone). A gem's own percentage
   (GESSPL BaseMultiplier) is not this stat: see step 6.
5. × max(0, 1 + Σ increases / 100), the increases being `combined_all_damage_+%`, `combined_hit_all_damage_+%`,
   `combined_attack_all_damage_+%`, `combined_main_hand_attack_all_damage_+%` and the type's
   (`combined_physical_damage_+%`, `combined_attack_physical_damage_+%`, … ; elemental types also the elemental ones).
6. × each more (`combined_all_damage_+%_final`, `combined_hit_all_damage_+%_final`,
   `combined_attack_all_damage_+permyriad_final`, the type's, `combined_attack_minimum_physical_damage_+%_final` …). The attack one
   has `active_skill_attack_damage_+permyriad_final_from_gem`, into which the client writes the gem level's BaseMultiplier
   (1.0: 0x1421cb7a4 and 0x14229ee57, from the row's +0xb0): **a gem's percentage scales added damage like the weapon's**.
7. Rounded (±0.5 in single precision, truncated), + `unscalable_…`, at least 0.

The weapon or unarmed base: `main_hand_total_minimum_base_physical_damage` (0x142259a00) = the weapon's with
`has_main_hand_weapon_stats` (+ round(`main_hand_base_physical_damage_from_%_dex` × dexterity / 100)), else
`virtual_unarmed_base_minimum_physical_damage`; the other types only from the weapon. Spells:
`spell_total_minimum_base_fire_damage` (0x14223c4e0) = `spell_minimum_base_fire_damage` (+ conditional terms).
Added: `main_hand_total_minimum_added_physical_damage` (0x14225a5e0) = `attack_minimum_added_physical_damage` +
`global_total_minimum_added_physical_damage` (= `global_minimum_added_physical_damage` + the player-and-minion one).

## Conversion and "gain as"

Two stages, the skill's first, then everything else (non-skill). Per stage and source type X:
- unscaled total: skill Σ max(0, each `…_to_convert_to_Y`) (0x1422265a0); non-skill Σ of
  `non_skill_unscaled_X_damage_%_to_convert_to_Y`, each max(0, base (+ the elemental one for an element) (+ keystones)).
- each conversion scaled: v when the total ≤ 100, else round(v × 100 / total).
- `X_as_Y` = converted + gained (`…_to_gain_as_Y`, sums).
- `X_damage_%_lost_to_…_conversion` (0x142227030) = clamp(total, 0, 100) − the gain as X itself.
- `total_X_damage_permyriad_lost_to_conversion` (**0x1422302d0**) = 10000 + (Ls − 100)(100 − Ln) − Σ_Z skill X→Z ×
  non-skill Z→X.
- `total_X_damage_permyriad_as_Y` (**0x142231200**) = skill X→Y × (100 − Ln(Y)) + (100 − Ls(X)) × non-skill X→Y +
  Σ over the other types Z of skill X→Z × non-skill Z→Y.

So "gain as extra" is part of the same share: the source keeps 100 − lost, the target gets as_Y, and the sum can exceed
100 %.

## Critical hits

- Attack chance, permyriad, `intermediary_main_hand_critical_strike_chance` (**0x1422eeca0**): `attack_crit_chance_override_%`
  × 100 when set; else base = weapon override, skill override, else `main_hand_base_crit_chance_from_weapon`
  (0x1422eeb20: the weapon's `main_hand_weapon_critical_strike_chance`, unarmed `unarmed_base_critical_strike_chance`,
  Character.ot 500) (+ `base_melee_critical_strike_chance_while_unarmed_%` for an unarmed melee attack); + 
  `additional_base_critical_strike_chance` + `attack_additional_critical_strike_chance_permyriad` (+ per power charge,
  per 10 shield ES, while affected by …); 0 when ≤ 0; × max(0, 1 + `combined_main_hand_crit_chance_+%` / 100) × max(0,
  1 + `…_final` / 100); rounded; at most `virtual_maximum_critical_strike_chance` (10000 when 0).
  `main_hand_critical_strike_chance` (0x1422ef630) is it unless overridden.
- Spell chance (**0x1422f01e0**): the same from `base_spell_critical_strike_chance` (+ `spell_additional_…`), the
  increase `virtual_spell_critical_strike_chance_+%` + `combined_critical_strike_chance_+%`.
  The base is the gem level's own (GESSPL SpellCritChance, written by the 1.0 client at 0x1421cb723; gems.json
  `spellCritical`). Its neighbour AttackCritChance (+0x18) goes to `active_skill_attack_base_critical_strike_chance_override` (1.0.1: 0x1421d8453
  and 0x1421d846d, again at 0x1422b88a7), so a spell with a value there alone, as a Living Lightning's bolt, has no base chance. The server rolls it for every hit of a spell (`SpellCriticalFactor`). A further stat set's
  value is added to the main set's (0x1421cb71e hands the row's to 0x142b74d50, which adds to what the stat has), so it may be negative:
  Snap 13 %, its lightning blast 11 %, its fire blast 8 %. The set's `IgnoredStats` do not take the main one's away, though Snap's name
  `base_spell_critical_strike_chance`: 0x142b49be0 looks for them among the stats and constants only, not in this column.
- Bonus, percent (**0x1422fa580** main hand, **0x1422fa9e0** spell): 0 with no multiplier; 250 with
  `critical_strike_multiplier_is_250`; else round((`base_critical_hit_damage_bonus` + the weapon's local bonus) ×
  max(0, 1 + `main_hand_critical_strike_multiplier_+` / 100) × max(0, 1 + `combined_critical_strike_multiplier_+%_final`
  / 100)), at least 0. Character.ot gives 100, Monster.ot 30. **The "+%" critical damage bonus multiplies the base
  bonus; it is not added to it** (the server added it before).

## Accuracy and the chance to hit

- `main_hand_accuracy_rating` (**0x1422bf0e0**): round((a weapon-type flat (0x142207920) + the weapon's accuracy (or
  `unarmed_base_accuracy_rating`) + `combined_global_accuracy_rating_+`) × max(0, 1 + `virtual_main_hand_accuracy_rating_+%`
  / 100) × max(0, 1 + `virtual_accuracy_rating_+%_final` / 100)), at least 0.
- `combined_global_accuracy_rating_+` (0x1422bea40) = `accuracy_rating` + `accuracy_rating_per_level` × (level − 1) +
  `accuracy_+_from_attribute_inherent_bonus` (+ `monster_base_accuracy_rating`). **`accuracy_+_from_attribute_inherent_bonus`
  (0x1423bc490) is 6 a point of dexterity**; ClientStrings' `DexterityDescription` says +8 (and the server used 8):
  the code wins. Character.ot: `accuracy_rating_per_level` 6.
- `virtual_accuracy_rating_+%_final` (0x1422be230) is the product of its mores, × 2 with `accuracy_rating_is_doubled`
  or `virtual_keystone_resolute_technique` (0x14235f600: `resolute_technique`, `map_resolute_technique`, or
  `gain_resolute_technique_while_do_not_have_elemental_overload` without `keystone_elemental_overload`), rounded once.
  Resolute Technique's "Never deal Critical Hits" stays the server's own check (`PlayerAttackCriticalChance`).
- Distance (in-game, **0x141e7c4c0**)
: the squared grid distance between the attacker's and the target's cells
  (Positioned `+0x444`); within 20 cells (d² ≤ 400) no change; beyond, accuracy × (1 + p × min((√d² − 20) / 100, 1) /
  100), floor(x + 0.5) (0x1405258b0), with p = `virtual_accuracy_rating_+%_final_at_max_distance_scaled` (0x1422bfcd0:
  min(0, round((`accuracy_rating_+%_final_at_max_distance_scaled` − `accuracy_range_penalty_+%`) × max(0, 1 +
  `distance_scaled_accuracy_rating_penalty_+%` / 100)))); Character.ot's base −90, so −90 % at 120 cells. A monster has
  none unless the player has `enemy_hits_against_you_have_distance_based_accuracy_falloff` (then −90). Then the close-range
  and rarity bonuses (0x141e7c310), `support_reach_accuracy_within_2m_+%_final` within 20 cells, and × (100 +
  `virtual_accuracy_rating_+%_final_from_effective_level`) / 100. web:poe2db.tw/us/Accuracy says "no penalty within 2
  metres, up to 90 % less beyond 9 metres": the start fits 20 cells at about a decimetre a cell, the end does not (the
  client reaches the full penalty at 120 cells).
- The chance (in-game **0x141e7cae0** → 0x141e7c7f0): evasion = trunc(`evasion_rating` × (100 +
  `virtual_evasion_rating_+%_final_from_effective_level`) / 100); then against a monster **0x1426fe180**: 1.25 A / (A +
  0.3 E); against a player or a player's minion **0x1426fe260**: **1 − 0.95 E / (E + 4 A)**; both clamped to [1 −
  `maximum_chance_to_evade_%` / 100, 1] (no upper bound with `chance_to_hit_uncapped`); 0.75 when both are 0.
  `maximum_chance_to_evade_%` (0x142304a10) is 50 with `maximum_chance_to_evade_is_50%`, else a GameConstants value
  (0x144731800 + 0x168; wave 104 read DefaultMaxEvadeChancePercent 95). `virtual_extra_evasion_rolls` n: c^(n+1) for
  n > 0, 1 − (1 − c)^(1−n) for n < 0. Uncatchable hits (0x141e7c8a0): `cannot_evade`, blinded / heavy-stunned / dazed /
  pinned / full-life conditions.
- The sheet's estimates (`display_main_hand_chance_to_hit_%_at_min_range` 0x1423031e0 …) call the same two functions
  against `character_sheet_reference_evasion` (DefaultMonsterStats Evasion at `character_sheet_monster_level`).

## Armour

**0x1426fe100**(armour, additional %, maximum %, penalty %, damage): min(max / 100, additional / 100 + A / (|A| + 10 D))
− penalty / 100 (0 for A / (…) when A + D = 0). The sheet (0x142305b10) feeds it armour × `virtual_armour_%_applies_to_physical_damage`
/ 100 (+ evasion with `evasion_rating_also_reduces_physical_damage`), `virtual_maximum_physical_damage_reduction_%`
(Character.ot 90, Monster.ot 75) and the reference hit of DefaultMonsterStats.

## Resistances and penetration

The client's mitigation estimate against its reference monster (`estimate_mitigated_main_hand_minimum_fire_damage`
0x1423a4960) assumes a 0 % resistance: `hits_treat_enemy_fire_resistance_as_x%` when set (no penetration then), else 0
− `non_critical_strikes_penetrate_elemental_resistances_%` − the hand's penetration, compared with 0 (−50 with
`elemental_penetration_can_go_down_to_override`) by `cmovl` (a min). Against 0 % it lowers the resistance below 0. What
penetration does to a positive monster resistance is decided by GGG's server and is not in this estimate; the server
keeps wave 104's rule (a positive resistance down to 0 at most). Not changed here.

## Speed

- `main_hand_attack_speed_+%` (**0x1422c44a0**): max(−99, round((100 + `combined_main_hand_attack_speed_+%`) × max(0, 1 +
  `combined_attack_speed_+%_final` / 100) × max(0, 1 + `main_hand_attack_speed_+%_final` / 100) − 100)).
- `base_skill_attack_time_main_hand` (**0x1422c4db0**): the weapon's (or unarmed) duration / max(0, 1 +
  `active_skill_attack_speed_+%_final` / 100), rounded; int.MaxValue at −100 % or less.
- `cast_speed_+%_for_scaling_and_display` (**0x1422c8160**): max(−99, round((100 + `combined_cast_speed_+%`) × max(0, 1 +
  `combined_cast_speed_+%_final` / 100) − 100)); `spell_cast_time_ms` (**0x142307f50**): round(base / max(0, 1 + speed /
  100)) + `total_cast_time_+_ms` (the base: `base_spell_cast_time_ms_override`, else `base_spell_cast_time_ms`,
  0x14236a000). Ported and tested; the server's action timing (`ActionSeconds`) is not switched over yet.

## Monsters

- Base damage (**0x1423c4810** minimum, **0x1423c4c60** maximum), with `uses_default_monster_stats`: b =
  trunc(trunc(DefaultMonsterStats `Damage` (+0x8; `MinionDamage` +0x28 for a player's summon) × the attack duration /
  1000 (1 with `monster_base_disable_attack_time_scaling`)) × `monster_base_relative_offensiveness` / 100); minimum b −
  trunc(b × `monster_base_damage_range` / 100), maximum b + that (unsigned), each plus `unarmed_base_minimum_/maximum_physical_damage`.
  The server takes the relative offensiveness as MonsterVarieties DamageMultiplier, the range as MonsterTypes
  DamageSpread and the duration as MonsterVarieties AttackSpeed (by name; the stat writer is not traced).
  **The monsters carry `monster_base_disable_attack_time_scaling`, so the server leaves the attack time out**
  (`Poe2Monsters.HitOf` passes `scaleByAttackTime: false`): web:PoB-PoE2 `Data/Spectres.lua` sets
  `baseDamageIgnoresAttackSpeed = true` on 617 of its 619 monsters (none false), and web:poe2db's Beira (11–16 at
  level 2, attack time 1.695 s) is the unscaled value (PORTING-POE2.md, "Path of Building PoE2").
  Which stat row gives a variety the flag is not traced, so every variety is taken to have it.
  What the client's rule changes on the server is the truncation: the table value is truncated before the multiplier.
  The result is dealt in full; `Game_POE2_MONSTER_DAMAGE` (percent, default 100) scales it for comparisons.
- **`Game_POE2_MONSTER_SWEEP_HITS`** (on; =0 off, inferred): each sweep of a monster's combo hits for itself, with its stat set's share
  ([damage order](poe2-damage-order.md), "A monster's combo"): a full combo of most of these monsters deals a player who stands still 1.2 to 2.8
  times as much (Count Geonor's longest 3.6, Jade Warrior's 3.8; 95 of 133 clips land every sweep at any distance). A clip with a sweep of a shape that is
  not ported (a crescent or an hourglass) still hits once. A melee whose sweeps miss who stands before it is timed by where they come nearest (ours);
  a kit's attack that only goes behind the monster is not started (ours). Off, a swing hits once with the whole hit. Not shown: that the official server deals each of them.
- **`Game_POE2_LIGHT_STUN_SCALE`** (on; =0 off): the light stun chance is 58 % of the hit's share of a monster's threshold and 44 % of a
  player's (GameConstants `LightStunRatioScale` 58, `LightStunRatioScalePlayer` 44), none under the minimum of 15, so a hit needs 25.9 % and 34.1 % of
  it to stun at all. The client loads both and never reads them (all 327 callers of the constants' getter `0x142b19330`, build 27491293), and
  its help text (KeywordPopups rows 57 and 58) speaks of 100 % for the whole life, but the official server uses them (recorded once, 2026-12-27,
  1.0.1): 283 of 1472 hits with a bow made a monster flinch, best fit 0.60 to 0.66 times the share of life, 1 is ruled out; 17 of 286 hits on the
  player, best fit 1.02 to 1.08 (0.44 with the monsters' more for physical and melee hits is 0.88 to 1.17). The same switch has the monsters'
  `inherent_light_stun_damage_+%_final` (`0x142828f00`: DefaultMonsterStats +0x38, which the schema calls `AltLife2`; 0 % at level 1, 29 % at 65,
  59 % at 80): the client works it out and applies it nowhere, so that it multiplies the stun damage is by its name. The heavy stun's
  build-up uses neither: its own scales only (`0x14221b2bd`), no minimum.
- **`Game_POE2_STUN_KEEPS_WAY`** (on; =0 off): a light stun halts a monster's walk and the walk goes on when it ends (same recording: 164 of 190 walked
  on in the very frame, 0.53 s after the flinch began; one hit in its attack begins a new one then, not the rest of the old).

- `monster_base_accuracy_rating` (0x1423c50b0) and the elemental / chaos "more from monster level"
  (0x1423c4510 / 0x1423c4690) read DefaultMonsterStats `Accuracy`, `MoreElementalDamage` (+0x40) and `MoreChaosDamage`
  (+0x44): found, not ported (they read the table through `0x1421e74c0`, which the vectors do not emulate).
- The player-facing chance to hit is 0x1426fe260 (above): monsters hit players far less often against high evasion
  than wave 104's 1.25 A / (A + 0.3 E) said.

## The server (switches)

- **`Game_POE2_OFFENCE_CALC`** (on; =0 off): a gem cast's hit damage per type from the evaluator (`OffenceDamage`,
  `SkillCastPoe2.TypedDamage`): the weapon's range as the main hand's physical base (the server's weapons are one
  physical range), GESSPL BaseMultiplier as `active_skill_attack_damage_+permyriad_final_from_gem`, the spell's resolved base
  damage, the gem's set constants and level stats, the passives', quest rewards' and worn items' global stats,
  Character.ot. The supports' damage is still the cast's `DamageMore`; the wave 101 passive increase is not added again.
  The registry's spells (`SpellHit`) roll each part from the evaluator too (`OffenceSpellDamage`): that stat set's merged
  stats and base damage in place of the main set's. Before, they rolled the gem's base damage and the passive increase
  was skipped for them as well, so a spell hit the same whatever the player's increases (live 2026-12-09).
  With `Game_POE2_COMBAT_RULES=1`: accuracy, distance falloff, both chances to hit, the attack's critical chance
  (supports' increase as one more `critical_strike_chance_+%`, their more after) and bonus follow the client.
- **`Game_POE2_MONSTER_BASE_DAMAGE`** (on; =0 off): monster hits start from the client's base damage formula.

## Not done

- The per-type roll: the server rolls the summed range once (the client's hit rolls each type).
- Supports through the client's stats: what they convert and gain is (`SkillModifiers.CalculatorStats`); their `…_+%_final` stats
  feed the combiners in the client, the server keeps its multiplier and puts it before the rounding for attacks, after it for
  spells; added damage effectiveness (`active_skill_gem_added_damage_effectiveness_+%_final`: no
  GESSPL column read yet); the weapon's elemental local damage as separate types.
- Ailments: the client's estimates exist (`estimate_ignite_damage_from_hit_+permyriad_per_minute`,
  `display_minimum_roll_main_hand_ignite_damage_per_minute`, `estimate_chill_magnitude_from_hit_+permyriad`,
  `combined_chance_to_ignite_+%_final`, the `virtual_*_damage_can_*` flags) and are listed by `stat_calculators.py`;
  not decoded yet. Shock, freeze / chill build-up, bleed, poison, electrocute, heavy stun and armour break stay wave 92 /
  104's.
- Leech, damage over time, monster rarity and map mods: unchanged (waves 98, 104, 105).
- Action timing from `spell_cast_time_ms` / `base_skill_attack_time_main_hand`.
- The off hand (`InstanceSessionPoe2.DualWield.cs`): attacks take turns with each hand's own damage, critical hits and accuracy, and
  a skill with `display_skill_hits_with_both_weapons_when_dual_wielding` hits once with each (two hits: by Path of Building). Open:
  `display_attack_X_hits_with_both_weapons_while_dual_wielding` (the panel shows one hit of it), stats of a shield's values.
  Three stats say how often two weapons hit. `display_skill_hits_with_both_weapons_when_dual_wielding`: every hit of the set, once with
  each. `display_attack_X_hits_with_both_weapons_while_dual_wielding`: only these attacks of a sequence, X read as digits (Shadow Assault
  13, Haemorrhage 1, Perforate 23). `display_hits_X_additional_times_while_dual_wielding` only describes the clip, whose contacts have
  those hits already (Charged Slash from Ready Stance 5 with two weapons, 3 with one), so it is not added. Which hand strikes each of
  those 5 is not read; all deal the main hand's damage.
  Both hands are always of one weapon class ("Together"), so what asks for the main hand's class is right for both. The panel's hit,
  attacks and damage a second are the average of both hands (`0x14275bfb0`), before the gem's percentage and the player's increases.
- Double damage: the client has a calculator (0x1427bc7b0), but no 1.0 passive, item, unique, gem or support gives the chance.
- Accuracy: `Poe2CombatRules` still has 8 a point of dexterity for the build before 1.0; the supports' `AccuracyMore` is not used.
- Freeze, chill, ignite chance and shock chance, before or after the target's defences: not in the client's texts, by Path of Building
  ([damage order](poe2-damage-order.md)).
- A critical hit above the range's maximum is split into types as the maximum is (`TypedAttackDamage.Split`).
- A "have not ... recently" input counts always when the server does not set its state (`is_at_maximum_rage`). Physical hits of minions go past the monster's armour.
- Compared with the client's calculators under the emulator: mana cost (`0x1427d1690`, 400 random cases), radius (`0x142738670`,
  `0x142738790`, `0x142738930`, 500 cases), both cut to whole numbers at each step (`SkillModifiers.Cost`, `RadiusMultiplier`, `Radius`);
  so the radius' percent is the integer square root (`0x141c0f0b0`) of 100 × (100 + the area's sum) and the radius the base's units times
  it, cut to a whole unit: an increase of a few percent alone may bring nothing. Of 10 % more area Ice Nova (32) and Enfeeble (31) get one
  unit, Earthquake (18) none, and of 6 % none of them. A test of such a node looks for the value beside which it gains a unit
  (`PlayerStatCasesPoe2Tests`);
  duration (`0x14272e9a0`) and cooldown (`0x142795bf0`) round to the nearest and agreed on the cases tried. The pools have their own
  vectors (`sheet_vectors.py`). Every radius of a skill is cut to a whole unit (`AreaCells(units, factor)`), Shocking Leap's ground to the
  nearest (`0x1427b5600`); Glacial Cascade's distances and Infernal Legion's ring, which no calculator counts, are not. The client's
  `cascade_attack_total_distance` has no area in it, while the server's cascade grows with it: open. A life cost has its increases
  before the cost final, as the client's.
- A skill's own damage over time (`InstanceSessionPoe2.SkillDotFactor`; `0x1426d6d30` and the other types' and areas', 2000 random
  cases): 1 + one sum of increases, times each "more". Spell and projectile damage count only for a stat set with
  `spell_` or `projectile_damage_modifiers_apply_to_skill_dot` (Essence Drain and Contagion have the first, Flame Wall neither), area
  damage only for an area's; what is for hits or attacks never. A type's damage over time multiplier (the Shaper and Elder
  suffixes) is a factor of its own. Left out: `damage_over_time_+%_while_hindered` (from buffs only).
- Nothing here is seen live.
