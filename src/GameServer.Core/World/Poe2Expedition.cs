namespace GameServer.Core.World;

/// <summary>
/// The explosives of Plunder's Point (G4_13, step 476): the chain a player lays from the detonator. The client asks for each one and
/// draws the preview itself; the server keeps the chain, answers with it and creates the objects
/// (InstanceSessionPoe2.Expedition.cs, the messages in InstanceExpeditionPoe2). A click on the detonator sets them off one after the other
/// (steps 475 to 473): each wakes the monsters and lifts the chests buried within <see cref="BlastCells"/> of it.
/// </summary>
public static class Poe2Expedition
{
    /// <summary>On unless Game_POE2_EXPLOSIVES=0. Not seen in the real client yet.</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_EXPLOSIVES") != "0";

    public const string Detonator = "Metadata/MiscellaneousObjects/Expedition/ExpeditionDetonatorTreasureIsland",
        Explosive = "Metadata/MiscellaneousObjects/Expedition/ExpeditionExplosive",
        Marker = "Metadata/MiscellaneousObjects/Expedition/ExpeditionMarker",
        Wall = "Metadata/Terrain/Gallows/Leagues/Expedition/Objects/ExpeditionPlundersPointDoor",
        Chest = "Metadata/Chests/LeaguesExpedition/TreasureDestination";

    public static readonly IReadOnlyList<string> Types = [Detonator, Explosive, Marker, Wall];

    /// <summary>The quest's flags: spoken to Dannig (the detonator's required_quest_flag), all explosives placed (inferred from its
    /// name and step 475's text), detonated (step 474, and the way down), all that woke dead (step 473).</summary>
    public const string Briefed = "Act4DannigExpeditionTreasureIslandSeen", Primed = "ExpeditionTutorialPrimed",
        Detonated = "Act4TreasureDestinationExpeditionEncounterDetonated", Complete = "Act4PlundersPointExpeditionComplete";

    /// <summary>A blast's radius at Plunder's Point: the client's own (0x1419da230).</summary>
    public const int BlastCells = 37;

    /// <summary>From one explosive to the next, and how long a chest takes to come up: ours. web:maxroll.gg/poe2/resources/expedition
    /// says only that they go off in the order they were placed.</summary>
    public const double FuseSeconds = 0.5, ChestSeconds = 2;

    /// <summary>What lies buried under a marker, with the marker's model (ExpeditionMarkersCommon RegularMonster, EliteMonster,
    /// TreasureDestinationChest).</summary>
    public enum Kind { Monsters, Elite, Chest }

    const string Markers = "Metadata/Terrain/Doodads/Leagues/Expedition/";
    public static string MarkerModel(Kind kind) => Markers + kind switch
    {
        Kind.Monsters => "monstermarker_set.ao",
        Kind.Elite => "elitemarker_set.ao",
        _ => "ChestMarkers/ChestMetamorph.ao",
    };

    public sealed record Target(int X, int Y, Kind Kind);

    /// <summary>How many of each the island has, how far they lie from the detonator and from each other: ours. No client file places
    /// them (the level's rooms have only the barrels and strongboxes of the "exploding fill").</summary>
    public static readonly IReadOnlyList<(Kind Kind, int Count)> Buried = [(Kind.Monsters, 12), (Kind.Elite, 4), (Kind.Chest, 5)];
    public const int NearestCells = 50, FarthestCells = 700, BetweenCells = 45;

    const string New = "Metadata/Monsters/LeagueExpeditionNew/";

    /// <summary>What a marker sets free: the MonsterPacks rows expedition-fodder1 to 5 (weight 20 each) under a monster marker,
    /// expedition-factionN-eliteM (7 each; one and its AdditionalMonsters one) under an elite's. That the fodder is the small marker's
    /// and the elites the big one's is inferred from their names. Left out: fodder6 and 7 and faction5, which are the monsters of the
    /// Expedition2 league; and, as monster-varieties has them not yet, fodder3's ExpeditionZombieHusk_ (36) and fodder4's
    /// ExpeditionRat (40).</summary>
    public static readonly IReadOnlyList<Poe2MonsterPacks.Pack> Fodder =
    [
        new("expedition-fodder1", 3, 4, [(New + "Urchin/ExpeditionUrchin", 100)], 20),
        new("expedition-fodder2", 2, 3, [(New + "Skeletons/ExpeditionSkeletonSword", 40), (New + "Skeletons/ExpeditionSkeletonSwordShield", 40), (New + "Skeletons/ExpeditionSkeletonBow_", 20)], 20),
        new("expedition-fodder3", 2, 3, [(New + "Zombies/ExpeditionBasicZombie", 50), (New + "Zombies/ExpeditionZombieColdCloudOnDeath", 14)], 20),
        new("expedition-fodder4", 2, 3, [(New + "Skeletons/ExpeditionSkeletonBow_", 40), (New + "Zombies/ExpeditionZombieColdCloudOnDeath", 20)], 20),
        new("expedition-fodder5", 2, 2, [(New + "MercurialArmour/MercurialArmourCaster", 50), (New + "MercurialArmour/MercurialArmourAxeShield", 50)], 20),
    ];
    public static readonly IReadOnlyList<Poe2MonsterPacks.Pack> Elites =
    [
        .. new[] { "BoneCultist/ExpeditionBoneCultist", "MercurialArmour/MercurialArmourAxeShield", "Arbalest/ExpeditionArbalest", "ScytheHand/ExpeditionScytheHand_",
            "Golemancer/ExpeditionGolemancer", "VaalArmour/ExpeditionArmourCaster", "MercurialArmour/MercurialArmourCaster", "DeathKnight/ExpeditionDeathKnight",
            "SwordSkeleton/ExpeditionMegaSkeleton" }.Select(v => new Poe2MonsterPacks.Pack("expedition-elite " + v, 1, 1, [(New + v, 100)], 7, Additional: [(New + v, 1)])),
    ];

