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
| GTSwollenMillerZombieSummon | `geometry_trigger` 492 → SSMMillerZombieHoardSpawn (alternate_minion 1046, 1 each), SummonMinion (get_angry_01 contact 928 ms) | summon at trigger points | ten Drowned over 2 s from the contact, a random turn round him (direction 7), 25–70 cells out, a refused point drawn again (retry); each stands on the nearest cell with room for its size (walk value above object_size, `StandingCell`), or it finds no way out | built (10 adds); the choice of the nearest cell is ours |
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
| MudBurrowerBurrowSpam | `minotaur_burrow` (MinotaurBurrow) | body move | a circle at the player | built as recorded (dive 0.65 s over 20 cells, 60 cells a second, up in 1.0 s); MinotaurBurrow is not decoded, no untargetable time |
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
  `0x142243f50`, off `0x142244590`). "On" lays the `Hull` of the door's model over the ground, `proj_tri` for walks and shots alike.
- The level gives a door its own model: `force_wall.ao` (39 cells wide), `force_wall_extra_width.ao` (65: G1_6, G1_13_2) or G3_14's
  `boss_door_forcefield.ao` (68). `Program.Poe2ArenaFields.cs` lays the same hull over grids of the session's own. With seed 1 no way leads round any of
  the fields of the 22 areas (`ArenaFieldsPoe2Tests`). An unknown hull (no game files), or `Game_POE2_QUEST_BLOCKERS=0`: a picture on both sides.
- Who stands in the doorway: `BossForceFieldDoor.ot` has `shunt_objects_away`. The client moves each body whose cell has no more room for it along the line
  across the field, as far as the longer side of its bounds, towards the nearer end first, to the first cell with room (`0x142245270`,
  `0x142245470`), but not in lockstep (world `+0x68c` = 2), which it plays here. So the server does it by the same rule and sends 0x1dd.
- OURS: the field waits until the player is on the boss's side, and goes down when he is put outside alive (a checkpoint's travel). Our bosses
  notice him by `MaxAgroRange`, often from outside the door (the Goblin Giant: 135 cells, the door 86 away; the Queen of Filth: 200 and 161).
  A field that closed at once would keep him out for good. What the real server does then is not in the client. His minions that are left
  outside are brought to him, as after a checkpoint's travel (ours too).
- The radius that resets a fight (`BossArenaPoe2`, ours) does not count for a player whom the raised field holds in: Draven's is 75 cells and
  his door stands 105 from him, so a player at the field for 8 s started the fight again and opened it (seen live on 2026-12-28).
- Live on build 27643583 (2026-12-28, Draven, seed 1): the client takes 0x1f1 "on" and "off". At the field the player stops at y 854 to 855 along its width
  (the door stands at 860), walking and rolling, for a minute in one go without a reset; Explosive Spear ends at it, as seen on the screen. After death
  and checkpoint it is down and comes up again behind him; after the kill he walks out. Not seen live: a body in the doorway as it rises, other bosses.
- In G1_8 the crypt's secret door (`Poe2SwitchDoors`) and the field write into the same grids of the session's: `Poe2ArenaFields` takes the copy
  that `Poe2ClosedByDoors` made.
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
| RustKingSwordRainEAA | `empty_action_attack`, Snipe | action | three circles at the player | built, ours |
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
(of thirty 11 with a sword, 9 with sword and shield, 10 with a bow: a third each is inferred; no table links them to the daemon).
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
| SOFungusBehemothSpawnPod | `spawn_object` (FungusPod1–3) | spawned object | not used (which action triggers it is server AI) | gap |

## Lachlann of Endless Lament (G1_7, level 7)

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| BitterGuyMelee / SweepMelee | `melee` | action | melee | built |
| BitterGuySlam | `geometry_attack`, LeapSlam | action | a 12-cell circle ahead | built, ours |
| BitterGuyBrutusSlam | `brutus_ground_slam`: a 60° cone, 3–5 effects, 1 s waves | action | a 50-cell cone | built, ours (one hit for the waves) |
| BitterGuySummonWife | `summon_specific_monsters_in_front` | summon | wife ghost woken | built |
| BitterGuySummonSwarm | `summon_specific_monsters_in_front`: one BitterGuyWifeSurge, whose attack is BitterGuyWifeSwim (Dance = fly_away_01, 1666 ms: 15 contacts from 50 ms on, 120 ms apart, 168 to 1724 units ahead, then `disintegrate`) | summon, then her own action | she flies one line; a BitterGuyWifeDamage circle (radius 9) at each contact, then she is gone. Before, she chased the player and struck him every 1.7 s without a warning | built; that each contact strikes and that she is gone after it is inferred from the clip |
| CGEBitterGuyColdGroundDegen | ground | ground | not used | gap |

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

