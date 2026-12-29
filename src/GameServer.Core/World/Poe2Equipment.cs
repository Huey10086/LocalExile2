using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The PoE2 player's equipment inventories and what may go in each (PORTING-POE2.md, wave 40). The rows are
/// Inventories.datc64's on Steam build 26744644 (dat.py): row (InventoryIdKey, visual slot = the u32 at row byte 23):
/// BodyArmour1 1 (1, 6), Weapon1 2 (2, 0), Offhand1 3 (3, 1), Helm1 4 (4, 8), Amulet1 5 (5, 17), Ring1 6 (6, 14),
/// Ring2 7 (6, 15), Gloves1 8 (7, 9), Boots1 9 (8, 10), Belt1 10 (9, 16); weapon set II (wave 48) Weapon2 14 (2, 2),
/// Offhand2 15 (3, 3). The server's inventory id is row + 1. The third set, Weapon3 79 (2, 4) and Offhand3 80 (3, 5), is
/// there with the stat enable_third_weapon_set (0x4213 in build 27491293: 0x14210ab20 and 0x141c0f750 take 3 for the type
/// data's 2), the Master at Arms' Manifold Master. The third ring, Ring3 101 (6, no visual slot), is there with enable_ring_slot_3
/// (build 27643583, 0x14211a3e6), the Ritualist's Unfurled Finger.
/// </summary>
public static class Poe2Equipment
{
    public const byte BodyArmourRow = 1, Weapon1Row = 2, Offhand1Row = 3, HelmRow = 4, AmuletRow = 5, Ring1Row = 6,
        Ring2Row = 7, GlovesRow = 8, BootsRow = 9, BeltRow = 10, Weapon2Row = 14, Offhand2Row = 15,
        Weapon3Row = 79, Offhand3Row = 80, Ring3Row = 101;

    /// <summary>Inventories' visual slot of what the model does not show.</summary>
    public const byte NotShown = 31;

    /// <summary>The weapon sets every character has: 0 (I) and 1 (II), as the client numbers them (the Stats component's
    /// +0x168). Set 2 (III) comes with enable_third_weapon_set (InstanceSessionPoe2.WeaponSetCount).</summary>
    public const byte WeaponSets = 2;

    /// <summary>The equipment rows, in Inventories order.</summary>
    public static readonly byte[] Rows = [BodyArmourRow, Weapon1Row, Offhand1Row, HelmRow, AmuletRow, Ring1Row, Ring2Row, GlovesRow,
        BootsRow, BeltRow, Weapon2Row, Offhand2Row, Weapon3Row, Offhand3Row, Ring3Row];

    /// <summary>A weapon set's main hand row (0 = I, 1 = II, 2 = III).</summary>
    public static byte MainRow(byte set) => set switch { 1 => Weapon2Row, 2 => Weapon3Row, _ => Weapon1Row };

    /// <summary>A weapon set's off hand row (0 = I, 1 = II, 2 = III).</summary>
    public static byte OffRow(byte set) => set switch { 1 => Offhand2Row, 2 => Offhand3Row, _ => Offhand1Row };

    /// <summary>The weapon set a hand row belongs to, or null for any other row.</summary>
    public static byte? SetOf(byte row) => row switch
    {
        Weapon1Row or Offhand1Row => 0,
        Weapon2Row or Offhand2Row => 1,
        Weapon3Row or Offhand3Row => 2,
        _ => null,
    };

    /// <summary>The model's visual slot of an equipment row (Inventories row byte 23; <see cref="Protocol.Login.CharacterPreviewPoe2"/>).
    /// Weapon set II has its own slots (2, 3), not the hands'. A quiver is shown elsewhere: <see cref="Poe2QuiverLooks"/>.</summary>
    public static byte VisualSlot(byte row) => row switch
    {
        BodyArmourRow => 6, Weapon1Row => 0, Offhand1Row => 1, HelmRow => 8, AmuletRow => 17, Ring1Row => 14,
        Ring2Row => 15, GlovesRow => 9, BootsRow => 10, BeltRow => 16, Weapon2Row => 2, Offhand2Row => 3, Weapon3Row => 4, Offhand3Row => 5, Ring3Row => NotShown,
        _ => throw new ArgumentOutOfRangeException(nameof(row), $"row {row} is not an equipment row"),
    };

    /// <summary>What an item is to the equipment: where it may go.</summary>
    public enum Kind { None, OneHandWeapon, TwoHandWeapon, Offhand, Quiver, BodyArmour, Helmet, Gloves, Boots, Ring, Amulet, Belt }

