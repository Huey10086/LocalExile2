using GameServer.Core.World;
using Cell = (int X, int Y);

namespace GameServer.Data.Terrain.Generation;

public static partial class Poe2TrialTerrain
{
    public sealed record ChallengeRoom(string Kind, Cell Entry, Cell Centre, Cell Exit,
        IReadOnlyList<Cell> Spawns, IReadOnlyList<Cell> Waypoints, IReadOnlyList<Cell> Objectives)
    {
        public IReadOnlyList<Cell> Traps { get; init; } = [];
    }

    // Local sequence, not a client-generated choice tree. Separate templates even for repeated
    // mechanics. Some floor 2 rooms have unsupported outer tile heights in the current generator.
    private static (string Name, string Kind, int X, int Y)[] Plan(string area) =>
    [
        ("arena_01", "endure", 1, 1),
        (area == "Sanctum_2" ? "explore_03" : "explore_01", "reach", 4, 1),
        (area == "Sanctum_2" ? "ritual_02" : "ritual_01", "ritual", 9, 1),
        (area == "Sanctum_2" ? "lair_02" : "lair_01", "lair", 1, 7),
        (area == "Sanctum_3" ? "gauntlet_03" : "gauntlet_01", "gauntlet", 5, 7),
        (area == "Sanctum_2" ? "arena_03" : "arena_02", "endure", 11, 7),
        (area == "Sanctum_2" ? "ritual_03" : "ritual_02", "ritual", 1, 12)
    ];

