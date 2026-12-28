namespace GameServer.Core.World;

/// <summary>
/// The Deserted Post, the sub-area of Plunder's Point (G4_13): its level holds it as a sub-scene, reached through the opening in
/// the watchtower (<see cref="Poe2ScriptedWays"/>, GameServer.Data's Poe2Transitions.Link). Its last room has the Verisium in its
/// well, of league_category "Standard" (GameServer.Data's Poe2Objects.LeagueTypes); the flag that ends it,
/// <see cref="VerisiumComplete"/>, unlocks the Verisium Anvil in Kingsmarch.
/// </summary>
public static class Poe2DesertedPost
{
    /// <summary>Whether its objects are served: Game_POE2_DESERTED_POST=1. Off until the real client has shown them.</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_DESERTED_POST") == "1";

    /// <summary>The area whose level holds it, and its own WorldAreas row, whose MonsterPacks are its monsters.</summary>
    public const string Area = "G4_13", SubArea = "ExpeditionSubArea_Kalguur_Act4";

    const string Objects = "Metadata/Terrain/Gallows/Leagues/Expedition/SubArea_Kalguur/Objects/";

    /// <summary>The Verisium (states activated 0 to 3, disable; not sent once <see cref="VerisiumComplete"/> is held: its
    /// serialisation_stop_flag) and the well under it (activated 1 is full; its state active 1, which shows the boat back within
    /// 1000, follows <see cref="DungeonComplete"/>).</summary>
    public const string Verisium = Objects + "VerisiumObjectAct4", Well = Objects + "WellVerisiumAct4";

    /// <summary>The point that summons Farrow, he himself (no NPCTalk row of his own; the ones he borrows from Act 1's dungeon are the tomes', the other league's), and the two places his room
    /// marks for him: beside where the tome lies in the other league, and before the well.</summary>
    public const string Summon = Objects + "SummonAllyAct4", Farrow = "Metadata/Monsters/NPC/FarrowAct4Dungeon",
        FirstPlace = Objects + "FarrowMovementMarker", SecondPlace = Objects + "FarrowMovementMarker2";

    public const string FarrowSummoned = "Act4ExpeditionDungeonFarrowSummoned";

    /// <summary>His MonsterVarieties MovementSpeed, cells a second.</summary>
    public const double FarrowSpeed = 17;

    /// <summary>The Verisium's "activated" clip (VolatileVerisium.ao: a view of the 1000 ms animationPreSet).</summary>
    public const double ActivatedSeconds = 1;

    /// <summary>Ours: how long he is given for a line. The client waits 3 s before his second line and 2 s before his fourth of its own
    /// accord (the .ot's Delay), and no file read so far has the lines' lengths.</summary>
    public const double LineSeconds = 4;

    /// <summary>The two places in this level, or null where it has not both.</summary>
    public static ((int X, int Y) First, (int X, int Y) Second)? FarrowPlaces(IEnumerable<Poe2Areas.PlacedObject> objects)
    {
        (int, int)? Of(string type) => objects.FirstOrDefault(o => string.Equals(o.Type, type, StringComparison.OrdinalIgnoreCase)) is { } o ? (o.X, o.Y) : null;
        return Of(FirstPlace) is { } first && Of(SecondPlace) is { } second ? (first, second) : null;
    }

    public const string VerisiumComplete = "Act4ExpeditionDungeonVerisiumComplete", DungeonComplete = "Act4PlundersPointDungeonComplete";

    /// <summary>The types of its last room (data/poe2/quest-objects.json and server-objects-later.json), left out while it is off.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Verisium, Well, Summon, Farrow };

    /// <summary>Its own ground: the cells one can walk to from where the opening in the watchtower leads, and how many; null in another
    /// area or without that opening. Its packs stand there and nowhere else in the level.</summary>
    public static (Func<int, int, bool> Walkable, int Cells)? Ground(string area, IEnumerable<Poe2Areas.PlacedObject> objects,
        Func<int, int, bool> walkable, int width, int height)
    {
        if (area != Area || objects.FirstOrDefault(o => Poe2ScriptedWays.Opened(area, o) is { Way: "link", OpenFlag: not null, Target: not null })?.Target is not { } target) return null;
        // The far end's own cell can be under its door: the nearest walkable one.
        (int X, int Y)? start = null;
        for (int r = 0; r <= NearTheEnd && start is null; r++)
            for (int dy = -r; dy <= r && start is null; dy++)
                for (int dx = -r; dx <= r && start is null; dx++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == r && In(target.X + dx, target.Y + dy)) start = (target.X + dx, target.Y + dy);
        return start is { } from ? Reached(from, walkable, width, height) : null;

        bool In(int x, int y) => x >= 0 && y >= 0 && x < width && y < height && walkable(x, y);
    }

    /// <summary>The cells one can walk to from a walkable one, and how many.</summary>
    public static (Func<int, int, bool> Walkable, int Cells) Reached((int X, int Y) from, Func<int, int, bool> walkable, int width, int height)
    {
        var reached = new bool[width * height];
        var todo = new Stack<(int X, int Y)>([from]);
        reached[from.Y * width + from.X] = true;
        int cells = 0;
        while (todo.TryPop(out var c))
        {
            cells++;
            foreach (var (x, y) in ((int, int)[])[(c.X + 1, c.Y), (c.X - 1, c.Y), (c.X, c.Y + 1), (c.X, c.Y - 1)])
                if (In(x, y) && !reached[y * width + x]) { reached[y * width + x] = true; todo.Push((x, y)); }
        }
        return ((x, y) => x >= 0 && y >= 0 && x < width && y < height && reached[y * width + x], cells);

        bool In(int x, int y) => x >= 0 && y >= 0 && x < width && y < height && walkable(x, y);
    }

    const int NearTheEnd = 10;
}
