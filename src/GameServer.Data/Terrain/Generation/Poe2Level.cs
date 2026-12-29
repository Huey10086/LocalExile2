using System.Diagnostics;
using System.Text.RegularExpressions;
using GameServer.Core.World;

namespace GameServer.Data.Terrain.Generation;

/// <summary>Which of the area's WorldAreas connections an exit room leads to: its graph node's "entranceK" description
/// (the K-th connection, 1-based: Clearfell's felling_*.tgr names town_N entrance1, mud_entrance entrance2, exit_woods
/// entrance3; a suffix such as the camp's "entrance1disabled" or "entrance3east" keeps K), or, in a .dgr whose rooms
/// name none, the room's file name (<see cref="FromName"/>: "entr…" the first connection, "exit…" the second).</summary>
public sealed record Poe2Entrance(int Index, bool FromName = false);

/// <summary>A PoE2 level the server generated itself (Agents/docs/re/011-level-generation.md §7, PoE2): what the walk-map
/// capture holds (data/walkability/&lt;area&gt;_seed&lt;seed&gt;.bin / .json / .objects.json, scripts/walkmaps/poe2_walkmap.py):
/// the walk grid (one value per cell, the client walks on 1 and up; PoE2's doodad collision stamp,
/// <see cref="Walkability.Stamp"/>), the server objects (<see cref="Poe2Objects"/>), and beside them the placed
/// .arm rooms and the exit rooms' connection indexes (<see cref="Poe2Entrance"/>), keyed by room path.</summary>
public sealed record Poe2Level(string Area, uint Seed, int Width, int Height, byte[] Walk, IReadOnlyList<Poe2PlacedObject> Objects,
    IReadOnlyList<PlacedArmRoom> Rooms, IReadOnlyDictionary<string, Poe2Entrance> Entrances, uint TileHash, int Doodads,
    IReadOnlyList<string> Notes)
{
    public long Milliseconds { get; init; }

    /// <summary>The projectile grid (<see cref="Walkability.Projectile"/>), one value a cell as <c>Walk</c>.</summary>
    public byte[]? Projectile { get; init; }
    /// <summary>Whether the doodads closed <see cref="Projectile"/> by the client's rule (<see cref="ShotShapesIn"/>).</summary>
    public bool ShotShapes { get; init; }

    /// <summary>Whether the doodads of an area close the projectile grid with their projectile shapes only, as the client's do (build 27491293,
    /// <c>0x14218be80</c>: the counter of the shapes is not set back for the second grid, <c>0x14218c089</c>). In every area: the client's own
    /// grid was recorded in twelve (2026-12-27) and is the same cell for cell. Game_POE2_SHOT_SHAPES=0 lays the walk shapes on it too, as before:
    /// shots and sight then stop at low things the client shoots over. A list of area ids (G5_11,G1_4) turns the client's rule on in those only.</summary>
    internal static bool ShotShapesIn(string areaId, string? setting) => setting switch
    {
        null or "" or "1" => true, "0" => false,
        _ => setting.Split(',', StringSplitOptions.TrimEntries).Contains(areaId, StringComparer.OrdinalIgnoreCase),
    };


    /// <summary>The objects of <see cref="Objects"/> whose models close the ground once they are sent; not in <c>Walk</c>.</summary>
    public IReadOnlyList<ObjectHull> Hulls { get; init; } = [];

    /// <summary>The ground heights (<see cref="CellHeights"/>), one a cell as <c>Walk</c>.</summary>
    public short[]? Heights { get; init; }

    /// <summary>The placed rooms' named points in area cells (<see cref="AreaObjects.RoomPoints"/>: a boss room's
    /// "mapboss", PORTING-POE2.md wave 75).</summary>
    public IReadOnlyList<Poe2RoomPoint> Points { get; init; } = [];

    /// <summary>The placed rooms that say something about the area's own packs: none in them (<see cref="RoomDef.NoRandomMonsters"/>), or none
    /// so many tiles round them (a graph node's "killzone=N").</summary>
    public IReadOnlyList<Poe2QuietRoom> QuietRooms { get; init; } = [];

    static readonly Regex KillZone = new(@"^killzone=(\d+)$", RegexOptions.CultureInvariant);

    static IReadOnlyList<Poe2QuietRoom> QuietOf(GenerationResult result) =>
        [.. result.Records.SelectMany(r => r.Rooms).Select(r => new Poe2QuietRoom(r.Room.Path, r.X * 23, r.Y * 23, r.Width * 23, r.Height * 23, r.Room.NoRandomMonsters,
            r.Descriptions.Select(d => KillZone.Match(d)).FirstOrDefault(m => m.Success) is { } zone ? int.Parse(zone.Groups[1].Value) : null))
            .Where(q => q.NoRandomMonsters || q.KillZone is not null).Distinct()];

    /// <summary>The level's telepads, number to cell (<see cref="Poe2Transitions.Telepads"/>): where a "teleportN" way or a
    /// script's MovePlayerToTelepad( N ) leads.</summary>
    public IReadOnlyDictionary<int, (int X, int Y)> Telepads { get; init; } = new Dictionary<int, (int X, int Y)>();

    /// <summary>The varieties (MonsterVarieties Id) of the area's WorldAreas row's bosses, in its order: the rooms'
    /// "mapbossN" points name the N-th.</summary>
    public IReadOnlyList<string> Bosses { get; init; } = [];

    /// <summary>WorldAreas Bosses_MonsterVarietiesKeys (+0x9c) as MonsterVarieties ids.</summary>
    static IReadOnlyList<string> BossesOf(Func<string, byte[]?> read, string areaId)
    {
        RawDat? Table(string name) => (read($"Data/Balance/{name}.datc64") ?? read($"Data/{name}.datc64")) is { } data ? new(data) : null;
        if (Table("WorldAreas") is not { } areas || Table("MonsterVarieties") is not { } varieties) return [];
        int row = areas.Find(r => areas.String(r, 0) == areaId);
        return row < 0 ? [] : [.. areas.RefList(row, 0x9c).Select(b => varieties.String(b, 0))];
    }

    /// <summary>The placed rooms' "uniqueXN" graph tags (room path → "A1" …, <see cref="Poe2InAreaTransitions"/>): Ogham
    /// Manor's stairs rooms pair by letter into in-area ways (PORTING-POE2.md wave 86).</summary>
    public IReadOnlyDictionary<string, string> RoomTags { get; init; } = new Dictionary<string, string>();

    /// <summary>The in-area teleports the rooms write out (<see cref="Poe2Teleports"/>: Ogham Manor's stairs and lift).</summary>
    public IReadOnlyList<Poe2Teleport> Teleports { get; init; } = [];

    /// <summary>The Act 1 quest objects tiles place (<see cref="AreaObjects.Poe2QuestTiles"/>: Leitis, the rune stakes;
    /// wave 102), apart from <see cref="Objects"/>, which a capture is compared with.</summary>
    public IReadOnlyList<Poe2PlacedObject> QuestTiles { get; init; } = [];

    /// <summary>The NPCs the level's tiles place (<see cref="AreaObjects.Poe2TileNpcs"/>: the Act 1 story glyphs of the
    /// camp, the Grelwood and the Grim Tangle), apart from <see cref="Objects"/> as <see cref="QuestTiles"/>.</summary>
    public IReadOnlyList<Poe2PlacedObject> TileNpcs { get; init; } = [];

    /// <summary>The chests the level's tiles place (<see cref="AreaObjects.Poe2TileChests"/>), apart from
    /// <see cref="Objects"/> as <see cref="QuestTiles"/>.</summary>
    public IReadOnlyList<Poe2PlacedObject> TileChests { get; init; } = [];

    /// <summary>The monster spawners the level's tiles place (<see cref="AreaObjects.Poe2TileSpawners"/>), apart from
    /// <see cref="Objects"/> as <see cref="QuestTiles"/>.</summary>
    public IReadOnlyList<Poe2PlacedObject> TileSpawners { get; init; } = [];

    /// <summary>The Conquerors league's camps in the level's rooms (<see cref="AreaObjects.Poe2Camps"/>), apart from
    /// <see cref="Objects"/>: the league's rooms have them whatever league the server stands for.</summary>
    public IReadOnlyList<Poe2Camp> Camps { get; init; } = [];

    /// <summary>Every NPC type a tile of the level's TileSets can place (<see cref="AreaObjects.Poe2TileSetNpcTypes"/>),
    /// for `lg.ps1 poe2 objects` (server_objects.py's type list); only when <see cref="Generate"/> is asked for them.</summary>
    public IReadOnlyCollection<string> TileSetNpcTypes { get; init; } = [];

    /// <summary>Every placed room's "entranceK" descriptions, several per room included (<see cref="Poe2Exits"/>).</summary>
    public IReadOnlyDictionary<string, Poe2EntranceSet> EntranceSets { get; init; } = new Dictionary<string, Poe2EntranceSet>();

    /// <summary>The topology variant of a plain load for the selected PoE2 build.</summary>
    public static int DefaultVariant => AreaInfo.Poe2DefaultVariant;

    /// <summary>The area's row from PoE2's tables (<see cref="AreaInfo.LoadPoe2"/>), its level from WorldAreas +0x26 unless
    /// given, with the sub-area lookups (a graph node's "subarea=…", an extra terrain feature's world area).</summary>
    public static AreaInfo LoadArea(Func<string, byte[]?> read, string areaId, int level = 0)
    {
        RawDat Table(string name) =>
            new(read($"Data/Balance/{name}.datc64") ?? read($"Data/{name}.datc64") ?? throw new FileNotFoundException($"Data/Balance/{name}.datc64"));
        var areas = Table("WorldAreas");
        var topologies = Table("Topologies");
        int row = areas.Find(r => areas.String(r, 0) == areaId);
        if (row < 0) throw new ArgumentException($"no WorldAreas row {areaId}");
        List<TopologyInfo> Subs(int r) => areas.RefList(r, 0x60).Select(t =>
            new TopologyInfo(topologies.String(t, 8), topologies.I32List(t, 0x2c), topologies.I32(t, 0x40), topologies.I32List(t, 0x1c))).ToList();
        return AreaInfo.LoadPoe2(read, areaId, level > 0 ? level : areas.I32(row, 0x26)) with
        {
            SubArea = id => areas.Find(r => areas.String(r, 0) == id) is var r and >= 0 ? Subs(r) : null,
            SubAreaRow = r => r < areas.Count ? Subs(r) : null,
            DefaultVariant = DefaultVariant,
        };
    }

    /// <summary>Generates (area, seed) from PoE2's game files: the layout (<see cref="LevelGenerator"/>, the world-map
    /// pre-pass included), the walk grid with the doodads' collision, the objects and the exit rooms. Throws where the
    /// port stops (the stage is in the message); a doodad stage that stops leaves the walk grid without the rest of the
    /// doodads, with a note. The client takes <paramref name="league"/> (the topology variant) and
    /// <paramref name="worldMapSeed"/> from S→C 0x1e: both sides need the same.</summary>
    public static Poe2Level Generate(TerrainCache files, Func<string, byte[]?> read, string areaId, uint seed, bool tileSetNpcs = false,
        int? league = null, uint worldMapSeed = 0, string? leagueSite = null)
        => GenerateArea(files, read, LoadArea(read, areaId) with { WorldMapSeed = worldMapSeed, Conquerors = leagueSite }, seed, tileSetNpcs, league);

    internal static Poe2Level GenerateArea(TerrainCache files, Func<string, byte[]?> read, AreaInfo area, uint seed, bool tileSetNpcs, int? league = null)
    {
        var clock = Stopwatch.StartNew();
        string areaId = area.Id;
        var notes = new List<string>();
        var result = LevelGenerator.Generate(files, area, seed, league ?? DefaultVariant, notes: notes);
        var walk = Walkability.Build(result.Grid, t => files.Walk(t.Path));
        walk.OwnShapes = ShotShapesIn(areaId, Environment.GetEnvironmentVariable("Game_POE2_SHOT_SHAPES"));
        var stage = new DoodadStage(files, result.Random, result.Grid, walk, notes);
        try { stage.Run(result.Records); }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException or InvalidOperationException or FileNotFoundException)
        {
            notes.Add($"doodad stage stops after {stage.Placed.Count} doodads: {e.GetType().Name}: {e.Message.Split('\n')[0]}");
        }
        RawDat? strings = null;
        int? ClientString(string id)
        {
            if (strings is null && read("Data/Balance/ClientStrings.datc64") is { } data) strings = new RawDat(data);
            return strings?.Find(r => strings.String(r, 0) == id) is int row and >= 0 ? row : null;
        }
        var ground = CellHeights.Build(result.Grid, t => files.Walk(t.Path));
        var objects = WithMarkerHeights(Poe2Objects.Of(files, result), ground, result);
        return new Poe2Level(areaId, seed, walk.Width, walk.Height, walk.Walk, objects, AreaObjects.Rooms(result),
            FindEntrances(result), result.Grid.Hash(), stage.Placed.Count, notes)
        { Milliseconds = clock.ElapsedMilliseconds, Projectile = walk.Projectile, ShotShapes = walk.OwnShapes, Hulls = stage.HullsOf(objects), Heights = ground, Points = AreaObjects.RoomPoints(result), QuietRooms = QuietOf(result), Telepads = Poe2Transitions.Telepads(result), Bosses = BossesOf(read, areaId), RoomTags = Poe2InAreaTransitions.RoomTags(result),
          EntranceSets = Poe2Exits.Sets(result), Teleports = Poe2Teleports.Of(result, files.Text, ClientString, notes),
          QuestTiles = [.. AreaObjects.Poe2QuestTiles(files, result).Select(o => new Poe2PlacedObject(o.Type, o.Model, null, o.X, o.Y, o.Rotation,
              Poe2SwitchDoors.IsPart(o.Type) || o.Type == Poe2CrowbellArena.RootDoor ? HeightOf(o, ground, result) : null) { Pose = o.Pose })],
          // The model the client built for the record when it loaded the tile (TileObject.ClientModel): a story glyph's
          // type (StoryGlyphBase) has none of its own, so without it the glyph is clickable but not drawn (live
          // 2026-12-01), and the record's .ao alone is no file (the client stops: "… is non-virtual and does not have a
          // physical file").
          TileNpcs = [.. AreaObjects.Poe2TileNpcs(files, result).Select(o => new Poe2PlacedObject(o.Type, o.Model, null, o.X, o.Y, o.Rotation, HeightOf(o, ground, result)) { Pose = o.Pose })],
          TileChests = [.. AreaObjects.Poe2TileChests(files, result).Select(o => new Poe2PlacedObject(o.Type, o.Model, null, o.X, o.Y, o.Rotation) { Pose = o.Pose })],
          TileSpawners = [.. AreaObjects.Poe2TileSpawners(files, result).Select(o => new Poe2PlacedObject(o.Type, o.Model, null, o.X, o.Y, o.Rotation))],
          Camps = AreaObjects.Poe2Camps(files, result),
          TileSetNpcTypes = tileSetNpcs ? AreaObjects.Poe2TileSetNpcTypes(files, result) : [] };
    }

    /// <summary>How far above or below the ground (world units) a tile's NPC must be placed to be served with its record's height.
    /// Ours: nearer ones stand on the terrain as before.</summary>
    internal const float OffTheGround = 20;

    // On the terrain the Water Goddess was not to be seen (lab 2026-12-27): her mesh lies at most 74 units over her own place
    // (WaterGoddess.sm's box, up to 36.9, times the 2.01 of her .ao) and the altar is 95 high, so all of her was inside it. The
    // other tile NPCs' records are as far off, up (a notice on a wall) or down (a plinth at the foot of a raised cell).
    static float? HeightOf(PlacedTileObject o, short[] ground, GenerationResult result) =>
        OffTheGroundAt(o.Z, ground[o.Y * result.Grid.Width * 23 + o.X]);

    /// <summary>The height a record's z gives above ground of a height (units of <see cref="CellHeights"/>), null on the terrain.</summary>
    internal static float? OffTheGroundAt(float z, short ground) => !float.IsNaN(z) && MathF.Abs(z - ground * -7.8125f) > OffTheGround ? z : null;

    // The bosses' height markers that stand on the ground (Poe2Bosses.IsHeightMarker), with the ground's height as world z.
    static IReadOnlyList<Poe2PlacedObject> WithMarkerHeights(IReadOnlyList<Poe2PlacedObject> objects, short[] ground, GenerationResult result)
    {
        bool Needs(Poe2PlacedObject o) => o.Height is null && GameServer.Core.World.Poe2Bosses.IsHeightMarker(o.Type);
        if (!objects.Any(Needs)) return objects;
        return [.. objects.Select(o => Needs(o) ? o with { Height = ground[o.Y * result.Grid.Width * 23 + o.X] * -7.8125f } : o)];
    }

    /// <summary>The generated level against a capture (its walk grid of <paramref name="width"/> × <paramref name="height"/>
    /// cells and its objects): whether both match, and a one-line report (drift shows here first).</summary>
    public (bool Same, string Report) Check(byte[]? walk, int width, int height, IReadOnlyList<Poe2PlacedObject>? objects)
    {
        string walkReport;
        bool walkSame;
        if (walk is null) (walkSame, walkReport) = (true, "no captured walk grid");
        else if (width != Width || height != Height || walk.Length != Walk.Length)
            (walkSame, walkReport) = (false, $"walk grid {Width}x{Height}, capture {width}x{height}");
        else
        {
            int differ = 0, walkability = 0;
            for (int i = 0; i < walk.Length; i++)
            {
                if (walk[i] == Walk[i]) continue;
                differ++;
                if ((walk[i] >= 1) != (Walk[i] >= 1)) walkability++;
            }
            walkSame = differ == 0;
            walkReport = differ == 0 ? $"walk grid {Width}x{Height} identical"
                : $"walk grid: {differ} of {walk.Length} cells differ ({walkability} walkable on one side only)";
        }
        if (objects is null) return (walkSame, walkReport + "; no captured objects");
        var objectReport = Poe2Objects.Compare(Objects, objects);
        return (walkSame && objectReport.Exact, $"{walkReport}; objects: {objectReport}");
    }

    static readonly Regex EntranceDescription = new(@"^entrance(\d+)[a-z]*$", RegexOptions.CultureInvariant);

    /// <summary>The exit rooms' connection indexes (<see cref="Poe2Entrance"/>) by room path: a room with one "entranceK"
    /// description; a room placed with two different ones (the camp's town_1.arm holds all five) is left out, its exits
    /// are told apart by hand (Poe2Areas.ExitRules). Without any such description in the level, the .dgr rooms named
    /// "entr…" / "exit…" stand for the first / second connection.</summary>
    public static Dictionary<string, Poe2Entrance> FindEntrances(GenerationResult result) =>
        FindEntrances(result.Records.SelectMany(r => r.Rooms).Select(p => (p.Room.Path, (IReadOnlyList<string>)p.Descriptions)));

    /// <summary><see cref="FindEntrances(GenerationResult)"/> over (room path, descriptions) pairs.</summary>
    public static Dictionary<string, Poe2Entrance> FindEntrances(IEnumerable<(string Room, IReadOnlyList<string> Descriptions)> rooms)
    {
        var found = new Dictionary<string, Poe2Entrance>(StringComparer.OrdinalIgnoreCase);
        var ambiguous = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var all = rooms.ToList();
        foreach (var (room, descriptions) in all)
        {
            var indexes = descriptions.Select(d => EntranceDescription.Match(d)).Where(m => m.Success)
                .Select(m => int.Parse(m.Groups[1].Value)).Distinct().ToList();
            if (indexes.Count == 0) continue;
            if (indexes.Count > 1 || (found.TryGetValue(room, out var known) && known.Index != indexes[0])) { ambiguous.Add(room); continue; }
            found[room] = new Poe2Entrance(indexes[0]);
        }
        foreach (var room in ambiguous) found.Remove(room);
        if (found.Count == 0 && ambiguous.Count == 0)
            foreach (var (room, _) in all)
            {
                string name = Path.GetFileName(room).ToLowerInvariant();
                int index = name.StartsWith("entr", StringComparison.Ordinal) ? 1 : name.StartsWith("exit", StringComparison.Ordinal) ? 2 : 0;
                if (index > 0 && room.EndsWith(".arm", StringComparison.OrdinalIgnoreCase)) found.TryAdd(room, new Poe2Entrance(index, FromName: true));
            }
        return found;
    }
}

/// <summary>A placed room and what it says about the area's own packs, in area cells (<see cref="Poe2Level.QuietRooms"/>).</summary>
public sealed record Poe2QuietRoom(string Path, int X, int Y, int Width, int Height, bool NoRandomMonsters, int? KillZone);
