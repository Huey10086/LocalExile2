using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

partial class Program
{
    // This local encounter variant is opt-in. The stock client has not verified the server's
    // room selection. Never replace campaign levels or expose every Sanctum area indiscriminately.
    internal static bool TrialRoutesEnabled => Environment.GetEnvironmentVariable("Game_POE2_TRIALS") == "1"
        && Environment.GetEnvironmentVariable("Game_POE2_CAMPAIGN_EXITS") == "1"
        && ServerLevelsPoe2.ModeOf(Environment.GetEnvironmentVariable("Game_POE2_SERVER_LEVELS")) != ServerLevelsPoe2.Mode.Off
        && Poe2LaterActsOn && Poe2QuestObjectsOn && Poe2AscendancyOn && Poe2PassiveRulesOn && Poe2Bosses.Enabled;
    internal static bool TrialChallengesEnabled => TrialRoutesEnabled &&
        Environment.GetEnvironmentVariable("Game_POE2_TRIAL_CHALLENGES") == "1";
    internal static bool TrialExpeditionsEnabled => TrialChallengesEnabled &&
        Environment.GetEnvironmentVariable("Game_POE2_TRIAL_EXPEDITIONS") == "1";
    internal static bool TrialPathsEnabled => TrialExpeditionsEnabled &&
        Environment.GetEnvironmentVariable("Game_POE2_TRIAL_PATHS") == "1";

    private const string TrialFoyer = "Sanctum_1_Foyer_1";
    private const string TrialFloor = "Sanctum_1";

    internal static Poe2Areas.Area? TrialSessionArea(Poe2Areas.Area? area, IReadOnlyCollection<string> flags) =>
        area?.Id == Poe2HigherTrials.Zarokh && area.Level == 75 && InstanceSessionPoe2.IsEliteTrial(flags)
            ? area with { Level = 80 } : area;

    internal static bool GenerateTrialFloor(string id) => id == TrialFloor
        ? TrialRoutesEnabled : Poe2HigherTrials.IsFloor(id) && TrialChallengesEnabled;

    private static bool TrialArea(string id) => id is "G2_2" or "G2_13" or TrialFoyer or TrialFloor
        or Poe2ChaosTrial.Airlock or Poe2ChaosTrial.Arena or Poe2ChaosTrial.Wetlands || Poe2HigherTrials.IsFloor(id);

    internal static void IncludeTrialAreas(List<Poe2Areas.Area> areas, Func<string, byte[]?> read, bool higher = false, bool expeditions = false)
    {
        var data = read("Data/Balance/WorldAreas.datc64") ?? read("Data/WorldAreas.datc64");
        if (data is null || !areas.Any(a => a.Id == "G2_13")) return;
        var rows = Poe2Campaign.WorldAreas(data);
        var pair = rows.Where(a => a.Id is TrialFloor or TrialFoyer).ToArray();
        if (pair.Length != 2 || pair.Select(a => a.Id).Distinct().Count() != 2 || pair[0].Hash == pair[1].Hash ||
            pair.Any(r => r.Hash == 0 || r.Topologies == 0 || areas.Concat(Poe2Areas.Act1).Any(a => a.Hash == r.Hash || a.Id == r.Id))) return;
        areas.AddRange(pair.Select(r => new Poe2Areas.Area(r.Id, r.Hash, (byte)Math.Clamp(r.Level, 1, 100),
            r.Id == TrialFoyer ? ["G2_13", TrialFloor] : ["G2_13"], Act: 2)));
        if (!higher) return;
        var extra = rows.Where(a => Poe2HigherTrials.IsFloor(a.Id)).ToArray();
        if (extra.Length != 3 || extra.Select(a => a.Id).Distinct().Count() != 3 ||
            extra.Select(a => a.Hash).Distinct().Count() != 3 ||
            extra.Any(r => r.Hash == 0 || r.Topologies == 0 || areas.Concat(Poe2Areas.Act1).Any(a => a.Hash == r.Hash || a.Id == r.Id))) return;
        areas.AddRange(extra.Select(r => new Poe2Areas.Area(r.Id, r.Hash,
            (byte)(expeditions ? r.Id switch { Poe2HigherTrials.Twins => 45, Poe2HigherTrials.Ashar => 60, _ => 75 }
                : Math.Clamp(r.Level, 1, 100)),
            r.Id == Poe2HigherTrials.Twins ? ["G2_13", Poe2HigherTrials.Ashar] : ["G2_13"], Act: 2)));
    }

