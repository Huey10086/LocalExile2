namespace GameServer.Core.World;

/// <summary>
/// The cell of an object that walks: the last one whose middle it has reached, not the one it is nearest to. One rule for monsters and the player.
///
/// Recorded on the official server, 28 Dec, 1.0.1: in the client the cell of a moving object changes as its place passes the new cell's middle (342,393
/// readings of monsters, 194,764 of the player), and the server's cell in the second and third chase order is half a cell behind time times speed at every
/// speed from 10 to 60 cells a second (597 walks from standing). On a slanted way the longer axis decides and the other is rounded onto the line, as the client's
/// line stepper does (<see cref="Poe2Projectiles.LineCells"/>). A turn sets nothing back: the way goes on from the exact place, the cell stays until
/// the next middle. In lockstep the client compares this cell with an order's, and searches its way from it.
/// </summary>
public static class Poe2WalkCell
{
    /// <summary>Whether it holds (env <c>Game_POE2_CELL_REACHED</c> = "1"; otherwise the nearest cell, as before).</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CELL_REACHED") == "1";

    /// <summary>The cell of an object at (<paramref name="x"/>, <paramref name="y"/>) on a straight piece of its way: a whole number is a cell's middle.</summary>
    /// <param name="last">The cell it had when the piece began.</param>
    /// <param name="to">The cell the piece ends on.</param>
    public static (int X, int Y) Reached((int X, int Y) last, (int X, int Y) to, double x, double y)
    {
        if (!Enabled) return ((int)Math.Round(x), (int)Math.Round(y));
        int dx = to.X - last.X, dy = to.Y - last.Y;
        // Rounding of the way's sums must not hold it back on the middle itself.
        double gone = (Math.Abs(dy) > Math.Abs(dx) ? (y - last.Y) * Math.Sign(dy) : (x - last.X) * Math.Sign(dx)) + 1e-6;
        if (gone < 1) return last;
        var cells = Poe2Projectiles.LineCells(last, to);
        return cells.Count == 0 ? last : cells[(int)Math.Min(gone, cells.Count) - 1];
    }
}
