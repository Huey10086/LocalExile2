using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>The ritual altars of Freythorn (G1_12): three CanopyRitualAltar and the boss's. The room places the altar; the server adds the ritual ring
/// (RitualRuneObject) and its light at the same cell. The components are the .ot files' of the 1.0.1 client.
/// <c>Game_POE2_RITUAL_ALTARS=0</c>: no altars, and the King in the Mists stands in his arena from the start, as before.</summary>
public static class Poe2RitualAltars
{
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RITUAL_ALTARS") != "0";

    private const string Objects = "Metadata/Terrain/Gallows/Act1/1_12/Objects/", Ritual = "Metadata/Terrain/Leagues/Ritual/",
        Models = "Metadata/Effects/Spells/monsters_effects/League_Ritual/";
    public const string Altar = Objects + "CanopyRitualAltar", BossAltar = Objects + "CanopyBossRitualAltar",
        Ring = Ritual + "RitualRuneObject", Light = Ritual + "RitualRuneLight", Blocker = Ritual + "RitualBlocker", BloodPool = Ritual + "BloodPool",
        ForceField = Objects + "BossRitualForceField";

    /// <summary>The quest flag that closes the area's exits: set with the click, taken back when the ritual ends (four of four, 28 Dec, 1.0.1).</summary>
    public const string ExitsShut = "DisableAreaTransitions";

    private static readonly string[] Inanimate = ["Positioned", "Animated", "Pathfinding", "Stats", "Buffs", "Life"];

    public static bool Is(string type) => string.Equals(type, Altar, StringComparison.OrdinalIgnoreCase) || IsBoss(type);
    public static bool IsBoss(string type) => string.Equals(type, BossAltar, StringComparison.OrdinalIgnoreCase);

    /// <summary>What stands at each altar the area places: the altar, its ring, its light, and the force field on the boss's while the others are not finished.
    /// <paramref name="finished"/>: the cells of those finished on an earlier visit to the instance; they stay so, without a light.</summary>
    public static IReadOnlyList<ServerObjectPoe2> Of(IEnumerable<Poe2Areas.PlacedObject> placed, IReadOnlyCollection<(int X, int Y)>? finished = null)
    {
        if (!Enabled) return [];
        var altars = placed.Where(o => Is(o.Type)).ToList();
        int done = altars.Count(o => Done(o));
        var made = new List<ServerObjectPoe2>();
        foreach (var o in altars)
        {
            var (altar, ring) = (AltarAt(o), RingAt(o));
            if (IsBoss(o.Type)) altar = altar.WithState("encounters_finished", done);
            if (Done(o))
            {
                altar = altar.WithState("current_state", Finished);
                if (IsBoss(o.Type)) altar = altar.WithState("boss_killed", 1);
                ring = ring.WithState("current_state", Finished);
            }
            made.AddRange([altar, ring]);
            if (!Done(o)) made.Add(LightAt(o));
            if (IsBoss(o.Type) && done < altars.Count - 1)
                made.Add(new(ForceField, o.X, o.Y, ["Positioned", "BaseEvents", "Animated", "Transitionable", "TriggerableBlockage"]) { Shut = true });
        }
        return made;

        bool Done(Poe2Areas.PlacedObject o) => finished?.Contains((o.X, o.Y)) == true;
    }

    /// <summary>current_state of a finished altar.</summary>
    public const int Finished = 3;

    /// <summary>The altars added to what the area serves; a "Summon Finn" point beside one is hidden until that one is finished.</summary>
    public static IReadOnlyList<ServerObjectPoe2> With(IReadOnlyList<ServerObjectPoe2> served, IEnumerable<Poe2Areas.PlacedObject> placed,
        IReadOnlyCollection<(int X, int Y)>? finished = null)
    {
        var altars = Of(placed, finished);
        return altars.Count == 0 ? served : [.. served.Select(o => string.Equals(o.TypePath, Poe2QuestObjects.SummonFinnFreythorn, StringComparison.OrdinalIgnoreCase)
            && altars.Any(a => Is(a.TypePath) && finished?.Contains((a.GridX, a.GridY)) != true && Math.Sqrt(Math.Pow(a.GridX - o.GridX, 2) + Math.Pow(a.GridY - o.GridY, 2)) <= GuardCells)
                ? o.WithState("visible", 0) : o), .. altars];
    }

    private static ServerObjectPoe2 AltarAt(Poe2Areas.PlacedObject o)
    {
        bool boss = IsBoss(o.Type);
        (string, int)[] states = boss ? [("current_state", 0), ("interaction_enabled", 0), ("boss_killed", 0), ("encounters_finished", 0)]
            : [("current_state", 0), ("interaction_enabled", 0)];
        return new(boss ? BossAltar : Altar, o.X, o.Y, [.. Inanimate, "BaseEvents", "InteractionAction", "StateMachine", "MinimapIcon", "Preload"], o.Rotation,
            SharedStates: [.. states.Select(s => s.Item2)])
        {
            StateDefaults = states, MaximumLife = 1, Height = o.Height, Pose = o.Pose, Body = new(boss ? 12 : 3),
            Interaction = boss ? new(12, 35) : new(3, 40), CannotInteract = true, StateFlag = 0,
        };
    }