    internal static IReadOnlyList<Poe2Areas.PlacedObject> SekhemasBossPlacement(Poe2TrialTerrain.BossRoomRoute route)
    {
        if (route.Floor == 1)
            return [new(InstanceSessionPoe2.SekhemasBoss, null, null, route.Boss.X, route.Boss.Y, 0,
                Placement: InstanceSessionPoe2.SekhemasBossSlot)];
        var roster = Poe2HigherTrials.Guardians($"Sanctum_{route.Floor}");
        return [.. roster.Select((id, i) =>
        {
            var pos = i == 0 ? route.Boss : route.Twin ?? throw new InvalidDataException("No twin spawn");
            return new Poe2Areas.PlacedObject(id, null, null, pos.X, pos.Y, 0, Placement: Poe2HigherTrials.Slot(id));
        })];
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, SekhemasCheckpointPoe2> TrialCheckpoints = new();
    internal static SekhemasCheckpointPoe2.Lease? TrialCheckpointFor(Guid? character, ulong session) =>
        character is Guid id && id != Guid.Empty && session != 0
            ? TrialCheckpoints.GetOrAdd(id, _ => new()).Open(session) : null;

    // Carry only the same character's in-memory run across the direct Twins -> Ashar portal.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, SekhemasCarryPoe2> TrialCarries = new();
    private static SekhemasCarryPoe2? TrialCarryFor(Guid? owner, string id)
    {
        if (owner is not Guid key) return null;
        TrialCarries.TryRemove(key, out var prior);
        if (id == Poe2HigherTrials.Twins) return TrialCarries[key] = new();
        return id == Poe2HigherTrials.Ashar ? prior : null;
    }

    internal static IReadOnlyList<Poe2TrialRoom> TrialRoomPlan(Poe2Level level)
    {
        // Auth normally reuses a stable campaign seed. Randomise only the order, never the
        // layout that must match the client. The chat seed can be pinned to replay a report.
        if (!TrialPathsEnabled) return TrialRoomPlan(level, null);
        uint seed = uint.TryParse(Environment.GetEnvironmentVariable("Game_POE2_TRIAL_PATH_SEED"), out var pinned)
            ? pinned : (uint)Random.Shared.NextInt64(1L << 32);
        return TrialRoomPlan(level, seed);
    }

    internal static IReadOnlyList<Poe2TrialRoom> TrialRoomPlan(Poe2Level level, uint? routeSeed) =>
        [.. Poe2TrialTerrain.ExpeditionRooms(level).Select(r =>
            new Poe2TrialRoom(r.Kind, r.Entry, r.Centre, r.Objectives, r.Spawns)
            {
                RouteSeed = routeSeed,
                Traps = routeSeed.HasValue ? r.Traps : [],
                Waypoints = routeSeed.HasValue ? r.Waypoints : []
            })];

    internal static IEnumerable<Poe2Areas.PlacedObject> TrialRoomEnemies(IReadOnlyList<Poe2TrialRoom> rooms)
    {
        // Restrict the local roster to non-emerging Sanctum varieties from this build.
        string[] types = ["DemonSpiders/MeleeSpider", "SerpentClanMonster/SerpentClan1",
            "RisenArbalest", "SaltGolem/SaltGolemNoEmerge"];
        for (int i = 0; i < rooms.Count; i++)
        {
            var room = rooms[i];
            var positions = room.Guards;
            for (int j = 0; j < positions.Count; j++)
            {
                var p = positions[j];
                var monster = room.Kind switch
                {
                    "ritual" => "SerpentClanMonster/SerpentClanCaster",
                    "lair" => types[3],
                    _ => types[(i + j) % 3]
                };
                yield return new Poe2Areas.PlacedObject($"Metadata/Monsters/{monster}SanctumTrial", null, null, p.X, p.Y,
                    0, Placement: Poe2TrialRoom.Slot(i, j));
            }
        }
    }

    private static IReadOnlyList<Poe2Monster> PrepareRoomGuards(IReadOnlyList<Poe2Monster> monsters,
        IReadOnlyList<Poe2TrialRoom> rooms, Random random)
    {
        var rares = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < rooms.Count; i++)
        {
            var room = rooms[i];
            int count = room.Guards.Count;
            for (int j = 0; j < count; j++)
                if (room.Kind == "lair" || room.Kind == "endure" && j % 3 == 0)
                    rares.Add(Poe2TrialRoom.Slot(i, j));
        }
        return [.. monsters.Select(m =>
        {
            if (!Poe2TrialRoom.IsGuard(m.Placement)) return m;
            if (rares.Contains(m.Placement!) && Poe2MonsterMods.Value.Affixes.Count > 0)
                m = Poe2MonsterRarity.With(m, Poe2MonsterRarity.Roll(Poe2MonsterMods.Value,
                    m.VarietyId, m.Level, MonsterRarity.Rare, random));
            return m with { Dormant = true };
        })];
    }

