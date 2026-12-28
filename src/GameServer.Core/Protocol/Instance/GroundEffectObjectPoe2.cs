namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// A ground effect object as the server creates it with S→C 0x2f7 (PORTING-POE2.md, wave 81; decoded statically on Steam
/// build 26744644, not yet seen live). The type is <c>Metadata/Effects/Spells/ground_effects/VisibleServerGroundEffect</c>
/// (its .ot: BaseEvents, Positioned (object_size 0, not blocking), Animated, GroundEffect (object_type "Server"), Buffs,
/// and a client Render hiding buff visuals); ServerOnlyGroundEffect is <c>server_only</c> and ClientOnlyGroundEffect
/// <c>client_only</c>, neither sent. Its components in deserialize order are Positioned, BaseEvents, Animated,
/// GroundEffect, Buffs:
/// <list type="bullet">
/// <item>Positioned: the monsters' 17 bytes (i32 x, i32 y, f32 rotation, u16 team, three u8);</item>
/// <item>Animated: u8 0, or u8 1 and the `WStr32` .ao (the GroundEffects row's first AOFile; whether the client also
/// sets it from the row is not traced, so it is sent);</item>
/// <item>GroundEffect, the creation reader <c>0x141d8ae80</c> (component vtable <c>0x1434df038</c> slot 19; name getter
/// <c>0x141d889b0</c> → "GroundEffect"; its writer <c>0x141d8a9f0</c> mirrors it): u16 GroundEffects row (checked
/// against the table's row count, stride 0xeb, stored at +0x38), then <c>0x141d8ab30</c>: u8 flags, u32 the f32 time
/// left in seconds (+0x58; the constructor's default is +infinity, the tick 0x141d891e0 counts it down and at 0 ends the
/// effect with its EndEffect "fadeout"), then per flag: bit 0 u8 radius (+0x48, in grid cells: the tick compares it
/// with the distance between grid positions), bit 1 u16 (+0x54), bit 2 u8 (+0x50), bit 3 u8 (+0x4c), bit 4 three u32
/// (+0x28, +0x2c, +0x34: a radius growth over time, read by 0x141d89980); bit 5 → +0x5d (fading), bit 6 → +0x5e (the
/// constructor sets it to 1, so the server's writer sends it). Then, when the type has Animated (its index at the
/// definition's +0x14 is not -1), u8 (+0x66) and u32 f32 (+0x68), passed to the Animated object's play call
/// (0x141d51080) as the animation and its start time;</item>
/// <item>Buffs: u16 0 (no buffs), as the monsters'.</item>
/// </list>
/// Then the tasks byte. The flags byte 0x02 puts the object in the wake zone.
/// <para>1.0 (build 27491293) reads more, and the layout above made its client fail with "Buffer Underflow" (five times on
/// 2026-12-24). Its VisibleServerGroundEffect.ot has a sixth component, <b>Stats</b>, after Buffs. The GroundEffect reader
/// <c>0x1420d6e40</c> (writer <c>0x1420d6850</c>) takes the row, then <c>0x1420d6990</c> (writer <c>0x1420d6570</c>): u16
/// flags, the f32 time left (+0x7c), a new f32 (+0x78) the tick <c>0x1420d4ee0</c> multiplies the elapsed time by (the
/// constructor sets 1), then per flag bits 0 to 4 as before, bit 5 a second growth, bit 6 → +0x51, bit 7 → +0x81
/// (fading), bit 8 → +0x82 (the constructor sets it to 1, as the old bit 6), bit 9 → +0x91. A growth (0x1420d5510, 0x1420cf770) is
/// i32 percent a second, i32 percent at most and f32 the seconds it has grown, which the client counts on (0x14256ecc0): the radius
/// is the byte times 1 + most x min(1, seconds x a second / most). The animation's u8 and f32
/// follow as before.</para>
/// </summary>
/// <param name="EffectRow">The GroundEffects row (its kind and art).</param>
/// <param name="RadiusCells">The radius in grid cells (1 to 255).</param>
/// <param name="Seconds">The time left (seconds; infinity: until removed).</param>
/// <param name="Model">The .ao Animated loads, or null.</param>
/// <param name="Grows">How much the radius grows, in percent of it a second and at most (1.0 only).</param>
public sealed record GroundEffectObjectPoe2(int GridX, int GridY, ushort EffectRow, double RadiusCells, float Seconds,
    string? Model = null, ushort Team = 0, (int PerSecond, int Most) Grows = default)
{
    public const string TypePath = "Metadata/Effects/Spells/ground_effects/VisibleServerGroundEffect";

    public static readonly string[] Components = Poe2Build.Is100
        ? ["Positioned", "BaseEvents", "Animated", "GroundEffect", "Buffs", "Stats"]
        : ["Positioned", "BaseEvents", "Animated", "GroundEffect", "Buffs"];

    /// <summary>GroundEffect's flags: bit 0 the radius byte follows; the other is the one the constructor sets (0.5.5's
    /// bit 6, 1.0's bit 8).</summary>
    public const ushort RadiusFlag = 0x01, GrowthFlag = 0x10, DefaultFlag = 0x40, DefaultFlag100 = 0x100;

    public byte RadiusByte => (byte)Math.Clamp((int)Math.Round(RadiusCells), 1, 255);

    /// <summary>The GroundEffect component's creation data. (Slot 22, <c>0x141d8ae40</c>, reads the same data without the
    /// row and ends the effect when the time left is 0: likely the component update; not used.)</summary>
    public byte[] GroundEffectData()
    {
        var w = new BlobWriter();
        WriteGroundEffect(w);
        return w.ToArray();
    }

    void WriteGroundEffect(BlobWriter w)
    {
        w.U16(EffectRow);
        bool grows = Poe2Build.Is100 && Grows is { PerSecond: > 0, Most: > 0 };
        if (Poe2Build.Is100) w.U16((ushort)(RadiusFlag | DefaultFlag100 | (grows ? GrowthFlag : 0))).F32(Seconds).F32(1);    // the time runs at its own rate
        else w.U8(RadiusFlag | DefaultFlag).F32(Seconds);
        w.U8(RadiusByte);
        if (grows) w.I32(Grows.PerSecond).I32(Grows.Most).F32(0);
        w.U8(0).F32(0);     // Animated is there: the animation and its start time
    }

    public byte[] Blob()
    {
        var w = new BlobWriter();
        w.U8(0x02);         // object flags: in the wake zone
        w.U8(0);            // base data entry count
        foreach (string c in Components)
        {
            switch (c)
            {
                case "Positioned": w.I32(GridX).I32(GridY).F32(0).U16(Team).U8(0).U8(0).U8(0); break;
                case "Animated": if (Model is null) w.U8(0); else w.U8(1).WStr32(Model); break;
                case "GroundEffect": WriteGroundEffect(w); break;
                case "Buffs": w.U16(0); break;
                case "Stats": w.Stats(null).U32(0).U8(0).U8(0); break;
                // BaseEvents: no data.
            }
        }
        w.U8(0);            // tasks
        return w.ToArray();
    }
}
