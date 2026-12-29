# PoE2: where a hit's time goes (Steam build 26744644)

How long a player action takes from the client's message to the server's answer, to the server's hits and to what the
client draws, measured on the recorded live session of 2026-12-01 afternoon, and what the server did to make it
shorter. The numbers come from `scripts/re/poe2/hit_latency.py` (and `hit_timing_report.py`) on:

- `logs/gateway-session-1201-afternoon.log`: the Gateway with `Game_POE2_TRACE=1` (every C→S chunk, every `0x1c8` and
  `0x1cd` written, ms clock);
- `logs/combat-client-20261201b.log`: `scripts/re/frida/poe2-hit-timing.js` in the client (when the client applied each
  `0x1c8` and `0x1cd`, its action starts, animation events, hits);
- `logs/combat-20261201-141935/`: the combat recorder (`Game_POE2_MEASURE_DIR`): each release, impact and hit with the
  session time it was due and the host clock it ran at.

Run:

```bash
python scripts/re/poe2/hit_latency.py --gateway-log logs/gateway-session-1201-afternoon.log \
    --client-log logs/combat-client-20261201b.log --recorder logs/combat-20261201-141935
```

The session was the Witch casting Spark (462 cast attempts, 1,788 player inputs) in Clearfell and the Grelwood, the
server at `508abbd` (before the action queue, the projectile geometry and the cast-time records: §5).

## 1. The client plays the server's messages by frames

On localhost the client runs in lockstep: it plays the world only by the frames the server ends (PORTING-POE2.md, wave
11). How it does that, read from the client:

| What | Where |
|---|---|
| S→C `0x2f5` (wire `0x2f8`, class `0x143522758`, u8): the frame length. The intake calls the world's vtable `+0x178` = `0x140b2afc0` at once when the message is read: `mov [rcx+0x124], edx` | intake `0x1421439a0` (`0x142143a4a`) |
| S→C `0x2f4` (wire `0x2f7`, class `0x14351ca00`, no body): a frame end. In lockstep (world `+0x669`, the network mode, and `+0x892`) the intake puts a separator after the world messages read so far (vector world `+0x6d8`) and queues a frame with the world's `+0x124` of that moment (`0x14181a300`: deque `+0x6b0`, count `+0x6d0`) | `0x142143a61`–`0x142143ac0` |
| Each client update (`0x14213fac0`, lockstep branch from `0x14213fb1a`) adds its time × the catch-up speed `+0x69c` to the accumulator `+0x698`; the speed is 1.01 one frame behind, 1.5 from 2, 2 from 30, 5 from 60 (`0x14213fbf2`–`0x14213fc43`), back to 1 once the queue empties | `0x14213fb55`–`0x14213fc5a`, `0x14213fde4` |
| It runs every queued frame the accumulator covers, each by its own length: world vtable `+0x3c0` (thunk `0x14213e320`) → `0x14213fec0`, which pops the frame (`0x142140091`), applies the frame's messages up to the separator (`0x1421400b4`, the world handler `0x142143b00`), then advances the objects by the frame's length | `0x14213fc70`–`0x14213fcf6` |
| After that the accumulator is capped at the next queued frame's length, or at `+0x124` when none is queued | `0x14213fd78`–`0x14213fdcf` |

So:

- a message waits on the client for its frame's end, and is applied at the frame's **start** (in world time), then the
  frame advances; an action read in a frame has already played that frame's length when it is first drawn;
- a client that has run out of frames keeps one frame length banked (the cap) and runs the next frame as soon as it
  arrives;
- every frame keeps the length that was current when its end was read, so frames can have any length from 1 to 255 ms.

The Gateway ended a frame every 33 ms (a `PeriodicTimer`, 1 ms system timer: the trace shows the beat's messages
31–34 ms apart), after the session's `Tick` for that beat.

What has to come after something of the client's own (a clip's end, a projectile's release, a creation) goes into a frame
that begins at or after it, never "a little later": `InstanceSessionPoe2.ClientFrames.cs` (`FrameBegins`,
`ScheduleBehind`, `ScheduleBehindThis`). With `Game_POE2_PRECISE_FRAMES=0` the last tick's time counts in its place.

