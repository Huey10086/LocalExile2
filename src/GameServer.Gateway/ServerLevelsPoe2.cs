using System.Collections.Concurrent;
using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Ggpk;
using GameServer.Data.Terrain;
using GameServer.Data.Terrain.Generation;
using GgDump;

/// <summary>Server-side level generation for the PoE2 client (Agents/docs/re/011-level-generation.md §7, PoE2;
/// PORTING-POE2.md, wave 65), the PoE2 counterpart of <see cref="ServerLevels"/>: the Gateway generates an area's walk
/// grid, server objects and exit rooms itself from PoE2's game files (the Steam install's Bundles2, env
/// Game_POE2_BUNDLES; Node and Tools/ooz for the Oodle blocks) instead of reading its walk-map capture
/// (data/walkability/&lt;area&gt;_seed&lt;seed&gt;.bin / .json / .objects.json, scripts/walkmaps/poe2_walkmap.py).
/// <list type="bullet">
/// <item>A complete capture wins (<see cref="Mode.Fallback"/>, the default). Game_POE2_SERVER_LEVELS=1 prefers
/// the generator (<see cref="Mode.Prefer"/>, for testing), =0 turns it off.</item>
/// <item>Each (area, seed) is generated once, off the connection's thread, one at a time (the game file caches are not
/// thread-safe), and kept while among the last <see cref="Kept"/>; the time is logged.</item>
/// <item>An area with a capture and an exit no hand-written rule names (Poe2Areas.ExitRules) is generated too, for its
/// exit rooms' connection indexes.</item>
/// <item><see cref="CheckCaptures"/> (started with the PoE2 Gateway, env Game_POE2_LEVEL_CHECK=0 skips it) compares the
/// generation of every captured Act 1 (area, seed) with its capture and logs the result, so drift shows up.</item>
/// </list></summary>
sealed class ServerLevelsPoe2
{
    public enum Mode { Off, Fallback, Prefer }

