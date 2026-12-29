using GameServer.Core.World;

namespace GameServer.Data.Terrain.Generation;

/// <summary>A tile object the server creates itself: an area transition or a waypoint, at a grid cell, with its
/// object type (.ot), its model, its angle, its height (the record's z, negative is up), its tile's
/// orientation code and a room line's <c>transition</c> value (<see cref="Poe2Teleports"/>).</summary>
public sealed record PlacedTileObject(string Type, string Model, int X, int Y, float Rotation, float Z, int Code = 0, string? Transition = null)
{
    /// <summary>The object's lean, size and mirroring as placed, or null for none.</summary>
    public Poe2Pose? Pose { get; init; }
}

/// <summary>A placed .arm room as scripts/walkmaps captures it (&lt;area&gt;_seed&lt;seed&gt;.rooms.json, the room
/// loop of the doodad stage <c>0x142040770</c>): its origin and its unturned size (room data +0x138 / +0x139) in grid
/// cells, and its orientation code.</summary>
public sealed record PlacedArmRoom(string Path, int X, int Y, int Width, int Height, int Code);

/// <summary>A named point of a placed .arm room in area cells (<see cref="AreaObjects.RoomPoints"/>): its name, cell,
/// angle and room.</summary>
public sealed record Poe2RoomPoint(string Name, int X, int Y, float Angle, string Room)
{
    /// <summary>Which of the room's point lists holds it (<see cref="NamedPoint"/>).</summary>
    public int Section { get; init; }

    /// <summary>The ground of the point's room, in area cells.</summary>
    public (int X, int Y, int Width, int Height) Ground { get; init; }
}

/// <summary>A camp of the Conquerors league in a placed room (<see cref="AreaObjects.Poe2Camps"/>): its spawner, and the line that
/// marks its chest's place, null without one.</summary>
public sealed record Poe2Camp(Poe2PlacedObject Spawner, Poe2PlacedObject? Chest)
{
    /// <summary>The lines the room links to the spawner as "small_chest": two in each room of a supply camp.</summary>
    public IReadOnlyList<Poe2PlacedObject> Small { get; init; } = [];
}

/// <summary>The area transitions and waypoints of a generated grid, placed as <see cref="DoodadStage"/>'s tile lines
/// place tile objects (<c>0x142041200</c>): row by row, every tile origin's objects (the record master's Reskin copy
/// when there is one; per sub-tile for a tile made of them), then the .tmd the .tdt names (+0x180), turned by the
/// entry's orientation. What scripts/walkmaps captures from the client as &lt;area&gt;_seed&lt;seed&gt;.transitions.json.
/// The transitions' server-only effects (<see cref="EffectsFolder"/>: Act 5's crater glow and ground shatter) are
/// placed too.</summary>
public static class AreaObjects
{
    /// <summary>The two server-only Transitionable effects a tile places beside an entrance (GlowyFX,
    /// SlavePensIntroGround); no area transition themselves.</summary>
    public const string EffectsFolder = "Metadata/MiscellaneousObjects/AreaTransitionEffects/";

    public static bool IsEffect(string type) => type.StartsWith(EffectsFolder, StringComparison.OrdinalIgnoreCase);

