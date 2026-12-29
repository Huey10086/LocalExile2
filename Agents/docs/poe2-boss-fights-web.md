# PoE2 boss fights: what the web supplies that the client cannot

> **Build:** the addresses, table rows and wire ids on this page are for Steam build 26744644 (0.5.5) unless a line
> names another build. Check them on 1.0 before use: [message ids](poe2-client-messages.md), [1.0 notes](poe2-1.0.md).

The boss AI (`.ais` files: which move when, the life thresholds of the phases, where a teleport goes, which corpses a
skill picks) runs on GGG's server and is not in the client bundles. Everything else (skills, clips, telegraph times,
GeometryTrigger rows, voice-line bindings, action classes) is client data and stays the authority. This page lists the
server-only facts taken from the public boss pages, each with its provenance, what the engine did before, and what it
does now. Steam build 26744644; pages fetched 2026-12-05.

Code: `src/GameServer.Core/Protocol/Instance/Bosses/BossesAct1.cs`, `BossesAct2And3.cs`,
`src/GameServer.Core/World/Poe2BossesLate.cs` (`Phases`), the engine `InstanceSessionPoe2.Bosses.cs` /
`BossEnginePoe2.cs`, body moves `BossBodyMovesPoe2.cs` / `InstanceSessionPoe2.BossBodyMoves.cs`. Per-act delivery
tables: [poe2-act1-bosses.md](poe2-act1-bosses.md); the abilities and cues each page lists, per boss:
[poe2-boss-abilities-web.md](poe2-boss-abilities-web.md).

## Sources and how to refresh them

| Site | Used for | How |
|---|---|---|
| poe2wiki.net | phases and thresholds, ability lists per phase, voice-line cues, chains ("if he misses …") | `python scripts/re/poe2/web/boss_pages.py` (MediaWiki `api.php?action=parse&prop=wikitext`; robots.txt allows it, `/index.php` is disallowed), then `python scripts/re/poe2/web/boss_summary.py Agents/docs/poe2-boss-abilities-web.md` |
| poe2db.tw | the monster pages (MonsterVarieties stats, the GrantedEffects with their stats): client data again, kept for cross-checks | the same script, `/us/<Name>` |
| maxroll.gg | **not fetched**: its robots.txt forbids automated retrieval and data mining | values earlier agents took from its guides by hand are labelled "a guide's" and replaced where poe2wiki gives a number |
| mobalytics.gg | not used: no PoE2 boss page found with numbers beyond poe2wiki's | — |
| YouTube recordings of a fight | what GGG's server did, timed: the boss's life bar and the chat (every voice line) are on screen | by hand, per fight: "Footage" below (`video_bossbar.py`, `video_chat.py`) |

Raw pages: `data/web/poe2wiki/<title>.json` and `data/web/poe2db/<name>.html` (gitignored; the cache is never
refetched; requests are 2 s apart with a generic User-Agent and back off on HTTP 429). A value in the code taken from a
page says `web:poe2wiki.net/wiki/<Page>` next to it.

Web pages describe what players see; where one disagrees with the client the client wins and the row says so.

## Phase thresholds

"Before" is the engine's value until 2026-12-05 and where it came from. A threshold no fetchable page gives stays as it
was, marked unconfirmed.

