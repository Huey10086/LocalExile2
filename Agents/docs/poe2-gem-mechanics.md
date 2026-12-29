# PoE2 gem mechanics on the server

> **Build:** the addresses, table rows and wire ids on this page are for Steam build 26744644 (0.5.5) unless a line
> names another build. Check them on 1.0 before use: [message ids](poe2-client-messages.md), [1.0 notes](poe2-1.0.md).

What the server does with the PoE2 support, persistent and minion gems beyond the wave 46 follow-up (PORTING-POE2.md),
on Steam build 26744644. The full gem → stat → implemented / missing matrix is
written by `scripts/re/poe2/gem_coverage.py` (not in Git). Everything here is static
work with unit tests; nothing is seen live yet.

## How the matrix is made

1. `gems.py` and `supports.py` write `data/poe2/gems.json` / `supports.json` from the client's tables (SkillGems,
   GrantedEffects, GrantedEffectStatSets, GrantedEffectStatSetsPerLevel, GrantedEffectsPerLevel, ActiveSkills).
2. The Gateway's `poe2-gem-coverage <out.json> [gems.json]` (`GemCoveragePoe2.Export`) writes the server's own view:
   each skill gem's path (`GemCoveragePoe2.HandlerOf`: the skill engine's registry, `Poe2SkillKinds`, the attack shapes
   of `AttacksPoe2.ShapeOf`, Unearth's raise) and the `SkillModifiers` member each support stat goes into
   (`SupportsPoe2.Bucket`, which is `SupportsPoe2.ApplyStat` on a scratch instance: `ApplyStat` now returns the member).
3. `gem_coverage.py` scans `src/**/*.cs`: a stat is implemented when its name is a string literal outside the generated
   key table `Poe2SkillStatKeys.cs`, or, for a support stat, when its member (or the accessor derived from it, the
   script's `DERIVED`) is read outside `SupportsPoe2.cs`. A support stat parsed into a member nobody reads is "computed".
4. `scripts/re/poe2/web/poe2db_gems.py` fetches poe2db.tw's page of every gem (one request per 1.1 s, a generic
   User-Agent, robots.txt read first, cached under `data/web/poe2db/gems/`, never committed) and writes
   `data/web/poe2db/gems-summary.json` (description and stat lines). The matrix shows the description as
   "web:poe2db", a reference for behaviour the client data only names.

Rerun after `gems.py`, `supports.py` or a server change:

```bash
python scripts/re/poe2/web/poe2db_gems.py        # optional, cached
python scripts/re/poe2/gem_coverage.py
```

## Projectile continuation: pierce, fork, chain

`ProjectileContinuationPoe2` (switch `Game_POE2_PROJECTILE_CONTINUATION`, on) gives every player projectile a budget
of pierces, forks and chains from its gem's main stat set and its compatible supports (Pierce I–III, Chain I–III, Fork,
Projectile Acceleration II), and asks it at each strike what happens next. The order and the numbers are the client's
(build 26744644):

- The contact handler `0x141b1d280` tries the split first (`0x141b1b600`, state `+0x4d0` = 3), then the pierce
  predicate, projectile vtable `+0x9b0` = `0x141b1f9e0`: it pierces while the pierced count `+0x59c` is below the count
  `0x141b1b230` makes from `projectile_number_of_targets_to_pierce` (`0x141b1b9f0`: stat `0x16ee` plus the projectile's
  `+0x5da`, zeroed by the constructor at `0x141b15ec6`), never with `virtual_projectiles_cannot_pierce` (`0x1fa8`),
  always with `virtual_always_pierce` (`0x16f4`).
- A projectile that does not pierce ends at the contact. Its end handler `0x141b1c100` forks first (`0x141b26b10`: a
  target struck, forks used `+0x5ac` below vtable `+0x938` = `0x141b1b6a0`, `virtual_number_of_forks_for_projectiles_final`
  `0x269c`, not `virtual_projectiles_cannot_fork` `0x1f9e`), else chains (`0x141b26cb0`: chains used `+0x5a0` +
  `+0x5a4` below the count of `0x141b1b7f0` / `0x141b1b960`, which read `unscaled_number_of_chains_for_projectiles_from_modifiers`
  `0x42ea` and `combined_chain_count_+%_final`, not `virtual_projectiles_cannot_chain` `0x1fa2`), else returns.
- The fork `0x141b24ac0` fires 2 projectiles (3 on `virtual_chance_to_fork_extra_projectile_%`), spread over π/2
  (`0x3fc90fdb` at `0x141b24af3`) × (1 + `forking_angle_+%` / 100); `0x141b1bb70` lays them from the direction − spread / 2
  in equal steps: two forks at ±45°. (PoE1's runtime in `Core/Projectiles` uses ±30°: not this client's.)
- The chain's target search (27491293: `0x141d02a10`; before `0x141b25230`) looks within the chaining distance `0x141c13060`: base 60
  cells (the `0x3c` passed at `0x141d02baa`) with `chaining_range_+%`, cut to a whole number (and `active_skill_base_radius_+` when its
  caller's flag asks for it, not followed; the server leaves it out). It is not a radius to convert: 1.0's test
  `0x141d16260` compares the squared cell difference with (distance + the target's targeting size)². Of those it finds it leaves out
  the one it leaves (`0x141d02f8f`); those of the volley's hit list, if there is another (`0x141d02d13`; always with
  `cannot_chain_to_previous_targets`, `0x141d03086`); those a sister projectile is chaining to, if there is another (`0x141d02d90`); and
  takes the nearest to the projectile (`0x141d02ea3`). 0.5.5 drew one at random. A projectile sent back to one it has struck
  does not touch it again (the contact asks the list, `0x141cfa56f`). Not built: the kind it prefers (`+0xa68`, `0x141d02e13`, not
  identified) and a monster's `prevent_projectile_chaining_%_chance` (no monster in the data has it). Not seen in the real client.
- The pierce count from a chance (`base_chance_to_pierce_%`: Pierce I's 100, Projectile Acceleration II's 40): every
  whole 100 % is a pierce, the rest a chance of one more, rolled once per projectile. How the client's stat calculator
  turns the chance into `0x16ee` is not traced; the rule is web:poe2wiki.net/wiki/Pierce.

The server's flights ask the budget at each strike: the spells' `SpellFly` / `SpellFlyCells` (a fork's and a chain's new
flights start at the monster struck with the range left; the explosion part bursts only where the last flight stops) and
the attacks' `ProjectilesTick` (a fork's projectiles join the list; a chain turns the projectile to its target). A fork
child keeps the parent's chains, forks left and its volley's hit list, not its pierces. A spell projectile's later hits meet
the conditions of the supports' conditional "more" (`ProjectileContinuationPoe2.HitConditions` into `ConditionalDamage`):
Fork's `support_fork_forked_projectile_damage_+%_final` (−30 %) on the forked projectiles only, Pierce I's
`..._if_pierced_enemy` (−20 %) after the first pierce, Pierce III's `..._per_pierced_target` once for each enemy pierced
(added up into one factor, as the client counts a `_final_per_` stat, `0x1427849b5`). The explosion where a flight stops and
Spark's sparks meet them too. A spell's hit takes the supports' damage by type (`SpellSupported`: conversion, gain, removed
types, each type's "more"), then each type's resistance; the ailments use the same amounts, and a spell's own damage over
time neither converts nor gains (`SkillModifiers.OverTimeFactor`). An attack's hit keeps the weapon's own types
(`AttackDamageTypes`): the skill converts the physical part only, then the supports apply once to each type; the record sent
to the client has them on the unconverted weapon, so the server keeps the hand's own stats beside it
(`GrantedSkillPoe2.HandStats`). A "more" with a
condition the server does not judge is parsed and never applied; the matrix shows it as computed (bucket
`MoreConditional`). Spark handles piercing, splitting, forking and chaining on its own path. A redirected projectile keeps the original launch
clock and radial limit, then checks its new terrain and corridor from the point of contact. The skill record carries the budgets the client reads
(`ProjectileContinuationPoe2.RecordStats`: `0x16ee`, `0x16f4`, `0x269c`, `0x42ea`) beside the projectile count, so the
client's own projectiles should continue the same way.

Ricochet: at a wall one roll per projectile against `projectile_chance_to_chain_1_extra_time_from_terrain_%` (TinyMT seeded with the
action's sequence and the caster, `0x141d01640`); a chain from a wall needs a target of the usual search, without one the projectile
stops there (`0x141d04d20`, `0x141cf9260`). Inferred: it counts as a chain for "after chaining" conditions. Phasing: nothing within 60
cells of the start is touched (`0x141cfaedd`, `0x141d02180`). The three stats (`0x4e36`, `0x491d`, `0x2f22`) are in the skill's record;
the chance at a wall is one sum there of the supports' and the player's own (passives, items).

### One hit list per volley

All projectiles of one launch share one hit list, so together they hit a target once (`VolleyHitsPoe2`, switch
`Game_POE2_VOLLEY_HITS`, on; build 27491293). More projectiles reach more targets; they do not add damage on one.

- **Launch** `0x141d07710`: without `projectiles_can_shotgun` (`0xa94`, asked at `0x141d078b6`) the volley takes one list
  (`0x141d078e7`; the projectile's `+0x660`), with it each projectile its own (`0x141d098c7`). Gems with the flag: Ethereal Knives,
  Fragmentation Rounds, Incendiary Shot, Permafrost Bolts, Shockburst Rounds' shards and the shards of `ComboKnifeThrowPlayer`,
  `IceFragmentsPlayer` and `BallisticFleshChunkPlayer`; of the monsters' skills the two `BurstShot...BoltMonster`. No support has it.
- **Contact** `0x141cfa280`: a target in the list is not touched, the projectile flies on (`0x141cfa56f`). Every contact enters its target
  (`0x141d03da6`), before the hit is rolled, so an evaded arrow counts too.
- **Pierce and chain** keep the list. **Fork** (`0x141d02300`), **split** (`0x141d02931`) and the split at the end of the range (`0x141d04ac0`)
  launch with the parent's, or with a copy of it under the flag. Whom a chain takes: see "Projectile continuation".
- **Return** (`0x141d054e0`) uses the list's second half: each target once more on the way back. The server has no returning projectiles.
- **Tornado Shot's nova** and a mirror's start one new list for the nova (`0x141d065c1`, `0x141d06a90`), so the copies of one arrow hit a
  target once together, and once more than the arrow.
- **Launches of their own**, each with a new list: every repeat of Barrage, every spectral projectile, and every projectile that leaves on its own time (Freezing
  Shards and Pestilent Volley queue them, `0x141f6e470`, `0x141f9abe0`; Whirling Blades by its text).
- **Explosions and other areas** never ask or fill the list (no caller of `0x141d01f50` among them): a Fireball's hit and its explosion both
  count, and so do the areas of two arrows that end side by side. So Electrocuting Arrow, Lightning Rod, Escape Shot and Freezing Salvo, whose arrows
  touch nothing and strike with the area where they land, hit a target with each arrow that lands beside it.
- Spark keeps its list for the cast and clears it each second, by its own text; Spiral Volley's one list is its text's.
- `0x141cf5650` with the new list at `0x141d0cf10` is the contact of what falls to the ground, not of a flying projectile.

A spell's flights are decided at the cast; those of one cast go on together in the order of time (`FlyTogether`), so the projectile that is
there first takes the hit. A monster's volley hits the player once. Open: that the official server decides as this client code does is
inferred; the class at `0x141f38380` (row 9000) answers the flag itself in one state and has not been identified.

### One hit list per volley

All projectiles of one launch share one hit list, so together they hit a target once (`VolleyHitsPoe2`, switch
`Game_POE2_VOLLEY_HITS`, on; build 27491293). More projectiles reach more targets; they do not add damage on one.

- **Launch** `0x141d07710`: without `projectiles_can_shotgun` (`0xa94`, asked at `0x141d078b6`) the volley takes one list
  (`0x141d078e7`; the projectile's `+0x660`), with it each projectile its own (`0x141d098c7`). Gems with the flag: Ethereal Knives,
  Fragmentation Rounds, Incendiary Shot, Permafrost Bolts, Shockburst Rounds' shards and the shards of `ComboKnifeThrowPlayer`,
  `IceFragmentsPlayer` and `BallisticFleshChunkPlayer`; of the monsters' skills the two `BurstShot...BoltMonster`. No support has it.
- **Contact** `0x141cfa280`: a target in the list is not touched, the projectile flies on (`0x141cfa56f`). Every contact enters its target
  (`0x141d03da6`), before the hit is rolled, so an evaded arrow counts too.
- **Pierce and chain** keep the list. **Fork** (`0x141d02300`), **split** (`0x141d02931`) and the split at the end of the range (`0x141d04ac0`)
  launch with the parent's, or with a copy of it under the flag. A chain leaves out who is in the list, and whom a sister projectile
  is chaining to while there is anyone else (`0x141d02a10`).
- **Return** (`0x141d054e0`) uses the list's second half: each target once more on the way back. The server has no returning projectiles.
- **Tornado Shot's nova** and a mirror's start one new list for the nova (`0x141d065c1`, `0x141d06a90`), so the copies of one arrow hit a
  target once together, and once more than the arrow.
- **Launches of their own**, each with a new list: every repeat of Barrage, and every projectile that leaves on its own time (Freezing
  Shards and Pestilent Volley queue them, `0x141f6e470`, `0x141f9abe0`; Whirling Blades by its text).
- **Every contact event of a clip** is a launch too, also several of one moment: OnContact (`0x141cf5650`) clears the byte that would take
  over the action's own list (`0x141cf5c7c`, handed on by `0x141cf608f` and `0x141cf6f9f` to the test at `0x141d078c0`). Rootdredge's
  `spell_projectile_01` has five contacts at 1178 ms and his three shells leave one at each of the first three, so each may hit.
- **Explosions and other areas** never ask or fill the list (no caller of `0x141d01f50` among them): a Fireball's hit and its explosion both
  count, and so do the areas of two arrows that end side by side. So Electrocuting Arrow, Lightning Rod, Escape Shot and Freezing Salvo, whose arrows
  touch nothing and strike with the area where they land, hit a target with each arrow that lands beside it.
- Spark keeps its list for the cast and clears it each second, by its own text; Spiral Volley's one list is its text's.
- **What rains down** (`projectiles_rain`, `0x25a7`, asked by OnContact at `0x141cf5690`) does not go through the launch: OnContact calls
  `0x141d0c700` once for each projectile (`0x141cf58eb`), which plays `projectileRainUP_01` / `projectileRainDOWN_01`, and each landing
  (`0x141d0ce60`) drops the list it came with, begins a new one (`0x141d0b080`, called at `0x141d0cf4b`) and strikes there
  (`0x141cf8960`). Without the flag OnContact goes on to the launch above (`0x141cf590d`). No skill in `monster-skills.json` has it.

A spell's flights are decided at the cast; those of one cast go on together in the order of time (`FlyTogether`), so the projectile that is
there first takes the hit. A monster's volley, that of one contact, hits the player once. Open: that the official server decides as this client code does is
inferred; the class at `0x141f38380` (row 9000) answers the flag itself in one state and has not been identified.

## Duration, limit and minion levels

`SupportMechanicsPoe2.Duration` (switch `Game_POE2_SUPPORT_DURATION`, on):

- `SkillModifiers.DurationMultiplier` (`skill_effect_duration_+%`, `support_*skill_effect_duration_+%_final`: More
  Duration, Less Duration, Swift Affliction ...) scales the gem level's `DurationMs` and its K3 stats'
  `base_skill_effect_duration` / `base_secondary_skill_effect_duration` (`SupportedCombat` → `Lasting`): the minions'
  time, the curses', offerings', warcries' and heralds' durations.
- A spell's parts are scaled the same way (`SupportMechanicsPoe2.WithDuration` in `SpellUse`): Spark's and Frostbolt's
  flight length, grounds, storms, orbs, bombs and damage over time all read `base_skill_effect_duration`.
  `SkillCastPoe2.DurationMore` carries the factor for the engine's `DurationSeconds`.
- Orb of Storms and Solar Orb are run by the client's own action from the skill record's stats, so the record carries
  the scaled duration as `skill_effect_duration`, with the orb's period, hits, limit (`base_limit_+` included) and
  radii, and the server's orb uses the same numbers (`Poe2SkillRecordStats.Orb`, `InstanceGemsPoe2.OrbOf`;
  PORTING-POE2.md, "The sustained orbs").
- `base_limit_+` adds to a gem level's minion limit when it has one (a limit of 0 keeps the code's own default).
- `supported_minion_skill_gem_level_+` takes the minion level of the gem level it reaches (the gem's other values stay
  at its own level, so the record's cost and the tooltip do not change).

A support's "+N to Level of Supported Fire Skills" (the five Masteries, Esh's Prowess) and Uhtred's Exodus, Omen and Augury ("if no
other / exactly one / exactly two other Supports are modifying them") raise the skill's level itself (`SupportsPoe2.GemLevels`, in
`EquippedLevel`), so its record names that level's row. Only supports that can modify the skill are counted.

## A gem's own quality on areas, and what takes a skill's further numbers

- A gem's quality may give `active_skill_area_of_effect_+%_final` (the curses among them: 20 % quality is 10 % more area on Elemental
  Weakness and Vulnerability). `SupportsPoe2.OwnArea` counts it for every area the skill has, its banner too; what only a further set has (`Game_POE2_SET_AREA`) is that set's (switch
  `Game_POE2_QUALITY_AREA`, on).
- A part a gem triggers (the ground of Freezing Trap, the Darkness of Blade of Night) has the gem's further quality as well
  (`Game_POE2_TRIGGERED_QUALITY`, on).
- Detonate Dead's burst takes the supports' area (Magnified Area, Concentrated Area); Quench's ground takes Persistent Ground's duration.
- Quench gives its cold to "the Triggering Skill" (GemEffects) also when that skill is channelled: Blade Plunge's strike and blast
  (`Game_POE2_QUENCH_TRIGGERING`, on).
- A cascade of a curse looks for its place from where she stands at that time without moving her there (`DirectionWalk.Look`): she may
  walk while the curse is cast.
- A minion's Toxic Residue cloud bites with Cloud of Vipers when the support is on the minion's skill.

## Ailments

`SupportMechanicsPoe2.Ailments` (switch `Game_POE2_SUPPORT_AILMENTS`, on), in `SpellApplyAilments` and the attacks' hits:

- "never" (`never_ignite`, `never_shock`, `never_freeze`, `cannot_inflict_elemental_ailments` ...) stops the ailment;
- the chance of shock and ignite is the hit's own share plus the supports' added chance, times their "more"
  (`support_ignition_chance_to_ignite_+%_final` ...), at most 1;
- chill, shock and ignite effect, and chill, freeze, shock and ignite durations, take the supports' effect and duration;
  Swift Affliction's "more Magnitude of Damaging Ailments" is on ignite, bleeding and poison, and `faster_burn_%` (Ignite
  I-III) multiplies the ignite's rate and divides its duration, as the client does (`0x1427880c1`, `0x142784a52`);
- bleeding and poison come from the supports' chances (Bleed, Poison, `base_chance_to_poison_on_hit_%`,
  `base_chance_to_inflict_bleeding_%`) and the skill's own: GameConstants' rates (bleeding 900 % of the physical hit a
  minute for 5 s, poison 1200 % of the physical and chaos a minute for 2 s: `Poe2AilmentConstants`) times the supports'
  effect and duration. Of a monster's bleedings the strongest deals its damage, each with its own end
  (poe2-damage-order.md); it has one poison of the player and
  `number_of_additional_poison_stacks` more. The bleeding shows its buff (`bleeding`, row 153, no values); the poison's row
  (`poison`, 3 values) is not sent.

## Culling

"These thresholds are checked before the damage of the Hit is applied" (1.0's KeywordPopups CullingStrike): 35 % of the
life for a normal enemy, 20 % magic, 10 % rare, 5 % unique. A hit that kills such an enemy by itself culls it too. Life
Drain's and Soul Drain's recovery comes over four seconds; the next cull refreshes it, nothing stacks (`RecoverOnCull`).

## Supports whose damage depends on what the hit finds

`InstanceSessionPoe2.HitConditionsOn` judges a hit; `SupportsPoe2.ConditionTokens` maps a stat's name to its condition. The
rules are the client's texts (`gem_stat_descriptions.csd`), a metre is 10 radius units:

| Supports | Condition |
|---|---|
| Zenith | mana above 90 % of the maximum when the hit lands; a spell's damage over time takes it when it is inflicted, if its set has `spell_damage_modifiers_apply_to_skill_dot` (0x1426dd22d; Contagion, Essence Drain, not Flame Wall). So with every "more" of a spell: projectile damage counts over time by `projectile_damage_modifiers_apply_to_skill_dot`, area damage for a hit and over time by the set's `is_area_damage` (Fireball's burst, not its bolt) |
| Pursuit, Retreat | the player damaged an enemy with a Projectile Attack / a Melee Hit in the past 8 s (the third tier: 4 s); not the mirage, a totem or a minion |
| Clash | the enemy's share of its life above or below the player's; at the same share neither |
| Elemental Confluence | once for each elemental ailment on the enemy |
| Longshot | none up to 3.5 m, all from 7 m on |
| Close Combat | all up to 1 m, none from 3.5 m on |

Between the two distances the bonus goes evenly. That is read from the texts' "scaling down to"; the client has no
calculator for it.

## Supports of persistent buffs that give the player a stat

Each has an invisible buff of its own (BuffDefinitions 2410 to 2414 and 2653 to 2659, implementation
`SupportPersistentBuff`), whose stat is the player's while the supported skill is on. MergeMode 1: one for each supported
skill, so two add up. `InstanceSessionPoe2.PersistentSupports` has the pairs: Precision, Clarity, Vitality, Herbalism,
Cannibalism, Thornskin, Direstrike (attack damage on low life), Upwelling (minion damage below full mana), Warm Blooded, Cool
Headed and Strong Hearted (freeze, ignite and shock on the player). Not built: Tangmazu's, Seraph's Heart, Atmospheric Mana,
Puppet Master and Mysticism.

## Supports that give a buff for a time, and those of charges

`InstanceSessionPoe2.SupportBuffs.cs`; only the player's own use of the skill counts, not a totem's, a minion's or the mirage's.
Each buff lasts its own seconds times the skill's duration.

| Support | Given when a supported skill | Gives |
|---|---|---|
| Ice Bite | freezes a target | a share of the damage gained as cold; 50 % longer from a unique one |
| Innervate | shocks or electrocutes a target | a share gained as lightning |
| Thrill of the Kill | culls a shocked or electrocuted target, whatever gives the Culling Strike (a support, the skill itself, the weapon, the player) | a share gained as lightning, and shock chance (II) |
| Arcane Surge | has cost its share of the maximum mana, each skill counted for itself | 15 % cast speed, 20 % more mana regeneration (`KeywordPopups` ArcaneSurge), times `arcane_surge_effect_on_self_+%` |
| Charge Profusion | generates charges | a chance of one more, and of one of a random type (II), once for each gain; also for the charge of a mark, of a hit on a debuffed enemy and of Blood Rage (`GainSkillCharges`, `Game_POE2_SKILL_CHARGES`) |
| Perpetual Charge | consumes charges | each has a chance to stay and still counts |
| Culling Strike II | culls (rare and unique targets too) | 20 % increased culling threshold for 20 s |
| Charged Shots | is used the third time | that shot's share gained as lightning (I 30 %, II 60 %), I gives its whole mana cost back (`support_charged_shots_recover_%_mana_cost_on_use` 100 stands in I alone); ours: one use is one shot |
| Mysticism | (persistent) on full energy shield, and 250 ms after | 15 % more spell damage (KeywordPopups; II 20), the spells' mana cost is paid by the energy shield |
| Overamplification | shocks | the same shock on the player; ours: the same magnitude and time |

Inferred: the mana counted for Arcane Surge starts at nothing after it was given, what was spent beyond the threshold included;
a second buff of the same kind takes the place of the first, also when the first gives more.

## Supports of what a hit puts on a monster (stun, armour break, Withered, slows)

`InstanceSessionPoe2.SupportHits.cs`; each proved in a fight against the same fight without it (`SupportHitsPoe2Tests`). None seen in the client yet.

| Support | What the server does | Source |
|---|---|---|
| Brink, Overpowering Fury (its stun part), Stun I and II, Relentless Stun | the "more Stun buildup" multiplies the hit's stun damage, for the bar and for the light stun's chance | client 0x1427e23f0 multiplies the support's stat (0x1427e2942) into the hit's stun multiplier |
| Brink | its hits leave the bar just under full; another hit stuns. The light stun stays possible: inferred from "cannot themselves Heavy Stun" | text of `cannot_cause_stun_but_allow_stun_buildup`; the client reads it at 0x14221a7ea among the reasons that stop a heavy stun |
| Retaliate I and II | the "more Attack Damage" holds for an action begun with something in the player's heavy stun bar; II's hits stun as dealing more by the bar's percentage at the hit | the client looks once, making the action (0x141d7f69c, Actor +0x4f8 above 0); texts |
| Practical Magic | 15 % more spell damage for 8 s from a heavy stun (`stunning_magic_buff`, MergeMode 3: one at a time) | the stats; `spell_damage_+%_final_from_stunning_magic` is a part of `combined_spell_all_damage_+%_final` |
| Compound Fracture | a hit on an enemy already heavily stunned aggravates every bleeding on it: it deals as if the enemy moved, to its end. A later bleeding is not aggravated and stands beside it; only the stronger deals damage. The bleeding of that same hit is a later one (inferred) | KeywordPopups Aggravate |
| Stunforged | an enemy a supported strike stuns heavily grants 1 Forged in Flame (rare 2, unique 3), and again to each strike that hits it while that stun lasts, once per strike and 0.5 s. A slam spends one for 25 % of its damage as extra fire; at most 10, kept until spent (no duration in the data: inferred). The Molten Forge's own stacks are not built | KeywordPopups ForgedInFlame; the client marks a slam's action when it has a stack (0x141d7ed9b) |
| Punch Through | a supported melee attack that knocks back puts Easy Target on the enemy: the next projectile attack hit deals 15 % more to it (added to a shock's and Intimidate's increase) and takes it. No duration in texts or data: it waits for that hit (inferred) | KeywordPopups EasyTargetDebuff, buff `attack_projectile_weakness` |
| Bone Shrapnel | not built: the explosion (TriggeredBoneShrapnelPlayer, radius 20) deals damage "based off of the maximum Life" of the slain, and the share is not in the client: no row, no text, and no code that loads its two stats (searched in 1.0.1). It needs a measurement on the official server: a pinned enemy of known life slain beside a second one | GrantedEffects 1346, its stat set has no damage stat |
| Vanguard | Guard on a stun, more on a heavy one; the player's part per 10 strength is in the same sum | client 0x1427784c0; its buff's list holds the amount (0x14245c460), empty it ended the client; withheld until the lab has tried it (`Game_POE2_UNTRIED=guard_flask_damage_absorption`) |
| Steadfast | more stun (and with II ailment) threshold while the supported skill is held | text |
| Withering Touch | chance = 175 % × chaos damage / ailment threshold (the text shows 100 / 175); above 100 % one for each whole 100 and the rest as a chance | `one_hundred_divide_by_value` in gem_stat_descriptions.csd; "Surpassing" in KeywordPopups |
| Corrosion | each point of poison damage breaks 0.3 armour, by the rules of every break (3 times on normal, 2 times on magic monsters) | text; KeywordPopups ArmourBreak |
| Open Wound | 15 % more physical damage from hits, minions and the bleeding itself while the supported skill's bleeding lasts; added to the 25 % of a fully broken armour | text ("from all sources") |
| Intense Agony | 50 % more for a debuff put on a full-life monster; a hit's own debuff counts by the life before that hit (inferred) | text |
| Slow Potency | chill, Maim, Hinder and the slow of a curse are 15 % stronger, with the player's own slow magnitude; a chill stays under 50 % | client table: `virtual_chill_effect_+%` takes `debuff_slow_magnitude_+%` |
| Heightened Accuracy | 50 % more accuracy in the server's roll and in the skill's record; II always hits a full-life monster | client table: `virtual_accuracy_rating_+%_final` |
| Open Wound II | `base_bleed_duration_+%` of a gem was read for passives only | |

## Supports that ask for a state of the player or of the use

`InstanceSessionPoe2.SupportState.cs`: conditions with a count (`HitConditionsPoe2.Times`), for hits (`HitConditionsOn(i, m, skillId)`)
and for damage over time (`StateConditions`). Each proved in a fight (`SupportStatePoe2Tests`). None seen in the client yet.

| Support | What the server does | Source |
|---|---|---|
| Burgeon | more per whole second of the channel, running or just ended, up to `support_channelling_damage_cap` | client 0x1426b9a40: the larger of `channelling_seconds` and `was_channelled_for_seconds`, whole numbers |
| Charge Inhibitor | more with at least one charge of any type; the skill consumes none, also where its use, its shots or its shout take them (`Game_POE2_CHARGES_KEPT`) | client 0x1426b88e9 |
| Infusion, Fire, Cold and Lightning Inhibitor | more while an infusion (of any kind; of the element) is held; the skill consumes none | the stats' texts |
| Arakaali's Lust | more with hits for each Poison on the enemy, up to its most | the stats' text |
| Window of Opportunity I, II; Perfected Endurance | more damage, and a chance of an Endurance Charge on hit, for a use let go with Perfect Timing | the stats' texts |
| Rageforged I and II | more for a use that spends its Rage, II sometimes without spending it; nothing without enough Rage | the stats' texts |
| Combo Finisher, Culmination, Vruun's Inevitability, Ailith's Chimes | the supported skill gathers Combo from hits of other strikes; a use expends it all for more damage, area or Power Charges; Combo Finisher refuses a use without enough; Mantra of Destruction expends its own the same way (`Game_POE2_MANTRA_COMBO`) | the stats' texts; the client is shown no count (no tracker buff in BuffDefinitions but the bell's) |
| Bloodthirst | Rage for a hit on a Bleeding enemy; at most each half second like all Rage from hits: inferred | the stat's text |
| Double Barrel I to III, Streamlined Rounds; Ammo Conservation | bolts of a load, added before the player's increase (that order is inferred); a chance to keep the bolt | the stats' texts |
| Stoicism | more per whole second since the last dodge roll or Travel skill (at first since the session's start: inferred), up to 20 % | text "up to 20%"; the stat is named `..._up_to_30%`. The two disagree and the client's own limit was not found, so the text's is used |
| Rising Tempest | more per element (fire, cold, lightning) among the skills used in 8 s; the use itself counts (inferred) | client 0x1426cd7e0 |
| Fresh Clip, Rapid Clip | more per bolt that skill reloaded in the last 8 or 4 s, counted from the end of the reload (inferred) | text; buffs ActionRecentlyCounterBuff, support_fresh_clip |
| Profanity, Pervasive Profanity | a use consumes up to 1 or 3 corpses within 5 m, the nearest first (inferred); a channel consumes once (inferred) | text; client 0x1426d5672 |
| Shifting Rapid Casting | 10 % increased cast speed per different spell cast in the last 8 s, the casts before this one (inferred); the record's `combined_cast_speed_+%` follows the count, which the client times the cast by | text |
| Find Weakness | 5 Critical Weakness on a hit against a full-life monster: 1 % critical chance each, added after the increases, at most 10, 8 s each | text; KeywordPopups CriticalWeakness |

Charges that a support asks for (`ConsumeSupportCharges`) are taken with the cost of every use, an attack's as well as a
spell's or a curse's, never by loading a crossbow or by a channel that goes on; the client's action takes them itself at its
start (0x141d81460), so the skill's record carries the five stats (`SupportChargeStats100`). Ferocity's speed and Potential's
critical chance need the charge.

A shot at the ground (Electrocuting Arrow, grenades) comes down once per projectile, at the points of the
client's fan; before, more projectiles changed nothing but the damage. An arrow lands where it is aimed, up to the
150 cells the client flies any (`0x141b1ba30`; it was a guessed 60, about 6.5 metres); a grenade still has the guessed 60. Living Lightning comes with spells' lightning hits too
(its text says "Skills which Hit").

A nova (`virtual_projectiles_nova`, stat 0x4e91; action method 0x141d08996 to 0x141d13b10) gives each of its n projectiles
1/n of a full turn, the first along the aim, 150 cells away like a fan. Nova Projectiles and Burst Nova do this to attacks and
spells (the record says `virtual_projectiles_nova`). Not built: Burst Nova's cooldown (its text names one, supports.json has no value). Wildshards rolls once per cast with the
action's sequence and the player's id (`0x141d17a60`): 8 projectiles more and the whole volley all round (`0x141cf3390`, `0x141d0b1b0`).

Infinite Incantation counts actual echoes for four seconds and caps the speed increase at 30%. Side cascades
and rapid-fire repeats do not count. Mystic Avalanche creates two side cascades on the last eligible echo.
Now and Again has a separate chance for one extra release on repeatable self-cast spells with a repeat zone.
The server uses the attack repeat seed for this roll. The exact client seed remains unconfirmed.
A manually cast, repeatable curse uses the same staff and seal rules when its animation has a repeat zone.
A dodge cancels any unreleased contacts. Copies of a released curse retain their own delays. Marks do not spend staff charges.

Seals (`InstanceSessionPoe2.Seals.cs`; Unleash, Expand, Salvo, Freezing Salvo's own): a sealed skill gains one per interval
up to its most; the interval is the skill's own plus the support's percent of the base cast time, over the seal gain frequency
(0x1427ca350). The next use breaks them all (0x141d81b90; the client takes the count from the player's buff `skill_seals` with
the skill's id). Unleash repeats the spell for each, in the clip's slow zone, for half the damage; a clip without the zone
repeats nothing and logs a gap. Expand adds 30 % area, Salvo one projectile. Inferred: the gain starts anew when they break, and a
skill of the type HasSeals is sealed though its data lacks `base_skill_is_sealed_skill`. Salvo's projectiles go in random directions, each
by its own TinyMT angle in [0, 6.28318] (`0x141d09a4e`, `Poe2Projectiles.RandomDirection`); `random_projectile_direction` is in the record.

Freezing Salvo takes additional projectiles as repeats (`modifiers_to_number_of_projectiles_instead_apply_to_repeats`): one
arrow a repeat. The client's action adds them twice (0x141d82f60), its tooltip once (0x1427ca0e0); the server does as the action.
Each of its repeats also strikes a different Ice Fragment near the aim (`SeekFragment`). Inferred: near is its secondary radius
(30), which nothing else of the skill uses; the server's only Ice Fragments are Escape Shot's.

The speed of a player's projectiles takes the increases (0x142716200) times the finals (0x1427167d0) of the supports and the
player (`ProjectileSpeedFactor`); the client reads only the result from the record, `projectile_speed_+%` (0x56a), or
`arrow_speed_+%` (0x124) for arrows. Before, no projectile of the player was faster or slower. A support's penetration
(`base_penetrate_elemental_resistances_%`) counts with the player's (1.0's virtual sum, 0x142748390), only for its skill's hits.
The supports Freeze and Electrocute reach the bars, Abiding Hex the curse's duration when its use took a power charge.
A spell's critical chance takes Potential's charge as a factor and Critical Weakness on the monster as an addition, as an attack's.

A conditional "more" of one damage type now changes only that type's part of an attack's hit; before, attacks took all of
them as physical.

## Which supports a socket takes, and what they do to the level

`InstanceSessionPoe2.SupportRules.cs` (switch `Game_POE2_SUPPORT_RULES`, on), `SupportsPoe2.CanSupport`; tests `SupportRulesPoe2Tests`.

- The excluded and allowed expressions see the skill's types with those the other supports add, not the ones the support adds itself
  (`0x142b634f0`): Blade Eruption excludes what it adds. Of the client's 7500 recommended pairs 7 stay refused (named in the test).
- `SupportWeaponRestrictions`: the skill must be one that the weapons named there can use (Wind Blades, Sharpened Blades, Stomping Ground).
- 5 points of its attribute for each support of that attribute (`0x14290c070`); a lineage support once per character and
  `lineage_support_gem_limit_+` more; Kalguuran supports by `KalguuranSupportGemLimitPerLevel`; one support of a family per skill (`0x140536080`).
- Dialla's Desire and Uhtred's supports add levels to the skill, a meta gem's too; the quality Dialla's Desire adds counts in the hits of an attack
  as well (`WithSupportQuality`). Not known: what a support in its socket does once the
  attribute falls. Not built: a higher tier taking the place of a lower one in its socket.

## Supports that trigger a skill, arm the player or act round something that stands

None seen in the client yet. Each file's head names what is inferred.

| File (`InstanceSessionPoe2.`) | Supports | Tests |
| --- | --- | --- |
| `SupportTriggers.cs` | Armour Implosion, Volcanic Eruption, Haemocrystals, Impaling Blade, Blade Eruption, Frozen Spite, Infernal Empowerment, Glorious Carnage, Bursting Plague, Static Shocks, Gouge, Frost Nexus | `SupportTriggersPoe2Tests` |
| `SupportHexes.cs`, `SupportCrystals.cs`, `Caltrops.cs` | Decaying Hex, Hex Bloom, Burning Inscription, Charged Mark, Crystalline Shards, Splintering Ice, Creeping Chill, Verglas, Caltrops, Battershout, Mana Flare | `SupportTriggers2Poe2Tests` |
| `SupportCharges.cs` | Charged Sparks, Polar Sparks, Lunar Bombardment, Barbs, Quill Burst, Subjugation | `SupportArmedUsesPoe2Tests` |
| `SupportFields.cs` | Deadly Resolve, Font of Blood / Mana / Anger, Galvanising Blades, Quench, Grounding Rod, Ancestral Advantage, Catalysing Elements | `SupportFieldsPoe2Tests` |
| `WindBlades.cs` | Wind Blades, Dismember, Sharpened Blades | `WindBladesPoe2Tests` |
| `FanTheFlames.cs` | Fan The Flames I and II | `WindSupportsPoe2Tests` |

- Deadly Resolve's damage: the armour divided by `dangerous_resolve_attack_damage_+1%_final_per_X_armour` in whole numbers, 0 to 200 % more
  (`0x1426c4b30`).
- Wind Blades (KeywordPopups row 754): 20 % of the physical hit before mitigation, 10 at most, one every 130 ms from 2 s after the last; a target they
  kill is Dismembered (row 1071), its corpse gone.
- Fan The Flames (client class `0x14384cae8`, `triggered_fan_the_flames.geal`): a hit on an ignited enemy sets off a cone of 60 degrees in all, its
  point at the target, away from the player (`0x141fbf0b0`). It starts after 0.1 s x the squared distance to the player over 40 cells squared, 0.1 s
  at most, and a wave crosses it in 0.15 s; the target is hit too (`0x141fbf660` leaves out nobody). II passes the ignite of every enemy it
  hits on to the others it hits. *Inferred*: the ignite is passed on as every spread one (`PassIgnite`).
- Catalysing Elements acts where a ground boosts a whirlwind of the spear skills; the other skills with `InteractsWithElementalGround` are not
  boosted by a ground on the server.
- Blood-Soaked and Sand-Ingrained (Blood Reave, Sand and Death) are taken by the skills with `ConsumesCoating`: see "Coatings" below.

## Supports of a skill's cost and cooldown

The order is the 1.0 client's (27491293), measured on its own calculators under `calc_emu.py`:

- `total_base_mana_cost` (`0x1427cf400`): (base + `mana_cost_+`, Archmage's part) × the supports' cost multipliers, cut to a
  whole number. `intermediate_mana_cost` (`0x1427d1690`) adds the cost finals' share of that, cut as well, then the player's own
  factor over (1 + `base_mana_cost_efficiency_+%`), rounded.
- Lifetap (`intermediate_life_cost`, `0x1427d2200`) and Derange (`es_cost`, `0x1427d2d00`) take that total before the finals:
  the general and their own increases first, then the cost final, each cut (400 random cases of a plain life cost under the emulator; the
  other order was off by one point at most), and not the mana cost's efficiency. Blood Magic is the whole of it (`scaled_skill_cost_life_instead_of_mana_%` 100), so neither
  Eldritch Battery's double nor the mana cost's efficiency counts, only `base_life_cost_efficiency_+%`. Sanguimancy's life is of the base mana without `mana_cost_+`. A skill is refused when any of
  its pools has too little.
- Extraction sacrifices its share of the current life at each use, never the last point. That it is of the current and not the
  maximum life is inferred from the stats' names (others say `maximum`).
- Second Wind doubles the uses after the added ones. Not done: Second Wind III's `restore_%_life_on_skill_use_per_1000_ms_cooldown`
  (whether the base or the shortened cooldown counts is not known). Mobility's and Compressed Duration's damage finals are 0 at
  every level.

## What a channel costs while it goes on

`CostTypes` "...PerMinute" (gems.json `perMinute`; `InstanceSessionPoe2.ChannelCost.cs`, tests `ChannelCostPoe2Tests`; env
`Game_POE2_CHANNEL_COST=0`: free, as before). Measured in the client's calculators:

- The base × the supports' multipliers, then the increases, the supports' cost final and the efficiencies as one divisor, to the
  nearest: mana `0x1427d1bc0`, life `0x1427d2750`, energy shield `0x1427d30b0`, Rage `0x1427d0590`, Runic Ward `0x1427d3c90`. A share
  paid in life (Blood Magic, Lifetap) leaves the mana's.
- With `attack_` / `cast_speed_modifiers_apply_to_over_time_cost` the mana, life and Rage follow the speed modifiers, not the gem's own
  attack speed. Energy shield and Ward do not.
- To start, the client asks for the use's own cost and what the shortest channel costs (`0x141c15530`, `0x1421efb10`): its
  `minimum_channel_time_ms` (`0x1427f8fc0`) is the base **plus** the share of the attack's or cast's time. Snipe's least was the base alone.
- The server takes whole points while the skill is held, and to the end of the shortest channel when it is let go sooner (inferred). A
  cost of the use itself (Volcano's 7 mana) is paid once, at the start. Nothing is taken after it is let go, in a stun or a freeze (they
  cut the channel; the button still held, a new one starts after them) or from the dead.
- The Reflection's channels cost the owner the same, by the stroke when it begins (ours: the data gives the rate alone); without it the
  copy ends its channel.

Open:

- What the official server does when the pool runs out. The client has no code that ends a channel for it: `0x141c1ecd0`, which looks
  like an end, pays the costs. Ours: the channel ends as if let go.
- Whether this counts as mana spent (Incinerate's fuel, "Mana spent recently"): not counted. The client's own event leaves channels out
  (`0x141d7fee6`).
- The costs of what is no channel (Mana Tempest, the Covenants, Soul Link) belong to those effects.

## Minions

`SupportMechanicsPoe2.Minions` (switch `Game_POE2_SUPPORT_MINIONS`, on): a minion summoned by a supported gem gets the
supports' `MinionLifeMore` in its object's life (the client's life bar too), `MinionDamageMore` on its hits and
`MinionDamageTakenMore` on the monsters' hits on it, beside the offerings' values.

A support that says nothing of minions joins a minion gem when it fits the types of the minions' own skills (ActiveSkills' minion types),
and then changes those skills (`InstanceSessionPoe2.MinionHitSupports.cs`): its damage "more", conversion and gains, attack or cast speed,
critical chance and bonus, area, and additional projectiles. "Area", "Attack", "Projectile" and so on are asked of what the minion does at
that moment; "you" in a condition is the minion. Additional projectiles fly as the client's fan (`Poe2Projectiles.Fan`); each strikes the first monster on its
way that no other of the volley struck, so more of them never hit one monster twice. They pierce, fork and chain by the budgets and in the
order of the player's (`ProjectileContinuationPoe2`). A Storm Mage's Arc is no projectile: it chains `number_of_chains` (2) times and as often
as Chain adds, each time to the nearest enemy within `arc_chain_distance` (35 units), as the player's Arc. Leech is the minion's own: a
share of its attacks' physical damage, over one second. Culling Strike and Life Drain work with its hits, for its own life. That the minion and not
the player gets the life is inferred from the texts (the supported skill's user), as is that a totem builds up stun and is Heavy Stunned as
the player's other allies. Open: Culling Strike II's higher threshold after a cull,
Ricochet and Gambleshot, and whether the client draws the Arc's chains (its record does not carry the count).

The rules below are the 1.0 client's (27491293), in `InstanceSessionPoe2.Minions.cs` and `.MinionSkills.cs`:

- **Life** (`0x14282aa00`): DefaultMonsterStats AllyLife × LifeMultiplier / 100, truncated, for a player's minion or totem.
  The client then moves part of it to energy shield (MonsterTypes EnergyShieldFromLife: Arsonist 10 %, the mages and
  the Cleric 15 %); the server does the same ("Allies" below).
- **Damage** (`0x1428297a0`): MinionDamage truncated, × DamageMultiplier / 100, ± DamageSpread. The monsters'
  `Game_POE2_MONSTER_DAMAGE` does not apply to them.
  A Skeletal Frost Mage's Frost Bolt and a Storm Mage's Arc are spells: the damage of their own stat set at the minion's level (as the Command
  skills', without DamageMultiplier) and their cast time of 1.25 s, not the row's hit and attack time.
- **The gem's stats for its minions** (`MinionGemStat`): the constant and the level's stats of its main set, its quality's among them: Unearth's
  walk speed; for a totem the `totem_*` ones: a Dark Effigy has up to 75 % elemental and 35 % chaos resistance. Not read by the
  client: `minion_aggro_radius_+%` (Unearth, 300 to 400 %), so its use is the server's: a minion looks for monsters as far as its variety's
  MaxAgroRange (60 the constructs, melee skeletons and zombies, 80 the shooting ones), more by that stat. Ours: 50 cells from the player it
  lets a monster go, or as far as it looks when the stat raises that.
- **Unearth's hit** (`0x141dad9f0`, `0x141dad550`, the sector `0x141db79e0`): one sector grows from the player to
  `active_skill_base_area_of_effect_radius` (60), `bone_cone_angle` (40) degrees wide in all, and takes each enemy once
  with the gem's spell damage. The server deals it at the raise. Its own raise cone (45 degrees to either side) is wider.
- **Reviving** (KeywordPopups row 189): one timer for all persistent minions. The first death starts it at 8 s, the n-th
  since then adds 8/n s, never more than 8 s in all; when it ends every dead one is back. `minion_resummon_speed_+%`
  shortens it, as it is when one dies. Reviving minions "rapidly heal" when they
  have taken no damage for 8 s. The server leaves this recovery (`RevivingRecovery`) off by default because its rate is unknown. No table that refers to
  buffs names `minion_fast_regen_buff` (BuffDefinitions 2358, `life_regeneration_rate_per_minute_%`) or `passive_minion_healing` (2336),
  and the client's program has neither name.
- **A gem changed during play** (`GemChanged`, `RenewMinions` in `InstanceSessionPoe2.Buffs.cs`): a minion is what its gem was when it was
  summoned. A new level, quality or support makes the living ones go and as many rise again at the next check, after the skill's new
  cost was weighed; the dead ones come back changed. Inferred: that the official game replaces them, and at once; neither the client nor
  a source says whether it changes them in place. With fewer minions wanted, those not risen yet go first, then the dead, the living last
  (ours). A minion skill whose type the data lacks stays off or is refused, without Spirit or mana. Living Lightning's type is made at
  the first hit, at the player's level then and with the bolt of its gem's level (`MinionGemChangesPoe2Tests`).
  The same holds for a slot whose skill stays and whose supports, level or quality differ (`MinionSupportScenesPoe2Tests`).
- **Supports that depend on the fight** (`InstanceSessionPoe2.MinionSupports.cs`): Muster counts the varieties of living
  reviving minions whose gem has the type `CreatesUndeadMinion`; Crazed Minions act for 4 s after a revival, not after the first
  summoning; Deathmarch heals the player's minions within `minion_on_death_heal_radius` and removes their ailments;
  Essence Harvest recoups over 8 s; Hulking Minions are Gigantic: 20 % more life and damage, and the client draws them 20 % larger
  (`actor_scale_+%`, as a rare monster's; the server's body keeps its size). Minion Instability's explosion has the radius of the
  first game's keystone, 2.2 metres (inferred: no number for it in the client's data).
  Elemental Army and Infernal Legion II give resistances against monsters' hits, capped at 75 %. The mages' own resistances
  (MonsterTypes rows 17 to 19) are not on the server.
- **What a minion's hit is** (`InstanceSessionPoe2.MinionHits.cs`): the damage types of its own skill, converted and with the gains
  of its supports and the player's stats, then each type against the monster's own defence, and the ailments of what lands. Its
  attack and spell times go to the client with its skill records (`main_hand_total_base_attack_duration_ms`,
  `virtual_base_spell_cast_time_ms`), without which the client writes "missing attack duration".
- **Commands** (`.MinionCommands.cs`): the second skill of a skeleton gem (type `CommandsMinions`). It costs mana, and of the minions
  that are ready the one nearest the aim obeys (ours).
- **Ailments on a minion** (`.MinionAilments.cs`): chill, freeze, shock, ignite, poison and bleeding from monsters' hits, by the rules of
  the player's but with the monsters' thresholds and times. Inferred: GameConstants has rows of their own for the player only. A totem takes them too (TotemBase.ot makes it immune to curses only, and a stat lets melee totems draw the allies'
  elemental ailments to themselves). A hit light-stuns a minion for 0.5 s (`stun_base_duration_override_ms`), never heavily. A totem too, unless "Totems
  cannot be Stunned" (inferred: its object file names no immunity to it).
- **Offerings** (`.OfferingSpikes.cs`): the spike is a minion that monsters can kill; its offering ends with it. The cast's contact takes the
  skeleton, which stays impaled until the spike goes: the client puts it in its stance `Offered` and draws the impaling only for a detached
  action (0x1fb, BoneOffering's `0x14173b450`: the skeleton, a byte 1, the spike); 0x30e with a byte 0 ends it, then life 0 lets it fall. Not
  sent, as when it comes is not known: 0x30e's byte 2, a beam to the skeleton. The Reviving timer still starts at the impaling (ours).
- **A command's mark**: 0x30e to the player's command action (CommandMinion's `0x141775ee0`) with the entry in the deployed list and the skill
  of the minion that obeys. Reavers, Brutes, the Djinn and the Squire have `command_skill_no_command_marker`: no mark is drawn.
- **Event data of an action** (table slots 0x498 for 0x1fb, 0x500 for 0x30e), read and not sent: Living Bomb bursts by its own timer, before that only for 0x30e (`0x1416cfc50`); Detonate Dead's place
  (`0x141df0e00`), a Sacrifice's flag (`0x141693140`), Spectre's corpse (`0x1416db480`).
- **Soulrend** (`.Soulrend.cs`): a use fires three projectiles one after another. The client counts them from the skill's record alone:
  `skill_innate_number_of_rapid_fire_repeats` (0x463d, a virtual of `active_skill_base_number_of_rapid_fire_repeats`; `0x141d83054`), so the
  record has it; without it the client fires one. All three can hit the same enemy, one after another: only projectiles fired *at the same
  time* share their hits (KeywordPopups Projectile), a Repeat fires again (Repeat). Their debuffs do not add up (Debuff). **How they seek** (on by default since the client was seen doing it, 2026-12-27; with `Game_POE2_SOULREND_SEEKS=0`
  off, both sides fly straight). The first cast makes a
  detached action of its own (4702, clone 0xff, that cast's sequence; `0x141f42070`) which later casts join. 0x30e to it (`0x141767ef0`) has a
  u16 count, then for each cast its sequence (u16) and a count byte, then for each of its projectiles the clone index and a direction (a byte,
  255 for the full turn; `0x141f4248c`). Every 0.1 s the client turns the projectile towards it by at most 20 degrees (`0x141f426af`), and takes a
  new direction every 0.2 s. It passes over a projectile it has not made yet, so the first direction goes out 0.05 s after the release (ours: on
  2026-12-27 one cast of three bent, the one whose directions came latest; inferred; with the delay all three casts of the next film bent). The event reader looks in the shared action list, so the server names each projectile's own action (its sequence,
  clone 2 + its index) and need not follow the detached one, which nothing in the skill's code ends. No stat of any seeking projectile has a
  search range: 30 cells is ours, the smallest related value (`blazing_cluster_subsequent_targeting_radius`), and so is that a wall between
  hides an enemy.
- **Profane Ritual's wisps**: buff `ritual_of_power_damage` on the corpse draws `chaosWisps.pet` there. Its class reads three values
  without a length check (`0x141b00510`): the rune's cell x and y and its ground height (−z / 7.8125), from the generated level's
  `CellHeights` (`GroundHeights`); in an area without them the buff is kept back. The rune is the action's own (`0x14171f580`).
- **Buffs that show a Witch gem's effect** (inferred from the rows' names, texts and pictures; the client names no gem in them): Essence
  Drain's debuff is `siphon_damage` (goes along with Contagion), Bone Offering's shield `bone_offering_hit_absorption` (bone_armour.epk; it
  goes with the hit it takes). Soul Extraction's row is taken to be the hidden `blight_degen`, which draws nothing.
- **Bind Spectre** (`.BindSpectre.cs`): the corpse's monster is kept in the gem as a tamed beast's is, also when the character is saved.
  The bound minion uses recorded melee, projectile, area, mortar and selected curse or damage-over-time skills.
  It checks range and sight, rotates eligible actions and respects cooldowns. This is local behaviour.
  Trigger-only actions, unverified animations, movement chains and monster summons still have gaps.
  A row with a binding ID alone is insufficient evidence for a usable skill.
- **Tamed auras**. Recorded beast auras can affect physical damage, resistances, energy shield and speed.
  The strongest source of the same effect wins. Enemy debuffs use the bearer's position.
- **Following**. A persistent walker that stays blocked outside its leash for two seconds may move to a clear cell
  near the owner. A successful step clears the timer. Temporary summons and totems keep their normal positions.
- **Defiler** (`.Defiler.cs`, buff `bones_buff`): at most 10, each 10 % more physical spell damage; Crypt Keeper, Bone Armour, Bone Spike.
- **Archon of Undeath** (`.Archon.cs`, `.MinionHits.cs`): 25 % more damage of undead minions, their Commands twice as often, twice as many
  temporary minions, and every fallen undead one is back when it is gained. Lord of the Squall gives revived casters Elemental Archon.
- **Puppet Master** (`.PuppetMaster.cs`): each stack has its own time; at most 5.
- **Killed or dead**: a minion is killed only at 0 life, also by its owner (KeywordPopups); one whose time ends is not.
- **A corpse with Contagion**: a minion raised from it spreads Contagion with its hits, and Detonate Dead's explosion within
  `spread_contagion_base_radius_when_using_corpse` (26). It counts as spread once more (ours).
- **Larger corpses** (`0x14173b340`, the action's slot +0x8e8): Unearth makes one construct of a corpse, two from a pushiness
  (MonsterVarieties, `0x1420faff0`) of 50 and three from 80, up to `number_of_skeletal_constructs_allowed` in one use.
- **Raise Husk** (`.RaiseHusk.cs`), the skill of the unique wand Grasp of Undeath, level 7 (its item text, poe2db.tw; the tables link mod and
  skill without a level): a spell that kills a minion with the wand's own life cost raises a Husk for 20 seconds, at most 10. It loses 6 %
  of its maximum life in the first second and half as much more each second. Killed, it leaves a cloud (20 units, growing 20 % a second to
  80 %, 4 seconds) that poisons as though Hitting with 10 % of its maximum life as Chaos; a Detonator burns it. Inferred: it rises where the
  minion fell. Its cloud, and the Sniper's, goes to the client as a ground effect of the kind `PoisonCloud` (GroundEffectTypes 43,
  `toxic_cloud.ao`) with its radius, time and growth. Inferred: art variation 0, which no stat names. Not seen in the client yet.
- **Last Gasp**. A delayed killing blow grants on-death effects once at the end of the delay.
  Dismissal and an earlier expiry grant none. A hit fully blocked by Bone Offering does not interrupt rapid recovery.
- **Recovery**. To enable rapid recovery after eight seconds without damage, set `Game_POE2_REVIVING_HEAL_PERCENT` to
  a positive number up to 100. A value of `5.5` restores 5.5% of maximum life per second. Missing, zero, invalid and
  out-of-range values leave rapid recovery off.
  Local rule for Skeletal Reavers: rapid recovery pauses during Enrage to preserve its escalating life cost.
  Ordinary regeneration, recoup and leech still work.
- **Offerings**. An offering without a skeleton has no effect here. The original behaviour is uncertain.
- **Deatheater** (`.Deatheater.cs`): the corpses nearest the player go first (ours). Stealth's EnterStealth has to call `DeatheaterOnStealth`; the
  support stays open in the coverage until it does.
- **A type may be registered during play**: the client's handler of the monster types (`0x14250b0eb`) appends to its list.
- **A spear's throw**: every spear base has the display implicit `SpearImplicitDisplaySpearThrow1` (Mods HASH16 52433),
  which gives the default gem `SkillGemPlayerDefaultSpearThrow` (effect `SpearThrowPlayer`, `gems.json`): a projectile
  attack beside the stab, as wire skill 261. The server gives it at level 1 (no table found that raises it) and does not
  put it on a key: which key the official server uses is not known. Not checked with the real client yet. Raise Shield and
  Parry come from the same kind of implicit. Parry blocks and strikes back ("Parried, Blind, Daze" below), a raised shield
  blocks ("Active block" there).
- **A weapon's minions**: a sceptre's granted Skeletal Warriors (ItemInherentSkills row 33) are the gem's at the granted
  level, two of them without Spirit. Only the persistent minions of `Poe2SkillKinds`.
- **Shockwave Totem** (`Kind.Totem`): MonsterVarieties row 1967 at the gem level's minion level, up at the placing's contact for
  `base_totem_duration` (12 s), one at a time. Its slam (ShockwaveTotemQuakePlayer) hits every enemy within 30 units for its
  level's BaseMultiplier of the main hand's damage (25 % at level 1) at half the weapon's speed (AttackSpeedMultiplier
  −50). It is placed at most 55 cells away (× `totem_placement_range_+%`; `0x141c2cbb0`, a ballista 20). It slams while an
  enemy is within `base_totem_range` (80 cells, `0x14276bb30`): the client gives the totem that range, and caps it at the
  skill's own distance only without the gem's `totem_targets_ignoring_action_distance` (`0x141c2b8d0`). That the totem
  attacks throughout that range is read from the names; its `.ais` is not in the bundles. Its creation names the player as
  its `owner` (base data, `MonsterObjectPoe2.Owner`): the client's Life component asks for the Life of the owner of an object with
  `parent_pays_for_me` every frame (`0x1421ea970`) and ended without one (live 2026-12-25). Not seen on the real client since.
  The jagged ground it breaks is not on the server.
- **Shockwave Totem's supports**: the slam's damage, speed and radius take the gem's supports and the player's skill stats as
  a gem attack does, in the scope of the slam's own types (Attack, Area, Melee, Slam), plus `totem_skill_attack_speed_+%`.
  Time (`0x14276b430`): `base_totem_duration` × (1 + `totem_duration_+%` + the skill effect duration's increases) × its
  "more". Placing time (`0x141c2c6f0`, `0x142803ae0`): 800 ms, whatever the gem's CastTime, over (1 + `summon_totem_cast_speed_+%` + skill speed) × the skill speed's
  "more", sent as `virtual_totem_placement_speed_+%`; attack speed does not count. Also `support_totem_life_+%_final`,
  `base_limit_+` and `number_of_totems_allowed_is_1`. Escalating Totems add their speed to
  the increases for each whole second the totem has stood, up to the cap. No minion damage support fits a totem gem. Not done: Hardy Totems' explosion, the per-totem effects (Greatwood), Mhacha's Guidance, the Fonts (Blood, Mana, Rage, Anger), and the passive tree's and items'
  `totem_damage_+%`, `totem_life_+%`, `totem_skill_area_of_effect_+%` and additional totems.
- **The totem notables** (`InstanceSessionPoe2.TotemNodes.cs`; numbers of the texts and KeywordPopups, the client reads the last one alone):
  any totem's hit makes Ravenous (life leeched from it doubled, the `ravenous` buff); every Rage adds stun build-up to totem hits; a totem that
  stood 4 s gives Onslaught to the allies within 4 metres, anew each second for 4 s (inferred); a totem's action speed is not chilled below its
  base; a melee totem can be Overgrown by what overgrows a standing plant (inferred; `0x1427df9b0`, `0x1427df970`): its slam has 25 % chance
  of one more Aftershock, its ancestors' strikes splash and their fissures branch once more. An ancestor's Earthshatter and Volcanic Fissure
  make their fissures from where it strikes. Buff `overgrown_totem_visual` is unseen in the client.
- **Nodes of Necrotic Poison, and the stances' champions** (`InstanceSessionPoe2.NecroticNodes.cs`): a hit counts the Necrotic Poisons on its target
  for Impale's magnitude and for Withered, a kill asks whether there is one. Entering the Blood or the Sand Stance gives its champion's buff,
  both together Master of the Arena.
- **Nodes with a condition** (`InstanceSessionPoe2.ConditionNodes.cs`). By the client's calculators: a quarterstaff skill's additional Power Charge is
  added to a number that is not 0, before that is doubled (`0x1427a0450`, `0x1420db7a5`); Fragment skills fire more when none was triggered for 4 s
  (`0x1427a2d59`) and their area grows per whole second of Detonation Time (`0x14274af8e`); Ice Fragments alone detonate twice (`0x14282b5f0`); Kaom's Blessing
  starts with the warcry (`0x141d95d67`); auras and banners stop at the player (`0x1428015d0`). By the texts: further consumptions of a freeze or a hazard's
  electrocution, lightning electrocuting on Shocked Ground, pin by physical spell criticals, no recharge for the cursed, trap uses per ailment on a kill.
  Inferred: an arrow's critical bonus grows evenly from the release to 7 metres; the second detonation comes half a second later, as a grenade's; the
  permanent fire damage taken counts whole seconds; "Ground Surfaces" are the kinds of the client's GroundEffectTypes.
- **Companions** (`InstanceSessionPoe2.Companions.cs`) are persistent minions: Spirit, Reviving and following are the same. With a monster
  of their own, and so on the server: Azmerian Wolf, Mist Raven, Wolf Pack, Cackling Companions, Werewolf Pack, Wild Protector. The
  variety is the one named as the skill or its MinionType. The Azmerian Wolf (component Preload) and
  the Rhoa (InteractionAction) come only with `Game_POE2_BOSSES=1`, whose switch lets monsters with these components be sent.
  variety is the one named as the skill or its MinionType. They only do their basic attack. The Rhoa (component
  InteractionAction) comes only with `Game_POE2_BOSSES=1`, whose switch lets monsters with it be sent; the Azmerian Wolf (Preload) needs no switch on 1.0.
  - *How many* (`0x1427b2d80`): 1; 2 with `can_have_2_companions` or Trusted Kinship; 100 with `can_have_unlimited_companions`. All
    texts say "of different types"; that the type is the monster is ours. The client counts (`0x1427b2b50`) all that are out, less each
    pack's size, plus the packs, and refuses by itself ("Cannot summon more companions"). So the server sends
    `number_of_active_companions` (0x5463) and the packs' sizes and numbers (not seen in the client yet). Wild Protector does not
    count (its text).
  - *Packs* reserve their Spirit once: Wolf Pack says 60 and has six wolves at level 20 (inferred: six times would be 360).
  - *Trusted Kinship's reservation* (`0x1427697b0`): 30 for companion skills, -20 for others, times Lord of the Wilds' (both: -60).
  - *The player's stats for them*: damage, attack speed and life join the minions' own sums (inferred from their texts); so do the
    resistances and movement speed. "While your Companion is in your Presence" is `number_of_own_companions_in_presence`.
  - *Damage of a hit taken by it before you*: from what the player would take, before every pool, by the nearest one that can be
    damaged, at most the life it has (order and choice are ours). The deflected share counts for a deflected hit only, Sacred Unity's for
    Wild Protector only.
  - *Rage* (`companions_in_presence_gain_x_rage_on_hit`): by the player's rules, 1 % more damage each, at most 30, one hit in half a second, lost
    from 4 seconds after the last gain. *Gigantic* (`companions_are_gigantic`): once with "Your Minions are Gigantic". The client is not told of the Rage.
  - *Emergency Aid*: when a companion comes from above to 35 % of its life or below, it drinks the first life flask with enough charges;
    the recovery is the companion's alone, and nothing of "when you use a flask" happens (ours, from the text).
  - *Flasks and leech for companions*: the same amount to each one; its leech goes on while the player's own ends at full life (ours).
  - *Extra damage* of chaos, cold or a random element meets the monster's resistance to that type. Dead companions are those that wait to
    revive, each skill once. "Minions Revive faster if all your Minions are Companions" is asked when one dies.
  - *Onslaught* of a companion: 20 % increased skill speed, 10 % movement speed (the buff's text, row 228), 4 seconds where the text names
    no time (as its siblings' do). While the player is an animal it has no buff to show. The player's own Onslaught is not on the server.
    *Poison*: the game's base share of the hit for its base duration.
  - *Tame Beast* (`InstanceSessionPoe2.TameBeast.cs`): a Rare monster of MonsterCategories Beast that dies in the wisps
    (`base_skill_effect_duration`, buff `capture_beast`, Hinder by `tame_beast_hinder_%`) turns the gem in its slot into "Companion: {0}"
    (`SkillGemSummonBeast`), with its level, quality and supports. The item names the beast by its MonsterVarieties HASH16 and has its
    modifiers in the `TamedMonster` component (the shared magic properties: write `0x142928500`, read `0x1429289a0`). The companion is the
    beast, or its SpectreOverrides variety, with the first four modifiers ("up to four"; which four is ours) and no life for its rarity.
    Spirit (`0x142b57210`): sqrt(ExperienceMultiplier / 100) in hundredths x 30 ten thousandths of the maximum, at most all of it, rounded
    up (`0x140330050`). Ours: any killer counts, and NotSpectre beasts are left out. Of the modifiers only plain stats act, not ailments,
    auras or grounds. Not built: the buffs `captured_beast_success` and `beast_companion`. Not seen in the client yet.
  - *The Natural Order*: Tame Beast takes Unique Beasts, one of them can be out, and it moves 30 % faster (its damage and skill speed stats
    are 0 on the node, but count). That one captured with the node keeps to the limit of one without it is ours. Open: "Possessed by
    random Azmeri Spirits" (`tamed_beasts_randomly_possessed_every_x_ms`, 20 seconds): KeywordPopups 491 to 499 say what each gives a player, none what it gives a beast.
  - *Their own skills* (`InstanceSessionPoe2.CompanionMoves.cs`): their varieties' rows in monster-skills.json, damage = their hit x (1 +
    BaseMultiplier / 10000). That also holds for the everyday attack: 2.5 times for the Azmerian Wolf, 3 times for the Mist Raven.
    | Companion | Skills | When it uses them (ours) | How the client moves it |
    |---|---|---|---|
    | Azmerian Wolf | everyday attack Maims; lunge (3.5 times, Bleeding, 3.5 s), dash (7 times, 7.5 s), howl (20 s): Primal Inspiration, 20 % of damage gained as Physical for 8 s, for the player and the allies within 120 units (ExecuteGEAL row 326, BuffTemplates row 634) | lunge, dash: ready, enemy within its reach + 30 / + 35 cells and in clear line; howl: ready, enemy within 120 units | dash 791 units, lunge 407, by the clip; the everyday attack not |
    | Mist Raven | 70 % of its damage is Chaos; Culls at the player's threshold, with a Frenzy Charge each (two by the gem's quality chance) | everyday attack in reach | 1266 x 0.7 units ahead, past its enemy; only walls stop it |
    | Wolf Pack | leap (7 s, radius 10) | ready, enemy 10 to 40 cells away in clear line | leap: Leap Slam |
    | Cackling Companions | 25 % to Maim; whoop on appearing and every 15 s: Hinder of 15 % for 4 s within 40 units (ExecuteGEAL row 311) | on appearing; later ready, enemy within 40 units | not at all |
    | Werewolf Pack | a second everyday attack (30 % Maim, 50 % Bleeding); on death a Cold explosion, radius 15 | either everyday attack, evenly | not at all |
    | Wild Protector | breaks Armour by 5 % of its physical damage; slam (5 s, radius 25, leeches half of its largest hit), roar (12 s): Intimidate for 8 s within 60 units, leap (8 s) with two hits that Maim | slam: ready, in reach; roar: ready, enemy within 60 units; leap: ready, 10 to 40 cells, clear line | leap: dash_to_target |
    | Rhoa Mount | everyday attack | in reach | not at all |
    The third column is ours throughout, as the AI files are not in the client; of several that are ready one is drawn, evenly. In the code
    all of it is `CompanionActs`, with `ReachCells` and `RadiusCells` from `Poe2CompanionMoves`. The last column is read from the clips and the
    actions' code (PORTING-POE2.md, "A clip that moves its actor"; `InstanceSessionPoe2.ClipMoves.cs`); not seen in the client yet.
    Tamed beasts use their strikes, slams and leaps the same way, and their projectiles, mortars, area attacks and spells
    (`InstanceSessionPoe2.BeastCasts.cs`) as the wild monster does: its clip's contacts, its volley, its shape, its delayed blast. A spell deals
    all of the monster spell damage of the beast's level. Ours: when (ready and in range, as for the wild monsters), and that one
    volley strikes an enemy once. Not built: grounds, curses, summons, enrages, a Soulrend's damage over time, dashes without a hit part.
    A hit whose skill has global_knockback pushes away from the companion by the client's rule (the bear's slam 6 cells; its leap's impacts
    three times that beside it, a tenth 25 cells away); the roar has the flag too but does not hit, so it pushes nobody (inferred). The client is sent all skill records of the variety; not seen in the client yet.
  - *Their Commands*: the gem's second skill, as the skeletons'. *Eternal Hunt* (15 s): seven spirits in 8 seconds at random points 20 to 30
    cells round the wolf (GeometryTrigger row 726), each a line 75 long and 16 wide, 10 times its hit, Maim. That a spirit runs at the enemy
    nearest to it, and that they end with the wolf, is ours. *Mirror Breaker* (12 s): 10 times its hit within 25 units of the aim; the raven is there then.
  - *Loyalty*: 10 % of the player's hits is taken from the nearest companion of the supported skill, after the stats' shares (order ours).
  - *The Mórrigan's Balance*: a companion's attack gets 60 % of a roll of the main hand weapon's damage (with the weapon's own modifiers)
    added before its increases. The client does not read the stat; that all of it counts as the hit's own type is ours.
  - *Manifest Weapon* (`InstanceSessionPoe2.ManifestWeapon.cs`): a copy of the melee weapon in the main hand, sent as what its monster holds; it is
    gone without one and new with another. 1 % increased damage per Strength (`0x142783050`) and attack speed per 3 Dexterity (`0x142783290`),
    whole points. It cannot be damaged. Its object type has `monster_gets_item_stats`, which the client never reads, so how the weapon's
    damage joins the monster's own is not known: it hits with the monster's own. Its additional attack by weapon type (`Poe2CompanionMoves`):
    two-hand mace, spear, quarterstaff, talisman, dagger; `AnimatedWeaponPlayer.act` has each animation only in that weapon's stance, so a one-hand
    mace has none. Damage, cooldown and shape are the data's, the contact's time and place the stance's timeline's (`Timelines/*.atl`); the
    sweep's shape is its clip's circle of 196 world units. When it uses them is in its AI file (`AnimatedWeaponPlayer.ais`), which the client
    does not have: as soon as one is ready and reaches (inferred, as the other companions), and the sweep hits once though its clip has two
    contacts (inferred). A sword's is instant (`GTManifestWeaponSwordEchoSwipe1H` / `2H`, every 6 s): after 1 s three clones on a ring of 28 to 30
    round the target, each swinging a rectangle of 54 by 8 at it at 1.3 s of its clip (`AnimatedWeaponPlayerCloneSwing1H.ao`, `2H.ao`, EffectDrivenEvent)
    with 20 % more damage, and rupturing a bleeding by 140 % of the physical damage. Where a clone stands and turns is `EffectDrivenSkill` rows
    175 and 176, read at `0x141eaa1d0` with the point numbers of the geometry skills. Each clone is a triggered action, sent as a boss's part is;
    the instant trigger itself draws nothing and is not sent. Not seen in the client yet.
  - *Rhoa Mount*: only what its text says of it unmounted: it fights beside the player with its beak and can be damaged. Riding (`is_mounted`,
    with a Bow or Spear) is built behind `Game_POE2_RHOA_RIDE` (`1`: mounting and dismounting; `arrive`: he also enters an area on its back),
    off until the client has been seen to take all of it: arriving on it, riding, shooting and being thrown off are seen, a click on it is not yet (PORTING-POE2.md, "riding a mount"). *Open:* that the server itself refuses the skills not allowed on its back (the client does),
    a speed of its own (no table has a value), Blink's dismount, `ToggleMountMinion`.
  - *The Squire* (`SquireCompanionPlayer`, monster `Companions/SquirePlayerSummoned`; `Poe2Squire`, `InstanceSessionPoe2.Squire.cs`), behind
    `Game_POE2_SQUIRE=1`, off until more of him has been seen in the real client (his object ended it with a buffer underflow until 2026-12-26: the longer
    Stats and Life of a type with weapon sets). Built: he is summoned, follows,
    dies and comes back, wears equipment, fights with it, uses what is socketed in his gem and obeys his three commands. Seen in the client
    (1.0.1, 2026-12-29): his basic attack with a mace, beside the player, also after his weapon was changed for a two-handed mace, a spear or nothing; the rest not yet.
    - His hands: the client starts none of his attacks whose weapon requirement his Actor's hand records do not meet, and says nothing of it: he
      stands still while the server's hits land. The records must be in his creation data, because the `0x324` right after it does not
      count for an object made in a stance, and his skills must name the record of weapon set I (source `0x40`), for his type has weapon sets
      (`0x1421efb50`: with source 0 the client takes the unarmed defaults). His stance it works out itself from what he wears.
    - Fighting (`InstanceSessionPoe2.SquireFights.cs`): his basic attack is his weapon's (time, range, critical chance, damage by type) or
      his fists' (606 ms, range 8, 5 %; 2 to 6 damage is inferred from his type's class of strength and dexterity). With
      `disable_default_attacker_monster_stats` the client leaves the monster's own damage out (`0x1428297a0`). His items' stats and the
      player's increases for minions and companions are one sum in the client's attack calculation. 20 % more damage for each different
      skill he used in the past 8 seconds is `number_of_different_skills_used_in_the_last_8_seconds` (`0x1426bdbbf`); that the skill in use
      counts is ours.
    - Two weapons: as the player's. A skill that says so hits with both, any other swings the hand the client times it with, by the parity of
      the action's sequence; the off hand has its own damage, time and critical chance. The attacks of a sequence of which only some strike
      with both (Perforate, Haemorrhage, Shadow Assault) swing in turn. A shield's armour adds to the shield skills that name it.
    - His choice is ours (his AI file is not in the client): of the socketed skills that are ready and reach an enemy the one he used
      longest ago, else his basic attack; a mark only on an enemy without it; a warcry only while none of his attacks is empowered, or none he has can use that up. His
      skills cost nothing (`no_cost` of his object type). He uses strikes, slams and leaps his weapon allows, five warcries and marks; the
      supports in his gem support them and not his basic attack.
    - Warcries (`InstanceSessionPoe2.SquireCries.cs`): Infernal, Seismic, Fortifying, Intimidate and Whispers of the Damned do for him what they
      do for the player; Guard is his, and the triggered Combust, Shield Wave and shockwave hit with his weapon. The client is sent their
      hits and no effect of their own. Which increases Seismic Cry's own damage takes is inferred. Fervent Cry has no Combust in its data,
      and Bolstered Bulwark is no `ShieldSkill`, so Fortifying Cry does not empower it.
    - Held (`InstanceSessionPoe2.SquireHolds.cs`): Perfect Strike, let go as soon as that is perfect, and Supercharged Slam, with its last stage
      (both choices ours), by the clips' events; the end goes out as the client's finish of a channel. The area of the perfect wave is ours.
    - Glory: Hammer of the Gods, with 20 Glory from the Power of the enemies he heavily stuns.
    - Open: the other channelled skills (Shield Charge, Cyclone, Blade Plunge, Raise Shield, Parry ...), Ancestral Cry, Sandblast and Liberator's
      Chariot (Glory of other sources), Tempest Bell (the one melee gem with Combo), and what needs charges: the one way he could
      gain some, Engage consuming Parried, is not built. No melee gem starts
      with a projectile; Charged Slash's and Falling Thunder's come only from a charged blade and from Power Charges. Of a skill with
      several parts he does the first.
    - Earthrend (`InstanceSessionPoe2.SquireBlades.cs`): his fissure and its Buried Blade by the player's rules, with his damage. The blade stands
      among the player's, so the player's Charged Slash charges it (web), and both share the player's limit (inferred). Its beams are his.
    - His warcries shatter the protrusions of the player's Karui Standard (web); the player's walls, pillars and hammer they leave alone.
    - Block: his shield's own chance with his items' increases, at most 50, by the player's rule. Nothing is sent for a blocked hit.
    - A skill gem goes into his socket by hand only when he meets its attributes, with what that gem itself gives him (inferred), and only
      melee attacks, warcries and marks. A gem already saved there stays.
    - The three Commands cannot be had in this client: their nodes (40226, 40002, 29718) are in PassiveSkills but not in
      `Metadata/PassiveSkillGraph.psg`, the tree itself, and no other source of the gems was found. They are built and tested with the nodes given.
    - Commands, each a gem of its own node: Rapid Reposition (`LeapSlamSquire`, he leaps to the aim), Bolstered Bulwark
      (`ShieldWallSquire`: it hits, the wall stays open, as the player's Shield Wall), Fervent Cry (`WarcrySquire`, 8 seconds cooldown:
      by the Power round him, one of his next attacks for every 6 up to 48, 25 % of damage gained as fire at level 1, 44 % at 20). Each
      node's 15 % command skill speed counts. He does the three only by command. When his hit lands is the player's clip (inferred).
    - The client: his Actor has the basic attack, the three and the socketed skills (ids from `0x102`), and his Inventories the six pieces; both are
      sent again when they change, at the component indexes of his own type.
    - Level: the player's less one (`mercenary_companion_level_equals_player_level_minus_1`), at least 1; a level gained makes him anew
      where he stands with the same share of life (ours). Spirit: none (GrantedEffectsPerLevel Reservation is 0 at all 40 levels).
    - Attributes: `additional_all_attributes` of his gem, 6 at level 1 and 120 at 20; each socketed gem adds 25 to every attribute it
      requires, 50 if it requires one. Sockets by the gem's own level (GrantedSkillSocketNumbers): 2, from 10 3, from 15 4, from 20 5.
    - Life: his type's at his level plus his items' flat life. `combined_life_+%_instead_applies_%_to_monster_difficulty_tankiness_+%`: the
      client leaves the increases out (`0x142644f50`) and adds them to his Toughness T (`0x1428278f0`), which multiplies the damage he takes
      by 100 / (100 + T), below 0 by (100 − T) / 100 (`0x142639ea0`). 80 % less damage taken and 30 % elemental resistances are his gem's.
    - Equipment: six inventories of one item, ids 84 to 89 (body, helmet, gloves, boots, weapon, off hand), saved with the character's other
      items and only when they hold one. Loading and saving do not depend on the switch. No bows, crossbows, wands, staves, sceptres,
      talismans, traps, quivers or foci. An item needs his level and attributes. While the node is not allocated the items stay saved and
      cannot be moved (ours). Their stats count for him alone (inferred).
    - **An older server** has no such inventories: it puts the items in the main inventory, and what finds no room stays in the save; a build
      from before that rule (the old `main`) loses what finds no room. Keep a copy of the save before going back to one.
    - The client's panel finds him by the object variable `mercenary` of the player; he has `mercenary_owner`. While he is there it reads
      his own object's Stats: life, the three attributes, resistances, armour, evasion and block. The minion entry of the skill's record
      (count, then stats lists; reader `0x142573e20`) counts only while he is switched off (`0x140f25390`; life is `life_unreserved` of the maximum).
    - An item goes on by hand only when the same Stats meet it: `virtual_strength_for_requirements` and the other two, and his level, which is
      `level` less one, or 0 without `mercenary_companion_level_equals_player_level_minus_1` (`0x140549ec0`, `0x14211bb20`). Seen live on
      2026-12-29 without them: all zeros in the panel and every item refused. With them: not seen yet.
  - Not built: riding the Rhoa, the mercenary, native Spirit Vessel sockets and actor, Demon
    Magus, Keeper of the Flame, Dead Ringer; Lunar Blessing,
    Strength of companions (`companions_gain_your_strength`: the +2 life for each is only told of the player).
  - Companions with the player's Strength (`companions_gain_your_strength`): it gives 2 life a point, as Path of Building has it; the client only sums it.
- **Totems with socketed skills** (`InstanceSessionPoe2.MetaTotems.cs`; varieties by SkillTotemVariations, the socketed skills' rules by the
  hidden support's constants, `Gem.MetaStats`). The player pays each use (`parent_pays_for_me`) and the hits take the player's stats.
  Spell Totem: 3 Power or Endurance Charges; 20 % more damage per Power, 20 % more life and duration per Endurance Charge; spells of the
  type Totemable without a cooldown at 25 % less cast speed, within 80 cells for 8 s. Mortar Cannon is a ballista (fix/skills-mercenary). Ancestral Warrior Totem: 3 Endurance Charges; the mace skill once every 150 % of its attack time (idle for half of it after each, `0x141c6060d`) within 60 cells for 8 s,
  ten totems at most. The totem limit is shared between the types (KeywordPopups Totem), for all but the last. Inferred: the nearest
  enemy in sight, several skills in turn, Power before Endurance Charges. Not built: Earthquake's aftershock there, a conjured warrior as an object of its own. Not seen in the real client.
  The client fades the Ancestral Warrior Totem's look in only when `0x1fb` names the totem's object and its row of SkillTotemVariations
  (action `0x6feb`, reader `0x141780e00`); it is sent right after the totem. Boneshatter's shockwave is drawn the same way (action `0xb52`,
  reader `0x141c9a9a0`: place, enemy, one number nothing in the class reads). "Spells Cast by Totems have increased Cast Speed" and the like of
  attacks join the skill's own increases in one sum (`skill_used_by_totem` in the client's `intermediary_combined_cast_speed_+%`); the Effigies' too. Fissures need no message: the client lays their course itself
  at the contact (`0x141fe7230`, `0x141edab90`), and the points of `0x30e` would only be appended to it.
  Withheld until the lab has seen them, each opened by its name in `Game_POE2_UNTRIED` (InstanceSessionPoe2.Untried.cs): these two
  (`boneshatter_shockwave`, `ancestral_totem_look`), Slicing Winds' wave
  (`slicing_winds_wave`; Charged Staff's, sent the same way, was seen), the pool of Darkness (`darkness_pool`), the
  hits Sorcery Ward takes (`sorcery_ward_impact`) and Future-Past's copy of the player (`future_past_clone`). The server deals and counts the same without them.
- **Align Fate** (`InstanceSessionPoe2.AlignFate.cs`): every 12 s (level 1) to 9.15 s (20), 25 % more often for each valid spell (damaging, no cooldown,
  not channelled, no buff), a visage casts one of the player's spells; the player's next cast of that spell before the next visage deals 30 % more.
  Inferred: the choice is random, the visage costs no mana and takes the nearest enemy. Not built: the visage and its buffs in the client.
- **Future-Past** (`InstanceSessionPoe2.FuturePast.cs`), granted at level 11 by the amulet Hinekora's Will (ForesightUnique__1): Hindsight for 30 s,
  then Foresight until a monster's hit finds the player rolling, then Sight Beyond Sight for 8 s (level 1) to 9.9 s (20): life is full before that
  hit takes anything, and nothing kills. Buffs `foresight_downtime`, `foresight_ready`, `foresight_immortality`. Inferred: Hindsight begins anew
  after it, what would kill leaves one life, a blocked hit counts. The server lets a roll avoid no hit by itself, so Foresight's
  `base_dodge_roll_cannot_avoid_damage` changes nothing. The client's action Foresight (60240) can show a copy of the player for 2 s
  (`0x1fb`, then `0x30e` with a raw 0, `0x14172bc00`; a 1 ends it); when it does is inferred (with Sight Beyond Sight).
- **Sorcery Ward's impact**: action Aegis (57439), `0x1fb` without data, then `0x30e` (`0x14174c3f0`): u8 1, u8 which effect of its AegisVariations row
  (physical, cold, fire, lightning, chaos), f32 the angle, to which the client adds pi; a u8 0 alone ends it. Inferred: the effect is that of the
  greatest part of the hit, the angle the hit's way.
- **Pounce** (`InstanceSessionPoe2.PredatorsMark.cs`): the highest-rarity enemy hit gets Predator's Mark, or the mark in Pounce's
  socket instead. The marked takes 3 % increased damage for each of its enemies (the player and her minions) within 6 metres, up to 45 %
  (`0x142783ce7`: `damage_taken_+%_per_nearby_enemy_from_wolf_mark` times `number_of_nearby_enemies`, capped). When it dies the mark calls
  a wolf, two for a unique one, up to `number_of_wolves_allowed`; they stay until they die. Each use makes the wolves' leap ready.
  Inferred: laid `wolf_pounce_mark_shockwave_delay_ms` after the landing, the wolf rises where the marked died and is Wolf Pack's variety,
  a socketed mark pays and cools down as Hand of Chayula's. Not sent: the hidden `cross_slash_mark_nearby`, whose attack speed no gem has.
- **Hand of Chayula** (`InstanceSessionPoe2.HandOfChayula.cs`): a dash and a strike. Its hit puts the socketed curses on the
  struck enemy at once, with base_curse_duration_+% (100) as further increased duration, and triggers the socketed marks with
  mark_effect_+% (20 to 29) more effect. Inferred: a mark costs its mana and has its cooldown, a curse is free and on that enemy alone.
- **Feral Invocation** (`InstanceSessionPoe2.FeralInvocation.cs`): 1 energy per 20 mana spent, 500 at most. Used, it makes visages 400 ms apart,
  20 units from the enemy, that each use a socketed Shapeshift Attack once, without form or talisman. One costs 10 energy per 0.1 s of the
  Base Skill Attack Time (KeywordPopups: the weapon's attacks per second and the gem's percentage only). Inferred: its target when aimed at the
  ground, and that the attack's mana is paid. Not built: channelled attacks, the visage as an object.
- Every other skill with a MinionType (ballistas, effigies, djinns) is echoed, costs nothing and does nothing.

## Spirit

`SupportMechanicsPoe2.Spirit` (switch `Game_POE2_SUPPORT_SPIRIT`, on): a persistent skill also reserves the Spirit of
the compatible supports socketed in it that reserve their own (GrantedEffectsPerLevel `Reservation` of a support:
Thornskin I 20, Mysticism I 15; `Poe2Gems.Combat.SupportSpirit`). The supports' cost multipliers do not touch
reservation (web:poe2wiki.net/wiki/Reservation: "Modifiers to cost do not have any effect on reservation"), but their
GrantedEffectsPerLevel `ReservationMultiplier` does (supports.json, a level's fourth value: Hulking Minions 130 %, Heightened
Curse 140, Find Weakness 120, Essence Harvest and Durability 110; `Combat.SupportReservationPermyriad`). The client's
calculators: `total_base_spirit_reservation` = (`base_spirit_reservation` + `additional_base_spirit_reservation`) x
`combined_support_reservation_multiplier_permyriad` / 10000, cut to whole points (`0x1427d1280`), then the increases, the
finals and the efficiency as a divisor, rounded (`0x1427d4b20`); a minion skill pays that for each minion past the free
ones. Efficiency of passives and gear counts (`Poe2PassiveStats.ReservationEfficiency`). Life reserved in the place of Spirit
(Atziri's Communion) is the stat's permyriad for each point of that base with its multiplier, over the efficiency, rounded
(`0x1427d5550`). That a minion skill would reserve it for each paid minion is inferred from the Spirit; the data keep the support
off every minion gem.

The client gets the pool as `spirit` and the sum the skills reserve as `spirit_reserved` (1.0: `0x3deb`, `0x6f73`; its
`spirit_unreserved` is the difference, `0x142647db0`). Never send the sum as `spirit_reservation` (`0x3dfd`): that is one
skill's own cost, and an action reads the player's stats with its skill's. The queue pass (`0x142210f50`) asks the action
whether it may run (vtable `+0x230`); the cost check there (`0x141c156a0`) then finds a reservation (`0x141c15783`), has no
weapon set's Spirit pool to take it from for a skill id outside the sets (`0x141c1587f`) and says no. The client drops the
action without a message: no attack, spell or dodge roll played while a skill reserved Spirit (live 2026-12-25), and the
server went on. Mirage Deadeye, which reserves none, did no harm.

What the client shows as left comes from neither stat but from the Life component's Spirit pools, one per weapon set
(`+0x3d0`, `0x28` each): the maximum `+0x20` is the set's stat `spirit`, the reserved part `+0x18` (flat) and `+0x1c`
(permyriad) come from S→C `0x1d0` (1.0 wire `0x1e3`: u8 set, u32, u16; case `0x1421f12a1`) and from the creation blob
(`0x1421edba0`). `0x140280b10` adds the two up for the HUD (`0x1402cd521`, `0x1404aa975`) and the skill panel.
`InstanceCombatPoe2.SpiritReservation` goes out with every change, to both sets, as the server has one pool.

The switch of a persistent skill is three bytes, one per weapon set, of its entry in the skill list (S→C `0x66`, `+0xb`;
for minions, how many). The skill menu sets them and sends the whole entry (C→S `0x67`, wire `0x72`: `0x1424f8600` all
sets, `0x1424f87b0` one). It sends nothing to switch on a skill whose Spirit is not free in the set in hand
(`0x140bf9170`). The panel (`0x140bfd240`) shows a skill as on by a skill buff (BuffDefinitions `IsSkillBuff`) naming its id
and its ActionTypes HASH16 (`0x1420cbaf0`; gems.json `effect.action`), else gives its reason by itself (`0x140bfdb80`): 1
"Not enough Spirit", 2 "Disabled: not enough Spirit", 3 "... to summon desired amount", 8 "... in other Weapon Set", 10
"Not enough Life". So a refusal needs no message from the server, only pools, switches and buffs that are true.
Reason 1 compares the free Spirit with `spirit_reservation` of the skill's own record, which
`InstanceGemsPoe2.PanelSpiritCost` puts there (not seen in the client yet). It must not be in the record of a skill used by
hand, as the action's cost check above reads it there too: War Banner's reservation carries it, the banner it places does
not, and neither do the five persistent Invocations (ActiveSkills `IsManuallyCasted`). For minions the stat is the cost of
one (`first_X_minions_have_0_base_spirit_reservation`, `additional_spirit_reservation`), while the server switches them all
at once: not sent, so a minion skill that does not fit still gives no reason.

Hence a skill that did not fit is not chosen and does not come on by itself when Spirit is free again. One that was on and
lost its Spirit stays chosen and comes back (the client keeps its switch on for that; that the server switches it on again
is ours).

A minion skill is on when the client's list of what the player's skills have out has an entry for it, and reasons 2 and 3
compare the entries (`0x1421b0eb0`) with its switch. `InstanceGemsPoe2.ActorDeployed` sends them (an Actor update, flag
`0x08`: `0x14252bdb0`, `0x14252c130`) as each minion comes and goes, for every skill whose effect has a MinionType. An
entry names its row, which the client looks up without a check (`0x142a03920`: null past row 121; `0x1402b0811` reads it):
the "none" of 122 ended the client (live 2026-12-25, Living Lightning), so a skill without one gets no entry
(`SummonEntriesPoe2Tests`). Those are Raging Spirits and Living Lightning I and II. The table has rows of their names (19
RagingSpiritMinion, 89 LivingLightning) that their GrantedEffects rows do not refer to; whether the real server sends an
entry with those is not known. A persistent minion that
died keeps its entry until the next one takes it over (change 2), so the panel does not take the wait for missing Spirit;
that the real server does so is not known. The player's choice of how many minions (the panel's plus and minus,
`0x140bda360`, `0x140bda6d0`) is the switch's byte of each weapon set: `MinionsWanted`; without a choice the skill starts with
`skill_desired_initial_amount` (Skeletal Warriors 2), else 1. The client has a number only for a minion skill of type
MultipleReservation without `skill_desired_amount_override` that does not reserve by hand (`0x140bf8b10`, `0x140bfd120`); for the
others the byte is on or off, so a larger one brings no second Tamed Beast. The plus asks for nothing but the Spirit of the next
minion: the client has no other most, and none at all when a minion costs nothing. There the server stops at the skill's own
number or its free ones (`CountIsChosen`, `MinionsWanted`); that limit is ours. Each reserves the skill's Spirit. When it is not enough for all, as
many as fit stay out and the rest rise once there is Spirit; that is inferred from the panel's reason 3, not seen.

**A meta gem that is off** (skill record `+0x196 & 0x10`) gets reason 5 "Missing socketed skill" until the Actor has another
skill whose id has the same upper 16 bits (`0x140bfd960`); for Mirage Deadeye (ActionTypes 55944) and Projected Mirage (`0x7f3e`)
that skill must also pass the weapon check `0x140bf9270` and not be the copy's own. Demon Magus and Dead Ringer are exempt. The id
of a socketed skill is `SkillSlotIdBase | slot << 16 | (socket + 1) << 8` (`0x1422d2070`). `SocketedSkillsTick` sends those
records to the Actor only: they are not in the skill list and nothing on the server uses them. Reason 4 is "Incorrect weapon
type.", 6 "Cannot summon more companions", 7 "... more than one Unique Tamed Beast". Mirage Deadeye is on by the buff
`lingering_mirage_deadeye_reservation`. The persistent skills missing in `Poe2SkillKinds` are not run by the server and show as off.

**"Right Click to activate / deactivate"** (ClientStrings `ActivateReservationSkillPopup`, `DeactivateReservationSkillPopup`) is
chosen in the row's redraw (`0x140be1089`, byte `+0x328`), but the redraw skips it while the skill's object is the one it was drawn for
(`+0x2e8`, `0x140be1008`), so it kept its first text. The server sends the skill's record again before the buff changes
(`SwitchedSkillRecord`), which makes a new object. That is ours: what the official server sends there is not known.

The choice is per weapon set and saved with the character ("set_skill_switches", `Character.Poe2SkillSwitches`: one value
per skill slot, `slot << 8 | sets | the minions chosen for each set << 16, 21, 26`; a value without them is from before that and
means the skill's own number; at most 31 a set are saved). The client keeps none of its own: only clicks in its panels send `0x67`, and on
entering an area it takes the skill list it is sent. A swap of the weapon set switches the skills as that set has them; a
use of the skill switches it for every set, as the panel's plain switch does. A new gem's skill, and those of a save from
before this, go on for every set when they fit. `0x1d0` tells each set's pool what that set's skills reserve; for the set
not in hand that is reckoned with the pool and costs of the one in hand, without a skill its weapon grants. The third
byte of the switch is kept as the client sends it; what its set is, is not known.

## The Spirit gems' own effects

Switching a buff with its key starts an action only when the player's ACT has the animation its row asks for: none has SpellBuff,
SpellBuffFire, SpellBuffLightning, SpellAreaOfEffect or ArcticArmour, and the client logged "PeekCombo failed" for them.

`InstanceSessionPoe2.SpiritBuffs.cs`. A Spirit gem reserves Spirit, names its cost in its record and shows as on only with a
row in `Poe2SkillKinds`; one without server code has none, so the panel promises nothing
(`PanelSpiritCostPoe2Tests.A_Spirit_gem_the_server_does_not_play_shows_no_cost`). Add the row together with the effect. Which
of the player's stats a skill stat becomes is in `Stats` of its buff's row (BuffDefinitions).

- **Attrition** (`attrition_reservation`): hits on a rare or unique monster deal 1 % more for each whole second it has ever
  been in the presence, up to `skill_attrition_presence_max_seconds`, and cull it from
  `skill_attrition_culling_strike_at_x_or_more_stacks` seconds on. The seconds count with the skill off too, once the gem is
  socketed (the stat says "ever in presence").
- **Scavenged Plating** (`scavenged_plating`, stacks `scavenged_plating_stack`): a full armour break gives 1, 2, 5 or 10 stacks
  by the monster's rarity (gem text), at most 10, for 8 s; each 4 % more armour and the level's physical thorns (17-25 at
  level 10; FloatStats, in gems.json since `gems.py` keeps the resolved values it has no other place for).
- **Alchemist's Boon** (`alchemist_boon_reservation`): 21 to 40 charges a minute for each life and mana flask, and 15 to 34 %
  of the life a flask recovers for each minion in the presence. Not done: the mana share (a minion here has no mana), other players.
- **Arctic Armour** (`new_new_arctic_armour`, stages `arctic_armour_stationary_stage`): 2 to 5 stages, one every 1.25 to
  0.725 s; a melee attack that hits (blocked or not, as thorns) spends one, at most every 0.25 s (the skill's cooldown), and the
  skill's cold spell hit strikes the attacker. Whether the client plays the burst by itself when a stage goes is not known.
- **Allies** (`InstanceSessionPoe2.Allies.cs`): the player's minions, companions and totems. `AllyStat(ally, stat)` is the one place
  that says what reaches one: the sceptre auras and `allies_in_presence_*` within the presence, a banner's stats within the banner.
  - *A hit on one*: evaded by the client's rule for a player's minion (1 - 0.95 E / (E + 4 A)), then resistances (75 % at most and the
    added maximum), armour against the physical part (75 % at most), and energy shield (chaos takes twice as much of it). Armour
    (`0x14282b440`), evasion (`0x14282b0f0`) and energy shield (`0x14282ad80`, a share of its life: 15 % of a mage's or Cleric's, 10 %
    of an Arsonist's) follow the client's rules from its type's ratios in `monster-varieties.json`.
  - *A minion's hit*: it always hits; a critical chance of 5 % (Frost Bolt 11 %, Arc 9 %) for 100 % more. Both from
    PlayerMinionIntrinsicStats, a table the client does not load, whose stats reach every player's minion, spectres and tamed beasts too
    (the comment in `PlayerSummonedMinionBase.ot`), and no monster: `global_always_hit` 1, `base_critical_hit_damage_bonus` 70 beside
    `Monster.ot`'s 30 (that they add up is inferred). Its other rows: `stun_base_duration_override_ms` 500 as in `Monster.ot` ("Minions"
    above), `attack_damage_final_permyriad_per_rage` 100, `minion_does_not_amble` (it always walks at its full speed). A totem uses the player's stats and has neither roll yet.
  - *To the client*: the auras' stats as object stats of the ally, its energy shield as a pool update. Not seen in the game yet, and no
    aura buff is shown on an ally.
  - Inferred: a totem's defences follow a minion's rules; an ally's energy shield recharges as a player's. Ailments on
    minions: "Minions" above; Dread Banner raises their threshold.
- **Corrupted Blood** (`InstanceSessionPoe2.CorruptedBlood.cs`; KeywordPopups CorruptedBlood). `InflictCorruptedBlood(monster, amount)`
  takes the finished amount and caps it at half the target's maximum life. Life lost to damage, damage over time included, removes as
  much of it and is lost once more (client `0x1421f1839`; `extra_life_loss_+%_from_corrupted_blood` scales that second loss). Life
  lost without damage removes none, and a hit that inflicts it passes `keepsBlood` to `DamageMonster`. Not built: Corrupted Blood on
  the player, its removal by recovery beyond full life, and the client's view of the amount (its buff, row 251, holds it; how a
  server hands it over is not traced).
- **Blood Boil** (`blood_boil_reservation`, the Ritualist's Corrupted Lifeforce): a `blood_boil_stack` on every enemy in the presence
  that is not unique, each 2 to 1.525 s. A second after its death they pop: Corrupted Blood of 2 % of its life for each, within 15
  units, the area 20 % larger for each. The node's 15 % more damage counts for hits on enemies with boils, not for damage over time.
  Open: `blood_boil_phys_damage_per_minute_%_corrupted_blood` is 10 to 20. Its name says per minute and its text divides by 60, so
  the server takes 0.17 to 0.33 % of the Corrupted Blood a second for each boil. The client does not calculate it, and so small a
  number may be a mistake in the data. That boils stay on an enemy that leaves the presence is inferred.
- **Withering Presence** (`withering_presence_reservation`): Withers every enemy in the presence each 1.8 to 1.42 s for 6 s.
  Withered (KeywordPopups) is 5 % increased damage over time taken, at most 10 at once, each with its own time
  (`InstanceSessionPoe2.Wither`; `withered_magnitude_+%` counts). Other sources of Withered do not use it yet.
- **Overwhelming Presence** (`overwhelming_pressure_aura`, the row that names the skill): enemies in the presence have 15 to 25 %
  less stun threshold and 15 to 24 % less ailment threshold, the last also for freeze and electrocution. The debuff is not shown on them.
  The client is told both on each monster (`stun_threshold_` and `ailment_threshold_+%_final_from_overwhelming_presence`): its own stun,
  freeze and electrocute bars take them in (`0x1427f50b0`, `0x142657ee0`), so the build-up bytes are without them. Pin takes neither.
- **Combat Frenzy** (`combat_frenzy_reservation`): a frenzy charge when the player freezes, electrocutes or pins an enemy, once
  every 8 to 6.1 s.
- **Time of Need** (`time_of_need_reservation`): every 10 to 8.1 s (cooldown recovery shortens it) 17 to 628 life, and freeze,
  chill, shock and ignite and every curse end (all curses: inferred, its text names no number).
- **Barkskin** (`barkskin_reservation`, `barkskin_buildup` with the armour as its value): 43 to 62 % of the energy shield a hit
  takes becomes armour for 6 s. Each gain has its own time (MergeMode 1); together at most the armour written on the worn items
  (KeywordPopups ItemArmour). Increases of the player's armour raise it, as its stat is a base armour.
- **Charge Regulation** (`charge_mastery_reservation`): with a frenzy charge 15 to 19 % skill speed, with a power charge 20 to 30 %
  critical chance, with an endurance charge 15 to 20 % more armour, evasion and energy shield; the client asks only whether there
  is one (0x142802600, 0x14273da7f). Every 10 s one charge of each kind goes.
- **Trinity** (`trinity_reserve_buff`): a hit with elemental damage gains 5 to 13 Affinity of its highest element (at most 100) and
  loses 3 of the other two; a type runs out by 10 a second once none of it came for 8 s (KeywordPopups Affinity). For each whole 30 of the three together 1 to 6 %
  more elemental damage: the client's calculator (0x1426cd3c0) adds `fire_`, `cold_` and `lightning_resonance` and divides by 30.
  The sheet hears of the three stats when the bonus changes. The `*_resonance` buffs (invisible) are not sent. Quality: up to 15 %
  increased skill speed while the total Affinity is at least 250 (by the text; the client compares with 0xfa at `0x14280272e`).
- **Elemental Conflux** (`elemental_conflux_reservation`, `elemental_conflux_active_fire`/`_cold`/`_lightning`): every 8 s one element
  at random, the same one possibly again, deals 40 to 59 % more damage. The client's sheet needs
  `skill_elemental_conflux_has_reservation` for it (0x1426cf64e). That the three are equally likely is our reading of "randomly".
- **Defiance Banner** and **Dread Banner** (`defiance_banner_reservation`, `dread_banner_reservation`) work as War Banner: a second
  skill placed by hand for 100 Glory of its own, for 10 s; one banner stands at a time. Inside, Defiance gives 30 % more armour and
  evasion and 30 % movement speed, Dread 60 % more ailment threshold, 30 flask charges a minute and +4 % maximum elemental
  resistances (the effects' stats). Allies inside get nothing yet, as with War Banner. The table is `HandRules` in
  `InstanceSessionPoe2.Glory.cs`.
- **Iron Ward** (`warding_steel_reservation`; second skill `IronWardNovaPlayer`): stores 100 to 480 % of the physical damage that
  armour and damage reductions take off the hits on the player, at most 65 to 22886. The release deals it at its clip's contact
  within 60 units, with 2 % more area per percent of the most it can store, and 200 % more stun; increases for area and physical
  damage count, accuracy and critical hits do not. The client's nova (1.0.1: `0x141dd2560`, `0x141dd2b50`) looks through her buffs for the
  visible `warding_steel_buff` whose list has the gem's skill at [3], and starts only with [0], what is stored, above 0. The server sends both and
  refuses the nova with nothing stored.
- **Plague Bearer** (`plague_bearer_reservation`; second skill `PlagueBearerNovaPlayer`): stores 6 % of what the player's poisons
  deal, before the monster's resistance, at most 65 to 22886, and releases it as Iron Ward does: physical, 80 % less stun, always
  poisoning with Necrotic Poison, which is not stored again. Its nova finds `plague_bearer_buff` the same way (`0x141c95640`, `0x141c960a0`).
- **Convalescence** (`convalescence_reservation`; second skill `ConvalescenceActivePlayer`): the energy shield starts to recharge at
  once and no loss interrupts it while `convalescence_energy_shield` lasts, until the shield is full; not usable with a full one.
  Its 30 s cooldown starts when that ends (`display_this_skill_cooldown_does_not_recover_during_buff`); the client is told by
  `convalescence_cooldown_stop`, whose effect on its icon is not checked live.
- **The Heralds** (`InstanceSessionPoe2.Heralds.cs`, `HeraldsPoe2Tests`), after the client's own texts (`herald_of_*.csd`): a Herald's
  own hits set off none of the attack ones, a spell neither; the weapon's own attack does.
  Herald of Ash: overkill of at least 20 % of the maximum life ignites within 12 units as fire damage of 30 to 49 % of the overkill would
  (no hit). Herald of Ice: a frozen enemy killed explodes within 16 units for 70 to 286 % of the weapon, all cold. Herald of Blood:
  7 to 26 % more bleeding magnitude, and an enemy with Blood Loss (all physical damage over time taken, never more than the life
  missing) that the player kills in any way explodes for 4-6 to 107-160 and 15 % of the Blood Loss. Herald of Plague: each poison on an
  enemy the player kills goes to one within 1.5 to 1.8 metres, never back, with a 10 to 29 % chance to Hinder it. That it is the nearest
  one, and that the new poison lasts as long as the first was inflicted for, are inferred. The bolts and explosions are
  effect objects the server places (MiscAnimated HeraldOfThunderStrike, HeraldOfIceExplosion ...): the client's code asks for none of
  these rows. Not seen in a client yet; Herald of Plague has no such row.
- **Archmage** (`archmage_reservation`): spells that are not channelled gain 4 % of their damage as lightning for each whole 100 of
  the maximum mana (`0x14281dee0`) and cost 8 to 6.1 % of it more, rounded (`0x14281df90`), added to the base cost before its
  multipliers (`0x1427cece0`). A spell without a mana cost stays free: inferred.
- **Ghost Dance** (`ghost_dance_stacks`, `ghost_dance_shroud_lost_recently`): a shroud every 12 to 10.1 s (cooldown recovery shortens
  it), three at most; a hit takes one, and for 4 s after a lost one the energy shield regenerates 2 % of the evasion rating a second.
  While it is on she has the buff `ghost_dance_reserve`, whose stats are the skill's own (Herald of Plague: `herald_of_agony_reservation`).

- **Blink** (`InstanceSessionPoe2.Blink.cs`): its buff has the flag `dodge_roll_is_replaced_by_blink` (0x481c), with which the client's
  dodge key (`0x1401ae5a0`) uses the player's skill of the effect `BlinkPlayer` (ActionTypes id 0x56d7) in the roll's place: the gem's
  second effect, given as its further skill. The key asks the player's own stats for the flag (`0x1401ae692`), and the buff does not put it
  there: with the buff on, the client still rolled (lab, 2026-12-27). So the server sends 0x481c with the player's stats while the gem is on;
  that the client then blinks is read in its code, not seen yet. 40 to 49 cells, cooldown 4.5 s falling with the level, no mana. Both sides reckon the end
  cell (`0x141cc4bf0`): the free cell nearest to the full way when no projectile would stop on the way there (or the walk is at most
  1.1 times as long), else as far along the line as a projectile goes. So it crosses a pit and stops at a wall. The direction is the
  roll's: the walk's, else the pointer's by the same cut to 3 cells.
- **Sand Blink and Shadowstep** (`InstanceSessionPoe2.Blink.cs`): only Sands of Silk and Nightwalker give them, and their text is Blink's
  "While active, replaces your dodge roll". The buffs `blink_fake_reservation_sand` and `_shadow` have Blink's flag, and the dodge key takes
  the skill by the item's stat: `unique_shadowstep` (0x6f19, `0x1401ae6c7`) before `unique_blink_sand` (0x55f2, `0x1401ae7cc`) before Blink. The
  server gives both stats and the buff while the item is worn (inferred: nothing in the data says when the buff is on). Not seen in the real client.
- **Blasphemy** (`InstanceSessionPoe2.Blasphemy.cs`): 60 Spirit for each socketed curse
  (`blasphemy_base_spirit_reservation_per_socketed_curse`). The curse has 50 to 41 % less effect
  (`support_blasphemy_curse_effect_+%_final`, a factor of its own in the client's `0x14279b750`), no delay and no duration: it holds
  while the enemy is inside, and the monster's buff shows that weaker value. Radius: the curse's own and the gem's 10 units, added (inferred). One curse to a target: the first
  socketed (inferred). The values of a meta gem's support effect by level are `meta` in gems.json's levels.
- **Ezomyte Standard** (`InstanceSessionPoe2.Blasphemy.cs`): the player's placed banner lays the socketed curse on every enemy in its
  area, 55 to 36 % weaker (the same `support_blasphemy_curse_effect_+%_final`), while the banner stands. No Spirit. Where Blasphemy
  reaches as well, its curse is the one applied (inferred).
- **Maraketh, Karui, Vaal and Kalguuran Standard** (`InstanceSessionPoe2.Standards.cs`, 1.0): a placed banner makes the initial number
  of objects and one more each interval (`base_cooldown_modifiable_repeat_interval_ms`, shortened by cooldown recovery); the first
  Standard that is on counts (`cultural_standard_limit` 1). The objects and buffs are the second effects' (gems.json, "triggered").
  - Maraketh: whirlwinds by the keyword's rules, at most 6, and a stage each second for one in the area. The collapse deals the mace's
    or spear's damage × 0.6 (level 1) to 2.17 (level 20), 150 % more a further stage, and gives +4 evasion per 10 on the worn armour
    items for 8 s. The knockback of the collapse is not built, for Whirling Slash neither.
  - Karui: protrusions, at most 10. A warcry shatters them; each slams 1 m around it (× 1.4 to 5.07) and gives +4 armour per 10 worn, 8 s.
  - Vaal: Blood Ground of 2 m, 605 to 35,436 physical damage a minute, at most 3 fields. Its data has no duration, so the keyword's
    default holds, 4 s. In it, and for 1 s after, 30 % of damage taken is recouped as life.
  - Kalguuran: runemarks (hazards), at most 20: armed after 0.4 s, 0.3 s from trigger to explosion, 1.2 m, 1-8 to 12-223 lightning of its
    own × 0.4 to 1.95. 10 % of damage as extra lightning and 30 to 125 Guard for 4 s, within 1.4 m.
  - "to Total" armour and evasion are added after every increase and "more" (client: 0x14272cebe, 0x142728135).
  - Inferred: an object lies at a random free place in the banner's area; whirlwinds, protrusions and runemarks outlast the banner;
    a stage goes to a random whirlwind below its most; a warcry is near what its own area covers. Minions get the buffs' armour,
    evasion and extra damage, not Guard and recoup. The models are the data's (MiscAnimated CulturalBanner*), not seen in a client.
- **Cast on Dodge** (`InstanceSessionPoe2.TriggerGems.cs`, `Dodge.cs`): 2 energy for each metre rolled (the client's text; a full roll is
  5 m), gathered as the roll goes. Its spells go where the roll was aimed (inferred).
- **Trail of Caltrops** (`InstanceSessionPoe2.Caltrops.cs`): a roll leaves three, at 5, 25 and 45 % of its way (that the parts are of
  the way is inferred). Each is a hazard: an attack with a base damage of its own in 5 units that maims, once, within 8 s. The three of
  a Travel Skill are not built.
- **The auras that sceptres grant** (`InstanceSessionPoe2.SceptreAuras.cs`; ItemInherentSkills): on while the sceptre is in the main hand, at the
  granted level. Purities, Impurity (resistance), Discipline (its *total* energy shield is a term of its own that no increase scales,
  client `0x142820910`), Transience (skill speed, cooldown recovery), Malice (one Critical Weakness every 700 to 510 ms, 4 s each), Heart
  of Ice (chills the presence as though dealing its cold damage; 10 to 20 % less freeze threshold), Fulmination (the first hit of a use on
  a shocked enemy also hits up to 8 other shocked ones in the presence for 90 to 71 % less, its physical and elemental damage as lightning).
- **Blood Reservoir** (the Blood Mage's; `InstanceSessionPoe2.NodeSpiritGems.cs`): stores the life recovered from leech, and twice the life
  of Life Remnants, at most 58 (level 1) to 20343 (20). Its second skill (`LeechBearerActivePlayer`) deals unscalable physical damage
  per second equal to the store to the enemies within 30 units, for 4 s and 1 % more of it per percent of the most it stores.
  `leech_bearer_buff` tells the client the store while the gem is on, `leech_bearer_damage` is on the enemies reached. Inferred: the
  area goes with the player. Not seen in the client.
- **Ordnance and Scrap Collector** (`InstanceSessionPoe2.Ordnance.cs`): a grenade or trap that goes off leaves a Scrap remnant (8 s) at 47 %
  (level 1) to 85 % (20); four are one Ordnance (buffs `scrap_part`, `ordnance`), three at most and one more at level 20, for 20 s
  (GameConstants BaseMaximumOrdnance, BaseOrdnanceDurationMs). The client counts it among the uses of a skill with skill_is_grenade_skill or
  skill_throws_trap (`0x14229d380` → type 4, `0x14222e750` reads current_ordnance); it pays when no use is free and the running cooldown
  starts anew, as with a warcry's charge. Not proven: that the client takes the count from the buff.
- **Briarpatch** (`InstanceSessionPoe2.Briarpatch.cs`): 1 % of the physical damage the player's attacks deal is stored, up to 9 (level 1) to
  256 (20). A spell cast uses all of it for a patch of Thorny Ground (30 units, 6 s, one each 8 s, one at once), which hits with the
  stored amount as its base when it is made and then what moves on it, twice a second at most, three times when Overgrown; what goes and
  comes back to the same cell has moved (`MonsterWalk.Steps`). Inferred: it lies where the spell goes. Not built: the stored amount on the
  client's buff.
- **Seething Metal** (`InstanceSessionPoe2.SeethingMetal.cs`): every 2 s a buried blade in the presence becomes a floating sword, 6 (level 1) to
  9 (20) at most, for 12 to 18 s; a skill used from Ready Stance fires them all, each for 80 to 327 % of the weapon's damage in 1 m round its
  target. The targets are inferred.
- **Jagged Edge** (`InstanceSessionPoe2.JaggedEdge.cs`): each Impale taken off is a shard for 8 s, 2 (level 1) to 21 (20) at most; each adds
  1 to 2 (3 to 4) physical damage to melee attacks, by the stats the client's attack damage reads (melee_attack_minimum/maximum_added_physical_damage).
- **Sacrifice** (`InstanceSessionPoe2.MinionSkills.cs`, LivingCorpses): the player's skills take a living minion for a corpse when it is undead
  and one that revives when killed ("Reviving Minions" in the texts). The buff `harvester_reservation` grants
  permanent_undead_minions_are_usable_as_corpses_when_alive, so the client's targeting may know it (not seen). The use kills the minion, with
  its maximum life as the corpse's; the reviving timer runs at 41 % (level 1) to 60 % (20) of its speed.
- **Hollow Focus** (`InstanceSessionPoe2.StandingObjects.cs`): a bell within 30 units of the player every 3 s (level 1) to 2.05 s (20),
  shorter with cooldown recovery, for 21 s, three at most (the oldest goes); one farther than 90 units goes too. The player's hits, a
  spell's area and another shockwave destroy it, his projectiles fly through; the shockwave deals 90 to 237 % of an attack within 23 units.
  A hit on it is critical for the effects that need no enemy (Blazing Critical, Hollow Resonance, Elemental Expression), and a culling
  strike culls it (`InstanceSessionPoe2.SpectralBells.cs`): Killing Palm gains the charge of a normal enemy (inferred: a bell has no rarity)
  and dashes on to the next cullable target, a bell among them. Not here: Staggering Palm's Heavy Stun of a bell, Devour of one, and
  energy from the critical hit (its type gives none).
- **The crushing blow** (`crushing_blow`, "causes a Heavy Stun on enemies that are Primed for Stun") and `cannot_heavy_stun` ("Cannot cause
  Stun Buildup") of an attack's stat set count for its hits: Boneshatter, Wing Blast and Hollow Focus have both, Staggering Palm, Seismic Cry
  and others the first.
- **Lingering Illusion** (`InstanceSessionPoe2.LingeringIllusion.cs`): a dodge roll leaves a copy of the player for 3 s with 1 % of its maximum
  life (`LingeringIllusionSpawnPlayer`); monsters choose it as they choose a minion. One an enemy destroys leaves a remnant (5 s) that
  gives a Power Charge, and at 0 (level 1) to 76 % (20) a second one. Inferred: where it stands, that it does nothing and is no minion.
  Its second effect has a cost of 10 mana; whether the roll pays it is not in the data or the text, and the server takes none.
  The client gives the copy the player's look by an action of the second effect (CreateIllusion, `0x1417313e0`), detached from the start
  (`0x1fb`), whose data is the copy's object id as one raw u32; the object goes first. `ShowIllusion` sends it for any object that shows the
  player (`Game_POE2_ILLUSION_LOOK=0` turns it off). Seen in the real client on 2026-12-27: after each roll a blue, see-through copy in
  human shape stands where it began; whether it wears the player's gear could not be seen.
- **Demon Magus** (`InstanceSessionPoe2.DemonMagus.cs`): a companion that casts the spells socketed in its gem in turn, up to 80 cells away and nearer when
  a spell does not reach (inferred); its variety has no attack of its own; the player pays
  half their mana. The damage is the gem's own, as the companion's (`minion_*` stats, the gem's supports; not the player's spell damage), 15 % more for
  each skill socketed. A remnant that its spell leaves is its own (Living Bomb: "Remnants you create can be collected from any distance"), and with Selfless
  Remnants the player has it, as an ally within the 4 m of its Presence (inferred: "you" is who uses the skill, as poe-vault's Pyromantic Pact guide says
  too; what an infusion does for the Magus is not known). Its spells take none of the player's infusions, and its Lightning Warp does not move him. Its creation carries the skills' records, and `0x2f9` (Actor skills) follows when the sockets change. Not built: channelled spells; a spell's
  damage over time, area, duration and projectiles still count the player's modifiers. Not seen in the client yet.
- **Keeper of the Flame** (the same file): a companion that uses the quarterstaff skills socketed in its gem in turn, for no mana, each for its share of
  its level's base damage and 20 % more for each skill socketed; its variety has no attack of its own, so it does nothing without one.
  Both types have the component PlayerClass, which has no creation data (as in the player's own object). Not built: skills with a Combo, a condition
  or a channel, dashes, Flame Training, Dreamer's Path. Not seen in the client yet.
- **Hollow Form** (`InstanceSessionPoe2.HollowForm.cs`): a channel; at the end of each of its attack times an image of the player performs the socketed
  melee attack once, 30 % slower and for 15 % less damage, on the enemy closest to the target location within 60 units (6 metres) of the player.
  Each image spends 80 % of the socketed skill's cost; a Power Charge, taken at the start of the attack time
  (`SkillConsumesPowerChargesOnUse`), makes two more (its quality can keep the charge), and none can be gained meanwhile. The client fades the
  image's object (`0x2f7`) in and out through a detached action (`0x1fb`, ActionTypes MantraOfIllusions `0x7238`, data: the object's id raw;
  `0x30e` with byte 0 ends it), sent only with `Game_POE2_UNTRIED=hollow_form_images`. Inferred: one image and one charge for each attack time. Ours: where an image stands. Not seen in the client yet.
- **Void Illusion** (`InstanceSessionPoe2.VoidIllusion.cs`): a dodge roll leaves a Shade with 1 life for 2 s (`VoidIllusionSpawnPlayer`); one an
  enemy destroys explodes within 30 units for 350 (level 1) to 1268 % (20) of an attack (`ExplodeVoidIllusionPlayer`), with the player's
  damage of Shades. One whose time is over does not. Inferred: where it stands. Open: its art variation 3.
- **Grim Feast** (`InstanceSessionPoe2.RemnantGems.cs`): a Reviving minion that dies in the presence leaves a remnant (8 s) with 35 % of its
  maximum life; the store holds 47 (level 1) to 66124 (20) and is the value of the buff `grim_feast`. Grim Resurrection
  (`GrimFeastResummonPlayer`, cooldown 1 s) brings back the dead ones the store pays for, the greatest life first; it is refused when it
  pays for none. Inferred: it uses up the whole store. The others go on waiting for the Reviving timer.
- **Mana Remnants, Siphon Elements** (`InstanceSessionPoe2.RemnantGems.cs`): a mana remnant (28 to 281 mana, 8 s) for 25 % of the kills of
  enemies with an elemental ailment and for a critical hit on one, at most every 2 s; its mana overflows up to 1.5 times the maximum
  (KeywordPopups Overflow). Its second quality raises her mana regeneration rate by 2 % for each 1 % while it is on. An infusion's remnant for 5 % of the shocks and ignites
  of a target that did not have that ailment, and 5 % for each Power of a target frozen.
- **Remnants in the client** (`InstanceSessionPoe2.RemnantsShown.cs`, `InstanceTasksPoe2.AddRemnant`; env `Game_POE2_REMNANTS`, on since the real
  client laid, took and ended 13 kinds of them on 2026-12-27, `0` turns it off; Grim Feast's, not seen there yet, only with `1`): a remnant is no object but an entry in a task on the player, one task a kind: 0xc1a0 mana, 0xba97 life,
  0x556f Ward, 0xfa69 Darkness, 0xd187 Scrap Collector's parts, 0x643b infusions (+ u8 1 cold, 2 fire, 3 lightning, 4 Verisium, 5 chaos),
  0x279f charges (+ u8 0 endurance, 1 frenzy, 2 power), 0x2467 Grim Feast (+ u32 object id of the corpse). Attached with a u32 count and the
  entries; an entry is u32 x, u32 y (grid cells), u16 art variation (0 the default), then the kind's own field, all raw. Update: u8 0 with an
  entry, 1 (collected) or 2 (gone) with a u16 index, whose place the last entry takes; 3 puts new data at an index and collects it (not
  sent). The client checks no index and has neither a time nor a distance: both are the server's, and the 4 cells of the pick-up are ours.
  Not known: Rip's Blood Remnant (not shown); 0x6e74, 0x70cf and 0x57c1 are of the same family and unused.
- **Into the Breach's Flames of Chayula in the client** (`FlamesTick`): the task 0xd0fe (class `0x143971670`, factory `0x141955340`). Its attach data have one more
  u32 after the entries, the cells within which flames are revealed (5 m: `breach_walk_base_visibility_range`); an entry has u32 art (0 blue, 1 red, 2 purple:
  SkillArtVariations into_the_breach) and u32 collector (0: the player). It draws them only for one with the stat `can_consume_breach_flames` (`0x141afbe40`), which
  the server sends while the skill is on; as it goes off, the flames that lie there go. Not seen in the client yet. Open: the flames appear within
  `breach_flame_spawn_radius` (3.5 m); the text of a skill with the same two values, Wildwood's Gifts, says 8.5 m, both together, and this one's names no distance.
- **Persistent skills of ascendancy nodes** (`InstanceSessionPoe2.NodeSpiritGems.cs`, its header has the rules and what is inferred): Life
  Remnants, Sorcery Ward, Virtuous Barrier, Pyromantic Pact; Fire Spell on Hit and Spellslinger in `InstanceSessionPoe2.TriggerGems.cs`.
- **Shard Scavenger** (`InstanceSessionPoe2.ShardScavenger.cs`): a consumed freeze, shock or ignite loads the crossbow, gives each grenade
  one use back and keeps the bolts for 3 s, at most every 7 to 6.05 s.
- **Cooldowns of attacks** (`InstanceSessionPoe2.Cooldowns.cs`, AttackCoolsDown): a gem's attack (grenades, traps, Disengage: 61 have one in
  the data) is refused inside its cooldown, and a held key waits for it; before, the server swung on as long as the key was held.
- **What empowers the next attacks** (a warcry, Temper Weapon, Viper Strike; `NoteSkillUse`) is spent by each swing of a held key as by a
  press (`HeldTick`, `Game_POE2_HELD_SWINGS_SPEND`): before, only the press spent one and every later swing kept it. By the texts and our own
  presses, not from a recording. Resonating Shield's beats are one channel and spend one (inferred).
- **Berserk** (`InstanceSessionPoe2.RageGems.cs`): 40 to 59 % increased effect of Rage; and each minute, 6 % of the maximum life for each
  Rage held (client `0x1427bf240`) while the loss of Rage is held off or there is none (`virtual_not_losing_rage`, `0x1427d6be0`).
- **Eternal Rage**: 15 to 300 Rage regenerated a minute. A point regenerated holds the loss off as any gain does (inferred: level 1
  gives one every 4 s, the pause's length; else level 20 would only balance the loss of 300 a minute).
- **Cooldowns of second skills**: of those used by hand only Blink (4.5 to 2.5 s, from its contact, which is its start), Grim Resurrection
  (1 s, from its contact: a use cut before it costs none) and Convalescence (30 s, from its end) have one in the data; Iron Ward's and
  Plague Bearer's novas and the banners have none. `UseHandSkill` spends whatever the data has at the clip's marker.
- **Spirits of Solerai** (`InstanceSessionPoe2.Solerai.cs`): each fire spell used brings one spirit for 12 s, 6 to 9 at a time. It casts
  the player's own `SpiritsOfSoleraiSpell` at the gem's level once a second.
- **Projected Mirage** (`InstanceSessionPoe2.Mirage.cs`): Mirage Deadeye with a dodge roll as its trigger, 5.05 to 6 s, 30 % less damage.
  Both spawns are in cooldown group 66 and share its 10 s. Which attacks they use is their supports' AllowedActiveSkillTypes.

Spirit gems still without an effect, and what each needs first (their record names no cost, they reserve nothing):

- darkness: Cloak of Darkness, Grim Bargain;
- animal form: Savage Fury (which one it forces is not known: the client's `0x141dc3270` takes it from the weapon set's entry in the
  Actor; its use needs one Fury, `0x141dc3160`), Feral Invocation;
- minions: Wolf Pack, Rhoa Mount (riding);
- the unique item's Withering Presence (`UniqueWitheringPresencePlayer`).

## What the gem panel needs: skill ids and weapon sets

Two things the client's gem panel reads were wrong until 2026-12-09 (live: no numbers in the skills panel, no support
accepted by Spark). Both are derived from the client's code and not seen live since the fix.

**The skill id of a socketed gem.** The gem panel does not take a skill's id from the Actor. It composes the id from
the gem's place and looks it up in the Actor's skills:

- Composer `0x141ec6290(place, k)`, for inventory `0x3e` (the skill slots, Inventories row 62):
  `id = ((0xffff8500 | x) << 16) | k << 12 | (socket + 1) << 8`, so `0x85000000 | slot << 16` for the gem in a slot.
  The top three bits `100` are the class of the skills that come from an item.
  `k` numbers a gem's further skills (`0x140a83f90` tries 1 to 3); bits 8 to 11 are a gem socketed in the gem.
- Decoder `0x141ec6190`: `(id >> 16 & 0xfc0) == 0x500` is inventory `0x3e`, `x = id >> 16 & 0x3f`.
  The Actor's record reader tests the same bits (`0x14219a85b`).
- Lookup `0x140a83a20` → `0x141e96a20` → `0x141e96c40`: for class `100` it masks the low byte, and takes the first
  skill whose low byte is 0 (`0x141e96dc8`), else the one of the Actor's weapon set (low byte `0x40 | set`).
- Users: the slot widgets (`0x140a63210`, `0x140a62730`), the skill detail panel (`0x140a7b6a0`, whose stat sections
  `0x140a867b0` skip a null skill), the binding popup (`0x140a7b030`).

The server numbered the gems' skills `0x112 + slot`, so every lookup returned null and the panel had no skill to read
stats from. `InstanceGemsPoe2.GemSkillId` now gives the composed id (low byte 0); `SlotOf` reads it back.
The client sorts the Actor's skills by id itself when it reads them (`0x14219b61a`), so the list's order is free.
The saved skill bar keeps 24 bits per id, so a gem's skill is saved as `0x112 + slot` (the server's own encoding,
`InstanceSessionPoe2.SavedSkillId`); old characters load unchanged.
`Game_POE2_GEM_SKILL_IDS=0` sends the old ids, for a live comparison.

Consequences of the class that the server does not handle yet:

- The record reader gives a skill-slot skill its enabled flag (skill `+0x190`) from `0x141e9b870(slot)`:
  slots 0 to 8 are enabled, 9 to 11 need `slot - 9 < [skills + 0x1a8]`, 12 to 14 need an inventory in the list at
  `[skills + 0x190]`. What fills those two is not traced, so a gem in slots 9 to 14 reads as disabled.
- Whether the official server also sends one instance per weapon set (low byte `0x40 | set`) is not known.
- The slot widget (`0x140a63980`) clears a weapon set from the gem's mask when the skill's skill list entry (`0x66`,
  found by the same id) has neither byte `+7 + set` nor bit `set` of byte `+6` (the looked-up record starts at the
  entry's `+4`: they are the switch `+0xb` and the weapon sets `+0xa`, see below). With all three cleared the widget lists "Skill requirements not met" reasons (`0x14049e9b0`).

**The usable weapon sets of a gem item.** PoE2's SkillGem item component (read `0x1421f7690`) is 16 bytes:
i32 experience, u32 (`+0x34`), u32 (`+0x30`), u8 flags (`+0x10`), u8 (`+0x38`), u16.
The u16 (`+0x12`) is the monster in a "Companion" or "Spectre" gem, its MonsterVarieties HASH16; 1.0's setter `0x14290ba20`
looks it up in SpectreOverrides and keeps what it is summoned as at `+0x14`.
The byte at `+0x38` is a mask of weapon sets, bit n for set n:

- the client's own constructor of the component sets it to 7 (`0x1421f67d5`);
- the panel shows the gem by `1 << current set & byte` (`0x140a5f97e`), and clears from the byte the sets whose
  weapon the skill cannot use (`0x140a638e6`, `0x140a95889` with `0x140a84770`); with no set left it titles its list
  "Skill requirements not met:" (ClientStrings row 7451, `0x140a95923`);
- the socket check `0x141d033e0` (hover `0x140aa53d0` → `0x140aa5310`) calls `0x141e0a860` for a host gem in the
  skill slots (`0x141d04c05`), which fails first of all when the byte is 0 (`0x141e0a92e`).

The server sent 0, so every support was refused for every skill gem. `Item.GemWeaponSets` is now 7 for every gem.
The player's choice per skill (the boxes "Used with weapon set N") is not in the gem but in its skill list entry, `+0xa`,
bit n for set n (`0x142522ae0` writes it, the client sends the entry as C→S `0x67`); a persistent skill's boxes write its
switch instead. The panel (1.0: `0x140be04f0`) takes a set out of the gem's mask when the entry has neither, and when the skill
fails the weapon check for that set (`0x140bf9270`); with none left it says "Not usable with current Weapon Set settings" (ClientStrings
row 8646) and disables the icon. The server sent 0 until 2026-12-25: no active skill could be bound by a click on it, and a herald
switched off there could not be switched on again. It sends 7 now (`InstanceProtocolPoe2.AllWeaponSets`; inferred, what the
official server sends is not known) and saves the sets the player takes out, as `slot << 8 | sets << 3` among the skill
switches.

**A skill kept to a set swaps to it when it is used** (static, 1.0). The skill panel reads the choice (`0x140bdfe30`, `0x140bef3b0`,
`0x140bf8500`, `0x140dfef00`), and the skill bar where a skill has one record per set (`0x142522df0` → `0x14229f650`). A use (`0x1401e3710` → `0x1424f4690`) sends the skill's id and nothing before it, and the client's own swap
message (wire `0x10c`, `0x1424f9db0`) comes from the swap key, the inventory's tabs and the panel only. So the server swaps: `0x1d5`, hands,
skills and stats, then the action (`InstanceSessionPoe2.SkillSets.cs`; on by default since the client was seen doing it, 2026-12-27; `Game_POE2_SKILL_SET_SWAP=0` turns it off).
The set in hand stays when the skill can be used there, as the client's lookup `0x14229f7c0` prefers it; else the lowest set that is ticked and
holds a weapon for the skill (the order is ours). The client sends no use of a skill that is grey, and it tests the weapon of the
hands the skill's **record** names: the low six bits of the source byte (`+0xdc`) pick one of the Actor's three hand records (`0x1422a0f10`,
`+0x2e0` + 0x28 × set; the result is `+0x1b8`). With the source of the set in hand an attack for the other set's weapon was grey and its key sent
nothing, while a spell, which asks for no weapon, was sent and swapped (both live 2026-12-27). So with the switch on, the record of a skill
that swaps is made with the hands, passives and source byte of the set it swaps to, whatever set is in hand, and goes out again when its boxes
change. Not yet seen in the client. The client swaps by itself only between two actions (`0x142216f30` asks the Actor's
`+0x2b0` bit 1), and told to swap during one it writes "Actor::OnCurrentWeaponSetChanged( {} ) called while performing an action; this may
indicate desync" and ends the action itself (`0x142217430`; seven times live 2026-12-26). So a use that swaps never cuts the action in progress: it
waits for its end and 50 ms more, without the queue's 400 ms limit (both ours), and a held skill's next swing does the same. A use the
server refuses for its cost does not swap. A swap by the key during an action still goes out at once.
Twice live the line also came 2.9 s after an Earthshatter that had long ended here, with a character who had stood still since; after a walk it did not. Inferred:
the client's action (`SpikeSlam`, update `0x141e7e8c0`) goes on while it opens fissures and counts down a timer (`+0x5a0` states 2 and 3), and
walking ends it. When exactly it ends was not found. The client could also hold one record per set (skill id | 0x40 | set; the lookup takes a record without
a set before any other): whether the official server sends those is not known. This server does for crossbow ammunition, with the switch below.

**The CrossbowManager** (1.0.1, static). The bolts live in an object task (`0x873`) that the client looks up and never makes itself. Until
2026-12-28 the server did not send it, and none of 80 shots of any ammunition gem was played: the shot's cost check (`0x141cf23a0`) answers 7 without the
task. The loading action always played, as its check (`0x141c8e6f0`) refuses a full clip only when the task is there. The server now adds it
once the player has an ammunition's record (`InstanceTasksPoe2.AddCrossbow`, `Game_POE2_CROSSBOW_MANAGER`, on), with nothing loaded, as a character
enters an area here. The client takes the bolts of its shots by itself, at their contact. A reload it plays does not fill its clip: the first
loading of a slot's ammunition stays with the character as an action (state `+0x510`), a later one finds it and, being a reload, ends before the filling
(`0x141c8eeb8`-`0x141c8f1c9`), and the filling itself (`0x142287320`) asks not to be a client. Seen in the lab on 2026-12-28: Armour Piercing shot its first
clip and Hailstorm and Stormblast, which gain bolts by themselves, went on, while every shot after a played reload was accepted and dropped at once (animation
0). The server tells the count by the manager's updates (`0x141950610`): kind 10 sets a shot's bolts, sent at each load's contact, for each bolt gained and for a
bolt a shot kept, never between a shot's start and its contact (`BoltsTick`); kind 2 takes a clip away when another gem comes into the slot, whose shot has
the same id. Kind 3 fills all, 6 adds to all, 11 switches; those are not used. The updates are not seen in the client yet.

**Ammunition per weapon set** (static, 1.0). The CrossbowManager keeps an active and a previous ammunition for each set, by the low six bits of
the skill's id (`0x14211e350`), and the clips by the whole id. With `Game_POE2_AMMO_PER_SET` (on; its repair of 2026-12-27 has not been seen in the client) the server sends an
ammunition gem and its shot once for each set that holds a crossbow, with that set's values and source byte, and no plain record, which the
client's lookup would take first. Each set then has its own ammunition and clips, a use names its set and swaps to it, and ammunition left for
another one fills only within its set (`InstanceSessionPoe2.AmmunitionSets.cs`). Without the switch one ammunition serves both sets.
An ammunition put in a slot that held another gem takes that gem's record away: it has the slot's plain id, which the lookup takes first. It stayed until then, so in the
film of 2026-12-27 a key was grey over the old gem and sent nothing, and the other named the plain id. The repair is not seen yet.
The support compatibility itself (`0x1426aa8d0`, the skill types of GrantedEffects) reads the items' data only and
matches `SupportsPoe2.CanSupport`.
After that byte `0x141e0a860` and `0x141d033e0` still check the gem's level requirement against the player's level,
the attribute requirements and Spirit; those were not reached live before.

## The Lightning Arrow Deadeye's skills

What the tests' preset (`tests/GameServer.Core.Tests/Data/Presets/lightning-deadeye.json`) uses. Durations and numbers come from the 1.0 gem data.

| Skill | On the server | Not there, or ours |
|---|---|---|
| Lightning Arrow | the arrow, then beams from the monster hit to those near it, rods first | the nearest target first is ours; the beams' chains are in the record as `unscaled_number_of_chains_for_beams_from_modifiers` (`0x4ebd`, client `0x141d78c70`; `Game_POE2_BEAM_CHAINS=0` leaves them out), not seen in the client yet; see "Lightning Arrow's beams in the client" below |
| Lightning Rod | rods that stay, up to their limit, and burst again when a beam or a chaining-lightning arrow strikes them (`LightningRod.ot`: other projectiles fly through; `Game_POE2_ROD_STOPS_ARROWS=0`: all do); an arrow that strikes a rod can fork and chain there as from a monster (client `0x141d04b70` asks a fork only for a struck object; that chaining does the same is ours); a struck rod shows the hit, charges and bursts 4 frames after the strike with an effect of its own, and nothing strikes it while it charges (recorded on the official server, 28 Dec, 1.0.1: 1,218 strikes on 210 rods; `Game_POE2_ROD_STRIKES`); each rod's object carries the task `0xac4e` that attaches the quiver's arrow (`SkillObjectPoe2`), not seen in the client yet | where the arrows after the first land within the radius is ours |
| Tornado Shot | the tornado (more projectiles, added or rolled, come down on the spiral of the secondary radius as Blazing Vortex's do, `0x141d78a10`, `0x141d77ad0`), its copies of projectiles that hit it, Hinder; the client draws the copies itself when the object has the stats `0x4c91`-`0x4c94`, and the server turns its ring by the same roll (`TornadoTurn`); not seen in the client yet | its damage interval, 0.2 s, is ours; a shot at the ground (Electrocuting Arrow, Freezing Salvo) is an area where it lands and is not taken in, not compared with the client |
| Bow Shot | the bow's own attack (`WeaponAttackId`), not a gem in a slot; it has its gem's effects (`GemOf`: the mirage, tailwind, the hits' triggers), at the level of the record the bow grants, and no supports | the chance for an additional projectile is not in its record, so neither side rolls it |
| Electrocuting Arrow | the debuff with 20 % extra lightning for every attack's hit on that monster (before the increases), taken off when the monster is electrocuted | |
| Voltaic Mark | needs a monster; more electrocution build-up; when the monster is electrocuted, extra lightning damage for a time; marking another monster takes that away, marking the same one does not (the text's "another target") | |
| Herald of Thunder | killing a shocked monster makes the next attack hits release bolts, one for each release, at the monster struck, with the sounds of arming, turning on and off (recorded on the official server, 28 Dec, 1.0.1; `Game_POE2_ONE_THUNDER_BOLT`) | when exactly the sound of turning off comes |
| Living Lightning (support) | lightning hits of the supported skill summon it, by its cooldown, stored uses, limit and duration; three Living Bolts, chaining, at the skill's level: an attack's with the player's weapon (`LivingLightningZapAttack`), a spell's a spell of its own damage that has no critical chance (`LivingLightningZapSpell`); then it is gone | it appears at the monster struck, and starts after 0.3 s: ours |
| Mirage Deadeye | the mirage fires its own socketed attack | shown as a copy of the player, not `RangerFourMirage`; it stands where the arrow was fired and takes the nearest monster: both ours. Its rate is the socketed attack's (preset: 0.327 s), and one Lightning Arrow of it reaches up to 13 monsters (4 beams, 2 chains each) |
| War Banner | its Glory, the client's holder of it, and the gem's second skill, which places the banner ("Glory" below); its standard, buff and Glory seen in the client (2026-12-26) | monster Power by type; the banner stands from the use's start, not from its action's contact |
| Tailwind, Wind Dancer | stages, their stats | |
| Gale Force | the hit that spends Wind Dancer's stages deals its area damage, with more damage, area and knockback for each stage | the client is told to run its action (0x1f9 with the stages as data, `0x141fe1250`), which draws the wave; `Game_POE2_GALE_ACTION=0` leaves it out; not seen in the client yet |
| Maim, Knockback | 30 % slower and 15 % less evasion for 4 s; the client pushes by the hit message, the server's monster goes to the same place (`Poe2Knockback`, client `0x14222f400`), of attacks and spells; with `generic_knockback_+%_final_at_min/max_distance` (Ice Nova, Wind Blast, Whirling Slash) it changes by the squared distance over the squared `generic_knockback_distance_limit` (`0x141c139e0`), and without those two the limit does nothing | a wall ends the push: ours |
| Gem quality | its stats (`GrantedEffectQualityStats`) on the skill, saved, on the gem item; area that a quality gives counts for the gem's own radius (`SupportsPoe2.OwnArea`, `Game_POE2_QUALITY_AREA`), a further use for its cooldown, and what it gives the player as long as the gem is on goes to her, and life to the Shades its skill makes (`InstanceSessionPoe2.QualityGifts.cs`, `Game_POE2_QUALITY_GIFTS`) | whether the client's tooltip counts it; no support gem has a quality stat in 1.0 |

Rods and tornados are client objects (`SkillObjectPoe2.cs`), sent as the client's reader wants them but not yet
seen in a real client. `Game_POE2_SKILL_OBJECTS=0` leaves them out, `Game_POE2_HIT_TRIGGERS=0` Living Lightning, Gale Force, Knockback and Maim.
A banner's standard is NOT the server's to send: its type is `no_serialise`, and the client's PlaceBanner action (ActionTypes 668, `0xf468`) makes
it with the ring of its area. The action's contact (`0x141fb77b0`) detaches a copy that places both (`0x1417867d0`) and keeps them until it ends
(`0x1417864d0`); it has no time of its own, so the server ends it with `0x30e` (skill, sequence, clone 2, no data; `0x1415faf40`) when the banner's time is over
or another one takes its place. Until 2026-12-26 the server sent a second standard and removed that one, and the client's stayed for good (lab). Seen in the client since: the standard goes about 10 s after it was planted, and when the next one is planted.
They need `gems.py`, `mods.py`, `quests.py` and `monster_varieties.py` run again (`gems.json` "triggered" and "quality").

**Lightning Arrow's beams in the client** (static, 1.0). The hit message does not start them: the client's own arrow does,
when it touches a monster (`0x141cfa280`), also one it pierces, or ends (`0x141cf8ad0`), through `0x141d03d10` and the
action's impact `0x141f8c060`. That reads `lightning_arrow_maximum_number_of_extra_targets`, turns to the arc's stat set
(its list takes what it lacks from the skill's own, `0x142574642`) and looks for monsters within
`active_skill_area_of_effect_radius` (`0x141f9b8a0`). Each found one gets a beam (`0x141f8cc50`); the beams left over go
to random points on the ground (`0x141f8d030`). A target without life is passed over (`0x141fa18a0`).
A beam takes 0.0775 s to its target, near or far (the "contact" event of `arc_beam.ao`, timer +0x7c8); only then does the
client count the target as struck and look for the next one (`0x141f8c400`). The server's beams strike and go on at the
same times (`BeamSeconds`), so a pack that dies of them is still alive when the client's arrow looks for targets;
`Game_POE2_BEAM_TIME=0` strikes all at once, as before.

**The client rolls an attack projectile's hit itself.** On touching a monster it takes the accuracy of the skill's record
(`main_hand_accuracy_rating` 0x11b, `0x142314e40`), the target's evasion and the chance `0x142b94d50`, and runs the
target's counter (`0x142315620`; Stats +0x1b0). A miss flies on through the monster: no impact, no beams, no chain. We
sent no accuracy, so the chance was 5 %: 10 of 10 rolls missed, plain Bow Shot's too (live on b38cdc9f, 2026-12-25), while
the server dealt the hits. Beams did go to Lightning Rods, which are struck without that roll, and spells roll nothing
(Fireball 6 of 6). `WithAccuracy` puts the player's accuracy and its loss over distance (0x3d4e) into the hand's stats, so
every gem's attack and the mirage's carry them; `Game_POE2_RECORD_ACCURACY=0` leaves them out. With it 46 of 46 rolls hit,
the impacts have their monster and the beams jump (live on f541a77b, 2026-12-25; before: 0 of 26 impacts).

**A monster's evasion** (`0x14282b0f0`) is not DefaultMonsterStats' column alone: start = 18 + 6 × level, plus start × 2 ×
its MonsterTypes Evasion %, times 1.0075^level cut to whole percents (`Poe2Monsters.Evasion`; read live: 1802, 1981, 660).
The share is `evasionRatio` in `monster-varieties*.json`, written by `monster_varieties.py`.

**The client rolls each attack itself**, and the server cannot follow it in a fight. Each target has a counter in the client, to
which every roll adds the chance in whole percents; 100 is a hit and takes 100 off. After 100 of the client's updates (3.33 s)
without a roll it starts anew at one minimal-standard step of target id × 436 + the action's sequence, mod 100; 26 rolls in a
row and ten fresh starts were computed right. The server does not use this. Built and measured on 99c4c110 (the branch
`fix/hit-rolls-merged`, kept, not merged; MapCrypt, packs, 170 s each, monsters that had not chased): the outcomes differed in
655 of 1328 pairs with the shared roll and in 272 of 610 without. Chance and evasion agreed (56 %, 3810). All attackers of a
target share its counter, so one roll on one side alone, or two in another order, shifts all after it, and in a crowd the
counter never starts anew.

The client reckons no evasion for the player: it rolls with the `evasion_rating` it was sent, so the final value has to go out
(`InstanceSessionPoe2.SheetDefences.cs`), and at once when a stage of Wind Dancer comes or goes (`SheetDefencesNow`). Live with
Wind Dancer the evasion still differed at 167 of 345 rolls, 51 of them doubtful in the trace; why is open.

Also different at the player: after a chase of at least 2 s two archers' attacks came 0.6 to 1.0 s later in the client, for
their whole fight (open; each attack catches up about 17 ms). And one archer's ten arrows struck in the client and never here:
it stood behind cells that stop projectiles (MapCrypt seed 1, from (724, 624) at (708, 578)), and our arrow started among them,
a fixed 30 units ahead. It now starts at the contact position of the monster's clip, 75 units ahead, beyond them; flown over
the generated level it arrives, and so do the arrows of two archers that hit before. Not seen live yet.

**When an arrow hits, on the server and in the client: nothing to correct** (live on f541a77b, 2026-12-25, plain Bow
Shot). The client's arrow touched 26 ms after the server's hit went out, on average (from 31 ms before to 75 ms after).
The client starts the action about 20 ms after our message leaves and runs in steps of about 33 ms, whose phase the
server cannot know; for monsters its contact came at the planned 675 ms on average, so the plan is right. A constant
added to the flight would be a guess. Limits: 8 shots, the monsters moved, and only two shots touched the intended one.
An earlier "80 ms" had counted the mirage's hits as the player's: both named the player, and the mirage numbers its own
actions from 0x8001 too. Its hits name the mirage now (`AttackUse.Actor`). Of the hits (0x1cd) in older logs, kind 0x11 is the
player's running action; 0x31 is a detached one, the mirage's or a late arrow of the player's.

**The arrow's art.** The client takes a skill's stats from the server's record only, never the flags of the skill's stat
set. It finds the arrow's art (`0x141d0f980`, a row of ArrowSpearOverride) by `has_modular_projectiles_enabled` (`0x4523`)
and `skill_can_fire_arrows` (`0x35b`); without them it finds null. Lightning Arrow's action goes on without the art. Tornado
Shot's contact (`0x141c966b0`) reads null + 8 at `0x141c96777`, and the client ended there twice (2026-12-24). So every
bow skill's record and the bow's own attack carry both (`Poe2SkillRecordStats.ArrowArt`), and Tornado Shot's also
`active_skill_secondary_area_of_effect_radius` (`0x42b9`), which the same function reads. With them the client plays it
(22 uses, 2026-12-25).

**What else the client reads without a check** (static, 1.0; test
`DeadeyeSkillsPoe2Tests.Every_skills_record_has_what_the_client_reads_without_a_check`, all player skills):

- Blazing Vortex has a tornado object of its own (`Game_POE2_VORTEX_OBJECT=0` shows Tornado Shot's instead); seen in the real client on
  2026-12-27 as burning whirls. A use drops eight (1 and `number_of_additional_projectiles` 7) and eight may stand: with one projectile
  more a ninth comes and the oldest goes. The ring of copied arrows has not been seen.
- The arrow's art, in six actions: Tornado Shot (and Blazing Vortex), Toxic Growth, Explosive Spear, Storm Lance, and the
  shots of Hailstorm Rounds and Stormblast Bolts. A spear is found by `skill_is_spear_skill` (`0x4522`, the flag of the
  type Spear), so the spear skills' records carry it; the crossbow shots' by `skill_is_crossbow_skill` (`0x4521`, the flag of the
  type CrossbowSkill), which their records carry too (`InstanceSessionPoe2.Ammunition.cs`; not seen in the client yet).
- A whole number division by a stat, in two: Temper Weapon by `imbue_weapon_max_exerts` (`0x1417015ef`) and Thrashing Vines
  by `awakened_forest_spawn_vines_per_X%_cast_time` (`0x1417473e5`). Both are in the records (`Divisors`).
- A loop that adds a stat to a timer until the timer is above 0: with 0 in the record it never ends (the client's log: "Deadlock detected with
  timeout 15000ms; running graph nodes: Simulation"). Storm Lance's lodged spear by `overcharged_spear_base_frequency_ms` (1.0.1: `0x141fa92b0`)
  and `overcharged_spear_detonated_duration_ms` over `overcharged_spear_detonate_number_of_beams` (`0x141fa81f0`); its record lacked them, so
  it hung whoever threw it, player or mirage. Firestorm and Icestorm (`fire_storm_fireball_delay_ms`, `0x141e2b410`) and Byrnabas' tornadoes
  (`archon_of_chayula_tornado_attack_interval_ms`, `0x141e64c20`) have theirs. The other loops of this form also end by a count. The rogue
  exiles' Storm Lance and Firestorm, which the server does not send, would need the same
  (`SkillLimitStatsPoe2Tests.A_record_tells_the_step_its_actions_loop_waits_for`).
- Not covered: 55 passive and meta actions whose code was not resolved, and calls more than three deep. Nothing but Tornado
  Shot has been seen in the client.

**One use of Lightning Rod** with the Deadeye preset leaves its own arrow, two of Multishot II and one of Endless Munitions,
and one more when the 82 % chance (50 for bows from the tree, 32 from the gloves) is rolled. The client rolls it from the
action's sequence and the caster, and the server from the same two.

**An action's sequence.** Each action the server starts, the player's too, has a number of its own (`StartPlayerAction`,
`NextActionSequence`: `0x8001`, `0x8002` ...; GGG's server counts one monster's the same way). The client seeds every roll of
the action with it: extra projectiles, a release's direction, a tornado's ring, Spark's path, which hand swings. Until
2026-12-25 all of the player's carried `0xffff`, so each roll fell the same way every time. The client tests only whether the
number is below zero (`0x142533673`, `0x1425336f0`, `0x14253372b`, `0x14221fdcd`, `0x14198a0e6`, `0x142211013`), or is 0, and compares it with
the one that a hit (0x1cd), a re-aim (0x1cb) or a channel's end (0x1cc) names; these name the action the client plays now.

## Glory

`InstanceSessionPoe2.Glory.cs`, switch `Game_POE2_GLORY` (on); tests `GloryPoe2Tests`. Only War Banner has it so far; Defiance and Dread
Banner have the same two effects.

- **Two skills in one gem** (GemEffects row 652): `WarBannerReservationPlayer` is switched on, `WarBannerPlayer` is the one
  the player uses (`gems.json` "triggered"). It goes to the client as the gem's further skill (id bit 12, as Gale Force's)
  and takes the reservation's place on the bar.
- **Gain** (KeywordPopups Glory and Power, the effect's constant stats): an attack's hit gives the monster's Power, once
  every 0.5 s per monster: normal 1, magic 2, rare 5, unique 20 and half of that for this skill, so 10. The banner needs
  100. After 15 s without a gain 2 a second are lost. A unique alone fills it in about 5 s; a pack that dies does not.
- **The client** keeps the amounts in an object task (`0xb6a6`, messages 0x2ff and 0x300, `InstanceTasksPoe2`), with an entry for
  each skill whose record has `virtual_amount_of_glory_required`. A new record sets its entry to 0, so the server sends the
  amount again after every change of the skills. Its check of the skill (`0x141c1a7e0`) then
  darkens the icon. The client still sends the use; the server ignores it ("A use that is refused" below).
- **An action's own frame** (2026-12-28): the client asks for the Glory again once it has read the action's whole frame (`0x141c2b490`)
  and drops the action without a word when it has not enough. So that frame never tells what the action spent; that comes with the next one,
  as a cost does. If the last gain has not been told yet, it goes out before the action. Seen: none of 16 uses was
  played, 15 whose Glory was filled 4 to 25 ms before and not told, one whose spending went out in the action's own batch. The same holds for
  the skill's record: a new one empties the client's holder, so a frame that brings the banner's own record tells its Glory once more behind
  it (`GloryEmptied`), and a record that did not change is not sent. Seen: 19 of 21 banners placed with their record in the frame had no
  animation. Neither repair is seen in the client yet.
- **Open**: the Power of single monster types (0.5 to 3; every type counts as 1), the passives on using or losing Glory.

## A use that is refused

The server sends no answer, and the client expects none for mana, life and cooldown: its handler of the key press
(`0x140196f30`, build 27491293) asks its own cost check (`0x14229d940`) and its own cooldowns, and has the character say the
line (CharacterAudioEvents):

| Why | The client plays |
|---|---|
| Not enough mana (code 1) | `NoMana` |
| Not enough life (codes 2 and 9) | `NoLife` |
| On cooldown (from the record's cooldown, `SkillCooldownPoe2.RecordStats`) | `Cooldown` |
| Any other code: Glory, charges, conditions | nothing |

The server's log has one line a second for such a use (`InstanceSessionPoe2.RefusedUses.cs`), and one for a persistent skill that cannot be on:
`refused: Contagion level 20 0x86000000: level needs 90, has 88`. Before "needs" stands what is short: level, support, attribute, form, glory,
charges, combo, weapon, cooldown, cost or spirit. A use refused for another reason has no line.

The client also drops an action the server starts when the action's own start check fails (build 27643583: the queue `0x14221f0c0` asks the
action's virtual +0x230): Raise Zombie (`0x141d99a60`) and Profane Ritual (`0x141c82290`) without a corpse at the aim (a Power Charge will do for
the zombie), an ammunition gem's shot without bolts ("Ammunition per weapon set"), a command without a minion that can obey (`0x141c8d020`). The server refuses such a use of the first two, of an offering without a
skeleton and of Bind Spectre without a fitting corpse: no cast, no cost. **Open**: the client was seen to drop the offerings' action with a
skeleton there too (2026-12-28; spike and buff come); which part of the check (`0x141c297d0`, `0x141dbe310`) refuses it is not known.

Whether a body can be used is the last byte of its creation's Life (reader `0x1421fa3f0`): bit 0 `corpse_usable`, bit 1
`prevent_corpse_sinking`, both from the type's `.ot`, bit 2 a state of its own. The check of a corpse (`0x1421fb0b0`) asks bit 0. The server sent 0
for every monster until 2026-12-28, so the client dropped every Raise Zombie and Profane Ritual at a corpse. Now it sends the type's
(`corpseUnusable`, `corpseStays` in monster-varieties*.json; a file without them counts as usable), and 0 for unique monsters and the player's
minions. Not seen in the client yet.

**Open**: the repairs of 2026-12-28 to Eclipse, Weaver's Trap, both novas, Devour and what stood before Contingency Plan are read from the client's
code and not seen in it yet. Emergency Reload is of type Instant: the client took it (2 of 2) and did not make it the current action, so an animation
there is not to be expected. It holds for every skill of that type: the type's stat is `base_skill_is_instant` (ActiveSkillType, FlagStat), of which
the client makes `skill_is_instant` unless the skill is channelled (`0x1427d8d40`), and for such a skill it starts no action at the server's `0x1c8`
(`0x142547184`). So the server answers one at once during another action, which goes on with its hits, its form and its sequence, and a use that
waits goes on waiting (`IsInstant`). It is so with Emergency Reload, Unbound Avatar, Pinnacle of Power and Eternal March; not seen in the client
during another action yet.

**No hand for it** (`HandsRefuse`, `Game_POE2_HANDS_NEEDED`): a cry, a shape or any other skill with a weapon or shield in its data is refused without it, not only an attack.
Fortifying Cry without a shield does nothing. **No use left** (`SkillCooldownPoe2.NoUses`, `Game_POE2_NO_USES`): Multitrap on a trap with one use
("This can cause the Skill to become unusable if it has no Cooldown uses"); its record still says one.

So War Banner without the Glory says nothing in this handler; its icon is dark, and the skill's tooltip has the text
"[Skill can't be used]" (ClientStrings `SkillPopupDoesNotSatisfyUsageConditions`). Read from the client's code, not yet heard
live. Open: one more place plays a line by its name (`0x142535a10`); what calls it is not traced, so a message of the
server that does is not ruled out.

A gem that is no attack and that nothing on the server plays (`ActsOnly`, `InstanceSessionPoe2.SkillEngine.cs`: a buff, a link, a movement without
code of its own) does its action, cost and cooldown and nothing else, and asks for its weapon as the others do. Its record carries the hand's stats,
so without the rule it hit as the weapon would. A gem without skill types keeps the weapon's hit. Inferred: one of type `Instant` runs beside the action
in progress.

## The player's attack speed

An attack's time on the server and the speed in its record come from one place (`GemCombat`): the gem level's multiplier, the
supports' and the player's increased and more attack speed. Until 2026-12-25 the server's own clock left out both kinds of
speed, so the client played the attack at its full rate and every second press came to nothing. A melee
default attack is its gem's like any other ([below](#the-hands-own-attack)); a bow's and a crossbow's take the player's
increases (`PlainAttackSpeed`), in the record too.

The client works out every skill's time from the record alone, so whatever changes the server's clock has to be in it
(`AttackEffectsPoe2Tests.Every_skill_takes_the_time_its_record_tells_the_client`, all skills at three speeds):
- the player's cooldown recovery, in every record that is built (`PlayerCooldownRecovery`);
- cast speed as the character's only skill stat (`Poe2PassiveStats.ChangesSkills`), and for the spell a weapon grants;
- a spell without a server behaviour holds the next action for its cast time, not for the weapon's.

A skill that is neither an attack nor a spell has a time of its own in GrantedEffects, which counts and not the weapon's (`Game_POE2_OWN_USE_TIME`).

Open: a crossbow's load takes no speed on the server (the client's scaling is not traced), Pain Offering speeds minions up
on the server only, minions' own attack speed from supports is read by neither side, and the raised shield is held for its
shortest channel time.

## The hands' own attack

Mace Strike, Quarterstaff Strike, Punch and the others are skill gems without an item. The client's table
CharacterMeleeSkills says which one a character has by the wieldable class in the main and in the off hand (0: empty, 30:
anything else; a row naming the off hand goes first). gems.py writes it as `weaponAttacks`, `Poe2Gems.WeaponAttack` reads it,
and `Poe2StartingSkills.For` grants the record at the highest level whose required character level (`requiredLevels`) is reached
(1, 2, 3, 4, 5 from character level 1, 3, 6, 10, 14: recorded on the official server, 28 Dec, 1.0.1; `Game_POE2_PLAIN_ATTACK_LEVELS`).
At level 20 of the skill, from character level 90, they deal 312 % of the weapon (Crossbow Shot 362 %, Spear Throw 390 %); a skill that deals a share
of the weapon's damage does not take it from there. Tests ask `PlainAttackPoe2` for the share, which reads it from gems.json by itself:

| Hands | Attack | What differs |
|---|---|---|
| Two maces, one- or two-handed | `MeleeMaceMacePlayer` | 30 % more attack speed; the hands take turns |
| One mace, with a shield or nothing | `Melee1HMacePlayer`, `Melee2HMacePlayer` | |
| Sword alone, with a shield, two swords | `Melee1HSwordPlayer`, `MeleeSwordShieldPlayer`, `MeleeSwordSwordPlayer` | |
| Spear alone, with anything in the off hand | `MeleeSpearPlayer`, `MeleeSpearOffHandPlayer` | alone: 4 more range |
| Two axes, claws, daggers | `MeleeAxeAxePlayer`, `MeleeClawClawPlayer`, `MeleeDaggerDaggerPlayer` | |
| Quarterstaff, flail | `MeleeQuarterstaffPlayer`, `MeleeFlailPlayer` | |
| Bare hands | `MeleeUnarmedPlayer` | |
| Trap tool | `ShrapnelTrapThrowPlayer` | a throw ("Thrown traps"); the item table has no attack for it |
| A talisman | `BearMaulPlayer`, `WolfShredPlayer` or `WyvernRendPlayer` | by the form chosen for its weapon set ("Animal forms"); the table itself names `MeleeUnarmedPlayer` |

`GemOf` gives that gem for a melee attack (`DefaultStrike`), so the hits, speed, ailments, Combo, bells and the player's
modifiers of Strikes and Melee Skills go the way of every other gem; no support is ever in it. A bow's and a crossbow's own
attack stay on their earlier path. Ours: Default Attack used with a weapon in hand counts as that weapon's attack, because the
client's own row for it (`MeleePlayer`) is typed as a shot and a strike in one. Open: what GoldInherentSkillPricesPerLevel's prices
are for (the official server raised the level by itself), and an attack with the off hand's weapon
alone, for which the table has rows and the server uses Punch. Tests: `DefaultAttackPoe2Tests`.

## The player's own hit stats

`Poe2HitStats` (numbers) and `InstanceSessionPoe2.HitStats.cs`, switch `Game_POE2_HIT_STATS` (on); tests `HitStatsPoe2Tests`.

- **In**: chance of shock, ignite, bleed and poison, freeze and electrocution build-up; how long ignite, shock and chill last;
  stun build-up; the player's freeze threshold; movement speed while the player has energy shield; physical damage taken
  as a random element; thorns.
- **Thorns** answer a monster's melee attack that is not evaded. A blocked one counts too. Damage as the client's damage
  model makes it: no attack increase counts. Not in: critical hits, increases with a condition, thorns from armour or life,
  boss script hits (the server does not know which are melee). No hit message is sent for them, only the life.
- **"Enemies in your Storms" resistance** (`enemies_in_your_storms_have_resist_all_elements_%`, on the Deadeye's ring) is
  not in. A Storm is a skill with ActiveSkillType row 241; none of this build's skills has it, so it does nothing there.

## Skills with their own weapon values: shields

Some attacks bring the weapon values themselves (`gems.py` writes a set's `weapon` and `critical`, and a level's
`attackTimeMs`): the shield skills, the concoctions, Parry, Perfect Draw. `InstanceGemsPoe2.OwnHand` puts them in place of
the item's, for the record and for the hit.

- A shield skill needs a tower shield, a targe or a crest shield in the off hand. Its base damage is
  `off_hand_weapon_minimum/maximum_physical_damage` of the gem level, not the shield's nor the mace's: the flag
  `replace_off_hand_unarmed_attack_stats_with_shield_wieldable_type` makes the off hand count as one with weapon stats
  (client 0x1427cb1b0, 0x1426735b0). "Per 15 Armour on Shield" adds the value times the shield's armour, over 15, in whole
  points (0x142679764).
- Its time is `GrantedEffectsPerLevel.AttackTime` (Shield Charge 600 ms, Resonating Shield 800, Shield Wall 1000), the
  client's `active_skill_base_attack_time_override` (0x14229f15e, 0x142711390).
- Shield Wall (`InstanceSessionPoe2.WarriorWall.cs`, tests `WarriorWallPoe2Tests`): eleven segments of the type `ShieldBarricade` across the aim,
  6 s, two walls. A slam, a warcry or Shield Charge shatters the segments it reaches; each explodes over 160 degrees of the main radius and the
  secondary radius round it (`0x142043910`), at +100 % damage. Its middle is
  the contact event of the clip, 49.3 units ahead with every weapon (`0x14203dc10` asks `0x1420fe960`). Inferred: the places along it (Frost Wall's: 7 apart, two more every 40 ms), that the
  explosion goes away from the player (the client keeps the striker's side, `0x14203de00`; who reads it is not found), and that each explosion hits.
  A monster's swing takes life (36 at level 1, 12,714 at 20) from the segments in its reach on the side it strikes to; ShieldBarricade.ot is Frost
  Wall's base (blocking, pushiness_size 4, dies of a push), so a segment holds the small monsters and a large one walks through and breaks it.
  Broken by an enemy it deals the plain damage, 80 % less in its first half second. Inferred: a held monster strikes at the segment on its straight
  way. The client is sent each segment's object (Frost Wall's components and the state `triggered`; not seen in the real client yet). Open: whether they bar the player, whether a
  larger area widens the wall.

### A raised shield

`InstanceSessionPoe2.WarriorShields.cs`, tests `WarriorShieldsPoe2Tests`. Raise Shield, Resonating Shield and Shield Charge (skill type
ActiveBlock) block while their action lasts, by the one test of "Active block" (InstanceSessionPoe2.ActiveBlock.cs). Raise Shield let go within
`raise_shield_base_retaliation_duration_ms` of a block strikes back with a bash. Shield Charge runs until it meets an enemy;
it raises the shield for the attack's time (0.6 s by the attack speed; filmed: 0.536 s at 12 % more), begins to run the way it was aimed at the press
and then turns by at most 120 degrees a second to where the enemy it was used at stands now, used at the ground to the direction of its aim
(`0x14200dca0`, `0x14200c8b0`; `PlanCharge`). The cursor steers it while the key is held: in lockstep the client sends its re-aims (C→S `0x1a8`) and
turns only when the server answers S→C `0x1cb` with the new cell: to an enemy within 10 cells of it, else that way (`0x14200d1b0`; `SteerCharge`,
`Game_POE2_ACTION_STEER`; read in the client, not seen in it yet; that it takes the nearest of several is inferred). That it stops at a wall
instead of going round it is ours (the client searches a path 60 cells ahead every 100 ms, `0x14200e340`);
its end clip then moves him up to 216 units (19.9 cells) on in 750 ms, no further than the first body or wall (`RunOut`).
Whom he ran into is knocked back by `base_knockback_distance` 900 ("Knocks Back Enemies") without the `global_knockback` flag: the client
counts a hit with a distance of its own as one that knocks back (`0x141c91b9d`, `0x141ee1e6d`, Tempest Bell's). The end clip runs on after him.
The server does so for every skill with such a distance (the client's rule for the hit it is told of, `0x14221ca88`; that the official
server flags them all alike is inferred). The distance goes out as the hit's percent of 4 cells, as the skill's record lacks it.

## Thrown traps

`InstanceSessionPoe2.Traps.cs`. A trap's gem only throws (`base_deal_no_damage`); a second effect does the rest
(`ShrapnelTrapThrowPlayer` → `ShrapnelTrapPlayer`, gems.json "triggered"). The trap tool (`TrapTool`) is a two-handed weapon and
may drop: `UniqueStashTypes` does not disable Trap as it does Claw, Axe and Flail. It gives the throw of Shrapnel Trap as its own attack
(the client's `CharacterMeleeSkills` row for its class; every trap tool has the implicit `TrapImplicitDisplayShrapnelTrap1`), at level 1 as the
other weapons' attacks do (inferred). Not seen in the real client.

- The client makes the thrown trap itself (`BaseTrap.ot` is `no_serialise`); the server sends what it sets off, a triggered
  action (0x1f9) at the trap's cell. Before the first throw it sends the player's list of traps (object task 0xc9aa, empty),
  which the client's throw reads without a check. Freezing Trap seen live 2026-12-25: drawn in flight and on the ground, then it
  bursts.
- The 400 ms times one sum of `trap_arming_duration_+%` ("Trap Detonation Time") and the skill's detonation time, in whole ms (`0x142843156`).
- What the trap sets off is a skill of its own (type `TriggeredByTrap`): the critical chance and bonus with traps count for its hits, not
  for the throw.
- The throw (`throw_trap.geal`, motion 0x141c950c0): 120 cells a second under 220 % gravity, at least 2 cells far. Then
  GameConstants: armed after 400 ms, set off by a monster within 16 cells (0x1417bddb8 draws that stat as cells), at most 5
  lie, no expiry. That the 400 ms run from the landing, and that a sixth trap takes the oldest away, are our reading.
- The wave reaches a monster at the share 1 − (1 − t/T)³ of the radius (0x141db616b): T is 0.5 s for Fire, 0.6 s for
  Concussive, 0.8 s for Freezing (`wave_time_ms`, `nova_time_ms`); Shrapnel hits at once.
- Freezing Trap's small explosions lie where the client's do (0x141fd3b70): points of the table 0x1433d5110, turned by an
  angle rolled from the action's sequence and the detach index 1 (0x1425356c6); each goes off when the wave comes to it.
- Concussive Trap knocks back less with the distance: `generic_knockback_+%_final_at_min/max_distance`, by the squared
  distance over the squared limit (0x141c139e0). On a frozen monster it ends the freeze and explodes for the second set.
- **Controlled Hazard** adds its 3 s to the arming (`0x141ed1980`). **Delayed Reaction**: an enemy that is there when the trap is armed sets it
  off, a later one does not; else it goes off at the end of its duration, 2 s from then (its override, since no trap has one of its own).
- **Rearm**: the chance less 100 % for each time; under 100 % the client rolls 0 to 99 with the throw's sequence and the number of times it
  has rearmed (`0x141ed1150`), and the server takes the same roll. The trap plays `detonate_nondestructive_01` (233 ms, the trap model's
  rig.amd), then takes the 0.4 s of arming again (`0x141ed1897`); a trap in hand with a rearm time of its own (4 s: Lead Trap, Heavy Trap) takes that and
  its own chance. The passives' `hazard_rearm_surpassing_%_chance` is added. The supports act on thrown traps and on the
  hazard skills below; Conductive Runes' hazards are not done.
- **Hazard skills** (Spearfield, Bonespear Field, Fungal Terrain, Chayula's Grasp; `InstanceSessionPoe2.HazardFields.cs`): each hazard is a clone of the
  skill's action that the client makes itself, so the server sends nothing new and takes the same places by the same rolls. None has a fuse.
  A hazard is armed one tick (1/30 s; Chayula's Grasp 0.15 s) after it is there, its duration counts from then on and begins anew when it rearms. In its
  first half second it deals 80 % less.
  - Spears (`0x141e7c980`): six rings of a sixth of the radius each, 0.1 s apart, round a point 5 cells before the player; ceil(int(radius x 10 /
    `spear_wall_cm_per_spear`) / 7) a ring over 120 degrees (Bonespear Field 160), two tries each for a cell that is free and in sight.
  - Mushrooms (`0x141cedee0`, `0x141cef980`): points of the table 0x1433d5110 within 30 cells of the aim, turned by an angle of the sequence; all come
    within 0.73 s. A burst leaves a cloud of spores (tertiary radius, 4 s) and hinders.
  - Chayula's Grasp: one hand at the aim, set off within 15 units, bursting over 25 (`0x141dae690`); the damage gained as chaos per curse is added to the
    other gains (`0x142e29e80`), additional curses to its limit.
  - Inferred: clouds of one skill do not add up; Spearfield's 10 % is added to the maim's own slow; "increased Hazard Duration" lengthens all four.
  - The client counts, keeps and times its spears by the skill's record alone and works out no final from it (27643583: `0x141e8cd00`, `0x141e8da30`,
    `0x141ee0510`). So the record has `spear_wall_num_spears` (radius x 10 / `spear_wall_cm_per_spear`, `0x14280e1f0`), the limit, `skill_effect_duration`
    and the spear's own radius. A spear is a clone with the second set (`0x141e8d130`), whose list says 0 spears.
  - Seen live on 2026-12-28 and 29 (1.0.1, build 27643583, level 1 gems, no supports). Without those stats the client drew no spear in 51 uses, in the
    open or beside a wall, while the server's hazards went off. With them, one use of each skill in the open drew 18 of 18 spears on the server's cells
    (feet read by eye in the picture; one camera for both skills, 300 other rolls all fit worse), and the client went on normally.
  - Open: Bonespear Field's rings came up 0.1 s apart from about 0.65 to 1.15 s after the use, but the server counts them from the start of the swing and
    has them all by 0.5 s. The spears sank away from about 11 s and were gone by 12.5; the server ends them at 10.5. Not seen with the stats: a wall,
    a spear that goes off, the limit, other levels, supports. Fungal Terrain and Chayula's Grasp are not seen in a real client.
- **Calculated Traps**: no enemy sets such a trap off; a Detonator skill's area that covers it does, once it is armed (that the area
  decides is inferred). It takes every armed trap, sorts them by the throw's sequence and then the trap's number in it, and sets them off in
  that order in one tick (`0x1423e31d0`, `0x141e362b0`); as an Ambush (`skill_can_ambush`) the first three get the bonuses of "first / second /
  third trap triggered by breaking Stealth" (`0x1423e3ae0`).
- **Multitrap** gives a throw two traps more (`base_number_of_additional_traps_to_attempt_to_throw` 2), by the same rule as Contingency Plan (below): round the aim, each for a use of the cooldown.
- **Skitterbots**: the trap lands 14 cells ahead whatever the aim, and an enemy sets it off within 16 x 40 % = 6 cells (`0x14282eab8`, whole cells). Its
  legs are a monster of their own, Metadata/Monsters/Skitterbots/SkitterbotTrap: 46 cells a second, sight 70 cells (MinAgroRange). Inferred: it runs
  in a straight line at the nearest enemy from its landing on. The Skitterbot is not sent, so the client shows the trap lying where it landed.
- Electrocution Trap is a wave of 0.5 s whose hit electrocutes; Null Trap hits whoever is in the area at once and puts Grasp of
  Darkness on each (blind; when the monster dies or is immobilised within its 6 s, an explosion of 18 units); Poison Trap leaves
  a gas cloud (the shared one of `InstanceSessionPoe2.GasClouds.cs`); Cluster Trap throws 15 bombs, whose fuse of 3 s varies by a
  roll of each bomb (0x141f30f70) and which a Detonator sets off once they have lain 1.5 s. Its burst is drawn at the action's start
  (`GetOriginLocation`), which S→C 0x1f9 gives with flag 0x2000; without it, at the player.
  Grasp of Darkness's client action (`0x141fc8b70`) is a triggered one on the enemy; `0x30e` ends it with a raw float: above 0 it
  explodes at its target and ends (`0x141fc8770`), at 0 it only ends. On by default (`Game_POE2_ENGULF_ACTION`; in the films of 2026-12-27 the enemy died in the trap's own burst, which covered it). Its
  detach number 1 is the triggered actions' own (`0x1425356c6`).
- Detonate (0x141c5e600, 0x1423e3400): at its contact every armed trap goes off in the same frame, in the order thrown, with the
  gem's `machinations_*` damage and area; it needs one (0x141c7fa30). The client asks each trap for
  `traps_can_be_manually_triggered` (0x6e2c), which no table grants: that the server sends it to the player is our reading.
  Used from Stealth, all the detonations are Ambushing and have 2 % more damage for each Darkness (its text); that this expends the Darkness, as
  an attack's ambush does, is inferred. Without an armed trap it is refused and breaks no Stealth.
- **Chain Reaction**: a trap's damage is × (100 + `support_chain_reaction_damage_+%_final`) / 100 × (100 + the per-trap percent ×
  `trap_stealth_trigger_sequence_index`) / 100 (`0x14282ecef`). The traps that lie with an enemy on them when Stealth ends go off in one
  tick, in the order thrown (`0x141e362b0`), and those of a Detonate used from Stealth (`base_skill_can_ambush`) follow in the same
  count. Who writes the index is not in the client: that the first has 0 ("for each previous Trap"), that the count is one for all
  trap skills and that a trap set off later has none are inferred. The "short delay between each" of the keyword's text is not done: its
  length is not found.
- Contingency Plan: two traps more a throw (in the trap skill's record while it lasts, with Multitrap's: the client throws by `virtual_number_of_additional_traps_to_attempt_to_throw` there, 0x141ca3284), four more may lie, the traps' cooldowns recover by the level's percentage; its own
  cooldown begins when the buff ends. A throw of several (0x141c93617) lays them round the aim, evenly spaced from an angle rolled
  from the action's sequence (tinymt32_init), each 8 to 12 cells away, and spends a use for each; with one use left it is a plain
  throw at the aim. The buff's row carries no values, so the server sends its three stats as the player's.
- Concussive Trap's wave blows embers from an ignited monster: the second set's hit in a cone of 60 degrees (`ignite_cone_angle` in the
  trap's geal) away from the trap, with ignited ground for 4 s. A gas cloud it reaches grows once by half its radius within a second.
  Both are said with S→C `0x30e` (`0x1417b3db0`: u32 kind 2 = embers, 3 = the cloud's gust; the cell, f32 angle, f32 height), not seen in the
  client yet.
- Open: the client is not told that a gas cloud has grown; Shrapnel's impales;
  the bounces of Cluster Trap's bombs; the Electrified Impale;
  whether a trap thrown at a wall lands elsewhere is not read.
- A trap that would fall on one lying there, or in one of the eight cells round it, lands two cells off (0x1423e3590): at an angle drawn
  from the player's object id alone (tinymt32_init), a quarter turn on up to three times while that is taken too, then at one more angle.
- With a trap tool in hand her ACT has no blow: the client started the plain attack without a clip, never ended it and played nothing after it
  (live 2026-12-28; Contingency Plan, tested next, was dropped by that). The server refuses the plain attack with a trap tool.
- Weaver's Trap (0x141c95460): one trap for each socketed one (and the additional ones), in their order and round again, each from
  that skill's own cooldown uses; one without a use is passed over. It costs 70 % of the socketed gems' mana (cut to whole points:
  ours) and gives their cooldowns its level's `base_cooldown_speed_+%`. The client does not start it when no trap in it has a use left (1.0.1: `0x141ca3eb0`,
  `0x141ca3030`), and the server refuses it then.

## Parried, Blind, Daze, and what consumes a state on hit

`InstanceSessionPoe2.HitDebuffs.cs` (off with `Game_POE2_HIT_DEBUFFS=0`), `SkillsEastAct1Poe2Tests`.

- **Parry** (a buckler's skill, held): the blow of a monster is blocked and answered with a hit of the buckler's own damage
  (3 to 4 for each 5 armour and evasion; the skill's level has no weapon damage) which leaves the monster Parried for 2 s: it
  evades nothing and takes 50 % more attack damage. The blow is a sweep: all in the damage pattern of the clip the channel ends with
  (`PerfectParryEnd`, `player-clips.json` "ParryPlayer|end": a quarter circle and a strip ahead) are struck at its contact (145 of 750 ms), the range
  the hand's distance, `melee_strike_bonus_attack_distance` and 2, times the skill's radius factor (build 27643583 `0x141d6794b`). ActiveSkills' input
  and output stats make `parry_area_of_effect_+%` the skill's own area increase. Inferred: it goes towards the one parried, who is always struck.
  A shot is only blocked. Not ported: the dash, which the client makes from Ready Stance alone (`is_readied` without `parry_cant_dash`, `0x141efec60`),
  `light_stun_on_hit_once_every_X_ms`.
- **Active block** (`InstanceSessionPoe2.ActiveBlock.cs`, client `0x142315bb0`): a raised shield or a parry blocks a hit whose attacker
  stands within half of `base_block_angle_degrees` (210 in the player's `Character.ot`) and 0.1 radian of the way faced. Parry only up
  to its distance past both bodies, (base + `maximum_active_block_distance_+`) x (1 + `active_block_maximum_distance_+%`)
  (`0x1427f3240`); Raise Shield has none. A hit a raised shield blocks does not light stun; the player does not evade then, and the
  chance to evade avoids the heavy stun's build-up instead (the text of both skills). While it is held its heavy stun window is open and
  the bar does not empty. It falls when its button is let go, and as soon as the hold is another skill's, the item in the hand no longer
  gives it (taken off, the other weapon set) or the player is dead (`BlockStands`). Any stun or freeze drops it too, and the button still
  held raises it anew after that (`CutHeldChannel`; PORTING-POE2.md, InterruptActionsForDuration); not seen with the real client. Whether the client lets a player change the set
  meanwhile is not known. Not read: `base_cannot_be_blocked` of monsters' skills. Resonating Shield and Shield Charge block by the same test, towards the way of their use. Inferred: a
  shot comes from the shooter's side and is always near enough.
- **Magma Barrier, Arcane Parry** (same file): every 4 s, less with cooldown recovery, the shield or the parry is imbued, and the next
  block with it triggers Magma Spray (157 degrees, and an Endurance Charge) or Arcane Wave (4 m round the player, Parried to all it hits,
  6 to 9 % of the main hand's physical attack damage leeched as mana for 4 s). Magma Barrier gives 25 % increased Block chance always,
  Arcane Parry 4 m more reach while imbued. Magma Barrier's second quality raises the most she can block (50 to 55 % at 20).
- **Consuming Parried**: Disengage (charges and a shockwave) and Fangs of Frost (an explosion and Chilled Ground). The strike
  that consumes it still has the 50 %. The burst's place, at the struck monster, is inferred. A consumed state cannot be put
  on the monster again for 1 s.
- **Consuming a freeze**: Glacial Cascade's last spike, for its `active_skill_consume_enemy_freeze_to_gain_damage_+%_final`;
  a rare monster's freeze is consumed once more before it ends, a unique one's twice more (KeywordPopups Freeze). All that consumes a
  freeze asks the one `ConsumeFreeze` (`InstanceSessionPoe2.Consumption.cs`) and shares its count; Drain Ailments and Frostfire take all that is
  left. The consumption that ends a freeze, shock, ignite or electrocution makes the enemy immune to it for 1 second (Effect Consumption).
- **Blind** (20 % less accuracy and evasion, 4 s) and **Daze** (50 % more stun build-up, 8 s). Supports that daze (texts; the client reads
  none of their stats): **Opening Move** an enemy on full life before the hit, **Break Posture** one whose armour the skill breaks fully,
  for its own time, **Concussive Spells** with a critical spell hit that deals physical damage.
- **Culling dashes**: Killing Palm and Cull The Weak strike the nearest other monster in culling range after a cull, up to
  `skill_maximum_culling_dashes` times, one attack time apart (the time between is ours).
- **Dashing strikes** (`base_melee_dash_range`, in cells: `0x142801680` converts nothing) reach their monster by a dash. Rake
  is one, though its types say Movement.
- **Jumps back** (Disengage, Escape Shot; `JumpByClip`): the clip moves the player, not a stat. A `MoveEventType` event of the
  timeline (`0x142333a70`) goes the way of its `position`, or without one the way the rig clip moves its root meanwhile, both
  times the eighth word of its `data`; the fourth word is what stops it. Escape Shot: 540 units (49.7 cells) back over 1.217 of
  its 1.583 s. Disengage: three stretches, 461 units (42.4 cells) in the 833 ms clip, 482 (44.4) in the shorter two. LeapOver
  ends where a leap does, Everything at the last open cell, and that one does not start while bodies close both of its first two cells
  (`0x142336a30`, `HeldByBodies`; Comet's jump back too): beside an enemy the client's Comet stays. `player_clips.py` writes them as `moves`, for every player clip:
  how the other clips' are followed is the next entry.
- **The clip moves the player** (`MoveByClip`, on unless `Game_POE2_CLIP_MOVES=0`): the client runs every `MoveEventType` event
  itself (`0x1423323e0`), so the server sends nothing and moves its own player alike. The event's words (`0x1420806d0`): the third,
  "stop in reach of the target"; the fourth, what stops it (Everything: walls and bodies; Terrain: walls; LeapOver); the fifth, "a
  step". `player_clips.py` writes them as the sixth value of a move: `target`, `step` or `way`.
  - `step` (every weapon's own strike, Primal Strikes, Fangs of Frost, Rapid Assault, the palms, Ice Strike, Siphoning Strike,
    Earthquake, Earthshatter, Volcanic Fissure, Armour Breaker): the way in the data only switches it on, its length and
    direction are not used (`0x142334321`). The step is `melee_conditional_step_distance` over the attack speed (`0x141d853e0`).
    At a monster, with M the attack's maximum distance, W = slot `+0x288` less the step plus the target's targeting size, and D its
    distance: nothing when D <= W, else min(step, D - 0.75 W) towards it; it ends as soon as D < M (`0x142332e5c`). `+0x288` is M,
    but for Earthshatter, Volcanic Fissure, Forge Hammer, Fury of the Mountain and Molten Crash the hands' distance, the gem's own and
    the step (`0x141d812f0`). At a place on the ground: the same without a size. (A byte, `0x14233445f`, would ask for the whole step there however
    near; that it is clear is inferred from the real client: at a place 61 cells away Earthshatter and Volcanic Fissure stepped while their
    record lacked `attack_maximum_action_distance_+` (50) and stand still since it has it, 2026-12-27; since then none of 72 Earthshatters at the
    ground 15 to 51 cells away stepped, 38 pressed with the keys towards the aim, 34 away from it.) It does not begin when the held
    direction points away (`0x14233435e`). The way is laid out once,
    from the action's cell (`+0x178`) when the event begins (build 27643583: `0x14234ca80`, called by the event's constructors only), and a new
    aim writes that cell (`0x141c31480`). So a turn moves the end of a step that begins after it, which only the quarterstaff combo's finisher
    and Rapid Assault's last step do (112 to 999 ms in); every slam steps from its first frame.
  - M by the action's class (slot `+0x278`, `ActionMaximum`): the hands' and the gem's `attack_maximum_action_distance_+`; Earthshatter
    80, Hammer of the Gods 64, Sunder and Landslide ten cells for each `sunder_wave_max_steps` and the gem's own (their area modifier
    is taken as 100). The strikes' (`0x141d553e0`) is the hands' and the gem's own; `use_melee_pattern_range_for_maximum_action_distance`
    would take the clip's pattern instead, no player's skill has it. The strikes that dash (`0x141f20bf0`) have the dash and the gem's own,
    without the hands'. Not ported: those of about ten single classes.
  - `way`: all of it, whatever the target. Back: Snipe, Detonating Arrow and Perfect Squall 4.5 cells over the channel's clip,
    Magnetic Salvo 3.5, Gathering Storm's charge 19.6 (its dash starts there), Worldcutter's 4.4. Ahead: Worldcutter's end clip 4.4, Rake 7.4 after its dash, Gathering Storm's
    end clip 6.1 after its own (the events dash_start and dash_end, `0x141f1f840`, come before the movement). A leap's
    clip has a run-up and a run-out only, the jump between is the action's: Vaulting Impact runs on 13.8 cells
    after its landing, Thunderous Leap 7.7. An event without a way of its own goes the root's, at its pace (the seventh value of `moves` in
    player-clips.json; the real client's Worldcutter was 1, 2 and 3 cells back per axis after 0.23, 0.37 and 0.53 s of 2.67); one with a way that
    is the root's own does too (Gathering Storm's charge and its run-out, seen 2026-12-27); one with another way than its root's, and a file
    without that value, goes evenly here (not read).
  - A slam strikes ahead of the cell he stands on at the contact, wherever the clip has carried him by then (`0x141e94fe0`, `0x1420fe960`,
    `0x1420fe630`); Sunder's waves go on from there. Its first blow also strikes whom it would have struck from where the swing began, whom the clip
    may have carried him past (Boneshatter at the ground too): ours, no film shows such an enemy. Forge Hammer, Shield Wall and what falls from the sky are not read and keep their place.
  - **A target that dies or stands in the way** (real client, 2026-12-27, monsters 11 and 45 cells away; `MovesAtTargetsPoe2Tests`):
    - A strike's dash is made at the clip's dash_start (`0x141f1fc60`; without the event at once: Ice Strike) to where its target then is. Is that
      dead, the client looks once for another enemy within 20 cells of the aimed cell (`0x141f20f10`, `0x14132e5c0`) that the dash reaches in a
      free line, else he stays. Inferred: the nearest one, and the blow goes to it too.
    - An attack that walked up to a target which is dead on arrival is not made: he stops there and is free (`DropIfDead`). Seen with seven
      skills, not read. Once its action plays, or at a place, a death changes nothing.
    - Wolf's Pounce alone gives its flight a test of its own (`0x141ebb6e0` sets `0x141ec8e90`): it ends before the first living body on
      the way, 10 cells from a monster of size 5. The other leaps fly over bodies; one that landed on a living target does not run on.
    - Whirling Slash does not glide from where no step to its living target is made: the client then plays WhirlwindSpear instead of
      WhirlwindSpearMoving (that the step decides is inferred).
    - A timed channel (Gathering Storm) let go after its target died goes to where that fell.
  - Inferred: no way back while the player walks on through a bow attack; out of a body he stands in he may go, not further in.
    Open: Starborn Onslaught (36.8 back while its action leaps to the target), the end
    clip of Shield Charge (19.9 ahead), Sand Blink and Shadowstep (class Blink).
- **The clip carries the player** (`GlideByClip`): a `PathfindActionComponentType` event, which the base action itself runs
  (`0x141d7ca50`, kind 0x2d; start `0x141ed5850`). `animation_clips.glide_of` reads it as `glides` for players and monsters; 426 player
  clips have one and no monster's. It goes the event's units, else as far as the clip moves its root, in whole cells; a
  faster action goes less far, a slower one no farther (`0x141ed54e0`, a flag that every player clip sets). Films of 2026-12-27: Cross Slash
  goes 28 cells per axis at 0.72 s and 25 at 0.64 s, its clip's 29 by the rate. ThreatRange and MaximumActionDistance end
  0.6 of M short of the target, Specified its cells short, all at least a third of the way; DontPlace goes all of it. The direction is
  taken once: to the monster or the place aimed at, "back" away from it. Sunder and Boneshatter: 20.7 cells over the whole clip, at first
  twice as fast as on average, then slower to nothing; the real client went 15 to 21 (2026-12-27), standing and walking alike. The pace is the
  course of the clip's root (`course` in player-clips.json): it fits 13 filmed skills to 0.4 to 1 cell (root mean square, the length and the start taken from the film), better than the
  curve or an even pace. Where the client takes it from is not read. A file without `course` gives an even pace, and the curve's for Sunder and
  Boneshatter. Whirling Assault goes by it too (two films, at their speed 1.3 cells off on average and right at the end), and each of its patterns
  strikes from where he is. It does not fit Rolling Slam, and Spiral Volley only as
  the pace of a turning way: he glides the way he faces while he turns once round, clockwise, from the volley's first arrow to its last (ten uses in the
  films: 2 cells off at most, at the end, where the client stops at 5 cells and the server at 7, not known why; without `course` 4 off). That arrows without a target turn with him is inferred.
  - The server follows it for every skill, as the client's code does (recorded for 51 skills on open ground on 2026-12-27, where the ways back
    ended within a cell and a half). `Game_POE2_PLAYER_GLIDES=0` leaves only Sunder's and Rolling Slam's (`ShownGlides`).
  - It goes round the bodies in its way as the dodge roll does (`CarriedTrack`: `0x141ed7010`, `0x141ed6db0`, `0x141edfe30`), and ends where
    no way is left. Its condition (byte +0x50 of the playing animation, set in `0x1420886c0`) says that the clip moves its root: always met.
  - A key ends it with its action, which is a rule of every action not performed while moving, not of Sunder alone (`0x1422210a0`,
    `HeldAgainstTick`): the client keeps the direction held at the action's start (`0x142220683`) and asks in every frame whether the one held
    now goes against it (dot product below 0). Then the action ends, its glide and a hit still to come with it, at once or when its lock
    window is over. A right angle and the same direction leave it; what the player aims at counts only where he stood at the start. After
    such an end no other action is ended so for 0.2 s. Seen on 2026-12-27: Sunder's glide dropped 70 ms in, the server up to 36 cells off.
    At about a right angle no rule of the server's agrees with the client, whose directions its echoes have bent by up to 15 degrees. There,
    and once the lock window is over, a client that sends walk records decides (`HasLeftTheAction`): when its cell changes twice in
    turn, each time further along the key, at a walk's pace and off the way of the action, the action ends here too; a single record says nothing.
    The measures are ours. The same holds under the very key of the start once 0.15 s have gone and the walk leads away from the action's own way
    (`NeverBegan`): the client can take a use and drop it unplayed (a Sunder pressed while walking, 2026-12-27; which test of its queue pass
    `0x142210f50` drops it is not known). Its blow then does not fall, and no record is held for longer. The wait lets a client start late.
  - A slam's own step at the ground (`0x14233435e`) is made when the way held does not go against the aim: in 470 Earthshatters of the real
    client (2026-12-27, before its record had the 50 cells) 1 of 189 at a cosine of -0.15 or less, 9 of 33 between that and 0, and 200 of 248 from 0 on, by 5 cells or more. Between, it has it either way, and others
    end short or come late.
  - So where on such a way of its own he is (a slam's step, Sunder's glide, Shroud's dash), a client that sends walk records says (`OnOwnWay`):
    a record on the way, up to 1.1 times its length round about, is taken as it is while the action lasts. Without records the server's own
    course of it stands. The 1.1 is the dash's (`0x14203894d`), for the others it is ours.
    The dash may end at any free place within its search's 12 cells of the goal, for bodies stand elsewhere in the client (once 14 cells from the
    server's end, 2026-12-27). A client that goes along its key but no longer forward on such a way has ended the action (`NoFurtherOnIt`).
  - A strike or a slam aimed at a place beyond its reach is walked into range first, then used (`0x1421fec50`, one rule for every melee
    attack, `GroundInRange`). The test takes slot `+0x280` (the longest distance `+0x278` less the step) and, apart from it, the step: he starts
    within the first less one cell of the place on a clear line, or up to the step's distance further out when his body can go straight on to
    there. A strike that dashes so starts anywhere within its dash's range (Killing Palm 65 cells) and then only makes its clip's step, for the dash
    needs an enemy. In the real client on 2026-12-27, at places 45 to 61 cells away, he ended this far before the place (the rule's number
    behind it): Armour Breaker 11.4 (12), Rapid Assault 19.8 (20), Fangs of Frost 17.0 (18), Ice Strike 29.0 (29); the palms, Hand of Chayula and
    Siphoning Strike went only their step.
    Made for every strike, for Whirling Blades (from within the hands' reach, seen, not read) and for the slams whose class's maximum is read
    (`WalksToTheGround`); open: the other slams and the weapons' plain attacks (whose class adds no step). Sand Scour starts where he stands, and so do
    Wing Blast, Cross Slash, Disengage and Wave of Frost, also at an enemy 45 cells away (seen, not read; the first two have the common distances).
  - Out of such a walk a glide goes further: by the movement speed where the clip data's sixth word is not set (Bloodied Blade), and where it is set, from
    the walk's speed down to its own along the clip's curve (`0x141ed75a0`). That the word is the action's byte `+0x7a` is inferred. Of the second kind
    only Falling Thunder and Rolling Slam did so in the real client; Sunder, Boneshatter and Tempest Flurry did not, so only the two do here.
    The two have a moving clip of their own, which Animation.dat lists with them (`DoubleSlamMoving`, `LightningStrikeMoving`) and no `moving_animation` names. The client plays
    it out of a walk, and from a stand when the target is farther than the action's distance (0x141c20aa0, +0x280): of 17 Rolling Slams recorded in our lab (29 Dec, 1.0.1) the five
    up to 17.7 cells away played the plain clip, the twelve from 20.4 on the moving one (the gem's distance is 20). It carries her 47 cells in 1.9 s instead of 32. The server plays it
    where `player-clips.json` has the key `DoubleSlam|moving` (`Game_POE2_SLAM_MOVING_CLIP`, on); Falling Thunder's rule from a stand is inferred, and when Rolling Slam takes
    `DoubleSlamMovingNear` is not known.
  - Gathering Storm's dash goes its whole `base_melee_dash_range`, past the place aimed at, evenly from the end clip's `dash_start` to its contact
    (seen in the real client, 2026-12-27).
    The place he walks for is the one the use began with, a strike's too: what the cursor names while the key is held counts for the next use (seen in the
    real client three times, 2026-12-27).
  - Inferred: the curve's times are shares of the event; none while the player walks on through a bow attack.
  - Open: the `_moving` clips of the plain strikes, which no chain of ours names; Wave of Frost, whose clip goes
    24 cells back while the real client stood still in five uses of five; and Ethereal Knives, whose spell does not come here.
- **Disengage** strikes all in its clip's cone (68 degrees) from where the player is at the contact. A monster's own melee strike
  and any projectile miss until its `ActiveDodgeEventType` event ends (500 of 833 ms, 483 of 666, 400 of 500); that this event
  is what the text means is inferred. `disengage_cone_*` and `disangage_autotargeting_angle_%` only choose whom the client turns
  to when the way back from the aim is too short (`0x141e93a90`). A shockwave at each monster whose Parried it consumed
  (`0x141e93650`), the quality's second one 0.25 s after it (`0x141e939f7`). Open: `leap_maximum_allowed_path_distance` (40): the
  landing needs a walkable path no longer than that (`0x14233659f`); the server lands without asking for one.
- **Least use time and "always hits"**: `skill_minimum_use_time_ms` (Leap Slam 650, Escape Shot 500, Wolf Pounce 500, Thunderous
  Leap 700, Vaulting Impact 600) is the floor of an attack's whole time (`0x141d85903`). A set with `global_always_hit` (Cull the
  Weak, Killing Palm, Staggering Palm, Spear of Solaris' impact, the parries and others) skips the evasion roll.
- **Quality with a mechanic of its own**: Rapid Assault's second spearhead (`0x141ee826b`) and Twister's second twister
  (`0x141fab8cc`) are rolled once a use; Spear of Solaris keeps 40 % of its Glory, rolled as it is spent; Wind Serpent's Fury
  multiplies its own knockback distance; Rain of Arrows' arrow speed goes into its rain's speed (below). Not built:
  Thunderous Leap's shocked ground has no size or time in the data.
- **When a rain comes down** (`Poe2RainFall`, `ArrowRainSpeedPoe2Tests`): the client divides a rain's times by 1 +
  `arrow_rain_fall_speed_+%` / 100 (`0x141c119a0`), which it does not work out itself: the record carries it. It is ((100 +
  `rain_of_arrows_arrow_speed_+%` + attack speed + half the arrow speed) x (100 + half the more projectile speed) / 100 x the more
  attack speeds) - 100, at least -99 (`0x142717000`); the gem's own attack speed is one of those (inferred: the swing's calculator has
  the same three terms), so Rain of Arrows' -20 slows its rain without any bonus. A slow rain's times grow at most 2.4-fold, a fast
  one has no limit. After the contact:
  - Rain of Arrows (class RainOfArrowsNew, `0x141f0a130`): the first arrow is sent down after 0.7 s over that, at least 0.4 of the attack's
    time; one more each `rain_of_arrows_delay_per_arrow` over that. Each needs 0.22 s over the arrow speed alone to land, and strikes there.
    `rain_hit_delay_ms` is no delay of the hit: it is how long the rain does not strike the same enemy again (`0x141f0aef0`).
    One rain at a time (`base_number_of_arrow_rains_allowed`): the next one ends it at its own shot (inferred), not when its use begins;
    with the button held no arrow would fall otherwise.
  - Vine Arrow (PoisonVineArrow, `0x141efde60`): lands after the same 0.7 s.
  - Rain of Steel (SwordRain, `0x141c8d1d7`): its 0.3 s and 0.5 s over it, each at least 0.2 of the attack's time.
  - Lightning Rod (LightningRodRain, `0x14179e350`): not by it, but 0.3 s over the arrow speed (inferred: that this is its whole fall).
  - The Artillery Ballista's shot (RipwireArrow) reads it too and is not sent it. Toxic Growth has a class of its own that is not read;
    it keeps our 0.3 s, as Spear of Solaris does.

A Frenzy Charge changes two spears (`InstanceSessionPoe2.AttackForms.cs`): Explosive Spear bursts where it lands, at once, in
a cross (arm = area radius, half width = secondary, both inferred), and leaves Ignited Ground (tertiary radius, 8 s), which builds up Flammability by
its own set's fire damage; without a charge it waits, a Detonator sets it off, and one over the limit takes the oldest away without a blast;
Lightning Spear splits into three copies which each burst. Glacial Cascade is eight spikes in a line,
0.03 s apart (0x141ff6150), at `offset + (total - offset) * ((n - 1) / 6) ^ (ease / 100)` cells whatever the area (0x141ff5800); the eighth,
the large one, stands where the seventh does. The client reads the exponent from the skill's record: without it all eight come up at the end.

Open: Ignited Ground does not ignite monsters (the amount is not in the data), detonators do not set off a waiting spear,
Ice Crystals hit by the last spike.

Rake and Tasalio's Charge deal up to `base_additional_damage_from_distance_+%_final` more by the way gone since the strike began. The client only
measures it (`0x141f303c0`, `0x142289bc0`) and works out no damage. Inferred: even growth, whole at `base_melee_dash_range` (50 cells).

A further stat set's `is_area_damage` of -1 takes the main set's flag away: Falling Thunder's bolts are no area damage.

## Crossbow bolts, Heat, strikes with a sequence

`InstanceSessionPoe2.Bolts.cs` and `.ComboStrikes.cs` (off with `Game_POE2_HIT_DEBUFFS=0`), `SkillsEastBoltsPoe2Tests`.

- **A bolt is its own effect** (gems.json `triggered`, from gems.py): conversion, ailment stats and further stat sets are read
  there. A gems.json written before that leaves a bolt its main hit alone.
- **Ammunition and shot are two skills** (`InstanceSessionPoe2.Ammunition.cs`): the gem's own loads or reloads, the further skill
  (id + `0x1000`) shoots. Changing the ammunition takes `crossbow_ammo_switch_time_ms` (300). The shot's record has the flag of the
  type CrossbowSkill: with it the client finds the bolt's art and draws a burst's pellets by the normal distribution (`0x141d0b200`).
- **Bolts from the sky** (`.SkyBolts.cs`): Hailstorm fires all its bolts and gains one a reload time; `rain_hit_delay_ms` is how often one
  enemy is struck (`0x141d20840`). Stormblast's bolts stay in the ground and explode, or a Detonator sets them off. Siege Cascade: the
  bolts come down one after another round the aim and explode later (`0x141d22060`); its bonus
  against the immobilised counts a pinned enemy too, as every such bonus (KeywordPopups Immobilised, `Game_POE2_PIN_IMMOBILISES`).
- **Plasma Blast** charges for the attack's whole time and leaves by itself; let go before 70.3 % of it no bolt is fired (its clip's
  lock, `0x141c4d7b0`). Its explosion is at terrain only.
  "Pierces all targets, exploding when it hits terrain": it explodes at the wall also behind enemies it went through (`Game_POE2_WALL_BURSTS`; until 2026-12-29 the first enemy ended that).
- **Glacial Bolt** raises two arms of Ice Crystals at the flight's end. How they stand is inferred (searched for on the web too, nothing found): no code of the client reads
  `freezing_bolt_wall_maximum_length`. A monster whose way a crystal is in breaks it if it can push it, and walks round it if not: the
  client's rule for bodies (`0x1420fb150`: pushiness above the other's + 9), with a crystal's `pushiness_size` 4 (FrostWallBase.ot) x 10.
- **Several grenades of one use** (`.GrenadeSeries.cs`, a support's additional projectiles; `Game_POE2_GRENADE_SERIES`, on unless "0"):
  thrown one after another (`0x141cf2dc0`), the first at the aim, the later ones turned off it by one random angle, less the farther
  (`0x141cfd63f`). All but the last take `crossbow_barrage_attack_time_ratio_%` of the attack's time (`0x141cfc820`), and each spends a
  use; with none left the action ends (`0x141cf5410`). A use never has more grenades than the skill has uses in all (`0x142762630`).
  The stats are in the grenades' records. Not seen live.
- **Several bolts of one shot** (same file; `Game_POE2_BOLT_SERIES`, on unless "0") leave the same way for Armour Piercing Rounds, Rapid
  Shot, Galvanic Rounds, Ice Shards, High Velocity Rounds, Explosive Shot and Glacial Bolt: all at the aim, each throw but the last for
  the stat's 10 % of the attack's time or, without the stat, its part of the throws less one. A shot spends one loaded bolt however many
  leave: the client's contact spends it only during the first throw (`0x141c4da20`: `+0x590` is 1, then `0x141ce1a10` with 1). A Mirage
  Deadeye shoots them so too. The other ammunition has no such flag and fires all of it at once. A Rapid Shot use still adds one Heat:
  the client reads that a skill has Heat, but no place was found that adds it per bolt. Not seen live.
- **What works on a crossbow's shot** (`ShotGem`, `ShotCount`): in a fight, supports and the player's stats are judged against the shot's
  own types (Projectile, Area, Duration), not the ammunition gem's, which has none of them; loading (bolts, reload time) goes by the
  ammunition's (`LoadingModifiers`), the chance of an instant reload too. Critical hits, pins and Primal Bounty take the bolt for the
  projectile it is (`HittingGem`), and shot and loading each have their own cooldown (Hourglass fits both, Expanse the shot of an area only);
  that the loading waits for its own is inferred from its record. A shot, and a mirage's attack, fires its own bolts and the supports' and the player's additional ones.
  A burst's bolts keep the burst's directions at the release (`AttackRelease`); before, a fan's took their place.
- **More area damage from supports** (`CalculatorMore`) counts for a stat set with `is_area_damage`, as `combined_all_area_damage_+%_final`
  asks, not for every hit of a skill of the type Area: Glacial Bolt's bolt and Lightning Arrow's arrow take none of Concentrated Area's.
  A skill's own damage over time (`OverTimeFactor`) asks the flags as well, as the player's increases do (`SkillDotFactor`): area damage
  `is_area_damage`, spell damage `spell_damage_modifiers_apply_to_skill_dot`, projectile damage its like. So Concentrated Area raises Soul
  Extraction and not Contagion.
- **Pinpoint Critical's 30 % less and Overextend's 30 % more critical damage bonus** go into `combined_critical_strike_multiplier_+%_final`
  (`0x14274b1b0`), so they multiply the whole bonus; for a minion's hits the same.
- **Ballistas** (`.Ballistas.cs`): Artillery Ballista (`0x141f7b1e0`), Siege Ballista (`0x141d20c00`) and Mortar Cannon stand as
  `UpwardBallista` and `GrenadeTotem`, within 20 cells of the player (`0x141c2cbb0`), and share one totem limit. The cannon's grenades
  add their cooldown and half their mana to the gem's, and it throws them for half the damage, with 200 % more recovery (added to the
  other increases). An Artillery Ballista's salvo hits every enemy in the area as often as it has bolts (web: patch 0.3.0 text on poe2db).
  Which enemy a ballista picks is ours: the nearest.
- **A mirage** (Mirage Deadeye, Projected Mirage) fires the shot of a socketed ammunition, without a clip (inferred).
- **A burst's pellets** (`0x141d13d40`, `Poe2Projectiles.Burst`): height, then spread, each from a normal distribution cut at two
  deviations (five draws at most). The seed is the release's sequence, clone, repeats, hits and caster, then 0, 1, 0, so the
  server draws the client's pellets; not compared with the real client yet. Before, ten pellets went out as an even fan of 120
  degrees and none hit a monster straight ahead. Speed variation and distance variance are not modelled.
- **The cone behind the final target** (Permafrost, Incendiary): `burst_shot_cone_angle` whole degrees, the main set's radius.
- **Fragmentation Rounds** consume a freeze for an explosion; **High Velocity Rounds** strike fully broken armour with their
  further set and store 5 % of the hit's physical damage (Riven Armour, 10 s) for later attack hits.
- **Heat** (`0x1421208c0`): one a bolt up to `maximum_number_of_crossbow_heat_stacks`; 4 s after the last one it falls by one each
  0.1 s. `consume_X_heat_on_skill_use` takes that many when they are there: Explosive Grenade gains half its damage as fire.
- **Ice Strike, Tempest Flurry** (`0x141c18430`): a use within 0.6 s of the last one's end plays the next part of the clip chain with
  that part's stat set and speed, also after a few steps; a longer pause begins anew (the client's rule for every actor: "The next part of a
  chain" in PORTING-POE2.md).
- **Siphoning Strike** consumes a shock (shockwave, Power Charge). **Falling Thunder** consumes all Power Charges: three
  projectiles each (`0x141fcdca0`), damage by `0x1426be030`; how they spread is ours. **Escape Shot**'s Ice Fragments detonate
  after 2.5 s, one of them a monster.

Open: the fourth contact of Tempest Flurry's third strike.

### Gas, oil and what a Detonator sets off

`InstanceSessionPoe2.GasClouds.cs`, `.Oil.cs`, `.LightningObjects.cs` (`SkillsEastGrenadesPoe2Tests`, `SkillsEastOilGrenadePoe2Tests`,
`SkillsEastLightningObjectsPoe2Tests`). `DetonateAround` is asked by every area of a skill with the type `Detonator`, by its hits
as a spell, and by its projectiles as they fly:

- **Gas clouds** (Gas Grenade, Gas Arrow) grow by `active_skill_ground_effect_radius_+%_final_per_second` up to its `_max`, poison
  once however many there are (buff `gas_cloud_poison`), and explode with their explosion set over the size they have then.
- **Oil** (Oil Grenade) slows, exposes and trebles the Flammability a hit inflicts (KeywordPopups Oil); Ignited Ground, an ignited enemy in it or a Detonator lights it. Its ignite is that of
  a hit with the second set's fire damage x 1.5 (`skill_main_hand_total_attack_fire_damage_permyriad_to_add_...`).
- **Storm Lance** in the ground looses its volley. **Explosive Shot** also sets off the grenades that lie in its area.
  From each enemy that burns when its explosion hits it comes a secondary one: half of the ignite's damage a second as fire damage that nothing
  scales, the third set's radius, one of them for each target (the set's own lines in explosive_shot.csd; which ignites count is inferred).

**Shockchain Arrow** chains on from a Shocked or Electrocuted enemy, a shockwave at each, and stays as a lightning rod.
Aimed at one it goes through the others on its way. That it homes in on them is not built: no table and no code of the arrow has it.
**Magnetic Salvo**'s missiles go to lightning rods and destroy them. **Galvanic Rounds**' beam has no number in the
data; the client's action (0x1437cc590) only draws what it is told. It reaches and chains 4 metres, as every effect that is no projectile
(KeywordPopups, Chain: "Projectiles have a base chaining distance of 6 metres whereas other effects have a chaining distance of 4 metres").

**Spiral Volley** (`InstanceSessionPoe2.SpiralVolley.cs`) fires between `contact_start` and `contact_end` of its clip (`"volley"` in
player-clips.json). Its radius of 60 is how far the arrows find targets, not an area of their hits. **Cluster Grenade** is refused until the lab has cast it (`HangsTheClient` in InstanceSessionPoe2.ChargeNeeds.cs), and so is the melee grenade launcher: the real client hung while our record left the second stat set empty, from which it makes the small grenades itself. The record fills the set now, not yet seen live. They open only when `Game_POE2_UNTRIED` names them (`all` does not) and `Game_POE2_FURTHER_SET_STATS` is on. Its server code stays: the small grenades
**Cluster Grenade**'s small grenades
burst after the second set's fuse. They lie as the client's volley all round without a target sends its projectiles (`0x141d13b10`, each through
`0x141d09bf0`): evenly round, each turned by a roll of -1 to 1 times half of `projectile_angle_variance`, at `max(1, L - v / 2) + v x (roll of 0 to 1)`
units, where `v` is `projectile_distance_variance` (300) and `L` the 150 units such a volley flies (`0x143bd6780`), so 1 to 301 units. That
theirs is the volley without a target is inferred: 300 is just 150 either way.
An explosion of **Explosive Shot** sets them off early, as it does every grenade that lies.

**Toxic Growth** (`InstanceSessionPoe2.ToxicGrowth.cs`): how a pustule grows is the client's own (0x141e01f20, 0x141e02210, 0x141e02370).
Its clock runs one hundredth faster for each `toxic_pustule_duration_expires_1%_faster_per_x_poison_millidamage_taken`, and the damage it
took up to `toxic_pustule_poison_damage_taken_for_max_damage_and_area_bonus` widens its burst in whole units. **Vine Arrow**'s plant
(`.VineArrow.cs`) can be poisoned the same way. Their object files differ: a pustule (Poisonbloom.ot) is an enemy one cell in size whose
poisons do not expire, and projectiles collide with it: an arrow or a spell's projectile poisons it and ends there unless it pierces or
forks. A plant (VineArrowBloom.ot) lets projectiles through and has no limit of poisons. A spell's area hit poisons both.

**Rain of Arrows** (`.ArrowRain.cs`, client 0x141f0a3b0 to 0x141f0b100) sends an arrow each 80 ms at a random one of up to 20 enemies in its
area that got none for 1.2 s, else at a random free cell; it strikes 120 ms later. A Frenzy Charge multiplies the number.

**Twister** (`.Twister.cs`): all twisters of a use share one list of who was struck within the second (0x141fafb80), and each takes one
element only (0x141fad280). It flies the client's erratic way ("The way of a twister" below). On Blood Ground it and a whirlwind gain 50 % as
physical (KeywordPopups BloodGroundBoost). **Elemental Sundering** (`.ElementalSundering.cs`) has one set for each ailment: Freeze, Ignite, Shock.
**Blood Hunt** (`.BloodHunt.cs`) grows by whole steps of consumed Blood Loss. **Wind Serpent's Fury** (`.WindSerpents.cs`) has its own
`base_knockback_distance`, in hundredths of a cell, in place of the usual 4 cells; a serpent's own -1000 adds to the thrust's 1500.

**Bloodhound's Mark** (`.BloodhoundsMark.cs`) shows the buff `hunters_mark`; its explosion is the triggered
`BloodhoundsMarkExplosionPlayer`, with a weapon of its own. **Blood Rage** (`.BloodRage.cs`) turns Rage into Frenzy Charges by a Surpassing
Chance. **Toxic Domain** (`.ToxicDomain.cs`): every Plant skill used in its bloom is Overgrown
(`Game_POE2_BLOOM_OVERGROWS`, on).
**Ice-Tipped Arrows** (`.IceTippedArrows.cs`) empowers what Barrage may repeat, except Sustained skills. Olroth's Conviction adds two uses without extending the original expiry. **Spear of Solaris**
(`.SpearOfSolaris.cs`) has one set each for the impact, the pulses and the ignited ground.


### Combo, the Tempest Bell and the Ice Crystal

`InstanceSessionPoe2.StandingObjects.cs`. Combo is counted for each skill with `active_skill_required_number_of_combo_stacks`; without it the
use is refused before it costs anything. The client has Tempest Bell's as the stack count of the buff `tempest_bell_combo_tracker` (its
class's update, 0x141b0d930, reads buff +0x40). That buff is withheld: its class also reads two u32s of the buff's list without
looking at the length (0x141b0d2eb, a crash of the real client), [0] the Combo a full bell needs (0x141b0daed: one of three visuals), [1]
only compared with its last value, meaning unknown. The sizes, and that the player's projectiles pass the bell but not the crystal, are the
types' own (`tempest_bell_base.ot`, `FrostWallBase.ot`). The objects are sent as these types; a broken one plays its Death clip
(the bell through its state `recalled`, since it cannot die), and a click on one sends its object id as the target. `spear_mine`, `ground_spear` and
`spear_stab` are `no_serialise`: the client makes those itself.

**Durability** adds its uses to the limits of Tempest Bell, Tornado Shot and Lightning Rod (`0x14275dcd0`, `0x14275de50`,
`0x14275df10`), not to one of 0. **Glacier** and **Icicle** multiply an Ice Crystal's life, rounded (`0x14281e450`, which also takes
`ice_crystal_maximum_life_+%`: not done). Frost Wall's crystals take both too. **Creeping Chill** takes its
Power Charge with the use of Frost Wall and lays its chilled ground round each crystal when that one comes up (one charge for the whole wall:
inferred). **Crystalline Shards** and **Splintering Ice** hold for its crystals too:
the cold explosion Impales (not the infusion's lightning, whose set lacks `is_ice_crystal_explosion`), and each crystal counts the life its hits took;
the stored uses are shared (inferred).

The client draws a bell's shockwaves itself. It needs two things: `0x1fb` once per bell, which makes a detached action of the bell's skill
(TempestBell 60883, SpectralBells 44240) that follows the object (data: `BellData`; 0x1417bd3b0, 0x1416ec2e0, 0x141db50d0), and a `0x1cd`
that names the bell as its target for each hit (0x141db5920: it keeps `bell_shockwave_cooldown_ms` and counts the hits down itself).
The lab saw both draw their waves (2026-12-26: a bell struck with Glacial Cascade, the bells of Hollow Focus).

The bell's slam lands 18.4 cells in front of the player, whatever the aim's distance, up to a wall (0x141c91660; nearer than her size and 8
cells it turns to an open side, 0x141c91f80). The lab saw the client's ring there and the bell a cell from her start, where the server had put it before.
A swing reaches a bell or a crystal as it reaches a monster (`Swings`), the plain attack's too. A bell farther from the player than its
`bell_distance_limit_for_recall` (90) goes, as Hollow Focus' bells do: inferred from the stat's name and the type's state `recalled`.

What a hit does to them besides is `InstanceSessionPoe2.MonkObjects.cs` (its header names what is inferred). The bell's shockwave
(0x141c91d30) gains 30 % of its physical damage as fire, cold or lightning while the bell is ignited, frozen or shocked (0x141c92350; its
type cannot be chilled), against the thresholds of its set (`spawned_object_ailment_threshold`); its quality is a "more" for each hit taken.
A hit that would knock back gives 30 % more area for each whole cell the bell would go (0x141c91b80), with its own pushiness of 60. Skills
that consume Freeze, and Glacial Cascade's last spike (`destroy_frost_wall_segment_on_hit`), shatter a crystal at once; the "more damage in
a larger area" are stats of the crystal's own skill (0x1426b8f60, 0x1427375ba), and Frozen Locus has none. Its crystal stands in nobody's
way (`OrbOfIce.ot` `non_blocking_but_hittable`). The bell shows its ailments by the ordinary buffs `ignited`, `frozen` and `shocked` on its
object: its type has `Buffs {}` and pictures of its own for the three (`set_ignite_on_me_art_variation_override` and its like). On
unless `Game_POE2_BELL_AILMENTS=0`: no such object has been sent a buff before. Open: a spell puts no ailment on it, and a shock on it is always shown with the base's strength.

**The Combo count on the skill bar** (`InstanceSessionPoe2.ComboCount.cs`, on: `Game_POE2_COMBO_COUNT`; its repair of 2026-12-27 has not been seen). No message
brings the number: the player object's component 0x14a6 counts by itself, for each skill whose record has
`virtual_skill_is_combo_stacking` (0x1423db5e0, 0x1423db970).

- A hit gives one per action and strike (0x1423db3c0), and with `additional_combo_gain_chance_%` of the *striking* skill one more. That roll is
  a TinyMT over (action sequence, clone, player id), so the server rolls the same.
- All of it is gone `combo_stacks_decay_delay_ms` after the last gain: 6 s x (1 + (increased duration - `combo_falloff_speed_+%`) / 100) x the
  duration's multipliers (0x1427c0570).
- Tempest Bell gains none while `number_of_active_tempest_bells` of the player is as high as the record's
  `number_of_tempest_bells_allowed` (0x1423dc180). Nothing in the client writes the first: the server sends it.
- With `virtual_skill_required_number_of_combo_stacks` in the record the client refuses the use itself until it has the Combo (0x141c1a7e0). A
  count behind the server's would lock the skill, hence the switch.
- Left out of the time: `additional_base_combo_stacks_decay_delay_ms`, `fixed_skill_effect_duration` and
  `virtual_additional_skill_effect_duration`. Nothing in our data that could affect Combo grants them.
- A record sent again is a new skill to the client: its old counter goes and a new one begins at 0 (0x1423db970). Tailwind changes every
  record with each use, so the count stayed at 0 in the real client on 2026-12-27 while the server had enough. While a skill has Combo its changed record
  now waits (`KeepCountedCombo`); it goes out once the Combo is gone. With that the lab's film of 2026-12-27 still shows 0 on the bell's icon through nine
  hits, and the client sent the bell's use at 0. Static: a counter that is missing reads 0 of 0 (`0x1423dae60`, `0x1423daf90`), and with as many bells out as
  allowed the use needs none and no hit counts (`0x141c1a2b0`, `0x1423dc180`); either would look like this. Which one it is was not found. A second Combo skill beside
  the bell in the film would tell: it has no bells to count.
- Known difference: the client asks `combo_only_stacks_from_hits_with_weapon_restriction` of the striking skill, the server of the waiting gem.

Perfect Timing (Snipe, Gathering Storm: `InstanceSessionPoe2.PerfectTiming.cs`; read in the client, build 27491293). The use starts a
channel, whose clip lasts the attack's time x `skill_animation_duration_multiplier_override` (0x141e68eb0). The window's length is
`perfect_timing_window_ms` (key 0x4900, calculator 0x1427ffbf0): `perfect_strike_timing_window_base_ms` x (100 +
`perfect_timing_window_ms_+%`) / 100, rounded, at least 100 ms. The action's event handler 0x141ed7e30 sets a flag on the clip's event
0x8ea2; on 0xe440 it clears the flag and starts a timer of window / 1000 x a factor at +0x30, 0.1 s at least. Letting go (0x141ed7d60) is
perfect while the flag is set or the timer runs. Inferred: that 0x8ea2 is the .atl files' `leeway` and 0xe440 their `max_stage` (the other way
round the flag would never clear, and no late release would fail; the name hash is not known). The factor is how far the clip is stretched: 1 / the
action's speed (`main_hand_attack_speed_+%` with the gem's own multiplier; 1.0.1: 0x141effea0, 0x1420046c0, 0x141e92c50), for Snipe and Perfect Squall
also x `skill_animation_duration_multiplier_override` (0x141f40550). The action reads the length as `virtual_perfect_strike_timing_window_ms` from
the skill's record, so the record carries it with everything that changes it, and goes out again with each stack of Tasalio's Rhythm and with the flask.
`player_clips.py` keeps both times as a clip's `"perfect"`, and the clips a channel ends with as `"Id|end"` and `"Id|perfect"`.
Gathering Storm's dash strikes what its area passes, every 5 cells of the way (0x141ff4390). At the clip's `dash_end` it strikes once more, from
where he stands as far ahead as his weapon reaches (x the area's radius percent), over half the skill's radius to each side (0x141ff53f0,
0x141ffb9b0). Its dash keeps a list of those it struck, the last strike does not ask it; but the client only plays the hits it is sent, so
whether the server's last strike hits them again is not known (ours: each enemy once). After the dash the clip's `MoveEvent` carries him
6.1 cells further (0.334 to 1.0 of the end clip; `InstanceSessionPoe2.MoveEnds.cs`), and before it the charge's clip took him 19.6 back.

Supports of it: **Window of Opportunity** shortens the window and gives more damage to the hits of a use let go in it (`0x1426b4e28`).
**Perfection** gives a stack for each (buff `perfection_buff`, `perfection_damage_+%_final`): 8 % more damage each for every skill, at most
3, 10 s; any Perfect Timing that fails takes them all. That a further stack starts the 10 s anew is inferred. **Perfected Endurance**
gives an Endurance Charge for each hit of such a use at its chance.

Detonating Arrow is let go the same way but gains a stage at each `gain_stage` event (0x8c2d) of its channel's clip, up to
`detonating_arrow_max_number_of_stages` (0x14166c8a0, 0x14166add0); `player_clips.py` keeps the times as `"stages"`. It cannot end before
`channel_start_lock_cancelling_of_attack_time_%`, so its weakest arrow has the stages gained by then.

Primal Strikes (`InstanceSessionPoe2.StagStrikes.cs`) has a timing window and the two events in its data too, but its text names no
Perfect Timing, so nothing uses them. Its stags are the client's action: a way of the wave set's area radius, its secondary radius to each
side, run in 0.583 s (0x141f00600), a stampede in pairs one spacing farther out each (0x141efff7a). The server tells an action of them in the
action's own update (state 1: one stag, state 2: a stampede; read at 0x141f00260), which ours does not send.

Whirlwinds (Whirling Slash, Whirlwind Lance): `InstanceSessionPoe2.Whirlwinds.cs`, by the keyword's text and the storm set's numbers.Their
object is MiscObjects SandstormSwipeStorm, whose type has no model: the server names it (MiscAnimated SandstormSwipeSandstorm, and
SandstormSwipeNova or SandstormSwipeNovaIgnited for the collapse; inferred from the names). The models have a clip per stage
(`whirlingSlash_01` to `_04`); how the server picks one is open. The collapse reaches `sandstorm_swipe_nova_radius_+` further (build 27643583
`0x141dc9e00`). The
stats "per stage" are "per additional stage". What a use consumed (Heat, Power Charges) goes to the calculators as
`interum_has_consumed_enough_heat` and `lightning_strike_number_of_power_charges_consumed`; no skill multiplies those stats itself.

Shards with a `total_projectile_spread_angle_override` (Ice Shot) are fanned like a volley (`Poe2Projectiles.FanStep`), others by our cone.

### The Monk's buffs, palms and long strikes

`InstanceSessionPoe2.MonkBuffs.cs`, `.MonkStrikes.cs` and `.FreezingMark.cs`; what is inferred stands in their headers. From the client
(build 27491293):

- **Charged Staff** and **Slicing Winds** hold at most the maximum charges as stacks ("up to your maximum Power Charges"); a further use
  still adds its time.
- **Charged Staff**'s wave is a band, not a cone (shape kind 0, 0x141db6f50): its width is floor(sin(`charged_staff_cone_angle`) x 160 /
  10.87) + `charged_staff_bonus_width` cells, at least 4 (0x141e32bc0), its length the area radius, and it runs 0.33 s, slowing down
  (1 - (1 - t)^2, 0x141db617f). Its action's data are six ints (0x141e32af0): the start cell, the ground's height there (z = -h x 7.8125),
  the angle in degrees, and the cell the line of sight starts at; without them the client reads a null pointer. The height goes to the wave's
  Positioned as it is (0x141e327a7, +0x448), where 0x7fffffff means on the ground (0x1420fdb0a): that is what the server sends.
- **Slicing Winds** is the same with swords: the buff `charged_sword`, and a wave of the same class but for its start (vtable 0x143903820),
  its width floor(sin 75 x 275 / 10.87) + 15 cells. Each hit of a sword attack applies one Wind Blade while the buff
  lasts, and the wave one of its own (`apply_x_wind_blade_stacks_on_hit` stands on both; that the wave does not get the buff's too is inferred).
- **Shock and Awe** (`InstanceSessionPoe2.ShockAndAwe.cs`): the buff `fulgurating_strikes`; each melee hit fires `ChargedArcBoltsPlayer`, three
  stored uses, chaining over 35 cells (`charged_blade_bolts.geal`).
- **A swing with several damage patterns** (Whirling Assault, Tempest Flurry's third strike) strikes with each of them; each has its own list
  of those it struck and leaves out those of the patterns it excludes (0x141d54810, parser 0x14207e490). `player_clips.py` keeps them.
- **Flicker Strike** reaches 65 cells for the first strike and 45 for the others (`flicker_strike.geal`, read at 0x141fce430), and strikes
  twice more for each Power Charge (0x141fcf9ae). The server has no proximity shields for it to ignore.
  When nobody is left for its next flicker the use ends there (seen in the real client: it stands idle), and the next use starts.
- **Mantra of Destruction** empowers the next attack with `skill_is_quarterstaff_skill` that is not
  `active_skill_is_ignored_by_mantra_of_destruction` (0x141e413c0): `skill_empowers_next_x_melee_attacks` of them (1), more with a support that
  adds to it.
- **Freezing Mark**: a marked enemy that is Primed for Freeze is frozen by any hit of the player's, whatever its damage type (the text of
  `active_skill_show_freeze_range_from_freezing_mark`).
- **A mark** has its gem's cooldown (0.5 s, Sniper's Mark 6 s): a use before it is over does nothing and costs nothing.
- **`cannot_knockback`** (Glacial Cascade's last spike) holds back a support's knockback too.
- **Staggering Palm** goes on to "additional valid targets" by its flag `skill_can_flicker`; Killing Palm by `skill_maximum_culling_dashes`.
- **Wave of Frost** is a wedge of 22.5 degrees to either side of the way the player faces, whose front gets to the area radius evenly in
  0.3 s (0x141f09090, 0x14178d845).
- **Falling Thunder** strikes a cone of 80 degrees from where the staff comes down, its radius the area radius less the way from the player
  to that point (0x1417b8f7d, 0x1417b9112). Where the staff comes down is taken as the weapon's reach (inferred).
- **Wind Blast** strikes a cone of 34 degrees from the player, as long as the area radius (shape kind 1, 0x141eb7c10, 0x141eb7d74), at the
  contact.
- **Wind Blast**'s quality (`wind_blast_damage_+%_final_from_distance`) is whole within 1.5 m of the player and nothing from 4 m on (the
  stat's text); that it falls evenly between the two is inferred.
- **Quality counts in the hits' values too** (`Poe2Gems.WithQuality`): radius, projectiles, pierce, chains and stun of a set's hit are the
  sets' stats, so a quality on such a stat changes them (of every class).
- **`skill_minimum_use_time_ms`** is a floor of the attack time (0x142759f25): Vaulting Impact 600, Escape Shot and Wolf Pounce 500, Leap
  Slam 650, Thunderous Leap 700.
- **Tempest Flurry's final strike** swings a circle that grows from a point 139 units (13 cells) ahead of the player to the swing's range
  (0x141d634a0, 0x141d77270; `Poe2PlayerSwing.Covers`): it strikes all round that point. Its further quality lets it strike more enemies near
  (`final_strike_number_of_spirit_strikes`), one sum with an ancestral boost's two (0x1427ef1f0). Inferred: each takes the whole hit.
- **Siphoning Strike**'s shockwave is drawn when its action is told whose Shock was consumed: 0x30e with that enemy's id as one raw u32
  (0x1417b2920, 0x1417b2d60). On by default (`Game_POE2_SIPHON_WAVE`).
- **`cannot_daze`** (Vaulting Impact) also holds back the weapon's own chance to Daze (`local_weapon_daze_chance_%`), read from the
  stat's name (inferred).

### Eviscerate's kill zone

`InstanceSessionPoe2.KillZone.cs`; the client's class table is 0x14389fd50, its settings are in `kill_zone.geal`.

- The first animation strikes nothing. At its end the use has three strikes for each Frenzy Charge it consumed (0x141d4b6d0), at the
  gem's flicker speed (0x141d4b460), in one of three clips and never the same one twice in a row.
- The first strike goes to the enemy that the use named. Every other one picks from the zone round the place where the flickering
  began, by weight: 10, 20, 50 and 100 by rarity, a quarter less for each strike at it, at least 10 (0x141d4bf90, 0x141d4b9f0).
  With none in the zone the last enemy is struck again if it lives; otherwise the use ends.
- A kill adds one, two or three strikes by rarity (0x141d4af10) and widens the zone by 10 %, up to 100 % (0x141d4b4f0).
- At the end the player is back at the centre (0x141d4bd80).

The generator is the client's, but the order in which it goes through the enemies is that of its own grid, which the server does not
have. With several enemies near, the client may therefore show another one than the server strikes. Not seen in the client yet.

## Barrage

`InstanceSessionPoe2.Barrage.cs`, `BarragePoe2Tests`. Refused until the lab has cast it (`Game_POE2_UNTRIED`, InstanceSessionPoe2.Untried.cs), as a precaution, like Unleash (also a Roaring Staff's own), Mantra of Destruction, Triskelion Cascade, Primal Bounty and Echoing Strikes: without the count of what they empower in the record, Echoing Strikes ended the client and Barrage's code reads a null pointer. The record has the count now. The client reckons all of it itself (action EmpowerBarrage, vtable
`InstanceSessionPoe2.Barrage.cs`, `BarragePoe2Tests`. Seen in the real client (2026-12-26: 7 uses, no crash, right repeats of Lightning Arrow and Lightning Rod), so it is no longer refused. The client did not draw its cooldown, nor any other gem's: 1.0.1 keeps none without `virtual_skill_has_cooldown` and `skill_cooldown_time_ms` in the record (`0x1422bb1f0`, `0x1422bc82d`), sent since 2026-12-28 (`Game_POE2_COOLDOWN_TIME=0` leaves them out), not seen yet. While its cooldown runs the client drops the action (`0x141c29a1e`), so every use given back early is told with S→C 0x342 (object header, u8, u32 count, skill ids: `0x142224210`). Nothing found tells it that a cooldown starts late, stands still or is held: there the server still refuses alone. Unleash (also a Roaring Staff's own), Mantra of Destruction, Triskelion Cascade, Primal Bounty and Echoing Strikes stay refused until the lab has cast them (`Game_POE2_UNTRIED`, InstanceSessionPoe2.Untried.cs): without the count of what they empower in the record, Echoing Strikes ended the client and Barrage's code reads a null pointer. The record has the count now. The client reckons all of it itself (action EmpowerBarrage, vtable
`0x1438aa458`); the server does the same:

- The use consumes every Frenzy Charge (`0x1416e26a0`). For `base_osm_duration` (5 s) after its action (`0x141c2ad60`) the
  next attack that is Barrageable, ranged and a bow's or a spear's (`0x141cae0d0`) repeats twice, and once more per charge
  (`0x141cadf10`). A repeat deals 50 % less; the first shot does not (`0x141d79edb`, `0x1426b8722`).
- When the shots leave (`0x141d7ca50`, `0x141d7b780`; `Poe2PlayerClips.Repeats`): a **bow** clip plays its
  `barrage_repeat_zone` again for each repeat, so the attack lasts longer by the zone's length each time. A **spear** clip
  leaves its contact out, shoots at the start of its `unleashed_slow_zone` and spreads the repeats over it; the zone lasts
  longer by the greater of 0.05 s and 5 % of the action per repeat.
- The cooldown begins when the readiness is used or runs out (`0x141c2aef0`): 2 s, and when used the attack's time × 600 %
  (410 % at gem level 20), at most 30 s (`0x141cade50`). Until then the server refuses another use (own choice: how the
  client treats a use in that state was not read).
- Open: Snipe, Detonating Arrow and Perfect Squall are Barrageable, but their channel clips have no zone; they fire once.
  Innate repeats: see Soulrend; broken seals add theirs (`.Seals.cs`). Not seen live yet.

## Clip events a clip inherits

An animation that lists others in `inherit_animation_events` takes their events **stretched by its own length over
theirs** (`0x14207cf13`, `0x14207d5f0`). `player_clips.py` took the times as they stood until this was found: 2,032 of the
player's 20,199 clips had their contact too late (331 beyond their own end), among them every thrown spear faster than
1.5 s (now 66 % of the action instead of its end), the novas and some warcries; 5,620 had wrong lock windows.

## Armour break

`InstanceSessionPoe2.ArmourBreak.cs`. A hit of a skill with `apply_X_armour_break_on_hit` takes X × (100 +
`armour_break_amount_+%`) % × (100 + the "more" of the supports and of Armour Breaker) % off the monster's armour, in whole
points (client 0x1427fd3a7, 0x1427fd040, 0x1427fd140), three times that from a normal monster and twice from a magic one
(KeywordPopups `ArmourBreak`). At 0 the armour is Fully Broken for 15 s (GameConstants `BaseBrokenArmourDurationMs`), hits
deal 25 % more physical damage, then the armour is whole. Shown with the buffs `armour_break_tracker` and
`broken_armour_debuff`. Sundered and Riven Armour, whatever inflicts them, start the time of the Fully Broken Armour anew
(KeywordPopups `SunderedArmour`, `RivenArmour`; one helper, `RenewFullyBroken`). The same text gives a player's armour 4 s and only "non-player targets" the 25 %
(`InstanceSessionPoe2.PlayerBlood.cs`).

Not done: break as a share of the damage dealt, on a critical hit or a stun, from ignite and poison, the weapon's own
`local_apply_X_armour_break_on_hit`. The data gives a partial break no duration, so it
stays on the monster.

**Below 0** (Imploding Impacts, `warbringer_overbreak_armour`): from the data, "Enemies with Armour Broken below 0 have negative
Armour ... capped by the enemy's base Armour" (KeywordPopups `ArmourOverbreak`), so 100 armour goes down to -100. Negative armour adds
A / (A + 10 x damage) to a physical hit (client 0x1426fe100). Inferred: a break past 0 does not start the 15 s anew and ends with
them, curses lower no armour that is at or below 0, and a minion's break stops at 0. The client's debuff `armour_overbroken` is not
sent, and an effect that breaks armour "fully" or by a share on a heavy stun stops at 0.

**The player's own armour** (`InstanceSessionPoe2.PlayerBlood.cs`): Fully Broken for 4 s (GameConstants `BasePlayerBrokenArmourDurationMs`), without the 25 % more
physical damage taken, which is for "non-player targets" (KeywordPopups `ArmourBreak`). Pledge of Absolution (`InstanceSessionPoe2.PledgeOfAbsolution.cs`): your hits break
it by 1 % of their physical damage, the enemies' by 40 to 60 %; what is missing is Deflection Rating (0x1427f7773); and while it is Fully Broken you have
Divine Strikes (the keyword's text: strikes splash, the splash is all lightning, strikes gain 15 % as lightning).

## The player's Azmeri Spirits and Wildwood Empowerment

- What each of nine Spirits gives a possessed player is in the texts of KeywordPopups rows 491 to 499 (`InstanceSessionPoe2.Possession.cs`). Edyrn's Tusks have the Boar.
  Open: the beasts each Spirit summons (e.g. SSMSpiritBoarExplodePlayer in GrantedEffects); how often they come is not in the data.
- Pragmatism (`InstanceSessionPoe2.Pragmatism.cs`): each charm gives the buff CharmEmpowerments has for its base, a unique charm its own instead, none of them
  twice (`item-types.json` `flask.empowerment`). Rite of Passage's draws a Spirit every 20 s; that it stays until the next is inferred.

## Pin

`InstanceSessionPoe2.Pin.cs`; tests `PinSupportsPoe2Tests`.

- A bar of its own beside heavy stun, freeze and electrocute (client `0x14221bd00`, byte 3 of the hit's build-up): the damage that can
  pin × 4.2 (PinDamageScale) against the same threshold, which grows by 500 % for 13 s after a pin. A pinned monster gains none.
- What can pin: physical damage with the Pin supports or `base_physical_damage_can_pin`, all of it with `base_all_damage_can_pin`;
  `cannot_pin` takes every one away.
- **Pin** (`support_pin_buildup_pin_instead_of_stun`): the hit builds up no heavy stun (it sets the client's `cannot_heavy_stun`,
  `0x1427e2d10`), the light stun stays, and the stun's modifiers count for the pin: the physical and melee 50 %, the player's
  increases, the Stun supports (`0x1427e90b5`). Without it none of them do.
- Pinned: 3 s, × 1 + Pin III's 30 % and × 1 + Pinned's 50 % (`0x5b46` multiplies them). It does not move, is not knocked back and does
  not evade, but attacks and casts. Becoming pinned light-stuns for 300 ms at least (`0x14221bfff`). Buff `pinned`.
- Breaking Pin: each hit on the pinned monster breaks 1 armour (3 on a normal, 2 on a magic one, as every break). Sitting Duck: 20 %
  increased physical damage taken. Pin II: 30 % increased chance to be critically hit, added to the attacker's other increases (our
  reading; the client only looks whether the stat is there).
- Not done: consuming a pin, `hit_damage_pin_multiplier_+%` and the immobilisation increases of the player, a skill's movement of a
  pinned monster (a leap or a charge), pins on the player, the side buffs of Breaking Pin, Sitting Duck and Pin II in the client.

## The way the player moves

`DirectionWalk.Moved` adds up the player's cells, whatever moved him; `InstanceSessionPoe2.MovedDistance.cs` uses it.

- **Hit and Run** (`skill_unusable_until_moved_X_distance`, 100 = 10 metres): the client counts the way itself (27491293, `0x142469530`, once a
  frame: the length between its last and its present cell, the whole number in the stack count of the invisible buff
  `skill_instance_unusable_until_moved_X_distance`, row 2665) and starts again when an action of a skill with the stat starts (`0x1424695d0`). So
  a unit is a cell. The table ActiveSkillRequirements makes that buff what a skill with the support needs, as many as the stat says: the client
  counts the buffs of the skill's own id and action (`0x141c1a360`, needed: `0x141c1a540`), and without enough it takes the use and plays
  nothing. So each such skill has a buff of its own, sent with its action (without it Seismic Cry with Echoing Cry did its damage and never
  played in the real client). The server refuses a use before the way is gone, without an answer. The skill's record carries the stat. A newly
  supported skill starts at nothing.
- **Momentum**: 20 (2 metres) during one use, a channel being one use until it is let go; every hit of the use from then on deals 40 % more.
  A leap's own way counts, the walk before the use and the teleports of Flicker Strike and Eviscerate do not. So does the run of a Shield Charge that was let go, to its end. *Inferred*: the unit (the same cell as above) and that a projectile in the air
  counts the way until its action ends; the client never reads the two stats.

- **Slowed while acting** (`Poe2ActionPace`, `PaceWalk`): by the stats of the record of the action that plays. A crossbow's shot has a record of its own
  (`ShotRecord`, `Game_POE2_SHOT_PACE`): 70 % slower, back at 160 % a second; loading has no slowdown. Perfect Strike and Supercharged Slam have no
  `can_perform_skill_while_moving`: their classes answer by a byte (vtable +0x50, `0x141653680` and `0x1417bc3e0` on 1.0.1; +0x58 asks the same) that is set until the
  release clears it (`0x141f00410`, `0x14201c6d0`). So one walks slowed while charging and stands for the blow (`WalksCharging`, `Game_POE2_CHARGE_WALK`). Read, not seen.

## Overchannel

After 1.5 s of a supported channel the rest of it deals 15 % more (client `0x141d827b0` sets `damage_+%_final_from_overflowing_channel_support`
on the running action), and so does the next skill used, if it is not channelled. Buff `overflowing_channel_support` (row 3404): "The Skill you
are currently Channelling and the next Skill you use deal more damage." It comes at the 1.5 s and goes with that next use, a channelled
one too. *Inferred*: it waits for that use without an end. The support's description says "immediately after you finish", but no row has a time.
Its `overflowing_channel_support_area_of_effect_+%` is 0 in the data. `InstanceSessionPoe2.MovedDistance.cs` (`UseWay.More`).

## Growing and advancing storms

- **Growing Storm** (client `0x141d78f9b`): 10 % x the storm's seconds, truncated, at most 100 %, joins the *increases* of every radius of the
  storm: its own circle, its bolts' and Tornado's circle of damage over time. `SpellStormOf` / `GrowingRadius` in `InstanceSessionPoe2.Spells.cs`.
- **Advancing Storm**: the storm starts at the player (`storm_skills_spawn_at_initiator_location`, `0x141db1749`), sets off after 0.25 s and moves
  through the aimed cell and past it at `support_storm_base_movement_speed` = 25 cells a second (`0x141db29e6` writes it into Positioned `+0x554`,
  the field a type's `base_speed` fills). *Inferred*: it stops at the first cell a walker could not enter. Tornado asks for the
  same stat (`0x141db27f3`), so it stands without the support and moves with it. The support's third stat, `self_targeted_storm_skills_target_a_location_instead`, lets a storm that is used on oneself (target type 4:
  Mana Tempest and its kin) be aimed (`0x1427cb530`, `virtual_self_targeted_skills_target_location_instead`); Firestorm, Icestorm, Thunderstorm and
  Tornado are aimed anyway. Batwing Brume's action reads it too (`0x141f21d2c`, `0x141f22136`) and sets its object's `AdvancingStorm`. Mana
  Tempest is aimed with it here. Open: whether it walks on in the client, and Batwing Brume, which is not built.
- The client's action reads these stats from the skill's record, so the record carries them (`ReadByTheAction` in `InstanceGemsPoe2.cs`). A support's flags count there as 1 (`WithFlags`), as `skill_has_double_limit` does for the limits. Also told: walls in a circle or along a fissure (Fortress, Ahn's Citadel), a grenade that waits for a Detonator (Planned Fuse; else the client lets it go off at its fuse's end), how far a trap goes and its legs (Skitterbots).

## Items' stats about allies, corpses and curses

`InstanceSessionPoe2.AllyItems.cs`; tests in `AllyItemsPoe2Tests`. The client has no calculator for these: they go by their texts and keywords.

- **Sacred Flame**: allies in the presence gain a share of a hit's damage as extra fire, after its conversion; totems too.
- **Champion Cuirass**: allies in the presence get 10 to 15 % of the armour the item shows.
- **Charges**: with "Share Charges" (Lochtonial Caress) each ally in the presence gains what the player gains, with a Conduit (every type, or
  the type of the stat) they gain it instead. A charge does nothing by itself, so it is only shown on them. Inferred: 3 at most, for 15 s.
- **The Hollow Mask**: a Life Remnant heals the allies in the presence too, up to their maximum. Inferred: nothing for the other remnants.
- **Genesis Tree belts**: each shot of a minion rolls its chance for further projectiles, one for each whole 100 % and the rest by chance; they fly
  as those of a support. The client is not told of them.
- **Regalia Longsword**: a killing blow of the weapon purifies the corpse: no one can use it, and an undead or a demon explodes for a tenth of
  its maximum life as lightning. Inferred: 2 m around it, and that the body stays.
- **Soul Mantle**: when a totem dies, by damage, time or the limit, one of five curses falls on the player (Enfeeble, Vulnerability, Temporal
  Chains, Elemental Weakness, Despair) with the gem's values at the stat's level, for 8 s. It takes no other curse's place and no other takes its.
  Inferred: the three ways to die, and which curses.
- **Ancestral Arbalest**: added physical damage for each whole 10 of the maximum Spirit, for the hand that strikes. **Sands of Time**: spell damage
  for each 10 unreserved Spirit.
- **Cleansing Charm**: used when a curse falls on the player; it takes all curses off, and none holds while it works.

## What a use takes from flasks, minions and cooldowns

`InstanceSessionPoe2.FlaskSupports.cs`, `.MinionSupports.cs`, `.Cooldowns.cs`; `FlaskSupportsPoe2Tests`, `MinionCostSupportsPoe2Tests`,
`RemnantSupportsPoe2Tests`. The client has no reader of these stats except where an address is given.

- **Ambrosia**, **Concoct**: a share of the mana (life) flask's own maximum charges, rounded down, and what it has when that is
  less (both inferred). The charges stay with the use, so a later use does not change what is in the air. Ambrosia's lightning goes
  through the calculators as any gained damage; the skill's record is compared without it (`RecordModifiers`).
- **Atmospheric Mana**: spells and triggers go through with too little mana for 4 s after low mana (35 %) was reached with the supported
  skill on; what mana there is is spent.
- **Selfless Remnants**: the player still collects the remnant, but has nothing of it; each minion in the Presence gains a Life Remnant's life, up
  to its maximum. Open: what the other remnants do to a minion.
- **Second Wind III**: 1 % of maximum life for each second of the skill's cooldown before its recovery rate (inferred).
- **Shocking Leap**: shocked ground under the first monster a use hits critically (the place is inferred), radius with the skill's
  area (`0x1427b5600`).
- **Minion Pact**: the nearest minion in the player's Presence that has the whole life pays it (the text says "nearby", the data has no
  distance: inferred). A hit is more only with `support_minion_pact_granted_for_this_skill` in the client (`0x1426b866d`).
- **Infernal Legion**: the minions lose their share less their fire resistance; the ignite deals 20 % a second of the base fire damage.
- **Last Gasp**: at 0 life a minion fights on for 4 s, untouched and shown at one point of life (ours).
- **The minions' lineage supports** (`.MinionLineage.cs`; server tests only, not seen in the client):
  - *Brutus' Brain*: the hits land and take nothing; the minions lose no life to damage, life taken by Minion Pact still goes.
  - *Tecrod's Revenge*: Last Gasp for 20 s with 40 % attack and cast speed and Soul Eater (KeywordPopups: 1 % skill speed a Soul, up to 50,
    one lost each 0.5 s after 4 s). Souls are those of enemies that die within the base 4 metres of the minion (its presence; inferred).
  - *Romira's Requital*: twice what the companion takes for the player comes back as life over 8 s.
  - *Tangmazu's Thurible*: each whole 10 of the player's evasion and deflection rating counts 4 (rounding ours); a deflection as the player's.
  - *Viridi's Lead*: critical hits with attacks in the last 4 s, each hit one. *Catha's Brilliance*: a Blind is renewed in its last second (ours).
  - *Kurgal's Leash*: Unholy Might for the player and for the one minion that obeys, also for a Djinn's Command.
- **A used Command** ("when you use a Command Skill"): a Djinn's and the Corpse Beetles' count too (`CommandGives`), one that is held once.
- **Splinter Totem** (`InstanceSessionPoe2.TotemSplinters.cs`): when a totem's action ends it gives way to two, 5 to 25 cells from a place up to
  15 cells towards the nearest enemy within 70 (`0x141c2e1b0`), and each of those to two more. Each time takes the same share off the damage
  (`0x141d7a11c`; of the area alike, inferred). They are placed as a new totem, with its whole life and time; that the old one goes is inferred.
  The share is taken of the hit itself, not of the whole ends of its damage: of a level 1 totem's 3 points 15 % less was 3 again
  (`Game_POE2_TYPES_ROUNDED_DOWN`).
- **Sacrificial Lamb**: an offering takes the nearest supported skeleton within 60 cells of the aim first (`0x1421ba300`; the
  radius is compared with grid cells). With the second one the
  Arsonist's Explosive Demise takes such a skeleton at any life (`Game_POE2_ALWAYS_DETONATABLE`, on; that its life threshold is what
  makes a minion Detonatable is inferred).
- **Sacrificial Offering**, **Danse Macabre**: the offering's buff is their percent stronger. Danse Macabre makes an offering of a
  second skeleton too (the client raises the limit by one, `0x142763487`); two of one skill are one buff, the newest one's. How many
  of a kind stand is the client's sum (`0x1427633e0`: the skill's own and base_limit_+, twice that with skill_has_double_limit, one more
  with Danse Macabre); over it only the oldest goes. When the newest is killed first, the older one's buff goes on. Not shown: their "more
  Damage", since none of the three offerings of the data deals any.
- Not done here: **Bidding**, **Master's Will**, **Puppet Master**, **From the Icy Brink**, **Minion Splash**, **Minion Instability** (built on branch minions), **Loyalty**'s share of hits (no companions).

## Spell Echo and Spell Cascade

Copies of the spell's action (client `0x141dafb5d`; `InstanceSessionPoe2.SpellCopies.cs`), after the use has paid once:

- **Echo**: at the same place 500 ms after the one before (`SpellEchoCascadeDelayMs`), `echoed_spell_area_of_effect_+%` joining the area's increases.
- **Cascade**: number n to each side at n x clamp(2 x radius x 0.67, 10, 50) cells, 250 ms x n after the spell. The axis is one random angle
  from the action's sequence, clone, repeats left and caster (`0x141daf880`), so client and server draw the same.
- A cascade whose place is not open comes nearer to the player, and is left out when the way is closed (`0x141db08c0`); of the client's two tries
  (nearer and farther) only the nearer one is built.
- **Curses** are copied as well (their type `Cascadable`; `CurseUsed`), each copy with its own activation delay. The step is that of the curse's own
  radius, and whether a copy's place is open is asked when the curse goes off (`Game_POE2_CURSE_COPIES`; before, every curse but Flammability had the least step of 10 cells). Open: copies of Cursed
  Ground, whose limit they would share; it has none.
- *Inferred*: a nova's middle is the player; walls and storms made by cascades count towards the same limit as the player's own.
- **Mystic Avalanche** (`cascadable_spells_final_echo_also_cascades_to_sides`): with the last echo, and as wide as it, one copy a cascade's step
  to each side of an axis of its own; its key is the first axis' with the action's id at the end (`0x141dc0127`-`0x141dc022e`).
- The nodes' `echoed_spell_area_of_effect_+%` joins the support's. "Spell Echoed Recently" counts casts that echo, however often (*inferred*).
- `support_spell_cascade_sideways` (both sides of a second axis) is on no gem here and not built.

## Impact Shockwave

A supported strike's heavy stun sets off an aftershock round the stunned enemy (`support_impact_shockwave_base_non_slam_aftershock_on_heavy_stun_radius`
15, times the area): the others there take that hit's damage, without stun build-up. *Inferred*: it comes after an aftershock's usual
850 ms. `InstanceSessionPoe2.ImpactShockwave.cs`.

## Walls in a circle

**Fortress** (client `0x141e1d5ae`): the wall's length, doubled by `wall_maximum_length_+%`, is laid round the aim, so its radius is
length / 2 pi; what stands inside is not on the wall. Flame Wall and Frost Wall do it (`SpellWall`), and
Shield Wall round its own middle (inferred: its action reads neither stat). Fangs of Agnar does not yet. **Ahn's Citadel** lays Shield Wall from its middle on along the aim (inferred the same way). Fortress II's description also says "lowered area of effect", but its rows have no such stat.

**Voltaic Barrier** (`InstanceSessionPoe2.VoltaicBarrier.cs`, tests in `VoltaicBarrierPoe2Tests`), read in the client (1.0.1, `0x141da3830`,
`0x141da3ef0`, `0x141da3190`): at most 40 cells ahead, its two pylons half the area radius (in cells) to either side; from 0.3 s on it hits all
within 4 cells of the line each 250 ms; one stands at a time. Fortress: a pylon for each 6 cells of the radius, at least 5, on a circle of that
radius. Ahn's Citadel: from 12 cells ahead of the player to twice the radius, a pylon each 30 cells. A projectile that passes it sends a Voltaic
Beam from whom it hits to 3 more within 20, chaining 3 times. *Inferred*: it triggers with each enemy hit, not with an explosion. *Ours*: the
fissure runs straight and does not branch. Open: the beams are not drawn, and no real client has been sent the pylons.

## Modifiers taken from rare monsters

Behead I and II, Einhar's Beastrite (`InstanceSessionPoe2.RunicSupports.cs`) and Ritual Sacrifice (`.RitualSacrifice.cs`) give the stats of a taken modifier, and
`InstanceSessionPoe2.StolenEffects.cs` what is an effect; tests in `StolenEffectsPoe2Tests`. The amounts are those of the client's texts
(KeywordPopups `Monster...`), the player's versions are the rows `PlayerMonster...` of Mods.

- Periodic Enrage 1, 2: 30 % increased damage, 25 % skill and movement speed, 33 % less damage taken; 5 seconds of every 10, or always.
- Hinder aura 3.6 m; temporal aura 3.2 m (25 % slower, effects expire 40 % slower); recovery aura 4.2 m (no life past half); Proximal
  Tangibility: no damage from hits of enemies further away than 3 m.
- Immune aura: minions within 5 m are invulnerable for 5 of every 12 seconds. Healing nova: they regain 5.5 % of their life a second for 4
  seconds, and enemies recover 60 % more slowly for as long.

Ritual Sacrifice (action HeadHunt, 1.0.1 `0x141c6cd80`) takes all modifiers of a rare corpse for its duration; walking by direction it finds one
within 15 cells (`0x141c6d660`). Without a corpse the client starts it only with `head_hunt_without_a_corpse` (As the Whispers Demand): a fifth of
the maximum life for one random modifier, which replaces the one before. Which modifiers that can be is in no table found; ours: those that do
something for a player here. Tests in `RitualSacrificePoe2Tests`.
- *Inferred*: periods and novas begin with the theft, and a nova does not act on its bearer.
- Open: the daemons that deal damage or lay ground (their skills are in the data, not built; the size of a walker's grounds is in no file),
  a monster's cooldowns under the temporal aura, damage over time from beyond 3 m.

## Passives that open further slots

Each is an Inventories row the client keeps shut without the passive's stat; tests in `ThirdRingPoe2Tests`, `TitanChestPoe2Tests`, `TattoosPoe2Tests`.

- Unfurled Finger: row 101, Ring3 (`0x14211a3e6`). *Inferred*: Thief's Torment in any ring slot shuts the other two; the third ring has no opposite
  for Kalandra's Touch.
- Colossal Capacity: row 97, ExpandedInventory1, four by five cells, a part of the bag to the client (`0x1404ec0da`, `0x1404ec65b`). *Inferred*: what
  is taken goes to the main inventory first.
- Runic Meridians: row 105, Chakra1; the table ChakraSlots gives the cells' classes (Helmet, Body Armour twice, Gloves, Boots). A Rune goes in when
  SoulCores.CanSocketInMartialArtistSlots is set, it has a row for the class, its level is reached and its limit is not (`0x142148f01`). The view has
  no way to take one out. *Inferred*: a replaced rune is gone; a tattooed one counts as socketed, with its Bonded modifiers if the player has those.
- A Masterwork Rune makes the next tier of the rune that is there, on the body and in the clicked socket of an item (`0x142b6f900`,
  `Poe2Crafting.UpgradeAugment`): not in an empty socket, not without a next tier, not above the character's level.
- Ours for all three: without the passive what lies there stays, out of reach, and counts for nothing.

## Skills that empower a number of skills

Olroth's Conviction adds 1 to the client's generic count (`0x141604c60`), which Unleash, Barrage, Mantra of Destruction, Emergency Reload,
Echoing Strikes and Mechanical Limits share; Ice-Tipped Arrows (`0x14171a240`), Temper Weapon (`0x141e3bb60` each strike, `0x141e3bf6e` the cap)
and the warcries (`0x141daa5e0`) have their own. Viper Strike (`0x141ff5dca`) reads only its own number, so it gains nothing.

## Skittering Stone, Poison Spores, Coursing Current

- **Skittering Stone I, II** (`InstanceSessionPoe2.SkitteringStone.cs`): each of Earthshatter's pillars that a warcry shatters and each of Shield
  Wall's segments that breaks leaves one stone for 20 s, 8 at once (12 with the second), 1 % more in the sum of its increased damage for each
  point of the player's Strength; the Conquerors' "Trigger Skittering Stone on Slam" gives the same. From the data: these numbers. *Inferred*:
  the monster (`BugbotRockyNoEmergePlayerSummoned`, by its name), its level (the other minion gems' at the supported gem's level).
- **Poison Spores** (`AttachSpore`, `InstanceSessionPoe2.ToxicDomain.cs`): a plant skill's hit attaches the pustule of
  `TriggeredPoisonSporesPustulePlayer`, once a second. An attached pustule (Toxic Domain's too) grows by the poison damage its enemy takes.
  *Inferred*: one on an enemy, as Toxic Domain has it.
- **Coursing Current** (`InstanceSessionPoe2.SupportTriggers.cs`): a shock or an electrocution sends one lightning projectile from the target to the
  nearest Drenched enemy and six chains on, none twice. *Inferred*: it looks as far as a projectile chains, 60 cells. Ours: it takes no time.
  Its own shocks set it off again until its six uses are gone (*inferred*: the support does not exclude `SkillGrantedBySupport` as Static Shocks
  does; a search of the client for the number of `skill_triggered_by_support_which_grants_it` found no code that reads it). The attack deals its share of
  the weapon's damage, as Shocking Rift and Explosive Growth do: their levels bring a share and no damage, and the client reads
  `replace_main_hand_unarmed_attack_stats_with_nothing_type` only where no weapon is held (`0x1427cae30`). *Inferred*: that the weapon counts for a
  `NonWeaponAttack`; the hand's values come from the server's record.

## Detonation times and ground surfaces

- **Detonation time** (Short Fuse, Long Fuse): `skill_detonation_time` = base x (1 + increases) x the support's "more" (client 0x142822330), for grenades, Frost Bomb and an attack's delayed blast (Earthquake's aftershock). Before, only Frost Bomb took it. Long Fuse's "Detonations deal more Damage" holds for the hits of the detonation alone, not for the slam before it; Short Fuse II's less damage holds for all.
- **Ground surfaces last** base x (1 + the duration's increases + `ground_effect_duration_+%`) x the duration's "more" (`virtual_skill_ground_effect_duration_+%` 0x142731230 adds the two). The second duration's ground does the same (`secondary_skill_ground_effect_duration`, made of the same two), so it holds for the ground of every skill and support: oil, Storm Lance's, Ball Lightning's and the others. A spell's own data has the supports' duration from the use on (`SupportMechanicsPoe2.WithDuration`), so its ground adds only what `ground_effect_duration_+%` makes more of it, and its hazards (Fungal Terrain, their spores, Chayula's Grasp) nothing (`SpellSupportRulesPoe2Tests`).
- **Encroaching Ground**, for every ground too (oil covers whom it grows to): the radius grows by the skill's own share a second times the support's, up to the two maxima multiplied (0x14281d040, 0x14281d190): Gas Arrow's 20 % and 10 % make 32 %, 80 % and 50 % make 170 %. The ground object says so (flags bit 4: i32 % a second, i32 % at most, f32 the seconds grown), and the client counts on from there (0x14256ecc0, 0x1420cf770). Not seen in the client yet.
- **Holy Descent**: Consecrated Ground where the leap lands (the end of a backward jump too), radius with the skill's area, rounded to a whole
  unit (`0x141d7d10a`, `0x14065fcc0`). The client works radius and duration out at the landing too (it is what reads
  `total_skill_area_of_effect_radius_+%_including_final` there), but passes them to the ClientActor's vtable `+0x290` (`0x143931110`), which is
  empty (`0x14012f4b0`): it draws nothing of its own. The record therefore goes without that stat, which several hundred other methods read
  through `0x141c12c90`, so a leap's own radius could count its area twice.
- **Consecrated Ground**, one piece for all sources (`OnConsecratedGround`, `ConsecratedTick`): a ground laid with the kind `Consecration`, or
  "around you while stationary" (`0x1427f3df0`: the radius stat; Gifts from Above is a flag that makes it at least 14 units). The player on it
  has the buff `ground_consecration`: 5 % of maximum life a second and 50 % reduced effect of Curses, also of one already on it (inferred from
  "have 50% reduced effect on them"); a minion on it is healed as much. Two grounds do not add up.
- Persistent Ground II's "cannot be destroyed except by expiring" (`ground_effects_cannot_trigger`, which the client does not read): a Detonator does not explode such a gas cloud, the one surface that something ends here (inferred from the text and the stat's name). Oil still catches fire: that takes no patch away.

## Slams

`InstanceSessionPoe2.SlamSupports.cs`; tests `SlamSupportsPoe2Tests`.

- **Aftershocks.** The client rolls them itself at each slam's impact (`0x141e773e0`): chance / 100, and one more when chance %
  100 is above Range(0, 99) of TinyMt(action sequence, clone 0, caster, 0, 0, salt 1, 0, 0). The server rolls the same, so both have
  the same ones. The n-th comes n × `aftershock_delay_ms` (850 without) later at the same spot, with the slam's damage and area.
  A wave (Sunder) hits an enemy once, whichever of its pieces reach it, and so does each of its aftershocks (`Game_POE2_WAVE_AFTERSHOCK_ONCE`, on).
  The chance is in the skill's record (`0x4b3f`), which the client does not sum up from the supports itself.
- **Tectonic Slams** (`0x141e77b90`): a pair per `number_of_dual_cascade_aftershocks`, 30° to each side of the aim, 2 × the
  aftershock's own radius × 80 % ahead for the first, as much again for each further one, 850 ms apart. 35 % less damage, 30 % less
  area. Not done: the client leaves out those whose place is blocked (`0x141e78880`). Its 15 % less attack speed goes into the record
  as one whole percent, like every attack's.
- **Ancestral Boost by the kind of skill** (KeywordPopups `AncestralBoost`): a Strike gets two spirits that echo it on others at half its
  damage and no 30 %, also when the boost is the next attack's (Ancestral Advantage, a heavy stun's); every other skill gets the 30 % and
  the area. Skills of type `CannotSpiritStrike` (Disengage, Blood Hunt, Siphoning Strike, Elemental Siphon, Gathering Storm, Tasalio's
  Charge, Skewer) are never echoed: Ancestral Call excludes the type; that Ancestral Cry's spirits keep off too is inferred from its name.
- **Fist of War** and the Ancestral Boost (`0x142825dd0`, `0x142825830`): a slam deals 30 % more damage over 25 % increased area, once
  every 6, 4 or 10 s (I, II, III); Fist of War III doubles both. Not done: the client's buff that shows it.
- **Ancestral Inferno**: the same boost for a fire spell the player casts, every 6 s (`0x141d82323`); a held spell keeps it for its repeats. The client's
  action finds the boost out itself, this one and that of Ngamahu's Fire, from the two supports' stats in the record (1.0.1: `0x141d92d30`).
- **Vampirism** (KeywordPopups VampiricBoost): one use of the skill every 6 s deals 30 % more physical damage and leeches 30 % of it as life.
- **Vampiric Boost by a life flask** (Vial of Tainted Blood, `next_strike_is_vampirically_boosted_after_using_life_flask`, `LateNodes.cs`): the next Strike has it, one strike however many flasks. Inferred: it waits without an end, and a strike that is boosted already takes it too.
- **Jagged ground** (Tectonic Ground, under each aftershock, 4 s): 40 % slower on it (buff `jagged_ground`), as wide as what made it.
  Its time takes increases of skill effect and ground effect duration. Unstable Ground: 20 % more damage taken on it. It lies only with
  `Game_POE2_GROUND_EFFECTS=1`. Jagged Ground lays its own for 8 s where the slam lands, when the use consumed an endurance charge.
- Our reading: each hit of a slam with several (Rolling Slam) is an impact of its own with its own aftershocks.

- **Where a slam strikes** (`SlamReach`, client `0x1420fe960`): at the contact event of the player's clip, its position turned the way he
  faces, however near the aim is: 9.8 cells ahead for Earthquake, Earthshatter and Volcanic Fissure, 5.1 for Sunder, 11.5 for Rolling Slam,
  19.4 for Supercharged Slam, 8.8 for Stampede's end, counted from where its leap has brought him by then (`0x141e80dc0`; the clip moves him all of its 24.3 cells, a wall
  or a body stops him), 4.5 for Shield Wall. It is not the weapon's reach. A skill used at a place (Forge Hammer, what falls from the
  sky) goes to the aimed place, as far as its maximum action distance; Hammer of the Gods within 64 cells (`0x1416c7830`).
- A further set's `active_skill_base_area_of_effect_radius` is added to the main set's, unless the set ignores that stat.

### The Warrior's slams

Each file's summary has the client addresses, and says what is inferred.

| Skill | File `InstanceSessionPoe2.` | Tests |
|---|---|---|
| Sunder, Sundered Armour | `WarriorWaves.cs` | `WarriorSlamsPoe2Tests` |
| Earthshatter, Volcanic Fissure, Molten Fissures | `WarriorFissures.cs` | `WarriorFissuresPoe2Tests` |
| Molten Fissures: every 4 s from where they start (0x141fe7c21), by warcries from the place nearest to the warcry (0x141d9a9eb); Jagged Ground at the end of an empowered fissure (0x141fe99b0) | `LateNodes.cs` | `LateNodesPoe2Tests` |
| Molten Forge's anvil, Hammer of the Gods | `WarriorSlams.cs` | `WarriorSlamsPoe2Tests`, `WarriorGloryPoe2Tests` |
| Leap Slam | `WarriorLeaps.cs` | `WarriorLeapsPoe2Tests` |
| Molten Crash (of a unique, no uncut gem gives it): the leap, by Leap Slam's three rules | `WarriorLeaps.cs` | `MoltenCrashPoe2Tests` |
| Forge Hammer | `WarriorHammer.cs` | `WarriorHammerPoe2Tests` |
| Supercharged Slam | `WarriorCharge.cs`, `PerfectTiming.cs` | `WarriorChargePoe2Tests` |
| Stampede (start clip 270 ms, one run's clip of 46.6 cells whatever the aim, the end; it starts from the hands' distance and 45 cells more, which the record tells the client) | `WarriorStampede.cs` | `WarriorStampedePoe2Tests` |
| Shockwave Totem's jagged ground | `WarriorTotems.cs` | `WarriorTotemsPoe2Tests` |

Leap Slam's time (`0x141d7b2aa` -> `0x141d858a0`): the weapon's time with the level's added time and `skill_added_attack_time_by_distance_ms` x the jump's share of its
range, together over the attack speed, then `total_attack_time_+_ms` (no 1.0 gem has it), and no less than `skill_minimum_use_time_ms`. The range is 60 cells x (100 + %) / 100 and
the step over the attack speed, rounded half up (`0x141d5eee0`, `0x141d5ef80`); it is 20 cells instead of 60 while the action's +0x3f8 is below its
+0x3fc: the repeats left and the repeats in all (`0x141d7b010`, `0x141d7b970`), so in a repeat.
The way is the player's cell to the aimed one, without rounding or limit (`0x141d85fa0`); the record has the stat, so server and client keep the same
time (`LeapTimesPoe2Tests`). Molten Crash is the same. Devour (`0x141ebf4e0`): the range is 60, the way ends 70 units before the target, behind her when
that is nearer (`0x141ebf810`), and its near and far speed divides the way's time too (`0x141ec0b80`). The client holds the minimum for these too:
`0x141d7b0a0`, which times every action, leaves the added time and the minimum out only for a channel's loop and end. Leap Slam's 650 ms never decide, as
its levels add 650 ms to the weapon's time. Not seen in the real client yet.

Molten Blast (`WarriorMoltenBlastPoe2Tests`). With two maces the projectiles take turns between the weapons ("distributed between your weapons"; the
main hand first is inferred). `active_skill_projectile_speed_+%_variation_final` V rolls each projectile's speed at its release (`0x141cfdce4`): x (1 + u),
u even in -V/200 to V/200, TinyMt of the action's sequence, the copy's number, the caster, the repeats left, a byte that is 0 here, then 0, 0, 0. A copy's
number comes from one counter for the action and all its copies (`+0x1b8`, `0x141c1f190`), the first is 2; so one projectile is 2 and its eight shards
3 to 10. Before that roll the speed is the row's 1600 units a second over `molten_blast_projectile_speed_as_%_of_attack_time` (150) of the attack time in
seconds (`0x141f91e60`, the class's own answer to virtual `+0xa50`, which is the plain row's speed for others, `0x141d0b690`); the shards get the
same number (`0x141f91c52`), not their own row's 1000. Ours: a repeated use rolls as if it had no repeats left. The main volley of every attack
and spell rolls so too (Lightning Spear 25, Ethereal Knives 110, Soulrend 25; `ProjectileSpeedVariationPoe2Tests`), with Scattered Fragments' 90 upon it and, when more
than one flies, `..._if_multiple_projectiles` added (build 27643583: `0x141d0de80`). A volley's index as the copy's number is inferred. Not read by the server:
the stat of Falling Thunder's projectiles, Ice Shot's shards, Volcano, Toxic Growth and the grenades, which leave by other ways.

Open: Leap Slam's own clips for jumps under 30 cells.

Molten Crash's fissures are read, not built (class vtable `0x1438fe320`): both of the clip's hit events (`0xd8ea`, `0x9318`) slam and
send fissures from there (`0x141d5eac0`, `0x141fe7030`); the first also spends `molten_crash_optionally_consume_X_rage_for_fissures`
Rage if it is there, for `molten_crash_number_of_additional_fissures_from_rage_consumption` more. The count is
`base_number_of_fissures` (1 when none) + `number_of_additional_fissures` (`0x141c24820`); the first goes straight on, the others
30 degrees apart to alternating sides, 1 to 10 cells longer (`0x141c248b0`); at most `molten_crash_max_number_of_fissures` stay.
Missing: the bear's clip times (`metadata/characters/timelines/uniques/vesselofwrath/moltencrash.atl`).

## Warcries: Intimidate and what they empower

- The cooldown: GrantedEffectsPerLevel `CooldownBypassType` 1 lets an endurance charge stand in for a use that is not back (Infernal,
  Seismic, Fortifying and Arctic, Ferocious Roar, Intimidate; Whispers of the Damned has 5, none). The client counts free uses plus
  charges (`0x141c25733`; build 1.0.1 `0x141c35060`). Its key press asks the same (1.0.1 `0x1401df960` → `0x14223c180` → `0x14223cad0` →
  `0x14223c8e0`): with no use free it goes on only by the skill's bypass type and the charge that belongs to it. It has the type from the
  skill's record alone, the byte after the cooldown's milliseconds (skill `+0xec`, `0x1422b6e10`): 1 endurance, 2 frenzy, 5 none, which
  is what every skill recorded on the official server has (28 Dec, 1.0.1). The server sent 0 there, so the client sent no such use: in
  the lab a second Seismic Cry 1.4 s after the first never came, with 3 endurance charges or with Enraged Warcry. Now it sends the type
  (`SkillCooldownPoe2.BypassOf`, switch `Game_POE2_COOLDOWN_BYPASS`, `CooldownBypassPoe2Tests`); not seen in the client yet. On the server such a use costs one charge and
  starts the running cooldown anew with its whole time
  (`0x14222e9b0`, `0x1422a504e`), both at the cry's contact, where any use of it is spent ("When a cooldown starts" in PORTING-POE2.md). Enraged Warcry takes 20 (15) Rage instead; then the charges count no more.
- Raging Cry: 4 Rage per whole 5 Power counted, the least once when any is there (our reading of
  `warcry_minimum_benefit_if_monster_power_present`, which Infernal Cry and most others have).
- Exposing Cry: what the warcry itself hits (Seismic Cry, Arctic Howl) has Exposure to fire, cold and lightning for 5 s
  (KeywordPopups `Exposure`: −30 % total resistance, 15 / 30 / 50 % less of it on magic / rare / unique; buffs `exposure_fire`, ...). The
  hit itself meets the resistance as it was. `ExposeMonster` is there for the other sources of Exposure. Potent Exposure's
  `exposure_effect_+%` raises what that Exposure takes; of two on one monster the stronger acts (ours: the client has no reader).
- Blasts a support sets off (`InstanceSessionPoe2.SupportBlasts.cs`), each a skill of its own at the gem's level: Armour Explosion's
  Fiery Explosion where a hit breaks the armour fully, Impending Doom's Doom Blast where a cursed monster dies (stored uses), Imminent
  Doom's where the curse comes off a living one, up to 0.4 s later. Inferred: every delay in that range is as likely, and a death is no
  removal for Imminent Doom. The skills' data are in gems.json "triggered" (gems.py).
  Fiery Death: an enemy that dies while the supported skill's ignite is on it explodes for 10 % of its maximum life as base fire damage.
  Elemental Discharge: a hit takes ignite, freeze and shock away for damage of those types only (inferred: nothing is taken while it is
  on cooldown; the table holds its 1 s at level 1 only, 0 from level 2 on). Wasting Hex: damage over time on each cursed enemy, the constant 5000 a minute plus the level's. Reprieve: a paid use
  slows those within 3.5 m by 40 % for 1 s, every 10 s.
- Frostfire: an ignite on a frozen target is 25 % stronger, 25 % more for each consumption the freeze has
  left, and ends the freeze (that the shares add up: inferred). Brittle Armour: armour the skill broke fully also raises cold damage from hits by 25 %, without `Game_POE2_COMBAT_RULES`
  a spell's only; with Storm's Rebuke on cold still 25 %, as `broken_armour_debuff` has one amount and one flag for cold (data); physical hits on a target the
  skill froze break armour by the damage dealt.
- What a use spends or has gathered (`InstanceSessionPoe2.SupportUses.cs`). Rageforged: a use takes 10 Rage if the player has it and deals
  35 % more; II keeps the Rage in 30 % of the uses. Rage I to III and Bloodthirst add to the Rage of a hit, once every half second as
  all of it; Rage III's attack speed is one more increase below full Rage (`0x14270d62a`).
- Ancestral Crescendo (`final_strike_is_ancestrally_boosted`): the final strike of a sequence has the two spirits of Ancestral Call each time.
- Electromagnetism (`InstanceSessionPoe2.ShockingRift.cs`): a hit with three shocked or electrocuted enemies within 4 metres, none of them in a
  rift, consumes the shocks and opens a Shocking Rift there. Its five pulses come 850 ms / (1 + 25 % per shock consumed) apart, each 20 % stronger
  by the pulses before it, the last with its own damage; it hinders for 0.9 s. The client's own class (`0x141e37b00` to `0x141e38b40`) gives the
  intervals, the last pulse, the limit of three and the pull (a tornado's, 0.5 s long). The client is told of it, and the pull done, with
  `Game_POE2_SHOCKING_RIFT` (on): not seen in the real client.
- Cloud of Vipers (`InstanceSessionPoe2.CloudOfVipers.cs`): each 330 ms a viper of the gas cloud bites the enemy with the fewest of them, two at the
  most on one, 15 % slower for a second by each. Read as Entangle's vines, whose stats and buff class it shares; one per bite and one enemy per
  bite are inferred. The buff is sent with `Game_POE2_CLOUD_OF_VIPERS` (on): not seen in the real client.
- [Scattered Fragments](https://poe2db.tw/us/Scattered_Fragments) uses its 1–90 distance limits and a normally distributed angle
  within the cone or each radial sector. A warcry or Freezing Salvo can target scattered ice after its estimated landing.
  The estimate uses the fragment's projectile speed, its own modifier, 30 % more speed and the variation stat of 90.
  The width of the distribution, per-clone speed roll and horizontal flight time are inferred. The fuse is unchanged.
  Ordinary fragments still count as grounded immediately. Native trajectories are unverified.
- Adhesive Grenades II (`InstanceSessionPoe2.FuseAndGround.cs`) adds 10 % more hit damage per whole second at rest, capped at 40 %,
  following the [1.0.0 notes](https://pathofexile2.com/community/post/683/comment/1831) and [gem text](https://poe2db.tw/us/Adhesive_Grenades_II)
  despite `500_ms` in the stat names. Both ordinary and planned grenades count from the estimated first landing to each actual burst.
  Ordinary grenades do not yet bounce on this server, so neither tier's change to the flight path has been established.
- Planned Fuse (`InstanceSessionPoe2.GasClouds.cs`): the grenade does not go off by its fuse, by an impact or by Explosive Shot, only by a
  Detonator's area or projectile, with 40 % more damage. It lies without an end (the data gives none). Four at the most for the skill; the
  oldest goes without a blast (inferred). A Cluster Grenade's small ones keep their own fuse (ours). Not seen in the real client.
- Styrn's Ferocity: physical damage over time breaks the armour of a crushed target too, by the damage dealt.
- Ancestral Call: a use of the skill is Ancestrally Boosted once every 5 (I) or 3 (II) seconds: two spirits echo a strike for half its
  damage each, and a Tempest Bell brings two more bells as far as its limit goes. What the client draws of the spirits is not looked at.
- Combo Finisher: its count is added to the skill's own (`0x1427c0910`), and the use waits for it. Culmination: other strikes give the
  skill Combo, ten at most, and a use takes it all. Practiced Combo's chance is the striking skill's. Open: how the client learns a
  skill's count. It keeps it with the action (`+0x328`, set at `0x141c1bda0`) and the server sends nothing for it.
- Heightened Charges doubles what is counted per charge (Rally, a skill's own charges). A benefit that only asks whether a charge was
  consumed (Ferocity, Tumult, Potential) stays the same: the client tests the count against 0 (`0x141d81537`). *Inferred*: one roll for
  a use's charges of a type, its chance added to the player's.
- Volt: 4 charge for each metre since the last use, 40 at most, the count of the buff `support_static_charge` (`0x141d7e811`); the use
  takes all, gains 1 % as lightning for each and chains charge x N / 40 times (`0x141cf3359`). Several skills with Volt share the one
  buff, which then shows only one of them.
- Surprise Attack blinds what was on full life before the hit; Blinding Potency's increase is in the one sum with the player's
  (`0x142709280`).
- What bends an ailment (`InstanceSessionPoe2.SupportAilments.cs`): Inferno's refreshed Ignite, Prolonged Electrocution's jolts
  (`jolt_debuff`), Chaotic Freeze, Neural Overload (`0x14221ab7f`), Stormfire, Wildfire, and Combustion's buff `fiery_demise`, which bursts
  at the monster's death (time `0x142730230`). *Inferred*: Stormfire's lightning meets the lightning resistance; Wildfire's Ignite is as
  strong, lasts the remaining time and spreads once.
- Gambleshot: one draw below 300 from the use's sequence and the player's id gives fork, chain or pierce (`0x141cf37d8`), so the client's
  arrow does the same. Payload: a draw from 0 to 99 for each grenade, the second blast 0.5 s after the first (`0x141d3fb3e`).
  *Inferred*: which draw is which grenade's.
- Spectral Volley, Staggershot and Twinshot (`InstanceSessionPoe2.SpectralArrows.cs`): each attack adds a spectral projectile, at the maximum
  the oldest goes (`0x1423d3e40`). They fire one after another once none came for the time, which no duration modifier changes
  (`0x142821c90`). *Inferred*: where they aim. Open: the client draws them from the buff `support_spectral_arrows`, whose data are not known.
- Alignment I and II (`InstanceSessionPoe2.Alignment.cs`): the client makes the object that shows the direction itself (`0x1422a2da6`) and rolls
  each new one from the player's id and the sequence of the attack that matched (`0x1423e28c0`), a second after it. The server rolls the
  same and sends nothing. Within 40 degrees counts (`0x1423e2440`). Not seen in the real client yet.
- Astral Projection: a nova's middle is the target location (`0x1427cb530`; the record says `virtual_self_targeted_skills_target_location_instead`), its ground and its cascades with it, a warcry's
  too (*inferred*: its range and its echoes' place), and that of the attacks Elemental Sundering and Blade Conduit
  (`InstanceSessionPoe2.AttackNovas.cs`). Without it Blade Conduit goes round the player and leaves Shocked Ground for its 4 s, as large as
  the nova (*inferred*).
- Cursed Ground (`curse_apply_as_curse_zone`): where a curse lands lies an area for the curse's duration (*inferred*). Who comes in is
  cursed, who goes out is not any more; at `maximum_curse_zones_allowed` the oldest area goes. It is drawn by an object the server makes, MiscObjects `CurseZoneBase` (the
  client's code only preloads it, e.g. `0x1416ef3b0`): its type has no model and gets the curse's `..._curse_zone` (MiscAnimated, in
  `Poe2SkillObjects100.CurseZones`), the owner, and `is_persistent_curse_zone` = 1 as base data, on which its script plays the clip `loop`.
  Its size is Positioned's scale: the area's radius over the one the model is drawn for (300 units of 0.092 cells), the client's own rule for
  such models (`0x141647a9e`). *Inferred*: that this rule holds here, and that it comes 1 s before the landing (the clips' contact event). It
  dies with the area and is deleted a second later, as its type says. Not seen in the real client yet. An ordinary curse has the same kind
  of model and sends no object yet.
- Exploit Weakness and Biting Frost I: the hit that deals the more damage takes the Fully Broken Armour (the armour is whole again) or
  the freeze away. Mark for Death raises the armour a marked monster loses, Mark of Siphoning adds to what the player's attack hits on
  the marked leech. Fire, Cold and Lightning Exposure lay Exposure to every element for 8 s when the hit ignites, freezes or shocks.
- The masteries raise the level of the skill they support, so its record, damage and cost are the next level's. Blazing Critical and
  Overpowering Fury give their buffs (`blazing_crits`, `fury`) for the damage gained.
- Cadence: the client reads both halves from two invisible buffs that name the skill. The stacks of
  `number_of_times_attacked_with_skill_recently` times the percent go to the action's speed (`0x141d84463`), and
  `skill_disabled_by_support_measured_speed` refuses the use (`0x141c19af0`). A sustained skill's gain over time is not built: the client reads the stacks again at each new round of its
  action (`0x141d95510`) and starts none while the second buff is on (`0x141c29510`), but when the server adds a stack is in no table and not in its code.
- A curse's duration: the skill's own with its modifiers, times Abiding Hex's and Imminent Doom's "more" (`0x142734130`, `0x142734380`).
- Focused Curse halves the delay: `curse_delay_duration_ms` × (1 + `curse_delay_+%`) × (1 + the support's final), `0x1427ddbbe`.
- Until this fix these supports changed nothing in play: Heightened Curse (`curse_effect_+%` came from the player only), Supercritical's
  critical damage bonus (one more input of the client's sum, attacks and spells), Infusion Inhibitor's damage (its condition was never
  met), Deadly Herald (the same) and Embitter. With `all_damage_gained_as_cold_instead` every gain counts for cold and for no other type
  (`0x142662910`, `0x1426652a0`, `0x14265bfc0`), the player's own gains too.
- A warcry's area takes its supports and the player's area.
- Ritualistic Curse: the curse's area and delay. Shock Conduction passes the hit's shock on to those near (inferred: the same shock,
  which goes no further). Bounty: flask and charm charges on a kill,
  and more 4 s after it. Drain Ailments: a debuff with damage over time takes all ailments of one random type and
  deals more. Life Leech III: the leech goes on at full life. The Inhibitors: more damage while the player has that infusion, which the
  skill does not consume.
- Defy: five enemies within 3 m are "Surrounded" (as for the other stats); the hit's damage is the better of two rolls, and II lets the
  skill be used without enough mana, for what there is.
- A warcry's own hit (Seismic Cry, Arctic Howl) its supports' damage. It breaks armour by the player's "Break Armour equal to {0}% of Physical Damage
  dealt" and "of Hit Damage dealt" as well: neither text names attacks or spells, and Battershout forbids it (`Game_POE2_CRY_BREAKS_ARMOUR`, on).
- Echoing Cry: two echoes, 1.3 and 2.6 s later, each the whole cry again as an action of its own (`0x141d99480`); the area is half, times 2 and
  3 for the echoes (100 % for each time it echoed, `0x141d9ae83`), the hit 40 % less, the power counted half, cut to a whole number
  (`0x141d989d7`, so one normal monster counts nothing). It can be used after 10 metres, as Hit and Run, and an endurance charge does not
  help there. Text against data: the text says "0.5 second delay", the support's stat 1300 ms, and the client's `warcry_echo_delay_ms`
  (`0x14277b8d0`) takes 500 only without that stat, so the server waits 1300. *Inferred*: an echo is round the player where he then stands,
  and what it empowers takes the place of the cry's before, as a second warcry does.

- Warcries empower melee attacks only (KeywordPopups `Warcry`): a bow's or a spell's use does not spend one. A skill's own
  text goes before it: Whispers of the Damned says "subsequent Attacks", so any attack spends one (not a crossbow's loading).
- Intimidate (`InstanceSessionPoe2.Intimidate.cs`): the monsters in its radius (40) take 10 % increased damage, which adds
  up with a shock, and deal 10 % less for 8 s (`warcry_intimidate_for_ms`; KeywordPopups `Intimidate`; buff `intimidated`; its message carries no
  values, its picture is a layer on the skin, `debuff_Intimidate.epk`).
- A hit of an attack it empowered sets off TriggeredIntimidateShockwavePlayer (gems.json "triggered") round the monster
  struck: radius 14, its own damage multiplier, at most `insulting_cry_max_triggered_shockwaves_per_action` (5) for one
  attack ("on up to the first 5 enemies Hit", so one an enemy: inferred). The client draws it as an action of the player (TriggeredInsultingCryShockwave, 0x1416278f0): the place is the
  action's target, the radius its record's stat (0x141e2e280); data of the action would be an angle in degrees
  (0x141e2e200), not sent.
- Whispers of the Damned (`InstanceSessionPoe2.LinkedFates.cs`, texts in whispers_of_the_damned.csd): the monsters in its
  radius (60) are linked for `base_skill_effect_duration` (buff `shadow_dark_whispers`). Chaos damage one of them takes
  makes every other one lose 25 % of it as life, less 10 % per linked target up to 50 %. Life loss meets no defence and is
  not shared on. The attacks it empowers gain 30 % (level 1) of their damage as extra chaos, from their own use on
  (`AttackUse.ChaosGain`), so a projectile keeps it in flight.
  Our reading: the one struck counts as a linked target too, overkill is not shared, and chaos damage over time is shared by
  the same percent (the client has a separate `dark_whispers_cry_share_%_damage_over_time`, which the gem does not carry).
  Not done: attacks that are triggered are not empowered (the text says "you use or Trigger").
- Arctic Howl (`InstanceSessionPoe2.ArcticHowl.cs`): hits what is in its radius (55) with its own cold damage, knocks it
  back and freezes what is primed for freeze (KeywordPopups `PrimedFreeze`: 40 / 50 / 60 / 70 % buildup by rarity). Only when
  something is frozen by it, or a frozen monster is hit, does it empower: any attack, with the level's added cold; a slam
  among them leaves chilled ground for `base_secondary_skill_effect_duration` (4 s); minions' melee attacks add their own cold
  for 8 s, which chills and builds up freeze, with the gem's quality more of it (`wolf_warcry_buff_freeze_buildup_+%`). The cold is not multiplied by the power, whatever the stats' names say: the client copies the values as they are
  (0x141dc4680 to 0x141dc4709) and the skill's texts name no power.
  Our reading: the chilled ground covers the slam's own area. Not done: the change into the werewolf, the allies' cold for
  minions that shoot or cast, increases to the howl's own damage (as Seismic Cry's).
- **Corrupting Cry** triggers Corrupted Cry (`TriggeredCorruptingCryPlayer`, `...TwoPlayer`; gems.json "triggered") at the cry's level: each enemy
  in range gets `skill_corrupted_blood_amount_to_apply` (13 at level 1 to 1458 at level 20) × its Power, a unique one half. It comes after the
  cry's own hits (inferred), so they take none of it away. The triggered skill's action (AddBuffToTarget, start `0x141d88c40`) draws nothing of its own, only the buff; it is
  not sent. The buff `corrupted_blood` is: its trailing list is the whole amount, 0 and the hundredths (`0x14245be70`; what the second number
  means is not known). It would be sent again whenever the whole amount changes, for the player's Corrupted Blood on monsters only, but
  no real client has been seen with it: sent by default since 2026-12-28 (`Game_POE2_UNTRIED=-corrupted_blood` closes it). An empty list makes the client read the first of the
  buff's own values without a check (`+0x160`, `0x14245bb82`). Two things keep that from ending it, whoever the source is: with
  a list of three the branch is not taken (`0x14245bb79`), and the buff's constructor (`0x1420b8030`, called on the way of `0x1eb` from
  `0x1420de276`) fills the values with zeros up to the row's GrantedStats count (`+0xdc`, `0x1420b82df` to `0x1420b83d9`), which is 1 for row 251.
  The value the message carries for it is none, as the row is no recovery: only the list holds the amount.

## Corpses, and what calls Raging Spirits

- KeywordPopups `Corpse`: "Generally, slain Allies do not leave usable Corpses", and those of unique monsters "cannot be
  destroyed or consumed". So Raise Zombie and Detonate Dead take neither; before, a zombie that fell was
  raised again and again. Unearth's text adds "dead Reviving Minions": it alone takes the bodies of persistent minions.
- Raging Spirits (texts of `skill_raging_spirit_per_x_radius`): a fire spell's projectile summons one where it hits, a fire area
  spell one per 1.5 metres of its radius when it goes off, at most `skill_raging_spirits_max_per_action` (2) for one action. A
  spell that hits nothing with its projectiles summons none. The burst of a projectile (Fireball) does not count beside its
  impact (our reading). A fire curse is such an area spell (Elemental Weakness, Flammability). A triggered spell summons none:
  "Triggering a Skill does not count as using it" (KeywordPopups `Trigger`), and an Invocation triggers too. The areas of Spell
  Echo and Spell Cascade count beside the first one, within the same 2: from build guides, no client text says it.
  Not done: spells of meta gems' minions, and fire spells outside the spell engine (Detonate Dead).
- **Ravenous Swarm** (`InstanceSessionPoe2.RavenousSwarm.cs`; on by default since 2026-12-27, `Game_POE2_RAVENOUS_SWARM=0` turns it off:
  then the skill does nothing, reserves nothing and its record names no Spirit cost): while the skill is on and an enemy is within 4 metres of the player, one swarm every 0.5 s (faster by the cooldown recovery
  rate), at most 3, 5 at gem level 20, more by a support and the temporary minions' limit (`0x14280fa90`). They are untargetable, lose no life, attack only enemies within those 4 metres, always poison and
  break 1 to 127 armour by the gem's level. Ours, as no table or text has it: they last until the skill goes off, come up beside the
  player and walk like other minions. Inferred: their monster level is that of other minion gems. Not done: the area of their hit.
  What the player sees is a task of the client on the player, "RavenousSwarmManager" (0xebc4, class `0x143958e70`; sent only with
  `Game_POE2_SWARM_CLOUDS`, on since the real client showed the insects on 2026-12-27, `0` turns it off), because the swarm's own model is empty: it hangs the insects
  (`locust_Minion.ao`) on each object it lists. Attached with u32 skill id, u16 count, u32 object ids; update u16 0 + u32 skill id, 1 + u32
  object id (one more), 2 or 3 + u32 object id (idle_01 or aggro_01_grp), 4 + u32 object id + float base speed, all raw. The speed is 0 until
  told. An entry whose object was not looked up yet is dropped by the next entry, so they are sent 0.2 s apart. Inferred: when aggro_01_grp plays.
- **What the client draws only when it is told, or only while an invisible monster of ours is there** (build 27491293, read from the client's
  code, not yet seen in it; each switch is on, `=0` turns it off):
  - `Game_POE2_FIRE_RUNES`: Ruzhan's Gambit (`InstanceSessionPoe2.DjinnLooks.cs`). S→C 0x1fb for the djinn, action DjinnFireRune, with six raw u32:
    the cell, 0, the runes, 0, 1 (0x141771d90). The client rolls the places itself (0x141f60ec0), so the server rolls the same ones, and also
    the server's runes lie there. The object with an empty type that was sent for a rune is gone.
  - `Game_POE2_DJINN_KNIVES`: the burst of Kelari's knives. The same message for DjinnKnifeThrow: the thrower's cell, the count, and for each knife
    its cell and the seconds to its burst as a raw float (0x141f62c20). Inferred: those seconds.
  - `Game_POE2_FLOATING_SWORDS`: Seething Metal. A triggered action (S→C 0x1f9) for each generation with four numbers: the keeper's sequence, its
    clone, the new swords, a flag (0x141f7d990). The client ends each after the skill's duration and fires them itself.
  - `Game_POE2_MONSTER_WARNINGS`: rare monsters (`InstanceSessionPoe2.Warnings.cs`). The healing nova's telegraph, and the build-up of burning, chilled
    and shocked ground on the corpse before the ground comes. No message of their own: the modifier's invisible monster with its owner and its
    shared state `epk`. Inferred: the ground comes after 1 second; without the switch it lies at once. As it comes the daemon strikes with its own nova (S→C 0x1f9),
    one hit within 18 units of it, and goes a second later (ours).
  - `Game_POE2_DJINN_COINS`: the coins of the Disciple's djinns, a task on the player (DjinnCoinManager 0x8d78, class `0x143956928`): attached with a u8 count;
    update u32 0 + u32 key, u32 art, u32 object id of the djinn, u8 whole; 1 + key + another object id; 2 + key (falls, gone); 3 + key (whole again); all raw. The art
    is the HASH32 of a MiscAnimated: WaterDjinnCoin, FireDjinnCoin, SandDjinnCoin. While the coin is whole the djinn is faded out; the client breaks it itself as the
    djinn begins an action (`0x1421220c0`), and only the server makes it whole again. So a djinn with a coin does not walk after the player but is placed. Ours: the key is
    the djinn's object id, and the coin is whole again when the action ends.
  - `Game_POE2_LASER_SPOTS` (on unless `0`): the beams, balls and storms that bosses send along the ground (`InstanceSessionPoe2.DaemonPaths.cs`, the table MoveDaemon). Each is an
    invisible monster whose creation draws it; the server creates it at the move's contact, lets it stand, then glides it (S→C 0x1e0), and the hit goes where it is, once for
    each move. The Vaal statue and its map copies, Mektul, Jamanra, Phanos, Nero, Caelus, the Vermin Lord, Siro, and the maps' blood pool, snowball and sand
    tornado. Inferred: what the columns of MoveDaemon mean (from the rows that mirror each other). Ours: how wide a beam strikes, six marks for the
    statue's three attacks that have no daemon (wall to ball, triangle slam, snake barrage), one hit for a whole barrage. The vomit only shows.
    Caelus' sword strikes by the one skill of its own monster (`GAImperialGraveyardKnightTrackingSwordSlash`): GeometryAttack row 1391, a rectangle 5 cells ahead and 2 wide, with
    that monster's attack (67 % damage) and no more often than its attack time (1.5 s, MonsterVarieties). MoveDaemon row 5: 50 cells a second for 300 cells, so 6 s. Inferred: that it
    turns after the player by the row's 0.05, although the switch beside that number (`_31`) is off (no other row with one daemon has the number without it). Ours: at a wall it is over,
    and after his death it goes on for at most one step (0.33 s) without striking.
    One with a body of its own (Jamanra's ball) rises first (its type's Emerge) when that fits before it moves, and its state `move_daemon` is 1 on its way
    (its type's .ot plays the loop by it). The scripts keep the daemons back when they are made, and each travel
    with a seed makes a new area, whatever the seed (seen on 2026-12-27: 62 adds kept back instead of 61, the ball created twice).
  - Not built: Ketzuli's sun wall. Its monster has no picture (InvisibleFire); its type only preloads the explosion DischargeFireCelestial, which the server would place;
    where, how many and when is in no table or file of the client.
  Drawn by the client itself, so nothing to send: the rods of Stormcaller Arrow and Phantasmal Arrow, Graven Stakes.
- Open: how long a skill's minions last after their gem is taken out. The data names no time; the server leaves short-lived
  ones until their own time is up. Also open: the client draws a red target bar on an own Raging Spirit.
- **Gorge** adds its charges to the life and the mana flask for each corpse a supported skill consumes, with what the player gains more
  of them; **Corpse Conservation** leaves the corpse by its chance. All skills that use one go through `ConsumeCorpse`.
- Not done: frozen monsters leaving no corpse (`Shatter`).

## Gems moved by hand

The skill slots are inventory 63, and the client moves a finished gem in and out with the grid's own messages: wire 0x2f
(pick up) and 0x31 (place, x the slot, y 0). `InstanceSessionPoe2.GemSlots.cs`; tests `GemSlotsPoe2Tests`.

- The client's placement check (`0x142139840`, case `0x14213a350`, build 27491293) refuses a support gem, a slot that is not
  open, a gem the character does not meet the requirements of, and a gem another slot holds already. The slot's own gem may
  be exchanged for the same one. The server refuses the same with no answer.
- Requirements (`0x14210b480`): the character level of the gem's level (`Poe2Gems.Gem.RequiredLevel`, ItemExperiencePerLevel
  Level), then `round((percent / 100)^0.9 * ((level - 3) * 1.7 + 5)) + 4` of each attribute, none at 7 or less
  (`0x14290c070`), after the character's gem requirement stats (`0x1429186a0`). A socketed support asks for its level only,
  at the use (`GemUnusable`, poe2-gem-requirements.md).
- Answers: the slots' 0xde, the cursor's 0xde (twice for a swap), the Actor's skills (0x2f9: added, or removed), and for a
  placed gem the skill list (0x66). A gem keeps its supports on the cursor, in the bag and in the save
  (`SavedCraft.InherentSupports`). The skill bar keeps the slot's skill id, so a gem put back is on its key again.
- **The save** (`Character.SkillGems`): one `SavedGem` for each gem in a slot and one for each gem in its sockets. `SavedGem.Item`
  has the gem as a `SavedItem` when there is more to keep than its level: quality, corruption, three to five sockets
  (`SavedCraft.GemSockets`, empty ones too), a rolled experience. It is null for a gem as it is cut and in every older save,
  which load unchanged; a server from before the field reads the rest. The bag, the stash and the cursor save the number of
  sockets as well.
- A corrupted gem is not raised by an uncut one ("A corrupted item cannot be further modified", ClientStrings
  TutorialPanelGlossaryContent19). Its supports can still be changed (not checked in the client).
- The quality adds its stats to the skill (`GrantedEffectQualityStats`), a longer duration and a higher minion limit among them.
  A gem whose effect is a second one (Ghost Dance, the Standards, Caltrops ...) has its quality stats there: `SecondEffect`
  (`InstanceSessionPoe2.HitTriggers.cs`) gives that effect with the gem's quality. The reservation efficiency of the quality
  counts for its own gem only (`Poe2PassiveStats.ReservationEfficiency`, `own`).
- `active_skill_area_of_effect_+%_final` on a gem itself (the second quality of Enfeeble, Leap Slam, Snap, Thunderstorm) widens that skill's own area, in every stat set
  that has none of its own.
- To check live: the ingame move both ways, and that no message is missing for the panel.

## The hands' own skill on the skill bar

The client puts no skill on the bar by itself: its bind function `0x1424f8140` is called by the skill picker (`0x140be1791`)
and a gamepad tutorial (`0x141102970`) only, and every other slot comes from the server's skill list (0x66). So the server
binds a weapon's own skill (its attack, else the spell it grants) when the hands get it: on the slot of the last weapon's skill when that one is gone, else on the left mouse button (slot 0) when it is free
(`PutHandSkillOnBar`; `WeaponSkillBarPoe2Tests`, all classes). Bare hands have Punch (`SkillGemPlayerDefaultUnarmed`,
effect `MeleeUnarmedPlayer`; the client's gem panels know it as a skill of the character, `0x140f6ce90`, `0x140b8fc50`): it
takes the left button when that is empty or has the skill of a weapon that came off, and gives it to the next weapon's
skill. The weapon's other keys keep its skill, greyed. A character who enters with nothing at all on the bar gets the hands'
skill too. That the slot is the left button is our choice: `Characters` names no slot and no capture shows the
official server's. Skills of gems are not bound; the player picks their key.

## Animal forms

`ShapeShiftForms` rows 1 (bear), 2 (wolf) and 4 (wyvern); a skill's form is in its ActiveSkillTypes (Shapeshift with Bear, Wolf
or Wyvern). The client changes the form by itself when the action starts (seen live: Furious Slam, Lunar Assault), so the server
sends nothing for it and keeps the same state from the same actions (`InstanceSessionPoe2.Forms.cs`).

- Devour (`InstanceSessionPoe2.Devour.cs`): its action starts only on a corpse or an enemy in culling range less than 60 cells away
  (0x141ebf6b0). From 30 cells she leaps to 70 units before it and strikes the area there; from 50 on with
  `wyvern_devour_far_target_attack_speed_+%_final`, under 30 with the near one (0x141ebf810, 0x141ec0b80), and
  `skill_added_attack_time_by_distance_ms` × distance / 60, which the speed divides as well (0x141d85fa0). Extra corpses lie within the skill's area round the target.
  Clicked on a healthy enemy beside a corpse the start names the corpse: named the enemy, the client dropped it (1.0.1: `0x141ed0100`, live 2026-12-28).
- The client's check 0x141c1f7a0 (1.0.1: `0x141c2f1c0`): a skill with `usable_while_shapeshifted` or `shapeshift_ignore_form_check` changes nothing; for
  any other the wanted form (none = human) is compared with the one the player has. `cannot_shapeshift` refuses it (0x142217170).
- `use_time_+_ms_if_shapeshift_required` is added after the speed when the form has to change (0x141d863a0).
- A bear: 10 armour per level, 30 % of armour also against fire, cold and lightning, an endurance charge per 15 Rage spent. A
  wolf: 30 % movement speed when not sprinting. A wyvern: 50 % faster start of energy shield recharge, 50 % stun and ailment threshold.
- `..._while_shapeshifted` and `..._if_youve_shapeshifted_to_animal_recently` count under their plain names (`Poe2ShapeShiftForms`).
  `InstanceSessionPoe2.Form` tells the form, `FormChanged` announces a change.

Ours, not decoded: picking up and talking leave the form as it is; a new area begins in human form; Rage left over below 15 is
kept. Rampage, Furious Slam and Walking Calamity take 500, 400 and 300 ms longer on all fours, before the speed
(`bear_skills_additional_base_attack_time_when_performing_from_default_stance`, 0x1427110c0). The standing stance is a stat that only the
server could send (nothing in the client sets it); when the official one does is not known, so here a bear is always on all fours.
- A talisman's basic attack is that of the form chosen for its weapon set (`CharacterShapeShiftBasicSkills`: 0 the bear's Maul, 1 the wolf's
  Shred, 2 the wyvern's Rend; gems.json `formAttacks`). "Each form grants a basic attack skill" and "You can change your selected form at any
  time" (ClientStrings 9067, 9066). The buttons on the weapon set's panel send C→S `0x323` (wire `0x351` on 1.0.1, `0x14250e620`): u8 route,
  u8 weapon set, u8 row; enter area has the three rows (`0x142505300`). The server saves them with the skill bar and sends the attack's
  record anew. Default Attack, which stood in for it before, is a human's action: an animal has no animation for it (real client 2026-12-28).
  Inferred: it stands in the place of the weapon's own attack, at level 1 like the others, and a character who never chose has the bear on
  set I, the wolf on set II and the wyvern on set III.

- A talisman takes only the animal skills of its form: "Talismans allow you to use Shapeshifting Skills associated with the Talisman's current
  form" (KeywordPopups 119), "No Talisman has {0} form assigned." (ClientStrings 9032). Each weapon set's stat list has
  `weapon_set_inherent_shapeshift_form` with the form's number (ShapeShiftForms: 1, 2, 4; none without a talisman), sent before the skills'
  records. The client's weapon check looks the number up and refuses another form's skill (1.0.1: `0x1422b6020`), but for one with
  `ignore_talisman_inherent_form_restriction` (Spirit Vessel). A use goes to the weapon set whose talisman has the form. Nothing in the client
  sets the stat. `Game_POE2_TALISMAN_FORMS=0` turns it off.
  Not seen in the real client. By the same reading a missing stat would mean human and refuse every animal, yet the client used bear, wolf and
  wyvern skills without it (2026-12-28), and Default Attack with a talisman, which the check refuses too (`0x23e0`): what differs is not known.

Open: "While you have a Talisman in your active weapon set you will Shapeshift into its associated form" (KeywordPopups 119; here the first
skill turns her), the player's
size in a form, Demon Form, and these passives: penetration, bleeding and maim immunity, thorns, intimidation, companions'
Onslaught, ignite and shock effect on self, spell damage and Arcane Surge on turning back.

### Fury of the Mountain

`InstanceSessionPoe2.MountainFury.cs`; client class with the table `0x143837428`, tests `MountainFuryPoe2Tests`.

- The channel: a start of 36 % of the use time, then a round of the clip for each use time (0x141d7b0a0), an end of 36 %. A round is two pounds,
  the right paw at 200 and the left at 810 of 1200 ms (`Metadata/Monsters/WereBear/Timelines/mountain_fury.atl`; the three shorter clips have
  the same shares), 6.4 cells ahead and 3.7 to the side.
- A pound (0x141f23590) hits its radius and sends out one Molten Fissure (0x141f24280), three when it paid
  `fury_of_the_mountain_spend_X_rage_for_extra_fissures`, which nothing in the data gives.
- Its way: the nearest enemy within 50 cells in the cone to which no fissure of the skill lies within 15 degrees, and it ends there. Without
  one it is 80 cells long and goes into the widest gap between the fissures and the cone's edges, 15 degrees from both; a gap under
  30 degrees is halved (0x141f239b0).
- Inferred: a pound makes the Molten Fissures it strikes aftershock (it is a slam and no fissure); pound and fissure are two hits; letting go
  ends it at once after `base_minimum_channel_time_ms`. Ours: the place in a wide gap is not rolled as the client rolls it, so
  a fissure without an enemy can lie elsewhere on the screen; the bear takes no step to its enemy.

### A bear's and a wolf's cries

- **Walking Calamity** (`InstanceSessionPoe2.WalkingCalamity.cs`): Rage gained at the maximum is its Glory, and while it lasts it gains none,
  alone of all skills (`walking_calamity_cannot_gain_glory` with the active skill 0x462, 0x1427c0afd). Its effects need the bear's form, its
  time runs on without it. The meteor's action is of the plain class (0x1436addb0), so where and when one falls is the server's to
  say; that it aims at a random enemy in the radius, or a random place without one, is ours.
  A large meteor leaves Ignited Ground for its own duration, 5 s (its description file; `Game_POE2_CALAMITY_GROUND`); inferred: as wide as its impact.
- **Ferocious Roar** (`InstanceSessionPoe2.FerociousRoar.cs`): Rage per enemy Power without a cap (only what it empowers has one). A human
  warcry in its socket is triggered instead, with the damage and area of `SupportFerociousRoarPlayer` ("meta" in gems.json). Ours: that
  warcry pays its own cost and has no cooldown.
- **Lunar Blessing** (`InstanceSessionPoe2.LunarBlessing.cs`): 5 s and 0.2 s for each Rage spent, and Moonbeams on a werewolf's melee hits. Its
  buff's object asks for a list of three values and reads none (0x141b40780 is its destructor). Ours: the other beams go to the nearest
  enemies. The cold damage is Wolf Pack's and Werewolf Pack's wolves' too.

### The Warrior's warcries

- Infernal, Seismic and Fortifying Cry: `InstanceSessionPoe2.WarriorCries.cs`, tests `WarriorCriesPoe2Tests`. Infernal Cry's buff
  `infernal_cry` is on the enemies, not on the player.
- Any warcry whose area reaches them shatters Earthshatter's pillars and a lodged Forge Hammer. A pillar bursts 50 ms (give or take 10) after the
  cry's contact. It triggers no other pillar: the client asks for those within 40 cells of it (`0x141e7eac0`) only when the skill's
  `skill_behaviour_variation` is 0 (`0x141e7faeb`), and Earthshatter's is 1.
- Earthshatter's aftershocks are its pillar's explosion, not the fissure again: the client (`0x141e7f090`) asks for them where the pillar
  stands, with the further stat set and its radius. The pillar stays.
- A warcry counts, empowers and starts its cooldown at its clip's contact (about 0.4 of the action), Molten Forge's cooldown starts at its own:
  ActiveSkills `_40` is 2 for them (`0x141c25860`). A stun before that spends the mana alone.
- Fortifying Cry and Shield Wall: raising the wall spends no empowerment, the player's shattering of it one a wall, for a Shield Wave around
  each segment shattered; the waves of one wall hit an enemy once (patch 0.5.0, read on the web only; `WallWaves`).
- A skill that needs Glory gets it back when it is interrupted before its contact (patch 0.2.0e, read on the web only; `ReturnGlory`).
- "Boosted skills are considered Empowered" (KeywordPopups `Boosted`): an attack with an Ancestral, Vampiric or Holyflame Boost takes every
  stat for Empowered Attacks, without a warcry and without spending one (`AttackUse.AnyBoost`). Not done: Cyclone.
- A spell is Empowered (`is_empowered_spell` 0x1428063e0, from `is_empowered_skill` 0x142806420) by Unleash, Mana Tempest, Align Fate or an Ancestral Boost
  (`EmpoweredSpell`). Rakiata's Flow asks `is_empowered_skill` alone (0x142742480), so it turns the resistances for such a spell too.
- Raising a shield or parrying spends no attack a warcry empowers; the blow back does (1.0.0c's patch notes, read on the web only).
- Ancestral Cry (`InstanceSessionPoe2.WarriorKaom.cs`, tests `WarriorGloryPoe2Tests`) needs Glory and takes every Endurance Charge for a
  longer time (`0x141e4e580`, `0x1427335f1`). It counts no empowered attacks. While it lasts, melee slams have the Ancestral Boost, each hit
  of a melee strike lands twice more at half its damage (KeywordPopups `AncestralBoost`, `Echo`), walking gives shockwaves, and strikes
  trigger the eruption. It knocks back what is within 25 units of the player, without damage; the cry itself reaches 40
  (`warcries_knock_back_enemies`, `0x141d999e4`; radius `0x141d9ae00`, grows with the area). *Inferred*: the two spirits strike the
  strike's own target; the push goes out in a hit message, the only one known to carry it.

## Blade Vortex

`InstanceSessionPoe2.BladeVortex.cs`; the client simulates it in its own class (table `0x1436b6f40`), so the rules are read there, with the settings of
`Metadata/Skills/blade_vortex/blade_vortex.geal`.

- The storm begins at the `contact` of the start clip (275.6 of 416 ms, `blade_vortex.atl`; `0x141cc06b0`), which is stretched to
  `channel_start_duration_as_%_of_use_time` (155). The first extraction comes one attack time after that.
- Letting go: every channel's end lasts `channel_end_duration_as_%_of_use_time` (`0x141d79bb0`, slot `0x190` of the action's base class: 95 here, 180
  for Cyclone, 36 for Fury of the Mountain) and holds the player up; `channel_end_ignores_dual_wielding_attack_speed_modifiers` takes the two weapons'
  speed out of it again. Open: a tap of Cyclone or Blade Vortex ends after one stroke here, not after the shortest channel (230 and 400 % of the
  attack time).
- Extraction `0x141cc0ad0`: once an attack time while it is channelled; candidates (`0x141cc13d0`) are enemies in the radius and in sight with an
  Impale, a corpse only when no living one has any; the weight runs from 50 for one not taken from down to 1 for the one taken from most often.
- The blades' tick `0x141cc2190`: 540 degrees a second on an ellipse of the second set's secondary and tertiary radius (a tenth more or less), which
  turns by 5 degrees a second. A hit on the way within the set's radius takes 1 from the blade, 0.35 against normal and magic monsters
  (`0x72e1`); the same enemy again after half a revolution. 50 segments, half a circle in all, two more for the weapons.
- The storm ends without blades, or 30 s after the last new one.
- A new blade reaches the client by S→C `0x30e` (wire `0x334`) alone, whose bytes the class reads at `0x1415e97d0` (table slot `0x500`): u16
  segment, f32 angle, u8 off hand's, u16 (its Impales, inferred), u8 look, f32 seconds of its way in, i32 x, y where it was made. Not seen in
  the client yet.
- A blade made from a Spectral Impale gains chaos, from an Electrified one lightning (and can electrocute), from a poisoned target it poisons,
  as Maligaro's Extraction's do.
- Open: line of sight, two weapons, hits on the way in.
- The client's error line about `animated_knife.ao` comes from the dagger the lab wore (base `EtherealBlade1`, not in drops or shops), whose
  model has no animations; that the storm takes the held weapon's model is inferred.

## Whirling Blades

`InstanceSessionPoe2.WhirlingBlades.cs`; client class table `0x1438f9de8` with the knives' own action `0x1438fbbc8`.

- The knives leave evenly from the clip's `contact` to its `contact_end` (`0x141eb5c00`; `player-clips.json` "volley"). `whirling_blades.geal`: 19 a
  turn, at most 3 turns, so more a turn beyond 57.
- Each has the next wedge of the circle, half a wedge from where the player faces, turning towards smaller angles of the grid (`0x141eb5e10`). An
  enemy within 60 cells in the wedge is its target, else it flies along the middle (`0x141eb6220`). Inferred: of several the nearest.
- Darkness an Ambushing use expends adds a knife each, before the 35 % more of two weapons (`0x141cf7bf0`, slot 0x8b8).
- `combined_projectile_count_+permyriad_final` (`0x14278f040`): `number_of_projectiles_+%_final_from_skill`, the shotgun support's final and, with
  a weapon in each hand, the skill's own final, multiplied; the record carries it, since the client's action only reads the result.
- Open: the player's way forward while he spins (the clip's `dash_start` to `dash_end`, `base_melee_dash_range` 60).

## Ethereal Knives from Stealth

`InstanceSessionPoe2.EtherealKnives.cs`. The gem's second set: its share of the weapon's damage, a fan of 20 degrees instead of 60, 35 % faster.
A knife that meets an enemy makes no hit: it leaves a Spectral Impale of 30 % of that share, without the main set's 100 % more magnitude (its
IgnoredStats). Stealth stays. Inferred: a knife comes down where it was aimed at, 30 to 70 cells away (`ethereal_knives.geal`). Open: the
backflip in the open. It is no `MoveEventType` but a `PathfindActionComponentType` event ("The clip carries the player"), which attacks follow but spells do not yet.

## The dagger strikes from Stealth

`InstanceSessionPoe2.AmbushStrikes.cs`; tests `AmbushStrikesPoe2Tests.cs`.

- **The dash.** Dagger Stab, Blade of Night and Shadow Assault dash to their target only when they are Ambushing: the client adds
  `virtual_main_hand_melee_dash_range` to the reach when slot 0x9a8 of the action says so (0x141f20ae0), and theirs asks for
  `skill_can_ambush` (0x14167d620, 0x1420348e0). Viper Strike's says so whenever it has a target (0x1416a22c0).
- **Blade of Night** takes its next stat set then (0x142002d70): both weapons with 35 % less, 40 % more attack speed instead of the 30 % for
  two weapons. Inferred: the "wide swathe" is the half circle ahead, as far as the third set's `melee_range_+` 12 reaches; with the clip in
  `player-clips.json` it is what the clip's damage patterns cover. Every enemy it hits is engulfed (Grasp of Darkness).
- **Shadow Assault** performs its final strike at once (0x142034520).
- **Viper Strike** triggers Virulent Burst (`TriggeredViperStrikeNovaPlayer`) when its target is within the dash but out of its own reach
  (0x141fe4f20). An Ambushing one that hits empowers the next 3 to 5 melee attacks for `base_osm_duration`, 12 s (0x141fe5120): each
  triggers a burst at the first enemy it hits. Inferred: the second stat set (`melee_range_+` 8) is the Ambushing strike's, and an attack that hits
  nothing spends one, too. Which buff shows the attacks left was not found, so none is sent.
- **Clips.** The strikes play others then: `…Dash` (animation 0 of the action's variations, 0x142002eb0), Viper Strike `Dash` 1, `Hidden` 2 and
  `DashHidden` 4 (0x141fe50a0). `player_clips.py` writes them as `<effect>|dash`, `|hidden` and `|dashhidden`; a file without them has the
  usual clip's times.

## Inevitable Agony

`InstanceSessionPoe2.InevitableAgony.cs`; tests `InevitableAgonyPoe2Tests.cs`. The skill of the node Inevitability (Chronomancer). Enemies in
the area lose, when the debuff ends (`base_skill_effect_duration`, 12 s) or as soon as it kills them, 25 % of the damage hits dealt them
in that time (`curse_pain_synchronisation_base_recorded_damage_%_to_apply`). A loss of life is no damage. Inferred: the area lies where the
skill was aimed, everybody's hits count, a new cast renews the time and keeps what was tracked. What it tracked kills also when damage
over time takes the life down to it. A reset (Resurrect at Checkpoint, a boss's new attempt) forgets it. Open: the list that the client's object of
the buff (`CursePainSynchronisation`) reads; until it is read the buff is not sent, so the client shows no debuff.

## Duplicity

`InstanceSessionPoe2.Duplicity.cs`; client class table `0x14390A028`, built on a parry's (`0x141e988e0`), settings in
`Metadata/Skills/duplicity/duplicity.geal`.

- The walk is slow until the key is let go, as any channel's (`Game_POE2_BAIT_PACE`; `DuplicityPoe2Tests`).
- While it is channelled the next hit of an enemy within the block distance (20, a projectile's shooter 30, past both bodies) is a Shade's, left where
  the player stands. The attacker and all within the radius (25) are Engulfed, and the player is behind the attacker in Stealth.
- The place (`.geal`): both bodies and one cell behind, 40 at most in all; else four tries to each side, 20 degrees apart; else the nearest free
  cell within 10.
- The hit still builds up heavy stun, which does not decay until 6 s after the skill. If it heavily stuns, nothing else happens.
- Inferred: behind is away from the player; hits from every side are baited; the Shade takes what the player would have, and strikes back at the end
  clip's contact (145 of 750 ms) in a quarter circle as far as the radius. A Shade the hit ends does not strike.
- The Shade's strike reaches the client only with `Game_POE2_UNTRIED=duplicity_shade_strike`. Nothing of the skill was seen in the client yet.

## Thrashing Vines

`InstanceSessionPoe2.ThrashingVines.cs`; client class AwakenedForest (table `0x1438ce0a8`).

- The cast leaves a growth area at the aim (`0x141747320`): the tertiary radius (40), `skill_effect_duration` (8 s), one at a time. A vine grows at
  once and then every action time / (100 / `awakened_forest_spawn_vines_per_X%_cast_time`): two a cast time.
- The client's own tick (`0x141dc78d0`) makes no vine (slot `0x918` is empty): the server sends each as S→C `0x1fb`, a detached action of the
  same class, whose data (`0x141747ae0`) are four little-endian i32: the cell it grows from and the one it falls towards.
- A vine hits at the `contact` of its clip, 0.963 s (`druid_vines/vine_attacker_01.ao` to `_05.ao`, all the same), everything within the
  secondary radius (10) of its line, which is the main radius (25) long (`0x141dc88cf`).
- Inferred: it grows evenly over the area; it turns to the nearest enemy it reaches that none turned to in the last 0.5 s
  (`thrashing_vines_base_retarget_frequency_ms`), else any way.
- An overgrown vine deals 50 % more damage and covers 50 % more area (Overgrown plants, below).

## Tornado

`InstanceSessionPoe2.Tornado.cs`; client class `0x141e4a050`-`0x141e4d000`.

- **Pull** (`0x141db3a90`, `0x141db3e30`): every 50 ms each enemy in the radius goes `trunc((1 - pushiness / 45) x 12 % x distance)` cells to
  the middle, so none is drawn nearer than 8 cells, and one of 45 pushiness or more is not drawn at all. One that stands on the middle is
  left alone for a second. The client runs the same rule on its own monsters.
- **Elemental ground** that overlaps it: its debuff works on everyone inside until the tornado ends, and
  `active_skill_base_elemental_damage_to_deal_per_minute` of its element joins the physical damage; each element once.
  *Inferred*: grounds of either side count, and the ground stays.
- `tornado_movement_speed_+%_final` is read nowhere in the client; the tornado stands.
- Open: how much the slow (buff `tornado_slow`, "stronger the closer you are") grows from its 30 % at the edge; it is 30 % everywhere here, and
  the client is not sent the buff.

## Overgrown plants and Drenched enemies

`InstanceSessionPoe2.Thunderstorm.cs`. A plant is overgrown (`from_code_plant_skill_is_wet`, 0x5ddb) where the client finds rain within its radius
and 3 cells (`0x141ed8850`; that this ground is Thunderstorm's is from the gem's text), with `all_plants_spawn_overgrown`, or by
`chance_for_plants_to_be_overgrown_%` once as it is made (`0x141ed93a0`). And by
`chance_%_for_plants_to_overgrow_when_entering_your_presence` the first time it is within the presence radius and 3 cells of the player
(`0x141ee99c0`: once for each plant and player, rolled from the numbers of the use that made it).

**Accelerated and Malignant Growth** (`InstanceSessionPoe2.ExplosiveGrowth.cs`): a plant that overgrows triggers one explosive flower, an action of
class TriggeredExplosiveGrowth (0x2ac8, table `0x1438864d8`). The client rolls its place and time itself (`0x141fbedd0`): TinyMT32 over the
action's sequence, clone, player object and five zeros; the delay stat ± 0.3 s, then 5 cells to the secondary radius off at any angle, ten tries for
open ground. The server draws the same numbers and sends S→C `0x1f9`. The plant of an attack (Vine Arrow, Toxic Growth) sets off the attack form
(GrantedEffects 550 and 552), a share of the weapon's damage; a spell's the spell (549, 551). Inferred: a fissure is one plant.

Thunderstorm's rain puts `wet` (BuffDefinitions 1538) on the enemies in the storm: 50 % more chance to be shocked, 25 % more freeze, for the second
duration (2 s) after they leave it. `thunderstorm_wet_debuff_cannot_apply_to_targets_above_level` is the highest level it takes; 0 is any.

## Entangle

`InstanceSessionPoe2.Entangle.cs`; client class table `0x1438a9240`.

- The fissure runs from the player towards the aim for the whole main radius (80) wherever the aim is: a first path that ends over 5 cells short gets
  a second one (`0x141cafb4f`). Joints are 7 to 15 cells apart, a rest under 3 is dropped (`0x141cb0d19`, `0x141cb1645`). The client's path
  search (`0x141cb0c70`) winds by noise seeded with the caster, the action and the fissure's number; ours is straight up to a wall.
- It reaches its end in 0.8 s whatever its length (`0x141cafe23`); each piece grows in its share of that and lasts `skill_effect_duration` from
  its own beginning. An overgrown piece ages at 1 + `entangle_duration_speed_+%_when_wet` (0.75, `0x141cb08cf`).
- The server sends it: S→C `0x1fb`, data read by `0x141cb1b90` (written by `0x141cb18a0`): u8 1, u8 its number in the action, u8 overgrown, f32 angle,
  f32 length, f32 time grown, u8 0 (no aim object), u8 pieces, each f32 x1 y1 x2 y2 in world units, u8 overgrown, f32 growth left, f32 growth, f32 wait,
  f32 duration, u8 bloom drawn; then u16 count and u32 ids. S→C `0x30e` with data 0 ends it, with 1 and a cell (2 x u32) overgrows that place
  (`0x141cb25d0`).
- Every 0.1 s a vine takes an enemy within the secondary radius (15): one hit of the second set, 15 % less walk speed for 1 s, three at most on an
  enemy (three more from an overgrown piece); it breaks when stretched over 20. Its buff `entangle_attached_vine` (2774) reads six u32
  (`0x141b38bb0`): the root's cell x and y, how far about it the end is drawn, one unread, the art variation, the SkillArtVariations row (613).
- Inferred: one hit of the fissure for each enemy; the enemy with the fewest vines is taken first; the slows of several vines add up.

## What the client was seen doing with the plants

The lab played the plant Disciple of Varashta on the real client on 2026-12-26 and 27: 13 starts of the server, no end of the client. That is why these
five are on in a normal start.

| what | sent | played | judged by eye |
|---|---|---|---|
| Entangle's fissure (`0x1fb`, `0x30e`) | in all 13 runs | alone, rotation, packs, bosses | yes: runs from the player towards the target and stays, bushes along it |
| Thrashing Vines' vines (`0x1fb`) | with every patch; 2361 with the fissures | alone, rotation, packs, bosses | yes: they stand up and strike about the target |
| flowers of Malignant Growth (`0x1f9`) | 634 | rain on plants, packs, bosses | yes: green growth, then the burst; Accelerated Growth has the same action but was not worn |
| `entangle_attached_vine` on the enemy (`0x1eb`) | 5553 | with every Entangle that hit | **no**: taken without harm, never looked at by itself |
| Ravenous Swarm (its minions, the Spirit) | in the runs since it was built | rotation, packs, bosses: its hits and poison came to the client | yes, with `Game_POE2_SWARM_CLOUDS` (on by default): a dark cloud that leaves her, reaches the target within 2 s and stays on it |

## Fissures and buried blades

Earthrend (action 0x14c0, client class EngageBladeWall 0x143894260, `buried_blade.geal`) opens a fissure from the player at the
swing's contact. `InstanceSessionPoe2.BuriedBlades.cs`:

- The aim is moved out to `plunging_blade_minimum_target_distance` (30 cells) when it is nearer (0x141fc50f0). The fissure is as
  long as the skill's area radius read as cells (60): what is left after the way to the aim goes on past it (0x141fc5a5e). A wall
  ends it.
- It opens in 500 ms and hits what comes within 5 cells of its line or its head (0x141fc69a0), each monster once.
- From Ready Stance a row of blades along it instead of the one at the end: every 115 world units, the first after 50.
- Where it ends, the gem's second effect (GemEffects AdditionalGrantedEffects) is triggered: TriggeredBladePillarPlayer for Earthrend
  and Blade Plunge, ...HighLimit for Rain of Steel (15 instead of 10), ...OnHitPlayer for the support Blade Eruption.

Buried Blade (class TriggeredBladePillar 0x143876318, `triggered_blade_pillar.geal`): an area hit as it comes up, 8 s, ten at most, gone
when the player is 120 cells away. The object is the server's (`PlungingBladeSegmentA`, `B`, `C`: three models, shared states Charged,
BloodCoated, SandCoated, Quenched). An attack that is a source of chaining lightning (Charged Slash) charges the blades it hits
for 4 s; a charged one fires three beams every 0.8 s, the first after 50 to 150 ms.

Rain of Steel (action 0x77a0, class SwordRain, `sword_rain.geal`; `InstanceSessionPoe2.RainOfSteel.cs`): 15 swords fall in a wedge of 40
degrees whose tip lies half the area radius short of the aim (0x141c8cda0, 0x142599730), on the cells the client draws too: both
roll them with the TinyMT of the action's sequence. The first comes down 0.4 s after the contact, the rest within 0.5 s, both by
the rain's speed ("When a rain comes down"). Each hits its tertiary radius and triggers a blade.

Cyclone (`InstanceSessionPoe2.Cyclone.cs`, tests `CyclonePoe2Tests`): each stroke is an attack hit of its main set round the player at the
stroke's middle, with both weapons (`display_skill_hits_with_both_weapons_when_dual_wielding`), by the stats of that moment. A warcry
empowers the whole channel as one use (inferred). Its hit (0x1cd) names the spinning action (`Game_POE2_CYCLONE_HIT_ACTION=0`
turns that off); seen in the real client on 2026-12-27, the whirl goes on without a break and the hits show. The Reflection's strokes and strikes are the same attack hits, from its own place. Open: the boosts of
Strikes on it.

Blade Plunge (action 0x9c4f, class PlungingBlade, `plunging_blade.geal`; `InstanceSessionPoe2.BladePlunge.cs`), a channel: at the event "plunge" of its first clip (619 of 750 ms) the sword hits
round the player and opens three fissures, each in its third of the turn (0x141efbce0), the first where the player aims; one with
a blade within 60 cells in its third goes for the nearest. When the channel ends (by itself after 4 s) every blade within 80 cells and
its size (0x141efb750) explodes within 200 ms; after one more attack time of channelling with 150 % more damage and 4 more radius. A
charged blade fires five beams then and explodes with 60 % of its physical damage as lightning. From Blood Stance a pool lies round each blade and the
explosions make bleed; from Sand Stance a Sand Disk stands round each, both "for as long as you hold the Skill" (`Game_POE2_PLUNGE_COATINGS`; *inferred*: the
disk's set lasts and hits every 150 ms, so one follows the other with one wait for an enemy). With both stances the weapon set decides. Ours: the fissures' length (80 cells, as Earthrend reads the same stat).

A swing at an enemy charges the blades it sweeps over as one at the ground does (`Game_POE2_SWING_CHARGES`).

Ours: the fissure runs straight and at an even speed; each beam takes another of the nearest enemies; the model is drawn by lot; a
blade goes without its closing animation. Open: spells as a source of the charge; moving a blade that would stand in another;
Seething Metal and the supports of the blades. Not seen in the client.

## Sand Disks

`InstanceSessionPoe2.SandDisks.cs`; client action `0x137a` (class `0x142025050`-`0x142027e00`, constants in `metadata/skills/sand_disk/sand_disk.geal`),
which the client makes itself out of the skill's stat set with `is_sand_disk_stat_set`.

- `sand_disk_number_of_disks_to_create` of them side by side, 30 degrees apart (`0x1420258d0`). They leave at 70 cells a second and slow down to
  a stand over their duration, the speed taken anew every 0.1 s (`0x142027700`); the area grows by
  `sand_disk_final_area_of_effect_+%_final` over the same time (`0x1420279d0`), the radius by the root of that (`0x141c12c90`).
- An enemy is hit every `sand_disk_hit_frequency_ms`; the disks of one use share that wait (`0x1420267d5`).
- **Sandblast**: one disk that stays on the player for its duration, both hands' weapons when dual wielding. Each other disk made
  meanwhile lengthens it by 10 % of its duration for each metre of its radius, at most by 100 % (`0x141dd3ac0`; that the radius is the one
  at the start is *inferred*). No Glory for it while it is there (KeywordPopups Glory).
- **Sand Scour** and **Gladiator's Prowess** fling three with the Frenzy Charge they consumed; the sword's own attack one from Sand Stance
  (in both stances only with two weapons or in weapon set 2: KeywordPopups ReadyStance).
- **Cyclone** begun from Sand Stance throws one each `cyclone_sand_coating_disk_frequency_ms` (333) for `cyclone_empower_duration_ms` (6 s), each
  60 degrees on, or at an enemy within 45 degrees of that way (`0x141d258c0`, `0x141d26230`, `0x141d268a0`, `cyclone.geal`). *Inferred*: that this
  duration is the stance's coating too, the nearest enemy, the first way being the aim.
- **Perforate** from Sand Stance: each target its drill hits for the first time sends out two, 35 degrees to either side of the drill's way
  (`0x141ef0c50`).
- Open: disks that return, spirals and novas. Not seen in the client: it needs
  the further stat set in the skill's record.

## Ready Stance

`InstanceSessionPoe2.ReadyStance.cs`. Bloodied Blade, Sand Scour and Gladiator's Prowess (type EntersReadiedStance) have a second effect,
ReadiedStancePlayer (action 0xbb3f), whose record the client gets as the gem's further skill. With the key still down when the attack ends
the server starts that action in place of the next swing; it lasts until the key is let go (0x1cc), another skill is used or a
stun. The player walks at half speed in it.

- The client knows the stance by the buff alone: `readied_stance`, `blood_stance`, `sand_stance`, `blood_and_sand_stance` grant
  `in_readied_stance`, `in_blood_stance`, `in_sand_stance`; `is_readied` is any of them (0x1427cc850). An action asks for it as it starts
  (0x141d7f0b1), so the buff goes after the 0x1c8 of the skill that breaks the stance.
- Blood or Sand Stance: the attack consumed a Frenzy Charge. Gladiator's Prowess gives both.
- Warcries, marks and skills with `active_skill_maintains_readied_stance_state` leave it: it goes on when they end.
- A skill used from it plays its "...Readied" animation (Animation has 20), which the server times.
- Charged Slash from it (`InstanceSessionPoe2.ReadiedAttacks.cs`, class LightningAssault, vtable 0x143895e80) spins: its second stat
  set at each of the clip's contacts (three; five with two swords) all round, and in the clip's `unleashed_slow_zone` the five projectiles of
  its third set, one after the other, each a fifth of the turn on (0x141d4eb90, 0x141d4efe0). Open: what it fires on a hit
  at a blade charged for a second (0x141d4f680).
- Haemorrhage and Perforate begin with their final strike (`active_skill_skips_to_final_strike_when_used_from_readied_stance`): that
  set's reach and speed, the main set's damage (UseSetAttackMulti is off).
- A stat set's `supplementary_stat_container_attack_speed_+%_final` multiplies the attack speed; the main set's is in gems.json's `attackSpeed`.
- The conditions `is_readied_or_skill_used_from_readied` and `has_used_a_skill_from_readied_stance_recently` (4 s) come from it.

Ours: 300 ms after the key was let go a use still comes from the stance (GameConstants ReadiedStancePostBufferTimeMs). The
attack's own hits earn it too, without a charge: Blood Stance where it consumed Parried, Sand Stance where it stunned an enemy heavily, each
for the gem that can enter that stance (Bloodied Blade, Sand Scour, Gladiator's Prowess both). Open: the movement penalty stats. Not seen in the client.

**Worldcutter** (`InstanceSessionPoe2.Worldcutter.cs`, build 27643583 `0x141ece270`, `Metadata/Skills/sword_slam/world_cutter.geal`): one blow along a line that grows
with each stage; the channel ends 1 s after the last. From Blood Stance pools of Blood Ground lie on the line, the first 15 cells ahead, each two radii less
35 % further; from Sand Stance a wall of wind stands on it for 1.2 s and hits each enemy once in 0.15 s. ActiveSkills names the .geal of a skill in its column 39.

**Cross Slash** (`0x141eca700`, `0x141eca840`): two gouges through one place `wolf_cross_slash_offset` cells ahead, each the radius long to both
sides of it and turned by half of `wolf_cross_slash_angle`, one at each contact. A Marked enemy that both strike has its mark activated and
sends the second set out as a shockwave 150 ms later. Ice Fragments within `ice_chunk_refire_search_radius` of the crossing fly through it, 20 to 50
past it, and go off at the first enemy met (build 27643583 `0x141ed3650`; their flight takes no time here, ours).

**Viper's Bite** (`0x141ff4710`, `0x141ff4830`, viper_bite.geal): regular poison becomes Necrotic and lasts its whole time again. The server
marks an enemy with `is_primed_for_vipers_bite` while its regular poison is to deal 10 % of its ailment threshold; the client highlights it and,
when it is stabbed, makes the serpent itself, 50 ms later. It bites at 0 and 199 ms of its clip and grows with each enemy it kills
(`viper_bite_serpent_area_+%_final`). The second serpent of the alternate quality is rolled from the use's numbers, as the client does; which
enemy it takes when several are in reach is ours.

**Cobra Lash** chains six times from the first poisoned target it hits, to a random side when nobody is near, and carries that target's regular
poisons on. **Pestilent Volley**'s knives explode 0.6 s after they lodge, wider and with a gas cloud of the strongest poison only in a poisoned
target; a knife that lodges in nothing does not explode here (open). **Wing Blast**'s shockwave comes from an enemy it stuns heavily.

**Defensive Stance** gives its guard (5 % of maximum life and 5, for 4 s) as the stance begins. **Cleaving Stance** gives the skill used from
the supported skill's stance 25 % increased area; the client has no reader of that stat.

## Waves of blood

`InstanceSessionPoe2.BloodSlashes.cs`, `BloodSlashesPoe2Tests`; class `0x142004b90`, `metadata/skills/blood_slash/blood_slash.geal`.

- `blood_slash_number_of_waves` side by side 30 degrees apart like Sand Disks, or all round with `blood_slash_nova`. A wave runs the set's area radius
  in 0.5 s, 1 - (1 - t)^3 of the way after the share t of its time, and hits what is within the secondary radius of its way
  (`0x1420055c0`), an enemy once for all waves of a use (`0x142005e80`).
- **Perforate** from Blood Stance: each target the drill hits for the first time sends out five all round (`0x141ef0c50`).
- **Cyclone** from Blood Stance: one each `cyclone_blood_coating_wave_frequency_ms` (620, divided by attack speed: `0x14273904f`), each 72 degrees
  on (`0x141d26630`), an enemy once in each stroke (`0x141d25e70`), for 6 s like its Sand Disks. *Inferred*: the gem's own attack speed is not in
  that division.
- With one weapon and both stances weapon set 1 takes Blood, set 2 Sand (KeywordPopups ReadyStance).
- Open: the second drill with two weapons and its other coating; the sword's own attack from Blood Stance (sets MeleeReadiedSlash…), which strikes
  as its plain one. Not seen in the client: it needs the further stat set in the skill's record.

### Coatings, and unique weapons that use them

Blood-Soaked and Sand-Ingrained (buffs `coated_in_blood`, `coated_in_sand`; `InstanceSessionPoe2.Coatings.cs`): a skill of the type
`ConsumesCoating` takes them and behaves as in the stance; it does not count as used from Ready Stance (0x1427cc850 asks for the stances
alone, 0x1427cc8a0 for either). `always_coated_in_blood` counts as the buff and is not used up (0x141cdf620). Hiltless adds its damage for
each whole 10 Blood Loss of the player to an attack that consumed blood (0x142673c9e). Not sent, because no client has been sent them yet:
the buffs always_coated_in_blood and blood_loss_tracker.

An ignite of a weapon with `local_ignite_proliferation_radius` spreads within that radius x the area radius modifiers (0x142799e30) to
enemies that stay there for 0.5 s; with `ignite_faster_burn_%_applies_to_ignite_proliferation_delay_ms` that time is divided by 1 + the
ignite's faster burning (0x14279a1e0). A skill has a radius and a delay of its own (`active_skill_ignite_proliferation_radius`, `..._delay_ms`:
Phantasmal Arrow's explosion, 18 and no delay of its own). The widest of the skill's, the support's and the passives' radii counts, and the
skill's delay stands in the half second's place (1.0.1: 0x1427ae4c0, 0x1427aeb79).

A player who cannot block (`virtual_cannot_block`: `cannot_block`, or `cannot_block_while_no_energy_shield` without energy shield) blocks
nothing with a raised shield or a parry either (1.0.1: 0x141d98952). Arctic Cyclone (Shiversting) is Cyclone's action with sets of its own.
Not in the client: whether Cyclone's gain from elemental ground counts before or after the cold gained; the server takes it after.

Overgrown (`overgrow_next_plant_skill_after_spending_200_mana`): the skills' stats `..._when_wet` are the ones the client's texts call
Overgrown. One rule for every source (rain, the Oasis, a chance, the bloom, Lifesprig): `Overgrows`, and `Overgrown` of the use. Inferred: a Plant skill's own mana counts towards the next one.

## Haemorrhage and Perforate

`InstanceSessionPoe2.BloodyStrikes.cs`, `BloodyStrikesPoe2Tests`.

- Haemorrhage (class BloodlossSlash 0x143889c90) asks `is_bleeding` of each target its strike hits (0x142003ec0) and sets off an explosion
  of its last stat set round it, once a target and use (0x1420043a0). The explosion's own hits set off none.
- The strike ruptures the bleeding by `apply_ruptured_bleeding_as_%_of_physical_damage_dealt` (200, the final strike 400): so much of its
  damage, at most what is left, comes within 0.1 s, and its time is shorter by as much (KeywordPopups Rupture).
- Perforate's final strike lets go a drill at the clip's contact position (0x141eefee0): 90 cells a second, slowing down to nothing in
  0.8 s (`perforate.geal`), hitting each target every 0.15 s in the rectangle before it, as long as the set's area radius (doubled area with a
  two-handed weapon) and 9 or 11 cells wide (0x141ef0830).

Ours: the drill is gone when it stands still; of several bleedings the one that deals its damage is ruptured. Its Blood Nova
and Sand Disks: see those. Not seen in the client.

## What a further stat set has of the main one

GrantedEffectStatSets `IgnoredStats` (gems.json `ignores`): a further set has every stat and flag of the main set but these, and its own
value of a stat adds to the inherited one. The client composes it so (`0x1422d3770`, for every skill, a monster's too): it adds the set's
level and constant stats, its flags as 1, and for each ignored stat the negative of what the main set gives (`0x142b49be0`). The data bears it out: wherever a conversion is not ignored, the main set's 80 % and the set's own
20 % make 100; every set that deals the damage of a skill whose main set deals none ignores `base_deal_no_damage`; Volcano's stones have a
radius of -6 on the main 12.

The further quality of a gem ("quality 2") is given with the gem, so its triggered part, the bolt of an ammunition and a later set have it too, and a skill's own
ailment duration (Stormcaller Arrow, Shattering Concoction, Toxic Growth's poisons) counts for the ailments of its hits. The further quality of Hailstorm Rounds and Lunar Assault (`active_skill_freeze_duration_+%_final`) multiplies the length of their freezes. An aftershock of Supercharged Slam is a hit of the second set.

Monsters: the server reads their further sets nowhere but in the late bosses (`bosses_late.py` composes them the same way). 66 monster skills
have further sets with another share of the damage (a combo's later strikes 80 % to 40 %, a slam's explosion 150 % and more); a strike
has the main set's share on our server unless a boss script gives it another. Which strike takes which set is not known.

The one place for it is `Poe2Gems.Effect` (`Stat`, `Find`, `Flag`, `StatsOf`, `FlagsOf`; `Own` is the set's part alone). `AttackUse.Value` and
`Has`, `SkillCastPoe2.Stat` and `Flag` and the parts of a spell (`Poe2Spells.Resolve`) all read through it: do not add the main set by hand and do
not fall back on it. `python scripts/re/poe2/stat_sets.py` lists what it changed against the older readings. Changed as well, but granted by no
item, passive or uncut gem of the data: Frostflame Nova, Skyfall, Detonate Living, Bitter Dead, Grim Pillars, Conductive Runes (`ConductiveRunesPlayer`). The share of the weapon's damage
is no stat: a set has its own (also a 0) when it has one at any level, which is what `UseSetAttackMulti` says (`LevelSet.OwnShare`), else the main one's.

## Further fissures and Crater

`InstanceSessionPoe2.AttackForms.cs`. The client opens `base_number_of_fissures` (one without it) and `number_of_additional_fissures`
(virtual: the sum of `base_number_of_additional_fissures`) fissures for a use (`0x141c24820`, `0x141c248b0`): the aimed one, then each further one
a step of 30 degrees to one side and the other in turn, or all evenly round with `fissures_nova`. The surpassing chances for one more
(`0x718f`, `skill_additional_fissure_chance_%`) are rolled in `FissureCount` for Earthshatter, Volcanic Fissure and the buried blades; Sunder asks it too (inferred); the rest do not.
- **Upheaval**, **Seismic Upheaval**: Earthrend, Storm Wave, Glacial Cascade, Blade Plunge, Earthshatter, Volcanic Fissure and Sunder open the
  further ones to the sides; Forge Hammer shatters into more of them all round, Fury of the Mountain opens more with each pound (each looks for
  its own way), Entangle's have one start and one aim. Each fissure hits on its own (inferred), so a monster near the start can be hit by two.
  Not done for the skills whose own fissures are not built: Molten Crash and Starborn Onslaught.
- **Crater**: where a leap lands, `TriggeredCraterPlayer` at the gem's level opens three fissures, evenly spaced from an angle of 0 to 180
  degrees on and each up to 20 to either side (`0x141fbf98a`), as long as the area radius. The client rolls the angles from the
  triggered action's sequence, and the server with the same key. The limit is
  `support_fissure_on_landing_maximum_fissure_count` (9) and `virtual_total_limit_+` together, with `skill_has_double_limit` twice that (`0x1427faa90`). The
  fissures are gone at once here, so the limit and the 10 s of duration count for nothing: no text and not the action (vtable `0x1438328b8`) says
  what one that stands does. Only Molten Fissures aftershock, and Crater's are not called so.

- **Stomping Ground**: each step the player takes in a supported skill's clip (its events `footstepleft` and `footstepright`,
  `player-clips.json` "steps") triggers `StompingGroundShockwavePlayer` at the gem's level round the player. Done for the leaps and the jumps
  back, Stampede's run, Rampage, Gathering Storm's charge and end, and Shield Charge's run and end (that its clip keeps pace with the
  movement speed as Stampede's does is inferred). The clips of Pounce, Rending Dash, Skewer and Shroud have no step event.
- **Brambleslam** (`InstanceSessionPoe2.Caltrops.cs`): each impact of a slam grows three brambles (`TriggeredBrambleslamPlayer` at the gem's level)
  inside the slam's own radius (`0x141e74496`): each from a third of it out, 0.9 of it over the root of their number apart, by eight tries for
  each; one place that cannot be walked on or seen by the player ends the asking for room (`0x141fbd2c0`). The client gets the radius as
  the action's data, takes its number as cells and rolls the places from the sequence, the server with the same key. One is armed after 0.4 s, stands 8 s, and wounds and maims in its own radius when an enemy comes to it, once
  (inferred). For 0.5 s from its making it deals 80 % less (inferred that the time runs from there). At most 20 stand; the effect has
  six uses, one back each 150 ms, at level 1 only: `GrantedEffectsPerLevel` holds 0 from level 2 on, so then only the 20 limit it. The client falls back to no other
  level: the gem's tooltip takes the cooldown from the level's own row and leaves the line out at 0 (`0x142adb199`, `0x142adb1e7`); the skill's
  constructor (`0x14229a730`) takes only the cooldown group from the row, time and uses come from the server. What the official server does is not known. The
  brambles are plants (the skill's type 238): on wet ground they become Overgrown as the other plants do and deal 50 % more
  (`plant_skill_damage_+%_final_when_wet`).

The client triggers none of these three itself: its Actor's trigger call returns false (ClientActor `0x143ac4370`, slot `+0x220`). So the
server sends the skill's record once, as a further skill of the gem (2 Crater, 3 Brambleslam, 4 Stomping Ground), and the triggered action
`0x1f9` at its place (`ShowSupportAction`; `Game_POE2_SUPPORT_ACTIONS=0` turns it off). The key of the rolls is {sequence, 0, player, 0, 0,
sequence, 0, 0}. Read in the client's code, not seen in it.
An action starts itself again while the counter at `+0x3f8` is not 0 (`0x141d7b9b6`). It is filled as the action is made (`0x141d78030`,
from `0x141d7b010`): with the constructor's fifth argument, which the factories of all three actions give as 0 (`0x14161e741`, `0x1416b731c`,
`0x141d5333f`, `0x141e7270f`), and else with the skill's `spell_repeat_count` or `attack_repeat_count`. `0x1f9` has no field for it. The
calculators of the two (`0x14277b760`, `0x14277b4a0`) add base counts and `skill_repeat_count`, which an Echoing Shrine's buff grants, and
give 0 with `disable_skill_repeats` (`0x37b8`), which they alone read: these three records carry it as 1.

## The final strike twice

**Crescendo** (`InstanceSessionPoe2.ComboStrikes.cs`): a sequence stays on its last part once more (`0x14221260f`). II's 25 % is added to the
whole percent of the hand's attack speed for every strike but the final one (`0x141d86291`). The record carries both stats.

## Darkness

`InstanceSessionPoe2.Darkness.cs`. Read in the client: the Life component's pool 6 (constructor `0x1421e77da`, `+0x2e0`) counts in
hundredths (`virtual_maximum_centi_darkness`), the stat `current_darkness` in whole ones. The maximum is (30 + `maximum_darkness`), doubled by
`maximum_darkness_is_doubled` (`0x1427bd930`). 300 a minute are lost once none was gained for 30 s (`0x1427bdce0`, `0x1427bdcb0`), and
regeneration has a part that needs a recent critical hit (`0x1427bdad0`). What a skill consumes counts times the two
`skills_count_as_consuming_darkness_amount` factors, rounded once, and gives 2 % more damage each (`0x1427bd500`).

Every calculator is 0 without `gets_darkness`. No table searched gives that stat and nothing in the client sets it, so the server sends it.
Ours: a character has it with a skill or a stat that names Darkness or makes Shades; Darkness and Rage together have the room of the
larger maximum. Grim Bargain and Cloak of Darkness give the player their buffs' stats; the Guard is for the Darkness really spent (ours). An enemy
Engulfed in Darkness that explodes leaves a remnant of 3 Darkness.
**Eclipse** (`InstanceSessionPoe2.Eclipse.cs`): the buff grants four flags (`BuffDefinitions.GrantedFlags`): attacks count as used from Stealth,
Ambushing skills count as consuming the maximum Darkness and take none, Shades do not expire, and Eclipse gains no Glory. Darkness gained is
80 % less. After 3 s the Darkness drains, by the first rate more each second; the skill ends with the last of it. Ours: the drain does not wait
for the 30 s without a gain, and a Shade past its own time goes when Eclipse ends.
The client uses it on herself, and its action (AddBuffToTarget, 1.0.1: `0x141d99db0`) does not start without a target that lives, so the start names her.
Open: Ambushing attacks do not spend it yet (needs Stealth), Impales on Engulfed enemies.

## Shades

`InstanceSessionPoe2.Shades.cs`. Read in the client: life (`0x14272e430`) is the skill's own plus its share of the player's maximum, times the
increase and the supports' factor; the duration (`0x14272e150`) is 6 s only for a skill without one of its own, and `shade_duration_+%` adds up
with the skill effect duration; the limit (`0x14272e6e0`) is 3 and what is added, doubled once by `skill_has_double_limit` or, without a
helmet, `shade_limit_doubled_while_no_helmet`. They are no minions: no minion stat, corpse or death effect touches them.
`CreateShade` leaves one; `_onShadeEnd` is called when one is killed or runs out.
Ours: one limit for all skills, the oldest goes; a Shade looks like the player. Open: their resistances, the art variation, the Echoes of
Ambushing attacks, the second hit of a Shade with two weapons. Not seen in the client.

A Shade attacks as an actor of its own (`ShadeActs`): its object carries the record of what the socketed gems make it do, and it gets the
action as a mirage does. The settings are in the skills' .geal files.

- **Shadow Assault** (`InstanceSessionPoe2.ShadowAssault.cs`): the final strike leaves a Shade where the player stands. It dashes its full
  way in the direction aimed (step 10 and range 60, less one: `0x142036200`). The other Shades appear 30 cells from the target, one every 100 ms,
  each 60 degrees further round, and dash too. The value `+0x760` of the action is no width but the 4 cells it keeps from other Shades.
  The gem names its last strike only by `statset_index_for_third_animation_combo_index`; without that rule it never came.
- **Shadow Extraction** (`InstanceSessionPoe2.ShadowExtraction.cs`): a hit at each contact of the clip, two with one weapon, three with two.
  A hit consumes the darkness on an enemy (twice on a Rare, three times on a Unique one); a Shade appears 37 to 47 cells behind it and
  backstabs it 650 ms later.
- **Nightmare** (`InstanceSessionPoe2.Nightmare.cs`): each Shade made gives 10 of the 100 Glory. The use makes one more Shade and turns all
  of them into demonic ones for 15 s (`shade_duration_+%` counts: `0x142731fc0`, `0x14276ac16`). A demonic Shade is an invulnerable minion
  (`NightmareDemonShadePlayerSummoned`) that attacks with `NightmareStrikePlayer`. That effect is `UsedByProxy` and the variety has no attack
  time or damage spread, so it strikes with the player's weapon. Ours: Darkness spent while they stand infuses them (3 % each, 5 s; no
  text of the client says when); the strike hits its target alone, as it names an area but no size; a transformed Shade did not end.

`damage_with_shades_+%` counts for a demonic Shade's skill and for one with `virtual_apply_modifiers_to_damage_with_shades`
(`0x14282f240`). The client's data has that stat on three explosions only, so for a Shade's own attacks the server sets it.

## Charges a skill needs

`InstanceSessionPoe2.ChargeNeeds.cs`. A use without the charges in `active_skill_requires_X_frenzy_charges`, `_power_charges`,
`_endurance_charges` or `_power_or_endurance_charges` (both types together) is refused: Eviscerate, Slicing Winds, Wind Serpent's Fury,
Charged Staff, Ancestral Warrior Totem, Spell Totem. The rule is ours, from the stats' names; the client's own reader is not read, and the
client sends the use without charges. The check spends nothing. With Ancestral Bond a totem skill needs none.

Echoing Strikes is built (`InstanceSessionPoe2.EchoingStrikes.cs`, `EchoingStrikesPoe2Tests`) and refused until the lab has cast it
(`Game_POE2_UNTRIED=EchoingStrikesPlayer`). The next Strike of the player's own is echoed by one afterimage and one more per Frenzy Charge
the use consumed (`0x141cbb8f0`); it waits 10 s. The client adds these to the clone of Ready Stance in one count (`0x141d91760`) and picks
the targets of all from one shuffled list (`0x142329e90`), so the server does too. Open: when the spawn delay of an afterimage
(250 ms without one in the data) begins; the server lets it strike with the strike itself.
As it had no server code, a plain 0x1c8 ended the client within 0.3 s: 0x141c2ace0
copies the running action and calls the copy's vtable slot +0x6a8 (0x141cab280), which uses the component at +0x4a0 (0x141d82b40)
without a check, and it was null: the skill's record lacked stat 0x66bc `virtual_base_number_of_empowers_given_by_this_skill`. The
record has it now.

## Glory of a gem's own skill

`InstanceSessionPoe2.GemGlory.cs`. A skill whose effect has `active_skill_requires_X_glory` is refused until it holds that much, and
its action's start spends it all. Sources by the effect's own stats: a share of the monster's Power for each Heavy Stun (Hammer of
the Gods, Rain of Steel), attack hit (Sandblast), ignite (Ancestral Cry), freeze (Starborn Onslaught) or elemental hit
(Apocalypse), an amount in hundredths for each shock or ignite (Shock and Awe, Spear of Solaris), Rage gained at the maximum (Walking Calamity), Darkness gained (Eclipse). The record carries the needed and the most
Glory, and the client is told the amount as for the banners.

**Delayed Gratification** makes a requirement 150 % harder and gives one further use without it. The need of Glory is cut to a whole
number in single precision, needed × (100 + `difficulty_of_meeting_conditional_requirement_+%`) / 100 × (100 + `support_glory_required_+%_final`)
/ 100 (`0x1427c0b70`); that of Combo is multiplied by the first only (`0x1423db0ae`), so the record carries that stat. A use that meets the
requirement gives the further one for 10 s; that one takes no Glory or Combo and gives none. The client asks no requirement while the
player has the buff `skill_additional_usage_condition_usages` with the skill's id, its ActionTypes hash and a stack count that is not 0
(`0x141c1ba9c`, compared in `0x1420cb8b0`), so the server sends one for each skill, with the uses left as the count (not seen in the real client; `Game_POE2_UNTRIED=-skill_additional_usage_condition_usages` closes it).

Open, and such a skill is not held back: Glory from Ward (Skyfall), chaos hits (Archon of Chayula), Armour Break (Hammer of Ngamahu), life spent and kills (supports); a support that makes
another skill need Glory. A monster killed by the hit that would stun it heavily gives none. Not seen in the client.

## Rage, infusions and remnants

**Rage** (`InstanceSessionPoe2.Rage.cs`, `RagePoe2Tests`): 1 % more attack damage each, at most 30, 1 lost every 0.2 s after
4 s without a gain. What the stats make of it is worked out in one place (`RagePoe2.FromRage`, read by `Poe2OffenceStats`).

**Infusions** (`InstanceSessionPoe2.Infusions.cs`, `InfusionsPoe2Tests`), by the client's calculators of build 27491293:

- At most 3 + `maximum_{type}_infusion_stacks` + `additional_maximum_infusion_stacks` of a type (`0x14278cff0`), 20 s with the
  duration increases (`0x14278d120`). A skill takes one of each type it has `active_skill_consumes_a_{type}_infusion` for; a
  Verisium one stands in for a missing type (`0x141ce0070`).
- The client decides itself whether it plays the infused form, from `base_current_{cold, fire, lightning, chaos}_infusion_stacks`
  (0x50d7 to 0x50da) and `base_current_verisium_infusion_stacks` (0x65c9): the server sends them, a 0 when they run out.
- A further stat set of a skill takes the main set's stats but its `IgnoredStats`, and adds its own (GrantedEffectStatSets).
  Comet's infused radius 34 stands for 28, Ice Nova's 16 is added to 32.
- Each repeat and each copy of a spell takes its own ("each of them must Consume an Infusion separately", KeywordPopups ElementalInfusion);
  a fusillade of embers takes one as its first ember leaves (`0x141f5cad0`).
- At the maximum a remnant stays where it lies and the time of those held runs on (patch notes 1.0.0c, web).
- The limits of orbs, storms, bombs, walls and plants: `virtual_total_limit_+` (`0x14275d7c0`), the base's and the elements' and kinds' own
  sums; Overabundance III doubles the whole (`skill_has_double_limit`).
- A remnant lies 12 s and is collected by walking over it; `LeaveRemnant(cell, seconds, skill, now, collect)` takes any effect.
- `remnant_effect_+%` (**Remnant Potency**, **Resonance**, passives) scales the mana and the life of a globe, to the nearest whole
  (`0x14281f910`, `virtual_remnant_effect_+%`); the client has no such calculation for an infusion, so none gets more by it.
  `remnant_delay_X_ms` delays the effect after the remnant is collected (the stat's text), not the collecting.
- **Rip** (`rip_support`): each blood remnant gives its increase of life regeneration for its own 8 s (MergeMode 1, BuffLimit 10). It
  lies anywhere within 15 units of the slain enemy (inferred).
- Not done: **Selfless Remnants**.

| Skill | Rule |
|---|---|
| Frost Bomb, Orb of Storms, Living Bomb | leave cold when it detonates, lightning when it expires, fire when it explodes; taken from any distance |
| Snap | needs a frozen, shocked or ignited target, consumes that, leaves its element; the others within the blast with that ailment blast once too, no further. On a Frostbolt (the nearest to the aim, up to 24 cells from it, before any enemy: `0x141dd6ab0`): the bolt is used up, the cold blast comes with the secondary radius (3.2 m) and spreads once to the frozen in it; that it leaves no infusion is ours |
| Frostflame Nova | the ignites within its radius begin their time again; their bearer takes the cold hit every 0.5 s until they end, with 10 % more freeze build-up per percent of its ailment threshold the ignite deals a second, and is not ignited anew |
| Lightning Warp | needs a target in culling range, else marks it for 6 s; a Ball Lightning is destroyed at once, with the explosion and the infusion, without shocked ground |
| Arc, Comet, Fireball, Spark, Firestorm, Ice Nova, Incinerate | the infused form of their text |
| Ball Lightning | speed x (1 - 0.25 t) (`0x141f59ac8`), so still after 4 s; ignited ground every 350 ms, an explosion at the end |

Ignited ground applies Flammability each tick and ignites at 50 % (KeywordPopups IgnitedGround); it has no damage of its own.

Ours, not in the client's data: a type's infusions share one time; the pick-up reach is the player's body, 4 cells; how often
ignited ground acts; Fireball's firebolts do not strike what the ball struck; Firestorm's second storms have the fire
infusion's size and speed. Open: remnants are not shown (the client draws them as globes of a task that is not decoded).

## The Sorceress' and Witch's own mechanics

`InstanceSessionPoe2.CasterSkills.cs`, `CasterSkillsPoe2Tests`; which gem is proven how is in
`scripts/re/poe2/skill_checks_caster.json` and in what `skill_survey.py` writes.

- **Frost Bomb**: pulses at 0 s, then 0.2 s x 1.1^n apart until it bursts (`0x141cecad0`), each exposing (`ExposeMonster` with its percent,
  buff `exposure_elemental`) 2 % more up to its cap; ours: a weaker Exposure leaves a stronger one alone while that lasts; no enemy above the skill's level. Its burst chills as four times its damage.
- **Ice Nova**: its push is min + (max - min) x distance² / limit² (`0x141d0b960`). It starts from the player's own Frostbolt nearest
  the aim when that is in a clear line and at most as far from the aim as the player (`0x141dfee40`).
- **Contagion**: when its carrier dies, itself, curses and other chaos damage over time go to all near by, one poison to one of them.
- **Curses**: Temporal Chains makes the other effects on its target last a third longer (not yet an electrocution); Vulnerability
  takes armour off for attacks.
- **Bone Cage** (`0x141c6f5a0`, `0x141c705b0`; it pins, see Pin, as though dealing 50 % more): a spike every 5 cells of the ring, up to 2 cells nearer or farther, out within 0.2 s and
  standing 1.6 s. Every 0.05 s each enemy not struck yet takes the nearest spike within the second radius, which breaks.
- **Frost Darts**: two chunks from a chilled or frozen target, an explosion with three from an infused dart, 5 to 17 away. Ours:
  they come with the hit; how long a dart is lodged and a chunk flies is not known.
- **Offerings**: Soul Offering is increased spell damage of the player's (`CombatStatsLocked`), summed with the other increases; Pain
  Offering increases the minions' damage and speed within its radius. Bone Offering's shield takes 15 % (25 % at level 20) off a
  minion's hits and absorbs the first over 5 % of its maximum life whole; that minion then keeps the reduction for 3 seconds. The
  shield explodes with the spike's own skill (`GSBoneOfferingExplosionMinion`): physical spell damage of the spike's level within 24 units of the
  minion, 15 % critical chance, twice the stun, and three Impales.
- **Skeletal Cleric** (`DecideHealer`, `MinionTends`): its heal, `HealSkeletonClericMinion`, is the buff `skeleton_cleric_heal`:
  `skeletal_cleric_grants_base_life_regeneration_rate_per_minute` for 4 seconds, by the minion's level (`byLevel` in
  monster-skills.json: the stat set has 40 rows, its effect one). `ResurrectSkeletonClericMinion` (cast 1.2 s, cooldown 5 s)
  raises a fallen Skeleton where it lies, before the Reviving timer ends. Reviving first, then the most hurt minion, is ours.
- **Command skills** (`InstanceSessionPoe2.MinionCommands.cs`; a spell among them has its own critical chance: Shattering Roar 12 %, Death
  Storm 10 %, Ice Armour none; an attack the variety's): the skeletons' gems have a second effect, `CommandSkeletal...Player`
  (`skill_is_command`, with mana cost and cast), which the server gives as the gem's further skill (`HandRules`). One minion obeys
  (KeywordPopups Command). The client takes the first record of that minion with `is_commandable_skill` (0x141c7daa0), less
  `command_minion_skill_index_offset`, so the skeletons carry all their varieties' skills. Built: Enrage, Shattering Roar, Ice
  Armour, Death Storm, Explosive Demise. Not built: the Sniper's Gas Arrow. Who obeys (the nearest to the aim that is ready) is
  ours. The Brute's Bonebreaker is no Command: it strikes with it whenever it is ready and the enemy is Primed for Stun (ours).
- **Decay** (`InstanceSessionPoe2.Decay.cs`): Contagion, Essence Drain and Profane Ritual put `base_decay_to_inflict_per_minute` on a
  target while their chaos damage over time is on it, times increased Decay and the Decay support's more (0x14282cfa0; increases
  of damage do not count). Soul Extraction and Soulrend take `base_decay_to_consume_per_minute` off and deal
  `base_chaos_damage_to_deal_per_minute_if_target_has_decay` beside their own damage while there is any. The client draws
  the purple cracks itself from the buff `decay_tracker` (BuffDefinitions 3339) and the monster's stat `current_decay` (key 0x6b47): the
  second, stronger look starts where the Decay is enough for 3 seconds of consuming (0x141a88be0). The server sends both.
- **Impale** (`InstanceSessionPoe2.Impale.cs`, one store for attacks and spells). From the data (KeywordPopups row 441, GameConstants
  rows 83 to 86): 30 % of the hit's physical damage before mitigation, 20 on a target, one taken by each extracting hit, the strongest
  first, 20 % of it within 1.5 metres from a poisoned target; a hit that can inflict it takes none, a spell takes one only with
  `spells_can_extract_impale`. Ours: with 20 on it a stronger one takes the place of the weakest; no end, since the text names no
  duration (`impale_lasts_X_ms_instead` gives one). Not built: Festering Wounds, Spectral and Electrified Impales, the magnitude a
  pinned target adds. What follows an extraction belongs in `AfterExtraction`.
- **Bonestorm** (`InstanceSessionPoe2.Bonestorm.cs`): read from the client (action 0x141f5df70 to 0x141f5e540). A step of the channel
  adds the skill's number of projectiles, up to 20. Let go, spike k of n leaves after k × 0.3 / n seconds and never younger than 0.65 s;
  they land on a line of 40 cells from the aim onwards, in an order drawn from the action's seed. A consumed Power Charge adds 7 to
  the explosion's radius of 5, each further one 40 % more area. Its explosion's stat set ignores only the projectile count and the
  damage, so the explosion Impales as the spike does.
- **Explosions of a projectile spell** (Fireball, Ember Fusillade, Firebolt): a stat set takes over the first set's stats except its
  `IgnoredStats` (GrantedEffectStatSets), so their explosion has the projectile's damage, while Frostbolt's ignores it and has its own.
  The two are labelled apart (Projectile, Explosion). That the struck enemy takes both is inferred from that, not traced.
- **Eye of Winter**: the Eye hits nothing. It throws n shards a second (n its projectiles), each -1500 degrees / n further round than
  the last (`0x141f64634`, n `0x141cf7aa0`). A use's first hit on each enemy deals 400 % more; each kind of ground (burning, chilled,
  shocked) and orb it has passed gives the shards after it 50 % of their damage as that element. Ours: an orb counts within 5 cells.
- **Mana Tempest** (`InstanceSessionPoe2.ManaTempest.cs`, action ManaTempest, vtable `0x1436c6a18`): drains 1 % of maximum mana a second
  (CostTypes `ManaPercentPerMinute`, 60) and 30 % of what is spent in it more each second. Its radius of 26 takes no area modifiers.
  Mana-costing spells cast inside gain damage as lightning, and their projectiles split once, at the first hit, to random targets within
  60 cells of the one struck (`0x141cd65e0`, `0x141cdcd00`). The client's storm is a detached action that only code id `0x1fb` makes, and
  it looks for `mana_tempest_buff` then, so the buff goes first; code id `0x30e` tells it inside (1) or outside (0). Ours: the storm
  goes on for the 2 seconds of `mana_tempest_effects_linger_X_ms` after the player has left it, also for what is cast then, and the
  cooldown runs from its end. The real client has not shown it yet.
- **Comet**, quality: `base_spell_%_chance_to_echo`. The client's action draws it from its own generator (TinyMt of sequence, clone, repeats left
  and caster), after the draw for the cascades' axis: 1 to 100, at or under the chance one echo more (`0x141daf97c`-`0x141daf98c`). The
  server rolls the same (`EchoesByChance`) and sends the stat (`0x4bb3`) in the skill's record.
- **Frostbolt**, quality: more damage of the projectile and of its explosion once it has pierced an enemy; that the explosion counts as
  Projectile Damage is ours, as for the supports.
- **Spark**, the second hit on one enemy: the sparks of a cast share one hit list, and each spark empties it every
  `spark_min_time_between_target_clearing_ms` (1000) counted from its launch (`0x141f48667`, timer `+0x7d4`, list `+0x660`). A
  spark that flies on or comes back can so strike the same enemy again from the next whole second on, not a second after its last hit.
- **Frost Wall** (`InstanceSessionPoe2.FrostWall.cs`, action FrostWallNew, vtable `0x143745fa8`): Ice Crystals of the type `FrostWall.ot`
  (object_size 4, blocking) with the level's life for 8 seconds. The player's hits wear one down; broken, it deals the wall's damage
  within its radius, with a Lightning Infusion a second explosion of the infused set. Monsters walk round it. Ours: the client's action lays
  out no crystals, so their places follow the old action FrostWall (`0x141ced860`: one step of `wall_expand_delay_ms` per 14 of the
  length), read as one crystal in the middle and one more on each side per step, 7 apart; no explosion breaks another crystal. That the
  length counts grid cells and grows with the area is taken over from the client's Flame Wall (`0x141e1d040`). With Fortress the same
  crystals stand on the circle, from the caster's facing on.
  A crystal dies of any push (`FrostWallBase.ot` `actor_dies_on_push`, asked at `0x14222d590`). A monster whose pushiness is more than 9
  above the crystal's 40 (`Poe2Bodies.PushesIceCrystals`; `0x1420fb150`, `0x1420ed330`) walks at it and breaks it; in the wall's first half
  second its explosion then deals 80 % less. The smaller ones have the crystals as bodies in their way. A hit that knocks back breaks it
  as well; that the crystal would have to go a whole cell is ours, and no code of the client was found that knocks one back. A skill of
  the type SkillConsumesFreeze shatters it whatever its life (KeywordPopups IceCrystals).
  Spark and Ball Lightning can damage crystals. Spark uses the path of the projectile. Its fork and chain
  continuations use straight segments. A large monster overlapping a new crystal can also break it at rest.
- **Lightning Warp**: the target in culling range dies and explodes, and the player is put where it stood by the message of the game's own
  teleports; the client's action (vtable `0x1436addb0`) has no methods of its own. The infusion it leaves is then at the player's feet.
  With no enemy clicked, a Ball Lightning within 15 cells of the aim is the target when it is nearer to it than any enemy (ours).
- **Lightning Conduit**: 10 % more damage per 5 % the target's shock adds, and extra bolts, one each in turn, with a shocked enemy in
  the cone. The client has no reader of either stat; whole steps of 5 % and the order of the bolts are ours. The shock stays.
- **What the client's own actions are told** (`DetachedAction` 0x1fb, `DetachedActionEvent` 0x30e): Living Bomb's action bursts by
  itself only when its 15 s are up, so an early burst is an event without data (`0x1416cfc50`). Ball Lightning's end is a skipped byte
  and the cell as two raw u32 (`0x14176dba0`); it draws the last burst only for a ball that consumed fire. Each bolt of Lightning
  Conduit past the one per enemy the cast draws is an action of its own with the target's id (`0x14170faf0`). Inferred: the balls of a
  cast are its detached actions in the order they fly. Ours: the clone numbers of those bolts, from 64 on. Not seen in the client.
- **A skill's own speeds** (its quality, or constants): `base_projectile_speed_+%` (Spark, Eye of Winter), `base_cast_speed_+%`,
  `active_skill_cast_speed_+%_final` (Flameblast) and `base_cooldown_speed_+%` (Frost Wall, the grenades) join the supports' and the
  player's of the same name, in the hits and in the skill's record. `attack_speed_+%` as a gem's quality (Ice Strike, Primal Strikes,
  Wind Blade, Haemorrhage, the wolf's Shred) is not in that list yet.
- **Profane Ritual** (action RitualOfPower): needs a corpse, the target or one within 20 cells of the aim (`0x141c72440`), and not one
  that carries a ritual already (`0x141c726e0`). It runs from the release, and at its end the corpse is consumed for a Power Charge. At
  most five; the limit must be in the record (`virtual_ritual_of_power_maximum_number_of_rituals`): without it the client keeps one, each
  new one ends the last (`0x142225b10`). The same was missing for Thunderstorm and Batwing Brume.
- **Raise Zombie**: without a corpse near the aim it takes a Power Charge: an empowered zombie (hits `0x1426bf17b`, damage taken
  `0x14277066a`, walk `0x142641bef`) and two plain ones. Corpse before charge and what the quality scales are ours.

### What caster weapons bring

Each works from the weapon and, in the tests, as a gem. Build 27491293.
- **Galvanic Field** (`InstanceSessionPoe2.GalvanicField.cs`; Galvanic Wand; action TeslaSphere, vtable `0x1438bb090`): the cast gives
  `galvanic_field_bonus` (30 % more chance to shock); the player's next shock takes it and makes the orb on that monster. The client makes the
  orb only for 0x1fb (`0x141e489d0`: a byte 1 and the monster) and then draws the bolts itself: every 0.6 s for 8 s at the nearest within the
  radius, the carrier among them, then after 0.1 s each to the nearest within the secondary radius but for the last two (`0x141e49307`).
  Its radii are cells as they are (`0x141e4df90`). 0x30e (`0x141715e90`) puts the orb on a cell once its carrier is dead (that it stays: ours).
  Not built: `chaining_range_+%` for the jumps (`0x141c13060`).
- **Burning Effigy** (`.DarkEffigy.cs`; Searing Wand): Dark Effigy's twin, one projectile at each ignited monster within its range.
- **Dark Pact** and **Abyssal Pact** (`.LifePacts.cs`; Dark Staff, Rotwood Oar; action SkeletalChains, vtable `0x1438b6780`): a minion near
  the aim loses a share of its life and the blast round it hits for as much more. Without a minion Dark Pact takes the player's life, for twice
  the damage; Abyssal Pact does nothing, nor with one that cannot be damaged. 0x30e (`0x1417113b0`) tells the client the chain's target (byte
  1, before the contact) and the blast (byte 0, the target, a byte that picks one of two effects; which is not known, 0 sent). Inferred: the
  life is added to the base damage; Dark Pact's share is of the life the minion has, Abyssal Pact's text says "maximum"; which minion it is.

- **Supporting Fire** (`.SupportingFire.cs`; the Tactician's Unleash Hell!): one Artillery Squad, undamageable, immobile (its .ot) and without an
  AI. Its Command, Death From Above, is the client's action DeathFromAbove, which works the volleys out itself (1.0.1): from the contact on the
  first after 0.5 s (`0x141c5f250`), six in all, 750 ms apart (`0x141c5f1f6`), each where the enemy the flare holds is by then. A volley
  (`0x141c5f340`) covers a rectangle round the flare, the first radius long (14 metres) on the line from the squad to the aim and the second wide
  (the .csd: "Volley length", "Volley width"); its hits begin 0.3 s after it is let go (`0x141674de6`) and pass from the near end to the far one
  in 0.5 s (`0x141c6be00`), with a clear line to the flare. `explosion_delay_ms` is not read there. 1 % damage for each Strength, 1 % area for
  each 3 Dexterity. Ours: the squad stands on the player's cell when it is commanded.
- **Liberator's Chariot** (`.LiberatorsChariot.cs`; the Knight's Glorious Entrance; action MountedCharge, 1.0.1 vtable `0x143a12db0`): half a
  second after the use he rides at his movement speed, 30 % increased, turning 90 degrees a second (`mounted_charge.geal`, `0x14220c352`) towards
  the cell aimed at, straight on within 100 units of it. Who comes within the area of him is hit once a ride (`0x141ef7a50`). A cell of a walk
  value below 2 on the line of 275 units ahead (`0x141ef6c34`) is the crash: 0x30e with the byte 1 for the action itself (`0x141ef7560`), and the
  second set's hit there. Let go with an enemy within 20 cells of that place it explodes too, which the client finds out itself (`0x141ef55d0`).
  Its banner (buff `kansei_drift_banner`) goes with him and stays 10 s where the ride ended; the Standards work twice as fast while he rides.
  Not done: the standard is not drawn. Ours: a banner that stood goes when the ride begins.
- **Queen's Procession** (`.QueensProcession.cs`; the Ritualist's Devotion to the King; buff `queens_procession_reservation`): the dodge key still
  asks for the roll (`0x1401aea14`), half a metre longer, and the client draws the swarm from `dodge_roll_is_replaced_by_locusts`, which its roll
  and sprint read (`0x142837220`, `0x141eef2b1`). While he sprints, turning 300 degrees a second for 150, the swarm hits all within 3.5 metres every
  0.3 s (cooldown recovery shortens it) with two Impales. If it hits anybody he takes the level's physical hit, with 300 % more stun buildup, and a
  Swarm's Advance (`accumulated_locusts_stacks`, at most 50), each 2 % more damage of the swarm. Others' hits neither stun him nor end the sprint;
  his own can fell him. The buildup does not empty while he sprints or has a stack; the stacks go 4 s after the sprint. Inferred: his own hit
  meets his armour and is neither evaded nor blocked. Ours: the first hit comes one interval after the sprint has begun.
- **Spiralling Conspiracy** (`.RavenFlock.cs`; Perching Staff): one undamageable minion without an AI; the damage over time is dealt round the
  player, with 5 % more damage and area for each raven (buff `tangmazu_raven`, at most 30). The buff `tangmazu_raven_flock` on a monster holds
  what it takes a minute. Its Command, Mad Flight, needs ten ravens and hits the ground between two mirrors (secondary radius: 7 metres apart,
  radius: 2.2 metres wide, by poe2db's text) for 5 s every 0.12 s. Ours: the mirrors stand along the way to the aim. The second skill of a
  weapon's skill has its id with bit 12 set, as a gem's has (inferred).

### The player's storms

A storm is a skill whose ActiveSkillTypes name Storm (row 241): Firestorm, Icestorm, Thunderstorm, Tornado, Stormhunt, Batwing Brume,
Mana Tempest, His Dark Horizon, Mana Battery and Storm Caster's two tornados. Orb of Storms and Tornado Shot do not have the type.
The server keeps the area of the first four while they last (`StormsAt`; the others are not built, so nothing counts as inside them).

- `enemies_in_your_storms_have_resist_all_elements_%` is added to the fire, cold and lightning resistance of a monster inside one, before
  penetration, for every hit on it. The client has no calculator for it; that several storms count once is read from the text.
- `skill_speed_+%_while_in_storm_skills_you_use_yourself` holds while `you_are_inside_X_of_your_storms` is not 0 (the client's condition).
- The storm is its larger radius; the extra reach of a bolt at the edge does not count (ours).

## What a skill's record must have, or the client ends or draws the wrong thing

The client takes a skill's stats from the record alone. Found missing on 2026-12-25 and added (`Poe2SkillRecordStats`):

- **Frost Bomb**: `skill_detonation_time` (0x54a3). Without it the bomb has no pulse and takes one off the list all the same
  (`0x141cece81`): access violation at `0x14172d5c9`. With it go `virtual_maximum_number_of_frost_bombs` and the radius.
- **Every skill**: `skill_behaviour_variation`, `skill_art_variation` and `damage_hit_effect_index` of its GrantedEffects row
  (gems.json `variations`). Ice Nova without its 4 took the unused art 0; its light stayed on the ground.
- **The hands' own attacks** (the weapon's, Default Attack with skill id 0x102, Punch) had none of the next entry in their records, so the client's
  step was 0 and it walked ten cells further up to an enemy than the data says (seen in the real client, 2026-12-27). They have it now. The server
  takes the step from the record it sends (`PlayerMeleeStep`), so both walk as far. `Game_POE2_WEAPON_ACTION_STATS=0` leaves it out on both sides.
- **What the action class reads** (261 skills): `Poe2ActionStatReads100`, written by `scripts/re/poe2/action_stat_reads.py --table`
  from the client's code: the main set's own stats, and the finals the client does not work out from the record (radii, duration,
  wall length, fuse). Flame Wall had neither duration nor length and drew no wall. Off with `Game_POE2_ACTION_STATS=0`. Its second table,
  `SharedByEffect`, has what is read in methods more than six classes share (165 skills lacked one of 55 stats: knockback distances, how long
  a channel starts and ends, a melee dash's range, curse and warcry radii, a warcry's count per monster power); off alone with
  `Game_POE2_SHARED_ACTION_STATS=0`, not seen in the client yet. The client takes a record's
  number as it stands (0x142b60d80), so none of them adds to itself; where it adds one to something else, that was not in what we sent. Finals
  sent since: the off hand's dash, "projectiles cannot chain / fork", "can ambush". Left out, by reason:
  - `skill_projectiles_are_arrows`: with it the client takes `arrow_speed_+%` and the arrows' count instead of the projectiles' ones we send.
  - `virtual_skill_is_combo_stacking`: it runs the client's own combo counter, which the server does not feed.
  - `attack_is_melee`, `is_empowered_attack`, the hands' speed and reach, what works without mana or mounted: they go by the weapon, the player's
    stats or a state, not by the gem. The bear skills' further attack time by stance (0x1427110c0) is in neither clock.
  - The totals of pierce, fork and chain are in the record already, made by the server (`ProjectileContinuationPoe2`).
  - `unscaled_number_of_terrain_only_chains_for_projectiles` and `..._for_arrows`: their calculator (0x14278fcb0) returns 0 in every case.
  - `virtual_number_of_spirit_strikes` (0x1427da9d0): `melee_attack_number_of_spirit_strikes`, for a final strike plus
    `final_strike_number_of_spirit_strikes`; no gem, passive or item has either, so it is 0.
  - `total_skill_area_of_effect_radius_+%_including_final` (listed for Frost Wall): 0x141d7ca50 reads it only for the consecrated ground of
    `support_holy_descent_...`, not for the wall, and hands the radius to the actor's +0x290, which is empty in the client's class (vtable
    0x143931110, 0x14012f4b0): the server's ground object is the only picture, so there is nothing to send.
    The other skills get the area in the radius we send, so it would count twice there (inferred).
  - `virtual_maximum_number_of_projectiles` (0x142762630): for the grenades their total uses, sent with their barrage stats by the
    grenades' own code; 0 for every other player skill.
  - `arrow_rain_fall_speed_+%` (0x142717000): sent by the rains' own code (`Poe2RainFall`), with the server's rains at the same speed.
  Finals other than these are not sent yet; `action_stat_reads.py <survey.json>` lists them per skill. A stat only read behind a condition is
  listed too, and a class reached through more than one indirect call can be missed.
- **Every further stat set** (196 effects): its own stats list (`Poe2FurtherSetStats`; keys from `scripts/re/poe2/stat_set_keys.py`).
  The client builds each list over the main one (`0x142574642`) and takes a list's own value, even 0, else the main list's
  (`0x142b60d80`); nothing adds up there. The lists used to be empty, so a further set was the main set again. Cluster Grenade's
  small grenades are started by the client when the flight ends, unless the set has `is_cluster_grenade_bomblet` (`0x141d3f0b0`):
  without it each started the next, without end, and the client hung (live 2026-12-26). It is the only gem found whose action starts
  itself unless a flag of a further set forbids it. A list has what differs from the main list: the set's own stats with what it
  inherits, 0 for what it ignores, and the finals of areas, durations, fuses, walls and projectile flags. Off with
  `Game_POE2_FURTHER_SET_STATS=0`. Not in it: finals of single skills (sand disks, Ball Lightning's hit frequency, Blade Vortex's
  hits per blade, combo, Glory, attack times).
  - **Monsters and bosses** (60 skills): the same, from `Poe2MonsterSetStats100` (`scripts/re/poe2/monster_set_stats.py`, run after a
    change of a monster or boss file and before `stat_set_keys.py`). Off with `Game_POE2_MONSTER_SET_STATS=0`. A monster's main list
    still has the set's stats only for a shot, a mortar and a commanded skill. None of the 60 can start itself without end: no monster
    has Cluster Grenade's action with behaviour variation 6, and the plant's orb (`0x141f38840`), Viper Napuatzi's spear
    (`0x141faf2c0`) and the Skeletal Sniper's gas shot (`0x141e79b40`) stop by a state or a count of the action. Not seen live.
    Monster sets often repeat a value of the main set and ignore nothing (3 of 179 ignore), so the sum is odd: the fire melees' "80Convert"
    has 120 %, Blazing Lance's flame wall 8 s of 4 + 4. The client's composing (`0x1421cb160`, `0x1422d3770` for each set) shows no
    exception for monsters, but nothing proves that the game's server sends the sum. The client draws by the number it gets (the wall's life is
    `skill_effect_duration` of its action's set, `0x141d3a039`), so these sets stay empty unless `Game_POE2_MONSTER_SET_STATS=all`. A film
    of our server shows only what we sent; the proof needs the game's own wall. For gems the sum is right (web, poe2db and the patch texts
    there): Siege Cascade's explosion 0.8 m of 4 + 4, infused Ice Nova 4.8 m of 32 + 16, Earthshatter 2 m, Stormblast Bolts 1.6 m. The server's own monster hits and grounds still go by the main set.
  - **A grenade's own fuse** (`grenade_fuse_duration` of the main list) is sent too, with the supports and the player's fuse as the
    server counts it: the client's action has no other source for it (`0x141d3f800`), and without it bursts a grenade where its flight
    ends, before the server's hit. Not sent for Cluster Grenade and the melee
    launcher while they are refused (`HangRefused`; sent once `Game_POE2_UNTRIED` names them). Off with `Game_POE2_GRENADE_FUSE=0`.
  - **That a grenade bounces** (`skill_is_grenade_skill`, `ballistic_projectiles_always_bounce`, and Adhesive Grenades'
    `grenade_skill_does_not_bounce_off_ground`) is sent as well. The client asks the record at each touch (1.0.1: `0x141d13d80`,
    `0x141d162c0`); told nothing, it ends the grenade at the first one, whatever the fuse. Filmed with the fuse alone: Explosive Grenade came
    down 27 cells away and burst 0.1 to 0.2 s later, 2.5 s before the server's hit. Off with `Game_POE2_GRENADE_BOUNCE=0`. Not seen
    live with it: a filmed grenade has to bounce and to burst when the server's hit lands. Open: the server still hits at the aim, not where the
    grenade comes to rest, and Explosive Fervour's `grenades_explode_on_impact` is told by no record.
  - A weapon's own attack or spell (Sword Slash) has the lists too, without the player's areas and durations.

Seen in the real client with the fix (1d9f9726): Frost Bomb pulses and bursts without a crash, Ice Nova's light goes. Not yet seen:
the action stats, Flame Wall's wall among them. Frost Bomb's frost was still on the ground 75 s later; whether it should be is open.

**Volcano** (`InstanceSessionPoe2.Volcano.cs`, client class `0x1438e3598`): a channel. The first stage comes half a use time in, one
more with each further use time, four at most; let go before the first and there is no volcano. The server used to play it as single
casts, so each repeat restarted the client's action and nothing was ever drawn. Let go, it erupts (+150 % damage and 4 more
projectiles for each further stage), stands for its duration with one projectile every 500 ms, and throws the slam set's projectiles
at each slam, ten at most. How many the eruption and a slam throw is their own set's `base_number_of_projectiles`; the first set has none. The client makes the object and the projectiles; where they land is drawn from the action's sequence, and
the server draws the same cells (`0x141f4dec0`). Not proven in the client: the picture, the standing action's clone index (2), and
the time in the air, which is the ground distance at the projectile's speed (the mortar arc is not read). The client moves a landing
cell that a wall blocks (`0x141f4bce0`); the server does not.

**The objects of a skill** (`Poe2SkillObjects100.cs`, generated by `scripts/re/poe2/skill_objects.py`): 61 object types belong to the
art of a player's skills. The client makes 20 of them itself (`no_serialise` or `client_only` in the .ot chain: traps, Volcano, Solar
Orb, Thunderstorm, the cracks of the slams); the other 41 are drawn only when the server creates them. `SkillObjectPoe2` writes any
of those from its type, with its shared states by name. Which skills create theirs is in the skill survey, not here.

**Flameblast on a Solar Orb** (`InstanceSessionPoe2.FlameblastOrb.cs`). The client's channel (FlameblastChannelled, vtable `0x143778260`) looks
for the orb itself when it starts (`0x141ce9a20`): the nearest of the player's Solar Orbs within 24 cells of the aim
moved by (-5, -5) that nothing stands before (`0x141ce9e10`). The burst is then round the orb. It pauses the orb (`0x1416eac20`) and lets it
go on when the channel ends (`0x141727320`): the orb's clock stands still, its next pulse comes a whole period after the release, and its life is
shorter by what that pulse was put off. The channel ends when the player is further than its range and 10 cells from the orb, or loses sight of it
(`0x1417273f0`). No message is needed: `0x30e` (`0x141eadb80`) does the same to an orb, and the server does not send it. Not built: with
Player `+0x44f` at 2 or 3 the client takes the orb that lies best in the aim's direction, up to 96 cells away. That byte is the input device
(`PlayerInputPoe2.cs`): the server sends 2 for a gamepad, so with one the client may take an orb that the server does not. `flameblast_cast_speed_+%_final_when_targeting_solar_orb` is read by the client but no gem carries it. Not seen in the real client.

**Where the walls stand**: Flame Wall and Frost Wall stand at the aim, however near. `console_cast_on_self_custom_range` (15) is asked for by the
client's input code only (`0x1401e3e5f`, `0x1401e8686`), before it sends the aim; no action class reads it.

**Flame Wall** (`InstanceSessionPoe2.FlameWall.cs`): the client's action draws only the cast's flash (`flame_wall_cast`). The fire that
stays is objects of the server: SkillArtVariations' `ObjectArt` → MiscObjectsArtVariations 9 → MiscObjects 91,
`Metadata/Monsters/Anomalies/Firewall`, with the states `parent_gameobject_id`, `firewall_action_id`, `firewall_detach_id` and
`infused`. They stand as the client's action lays its own cells out (`0x141e1d040`), and the wall's length is grid cells there, not area
units. Ours: that the detach id is the cast's first clone, 2. Not seen on the real client yet.

**What Flame Wall adds to projectiles** (`InstanceSessionPoe2.FlameWallShots.cs`). The amounts are the gem's second stat set,
FlameWallProjectileBuffPlayer: 2 to 3 fire at level 1, 27 to 41 at level 20, and 1 to 4 (3 to 65) lightning when the wall consumed a
Lightning Infusion. From the client:

- A projectile takes the wall on when it touches one of the pieces (`0x141cfb500`: `object_size` 3) and is of the same team: the
  player's and the allies', every volley.
- It holds one wall only (`+0x5f0`; a projectile that has one is passed over), so several walls do not add up.
- It keeps it until it ends, and a fork's projectiles have it too (the copy, `0x141cf23f0`). There is no duration of its own.
- The ignite: the gem has no value for `flame_wall_projectiles_ignite_effect_+%_final` (the text's "less Magnitude of Ignite"), so
  the added fire counts for the hit's own chance to ignite and its magnitude like any other fire damage.

Inferred: that it is added damage of the projectile's hit, so the player's increases, the skill's conversion and an attack's damage
share apply to it. The client only lists `firewall_minimum_added_fire_damage` among the conditional stats of a hit (`0x1427aaca0`); the
sum is the server's. That a projectile's explosion has it is inferred too, the one of a Ball Lightning infused with fire included. Ours: for a minion's basic shot the amount is added whole
and keeps the hit's own element, as the added damage of the presence does.

Not built: bolts of a crossbow's ammunition skills and the minions' own projectile skills (Commands).

### A skill without a clip, and an attack aimed at herself

- A persistent skill that no clip of the player's plays (Rhoa Mount, Wolf Pack, Arcane Parry, the heralds) gets no action when its key is
  pressed. Such an action has no end in the client: every later one is queued behind it, its hits land and she stands still (lab
  2026-12-26: 75 actions behind Arcane Parry's, 51 behind Rhoa Mount's). This holds for a skill the server has no code for, a Command, an
  Invocation and an item's own skill too. Not yet seen in the real client after the repair.
- An attack round herself (Blade Conduit, Sandblast) names the player as its target when the cursor is on her. It then starts at her own
  cell, with its mana, cooldown and Glory; before, only the action was answered and nothing was struck. Not yet seen in the real client.

## The player's states the client asks for as stats

The client decides many things from stats of the player that no item or passive holds: a state of the moment. It works none of them out
for the player, and a buff's granted flags give it none either (build 27491293). `InstanceSessionPoe2.PlayerStateStats.cs` computes them
all after every message and tick, compares them with what the client was told and sends only the differences. In every update of the
sheet the state's value takes the place of the sum under the same name, so the two never overwrite each other.
`Game_POE2_PLAYER_STATE_STATS` (on unless "0") takes all of them back at once, also while the server runs.

- **Charges** (`current_removable_power_charges` and its two sisters): the count less the minimum that cannot be spent, 0 where charges cannot
  be consumed. The client lets Raise Zombie start without a corpse (`0x141d88880`) and skills past their cooldown (`0x140196f30`) only by them:
  with endurance Infernal, Seismic and Fortifying Cry, Ferocious Roar, Arctic Howl and Intimidate, with frenzy Ice-Tipped Arrows.
- **Animal forms**: `cannot_shapeshift` and its x seconds after turning human, which the server keeps to as well. Nothing in the data gives the seconds.
- **Stealth**: four stats. Inferred by name: "has gained Stealth" means since entering the area.
- **Costs**: life instead of mana with Blood Magic, and the one spell in seven seconds that Greater Arcana Affinity makes free. Inferred:
  the first is free at once and the seven seconds run from its use. The client's stat holds for all skills, so it may ask for an
  attack that cannot be paid; the server refuses it.
- **Others**: infusions a supported skill may not consume (in the skill's record), Feral without a talisman, no blocking, immobilised, the
  heavy stun bar that stays, the next boosted slam.
- **Not sent**: `total_weapon_swap_duration_ms` is 0 in the data (Character.ot) whatever the swap speed; at 0 the client swaps at once, as the
  server does. `virtual_phase_through_objects`: the dodge roll reads the item's own stat. `dodge_roll_is_replaced_by_locusts`: sent only
  with Queen's Procession itself (below).

Not seen live.

## Skills that an item's modifier grants

`Poe2ModSkills`, `InstanceSessionPoe2.ModSkills.cs`; `data/poe2/mod-skills.json` (`mod_skills.py`: ModGrantedSkills, 161 modifiers).

- The gem is an item nested in the item (`Item.InherentSkill`), as Echo of Kalandra's Reflection. Whatever makes or changes an
  item passes it through `WithInherentSkill(item)`, which puts the gem in or takes it out; a new craft must do so too.
- Several modifiers of one item can each grant a skill (The Coming Calamity, The Thaumic Draw, Earthbound). The Mods component carries a
  list of nested gems (client reader 0x1429070d0), at most four here. The server sends more than one only with
  `Game_POE2_SEVERAL_ITEM_SKILLS`, on; without it the first skill plays and
  each further one is refused with a line in the log. The Thaumic Draw carries its two (Archmage, Mana Tempest) without the switch: the lab has seen
  them together (`Poe2ModSkills.SeenTogether`).
- **Skills of unique armour that no real client has been sent** stay off whoever wears the item: `ItemSkillsUnseen` and `ArmourAttacks` in
  `InstanceSessionPoe2.Untried.cs`, opened by `Game_POE2_UNTRIED`. One the lab has seen comes out of the list. The tests open them.
  Since 2026-12-27 those of `ReadAgainstTheClient` are open without it: their messages were read once against the client's code, and nobody
  has seen them there yet. `-name` closes one of them, `-all` everything that is not named.
- **Black Powder Blitz** (Shankgonne, `InstanceSessionPoe2.BlackPowderBlitz.cs`): its buff's flag 0x5854 makes the client's dodge key use
  BlackPowderBlitzPlayer (0x1401ae5a0); the server sends the flag with the player's stats, as Blink's. The leap goes (int)(75 x sqrt(1 + movement velocity permyriad / 10000)) cells along the root motion of
  `CannonDodgeRoll`, in 1 s over the same root (0x141cbdf80, 0x141cbe6b0); the explosion is at its start (the clip's contact is at 0). It is no dodge
  roll: nothing that asks for one counts it.
- **Packleader** (Alpha's Howl, `InstanceSessionPoe2.Packleader.cs`): packs of every type and no other companion; they attack only within 4 s of a
  melee attack of yours, with 6 % more damage for each in 8 s, up to 30 %.
- **Curses on the wearer** (`InstanceSessionPoe2.UniqueArmourCurses.cs`): Shackles of the Wretched puts a curse you inflict on you too, Soul Mantle a random
  one when a totem dies, beside the one you have. Inferred: the values are the whole curse's, and a totem dies by its time and its limit too.
- **Idle Hands** (`InstanceSessionPoe2.IdleHands.cs`): a Puppet of yours casts one of your spells while an enemy is in reach. Inferred: the spell is drawn at
  random, the Puppet stands where you do and takes your cast time, and it pays nothing. Not done: spells of the set not in use, those that summon,
  and the spell a weapon grants.
- **Enduring Legacy** (The Fallen Formation, `InstanceSessionPoe2.EnduringLegacy.cs`): takes banner gems in its sockets. Each reserves 60 Spirit, not its own
  30 besides, and its aura is around you with the magnitude and area of the skill's level, without Glory. Inferred: a placed banner of the same kind
  counts alone, the item's supports apply to the banner.
- **Cast on Block (Svalinn), Cast on Charm Use (Bijouborne) and Spellslinger (an amulet's modifier)**: a spell gem goes into the item's own socket and is triggered as from the
  gem (`ItemMetas`, `SocketsInto`, `NestedGems`), with its level, quality and the supports beside it. A gem's attributes and level are asked for.
  Not played from items: Thundergod's Wrath and Curse on Block, which the server does not play from a gem either.
- **Cast on Charm Use** (`EnergyOfCharm`): 2 energy for each charge that a charm's use takes, none for a use that takes none (paid with mana, kept by
  chance, free). Its spells go at the enemy that brought the charm on: whose hit, curse or stun it was, or who died. Inferred: at the player's own place
  when no enemy did, and the last enemy to hit is the one that stunned. Not seen in the client yet.
- Skill id: class 100, the equipment inventory's code << 22, the number of the nested skill << 16 (client 0x1422d2070, codes 0x14229e9b0);
  one in its socket has (socket + 1) << 8 besides, as in a meta gem (build 27643583: 0x1422ebaf0, codes 0x1422b8440).
  Weapon set III has the codes 7 and 8.
  On the server a granted skill's place is number << 4 | equipment row, with 11 to 13 for the rows above 15 (`ModSkillPlaces`, `ModSkillOf(place)`). Its supports are saved
  under number << 4 | socket, and its experience by number where it differs from the item level's.
- Its level follows the item level, and its sockets for supports the level of its gem (2, 3 from level 10, 4 from 15, 5 from 20:
  GrantedSkillSocketNumbers, `Poe2ModSkills.SocketsAt`). That the table means the gem's own level is from the web (poe2wiki.net/wiki/Gem_socket,
  read as a search result only: 3 and 4 sockets at skill level 10 and 15, character level 36 and 64); the required levels of our gem
  table are the same 36 and 64. The count reaches the client inside the item, and no reader of the table was found in the client.
  The gems of skills from passives and ascendancies follow the same rule (`GrantedSockets(slot)`).
- A support in a socket that the level no longer gives stays in the item and in its save, does nothing, and can be taken out, not put
  back (ours). With two skills on an item, supports of the second are lost when the item is loaded with the switch off again.
- A grant counts only when the server plays the skill (`PlaysGranted`). Any other is refused with a line in the log, and does not
  roll as a desecrated modifier of The Unborn Lich. Those refused on weapons and off-hand items are named in
  `ModSkillsPoe2Tests`; a skill that is switched on, an ammunition, or an empowerment needs code of its own first.
- Attacks (`ItemAttacks`): with `Game_POE2_UNTRIED=all` or by name their items grant them, and the attacks' general ways
  play their hits, not the rest of their texts. Off until the lab has used one.
- Skills that a unique weapon triggers (`ItemSkills`: Anchor Drop, Ember Fusillade, the Surges, Raise Husk and eight more) are off in the same way
  (`ItemSkillsUnseen`): no client has been sent one from its item. One that did well in the lab comes out of the list.
- While an action runs the server can send it a further message of its own (S→C `0x30e`, world), whose rest the action's class reads at
  vtable +0x500; the use itself (`0x1c8`) has no such part. Most classes read nothing (0x140132d40). These do: Tasalio's Charge
  (0x141794890: u32, u8), Batwing Brume (0x1417537c0), Arctic Cyclone (0x14167d500), Molten Crash (0x141fe8030), Fangs of Agnar
  (0x141c14bd0), Phantasmal Arrow (0x1415faf40), Mana Tempest (0x1416d1310), Soaring Midnight (0x14177b8d0: two cells, u8), Blood
  Sacrifice (0x141693140: u8). We send none of them, so what those messages show is missing.
- A granted persistent minion (Sylvan's Effigy's Azmerian Wolf) is on as long as the item is worn and its Spirit fits, after the gems';
  it has no saved switch (ours). Other granted skills that stay switched on are refused.
- The skill comes and goes with the item, its weapon set, its requirements, and a craft on the worn item.
- The wearer uses the highest level up to the gem's whose character level and attributes he meets, else the lowest (client 0x14210c880,
  0x142ad6280; the item's own requirement counts the gem's lowest level only, 0x142907e6a). "+N to Level" comes on top.
- A base's own skill has the same skill id on every main hand, so a weapon changed directly for another is told apart by the effect
  (`PersistentTick`). Changed for one with the same skill, the running one stays (open).

### Reflection (Echo of Kalandra)

`InstanceSessionPoe2.Reflection.cs`, `ReflectionPoe2Tests`, `GrantedSkillsPoe2Tests`; server tests only, no real client.

- The copy uses the socketed sword attacks in turn. It passes over one that lacks its charges or Glory, or is on the copy's own
  cooldown (ours: the data does not say whether it shares the owner's), and pays with the owner's mana and Glory.
- A sequence (Perforate, Haemorrhage) goes on strike by strike, each with its own set, speed and contact.
- Cyclone is one channel: one start, a stroke after the other, one end when no target is left, at the soonest after
  `channel_start_lock_cancelling_of_attack_time_%` of a stroke (230; that this is the least time is inferred). Other channelled attacks are left out.
- A hit has the weapon's damage with the supports and the skill's own conversion, and meets armour and resistances as a minion's. Ours: none of
  the owner's increases, critical hits or accuracy. Cyclone hits all round the copy; another hit with a radius all round the target (ours for slams and dashes).
- Missing: what the attacks do beside their hits, ailments, and Cyclone's cost per second. Open: how near the copy must stand; it compares
  cells with the weapon's range, which the owner's path divides by `UnitsPerCell`.

**Skills granted by bases** (wands, staves, sceptres, traps: ItemInherentSkills, `InstanceSessionPoe2.WeaponSkillLevel.cs`).

- The table names no level. The client's item card reads it from the gem nested in the item (0x142ac1af0), so the server decides it.
- The gem's level is the highest, up to 20, whose required level the item level reaches: 36 gives 10, 64 gives 15, 78 gives 18, 90 gives 20.
  That it is the item level is from the web (poe2wiki.net/wiki/Granted_skills, read as a search result; a guide's item level 82 Omen Sceptre
  has Malice 18: games.gg). That it is the highest one reached is inferred: the client has this rule for passives' skills with the
  character's level (0x14290bbe0), and the level on the card of each of the 81 uniques with a skill of their own is that of the unique's level.
- An item without an item level (an old save) counts as one of its base's drop level (ours). Nothing is written into the save.
- The wearer's limit and "+N to Level" are those of the modifiers' skills above. `MainHand.Grants.Levels` holds only the row of the level in use.
- The server reads the base's skill as its gem at that level (`GemOf`), so damage, cost and cooldown are the gem's.
- Parry, Raise Shield and Spear Throw come from an implicit and follow the same rule (`ImplicitSkillLevel`). That Parry and Raise Shield have
  levels 1 to 20 is from the patch note of 1.0.0 (poe2db.tw/us/Parry) and gems.json; that the item level sets them is inferred.
- A shield's Raise Shield and a buckler's Parry are sent as a gem in the item, with the level above and that level's support sockets
  (`Poe2GrantedSkillItems.OfShield`, 1.0.1; `Game_POE2_GRANTED_SKILL_ITEMS=0` leaves them out). The client's skill panel makes its rows of such gems alone
  (`0x140bfae10`). That they have sockets is inferred: Shattering Parry supports no skill an uncut gem makes. Not yet: a blade that parries, a spear's
  throw. `SupportShieldsPoe2Tests`. A craft keeps the supports in a base's own skill (`Poe2ModSkills.Nest`).
- `OwnSkillGems(item, type)` lists the gems an item has by itself, with their levels, for whoever nests them.
- Chaos Bolt (Withered, Torture and Critical Wand) inflicts Withered with each hit: 1 stack at levels 1 to 9, 2 from 10, 3 from 19, for 4 seconds.
- With `Game_POE2_GRANTED_SKILL_ITEMS` enabled (the default), the item carries its own skill gem and support sockets.
  An off-hand sceptre uses the item level for its base skill and open sockets even when a saved support is present.
  The wearer's requirements and added levels still apply to the skill in use. The saved supports stay on their item.
- The three amulets with a skill of their own (Lament, Portent, Absent Amulet) have no server code for it.
- No fixed level of a single unique is known. The notes of 0.5.4 say of uniques what the client does for every item: the lowest level
  one meets the requirements of, up to the item's.

**Mana Drain, Feast of Flesh, Crushing Earth** (`InstanceSessionPoe2.BaseSkills.cs`; Attuned Wand, Ravenous Staff, Druidic Staff):

- Mana Drain: a contact leeches mana_drain_base_mana_leech_amount at 70% less rate and Hinders. No damage.
- Feast of Flesh: up to 5 corpses near the player, each its life and mana over 3 seconds. The nearest first, and a new use replaces the
  buff (both ours).
- Crushing Earth: held for up to 4 stages, let go to throw a boulder that strikes only where it lands. A stage comes with each contact of the
  channel's clips (0x141da7a50), and brings 80% more damage, 15% more area and 20% more stun buildup. After the last stage the
  channel ends itself. Inferred: the end clip takes one use time. Ours: the boulder's time in the air is that of the straight way.

**Sigil of Power, Wither, Unleash** (`InstanceSessionPoe2.WeaponSpells.cs`, `InstanceSessionPoe2.Unleash.cs`; Chiming Staff, Primordial Wand,
Roaring Staff). Values are the granted level's in gems.json.

- Sigil of Power: one object with the state `stage`, 1 to 4. A new one has one stage (inferred: the first look is its bare one). A stage
  comes with each 50% of maximum mana spent on skills while the player stands in it; what is left over counts for the next (ours). While
  he stands in it his spells deal the level's share more per stage, and `circle_of_power_buff` shows the count. A minion that casts gets
  it too (its share is ours).
- Wither: a channel; each time its cast time is over everything in the area gets one Withered (one per cast time is inferred). The area
  goes to the aim at `wither_channeled_move_targeting_area_X_units_per_second`, cells a second (0x141dc3ac0).
- The 1.0.1 Gateway can ready the Roaring Staff on the server when its native action is blocked. It sends
  a notice and keeps the action disabled on the client. Set `Game_POE2_STAFF_EMPOWER=0` to disable this fallback.
- Unleash: the next Unleashable spell repeats by `staff_unleash_number_of_seals_for_next_skill`, at full damage (0x141eb1200, 0x141d83036);
  the 50% less belongs to the support alone. Not for a channel, a skill of the type Cooldown, a triggered, brand, Vaal, reserving or ongoing
  one (0x141eb1240, 0x141c2afb0): those leave it waiting. It waits `base_osm_duration` from the end of its own action. Its cooldown begins
  with that spell, longer by the level's share of the spell's cast time (0x1415f9820), or when the wait is over. No second use while it
  waits (ours). Refused until the lab has cast it (`Game_POE2_UNTRIED=UnleashPlayer`), from the staff too.
- All three end when the weapon that grants them is taken off (ours). Not seen live yet.

**Pinnacle of Power** (Adonia's Ego): takes every Power Charge, refused without one; 15% more Elemental Damage for each, 12 seconds.

**Fragments of Divinity** (The Ordained): one every 4 seconds somewhere in the Presence, each for 10 seconds. Righteous Descent consumes
one near the player or its target: its second stat set, no cooldown used, 10% of life and mana over 2 seconds. "Near" is the skill's
own area radius (ours).

**Raise Husk** (Grasp of Undeath, `InstanceSessionPoe2.Husks.cs`): the wand's spells take the player's whole maximum life from the nearest minion,
which dies of it when it has less. The husk rises there (ours), loses 6% of its maximum life in its first second and half as much again in each
further one (raise_husk.csd), and leaves Poisoned Ground for 4 seconds that poisons as a hit with 10% of its maximum life as chaos damage
(read as the gas clouds: inferred). The ground's explosion has no damage in the data and is not played.

## Lineage supports

What 22 lineage supports do (build 27491293; the texts are the stats' own, the files `InstanceSessionPoe2.Lineage*.cs`). None of it has been seen
in the real client.

**What a hit or a use triggers.** The effects are the "triggered" ones of `gems.json`, at the supported gem's level, with its supports.

| Support | What it does | Inferred |
|---|---|---|
| Eonyr's Thunder | Voltaic Fulmination on corpses at the landing of a slam | corpses are looked for before the slam's own hit |
| Xibaqua's Rending | Fiery Reclamation | |
| Sevira's Devotion | Blood Nova: 25 % of current life as its base damage, then its Blood Ground | the life is the player's |
| Darktongue's Reproach | Bone Spire on hitting a Pinned enemy, which consumes the pin (GemEffects SupportText); no pin of its own | |
| Greatwolf's Bane | Bloodmoon Beams on the next attacks after an endurance charge of the supported skill (Boneshatter, Perfected Endurance and Magma Barrier name the skill with the charge they give) | |
| Solerai's Spite | the Sun takes the ignite and gives it to whom it meets | each enemy once; it goes to the nearest without it; nothing is consumed during the cooldown |
| Trickster's Shard | Fractured Mimics, which all cast when the limit is reached, at 50 % of the damage | they cast at once, each at the place its own spell was aimed at |
| Mórrigan's Insight | Nature's Exchange: Guard and cold thorns for the enemy's Freeze | |
| Lundara's Gale | Gale every 2.5 s of a storm, also by cooldown recovery (`0x142795720`) | the first one interval after the storm began |

**Curses** (`LineageCurses.cs`). Atziri's Allure: the player gets the curse once a use (`0x141d1e9c0`), and the curse takes no place of the limit
(`0x1427c3660`). Kalisa's Crescendo: Pacified enemies deal no damage. Hayoxi's Fulmination: six hits, 2 s / 6 apart (`0x141e504f0`). Doedre's
Undoing: a Witchtoad every 0.25 s, up to four an area with the limits' supports (`0x142760df0`); it bursts 0.265 s into its leap (its `.ao`).
Inferred: a curse that ends early ends the Pacification, and the 8 seconds begin there; an Annihilation's damage goes in equal parts to the types
of the curse gem, its first hit is at once; the toads' limit is of those that live, and they go with their ground.

**The way of a twister** (Gale's action is Twister's class, vtable `0x143a33f38`; both fly it; in build 27643583 it is `0x141fbd7a0`). `0x141fac9c0` makes the whole way when it sets off: legs of 0.6
to 1.2 s, each with 400 to 800 units/s² to one side and then the other, the first begun so that it ends on the line. It flies at its Projectiles
row's speed (`0x141d0b6e0`: 750 × 0.092 cells a second for Twister's art, which Gale has too, times projectile speed). No code of the client
names `twister_base_movement_speed`. The rolls are a TinyMT32 over sequence, clone index, object id, repeats and the byte at +0x3a0. Gale sends its
twisters 360 / n apart in a shuffled order (`0x141fac380`), one every 2.2 s / n (`0x141faaea0`). Ours: the clone index of each twister, so its
bends are of the client's kind and not the same ones.

**The rest.** Paquate's Pact: a life cost of maximum life by how often it was used Recently (`0x1427cf0e0`). Vruun's Aftermath: 3 more Attacks are Empowered for
each five Ice Crystals and Ice Fragments the cry breaks in its own radius (cut, all counted before the first explodes). Tawhoa's Tending: 20 % of a totem's maximum life as an explosion when it
dies (`0x141623820`); inferred: the end of its time and being replaced are deaths too. Cirel's Cultivation: up to five totems (`0x142826d00`);
inferred: a totem is not its own ally. Khatal's Rejuvenation, Sevira's Malice, Silas' Hunger, Morgana's Tempest and Ngamahu's Fire do what their
texts say; Ngamahu's Fire takes the charge with the use.

Toxic Residue (InstanceSessionPoe2.ToxicResidue.cs): a projectile that passes a gas cloud with it always poisons, as with `global_poison_on_hit`
(`0x1427d7b30`), and with 15 % more effect; the allies' projectiles too. The
cloud's own poison has none of it: the client's calculator of poison effect does not read the stat (`Game_POE2_RESIDUE_COATS_ONLY`, on). Inferred: the first coat stays. Scattered Fragments (`FragmentFlies`): its
own two distances in the place of the skill's, and a normal distribution of mean sqrt(0.5 x span^2) and deviation span / 3 (`0x141ed3bdf` to
`0x141ed3dca`); its two speed stats do nothing here, a fragment's flight takes no time. `SupportCloudsAndFragmentsPoe2Tests`.

Fragments on the client (`InstanceSessionPoe2.FragmentPlaces.cs`, `Game_POE2_FRAGMENTS_SHOWN`): the action of a Fragment skill (Escape Shot, Ice-Tipped
Arrows, Frozen Spite, Splintering Ice, Haemocrystals, Gouge, Dismember) is sent with the place they start at, and the client fires them itself.
Where each lands and how much longer than the skill's its fuse is (0 to 177 ms) come from the action's sequence, the fragment's number and the
player's id (`0x141ed3a60`), so the server's lie at the same places. Before, they struck unseen. Inferred: the way the player faces, from which
the circle is counted. Not so with Scattered Fragments. Not seen in the client yet. `SupportLineageFieldsPoe2Tests`.

Twisted Pact is not sent as a triggered action: it is `AddBuffToTarget`, as Corrupted Cry, which draws nothing of its own. Pacified says "You
cannot deal damage" (BuffDefinitions `pacify`, KeywordPopups Pacification) and nothing of damage over time that is already on its target, so
that goes on (inferred).

Open, for want of the skill on this branch: Vruun's Aftermath and Frost Wall's crystals (`_iceWall`, a list of its own and not `_standing`);
Lundara's Gale with Mana Tempest (`_tempest`), which the support's type Storm allows. Morgana's third stat lets Mana Tempest be aimed
(`0x1427cb530`: a storm skill with `self_targeted_storm_skills_target_a_location_instead`); inferred: it stands there at once. Batwing Brume and Stormhunt have no action on the server
at all.

**Supports nobody can get** (build 27491293). Of the 730 support rows a player can get 583: 486 that an uncut gem becomes (`SkillGems` column
`_32` is set on exactly these), 90 lineage ones on the currency exchange, 7 of the Expedition's recipes. 22 more have DNT in their name. For the
other 125 no table of the client that refers to items (156 read, quest rewards, chests and recipes among them) names a way to get one; what the
server alone drops is not in the client. By what speaks against them:

- 7 have DNT in their own support text: Atziri's Call, Dreamer's Knell, Styrn's Anthem (lineage), Enervation, Fusillade, Nadir, Greatwood II.
- 41 are in a public list of what 1.0 took away (web: rankedboost.com/path-of-exile-2/patch-1-0-gem-changes; not an official page, and wrong or
  unclear for four others: Alignment I and II can be cut, Brutus' Brain and Catha's Brilliance are on the exchange).
- 3 are older rows of Elemental Penetration, whose fourth row can be cut. Chance to Freeze has no support text.
- 72 have only the missing source against them: not obtainable is inferred.
- Frantic Rapid Attacks is not settled: the same page and poe2db.tw name it as the new name of Rapid Attacks III, neither says how to get it.

## Meta gems: energy and triggered spells

**Cast on Minion Death** (`GainMinionDeathEnergy`): the energy of a dead Persistent Minion is its LifeMultiplier in MonsterVarieties over 2
(`cast_on_minion_death_gain_1_energy_per_X_minion_relative_defensiveness_%`; a Skeletal Warrior 88 gives 44, a Sniper 55 gives 27.5), raised by
`energy_generated_+%`. The client writes the stat `monster_base_relative_defensiveness` from that column (`0x1421f584b`) and reads it in the life
formula (`0x14282ac62`). The spells go off where the minion fell. Very underlevelled minions give less energy.
The server compares the summoning skill level to the regular gem tier for the area, allows two tiers of grace and
scales the gain linearly below that cutoff. This curve is local. Level 20 or higher and unknown levels keep full gain.

`InstanceSessionPoe2.TriggerGems.cs` plays Cast on Critical, Cast on Elemental Ailment and the Elemental, Barrier and Reaper's
Invocations (`TriggerGemsPoe2Tests`). The rules, from the client's texts (KeywordPopups Energy, Trigger, Invocation;
skill_stat_descriptions.csd) and the data (`gems.json`: the meta effect's stats, and under `meta` those its support effect,
`SupportMeta...` or `Support...Invocation`, gives the socketed skills):

- each meta gem has its own energy, in hundredths, more by the level's `energy_generated_+%`. Gains per Power of the enemy: a
  critical hit 1 and an ignite 1, times the share of the enemy's ailment threshold that the hit or the ignite deals, at most all of it (the limit is from the 1.0.0 patch notes on the web; the client's text names none); a shock 1; a
  freeze 10; a melee kill 30 (Reaper's). Barrier Invocation: 1 per 10 energy shield lost to an enemy's hit. The direct effects of
  a triggered skill give none. The skill that did it can give less (`active_skill_energy_generated_+%_final` of its data): Incinerate, Soul
  Extraction and Flame Breath 98 %, Flame Wall and Solar Orb 50 %;
- a socketed spell asks for one energy per 10 ms of its cast time (`generic_ongoing_trigger_1_maximum_energy_per_Xms_total_cast_time`).
  What is added to the total cast time (`total_cast_time_+_ms`) counts double, here and for the energy a cast gives (KeywordPopups Energy);
- a Cast on ... gem has the sum of its spells as its maximum; there it triggers all of them and loses all energy. An Invocation
  holds 500, is switched by the panel and used by hand: each spell goes off as often as the energy pays for it;
- a triggered skill occurs at once, without a cast time, at the cause of the trigger (an Invocation's where it is aimed), and is not
  a use. Channelled skills cannot be triggered. Cast on Critical's spells deal 20 % less (`trigger_meta_gem_damage_+%_final`);
- Energy Capacitor raises an Invocation's maximum (`skill_maximum_energy_+%`, `0x142816800`); Energy Retention gives half of a triggered
  spell's energy back by chance, Boundless Energy raises what is gained;
- a triggered spell pays its mana and its cooldown; without the mana it does not go off. Inferred: Cast on Block's support effect
  has the flag `no_cost`, these five have none.

Ours, not derived: the spells of an Invocation take turns while the energy lasts; energy that a spell could not use (no mana, on
cooldown) is spent all the same; a gem keeps its energy while it is off. Not played: the energy on the buff's icon (`..._count` buffs, what they carry is not decoded). Cast on
Critical gathers from the critical hits of spells as from an attack's (its text names no kind of skill; that the amount is the same
is inferred). The Power is the rarity's, as for the charges.

**Fluke** in a meta gem rolls each triggered spell's damage between its two values and gives back a rolled share of its mana (whole percents,
all alike likely: inferred).

The client is told of a triggered spell by S→C `0x1f9` with the socketed skill's id, whose record it has (`SocketedSkillsTick`), as
for Gale Force. That it draws a socketed spell by it has not been seen in the real client.

Not done, with what is missing: Cast on Dodge (2 energy per metre rolled; at what its spells go without a cause is not known), Cast
on Minion Death (50 by the minion's Power, which is not in the known data), the item skill Curse on Block.

## Caster and minion regression checks

* `CasterGearDotsPoe2Tests` checks that effects explicitly scaling damage over time with spell damage inherit their matching multipliers once. `MinionGearTypesPoe2Tests` checks the damage types granted to allies before mitigation.
* `SparkRedirectPoe2Tests` and `ManaTempestInteractionsPoe2Tests` cover the remaining lifetime, turn schedule, split target and mana exhaustion. Each release uses its own remaining repeat count. A child inherits the random generator state at contact as a local approximation until the client seed is known. It can continue past a wall that would have stopped the parent. `FrostboltLinksPoe2Tests` covers the active flight window and cancellation of scheduled effects after consumption.
* A nearby idle permanent follower separated by a wall tries a detour before the existing delayed return. An occupied landing or a temporary summon cannot use this recovery. See `MinionPlacesPoe2Tests`.
* `SpectreSkillsPoe2Tests` checks recorded leap impacts, ground effects, cooldown and obstacles. Bone Cultist Necromancers use the skeleton recovery queue and recheck the reserved corpse at contact. Spectres with recorded detonation actions consume eligible corpses. Harvest spider laceration uses separate timed geometry for each swing. On 1.0.1, the recorded beam, jade rain and root cascade triggers place hits in waves. The parent action has no additional radial hit. Missing actor clips are never inferred from another monster. Areas without a recorded base radius retain server defaults.