    /// <summary>What an area is served from: <paramref name="Source"/> says which ("capture", "generated", "none"); the
    /// walk grid (null: walks go through walls), the objects (null: none placed) and the exit rooms' connection
    /// indexes (room path → K, for Poe2Areas.Exits).</summary>
    public sealed record AreaData(string Source, byte[]? Cells, int Width, int Height, IReadOnlyList<Poe2Areas.PlacedObject>? Objects,
        IReadOnlyDictionary<string, int> Entrances)
    {
        /// <summary>The projectile grid (Poe2Level.Projectile): what a shot, a leap or a charge crosses. A capture takes its generation's
        /// (<see cref="WithPoints"/>), or has none.</summary>
        public byte[]? ShotCells { get; init; }
        public IReadOnlyList<Poe2TrialRoom> TrialRooms { get; init; } = [];
        public Poe2TrialTerrain.BossRoomRoute? Sekhemas { get; init; }
        /// <summary>Whether <see cref="ShotCells"/> is closed by the client's rule (Poe2Level.ShotShapes).</summary>
        public bool ShotShapes { get; init; }
        /// <summary>The placed objects that close the ground once they are sent (Poe2Level.Hulls). A capture has none: its walk grid is the
        /// client's own, with what it had been sent.</summary>
        public IReadOnlyList<ObjectHull> Hulls { get; init; } = [];

        /// <summary>This area with the ground closed under those of the objects the server sends whose models do so in the client
        /// (<see cref="ObjectHull"/>). The level's own grids stay as they are: another instance may send other objects.</summary>
        public AreaData ClosedBy(IEnumerable<ServerObjectPoe2> sent)
        {
            if (Cells is null || Hulls.Count == 0) return this;
            var places = sent.Select(o => (o.TypePath, o.GridX, o.GridY)).ToHashSet();
            return ClosedUnder([.. Hulls.Where(h => places.Contains((h.Type, h.At.X, h.At.Y)))]);
        }

        /// <summary>This area with the ground closed under <paramref name="closing"/>.</summary>
        public AreaData ClosedUnder(IReadOnlyList<ObjectHull> closing)
        {
            if (Cells is null || closing.Count == 0) return this;
            byte[] cells = [.. Cells];
            byte[]? shots = ShotCells is null ? null : [.. ShotCells];
            foreach (var hull in closing) Walkability.Close(hull, cells, shots, Width, Height);
            return this with { Cells = cells, ShotCells = shots };
        }

        /// <summary>This area, in grids of its own, with the ground closed under shut doors, and that ground, door by door, to open it.</summary>
        public (AreaData Area, IReadOnlyList<Poe2DoorGround> Doors) ClosedByDoors(IReadOnlyList<ObjectHull> doors)
        {
            if (Cells is null || doors.Count == 0) return (this, []);
            byte[] cells = [.. Cells];
            byte[]? shots = ShotCells is null ? null : [.. ShotCells];
            return (this with { Cells = cells, ShotCells = shots }, [.. doors.Select(d =>
                Poe2DoorGround.Close(d.Type, shots is null ? [cells] : [cells, shots], () => Walkability.Close(d, cells, shots, Width, Height)) with { At = (d.At.X, d.At.Y) })]);
        }

        /// <summary>This area in grids of its own, for a session that closes ground while it runs.</summary>
        public AreaData WithOwnGrids() => Cells is null ? this : this with { Cells = [.. Cells], ShotCells = ShotCells is null ? null : [.. ShotCells] };

        /// <summary>Closes the ground under a model in these grids, and what it was.</summary>
        public Poe2DoorGround? CloseUnder(string model, DoodadHull? hull, (int X, int Y) at, float rotation) => Cells is not { } cells || hull is null ? null
            : Poe2DoorGround.Close(model, ShotCells is null ? [cells] : [cells, ShotCells],
                () => Walkability.Close(new(model, hull, new PlacedDoodad(model, at.X, at.Y, rotation)), cells, ShotCells, Width, Height));

        /// <summary>The ground heights, one a cell as the walk grid.</summary>
        public short[]? Heights { get; init; }

        public Func<int, int, bool>? Walkable => Cells is null ? null : InstanceSessionPoe2.Walkable(Cells, Width, Height);

        /// <summary>The generator was asked for the level and stopped, and no capture serves instead: no walk map, no objects,
        /// no way out.</summary>
        public bool Failed { get; init; }

        /// <summary>The varieties of the area's WorldAreas row's bosses, in its order (Poe2Level.Bosses); a capture takes
        /// its generation's with the points.</summary>
        public IReadOnlyList<string> Bosses { get; init; } = [];

        /// <summary>The rooms' named points of the generated level (a boss room's "mapboss", wave 75); a capture has
        /// none of its own, the generation's are added when the boss framework asks (<see cref="WithPoints"/>).</summary>
        public IReadOnlyList<Poe2RoomPoint> Points { get; init; } = [];

        /// <summary>The rooms the area's packs keep out of (Poe2Level.QuietRooms); a capture takes its generation's with the points.</summary>
        public IReadOnlyList<Poe2QuietRoom> QuietRooms { get; init; } = [];

        /// <summary>The level's telepads, number to cell (Poe2Level.Telepads); a capture takes its generation's with the
        /// points.</summary>
        public IReadOnlyDictionary<int, (int X, int Y)> Telepads { get; init; } = new Dictionary<int, (int X, int Y)>();

        /// <summary>The generated level's rooms' "uniqueXN" tags (room path → "A1" …): Ogham Manor's stairs pair by letter
        /// into in-area ways (Poe2InAreaExits, wave 86). A capture takes its generation's, as for the entrances.</summary>
        public IReadOnlyDictionary<string, string> RoomTags { get; init; } = new Dictionary<string, string>();

        /// <summary>The generated level's in-area teleports (Poe2Teleports: Ogham Manor's lift). A capture takes its
        /// generation's, as for the entrances.</summary>
        public IReadOnlyList<Poe2Teleport> Teleports { get; init; } = [];

        /// <summary>Room path → the area its several "entranceK" descriptions agree on (wave 88's entrance sets,
        /// <see cref="Destinations"/>).</summary>
        public IReadOnlyDictionary<string, string> RoomDestinations { get; init; } = new Dictionary<string, string>();

        /// <summary>The Act 1 quest objects the generated level's tiles place (Poe2Level.QuestTiles, wave 102); a capture
        /// takes its generation's with the points (<see cref="WithPoints"/>).</summary>
        public IReadOnlyList<Poe2Areas.PlacedObject> QuestTiles { get; init; } = [];

        /// <summary>The NPCs the generated level's tiles place (Poe2Level.TileNpcs: the Act 1 story glyphs no room line
        /// places); a capture takes its generation's with the points (<see cref="WithPoints"/>).</summary>
        public IReadOnlyList<Poe2Areas.PlacedObject> TileNpcs { get; init; } = [];

        /// <summary>The chests the generated level's tiles place (Poe2Level.TileChests); a capture takes its generation's
        /// with the points (<see cref="WithPoints"/>).</summary>
        public IReadOnlyList<Poe2Areas.PlacedObject> TileChests { get; init; } = [];

        /// <summary>The monster spawners the generated level's tiles place (Poe2Level.TileSpawners); a capture takes its
        /// generation's with the points (<see cref="WithPoints"/>).</summary>
        public IReadOnlyList<Poe2Areas.PlacedObject> TileSpawners { get; init; } = [];

        /// <summary>The Conquerors league's camps in the generated level's rooms (Poe2Level.Camps); a capture takes its generation's with
        /// the points (<see cref="WithPoints"/>).</summary>
        public IReadOnlyList<Poe2SupplyCamps.Place> Camps { get; init; } = [];

        /// <summary>The generated level's quest markers (Poe2QuestMarkers, 2026-12-05): server-only, mostly no_serialise
        /// room lines, so a capture (the objects the client was sent) has none; a capture takes its generation's with the
        /// points (<see cref="WithPoints"/>).</summary>
        public IReadOnlyList<Poe2Areas.PlacedObject> QuestMarkers { get; init; } = [];
    }

