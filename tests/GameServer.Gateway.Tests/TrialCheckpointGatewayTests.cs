using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

[CollectionDefinition(nameof(TrialCheckpointGatewayTests), DisableParallelization = true)]
public sealed class TrialCheckpointGatewayFixtures;

[Collection(nameof(TrialCheckpointGatewayTests))]
public sealed class TrialCheckpointGatewayTests
{
    [Fact]
    public void Only_an_earned_level_eighty_rematch_changes_the_session_and_never_the_world_area()
    {
        var area = new GameServer.Core.World.Poe2Areas.Area("Sanctum_4", 100, 75, [], Act: 2);
        string[] flags = ["AscendancyPoints4", "AscendancyDevice4Used", "Sanctum-KillBossEntered",
            "local:sekhemas:rematch:pass", "local:sekhemas:rematch:80"];
        Assert.Equal(80, Program.TrialSessionArea(area, flags)!.Level);
        Assert.Equal(75, Program.TrialSessionArea(area, flags[..^1])!.Level);
        Assert.Equal(75, Program.TrialSessionArea(area with { Id = "Sanctum_3" }, flags)!.Level);
        Assert.Equal(75, area.Level);

        // Optional 1.0.1 table test. Use the same variety merge and level lookup as the gateway.
        if (Environment.GetEnvironmentVariable("LE2_TRIAL_UNIQUES") is null ||
            Environment.GetEnvironmentVariable("LE2_STAGE") is not { Length: > 0 } stage) return;
        var varieties = Poe2Monsters.WithLater(Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.DefaultPath)),
            Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.LaterPath)));
        var levels = Poe2Monsters.LoadLevels(Path.Combine(stage, Poe2Monsters.DefaultLevelsPath));
        string id = Assert.Single(Poe2HigherTrials.Guardians(area.Id));
        Poe2Areas.PlacedObject[] roster = [new(id, null, null, 200, 200, 0, Placement: Poe2HigherTrials.Slot(id))];
        bool before = MonsterObjectPoe2.AllowNoDataExtras;
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true;
            var normal = Assert.Single(Poe2Monsters.InArea(roster, varieties, area.Level, levels, []));
            var elite = Assert.Single(Poe2Monsters.InArea(roster, varieties, Program.TrialSessionArea(area, flags)!.Level, levels, []));
            Assert.Equal(75, normal.Level);
            Assert.Equal(80, elite.Level);
            Assert.True(elite.Object.Life > normal.Object.Life);
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = before; }
    }

    [Fact]
    public void Only_the_latest_authenticated_generation_can_resume_the_same_character()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        Assert.Null(Program.TrialCheckpointFor(null, 1));
        Assert.Null(Program.TrialCheckpointFor(Guid.Empty, 1));
        Assert.Null(Program.TrialCheckpointFor(first, 0));
        Assert.NotNull(Program.TrialCheckpointFor(first, 10));
        Assert.NotNull(Program.TrialCheckpointFor(second, 1));
        Assert.NotNull(Program.TrialCheckpointFor(first, 20));
        Assert.Null(Program.TrialCheckpointFor(first, 10));
        Assert.Null(Program.TrialCheckpointFor(first, 20));
        Assert.NotNull(Program.TrialCheckpointFor(second, 2));
    }
}
