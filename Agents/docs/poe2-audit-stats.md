# PoE2: check of the marks of passives, ascendancies and item stats

An independent reading of what the ledgers call "server": passive nodes,
keystones and ascendancies, gear (`scripts/re/poe2/ledgers.py` writes them). The numbers of the
first table are of build `f7541d78`. The test texts were read from fix/passive-keystones `f9f7b36e` and
fix/item-stats `fb52880c`.

## The generic checks

`tests/GameServer.Core.Tests/StatAuditPoe2Tests.cs` asks these of all cases of `player-stat-cases.tsv` and `item-stat-cases*.tsv`,
so a new case is covered without a line of code. `LE2_AUDIT_OUT=<file>` writes every measured value.

| Test | What it shows | Run on |
|---|---|---|
| `A_ring_put_on_in_play_does_what_a_node_does_and_nothing_once_it_is_off` | the stat from a ring put on in play = from a node; half from each = the whole; nothing is left after the ring is off | 787 cases, 654 stats; 23 cases (15 stats) cannot be reached |
| `Increases_add_up_and_more_multiplies` | the stat beside another increase of its group: "increased" adds, "more" multiplies; hits of 10,000 points and times come out at the amount, so that half of it does not pass | 389 cases, 325 stats |
| `A_supports_a_nodes_and_a_rings_increase_are_one_sum` | a support with the same stat, a node and a ring: one sum, each once | 43 pairs, 17 stats, 31 supports |
| `A_skills_record_is_the_same_from_a_ring_as_from_a_node` | what the client is told of Lightning Arrow, Spark, Seismic Cry and Explosive Grenade | 654 stats |
| `Nothing_happens_where_the_texts_condition_is_not_met` | the unmet condition for stats whose cases only show it met | 16 stats |
| `Minions_deal_as_much_more_as_they_are_faster` | attack speed and attack and cast speed of minions, by what a group deals; those who cast get nothing from attack speed | 2 stats, 2 skills |

`Every_mark_names_a_test_that_exists` holds the names in `item-stat-marks*.tsv` against the test classes.

That these checks find what they are for was tried with four faults put into the source together: a worn stat ignored
(`evasion_rating_+%`), one counted twice (`fire_damage_+%`), one that stays after the ring is off (`maximum_mana_+%`) and a node's stat
switched off (`minion_attack_speed_+%`). Each was reported at its stat, and nothing else was. The ring check cannot see a stat that is gone
for node and ring alike; that is the case's own test (`Each_stat_does_what_its_text_says`).

They pass on (each branch by itself, filtered runs): bot/integration-prep-11 `c4255c13`, fix/item-stats `c22822a3`, fix/passive-keystones
`efc405e8`, fix/passive-nodes `68515a3f`, fix/ascendancies-b `c5b7a439`, fix/uniques-weapons `dade91f0`, fix/uniques-jewellery `acd2b125`; and on the
first merged state, integ/p12-bot `97c740c9` (passive nodes, minions, companions, damage-math). fix/passives-c2
`bdd7dd912` passes but for the warcry's gain below, which its merge with damage-math settles.

That merge changed one amount for the better: "gain as fire" of a warcry and of a node now add up (1 + 0.49 + 0.50) where the passive branch
alone multiplied them (1.49 x 1.50). It also counted a critical hit as a "recent" one for itself; the merge mended that. Whether the hit that
generates energy counts as recent for its own energy is inferred, not known.

Until 2026-12-26 05:40 the ring check itself had a hole: it ticked the world before the scene began, which started heralds and other persistent skills
that the scene's own use then ended. In 13 of 1087 cases node, ring and plain were then the same number, and the check passed on nothing. The tick is
gone, those cases measure their effect now, and a node that changes nothing where its case expects a change fails. With it prep-11, `97c740c9`,
fix/item-stats and fix/passives-c2 were run again; keystones, ascendancies, passive nodes and the uniques by themselves were not.

Not reached by the first check: probes that begin the scene themselves (auras, banners, ailments on the player, remnants, Glory, culling,
the seconds of Raging Spirits, Voltaic Mark) and the aftershocks' probe, which compares with a second world of its own.
Faults that are known and not mended stand in `Known` of that file with their reason; the fix takes them out.

## Found

