using GameServer.Core.World;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>Where the levels of the installed 1.0 bundles put the Rust King (G1_5) and the Rotten Druid (G1_6).</summary>
[Collection("Private campaign")]
public sealed class Act1BossPlacesPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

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
