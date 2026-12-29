# The server against Path of Building

A standing comparison of what the server does with what Path of Building for PoE2 (PoB) expects, for the skills, supports,
curses, passives and item stats of the Essence Drain builds. PoB is a second opinion, not the truth: where it disagrees with
the game data or a skill's text, the data wins and the difference goes on the list of known ones.

## Running it

```
python scripts/pob-parity/pob_parity.py report            # the table of differences, the largest first
python scripts/pob-parity/pob_parity.py report --all      # the matching rows too
POB_PARITY=1 dotnet test tests/GameServer.Core.Tests --filter PobParity
```

Neither needs PoB. Both need the extracted game data in `data/poe2`, or its directory in `POE2_TEST_DATA`. Without
`POB_PARITY=1` (the script sets it) or without the data the tests are skipped, so the normal suite never fails on a difference.
When asked for, `Server_matches_PoB` fails for each case with a difference; `Report` only writes the table.

A row reads: case, quantity, server, PoB, ratio (server / PoB). `none`: the server never did it (the note says what).
The sections are DIFFERENT, MATCHES NOW (listed as known, to take off the list), KNOWN, and with `--all` AS ITS BASE CASE
(the gem alone is as wrong in the same way, so the support or passive itself is right) and MATCH.

## After a change of the cases or a new PoB

```
python scripts/pob-parity/pob_parity.py expected --pob <checkout of PathOfBuilding-PoE2>    # or POB2_ROOT; Windows only
```

runs PoB without its window (its own `lua51.dll`) and writes `tests/GameServer.Core.Tests/PobParity/expected.json`, with PoB's
version. It fails when PoB does not know a gem, support, passive or stat line of a case. About half a minute with `--jobs 5`.

- `cases.lua`: the cases. `skill` (gem name, level, supports) is the measured one, `with` the skills used before it (curses),
  `gear` lines of `{ PoB's text, Stats Id on the server, value }`, `passives` names or graph ids, `config` PoB options, `base`
  the case it is compared with, `want` the quantities.
- `common.lua`: the character and what every case wears.
- `guides.lua`: whole builds, written from PoB build files by `pob_parity.py guides build.xml ...`. Their items are left out,
  and the second weapon set's passives.
- `oracle.lua`: runs in PoB and reads the quantities.

## What is measured

`PobParityBench.cs` builds a session with the same loadout, sends the client's use messages and watches the enemy's life and
the player's pools. Damage is the mean of the lowest and the highest roll; hits are compared without critical hits on both
sides, `critChance` and `critMultiplier` on their own. The tolerances (`Tolerance`) cover whole points, PoB's durations
rounded up to its 0.033 s tick and the steps of the measurement, nothing else.

- The player and the enemy stand at full life. Hexblast is cast on an enemy with Temporal Chains, since it only sets off curses.
- Radii are measured without the fixed slack the server adds to every one, and to the middle of an enemy, as PoB gives them.
- A curse's cast time is not compared: the server answers a curse at once and leaves its cast to the client. For the delay,
  anything within the cast counts as right.
- A cooldown is compared in whole ticks of 0.033 s, as PoB rounds it, without the moment before its end in which the server
  already takes a press.
- Some passives are another one for the Witch (Raw Power, Rapid Recharge). Both sides give hers; the server needs a
  `passive-tree.json` with `classOverrides` for it (`scripts/re/poe2/passive_tree.py`).
- A channel's mana per second is the cost alone: nothing regenerates meanwhile.
- The mana before a use is kept under full, except in the cases with `conditionFullMana`.

## Known differences

`tests/GameServer.Core.Tests/PobParity/known.json` lists the justified ones, each with its reason:

```
{ "case": "Soulrend .*", "quantity": "seconds", "reason": "..." }
```

`case` is a regular expression for the whole name, `quantity` a name or `*`. An entry for a single case that matches again is
reported and fails, so the list cannot go stale. A fault of the server does not belong here.
