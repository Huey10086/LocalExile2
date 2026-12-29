namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// An item on the ground in PoE2, `Metadata/MiscellaneousObjects/WorldItem` (PORTING-POE2.md, wave 25; the addresses are of
/// build 27491293). The WorldItem reader (vtable 0x14393b7c0 +0x98, 0x142237930):
/// <list type="bullet">
/// <item>u32 → +0x40: whom the item is reserved for (0: nobody, and nothing follows). Otherwise u32: for how many more ms
/// (+0x44, its end +0x48; bit 31 → +0x52);</item>
/// <item>u8 flags: bit 0 → +0x50, the item is still falling; bit 1 → +0x56, no drop sounds;</item>
/// <item>u32 ItemVisualIdentity HASH16 instead of the item's own (→ +0x30), 0: the item's own;</item>
/// <item>the item data (0x1429191d0), then vtable +0xc0 (0x141990510 → 0x142237e80 → 0x142238060) with all of it.</item>
/// </list>
/// The meaning of the fields is that of the client's own writer of the same data (vtable +0x88, 0x1422377b0): the owner only
/// while its time runs, bit 0 while +0x51 ("landed") is not set. Positioned is the PoE2 player's (17 bytes).
/// </summary>
public sealed record WorldItemObjectPoe2(int GridX, int GridY, Item Item)
{
    public const string MetadataPath = "Metadata/MiscellaneousObjects/WorldItem";

    /// <summary>The quest flag that picking it up sets (a source's one-time item, <see cref="World.Poe2GemRewards"/>), kept with it between the entries
    /// into its area; null while it lies in a session, which knows the flag itself.</summary>
    public string? Once { get; init; }

    /// <summary>WorldItem's flag for an item that falls now. 0x142238060 plays the item model's animation "drop" either way:
    /// with the bit from its start and with the sounds of the drop, without it at once at its end, where the item lies.</summary>
    public const byte Falling = 1;

    /// <param name="falling">The item drops at this moment (<see cref="Falling"/>); one that lies there already does not.</param>
    public byte[] Blob(bool falling = false)
    {
        var w = new BlobWriter();
        w.U8(0x02);         // object flags: bit 1 puts it in the wake zone (drawn, targetable), as the exits
        w.U8(0);            // base data entry count
        w.I32(GridX).I32(GridY).F32(0).U16(0).U8(0).U8(0).U8(0);    // Positioned
        w.U8(0);            // Animated: none
        w.U32(0).U8(falling ? Falling : (byte)0).U32(0).Bytes(Item.Payload());              // WorldItem
        w.U8(Poe2Build.CanInteract);    // InteractionAction
        w.U8(0);            // tasks
        return w.ToArray();
    }
}