using System.Buffers.Binary;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The camp's crafting stations on build 26744644 (PORTING-POE2.md, wave 106; static, not seen live).
/// <para><b>Salvage Bench.</b> S→C <c>0x98</c> kind <see cref="SalvageBenchUi"/> (the dispatcher 0x142120660, case
/// 0x142121b61) tells the listeners at local player +0x3b50 {first u32, first u32 ≠ 0}. The Salvage Bench window (game
/// UI +0x960, built by 0x141006540 → 0x140ddfdf0, local player hooked by 0x140de0da0) listens there (0x140de1240: shown),
/// plays "FourSalvageBench" and puts the cursor in mode 0xd (0x140de12a0 → 0x1417685b0). A click on an item in an item
/// grid in that mode (0x14043cc80, at 0x14043f747) runs the client's check 0x141f36ca0 (main inventory or the expanded
/// one; an ItemClasses row that can be salvaged; quality or a socket) and sends C→S <see cref="SalvageId"/>, plays
/// "FourSalvage" and waits (grid +0x348 = 4). Closing the window sends C→S <see cref="CloseUiId"/> (wire 0x371) with the kind 0x47
/// (0x140de114b).</para>
/// <para><b>Forgemaster's Bench</b> (three to one, "RecipeBenchWindow"; build 27491293, static). S→C <c>0x98</c> kind
/// <see cref="ReforgingBenchUi"/> without arguments tells the listeners at local player +0x3a10, where the window
/// 0x140f7c890 subscribes itself (0x140f7cfb0). Its inventories are Inventories rows 91 ThreeToOneInput (6 × 4, a slot
/// every second column) and 89 ThreeToOneOutput. A Ctrl + click (0x14050c5f0) sends <see cref="ThreeToOneMoveId"/>, the
/// button <see cref="ThreeToOneConfirmId"/> (0x140f9ff90) when the client's own check 0x14212e530 passes.</para>
/// <para><b>Well of Souls</b> ("UnveilingWindow"): kind <see cref="WellOfSoulsUi"/> (listeners +0x2a90), Inventories row 33.
/// Reveal <see cref="RevealId"/>, the answer S→C <see cref="RevealOptionsId"/> (reader 0x142b4be70, kept at player +0x8748,
/// shown by 0x140f56e80), <see cref="RerollId"/> while the unrevealed modifier has rerolls left (its stat
/// veiled_mod_X_remaining_rerolls) and <see cref="ChooseId"/>.</para>
/// <para><b>Reforging Bench</b> of the Conquerors league: kind <see cref="LeagueBenchUi"/> (listeners +0x4c90), row 131.
/// Its button sends <see cref="LeagueReforgeId"/>; a Forgemark is put on an item with <see cref="ForgemarkId"/>
/// (0x1405a35f0) from the inventory.</para>
/// <para><b>Gem Reshaping</b> ("GemRecycling"): kind <see cref="GemReshapingUi"/>, opened by an NPC's option, Inventories row
/// 133. Its button (0x140ee73e0) sends <see cref="GemReshapeId"/> when the client's own check 0x14212df10 passes and the gold
/// is enough (0x140ee7dc0).</para>
/// <para><b>Instilling</b>: kind <see cref="InstillingUi"/>, opened by an NPC's option, Inventories rows 36 (the emotions, cells
/// 0 to 2) and 37 (the item). Its button (0x140558ec0) sends <see cref="InstilId"/> after the check 0x14212a8a0; a Ctrl + click
/// and the emptying of the window (0x140559270) send <see cref="InstilMoveId"/>.</para>
/// </summary>
public static class InstanceBenchesPoe2
{
    /// <summary>The <see cref="InstanceWaypointsPoe2.OpenUi"/> kind of the Salvage Bench window (the bench's object first).</summary>
    public const byte SalvageBenchUi = 0x47;

    /// <summary>The <see cref="InstanceWaypointsPoe2.OpenUi"/> kind of the Forgemaster's Bench (three to one): 0x45 on build
    /// 27491293 (0x3e, noted for build 26744644, opens another panel there).</summary>
    public const byte ReforgingBenchUi = 0x45;

    /// <summary>The <see cref="InstanceWaypointsPoe2.OpenUi"/> kinds of the Well of Souls and of the league's Reforging Bench.</summary>
    public const byte WellOfSoulsUi = 0x1d, LeagueBenchUi = 0x56;

