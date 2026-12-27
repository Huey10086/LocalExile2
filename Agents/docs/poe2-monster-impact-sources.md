# Monster skill impacts and session rolls

## Session rolls

Live instances create separate random streams for combat rolls, ailments, stun, charge generation and salvage. Entering an area used to restart the same opening sequence. A test that supplies a world RNG still gets the historical replay seeds for each stream. Initializing the streams consumes no world roll. Set the specific stream explicitly to replay a different sequence.

## Sources and mitigation

The monster skill exporter adds optional damage shares. It weights spell components by their damage ranges or uses explicit physical conversion for attacks. Missing shares keep the existing fallback. Regenerate the skill table when testing the new profiles. A share describes a split of the rolled hit, so it cannot establish exact component rolls.

Delayed circles, placed geometry, mortar landings and death effects keep the source monster, skill and damage profile. These impacts keep their previous rule of skipping melee avoidance. The new source identifies which monster and skill caused the effect for mitigation, ailments and diagnostic events.

- The wheel slice applies its attack multiplier. Its animation helpers are not separate attacks. Continuous collision along the complete rolling animation remains unverified.
- The two coffin caster variants use a timed cold drain on projectile contact. The export uses the base Soulrend projectile for speed and radius. The exact variant trajectory and damage rate still need independent verification.
- A trigger-only procession banner cannot fall back to a basic swing. The encounter controller for its regeneration and drain triggers is unresolved. Do not borrow skills from the upper-body Vaal bow record until a verified spawn association exists.

## Regression coverage

[Session and impact tests](../../tests/GameServer.Core.Tests/CombatSessionSourcesTests.cs) check the production and replay streams, an area hit split between fire and physical damage, the trigger-only banner, the wheel slice and a timed cold drain. The Python campaign tests cover spell weights and physical conversions. The checks use server state and require no game assets.
