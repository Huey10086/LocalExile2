using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using GameServer.Data.Terrain;
using GameServer.Data.Terrain.Generation;
using Xunit;
using Xunit.Abstractions;
using Cell = (int X, int Y);

namespace GameServer.Gateway.Tests;

/// <summary>An object the server sends closes the ground by its model's shape, as in the client (PORTING-POE2.md, "A clip that moves its
/// monster"): everybody walks on that one grid, and shots keep theirs.</summary>
public sealed class SentHullsPoe2Tests
{
    const string Plinth = "Metadata/Test/Plinth";
    const int Side = 460;

    // A plinth of eight cells a side; "proj" shapes only when asked for.
    static ObjectHull At(int x, int y, string shape = "walk_tri") => new(Plinth, DoodadHull.Load(_ =>
        $"version 2\nextends \"nothing\"\nHull\n{{\n\t{shape} = \"-4 -4 4 -4 4 4\"\n\t{shape} = \"-4 -4 4 4 -4 4\"\n}}\n", "plinth.ao")!, new PlacedDoodad("plinth.ao", x, y, 0));

    static ServerLevelsPoe2.AreaData Area(params ObjectHull[] hulls) =>
        new("generated", [.. Enumerable.Repeat((byte)5, Side * Side)], Side, Side, [], new Dictionary<string, int>())
        { ShotCells = [.. Enumerable.Repeat((byte)5, Side * Side)], Hulls = hulls };

    static ServerObjectPoe2 Sent(int x, int y) => new(Plinth, x, y, ["Positioned"]);

    [Fact]
    public void Only_what_is_sent_closes_the_ground_and_only_on_its_own_layer()
    {
        var level = Area(At(212, 200), At(300, 200), At(212, 300, "proj_tri"));
        var closed = level.ClosedBy([Sent(212, 200), Sent(212, 300)]);
        byte Walk(int x, int y) => closed.Cells![y * Side + x];
        byte Shot(int x, int y) => closed.ShotCells![y * Side + x];

        Assert.Equal((0, 5), (Walk(212, 200), Shot(212, 200)));     // a shot flies over it
        Assert.Equal((0, 0), (Walk(212, 300), Shot(212, 300)));     // what stops a shot stops a walk
        Assert.Equal((5, 5), (Walk(300, 200), Shot(300, 200)));     // not sent
        Assert.Equal(2, Walk(212 - 6, 200));                        // two cells before its edge: nobody wider comes nearer
        Assert.All(level.Cells!, c => Assert.Equal(5, c));          // the level's own grid serves other instances
        Assert.Same(level, level.ClosedBy([Sent(100, 100)]));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("1", true)]
    [InlineData("0", false)]
    [InlineData("G5_11", false)]
    [InlineData("G5_11, G1_15", true)]
    public void It_is_on_everywhere_unless_switched_off(string? setting, bool on)
    {
        var level = Area(At(212, 200));
        Assert.Equal(on, level != Program.Poe2ClosedBySent("test", "G1_15", level, [Sent(212, 200)], setting));
    }

    // The client's rule for a chest type: opening leaves a tomb standing and breaks a boulder.
    [Fact]
    public void A_chest_that_stays_closes_the_ground_and_one_that_breaks_does_not()
    {
        Poe2Chests.ChestType Type(string id, bool closes) => new(id, ["Positioned", "Chest"], "plinth.ao", ClosesGround: closes);
        var table = Poe2Chests.Parse([Type("Metadata/Test/Tomb", true), Type("Metadata/Test/Boulder", false)], []);
        var level = Area() with
        {
            Points = [new("Metadata/Test/Tomb", 212, 200, 0, "room.arm"), new("Metadata/Test/Boulder", 300, 200, 0, "room.arm")],
        };
        var hull = At(0, 0).Hull;
        ServerLevelsPoe2.AreaData Closed(ServerLevelsPoe2.AreaData from, string? setting = null, bool on = true) => Program.Poe2ClosedByChests("test", "G2_4_3", from,
            Program.Poe2StandingChests([], from, table, on, quests: false), table, _ => hull, setting);

        var closed = Closed(level);
        Assert.Equal((0, 5), (closed.Cells![200 * Side + 212], closed.ShotCells![200 * Side + 212]));
        Assert.Equal(5, closed.Cells[200 * Side + 300]);
        Assert.Same(level, Closed(level, "0"));
        Assert.Same(level, Closed(level, on: false));                          // chests that are not sent
        var capture = level with { Source = "capture" };
        Assert.Same(capture, Closed(capture));                                 // the client's own grid already
    }

