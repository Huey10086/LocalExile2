using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Tests;

/// <summary>The PoE2 dodge roll (PORTING-POE2.md, "Dodge roll"): the server's 0x1c8 starts it in lockstep, and the walk
/// estimate follows it.</summary>
public class DodgeRollPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    // Live 2026-11-30 (gateway-sprintbug-session.log 17:32:01.885): Space with the cursor 16, 7 cells from the player.
    static readonly byte[] LiveRoll = Convert.FromHexString("01A500000001030400FF000000001000000007");

    // The roll key let go (C→S 0x2e6 0): a tap, no sprint.
    static readonly byte[] RollKeyUp = Convert.FromHexString("02E60000");

    static InstanceSessionPoe2 InWorld(IReadOnlyList<(uint Key, int Value)>? stats = null, Func<int, int, bool>? walkable = null)
    {
        var skills = Poe2StartingSkills.For(Accounts.Poe2Classes.Of(Accounts.CharacterClass.Warrior));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Stats: stats, Skills: skills),
            walkable: walkable);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static byte[] Use(uint skill, int x, int y) =>
        new LoginWriter().U16(InstanceSkillsPoe2.UseSkillId).U8(0).U32(skill).U16(0x0400).U8(0xff).U8(0).U32((uint)x).U32((uint)y).ToArray();

    // A roll's length does not depend on where it begins: its end tells the place of its start.
    [Fact]
    public void A_roll_out_of_a_walk_begins_at_the_exact_place()
    {
        var middle = InWorld(); var beside = InWorld();
        foreach (var (s, walked) in new[] { (middle, 4 / 37.0), (beside, 4.9 / 37) })
        {
            s.Handle(Move(180, 0), 0);
            Assert.Equal((204, 200), s.Walk.Cell(walked));     // both name the fourth cell, 0.9 of a cell apart
            s.Handle(Roll(20, 0), walked);
            s.Tick(walked + 0.3);
        }
        Assert.Equal(0.95, Place(beside, 4.9 / 37 + 0.3) - Place(middle, 4 / 37.0 + 0.3), 0.06);

        static double Place(InstanceSessionPoe2 s, double now)
        {
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
            object roll = typeof(InstanceSessionPoe2).GetField("_roll", hidden)!.GetValue(s)!;
            return ((double X, double Y))typeof(InstanceSessionPoe2).GetMethod("RollPlace", hidden)!.Invoke(null, [roll, now])! is var at ? at.X : 0;
        }
    }

    static byte[] Roll(int x, int y) => Use(Poe2StartingSkills.DodgeRollId, x, y);

    // C→S 0x63 in lockstep: a direction, no cell.
    static byte[] Move(int dx, int dy)
    {
        var w = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        InstanceProtocol.CompactInt(w, dx); InstanceProtocol.CompactInt(w, dy);
        InstanceProtocol.CompactInt(w, 0); InstanceProtocol.CompactInt(w, 0);
        return w.U8(0).ToArray();
    }

    [Fact]
    public void The_roll_is_answered_with_its_action_from_the_player_towards_the_aimed_cell()
    {
        var session = InWorld();

        var sent = session.Handle(LiveRoll, 1);

        Assert.Equal(InstanceSkillsPoe2.ActionStarted(0x1000, 200, 200, 216, 207, 0x103, 0x8400, sequence: 0x8001), sent.Single());
    }

    [Fact]
    public void A_standing_roll_moves_the_player_46_cells_towards_the_aim_over_one_second()
    {
        var session = InWorld();
        session.Handle(LiveRoll, 0);

        // The aim (16, 7) is (3, 1) three cells away: 46 cells along it, (43.6, 14.5).
        Assert.Equal((244, 215), session.RollEnd);
        session.Tick(0.5);
        Assert.Equal((233, 211), session.Walk.Cell(0.5));   // 76 % of the way (the clip's root motion)
        Assert.True(session.Rolling(0.5));
        session.Tick(1.0);
        Assert.Equal((244, 215), session.Walk.Cell(1.0));
        Assert.False(session.Rolling(1.0));
        Assert.Equal((244, 215), session.Walk.Cell(3.0));   // standing after it
    }

    [Fact]
    public void A_roll_while_walking_goes_the_walk_s_way_and_the_walk_goes_on_after_it()
    {
        var session = InWorld();
        session.Handle(Move(180, 0), 0);                     // east

        Assert.Equal(InstanceSkillsPoe2.ActionStarted(0x1000, 200, 200, 216, 207, 0x103, 0x8400, sequence: 0x8001), session.Handle(LiveRoll, 0).Single());
        session.Handle(RollKeyUp, 0.15);                     // a tap: no sprint
        Assert.Equal((246, 200), session.RollEnd);           // east, not towards the cursor
        session.Tick(0.5);
        Assert.Equal((235, 200), session.Walk.Cell(0.5));
        session.Tick(1.0);
        Assert.Equal((246 + (int)(0.5 + 37), 200), session.Walk.Cell(2.0));
        Assert.False(session.Sprinting);
    }

    [Fact]
    public void A_direction_move_during_the_roll_does_not_cut_it_and_is_walked_after_it()
    {
        var session = InWorld();
        session.Handle(LiveRoll, 0);
        session.Handle(RollKeyUp, 0.15);                     // a tap: no sprint

        // Against the roll: the client keeps the roll (0x141e5e388); the echo carries the roll's cell.
        var echo = session.Handle(Move(-180, 0), 0.3);

        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(0x1000, -180, 0, 225, 208, false), echo.Single());
        session.Tick(1.0);
        Assert.Equal((244, 215), session.Walk.Cell(1.0));
        Assert.Equal((244 - 37, 215), session.Walk.Cell(2.0));
    }

    // Live 2026-12-23 (client 27491293, bot-lab observe/sweep.log): 16 standing rolls, the aim and where the client ended.
    [Theory]
    [InlineData(24, -22, 33, -33)]
    [InlineData(13, -27, 15, -44)]
    [InlineData(0, -28, 0, -46)]
    [InlineData(-12, -24, -15, -44)]
    [InlineData(-21, -17, -33, -33)]
    [InlineData(-27, -7, -44, -15)]
    [InlineData(-28, 5, -44, 15)]
    [InlineData(-26, 18, -33, 33)]
    [InlineData(-19, 29, -26, 38)]
    [InlineData(-7, 37, -15, 44)]
    [InlineData(7, 40, 15, 44)]
    [InlineData(21, 37, 15, 44)]
    [InlineData(33, 28, 33, 33)]
    [InlineData(39, 15, 44, 15)]
    [InlineData(39, 1, 46, 0)]
    [InlineData(34, -13, 44, -15)]
    public void A_standing_roll_ends_where_the_client_s_does(int aimX, int aimY, int endX, int endY)
    {
        var session = InWorld();
        session.Handle(Roll(aimX, aimY), 0);
        Assert.Equal((200 + endX, 200 + endY), session.RollEnd);
    }

    // Recorded on the official server, 28 Dec, 1.0.1: 35 rolls out of a walk that no key bent, along an axis or a diagonal, from where the client stood. They go
    // the walk's way, not the cursor's; the medians of the way gone after a quarter, a half and three quarters of a second and at the end.
    [Theory]
    [InlineData(127, 0)]
    [InlineData(0, -127)]
    [InlineData(90, 90)]
    [InlineData(-90, 90)]
    public void A_roll_out_of_a_walk_goes_as_the_official_ones_did(int dx, int dy)
    {
        var session = InWorld();
        session.Handle(Move(dx, dy), 0);
        session.Handle(LiveRoll, 0);
        session.Handle(RollKeyUp, 0.15);
        session.Handle(Move(0, 0), 0.16);
        double long_ = Math.Sqrt(dx * dx + dy * dy), t = 0;
        foreach (var (until, gone) in new[] { (0.25, 24.8), (0.5, 36.0), (0.75, 43.4), (1.1, 46.2) })
        {
            for (; t < until; t += 0.01) session.Tick(t);
            var at = session.Walk.Cell(until);
            double off = Math.Sqrt(Math.Pow(at.X - 200 - gone * dx / long_, 2) + Math.Pow(at.Y - 200 - gone * dy / long_, 2));
            // It goes some 70 cells a second in the first quarter: a tick of the server's 33 ms is 2.3 cells.
            Assert.True(off < (until < 0.3 ? 2.5 : 2), $"after {until} s at {at.X - 200},{at.Y - 200}, {off:0.0} cells from the official one's");
        }
    }

    [Fact]
    public void The_roll_moves_as_its_clip_does_fast_first()
    {
        // BaseDodgeRoll OneRig.amd: 10, 50 and 90 % of the way after 4.1, 24.5 and 73.5 % of the time.
        Assert.Equal(0.10, InstanceSessionPoe2.RollProgress(0.0410), 2);
        Assert.Equal(0.50, InstanceSessionPoe2.RollProgress(0.2448), 2);
        Assert.Equal(0.90, InstanceSessionPoe2.RollProgress(0.7353), 2);
        Assert.Equal((0, 1), (InstanceSessionPoe2.RollProgress(-1), InstanceSessionPoe2.RollProgress(2)));
    }

    [Fact]
    public void Movement_speed_shortens_the_roll_by_its_square_root()
    {
        // +44 %: 1 / 1.2 s (0x141df68f0).
        var session = InWorld(stats: [(Poe2CharacterStats.MovementVelocityPermyriad, 4400)]);

        session.Handle(Roll(1, 0), 0);

        Assert.True(session.Rolling(0.83));
        Assert.False(session.Rolling(0.84));
        session.Tick(0.84);
        Assert.Equal(session.RollEnd ?? (255, 200), session.Walk.Cell(0.84));
        // The next one may be pressed in its last 100 ms.
        session.Handle(Roll(1, 0), 1);
        Assert.Empty(session.Handle(Roll(1, 0), 1.7));
        Assert.Single(session.Handle(Roll(1, 0), 1.75));
    }

    [Fact]
    public void Movement_speed_lengthens_the_roll_by_its_square_root()
    {
        // +10 %: (int)(46 × √1.1) = 48 cells (0x141ab6890).
        var session = InWorld(stats: [(Poe2CharacterStats.MovementVelocityPermyriad, 1000)]);

        session.Handle(Roll(1, 0), 0);

        Assert.Equal((248, 200), session.RollEnd);
    }

    [Fact]
    public void A_wall_stops_the_roll_at_the_last_walkable_cell()
    {
        var session = InWorld(walkable: (x, _) => x <= 220);

        session.Handle(Roll(1, 0), 0);
        session.Tick(1.0);

        Assert.Equal((220, 200), session.Walk.Cell(1.0));
    }

    [Fact]
    public void A_roll_goes_round_a_wall_by_the_client_s_own_path()
    {
        // A wall ahead with a gap to one side: the client's path search goes through the gap.
        static bool Open(int x, int y) => x is > 0 and < 460 && y is > 0 and < 460 && (x != 220 || y >= 206);
        var session = InWorld(walkable: Open);
        session.WalkArea = new GameServer.Core.World.Poe2Pathfinder.Area(460, 460, (x, y) => Open(x, y) ? 255 : 0);

        session.Handle(Roll(1, 0), 0);

        var end = session.RollEnd!.Value;
        Assert.True(end.X > 235, $"{end}");   // it heads for the path's first corner, then on (0x141ed71cf)
        for (double t = 0.05; t < 1; t += 0.05)
        {
            session.Tick(t);
            var at = session.Walk.Cell(t);
            Assert.InRange(Math.Abs(at.X - 200), 0, 46 * InstanceSessionPoe2.RollProgress(t) + 1);
        }
        session.Tick(1.0);
        Assert.Equal(end, session.Walk.Cell(1.0));
    }

    [Fact]
    public void Rolls_against_a_wall_never_leave_the_open_ground()
    {
        static bool Open(int x, int y) => x is > 0 and < 460 && y is > 0 and < 460 && x + y < 415;
        var session = InWorld(walkable: Open);
        session.WalkArea = new GameServer.Core.World.Poe2Pathfinder.Area(460, 460, (x, y) => Open(x, y) ? 255 : 0);
        for (int n = 0; n < 6; n++)
        {
            session.Handle(Roll(1, n % 2), n * 0.95);
            for (double t = 0.05; t < 0.95; t += 0.05) { session.Tick(n * 0.95 + t); Assert.True(Open(session.Walk.Cell(n * 0.95 + t).X, session.Walk.Cell(n * 0.95 + t).Y)); }
        }
    }

    [Fact]
    public void A_roll_pressed_during_a_roll_plays_only_in_its_last_100_ms_and_from_the_player_s_cell()
    {
        var session = InWorld();
        session.Handle(Roll(1, 0), 0);

        // The client would drop it after 100 ms in the queued slot (action_allowed_queue_time_override_ms = 100).
        Assert.Empty(session.Handle(Roll(1, 0), 0.5));
        // The client cuts the first roll at the 0x1c8 and puts the player on its from-cell.
        session.Tick(0.95);
        Assert.Equal((246, 200), session.Walk.Cell(0.95));
        Assert.Equal(InstanceSkillsPoe2.ActionStarted(0x1000, 246, 200, 247, 200, 0x103, 0x8400, sequence: 0x8002), session.Handle(Roll(1, 0), 0.95).Single());
        session.Tick(1.45);
        Assert.Equal((281, 200), session.Walk.Cell(1.45));
        session.Tick(1.95);
        Assert.Equal((292, 200), session.Walk.Cell(1.95));
    }

    [Fact]
    public void Re_aims_while_the_key_is_held_change_nothing()
    {
        var session = InWorld();
        session.Handle(LiveRoll, 0);

        // Live: 01A8 00 00000011 00000008 00000103 (the action's vtable +0x128 is a no-op for the roll).
        Assert.Empty(session.Handle(Convert.FromHexString("01A800000000110000000800000103"), 0.07));
        Assert.Equal((244, 215), session.RollEnd);
    }

    [Fact]
    public void The_next_action_after_the_roll_starts_where_the_roll_ended()
    {
        var session = InWorld();
        session.Handle(Roll(1, 0), 0);
        session.Tick(1.0);

        var punch = session.Handle(Use(Poe2StartingSkills.PunchId, 1, 0), 1.0);

        Assert.Equal(InstanceSkillsPoe2.ActionStarted(0x1000, 246, 200, 247, 200, Poe2StartingSkills.PunchId, 0x8400, sequence: 0x8002), punch.Single());
    }
}
