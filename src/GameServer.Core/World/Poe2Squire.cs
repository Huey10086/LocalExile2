namespace GameServer.Core.World;

/// <summary>
/// The Squire (Esteemed Mentor, passive node 52006): what the game data and the 1.0 client (build 27491293) say about the persistent
/// companion of the gem Summon Squire, apart from the session that runs him (InstanceSessionPoe2.Squire.cs).
/// <list type="bullet">
/// <item>His equipment is six inventories of the player's own (Inventories rows 83 to 88, ids 84 to 89), of one item each.</item>
/// <item>His level is the player's less one (the flag mercenary_companion_level_equals_player_level_minus_1), at least 1.</item>
/// <item>He costs no Spirit: GrantedEffectsPerLevel Reservation is 0 at all 40 levels of the effect.</item>
/// </list>
/// </summary>
public static class Poe2Squire
{
    /// <summary>
    /// Whether he is summoned and his equipment can be moved (Game_POE2_SQUIRE=1). Off until the real client has been seen with his
    /// object type and his inventories. What he wears is loaded and saved either way.
    /// </summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SQUIRE") == "1";

    public const string Effect = "SquireCompanionPlayer", Variety = "Metadata/Monsters/Companions/SquirePlayerSummoned";

    public const byte BodyArmourRow = 83, HelmRow = 84, GlovesRow = 85, BootsRow = 86, WeaponRow = 87, OffhandRow = 88;

    /// <summary>His equipment rows, in Inventories order.</summary>
    public static readonly byte[] Rows = [BodyArmourRow, HelmRow, GlovesRow, BootsRow, WeaponRow, OffhandRow];

    // The classes of his weapons and off hands: the client refuses the others there.
    static readonly HashSet<string> HandClasses = new(StringComparer.Ordinal)
    {
        "One Hand Sword", "Two Hand Sword", "One Hand Mace", "Two Hand Mace", "One Hand Axe", "Two Hand Axe", "Warstaff", "Spear", "Dagger", "Flail",
        "TowerShield", "Buckler", "CrestShield", "Targe",
    };

    /// <summary>Whether an item may go in one of his rows: the player's rule for the same place, and in his hands only what he can use.</summary>
    public static bool Fits(Poe2Items.ItemType type, byte row) => row switch
    {
        BodyArmourRow => Poe2Equipment.Fits(type, Poe2Equipment.BodyArmourRow),
        HelmRow => Poe2Equipment.Fits(type, Poe2Equipment.HelmRow),
        GlovesRow => Poe2Equipment.Fits(type, Poe2Equipment.GlovesRow),
        BootsRow => Poe2Equipment.Fits(type, Poe2Equipment.BootsRow),
        WeaponRow => Holds(type) && Poe2Equipment.Fits(type, Poe2Equipment.Weapon1Row),
        OffhandRow => Holds(type) && Poe2Equipment.Fits(type, Poe2Equipment.Offhand1Row),
        _ => false,
    };

    static bool Holds(Poe2Items.ItemType type) => type.ClassName is { } name && HandClasses.Contains(name);

    /// <summary>His fists: at most 6 damage, as a class of strength and dexterity has (inferred from his type's PlayerClass StrDex), and his
    /// type's critical chance, in hundredths of a percent.</summary>
    public const int FistMaximum = 6, FistCritical = 500;

    /// <summary>His level at the player's.</summary>
    public static int LevelAt(int playerLevel) => Math.Clamp(playerLevel - 1, 1, 100);

    /// <summary>How many sockets his gem has at its own level (GrantedSkillSocketNumbers: 2 from level 1, 3 from 10, 4 from 15, 5 from 20).</summary>
    public static int SocketsAt(int gemLevel) => gemLevel switch { >= 20 => 5, >= 15 => 4, >= 10 => 3, _ => 2 };

    /// <summary>
    /// What the damage he takes is multiplied by for his increased maximum life, in percent: with
    /// combined_life_+%_instead_applies_%_to_monster_difficulty_tankiness_+% (his gem's, 100) the client leaves the increases out of his
    /// life (0x142644f50) and adds them to his Toughness (0x1428278f0), which divides the damage: 100 / (100 + T), and for a negative
    /// one (100 − T) / 100 (0x142639ea0).
    /// </summary>
    public static double DamageTaken(int increasedLife) => increasedLife > 0 ? 100.0 / (100 + increasedLife) : (100 - increasedLife) / 100.0;
}
