# Summon movement and contact checks

A summon's attack timer controls its next use. Each pending contact carries its own target and firing position. A faster attack can start during an earlier projectile's flight. A shot rechecks the target and line from the firing cell at impact. A melee hit uses the actor's current cell. A pause shifts every pending contact by the time spent paused. Dismissing the actor discards all pending contacts, including a cleric's heal. When a weapon swap invalidates a Spirit reservation, reconcile the persistent skill before processing contacts.

When a wall obstructs an attack inside its nominal range, the actor tries to walk around it. This local detour is limited to 512 path nodes and backs off for five decision intervals if no step is possible. The limit is a server performance choice. Complex barriers can still leave an actor without a route. A linked companion with no visible target checks its owner's leash during its own decision. It skips ordinary attack alerts.

Run the focused checks with a staged 1.0.1 dataset for the companion fixture.

    dotnet test tests/GameServer.Core.Tests -c Release --filter 'FullyQualifiedName~SkillKindsPoe2Tests|FullyQualifiedName~AscendantCompanionTests|FullyQualifiedName~Minion'

The tests use simulated movement and server events. Client animation timing, native companion socket controls and long play sessions require separate verification.
