using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The three arenas of the Crowbell (G1_11), as the level's room places them (client room files crowbell_full_1 and _3.arm): two gates, his bell, the
/// way out of the last arena, two triggers and the markers he runs along. What each is for is recorded on the official server, 28 Dec, 1.0.1
/// (two fights as far as the second arena, one to the end).
/// </summary>
public sealed record Poe2CrowbellArena(
    (int X, int Y) FirstGate, (int X, int Y) SecondGate, (int X, int Y) MiddleTrigger, (int X, int Y) FinalTrigger,
    (int X, int Y) AtTheGate, (int X, int Y) AtTheBell, (int X, int Y) BeforeTheDoor,
    IReadOnlyList<(int X, int Y)> FirstPath, IReadOnlyList<(int X, int Y)> SecondPath)
{
    /// <summary>On unless <c>Game_POE2_CROWBELL_COURSE=0</c>: he fights on one spot then, as before.</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CROWBELL_COURSE") != "0";

    /// <summary>His object is created with the stats of a hidden monster, as recorded (28 Dec, 1.0.1), while he waits in the ground (on unless
    /// <c>Game_POE2_CROWBELL_BORN_HIDDEN=0</c>: they come with the buff, some frames later).</summary>
    public static bool BornHidden { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CROWBELL_BORN_HIDDEN") != "0";

    /// <summary>His rise and his blow at the gate are applied during his own update of the frame, as recorded (object header: cause, phase, step; on unless
    /// <c>Game_POE2_CROWBELL_OWN_UPDATE=0</c>: before any object is updated).</summary>
    public static bool OwnUpdate { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CROWBELL_OWN_UPDATE") != "0";

    /// <summary>He is made anew in the middle of his rise as she comes near, in the frame of the recorded order (on unless <c>Game_POE2_CROWBELL_REBORN_RISING=0</c>:
    /// the recorded order itself, which our client ends in the frame it begins in; the cause is open).
    /// Needs creations at the frame's end: made before the frame's updates he rises, but does not walk (seen in our client, 29 Dec 2026).</summary>
    public static bool RebornRising { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CROWBELL_REBORN_RISING") != "0";

    const string Objects = "Metadata/Terrain/Gallows/Act1/1_11/Objects/", Misc = "Metadata/MiscellaneousObjects/";

    /// <summary>The gate she comes in by and he breaks later (EinharTrapGate1: open 1 opens it, 2 shuts it, 3 breaks it), the one between his first
    /// arena and the second (EinharTrapGate2: open 1 shuts it, 2 opens it), the bell's frame (bellgrab 1, 2) and the way out of the last arena
    /// (Transitionable 2 shut, 1 open).</summary>
    public const string Gate1 = Objects + "EinharTrapGate1", Gate2 = Objects + "EinharTrapGate2", Bell = Objects + "BellCrowBell", RootDoor = Objects + "BossRootDoor";

    /// <summary>The types a level places for this fight and the server sends.</summary>
    public static readonly IReadOnlySet<string> Parts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Gate1, Gate2, Bell, RootDoor };

    /// <summary>The arena among an area's objects and named points, or null when a part of it is missing.</summary>
    public static Poe2CrowbellArena? Of(IEnumerable<(string Type, int X, int Y)> placed)
    {
        var all = placed.Distinct().ToList();
        List<(int X, int Y)> At(string type) => [.. all.Where(o => string.Equals(o.Type, type, StringComparison.OrdinalIgnoreCase)).Select(o => (o.X, o.Y))];
        List<List<(int X, int Y)>> one = [At(Gate1), At(Gate2), At(Objects + "MiddleArenaTrigger"), At(Objects + "FinalArenaTrigger"),
            At(Misc + "BossTargetMarkerSerialized"), At(Misc + "BossTargetMarkerSerialized2"), At(Misc + "TargetMarker2")];
        var (first, second) = (At(Misc + "PathMarkers/CrowbellPath1"), At(Misc + "PathMarkers/CrowbellPath2"));
        return one.Any(o => o.Count == 0) || first.Count == 0 || second.Count == 0 ? null
            : new(one[0][0], one[1][0], one[2][0], one[3][0], one[4][0], one[5][0], one[6][0], first, second);
    }

    /// <summary>The end of his second run: the marker of that path farthest from the gate he breaks.</summary>
    public (int X, int Y) End => SecondPath.MaxBy(m => Cells(m, FirstGate));

    /// <summary>Markers this near to the one he runs to are passed with it (12.6 cells apart: left out; 19.2: not).</summary>
    public const double TogetherCells = 13;

    /// <summary>The marker he runs to first: the nearest.</summary>
    public static (int X, int Y) Start(IReadOnlyList<(int X, int Y)> path, (int X, int Y) from) => path.MinBy(m => Cells(m, from));

    /// <summary>The marker after <paramref name="current"/>: the nearest one that is nearer to the goal, at last the goal itself. Inferred; it gives the
    /// order of all markers in the three runs recorded.</summary>
    public static (int X, int Y) Next(IReadOnlyList<(int X, int Y)> path, (int X, int Y) current, (int X, int Y) goal)
    {
        double left = Cells(current, goal);
        var on = path.Where(m => Cells(m, goal) < left && Cells(m, current) > TogetherCells).ToList();
        return on.Count == 0 ? goal : on.MinBy(m => Cells(m, current));
    }

    static double Cells((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((double)(a.X - b.X) * (a.X - b.X) + (double)(a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>The area's objects as they stand on entering: both gates shut and every part closing its ground, the way out too (<see cref="OutIsOpen"/>
    /// opens that again once its ground is known). With him dead already all is open and the bell gone.</summary>
    public static IReadOnlyList<ServerObjectPoe2> Served(IReadOnlyList<ServerObjectPoe2> objects, bool dead)
    {
        if (!Enabled) return [.. objects.Where(o => !Parts.Contains(o.TypePath))];
        return [.. objects.Select(o => !Parts.Contains(o.TypePath) ? o
            : o.TypePath.Equals(Bell, StringComparison.OrdinalIgnoreCase) ? dead ? o.WithState("bellgrab", 2) : o
            : o.TypePath.Equals(RootDoor, StringComparison.OrdinalIgnoreCase) ? o with { TransitionState = 1, Shut = !dead }
            : o.TypePath.Equals(Gate1, StringComparison.OrdinalIgnoreCase) ? o.WithState("open", dead ? 3 : 0) with { Shut = !dead }
            : o.WithState("open", dead ? 2 : 1) with { Shut = !dead })];
    }

    /// <summary>The way out of the last arena is open until he fights there.</summary>
    public static IReadOnlyList<ServerObjectPoe2> OutIsOpen(IReadOnlyList<ServerObjectPoe2> objects, IReadOnlyList<Poe2DoorGround> grounds)
    {
        foreach (var g in grounds) if (g.Door.Equals(RootDoor, StringComparison.OrdinalIgnoreCase)) g.Open();
        return [.. objects.Select(o => o.TypePath.Equals(RootDoor, StringComparison.OrdinalIgnoreCase) ? o with { Shut = false } : o)];
    }
}