    static IReadOnlyList<Poe2SupplyCamps.Place> CampsOf(Poe2Level level) =>
        [.. level.Camps.Select(c => new Poe2SupplyCamps.Place(ToArea(c.Spawner), c.Chest is { } chest ? ToArea(chest) : null) { Small = [.. c.Small.Select(ToArea)] })];

    // A room has a marker as an object line or, the third Halani gate's, as a named point.
    static IReadOnlyList<Poe2Areas.PlacedObject> MarkersOf(Poe2Level level) =>
        [.. level.Objects.Where(o => Poe2QuestMarkers.Of(o.Type) is not null || Poe2QuestObjects.DropMarkers.ContainsKey(o.Type)).Select(ToArea),
            .. level.Points.Where(p => Poe2QuestMarkers.Of(p.Name) is not null).Select(p => new Poe2Areas.PlacedObject(p.Name, null, p.Room, p.X, p.Y, p.Angle))];

    /// <summary>The area's data with the generated level's room points (the boss framework, wave 75): a generated
    /// area has them already; a captured one gets those of its generation at the same seed, when the generation is on
    /// and matches the capture's walk grid size (else none).</summary>
    public async Task<AreaData> WithPoints(AreaData data, string area, uint seed)
    {
        if (data.Points.Count > 0 || data.Source != "capture" || Policy == Mode.Off) return data;
        if (await Generated(area, seed) is not { } level || level.Width != data.Width || level.Height != data.Height) return data;
        return data with { ShotCells = level.Projectile, ShotShapes = level.ShotShapes, Heights = level.Heights, Points = level.Points, QuietRooms = level.QuietRooms, Telepads = level.Telepads, Bosses = level.Bosses, QuestTiles = [.. level.QuestTiles.Select(ToArea)], TileNpcs = [.. level.TileNpcs.Select(ToArea)],
            TileChests = [.. level.TileChests.Select(ToArea)], TileSpawners = [.. level.TileSpawners.Select(ToArea)], QuestMarkers = MarkersOf(level), Camps = CampsOf(level) };
    }

    /// <summary>A captured area's objects with their room lines' fixed heights, from its generation at the same seed
    /// (Poe2Areas.WithHeights; a capture records none): the Grelwood's Hooded One hangs 192 units up the Tree of Souls
    /// (tree_of_souls.arm). Unchanged when the generation is off, fails or differs in size, or when the area is
    /// generated already (its objects carry their heights).</summary>
    public async Task<AreaData> WithHeights(AreaData data, string area, uint seed)
    {
        if (data.Source != "capture" || data.Objects is null || Policy == Mode.Off) return data;
        if (await Generated(area, seed) is not { } level || level.Width != data.Width || level.Height != data.Height) return data;
        return data with { Objects = Poe2Areas.WithHeights(data.Objects, [.. level.Objects.Select(ToArea)]) };
    }