A client that hangs stops sending altogether, its latency ticks (C>S 0x21) too, which come at most 1.5 s apart otherwise. After 5 s without a byte
the Gateway writes one line, "CLIENT HANGS?", with the last messages it sent before (`Poe2ClientSilence.cs`); it does nothing else.

## 2. Measured: where the time went (before)

**Server → client** (Gateway write to the client applying it; `hit_latency.py` §1):

| Message | Sent | n | median | p10 | p90 | max |
|---|---|---|---|---|---|---|
| player `0x1c8` | answer to the use (mid-frame) | 327 | **24 ms** | 9 | 38 | 60 |
| player `0x1c8` | on the beat (a held repeat, a waiting use) | 279 | 7 ms | 3 | 13 | 41 |
| monster `0x1c8` | on the beat | 850 | 7 ms | 4 | 13 | 54 |
| player `0x1cd` (hits) | on the beat | 828 | 7 ms | 4 | 13 | 37 |
| monster `0x1cd` | on the beat | 383 | 7 ms | 4 | 14 | 31 |

The 7 ms of a message sent just before a frame end is the client's own wait for its next update; an answer sent
mid-frame waited for the next beat first: for the 181 player answers whose next beat is in the trace, that wait was a
median **17 ms** (p10 4, p90 29, max 34), all of the difference.

**The server's timed work** (the recorder's due session time against its host clock; `hit_latency.py` §3). The session
worked a cast's release, its projectiles' hits and the damage over time in `Tick`, so each ran at the first beat after
its time:

| Work | n | median late | p10 | p90 | max |
|---|---|---|---|---|---|
| Spark release | 272 + 117 | 17.3 / 15.8 ms | 3.8 / 2.5 | 30.2 / 29.6 | 40.8 / 31.7 |
| spell impact | 612 + 230 | 16.9 / 16.8 ms | 3.8 / 3.3 | 29.7 / 31.0 | 33.0 / 61.1 |
| hit on a monster | 703 + 265 | 15.7 / 15.0 ms | 1.1 / 0.1 | 29.6 / 30.1 | 33.0 / 61.1 |
| damage over time tick | 541 | 16.0 ms | 3.1 | 29.2 | 32.8 |
| monster action (decided on the beat) | 166 + 37 | 0.1 ms | 0.1 / 0.0 | 2.2 / 0.4 | 18.8 / 11.6 |

(G1_4 / G1_2 encounters.) The 61 ms are beats that ran late (the Gateway busy).

**Server processing of the use itself** is not a cost: 325 of the 416 `0x1a5` were answered in the millisecond they were
read. 78 got their first `0x1c8` later (median 284 ms): 68 of them are a hold's continuations (no press flag `0x0400`),
which the server answers with the hold's next cast at the end of the one in progress. 13 got none before the next use.

**What the player saw.** Put together, for a use sent at phase `p` of the beat (0–33 ms after the last frame end):