    // ItemClasses Ids (item-types.json "className") by kind.
    static readonly Dictionary<string, Kind> ByClass = new(StringComparer.Ordinal)
    {
        ["Claw"] = Kind.OneHandWeapon, ["Dagger"] = Kind.OneHandWeapon, ["Wand"] = Kind.OneHandWeapon,
        ["One Hand Sword"] = Kind.OneHandWeapon, ["One Hand Axe"] = Kind.OneHandWeapon, ["One Hand Mace"] = Kind.OneHandWeapon,
        ["Sceptre"] = Kind.OneHandWeapon, ["Spear"] = Kind.OneHandWeapon, ["Flail"] = Kind.OneHandWeapon,
        ["Bow"] = Kind.TwoHandWeapon, ["Staff"] = Kind.TwoHandWeapon, ["Two Hand Sword"] = Kind.TwoHandWeapon,
        ["Two Hand Axe"] = Kind.TwoHandWeapon, ["Two Hand Mace"] = Kind.TwoHandWeapon, ["Warstaff"] = Kind.TwoHandWeapon,
        ["Crossbow"] = Kind.TwoHandWeapon, ["Talisman"] = Kind.TwoHandWeapon, ["TrapTool"] = Kind.TwoHandWeapon,
        // 1.0.1's ItemClasses have TowerShield, CrestShield and Targe for the shields; Shield is build 26744644's one class for all.
        ["TowerShield"] = Kind.Offhand, ["CrestShield"] = Kind.Offhand, ["Targe"] = Kind.Offhand,
        ["Shield"] = Kind.Offhand, ["Buckler"] = Kind.Offhand, ["Focus"] = Kind.Offhand, ["Quiver"] = Kind.Quiver,
        ["Body Armour"] = Kind.BodyArmour, ["Helmet"] = Kind.Helmet, ["Gloves"] = Kind.Gloves, ["Boots"] = Kind.Boots,
        ["Ring"] = Kind.Ring, ["Amulet"] = Kind.Amulet, ["Belt"] = Kind.Belt,
    };

    // The base's folder, for an item-types.json written before the generator gave every piece of equipment its class.
    static readonly Dictionary<string, string> ByFolder = new(StringComparer.Ordinal)
    {
        ["Claws"] = "Claw", ["Daggers"] = "Dagger", ["Wands"] = "Wand", ["OneHandSwords"] = "One Hand Sword",
        ["OneHandAxes"] = "One Hand Axe", ["OneHandMaces"] = "One Hand Mace", ["Sceptres"] = "Sceptre",
        ["OneHandSpears"] = "Spear", ["Flails"] = "Flail", ["Talisman"] = "Talisman", ["Bows"] = "Bow", ["Crossbows"] = "Crossbow",
        ["Staves"] = "Staff", ["Traps"] = "TrapTool", ["TwoHandSwords"] = "Two Hand Sword", ["TwoHandAxes"] = "Two Hand Axe", ["TwoHandMaces"] = "Two Hand Mace",
        ["BodyArmours"] = "Body Armour", ["Helmets"] = "Helmet", ["Gloves"] = "Gloves", ["Boots"] = "Boots", ["Shields"] = "Shield",
        ["Focii"] = "Focus", ["Rings"] = "Ring", ["Amulets"] = "Amulet", ["Belts"] = "Belt", ["Quivers"] = "Quiver",
    };

    /// <summary>The item's kind: by its ItemClasses Id, else by its base's folder (Metadata/Items/Armours/Helmets/...);
    /// <see cref="Kind.None"/> for anything else (currency, gems, flasks, hidden items).</summary>
    public static Kind KindOf(Poe2Items.ItemType type)
    {
        if (type.ClassName is { } name) return ByClass.GetValueOrDefault(name);
        if (!type.Id.StartsWith("Metadata/Items/", StringComparison.Ordinal)) return Kind.None;
        string[] parts = type.Id.Split('/');
        return parts.Length >= 2 && ByFolder.TryGetValue(parts[^2], out var klass) ? ByClass[klass] : Kind.None;
    }