| Mark | Verdict | Reason | Owner, state |
|---|---|---|---|
| gear `base_cooldown_speed_+%` | false | nothing from a worn item: `EquipmentModifiers` gives worn stats without their client key, `PlayerCooldownRecovery` sums by key | mended on fix/item-stats; the check passes there without its `Known` line |
| node `minion_attack_speed_+%` | true, was not proven | its case takes the least time between two blows of the whole group, so of two minions (0.4 to 0.1 s where 0.2 is expected), and the tolerance of 0.11 s lets it pass | passives-nodes; `Minions_deal_as_much_more_as_they_are_faster` is the proof |
| gear and node `minion_maximum_life_+%` | true when summoned | a minion already there keeps its life when the item comes later; what the official game does is not known | open |
| Smith's Masterwork (9988), Heatproofing (25438) | part | the 200 armour had no test | passives-keystones: tests on fix/passive-keystones `efc405e8`; not run with the switch |
| Eternal Youth (33404) | part | the recharge of life was only "more than 20" | as above |
| Scarred Faith (49547), Zealot's Oath (52) | part | regeneration with the shield, and with life missing, had no test | as above |
| Vaal Pact (33369) | part | that the leech stays at full life had no test | as above |
| curse area nodes (8611, 62797) | part | the range also held with half the area | as above |
| Weaving Cold, Fire, Lightning; Wildwood Persistence (62804) | part | yes or no only, no amount | as above |
| Reduced Attribute Requirements (3084, 18146, 53762) | part | the text names equipment too, the test asks gems only | as above |

"Part" means that the test does not cover the whole text, not that the effect is wrong.

## Each effect switched off

Each stat of worn items, nodes and extra stats was made to count for nothing, then for half, in the sessions of the tests its mark names,
one at a time, while the tests went on expecting the whole. The switch and the runner are on the branch `audit-gear-switch`
(`StatAudit.cs`, `StatMutationsTests.cs`), which is not to be merged. Gear: all 458 marks that name a test, on fix/item-stats
`324b64e5`. Ascendancies and keystones: the 359 stats of the 394 marked nodes that have a stat, on fix/ascendancies-b `a629cb5d`.
Where the named test noticed nothing, every other test that names the stat or the node was tried, then the test was read.

| | Gear | Ascendancies, keystones | Passive nodes, new proofs | Unique weapons | Unique armour | Unique jewellery |
|---|---|---|---|---|---|---|
| on | item-stats `324b64e5` | ascendancies-b `a629cb5d` | passive-nodes `68515a3f` | uniques-weapons `1f3f8257` | uniques-armour `9a52fd09` | uniques-jewellery `acd2b125` |
| proven | 436 | 345 | 131 | 197 | 170 | 132 |
| the effect has no proof | 4 | 2 | 0 | 0 | 0 | 1 |
| the amount has no proof (half passes, or only a chance of 100 was tried) | 7 | 4 | 11 | 6 | 0 | 1 |
| side values only (minimum and maximum equal in the test, or one end not measured) | 11 | 0 | 0 | 7 | 1 | 2 |
| open in the ledger already | 0 | 3 | 0 | 0 | 0 | 0 |
| closed since by fix/passive-keystones `efc405e8`, not run again here | 0 | 2 | 0 | 0 | 0 | 0 |
| cannot be judged: the test fails there, or ends without a word | 0 | 3 | 0 | 0 | 0 | 1 |

Run again after the owners' answers:

- Gear, 119 new or changed marks on `44023cdb`: 105 proven, 1 effect (snare) and 6 amounts without proof, 3 side values, 4 marks with a wrong
  test name. Then these gaps, those of the table and the newest marks, 60 stats, on `f6bc5692`: 56 proven, 4 side values
  left. Then those 4 and 24 newer marks, on `6a06b55f` and `c22822a3`: 26 proven. Two tests hand the stat to the rule themselves, so that the item's
  stat gets there is not tested: `local_flask_life_to_recover_+%_final` (`FlaskQueuePoe2Tests.cs:181`) and `can_wield_2h_axe_sword_mace_in_one_hand`
  (`EquipmentPoe2Tests.cs:331`).
- `evasion_rating_%_to_gain_as_armour` was counted as proven here by reading; its owner found it wrong since (the client takes the base evasion).
  The version of fix/passive-nodes replaces it.
- Unique weapons on `dade91f0`: the 13 gaps are closed and 6 new marks hold, so 216 of 216.
- The gaps of ascendancies-b, unique armour, unique jewellery and passive nodes were reported and not run again with the switch.

The gaps as first found:

