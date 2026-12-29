# PoE2 handoff

The client is frozen at [1.0.1, Steam build 27643583](Agents/ClientBuild.md). Start with the [current guide](Agents/docs/poe2-1.0.md), [status](Agents/Status.md) and [feature roadmap](Agents/Roadmap.md). For a contributor assignment use the [queue guide](Agents/roadmap/START.md).

## Historical PoE2 switches

The tables and check ideas below describe earlier PoE2 builds. Verify the default in the current source before using any optional feature. For the historical installation record see the [former handoff](https://github.com/Ehco/ExileX2/blob/965c2b49796275cbb06e1e192415cb5a9aea9ae3/HANDOFF-POE2.md).

## Switches of waves 80–107

Environment variables of the Gateway. The defaults are the merged code's.

| Switch | Default | What it does | Wave |
|---|---|---|---|
| `Game_POE2_EMERGE` | on | `0` leaves emerge monsters as before (created risen, no aggro step) | 80 |
| `Game_POE2_EMERGE_CELLS` | 24 | the distance (cells) at which a waiting monster rises | 80 |
| `Game_POE2_ROOM_MONSTERS` | on | `0` leaves out the monsters the rooms place by plain points | 80 |
| `Game_POE2_SUPPLY_CAMPS` | on | `0` leaves out the Conquerors league's camps, which only a world with `Game_POE2_MAP_WORLD=57:<seed>` has | – |
| `Game_POE2_SUPPLY_CAMP_AREAS` | on | `0` gives the league's camp to the Red Vale only, not to every area of Act 1 whose table has it | – |
| `Game_POE2_SUPPLY_CAMP_ODDS` | on | `0`: a camp's rare always and without its extra life, no small chest | – |
| `Game_POE2_QUIET_ROOMS` | on | `0`: packs also start in rooms whose file wants no random monsters | – |
| `Game_POE2_RIVERBANK_PACKS` | on | `0`: 60 monsters in the Riverbank's packs, the area's number, not 27 as recorded once | – |
| `Game_POE2_BURNING_PIGS` | on | `0`: Ogham Village's spawners send no Volatile Boars | – |
| `Game_POE2_BLOOD_BASIN` | on | `0`: the Blood Basin of G1_8 is scenery: no Sanguar Acolyte, no Reforging Hammer | – |
| `Game_POE2_STRONGBOX_CULTURE` | on | `0`: a strongbox calls any group of guards, not one of its area's cultures | – |
| `Game_POE2_ALL_TOWN_GATES` | on | `0`: the Clearfell Encampment has its east gate to Clearfell only, not all three | – |
| `Game_POE2_PACK_SPREAD` | on | `0` keeps a pack within 6 cells of its middle, not up to about 28 as recorded | – |
| `Game_POE2_RECORDED_RARITY` | on | `0` goes back to the areas' weights for the affixes of magic and rare monsters up to level 13 (recorded: one and two), and leaves the Red Vale and the Grim Tangle without a rare | – |
| `Game_POE2_REVIVES_MINIONS` | on | `0`: the pack of a rare monster that revives its minions stays dead | – |
| `Game_POE2_RECORDED_DROPS`, `_GOLD`, `_VENDORS`, `_REWARDS` | on | `0`: drops, gold piles, the camp vendors' stock and the one-time items as before the recording of 28 December 2026 ([rules](Agents/docs/poe2-items-crafting.md#drops-as-recorded-up-to-monster-level-13)) | – |
| `Game_POE2_UNIDENTIFIED_SKILLS` | on | `0` sends an unidentified wand, staff or sceptre without the skill of its base | – |
| `Game_POE2_DROP_ONE_CELL` | on | `0` scatters the items of one source over cells of their own | – |
| `Game_POE2_DROPS_IN_TURN` | on | `0` lets everything a boss, chest or strongbox drops fall at once | – |
| `Game_POE2_FULL_BAG_FALLS` | on | `0` leaves an item there is no room for as it lies | – |
| `Game_POE2_STRONGBOX_TIMER` | on | `0` makes a strongbox's packs wait until the last one is nearly dead | – |
| `Game_POE2_ESSENCE_DAEMONS` | on | `0`: the monster out of a cold essence brings no helper with orbs and novas | – |
| `Game_POE2_FIGHT_TASK` | on | `0`: a monster gets no SkillRequirementIcon task at its first loss of life or hit | – |
| `Game_POE2_PIG_RECORDED` | on | `0`: a burning pig acts by its kit (charge, burst, bite), not as recorded once | – |
| `Game_POE2_SMALL_CRYSTALS` | on | `0` leaves out the small crystals round an essence | – |
| `Game_POE2_ROOM_SLEEPERS` | the seen ones | without a value the statues that stand in sight; `1` or `all` also places those that wait in a pose or hidden (not seen in the client); `0` none | 80 |
| `Game_POE2_GROUND_EFFECTS` | off | `1` turns the server-side ground effects on (damage, ailments, buffs) | 81 |
| `Game_POE2_GROUND_OBJECTS` | off | `1` also sends the `VisibleServerGroundEffect` object to the client | 81 |
| `Game_POE2_STUN` | off | `1` sends the monsters' stuns (`0x1fc`, `is_heavy_stunned`) and lets monster hits light-stun the player, carried in their `0x1cd` (flag `0x400`, 500 ms: the client's own flinch); a player is immune to heavy stun except as the client lifts it: during Raise Shield, Kinetic Bash, Parry, Shield Charge, Resonating Shield and Runic Reprieve actions (their heavy stun window, `StunPoe2.WindowOf`) or with the stats `player_is_not_inherently_immune_to_heavy_stun` / `all_hits_stun_you`; then a full bar heavy-stuns it for 3 s (byte `0xff`); monsters are stunned either way, and so is a player hit while sprinting (it falls) | 82 |
| `Game_POE2_COOLDOWN_BAR` | on | `0` leaves the cooldown out of the skill records (no sweep on the bar) | 83 |
| `Game_POE2_GEM_SKILL_IDS` | on | `0` numbers the gems' skills `0x112 + slot` as before, not `0x85000000 \| slot << 16` as the client composes them (the gem panel shows no stats then; `Agents/docs/poe2-gem-mechanics.md`) | 46 |
| `Game_POE2_HELD_QUEUE` | on | `0` answers a held continuation as a new use, as before | 84 |
| `Game_POE2_ACTION_QUEUE` | on | `0` answers a use during the player's action at once and dates its cast to the end of the one in progress, as before. On, the client's own queue rule (0x141e4e340): the same skill again, and another after the cast's lock_cancelling start, wait for its end (dropped after 400 ms or the skill's `action_allowed_queue_time_override_ms`) and get their `0x1c8` then; another skill before the lock, a move or a pickup outside the lock, a dodge roll cut the cast now; a move against the facing inside the lock keeps it, outside it drops the cast's release too. The lock windows need `player-clips.json` from `player_clips.py` of 2026-12-01 ("lock"); an older file keeps the same-skill rule and otherwise answers at once (a gap, logged) | the action queue |
| `Game_POE2_INPUT_ANSWERS` | on | `0` tells the client nothing of its skill keys (`0x1ae` to `0x1b2`), so it takes every key for let go; the walk, the aim of a running action and the server's hits then go by that too (PORTING-POE2.md, "The answers to the skill keys") | - |
| `Game_POE2_QUEUE_FROM_RELEASE` | on | `0` counts a waiting use's 400 ms from the press, held or not | - |
| `Game_POE2_SPRINT_HOLDS_ATTACK` | on | `0` lets an attack end a sprint younger than 20 frames at once | - |
| `Game_POE2_COST_OVER_TIME` | on | `0` tells a use's whole mana cost behind its start, not over the time to its release | - |
| `Game_POE2_PRECISE_FRAMES` | on | `0` goes back to a frame end (`0x2f4`) every 33 ms, each 33 ms long. On, each frame is as long as the time it covers (a `0x2f5` before its `0x2f4` when the length changes, then 33 again), and the answers to a client message go in a 1 ms frame of their own at once: the client reads a use's `0x1c8` on arrival (median 24 → 7 ms on the 2026-12-01 session) and starts the action at the server's time, not 0–33 ms earlier ([poe2-hit-latency.md](Agents/docs/poe2-hit-latency.md)) | hit latency |
| `Game_POE2_WHOLE_FRAMES` | off | Off since the client drew no world with it (29 Dec): a frame is as long as the time it covers, with `0x2f5` before it and the answers to a client message in a frame of their own. `1`: as recorded on the official server (no `0x2f5` in 194,971 frames): one frame end each 33 ms, and an answer belongs to the frame under way, so the client plays it with the next frame end. Needs `Game_POE2_PRECISE_FRAMES` | hit latency |
| `Game_POE2_FRAME_COUNT` | on | `0` sends the same number with every frame end. On, as recorded, it grows by one a frame, for each area instance, also over a return. Needs `Game_POE2_PRECISE_FRAMES` | hit latency |
| `Game_POE2_PLAYER_DUE` | on | `0` leaves the player's timed work (a cast's release and hits, a melee hit, a held skill's next cast, a waiting use) to the next 33 ms beat (it ran a median 16–17 ms late). On, the frame loop wakes at its time and sends it framed at once; the monsters stay on the beat. Needs `Game_POE2_PRECISE_FRAMES` | hit latency |
| `Game_POE2_RELEASE_FRAMES` | off | `1` also ends the client's frame at a release that sends nothing (an arrow, a bolt), so that its own projectile starts then; inferred, to be compared in the lab (`Agents/docs/poe2-hit-latency.md` §7) | |
| `Game_POE2_HELD_RETARGET` | off | `1` answers a held re-aim onto another monster during the action (`0x1aa` / `0x1a7`) with S→C `0x1cb`, the new monster's cell: the action drops its old target object without starting again. Keep off: for an ordinary attack or spell the cell is ignored (action vtable `+0x128` is a no-op in 1,173 of 1,213), so the cast in progress only stops following its monster; the next `0x1c8` already names the new one. Never sent in any log | held retarget, targeting |
| `Game_POE2_MONSTER_BODIES` | on | `0` turns it off: the other monsters are no longer bodies to a monster's client path walk, by the client code's rule (`Poe2Bodies`: the filters `0x141ee0180` / `0x141deb190`, the walk check `0x141dea740`, a step closer than the two ObjectSizes refused). `Game_POE2_MONSTER_CROWD` (wave 85's separation) is removed | monster bodies on the client |
| `Game_POE2_MONSTER_BODY_REACH` | off | `1` measures melee reach between body edges, in world units. An older alternative that replaces the client's range test (`Game_POE2_MONSTER_CLIENT_REACH`): leave it off in a live run. Live 2026-12-09 with it on, the Cemetery's monsters walked into the player and almost never swung | 85 |
| `Game_POE2_MONSTER_RESYNC` | 0 | the drift (cells) from which a stopping monster is hard-set with `0x1dd`; 0 never | 85 |
| `Game_POE2_MONSTER_ANCHOR` | on | `0` stops taking a targeted use's cell (`0x1a5`, the client's own view of the monster) as the server's monster position | monster positions on the client's view |
| `Game_POE2_CHASE_LEGS` | on | `0` goes back to a chasing monster (and a minion or a pet behind the player) that stops at the end of every leg and stands until its next decision, instead of walking on from leg to leg | a chase without stops |
| `Game_POE2_WIDE_WAY` | on | `0` goes back to a monster's or minion's way that keeps at most 2 cells from the walls, instead of the cells the client lets its body into (walk value above its object size) | a chase without stops |
| `Game_POE2_MONSTER_CLIENT_PATH` | on | `0` goes back to the straight leg to the server's next route corner for a walking monster's estimate, instead of the client's own path search (`0x141edeb10`, `Poe2Pathfinder`: re-pathed every 0.25 s to the Move's aim, standing at a short path's end) | the client's monster path search |
| `Game_POE2_MONSTER_CLIENT_REACH` | on | `0` goes back to MaximumAttackDistance + 2 cells (centre to centre) for a monster's melee swing, instead of the client's own walk-in range test (`0x141dd8ed0`: whole cells, the bodies' sizes, the minimum distance) | the client's walk-in range test |
| `Game_POE2_CHASE_BY_ORDER` | off | `1` has an ordinary monster chase by the attack order every 6 frames, as the official server does, instead of direction moves (`0x64`), a stop and one attack order; off because server and client still walk different ways with it, back on when they agree | a chase by orders |
| `Game_POE2_NO_WAY_EVERY_FRAME` | on | `0`: a chasing monster that finds no way is told its attack again only when something round it has moved, at most 6 of them in a frame, instead of in every frame as the official server does; its client then walks off by itself | a chase by orders |
| `Game_POE2_CELL_REACHED` | off | `1` gives a walking monster the last cell whose middle it has reached, as recorded, instead of the nearest one; off until the replay of the recorded chases is no worse with it | a chase by orders |
| `Game_POE2_WANDER_RECORDED` | on | `0` also lets those wander that are immobile or wait in the ground, and ways under 4 cells | a chase by orders |
| `Game_POE2_ORDER_AGAIN_PHASE` | on | `0`: an order told again early to a monster without a way carries the header of a regular one (phase 0x0a, step 0) instead of the recorded phase 9, step 1 | a chase by orders |
| `Game_POE2_GIVE_UP` | on | `0`: an unhurt monster follows without end instead of letting go beyond its MaxAgroRange | a chase by orders |
| `Game_POE2_RUNS_AT_HER` | on | `0`: the male axe Picts and the werewolf prowlers walk at her and do not run | a chase by orders |
| `Game_POE2_HURT_GIVES_UP` | on | `0`: a hurt monster follows without end instead of letting go 10 s after it last lost life | a chase by orders |
| `Game_POE2_WAITS_AFTER_CHASE` | on | `0`: the time of a monster's own blow counts as a chase that brings it nowhere, so it can stand idle afterwards | a chase by orders |
| `Game_POE2_CHARGE_ONWARD` | on | `0`: every charge from the table ends at its goal, and a hit on her does not stop one | the charges, bosses' too |
| `Game_POE2_CHARGE_CELL_LINE` | on | `0`: a charge's run touches every cell of a straight ray, and a corner beside the client's line can end it | the charges, bosses' too |
| `Game_POE2_SPELL_GROWTH` | on | `0`: a monster spell grows per level by one of the two usual shares (0.1, 0.055), not by its stat set's own | monsters', bosses' and summoned minions' spell hits and damage over time whose data has a `growth` |
| `Game_POE2_MONSTER_CHARGES` | on | `0`: an ordinary monster's charge puts it beside her at the hit's time | ordinary monsters with a table charge |
| `Game_POE2_SHOTS_BY_ORDER` | on | `0`: a shooter or caster walks into its range by direction moves and is told its shot there, instead of being ordered to it from afar | a chase by orders of shooters and casters |
| `Game_POE2_STANDS_ITS_GROUND` | on | `0`: a shooter or caster steps back from a player nearer than 35 % of its range | shooters and casters, at any distance |
| `Game_POE2_CLASS_RANGE` | on | `0`: shots and spells begin from 50 cells and their stat instead of the range of the client's class | needs a restart; the `hand` and `beam.cells` entries of `monster-skills.json` |
| `Game_POE2_CHARGE_PAUSES` | on | `0`: a Bramble Rhoa charges again as soon as it is free and she is in range | the Rhoa's charges |
| `Game_POE2_SHOVE_FROM_NEW_CELL` | on | `0`: a mover shoves away from the cell it leaves, not from the one it steps onto | bodies that push |
| `Game_POE2_CHARGE_TOGETHER` | on | `0`: a Rhoa's charge takes no fellow along | a pack of Rhoas |
| `Game_POE2_CHARGE_NEEDS_ROOM` | on | `0`: a charge also begins into a body right before it, and is over on the spot | a pack of Rhoas |
| `Game_POE2_MONSTER_WAY_OUT` | on | `0`: a monster that stands inside another's body does not walk out through bodies; its search leaves that body out and the step is refused | a Bramble Hulk that leaps into a pack |
| `Game_POE2_HIDDEN_APPROACH` | on | `0`: the Knight-Gaunt walks up in the open, its Submerge does nothing | the Knight-Gaunt |
| `Game_POE2_PLAYER_CLIENT_REACH` | on | `0` goes back to the weapon range in world units + 2 cells for the player's melee walk-up and reach, instead of the client's range test with the player's Melee maximum (hands' distance + `attack_maximum_action_distance_+`), the step distance and the bodies (player 0/4/3, the monster's ObjectSize) | PORTING-POE2.md, "The player", *The player's melee reach* |
| `Game_POE2_CHECKPOINT_CURRENT` | off | `1` sends the current checkpoint (S→C `0x6b`) | 86 |
| `Game_POE2_CHECKPOINT_TRAVEL` | on | `0` turns off checkpoint travel on the area map (the list `0x355`, the map `0x98` kind `0x2a`, the pick `0x356`) | 86 |
| `Game_POE2_CHECKPOINT_BLOCK` | on | `0` lets the walk estimate pass through checkpoints | 86 |
| `Game_POE2_IN_AREA` | on | `0` leaves the in-area transitions (Ogham Manor's stairs) out | 86 |
| `Game_POE2_EXIT_TO_SELECT` | on | `0` leaves the client waiting on Exit to Character Selection, as before | 87 |
| `Game_POE2_BOSS_BASIC_ACTIONS` | on | the bosses' stance and emerge basic actions (`0x1c8`: the intro's ChangeToStance1 where a boss has no CTS1BossFightStart, the reset's way back to the creation stance, phase stances, emerges); `0` turns them off | 89 |
| `Game_POE2_MONSTER_DAMAGE` | 100 | the percent of their table damage that monsters and bosses deal; `50` for a comparison with the builds up to prep-9 | – |
| `Game_POE2_BOSS_DAMAGE_SCALE` | the monsters' | the factor on every boss hit, apart from the monsters'; `1` is the game's numbers | 89 |
| `Game_POE2_LATER_ACTS` | off | `1` serves Acts 2–4 and the interludes, the caravan's stop travel (`0x143`) and town connection travel (needs the game files); since wave 99 also the later towns' objects, varieties and packs (`*-later.json`), since wave 103 the Act 2/3 quest triggers | 90, 99, 103 |
| `Game_POE2_STUN_BAR` | off | `1` sends the build-up bytes of `0x1cd` and runs the client-aligned stun, freeze and electrocute bars | 92 |
| `Game_POE2_PLAYER_AILMENTS` | off | `1` splits monster hits on the player by type and applies chill, freeze, shock, ignite, poison and bleed | 92 |
| `Game_POE2_MTX_DRAW` | off | `1` draws worn cosmetics (skins, effects, attachments, pets, stats); set it for the Gateway and Auth | 94 |
| `Game_POE2_CHARMS` | on | `0` keeps charms from triggering (kill charges for charms come either way) | 95 |
| `Game_POE2_FLASK_BUFF` | off | `1` also sends the `flask_effect_life` / `flask_effect_mana` buff on a flask use | 95 |
| `Game_POE2_TOWN_REFILL` | off | `1` keeps life, mana, energy shield and the flasks full in a town every tick (the behaviour before the healing well); off, the well does it (ClientStrings 7528, 888, 889) | healing well |
| `Game_POE2_CONTAGION_DEBUFF` | off | `1` sends Contagion's debuff (`0x1eb` row 499) with the 8 implementation values its client object reads; off, no buff whose implementation reads that list is sent (the empty list crashed the client) | Contagion crash, Buff list lengths on 1.0 |
| `Game_POE2_MONSTER_SKILLS` | off | `1` gives regular monsters their whole skill set and the skill AI | 96 |
| `Game_POE2_MONSTER_DEATH_ACTIONS` | off | `1` also sends a dead monster's `0x1c8` with its death skill | 96 |
| `Game_POE2_QUEST_TRAVEL` | on | a dialogue that ends an act (AreaTransitionTo: the Hooded One's "Travel East" to G2_1, then G2_town, G3_1, G4_town, G5_1, G6_town, G_Endgame_Town) travels when the area is served (`Game_POE2_LATER_ACTS=1`, the last `Game_POE2_ENDGAME=1`); `0` only activates the waypoint | 97 |
| `Game_POE2_MODS` | `mods` | the folder the server mods are loaded from, `0` for none | Agents/docs/modding.md |
| `Game_POE2_MERCHANT_SALES` | on | `0` turns off the local buyer of the Merchant's tabs (listed items sell at their price on the next area entry; `/merchant sell` sells at once either way); listing works regardless | 109 |
| `Game_POE2_EARNINGS` | on | a sale's currency goes to the Merchant's Earnings tab, saved with the account; `0` pays it into the main inventory, and a sale that does not fit there waits | 110 |
| `Game_POE2_GRANTED_SKILL_ITEMS` | on | `0` leaves out the skill a wand, stave, sceptre or trap grants as a nested item with support sockets, its supports and its price at the vendor; tooltips seen in the client, supports not (PORTING-POE2.md, "The granted skill as an item") | granted skills |
| `Game_POE2_UNTRIED` | empty | for the lab: opens what could end the real client and has not been seen there (`InstanceSessionPoe2.Untried.cs`): the names of skills (`UnleashPlayer`) and buffs (`attrition_reservation`) with commas between, or `all` | minions |
| `Game_POE2_RAVENOUS_SWARM` | on | `0` turns Ravenous Swarm off: it does nothing, reserves nothing and the panel names no Spirit for it. The lab played it on 2026-12-27 without harm; its look was not judged | Ravenous Swarm |
| `Game_POE2_SWARM_CLOUDS` | on | Sends the task that draws the swarms' insects (`0x2ff` task 0xebc4), seen in the client on 2026-12-27; with `0` only a small cloud on the target shows | Ravenous Swarm |
| `Game_POE2_REMNANTS` | on | Sends the tasks that draw the remnants' globes (`0x2ff`, `0x300`, one task a kind), 13 kinds seen in the client on 2026-12-27; `1` shows Grim Feast's as well, which has not been seen; with `0` remnants are collected unseen | remnants |
| `Game_POE2_BARKS` | on | `0` turns off the server's NPC barks (S→C `0x1f2`: the Tree of Souls' Hooded One calls for help when the player comes within 50 cells; S→C `0x2e5`: a vendor's line after a sale and a buyback; Agents/docs/poe2-npcs.md "Barks") | barks |
| `Game_POE2_MONSTER_MODS` | off | `1` rolls the allied auras, grounds on death and trails, and sends the magic / rare glow and a rare's size | 98 |
| `Game_POE2_MONSTER_HELPERS` | the seen ones | rare monsters roll the modifiers of `Poe2ModHelper.Built` (beacons, Lightning Storms, Volatile Plants, Corpse Explosion, Periodic Immunity, Healing Nova, Lightning Mirage, Mana Siphon) and have their invisible helpers; the fire beacons, the second Volatile Plants, the first Periodic Immunity, Corpse Explosion, Lightning Mirage and Mana Siphon only with `1` or `all` (not seen right yet), `0` turns all off (PORTING-POE2.md, "The helper of a rare monster's modifier") | 98 |
| `Game_POE2_LATER_OBJECTS` | `all` | which later object types are sent (with `Game_POE2_LATER_ACTS=1`): `all` every type that can be written, `live` only those whose blob layout an Act 1 type has, `0` none | 99 |
| `Game_POE2_PASSIVE_RULES` | off | `1` allocates weapon set nodes and checks the client's point counts and connections on allocation and refund; stats of a set not in use go out as 0 | 101 |
| `Game_POE2_ASCENDANCY` | off | `1` handles the ascendancy choice once it is earned (`0x40`, a change `0x41`) and `/ascendancy`, the class byte's ascendancy bits, the ascendancy points in `0x3a` and ascendancy nodes; it turns the rules of `Game_POE2_PASSIVE_RULES` on too | 101 |
| `Game_POE2_PASSIVE_DAMAGE` | off | `1` adds the passives' increased damage to the player's hits (since 2026-12-05 by the hit's main type, with elemental and low-life increases) | 101 |
| `Game_POE2_PASSIVE_STATS` | on | the keystones, ascendancy rules and node stats of [poe2-passive-tree.md](Agents/docs/poe2-passive-tree.md) ("Added by this work"); `0` leaves the tree as waves 28 / 101 / 104 had it | passive stats |
| `Game_POE2_QUEST_OBJECTS` | off | `1` serves Act 1's quest objects (the obelisks, the rune stakes, the summon point and Una, Leitis; `quest-objects.json`), the Lute Box and the Blacksmith's Chest (even without `Game_POE2_CHESTS`), the memorial gate's trigger, and Renly's tools hand-in; the camp's bench stays `Game_POE2_BENCHES`'; with `Game_POE2_LATER_ACTS=1` also Act 2's "Ignite the Goddess" | 102 |
| `Game_POE2_REWARD_WINDOW` | on | the reward window (`0xa8`) for every offer that is not the direct hand-over of one quest item (2026-12-01; wave 102 had it off and only for several items); `0` gives the first item at once | 102 |
| `Game_POE2_OPEN_SCREENS` | off | `1` runs an NPC script's SendOpenScreen (`0x98`: the respec tree `0x41`, the currency exchange `0x44`, the ship's World panel `0` mode 3: "Set Sail" goes to Kingsmarch or any island its pins reach, from any dock) | 102 |
| `Game_POE2_ROW_BOAT` | on | `0` turns it off: "Return to Ship" on an island of Act 4 puts the player on the deck of the ship beside it, by its waypoint (S→C `0x1dd`, the stairs' teleport; [poe2-npcs.md](Agents/docs/poe2-npcs.md)) | ACT4 |
| `Game_POE2_GODDESS_BURN` | on | burns the Water Goddess in place (state burned 1, `0x2f9`) when her cinders are used, and drops the Essence of Water when burn_01's 10 s are over; `0`: she stays as she was and it falls at once | QUEST-07 |
| `Game_POE2_TOWN_SCENE` | on | enters the Act 2 caravan in the Hooded One's scene (MiniQuestStates row 13 in `0x1e` and `0x134`) from A2PerennialKingSlain until Visited-G3_1, so that the client lowers the side ramp; `0` does not (with `Game_POE2_LATER_ACTS=1`) | WORLD-06 |
| `Game_POE2_MAP_PER_INSTANCE` | on (1.0.1 only) | each character and instance gets its own world-map seed in `0x1e` (`Poe2MapChecks`), so a new one starts with the map hidden and a rejoin finds it as it was (a town goes by the character alone); the numbers handed out are kept in `data/poe2-map-numbers.json`. `0` sends 0 to everyone again: the client then shows the map explored last in that area | explored map |
| `Game_POE2_MILLER_ROOM_CLEAR` | on | no pack stands in the Miller's room until he raises his Drowned |
| `Game_POE2_EXECUTIONER_RECORDED` | on | the Executioner as recorded on the official server: one phase, soldiers by his life on the walls; `0`: the script from the guides |
| `Game_POE2_BOSS_REPICKS` | on | a boss whose script says so chooses his move anew every 6 frames on his way |
| `Game_POE2_STANCE_MESSAGE` | on | a monster is told its stance by S→C 0x1da; `0`: it stays in the one it was created in |
| `Game_POE2_PART_EVENT` | on | a boss's part goes out with the clip event that set it off (0x1fa); `0`: the plain 0x1f9 |
| `Game_POE2_ARENA_DOORS_BLOCK` | on | a boss arena's force field closes the ground (0x1f1 and the server's walk map) during the fight, and StageBlocking the way behind the Executioner until he falls; `0`: a picture only |
| `Game_POE2_QUEST_KILLS` | off | `1` (with `Game_POE2_BOSSES` off) sets an Act 1 boss's seen and kill flags and drops its quest item when the player reaches its spot | 102 |
| `Game_POE2_QUEST_BLOCKERS` | on | the quest blockers (the Grim Tangle's roots, the memorial gate, the Cemetery arena's exit gate; from `quest-objects.json`, so with `Game_POE2_QUEST_OBJECTS=1`) are sent and stop the walk estimate until their flag; one whose flag this server cannot set is left out; with `Game_POE2_LATER_ACTS=1` also the Act 2 caravan's side ramp, which the client blocks itself (held, never sent); `0` sends and holds none ([poe2-quests-act1-2.md](Agents/docs/poe2-quests-act1-2.md)) | 2026-12-04 |
| `Game_POE2_MENTOR_CONTROLLER` | on | the fallen Hooded One's HoodedMentorController is placed by him and linked (`0x2fe`, object values); `0` leaves it out | 2026-12-04 |
| `Game_POE2_INTERACTION_START` | on | a dialogue with Lachlann or Shambrin opens with their `*_interaction_start` client Function (`0x2ba`); `0` does not call it | 2026-12-04 |
| `Game_POE2_QUEST_MARKERS` | on | the rooms' server-only quest markers set their steps' seen / nearby / entrance flags when the player comes near (a capture takes its generation's markers), and opening Leitis' dialogue frees her; `0` turns both off ([poe2-quests-act3-4.md](Agents/docs/poe2-quests-act3-4.md)) | 2026-12-05 |
| `Game_POE2_COMBAT_RULES` | off | `1` turns on PoE2's hit and defence rules (accuracy, crits, armour, evasion, block, resistances with act penalties, penetration, regeneration, leech over time) | 104 |
| `Game_POE2_ENDGAME` | off | `1` serves the endgame hub, the server-side Atlas, waystone runs and map completion (needs the game files, and `Game_POE2_BOSSES=1`: without it the maps that have a boss are refused) | 105 |
| `Game_POE2_ENDGAME_OPEN` | off | `1` opens the hub to any character (test aid) | 105 |
| `Game_POE2_CRAFTING_RULES` | on | the crafting rules of [poe2-items-crafting.md](Agents/docs/poe2-items-crafting.md): Alchemy 2 + 2, Divine on implicits / uniques, Sanctification, Vaal outcomes per item kind, Chance by Chanceableitemclasses and the Omen of the Ancients, Abyss bones and their omens, fluxes, distilled emotions; `0` brings wave 72's rules back | 2026-12-05 |
| `Game_POE2_EXPERIMENTAL_WEIGHTS` | off | `1` takes 102 unmeasured numbers for guessed modifier weights (`mod-experiments.json`) | crafting |
| `Game_POE2_EXPERIMENTAL_SCEPTRES` | off | `1` lets PuppetMasterChance1 and 2 come on sceptres, against the client's own tag | crafting |
| `Game_POE2_EXPERIMENTAL_REVEALS` | off | `1` lets bones used from then on give reveals by the bone's own numbers | crafting |
| `Game_POE2_BENCHES` | on for the 1.0 client, else off | `0` turns it off, `1` on: the camp's Salvage Bench: the objects, the window, salvaging, Renly's tools hand-in (also with `Game_POE2_QUEST_OBJECTS=1`), the league flag set in the Player | 106 |
| `Game_POE2_ANIMATION_CLOCK` | on | `0` turns off the animation clock: monster, kit, boss and minion hits go back to the averaged `contactMs` / half the attack time, and the melee 0x1cd to kind 0x01 (`animation-clips.json`) | hit timing |
| `Game_POE2_ANIMATION_FALLBACK` | on | `0` makes an ACT key a variety lacks a clock gap again; on, it plays the key's Animation.dat fallback chain as the client's ACT lookup does (0x141e63680, the row's +0xa: MeleeCombo / MeleeFire → Melee, OffFrenzy → Frenzy, SpellProjectileFire → SpellProjectile → SpellAreaOfEffect), so those swings are timed by the clip the client plays (needs `animation-clips.json` from 2026-12-04) | hit timing |
| `Game_POE2_ACT_THEN_FIRST` | on | a monster swing of an ACT `then` chain is timed by the chain's first part: a later part by `Game_POE2_ACT_THEN_NEXT` (PORTING-POE2.md "Combat decodes, 2026-12-05"); `0` falls back to `Game_POE2_ACT_THEN_PARTS` | hit timing |
| `Game_POE2_ACT_THEN_NEXT` | on | a swing within 0.6 s of the last one's end is timed and moved by the next part of its `then` chain (PORTING-POE2.md "The next part of a chain"); `0`: always the first | hit timing, clip moves |
| `Game_POE2_ASKED_CLIP` | on | a monster's skill that names no animation lasts, strikes and moves by the clip its action class asks for; `0`: its cast time | hit timing, clip moves |
| `Game_POE2_ACT_THEN_PARTS` | on | only with `Game_POE2_ACT_THEN_FIRST=0`: a key whose `then` chain's parts hit at different times is a clock gap; `0` times it by its first part | hit timing |
| `Game_POE2_MONSTER_SPEED_ROLL` | on | each monster's walk estimate runs at MovementSpeed × the client's per-object roll (`Poe2MonsterSpeedRoll`: TinyMT32 keyed by [object id, the 0x2f7 type hash], uniform percent in MonsterVarieties `_75`..`_76`; needs monster-varieties.json regenerated); `0` walks it at MovementSpeed | monster positions |
| `Game_POE2_AIM_AT_START` | on | a spell or projectile volley cast at a monster leaves towards the monster's cell when the action started (the client's fire reads the action's `+0x150`, refreshed from the target object only at the start and on `update_target_location`); `0` aims at the monster's cell at the release (commit dd61069) | Spark, Lightning Arrow, all targeted projectiles |
| `Game_POE2_MONSTER_HIT_SYNC` | on | a monster's melee hit on the player whose clip times it by a `contact` event, or (the Melee class) by its damage pattern's sweep, goes queued (0x1cd kind 0x10, the swing's sequence) two server frames before that moment, so the client plays the flinch at its own contact frame (0x141e56ae0 queues it, 0x14197d780 plays it) or when its own sweep takes the player (0x141a16550 → 0x14197d6b0); `0` applies it at once at the server's contact again (2026-12-01; the earlier opt-in sent kind 0x11 at the swing's start, which the client applied at once: the early hits) | hit timing |
| `Game_POE2_MONSTER_HIT_DAMAGE_AT_STRIKE` | on | the damage of such a queued hit (the life and energy shield updates, ailments, death screen) goes one server frame before the server's strike instead of with the hit two frames before it (the 0x1cd carries no amount and the client sets the pool when it reads the 0x1cf); the life update is re-read when it goes out; `0` sends it with the hit again | hit timing |
| `Game_POE2_GLORY` | on | `0` tells the client nothing of War Banner's Glory and gives it no second skill; the reservation's own use then places the banner (poe2-gem-mechanics.md "Glory") | - |
| `Game_POE2_ACTION_SEQUENCES` | on | `0` sends every action of the player, monsters, kits, bosses and minions (0x1c8) and melee hit (0x1cd) with sequence 0xffff again, so each monster plays one fixed clip of its pool; on, each object numbers its actions 0x8001, 0x8002, … as GGG's servers do, and the clip the client picks is the one the server times | hit timing |
| `Game_POE2_PROJECTILE_HIT_ACTION` | on | `0` sends the player's projectile hits (spells, Chaos Bolt, attack-gem and bow projectiles) as kind 0x01 with no action again; on, they name the cast while it is the client's current action (kind 0x11) and else its first detached clone (kind 0x31, sequence 0xffff, index 2: `InstanceSessionPoe2.PlayerProjectileHit`). Since 2026-12-01 it also binds a monster's projectile hits (the ranged throw, kit projectiles, boss shots, a mortar's landing) to the firing `0x1c8`'s own sequence and index 2 (`InstanceSessionPoe2.MonsterProjectileHit`) | projectile hits |
| `Game_POE2_PROJECTILE_SKILL_STATS` | on | `0` sends monster and boss skill records without stats again; on, a skill whose stat set fires projectiles (`base_is_projectile` / `show_number_of_projectiles`) or a MonsterMortar kind carries its constant stats, implicit flags, `skill_behaviour_variation` / `skill_art_variation` / `damage_hit_effect_index` and `skill_fires_projectiles` / `virtual_base_number_of_projectiles` in its record (`Poe2SkillRecordStats`): the client reads a skill's stats from its record only, and with none every monster volley fired 0 projectiles | monster projectiles drawn |
| `Game_POE2_GEOMETRY_SKILL_STATS` | on | `0` sends the Geometry* kinds' records (geometry_attack / spell / trigger / projectiles / mortars, monsters and bosses) without their geometry stats again (the row itself stays with `Game_POE2_SKILL_VARIATION_STATS`); on, they carry `skill_behaviour_variation` (the row the client's Geometry action draws: without it every slam and cone used row Id 0) even with the variation switch off, `geometry_attack_arc_angle` and the area factor `total_skill_area_of_effect_radius_+%_including_final` as the client's calculators make it (PORTING-POE2.md, "GeometryAttack and GeometrySpell: the record and the shape") | monster slams, cones, waves |
| `Game_POE2_GEOMETRY_SIZE_STATS` | on | `0` no longer sends their shape's length and width, by which the 1.0 client stretches the art of slams, waves and cones (without: as long as the way to the aim); the lab saw a strip, a circle and a cone right in size, the bosses not yet (PORTING-POE2.md, "The sizes in the record") |
| `Game_POE2_START_DISTANCE` | on | `0` starts slams from the plain swing's reach again; on, a monster starts a slam only where the client starts it at once (minimum - 1 to maximum - 1 cells of the aimed cell) and its shape reaches, and walks there first (PORTING-POE2.md, "A slam starts at the client's distance") |
| `Game_POE2_LEAP_LANDINGS` | on | `0` lets the Bramble Hulk and the Demon Hulk pick the slam of their leap's landing as an attack of its own again, and the leap no longer sets it off |
| `Game_POE2_SEVERAL_CONTACTS` | on | `0`: the combos, breaths and beams of `Poe2GeometryAttack.StrikesEach` (Siro's side steps, the Rat King's roll, most flamethrowers, the disco laser, ...) hit once, not at every contact of their clip. On by our decision of 2026-12-26 |
| `Game_POE2_VOLLEY_HITS` | on | `0` gives each projectile of a volley a hit list of its own again; on, the projectiles of one volley hit a target once, unless `projectiles_can_shotgun` |
| `Game_POE2_PANEL_TOTALS` | on | The totals of the character panel, seen in the real client on 2026-12-27; `0` leaves them out |
| `Game_POE2_GEOMETRY_HITS` | on | `0` hits geometry skills with the circles, cones and lines as before; on, a kit's area move, leap slam and on-death skill, a boss's circle / cone / line move, Act 1's spells and triggered parts, the late bosses' spells and Beira's spike explosions hit in the skill's GeometryAttack row's shape, placed and expanding as the client's (`Poe2GeometryAttack`). Needs bosses.json and monster-skills.json regenerated with "geometry" | monster and boss area hits |
| `Game_POE2_PROJECTILE_COUNT` | on | `0` keeps the earlier counts (a spell's base + supports, an attack's hit count, 8° attack fans) and records without the count; on, the server's projectile count is the client's volley count (`Poe2ProjectileCount`: 0x141b1b390, 0x141b1b230, the calculator 0x142338b80 of `unscaled_number_of_additional_projectiles`), monster and boss records carry `unscaled_number_of_additional_projectiles`, a player projectile gem's record carries its count, release and fan stats, and an attack's volley fans as the client's (PORTING-POE2.md "Projectile count and monster projectile flight") | additional projectiles, multi-projectile volleys |
| `Game_POE2_ORB_SKILL_STATS` | on | `0` sends Orb of Storms' and Solar Orb's records without the orb's stats and keeps the earlier server orb (first bolt a second in, no limit, no leash); on, the record carries what the client's StormCloud / SolarOrb action reads (`skill_effect_duration`, the bolt or pulse period, the hit count, the orb limit, the radii, the placement range, the chain count: `Poe2SkillRecordStats.PlayerOrbStats`), so the client's orb has a duration and ends, and the server's orb follows the client's rules on the same numbers (PORTING-POE2.md "The sustained orbs") | Orb of Storms, Solar Orb |
| `Game_POE2_MONSTER_PROJECTILE_FLIGHT` | on | `0` flies monster projectiles as before (a straight line from the monster's cell, CollisionRadius + 1.5 cells wide; a mortar at the player's cell after distance / speed); on, each projectile of the client's volley (`Poe2MonsterVolley`: count, release 30 units ahead, fan, range 150 cells or UseTargetLocation's fan point, cell steps) strikes the player only when a stepped cell touches the player's cell then (CollisionRadius against the player's body 4), naming its clone 2 + k; a mortar shell lands at its fan point. Needs `useTarget` in monster-skills.json / monster-varieties.json (rerun the generators), else it keeps the earlier line and logs a gap | monster throws, kit shots, boss shots, mortars |
| `Game_POE2_RECORD_ACCURACY` | on | `0` leaves the player's accuracy out of the attack skills' records; the client then rolls its arrows' hits at 5 % and they fly through the monsters |
| `Game_POE2_BEAM_TIME` | on | `0` deals the damage of Lightning Arrow's beams and their chains at once with the arrow's hit, not 0.0775 s a beam later |
| `Game_POE2_PROJECTILE_GEOMETRY` | on | `0` keeps the earlier projectiles: straight from the player's cell, the server's own 30° / 70° fan, a monster struck within 4 cells of the line; on, the player's spell projectiles start at the clip's contact position turned by the player's facing, fan as the client's (atan(60 / distance)), step the client's cells and strike by the client's touch test (ObjectSize + CollisionRadius), and the wand and bow projectiles use the same touch test (PORTING-POE2.md "Projectile flight and collision"); since 2026-12-04 a gem attack's volley also leaves from the client's release at its Projectiles row's speed when the row is known by name, grenades burst at the aim after their fuse and ground-targeted shots that never collide land at the aim (PORTING-POE2.md "Aim at the own cell and point-blank releases") | Spells, Spark, wand / bow projectiles, gem projectile attacks |
| `Game_POE2_SPARK_PATHS` | on | `0` flies Spark's sparks straight from the player as before; on, each spark flies the client's own wandering path (same seed: the action sequence, the clone index, the repeats, the player's id; same legs, corridor and end), so the server strikes what the client draws (PORTING-POE2.md "Spark's sparks") | Spark |
| `Game_POE2_OWN_CELL_AIM` | on | a projectile skill (spell or attack) aimed at the player's own cell goes where the client's projectile action sends it: its start moves the target cell by a seeded draw (the action sequence, the clone index, the hit count, the repeats, the player's id: always the same way for one player, about 60 cells off) and turns the player to it, and the release does it again when the player stands on the target then; `0` keeps the earlier own-cell rule (a fixed direction). With `Game_POE2_PROJECTILE_GEOMETRY` the release also walks the spawn out from the player's cell (walls stop it) and, for Spark, Essence Drain and the arrows (`check_for_targets_between_initiator_and_projectile_source`), pulls it back onto the nearest monster in the corridor to the hand, so a point-blank cast strikes it (PORTING-POE2.md "Aim at the own cell and point-blank releases") | Spark, Lightning Arrow, all projectile skills |
| `Game_POE2_PROJECTILE_HIT_CAST` | on | `0` names the cast's detached clone on every player projectile hit, as before 2026-12-01's second pass; on, a hit while a cast of that skill is the client's current action names the cast (kind 0x11): the clone lives only 110–160 ms past the contact, so most hits found no action (poe2-client-messages.md "Which action a `0x1cd` plays with") | projectile hits |
| `Game_POE2_PROGRESSION_RULES` | off | `1` turns on the endgame death penalty, the level 95+ penalty and the instance monster memory of the campaign's areas (the endgame's maps have it without the switch) | 107 |
| `Game_POE2_HINEKORAS_LOCK` | off | `1` lets Hinekora's Lock be used: the item then answers the client's preview (`0x2ce`) with what a currency will make of it; an item locked before stays locked either way | ITEM-08 |
| `Game_POE2_SPAWNED_OBJECTS` | on | a boss's GeometryTrigger move whose part is a SpawnObject skill (Beira's spike fields) creates the part's objects (0x2f7) at the trigger points the client's generators give, each hitting at its clip's contact; `0` keeps the script's circles (PORTING-POE2.md wave 76, *Spike fields*). Also the regular monsters' kits (FungalCascade's mushrooms, the vine pod: PORTING-POE2.md, *Spawned objects of the regular monsters*). Needs bosses.json and monster-skills.json regenerated with their "trigger" / "spawn" / "beam" | wave 76 |
| `Game_POE2_BOSS_TRIGGERED_PARTS` | on | a boss's GeometryTrigger move whose part the client draws itself (a GeometryAttack / GeometrySpell, a projectile or a mortar: the Brambleghast's vine cascade, Candlemass's candles, Asinia's mortars) starts that part on the client at each trigger point with S→C `0x1f9` (flags `0x0418`); `0` sends nothing there (the server's hits stay) (Agents/docs/poe2-act1-bosses.md) | wave 76 |
| `Game_POE2_BOSS_BODY_MOVES` | on | a boss leap or dash (DashToTarget / DashAttackToTarget: the Putrid Wolf's jump, Draven's dash, the Crowbell's leap), charge (ShieldCharge, 2026-12-05: the Miller's three, the Crowbell's bell charge, Ekbab's stampede, from the action's start to `shield_charge_extra_distance` past the target at the charge's speed) or teleport (Teleport: the Devourer's eruption, the King in the Mists) moves the server's estimate as the client's action moves the boss (between `leave_ground` and `hit_ground` to the end `0x141b0e240` works out; a teleport to the `0x1c8`'s target cell at the first contact), its record carries the distances the client reads, and its hit lands where it lands; `0` keeps the boss where the server has it and the records without those stats (Agents/docs/poe2-act1-bosses.md, "Body moves") | wave 76 |
| `Game_POE2_DODGE_DIRECTION` | off | `1` sends `monster_dodge_direction` in the record of a monster_dodge skill, so that Phanos, Remius, the MutantBird2 and the Scientist3 families dodge forward, back and to the right too; off, the client makes every dodge to the left and the server follows that (PORTING-POE2.md, "Every boss's clips") | 2026-12-27 |
| `Game_POE2_BOSS_WEB_MOVES` | on | the boss behaviour taken from poe2wiki.net because the client cannot hold it ([poe2-boss-fights-web.md](Agents/docs/poe2-boss-fights-web.md)): moves the pages chain (the Miller's swipe after a charge, Count Geonor's Frost Cleave after a missed Impaling Charge) and Beira's Icicle Cleave sweep (GAHagBossIcicleCleave at the shards' first contact); `0` turns them off (the thresholds the pages give stay) | 2026-12-05 |
| `Game_POE2_BOSS_TRIGGERED_PARTS` | on | a boss's GeometryTrigger move whose part the client draws itself (a GeometryAttack / GeometrySpell, a projectile or a mortar: the Brambleghast's vine cascade, Candlemass's candles, Asinia's mortars) starts that part on the client at each trigger point with S→C `0x1f9` (flags `0x0418`); `0` sends nothing there (the server's hits stay). Also Beira's revive wave (EGCarrionCroneRevive at `revive_wave`) (Agents/docs/poe2-act1-bosses.md) | wave 76 |
| `Game_POE2_BOSS_TRIGGERED_SHOTS` | on | a boss move whose clip releases a projectile skill of its own at each contact (Beira's ice spears: HagBossIceSpear from HagBossIceSpearBarrage) starts that skill on the client with S→C `0x1f9` at the player (target object) and names it on the shot's hit; `0` leaves the shots the server's alone (the spears invisible, as live 2026-12-01) | Beira 2026-12-04 |
| `Game_POE2_BOSS_DAEMONS` | on | a boss's GeometryTrigger move whose part is a `move_daemon` skill (Beira's frost waves: MDCarrionCroneWave) wakes the part's daemon monster at each trigger point (no AI, no damage taken), moves it away from the boss at the clip's `move_daemons` event and removes it when the clip ends; `0` (or no daemon in monster-varieties.json) keeps the script's crawling ring. Needs bosses.json ("daemon") and monster-varieties.json regenerated | Beira 2026-12-04 |
| `Game_POE2_SKILL_VARIATION_STATS` | on | every boss and monster skill record carries its GrantedEffects variations (`skill_behaviour_variation` …), not only a projectile's or mortar's: the client's GeometryAttack (`0x141998e60`), ExecuteGEAL (`0x1419d5190`), MoveDaemon and GeometryTrigger actions find their row by it; `0` sends them for projectiles and mortars only, as before | Beira 2026-12-04 |
| `Game_POE2_PROJECTILE_CONTINUATION` | on | the player's projectiles (spells and gem attacks) pierce, fork and chain with their gem's and supports' budgets in the client's order (pierce, fork 2 at ±45°, chain within 60 units), and the record carries the counts the client reads; `0` keeps the gems' own pierce and chains only ([poe2-gem-mechanics.md](Agents/docs/poe2-gem-mechanics.md)) | Pierce, Chain, Fork supports 2026-12-05 |
| `Game_POE2_SUPPORT_DURATION` | on | the supports' skill effect duration on the skills' durations (spells' parts, minions, curses, offerings, warcries, heralds), `base_limit_+` on a minion limit, `supported_minion_skill_gem_level_+` on the minion level; `0` leaves them | More / Less Duration, Overabundance 2026-12-05 |
| `Game_POE2_SUPPORT_AILMENTS` | on | the supports' ailment chance, effect, duration and "never" on the spells' chill, freeze, shock and ignite, and their bleeding and poison (spells and gem attacks) at GameConstants' rates; `0` leaves the skills' own ailments only | Ignite, Bleed, Poison supports 2026-12-05 |
| `Game_POE2_SUPPORT_MINIONS` | on | a supported minion gem's minions get the supports' life, damage and damage taken "more"; `0` leaves them | Feeding Frenzy, Meat Shield 2026-12-05 |
| `Game_POE2_SUPPORT_SPIRIT` | on | a persistent skill also reserves its spirit-reserving supports' Spirit (Thornskin I 20); `0` the skill's own only | Spirit supports 2026-12-05 |
| `Game_POE2_TILE_HEIGHTS` | on | a tile's NPC that stands more than 20 units off the terrain is served at the height its `.tmd` record gives: the Water Goddess on her altar, the notices and glyphs on walls ([poe2-tile-objects.md](Agents/docs/poe2-tile-objects.md) "Off the terrain"); `0`: all on the terrain as before 2026-12-27 | the goddess lies on her altar; not seen in the client yet |
| `Game_POE2_TILE_NPCS` | on | the NPCs a tile's `.tmd` places (Act 1's story glyphs: the camp's "Proclamation", the Grelwood's "Count's Sentencing", Root Hollow's "The Way Out"; [poe2-npcs.md](Agents/docs/poe2-npcs.md) "Tile NPCs"), each with its record's model as the client names it (`<mesh>;<.ao>`), from the level's generation (a captured area takes its generation's); `0` leaves them out | story glyphs |

Waves 91, 93 and 100 have no switch (the level generator's new parts touch no Act 1 area; the tree's alternative ids
are framing only); wave 103 rides on `Game_POE2_LATER_ACTS`, with `Game_POE2_BOSSES=1` for its fights. Two changes are
always on: the ES recharge delay of 4 s and the leech cap (wave 104), and Resurrect sending the mana (wave 107). Script
inputs of waves 90 and 99, off unless set: `POE2_LATER_ACTS=1` (`monster_varieties.py`), `POE2_EXTRA_OBJECTS=<file>`
(`server_objects.py`), `LEVELGEN_SERVE_POINTS=1` (`lg.ps1 poe2 serve`), `LEVELGEN_OBJECTS_OF=<regex>` (`lg.ps1 poe2
objects`).

**Chat commands for testing** (type them in the chat box, Enter):
- `/ascendancy [name | 1-3]` (wave 101, `Game_POE2_ASCENDANCY=1`): lists the class's ascendancies and the points, or
  sets one, without the trial, the flag and the gold the window's own choice needs (no server message opens that
  window). It sets no quest flag, and says so. Ascendancy points come from `Game_POE2_QUEST_FLAGS=AscendancyPoints1,AscendancyPoints2`;
  `CanRespecAscendancy` there allows a change.