    /// <summary>Whether the item goes in this equipment row: a weapon in the main hand, a shield, buckler, focus or
    /// quiver in the off hand, each armour piece and each piece of jewellery in its own (a ring in any ring row).
    /// Both weapon sets take the same. The weapons that some main hand takes beside it fit the off hand too; which pairs
    /// go together is <see cref="Together"/>'s.</summary>
    public static bool Fits(Poe2Items.ItemType type, byte row) => (KindOf(type), row) switch
    {
        (Kind.OneHandWeapon or Kind.TwoHandWeapon, Weapon1Row or Weapon2Row or Weapon3Row) => true,
        (Kind.Offhand or Kind.Quiver, Offhand1Row or Offhand2Row or Offhand3Row) => true,
        (Kind.OneHandWeapon or Kind.TwoHandWeapon, Offhand1Row or Offhand2Row or Offhand3Row) => OffHandWeapons.Contains(ClassOf(type)),
        (Kind.BodyArmour, BodyArmourRow) or (Kind.Helmet, HelmRow) or (Kind.Gloves, GlovesRow) or (Kind.Boots, BootsRow) => true,
        (Kind.Ring, Ring1Row or Ring2Row or Ring3Row) or (Kind.Amulet, AmuletRow) or (Kind.Belt, BeltRow) => true,
        _ => false,
    };

    /// <summary>The keystone of Fellflight and Nighthowl.</summary>
    public const string Feral = "keystone_feral";

    // The weapons of the off hand's columns of the client's table (Together). The two-handers need Giant's Blood, the wand
    // Arcane Archery.
    static readonly HashSet<string> OffHandWeapons = new(StringComparer.Ordinal)
        { "Dagger", "Claw", "One Hand Sword", "One Hand Axe", "One Hand Mace", "Sceptre", "Wand", "Two Hand Sword", "Two Hand Axe", "Two Hand Mace" };

    /// <summary>
    /// Whether a main hand and an off hand may be held together, by the 1.0 client's own table of WieldableClasses pairs
    /// (build 27491293, 31 × 31 bytes at 0x143bd8760, read by 0x142aa2990): a dagger, one-hand sword, axe or mace takes one
    /// of its own class, a claw a claw only; those, a wand, a spear and a flail take a shield, a focus or a sceptre; a
    /// sceptre a shield or a focus; a bow a quiver; nothing else goes beside a two-handed weapon. The function's exceptions,
    /// from the player's <paramref name="stats"/>: Giant's Blood holds a two-hand sword, axe or mace as the one-hand class, Instruments of Power
    /// takes a focus with a staff, Lord of the Wilds a sceptre that is not unique with a talisman, Arcane Archery a wand with a bow.
    /// </summary>
    public static bool Together(Poe2Items.ItemType? main, Poe2Items.ItemType? off, IReadOnlyDictionary<string, int>? stats = null, bool uniqueOff = false)
    {
        if (main is null || off is null) return true;
        bool Has(string id) => stats?.GetValueOrDefault(id) is not (null or 0);
        string m = ClassOf(main), o = ClassOf(off);
        // "Cannot Dual Wield": KeywordPopups DualWield, "two Martial Weapons, one in each hand"; wands and sceptres are none (MartialWeapon).
        if (KindOf(off) != Kind.Offhand && KindOf(off) != Kind.Quiver && o is not ("Wand" or "Sceptre") && m is not ("Wand" or "Sceptre") && Has(Feral)) return false;
        if (m == "Staff" && o == "Focus" && Has("can_equip_staff_with_focus")) return true;
        if (m == "Talisman" && o == "Sceptre" && !uniqueOff && Has("keystone_lord_of_the_wilds")) return true;
        if (m == "Bow" && o == "Wand" && (Has("keystone_arcane_archery") || Has("can_equip_wand_with_bow"))) return true;
        if (Has("keystone_giants_blood") || Has("can_wield_2h_axe_sword_mace_in_one_hand")) (m, o) = (InOneHand(m), InOneHand(o));
        if (Has("keystone_feral") && main.Weapon is not null && off.Weapon is not null) return false;   // "Cannot Dual Wield"
        bool guard = KindOf(off) == Kind.Offhand;
        return m switch
        {
            "Dagger" or "One Hand Sword" or "One Hand Axe" or "One Hand Mace" => o == m || guard || o == "Sceptre",
            "Wand" or "Spear" or "Flail" => guard || o == "Sceptre",
            "Sceptre" => guard,
            "Claw" => o == "Claw",
            "Bow" => o == "Quiver",
            _ => false,
        };

        static string InOneHand(string name) => name is "Two Hand Sword" or "Two Hand Axe" or "Two Hand Mace" ? "One" + name[3..] : name;
    }

