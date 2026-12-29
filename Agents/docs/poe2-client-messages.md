# PoE2 client messages (C→S, instance connection)

This page lists every message the PoE2 Steam client (build 26744644) sends on the instance connection, as far as the
static catalogue and the live logs show them. Each row gives the name, the layout, the builder and how the Gateway
handles it. Wave 87 made the list (PORTING-POE2.md, "Wave 87"). The code side is `Poe2ClientMessages` and
`InstanceSessionPoe2.ClientMessages.cs`.

## Ids

The code numbers messages the way PoE2 0.5.5e did; the supported client, 1.0.1 (Steam build 27643583), has other ids on the wire
(`Poe2WireIds.Client`). The tables give both: their wire columns are 1.0.1's. The Gateway's log prints wire ids: "C→S 0x0381
not framed" is code `0x351`. Function and class addresses in the two catalogues, and the names `Cs349` and the like, are of build
26744644, where the ids from `0x2f1` up were 3 higher than the code's.

### The 1.0 boundaries

The shifts here are 1.0.1's. It inserted one message in 27491293's numbering, S→C wire `0x331` (two u8, constructor `0x1425699a0`,
reader `0x141821c20`), so every id from there on is one higher than on that build; wires `0x327`, `0x329`, `0x32c` and `0x330` changed
their layouts. Wire ids and addresses in the text below the shifts are 27491293's. The table was checked statically on Steam build 27491293: the client's builders (send helper `0x142506d30`), its instance
factory (`0x14255a816`, wire `0x12`–`0x3a0`) and its world factory (`0x142571c85`, wire `0x1c0`–`0x351`), each message's
fields paired in order with this page's. Ids were only inserted, none was removed. Seen live on 1.0: `0xa3` → `0xb0`, `0xa9` →
`0xb6`, and `0xbc`, `0x13d`, `0x14c`, `0x17a`, `0x23d`, `0x357` on entering.

| Code ids | Shift | Code ids | Shift | Code ids | Shift |
|---|---|---|---|---|---|
| `0x0d`–`0x54` | 5 | `0x1c9`–`0x1d7` | 19 | `0x24f`–`0x2ba` | 32 |
| `0x55`–`0x91` | 11 | `0x1d8`–`0x1fb` | 21 | `0x2bb`–`0x2f0` | 33 |
| `0x92`–`0xa1` | 12 | `0x1fc`–`0x1fe` | 24 | `0x2f1`–`0x30a` | 36 |
| `0xa3`–`0xe8` | 13 | `0x1ff` | 25 | `0x30b`–`0x30e` | 39 |
| `0xe9`–`0x112` | 14 | `0x200`–`0x237` | 27 | `0x30f`–`0x316` | 40 (`0x313`–`0x315` inferred) |
| `0x113`–`0x1c8` | 18 | `0x238`–`0x23d` | 28 | `0x317`–`0x34a` | 46 |
| | | `0x23e`–`0x247` | 29 | `0x351`–`0x357` | 48 |
| | | `0x248`–`0x24e` | 30 | `0x358`–`0x36b` | 49 |
| | | | | `0x36c` and up | 50 |

- `0x2bb` is wire `0x2dc` (case `0x1424ef325` stores its second u32 at player `+0x8f24`, `0x2dd` clears it, as `0x2bb` and `0x2bc`
  do in 0.5.5 with `+0x8c2c`; its body gained a u8). `0x2db` (`0x1424ef2be`) is a message 1.0 added.
- `0xa2` (wire `0xae` or `0xaf`) and `0x34b`–`0x350` name no message in 0.5.5.
- `0xe8` (TabLoaded, S→C) is wire `0xf5` (reader case `0x1424d11de`); `0xf6` is another message. It was sent as `0xf6`.
- The passive tree's apply loop on 1.0 (`0x140afc2b0`) sends wire `0x4b` / `0x4c` and `0x391` / `0x392`, the same two modes
  as `0x46` / `0x47` and `0x361` / `0x362` before.
- The old map read `0x391` (allocate, 7 bytes) as `0x362` (refund, 5 bytes), did not frame `0x38f`, `0x392` and `0x39f`, and
  sent the mystery box's prize as `0x25e`, which the client only sends.
- An id that is not known keeps the shift of the range below it. Pin it before using it.

## How the table was made

- **Builders.** `scripts/re/poe2/cs_sigs.py`, run with this build's addresses (send `0x14212f0f0`, raw writer
  `0x1421a8400`, htons import `0x142e9dfa0`), finds every caller of the send helper. For each one it gives the id the
  caller stores, the class vtable, and the writer's field sizes in write order (`2 1 4` = id, u8, u32;
  `c141d08330` is the wide-string writer).
  - A writer that branches shows each of its writes once, so its sizes are a lower bound. `0x62`, `0x178` and `0x355`
    are longer than their signature (see below).
  - Some ids are built outside the helper (`0x1c`, `0x1a9`, `0x1aa`, `0x63`). They were found by their immediates
    near a call of the send function.
- **Live.** Every `gateway*.log` in `logs/` (2026-11-29, `Game_POE2_TRACE=1`): each "C→S chunk" line was split with
  these lengths, and each "not framed" line counted. The "Live" column counts the messages found at the start of a
  read. For ids that follow a variable-length message in the same read, that is a lower bound.
- **Status.**
  - Handled: answered or acted on.
  - Recorded: kept as session state; nothing is due.
  - Ignored: framed and dropped on purpose.
  - Not handled: the Gateway knows no length for it. An id the split does not know stops it, and the rest of the
    client's read is dropped with it.

## The heartbeat's answer

Read from build 27491293; not seen live yet. C→S `0x1c` (wire `0x21`) is sent by `0x142508160` every 100 ms (500 ms when nothing else
was sent for 100 ms). The connection keeps the time of each one until it is answered (vector `+0x23b0`). While one is open, the age
of the oldest is written to `+0x23d0`, and the latency `+0x23e0` follows it up: without answers it grows for ever.

