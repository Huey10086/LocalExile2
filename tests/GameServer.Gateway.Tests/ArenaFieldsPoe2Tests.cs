using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using GameServer.Data.Terrain;
using GameServer.Data.Terrain.Generation;
using Xunit;
using Xunit.Abstractions;

namespace GameServer.Gateway.Tests;

/// <summary>The ground under the force fields of the bosses' arenas (Program.Poe2ArenaFields.cs), and that they shut the arenas of the campaign.</summary>
[Collection("Private campaign")]
public sealed class ArenaFieldsPoe2Tests(ITestOutputHelper output, LocalBundles bundles) : IClassFixture<LocalBundles>
{
    sealed class LocalWorldTheoryAttribute : TheoryAttribute { public LocalWorldTheoryAttribute() => Skip = RealWorldPoe2Tests.SkipReason; }

    const int Side = 230;
    const string Wall = "Metadata/Effects/Environment/act1/tutorial/twilight_strand/force_wall/force_wall.ao";

    // The strip of force_wall.ao in round numbers: 40 cells by 8, for walks and shots.
    static readonly DoodadHull Strip = DoodadHull.Load(_ =>
        "version 2\nextends \"nothing\"\nHull\n{\n\tproj_tri = \"-20 -4 20 -4 20 4\"\n\tproj_tri = \"-20 -4 20 4 -20 4\"\n}\n", "door.ao")!;

