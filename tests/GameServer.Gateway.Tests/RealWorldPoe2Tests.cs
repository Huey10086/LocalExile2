// Opt in with LE2_STAGE pointing to an isolated generation from install_data.py.
// The test reads local data and drives an in-process session without launching the game.
using System.Buffers.Binary;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using GameServer.Data.Ggpk;
using GameServer.Data.Terrain.Generation;
using GgDump;
using Xunit;
using Xunit.Abstractions;
using Cell = (int X, int Y);

namespace GameServer.Gateway.Tests;

[CollectionDefinition("Private campaign", DisableParallelization = true)]
public sealed class PrivateCampaignCollection : ICollectionFixture<LocalStage> { }

/// <summary>The installed bundles, opened on the first use and kept for the class. The Gateway shares its terrain files
/// between areas and seeds in the same way.</summary>
public sealed class LocalBundles : IDisposable
{
    // The opened files and what was read of them: made once, then lent to one owner after the other. Every part of a divided test makes a fixture of its
    // own, and opening them and reading the same rooms and tiles again took a good part of its time. Who has them has them for himself: they are not thread-safe.
    sealed class Opened(GameFileSystem files)
    {
        readonly Dictionary<string, byte[]?> tables = new(StringComparer.OrdinalIgnoreCase);
        TerrainCache? terrain;

        public TerrainCache Terrain => terrain ??= new(Read);

        // The tables are few, and each level asks for the same ones; nobody writes into them.
        public byte[]? Read(string path)
        {
            if (!path.EndsWith(".datc64", StringComparison.OrdinalIgnoreCase)) return files.TryReadFile(path, out var data) ? data : null;
            if (!tables.TryGetValue(path, out var table)) tables[path] = table = files.TryReadFile(path, out var read) ? read : null;
            return table;
        }
    }

    static readonly System.Collections.Concurrent.ConcurrentBag<Opened> Free = [];

    readonly Lazy<Opened> opened = new(() =>
    {
        if (Free.TryTake(out var used)) return used;
        string bundles = Environment.GetEnvironmentVariable("Game_POE2_BUNDLES")
            ?? @"C:\Program Files (x86)\Steam\steamapps\common\Path of Exile 2\Bundles2";
        string worker = Path.Combine(Directory.GetCurrentDirectory(), "Tools/ooz/ooz_worker.mjs");
        Assert.True(System.IO.File.Exists(Path.Combine(bundles, "_.index.bin")), bundles);
        Assert.True(System.IO.File.Exists(worker), worker);
        var decoder = new NodeOodleDecoder("node", worker);
        var files = GameFileSystem.OpenBundles(bundles, decoder);
        return new Opened(files);
    });

    internal byte[]? Read(string path) => opened.Value.Read(path);

    public byte[]? File(string path) => Read(path);

    public bool Exists(string path) => opened.Value.Terrain.Exists(path);

    internal TerrainCache Terrain => opened.Value.Terrain;

    public Poe2Level Generate(string area, uint seed) => Poe2Level.Generate(opened.Value.Terrain, Read, area, seed);

    /// <summary>A floor of the Trial of the Sekhemas with all its rooms, as the Gateway makes it.</summary>
    public Poe2Level GenerateExpedition(string floor, uint seed) => Poe2TrialTerrain.GenerateExpedition(opened.Value.Terrain, Read, floor, seed);

    /// <summary>As the official server made it for a character of the Conquerors league (Poe2MapWorld 57:1).</summary>
    public Poe2Level GenerateConquerors(string area, uint seed) =>
        Poe2Level.Generate(opened.Value.Terrain, Read, area, seed, league: 57, worldMapSeed: 1, leagueSite: area == "G1_5" ? "ConquerorsSuppliesEzomyte" : null);   // Poe2MapWorld.SiteOf

    public void Dispose()
    {
        if (opened.IsValueCreated) Free.Add(opened.Value);
    }
}