    /// <summary>The ordered pre-boss rooms. Resolve every marker in its own .arm and reachable
    /// component. These local objectives do not activate native traps, doors or a selection UI.</summary>
    public static IReadOnlyList<ChallengeRoom> ExpeditionRooms(Poe2Level level)
    {
        if (level.Area is not ("Sanctum_1" or "Sanctum_2" or "Sanctum_3" or "Sanctum_4")
            || level.Width <= 0 || level.Height <= 0 || (long)level.Width * level.Height != level.Walk.Length)
            throw new InvalidDataException("Invalid Sekhemas expedition map");
        string prefix = $"Metadata/Terrain/Gallows/Leagues/Sanctum/Level_{level.Area[^1]}/Rooms/";
        var plan = Plan(level.Area);
        if (level.Rooms.Count != plan.Length + 1 || level.Rooms.Count(r =>
            r.Path.Equals(prefix + "Unique/boss_01.arm", StringComparison.OrdinalIgnoreCase)) != 1)
            throw new InvalidDataException("Expected a full Sekhemas expedition");
        var result = new List<ChallengeRoom>();
        foreach (var (name, kind, _, _) in plan)
        {
            string path = $"{prefix}{name.Split('_')[0]}/{name}.arm";
            if (level.Rooms.Where(r => r.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray() is not [var room]
                || room.Code != 0 || room.X < 0 || room.Y < 0 || room.Width <= 0 || room.Height <= 0
                || room.Width > level.Width - room.X || room.Height > level.Height - room.Y
                || level.Rooms.Any(r => r != room && r.X < room.X + room.Width && (long)r.X + r.Width > room.X &&
                    r.Y < room.Y + room.Height && (long)r.Y + r.Height > room.Y))
                throw new InvalidDataException($"Invalid placement of {name}");
            result.Add(ResolveChallenge(level, room, kind));
        }
        return result;
    }

    private static ChallengeRoom ResolveChallenge(Poe2Level level, PlacedArmRoom room, string kind)
    {
        bool Inside(int x, int y) => x >= room.X && x < room.X + room.Width && y >= room.Y && y < room.Y + room.Height;
        bool Open(int x, int y) => Inside(x, y) && level.Walk[y * level.Width + x] != 0;
        int Index(Cell c) => (c.Y - room.Y) * room.Width + c.X - room.X;
        var points = level.Points.Where(p => room.Path.Equals(p.Room, StringComparison.OrdinalIgnoreCase)).ToArray();
        var objects = level.Objects.Where(o => room.Path.Equals(o.Room, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (points.Where(p => p.Name == "telepad").ToArray() is not [var pad] || !Open(pad.X, pad.Y))
            throw new InvalidDataException($"Missing walkable pad in {room.Path}");
        Cell entry = (pad.X, pad.Y);

        // Distance through the walk map matters: some crystals are just across an impassable wall.
        // A baked-in marker can itself be obstructed. Only use a nearby cell in this pad's component.
        var distances = new int[room.Width * room.Height];
        var queue = new Queue<Cell>();
        void Measure(Cell start)
        {
            Array.Clear(distances);
            queue.Enqueue(start);
            distances[Index(start)] = 1;
            while (queue.TryDequeue(out var cell))
            {
                int next = distances[Index(cell)] + 1;
                for (int y = cell.Y - 1; y <= cell.Y + 1; y++)
                for (int x = cell.X - 1; x <= cell.X + 1; x++)
                {
                    if (!Open(x, y) || distances[Index((x, y))] != 0) continue;
                    // GridPath does not let a character cut a blocked diagonal.
                    if (cell.X != x && cell.Y != y && (!Open(cell.X, y) || !Open(x, cell.Y))) continue;
                    distances[Index((x, y))] = next;
                    queue.Enqueue((x, y));
                }
            }
        }
        Measure(entry);

        Cell? Approach(int x, int y)
        {
            if (!Inside(x, y)) return null;
            Cell? found = null;
            int best = 65;
            for (int dy = -8; dy <= 8; dy++)
            for (int dx = -8; dx <= 8; dx++)
            {
                int d = dx * dx + dy * dy;
                Cell p = (x + dx, y + dy);
                if (d >= best || !Inside(p.X, p.Y) || distances[Index(p)] == 0) continue;
                found = p;
                best = d;
            }
            return found;
        }

        Cell[] Markers(string type) => [.. objects.Where(o => o.Type.EndsWith("/" + type, StringComparison.Ordinal))
            .Select(o => Approach(o.X, o.Y) ?? throw new InvalidDataException($"Unreachable {type} in {room.Path}"))
            .Distinct().OrderBy(p => distances[Index(p)])];
        Cell Single(string type) => Markers(type) is [var p] ? p
            : throw new InvalidDataException($"Expected one {type} in {room.Path}");
        var spawns = objects.Where(o => o.Type.Contains("/SanctumSpawnerFloor" + level.Area[^1] + "_", StringComparison.Ordinal))
            .Select(o => Approach(o.X, o.Y)).OfType<Cell>().Distinct().ToArray();
        if (spawns.Length == 0 && kind is "reach" or "gauntlet")
            spawns = [.. points.Where(p => p.Name.Length == 0).Select(p => Approach(p.X, p.Y))
                .OfType<Cell>().Where(p => distances[Index(p)] > 24).Distinct().OrderBy(p => distances[Index(p)])];
        if (spawns.Length == 0) throw new InvalidDataException($"No accessible spawns in {room.Path}");

        Cell[] goals = kind switch
        {
            "endure" => [Single("SanctumEncounterTimer"), Single("SanctumEncounterTimerLever")],
            "reach" => Markers("HourglassLethal"),
            "ritual" => Markers("PortalRitual"),
            "lair" => [Single("SanctumEncounterKillCounter"), .. spawns.OrderBy(p => distances[Index(p)])],
            "gauntlet" => [.. Markers("SanctumGenericLever"), Single("SanctumProxGoal")],
            _ => throw new InvalidDataException("Invalid trial room kind")
        };
        if (goals.Length < 2 || goals.Any(g => g == entry))
            throw new InvalidDataException($"Missing trial objectives in {room.Path}");

        // Choose the next reachable objective by route distance, not marker file order. A gauntlet
        // must finish at its goal and a chalice encounter always begins at its activation marker.
        int limit = kind == "gauntlet" ? goals.Length - 1 : goals.Length;
        for (int i = 1; i < limit - 1; i++)
        {
            Measure(goals[i - 1]);
            int best = i;
            for (int j = i + 1; j < limit; j++)
                if (distances[Index(goals[j])] < distances[Index(goals[best])]) best = j;
            (goals[i], goals[best]) = (goals[best], goals[i]);
        }

        var waypoints = new List<Cell>();
        Cell cursor = entry;
        foreach (var goal in goals)
        {
            var route = GridPath.Route(Open, cursor, goal, 0, maxNodes: 250000);
            if (route[^1] != goal) throw new InvalidDataException($"Unreachable objective {goal} in {room.Path}");
            // Keep each destination within a small pathfinding budget for click-to-move.
            for (int i = 42; i < route.Count - 8; i += 42) waypoints.Add(route[i]);
            waypoints.Add(goal);
            cursor = goal;
        }
        // Only include hazards from this room. Projectile emitters and spike controllers are
        // treated as warning zones by the local session, not spawned as native client traps.
        var traps = objects.Where(o => Path.GetFileName(o.Type).Split('@')[0] is
            "GroundSpikeSpawner" or "BulletHellSpawner" or "LaserCrossBeamSpawner" or
            "PressurePlate_DartLauncher" or "ProjectilePortalSpawner" or "ProxMine" or "TimeRewindSpawner")
            .Select(o => Approach(o.X, o.Y)).OfType<Cell>()
            .Where(p => distances[Index(p)] > 0 && Math.Max(Math.Abs(p.X - entry.X), Math.Abs(p.Y - entry.Y)) > 16)
            .Distinct().ToArray();
        return new(kind, entry, goals[0], goals[^1], spawns, waypoints, goals) { Traps = traps };
    }
}