    private static ServerObjectPoe2 RingAt(Poe2Areas.PlacedObject o) => new(Ring, o.X, o.Y, [.. Inanimate, "StateMachine"], SharedStates: [0])
        { StateDefaults = [("current_state", 0)], MaximumLife = 1, StateFlag = 0, Height = o.Height };

    private static ServerObjectPoe2 LightAt(Poe2Areas.PlacedObject o) => new(Light, o.X, o.Y, ["Positioned", "Animated", "StateMachine"], SharedStates: [0])
        { StateDefaults = [("current_state", 0)], StateFlag = 0, Height = o.Height };

    // ---- The guards ----

    private const string Pict = "Metadata/Monsters/LeagueRitual/HumanoidFaction/CrazedCannibalPicts/Pict", Big = Pict + "BigMale_", Axe = Pict + "MaleAxe",
        Shield = Pict + "MaleAxeShield", Bow = Pict + "FemaleBow", Dagger = Pict + "FemaleDaggerDagger", Staff = Pict + "FemaleStaff";

    /// <summary>The guards of the three altars and of the boss's, by kind as seen there: 6, 7, 13 and 10, so 6, 13, 26 and 36 are called (one visit, 28 Dec, 1.0.1).
    /// Which of the three altars has which is drawn.</summary>
    public static readonly IReadOnlyList<IReadOnlyList<string>> Guards =
    [
        [Big, Big, Big, Bow, Dagger, Staff], [Big, Big, Big, Big, Axe, Axe, Axe],
        [Shield, Shield, Shield, Shield, Shield, Shield, Shield, Shield, Axe, Axe, Dagger, Bow, Staff],
    ];

    private const string Fabrication = "Metadata/Monsters/LeagueRitual/HumanoidFaction/PitifulFabrications/Canopy/PitifulFabrication0";

    /// <summary>What the ritual at the altar with the largest set makes besides those it calls again: three Pitiful Fabrications. They fed nothing and the boss's altar
    /// did not call them (one visit).</summary>
    public static readonly IReadOnlyList<string> Fabrications = [Fabrication + "1", Fabrication + "1", Fabrication + "2"];
    public static bool IsFabrication(string variety) => variety.StartsWith(Fabrication, StringComparison.OrdinalIgnoreCase);
    public static readonly IReadOnlyList<string> BossGuards = [Bow, Bow, Bow, Staff, Axe, Axe, Axe, Axe, Axe, Shield];

    /// <summary>One that a ritual calls: seconds after its first, the kind, how far from the altar in cells, and whether it is a magic one.</summary>
    public readonly record struct Call(double At, string Kind, int X, int Y, bool Magic = false);

    /// <summary>Whom the first, second, third and last ritual of a visit call, when and where: recorded once on the official server (28 Dec, 1.0.1). A magic one (life x 2.48)
    /// was among the called of each of the last two; it was normal among the guards, and the axe man of the third was normal again at the last.</summary>
    public static readonly IReadOnlyList<IReadOnlyList<Call>> Calls =
    [
        [
            new(0.00, Big, -19, 50), new(0.27, Big, -42, -50), new(0.50, Big, 14, 48), new(0.76, Dagger, -42, 33), new(1.00, Bow, 41, -50), new(1.26, Staff, 41, 33),
        ],
        [
            new(0.00, Big, -42, -42), new(0.27, Big, 41, -42), new(0.50, Big, -42, 41), new(0.76, Axe, 41, 41), new(0.98, Bow, -41, -35), new(1.25, Big, 35, -42),
            new(1.52, Big, -42, 31), new(4.09, Big, -36, 41), new(4.36, Axe, 39, -34), new(4.59, Big, 31, 41), new(5.81, Axe, -13, 41), new(6.04, Dagger, -29, -29),
            new(6.30, Staff, -29, 28),
        ],
        [
            new(0.00, Axe, -45, -46), new(0.27, Big, 12, 53), new(0.50, Bow, -45, 37), new(0.76, Big, 38, -46), new(1.00, Dagger, 38, 37), new(1.53, Shield, -37, -44),
            new(4.66, Big, 30, -44), new(4.92, Shield, -46, 26), new(5.15, Axe, 36, -38), new(5.41, Dagger, -34, 37), new(6.17, Shield, 28, 37), new(6.51, Bow, 47, -3),
            new(7.20, Axe, 6, -53, Magic: true), new(7.60, Staff, -22, -50), new(7.86, Big, 46, -4), new(9.98, Shield, -16, 37), new(10.23, Big, -32, -33), new(11.35, Fabrication + "1", -48, -8),
            new(12.57, Shield, -32, 23), new(12.84, Staff, 25, -33), new(13.11, Axe, 25, 24), new(15.74, Shield, 35, -15), new(15.97, Big, -30, -31), new(16.97, Big, -32, -28),
            new(17.23, Shield, -29, -35), new(17.46, Axe, 18, -29), new(20.09, Fabrication + "1", -2, -29), new(20.36, Shield, -30, 22), new(21.82, Fabrication + "2", -3, -26),
        ],
        [
            new(0.00, Axe, -21, 53), new(0.26, Staff, -44, -47), new(0.49, Axe, 13, 52), new(0.75, Shield, -44, 36), new(0.98, Dagger, 39, -47), new(1.25, Big, 39, 36),
            new(1.51, Dagger, 28, -54), new(3.13, Axe, -48, -45), new(3.39, Axe, -36, -45), new(3.66, Big, -37, 23), new(4.02, Big, 31, -45), new(5.34, Bow, 37, -39),
            new(5.61, Shield, -35, 35), new(6.47, Axe, 29, 36), new(7.50, Shield, 48, -4), new(8.41, Big, -21, -51), new(10.59, Axe, -49, 11), new(10.89, Axe, 47, -5),
            new(12.61, Staff, -15, 36), new(12.86, Bow, -31, -34), new(13.09, Bow, 24, -36), new(16.24, Axe, -31, 23), new(16.47, Big, 26, 23), new(16.73, Axe, 32, 17),
            new(17.00, Shield, 36, -16), new(17.23, Shield, -29, -32), new(18.28, Shield, -26, -34), new(18.60, Shield, -29, 21), new(18.84, Axe, 24, -32), new(20.16, Big, 21, -34),
            new(20.42, Big, -36, 13), new(20.66, Bow, 28, -28), new(21.25, Shield, -26, 23), new(21.61, Staff, 24, 21, Magic: true), new(22.31, Bow, 16, 18), new(22.60, Shield, 26, 17),
        ],
    ];