[Collection("Private campaign")]
public sealed partial class RealWorldPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    internal static string? SkipReason =>
        string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LE2_STAGE"))
            ? "Requires a private PoE2 data stage. See Agents/docs/poe2-1.0.md."
            : null;

    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = SkipReason; }
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = SkipReason; }

    // LE2_STAGE, checked to be a complete generation.
    JsonDocument OpenStage(out string stage)
    {
        stage = Path.GetFullPath(Environment.GetEnvironmentVariable("LE2_STAGE")!);
        var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(stage, "manifest.json")));
        Assert.False(manifest.RootElement.GetProperty("partial").GetBoolean());
        Assert.Equal(Poe2Build.Profile, manifest.RootElement.GetProperty("profile").GetString());
        output.WriteLine($"Local server data for Steam build {manifest.RootElement.GetProperty("steamBuild")}");
        return manifest;
    }

    // Leaps and charges over the Riverbank's own cells: from open ground none ends on closed ground or behind a wall, and some
    // cross a gap, which only the projectile layer tells.
    [LocalWorldFact]
    public void No_leap_ends_on_closed_ground()
    {
        using var manifest = OpenStage(out _);
        var layout = ServerLevelsPoe2.From(bundles.Generate("G1_1", 2));
        var lands = layout.Walkable!;
        var over = InstanceSessionPoe2.Walkable(layout.ShotCells!, layout.Width, layout.Height);
        Assert.Equal(layout.Width * layout.Height, layout.Heights!.Length);
        Assert.Contains(layout.Heights, h => h != 0);
        int moved = 0, short_ = 0, gaps = 0;
        for (int y = 5; y < layout.Height; y += 11)
            for (int x = 5; x < layout.Width; x += 11)
            {
                if (!lands(x, y) || !over(x, y)) continue;
                foreach (var (dx, dy) in ((int, int)[])[(30, 0), (0, 30), (-30, 0), (0, -30), (21, 21), (-21, 21), (17, -25), (-9, -28)])
                {
                    var end = Poe2MoveEnd.Of((x, y), (x + dx, y + dy), lands, over);
                    Assert.True(lands(end.X, end.Y));
                    moved++;
                    if (end != (x + dx, y + dy)) short_++;
                    if (end != Poe2MoveEnd.Of((x, y), (x + dx, y + dy), lands, lands)) gaps++;
                }
            }
        output.WriteLine($"{moved} leaps, {short_} cut short, {gaps} over a gap");
        Assert.True(moved > 1000 && short_ > 0 && gaps > 0);
    }

    // The ramp of the Riverbank's gate: below it is closed ground. Mace Strike and Punch at the ground there (live
    // 2026-12-25) took the player 16 cells into it, and the click on the gate after that did nothing.
    [LocalWorldTheory]
    [InlineData(1277, 1275, 1, 19, true)]
    [InlineData(1277, 1276, 0, 18, true)]
    [InlineData(1277, 1275, 1, 19, false)]
    public void An_attack_below_the_ramp_stays_on_open_ground(int x, int y, int aimX, int aimY, bool mace)
    {
        using var manifest = OpenStage(out string stage);
        var layout = ServerLevelsPoe2.From(bundles.Generate("G1_1", 2));
        var walkable = layout.Walkable!;
        Assert.True(walkable(x, y));
        Assert.False(walkable(x + aimX, y + aimY));
        var itemTypes = Poe2Items.Load(Path.Combine(stage, Poe2Items.DefaultPath));
        var warrior = Poe2Classes.Of(CharacterClass.Warrior);
        var club = Poe2Items.StartingWeapon(itemTypes, warrior.Index)!;
        var session = new InstanceSessionPoe2(new(x, y, 100, ClassRow: warrior.Index, Skills: Poe2StartingSkills.For(warrior, club),
            Visible: [Poe2Items.Visible(club)]), walkable: walkable, itemTypes: itemTypes, weapon: club)
            { WalkArea = Poe2Pathfinder.Area.FromGrid(layout.Cells!, layout.Width, layout.Height) };
        session.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        string skill = (mace ? Poe2StartingSkills.WeaponAttackId : Poe2StartingSkills.PunchId).ToString("X8");

        session.Handle(Convert.FromHexString("01A500" + skill + "0400FF00" + aimX.ToString("X8") + aimY.ToString("X8")), 1);
        session.Handle(Convert.FromHexString("01AC00"), 1);
        for (double t = 1; t < 5; t += 1 / 30.0)
        {
            session.Tick(t);
            var cell = session.Walk.Cell(t);
            Assert.True(walkable(cell.X, cell.Y), $"{cell} at {t - 1:0.00} s");
        }

        // Put there all the same, the next click takes him out.
        session.Walk.Place(1278, 1291, 5);
        session.Handle(Convert.FromHexString("01A500" + skill + "0400FF00" + "00000000" + "FFFFFFEC"), 5.1);
        for (double t = 5.1; t < 8; t += 1 / 30.0) session.Tick(t);
        var end = session.Walk.Cell(8);
        Assert.True(walkable(end.X, end.Y), $"{end}");
    }

    // Tiles filed a second time under their key with the free corner heights at 0 (0x1421855a0): without them the first
    // three stop (G4_8b's and G6_6_2's hashes are this generator's own, no client logged those seeds). The others are the
    // client's own hashes; the last four before G4_2_2 depend on where overlays go. G4_2_2 seed 2 needs the tile its set
    // lists with "//" (the client's own hash, 2026-12-25: it is over the name with both slashes).
    [LocalWorldTheory]
    [InlineData("G1_8", 2, 3656568148)]
    [InlineData("G4_8b", 1, 311607507)]
    [InlineData("G6_6_2", 1, 1501297595)]
    [InlineData("G1_town", 1, 892597717)]
    [InlineData("G1_2", 1, 13315637)]
    [InlineData("G1_4", 1, 326038131)]
    [InlineData("G1_11", 1, 3649175260)]
    [InlineData("G1_11", 2, 699786937)]
    [InlineData("G3_1", 1, 3928872577)]
    [InlineData("G6_6_2", 3454989376, 948299112)]
    [InlineData("G4_2_2", 2, 2707790435)]
    public void A_layout_keeps_its_tiles(string area, uint seed, uint hash) => Assert.Equal(hash, bundles.Generate(area, seed).TileHash);

    // Seed 2 rolls a stone circle, whose tiles come from the pool's store: in a .tgr level (the first two) and a .dgr one.
    [LocalWorldTheory]
    [InlineData("MapWetlands")]
    [InlineData("MapBackwash")]
    [InlineData("MapDecay")]
    public void A_map_with_a_stone_circle_generates(string area) =>
        Assert.Contains(bundles.Generate(area, 2).Rooms, r => r.Path.Contains("/StoneCircle", StringComparison.OrdinalIgnoreCase));

    // Seeds 1 and 7 have arena.arm, seed 2 arena_flip.arm.
    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    public async Task The_Cemetery_has_Lachlann_and_all_its_ways(uint seed)
    {
        using var manifest = OpenStage(out string stage);
        var layout = await Levels(stage).Load("G1_7", seed);
        var (exits, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById("G1_7")!.Hash, seed, layout);
        Assert.Equal(["G1_11", "G1_6", "G1_8", "G1_9"], exits.Where(e => e.InAreaTarget is null)
            .Select(e => Poe2Areas.ByHash(e.DestinationHash16)!.Id).Order(StringComparer.Ordinal));
        var table = Poe2Bosses.Load(Path.Combine(stage, Poe2Bosses.DefaultPath));
        var spots = table.SpotsOf("G1_7", layout.Bosses, objects, [.. layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))]);
        var boss = Assert.Single(spots.Own).Value;
        Assert.True(layout.Walkable!(boss.X, boss.Y));
    }

    // The ship lies beside each of these islands in the same level, and nothing served leads off it: who comes from Kingsmarch
    // must arrive on ground that is not the deck its ladder stands on.
    [LocalWorldFact]
    public void Act_4s_islands_are_reached_ashore_and_not_on_the_ship()
    {
        using var manifest = OpenStage(out _);
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            var stranded = new List<string>();
            foreach (string id in new[] { "G4_1_1", "G4_2_1", "G4_3_1", "G4_7", "G4_9_", "G4_11_1a", "G4_11_1b", "G4_14" })
            {
                var layout = ServerLevelsPoe2.From(bundles.Generate(id, 2));
                var (exits, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById(id)!.Hash, 2, layout);
                var walkable = layout.Walkable!;
                var at = Poe2Areas.Arrival(Poe2Areas.ById("G4_town")!.Hash, exits, objects, walkable) ?? Poe2Travel.FallbackArrival(objects, exits, walkable);
                var reached = new HashSet<(int X, int Y)>();
                var next = new Queue<(int X, int Y)>();
                if (at is { } start && walkable(start.X, start.Y) && reached.Add(start)) next.Enqueue(start);
                while (next.TryDequeue(out var c))
                    foreach (var n in new[] { (X: c.X + 1, c.Y), (X: c.X - 1, c.Y), (c.X, Y: c.Y + 1), (c.X, Y: c.Y - 1) })
                        if (walkable(n.X, n.Y) && reached.Add(n)) next.Enqueue(n);
                bool aboard = objects.Single(o => o.Type == Poe2Travel.ShipLadder) is var ladder && Enumerable.Range(-10, 21).Any(dx => Enumerable.Range(-10, 21).Any(dy => reached.Contains((ladder.X + dx, ladder.Y + dy))));
                output.WriteLine($"{id}: arrives at {at}, {reached.Count} cells, {(aboard ? "aboard" : "ashore")}");
                if (aboard || reached.Count == 0) stranded.Add($"{id} at {at}");
            }
            Assert.Empty(stranded);
        }
        finally { Poe2Areas.ServeLaterActs([]); (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false); }
    }

    // The map bosses beside or over a pit, and the Rat King, have their rooms' markers' heights: a fixed one (TitanArenaMiddle), or
    // the ground's under the marker, × -7.8125 (BossHeightGetter at 64 in the Cisterns and 0 in the map, the snake's at -7).
    [LocalWorldTheory]
    [InlineData("MapForge", 1, "TitanBoss/TitanBossMap", 198.1f)]
    [InlineData("MapPrecipice", 1, "TitanBoss/TitanBossMap", 198.1f)]
    [InlineData("MapMarrow", 1, "GiantSnakeSkeletonBoss/GiantSkeletonSnakeBossMap", 54.69f)]
    [InlineData("G5_3_1", 1, "RatKing/RatKing", -500f)]
    [InlineData("MapSeptic", 1, "RatKing/RatKingMAP_", 0f)]
    public void A_boss_has_his_rooms_height(string area, uint seed, string boss, float height)
    {
        using var manifest = OpenStage(out string stage);
        Program.UsePoe2LaterActs(bundles.Read);
        Program.UsePoe2Endgame(bundles.Read);
        try
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate(area, seed));
            var (_, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById(area)!.Hash, seed, layout);
            var table = Poe2Bosses.Load(Path.Combine(stage, Poe2Bosses.DefaultPath));
            var spots = table.SpotsOf(area, layout.Bosses, objects, [.. layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))]);
            var placed = Assert.Single(table.Place(area, objects, spots, new HashSet<string>()), o => o.Type == "Metadata/Monsters/" + boss);
            Assert.Equal(height, placed.Height!.Value, 0.1f);
        }
        finally
        {
            Poe2Areas.ServeLaterActs([]);
            (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false);
            Poe2Areas.ServeEndgame([]);
            Poe2Endgame.Reset();
            (Poe2Endgame.Rules, Poe2Endgame.Enabled) = (null, false);
        }
    }

    // Zalmarath stands in the abyss beside his platform, at its height (PORTING-POE2.md, "A boss off the ground").
    [LocalWorldFact]
    public void Zalmarath_stands_at_his_platforms_height()
    {
        using var manifest = OpenStage(out string stage);
        var layout = ServerLevelsPoe2.From(bundles.Generate("G2_7", 2));
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            var (_, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById("G2_7")!.Hash, 2, layout);
            var table = Poe2Bosses.Load(Path.Combine(stage, Poe2Bosses.DefaultPath));
            var spots = table.SpotsOf("G2_7", layout.Bosses, objects, [.. layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))]);

            var boss = Assert.Single(table.Place("G2_7", objects, spots, new HashSet<string>()), o => o.Type == "Metadata/Monsters/TitanBoss/TitanBoss");

            Assert.False(layout.Walkable!(boss.X, boss.Y));
            // boss_01.arm has -296.875; it arrives here as -296.88.
            Assert.Equal(-296.88f, boss.Height);
            // The abyss is closed to walking and open to projectiles: from the platform's nearest edge the way to him is clear.
            var edge = (from x in Enumerable.Range(boss.X - 60, 121) from y in Enumerable.Range(boss.Y - 60, 121)
                        where layout.Walkable!(x, y) orderby (x - boss.X) * (x - boss.X) + (y - boss.Y) * (y - boss.Y) select (X: x, Y: y)).First();
            output.WriteLine($"boss ({boss.X}, {boss.Y}), edge {edge}");
            Assert.All(Enumerable.Range(0, 101), i =>
            {
                int x = edge.X + (boss.X - edge.X) * i / 100, y = edge.Y + (boss.Y - edge.Y) * i / 100;
                Assert.True(layout.ShotCells![y * layout.Width + x] > 2, $"({x}, {y}) is {layout.ShotCells[y * layout.Width + x]}");
            });
            // The lab's place and shot (live 2026-12-25 07:34:02): the plain bow shot, 45 cells away.
            Assert.Equal((3170, 1414), (boss.X, boss.Y));
            Assert.True(Shoot(layout.ShotCells) < 10_000);
            Assert.Equal(10_000, Shoot(null));   // as it was: the walk map stopped it at the edge

            int Shoot(byte[]? shots)
            {
                var row = Poe2Classes.Of(CharacterClass.Ranger);
                var bow = Poe2Items.Load(Path.Combine(stage, Poe2Items.DefaultPath))["Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1"];
                var gems = Poe2Gems.Load(Path.Combine(stage, Poe2Gems.DefaultPath));
                // His targeting size (25 cells) reaches over the edge, 15 cells from him, to an arrow stopped there: with it both
                // shots hit. Without it only the ground decides.
                var variety = Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.DefaultPath))[boss.Type] with { SecondarySize = 0, TargetingSize = 0 };
                var s = new InstanceSessionPoe2(new PlayerObjectPoe2(3125, 1414, Life: 1000, Mana: 100, ClassRow: row.Index,
                    Skills: Poe2StartingSkills.For(row, bow, gems: gems)), objectType: row.ObjectType, weapon: bow, random: new Random(1), gemTable: gems,
                    walkable: layout.Walkable, monsters: [new Poe2Monster(boss.Type, variety.Row, 22, new MonsterObjectPoe2(boss.X, boss.Y, 10_000, MonsterObjectPoe2.BaseComponents), variety)])
                { WalkArea = Poe2Pathfinder.Area.FromGrid(layout.Cells!, layout.Width, layout.Height), ShotGrid = shots is null ? null : (shots, layout.Width, layout.Height) };
                s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
                s.Handle(Convert.FromHexString($"01A500{Poe2StartingSkills.WeaponAttackId:X8}0400FF08{s.MonsterId(0):X8}{boss.X:X8}{boss.Y:X8}"), 0);
                s.Handle(Convert.FromHexString("01AC00"), 0);
                for (double t = 0; t < 3; t += 1 / 30.0) s.Tick(t);
                return s.MonsterLife(0);
            }
        }
        finally
        {
            Poe2Areas.ServeLaterActs([]);
            (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false);
        }
    }

    // Diamora's and Tavakai's: the room before the arena places a CheckpointBoss.
    [LocalWorldTheory]
    [InlineData("G4_3_2", 1)]
    [InlineData("G4_3_2", 2)]
    [InlineData("G4_11_2", 1)]
    [InlineData("G4_11_2", 2)]
    public async Task The_checkpoint_before_a_boss_lights_when_the_player_comes_to_it(string id, uint seed)
    {
        using var manifest = OpenStage(out string stage);
        var layout = await Levels(stage).Load(id, seed);
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            var area = Poe2Areas.ById(id)!;
            var types = Poe2ServerObjects.WithLater(Poe2ServerObjects.Load(Path.Combine(stage, Poe2ServerObjects.DefaultPath)),
                Poe2ServerObjects.LoadLater(LocalStage.Of(Poe2ServerObjects.LaterPath)), false, []);
            var objects = Poe2ServerObjects.InArea(Program.Poe2Layout("local-test", area.Hash, seed, layout).Item2, types, []);
            var boss = objects.First(o => o.TypePath == "Metadata/MiscellaneousObjects/CheckpointBoss");
            var beside = (from dy in Enumerable.Range(-6, 13)
                          from dx in Enumerable.Range(-6, 13)
                          where Math.Max(Math.Abs(dx), Math.Abs(dy)) > InstanceSessionPoe2.CheckpointFootprint && layout.Walkable!(boss.GridX + dx, boss.GridY + dy)
                          select (X: boss.GridX + dx, Y: boss.GridY + dy)).First();
            IReadOnlyList<int>? saved = null;
            var session = new InstanceSessionPoe2(new(beside.X, beside.Y, 100), area: area, walkable: layout.Walkable, serverObjects: objects,
                onCheckpoints: lit => saved = lit);
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            session.Tick(1);
            Assert.NotNull(saved);
            var last = session.ServerObject(session.CheckpointObject(session.LastCheckpoint));
            Assert.Equal((boss.TypePath, boss.GridX, boss.GridY, 1), (last.TypePath, last.GridX, last.GridY, last.State(InstanceSessionPoe2.CheckpointState)));
        }
        finally
        {
            Poe2Areas.ServeLaterActs([]);
            (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false);
        }
    }

    // The dungeon's pre-unique room goes on a fill record (0x14247a8e0). On a single entry it broke the fill of seed 19
    // and stood in the closed fields of seed 2.
    [LocalWorldTheory]
    [InlineData(2)]
    [InlineData(19)]
    public void Ogham_Villages_decree_can_be_walked_to(uint seed)
    {
        var layout = ServerLevelsPoe2.From(bundles.Generate("G1_13_2", seed));
        var walkable = layout.Walkable!;
        var decree = Assert.Single(layout.Objects!, o => o.Type.EndsWith("/VillageGlyph1", StringComparison.Ordinal));
        var (exits, _) = Program.Poe2Layout("local-test", Poe2Areas.ById("G1_13_2")!.Hash, seed, layout);
        var entrance = exits.Single(e => e.DestinationHash16 == Poe2Areas.ById("G1_13_1")!.Hash);
        var start = InstanceSessionPoe2.ExitTrigger(entrance.GridX, entrance.GridY, walkable);
        var seen = new HashSet<(int X, int Y)> { start };
        var queue = new Queue<(int X, int Y)>(seen);
        while (queue.TryDequeue(out var c))
            foreach (var n in new[] { (X: c.X + 1, c.Y), (X: c.X - 1, c.Y), (c.X, Y: c.Y + 1), (c.X, Y: c.Y - 1) })
                if (walkable(n.X, n.Y) && seen.Add(n)) queue.Enqueue(n);
        Assert.Contains(seen, c => Math.Max(Math.Abs(c.X - decree.X), Math.Abs(c.Y - decree.Y)) <= InstanceSessionPoe2.TalkReach);
    }

    // Its room hides the gate to the Manor from the client up to the last cell of the ground (InstanceSessionPoe2.ArenaExits.cs).
    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(19)]
    public void Ogham_Villages_gate_to_the_Manor_is_walked_into(uint seed)
    {
        var (village, manor) = (Poe2Areas.ById("G1_13_2")!, Poe2Areas.ById("G1_14")!);
        var layout = ServerLevelsPoe2.From(bundles.Generate(village.Id, seed));
        var walkable = layout.Walkable!;
        var (exits, _) = Program.Poe2Layout("local-test", village.Hash, seed, layout);
        var gate = Assert.Single(exits, e => e.ArenaBoss is not null);
        Assert.Equal((manor.Hash, Act1BossScripts.Executioner), (gate.DestinationHash16, gate.ArenaBoss));

        var step = InstanceSessionPoe2.ExitTrigger(gate.GridX, gate.GridY, walkable);
        int From((int X, int Y) c) => Math.Max(Math.Abs(c.X - step.X), Math.Abs(c.Y - step.Y));
        Assert.True(walkable(step.X, step.Y));
        // Who comes back from the Manor arrives outside its reach, and walks from there into it.
        var start = Poe2Areas.Arrival(manor.Hash, exits, layout.Objects!, walkable,
            [.. layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))]);
        Assert.NotNull(start);
        Assert.InRange(From(start.Value), InstanceSessionPoe2.ArenaExitReach + 1, 40);
        output.WriteLine($"gate ({gate.GridX}, {gate.GridY}), taken round {step}, arrival {start}");
    }

    [LocalWorldFact]
    public async Task Ogham_Manors_elevator_and_the_bosses_rooms()
    {
        using var manifest = OpenStage(out string stage);
        var layout = await Levels(stage).Load("G1_15", 1);
        var (exits, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById("G1_15")!.Hash, 1, layout);
        // Two stairs with two ends each, and the elevator down to Geonor and up again.
        Assert.Equal(6, exits.Count(e => e.InAreaTarget is not null));
        var table = Poe2Bosses.Load(Path.Combine(stage, Poe2Bosses.DefaultPath));
        var points = layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room)).ToList();
        var spots = table.SpotsOf("G1_15", layout.Bosses, objects, points);
        string RoomOf(string boss) => Path.GetFileName(points.First(p => (p.X, p.Y, p.Angle) == spots.Own[boss + "#1"]).Room).ToLowerInvariant();
        Assert.StartsWith("chapel_", RoomOf(Act1BossScripts.Candlemass));
        Assert.Equal("boss.arm", RoomOf(Act1BossScripts.Geonor));
    }

    // The later acts' ways (Poe2Transitions): a boss's door of its own type, exits beside their room's entrance point and not
    // its arena door, one a quest flag opens and one a script opens.
    [LocalWorldTheory]
    [InlineData("G2_4_3", "BossTransition_Default", "teleport1-KethSanctumArenaEntrance", true, null, false)]
    [InlineData("G2_4_1", "AreaTransition_Animate", "entrance3", false, null, false)]
    [InlineData("G5_13", "AreaTransition_Animate", "entrance2", false, null, false)]
    [InlineData("G2_1", "AreaTransition_Animate", "entrance2", false, null, false)]
    [InlineData("G3_3", "WaterwaysTransition", "entrance3", false, "G3_2_2EntranceOpened", false)]
    [InlineData("G6_6_1", "AreaTransition_Animate_Toggleable", "entrance2", false, null, true)]
    public void A_later_areas_ways_are_told_from_its_rooms(string area, string type, string way, bool within, string? flag, bool scripted)
    {
        var level = bundles.Generate(area, 1);
        var line = Assert.Single(level.Objects, o => o.Way == way);
        Assert.Equal((type, within, flag, scripted), (line.Type.Split('/')[^1], line.Target is not null, line.OpenFlag, line.Scripted));
        if (within) return;
        double nearest = level.Points.Where(p => p.Room == line.Room && p.Name.StartsWith("entrance", StringComparison.Ordinal))
            .Min(p => Math.Sqrt(Math.Pow(p.X - line.X, 2) + Math.Pow(p.Y - line.Y, 2)));
        Assert.InRange(nearest, 0, 100);
    }

    // Act 6's ways a script opens (Poe2ScriptedWays): where the level says each leads, and that its opener can be reached first.
    [LocalWorldTheory]
    [InlineData("G6_5", "teleport1-Arena", "A6LumeriusChildDissolved", null, "Metadata/NPC/Four_Act6/TheCountess")]
    [InlineData("G6_6_1", "entrance2", "NexusOfNightmareEntranceSeen", null, "Metadata/Terrain/Gallows/Act6/6_6_1/Objects/NexusOfNightmareEntranceQuestFlag")]
    [InlineData("G6_6_2", "teleport7-TitleCardBeastNexusArena", null, Poe2ScriptedWays.BeastArenaDoor, Poe2ScriptedWays.BeastArenaDoor)]
    public void Act_6s_only_ways_on_open(string area, string way, string? flag, string? by, string opener)
    {
        for (uint seed = 1; seed <= 3; seed++)
        {
            var level = bundles.Generate(area, seed);
            var line = Assert.Single(level.Objects, o => o.Way == way);
            var opened = Poe2ScriptedWays.Opened(area, ServerLevelsPoe2.ToArea(line));
            Assert.True(line.Scripted && Poe2Areas.IsExit(opened));
            Assert.Equal((flag, by), (opened.OpenFlag, opened.OpenedBy));
            // The opener stands on the way's own side, near it.
            var at = Assert.Single(level.Objects, o => o.Type == opener);
            Assert.InRange(Math.Sqrt(Distance((at.X, at.Y), (line.X, line.Y))), 0, 100);
        }
    }

    // Where the Executioner's soldiers wait and land. Recorded on the official server, 28 Dec, 1.0.1: the same three kinds of places in his room.
    [LocalWorldFact]
    public void The_Executioners_room_has_the_places_of_his_soldiers()
    {
        for (uint seed = 1; seed <= 3; seed++)
        {
            var places = GameServer.Core.Protocol.Instance.InstanceSessionPoe2.BossPlaces(ServerLevelsPoe2.From(bundles.Generate("G1_13_2", seed)).Objects!);
            int Of(string kind) => places.Count(p => p.Type.EndsWith("/" + kind, StringComparison.Ordinal));
            // (His room comes in two forms; the recorded one is the first.)
            Assert.Contains((Of("ExecutionerBossTargetMarkerSerialized"), Of("MeleeMercSpawner"), Of("RangedMercSpawner")), new[] { (26, 25, 11), (29, 26, 12) });
        }
    }

    // Behind Jamanra's arena (Poe2Transitions.InLineOrder): the way into the canyon, and the canyon's way back beside it.
    [LocalWorldFact]
    public void The_canyon_behind_Jamanras_arena_can_be_entered_and_left()
    {
        for (uint seed = 1; seed <= 5; seed++)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate("G2_3", seed));
            var exits = Poe2Areas.Exits(new Poe2Areas.Area("G2_3", 0xfaaf, 20, ["G2_2", "G2_town"]), layout.Objects!, [], roomTags: layout.RoomTags, telepads: layout.Telepads);
            var into = Assert.Single(exits, e => e.OpenFlag == "OpenTheDesertGatesKilledBoss");
            var line = Assert.Single(layout.Objects!, o => o.Way == "teleport2" && o.Room!.EndsWith("/SubCanyon/Rooms/Unique/start.arm", StringComparison.OrdinalIgnoreCase));
            var back = Assert.Single(exits, e => (e.GridX, e.GridY) == (line.X, line.Y));
            Assert.InRange(Math.Sqrt(Distance(into.InAreaTarget!.Value, (back.GridX, back.GridY))), 0, 60);
            Assert.InRange(Math.Sqrt(Distance(back.InAreaTarget!.Value, (into.GridX, into.GridY))), 0, 60);
            // The arena's door at the other end stays closed.
            var door = Assert.Single(layout.Objects!, o => o.Way == "teleport3disabled-Arena");
            Assert.DoesNotContain(exits, e => (e.GridX, e.GridY) == (door.X, door.Y));
            Assert.True(Distance((door.X, door.Y), (into.GridX, into.GridY)) > 100 * 100);
        }
    }

    // "Return to Ship" (Poe2Travel.RowBoatWays): from the deck cell the ladder to Kingsmarch and Makoru can be walked to.
    [LocalWorldTheory]
    [InlineData("G4_1_1")]
    [InlineData("G4_2_1")]
    [InlineData("G4_3_1")]
    [InlineData("G4_7")]
    [InlineData("G4_11_1a")]
    [InlineData("G4_11_1b")]
    [InlineData("G4_14")]
    public void The_row_boat_comes_to_the_deck_with_the_ladder_and_Makoru(string area)
    {
        for (uint seed = 2; seed <= 3; seed++)   // G4_11_1b's seed 1 is one that stops (011-level-generation.md)
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate(area, seed));
            var walkable = layout.Walkable!;
            var ways = Poe2Travel.RowBoatWays(layout.Objects!, walkable);
            Assert.True(walkable(ways["rowtoshore"].X, ways["rowtoshore"].Y));
            var deck = new HashSet<Cell> { ways["returntoboat"] };
            var next = new Queue<Cell>(deck);
            Assert.True(walkable(next.Peek().X, next.Peek().Y));
            while (next.TryDequeue(out var c))
                foreach (var n in new Cell[] { (c.X + 1, c.Y), (c.X - 1, c.Y), (c.X, c.Y + 1), (c.X, c.Y - 1) })
                    if (walkable(n.X, n.Y) && deck.Add(n)) next.Enqueue(n);
            Assert.DoesNotContain(ways["rowtoshore"], deck);   // the ship lies apart
            foreach (string type in new[] { Poe2Travel.ShipLadder, "Metadata/NPC/Four_Act4/LilyRothsCrew/BoatCaptainFemale" })
            {
                var at = layout.Objects!.First(o => o.Type == type);
                Assert.True(deck.Any(c => Distance(c, (at.X, at.Y)) <= 15 * 15), $"{area} seed {seed}: no way from {ways["returntoboat"]} to {type} at ({at.X}, {at.Y}).");
            }
        }
    }

    // Its one way back to Act 1 is closed and stands in a pocket of 7 cells.
    [LocalWorldFact]
    public void A_player_from_Act_1_arrives_on_G2_1s_main_ground()
    {
        var level = bundles.Generate("G2_1", 1);
        var objects = level.Objects.Select(o => new Poe2Areas.PlacedObject(o.Type, o.Model, o.Room, o.X, o.Y, o.Rotation, o.Height, Way: o.Way,
            Target: o.Target, OpenFlag: o.OpenFlag, Scripted: o.Scripted)).ToList();
        var exits = Poe2Areas.Exits(new Poe2Areas.Area("G2_1", 1, 16, ["G1_town"]), objects, []);
        bool Walkable(int x, int y) => x >= 0 && y >= 0 && x < level.Width && y < level.Height && level.Walk[y * level.Width + x] >= 1;

        var start = Poe2Areas.Arrival(Poe2Areas.ById("G1_town")!.Hash, exits, objects, Walkable,
            [.. level.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))])!.Value;

        var reached = new HashSet<Cell> { start };
        var next = new Queue<Cell>(reached);
        while (next.TryDequeue(out var c))
            foreach (var n in new Cell[] { (c.X + 1, c.Y), (c.X - 1, c.Y), (c.X, c.Y + 1), (c.X, c.Y - 1) })
                if (Walkable(n.X, n.Y) && reached.Add(n)) next.Enqueue(n);
        Assert.True(reached.Count > level.Walk.Count(w => w >= 1) / 2, $"{start}: {reached.Count} cells");
    }

    ServerLevelsPoe2 Levels(string stage) =>
        new(ServerLevelsPoe2.Mode.Prefer, Path.Combine(stage, "data/walkability"), bundles.Generate, line => output.WriteLine(line));

    static ushort Code(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);
    static int Distance(Cell a, Cell b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    [LocalWorldFact]
    public async Task Walk_from_camp_to_Clearfell_and_back_against_local_bundles()
    {
        using var manifest = OpenStage(out string stage);
        var quests = Poe2Quests.Load(Path.Combine(stage, Poe2Quests.DefaultPath));
        var types = Poe2ServerObjects.Load(Path.Combine(stage, Poe2ServerObjects.DefaultPath));
        var varieties = Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.DefaultPath));
        var stats = Poe2Monsters.LoadLevels(Path.Combine(stage, Poe2Monsters.DefaultLevelsPath));
        var packs = Poe2MonsterPacks.Load(Path.Combine(stage, Poe2MonsterPacks.DefaultPath));
        var itemTypes = Poe2Items.Load(Path.Combine(stage, Poe2Items.DefaultPath));
        var gems = Poe2Gems.Load(Path.Combine(stage, Poe2Gems.DefaultPath));
        if (manifest.RootElement.GetProperty("steps").EnumerateArray().Any(x => x.GetString() == "client_tables"))
        {
            var catalog = gems.ClientTables;
            Assert.Equal(catalog.Counts["Quest"], quests.Definitions.Count);
            Assert.Equal(catalog.Counts["QuestStates"], quests.Definitions.Values.Sum(q => q.States.Length));
            Assert.Equal(catalog.Counts["QuestFlags"], quests.FlagCount);
            Assert.Equal(catalog.Counts["SkillGems"], gems.Count);
            using var skills = catalog.Read("SkillGems");
            using var effects = catalog.Read("GemEffects");
            foreach (var gem in gems.Gems)
            {
                var skill = skills.RootElement[gem.SkillGemsRow];
                Assert.Equal(gem.Row, skill.GetProperty("BaseItemType").GetInt32());
                Assert.Equal(gem.GemEffectsRow, skill.GetProperty("GemEffects")[0].GetInt32());
                Assert.Equal(gem.Effect.Row, effects.RootElement[gem.GemEffectsRow].GetProperty("GrantedEffect").GetInt32());
                Assert.Equal(gem.Effect.ActiveSkill, catalog.ActiveSkillFor(gem.Effect.Id));
            }
            using var offers = catalog.Read("QuestRewardOffers");
            foreach (var offer in offers.RootElement.EnumerateArray())
            {
                var loaded = quests.Offer(offer.GetProperty("Id").GetString());
                Assert.NotNull(loaded);
                Assert.All(loaded.Rewards, r => Assert.True(itemTypes.ContainsKey(r.Item), r.Item));
            }
            Assert.Equal(0, quests.CurrentStage("TheMiller", new HashSet<string> { "MillerRewardTaken" })?.Order);
            Assert.Equal(5, quests.CurrentStage("TheMiller", new HashSet<string> { "MillerSeen" })?.Order);
            Assert.NotEmpty(Poe2QuestObjects.Load(Path.Combine(stage, Poe2QuestObjects.DefaultPath)));
        }
        if (manifest.RootElement.GetProperty("steps").EnumerateArray().Any(x => x.GetString() == "server_objects_later"))
        {
            var laterTypes = Poe2ServerObjects.WithLater(types,
                Poe2ServerObjects.LoadLater(Path.Combine(stage, Poe2ServerObjects.LaterPath)), false, []);
            Assert.True(laterTypes.Count > types.Count);
            Assert.NotEmpty(Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.LaterPath)));
            Assert.NotEmpty(Poe2MonsterPacks.Load(Path.Combine(stage, Poe2MonsterPacks.LaterPath)));
        }
        if (manifest.RootElement.GetProperty("steps").EnumerateArray().Any(x => x.GetString() == "monster_varieties_endgame"))
        {
            var mapTypes = Program.Poe2EndgameVarieties(varieties, Path.Combine(stage, Poe2Monsters.EndgamePath), on: true);
            var mapPacks = Program.Poe2EndgamePacks(packs, Path.Combine(stage, Poe2MonsterPacks.EndgamePath), on: true);
            Assert.True(mapTypes.Count > varieties.Count);
            Assert.Contains(mapPacks, area => !packs.ContainsKey(area.Key) && area.Key.StartsWith("Map", StringComparison.Ordinal)
                && area.Value.Any(pack => pack.Entries.Any(e => e.Weight > 0 && mapTypes.ContainsKey(e.Variety))));
        }
        var warrior = Poe2Classes.Of(CharacterClass.Warrior);
        var club = Poe2Items.StartingWeapon(itemTypes, warrior.Index)!;
        CheckMillerGem(warrior, club, itemTypes, gems, quests, types);
        Assert.Equal((byte)3, club.Stance);
        var clips = Poe2PlayerClips.Load(Path.Combine(stage, Poe2PlayerClips.DefaultPath));
        var equipped = new InstanceSessionPoe2(new(200, 200, 100, ClassRow: warrior.Index,
            Skills: Poe2StartingSkills.For(warrior, club), Visible: [Poe2Items.Visible(club)]),
            itemTypes: itemTypes, weapon: club) { PlayerClips = clips };
        var hands = Assert.Single(equipped.Handle(Convert.FromHexString("009A000000000000000000"), 0),
            m => Code(m) == InstanceSkillsPoe2.WeaponRecordsId);
        var record = new LoginReader(hands.AsSpan(13));
        Assert.Equal(1, record.U8());
        Assert.Equal(13, record.U8());
        Assert.Equal(InstanceSkillsPoe2.NoWeaponType, record.U8());
        Assert.Equal("OneHandSword", record.WStr());
        var slam = gems.Gems.Single(g => g.Effect.Id == "RollingSlamPlayer");
        double seconds = AttacksPoe2.AttackSeconds(club.Weapon!.AttackMs, slam.At(1)!.Combat);
        var (timing, gap) = clips.Contact(warrior.ObjectType, slam.Effect.Id, club.Stance, null, seconds);
        Assert.True(timing is not null, gap);
        Assert.True(timing.Contacts.Length >= 2);

        // Melee alternates between clips with different contacts. Check every variant
        // in the actual stance instead of assuming a common timestamp.
        using var clipFile = JsonDocument.Parse(File.ReadAllText(Path.Combine(stage, Poe2PlayerClips.DefaultPath)));
        var data = clipFile.RootElement;
        var act = data.GetProperty("classes").GetProperty(warrior.ObjectType).GetString()!;
        var stance = data.GetProperty("characters").GetProperty(act).GetProperty("OneHandSword");
        foreach (var effect in new[] { "MeleePlayer", "Melee1HMacePlayer" })
        {
            var key = clips.KeyOf(effect)!.Value.Key;
            var chain = data.GetProperty("chains")[stance.GetProperty(key).GetInt32()];
            Assert.NotEmpty(chain.EnumerateArray());
            foreach (var part in chain.EnumerateArray())
            {
                Assert.NotEmpty(part.EnumerateArray());
                foreach (var variant in part.EnumerateArray())
                    Assert.NotEmpty(data.GetProperty("clips").GetProperty(variant.GetProperty("clip").GetString()!).GetProperty("contact").EnumerateArray());
            }
        }
        Assert.True(quests.FlagCount > 0 && types.Count > 0 && varieties.Count > 0 && stats.Count >= 2);

        // Same generator as ServerLevelsPoe2.Shared with explicit absolute paths for the test host.
        var levels = Levels(stage);
        const uint seed = 1;
        var town = Poe2Areas.ById("G1_town")!;
        var clearfell = Poe2Areas.ById("G1_2")!;
        ushort? from = null;
        InstanceSessionPoe2? previous = null;
        var bank = Poe2Areas.ById("G1_1")!;
        var bankLayout = await levels.Load(bank.Id, seed);
        var (bankExits, bankObjects) = Program.Poe2Layout("local-test", bank.Hash, seed, bankLayout);
        IReadOnlyList<ServerObjectPoe2> guides = [];
        if (File.Exists(Path.Combine(stage, Poe2ServerObjects.LaterPath)))
        {
            var guide = Assert.Single(bankLayout.QuestTiles, o => o.Type == Poe2QuestObjects.WoundedMan);
            var catalog = Poe2ServerObjects.WithLater(types, Poe2ServerObjects.LoadLater(Path.Combine(stage, Poe2ServerObjects.LaterPath)), false, []);
            guides = Poe2ServerObjects.InArea([guide], catalog, []);
            var npc = Assert.Single(guides);
            Assert.Equal([0, 0, 0], npc.SharedStates);
            Assert.Equal([1, 1, 0], npc.ForFlags(new HashSet<string> { "SamuelZombieAttackSeen" }).SharedStates);
        }
        var bankGate = Assert.Single(bankExits, e => e.DestinationHash16 == town.Hash);
        var intro = Assert.Single(bankLayout.Points, p => p.Name == "default1" && p.Room.EndsWith("/entrance_intro.arm"));
        var start = Program.Poe2Spawn("local-test", 0x714affff, bank.Hash, bankExits, bankObjects, bankLayout.Walkable, bankLayout.Points);
        Assert.Equal((intro.X, intro.Y), start);
        Assert.True(bankLayout.Walkable!(start.X, start.Y));
        var boss = Assert.Single(bankLayout.Points, p => p.Name == "mapboss");
        var paths = new Routes(bankLayout, start, []);
        Assert.True(paths.CanReach((boss.X, boss.Y), 10));
        Assert.True(paths.CanReach((bankGate.GridX, bankGate.GridY), InstanceSessionPoe2.MaxExitTriggerShift));
        // Replay a ground click along the real opening route with the Gateway's collision grid.
        var here = paths.To((boss.X, boss.Y), 10)[15];
        var walker = new InstanceSessionPoe2(new(start.X, start.Y, 100), walkable: bankLayout.Walkable)
        {
            WalkArea = Poe2Pathfinder.Area.FromGrid(bankLayout.Cells!, bankLayout.Width, bankLayout.Height)
        };
        walker.Handle(Convert.FromHexString("009A000000000000000000"), 0);
        var move = Convert.FromHexString($"01A500200029090400FF00{here.X - start.X:X8}{here.Y - start.Y:X8}");
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEchoId, Code(Assert.Single(walker.Handle(move, 0))));
        walker.Handle(Convert.FromHexString("01AD002000290900"), .01);
        for (int frame = 1; frame <= 60; frame++) walker.Tick(frame / 30.0);
        Assert.Equal(here, walker.Walk.Cell(2));
        Assert.False(walker.Walk.Walking);

        var bosses = Poe2Bosses.Load(Path.Combine(stage, Poe2Bosses.DefaultPath));
        var miller = Assert.Single(bosses.InArea(bank.Id));
        // Campaign mode enables the boss serializer, including the Miller's Preload component.
        var previousExtras = MonsterObjectPoe2.AllowNoDataExtras;
        IReadOnlyList<Poe2Monster> encounter;
        try
        {
            MonsterObjectPoe2.AllowNoDataExtras = true;
            encounter = Poe2Monsters.InArea([new(miller.Id, null, null, boss.X, boss.Y, boss.Angle)],
                varieties, bank.Level, stats, []);
            Assert.Equal(Act1BossScripts.Miller, Assert.Single(encounter).VarietyId);
            var opening = new InstanceSessionPoe2(new(start.X, start.Y, 100), quests: quests, area: bank, monsters: encounter, serverObjects: guides)
                { BossTable = bosses, RequireMiller = true };
            var initial = opening.Handle(Convert.FromHexString("009A000000000000000000"), 0);
            // "Find Clearfell" waits for the wounded man's words where he is served.
            Assert.Equal(guides.Count > 0 ? null : 6, opening.QuestStage("TheMiller")?.Order);
            Assert.Equal(guides.Count == 0, opening.QuestFlags.Contains("SamuelDyingWords"));
            // Bytes 6 to 12 are the header: this one goes to the end of the frame that makes the player (OBJECTS_AT_END).
            var flags = InstanceQuestsPoe2.PlayerQuestFlags(opening.PlayerId, quests.FlagRows(opening.QuestFlags));
            Assert.Contains(initial, m => m.Length == flags.Length && m.AsSpan(0, 6).SequenceEqual(flags.AsSpan(0, 6)) && m.AsSpan(13).SequenceEqual(flags.AsSpan(13)));
            Assert.True(opening.BossPhase(0) >= 0);
            Assert.Contains("Visited-G1_1", opening.QuestFlags);
            Assert.DoesNotContain("MillerDefeated", opening.QuestFlags);
            if (guides.Count > 0)
            {
                var man = guides[0];
                uint id = opening.ServerObjectId(0);
                Assert.True(paths.CanReach((man.GridX, man.GridY), InstanceSessionPoe2.TalkReach));
                opening.Handle(Convert.FromHexString($"01A5002000C2660400FF08{id:X8}{man.GridX:X8}{man.GridY:X8}"), 0);
                Assert.Contains(opening.Tick(60), m => m.SequenceEqual(InstanceNpcsPoe2.Talk(id, 0)));      // his unheard talk at the click
                opening.Handle(Convert.FromHexString("00A400"), 60.2);
                Assert.Contains("SamuelZombieAttackSeen", opening.QuestFlags);
                opening.Tick(60.2 + Poe2WoundedMan.DyingWordsSeconds);
                Assert.Equal(6, opening.QuestStage("TheMiller")?.Order);
            }
        }
        finally { MonsterObjectPoe2.AllowNoDataExtras = previousExtras; }

        byte[]? townGrid = null;
        uint ticket = 0x714b0000;
        foreach (var area in new[] { town, clearfell, town })
        {
            var layout = await levels.Load(area.Id, seed);
            Assert.Equal("generated", layout.Source);
            Assert.NotNull(layout.Cells);
            Assert.Equal(layout.Width * layout.Height, layout.Cells.Length);
            var walkable = layout.Walkable!;
            var (exits, objects) = Program.Poe2Layout("local-test", area.Hash, seed, layout);
            var destination = area.Town ? clearfell : town;
            var gate = exits.First(e => e.DestinationHash16 == destination.Hash);      // the one that is arrived at
            if (area.Town) Assert.Equal(3, exits.Count(e => e.DestinationHash16 == destination.Hash));
            if (area.Town) Assert.Equal(3, exits.Count);      // no way back to the Riverbank (Poe2Areas.NoWayBackToRiverbank)
            else foreach (var id in new[] { "G1_3", "G1_4" })
                Assert.Contains(exits, e => e.DestinationHash16 == Poe2Areas.ById(id)!.Hash);

            ticket++;
            if (from.HasValue) Assert.True(Poe2Areas.CameFrom.TryAdd(ticket, new(from.Value)));
            Cell spawn = Program.Poe2Spawn("local-test", ticket, area.Hash, exits, objects, walkable);
            Assert.False(Poe2Areas.CameFrom.ContainsKey(ticket));
            if (from.HasValue)
                Assert.Equal(spawn, Poe2Areas.Arrival(from.Value, exits, objects, walkable)!.Value);
            else Assert.Equal(InstanceSessionPoe2.G1TownSpawn, spawn);
            Assert.True(walkable(spawn.X, spawn.Y), $"{area.Id} spawn {spawn} is blocked");

            var notes = new List<string>();
            var npcs = Poe2ServerObjects.InArea(Poe2Areas.WithTileNpcs(objects, layout.TileNpcs), types, notes, area.Level, stats);
            if (area.Town && townGrid is null)
            {
                Assert.True(Poe2Areas.CameFrom.TryAdd(++ticket, new(bank.Hash)));
                var landed = Program.Poe2Spawn("post-miller", ticket, area.Hash, exits, objects, walkable, layout.Points);
                var marker = Assert.Single(layout.Points, p => p.Name == "entrance1");
                Assert.Equal((marker.X, marker.Y), landed);
                Assert.True(walkable(landed.X, landed.Y));
                var blacksmith = Assert.Single(npcs, o => o.TypePath.EndsWith("/RenlyIntro"));
                var toForge = new Routes(layout, landed, npcs)
                    .To((blacksmith.GridX, blacksmith.GridY), InstanceSessionPoe2.TalkReach);
                var arrival = new InstanceSessionPoe2(new(landed.X, landed.Y, 100), area: town, walkable: walkable,
                    exits: exits, questFlags: ["MillerDefeated"], serverObjects: npcs);
                arrival.Handle(Convert.FromHexString("009A000000000000000000"), 0);
                arrival.Tick(0);
                double time = 0;
                Walk(arrival, toForge, ref time);
                Assert.Null(arrival.LeavingTo);
                EndsAt(toForge[^1], arrival, time);
                // The stash and the blacksmith clicked from there: over open ground, up to where each is used.
                foreach (var (used, opens) in new[] { (Assert.Single(npcs, o => o.IsStash), "0098"), (blacksmith, "00A3") })
                {
                    var clicker = new InstanceSessionPoe2(new(landed.X, landed.Y, 100), area: town, walkable: walkable,
                        exits: exits, questFlags: ["MillerDefeated"], serverObjects: npcs)
                        { WalkArea = Poe2Pathfinder.Area.FromGrid(layout.Cells, layout.Width, layout.Height) };
                    clicker.Handle(Convert.FromHexString("009A000000000000000000"), 0);
                    uint id = clicker.ServerObjectId(npcs.ToList().IndexOf(used));
                    clicker.Handle(Convert.FromHexString($"01A5002000C2660400FF08{id:X8}{used.GridX:X8}{used.GridY:X8}"), 0);
                    bool open = false;
                    for (double t = 0; t < 30 && !open; t += 1 / 30.0)
                    {
                        open = clicker.Tick(t).Any(m => Convert.ToHexString(m, 0, 2) == opens);
                        var at = clicker.Walk.Cell(t);
                        Assert.True(walkable(at.X, at.Y), $"the walk to {used.TypePath} crosses closed ground at {at}");
                    }
                    Assert.True(open, $"{used.TypePath} clicked from {landed} was not used");
                }
                Assert.True(Poe2Areas.CameFrom.TryAdd(++ticket, new(bank.Hash)));
                var fallback = Program.Poe2Spawn("no-markers", ticket, area.Hash, exits, objects, walkable);
                Assert.True(walkable(fallback.X, fallback.Y));
            }
            // A click on each exit's label, from up to 80 cells down the way to it, takes that exit.
            foreach (var (label, i) in exits.Select((e, i) => (e, i)))
            {
                var trigger = InstanceSessionPoe2.ExitTrigger(label.GridX, label.GridY, walkable);
                var way = new Routes(layout, spawn, npcs).To(trigger, 0);
                var stand = way.Count > 80 ? way[^80] : way.Count > 0 ? way[0] : spawn;
                var clicker = new InstanceSessionPoe2(new(stand.X, stand.Y, 100), area: area, walkable: walkable, exits: exits,
                    questFlags: ["MillerDefeated"], serverObjects: npcs) { WalkArea = Poe2Pathfinder.Area.FromGrid(layout.Cells, layout.Width, layout.Height) };
                clicker.Handle(Convert.FromHexString("009A000000000000000000"), 0);
                clicker.Handle(Convert.FromHexString($"01A5002000C2660408FF08{clicker.ExitId(i):X8}{label.GridX:X8}{label.GridY:X8}"), 0);
                for (double t = 0; t < 30 && clicker.LeavingTo is null; t += 1 / 30.0)
                {
                    clicker.Tick(t);
                    var at = clicker.Walk.Cell(t);
                    Assert.True(walkable(at.X, at.Y), $"{area.Id}: the walk to {label.DestinationHash16:x4} crosses closed ground at {at}");
                }
                Assert.True(label.DestinationHash16 == clicker.LeavingTo, $"{area.Id}: the click on the exit at ({label.GridX}, {label.GridY}) from {stand} did not take it");
            }
            var rng = new Random(100);
            IReadOnlyList<Poe2Monster> monsters = [];
            if (!area.Town)
            {
                var members = Poe2MonsterPacks.Place(packs[area.Id], walkable, layout.Width, layout.Height,
                    layout.Cells.Count(c => c >= 1), [spawn, .. exits.Select(e => (e.GridX, e.GridY))], rng);
                Assert.NotEmpty(members);
                Assert.All(members, o => Assert.True(walkable(o.X, o.Y)));
                monsters = Poe2Monsters.InArea([.. objects, .. members], varieties, area.Level, stats, notes);
                Assert.Contains(monsters, m => m.Attack is not null && m.LevelStats?.Level == 2 && m.Object.Life > 0);
                output.WriteLine($"{members.Count} pack members, {monsters.Count} serialized monsters, " +
                    $"{monsters.Select(m => m.VarietyId).Distinct().Count()} varieties");
            }
            foreach (string note in notes.Select(n => n.Split(" at (")[0]).Distinct().Take(8))
                output.WriteLine($"Skipped object type {note}");
            // More life than the level gives: the nearest monster may be one of a pack of Rotten Wolves, and it fights with its fists.
            var session = new InstanceSessionPoe2(new(spawn.X, spawn.Y, 1000, Name: "Local", ClassRow: warrior.Index,
                Skills: Poe2StartingSkills.For(warrior), Experience: previous?.Experience ?? 0), walkable: walkable, itemTypes: itemTypes,
                exits: exits, monsters: monsters, serverObjects: npcs, random: new Random(1), quests: quests, area: area,   // the kill leaves something
                items: previous?.SavedItems, gold: previous?.Gold ?? 0,
                questFlags: previous?.QuestFlags, waypoints: previous?.Waypoints);
            // A simulated, already-decoded area-ready message. No client, network or hash comparison.
            var enter = session.Handle(Convert.FromHexString("009A000000000000000000"), 0);
            Assert.True(session.InWorld);
            var created = enter.Where(m => Code(m) == InstanceProtocolPoe2.CreateObjectId)
                .Select(m => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2))).ToHashSet();
            Assert.Contains(session.PlayerId, created);
            for (int i = 0; i < exits.Count; i++) Assert.Contains(session.ExitId(i), created);
            var visible = Enumerable.Range(0, npcs.Count).Where(i => created.Contains(session.ServerObjectId(i))).ToList();
            output.WriteLine($"{area.Id} spawn {spawn}, {visible.Count} visible server objects, " +
                $"exits {string.Join(", ", exits.Select(e => Poe2Areas.ByHash(e.DestinationHash16)?.Id))}");
            if (area.Town)
            {
                Assert.Contains(visible, i => npcs[i].IsStash);
                Assert.Contains(visible, i => npcs[i].IsWaypoint);
                Assert.Contains(area.Id, session.Waypoints);
                if (townGrid is not null) Assert.Same(townGrid, layout.Cells);
                townGrid = layout.Cells;
            }
            else
            {
                Assert.Contains(enter, m => Code(m) == InstanceProtocolPoe2.MonsterTypesId);
                // Those within her sight, and no other (InstanceSessionPoe2.Sight.cs).
                for (int i = 0; i < monsters.Count; i++) Assert.Equal(!session.OutOfSight(i), created.Contains(session.MonsterId(i)));
                Assert.Contains(Enumerable.Range(0, monsters.Count), session.ClientHas);
            }
            double now = 0;
            session.Tick(now);
            Assert.Null(session.LeavingTo);
            output.WriteLine($"Return gate at {gate.GridX}, {gate.GridY} walkable={walkable(gate.GridX, gate.GridY)}");
            var routes = new Routes(layout, spawn, npcs);
            if (area.Town && from.HasValue)
            {
                // Re-enter the original generated town and walk back to its centre.
                Walk(session, routes.To(InstanceSessionPoe2.G1TownSpawn, 0), ref now);
                Assert.Null(session.LeavingTo);
                EndsAt(InstanceSessionPoe2.G1TownSpawn, session, now);
                Assert.True(session.Experience > 0);
                Assert.Equal(previous!.Gold, session.Gold);
                Assert.Equal(previous.SavedItems.ToArray(), session.SavedItems.ToArray());
                output.WriteLine("Return to camp and walk to the original spawn succeeded.");
                return;
            }
            List<Cell> excursion;
            if (area.Town)
            {
                // The town holds every variant of a person: the Renly of the forge cannot be clicked before he has been met.
                var candidates = visible.Where(i => npcs[i].IsNpc && npcs[i].Talks.Count > 0 && Poe2NpcTargets.Clickable(npcs[i]) != false &&
                    npcs[i].TypePath.StartsWith("Metadata/NPC/Four_Act1/") &&
                    routes.CanReach((npcs[i].GridX, npcs[i].GridY), InstanceSessionPoe2.TalkReach)).ToList();
                Assert.NotEmpty(candidates);
                int index = candidates.OrderByDescending(i => npcs[i].Talks.Count).First();
                var npc = npcs[index];
                uint id = session.ServerObjectId(index);
                excursion = routes.To((npc.GridX, npc.GridY), InstanceSessionPoe2.TalkReach);
                Walk(session, excursion, ref now);
                var click = Convert.FromHexString($"01A5002000C2660400FF08{id:X8}{npc.GridX:X8}{npc.GridY:X8}");
                session.Handle(click, now);
                var opened = session.Tick(now += 0.2);
                Assert.Equal(id, session.TalkingTo);
                // The unheard talks start one after the other, at the click and at each Continue; after the last come the options.
                for (int k = 0; k < npc.Talks.Count && !opened.Any(m => m.SequenceEqual(InstanceNpcsPoe2.Talk(id))); k++)
                    opened = session.Handle(Convert.FromHexString("00A400"), now += 0.1);
                Assert.Contains(opened, m => m.SequenceEqual(InstanceNpcsPoe2.Talk(id)));
                session.Handle(Convert.FromHexString("00A400"), now += 0.1);
                Assert.Equal(0u, session.TalkingTo);
                output.WriteLine($"Opened and closed dialogue with {npc.TypePath} ({npc.Talks.Count} options).");
            }
            else
            {
                var targets = monsters.Where(m => m.Attack is not null)
                    .Select(m => (X: m.Object.GridX, Y: m.Object.GridY))
                    .Where(p => Distance(spawn, p) >= 40 * 40 && routes.CanReach(p, 0)).OrderBy(p => Distance(spawn, p)).ToList();
                Assert.NotEmpty(targets);
                excursion = routes.To(targets[0], 0);
                Walk(session, excursion, ref now);
                EndsAt(targets[0], session, now);
                output.WriteLine($"Reached a monster spawn at {targets[0]} via {excursion.Count - 1} walkable steps.");
                var victim = Enumerable.Range(0, monsters.Count).Where(i => monsters[i].Attack is not null && session.MonsterLife(i) > 0)
                    .MinBy(i => Distance(targets[0], session.MonsterCell(i, now)));
                int hp = session.MonsterLife(victim), swings = Fight(session, victim, ref now);
                output.WriteLine($"Fight against {monsters[victim].VarietyId} ({swings} swings): monster HP {hp} to {session.MonsterLife(victim)}, player HP {session.PlayerLife}, experience {session.Experience}, ground items {session.GroundItems.Count}");
                Assert.Equal(0, session.MonsterLife(victim));
                Assert.True(session.PlayerLife > 0 && session.Experience > 0);
                // The one drop, if there was one (Poe2Items.DropChance): gold went to the player beside it by itself, anything else lies
                // there until its click.
                if (session.Gold > 0)
                {
                    Assert.Empty(session.GroundItems);
                    Assert.Empty(session.MainInventory);
                    output.WriteLine($"Took {session.Gold} gold by standing near it.");
                }
                else if (session.GroundItems.Count == 0) output.WriteLine("The kill dropped nothing.");
                else
                {
                    var (id, loot) = Assert.Single(session.GroundItems);
                    var dropped = itemTypes.Values.First(x => x.Hash == loot.Item.TypeHash);
                    Assert.Empty(session.MainInventory);
                    session.Handle(Convert.FromHexString($"01A5002000C2660400FF08{id:X8}{loot.GridX:X8}{loot.GridY:X8}"), now);
                    for (int step = 0; step < 40 && session.GroundItems.Count > 0; ++step) session.Tick(now += 0.033);
                    Assert.Empty(session.GroundItems);
                    Assert.NotEqual(Poe2Items.GoldCoin, dropped.Id);
                    Assert.Equal(dropped.Hash, Assert.Single(session.MainInventory).Item.TypeHash);
                    output.WriteLine($"Manually picked up {loot.Item.StackSize}x {dropped.Id}. Position after combat and pickup {session.Walk.Cell(now)}.");
                }
            }
            // Attacking and interacting can move the character away from the first encounter cell, and a stop walks one frame on
            // (DirectionWalk.StopOnTheBeat): back from where she stands.
            excursion = routes.To(session.Walk.Cell(now), 0);
            Assert.Null(session.LeavingTo);
            excursion.Reverse();
            Walk(session, excursion, ref now);
            Walk(session, new Routes(layout, spawn, npcs).To((gate.GridX, gate.GridY), InstanceSessionPoe2.MaxExitTriggerShift), ref now);
            ClickExit(session, exits, gate, ref now);
            Assert.Equal(destination.Hash, session.LeavingTo);
            Assert.Equal(gate, session.LeavingBy);
            session.Handle(Convert.FromHexString("0355"), now += 0.1);
            Assert.True(session.LeaveAcknowledged);
            output.WriteLine($"Walked through {area.Id} -> {destination.Id} and acknowledged the area change.");
            from = area.Hash;
            previous = session;
        }
        Assert.Fail("Did not re-enter camp.");
    }

    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Ogham_Manors_bosses_stand_in_their_own_rooms(uint seed)
    {
        using var manifest = OpenStage(out var stage);
        var manor = Poe2Areas.ById("G1_15")!;
        var layout = await Levels(stage).Load(manor.Id, seed);
        var (_, objects) = Program.Poe2Layout("local-test", manor.Hash, seed, layout);

        Assert.DoesNotContain(layout.Points, p => p.Name == "mapboss");

        var placed = Poe2Bosses.Load(Path.Combine(stage, Poe2Bosses.DefaultPath)).Place(manor.Id, objects,
            objects.Where(o => o.Type.EndsWith("BossRoomMinimapIcon")).Select(o => (o.X, o.Y, o.Rotation)), new HashSet<string>(), output.WriteLine);

        Assert.Equal([Act1BossScripts.Geonor, Act1BossScripts.Candlemass], placed.Skip(objects.Count).Select(o => o.Type));
        foreach (var (boss, folder) in new[] { (Act1BossScripts.Geonor, "Baron"), (Act1BossScripts.Candlemass, "Gargoyle") })
        {
            var icon = Assert.Single(objects, o => o.Type.StartsWith($"Metadata/Monsters/{folder}/") && o.Type.EndsWith("BossRoomMinimapIcon"));
            var stands = Assert.Single(placed, o => o.Type == boss);
            Assert.Equal((icon.X, icon.Y), (stands.X, stands.Y));
        }
    }

    // The camp has seed 1 and the wilds take any (InstanceRegistry). Another seed's wilds are generated at the far
    // end of the trip, so the way back shows whether each area is still the one its own seed made.
    [LocalWorldTheory]
    [InlineData(1u, 2u)]
    [InlineData(2u, 1234567890u)]
    [InlineData(1234567890u, 1u)]
    public async Task Walk_from_camp_through_Clearfell_to_the_Tree_of_Souls_and_back(uint seed, uint other)
    {
        using var manifest = OpenStage(out string stage);
        var trip = new Trip(stage);
        var levels = Levels(stage);
        Poe2Areas.Area town = Poe2Areas.ById("G1_town")!, clearfell = Poe2Areas.ById("G1_2")!, grelwood = Poe2Areas.ById("G1_4")!;
        Poe2Areas.Area[] route = [town, clearfell, grelwood, clearfell, town];
        var seen = new Dictionary<string, ServerLevelsPoe2.AreaData>();
        for (int leg = 0; leg < route.Length; leg++)
        {
            var area = route[leg];
            uint own = area.Town ? 1 : seed;
            try
            {
                var layout = await levels.Load(area.Id, own);
                Assert.True(layout.Source == "generated", "The level was not generated.");
                if (seen.TryGetValue(area.Id, out var first))
                {
                    AssertSameLayout(first, layout);
                    // As after the level left the cache: generated again with the other seed's files already read.
                    AssertSameLayout(first, await Levels(stage).Load(area.Id, own));
                }
                else seen[area.Id] = layout;
                output.WriteLine(trip.Visit(area, own, layout, leg + 1 < route.Length ? route[leg + 1] : null));
                if (area != grelwood) continue;
                foreach (var wild in new[] { clearfell, grelwood })
                {
                    var theirs = await levels.Load(wild.Id, other);
                    Assert.Equal("generated", theirs.Source);
                    Assert.False(seen[wild.Id].Cells.AsSpan().SequenceEqual(theirs.Cells), $"{wild.Id} is the same for seeds {seed} and {other}.");
                }
            }
            catch (Exception e) { throw new Xunit.Sdk.XunitException($"{area.Id} seed {own}, stop {leg + 1} of {route.Length}: {e.Message}", e); }
        }
    }

    static void AssertSameLayout(ServerLevelsPoe2.AreaData first, ServerLevelsPoe2.AreaData again)
    {
        Assert.Equal((first.Width, first.Height), (again.Width, again.Height));
        Assert.True(first.Cells.AsSpan().SequenceEqual(again.Cells), "The walkable cells changed between visits.");
        Assert.Equal(first.Objects, again.Objects);
        Assert.Equal(first.Points, again.Points);
        Assert.Equal(first.Entrances, again.Entrances);
    }

    // One character's way through the areas, kept from one session to the next as the Gateway keeps it.
    sealed class Trip(string stage)
    {
        static readonly byte[] Ready = Convert.FromHexString("009A000000000000000000");

        // The people the character can meet on this trip, and each area's exits to other areas.
        static readonly Dictionary<string, string[]> People = new()
        {
            ["G1_town"] = ["Metadata/NPC/Four_Act1/Renly", "Metadata/NPC/Four_Act1/Una"], ["G1_2"] = [],
            ["G1_4"] = ["Metadata/NPC/Four_Act1/HoodedMentorOldForestInTree", "Metadata/NPC/Four_Act1/UnaTreeSummonKneeling", Poe2QuestObjects.UnaTree],
        };
        static readonly Dictionary<string, string[]> Ways = new()
        {
            ["G1_town"] = ["G1_2", "G1_2", "G1_2"], ["G1_2"] = ["G1_3", "G1_4", "G1_town"], ["G1_4"] = ["G1_2", "G1_5", "G1_6"],
        };

        readonly Poe2Quests quests = Poe2Quests.Load(Path.Combine(stage, Poe2Quests.DefaultPath));
        readonly IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types = Poe2ServerObjects.Load(Path.Combine(stage, Poe2ServerObjects.DefaultPath))
            // The Tree of Souls' "Summon Una" point and the Una it brings.
            .Concat(Poe2QuestObjects.Load(Path.Combine(stage, Poe2QuestObjects.DefaultPath)).Where(t => t.Key is Poe2QuestObjects.SummonAllyTree or Poe2QuestObjects.UnaTree))
            .ToDictionary(StringComparer.OrdinalIgnoreCase);
        readonly IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties = Poe2Monsters.Load(Path.Combine(stage, Poe2Monsters.DefaultPath));
        readonly IReadOnlyList<Poe2Monsters.LevelStats> stats = Poe2Monsters.LoadLevels(Path.Combine(stage, Poe2Monsters.DefaultLevelsPath));
        readonly IReadOnlyDictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>> packs = Poe2MonsterPacks.Load(Path.Combine(stage, Poe2MonsterPacks.DefaultPath));
        readonly IReadOnlyDictionary<string, Poe2Items.ItemType> items = Poe2Items.Load(Path.Combine(stage, Poe2Items.DefaultPath));
        static readonly Poe2Classes.Row Warrior = Poe2Classes.Of(CharacterClass.Warrior);
        Poe2Items.ItemType Club => Poe2Items.StartingWeapon(items, Warrior.Index)!;
        InstanceSessionPoe2? previous;
        Poe2Areas.Area? from;
        uint ticket = 0x71500000;

        public string Visit(Poe2Areas.Area area, uint seed, ServerLevelsPoe2.AreaData layout, Poe2Areas.Area? next)
        {
            var walkable = layout.Walkable!;
            var (exits, objects) = Program.Poe2Layout("local-test", area.Hash, seed, layout);
            Assert.Equal(Ways[area.Id], exits.Where(e => e.InAreaTarget is null).Select(e => Poe2Areas.ByHash(e.DestinationHash16)!.Id).Order(StringComparer.Ordinal));

            // The level graph numbers the wilds' exit rooms by the area's connections. That checks the hand-written rules.
            if (!area.Town)
                foreach (var exit in exits.Where(e => e.InAreaTarget is null))
                {
                    string room = objects.First(o => (o.X, o.Y) == (exit.GridX, exit.GridY) && o.Model == exit.Model).Room!;
                    Assert.True(layout.Entrances.TryGetValue(room, out int number), $"The level graph has no entrance number for {room}.");
                    Assert.Equal(area.Connections[number - 1], Poe2Areas.ByHash(exit.DestinationHash16)!.Id);
                }

            // In by the exit that leads back to where the character came from.
            ticket++;
            if (from is not null) Assert.True(Poe2Areas.CameFrom.TryAdd(ticket, new(from.Hash)));
            Cell spawn = Program.Poe2Spawn("local-test", ticket, area.Hash, exits, objects, walkable, layout.Points);
            Assert.True(walkable(spawn.X, spawn.Y), $"The arrival {spawn} is blocked.");
            if (from is not null) Assert.Equal(from.Hash, exits.MinBy(e => Distance(spawn, (e.GridX, e.GridY)))!.DestinationHash16);

            var placed = Poe2Areas.WithTileNpcs(objects, layout.TileNpcs);
            var npcs = Poe2ServerObjects.InArea([.. placed, .. Poe2QuestObjects.SummonedAllies(placed).Where(o => types.ContainsKey(o.Type))], types, [], area.Level, stats);
            var open = new Routes(layout, spawn, npcs);
            foreach (var exit in exits.Where(e => e.InAreaTarget is null))
                Assert.True(open.CanReach((exit.GridX, exit.GridY), InstanceSessionPoe2.MaxExitTriggerShift),
                    $"No way from {spawn} to {Poe2Areas.ByHash(exit.DestinationHash16)!.Id} at ({exit.GridX}, {exit.GridY}).");
            foreach (var person in People[area.Id]) Assert.Contains(npcs, o => o.TypePath == person);
            // The notices too: the camp's ClearfellPosting1 and the Grelwood's OldForestGlyph1 hang 9 cells from walkable ground.
            var meet = npcs.Where(o => o.IsWaypoint || o.IsNpc).ToList();
            Assert.Contains(meet, o => o.IsWaypoint);
            foreach (var o in meet)
                Assert.True(open.CanReach((o.GridX, o.GridY), o.IsNpc ? 15 : InstanceSessionPoe2.TalkReach), $"No way from {spawn} to {o.TypePath} at ({o.GridX}, {o.GridY}).");

            var gate = next is null ? null : exits.First(e => e.DestinationHash16 == next.Hash);
            var routes = new Routes(layout, spawn, npcs);
            // One monster near the first way through Clearfell. A whole area of them would end the walk.
            var monsters = area.Id == "G1_2" && previous!.Experience == 0 ? NearestMonster(area, layout, exits, spawn, routes) : [];
            var session = new InstanceSessionPoe2(new(spawn.X, spawn.Y, 100, Name: "Local", ClassRow: Warrior.Index,
                Skills: Poe2StartingSkills.For(Warrior), Experience: previous?.Experience ?? 0), walkable: walkable, itemTypes: items,
                exits: exits, monsters: monsters, serverObjects: npcs, random: new Random(100), quests: quests, area: area,
                items: previous?.SavedItems ?? StartingItems(), gold: previous?.Gold ?? 25,
                questFlags: previous?.QuestFlags ?? new HashSet<string> { "MillerDefeated", "MillerRewardTaken", "TreeOfSoulsQuestReceived" }, waypoints: previous?.Waypoints);
            session.Handle(Ready, 0);
            Assert.True(session.InWorld);
            if (previous is not null)
            {
                Assert.Equal((previous.Experience, previous.Gold), (session.Experience, session.Gold));
                Assert.Equal(Json(previous.SavedItems), Json(session.SavedItems));
                Assert.Subset(session.QuestFlags.ToHashSet(), previous.QuestFlags.ToHashSet());
            }
            // The items the character set out with, as they were: a comparison with the last session alone would miss a save that is always wrong.
            Assert.Equal([(items[Poe2Crafting.ArmourersScrap].Hash, 7, 0, 0), (Club.Hash, 1, 10, 1)],
                session.SavedItems.Select(i => (i.TypeHash, i.Stack, (int)(i.Craft?.Quality ?? 0), i.Craft?.Sockets?.Count ?? 0)));
            Assert.True(session.Gold >= 25u);   // the fight in Clearfell may have added some

            double now = 0;
            session.Tick(now);
            var here = spawn;
            if (monsters.Count > 0)
            {
                here = (monsters[0].Object.GridX, monsters[0].Object.GridY);
                Walk(session, routes.To(here, 0), ref now);
                Fight(session, 0, ref now);
                Assert.True(session.MonsterLife(0) <= 0 && session.PlayerLife > 0 && session.Experience > 0, "The fight in Clearfell gave no experience.");
                here = session.Walk.Cell(now);
            }
            if (area.Id == "G1_4") here = AskUna(session, npcs, routes, ref now);
            Assert.Null(session.LeavingTo);
            if (gate is not null)
            {
                var way = new Routes(layout, here, npcs).To((gate.GridX, gate.GridY), InstanceSessionPoe2.MaxExitTriggerShift);
                Walk(session, way, ref now);
                ClickExit(session, exits, gate, ref now);
                Assert.Equal(next!.Hash, session.LeavingTo);
                Assert.Equal(gate, session.LeavingBy);
                session.Handle(Convert.FromHexString("0355"), now + 0.1);
                Assert.True(session.LeaveAcknowledged);
            }
            else
            {
                Assert.True(session.Experience > 0);
                Assert.Contains("UnaTreeQuestGiveSeen", session.QuestFlags);
            }
            (previous, from) = (session, area);
            return $"{area.Id} seed {seed}: in at {spawn}, {meet.Count} NPCs and waypoints and {Ways[area.Id].Length} exits reachable, " +
                $"out at {session.Walk.Cell(now)} to {next?.Id ?? "nowhere"}, {session.Experience} XP, {session.Gold} gold";
        }

        // The objective of "Secrets in the Dark" here: Una, summoned at the Tree of Souls, sends the character to the Red Vale.
        Cell AskUna(InstanceSessionPoe2 session, IReadOnlyList<ServerObjectPoe2> npcs, Routes routes, ref double now)
        {
            Assert.Equal("Search the Grelwood", session.QuestStage("TreeOfSouls")?.Message);
            int point = npcs.ToList().FindIndex(o => o.TypePath == Poe2QuestObjects.SummonAllyTree);
            Assert.True(point >= 0, "There is no point to summon Una at the Tree of Souls.");
            int index = Poe2QuestObjects.AllyOf(npcs, point);
            var una = npcs[index];
            var path = routes.To((una.GridX, una.GridY), InstanceSessionPoe2.TalkReach);
            Walk(session, path, ref now);
            uint id = session.ServerObjectId(index);
            void Click(uint target, double at) =>
                session.Handle(Convert.FromHexString($"01A5002000C2660400FF08{target:X8}{una.GridX:X8}{una.GridY:X8}"), at);
            Click(session.ServerObjectId(point), now);
            for (int tick = 0; tick < 200 && session.ServerObject(index).State("spawned") != 1; tick++) session.Tick(now += 0.033);
            Assert.Equal(1, session.ServerObject(index).State("spawned"));   // out of her portal
            Click(id, now);
            Assert.Contains(session.Tick(now += 0.2), m => m.SequenceEqual(InstanceNpcsPoe2.Talk(id, 0)));      // her unheard Introduction
            // Continue: "Secrets in the Dark" follows by itself (recorded on the official server, 28 Dec, 1.0.1).
            Assert.Contains(session.Handle(Convert.FromHexString("00A400"), now += 0.1), m => m.SequenceEqual(InstanceNpcsPoe2.Talk(id, 1)));
            session.Handle(Convert.FromHexString("00A400"), now += 0.1);
            Assert.Contains("UnaTreeQuestGiveSeen", session.QuestFlags);
            Assert.Equal("Find the Red Vale", session.QuestStage("TreeOfSouls")?.Message);
            return session.Walk.Cell(now);
        }

        IReadOnlyList<Poe2Monster> NearestMonster(Poe2Areas.Area area, ServerLevelsPoe2.AreaData layout, IReadOnlyList<AreaTransitionObjectPoe2> exits,
            Cell spawn, Routes routes)
        {
            var members = Poe2MonsterPacks.Place(packs[area.Id], layout.Walkable!, layout.Width, layout.Height,
                layout.Cells!.Count(c => c >= 1), [spawn, .. exits.Select(e => (e.GridX, e.GridY))], new Random(100));
            return [Poe2Monsters.InArea(members, varieties, area.Level, stats, []).Where(m => m.Attack is not null)
                .Where(m => Distance(spawn, (m.Object.GridX, m.Object.GridY)) >= 40 * 40 && routes.CanReach((m.Object.GridX, m.Object.GridY), 0))
                .MinBy(m => Distance(spawn, (m.Object.GridX, m.Object.GridY)))!];
        }

        // Two items to carry along: a stack and a piece of gear with quality and a socket.
        IReadOnlyList<SavedItem> StartingItems()
        {
            uint main = InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.MainInventoryRow);
            return [new(main, 0, 0, items[Poe2Crafting.ArmourersScrap].Hash, 7),
                new(main, 5, 1, Club.Hash, 1, ItemLevel: 3, Craft: new SavedCraft(Quality: 10, Sockets: [0]))];
        }

        static string Json(IReadOnlyList<SavedItem> saved) => JsonSerializer.Serialize(saved);
    }

    // Punches a monster until one of the two is down, and returns the punches.
    static int Fight(InstanceSessionPoe2 session, int victim, ref double now)
    {
        int swings = 0;
        while (session.MonsterLife(victim) > 0 && session.PlayerLife > 0 && swings < 24)
        {
            var pos = session.MonsterCell(victim, now);
            session.Handle(Convert.FromHexString($"01A500{Poe2StartingSkills.PunchId:X8}0400FF08{session.MonsterId(victim):X8}{pos.X:X8}{pos.Y:X8}"), now);
            session.Handle(Convert.FromHexString("01AC00"), now);
            for (int tick = 0; tick < 31; tick++) session.Tick(now += 0.033);
            swings++;
        }
        return swings;
    }

    static void ClickExit(InstanceSessionPoe2 session, IReadOnlyList<AreaTransitionObjectPoe2> exits, AreaTransitionObjectPoe2 exit, ref double now)
    {
        int i = Enumerable.Range(0, exits.Count).Single(k => ReferenceEquals(exits[k], exit) || exits[k] == exit);
        session.Handle(Convert.FromHexString($"01A5002000C2660408FF08{session.ExitId(i):X8}{exit.GridX:X8}{exit.GridY:X8}"), now);
        for (int step = 0; step < 300 && session.LeavingTo is null; step++) session.Tick(now += 1 / 30.0);
    }

    static void EndsAt(Cell end, InstanceSessionPoe2 session, double now)
    {
        var (x, y) = session.Walk.Cell(now);
        Assert.True(Math.Max(Math.Abs(x - end.X), Math.Abs(y - end.Y)) <= 2, $"she stands at {(x, y)}, not at {end}");
    }

    static void Walk(InstanceSessionPoe2 session, List<Cell> route, ref double now)
    {
        // She walks on for a beat after the key is let go, as on the official server (DirectionWalk.StopOnTheBeat): about a cell past the end of
        // the route before, and no more. This one goes on from where she stands.
        EndsAt(route[0], session, now);
        var last = session.Walk.Cell(now);
        void Move(int dx, int dy, double time)
        {
            var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
            InstanceProtocol.CompactInt(w, dx * 180);
            InstanceProtocol.CompactInt(w, dy * 180);
            var replies = session.Handle(w.U8(0).U8(0).U8(0).ToArray(), time);
            Assert.Contains(replies, m => Code(m) == InstanceMovementPoe2.DirectionMoveEchoId);
        }
        for (int i = Math.Max(route.FindIndex(0, Math.Min(4, route.Count), c => c == last), 0) + 1; i < route.Count; i++)
        {
            var (x, y) = route[i];
            Move(x - last.X, y - last.Y, now);
            // The whole step: a cell is hers once its middle is reached (DirectionWalk.CellAtMiddle), and a slanted one is longer.
            now += Math.Sqrt(Math.Pow(x - last.X, 2) + Math.Pow(y - last.Y, 2)) / session.Walk.Speed;
            session.Tick(now);
            Assert.Equal(route[i], session.Walk.Cell(now));
            Assert.Null(session.LeavingTo);   // walking takes no exit
            last = route[i];
        }
        Move(0, 0, now);
        session.Tick(now += InstanceSessionPoe2.FrameMs / 1000.0);
    }

    static void CheckMillerGem(Poe2Classes.Row warrior, Poe2Items.ItemType club,
        IReadOnlyDictionary<string, Poe2Items.ItemType> items, Poe2Gems gems, Poe2Quests quests,
        IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types)
    {
        var renly = Poe2ServerObjects.Of(types["Metadata/NPC/Four_Act1/RenlyIntro"], 210, 200);
        var saved = new List<int>();
        var grants = Program.LoginGemGrants(campaign: true, gems: true, testUncut: true);
        Assert.Equal((false, false), grants);
        Assert.Equal((true, false), Program.LoginGemGrants(campaign: false, gems: true, testUncut: false));
        InstanceSessionPoe2 Join(string[] flags)
        {
            var basic = Poe2StartingSkills.For(warrior, club);
            var s = new InstanceSessionPoe2(new(200, 200, 100, ClassRow: warrior.Index,
                Skills: [.. basic, .. InstanceGemsPoe2.Skills(gems, saved, InstanceGemsPoe2.HandOf(basic))]),
                objectType: warrior.ObjectType, itemTypes: items, weapon: club, quests: quests, questFlags: flags,
                serverObjects: [renly], gemTable: gems, gems: saved,
                startingGem: grants.Socketed, startingUncutGem: grants.Uncut, onGems: values => saved = [.. Poe2SavedGems.ToRows(gems, values, out _)])
                { RewardWindow = true };
            s.Handle(Convert.FromHexString("009A000000000000000000"), 0);
            return s;
        }
        void Ask(InstanceSessionPoe2 s)
        {
            s.Handle(Convert.FromHexString($"01A5002000C2660400FF08{s.ServerObjectId(0):X8}000000D2000000C8"), 0);
            s.Tick(3);
            s.Handle(Convert.FromHexString("00A10001"), 4);
        }
        var fresh = Join([]);
        Assert.Empty(fresh.SkillSlots);
        Assert.DoesNotContain(fresh.PlayerSkills, s => s.Id == InstanceGemsPoe2.FirstGemSkillId);
        Ask(fresh);
        Assert.Empty(fresh.RewardChoices);
        Assert.Empty(saved);
        var winner = Join(["MillerDefeated"]);
        Ask(winner);
        uint reward = Assert.Single(winner.RewardChoices);
        uint inv = InstanceInventoriesPoe2.InventoryId(InstanceSessionPoe2.MainInventoryRow);
        winner.Handle(Convert.FromHexString($"00A900{reward:X8}{inv:X8}0302000000"), 5);
        Assert.Contains("MillerRewardTaken", winner.QuestFlags);
        var uncut = Assert.Single(winner.MainInventory);
        Assert.Equal(items["Metadata/Items/Gems/SkillGemUncutQuest1"].Hash, uncut.Item.TypeHash);
        Assert.Empty(winner.SkillSlots);
        var chosen = gems.StartingGem(warrior.ObjectType)!;
        winner.Handle(Convert.FromHexString($"005F00{chosen.Row:X8}{inv:X8}{uncut.Id:X8}".PadRight(InstanceGemsPoe2.CutGemLength * 2, '0')), 6);
        Assert.Equal(chosen.Hash, Assert.Single(winner.SkillSlots).Item.TypeHash);
        var rejoined = Join([.. winner.QuestFlags]);
        Assert.Equal(chosen.Hash, Assert.Single(rejoined.SkillSlots).Item.TypeHash);
        Ask(rejoined);
        Assert.Empty(rejoined.RewardChoices);
    }

    // Search cardinal neighbours of the real grid, avoiding the same checkpoint footprint as the server.
    sealed class Routes
    {
        readonly int width, height;
        readonly int[] parent;
        public Routes(ServerLevelsPoe2.AreaData layout, Cell spawn, IReadOnlyList<ServerObjectPoe2> objects,
            IReadOnlyList<AreaTransitionObjectPoe2>? avoid = null)
        {
            (width, height) = (layout.Width, layout.Height);
            var walk = layout.Walkable!;
            parent = new int[width * height];
            Array.Fill(parent, -1);
            // The shortest path to a monster can cut across the gate back to camp.
            foreach (var gate in avoid ?? [])
            {
                int radius = InstanceSessionPoe2.ExitReach;
                var target = InstanceSessionPoe2.ExitTrigger(gate.GridX, gate.GridY, walk);
                if (Math.Max(Math.Abs(target.X - spawn.X), Math.Abs(target.Y - spawn.Y)) <= radius) continue;
                for (int y = target.Y - radius; y <= target.Y + radius; ++y)
                    for (int x = target.X - radius; x <= target.X + radius; ++x)
                        if (walk(x, y)) parent[y * width + x] = -2;
            }
            if (InstanceSessionPoe2.CheckpointsBlockWalk)
                foreach (var obj in objects.Where(o => o.IsCheckpoint))
                {
                    int r = InstanceSessionPoe2.CheckpointFootprint;
                    for (int y = obj.GridY - r; y <= obj.GridY + r; y++)
                        for (int x = obj.GridX - r; x <= obj.GridX + r; x++)
                            if (walk(x, y)) parent[y * width + x] = -2;
                }
            int start = spawn.Y * width + spawn.X;
            var todo = new Queue<int>();
            parent[start] = start;
            todo.Enqueue(start);
            while (todo.TryDequeue(out int at))
            {
                int x = at % width, y = at / width;
                void Visit(int cx, int cy)
                {
                    if (!walk(cx, cy)) return;
                    int next = cy * width + cx;
                    if (parent[next] != -1) return;
                    parent[next] = at;
                    todo.Enqueue(next);
                }
                Visit(x + 1, y); Visit(x - 1, y); Visit(x, y + 1); Visit(x, y - 1);
            }
        }
        public int Cells => parent.Count(p => p >= 0);
        /// <summary>Whether the player comes into the exit's reach: a square around its trigger, as the session has it.</summary>
        public bool CanReachGate(AreaTransitionObjectPoe2 gate, Func<int, int, bool> walk)
        {
            var at = InstanceSessionPoe2.ExitTrigger(gate.GridX, gate.GridY, walk);
            const int r = InstanceSessionPoe2.ExitReach;
            for (int y = Math.Max(0, at.Y - r); y <= Math.Min(height - 1, at.Y + r); y++)
                for (int x = Math.Max(0, at.X - r); x <= Math.Min(width - 1, at.X + r); x++)
                    if (parent[y * width + x] >= 0) return true;
            return false;
        }
        IEnumerable<Cell> Reachable(Cell target, int r)
        {
            for (int y = Math.Max(0, target.Y - r); y <= Math.Min(height - 1, target.Y + r); y++)
                for (int x = Math.Max(0, target.X - r); x <= Math.Min(width - 1, target.X + r); x++)
                    if (parent[y * width + x] >= 0 && Distance((x, y), target) <= r * r) yield return (x, y);
        }
        public bool CanReach(Cell target, int r) => Reachable(target, r).Any();
        public List<Cell> To(Cell target, int r)
        {
            Assert.True(CanReach(target, r), $"No reachable cell within {r} of {target}.");
            var end = Reachable(target, r).MinBy(p => Distance(p, target));
            var path = new List<Cell>();
            for (int at = end.Y * width + end.X; ; at = parent[at])
            {
                path.Add((at % width, at / width));
                if (at == parent[at]) break;
            }
            path.Reverse();
            return path;
        }
    }
}