    public const int Kept = 8;
    const string DefaultBundles = @"C:\Program Files (x86)\Steam\steamapps\common\Path of Exile 2\Bundles2";

    public Mode Policy { get; }
    readonly string _folder;
    readonly Func<string, uint, Poe2Level> _generate;
    readonly Action<string> _log;
    readonly ConcurrentDictionary<(string Area, uint Seed), Task<Poe2Level?>> _levels = new();
    readonly ConcurrentDictionary<(string Area, uint Seed), uint> _playable = new();
    readonly Queue<(string Area, uint Seed)> _order = new();
    readonly SemaphoreSlim _gate = new(1, 1);
    readonly IReadOnlyDictionary<string, int> _none = new Dictionary<string, int>();

    public ServerLevelsPoe2(Mode policy, string folder, Func<string, uint, Poe2Level> generate, Action<string>? log = null)
    {
        Policy = policy;
        _folder = folder;
        _generate = generate;
        _log = log ?? (line => Console.WriteLine($"[gateway] poe2 levels: {line}"));
    }

    /// <summary>The Gateway's: data/walkability, Game_POE2_SERVER_LEVELS, PoE2's files opened on the first generation.</summary>
    public static ServerLevelsPoe2 Shared => SharedLevels.Value;

    static readonly Lazy<ServerLevelsPoe2> SharedLevels = new(() =>
        // The captures were made without a league and with world map seed 0: another choice of either is always generated.
        new(Poe2MapWorld.Set ? Mode.Prefer : ModeOf(Environment.GetEnvironmentVariable("Game_POE2_SERVER_LEVELS")), "data/walkability", GenerateFromGameFiles));

    internal static Mode ModeOf(string? value) => value switch { "1" => Mode.Prefer, "0" => Mode.Off, _ => Mode.Fallback };

    internal static string Bundles => Environment.GetEnvironmentVariable("Game_POE2_BUNDLES") is { Length: > 0 } b ? b : DefaultBundles;

    static readonly Lazy<(TerrainCache Files, Func<string, byte[]?> Read, Func<string, bool> Exists)> GameFiles = new(() =>
    {
        var oodle = new NodeOodleDecoder("node", Path.GetFullPath(Path.Combine("Tools", "ooz", "ooz_worker.mjs")));
        var fs = GameFileSystem.OpenBundles(Bundles, oodle);
        byte[]? Read(string path) => fs.TryReadFile(path, out var d) ? d : null;
        return (new TerrainCache(Read), Read, path => fs.Index.TryGetFile(path, out _));
    });

    static Poe2Level GenerateFromGameFiles(string area, uint seed) =>
        Program.GenerateTrialFloor(area)
            ? Program.TrialExpeditionsEnabled
                ? Poe2TrialTerrain.GenerateExpedition(GameFiles.Value.Files, GameFiles.Value.Read, area, seed)
                : Poe2TrialTerrain.Generate(GameFiles.Value.Files, GameFiles.Value.Read, area, seed)
            : Poe2Level.Generate(GameFiles.Value.Files, GameFiles.Value.Read, area, seed,
                league: Poe2MapWorld.League, worldMapSeed: Poe2MapWorld.Seed, leagueSite: Poe2MapWorld.SiteOf(area).Feature);

    /// <summary>The generated level of (area, seed), or null when the generation is off or fails (logged once).</summary>
    public Task<Poe2Level?> Generated(string area, uint seed)
    {
        if (Policy == Mode.Off) return Task.FromResult<Poe2Level?>(null);
        lock (_order)
        {
            if (_levels.TryGetValue((area, seed), out var known)) return known;
            var task = Task.Run(() => Generate(area, seed));
            _levels[(area, seed)] = task;
            _order.Enqueue((area, seed));
            while (_order.Count > Kept) _levels.TryRemove(_order.Dequeue(), out _);
            return task;
        }
    }

