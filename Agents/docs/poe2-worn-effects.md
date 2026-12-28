# Worn gear and recovery

## Worn effects

The server handles [conversion](https://www.poe2wiki.net/wiki/Conversion)
on flat maximum life before increases to the destination pool. Extra energy
shield does not consume life. Decree of Loyalty uses positive capped sheet
chaos resistance. Geofri's Sanctuary sets maximum shield from final Strength.
Use the selected local roll ranges rather than older public balance numbers.
Life and mana costs, skill speed and the attribute waiver apply when using
a skill. The waiver keeps the level and weapon requirements. Light radius
uses the verified 1.0.1 Stats key only. Rendering needs a client check.

The damage split spends energy shield, then [mana before life](https://www.poe2wiki.net/wiki/Mind_Over_Matter),
then life. A real damage-over-time tick carries the fractional split forward.
Scripted costs skip it. Hit [recoup](https://www.poe2wiki.net/wiki/List_of_keywords)
uses the full mitigated hit, including the part absorbed by shield or mana.
Recoup speed changes the time to return the same amount. Each hit keeps
its own duration and amount. Damage-over-time ticks neither recoup nor
refresh the recent-hit condition for doubled evasion.

Attack hits use global life and mana gain once per target. Physical attack
leech is calculated on the physical share after mitigation, limited to the
life actually removed before culling. Gear can include fire, cold or lightning
damage, or switch physical life leech to chaos. Alternating basic swings keep
the selected hand's local leech rates. Spell leech applies to hit damage.
Gem spell damage per 100 maximum life checks for a non-channelled spell.
Skill cost checks accept both gem and effect type lists. Spell critical
bonuses need a skill implementation that rolls spell critical strikes.

Still unverified are local leech on secondary skill paths without a hand
snapshot, conversion of leech to shield and distribution to allies, alternate
resource systems, and the client presentation of costs and grant-only skills.

## Equipment triggers

A successful charm activation can start shield recharge, grant rage, double
armour for mitigation, restore from the other flask type or create stationary
consecrated ground. A free activation does not transfer charges. Mana flasks
can start shield recharge too. Block uses complete tenths of current mana
before paying or restoring resources. Power charge gain from attack critical
strikes respects the skill's prohibition on generating charges.

Rage affects melee damage, mitigation, regeneration and stun threshold. A
shield can absorb a hit that still grants rage. Six incoming ailment duration
modifiers use the signs encoded by their individual stats. Outgoing player
stun and freeze buildup modifiers exclude other actors.

## Offline coverage

Run the Core tests filtered to UniqueWornRulesTests, UniqueTriggerTests,
GearSkillsPoe2Tests, InstanceGemsPoe2Tests and CombatRulesPoe2Tests.
The cases use synthetic items and controlled time. They check server state
and keep client rendering, unmodelled support interactions and a complete
catalog audit outside this evidence.
