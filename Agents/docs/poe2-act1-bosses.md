# PoE2 Act 1 bosses: how each skill reaches the client

Every Act 1 boss of `data/poe2/bosses.json` (WorldAreas G1_* `Bosses_MonsterVarietiesKeys`, the King in the Mists and the
phase forms), each skill its script uses, how the data and the client deliver it, what the server sends, and its status.
Steam build 26744644, 2026-12-04. Code: `src/GameServer.Core/Protocol/Instance/Bosses/BossesAct1.cs`
(`Act1BossScripts`), `GeometryTriggerPoe2.cs`, `InstanceSessionPoe2.Bosses.cs`, `BossBodyMovesPoe2.cs` and
`InstanceSessionPoe2.BossBodyMoves.cs`; tests `BossesAct1Poe2Tests`, `Act1BossDeliveryPoe2Tests`,
`GeometryTriggerPoe2Tests`, `BeiraSkillDeliveryPoe2Tests`, `BossBodyMovesPoe2Tests`. The framework is PORTING-POE2.md
Steam build 26744644, 2026-12-03. Code: `src/GameServer.Core/Protocol/Instance/Bosses/BossesAct1.cs`
(`Act1BossScripts`), `GeometryTriggerPoe2.cs`, `InstanceSessionPoe2.Bosses.cs`; tests `BossesAct1Poe2Tests`,
`Act1BossDeliveryPoe2Tests`, `GeometryTriggerPoe2Tests`, `BeiraSkillDeliveryPoe2Tests`, `BeiraFullSkillsPoe2Tests`. The framework is PORTING-POE2.md
waves 75 / 76 / 89; regular monsters are in [poe2-monster-skill-delivery.md](poe2-monster-skill-delivery.md).

## The delivery kinds

| Kind | Who draws it | What the server sends |
|---|---|---|
| action | the client plays the skill's Animation clip (and its .ot's voice lines and decals) | `0x1c8`; the hit at the clip's contact (or the script's telegraph time) |
| projectile / mortar | the client, from the `0x1c8` | `0x1c8`; its own copy of the shot or a circle at the landing. Whether the client draws a monster projectile is open (owned by the projectile agent) |
| triggered part | the client runs the part (GeometryAttack / GeometrySpell art, a projectile, a mortar, an ExecuteGEAL's MiscAnimated) from S→C `0x1f9` at each trigger point; the part's row comes from its record's `skill_behaviour_variation` | the trigger points of the GeometryTrigger row (`GeometryTriggerRun`), `0x1f9` per point (`Game_POE2_BOSS_TRIGGERED_PARTS`, on), a circle hit there (radius ours: the parts' GeometryAttack rows are not decoded) |
| triggered shot | the client fires a projectile skill the boss's clip releases at each contact (no data link: the server's AI) from S→C `0x1f9` | `0x1f9` of the shot's skill at the player (target object) per contact, the server's shot named after that action (`Game_POE2_BOSS_TRIGGERED_SHOTS`, on) |
| spawned object | the server (SpawnObject `+0x4d` = 2: the client refuses to spawn it) | `0x2f7` of the MiscObjects type at each point, removed after its default clip (`Game_POE2_SPAWNED_OBJECTS`, on) |
| daemon | the server: a move_daemon part's monster (MoveDaemon row → MonsterVarieties), the client only draws it | a dormant daemon woken at each trigger point (no AI, no damage taken), walked away from the boss at a clip event, removed when the clip ends (`Game_POE2_BOSS_DAEMONS`, on) |
| summon | the server | a dormant add woken (`0x2f7`): at the trigger points when the summon is a GeometryTrigger part, else round the target |
| stance / emerge | the client's basic action | `0x1c8` with the ActionTypes basic-action id (wave 89); an Emerge keeps the woken monster busy for its Emerge clip |
| body move | the client's DashToTarget / Teleport action moves the boss (lockstep, from the `0x1c8`) | the `0x1c8` (a teleport's target cell is its end, no target object); the server's estimate follows with no walk message, the circle or line hit lands where the boss lands (`Game_POE2_BOSS_BODY_MOVES`, on; "Body moves" below) |
| bar / phase | BossBase.ot's StateMachine | `0x2f9`: `boss_life_bar`, `first_aggro`, `disable_life_bar` on a reset, the script's states; `dead` at the death |

