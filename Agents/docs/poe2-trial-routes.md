# Experimental campaign trial routes

The two opt-in local routes share the normal character tree, inventory, quest flags,
combat, terrain and saved characters. [BUILD-05](poe2-trial-altar.md) remains open.
The native first selector, challenge windows and room synchronization with a live client
are unverified. The challenge sequence and numerical tuning below are local rules.

## Setup

Use a disposable character in a separate generated-level profile. Use matching Auth,
Gateway, Core, Data and Storage builds. The Gateway sends a new internal save operation
to Auth. Neither the database schema nor a client file needs to change.

* Enable `Game_POE2_TRIALS=1` for the two campaign encounters. Leave this unset to
  disable the routes. The Gateway also requires `Game_POE2_LATER_ACTS`,
  `Game_POE2_CAMPAIGN_EXITS`, `Game_POE2_QUEST_OBJECTS`, `Game_POE2_BOSSES`,
  `Game_POE2_PASSIVE_RULES` and `Game_POE2_ASCENDANCY` set to 1. The tested
  configuration also uses `Game_POE2_SERVER_LEVELS=1` and `Game_POE2_MONSTER_SKILLS=1`.
* Add `Game_POE2_TRIAL_CHALLENGES=1` to enable honour, objectives, modifier selection
  and the upper floors. This flag alone cannot activate the trial routes.
* With both enabled, an additional [expedition mode](poe2-trial-expeditions.md)
  replaces the single-room and three-boss rules below. It also offers an isolated
  selector experiment. All trial switches default to off. Keep both listeners on loopback.

## Trial of the Sekhemas

Take Balbala's quest Barya to the G2_13 relic device. Its two forms depend on the
introduction flags. Follow Sanctum_1_Foyer_1 to the first boss room. Only the guardian
in the designated trial slot can qualify. Defeating the same variety in Geode does
not count. If you need to return from the isolated first arena use `/trial leave`.

With challenges enabled, select one objective within ten seconds of entry.
During this choice period the player is protected. When the timer expires the first
option starts. The boss cannot be killed until the objective succeeds.

| Command | Effect |
| --- | --- |
| `/sekhemas 1` | Stay within 128 cells of the centre for 12 seconds. Honour damage increases by 25% during this objective. |
| `/sekhemas 2` | Reach within 16 cells of the centre within 25 seconds. Lose 1% of maximum honour per second while approaching. |
| `/sekhemas ward` | Protect honour from the next hit after completing the objective. |
| `/sekhemas spring` | Recover 30% of maximum honour after completing the objective. |
| `/sekhemas status` | Show current progress. |
| `/sekhemas abandon` | Fail this attempt and retain the key. Use `/trial leave` to return. |

Only one boon can be chosen. Honour starts at maximum life plus maximum energy shield.
Carrying a standard Sanctum relic in the main inventory adds 10% once. Extra copies
do not stack and special relics do not qualify. Shielded damage and damaging ground
can deplete honour. Death, zero honour and abandoning a live attempt give no credit.

Defeat Rattlecage to spend the key and reach the altar. Interact to see the eligible
choices. Use the displayed `/trial N` while nearby, then interact again for two points.
`/trial cancel` closes the pending choice without losing the clear. A new interaction
is required after cancellation or reconnect. An earlier test class requires confirming
the same eligible class. The prompt does not assume an undocumented window argument.

## Trial of Chaos

Pick up the quest Inscribed Ultimatum from the campaign Chimera in G3_5. Follow
G3_10_Airlock into G3_10. A held flag alone cannot replace the item. The entrance
chamber hosts Chetza, Bahlak and Uxmal in order. One boss wakes at a time.

With challenges enabled, choose one modifier from the three displayed before each
fight. Selections carry forward, and a used number is removed from later offers.
Use `/chaos status` to see current risks and `/chaos abandon` to retire.

| Command | First available | Effect |
| --- | --- | --- |
| `/chaos 1` | Round 1 | Active boss hit damage increases by 25%. |
| `/chaos 2` | Round 1 | Active boss takes 20% less ordinary damage. |
| `/chaos 3` | Round 1 | Seven damaging boss hits across rounds cause failure. |
| `/chaos 4` | Round 2 | Finish each remaining fight in under 120 seconds. |
| `/chaos 5` | Round 3 | Stay within 60 cells of the boss spawn. Return within 5 seconds if outside. |

The final kill spends the quest key. Leave through the portal to claim the second
pair of points. Finishing Chaos first preserves a pending reward. Return after
collecting the first pair. Failure retains the key, and a new attempt starts at
round one. This route does not activate the separate Trialmaster arena.

## Additional floor challenges

After both campaign awards, return to the G2_13 device with an eligible earned class.
This local route requires no new key. It validates the expected earlier devices and
point flags and checks the live room roster again. No lobby interaction grants points.

1. Defeat both sentinels on Sanctum_2 in either order, then use the portal to Sanctum_3.
2. Defeat Ashar and use the floor portal to reach six points.
3. Return to the device for Sanctum_4. Defeat Zarokh and use the portal to reach eight.

The later altar objects are absent from the staged quest object catalogue.
These awards use a verified server encounter followed by the floor portal.
The third and fourth awards use separate two-point flags. Leaving a challenge via
`/trial leave` abandons it. Failed or incomplete upper-floor runs must be retried.
The first floor's honour system is confined to its encounter.

## Persistence and limitations

Each critical interaction writes one character snapshot. These include key pickup,
key hand-in with completion flags, class choice and point awards. The Gateway waits
for writes before transfer. Stale sessions cannot submit a trial snapshot. Failure of
a write blocks subsequent writes and the transfer. A missing acknowledgement requires
reloading to see whether the complete transaction committed. Separate interactions
remain separate commits.

The full room network, native UI, exact relic affixes, blessings and afflictions,
room scripts, offering and reward chests, authentic level scaling and endgame
admission requirements are outside the base and challenge modes. Server tests do not demonstrate
that a live client can draw or play the chosen room.

## Checks

Use the [local test setup](poe2-1.0.md#run-the-clearfell-route) and matching private
stage. Without the private stage the real terrain checks are skipped.

```powershell
dotnet build GameServer.slnx -c Release
dotnet test GameServer.slnx -c Release --no-build --filter 'FullyQualifiedName~Trial|FullyQualifiedName~Sekhemas|FullyQualifiedName~PassiveRulesPoe2Tests'
dotnet test GameServer.slnx -c Release --no-build
```
