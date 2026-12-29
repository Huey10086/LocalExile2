using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Tests;

/// <summary>A sprint with click-to-move (InstanceSessionPoe2.WasdSprint.cs, ClicksToMove). The client runs towards the cursor while the roll's
/// key is held, and says so with 0x63 only once it has is_sprinting: so the server starts the sprint out of the roll without a walk.
/// The player rolls east from (200, 200), a second long.</summary>
public class ClickSprintPoe2Tests
{
    const uint MoveSkill = InstanceSessionPoe2.ClickMoveSkill, RollSkill = Poe2StartingSkills.DodgeRollId;
    static readonly byte[] KeyDown = Convert.FromHexString("02E60001"), KeyUp = Convert.FromHexString("02E60000");
    static readonly byte[] ButtonUp = Convert.FromHexString("01AD00" + MoveSkill.ToString("X8") + "00"), HeldUseUp = Convert.FromHexString("01AC00");

    static byte[] Use(uint skill, int x, int y) => Convert.FromHexString("01A500" + skill.ToString("X8") + "0400FF00" + x.ToString("X8") + y.ToString("X8"));

    static byte[] Towards(int dx, int dy)
    {
        var writer = new LoginWriter().U16(InstanceMovementPoe2.DirectionMoveId).U8(0);
        foreach (int value in new[] { dx, dy, 0, 0 }) InstanceProtocol.CompactInt(writer, value);
        return writer.U8(1).ToArray();
    }