- the cast became visible `33 − p` + 7 ms after the use was read (24 ms median), already `33 ms` into its clip (it is
  applied at its frame's start and the frame is played at once): the first 33 ms of every cast were never drawn;
- its contact (the clip's release) was drawn with the beat whose frame holds it, `p` ms earlier than the server's
  release time;
- the server's release and hits ran at the first beat after their time (`L`, 0–33 ms) and were drawn with that beat.

So the damage of a hit was drawn with the visible contact or one beat (33 ms) after it, depending on the two phases
(about half of the hits for a uniform phase), and every hit was drawn on the 33 ms beat, whatever its own time.
Both are server-side.

## 3. What the server does now

Both are behind `Game_POE2_PRECISE_FRAMES` (on; `0` brings back the fixed 33 ms beat and everything with it).

- **Whole frames, numbered** (`Game_POE2_WHOLE_FRAMES`, off; `Game_POE2_FRAME_COUNT`, on). Recorded on the official server (28 Dec 2026, 1.0.1): in 194,971 frames
  no `0x2f5`, one `0x2f4` every 33.00 ms, its number one higher each time (a fresh area's first is 11 to 24, a return goes on). An answer to a client message goes out at once and is
  played with the frame under way. *Seen in the client* (29 Dec, one start): without the `0x2f5` at the entry its world stood still in
  three entries of three, fog and nothing else, though the frame ends came. The official server's first frame end comes before "enter area", ours 0.1 s after it. The length is told again; whole
  frames have not been in the client since and stay off. The two points below hold without them.
- **Frames as long as they last** (`Poe2FrameClock`, Core). Each frame end carries the whole milliseconds since the last
  (a `0x2f5` before the `0x2f4` when that differs from the client's `+0x124`); the lengths add up to the real time, so
  the client's world keeps the server's clock. After a frame shorter than the beat a `0x2f5` 33 goes back, so a client
  waiting for frames banks a whole beat again (the cap) and runs the next one on arrival.
- **Answers in a frame of their own, at once** (`Poe2FrameClock.Flush`, the Gateway's read loop). When a client
  message has answers, the frame in progress ends 1 ms short of now, the answers follow, then a 1 ms frame end: the
  client reads them on arrival and applies them 1 ms before the server's time, instead of at the next beat and at the
  last frame end. The beat's own tick still runs every 33 ms.
- **The player's timed work at its time** (`InstanceSessionPoe2.PlayerDueAt` / `DueTick`, `Game_POE2_PLAYER_DUE`, on).
  The frame loop wakes at the next beat or at the player's next due work, whichever is first, runs that work alone
  and sends it framed as above. The player's work: what a use and the player's ticks schedule (their scheduled
  entries are marked, and what those schedule in turn), the pending melee, bolt, skill and area hits, attack projectiles
  not released yet, the held skill's next action at the end of the last one, and a waiting use at each moment the
  client's queue rule (`0x141e4e340`, InstanceSessionPoe2.ActionQueue.cs) can change its answer. The monsters' work
  stays on the beat: their queued hits and deferred damage are timed against the beat's frames
  (InstanceSessionPoe2.AnimationClock.cs, `QueuedHitLeadSeconds`; .Monsters.cs, `DeferredDamageLeadSeconds`).
- The Gateway now writes a frame's messages and its end in one write (`SendBatch`), built under the send gate so the
  frame lengths are worked out in wire order.

## 4. After (replayed on the same session)

- **The player's `0x1c8` answers**: each answer's logged transit less its own wait for the beat (`hit_latency.py` §2):
  median **25 → 7 ms** (mean 24.8 → 8.3, p90 38 → 13); what is left is the client's update wait.
- **The cast's start**: drawn at its first millisecond rather than 33 ms in.
- **The player's timed work**: run at its time (the 1 ms timer: `timeBeginPeriod(1)` at the Gateway's start) instead of
  a median 15–17 ms (up to 33) late, and read by the client on arrival; a release and its hits are in the frame that
  ends at their time, so the damage is drawn with the client's own contact.
- Not measured live yet (the client was not run for this change): the logs above are the "before"; a new
  `poe2-hit-timing.js` session with `Game_POE2_TRACE=1` and the recorder gives the "after" with the same script.

## 5. Targets: did the server hit what the client clicked

Spark casts at a monster (`cast_attempt` with a target; `hit_latency.py` §4), on the session's build:

| Encounter | hit the clicked monster | hit others only | hit nothing | cut before the release |
|---|---|---|---|---|
| G1_4 | 137 | 57 | 4 | 24 |
| G1_2 | 61 | 17 | 2 | 3 |

On that build the server flew its own fan from its own estimate of the player and the monsters. Since then:

- the server takes the client's own cell of the targeted monster from the `0x1a5` (`1425a0b`,
  `Game_POE2_MONSTER_ANCHOR`; offline the aim went from a median 5.4 cells off to 0);
- Spark's sparks fly the client's wandering paths (`6bf268d`) and every player projectile starts, fans, steps and
  touches as the client's do (`08bec55`, `Game_POE2_PROJECTILE_GEOMETRY`);
- the melee walk-up and reach are the client's range test `0x141dd8ed0` → `0x141dd92e0` (`c370131`,
  `Game_POE2_PLAYER_CLIENT_REACH`);
- a use during an action waits or cuts as the client's queue `0x141e4e340` says (`6bf6131`, `Game_POE2_ACTION_QUEUE`),
  and now starts at the exact moment the queue would promote it (`DueTick`), not at the next beat.

What the frames add to the targeting: the player's walk (`0x64` echo) and a cast now start on the client at the server's
time instead of up to 33 ms earlier (§2), so the server's estimate of the player's cell at a release no longer lags the
client's by that much walking (37 cells/s: up to 1.2 cells). The audit must be run again on a session of the current
build; "hit others only" is expected for Spark (its sparks wander) and is not by itself a miss.

## 6. What is left

- A live session to measure the "after" (§4) and to watch the monsters' frames: a beat frame after an answer or due
  work is shorter than 33 ms, so a monster action started on that beat is applied later in world time than before by
  up to a beat; the queued hits are held for the client's contact and are not affected, the deferred damage
  (`DeferredDamageLeadSeconds`) may show up to a beat earlier or later than the strike in such frames.
- What a monster's projectile meets is still found on the beat (its hits are timed against the beat's frames).
- C→S `0x1b`'s lag frames (PoE1's world `+0xb98`; PoE2's `+0x6ac` holds the most frames behind,
  `0x14213fbec`) were not seen in the traces: the client's own view of its backlog is not logged.