| Gear, node or unique | Gap |
|---|---|
| `physical_ranged_attack_damage_taken_+` (Legionstride) | only that a melee blow stays as it is |
| `attack_minimum_added_chaos_damage`, `attack_maximum_...` (Blackheart, Horror's Flight) | the test goes through `mods.json`, which has no such modifier |
| `local_flask_minion_heal_%` | the test gives the percentage itself; that the flask's stat gets there is not tested |
| Restraint (60964), less effect of Rage | no test |
| Totem Cast and Attack Speed (15275), the cast speed | only an attacking totem is measured |
| `damage_blocked_%_recouped_as_mana`, `parry_physical_damage_%_to_convert_to_cold`, `chill_`, `ignite_`, `shock_prevention_ms_...`, `energy_shield_recharges_on_kill_%`, `chance_to_gain_1_more_charge_%` | the amount |
| Curse Effect (30071), Blackguard Training (19496, both numbers), Warcry Speed (1994) | the amount |
| Snakepit, right ring | that its projectiles cannot fork |
| Gifts from Above | the radius |
| Mageblood | Gold (needs the item rarity branch), the ground of Sulphur, the second stats of Ruby, Sapphire and Topaz |
| `use_unique_blackflame_ignite_effect` | marked as the server's, but nothing reads it |
| `maximum_physical_melee_attack_damage_+_per_rage`, `thorns` from maximum life (its upper end) | side values |
| `thorns_maximum_base_{cold,fire,lightning}_damage`, `allies_in_presence_attack_maximum_added_*`, Agnar's cold damage per level, `local_weapon_implicit_hidden_added_minimum_chaos_damage` | side values |

`AscendancySkillsPoe2Tests` proves that a node gives its skill and takes it back, the skill's level and ids, for more than 50 nodes. It says
nothing about what the skill does; that is in the gems' ledger.

The small and notable nodes are marked by cases alone. Of 680 cases on fix/item-stats, 42 let half of the stat pass: 25 hits of six points, now
measured on large hits by `Increases_add_up_and_more_multiplies`; chances that are only tried at 100; and the times of a mark, a warcry
and a totem, whose tolerance is 0.11 s.

## The character panel

The rows of `CharacterPanelStats` read stats of the player's Stats component by key. The client works out the "virtual" ones, by the numbers it shows from a
character of level 1 with nothing on: a tester's Deadeye, level 88, shows 1.4 mana a second (4 % of 34) and an ailment
threshold of 14 (half of 28) (live 2026-12-26, prep-10). What is sent replaces such a number. So **the server has to send every final
number that differs from the bare character's**. A node's own stats are sent as they are. A worn item's are not, on purpose
(`Poe2CharacterStats.For` gives them key 0), so a row that shows an item's stat directly is short by the item's part.

| Row | Key | Shown | The server's number | |
|---|---|---|---|---|
| Mana recovery per second, total and from regeneration | 0x57a, 0xf4 | 1.4 | 71 | wrong |
| Elemental Ailment Threshold | 0x25d5 | 14 | 1871 | wrong |
| Armour applying to Physical Damage | 0x5c12 | 0 | 1910 | wrong |
| Energy Shield recharge per second, delay | 0xf5, 0x548d | no line | 42, 3.64 s | missing |
| Immune to Chill (from a worn item) | 0x1231 | no line | yes | missing |
| Thorns (from worn items), total and physical | 0x4d30, 0x4d31, 0x4d13, 0x4d14 | no section | 24 to 50 | missing |
| Item Armour, Item Evasion, Item Energy Shield | 0x4a5d, 0x5866, 0x5865 | no line | the worn pieces' | missing |
| Life, mana, energy shield, armour, evasion, spirit, resistances | | right | | sent |
| Maximum block 50 %, charges 3, Rage 30, 4 s, 5 | 0x3557, 0xa04 to 0xa06, 0x2ac7, 0x49de, 0x2b0c | right | the same | only while nothing raises them |

Rows that show an item's stat directly and so lack the item's part: damage recouped as life and mana (0x2272, 0x42a, 0x4967), the flask
rows (0x187, 0x188, 0x2fd, 0x300, 0x301, 0x4adc) and the charm rows (0x4ca1, 0x4c9d, 0x4ab9). The Deadeye wears none of them.
The server's numbers were worked out from its rules, not read from a running server.

Unless `Game_POE2_PANEL_TOTALS=0` (on by default since the real client was filmed with it on 2026-12-27) the server sends all of the table and the item part of these
rows (`InstanceSessionPoe2.SheetTotals.cs`). `PanelTotalsPoe2Tests` compares them with the client's own calculators, run under the emulator by
`scripts/re/poe2/panel_vectors.py`, for the Deadeye and for a bare character of level 1; the three item defence rows are not in that comparison.
Maximum block, the charges, Rage and the item defences lead to speeds, costs or counts in the client, but only with certain stats: with a stat
of such a name that total stays away. `panel_foretold.py` reads every way there from the registry and from the calculators' machine code (303 of
them read more than the registry names) and runs the first calculator on each way without such a stat; where a total passes through a calculator
without a gate (`is_at_maximum_rage`, `uncapped_block_%`, `overcapped_block_%`), the next ones. With every such stat at 0 none of the results
changed (205 to 1005 tables of the other inputs each, many of them at random). It added two kinds of stat to the rule: a minimum number of
charges, which is held to the maximum and counts as charges to use up, and speeds for each Rage. 133 calculators look up a key that the graph
cannot see, or have no unwind data; none of these totals' keys is in their code.

Not sent, because the server has no number for it, or the client foretells with it:

