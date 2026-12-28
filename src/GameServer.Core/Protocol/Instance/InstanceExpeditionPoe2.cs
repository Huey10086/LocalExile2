using System.Buffers.Binary;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The messages of the client's expedition ruleset (1.0, build 27491293; Agents/docs/poe2-quests-act3-4.md, "The explosives").
/// The headers are big-endian, the ruleset's own bytes little-endian.</summary>
public static class InstanceExpeditionPoe2
{
    /// <summary>S→C (wire 0x25, reader 0x14253b710): adds a ruleset: u8 route, u8 Rulesets row, u32 the number it gets.</summary>
    public const ushort AddRulesetId = 0x20;

    /// <summary>S→C (wire 0x336, reader 0x142170710): u8 route, u8 the ruleset's number, u16 length, its bytes.</summary>
    public const ushort RulesetDataId = 0x30f;

    /// <summary>C→S (wire 0x337, writer 0x1421704c0): u8 route, u16 the ruleset's number, u16 length, its bytes.</summary>
    public const ushort RulesetInputId = 0x310;

    public static byte[] AddRuleset(byte row, uint number) => new LoginWriter().U16(AddRulesetId).U8(0).U8(row).U32(number).ToArray();

    /// <summary>Kind 8: the corners of the rectangle the player must be in or near (0x1419da050).</summary>
    public static byte[] Bounds(byte number, (int X, int Y) low, (int X, int Y) high) => Data(number, [8, .. Place(low), .. Place(high)]);

    /// <summary>Kind 0, the full state, of one dig site where explosives may be placed (state 1). The first place and the two bytes after
    /// it are not established: the detonator's cell and 0.</summary>
    public static byte[] State(byte number, (int X, int Y) site, (int X, int Y) end, int explosives, IReadOnlyList<(int X, int Y)> placed) =>
        Data(number, [0, 1, 1, .. Place(site), 0, 0, .. Place(end), (byte)explosives, (byte)placed.Count, .. placed.SelectMany(Place)]);

    /// <summary>Kind 0 with the one dig site in state 0: no more placing. The client compares the state with 1 only and then reads no more
    /// than the place and the two bytes (0x1419dc3df).</summary>
    public static byte[] Closed(byte number, (int X, int Y) site) => Data(number, [0, 1, 0, .. Place(site), 0, 0]);

    /// <summary>Kind 1: the explosives placed at the one dig site.</summary>
    public static byte[] Placements(byte number, (int X, int Y) end, IReadOnlyList<(int X, int Y)> placed) =>
        Data(number, [1, 1, 0, 0, .. Place(end), (byte)placed.Count, .. placed.SelectMany(Place)]);

    /// <summary>What the player asks for: an explosive at <paramref name="At"/>, or the last one back (null).</summary>
    public readonly record struct Input(ushort Ruleset, byte Site, (int X, int Y)? At);

    /// <summary>Reads a ruleset input: kind 0 u8 site, i32 x, i32 y, u8 left (0x1419eeeb0); kind 2 u8 site, u8 left (0x1419eeda0). Null
    /// for any other.</summary>
    public static Input? ReadInput(ReadOnlySpan<byte> message)
    {
        if (message.Length < 8 || BinaryPrimitives.ReadUInt16BigEndian(message) != RulesetInputId) return null;
        ushort number = BinaryPrimitives.ReadUInt16BigEndian(message[3..]);
        var data = message[7..];
        if (data.Length != BinaryPrimitives.ReadUInt16BigEndian(message[5..])) return null;
        return data[0] switch
        {
            0 when data.Length == 11 => new(number, data[1], (BinaryPrimitives.ReadInt32LittleEndian(data[2..]), BinaryPrimitives.ReadInt32LittleEndian(data[6..]))),
            2 when data.Length == 3 => new(number, data[1], null),
            _ => null,
        };
    }

    private static byte[] Data(byte number, byte[] data) => new LoginWriter().U16(RulesetDataId).U8(0).U8(number).U16((ushort)data.Length).Bytes(data).ToArray();

    private static byte[] Place((int X, int Y) p)
    {
        byte[] b = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(b, p.X);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), p.Y);
        return b;
    }
}