    // Game_POE2_STRONGBOX_WALLS: the ground under a box, and the client told of it.
    [Fact]
    public void A_strongbox_is_a_wall_for_the_walk_only_and_only_with_its_switch()
    {
        const string box = "Metadata/Test/Strongbox";
        var table = Poe2Chests.Parse([new(box, ["Positioned", "Chest", "TriggerableBlockage"], "plinth.ao")], []);
        var kind = new Poe2Strongboxes.Kind(box, "Test", 1, 5, 1, 100, 3, 5, [], [new("Packs", 1, 1, 0, [], [new("number_of_packs_to_summon", 3, 5)], [])]);
        var placed = new Poe2Strongboxes.Placed(0, kind, 212, 200, 0, [], new Dictionary<string, int>(), "", [], 0);
        var level = Area();
        var hull = At(0, 0).Hull;

        var closed = Program.Poe2ClosedByStrongboxes(level, [placed], table, _ => hull, on: true);
        Assert.Equal((0, 5), (closed.Cells![200 * Side + 212], closed.ShotCells![200 * Side + 212]));
        Assert.Equal(5, closed.Cells[200 * Side + 230]);
        Assert.Same(level, Program.Poe2ClosedByStrongboxes(level, [placed], table, _ => hull, on: false));
        Assert.Same(level, Program.Poe2ClosedByStrongboxes(level, [placed], table, _ => null, on: true));   // a model without a hull

        var sent = Poe2Strongboxes.ObjectOf(placed, table)!;
        Assert.False(sent.Blocking);
        // u8 1 and an empty list of sections in place of u8 0.
        Assert.Equal(sent.Blob().Length + 1, (sent with { Blocking = true }).Blob().Length);
    }

    // What the server places itself: the rule reads the type's and the model's texts; a shrine's model is the client's own choice.
    [Fact]
    public void What_the_server_places_itself_closes_by_the_same_rule()
    {
        const string hull = "version 2\nextends \"nothing\"\nHull\n{\n\tproj_circle = \"0 0 6.00003\"\n}\n", type = "version 2\nextends \"nothing\"\n\nPositioned\n{\n\t";
        var texts = new Dictionary<string, string>
        {
            [Poe2Shrines.ObjectPath + ".ot"] = type + "object_size = 7\n\tstatic = true\n}\n", [Poe2Shrines.ClientModel] = hull, ["round.ao"] = hull,
            ["Body.ot"] = type + "object_size = 4\n\tblocking = true\n}\n", ["Door.ot"] = type + "static = true\n}\n\nTriggerableBlockage\n{\n}\n",
        };
        ObjectHull? Closing(ServerObjectPoe2 o) => ServerLevelsPoe2.ClosingOf(o, texts.GetValueOrDefault);
        ServerObjectPoe2 Placed(string path, int x, int y) => new(path, x, y, ["Positioned"], Model: "round.ao");
        ServerObjectPoe2[] sent = [new(Poe2Shrines.ObjectPath, 212, 200, ["Positioned"], Model: "other.ao"), Placed("Body", 300, 200), Placed("Door", 212, 300)];
        var level = Area();

        foreach (var from in new[] { level, level with { Source = "capture" } })
        {
            var closed = Program.Poe2ClosedByPlaced("test", "MapOverlook", from, sent, Closing, null);
            Assert.Equal(Disc((212, 200)), Shut(from, closed));
            Assert.Equal(0, closed.ShotCells![200 * Side + 212]);
        }
        Assert.Same(level, Program.Poe2ClosedByPlaced("test", "MapOverlook", level, sent, Closing, "0"));
        Assert.Same(level, Program.Poe2ClosedByPlaced("test", "MapOverlook", level, sent[1..], Closing, null));
    }