    /// <summary>Where the island's targets lie: on ground one can walk to from the detonator.</summary>
    public static IReadOnlyList<Target> Bury((int X, int Y) detonator, Func<int, int, bool> walkable, int width, int height, Random random)
    {
        (int X, int Y)? start = null;
        for (int r = 0; r <= 10 && start is null; r++)
            for (int y = detonator.Y - r; y <= detonator.Y + r && start is null; y++)
                for (int x = detonator.X - r; x <= detonator.X + r && start is null; x++)
                    if (x >= 0 && y >= 0 && x < width && y < height && walkable(x, y)) start = (x, y);
        if (start is not { } from) return [];
        var ground = Poe2DesertedPost.Reached(from, walkable, width, height).Walkable;
        var targets = new List<Target>();
        foreach (var (kind, count) in Buried)
            for (int k = 0, tries = 0; k < count && tries < 20000; tries++)
            {
                (int X, int Y) at = (random.Next(Math.Max(0, detonator.X - FarthestCells), Math.Min(width, detonator.X + FarthestCells + 1)),
                    random.Next(Math.Max(0, detonator.Y - FarthestCells), Math.Min(height, detonator.Y + FarthestCells + 1)));
                if (!ground(at.X, at.Y) || Squared(at, detonator) is < NearestCells * NearestCells or > FarthestCells * FarthestCells
                    || targets.Any(t => Squared((t.X, t.Y), at) < BetweenCells * BetweenCells)) continue;
                targets.Add(new(at.X, at.Y, kind));
                k++;
            }
        return targets;
    }

    /// <summary>The monsters under a target, round it as a pack stands.</summary>
    public static IEnumerable<(string Variety, int X, int Y)> Under(Target target, Func<int, int, bool> walkable, Random random)
    {
        if (target.Kind == Kind.Chest) yield break;
        var pack = Pick(target.Kind == Kind.Elite ? Elites : Fodder, p => p.Weight);
        var members = Enumerable.Range(0, random.Next(pack.Min, pack.Max + 1)).Select(_ => Pick(pack.Entries, e => e.Weight).Variety)
            .Concat((pack.Additional ?? []).SelectMany(a => Enumerable.Repeat(a.Variety, a.Count)));
        foreach (string variety in members.ToList())
        {
            var (x, y) = (target.X, target.Y);
            for (int tries = 0; tries < 30; tries++)
            {
                int cx = target.X + random.Next(-Poe2MonsterPacks.PackRadius, Poe2MonsterPacks.PackRadius + 1), cy = target.Y + random.Next(-Poe2MonsterPacks.PackRadius, Poe2MonsterPacks.PackRadius + 1);
                if (!walkable(cx, cy)) continue;
                (x, y) = (cx, cy);
                break;
            }
            yield return (variety, x, y);
        }

        T Pick<T>(IReadOnlyList<T> from, Func<T, int> weight)
        {
            int roll = random.Next(from.Sum(weight));
            foreach (var f in from) if ((roll -= weight(f)) < 0) return f;
            return from[^1];
        }
    }

    public static bool InBlast((int X, int Y) explosive, (int X, int Y) target) => Squared(explosive, target) <= (long)BlastCells * BlastCells;

    /// <summary>The Rulesets row the client gets (ExpeditionRules; the other is Expedition2Rules, 95): the class of this
    /// row, ClientExpedition, names Plunder's Point in its radius function (0x1419da230).</summary>
    public const byte Ruleset = 51;

    /// <summary>The number the messages name it by: ours, any but 0, which the client gives the rulesets it adds itself.</summary>
    public const byte RulesetNumber = 1;

    /// <summary>How many a player has: ours. No client file says it for Plunder's Point; web:maxroll.gg/poe2/resources/expedition (1.0,
    /// 2026-12-11) gives 15 for a Grand Expedition.</summary>
    public const int Explosives = 15;

    /// <summary>The client's own limits (0x1419d9fd0, 0x1419da700): at most this far from the end of the chain, and more than this apart.</summary>
    public const int ReachCells = 180, ApartCells = 20;

    /// <summary>Whether the next explosive may lie at <paramref name="at"/>.</summary>
    public static bool CanPlace(IReadOnlyList<(int X, int Y)> placed, (int X, int Y) end, (int X, int Y) at, Func<int, int, bool>? walkable) =>
        placed.Count < Explosives && Squared(end, at) <= (long)ReachCells * ReachCells
        && placed.All(p => Squared(p, at) > (long)ApartCells * ApartCells) && walkable?.Invoke(at.X, at.Y) != false;

    private static long Squared((int X, int Y) a, (int X, int Y) b)
    {
        long dx = (long)a.X - b.X, dy = (long)a.Y - b.Y;
        return dx * dx + dy * dy;
    }
}
