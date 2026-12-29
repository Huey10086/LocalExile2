using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>PoE2 sprinting: the dodge roll's key held (PORTING-POE2.md, wave 43).</summary>
public class SprintPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");

    // Live 2026-11-04: Space (the dodge roll, a cell relative to the player).
    static readonly byte[] DodgeUse = Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8");
    static readonly byte[] PunchUse = Convert.FromHexString("01A500000001020400FF0000000007FFFFFFE8");

    // WASD east (dx 180) and the stop, in lockstep (no cell).
    static readonly byte[] East = Convert.FromHexString("00630080B400000000");
    static readonly byte[] Stop = Convert.FromHexString("0063000000000000");

    // C→S 0x1ad: the dodge roll's key let go.
    static readonly byte[] DodgeReleased = Convert.FromHexString("01AD000000010300");

    static InstanceSessionPoe2 InWorld(PlayerObjectPoe2? player = null)
    {
        var skills = Poe2StartingSkills.For(Accounts.Poe2Classes.Of(Accounts.CharacterClass.Warrior));
        var session = new InstanceSessionPoe2(player ?? new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Skills: skills));
        session.Handle(AreaGenerated, 0);
        return session;
    }

    // The sprint's stats to the base list and to the two weapon-set lists (InstanceCombatPoe2.PlayerStatsUpdate).
    static string[] AllSprintStats(bool on) =>
        [.. InstanceCombatPoe2.PlayerStatsUpdate(InstanceSessionPoe2.DefaultPlayerId, [.. SprintList(on), .. QuiverPoe2Tests.EmptyHands]).Select(Convert.ToHexString)];

    internal static byte[] SprintStats(bool on, int permyriad = 0) => InstanceCombatPoe2.StatsUpdate(InstanceSessionPoe2.DefaultPlayerId,
        [.. SprintList(on, permyriad), .. QuiverPoe2Tests.EmptyHands]);

    static (uint Key, int Value)[] SprintList(bool on, int permyriad = 0) =>
    [
        (InstanceSessionPoe2.IsSprintingStat, on ? 1 : 0), (InstanceSessionPoe2.MoveSpeedFromSprintStat, on ? 50 : 0),
        (Poe2CharacterStats.MovementVelocityPermyriad, permyriad + (on ? 5000 : 0)),
        // What makes the client turn a sprint by 150 degrees a second (0x1421ff900) instead of at once.
        (0x569eu, 150), (0x719du, on ? 1 : 0),
    ];

    static IEnumerable<string> Hex(IEnumerable<byte[]> messages) => messages.Select(Convert.ToHexString);

    [Fact]
    public void Holding_the_dodge_roll_while_walking_sprints_from_its_sprint_start_at_half_again_the_speed()
    {
        var session = InWorld();
        session.Handle(East, 0);
        Assert.Equal("01C8", Convert.ToHexString(session.Handle(DodgeUse, 0.1).Single(), 0, 2));   // the roll

        Assert.DoesNotContain("01D3", session.Tick(0.5).Select(m => Convert.ToHexString(m, 0, 2)));
        Assert.Contains(Convert.ToHexString(SprintStats(true)), Hex(session.Tick(0.6)));
        Assert.True(session.Sprinting);
        Assert.Equal(DirectionWalk.DefaultSpeed * 1.5, session.Walk.Speed, 6);
        // 0.1 s at 37 cells/s (3.7: the last middle reached is 203), the roll east along the walk: 76 % of its 46 cells by the sprint's start, then the
        // sprint clip's last 40 %, 53.6 in all by its end at 1.1 s (0x141ed71f0), then 0.5 s at 55.5. The lab's client was
        // 69 cells from a roll's start after 1.33 s (6 rolls, 68 to 71): 53.6 + 0.33 x 55.5 = 72 less its 0.05 s of delay.
        session.Tick(1.1);
        Assert.Equal((204 + 54, 200), session.Walk.Cell(1.1));     // from the exact place, 203.7 (InstanceSessionPoe2.RollBegins)
        Assert.Equal((258 + (int)(0.5 * 55.5), 200), session.Walk.Cell(1.6));
        Assert.DoesNotContain("01D3", session.Tick(1.7).Select(m => Convert.ToHexString(m, 0, 2)));
    }

    [Fact]
    public void A_faster_roll_reaches_its_sprint_start_sooner()
    {
        var skills = Poe2StartingSkills.For(Accounts.Poe2Classes.Of(Accounts.CharacterClass.Warrior));
        var session = InWorld(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Skills: skills,
            Stats: [(Poe2CharacterStats.MovementVelocityPermyriad, 4400)]));
        session.Handle(East, 0);
        session.Handle(DodgeUse, 0);

        session.Tick(0.41);
        Assert.False(session.Sprinting);
        session.Tick(0.42);   // 0.5 / 1.2
        Assert.True(session.Sprinting);
    }

    [Fact]
    public void A_sprint_turns_150_degrees_a_second()
    {
        var session = InWorld();
        session.Handle(East, 0);
        session.Handle(DodgeUse, 0);
        session.Tick(0.5);
        Assert.True(session.Sprinting);
        session.Tick(1);   // the roll's end
        var (x, y) = session.Walk.Cell(1);

        // South: a quarter circle of 55.5 cells/s over 150 degrees/s, a radius of 21.2 cells, in 0.6 s.
        session.Handle(Convert.FromHexString("0063000080B4000000"), 1);
        var turned = session.Walk.Cell(1.6);
        Assert.InRange(turned.X - x, 19, 22);
        Assert.InRange(turned.Y - y, 19, 22);
        var on = session.Walk.Cell(2.6);
        Assert.InRange(on.X - turned.X, -1, 1);
        Assert.InRange(on.Y - turned.Y, 54, 57);

        // The sprint over, a walk turns at once.
        session.Handle(DodgeReleased, 2.6);
        session.Handle(East, 2.6);
        var east = session.Walk.Cell(3.6);      // from the exact place, which a turn keeps: up to a cell beside the named one
        Assert.InRange(east.X, on.X + 36, on.X + 38);
        Assert.InRange(east.Y, on.Y, on.Y + 1);
    }

    [Fact]
    public void A_cell_reported_during_a_sprint_does_not_skip_the_turn()
    {
        var session = InWorld();
        session.Handle(East, 0);
        session.Handle(DodgeUse, 0);
        session.Tick(0.5);
        session.Tick(1);   // the roll's end
        var (x, y) = session.Walk.Cell(1);

        // South, with the client's own cell, two ahead of the estimate: taken, and the turn is still an arc.
        var move = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int value in new[] { 0, 180, x + 2, y }) InstanceProtocol.CompactInt(move, value);
        session.Handle(move.U8(0).ToArray(), 1);
        Assert.Equal((x + 2, y), session.Walk.Cell(1));
        var turned = session.Walk.Cell(1.6);
        Assert.InRange(turned.X - (x + 2), 19, 22);
        Assert.InRange(turned.Y - y, 19, 22);
    }

    [Theory]
    [InlineData("0063000080B4000000", 0, 1)]    // south
    [InlineData("006300BF4C00000000", -1, 0)]   // west
    public void A_roll_during_a_sprint_leaves_it_running_the_way_it_rolled(string turn, int dx, int dy)
    {
        var session = InWorld();
        session.Handle(East, 0);
        session.Handle(DodgeUse, 0);
        session.Tick(0.5);
        session.Handle(Convert.FromHexString(turn), 1);
        session.Handle(DodgeUse, 1.02);
        Assert.True(session.Rolling(1.1));
        var end = session.RollEnd!.Value;

        session.Tick(2.02);
        Assert.False(session.Rolling(2.02));
        Assert.True(session.Sprinting);
        var from = session.Walk.Cell(2.02);
        var on = session.Walk.Cell(3.02);
        Assert.InRange((from.X - end.X) * dx + (from.Y - end.Y) * dy, 0, 13);
        Assert.InRange((on.X - from.X) * dx + (on.Y - from.Y) * dy, 54, 57);
        Assert.InRange(Math.Abs((on.X - end.X) * dy) + Math.Abs((on.Y - end.Y) * dx), 0, 1);
    }

    [Theory]
    [InlineData(0.016)]
    [InlineData(0.033)]
    [InlineData(0.1)]
    public void A_sprint_held_in_a_corner_turns_out_of_it_by_the_time_not_by_the_ticks(double tick)
    {
        var walk = new DirectionWalk(10, 10, speed: 55.5, walkable: (x, y) => x < 20 && y < 20);
        walk.Turn(1, 1, 0);
        walk.LimitTurn(150, 0);
        Assert.Equal((19, 19), walk.Cell(1));
        walk.Turn(-1, 0, 1);

        // From south-east by the south to west: 135 degrees, and past the first 45 the west is free: 0.3 s.
        double left = 1;
        while (walk.Cell(left) == (19, 19)) left += tick;
        Assert.InRange(left, 1.28, 1.35 + tick);
    }

    [Fact]
    public void Letting_the_key_go_ends_the_sprint_and_the_speed()
    {
        var session = InWorld();
        session.Handle(East, 0);
        session.Handle(DodgeUse, 0);
        session.Tick(0.5);

        Assert.Equal(AllSprintStats(false), Hex(session.Handle(DodgeReleased, 1)));
        Assert.False(session.Sprinting);
        Assert.Equal(DirectionWalk.DefaultSpeed, session.Walk.Speed);
        Assert.Empty(session.Tick(2));
    }

    [Fact]
    public void A_tap_of_the_dodge_roll_does_not_sprint()
    {
        var session = InWorld();
        session.Handle(East, 0);
        session.Handle(DodgeUse, 0);
        Assert.Empty(session.Handle(DodgeReleased, 0.2));
        session.Tick(0.6);

        Assert.False(session.Sprinting);
    }

    [Fact]
    public void A_tap_let_go_by_the_roll_key_message_does_not_sprint_on_the_next_walk()
    {
        // Live 2026-11-30: a tap sends 0x2e6 1, the roll, 0x1ac and 0x2e6 0, and no 0x1ad; a walk after the sprint's
        // start then sprinted, and the client ran towards the cursor without end.
        var session = InWorld();
        session.Handle(Convert.FromHexString("02E60001"), 0);
        session.Handle(DodgeUse, 0);
        session.Handle(Convert.FromHexString("01AC00"), 0.15);
        session.Handle(Convert.FromHexString("02E60000"), 0.15);
        session.Handle(East, 1);

        Assert.DoesNotContain("01D3", session.Tick(1.5).Select(m => Convert.ToHexString(m, 0, 2)));
        Assert.False(session.Sprinting);
    }

    [Fact]
    public void A_plain_release_ends_a_sprint_but_not_the_hold_before_it()
    {
        var session = InWorld();
        session.Handle(East, 0);
        session.Handle(DodgeUse, 0);
        Assert.Empty(session.Handle(Convert.FromHexString("01AC00"), 0.05));
        session.Tick(0.5);
        Assert.True(session.Sprinting);

        Assert.Equal(AllSprintStats(false), Hex(session.Handle(Convert.FromHexString("01AC00"), 1)));
    }

    [Fact]
    public void Standing_still_does_not_sprint_until_the_player_walks_with_the_key_held()
    {
        var session = InWorld();
        session.Handle(DodgeUse, 0);
        session.Tick(0.6);
        Assert.False(session.Sprinting);

        session.Handle(East, 1);
        session.Tick(1.03);
        Assert.True(session.Sprinting);
    }

    [Fact]
    public void Stopping_or_another_skill_ends_the_sprint()
    {
        var stopped = InWorld();
        stopped.Handle(East, 0);
        stopped.Handle(DodgeUse, 0);
        stopped.Tick(0.5);
        Assert.Equal(Convert.ToHexString(SprintStats(false)), Convert.ToHexString(stopped.Handle(Stop, 1)[0]));
        Assert.False(stopped.Sprinting);
        stopped.Handle(East, 1.1);
        stopped.Tick(2);
        Assert.False(stopped.Sprinting);

        var punched = InWorld();
        punched.Handle(East, 0);
        punched.Handle(DodgeUse, 0);
        punched.Tick(0.5);
        Assert.Equal(Convert.ToHexString(SprintStats(false)), Convert.ToHexString(punched.Handle(PunchUse, 1.2)[0]));
        Assert.False(punched.Sprinting);
    }

    [Fact]
    public void The_sprint_adds_to_the_players_own_movement_speed_and_keeps_its_other_stats()
    {
        var skills = Poe2StartingSkills.For(Accounts.Poe2Classes.Of(Accounts.CharacterClass.Warrior));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Skills: skills,
            Stats: [(Poe2CharacterStats.MaximumLife, 100), (Poe2CharacterStats.MovementVelocityPermyriad, 1000)]),
            walkSpeed: DirectionWalk.DefaultSpeed * 1.1, extraMovementPercent: 10);
        session.Handle(AreaGenerated, 0);
        session.Handle(East, 0);
        session.Handle(DodgeUse, 0);

        var started = session.Tick(0.5).Single(m => Convert.ToHexString(m, 0, 2) == "01D3" && m[13] == 0);   // the base list
        Assert.Equal(Convert.ToHexString(InstanceCombatPoe2.StatsUpdate(InstanceSessionPoe2.DefaultPlayerId,
            [(Poe2CharacterStats.MaximumLife, 100), (InstanceSessionPoe2.IsSprintingStat, 1), (InstanceSessionPoe2.MoveSpeedFromSprintStat, 50),
             (Poe2CharacterStats.MovementVelocityPermyriad, 6000), (0x569eu, 150), (0x719du, 1), .. QuiverPoe2Tests.EmptyHands])), Convert.ToHexString(started));
        Assert.Equal(DirectionWalk.DefaultSpeed * 1.6, session.Walk.Speed, 6);

        session.Handle(DodgeReleased, 1);
        Assert.Equal(DirectionWalk.DefaultSpeed * 1.1, session.Walk.Speed, 6);
    }

    [Fact]
    public void Release_of_a_skill_key_is_framed_as_8_bytes()
    {
        var messages = InstanceSessionPoe2.Split([.. DodgeReleased, .. Stop], out int rest);

        Assert.Equal(2, messages.Count);
        Assert.Equal(DodgeReleased.Length + Stop.Length, rest);
        Assert.Equal(Poe2StartingSkills.DodgeRollId, InstanceSessionPoe2.ReadReleaseSkill(DodgeReleased));
        Assert.Null(InstanceSessionPoe2.ReadReleaseSkill(Stop));
    }

    [Fact]
    public void Walk_speed_changes_after_the_way_so_far()
    {
        var walk = new DirectionWalk(0, 0, speed: 10);
        walk.Turn(1, 0, 0);
        walk.SetSpeed(20, 1);

        Assert.Equal((30, 0), walk.Cell(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => walk.SetSpeed(0, 2));
    }

    // Live 2026-12-24 on 1.0.1: a gamepad's client with the button still held asks for the roll again, without the press flag.
    [Fact]
    public void Only_a_new_press_rolls_during_a_sprint()
    {
        var session = InWorld();
        session.Handle(East, 0);
        session.Handle(DodgeUse, 0);
        session.Tick(0.5);
        Assert.True(session.Sprinting);

        Assert.Empty(session.Handle(Convert.FromHexString("01A500000001030000FF100000003DFFFFFFFE"), 2.2));
        Assert.Null(session.RollEnd);
        Assert.True(session.Sprinting);
        Assert.Equal("01C8", Convert.ToHexString(session.Handle(DodgeUse, 2.3).Single(), 0, 2));
    }

    [Theory]
    [InlineData(0.55, false, false)]
    [InlineData(0.6, false, false)]
    [InlineData(0.62, false, true)]
    [InlineData(0.7, false, true)]
    [InlineData(0.55, true, false)]
    [InlineData(0.7, true, true)]
    public void A_roll_let_go_round_the_sprints_start_leaves_a_plain_walk(double release, bool oneTick, bool sprinted)
    {
        var s = InWorld();
        s.Handle(East, 0);
        s.Handle(DodgeUse, 0.1);
        var sent = new List<byte[]>();
        if (oneTick) sent.AddRange(s.Tick(release - 0.001));
        else for (double t = 0.15; t < release - 0.001; t += 0.01) sent.AddRange(s.Tick(t));
        Assert.Equal(sprinted, s.Sprinting);
        sent.AddRange(s.Handle(DodgeReleased, release));
        Assert.False(s.Sprinting);
        for (double t = release + 0.01; t < 2; t += 0.01) sent.AddRange(s.Tick(t));
        Assert.Equal(sprinted ? 1 : 0, Hex(sent).Count(h => h == Convert.ToHexString(SprintStats(true))));
        Assert.Equal(sprinted ? 1 : 0, Hex(sent).Count(h => h == Convert.ToHexString(SprintStats(false))));
        Assert.Equal(DirectionWalk.DefaultSpeed, s.Walk.Speed);
        int at = s.Walk.Cell(2).X;
        s.Handle(Stop, 2);
        s.Handle(East, 2.1);
        for (double t = 2.12; t < 3.1; t += 0.02) sent.AddRange(s.Tick(t));
        Assert.Equal(at + 38, s.Walk.Cell(3.1).X);     // the stop walked one frame (1.2 cells) on: official server, 28 Dec, 1.0.1, DirectionWalk.StopOnTheBeat
    }
}
