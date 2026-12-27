# Equipment defences and incoming damage

The maximum energy shield calculation adds global defence increases to
increased maximum energy shield. This affects the sheet regardless of
the optional combat rules. The three affected stats follow the
[defences definition](https://www.poe2wiki.net/wiki/Defences).

With the existing Game_POE2_COMBAT_RULES=1 option, the server uses the
combined flat armour and evasion roll before global increases. For hits
with a known damage split, use the incoming amount of each type to
calculate its own armour reduction, then apply resistance. An armour
share above 100% multiplies the available armour. The resulting reduction
still has a cap. Additional physical damage reduction applies only to
physical damage. Conditional armour checks the shield before the hit.
Doryani's Prototype can skip lightning resistance when taking a hit
without changing the displayed resistance.

See [Blackbraid](https://www.poe2wiki.net/wiki/Blackbraid) and
[receiving damage](https://www.poe2wiki.net/wiki/Damage_taken_as).
Values come from the equipped item's rolls and allocated passives.

For a hit or damage over time, split any shield bypass off once. Life
takes that portion and any overflow. Small damage-over-time ticks carry
a fractional remainder across ticks. A modifier that prevents bypass
for damage over time affects neither ordinary hits nor scripted costs.
Examples are [Atziri's Disdain](https://www.poe2wiki.net/wiki/Atziri%27s_Disdain)
and [Decree of Loyalty](https://www.poe2wiki.net/wiki/List_of_unique_body_armours).
These checks cover only selected modifiers on each item.

Run UniqueWornRulesTests, SekhemasRelicTests and ChaosTrialTests. They
exercise equipped items, removal, split damage, bypass and trial failure.
The legacy untyped area-skill path and skill-specific self-damage need
separate evidence. Panel estimates, native controls and live timing
require client verification.