- `/atlas` (wave 105, `Game_POE2_ENDGAME=1`): shows the Atlas; `/atlas hub` travels to The Ziggurat Refuge once unlocked
  (or with `Game_POE2_ENDGAME_OPEN=1`); `/atlas run N` (in the hub) spends the first waystone of the main inventory on
  node N's map, once the server has made its level; `/atlas enter` goes back into the open map, without limit. Opening another map closes the old one's town
  portal.

## Waves 80–107: what to check live

Each wave's "To check live" in PORTING-POE2.md has the steps; in short:
- Hit latency (`Game_POE2_PRECISE_FRAMES`, `Game_POE2_PLAYER_DUE`): a fight with `Game_POE2_TRACE=1`, the recorder and
  `poe2-hit-timing.js`, then `scripts/re/poe2/hit_latency.py` against the numbers in
  [poe2-hit-latency.md](Agents/docs/poe2-hit-latency.md); no hitch in the monsters' walks and swings; the life drop of a
  monster's hit still with its strike.
- Wave 80: the Mud Burrow's larvae drop from the ceiling or leave their burrows near the player, and only then; the
  first chase after an emerge moves them; the aggro sounds.
- Wave 81 (`Game_POE2_GROUND_EFFECTS=1 Game_POE2_GROUND_OBJECTS=1`): Ice Nova's chilled ground draws with no
  "Buffer Underflow" and fades after 8 s; whether the time is seconds; a boss's ground hurts while standing in it.
