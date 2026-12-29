# Build and verify ExileX2

## Offline checks

Use a clean checkout and the .NET 10 SDK. Run from the repository root in PowerShell. Package restore requires network access or a populated NuGet cache.

```powershell
$env:Game_POE2_BUILD = '1.0.1'
$env:LE2_STAGE = $null
$env:LE2_LATER_SEEDS = $null
$env:LE2_LATER_AREAS = $null
dotnet build GameServer.slnx -c Release
if ($LASTEXITCODE) { throw 'Build failed' }
foreach ($suite in 'Core', 'Data', 'Gateway') {
    dotnet test "tests/GameServer.$suite.Tests" -c Release --no-build
    if ($LASTEXITCODE) { throw "Failed suite $suite" }
}
```

The suites cover shared server code as well as PoE2-specific classes. No game files or empty data folders are required. With `LE2_STAGE` unset, the Gateway suite skips tests that require game data, including three [trial route checks](docs/poe2-trials-local.md). The [data generation guide](docs/poe2-1.0.md#generate-a-private-trial-dataset) explains how to prepare a matching stage. Include [all optional inputs and the later-area audit](docs/poe2-1.0.md#run-the-complete-private-suite) to run every private check. A parameterized test can expand into several cases once its data is available.

The client is frozen at [1.0.1, Steam build 27643583](ClientBuild.md). Leave `Game_POE2_BUILD` unset or set it to `1.0.1`; anything else stops the servers and the tests. For private tests, use a stage generated from that build: data of another one stop the test run at once, with a message that names the folder.

While you work, a quick set shows most mistakes in a small part of the time: it leaves out the test methods that take five seconds or more, which carry `[Trait("Speed", "Slow")]`.

```powershell
dotnet test tests/GameServer.Core.Tests -c Release --no-build --filter "Speed!=Slow"
```

The quick set proves nothing about the slow tests. Finished work and every merge still need the full unfiltered run above. `python -B scripts/dev/slow_tests.py --mark <folder with the trx files of a full run>` brings the marks in line with the measured times; without `--mark` it only lists the differences.

xUnit runs the classes side by side, but the tests of one class one after another. Give a long subject several classes with a shared base (`SpiritKitPoe2`, `SkillSurveyKitPoe2`) instead of one partial class.

A test result must not depend on luck or on what runs next to it. A test that sets a server switch, the served areas or an environment variable goes in a class with `[Collection(SharedState.Name)]` that derives from `SharedState` ([tests/Shared](../tests/Shared/SharedState.cs)): those run alone, and the server's static state is put back after each test. `SharedStateGuard` fails for a class that needs this and lacks it, and for a random generator without a seed. `Game_TEST_ORDER=<n>` runs the tests in the n-th random order and `Game_TEST_SEED=<n>` with other rolls. Several test programs can share one suite: with `LE2_TEST_QUEUE=<folder>` each takes the next line of the folder's `units` file (a class or a method) that no other has taken, one test at a time ([QueuedRun](../tests/Shared/QueuedRun.cs)). Tests no line names do not run, so whoever starts it this way must count the results. `tests/tests.runsettings` gives every test program a larger youngest generation; without it almost half the time goes to garbage collection.

For data tools, walkmaps and contributor queue changes, run the following with Python 3.11 or newer. These tests use local synthetic inputs and simulated GitHub responses.

```powershell
python -B -m unittest discover -s scripts/re/poe2 -p "test_*.py"
python -B -m unittest discover -s scripts/walkmaps -p "test_*.py"
python -B scripts/dev/test_poe2_work.py
python -B scripts/dev/test_slow_tests.py
```

## Project map

| Path | Responsibility |
|---|---|
| `src/GameServer.Auth` | Local login, character selection, instance assignment and save operations |
| `src/GameServer.Gateway` | PoE2 connections, simulation, map generation and inventory writes |
| `src/GameServer.Core` | Account rules, protocol records, combat, inventory, progression and world state |
| `src/GameServer.Data` | PoE2 Steam bundle access, terrain and area generation |
| `src/GameServer.Storage` | SQLite saves shared by the two processes |
| `scripts/re/poe2` and `scripts/re/levelgen` | Private data generation and map checks |
| `Agents/roadmap` | Shared task data, contributor guide and interactive tracker |

The default server profile is PoE2 1.0.1, for the [frozen client build](ClientBuild.md). Leave `Game_CLIENT` unset or use `poe2`. Keep `Game_BIND` on loopback because local sessions use a shared development identity. The test suites and data generator do not require launching the game. Active data, private settings and outgoing builds belong outside Git.

[See what works](Status.md) · [Choose a task](Roadmap.md) · [Start an AI contributor](roadmap/START.md)
