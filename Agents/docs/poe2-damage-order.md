# PoE2 1.0: the order of a hit's damage

The arithmetic all damage sources share: what adds, what multiplies, and in which order. Formulas and addresses of the single
calculators are in [poe2-offence-calc.md](poe2-offence-calc.md); the hand-worked tests are
`tests/GameServer.Core.Tests/DamageOrderPoe2Tests.cs`.

How sure each rule is:

- **client**: the client's own calculator (build 27491293), read or run under the emulator (`scripts/re/poe2/client_calc.py`).
- **data**: the game's tables or its own texts.
- **PoB**: only Path of Building says so (0.28.1); the client does not contain it, because the server decides it.
- **inferred**: follows from the texts, nobody computes it where we can look.

## The four words

| Text | Stat name | What it does |
| --- | --- | --- |
| adds 11 to 15 | `attack_minimum_added_...` | added to the base, before everything below |
| gain 20% of damage as extra fire | `..._damage_%_to_gain_as_fire` | a second portion of the base, of the new type; the first stays |
| 30% increased / reduced | `..._+%` | all that apply go into ONE sum; the hit is multiplied once by (1 + sum) |
| 30% more / less | `..._+%_final` | each multiplies on its own |

20 % + 30 % increased is x 1.5. 20 % more and 30 % more is x 1.2 x 1.3 = x 1.56. It does not matter where an increase comes from:
passive, item, gem, support, buff and quest increases land in the same sum (client).

## The order

1. **Weapon** (client): (base + the weapon's own added damage) x (1 + the weapon's own increased physical), quality as its own factor
   on the physical part. The weapon's own elemental damage gets neither. The result is what the item shows. A mod on the weapon that
   says "increased Physical Damage" ends here and is not in the sum of step 5.
2. **Added damage** (client): "adds X to Y ... to Attacks" of rings, gloves, quiver and tree is added per type.
   A spell adds "to Spells" to the gem's own damage. Only `..._added_damage_+%_final` stats scale this part apart.
3. **The skill's conversion, then everybody else's** (client): first the active skill's own ("converts 80 % of physical to
   lightning"), then that of supports, items and passives on what the first stage left and made. More than 100 % of one stage from
   one type is scaled down to 100 %.