    static ServerObjectPoe2 Door(int x, int y, float rotation = 0, string? model = Wall) => new(InstanceSessionPoe2.BossForceFieldDoor, x, y,
        ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"], rotation, model);

    static ServerLevelsPoe2.AreaData Level() => new("generated", [.. Enumerable.Repeat((byte)5, Side * Side)], Side, Side, [], new Dictionary<string, int>())
        { ShotCells = [.. Enumerable.Repeat((byte)5, Side * Side)] };

    [Fact]
    public void A_field_closes_the_session_s_own_grids_and_gives_them_back()
    {
        var level = Level();
        var (own, fields) = Program.Poe2ArenaFields(level, [Door(100, 100)], _ => Strip, on: true);
        var field = Assert.Single(fields);
        Assert.Equal(level.Cells!, own.Cells!);         // open until the fight
        field.Set(true, fields);
        int at = 100 * Side + 100;
        Assert.Equal((0, 0), (own.Cells![at], own.ShotCells![at]));
        Assert.False(own.Walkable!(100, 100));
        Assert.True(field.Covers(100, 100));
        Assert.False(field.Covers(100, 115));
        // The level's own grids serve the other sessions.
        Assert.All(level.Cells!, c => Assert.Equal(5, c));
        Assert.All(level.ShotCells!, c => Assert.Equal(5, c));
        field.Set(false, fields);
        Assert.Equal(level.Cells!, own.Cells!);
        Assert.Equal(level.ShotCells!, own.ShotCells!);
    }

    [Theory]
    [InlineData(0f, 0, 1)]
    [InlineData(MathF.PI / 2, -1, 0)]
    [InlineData(MathF.PI, 0, -1)]
    public void The_way_out_of_a_field_leads_across_it(float rotation, int x, int y)
    {
        var (_, fields) = Program.Poe2ArenaFields(Level(), [Door(100, 100, rotation)], _ => Strip, on: true);
        var (dx, dy) = Assert.Single(fields).Across;
        Assert.Equal((x, y), (Math.Sign(dx), Math.Sign(dy)));
        Assert.InRange(Math.Abs(dx) + Math.Abs(dy), 40, 50);
    }

    [Fact]
    public void Doors_that_overlap_stay_shut_until_the_last_is_open()
    {
        var level = Level();
        var (own, fields) = Program.Poe2ArenaFields(level, [Door(100, 100), Door(130, 100)], _ => Strip, on: true);
        foreach (var f in fields) f.Set(true, fields);
        fields[0].Set(false, fields);
        Assert.Equal(5, own.Cells![100 * Side + 90]);
        Assert.Equal(0, own.Cells![100 * Side + 115]);      // both lie there
        fields[1].Set(false, fields);
        Assert.Equal(level.Cells!, own.Cells!);
    }

    static readonly DoodadHull Stone = DoodadHull.Load(_ =>
        "version 2\nextends \"nothing\"\nHull\n{\n\tproj_tri = \"-4 -4 4 -4 4 4\"\n\tproj_tri = \"-4 -4 4 4 -4 4\"\n}\n", "stone.ao")!;

    static ServerObjectPoe2 CryptDoor(int x, int y, string model) =>
        new(Poe2SwitchDoors.CryptDoor, x, y, ["Positioned", "Transitionable", "TriggerableBlockage"], Model: model) { Shut = true };

    // G1_8 has both: the crypt's secret door opens and the field comes and goes in the grids the session reads.
    [Fact]
    public void A_field_and_a_secret_door_share_the_session_s_grids()
    {
        var level = Level();
        var (behind, objects, doors) = Program.Poe2ClosedByDoors(level, [CryptDoor(40, 40, "stone.ao"), Door(100, 100)], _ => Stone, on: true);
        var (own, fields) = Program.Poe2ArenaFields(behind, objects, _ => Strip, on: true, own: doors.Count > 0);
        var field = Assert.Single(fields);
        int stone = 40 * Side + 40, strip = 100 * Side + 100;
        Assert.Equal((0, 5), (own.Cells![stone], own.Cells![strip]));
        field.Set(true, fields);
        Assert.Equal((0, 0), (own.Cells![stone], own.Cells![strip]));
        Assert.Single(doors).Open();
        Assert.Equal((5, 0), (own.Cells![stone], own.Cells![strip]));
        field.Set(false, fields);
        Assert.Equal(level.Cells!, own.Cells!);
        Assert.Equal(level.ShotCells!, own.ShotCells!);
        Assert.All(level.Cells!, c => Assert.Equal(5, c));
    }

    [Fact]
    public void A_door_that_cannot_be_closed_here_gets_no_field()
    {
        var level = Level();
        foreach (var (door, hull, on) in new (ServerObjectPoe2, DoodadHull?, bool)[]
            { (Door(100, 100), null, true), (Door(100, 100), Strip, false), (Door(100, 100, model: null), Strip, true), (Door(100, 100) with { TypePath = "Metadata/Other" }, Strip, true) })
        {
            var (same, fields) = Program.Poe2ArenaFields(level, [door], _ => hull, on);
            Assert.Same(level, same);
            Assert.Empty(fields);
        }
    }

    [LocalWorldTheory]
    [InlineData(1u)] [InlineData(2u)] [InlineData(3u)]
    public void Dravens_field_and_the_crypts_door_leave_each_other_s_ground_alone(uint seed)
    {
        const string model = "Metadata/Terrain/Woods/GraveyardDungeons/Feature/Thick_Hidden_Door_01_door.ao";
        DoodadHull? HullOf(string m) => DoodadHull.Load(p => bundles.File(p) is { } b ? TerrainText.Decode(b) : null, m);
        var layout = ServerLevelsPoe2.From(bundles.Generate("G1_8", seed));
        var types = new Poe2ServerObjects.ObjectType[]
        {
            new(InstanceSessionPoe2.BossForceFieldDoor, ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"], Wall),
            new(Poe2SwitchDoors.CryptSwitch, ["Positioned", "BaseEvents", "Animated", "InteractionAction"]),
            new(Poe2SwitchDoors.CryptDoor, ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"], model),
        }.ToDictionary(t => t.Id);
        var (_, all) = Program.Poe2Layout("local-test", Poe2Areas.ById("G1_8")?.Hash ?? 0, 1, layout);
        var served = Poe2SwitchDoors.Served(Poe2ServerObjects.InArea([.. all, .. layout.QuestTiles.Where(q => !all.Contains(q))], types, []), new HashSet<string>());
        var (behind, sent, doors) = Program.Poe2ClosedByDoors(layout, served, HullOf, on: true);
        var (own, fields) = Program.Poe2ArenaFields(behind, sent, HullOf, on: true, own: doors.Count > 0);
        var (door, field) = (Assert.Single(doors), Assert.Single(fields));
        Assert.All(door.Cells, c => Assert.True(ReferenceEquals(c.Grid, own.Cells) || ReferenceEquals(c.Grid, own.ShotCells)));
        Assert.DoesNotContain(door.Cells, c => field.Covers(c.Cell % own.Width, c.Cell / own.Width));
        byte[] shut = [.. own.Cells!];
        field.Set(true, fields);
        Assert.NotEqual(shut, own.Cells!);
        door.Open();
        field.Set(false, fields);
        Assert.Equal(layout.Cells!, own.Cells!);
        Assert.Equal(layout.ShotCells, own.ShotCells);
    }

    /// <summary>Every boss of the campaign with such doors: with them shut no way leads from his side to where the player comes from, with them open one does.
    /// Essie and Paulius' arena is an island of its own, where the field shuts off nothing that can be walked to.</summary>
    [LocalWorldTheory]
    [InlineData("G1_6")] [InlineData("G1_7")] [InlineData("G1_8")] [InlineData("G1_9")] [InlineData("G1_13_2")]
    [InlineData("G2_7")] [InlineData("G2_9_2")]
    [InlineData("G3_5")] [InlineData("G3_7")] [InlineData("G3_11")] [InlineData("G3_12")] [InlineData("G3_14")] [InlineData("G3_17")]
    [InlineData("G4_1_2")] [InlineData("G4_2_2")] [InlineData("G4_3_1")] [InlineData("G4_7")] [InlineData("G4_8b")] [InlineData("G4_10")] [InlineData("G4_11_2")]
    [InlineData("G5_3_1")] [InlineData("G5_13")]
    public void The_fields_shut_the_arena(string area)
    {
        var table = Poe2Bosses.Load(LocalStage.Of(Poe2Bosses.DefaultPath));
        Program.UsePoe2LaterActs(bundles.Read);
        try
        {
            var layout = ServerLevelsPoe2.From(bundles.Generate(area, 1));
            var (_, objects) = Program.Poe2Layout("local-test", Poe2Areas.ById(area)?.Hash ?? 0, 1, layout);
            // As the server sends them: the level gives some a wider model of their own (force_wall_extra_width.ao, boss_door_forcefield.ao).
            var type = new Poe2ServerObjects.ObjectType(InstanceSessionPoe2.BossForceFieldDoor, ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"], Wall);
            var doors = Poe2ServerObjects.InArea(objects, new Dictionary<string, Poe2ServerObjects.ObjectType> { [type.Id] = type }, []);
            var spots = table.SpotsOf(area, layout.Bosses, objects, [.. layout.Points.Select(p => new Poe2Bosses.RoomPoint(p.Name, p.X, p.Y, p.Angle, p.Room))]);
            var bosses = table.Place(area, objects, spots, new HashSet<string>()).Where(o => table.Find(o.Type) is not null).ToList();
            var (own, fields) = Program.Poe2ArenaFields(layout, doors, m => DoodadHull.Load(p => bundles.File(p) is { } b ? TerrainText.Decode(b) : null, m), on: true);
            Assert.Equal(doors.Count, fields.Count);
            Assert.NotEmpty(fields);
            foreach (var group in fields.GroupBy(f => bosses.MinBy(b => Math.Pow(b.X - f.At.X, 2) + Math.Pow(b.Y - f.At.Y, 2))!))
            {
                var boss = group.Key;
                int from = Enumerable.Range(0, own.Cells!.Length).Where(i => own.Cells[i] != 0).MinBy(i => Math.Pow(i % own.Width - boss.X, 2) + Math.Pow(i / own.Width - boss.Y, 2));
                var seed = (from % own.Width, from / own.Width);
                int whole = fields[0].Joined(seed).Count(c => c);
                foreach (var f in group) f.Set(true, fields);
                int arena = fields[0].Joined(seed).Count(c => c);
                foreach (var f in group) f.Set(false, fields);
                output.WriteLine($"{area} {boss.Type[18..]} at ({boss.X}, {boss.Y}), ground from {seed}: {arena} cells in, {whole - arena} out");
                Assert.True(arena > 2000, $"{area}: {arena} cells round the boss");
                Assert.True(area == "G5_13" ? whole == arena : whole - arena > 5000, $"{area}: the fields part {whole - arena} cells from him");
            }
            Assert.Equal(layout.Cells!, own.Cells!);
        }
        finally { Poe2Areas.ServeLaterActs([]); }
    }
}