    /// <summary>The kind of the Gem Reshaping window ("GemRecycling", an NPC's option on 1.0).</summary>
    public const byte GemReshapingUi = 0x57;

    /// <summary>C→S 0x7a (11 bytes, class 0x1434fb8a0, writer 0x141f473a0): u8 route, u32 BE inventory (the grid's
    /// +0x6f0), u32 BE item. Salvage that item. Framed by <see cref="InstanceSessionPoe2.Split"/>.</summary>
    public const ushort SalvageId = 0x7a;
    public const int SalvageLength = 11;

    /// <summary>C→S code 0x36e, wire 0x371 on build 26744644 (4 bytes, class 0x14339fd58): u8 route, u8 the
    /// <see cref="InstanceWaypointsPoe2.OpenUi"/> kind of the window closed. The client sends 0x371; the ids from 0x2f1 up
    /// are 3 higher on the wire (<see cref="Poe2WireIds.Client055f"/>) and the split hands the session the code id, as for
    /// the passive tree's wire 0x364 / 0x365 (code 0x361 / 0x362, wave 93). Framed by <see cref="InstanceSessionPoe2.Split"/>.</summary>
    public const ushort CloseUiId = 0x36e;
    public const int CloseUiLength = 4;

    /// <summary>C→S 0x10a (8 bytes): a Ctrl + click with the Reforging Bench open.</summary>
    public const ushort ThreeToOneMoveId = 0x10a;

    /// <summary>C→S 0x2cd (wire 0x2ee, 3 bytes): the Forgemaster's Bench's button.</summary>
    public const ushort ThreeToOneConfirmId = 0x2cd;

    /// <summary>C→S 0x113 (wire 0x125, 8 bytes): a Ctrl + click with the Well of Souls open: u8 route, u32 BE item, u8 1 from
    /// the main inventory, 0 from the well.</summary>
    public const ushort WellMoveId = 0x113;

    /// <summary>C→S 0x278, 0x279, 0x27b (wire 0x298, 0x299, 0x29b): Reveal, reroll the options (both only the route) and
    /// take the option of the index (u8).</summary>
    public const ushort RevealId = 0x278, RerollId = 0x279, ChooseId = 0x27b;

    /// <summary>S→C 0x27a (wire 0x29a): the options of the unrevealed modifier.</summary>
    public const ushort RevealOptionsId = 0x27a;

    /// <summary>C→S wire 0x121 (1.0 only, 9 bytes): a Ctrl + click with the league's bench open: u8 route, u32 BE item, u8 from
    /// the expanded inventory, u8 from the bench (both 0: from the main inventory).</summary>
    public const ushort LeagueMoveId = 0x8121;

    /// <summary>C→S wire 0x26d (1.0 only, 3 bytes): the league bench's Reforge.</summary>
    public const ushort LeagueReforgeId = 0x826d;

    /// <summary>C→S wire 0x9d (1.0 only, 23 bytes): a Forgemark on a modifier: u8 route, then u32 BE the used item's
    /// inventory and id, the target's inventory and id, and the modifier's index among the target's explicits.</summary>
    public const ushort ForgemarkId = 0x809d;

    /// <summary>C→S wire 0x122 (1.0 only, 9 bytes): a Ctrl + click with the Gem Reshaping window open, laid out as
    /// <see cref="LeagueMoveId"/>; wire 0x26e (3 bytes): its Reshape.</summary>
    public const ushort GemMoveId = 0x8122, GemReshapeId = 0x826e;

    /// <summary>The kind of the Verisium Anvil's window (VerisiumSmithingWindow).</summary>
    public const byte AnvilUi = 0x50;

    /// <summary>C→S 0x109 (wire 0x117, 8 bytes): a Ctrl + click with the anvil's window open (0x14050daa1): u8 route, u32 BE item, u8
    /// bit 7 from the main inventory, 0 from the anvil. 0x17e (wire 0x190, 3 bytes, 0x14063bba0): its Forge button.</summary>
    public const ushort AnvilMoveId = 0x109, ForgeId = 0x17e;

    /// <summary>The kind of the Instilling window.</summary>
    public const byte InstillingUi = 0x22;

    /// <summary>C→S 0x114 (wire 0x126, 14 bytes): a Ctrl + click with the Instilling window open: u8 route, u32 BE item, u8 from the
    /// player's inventory, u8 the item's slot (0: the emotions'), u8 and u32 BE the inventory and tab of the other side.</summary>
    public const ushort InstilMoveId = 0x114;