    /// <summary>Logs a warning when the client laid (area, seed) out differently, by the tile hash of its 0x9a: the server's walls,
    /// objects and monsters are then not where the player sees them. Only against a generated level that is still kept: a
    /// capture has no hash. True when the two differ.</summary>
    public async Task<bool> CheckClient(string area, uint seed, uint clientTileHash)
    {
        Task<Poe2Level?>? known;
        lock (_order) _levels.TryGetValue((area, seed), out known);
        if (known is null || await known is not { } level || level.TileHash == clientTileHash) return false;
        _log($"WARNING {area} seed {seed}: the client's level differs from the generated one (tile hash {clientTileHash}, ours {level.TileHash})");
        return true;
    }

    /// <summary>Whether <see cref="Load"/> finds a level for (area, seed): a capture, or a generation that ends. Always with
    /// the generation off. Waits for the generation; the entry that follows finds it kept.</summary>
    public bool Serves(string area, uint seed) => Policy == Mode.Off || Has(area, seed).GetAwaiter().GetResult();

    async Task<bool> Has(string area, uint seed) => LoadCells(_folder, area, seed, out _, out _) is not null || await Generated(area, seed) is not null;

    /// <summary>Whether an entry to (area, <paramref name="seed"/>) finds a level, on that seed or on the one <see cref="PlayableSeed"/>
    /// takes instead.</summary>
    public async Task<bool> HasLevel(string area, uint seed) => Policy == Mode.Off || await Has(area, await PlayableSeed(area, seed));

    /// <summary>How many seeds after one that stops the generator <see cref="PlayableSeed"/> tries.</summary>
    public const int NextSeeds = 8;

    /// <summary>The seed an entry to (area, <paramref name="seed"/>) uses: that one, or when <see cref="Load"/> finds no
    /// level for it the next one that has a level. The first answer for a seed stays while the Gateway runs, also when
    /// a level is made again and fails by accident: the instance's monsters, chests and dead bosses stand on that level. The
    /// client is told this seed (S→C 0x1e) and builds that level too; Auth keeps the instance's own seed.
    /// Unchanged when none of the next <see cref="NextSeeds"/> has one either (an ERROR in the log; the player goes back to town), and
    /// with the generation off.</summary>
    public async Task<uint> PlayableSeed(string area, uint seed)
    {
        if (Policy == Mode.Off) return seed;
        if (_playable.TryGetValue((area, seed), out uint before)) return before;
        if (await Has(area, seed)) return _playable.GetOrAdd((area, seed), seed);
        uint next = seed;
        for (int i = 0; i < NextSeeds; i++)
        {
            if (++next == 0) next = 1;   // 0 is no seed
            if (!await Has(area, next)) continue;
            _log($"{area} seed {seed} has no level: seed {next} instead, for the client too");
            return _playable.GetOrAdd((area, seed), next);
        }
        _log($"ERROR: {area} CANNOT BE ENTERED: seed {seed} and the next {NextSeeds} all stop the generator (each one's cause is logged above). The player is sent to the town instead of it (with Game_POE2_RESCUE_FIRST=0 only once in the area, which needs a client that can build it); this instance's next entries try seed {seed} only");
        return _playable.GetOrAdd((area, seed), seed);
    }

    async Task<Poe2Level?> Generate(string area, uint seed)
    {
        await _gate.WaitAsync();
        try
        {
            var level = _generate(area, seed);
            _log($"generated {area} seed {seed} in {level.Milliseconds} ms: {level.Width}x{level.Height} cells, " +
                 $"{level.Objects.Count} objects, {level.Doodads} doodads, tile hash {level.TileHash}");
            foreach (var note in level.Notes.Where(n => n.StartsWith("doodad stage stops", StringComparison.Ordinal))) _log($"{area} seed {seed}: {note}");
            return level;
        }
        catch (Exception e)
        {
            _log($"{area} seed {seed} not generated ({e.GetType().Name}: {e.Message.Split('\n')[0]})");
            return null;
        }
        finally { _gate.Release(); }
    }

