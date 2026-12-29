using GameServer.Core.World;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>Where the levels of the installed 1.0 bundles put the Rust King (G1_5) and the Rotten Druid (G1_6).</summary>
[Collection("Private campaign")]
public sealed partial class Act1BossPlacesPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    static string Stage(string path) => LocalStage.Of(path);

    static double Distance((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    static Poe2Areas.PlacedObject[] Bosses(string area, ServerLevelsPoe2.AreaData layout, List<string> log)
    {
        var table = Poe2Bosses.Load(Stage(Poe2Bosses.DefaultPath));
        var spots = table.SpotsOf(area, layout.Bosses, layout.Objects!, [.. layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))]);
        return [.. table.Place(area, layout.Objects!, spots, new HashSet<string>(), log.Add).Skip(layout.Objects!.Count)];
    }

    [LocalWorldFact]
    public void A_rust_king_waits_beside_each_obelisk()
    {
        for (uint seed = 1; seed <= 20; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G1_5", seed));
            var log = new List<string>();
            var kings = Bosses("G1_5", layout, log);
            var obelisks = layout.Objects!.Where(o => o.Type == Poe2QuestObjects.Obelisk).ToList();
            Assert.True(kings.Length == 3 && obelisks.Count == 3, $"seed {seed}: {kings.Length} kings, {obelisks.Count} obelisks; {string.Join("; ", log)}");
            Assert.Equal(3, kings.Select(k => k.Placement).Distinct().Count());
            Assert.All(kings, k => Assert.True(layout.Walkable!(k.X, k.Y), $"seed {seed}: ({k.X}, {k.Y})"));
            // Each obelisk's nearest king is its own.
            Assert.Equal(3, obelisks.Select(o => kings.MinBy(k => Distance((k.X, k.Y), (o.X, o.Y)))!.Placement).Distinct().Count());
            Assert.All(obelisks, o => Assert.InRange(kings.Min(k => Distance((k.X, k.Y), (o.X, o.Y))), 0, 80));
        }
    }

    // The Mud Burrow's wall golems hang on its tiles: no room line places them.
    [LocalWorldFact]
    public void A_golem_waits_at_each_spawner_of_the_mud_burrows_walls()
    {
        for (uint seed = 1; seed <= 5; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G1_3", seed));
            Assert.NotEmpty(layout.TileSpawners);
            var golems = Program.Poe2WithSpawned("test", "G1_3", [], layout.TileSpawners, 4);
            Assert.Equal(layout.TileSpawners.Select(s => (s.X, s.Y)), golems.Select(m => (m.Object.GridX, m.Object.GridY)));
            Assert.All(golems, m => Assert.Equal(Poe2RoomSpawners.MudGolem, m.VarietyId));
        }
    }

    // Those of Ogham Village's houses and of Keth, the Lost City and the Buried Shrines, from the client's TableMonsterSpawners.
    [LocalWorldTheory]
    [InlineData("G1_13_2", Poe2RoomSpawners.ExplodingPigSpawner, 1)]
    [InlineData("G2_4_1", Poe2RoomSpawners.SmallScarabSpawner, 2)]
    [InlineData("G2_4_2", Poe2RoomSpawners.SmallScarabSpawner, 2)]
    [InlineData("G2_4_3", Poe2RoomSpawners.SmallScarabSpawner, 2)]
    public void A_boar_and_two_scarabs_wait_at_each_of_their_spawners(string area, string spawner, int each)
    {
        var varieties = Poe2Monsters.Load(Stage(Poe2Monsters.LaterPath));
        var levels = Poe2Monsters.LoadLevels(Stage(Poe2Monsters.DefaultLevelsPath));
        var skills = Poe2MonsterSkills.Load(Stage(Poe2MonsterSkills.DefaultPath));
        for (uint seed = 1; seed <= 3; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate(area, seed));
            var there = layout.TileSpawners.Where(s => s.Type == spawner).ToList();
            Assert.True(there.Count >= 8 && there.Count == layout.TileSpawners.Count, $"{area} seed {seed}: {there.Count} of {layout.TileSpawners.Count}");
            var spawned = Poe2RoomSpawners.In(layout.TileSpawners);
            var waiting = Poe2RoomSpawners.Waiting(spawned, Poe2Monsters.InArea([.. spawned.Select(s => s.Monster)], varieties, 20, levels, []).Select(m => skills.Equip(m)!));

            Assert.Equal(there.SelectMany(s => Enumerable.Repeat((s.X, s.Y), each)), waiting.Select(m => (m.Object.GridX, m.Object.GridY)));
            Assert.All(waiting, m => Assert.True(m is { Emerge.Emerges: true, ComesAfter: not null, RisesAt: 30, Dormant: false }));
            Assert.Equal(waiting.Count, waiting.Select(m => (m.Object.GridX, m.Object.GridY, m.ComesAfter)).Distinct().Count());
        }
    }

    // The Tomb of the Consort's own spawner is named by no table of the client.
    [LocalWorldTheory]
    [InlineData("G1_9")]
    [InlineData("G1_2")]
    public void A_level_without_a_known_spawner_has_none(string area) =>
        Assert.Empty(ServerLevelsPoe2.From(bundles.Generate(area, 1)).TileSpawners);

    // Fifteen of the three kinds recorded for each obelisk, kept back.
    [LocalWorldFact]
    public void Each_obelisk_has_its_soldiers()
    {
        var layout = ServerLevelsPoe2.From(bundles.Generate("G1_5", 1));
        var notes = new List<string>();
        var soldiers = Program.Poe2ObeliskSoldiers("test", [.. layout.Objects!.Where(o => o.Type == Poe2QuestObjects.Obelisk).Select(o => (o.X, o.Y))], 5, new Random(1), notes);
        Assert.Empty(notes);
        var obelisks = layout.Objects!.Where(o => o.Type == Poe2QuestObjects.Obelisk).ToList();
        Assert.All(obelisks, o => Assert.Equal(GameServer.Core.Protocol.Instance.InstanceSessionPoe2.ObeliskSoldiers, soldiers.Count(s => s.ObeliskSoldier == (o.X, o.Y))));
        Assert.All(soldiers, s => Assert.True(s.Dormant && s.VarietyId.EndsWith("Quest", StringComparison.Ordinal)));
        Assert.Equal(3, soldiers.Select(s => s.VarietyId).Distinct().Count());
        Assert.Equal(45, soldiers.Count);
    }

    [LocalWorldFact]
    public void The_rotten_druid_stands_in_the_grim_tangle_and_not_in_the_unused_root_hollow()
    {
        for (uint seed = 1; seed <= 20; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G1_6", seed));
            var druid = Assert.Single(Bosses("G1_6", layout, []));
            var point = Assert.Single(layout.Points, p => p.Name == "mapboss");
            Assert.Equal((point.X, point.Y), (druid.X, druid.Y));
            Assert.True(layout.Walkable!(druid.X, druid.Y), $"seed {seed}");
        }
        Assert.Empty(Bosses("G1_10", ServerLevelsPoe2.From(bundles.Generate("G1_10", 1)), []));
    }
}
