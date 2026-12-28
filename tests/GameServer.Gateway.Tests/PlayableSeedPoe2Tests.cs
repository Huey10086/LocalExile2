using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

/// <summary>The seed an entry uses when its own stops the generator (ServerLevelsPoe2.PlayableSeed).</summary>
public class PlayableSeedPoe2Tests : IDisposable
{
    readonly string _folder = Directory.CreateTempSubdirectory("poe2seed").FullName;
    readonly List<string> _log = [];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    ServerLevelsPoe2 Levels(Func<uint, bool> stops, ServerLevelsPoe2.Mode mode = ServerLevelsPoe2.Mode.Fallback) =>
        new(mode, _folder, (area, seed) => stops(seed) ? throw new InvalidOperationException("Mismatching ground types")
            : new Poe2Level(area, seed, 4, 4, new byte[16], [], [], new Dictionary<string, Poe2Entrance>(), 7, 0, []), _log.Add);

    [Fact]
    public async Task A_seed_that_stops_gives_way_to_the_next_that_has_a_level()
    {
        var levels = Levels(seed => seed is 30 or 31);

        Assert.Equal(32u, await levels.PlayableSeed("G1_4", 30));
        Assert.Contains("G1_4 seed 30 has no level: seed 32 instead, for the client too", _log);
        Assert.False((await levels.Load("G1_4", 32)).Failed);
        // Whoever enters the instance later, also after a restart, gets the same level.
        Assert.Equal(32u, await Levels(seed => seed is 30 or 31).PlayableSeed("G1_4", 30));
        Assert.Equal(29u, await levels.PlayableSeed("G1_4", 29));
    }

    [Fact]
    public async Task An_instance_keeps_its_level_when_making_it_again_fails()
    {
        bool broken = false;
        var levels = Levels(seed => broken || seed == 30);
        Assert.Equal(31u, await levels.PlayableSeed("G1_4", 30));
        Assert.Equal(1u, await levels.PlayableSeed("G1_4", 1));
        broken = true;
        for (uint other = 100; other < 100 + ServerLevelsPoe2.Kept; other++) await levels.Load("G1_4", other);   // both levels leave the cache

        Assert.Equal(31u, await levels.PlayableSeed("G1_4", 30));
        Assert.Equal(1u, await levels.PlayableSeed("G1_4", 1));
    }

    // Auth is told the instance's own seed, so a login back finds the same instance, and with it the same replacement.
    [Fact]
    public async Task A_login_back_finds_the_instance_and_its_level()
    {
        ushort area = Poe2Areas.ById("G1_4")!.Hash;
        var registry = new InstanceRegistry { SeedFor = _ => 30 };
        var levels = Levels(seed => seed == 30);
        var first = registry.Enter(area, "Exile");
        uint played = await levels.PlayableSeed("G1_4", first.Seed);
        registry.Leave(first.Id, "Exile");

        var again = registry.Enter(area, "Exile", seed: first.Seed);

        Assert.Equal(first.Id, again.Id);
        Assert.Equal((31u, 31u), (played, await levels.PlayableSeed("G1_4", again.Seed)));
    }

    [Fact]
    public async Task An_area_that_stops_on_every_seed_is_an_error_in_the_log_and_is_searched_once()
    {
        int made = 0;
        var levels = Levels(_ => { made++; return true; });
        Assert.Equal(30u, await levels.PlayableSeed("G5_15", 30));
        string error = Assert.Single(_log, l => l.StartsWith("ERROR", StringComparison.Ordinal));
        Assert.Contains("G5_15 CANNOT BE ENTERED: seed 30 and the next 8", error);
        Assert.Equal(1 + ServerLevelsPoe2.NextSeeds, made);

        Assert.Equal(30u, await levels.PlayableSeed("G5_15", 30));

        Assert.Equal(1 + ServerLevelsPoe2.NextSeeds, made);
    }

    [Fact]
    public async Task The_seed_stays_when_no_other_helps()
    {
        Assert.Equal(30u, await Levels(_ => true).PlayableSeed("G1_4", 30));
        Assert.Equal(30u, await Levels(_ => true, ServerLevelsPoe2.Mode.Off).PlayableSeed("G1_4", 30));
        Assert.Equal(1u, await Levels(seed => seed == uint.MaxValue).PlayableSeed("G1_4", uint.MaxValue));
    }
}