    /// <summary>What (area, seed) is served from (see the class summary).</summary>
    public async Task<AreaData> Load(string area, uint seed)
    {
        byte[]? cells = LoadCells(_folder, area, seed, out int w, out int h);
        var objects = LoadObjects(area, seed);
        bool captured = cells is not null || objects is not null;
        // Both filesets belong to the same layout. Prefer a complete generation to serving
        // either a grid without exits or objects without collision data.
        if (Policy == Mode.Prefer || (Policy == Mode.Fallback && (cells is null || objects is null)))
        {
            if (await Generated(area, seed) is { } level) return From(level);
            // The generation failed: the capture, if any, still serves.
        }
        var entrances = _none;
        IReadOnlyDictionary<string, string> roomTags = new Dictionary<string, string>();
        IReadOnlyDictionary<string, string> roomDestinations = new Dictionary<string, string>();
        IReadOnlyList<Poe2Teleport> teleports = [];
        if (Policy != Mode.Off && objects is not null && Poe2Areas.ById(area) is { } known && !Poe2Areas.ExitsRuled(known, objects)
            && await Generated(area, seed) is { } forExits)
        {
            (entrances, roomTags) = (Entrances(forExits), forExits.RoomTags);
            roomDestinations = Destinations(forExits);
            teleports = forExits.Teleports;
            objects = Poe2Areas.WithWays(objects, [.. forExits.Objects.Select(ToArea)]);
        }
        return new AreaData(captured ? "capture" : "none", cells, w, h, objects, entrances)
        { RoomTags = roomTags, RoomDestinations = roomDestinations, Teleports = teleports, Failed = !captured && Policy != Mode.Off };
    }