- Wave 82 (`Game_POE2_STUN=1`): the heavy stun animation for 2 s; the stun bar's "stunned" state; the player light-stunned
  by several zombies: its directional flinch for 0.5 s, no Client.txt "doesn't have the animation" line, no desync
  (`scripts/re/frida/poe2-trace-stun.js`).
- Wave 83: a cooldown skill greys and sweeps; the uses counter (Frost Wall, Blink) and whether uses come back one at
  a time; recovery from supports and passives; Hourglass.
- Wave 84: a held Chaos Bolt swept over a monster (no cut cast); a held Punch going on after a kill; Flameblast's
  stages while re-aiming; `0x1ac` or `0x1ad` on a key release; whether `0x1a9` appears.
- Wave 85: body reach and resync (`track_monsters.py`). Monster bodies on the client: whether pack members overlap on
  the client with today's server (`track_monsters.py record` on a pack; the 2026-11-29 tracks did), and why the client
  skips them although Monster.ot sets `blocking` (`poe2-move-path.js` logs each re-path; the leads are in the section);
  the Gateway's CPU with 20+ chasing monsters.
- Wave 86: the lit current checkpoint (`Game_POE2_CHECKPOINT_CURRENT=1`); travel on the area map (a click on a lit
  checkpoint opens it, a node picked sends wire `0x356`); Resurrect after a travel; Ogham Manor's stairs. In an endgame
  map, the boss's checkpoint: its minimap icon and "Travel to Boss Checkpoint" on the area map.