| Boss (variety) | Web | Before | Now | Status |
|---|---|---|---|---|
| Count Geonor → Geonor, the Putrid Wolf (BaronBossHumanForm) | "After being reduced to 50% life, Count Geonor transforms … Phase 2 begins with Geonor restored to full life" (Count_Geonor) | 33 % ("poe2wiki", an older revision) | 50 % | built; footage: 50 %, and on the first fight a dialogue of 24 s comes before the transform ("Footage") |
| Geonor, the Putrid Wolf: Blood Moonbeam (BaronBossCorruptedWolfForm) | Moonbeam "Used when above 25% life"; Blood Moonbeam "Used only once when reduced to 25% life … beams will continue to fall in waves periodically" | 50 % (a guide's), pale beams kept | 25 %: the red beams open the phase (EnterEffect EASBaronCorruptWolfMoonbeamsRed) and repeat on their cooldown; the pale ones stop | built; footage (one sample): the red beams came 17 s after 25 %, when the moonbeam cooldown ended ("Footage") |
| Count Geonor: wolf form (Phase 1B) | "After being reduced to 75% life, Count Geonor will periodically plunge his sword Agnar … then shapeshift into the form of a wolf" | not built | not built | gap: MonsterShapeShift through the Transform action (factory `0x1414e9b20`) is not decoded; footage: planted at 75 % and at 78 %, held 28–30 s ("Footage") |
| The Crowbell: the bell (CrowBellBoss_) | "At about half health, the Crowbell will rip out a bell" (The_Crowbell) | 50 % (ours) | 45 % in his arenas (recorded, 28 Dec, 1.0.1), 50 % for a map copy | built |
| Jamanra, the Risen King: sandstorm (PerennialKingHumanBoss) | "Once Jamanra reaches 30% life, he will conjure a screen-wide sandstorm" | 25 % (a guide's) | 30 % | built |
| Jamanra, the Abomination: phase 2 (PerennialKing) | "At 66% life, he severs the Dreadnought, teleporting the player to a new arena and enters phase 2" | 50 % (a guide's) | 66 %; the 25 % after it unconfirmed | built |
| Doryani, Royal Thaumaturge → Doryani's Triumph | "At 50% life, he enters Phase 2 … restoring to full life" | 50 % (a guide's) | 50 % | built, now web-confirmed: one mech, a unique boss; Doryani takes no damage and does nothing from then on, and a player's death starts the fight with him again. That he is hidden at once (`bb_visible`, `bb_collidable` 0) is inferred, and no clip of the change is played: not seen in the client |
| Rathbreaker: the pack | "Once Rathbreaker gets to ~60% life, Hyena Demons will continuously run into the arena" | 60 % (a guide's) | 60 % | built, now web-confirmed |
| Scourge of the Skies / Chetza: Plagueling (MutantBird2*) | "At around 75% life … summons a Plagueling" | 75 % | 75 %; the 80 % blood spit unconfirmed | built, web-confirmed |
| The Prisoner (PrisonerBoss) | "After reaching 50% life, he will become invulnerable … again at 25% and 10% life, and must be quickly hit by a ballista" | 50 %, 20 % (guides) | 50 %, 25 %, 10 % (a third ballista phase added) | built, with the ballistas (poe2-act1-bosses.md, "The Prisoner's ballistas") |
| Benedictus: Pillar Wall Smash (TwilightOrderOverlord) | "when reduced to 50% health, slams two massive pillars … making the arena smaller" | 60 % (a guide's) | 50 %; the 75 / 65 / 40 % around it unconfirmed | built |
| Tavakai → the Fallen → the Consumed (KaruiCaptainBoss) | "After reaching 50% life … Tavakai, the Fallen"; "After reaching 20% life, Tavakai will become invulnerable … transform into Tavakai, the Consumed" | 50 %, 15 % (guides) | 50 %, 20 % | built: three monsters, one at a time (`Poe2BossesLate.NextForms`); the Fallen rises where the Chieftain stood, not in the second arena; a player's death puts both later forms back as at the arrival. The map copies (Tavakai in the Jade Isles, the King in the Mists in the Crux of Nothingness, Doryani in the Stone Citadel) change at the campaign's shares of life (inferred) |
| The Arbiter of Ash: sword (DemonClawBoss) | "At <50% health, The Arbiter will briefly become immune … changing his hand sceptre into a sword" | 55 % (a guide's) | 50 % | built |
| Lumerius (LumeriusBoss) | "When the first health bar empties, Lumerius restores his life and rises into the air" (web:theclick.gg/path-of-exile-2-lumerius) | the fallback, one life | at the end of the first life, then full life | built (build 27491293); not seen in the client |
| Thrax (CyclopsBoss_) | "His weapon becomes engulfed in flames later in the encounter" (web:keengamer.com, the Act 5 walkthrough) | the fallback | 50 % (ours) | built; no number found |
| Nero, Ursea (TwilightOrderHighPriestBoss, MidwifeBoss) | no page with a number found | the fallback | 50 % (ours); the stages are the client's | built; unconfirmed |
| Ketzuli | "When <25?% of life remaining, it can use Dash Combo repeatedly" (the page itself is unsure) | intermissions 66 / 33 % (a guide's) | unchanged | unconfirmed |
| The Aberration | "At about 1/2 health, the Aberration will cover the arena with a large spider web" | no phase | unchanged | gap |
| Beira (phase two 80 %), the Devourer (tail 75 %), Draven / Asinia (spirits 90 %), the King in the Mists (treant 25 %), the Bloated Miller (enrage 50 %), Executioner (two-handed 50 %) | the pages say only "after it takes enough damage", "once damaged enough", "at low life", or nothing | as before | unchanged | unconfirmed (a guide's or ours) |
| Zalmarath, Viper Napuatzi, Rudja, Oswin | "after taking some damage", "after losing some life", "as her life gets lower", "when … life gets low enough" | as before | unchanged | unconfirmed |
| Siren, Yama, Great White One, Blind Beast, Krutog, Captain Hartlin, interlude and trial bosses | the pages are stubs or list abilities without thresholds | the guides' (poe-vault) | unchanged | unconfirmed |

## What the server does at a threshold (2026-12-27)

- **Real change.** Something of its own happens as the phase begins: a clip or an action, a time without damage, a kneel, adds, a new form. A hit stops at the
  threshold. A change with a clip of its own (an enter effect or a basic action) waits until the action in progress is over, because the client plays it no
  sooner (or drops it); he stays held at the threshold until then, and his next action comes when the clip has ended. A change without a
  clip cuts the action in progress (not a leap, a teleport or a charge) and the hits still to come of it are dropped. A phase may say so itself
  (`BossPhasePoe2.RealChange`) where a page names the change and the server plays nothing of it yet. Which thresholds are real changes is our reading, one by one,
  after the 0.2.0 notes ("a boss that must do something at a life threshold becomes immune until it has done it").
- **Step.** The phase only adds or takes away moves. It holds nobody; he finishes what he does. `Game_POE2_BOSS_PHASE_FLOW=0` holds at every threshold until his
  action is over, as before. His next action follows at once
  (`Game_POE2_PHASE_NO_TURN=0`: only at his next turn, 0.13 to 0.38 s later; officially 0.00 to 0.03 s).
- **Attack step.** In the campaign a guide (poe-vault, read 2026-12-26) names the share of life at which an attack is added. `BossAttackStepsPoe2` has the list; the
  shares are the guide's, which move a name means is ours, and names that fit no single move are left out and listed there. `Game_POE2_BOSS_ATTACK_STEPS=0`: all
  moves from the start.
- **Death of a partner** (`BossPhasePoe2.PartnerDies`): Iktab and Ekbab, and the two Sentinels of the Sekhemas, change when the other one dies and at no share of
  their own life. The surviving Sentinel plays the client's enrage skill and is whole again 10 s later (maxroll). The statues' fire and ice are open.
- **Map copies** of a campaign boss with an own script (`InstanceSessionPoe2.LikeCampaign`) go through his phases with their own moves and damage. Inferred from the
  same skills, stances and clips: no page describes their fights. The attack steps stay the campaign's.
- **The Elemental Cocoon** of the Beast's second form (`BeastCocoon.cs`): the shapes, the clip and the eleven lines of the burst are the client's; "about halfway"
  and the order of the rings are guides'; 50 %, 2.5 s from ring to ring and the even spread of the lines are ours.
- **The Crowbell** runs through his three arenas at 85 % and 45 % as recorded on the official server ([his table](poe2-act1-bosses.md)); a map copy, which has no
  such arena, rages from 85 % and takes the bell at 50 %. **The Blind Beast** plays his enrage at 50 %; his haste is open (no page says how much).
- **Balbala** hides from 90 % on (`BalbalaHides.cs`): she fades, stands at the edge (state hiding fades her by the player's distance) and slams as the player is within 14 cells or after 25 s (both ours). The poison gas is open.
- **Kabala** dives as she reaches 70 % (submerge_01, emerge_01; two seconds under the sand are ours). The bone walls are open.

## Moves and chains the pages give

| Boss | Web | Engine now | Status |
|---|---|---|---|
| The Bloated Miller | "Charge: Charges a short distance before swiping" | his three ShieldCharges (Near / MediumNear / Far) are body moves (below); their skills deal no damage (`base_deal_no_damage`), and a melee of his follows when it reaches (`FollowUp = AnyMelee`) | built |
| Count Geonor | Impaling Charge: "If he misses, he will follow up with a Frost Cleave" | TCBaronBossHumanImpale chains MASBaronBossBackwardsChargeCleave (his melee `Cleave`, 30 % cold) when none of its hits reached the player (`FollowUpOnMiss`) | built (the charge's run: TableCharge, not decoded) |
| Beira | Icicle Cleave: "Sweeps horizontally and sends many cold projectiles in a fan pattern" | HagBossIceShard's volley as before, plus GAHagBossIcicleCleave (GeometryAttack row 1522: a swept arc of 194°, radius 15, BaseMultiplier −5000) started on the client (S→C 0x1f9) at the cleave's first contact and hit in its row's shape. Until now the skill was unused | built (the link is the web's: no client file names it) |
| Beira | Creeping Frost "Be still!": "Small icicles will spawn from the ground around her, which will later creep forward in a line after a delay" | the client's .ot binds "Be still!" to EGCarrionCroneCorpseDetonate (HagBossDetonateDead): kept (client wins over the page's name); the three 9-cell circles now rise round her, not the player | built, ours (count 3, spread 14 cells); the creeping line: gap |
| Beira | Frost Nova "Swell!": "launches a Frost Nova that expands slowly" | the frost-wave daemons as before | no number on the page: the speed and travel stay unconfirmed |
| Ekbab, Ancient Steed | Stampede: "Charges forward while dealing damage to enemies in its path" | MastodonCharge (ShieldCharge, +100 cells past the target, MovementSpeed × 1.75) is a body move; the hit when it runs into the player is GAMastodonChargeShape's (BaseMultiplier 4000: × 1.4) | built |
| The Crowbell | (phase 3) "Bell Slam", "Double Sweep" | CrowbellBellCharge (ShieldCharge, +30 cells, × 1.45) is a body move; its hit is CrowbellBellChargeTriggerGA's (× 1.4) | built |
| The King in the Mists | "Teleport: Teleports to a different location" | the destination stays ours (the player's distance + `teleport_additional_distance_between_self_and_target` 15, away from the player) | unconfirmed: no page gives a rule |
| Count Geonor | transform dialogue pair | `transform_dialogue_option` drawn 1 or 2 at aggro | unconfirmed: no page says how the server picks it; both recordings show the same four lines, and none on a retry ("Footage") |
| Geonor, the Putrid Wolf | Fog circle (Phase 2B): periodic, untargetable, six Fog Dashes, one stanza of the poem each, Court Werewolves and Tendril Prowlers from the fog | `FogCircle` in BossesAct1.cs | built 2026-12-27; open: the poem's voice, the ring of cold fog and its damage, dashes from other sides of the circle; footage: 28–40 s each, starts 82–86 s apart whatever his life ("Footage") |

## ShieldCharge (decoded 2026-12-05)

ShieldCharge is ActionTypes ShieldCharge (registered at `0x141477c1a`, factory `0x14147adb0`, vtable `0x143230c68`).

- The factory keeps `skill_behaviour_variation` (stat `0x1733`) at `+0x490` (`0x14147af49`). The start (`+0x1a0`,
  `0x141c7b370`) asks the speed first (`0x141c7d270` → `0x141a7ee30`); a speed of 0 ends the action at once (vtable
  `+0x7b0`). With variation 0, which every boss charge has (none carries the stat), it plays its clip and sets its end
  (`0x141c7bc20`) at once: the run starts with the action, no wind-up. (A variation other than 0 plays its clip
  first, at 1 / the action's speed factor, and sets the end later; no boss uses one.)
- End (`0x141c7bc20`): the target cell; with `shield_charge_extra_distance` (stat `0x1c6`) not 0, moved on along the
  line from the boss by that many cells (the vector × max(0, (extra + d) / d), `0x14016cb70`). The Miller's Near /
  MediumNear / Far: 0 / 25 / 50 past the player; Ekbab's 100; the Crowbell's 30.
- Speed (`0x141a7ee30`, kept at `+0x48c`): the Pathfinding base speed (`+0x550`; MonsterVarieties MovementSpeed for a
  monster) × (1 + `movement_velocity_+permyriad` / 10000) × (1 + max(`virtual_action_speed_+%`, −100) / 100, when not 0)
  ÷ the action's speed factor (vtable `+0x6f0`), cut to `movement_velocity_cap` when above 0. The constants are the
  client's (10000 at `0x1436246cc`, 100 at `0x143623754`, 1 at `0x143622e68`). Its return value is the clip's rate: the
  per-act-file constants of `0x141c7e1f0` (Dex / Str / Int / StrDex.act: 525.8, 819.7, 447, 603.2 units with 0.53) are
  the player classes' clip speeds, not a monster's.
- The stats come from the action's stats, the record's over the owner's (`0x141980e30`), so a boss charge's record now
  carries `movement_velocity_+permyriad` = its `base_movement_velocity_+%` × 100 (the final virtual stat, as the server
  sends a magic monster's walk) and `shield_charge_extra_distance` (`BossBodyMovesPoe2.RecordStats`); the Miller's
  charges: 6900, so 16 × 1.69 = 27 cells/s.
- Collision (`0x141c7cce0`): when the object it runs into is its target object (`+0x148`), with
  `shield_charge_continue_past_target` (stat `0x267`; every boss charge has the flag) it hits it (`0x141c7d840`, then the
  contact handler `+0x818`) and runs on; without the flag it stops there.
- The server (`Game_POE2_BOSS_BODY_MOVES`, on): the estimate glides from the boss's cell to the end at that speed from
  the action's start (no walk message), cut where the walk map refuses a cell (a straight Bresenham walk: the client's
  mover past `0x141c81610` is not decoded further); the boss is busy until it arrives; the hit is at the moment its course
  passes the player (within its reach), else at its end, on the course; a charge whose skill deals no damage and has no
  triggered hit in its script hits nothing.

Not decoded: TableCharge (`0x141477be7`, factory `0x14147acb0`: the Miller's enraged charge, Geonor's Impaling Charge,
Rathbreaker's, Ignagduk's broom, Esh's spider dash) and MinotaurBurrow (`0x1414781d3`: the Devourer's burrow spam).

The clips' MoveEvents are decoded (PORTING-POE2.md, "A clip that moves its actor") but not followed for the bosses yet: `animation_clips.py`'s AnimationController JSON carries
`{"type": "MoveEventType", "time", "end_time", "position": [x, y, z] (units, model space: move_fwd −y, move_bwd +y,
move_left +x), "data": "<a> <b> <c> <Collision: Everything | Terrain> <d> <e> <Direction: NoOverride | Away>"}`
(the King's move_fwd / bwd / left / right: 206–208 units over 0.37 s; Candlemass's leap_slam_01 has no position and
`data "1 0 0 Everything 0 10 Away"`).

## Footage: Count Geonor (read 2026-12-09)

A recording of a fight shows what GGG's server did, with the boss's life bar and the chat on screen (the chat prints
every voice line with its speaker). `python scripts/re/poe2/web/video_bossbar.py` turns the life bar into a time
series and `video_chat.py` finds when each chat line appears (both need ffmpeg and say how to place their rectangle);
single frames for the eye come from ffmpeg. The videos are fetched by hand with yt-dlp into `data/web/youtube/`
(gitignored). A value taken from one says `web:youtube/<id>`.

Both recordings are of December 2024 (the launch patch), not of this client's build, so the engine was not changed
from them: where the client's data gives the same number the footage confirms how the server used it, and where only
the footage has a number it is a lead. Times are seconds into the downloaded file, life is the bar's fill (± 1 %).

| Recording | What it holds |
|---|---|
| A: web:youtube/jefJa9gL8Lo (5:22) | a first kill in one go |
| B: web:youtube/BStl15hi8jY, chapter "Count Geonor" (9:48) | a first attempt lost to the wolf, then a retry and the kill |
| web:youtube/9ANq1Gzjh1Q (chapter), web:youtube/77Cza6cC2Mo | downloaded, not read: the bar reader's output on them is too broken to use (not looked into) |

| What | Footage | Client data | Against the pages and the engine |
|---|---|---|---|
| The transform, first fight | A: "Oriana! Open the cage. Release the beast! Give me what you promised!" at 83.75 s with the bar at 50.0 %; the Countess answers at 90.75 ("I think not. I expected so much more from you. Since you are too weak to do the job, I'll find someone who can. Goodbye, 'husband'."); "You manipulative whore! How dare you abandon me!" 103.25; "After! All! I've! Given! You!" 107.75; the bar stands at 24.2 % from 109, is empty at 112, and the wolf's full bar is up at 116. He attacks and takes damage through the 24 s of dialogue. B: the same four lines, "Oriana!" at about 149 s with the bar at 37 % (the bar was not readable from 130 to 144 s, 54 % before), 12.6 % left when the wolf came | EASBaronBossHumanTransformToCorruptWolf 4000 ms; `seen_phase_change`, `big_wolf_time` | the wiki's 50 % holds and the older 33 % is what a first kill looks like. The engine transforms at 50 % at once: on a first fight the footage has the dialogue first |
| The transform, retry | B (after dying to the wolf): no dialogue; the bar passes 50 % at 370.5 s, stands at 48.3 % from 371.4 to 376.2, is empty, and the wolf's full bar is up at 380.4 | the 4000 ms clip | the engine's order (the action at the threshold) is the retry's. Its retry has no dialogue either: `seen_phase_change` is a checkpoint state, which a reset keeps, and only `big_wolf_time` 3 is set then |
| Agnar planted (the wolf form of phase 1) | planted at 51.5 s with 74.8 % (A) and at 91.5 s with 78.2 % (B); "Agnar, to me!" when he takes it back, at 81.0 s and 119.5 s: 29.5 s and 28 s | CGEBaronBossHumanExpandingSwordZone 30000 ms; EASBaronBossHumanShapeshiftToWolf cooldown 40 s | the wiki's 75 % is not exact (B is above it); poe-vault's guide says 90 %. "Agnar, to me!" is not in the wiki's cues |
| The fog circle | the bar stands still at 76.1 % (140–174 s) and 48.5 → 46.8 % (216–258 s) in A; at 73.8 % (216–242 s), 90.5 % (396–424 s) and 27.7 % (478–508 s) in B. Two fogs of one fight start 82–86 s apart (A: 138 and 224 s by the poem's first line; B: 396 and 478 s by the bar); the first one 16–26 s after the wolf's bar appears. In it (A, frames): the wolf is gone, fog closes to a ring around a clear circle, Tendril Prowlers and Court Werewolves come, he leaps back in at 173 s and the fog is gone at 175 | EASBaronBossHowlFogFade cooldown 80000 ms; EASBaronBossHowlJumpIn | no life threshold seen (his life differs every time): the cooldown fits alone. The wiki's "periodic", with the number |
| The poem in the fog | eight lines about 4 s apart, a different poem each fog. A, first: "Your pulse quickens…" 138.25, "The Eternal impure…" 141.25, "With bloodlust empowered…" 145.25, "Our Ezomyr endured…" 149.25, "But soon all were devoured…" 157.25, "In unending war…" 161.25, "Death waited at the door…" 165.25, "Then hour by hour… Men fell as summer soured." A, second: "You are hunted…" 224, "Fang, tooth and claw…" 227, "Tortured under the moon…" 231, "The pack suffered but endured…" 235, "And howled now in tune…" 239, "No tales were told…" 243, "None new, none old…" 247, "And their endless hunger… Grew ever stronger." 251. B has a third ("As night falls…", "Winter's chill…", "Sought the unworthy…", "Through an endless night…", "They wither and tarry…") | — | the wiki: six Fog Dashes with one stanza each; the dashes were not counted |
| Moonbeam | "Requiem on high." at 121.25 and 274.5 s (A), the pale beams 1–2 s after it; still pale with the bar at 38.9 % | EASBaronCorruptWolfMoonbeams cooldown 25000 ms | the wiki's cue |
| Blood Moonbeam | A, one sample: the bar passes 25 % at about 287 s; the red beams first fall at about 304 s (4 % left), 28 s after the last pale ones, with no line in the chat | EASBaronCorruptWolfMoonbeamsRed cooldown 25000 ms | the engine opens the phase with the red beams at 25 %; here they waited for the moonbeam cooldown. 25 % against poe-vault's 30 % is not decided by this |
| Other lines (A) | "No noose this time. I'll remove your head myself!" 20.25 s, 7 s before his bar appears; "Argh! That... Will not go unpunished!" 42.5 s; "Argh! You will pay for that." 81.75 s, right after "Agnar, to me!"; the wolf's "I smell your blood… And I am ravenous." at 90 %, 69 % and 50 %, "I will take out your heart… And savor each bite." at 43 % and below | — | the two "Argh!" lines are not in the wiki's cues; what sets them off is not seen |

## Regular monsters

- Rare and magic monster modifiers are client data (`scripts/re/poe2/monster_mods.py` → `data/poe2/monster-mods.json`
  from Mods.datc64, waves 49 / 98). Cross-check against poe2wiki's Monster_modifier page (72 rows): the numbers agree
  where both have them (gain 40 % as extra fire / cold / lightning / chaos, 25 % of life as energy shield, 250 % stun
  threshold, 300 % critical chance, 200 % accuracy, 100 % area, 50 % taken from pack minions, recovery prevented above
  50 %). The page's "Increased Life" (50 % increased maximum Life) is not among the client's 74 monster-domain affixes:
  probably a rare's innate (MonsterRareN), not an affix; the client data stands.
- Flee and kite behaviour of ranged monsters: no fetched page describes it (it is AI: `.ais`). Still open.

## Still open (server-only, no source found)

- The phase thresholds marked unconfirmed above.
- The King in the Mists' teleport destination; Geonor's transform dialogue choice and what holds the first fight's
  dialogue back below 50 % ("Footage"); Beira's frost-wave speed and travel;
  the creeping of Beira's "Be still!" icicles; the Putrid Wolf's leap-slash radius.
- Unused boss skills no page or clip links: GSCarrionCroneIceNova (GeometrySpell row 1621, radius 25, expanding over
  350 ms: probably the Frost Nova's damage shape, but neither page nor client says so), HagBossSummonWolves,
  EGCarrionCroneMinionKill.
- TableCharge, MinotaurBurrow, MoveEvents (above); Geonor's wolf form and fog circle.
