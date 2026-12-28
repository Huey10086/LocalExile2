using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>The device the player uses (<see cref="PlayerInputPoe2"/>): the client names it, and gets it back in its Player component.</summary>
public class PlayerInputPoe2Tests
{
    const byte Mouse = 1, Gamepad = 2, Wasd = 4;

    static readonly byte[] Generated = [0x00, 0x9a, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    static InstanceSessionPoe2 Session(byte device) =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30,
            Skills: Poe2StartingSkills.For(Accounts.Poe2Classes.Of(Accounts.CharacterClass.Warrior)))) { WaitForClient = false, ClientDevice = device };

    static InstanceSessionPoe2 InWorld(byte device)
    {
        var session = Session(device);
        session.Handle(Generated, 0);
        return session;
    }

    static byte[] Created(IEnumerable<byte[]> entered) => entered.First(m => (m[0] << 8 | m[1]) == InstanceProtocolPoe2.CreateObjectId);

    static byte[] Device(byte device) => [0x02, 0x00, 0, device];

    // The Player component's update with only the device: u16 LE flags 0x1000, u8.
    static byte[] Update(byte mode) => InstanceProgressionPoe2.ComponentUpdate(InstanceSessionPoe2.DefaultPlayerId, 6, [0x00, 0x10, mode]);

    [Fact]
    public void The_player_is_created_with_the_gamepad_in_one_byte_of_its_component()
    {
        var player = new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100);
        byte[] mouse = player.Blob(), pad = (player with { InputDevice = Gamepad }).Blob();
        Assert.Equal(mouse.Length, pad.Length);
        var changed = Enumerable.Range(0, pad.Length).Where(i => pad[i] != mouse[i]).ToArray();
        if (!Poe2Build.Is101) { Assert.Empty(changed); return; }
        // name 4, class 1, experience 4, 12, 8, two empty flag sets 4, then 11 bytes before it.
        Assert.Equal(PlayerObjectPoe2.PlayerOffset + 44, Assert.Single(changed));
        Assert.Equal((0, Gamepad), (mouse[changed[0]], pad[changed[0]]));
    }

    [Fact]
    public void A_client_that_connects_with_a_gamepad_gets_its_player_so()
    {
        static byte[] Create(byte device) => Created(Session(device).EnterWorld());
        Assert.Equal(Create(Mouse), Create(0));
        Assert.Equal(Create(Mouse), Create(Wasd));
        if (Poe2Build.Is101) Assert.NotEqual(Create(Mouse), Create(Gamepad));
        else Assert.Equal(Create(Mouse), Create(Gamepad));
    }

    [Fact]
    public void A_change_of_device_is_sent_once_and_back_with_the_mouse()
    {
        var session = InWorld(Mouse);
        byte[][] Sent(byte device, double now) => [.. session.Handle(Device(device), now)];
        if (!Poe2Build.Is101) { Assert.Empty(Sent(Gamepad, 1)); return; }
        Assert.Equal([Update(2)], Sent(Gamepad, 1));
        Assert.Empty(Sent(Gamepad, 2));
        Assert.Equal([Update(0)], Sent(Mouse, 3));
        Assert.Empty(Sent(Wasd, 4));            // the mouse and WASD are the same to the server, as before
        Assert.Equal([Update(2)], Sent(Gamepad, 5));
        Assert.Equal([Update(0)], Sent(Wasd, 6));
        Assert.Empty(Sent(9, 7));               // not a device
    }

    [Fact]
    public void A_change_while_the_area_loads_is_in_the_player_created_after_it()
    {
        var session = Session(Mouse);
        Assert.Empty(session.Handle(Device(Gamepad), 0));
        var entered = session.Handle(Generated, 1);
        var expected = Session(Gamepad).Handle(Generated, 1);
        Assert.Equal(Created(expected), Created(entered));
        Assert.Empty(session.Handle(Device(Gamepad), 2));
    }

    [Theory]
    [InlineData(0xff)]
    [InlineData(1)]
    public void An_attack_without_an_enemy_leaves_a_gamepad_player_on_its_cell(byte button)
    {
        var session = InWorld(button == 0xff ? Mouse : Gamepad);
        // Punch at a cell 66 cells away.
        byte[] use = [0x01, 0xa5, 0, 0, 0, 1, 2, 4, 0, button, 0, 0, 0, 0, 66, 0, 0, 0, 0];
        var started = Assert.Single(session.Handle(use, 1), m => m[0] == 0x01 && m[1] == 0xc8);
        int flags = started[13] << 8 | started[14];
        // Bit 6 on 1.0.1: bit 0 would take the step out of the swing.
        Assert.Equal(button == 0xff ? 0x0400 : Poe2Build.Is101 ? 0x0440 : 0x0401, flags);
        if (button == 0xff) return;
        for (double t = 1; t < 5; t += 0.1) { session.Tick(t); Assert.Equal((200, 200), session.PlayerCellAt(t)); }
    }
}
