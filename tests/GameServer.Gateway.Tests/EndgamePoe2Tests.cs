using System.Buffers.Binary;
using System.Text;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Gateway.Tests;

/// <summary>PoE2 wave 105 (Game_POE2_ENDGAME=1): the Gateway serves the hub and the maps from made-up WorldAreas and
/// EndgameMaps tables, and a character's open map gives its waystone run in the map's area only. Poe2Endgame and the served
/// areas are global: this class resets them when done.</summary>
[Collection(SharedState.Name)]
public class EndgamePoe2Tests : SharedState
{
    static byte[] Dat(int rowSize, int count, Action<byte[][], List<byte>> fill)
    {
        var rows = Enumerable.Range(0, count).Select(_ => new byte[rowSize]).ToArray();
        var data = new List<byte>(Enumerable.Repeat((byte)0xbb, 8));
        fill(rows, data);
        return [.. BitConverter.GetBytes(count), .. rows.SelectMany(r => r), .. data];
    }

    static void List(byte[] row, int at, List<byte> data, int size, IEnumerable<int> values)
    {
        var list = values.ToList();
        BinaryPrimitives.WriteUInt64LittleEndian(row.AsSpan(at), (ulong)list.Count);
        BinaryPrimitives.WriteUInt64LittleEndian(row.AsSpan(at + 8), (ulong)data.Count);
        foreach (int i in list) data.AddRange(size == 4 ? BitConverter.GetBytes(i) : [.. BitConverter.GetBytes((ulong)i), .. new byte[size - 8]]);
    }

    static readonly (string Id, bool Town, ushort Hash)[] Areas = [("G_Endgame_Town", true, 6510), ("MapCrypt", false, 0x4444)];

