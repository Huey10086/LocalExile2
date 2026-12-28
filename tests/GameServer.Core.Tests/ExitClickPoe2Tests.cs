using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A click on an exit's label (PORTING-POE2.md, "The walk to a clicked object").</summary>
public class ExitClickPoe2Tests
{
    const ushort Clearfell = 0x9875, Town = 0x3f70;
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    // The real client's click on "Clearfell Encampment" (2026-12-25 00:10:13): the interaction, the exit 0x1001 and its cell.
    static readonly byte[] Recorded = Convert.FromHexString("01B7002000C2660408FF080000100100000509000004B2");
    static readonly (int X, int Y) At = (1289, 1202);

    // The use's id is the build's.
    static byte[] Click(uint exit = 0x1001, int x = 1289, int y = 1202)
    {
        var m = Recorded.ToArray();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(m, InstanceSkillsPoe2.UseSkillId);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(m.AsSpan(11), exit);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(m.AsSpan(15), x);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(m.AsSpan(19), y);
        return m;
    }

    // Object size 5 + 13, the target's size less one, and in 1.0 the player's 4.
    static int Range => 22 + (Protocol.Poe2Build.Is100 ? 4 : 0);

    static byte[] Move(int dx, int dy) => (dx, dy) switch
    {
        (-180, 0) => Convert.FromHexString("006300BF4C00000000"),
        (0, 180) => Convert.FromHexString("0063000080B4000000"),
        _ => Convert.FromHexString("0063000000000000"),
    };

    static InstanceSessionPoe2 Session((int X, int Y) player, Func<int, int, bool>? open = null, string area = "G1_2", IEnumerable<string>? flags = null,
        params AreaTransitionObjectPoe2[] exits) => Session(player, [], open, area, flags, exits);