    // Use only markers belonging to the generated room. Leave an exit back to the temple
    // at both stages. An early departure is a failed attempt and cannot spend the key.
    internal static IReadOnlyList<AreaTransitionObjectPoe2> TrialExits(Poe2Areas.Area area,
        ServerLevelsPoe2.AreaData layout, IReadOnlyList<AreaTransitionObjectPoe2> original)
    {
        if (layout.Source != "generated" || layout.Walkable is not { } walk) return original;
        if (area.Id is Poe2ChaosTrial.Wetlands or Poe2ChaosTrial.Airlock)
            return ChaosTrialExits(area, layout, original, walk);
        if (Poe2Areas.ById("G2_13") is not { } home) return original;
        if (layout.Sekhemas is { } route && area.Id == $"Sanctum_{route.Floor}")
        {
            var next = route.Floor == 2 ? Poe2Areas.ById(Poe2HigherTrials.Ashar) : home;
            if (next is null) return original;
            return [new(route.Exit.X, route.Exit.Y, next.Hash, Rotation: route.Exit.Rotation)];
        }
        if (area.Id != TrialFoyer || layout.Objects is null ||
            layout.Points.FirstOrDefault(p => p.Name == "default" && walk(p.X, p.Y)) is not { } entry)
            return original;
        var exits = new List<AreaTransitionObjectPoe2> { new(entry.X, entry.Y, home.Hash, Rotation: entry.Angle) };
        var onward = layout.Objects.Where(o => o.Type == "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/AreaTransition_Sanctum").ToArray();
        if (onward is [var door] && walk(door.X, door.Y) && Poe2Areas.ById(TrialFloor) is { } floor)
            exits.Add(new(door.X, door.Y, floor.Hash, Rotation: door.Rotation));
        return exits;
    }

    // Some generated Chaos entrances have a room point but no ordinary exit object.
    // Fill only the two links of the trial route, never replacing an existing transition.
    private static IReadOnlyList<AreaTransitionObjectPoe2> ChaosTrialExits(Poe2Areas.Area area,
        ServerLevelsPoe2.AreaData layout, IReadOnlyList<AreaTransitionObjectPoe2> original, Func<int, int, bool> walk)
    {
        var exits = original.ToList();
        foreach (var point in layout.Points.Where(p => p.Name.StartsWith("entrance", StringComparison.OrdinalIgnoreCase)))
        {
            string? id = null;
            if (int.TryParse(point.Name.AsSpan(8), out int index) && index >= 1 && index <= area.Connections.Length)
                id = area.Connections[index - 1];
            else if (point.Name == "entrance")
            {
                if (layout.Entrances.TryGetValue(point.Room, out index) && index >= 1 && index <= area.Connections.Length)
                    id = area.Connections[index - 1];
                else if (layout.RoomDestinations.TryGetValue(point.Room, out var destination))
                    id = destination;
            }
            if (area.Id == Poe2ChaosTrial.Wetlands ? id != Poe2ChaosTrial.Airlock
                : id is not (Poe2ChaosTrial.Wetlands or Poe2ChaosTrial.Arena)) continue;
            if (id is null || !area.Connections.Contains(id) || Poe2Areas.ById(id) is not { } to ||
                exits.Any(e => e.DestinationHash16 == to.Hash) || !walk(point.X, point.Y)) continue;
            int Distance(int x, int y) => Math.Max(Math.Abs(x - point.X), Math.Abs(y - point.Y));
            bool Free(int x, int y) => !exits.Any(e =>
                Math.Max(Math.Abs(x - e.GridX), Math.Abs(y - e.GridY)) <= 2 * InstanceSessionPoe2.ExitReach);
            if (!Free(point.X, point.Y)) continue;
            var door = layout.Objects?.Where(o => o.Room == point.Room &&
                o.Type.EndsWith("/AreaTransition_Animate", StringComparison.Ordinal) && Distance(o.X, o.Y) <= 48)
                .MinBy(o => Distance(o.X, o.Y));
            exits.Add(door != null && walk(door.X, door.Y) && Free(door.X, door.Y)
                ? new(door.X, door.Y, to.Hash, Rotation: door.Rotation, Model: door.Model)
                : new(point.X, point.Y, to.Hash, Rotation: point.Angle));
        }
        return exits;
    }
}
