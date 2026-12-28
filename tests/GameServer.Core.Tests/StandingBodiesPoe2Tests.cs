using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The objects that stand in the player's way (PORTING-POE2.md, "Bodies in the player's way"): the client stops him at his size (4)
/// and theirs, and so does the server; a flag opens a quest blocker, and one who is inside a body can leave it.</summary>
public sealed class StandingBodiesPoe2Tests
{
    static readonly string[] Plain = ["Positioned", "BaseEvents", "Animated", "InteractionAction"];

    static ServerObjectPoe2 Object(string id, Poe2QuestBlocking.Keys? body, int x = 220, int y = 200) =>
        Poe2ServerObjects.Of(new Poe2ServerObjects.ObjectType(id, Plain, "a.ao", Body: body), x, y);

    static ServerObjectPoe2 Person(int size, int x = 220, int y = 200) => Object("Metadata/NPC/Somebody", new(size), x, y);

    static ChestObjectPoe2 Chest(int body, bool destroyed = false) =>
        new("Metadata/Chests/Chest", 220, 200, ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction"])
            { BodySize = body, OpeningDestroys = destroyed };

    static InstanceSessionPoe2 World(ServerObjectPoe2[]? objects = null, ChestObjectPoe2[]? chests = null, string[]? flags = null, bool on = true,
        int[]? opened = null, IReadOnlyList<Poe2QuestBlocking.Held>? held = null, Func<int, int, bool>? walkable = null)
    {
        walkable ??= (_, _) => true;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), walkable: walkable, serverObjects: objects, chests: chests,
            openedChests: opened, questFlags: flags, heldBlockers: held) { StandingBodiesOn = on };
        session.WalkArea = new(460, 460, (x, y) => walkable(x, y) ? 255 : 0);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    static byte[] Move(int dx, int dy)
    {
        var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        InstanceProtocol.CompactInt(w, dx); InstanceProtocol.CompactInt(w, dy);
        InstanceProtocol.CompactInt(w, 0); InstanceProtocol.CompactInt(w, 0);
        return w.U8(0).ToArray();
    }

    static List<(int X, int Y)> Walked(InstanceSessionPoe2 session, int dx, int dy, double seconds = 1.5)
    {
        session.Handle(Move(dx, dy), 0);
        var cells = new List<(int X, int Y)>();
        for (double t = 0.02; t <= seconds; t += 0.02) { session.Tick(t); cells.Add(session.Walk.Cell(t)); }
        return cells;
    }

    static double Nearest(IEnumerable<(int X, int Y)> cells) => cells.Min(c => Math.Sqrt((c.X - 220) * (c.X - 220) + (c.Y - 200) * (c.Y - 200)));

    static void GoesRound(InstanceSessionPoe2 session, int size)
    {
        var cells = Walked(session, 180, 0);
        double near = Nearest(cells);
        Assert.True(near >= size + 4 && near < size + 6 && cells[^1].X > 230, $"nearest {near:0.0}, end {cells[^1]}, way {string.Join(' ', cells.Where((_, k) => k % 8 == 0))}");
    }

    static void GoesThrough(InstanceSessionPoe2 session) => Assert.Contains((220, 200), Walked(session, 180, 0));

