namespace GameServer.Core.World;

/// <summary>The closed way round an arena that a boss with the basic action <c>FollowPath</c> keeps to: the room's <c>BossPathMarker</c>s in the order the
/// room has them. The Vermin Lord's two rooms (G5_3_1, MapSeptic) have 108 each, 6 to 9 cells apart, in the middle of a square tunnel some 38 cells wide.</summary>
public sealed class Poe2BossPath
{
    /// <summary>The marker's type. The client is sent none of them.</summary>
    public const string Marker = "Metadata/Monsters/RatKing/Objects/BossPathMarker";

    /// <summary>On unless <c>Game_POE2_BOSS_PATH=0</c>: he then fights where his room's spot is and turns to wherever he walked last.</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_PATH") != "0";

    // Two neighbours are at most so far apart (9 in the four levels looked at); else the markers are no closed way.
    private const double Apart = 14;

    private readonly (int X, int Y)[] _cells;

    private Poe2BossPath((int X, int Y)[] cells) => _cells = cells;

    /// <summary>The way of a level's placed objects, or null when it has none.</summary>
    public static Poe2BossPath? Of(IEnumerable<Poe2Areas.PlacedObject> objects) =>
        Of([.. objects.Where(o => string.Equals(o.Type, Marker, StringComparison.OrdinalIgnoreCase)).Select(o => (o.X, o.Y))]);

    /// <summary>The way through these cells, or null when they do not close.</summary>
    public static Poe2BossPath? Of((int X, int Y)[] cells) =>
        cells.Length >= 4 && Enumerable.Range(0, cells.Length).All(k => Far(cells[k], cells[(k + 1) % cells.Length]) is > 0 and <= Apart) ? new(cells) : null;

    public int Count => _cells.Length;

    /// <summary>The k-th cell, counted round.</summary>
    public (int X, int Y) this[int k] => _cells[Round(k)];

    /// <summary>The number of the cell nearest to one.</summary>
    public int Nearest((int X, int Y) at) => Enumerable.Range(0, _cells.Length).MinBy(k => Far(_cells[k], at));

    /// <summary>The direction from the k-th cell to its neighbour on one side (1 or -1).</summary>
    public (double X, double Y) Towards(int k, int side)
    {
        var (from, to) = (this[k], this[k + side]);
        double length = Far(from, to);
        return ((to.X - from.X) / length, (to.Y - from.Y) / length);
    }

    /// <summary>The direction along the way at a cell that is nearest to a heading; at a corner either side's.</summary>
    public (double X, double Y) Along((int X, int Y) at, (double X, double Y) heading)
    {
        int k = Nearest(at);
        var (on, back) = (Towards(k, 1), Towards(k, -1));
        return ((double X, double Y)[])[on, (-on.X, -on.Y), back, (-back.X, -back.Y)] is var ways ? ways.MaxBy(w => w.X * heading.X + w.Y * heading.Y) : default;
    }

    /// <summary>Which way round is shorter from one cell to another: 1, -1, or 0 when both are at the same place of it.</summary>
    public int Side((int X, int Y) from, (int X, int Y) to)
    {
        int ahead = Round(Nearest(to) - Nearest(from));
        return ahead == 0 ? 0 : ahead <= _cells.Length / 2 ? 1 : -1;
    }

    /// <summary>How many cells of the way lie between two places, the shorter way round.</summary>
    public int Steps((int X, int Y) from, (int X, int Y) to)
    {
        int ahead = Round(Nearest(to) - Nearest(from));
        return Math.Min(ahead, _cells.Length - ahead);
    }

    private int Round(int k) => (k % _cells.Length + _cells.Length) % _cells.Length;

    private static double Far((int X, int Y) a, (int X, int Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
