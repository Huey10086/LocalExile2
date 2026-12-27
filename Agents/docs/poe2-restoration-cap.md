# Sigil of Restoration

Each active stage raises the maximum energy shield alongside the existing armour and evasion effects. Raising the cap grants no immediate refill. Leaving the circle, expiring it or replacing it removes the temporary bonus without compounding rounding errors. The calculation keeps the starting runtime pool separate from the character sheet. Any pre-existing overcharge is retained.

[PlayerGroundSpellTests](../../tests/GameServer.Core.Tests/PlayerGroundSpellTests.cs) use an odd shield value and repeat movement across the boundary. The test checks the server sheet and current pool. Client presentation remains unverified.

Volatility self-hits use armour, flat additional physical damage reduction, shield bypass and recoup. [VolatilitySelfHitTests](../../tests/GameServer.Core.Tests/VolatilitySelfHitTests.cs) check a split between life and shield. Ordinary ground damage keeps its existing behaviour.