    // The 113 cells the client closes under a shrine.
    internal static HashSet<Cell> Disc(params Cell[] shrines) => [.. shrines.SelectMany(s => Enumerable.Range(-6, 13).SelectMany(x => Enumerable.Range(-6, 13).Select(y => (x, y)))
        .Where(d => d.x * d.x + d.y * d.y <= 36).Select(d => (s.X + d.x, s.Y + d.y)))];

    internal static HashSet<Cell> Shut(ServerLevelsPoe2.AreaData before, ServerLevelsPoe2.AreaData after) =>
        [.. Enumerable.Range(0, before.Cells!.Length).Where(i => before.Cells[i] != 0 && after.Cells![i] == 0).Select(i => (i % before.Width, i / before.Width))];

    // The client keeps an angle below a full turn. As a float a full turn has a sine: the corners at 5 were cut to 4.
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(2)]
    public void A_full_turn_lays_a_hull_as_no_turn_does(int turns)
    {
        var hull = DoodadHull.Load(_ => "version 2\nextends \"nothing\"\nHull\n{\n\twalk_tri = \"-5 5 5 -5 -5 -5\"\n\twalk_tri = \"5 -5 -5 5 5 5\"\n}\n", "table.ao")!;
        byte[] Laid(float angle)
        {
            byte[] cells = [.. Enumerable.Repeat((byte)5, 60 * 60)];
            Walkability.Close(new("table", hull, new PlacedDoodad("table.ao", 30, 30, angle, 1, true)), cells, null, 60, 60);
            return cells;
        }
        var straight = Laid(0);
        Assert.Contains((byte)0, straight);
        Assert.Equal(straight, Laid(turns * 2 * MathF.PI));
    }

    // The player walks east from (200, 200); the plinth stands at (212, 200).
    [Fact]
    public void The_player_goes_round_a_plinth_and_not_through_it()
    {
        List<Cell> Walked(ServerLevelsPoe2.AreaData area)
        {
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100), walkSpeed: 36.7, walkable: area.Walkable)
            { SearchesRoundWalls = true, WalkArea = Poe2Pathfinder.Area.FromGrid(area.Cells!, Side, Side) };
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
            foreach (int part in new[] { 180, 0, 0, 0 }) InstanceProtocol.CompactInt(w, part);
            session.Handle(w.U8(0).ToArray(), 0);
            var cells = new List<Cell>();
            for (double t = 0.02; t <= 1.5; t += 0.02) { session.Tick(t); cells.Add(session.Walk.Cell(t)); }
            return cells;
        }
        var level = Area(At(212, 200));
        var closed = level.ClosedBy([Sent(212, 200)]);
        Assert.Contains(Walked(level), c => Math.Abs(c.X - 212) < 4 && Math.Abs(c.Y - 200) < 4);   // as it was: through it
        var round = Walked(closed);
        Assert.All(round, c => Assert.True(closed.Walkable!(c.X, c.Y), $"{c} is in the plinth"));
        Assert.True(round[^1].X > 230, $"{round[^1]}");
    }
}

