# Campaign boss retries

Resetting an unfinished encounter returns its living boss to the start of the
fight. A second form that is put back in the dormant pool uses its original
creation state when the next attempt wakes it. The phase, arena timeout,
temporary invulnerability and move cooldowns belong to the old attempt.
A completed encounter retains its kill credit.

The attempt counter covers scheduled script callbacks. A separate cleanup
removes shots already in flight from the affected actors and clears effects
attached to their roster slots, including damage over time, stored hit
effects, freeze and stun. For a boss that stays visible the server also
removes temporary buffs. A permanent actor
buff survives. For a removed actor the server discards buff instances
without addressing updates to the removed client object.

BossAttemptIsolationPoe2Tests.cs exercises checkpoint and arena resets after
Geonor hands over to the wolf. It also checks in-flight shots against a
no-reset control and verifies that ignition, freeze and temporary buffs are cleared.

    dotnet test tests/GameServer.Core.Tests -c Release --filter "FullyQualifiedName~BossResetPoe2Tests|FullyQualifiedName~BossesAct1Poe2Tests"

These are simulated server encounters. Independent ground effects can apply
new damage while their terrain remains active. Visual projectile cancellation,
all scripted transitions and a complete client playthrough require separate
checks.
