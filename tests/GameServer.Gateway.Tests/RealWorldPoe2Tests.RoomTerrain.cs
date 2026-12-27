using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;
using Cell = (int X, int Y);

namespace GameServer.Gateway.Tests;

public sealed partial class RealWorldPoe2Tests
{
    [LocalWorldFact]
    public void Sekhemas_room_terrain_connects_seven_distinct_rooms_and_a_separate_boss_on_every_floor()
    {
        using var manifest = OpenStage(out _);
        var files = new TerrainCache(bundles.Read);
        string[] expected = ["endure", "reach", "ritual", "lair", "gauntlet", "endure", "ritual"];
        var baseline = Poe2TrialTerrain.Generate(files, bundles.Read, "Sanctum_1", 1);
        for (int floor = 1; floor <= 4; floor++)
        foreach (uint seed in new uint[] { 1, 2 })
        {
            string area = $"Sanctum_{floor}";
            var level = Poe2TrialTerrain.GenerateExpedition(files, bundles.Read, area, seed);
            var boss = Poe2TrialTerrain.BossFloor(level);
            var rooms = Poe2TrialTerrain.ExpeditionRooms(level);
            uint routeSeed = seed == 1 ? 0 : uint.MaxValue;
            var plan = Program.TrialRoomPlan(level, routeSeed: routeSeed);
            var enemies = Program.TrialRoomEnemies(plan).ToArray();
            var walk = ServerLevelsPoe2.From(level).Walkable!;
            Assert.Equal(expected, plan.Select(r => r.Kind));
            Assert.All(plan, r => Assert.Equal(routeSeed, r.RouteSeed));
            Assert.All(plan, r => Assert.NotEmpty(r.Waypoints));
            Assert.NotEmpty(plan.Single(r => r.Kind == "gauntlet").Traps);
            Assert.All(plan.SelectMany(r => r.Traps), p => Assert.True(walk(p.X, p.Y)));
            if (seed == 1)
                Assert.All(Program.TrialRoomPlan(level, routeSeed: null), r =>
                {
                    Assert.Null(r.RouteSeed);
                    Assert.Empty(r.Traps);
                });
            Assert.Equal(plan.Sum(r => r.Guards.Count), enemies.Length);
            Assert.Equal(enemies.Length, enemies.Select(m => m.Placement).Distinct().Count());
            Assert.All(enemies, m => Assert.True(walk(m.X, m.Y)));
            Assert.Equal(floor, boss.Floor);
            Assert.Equal(seed, level.Seed);
            Assert.Equal(8, level.Rooms.Select(r => r.Path).Distinct().Count());
            Assert.Equal(expected, rooms.Select(r => r.Kind));
            Assert.Equal(8, rooms.Select(r => r.Entry).Append(boss.Entry).Distinct().Count());
            Assert.Equal(rooms.Sum(r => r.Spawns.Count), rooms.SelectMany(r => r.Spawns).Distinct().Count());
            TrialReach(level, boss.Entry, boss.Boss, 0);
            TrialReach(level, boss.RewardLanding, (boss.Exit.X, boss.Exit.Y), 14);
            foreach (var room in rooms)
            {
                var pad = Assert.Single(level.Points, p => p.Name == "telepad" && (p.X, p.Y) == room.Entry);
                var arm = Assert.Single(level.Rooms, r => r.Path == pad.Room);
                bool InRoom(Cell p) => p.X >= arm.X && p.X < arm.X + arm.Width && p.Y >= arm.Y && p.Y < arm.Y + arm.Height;
                bool Open(int x, int y) => InRoom((x, y)) && level.Walk[y * level.Width + x] > 0;
                Assert.False(InRoom(boss.Entry));
                Assert.False(InRoom(boss.RewardLanding));
                Assert.True(Open(pad.X, pad.Y));
                Assert.All(room.Traps, p =>
                {
                    Assert.True(Open(p.X, p.Y));
                    Assert.True(Math.Max(Math.Abs(p.X - pad.X), Math.Abs(p.Y - pad.Y)) > 16);
                });
                Assert.NotEmpty(room.Spawns);
                Assert.Equal(room.Centre, room.Objectives.First());
                Assert.Equal(room.Exit, room.Objectives.Last());
                Assert.Equal(room.Exit, room.Waypoints.Last());
                Assert.Equal(room.Objectives, room.Waypoints.Where(room.Objectives.Contains));
                Assert.NotEqual(room.Entry, room.Exit);
                foreach (var spawn in room.Spawns) Assert.True(Open(spawn.X, spawn.Y));
                foreach (var trap in room.Traps) Assert.True(Open(trap.X, trap.Y));
                // The current in-session guide searches at most 60,000 nodes and advances up to
                // 72 cells per command. A winding route must not trap it at a local minimum.
                Cell guided = room.Entry;
                foreach (var target in room.Kind == "endure" ? room.Objectives.Skip(1) : room.Objectives)
                {
                    var seen = new HashSet<Cell>();
                    while (guided != target)
                    {
                        Assert.True(seen.Add(guided) && seen.Count <= 80,
                            $"{area}/{seed} {room.Kind} guide stalled at {guided} for {target}");
                        var leg = GridPath.Route(walk, guided, target, 0, maxNodes: 60000);
                        guided = leg[Math.Min(leg.Count - 1, 72)];
                        Assert.True(InRoom(guided));
                    }
                }
                Cell here = room.Entry;
                int length = 0;
                foreach (var next in room.Waypoints)
                {
                    var path = GridPath.Route(Open, here, next, 0);
                    Assert.Equal(next, path[^1]);
                    length += path.Count - 1;
                    here = next;
                }
                output.WriteLine($"{area}/{seed} {arm.Path.Split('/')[^1]} {room.Entry} -> {room.Exit}, " +
                    $"{room.Spawns.Count} spawns, {room.Objectives.Count} objectives, {room.Waypoints.Count} clicks, {length} steps, {room.Traps.Count} traps");
            }
        }
        var unchanged = Poe2TrialTerrain.Generate(files, bundles.Read, "Sanctum_1", 1);
        Assert.Single(unchanged.Rooms);
        Assert.Equal(baseline.TileHash, unchanged.TileHash);
        Assert.True(baseline.Walk.AsSpan().SequenceEqual(unchanged.Walk));
        Assert.Throws<InvalidDataException>(() => Poe2TrialTerrain.ExpeditionRooms(unchanged));
    }
}