4. **Gain as extra** (client, run): everybody's percentages for the same pair of types add up, items, passives, supports and buffs
   together (`non_skill_...`). They are taken from the damage as it is after the SKILL's conversion, beside the conversion of
   items and supports and not after it. What is gained gives no further gain, except that the active skill's own gain
   (`active_skill_...`, rare) belongs to the skill's stage: the others' gain is taken from it too.
   Example: 1000 physical, an item converts all of it to cold. "Gain 20 % of physical as fire" still gives 200 fire; "gain 20 % of
   cold as fire" gives none. If the skill itself converts to cold, it is the other way round. Path of Building takes the gain
   after both conversions; the client decides.
   A gain that depends on the use or on the monster goes into the same place: a warcry's "Empowered Attacks Gain" (fire: the client's
   own `..._to_gain_as_fire_with_empowered_attacks`, which asks `is_empowered_attack`; chaos: inferred), and the 20 % lightning of
   "Hits against targets with attached Rods" (data: Electrocuting Arrow's rod, for every attack on that monster; spells: open, the
   client's text says "Hits", its buff is named `..._with_attacks`).
5. **Increased and reduced** (client): one sum for each type the damage has NOW. Fire that came from physical takes fire, elemental,
   attack, projectile ... increases, and no physical ones.
6. **More and less** (client): each factor multiplies. The attack gem's percentage ("351 % attack damage") is one of these
   factors, so it scales added damage exactly like the weapon's
   (`active_skill_attack_damage_+permyriad_final_from_gem`, 0x1421cb7a4).
7. **Rounding** (client): minimum and maximum of each type are rounded here, half away from zero. Then the roll, one for each type.
8. **Critical hit** (client for chance and bonus, PoB for the place): the rolled hit x (1 + critical damage bonus). Chance =
   (base + added base chance) x (1 + sum of increases) x mores. Bonus = (100 % + the weapon's own) x (1 + sum of increases) x mores.
9. **The enemy** (PoB, texts from data): per type x (1 - resistance), x (1 + ONE sum of "increased damage taken"), x each "more
   damage taken". Penetration is taken off the capped resistance and does not bring it below 0. The resistance itself: "A monster's
   resistance" below. Physical damage meets
   armour: A / (A + 10 x damage) (client), a spell's hit as well as an attack's (`PhysicalHitTaken`).
   Armour broken below 0 adds to the hit by the same formula, A / (|A| + 10 x damage) (client).
   Shock, intimidate, fully broken armour and "electrocuted enemies take increased damage" are all "increased": one sum
   (`MonsterDamageTaken`). So are Withered (`degen_effect_+%`, damage over time only) and an open wound (`AlsoTaken`): Withered 50 % and
   a shock of 20 % are 1.7, not 1.8 (client: `0x142772a60`, `0x1427765c0`). How strong a shock is, is one sum too: the skill's, the player's and the supports' (client).

What a hit is, a projectile's, an area's or a melee attack's, goes by its stat set and not by the gem's tags (client): Lightning
Arrow has the tag Area, but its hits take projectile increases and no area ones. A further stat set has the main set's flags too
(PoB; there 8 of 99 sets where it matters have only their own, among them Falling Thunder's projectile and Soulrend's damage over
time).

The conditions and the inputs they guard are the client's: `scripts/re/poe2/offence_conditions.py` runs each calculator with one input
after the other and finds the states that let it count (`Poe2OffenceConditions100`, 1104 rules, each checked by a vector). The
server sets the states it knows in `AddOffenceStates`; a rule whose state it does not know stays off. Inputs that count while
something is NOT so ("have not dealt a Critical Hit Recently") stop counting while that state is set (`Unless`), and those for a full
number of charges ask that two values are equal (`WhileEqual`). Whether the server sets a state is a second question: one that it
does not know (`is_at_maximum_rage`) leaves the input counting.

A condition ("with bows", "while on low life", "projectile", "for each frenzy charge") decides whether an increase is in the sum of
step 5. It does not get a factor of its own.

## Ailments and damage over time on a monster

| What | Which damage of the hit | Source |
|---|---|---|
| Bleeding 30 %, poison 20 % a second | before the monster's defences ("Pre-mitigation") | client text, KeywordPopups Bleeding, Poison |
| Ignite 20 % a second | "the final damage dealt by the Hit, but not any modifiers on the target" | client text, KeywordPopups Ignite |
| Flammability, chill | before the defences | by Path of Building; the client's texts say only "dealt" |
| Build-up of freeze and electrocution, chance to shock | after the defences | by Path of Building; the same |

Each second then meets the resistance of its own type, a shock and what else makes the monster take more; armour, broken armour and
penetration count for hits only (the same texts). A hit of 100 that armour halves deals 50 and bleeds for 30 a second. Any other damage
over time (Essence Drain, caustic ground, Tornado Shot) goes the same way. A skill's own "more" of all damaging ailments
(`virtual_damaging_ailment_effect_+%_final`, `0x142786760`; Shattering Spite's -50 %) is a factor of ignite, bleeding and poison
beside its own of each (`OwnDamagingMore`). Code: `ApplyHitAilments`, `MonsterDotTaken`. Ailments on the
**player** go the same way (`AilmentsOnPlayer`). For chill, freeze, Flammability and shock that is inferred: the client defines each
ailment once for players and non-players, with other durations only. A shock on the player comes after armour and resistance ("The
target's modifiers to Damage taken apply after their mitigation", KeywordPopups Premitigation): it is not in the base of a bleeding,
poison or ignite, and it raises what each second of them deals while it lasts. Damaging ground does not take the shock yet.

Of several ignites, bleedings or shocks on one target only the strongest counts: "Debuffs of the same type do not stack — only the copy
with the strongest effect applies" (KeywordPopups Debuff). Each copy keeps its own strength and its own end, so a weak one that lasts
longer neither makes a strong one last longer nor is lost: it counts once the strong one has ended. That its time runs on meanwhile is
inferred from "copy" (and from the aggravated bleedings and ignites, which the texts call independent). "Targets can be affected by two
of your Shocks at the same time" adds the two strongest up (inferred). A damage over time counts from the moment it was put on, a
stronger rate from its own moment, and one that has ended is paid to its end and gives its rate to none. On the player each monster has
one poison, its strongest, and its `number_of_additional_poison_stacks` more: read from "Targets can be affected by {0:+d} of your Poisons
at the same time" (no monster of the data has that stat). The buff shows what counts: the strongest shock's value, the number of poisons
that deal damage. The other damage over time (Contagion, Essence Drain, grounds) still keeps the stronger rate and the later end (ours).
Code: `InstanceSessionPoe2.Shocks.cs`, `SpellAddDot`, `LayDot`. Tests: `HitReviewPoe2Tests`.

"Critical Hits ignore ..." goes by the attack's own outcome, whichever roll made it critical; what brings a roll of its own (a flask's
burst, a reflection) is no critical hit because the one before it was. An attack's hit is melee by its skill (`IsMelee`): a grenade's or a
rain of arrows' is not, a slam's later fall is. So is every area of an attack that the client's `attack_is_melee` (0x142707ab0, `Poe2SkillFlags`) counts, for Rage on
Melee Hit and the stun of melee hits (`Game_POE2_AREA_MELEE`; test `DevourPoe2Tests`).

What removes or consumes an ignite does the same to the target's Flammability, and who is immune to ignite gets none: the official patch
notes of 0.3.0 (web; no later change found, the client's texts do not say it). Code: `EndFlammability`.

Flammability stays on a monster or minion for 8 s and on a player for 4 (GameConstants rows 105 and 106): by the constant's name and its three
neighbours (bleeding 5, chill 2 and shock 4 s on a player), not read by the client; the help text says 8 seconds "by default".
A chill on the player does not stop at the 50 % of a chill on a monster: recorded 35, 47 and 75 % for 18 of 51, 48 of 101 and 76 of 101
(cold damage of the ailment threshold), cut to whole numbers (official server, 28 Dec, 1.0.1; `Game_POE2_CHILL_BEYOND_50`). All slows
together stop at 75 % (client).

## A monster's resistance

One sum, then the cap (client `0x14271f680`, `0x14271f8f0`, run in the emulator): what its type has + its modifiers and auras + every
curse on it (each after the curse's share on that rarity), less one element's exposure **and** Elemental Exposure, at least -200, at most 75 + its own
maximum (never over 90). So a lowering eats what lies above the cap first: 100 % with a maximum of 85, curses of -29 and exposures of 21 is
50 %. Two different curses add up, two exposures of the same kind do not (the stronger stays: ours). Code: `MonsterResistance`.

**What its type has** (`data/poe2/monster-resistances.json`, `Poe2MonsterResistances`): MonsterVarieties -> MonsterTypes -> MonsterResistances, 1340
of 3465 varieties. Each element has four pairs of lists, values and levels. Inferred: PoB's names and the table's shape; the client only
loads it (`0x142990da0`) and registers its row names (`0x14293fc40`; no reader of the values found), and its stat builder for monsters (`0x1421f4d20`) passes over it.

- The pairs are the rarities normal, magic, rare, unique, by the rarity the monster was rolled to. "Major" is 75 / 60 / 50 % for the first
  three, and only the unique's changes with the level: 30, 30, 50, 90 at 0, 45, 64, 76. "Minor": 30 for the first three, 15 to 45. There is no
  column for a difficulty.
- Between two levels the value goes in a straight line: in steps the entry at 45, the same as at 0, would say nothing.
- Allies have it too: minions (the same in every column) and spectres the normal one, companions the rare one (by Path of Building).

`Game_POE2_MONSTER_BASE_RESISTANCES=0` leaves it out. Two public readers of the same files came to the same columns (metabot.gg's page of The
Aberration; the pob2-tools project, which gives only tamed beasts and bound undead the rare column): that is no measurement of the official game.

**What the client shows.** The icons under a monster's life bar go by its stats `fire_`, `cold_`, `lightning_` and `chaos_damage_resistance_%` (client
`0x140478aa0`): from 40 % the strong icon, above 0 the plain one, below 0 the weak one, none at 0. The server sends the four after the
object and whenever a curse, an exposure or an aura changes them (`ShowResistances`; `Game_POE2_MONSTER_RESISTANCE_ICONS=0` leaves it out): the
capped value, as that stat is, without penetration. The armour and evasion icons go by
`0xec` and `0x115` against the default of the monster's level: above it plain, more than twice it strong, 0 or less weak. Those two need nothing
from the server: in the lab's film on prep-11 the client drew them itself, and drew no icon for resistances that the table gives the filmed
monsters, so these it does not work out. The resistance icons have not been seen in the real client yet.

## A monster's armour and evasion

The client works both out from the monster's type (`0x14282b440`, `0x14282b0f0`; GameConstants MonsterArmour... and MonsterEvasion...):

- armour = (2 + 1.75 x level) x (1 + 3 x percent) x 1.045^level, evasion = (18 + 6 x level) x (1 + 2 x percent) x 1.0075^level, each step cut to
  whole points. `percent` is MonsterTypes Armour or Evasion ("armourRatio", "evasionRatio" in the monster-varieties files) plus the
  modifiers' `monster_additional_strength_ratio_%_for_armour` and `..._dexterity_ratio_%_for_evasion` ("extra armour", "extra evasion": 100).
- The factors 3 and 2 rest on that code and those constants, and the client's own icons fit them. Normal monsters at area level 65 in the real
  client: a Dread Servant (armour 35) has the strong, golden armour icon, a Viper Legionnaire with claws (armour 33, evasion 66) the plain,
  silver one and a golden evasion icon. Strong starts above twice the default, so the armour factor lies between 2.86 and 3.04; the
  evasion icon says only that its factor is over 1.5.
- Everything that asks for a monster's armour uses it (`MonsterArmour`): physical hits, Armour Break and when it is full, curses on armour.
  Allies of such a type have it as well.
- A monster's modifiers of its armour beyond that (a buff's, `monster_armour_+%_final_from_rarity`: on no modifier of the 1.0 table) are not read.

`Game_POE2_MONSTER_TYPE_ARMOUR=0` gives every monster DefaultMonsterStats' armour, as before. A hit of 1143 at level 79 leaves 818 with the
default, 652 on the boar, 442 on Gozen.

## A monster's energy shield

MonsterTypes EnergyShieldFromLife is above 0 on 412 of 1923 types (56, 153 and 120 of the varieties in the three files, "energyShieldRatio":
Lightning Wraith 35, Gemling Mage 66, Isabel 50 percent). Code: `Poe2Monsters.MonsterEnergyShield`, `InstanceSessionPoe2.MonsterShield.cs`.

- **Amount** (client `0x14282aa00`, `0x14282ad80`; GameConstants MonsterIntRatioCovertLifeToEnergyShield 100): pool = level's life x
  LifeMultiplier / 100, shield = the smaller of pool - 1 and pool x percent / 100, each cut to whole points; life = pool - shield. So a normal
  monster's total stays.
- **Rarity** (client `0x142648ee0`, `0x14264b400`; Mods MonsterMagic2, MonsterRare2, MonsterUnique2): life +148, +700, +2800 %, the shield only
  +21, +100, +400 %, rounded once, half up. So a rare or unique one of these types has less in all than its life alone would be.
- **Modifiers**: "of Buffering" (25) and the aura "Allies have Energy Shield" (30) give that percentage of the maximum life as shield on top,
  the life stays (client `0x142820910`, `base_maximum_life_%_to_gain_as_total_energy_shield`). An aura's shield is not there at once: it recharges
  from the moment the aura comes, and goes with it. Its bearer has the value twice, from the modifier and from its aura, as with the other
  auras (inferred).
- **Damage** (texts EnergyShield, Bleeding, Poison): the shield first; chaos takes twice as much of it; bleeding and poison go past it. In a
  hit of several types the chaos goes first (by Path of Building).
- **By its life alone**: low life, full life, culling, a boss's phases, Corrupted Blood and Blood Loss. A kill (cull, Lightning Warp)
  goes past the shield. A boss that takes no damage now loses no shield.
- **Leech** and what else counts the damage of a hit has the shield's part in it (text Leech: "the damage of the Hit").
- **Recharge**: 12.5 % of the maximum a second (`Monster.ot`: 750 % a minute), 4 seconds after the last loss of shield. The delay is one
  calculation for every object with stats (client `0x1427988c0`, virtual_total_energy_shield_recharge_delay_ms: the constant
  BaseShieldRegenCooldownTimeMs unless an override stat is set; it asks nowhere what kind of object it is), and the text ESRecharge names no
  exception. No monster of the 1.0 tables has a stat that changes it. Still inferred: that the official server starts a monster's by it.
- **Client**: maximum_energy_shield in its Stats, the third pool of its Life component, then pool 2 of the life update. The bar has not been
  seen on a monster yet.
- **The player's stun**: a hit the player's shield takes whole can stun too (texts Stun and LightStun: "Any Hit"; the client's
  `0x142778880` keeps a stun off for a shield only with a stat of its own). Inferred: at the whole chance; Path of Building halves it.
- **Open**: the stun of a hit that only meets the shield of a monster (it stuns as any other); `cannot_recharge_energy_shield` and the like of a
  variety's own modifiers (the Delirium demons, the Chimera of the Ultimatum) are not read, as no variety's own modifiers are.

`Game_POE2_MONSTER_ENERGY_SHIELD=0` gives the whole pool as life, as before.

A normal Lightning Wraith of level 9 (58 x 160 % = 92; shield 32, life 60), the cases of `MonsterShieldPoe2Tests`:

| What happens | Shield | Life |
|---|---|---|
| hit of 50 lightning, unresisted | 0 | 42 |
| hit of 50 chaos (16 of it take the 32) | 0 | 26 |
| poison for 50 in all | 32 | 10 |
| hit of 20 cold, then 5 s without damage (4 s wait, 1 s of 4) | 16 | 60 |
| rare, untouched: 60 x 8 and 32 x 2, 544 in all (life alone: 736) | 64 | 480 |
| unique, untouched: 60 x 29 and 32 x 5, 1900 in all (life alone: 2668) | 160 | 1740 |

Before and after (life alone -> life + shield):

| Monster | Level | Before | After | In all |
|---|---|---|---|---|
| Lightning Wraith, normal (35 %) | 8 | 80 | 52 + 28 | same |
| Lightning Wraith, rare | 8 | 640 | 416 + 56 | -26 % |
| Frost Wraith, rare (35 %) | 7 | 576 | 376 + 50 | -26 % |
| Gemling Mage, rare (66 %) | 79 | 447336 | 152096 + 73810 | -49 % |
| Beira of the Rotten Pack (20 %) | 2 | 551 | 464 + 15 | -13 % |
| The King in the Mists (10 %) | 11 | 3944 | 3567 + 65 | -8 % |
| Iktab, the Deathlord (25 %) | 22 | 17690 | 13282 + 760 | -21 % |
| Ketzuli, High Priest of the Sun (15 %) | 42 | 122090 | 103791 + 3155 | -12 % |
| Doryani, Royal Thaumaturge (10 %) | 45 | 192183 | 172985 + 3310 | -8 % |
| Isabel (50 %) | 65 | 380190 | 190095 + 32775 | -41 % |
| Nero, Pontifex of Utopia (25 %) | 59 | 427895 | 320943 + 18440 | -21 % |
| Acheron, Priest of the Damned (25 %) | 65 | 617787 | 463362 + 26625 | -21 % |

## A hit on the player, in order

| Step | Rule | Proven by |
|---|---|---|
| evaded, else blocked | the hit deals nothing: hit chance by accuracy against evasion; the shield's block, raised, at most 50 % and additions, never over 90 | client `0x1426fe260`; `0x14263b4f0`, `0x14263ca90` |
| a monster's block | its type's own modifiers (`monster_base_block_%`, `base_block_%_damage_taken`, `additional_maximum_block_%`), cap 50 % and additions: a shield skeleton 20 %, a tenth passes, a Skeletal Knight 75 %, nothing passes; the stun builds up in full. A normal monster has no roll, so its values come from the table by its type | MonsterVarieties Mods; recorded on the official server, 28 Dec, 1.0.1 (64 of 313, 56 of 74); `Game_POE2_MONSTER_BLOCK` |
| taken as another type | a share of the damage before mitigation, at most 100 % | client (the two physical to chaos stats add up: `0x1427baf70`); the place: PoB |
| armour | A / (A + 10 x the physical part) | client `0x1426fe100` |
| resistance | the sum, at least -200, at most 75 + the maximum's additions, never over 90 | client `0x14271f8f0` |
| penetration | off the capped resistance, not below 0 | PoB |
| damage taken | x (1 + ONE sum of increased and reduced, the shock in it), x each "less" | client `0x142773e60`: 10 % reduced and a shock of 20 % are 1.10 |
| deflection | x (1 - the share deflected) | client `0x1427f8520` (the share) |
| energy shield | first; chaos costs it twice | text (KeywordPopups) |
| mana before life | a share of what the shield left | client `0x142780800` (the share); the place: PoB |

A monster's penetration is read from its modifiers, its auras and the map's (`MonsterPenetration`). By hand: `DefenceOrderPoe2Tests`.

## When the player is hit: which pool pays

Energy shield first, then life. Damage that would bring life below 1 stops there: life stays at 1 and **Runic Ward** pays the
rest (KeywordPopups row 704). With too little ward the player dies. Life lost without damage, such as a cost, does not touch it.
Ward comes back all the time, also while the player is hit: 5 % of its maximum a second (GameConstants row 127), × (1 + the
increases) (client `0x142657f80`). Its maximum (client `0x14264c310`) is what the armour pieces and mods give, plus shares of base
life and of the body armour's defences, × (1 + the increases). A piece's own ward follows energy shield's formula, quality included
(`0x142b5b5f0`). Low is 35 % or less (row 782). Code: `InstanceSessionPoe2.Ward.cs`; not seen in the real client yet.

**As a cost.** Seventeen gems cost ward (`gems.json` "ward"), and supports add it: Runic Infusion 20 % of the maximum, Runic
Extraction and Scouring Flame a share of the mana cost. The client's order (`0x1427d0b80`, `0x1427d38d0`, run in the emulator):
(base + added + share of the maximum, cut) × the supports' multiplier, cut; + the share of the life and mana cost, to the nearest;
+ the increases, cut; + the supports' cost final, cut; ÷ (1 + the efficiencies), to the nearest. The record carries it as `ward_cost`.
With too little ward the skill is refused. "Added damage equal to a share of Ward Cost" counts it. A life or energy shield cost takes
the general cost increases and efficiency too (`0x1427d2200`, `0x1427d2d00`).

**Overflow and Guard.** With `ward_can_overcap` recovery goes on to 1.5 times the maximum (row 313). Guard from ward comes every four
seconds for two; that the first comes after four seconds is ours. Olroth's Resolve fills the ward instead of life and at its end
turns half of it into Guard; that its effect ends early with the *ward* full is ours. Uhtred's Chalice takes 5 % of the maximum life
a second while there is no ward; that it leaves the last point, as Berserk does, is ours.

**The skills that use ward up** (`InstanceSessionPoe2.WardSkills.cs`). What Refutation, Wardbound Minions and Hollow Shell spend is their cost
and all that is left at their contact (ours: that the cost counts, and the moment). *Hollow Shell* gives 45 % (level 20: 64 %) of it as Guard
to the minions in its radius for 6 seconds, each once in 6 seconds; not to the player ("You do not count as your own Ally", KeywordPopups
row 138). *Refutation* blocks every blockable hit for 4 seconds and leaves whom it blocks Parried for 2 (3.9) seconds; the stun threshold is
halved, and 5 % of it comes back for each 10 ward spent (whole tens, ours); no light stun, but heavy stun builds up, does not decay, and ends
the buff; its cooldown stands still meanwhile (the buff's own flags and stats, BuffDefinitions row 3188). *Wardbound Minions*: one caster, and
one more for each additional 11 (59) ward, gone after six spells or 15 seconds. *Eternal March* revives the waiting minions with the most life
first, a point of ward for 3 (20) of their life, up to 19 (853) points; one there is too little for is passed over (ours). It leaves the
action in progress alone. *Animus Exchange* turns up to 25 (800) life into 70 % as much ward, which can Overflow; one point of life stays.
*Skyfall* needs 50 (270) Glory, one for each point of ward spent on anything, and is refused without; it hits as Comet does and leaves
three Comet-Spawn for 20 seconds, six with a Verisium Infusion (their places are ours). None of them has been seen in the client.

"Attacks spend {0}% of your maximum Runic Ward if possible to gain that much added Physical damage" is paid at each use of an attack, the
default one too, and adds the same amount to both ends of its physical damage; with too little ward the attack goes without.

"Spell damage Penetrates {0}% of enemy Elemental Resistances while on Low Runic Ward" counts at 35 % of the maximum or less.

*Runic Reprieve* (`InstanceSessionPoe2.RunicReprieve.cs`, `RunicReprievePoe2Tests`) starts with a fifth of the maximum ward or more (0x141c73be0,
asked before the action and not again) and blocks from all sides while it is held. What is taken of a blocked hit is one sum (0x1427c8aa0):
`base_block_%_damage_taken`, to which the skill adds 25 (21) %, and `block_%_damage_taken_while_active_blocking` of an item. The ward loses as much as
the other pools did by such a hit (after all reductions: inferred, no client code reads the stat) and does not recover meanwhile. It costs 180 (780) ward
a minute while it is held (ChannelCost.cs) and ends when the ward runs dry. The buff `rune_ward_bubble` waits for the lab (`Game_POE2_UNTRIED`).

Not done: the costs of triggered skills. **Monsters with ward**
(they cannot be culled while they have any): the only source in the game data is a rune of the Expedition encounter
(`ExpeditionMonsterModRuneWard`; no MonsterVarieties and no WorldAreas row has one), and the server has no Expedition.

## One worked example

Bow 60 physical. Ring adds 20 physical and 10 fire. Gem: 200 %, converts 80 % of physical to lightning. Item: gain 10 % of damage as
extra fire; support: gain 20 % of damage as extra fire. Increases: 50 % projectile, 40 % elemental, 30 % physical. Support: 25 % more.
Critical hit with 150 % bonus. Enemy: 40 % lightning and fire resistance, 10 % lightning penetration, 20 % shock, no armour.

| Step | Physical | Lightning | Fire |
| --- | --- | --- | --- |
| weapon + added | 80 | 0 | 10 |
| 80 % of physical becomes lightning | 16 | 64 | 10 |
| gain 10 % + 20 % = 30 % of all, after the gem's conversion, as fire: 0.3 x (16 + 64 + 10) = 27 | 16 | 64 | 37 |
| increased: physical 1 + 0.5 + 0.3 = 1.8; elemental 1 + 0.5 + 0.4 = 1.9 | 28.8 | 121.6 | 70.3 |
| gem x 2, support x 1.25 | 72 | 304 | 175.75, rounded 176 |
| critical hit x 2.5 | 180 | 760 | 440 |
| resistance: lightning 40 - 10 = 30 %, fire 40 % | 180 | 532 | 264 |
| shock x 1.2 | 216 | 638.4 | 316.8 |

Total 1171.

Common mistakes, and what they give here:

- item gain and support gain multiplied (1.1 x 1.2 = 32 %) instead of added (30 %);
- the 50 % projectile increase as its own factor: 1.5 x 1.4 = 2.1 instead of 1.9;
- the gem's 200 % on the bow only: the ring's 30 damage would count half;
- the 30 % physical increase on damage that has become lightning.

## A monster's critical hit

- Base chance of an attack: the variety's `AttackCrit` (client data: 5 % for 3302 of 3465 varieties, others 5.5 to 15 %, 6 have none).
  Of any other skill: its own `SpellCritChance`, the same at every level; without one it never scores a critical hit (client data;
  that an attack ignores its `SpellCritChance` is inferred from the player's calculators). Both are in `monster-hit-types.json`,
  read through `Poe2HitTypes.CriticalChance`.
- Bonus: `base_critical_hit_damage_bonus = 30` of `Metadata/Monsters/Monster.ot`, which every variety but four friendly helpers
  extends and no other file changes. A critical hit deals 1.3 times the hit, before armour and resistances.
- Chance x (1 + one sum of the monster's own increases and the player's "Critical Hit Chance against you") (PoB for the one sum).
  "You take no extra damage from critical hits" sets the bonus to 0.
- The player's minions follow the same rule on monsters (`InstanceSessionPoe2.Allies.cs`): 5 % for their attacks, 11 % for
  the frost mage's bolt, 9 % for the storm mage's arc, 30 % more damage. "Minions have ..." and "Allies in your Presence have ..."
  add up. That "increased Critical Damage Bonus" multiplies the 30 is inferred from the text. Totems score none yet.
- In `InstanceSessionPoe2.MonsterCriticals.cs`; `Game_POE2_MONSTER_CRITICALS=0` turns it off. Without the regenerated
  `monster-hit-types.json` no monster scores one. Open: the bonus with a totem
  (`extra_damage_taken_from_crit_+%_while_totem_active`), auras and buffs that make monsters always crit, hits on the player's
  minions, and what the client shows for such a hit.

## A monster's combo: which strike deals what

A monster skill can have further stat sets with another share of the damage (`MeleeAtAnimationSpeedComboTEMP`: 80, 70, 60, 50 and 40 %).

- Which strike takes which set stands in the clip: a damage pattern of the `.ao`'s `Melee` section can carry
  `damage_statset_index` (client `0x141d540e0`: 0 the main set, n the n-th of `AdditionalStatSets`; none: the action's own index,
  which the base action sets to 0). `animation_clips.py` writes it as a pattern's `set`, and the shares as `strikeShares`.
- Every pattern of such a clip strikes for itself: the client sweeps each on its own and keeps a list of whom it struck per
  pattern (`0x141d58a70`, `0x141d54810`). Count Geonor's `combo_01` is four strikes of 80 %. That the real server deals each is
  inferred from this: the client only plays the hits.
- A pattern with `previous_patterns_to_exclude_from` ("excludes") leaves out whom that many patterns before it struck. It is
  the exception (4 of the 311 clips with several patterns that name sets), so the others do strike a target again. The client
  reads it where it notes a struck target (`0x141d55ddd`): the pattern's +0x88 is a list of earlier patterns, and a target in one of
  their lists is noted but not struck (how the file's number becomes that list is not read).
- Two sweeps that overlap in time (the arc and the thrust in the `combo_01` of Hands of the Forsaken) are no exception: each has its
  own list, so their order does not matter and the client strikes with both.
- What speaks for one hit a sweep, all from the game's data (the official server's hits themselves are still not seen):
  - The players' skills whose hits the game states have as many sweeps without that field. Shadow Extraction ("hitting targets
    around you twice"): 2, and 3 with two weapons (`display_hits_X_additional_times_while_dual_wielding` 1). Charged Slash from Ready
    Stance: 3, and 5 with two weapons (the same stat, 2). Tempest Flurry's third use ("strikes three times"): 3. Boneshatter with two
    weapons ("both weapons hit"): 2, with one 1. Two of Shadow Extraction's 24 clips have each sweep written twice.
  - A monster's share of a sweep falls with their number: 1 sweep 102 % on average (16 clips), 2 69 % (97), 3 65 % (26), 4 57 % (21),
    5 50 % (8), 6 40 % (4), 13 20 % (1). Together that is 138 to 260 %, so a full combo is more than one hit, but less than its number.
  - The client keeps the stat set of the sweep with whom it struck (`0x141d55ebe`), which only damage has a use for.
- Server (`Game_POE2_MONSTER_SWEEP_HITS`, on unless `0`; inferred, as the official server's hits have not been seen): `Poe2AnimationClips.StrikeShares` → `SweptSwing.Shares`, for the plain swing, a kit's melee and a boss's melee whose script
  sets neither `DamageMore`, `Hits` nor `HitPerContact`. Any other swing hits once, whole, as before.

Open, unchanged on the server:

- Clips timed by a "contact" event (Balbala's three attacks name the 60 % set in every pattern): what the contact itself deals was
  not read. So with clips of several patterns that name no set.
- A further set whose main set has a `BaseMultiplier` too, without `UseSetAttackMulti` (Yama's leap and cleave, the Cerberus, the
  Reaper boss, Viper's second combo; also Forge Hammer's recall and Perfect Draw). The client's builder (`0x1421cb160`) adds the
  set's own share to the main one's, and puts it in the main one's place only with that flag. Taken at its word that gives Yama's
  cleave 115 % and not 150 %, but Earthrend's readied slam and the Reaper's third strike less than nothing. Path of Building has
  the set's own share in every case. These are `null` in `strikeShares`.
- What a further set has besides its share (Viper's large strike poisons, Yama's cleave deals 60 % as chaos), and the strikes of the
  player's own minions.

## What a monster's modifiers do

The modifiers of magic and rare monsters (`data/poe2/monster-mods.json`) and the auras on them count in the monster's hits on the player as
stats of the hit, on top of its skill's and its variety's own (`InstanceSessionPoe2.MonsterHitModifiers.cs`, `HitKindOf`;
`Game_POE2_MONSTER_HIT_MODIFIERS=0` turns it off):

- Extra damage of a type: 40 % of the damage as extra fire is 40 fire beside the 100, so fire resistance takes from the 40 and armour not. It
  was 140 of the hit's own type before. At 75 % fire resistance the player takes 110 of the 140.
- "All Damage from Hits Contributes to Flammability and Ignite Magnitudes" (client `0x142706750`), to Chill Magnitude (`0x142706b30`) and to
  Shock Chance (`0x142707000`): the whole hit counts for the ailment, not only its own element. "Hits always Ignite" and "always Shock" need no
  roll. "Chills ... always reduce Action Speed by at least 10%": the highest of the values (`0x1427898a0`).
- "Hits always Poison" and "always inflict Bleeding": with the physical (and chaos) part, as any such hit.
- Increased Stun Buildup (`0x1427e1bd0`) in the stun chance, increased Accuracy Rating in the monster's accuracy.
- An aura's stats of these count too, but its extra damage of a type does not: that part of the amount is only the monster's own.
- "Projectiles gain Damage as they travel farther, dealing up to 60% increased Damage" joins the sum of its increases: none to 3.5 metres, all
  from 7. The text names no distance; these are the Deadeye's for the stat of the same form (inferred). Not a mortar's blast.

Its skills (`Game_POE2_MONSTER_SKILL_MODIFIERS=0` turns both off). The client works out none of a record's stats, so the monster's skill records carry the
finished ones (`Poe2SkillRecordStats.WithMonsterModifiers`) and the server uses the same numbers:

- 4 additional projectiles: in the client's count of the volley, 1 becomes 5; a skill with a fixed count keeps it.
- 100 % more Area of Effect (a more of the area, `0x1427372c0`): 1.41 times the radius of circles and of geometry skills.

The player's hits on it, with the first switch:

- "80% reduced Critical Damage Bonus" of hits on it multiplies the finished bonus: 250 % is 50 (by Path of Building; the client sums the target's
  stats apart, `0x142707fb0`, and joins them nowhere).
- 60 % less life and 40 % less mana leeched from it, of what its level's resistance leaves (how the two join is inferred).
- A rare is knocked back half as far (`knockback_distance_+%_final_from_rarity` -50).

Open: additional chains (2, and 50 % from terrain: the client draws the bounce, whose roll is not read), Impale on the player, life regeneration
("of the Hydra", from level 65, on its own branch), `physical_damage_+%` of the aura, which counts for the whole hit and not only its physical part, and
the modifiers that call for a daemon or a skill of their own.

## A monster's everyday attack

The attack `MonsterVarieties` names (the generic swing) is a skill as any other: its `BaseMultiplier`
(GrantedEffectStatSetsPerLevel) applies to the weapon's damage as (1 + BaseMultiplier / 10000), before the strike's share
(`MonsterKit.SwingMultiplier`; `Game_POE2_MONSTER_SWING_MULTIPLIER=0` turns it off). Most have none. By hand, of 100: the
Drowned Bearer (-9000) deals 10, It That Stalks (-6500) 35, the Burdened Wretch (+20000) 300, the Priest of the Chalice
(+6000) 160. A scripted boss's moves and a kit's own moves carry theirs already and are not multiplied again.

## For one item or passive

Put the stat under the client's own name into the player's stats (`CombatStatsLocked`), and the state it needs next to it, also under
the client's name. The calculators then place it. Do not multiply a hit by it yourself, unless its name ends in `_final` and no
calculator reads it.
