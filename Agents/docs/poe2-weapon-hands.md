# Weapon pairs and granted skills

One-handed axes, maces and swords share a two-part attack stance, including mixed pairs. Daggers pair with daggers. Both weapon sets use the same rules. The basic attack alternates the main and off-hand parts in the melee chain. Each swing takes its own damage, speed, reach and local rolls from the equipped item. A hand change resets the chain. The off-hand weapon values are part of the change key even when its base is unchanged. Individual attack gems retain their weapon requirements.

A wand, spear, flail or one of those four melee weapons can carry a sceptre. A sceptre supplies its own skill id and Spirit. Skeletal Warriors use the level-one weapon grant and its matching minion template without borrowing gem sockets. A weapon change removes obsolete summons and clears held and queued actions that would reuse the previous grant's actor id.

The skill writer needs one extra byte for an initially empty minion list whenever the matching GrantedEffects row has a MinionType. This includes a grant written before any minion exists. The equipment tests put a second record after the grant and check its offset. The staged tests compare the serialized records against the gem table.

## Active hand changes

The session compares the actual item in each active hand before reusing an unchanged skill record. Replacing a wand with another copy of the same base or switching to that copy in the other set clears a held grant. Rearranging the inactive set keeps the active press intact.

Crafting a worn item refreshes both hands' attack modifiers even when the character sheet has no corresponding change. The server tests roll attack speed on a ring and local attack speed on the second weapon in each set. They compare the attack records immediately after crafting and after a fresh session loads the saved items. The ring changes both speeds. The off-hand roll changes only the second weapon.

## Level-one effects

The session resolves zero-reservation weapon auras from the active set. The effect id and both level row ids must agree with the item grant. Discipline adds total energy shield after scaling. The three Purity auras and Impurity feed the sheet and the combat resistance calculation before the cap. Transience changes attack and cast speed and cooldown recovery. Malice grants timed Critical Weakness stacks to enemies that remain in presence. Heart of Ice uses mean base cold damage to estimate continuous chill without rolling hits. The freeze threshold changes only inside presence. These are server-side player and enemy effects. Ally projection, client icons, exact chill magnitude, multi-target sharing from Fulmination and higher grant levels remain unverified or unimplemented.

Wither, Mana Drain and Feast of Flesh use the matching level data. Mana Drain uses the leech rate on the spell. Its Hinder component remains open. Feast of Flesh consumes eligible nearby bodies once and uses the server's timed recovery loop. Power Siphon checks the rarity-specific cull threshold at selection and impact, and grants a charge on death. A Firebolt that starts beyond the aimed body uses its intercepted position for collision when the two coincide in the release calculation. These checks do not establish the drop eligibility of any base.

## Transformed items

1.0.1 has an Energy Blade active skill description and two transformed sword bases. No granted effect points at that active skill in the tested profile. The similarly named unused Storm Blade has a distinct active row. There are no level stat sets supplying the required energy shield conversion. Keep standalone transformed templates out of equipment and preview. Preserve unrepresentable saved items through the existing overflow path. A usable grant, conversion values, original-weapon binding and reversible activation evidence are still needed for gameplay.

## Checks

Use the matching private 1.0.1 stage described in the [data guide](poe2-1.0.md) for the Gateway tests. From the repository root, run

```powershell
dotnet test tests/GameServer.Core.Tests -c Release --filter 'FullyQualifiedName~EquipmentPoe2Tests|FullyQualifiedName~CurrencyPoe2Tests|FullyQualifiedName~WeaponSetPoe2Tests|FullyQualifiedName~ItemBasesPoe2Tests'
dotnet test tests/GameServer.Gateway.Tests -c Release --filter 'FullyQualifiedName~Hand_combinations|FullyQualifiedName~Wand_and_sceptre|FullyQualifiedName~WeaponAura|FullyQualifiedName~WeaponGrant|FullyQualifiedName~Transformed_weapons'
```

The pair matrix checks class and stance compatibility. The cursor replay uses a wand, a Rattling Sceptre and a crossbow. It covers both sets, a rejected combination and reloading from saved records. The aura and grant tests use disposable sessions for stat changes, target selection, recovery, death, expiry and interrupted casts. Separate manual checks are needed for client responsiveness and the visible skill panel.