    /// <summary>C→S 0x29f (wire 0x2bf, 7 bytes): the Instilling window's button, u8 route and u32 0.</summary>
    public const ushort InstilId = 0x29f;

    /// <summary>The Inventories rows of the benches (the inventory id is row + 1).</summary>
    public const int ThreeToOneInputRow = 91, ThreeToOneOutputRow = 89, WellRow = 33, LeagueBenchRow = 131, GemReshapingRow = 133,
        EmotionRow = 36, InstilledRow = 37, AnvilRow = 16;

    public readonly record struct BenchMove(ushort Message, uint ItemId, bool FromMain, bool FromOutput);

    /// <summary>Reads a Ctrl + click with a bench open (<see cref="ThreeToOneMoveId"/>, <see cref="WellMoveId"/>,
    /// <see cref="LeagueMoveId"/>), or null.</summary>
    public static BenchMove? ReadMove(ReadOnlySpan<byte> m)
    {
        if (m.Length < 8) return null;
        ushort id = BinaryPrimitives.ReadUInt16BigEndian(m);
        return id switch
        {
            ThreeToOneMoveId => new(id, BinaryPrimitives.ReadUInt32BigEndian(m[5..]), m[4] != 0, m[3] != 0),
            WellMoveId => new(id, BinaryPrimitives.ReadUInt32BigEndian(m[3..]), m[7] != 0, false),
            AnvilMoveId => new(id, BinaryPrimitives.ReadUInt32BigEndian(m[3..]), (m[7] & 0x80) != 0, false),
            LeagueMoveId or GemMoveId when m.Length >= 9 => new(id, BinaryPrimitives.ReadUInt32BigEndian(m[3..]), m[7] == 0 && m[8] == 0, false),
            InstilMoveId when m.Length >= 9 => new(id, BinaryPrimitives.ReadUInt32BigEndian(m[3..]), m[7] != 0, m[8] != 0),
            _ => null,
        };
    }

    public readonly record struct Forgemark(uint InventoryId, uint ItemId, uint TargetInventoryId, uint TargetId, uint ModIndex);

    /// <summary>Reads C→S <see cref="ForgemarkId"/>, or null.</summary>
    public static Forgemark? ReadForgemark(ReadOnlySpan<byte> m) =>
        m.Length >= 23 && BinaryPrimitives.ReadUInt16BigEndian(m) == ForgemarkId
            ? new(BinaryPrimitives.ReadUInt32BigEndian(m[3..]), BinaryPrimitives.ReadUInt32BigEndian(m[7..]), BinaryPrimitives.ReadUInt32BigEndian(m[11..]),
                BinaryPrimitives.ReadUInt32BigEndian(m[15..]), BinaryPrimitives.ReadUInt32BigEndian(m[19..]))
            : null;

    /// <summary>S→C <see cref="RevealOptionsId"/>: u8 route, u8 count, then per option u16 BE Mods HASH16, u8 flags and a signed
    /// compact value per stat of the row.</summary>
    public static byte[] RevealOptions(IReadOnlyList<ItemMod> options)
    {
        var w = new LoginWriter().U16(RevealOptionsId).U8(0).U8((byte)options.Count);
        foreach (var mod in options)
        {
            w.U16(mod.Hash).U8(mod.Flags);
            foreach (int value in mod.Values) InstanceProtocol.CompactInt(w, value);
        }
        return w.ToArray();
    }

    public readonly record struct Salvage(uint InventoryId, uint ItemId);

    /// <summary>Reads C→S <see cref="SalvageId"/>, or null.</summary>
    public static Salvage? ReadSalvage(ReadOnlySpan<byte> m) =>
        m.Length >= SalvageLength && BinaryPrimitives.ReadUInt16BigEndian(m) == SalvageId
            ? new Salvage(BinaryPrimitives.ReadUInt32BigEndian(m[3..]), BinaryPrimitives.ReadUInt32BigEndian(m[7..]))
            : null;

    /// <summary>Reads C→S <see cref="CloseUiId"/>: the kind closed, or null.</summary>
    public static byte? ReadCloseUi(ReadOnlySpan<byte> m) =>
        m.Length >= CloseUiLength && BinaryPrimitives.ReadUInt16BigEndian(m) == CloseUiId ? m[3] : null;

    /// <summary>S→C 0x98: opens the Salvage Bench window for the bench object.</summary>
    public static byte[] OpenSalvageBench(uint benchObject) => InstanceWaypointsPoe2.OpenUi(SalvageBenchUi, benchObject);
}
