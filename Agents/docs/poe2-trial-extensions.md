# Local trial extensions

Read [trial expeditions](poe2-trial-expeditions.md) for the profile, entry
conditions, checkpoints and rematch controls. This is experimental server
behavior. Keep the existing opt-in flags. The new grant paths require
`Game_POE2_ASCENDANCY_SKILLS=1` in addition to the ascendancy and passive rules.
Use the matching 1.0.1 generated files with both services. Keep monster data
enabled with the trial profile. Neither a new character nor a saved skill item
is required. No private catalog or capture belongs in a source patch.

## Grants and bindings

A grant has to belong to an allocated, connected node for the current
ascendancy. SkillGems row, effect and level identify it. The player level
selects the highest eligible level up to 20. The local runtime collects
secondary stats in `ascendantParts` on the owning combat level in `gems.json`.
Regenerate with `scripts/re/poe2/gems.py`. Keep the same build for
`monster-varieties.json` and its later acts counterpart. The companion
templates come from `scripts/re/poe2/monster_varieties.py`. Missing required
templates and absent child payloads leave the affected grants pending.
Entries on the unused Piscator branch stay disabled.

Use `/ascskills` for the current list. Use
`/ascskills link <grant row> <equipped slot>` for one existing skill, slot
1 through 15. Slot 0 removes the binding. The server checks ownership,
identity and compatibility again at activation. Bindings now persist for
the character across areas, independently of socketed items. Removing the
grant or unlinking clears its saved binding. See [charges and bindings](poe2-concoctions-and-bindings.md).

| Grant | Skill to equip |
| --- | --- |
| 206 Demon Magus | Damaging spell |
| 1284 Summon Squire | Compatible attack |
| 1340 Keeper of the Flame | Compatible melee attack |
| 613 Hollow Form | Non-channelled melee attack |
| 616 Mirage Deadeye | Non-melee projectile attack |
| 623 Called Shots | Recognized mark |
| 624 Fire Spell on Hit | Damaging fire spell |

Use `/ascskills order 583`, `/ascskills order 590` or `/ascskills order 586`
for the basic water, sand or fire command. They have separate granted effects
but no independent gem records. Commands consume resources. Water follow-ups
require the appropriate ice or shield state.

### Ascendancy modifiers and trial deaths

Demon Form checks the connected Mastered Darkness node for its stack
limit. Losing that node caps existing stacks immediately. Refunding
the form itself ends it and starts its cooldown. Lucid Dreaming uses the
allocated colour variant once, including its remnant pickup range and
effect. Ineligible or disconnected branches grant no bonus. The staged
checks in AscendantModifierTests.cs exercise refunding and reallocation
within one session.

When the combat rules apply, determine lethal damage in both trials from
the portion reaching life after shield absorption and bypass. This happens
before retaliation can complete an encounter. A surviving hit can still
cost honour even when the shield absorbs it all. See
[defences and shield bypass](poe2-equipment-defences.md) and
[minion contacts](poe2-minion-contacts.md).

### Limits to test with a client

* Native meta sockets, alternate forms, terrain effects, clones, decoys,
  companion animations and the initial selection window need client evidence.
  Cooldowns, state and damage can be observed separately on the server.
* Supporting Fire uses scheduled volleys. The local reservation, channel and
  energy models, charged explosions, path shapes, chain targeting, damage
  sharing, and duration estimates need comparison with live gameplay.
  The local shade is an absorption pool. The local time visage is an overlap
  check. Equipment on the squire is not implemented.
* Ritual Sacrifice uses compatible modifiers on locally rolled rares.
  The ordinary and automatic skill paths share hit handling.
  A grant or its child must not trigger a chain of recursive casts.
* The test matrix checks allocation, level, weapon swap and refund. This
  alone gives no evidence for damage, resource balance or rendering. Run
  the dedicated grant, companion, rematch and unique tests before both
  [full suites](poe2-trial-routes.md#checks).

For mechanics compare [Demon Form](https://www.poe2wiki.net/wiki/Demon_Form),
[Into the Breach](https://www.poe2wiki.net/wiki/Into_the_Breach),
[Fire Spell on Hit](https://www.poe2wiki.net/wiki/Fire_Spell_on_Hit),
[Ritual Sacrifice](https://www.poe2wiki.net/wiki/Ritual_Sacrifice) and
[Supporting Fire](https://www.poe2wiki.net/wiki/Supporting_Fire). Build
data takes precedence where the published values differ.

### Interactions with combat and equipment

* The client bar, predicted death and server tick use the same Withered
  multiplier. Damage over time cannot trigger a new hit when it kills
  between ticks. See [LifeDrainPoe2Tests](../../tests/GameServer.Core.Tests/LifeDrainPoe2Tests.cs).
* Changing equipment rebuilds spell records with both cast speed and
  flat cooldown modifiers. [GearSkillsPoe2Tests](../../tests/GameServer.Core.Tests/GearSkillsPoe2Tests.cs)
  covers a single item granting both and its removal.
* The combo gate runs before a direct attack pays any mana or flask cost.

## Unique item sources

A single reflection weapon export cannot supply an early-game unique pool.
The optional `scripts/re/poe2/unique_catalog.py` joins private client rows and
cached public item cards. Use `--offline --data <staged data/poe2>
--pages <private page cache> --output <new directory>/uniques.json`.
Read the adjacent audit before using the output. A base, serializable
components and compatible modifiers must match. Source-restricted items stay
out of ordinary world and crafting rolls. Unrestricted candidates reflect
the available source information. Official item weights remain unknown.

[Unique relics](https://www.poe2wiki.net/wiki/Unique_relic) are separate
from ordinary drops. [Against the Darkness](https://www.poe2wiki.net/wiki/Against_the_Darkness)
uses a dedicated local affix pool. Its generation and inventory round trip
are independent of passive tree radius effects. [Temporalis](https://www.poe2wiki.net/wiki/Temporalis)
modifies cooldowns. Test ring removal by picking up the entire item, as a
socket click may only select its jewel. A stored or displayed affix still
needs a gameplay test for its effect.