## 7. Arrows in flight

The client flies each projectile itself, at its Projectiles row's `ProjectileSpeed` times 0.092 cells a second (measured on
recordings of monsters' projectiles; no player's arrow has been recorded yet). The server stepped attack projectiles only on
the 33 ms beat, and a beat's messages are read at the start of the beat's frame: a death could show up to 33 ms before the
drawn arrow was there. `PlayerDueAt` now also gives the moment an arrow next touches a monster, closed ground or its end
(`FlightDueAt`), so the strike runs and is shown then. `ArrowArrivalPoe2Tests` wakes a session as the Gateway does, at five
places of the beat: strikes came 2.7 to 32.4 ms after the touch before, 0 to 1.5 ms after it now (one step of the flight, half
a cell, is up to 1.7 ms).

What stands in an arrow's way (a rod, ice, a crystal, a tornado, a conduit, a tempest) is found the same way (`MeetsAnObject`, the same tests as
`ProjectilesTick`'s own; `ArrowMeetsObjectPoe2Tests`).

`Game_POE2_ARROWS_ON_BEATS` (on) takes that back for the player's arrows: they leave her hand at their time, start to fly on the next beat and meet things on beats. Recorded on the official
server (28 Dec, 1.0.1; 633 arrows): when the arrow's start is the frame end 6 to 9 ms before its first drawing, 509 hits come with exactly the first beat after the touch, 70 and 46 one beat to
either side (the drawing is looked at every 12 ms). So the hit message is up to a beat behind the drawn touch, by how the flight fits the beats; 11 ms (-7 to 26) over all flights. A single
distance shows only its own part of that.