    [Theory]
    [InlineData(ServerObjectPoe2.CheckpointPath, 2)]
    [InlineData(ServerObjectPoe2.StashPath, 3)]
    public void A_checkpoint_and_the_stash_stop_him_without_a_key_in_the_data(string id, int size) => GoesRound(World([Object(id, null)]), size);

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(10)]
    public void A_body_of_the_data_stops_him_at_its_size_and_his(int size) => GoesRound(World([Person(size)]), size);

    [Fact]
    public void Nothing_else_is_in_his_way()
    {
        GoesThrough(World([Object("Metadata/MiscellaneousObjects/Waypoint", null)]));
        GoesThrough(World(chests: [Chest(0)]));
        GoesThrough(World([Person(4)], on: false));
    }

    [Fact]
    public void In_a_lane_he_stands_before_it_and_can_go_back()
    {
        var session = World([Person(4)], walkable: (_, y) => y is >= 198 and <= 202);
        var cells = Walked(session, 180, 0);
        Assert.InRange(cells[^1].X, 208, 212);
        Assert.Equal(cells[^1], cells[^20]);
        session.Handle(Move(-180, 0), 1.5);
        session.Tick(2);
        Assert.InRange(session.Walk.Cell(2).X, 185, 197);
    }

    [Fact]
    public void A_chest_is_in_the_way_until_opening_destroys_it()
    {
        GoesRound(World(chests: [Chest(1)]), 1);
        GoesRound(World(chests: [Chest(1)], opened: [0]), 1);                      // open, it still stands
        GoesRound(World(chests: [Chest(1, destroyed: true)]), 1);
        GoesThrough(World(chests: [Chest(1, destroyed: true)], opened: [0]));
    }

    [Fact]
    public void His_flags_open_and_close_a_body()
    {
        var gate = Object("Metadata/A", new(6, Unblock: "Open"));
        GoesRound(World([gate]), 6);
        GoesThrough(World([gate], flags: ["Open"]));
        var guild = Object("Metadata/B", new(3, BlockLeague: "HaveGuild"));
        GoesThrough(World([guild]));
        GoesRound(World([guild], flags: ["HaveGuild"]), 3);
        GoesRound(World(held: [new("Metadata/C", 220, 200, new(6, Unblock: "Open"))]), 6);        // one the client makes itself
    }

    [Fact]
    public void A_shattered_crystal_lets_him_through()
    {
        var crystal = Object("Metadata/Monolith", null) with { Monolith = new([]), TransitionState = 1 };
        GoesRound(World([crystal]), 4);
        GoesThrough(World([crystal with { TransitionState = Poe2EssencePrisons.Shattered }]));
    }

    /// <summary>A monster on its way to him goes round what stands between them, as near as the two bodies let it, and gets to him.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(4, true)]
    [InlineData(10, true)]
    [InlineData(4, false)]
    public void A_monster_goes_round_it_too(int size, bool on)
    {
        const string Id = "Metadata/Monsters/Test/Hound";
        var hound = new Poe2Monsters.Variety(Id, 1736, [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 1000, MaximumAttackDistance: 7, MovementSpeed: 40, MaxAgroRange: 200, ObjectSize: 3);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1_000_000,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), walkable: (_, _) => true, serverObjects: [Person(size, 230, 200)], random: new Random(1),
            monsters: [new(Id, 1736, 2, new MonsterObjectPoe2(260, 200, 100_000, MonsterObjectPoe2.BaseComponents), hound, null, new Poe2Monsters.Attack(1, 1, 1000, 7, 21391, 26777))])
            { StandingBodiesOn = on };
        session.WalkArea = new(460, 460, (_, _) => 255);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        double near = double.MaxValue, end = 0;
        for (double t = 0.02; t <= 5; t += 0.02)
        {
            session.Tick(t);
            var p = session.MonsterPosition(0, t);
            near = Math.Min(near, Math.Sqrt(Math.Pow(p.X - 230, 2) + Math.Pow(p.Y - 200, 2)));
            end = Math.Sqrt(Math.Pow(p.X - 200, 2) + Math.Pow(p.Y - 200, 2));
        }
        Assert.True(end < 16, $"ends {end:0.0} from him, nearest {near:0.0}");
        Assert.True(on ? near >= size + 3 - 1 : near < 3, $"nearest {near:0.0}");
    }

    public static TheoryData<int, int, int> Inside()
    {
        var data = new TheoryData<int, int, int>();
        foreach (int size in new[] { 1, 2, 4, 10 })
            foreach (var (x, y) in new[] { (0, 0), (2, 1), (-3, 0), (0, size + 2) }) data.Add(size, x, y);
        return data;
    }

    [Theory]
    [MemberData(nameof(Inside))]
    public void One_who_stands_inside_can_leave_by_every_direction_and_by_a_click(int size, int x, int y)
    {
        for (int k = 0; k < 8; k++)
        {
            double angle = k * Math.PI / 4;
            var (dx, dy) = ((int)Math.Round(180 * Math.Cos(angle)), (int)Math.Round(180 * Math.Sin(angle)));
            var held = World([Person(size, 200 + x, 200 + y)]);
            var end = Walked(held, dx, dy, 1)[^1];
            Assert.True(Math.Max(Math.Abs(end.X - 200), Math.Abs(end.Y - 200)) >= 15, $"direction {k}: {end}");
            var click = World([Person(size, 200 + x, 200 + y)]);
            typeof(InstanceSessionPoe2).GetMethod("ClickMove", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(click, [dx / 9, dy / 9, 0.0, false]);
            for (double t = 0.02; t <= 1.5; t += 0.02) click.Tick(t);
            end = click.Walk.Cell(1.5);
            Assert.True(Math.Max(Math.Abs(end.X - 200), Math.Abs(end.Y - 200)) >= 13, $"click {k}: {end}");
        }
    }

    [Fact]
    public void One_who_stands_inside_a_checkpoint_can_leave()
    {
        for (int k = 0; k < 8; k++)
        {
            double angle = k * Math.PI / 4;
            var end = Walked(World([Object(ServerObjectPoe2.CheckpointPath, null, 200, 200)]), (int)Math.Round(180 * Math.Cos(angle)), (int)Math.Round(180 * Math.Sin(angle)), 1)[^1];
            Assert.True(Math.Max(Math.Abs(end.X - 200), Math.Abs(end.Y - 200)) >= 15, $"direction {k}: {end}");
        }
    }

    [Fact]
    public void The_types_of_the_data_have_the_clients_sizes()
    {
        string file = PresetWorldPoe2.Table("server-objects.json");
        if (!File.Exists(file)) return;
        var types = Poe2ServerObjects.Load(file);
        if (types.Values.All(t => t.Body is null)) return;                         // written before the key
        Assert.Equal(3, types[ServerObjectPoe2.StashPath].Body!.Size);
        Assert.Equal(2, types[ServerObjectPoe2.CheckpointPath].Body!.Size);
        Assert.Null(types["Metadata/MiscellaneousObjects/Waypoint"].Body);
        Assert.Null(types["Metadata/MiscellaneousObjects/HealingWell"].Body);
    }
}