## The Crowbell (G1_11, level 10)

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| Melee swipes, slashes, combos (and the bell's) | `melee` | action | melee | built |
| CrowbellDoubleSlamEAA / BellSlamEAA / SlamWaveEAA / BellWhirlEAA | `empty_action_attack*` (their TriggerGA parts have no GeometryTrigger row) | action | the ground slams strike at groundslam_01's `geotrigger1` and `geotrigger2` (803, 1267 ms) and, in stance2, at enraged_groundslam_01's five (1734 to 3600 ms), each where its event is; the others circles / lines | built; the others ours |
| DTTCrowbellLeapSlam | `dash_to_target`, LeapSlam = leapslam_01 (leave_ground 736, hit_ground 1306 ms), `walk_emerge_extra_distance` −7 | body move | the leap followed; a 12-cell circle where he lands, at hit_ground | built (radius ours) |
| CrowbellBellCharge | `shield_charge`, `shield_charge_extra_distance` 30, `base_movement_velocity_+%` 45, `base_deal_no_damage` | body move | the run to the player's cell + 30 at MovementSpeed × 1.45; the hit when it passes the player is CrowbellBellChargeTriggerGA's (× 1.4) | built, off by default as the Miller's (ShieldCharge) |
| The bell at 50 % | ChangeToStance3 (CrowBell.act stance3 "no enrage, with bell", `grabbing_bell_01`), `with_bell` | stance + states | sent; the bell's moves (stance3's keys) | built, threshold web:poe2wiki ("At about half health"). Stance2 ("enrage, no bell": `enrage_01`, the *Enraged moves) is not used: when the real fight enters it is server AI. |
| Clips of a stance | A `stance` block replaces keys of the ACT, not only adds some: with the bell Flurry is bell_combo_01 (4000 ms, `geotrigger` 1804), OffMelee bell_attack_02 (`contact` 827), GroundSlam bell_attack_01 (`smash` 850, `geotrigger` 900, 256 units ahead); enraged he has clips of his own too | animation-clips.json `stanceActs`, `Poe2AnimationClips.InStance` | every lookup of a clip, its length and its events goes by the stance the last ChangeToStance action named (`InstanceSessionPoe2.Stances.cs`), for every monster | built; off with `Game_POE2_STANCE_CLIPS=0`; a file made before has no `stanceActs`: run `animation_clips.py` and then `voice_lines.py` again |

## The King in the Mists (G1_12, level 11) and the treant

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| MPSVoodooKing2/3SpellProjectile | `monster_projectile_spell` | projectile | the shot | built (drawing: projectile agent) |
| GTVoodooKingVineCascade | `geometry_trigger` 535: a line, no part (null key) | action | a cone ×0.75 | action only: the row triggers nothing the server could use |
| GAVoodooKingVineSlam | `geometry_attack`, GroundSlam | action | a 14-cell circle | built |
| GPSVoodooKingBugBomb | `geometry_projectiles_spell` | projectile | a 12-cell circle | built, ours |
| EASVoodooKingSummonEffigy / DeathAuraEffigy | `empty_action_spell` | summon | totems woken | built |
| VoodooKingTeleport | `teleport_no_los` (Teleport), teleport_01 (contact 704 ms), `teleport_additional_distance_between_self_and_target` 15 | body move | `0x1c8` aimed at his new cell, no target object; the estimate there from the contact | built; the cell is ours (the player's distance + 15, away from the player: the AI is server-side) |
| VoodooKingDashForward / Back / Left / Right, hexes | `empty_action_spell` (move_fwd … 500 ms: a clip MoveEvent) | body move / curse | not used | gap: the clips' MoveEvents are not followed |
| `emerge` | VoodooKingBoss2.ot: 0 hides him, 1 shows him; MovementSpeed 0 (MonsterVarieties row 2010) | state | set to 1 at aggro; he never walks | built |
| The treant at 25 % | his EASVoodooKingBecomeATree (morph_01, 10466 ms; the .ot's TransformIntoTreant line) with the treant's Emerge (morph_01 on VoodooKingBoss3.ao, 10466 ms) | transform | his action, the treant woken with its Emerge and busy for it; at his clip's only event (`unhighlightable`, 4923 ms) `emerge` 0 and his object is removed | built, threshold a guide's; the moment he goes is inferred |

## The Executioner (G1_13_2, level 13)

| Skill | Data | Delivery | Server | Status |
|---|---|---|---|---|
| MAASExecutionerBoss / ShortRange / TriggerSlam | `melee` | action | melee / a 60-cell line ×3.3 | built, ours (line) |
| GAExecutionerMegaSlam, EASExecutionerGuillotineDrop, EAAExecutionerLeapSlam | `geometry_attack` / empty actions | action | circles | built, ours |
| ExecutionerChannelledSlam | `supercharged_slam` (class ChannelledSlam), no Animation | channel | never used | crashes the client: the class's start reads the position of the `contact` event of the clip that ends the channel (0x1417b01a0 → 0x1420fe9af), and a skill without an Animation has no such clip, whatever his ACT or stance. Inferred: a leftover of the data. His charged slam is GAExecutionerMegaSlam (`1h_charge_up_slam_01`) |
| EAAExecutionerSummonTaunt | `empty_action_spell`, Taunt | summon | minions woken | built |
| "I grow impatient!" at 50 % | GuillotineExecutioner.act has no two-handed stance: stance2 is his pre-emerge stance, stance3 the leap's end. EASExecutionerChangeTo2h (WeaponBuff = 1h_to_2h_taunt_01, 2033 ms) and EASExectionerReturnTo1h (5985) are not used | script | no clip and no message of its own; he calls one helper more. The change to two hands is a leftover (inferred): the ACT names none of the rig's 2h clips and no clip for GAExecutioner2H, his line for the change is on the clip 1h_to_2h, which the ACT does not name, and the axe hung 1 to 3 m beside him while 1h_to_2h_taunt_01 ran (our client) | built, threshold ours |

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
