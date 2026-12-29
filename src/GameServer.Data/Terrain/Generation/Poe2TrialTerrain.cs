using GameServer.Core.World;

namespace GameServer.Data.Terrain.Generation;

/// <summary>Explicit, server-only reconstruction of Trial of the Sekhemas rooms. Client placement
/// and its room selection message are unverified. Ordinary level requests never select this layout.</summary>
public static partial class Poe2TrialTerrain
{
    // The empty floor graphs in 1.0.1 use an 8 by 12 frame. The second floor points to an airlock
    // instead. Its record extent and its layout need the same frame for the selected room.
    internal sealed record Layout(string Tag, int Width = 8, int Height = 12)
    {
        public IReadOnlyList<(string Tag, int X, int Y)> Challenges { get; init; } = [];

        public void Place(TileGraph graph)
        {
            if (!graph.IsDungeon || graph.Edges.Count != 0 ||
                graph.Nodes is not ([] or [{ Tag: "airlock_1" }]))
                throw new InvalidDataException("Unexpected Sekhemas trial topology");
            (graph.Width, graph.Height) = (Width, Height);
            graph.Nodes = [new GraphNode { X = Challenges.Count == 0 ? graph.CellWidth / 2 : 5 * 23,
                Y = Challenges.Count == 0 ? graph.CellHeight / 2 : 12 * 23,
                Tag = Tag, Orientation = 0, Descriptions = ["default"] }];
            // Separate dungeon components. Only session-controlled transitions can connect them.
            foreach (var extra in Challenges)
                graph.Nodes.Add(new GraphNode { X = extra.X * 23, Y = extra.Y * 23, Tag = extra.Tag, Orientation = 0 });
        }
    }

    /// <summary>Use a floor's local SanctumRooms entry by file stem, e.g. arena_01. Choosing the floor,
    /// serving the zone and issuing rewards all remain caller responsibilities.</summary>
    public static Poe2Level Generate(TerrainCache files, Func<string, byte[]?> read, string areaId, uint seed, string room = "boss_01")
        => GenerateRooms(files, read, areaId, seed, room, expedition: false);

    public static Poe2Level GenerateExpedition(TerrainCache files, Func<string, byte[]?> read, string areaId, uint seed)
        => GenerateRooms(files, read, areaId, seed, "boss_01", expedition: true);