The phase thresholds are not in the client (the `.ais` AI files are server-side and not in the bundles; ActiveSkills
`AIFile` / `AiScript` name them; no stat, MonsterVarieties column or `.ot` handler of an Act 1 boss tests its life: the
`.ot` files' only life reads are `GlobalAudioParamEvents life_percent_param`, the music): every threshold below is a
guide's (maxroll, poe2wiki) or ours, as the script says. What the data does give is how each phase change looks: the
stance its ACT names, the action whose clip is the transformation and the events in it (below, per boss). The fight's
start is BossBase.ot's
`CTS1BossFightStart` (GrantedEffects 2735, every boss's `"starting"` skill) for a boss created in a stance of its own;
the death plays the `.ot`'s `on_death` lines on the client from `dead` and the Life component.

Status words: **built** (sent as the data says), **built, ours** (sent, a number in it is ours), **action only** (the
clip plays; what the skill triggers is not delivered), **gap**.

## The Bloated Miller (G1_1, level 1)

Since 2026-12-27 the fight follows one recording of the official server (PORTING-POE2.md, "The Miller as recorded"): the table charges instead of the shield charges, the enraged one from 60 % life, no
stance change. `Game_POE2_MILLER_RECORDED=0` brings back the script this table describes.

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| SwollenMillerMeleeCombo2 / Slap / Backhand / TrampleCombo | `melee` (DoubleStrike, HeavyStrike, Backstab, DualStrike) | action | melee at the clip's contact (TrampleCombo a 15-cell circle round him, twice: at 1.03 and 1.94 s of its clip) | built |
| SwollenMillerSlam | `geometry_attack`, GroundSlam (slam_01 contact 1803 ms), melee_range_+ 45 | action | a 45 × 6 line | built, ours (shape) |
| SwollenMillerChargeNear / MediumNear / Far | `shield_charge` (ActionTypes ShieldCharge), no Animation; `shield_charge_extra_distance` 0 / 25 / 50, `base_movement_velocity_+%` 69, `base_deal_no_damage`, `shield_charge_continue_past_target` | body move | the run from the action's start to the player's cell + 0 / 25 / 50 cells at MovementSpeed × 1.69 (16 → 27 cells/s), no walk message, cut by the walk map; no hit of its own; a melee of his follows when it reaches ("Charges a short distance before swiping", web:poe2wiki) | built, off by default (`Game_POE2_SHIELD_CHARGE`: the client does not make the run; its start, stop and speed are measured, "Live client" below; ranges ours; [poe2-boss-fights-web.md](poe2-boss-fights-web.md), "ShieldCharge") |
| TCSwollenMillerChargeEnraged | `table_charge` (TableCharge), ChargeStart | body move | a line hit | gap: measured ("Live client" below), not followed; its side step is not decoded |
| GTSwollenMillerZombieSummon | `geometry_trigger` 492 → SSMMillerZombieHoardSpawn (alternate_minion 1046, 1 each), SummonMinion (get_angry_01 contact 928 ms) | summon at trigger points | ten Drowned over 2 s from the contact, of four kinds (unarmed or with an axe, each with and without Physics) as one of the two calls recorded for that threshold had them (`Game_POE2_MILLER_DROWNED_KINDS=0`: the unarmed one alone), a random turn round him (direction 7), 25–70 cells out, a refused point drawn again (retry); each stands on the nearest cell with room for its size (walk value above object_size, `StandingCell`), or it finds no way out | built (10 adds); the choice of the nearest cell is ours |
| Enrage | ChangeToStance2 (SwollenMiller.act `ChangeToStance2 = get_angry_01`; stance2: `movement_speed` 386.4 against 175, Run `run_01`) at 50 % | stance | basic action | built, threshold ours (poe2wiki gives none) |

### Charge measurements (BOSS-03)

On 24 December 2026, the [server test](../../tests/GameServer.Core.Tests/BossBodyMovesPoe2Tests.cs)
isolated each scripted move with a stationary player and one sample per millisecond. A second
run substituted the private PoE2 1.0 **Steam build 27643583** boss table for the synthetic one.
The arena, monster stats, forced stun and input remained controlled. Both runs started each
action at 250 ms with the Miller at (200,200). Contact means the first loss of player life
relative to that action. The actor IDs below come from the staged table.

| Effect | Fixture row | 27643583 row / actor skill ID | Player cell | Clear | Wall behind player | Wall before player | Heavy stun or death |
|---|---:|---|---|---:|---:|---|---|
| SwollenMillerChargeNear | 8209 | 8220 / 259 | (218,200) | 800 ms | 800 ms | No hit | No hit |
| SwollenMillerChargeFar | 8211 | 8222 / 268 | (240,200) | 800 ms | 800 ms | No hit | No hit |
| TCSwollenMillerChargeEnraged | 3280 | 3285 / 276 | (232,200) | 1000 ms | 1000 ms | No hit | No hit |

Previously all three scripted charges dealt damage through the solid column at x = 209
and while the Miller was heavy-stunned. The server now checks the straight route to the
player at contact and cancels the queued charge on heavy stun. A wall at x = 209 or one
cell before the player stops damage. A wall one cell behind the player allows the original
hit. Separate heavy stun and death controls interrupt the wind-up at +200 ms.

The boss remained at (200,200) at each damaging contact. At +1100 ms it was at (203,200)
on clear and blocked routes and (200,200) for both interruptions. The line fallback has no
landing event. These last positions reflect subsequent movement.

Run `dotnet test tests/GameServer.Core.Tests -c Release --filter FullyQualifiedName~Sample_Miller --logger "console;verbosity=detailed"`
for the synthetic cases. To repeat the comparison in a disposable checkout, replace the
fixture's `Poe2Bosses.Parse` call with `Poe2Bosses.Load` of the private stage's
`data/poe2/bosses.json`. Match each skill by effect name because the row numbers differ.

#### Reading the server trace

With the optional Gateway combat recorder enabled via `Game_POE2_MEASURE_DIR`, the
`run` header reports the protocol profile and the build declared in the monster animation
file. A missing stamp stays null. Earlier Gateway traces always named build 26744644.
Neither header establishes the build of a connected client.

Match `boss_charge_start` to `boss_charge_check` by encounter, actor, skill and action
sequence. The first row gives the starting cell, aim and planned contact time in seconds.
The second gives both positions at the check, life lost and any refusal (`blocked` or
`interrupted`). A fight that ends before the check may have only the first row. A null
landing means the server has no landing event. Keep this distinct from the boss position
at contact. Check the final dropped-event count before interpreting an absent row.

#### Riverbank seed 1

On 24 December 2026, the [Gateway regression](../../tests/GameServer.Gateway.Tests/RealWorldPoe2TestsMiller.cs)
generated the Riverbank from Steam build 27643583 (tile hash 3935790039). The server placed
the Miller at the map boss point (1247,1204) with the level 1 monster, skill, hit and animation
records. It isolated one charge per run. Each stationary player position was reachable from
the entrance. In the blocked cases an obstacle in the generated terrain interrupted the
direct route. The test added no walls.

| Charge | Clear target | Hit message and life loss after start | Blocked target | Blocked result |
|---|---|---:|---|---|
| Near | (1240,1187) | 800 ms | (1243,1186) | No hit or life loss |
| Far | (1231,1167) | 800 ms | (1287,1208) | No hit or life loss |
| Enraged | (1238,1173) | 1000 ms | (1241,1173) | No hit or life loss |

All six actions began at 250 ms. The boss stayed at the starting cell through each damaging
contact. The server recorded no landing. At +1100 ms the boss was at (1246,1203) except in
the blocked Far case, where it was at (1249,1204). These were simulated sessions with
direct player placement. The "clear" targets are clear for a walking player only: the live
client stops the Miller's wider body on all three routes (next section). The Far blocked
target (1287,1208) lies on the exit to the Clearfell Encampment and cannot be used live.

With [private data](poe2-1.0.md#generate-a-private-trial-dataset) and `LE2_STAGE` set, run
`dotnet test tests/GameServer.Gateway.Tests -c Release --filter FullyQualifiedName~Miller_charges_on_the_generated --logger "console;verbosity=detailed"`.

#### Live client

Measured on 25 December 2026 with the 1.0.0c client, **Steam build 27491293**, in a closed
loopback network with a disposable save. The Riverbank was seed 1 with the Miller at
(1247,1204). A private test build of the server placed him and the player, then started one
charge through the normal `StartMove`. The boss's position was read from the client's own
object about every 35 ms. Times count from the server's `0x1c8`. Each position is the
body's centre, so the middle of cell 1247 is 1247.5. The rows are 8209 (Near), 8211 (Far)
and 3280 (Enraged), actor skill IDs 259, 268 and 276. The client draws no contact event the
reader could see: "stop" is the last movement of the body. Except where stated the skill
record carried no charge stats, which is what the server sends.

| Charge | Player | Distance | Moves from | Stops at | Boss at stop | To player | Server's hit |
|---|---|---:|---:|---:|---|---:|---:|
| Near | (1237,1204) | 10 | 1037 ms | 1072 ms | (1246.4,1204.5) | 8.9 | 800 ms |
| Near | (1229,1204) | 18 | 795 ms | 1064 ms | (1239.5,1204.5) | 10.0 | 800 ms |
| Far | (1222,1204) | 25 | 821 ms | 1493 ms | (1233.0,1204.5) | 10.5 | 800 ms |
| Far, twice | (1207,1204) | 40 | 811, 815 ms | 2381, 2387 ms | (1218.6,1204.5) | 11.1 | 800 ms |
| Enraged | (1215,1204) | 32 | 825 ms | 1560 ms | (1226.3,1204.5) | 10.8 | 1000 ms |
| Enraged | (1197,1204) | 50 | 795 ms | 2232 ms | (1207.9,1204.5) | 10.4 | 1000 ms |
| Near, blocked | (1240,1187) | 18 | 815 ms | 1120 ms | (1244.9,1199.7) | 13.0 | 800 ms |
| Near, blocked, twice | (1243,1186) | 18 | 805, 819 ms | 1076, 1091 ms | (1246.3,1198.5) | 12.3 | none |
| Far, blocked | (1231,1167) | 40 | 811 ms | 1109 ms | (1243.9,1197.0) | 32.0 | 800 ms |
| Far, blocked | (1238,1173) | 32 | 823 ms | 1095 ms | (1245.2,1198.5) | 25.9 | 800 ms |
| Enraged, blocked, twice | (1241,1173) | 32 | never | – | (1247.5,1204.5) | 31.6 | none |
| Enraged, side step, twice | (1238,1173) | 32 | 54, 60 ms | 2628, 2631 ms | (1236.1,1184.0) | 10.7 | 1000 ms |
| Enraged, side step | (1232,1173) | 34 | 56 ms | 1862 ms | (1236.7,1184.8) | 12.0 | 1000 ms |
| Far, heavy stun at 0.4 s | (1207,1204) | 40 | never | – | (1247.5,1204.5) | 40 | none |
| Enraged, heavy stun at 0.4 s | (1197,1204) | 50 | never | – | (1247.5,1204.5) | 50 | none |
| Far, heavy stun at 1.1 s | (1207,1204) | 40 | 813 ms | 1147 ms | (1238.4,1204.5) | 30.9 | 800 ms |
| Enraged, heavy stun at 1.1 s | (1197,1204) | 50 | 814 ms | 1147 ms | (1237.0,1204.5) | 39.5 | 1000 ms |

The last column is the time the server schedules, not a sample from these runs: "none"
where its own route check (any walkable cell) or the stun refuses the hit.

- **Start**: the body leaves about 0.8 s after the action, in the charge's first clip.
- **Contact**: it stops 10 to 11 cells from the player, centre to centre.
- **Obstacles**: it stops at the last cell on the straight line whose walk map value is at
  least the Miller's object size, 5. A walkable cell is not enough. Four blocked routes
  agree within about a cell. `BossBodyMovesPoe2.ChargeStop` and its tests hold this rule and
  the contact distance.
- **Speed**: about 31 cells/s until 1.0 s, then 16 cells/s (Near, Far) or 26.5 (Enraged).
- **Table charge**: with the straight way blocked it may first walk sideways for about a second
  and then charge, or not move at all. The server sent no walk message in between. How the
  client picks its way is not decoded.
- **Interruption**: a heavy stun in the wind-up prevents the movement. One during the charge
  stops the body at the next sample.

Two further runs, 12 charges, sent the skill's own stats in the record. The shield charges on clear ground:

| Stats sent | Charge | Distance | Stops at | Landing |
|---|---|---:|---:|---|
| `shield_charge_extra_distance`, `shield_charge_continue_past_target` | Near | 18 | 1770 ms | on the player's cell |
| the same | Far | 25 | 5551 ms | 58 cells past the player |
| the same and `movement_velocity_+permyriad` 6900 | Near | 18 | 1463 ms | on the player's cell |
| the same | Far | 25, 40 | 3812, 4378 ms | 58 cells past the player |

The third stat raises the loop to about 27 cells/s; `base_movement_velocity_+%` does nothing
there. The Far row's extra distance is 50, so 8 of the 58 cells are unexplained. These stats
change nothing for Enraged's stop. **No capture shows whether an official server sends them.**

**Since 27 December 2026 the server follows this** (`Poe2TableCharge`): all three run from their start clip at 16 cells/s (Enraged
26.4: the table row's haste, 65 %), stop at the player's body or a wall and hit on the way in; a heavy stun ends the run. The test
`The_Millers_charges_stop_when_and_where_the_client_stops_them` holds five of the clear rows within 0.12 s and two cells. Not
followed: the side step of a blocked Enraged. Not yet seen again in the client. Before that the server did not follow it: it dealt the hit at a fixed 0.8 or 1.0 s at any
distance (1.6 s before contact for Far at 40 cells), also where the client's body cannot
reach the player, and leaves the boss at his starting cell. This investigation did not change that.

**Missing samples**: build 27643583 with a live client; MediumNear (8210) and the plain table
charge (3279), which the script does not use; a moving player; the client's own contact
event; any official server session. The Far landing without the speed stat at 40 cells was
cut off by the next sample.

## Beira of the Rotten Pack (G1_2, level 2)

Since 2026-12-27 the fight follows one recording of the official server (PORTING-POE2.md, "Beira as recorded"): the corpses from the start, wolves from 87 %, spike field and frost waves from 81 %, wider
reaches. `Game_POE2_BEIRA_RECORDED=0` brings back the script from the guides (`BeiraByGuides`).

Her skills are bosses.json's UrchinHagBoss row (Actor ids `0x102` + the skill's place); her clips are
Carrion_Crone.act / .ao (animation-clips.json). Code: `Act1BossScripts.BeiraScript` and the helpers below it;
`InstanceSessionPoe2.BossDaemons.cs`; tests `BeiraFullSkillsPoe2Tests`, `BeiraSkillDeliveryPoe2Tests`.

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| MeleeAtAnimationSpeedUnique | `melee`, attack_01 (contact 697 ms) | action | melee at the clip's contact | built |
| HagBossIceSpearBarrage → HagBossIceSpear ("ice spears") | the barrage is `empty_action_spell`, SpellProjectileCold → ice_spear_combo_01 (contacts 502, 950, 1400, 1704, 2171 ms; `face` events between them) with on_IceSpearCombo.ao (muzzle flashes at the same five times); its stat set is empty. HagBossIceSpear (6967) is `monster_projectile_spell` with no Animation and `projectile_uses_contact_position` / `_direction`: a skill fired inside another's clip. No data links the two | action + triggered shots | the barrage's `0x1c8`; at each contact `0x1f9` of HagBossIceSpear (flags `0x0418` + `0x20`, the player as target object, a sequence of its own), the server's shot (CarrionCroneIceSpear, 2100 units/s) whose hit names that action's clone (index 2); BaseEffectiveness 4.25 | built (which skill the clip fires is the server's AI: read from the flags and the muzzle flashes) |
| HagBossIceShard + GAHagBossIcicleCleave (Icicle Cleave: "sweeps horizontally and sends many cold projectiles in a fan", web:poe2wiki) | `monster_projectile_spell`, Puncture → charged_cleave_01 (13 contacts 1210–1318 ms), 13 projectiles, variation 1006, `distribute_projectiles_over_contact_points`; the sweep: GAHagBossIcicleCleave, GeometryAttack row 1522 (a swept arc of 194°, radius 15), BaseMultiplier −5000 | projectile (the client's own volley) + triggered part | `0x1c8`; the record carries the stat set (13 shards); the hit names the volley's clone; at the first contact `0x1f9` of GAHagBossIcicleCleave at the player and a hit in its row's shape at half her attack | built (the sweep's link to the cleave is the page's) |
| GTCarrionCroneIceSpikeField / …EnemyTargeted ("Rotten!") | GeometryTrigger 508 / 519 → SOCarrionCroneIceSpike → SpawnObject 66 → MiscObjects CarrionCroneIceSpike (IceSpike.ot: its `on_offering_start_01` draws IceSpikeMarker.ao, the glyph, until the clip's contact at 200 ms) | spawned objects | `0x2f7` IceSpike at each point, the hit at its contact (GSCarrionCroneSpikeExplode's spell damage, BaseEffectiveness 4.5; radius 4 cells ours), removed after offering_start_01 (2000 ms) | built |
| GTCarrionCroneWolfSummon ("Feed!") | GeometryTrigger 510 (five waves, mode 3: one per contact of raise_freeze_01; polar from her, 30 → 80 cells by the wave's share, random turns, retrying) → SSMCarrionCroneRaiseWolves (alternate_minion 1051: RottenWolfHagSummonedDead) | summon at trigger points | a wolf woken per point at each contact, created in stance5 with `raising` 1 and its ChangeToStance4 (raise_01), `raising` 0 at `stop_beams` (2424 ms), ChangeToStance2 (revive_01) at `revive_wave` (3634 ms) | built |
| EGCarrionCroneRevive (the revive wave) | `execute_geal`, SkillID 1108 → ExecuteGEAL row 230: MiscAnimated 8331 CarrionCroneReviveWave (magic_wave.ao), MetadataIDs RottenWolfHagSummonedDead, `triggerer.DoAction(ChangeToStance2);` | triggered part | `0x1f9` at her cell at raise_freeze_01's `revive_wave` | built (the event → skill link is read from the names; the AI is server-side) |
| GTCarrionCroneFrostWaves ("Swell!") | GeometryTrigger 518 (eight waves, mode 3: one per contact of ice_nova_01, 641–1051 ms; polar from her, 10–11 cells, random turns) → MDCarrionCroneWave (`move_daemon`, SkillID 1038) → MoveDaemon row 38 → MonsterVarieties 94 MDCarrionCroneWave (InvisibleFireMoveDaemonCarrionCroneWave.ot: frostWave.ao attached on construction, looped in `move_daemon` 1; MovementSpeed 12). ice_nova_01 also has `move_daemons` 2417, `speed_up` 2484, `speed_down` 3092 ms | daemons | a daemon woken (`0x2f7`, no AI) at each point at its contact; at `move_daemons` `move_daemon` 1 and a walk straight away from her at its speed; removed when the clip ends (3733 ms). A player within 3 cells of one takes GSCarrionCroneWaveDamageShape's hit every 0.35 s (BaseEffectiveness 1.0) | built, ours (the band and rate: GeometryAttack 10712 not decoded; the speed changes and the end of the walk: server-side) |
| HagExpandingConeTest | `expanding_cone_waves`, SpellAreaOfEffectChaos → ice_nova_01; the client's ExpandingConeWaves action (factory `0x1413fc930`, vtable `0x1432c6a50`, contact `0x1419d9750`) draws its waves itself | action | `0x1c8`; a 35-cell cone of half-angle 30° at the clip's contact | built, ours (shape) |
| EGCarrionCroneCorpseDetonate ("Be still!") | `execute_geal`, SpellAreaOfEffect → detonate_corpses_01 (`detonate_corpses` 614 ms); ExecuteGEAL row 235 (Id 1113) collects corpses (`this.possible_corpses += triggerer;`), HagBossDetonateDead (`monster_detonate_dead_area`, 2000 ms fuse, IceCorpse_Explode.ao) explodes them | action | `0x1c8`; three 9-cell circles exploding after 2 s round her ("Small icicles will spawn from the ground around her", web:poe2wiki "Creeping Frost"; the page's name for it, the client's .ot binds the line to this skill) | built, ours (count, spread); the GEAL's target rule (columns `_2` … `_5`) and the icicles' creep forward in a line: gap |
| GSCarrionCroneIceNova, HagBossSummonWolves, EGCarrionCroneMinionKill | in her GrantedEffects; no clip of hers or row of the others names them, nor does poe2wiki | — | not used | gap: which action the server's AI ties them to is not in the client |
| Phase two at 80 % | HagBoss.ot's shared state `raising_wolves` | state | set on entering | built, threshold a guide's (maxroll; poe2wiki lists no phases, maxroll may not be fetched) |

The spears' and the revive wave's `0x1f9` run inside her current action (flag `0x10`: the Actor handler `0x14215b000`
skips its "can start" check and `0x141e5d780` runs the action at once: Actor `+0x350`, action `+0x3c8` `0x141981970`
→ its event handler `+0x200`, then ends it); the handler detaches the action with index 1 (`0x14215b733`), and the
projectiles' clone takes the counter's 2. Every boss and monster skill record now also carries its
`skill_behaviour_variation` (and art and hit-effect variations): GeometryAttack's base constructor `0x141998e60`
(stat `0x1733` at `0x141998ee5`), ExecuteGEAL's `0x1419d5190` (`0x1419d51fe`, the Id as text) and MoveDaemon's
`0x141ce8780` look their row up by it, so a part started without it had no row (`Game_POE2_SKILL_VARIATION_STATS`, on).

## The Devourer (G1_3, level 3) and its tail

Since 2026-12-27 the fight follows one recording of the official server (PORTING-POE2.md, "The Devourer as recorded"); the script this table describes comes back with
`Game_POE2_DEVOURER_RECORDED=0`. New there: burrows end on the room's points, BurrowSpam travels, the Eruption hits at 3.0 s with four grubs, the spray, and a tail that comes for one slam and goes.

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| MeleeMudBurrowerBite / Left / RightCleave | `melee` | action | melee | built |
| MPAMudBurrowerBloodProj | `monster_projectile_weapon` | projectile | the shot | built (drawing: projectile agent) |
| MudBurrowerEpicBurrowNoRetarget | `teleport` (Teleport, no `skill_behaviour_variation`), Teleport = submerge_emerge_01 (contact 1200 ms) | body move | `0x1c8` aimed at the player's cell at the cast, no target object; the estimate on that cell from the contact; a 16-cell circle there | built (circle ours; its 2.2 s ours: the clip's `geotrigger` is at 3000 ms) |
| MudBurrowerBurrowSpam | `minotaur_burrow` (MinotaurBurrow) | body move | a circle at the player | built as recorded (dive 0.65 s over 20 cells, 60 cells a second, up in 1.0 s); at most 124 cells, the client drops a longer one (`Game_POE2_BURROW_REACH`); of MinotaurBurrow only that limit is decoded (PORTING-POE2.md), no untargetable time |
| GAMudBurrowerDivePush | `geometry_spell`, row 1688 (a strip 18 wide from him to the target, grown in 400 ms), `global_knockback`, distance +20 %, `base_deal_no_damage` | part | at the dive's `dive_push` (150 ms), towards the player; the action hit with the push alone, only with `Game_POE2_PLAYER_KNOCKBACK=1` | built, not seen in the client; that the event sets it off is inferred from the names. `base_knockback_speed_+%` 50 is not modeled |
| GAMudBurrowerHeadSlam | `geometry_attack`, GroundSlam | action | a cone | built, ours (shape) |
| MudBurrowerGoopGT | `geometry_trigger` 355 → MPAMudBurrowerGoopSmallBall (14 waves, one per contact of spit_epic_01) | triggered projectiles | a 45-cell cone | gap: origin 6 (ahead by row +0x40) is not decoded |
| Start of the fight | `create_untransitioned` hides him; boss.arm's `mapboss` is at the arena's edge, 76 cells from its middle | Emerge3, then Transitionable 2 | at 85 cells (so by the middle), arena 155 cells; he does not walk (`immobile`), the NoRetarget burrow reaches any cell of it | built, ours (distances) |
| The tail at 75 % | MudBurrowerTailBoss_ (no area; bosses.py's PART_VARIETIES) | summon | woken, untargetable 2 s | built, threshold a guide's |
| MudBurrowerTailSweepGA / TailSlamGA / TailSlamFarGA | `geometry_attack` rows 1015 (51 cells, 142°) / 1013 (30 cells) / 1029 (69 by 20); the slams `base multiplier` 3000 | action | the tail's own skill id each, its row's shape at its clip's contact, the slams ×1.3; both slams are placed at attack_01's contact point (origin 3; `contactAt` in animation-clips.json), 30 cells ahead: the slam covers 0 to 60 cells ahead, the far slam 30 to 99 | built (weights ours; the Acid variants' trigger is server AI) |

## The Brambleghast (G1_4, level 4)

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| MeleeAtAnimationSpeedBoss | `melee` | action | melee | built |
| GTAzmeriCarnivorousPlantVineCascade | `geometry_trigger` 530 (a line, origin 3, his facing) → GAAzmeriCarnivorousPlantVineCascade (×1.25), root_cascade_01 contact 921 ms | triggered part | five `0x1f9` 0.3 s apart at 0, 21, 42, 64, 85 cells ahead, ±3 cells across; a 6-cell hit at each | built, ours (radius; origin 3 is his locator, taken as his cell) |
| CarnivorousPlantOrbProjectile | `oshabi_orb_projectile` | projectile | a straight spell shot | built, ours (the orb's path) |
| EASAzmeriCarnivorousPlantScreechVines | `empty_action_spell` | action + summon | vines woken | built (what the empty action triggers is server AI) |
| EASCarnivorousPlantBossHammerSlam | `empty_action_spell` | action | a 14-cell circle ×4.2 | built, ours (shape, delay) |
| GTCarnivorousPlantBossVolatileTrees | `geometry_trigger` 533 (round the player, 260°, 7–27 cells, mode 3, retry) → SOCarnivorousPlantBossVolatileTrees (SpawnObject 74, TreeVolatileSpawner, seed_drop_01 4 s), wall_02's six contacts | spawned object, then summon | a spawner `0x2f7` at each of six points; a volatile tree woken there when its clip ends | built (6 adds; the tree standing up after the spawner is inferred from the type's name) |
| `faded` | `.ot` state | state | set at creation, cleared at aggro | built |

## Where a boss stands

`Poe2Bosses.SpotsOf` reads the placed rooms' named points:

- `mapboss` (also `force:mapboss`, the Queen of Filth's and Diamora's rooms, and `mapbossWG`, Tavakai's, always its room's
  only point): any boss of the area.
- `mapbossN` (also `force:mapbossN`): the N-th entry of the area's WorldAreas `Bosses_MonsterVarietiesKeys`. Ogham Manor
  has 1 = Candlemass in `chapel_02.arm` and 2 = Geonor in `boss.arm`; G3_10 and G6_6_2 number theirs the same way.
- `PathMarkers/<X>Path_End`: the boss whose variety starts with X, at the end of his walk. Lachlann's human form walks
  `BitterGuyPath_Start` → `_End` and turns into the boss there. It is the only marker both of the Cemetery's arenas have
  (`arena.arm` is `arena_flip.arm` mirrored, without the boss icon). His map copy backs it: in `willow.arm` the `mapboss`
  point is the cell of the human `BitterGuyMap`. The official server's own spot was not captured.
- A room with none of these: its `BossRoomMinimapIcon`, which can be 70 cells beside the middle.

- `1_5/Objects/TheRustKingInert`: the Rust King, one beside each of the Red Vale's three obelisks (below).

The Rotten Druid stands at the `mapboss` point of the Grim Tangle's `boss_1.arm` (G1_6, seeds 1 to 20). WorldAreas lists
him for Root Hollow (G1_10) too, but 1.0 does not use that area: its map pins are marked `[DNT-UNUSED]`, no area connects
to it, no MonsterPacks row names it, and none of its rooms or tiles marks a place for a boss (the arena tile of its tile
set, `BossArena_01.tdt`, has the key `MrBossman`, which only `boss_1.arm` of the Grim Tangle asks for). The server puts
nothing there.

## How large the arenas are

A player farther than `BossArenaPoe2.RadiusCells` from where the boss stood at the start, for 8 s, starts the fight again
(`BossDecide`). The radii are the server's choice. Measured on seeds 1 to 3 of the 1.0.1 levels against the scripts in use, **every
boss with a radius has ground of his own room beyond it, so a player who has not left can reset the fight.** Only the Bloated Miller
has no radius.

| Boss | Room, long × short side | Farthest cell | Radius | Room beyond the radius | Force field | Reset from inside |
|---|---|---|---|---|---|---|
| The Bloated Miller (G1_1) | open, 253 × 227 | 271 to 275 | none | none | no | no |
| Beira (G1_2) | open, 276 × 207 | 176 | 95 | 58 % | no | **yes** |
| The Devourer (G1_3) | 255 × 226 | 187 | 155 | 7 % | no | **yes**, both tunnel mouths and one corner (170) |
| The Brambleghast (G1_4) | 141 × 111 | 108 | 75 | 39 % | no | **yes**, seen live |
| The Rust King (G1_5, three each seed) | open, 207 × 207 at most | 82 to 179 | 85 | 0 to 48 % | no | **yes**, in 4 of the 5 rooms met |
| The Rotten Druid (G1_6) | 213 × 209 | 185 (177 with the field up) | 75 | 50 % | yes, two | **yes** |
| Lachlann (G1_7) | 224 × 189 | 146 | 75 | 55 % | yes | **yes** |
| Draven (G1_8) | 181 × 177 | 118 | 75 | 33 % | yes | **yes**, seen live |
| Asinia (G1_9) | 203 × 176 | 109 to 110 | 75 | 26 % | yes, four | **yes** |
| The Crowbell (G1_11) | 489 × 142 | 403 to 404 | 80 | 61 % | no | **yes** |
| The King in the Mists (G1_12) | 207 × 206 | 128 | 80 | 39 % | no (see below) | **yes** |
| his treant | the same | up to 216 | 80 | by where he turned | no | **yes** |
| The Executioner (G1_13_2) | 303 × 245 | 227 to 231 | 80 | 68 to 70 % | yes | **yes** |
| Candlemass (G1_15) | the chapel, 217 × 151 | 155 | 75 | 49 % | no | **yes** |
| Count Geonor (G1_15) | 159 × 155 | 93 | 80 | 6 % | no | **yes**, two corners |
| the Putrid Wolf | the same | up to 163 | 80 | by where he turned | no | **yes** |

The radii are those of 2026-12-28. Since then the Rotten Druid, Draven, Asinia and the Executioner have 130, by their recorded fights or chosen beside them
(the comments in their scripts); their fields hold the player in besides.

All in grid cells, straight from the boss's cell, as the rule measures. A later form's radius counts from the cell where it woke
(`WakeDormant`), so its row has the longest way across the room. The arenas without a field keep the fault when BOSS-51 is done, whose
raised field holds the player in.

**How it was measured.** `Act1BossPlacesPoe2Tests.The_farthest_cell_of_an_arena` generates each level, takes the boss's cell as the server
places him and joins the walkable cells round it, within the extent the client names for the arena (below). Where the room has none:

- Beira, the Rust King and the Miller stand in open country. The room file's whole rectangle is measured; its edge is no wall.
- Candlemass's room file also has a front hall and two corridors. The chapel is cut where the corridors begin: ours.

The field's own shape is laid over the ground for the numbers with the field up. That ground ends at y 855 at Draven's door (seed 1); live
(2026-12-28) a player was stopped there at y 854 to 855. He stood 94 to 99 cells from Draven, and the fight reset four times.

**Seen live without a field** (the Brambleghast, seed 1, 2026-12-28; the cells at 84 and 61 are inside the extent the client names, held by
`The_Brambleghast_began_again_with_the_player_inside_his_arena`):

- Player still at (573, 467), 84 cells from the boss's start: the fight began again after 11 s, its bar went, and the boss, at 412 of 870
  life, had 870 when next hit.
- Player still at (599, 482), 61 cells: no reset in 94 s, until the boss killed him. At (594, 482), 62 cells: none in 35 s.

Only Draven and the Brambleghast were tried live; the other rows are measured.

**What the client says.**

- *An extent, for 13 of Act 1's 23 room files with a boss point, and for the Cemetery's two:* a line `"hide_teleports" x y right bottom
  "Metadata/MiscellaneousObjects/SectorDisableInstantTeleports"` (also `…2`, `…3`) at the end of the `.arm`. `BossBase.ot` calls these the boss's
  arena sectors: they go at his death (`arena_sector_destruction`), its state `roaming` is "for disabling instant portals on roaming bosses vs
  arena bosses", `arena_sector_id` tells several bosses of one level apart. The rooms with a field have theirs up to the door. The
  Crowbell has five, for the parts of his way; the first three alone reach 287 cells from him.
- *No leash.* Looked for by name (leash, arena size, radius or range, a distance or range for aggro, chase or reset, a return to the spawn) in
  every `.ot`, `.otc`, `.act` and `.geal`, the table schema and the program's text: no distance or time at which a boss gives up. The
  `.ots` files that BossBase names, which run on the server, are not in the client.
  That the sector is also the limit of a fight is not said anywhere: its name and its comments speak of portals only.
- *Two ranges that are no leash:* MonsterVarieties' MinAgroRange (60 to 150 for these bosses) and MaxAgroRange (105 to 250) say how near he
  notices a player; `GlobalAudioParamEvents` `range` (90 to 170) is for the music.
- The King in the Mists' room has a blockage of its own, `1_12/Objects/BossRitualForceField` (server-only, `start_blocked = true`), which the
  server does not place. What it closes, and when, is open.

**What the recordings of the official server say:** the Miller fought on 139 cells from where he began, Beira with the player 86 cells
off, the Rust King 70 (the scripts' notes). None shows a reset.

**Open.** Which rule the official server has. A better one here would ask whether the player has left the named extent, not how far off he is;
it needs the sector lines read into the level (nothing reads them yet) and a rule for the four bosses without one.

## When its drops fall

`set_monster_delay_item_drops_millis` of the boss's `.ot` (bosses.json `dropDelayMs`): Lachlann 5500, Asinia 3500, the Miller
3300, Draven 3200, the Executioner 3100, Candlemass 2600, the Rust King 1950, the Devourer 1800, the Crowbell 1200, the
King in the Mists' treant 7000. The experience and the kill flags come at once. The Putrid Wolf's 50000 goes with Sin's scene
after the fight, which is not served: its drops fall at once.

Where: a room of Acts 2, 3 and 6 can place a server-only `.../Objects/BossLootProxy` on its floor (G2_7, G3_6_2, G3_9, G3_11, G3_17,
G6_2 to G6_4). Drops of a boss that stands within 160 cells of one fall there (`Poe2Bosses.LootCell`; 13 to 79 cells in Acts 2 and
3); that the marker is meant for this is inferred from its name and place. The Queen of Filth (G3_11) needs it: she stands 31.8
cells from the nearest ground and an item is picked up from 24 at most. Without a marker, drops out of that reach fall on the
nearest ground (our choice; the Siren of G4_3_2, 42 cells). The three dreams' (G6_2 to G6_4) have
theirs in the room of the cocoon, 9 to 51 cells from where the way out of the arena ends (`BossExitTeleport`, which the boss's
death opens) and over 1600 from the boss: a marker by the end of a way that a boss opens is that boss's (our reading of the places).
The drops wait there, on the way of the main quest.

## The arena's force field

`Metadata/MiscellaneousObjects/BossForceFieldDoor` stands in the arena's room (22 areas of the campaign: G1_6 to G5_13). `BossBase.ot`,
`door_type` 1: "forcefield blocks entrance on boss aggro, is removed on boss death". `InstanceSessionPoe2.ArenaDoors.cs` steps its
Transitionable to 2 (S→C 0x2f9) for the fight of the nearest boss and back to 1 at his death, his next form or a reset.

- Components on the wire: `TriggerableBlockage` is one byte, 0 for not blocked, or 1, a count and as many sections of the model (1.0 client:
  vtable `0x143a96730`, reader `0x142236b30`; build 27643583: `0x143ae2428`, `0x142244cc0`). No section named: all of the model's.
- That component takes no update (`+0xb0` is a bare `ret`): the 0x2f9 only draws the field. S→C 0x1f1 (wire 0x206) closes the ground: after the
  object header u8 1, u8 count, the sections; u8 0 gives it back (build 27643583: reader `0x142484cb0`, handler `0x142533de3`, on
  `0x142243f50`, off `0x142244590`). It goes out before the 0x2f9 (recorded at the Executioner's field, 28 Dec, 1.0.1, one fight). "On" lays the `Hull` of the door's model over the ground, `proj_tri` for walks and shots alike.
- The level gives a door its own model: `force_wall.ao` (39 cells wide), `force_wall_extra_width.ao` (65: G1_6, G1_13_2) or G3_14's
  `boss_door_forcefield.ao` (68). `Program.Poe2ArenaFields.cs` lays the same hull over grids of the session's own. With seed 1 no way leads round any of
  the fields of the 22 areas (`ArenaFieldsPoe2Tests`). An unknown hull (no game files), `Game_POE2_QUEST_BLOCKERS=0` or `Game_POE2_ARENA_DOORS_BLOCK=0`: a picture on both sides.
- Who stands in the doorway: `BossForceFieldDoor.ot` has `shunt_objects_away`. The client moves each body whose cell has no more room for it along the line
  across the field, as far as the longer side of its bounds, towards the nearer end first, to the first cell with room (`0x142245270`,
  `0x142245470`), but not in lockstep (world `+0x68c` = 2), which it plays here. So the server does it by the same rule and sends 0x1dd.
- The fight begins, and the field shuts, with the player inside. Recorded on the official server, 28 Dec, 1.0.1, in five fights of five: she was inside, 46 cells
  past the field (G1_6), 68 (G1_7), 99 (G1_8), about 105 (G1_9) and 155 (G1_13_2). The server's fight therefore waits, whatever the boss's notice range, while
  only the field's ground would part her from him (`Poe2ArenaDoors.ShutsInside`, `Game_POE2_ARENA_SHUTS_INSIDE`, on unless `0`). `ArenasWalkedIntoPoe2Tests`
  walks into each of the campaign's areas with a field (seed 1).
- OURS, not recorded: hit from outside he fights at once and the field waits for her; it goes down when she is put outside alive (a checkpoint's travel); his
  minions that are left outside are brought to him, as after a checkpoint's travel.
- The radius that resets a fight (`BossArenaPoe2`, ours) does not count for a player whom the raised field holds in: Draven's was 75 cells then and
  his door stands 105 from him, so a player at the field for 8 s started the fight again and opened it (seen live on 2026-12-28).
- Live on build 27643583 (2026-12-28, Draven, seed 1): the client takes 0x1f1 "on" and "off". At the field the player stops at y 854 to 855 along its width
  (the door stands at 860), walking and rolling, for a minute in one go without a reset; Explosive Spear ends at it, as seen on the screen. After death
  and checkpoint it is down and comes up again behind him; after the kill he walks out. Not seen live: a body in the doorway as it rises, other bosses.
- In G1_8 the crypt's secret door (`Poe2SwitchDoors`) and the field write into the same grids of the session's: `Poe2ArenaFields` takes the copy
  that `Poe2ClosedByDoors` made.
- `GuillotineExecutioner/Objects/StageBlocking` (G1_13_2; `start_blocked = true`) closes the way out behind the Executioner; it opens in the frame he dies,
  its Transitionable at 2. *Not seen in our client yet.*
  His room comes in two forms (`exit_manor_01.arm`, `_02.arm`), StageBlocking 30 cells to one side or the other. The ground tile under both (`VillageArena_02.tdt`)
  may be turned but not mirrored (`tiles.tst`: `I R90 R180 R270`), so 01 fits it in an unmirrored room and 02 in a mirrored one. The area's graphs and the
  orientations of their topologies ask for the other two as well: 64 of 120 levels (seeds 2, 3 and 6), and there the wall stands on closed ground beside the gap.
  Both halves are the client's: the recorded level has the client's tile hash, and its mirrored room (`blacksmith.arm`) has its objects on the recorded cells.
  Nobody is shut in there, the gap is open; the way on is closed until the captive is free ([011](re/011-level-generation.md#ways-between-and-inside-areas)).
  *Open:* no such level of the official server is recorded.
- The Vermin Lord (G5_3_1; the Rabid King of MapSeptic has the same room) waits behind the inner field, and his arena is the square tunnel before it: his room has a
  closed ring of 108 `BossPathMarker`s in the middle of that tunnel, which is some 38 cells wide. His entrance brings him there. The clip `turn_left_90_01_emerge` goes
  55.2 cells ahead, 86 at his 156 % size, and his `mapboss` spot faces the ring from 86 cells away (84 in the map); it ends with a quarter turn, along the ring.
  So the sides of the field are taken from where his entrance ends, not from where he waits (`SidesOf`, `StandsForField`), and shuts once he is through (`InstanceSessionPoe2.BossPath.cs`, `Poe2BossPath`, `Game_POE2_BOSS_PATH`,
  on unless `0`). Before, the fight waited until she stood in the exit's room behind the ring and shut both in there; his roll (101 cells) then left it through the wall.
  On the ring he walks from marker to marker (`FollowPath`) and begins a move only facing along it (`lock_orientation_to_path`).
  Ours: a move is chosen only where its clip keeps him on open ground (his .ot has a section "Skill AI Checks" without content), and which way round he goes.
  Read from the client's files and two generated levels (`BossPathPoe2Tests`); no fight of the official server is recorded. *Not seen in our client yet.*
- The bosses' own `door_type` values are not in the client; the nearest boss of the area is the server's rule.
- `BossForceFieldDoorVisuals` (G4_11_2) has no known trigger and is not served.

## Bosses past Act 1 that end or call differently

- `CheckpointBoss`, `CheckpointBoss_Blackjaw`, `CheckpointBoss_Rustking` and `CheckpointTutorial` extend `Checkpoint` and work as one.
  They come after the plain ones in the area's list, because the lit ones are saved by their place in it.
- Jamanra, the Risen King (G2_3): `PerennialKingHuman.ot` sets `set_cannot_die`. The hit that would kill him leaves 1 life, counts as
  the kill, and `end_fight` and `hide_me` take him away. His flight (clips `fly_away_left_01` / `_right_01`) is not served: which
  message starts it is not known.
- A boss beaten this way, or a first form whose object stays (Doryani in the campaign), keeps its life on the server but is no target:
  minions, totems, the player's mirage and his reflection pass it over (`MonsterTargetable`), as they do any boss that takes no damage
  for a moment, and a swing or an arrow of theirs that is on its way when that begins meets nothing. The player's shots, chains and blows go on past it (`MeetsShots`); a boss that is only away for a moment still stops them.
- A hit on a boss that takes no damage now does nothing at all: no ailment, damage over time, curse or build-up is laid on it, and
  what it already had goes on without damage. That goes for the minions' area hits and commanded skills as well, and
  the player's warcries neither reach nor count him. The hit that beats him lays nothing on him either, the player's own
  attack, spell and warcry included, and does not stun him. The hit that brings on an intermission or a change of form still lays its
  debuffs: he goes away only at his next decision. *Inferred* from its being no target; no capture shows it.
- His `GTPerennialKingVolatileBeetles` (GeometryTrigger row 564) brings one beetle in each of 30 waves over 15 s, also at the sandstorm.
- Rootdredge's six calls (rows 392 to 395, 483, 484) bring 5 or 6 corpses, one per wave, a whole group or none.
  Nothing in the data limits the calls of a fight, so a call takes the dead of earlier ones again when too few are left. Ours: 24
  of each kind at once, and for the Risen King's beetles 60. Neither drops anything nor gives experience, as for every summon
  whose skill has `monster_no_drops_or_experience` or `summoned_monsters_no_drops_or_experience`.
  `EGDredgeFiendBossZombieCall` (ExecuteGEAL 1096) acts on the room's `BogZombieEmitter` objects, which are not served.
- Iktab (G2_5_2) is not in the area's WorldAreas row: the arena's room places him by a point of his own type. `bosses.py`'s
  `ROOM_VARIETIES` gives him the area, and `monster_mods.py` makes him unique there.
- Tor Gul is `immobile` in his `.ot`, though his MonsterVarieties MovementSpeed is 1.
- Quest items (`Poe2LaterQuests.BossQuestItems`): Hartlin's Verisium Ingots, the Great White One's Shark Fin (asked for or not:
  QuestStates 442 needs only the fin), Yama's Silver Coin, the Cyclops's Veronica and the Den of Pleasure boss's book, as the tracker's steps ask.
- The Prisoner's ballistas (G4_5_2, `InstanceSessionPoe2.BallistaKneel.cs`) lead his phases, as his `.ot` says. At 50, 25 and 10 % of his
  life he kneels and takes no damage. These three thresholds are from the web, not from the client's files: "After reaching 50% life, he will
  become invulnerable ... again at 25% and 10% life, and must be quickly hit by a ballista" (web:poe2wiki.net/wiki/The_Prisoner). The arena's levers light up, and a pulled one's ballista shoots a bolt. The first two
  bolts begin the next phase, the third kills him. A kneel without a bolt ends with the healing of his `.act` (`end_full_heal`): full life,
  same phase. A lever does nothing while he stands. Every generated arena has three levers with a ballista each, about 68 cells from its
  middle, and each can be walked to (`PrisonerArenaTests`, 12 seeds: rooms boss_01_flip and boss_02). Ours, since no file has it: he kneels 10 s, and a spent lever is up again at his next
  kneel. Inferred: the third bolt (`boss_aim_point` 3, the head) is the kill. Without levers in the area (or with
  `Game_POE2_QUEST_OBJECTS` off) his phases begin as any other's. Not seen in the client.

## The Rust King (G1_5, level 5)

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| RustKingMeleeClawSwipe / WeaponSlash | `melee` | action | melee | built |
| RustKingMeleeCombo | `melee`, Flurry; RustKingComboGT* rows (lines, stat-scaled) | action + triggered parts | a 22-cell line, three hits | action only for the parts: the stat scaling (+0x60 / +0xa4) is not decoded |
| RustKingClawCascadeEAA | `empty_action_attack`; RustKingClawCascadeGTMedium / Far (stat-scaled lines) | action + triggered parts | a 40-cell line | action only for the parts (same) |
| RustKingSwordRainEAA | `empty_action_attack`, Snipe | action + nine 0x1fa of RustKingSwordRainTriggerGS (row 991, a circle of 10 cells) | nine circles in a row before him, one at each of the clip's geotrigger1 to 9 (1.34 to 1.61 s; `Game_POE2_RUST_KING_SWORDS=0`: one circle at her) | built, as recorded (28 Dec, two rains: 16 to 23 cells from him; a hit up to 10.8 cells from her). The clip's face event turns him to her from 0.314 to 0.978 s at 100 degrees a second, then he holds: 277 and 261 degrees recorded, 279 and 264 by that rule |
| RustKingHurricaneProjectile | `geometry_projectiles_attack`, Stomp | projectile | a 60-cell cone | built, ours (shape) |
| RustKingBossSummonSkeletonsGT | `geometry_trigger` 357 → RustKingBossSummonSkeleton (alternate_minion 1011), sword_summon_01's 18 contacts | summon at trigger points | one soldier per contact for 17 waves, evenly round him 60 → 55 cells out (no reachability test: a point in a wall moves to the nearest walkable cell) | built (17 adds) |
| `pre_emerge_hidden` | `.ot` state | state | set at creation, cleared at aggro | built |

WorldAreas names him three times for the Red Vale. Its three `encounter_*` rooms each have an obelisk (`QuestChestBase`), a
`ControllerSpawner`, a `CheckpointBoss_Rustking` and a `1_5/Objects/TheRustKingInert` point, on ground the player reaches.
That object's type file preloads the variety TheRustKingBoss, plays `emerge_01` and says RustKingEmerge: it turns into
him. QuestStates 26 says which obelisk calls him: "Destroy the Rust King guarding the final Rune of Power". So
(Game_POE2_BOSSES with Game_POE2_QUEST_OBJECTS) one waits, kept back, at each point; the area's last closed obelisk wakes
the one beside it, and opens and gives its rune when he dies (`InstanceSessionPoe2.QuestObjects.cs`). A character with
TreeOfSoulsRedValeBossSlain that left the rune behind gets it without another fight (our choice).

Not served: the inert object itself (he appears without its emerge clip and line).

**The first two obelisks' fights** (`InstanceSessionPoe2.ObeliskFights.cs`, Game_POE2_OBELISK_FIGHTS, on). Recorded twice on the
official server on 27 Dec 2026 (1.0.1). The click makes the obelisk glow (activate 1, unclickable 1, changed in place: its `.ot`
plays a change, not a creation) and creates `Daemon/RustKingQuestChestDaemon_` (MonsterVarieties 438) there. The daemon's skills
GeometryTriggerRustKingDaemonSummon1 to 5 (GeometryTrigger rows 346-350, RustKingSummonSkeleton) start together 1.02 s after it:

| Call | Soldiers | One every | Ring round the obelisk |
|---|---|---|---|
| 1 | 1 | – | 25-35 cells |
| 2 | 2 | 0.75 s | 36-45 |
| 3 | 3 | 0.83 s | 46-55 |
| 4 | 4 | 0.88 s | 56-65 |
| 5 | 5 | 0.80 s | 66-75 |

So five at once and all fifteen within 3.2 s; both recordings fit within 0.05 s. The kinds are the three `RustedSoldier*Quest`
(of 75 in five calls on 27 and 28 Dec 28 with a sword, 33 with sword and shield, 14 with a bow; no table links them to the daemon. The weights 35, 35
and 15 of the area's own pack of these soldiers, G1-rustedsoldier, fit and are served, `Game_POE2_OBELISK_KINDS`; that they apply is inferred).
Each emerges as the Rust King's soldiers do. About 0.1 s after the last one's death the obelisk opens and drops its Runed Artifact.
We place no daemon (nothing of it is seen) and not the `ServerEffect` object recorded at each soldier's cell, whose look is unknown.

The journal as filmed: "Investigate the Obelisks of Rust" (…ObeliskSeen) about 65 cells from the first obelisk, "Defeat the Monsters"
(…RunesSeen with …FightActive) at the click, "Collect Runes of Power" (…FightActive off) as the last one dies, the same for "Defeat
the Rust King" (…BossActive). …RunesSeen is off outside the vale: in Clearfell with two runes it read "Investigate …" again.

## The Rotten Druid (G1_6 / G1_10)

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| MeleeAtAnimationSpeedUnique | `melee` | action | melee | built |
| MMSFungusBehemothProjectile / EASFungusBehemothBarrage | `monster_mortar` / `empty_action_spell` | mortar | circles at the player | built, ours |
| GPSFungusBehemothTreeTrunk | `geometry_projectiles_spell` | projectile | a 10-cell circle ×3.5 | built, ours |
| FungusBehemothWarpEnemiesToSwamp | `izaro_warp` | action | a 26-cell circle | gap: the warp |
| EASFungusBehemothTeleport | `empty_action_spell` | action | he is set down elsewhere (S→C `0x1dd`) | built, see below |
| SOFungusBehemothSpawnPod | `spawn_object` (FungusPod1–3) | spawned object | not used (which action triggers it is server AI) | gap |

### The Rotten Druid as recorded

One fight on the official server, 28 Dec 2026, build 1.0.1. `BossesAct1.Fungus.cs`, `Game_POE2_FUNGUS_RECORDED` (on; 0: the script from the guides).

- One action after the other, no pause (24 of 24); he walks only when nothing fits. The first is the walk to her and the blow, his only one.
- The teleport, twice: `EASFungusBehemothTeleport`, 1.82 s, at the other place 1.28 s after its start (`tele_out`), 67.4 and 64.7 cells from the room's
  `SwampMarker`, 111 and 77 cells from where he was. The room has no points for it; that it is a ring round the marker is ours.
- Mortars: three shells a throw, 0.75 to 0.80 s in the air whatever the distance, spread over a disc of 15 cells round where she stood at the throw
  (117 shells), each a hit of its own. The barrage throws nine times (1.30 to 2.50 s) and comes as soon as it is ready (three times), from between 88 and
  70 % of his life on.
- The trunk (once, at 33.7 %) comes down on her 4.27 s after its start. The vines' call (once, at 57.3 %) was cut by a stun: their places are ours.
- The swamp slam shows no preference: four times ready and in reach, taken twice.
- His first slam sets off the fourteen pits of the swamp (next section); the second found none left.

### The fungal mushrooms

`InstanceSessionPoe2.FungalBursts.cs`, `Game_POE2_FUNGAL_BURSTS` (on). Recorded in the same area on the official server, 28 Dec 2026, build 1.0.1.

- Two placed objects of the level: `FungalBurstSpawner` (all over the woods) and `FungalBurstSpawnerFungusBehemothPit` (the swamp's fourteen). Their shared state
  `burst` goes to 1; a pit's clip is also played by `0x1d2` (row 3, half speed) and its state `hidden` goes to 1 about 1.02 s later. None came back.
- A mushroom bursts with the player within some 14 cells (seven at 12.8 to 14.3). A burst sets off its neighbours: links of 8.0 to 14.1 cells, not 15.3; after 0.33 s
  between mushrooms, 0.16 to 0.36 s between pits. One mushroom burst with nobody near (cause open).
- `FungalBurstDaemon` is made on the place 0.03 s after the burst and triggers two skills: `FungalMineExplodeBoss` (index 2) at 0.83 s, felt 0.06 s later (11 of her
  life at level 6), and `FungalMineCaustic` (index 0) at 0.93 s, a `FungalArtillery` ground of 4 s. It is removed after 4.8 s.
- That ground's skill names no radius. Its buff held the player at 16.7 cells and had let her go at 22.4; the server takes the art's own radius, 18.5.
- What lights the first pits after the slam is not known. They were, 0.34 s after its start and in one frame, the pit nearest to the player and the two within 15
  cells of it. That is the server's rule; the other eleven then follow by the chain within 0.2 s of the recorded moments.

## Lachlann of Endless Lament (G1_7, level 7)

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| BitterGuyMelee / SweepMelee | `melee` | action | melee | built |
| BitterGuySlam | `geometry_attack`, LeapSlam | action | a 12-cell circle ahead | built, ours |
| BitterGuyBrutusSlam | `brutus_ground_slam`: a 60° cone, 3–5 effects, 1 s waves | action | a 50-cell cone | built, ours (one hit for the waves) |
| BitterGuySummonWife | `summon_specific_monsters_in_front` | summon | wife ghost woken | built |
| BitterGuySummonSwarm | `summon_specific_monsters_in_front`: one BitterGuyWifeSurge, whose attack is BitterGuyWifeSwim (Dance = fly_away_01, 1666 ms: 15 contacts from 50 ms on, 120 ms apart, 168 to 1724 units ahead, then `disintegrate`) | summon, then her own action | she flies one line; a BitterGuyWifeDamage circle (radius 9) at each contact, then she is gone. Before, she chased the player and struck him every 1.7 s without a warning | built; that each contact strikes and that she is gone after it is inferred from the clip |
| CGEBitterGuyColdGroundDegen | ground | ground | not used | gap |

### Lachlann as recorded

One fight on the official server, 28 Dec 2026, build 1.0.1. `BossesAct1.Lachlann.cs`, `Game_POE2_LACHLANN_RECORDED` (on; 0: the script from the guides).

- He is level 9 in his area of level 7 (the area's opening message `0x21` names his row 216 at 7 and at 9; the client ends at a record of a pair it was not told), with 2813 life; the ghost, the surge and the children are 7 (recorded once; `Poe2Bosses.RecordedLevel`, `Game_POE2_LACHLANN_LEVEL`). No table
  read so far says why: 36 other uniques of 11 areas have their area's level.
- Five attacks in a row whatever her distance: `BitterGuySlamIntro`, `BitterGuySummonWife`, `BitterGuySummonSwarm`, `BitterGuyEmptyActionChildSummon`,
  `BitterGuyBrutusSlam` (`BossScriptPoe2.OpensThen`). A row not in reach yet is kept: he walks on to her
  (he may notice her 44 cells off; the first blow reaches less). Then only the sweep (five of five, 21 to 25 cells).
- His wife's ghost (`BitterGuyWifeGhost`) is there 0.90 s after the call, stands 0.67 s and rushes at her. 8 cells off (her `maximumAttackDistance`; 8.2 recorded)
  her action begins, the clip `circle_player_01`; she keeps those 8 cells and follows at 14 cells/s, from `stopmoving` (5.17 s) at a fifth of it, gone 7.06 s after
  the action's start. The clip strikes 33 times (1.30, 1.50, 1.70, 1.90, 2.00 s, then each 0.1 s to 4.80): a `BitterGuyWifeDamage2` (radius 9) and cold ground at the
  contact's own place, 15 to 24 cells from her and not turned by her way (33 of 33 recorded cells), so that her middle is safe. At `groundimpact` (6.82 s) comes her slam,
  `BitterGuyWifeSlam`: radius 20, three times her own hit. The player of the recording stood in none of it (28 cells off at the nearest): the damage is the data's.
  `Game_POE2_LACHLANN_GHOST_CLIP=0`: a wound where she is each 0.1 s, no slam. The official server lays a cold ground at each contact, ours only every 5 cells.
- She, the surge and the children are unique (rarity 3, `UniqueAdds`), which takes 35 % off their hits. The surge's line is one action with 15 contacts 11 cells apart, each of
  radius 9: who stands in it is struck by two or three. That each strikes for itself is inferred; the recorded player was never nearer than 20 cells.
- The surge brings the wife and two children (2.36 s, gone 1.7 s later). The storm rises where she stands at 1.40 s and falls there at 2.42 s.

## Draven and Asinia (G1_8, G1_9, level 8)

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| Draven's melee, cleaves, combo | `melee` | action | melee / cones | built |
| HusbandMonsterBlazingLance | `fire_wake_spear` (FireWakeSpear), overhead_01 (contacts 849 and 2703 ms), both spears HusbandInvisibleProj (6000 units/s): `base_skill_effect_duration` 4000, `base_fire_damage_to_deal_per_minute` factor 3.0, `fire_wake_spear_wall_speed` 1000, radii 8 and 50, 60 % to fire | action; the client draws the wall itself. First spear: a piece on both sides at 85 units and each 170 further (`0x141d39550`), at most 8 (counter 120, 15 each), for `skill_effect_duration` (`0x141d3a039`). Second spear: each piece it passes runs outwards to the secondary radius (`0x141d3a340`), hits what it meets (`0x141d3a5e0`, one list for the whole wall) and is gone | the same (Act1BossScripts.FireWake): two spears, the wall's fire a second, one hit of the wall set off | built, not seen live. Inferred: standing in it burns by the fire damage per minute, once where pieces overlap; the spears' width (2.5 cells). The client has 4 s for the wall from the main set, as the further set's list is empty (poe2-gem-mechanics.md, "Monsters and bosses"); it is set off after 1.9 s, so 4 or 8 s look the same |
| DTTHusbandDash | `dash_attack_to_target`, ShadowDash = dash_slice_01 (leave_ground 766, hit_ground 934 ms), 46–64 cells, `walk_emerge_extra_distance` −11 | body move | the dash followed; a 5-cell line from where he left to the player's cell then, at hit_ground | built (width ours) |
| Asinia's GSWifeMonsterBoneCone, EASWifeMonsterDelayedBlast | spells | action | a cone / three circles | built, ours |
| GTWifeMonsterUnstableProj | `geometry_trigger` 507 → MMSWifeMonsterSpiritMortar, explode_01 (first contact 2500 ms) | triggered mortars | thirty `0x1f9` over 1.2 s at random turns round her 6–72 cells out, a 6-cell hit where each lands | built, ours (radius, flight speed) |
| GTWifeMonsterBoneWall | `geometry_trigger` 511 → SSMWifeMonsterBoneWall (38 walls round the player) | summon at trigger points | the 38 walls (10 s at most: ours) and the storm as a 9-cell circle | the storm's own trigger (512) |
| Spirits at 75 % | `spirits` state | state | set | built, threshold a guide's |

## The Blood Basin and the Sanguar Acolyte (G1_8, level 8)

`Game_POE2_BLOOD_BASIN`; Poe2BloodBasin.cs, InstanceSessionPoe2.BloodBasin.cs. Recorded once on the official server (28 Dec 2026, 1.0.1); the
states and what they play are in bloodbasinlandmark.ot and coffinlandmark.ot. Times from the click:

| Time | What |
|---|---|
| before | within 38 cells of the basin: `landmark_revealed` and `landmark_found` 1, the journal goes to "Use the Blood Basin" |
| 0.99 s | `drained` 1, no more clicks (InteractionAction 0), the map icon goes to G1_8_BloodBasinInactive, flag ConquerorsCraftingBloodBasinUsed |
| 1.65 s | the coffin opens (`activated` 1), she says "Who wakes me?" (0x1f2 on the coffin), `drained` 2 |
| 3.70 s | the rare `AssassinConquerorsRARE` stands at the room's VampireSpawn; she acts 0.7 s later |
| her death | `complete` 1, the flags …VampireBatKilled and …VampireBatDefeated, the Reforging Hammer among her drops; a magic Crimson Amulet, once |

A MinimapIcon update is a flag byte (1: an icon follows) and the MinimapIcons row + 1, low byte first (`01 c4 04`: row 1219).

Ours: a character that never picked the hammer up finds the basin full again. Not built: the four bat swarms she turns into have only what her
skill records give; the basins of the later acts (3_11, 4_5_2, 5_8_1, 2_10_2 have the same objects); what is needed before the click, if anything.

### The Praetor and his consort as recorded

One fight on the official server, 28 Dec 2026, build 1.0.1. `BossesAct1.Praetors.cs`, `Game_POE2_PRAETORS_RECORDED` (on; 0: the scripts from the guides).

- The medallion each stands on starts the scene (`BossMedallions/BossMedallion`, `...Tomb`; `BossIntroPoe2.Medallion`): its shared state `activated` goes to 1 as the
  player comes within 100 cells (0.04 and 0.15 s after; at 101.6 it had not), and the boss rises 3.76 and 3.36 s later, at the `contact` of the medallion's clip
  `open_01` (3.75 and 3.35 s), wherever she is. The scene lasts 9.97 s (his) and 10.27 s (hers).
- Draven chooses by distance, eleven of eleven: blow at 12 cells, combo at 21 to 26, sweep at 35 to 59, lance at 42 to 71 while the sweep is not ready. Dash and
  empowered sweep never came. On his way he is given the blow every 0.2 s until the combo is in reach: he does not walk to a combo chosen from afar.
- The sweep and Asinia's swap carry bit 0 in the flags of their `0x1c8` (`InPlaceFlag`): they start where the boss stands (`BossMovePoe2.StartsHere`). The sweep
  releases twelve balls at the clip's `proj` events, about 100 cells/s.
- Asinia: runes, combo, call, swap, cage, swap, runes. The order of what is ready rests on one choice each. The swap takes her to where the player stood at its start
  (1.12 s), slows by 30 % for 5 s and strikes at 2.13 s; the cage stands 5.4 s and thirty spears fall at its `rain` (5.29 s).
- Under 90 % each calls the other's ghost once (at 86.9 and 75.4 %; not at 98.1 and 91.2). Hers raises three runes and a large one and came again 25.6 s later;
  his walks up, makes one sweep of 6.18 s and is gone after 10.1 s.
- The captured souls (`HusbandWifeSpirits`, `InstanceSessionPoe2.CapturedSouls.cs`): each rises (1.2 s) on one of the room's `SpiritSpawner` places (fourteen and
  eleven) and walks at the boss with 7 cells/s. From 20.6 cells (both that arrived) it does `EASHusbandMonsterConsumeSpirit` at him, is gone 0.66 s later, and his
  shared state `spirits` rises by one: his glow in the client's file, no change of his stats. The rest die 2.7 and 3.0 s after him. Seven rose in his fight
  (at 44, 39, 38, 27, 23.5, 18 and 2 % of his life), two in hers (35 and 8 %). What calls them is not known; the server takes those shares. The file also has a
  state `max` (a stronger body), never seen: not built.
- None of the four is glided to the server's cell (as no boss is: `Game_POE2_BOSS_NO_GLIDE`). With the glide our client let Draven slide 9 and 26 cells within 0.23 s after two
  combos (one fight, 29 Dec 2026).

## The Crowbell (G1_11, level 10)

His fight goes through three arenas (`Poe2CrowbellArena`, `InstanceSessionPoe2.CrowbellCourse.cs`, `Act1BossScripts.CrowbellArenaScript`; on, off with
`Game_POE2_CROWBELL_COURSE=0`). Recorded on the official server, 28 Dec, 1.0.1: the first change in two fights, the rest in one. It needs the room's gates,
bell, triggers and markers, so a map copy of him keeps the older script (the table below).

| Step | What happens | Values |
|---|---|---|
| She comes | `EinharTrapGate1` opens (`open` 1); later it shuts behind her (2) as `EinharTrapGate2` opens (2) | 148 cells from the first, 50 from the second |
| He waits | created with the eight stats of `hidden_monster` (136, 715, 869, 1175, 5959, 6818, 6819, 17885), all 1; the rise sets them to 0. `Game_POE2_CROWBELL_BORN_HIDDEN=0`: they come with the buff some frames later | from his creation |
| He rises | ChangeToStance1Immediate out of `hidden_monster`, the order at himself (flags `0x880`) with a `0x1ca`; all states (`0x2f9`: the bar, `first_aggro`, `hiddenz` 0) and the buff of his first six seconds at its end. Order, `0x1ca` and the stance's `0x1da` name his own update in their header (phase `0x10` steps 0 and 6; a frame later phase `0x09` step 2), as recorded; `Game_POE2_CROWBELL_OWN_UPDATE=0`: before the frame's updates. Our client does not play the ordered rise either way (he goes straight to stance 1's idle; cause open), so he is made anew in the middle of it (`Game_POE2_CROWBELL_REBORN_RISING=0`: the recorded order): in that frame only `0x2fa` and `0x2f7`, his heading and the running rise in the record, the stance and his buffs a frame later. That works only when both are done at the frame's end (header cause `0xffffffff`, as recorded for every creation): seen in our client, 29 Dec, the rise plays (4.0 s) and he walks 0.1 s after his first order; made before the frame's updates the rise plays too, but then he does not walk (4 of 4). Open: he is not drawn for about 0.28 s after the new creation | at 48 cells; 4.03 s |
| First arena | slash, swipe, combo, double slam | not below 80 % (stat 3041, `cannot_drop_below_%_life`) |
| 85 % | his attack ends, Emerge2 (2.0 s), he runs along the `CrowbellPath1` markers to `BossTargetMarkerSerialized` | 38 x 1.25 = 47.5 cells/s; a new Move (0x1c8) every 6 frames; floor 55 % |
| At the gate | ChangeToStance4Immediate: he bangs on it, hidden and out of reach, until she is near `MiddleArenaTrigger` | no limit in time; 52 cells |
| Second arena | the second gate shuts, ChangeToStance2Immediate (2.02 s, `enrage` 1 after 0.76 s): the enraged attacks and SlamWave | floor 35 % |
| 45 % | the second gate opens, ChangeToStance1Immediate (1.98 s), a walk to the bell, ChangeToStance3Immediate (3.33 s, the bell off its frame after 1.684 s) | floor 5 % |
| The first gate | CrowbellSmashDoor (4.02 s; flags 0 and a `0x1ca`, both in his own update, phase `0x0a` steps 0 and 9, as recorded; with `Game_POE2_CROWBELL_OWN_UPDATE=0` `0x408`; he needs no clear line for it, and his skill's record must say so (`skill_no_los_required`, `Game_POE2_NO_LINE_STAT`): seen in our client 2 of 2 with it, 0 of 1 without), the gate breaks (`open` 3) after 0.853 s; he runs along `CrowbellPath2` to its end and hides | hides 14 cells before the end |
| Third arena | near `FinalArenaTrigger` he stands up at once, `BossRootDoor` shuts until he falls: the bell's attacks | 32 cells; no floor |

- While he changes he has the buffs kitava_heart_damage_taken, phasing_buff and sprinting, and cannot be stunned. He takes 20 % of all damage: the buff's value is in
  no message and not in the client's data. The same buff begins at 0.20 on ritual monsters (315 hits); his own hits gave 0.21 and 0.16 to 0.22.
- He never leapt or charged in the 49 attacks recorded, though she stood up to 60 cells off. SlamWave came in his rage only.
- He walks to his attacks by their own orders (`InstanceSessionPoe2.BossOrders.cs`, `BossScriptPoe2.ByOrder`, off with `Game_POE2_BOSS_BY_ORDER=0`), as the
  ordinary monsters do (PORTING-POE2.md, "A chase by orders"): the next attack is ordered as the last one ends, from any distance, and again every 6 frames
  with a newly chosen one; in range the client begins it by itself. In all 44 rests recorded he walked or struck and never stood. With direction moves he
  stood 0.03 to 0.32 s before each attack in our client, with the orders still 0.03 to 0.11 s (medians of the three arenas): the pauses of the shared
  boss rules were left on for him. They are off now (`RecordedBossesPoe2.Apply`), not yet seen in the game.
- His run is part of his speed (`CrowbellFaster`), so a slow that ends meanwhile does not take it from him on the client.
- The order of the markers is inferred (the nearest one that is nearer to the goal, those within 13 cells of the last left out); it gives all three runs recorded.
- Parts: SlamWaveEAA sets off CrowbellLeapSlamTriggerGA; each of the five enraged slams CrowbellDoubleSlamTriggerGA2 and CrowbellSlamWave; the bell slam, one blow
  23.5 cells ahead, and the bell combo CrowbellBellSlamTriggerGA1 and 2.
- Open: the ways past a shut gate (`teleport1` to `3disabled`; one player alone never needs them) are not served; after her death the official server makes a new
  area, this one puts him and the gates back in the same one.

The older script, without the arenas:

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| Melee swipes, slashes, combos (and the bell's) | `melee` | action | melee | built |
| CrowbellDoubleSlamEAA / BellSlamEAA / SlamWaveEAA / BellWhirlEAA | `empty_action_attack*` (their TriggerGA parts have no GeometryTrigger row) | action | the ground slams strike at groundslam_01's `geotrigger1` and `geotrigger2` (803, 1267 ms) and, in stance2, at enraged_groundslam_01's five (1734 to 3600 ms), each where its event is; the others circles / lines | built; the others ours |
| DTTCrowbellLeapSlam | `dash_to_target`, LeapSlam = leapslam_01 (leave_ground 736, hit_ground 1306 ms), `walk_emerge_extra_distance` −7 | body move | the leap followed; a 12-cell circle where he lands, at hit_ground | built (radius ours) |
| CrowbellBellCharge | `shield_charge`, `shield_charge_extra_distance` 30, `base_movement_velocity_+%` 45, `base_deal_no_damage` | body move | the run to the player's cell + 30 at MovementSpeed × 1.45; the hit when it passes the player is CrowbellBellChargeTriggerGA's (× 1.4) | built, off by default as the Miller's (ShieldCharge) |
| The bell at 50 % | ChangeToStance3 (CrowBell.act stance3 "no enrage, with bell", `grabbing_bell_01`), `with_bell` | stance + states | sent; the bell's moves (stance3's keys) | built, threshold web:poe2wiki ("At about half health"). Stance2 ("enrage, no bell": `enrage_01`, the *Enraged moves) is not used: when the real fight enters it is server AI. |
| Clips of a stance | A `stance` block replaces keys of the ACT, not only adds some: with the bell Flurry is bell_combo_01 (4000 ms, `geotrigger` 1804), OffMelee bell_attack_02 (`contact` 827), GroundSlam bell_attack_01 (`smash` 850, `geotrigger` 900, 256 units ahead); enraged he has clips of his own too | animation-clips.json `stanceActs`, `Poe2AnimationClips.InStance` | every lookup of a clip, its length and its events goes by the stance the last ChangeToStance action named (`InstanceSessionPoe2.Stances.cs`), for every monster | built; off with `Game_POE2_STANCE_CLIPS=0`; a file made before has no `stanceActs`: run `animation_clips.py` and then `voice_lines.py` again |

## The King in the Mists (G1_12, level 11) and the treant

### As recorded

One fight on the official server (28 Dec 2026, 1.0.1): every number below is ONE sample. `KingRecordedPoe2` (BossesAct1.King.cs, `Game_POE2_KING_RECORDED`,
on unless "0": the script from the guides, in the table further down). VoodooKingBoss2 is his human form, VoodooKingBoss3 the tree he turns into.

- **Comes** 0.26 s after the last of the last altar's called monsters has died ("The ritual altars of Freythorn", below); first move 0.65 s later.
- **Order** as recorded, with no pause between two actions; after its end it starts again (ours).
- **Blood pools** belong to no move of his: a beam from the altar (ServerBeamEffect), the pool on her 0.5 s after it, every 5.0 s, of the tree every 6.0 s.
- **Vine cascade** in five bursts along its line (waves 0, 3, 6 and 9 small, 10 big), **vine slam** from up to 25 cells.
- **Effigy**: VoodooKingDeathEffigy, a monster of its own that the server had no data of; the "affliction totem" sent before is another.
- **Hex**: a mark of 4 s. She who moves from its third second on is hit (Punishment), imprisoned for 3 s and then maimed. That standing still spares her is
  inferred from the skill's name (HexNoMovementAllowed): she moved when it was recorded.
- **Change** at 25 % (892 of 3567): nothing hurts him from then on, the action he is in runs out, then EASVoodooKingBecomeATree. The tree is created in that
  moment, hidden; he goes after 10.458 s and it acts at 10.49 s.
- **The tree walks** (18 cells a second), as he does not: from 36 cells to 28 before a slam and once from 67 to 36 before a shot. These two walks are the only rests of the fight; all else
  begins as the action before it ends (`BossMovePoe2.WalksWithin`; `Game_POE2_WALKS_TO_MOVES=0`: it stays, and leaves the slam out).
- **The tree** besides: six soulrends every 7.0 s, and the bug bomb (recorded once): from 1.07 s the ball hangs towards where she stood at the order, at
  most as far as the clip's contact point (31.9 cells at his size; our client: 32.0 with her 53 away); at 3.109 s (the clip's update_ball_target) it takes her cell, leaves at 3.217 s
  (move_all_stationary) and landed at 4.71 s, 43 cells on. Its flight is 400 units a second in space from 34.7 cells up, *fitted* to two flights (that one, and 20.2 cells in 1.08 s on our
  client). A slow or freeze in the middle of the clip delays it, the effigy and the hex as it does on the client (`Game_POE2_KING_PARTS_SLOWED`). Where it lands it bursts and leaves five spore pods within 0.5 s, which burst
  13.4 to 14.2 s later. Before, it burst 1.08 s after the order.
- **Ours**: the soulrends' reach (120 cells), the angles at which pools and effigies are placed, the beam's bytes (only the length of the official one is known).

### As built before

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| MPSVoodooKing2/3SpellProjectile | `monster_projectile_spell` | projectile | the shot | built (drawing: projectile agent) |
| GTVoodooKingVineCascade | `geometry_trigger` 535: a line, no part (null key) | action | a cone ×0.75 | action only: the row triggers nothing the server could use |
| GAVoodooKingVineSlam | `geometry_attack`, GroundSlam | action | a 14-cell circle | built |
| GPSVoodooKingBugBomb | `geometry_projectiles_spell` | projectile | a 12-cell circle | built, ours |
| EASVoodooKingSummonEffigy / DeathAuraEffigy | `empty_action_spell` | summon | totems woken | built |
| VoodooKingTeleport | `teleport_no_los` (Teleport), teleport_01 (contact 704 ms), `teleport_additional_distance_between_self_and_target` 15 | body move | `0x1c8` aimed at his new cell, no target object; the estimate there from the contact | built; the cell is ours (the player's distance + 15, away from the player: the AI is server-side) |
| VoodooKingDashForward / Back / Left / Right, hexes | `empty_action_spell` (move_fwd … 500 ms: a clip MoveEvent) | body move / curse | not used | gap: the clips' MoveEvents are not followed |
| `emerge` | VoodooKingBoss2.ot: 0 hides him, 1 shows him; MovementSpeed 0 (MonsterVarieties row 2010) | state | 1 from his creation (recorded: 1 in his first state message, 0.02 s after it); `light`, `first_aggro`, the life bar, 0x1da and the tapering buff 0.633 s later, as his start clip ends; he never walks | built; our client did not show the start clip (four fights, 29 Dec; also not with emerge 1 from the creation), cause open. With `Game_POE2_BORN_ACTING=1` (off, not seen in the client yet) he comes out of the last altar already in it, as recorded: no 0x1c8, his fight begins in the frame of his creation and his first move 0.65 s after it; without it 0.65 s pass before the start is ordered, so his first move is that much late. Where he stands in the arena from the beginning (no altars) his start is ordered as before |
| The treant at 25 % | his EASVoodooKingBecomeATree (morph_01, 10466 ms; the .ot's TransformIntoTreant line) with the treant's Emerge (morph_01 on VoodooKingBoss3.ao, 10466 ms) | transform | his action, the treant created with its Emerge running (sent later it stood fully grown for the whole time, two filmed fights), its first slam 0.07 s after the clip; seen rising in two filmed fights, 29 Dec; at his clip's only event (`unhighlightable`, 4923 ms) `emerge` 0 and his object is removed | built, threshold a guide's; the moment he goes is inferred |
| How far he shoots | MPSVoodooKing2SpellProjectile, `monster_projectile_spell`: the class's 120 with its `spell_maximum_action_distance_+%` -40, 72 cells (officially used from 22 to 65) | - | up to 72. Told at the edge, one order of 30 was not begun by our client: 71.6 cells on the server, 72.6 to 75.4 in the client as it arrived, and it was not taken up when she came nearer. No number in the data is smaller | built |

## The ritual altars of Freythorn

`Poe2RitualAltars`, `InstanceSessionPoe2.RitualAltars.cs`, `Program.Poe2RitualAltars.cs`; `Game_POE2_RITUAL_ALTARS`, on unless "0": no altars, and the King stands in
his arena from the start. Recorded once on the official server (28 Dec 2026, 1.0.1): three CanopyRitualAltar and the CanopyBossRitualAltar.

| Step (`current_state`) | What happens |
|---|---|
| 0 inactive | An altar with its ring (RitualRuneObject) and light (RitualRuneLight) on one cell, and guards of the league's own kinds (6, 7, 13; the boss's 10). Every monster whose place is within 100 cells feeds it, the area's own packs too (all 25 of those within 100 cells at two altars, none from 105 on). Each death adds to the progress (0x2fe, a float, 1.111 when all are dead) and to the light's size (1 + 9.978 x progress) and leaves a BloodPool for 12 s. The boss's altar has a force field on it (BossRitualForceField, seen with one altar finished, gone with three). |
| 1 ready | With at most four of them left (3, from 5 at once, then 4, 4 and 4 at four altars, one of them the Hunting Grounds'); the boss's with 5 of its 10 left (one case) and the other three altars finished. Only now can it be clicked (InteractionAction 1). |
| 2 active | The click: ritual_blank_buff, RitualBlocker, the quest flag DisableAreaTransitions; from 2.0 s on the league's own that died at this altar and at those finished before stand up again, one after another: 6, 13, 26 and 36. They take 20 % of the damage at first and all of it after 6 s (315 hits), and pay 0.6, 0.4, 0.2 and no experience the more often they were called. The altar with 13 guards also made three Pitiful Fabrications (two 01, one 02). |
| 3 finished | All called are dead (the boss's: the tree is dead). The flag is taken back, a line is spoken (not at the boss's), light and blocker go 1.02 s later, the "Summon Finn" point beside it shows. |

**The calls** are the recorded ones (`Poe2RitualAltars.Calls`): of the first, second, third and last ritual of a visit each call's time, kind and place round the altar. With the guards
fought in another order the kinds that are there take their places and the others the rest. One of the called is magic at the third (the axe man, 13th of 29) and at the last (the staff, 34th of
36), recorded once each: life x 2.48 as any magic monster's (85 to 211, 125 to 310), and only for that call. Their modifiers were not read: here they are drawn.

**The closed ring.** RitualBlocker.ao's hull is a ring of 16 corners, 24 to 27 units inside and 33 to 35 outside. The 12 bytes its creation has more than an unscaled one
are Positioned's three scale factors. At two altars she slid along a wall 69.9 cells from the middle: with 2 cells for her body the scale is 28.8 to 30.8, built as 30. In the
boss's ring she got 98 cells away, so its scale is at least 42; its own is not known, built as 43. The server's walk stops at the same ring (`Poe2RitualAltars.RingBlocks`).

**The creations** (blob bytes, official and ours):

| Object | Official (cases) | Ours | |
|---|---|---|---|
| RitualRuneLight | 33 (15), 45 with its size (12) | 25 and 37 | 8 more |
| RitualBlocker | 35 (4) | 35 | 12 bytes: the scale |
| BossRitualForceField | 24 (3) | 24 | |
| BloodPool | 33 (70) | 22 | 11 more |
| RitualRuneObject | 188 (12) | 158 | 30 more |
| CanopyRitualAltar | 388 (12); finished 347, 358, 362, 362 | 162 | 226 more |
| CanopyBossRitualAltar | 407 (3), 392 with three finished, 362 finished | 166 | 241 more |

The light has no component but Positioned that could take 8 bytes, and Positioned has two ways: a fixed height (first flag byte 0x04, i32 and f32) or an exact place (0x40, two
f32). Which was not recorded, and the altars' lines in the room files (ritual_1_01.arm and the others) set no fixed height, so ours is sent without and stands on the ground. The pool's 11 are
the same 8 and three switches (second byte 0x02).
Of an altar's components only Stats and Buffs can take more bytes than ours. Stats is a list of whatever numbers the server sends; the official one sends such as the client
cannot work out itself (a pet's: `movement_velocity_+permyriad`, `currently_has_no_energy_shield`, `virtual_on_full_life`, not those of its .ot). Buffs (1.0.1: table `0x143a95618`,
creation reader `0x1420dc6b0`) is a u16 count and for each buff, little-endian: u16 its number, u8, then `0x1420c96f0`: u16 BuffDefinitions row, u16 BuffVisuals row, u32, u32,
u16, u32, u16, u16, u16, u32, u32, a compact number, u8, the u16 and the values of the definitions that have them, u32 count and that many u32. A buff without values is 41 bytes, and
41 is what one finished altar has less (388 to 347). An altar not used yet has a buff with number 2, which the click takes away; which one it is was not recorded. All 130 official
creations of these objects (28 Dec) were stored with their length only, none with its bytes: a recording that keeps them would settle it. So the client's
code tells who writes the bytes, not what is in them, and they are not made up here. The altar's .ot and .otc read neither.

Not known: the name behind the progress' hash; that some of the called were magic is not built: two of them, one at each of the last two altars (a MaleAxe with 211 life for 85, a FemaleStaff with 310 for 125), while every guard that fell was normal, so the rarity is given at the call and not kept; two cases give no chance. Where the guards stand round their altar, which altar has which guards,
and that a second altar cannot be started during a ritual, are ours. Finished altars stay finished in an instance that keeps its monsters (`Poe2InstanceMonsters`: maps, and every area with
`Game_POE2_PROGRESSION_RULES=1`); in one that does not, monsters and altars start anew. A ritual she leaves starts again (ours). The altars of the Hunting Grounds are not served.

## The Executioner (G1_13_2, level 13)

As one recording of the official server shows him (28 Dec 2026, 1.0.1, one fight of 100 s: `seen once` below means one use in it). Code: `BossesAct1.Executioner.cs`,
`InstanceSessionPoe2.BalconyHelpers.cs`; tests: `ExecutionerRecordedPoe2Tests`. Seen in our client in three filmed fights (29 Dec 2026, seeds 1 and 3). `Game_POE2_EXECUTIONER_RECORDED=0`: the script from the guides.

His object is never glided to the server's cell (`Game_POE2_BOSS_NO_GLIDE`, for every boss and monster: PORTING-POE2.md, "No glide after an action"): the official server sends no 0x1e0 in the whole fight, for any
monster. With the glide our client let him slide up to 22 cells in his idle clip after nearly every attack, and the blow after his leap did not play once (the cause is open, see `0x1ca` below). What a
clip leaves between the two is not taken back; the order's cell and the client's were at most 1.4 cells apart after a walk while the glide was on (official: 2.2 at most over 106 orders).
An action ordered in the frame in which the stance changes is told to begin after it: `0x1c8`, `0x1da`, `0x1ca` (`Game_POE2_BEGINS_AFTER_STANCE`). *Recorded* so for the leaps from the wall of those with a
shield (22, flags 0) and with two axes (13, flags `0x1800`; ten more are told while their last action still runs, and stance and `0x1ca` come together 0.4 to 1.2 s later, as that ends), and for his blow behind him (once, 6501.183, flags `0x81`). *In our client* an order followed by a
stance without the `0x1ca` never began: 0 of 88 in two recorded fights, 87 leaps and that blow. Those helpers stood on the wall until they died while the server had them fight below. The crossbowmen's leap, with
no stance in its frame, played with flags `0x408` too. *Tried in our client* (29 Dec, eight shields in each form): with the `0x1ca` alone they do not leap either.
**When in the frame a message acts** (`Game_POE2_LEAPS_WITHIN_UPDATE`, off: *tried in our client*, 29 Dec 2026, it does not help: 0 of 9 shields leapt, although order, stance and `0x1ca` came with the recorded headers and 1.02 s after the creation). *Read in the client* (1.0.1, `0x14252e190`, `0x14252dcf0`): the object header is u32 object, u32 cause, u8 phase, u16 step.
Cause 0 (all we send otherwise) acts before any object is updated, an object's id within that one's update as soon as it is at that phase and step, `0xffffffff` after all updates. A stance message deletes an order that
still waits (`0x142232390`, for everything but a player). *Recorded*: the 22 leaps ordered as the rise ends come 1.023 s after the creation with the helper itself as the cause, phase 10: order at step 0, stance, buff and
stats at 8, `0x1ca` at 9. Why they do not leap, and take no later order either, is open.
**Created in the middle of an action** (`Game_POE2_BORN_ACTING`, 1.0.1 only; `ActingPoe2`). *Seen in our client* (29 Dec 2026, two starts): 28 of 28 helpers rise, of all three kinds; ordered with a `0x1c8` 0 of 90 did. The official server sends no `0x1c8` for a helper's rise (49 of 49): it runs from the creation. A helper
that came back into sight 0.63 s into its taunt went on from there (seen once). *Read in the client* (1.0.1): bit `0x10` of the Actor's third flag byte is the running action (`0x14254583a`), which counts as begun, so no `0x1ca`
either. In order: u32 skill, then (`0x141c20ba0`) u16 number, u32 stamp for its hits, u32 target object, i32 x, i32 y, u16 flags, 3 x u32 kept usage conditions, 3 x u8, f32 seconds, u8 0; u8; the clip (`0x14223a330`): u8 flags
(1 there, 2 stance, 4 index in the pool, 8 `then` part, 0x10 speed, 0x20 time), u16 row of Animation.dat, the flagged fields; u8 0 = it moves nothing (read only where the row's third bool, +0x1a, is false: Emerge and ChangeToStance1 yes, 505 of 1382 rows not); a u8 only in the middle of a StartTargetUpdateEvent; i32 0x566; then what the
action's class reads itself: Emerge (`0x4101`) an f32, what is left of `emerge_delay_ms`; ChangeToStance1 nothing. The clip is looked up in the stance named here, and each stance's table also has its enclosing block's keys
(`0x142079c00`). The lengths of the official records agree for a running Move (61 bytes more, 199 of the 319 records with that difference); a rise's length could not be told apart from what else those records carry.
*Inferred*: the flags `0x880` (the Crowbell's rise order's).
The client turns him at an attack's start to the player's own place, not to the order's cell: played after her recorded way, our clip rule ends 0.7 to 7 cells from the client.

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| MAASExecutionerBoss / ShortRange | `melee` | action | melee; he chooses anew every 0.198 s on his way (`BossScriptPoe2.Repicks`) | recorded |
| MAASExecutionerBossTriggerSlam | `melee`, `attack_maximum_action_distance_+` 60 | action | standing, up to 60 cells; GAExecutionerSlam at its contact (+1.35 s) | recorded, 3 uses |
| GAExecutionerMegaSlam | `geometry_attack` | action | circle, then ExecutionerGATriggered1 to 3 at the clip's donut1 to donut3 (+3.10, 3.24, 3.40 s) | parts recorded once |
| EASExecutionerGuillotineDrop | `empty_action_spell` | action | a mark where she is at `guillotine_marker` (1.437 s), GAExecutionerGuillitineDrop (so spelt in the data) there at `bonk` (3.146 s) | recorded, 4 uses; which .ao the mark has is inferred from its name |
| EAAExecutionerLeapSlam | `empty_action_attack` | action, flags 0x81 | from 58 to 68 cells; at its contact (2.378 s) GAExecutioner2H, SlamAxeImpact, SlamAxeMelee, stance3 (0x1da) and `reverse_slam` 1 | seen once (61 cells) |
| GAExecutionerReverseSlam | `geometry_attack`, `action_do_not_face_target` | action, flags 0x81 | after the leap only, as its clip `1h_reverse_slam_01` stands in stance3 alone; strikes behind him; stance1 again | seen once |
| EAAExecutionerSummonTaunt | `empty_action_spell` | action | calls nobody: at `summon` (2.164 s) all who wait with two axes leap in; only while one waits | recorded, 5 uses |
| ExecutionerChannelledSlam | `supercharged_slam` (class ChannelledSlam), no Animation | channel | never used | crashes the client: the class's start reads the position of the `contact` event of the clip that ends the channel (0x1417b01a0 → 0x1420fe9af), and a skill without an Animation has no such clip. He did not use it officially either |
| EASExecutionerChangeTo2h, EASExectionerReturnTo1h | `empty_action_spell` | - | not used: there is no second phase | recorded: neither in the whole fight. The 50 % phase was a guide's |

His entrance lasts 11.25 s; until its end he is hidden and cannot be hurt, and the damage taper all bosses have begins with that end, not with the fight (6458.116 and 6469.369).

**His soldiers.** They come by his life and not by his taunt: 0.03 to 0.52 s after each share, on the room's MeleeMercSpawner and RangedMercSpawner places (49 of 49, 0.0 cells off).

| Life % | 90 | 80 | 70 | 60 | 50 | 45 | 40 | 35 | 30 | 25 | 20 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| InfectedMercenaryAxeShieldExecutionerMinion | 4 | 4 | 2 | 2 | 1 | 2 | 3 | 2 | 2 | 1 | 2 |
| InfectedMercenaryAxeAxeExecutionerMinion | 0 | 1 | 3 | 2 | 3 | 1 | 2 | 2 | 2 | 2 | 2 |
| InfectedMercenaryCrossbowExecutionerMinion | 2 | 2 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

- Up there they are hidden and cannot be hurt (eight stats, all 0 from the leap on). They come with an invisible buff, number 2, and lose it (`0x1ec`) in the frame of their leap, between the stance and the stats (`Game_POE2_HELPERS_HIDDEN_BUFF`). *Recorded* for all three kinds, a man with a crossbow as he came down after his death; no `0x1eb` gives it, so it stands in the creation record (`MonsterObjectPoe2.Buffs`, *read in the client*, 1.0.1: `0x1420dc6b0`, `0x1420c96f0`; its length, 41 bytes, is confirmed by 17 official records). Which buff it is the recording does not say: `hidden_monster` is *inferred* from the stats that go to 0 with it. Not seen in our client yet.
- Shield: Emerge (1.0 s), then ExecutionerMinionLeapSlam to 2 to 6 cells from one of the room's ExecutionerBossTargetMarkerSerialized. Two axes: it cheers every 3.70 s until his taunt.
  Crossbow: it cheers every 3.52 s, shoots GTInfectedMercIncendiaryBolt when she is within 108 cells, and leaps in about 5 s after his death.
- In the leap's frame each axe soldier is told its stance with S→C 0x1da: 5 with a shield (25 of 25), 4 with two axes (20 of 20). Without it the client stays in the variety's own stance2, whose
  clips are the unarmed ones: the T-pose of ours.
- One fight cannot tell whether the numbers are fixed or rolled, nor which of two near places they choose.

His damage, read from her life with her 36 armour undone (seven plain hits, one fight): .57 to .76 of the level damage × his 400 %. That is MonsterUnique's
`monster_rarity_damage_+%_final` −35 with the spread of 20 % (.52 to .78), which the server's bosses have.

The field at the entrance and StageBlocking close the ground: "The arena's force field" above.

## Candlemass, the Living Rite (G1_15, level 15)

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| MeleeAtAnimationSpeedFire, MAASManorGargoyleSweep / Cleave | `melee` | action | melee / cone / line | built |
| DTTManorGargoyleLeapSlam | `empty_action_attack`, LeapSlam = leap_slam_01 (`leave_temp` 1899, `hit_temp` 2233 ms) | body move | a circle | gap: an empty action moves only by its clip's MoveEvents, not followed |
| EASManorGargoyleFlameBreath | `empty_action_spell` | action | six cone hits | built, ours |
| GTManorGargoyleProjectileBarrage | `geometry_trigger` 500 (a line along target − caster, centred on the player: 140 × 100 cells, √ distance, jitter 15) → MMSManorGargoyleCandleProjectile, crouch_forward_01's 20 contacts | triggered mortars | four `0x1f9` per contact (80), a 7-cell spell hit where each lands | built, ours (radius, flight speed) |

## Count Geonor and Geonor, the Putrid Wolf (G1_15, level 15)

**Rooms.** Ogham Manor has no `mapboss` point, only the two rooms' minimap icons, each in the folder of its boss
(`Metadata/Monsters/Gargoyle/GargoyleBoss/Objects/BossRoomMinimapIcon`, `Metadata/Monsters/Baron/Objects/BossRoomMinimapIcon`;
Steam build 27491293, seeds 1-3). The level lists Candlemass's first, `bosses.json` Geonor first and the wolf second.
Handed out in order, Geonor stood in Candlemass's room, the wolf awake in his and Candlemass nowhere. `Poe2Bosses.Assign`
keeps a boss out of another's room: each has its own, and the wolf only comes from Geonor. The `Game_POE2_QUEST_KILLS`
shortcuts follow the same rule (his room gives the wolf's flags).

**The change into the wolf.** `EASBaronBossHumanTransformToCorruptWolf` and the wolf's Emerge start together. His `.ot`
handles `removed` 1 with RemoveCollidability, DisableRendering and PauseAnimation, but leaves him targetable: the client
went on aiming at the invisible Geonor and the wolf in the same place was never hit. So his object is removed (`0x2fa`,
`LeaveFight`) at `remove_me` (3434 ms), and a reset creates it again. BossBase.ot has no handler for `boss_life_bar` 0, so
`disable_life_bar` 1 hides his bar. The `hidden_monster` buff changed nothing. Seen live on build 27491293 (below).
The King in the Mists' clip has no `remove_me`; he leaves at its `unhighlightable` (inferred). `bb_visible` 0 did nothing for him:
BossBase.ot reads it only with `use_shared_skill_events` 1, which no boss with a script here has. Tavakai's forms and the map copies
([late bosses](../../PORTING-POE2.md)) leave as Geonor does (simulated only).

**The end of the fight.** A death in the wolf phase, or leaving the arena for longer than its reset takes, puts the wolf back
and starts again with Geonor (a pause of the client does not count). The wolf's death finishes him too (`FightWon`): Resurrect at Checkpoint does not bring him back,
and an entry to the same instance places neither form (`MonsterBeaten`, also with the progression rules).

**Seen live** (Steam build 27491293, both fights on, kill shortcuts and packs off; the bosses' life lowered in a private
copy of the data, the player put into the arena because the boss elevator is not served). Geonor turned at a third of
his life; the wolf's object came at once, his went 3.4 s later, and every later attack named the wolf. One bar at a
time. The change set no kill flag. After a death in the wolf phase Geonor was back with full life and the second fight
ran to the end. The wolf's death set `G1_15BaronBossKilled` and `IronCountKilled` once, dropped the loot and moved the
quest on to the Hooded One; entering the same instance again placed neither form. The King in the Mists was not checked.

**Open.** At half life (`moonlight` 1) the wolf's `.ot` puts its moonlight at the closest
`Metadata/MiscellaneousObjects/ArenaMiddle`, which the server does not send: the client logs "Expression passed to
function gave an empty result" once and the fight goes on.

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| CTS1BossFightStart | BossBase.ot starting effect | intro action | at aggro (his `.ot` plays "No noose this time") | built (his GEAL pre-fight sequence: another agent) |
| TCBaronBossHumanImpale (Impaling Charge) | `table_charge`, ChargeStart / Charge (`movespeed_1370u`) / ChargeEnd | body move | a line hit; when it missed, MASBaronBossBackwardsChargeCleave (melee Cleave, 30 % cold) follows ("If he misses, he will follow up with a Frost Cleave", web:poe2wiki) | gap: TableCharge's run; the follow-up built |
| GABaronHumanEpicThrust, EAABaronHumanLacerateSlam | attacks / empty actions (GTBaronHumanFrostWallL/R: no part) | action | lines / cones | built, ours |
| His wolf form: EASBaronWolfLeapMid / Long / Long2, EAABaronWolfBloodTeleSlam, EAABaronWolfBloodBallDash, EASBaronWolfWerewolfSummon, DTTBaronWolfBloodPortalIn / Out | keys of BaronHumanFormWolf.act only (Flurry, TempestFlurry, Teleport, SpellAreaOfEffect, SummonMinion, DodgeLeft / Right); MonsterShapeShift Id 7 turns BaronBossHumanForm into BaronBossHumanFormWolf through his `transform` skills (BaronBossShapeShiftToWolf / FromWolf, ActionTypes Transform; EASBaronBossHumanShapeshiftToWolf, cd 40 s, plays the same clip) | shapeshift | not used: his human ACT has none of these keys | gap: the Transform action (factory `0x1414e9b20`) is not decoded |
| DTTBaronBossCorruptWolfJump (the Putrid Wolf) | `dash_to_target`, DodgeForward = attack_jump_01 (leave_ground 1066, hit_ground 1499, dash_slash 1540 ms), `leap_slam_minimum_distance` 25, `walk_emerge_extra_distance` −15 | body move | the leap followed (each leap ends 15 cells short of the player); a 15-cell circle at the landing at hit_ground | built (radius: the gap the slash reaches, ours) |
| EAABaronCorruptWolfBloodTeleSlam | `empty_action_attack`, Teleport = blood_teleport_slam_01 (tele_out 1413, tele_in 1540, reappear 2540 ms), state `tele_hide` | body move | a circle at the player | gap: an empty action does not move him; the server's own move is AI |
| The Putrid Wolf's melee, breath, icicles, moonbeams | `melee`, `geometry_spell`, GTBaronBossIcicles (follows speed, no part), EASBaronCorruptWolfMoonbeams (empty action; GTBaronCorruptWolfMoonbeams is not linked to it in the data) | action | cones / circles | built, ours; the icicle objects (SOBaronBossIcicles) and moonbeam points are a gap |
| The wolf at 50 % (web:poe2wiki: "After being reduced to 50% life, Count Geonor transforms"; was 33 %) | his EASBaronBossHumanTransformToCorruptWolf (transform_to_corrupted_wolf_01, 4000 ms: `transform` 1834, `remove_me` 3434 ms) with the wolf's Emerge (the same clip on BaronPhase3.ao, 6800 ms; its root move at 3433 ms against his `remove_me` 3434: the clips start together) | transform | his action; big_wolf_time 2 then 3 (QueueTextAudio: the dialogue pair; `transform_dialogue_option` drawn 1 or 2 at aggro, ours), seen_phase_change 1 (kept over a reset; a retry sets only big_wolf_time 3, without a dialogue: inferred from his `.ot` and the footage); the wolf woken at his cell with its Emerge, busy 6.8 s; `removed` 1 at remove_me | built, threshold web:poe2wiki |
| The Iron Citadel's forms (MapUberBoss_IronCitadel: BaronBossHumanFormMap, BaronBossCorruptedWolfFormMap) | BaronHumanFormMap.ot preloads the map's wolf; the wolf has the campaign wolf's 27 skills, the Count MAASBaronEndgameBasic instead of his basic attack; his `.ot` plays Count_PhaseChangeMap_Random at the change only while `big_wolf_time` is 0 | as in the campaign | the same scripts, without `big_wolf_time` and without Act 1's quest flag; the map is complete when the wolf dies (the Count only hides) | built, not seen in the client; gap: GTBaronMapCorruptedBeamIntermittent, the Count's only new skill (when he uses it is not in the client files) |
| Blood Moonbeam at 25 % (web:poe2wiki: once on reaching 25 %, then in waves; the pale Moonbeam only above 25 %; was 50 %) | `moonlight`, EASBaronCorruptWolfMoonbeamsRed | state + action | sent; the red beams open the phase, the pale ones stop | built |
| Wolf form at 75 % (web:poe2wiki: he plants Agnar and shapeshifts periodically) | MonsterShapeShift / Transform | — | not used (the Putrid Wolf's fog circle is built: `FogCircle`) | gap: Transform not decoded; what recordings show of both (times, the cooldown match): [poe2-boss-fights-web.md](poe2-boss-fights-web.md), "Footage" |

### Geonor's change and the wolf's death on the frozen client

Live test on Steam build 27643583, 28 December 2026, with the server code of `1b5ccd15` (main up to `b64c75ca` changes only roadmap tools). G1_15, seed 1,
`Game_POE2_BOSSES=1`, `Game_POE2_QUEST_KILLS=0`. The bosses' life and damage were the server's own, and the player rode the lift both times.

Aids: `Game_POE2_PACKS=0`, a login at the checkpoint nearest to the lift (`Game_POE2_CAMPAIGN_START=1`, `Game_POE2_SPAWN`), and a disposable save with a level 50
character, 35 levels above the area. The combat recorder (`Game_POE2_MEASURE_DIR`) gave the lives.

| Point | What happened |
|---|---|
| The change | In both fights at 4597 of 9193: half of his life, rounded up, where the server stops the blow that would go past it (`FloorOf`). At once his bar went and the wolf's object came. His object was removed 3.5 s later and the wolf's bar came after 6.8 s. The two bars were never on together. |
| Active target | During the first change the client sent four more attacks at Geonor's object; none hit and he lost no life. The first hit after each change named the wolf. |
| Credit for the change | None: no kill, no drop, no quest flag. `IronCountSeen` and `IronCountArenaEntered` come at the start of the fight. |
| Death in the wolf phase | The wolf was at 9349 of 11832 and in his fog. One of the wolves he summons gave the last blow. |
| Retry | Resurrect at Checkpoint removed the wolf and created Geonor. After the second ride down he stood there as a man with one bar, and his first loss started from 9193. That fight ran to the end. |
| The wolf's death | `G1_15BaronBossKilled` and `IronCountKilled` were saved once and the loot dropped once (four rare items, two piles of gold). The log names both forms as killed in the same tick: `FightWon` finishes Geonor with the wolf. The quest went on to "Return to Clearfell Encampment and speak to the Hooded One". |
| Afterwards | Back through the town portal into the same instance: neither form was placed and the arena was empty. |

In the camp the first click on the Hooded One played "Death of the Count" at once and saved `HoodedOneEndOfActGossipSeen`, so the option was already grey when
his list opened.

Limits:
- The quest gave no reward item. The client's data has an offer for it (TheIronCount), but no known NPC option gives it (see [the quest notes](poe2-quests-act1-2.md)).
- The killing blow of the death test came from a summoned wolf, not from the wolf himself.
- After the wolf's death the player saw the Hooded One appear and touch him. The server created only the loot then, so this is probably the client's own scene (inferred).
- A fight at the level and gear a player normally has here was not tried.

## Body moves

The client moves a boss for these action classes itself, from the server's `0x1c8` (lockstep); the server only follows
(`BossBodyMovesPoe2`, `Game_POE2_BOSS_BODY_MOVES`, on). Static, build 26744644; `scripts/re/poe2/action_registry.py`
lists every ActionTypes name with its factory (the registry `0x14198dcd0`), `stat_reads.py` the stats a range of code
reads. The event names are matched by their hash (FNV-1, folded `(h >> 16 ^ h) | 0x8000`).

- **DashToTarget / DashAttackToTarget** (factories `0x1413fc770` / `0x141484e90`, vtables `0x1432762a8` /
  `0x14321b560`): the event slot `0x141b0d9e0` starts the move on `leave_ground` (`0xf1d5`) and keeps the time to the
  next `hit_ground` (`0xf2b2`); the start (`0x141b0dfd0`) works out the end (`0x141b0e240`) from the boss's cell and the
  target object's cell at that moment: d = |target − boss| raised to `leap_slam_minimum_distance`, cut to
  `skill_maximum_travel_distance` when not 0, then the vector scaled to d + `walk_emerge_extra_distance` (rounded half
  up, `0x14016cc10`) when the extra is above 0 or d above −extra, else the target itself; a Bresenham walk
  (`0x141b121c0`) stops it at the last accepted cell (the server: its walk map). Distance / time is the speed.
- **Teleport** (`teleport`, `teleport_no_los`; factory `0x1413f8ea0`, vtable `0x1432d8548`): the start (`0x141517c10`)
  keeps the `0x1c8`'s target cell; `skill_behaviour_variation` 2–7 compute other cells (`0x141ae88f0`: behind the target
  by `teleport_additional_distance_between_self_and_target` and both radii, along the facing by
  `leap_slam_minimum_distance` …), none of the Act 1 teleports has one; the first contact (`0x141517420`) sets the
  position. So the server names the end as the target cell and no target object.
- **Record stats**: the client reads these stats from the skill's Actor record only, so a boss skill of these classes
  carries its `leap_slam_minimum_distance`, `skill_maximum_travel_distance`, `walk_emerge_extra_distance` and
  `teleport_additional_distance_between_self_and_target` (`BossBodyMovesPoe2.RecordStats`).
- **ShieldCharge** (decoded 2026-12-05; the full account is [poe2-boss-fights-web.md](poe2-boss-fights-web.md),
  "ShieldCharge"): the run starts with the action (variation 0), ends `shield_charge_extra_distance` past the target
  cell, at the mover's base speed × (1 + `movement_velocity_+permyriad` / 10000), and with
  `shield_charge_continue_past_target` hits the target object in passing (`0x141c7cce0`). Not started since 2026-12-26
  (`Game_POE2_SHIELD_CHARGE=1` starts them): the client of build 27491293 does not make the run. The notes below were the
  starting point.
- **Not decoded** (earlier notes on ShieldCharge: registered `0x141477c1a`, factory `0x14147adb0`, vtable `0x143230c68`). Its target:
  `0x141c7bc20` keeps the start cell (+0x180 → +0x470) and, when `shield_charge_extra_distance` (`0x1c6`) is not 0,
  moves the action's target cell (+0x150) on along the line by that many cells (the vector × max(0, (extra + d) / d),
  `0x14016cb70`): 0 / 25 / 50 cells for the Miller's Near / MediumNear / Far charges when the record carries the stat
  (measured: 0 for Near, 58 for Far). Its speed
  `0x141a7ee30` = (`movement_velocity_+permyriad` + a per-clip constant) / 10000 × the action speed × the actor's
  `+0x550`, the constants chosen by the charge clip set's name (`0x141c7e1f0`: 525.8, 819.7, 447 …). Its start,
  its stop on contact and at obstacles are measured for the Miller ("Live client" above), not decoded
  (`SetupCollisionCallback`). TableCharge (`0x141477be7`, factory `0x14147acb0`; the Miller's
  and Geonor's charge loops carry a `movespeed_<n>u` event), MinotaurBurrow (`0x1414781d3`), LeapSlam
  (`0x141477c4d`) and Transform (`0x1413ebcde`) likewise. The clips' MoveEvents are decoded (PORTING-POE2.md, "A clip that
  moves its actor"), but the bosses' empty actions that move by their clip (the King's dodges, Candlemass's leap,
  Geonor's charge ends) are not followed yet.

## What is not derivable from the client

- The phase thresholds and every telegraph time a script gives (the `.ais` files are server-side).
- The mortar parts' flight time (the kit's 40 cells/s). (The hit shape of a GeometryAttack / GeometrySpell part, at a
  trigger point or as a move of its own, is its row's since 2026-12-04, with bosses.json regenerated:
  `Game_POE2_GEOMETRY_HITS`, PORTING-POE2.md, "GeometryAttack and GeometrySpell: the record and the shape"; the "ours
  (shape)" circles, cones and lines in the tables above are then replaced by the row's shape.)
- A trigger's origin 3 (the contact point of the boss's clip: taken as its cell), and a geometry move's when the script gives
  its time (only a move timed by its clip, as the Devourer's tail's, is placed at the clip's `contactAt`), origin 6, the stat-scaled rows (the Rust King's
  cascades and combos), the rows that follow the caster's speed (the Putrid Wolf's icicles).
- Where the AI sends a teleport (the `0x1c8`'s target cell: the King's is ours), and the server-side moves of empty
  actions (the Putrid Wolf's blood teleport slam).
- Which empty action triggers which GeometryTrigger or SpawnObject skill when the data does not link them (the
  Druid's pods, the Putrid Wolf's moonbeams, Beira's spears and revive wave): server AI.
- A daemon's motion (MoveDaemon's columns, read by the server only; Beira's `speed_up` / `speed_down` factors) and an
  ExecuteGEAL's target rule (Beira's corpse detonation).
