using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    [LocalWorldFact]
    public void Sekhemas_rooms_are_floor_specific_and_do_not_mutate_the_shared_terrain_cache()
    {
        using var manifest = OpenStage(out var stage);
        var types = Poe2QuestObjects.Merge(Poe2ServerObjects.WithLater(
            Poe2ServerObjects.Load(Path.Combine(stage, Poe2ServerObjects.DefaultPath)),
            Poe2ServerObjects.LoadLater(Path.Combine(stage, Poe2ServerObjects.LaterPath)), liveLayoutsOnly: true, []),
            Poe2QuestObjects.Load(Path.Combine(stage, Poe2QuestObjects.DefaultPath)), trials: true);
        var files = new TerrainCache(bundles.Read);
        var ordinary = Poe2Level.Generate(files, bundles.Read, "Sanctum_2", 1);
        foreach (string area in new[] { "Sanctum_1", "Sanctum_2", "Sanctum_3", "Sanctum_4" })
        foreach (uint seed in new uint[] { 1, 2 })
        {
            var level = Poe2TrialTerrain.Generate(files, bundles.Read, area, seed);
            var challenge = Poe2TrialTerrain.BossFloor(level);
            Assert.Equal(area[^1] - '0', challenge.Floor);
            Assert.Equal(area == "Sanctum_2", challenge.Twin != null);
            var placed = Program.SekhemasBossPlacement(challenge);
            Assert.Equal(area == "Sanctum_2" ? 2 : 1, placed.Count);
            Assert.Equal(placed.Count, placed.Select(m => m.Placement).Distinct().Count());
            Assert.NotEqual(challenge.Boss, challenge.Entry);
            Assert.Equal(area, level.Area);
            Assert.Equal(seed, level.Seed);
            Assert.EndsWith($"/Level_{area[^1]}/Rooms/Unique/boss_01.arm", Assert.Single(level.Rooms).Path);
            Assert.Contains(level.Points, p => p.Name.StartsWith("mapboss", StringComparison.Ordinal));
            Assert.Contains(level.Objects, o => o.Type.EndsWith($"/SanctumAscendancyDeviceFloor{area[^1]}", StringComparison.Ordinal));
            Assert.Contains(level.Objects, o => o.Type.EndsWith("/FloorEndPortal", StringComparison.Ordinal));
            output.WriteLine($"BOSS {area} seed={seed} hash={level.TileHash} cells={level.Walk.Count(c => c != 0)}");
            if (area == "Sanctum_1")
            {
                TrialDevices(bundles.Generate("G2_13", seed), bundles.Generate("Sanctum_1_Foyer_1", seed), types);
                var route = Poe2TrialTerrain.FirstFloor(level);
                var altar = TrialDevice(level, types, "SanctumAscendancyDeviceFloor1");
                Assert.Equal((route.Altar.X, route.Altar.Y), (altar.GridX, altar.GridY));
                var flags = new HashSet<string> { "HaveAscendancy", "AscendancyDevice1Used" };
                var used = altar.ForFlags(flags);
                Assert.Equal(1, used.State("label_description"));
                Assert.Equal(1, used.State("activated"));
                Assert.False(used.Blob().AsSpan().SequenceEqual(altar.ForFlags(new HashSet<string>()).Blob()));
                TrialReach(level, route.RewardLanding, (altar.GridX, altar.GridY), 10);
                TrialReach(level, route.RewardLanding, (route.Exit.X, route.Exit.Y), 6);
                bool Open(int x, int y) => (uint)x < level.Width && (uint)y < level.Height && level.Walk[y * level.Width + x] > 0;
                Assert.True(Open(route.Entry.X, route.Entry.Y));
                Assert.True(Open(route.RewardLanding.X, route.RewardLanding.Y));
                Assert.NotEqual(route.Boss, route.Entry);
                Assert.Equal(route.Boss, GridPath.Route(Open, route.Entry, route.Boss, 0)[^1]);
                output.WriteLine($"ROUTE {route.Entry} → {route.Boss} → {route.RewardLanding}");
                var again = Poe2TrialTerrain.Generate(files, bundles.Read, area, seed);
                Assert.Equal(level.TileHash, again.TileHash);
                Assert.True(level.Walk.AsSpan().SequenceEqual(again.Walk));
            }
            var arena = Poe2TrialTerrain.Generate(files, bundles.Read, area, seed, "arena_01");
            Assert.EndsWith($"/Level_{area[^1]}/Rooms/Arena/arena_01.arm", Assert.Single(arena.Rooms).Path);
            Assert.True(arena.Walk.AsSpan().IndexOfAnyExcept((byte)0) >= 0);
            Assert.Throws<InvalidDataException>(() => Poe2TrialTerrain.FirstFloor(arena));
        }
        var unchanged = Poe2Level.Generate(files, bundles.Read, "Sanctum_2", 1);
        Assert.Equal(ordinary.TileHash, unchanged.TileHash);
        Assert.True(ordinary.Walk.AsSpan().SequenceEqual(unchanged.Walk));
        Assert.Throws<ArgumentException>(() => Poe2TrialTerrain.Generate(files, bundles.Read, "Sanctum_1", 1, "unknown_room"));
    }

    static ServerObjectPoe2 TrialDevice(Poe2Level level, IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types, string name)
    {
        var layout = ServerLevelsPoe2.From(level);
        var objects = Poe2Areas.WithTileNpcs(layout.Objects!, layout.TileNpcs);
        var placed = Poe2ServerObjects.InArea(objects, types, []);
        var device = Assert.Single(placed, o => o.TypePath.EndsWith("/" + name, StringComparison.Ordinal));
        Assert.Contains("InteractionAction", device.Components);
        Assert.True(device.Present(new HashSet<string>()));
        Assert.NotEmpty(device.ForFlags(new HashSet<string>()).Blob());
        return device;
    }

    static void TrialReach(Poe2Level level, (int X, int Y) start, (int X, int Y) target, int reach)
    {
        bool Open(int x, int y) => (uint)x < level.Width && (uint)y < level.Height && level.Walk[y * level.Width + x] > 0;
        Assert.True(Open(start.X, start.Y), $"{level.Area} blocked start {start}");
        var end = GridPath.Route(Open, start, target, reach, maxNodes: 100000)[^1];
        int dx = end.X - target.X, dy = end.Y - target.Y;
        Assert.True(dx * dx + dy * dy <= reach * reach, $"{level.Area} seed {level.Seed}, {start} reached {end} for {target}");
    }

    static void TrialDevices(Poe2Level approach, Poe2Level foyer, IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types)
    {
        var real = TrialDevice(approach, types, "SanctumRelicDevice");
        var dummy = TrialDevice(approach, types, "SanctumRelicDeviceDummy");
        Assert.Equal((real.GridX, real.GridY), (dummy.GridX, dummy.GridY));
        var key = new HashSet<string> { "SanctumKeyHeldBefore" };
        Assert.Equal(1, dummy.ForFlags(key).State("interactable"));
        key.Add("A2AscendancyQuestBegun");
        Assert.Equal(0, dummy.ForFlags(key).State("visible"));
        var start = Assert.Single(approach.Points, p => p.Name == "default");
        TrialReach(approach, (start.X, start.Y), (real.GridX, real.GridY), 10);

        var entry = Assert.Single(foyer.Points, p => p.Name == "default");
        var door = Assert.Single(foyer.Objects, o => o.Type.EndsWith("/AreaTransition_Sanctum", StringComparison.Ordinal));
        TrialReach(foyer, (entry.X, entry.Y), (door.X, door.Y), 0);
    }
}
