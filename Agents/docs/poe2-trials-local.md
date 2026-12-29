# Local trial routes on the 1.0.1 Gateway

These encounters are opt-in on Steam build 27643583. Keep the Gateway and
Auth on the same revision. Regenerate the quest objects and later-act monster
varieties with the matching data tools to include the devices and room guards.
The Gateway commits a key hand-in, class choice or point claim using the ordered
`set_trial` character write. The upstream passive tree remains responsible for
class variants, refunds, skill effects and spending points.

## Configuration

Enable later acts, quest objects, bosses, ascendancy, passive rules and server
level generation. Leave `Game_POE2_CAMPAIGN_EXITS` unset or set it to `1`.
The four switches below enable the local routes and each successive layer.

| Switch | Effect when set to `1` |
| --- | --- |
| `Game_POE2_TRIALS` | Serve the trial areas, lobby gates and reward devices. |
| `Game_POE2_TRIAL_CHALLENGES` | Run the combat challenges and enable higher floors. |
| `Game_POE2_TRIAL_EXPEDITIONS` | Enable rooms, relics, markets, higher tickets and saved Sekhemas checkpoints. |
| `Game_POE2_TRIAL_PATHS` | Offer branching room choices. |

`Game_POE2_TRIAL_NATIVE_SELECTOR=1` is experimental and additionally requires
open screens. The local `/trial` menu remains available. A number can select
a class only while the earned first choice is pending near the altar.
`/trial cancel` closes the choice without claiming points. A subsequent use
of the device claims the reward once.

On completing the local Chaos expedition, the Vaal stone chest claims the orb
and any earned second pair of points together. The exit can still claim the
points independently. A full inventory leaves the orb in the treasury, where
`/chaos reward` returns you until it is taken. `/chaos return` returns to the
entrance. Clearing Chaos before Sekhemas never substitutes for the first pair.

## Save boundaries

* In G2_13, use `/trial resume` or the altar after a disconnect or a server
  restart. The optional character checkpoint stores the route, cleared rooms,
  honour, relic totals, effects, water, keys, market and outstanding rewards.
  The current fight or objective restarts. Confirm a new rematch again if the
  Gateway restarted before it spent your pass. Chaos room progress stays
  session-only. Committed flags, items, points and class persist.
* A save from before this feature has no checkpoint. The server rejects an
  invalid checkpoint or one without the matching character and ticket state.
  `/trial abandon` ends the current attempt and removes its checkpoint.
* `/trial recover` in the appropriate lobby repairs a held flag from the
  carried quest item. This works with the base trial switch, even without
  challenges or expeditions. It cannot create a missing ticket or award points.
* If a legacy character retained the class confirmation flag but lost the
  class before claiming its first points, revisit the first altar. Recovery
  requires the floor clear and consumed key, with no conflicting held flag
  or allocated ascendancy nodes. Choose the class explicitly, then use the
  altar again for the normal claim.

## With trials off

The ordinary quest rules still count both unspent quest keys in the backpack
or on the cursor when a character rejoins. An old trial flag does not block
the `/ascendancy` test command or change how the native choice works. The Gateway
omits the nine trial devices and hazards even with a newly generated quest
catalogue. With trials on, the server reserves the keys for lobby recovery
and the first class choice for a cleared floor across all campaign areas.

## Verification

The trial tests cover admission and failed attempts, competing or repeated
claims, saved choices, reconnects, temporary effects, and JSON and SQLite
write failures. The staged tests also require the matching server tables and
client data. Room planning and difficulty include local approximations.
Client presentation, native cancellation and complete live playthroughs
require separate in-game checks.
