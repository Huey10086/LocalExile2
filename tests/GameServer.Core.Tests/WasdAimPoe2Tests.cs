using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>WASD: the input mode answered with the stance, the cursor's cell sent back, and melee attacks that start where
/// the player stands (InstanceSessionPoe2.WasdAim.cs).</summary>
public class WasdAimPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] Wasd = [0, 0x62, 0, 1], Mouse = [0, 0x62, 0, 0];
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static byte[] CursorAt(byte x, byte y) => [0, 0x62, 0, 2, 0, 0, 0, x, 0, 0, 0, y];
    static byte[] CursorOn(ushort monster) => [0, 0x62, 0, 3, 0, 0, (byte)(monster >> 8), (byte)monster];

    // Punch at a cell relative to the player, and on the monster 0x1001 at its cell.
    static byte[] PunchAt(int x, int y) => Convert.FromHexString("01A500000001020400FF00" + x.ToString("X8") + y.ToString("X8"));
    static byte[] PunchMonster(int x, int y) => Convert.FromHexString("01A500000001020400FF08000010010000" + x.ToString("X4") + y.ToString("X8"));

    // The player at (200, 200) and one zombie at (x, 200).
    static InstanceSessionPoe2 InWorld(byte[]? mode = null, int x = 206)
    {
        var zombie = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(x, 200, 100, MonsterObjectPoe2.BaseComponents));
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))), monsters: [zombie], random: new Random(1));
        if (mode is not null) session.Handle(mode, 0);
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static List<byte[]> Aims(IEnumerable<byte[]> sent) => [.. sent.Where(m => m[0] == 0x01 && m[1] == 0xdc)];

    [Fact]
    public void The_input_mode_sent_while_entering_is_answered_once_in_the_world()
    {
        var session = InWorld();
        Assert.Empty(session.Handle(Wasd, 0));

        var sent = session.Tick(0.1);

        Assert.All(InstanceSessionPoe2.StanceChange(session.PlayerId, true), m => Assert.Contains(m, sent));
        Assert.DoesNotContain(session.Tick(0.2), m => m[0] == 0x02 && m[1] == 0xa6);
    }

    static byte[] Device(byte device) => [0x02, 0x00, 0, device];
    static byte ModeOf(IEnumerable<byte[]> sent) => sent.Last(m => m.Length == 19 && m[0] == 0x02 && m[1] == 0xf9)[^1];

    [Fact]
    public void A_gamepad_keeps_its_mode_whatever_the_input_mode_says_and_WASD_comes_back_after_it()
    {
        if (!Poe2Build.Is101) return;
        var session = InWorld(Wasd);
        Assert.Equal(4, ModeOf(session.Tick(0.1)));
        session.Handle(Device(2), 0.2);
        session.Handle(Mouse, 0.21);
        Assert.Equal(2, ModeOf(session.Tick(0.3)));
        session.Handle(Wasd, 0.31);
        var sent = session.Tick(0.4);
        Assert.Equal((0, 2), (sent.Last(m => m.Length == 19 && m[0] == 0x02 && m[1] == 0xf9)[^2], ModeOf(sent)));     // no combat stance of the cursor
        session.Handle(CursorAt(210, 190), 0.41);
        Assert.Empty(Aims(session.Tick(0.45)));
        session.Handle(Device(4), 0.5);
        Assert.Equal(4, ModeOf(session.Tick(0.6)));
        session.Handle(Mouse, 0.7);             // the other order: the input mode first, then the device
        session.Handle(Wasd, 0.7);
        session.Handle(Device(2), 0.7);
        Assert.Equal(2, ModeOf(session.Tick(0.8)));
    }

    [Fact]
    public void The_stance_update_is_the_player_components_mask_stance_and_input_mode()
    {
        Assert.Equal([5, 6, 0x00, 0x14, 1, 4], InstanceSessionPoe2.StanceChange(0x1000, true)[1][13..]);
        Assert.Equal([5, 6, 0x00, 0x14, 0, 1], InstanceSessionPoe2.StanceChange(0x1000, false)[1][13..]);
    }

    [Fact]
    public void The_latest_cursor_cell_of_a_frame_is_sent_back_once()
    {
        var session = InWorld(Wasd);
        session.Tick(0.1);
        session.Handle(CursorAt(210, 190), 0.11);
        session.Handle(CursorAt(212, 188), 0.12);

        Assert.Equal([0x01, 0xdc, 0, 0, 0x10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 212, 0, 0, 0, 188], Assert.Single(Aims(session.Tick(0.2))));
        Assert.Empty(Aims(session.Tick(0.3)));
    }

    [Fact]
    public void A_cursor_on_a_monster_turns_the_player_to_it()
    {
        var session = InWorld(Wasd, x: 230);
        session.Handle(CursorOn(0x1001), 0.11);

        Assert.Equal(InstanceSessionPoe2.SetAimTarget(session.PlayerId, 230, 200), Assert.Single(Aims(session.Tick(0.2))));
        session.Handle(CursorOn(0x1077), 0.3);       // no such object
        Assert.Empty(Aims(session.Tick(0.4)));
    }

    [Fact]
    public void The_cursor_does_not_turn_a_dodge_roll()
    {
        var session = InWorld(Wasd);
        session.Handle(Convert.FromHexString("01A500000001030400FF0000000007FFFFFFE8"), 0.1);
        session.Handle(CursorAt(210, 190), 0.2);

        Assert.Empty(Aims(session.Tick(0.3)));
    }

    [Fact]
    public void Wasd_swings_where_the_player_stands_and_click_to_move_walks_there_first()
    {
        foreach (bool wasd in new[] { true, false })
        {
            var session = InWorld(wasd ? Wasd : Mouse);
            session.Handle(PunchAt(60, 0), 0);
            session.Handle(Release, 0);
            var sent = Enumerable.Range(1, 30).SelectMany(i => session.Tick(i * 0.05)).ToList();

            Assert.Equal(wasd, session.Walk.Cell(1.5) == (200, 200));
            if (wasd) Assert.True(session.MonsterLife(0) < 100, "the monster in front of the player is not hit");
        }
    }

    [Fact]
    public void Wasd_swings_towards_a_clicked_monster_out_of_reach_without_walking_to_it()
    {
        var session = InWorld(Wasd, x: 240);
        var use = session.Handle(PunchMonster(240, 200), 0);
        session.Handle(Release, 0);
        for (int i = 1; i <= 30; i++) session.Tick(i * 0.05);

        // At the ground towards it: with the monster as the action's target the client walks up to it.
        Assert.Equal(InstanceSkillsPoe2.ActionStarted(session.PlayerId, 200, 200, 240, 200, 0x102, 0x0400, sequence: 0x8001), Assert.Single(use));
        Assert.Equal((200, 200), session.Walk.Cell(1.5));
        Assert.Equal(100, session.MonsterLife(0));
    }

    // The same uses from the gamepad's button 1.
    static byte[] Pad(byte[] use) { use[9] = 1; return use; }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_gamepad_swings_towards_a_targeted_monster_out_of_reach_without_walking_to_it(bool held)
    {
        if (!Poe2Build.Is101) return;
        var session = InWorld(Wasd, x: 240);
        session.Handle(Device(2), 0);
        var sent = session.Handle(Pad(PunchMonster(240, 200)), 0).ToList();
        if (!held) session.Handle(Release, 0);
        for (int i = 1; i <= 30; i++) sent.AddRange(session.Tick(i * 0.05));

        var swings = sent.Where(m => m[0] == 0x01 && m[1] == 0xc8).ToList();
        Assert.Equal(held ? 3 : 1, swings.Count);
        Assert.All(swings, m => Assert.Equal(InstanceSkillsPoe2.ActionStarted(session.PlayerId, 200, 200, 240, 200, 0x102, 0x0440, sequence: 0x8001)[..^3], m[..^3]));
        Assert.Equal((200, 200), session.Walk.Cell(1.5));
        Assert.Equal(100, session.MonsterLife(0));
    }

    // With the stick at rest a gamepad aims a few cells away or at the player itself: within the weapon's reach the client leaves the
    // step out, so the action is aimed farther along the same way.
    [Theory]
    [InlineData(4, 0, 230, 200)]
    [InlineData(-3, 4, 182, 224)]
    [InlineData(60, 0, 260, 200)]
    [InlineData(0, 0, 200, 230)]        // the way it faces
    public void A_gamepad_swing_at_nothing_is_aimed_beyond_the_weapons_reach(int x, int y, int toX, int toY)
    {
        if (!Poe2Build.Is101) return;
        var session = InWorld(Wasd, x: 400);
        session.Handle(Device(2), 0);
        session.Handle(Pad(PunchAt(0, 50)), 0);         // it faces +y
        session.Handle(Release, 0);
        for (int i = 1; i <= 30; i++) session.Tick(i * 0.05);

        var swing = Assert.Single(session.Handle(Pad(PunchAt(x, y)), 2), m => m[0] == 0x01 && m[1] == 0xc8);
        Assert.Equal(InstanceSkillsPoe2.ActionStarted(session.PlayerId, 200, 200, toX, toY, 0x102, 0x0440, sequence: 0x8001)[..^3], swing[..^3]);
        // The mouse and WASD aim where they aim.
        var wasd = InWorld(Wasd, x: 400);
        if ((x, y) != (0, 0)) Assert.Equal(InstanceSkillsPoe2.ActionStarted(session.PlayerId, 200, 200, 200 + x, 200 + y, 0x102, 0x0400, sequence: 0x8001), Assert.Single(wasd.Handle(PunchAt(x, y), 0), m => m[0] == 0x01 && m[1] == 0xc8));
    }

    [Fact]
    public void A_gamepad_hits_a_targeted_monster_in_reach()
    {
        if (!Poe2Build.Is101) return;
        var session = InWorld(Wasd);
        session.Handle(Device(2), 0);
        session.Handle(Pad(PunchMonster(206, 200)), 0);
        session.Handle(Release, 0);
        for (int i = 1; i <= 20; i++) session.Tick(i * 0.05);

        Assert.True(session.MonsterLife(0) < 100);
        Assert.Equal((200, 200), session.Walk.Cell(1));
    }

    [Fact]
    public void Wasd_hits_a_clicked_monster_in_reach()
    {
        var session = InWorld(Wasd);
        session.Handle(PunchMonster(206, 200), 0);
        session.Handle(Release, 0);
        for (int i = 1; i <= 20; i++) session.Tick(i * 0.05);

        Assert.True(session.MonsterLife(0) < 100);
        Assert.Equal((200, 200), session.Walk.Cell(1));
    }

    [Fact]
    public void A_held_wasd_attack_at_a_far_place_swings_again_and_again_where_the_player_stands()
    {
        var session = InWorld(Wasd, x: 240);
        session.Handle(PunchAt(60, 0), 0);
        int swings = Enumerable.Range(1, 40).SelectMany(i => session.Tick(i * 0.05)).Count(m => m[0] == 0x01 && m[1] == 0xc8);

        Assert.Equal(3, swings);                       // 606 ms each, 2 s
        Assert.Equal((200, 200), session.Walk.Cell(2));
    }
}