- Wave 87: Exit to Character Selection; no "not framed" lines on entering; the sprint option; flasks in town; any
  "client error report"; the passive tree's alternative Choose / Confirm ids.
- Wave 88: seed-1 traces of the later acts against the generator (`Game_POE2_TOUR`, `lg.ps1 poe2 diff`).
- Wave 89 (`Game_POE2_BOSSES=1`): Beira leaves her pre-emerge idle at the fight's start (CTS1BossFightStart, her 23rd
  Actor skill `0x117`), casts her ice spear barrage (ice_spear_combo_01, five spears), raises her wolves after 80 % (one
  per contact of raise_freeze_01, each climbing out of the ground with a beam from her, then reviving about 3.6 s after
  her cast and fighting about 3 s later) and
  goes back to the pre-emerge idle (`ChangeToStance2`, `0x200016c4`) when the player dies; the big bar leaves the screen on
  the death; her head drops without a crash; emerges of woken adds; `Game_POE2_BOSS_DAMAGE_SCALE=0.5` halves boss hits.
- The mana pool index of `0x1cf` (the code sends 1, which wave 93's reading of the Life handler confirms): mana
  updates land on the mana globe.
- Wave 90 (`Game_POE2_LATER_ACTS=1`): G2_1 by the World panel from the camp, then the caravan: does a pin click send
  `0x143` or `0x5b`, and what does the client expect after `0x143`? Exit indexes in later towns; the Act 3 camp's three
  exits; Act 4's boat; the Act 2–4 NPCs after `POE2_EXTRA_OBJECTS`.
- Wave 91: seed-1 traces of `MapCrypt 1` (the shrine roll), `P3_1 1` (Incursion), `G2_7 1` or `G3_12 1`
  (`MatchAllTileKeys`), `G2_1 1` / `G3_2_1 1` (the trimmed world-map pre-pass).
- Wave 92 (`Game_POE2_STUN_BAR=1`): Heavy Strike fills a monster's stun bar, it decays after 8 s, a full bar stuns
  (once; a disconnect on `0x1cd` means the bytes are wrong); freeze and electrocute from Ice Nova and Spark; whether
  the client's primed thresholds (10/30/40/50 %) are what the code's 40/50/60/70 % should be. With
  `Game_POE2_PLAYER_AILMENTS=1`: the ailment buffs on the HUD from Grave Skeleton casters and Rusted Soldier archers; a
  charm moved into the flask bar.
- Wave 93: a node applied on the Genesis Tree logs "passives: Genesis tree: ..."; no "not framed" line after it.
- Offline shop (1.0.1). Use `/shopback` or `/shopback list 2` to inspect receipts. Unequip
  the parts added by a purchase, then use `/shopback <number>` in the same area. Only the new
  parts should disappear, with one credit of the actual price. A later overlapping grant
  invalidates the older receipt. Mixed packs, services, boxes, guild purchases and previous
  sessions do not create eligible receipts. Check that a refused pick preserves the worn list.
  A synchronous save error should not charge for a cosmetic pack. Gateway saves remain queued.
  With session measurement enabled, check `shop_purchase`, `shop_return` and `shop_cosmetic`.
  The skill-specific picker reports that binding is unavailable.
- Optional offline catalogue copy on .NET 10 (local input only).
  `dotnet run --project scripts/dev/shop-view -- source.json offline.json` writes a new file for
  a launcher that consumes a separate catalogue. It removes the 13 known personal and guild
  hideout pairs, both music players and the guild member bundle. Skin transfers stay visible
  and protected against charges. The Gateway cannot change the client's web catalogue.
  The command never installs the result. Keep both files outside the repository.
- Wave 94 (`Game_POE2_MTX_DRAW=1` for the Gateway and Auth): a body armour skin, a weapon effect, attachments, a pet
  that follows, footprints, the character screen.
- Wave 95: flask charges per kill (half a charge per normal kill, 2 magic, 10 rare); Seething at low life; with
  `Game_POE2_CHARMS=1` a Golden Charm on a rare kill; charges from Killing Palm, their 15 s and death;
  `Game_POE2_FLASK_BUFF=1`.
- Wave 96 (`Game_POE2_MONSTER_SKILLS=1`): the client accepts a regular monster's full Actor list on entering Clearfell
  (the main risk); the ranged larvae's mortar; triggered parts; the Fungal Zombie's explosion.
- Wave 97: RenlyIntro at the gate, then Renly at the forge; the rewards (gem, 100 gold); the gossip after Met-Renly;
  the lute leaving on delivery; "Travel East" lights G2_1.
- Wave 98 (`Game_POE2_MONSTER_MODS=1`): the blue and gold glows, a rare 10 % larger, aura nameplates, fire resistance.
- Wave 99 (`Game_POE2_LATER_ACTS=1`): the Act 2–4 and interlude towns' NPCs with no crash (note any
  type that crashes); each later vendor's buy window on its own shop; the
  caravan's door at the council ramp, with the connection's index; the side ramp (seen live on 1.0: up and closed before
  the Perennial King, down and open to the Hooded One after, closed again once G3_1 was visited).
