namespace GameServer.Core.World;

/// <summary>
/// <c>Game_POE2_INTRO_CLEAR=1</c> (off by default): no packs in the Riverbank where the player has no weapon yet, that is
/// before the first barrier (TutorialBlocker1) and within <see cref="ManCells"/> of the wounded man. OUR CHOICE, NOT
/// SOURCED: the game files do not say whether the official server has monsters there (Agents/docs/poe2-1.0.md, "The
/// Drowned near him"). Since it was recorded (28 Dec, 1.0.1) it is not needed: no pack stood in his room, which holds the barrier, because the
/// room's file says so (<see cref="Poe2MonsterPacks.QuietRooms"/>), and the next ones stood 43 cells and more from it.
/// </summary>
public static class Poe2IntroClear
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_INTRO_CLEAR") == "1";

    public const string FirstBarrier = "Metadata/Terrain/Gallows/Act1/1_1/Objects/TutorialBlocker1";

    /// <summary>The Drowned's MaxAgroRange (MonsterVarieties), in cells: nothing within it comes for the player at him.</summary>
    public const int ManCells = 105;

    /// <summary>The square round the barrier, this many cells to each side, that shuts the way (seeds 1 to 50).</summary>
    public const int BarrierCells = 40;

    /// <summary>Where no pack may stand; null without the switch, the man or the barrier.</summary>
    public static Func<int, int, bool>? KeepOut(IEnumerable<Poe2Areas.PlacedObject> objects, Func<int, int, bool> walkable,
        int width, int height)
    {
        if (!Enabled) return null;
        Poe2Areas.PlacedObject? man = null, barrier = null;
        foreach (var o in objects)
            if (string.Equals(o.Type, Poe2QuestObjects.WoundedMan, StringComparison.OrdinalIgnoreCase)) man = o;
            else if (string.Equals(o.Type, FirstBarrier, StringComparison.OrdinalIgnoreCase)) barrier = o;
        if (man is null || barrier is null) return null;

        // What is reached on foot from him with the barrier shut: his side of it.
        bool Shut(int x, int y) => Math.Max(Math.Abs(x - barrier.X), Math.Abs(y - barrier.Y)) <= BarrierCells;
        var before = new bool[width * height];
        var queue = new Queue<(int X, int Y)>();
        void Visit(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height || before[y * width + x] || !walkable(x, y) || Shut(x, y)) return;
            before[y * width + x] = true;
            queue.Enqueue((x, y));
        }
        // He sits on the rock's edge: from the open ground round him.
        int near = (int)Poe2WoundedMan.ForwardOffset;
        for (int y = man.Y - near; y <= man.Y + near; y++)
            for (int x = man.X - near; x <= man.X + near; x++) Visit(x, y);
        while (queue.TryDequeue(out var c))
        {
            Visit(c.X + 1, c.Y); Visit(c.X - 1, c.Y); Visit(c.X, c.Y + 1); Visit(c.X, c.Y - 1);
        }

        // A pack's members stand up to PackRadius to each side of its centre.
        const int edge = Poe2MonsterPacks.PackRadius;
        double clear = ManCells + edge * Math.Sqrt(2);
        return (x, y) =>
        {
            double dx = x - man.X, dy = y - man.Y;
            if (dx * dx + dy * dy <= clear * clear || Shut(x, y)) return true;
            for (int cy = Math.Max(0, y - edge); cy <= Math.Min(height - 1, y + edge); cy++)
                for (int cx = Math.Max(0, x - edge); cx <= Math.Min(width - 1, x + edge); cx++)
                    if (before[cy * width + cx]) return true;
            return false;
        };
    }
}