    static byte[]? Read(string path) => path switch
    {
        "Data/Balance/WorldAreas.datc64" => Dat(0x2e0, Areas.Length, (rows, data) =>
        {
            for (int i = 0; i < Areas.Length; i++)
            {
                var r = rows[i];
                BinaryPrimitives.WriteUInt64LittleEndian(r, (ulong)data.Count);
                data.AddRange(Encoding.Unicode.GetBytes(Areas[i].Id + "\0"));
                r[0x14] = (byte)(Areas[i].Town ? 1 : 0);
                List(r, 0x16, data, 8, []);
                BinaryPrimitives.WriteInt32LittleEndian(r.AsSpan(0x26), 65);
                BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(0x2a), Areas[i].Hash);
                List(r, 0x60, data, 16, [0]);
                List(r, 0x9c, data, 16, []);
            }
        }),
        "Data/Balance/EndgameMaps.datc64" => Dat(0xf1, 2, (rows, _) =>
        {
            BinaryPrimitives.WriteUInt64LittleEndian(rows[0], 0);
            BinaryPrimitives.WriteUInt64LittleEndian(rows[1], 1);
        }),
        "Data/Balance/EndgameMapBiomes.datc64" => Dat(0xa0, 1, (rows, data) =>
        {
            BinaryPrimitives.WriteUInt64LittleEndian(rows[0], (ulong)data.Count);
            data.AddRange(Encoding.Unicode.GetBytes("Grass\0"));
            BinaryPrimitives.WriteUInt64LittleEndian(rows[0].AsSpan(0x30), 1);
            BinaryPrimitives.WriteUInt64LittleEndian(rows[0].AsSpan(0x40), 0xfefefefefefefefe);
        }),
        "Data/Balance/EndgameMapLocations.datc64" => Dat(0x48, 1, (rows, data) =>
        {
            BinaryPrimitives.WriteUInt64LittleEndian(rows[0], 1);
            List(rows[0], 0x14, data, 16, [0]);
            List(rows[0], 0x24, data, 16, []);
            List(rows[0], 0x38, data, 4, [50]);
        }),
        _ => null,
    };

    public EndgamePoe2Tests() => Poe2Endgame.Reset();

    [Fact]
    public async Task A_late_Atlas_snapshot_cannot_undo_newer_completions_or_change_the_seed()
    {
        using var auth = new Poe2InventorySavesTestsOverlap();
        uint ticket = await auth.Login("Shared", 0);
        var loaded = auth.Ask(new() { Op = "resolve", Ticket = ticket });
        var request = new ControlRequest { Op = "set_atlas", Ticket = ticket, AtlasCharacterId = loaded.CharacterId, Session = loaded.Session, Atlas = new(777, [0, 1]) };
        uint other = await auth.Login("Shared", 1);
        Assert.False(auth.Ask(request with { Ticket = other }).Ok);
        Assert.Null(auth.Ask(new() { Op = "resolve", Ticket = other }).Atlas);
        Assert.True(auth.Ask(request).Ok);
        var merged = auth.Ask(request with { Atlas = new(777, [0, 2]) });
        Assert.Equal([0, 1, 2], merged.Atlas!.Completed);
        Assert.False(auth.Ask(request with { Atlas = new(888, [0, 3]) }).Ok);
        var saved = auth.Ask(new() { Op = "resolve", Ticket = ticket });
        Assert.Equal(777u, saved.Atlas!.Seed);
        Assert.Equal([0, 1, 2], saved.Atlas.Completed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lost_reply_retries_once_and_reloads_the_same_Atlas(bool committed)
    {
        Program.UsePoe2Endgame(Read);
        using var auth = new Poe2InventorySavesTestsOverlap();
        uint ticket = await auth.Login("Shared", 0);
        var loaded = auth.Ask(new() { Op = "resolve", Ticket = ticket });
        int calls = 0;
        var saves = new Poe2AtlasSaves(ticket, loaded.CharacterId!.Value, loaded.Character!, (request, _) =>
        {
            if (++calls == 1)
            {
                if (committed) auth.Ask(request with { Session = loaded.Session });
                return Task.FromResult(new ControlResponse { Error = "reply lost" });
            }
            return Task.FromResult(auth.Ask(request with { Session = loaded.Session }));
        }, Assert.Fail);
        Assert.True(await saves.Reconnect(loaded.Atlas));
        var state = Poe2Endgame.StateOf(saves.Key)!;
        int node = state.Runnable[0].Id;
        Assert.NotNull(state.Complete(node));
        saves.Save(Poe2Endgame.Save(state));
        Assert.True(await saves.Drain());
        Assert.Equal(2, calls);

        Poe2Endgame.Reset(); // prove the second login does not depend on a cached layout or pending save
        var again = auth.Ask(new() { Op = "resolve", Ticket = await auth.Login("Shared", 0) });
        var restored = Poe2Endgame.StateOf(saves.Key, again.Atlas)!;
        Assert.Equal([0, node], again.Atlas!.Completed);
        Assert.Equal(state.Seed, restored.Seed);
        Assert.Equal(state.Revealed.Select(n => n.Id), restored.Revealed.Select(n => n.Id));
    }

    [Fact]
    public async Task A_persistent_failure_is_reported_and_only_the_same_character_retries_on_reconnect()
    {
        Program.UsePoe2Endgame(Read);
        using var auth = new Poe2InventorySavesTestsOverlap();
        var errors = new List<string>();
        int attempts = 0;
        async Task<Poe2AtlasSaves> Connect(uint index)
        {
            uint ticket = await auth.Login("Shared", index);
            var loaded = auth.Ask(new() { Op = "resolve", Ticket = ticket });
            var writes = new Poe2AtlasSaves(ticket, loaded.CharacterId!.Value, loaded.Character!, (request, _) =>
            {
                if (++attempts <= 2) throw new IOException("temporary failure");
                return Task.FromResult(auth.Ask(request with { Session = loaded.Session }));
            }, errors.Add);
            Assert.True(await writes.Reconnect(loaded.Atlas));
            return writes;
        }
        var first = await Connect(0);
        var state = Poe2Endgame.StateOf(first.Key)!;
        int node = state.Runnable[0].Id;
        Assert.NotNull(state.Complete(node));
        first.Save(Poe2Endgame.Save(state));
        Assert.False(await first.Drain());
        Assert.Contains("IOException", Assert.Single(errors));
        await Connect(1);
        Assert.Equal(2, attempts);
        Assert.Null(auth.Ask(new() { Op = "resolve", Ticket = await auth.Login("Shared", 1) }).Atlas);

        // A separate session saved another completion before the pending retry.
        uint freshTicket = await auth.Login("Shared", 0);
        int other = state.Runnable[0].Id;
        var fresh = new ControlRequest { Op = "set_atlas", Ticket = freshTicket, AtlasCharacterId = Guid.Parse(first.Key),
            Session = auth.Ask(new() { Op = "resolve", Ticket = freshTicket }).Session,
            Atlas = new(state.Seed, [0, other]) };
        Assert.True(auth.Ask(fresh).Ok);
        await Connect(0);
        Assert.Equal(3, attempts);
        var stored = auth.Ask(new() { Op = "resolve", Ticket = freshTicket }).Atlas!;
        Assert.Equal(state.Seed, stored.Seed);
        Assert.Equal(new[] { 0, node, other }.Order(), stored.Completed);
        Assert.Equal(stored.Completed, state.Completed);
    }

    public override void Dispose()
    {
        Poe2Endgame.Reset();
        Poe2Areas.ServeEndgame([]);
        (Poe2Endgame.Rules, Poe2Endgame.Enabled) = (null, false);
        base.Dispose();
    }

    [Theory]
    [InlineData("110", 2, 1, true)]   // one open neighbour joins the entrance
    [InlineData("100", 2, 2, false)]  // no open neighbour, never search across the wall
    [InlineData("101", 2, 2, false)]  // the boss already stands on an isolated walkable cell
    [InlineData("1001", 2, 3, false)] // the adjacent cell itself is isolated
    [InlineData("111", 1, 1, true)]   // a valid marker stays in place
    public void A_blocked_map_boss_marker_can_use_one_neighbour_but_still_requires_a_path(
        string row, int marker, int expected, bool ready)
    {
        Program.UsePoe2Endgame(Read);
        Poe2Endgame.Rules = Poe2Endgame.Rules! with
        {
            Bosses = new Dictionary<string, IReadOnlyList<string>> { ["MapCrypt"] = ["TestBoss"] },
        };
        var point = new Poe2RoomPoint("mapboss", marker, 0, 0.25f, "test");
        byte[] cells = [.. row.Select(c => (byte)(c - '0'))];
        var layout = new ServerLevelsPoe2.AreaData("generated", cells, cells.Length, 1, [], new Dictionary<string, int>());
        Assert.Equal((marker, 0, point.Angle), Program.Poe2BossSpot(point, null));  // campaign
        var spot = Program.Poe2BossSpot(point, layout);
        Assert.Equal((expected, 0, point.Angle), spot);
        var boss = new Poe2Monster("TestBoss", 1, 65, new MonsterObjectPoe2(spot.X, spot.Y, 1, MonsterObjectPoe2.BaseComponents));
        var state = Poe2Endgame.StateOf("Exile")!;
        var (map, why) = Poe2Endgame.Activate("Exile", state.Runnable[0].Id, Poe2Waystones.Run(1, []),
            _ => new Program.PreparedMap(layout, (0, 0), [boss]));
        Assert.Equal(ready, map is not null);
        if (!ready) Assert.Contains("cut off", why);
        Assert.Same(map, Poe2Endgame.OpenOf("Exile"));
        Assert.Equal(row, string.Concat(cells));
    }

    [Fact]
    public void The_checked_layout_and_monsters_are_reused_only_for_the_accepted_run()
    {
        Program.UsePoe2Endgame(Read);
        var state = Poe2Endgame.StateOf("Exile")!;
        var layout = new ServerLevelsPoe2.AreaData("generated", [1, 1], 2, 1, [], new Dictionary<string, int>());
        var rare = new Poe2Monster("Rare", 1, 65, new MonsterObjectPoe2(1, 0, 1, MonsterObjectPoe2.BaseComponents)
            { Rarity = MonsterRarity.Rare });
        var checkedMap = new Program.PreparedMap(layout, (0, 0), [rare]);
        var map = Poe2Endgame.Activate("Exile", state.Runnable[0].Id, Poe2Waystones.Run(1, []), _ => checkedMap).Map!;
        Assert.Same(checkedMap, Program.PreparedFor("Exile", map.Hash, map.Seed, 13));
        Assert.Null(Program.PreparedFor("Other", map.Hash, map.Seed, 13));
        Assert.Null(Program.PreparedFor("Exile", map.Hash, map.Seed + 1, 13));
        Assert.Null(Program.PreparedFor("Exile", 6510, map.Seed, 13));
        Poe2Endgame.Entered("Exile", map.Hash, map.Seed, 13);
        Assert.Same(checkedMap, Program.PreparedFor("Exile", map.Hash, map.Seed, 13));
        Assert.Null(Program.PreparedFor("Exile", map.Hash, map.Seed, 14));
    }

    [Fact]
    public void The_hub_and_the_maps_are_served_and_an_open_map_gives_its_run_in_its_area()
    {
        string line = Program.UsePoe2Endgame(Read);

        Assert.Contains("hub G_Endgame_Town, 2 endgame areas served, 1 maps", line);
        Assert.True(Poe2Areas.ById("G_Endgame_Town")!.Town);
        Assert.Equal("MapCrypt", Poe2Areas.ByHash(0x4444)!.Id);
        Assert.Null(Program.Poe2EndgameRun("test", "Exile", null, 0x4444, 1, 7));   // no map open
        var state = Poe2Endgame.StateOf("Exile")!;
        Assert.All(state.Layout.Nodes.Skip(1), n => Assert.Equal("MapCrypt", n.Area));

        var (map, _) = Poe2Endgame.Activate("Exile", state.Runnable[0].Id, Poe2Waystones.Run(5, []));

        Assert.Null(Program.Poe2EndgameRun("test", "Exile", null, 0x4444, map!.Seed + 1, 7));   // another run's level
        Assert.Equal(69, Program.Poe2EndgameRun("test", "Exile", null, 0x4444, map.Seed, 7)!.AreaLevel);
        Assert.Equal(7ul, Poe2Endgame.OpenOf("Exile")!.Instance);
        Assert.Null(Program.Poe2EndgameRun("test", "Exile", null, 6510, map.Seed, 1));      // not in the map
        Assert.Equal(map.Seed, Poe2Endgame.OpenOf("Exile")!.Seed);
        Assert.Contains("no WorldAreas", Program.UsePoe2Endgame(_ => null));
    }

    [Theory]
    [InlineData("WorldAreas")]
    [InlineData("EndgameMaps")]
    [InlineData("EndgameMapLocations")]
    [InlineData("EndgameMapBiomes")]
    public void A_cut_table_leaves_the_endgame_off_instead_of_ending_the_gateway(string table)
    {
        string line = Program.TryPoe2Endgame(path => path.Contains(table + ".") ? Read(path)?[..60] : Read(path));

        Assert.Contains("could not be read (InvalidDataException", line);
        Assert.EndsWith("; no endgame", line);
        Assert.False(Poe2Endgame.Enabled);
        Assert.Empty(Poe2Areas.EndgameAreas);
    }

    [Theory]
    [InlineData("EndgameMapLocations")]
    [InlineData("EndgameMapBiomes")]
    public void Without_a_map_to_run_the_start_line_warns(string table)
    {
        Assert.DoesNotContain("no map has a biome weight", Program.UsePoe2Endgame(Read));
        Assert.Contains("WARNING: no map has a biome weight", Program.UsePoe2Endgame(path => path.Contains(table + ".") ? null : Read(path)));
        Assert.Empty(Poe2Endgame.StateOf("Exile")!.Runnable);
    }

    [Fact]
    public void An_older_map_of_the_same_area_has_no_run_and_leaves_the_open_ones_instance()
    {
        Program.UsePoe2Endgame(Read);
        int node = Poe2Endgame.StateOf("Exile")!.Runnable[0].Id;
        var old = Poe2Endgame.Activate("Exile", node, Poe2Waystones.Run(1, [])).Map!;
        Assert.NotNull(Program.Poe2EndgameRun("test", "Exile", null, 0x4444, old.Seed, 42));
        var open = Poe2Endgame.Activate("Exile", node, Poe2Waystones.Run(5, [])).Map!;
        Assert.Equal(69, Program.Poe2EndgameRun("test", "Exile", null, 0x4444, open.Seed, 43)!.AreaLevel);

        Assert.Null(Program.Poe2EndgameRun("test", "Exile", null, 0x4444, old.Seed, 42));
        Assert.Equal(43ul, Poe2Endgame.OpenOf("Exile")!.Instance);

        // The open map's own level again, made after its instance expired.
        var again = Program.Poe2AfterExpiry(9, 0x4444, open.Seed);
        Assert.Equal(("transfer", 9u, (ushort)0x4444, true, open.Seed), (again.Op, again.Ticket, again.Area, again.New, again.Seed));
        Assert.NotNull(Program.Poe2EndgameRun("test", "Exile", null, 0x4444, again.Seed, 44));
        Assert.Equal(44ul, Poe2Endgame.OpenOf("Exile")!.Instance);
        // Any other town portal: the default choice of instance, as before.
        Assert.Equal((false, 0u), (Program.Poe2AfterExpiry(9, 0x4444, 0).New, Program.Poe2AfterExpiry(9, 0x4444, 0).Seed));
    }

    [Fact]
    public void A_login_into_the_open_map_after_a_restart_has_its_run()
    {
        Program.UsePoe2Endgame(Read);
        var map = Poe2Endgame.Activate("Exile", Poe2Endgame.StateOf("Exile")!.Runnable[0].Id, Poe2Waystones.Run(5, [])).Map!;
        var saved = Poe2Endgame.Save("Exile");
        Poe2Endgame.Reset();

        Assert.Equal(map.Run, Program.Poe2EndgameRun("test", "Exile", saved, 0x4444, map.Seed, 9));
        Assert.Equal((map.Node, 9ul), (Poe2Endgame.OpenOf("Exile")!.Node, Poe2Endgame.OpenOf("Exile")!.Instance));
    }

    [Fact]
    public void A_map_with_a_boss_needs_it_served_and_any_other_needs_packs()
    {
        const string Boss = "Metadata/Monsters/CrowBell/CrowBellBossMap_";
        Assert.False(Program.Poe2HasEnemies([Boss], [], packs: true));    // Game_POE2_BOSSES off: the packs cannot complete it
        Assert.False(Program.Poe2HasEnemies([Boss], ["Metadata/Monsters/Other"], packs: true));
        Assert.True(Program.Poe2HasEnemies([Boss], [Boss.ToUpperInvariant()], packs: false));
        Assert.True(Program.Poe2HasEnemies([], [], packs: true));
        Assert.False(Program.Poe2HasEnemies([], [Boss], packs: false));
        if (!Poe2Bosses.Enabled) Assert.Contains("Game_POE2_BOSSES=1", Program.UsePoe2Endgame(Read));
    }

    [Fact]
    public void A_level_opens_only_with_a_place_for_a_listed_boss()
    {
        const string Boss = "Metadata/Monsters/CrowBell/CrowBellBossMap_";
        var table = Poe2Bosses.Parse($$"""{"bosses":[{"id":"{{Boss}}","row":1,"name":"The Crowbell","areas":[{"area":"MapCrypt","level":65}],"skills":[]}]}""");
        var varieties = new Dictionary<string, Poe2Monsters.Variety> { [Boss] = new(Boss, 1, [.. MonsterObjectPoe2.BaseComponents]) };
        var bare = new ServerLevelsPoe2.AreaData("generated", null, 0, 0, [], new Dictionary<string, int>());
        var room = bare with { Points = [new("mapboss", 2, 1, 0, "boss.arm")] };

        Assert.True(Program.Poe2BossStands(table, "MapCrypt", [Boss], room, varieties));
        Assert.True(Program.Poe2BossStands(table, "MapCrypt", [Boss], bare with { Objects = [new(Boss, null, null, 2, 1, 0)] }, varieties));
        Assert.False(Program.Poe2BossStands(table, "MapCrypt", [Boss], bare, varieties));                      // no place
        Assert.False(Program.Poe2BossStands(table, "MapCrypt", ["Metadata/Monsters/Other"], room, varieties));
        Assert.False(Program.Poe2BossStands(table, "MapCrypt", [Boss], room, new Dictionary<string, Poe2Monsters.Variety>()));
    }

    // A wall splits the ground, the arrival is left of it. The count of packs goes by the ground they may stand on.
    [Fact]
    public void A_waystones_map_has_its_packs_only_where_its_player_comes()
    {
        var cells = Enumerable.Repeat((byte)1, 400 * 400).ToArray();
        for (int y = 0; y < 400; y++) cells[y * 400 + 200] = 0;
        var layout = new ServerLevelsPoe2.AreaData("generated", cells, 400, 400, [], new Dictionary<string, int>());
        (int Packs, int Beyond) Spread(Poe2Waystones.MapRun? run, params AreaTransitionObjectPoe2[] exits)
        {
            var rows = new List<Poe2MonsterPacks.Pack>();
            var placed = Program.Poe2AreaPacks([new("wolves", 2, 4, [("Metadata/Monsters/Wolves/RottenWolf1_", 1)])], layout, (50, 50), exits,
                run, new Random(3), packRows: rows);
            return (rows.Count, placed.Count(o => o.X > 200));
        }
        var map = Poe2Waystones.Run(5, []);

        Assert.True(Spread(null) is (13, > 0));   // any other area
        Assert.Equal((6, 0), Spread(map));
        Assert.Equal((10, 0), Spread(map with { PackSize = 50 }));
        Assert.True(Spread(map, new AreaTransitionObjectPoe2(100, 100, 0x4444, InAreaTarget: (300, 300))) is (13, > 0));
        Assert.Empty(Program.Poe2AreaPacks([], layout with { Cells = null }, (50, 50), [], map, new Random(3)));
    }

    // With the later acts on too, whose rescue knew no town for a map and took the Act 1 camp. The hub's own player has only that camp.
    [Fact]
    public void A_map_without_a_level_sends_its_player_to_the_hub_also_with_the_later_acts()
    {
        var none = new ServerLevelsPoe2.AreaData("none", null, 0, 0, null, new Dictionary<string, int>());
        Program.UsePoe2Endgame(Read);
        Poe2Areas.ServeLaterActs([new("G3_town", 0xf1ed, 44, ["G3_3"], Town: true, Act: 3), new("G3_3", 0x9639, 34, ["G3_town"], Act: 3)]);
        Poe2Travel.Enabled = true;
        try
        {
            Assert.Equal((ushort)6510, Program.Poe2EndgameRescue("test", 0x4444, none));
            Assert.Null(Program.Poe2LaterRescue("test", 0x4444, none));
            foreach (bool laterActs in (bool[])[true, false])
            {
                Poe2Travel.Enabled = laterActs;
                Assert.Equal(Poe2Areas.ById("G1_town")!.Hash, Program.Poe2LaterRescue("test", 6510, none) ?? Program.Poe2EndgameRescue("test", 6510, none));
            }
            Assert.Null(Program.Poe2EndgameRescue("test", 6510, none with { Source = "generated" }));
            Poe2Travel.Enabled = true;
            Assert.Null(Program.Poe2EndgameRescue("test", 0x9639, none));
            Assert.Equal((ushort)0xf1ed, Program.Poe2LaterRescue("test", 0x9639, none));
        }
        finally
        {
            Poe2Areas.ServeLaterActs([]);
            Poe2Travel.Enabled = false;
        }
    }

    [Fact]
    public void A_map_opens_only_with_a_level_also_when_the_generation_is_off()
    {
        Program.UsePoe2Endgame(Read);
        string folder = Directory.CreateTempSubdirectory("map-levels").FullName;
        try
        {
            ServerLevelsPoe2 Levels(ServerLevelsPoe2.Mode mode) => new(mode, folder, (area, seed) => seed == 1
                ? new Poe2Level(area, seed, 3, 2, [5, 5, 0, 1, 2, 0], [], [], new Dictionary<string, Poe2Entrance>(), 7, 0, [])
                : throw new InvalidOperationException("made up"), _ => { });
            Assert.True(Program.Poe2MapGenerates(Levels(ServerLevelsPoe2.Mode.Fallback), "MapCrypt", 1));
            Assert.False(Program.Poe2MapGenerates(Levels(ServerLevelsPoe2.Mode.Fallback), "MapCrypt", 2));
            Assert.False(Program.Poe2MapGenerates(Levels(ServerLevelsPoe2.Mode.Off), "MapCrypt", 1));
            File.WriteAllBytes(Path.Combine(folder, "MapCrypt_seed3.bin"), [1, 1, 1, 1]);
            File.WriteAllText(Path.Combine(folder, "MapCrypt_seed3.json"), """{"w": 2, "h": 2}""");
            Assert.True(Program.Poe2MapGenerates(Levels(ServerLevelsPoe2.Mode.Off), "MapCrypt", 3));   // a capture
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void The_atlas_and_the_open_map_go_by_the_character_not_its_name()
    {
        Program.UsePoe2Endgame(Read);
        const string First = "id-1", Second = "id-2";
        Program.Poe2EndgameRun("test", "Exile", null, 6510, 1, 1, First);
        var state = Poe2Endgame.StateOf(First)!;
        Assert.Equal(Poe2Atlas.SeedFor("Exile"), state.Seed);   // the layout of a first Atlas comes from the name, as before
        var (map, _) = Poe2Endgame.Activate(First, state.Runnable[0].Id, Poe2Waystones.Run(5, []));
        Assert.NotNull(Poe2Endgame.Complete(First, map!.Run));

        // Deleted, and a new one of the same name.
        Assert.Null(Program.Poe2EndgameRun("test", "Exile", null, 0x4444, map.Seed, 7, Second));
        Assert.Equal([0], Poe2Endgame.StateOf(Second)!.Completed);
        Assert.Null(Poe2Endgame.OpenOf(Second));
        Assert.Equal(state.Seed, Poe2Endgame.StateOf(Second)!.Seed);

        // Renamed: the same character.
        Assert.NotNull(Program.Poe2EndgameRun("test", "Renamed", null, 0x4444, map.Seed, 8, First));
        Assert.Contains(map.Node, Poe2Endgame.StateOf(First)!.Completed);
        Assert.Equal((state.Seed, 8ul), (Poe2Endgame.StateOf(First)!.Seed, Poe2Endgame.OpenOf(First)!.Instance));
    }

    static Poe2Monster Monster(int x, uint life = 20) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 65,
        new MonsterObjectPoe2(x, 200, life, MonsterObjectPoe2.BaseComponents));

    [Theory]
    [InlineData("MapCrypt", 10, false, true)]
    [InlineData("G1_2", 1, false, false)]
    [InlineData("G1_2", 1, true, true)]
    public void A_map_keeps_its_killed_monsters_without_the_progression_rules_too(string id, int act, bool rules, bool keeps)
    {
        Poe2ProgressionRules.Enabled = rules;
        var area = new Poe2Areas.Area(id, 0x4444, 65, [], Act: act);
        string key = $"{id}|{act}|{rules}";
        int rolls = 0;
        IReadOnlyList<Poe2Monster> Roll() { rolls++; return [Monster(230, life: 0), Monster(240)]; }      // the first one is killed there
        var (monsters, visit) = Program.Poe2InstanceMonstersFor("test", area, key, TimeSpan.FromMinutes(8), Roll);
        Program.Poe2LeaveInstance(visit, new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58), monsters: monsters));

        var again = Program.Poe2InstanceMonstersFor("test", area, key, TimeSpan.FromMinutes(8), Roll).Monsters;

        Assert.Equal((keeps ? 1 : 2, keeps, false), (rolls, again[0].Killed, again[1].Killed));
    }

    // Packs 0 to 3 have no monster: their members found a spot but cannot be written.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_areas_rare_and_magic_packs_are_packs_with_monsters(bool rules)
    {
        (Poe2MonsterRarity.UseAreaRules, Poe2MonsterRarity.MagicPackChance, Poe2MonsterRarity.RarePackChance) = (true, 0, 0);
        var table = new Poe2MonsterRarity.Table(new Dictionary<MonsterRarity, IReadOnlyList<(string, int)>>(),
            [new("TestPrefix", 0x1234, "Hardy", true, 1, ["TestPrefix"], [("maximum_life_+%", 20, 20)], [("default", 1)], false)],
            [new(0x11111111, "Grave", [("default", 1)])], [new(0x22222222, "gnaw", [("default", 1)])], new Dictionary<string, IReadOnlyList<string>>(),
            rules ? new Dictionary<string, Poe2MonsterRarity.AreaRules> { ["MapCrypt"] = new(1, 1, 0, 0, [], [], new HashSet<string>()) } : null);
        var cells = Enumerable.Range(0, 8).ToDictionary(p => (X: 200 + 10 * p, Y: 200), p => p);
        Poe2Monster[] made = [.. Enumerable.Range(4, 4).Select(p => Monster(200 + 10 * p))];

        bool minimums = Poe2MonsterRarity.Minimums;
        try
        {
            Poe2MonsterRarity.Minimums = true;
            for (int seed = 0; seed < 20; seed++)
            {
                var rolled = Program.Poe2RarityMonsters("test", "MapCrypt", made, cells, 8, new Random(seed), mods: table);
                Assert.Single(rolled, m => m.Rolled?.Rarity == MonsterRarity.Rare);
                Assert.Equal(rules ? 1 : 0, rolled.Count(m => m.Rolled?.Rarity == MonsterRarity.Magic));
            }
            // As the official server's: an area with rules has no such least number.
            Poe2MonsterRarity.Minimums = false;
            if (rules) Assert.DoesNotContain(Program.Poe2RarityMonsters("test", "MapCrypt", made, cells, 8, new Random(1), mods: table), m => m.Rolled?.Rarity is not (null or MonsterRarity.Normal));
        }
        finally { Poe2MonsterRarity.Minimums = minimums; }
    }

    // The King in the Mists stands in no WorldAreas row's bosses (G1_12 names none): he is unique all the same, as much life as his treant.
    [Fact]
    public void A_boss_his_areas_row_does_not_name_is_unique_like_his_next_form()
    {
        const string king = "Metadata/Monsters/VoodooKing/VoodooKingBoss2", treant = "Metadata/Monsters/VoodooKing/VoodooKingBoss3";
        if (Poe2Bosses.Load().Find(king) is null || !File.Exists(Poe2MonsterRarity.DefaultPath)) return;   // data/ not generated on this machine
        bool on = Poe2Bosses.Enabled;
        try
        {
            Poe2Bosses.Enabled = true;
            var placed = Poe2Monsters.InArea([new(king, null, null, 10, 10, 0)], Poe2Monsters.Load(), 11, Poe2Monsters.LoadLevels(), []);
            var made = Program.Poe2BossMonsters("test", "G1_12", placed, 11, new Random(1));
            Assert.Equal(MonsterRarity.Unique, made[0].Rolled?.Rarity);
            Assert.True(made[0].Dormant);   // he comes out of the last altar's ritual
            Assert.True(made[0].Object.Life > 20 * placed[0].Object.Life, $"{placed[0].Object.Life} -> {made[0].Object.Life}");
            Assert.Equal(made.Single(m => m.VarietyId == treant).Object.Life, made[0].Object.Life);
            // Elsewhere he is no boss of the table's.
            Assert.Equal(placed[0].Object.Life, Program.Poe2BossMonsters("test", "G1_1", placed, 11, new Random(1))[0].Object.Life);
        }
        finally { Poe2Bosses.Enabled = on; }
    }

    // Recorded on the official server, 28 Dec, 1.0.1: the ghost of Lachlann's wife, the surge and the children are unique; hers and the surge's 1305 life.
    [Fact]
    public void Lachlanns_family_is_kept_back_as_unique_monsters()
    {
        const string lachlann = "Metadata/Monsters/BitterGuy/BitterGuyBoss", surge = "Metadata/Monsters/BitterGuy/BitterGuyWifeSurge";
        if (Poe2Bosses.Load().Find(lachlann) is null || !File.Exists(Poe2MonsterRarity.DefaultPath)) return;   // data/ not generated on this machine
        bool on = Poe2Bosses.Enabled;
        try
        {
            Poe2Bosses.Enabled = true;
            var placed = Poe2Monsters.InArea([new(lachlann, null, null, 10, 10, 0)], Poe2Monsters.Load(), 7, Poe2Monsters.LoadLevels(), []);
            var family = Program.Poe2BossMonsters("test", "G1_7", placed, 7, new Random(1)).Where(m => m.Dormant && !m.VarietyId.EndsWith("Daemon", StringComparison.Ordinal)).ToList();
            Assert.Equal(4, family.Count);
            Assert.All(family, m => Assert.Equal(MonsterRarity.Unique, m.Rolled?.Rarity));
            Assert.Equal(1305u, family.Single(m => m.VarietyId == surge).Object.Life);
        }
        finally { Poe2Bosses.Enabled = on; }
    }

    // Recorded once on the official server, 28 Dec, 1.0.1: Lachlann is level 9 in his area of level 7, with 2813 life; what he calls is level 7.
    [Fact]
    public void Lachlann_is_two_levels_above_his_area()
    {
        const string lachlann = "Metadata/Monsters/BitterGuy/BitterGuyBoss", other = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
        if (Poe2Bosses.Load().Find(lachlann) is null || !File.Exists(Poe2MonsterRarity.DefaultPath)) return;   // data/ not generated on this machine
        bool on = Poe2Bosses.Enabled;
        try
        {
            Poe2Bosses.Enabled = true;
            var placed = Program.Poe2AtTheirLevels([new(lachlann, null, null, 10, 10, 0), new(other, null, null, 20, 10, 0)], Poe2Monsters.Load(), 7, Poe2Monsters.LoadLevels(), []);
            Assert.Equal([(other, 7), (lachlann, 9)], placed.Select(m => (m.VarietyId, (int)m.Level)));
            var him = Poe2MonsterRarity.With(placed[1], Poe2MonsterRarity.Roll(Poe2MonsterRarity.Load(), lachlann, 9, MonsterRarity.Unique, new Random(1)));
            Assert.Equal(2813u, him.Object.Life);
            var family = Program.Poe2BossMonsters("test", "G1_7", [him], 7, new Random(1)).Where(m => m.Dormant).ToList();
            Assert.NotEmpty(family);
            Assert.All(family, m => Assert.Equal(7, m.Level));
        }
        finally { Poe2Bosses.Enabled = on; }
    }

    // Game_POE2_MAP_BOSS_LIFE and Game_POE2_MAP_BOSS_DAMAGE, for a map's bosses only.
    [Fact]
    public void A_maps_boss_enters_with_the_map_boss_settings()
    {
        var bosses = Poe2BossesLate.Load();
        var table = Poe2Bosses.Load();
        if (bosses.Count == 0 || table.Count == 0) return;   // data/ not generated on this machine
        var boss = bosses.Values.First(b => b.Areas.Any(a => a.Kind == "map") && table.Find(b.Id) is not null);
        string map = boss.Areas.First(a => a.Kind == "map").Area;
        Poe2Monster[] placed = [new(boss.Id, 1, 65, new MonsterObjectPoe2(1, 1, 1000, MonsterObjectPoe2.BaseComponents), Attack: new(100, 200, 1500, 6, 1, 1)),
            new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 2, 65, new MonsterObjectPoe2(1, 1, 1000, MonsterObjectPoe2.BaseComponents))];
        (uint, int, int, uint) Enter(string area)
        {
            var made = Program.Poe2BossMonsters("test", area, placed, 65, new Random(1));
            return (made[0].Object.Life, made[0].Attack!.MinimumDamage, made[0].Attack!.MaximumDamage, made[1].Object.Life);
        }

        var (on, life, damage) = (Poe2Bosses.Enabled, Poe2BossesLate.MapBossLifePercent, Poe2BossesLate.MapBossDamagePercent);
        try
        {
            (Poe2Bosses.Enabled, Poe2BossesLate.MapBossLifePercent, Poe2BossesLate.MapBossDamagePercent) = (true, 0, 0);
            Assert.Equal((1000u, 100, 200, 1000u), Enter(map));
            (Poe2BossesLate.MapBossLifePercent, Poe2BossesLate.MapBossDamagePercent) = (50, 20);
            Assert.Equal((1500u, 120, 240, 1000u), Enter(map));
            Assert.Equal((1000u, 100, 200, 1000u), Enter("G1_1"));
        }
        finally { (Poe2Bosses.Enabled, Poe2BossesLate.MapBossLifePercent, Poe2BossesLate.MapBossDamagePercent) = (on, life, damage); }
    }

    [Fact]
    public void The_maps_varieties_and_packs_are_added_with_the_endgame_only()
    {
        var none = new Dictionary<string, Poe2Monsters.Variety>();
        var noPacks = new Dictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>>();
        Assert.Same(none, Program.Poe2EndgameVarieties(none, on: false));
        Assert.Same(noPacks, Program.Poe2EndgamePacks(noPacks, on: false));
        if (!File.Exists(Poe2Monsters.EndgamePath) || !File.Exists(Poe2MonsterPacks.EndgamePath)) return;   // data/ not generated on this machine

        // MapCrypt's own pack (EndgameMaps.MonsterPacks) and its boss (WorldAreas), all known varieties.
        var act1 = Poe2Monsters.Load();
        var varieties = Program.Poe2EndgameVarieties(Poe2Monsters.WithLater(act1, Poe2Monsters.Load(Poe2Monsters.LaterPath)), on: true);
        var packs = Program.Poe2EndgamePacks(noPacks, on: true);

        Assert.True(varieties.Count > act1.Count);
        Assert.NotEmpty(packs["MapCrypt"]);
        Assert.All(packs.Values.SelectMany(p => p).SelectMany(p => p.Entries), e => Assert.True(varieties.ContainsKey(e.Variety), e.Variety));
        Assert.True(packs.Count > 150, $"packs for {packs.Count} maps");
        // No boss in WorldAreas: the megalith map has packs to defeat, a merchant's nothing at all.
        Assert.True(packs.ContainsKey("MapUniqueMegalith"));
        Assert.False(packs.ContainsKey("MapUniqueMerchant06"));
    }

    [Fact]
    public async Task A_second_portal_uses_the_instance_pending_for_the_first_even_when_it_already_took_a_portal()
    {
        Program.UsePoe2Endgame(Read);
        int node = Poe2Endgame.StateOf("Exile")!.Runnable[0].Id;
        var map = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;
        var pending = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<ControlRequest>();
        Task<ControlResponse> Send(ControlRequest request)
        {
            requests.Add(request);
            return pending.Task;
        }
        var first = Program.TransferPoe2Map("Exile", 1, Poe2Endgame.TakePortal("Exile")!, Send);
        var second = Program.TransferPoe2Map("Exile", 2, Poe2Endgame.TakePortal("Exile")!, Send);
        Assert.True(Assert.Single(requests).New);
        Assert.Equal(map.Seed, requests[0].Seed);
        Assert.False(second.IsCompleted);
        pending.SetResult(new() { Ok = true, Area = map.Hash, Seed = map.Seed, Instance = 42 });
        Assert.True((await first).Ok);
        Assert.True((await second).Ok);
        Assert.Equal(2, requests.Count);
        Assert.Equal((false, 42ul, 0u), (requests[1].New, requests[1].Instance, requests[1].Seed));
        Assert.Equal(42ul, Poe2Endgame.OpenOf("Exile")!.Instance);
    }

    [Fact]
    public async Task A_replaced_transfer_releases_the_unused_Auth_assignment()
    {
        Program.UsePoe2Endgame(Read);
        using var auth = new Poe2InventorySavesTestsOverlap();
        uint ticket = await auth.Login("Shared", 0);
        string character = auth.Ask(new() { Op = "resolve", Ticket = ticket }).Character!;
        int node = Poe2Endgame.StateOf(character)!.Runnable[0].Id;
        var old = Poe2Endgame.Activate(character, node, new(1, 65)).Map!;
        ControlInstance Assignment() => Assert.Single(auth.Ask(new() { Op = "list", Area = old.Hash, Ticket = ticket }).Instances!);
        uint discarded = 0;
        Task<ControlResponse> Send(ControlRequest request)
        {
            var response = auth.Ask(request);
            Assert.True(response.Ok, response.Error);
            if (request.Op == "transfer")
            {
                Assert.Contains(character, Assignment().Players);
                discarded = response.Ticket;
                Assert.NotNull(Poe2Endgame.Activate(character, node, new(2, 66)).Map);
            }
            else
            {
                Assert.Equal("leave", request.Op);
                Assert.Equal(discarded, request.Ticket);
            }
            return Task.FromResult(response);
        }
        var result = await Program.TransferPoe2Map(character, ticket, Poe2Endgame.TakePortal(character)!, Send);
        Assert.False(result.Ok);
        Assert.NotEqual(0u, discarded);
        Assert.Empty(Assignment().Players);
        Assert.Equal(0ul, Poe2Endgame.OpenOf(character)!.Instance);   // the new run's portals lead to no level of the old one
    }

    [Fact]
    public async Task An_old_assignment_cannot_bind_a_new_run_or_grant_its_rewards()
    {
        Program.UsePoe2Endgame(Read);
        int node = Poe2Endgame.StateOf("Exile")!.Runnable[0].Id;
        var old = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;
        var pending = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Program.TransferPoe2Map("Exile", 1, Poe2Endgame.TakePortal("Exile")!, _ => pending.Task);
        var waiting = Program.TransferPoe2Map("Exile", 2, Poe2Endgame.TakePortal("Exile")!, _ => throw new InvalidOperationException());
        var replacement = Poe2Endgame.Activate("Exile", node, new(5, 69, ItemQuantity: 30)).Map!;
        pending.SetResult(new() { Ok = true, Area = old.Hash, Seed = old.Seed, Instance = 42 });
        Assert.False((await first).Ok);
        Assert.False((await waiting).Ok);
        Assert.Null(Program.Poe2EndgameRun("test", "Exile", null, old.Hash, old.Seed, 42));
        Assert.Same(replacement, Poe2Endgame.OpenOf("Exile"));
        Assert.Equal(0ul, replacement.Instance);
    }

    [Fact]
    public async Task A_second_completion_behind_a_failed_write_is_kept_and_saved_at_the_reconnect()
    {
        Program.UsePoe2Endgame(Read);
        using var auth = new Poe2InventorySavesTestsOverlap();
        var errors = new List<string>();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sent = new List<int[]>();
        bool down = true;
        async Task<(Poe2AtlasSaves Saves, SavedAtlasPoe2? Atlas)> Connect()
        {
            uint ticket = await auth.Login("Shared", 0);
            var loaded = auth.Ask(new() { Op = "resolve", Ticket = ticket });
            return (new Poe2AtlasSaves(ticket, loaded.CharacterId!.Value, loaded.Character!, async (request, _) =>
            {
                sent.Add([.. request.Atlas!.Completed]);
                if (!down) return auth.Ask(request with { Session = loaded.Session });
                await held.Task;
                throw new IOException("temporary failure");
            }, errors.Add), loaded.Atlas);
        }
        var (saves, atlas) = await Connect();
        Assert.True(await saves.Reconnect(atlas));
        var state = Poe2Endgame.StateOf(saves.Key)!;
        int first = state.Runnable[0].Id, second = state.Runnable[1].Id;
        Assert.NotNull(state.Complete(first));
        saves.Save(Poe2Endgame.Save(state));
        Assert.NotNull(state.Complete(second));
        saves.Save(Poe2Endgame.Save(state));
        var drained = saves.Drain();
        Assert.False(drained.IsCompleted);
        held.SetResult();
        Assert.False(await drained.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(2, sent.Count);                                    // both tries of the first write, and none for the second
        Assert.Single(errors);
        Assert.Equal(new[] { 0, first, second }.Order(), state.Completed);

        down = false;
        var (again, stored) = await Connect();
        Assert.Null(stored);
        Assert.True(await again.Reconnect(stored));
        Assert.Equal(new[] { 0, first, second }.Order(), sent[^1]);
        Assert.Equal(new[] { 0, first, second }.Order(), (await Connect()).Atlas!.Completed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_a_reply_of_the_owner_with_every_completed_node_ends_the_save(bool foreign)
    {
        Program.UsePoe2Endgame(Read);
        var owner = Guid.NewGuid();
        var errors = new List<string>();
        int calls = 0;
        Func<ControlRequest, int, ControlResponse> answer = (_, _) => new();
        var saves = new Poe2AtlasSaves(1, owner, "Exile", (request, _) => Task.FromResult(answer(request, ++calls)), errors.Add);
        Assert.True(await saves.Reconnect(null));
        Assert.Equal(0, calls);
        var state = Poe2Endgame.StateOf(saves.Key)!;
        int node = state.Runnable[0].Id, extra = state.Runnable[1].Id, strange = state.Runnable[2].Id;
        Assert.NotNull(state.Complete(node));
        ControlResponse Wrong(ControlRequest r) => foreign ? new() { Ok = true, CharacterId = Guid.NewGuid(), Atlas = new(r.Atlas!.Seed, [0, node, strange]) }
            : new() { Ok = true, CharacterId = owner, Atlas = new(r.Atlas!.Seed, [0, strange]) };
        answer = (r, call) =>
        {
            if (call == 1) return Wrong(r);
            Assert.Equal([0, node], state.Completed);                     // nothing of the wrong reply
            return new() { Ok = true, CharacterId = owner, Atlas = new(r.Atlas!.Seed, [0, node, extra]) };
        };
        saves.Save(Poe2Endgame.Save(state));
        Assert.True(await saves.Drain());
        Assert.Equal(2, calls);
        Assert.Empty(errors);
        Assert.Equal(new[] { 0, node, extra }.Order(), state.Completed);

        // Two wrong ones in a row: not saved, and still nothing taken over.
        answer = (r, _) => Wrong(r) with { Atlas = new(r.Atlas!.Seed, foreign ? [.. r.Atlas.Completed, strange] : [0, strange]) };
        saves.Save(Poe2Endgame.Save(state));
        Assert.False(await saves.Drain());
        Assert.Equal((4, 1), (calls, errors.Count));
        Assert.False(state.IsCompleted(strange));
    }

    [Fact]
    public async Task A_first_transfer_that_throws_lets_the_waiting_one_ask_for_a_new_instance()
    {
        Program.UsePoe2Endgame(Read);
        int node = Poe2Endgame.StateOf("Exile")!.Runnable[0].Id;
        var map = Poe2Endgame.Activate("Exile", node, new(1, 65)).Map!;
        var pending = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<ControlRequest>();
        Task<ControlResponse> Send(ControlRequest request)
        {
            requests.Add(request);
            return requests.Count == 1 ? pending.Task : Task.FromResult(new ControlResponse { Ok = true, Area = map.Hash, Seed = map.Seed, Instance = 43 });
        }
        var first = Program.TransferPoe2Map("Exile", 1, Poe2Endgame.TakePortal("Exile")!, Send);
        var second = Program.TransferPoe2Map("Exile", 2, Poe2Endgame.TakePortal("Exile")!, Send);
        Assert.False(second.IsCompleted);
        Assert.Single(requests);
        pending.SetException(new IOException("connection lost"));
        await Assert.ThrowsAsync<IOException>(() => first);
        Assert.True((await second.WaitAsync(TimeSpan.FromSeconds(5))).Ok);
        Assert.Equal(2, requests.Count);
        Assert.Equal((true, 0ul, map.Seed, 2u), (requests[1].New, requests[1].Instance, requests[1].Seed, requests[1].Ticket));
        Assert.Equal(43ul, Poe2Endgame.OpenOf("Exile")!.Instance);
    }
}
