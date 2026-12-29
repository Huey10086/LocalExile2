namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Which tiles (23 cells) round the player's the client is given objects of. Recorded on the official server, 28 Dec 2026, 1.0.1: 239,000 looks at
/// things that stand still, from 60 visits to 16 areas. The edge is the same for what comes and what goes and does not depend on the kind.
/// <para>Fitted on half of the visits and tried on the other half (without Freythorn): 0.9 % of the things inside were missing, 3.6 % of those outside
/// were there. It looks like a circle of ten tiles joined with the camera's picture, which is wider at its top (towards +x and +y).</para>
/// </summary>
public static class SightPoe2
{
    public const int TileCells = 23;

    /// <summary>The farthest tile of <see cref="Sees"/> in either direction.</summary>
    public const int Farthest = 23;

    // Per row of tiles, from 9 below hers to 12 above: the first and the last tile, counted from hers.
    private static readonly (int From, int To)[] Rows =
    [
        (-2, 2), (-5, 5), (-6, 6), (-7, 7), (-8, 8), (-8, 10), (-8, 12), (-9, 12), (-9, 12), (-9, 12), (-9, 12),
        (-9, 11), (-8, 10), (-8, 9), (-8, 8), (-7, 7), (-6, 6), (-5, 5), (-4, 4), (-4, 3), (-3, 2), (-3, 1),
    ];

    // The picture's top on level ground: the sum of the two offsets.
    private const int Top = 13;

    // Freythorn's, in both recorded visits and whatever the ground's height. Why it is wider is not known; none of the other 15 areas is.
    private const int FreythornTop = 23;
    private const string Freythorn = "G1_12";

    /// <summary>Whether the client has what stands <paramref name="dx"/>, <paramref name="dy"/> tiles from the player's tile.</summary>
    /// <param name="lower">How far its ground lies under hers (units of the terrain's heights, 7.8125 world units).</param>
    /// <param name="area">The area's id.</param>
    public static bool Sees(int dx, int dy, int lower = 0, string? area = null)
    {
        if (dy is >= -9 and <= 12 && Rows[dy + 9] is var row && dx >= row.From && dx <= row.To) return true;
        int up = dx + dy, top = area == Freythorn ? FreythornTop : LowerTop(lower);
        // Between the picture's sides, which part towards its top (recorded in Freythorn: 15 tiles at the bottom, 20 at 18 up).
        return up > 0 && up <= top && Math.Abs(dx - dy) <= 14.8 + 0.28 * up;
    }

    // Lower ground is seen farther up. Recorded: 20 units lower things were there to 14 (243 of 287 looks), 50 lower to 16 (11 of 11) and in part 17.
    // The line between is inferred, and the larger where in doubt: nothing may come or go in the picture. Bounded by the farthest recorded.
    private static int LowerTop(int lower) => lower < 15 ? 0 : Math.Min(FreythornTop, Top + 1 + (int)Math.Ceiling(Math.Max(0, lower - 20) / 10.0));
}
