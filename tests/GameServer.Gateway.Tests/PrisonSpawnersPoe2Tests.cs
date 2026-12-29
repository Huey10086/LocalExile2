using GameServer.Data.Terrain.Generation;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The spawners of the Abandoned Prison (G4_5_1) and the doors behind them, in the levels of the installed 1.0 bundles: what the table of
/// Agents/docs/poe2-tile-objects.md, "The prison's spawners", says of their numbers and places. The server does not place their monsters.</summary>
[Collection("Private campaign")]
public sealed class PrisonSpawnersPoe2Tests(LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    const string Objects = "Metadata/Terrain/Gallows/Act4/4_5_1/Objects/";

    [LocalWorldTheory]
    [InlineData(1, 30, 13, 4, 79, 5)]
    [InlineData(2, 22, 14, 2, 60, 7)]
    [InlineData(3, 18, 8, 2, 66, 7)]
    public void Each_prison_spawner_but_the_prowlers_has_its_door_behind_it(uint seed, int ground, int upper, int prowler, int prox, int torture)
    {
        var level = LevelGenerator.Generate(bundles.Terrain, Poe2Level.LoadArea(bundles.Read, "G4_5_1"), seed, Poe2Level.DefaultVariant);
        var objects = AreaObjects.AllTileObjects(bundles.Terrain, level);
        List<PlacedTileObject> Of(string type) => [.. objects.Where(o => o.Type == Objects + type)];
        Assert.Equal((ground, upper, prowler, prox, torture), (Of("PrisonSpawnerGround").Count, Of("PrisonSpawnerUpper").Count,
            Of("PrisonSpawnerProwler").Count, Of("PrisonSpawnerProx").Count, Of("TortureSpawnerGround").Count));

        var closed = Of("PrisonDoorClosed");
        AssertOneDoorEach(Of("PrisonSpawnerProx"), Of("PrisonDoorProx"), 9, 9);
        AssertOneDoorEach(Of("PrisonSpawnerGround"), closed, 8, 17.5);
        AssertOneDoorEach(Of("TortureSpawnerGround"), closed, 16, 16);
        AssertOneDoorEach(Of("PrisonSpawnerUpper"), closed, 12, 12);    // the door of the ground spawner before it
        AssertOneDoorEach(Of("PrisonSpawnerUpper"), Of("PrisonTallWallDoorClosed_0"), 24, 24);
        Assert.All(Of("PrisonSpawnerUpper"), u => Assert.Contains(Of("PrisonSpawnerGround"), g => Math.Abs(Distance(u, g) - 4) < 0.1));
        Assert.All(Of("PrisonSpawnerProwler"), p => Assert.True(closed.Min(d => Distance(p, d)) > 21));
        Assert.Equal(prox, Of("PrisonDoorProx").Count);
    }

    static double Distance(PlacedTileObject a, PlacedTileObject b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    // Each one's nearest door is so many cells off, behind the way it faces, and no other's.
    static void AssertOneDoorEach(List<PlacedTileObject> spawners, List<PlacedTileObject> doors, double from, double to)
    {
        var own = spawners.Select(s => (Spawner: s, Door: doors.MinBy(d => Distance(s, d))!)).ToList();
        Assert.All(own, p =>
        {
            Assert.InRange(Distance(p.Spawner, p.Door), from - 0.1, to + 0.1);
            Assert.True((p.Door.X - p.Spawner.X) * Math.Sin(p.Spawner.Rotation) - (p.Door.Y - p.Spawner.Y) * Math.Cos(p.Spawner.Rotation) <= -7.9, $"{p.Spawner}: {p.Door}");
        });
        Assert.Equal(own.Count, own.Select(p => p.Door).Distinct().Count());
    }
}