- the recovery from flasks, leech and the recharge now running; `energy_shield_recovery_per_minute` (0x57b);
- stun recovery (0x114) and block recovery (0x4073);
- `cannot_be_stunned` (0x496) and `cannot_be_frozen` (0x18b9): the client foretells what a hit does with them;
- the flasks' and charms' charges used (0x2fd, 0x4c9d): whether one can be used; charges gained by any flask (0x4adc), flask duration (0x2ff);
- 0x4967, 0x1b3, 0x159b, the rows of "other sources", and devoured life.

### The tab of a skill

The client shows what is in the skill's record. The record had the hand's damage with the supports' part only, before the skill's own
conversion and the player's increases, and the damage a second made of that. So Lightning Arrow showed no lightning damage. The server's hits were
right: they start from the same record and go on from there. With the same switch the record that is sent has the hits' own numbers for each
stat set (`InstanceSessionPoe2.SkillPanelDamage.cs`), the critical chance (0x21b) and bonus (0x254), and the averages by the client's formula:

    average hit = (minimum + maximum) / 2 * (1 + critical chance * critical bonus) * chance to hit

The attacks a second (0x2b2) of a gem with an attack speed of its own were the hand's: Tornado Shot had 2.72 and is used 3.28 times a second.

The chance to hit is the one at 2 metres against a monster of the character's level, at most 82 (0x1427556d0). "Damage per use" reads 0x7ad, which was not sent; 0x7af
is what the gem's tooltip shows in place of the damage a second for a skill with 0x80e. All of these keys have only readers that show them.
A skill that is no attack (Mirage Deadeye, Archmage) had the weapon's own damage a second in its record; it now has 0, which draws no line.

A spell's tab reads the same damage a second (0x2b3, at 0x140ba88d9), and its own keys for the rest: `spell_minimum_` and
`spell_maximum_{type}_damage` (0xf6 to 0xff), the totals 0x294 and 0x295, critical chance 0x21d and bonus 0x256. They are what `SpellHit` starts
from, without anything of a target. The casts a second (0x2b6) are left to the client, because `spell_cast_duration_ms`
hangs on them and has readers besides the panel; `casting_spell` is not sent, because costs hang on it. A gem inside a meta gem has the
damage of its own hits, in Mirage Deadeye and Projected Mirage the mirage's share of it.

Damage hangs on the heralds that are on, and they come on after the records were made: a persistent skill that goes on or off renews the records.
States that come and go in a fight (full life, a flask, charges) do not; the tab has them as of the last renewal.

The other rows: of the 1100 skill rows with a stat, 98 hang, by the calculators' inputs, on a stat that the Deadeye has and the client was not
sent. Those of her main hand among them need it only for two effects she does not have (ailment magnitude for maximum life, penetration by
`ascendance`). So her attacks' tabs have the inputs they need; the values themselves (ignite, shock, chill, bleeding, poison) were not compared
with the server's. The off hand's and the secondary hits' rows lack the items' added damage, attack speed and critical stats.

Open: critical hits rolled twice are not in the average, as the server does not roll them twice; damage over time and secondary hits have no numbers
of the server's; the rows above that were not compared.

## Read and found sound

- The Deadeye's nodes (`DeadeyeAscendancyPoe2Tests`) and the other keystones (`KeystonesPoe2Tests`): two worlds that differ by the node
  alone, amounts from the text.
- The other tests of the ascendancy classes (`AscendanciesPoe2Tests`, `Ascendancy*Poe2Tests` but `AscendancySkillsPoe2Tests`): amounts from
  the text, limits from both sides. The first 15 to 60 lines of the files were not read. That a body armour that is not normal grants
  nothing is tested with two of the Smith's nodes; the others go through the same table (`BodyArmourGrants`).
- The gear tests that a script picked out for having only range or true/false assertions, as far as read (15 of them): the ranges are
  narrow and around a derived number. The runs above found the exceptions.
- The Lightning Arrow Deadeye (`tests/GameServer.Core.Tests/Data/Presets/lightning-deadeye.json`), as of prep-11: every stat of its items' modifiers has a measured case or
  test, but `companion_attack_speed_+%` and `enemies_in_your_storms_have_resist_all_elements_%`, which are open in the ledger, and
  `non_skill_base_all_damage_%_to_gain_as_cold_fire_lightning` of Saqawal's Rune of the Sky in the bow, which fix/item-stats has since and which
  is proven there. Implicits and runes are included.

## Not checked

- The merged state of keystones, item stats, ascendancies and uniques: they are not merged yet. The generic checks take their cases in with the
  merge.
- fix/passives-c2: 69 cases whose probes stand in files of their own were not tried with half of the value.
- Whole suites: only filtered runs were made.
- The panel's skill tabs, but for an attack's damage, critical hits and averages.