    /// <summary>Whether a variety is one of the league's, which an altar calls again. The area's own packs near an altar feed it too, but are not called.</summary>
    public static bool IsGuard(string variety) => variety.StartsWith("Metadata/Monsters/LeagueRitual/HumanoidFaction/CrazedCannibalPicts/", StringComparison.OrdinalIgnoreCase);

    /// <summary>How near its place must be for a monster to feed an altar: of the area's own, all 25 within 100 cells did and none of those from 105 on (two altars).</summary>
    public const double FeedCells = 100;

    /// <summary>An altar can be clicked when this many of those that feed it are left: 3 (from 5 at once), 4, 4 and 4 at four altars; the boss's with 5 of 10 (one).</summary>
    public static int LeftWhenReady(bool boss) => boss ? 5 : 4;

    /// <summary>How far from their altar the guards stand at most (the farthest was seen at 58 cells, on its way to her).</summary>
    public const double GuardCells = 60;

    // ---- The ring that closes ----

    // RitualBlocker.ao's hull, a ring of 16 corners (units, from straight right on in steps of 22.5 degrees).
    private static readonly (double X, double Y)[] Inside =
        [(26.05, 0), (23, 10), (17, 17), (10, 23), (0, 26.5), (-10, 23), (-18.8, 17.1), (-24.5, 9.7), (-26.9, 0), (-25, -10), (-19.7, -17.4), (-10.2, -24), (0, -26), (10.7, -23.9), (18.35, -17.8), (23.9, -10)],
        Outside = [(34.6, 0), (30, 14), (23, 24), (12.6, 30.5), (0, 32.5), (-12.6, 30.5), (-23.3, 23.4), (-30.6, 13.5), (-34.4, 0), (-31.8, -13.4), (-25.2, -23.1), (-11.4, -32), (0, -33), (12.2, -31.9), (23.4, -25.4), (31.1, -13.8)];

    /// <summary>The blocker's size. The three scale factors are the only part of Positioned that makes its creation 35 bytes long. 30 is measured: at two altars she slid along a wall
    /// 69.9 cells from the middle, and this hull's inner side, less the 2 cells her body keeps her off, gives 28.8 to 30.8. The boss's is larger: she got 98 cells away in it,
    /// which takes 42 at least; its own size was not seen.</summary>
    public static float BlockerSize(bool boss) => boss ? 43 : 30;

    private const double UnitsPerCell = 250 / 23.0, BodyCells = 2;

    /// <summary>Whether the closed ring stands in the player's way on a cell this far from the altar.</summary>
    public static bool RingBlocks(bool boss, int dx, int dy)
    {
        double size = BlockerSize(boss) / UnitsPerCell, far = Math.Sqrt(dx * dx + dy * dy);
        if (far < 20 * size) return false;
        return far > Edge(Inside) - BodyCells && far < Edge(Outside) + BodyCells;

        // Where the way out from the middle crosses the polygon.
        double Edge((double X, double Y)[] ring)
        {
            for (int k = 0; k < ring.Length; k++)
            {
                var (a, b) = (ring[k], ring[(k + 1) % ring.Length]);
                double ex = b.X - a.X, ey = b.Y - a.Y, across = dx * ey - dy * ex;
                if (Math.Abs(across) < 1e-9) continue;
                double way = (a.X * ey - a.Y * ex) / across, along = (a.X * dy - a.Y * dx) / across;
                if (way > 0 && along is >= -1e-9 and <= 1 + 1e-9) return way * far * size;
            }
            return double.PositiveInfinity;
        }
    }
}