    /// <summary>The quest tile objects scripts/walkmaps records apart (&lt;area&gt;_seed&lt;seed&gt;.objects.json): a1q4's
    /// Rhoa nests and glyph wall in The Mud Flats, The Twilight Strand's support gem chest.</summary>
    public static readonly IReadOnlySet<string> QuestTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "Metadata/Chests/QuestChests/RhoaChest", "Metadata/Chests/QuestChests/RhoaChest2", "Metadata/Chests/QuestChests/RhoaChest3",
        "Metadata/QuestObjects/WaterCave/GlyphWall", "Metadata/Chests/TutorialSupportGemChest",
    };

    /// <summary>PoE2 Act 1 quest objects a tile's .tmd places (wave 102), which no capture recorded (the server sends
    /// them for the character's quest state only): Leitis in Ogham Village's execution arena
    /// (<c>Woods/Village/Huts/villagearena_02.tmd</c>) and the Tree of Souls' three rune stakes
    /// (<c>Woods/GrimTangle/areatransitions/grimtangletransitiondown_02.tmd</c>). Kept apart from the level's objects
    /// (<see cref="Poe2Level.QuestTiles"/>), so the generation's comparison with the captures is unchanged.</summary>
    public static readonly IReadOnlySet<string> Poe2QuestTileTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Metadata/NPC/Four_Act1/ExecutionerFemaleNPC",
        "Metadata/Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake1",
        "Metadata/Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake2",
        "Metadata/Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake3",
        WoundedMan,
        SunkenDoor,
        // The shrine of the Sisters of Garukhan (G2_9_2) and the relic altar of the Valley of the Titans (G2_6).
        "Metadata/Terrain/Gallows/Act2/2_9_2/Objects/KinarhaActivator",
        "Metadata/Terrain/Gallows/Act2/2_6/Objects/MedallionUI",
        // The bells of Arastas (G4_8b) and the Domes (G5_15), and the Waterwheel of the Cisterns (G5_3_1) with the nests on it.
        "Metadata/Terrain/Gallows/Act4/4_8b/Objects/BellExalted", "Metadata/Terrain/Gallows/Act4/4_8b/Objects/BellRegal",
        "Metadata/Terrain/Gallows/Act4/4_8b/Objects/BellCosmeticAnimated",
        "Metadata/Terrain/Gallows/Act5/5_15/Objects/BellChance", "Metadata/Terrain/Gallows/Act5/5_15/Objects/BellAlchemy",
        "Metadata/Terrain/Gallows/Act5/5_15/Objects/BellRegal", "Metadata/Terrain/Gallows/Act5/5_15/Objects/BellCosmeticAnimated",
        "Metadata/Terrain/Gallows/Act5/5_3_1/Objects/WaterWheelCosmetic", "Metadata/Terrain/Gallows/Act5/5_3_1/Objects/WaterWheelBlockerCosmetic",
        // The secret doors of the Mausoleum of the Praetor (G1_8) and their switches.
        Poe2SwitchDoors.CryptSwitch, Poe2SwitchDoors.CryptDoor, Poe2SwitchDoors.MausoleumSwitch, Poe2SwitchDoors.MausoleumDoor,
        // The way out of the Crowbell's last arena (G1_11).
        Poe2CrowbellArena.RootDoor,
        // What Draven and Asinia stand on (G1_8, G1_9): it starts their fights.
        GameServer.Core.Protocol.Instance.Act1BossScripts.DravensMedallion, GameServer.Core.Protocol.Instance.Act1BossScripts.AsiniasMedallion,
    };

    /// <summary>The Ziggurat Encampment's door to the Temple of Kopec (Act 3), which a tile of the town places.</summary>
    public const string SunkenDoor = "Metadata/Terrain/Gallows/Act3/3_town/Objects/SunkenDoor";

    /// <summary>The wounded man of the Riverbank (1.0): the only object of
    /// <c>Art/Models/Terrain/Woods/Tiles/MudStreambank/ZombieIntroFeature.tmd</c>, cell (7, 18), angle -1.77948. The tile is the
    /// one entrance_intro.arm asks for with its "intro_feature" slot, so every topology and seed has it once.</summary>
    public const string WoundedMan = "Metadata/Terrain/Gallows/Act1/1_1/Objects/TutorialNPCZombie";

    /// <summary>The <see cref="Poe2QuestTileTypes"/> objects of a generated grid, placed as <see cref="Transitions"/>.</summary>
    public static List<PlacedTileObject> Poe2QuestTiles(TerrainCache files, GenerationResult result) =>
        Place(files, result, Poe2QuestTileTypes.Contains, _ => false);

    public const string GargoyleGlyph = "Metadata/Monsters/Gargoyle/GargoyleBoss/GargoyleGlyph";

    /// <summary>Whether a tile object is a PoE2 NPC the server creates from a tile (<see cref="Poe2TileNpcs"/>): a type
    /// under <c>Metadata/NPC/</c> (not one of its .ao models, which some .tmd records name as their type, nor a
    /// <see cref="Poe2QuestTileTypes"/> one). Which of them the Gateway serves is server-objects.json's (types with
    /// InteractionAction: the story glyphs, not the Ogham arena's ExecutedMaleNPC). The Ogham Manor's
    /// <see cref="GargoyleGlyph"/> is a story glyph too (it extends StoryGlyphBase), under the boss's folder.</summary>
    public static bool IsPoe2TileNpc(string type) =>
        type.Equals(GargoyleGlyph, StringComparison.OrdinalIgnoreCase) ||
        type.StartsWith("Metadata/NPC/", StringComparison.OrdinalIgnoreCase) && !type.EndsWith(".ao", StringComparison.OrdinalIgnoreCase)
        && !Poe2QuestTileTypes.Contains(type);

    /// <summary>The PoE2 NPCs a generated grid's tiles place (their .tmd records, placed as <see cref="Transitions"/>):
    /// the Act 1 story glyphs no room line places, e.g. the camp's "Proclamation" (ClearfellPosting1,
    /// <c>Woods/Lumbermill/Encampment_01.tmd</c>), the Grelwood's "Count's Sentencing" (OldForestGlyph1,
    /// <c>Woods/GrimTangle/areatransitions/GrimtangleTransitionDown_02.tmd</c>) and the Grim Tangle's three wayfinding
    /// stones (GrimTangleGlyph1–3, <c>Woods/GrimTangle/thickwall/CcSS_glyph_01/02</c>, <c>StMM_glyph_01</c> and the
    /// RootShadow_glyph_1 / thinwall boss_01 meshes). A walk-map capture records room lines only, so no capture has
    /// them; kept apart from <see cref="Poe2Level.Objects"/>, which a capture is compared with. The model is the one
    /// the client holds for the record while the tile is loaded (<see cref="TileObject.ClientModel"/>): the camp notice's
    /// <c>…/Encampment_01_notice.fmt;…/Encampment_01_notice.ao</c>; Root Hollow's stone the record's own
    /// <c>GraveEdge04.ao</c>.</summary>
    public static List<PlacedTileObject> Poe2TileNpcs(TerrainCache files, GenerationResult result) =>
        Place(files, result, IsPoe2TileNpc, _ => false);

    /// <summary>Whether a tile object is a chest only the server creates: a type under <c>Metadata/Chests/</c>, or one of
    /// the two chests that keep their .ot with their area (both extend <c>Metadata/Chests/Chest</c>).</summary>
    public static bool IsPoe2TileChest(string type) =>
        type.StartsWith("Metadata/Chests/", StringComparison.OrdinalIgnoreCase) && !type.EndsWith(".ao", StringComparison.OrdinalIgnoreCase)
        || type.Equals("Metadata/Terrain/Gallows/Act1/1_5/Objects/T2_WeaponDrop", StringComparison.OrdinalIgnoreCase)
        || type.Equals("Metadata/Terrain/Gallows/Act2/2_7/Objects/LandmarkSwordChest", StringComparison.OrdinalIgnoreCase);

    /// <summary>The chests a generated grid's tiles place (the Grim Tangle's boulders, the Tomb of the Consort's wall
    /// coffins, the Red Vale's Refined Arms ...; Agents/docs/poe2-tile-objects.md), with the model the client holds for the
    /// record (<see cref="TileObject.ClientModel"/>).</summary>
    public static List<PlacedTileObject> Poe2TileChests(TerrainCache files, GenerationResult result) =>
        Place(files, result, IsPoe2TileChest, _ => false);

    /// <summary>Whether a tile object is a spawner the client leaves to the server: the Mud Burrow's wall golems
    /// (<c>MudGolemSpawnerBase…</c>), which no room line places, Ogham Village's burning pigs and the small scarabs of
    /// Keth and the Lost City. The Tomb of the Consort's TombWallSpawner is not one: the client's data names no monster for it.</summary>
    public static bool IsPoe2TileSpawner(string type) =>
        type.StartsWith("Metadata/Terrain/Gallows/Act1/1_3/Objects/MudGolemSpawners/", StringComparison.OrdinalIgnoreCase)
        || type.Equals("Metadata/Terrain/Gallows/Act1/1_13/Objects/ExplodingPigSpawner", StringComparison.OrdinalIgnoreCase)
        || type.Equals("Metadata/Terrain/Gallows/Act2/2_4/Objects/SmallScarabSpawner", StringComparison.OrdinalIgnoreCase);

    /// <summary>The monster spawners a generated grid's tiles place.</summary>
    public static List<PlacedTileObject> Poe2TileSpawners(TerrainCache files, GenerationResult result) =>
        Place(files, result, IsPoe2TileSpawner, _ => false);

    /// <summary>Every object a generated grid's tiles place, whatever its type (`poe2 tileobjects`: the search for types
    /// the server does not create).</summary>
    public static List<PlacedTileObject> AllTileObjects(TerrainCache files, GenerationResult result) =>
        Place(files, result, _ => true, _ => true);

    /// <summary>Every <see cref="IsPoe2TileNpc"/> type a tile of the generated records' TileSets (master "TileSet",
    /// includes followed) can place, whether this seed's tiling picked the tile or not: the types server_objects.py
    /// needs rows for, since another seed may place them (the Grim Tangle's glyph walls are ordinary weighted tiles).</summary>
    public static SortedSet<string> Poe2TileSetNpcTypes(TerrainCache files, GenerationResult result)
    {
        var types = new SortedSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in result.Records)
        {
            if (!record.Master.TryGetValue("TileSet", out var tst)) continue;
            foreach (var (_, path, _) in files.TileList(TerrainText.Resolve(record.MasterPath, tst)))
            {
                if (!seen.Add(path) || files.Tile(path) is not { } tile) continue;
                var objects = new List<TileObject>(files.TileObjects(tile));
                objects.AddRange(files.SecondObjects(tile));
                for (int i = 0, n = (tile.Mesh?.Count(c => c == ';') ?? 0) + 1; i < n && (files.TileFlags(tile.Path) & 0x200) != 0; i++)
                    objects.AddRange(files.SubTileObjects(tile, i, null) ?? []);
                foreach (var o in objects)
                    if (IsPoe2TileNpc(o.Type)) types.Add(o.Type);
            }
        }
        return types;
    }

    /// <summary>The .arm rooms of a generated grid, in the order the doodad stage visits them (each record's rooms),
    /// once each: what the recorder writes to &lt;area&gt;_seed&lt;seed&gt;.rooms.json.</summary>
    public static List<PlacedArmRoom> Rooms(GenerationResult result)
    {
        var rooms = new List<PlacedArmRoom>();
        foreach (var record in result.Records)
            foreach (var r in record.Rooms)
            {
                if (!r.Room.Path.EndsWith(".arm", StringComparison.OrdinalIgnoreCase) || r.Orientation is < 0 or > 7) continue;
                if (r.Room.Width == 0 || r.Room.Height == 0) continue;
                var room = new PlacedArmRoom(r.Room.Path, r.X * 23, r.Y * 23, r.Room.Width * 23, r.Room.Height * 23, r.Orientation);
                if (!rooms.Contains(room)) rooms.Add(room);
            }
        return rooms;
    }

    public static List<PlacedTileObject> Transitions(TerrainCache files, GenerationResult result) =>
        Place(files, result, t => files.IsTransitionType(t) || IsEffect(t), tile => files.HasTransition(tile));

    /// <summary>The waypoints a placed .arm room holds as a server object line (type <c>Waypoint</c>) instead of a tile
    /// object: The Ledge's <c>Act1/Area5/Rooms/waypoint.arm</c>. Placed as <see cref="DoodadStage"/>'s room lines
    /// (<c>0x142040770</c>: the cell turned by the room's code, the angle mirrored for codes 4–7 plus (code &amp; 3)·π/2),
    /// which skip them as no client doodad. Not in the recorder's .transitions.json (it records tile objects only).</summary>
    public static List<PlacedTileObject> RoomWaypoints(GenerationResult result)
    {
        var placed = new List<PlacedTileObject>();
        foreach (var record in result.Records)
            foreach (var room in record.Rooms)
            {
                int code = room.Orientation;
                foreach (var d in room.Room.Doodads)
                {
                    if (d.Type != WaypointType) continue;
                    var (cx, cy) = Orientation.Map(code, (int)d.X, (int)d.Y, room.Room.Width * 23, room.Room.Height * 23);
                    float angle = code is >= 4 and < 8 ? MathF.PI * 2 - d.Angle : d.Angle;
                    angle = (angle + (code & 3) * (MathF.PI / 2)) % (MathF.PI * 2);
                    var waypoint = new PlacedTileObject(d.Type, d.Model, room.X * 23 + cx, room.Y * 23 + cy, angle,
                        d.FixedHeight ?? float.NaN, code);
                    if (!placed.Contains(waypoint)) placed.Add(waypoint);
                }
            }
        return placed;
    }

    const string WaypointType = "Metadata/MiscellaneousObjects/Waypoint";

    /// <summary>The named points of the placed .arm rooms ("mapboss", "checkpoint2", "ritual_boss_spawn_override" ...: the
    /// room's point lists, <see cref="NamedPoint"/>), in area cells, turned as the room lines are (<see cref="RoomWaypoints"/>).
    /// The PoE2 boss framework places an area's boss at its "mapboss" point.</summary>
    public static List<Poe2RoomPoint> RoomPoints(GenerationResult result)
    {
        var placed = new List<Poe2RoomPoint>();
        foreach (var record in result.Records)
            foreach (var room in record.Rooms)
            {
                int code = room.Orientation;
                if (code is < 0 or > 7) continue;
                foreach (var p in room.Room.Points)
                {
                    var (cx, cy) = Orientation.Map(code, (int)p.X, (int)p.Y, room.Room.Width * 23, room.Room.Height * 23);
                    float angle = code >= 4 ? MathF.PI * 2 - p.Angle : p.Angle;
                    angle = (angle + (code & 3) * (MathF.PI / 2)) % (MathF.PI * 2);
                    var point = new Poe2RoomPoint(p.Name, room.X * 23 + cx, room.Y * 23 + cy, angle, room.Room.Path)
                    {
                        Section = p.Section,
                        Ground = (code & 1) == 0 ? (room.X * 23, room.Y * 23, room.Room.Width * 23, room.Room.Height * 23) : (room.X * 23, room.Y * 23, room.Room.Height * 23, room.Room.Width * 23),
                    };
                    // A name counts once however many lists hold it; points without one are places of their list.
                    if (!placed.Any(q => (p.Name == "" ? q : q with { Section = point.Section }) == point)) placed.Add(point);
                }
            }
        return placed;
    }

    /// <summary>Whether a room line is a camp of the Conquerors league that the server fills with monsters
    /// (Core's Poe2SupplyCamps). Their .ot has the league's category, so <see cref="Poe2Objects"/> leaves them out.</summary>
    public static bool IsPoe2CampSpawner(string type) =>
        type.StartsWith("Metadata/Terrain/Leagues/Conquerors/Encounters/Supplies/", StringComparison.OrdinalIgnoreCase)
        || type.Equals("Metadata/Terrain/Leagues/Conquerors/Encounters/Act1/G1_5SkeletonCountGuardCamp", StringComparison.OrdinalIgnoreCase);

    /// <summary>The camps the placed rooms have (<see cref="IsPoe2CampSpawner"/>), each with the line its room links to it as
    /// "main_chest" (<see cref="Poe2WorldMap.RoomLinks"/>): the crate that marks the place of the camp's chest. The cells are
    /// turned as every room line's (<see cref="Poe2Objects.RoomLines"/>).</summary>
    public static List<Poe2Camp> Poe2Camps(TerrainCache files, GenerationResult result)
    {
        var camps = new List<Poe2Camp>();
        foreach (var record in result.Records)
            foreach (var room in record.Rooms)
            {
                var lines = room.Room.Doodads;
                if (room.Orientation is < 0 or > 7 || !lines.Any(d => IsPoe2CampSpawner(d.Type))) continue;
                Poe2PlacedObject At(int line)
                {
                    int code = room.Orientation;
                    var d = lines[line];
                    var (cx, cy) = Orientation.Map(code, (int)d.X, (int)d.Y, room.Room.Width * 23, room.Room.Height * 23);
                    float angle = ((code >= 4 ? MathF.PI * 2 - d.Angle : d.Angle) + (code & 3) * (MathF.PI / 2)) % (MathF.PI * 2);
                    return new(d.Type, d.Model, room.Room.Path, room.X * 23 + cx, room.Y * 23 + cy, angle);
                }
                var links = Poe2WorldMap.RoomLinks(files.Text(room.Room.Path) ?? "").Where(l => l.Name is "main_chest" or "small_chest").ToList();
                for (int i = 0; i < lines.Count; i++)
                    if (IsPoe2CampSpawner(lines[i].Type))
                    {
                        var own = links.Where(l => l.A == i && l.B >= 0 && l.B < lines.Count).ToList();
                        camps.Add(new(At(i), own.Where(l => l.Name == "main_chest").Select(l => At(l.B)).FirstOrDefault())
                            { Small = [.. own.Where(l => l.Name == "small_chest").Select(l => At(l.B))] });
                    }
            }
        return camps;
    }

    /// <summary>The <see cref="QuestTypes"/> objects of a generated grid, placed as <see cref="Transitions"/>.</summary>
    public static List<PlacedTileObject> QuestObjects(TerrainCache files, GenerationResult result) =>
        Place(files, result, QuestTypes.Contains, _ => false);

    // The tile objects of the types kept; a tile is looked at when it has one of them (has) or an effect. The model is
    // the one the client holds for the record (TileObject.ClientModel).
    static List<PlacedTileObject> Place(TerrainCache files, GenerationResult result, Func<string, bool> keep, Func<TileDef, bool> has)
    {
        var grid = result.Grid;
        var records = result.Records;
        var placed = new List<PlacedTileObject>();
        for (int y = 0; y < grid.Height; y++)
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid[x, y] is not { IsOrigin: true } e) continue;
                var tile = e.Tile;
                if (!has(tile) && !files.TileObjects(tile).Concat(files.SecondObjects(tile)).Any(o => IsEffect(o.Type) || keep(o.Type))) continue;
                int index = 0;
                for (int k = 0; k < records.Count; k++)
                    if (x >= records[k].X && x < records[k].X + records[k].W && y >= records[k].Y && y < records[k].Y + records[k].H) index = k;
                string? reskin = records.Count != 0 ? records[index].Master.GetValueOrDefault("Reskin") : null;

                void Line(TileObject o, int cellX, int cellY, float angle)
                {
                    if (!keep(o.Type)) return;
                    var (cx, cy) = Orientation.Map(e.Orientation, cellX, cellY, tile.Width * 23, tile.Height * 23);
                    string ao = IsEffect(o.Type) && EffectModel(files, o.Type) is { } own ? own : o.ClientModel(tile.Path, files.Exists);
                    placed.Add(new PlacedTileObject(o.Type, ao, x * 23 + cx, y * 23 + cy,
                        TilePlacement.Angle(e.Orientation, angle), o.Z - e.HeightOffset * 7.8125f, e.Orientation)
                        { Pose = Poe2Pose.Placed(e.Orientation, o.Pose) });
                }

                var objects = files.TileObjects(tile);
                if (objects.Count != 0 && (files.TileFlags(tile.Path) & 0x200) != 0) SubTiles(files, tile, reskin, Line);
                else if (objects.Count != 0)
                {
                    if (reskin is { Length: > 0 }) objects = files.ReskinObjects(tile, reskin) ?? objects;
                    foreach (var o in objects) Line(o, o.CellX, o.CellY, o.Angle);
                }
                foreach (var o in files.SecondObjects(tile)) Line(o, o.CellX, o.CellY, o.Angle);
            }
        return placed;
    }

    // An effect's model is its type's Animated animated_object (the record's virtual .ao is not what the client holds:
    // 1_5_1's slave_crater_v01_01_glowyFX record is crater_glow.ao).
    static string? EffectModel(TerrainCache files, string type) =>
        files.Text(type + ".ot") is { } text
            ? TerrainText.Lines(text).Select(l => l.Trim()).Where(l => l.StartsWith("animated_object", StringComparison.Ordinal))
                .Select(l => l[(l.IndexOf('"') + 1)..l.LastIndexOf('"')]).FirstOrDefault()
            : null;

    // As DoodadStage.SubTileDoodads: each sub-tile's mesh objects, turned by the slot's code inside its span.
    static void SubTiles(TerrainCache files, TileDef tile, string? reskin, Action<TileObject, int, int, float> line)
    {
        if (files.Walk(tile.Path) is not { } walkData || walkData.SubTiles.Length < tile.Width * tile.Height) return;
        SubTileWalk Slot(int u, int v) => walkData.SubTiles[v * tile.Width + u];
        for (int v = 0; v < tile.Height; v++)
            for (int u = 0; u < tile.Width; u++)
            {
                var slot = Slot(u, v);
                if ((slot.G & 0xe) != 0) continue;
                if (files.SubTileObjects(tile, slot.Mesh, reskin) is not { } objects) continue;
                int w = 1, h = 1;
                while (u + w < tile.Width && (Slot(u + w, v).G & 2) != 0) w++;
                while (v + h < tile.Height && (Slot(u, v + h).G & 4) != 0) h++;
                int code = slot.Code;
                if ((code & 1) != 0) (w, h) = (h, w);
                var (t0, t1, t2) = TilePlacement.Row(code);
                foreach (var o in objects)
                {
                    Span<float> a = [w * 250 - o.X, o.X, h * 250 - o.Y, o.Y];
                    float px = u * 250f + a[t1 + 2 * t0], py = v * 250f + a[(t0 == 0 ? 2 : 0) + t2];
                    line(o with { Pose = Poe2Pose.Placed(code, o.Pose) }, (int)MathF.Floor(px * 0.092f), (int)MathF.Floor(py * 0.092f), TilePlacement.Angle(code, o.Angle));
                }
            }
    }
}