    IReadOnlyList<Poe2Areas.PlacedObject>? LoadObjects(string area, uint seed)
    {
        try { return Poe2Areas.LoadObjects(area, seed, _folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            _log($"{area} seed {seed}: unreadable object capture ({e.GetType().Name})");
            return null;
        }
    }

    internal static AreaData From(Poe2Level level) =>
        new("generated", level.Walk, level.Width, level.Height, [.. level.Objects.Select(ToArea)], Entrances(level))
        {
            ShotCells = level.Projectile, ShotShapes = level.ShotShapes, Hulls = level.Hulls, Heights = level.Heights, Points = level.Points, QuietRooms = level.QuietRooms, Telepads = level.Telepads, Bosses = level.Bosses, RoomTags = level.RoomTags, RoomDestinations = Destinations(level), QuestTiles = [.. level.QuestTiles.Select(ToArea)],
            TileNpcs = [.. level.TileNpcs.Select(ToArea)], TileChests = [.. level.TileChests.Select(ToArea)], TileSpawners = [.. level.TileSpawners.Select(ToArea)], Teleports = level.Teleports, QuestMarkers = MarkersOf(level), Camps = CampsOf(level),
        };

    /// <summary>The rooms of <paramref name="level"/> whose entrance sets name one area (Poe2Exits.Destination over the
    /// area's connections), by room path (the Cemetery's crypt doors: "entrance5 entrance6", both the Tomb of the Consort).</summary>
    internal static IReadOnlyDictionary<string, string> Destinations(Poe2Level level)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Poe2Areas.ById(level.Area) is not { } area) return found;
        foreach (var (room, set) in level.EntranceSets)
            if (Poe2Exits.Destination(set, area.Connections) is { } to) found[room] = to;
        return found;
    }

    static readonly ConcurrentDictionary<string, DoodadHull?> ModelHulls = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Hull of a model of the game files, null without one.</summary>
    internal static DoodadHull? HullOf(string model) =>
        ModelHulls.GetOrAdd(model, m => DoodadHull.Load(p => ReadGameFile(p) is { } bytes ? TerrainText.Decode(bytes) : null, m) is { IsEmpty: false } hull ? hull : null);

    static readonly ConcurrentDictionary<(string Type, string Model), ObjectHull?> Closing = new();

    /// <summary>What closes the ground under an object this server places itself, null when nothing does or the game files cannot be read.</summary>
    internal static ObjectHull? ClosingOf(ServerObjectPoe2 o)
    {
        try
        {
            return Closing.GetOrAdd((o.TypePath, o.Model ?? ""), _ => ClosingOf(o, p => ReadGameFile(p) is { } bytes ? TerrainText.Decode(bytes) : null)) is { } known
                ? known with { At = known.At with { X = o.GridX, Y = o.GridY, Angle = o.Rotation } } : null;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                                   or System.ComponentModel.Win32Exception) { return null; }
    }

    /// <summary>The client's rule (<see cref="ClientObjectType.Closing"/>) for one object, from the game files' texts. A shrine's model is the client's own choice.</summary>
    internal static ObjectHull? ClosingOf(ServerObjectPoe2 o, Func<string, string?> text) =>
        ClientObjectType.Read(text, o.TypePath).Closing(Poe2Shrines.IsShrine(o.TypePath) ? Poe2Shrines.ClientModel : o.Model) is { } model
            && DoodadHull.Load(text, model) is { IsEmpty: false } hull ? new(o.TypePath, hull, new PlacedDoodad(model, o.GridX, o.GridY, o.Rotation)) : null;

    /// <summary>A file of PoE2's game files (opened on first use), for the tables wave 90 reads (Poe2Campaign).</summary>
    internal static byte[]? ReadGameFile(string path) => GameFiles.Value.Read(path);

    /// <summary>Whether PoE2's game files hold a path, by their index alone; true when they cannot be opened.</summary>
    internal static bool GameFileExists(string path)
    {
        try { return GameFiles.Value.Exists(path); }
        catch (Exception e) when (e is IOException or InvalidOperationException or InvalidDataException or UnauthorizedAccessException
                                   or System.ComponentModel.Win32Exception) { return true; }
    }

    internal static Poe2Areas.PlacedObject ToArea(Poe2PlacedObject o) => new(o.Type, o.Model, o.Room, o.X, o.Y, o.Rotation, o.Height, Way: o.Way, Target: o.Target,
        OpenFlag: o.OpenFlag, Scripted: o.Scripted) { Pose = o.Pose };

    static Poe2PlacedObject ToData(Poe2Areas.PlacedObject o) => new(o.Type, o.Model, o.Room, o.X, o.Y, o.Rotation);

    internal static IReadOnlyDictionary<string, int> Entrances(Poe2Level level) =>
        level.Entrances.ToDictionary(e => e.Key, e => e.Value.Index, StringComparer.OrdinalIgnoreCase);

    /// <summary>Generates (area, seed) and compares it with its capture; the line logged, or null without a capture.</summary>
    public async Task<string?> Check(string area, uint seed)
    {
        if (LoadCells(_folder, area, seed, out int w, out int h) is not { } cells) return null;
        var objects = LoadObjects(area, seed);
        string line;
        if (await Generated(area, seed) is not { } level) line = $"self-check {area} seed {seed}: not generated, the capture serves";
        else
        {
            var (same, report) = level.Check(cells, w, h, objects?.Select(ToData).ToList());
            line = $"self-check {area} seed {seed}: generation {(same ? "matches" : "DIFFERS FROM")} the capture: {report}";
        }
        _log(line);
        return line;
    }

    /// <summary><see cref="Check"/> for every captured (area, seed) of Act 1 in the folder, one after the other.</summary>
    public async Task<IReadOnlyList<string>> CheckCaptures()
    {
        var lines = new List<string>();
        if (Policy == Mode.Off || !Directory.Exists(_folder)) return lines;
        foreach (var area in Poe2Areas.Act1)
            foreach (var bin in Directory.EnumerateFiles(_folder, $"{area.Id}_seed*.bin").Order(StringComparer.Ordinal))
                if (uint.TryParse(Path.GetFileNameWithoutExtension(bin)[(area.Id.Length + "_seed".Length)..], out uint seed)
                    && await Check(area.Id, seed) is { } line)
                    lines.Add(line);
        return lines;
    }

    /// <summary>A capture's walk grid (&lt;area&gt;_seed&lt;seed&gt;.bin of the .json's w × h), or null.</summary>
    internal static byte[]? LoadCells(string folder, string area, uint seed, out int w, out int h)
    {
        (w, h) = (0, 0);
        string bin = Path.Combine(folder, $"{area}_seed{seed}.bin"), meta = Path.ChangeExtension(bin, ".json");
        if (!File.Exists(bin) || !File.Exists(meta)) return null;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(meta));
            var m = document.RootElement;
            (w, h) = (m.GetProperty("w").GetInt32(), m.GetProperty("h").GetInt32());
            byte[] cells = File.ReadAllBytes(bin);
            return w > 0 && h > 0 && cells.Length == (long)w * h ? cells : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
