using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The Blood Basin of G1_8 (vampire_landmark.arm). She cuts her hand over it, the coffin opens and the Sanguar Acolyte comes, who leaves
/// the Reforging Hammer and a magic amulet. Recorded once on the official server (28 Dec 2026, 1.0.1); the states and what they play are
/// bloodbasinlandmark.ot's and coffinlandmark.ot's, whom it brings is the coffin's Preload. The later acts have basins of the same kind: not
/// recorded, not built.
/// </summary>
public static class Poe2BloodBasin
{
    /// <summary>Env <c>Game_POE2_BLOOD_BASIN</c>, on unless "0": the basin is scenery then and nobody has the hammer.</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BLOOD_BASIN") != "0";

    const string Room = "Metadata/Terrain/Gallows/Act1/1_8/Objects/";
    public const string Basin = Room + "BloodBasinLandmark", Coffin = Room + "CoffinLandmark", Spawn = Room + "VampireSpawn",
        Acolyte = "Metadata/Monsters/Conquerors/Vampire/AssassinConquerorsRARE",
        Hammer = "Metadata/Items/QuestItems/Gallows/Conquerors/ReforgingHammer", AmuletFlag = "G1_8VampireLandmarkAmuletPickedUp";

    /// <summary>The flags of the journal's steps: the basin seen, used, and she dead (both came in one message).</summary>
    public static readonly string[] Seen = ["ConquerorsCraftingBloodBasinSeen", "ConquerorsA1BloodBasinSeenAudio"], Used = ["ConquerorsCraftingBloodBasinUsed"],
        Killed = ["ConquerorsCraftingVampireBatKilled", "ConquerorsCraftingVampireBatDefeated"];

    /// <summary>Cells to the basin at which it counts as seen: she was 37.4 away when the message came, and never nearer than 115 before.</summary>
    public const double SeenWithin = 38;

    /// <summary>Seconds after the click, each recorded once: the basin drains, the coffin opens and she speaks, she stands at the marker, and
    /// she acts.</summary>
    public const double Drains = 0.99, Opens = 1.65, Comes = 3.70, Acts = 4.43;

    /// <summary>Rows of build 27643583: MinimapIcons G1_8_BloodBasinInactive, NPCs (the acolyte) and NPCTextAudio SanguarAcolyte_Act1_Woken_Random.</summary>
    public const ushort InactiveIcon = 1219, Speaker = 1221, Woken = 29815;

    static bool Is(ServerObjectPoe2 o, string type) => string.Equals(o.TypePath, type, StringComparison.OrdinalIgnoreCase);
    public static bool IsBasin(string type) => Enabled && string.Equals(type, Basin, StringComparison.OrdinalIgnoreCase);

    public static ServerObjectPoe2 Found(ServerObjectPoe2 basin) => basin.WithState("landmark_revealed", 1).WithState("landmark_found", 1);
    public static ServerObjectPoe2 Drained(ServerObjectPoe2 basin, int stage) => basin.WithState("drained", stage) with { CannotInteract = true, MapIcon = InactiveIcon };

    /// <summary>The room as a character finds it: over once it has had the hammer. Who left the hammer lying, or died there, finds the basin
    /// full again (ours: nothing recorded says what the official server does, and the hammer comes from nowhere else).</summary>
    public static void Prepare(ServerObjectPoe2[] objects, IReadOnlySet<string> flags, Poe2Quests quests)
    {
        if (!Enabled) return;
        bool over = quests.HadItem(Hammer, flags);
        for (int i = 0; i < objects.Length; i++)
            if (Is(objects[i], Basin))
            {
                if (over || Seen.All(flags.Contains)) objects[i] = Found(objects[i]);
                if (over) objects[i] = Drained(objects[i], 2).WithState("complete", 1);
            }
            else if (over && Is(objects[i], Coffin)) objects[i] = objects[i].WithState("activated", 1);
    }
}