    // As the client enters with click-to-move: its opening names the mouse, and it sends no input mode.
    static InstanceSessionPoe2 InWorld(byte device = PlayerInputPoe2.Mouse)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior)))) { ClientDevice = device };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        session.Tick(0);
        return session;
    }

    static List<(double At, byte[] Message)> Run(InstanceSessionPoe2 session, double from, double to)
    {
        var sent = new List<(double, byte[])>();
        for (int i = (int)Math.Round(from * 100) + 1; i <= (int)Math.Round(to * 100); i++)
            sent.AddRange(session.Tick(i / 100.0).Select(m => (i / 100.0, m)));
        return sent;
    }

    static List<byte[]> Roll(InstanceSessionPoe2 session, double at) => [.. session.Handle(KeyDown, at), .. session.Handle(Use(RollSkill, 16, 0), at)];

    // The key held; the client runs towards the cursor from a frame after it is told of the sprint.
    static List<(double At, byte[] Message)> Sprint(InstanceSessionPoe2 session, double until)
    {
        var sent = Roll(session, 0).Select(m => (0.0, m)).ToList();
        sent.AddRange(Run(session, 0, 0.45));
        sent.AddRange(session.Handle(Towards(180, 0), 0.45).Select(m => (0.45, m)));
        sent.AddRange(Run(session, 0.45, until));
        return sent;
    }

    static bool Is(byte[] m, ushort id) => (m[0] << 8 | m[1]) == id;

    static double? FirstWith(List<(double At, byte[] Message)> sent, uint stat, int value) =>
        sent.Where(m => Is(m.Message, 0x1d3) && Has(m.Message, stat, value)).Select(m => (double?)m.At).FirstOrDefault();

    static bool Has(byte[] update, uint key, int value) =>
        update.AsSpan(15).IndexOf(InstanceCombatPoe2.StatsUpdate(1, [(key, value)]).AsSpan(15)) >= 0;

    static byte[] KeyTold(InstanceSessionPoe2 session, bool held) => InstanceSessionPoe2.SprintState(session.PlayerId, held);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]      // the roll cancels the walk to a click
    public void The_key_held_sprints_towards_the_cursor(bool walking)
    {
        var session = InWorld();
        if (walking) session.Handle(Use(MoveSkill, 100, 0), 0);
        var sent = Sprint(session, 1.3);
        Assert.Equal(KeyTold(session, true), Assert.Single(sent, m => Is(m.Message, InstanceSessionPoe2.SprintStateId)).Message);
        Assert.True(sent.FindIndex(m => Is(m.Message, InstanceSessionPoe2.SprintStateId)) < sent.FindIndex(m => Is(m.Message, 0x1c8)));
        Assert.InRange(FirstWith(sent, InstanceSessionPoe2.IsSprintingStat, 1)!.Value, 0.42, 0.44);
        Assert.InRange(FirstWith(sent, InstanceSessionPoe2.SprintTurnLimitStat, 1)!.Value, 0.48, 0.50);
        Assert.InRange(FirstWith(sent, InstanceSessionPoe2.MoveSpeedFromSprintStat, 50)!.Value, 1.0, 1.02);
        Assert.True(session.Sprinting);
        var from = session.Walk.Cell(1.3);
        Assert.InRange(session.Walk.Cell(2.3).X - from.X, 54, 57);
    }

    [Fact]
    public void The_mode_changed_to_it_sprints_too()
    {
        var session = InWorld(PlayerInputPoe2.Wasd);
        session.Handle([0, 0x62, 0, 1], 0);
        session.Handle([0, 0x62, 0, 0], 0);
        Sprint(session, 1);
        Assert.True(session.Sprinting);
    }

    // The messages of a held mouse button as recorded on 2026-12-28 (13:48:02): the Move again every 80 ms, the button's attack instead when
    // the cursor passes a monster, and re-aims of the roll. The button is still down when the key goes up: the player walks on.
    [Fact]
    public void The_mouse_button_held_all_along_changes_nothing_and_walks_on_after_it()
    {
        var session = InWorld();
        session.Handle(Use(MoveSkill, 40, 0), 0);
        Run(session, 0, 0.2);
        session.Handle(KeyDown, 0.2);
        session.Handle(Convert.FromHexString("01A500000001030440FF000000002800000000"), 0.2);
        double sprints = 0;
        for (int i = 21; i <= 300; i++)
        {
            double t = i / 100.0;
            if (i % 8 == 0)
            {
                session.Handle(i % 24 == 0 ? Convert.FromHexString("01A500000001040000FF18000010120000041E00000224")
                    : Convert.FromHexString("01A500200029090000FF100000002800000000"), t);
                session.Handle(Convert.FromHexString("01A800000000280000000000000103"), t);
            }
            session.Tick(t);
            if (session.Sprinting && sprints == 0) session.Handle(Towards(180, 0), sprints = t);
        }
        Assert.InRange(sprints, 0.62, 0.64);
        Assert.True(session.Sprinting);
        session.Handle(KeyUp, 3);
        session.Handle(Towards(0, 0), 3.03);
        session.Handle(Convert.FromHexString("01A500200029090000FF100000000000000028"), 3.08);
        var from = session.Walk.Cell(3.08);
        Run(session, 3.08, 4);
        Assert.False(session.Sprinting);
        Assert.InRange(session.Walk.Cell(4).Y - from.Y, 32, 36);
    }

    [Fact]
    public void Let_go_it_runs_out()
    {
        var session = InWorld();
        Sprint(session, 1.3);
        var from = session.Walk.Cell(1.3);
        Assert.Contains(session.Handle(KeyUp, 1.3), m => m.SequenceEqual(KeyTold(session, false)));
        Assert.False(session.Sprinting);
        session.Handle(Towards(0, 0), 1.33);
        Run(session, 1.33, 2.6);
        Assert.InRange(session.Walk.Cell(2.6).X - from.X, 19, 21);
    }

    [Fact]
    public void A_roll_tapped_starts_no_sprint()
    {
        var session = InWorld();
        Roll(session, 0);
        session.Handle(KeyUp, 0.1);
        Assert.Null(FirstWith(Run(session, 0.1, 1.5), InstanceSessionPoe2.IsSprintingStat, 1));
        Assert.False(session.Sprinting);
    }

    // The mouse button does not end it: held, it sends the Move again, and let go, the 0x1ac that follows any click.
    [Fact]
    public void A_click_on_the_ground_or_its_release_does_not_end_it()
    {
        var session = InWorld();
        session.Handle(Use(MoveSkill, 100, 0), 0);
        Roll(session, 0.1);
        session.Handle(Use(MoveSkill, 0, 100), 0.3);
        Run(session, 0.3, 0.55);
        Assert.True(session.Sprinting);
        session.Handle(Towards(180, 0), 0.55);
        Run(session, 0.55, 1.4);
        var from = session.Walk.Cell(1.4);
        Assert.Empty(session.Handle(Use(MoveSkill, 0, 100), 1.4));
        Assert.Empty(session.Handle(ReAim(0, 100), 1.45));
        session.Handle(HeldUseUp, 1.5);
        session.Handle(ButtonUp, 1.5);
        Run(session, 1.5, 2.4);
        Assert.True(session.Sprinting);
        Assert.Equal(from.Y, session.Walk.Cell(2.4).Y);
        Assert.InRange(session.Walk.Cell(2.4).X - from.X, 54, 57);
    }

    static byte[] ReAim(int x, int y) => Convert.FromHexString("01A800" + x.ToString("X8") + y.ToString("X8") + MoveSkill.ToString("X8"));

    [Fact]
    public void A_click_after_the_sprint_walks_there()
    {
        var session = InWorld();
        Sprint(session, 1.3);
        session.Handle(KeyUp, 1.3);
        session.Handle(Towards(0, 0), 1.33);
        var from = session.Walk.Cell(1.5);
        session.Handle(Use(MoveSkill, 0, 30), 1.5);
        Run(session, 1.5, 3);
        Assert.InRange(session.Walk.Cell(3).Y - from.Y, 29, 31);
    }

    // An attack held all along sends its use again every 80 ms: it neither keeps the sprint from starting nor ends it, and it comes back after it.
    [Theory]
    [InlineData(PlayerInputPoe2.Mouse)]
    [InlineData(PlayerInputPoe2.Wasd)]
    public void An_attack_held_all_along_waits_for_the_end_of_the_sprint(byte device)
    {
        var session = InWorld(device);
        if (device == PlayerInputPoe2.Wasd) session.Handle([0, 0x62, 0, 1], 0);
        var press = Convert.FromHexString("01A500000001020400FF000000001000000000");
        var again = Convert.FromHexString("01A500000001020000FF100000001000000000");
        int during = 0, after = 0;
        double sprints = 0;
        session.Handle(press, 0);
        for (int i = 1; i <= 500; i++)
        {
            double t = i / 100.0;
            var sent = new List<byte[]>();
            if (i == 95 && device == PlayerInputPoe2.Wasd) session.Handle(Towards(180, 0), t);   // with WASD a sprint needs a walk
            if (i == 100) sent.AddRange(Roll(session, t));
            if (i == 300) { sent.AddRange(session.Handle(KeyUp, t)); sent.AddRange(session.Handle(Towards(0, 0), t)); }
            if (i % 8 == 0) sent.AddRange(session.Handle(again, t));
            sent.AddRange(session.Tick(t));
            if (session.Sprinting && sprints == 0) session.Handle(Towards(180, 0), sprints = t);
            int attacks = sent.Count(m => Is(m, 0x1c8) && m.AsSpan().IndexOf(new byte[] { 0, 0, 1, 2 }) >= 0);
            if (i is > 145 and < 300) { Assert.True(session.Sprinting); during += attacks; }
            else if (i > 300) after += attacks;
        }
        Assert.InRange(sprints, 1.4, 1.45);
        Assert.Equal(0, during);
        Assert.True(after > 0);
    }

    [Fact]
    public void An_attack_ends_it()
    {
        var session = InWorld();
        Sprint(session, 1.3);
        session.Handle(Use(0x102, 7, 0), 1.3);
        Assert.False(session.Sprinting);
    }

    // The option "sprint continues with move input": the client goes on while the mouse button is held, but only once it is told that the key
    // is up; with the key down it would run to the cursor for good.
    [Fact]
    public void With_the_option_the_release_is_told_and_the_sprint_goes_on_until_the_client_stops()
    {
        var session = InWorld();
        session.Handle(Convert.FromHexString("02E80001"), 0);
        Sprint(session, 1.3);
        Assert.Contains(session.Handle(KeyUp, 1.3), m => m.SequenceEqual(KeyTold(session, false)));
        Run(session, 1.3, 1.6);
        Assert.True(session.Sprinting);
        session.Handle(Towards(0, 0), 1.6);
        Assert.False(session.Sprinting);
    }
}
