# What a game update changed (update check)

A game update moves message ids, changes the layout of some messages, moves table rows and breaks the client patches.
Two tools find out what changed:

1. The **static check** compares the new executable with a stored reference of a known build. It only reads files.
2. The **live check** compares what the real client sends to the local Gateway with the layouts the static check read.

The code is in `scripts/re/poe2/update_check/` and
`src/GameServer.Gateway/Poe2ProtocolLog.cs`. Nothing here downloads a build, starts the game or contacts a server other
than the local one.

## Update day

Run these in PowerShell from the repository root. Python needs `capstone`, `numpy`, `pefile` and `unicorn`; the steps
also use the .NET 10 SDK. The example is the update from build 27491293 to 27615557.

**1. Check that Steam has finished.** `buildid` must be the new build and `StateFlags` must be `4`. While an update is
pending or running, the executable can still be the old one or be incomplete.

```powershell
$steam = '<your Steam library>\steamapps'
Select-String -Path "$steam\appmanifest_2694490.acf" -Pattern '"buildid"|"TargetBuildID"|"StateFlags"'
```

**2. Run the static check.** It takes about five minutes and only reads the Steam folder.

```powershell
$env:PYTHONUTF8 = '1'
$game = "$steam\common\Path of Exile 2"
python scripts/re/poe2/update_check/update_check.py compare --base 27491293 --build 27615557 `
    --exe "$game\PathOfExileSteam.exe" --bundles "$game\Bundles2"
```

If it prints `WARNING: this is the same executable`, the update is not installed yet. If the tables cannot be read
(a new bundle format, for example), leave out `--bundles`: the messages, constants, patch sites and login keys are
compared without them. `--no-offence` skips the damage calculators.

**3. Read `Tools/re/out/update-check/27615557/report.md`.** The next section explains it.

**4. Apply the result by hand.** The same folder holds proposals; the tool never writes into `src/`.

| File | Goes into |
|---|---|
| `Poe2WireIds.proposed.cs.txt` | `Poe2WireIds.cs`: a new table and its unpinned ranges |
| `Poe2ClientLayouts.proposed.cs.txt` | the layouts of the client messages |
| `StatKeys.proposed.txt` | `Poe2SkillStatKeys.cs` and the inline keys it lists (a number is found by its stat's name beside it, and only against 1.0.1's own reference) |
| `report.json` | everything, including the evidence of each pair |

`Game_POE2_ID_SHIFTS` takes the table's text form, so the ids can be tried before the source is changed. The data
files must also be generated again from the new bundles ([1.0 guide](poe2-1.0.md)).

**5. Do the live check** for the messages under "Check live" (below).

**6. Store the new build as a reference** once a person has reviewed the id table, so that the next update can be
compared with it. Commit the file it writes.

```powershell
python scripts/re/poe2/update_check/update_check.py reference --build 27615557 --sites-from 27491293 `
    --exe "$game\PathOfExileSteam.exe" --bundles "$game\Bundles2" `
    --shifts '<the reviewed table, e.g. 0d:5,55:11,...>' --layouts <the reviewed Poe2ClientLayouts file>
```

## Reading the report

| Section | Meaning |
|---|---|
| Check live | The messages only the real client can settle: a changed layout, a weak match or no match. Client messages come first, because one wrong length breaks everything the client sends after it. |
| Safe to apply | One strong content match and the same layout, constants that every place agrees on, patch sites that all match once. |
| Needs review | Changed layouts field by field, weaker matches, tables whose rows or columns changed, offence calculators with other results. |
| Unknown | Nothing identifies the message in both builds. "Only place" follows from the order of the ids alone; the tool never uses it as a mapping. |

How sure a pair is:

- **unique**: a fingerprint that only this message has in both builds (its writer, reader, handler or builder).
- **alike**: the code is similar and clearly more so than the next candidate; both scores are in the evidence.
- **weak**: one shared feature only, such as a string or a common reader, that fits the order of the ids.

"Same layout" compares the order and sizes of the fields. A field that keeps its size and changes its meaning is not
noticed. A compiler that only orders the code differently can show as a changed layout, so read the writer first.

Some things the report does not cover:

- The **login connection** (ids 1 to 0x49, with a factory of its own). Only the login key blobs are checked.
- Whether a message the server builds is still *right*: only its id and the reader's field sizes are compared.
- Animations, terrain and other data beyond the table sizes and rows.

## How it finds things

No address is fixed. The analysis starts at the four `ws2_32` byte order imports, which lead to the message writers, the
raw reads, the allocator and the two message factories. Every function gets a fingerprint: a hash of its instructions with
relocated operands masked, one that adds what it calls, and hashed groups of four mnemonics for the "alike" score.
The build has no RTTI names for messages, so there are none to use.

Constants (the skill id base, the skill slots' row, the no-weapon type) are read at stored places: a function's
fingerprint, an instruction number and a hash of its neighbours. If the places disagree, the constant is unknown.

A reference (`references/<build>.json.gz`) holds hashes, ids, field sizes and row name hashes. It contains no game code,
no decompiled text and no strings of the client, so old executables are not needed again.

## Accuracy

The check was run from 26744644 to 27491293, a large update whose table had been worked out by hand.

| | Result |
|---|---|
| Messages paired | 444 of 726: 358 safe, 86 to review |
| Pairs that contradict the table made by hand | 0 |
| Unknown | 282, of which 245 have an "only place" that agrees with the table and 37 have several, always including the right one |
| Changed layouts | All of the changes found by hand appear, 0x5f, 0x1eb, 0x2f7 and 0x362 (old wire) under Unknown with their "only place" |
| Changed layout with only a list of places | 0x247, 0x1fc and 0x2bb: the report lists the candidates and their layouts |

Of the 23 entries in the table made by hand, the proposed table has 15 alike, starts six a few ids later and lacks two (0x1ff, 0x36c). At those places the first ids are
unknown, and the tool does not claim them. One consequence: in the proposed table an unpinned id gets the shift
of the range below it, which can be wrong. Check the ids listed as unpinned.

As a second run, 27491293 was compared with itself: 638 of 767 messages paired, all with themselves, no changed layout,
the patch sites, constants and login keys fitted, and 11 messages were left to check live. That is the least a small update can leave.
No small update between two different builds has been tested yet.

`python -m unittest discover -s scripts/re/poe2/update_check -p "test_*.py"` repeats the comparison from the stored
references. It also removes, alters and swaps entries and checks that they come out as unknown and never as a wrong pair.

## The live check

Start the Gateway with these variables. The recorder is off without the first one.

| Variable | |
|---|---|
| `Game_POE2_PROTOCOL_LOG` | the file to append to, one JSON line per client message |
| `Game_POE2_PROTOCOL_SOURCE` | `client` when the real game plays, `headless` for a test client |

Set the reviewed ids first (`Game_POE2_ID_SHIFTS`): the recorder recognises sensitive messages by their id. It writes
those (ticket, shop and account strings, error reports) without a body, blanks the connection's ticket everywhere and
replaces plain text with `x`. With a wrong id table, or for text outside ASCII, this can miss something, so keep the
file private and do not attach it to an issue. The login connection is never recorded.

Then compare each recorded message with its static layout: it has to use up the bytes exactly. `update_check.py layouts --build <build>` writes the
layouts of a stored reference as JSON (step 6 comes first; it only finds a reference in `references/`). The program that did the comparison is part
of separate test tools and is not in this repository. A recording of a test client proves nothing: it sends what this code already believes.

Play the actions by hand: moving, each skill and flask, picking up, dialogue, buying and selling, the stash, the waypoint, respawning,
equipping, cutting a gem and allocating a passive.
