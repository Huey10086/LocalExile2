using GameServer.Data.Terrain.Generation;

namespace GameServer.Data.Tests;

public class Poe2TrialTerrainTests
{
    [Theory]
    [InlineData("G2_13")]
    [InlineData("Geode")]
    [InlineData("Sanctum_1_Foyer_1")]
    [InlineData("Sanctum_5")]
    public void Only_numbered_trial_floors_can_use_an_explicit_layout(string area)
    {
        byte[]? NoRead(string _) => throw new InvalidOperationException();
        Assert.Throws<ArgumentOutOfRangeException>(() => Poe2TrialTerrain.Generate(new TerrainCache(NoRead), NoRead, area, 1));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../boss_01")]
    [InlineData("boss_01.arm")]
    public void Reject_paths_before_loading_the_area(string room)
    {
        byte[]? NoRead(string _) => throw new InvalidOperationException();
        Assert.Throws<ArgumentException>(() =>
            Poe2TrialTerrain.Generate(new TerrainCache(NoRead), NoRead, "Sanctum_1", 1, room));
    }

    // Two separate walkable strips. The entrance is in the reward strip. The nearest pad is across a gap.
    static Poe2Level Strips()
    {
        const string room = "Metadata/Terrain/Gallows/Leagues/Sanctum/Level_1/Rooms/Unique/boss_01.arm";
        const string objects = "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/";
        var walk = new byte[60 * 10];
        for (int x = 0; x < 60; x++) walk[2 * 60 + x] = walk[7 * 60 + x] = 1;
        return new("Sanctum_1", 1, 60, 10, walk,
            [new(objects + "SanctumAscendancyDeviceFloor1", null, room, 5, 8, 0),
             new(objects + "FloorEndPortal", null, room, 54, 8, 0)],
            [new(room, 0, 0, 60, 10, 0)], new Dictionary<string, Poe2Entrance>(), 0, 0, [])
        {
            Points = [new("mapboss1", 15, 2, 0, room), new("telepad", 15, 7, 0, room),
                new("telepad", 35, 2, 0, room), new("entrance", 9, 7, 0, room)]
        };
    }

    [Fact]
    public void The_start_pad_reaches_the_boss_and_the_reward_landing_reaches_the_portal()
    {
        var route = Poe2TrialTerrain.FirstFloor(Strips());
        Assert.Equal((35, 2), route.Entry);
        Assert.Equal((15, 2), route.Boss);
        Assert.Equal((5, 7), route.RewardLanding);
        Assert.Equal((54, 8), (route.Exit.X, route.Exit.Y));
    }

    [Fact]
    public void Reject_wrong_floor_missing_or_duplicate_device_and_unreachable_routes()
    {
        var room = Strips();
        Assert.Throws<InvalidDataException>(() => Poe2TrialTerrain.FirstFloor(room with { Area = "Geode" }));
        Assert.Throws<InvalidDataException>(() => Poe2TrialTerrain.FirstFloor(room with { Objects = [] }));
        Assert.Throws<InvalidDataException>(() =>
            Poe2TrialTerrain.FirstFloor(room with { Objects = [.. room.Objects, room.Objects[0]] }));
        room.Walk[7 * 60 + 29] = 0;
        Assert.Throws<InvalidDataException>(() => Poe2TrialTerrain.FirstFloor(room));
        room = Strips();
        room.Walk[2 * 60 + 30] = 0;
        Assert.Throws<InvalidDataException>(() => Poe2TrialTerrain.FirstFloor(room));
    }
}