S→C `0x1d` (wire `0x22`, reader `0x14216fa80`, case `0x142509694`) answers one: u16 milliseconds the server had it (taken off the
way's time; that this is their meaning is inferred), u16 its place among the open ones (that one and all before it are closed), u32.
The u32 is 4 bytes of a **second Salsa20 stream**, its bits 9 places up. The key is the connection's 64 bytes, changed with a table of
the client's (`0x1425f4bd0`). The client decrypts the bytes and takes 0 for "nothing"; at any other than a message of the stream's own
it throws (`0x1425f4e80`), so a u32 of 0 would end the connection. No other S→C message of the main factory reads this stream.

- `Poe2LatencyAnswers` makes the answer, and the Gateway's read loop sends it at once, not with the tick. On by default;
  `Game_POE2_HEARTBEAT_ANSWER=0` turns it off. The table comes from the installation: `python scripts/re/poe2/side_stream.py` writes
  `data/poe2/side-stream.json`. Without the file nothing is answered, and the log says so.
- The client's own decoder, run in an emulator, took 100 answers in a row made this way, and threw at a u32 of 0.
- **Who reads the latency.** Outside the code that works it out: the overlay's averages (`0x1411d572a`), a graph's history
  (`0x1418ca8ec`) and a statistic of the answered ones (`0x142509738`). Nothing that moves bodies, starts actions or takes corrections
  reads it. Message wire `0xc0` adds half of the login handshake's round trip (`+0x23e4`), which is measured once.
- **SERVER** in the overlay is the game state's `+0x5d8` (`0x1411d5738`). Only its constructor was found to write it, with 0: no message
  that fills it is known, so it stays empty.

## What wave 87 found in the logs

| Wire id | Code id | Seen | Context | What it is |
|---|---|---|---|---|
| `0x1c` | `0x1c` | 173,833 | every 100 ms | The latency tick (wire `0x21` since 1.0): u8 and a changing u32. Answered with S→C `0x1d` (wire `0x22`), see [below](#the-heartbeats-answer). |
| `0x354` | `0x351` | 286 (262 dropped reads) | on entering, around the tutorial's `0x23d` | The checkpoint list request of CheckPointQuickTravelTutorial's start (`0x140f28e30`), route only; answered with S→C wire `0x355` (wave 86 follow-up). Unframed, it also dropped the `0x23d` sent in the same read. |
| `0x2e8` | `0x2e8` | 143 (156 dropped) | on entering | The option "sprint_continues_with_move_input" (string `0x1430b9990`), u8. Unframed, it also dropped the two `0x14c` after it. |
| `0x14c` | `0x14c` | 156 (92 dropped) | on entering | Join a chat channel: global (`00`) or trade (`01`), channel `0xffff`. |
| `0x62` | `0x62` | 210 | on entering | "user_input_mode": u8 mode, then 8 more bytes for mode 2 or 4 for mode 3 (writer `0x141f48d70`). It used to be framed at a fixed 4 bytes. |
| `0xec` | `0xec` | 38 (37 dropped) | on entering, and when stash folders change | The stash tabs' positions (builder `0x142102db0`). The builder writes each tab record's `+0x38` itself before it sends. |
| `0x15b` | `0x15b` | 20 | opening the shop | Asks for the point packages (Steam checkout). |
| `0x1aa` | `0x1aa` | 19 | holding Chaos Bolt over monsters | A held action re-aimed onto an object: u32 object, u32 skill. It is the object branch of the `0x1a8` builder `0x14211f1f3`. |
| `0x178` | `0x178` | 16 (22 dropped) | after a resurrect | Controller target lock (writer `0x141f51680`): u8 flags, then u32 object unless bit 0 is set. |
| `0x2e6` | `0x2e6` | 16 | in combat | The dodge roll's key (input state `+0x420`): 1 before the roll's `0x1a5`, 0 after its `0x1ac`. Its release ends the sprint's hold (wave 43). |
| `0x321` | `0x31e` | 5 | right after an S→C `0x1d3` | The client's error report: u16 n, then n ASCII bytes, for example "Buffer Underflow". Built by `0x1401102b0`, called from the exception reporter `0x14011c650`. |
| `0x358` and "`0x362`" | `0x355` | 70 / 83 | leaving an area | The leave message carries a report of about 868 bytes (struct `0x1411ece60`). The "`0x0362` not framed, 868 B" lines are that report, not message `0x362`. |
| `0x20b` / `0x20d` / `0x211` | same | 2 each | the shop | Shop window messages (`0x1408b2be0` …), u32. |
| `0x200` | `0x200` | 5 (old logs) | none on this build | Friend request answer (wstr, u8, u8). The 4-byte `0200…` reads in the first logs (12:26–12:42) used another build's numbering. |
| `0x173` | `0x173` | 1 | Esc → Exit to Character Selection | "FourLogOut". The client waits for an answer. PoE1 answers its `0x153` by closing the connection. |
| `0xbc`, `0x13d`, `0x17a`, `0x221`, `0x35a`, `0x137` | same, `0x357` for `0x35a` | 143, 78, 143, 142, 143, 4 | on entering; the challenges panel | UI and loading notifications. Already framed; ignored. |

No log shows a sort, and split stack (`0x99`) has been handled since wave 31. PoE2's inventory panel has no sort
button. Dropping and destroying the cursor item were found in wave 108 (below: `0x2b`, and `0x17` command 9). The flask keys (`0x8c`) and the right-click use (`0x70`) were seen live and answered (`0xde`). Charms have no
use message: they trigger by themselves (waves 92 and 95, on unless `Game_POE2_CHARMS=0`), and a flask key on a charm's cell does
nothing.

## What the 2026-11-30 logs showed (wave 108)

Every `gateway*.log` of 2026-11-30 in `logs/` (15 files), read for "C→S 0x…. not framed". Wire ids.

| Wire id | Code id | Seen | Size | Example | Context | What it is | Status |
|---|---|---|---|---|---|---|---|
| `0x2b` | `0x2b` | 9 (gateway.log 18:45:36–18:45:55) | 3 B | `002B00` | an item taken onto the cursor (`0x2a`) in the main inventory, then clicks outside the panels; the item stayed held and was put back with `0x2c` | Drop the cursor item (builder `0x140171a00`, the click outside the panels; and the gem warning's Drop `0x14019d020`). Route only. | Handled: the item leaves the cursor (`0xde`) and lies at the player's cell (`0x2f7` WorldItem); picked up again as any drop |
| `0x358` | `0x355` | 26 (in 11 of the 15 logs) | 871 B | `0358 00 0362 0600 …` ("`0x0362` not framed, 868 B dropped") | every area change | Leaving, with its client report: u8 route, u16 BE n (`0x362`), n bytes (u16 6, the 0x360-byte struct of `0x1411ece60`). The writer is vtable slot 1 `0x141f56400`. | Handled; framed whole now (it was framed at 3 bytes, the report left over as "`0x0362`") |
| `0x362` | `0x35f` | 3 (gateway-stun-session.log 17:01:36, 17:08:09; gateway.log 18:47:14) | 6–8 B | `0362 00 0002 1018`, `0362 00 0003 101818`, `0362 00 0001 11` | after buying cosmetics in the shop, between the shop's `0x1ff` pause requests | The shop's UI event log (builder `0x1406f57b0`, called by the shop's buttons "Points", "Packs", "PurchasePress" …): one byte per event, sent on event `0x28`. u8 route, u16 BE n, n bytes (writer slot 1 `0x141f56bd0`). The builder clears its buffer and waits for nothing. | Ignored (framed) |
| `0xd0` | `0xd0` | 5 (gateway.log 18:46:00–18:46:01) | 3 B | `00D000` | the town portal | Another wave's (the town portal) | Not handled here |

The catalogue rows of `0x355` and `0x35f` were wrong before: `cs_sigs.py` took the first vtable slot whose first
8 instructions write the id, which is slot 5 for these two (`2 1 4 1`, `2 1 4 1 1`), while the send helper `0x14212f0f0`
calls slot 1 (`call [rax+8]`). The script now takes slot 1. The same fault gave wrong writers for `0x2a`, `0x55`,
`0x67`, `0x74`, `0x102`, `0x2c4` and code `0x303` / `0x310`; the unhandled ones' rows below now show slot 1's writes.

**The drop, from the client's code** (`0x140171a00`, item argument null: the cursor inventory, the local player's
inventory list entry 12):
- Only where WorldAreas PVPType is none or row 3; elsewhere nothing happens.
- An item with reclaimable cosmetic effects is refused with ClientStrings InGameStateCannotDropCosmetic.
- In a town (IsTown, `+0x14`), a hideout (IsHideout, `+0x12a`) or Site of the Chosen (HASH16 `0xb5be`; `0x3064`
  and `0x3960` are not WorldAreas on this build), unless the item is a GiftBox (ItemClasses row 89: allowed in towns,
  not in hideouts), no `0x2b` is sent. A quest item gets a red "QuestItem" line; any other item gets the popup
  InGameStateCannotDropInTown "You cannot drop that item here. Destroy it instead?" (`0x1401726e0`: Keep / Destroy;
  with gems or an incubator it warns that they are lost). Destroy (`0x1401728f0`) runs Commands row 8
  DestroyCursorItem through `0x14211e270`: C→S `0x17`, command 9, no argument.
- Elsewhere, an item with socketed gems asks "Drop item with gem in it?" (InGameStateWarningDropItemWithGems; fossils
  and incubators likewise) and sends `0x2b` on Drop (`0x14019d020`); any other item sends `0x2b` at once.
- After sending, the client only flushes and fires an item-dropped event (`0x140190e00`). The item stays on its cursor
  until the server's inventory change. ClientStrings ids in the code are the row + 1 (`0x1423cfdc0`).

The cell of the ground item is the server's to choose; ours is the player's cell (as PoE1's server, wave 25). Our server
refuses a typed `/destroy` of a quest item; the official server's answer to that is not known.

## The catalogue

Generated by `python scripts/re/poe2/msg_catalogue.py` (PORTING-POE2.md, wave 110) from the client's code and
`scripts/re/poe2/msg_notes.py`: edit the notes, not this table. Every C→S message class of build 26744644 is here. The
classes are found by their writers (vtable slot 1, which byte-swaps the u16 id at `+8`); each `lea` of a class vtable
that a send follows is a builder, and the id is the u16 stored next to the vtable there (following a jump to a shared
send tail). A straight writer's writes are the layout (`u8 route` first); a writer that branches or loops has its layout
written by hand from its code (`msg_notes.py`, key `frame`, the framing language of `Poe2ClientLayouts`). The Gateway
frames every id here through `Poe2ClientLayouts` (generated from the same data) when no handler frames it itself, so an
id the server does not act on is read and dropped instead of stopping the split. "Ignored (framed from the catalogue;
no handler)" is the default status. `msg_catalogue.py` also writes a
machine-readable form with every builder, writer and vtable (`poe2-messages.json`, not in Git).

Rows use the 0.5.5 numbering unless a profile is specified. The 1.0-only reward pick has a reserved
code ID because its wire ID already means something else on the older client.

| Code id | Wire id | Name | Layout after the id | Builder (first) | Live | Status |
|---|---|---|---|---|---|---|
| `0xe` | `0x13` | InstanceHello | u64 digest, u32 time, u32 (connection +0x2108 → +0x50), u32 0, u8 (no route); sent by the instance connection `0x14212f1b0`, after 0x0f | `0x14212f1b0` |  | Handled by the Gateway's plaintext opening; answer: S→C 0x11 (the opening) |
| `0xf` | `0x14` | InstanceTicket | u32 ticket (connection +0x2108 → +0x54; no route); sent by the instance connection `0x14212f1b0`, first message | `0x14212f1b0` |  | Handled by the Gateway's plaintext opening; answer: S→C 0x11 |
| `0x12` | `0x17` | ChatLinkItem | u8 route, u32 a, u32 b, u8 index, u8; sent by `0x1401cac50`: an item linked in a chat line (variant 0, through `0x14211c790`), before its 0x16 | `0x14211c790` |  | Ignored (framed from the catalogue; no handler); answer: none |
| `0x13` | `0x18` | SetMtxPreference | u8 route, u32 record (0 none); sent by the MTX panel `0x1406e9c80` (MTXTypeGameSpecific), `0x140942ca0`, `0x140942d10` | `0x1406e9c80` (+2) |  | Ignored (framed from the catalogue; no handler); answer: none |
| `0x14` | `0x19` | ChatLinkObject | u8 route, u32 id, u8 index, u8; sent by `0x1401cac50`, a chat line link of variant 1 | `0x1401cac50` |  | Ignored (framed from the catalogue; no handler); answer: none |
| `0x15` | `0x1a` | ChatLinkOther | u8 route, u32 id, u8 index; sent by `0x1401cac50`, a chat line link of another variant | `0x1401cac50` |  | Ignored (framed from the catalogue; no handler); answer: none |
| `0x16` | `0x1b` | Chat | u8 route, wstr line | `0x14211e460` | 369 | Handled (/points, guild commands; other lines ignored) |
| `0x17` | `0x1c` | ChatCommand | u8 route, u8 command (Commands row + 1), wstr argument (at most 300 characters, 1000 for `0x36`); sent by the chat box's matcher `0x14211cc30` for a Commands row with SendsGenericCommandPacket, and by `0x14211e270` | `0x14022baf0` (+2) |  | Handled (wave 108): command 9 DestroyCursorItem (the town popup's Destroy, or `/destroy`) removes the cursor item; the other commands (/played, /age, /remaining, /deaths, /whois, /itemlevel …) are read and get no answer |
| `0x1b` | `0x20` | Disconnecting | u8 route, u8 (0 quit); sent by `0x14212edb0` / `0x14100c9b0` before closing the socket; `0x140f7f250` sends 1 without closing | `0x140f7f250` (+2) |  | Ignored (framed from the catalogue; no handler); the socket closes; answer: none |
| `0x1c` | `0x21` | LatencyTick | u8 frames behind, u32 (the HNC side channel, changes every send) | - | 173833 | Handled: the Gateway answers each with S→C `0x1d`, or the client's F1 network graph climbs (`Game_POE2_HEARTBEAT_ANSWER`, on; see "The heartbeat's answer") (every 100–500 ms; not catalogued: built outside the send helper) |
| `0x26` | `0x2b` | SkillOnObjectAlt | u8 route, u32 object, u32 skill, u16 action sequence, u16 flags; sent by slot 2 of vtable `0x1433ba318` (`0x1416fd930`), sets player +0x7662 like 0x1a6 | `0x1416fd930` |  | Ignored (framed from the catalogue; no handler); answer: the action (as 0x1a5), not traced |
| `0x27` | `0x2c` | SkillAtCellAlt | u8 route, u32 x, u32 y, u32 skill, u16, u16; sent by as 0x26 without a target object | `0x1416fd930` |  | Ignored (framed from the catalogue; no handler); answer: as 0x1a6, not traced |
| `0x2a` | `0x2f` | GridPickUp | u8 route, u32 inventory, u32 item | `0x14211e9d0` | 172 | Handled (wave 31) |
| `0x2b` | `0x30` | DropHeldItem | u8 route (the click outside the panels `0x140171a00`; the gem warning's Drop `0x14019d020`) | `0x140171a00` (+1) | 9 | Handled (wave 108): the cursor item onto the ground at the player's cell; refused in a town |
| `0x2c` | `0x31` | GridPlace | u8 route, u32 inventory, u32 x, u32 y, u8, u8, u8 | `0x14211eac0` | 105 | Handled (wave 31) |
| `0x2d` | `0x32` | PassiveTreeAction | u8 route, u8 tree, u16 node, u64, u32, u32; sent by `0x14211ebe0` from the tree UIs `0x140ce1680`, `0x140cfcfd0` (PassivesHighlight); meaning not settled | `0x14211ebe0` |  | Ignored (framed from the catalogue; no handler) |
| `0x35` | `0x3a` | QuickEquip | u8 route, u8 kind, kind 0: 3 × u32 (grid inventory, item, u32), kind 1: 2 × u32; sent by the gamepad inventory `0x140449810` / `0x14044ead0`; live on 1.0.1 (wire `0x3a`) 16 bytes: u8 route, u8, u32 inventory, u32 item, u32 target inventory | `0x140449810` (+1) | 14 (1.0.1) | Handled on 1.0: the gamepad's inventory equips the item, the worn one takes its place |
| `0x38` | `0x3d` | Place | u8 route, u32 inventory, u32 item, u32 socket, u8 flags, u8 inherent skill, u16 | `0x1421231c0` (+1) |  | 19 bytes. On 1.0 (wire `0x3d`), take a jewel or support onto the empty cursor. Legacy socket clicks and the grid fallback use place. |
| `0x39` | `0x3e` | PickUp | u8 route, u32 inventory, u32 item, u32 socket, u8 inherent skill, u16 | `0x1421230c0` (+1) |  | 18 bytes. On 1.0 (wire `0x3e`), put a held jewel or support into an empty socket, or a held rune, soul core or idol into a socket. Legacy socket clicks and the grid fallback use pickup. In both layouts, the third byte from the end selects the host's own sockets (`0xff`) or an inherent skill (Echo's Reflection is `0`). |
| `0x3c` | `0x41` | AllocatePassive | see InstancePassivesPoe2; byte 5 the weapon set (0 the main tree, 1 / 2 set I / II), byte 8 an override node (wave 101) | `0x1409a5390` | 2 | Handled (wave 28; the weapon set with `Game_POE2_PASSIVE_RULES=1`, wave 101) |
| `0x3e` | `0x43` | RefundPassive | see InstancePassivesPoe2; the last byte is the override flag, no weapon set byte (wave 101) | `0x1409a5390` |  | Handled (wave 28) |
| `0x3f` | `0x44` | RefundAllPassives | u8 route; sent by `0x142122130` (1.0: wire `0x44`, `0x1424f7f10`; class `0x143a866b0`, as `0x48`), the character tab's reset (BUILD-07, read from the client's code, not seen live) | `0x142122130` |  | Handled (wave 28, as `0x48`) |
| `0x40` | `0x45` | FirstAscendancyChoice | u8 route, u8 Ascendancy row (pointer / 0x1a0), `0x41`'s fields and class; sent by `0x1421221a0` ("AscendancyChoiceResponse"). On 1.0 (wire `0x45`, `0x1424f7f80`, from `0x140ea8286`) the choice of a character without an ascendancy, and of any row with a BaseAscendancy | `0x1421221a0` |  | Framed at 4 bytes; handled with `Game_POE2_ASCENDANCY=1` once a trial has earned it (not seen live) |
| `0x41` | `0x46` | AscendancyChoice | u8 route, u8 the Ascendancy row (row pointer / 165; by the string "AscendancyChoiceResponse", class `0x14339fd58`); on 1.0 (wire `0x46`, `0x140ea8200`) only to change an ascendancy, the first choice and a row with a BaseAscendancy being `0x40` | `0x140d0bfd0` |  | Framed at 4 bytes; handled with `Game_POE2_ASCENDANCY=1` when a change is allowed and paid for (wave 101, not seen live) |
| `0x46` | `0x4b` | AllocateAtlasPassive | u8 route, u16 BE node, u16 BE chosen option or 0; the apply loop's mode 1, the Atlas tree, sent to the `[+0x1b0]` connection (route `+0x3a54`) (BUILD-07) | `0x1409a5390` |  | Read and logged (wave 101) |
| `0x47` | `0x4c` | RefundAtlasPassive | u8 route, u16 BE node; mode 1 as `0x46`, a refund (BUILD-07) | `0x1409a5390` |  | Read and logged (wave 101) |
| `0x48` | `0x4d` | ResetAtlasPassives | u8 route; on 1.0 (wire `0x4d`, `0x140b58400`) sent to the `[+0x1b0]` connection from the Atlas tab. Until BUILD-07 taken for the character's, `0x3f` | `0x1409d3ac0` |  | Read and logged (BUILD-07) |
| `0x4b` | `0x50` | AtlasNodeSelect | u8 route, u16 node; sent by `0x140c4a350` / `0x140c4a410`, on the second connection | `0x140c4a350` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x4c` | `0x51` | AtlasKeystone | u8 route, u8; sent by the Atlas keystones menu `0x140c36640` ("AtlasKeystonesMenuTitle"), `0x140c16150`, `0x140c38b20` | `0x140c16150` (+2) |  | Ignored (framed from the catalogue; no handler) |
| `0x55` | `0x60` | GridItemAction | u8 route, u32 inventory, u32 item (3 flag bits merged by the bit writer), u8, u8, u8; sent by `0x14211ec70` from the grids `0x14047c650`, `0x140485950`, `0x1417aec60`; meaning not settled | `0x14211ec70` |  | Ignored (framed from the catalogue; no handler) |
| `0x58` | `0x63` | SkillUi58 | u8 route, u16; sent by slot 2 of vtable `0x142fc03a8` (`0x140332320`) | `0x140332320` |  | Ignored (framed from the catalogue; no handler) |
| `0x59` | `0x64` | Cs059 | u8 route, u32, u32; sent by `0x14026c870`; meaning not settled | `0x14026c870` |  | Ignored (framed from the catalogue; no handler) |
| `0x5b` | `0x66` | WaypointTravel | u8 route, u16 area, u32, u8 | `0x1404206d0` (+8) | 2 | Handled (wave 27; from a town, any of its connections with Game_POE2_LATER_ACTS=1, wave 90) |
| `0x5c` | `0x67` | SetSkillSlot | u8 route, u8 slot, u32 skill | `0x142122360` | 13 | Handled (wave 21) |
| `0x5d` | `0x68` | BindInteract | u8 route, u8 gamepad button (0-23) to interact with; sent by `0x1402e1be0` ("ConsoleSkillBind1") | `0x1402e1be0` |  | Handled: answered with S→C `0x6a`, which sets it (`InstanceSessionPoe2.Gamepad.cs`; decoded on 1.0.1) |
| `0x5e` | `0x69` | GamepadTargetingSetting | u8 route, u16 options: bit 0 targeting on; bits 1-3 the page in use (the client's own, sent as 0); melee bits 4-7 and ranged 8-11: large selection area, distance weighting, aim overrides the soft lock, combat direction first; melee bits 12-13 and ranged 14-15 the threat bias (off, low, medium, high). Sent after each change by `0x142122b80` (build 27643583: `0x14250cfd0`); kept at player +0x7b34 (`+0x7e14`), 0 at the start of a session | `0x142122b80` |  | Handled on 1.0.1: saved with the skill bar and sent back on entering, the same message S→C (`0x1425014c6`); no answer. Only the client's input and interface code reads the options: it picks the target and names it in the use, so the server's hits do not depend on them. Not seen live |
| `0x5f` | `0x6a` | CutGem | u8 route, u32 gem key, u32 the uncut gem's inventory (`1` main, `0x800`+ a stash tab), u32 item | `0x140a50190` (+1) | 1 | Handled (wave 30; from a stash tab too: live `005F 00 900D0738 00000800 00000005`) |
| `0x60` | `0x6b` | CutGemIntoSlot | u8 route, 4 × u32, u8 | `0x142122d30` | 2 | Handled (wave 30) |
| `0x61` | `0x6c` | CutGemAlt | u8 route, u32 gem key, u32 the uncut gem's inventory, u32 item, u32 inventory and u32 item of the skill gem to put it in (0, 0: none), u8, u8 (`0xff` absent); sent by `0x142122dd0` from the gem cutting `0x140a50190`, `0x140dd6570` | `0x142122dd0` |  | Handled: into the main inventory, or into the socket it names (see 1.0 below) |
| `0x62` | `0x6d` | InputMode | u8 route, u8 mode, then u32, u32 for mode 2, or one u32 for mode 3 | `0x14016fa60` (+1) | 210 | Handled (`InstanceSessionPoe2.WasdAim.cs`: mode 1 is WASD, 0 click-to-move, 2 the cursor's cell, 3 the object under it; answered with the stance and S→C `0x1dc`) |
| `0x63` | `0x6e` | DirectionMove | u8 route, compact ints, u8 | `0x142122ea0` | 4941 | Handled (wave 12) |
| `0x67` | `0x72` | SkillConfig | u8 route, u32, u8, 5 bytes, u8 a, [u8 if a], u8 b, [u8 if b], 4 × u8, 24 bytes, 24 bytes; sent by `0x1421225c0`–`0x1421229d0`, the skill menu ("SkillMenuReservationActivate" / "Deactivate"); the last three of the 4 × u8 switch a persistent skill per weapon set; the u8 after the id holds the player's choices for the skill: bit 5 from the gamepad targeting page, 7 from the skill panel, 1, 4 and 6 with the last 24 bytes | `0x1421225c0` (+3) |  | The switch is handled (`SwitchPersistent`; [Spirit](poe2-gem-mechanics.md)); bits 5 and 7 are saved with the skill bar and go back in every `0x66` on 1.0.1; the rest ignored |
| `0x68` | `0x73` | RebindHud | u8 route; sent by `0x1402dfcd0` (the rebind HUD `0x1402f3e10`) | `0x1402dfcd0` |  | Ignored (framed from the catalogue; no handler); answer: none |
| `0x6c` | `0x77` | Resurrect | u8 = the game object's `+0x181` (set before the click, not by the button), u8 0; the death panel `0x1403b42f0`'s button `+0x348` (wave 107) | `0x142122300` | 16 | Handled (wave 23) |
| `0x70` | `0x7b` | UseItem | u8 route, u32 inventory, u32 item | `0x14211f5f0` |  | Handled (flasks wave 32, quest items wave 50) |
| `0x71` | `0x7c` | HideoutDecorPlace | u8 route, u32 decoration key, u16 x, u16 y, u32 rotation (float bits), u8 variant, u8 flip; sent by `0x140239ce0` ("FourHideoutDecorPlace") | `0x1421251d0` |  | Ignored (framed from the catalogue; no handler); no hideout is served; answer: none (the doodad object) |
| `0x72` | `0x7d` | HideoutDecorPlaceFrom | as 0x71, then u32 the object moved; sent by `0x140239ce0`, `0x140237baa`, `0x140238a58` | `0x142125250` |  | Ignored (framed from the catalogue; no handler); no hideout is served |
| `0x74` | `0x7f` | HideoutDecorUpdate | u8 route, u32 object, u16 x, u16 y, u8 variant << 1 / flip, u32 rotation; sent by rotate / alternate / move (`0x14023afb1`, `0x14023b159`) | `0x142106b30` |  | Ignored (framed from the catalogue; no handler); no hideout is served |
| `0x75` | `0x80` | HideoutDecorSelect | u8 route, u32 object, u8 (0 select, 1 release); sent by `0x140237c10` ("FourHideoutDecorSelect" / "Deselect") | `0x140237c10` |  | Ignored (framed from the catalogue; no handler); no hideout is served |
| `0x76` | `0x81` | HideoutDecorRemove | u8 route, u32 object; sent by `0x14023a750`, `0x1402396e0` ("FourHideoutDecorDelete") | `0x140238570` (+3) |  | Ignored (framed from the catalogue; no handler); no hideout is served |
| `0x77` | `0x82` | MtxPanelSelect | u8 route, u32 entry; sent by the MTX panel `0x140920680` / `0x140920a10` | `0x140920680` (+1) |  | Ignored (framed from the catalogue; no handler); answer: none |
| `0x78` | `0x83` | Cs078 | u8 route, u8; sent by `0x1402261b0` (caller `0x140259770`), second connection | `0x1402261b0` |  | Ignored (framed from the catalogue; no handler) |
| `0x79` | `0x84` | Cs079 | u8 route, u8; sent by `0x14017abd0`, slot 34 of the game UI vtable `0x142f90fb0` | `0x14017abd0` |  | Ignored (framed from the catalogue; no handler) |
| `0x7a` | `0x85` | Salvage | u8 route, u32 BE inventory (the grid's `+0x6f0`), u32 BE item; sent by a grid click while the Salvage Bench's cursor mode `0xd` is on (class `0x1434fb8a0`, writer `0x141f473a0`) | `0x14043cc80` (+1) |  | Framed at 11 bytes; handled (`Game_POE2_BENCHES`, on by default on 1.0; wave 106) |
| `0x7b` | `0x86` | KeyedCosmeticPick | u8 route, u32 key, u8 MicrotransactionSlot, u32 record, u8 option; sent by the keyed cosmetics panel (vtable `0x14316a5f0`, `0x140ea1a10`, `0x140ea2290`; PoE1's 0x1f9 with a key) | `0x140ea1a10` (+1) |  | Ignored (framed from the catalogue; no handler); answer: none (S→C 0x86–0x8b fill its state) |
| `0x7c` | `0x87` | KeyedCosmeticSkillPick | u8 route, u32, u32, u8; sent by `0x140ea2200` (the MTX panel at `0x14092162b`) | `0x140ea2200` |  | Offline notice when enabled. No change to skill binding or character stats. |
| `0x7d` | `0x88` | KeyedCosmetic7d | u8 route, u32 key, u32; sent by `0x140ea2320` | `0x140ea2320` |  | Ignored (framed from the catalogue; no handler) |
| `0x7e` | `0x89` | KeyedCosmetic7e | u8 route, u32 key, u8, u8; sent by `0x140ea1aa0` | `0x140ea1aa0` |  | Ignored (framed from the catalogue; no handler) |
| `0x7f` | `0x8a` | KeyedCosmetic7f | u8 route, u32 key, u32, u8; sent by `0x140ea1b30` | `0x140ea1b30` |  | Ignored (framed from the catalogue; no handler) |
| `0x80` | `0x8b` | KeyedCosmetic80 | u8 route, u32 key, u32, u8; sent by `0x140ea2520`, when the value changes | `0x140ea2520` |  | Ignored (framed from the catalogue; no handler) |
| `0x81` | `0x8c` | KeyedCosmeticFlag | u8 route, u32 key, u8; sent by `0x140ea2050` (kept at the entry +0x5d9) | `0x140ea2050` |  | Ignored (framed from the catalogue; no handler) |
| `0x82` | `0x8d` | KeyedCosmeticReset | u8 route, u32 key; sent by `0x140ea24a0` | `0x140ea24a0` |  | Ignored (framed from the catalogue; no handler) |
| `0x83` | `0x8e` | DisplayCasePlace | u8 route, u32 display case, u32 cursor inventory, u32 item; sent by the ItemDisplayCase panel `0x1405bb3c0` → `0x1405d8500`; Ctrl + click `0x142126230` | `0x1405d8500` (+1) |  | Ignored (framed from the catalogue; no handler); no hideout is served |
| `0x84` | `0x8f` | DisplayCaseToggle | u8 route, u32 case, u8; sent by `0x1405d83e0` / `0x1405d8470` | `0x1405d83e0` (+1) |  | Ignored (framed from the catalogue; no handler); no hideout is served |
| `0x85` | `0x90` | DisplayCaseDestroyItem | u8 route, u32 case; sent by the confirmation `0x1405bb7f0` ("Destroy") | `0x1405d5670` |  | Ignored (framed from the catalogue; no handler); no hideout is served |
| `0x8c` | `0x97` | UseFlaskSlot | u8 route, u32 flask bar slot | `0x14211f900` | 15 | Handled (build 26744644 flask keys) |
| `0x8d` | `0x98` | UseFlaskSlotOnObject | u8 route, u32 flask bar slot, u32 target; sent by `0x14211f9c0` from the input `0x140184cc0` | `0x14211f9c0` |  | Ignored (framed from the catalogue; no handler); answer: as 0x8c |
| `0x8e` | `0x99` | UseFlaskSlotAt | u8 route, u32 slot, i32 x, i32 y; sent by `0x140184cc0` mode 4 | `0x140184cc0` |  | Ignored (framed from the catalogue; no handler); answer: as 0x8c |
| `0x8f` | `0x9a` | UseItemOn | u8 route, 4 × u32 | `0x14211faa0` | 27 | Handled (currency, waves 39, 72) |
| `0x90` | `0x9b` | UseTypeOn | u8 route, u32 used item type (HASH32), u32 target inventory, u32 target, u8, u32 inventory, u16 x, u16 y (live on 1.0.1, wire `0x9b`: 0, 1, 1, 0); 1.0: `0x1424f4ef0` from `0x140513b00` and `0x140bff270`, a use that names the currency by its type and cell | `0x14211f870`, 1.0 `0x1424f4ef0` | 2 (1.0.1) | Handled: as `0x8f` with the first item of that type in the main inventory |
| `0x91` | `0x9c` | UseItemOnItem6 | u8 route, 6 × u32; sent by `0x14047e7e0` (quality `0x14047cb30`) | `0x14047e7e0` |  | Ignored (framed from the catalogue; no handler) |
| `0x92` | `0x9e` | UseItemOnObject | u8 route, u32 inventory, u32 item (the cursor orb), u32 object; sent by a world click with an orb on the cursor `0x14017b060` (chest, monolith, monster, ground item), gamepad `0x140449810` | `0x14211fc60` |  | Handled for a strongbox (off with Game_POE2_STRONGBOXES=0), not seen live; other objects are refused; answer: the box removed and created again (`0x2fa`, `0x2f7`), the item spent (`0xde`) |
| `0x93` | `0x9f` | UseItemOnAtlasNode | u8 route, u32 inventory, u32 item, u32, u32 (the node key); sent by the endgame map `0x140bb68e0`, gamepad `0x140450360` | `0x14211fcd0` |  | Ignored (framed from the catalogue; no handler) |
| `0x95` | `0xa1` | UseItemOnObjectCell | u8 route, u32, u32 object, u32 inventory, u16 x, u16 y; sent by `0x14017b060` with cursor flags +0x4b8 and +0x4e0 | `0x14017b060` |  | Ignored (framed from the catalogue; no handler) |
| `0x99` | `0xa5` | GridStackPickUp | u8 route, u32 inventory, u32 item, u32 count, 3 × u8 (the grid's left click `0x140456dd0` sends it for any item with a Stack component, the count min(stack, the type's Stack maximum); the split window the count chosen) | `0x142122030` |  | Handled: takes the count, at most one stack of the item's size ("Special stash tabs", `Game_POE2_TAB_STACKS`) |
| `0x9a` | `0xa6` | AreaGenerated | u8 route, u32 tile hash, u32 doodad hash | `0x1421303e0` | 143 | Handled (enters the world) |
| `0x9d` | `0xa9` | FriendRequestAnswer | u8 route, wstr name, u8 list, u8 op: (0,0) request `0x142104630`, (0,1) remove `0x140a6d7e0`, (0,2) accept `0x140a6d6f0` ("FourSocialFriendAccept"), (1,0) ignore `0x140c15ef0`, (1,1) unignore `0x140c15fe0`; chat commands 23–25, 16–19 | `0x140a6d6f0` (+5) |  | Ignored (wave 87 had it as 0x200: the accept pair 00 02 read as an id); answer: none |
| `0x9f` | `0xab` | FriendNote | u8 route, wstr friend, wstr note; sent by FriendNoteEditor `0x140d4a5c0` on Enter | `0x140d4a5c0` |  | Ignored (framed from the catalogue; no handler); answer: none |
| `0xa0` | `0xac` | MapDeviceTalk | u8 route, u8, u32 device object (WorldScreen::RequestMapDeviceTalk lambda `0x140bf7310`; also `0x140bb1190`) | `0x1421233f0` |  | Ignored (framed from the catalogue; no handler) (wave 105: decoded statically; no map device is served) |
| `0xa1` | `0xad` | ChooseTalk | u8 route, u8 option | `0x1405f74a0` (+1) | 20 | Handled (wave 27) |
| `0xa4` | `0xb1` | CloseTalk | u8 route | `0x142123460` | 21 | Handled (wave 27) |
| `0xa9` | `0xb6` | Buy | u8 route, u32 item, u32 inventory, u8 x, u8 y, u8, u8, compact uint | `0x14047c3c0` | 2 | Handled (waves 41, 71); with the reward window open, assumed to be the pick of a choice (wave 102, PoE1's; not seen live) |
| `0xaa` | `0xb7` | ShopOther | u8 route, 4 × u32, u8, u8 | `0x14047c5b0` |  | Handled (framed) |
| `0xab` | `0xb8` | BuyQuantity | u8 route, u32 item, u32 inventory, u8 tab, u8 flags, compact u32 count, u16 sequence; sent by the vendor `0x14064f540` / `0x142123610` | `0x1421234d0` |  | Handled; answer: as 0xa9 |
| `0xac` | `0xb9` | Cs0AC | u8 route; sent by `0x140df9390` | `0x140df9390` |  | Ignored (framed from the catalogue; no handler) |
| `0xad` | `0xba` | CtrlClickSell | u8 route, u32 item, u8 | `0x140476f80` | 3 | Handled (wave 52); on a reward window choice, its pick (wave 102, assumed) |
| `0xae` | `0xbb` | SellHeld | u8 route | `0x1404881f0` | 16 | Handled (wave 44) |
| `0xb5` | `0xc2` | PartyTeleport | u8 route, wstr name; sent by `0x14211ffa0` ("FourSocialPartyTeleportStart") | `0x14211ffa0` |  | Ignored (framed from the catalogue; no handler); no party; answer: an area change ("FourSocialPartyTeleportEnd" in `0x1421317e0`) |
| `0xb6` | `0xc3` | PartyInvite | u8 route, wstr name; sent by `0x14211fe30` ("FourSocialPartySend"), command 22 | `0x14211fe30` |  | Ignored (framed from the catalogue; no handler); no party; answer: none |
| `0xb7` | `0xc4` | PartyKick | u8 route, wstr name; sent by command 26 KickPartyMember, `0x140b26410`, `0x140c43330` | `0x140b26410` (+2) |  | Ignored (framed from the catalogue; no handler); no party |
| `0xb8` | `0xc5` | PartyInviteAccept | u8 route, u32 party; sent by `0x140b23810`, `0x140c7aad0`, `0x1403320f0`, `0x140aed190`, `0x140b25530` | `0x1403320f0` (+4) |  | Ignored (framed from the catalogue; no handler); no party |
| `0xb9` | `0xc6` | PartyLeave | u8 route, u32 party; sent by `0x1421200d0` ("FourSocialPartyDecline") | `0x1421200d0` |  | Ignored (framed from the catalogue; no handler); no party |
| `0xba` | `0xc7` | ServerSlashCommand | u8 route, wstr the text after "/"; sent by `0x14211e460`: a "/" line the local matcher does not take | `0x140c43260` (+1) |  | Ignored (framed from the catalogue; no handler); answer: none |
| `0xbb` | `0xc8` | SetPartyDescription | u8 route, wstr, u8 chat language; sent by `0x142124350`, command 27 | `0x142124350` |  | Ignored (framed from the catalogue; no handler); answer: none |
| `0xbc` | `0xc9` | EnterUiState | u8 route, u8, u8 (three builders: panels 0x140ae4264, 0x140b2660a, local player 0x142120490) | `0x140ae4210` (+2) | 143 | Ignored (sent on entering) |
| `0xc1` | `0xce` | SocialSelect | u8 route, u32 entry; sent by the social panel `0x140afe4e0` / `0x140afe5a0` | `0x140afe4e0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0xcc` | `0xd9` | SetChatLanguage | u8 route, u8 language; sent by `0x142124430` ("chat_language") | `0x142124430` |  | Ignored (framed from the catalogue; no handler); answer: none |
| `0xcf` | `0xdc` | InstanceChooserAnswer | u8 route, u8 choice; sent by InstanceChooserWindow `0x140d76570` / `0x140d7ae80` | `0x140d76570` (+1) |  | Ignored (framed from the catalogue; no handler); the server sends no instance list; answer: the transfer to the instance chosen |
| `0xd0` | `0xdd` | CreateTownPortal | u8 route (the HUD's "Create a Portal to Town"; not sent while the player's `+0x8c08` is set or its stat `disable_player_portals` is not 0; input action 0x42 in `0x14016ff10`, the controller menu `0x140176950`) | `0x1421236f0` | 5 | Handled ("Town portal": the BasicTownPortal cast `0x1c8` skill `0x20009759`, the portal, S→C `0xb2`; `+0x8c08` is an input lock set by S→C `0x96`, not by the cast, so presses during the cast arrive and the server ignores them until its `lock_cancelling` ends, 2.21 s) |
| `0xd1` | `0xde` | Cs0D1 | u8 route, u32; sent by `0x140c85760` (sets a pending flag +0x390 first), `0x140de34a0`, `0x140de9e70` (trade window) | `0x140c85760` (+2) |  | Ignored (framed from the catalogue; no handler); answer: not settled |
| `0xd2` | `0xdf` | TradeAnswer | u8 route, u32, u8 | `0x1406520e0` (+18) | 4 | Handled (wave 44) |
| `0xd3` | `0xe0` | TradeOffer | u8 route, u32, u32, u16, 4 × u8 | `0x142123800` (+1) |  | Handled (wave 44) |
| `0xd4` | `0xe1` | TradeMove | u8 route, u32, u32, u8, u8 | `0x140481210` (+1) |  | Handled (wave 44) |
| `0xd5` | `0xe2` | TradeMoveAlt | u8 route, u32 item, u32 grid inventory, u8, u8; sent by the trade grid `0x140479a60`, the other branch of 0xd6 | `0x140479a60` |  | Ignored (framed from the catalogue; no handler); answer: as 0xd6 |
| `0xd6` | `0xe3` | TradeMoveAll | u8 route, u32, u32, u8, u8 | `0x140479a60` (+1) |  | Handled (wave 44) |
| `0xd7` | `0xe4` | TradeAccept | u8 route, ... | `0x140de7c20` |  | Handled (wave 44) |
| `0xd8` | `0xe5` | TradeUnaccept | u8 route, u16 | `0x140de7c20` |  | Handled (wave 44) |
| `0xdb` | `0xe8` | TradeRequest | u8 route, u32 player object; sent by command 28 InitiateTrade | `0x142124ce0` |  | Ignored (framed from the catalogue; no handler); no other player; answer: none |
| `0xe7` | `0xf4` | RequestStashTab | u8 route, u8 kind, u16 tab | `0x1420fd5b0` | 10 | Handled (wave 47); a Map / Unique sub-stash record's is answered with S→C `0xe8` ("Special stash tabs") |
| `0xea` | `0xf8` | SetStatus | u8 route, wstr; sent by command 21 SetStatus, the status box `0x140b0c340` | `0x140ae0a10` |  | Ignored (framed from the catalogue; no handler); answer: none |
| `0xec` | `0xfa` | StashTabOrder | u8 route, u8 kind, u8 n, n × (u16 tab, u16 position) | `0x142102db0` | 38 | Handled (saved with the account) |
| `0xed` | `0xfb` | RenameStashTab | u8 route, u8 kind, u16 tab, u64 sub-stash (0, or a Map tab's page), wstr | `0x142103490` | 8 | Handled (wave 57) |
| `0xee` | `0xfc` | ColourStashTab | u8 route, u8 kind, u16 tab, u64 sub-stash (0, or a Map tab's page), u32 colour | `0x1402ab8e0` |  | Handled (wave 57) |
| `0xef` | `0xfd` | StashTabSetting | u8 route, u8 kind, u16 tab, u64 sub-stash key, u8; sent by `0x142103890` (caller `0x1402ab8e0`); the same override store as 0xed / 0xee | `0x142103890` |  | Handled (saved with the account) |
| `0xf1` | `0xff` | MoveStashTab | u8 route, u8 kind, u16 tab, u16 folder | `0x142102fb0` | 13 | Handled (stash folders) |
| `0xf2` | `0x100` | StashFolderDelete | u8 route, u8 kind, u16 folder; sent by `0x1402ac600` | `0x1402ac600` |  | Handled (saved with the account) |
| `0xf3` | `0x101` | StashFolderCreate | u8 route, u8, wstr, u16 n, n × u16; sent by `0x142103110` (caller `0x140b341c0`); name not settled | `0x142103110` |  | Handled (saved with the account) |
| `0xf4` | `0x102` | StashTabAffinities | u8 route, u8 kind, u16 tab, u8 n, n × (u8 affinity, u8 on) | `0x1402a0750` (+1) |  | Handled (saved with the account) |
| `0xf8` | `0x106` | AtlasTraverse | u8 route, i32 x, i32 y (a node's Location; the Traverse button of its popup on the Atlas panel, 1.0 `0x140dc9dc0`) | `0x140c07300` (+1) |  | Handled with `Game_POE2_ENDGAME=1`: refused with a chat line, nothing opened or spent (WORLD-10, not seen live) |
| `0xf9` | `0x107` | Cs0F9 | u8 route, u8 | `0x1404ef5b0` |  | Ignored (framed from the catalogue; no handler) |
| `0xfa` | `0x108` | Cs0FA | u8 route, u32, u32 | `0x140642760` |  | Ignored (framed from the catalogue; no handler) |
| `0xfb` | `0x109` | Cs0FB | u8 route, u8 | `0x140628170` (+2) |  | Ignored (framed from the catalogue; no handler) |
| `0xfe` | `0x10c` | SwapWeaponSet | u8 route, u8 set | `0x142124600` | 1 | Handled |
| `0x101` | `0x10f` | QuickDeposit | see InstanceStashPoe2; its raw u64 is the Map page shown (sub-stash key) | `0x142123fe0` | 7 | Handled (wave 52; sub-stashes) |
| `0x102` | `0x110` | QuickDepositAffinity | see InstanceStashPoe2 | `0x142124100` |  | Handled (wave 52) |
| `0x103` | `0x111` | Cs103 | u8 route, u8, u16, u32 | `0x140498310` (+8) |  | Ignored (framed from the catalogue; no handler) |
| `0x106` | `0x114` | QuickWithdraw | see InstanceStashPoe2 | `0x142124250` | 2 | Handled (wave 52) |
| `0x107` | `0x115` | CtrlClickMapDevice | u8 route, u32, 4 × u8, u32 | `0x142123b30` |  | Ignored (framed from the catalogue; no handler) (no map device is served) |
| `0x108` | `0x116` | Cs108 | u8 route, u32, u8, u8 | `0x142123c30` |  | Ignored (framed from the catalogue; no handler) |
| `0x109` | `0x117` | Cs109 | u8 route, u32 item, u8 (0x80 from the main inventory) | `0x140476f80` | Ctrl + click with the Verisium Anvil open | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x10a` | `0x118` | CtrlClickThreeToOne | u8 route, u8 from-output, u8 from-main, u32 BE item (0,1 from the main inventory, 0,0 from the input, 1,0 from the output; class `0x1434fbb30`), with the Reforging Bench open | `0x140476f80` |  | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x10b` | `0x119` | CtrlClickDivinationTrade | u8 route, u32, u8, u8 | `0x140476f80` |  | Ignored (framed from the catalogue; no handler) |
| `0x112` | `0x120` | Cs112 | u8 route, u32, u8, u8 | `0x142123c90` |  | Ignored (framed from the catalogue; no handler) |
| `0x114` | `0x126` | CtrlClickInstilling | u8 route, u32 item, u8 from the player's inventory, u8 the item's slot (0: the emotions'), u8 and u32 the other side's inventory and tab (1.0 wire `0x126`) | `0x1404aa8c0` |  | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x115` | `0x127` | Cs115 | u8 route, u32, u32, u8 | `0x140456ff0` |  | Ignored (framed from the catalogue; no handler) |
| `0x11f` | `0x131` | Cs11F | u8 route, u32, u8 | `0x142123e10` |  | Ignored (framed from the catalogue; no handler) |
| `0x121` | `0x133` | Cs121 | u8 route, u32, u8 | `0x142123cf0` |  | Ignored (framed from the catalogue; no handler) |
| `0x122` | `0x134` | Cs122 | u8 route, u32, u8 | `0x142123d50` |  | Ignored (framed from the catalogue; no handler) |
| `0x123` | `0x135` | Cs123 | u8 route, u32, u8, u8 | `0x142123db0` |  | Ignored (framed from the catalogue; no handler) |
| `0x125` | `0x137` | Cs125 | u8 route, u32, u8, u8 | `0x14047a0b0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x126` | `0x138` | Cs126 | u8 route, u32, u8, u8, u8 | `0x142123f70` |  | Ignored (framed from the catalogue; no handler) |
| `0x127` | `0x139` | Cs127 | u8 route, u32, u32, u8, u8 | `0x14054f4f0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x128` | `0x13a` | Cs128 | u8 route, u32, u8, u32, u8, u8 | `0x142123e70` |  | Ignored (framed from the catalogue; no handler) |
| `0x129` | `0x13b` | Cs129 | u8 route, u32, u8, u32, u8, u8 | `0x142123ef0` |  | Ignored (framed from the catalogue; no handler) |
| `0x12e` | `0x140` | Cs12E | u8 route | `0x1408d3850` |  | Ignored (framed from the catalogue; no handler) |
| `0x131` | `0x143` | Cs131 | u8 route, u16 | `0x1408d37c0` |  | Ignored (framed from the catalogue; no handler) |
| `0x135` | `0x147` | Cs135 | u8 route, b32, u8, u8, wstr, wstr | `0x140db1660` |  | Ignored (framed from the catalogue; no handler) |
| `0x136` | `0x148` | Cs136 | u8 route, u32, u32 | `0x14041c560` |  | Ignored (framed from the catalogue; no handler) |
| `0x137` | `0x149` | ChallengesPanel | u8 route, u8 | `0x1404b47b0` (+1) | 4 | Ignored ("challenges_panel") |
| `0x13d` | `0x14f` | ChatReady | u8 route | `0x141016430` | 78 | Ignored (chat setup 0x141016430, on entering) |
| `0x140` | `0x152` | ShopPurchase | u8 route, wstr, wstr, u32, u8 | `0x1406bd290` | 3 | Handled (wave 56) |
| `0x143` | `0x155` | CaravanStop | u8 route, u8 CaravanStops row (StopCaravanTown, from the World panel in the Act 2 caravan) | `0x1415ed500` |  | Handled when Game_POE2_LATER_ACTS=1 (wave 90; not seen live) |
| `0x144` | `0x156` | ShopBalanceRequest | u8 route | `0x1405a57a0` (+4) | 7 | Handled (wave 56) |
| `0x145` | `0x157` | ShopPackagePrices | u8 route, wstr, wstr | `0x140763e60` |  | Ignored (framed from the catalogue; no handler) (Steam checkout) |
| `0x146` | `0x158` | Cs146 | u8 route, str, str, str, str | `0x142107b10` |  | Ignored (framed from the catalogue; no handler) |
| `0x148` | `0x15a` | Cs148 | u8 route | `0x1408441c0` |  | Ignored (framed from the catalogue; no handler) |
| `0x149` | `0x15b` | Cs149 | u8 route, wstr, u8 | `0x140834800` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x14c` | `0x15e` | JoinChatChannel | u8 route, u16 channel (0xffff any), u8 kind (0 global, 1 trade), u8, u8 | `0x142138850` | 156 | Ignored (wave 87) |
| `0x150` | `0x162` | Cs150 | u8 route, str, str, str, str | `0x142107370` |  | Ignored (framed from the catalogue; no handler) |
| `0x152` | `0x164` | Cs152 | u8 route, u64 | `0x141019fc0` |  | Ignored (framed from the catalogue; no handler) |
| `0x154` | `0x166` | Cs154 | u8 route, str, str, str, str, str | `0x142107370` |  | Ignored (framed from the catalogue; no handler) |
| `0x156` | `0x168` | Cs156 | u8 route | `0x142107a90` |  | Ignored (framed from the catalogue; no handler) |
| `0x15a` | `0x16c` | Cs15A | u8 route, str, str, str | `0x142107d20` |  | Ignored (framed from the catalogue; no handler) |
| `0x15b` | `0x16d` | ShopPointPackages | u8 route | `0x140763d30` | 20 | Ignored (wave 87; Steam checkout) |
| `0x160` | `0x172` | GuildCreate | u8 route, wstr | `0x140ab64b0` (+1) | 3 | Handled when Game_POE2_GUILDS=1 (wave 60) |
| `0x161` | `0x173` | GuildInvite | u8 route, wstr | `0x140a6d5c0` |  | Handled when Game_POE2_GUILDS=1 |
| `0x162` | `0x174` | GuildAcceptInvite | u8 route, u16 | `0x140ac7370` (+1) |  | Handled when Game_POE2_GUILDS=1 |
| `0x163` | `0x175` | GuildDeclineInvite | u8 route, u16 | `0x140ac73e0` (+1) |  | Handled when Game_POE2_GUILDS=1 |
| `0x164` | `0x176` | Cs164 | u8 route, wstr, u8 | `0x140c15df0` |  | Ignored (framed from the catalogue; no handler) |
| `0x165` | `0x177` | GuildRemoveMember | u8 route, wstr | `0x142104720` |  | Handled when Game_POE2_GUILDS=1 |
| `0x16d` | `0x17f` | GuildSetStatus | u8 route, wstr | `0x140ab91f0` (+1) |  | Handled when Game_POE2_GUILDS=1 |
| `0x16e` | `0x180` | GuildRename | u8 route, wstr | `0x140ab64b0` (+1) |  | Handled when Game_POE2_GUILDS=1 |
| `0x16f` | `0x181` | Guild0x16f | u8 route, wstr | `0x140d8b210` |  | Handled when Game_POE2_GUILDS=1 |
| `0x172` | `0x184` | Cs172 | u8 route, u16, u8, u8, u8 | `0x142103650` |  | Ignored (framed from the catalogue; no handler) |
| `0x173` | `0x185` | ExitToCharacterSelect | u8 route ("FourLogOut") | `0x14212edb0` | 1 | Handled (wave 87: S→C `0x28` without a reason, then the connection is closed; Game_POE2_EXIT_TO_SELECT=0 turns it off) |
| `0x178` | `0x18a` | TargetLock | u8 route, u8 flags, [u32 object unless flags bit 0] | `0x1401355a0` (+6) | 16 | Ignored (wave 87) |
| `0x179` | `0x18b` | Cs179 | u8 route | `0x142124c00` |  | Ignored (framed from the catalogue; no handler) |
| `0x17a` | `0x18c` | AreaAudioReady | u8 route (act environment / vocal sounds loader) | `0x140f90670` (+1) | 143 | Ignored (on entering) |
| `0x17c` | `0x18e` | Cs17C | u8 route, u16 | `0x140645d80` (+2) |  | Ignored (framed from the catalogue; no handler) |
| `0x17e` | `0x190` | Cs17E | u8 route | `0x1404fc3d0` (+1) | the Verisium Anvil's Forge | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x188` | `0x19a` | Cs188 | u8 route | `0x14051d590` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x18a` | `0x19c` | Cs18A | u8 route | `0x14051dcd0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x18d` | `0x19f` | EndgamePinPath | u8 route, a list of Atlas Locations (WorldMapEndgamePage::SelectEndGamePin, its multi-pin mode `+0x61f`: the maps of a Ritual) | `0x140b96790` |  | Ignored (framed from the catalogue; no handler) (wave 105) |
| `0x190` | `0x1a2` | Cs190 | u8 route | `0x140e6a520` |  | Ignored (framed from the catalogue; no handler) |
| `0x194` | `0x1a6` | Cs194 | u8 route | `0x14062dce0` |  | Ignored (framed from the catalogue; no handler) |
| `0x198` | `0x1aa` | Cs198 | u8 route, wstr, u32, u8 | `0x142125070` |  | Ignored (framed from the catalogue; no handler) |
| `0x19c` | `0x1ae` | Cs19C | u8 route, u32, u8 | `0x140c2dec0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x19e` | `0x1b0` | Cs19E | u8 route, u8 | `0x142104cb0` |  | Ignored (framed from the catalogue; no handler) |
| `0x1a1` | `0x1b3` | Cs1A1 | u8 route | `0x140fd0ca0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x1a5` | `0x1b7` | UseSkill | u8 route, u32 skill, u16 flags, ... target or cell | `0x14211ef20` | 1700 | Handled (wave 21 on; the dodge roll `0x103` answered with its `0x1c8`, PORTING-POE2.md "Dodge roll"; the interact action `0x2000c266` on the healing well since "The healing well"). Options bit 4 (`0x10`): the key is still down, not a new press (1.0: set at `0x1401de159` for every use the held keys' timers repeat, at most every 67 ms, and for no press). It works no switch, order or `InstantNoRepeatWhenHeld` skill, and one that waits goes with the key up |
| `0x1a6` | `0x1b8` | UseSkillAt | u8 route, i32 x, i32 y (absolute cell), u32 skill; the input action `0x1401863a0` sends it instead of `0x1a5` when its byte `+0x211` has bit 0 (vtable `0x1434fb6c8`) | `0x140184cc0` (+1) |  | Handled (wave 84: framed at 15 bytes, taken as a re-aim of the held skill; not seen live) |
| `0x1a7` | `0x1b9` | UseSkillOnObject | u8 route, u32 object, u32 skill (vtable `0x1434fb8a0`); the object branch of the same input action | `0x14211f130` |  | Handled (wave 84: framed at 11 bytes, taken as a re-aim onto the object; not seen live) |
| `0x1a8` | `0x1ba` | Aim | u8 route, i32 dx, i32 dy, u32 skill | `0x14211f1b0` | 3193 | Handled (re-aim of a held use; the dodge roll's are ignored: its action's `+0x128` is a no-op) |
| `0x1a9` | `0x1bb` | AimAtCell | u8 route, i32 x, i32 y, u32 skill (absolute cell) | `0x14211f1b0` |  | Handled (framed by wave 87; wave 84's hold handler takes it as the relative 0x1a8) |
| `0x1aa` | `0x1bc` | AimAtObject | u8 route, u32 object, u32 skill | `0x14211f1b0` | 19 | Handled (framed by wave 87; wave 84's hold handler: the hold goes on at the monster, also through a heavy stun; with `Game_POE2_HELD_RETARGET=1` answered with S→C `0x1cb`, see below) |
| `0x1ac` | `0x1be` | ReleaseHeld | u8 route | `0x14211f360` | 1643 | Handled |
| `0x1ad` | `0x1bf` | ReleaseSkillKey | u8 route, u32 skill, u8 | `0x14211f3e0` | 15 | Handled (sprint, wave 43; a held skill's key, wave 84) |
| `0x1b3` | `0x1c5` | Cs1B3 | u8 route | `0x14211f490` |  | Ignored (framed from the catalogue; no handler) |
| `0x1b4` | `0x1c6` | Cs1B4 | u8 route | `0x1406363f0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x1bb` | `0x1cd` | AsyncTradeSetPrice | u8 route, u32 BE inventory, u32 BE item (bit 31: a note follows), wstr note (written always; writer `0x141f51ef0` jumps to `0x141d08330`) | `0x140251bf0` (+2) |  | Handled (wave 109: the price on a Merchant's tab item or the held item) |
| `0x1bc` | `0x1ce` | AsyncTradePriceAndMove | u8 route, u8 (source inventory +0x144 = 0x61), u32 BE item, wstr note, u32 BE tab inventory, u8 x, u8 y (writer `0x141f521e0`) | `0x140c8eb00` |  | Handled (wave 109: a main inventory item priced into a Merchant's tab) |
| `0x1ff` | `0x218` | PauseRequest | u8 route, u8 | `0x142138aa0` (+1) | 153 | Handled |
| `0x200` | `0x21b` | InputDevice (AppStateByte in the generated layouts) | u8 route, u8 the input device used from now on: 0 none, 1 mouse and keyboard, 2 gamepad, 3 touch, 4 WASD (names at `0x1439920b0`); sent when it changes (build 27643583: `0x141894c80`, wire `0x21b`). The opening's last byte names the first one in its low four bits | `0x14164a8e0` | 3 | Handled on 1.0.1: S→C `0x2f9` to the Player component, u16 LE flags `0x1000`, u8 the device for 2 and 3, else 0 (`+0x44f`; reader `0x1420f6360`, creation `0x1420f4f19`). With 2 or 3 the client stands still for an action without an enemy as the target (`0x1422211f7`; `PlayerInputPoe2.cs`). Not seen live |
| `0x205` | `0x220` | Cs205 | u8 route, u32, u32 | `0x14046d3c0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x206` | `0x221` | Cs206 | u8 route, u32, u32 | `0x140456f10` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x208` | `0x223` | Cs208 | u8 route, u32, u32 | `0x14048bde0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x20b` | `0x226` | Shop0x20b | u8 route, u32 (shop window 0x1408b2be0) | `0x1408b2be0` | 2 | Ignored (wave 87) |
| `0x20d` | `0x228` | Shop0x20d | u8 route, u32 | `0x1408b2c60` | 2 | Ignored (wave 87) |
| `0x211` | `0x22c` | Shop0x211 | u8 route, u32 | `0x1408b2ce0` | 2 | Ignored (wave 87) |
| `0x213` | `0x22e` | Cs213 | route:u8 u32 nc(u8) | `0x1408b2d60` |  | Ignored (framed from the catalogue; no handler) |
| `0x215` | `0x230` | Cs215 | route:u8 u32 nc(u8) str | `0x1408b2e10` |  | Ignored (framed from the catalogue; no handler) |
| `0x217` | `0x232` | Cs217 | u8 route, u32, str | `0x1408b33a0` |  | Ignored (framed from the catalogue; no handler) |
| `0x219` | `0x234` | Cs219 | u8 route, u32, str, u8 | `0x1408b3470` |  | Ignored (framed from the catalogue; no handler) |
| `0x21b` | `0x236` | Cs21B | u8 route, u32, str, u8 | `0x1408b3220` |  | Ignored (framed from the catalogue; no handler) |
| `0x21d` | `0x238` | Cs21D | u8 route, u32, u64 | `0x1408b3310` |  | Ignored (framed from the catalogue; no handler) |
| `0x221` | `0x23c` | LoadingDone | u8 route | `0x14101be30` (1.0.1, wire `0x23c`: `0x1411ea420`, asked every frame at `0x1411ddcc7`) | 142 | Sent once, in the frame in which the client takes the loading screen's state off (`0x1417d4910`) and shows the area. Handled: from then on the monsters wait for the player's first act (`HoldMonsters`) |
| `0x224` | `0x23f` | Cs224 | u8 route, u32 | `0x14080ea60` |  | Ignored (framed from the catalogue; no handler) |
| `0x225` | `0x240` | ShopListsRequest | u8 route, u8 | `0x1406a1c60` (+7) | 7 | Handled (wave 56) |
| `0x22a` | `0x245` | Cs22A | u8 route, u8 | `0x140ea7d70` |  | Ignored (framed from the catalogue; no handler) |
| `0x22b` | `0x246` | Cs22B | u8 route, u8 | `0x140ea7e20` |  | Ignored (framed from the catalogue; no handler) |
| `0x22c` | `0x247` | PickCosmetic | u8 route, u8, u32, u8 | `0x140ea4bd0` (+3) | 1 | Handled (wave 56) |
| `0x22d` | `0x248` | Cs22D | u8 route, u32, u32 | `0x140ea70e0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x22e` | `0x249` | Cs22E | u8 route, u32, u8 | `0x140ea7150` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x22f` | `0x24a` | Cs22F | u8 route, u32 | `0x140ea7520` |  | Ignored (framed from the catalogue; no handler) |
| `0x230` | `0x24b` | Cs230 | u8 route, u8, u8 | `0x140ea7740` |  | Ignored (framed from the catalogue; no handler) |
| `0x231` | `0x24c` | Cs231 | u8 route, u32, u8 | `0x140ea77b0` |  | Ignored (framed from the catalogue; no handler) |
| `0x23a` | `0x256` | MysteryBoxOpen | u8 route, u32 | `0x140920a10` (+2) | 1 | Handled (wave 58) |
| `0x23b` | `0x257` | Cs23B | u8 route, u32, u32, u32, u32, u32 | `0x140465580` |  | Ignored (framed from the catalogue; no handler) |
| `0x23c` | `0x258` | Cs23C | u8 route, u32, u32, u32, wstr8 | `0x142126730` |  | Ignored (framed from the catalogue; no handler) |
| `0x23d` | `0x259` | TutorialDone | u8 route, u8 code | `0x14016ff10` (+35) | 109 | Handled |
| `0x23e` | `0x25b` | Cs23E | u8 route, u32 | `0x140da9690` |  | Ignored (framed from the catalogue; no handler) |
| `0x240` | `0x25d` | Cs240 | u8 route, u32, u8 | `0x142126810` |  | Ignored (framed from the catalogue; no handler) |
| `0x241` | `0x25e` | Cs241 | u8 route, u32 | `0x14093d9a0` |  | Ignored (framed from the catalogue; no handler) |
| `0x244` | `0x261` | Cs244 | route:u8 u16 u16 u8 n16(u32 u16 u16 u16 u8) | `0x142105460` |  | Ignored (framed from the catalogue; no handler) |
| `0x247` | `0x264` | Cs247 | u8 route, u8, u32 | `0x140ea2120` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x248` | `0x266` | Cs248 | u8 route, u32 | `0x140ea7f50` |  | Ignored (framed from the catalogue; no handler) |
| `0x249` | `0x267` | Cs249 | u8 route, u32 | `0x140d85580` |  | Ignored (framed from the catalogue; no handler) |
| `0x24b` | `0x269` | Cs24B | u8 route, u32 | `0x140d56f80` |  | Ignored (framed from the catalogue; no handler) |
| `0x24c` | `0x26a` | Cs24C | u8 route, u32, u32, u32 | `0x140d56be0` |  | Ignored (framed from the catalogue; no handler) |
| `0x24d` | `0x26b` | Cs24D | u8 route, u32, u32 | `0x140e1c2c0` |  | Ignored (framed from the catalogue; no handler) |
| `0x24e` | `0x26c` | Cs24E | u8 route, u32 | `0x140e1c2c0` |  | Ignored (framed from the catalogue; no handler) |
| `0x258` | `0x278` | Cs258 | u8 route | `0x14050b4b0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x259` | `0x279` | Cs259 | u8 route | `0x1404b8b10` |  | Ignored (framed from the catalogue; no handler) |
| `0x25a` | `0x27a` | Cs25A | u8 route | `0x1404f7560` |  | Ignored (framed from the catalogue; no handler) |
| `0x25b` | `0x27b` | Cs25B | u8 route, u8, u8, u8 | `0x140d6d1c0` |  | Ignored (framed from the catalogue; no handler) |
| `0x25c` | `0x27c` | Cs25C | u8 route, u8, u8, u8 | `0x140d6d1c0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x25d` | `0x27d` | Cs25D | u8 route, u8 | `0x140d6d5f0` |  | Ignored (framed from the catalogue; no handler) |
| `0x25e` | `0x27e` | Cs25E | u8 route | `0x140fabac0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x25f` | `0x27f` | Cs25F | u8 route, u8 | `0x140d72390` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x269` | `0x289` | Cs269 | u8 route, u16 | `0x1404dffa0` |  | Ignored (framed from the catalogue; no handler) |
| `0x26a` | `0x28a` | Cs26A | u8 route, u8, u8 | `0x1404dffa0` |  | Ignored (framed from the catalogue; no handler) |
| `0x273` | `0x293` | Cs273 | u8 route | `0x1404dfcb0` |  | Ignored (framed from the catalogue; no handler) |
| `0x278` | `0x298` | WellReveal | u8 route (1.0 wire `0x298`) | `0x140db7f60` |  | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x279` | `0x299` | WellReroll | u8 route (1.0 wire `0x299`) | `0x140db82b0` |  | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x27b` | `0x29b` | WellChoose | u8 route, u8 option (1.0 wire `0x29b`) | `0x140db80e0` |  | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x280` | `0x2a0` | Cs280 | u8 route | `0x142126a60` |  | Ignored (framed from the catalogue; no handler) |
| `0x288` | `0x2a8` | Cs288 | u8 route, u16 | `0x140d53550` |  | Ignored (framed from the catalogue; no handler) |
| `0x289` | `0x2a9` | Cs289 | u8 route, u16 | `0x140d4f1e0` |  | Ignored (framed from the catalogue; no handler) |
| `0x294` | `0x2b4` | Cs294 | u8 route | `0x14018faf0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x299` | `0x2b9` | Cs299 | u8 route, u32, u32 | `0x140e35430` |  | Ignored (framed from the catalogue; no handler) |
| `0x29f` | `0x2bf` | Instil | u8 route, u32 0 (1.0 wire `0x2bf`) | `0x1404aa390` |  | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x2a2` | `0x2c2` | Cs2A2 | route:u8 u32 n16(u32) | `0x140d9e380` |  | Ignored (framed from the catalogue; no handler) |
| `0x2a7` | `0x2c7` | Cs2A7 | u8 route, u32 | `0x140e3d050` |  | Ignored (framed from the catalogue; no handler) |
| `0x2aa` | `0x2ca` | Cs2AA | u8 route, u32 | `0x140e3cfe0` |  | Ignored (framed from the catalogue; no handler) |
| `0x2af` | `0x2cf` | Cs2AF | u8 route, u32 | `0x140e44f40` |  | Ignored (framed from the catalogue; no handler) |
| `0x2b5` | `0x2d5` | Cs2B5 | u8 route, wstr, wstr | `0x140704220` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x2b6` | `0x2d6` | Cs2B6 | u8 route, str, str | `0x142107d20` |  | Ignored (framed from the catalogue; no handler) |
| `0x2b8` | `0x2d8` | Cs2B8 | u8 route, u32, u32, u32 | `0x140480420` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x2b9` | `0x2d9` | Cs2B9 | u8 route, u32 | `0x14051dcd0` |  | Ignored (framed from the catalogue; no handler) |
| `0x2c3` | `0x2e4` | Cs2C3 | u8 route, u32, u8 | `0x140e2e880` (+2) |  | Ignored (framed from the catalogue; no handler) |
| `0x2c4` | `0x2e5` | Cs2C4 | route:u8 n8(u8) n8(u8) u8 u8 | `0x142125b50` |  | Ignored (framed from the catalogue; no handler) |
| `0x2c9` | `0x2ea` | Cs2C9 | u8 route, u32, u16 | `0x142126dd0` |  | Ignored (framed from the catalogue; no handler) |
| `0x2cd` | `0x2ee` | ThreeToOneConfirm | u8 route: the Forgemaster's Bench's button (1.0 wire `0x2ee`) | `0x140df9320` |  | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x2d0` | `0x2f1` | ForeseeByType | u8 route, u16 number, u32 currency type, u32 inventory, u16 x, u16 y, u32 target inventory, u32 target, u8 (1.0 wire `0x2f1`) | `0x14042e9d0` |  | Handled ([Hinekora's Lock](poe2-crafting-systems.md#hinekoras-lock)) |
| `0x2d5` | `0x2f6` | Cs2D5: the relic altar's choice | u8 route, u8 (1 = the Serpent Clan's relic, 0 = the Hyena Clan's) | `0x140e20790` |  | `ChooseRelic` (build 27491293: wire `0x2f6`, writer `0x141815010`; not seen live) |
| `0x2d6` | `0x2f7` | Cs2D6: the Goddess of Justice's choice | u8 route, u8 (1 = left, mana; 0 = right, life) | `0x140e10e70` (+2) |  | `ChooseJustice` (build 27491293: wire `0x2f7`, built at `0x140fac5d0`; not seen live) |
| `0x2d7` | `0x2f8` | Cs2D7 | u8 route | `0x140fcd750` |  | Ignored (framed from the catalogue; no handler) |
| `0x2d9` | `0x2fa` | Cs2D9 | u8 route, u8 | `0x1421248d0` |  | Ignored (framed from the catalogue; no handler) |
| `0x2da` | `0x2fb` | Cs2DA | u8 route, u8 | `0x1408f4c70` |  | Ignored (framed from the catalogue; no handler) |
| `0x2df` | `0x300` | Cs2DF | u8 route, u8, u32, u32, u32 | `0x140449810` |  | Ignored (framed from the catalogue; no handler) |
| `0x2e0` | `0x301` | SalesHistoryRequest | u8 route; sent by the Sales History panel's update `0x140c88eb0` once per session (stash manager +0x3eb0) | `0x140c88eb0` (1.0 wire `0x301`) | 1 | Handled (wave 110): the Sales History; answer: S→C 0x2e1 with new = 0 (sets +0x3eb1, fills the list) |
| `0x2e4` | `0x305` | WithdrawEarnings | u8 route, u32 currency HASH32, u32 amount, u8, u8 (the grid point, likely the cell) (1.0 wire `0x305`, `0x140e506f0`); sent by the Earnings page's lambda `0x140ce7570` | `0x140ce7570` |  | Handled (wave 110, `Game_POE2_EARNINGS`): into the main inventory, 0x2e2; answer: none (the server sends 0x2e2 again) |
| `0x2e6` | `0x307` | InputToggle | u8 route, u8 on (input state +0x420) | `0x140172a80` | 16 | Handled (the dodge roll's key: sent before the roll's `0x1a5` and after its `0x1ac`; its release ends the sprint's hold, `InstanceSessionPoe2.Sprint.cs`) |
| `0x2e8` | `0x309` | SprintContinuesWithMove | u8 route, u8 on (option "sprint_continues_with_move_input") | `0x141016430` (+1) | 143 | Recorded (wave 87: a released dodge key keeps a sprint while walking) |
| `0x2e9` | `0x30a` | Cs2E9 | u8 route, u32, u16 | `0x140c3cbb0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x2ea` | `0x30b` | Cs2EA | u8 route, u8, u16 | `0x140c3c9b0` |  | Ignored (framed from the catalogue; no handler) |
| `0x2ef` | `0x310` | Cs2EF | u8 route, u32, wstr, u16, u16 | `0x140d02e90` |  | Ignored (framed from the catalogue; no handler) |
| `0x2f0` | `0x311` | EndgamePinSelectOther | u8 route, i32 x, i32 y (an Atlas pin's Location; SelectEndGamePin mode `+0x621`: the Archon of Corruption's map, sent on the account session's connection) | `0x140b96790` |  | Ignored (framed from the catalogue; no handler) (wave 105) |
| `0x301` | `0x325` | Cs304 | u8 route, u32, u16, str | `0x142137f80` |  | Ignored (framed from the catalogue; no handler) |
| `0x303` | `0x327` | AtlasBlocksRequest | route:u8 n8(u32): on 1.0 (wire `0x327`, writer `0x14216df70`) u8 route, u8 n, n × (i16 x, i16 y, raw): the Atlas blocks to send, on the account session's connection | `0x142108110` |  | Ignored (framed from the catalogue; no handler; WORLD-10: decoded statically) |
| `0x310` | `0x338` | Cs313 | u8 route, u16, str | `0x14215c790` |  | Ignored (framed from the catalogue; no handler) |
| `0x31a` | `0x348` | Cs31D | u8 route, u32, u8 | `0x140a6f0c0` |  | Ignored (framed from the catalogue; no handler) |
| `0x31c` | `0x34a` | CrossplaySetting | u8 route, u8 allowed (option "crossplay_disabled", negated) | `0x14101c320` |  | Ignored (wave 87) |
| `0x31e` | `0x34c` | ClientErrorReport | u8 route, u16 n, n ASCII ("Buffer Underflow") | `0x1401102b0` | 5 | Handled (wave 87: logged) |
| `0x323` | `0x351` | ChooseTalismanForm | u8 route, u8 weapon set, u8 CharacterShapeShiftBasicSkills row; wire `0x351` on 1.0.1 (`0x14250e620`), the bear, wolf and wyvern buttons of a weapon set | `0x1421247b0` |  | Handled (the talisman's basic attack; saved) |
| `0x338` | `0x366` | Cs33B | u8 route | `0x1406574e0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x33a` | `0x368` | Cs33D | u8 route, u32, u32, u32, u32 | `0x14211c800` |  | Ignored (framed from the catalogue; no handler) |
| `0x33b` | `0x369` | Cs33E | u8 route, u32 | `0x1403314b0` (+2) |  | Ignored (framed from the catalogue; no handler) |
| `0x33d` | `0x36b` | Cs340 | u8 route, u32, u8, u8, u8, u8, u8 | `0x1402fbbe0` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x340` | `0x36e` | Cs343 | u8 route, u32, u32 | `0x14030ef90` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x341` | `0x36f` | Cs344 | u8 route, u32 | `0x14030ef90` (+3) |  | Ignored (framed from the catalogue; no handler) |
| `0x346` | `0x374` | Cs349 | u8 route, u32 | `0x140310e00` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x351` | `0x381` | CheckpointListRequest | u8 route | `0x140f28e30` | 286 | Handled: answered with the checkpoint list, S→C wire `0x355` (wave 86 follow-up) |
| `0x353` | `0x383` | CheckpointTravel | u8 route, u8 the area map node's number (0 the waypoint, checkpoints 1 and up) | `0x140d05970` |  | Handled: travel beside it (wave 86 follow-up, not seen live) |
| `0x355` | `0x385` | Leaving | u8 route, u16 BE n, n bytes: u16 6 and the 0x360-byte client report (struct `0x1411ece60`; writer slot 1 `0x141f56400`); 871 bytes live | `0x14212f340` | 96 | Handled (framed whole by wave 108; the report is not read) |
| `0x356` | `0x386` | Cs359 | u8 route | `0x140110480` |  | Ignored (framed from the catalogue; no handler) |
| `0x357` | `0x387` | AreaReady | u8 route | `0x140ba82e0` | 143 | Ignored (on entering) |
| `0x359` | `0x38a` | Cs35C | u8 route, u32, u32, u8, str8 | `0x1421082c0` |  | Ignored (framed from the catalogue; no handler) |
| `0x35a` | `0x38b` | Cs35D | u8 route, u32, u32 | `0x14025d830` |  | Ignored (framed from the catalogue; no handler) |
| `0x35b` | `0x38c` | EndgameBlockAction | u8 route, u64 0, u8 index (WorldMapEndgamePage::CreateBlockUIElements lambda_10 `0x140bf9340`; 0x10 without a choice) | `0x140bf9340` (+3) |  | Ignored (framed from the catalogue; no handler) (wave 105) |
| `0x35f` | `0x390` | ShopEventLog | u8 route, u16 BE n, n event bytes (the shop's buttons append one byte each; event `0x28` sends; writer slot 1 `0x141f56bd0`) | `0x1406f57b0` | 3 | Ignored (wave 108: framed; the builder waits for nothing) |
| `0x361` | `0x392` | AllocateGenesisPassive | u8 route, u16 BE node, u16 BE chosen option or 0 (class `0x1434fc540`, as `0x46`; the apply loop's mode 2, the Genesis Tree, route `+0x181`) | `0x1409a5390` |  | Framed (wave 93), read and logged (wave 101) |
| `0x362` | `0x393` | RefundGenesisPassive | u8 route, u16 BE node (class `0x1434fb5e8`, as `0x47`; mode 2, a refund) | `0x1409a5390` |  | Framed (wave 93), read and logged (wave 101) |
| `0x364` | `0x395` | Cs367 | u8 route, u32, u32 | `0x14043cc80` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x365` | `0x396` | EndgamePinSelect | u8 route, i32 x, i32 y (an Atlas pin's Location; SelectEndGamePin mode `+0x620`: Delirium's map) | `0x140b96790` |  | Ignored (framed from the catalogue; no handler) (wave 105) |
| `0x36a` | `0x39b` | Cs36D | u8 route, u32, u8 | `0x140fce010` (+1) |  | Ignored (framed from the catalogue; no handler) |
| `0x36e` | `0x3a0` | CloseUi | u8 route, u8 the `0x98` kind of the window closed (`0x47` the Salvage Bench, `1` the stash, `2` the guild stash: on 1.0 the panel `0x140a54950` takes them from its table `0x143590238`, static; writer `0x1415ecae0`) | `0x140de1090` (+1) |  | Framed at 4 bytes; handled (`Game_POE2_BENCHES`, on by default on 1.0; wave 106; `CloseUiId` is code `0x36e`) |

### What 1.0 adds and changes

The wire ids here are 1.0.1's, the layouts and addresses Steam build 27491293's (static, from the client's writers, catalogued in
`Poe2ClientLayouts.g.cs`; ids sent from a function that builds several messages may be missing). Every other id keeps the
layout of the table above.

- **Longer on 1.0.** `0x5f` CutGem (wire `0x6a`): route, u32 gem, u32 inventory, u32 item, u32 × 3, u8 × 2, 29 bytes (writer
  `0x142160260`). `0x247` (wire `0x264`): route, u8 × 2, u32, 9 bytes (`0x1421678e0`). `0x35f` ShopEventLog (wire `0x390`):
  route, u16 n, n × (u8, u16 m, m × (wstr, wstr)) (`0x14216f010`).
- **`0x61` CutGemAlt (wire `0x6c`)** is how the 1.0 window cuts every support gem (window mode `+0x448` = 1, `0x140b8de05`):
  sent at `0x140b8e092` with no skill gem chosen (0, 0) and at `0x140b8dfc7` with one. Skill and spirit gems go with `0x5f`,
  whose last two u8 are `0xff` when absent (builder `0x1424f8bb0`). With a skill gem the support goes into the socket of
  the last u8 (the first empty one for `0xff`) by the rules of a held support. The window names the socket of a support of
  the same family and a lower SkillGems Tier when there is one (`0x140f62af0`); the server refuses that, as a full socket:
  what becomes of the lower support is not known.
- **The slot of `0x5f`:** its u32 × 3 are the inventory, x and y of the empty skill slot the window was opened from
  (`0x140b8a6a0`), 0 from the bag. The gem goes into that slot; a taken one is refused. New gems go into slots 0 to 8 only,
  which are every character's (`0x1422a49a0`); 9 to 14 need something the server does not send.
- **What an uncut gem cuts:** the window sorts by SkillGems byte `+0xf8` (schema `_33`), not by GemType
  (`0x140b8f3f0`; `gem_kind()` in `gems.py`), and offers a gem from its CraftingLevel up (`0x140b9606a`). An uncut gem raises
  (`0x60`) a gem of its own kind, spirit gems too. The client asks for a raise only when the character meets the raised
  gem's level and attributes (`0x140538e90`); the server does not check them.
- **`0xa9` Buy (wire `0xb6`)** is unchanged. Seen live 2026-12-20: `00B6 00 00010001 00000001 01 00 00 00 00`. It also picks a
  quest reward: the open offer is tried first, then the shop. After the cell: u8 tab of the window, u8 flags, compact count, as
  `0xab` has them; the cursor keeps tab and count from the click that picked the line up (`0x14051bfe5`, sender `0x1405119d0`).
- **`0xab` BuyQuantity (wire `0xb8`)**, a Ctrl + click on a shop line: route, u32 item, u32 inventory (the player's first), u8 tab
  of the window, u8 flags (bits 0 and 1), compact count, u16 request sequence, low byte first (writer `0x1421643f0`, builder
  `0x1424f9290`). The handler `0x14051c980` takes the tab from the grid's `+0x7a8` and the count from `[rsp+0x70]`: 0, or
  with Shift held a full stack of the item, no more than the line holds (unless the price record's `+4` is set; the server
  never sets it). With a one-byte count it is as long as Buy, so it has its own reader and one
  that does not parse exactly is logged in hex and buys nothing. The count is of items; 0 buys the line as it is. `0x14051d590`
  reckons what n of a line cost (the line's price / its stack × n, rounded up, at least 1; `Poe2Shops.PriceOf`). Gold below
  the price of the whole line ends the purchase and nothing is sent (`0x14051d9ec`); n is lowered to what the gold pays for
  (`0x14051d9f8`) only when it is more than the line holds. So a Buyback stack is only ever asked for whole, and the server
  refuses a part of one.
  Static, not seen live.

| Code id | Wire id | Name | Layout after the id | Builder (first) | Live | Status |
|---|---|---|---|---|---|---|
| - | `0x9d` | Forgemark | u8 route, then u32 each: the used item's inventory and id, the target's inventory and id, the modifier's index | | | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x94` | `0xa0` | Cs0A0 | route:u8 u32 u32 u16 u16 u8 u32 u32 | | | Ignored (framed from the catalogue; no handler) |
| `0x9e` | `0xaa` | Cs0AA | route:u8 u64 | | | Ignored (framed from the catalogue; no handler) |
| `0xa2` | `0xae` | Cs0AE | route:u8 u32 u32 | | | Ignored (framed from the catalogue; no handler) |
| `0xbe` | `0xcb` | Cs0CB | route:u8 str str | | | Ignored (framed from the catalogue; no handler) |
| `0xc3` | `0xd0` | Cs0D0 | route:u8 wstr u32 | | | Ignored (framed from the catalogue; no handler) |
| `0x111` | `0x11f` | Cs11F | route:u8 u32 u8 | | | Ignored (framed from the catalogue; no handler) |
| - | `0x121` | CtrlClickLeagueBench | u8 route, u32 item, u8 from the expanded inventory, u8 from the bench | | | Handled ([crafting systems](poe2-crafting-systems.md)) |
| - | `0x122` | CtrlClickGemReshaping | u8 route, u32 item, u8 from the expanded inventory, u8 from the window | | | Handled ([crafting systems](poe2-crafting-systems.md)) |
| - | `0x123` | Cs123 | route:u8 u32 u8 u8 | | | Ignored (framed from the catalogue; no handler) |
| - | `0x124` | Cs124 | route:u8 u32 | | | Ignored (framed from the catalogue; no handler) |
| `0x113` | `0x125` | CtrlClickWell | u8 route, u32 item, u8 from the main inventory | | | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x120` | `0x132` | Cs132 | route:u8 u32 u32 u8 | | | Ignored (framed from the catalogue; no handler) |
| - | `0x211` | Cs211 | route:u8 u32 | | | Ignored (framed from the catalogue; no handler) |
| - | `0x219` | Cs219 | route:u8 | | | Ignored (framed from the catalogue; no handler) |
| - | `0x25a` | Cs25A | route:u8 u8 | | | Ignored (framed from the catalogue; no handler) |
| - | `0x265` | Cs265 | route:u8 u16 u8 | | | Ignored (framed from the catalogue; no handler) |
| - | `0x26d` | LeagueReforge | u8 route | | | Handled ([crafting systems](poe2-crafting-systems.md)) |
| - | `0x26e` | GemReshape | u8 route | | | Handled ([crafting systems](poe2-crafting-systems.md)) |
| `0x2bd` | `0x2de` | Cs2DE | route:u8 u32 | | | Ignored (framed from the catalogue; no handler) |
| `0x2ce` | `0x2ef` | Foresee | u8 route, u16 number, u32 inventory, u32 currency, u32 target inventory, u32 target | | | Handled ([Hinekora's Lock](poe2-crafting-systems.md#hinekoras-lock)) |
| `0x2cf` | `0x2f0` | ForeseeWithTwo | u8 route, u16 number, twice u32 inventory, u32 item, then u32 target inventory, u32 target | | | Only for the Awakener's Orb, which this server does not have: answered with an error |
| - | `0x312` | Cs2F1 | route:u8 u32 | | | Ignored (framed from the catalogue; no handler) |
| - | `0x388` | Cs387 | route:u8 | | | Ignored (framed from the catalogue; no handler) |

## The S→C side: the server's messages against the client's readers (wave 93)

Every S→C message the PoE2 server builds was compared with its reader on build 26744644: the main factory
`0x142180510` (dword table `0x14218320c`) and the world factory `0x142197070`; raw read `0x1421a82d0`, object header
`0x141f5a300` (u32 object, u32 cause, u8 phase, u16 step: when in the frame it acts, [Act 1 bosses](poe2-act1-bosses.md)), compact unsigned `0x1408746f0`, compact signed `0x141d09160`, wstr `0x141d08540`.
Wire ids are the code's from `0x2f1` up plus 3. No layout mismatch was found.

| Wire | Code | Reader | Checked |
|---|---|---|---|
| `0x24`, `0x5a`, `0x6b`, `0x6d`, `0x98`, `0xff`, `0x141`, `0x14a`, `0x229`, `0x239`, `0x242`, `0x2db`, `0x2f4` | same, `0x2f1` | fixed shapes | reads match |
| `0xe8` | same | `0x141f4ea90` → `0x141f5be10`: u8 route, u8 kind, u16 BE tab, u32 BE inventory (stash manager pre-filter `0x1420fd9b0` case `0x1420fda20`: PoE1's tab loaded `0xc8`) | match; sent for a sub-stash record's request ("Special stash tabs") |
| `0xdf` | same | `0x140ca8880` → `0x1425bb0f0`: flags bit 3 adds a raw u64 (the sub-stash key, inventory +0x158), bit 4 four u32 | match (key sent for sub-stash inventories) |
| `0x166`–`0x16c` | same | details `0x141f44b60` (3 wstr, u64, u16), member (wstr, u64, u8, u8) | match; `0x168` and `0x16c` live on 1.0 (PORTING-POE2.md, wave 60) |
| `0xd3` (1.0) | `0xc6` | `0x14253fc50` in build 27491293: the area's player list, where the client finds its own account name (layout: PORTING-POE2.md, wave 60) | match; live on 1.0, sent with guilds on |
| `0x64`, `0x1c8`, `0x1cd`, `0x1cf`, `0x1d3`, `0x1d5`, `0x1dd`, `0x1e0`, `0x1fc`, `0x1fe`, `0xa3` | same | world readers | match |
| `0x1eb` / `0x1ec` | same | `0x141f7a960` / `0x141f7af10` | flag order 0, 1, 7, 2, 3, 4, 5 matches; the trailing u32 list is the row's Implementation data, which the client indexes without a bound check (ContagionDebuff reads 8: an empty list crashed the client). `0x1ec` is the Buffs component's removal (`0x141dc2990` case `0x141dc2a8e`), an unknown instance is ignored. PORTING-POE2.md "Contagion crash" |
| `0x327` | `0x324` | `0x141f79f90`: u8, 3 × (u8, u8, wstr) | match |
| `0x2fa` / `0x2fc` / `0x2fd` | `0x2f7` / `0x2f9` / `0x2fa` | header + u32 + compact blob / compact length + bytes / header | match |
| `0xb2` | same | `0x142165270` (vtable `0x143521b48`; dispatcher case `0x1421337c2`, handler `0x142141b30`): u8, u8 flags, u8, u8, u32 device, u16, u8, u8, u8 n, n × (u32 portal, u16 area; if area: u16 variation, u8, u8, u8, wstr owner, u16-length string) | added with the town portal (PoE1's `0x8f`); not seen live |
| `0x1e4` | same | `0x141f7b0a0` (world, vtable `0x1435229d8`; handler `0x142143b00` case `0x142145509`): object header, u8 flags (bit 0 opened, bits 1, 2 → Chest `+0x169`, `+0x16b`), u8 → Chest `+0x16e`, u32 opener object. The opened bit turning on calls the Chest's vtable `+0xe8` (ClientChest `0x1416f0940`) with the opener: the open clip plays | added for the chest and breakable opening (PORTING-POE2.md wave 68, "The opening is S→C `0x1e4`"); not seen live |
| `0x1f2` | same | `0x1421962c0` (world, vtable `0x143522cd8`): object header, u16 NPCs row (speaker), u16 NPCTextAudio row, u32 delay ms, u8 mode, u8 interrupt, u32 bone hash | added with the barks (below); not seen live |
| `0x2ba` | same | `0x141f5a780` (world, class 0x68, vtable `0x143522a78`; handler `0x142143b00` case `0x1421444fb` → `0x141d885f0`): object header (unused by the case), u8 target kind (1: compact unsigned entity id; 3, 4, 8, 9 other forms), u32 BE Function name hash (`0x14010bf70`: MurmurHash2 over UTF-16LE), u8 argument mask (arg1…arg8), per set bit u8 count, u8 type (1: count × u32 BE entity ids; 0xb: count × i32 BE; other types by `0x1434fc7a0`) | added: a client Function's call, the server's `CallOnClient` (poe2-npcs.md, "The server's call of a client Function"); not seen live |
| `0x301` | `0x2fe` | `0x141f7b4c0` (world, class 0x38, vtable `0x1435227f8`; handler case `0x142145937` → `0x141e7fa60`): object header, compact length, bytes: u8 n, n × (u32 LE name hash, u8, u8 count, u8 type, value; 0xb is count × i32 LE; 1 (read by `0x141e8d110` itself) is count × u32 LE entity ids, an id the client does not have yet resolved when its object arrives (`0x141e81850`); count 0 removes the variable) | added: an object's GEAL variables (`this.x`, and an unprefixed name: lookup `0x142202c80`); integers for Count Geonor's rolls, an object for the fallen Hooded One's `controller` (2026-12-04); not seen live |
| `0x322` (1.0.1) | `0x2fe`, the message of the row above | `0x1424832d0` (1.0.1, world factory `0x142586090`, class 0x38, vtable `0x143ae2d78`, shared with `0x31d`, `0x320` and `0x321`; handler `0x142531fb0` case `0x142533fb4` → `0x1421ae3f0`): the layout above | the same message, read again on 1.0.1: its wire id has not moved since 1.0. Contagion's wisps use it too |
| `0x323` (1.0.1) | `0x2ff` | `0x142483390` (1.0.1, class 0x40, vtable `0x143ae2f78`; handler case `0x1425336c0` → the object's task list `0x1421bf860`): object header, u16 BE GameObjectTasks HASH16, u16 BE length (not compact), the task's own bytes. AddEffectPack (`0x2d87`, `0x141b28f70`): u8 flags, by flag u32 LE MiscEffectPacks row + 1 (1), f32 delay (8), f32 duration (2), f32 elapsed (4) . SkillRequirementIcon (`0x090e`): no bytes | starts a client task on an object, here an effect pack; Contagion's wisps. The official server starts SkillRequirementIcon on every object at its first hit (28 December 2026, 1.0.1: 1,712 objects, 1,484 in the frame of their first life message; in a death's frame when one hit kills). The client's class (`0x1421322e0`, vtable `0x143ad8120`) does nothing with it: all its handlers are the empty `0x140133020`, and no code was found that looks it up. Not sent |
| `0x2e5` | same | `0x14217aff0` (instance factory `0x142180510`, class 0x20, vtable `0x143521528`): u8 route, u16 BE vendor event (NPCVendorDialogueConditions `_5`), u32 BE NPC object | added with the vendor lines (below); not seen live |
| `0x146` (1.0) | `0x134` | `0x142545cc0` (1.0, class `0x143ac7148`, writer `0x14216ac20`, dispatcher case `0x14250bec8`): u8 route, u8 (session `+0x2305`), u32 (`+0x2970`; a callback instead once in the world), u8 MiniQuestStates row (`+0x2328`), the scene a town takes at its next quest flag change; the one it is entered in is `0x1e`'s byte after the level (`+0x29`) | added with the caravan's side ramp (on unless `Game_POE2_TOWN_SCENE=0`): sent before the local player, with the first two fields at their initial 0 because their meaning was not found; accepted live, where it does not lower the ramp on entering; seen in our lab on 2026-12-27 |

`0x2f4` / `0x2f5` (wire `0x2f7` / `0x2f8`, the lockstep frames): `0x2f5` sets world `+0x124` when it is read (intake
`0x1421439a0` → world vtable `+0x178` = `0x140b2afc0`); each `0x2f4` queues a frame with the `+0x124` of that moment, so
frames may differ in length; the client runs a frame once its accumulator covers that frame's length, applying its
messages at its start (`0x14213fac0` → `0x14213fec0`). The Gateway's frames and the measured waits are in
[poe2-hit-latency.md](poe2-hit-latency.md).

`0x1cb` (a new aim for the action in progress, "held retarget" in PORTING-POE2.md): reader `0x141f789d0` (vtable
`0x1434fe530`): object header, u16 action sequence, i32 x, i32 y (absolute cell), big-endian. The Actor handler's case
`0x142159d80` needs a negative sequence (or an actor that is not predicted), a re-aimable action (`0x141e69620`) and the
action's `+0x122` equal to the sequence (the `0x1c8` u16, `0xffff` from this server). It then calls the Actor's vtable
`+0x128` (`0x141e69710`), which the client's own re-aim outside lockstep also reaches (Player `+0x110`, `0x141de1cd0`).
The action drops its target object (`0x141988680` with null, unless its `+0x240`) and gets the cell through its vtable `+0x128`, a no-op in 1,173 of the 1,213 action vtables: an ordinary attack or spell then aims at its `0x1c8` cell, not at the new one ("Held retarget", why it is worse). The message carries
no object. The server sends it after a held `0x1aa` / `0x1a7` onto another monster, behind `Game_POE2_HELD_RETARGET=1`
(off by default). It cannot move the target highlight: the outline (Targetable `0x1417e96e0` on, `0x1417e9b00` off) is
switched only by input code, from the input target selector's `+0xa8` (SetTarget `0x1401a3510` → selector vtable
`+0x168` `0x1401a55f0`); no server message sets the selector. A held skill's next target reaches the client as the
next action's `0x1c8` object, which the hold already sends ("Held retarget", second pass).

`0x1c8`'s from-cell (compact x, y at `+0x2c`) is a position, not a hint ("Held skill and a direction move" in
PORTING-POE2.md). With sequence `0xffff` the Actor handler (case `0x14215949a`, `0x14215953e` on) builds the action and
calls StartAction `0x141e4d4d0`, which stores the cell at Actor `+0x3bc` (`0x141e4dc1d`) and the action in the queued
slot `+0x248`. When the queue promotes it (`0x141e50030`), a lockstep client (network mode 2) is put at that cell whenever
it differs (`0x141e5008e`–`0x141e50144`, `0x141de8e70`); mode 1 only from 46 cells (`0x844` squared). A cell of
`0x80000000` skips it, which only the Actor's creation blob uses (`0x142157e8a`); the same cell also becomes the action's
`+0x180`, so this server does not send it. No flag of the message keeps the current position. The queued slot does not
hold a `0x1c8`'s action: the case marks it `0x8000` (`+0x142`), the queue's test `0x141e4e340` passes that flag at once
(`0x141e4e3ed`), and the pass ends the current action and promotes the new one (live: 1,466 of 1,466 became current at
once). Build 27643583 no longer marks it: it takes the message's own flags (`0x142547247`, test `0x14221e469`), so the server
sends `0x8000` with the player's actions (`Game_POE2_ACTIONS_AT_ONCE`). The client asks whether the player can pay
(`0x141c24f50`) only after it has read the whole frame of the `0x1c8`, and drops the action without a word when she cannot
(`0x1422202da`). So a use's cost is told in the frame after the one with its action: in the same frame, the last use the mana
paid for hit and cost, but was not played. Glory that an action spends follows the same rule. The client's own queue rule (lock_cancelling windows, the same skill waiting, the 400 ms
`action_allowed_queue_time_override_ms`) is the server's to apply before it sends the `0x1c8` ("The action queue" in
PORTING-POE2.md). The sequence path
(`>= 0` with a predicted actor) only corrects from 92 cells (`0x2110` squared) and starts nothing.

The `0x1c8`'s u32 skill (`+0x34`) must be a skill of the Actor's manager (vtable `+0x168`, sorted list `+0x148`,
searched by the skill's u32 `+0x40` at `0x14215954d`–`0x142159651`); an unknown id builds no action and the message
is dropped silently. A **basic action** (an `.ot` `basic_action`, e.g. Character.ot's Move, Interaction,
BasicTownPortal) is such a skill from the Actor's type, with **id = ActionTypes HASH16 | `0x20000000`** (the ClientActor
constructor `0x142156ad0` → `0x142198dc0`, `bts r15d, 0x1d` at `0x142198f68`; action u16 `+0x44` = HASH16): Interaction
`0x2000C266` (the client's own `0x1a5`), BasicTownPortal `0x20009759`, Emerge `0x20004101`, ChangeToStance2
`0x200016c4`. PoE1's `HASH16 & 0x3fff` names nothing here (the town portal's first `0x1c8` with `0x1759` played no
cast, live 2026-11-30). No skill-list entry is needed for them.

The dodge roll plays only from this `0x1c8` too (skill `0x103`, the target cell the client's aim, "Dodge roll" in
PORTING-POE2.md). Its action (DodgeRoll `0xed4c`, vtable `0x14343d450`) rolls max(distance, 10) cells, the distance
`dodge_roll_travel_distance` (`0x57fa`, from the skill record) × √(1 + `movement_velocity_+permyriad` / 10000)
(`0x141ab6890`), towards the target cell, or along the Actor's direction walk when it has one (`0x141b9a610`); with
no travel distance it does not move (`0x141b9abc4`). Its own queue time is 100 ms (its
`action_allowed_queue_time_override_ms`).

The pools of `0x1cf` (handler `0x141d9c120`): 0 life `+0x1a8`, 1 mana `+0x200`, 2 energy shield `+0x240`, 3 `+0x298`,
4 `+0x2e0`, 5 `+0x330`; the constructor `0x141d93aa0` ties `+0x1a8` / `+0x200` / `+0x240` to the stats
`life_` / `mana_` / `energy_shield_recovery_per_minute`, so mana is pool 1. Those numbers are an earlier
build's; 1.0 (handler `0x1421f11f0`, a jump table) has 3 rage `+0x298`, **4 Runic Ward `+0x330`**, 5 divinity `+0x380`,
6 `+0x2e0`. In the entity record the Life component's pools come in the order life, mana, energy shield, rage, `+0x2e0`, Runic
Ward, divinity (reader `0x1421edba0`; rage and `+0x2e0` 14 bytes, the others 18).

**Damage over time on the life bar** (1.0.1, read in the client; the drain seen there on 2026-12-25). The Life component's tick (`0x1421f6f00`,
not run in a pause) calls the life pool's frame `0x1421f85a0`: each of these stats of the object × dt / 60 comes off the
life, its value as sent by `0x1d3`:

| key | stat | reason | at 0 |
| --- | --- | --- | --- |
| `0xc59` | `total_damage_taken_per_minute_to_life` | 1 | the client plays the death |
| `0x49c8` | `total_self_damage_taken_per_minute_to_life` | `0x15` | the same |
| `0x1b0d` | `virtual_life_degeneration_per_minute` | 5 | the same |
| `0xc5c` | `total_self_nonlethal_damage_taken_per_minute_to_life` | `0x15` | stops at 1 |
| `0x4d7f` | `life_lost_per_minute_nonlethal` | 5 | stops at 1 (`0x1421f7c2a`) |

The server sends the last (1.0.0: `0x4d7d`), so a death stays its own to tell. The pool keeps the part of a point as a
float at `+0x30`, negative while it drains (`0x1421f7b92`); `0x1cf`'s first u32 is stored there as it is (`0x1421f6b78`).
While the drain runs the server sends no `0x1cf` for the damage over time it deals; it sends one for a hit, a death, the
drain's end, and when the client's bar must have come apart from its own (`MonsterLifeUpdates`). A whole point left in that
fraction is not drawn until a drain runs, so the server keeps it above -1.

The bars over the monsters and at the top draw whole points and do not ease: both take `0x1421f9890`, the pool's int life
(`+0x38`) / int maximum (`+0x34`), when that int changes (mini bar: listener `0x1402a8280`, drawn at `0x1402ab550`; target:
`0x140480fb0` and `0x140485400`, drawn at `0x140485ba0`). The fraction at `+0x30` is not in it. So a monster of 20 life
falls 5 % at a time whatever is sent. The official game's bars were seen (2026-12-25) to fall in steps in low-level areas
too and evenly in high-level ones, where a point is under 1 % of the bar.

The last four bytes of `0x1cd` (reader `0x1419a3de0`, hit `+0x89..+0x8c`, read unless the hit is a miss) are the
heavy stun, freeze, electrocute and pin build-ups, each a small float (`0x141e47240`: e = byte >> 5,
m = byte & 31, (1 + m/32) × 2^(e−7), or m × 2^−11 for e = 0; `0xff` full), as a share of the target's base threshold
(wave 92). The server sends them with `Game_POE2_STUN_BAR=1` and zeros otherwise, as before; no other message sets
the stun bar.

**Knockback rides on `0x1cd`** (build 27491293, reader `0x141c3b670`). Flag `0x800` makes the hit handler (`0x14221ca64`)
push the target (`0x142223f50` → `0x14222f400`). Kind bit `0x04` adds a u16 speed percent (`+0x5a`) and `0x08` a u16
distance percent (`+0x5c`), after the four build-up bytes and before the stun time. The distance is 4 cells (or
`base_knockback_distance` / 100) × (1 + percent) × 22 / (14 + (pushiness / 10)²), along the hit's angle, in 1 / 9.375 s. The pushiness is the target's own (MonsterVarieties), and
the client finds no `base_knockback_distance` in the skill records it gets, so the server puts that distance into the percent.

**A swing that takes along whom it struck** (no message; 1.0.1 `0x141d6a337`): a damage pattern with `push_targets` moves everybody it has struck, a cell at a
time, for as long as they stand in what it has swept from its start to now: Left and Right across the line from the pattern's centre to them, Forward away from
the centre, a rectangle along its own way (`0x141d6c7f0`, `0x141d6b7d0`, `0x141d6bde0`, `0x142109490`). `push_distance_limit` is the most steps for one swing,
none: until they are out. It takes the attacker's pushiness + `pushiness_modifier` above theirs + 9, rock and bodies that do not give way end it, and a monster's
swing does it only in an area with the pushing bit (`+0xdc`), a player's everywhere. Each step comes from the cell alone, so both sides end in the same cell when
they start from the same one. 888 patterns of 164 monster rigs have it (the Bramble Hulk 20 steps, most bosses 5). The server goes along
(`Poe2SwingPush`, `InstanceSessionPoe2.SwingPush.cs`; `Game_POE2_SWING_PUSH`), for monsters against the player and the minion they swing at (none of the players' 1,993
patterns has the field; a minion of a kind without pushiness stays, `0x14210672b`). In one frame a body takes every step the sweep allows (`0x1421070e0`), so four or five
cells at once are the client's way too. Not yet for others the sweep passes over, and nothing is known of the Wife's combos.
When the same hit knocks back too (the Husband's combo) the client has her on the knockback's end cell at once, and the swing's steps go on from there
(`Game_POE2_SWING_ENDS_KNOCKBACK`; five of ten blows in our own game, 29 Dec, to the cell, two within 1.5, three need his real facing).

**Whether a monster's attack lands is worked out by the client too** (no message; 1.0.1 `0x14232ede0`, from a pattern's hit through `0x141d66dc0` and `0x141d66bc0`):
one counter per target. After more than 100 ticks of 33 ms without a check it starts with `minstd(target id * 436 + the action's sequence) % 100` (minstd: one step of
16807 modulo 2^31 - 1); each check adds the hit chance in whole percents, cut off; from 100 on the attack lands and 100 are taken off, below it is evaded. Against a
player the chance is `1 - 0.95 E / (E + 4 A)`. An evaded blow does not push. The official server's evaded blows follow the same numbers (134 of 147 blows that
start a count, 28 Dec), so a server that starts elsewhere deals damage where the client shows none, and the reverse (`EvasionEntropy.ClientStart`,
`Game_POE2_EVASION_AS_CLIENT`). Which hits can be evaded is a row of DamageCalculationTypes (`0x14232e9a0`): an attack always, a spell when the target has
`can_evade_spells`, which Character.ot gives every player; no area flag is asked. An evaded projectile is not told: it flies on without a `0x1cd` (28 Dec: 10 of
43 attack projectiles and a skeleton's cold bolt went through her, none of 181 such hits names a miss; `Game_POE2_EVADED_UNTOLD`). Whether an evaded area is told is open. A minion's
evasion is counted the same way, from its own object id. The client makes no roll of its own for block and critical hits: it takes both from the `0x1cd` (it only works out
their chances, `0x1426508c7` and `0x142758170`), and a blocked blow pushes as any other. The trainer's `deathless on` lets every blow land here, of
which the client knows nothing: such a blow deals its damage, but its swing takes her along only when the client's count lets it land
(`Game_POE2_SURE_HITS_PUSH_AS_CLIENT`; three sweeps in our own game, 29 Dec, had put her up to 9 cells off). The player's attacks on monsters still start at random here.

**Which action a `0x1cd` plays with** (projectile hits, 2026-12-01). The kind byte (reader `0x1419a3de0`): bit 0 apply
now (`+0x98`), `0x10` u16 sequence (`+0x90`), `0x20` u8 detach index (`+0x92`), `0x40` u8 (`+0x93`, its top 3 bits the
skill part `0x141980eb0` reads stats for), `0x80` u32 (`+0x9c`), `0x02` u8 miss (`+0x58`), then the target. The handler
(`0x141e56ae0`) and ProcessDamagePackageInternal (`0x141e59bb3`) find the action: with an index, the owner Actor's
detached list `+0x270` entry whose `+0x122` and `+0x124` match; without one, the current action `+0x238` (and `+0x240`
in the handler) by sequence; no sequence, none. Only with an action does the package get the skill's stats, the
action's `+0x450` / `+0x458` calls, the hit-dealt signal with the action (`+0x548`) and the action's hit events
(`0x141e5ebd0` id `0x6876`, script event `0xec622361` on action `+0xa8`). An action detaches by cloning itself
(vtable `+0x7a0`; base copy constructor `0x14197a7b0` copies the id `+0x120` and sequence `+0x122`, zeroes `+0x124`,
shares the counter `+0x188`) and `0x141987cd0` (index into `+0x124`, flag `+0x144` |= 2, pushed on `+0x270`), with the
index from the counter (`0x14142b780` → `0x141987ee0`: created at {1, 0}, returns byte + 1, so 2 for the first clone).
Live, every player spell hit reached the package with a null action (`poe2-hit-timing.js`, the server sent kind
`0x01`); GGG's PoE1 server names index 2 on a bow shot's hit.

*The clone is short-lived* (second pass, live `logs/combat-client-20261201b.log`, Spark, 803 hits). A clone is in
`+0x270` only until it finishes (`Finish` `0x141987e30` sets `+0x144` bit 4); the Actor's update then flushes and
erases it (`0x141e52624`: vtable `+0x110` = `0x141e5a7c0`, erase at `0x141e5a8db`). The generic ProjectileAction volley
(`0x141b19bd0`) detaches a clone only when vtable `+0x818` (`0x141b16990`: spiral or sequential firing stats) says so,
with index = the parent's `+0x124` + 1 (`0x141b19edf`), and finishes it right after firing (`0x141b19f6d`) unless
`0x141b2d7d0` keeps it for a sequential volley; Spark's index-2 clone comes from the counter path of its own action
class (not decoded). The clone is made in the animation pass of the contact frame, after that frame's messages (each
hit sent with the release logs `hit_in` before the frame's `contact` event). Live, an index-2 hit found the clone only
from the contact to 110–160 ms after it (141 of 803); the release's
own hits (zero flight: a monster beside the player) came before it and the farther hits after it, all with no
action. Without an action the handler passes a zeroed stats pair (`0x141e56c00`) instead of the skill's
(`0x141980eb0`; Spark's stats include `damage_hit_effect_index` 1009): no hit effect. The cast itself was the current
action (`+0x238`, sequence `0xffff`, Spark) at 786 of the 803 hits. The clone and the cast share the action id
(`+0x120`), the skill (`+0xf8`) and the sequence, so the stats, the action's hit calls (all 100 projectile action
vtables have `+0x450` = `0x14010c9b0`, a no-op; `+0x458` is the base `0x141a4c6e0` in 97) and the hit events
(`0x141e5ebd0`: the Actor's table `+0x450` by action id) are the same with either. A queued hit (kind bit 0 clear,
queued in `+0x288` at `0x141e56ccb`, sorted by (sequence, index, `+0x93` & 0x1f, target) `0x141993040`) does not help:
at the action's hit point (`0x14197d780`, key byte = skill part << 5 | the action's counter `+0x141`) or end
(`0x141e5a7c0`) the queue's pass (`0x141e56e20` → `0x141e57020`) plays only entries with bit 0 set; an unconfirmed one
goes to Actor vtable `+0x320` (`0x14010c9b0`) or stays until a confirming message (Actor case `0x14215a7d4` →
`0x141e567d0`, key + apply flag), which looks the action up as the hit itself does.

So the server binds a player projectile's hit to the cast while a cast of that skill is the client's current action
(kind `0x11`, sequence `0xffff`: `InstanceSessionPoe2.PlayerProjectileHit`), and to the first clone (kind `0x31`,
index 2, `InstanceSkillsPoe2.ProjectileHit`) once the action has ended or a move has dropped it
(a queued hit of an attack that is not melee, a grenade's burst or falling arrows, goes the same way, with the sequence of its own use;
`Game_POE2_PROJECTILE_HIT_CAST=0`: always the clone; `Game_POE2_PROJECTILE_HIT_ACTION=0`: kind `0x01`). A hit after
both the cast and the clone have ended still plays with no action. Not decoded: what the projectile itself draws on
contact (Spark's `impact_01`, `spark_projectile.ao`). Spark's own action class (`0x7859`, vtable `0x14347c410`) makes one
clone per spark (indices 2, 3, … from the cast's counter) and flies each on a path seeded from the sequence, the index,
the repeats and the caster's id (PORTING-POE2.md, "Spark's sparks"); no message carries a seed.

**A monster's type has to be told before it is created.** `0x21` names pairs of MonsterVarieties row and level, and the client files "<variety>@<level>" for each; at a `0x2f7` of any other
it ends ("Unknown object type serialized by server", exit code 0xe0000001; seen on 29 Dec, 1.0.1, at targets of level 1 and 60 in an area of another level). The area's own go into the entry's
message, minions, helpers and warners before their first. What leaves is checked besides (`InstanceSessionPoe2.TypesTold.cs`, `Game_POE2_TYPES_TOLD`, on): a monster nobody told of is told
right before its creation, and the trace has `lab-untold <object id> <variety>@<level>`, by which a rehearsal fails.

**A projectile's `0x1cd` is played with its projectile** (recorded on the official server, 28 Dec, 1.0.1): the header behind the target (u32 at 6, u8 at 10, u16 at 11) names the
object in whose update the client plays the message, here the number of the projectile it made itself, component 0, step 3. That number is a hash (Murmur rounds, `HitPlacesPoe2.ProjectileId`)
of the action's sequence, the caster, the action's clone, the projectile's clone and how many the action made before: 1,611 of 1,690 recorded hits. What the hit brings its target (`0x1cf`,
`0x1d3`, `0x1eb`, `0x1ec`, `0x1c8`, `0x1f9`) has the same object at a later step, and in a kill the hit comes before the life of 0 (1,581 of 1,581). Behind a message with a place none without one
follows. `Game_POE2_HIT_PLACES` (on); without it, and for a hit without a projectile, all is played at the frame's start, and a killing `0x1cd` then goes behind the `0x1cf` that sets the life
to 0, else its angle comes too late for the fall (PORTING-POE2.md, "By the side of the blow"). Why (read, 1.0.1): each sync point of the client's code (`0x14252dd70`) counts the
step up and plays at once what waits for it (`0x14252dcf0`), and a hit (`0x14222a1d0`) passes several before it writes its angle (`0x14222aebb`). A monster's death behind a placed hit therefore
has step `0xffff` (played when the projectile's component ends, in the same frame). Seen in the client on 29 Dec with step 7: 1 of 48 bodies fell by the side, 16 of 16 with the death sent first;
step `0xffff` is not seen there yet. The life still falls some 10 cells before the drawn arrow is there (official 3), with `Game_POE2_RELEASE_FRAMES` on or off: open.

**Block, on `0x1cd`**: flag `0x40`; the type bits name only what did damage, none when nothing passes, and the stun bytes come in full.

**Stuns ride on `0x1cd`** (the player's stun, wave 82). Flag `0x400` makes the reader (`0x1419a3fa5`) read one more
u16 BE after the four bytes, the stun in milliseconds (hit `+0x50`), as PoE1's `0x1af`. A heavy stun byte of `0xff`
(or a full bar on the client) marks the hit heavy (`+0x55` bit 0, lambda `0x141e58090`), with `+0x50` the target's
`base_heavy_stun_duration_ms` (1000 without the stat). ProcessDamagePackageInternal (`0x141e59ac7`) then calls the
target Actor's vtable `+0xe0` (`0x141e60970`): a heavy hit plays HeavyStunForward (the angle byte − facing + 180° within
90–270°, or `is_sprinting`, or `all_hits_stun_you`) or HeavyStunBack (Animation rows 233 / 232; HeavyStun 231, then the directional TakeHit, when the Actor lacks them), a
`0x400` hit TakeHitForward / Backward / Left / Right (146–149) from the angle byte against the facing. Both go through
vtable `+0x100` (`0x141e601a0`, InterruptActionsForDuration): mode 1 heavy, 3 light. `+0xd8` (flag `0x40`, blocked) plays
Block (66), `+0xe8` (`+0x55` bit 2) Electrocute (262–265). A player is immune to heavy stun (`0x141e578b5`) unless
`player_is_not_inherently_immune_to_heavy_stun` or `all_hits_stun_you`, or an Actor state the server does not see.
`0x1fc` calls the same `+0x100` with mode 0 and the row as given: live 2026-11-30 the player (IntFour) has no row 231 or
5 (Client.txt "InterruptActionsForDuration attempting to interrupt object that doesn't have the animation"), so the
server stuns the player through `0x1cd` with `Game_POE2_STUN=1`, and monsters still through `0x1fc`.

**The same on 1.0** (build 27491293, read again in the client; nothing here was seen in the game yet). `0x1cd` is wire
`0x1e0`, reader `0x141c3b670`: u16 flags, u8 kind, by the kind's bits u16 sequence (`0x10`), u8 clone (`0x20`), u8 (`0x40`),
u32 (`0x80`) and u8 miss (`0x02`), the target; for a hit that is no miss a u16, the angle byte, the four build-up bytes, u16
(`0x04`), u16 knockback (`0x08`), and with flag `0x400` the milliseconds last. So a knockback stands after the build-up bytes:
a heavy stun's full byte is not at the message's end then (`HitBuildupPoe2.At`). `0x1fc` is wire `0x214`, reader
`0x14246c920`: seconds, row and **one more byte, the interruption's kind**, which the case `0x142533898` gives to
InterruptActionsForDuration (`0x142223250`, vtable `+0x110`) as its mode: 1 heavy stun, 2 electrocution, 3 light stun or block, 0
none (`StunPoe2.Interruption`; kept at `+0x2b8`, the marks at `+0x2b4`: 1 heavy, 4 electrocuted). It takes both marks off
first, so a heavy stun sent with 0 ended the mark that the client's own bar had just set, and the bar filled on. The
bar's lambda is `0x14221b140` (gain `0x14221b000`, marks and immunities `0x14221a610`), the hit reaction `0x142223a90`: rows 251 / 252 (HeavyStunBack /
Forward), 250 without them, 165–168 the directional TakeHit; Block 77, Electrocute 284–287. The client drops a light stun
(`0x14221afb6`) while the target is heavily stunned or electrocuted, in an action that cannot be interrupted, with
`cannot_be_stunned`, `virtual_cannot_be_light_stunned` or `virtual_cannot_be_light_stunned_during_action`.

A heavily stunned Boulder Ant (`Metadata/Monsters/RockSlider`) shows its boulder in the air above it. That is the
client's own clip: RockSlider.act maps HeavyStun, HeavyStunForward and HeavyStunBack to `knockdown_bwd_01` /
`knockdown_fwd_01` in every stance, and in those clips (rig.ast) the five `rock_shard_*` bones start 223–234 units above
the ground, dip below it from about 0.2 to 0.8 s and then stay 90–256 units up, with the body at 15–126; `idle_01` has
them at 53–80. They end in the pose of `norock_idle_01`, so the clips are made for an ant without its boulder. The
client hides the boulder only through the shared state `no_rocks` = 1 (RockSlider.ot, `HideMeshSegmentsBySubstring`).
Over the clips (all read from rig.ast, the shards' heights over the ground): back 2.1 of 2.9 s and forward 1.4 of 2.1 s more
than 40 units over their place in `idle_01`; `norock_attack_01` / `02`, the ant's Melee in every stance, have them 200 units **under**
the ground, so an ant that still has its boulder loses it for each blow and has it back after; the four `death_back_*` throw
the shards up to 185 for at most 0.4 s and leave them on the ground, and `alternate_charge_end_fast_*` (Pant, ChargeEndAlt) breaks the
boulder off at the end of a run. 34 deaths in the real client on 2026-12-27 each played one of `death_back_01` to `04` at normal speed to its end.
With `Game_POE2_LOST_ROCKS` (on; not seen live) the server sends `no_rocks` = 1 with the ant's first heavy stun or before its first
blow (`InstanceSessionPoe2.LostRocks.cs`). That moment is inferred from the clips. The client's data also has the buff template
RockSliderLostRock (fire and cold resistance -30; not given), but not when the official server sets either: ExecuteGEAL 1014
only wakes the ants round it (state `emerge`), and the rest is in the `.ais`, which no client has. Of the ordinary monsters with a rock, shell
or shard bone only this ant's and an Urchin's stone (`melee_knockdown_bwd_01`, 0.8 of 2.3 s) leave the body in a stun.

`0x3a` (the passive tree, wave 101): its second u16 (+0xaa) is the **ascendancy points**, not refund points
(`0x141eac700` compares the ascendancy nodes with `+0x2d8`, which it fills); its class byte (+0xae → tree +0x2b8) holds
the Characters row in bits 0–4 and the Ascendancy ClassNo in bits 5–7 (`0x141eafea0` / `0x141eb5d30` →
`0x142611000`). The server sends the ascendancy bits and points with `Game_POE2_ASCENDANCY=1`.
The same byte is in the player's object (Player component, after the name; 1.0 reader `0x1420e5840` → PlayerClass `+0x158`), in its
update `0x2f9` with flag `0x20` (`0x1420e75ec`), and in each entry of the character list (`+0x4e`). The character panel (`0x1407bfad0`)
and the list (`0x1407e8de0`) take the name from it, so an ascended character without the top bits is called by its class: "Level 100
Ranger" in the lab, 2026-12-27. The server sends the bits there with `Game_POE2_UNTRIED=ascendancy_class`, for the Gateway and for Auth; not
seen live yet.

`0x98` (open a panel; dispatcher `0x142120660`) kinds decoded in wave 106: **`0x47`** the Salvage Bench window (case
`0x142121b61`, listeners at local player `+0x3b50`, {first u32, first u32 ≠ 0}; sent with the bench object), **`0x3e`** a relic panel (RelicCraftingAtlar; case `0x1421217c3`, listeners `+0x4fd0`; not sent). On 1.0 the crafting
windows are **`0x45`** the Forgemaster's Bench, **`0x1d`** the Well of Souls, **`0x56`** the league's Reforging Bench and **`0x57`** Gem Reshaping
([crafting systems](poe2-crafting-systems.md)). Also, `0x3a` the Expedition panel (`+0x798`). Wave 102 read the client's screen table (24-byte entries: UTF-16
name, length, kind; CharacterPassiveTreeScreen's at `0x142f6a900`), which an NPC script's `SendOpenScreen( Name, n )`
uses: WaypointScreen 0 (its second u32 is the World panel's mode, `0x140d4d640`: 0 waypoint, 1 the Act 2 caravan, the only
one whose pins send `0x143`, 3 the port's ship), StashScreen 1, GuildStashScreen 2, UnifiedCraftingBench `0x2b`, CharacterPassiveTreeScreen
**`0x41`** (the Hooded One's respec sends it with 1), CurrencyExchangeWindow **`0x44`**, SkillGemPanel `0x46`,
SalvageWindow `0x47` and the rest (`Poe2Screens`); sent behind `Game_POE2_OPEN_SCREENS=1`. **`0x49`** is
AsyncTradeStashWindow, the async trade stash with the Merchant's tabs (listeners `+0x1050` → `0x140ff1820`, the panel at
game UI `+0x700`; Ange's "Manage Shop"; the `/merchant` command sends it, PORTING-POE2.md wave 57).

`0x2e1` (stash manager case `0x142101198`, reader `0x14217c3f0`; wave 109): the Merchant's tabs' sold items. u8 route,
compact uint n, n × (u64 raw, meaning not decoded; u32 BE price currency BaseItemTypes HASH32; u32 BE amount; u8 in this
league; u16 BE length + the sold item), u8 new. New = 1 fires the stash manager's `+0x9b0` listeners (game UI
`0x140fefeb0`: sound FourCurrencyExchangeCompleteOrder, ClientStrings2 AsyncTradeSoldItemNotification per record) and
appends to a loaded Sales History; 0 replaces the Sales History. The server sends 1 for each local sale and 0 with
`/merchant` (PORTING-POE2.md, wave 109).

`0x2e2` (1.0 wire `0x303`; build 27491293: stash manager case `0x1424d4bcc`, reader `0x14216c480`; TRADE-08): the
Earnings balances. u8 route, compact uint n, n × (u32 BE currency HASH32, u32 BE amount). It replaces the list at stash
manager `+0x4118`; the client lays the stacks out on its own 12 × 12 pages. `0x2e3` (1.0 wire `0x304`; case
`0x1424d4bf6`, reader `0x14215e3a0`): u8 route, u8 flag stored at `+0x40fa`, meaning not proven. The server sends neither
([poe2-merchant.md](poe2-merchant.md)).

The Currency Exchange (wave 109, decoded statically, not built): wire ids on build 26744644 (code ids are 3 lower).
C→S `0x33b` request orders (route only), `0x343` market query (u32 lower hash, u32 higher hash), `0x344` item market
list (u32 hash), `0x349` gold fee of the I Want item (u32 hash), `0x33d` place (u32 want hash, u32 have hash, u32 want
amount, u32 have amount), `0x33e` close (u32 order), `0x340` collect (u32 order, u8 side, u8 single, u8 noCtrl, u8 x,
u8 y). S→C `0x33c` the orders (compact n, orders, u8 slots; until it arrives the window says "closed"), `0x346` one
order, `0x347` the market (u32, u32, two vectors of {u16 a, u16 b, 8 raw stock}), `0x345` item list, `0x34a` the fee
(u32 hash, u32 fee, u8: 0 cost = amount × fee, else ceil(amount ÷ fee)), `0x34c` an error (u16 BackendErrors row + 1),
`0x34b` "an order completed". The layouts, addresses and what stays open: PORTING-POE2.md, wave 109.

`0x2dd` (stash manager case `0x142100a22`, reader `0x142178350`): u8 route, compact uint n, n bytes into the stash
manager's +0x3a38, the gamble vendors' remaining stock per act (index act − 1), which the buy window in mode 3 shows as
"{n}/100" (`0x140619bf0`; PORTING-POE2.md, wave 71's Finn). Not sent.

`0xa8` (the quest reward window, wave 102): its own class in the main factory (vtable `0x143520e38`, reader
`0x1421662e0`): u8 route, u32 BE the reward inventory, u16 BE the QuestRewardOffers row, bit 15 a flag (`+0x1e`; the
row `& 0x7fff` at `+0x1c`), PoE1's `0x87` with the route byte. The local player dispatcher `0x1421160a0` (case
`0x142116d6a`) sets the dialogue state `+0x81d0` = 2, calls the listeners at `+0x12d0` with (inventory, row) and plays
"FourQuestReward"; the game UI's listener there is `0x140ff0780`, which opens the panel at game UI `+0x860` through
`0x140ddbce0`. The server sends it after the choices' inventory (`0x600`, manager 1: `0xdf`, `0xde`) for every offer
that is not the direct hand-over of one quest item (QuestRewardOffers `_6`; the official server opened it for Renly's
single gem, live 2026-12-01); `Game_POE2_REWARD_WINDOW=0` gives the first item instead. `0xa6` has the same layout,
but the shared class `0x1434fb900` and the dispatcher's default case: not the window. See [poe2-quests.md](poe2-quests.md).

`0x1f2` (an NPC says an NPCTextAudio line: voice, speech bubble and subtitle; the server's SendTextAudio) was found by
the NPCTextAudio row size: `imul rcx, rdi, 0x8f` at `0x142143d07` is in the world handler `0x142143b00`, case
`0x142143bb1`. The case looks up the NPCs row (`Data/Balance/NPCs.dat`, row size `0xbf`) and the NPCTextAudio row (a row
past a table is read as none) and calls the instance's vtable `+0x220` (`0x14168e240` in the game's instance vtables
`0x1430f7228` / `0x1433b2608`) with (speaker, line, object, delay, mode, 0, interrupt, 1, bone). Object 0 plays the
line with no object; an object the client does not have yet keeps the line until it is created (instance `+0x878`).
The bone is a hash looked up in the object's ClientAnimationController (`0x14286f260`); 0 is the object itself. The
client's own GEAL PlayTextAudio (`0x1418d3560`) and QueueTextAudio (`0x1418d2a50`) reach the same `+0x220` with
mode 1 and 2 and interrupt 0, so the server sends mode 1 (Play) and 0. The player (`0x14168d460`, slot `+0x228`): the
row's chance (`_14`, +0x7a, percent), a line with a priority (`_7`, +0x3a) waits for the lines playing
(`0x14168c7a0`) and is dropped instead in mode 1 when it would have to wait, interrupt set fades out lower-priority
lines (`0x14168ca70`), and the row's Id is kept for its `_8` ms (+0x3e, `0x14168dbb5`; the barks' 100000) so that a
repeat within that time is dropped (`0x14168d5b4`). See [poe2-npcs.md](poe2-npcs.md) ("Barks").

`0x2e5` (a vendor says its line for an event; the vendor lines in [poe2-npcs.md](poe2-npcs.md) "Barks"): the per-player
dispatcher `0x1421160a0` (case `0x14211a41e`, its third jump table `0x14211aa40` / `0x14211ab38` from `0x261`) looks the object
up (0: the NPC in dialogue, `+0x81d8`) and calls the instance's slot `+0x230` (`0x14168e570`, at `0x1430f7458` /
`0x1433b2838`) with the u16 kind, which plays the NPC's NPCVendorDialogue row for it. The client plays the open, close
and buy kinds (the vendor window `0x140612f30` / `0x140613160`, the buy callback `0x14064f640`); the server sends sell (1)
and buyback (7).

`0x6d` (the death panel, wave 107): reader `0x142163fe0`, wave 23's layout (u8 `+0x10`; flags bit 0 `+0x1a`, bit 1
`+0x1b`, bit 2 `+0x18`, bit 3 `+0x19`, bit 4 `+0x1c`). Which flags show "Resurrect in Town" (ClientStrings 757) and "in
Hideout" (758) is not mapped; the panel's buttons `+0x350` / `+0x358` (gated on `+0x3b1`) are likely the revive-coin
purchase.

The five "Buffer Underflow" reports (`0x31e`) in the logs all come from 2026-11-29 16:09–16:23, after an equipment
change. That was the Actor's and the look's `0x2f9` going to the component one below their own (7 = PlayerClass,
fixed then to Inventories 8 / Actor 9). No report followed in the later logs (about 1,500 `0x324`, 270 `0x2f9`,
180 `0x1d3`).

## Monsters come and go with the player's distance

`InstanceSessionPoe2.Sight.cs`, `SightPoe2.cs`; on unless `Game_POE2_SIGHT_RANGE=0`. Recorded on the official server, 28 Dec 2026, 1.0.1:

- The client has the objects of a fixed set of tiles (23 cells) round the player's tile, and the edge is the same for coming and going. The set is in `SightPoe2.Rows`:
  a circle of about ten tiles joined with the camera's picture, wider at its top. Tried on visits it was not fitted on: 0.9 % of the things inside were missing, 3.6 % of those outside there.
- Lower ground is seen farther towards the picture's top. How far between the recorded heights is inferred. Freythorn's set is wider in both visits; why is not known.
- It changes when she steps onto another tile: first all creations (`0x2f7`), then all removals (`0x2fa` alone; what ends for good mostly gets `0x1c5` before it).
- Out of sight a monster stands still: none of 3158 had moved, and the 47 hurt ones kept their life. A buff's time stands still too, by one case.

- Creations and removals are done at the end of the frame ("An object is made at the end of the client's frame", below).
- Of 3130 living monsters that came back, 3018 got no message in the next second: everything stood in the creation record.

Ours: `InSight` is the last thing every batch passes. It knows which monsters the client has, drops what is said about the others, and keeps their stats, buffs, states and
hands as last told, to tell them again after the creation. Life, stats and states stand in the record;
the buffs follow as messages. With `Game_POE2_SIGHT_BUFFS_IN_RECORD=1` they stand in the record too, but for those with an implementation of their own (`BuffInRecord`); a client has loaded a record with one endless buff (29 Dec 2026), none with a running time or values yet.

Not done: only the area's own monsters take part. Called and kept back ones, a boss from the start of his fight, minions, chests, NPCs and other objects stay. `0x1c6` / `0x1c7`
(a second, smaller ring in which things are awake) are not sent.

## An object is made at the end of the client's frame

A message about an object begins with u32 object, u32 cause, u8 phase, u16 step. The cause says when in the frame the client does it: 0 before the first
update, an object's id during that one's update, `0xffffffff` after the last.

- Recorded on the official server (28 Dec 2026, 1.0.1): every creation (0x2f7, 4,415 whose bytes were kept) and every removal (0x2fa, 15,930) has `0xffffffff`.
  No kind is an exception: chests, loot, NPCs, terrain, effects, projectiles, pets, monsters (of the last few creations had their bytes kept, but all removals).
- Of 19,730 creations none was followed in its own batch by anything about the object but its removal (5). What names the object itself as cause comes later.
- Seen in our client (29 Dec 2026, a boss with a rise): with cause 0 on his creation and what came with it he stood still (4 of 4), with `0xffffffff` on all of
  it, in the same frame, he played his rise and walked (1 of 1). Helpers with shields, by turns in one start: made with `0xffffffff` 12 of 12
  leapt, with 0 none of 12.

Ours: `InstanceProtocolPoe2.ObjectsAtEnd` (off with `Game_POE2_OBJECTS_AT_END=0`), and `BehindTheirCreation` as the last thing a batch passes: in the creation's own
batch everything about the new object goes to the end in the order it was said, and for 0.25 s (ours: a slow frame) what has cause 0.

## Omens in the inventory (ITEM-09)

All 45 toggleable types of the local 1.0 and 1.0.1 item catalogues are `Metadata/Items/Currency/Omen...` with the
components Base, Stack, Toggleable and Usable. The older `/Omens/` path matches none of them; the server accepts both.

- **Toggleable is one u8, the active state** (component `+0x18`). Build 27491293 reads it at `0x142b5fc20` and writes it
  at `0x14211d3f0`; build 27643583 at `0x142b75fa0` and `0x14212ae90`. Before the server wrote it, a saved omen was kept
  off the grid and could not be used.
- The client draws a red frame on the icon from that byte and changes nothing by itself: it sends `0x70` for a right-click
  and shows the state of the item it holds. The server answers with one `0xde` that replaces the omen in its cell with
  the state changed.
- Seen live on build 27643583 (2026-12-25, isolated copy on a closed loopback network, disposable save) with three Omens
  of Greater Exaltation:

  | Step | Frame | Omens | Currency |
  |---|---|---|---|
  | Right-click | on | 3 | |
  | Right-click again | off | 3 | |
  | Active, Exalted Orb on a normal cuirass (the client refuses it) | | 3 | 5 orbs kept |
  | Active, Armourer's Scrap on the cuirass | stays on | 3 | 4 to 3 scraps |
  | Active, Exalted Orb on a rare sword with two modifiers | off | 2 | 5 to 4 orbs, two modifiers added |
  | Inactive, the same again | off | 2 | 4 to 3 orbs, one modifier added |
  | Active, Exalted Orb on the sword with six modifiers | stays on | 2 | 2 orbs kept |
  | Moved to another cell | off | 2 | |
  | Active, then character selection and back | off | 2 | |

- The server's own choices, not compared with the official one: what is left of a stack is inactive after a use, and moving
  an omen or loading the character turns it off. The active state is not saved.
- The client did not ask the server for the two refused uses. The server's own refusal is covered by
  [CraftingPoe2Tests](../../tests/GameServer.Core.Tests/CraftingPoe2Tests.cs), as are the wire byte and the stack rules.

## Open points

- **The Atlas and Genesis trees' requests** (`0x46`–`0x48`, `0x361` / `0x362`; mapped statically in BUILD-07,
  PORTING-POE2.md). Still to see live: any of them, what the server answers, and whether the Atlas belongs to the
  character or to the account's league. The ascendancy selector's opening message for `0x41` is open too.
- **The leave report (`0x355`).** Framed whole since wave 108 (u16 n, then u16 6 and 0x360 bytes); its contents are
  not read. Read struct `0x1411ece60` to learn what it carries; its size suggests performance figures.
- **The caravan's stop travel (`0x143`, wave 90).** Statically from StopCaravanTown `0x1415ed500`, behind
  `Game_POE2_LATER_ACTS=1` and never seen live. The server answers with `0x2f1` at once; the client may expect its
  caravan's 5 s travel to play first. Whether the client has the CaravanTravel plugin (and sends `0x143`) or sends a
  plain `0x5b` from the pin is also to see. On 1.0 (StopCaravanTown `0x141815a90`) the client reads the stop from the
  quest flags `Act2CaravanLocation0`–`3` while `CaravanStopping` is set, and shows that stop's doors at both ramps. Its
  listener for these flags (`0x1418158e0`) may answer with `0x143` (wire `0x155`), which this server takes as a travel:
  the server sets none of them until that was seen live.
- **The quest reward window's pick (wave 102).** On 1.0, Renly's window opens with server wire `0xb5` (code `0xa8`), and the
  client answers with the buy, wire `0xb6` (code `0xa9`): the server checks the open offer first and ignores a stale pick.
  See [PR #8](https://github.com/Ehco/ExileX2/pull/8). Confirm the `0xa9` and Ctrl-click `0xad` paths on 0.5.5 separately.
- **The Atlas panel (wave 105, WORLD-10).** `0xa0`, `0x18d`, `0x2f0`, `0x303`, `0x35b` and `0x365` (code ids, as `0x93` and `0x107`) are decoded
  statically, framed from the catalogue and dropped, which costs no waystone (`EndgamePoe2Tests`). Their wire ids on 1.0 (build
  27491293): `0xac`, `0x19f`, `0x311`, `0x38b`, `0x395`, `0x9f` and `0x115`. `0xf8` (1.0 wire `0x106`) runs a node's map and is refused: the
  Location it names is no node of the server's Atlas. The Locations, the S→C state and what is missing are in PORTING-POE2.md, "The
  Atlas panel's Locations".
- **`0xec`** is kept for the session only. Tab lists sent later still give each tab its index as its position. Keeping
  the order needs a field in the account's stash save.

## The S→C catalogue

Generated with the table above (wave 110). Every S→C class the client's two factories build (main `0x142180510`,
switch on id − 0xd; world `0x142197070`), found by running each factory in unicorn for every id. The reader is the
class's vtable slot 2; its reads are listed like the writers' (`hdr` the object header `0x141f5a300`, 11 bytes; `cu32` /
`ci32` compact ints; `wstr` u16 count + UTF-16; `*` inside a loop, `?` behind a branch, `@off` the object offset; a call
to another reader is `c<address>`). "sent" marks the ids the server builds (`new LoginWriter().U16(...)` in the PoE2
sources); the name is then the server's constant for it. Other names and notes come from `msg_notes.py` (`SC`) and the
sections above.

| Wire id | Code id | Factory | Class / reader | Reads | Name | Server |
|---|---|---|---|---|---|---|
| `0x12` | `0xd` | main | `0x1434fb5a8` / `0x141f46870` | `1 wstr` |  |  |
| `0x15` | `0x10` | main | `0x143521888` / `0x142160500` | `1 4 wstr` |  |  |
| `0x16` | `0x11` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x1d` | `0x18` | main | `0x1435213a8` / `0x142160660` | `1 c1421b7970` | InstanceShopPoe2.ChatLineId | sent |
| `0x1e` | `0x19` | main | `0x143520880` / `0x142160930` | `1 2 2 2@20 4@20 c1421d4f00` |  |  |
| `0x1f` | `0x1a` | main | `0x1435207a0` / `0x142160be0` | `1 c1423de6a0` |  |  |
| `0x22` | `0x1d` | main | `0x1435218a8` / `0x141f578e0` | `2 2@18 4@1a *c1421d59f0 *c1421d59f0` | Poe2LatencyAnswers.PongId | sent |
| `0x23` | `0x1e` | main | `0x14351e0e8` / `0x14212c9c0` | `1 4 2@18 wstr 4@1c 1@20 1@20 1@20 1@20 3@20 1@20 1@20 1@20 4@20 ?2@24 ?2@1e ?c14041b1d0 *4@1e ?2@1e ?c1410826d0 ?c142cca5a0 *1@1e ?1@1e ?c1410826d0 ?c142cca5a0 *1@68 ?2@68 ?c141e00370 *2@1e ?c14213a110 ?2@1e ?c141e00370 *2@1e ?1@1e ?c140874090 *1@1e ?1@1e ?c1410826d0 ?c142cca5a0 *1@1e ?c14213a1e0 ?c1423cb160 ?c1423cb160 ?1@1e ?c14213c650 *c1423cb160 ?c14213a2f0` | AreaInstancePoe2.Id | sent |
| `0x24` | `0x1f` | main | `0x143521948` / `0x1408a58e0` | `1 4 c14087fb30` |  |  |
| `0x25` | `0x20` | main | `0x1435207e0` / `0x142161540` | `1 1 4 (= 6 bytes after the id)` |  |  |
| `0x26` | `0x21` | main | `0x143520ff8` / `0x14216a520` | `1 2 2 ?c141e00370 ??@18 ?c140874090 ??@18` | InstanceProtocolPoe2.MonsterTypesId | sent |
| `0x27` | `0x22` | main | `0x143520db8` / `0x1421675b0` | `1 1 *c140147df0 ?c142185b10 *1@20 *wstr` |  |  |
| `0x28` | `0x23` | main | `0x143521b88` / `0x142167d10` | `1 cu32 1 1 ?c142184020 *c1421864c0 *c1421864c0 *1 *c140bf3f60 *4 *4 *wstr *3 ?1 ?c142184470 ?c142185fa0 *c1421861f0 *4 *1 *1 *1 *c14042da90 *c141f5bc10 *c142186550` | InstanceProtocolPoe2.EnterAreaId | sent |
| `0x29` | `0x24` | main | `0x1434fc4c0` / `0x141f4b790` | `1 1 4 (= 6 bytes after the id)` | InstanceProtocolPoe2.LocalPlayerId | sent |
| `0x2a` | `0x25` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x2d` | `0x28` | main | `0x143521988` / `0x1421616e0` | `1 2 wstr` |  |  |
| `0x2e` | `0x29` | main | `0x1435212e8` / `0x142161a60` | `1 c14087fb30 2 4@b0 2@38 c14087fb30 4@88 1@3c 1@3c 64@3c 8@3c 1@3c` | InstanceProtocolPoe2.ConnectInstanceId | sent |
| `0x3f` | `0x3a` | main | `0x143520bb8` / `0x142162250` | `1 2 2@a8 2@aa 1@ac 1@ac c1421849a0 1@ac ?2@ac ?c141622960 *2@28 *1@20 ?c142184a50 ?c142184a50 ?2@20 ?c14041b1d0 ??@20 ?1@20 ?c14218ecc0 ??@20` | InstancePassivesPoe2.CharacterPassivesId | sent |
| `0x40` | `0x3b` | main | `0x1435212c8` / `0x1421626e0` | `1 4 1 c14010cba0 c1423f5da0` |  |  |
| `0x48` | `0x43` | main | `0x143521c08` / `0x142162a30` | `1 cu32 *cu32 c1421849a0 1 ?2 ?c141e00370 ?? ?c142184be0` |  |  |
| `0x49` | `0x44` | main | `0x1435219e8` / `0x142162ce0` | `1 ci32 1` |  |  |
| `0x4a` | `0x45` | main | `0x143521c68` / `0x142162e50` | `1 1 c142184cb0` |  |  |
| `0x59` | `0x54` | main | `0x143520eb8` / `0x142163180` | `1 1 1 *c140147df0 *c140147df0 ?c14218a9d0 ?c14218ac00 *4 *4@30 *1@30 *1@30 *1@30 *wstr *1@30 *2@30` |  |  |
| `0x65` | `0x5a` | main | `0x143521848` / `0x142163650` | `1 4 22@18 (= 27 bytes after the id)` | InstanceWaypointsPoe2.WaypointsId | sent |
| `0x69` | `0x5e` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x6f` | `0x64` | world | `0x143522a98` / `0x141f79e50` | `hdr ci32 ci32 ci32 ci32 1` | InstanceMovementPoe2.DirectionMoveEchoId | sent |
| `0x70` | `0x65` | world | `0x1435227b8` / `0x141f5a300` | `4 4@10 1@14 2@14 (= 11 bytes after the id)` |  |  |
| `0x71` | `0x66` | main | `0x143521288` / `0x1421639b0` | `1 1 1 ?c14218a880 *c141f487e0 *4 *1@30 *5@30 *1@30 *1@30 *1@30 *1@30 *1@30 *1@30 *1@30 *1@30` | InstanceProtocolPoe2.SkillListId | sent |
| `0x74` | `0x69` | main | `0x143520960` / `0x141f515c0` | `1 8 (= 9 bytes after the id)` |  |  |
| `0x75` | `0x6a` | main | `0x14339fd58` / `0x1415ecb60` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x76` | `0x6b` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` | InstanceCheckpointsPoe2.CurrentCheckpointId | sent |
| `0x78` | `0x6d` | main | `0x143521a88` / `0x142163fe0` | `1 1 (= 2 bytes after the id)` | InstanceCombatPoe2.DeathScreenId | sent |
| `0x79` | `0x6e` | main | `0x1435217a8` / `0x142170fe0` | `1 2 1@18 c142186df0` |  |  |
| `0x7a` | `0x6f` | main | `0x143520b98` / `0x142171800` | `1 4 1@18 2@18 ?c14218a240 *c142171360 ?2@18 ?c14138c120 *1@48 *4@48 ?2@30 ?c14218a100 *1@60 *4@60 ?4@58` |  |  |
| `0x7e` | `0x73` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x91` | `0x86` | main | `0x143521488` / `0x142164310` | `1 4 c142185110 c142185190 c1421852a0 1@18` |  |  |
| `0x92` | `0x87` | main | `0x143521388` / `0x1421644f0` | `1 4 1@18 c1426a11f0` |  |  |
| `0x93` | `0x88` | main | `0x143521aa8` / `0x1421646e0` | `1 4 4@18 c1426a11f0` |  |  |
| `0x94` | `0x89` | main | `0x1434fc458` / `0x141f4a000` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0x95` | `0x8a` | main | `0x1435213e8` / `0x142164910` | `1 4 1@18 (= 6 bytes after the id)` |  |  |
| `0x96` | `0x8b` | main | `0x143520f78` / `0x142164b10` | `1 4 4@18 4@18 (= 13 bytes after the id)` |  |  |
| `0xa2` | `0x96` | main | `0x1434fb748` / `0x141f46980` | `1 1 (= 2 bytes after the id)` |  |  |
| `0xa3` | `0x97` | main | `0x1434fc5c8` / `0x141f4b1d0` | `1 2 1@18 1@18 (= 5 bytes after the id)` |  |  |
| `0xa4` | `0x98` | main | `0x143521218` / `0x142164d50` | `1 1 4 4@1c 4@20 4@24 (= 18 bytes after the id)` | InstanceWaypointsPoe2.OpenUiId | sent |
| `0xb0` | `0xa3` | world | `0x143522b98` / `0x141f7bcc0` | `hdr 1 1 (= 13 bytes after the id)` | InstanceNpcsPoe2.TalkId | sent |
| `0xb2` | `0xa5` | main | `0x143520df8` / `0x142160df0` | `1 2 2@1a 2@18 4@1c (= 11 bytes after the id)` |  |  |
| `0xb3` | `0xa6` | main | `0x1434fb900` / `0x141f54a50` | `1 4 2@18 (= 7 bytes after the id)` |  |  |
| `0xb4` | `0xa7` | main | `0x1434fb708` / `0x141f51a30` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0xb5` | `0xa8` | main | `0x143520e38` / `0x1421662e0` | `1 4 2@18 (= 7 bytes after the id)` | InstanceNpcsPoe2.QuestRewardWindowId | sent |
| `0xbc` | `0xaf` | main | `0x143520d58` / `0x142166530` | `1 4 2@30 1@34 1@34 c141f5bad0 c142185990` | InstanceNpcsPoe2.ShopWindowId | sent |
| `0xbd` | `0xb0` | main | `0x1434fb6a8` / `0x141f528d0` | `1 4 1@18 (= 6 bytes after the id)` |  |  |
| `0xbe` | `0xb1` | main | `0x143520d18` / `0x141f59650` | `c1421fde80 1 2 4@40 4@18 4@1c 1@1c ?c141f5ceb0 *4@38 *cu32 *c1421e74c0 *c141f5c8f0 *c141d0b760` |  |  |
| `0xbf` | `0xb2` | main | `0x143521b48` / `0x142165270` | `1 1 1 1 4 2@30 1@34 1@34 1@34 ?c14218b230 *4@34 *2@34 *2@34 *1@34 *1@34 *1@34 *wstr *c14087fb30` | TownPortalPoe2.ListId | sent |
| `0xc0` | `0xb3` | main | `0x143521ae8` / `0x141f59170` | `1 1 ?4 ?c14010b1b0 ?c142e9d420` |  |  |
| `0xc1` | `0xb4` | main | `0x143521b28` / `0x1421656a0` | `cu32 *c140147df0 ?c14218e1b0 *wstr *8` |  |  |
| `0xcc` | `0xbf` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0xcd` | `0xc0` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0xd1` | `0xc4` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0xd3` | `0xc6` | main | `0x1435209e0` / `0x142165a10` | `1 c141f44810` |  |  |
| `0xd4` | `0xc7` | main | `0x1434fb5a8` / `0x141f46870` | `1 wstr` |  |  |
| `0xd5` | `0xc8` | main | `0x143521928` / `0x142165f00` | `1 4 wstr wstr 4@70 1@70 1@70 1@70 1@70 1@70 *c140147df0 *c140147df0 ?c14218a600 *1@70 *wstr *wstr *1@70` |  |  |
| `0xd6` | `0xc9` | main | `0x1434fb6a8` / `0x141f528d0` | `1 4 1@18 (= 6 bytes after the id)` |  |  |
| `0xd7` | `0xca` | main | `0x143520a60` / `0x1408a5f10` | `1 4 8@18 (= 13 bytes after the id)` |  |  |
| `0xd8` | `0xcb` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0xda` | `0xcd` | main | `0x1435209a0` / `0x14216a210` | `1 c142186890` |  |  |
| `0xdb` | `0xce` | main | `0x143520c98` / `0x142166b00` | `1 2 1@18 1@18 *c140147d60 ?c14218a3e0 *8@18 *4@18 *1@30 *1@30 *c141830ba0 *wstr` |  |  |
| `0xe6` | `0xd9` | main | `0x143520ae0` / `0x142167090` | `1 4 4@40 4@38 1@3c wstr 4@3c 2@44` | InstanceNpcsPoe2.TradeOpenId | sent |
| `0xe7` | `0xda` | main | `0x1434fba00` / `0x141f477c0` | `1 4 1@18 (= 6 bytes after the id)` | InstanceNpcsPoe2.TradeCloseId | sent |
| `0xe9` | `0xdc` | main | `0x1434fbd00` / `0x141f491e0` | `1 1 (= 2 bytes after the id)` |  |  |
| `0xea` | `0xdd` | main | `0x1435215c8` / `0x142167390` | `1 1 ?1` |  |  |
| `0xeb` | `0xde` | main | `0x143520a00` / `0x142168580` | `1 1 4 c142729d30` | InstanceInventoriesPoe2.InventoryChangeId | sent |
| `0xec` | `0xdf` | main | `0x14311b8f8` / `0x140ca8880` | `1 1 4 c1425bb0f0 c140147b20` | InstanceInventoriesPoe2.AddInventoryId | sent |
| `0xed` | `0xe0` | main | `0x1434fc4c0` / `0x141f4b790` | `1 1 4 (= 6 bytes after the id)` |  |  |
| `0xee` | `0xe1` | main | `0x143521688` / `0x1421688f0` | `1 1 4 1@18 1@18 (= 8 bytes after the id)` |  |  |
| `0xef` | `0xe2` | main | `0x143521198` / `0x142168b80` | `1 1 1 1 1 ?c142187de0 *1@30 *1@30 *c141809c00` |  |  |
| `0xf0` | `0xe3` | main | `0x1435216a8` / `0x1421690b0` | `1 1 ?c14218dbe0 *1@28 *4@28` |  |  |
| `0xf1` | `0xe4` | main | `0x143520a40` / `0x1421694b0` | `1 1 ?c14218dae0 *1@28 *2@28` | InstanceSessionPoe2.SiphonKillsId: u8 route, u8 count, per entry u8 monster level, u16 kills (1.0: wire `0xf1`, `0x142543620`) | sent |
| `0xf2` | `0xe5` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0xf3` | `0xe6` | main | `0x1434fb8a0` / `0x141f47440` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0xf5` | `0xe8` | main | `0x1434fb838` / `0x141f4ea90` | `1 c141f5be10` | InstanceStashPoe2.TabLoadedId | sent |
| `0xf7` | `0xe9` | main | `0x143521408` / `0x142169cf0` | `1 wstr 1 wstr 1 8` |  |  |
| `0xf9` | `0xeb` | main | `0x143520f18` / `0x142169fe0` | `1 4 4@18 4@24 4@28 4@28 1@28 ?1@28` |  |  |
| `0xfa` | `0xec` | main | `0x1434fc438` / `0x141f4ccc0` | `1 1 1 ?c141ecebd0 *2@30 *2@28` |  |  |
| `0x102` | `0xf4` | main | `0x1434fc2e8` / `0x141f4de50` | `1 1 2 1@1a ?c141f60280 *1@1a *1@1a` |  |  |
| `0x104` | `0xf6` | main | `0x143520e18` / `0x142169810` | `1 1 1 2 1@1a 1@1a (= 7 bytes after the id)` |  |  |
| `0x105` | `0xf7` | main | `0x143520b60` / `0x142169a80` | `1 2 c14087fb30` |  |  |
| `0x10d` | `0xff` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` | InstanceEquipmentPoe2.WeaponSetAnsweredId | sent |
| `0x10e` | `0x100` | main | `0x143520c38` / `0x14216a7e0` | `1 c14213a1e0` |  |  |
| `0x13d` | `0x12b` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` | InstanceSessionPoe2.InventoryFullId | sent |
| `0x13e` | `0x12c` | main | `0x143520e58` / `0x14216b100` | `1 1 wstr 1 1 8 c140143320 c140147df0 c140147df0` |  |  |
| `0x13f` | `0x12d` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x141` | `0x12f` | main | `0x143520ed8` / `0x14216b400` | `1 c142186ba0` |  |  |
| `0x142` | `0x130` | main | `0x143520ed8` / `0x14216b400` | `1 c142186ba0` |  |  |
| `0x144` | `0x132` | main | `0x143521a08` / `0x14216b640` | `1 1 4 2 c142186df0` |  |  |
| `0x145` | `0x133` | main | `0x143521588` / `0x14216b7f0` | `1 1 4 (= 6 bytes after the id)` |  |  |
| `0x146` | `0x134` | main | `0x1435214e8` / `0x14216b930` | `1 1 4 1@1c (= 7 bytes after the id)` |  |  |
| `0x14a` | `0x138` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x14b` | `0x139` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x14c` | `0x13a` | main | `0x143521368` / `0x14216bbc0` | `1 1 2 ??` |  |  |
| `0x14d` | `0x13b` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x14e` | `0x13c` | main | `0x143521808` / `0x14216beb0` | `1 cu32 ?c1415d8e40 *4@20 *4@18 *4@18` |  |  |
| `0x150` | `0x13e` | main | `0x143521428` / `0x14216c390` | `1 2 wstr 1@18 1@18 1@18 8@18 8@18` |  |  |
| `0x153` | `0x141` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` | InstanceShopPoe2.PurchaseResultId | sent |
| `0x154` | `0x142` | main | `0x1434fb5a8` / `0x141f46870` | `1 wstr` |  |  |
| `0x159` | `0x147` | main | `0x143520b60` / `0x142169a80` | `1 2 c14087fb30` |  |  |
| `0x15c` | `0x14a` | main | `0x1434fc068` / `0x141f552a0` | `1 4 4@18 4@1c 4@20 (= 17 bytes after the id)` | InstanceShopPoe2.BalanceId | sent |
| `0x15d` | `0x14b` | main | `0x1435216c8` / `0x14216c630` | `1 2 c141f5bfa0` |  |  |
| `0x15f` | `0x14d` | main | `0x143520f58` / `0x14216c810` | `1 2 1@1a 1@1a (= 5 bytes after the id)` |  |  |
| `0x160` | `0x14e` | main | `0x1435217c8` / `0x142168370` | `1 1 c1421864c0` | InstanceStashPoe2.TabListId | sent |
| `0x163` | `0x151` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x165` | `0x153` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x16a` | `0x158` | main | `0x1434fb5a8` / `0x141f46870` | `1 wstr` |  |  |
| `0x16b` | `0x159` | main | `0x1434fb5a8` / `0x141f46870` | `1 wstr` |  |  |
| `0x16e` | `0x15c` | main | `0x143521508` / `0x14216caa0` | `1 2 c14087fb30 c14087fb30` |  |  |
| `0x16f` | `0x15d` | main | `0x143521988` / `0x1421616e0` | `1 2 wstr` |  |  |
| `0x170` | `0x15e` | main | `0x143521138` / `0x14216ce00` | `1 2 1@18 wstr wstr` |  |  |
| `0x171` | `0x15f` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x178` | `0x166` | main | `0x143520a80` / `0x14216d110` | `1 2 c141f44b60 wstr` |  |  |
| `0x179` | `0x167` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x17a` | `0x168` | main | `0x143520860` / `0x14216d4c0` | `1 c141f44b60 c142186e80` | InstanceGuildPoe2.JoinedId | sent |
| `0x17b` | `0x169` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` | InstanceGuildPoe2.LeftId | sent |
| `0x17c` | `0x16a` | main | `0x143521788` / `0x14216d710` | `1 wstr 8 1 1` | InstanceGuildPoe2.MemberId | sent |
| `0x17d` | `0x16b` | main | `0x1434fb5a8` / `0x141f46870` | `1 wstr` | InstanceGuildPoe2.MemberRemovedId | sent |
| `0x17e` | `0x16c` | main | `0x1435214a8` / `0x14216d9c0` | `1 c141f44b60` | InstanceGuildPoe2.DetailsId | sent |
| `0x186` | `0x174` | main | `0x143520820` / `0x14216dbf0` | `1 4 8@20 (= 13 bytes after the id)` |  |  |
| `0x189` | `0x177` | main | `0x1434fc2a8` / `0x141f4b910` | `1 wstr 1` |  |  |
| `0x18d` | `0x17b` | main | `0x14339fd58` / `0x1415ecb60` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x191` | `0x17f` | main | `0x143520cf8` / `0x14216df30` | `1 c141f59f10` |  |  |
| `0x192` | `0x180` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x193` | `0x181` | world | `0x1435227b8` / `0x141f5a300` | `4 4@10 1@14 2@14 (= 11 bytes after the id)` |  |  |
| `0x194` | `0x182` | main | `0x1435207e0` / `0x142161540` | `1 1 4 (= 6 bytes after the id)` |  |  |
| `0x195` | `0x183` | main | `0x143520e78` / `0x14216e0d0` | `1 4 1 (= 6 bytes after the id)` |  |  |
| `0x196` | `0x184` | main | `0x143521ce8` / `0x1421762d0` | `1 4 4@18 4@1c 1@20 1@20 4@20 (= 19 bytes after the id)` |  |  |
| `0x197` | `0x185` | main | `0x143520dd8` / `0x142176450` | `1 c1426c6c60` |  |  |
| `0x198` | `0x186` | main | `0x143521b68` / `0x141f53ae0` | `1 1 1 1 (= 4 bytes after the id)` |  |  |
| `0x199` | `0x187` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x19d` | `0x18b` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x19e` | `0x18c` | main | `0x1435208e0` / `0x142175ea0` | `1 1 *c1401d78a0 ?c1426c7680 *4@28 *4 *c141e36fe0 1` |  |  |
| `0x1a3` | `0x191` | main | `0x1434fb8a0` / `0x141f47440` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0x1a4` | `0x192` | main | `0x14339fd58` / `0x1415ecb60` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x1a5` | `0x193` | main | `0x143520a20` / `0x1421769a0` | `1 1 ?c14218c8d0 ??@28` |  |  |
| `0x1a7` | `0x195` | main | `0x143520c18` / `0x142176e30` | `1 4 2@18 1@1c 1@1c 1@1c (= 10 bytes after the id)` |  |  |
| `0x1a8` | `0x196` | main | `0x143521018` / `0x142176b80` | `1 1 4 4@1c 1@20 (= 11 bytes after the id)` |  |  |
| `0x1a9` | `0x197` | main | `0x1434fc628` / `0x141f52a50` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x1b1` | `0x19f` | main | `0x143521628` / `0x14216e2a0` | `1 wstr 2` |  |  |
| `0x1b2` | `0x1a0` | main | `0x1434fb5a8` / `0x141f46870` | `1 wstr` |  |  |
| `0x1b4` | `0x1a2` | main | `0x1435209c0` / `0x14216e690` | `1 4 4@30 1@34 1@34 8@34 wstr 1@34 c140143320 c140147df0 c142187010 c140147df0` |  |  |
| `0x1b5` | `0x1a3` | main | `0x143520b00` / `0x14216e950` | `1 c142729650` |  |  |
| `0x1bd` | `0x1ab` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x1c0` | `0x1ae` | world | `0x1435227d8` / `0x142196dd0` | `hdr c141edc580` | own use confirmed | PORTING-POE2.md, "The answers to the skill keys" |
| `0x1c1` | `0x1af` | world | `0x143522ad8` / `0x141f7c290` | `hdr 4 4@20 4@24 (= 23 bytes after the id)` | own aim confirmed | PORTING-POE2.md, "The answers to the skill keys" |
| `0x1c2` | `0x1b0` | world | `0x1435228d8` / `0x142196eb0` | `hdr 4 4@20 4@24 4@28 (= 27 bytes after the id)` | own aim at an object confirmed | PORTING-POE2.md, "The answers to the skill keys" |
| `0x1c3` | `0x1b1` | world | `0x1435227b8` / `0x141f5a300` | `4 4@10 1@14 2@14 (= 11 bytes after the id)` | own key let go | PORTING-POE2.md, "The answers to the skill keys" |
| `0x1c4` | `0x1b2` | world | `0x143522998` / `0x142197000` | `hdr 4 1@20 (= 16 bytes after the id)` | one skill's key let go | PORTING-POE2.md, "The answers to the skill keys" |
| `0x1c8` | `0x1b6` | main | `0x143521ac8` / `0x14216eaf0` | `1 90 (= 91 bytes after the id)` |  |  |
| `0x1c9` | `0x1b7` | main | `0x143521038` / `0x14216ecf0` | `1 c1423cb160 c1423cb160` |  |  |
| `0x1ca` | `0x1b8` | main | `0x143521b08` / `0x14216ef10` | `1 2 4 (= 7 bytes after the id)` |  |  |
| `0x1cb` | `0x1b9` | main | `0x143521b08` / `0x14216ef10` | `1 2 4 (= 7 bytes after the id)` |  |  |
| `0x1cc` | `0x1ba` | main | `0x14339fd58` / `0x1415ecb60` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x1cf` | `0x1bd` | main | `0x1435210f8` / `0x14216fb80` | `1 1 2 2@1a 2@1c (= 8 bytes after the id)` |  |  |
| `0x1d0` | `0x1be` | main | `0x143520fb8` / `0x14216fff0` | `1 1 1 1 1 c141f5c110 ?16 ?16 ?16 ?c141f5c110 ?14 ?14 ?14 ?1 *c142189990 *4 *2 *c1402532d0 *c1423f44c0 *2 *c142160250 *c1421e74c0 *c1423fd250 *c1421e74c0 *1 *1` |  |  |
| `0x1d1` | `0x1bf` | main | `0x143520940` / `0x141f4d1c0` | `1 2 1@18 1@18 1@18 (= 6 bytes after the id)` |  |  |
| `0x1d2` | `0x1c0` | main | `0x1434fb8a0` / `0x141f47440` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0x1d3` | `0x1c1` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x1d4` | `0x1c2` | main | `0x1435210d8` / `0x142170840` | `1 1 ?c14218cf70 ?? c142184cb0 2 1@48` |  |  |
| `0x1d5` | `0x1c3` | main | `0x1434fb8a0` / `0x141f47440` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0x1d6` | `0x1c4` | main | `0x143520c58` / `0x142170b80` | `1 16 (= 17 bytes after the id)` |  |  |
| `0x1d7` | `0x1c5` | world | `0x1435227b8` / `0x141f5a300` | `4 4@10 1@14 2@14 (= 11 bytes after the id)` |  |  |
| `0x1d8` | `0x1c6` | world | `0x1435227b8` / `0x141f5a300` | `4 4@10 1@14 2@14 (= 11 bytes after the id)` |  |  |
| `0x1d9` | `0x1c7` | world | `0x1435227b8` / `0x141f5a300` | `4 4@10 1@14 2@14 (= 11 bytes after the id)` |  |  |
| `0x1da` | `0x1c8` | world | `0x1434fe698` / `0x141f78420` | `hdr 2 ?4@3a ci32 ci32 ci32 ci32 4@20 2@34 1@38` | InstanceSkillsPoe2.ActionStartedId | sent |
| `0x1dc` | `0x1c9` | world | `0x1434fe5a0` / `0x141f78570` | `hdr 4 (= 15 bytes after the id)` |  |  |
| `0x1dd` | `0x1ca` | world | `0x1435227b8` / `0x141f5a300` | `4 4@10 1@14 2@14 (= 11 bytes after the id)` | The object header alone: its waiting action begins now. Comes with every action start of a monster whose `0x1c8` has not the flag `0x400`. A wolf's howl is told so too (`Game_POE2_HOWL_ORDER`): recorded 30 of 30 times with flags `0x880`, a target (24 times another, 6 times the wolf itself) and a `0x1ca`, in the same frame or up to 2.5 s later. No order of a monster in that recording has `0x400` (0 of 27,428). So an ordinary monster's move used where it stands is ordered with `0x80`, its target and a `0x1ca` (`Game_POE2_ORDERS_AS_RECORDED`; before: `0x408`, often without a target): recorded for its shots, spells, slams and cries, at itself for EASInfectedMercArenaTaunt (164 of 165) and BrambleHulkAllyEnrage (4 of 4); derived for skills not in the recording. Not converted: bosses' own files, the arena helpers, and an action whose clip turns and carries its monster. It is not what the Crowbell's rise and door lacked: with it (one fight in our client) neither clip was played either. |  |
| `0x1de` | `0x1cb` | world | `0x1434fe530` / `0x141f789d0` | `hdr 2 4@20 4@20 (= 21 bytes after the id)` | InstanceHeldPoe2.ActionTargetId | sent |
| `0x1df` | `0x1cc` | world | `0x1434fe510` / `0x141f78ad0` | `hdr 2 1@20 (= 14 bytes after the id)` |  |  |
| `0x1e0` | `0x1cd` | world | `0x143522b38` / `0x141f785e0` | `hdr c1419a3de0` | InstanceSkillsPoe2.ActionHitId | sent |
| `0x1e1` | `0x1ce` | world | `0x1435229f8` / `0x141f786b0` | `hdr c141992fd0 1` |  |  |
| `0x1e2` | `0x1cf` | world | `0x143522c58` / `0x141f7b710` | `hdr 1 1 ?ci32 ?4 ?4 ?2@28` | InstanceCombatPoe2.LifeUpdateId | sent |
| `0x1e3` | `0x1d0` | world | `0x143522a38` / `0x141f7b880` | `hdr 1 4 2@24 (= 18 bytes after the id)` | InstanceCombatPoe2.SpiritReservationId | sent |
| `0x1e4` | `0x1d1` | world | `0x143522918` / `0x141f7b900` | `hdr 4 2@20 (= 17 bytes after the id)` |  |  |
| `0x1e5` | `0x1d2` | world | `0x143522a18` / `0x141f7a120` | `hdr 1 ?4 ?4 ?4 c140107ed0 c142c26cc0` |  |  |
| `0x1e6` | `0x1d3` | world | `0x1434fe678` / `0x141f7ca50` | `hdr 1 cu32 ?c1401e5a10 *cu32 *ci32 *c140ec7440` | InstanceCombatPoe2.StatsUpdateId | sent |
| `0x1e7` | `0x1d4` | world | `0x1434fe6b8` / `0x141f78700` | `hdr 1 (= 12 bytes after the id)` |  |  |
| `0x1e8` | `0x1d5` | world | `0x1434fe6b8` / `0x141f78700` | `hdr 1 (= 12 bytes after the id)` | InstanceEquipmentPoe2.ActiveWeaponSetId | sent |
| `0x1e9` | `0x1d6` | world | `0x1434fe6b8` / `0x141f78700` | `hdr 1 (= 12 bytes after the id)` |  |  |
| `0x1ea` | `0x1d7` | world | `0x143522858` / `0x141f7cbd0` | `hdr 1 c140496cf0 1 ?c1421e74c0 ?c140496cf0 ?c1425155d0` |  |  |
| `0x1ed` | `0x1d8` | world | `0x1434fe580` / `0x141f797f0` | `hdr 4 1@20 cu32 ?c1401e5a10 *cu32 *ci32 *c140ec7440` |  |  |
| `0x1ee` | `0x1d9` | world | `0x1434fe580` / `0x141f797f0` | `hdr 4 1@20 cu32 ?c1401e5a10 *cu32 *ci32 *c140ec7440` |  |  |
| `0x1ef` | `0x1da` | world | `0x1434fe6b8` / `0x141f78700` | `hdr 1 (= 12 bytes after the id)` | InstanceSkillsPoe2.SetStanceId: the stance of the ACT, counted from 0 (handler `0x142232390`) | sent |
| `0x1f0` | `0x1db` | world | `0x143522cb8` / `0x141f787a0` | `hdr wstr 1` |  |  |
| `0x1f1` | `0x1dc` | world | `0x143522b58` / `0x141f78890` | `hdr 1 4 4@24 ?4@28` |  |  |
| `0x1f2` | `0x1dd` | world | `0x143522b18` / `0x141f7bdb0` | `hdr 4 4@20 4@24 4@28 (= 27 bytes after the id)` | InstanceMovementPoe2.TeleportId | sent |
| `0x1f3` | `0x1de` | world | `0x143522c98` / `0x141f7bf40` | `hdr 4 4@20 4@24 4@30 4@30 4@30 (= 35 bytes after the id)` |  |  |
| `0x1f4` | `0x1df` | world | `0x1434fe638` / `0x141f79c70` | `hdr 4 1 (= 16 bytes after the id)` |  |  |
| `0x1f5` | `0x1e0` | world | `0x143522a58` / `0x141f7c130` | `hdr 4 4@20 4@24 4@28 1@28 1@28 1@28 (= 30 bytes after the id)` | InstanceMovementPoe2.MoveToId | sent |
| `0x1f6` | `0x1e1` | world | `0x1434e85b8` / `0x141dd89b0` | `hdr 1 (= 12 bytes after the id)` |  |  |
| `0x1f7` | `0x1e2` | world | `0x143522ad8` / `0x141f7c290` | `hdr 4 4@20 4@24 (= 23 bytes after the id)` |  |  |
| `0x1f8` | `0x1e3` | world | `0x143522bd8` / `0x141f7c3d0` | `hdr 4 4@20 4@24 2@24 1@24 (= 26 bytes after the id)` |  |  |
| `0x1f9` | `0x1e4` | world | `0x1435229d8` / `0x141f7b0a0` | `hdr 1 1 4 (= 17 bytes after the id)` | ChestObjectPoe2.OpenedId | sent |
| `0x1fa` | `0x1e5` | world | `0x143522898` / `0x141f7af10` | `hdr 2 (= 13 bytes after the id)` |  |  |
| `0x1fb` | `0x1e6` | world | `0x1434e85b8` / `0x141dd89b0` | `hdr 1 (= 12 bytes after the id)` |  |  |
| `0x1fc` | `0x1e7` | world | `0x1435229b8` / `0x141f7c500` | `hdr 4 4@20 1@20 (= 20 bytes after the id)` |  |  |
| `0x1fd` | `0x1e8` | world | `0x1434fe5a0` / `0x141f78570` | `hdr 4 (= 15 bytes after the id)` |  |  |
| `0x1fe` | `0x1e9` | world | `0x1434fe5a0` / `0x141f78570` | `hdr 4 (= 15 bytes after the id)` |  |  |
| `0x1ff` | `0x1ea` | world | `0x1435228b8` / `0x141f7c710` | `hdr 1 1 1 1 1 1 1 1 1 1 1 1 1 (= 24 bytes after the id)` |  |  |
| `0x200` | `0x1eb` | world | `0x143522bf8` / `0x141f7a960` | `hdr 2 2@20 4@20 2@64 2@60 ?c14025e7d0 ?c14261cf00 ?cu32 ?4 ?1@84 ?2@84 ?4@82 ?c14019fc40 ?4@82 ?2@82 ?2@70 ?4@78 ?1@74 ?2@74 ?c1414a31d0 ?c1421e74c0 ?c1421e74c0 ?1@55 ?2@28 ?c141d83c90 *4@28 ?4@8a ?c14041b1d0 *4@8a` | InstanceBuffsPoe2.AddBuffId | sent |
| `0x201` | `0x1ec` | world | `0x143522898` / `0x141f7af10` | `hdr 2 (= 13 bytes after the id)` | InstanceBuffsPoe2.RemoveBuffId | sent |
| `0x202` | `0x1ed` | world | `0x1434fe6d8` / `0x141f7afa0` | `hdr 2 c141f5bfa0` |  |  |
| `0x203` | `0x1ee` | world | `0x143522938` / `0x141f7bbc0` | `hdr 4 4@20 4@24 4@28 1@2c 1@2c (= 29 bytes after the id)` |  |  |
| `0x204` | `0x1ef` | world | `0x1434e85b8` / `0x141dd89b0` | `hdr 1 (= 12 bytes after the id)` |  |  |
| `0x205` | `0x1f0` | world | `0x143522978` / `0x141f7bcb0` | `hdr (= 11 bytes after the id)` |  |  |
| `0x206` | `0x1f1` | world | `0x143522838` / `0x141f7cdf0` | `hdr 1 ?1 *1 *c141e33f50` | ChestObjectPoe2.BlockageMessage | sent |
| `0x207` | `0x1f2` | world | `0x143522cd8` / `0x1421962c0` | `hdr 2 2@20 4@22 1@24 1@24 4@24 (= 25 bytes after the id)` | InstanceNpcsPoe2.TextAudioId | sent |
| `0x208` | `0x1f3` | world | `0x143522798` / `0x1421964f0` | `hdr c141f5bad0 2 1@38` |  |  |
| `0x209` | `0x1f4` | main | `0x143521d48` / `0x14216f120` | `1 4 2@18 2@1e (= 9 bytes after the id)` |  |  |
| `0x20a` | `0x1f5` | main | `0x143521a48` / `0x14216f420` | `1 1 2 ?4@24 ?4@1c ??@20 ?2@1c ?2@20 ?4@22 ?4@28` |  |  |
| `0x20b` | `0x1f6` | main | `0x143521178` / `0x14216f6e0` | `1 12 (= 13 bytes after the id)` |  |  |
| `0x20c` | `0x1f7` | main | `0x1434fb900` / `0x141f54a50` | `1 4 2@18 (= 7 bytes after the id)` |  |  |
| `0x20d` | `0x1f8` | world | `0x143522af8` / `0x141f7ba10` | `hdr 1@20 1@20 *4@20 *c14015fd20` |  |  |
| `0x20e` | `0x1f9` | world | `0x1434fe708` / `0x141f78d50` | `hdr 4 2@20 2@24 ?4@24 ?ci32 ?ci32 ?c141f7e2e0 ?c1401464a0 ?c14013cc30 ?c141a4fa40 ?c141a465e0 ?c141a465e0 ci32 ci32` | InstanceSkillsPoe2.TriggeredActionId | sent |
| `0x20f` | `0x1fa` | world | `0x1434fe438` / `0x141f791b0` | `hdr 4 2@2c 2@30 ?4@60 4@34 4@20 2@20 4@28 4@28 4@28 4@28 4@28 4@28 ?ci32 ?ci32 ?c141f7e2e0 ?c1401464a0 ?c14013cc30 ?c141a4fa40 ?c141a465e0 ?c141a465e0 ci32 ci32` | InstanceSkillsPoe2.TriggeredAtEventId: 0x1f9 with the clip event that set it off (clip number, time, 16 bits of its name, place, contact_ref) | sent |
| `0x210` | `0x1fb` | world | `0x1434fe4f0` / `0x141f795a0` | `hdr 2 4@20 2@24 1@28 c141f5bfa0` | InstanceSkillsPoe2.DetachedActionId (1.0: wire `0x210`, reader `0x14246c530`, handler `0x142533d20`: makes an action detached from the start; action id, skill, sequence, clone, and what its class reads by +0x498) | sent |
| `0x214` | `0x1fc` | world | `0x1434fe658` / `0x141f796c0` | `hdr 4 2 (= 17 bytes after the id)` |  |  |
| `0x215` | `0x1fd` | world | `0x1434e85b8` / `0x141dd89b0` | `hdr 1 (= 12 bytes after the id)` |  |  |
| `0x216` | `0x1fe` | world | `0x143522bb8` / `0x142194870` | `hdr 1 (= 12 bytes after the id)` | InstanceProtocolPoe2.PauseStateId | sent |
| `0x21c` | `0x201` | main | `0x14339fd58` / `0x1415ecb60` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x21d` | `0x202` | main | `0x143520c78` / `0x14216f8c0` | `1 1 4 c1421d4f00` |  |  |
| `0x21e` | `0x203` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x225` | `0x20a` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x227` | `0x20c` | main | `0x1430a0ed0` / `0x140870780` | `c1408700e0 2` |  |  |
| `0x229` | `0x20e` | main | `0x1430a0ed0` / `0x140870780` | `c1408700e0 2` |  |  |
| `0x22b` | `0x210` | main | `0x1430a0ed0` / `0x140870780` | `c1408700e0 2` |  |  |
| `0x22d` | `0x212` | main | `0x1430a0ed0` / `0x140870780` | `c1408700e0 2` |  |  |
| `0x22f` | `0x214` | main | `0x1430a0ed0` / `0x140870780` | `c1408700e0 2` |  |  |
| `0x231` | `0x216` | main | `0x1430a61c8` / `0x141f58a80` | `c1408700e0 2 c14087fb30 1@38 *c140148120 *c14087fb30 *c1421fd340 *c1401438b0 *c140148120 *c141f606b0 *c140148120` |  |  |
| `0x233` | `0x218` | main | `0x1430a0ed0` / `0x140870780` | `c1408700e0 2` |  |  |
| `0x235` | `0x21a` | main | `0x1430a0ed0` / `0x140870780` | `c1408700e0 2` |  |  |
| `0x237` | `0x21c` | main | `0x1430a8ec8` / `0x1408a5d60` | `c1408700e0 2 c14087fb30 1@38` |  |  |
| `0x239` | `0x21e` | main | `0x1430a0ed0` / `0x140870780` | `c1408700e0 2` |  |  |
| `0x23a` | `0x21f` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x23d` | `0x222` | world | `0x1435227b8` / `0x141f5a300` | `4 4@10 1@14 2@14 (= 11 bytes after the id)` |  |  |
| `0x23e` | `0x223` | world | `0x143522878` / `0x141f79aa0` | `hdr 1 1 (= 13 bytes after the id)` |  |  |
| `0x241` | `0x226` | main | `0x1435211b8` / `0x142171f50` | `1 c142185110 c142185190 1 ?c14218cdd0 *4 *c1426a2030 c1421852a0 1` | InstanceShopPoe2.WornId | sent |
| `0x242` | `0x227` | main | `0x1435215e8` / `0x142172360` | `1 4 ?c142188dd0 *c141f40c20 1` | InstanceShopPoe2.OwnedId | sent |
| `0x243` | `0x228` | main | `0x1435218e8` / `0x1421725f0` | `1 1 cu32 ?c140874090 ?c140874090 ??` | InstanceShopPoe2.HideoutsId | sent |
| `0x244` | `0x229` | main | `0x143520c58` / `0x142170b80` | `1 16 (= 17 bytes after the id)` | InstanceShopPoe2.HideoutUnlocksId | sent |
| `0x24d` | `0x232` | main | `0x143521608` / `0x142172800` | `1 1 c1426a11f0` |  |  |
| `0x24e` | `0x233` | main | `0x143520b40` / `0x1421729b0` | `1 4 c1426a2030` |  |  |
| `0x24f` | `0x234` | main | `0x1434fc628` / `0x141f52a50` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x250` | `0x235` | main | `0x143520840` / `0x142172ba0` | `1 4 c1426a11f0` |  |  |
| `0x251` | `0x236` | main | `0x1434fc628` / `0x141f52a50` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x252` | `0x237` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x254` | `0x238` | main | `0x14351d028` / `0x1420fb240` | `1 1 1 c141f40c20 1` | InstanceMysteryBoxesPoe2.RecordAddedId | sent |
| `0x255` | `0x239` | main | `0x1434fbb30` / `0x141f4f410` | `1 1 1 4 (= 7 bytes after the id)` | InstanceMysteryBoxesPoe2.RecordRemovedId | sent |
| `0x25c` | `0x23f` | main | `0x143520d98` / `0x1421731b0` | `1 c1421876d0 2 ?c14138c120 *4@40 *2 2 ?c141082800 *4 *4` |  |  |
| `0x25f` | `0x242` | main | `0x143520a60` / `0x1408a5f10` | `1 4 8@18 (= 13 bytes after the id)` | InstanceMysteryBoxesPoe2.RevealId | sent |
| `0x260` | `0x243` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x261` | `0x244` | main | `0x1434fc2c8` / `0x141f536f0` | `1 2 2@18 1@1a c141f5c520` |  |  |
| `0x262` | `0x245` | main | `0x1435207c0` / `0x1421735b0` | `1 2 1@18 c141f5bad0` |  |  |
| `0x263` | `0x246` | main | `0x1435219c8` / `0x1421737d0` | `1 1 4 16@1c 16@1c (= 38 bytes after the id)` |  |  |
| `0x268` | `0x24a` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x26f` | `0x24f` | main | `0x143520920` / `0x142161030` | `1 2 c1421d4f00` |  |  |
| `0x270` | `0x250` | main | `0x143520fd8` / `0x14217da40` | `1 2 ?c14218bd00 ?c14218be10 *1 *?` |  |  |
| `0x271` | `0x251` | main | `0x143521c28` / `0x14217dda0` | `1 c142184a50` |  |  |
| `0x275` | `0x255` | main | `0x143521d28` / `0x14217df60` | `1 112 (= 113 bytes after the id)` |  |  |
| `0x280` | `0x260` | main | `0x143521be8` / `0x142173a10` | `1 248 c1423cb160` |  |  |
| `0x281` | `0x261` | main | `0x1435216e8` / `0x142173e90` | `1 5 (= 6 bytes after the id)` |  |  |
| `0x282` | `0x262` | main | `0x143521548` / `0x142173c90` | `1 11 (= 12 bytes after the id)` |  |  |
| `0x283` | `0x263` | main | `0x143521708` / `0x141f593c0` | `1 4 4@18 4@1c 4@20 4@24 4@28 c141f571a0 c141f5ca20` |  |  |
| `0x284` | `0x264` | main | `0x143521118` / `0x142174190` | `1 4 4@18 4@1c 4@20 4@24 4@28 4@2c 4@30 (= 33 bytes after the id)` |  |  |
| `0x285` | `0x265` | main | `0x143520f38` / `0x1421744b0` | `1 4 4@18 4@1c 4@20 4@24 4@28 (= 25 bytes after the id)` |  |  |
| `0x286` | `0x266` | main | `0x1434fc540` / `0x141f47d50` | `1 2 2@18 (= 5 bytes after the id)` |  |  |
| `0x287` | `0x267` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x288` | `0x268` | main | `0x1435219a8` / `0x142174760` | `1 1 20 14 (= 36 bytes after the id)` |  |  |
| `0x28b` | `0x26b` | main | `0x1434fb748` / `0x141f46980` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x28c` | `0x26c` | main | `0x1435208c0` / `0x14217e7b0` | `1 2 ?c141f5d070 *c141f5d600` |  |  |
| `0x28d` | `0x26d` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x28e` | `0x26e` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x28f` | `0x26f` | world | `0x1434fe6b8` / `0x141f78700` | `hdr 1 (= 12 bytes after the id)` |  |  |
| `0x290` | `0x270` | world | `0x143522c78` / `0x142196c90` | `hdr 4 4@20 (= 19 bytes after the id)` |  |  |
| `0x291` | `0x271` | main | `0x1434fbd50` / `0x141f53ae0` | `1 1 1 1 (= 4 bytes after the id)` |  |  |
| `0x295` | `0x275` | main | `0x143520800` / `0x14217e160` | `1 4 2@18 2@1c ?c141e8f010 *2@1c *2@1c *8@1c *1@1c *4@1c` |  |  |
| `0x297` | `0x277` | main | `0x143521ca8` / `0x14217e500` | `1 c141f5c870` |  |  |
| `0x29a` | `0x27a` | main | `0x143521668` / `0x142174950` | `1 1 ?c141e372b0 *c1426b66f0` |  |  |
| `0x29c` | `0x27c` | main | `0x143520e98` / `0x14217ee90` | `1 1 1 1 1 (= 5 bytes after the id)` |  |  |
| `0x29e` | `0x27e` | main | `0x143521828` / `0x14217ec10` | `1 187 (= 188 bytes after the id)` |  |  |
| `0x29f` | `0x27f` | main | `0x143520ac0` / `0x14217e9b0` | `1 c142bccf40 ?c142bcceb0 8 *8` |  |  |
| `0x2a1` | `0x281` | main | `0x143520cb8` / `0x14217f450` | `1 1 2 ?c14041b1d0 *4` |  |  |
| `0x2a2` | `0x282` | main | `0x143521258` / `0x14217f0d0` | `1 4 4@30 ?c140157630 *4@30 *c14015fd20 c140147a50` |  |  |
| `0x2a4` | `0x284` | main | `0x143521308` / `0x14217f5d0` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x2a5` | `0x285` | main | `0x143521308` / `0x14217f5d0` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x2a6` | `0x286` | main | `0x143520980` / `0x14217f7c0` | `1 1 1 1 1 1 (= 6 bytes after the id)` |  |  |
| `0x2a7` | `0x287` | main | `0x14339fd58` / `0x1415ecb60` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x2ab` | `0x28b` | main | `0x143521468` / `0x142174b50` | `1 c14213a2f0` |  |  |
| `0x2ac` | `0x28c` | main | `0x1434fb818` / `0x141f52ba0` | `1 1 1 (= 3 bytes after the id)` |  |  |
| `0x2ae` | `0x28e` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x2b0` | `0x290` | main | `0x1434fb8a0` / `0x141f47440` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0x2b2` | `0x292` | main | `0x1434fb900` / `0x141f54a50` | `1 4 2@18 (= 7 bytes after the id)` |  |  |
| `0x2b5` | `0x295` | world | `0x143522b78` / `0x141f79b80` | `hdr 4 4@24 1@20 (= 20 bytes after the id)` |  |  |
| `0x2b6` | `0x296` | world | `0x1434fe5a0` / `0x141f78570` | `hdr 4 (= 15 bytes after the id)` |  |  |
| `0x2b7` | `0x297` | main | `0x143520ef8` / `0x142174c90` | `1 4 4@18 4@1c 4@20 (= 17 bytes after the id)` |  |  |
| `0x2ba` | `0x29a` | main | `0x14339fd58` / `0x1415ecb60` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x2bb` | `0x29b` | main | `0x143521158` / `0x14217f9a0` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x2bc` | `0x29c` | main | `0x143520bd8` / `0x14217ff90` | `1 c14217fcd0` |  |  |
| `0x2bd` | `0x29d` | main | `0x143520b20` / `0x142180270` | `1 c14217fcd0 4 4@1c 4@20 4@20 4@20 4@20 4@20 1@24 4@24` |  |  |
| `0x2be` | `0x29e` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x2c0` | `0x2a0` | main | `0x1434fb8a0` / `0x141f47440` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0x2c1` | `0x2a1` | main | `0x1434fb900` / `0x141f54a50` | `1 4 2@18 (= 7 bytes after the id)` |  |  |
| `0x2c4` | `0x2a4` | world | `0x143522ab8` / `0x141f7a2b0` | `hdr 4 c1401d59d0 ?c1421e74c0 ?c1421e74c0` |  |  |
| `0x2c5` | `0x2a5` | world | `0x143522818` / `0x141f7a400` | `hdr wstr` |  |  |
| `0x2c6` | `0x2a6` | world | `0x1434fe638` / `0x141f79c70` | `hdr 4 1 (= 16 bytes after the id)` |  |  |
| `0x2cb` | `0x2ab` | main | `0x143521748` / `0x142174e80` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x2cc` | `0x2ac` | main | `0x143521968` / `0x142175600` | `1 1 ?c14218ca10 *1 *1 *2 *1 c14218ac90 ?c142bcceb0 ?c140bd4c80 ?c140bd4c80 c142c3c26c` |  |  |
| `0x2cd` | `0x2ad` | main | `0x1435210b8` / `0x142175aa0` | `1 4 4@18 4@1c 1@20 4@20 (= 18 bytes after the id)` |  |  |
| `0x2d1` | `0x2b1` | main | `0x143520cd8` / `0x142175130` | `1 1 *4 *4 *4 *4 1 1 1` |  |  |
| `0x2d7` | `0x2b7` | main | `0x1434fc128` / `0x141f55960` | `1 c14087fb30` |  |  |
| `0x2da` | `0x2ba` | world | `0x143522a78` / `0x141f5a780` | `hdr 1 ?ci32 ?cu32 ?? ??@28 ?cu32 ??@2c ?1@28 ?cu32 ?@28 1@30 *c1403ba720 ?c141f5db10 *1@38 *1@38 *?@38 *c1417a5910` | InstanceGealPoe2.CallFunctionId | sent |
| `0x2dc` | `0x2bb` | main | `0x1434fb8a0` / `0x141f47440` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0x2dd` | `0x2bc` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x2e0` | `0x2bf` | main | `0x143521568` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x2e1` | `0x2c0` | main | `0x143521c48` / `0x1421772b0` | `1 2 ?c14218c790 ??@28 4@28 4@30` |  |  |
| `0x2e2` | `0x2c1` | main | `0x1435211d8` / `0x1421776d0` | `1 c14036dd60 ?c1421e74c0 *1 *c1423eaee0 *1` |  |  |
| `0x2e6` | `0x2c5` | main | `0x143520bf8` / `0x142177a10` | `1 1 4 (= 6 bytes after the id)` |  |  |
| `0x2e7` | `0x2c6` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x2e8` | `0x2c7` | main | `0x143520c58` / `0x142170b80` | `1 16 (= 17 bytes after the id)` |  |  |
| `0x2e9` | `0x2c8` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x2eb` | `0x2ca` | main | `0x1434fb900` / `0x141f54a50` | `1 4 2@18 (= 7 bytes after the id)` |  |  |
| `0x2f2` | `0x2d1` | main | `0x1434fc248` / `0x141f58f40` | `1 2 4@18 8@18 *c1421fd340 *c141f60910` |  |  |
| `0x2f3` | `0x2d2` | main | `0x1434fc540` / `0x141f47d50` | `1 2 2@18 (= 5 bytes after the id)` |  |  |
| `0x2f4` | `0x2d3` | main | `0x1434fc540` / `0x141f47d50` | `1 2 2@18 (= 5 bytes after the id)` |  |  |
| `0x2f5` | `0x2d4` | main | `0x143520d38` / `0x142177ec0` | `1 cu32 ?c14218c610 *2 *4@28` |  |  |
| `0x2f9` | `0x2d8` | main | `0x143521908` / `0x14217b670` | `1 1 1 1 1 (= 5 bytes after the id)` |  |  |
| `0x2fc` | `0x2db` | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` | InstancePassivesPoe2.GoldId | sent |
| `0x2fd` | `0x2dc` | main | `0x143520f98` / `0x142178190` | `1 4 1@18 (= 6 bytes after the id)` |  |  |
| `0x2fe` | `0x2dd` | main | `0x1435214c8` / `0x142178350` | `1 cu32 ?c140874090 ?c140874090 ??` |  |  |
| `0x2ff` | `0x2de` | main | `0x1434fb8a0` / `0x141f47440` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0x302` | `0x2e1` | main | `0x143521a28` / `0x14217c3f0` | `1 c142187a40 1` | InstanceAsyncTradePoe2.SoldItemsId | sent |
| `0x303` | `0x2e2` | main | `0x1434fbdd0` / `0x141f54350` | `1 cu32 ?c140bf3f60 *4@20 *4@28` | InstanceAsyncTradePoe2.EarningsId | sent |
| `0x304` | `0x2e3` | main | `0x1434fb748` / `0x141f46980` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x306` | `0x2e5` | main | `0x143521528` / `0x14217aff0` | `1 2 4@18 (= 7 bytes after the id)` | InstanceNpcsPoe2.VendorDialogueId | sent |
| `0x308` | `0x2e7` | world | `0x1434e85b8` / `0x141dd89b0` | `hdr 1 (= 12 bytes after the id)` |  |  |
| `0x30c` | `0x2eb` | main | `0x1435211f8` / `0x14217c7d0` | `1 c142186550` |  |  |
| `0x30f` | `0x2ee` | main | `0x143521868` / `0x14217c8e0` | `1 c14087fb30 1 1 1 ?c141f7e4a0 ?c142cca5a0 *4 c141f5b700` |  |  |
| `0x313` | - | world | `0x143522878` / `0x141f79aa0` | `hdr 1 1 (= 13 bytes after the id)` |  |  |
| `0x314` | - | main | `0x1430b5960` / `0x140870050` | `1 4 (= 5 bytes after the id)` |  |  |
| `0x315` | `0x2f1` | main | `0x143521bc8` / `0x142164ec0` | `1 2 1@18 (= 4 bytes after the id)` | InstanceProtocolPoe2.ChangeAreaId | sent |
| `0x316` | `0x2f2` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x317` | `0x2f3` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x318` | `0x2f4` | world | `0x14351ca00` / `0x14010c9b0` | `-` |  |  |
| `0x319` | `0x2f5` | world | `0x143522758` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x31a` | `0x2f6` | main | `0x143521768` / `0x142165030` | `1 c14213a110` |  |  |
| `0x31b` | `0x2f7` | world | `0x143522c38` / `0x141f7b190` | `hdr 4 cu32 ?c140874090 ?c140874090 ??@20` | InstanceProtocolPoe2.CreateObjectId | sent |
| `0x31c` | `0x2f8` | world | `0x143522778` / `0x141f7b390` | `hdr 4 1@20 1@20 ?c140874090 ??@20 cu32 ?c140874090 ?c140874090 ??@20` |  |  |
| `0x31d` | `0x2f9` | world | `0x1435227f8` / `0x141f7b4c0` | `hdr cu32 ?c140874090 ?c140874090 ??` | InstanceProgressionPoe2.ComponentUpdateId | sent |
| `0x31e` | `0x2fa` | world | `0x1435227b8` / `0x141f5a300` | `4 4@10 1@14 2@14 (= 11 bytes after the id)` | InstanceProtocolPoe2.RemoveObjectId | sent |
| `0x31f` | `0x2fb` | world | `0x1434e85b8` / `0x141dd89b0` | `hdr 1 (= 12 bytes after the id)` |  |  |
| `0x320` | `0x2fc` | world | `0x1435227f8` / `0x141f7b4c0` | `hdr cu32 ?c140874090 ?c140874090 ??` |  |  |
| `0x321` | `0x2fd` | world | `0x1435227f8` / `0x141f7b4c0` | `hdr cu32 ?c140874090 ?c140874090 ??` |  |  |
| `0x322` | `0x2fe` | world | `0x1435227f8` / `0x141f7b4c0` | `hdr cu32 ?c140874090 ?c140874090 ??` | InstanceGealPoe2.SetVariablesId | sent |
| `0x323` | `0x2ff` | world | `0x1435228f8` / `0x141f7b580` | `hdr 2 c141f5bfa0` |  |  |
| `0x324` | `0x300` | world | `0x1435228f8` / `0x141f7b580` | `hdr 2 c141f5bfa0` |  |  |
| `0x326` | `0x302` | world | `0x143522898` / `0x141f7af10` | `hdr 2 (= 13 bytes after the id)` |  |  |
| `0x327` | `0x303` | main | `0x1434fbb10` / `0x141f55ca0` | `1 1 ?c141ecebd0 ??@28` |  |  |
| `0x328` | `0x304` | main | `0x1435218c8` / `0x142179ab0` | `1 4 4@18 4@1c 4@20 4@24 4@28 c141e29410 1@2c` |  |  |
| `0x329` | `0x305` | main | `0x143521328` / `0x142179f40` | `1 4 4@18 4@1c 4@20 4@24 4@28 c141e29410 1@2c 1@2c ?c14218af90 *c141e297c0` |  |  |
| `0x32a` | `0x306` | main | `0x1435217e8` / `0x14217a950` | `1 1 ?c1415d8e40 *4@20 *4@18 *1@18 *1@18 ?1@18 ?c1401fe280 *4@78 *4@70 *2@70 *2@70` |  |  |
| `0x32b` | `0x307` | main | `0x1434fb708` / `0x141f51a30` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0x32c` | `0x308` | main | `0x143521ba8` / `0x14217a450` | `1 4 4@74 cu32 ?c141e32fb0 *4@78 *4@78 c141e297c0 1@78` |  |  |
| `0x32d` | `0x309` | main | `0x1434fbac0` / `0x141f49e40` | `1 4 4@18 1@1c (= 10 bytes after the id)` |  |  |
| `0x32e` | `0x30a` | main | `0x1435212a8` / `0x14217aed0` | `1 3 3 (= 7 bytes after the id)` |  |  |
| `0x332` | `0x30b` | main | `0x143521528` / `0x14217aff0` | `1 2 4@18 (= 7 bytes after the id)` |  |  |
| `0x333` | `0x30c` | main | `0x143521098` / `0x14216aa70` | `1 4 4@18 4@1c 4@20 4@24 4@28 4@28 (= 29 bytes after the id)` |  |  |
| `0x334` | `0x30d` | main | `0x143521cc8` / `0x14216ad60` | `1 4 1@18 c1421d4f00 c1421d4f00` |  |  |
| `0x335` | `0x30e` | world | `0x1434fe550` / `0x141f79990` | `hdr 2 4@38 2@3c 1@40 c141f5bfa0` | InstanceSkillsPoe2.ActionDataId (1.0: wire `0x334`, reader `0x14246cc70`, handler `0x1425346da`: an event of such an action; the same fields, the data read by +0x500) | sent |
| `0x337` | `0x30f` | main | `0x1434fb568` / `0x141f58570` | `1 1 2 ??@a018` |  |  |
| `0x339` | `0x311` | main | `0x1434fb8a0` / `0x141f47440` | `1 4 4@18 (= 9 bytes after the id)` |  |  |
| `0x33e` | `0x316` | world | `0x1434fe638` / `0x141f79c70` | `hdr 4 1 (= 16 bytes after the id)` |  |  |
| `0x345` | `0x317` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x346` | `0x318` | world | `0x143522958` / `0x141f79d50` | `hdr 4 2@20 1@24 (= 18 bytes after the id)` |  |  |
| `0x347` | `0x319` | world | `0x143522958` / `0x141f79d50` | `hdr 4 2@20 1@24 (= 18 bytes after the id)` |  |  |
| `0x349` | `0x31b` | world | `0x1434e85b8` / `0x141dd89b0` | `hdr 1 (= 12 bytes after the id)` |  |  |
| `0x34b` | `0x31d` | main | `0x1435214c8` / `0x142178350` | `1 cu32 ?c140874090 ?c140874090 ??` |  |  |
| `0x34d` | `0x31f` | main | `0x14339fd58` / `0x1415ecb60` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x34e` | `0x320` | main | `0x1435213c8` / `0x142179500` | `1 cu32 ?c141e35e90 *4@20 *2@18 *4@18 *4@18 *1@18 c141028f10 c140152c00 c14182fb70 c140152c00 c141046060 c140152c00 c141028ef0 c14010c060 c142c26cc0` |  |  |
| `0x34f` | `0x321` | main | `0x1434fc2a8` / `0x141f4b910` | `1 wstr 1` |  |  |
| `0x352` | `0x324` | world | `0x143522c18` / `0x141f79f90` | `hdr 1 *1 *1 *wstr` | InstanceSkillsPoe2.WeaponRecordsId | sent |
| `0x353` | `0x325` | main | `0x143521d08` / `0x142170df0` | `1 4 ?c140874090 ??` |  |  |
| `0x357` | `0x329` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x367` | `0x339` | main | `0x143520900` / `0x142178580` | `1 cu32 *c140147df0 ?c14218c4a0 ?c14218c5a0 *c1421dc120 1` |  |  |
| `0x36d` | `0x33f` | main | `0x143521a68` / `0x142178960` | `1 4 2@18 4@1c 4@20 (= 15 bytes after the id)` |  |  |
| `0x370` | `0x342` | main | `0x143521448` / `0x142178eb0` | `1 4 c1421879e0` |  |  |
| `0x371` | `0x343` | main | `0x1435208a0` / `0x142179080` | `1 c1421dc120 1` |  |  |
| `0x372` | `0x344` | main | `0x143521058` / `0x142178c50` | `1 4 4@18 c1421878c0 c1421878c0` |  |  |
| `0x373` | `0x345` | main | `0x14339fd58` / `0x1415ecb60` | `1 1 (= 2 bytes after the id)` |  |  |
| `0x375` | `0x347` | main | `0x1434fc498` / `0x141f4f790` | `1 4 4@18 1@1c (= 10 bytes after the id)` |  |  |
| `0x376` | `0x348` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x377` | `0x349` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x378` | `0x34a` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x382` | `0x352` | main | `0x143521078` / `0x14217b230` | `1 1 ?c142189f90 *1@20 *2@20 *2@28` | InstanceCheckpointsPoe2.ListId | sent |
| `0x389` | `0x358` | main | `0x143521238` / `0x14217b9b0` | `1 1 *c140148120 ?c142189d60 *4 *4@28 *1@28 *c141f5c6c0` |  |  |
| `0x38d` | `0x35c` | main | `0x1434fbac0` / `0x141f49e40` | `1 4 4@18 1@1c (= 10 bytes after the id)` |  |  |
| `0x38e` | `0x35d` | main | `0x143520aa0` / `0x14217c0e0` | `1 2 1@18 ?c14218bfa0 *4@18 *4@18 *2@18` |  |  |
| `0x38f` | `0x35e` | main | `0x143520d78` / `0x142177c50` | `1 2 1@18 4@18 (= 8 bytes after the id)` |  |  |
| `0x391` | `0x360` | main | `0x143521648` / `0x14217ccd0` | `1 *cu32 *cu32 1 ?1 ?c141e00370 ?? ?c142184be0` |  |  |
| `0x394` | `0x363` | main | `0x143521c88` / `0x14217cf70` | `1 cu32` |  |  |
| `0x397` | `0x366` | main | `0x1435215a8` / `0x14217d210` | `1 4 4@18 4@1c 4@20 8@24 ?c141b9ead0 *4@38 *4@24 *4@24 *4@24 *c1401654a0 c140147a50` |  |  |
| `0x398` | `0x367` | main | `0x143521348` / `0x14217d4f0` | `1 4 4@18 4@1c (= 13 bytes after the id)` |  |  |
| `0x399` | `0x368` | main | `0x1434fb548` / `0x141f4c190` | `1 (= 1 bytes after the id)` |  |  |
| `0x39a` | `0x369` | main | `0x143521728` / `0x14217d710` | `1 4 4 4 4 (= 17 bytes after the id)` |  |  |
| `0x39c` | `0x36b` | main | `0x1434fb5e8` / `0x141f47ee0` | `1 2 (= 3 bytes after the id)` |  |  |
| `0x39e` | `0x36c` | main | `0x1434fb748` / `0x141f46980` | `1 1 (= 2 bytes after the id)` |  |  |

