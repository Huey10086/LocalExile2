# Shield skills and buckler parry

Check the active off-hand wieldable against the gem's weapon list for a `ShieldSkill`. The skill record refers to the active weapon set, including with an empty main hand. Checking the requirement before dispatch also covers Fortifying Cry. Refused actions spend no mana.

The buckler implicit `BucklerImplicitDisplayParry1` supplies Parry at level one through the existing off-hand grant slot. On 1.0.1 the identified item's nested skill field also carries the gem. Nothing is stored on the item. Equipping an item in the other weapon set does not grant the skill until switching sets.

Parry checks incoming melee hits after ordinary evasion and block. A tap and a hold have the same opening window of 0.3 seconds. Replacing the off hand or interrupting the action cuts off the window. A successful parry marks the monster for two seconds, increasing subsequent attack skill damage against it by 50 percent in this model. The branch does not include the separate Raise Shield movement implementation.

For skills with the shield damage replacement flag, calculate the initial physical range from class unarmed damage plus the local defence bonus on the off hand. Use the level stat for each full 15 armour or 15 combined armour and evasion. Shield Throw with both `projectiles_return` and `always_pierce` returns toward the player's cell at the turn. The same projectile keeps its collision checks and set of struck targets.

[ShieldSkillsPoe2Tests](../../tests/GameServer.Core.Tests/ShieldSkillsPoe2Tests.cs) cover legal and refused loadouts, guard timing, removing the grant, switching to an empty set, shield damage thresholds and returning projectiles. These are server-side checks. The skill panel, dash and animations need client observation. Exact base damage, secondary hits, ricochets, the final Shield Charge cone and persistent Shield Wall geometry remain unverified.