Which beat the arrow starts with is decided by the lengths of the frames the client was sent, the action's own counted. An action sent at once (a key press, a held key) has a frame of its own (1 ms); a
press that waited for the last attack to end goes out with a beat, into the frame that beat ends, and the client plays the whole 33 ms with it. Seen in our client (29 Dec, 173 arrows), counted from the frame end at which these lengths reach the release (208.3 ms here): each is drawn 10 to 30 ms after it, but two at 38 and 39 ms. So one that waited comes a beat before the server's time. `PlayedAhead` takes that off the release (`An_arrow_leaves_as_long_after_the_frame_its_action_goes_into_pressed_or_waited`);
without it hits of such shots came up to 63 ms after the touch; with it 23 to 29 ms (9 shots in our client, 29 Dec). Where the lengths fall a millisecond or two short of the release (206 or 207 ms), the arrow comes a frame later:
that is no delay of its own. With the answers in the beat every action goes into the frame under way: her clip began
0 to 20 ms before the start went out (24 presses in our client, 29 Dec), and 37 contacts read from it had the arrow 0 to 18 ms after the drawn contact, but a pressed Fireball 40 to 63 and
a Boneshatter 28 to 41. So each contact of the player's actions gets its time in one place (`PlayerContacts`, `Game_POE2_CONTACTS_AHEAD`, on): from the start of the frame the action goes
into. An action that waited for its turn (held) has a start of its own in that frame, up to a beat before it goes out, and only the rest is taken off; the whole beat would bring it a beat
early (`Held_in_the_beat_the_next_action_comes_as_long_after_its_start_as_the_first`). Seen in our client with it (29 Dec, 61
contacts): median 8 and 15 ms after the drawn contact for the arrow (pressed, held), 13 and 16 for Fireball, 2 and 3 for Boneshatter; all between -8 and 23.
An aim told in the beat is taken back alike, so a shot turns as far as before
(24 turned Ball Lightnings, 21 within 0.2 degrees of the server's way and 3 at 32 cells within 1.6, less than the 1.8 a cell is there).

An arrow passing a target of size 4 at 4.98 cells hit on the server and flew on in the client (4 of 4, 29 Dec): the server started it a cell too far from her. The clip's contact lies as far out as the
class's `contact_position_scale` puts it (`Game_POE2_CONTACT_SCALE`, on; `An_arrow_starts_where_her_class_holds_the_bow`): a Ranger's arrow starts 6 cells ahead, not 7. And it meets things in the cells
the client steps it through, one a step along the longer axis, as the spells' projectiles already did (`Game_POE2_ARROW_CELLS`, on; `An_arrow_strikes_only_what_the_cells_of_its_way_touch`):
the rounded points of the straight way touched other cells in 7 of 100 lines that pass 4 to 6 cells beside such a target (reckoned), mostly as hits by an arrow that flies on. The start is seen in the client (29 Dec, 1.0.1): of 33 arrows 15 were caught in the
first cell they are drawn in, and it was the server's in all 15. All 17 that the server let pass a target flew on (59 cells and more), all 16 that it let hit ended -4 to 18 ms after its hit,
four of them 14 to 18 cells past the target. The cells of the way are not proven by that: the half-cell points would have given the same for all 33.
An action turned to a new aim turns less in the client than its windows give from the message to the contact: it begins later. Recorded on the official server (28 Dec, 1.0.1), 22 Lightning Arrows
without a target turned by more than 8 degrees: their drawn way fits a delay of 16 ms best (10 to 26 in 90 of 100 redrawn samples; the contact reckoned from the clip). In our client 6 of the 8 casts
that turned were 3 to 7 degrees behind the server (29 Dec, Ball Lightning), which fits about 11 ms. So the server turns 16 ms after it tells the aim (`Game_POE2_TURN_DELAY`, on;
`A_shot_begins_to_turn_as_late_as_the_clients`). Seen in our client with
the answers in the beat (29 Dec, 21 turned Ball Lightnings): with this delay 11 of 11 flew within 0.2 degrees of the server's way. The other reading, the client played in the server's
frames of 33 ms with an aim followed from the start of the frame it goes into, fits those 22 arrows as well (median error 1.9 degrees against 1.8), but in the same start the client
turned 2 to 7 degrees less than it says in 10 of 10: `Game_POE2_TURN_FRAMES` stays off (`In_frames_a_shot_turns_by_whole_frames`).

`Game_POE2_ANSWERS_IN_BEAT` (on) goes back to the beat for all of it: what the client sends waits for the next beat, is answered there in its order, before the
tick, and goes out with the tick's messages directly before the frame's end; the player's due work runs on the beat too. Recorded on the official server (28 Dec,
1.0.1): 9,810 echoes of a start, a turn or a stop and 1,974 actions, all directly before a frame's end, 30.1 frame ends a second and none in between. The client goes on walking for
one frame after a stop: her way there is the time between the two echoes plus 0.99 beats (54 walks), while in the lab, with a frame of 1 ms for each answer, it was
plus 0.01 (21 walks), and she stood a cell short of the server. An answer comes 17 ms later on average, 33 at most. The frame length the server sends on
entering an area stays, and an area change does not wait for a beat.

`Game_POE2_RELEASE_FRAMES` (off) also ends the client's frame at a release that sends nothing (`Poe2FrameClock.Mark`), so that
the client reaches its clip's contact, and makes the projectile, then and not with the beat's frame. That it is late without
this is inferred from the lab's event times, which lie on whole beats; it is off until the lab has compared both. The frame
carries no other message, and the time given to the client is the same, cut in two.
