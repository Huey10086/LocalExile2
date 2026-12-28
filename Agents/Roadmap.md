# LocalExile2 · PoE2 feature roadmap

[Open the interactive tracker](https://ehco.github.io/LocalExile2/) · [Pick up a task with an AI](roadmap/START.md) · [What works today](Status.md) · [Build and test](GettingStarted.md)

The goal is a reproducible local PoE2 1.0.1 session on the [frozen client build](ClientBuild.md). A character should be able to finish an encounter, claim the reward, move to another zone and come back with the right inventory, build and progress. The milestones below define what contributors can demonstrate at each step.

## Milestones

| Stage | What to demonstrate | Start here |
|---|---|---|
| 1 · Reliable sessions | Check the installed build, select the right character and retain gold, gear and cursor items across reconnects, failed writes and full bags. | [Build check](https://ehco.github.io/LocalExile2/#CLIENT-03) · [Save order](https://ehco.github.io/LocalExile2/#SAVE-02) · [Full bag](https://ehco.github.io/LocalExile2/#ITEM-01) |
| 2 · First playable route | Start before the Miller encounter, earn Renly’s reward once, reach the Grelwood on several seeds and return through the right instance. Repeat in a local session. | [Start area](https://ehco.github.io/LocalExile2/#QUEST-01) · [Generation](https://ehco.github.io/LocalExile2/#WORLD-01) · [Live route](https://ehco.github.io/LocalExile2/#WORLD-02) |
| 3 · Combat and character builds | Compare hit timing, converted damage and Spirit before and after equipment changes. Test weapon-set passives and confirm that Echo’s Reflection uses the copied attack. | [Reflection](https://ehco.github.io/LocalExile2/#SKILL-01) · [Damage](https://ehco.github.io/LocalExile2/#COMBAT-01) · [Weapon sets](https://ehco.github.io/LocalExile2/#BUILD-01) |
| 4 · Campaign progression | Verify distinct boss credit, quest hand-ins, checkpoints, zone transitions and access to later acts. Recheck the endgame unlock after rejoining. | [Red Vale](https://ehco.github.io/LocalExile2/#BOSS-01) · [Caravan](https://ehco.github.io/LocalExile2/#WORLD-06) · [Hub unlock](https://ehco.github.io/LocalExile2/#QUEST-10) |
| 5 · Economy and endgame | Preserve value through crafting, partial stacks, vendor trades and stash moves. Run a waystone and verify objective credit, portals and Atlas recovery. | [Salvage](https://ehco.github.io/LocalExile2/#ITEM-02) · [Sale quote](https://ehco.github.io/LocalExile2/#TRADE-03) · [Atlas](https://ehco.github.io/LocalExile2/#ATLAS) |
| 6 · Release evidence | Publish build-specific results for simulated and live sessions. Include known gaps and explicitly mark anything untested. | [Compatibility matrix](https://ehco.github.io/LocalExile2/#CLIENT-06) |

## Using the list

Areas can proceed in parallel. Each task’s `needs` field lists the actual prerequisites. **P0** covers data loss, build compatibility and first-route blockers. **P1** fills gameplay and reliability gaps. **P2** extends coverage and optional features.

**Implementation** tasks describe a specific change. **Regression** tasks ask for a repeatable check and a fix if it reproduces a problem. **Investigation** tasks require evidence before changing behavior. **Live check** tasks require an authorized local playtest. A passing server simulation alone cannot complete a live check.

Select an ID for the evidence, work, acceptance criteria, files and focused test. The [task list on main](roadmap/tasks.json) records completion and proof. The tracker reads open claims and pull requests directly from GitHub. A closed issue alone does not mark a task complete. Historical archive-dependent test counts have no bearing on these milestones.

## Task index

### [Saves & recovery](https://ehco.github.io/LocalExile2/#SAVE)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [SAVE-01](https://ehco.github.io/LocalExile2/#SAVE-01) | P0 | Live check | Recover a held stack across a full-backpack reconnect | — |
| [SAVE-02](https://ehco.github.io/LocalExile2/#SAVE-02) | P0 | Regression | Order inventory writes through error and transfer paths | — |
| [SAVE-03](https://ehco.github.io/LocalExile2/#SAVE-03) | P0 | Implementation | Keep purchased items and gold in one durable transaction | SAVE-02 |
| [SAVE-04](https://ehco.github.io/LocalExile2/#SAVE-04) | P0 | Implementation | Preserve saved uniques when the catalogue is incomplete | — |
| [SAVE-05](https://ehco.github.io/LocalExile2/#SAVE-05) | P0 | Implementation | Keep nested jewels recoverable across missing item data | SAVE-04 |
| [SAVE-06](https://ehco.github.io/LocalExile2/#SAVE-06) | P1 | Regression | Restore unsold items when both cursor and bag are occupied | — |
| [SAVE-07](https://ehco.github.io/LocalExile2/#SAVE-07) | P1 | Regression | Keep the active weapon set synchronized on rejoin | — |
| [SAVE-08](https://ehco.github.io/LocalExile2/#SAVE-08) | P1 | Investigation | Isolate shared stash updates across overlapping local sessions | SAVE-02 |
| [SAVE-09](https://ehco.github.io/LocalExile2/#SAVE-09) | P0 | Regression | Order cursor and stash writes on the normal path | — |
| [SAVE-10](https://ehco.github.io/LocalExile2/#SAVE-10) | P0 | Regression | Keep an earlier session from undoing a vendor payment | SAVE-03, SAVE-08 |
| [SAVE-11](https://ehco.github.io/LocalExile2/#SAVE-11) | P0 | Regression | Protect quest, waypoint and build saves across overlapping sessions | SAVE-08, SAVE-10 |
| [SAVE-12](https://ehco.github.io/LocalExile2/#SAVE-12) | P1 | Regression | Keep the latest weapon set across overlapping sessions | SAVE-07, SAVE-10 |
| [SAVE-13](https://ehco.github.io/LocalExile2/#SAVE-13) | P1 | Regression | Recover the backup sequence after an interrupted replacement | — |
| [SAVE-14](https://ehco.github.io/LocalExile2/#SAVE-14) | P1 | Regression | Refresh a previously held backup on the next write | SAVE-13 |
| [SAVE-15](https://ehco.github.io/LocalExile2/#SAVE-15) | P1 | Regression | Read across two consecutive atomic save replacements | — |
| [SAVE-16](https://ehco.github.io/LocalExile2/#SAVE-16) | P1 | Investigation | Distinguish empty, null and missing account stores | — |
| [SAVE-17](https://ehco.github.io/LocalExile2/#SAVE-17) | P1 | Investigation | Inspect account state after a failed file replacement | — |
| [SAVE-18](https://ehco.github.io/LocalExile2/#SAVE-18) | P1 | Regression | Resume a partially populated account import by record ID | — |
| [SAVE-19](https://ehco.github.io/LocalExile2/#SAVE-19) | P1 | Regression | Keep a completed import final if archival rename fails | SAVE-18 |
| [SAVE-20](https://ehco.github.io/LocalExile2/#SAVE-20) | P1 | Regression | Roll back a conflicting record late in account import | SAVE-18 |
| [SAVE-21](https://ehco.github.io/LocalExile2/#SAVE-21) | P1 | Regression | Restore both character records after a cancelled deletion | — |
| [SAVE-22](https://ehco.github.io/LocalExile2/#SAVE-22) | P1 | Regression | Ignore a late update after character name reuse | SAVE-21 |
| [SAVE-23](https://ehco.github.io/LocalExile2/#SAVE-23) | P1 | Regression | Keep identically numbered stash tabs separate by account | — |
| [SAVE-24](https://ehco.github.io/LocalExile2/#SAVE-24) | P1 | Regression | Undo a stash header and several tab updates together | SAVE-23 |
| [SAVE-25](https://ehco.github.io/LocalExile2/#SAVE-25) | P1 | Regression | Reverse nested in-memory changes on outer rollback | — |
| [SAVE-26](https://ehco.github.io/LocalExile2/#SAVE-26) | P1 | Regression | Continue restoring memory when an undo callback throws | SAVE-25 |
| [SAVE-27](https://ehco.github.io/LocalExile2/#SAVE-27) | P1 | Regression | Check visibility of an uncommitted save from a second reader | — |
| [SAVE-28](https://ehco.github.io/LocalExile2/#SAVE-28) | P1 | Regression | Drain remaining sessions after one handler faults | — |
| [SAVE-29](https://ehco.github.io/LocalExile2/#SAVE-29) | P1 | Regression | Retry shutdown after a timed-out save completes | — |
| [SAVE-30](https://ehco.github.io/LocalExile2/#SAVE-30) | P1 | Regression | Count only pending handlers in a shutdown timeout | SAVE-28 |
| [SAVE-31](https://ehco.github.io/LocalExile2/#SAVE-31) | P1 | Regression | Keep a failed save isolated from another character’s queue | SAVE-02 |
| [SAVE-32](https://ehco.github.io/LocalExile2/#SAVE-32) | P1 | Regression | Freeze queued inventory snapshots before the caller edits its lists | SAVE-09 |
| [SAVE-33](https://ehco.github.io/LocalExile2/#SAVE-33) | P1 | Regression | Play a Hardcore death from the last hit to the character list | — |

### [Items & crafting](https://ehco.github.io/LocalExile2/#ITEM)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [ITEM-01](https://ehco.github.io/LocalExile2/#ITEM-01) | P0 | Regression | Preserve a ground stack when the backpack is full | — |
| [ITEM-02](https://ehco.github.io/LocalExile2/#ITEM-02) | P0 | Implementation | Pay the entire salvage reward or keep the gear | — |
| [ITEM-03](https://ehco.github.io/LocalExile2/#ITEM-03) | P1 | Investigation | Carry item level through a successful Orb of Chance | — |
| [ITEM-04](https://ehco.github.io/LocalExile2/#ITEM-04) | P1 | Implementation | Connect source restrictions to the unique drop pool | — |
| [ITEM-05](https://ehco.github.io/LocalExile2/#ITEM-05) | P1 | Live check | Validate quality gains by rarity and gear type | — |
| [ITEM-06](https://ehco.github.io/LocalExile2/#ITEM-06) | P1 | Regression | Distinguish unique augment permissions from socket effects | — |
| [ITEM-07](https://ehco.github.io/LocalExile2/#ITEM-07) | P2 | Investigation | Classify special essence effects before applying them | — |
| [ITEM-08](https://ehco.github.io/LocalExile2/#ITEM-08) | P2 | Live check | See the Hinekora’s Lock preview in the real client | — |
| [ITEM-09](https://ehco.github.io/LocalExile2/#ITEM-09) | P2 | Live check | Verify active omen feedback in the inventory | — |
| [ITEM-10](https://ehco.github.io/LocalExile2/#ITEM-10) | P0 | Regression | Keep a rolled jewel intact across a sword save | — |
| [ITEM-11](https://ehco.github.io/LocalExile2/#ITEM-11) | P1 | Regression | Redirect a pending chest opening to a second chest | — |
| [ITEM-12](https://ehco.github.io/LocalExile2/#ITEM-12) | P1 | Regression | Fill the backpack while walking to a drop | ITEM-01 |
| [ITEM-13](https://ehco.github.io/LocalExile2/#ITEM-13) | P1 | Regression | Round-trip a split stack through the ground | — |
| [ITEM-14](https://ehco.github.io/LocalExile2/#ITEM-14) | P2 | Investigation | Isolate seeded drop rolls from unrelated encounters | — |
| [ITEM-15](https://ehco.github.io/LocalExile2/#ITEM-15) | P1 | Investigation | Check Chaos when the replacement pool is empty | — |
| [ITEM-16](https://ehco.github.io/LocalExile2/#ITEM-16) | P1 | Regression | Charge currency only for an accepted craft | ITEM-15 |
| [ITEM-17](https://ehco.github.io/LocalExile2/#ITEM-17) | P1 | Investigation | Trace an annulment omen with one removable modifier | — |
| [ITEM-18](https://ehco.github.io/LocalExile2/#ITEM-18) | P1 | Regression | Keep rolled implicits stable through explicit rerolls | — |
| [ITEM-19](https://ehco.github.io/LocalExile2/#ITEM-19) | P1 | Regression | Restore overflow only into an adequate free footprint | — |
| [ITEM-20](https://ehco.github.io/LocalExile2/#ITEM-20) | P1 | Regression | Retry a socket move after the equipped sword changes | ITEM-10 |
| [ITEM-21](https://ehco.github.io/LocalExile2/#ITEM-21) | P1 | Regression | Swap differently sized armour with a crowded backpack | — |
| [ITEM-22](https://ehco.github.io/LocalExile2/#ITEM-22) | P1 | Investigation | Keep fractional salvage payouts consistent on refusal | ITEM-02 |
| [ITEM-23](https://ehco.github.io/LocalExile2/#ITEM-23) | P1 | Regression | Respect an explicit zero weight before a matching default | — |
| [ITEM-24](https://ehco.github.io/LocalExile2/#ITEM-24) | P1 | Regression | Select a modifier across a total larger than a signed 32-bit count | — |
| [ITEM-25](https://ehco.github.io/LocalExile2/#ITEM-25) | P1 | Regression | Release a blocked modifier family after its blocking affix is removed | — |
| [ITEM-26](https://ehco.github.io/LocalExile2/#ITEM-26) | P2 | Investigation | Rank tied modifier tiers with an ineligible higher tier | — |
| [ITEM-27](https://ehco.github.io/LocalExile2/#ITEM-27) | P1 | Regression | Avoid half a rare name when one word list has no matching entry | — |
| [ITEM-28](https://ehco.github.io/LocalExile2/#ITEM-28) | P1 | Regression | Apply an implicit affix-limit change during a rarity upgrade | — |
| [ITEM-29](https://ehco.github.io/LocalExile2/#ITEM-29) | P1 | Investigation | Intersect kind and family restrictions on a Regal upgrade | — |
| [ITEM-30](https://ehco.github.io/LocalExile2/#ITEM-30) | P1 | Regression | Rebuild the Exalted candidate pool between two additions | ITEM-25 |
| [ITEM-31](https://ehco.github.io/LocalExile2/#ITEM-31) | P1 | Regression | Retain a fracture when scouring removes the remaining modifiers | — |
| [ITEM-32](https://ehco.github.io/LocalExile2/#ITEM-32) | P1 | Regression | Skip a fractured roll inside a multi-stat Divine reroll | ITEM-31 |
| [ITEM-33](https://ehco.github.io/LocalExile2/#ITEM-33) | P1 | Investigation | Trace a Divine Orb redirected to implicit values | — |
| [ITEM-34](https://ehco.github.io/LocalExile2/#ITEM-34) | P1 | Regression | Round-trip the base defence roll of hybrid armour | — |
| [ITEM-35](https://ehco.github.io/LocalExile2/#ITEM-35) | P1 | Investigation | Trace which corruption outcomes the corruption omen excludes | — |
| [ITEM-36](https://ehco.github.io/LocalExile2/#ITEM-36) | P1 | Regression | Preserve a corruption enchantment beside native implicits | — |
| [ITEM-37](https://ehco.github.io/LocalExile2/#ITEM-37) | P1 | Regression | Refuse a mirror copy when the freed currency cell is too small | — |
| [ITEM-38](https://ehco.github.io/LocalExile2/#ITEM-38) | P1 | Regression | Keep mirrored socket contents independent of later changes to the original | ITEM-37 |
| [ITEM-39](https://ehco.github.io/LocalExile2/#ITEM-39) | P1 | Regression | Add the final augment socket without displacing occupied sockets | — |
| [ITEM-40](https://ehco.github.io/LocalExile2/#ITEM-40) | P1 | Investigation | Trace Jeweller’s Orb progression on a gem with existing supports | — |
| [ITEM-41](https://ehco.github.io/LocalExile2/#ITEM-41) | P1 | Investigation | Refresh equipped bonuses when an item is identified in place | — |
| [ITEM-42](https://ehco.github.io/LocalExile2/#ITEM-42) | P1 | Regression | Advance gamepad currency selection after the first stack empties | — |
| [ITEM-43](https://ehco.github.io/LocalExile2/#ITEM-43) | P1 | Investigation | Choose chest kinds by area | — |

### [World & travel](https://ehco.github.io/LocalExile2/#WORLD)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [WORLD-01](https://ehco.github.io/LocalExile2/#WORLD-01) | P0 | Regression | Exercise a second zone across multiple seeds | — |
| [WORLD-02](https://ehco.github.io/LocalExile2/#WORLD-02) | P0 | Live check | Verify Clearfell travel in a live 1.0 session | — |
| [WORLD-03](https://ehco.github.io/LocalExile2/#WORLD-03) | P0 | Regression | Keep town portals tied to the originating instance | — |
| [WORLD-04](https://ehco.github.io/LocalExile2/#WORLD-04) | P1 | Implementation | Distinguish boss checkpoints on the area map | — |
| [WORLD-05](https://ehco.github.io/LocalExile2/#WORLD-05) | P1 | Live check | Check both directions of the Ogham Manor stairs | — |
| [WORLD-06](https://ehco.github.io/LocalExile2/#WORLD-06) | P1 | Implementation | Align the Act 2 caravan ramps with collision | — |
| [WORLD-07](https://ehco.github.io/LocalExile2/#WORLD-07) | P1 | Investigation | Define Act 4 island access and return rules | — |
| [WORLD-08](https://ehco.github.io/LocalExile2/#WORLD-08) | P1 | Investigation | Recheck later-act generation failures on 1.0 | — |
| [WORLD-09](https://ehco.github.io/LocalExile2/#WORLD-09) | P1 | Implementation | Recover a waystone run with no reachable objective | — |
| [WORLD-10](https://ehco.github.io/LocalExile2/#WORLD-10) | P2 | Investigation | Connect a native Atlas selection to the server layout | — |
| [WORLD-11](https://ehco.github.io/LocalExile2/#WORLD-11) | P0 | Regression | Complete the seed-1 Clearfell round trip in simulation | — |
| [WORLD-12](https://ehco.github.io/LocalExile2/#WORLD-12) | P1 | Implementation | Ride the Ogham Manor lift to Count Geonor's arena | — |
| [WORLD-13](https://ehco.github.io/LocalExile2/#WORLD-13) | P1 | Investigation | Resolve saved checkpoint order after one marker disappears | — |
| [WORLD-14](https://ehco.github.io/LocalExile2/#WORLD-14) | P1 | Regression | Distinguish waypoint zero from the first lit checkpoint | — |
| [WORLD-15](https://ehco.github.io/LocalExile2/#WORLD-15) | P1 | Regression | Restore independent revive points in two areas | WORLD-13 |
| [WORLD-16](https://ehco.github.io/LocalExile2/#WORLD-16) | P1 | Regression | Start another lift ride after checkpoint interruption | WORLD-12 |
| [WORLD-17](https://ehco.github.io/LocalExile2/#WORLD-17) | P1 | Investigation | Resolve two exits reached during one movement update | — |
| [WORLD-18](https://ehco.github.io/LocalExile2/#WORLD-18) | P1 | Investigation | Separate return gate arming from a blocked move | — |
| [WORLD-19](https://ehco.github.io/LocalExile2/#WORLD-19) | P1 | Regression | Use the last portal scroll through competing inputs | WORLD-03 |
| [WORLD-20](https://ehco.github.io/LocalExile2/#WORLD-20) | P1 | Investigation | Trace death between portal payment and cast contact | WORLD-19 |
| [WORLD-21](https://ehco.github.io/LocalExile2/#WORLD-21) | P1 | Regression | Repeat a caravan stop selection during departure | WORLD-06 |
| [WORLD-22](https://ehco.github.io/LocalExile2/#WORLD-22) | P1 | Investigation | Compare blocked waypoint landings with different approach directions | — |
| [WORLD-23](https://ehco.github.io/LocalExile2/#WORLD-23) | P1 | Regression | Exclude hideouts with valid campaign topologies | — |
| [WORLD-24](https://ehco.github.io/LocalExile2/#WORLD-24) | P1 | Regression | Clamp later-area levels without changing area identity | — |
| [WORLD-25](https://ehco.github.io/LocalExile2/#WORLD-25) | P1 | Investigation | Trace a caravan stop with a missing area reference | — |
| [WORLD-26](https://ehco.github.io/LocalExile2/#WORLD-26) | P1 | Regression | Distinguish identical staircase filenames in separate room sets | WORLD-05 |
| [WORLD-27](https://ehco.github.io/LocalExile2/#WORLD-27) | P1 | Investigation | Resolve a room with disagreeing entrance destinations | — |
| [WORLD-28](https://ehco.github.io/LocalExile2/#WORLD-28) | P1 | Investigation | Check partial entrance descriptions against fallback room names | — |
| [WORLD-29](https://ehco.github.io/LocalExile2/#WORLD-29) | P1 | Regression | Preserve repeated point names across room sections | — |
| [WORLD-30](https://ehco.github.io/LocalExile2/#WORLD-30) | P1 | Regression | Isolate an ambiguous telepad from a valid pair | WORLD-29 |
| [WORLD-31](https://ehco.github.io/LocalExile2/#WORLD-31) | P1 | Regression | Keep lift destination labels independent across directions | WORLD-12 |
| [WORLD-32](https://ehco.github.io/LocalExile2/#WORLD-32) | P1 | Regression | Resolve transition labels inherited by sibling object types | — |
| [WORLD-33](https://ehco.github.io/LocalExile2/#WORLD-33) | P1 | Regression | Check league filtering through an intermediate object type | — |
| [WORLD-34](https://ehco.github.io/LocalExile2/#WORLD-34) | P1 | Investigation | Distinguish moved duplicates from reordered placements | — |
| [WORLD-35](https://ehco.github.io/LocalExile2/#WORLD-35) | P1 | Regression | Select the NPC from a tile containing multiple model records | — |
| [WORLD-36](https://ehco.github.io/LocalExile2/#WORLD-36) | P2 | Investigation | Check compass codes at axis and diagonal boundaries | — |
| [WORLD-37](https://ehco.github.io/LocalExile2/#WORLD-37) | P2 | Investigation | Trace direction selection with one free compass slot | — |
| [WORLD-38](https://ehco.github.io/LocalExile2/#WORLD-38) | P1 | Regression | Keep strict world map matching separate from wildcard fallback | — |
| [WORLD-39](https://ehco.github.io/LocalExile2/#WORLD-39) | P1 | Regression | Check feature draw counts at chance and placement boundaries | — |
| [WORLD-40](https://ehco.github.io/LocalExile2/#WORLD-40) | P2 | Investigation | Trace extra feature chance after a capped repeat sequence | WORLD-39 |
| [WORLD-41](https://ehco.github.io/LocalExile2/#WORLD-41) | P2 | Implementation | Bring monsters out of the tomb walls | — |
| [WORLD-42](https://ehco.github.io/LocalExile2/#WORLD-42) | P2 | Implementation | Place the exploding pigs of Ogham Village | — |
| [WORLD-43](https://ehco.github.io/LocalExile2/#WORLD-43) | P2 | Implementation | Release the small scarabs from their spawners | — |
| [WORLD-44](https://ehco.github.io/LocalExile2/#WORLD-44) | P2 | Investigation | Tell the four prison spawners apart | — |
| [WORLD-45](https://ehco.github.io/LocalExile2/#WORLD-45) | P1 | Implementation | Open the secret door in the mausoleum | — |
| [WORLD-46](https://ehco.github.io/LocalExile2/#WORLD-46) | P2 | Implementation | Trigger the totem walls below the Eye of Hinekora | — |
| [WORLD-47](https://ehco.github.io/LocalExile2/#WORLD-47) | P1 | Implementation | Make the waypoint on Makoru’s ship clickable from the pier | — |
| [WORLD-48](https://ehco.github.io/LocalExile2/#WORLD-48) | P1 | Implementation | Return to the ship from an island’s shore | — |
| [WORLD-49](https://ehco.github.io/LocalExile2/#WORLD-49) | P2 | Implementation | Put coffins and tile chests at their own height | — |
| [WORLD-50](https://ehco.github.io/LocalExile2/#WORLD-50) | P1 | Investigation | Find why some seeds of the Grelwood stop | — |
| [WORLD-51](https://ehco.github.io/LocalExile2/#WORLD-51) | P1 | Live check | Compare Act 1 layouts with the client beyond three seeds | — |

### [Campaign & quests](https://ehco.github.io/LocalExile2/#QUEST)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [QUEST-01](https://ehco.github.io/LocalExile2/#QUEST-01) | P0 | Implementation | Start fresh characters before the Miller fight | — |
| [QUEST-02](https://ehco.github.io/LocalExile2/#QUEST-02) | P0 | Regression | Retry Renly’s reward with a full backpack | — |
| [QUEST-03](https://ehco.github.io/LocalExile2/#QUEST-03) | P0 | Regression | Carry the Red Vale artifacts to the Tree of Souls | — |
| [QUEST-04](https://ehco.github.io/LocalExile2/#QUEST-04) | P0 | Live check | Verify the Fallen Hooded One on the 1.0 client | — |
| [QUEST-05](https://ehco.github.io/LocalExile2/#QUEST-05) | P1 | Implementation | Open the Grim Tangle roots at the quest cue | — |
| [QUEST-06](https://ehco.github.io/LocalExile2/#QUEST-06) | P1 | Regression | Trace the Act 1 finale into the Vastiri Outskirts | — |
| [QUEST-07](https://ehco.github.io/LocalExile2/#QUEST-07) | P1 | Implementation | Implement the missing Water Goddess quest interaction | — |
| [QUEST-08](https://ehco.github.io/LocalExile2/#QUEST-08) | P1 | Investigation | Trace the Halani Gates switches and progression | — |
| [QUEST-09](https://ehco.github.io/LocalExile2/#QUEST-09) | P1 | Regression | Validate the Act 3 quest handoff after Doryani | — |
| [QUEST-10](https://ehco.github.io/LocalExile2/#QUEST-10) | P1 | Investigation | Verify campaign completion unlocks the Ziggurat Refuge | — |
| [QUEST-11](https://ehco.github.io/LocalExile2/#QUEST-11) | P0 | Regression | Save the quest reward and its claim flag together | QUEST-02, SAVE-10, SAVE-11 |
| [QUEST-12](https://ehco.github.io/LocalExile2/#QUEST-12) | P1 | Regression | Redirect a pending conversation to another NPC | — |
| [QUEST-13](https://ehco.github.io/LocalExile2/#QUEST-13) | P1 | Investigation | Trace interrupted dialogue across a return to town | — |
| [QUEST-14](https://ehco.github.io/LocalExile2/#QUEST-14) | P1 | Regression | Reject a late continuation after the speaker changes state | QUEST-13 |
| [QUEST-15](https://ehco.github.io/LocalExile2/#QUEST-15) | P1 | Investigation | Isolate dialogue variants sharing one NPC identity | — |
| [QUEST-16](https://ehco.github.io/LocalExile2/#QUEST-16) | P1 | Regression | Read two story glyphs from neighbouring tiles | — |
| [QUEST-17](https://ehco.github.io/LocalExile2/#QUEST-17) | P1 | Investigation | Retire a pending Hooded One bark on release | — |
| [QUEST-18](https://ehco.github.io/LocalExile2/#QUEST-18) | P1 | Regression | Resolve a queued gate interaction after Renly moves | — |
| [QUEST-19](https://ehco.github.io/LocalExile2/#QUEST-19) | P1 | Investigation | Track the lute after opening the box without picking it up | — |
| [QUEST-20](https://ehco.github.io/LocalExile2/#QUEST-20) | P1 | Regression | Deliver the lute after moving it between inventory cells | QUEST-19 |
| [QUEST-21](https://ehco.github.io/LocalExile2/#QUEST-21) | P1 | Regression | Use a passive book while the tree is open | — |
| [QUEST-22](https://ehco.github.io/LocalExile2/#QUEST-22) | P1 | Regression | Invalidate a closed reward choice across different speakers | — |
| [QUEST-23](https://ehco.github.io/LocalExile2/#QUEST-23) | P1 | Regression | Approach the memorial gate with keys acquired in either order | — |
| [QUEST-24](https://ehco.github.io/LocalExile2/#QUEST-24) | P1 | Regression | Rebuild the arena gate after Lachlann’s death | — |
| [QUEST-25](https://ehco.github.io/LocalExile2/#QUEST-25) | P1 | Investigation | Rejoin while Leitis is leaving the execution site | — |
| [QUEST-26](https://ehco.github.io/LocalExile2/#QUEST-26) | P1 | Investigation | Restore Tree of Souls dialogue after a partial conversation | — |
| [QUEST-27](https://ehco.github.io/LocalExile2/#QUEST-27) | P1 | Regression | Repeat Una’s song request while the roots are opening | QUEST-05 |
| [QUEST-28](https://ehco.github.io/LocalExile2/#QUEST-28) | P1 | Regression | Retry the Flame Ruby hand-in after a disabled visit | — |
| [QUEST-29](https://ehco.github.io/LocalExile2/#QUEST-29) | P1 | Regression | Separate meeting Oswald from handing over the hammer | — |
| [QUEST-30](https://ehco.github.io/LocalExile2/#QUEST-30) | P1 | Investigation | Reconstruct implied quest flags from sparse hand-in saves | — |
| [QUEST-31](https://ehco.github.io/LocalExile2/#QUEST-31) | P1 | Regression | Separate caravan boarding from visiting a gated stop | — |
| [QUEST-32](https://ehco.github.io/LocalExile2/#QUEST-32) | P1 | Investigation | List the hazards in the Trial of Chaos rooms | — |
| [QUEST-33](https://ehco.github.io/LocalExile2/#QUEST-33) | P1 | Implementation | Take an Inscribed Ultimatum at the trial’s entrance | — |
| [QUEST-34](https://ehco.github.io/LocalExile2/#QUEST-34) | P1 | Investigation | Name the choices the Trialmaster offers | QUEST-32 |
| [QUEST-35](https://ehco.github.io/LocalExile2/#QUEST-35) | P2 | Investigation | Write the right boss into a ten-room trial key | — |

### [Skills & supports](https://ehco.github.io/LocalExile2/#SKILL)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [SKILL-01](https://ehco.github.io/LocalExile2/#SKILL-01) | P0 | Implementation | Time Reflection hits from the copied attack | — |
| [SKILL-02](https://ehco.github.io/LocalExile2/#SKILL-02) | P1 | Investigation | Check Reflection’s Cyclone channel lifecycle | — |
| [SKILL-03](https://ehco.github.io/LocalExile2/#SKILL-03) | P1 | Live check | Verify Echo support sockets in a local session | — |
| [SKILL-04](https://ehco.github.io/LocalExile2/#SKILL-04) | P1 | Implementation | Reject gem upgrades with missing level data | — |
| [SKILL-05](https://ehco.github.io/LocalExile2/#SKILL-05) | P1 | Investigation | Trace gem requirements through gear changes | — |
| [SKILL-06](https://ehco.github.io/LocalExile2/#SKILL-06) | P1 | Investigation | Inventory PoE2 skill dispatch coverage | — |
| [SKILL-07](https://ehco.github.io/LocalExile2/#SKILL-07) | P1 | Implementation | Apply pierce and chain supports to attack projectiles | — |
| [SKILL-08](https://ehco.github.io/LocalExile2/#SKILL-08) | P2 | Implementation | Resolve forked projectiles without repeated hits | SKILL-07 |
| [SKILL-09](https://ehco.github.io/LocalExile2/#SKILL-09) | P1 | Implementation | Apply support speed to projectile travel | — |
| [SKILL-10](https://ehco.github.io/LocalExile2/#SKILL-10) | P1 | Implementation | Apply minion supports per summoning skill | — |
| [SKILL-11](https://ehco.github.io/LocalExile2/#SKILL-11) | P1 | Implementation | Refresh minion definitions after a gem upgrade | — |
| [SKILL-12](https://ehco.github.io/LocalExile2/#SKILL-12) | P0 | Implementation | Reconcile Spirit reservations after gear changes | — |
| [SKILL-13](https://ehco.github.io/LocalExile2/#SKILL-13) | P0 | Regression | Grant Reflection from the identified Echo sword | — |
| [SKILL-14](https://ehco.github.io/LocalExile2/#SKILL-14) | P0 | Regression | Save a gem upgrade together with the uncut gem it spends | SKILL-04, SAVE-11 |
| [SKILL-15](https://ehco.github.io/LocalExile2/#SKILL-15) | P1 | Investigation | Trace a targeted Spark when its target dies before release | — |
| [SKILL-16](https://ehco.github.io/LocalExile2/#SKILL-16) | P1 | Regression | Bound projectile creation beside a diagonal wall | — |
| [SKILL-17](https://ehco.github.io/LocalExile2/#SKILL-17) | P1 | Investigation | Separate a piercing bolt’s final impact from its explosion | — |
| [SKILL-18](https://ehco.github.io/LocalExile2/#SKILL-18) | P1 | Regression | Sample delayed spell targets at detonation | — |
| [SKILL-19](https://ehco.github.io/LocalExile2/#SKILL-19) | P1 | Investigation | Resolve equal-distance Arc targets consistently | — |
| [SKILL-20](https://ehco.github.io/LocalExile2/#SKILL-20) | P1 | Regression | Handle an empty pulse between orb chains | SKILL-19 |
| [SKILL-21](https://ehco.github.io/LocalExile2/#SKILL-21) | P1 | Investigation | Re-enter a burning wall during an existing burn | — |
| [SKILL-22](https://ehco.github.io/LocalExile2/#SKILL-22) | P1 | Regression | Count storm pulses through a long update | — |
| [SKILL-23](https://ehco.github.io/LocalExile2/#SKILL-23) | P1 | Investigation | Trace simultaneous Contagion spread to one survivor | — |
| [SKILL-24](https://ehco.github.io/LocalExile2/#SKILL-24) | P1 | Investigation | Follow a bomb through target movement and death | — |
| [SKILL-25](https://ehco.github.io/LocalExile2/#SKILL-25) | P1 | Regression | End a channel when the next interval is unaffordable | — |
| [SKILL-26](https://ehco.github.io/LocalExile2/#SKILL-26) | P1 | Regression | Exclude over-level targets from a delayed curse | — |
| [SKILL-27](https://ehco.github.io/LocalExile2/#SKILL-27) | P1 | Regression | Keep a replacement curse after the old timer expires | SKILL-26 |
| [SKILL-28](https://ehco.github.io/LocalExile2/#SKILL-28) | P1 | Investigation | Measure fire damage when a curse lands during projectile flight | — |
| [SKILL-29](https://ehco.github.io/LocalExile2/#SKILL-29) | P1 | Regression | Prevent two summons from consuming the same corpse | — |
| [SKILL-30](https://ehco.github.io/LocalExile2/#SKILL-30) | P1 | Regression | Retarget a minion after its nearest enemy dies | — |
| [SKILL-31](https://ehco.github.io/LocalExile2/#SKILL-31) | P1 | Regression | Release monster aggro when a temporary minion expires | — |
| [SKILL-32](https://ehco.github.io/LocalExile2/#SKILL-32) | P1 | Investigation | Trace Bone Offering when the chosen skeleton disappears | — |
| [SKILL-33](https://ehco.github.io/LocalExile2/#SKILL-33) | P1 | Investigation | Measure Herald of Ash at the overkill threshold | — |
| [SKILL-34](https://ehco.github.io/LocalExile2/#SKILL-34) | P1 | Regression | Trace Infernal Cry through a refused attack | — |
| [SKILL-35](https://ehco.github.io/LocalExile2/#SKILL-35) | P1 | Live check | See the spears of Spearfield in a local session | — |
| [SKILL-36](https://ehco.github.io/LocalExile2/#SKILL-36) | P2 | Implementation | Let a spectre use one skill of its monster | — |
| [SKILL-37](https://ehco.github.io/LocalExile2/#SKILL-37) | P2 | Implementation | Give Manifest Weapon its attack by weapon type | — |
| [SKILL-38](https://ehco.github.io/LocalExile2/#SKILL-38) | P2 | Implementation | Overgrow plants that enter the player’s Presence | — |
| [SKILL-39](https://ehco.github.io/LocalExile2/#SKILL-39) | P2 | Implementation | Enter Blood Stance from a consumed Parry | — |

### [Combat & movement](https://ehco.github.io/LocalExile2/#COMBAT)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [COMBAT-01](https://ehco.github.io/LocalExile2/#COMBAT-01) | P0 | Implementation | Mitigate converted attack damage by type | — |
| [COMBAT-02](https://ehco.github.io/LocalExile2/#COMBAT-02) | P1 | Implementation | Respect linked accuracy modifiers on attacks | — |
| [COMBAT-03](https://ehco.github.io/LocalExile2/#COMBAT-03) | P1 | Regression | Test shield block and evasion in one encounter | — |
| [COMBAT-04](https://ehco.github.io/LocalExile2/#COMBAT-04) | P1 | Regression | Test leech across tick sizes and pool limits | — |
| [COMBAT-05](https://ehco.github.io/LocalExile2/#COMBAT-05) | P1 | Regression | Check held attacks across overlapping interruptions | — |
| [COMBAT-06](https://ehco.github.io/LocalExile2/#COMBAT-06) | P1 | Regression | Test crossbow reload and swap boundaries | — |
| [COMBAT-07](https://ehco.github.io/LocalExile2/#COMBAT-07) | P1 | Investigation | Measure walking speed during mobile attacks | — |
| [COMBAT-08](https://ehco.github.io/LocalExile2/#COMBAT-08) | P2 | Implementation | Resolve conditional dodge roll distance | — |
| [COMBAT-09](https://ehco.github.io/LocalExile2/#COMBAT-09) | P1 | Implementation | Preserve charge credit when an attack misses | — |
| [COMBAT-10](https://ehco.github.io/LocalExile2/#COMBAT-10) | P1 | Regression | Compare life recovery across uneven ticks | — |
| [COMBAT-11](https://ehco.github.io/LocalExile2/#COMBAT-11) | P1 | Investigation | Check a well refill during flask recovery | COMBAT-10 |
| [COMBAT-12](https://ehco.github.io/LocalExile2/#COMBAT-12) | P1 | Regression | Check charm reactivation at the expiry boundary | — |
| [COMBAT-13](https://ehco.github.io/LocalExile2/#COMBAT-13) | P1 | Regression | Measure resistance after a charm wears off | COMBAT-12 |
| [COMBAT-14](https://ehco.github.io/LocalExile2/#COMBAT-14) | P1 | Regression | Release movement while stunned | — |
| [COMBAT-15](https://ehco.github.io/LocalExile2/#COMBAT-15) | P1 | Investigation | Trace a parry cancelled before its end event | — |
| [COMBAT-16](https://ehco.github.io/LocalExile2/#COMBAT-16) | P1 | Regression | Separate buildup messages for simultaneous targets | — |
| [COMBAT-17](https://ehco.github.io/LocalExile2/#COMBAT-17) | P1 | Regression | Expire overlapping ground effects independently | — |
| [COMBAT-18](https://ehco.github.io/LocalExile2/#COMBAT-18) | P1 | Investigation | Measure damage while crossing a ground boundary | — |
| [COMBAT-19](https://ehco.github.io/LocalExile2/#COMBAT-19) | P1 | Regression | Release sprint on the transition tick | — |
| [COMBAT-20](https://ehco.github.io/LocalExile2/#COMBAT-20) | P1 | Regression | Replan a click after a steered roll near a wall | — |
| [COMBAT-21](https://ehco.github.io/LocalExile2/#COMBAT-21) | P1 | Investigation | Recheck mana when a queued cast becomes ready | — |
| [COMBAT-22](https://ehco.github.io/LocalExile2/#COMBAT-22) | P1 | Regression | Expire a queued use during a stun | — |
| [COMBAT-23](https://ehco.github.io/LocalExile2/#COMBAT-23) | P1 | Regression | Release a redirected click on a multi-leg path | — |
| [COMBAT-24](https://ehco.github.io/LocalExile2/#COMBAT-24) | P1 | Investigation | Check attack timing after removing the off hand | — |
| [COMBAT-25](https://ehco.github.io/LocalExile2/#COMBAT-25) | P1 | Investigation | Bound poison spread when two bursts share a victim | — |
| [COMBAT-26](https://ehco.github.io/LocalExile2/#COMBAT-26) | P1 | Investigation | Trace a gas cloud after its initial target dies | — |
| [COMBAT-27](https://ehco.github.io/LocalExile2/#COMBAT-27) | P1 | Regression | Award one kill for a cull and a pending hit | — |
| [COMBAT-28](https://ehco.github.io/LocalExile2/#COMBAT-28) | P1 | Regression | Cross several level thresholds in one kill | — |
| [COMBAT-29](https://ehco.github.io/LocalExile2/#COMBAT-29) | P1 | Regression | Apply the map death penalty once per death | — |
| [COMBAT-30](https://ehco.github.io/LocalExile2/#COMBAT-30) | P1 | Regression | Carry evasion surplus through a guaranteed hit | — |
| [COMBAT-31](https://ehco.github.io/LocalExile2/#COMBAT-31) | P1 | Investigation | Trace evasion across a mid-fight gear change | COMBAT-30 |
| [COMBAT-32](https://ehco.github.io/LocalExile2/#COMBAT-32) | P1 | Regression | Recompute resistance penalties on a level boundary crossing | — |
| [COMBAT-33](https://ehco.github.io/LocalExile2/#COMBAT-33) | P1 | Investigation | Measure penetration against overcapped resistance | — |
| [COMBAT-34](https://ehco.github.io/LocalExile2/#COMBAT-34) | P1 | Regression | Check armour at the physical reduction ceiling | — |
| [COMBAT-35](https://ehco.github.io/LocalExile2/#COMBAT-35) | P1 | Regression | Restart shield recharge after damage during recovery | — |
| [COMBAT-36](https://ehco.github.io/LocalExile2/#COMBAT-36) | P1 | Regression | Discard fractional life regeneration at full life | — |
| [COMBAT-37](https://ehco.github.io/LocalExile2/#COMBAT-37) | P1 | Investigation | Measure chill intensity separately from chill duration | — |
| [COMBAT-38](https://ehco.github.io/LocalExile2/#COMBAT-38) | P1 | Investigation | Resolve a large target straddling the inner edge of a ring | — |
| [COMBAT-39](https://ehco.github.io/LocalExile2/#COMBAT-39) | P1 | Regression | Sweep a sector across the angle wrap point | — |
| [COMBAT-40](https://ehco.github.io/LocalExile2/#COMBAT-40) | P1 | Regression | Check rectangular attacks against a diagonal end cap | — |
| [COMBAT-41](https://ehco.github.io/LocalExile2/#COMBAT-41) | P1 | Investigation | Determine how scaling moves an offset attack origin | — |
| [COMBAT-42](https://ehco.github.io/LocalExile2/#COMBAT-42) | P1 | Regression | Leave a wall slide when the obstruction ends | — |
| [COMBAT-43](https://ehco.github.io/LocalExile2/#COMBAT-43) | P1 | Regression | Restore collision after escaping an invalid start cell | — |
| [COMBAT-44](https://ehco.github.io/LocalExile2/#COMBAT-44) | P1 | Investigation | Replan when the next path leg becomes obstructed | — |
| [COMBAT-45](https://ehco.github.io/LocalExile2/#COMBAT-45) | P1 | Investigation | Compare reachability in narrow dead ends across search modes | — |
| [COMBAT-46](https://ehco.github.io/LocalExile2/#COMBAT-46) | P1 | Regression | Resolve the same animation key on rigs with different fallbacks | — |
| [COMBAT-47](https://ehco.github.io/LocalExile2/#COMBAT-47) | P1 | Investigation | Trace contact selection across a chained animation with a silent part | — |
| [COMBAT-48](https://ehco.github.io/LocalExile2/#COMBAT-48) | P1 | Investigation | Order contacts sharing an animation timestamp | — |
| [COMBAT-49](https://ehco.github.io/LocalExile2/#COMBAT-49) | P1 | Regression | Separate facing rotation from sweep rotation for offset contacts | — |
| [COMBAT-50](https://ehco.github.io/LocalExile2/#COMBAT-50) | P1 | Implementation | Let shielded monsters block hits | — |
| [COMBAT-51](https://ehco.github.io/LocalExile2/#COMBAT-51) | P2 | Investigation | Scale monster accuracy by monster type | — |
| [COMBAT-52](https://ehco.github.io/LocalExile2/#COMBAT-52) | P1 | Investigation | Land arrow damage when the drawn arrow arrives | — |
| [COMBAT-53](https://ehco.github.io/LocalExile2/#COMBAT-53) | P1 | Investigation | Count position corrections during a fight | — |

### [Passives & ascendancy](https://ehco.github.io/LocalExile2/#BUILD)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [BUILD-01](https://ehco.github.io/LocalExile2/#BUILD-01) | P0 | Implementation | Use only active weapon-set passives in combat | — |
| [BUILD-02](https://ehco.github.io/LocalExile2/#BUILD-02) | P0 | Implementation | Validate passive nodes and attribute choices | — |
| [BUILD-03](https://ehco.github.io/LocalExile2/#BUILD-03) | P1 | Implementation | Prevent passive refunds that overdraw a point pool | — |
| [BUILD-04](https://ehco.github.io/LocalExile2/#BUILD-04) | P1 | Implementation | Check eligibility before changing ascendancy | — |
| [BUILD-05](https://ehco.github.io/LocalExile2/#BUILD-05) | P2 | Implementation | Connect the trial altar to ascendancy selection | BUILD-04 |
| [BUILD-06](https://ehco.github.io/LocalExile2/#BUILD-06) | P1 | Implementation | Apply passive damage across attack routes | BUILD-01 |
| [BUILD-07](https://ehco.github.io/LocalExile2/#BUILD-07) | P2 | Investigation | Identify secondary passive-tree choice flows | — |
| [BUILD-08](https://ehco.github.io/LocalExile2/#BUILD-08) | P1 | Regression | Apply a quest point award once across repeated dialogue | — |
| [BUILD-09](https://ehco.github.io/LocalExile2/#BUILD-09) | P1 | Regression | Refresh the sheet and tree for a mixed quest reward | BUILD-08 |
| [BUILD-10](https://ehco.github.io/LocalExile2/#BUILD-10) | P1 | Regression | Refund a bridge after opening a second passive route | BUILD-02 |
| [BUILD-11](https://ehco.github.io/LocalExile2/#BUILD-11) | P1 | Regression | Keep weapon-specific routes separate during refunds | BUILD-10, BUILD-01 |
| [BUILD-12](https://ehco.github.io/LocalExile2/#BUILD-12) | P1 | Investigation | Recalculate a full refund after a level change | BUILD-03 |
| [BUILD-13](https://ehco.github.io/LocalExile2/#BUILD-13) | P1 | Regression | Recheck gem eligibility on attribute reselection | BUILD-02, SKILL-05 |
| [BUILD-14](https://ehco.github.io/LocalExile2/#BUILD-14) | P1 | Investigation | Read a saved tree with a missing node definition | — |
| [BUILD-15](https://ehco.github.io/LocalExile2/#BUILD-15) | P1 | Regression | Rebuild a saved ascendancy with both weapon branches | BUILD-04 |
| [BUILD-16](https://ehco.github.io/LocalExile2/#BUILD-16) | P1 | Regression | Refresh active weapon damage across identical bases | BUILD-01, ITEM-10 |
| [BUILD-17](https://ehco.github.io/LocalExile2/#BUILD-17) | P1 | Investigation | Measure energy shield when a gear swap lowers its cap | — |
| [BUILD-18](https://ehco.github.io/LocalExile2/#BUILD-18) | P1 | Regression | Restore weapon-granted actions after an empty-set swap | — |
| [BUILD-19](https://ehco.github.io/LocalExile2/#BUILD-19) | P1 | Regression | Keep off-hand pairing rules consistent across input devices | — |
| [BUILD-20](https://ehco.github.io/LocalExile2/#BUILD-20) | P1 | Regression | Rebuild charge consumption after removing a support | — |
| [BUILD-21](https://ehco.github.io/LocalExile2/#BUILD-21) | P1 | Investigation | Check temporary sword levels at a missing gem level | SKILL-04 |
| [BUILD-22](https://ehco.github.io/LocalExile2/#BUILD-22) | P1 | Regression | Transfer a support to eligible and incompatible skills | — |
| [BUILD-23](https://ehco.github.io/LocalExile2/#BUILD-23) | P1 | Investigation | Measure active charges when a swap lowers the maximum | BUILD-01 |
| [BUILD-24](https://ehco.github.io/LocalExile2/#BUILD-24) | P1 | Investigation | Measure recovery after removing a cooldown support | BUILD-22 |
| [BUILD-25](https://ehco.github.io/LocalExile2/#BUILD-25) | P1 | Investigation | Track stored uses across a temporary weapon swap | BUILD-18 |

### [Monsters & bosses](https://ehco.github.io/LocalExile2/#BOSS)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [BOSS-01](https://ehco.github.io/LocalExile2/#BOSS-01) | P0 | Implementation | Track the three Red Vale Rust Kings independently | — |
| [BOSS-02](https://ehco.github.io/LocalExile2/#BOSS-02) | P1 | Regression | Interrupt the Miller’s summoning roar | — |
| [BOSS-03](https://ehco.github.io/LocalExile2/#BOSS-03) | P1 | Investigation | Measure the Miller’s charge contact and landing | — |
| [BOSS-04](https://ehco.github.io/LocalExile2/#BOSS-04) | P0 | Live check | Verify Geonor’s transformation and final kill credit | — |
| [BOSS-05](https://ehco.github.io/LocalExile2/#BOSS-05) | P1 | Regression | Test hits across Ketzuli’s intermissions | — |
| [BOSS-06](https://ehco.github.io/LocalExile2/#BOSS-06) | P1 | Implementation | Apply a timed monster curse to the player | — |
| [BOSS-07](https://ehco.github.io/LocalExile2/#BOSS-07) | P1 | Investigation | Check 1.0 monster packs with Preload | — |
| [BOSS-08](https://ehco.github.io/LocalExile2/#BOSS-08) | P2 | Implementation | Support a rare monster’s Hinder aura | — |
| [BOSS-09](https://ehco.github.io/LocalExile2/#BOSS-09) | P1 | Regression | Finish a rare-monster map after portal travel | — |
| [BOSS-10](https://ehco.github.io/LocalExile2/#BOSS-10) | P2 | Investigation | Audit Act 4 and pinnacle boss placement | — |
| [BOSS-11](https://ehco.github.io/LocalExile2/#BOSS-11) | P1 | Investigation | Trace aggro after a distant hit and retreat | — |
| [BOSS-12](https://ehco.github.io/LocalExile2/#BOSS-12) | P1 | Regression | Pause a melee swing before contact | — |
| [BOSS-13](https://ehco.github.io/LocalExile2/#BOSS-13) | P1 | Regression | Apply two hits across energy shield depletion | — |
| [BOSS-14](https://ehco.github.io/LocalExile2/#BOSS-14) | P1 | Regression | Reconcile a walking monster at a leg change | — |
| [BOSS-15](https://ehco.github.io/LocalExile2/#BOSS-15) | P1 | Regression | Resume pursuit when a blocking body leaves | — |
| [BOSS-16](https://ehco.github.io/LocalExile2/#BOSS-16) | P1 | Investigation | Measure pursuit around a moving corner target | — |
| [BOSS-17](https://ehco.github.io/LocalExile2/#BOSS-17) | P1 | Regression | Order deferred life updates from two attackers | — |
| [BOSS-18](https://ehco.github.io/LocalExile2/#BOSS-18) | P1 | Regression | Cross the emergence radius repeatedly | — |
| [BOSS-19](https://ehco.github.io/LocalExile2/#BOSS-19) | P1 | Regression | Resolve a lethal hit during a lurking monster’s rise | BOSS-18 |
| [BOSS-20](https://ehco.github.io/LocalExile2/#BOSS-20) | P1 | Investigation | Check a projectile against a target crossing its line | — |
| [BOSS-21](https://ehco.github.io/LocalExile2/#BOSS-21) | P1 | Investigation | Switch from a ranged windup to melee distance | — |
| [BOSS-22](https://ehco.github.io/LocalExile2/#BOSS-22) | P1 | Regression | Remove an allied aura when its owner dies | — |
| [BOSS-23](https://ehco.github.io/LocalExile2/#BOSS-23) | P1 | Investigation | Trace an ally between two aura sources | BOSS-22 |
| [BOSS-24](https://ehco.github.io/LocalExile2/#BOSS-24) | P1 | Regression | Create one death ground for simultaneous lethal hits | — |
| [BOSS-25](https://ehco.github.io/LocalExile2/#BOSS-25) | P1 | Regression | Check curse rejection on a mixed pack | — |
| [BOSS-26](https://ehco.github.io/LocalExile2/#BOSS-26) | P1 | Regression | Place a pack beside a narrow arrival corridor | BOSS-07 |
| [BOSS-27](https://ehco.github.io/LocalExile2/#BOSS-27) | P1 | Investigation | Cross two phase thresholds with one hit | — |
| [BOSS-28](https://ehco.github.io/LocalExile2/#BOSS-28) | P1 | Regression | Reset Beira during the wolf revive wave | — |
| [BOSS-29](https://ehco.github.io/LocalExile2/#BOSS-29) | P1 | Investigation | Track Beira’s moving frost waves through a reset | — |
| [BOSS-30](https://ehco.github.io/LocalExile2/#BOSS-30) | P1 | Investigation | Check Rathbreaker’s pack on a lethal threshold crossing | — |
| [BOSS-31](https://ehco.github.io/LocalExile2/#BOSS-31) | P1 | Investigation | Trace placement priority when several bosses compete for one vacated spot | — |
| [BOSS-32](https://ehco.github.io/LocalExile2/#BOSS-32) | P1 | Regression | Avoid reserving room markers for preplaced boss forms | BOSS-31 |
| [BOSS-33](https://ehco.github.io/LocalExile2/#BOSS-33) | P1 | Regression | Suppress duplicate introduction effects on repeated arena entry | — |
| [BOSS-34](https://ehco.github.io/LocalExile2/#BOSS-34) | P1 | Investigation | Trace the Devourer’s burrow when the player moves before contact | — |
| [BOSS-35](https://ehco.github.io/LocalExile2/#BOSS-35) | P1 | Investigation | Check a retreat teleport against an enclosed arena edge | — |
| [BOSS-36](https://ehco.github.io/LocalExile2/#BOSS-36) | P1 | Investigation | Keep a vine cascade aligned while the caster turns | — |
| [BOSS-37](https://ehco.github.io/LocalExile2/#BOSS-37) | P1 | Investigation | Trace a volatile tree destroyed before its emergence clip ends | — |
| [BOSS-38](https://ehco.github.io/LocalExile2/#BOSS-38) | P1 | Regression | Exhaust the Rust King’s dormant soldiers midway through a summon | — |
| [BOSS-39](https://ehco.github.io/LocalExile2/#BOSS-39) | P1 | Regression | Check Candlemass barrage ownership across overlapping flights | — |
| [BOSS-40](https://ehco.github.io/LocalExile2/#BOSS-40) | P1 | Regression | Match triggered waves to irregular animation contacts | — |
| [BOSS-41](https://ehco.github.io/LocalExile2/#BOSS-41) | P1 | Regression | Isolate a supported trigger beside an undecoded row | — |
| [BOSS-42](https://ehco.github.io/LocalExile2/#BOSS-42) | P1 | Regression | Separate cooldown state for campaign copies of a boss | — |
| [BOSS-43](https://ehco.github.io/LocalExile2/#BOSS-43) | P1 | Investigation | Trace a locked move already in progress at phase change | — |
| [BOSS-44](https://ehco.github.io/LocalExile2/#BOSS-44) | P1 | Investigation | Track Doryani’s target identity at the mech handoff | — |
| [BOSS-45](https://ehco.github.io/LocalExile2/#BOSS-45) | P1 | Regression | Preserve summon identity across indirect monster references | — |
| [BOSS-46](https://ehco.github.io/LocalExile2/#BOSS-46) | P2 | Investigation | Distinguish boss event lines from move-specific lines | — |
| [BOSS-47](https://ehco.github.io/LocalExile2/#BOSS-47) | P2 | Investigation | Classify a late boss move with a missing gameplay event | — |
| [BOSS-48](https://ehco.github.io/LocalExile2/#BOSS-48) | P1 | Regression | Count triggered damage once when the payload has no action | BOSS-47 |
| [BOSS-49](https://ehco.github.io/LocalExile2/#BOSS-49) | P2 | Regression | Keep map-specific boss scaling out of campaign copies | — |
| [BOSS-50](https://ehco.github.io/LocalExile2/#BOSS-50) | P1 | Regression | Register a formerly trigger-only boss once it gains a selectable action | — |
| [BOSS-51](https://ehco.github.io/LocalExile2/#BOSS-51) | P1 | Implementation | Hold the player behind a boss’s force field | — |
| [BOSS-52](https://ehco.github.io/LocalExile2/#BOSS-52) | P1 | Implementation | Turn a player to stone who looks at Diamora | — |
| [BOSS-53](https://ehco.github.io/LocalExile2/#BOSS-53) | P2 | Implementation | Let Torvian’s mages charge his holy beam | — |
| [BOSS-54](https://ehco.github.io/LocalExile2/#BOSS-54) | P2 | Investigation | Raise the totems of Tavakai’s second arena | — |
| [BOSS-55](https://ehco.github.io/LocalExile2/#BOSS-55) | P2 | Implementation | Send Caelus’s tracking sword after the player | — |
| [BOSS-56](https://ehco.github.io/LocalExile2/#BOSS-56) | P2 | Implementation | Offer the shield against Paulius’s Mace of the Gods | — |
| [BOSS-57](https://ehco.github.io/LocalExile2/#BOSS-57) | P2 | Implementation | Play Magnus’s performance with his bells | — |
| [BOSS-58](https://ehco.github.io/LocalExile2/#BOSS-58) | P2 | Implementation | Give Lumerius’s donuts their cover and their end | — |
| [BOSS-59](https://ehco.github.io/LocalExile2/#BOSS-59) | P2 | Regression | Swing Ekbab’s attacks along his own heading | — |
| [BOSS-60](https://ehco.github.io/LocalExile2/#BOSS-60) | P1 | Investigation | Read boss arena sizes from their rooms | — |
| [BOSS-61](https://ehco.github.io/LocalExile2/#BOSS-61) | P1 | Regression | Reach every Act 4 and Act 5 boss with a melee character | — |

### [Vendors & stash](https://ehco.github.io/LocalExile2/#TRADE)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [TRADE-01](https://ehco.github.io/LocalExile2/#TRADE-01) | P1 | Implementation | Quote skill gems by their level and quality | — |
| [TRADE-02](https://ehco.github.io/LocalExile2/#TRADE-02) | P2 | Investigation | Account for granted skills in vendor valuations | TRADE-01 |
| [TRADE-03](https://ehco.github.io/LocalExile2/#TRADE-03) | P1 | Implementation | Keep sale acceptance tied to the displayed quote | — |
| [TRADE-04](https://ehco.github.io/LocalExile2/#TRADE-04) | P1 | Implementation | Use partial stacks when planning multi-item payouts | — |
| [TRADE-05](https://ehco.github.io/LocalExile2/#TRADE-05) | P1 | Investigation | Keep buyback consistent across both sale routes | — |
| [TRADE-06](https://ehco.github.io/LocalExile2/#TRADE-06) | P1 | Regression | Keep vendor stock isolated across character changes | — |
| [TRADE-07](https://ehco.github.io/LocalExile2/#TRADE-07) | P1 | Regression | Validate unique and waystone pages after folder edits | — |
| [TRADE-08](https://ehco.github.io/LocalExile2/#TRADE-08) | P2 | Investigation | Define where local merchant proceeds should appear | TRADE-04 |
| [TRADE-09](https://ehco.github.io/LocalExile2/#TRADE-09) | P1 | Investigation | Refresh vendor stock while an old window is open | — |
| [TRADE-10](https://ehco.github.io/LocalExile2/#TRADE-10) | P1 | Regression | Replay a purchase after the last stock line sells | SAVE-03 |
| [TRADE-11](https://ehco.github.io/LocalExile2/#TRADE-11) | P1 | Regression | Cancel a sale after moving another item into its return cell | — |
| [TRADE-12](https://ehco.github.io/LocalExile2/#TRADE-12) | P1 | Investigation | Disenchant into a nearly full shard stack | TRADE-04 |
| [TRADE-13](https://ehco.github.io/LocalExile2/#TRADE-13) | P1 | Investigation | Trace affinity fallback when the preferred tab is full | — |
| [TRADE-14](https://ehco.github.io/LocalExile2/#TRADE-14) | P1 | Regression | Resolve affinity after moving a tab into a folder | TRADE-13 |
| [TRADE-15](https://ehco.github.io/LocalExile2/#TRADE-15) | P1 | Regression | Switch between guild and personal stash during a transfer | — |
| [TRADE-16](https://ehco.github.io/LocalExile2/#TRADE-16) | P1 | Investigation | Check tab bundles at the account limit | — |
| [TRADE-17](https://ehco.github.io/LocalExile2/#TRADE-17) | P1 | Regression | Retry a buyback after clearing backpack space | TRADE-05 |
| [TRADE-18](https://ehco.github.io/LocalExile2/#TRADE-18) | P1 | Regression | Evict the oldest remaining buyback after a middle purchase | TRADE-05 |
| [TRADE-19](https://ehco.github.io/LocalExile2/#TRADE-19) | P1 | Investigation | Check bulk buying when a currency stack has only partial room | — |
| [TRADE-20](https://ehco.github.io/LocalExile2/#TRADE-20) | P1 | Investigation | Route a shared pick action after a reward window closes | — |
| [TRADE-21](https://ehco.github.io/LocalExile2/#TRADE-21) | P1 | Regression | Keep a gamble outcome tied to its displayed equipment class | — |
| [TRADE-22](https://ehco.github.io/LocalExile2/#TRADE-22) | P1 | Investigation | Trace a gamble with no eligible unique after filtering | TRADE-21 |
| [TRADE-23](https://ehco.github.io/LocalExile2/#TRADE-23) | P1 | Investigation | Trace vendor refresh after an item definition disappears | — |
| [TRADE-24](https://ehco.github.io/LocalExile2/#TRADE-24) | P1 | Regression | Keep renamed premium tab metadata attached to its contents | — |
| [TRADE-25](https://ehco.github.io/LocalExile2/#TRADE-25) | P1 | Regression | Remove one empty folder without disturbing a second folder | — |
| [TRADE-26](https://ehco.github.io/LocalExile2/#TRADE-26) | P1 | Regression | Resolve a currency deposit with room in both dedicated and spare cells | — |
| [TRADE-27](https://ehco.github.io/LocalExile2/#TRADE-27) | P1 | Investigation | Split a large specialized stash stack at the backpack limit | — |
| [TRADE-28](https://ehco.github.io/LocalExile2/#TRADE-28) | P1 | Regression | Recover guild stash contents after tab capacity returns | — |
| [TRADE-29](https://ehco.github.io/LocalExile2/#TRADE-29) | P1 | Regression | Use a newly bought character slot at the old account limit | — |
| [TRADE-30](https://ehco.github.io/LocalExile2/#TRADE-30) | P1 | Regression | Preserve a character save through a rename chain and old-name reuse | — |
| [TRADE-31](https://ehco.github.io/LocalExile2/#TRADE-31) | P1 | Investigation | Resolve duplicate bundle parts that identify the same cosmetic | — |
| [TRADE-32](https://ehco.github.io/LocalExile2/#TRADE-32) | P1 | Regression | Cancel a mixed bundle before any grant when the final part is unavailable | — |
| [TRADE-33](https://ehco.github.io/LocalExile2/#TRADE-33) | P1 | Regression | Keep personal and guild balances separate for paired products | — |
| [TRADE-34](https://ehco.github.io/LocalExile2/#TRADE-34) | P1 | Regression | Open the middle record of a multi-box grant across re-entry | — |
| [TRADE-35](https://ehco.github.io/LocalExile2/#TRADE-35) | P1 | Regression | Recompute the remaining prize pool between consecutive openings | TRADE-34 |
| [TRADE-36](https://ehco.github.io/LocalExile2/#TRADE-36) | P2 | Investigation | Trace an unopened box with no positive prize weight | — |
| [TRADE-37](https://ehco.github.io/LocalExile2/#TRADE-37) | P1 | Regression | Bring back guild stash items whose cell no longer fits their special tab | — |

### [Atlas & waystones](https://ehco.github.io/LocalExile2/#ATLAS)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [ATLAS-01](https://ehco.github.io/LocalExile2/#ATLAS-01) | P1 | Implementation | Apply the waystone drop chance modifier | — |
| [ATLAS-02](https://ehco.github.io/LocalExile2/#ATLAS-02) | P2 | Investigation | Define monster potency for map encounters | — |
| [ATLAS-03](https://ehco.github.io/LocalExile2/#ATLAS-03) | P1 | Regression | Keep portal counts correct during rapid re-entry | — |
| [ATLAS-04](https://ehco.github.io/LocalExile2/#ATLAS-04) | P1 | Implementation | Recover a failed Atlas save | — |
| [ATLAS-05](https://ehco.github.io/LocalExile2/#ATLAS-05) | P2 | Regression | Validate sparse biome and map tier tables | — |
| [ATLAS-06](https://ehco.github.io/LocalExile2/#ATLAS-06) | P2 | Live check | Verify the first waystone run in a local session | QUEST-10, ATLAS-03 |
| [ATLAS-07](https://ehco.github.io/LocalExile2/#ATLAS-07) | P1 | Regression | Merge overlapping Atlas completion lists in either order | ATLAS-04 |
| [ATLAS-08](https://ehco.github.io/LocalExile2/#ATLAS-08) | P1 | Regression | Reject a changed Atlas seed without partial updates | ATLAS-07 |
| [ATLAS-09](https://ehco.github.io/LocalExile2/#ATLAS-09) | P1 | Regression | Keep waystone reward modifiers local to the active run | ATLAS-01 |
| [ATLAS-10](https://ehco.github.io/LocalExile2/#ATLAS-10) | P1 | Regression | Complete mixed objectives in opposite kill orders | BOSS-09 |
| [ATLAS-11](https://ehco.github.io/LocalExile2/#ATLAS-11) | P1 | Regression | Check a stale return portal after the last use | ATLAS-03 |
| [ATLAS-12](https://ehco.github.io/LocalExile2/#ATLAS-12) | P1 | Investigation | Audit reachability of outer Atlas islands | — |
| [ATLAS-13](https://ehco.github.io/LocalExile2/#ATLAS-13) | P1 | Regression | Check Atlas coordinates at the zero and one ring limits | — |
| [ATLAS-14](https://ehco.github.io/LocalExile2/#ATLAS-14) | P2 | Investigation | Resolve equal-distance biome seeds across cultures | — |
| [ATLAS-15](https://ehco.github.io/LocalExile2/#ATLAS-15) | P1 | Investigation | Trace cached layouts across changes to map rules | — |
| [ATLAS-16](https://ehco.github.io/LocalExile2/#ATLAS-16) | P1 | Regression | Reveal a shared neighbour only once across two completions | — |
| [ATLAS-17](https://ehco.github.io/LocalExile2/#ATLAS-17) | P1 | Regression | Distinguish a successful leaf completion from a refused replay | ATLAS-16 |
| [ATLAS-18](https://ehco.github.io/LocalExile2/#ATLAS-18) | P1 | Regression | Separate progress for two characters sharing one layout seed | — |
| [ATLAS-19](https://ehco.github.io/LocalExile2/#ATLAS-19) | P1 | Regression | Keep rolled values aligned across incomplete waystone modifiers | — |
| [ATLAS-20](https://ehco.github.io/LocalExile2/#ATLAS-20) | P1 | Regression | Match the charged waystone to the activated tier when several are carried | ATLAS-19 |
| [ATLAS-21](https://ehco.github.io/LocalExile2/#ATLAS-21) | P1 | Regression | Clamp adjusted monster probabilities without changing unrelated rolls | — |
| [ATLAS-22](https://ehco.github.io/LocalExile2/#ATLAS-22) | P1 | Regression | Round fractional pack density only after combining modifiers | — |
| [ATLAS-23](https://ehco.github.io/LocalExile2/#ATLAS-23) | P1 | Regression | Report the current map’s modifiers after returning to the hub | ATLAS-20 |
| [ATLAS-24](https://ehco.github.io/LocalExile2/#ATLAS-24) | P1 | Regression | Keep independent portal budgets for identical map rolls | — |
| [ATLAS-25](https://ehco.github.io/LocalExile2/#ATLAS-25) | P1 | Regression | Complete a node while its map preparation is suspended | — |
| [ATLAS-26](https://ehco.github.io/LocalExile2/#ATLAS-26) | P1 | Regression | Match map activation and kill credit to the live named boss count | — |
| [ATLAS-27](https://ehco.github.io/LocalExile2/#ATLAS-27) | P1 | Regression | Drain a second completion queued behind a failed Atlas write | ATLAS-04 |
| [ATLAS-28](https://ehco.github.io/LocalExile2/#ATLAS-28) | P1 | Investigation | Resolve objective eligibility when rolled and displayed rarities disagree | — |
| [ATLAS-29](https://ehco.github.io/LocalExile2/#ATLAS-29) | P1 | Regression | Validate Atlas save replies against owner and submitted nodes | ATLAS-04 |
| [ATLAS-30](https://ehco.github.io/LocalExile2/#ATLAS-30) | P1 | Regression | Release the map transfer queue after the first assignment throws | ATLAS-03 |
| [ATLAS-31](https://ehco.github.io/LocalExile2/#ATLAS-31) | P1 | Investigation | List what each Abyssal waystone modifier needs | — |
| [ATLAS-32](https://ehco.github.io/LocalExile2/#ATLAS-32) | P1 | Implementation | Give rare monsters the Abyssal modifiers of a waystone | ATLAS-31 |

### [Client & compatibility](https://ehco.github.io/LocalExile2/#CLIENT)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [CLIENT-01](https://ehco.github.io/LocalExile2/#CLIENT-01) | P0 | Investigation | Pin the 1.0 message ID boundaries | — |
| [CLIENT-02](https://ehco.github.io/LocalExile2/#CLIENT-02) | P1 | Investigation | Verify buff list lengths for 1.0 | — |
| [CLIENT-03](https://ehco.github.io/LocalExile2/#CLIENT-03) | P0 | Regression | Detect mismatched data stages before a playtest | — |
| [CLIENT-04](https://ehco.github.io/LocalExile2/#CLIENT-04) | P1 | Regression | Rejoin the right character after a stale selection | — |
| [CLIENT-05](https://ehco.github.io/LocalExile2/#CLIENT-05) | P2 | Live check | Check the local guild panel and its stash | — |
| [CLIENT-06](https://ehco.github.io/LocalExile2/#CLIENT-06) | P1 | Live check | Publish a tested build compatibility matrix | WORLD-02, CLIENT-03 |
| [CLIENT-07](https://ehco.github.io/LocalExile2/#CLIENT-07) | P0 | Regression | Drive login, Play, movement and rejoin in memory | — |
| [CLIENT-08](https://ehco.github.io/LocalExile2/#CLIENT-08) | P1 | Regression | Drain frame timing debt across consecutive stalls | — |
| [CLIENT-09](https://ehco.github.io/LocalExile2/#CLIENT-09) | P1 | Regression | Release two scheduled player events across a stalled frame | CLIENT-08 |
| [CLIENT-10](https://ehco.github.io/LocalExile2/#CLIENT-10) | P1 | Regression | Preserve a cleared gamepad binding during keyboard edits | — |
| [CLIENT-11](https://ehco.github.io/LocalExile2/#CLIENT-11) | P1 | Regression | Check complete ground item tails on both builds | CLIENT-06 |
| [CLIENT-12](https://ehco.github.io/LocalExile2/#CLIENT-12) | P1 | Regression | Compare checkpoint and NPC interaction fields with trailing components | CLIENT-06 |
| [CLIENT-13](https://ehco.github.io/LocalExile2/#CLIENT-13) | P1 | Regression | Refresh unique weapon art after changing the active set | — |
| [CLIENT-14](https://ehco.github.io/LocalExile2/#CLIENT-14) | P1 | Regression | Keep base art isolated when one unique look is unavailable | — |
| [CLIENT-15](https://ehco.github.io/LocalExile2/#CLIENT-15) | P1 | Regression | Remove a skin while retaining its weapon effect | CLIENT-14 |
| [CLIENT-16](https://ehco.github.io/LocalExile2/#CLIENT-16) | P1 | Regression | Keep list and detail previews aligned across character switches | CLIENT-13 |
| [CLIENT-17](https://ehco.github.io/LocalExile2/#CLIENT-17) | P1 | Regression | Clear one cosmetic-only slot without clearing its neighbour | — |
| [CLIENT-18](https://ehco.github.io/LocalExile2/#CLIENT-18) | P1 | Regression | Recompute a shared cosmetic stat after one source leaves | CLIENT-17 |
| [CLIENT-19](https://ehco.github.io/LocalExile2/#CLIENT-19) | P2 | Investigation | Recover cosmetic selections after a missing look table | — |
| [CLIENT-20](https://ehco.github.io/LocalExile2/#CLIENT-20) | P2 | Regression | Keep pet ownership separate for matching appearances | — |
| [CLIENT-21](https://ehco.github.io/LocalExile2/#CLIENT-21) | P2 | Regression | Replace a pet while it is catching up | CLIENT-20 |
| [CLIENT-22](https://ehco.github.io/LocalExile2/#CLIENT-22) | P2 | Investigation | Compare pet catch-up under uneven movement updates | — |
| [CLIENT-23](https://ehco.github.io/LocalExile2/#CLIENT-23) | P1 | Regression | Preserve class and experience after a variable-length character name | — |
| [CLIENT-24](https://ehco.github.io/LocalExile2/#CLIENT-24) | P1 | Regression | Check player stat pairs across a compact count boundary | — |
| [CLIENT-25](https://ehco.github.io/LocalExile2/#CLIENT-25) | P1 | Regression | Recompute NPC state when an overriding flag clears | — |
| [CLIENT-26](https://ehco.github.io/LocalExile2/#CLIENT-26) | P1 | Regression | Refresh a visible buff into a withheld buff and back | CLIENT-02 |
| [CLIENT-27](https://ehco.github.io/LocalExile2/#CLIENT-27) | P1 | Regression | Separate buff cleanup for two corpses consumed at different times | CLIENT-26 |
| [CLIENT-28](https://ehco.github.io/LocalExile2/#CLIENT-28) | P1 | Regression | Preserve gamepad defaults after filling one empty action slot | — |
| [CLIENT-29](https://ehco.github.io/LocalExile2/#CLIENT-29) | P1 | Regression | Compare absolute and relative re-aim after player movement | — |
| [CLIENT-30](https://ehco.github.io/LocalExile2/#CLIENT-30) | P1 | Regression | Re-aim a held action after the target disappears | CLIENT-29 |
| [CLIENT-31](https://ehco.github.io/LocalExile2/#CLIENT-31) | P1 | Investigation | Trace a sprint preference change during a held roll | — |
| [CLIENT-32](https://ehco.github.io/LocalExile2/#CLIENT-32) | P1 | Regression | Apply town flask refill without changing field behavior | — |
| [CLIENT-33](https://ehco.github.io/LocalExile2/#CLIENT-33) | P2 | Live check | Hear every drop sound in a local session | — |
| [CLIENT-34](https://ehco.github.io/LocalExile2/#CLIENT-34) | P2 | Live check | Change the loot filter while items lie on the ground | — |
| [CLIENT-35](https://ehco.github.io/LocalExile2/#CLIENT-35) | P2 | Investigation | Apply the gamepad targeting setting | — |
| [CLIENT-36](https://ehco.github.io/LocalExile2/#CLIENT-36) | P1 | Implementation | Stand still for a gamepad attack without a target | — |

### [Parties & shared areas](https://ehco.github.io/LocalExile2/#PARTY)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [PARTY-01](https://ehco.github.io/LocalExile2/#PARTY-01) | P1 | Investigation | Find the server messages that show a party invite | — |
| [PARTY-02](https://ehco.github.io/LocalExile2/#PARTY-02) | P1 | Implementation | Refuse a party invite to a name that is not online | — |
| [PARTY-03](https://ehco.github.io/LocalExile2/#PARTY-03) | P1 | Implementation | Keep party membership correct through accept, leave and kick | — |
| [PARTY-04](https://ehco.github.io/LocalExile2/#PARTY-04) | P1 | Regression | Give two characters of one league the same town | — |
| [PARTY-05](https://ehco.github.io/LocalExile2/#PARTY-05) | P1 | Investigation | List the area state that belongs to one session | — |
| [PARTY-06](https://ehco.github.io/LocalExile2/#PARTY-06) | P1 | Implementation | Show a second player standing in the same town | PARTY-04 |
| [PARTY-07](https://ehco.github.io/LocalExile2/#PARTY-07) | P2 | Implementation | Relay one player’s walk to the other session | PARTY-06 |
| [PARTY-08](https://ehco.github.io/LocalExile2/#PARTY-08) | P2 | Implementation | Tell a second session about a killed monster | PARTY-04, PARTY-05 |
| [PARTY-09](https://ehco.github.io/LocalExile2/#PARTY-09) | P2 | Investigation | Trace a trade request between two players | — |
| [PARTY-10](https://ehco.github.io/LocalExile2/#PARTY-10) | P2 | Implementation | Exchange two trade offers in one saved step | — |

### [Conquerors league](https://ehco.github.io/LocalExile2/#LEAGUE)

| Task | Priority | Type | Goal | Requires |
|---|---|---|---|---|
| [LEAGUE-01](https://ehco.github.io/LocalExile2/#LEAGUE-01) | P1 | Investigation | Name the fields of the Conquerors mission tables | — |
| [LEAGUE-02](https://ehco.github.io/LocalExile2/#LEAGUE-02) | P1 | Investigation | List what a Conquerors supply site contains | — |
| [LEAGUE-03](https://ehco.github.io/LocalExile2/#LEAGUE-03) | P1 | Implementation | Guard one Act 1 supply camp and lock its chest | LEAGUE-02 |
| [LEAGUE-04](https://ehco.github.io/LocalExile2/#LEAGUE-04) | P2 | Investigation | Trace the prisoners at Clearfell’s bridge | — |
| [LEAGUE-05](https://ehco.github.io/LocalExile2/#LEAGUE-05) | P1 | Investigation | Generate one Conquerors battlefield offline | — |
| [LEAGUE-06](https://ehco.github.io/LocalExile2/#LEAGUE-06) | P1 | Investigation | Decode the message behind the Conquerors mission list | LEAGUE-01 |
| [LEAGUE-07](https://ehco.github.io/LocalExile2/#LEAGUE-07) | P2 | Implementation | Link Sigbert and Godwin when one of them dies | — |

## Open points from the 0.5.5 work

These have no tracker entry yet. [Status](Status.md) describes what is already there.

- **Map encounters:** ritual altars and abysses. The server has no code for either encounter, only skills, monsters, items and
  the Well of Souls of those names ([what the client holds of an abyss](docs/poe2-crafting-systems.md)). Their packs come one after
  another, as a strongbox's do: from a tester, who knows the official game.
- **Gems:** meta gems and their energy, combos and seals, granted buffs (Ice Bite, Innervate, Arcane Surge), reservation
  efficiency ([gem mechanics](docs/poe2-gem-mechanics.md)).
- **Supports in 1.0:** the renamed chain penalty, Brutality, surpassing charge chances and the 99 new supports.
- **Offence:** a roll per damage type, added damage effectiveness, armour against elemental damage
  ([formulas](docs/poe2-offence-calc.md), "Not done").
- **Passives:** the keystones and ascendancy mechanics listed as open in the [passive tree](docs/poe2-passive-tree.md),
  and the keystones 1.0 added (Arcane Archery, Embrace the Night, Emergency Aid, Indomitable Will, Trarthan Ingenuity,
  Withering Disintegration).
- **Crafting:** the Orb of Chance's odds, the open rows of the [crafting systems](docs/poe2-crafting-systems.md), the item fields for sanctified
  and foreseeing items ([crafting](docs/poe2-items-crafting.md), "Open").
- **Boss movement:** TableCharge, MinotaurBurrow, the clips' MoveEvents, Geonor's wolf shapeshift
  ([boss notes](docs/poe2-boss-fights-web.md), "Still open").
- **Monster weapons:** the crossbow layout, `.ot` `main_hand_unarmed_type`, and bow monsters without a skill kit.
- **Quests:** the Red Vale's "seen" flags, rewards that no NPC offers, the summon-ally points and the permanent-reward
  shrines ([Acts 3 and 4](docs/poe2-quests-act3-4.md)).
