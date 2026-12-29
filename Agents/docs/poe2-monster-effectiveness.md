# Monster effectiveness in maps

What a waystone's monster effectiveness ("monster potency" in the stat names) does to the monsters of its map, and what the
server applies (ATLAS-02). Read from the tables and the Steam client of build 27491293 without running it. Nothing here has
been tried with a live client.

## From the waystone to the monster

1. **The mod.** Waystone mods are `Mods` rows of domain 6. Six families carry `map_monster_potency_+%_final_from_map` among
   their rewards, the same value at every tier of the family:

   | Family | Effectiveness |
   |---|---|
   | `MapMonsterDamageAsFire`, `MapPlayerEnfeeble` | 16 |
   | `MapSpreadBurningGround` | 15 |
   | `MapMonsterBleeding`, `MapMonsterStunBuildup`, `MapMonsterStunAilmentThreshold` | 13 |

   `map_stat_descriptions.csd` shows it as "Monsters have #% more Effectiveness". `map_monster_potency_+%` is the same with
   "increased"; no waystone affix has it.
2. **The keyword.** `KeywordPopups` `MonsterEffectiveness` says that each 2 % give a monster 2 % more Toughness, 1 % more
   experience and 1 % more items. `Toughness` says that 100 % halve the damage taken and 200 % leave a third of it. Neither
   mentions the monster's own damage.
3. **The arithmetic.** The client has a function for each of these stats. They work in single precision, and each result is a
   whole percent rounded half away from zero.

| Stat | Function | What it is, with nothing else on the monster |
|---|---|---|
| `virtual_combined_monster_potency_+%_including_final` | `0x142828440` | `E` = (100 + increased) × (100 + more) / 100 − 100, the factor not below 0; the product counts twice with `monster_double_potency` |
| `virtual_monster_difficulty_tankiness_+%` (Toughness) | `0x1428278f0` | `T` = (100 + the monster's own Toughness) × (100 + `E`) / 100 − 100, so `E` itself |
| `damage_taken_+%_final` | `0x14276fb00`, `0x142639ea0` | × 100 / (100 + `T`) above 0, × (100 − `T`) / 100 otherwise |
| `virtual_monster_dropped_item_quantity_+%` | `0x1427a8ed0` | × (200 + `E`) × 50 / 10000, after the increases |

`physical_`, `elemental_` and `chaos_damage_taken_+%_final` all read `damage_taken_+%_final`, and physical damage over time
reads the first of them, so Toughness holds for damage over time as well as for hits.

**Which monsters.** The text and the stat name no rarity, and there are separate stats for those that do
(`map_rare_monster_potency_+%`, `map_unique_monster_potency_+%` ...). `map_monsters_ignore_map_stats` would except a monster,
but no `Mods` row gives it.

## A worked example

One monster with 10000 life, hit for 1000, whose kill is worth 1000 experience and which has no quantity of its own:

| Map | `E` | Damage taken | Life left | Experience | Item quantity |
|---|---|---|---|---|---|
| No effectiveness mod | 0 | 100 % | 9000 | 1000 | 100 % |
| `MapMonsterBleeding` | 13 | 88 % (88.496) | 9120 | 1065 | 107 % (106.5) |
| `MapMonsterBleeding` and `MapMonsterDamageAsFire` | 29 | 78 % (77.519) | 9220 | 1145 | 115 % (114.5) |

`EndgamePoe2TestsEffectiveness` plays it with made-up mods of the same layout, beside a map without the mod and the same
monster outside a map.

## What the server does

`Poe2Waystones.Run` combines the two stats into the run's `MonsterPotency`. Every monster of a session with a map run has it
(`InstanceSessionPoe2.MonsterEffectiveness`), bosses and monsters they summon included:

- `DamageMonster` multiplies what is left after shock, resistances and curses by the damage taken, before the energy shield.
  Culling Strike still takes all the life that is left. Decimating Strike removes its share
  of the life in full (inferred from "remove").
  Life lost with a linked monster is not reduced again.
- `GainExperience` multiplies the kill's experience, before the level rule: by 100 + `E` / 2 percent, cut (recorded: a strongbox's
  guards with 19 gave x 1.09, 20 gains).
- `Poe2Drops.Roll` uses the higher quantity for items and gold.

The monster's life, its damage and the messages that create it are unchanged.

## Not verified, or ours

- The experience has no function in the client. That the half is cut is measured on one strongbox only ("of Monstrous Bounty",
  whose stat `strongbox_monster_potency_+%` the box's guards have as their effectiveness).
- How the official server hands an area's stat to its monsters is not in the client. That summoned monsters and monsters of
  league mechanics have it too is the plain reading of the text.
- The increased item quantity of the map is added to the monster's before the factor.
- A hit that Toughness would take to 0 still deals 1.
- Stun build-up and leech count the damage after Toughness, as they already did for the other reductions.
- No Toughness from other sources (essences, possession, strongboxes) and none of the conditional
  `map_monster_potency_+%_…` stats is applied.
- The monsters' effectiveness is not sent to the client; whether a panel of the client should show it is not known.
- `mods.py` does not export domain 6, so waystones carry no mods yet and an ordinary run has no effectiveness.

## The experience of a kill

Measured on the official server (28 Dec, 1.0.1), 1019 of 1099 gains of one death; the rest are a ritual's and one strongbox's. No table
or text of the client names the level rule: it is a fit. `Progression.RecordedExperience`, `Game_POE2_EXPERIENCE_RULE=0` for the older rule.

1. The table's experience at the monster's level x the variety's percent, cut.
2. x the rarity: normal 1, magic 3.5, unique 8.5 (the data's); a rare with two affixes 7.5 (13 of 13), with three 10 (once). The data has 5
   for every rare; one affix was not seen and stays at 5.
3. x ((L + 5) / (L + 5 + d^2.5))^1.3 for a monster d levels below the character, cut; no safe zone. Seen at L 3, 4, 6, 8, 13, 14 with
   d = 1, and d = 2 at L 4. Up to two levels above her a monster gives everything; higher ones were not seen and keep the older rule.

What a boss calls gives nothing (`Game_POE2_BOSS_HELPERS_NONE`). Not built, since the altars are not: a ritual's monsters called again give
0.6, 0.4, 0.2 and nothing at the first to the fourth altar (about 95 gains). The five others of a pack whose rare has "minions take life
instead" (`MonsterMinionsTakeLifeInstead1`) gave x 1.5, cut (325 for 217; one pack, five of five; the 33 others of rare packs without it x 1): served so
(`Game_POE2_PACK_LIFE_EXPERIENCE`), though no stat of the affix says it.
