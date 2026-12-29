namespace GameServer.Core.World;

/// <summary>
/// A swing takes along whom it has struck (push_targets of a damage pattern; client 1.0.1, 0x141d6a337, after the hits of the frame). Whoever this pattern
/// has struck goes on a cell at a time as long as it stands in what the pattern has swept from its start to now (0x141d6c7f0 circle, 0x141d6b7d0 cone, 0x141d6bde0
/// rectangle, 0x142109490 for all): Left and Right across the line from the pattern's centre to it, in the sense of the swing, Forward straight away from the
/// centre (0x141d7f110); a rectangle along its own way (0x141d7f290). push_distance_limit is the most steps it takes for one swing, a diagonal one as one
/// (0x141d6735e, 0x1421069fc); none: until it is out. Each step comes from its cell alone, so where it ends depends on where it stood and not on the frames.
/// It needs more pushiness than the struck one's and the margin (<see cref="Poe2Shove"/>): the attacker's and the pattern's pushiness_modifier (0x14210a160).
/// A monster's swing does so only in an area whose bodies push each other, a player's anywhere (0x141d6a367, 0x141d6a3a4).
/// </summary>
public static class Poe2SwingPush
{
    /// <summary>Env <c>Game_POE2_SWING_PUSH</c>, on unless "0".</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SWING_PUSH") != "0";

    // 0x14210732e: the client gives up after so many steps.
    private const int MostSteps = 1000;

    /// <summary>The next step of a struck body, or null when it is out of what the pattern has swept.</summary>
    /// <param name="at">The body's cell.</param>
    /// <param name="from">The cell the pattern is swung from.</param>
    /// <param name="size">The body: the larger of its two sizes.</param>
    /// <param name="progress">How far the sweep has come (0 to 1).</param>
    public static (int X, int Y)? Step(Poe2AnimationClips.Pattern p, (int X, int Y) at, (int X, int Y) from, (double X, double Y) facing, int size, double progress,
        Poe2AnimationClock.Reach reach)
    {
        (double X, double Y) off = (at.X - from.X, at.Y - from.Y);
        if (!Poe2AnimationClock.Covers(p, facing, off, reach, size, progress)) return null;
        (int X, int Y) way;
        if (p.Shape == "Rectangle") way = Turned(Poe2AnimationClock.Line(p, facing), p.Direction);
        else
        {
            var centre = Poe2AnimationClock.Centre(p, facing, reach);
            (int X, int Y) arm = (at.X - from.X - centre.X, at.Y - from.Y - centre.Y);
            // On the centre itself: the pattern's line.
            way = Turned(arm == (0, 0) ? Poe2AnimationClock.Line(p, facing) : arm, p.Direction);
        }
        return Poe2Shove.Unit(at, way);
    }

    private static (int X, int Y) Turned((int X, int Y) v, string? direction) => direction switch { "Left" => (-v.Y, v.X), "Right" => (v.Y, -v.X), _ => v };

    /// <summary>The cells a struck body comes through until it is out, may take no more steps or finds the next one closed.</summary>
    /// <param name="left">How many steps it may still take; int.MaxValue: as many as it needs.</param>
    /// <param name="open">Whether it can step from one cell to the next.</param>
    public static List<(int X, int Y)> Course(Poe2AnimationClips.Pattern p, (int X, int Y) at, (int X, int Y) from, (double X, double Y) facing, int size, double progress,
        Poe2AnimationClock.Reach reach, int left, Func<(int X, int Y), (int X, int Y), bool> open)
    {
        var course = new List<(int X, int Y)>();
        while (course.Count < Math.Min(left, MostSteps) && Step(p, at, from, facing, size, progress, reach) is { } step && step != (0, 0))
        {
            (int X, int Y) next = (at.X + step.X, at.Y + step.Y);
            if (!open(at, next)) break;
            course.Add(at = next);
        }
        return course;
    }

    /// <summary>How many steps the pattern lets one body take; 0: it pushes nobody.</summary>
    public static int Limit(Poe2AnimationClips.Pattern p) => p.Push is not { Length: 2 } push ? 0 : push[1] > 0 ? push[1] : int.MaxValue;

    /// <summary>The swing's pushiness (0x14210a160): the attacker's with the pattern's modifier, 0 to 255; none for an attacker without any.</summary>
    public static int Pushiness(Poe2AnimationClips.Pattern p, int attacker) => attacker == 0 ? 0 : Math.Clamp(attacker + (p.Push?[0] ?? 0), 0, 255);
}