    static InstanceSessionPoe2 Session((int X, int Y) player, ServerObjectPoe2[] objects, Func<int, int, bool>? open, string area, IEnumerable<string>? flags,
        AreaTransitionObjectPoe2[] exits)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: player.X, GridY: player.Y, Life: 100, Mana: 30), walkSpeed: 10,
            exits: exits, area: Poe2Areas.ById(area), questFlags: flags, walkable: open, serverObjects: objects) { RequireMiller = true };
        if (open is not null) s.WalkArea = new Poe2Pathfinder.Area(1610, 1610, (x, y) => open(x, y) ? 255 : 0);
        s.Handle(AreaGenerated, 0);
        s.Tick(0);
        return s;
    }

    static AreaTransitionObjectPoe2 Exit(ushort to = Town) => new(At.X, At.Y, to);

    // Ticks until the area changes; the time it did, and every cell on the way.
    static (double? Left, List<(int X, int Y)> Cells) Run(InstanceSessionPoe2 s, double until, double from = 0)
    {
        List<(int X, int Y)> cells = [s.Walk.Cell(from)];
        for (double t = from; t <= until; t += 1 / 30.0)
        {
            s.Tick(t);
            if (cells[^1] != s.Walk.Cell(t)) cells.Add(s.Walk.Cell(t));
            if (s.LeavingTo is not null) return (t, cells);
        }
        return (null, cells);
    }

    [Fact]
    public void The_recorded_click_is_read_as_a_use_of_the_exit()
    {
        var use = InstanceSkillsPoe2.ReadUseSkill(Click(), out int length)!;

        Assert.Equal((InstanceNpcsPoe2.InteractSkillId, (uint?)0x1001u, At.X, At.Y, 23), (use.SkillId, use.TargetId, use.X, use.Y, length));
    }

    [Fact]
    public void A_click_from_afar_is_echoed_and_the_exit_taken_once_the_player_is_in_the_clients_range()
    {
        var exit = Exit();
        var s = Session((At.X - 60, At.Y), exits: [exit]);

        var started = InstanceSkillsPoe2.ActionStarted(s.PlayerId, At.X - 60, At.Y, At.X, At.Y, InstanceNpcsPoe2.InteractSkillId, 0x0408, 0x1001, 0x8001);
        Assert.Equal([started], s.Handle(Click(), 0));

        var (left, cells) = Run(s, 10);
        Assert.Same(exit, s.LeavingBy);
        Assert.Equal((At.X - Range, At.Y), cells[^1]);
        Assert.InRange(left!.Value, (60 - Range) / 10.0, (60 - Range) / 10.0 + 0.05);
    }

    [Fact]
    public void In_range_the_exit_is_taken_at_once_without_a_step()
    {
        var s = Session((At.X - Range, At.Y), exits: [Exit()]);

        Assert.Single(s.Handle(Click(), 0));

        Assert.Equal([InstanceProtocolPoe2.ChangeArea(Town)], s.Tick(0.01));
        Assert.Equal((At.X - Range, At.Y), s.Walk.Cell(0.01));
    }

    // The player stands beside the exit it arrived by: walking there takes it only after a step away, a click takes it back.
    [Fact]
    public void The_exit_arrived_by_can_be_clicked()
    {
        var s = Session((At.X - 3, At.Y), exits: [Exit()]);
        s.Tick(1);
        Assert.Null(s.LeavingTo);

        s.Handle(Click(), 1);

        Assert.Equal([InstanceProtocolPoe2.ChangeArea(Town)], s.Tick(1.01));
    }

    [Fact]
    public void The_way_goes_round_closed_ground()
    {
        // A wall between them, open at y 1240 and beyond.
        static bool Open(int x, int y) => x is < 1240 or > 1244 || y > 1240;
        var s = Session((At.X - 80, At.Y), Open, exits: [Exit()]);
        s.Handle(Click(), 0);

        var (left, cells) = Run(s, 30);

        Assert.All(cells, c => Assert.True(Open(c.X, c.Y), $"{c} is closed"));
        Assert.Contains(cells, c => c.Y > 1240);
        Assert.InRange(left!.Value, (2 * Math.Sqrt(35 * 35 + 38 * 38) - Range) / 10, 12);
    }

    // The range needs an open line (0x14218bd20): behind a thin wall the client walks on round it.
    [Fact]
    public void Behind_a_wall_the_exit_is_not_in_range()
    {
        static bool Open(int x, int y) => x != 1280 || y > 1215;
        var s = Session((At.X - 14, At.Y), Open, exits: [Exit()]);
        s.Handle(Click(), 0);

        Assert.Empty(s.Tick(0.1));

        Assert.NotNull(Run(s, 10, 0.1).Left);
    }

    [Fact]
    public void An_exit_set_into_a_cliff_is_taken_from_where_the_way_to_it_ends()
    {
        var s = Session((At.X - 60, At.Y), (x, _) => x <= At.X - 10, exits: [Exit()]);
        s.Handle(Click(), 0);

        var (left, cells) = Run(s, 10);

        Assert.NotNull(left);
        Assert.All(cells, c => Assert.True(c.X <= At.X - 10));
    }

    [Fact]
    public void An_exit_that_cannot_be_reached_is_not_taken()
    {
        var s = Session((At.X - 60, At.Y), (x, _) => x <= At.X - 45, exits: [Exit()]);
        s.Handle(Click(), 0);

        Assert.Null(Run(s, 10).Left);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_town_stays_locked_until_the_miller_is_dead(bool defeated)
    {
        var s = Session((At.X - 60, At.Y), area: "G1_1", flags: defeated ? ["MillerDefeated"] : [], exits: [Exit()]);

        Assert.Single(s.Handle(Click(), 0));

        Assert.Equal(defeated, Run(s, 10).Left is not null);
    }

    [Fact]
    public void An_exit_that_is_not_there_yet_is_not_answered()
    {
        var s = Session((At.X - 10, At.Y), exits: [Exit() with { OpenFlag = "NotYet" }]);

        Assert.Empty(s.Handle(Click(), 0));

        Assert.Null(Run(s, 5).Left);
    }

    [Fact]
    public void Stairs_put_the_player_at_their_partner_and_back()
    {
        var down = Exit(Clearfell) with { InAreaTarget = (400, 400) };
        var up = new AreaTransitionObjectPoe2(400, 400, Clearfell, InAreaTarget: At);
        var s = Session((At.X - 40, At.Y), exits: [down, up]);
        s.Handle(Click(), 0);

        Run(s, 5);
        Assert.Equal((400, 400), s.Walk.Cell(5));
        Assert.Null(s.LeavingTo);

        s.Handle(Click(0x1002, 400, 400), 6);
        Assert.Equal([InstanceMovementPoe2.Teleport(s.PlayerId, At.X, At.Y)], s.Tick(6.01));
    }

    // The checkpoint closes the cells round it on the player's own map only.
    [Fact]
    public void Stairs_that_end_on_a_checkpoint_put_the_player_beside_it_and_the_next_use_leaves_him_there()
    {
        var checkpoint = new ServerObjectPoe2(ServerObjectPoe2.CheckpointPath, 401, 400, ["Positioned", "BaseEvents", "Animated", "MinimapIcon", "StateMachine"]);
        var s = Session((At.X - 40, At.Y), [checkpoint], (_, _) => true, "G1_2", null, [Exit(Clearfell) with { InAreaTarget = (400, 400) }]);
        s.Handle(Click(), 0);
        Run(s, 5);

        var at = s.Walk.Cell(5);
        Assert.Equal((398, 400), at);

        var sent = s.Handle(Click(x: 450, y: 400), 6);
        Assert.DoesNotContain(sent, m => m[0] == InstanceMovementPoe2.TeleportId >> 8 && m[1] == (InstanceMovementPoe2.TeleportId & 0xff));
        Assert.Equal(at, s.Walk.Cell(6));
    }

    // Nothing open within reach of the stairs' end: they are not taken (main's rule, InAreaStairsPoe2Tests). Who stands on such
    // ground all the same is brought to the nearest open cell by his next use, not back up.
    [Fact]
    public void From_closed_ground_at_the_stairs_end_the_next_use_does_not_go_back_up()
    {
        AreaTransitionObjectPoe2[] exits = [Exit(Clearfell) with { InAreaTarget = (400, 400) }];
        Func<int, int, bool> open = (x, y) => x > 1000 || x == 440 && y == 400;
        var above = Session((At.X - 40, At.Y), open, exits: exits);
        above.Handle(Click(), 0);
        Run(above, 5);
        Assert.True(above.Walk.Cell(5).X > 1000);

        var s = Session((400, 400), open, exits: exits);
        Assert.Equal((400, 400), s.Walk.Cell(5));

        Assert.Contains(s.Handle(Click(x: 450, y: 400), 6), m => m.SequenceEqual(InstanceMovementPoe2.Teleport(s.PlayerId, 440, 400)));
    }

    [Fact]
    public void A_direction_key_ends_the_walk_where_it_is()
    {
        var s = Session((At.X - 60, At.Y), exits: [Exit()]);
        s.Handle(Click(), 0);
        Run(s, 1);

        s.Handle(Move(-180, 0), 1);

        Assert.InRange(s.Walk.Cell(1).X, At.X - 51, At.X - 49);
        Assert.Null(Run(s, 6, 1).Left);
    }

    // The client sends the stop of the direction it was walking in one frame after its action has started.
    [Fact]
    public void The_stop_that_follows_a_click_made_while_walking_does_not_end_it()
    {
        var s = Session((At.X - 60, At.Y), exits: [Exit()]);
        s.Handle(Move(0, 180), 0);
        s.Handle(Click(), 0.5);

        s.Handle(Move(0, 0), 0.533);

        Assert.NotNull(Run(s, 10, 0.54).Left);
    }

    [Fact]
    public void Another_click_replaces_the_walk()
    {
        var far = new AreaTransitionObjectPoe2(At.X - 200, At.Y, Clearfell);
        var s = Session((At.X - 100, At.Y), exits: [Exit(), far]);
        s.Handle(Click(), 0);
        Run(s, 1);

        s.Handle(Click(0x1002, At.X - 200, At.Y), 1);

        Assert.NotNull(Run(s, 20, 1).Left);
        Assert.Same(far, s.LeavingBy);
    }

    // The honest Act 1 run (live 2026-12-25 05:41:32, 05:46:16): the first steps beside the exit the player had come by took
    // him back. From the arrival to the exit's walkable cell: the camp (-4, +5), the Mud Burrow (+8, -8); the recorded moves.
    [Theory]
    [InlineData(4, -5, "BF81BF81", 0.29, "80B400")]
    [InlineData(-8, 8, "807FBF81", 0.07, "0000")]
    [InlineData(-8, 8, "807FBF81", 3, "0000")]
    public void Steps_beside_or_into_an_exit_do_not_take_it(int x, int y, string first, double turns, string then)
    {
        var s = Session((At.X + x, At.Y + y), exits: [Exit()]);
        s.Handle(Convert.FromHexString("006300" + first + "000000"), 0);
        var (left, _) = Run(s, turns);
        Assert.Null(left);
        Assert.True(s.Walk.Walking, "the move was read");
        s.Handle(Convert.FromHexString("006300" + then + "000000"), turns);
        Assert.Null(Run(s, turns + 4, turns).Left);

        s.Handle(Click(), turns + 5);
        Assert.NotNull(Run(s, turns + 20, turns + 5).Left);
    }

    // From LocalExile2: in the camp, on open ground, the way out at (300, 300).
    static InstanceSessionPoe2 InTown(int x, int y)
    {
        var s = new InstanceSessionPoe2(new(x, y, 100), area: Poe2Areas.ById("G1_town")!, exits: [new(300, 300, Clearfell)],
            walkable: (_, _) => true) { WalkArea = new Poe2Pathfinder.Area(512, 512, (_, _) => 255) };
        s.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        s.Tick(0);
        return s;
    }

    static byte[] ClickInTown(InstanceSessionPoe2 s) => Convert.FromHexString($"01A5002000C2660400FF08{s.ExitId(0):X8}0000012C0000012C");

    static bool Leaves(InstanceSessionPoe2 s, double from, double seconds)
    {
        for (double t = from; t < from + seconds && s.LeavingTo is null; t += 0.033) s.Tick(t);
        return s.LeavingTo == Clearfell;
    }

    [Theory]
    [InlineData(250, 300)]      // from afar: it walks there
    [InlineData(297, 300)]      // just come out of it, inside its reach
    [InlineData(292, 300)]
    public void A_click_on_an_exit_walks_to_it_and_takes_it(int x, int y)
    {
        var s = InTown(x, y);
        s.Handle(ClickInTown(s), 0.05);
        Assert.True(Leaves(s, 0.066, 6));
    }

    [Fact]
    public void Another_order_ends_the_way_to_the_exit()
    {
        var s = InTown(250, 300);
        s.Handle(ClickInTown(s), 0.05);
        s.Tick(0.066);
        s.Handle(Convert.FromHexString("01A5002000290904" + "00FF00" + (-20).ToString("X8") + 0.ToString("X8")), 0.08);
        Assert.False(Leaves(s, 0.099, 4));
    }

    [Fact]
    public void The_client_is_told_that_an_exit_can_be_used()
    {
        // InteractionAction's byte, the last but one of the object's: 0 made the client refuse the click.
        Assert.Equal(Poe2Build.CanInteract, new AreaTransitionObjectPoe2(300, 300, Clearfell).Blob()[^2]);
    }
}
