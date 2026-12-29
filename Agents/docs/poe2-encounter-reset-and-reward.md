# Boss retries and quest reward windows

An arena reset increments the attempt counter for scheduled attacks. Projectiles already in flight are tracked separately. Remove only the shots of the resetting boss and the monsters the encounter woke. Normal flights continue if the encounter remains active. This does not claim client-side removal of visual effects.

A quest reward can be taken after a choice grid opens and before a placement arrives. Check the same reward flags that successful delivery would set, including the dialogue fallback. If the offer is spent, clear the grid and close the dialogue without adding items or gold. The normal placement and inventory-full paths remain unchanged.

BossResetPoe2Tests compares the same projectile with and without an arena reset. QuestRewardWindowPoe2Tests exercises a stale choice alongside successful delivery, cancellation and placement.