    private static Poe2Level GenerateRooms(TerrainCache files, Func<string, byte[]?> read, string areaId, uint seed,
        string room, bool expedition)
    {
        if (areaId is not ("Sanctum_1" or "Sanctum_2" or "Sanctum_3" or "Sanctum_4"))
            throw new ArgumentOutOfRangeException(nameof(areaId), "Expected a numbered Sanctum floor");
        ArgumentException.ThrowIfNullOrEmpty(room);
        if (room.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            throw new ArgumentException("Expected a room file stem", nameof(room));

        var area = Poe2Level.LoadArea(read, areaId);
        string prefix = $"Metadata/Terrain/Gallows/Leagues/Sanctum/Level_{areaId[^1]}/";
        if (area.Topologies.Count != 1 || !area.Topologies[0].Graph.StartsWith(prefix + "Graphs/", StringComparison.OrdinalIgnoreCase)
            || !area.Topologies[0].Graph.EndsWith(".dgr", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Unexpected topology for {areaId}");
        var rooms = new RawDat(read("Data/Balance/SanctumRooms.datc64") ?? read("Data/SanctumRooms.datc64")
            ?? throw new FileNotFoundException("SanctumRooms.datc64"));
        string folder = prefix + "Rooms/";
        RoomDef Resolve(string name)
        {
            int row = rooms.Find(r =>
            {
                string file = rooms.String(r, 8);
                return file.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
                    && Path.GetFileName(file).Equals(name + ".arm", StringComparison.OrdinalIgnoreCase);
            });
            if (row < 0) throw new ArgumentException($"Unknown trial room for {areaId}", nameof(room));
            string path = rooms.String(row, 8);
            var arm = files.Room(path) ?? throw new FileNotFoundException(path);
            if (string.IsNullOrEmpty(arm.Tag)) throw new InvalidDataException($"Missing room tag for {path}");
            return arm;
        }
        var requested = Resolve(room);
        var layout = new Layout(requested.Tag);
        if (expedition) layout = new Layout(requested.Tag, 15, 17)
        {
            Challenges = [.. Plan(areaId).Select(c => (Resolve(c.Name).Tag, c.X, c.Y))]
        };
        var level = Poe2Level.GenerateArea(files, read, area with { TrialRoom = layout }, seed, false);
        if (!level.Rooms.Any(r => r.Path.Equals(requested.Path, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"The requested room was not placed in {areaId}");
        return level;
    }

    public sealed record BossRoomRoute((int X, int Y) Entry, (int X, int Y) Boss, (int X, int Y) RewardLanding,
        Poe2PlacedObject Altar, Poe2PlacedObject Exit, int Floor, (int X, int Y)? Twin);

    /// <summary>Resolve the first arena's boss-side pad and reward approach from this instance. The terrain
    /// alone does not lock the altar or exit. Both interactions must check completion independently.</summary>
    public static BossRoomRoute FirstFloor(Poe2Level level) => level.Area == "Sanctum_1"
        ? BossFloor(level) : throw new InvalidDataException("Expected the first Sekhemas boss room");

    public static BossRoomRoute BossFloor(Poe2Level level)
    {
        int floor = level.Area switch
        {
            "Sanctum_1" => 1, "Sanctum_2" => 2, "Sanctum_3" => 3, "Sanctum_4" => 4,
            _ => throw new InvalidDataException("Unsupported trial area")
        };
        string room = $"Metadata/Terrain/Gallows/Leagues/Sanctum/Level_{floor}/Rooms/Unique/boss_01.arm";
        const string objects = "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/";
        if (level.Rooms.Count is not (1 or 8) || level.Rooms.Count(r => room.Equals(r.Path, StringComparison.OrdinalIgnoreCase)) != 1
            || level.Width <= 0 || level.Height <= 0 || (long)level.Width * level.Height != level.Walk.Length)
            throw new InvalidDataException("Expected the designated Sekhemas boss room");

        bool Open(int x, int y) => (uint)x < level.Width && (uint)y < level.Height && level.Walk[y * level.Width + x] > 0;
        bool Connected((int X, int Y) a, (int X, int Y) b) =>
            GridPath.Route(Open, a, b, stop: 0) is [.., var end] && end == b;
        Poe2PlacedObject Device(string type) => level.Objects.Where(o => o.Type == objects + type).ToArray() is [var device]
            && room.Equals(device.Room, StringComparison.OrdinalIgnoreCase)
            ? device : throw new InvalidDataException($"Missing or ambiguous trial object {type}");

        (int X, int Y) Spawn(string tag) =>
            level.Points.Where(p => p.Name == tag).ToArray() is [var spawn] &&
                room.Equals(spawn.Room, StringComparison.OrdinalIgnoreCase) && Open(spawn.X, spawn.Y)
                ? (spawn.X, spawn.Y) : throw new InvalidDataException($"No unique walkable {tag}");
        var boss = Spawn(floor <= 2 ? "mapboss1" : "mapboss");
        (int X, int Y)? twin = floor == 2 ? Spawn("mapboss2") : null;
        if (twin is { } other && (other == boss || !Connected(boss, other)))
            throw new InvalidDataException("The two sentinel spawns must be distinct and connected");
        var pad = level.Points.Where(p => p.Name == "telepad" && room.Equals(p.Room, StringComparison.OrdinalIgnoreCase)
                && (p.X, p.Y) != boss && Open(p.X, p.Y))
            .OrderBy(p => Distance(p.X - boss.X, p.Y - boss.Y)).FirstOrDefault(p => Connected((p.X, p.Y), boss))
            ?? throw new InvalidDataException("No reachable arena pad");
        var altar = Device($"SanctumAscendancyDeviceFloor{floor}");
        var exit = Device("FloorEndPortal");
        var reward = Approach(altar);
        var end = Approach(exit);
        if (!Connected(reward, end)) throw new InvalidDataException("Unreachable trial exit");
        // Later devices are absent from the staged object catalogue. The existing floor
        // portal handles onward travel/reward instead. Keep an explicit click to leave.
        if (floor > 1)
        {
            var path = GridPath.Route(Open, end, reward, stop: 0);
            reward = path.FirstOrDefault(p => Math.Max(Math.Abs(p.X - exit.X), Math.Abs(p.Y - exit.Y)) >= 14, reward);
        }
        return new((pad.X, pad.Y), boss, reward, altar, exit, floor, twin);

        static long Distance(long dx, long dy) => dx * dx + dy * dy;

        // The centres of both devices are obstructed. Stay within interaction range, even when another
        // component of the floor is walkable farther from the object.
        (int X, int Y) Approach(Poe2PlacedObject device)
        {
            const int reach = 10;
            var candidates = from x in Enumerable.Range(device.X - reach, 2 * reach + 1)
                             from y in Enumerable.Range(device.Y - reach, 2 * reach + 1)
                             let d = Distance(x - device.X, y - device.Y)
                             where d <= reach * reach && Open(x, y)
                                 && (Open(x - 1, y) || Open(x + 1, y) || Open(x, y - 1) || Open(x, y + 1))
                             orderby d
                             select (x, y);
            return candidates.Cast<(int, int)?>().FirstOrDefault()
                ?? throw new InvalidDataException($"No landing near {device.Type}");
        }
    }
}