- Wave 100: seed-1 traces of `G2_10_1 1` or `MapSeepage 1` (priorities), `P3_5 1` or `MapAlpineRidge 1` (FileGroups),
  `MapUberBoss_CopperCitadel 1` against `MapCrypt 1` (no shrine draw), `G4_1_1 1` (ShipPlugin's sub-area).
- Wave 101 (`Game_POE2_PASSIVE_RULES=1`): `0x3c` byte 5 on set I / II nodes, the node kept on its set, "Weapon Set"
  points, the sheet following a swap, a multi-node Apply not refused; with `Game_POE2_ASCENDANCY=1` and
  `AscendancyPoints1`, `/ascendancy Titan` and an ascendancy node; whether anything sends `0x41`.
- Wave 102: Renly's TheMiller (option 1, one Uncut Skill Gem) and TheOutcast's charms (Finn, option 17) open `0xa8` on
  the `0x600` grid; whether the pick is `0xa9` (dragging the choice into the inventory) or `0xad` and whether the
  emptied grid closes the window. With
  `Game_POE2_OPEN_SCREENS=1`, the Hooded One's respec opens the tree (`0x98` kind `0x41`, 1) in refund mode. With
  `Game_POE2_QUEST_OBJECTS=1`: each quest object's blob with no crash (the obelisks and the summon point with
  ControlZone, the stakes, Leitis, Una), visible and clickable; Leitis after the Executioner and her ReturnToClearfell;
  the Lute Box drops the Lute; three stake clicks release the Hooded One. With `Game_POE2_QUEST_KILLS=1` (bosses off):
  an Act 1 boss's spot sets its flags and drops its item.