    /// <summary>The stats of all of <see cref="Together"/>'s exceptions: what some character could hold.</summary>
    public static readonly IReadOnlyDictionary<string, int> EveryException = new[] { "keystone_giants_blood", "can_equip_staff_with_focus",
        "keystone_lord_of_the_wilds", "keystone_arcane_archery" }.ToDictionary(id => id, _ => 1);

    // The item's class name, or its folder's for an item-types.json from before every piece had its class.
    internal static bool IsSceptre(Poe2Items.ItemType? type) => type is not null && ClassOf(type) == "Sceptre";

    static string ClassOf(Poe2Items.ItemType type) =>
        type.ClassName ?? (type.Id.Split('/') is { Length: >= 2 } parts ? ByFolder.GetValueOrDefault(parts[^2]) : null) ?? "";

    /// <summary>The character screen reads each equipped item's base, then its saved unique name word for the
    /// item's own visual identity. Cosmetics are applied afterwards by <see cref="Poe2CosmeticLooks.DressPreview"/>.</summary>
    public static IReadOnlyList<VisibleItem> Preview(IEnumerable<Accounts.SavedItem>? items,
        IReadOnlyDictionary<uint, Poe2Items.ItemType> types, Poe2Uniques? uniques = null)
    {
        var preview = new List<VisibleItem>();
        foreach (var item in items ?? [])
        {
            if (item.InventoryId is 0 or > 256) continue;
            byte row = (byte)(item.InventoryId - 1);
            if (!Rows.Contains(row) || VisualSlot(row) == NotShown || !types.TryGetValue(item.TypeHash, out var type) || !Fits(type, row)) continue;
            var look = Visible(type, row);
            if (item.Rarity == (byte)ItemRarity.Unique && item.Name is [uint word, ..]
                && uniques?.ByWord(word) is { VisualIdentity: ushort art } unique && art != 0
                && string.Equals(unique.Base, type.Id, StringComparison.OrdinalIgnoreCase))
                look = look with { VisualIdentity = art };
            preview.Add(look);
        }
        return preview;
    }

    /// <summary>How the model shows an equipped item: the row's visual slot, the item's look and stance, type =
    /// ItemClasses row + 1. An item without its class gives type 0, an empty record.</summary>
    public static VisibleItem Visible(Poe2Items.ItemType type, byte row) =>
        new(VisualSlot(row), type.VisualIdentity, type.Stance ?? 0xff, (byte)(type.ItemClass is int c ? c + 1 : 0));

    /// <summary>A hand's type for the Actor's weapon records (<see cref="InstanceSkillsPoe2.WeaponRecords"/>): the
    /// item's ItemClasses row + 1, <see cref="InstanceSkillsPoe2.NoWeaponType"/> for an empty hand or an item without
    /// its class.</summary>
    public static byte HandType(Poe2Items.ItemType? type) =>
        type?.ItemClass is int c ? (byte)(c + 1) : InstanceSkillsPoe2.NoWeaponType;

    /// <summary>Stats.datc64 rows 17233 main_hand_wieldable_type and 17234 off_hand_wieldable_type, + 1.</summary>
    public static uint MainHandWieldableKey => 17234u;
    public static uint OffHandWieldableKey => 17235u;

    /// <summary>
    /// What a weapon set's hands hold, for that set's stat list: each hand's WieldableClasses row, 0 (its row Unarmed) for
    /// an empty one. The stats are not virtual, so the client never works them out itself, and build 27491293 takes a hand
    /// for empty without them. Its check of what the character can use (0x14210b480) reads the main hand's in the list of
    /// each set for a quiver (0x14210bd0e) and strikes out every set where it is not 6, Bow: the quiver is red and the
    /// client sends no request to put it on (traced live 2026-12-25: 0 for both sets with a bow worn).
    /// </summary>
    public static IReadOnlyList<(uint Key, int Value)> WieldableStats(Poe2Items.ItemType? main, Poe2Items.ItemType? off) =>
        [(MainHandWieldableKey, main?.Wieldable ?? 0), (OffHandWieldableKey, off?.Wieldable ?? 0)];

    /// <summary>The armour pieces' base defences summed (ArmourTypes; no mods or quality yet).</summary>
    public static (int Armour, int Evasion, int EnergyShield) Defences(IEnumerable<Poe2Items.ItemType> worn) =>
        worn.Aggregate((0, 0, 0), (sum, t) => t.Armour is { } a
            ? (sum.Item1 + a.Armour, sum.Item2 + a.Evasion, sum.Item3 + a.EnergyShield) : sum);
}
