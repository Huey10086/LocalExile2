using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Tests;

/// <summary>A sprint with WASD (InstanceSessionPoe2.WasdSprint.cs): the key told to the client, the sprint's stats in time for
/// the roll's sprint_start, its least time and the run-out after it. The player rolls east from (200, 200), a second long.</summary>
public class WasdSprintPoe2Tests
{
    static readonly byte[] KeyDown = Convert.FromHexString("02E60001"), KeyUp = Convert.FromHexString("02E60000");
    static readonly byte[] Roll = Convert.FromHexString("01A500000001030400FF000000001000000000");

    static byte[] Move(int dx, int dy, int x = 0, int y = 0)
    {
        var writer = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int value in new[] { dx, dy, x, y }) InstanceProtocol.CompactInt(writer, value);
        return writer.U8(0).ToArray();
    }

    // Not with WASD: a client that has named no input mode. Click-to-move is in ClickSprintPoe2Tests.
    static InstanceSessionPoe2 InWorld(bool wasd = true)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        if (wasd) session.Handle([0, 0x62, 0, 1], 0);
        session.Tick(0);
        return session;
    }

    // The key held through the roll until a time, a tick every hundredth.
    static InstanceSessionPoe2 Sprint(double until)
    {
        var session = InWorld();
        session.Handle(Move(180, 0), 0);
        session.Handle(KeyDown, 0);
        session.Handle(Roll, 0);
        Run(session, 0, until);
        return session;
    }

    static List<(double At, byte[] Message)> Run(InstanceSessionPoe2 session, double from, double to)
    {
        var sent = new List<(double, byte[])>();
        for (int i = (int)Math.Round(from * 100) + 1; i <= (int)Math.Round(to * 100); i++)
            sent.AddRange(session.Tick(i / 100.0).Select(m => (i / 100.0, m)));
        return sent;
    }

    static bool Is(byte[] m, ushort id) => (m[0] << 8 | m[1]) == id;

    [Fact]
    public void The_client_is_told_of_the_key_before_the_roll_and_when_it_is_let_go()
    {
        var session = InWorld();
        Assert.Equal(InstanceSessionPoe2.SprintState(session.PlayerId, true), Assert.Single(session.Handle(KeyDown, 0)));
        Assert.Equal("02E7" + "00001000" + "00000000" + "00" + "0000" + "01", Convert.ToHexString(InstanceSessionPoe2.SprintState(0x1000, true)));
        Assert.Empty(session.Handle(KeyDown, 0.01));                 // told once
        Assert.Equal(InstanceSessionPoe2.SprintState(session.PlayerId, false), Assert.Single(session.Handle(KeyUp, 0.1)));
        Assert.Empty(InWorld(wasd: false).Handle(KeyDown, 0));
    }

    [Fact]
    public void Its_stats_come_in_steps_the_flag_before_the_rolls_sprint_start_and_the_speed_after_the_roll()
    {
        var session = InWorld();
        session.Handle(Move(180, 0), 0);
        session.Handle(KeyDown, 0);
        session.Handle(Roll, 0);
        double? flag = null, turns = null, speed = null;
        foreach (var (at, m) in Run(session, 0, 1.3).Where(m => Is(m.Message, 0x1d3)))
        {
            if (Has(m, InstanceSessionPoe2.IsSprintingStat, 1)) flag ??= at;
            if (Has(m, InstanceSessionPoe2.SprintTurnLimitStat, 1)) turns ??= at;
            if (Has(m, InstanceSessionPoe2.MoveSpeedFromSprintStat, 50)) speed ??= at;
        }
        Assert.InRange(flag!.Value, 0.42, 0.44);
        Assert.InRange(turns!.Value, 0.48, 0.50);
        Assert.InRange(speed!.Value, 1.0, 1.02);
    }

    // On recordings the client turned a WASD sprint at half the rate it was sent; the real game's turns at 150 degrees a second.
    [Theory]
    [InlineData(true, 300)]
    [InlineData(false, 150)]
    public void The_client_is_sent_twice_the_turn_rate_with_wasd_and_the_server_turns_by_the_games(bool wasd, int sent)
    {
        var session = InWorld(wasd);
        session.Handle(Move(180, 0), 0);
        session.Handle(KeyDown, 0);
        session.Handle(Roll, 0);
        Assert.Contains(Run(session, 0, 1.3), m => Is(m.Message, 0x1d3) && Has(m.Message, InstanceSessionPoe2.SprintTurnRateStat, sent));
        var from = session.Walk.Cell(1.3);
        session.Handle(Move(0, 180), 1.3);
        Assert.InRange(session.Walk.Cell(1.9).X - from.X, 19, 22);      // a quarter circle in 0.6 s, as without WASD
        Assert.InRange(session.Walk.Cell(1.9).Y - from.Y, 19, 22);
    }

    // A gamepad has the same sprint, whatever input mode the client named, and also when only the roll's use and its release tell of the button.
    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    public void A_gamepad_sprints_as_with_wasd(bool keyTold, byte inputMode)
    {
        var session = InWorld(wasd: false);
        session.Handle([0x02, 0x00, 0, PlayerInputPoe2.Gamepad], 0);
        session.Handle([0, 0x62, 0, inputMode], 0);
        session.Tick(0);
        session.Handle(Move(180, 0), 0);
        var sent = keyTold ? session.Handle(KeyDown, 0).ToList() : [];
        sent.AddRange(session.Handle(Roll, 0));
        Assert.Equal(InstanceSessionPoe2.SprintState(session.PlayerId, true), Assert.Single(sent, m => Is(m, InstanceSessionPoe2.SprintStateId)));
        Assert.True(sent.FindIndex(m => Is(m, InstanceSessionPoe2.SprintStateId)) < sent.FindIndex(m => Is(m, 0x1c8)));

        var stats = Run(session, 0, 1.3).Where(m => Is(m.Message, 0x1d3)).ToList();
        Assert.InRange(stats.First(m => Has(m.Message, InstanceSessionPoe2.IsSprintingStat, 1)).At, 0.42, 0.44);
        Assert.InRange(stats.First(m => Has(m.Message, InstanceSessionPoe2.MoveSpeedFromSprintStat, 50)).At, 1.0, 1.02);
        Assert.Contains(stats, m => Has(m.Message, InstanceSessionPoe2.SprintTurnRateStat, 300));

        var from = session.Walk.Cell(1.3);
        var ended = session.Handle(keyTold ? KeyUp : RollReleased, 1.3);
        Assert.Contains(ended, m => m.SequenceEqual(InstanceSessionPoe2.SprintState(session.PlayerId, false)));
        Run(session, 1.3, 2.3);
        Assert.InRange(session.Walk.Cell(2.3).X - from.X, 19, 21);       // it runs out
    }

    [Fact]
    public void A_gamepad_roll_let_go_before_the_sprint_takes_the_key_back()
    {
        var session = InWorld(wasd: false);
        session.Handle([0x02, 0x00, 0, PlayerInputPoe2.Gamepad], 0);
        session.Handle(Move(180, 0), 0);
        session.Handle(Roll, 0);
        session.Handle(RollReleased, 0.1);
        Assert.InRange(Assert.Single(Run(session, 0.1, 1.2), m => m.Message.SequenceEqual(InstanceSessionPoe2.SprintState(session.PlayerId, false))).At, 0.42, 0.44);
        Assert.False(session.Sprinting);
    }

    static readonly byte[] RollReleased = Convert.FromHexString("01AD000000010300");

    // The key still down: the client asks for the roll again, without the press flag.
    static readonly byte[] RollRepeated = Convert.FromHexString("01A500000001030000FF100000001000000000");

    static double? FirstWith(List<(double At, byte[] Message)> sent, uint stat, int value) =>
        sent.Where(m => Is(m.Message, 0x1d3) && Has(m.Message, stat, value)).Select(m => (double?)m.At).FirstOrDefault();

    // A roll tapped, and the key pressed again and held while it still plays: the second press starts no roll, so there is nothing yet
    // that the client could turn into a sprint. The roll its repeated use starts after the first one has it.
    [Theory]
    [InlineData(0.55)]
    [InlineData(0.8)]
    public void A_key_pressed_late_in_a_roll_sprints_out_of_the_next_roll_only(double pressed)
    {
        var session = InWorld();
        session.Handle(Move(180, 0), 0);
        session.Handle(KeyDown, 0);
        session.Handle(Roll, 0);
        session.Handle(KeyUp, 0.1);
        Run(session, 0.1, pressed);
        session.Handle(KeyDown, pressed);
        Assert.DoesNotContain(session.Handle(Roll, pressed), m => Is(m, 0x1c8));
        var sent = Run(session, pressed, 1);
        Assert.False(session.Sprinting);
        Assert.Contains(session.Handle(RollRepeated, 1), m => Is(m, 0x1c8));
        sent.AddRange(Run(session, 1, 2.3));
        Assert.InRange(FirstWith(sent, InstanceSessionPoe2.IsSprintingStat, 1)!.Value, 1.42, 1.44);
        Assert.InRange(FirstWith(sent, InstanceSessionPoe2.MoveSpeedFromSprintStat, 50)!.Value, 2.0, 2.02);
        Assert.True(session.Sprinting);
    }

    [Fact]
    public void A_key_pressed_again_early_in_a_roll_sprints_out_of_that_roll()
    {
        var session = InWorld();
        session.Handle(Move(180, 0), 0);
        session.Handle(KeyDown, 0);
        session.Handle(Roll, 0);
        session.Handle(KeyUp, 0.1);
        session.Handle(KeyDown, 0.3);
        session.Handle(Roll, 0.3);
        var sent = Run(session, 0.3, 1.3);
        Assert.InRange(FirstWith(sent, InstanceSessionPoe2.IsSprintingStat, 1)!.Value, 0.42, 0.44);
        Assert.InRange(FirstWith(sent, InstanceSessionPoe2.MoveSpeedFromSprintStat, 50)!.Value, 1.0, 1.02);
    }

    // The key let go before the sprint's least time was over, and pressed again for a new roll: the sprint that was still held on ends, and the new
    // roll has its own, with every step of it. It went on as one sprint, whose stats never came again (live 2026-12-28).
    [Theory]
    [InlineData(PlayerInputPoe2.Wasd)]
    [InlineData(PlayerInputPoe2.Gamepad)]
    public void A_second_sprint_right_after_the_first_starts_anew(byte device)
    {
        var session = InWorld();
        session.Handle([0x02, 0x00, 0, device], 0);
        session.Tick(0);
        session.Handle(Move(180, 0), 0);
        session.Handle(KeyDown, 0);
        session.Handle(Roll, 0);
        Run(session, 0, 0.8);
        Assert.True(session.Sprinting);
        session.Handle(KeyUp, 0.8);
        Run(session, 0.8, 1);
        Assert.True(session.Sprinting);              // its least time
        var sent = session.Handle(KeyDown, 1).Concat(session.Handle(Roll, 1)).Select(m => (At: 1.0, Message: m)).ToList();
        Assert.False(session.Sprinting);
        Assert.Contains(sent, m => Is(m.Message, 0x1d3) && Has(m.Message, InstanceSessionPoe2.IsSprintingStat, 0));
        Assert.Contains(sent, m => Is(m.Message, 0x1c8));
        Assert.Equal(InstanceSessionPoe2.SprintState(session.PlayerId, true), Assert.Single(sent, m => Is(m.Message, InstanceSessionPoe2.SprintStateId)).Message);
        sent = Run(session, 1, 2.3);
        Assert.InRange(FirstWith(sent, InstanceSessionPoe2.IsSprintingStat, 1)!.Value, 1.42, 1.44);
        Assert.InRange(FirstWith(sent, InstanceSessionPoe2.SprintTurnLimitStat, 1)!.Value, 1.48, 1.50);
        Assert.InRange(FirstWith(sent, InstanceSessionPoe2.MoveSpeedFromSprintStat, 50)!.Value, 2.0, 2.02);
        Assert.True(session.Sprinting);
    }

    // Two quick presses, the second held: let go 0.11 s into the roll and down again at 0.19 s, as in the log of 2026-12-28. The client sprints at
    // the roll's sprint_start only when it was told of no release since the roll began, so it hears of none.
    [Theory]
    [InlineData(PlayerInputPoe2.Wasd, 0.11, 0.19)]
    [InlineData(PlayerInputPoe2.Wasd, 0.16, 0.24)]
    [InlineData(PlayerInputPoe2.Gamepad, 0.11, 0.19)]
    public void Two_quick_presses_are_one_held_key_to_the_client(byte device, double up, double down)
    {
        var session = InWorld();
        session.Handle([0x02, 0x00, 0, device], 0);
        session.Tick(0);
        session.Handle(Move(180, 0), 0);
        session.Handle(KeyDown, 0);
        session.Handle(Roll, 0);
        var sent = Run(session, 0, up);
        sent.AddRange(session.Handle(KeyUp, up).Select(m => (up, m)));
        sent.AddRange(Run(session, up, down));
        sent.AddRange(session.Handle(KeyDown, down).Concat(session.Handle(Roll, down)).Select(m => (down, m)));
        sent.AddRange(Run(session, down, 1.3));
        Assert.DoesNotContain(sent, m => Is(m.Message, InstanceSessionPoe2.SprintStateId));
        Assert.InRange(FirstWith(sent, InstanceSessionPoe2.IsSprintingStat, 1)!.Value, 0.42, 0.44);
        Assert.True(session.Sprinting);
        // Let go in the sprint: told at once.
        Assert.Contains(session.Handle(KeyUp, 1.3), m => m.SequenceEqual(InstanceSessionPoe2.SprintState(session.PlayerId, false)));
    }

    // The client has heard of the release by then, so nothing makes its roll a sprint: no stats of one either.
    [Fact]
    public void A_key_pressed_again_after_the_release_was_told_starts_no_sprint_in_that_roll()
    {
        var session = InWorld();
        session.Handle(Move(180, 0), 0);
        session.Handle(KeyDown, 0);
        session.Handle(Roll, 0);
        session.Handle(KeyUp, 0.1);
        Assert.Contains(Run(session, 0.1, 0.44), m => m.Message.SequenceEqual(InstanceSessionPoe2.SprintState(session.PlayerId, false)));
        session.Handle(KeyDown, 0.45);
        session.Handle(Roll, 0.45);
        Run(session, 0.45, 1.5);
        Assert.False(session.Sprinting);
    }

    [Fact]
    public void A_key_let_go_and_pressed_again_while_the_roll_still_plays_keeps_the_sprint()
    {
        var session = Sprint(0.6);
        session.Handle(KeyUp, 0.6);
        session.Handle(KeyDown, 0.7);
        Assert.DoesNotContain(session.Handle(Roll, 0.7), m => Is(m, 0x1c8));
        Run(session, 0.7, 2);
        Assert.True(session.Sprinting);
    }

    // Whether a stats update has the key with the value: a pair follows the 15 bytes of its header, list and count.
    static bool Has(byte[] update, uint key, int value) =>
        update.AsSpan(15).IndexOf(InstanceCombatPoe2.StatsUpdate(1, [(key, value)]).AsSpan(15)) >= 0;

    [Fact]
    public void A_key_let_go_just_after_the_sprint_began_ends_it_once_the_least_time_is_over()
    {
        var session = Sprint(0.6);
        Assert.True(session.Sprinting);
        session.Handle(KeyUp, 0.6);
        Run(session, 0.6, 1.1);
        Assert.True(session.Sprinting);
        Run(session, 1.1, 1.18);      // the least time ends 5 frames after the roll
        Assert.False(session.Sprinting);
    }

    [Fact]
    public void A_sprint_runs_out_along_its_way_before_a_new_direction_counts()
    {
        var session = Sprint(2);
        var from = session.Walk.Cell(2);
        session.Handle(KeyUp, 2);
        Assert.False(session.Sprinting);
        // Recorded on the official server, 28 Dec, 1.0.1: 1.02 s and 20 cells, the most of them early.
        Run(session, 2, 2.5);
        Assert.InRange(session.Walk.Cell(2.5).X - from.X, 14, 16);
        Run(session, 2.5, 3.02);
        var end = session.Walk.Cell(3.02);
        Assert.InRange(end.X - from.X, 19, 21);
        Assert.Equal(from.Y, end.Y);
        // The key east is held still: the walk goes on from there.
        Run(session, 3.02, 4.02);
        Assert.InRange(session.Walk.Cell(4.02).X - end.X, 35, 38);
    }

    // Recorded there too: the echo comes at once and names the cell she is on; she walks the new way when the run-out is over.
    // The client sends its cell with the direction, here at once as the key goes up: no reason to end the run-out.
    [Theory]
    [InlineData(2.3, false)]
    [InlineData(2.05, true)]
    public void A_direction_pressed_in_the_run_out_is_answered_at_once_and_walked_after_it(double pressed, bool named)
    {
        var session = Sprint(2);
        var from = session.Walk.Cell(2);
        session.Handle(KeyUp, 2);
        Run(session, 2, pressed);
        var answer = session.Handle(named ? Move(0, 180, from.X, from.Y) : Move(0, 180), pressed);
        var at = session.Walk.Cell(pressed);
        if (!named) Assert.InRange(at.X - from.X, 8, 11);
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(session.PlayerId, 0, 180, at.X, at.Y), Assert.Single(answer));
        Assert.DoesNotContain(Run(session, pressed, 3), m => Is(m.Message, InstanceMovementPoe2.DirectionMoveEchoId));
        Assert.Equal(from.Y, session.Walk.Cell(3).Y);
        Run(session, 3, 4.02);
        Assert.InRange(session.Walk.Cell(4.02).Y - from.Y, 35, 38);
        Assert.InRange(session.Walk.Cell(4.02).X - from.X, 19, 21);
    }

    [Fact]
    public void A_stop_in_the_run_out_is_answered_at_once_and_she_stands_at_its_end()
    {
        var session = Sprint(2);
        session.Handle(KeyUp, 2);
        Run(session, 2, 2.2);
        Assert.Single(session.Handle(Move(0, 0), 2.2), m => Is(m, InstanceMovementPoe2.DirectionMoveEchoId));
        Run(session, 2.2, 3.2);
        var at = session.Walk.Cell(3.2);
        Assert.Equal(at, session.Walk.Cell(4));
    }

    [Fact]
    public void A_roll_or_a_skill_ends_the_run_out()
    {
        var session = Sprint(2);
        session.Handle(KeyUp, 2);
        Run(session, 2, 2.2);
        session.Handle(Roll, 2.2);
        Assert.True(session.Rolling(2.3));
        Run(session, 2.2, 2.4);
        Assert.True(session.Rolling(2.41));
    }

    [Fact]
    public void Without_a_named_input_mode_there_is_no_run_out()
    {
        var session = InWorld(wasd: false);
        session.Handle(Move(180, 0), 0);
        session.Handle(KeyDown, 0);
        session.Handle(Roll, 0);
        Run(session, 0, 2);
        Assert.True(session.Sprinting);
        var from = session.Walk.Cell(2);
        session.Handle(KeyUp, 2);
        session.Handle(Move(0, 180), 2);
        var south = session.Walk.Cell(3);       // from the exact place, which a turn keeps: up to a cell beside the named one
        Assert.InRange(south.X, from.X, from.X + 1);
        Assert.Equal(from.Y + 37, south.Y);
    }
}