- Wave 103 (`Game_POE2_LATER_ACTS=1 Game_POE2_BOSSES=1`): Rathbreaker's kill opens Zarka's "Earning Passage"; Jamanra
  at the gates opens "Dispelling the Sandstorm"; the Flame Ruby leaves on hand-over; caravan stop 3 accepted with "Use
  the Horn" after; Oswald hidden before his introduction; no "Find a Relic Altar" on boarding; Doryani's dialogue opens
  Alva's.
- Wave 104 (`Game_POE2_COMBAT_RULES=1`): what a missed attack and an evaded hit should send; the panel's resistances
  with the act penalty; ES recharging 4 s after damage; monster ailment durations; Dexterity's +8 accuracy.
- Wave 105 (`Game_POE2_ENDGAME=1`): `/atlas hub` loads the hub; what the hub's device or waypoint and the World panel's
  endgame town button send; what the Atlas panel shows without the server's blocks, and whether a node's Traverse
  arrives (the log's "Atlas panel: Location"); `/atlas run N` with a waystone,
  completion by a boss or the rares, `/atlas enter`, the rescue to the hub.
- Wave 106 (`Game_POE2_BENCHES`, on for the 1.0 client): the bench and its helpers with no error; with `CraftingBenchToolsUsed` the tools
  drawn and the bench targetable (else the league set or bit); `0098 00 47`, the window and the hammer cursor; `007A`
  salvaging an armour into Scraps and a Shard; `0371 00 47` on close (framed, read as code `0x36e`), with no "not
  framed" line after either; the Reforging Bench's `0x98` kind `0x3e` and its confirm message. With
  `Game_POE2_QUEST_OBJECTS=1` too: the Blacksmith's Chest's tools handed to Renly light the bench on the next entry.
- Wave 107 (`Game_POE2_PROGRESSION_RULES=1`): killed monsters stay dead on re-entry within 8 min, a fresh area after more than 15;
  the mana globe full after Resurrect (always); whether the client plays the level-up on the `0x2f9` alone.
