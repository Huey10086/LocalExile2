# Local trial expeditions

## Activation and evidence

Use the [campaign and challenge settings](poe2-trial-routes.md#setup) in an isolated
profile. Add `Game_POE2_TRIAL_EXPEDITIONS=1`. Leaving it unset keeps the earlier
routes. Use the same mode throughout an attempt. Only use pilot characters.
No client file, authentication setting or save schema change is required.

The [Sekhemas room overview](https://www.poe2wiki.net/wiki/Trial_of_the_Sekhemas)
describes four floors of eight rooms and five challenge types. The
[Chimeral token](https://www.poe2wiki.net/wiki/Chimeral_Inscribed_Ultimatum) has
four rounds. The [Chaos overview](https://www.poe2wiki.net/wiki/The_Trial_of_Chaos)
describes survival and retrieval. These pages describe gameplay. Their contents
cannot identify a specific client packet or verify a 1.0.1 server implementation.

For legacy characters with a quest key and held flag out of sync, use
`/trial recover` at G2_13 or G3_10_Airlock. Only an unspent key is eligible.
This reconciles the held flag with the main bag. Conflicting storage blocks
the repair. If the item is missing, obtain it by beating its campaign boss again.
The same command can restore a missing device-used flag with an existing point
award, qualified class, clear and consumed key. It cannot create missing points.
With trial routes active, quest flags and passives also use the session-checked
save queue outside trial areas to prevent earlier writes from overtaking a transfer.

## Sekhemas

* Use the quest Barya at the relic device. Leave space for the introductory 1x2
  relic. Identified ordinary magic relics are fitted in bag order at entry, using
  the unlocked altar cells. The [relic overview](https://www.poe2wiki.net/wiki/Relic)
  describes the game system. Automatic packing and local drops are substitutes.
  Of 138 local ordinary affix tiers, 89 have the modeled effect, 46 a partial
  effect, and three incoming critical-hit tiers can only be stored. Two rows have
  zero roll weight. Native altar management is unavailable. See the separate
  rematch rules below for unique relics.
* Use `/sekhemas boon` to review the optional local pairs and pledges. Select
  one using `/sekhemas boon N`. Other effects arrive from the path, shrine,
  merchant or conversions. The 38 boons and 48 afflictions include 47 partial
  effects. One affliction that changes light and the minimap is unavailable.
  Three pledges have their local effects and one is partial. Linked states are
  not additional choices. The selected effects, honour, wallet and equipped
  relics transfer from the two sentinels to Ashar during a direct live transfer.
  If the gateway restarts during that transfer, restart at the twins with the ticket preserved.
* Each floor uses seven generated rooms, followed by its own guardian room.
  Use `/trial status` for the current objective. `/trial next` requests a normal
  click toward it. Repeat to cover long paths. It cannot grant credit.
* The fixed sequence starts with the hourglass. Reach the lever, survive for
  30 seconds and kill rare guards for time credit. In the escape room reach
  each crystal in sequence. The timer starts at 35 seconds and each crystal
  adds 15. Kill ritual casters, activate the chalice and defeat its guards,
  then visit the gauntlet levers and exit in sequence. Another hourglass
  and ritual lead to the floor boss. Time limits, guard counts, proximity
  triggers and automatic room transitions are local rules.
* With `Game_POE2_TRIAL_PATHS=1`, the first room is fixed. The remaining
  six are shuffled per floor. Use `/trial route` for a preview, then
  `/trial left` or `/trial right` when resting. Use left at the last door
  or when only one route is offered. The route seed is independent of the
  terrain seed. Set `Game_POE2_TRIAL_PATH_SEED` to an unsigned integer
  to reproduce route generation. Risk previews can be concealed. Trap
  markers in the private terrain drive a local warning and damage pulse.
* Use `/sekhemas market` for balances and the current offer. Rest before
  leaving a completed room to use its merchant, shrine or cache. Use
  `/sekhemas shop`, `/sekhemas buy N`, `/sekhemas reroll`, or
  `/sekhemas shrine` when eligible. Fixed routes advance automatically.
  The boss reward room also has a merchant and caches. `/sekhemas forge`
  previews a conversion. `/sekhemas forge all` spends the **entire**
  water balance, including any remainder. `/sekhemas chest` lists the
  offers. Use `/sekhemas chest bronze 1`, or replace the tier with silver
  or gold and select a listed index. Leave inventory space and claim
  rewards before exiting. Stored receipts keep a paid item from being
  granted twice. Wallet balances are held in the gateway process.
  Room offers, water, exchange rates, traps and chest contents are local
  approximations. Native choice, merchant, shrine and cache UI are absent.
* On the first floor the last room retains the challenge mode's guardian
  preparation. Use `/sekhemas status` or `/trial leave`. Only a qualified kill
  followed by an altar interaction can open the choice. Pick up the relic drop
  before leaving. The altar can be revisited after cancelling the choice.

### Rejoining an interrupted expedition

Use `/trial` or `/试炼` for context-sensitive hints. The same server checks apply
to `/试炼 地图`, `/试炼 左`, `/试炼 右`, `/试炼 商店`, `/试炼 购买 1` and
`/试炼 宝箱 铜 1`. These commands use the existing chat handler. Native room
selection, merchant windows and treasure chest interactions remain unverified.

Reconnect as the same character on the same running gateway. Return to the
relic device in G2_13 and click it or use `/trial resume` (`/试炼 继续`).
`/trial abandon` discards the pending attempt. An unfinished room restarts
at its entry, including timers and surviving or defeated guardians. Honour
lost, effects, route choices, water, keys, used offers and item receipts carry
over. Previously rewarded guards cannot pay out again. A cleared boss room
resumes at its reward landing. Final points still require the normal altar or
portal checks. Character death, zero honour after revival checks, explicit
abandonment and gateway shutdown end the checkpoint. Ordinary progression
passes are spent on a successful claim. Paid rematches spend their pass on entry.

### Zarokh rematches and unique relics

The following local rules apply after earning all eight points. Kill a rare
or unique enemy in a level 75+ non-trial area to receive one non-stacking
rematch pass. A level 80+ kill upgrades the pass and sets this fourth-floor
instance and monsters to level 80. No rematch grants additional points.
Use `/trial repeat` in G2_13 for a plain rematch. To apply one identified
[unique relic](https://www.poe2wiki.net/wiki/Unique_relic) from the main bag,
use `/trial relic`, then `/trial relic N`. Review the cost before sending
`/trial confirm N` within 45 seconds. Use `/trial cancel` to cancel. The
pass and relic are consumed together when the generated floor validates the
entry, the same bag slot, required properties and its reward.

| N | Relic | Effect | Reward |
|---|---|---|---|
| 1 | The Burden of Leadership | Hides room previews on branching routes | One of three Sekhema's Resolve variants |
| 2 | The Changing Seasons | No honour recovery | Sandstorm Visage |
| 3 | The Desperate Alliance | Zarokh deals double damage and takes one quarter | [Against the Darkness](https://poe2db.tw/Against_the_Darkness) with two random modifiers |
| 4 | The Last Flame | Level 80 required, maximum one honour, bypasses supported absorption effects | Temporalis |
| 5 | The Peacemaker's Draught | Zero armour, evasion and energy shield | A local rematch pass in place of a Djinn Barya |

A successful fourth-floor kill also rolls an eligible unique relic if its
items are in the catalog. Weights and local pass rules are experimental.
The jewel's generation and saved modifiers do not verify passive-tree socket
effects. If the bag is full, clear space and use `/trial loot` before leaving.
`/trial forfeit` explicitly discards pending items. Shutting down the gateway
also loses unclaimed items and an active rematch. Use disposable saves.

## Optional native selector experiment

Additionally set `Game_POE2_OPEN_SCREENS=1` and
`Game_POE2_TRIAL_NATIVE_SELECTOR=1` only for a disposable client test.
The screen switch also enables other supported NPC screens. On a qualified click
the server requests the existing AscendancyClassSelectorWindow with the generic
default arguments. The known paid change parameter is not used. The initial
parameter and native cancellation path remain unconfirmed. A unit test verifies
the request, first-choice handler, cancellation by command, proximity and the
second interaction to claim. This leaves native rendering and input unverified.
The numbered fallback and `/trial cancel` remain available.

## Chaos

Select one of three offered modifiers with `/chaos N` before each round. Use
`/chaos status` or `/chaos abandon`. The final round adds a sixth potential
modifier that periodically costs life. Clear the guards, survive three waves
over 90 seconds, then carry a core from the stone chest to the marked landing
three times. Finish one of the three guardians. Use the chest to collect a
single Vaal Orb. A full bag leaves the claim pending. Use `/chaos return`
and the portal to collect the point award. A character can return for a pending
orb. The encounter uses anchors in G3_10, local enemies, modifiers and payouts.
The full separate native chambers and longer endgame trials are absent.

## Higher admissions

The [ascension tier table](https://www.poe2wiki.net/wiki/Ascension_Trials)
lists Barya area thresholds of 22, 45, 60 and 75. Treat these as token tiers.
The first clear uses 45, 60 and 75 for the three higher areas. These
fixed levels do not reproduce every possible token or difficulty curve.

With four points and a confirmed class, kill a rare or unique monster in a
qualifying area of level 60 or higher. After six points the threshold is 75.
An active map run supplies its actual level. The server stores one private
non-tradeable pass per pending tier. The normal client quest rows omit these
markers. The pass remains through failure and is spent in the same snapshot
as the corresponding point award. The first pass covers both sentinels and
Ashar. The second covers Zarokh. This earning rule and the campaign order
are specific to this server. A tradeable Barya, random ticket drops and the
parallel upper Chaos route are outside this implementation.

## Ascendancy skill grants

See [Extended skill grants and drops](poe2-trial-extensions.md) for the additional supported grants and item tables.

Enable `Game_POE2_PASSIVE_RULES=1`, `Game_POE2_ASCENDANCY=1` and
`Game_POE2_ASCENDANCY_SKILLS=1`. The server reads the optional
`grantedSkill` from the existing passive data. Without a recognized grant
and matching gem level data, no skill is created. `/ascskills` reports
active and pending grants for the current allocation. Use the bar for
manual skills. Automatic effects do not occupy socket slots. The level
uses the character requirements in the skill table, capped at 20. These
match the [hound level table](https://www.poe2wiki.net/wiki/Summon_Infernal_Hound).
The separate grantLevel values have different thresholds at high level.
Native support sockets on the granted skills are outside this local path.

* Chronomancer gets [Time Freeze](https://www.poe2wiki.net/wiki/Time_Freeze),
  [Temporal Rift](https://www.poe2wiki.net/wiki/Temporal_Rift),
  [Inevitable Agony](https://www.poe2wiki.net/wiki/Inevitable_Agony) and Time Snap.
  Time stop is separate from cold freeze. Rewind cannot cross room transfers.
* Warbringer has a Jade guard. Blood Mage gets automatic
  [Life Remnants](https://www.poe2wiki.net/wiki/Life_Remnants) with local
  proximity pickup and Exsanguinate using the existing chaining spell path.
  The full corrupted blood behavior and visible globes are unverified.
* Infernalist uses the existing hound minion and requires its monster template.
  Keep `Game_POE2_BOSSES=1` as in the trial profile. The staged hound
  requires the existing Preload component handling from that switch.
  Witchhunter gains [Sorcery Ward](https://www.poe2wiki.net/wiki/Sorcery_Ward)
  for typed elemental hits. Invoker can [Meditate](https://www.poe2wiki.net/wiki/Meditate)
  to overcharge energy shield. Stormweaver can trigger
  [Elemental Storm](https://www.poe2wiki.net/wiki/Elemental_Storm) on a
  typed elemental critical hit. The local storm uses base element rolls and
  the server hit pipeline. Full support interactions are unverified.

These are experimental server behaviors. The tests exercise the bar, refund,
weapon swap, effect state and resource changes. Client binding, visuals,
and the rest of the ascendancy passives still need separate validation.
Use the same data profile for all components. No skill items are added.

## Regression checks

Run the [unfiltered suites](poe2-trial-routes.md#checks) with and without
matching private data. Check the timed room failure, guard retirement, wrong
character and missing altar cases, single-use tickets, full bag and re-entry.
For client acceptance also check each room's collision, markers, native choice
and cancel, reward pickup, correct return position and save reload.
