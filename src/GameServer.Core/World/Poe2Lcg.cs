namespace GameServer.Core.World;

/// <summary>The client's small generator (build 27491293, 0x1411ef0b0): x = x · 0x41c64e6d + 0x3039, of which it takes as many bits from
/// bit 16 up as the bound needs, again while they are not below it. A roll that client and server must agree on seeds it with a sum
/// of ids.</summary>
public static class Poe2Lcg
{
    /// <summary>The first number below <paramref name="bound"/> (at most 32768) from a seed.</summary>
    public static int Below(int bound, uint seed)
    {
        if (bound < 2) return 0;
        int bits = 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)bound - 1);
        while (true)
        {
            seed = unchecked(seed * 0x41c64e6d + 0x3039);
            int value = (int)(seed >> 16 & (1u << bits) - 1);
            if (value < bound) return value;
        }
    }
}