/// <summary>The four plinths of the High Templar's Estate on its generated levels.</summary>
[Collection("Private campaign")]
public sealed class SentHullsEstatePoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }
    sealed class LocalWorldFactAttribute : FactAttribute { public LocalWorldFactAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    // The lab's six starts of 2026-12-27 where Siro attacked from where he stood though our projectile grid was closed on the way: the
    // client's is open there. Two of the plain walls between the rooms stay shut.
    [LocalWorldTheory]
    [InlineData(851, 779, 870, 786, true)]
    [InlineData(796, 783, 815, 787, true)]
    [InlineData(809, 597, 829, 612, true)]
    [InlineData(809, 597, 787, 596, true)]
    [InlineData(796, 657, 812, 650, true)]
    [InlineData(794, 657, 812, 650, true)]
    [InlineData(808, 630, 808, 654, false)]
    [InlineData(860, 630, 860, 654, false)]
    public void A_shot_passes_over_what_only_stops_a_walk(int fromX, int fromY, int toX, int toY, bool clear) =>
        ShotLine("G5_11", fromX, fromY, toX, toY, clear);

    // The client's own projectile map, recorded in each of these areas (lab, 2026-12-27, seed 1): over fallen trunks, graves, wagons,
    // tents, ant hills and an oil bath it is open, where the walk shapes used to close ours; what has a projectile shape stays shut.
    [LocalWorldTheory]
    [InlineData("G1_4", 1164, 513, 1164, 537, true)]
    [InlineData("G1_4", 1256, 565, 1256, 589, false)]
    [InlineData("G1_7", 908, 1260, 932, 1260, true)]
    [InlineData("G1_7", 976, 1264, 1000, 1264, false)]
    [InlineData("G2_1", 562, 2096, 562, 2120, true)]
    [InlineData("G2_3", 792, 4073, 816, 4073, true)]
    [InlineData("G3_3", 1286, 2124, 1286, 2148, true)]
    [InlineData("G3_3", 1346, 2080, 1370, 2080, false)]
    [InlineData("MapSlick", 400, 979, 424, 979, true)]
    public void A_shot_passes_over_low_things_in_every_area(string area, int fromX, int fromY, int toX, int toY, bool clear) =>
        ShotLine(area, fromX, fromY, toX, toY, clear);

    void ShotLine(string area, int fromX, int fromY, int toX, int toY, bool clear)
    {
        var level = bundles.Generate(area, 1);
        Assert.True(level.ShotShapes);
        bool open = true;
        int far = Math.Max(Math.Abs(toX - fromX), Math.Abs(toY - fromY));
        for (int k = 0; k <= far; k++)
            open &= level.Projectile![(fromY + (int)Math.Round((toY - fromY) * k / (double)far)) * level.Width + fromX + (int)Math.Round((toX - fromX) * k / (double)far)] > 0;
        Assert.Equal(clear, open);
    }

    // The client's own whole map of G2_4_3 (lab, 2026-12-27, seed 1): 4562625 cells on each layer, none differs from
    // ours with these rules. The tombs that opening leaves standing close it; the level's own cell is one beside a table at a full turn.
    [LocalWorldFact]
    public void The_tombs_of_Keth_close_their_ground_as_in_the_client()
    {
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            var level = ServerLevelsPoe2.From(bundles.Generate("G2_4_3", 1));
            Assert.Equal((1, 2, 3), (level.Cells![188 * level.Width + 925], level.Cells[188 * level.Width + 926], level.Cells[188 * level.Width + 927]));
            // Which types stay a wall is chests.py's to say; the tombs do, whatever chests.json is installed.
            var file = Poe2Chests.Load(LocalStage.Of(Poe2Chests.DefaultPath));
            var table = Poe2Chests.Parse(file.Types.Values.Select(t => t with { ClosesGround = t.Id.StartsWith("Metadata/Chests/Keth_0", StringComparison.Ordinal) }), file.Clusters.Values);
            var (_, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById("G2_4_3")!.Hash, 1, level);
            var closed = Program.Poe2ClosedByChests("local-test", "G2_4_3", level, Program.Poe2StandingChests(objects, level, table, true, true), table,
                m => DoodadHull.Load(p => bundles.Read(p) is { } b ? GameServer.Data.Terrain.TerrainText.Decode(b) : null, m), null);
            Assert.Equal((10698, 3663, 343, 155), (level.Cells.Zip(closed.Cells!).Count(c => c.First != c.Second), level.Cells.Zip(closed.Cells!).Count(c => c.First != 0 && c.Second == 0),
                level.ShotCells!.Zip(closed.ShotCells!).Count(c => c.First != c.Second), level.ShotCells!.Zip(closed.ShotCells!).Count(c => c.First != 0 && c.Second == 0)));
        }
        finally { Poe2Areas.ServeLaterActs([]); (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false); }
    }

    // The areas whose ground the closing chests change (seeds 1 and 2): each of them can still be opened from ground a player walks to, and nothing else
    // the server places at a fixed cell stands in one of them.
    static readonly string[] Walls = ["Keth_0", "KethLowerTempleDistrictReward", "Stocks01", "Impalement0", "Witchstake01", "HangSaw01", "VaalSarcophagus",
        "ArmoryLandmarkWeaponRack", "DominusWardrobe", "AmbushLandmarkChest", "SarcophagusLandmarkChest_", "OriathBlightSarcophagus_0", "UniqueVaultGoldChest_01"];

    // Server-only markers this server does nothing with yet, at a closing chest or in the two recesses behind the coffin of G5_8_1, which it shuts
    // off (224 and 272 cells): whoever builds that ambush has to bring its skeletons out from there. Take the name out of this list then.
    static readonly string[] NotBuilt = ["SkeletonAmbushSpawner", "AmbushDetectorChestRoom", "SecretRoomMinimapIconBeetle"];

    [LocalWorldTheory]
    [InlineData("G1_13_2")]
    [InlineData("G2_4_2")]
    [InlineData("G2_4_3")]
    [InlineData("G3_4")]
    [InlineData("G4_5_1")]
    [InlineData("G5_11")]
    [InlineData("G5_8_1")]
    [InlineData("G5_8_2")]
    [InlineData("MapChannel")]
    [InlineData("MapHideoutShrine_Claimable")]
    [InlineData("MapMausoleum")]
    [InlineData("MapUniqueVault")]
    public void A_closed_chest_still_opens_and_shuts_nothing_in(string id)
    {
        Program.UsePoe2LaterActs(bundles.Read);
        Program.UsePoe2Endgame(bundles.Read);
        try
        {
            var file = Poe2Chests.Load(LocalStage.Of(Poe2Chests.DefaultPath));
            var table = Poe2Chests.Parse(file.Types.Values.Select(t => t with { ClosesGround = Walls.Any(t.Id.Split('/')[^1].StartsWith) }), file.Clusters.Values);
            for (uint seed = 1; seed <= 2; seed++)
            {
                var level = ServerLevelsPoe2.From(bundles.Generate(id, seed));
                var (exits, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById(id)!.Hash, seed, level);
                var chests = Program.Poe2StandingChests(objects, level, table, true, true);
                var closed = Program.Poe2ClosedByChests("local-test", id, level, chests, table,
                    m => DoodadHull.Load(p => bundles.Read(p) is { } b ? GameServer.Data.Terrain.TerrainText.Decode(b) : null, m), null);
                Assert.NotSame(level, closed);
                int width = level.Width;
                // The ground in pieces large enough to walk about in; the ways within an area join them.
                HashSet<int> Ground(byte[] cells)
                {
                    var (seen, large) = (new HashSet<int>(), new HashSet<int>());
                    for (int i = 0; i < cells.Length; i++)
                    {
                        if (cells[i] == 0 || i % width % 9 != 4 || i / width % 9 != 4 || seen.Contains(i)) continue;
                        var part = Joined(j => cells[j] > 0, width, level.Height, i);
                        seen.UnionWith(part);
                        if (part.Count > 2000) large.UnionWith(part);
                    }
                    return large;
                }
                HashSet<int> before = Ground(level.Cells!), after = Ground(closed.Cells!);
                bool Opens(HashSet<int> from, ChestObjectPoe2 c) => Enumerable.Range(-40, 81).Any(dy => Enumerable.Range(-40, 81).Any(dx => c.GridX + dx is var x and >= 0 && x < width
                    && from.Contains((c.GridY + dy) * width + x) && Poe2ClientReach.InRange((x, c.GridY + dy), (c.GridX, c.GridY), 0, Poe2ClientReach.InteractionMaximum(c.ObjectSize),
                        Poe2ClientReach.Player, Poe2ClientReach.Body.Monster(c.ObjectSize), needsLineOfSight: false)));
                var walls = Poe2Chests.ClosingGround(chests, table).ToList();
                var faults = walls.Where(c => Opens(before, c) && !Opens(after, c)).Select(c => $"{c.TypePath} ({c.GridX}, {c.GridY}) out of reach").ToList();
                bool Shut(int x, int y) => x >= 0 && y >= 0 && x < width && y < level.Height && before.Contains(y * width + x) && !after.Contains(y * width + x);
                faults.AddRange(exits.Where(e => Shut(e.GridX, e.GridY)).Select(e => $"exit ({e.GridX}, {e.GridY}) shut in"));
                faults.AddRange(objects.Select(o => (o.Type, o.X, o.Y)).Concat(level.Points.Select(p => (Type: p.Name, p.X, p.Y)))
                    .Where(o => o.Type.Length > 0 && !NotBuilt.Contains(o.Type.Split('/')[^1]) && Shut(o.X, o.Y) && !walls.Any(c => c.GridX == o.X && c.GridY == o.Y)).Select(o => $"{o.Type} ({o.X}, {o.Y}) shut in"));
                output.WriteLine($"{id} seed {seed}: {walls.Count} chests, {walls.Count(c => !Opens(before, c))} out of reach before too; {string.Join("; ", faults)}");
                Assert.True(faults.Count == 0, $"{id} seed {seed}: {string.Join("; ", faults)}");
            }
        }
        finally
        {
            Poe2Areas.ServeLaterActs([]);
            Poe2Areas.ServeEndgame([]);
            Poe2Endgame.Reset();
            (Poe2Endgame.Rules, Poe2Endgame.Enabled, Poe2Travel.Current, Poe2Travel.Enabled) = (null, false, null, false);
        }
    }

    static HashSet<int> Joined(Func<int, bool> open, int width, int height, int from)
    {
        var seen = new HashSet<int> { from };
        var next = new Queue<int>(seen);
        while (next.TryDequeue(out int at))
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (at % width + dx is var x and >= 0 && x < width && at / width + dy is var y and >= 0 && y < height && open(y * width + x) && seen.Add(y * width + x))
                    next.Enqueue(y * width + x);
        return seen;
    }

    [LocalWorldTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_plinths_close_their_ground_and_shut_nobody_in(uint seed)
    {
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            var area = Poe2Areas.ById("G5_11")!;
            var level = ServerLevelsPoe2.From(bundles.Generate("G5_11", seed));
            var (exits, objects) = Program.Poe2Layout("local-test", area.Hash, seed, level);
            var plinths = objects.Where(o => Enumerable.Range(1, 4).Any(n => o.Type == Poe2QuestObjects.Plinth(n))).ToList();
            Assert.Equal(4, plinths.Count);
            // Not the fireplace: it has a TriggerableBlockage, and this server does not send it.
            Assert.DoesNotContain(level.Hulls, h => h.Type.EndsWith("/SmashingFireplace", StringComparison.Ordinal));

            var closed = Program.Poe2ClosedBySent("local-test", "G5_11", level, [.. objects.Select(o => new ServerObjectPoe2(o.Type, o.X, o.Y, ["Positioned"])).Where(o => plinths.Any(p => p.Type == o.TypePath))]);
            int width = level.Width, changed = 0, shut = 0;
            for (int i = 0; i < level.Cells!.Length; i++)
            {
                if (level.Cells[i] == closed.Cells![i]) continue;
                changed++;
                if (closed.Cells[i] == 0) shut++;
                Assert.Contains(plinths, p => Math.Abs(p.X - i % width) <= 10 && Math.Abs(p.Y - i / width) <= 10);
            }
            output.WriteLine($"seed {seed}: plinths {string.Join(", ", plinths.Select(p => $"({p.X}, {p.Y})"))}, {changed} cells changed, {shut} shut");
            Assert.All(plinths, p => Assert.False(closed.Walkable!(p.X, p.Y)));
            Assert.Equal(level.ShotCells!, closed.ShotCells!);
            if (seed == 1) Assert.True((changed, shut) == (484, 253), $"{changed} changed, {shut} shut");   // the client's own grid in the lab's three fights of 2026-12-27

            // Whoever came from the way in to a cell before still does, unless the plinth stands on it.
            var into = InstanceSessionPoe2.ExitTrigger(exits[0].GridX, exits[0].GridY, level.Walkable!);
            int start = into.Y * width + into.X;
            var before = Joined(i => level.Cells[i] > 0, width, level.Height, start);
            var after = Joined(i => closed.Cells![i] > 0, width, level.Height, start);
            Assert.True(before.Count > 10000, $"{before.Count} cells from {into}");
            var cut = before.Where(i => closed.Cells![i] > 0 && !after.Contains(i)).ToList();
            Assert.True(cut.Count == 0, $"{cut.Count} cells cut off, one at ({cut.FirstOrDefault() % width}, {cut.FirstOrDefault() / width})");

            // The boss, who needs five open cells about him, from his place.
            var boss = level.Points.First(p => p.Name.StartsWith("mapboss", StringComparison.OrdinalIgnoreCase));
            int his = boss.Y * width + boss.X;
            var wide = Joined(i => level.Cells[i] >= 5, width, level.Height, his);
            var stillWide = Joined(i => closed.Cells![i] >= 5, width, level.Height, his);
            int lost = wide.Count(i => closed.Cells![i] >= 5 && !stillWide.Contains(i));
            output.WriteLine($"boss ({boss.X}, {boss.Y}): {wide.Count} cells, then {stillWide.Count}, {lost} cut off; exits {string.Join(", ", exits.Select(e => $"({e.GridX}, {e.GridY})"))}");
            Assert.InRange(lost, 0, 60);

            // Each plinth can still be used: there is reached ground within an interaction's range of it.
            foreach (var p in plinths)
                Assert.Contains(after, i => Math.Pow(i % width - p.X, 2) + Math.Pow(i / width - p.Y, 2) <= Math.Pow(Poe2ClientReach.InteractionMaximum(1) - 1, 2));
        }
        finally { Poe2Areas.ServeLaterActs([]); (Poe2Travel.Current, Poe2Travel.Enabled) = (null, false); }
    }

    // The client's own walk map (lab, 2026-12-27, MapOverlook seed 2, in two sessions with a shrine at another place each): 113 cells closed under
    // the shrine that ours left open, and nothing else. The crystal of an essence closes none.
    [LocalWorldTheory]
    [InlineData(1716, 752)]
    [InlineData(1245, 931)]
    public void A_shrine_closes_the_cells_the_client_closes(int x, int y)
    {
        var level = ServerLevelsPoe2.From(bundles.Generate("MapOverlook", 2));
        string? Text(string path) => bundles.Read(path) is { } bytes ? TerrainText.Decode(bytes) : null;
        ServerObjectPoe2[] sent = [new(Poe2EssencePrisons.ObjectPath, x + 40, y, ["Positioned"], Model: "Metadata/MiscellaneousObjects/Monolith.ao"),
            new(Poe2Shrines.ObjectPath, x, y, ["Positioned"], Model: "Metadata/Shrines/CultureShrines/General_shrine.ao")];
        var closed = Program.Poe2ClosedByPlaced("local-test", "MapOverlook", level, sent, o => ServerLevelsPoe2.ClosingOf(o, Text), null);
        var shut = SentHullsPoe2Tests.Shut(level, closed);
        Assert.Equal(113, shut.Count);
        Assert.Equal(SentHullsPoe2Tests.Disc((x, y)), shut);
        // Used from beside it.
        Assert.Contains(Enumerable.Range(7, 20), d => closed.Walkable!(x + d, y) && d < Poe2ClientReach.InteractionMaximum(7));
    }

    // Every area where something the server can send closes ground. In the client it does so already; the server must not lose anything by it:
    // what could be used from the main ground still can, no way out and no boss's place is cut off, and what the shape and a wall behind
    // it shut in stays a chink with nothing in it.
    [LocalWorldTheory]
    [InlineData("G1_town")]
    [InlineData("G2_3")]
    [InlineData("G2_10_2")]
    [InlineData("G2_town")]
    [InlineData("G3_2_2")]
    [InlineData("G3_6_1")]
    [InlineData("G3_9")]
    [InlineData("G3_11")]
    [InlineData("G3_16")]
    [InlineData("G3_town")]
    [InlineData("G4_1_2")]
    [InlineData("G4_4_1")]
    [InlineData("G4_4_2")]
    [InlineData("G4_7")]
    [InlineData("G4_town")]
    [InlineData("G5_1")]
    [InlineData("G5_8_1")]
    [InlineData("G5_13")]
    [InlineData("G6_2")]
    [InlineData("G6_3")]
    [InlineData("G6_4")]
    [InlineData("G_Endgame_Town")]
    public void What_closes_ground_keeps_everything_in_reach(string id)
    {
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            var types = Poe2Benches.With(Poe2QuestObjects.Merge(
                Poe2ServerObjects.WithLater(Poe2ServerObjects.Load(LocalStage.Of(Poe2ServerObjects.DefaultPath)),
                    Poe2ServerObjects.LoadLater(LocalStage.Of(Poe2ServerObjects.LaterPath)), false, []), Poe2QuestObjects.Load(LocalStage.Of(Poe2QuestObjects.DefaultPath))));
            for (uint seed = 1; seed <= 2; seed++)
            {
                var level = ServerLevelsPoe2.From(bundles.Generate(id, seed));
                var (exits, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById(id)?.Hash ?? 0, seed, level);
                var placed = level.Hulls.Select(h => new Poe2Areas.PlacedObject(h.Type, null, null, h.At.X, h.At.Y, 0)).Concat(objects).DistinctBy(o => (o.Type, o.X, o.Y)).ToList();
                var sent = Poe2ServerObjects.InArea(placed, types, []);
                var closed = Program.Poe2ClosedBySent("local-test", id, level, sent, null);
                Assert.NotSame(level, closed);
                int width = level.Width;
                HashSet<int> Main(byte[] cells) => Enumerable.Range(0, cells.Length).Where(i => cells[i] > 0 && i % width % 9 == 4 && i / width % 9 == 4)
                    .Aggregate((Seen: new HashSet<int>(), Best: new HashSet<int>()), (s, i) =>
                    {
                        if (s.Seen.Contains(i)) return s;
                        var part = Joined(j => cells[j] > 0, width, level.Height, i);
                        s.Seen.UnionWith(part);
                        return (s.Seen, part.Count > s.Best.Count ? part : s.Best);
                    }).Best;
                HashSet<int> before = Main(level.Cells!), after = Main(closed.Cells!);
                var faults = new List<string>();
                var cut = before.Where(i => closed.Cells![i] > 0 && !after.Contains(i)).ToHashSet();
                if (cut.Count > 100) faults.Add($"{cut.Count} cells cut off");
                foreach (var o in objects.Where(o => cut.Contains(o.Y * width + o.X))) faults.Add($"{o.Type} ({o.X}, {o.Y}) shut in");
                foreach (var p in level.Points.Where(p => cut.Contains(p.Y * width + p.X))) faults.Add($"point {p.Name} ({p.X}, {p.Y}) shut in");
                foreach (var e in exits)
                {
                    var (was, now) = (InstanceSessionPoe2.ExitTrigger(e.GridX, e.GridY, level.Walkable!), InstanceSessionPoe2.ExitTrigger(e.GridX, e.GridY, closed.Walkable!));
                    if (before.Contains(was.Y * width + was.X) && !after.Contains(now.Y * width + now.X)) faults.Add($"exit ({e.GridX}, {e.GridY}) cut off");
                }
                foreach (var o in sent)
                {
                    bool Used(HashSet<int> from) => from.Any(i => Math.Abs(i % width - o.GridX) < 90 && Math.Abs(i / width - o.GridY) < 90 &&
                        Poe2ClientReach.InRange((i % width, i / width), (o.GridX, o.GridY), 0, Poe2ClientReach.InteractionMaximum(o.InteractionSize, o.InteractionDistance),
                            Poe2ClientReach.Player, Poe2ClientReach.Body.Monster(o.InteractionSize), needsLineOfSight: false));
                    if (Used(before) && !Used(after)) faults.Add($"{o.TypePath} ({o.GridX}, {o.GridY}) out of reach, size {o.InteractionSize}, distance {o.InteractionDistance}");
                }
                string text = $"{id} seed {seed}: {level.Cells!.Zip(closed.Cells!).Count(c => c.First > 0 && c.Second == 0)} cells shut, {cut.Count} cut off; {string.Join("; ", faults)}";
                output.WriteLine(text);
                Assert.True(faults.Count == 0, text);
            }
        }
        finally { Poe2Areas.ServeLaterActs([]); }
    }
}
