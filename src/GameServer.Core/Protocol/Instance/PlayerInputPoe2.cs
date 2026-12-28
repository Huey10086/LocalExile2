using System.Buffers.Binary;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The input device a player uses (client 1.0.1, Steam build 27643583). The client's names for it (table 0x1439920b0): 0 none,
/// 1 mouse_and_keyboard, 2 gamepad, 3 touch, 4 wasd. It names the device in the low four bits of the opening's last byte
/// (0x14251b5de; 4 live with WASD) and again with C→S 0x200 whenever it changes (0x141894c80). It goes by what the server says,
/// though: the same number in its Player component (+0x44f), read at the creation (0x1420f4f19) and from an update (0x1420f6875).
/// With 2 or 3 there, an action without an enemy as the target does not walk up to its aim
/// (0x1422211f7 → 0x141c21460, unless the stat console_enable_chase_without_target_enemy is set).
/// </summary>
public static class PlayerInputPoe2
{
    public const byte Mouse = 1, Gamepad = 2, Touch = 3, Wasd = 4;

    /// <summary>C→S 0x200 (wire 0x21b on 1.0.1): u8 route, u8 the device used from now on.</summary>
    public const ushort DeviceId = 0x200;

    /// <summary>The Player update's flag for the device (reader 0x1420f6360; the last byte of an update with only it).</summary>
    public const ushort HasDevice = 0x1000;

    /// <summary>The device of a C→S <see cref="DeviceId"/>; null for any other message and any other number.</summary>
    public static byte? ReadDevice(ReadOnlySpan<byte> m) =>
        m.Length >= 4 && BinaryPrimitives.ReadUInt16BigEndian(m) == DeviceId && m[3] <= Wasd ? m[3] : null;

    /// <summary>What the Player component holds for a device. The mouse and WASD keep the 0 they always had here: the client also tests
    /// for 1 and 4 (0x141c741e6, 0x141ed004c), so their own numbers would change how they play.</summary>
    public static byte Mode(byte device) => device is Gamepad or Touch ? device : (byte)0;

    /// <summary>S→C 0x2f9 to the Player component: u16 LE flags <see cref="HasDevice"/>, u8 mode.</summary>
    public static byte[] Update(uint playerId, byte mode) =>
        InstanceProgressionPoe2.ComponentUpdate(playerId, InstanceProgressionPoe2.PlayerComponent, [HasDevice & 0xff, HasDevice >> 8, mode]);
}
