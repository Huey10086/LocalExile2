namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The action an object is already in when the client gets it, in the Actor's creation data (its third flag byte, bit 0x10: Actor +0x250; read in the 1.0.1 client, 0x14254583a).
/// The client goes on with it at once: neither 0x1c8 nor 0x1ca follows. The client's own writer (0x141c26970, 0x14223a0f0) has the same order.
/// </summary>
/// <param name="Skill">As 0x1c8 names it: one of the object's skills or a basic action; the client ends on any other (0x142546327).</param>
/// <param name="Number">Its action number, from the count the later 0x1c8 go on with.</param>
/// <param name="Target">An object's id, its own too (0x141c20fa6), or 0.</param>
/// <param name="Row">The row of Animation.dat. The object's ACT must have it, in the stance it is created in or in the top level: without a clip the client leaves the last fields unread.</param>
/// <param name="Elapsed">Seconds since it began; <paramref name="ClipTime"/>: how far its clip is.</param>
/// <param name="EmergeDelay">Only the Emerge action (0x4101) has it: what is left of emerge_delay_ms, in seconds (0x141f60f50).</param>
/// <param name="Walked">Only a walk_emerge skill (WalkEmerge, 0x3c9) has it: how long it has walked, in seconds (+0x3c0). Its class reads it before the clip (0x141c78db0).</param>
public sealed record ActingPoe2(uint Skill, ushort Number, uint Target, int X, int Y, ushort Flags, ushort Row, float Elapsed = 0, float ClipTime = 0, float Speed = 1, float? EmergeDelay = null, float? Walked = null)
{
    /// <summary>The row Emerge of Animation.dat.</summary>
    public const ushort EmergeRow = 66;

    /// <summary>The row ChangeToStance1 of Animation.dat.</summary>
    public const ushort ChangeToStance1Row = 100;

    /// <summary>The row Run: a walk_emerge's (recorded once, the burning pig's).</summary>
    public const ushort RunRow = 4;

    /// <summary>The flags of the one order for a rise that was recorded (28 Dec 2026, the Crowbell's 0x1c8, aimed at himself). What a creation record carries there was not seen.</summary>
    public const ushort RiseFlags = 0x0880;

    private const uint NoRow = 0x566;

    /// <param name="stance">The stance the object is created in: the client looks its clip up in that one.</param>
    public void Write(BlobWriter w, byte stance)
    {
        w.U32(Skill);
        // The number; a stamp of its beginning that only its hits take over (+0x128, its constructor's value); three kept answers to the usage conditions; whether its cost is
        // paid, and two flags; the time; nothing further (0x141c20ba0). Then +0x157.
        w.U16(Number).U32(uint.MaxValue).U32(Target).U32((uint)X).U32((uint)Y).U16(Flags).Zeros(3 * 4).Zeros(3).F32(Elapsed).U8(0);
        w.U8(0);
        if (Walked is { } walked) w.F32(walked);
        // The clip (0x14223a330).
        w.U8((byte)(1 | (stance != 0 ? 2 : 0) | (Speed != 1 ? 0x10 : 0) | (ClipTime != 0 ? 0x20 : 0))).U16(Row);
        if (stance != 0) w.U8(stance);
        if (Speed != 1) w.F32(Speed);
        if (ClipTime != 0) w.F32(ClipTime);
        w.U8(0);        // it moves nothing (0x1421e0410). Read only for a row whose third bool (+0x1a) is false, as Emerge's and ChangeToStance1's are; 505 of 1382 have it set
        // (A clip in the middle of a StartTargetUpdateEvent has a byte here, 0x141c26cbb. None of those used so far has one.)
        w.U32(NoRow);   // no clip of its own beside the pool's
        if (EmergeDelay is { } delay) w.F32(delay);
    }
}
