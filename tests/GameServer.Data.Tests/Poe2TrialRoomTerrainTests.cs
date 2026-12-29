using GameServer.Data.Terrain.Generation;

namespace GameServer.Data.Tests;

public class Poe2TrialRoomTerrainTests
{
    const string Folder = "Metadata/Terrain/Gallows/Leagues/Sanctum/Level_1/Rooms/";
    const string Objects = "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/";

    private static Poe2Level Map()
    {
        var rooms = new List<PlacedArmRoom>();
        var points = new List<Poe2RoomPoint>();
        var markers = new List<Poe2PlacedObject>();
        string[] names = ["Arena/arena_01", "Explore/explore_01", "Ritual/ritual_01", "Lair/lair_01",
            "Gauntlet/gauntlet_01", "Arena/arena_02", "Ritual/ritual_02", "Unique/boss_01"];
        var walk = new byte[800 * 40];
        for (int i = 0; i < names.Length; i++)
        {
            string room = Folder + names[i] + ".arm";
            int x = 100 * i;
            rooms.Add(new(room, x, 0, 90, 40, 0));
            for (int y = 2; y < 32; y++)
                Array.Fill(walk, (byte)1, y * 800 + x + 5, 80);
            points.Add(new("telepad", x + 8, 12, 0, room));
            points.Add(new("", x + 54, 12, 0, room));
            void Mark(string name, int offset) => markers.Add(new(Objects + name, null, room, x + offset, 12, 0));
            if (i is 0 or 5)
            {
                Mark("SanctumEncounterTimer", 50);
                Mark("SanctumEncounterTimerLever", 56);
                Mark("Spawners/SanctumSpawnerFloor1_Arena_General_01", 62);
            }
            if (i == 1)
            {
                Mark("HourglassLethal", 75);
                Mark("HourglassLethal", 38);
            }
            if (i is 2 or 6)
            {
                Mark("PortalRitual", 50);
                Mark("PortalRitual", 78);
                Mark("Spawners/SanctumSpawnerFloor1_Ritual_01", 60);
            }
            if (i == 3)
            {
                Mark("SanctumEncounterKillCounter", 46);
                Mark("Spawners/SanctumSpawnerFloor1_Lair_Rare_01", 62);
            }
            if (i == 4)
            {
                Mark("SanctumGenericLever", 50);
                Mark("SanctumProxGoal", 79);
            }
        }
        return new("Sanctum_1", 1, 800, 40, walk, markers, rooms, new Dictionary<string, Poe2Entrance>(), 0, 0, [])
            { Points = points };
    }

    [Fact]
    public void Repeated_room_kinds_keep_their_own_spawns_and_a_blocked_timer_uses_a_nearby_landing()
    {
        var map = Map();
        map.Walk[12 * map.Width + 50] = 0;
        var rooms = Poe2TrialTerrain.ExpeditionRooms(map);
        Assert.Equal(7, rooms.Count);
        Assert.NotEqual((50, 12), rooms[0].Centre);
        Assert.Equal((62, 12), Assert.Single(rooms[0].Spawns));
        Assert.Equal((562, 12), Assert.Single(rooms[5].Spawns));
        Assert.Equal((138, 12), rooms[1].Centre);
        Assert.Equal((175, 12), rooms[1].Exit);
        Assert.All(rooms, room => Assert.Equal(room.Exit, room.Waypoints[^1]));
    }

    [Fact]
    public void Unreachable_or_wrong_room_objectives_cannot_be_replaced_by_another_rooms_markers()
    {
        var map = Map();
        var bad = map.Objects[0] with { Room = map.Rooms[5].Path };
        Assert.Throws<InvalidDataException>(() =>
            Poe2TrialTerrain.ExpeditionRooms(map with { Objects = [bad, .. map.Objects.Skip(1)] }));
        Assert.Throws<InvalidDataException>(() =>
            Poe2TrialTerrain.ExpeditionRooms(map with { Rooms = [.. map.Rooms.Skip(1)] }));
        Assert.Throws<InvalidDataException>(() => Poe2TrialTerrain.ExpeditionRooms(map with { Area = "Sanctum_2" }));
        for (int y = 0; y < map.Height; y++) map.Walk[map.Width * y + 25] = 0;
        Assert.Throws<InvalidDataException>(() => Poe2TrialTerrain.ExpeditionRooms(map));
    }

    [Fact]
    public void An_expedition_never_loads_an_unrelated_area()
    {
        byte[]? NoRead(string _) => throw new InvalidOperationException();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Poe2TrialTerrain.GenerateExpedition(new TerrainCache(NoRead), NoRead, "G2_13", 1));
    }
}
