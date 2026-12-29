using System.Text.Json;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.World;

/// <summary>
/// PoE2 item types and monster drops (PORTING-POE2.md, wave 25), from data/poe2/item-types.json
/// (scripts/re/poe2/item_types.py). PoE2's item data is PoE1's (<see cref="Item.Payload"/>): u32 HASH32, u16 flags, then
/// each component's data; currency is Base, Usable (no data) and Stack (u16).
/// </summary>
public static class Poe2Items
{
    /// <summary>A BaseItemTypes row: its HASH32, grid size, ItemVisualIdentity HASH16, .it components and stack size.
    /// A class's starting weapon also has its ItemClasses row, ItemStances row, weapon values, the Characters rows that
    /// start with it, the basic attack it gives and its WieldableClasses row (wave 26). <paramref name="Tags"/> are the Tags Ids a mod's spawn
    /// weights look for (the .it chain's and the row's; wave 39), null in an older file. <paramref name="Implicits"/> are
    /// the row's Implicit_Mods (wave 42), null without any. <paramref name="Gold"/> is its GoldBaseTypePrices Cost (null
    /// without a row) and <paramref name="Unsellable"/> its BaseItemTypes bool at +0x102 (GoldCoin, the gamble bases ...),
    /// which make a vendor's price (<see cref="Poe2Shops.ItemValue"/>). <paramref name="ArrowLook"/> is a quiver's
    /// ProjectileOverrides row, the arrow it shoots.</summary>
    public sealed record ItemType(string Id, int Row, string Name, uint Hash, byte Width, byte Height, int DropLevel,
        ushort VisualIdentity, string[] Components, int MaxStack = 1, int? ItemClass = null, byte? Stance = null,
        WeaponValues? Weapon = null, int[]? StartingClasses = null, BasicAttack? Attack = null,
        int? Wieldable = null, FlaskValues? Flask = null, ArmourValues? Armour = null, string? ClassName = null,
        GrantedSkill? Grants = null, string[]? Tags = null, ImplicitMod[]? Implicits = null, int? Gold = null,
        bool Unsellable = false, AttributeValues? Requirements = null, int? Block = null, int? Spirit = null,
        SocketableValues? Socketable = null, int? WaystoneTier = null, int? RuneSockets = null, int? ArrowLook = null);

    /// <summary>AttributeRequirements (wave 70): the strength, dexterity and intelligence a base needs.</summary>
    public sealed record AttributeValues(int Strength, int Dexterity, int Intelligence);

    /// <summary>A rune's, soul core's or talisman's SoulCores values (wave 70): its level requirement, SoulCoreTypes Id,
    /// whether it goes into jewellery, and per SoulCoreStatCategories entry the stats it gives an item of that kind.</summary>
    public sealed record SocketableValues(int Level, string? Type, bool Jewellery, SocketableEffect[] Effects);

    /// <summary>The stats a socketed rune gives one kind of item: <paramref name="Category"/> is the SoulCoreStatCategories
    /// Id (Martial Weapon, Caster Weapon, Wand or Staff, Armour, Body Armour ...), <paramref name="ItemClasses"/> its
    /// TargetItemClasses (empty for the broad ones), <paramref name="Bonded"/> what a player with "Gain the benefits of Bonded
    /// modifiers on Runes and Idols" has of it besides (BondedStats).</summary>
    public sealed record SocketableEffect(string? Category, int[] ItemClasses, SocketableStat[] Stats, SocketableStat[]? Bonded = null);

    /// <summary>A stat of a socketable and its value; <paramref name="Fixed"/>: the item's "increased effect of Socketed ..." does
    /// not change it (a yes-or-no stat, or one the client does not scale).</summary>
    public sealed record SocketableStat(string Id, int Value, bool Fixed = false);

    /// <summary>A BaseItemTypes Implicit_Mods entry (wave 42): the Mods row's Id and HASH16 and its stats in the order the
    /// client counts them, each rolled between <see cref="ModRange.Min"/> and <see cref="ModRange.Max"/>.</summary>
    public sealed record ImplicitMod(string Id, ushort Hash, ModRange[] Stats);

    /// <summary>A stat of a mod and its value range.</summary>
    public sealed record ModRange(string Id, int Min, int Max, int[]? Pick = null);

    /// <summary>Bejewelled bases (including the Primordial Blade) use their sockets for jewels, not augments.
    /// Test the base implicit because a unique can replace the item's implicit list.</summary>
    public static bool IsBejewelled(ItemType type) =>
        type.Implicits?.Any(m => m.Stats.Any(s => s.Id == "dummy_display_stat_bejewelled_base")) == true;

    /// <summary>The Jewel item class, distinct from support gems and runes.</summary>
    public static bool IsJewel(ItemType type) => type.ClassName == "Jewel";

    // In the 1.0 equipment socket panel code 2 accepts jewels of every colour. Code 4 displays
    // augment rings and the client suppresses jewel insertion before sending a request.
    public const SocketColour JewelSocketColour = (SocketColour)2;

    // Some uniques use a plain ring base. Only their own sockets take jewels.
    internal static bool IsBejewelled(ItemType type, Item item) => IsBejewelled(type)
        || item.Rarity == ItemRarity.Unique && item.Sockets is [{ Colour: JewelSocketColour }, ..];

    /// <summary>The kind a support gem's socket is sent with, on a skill gem and on a weapon's granted skill. The 1.0 client keeps
    /// the socket byte's upper seven bits as its kind (<c>0x1429101ff</c>, build 27491293). A click on the skill panel with a
    /// support gem on the cursor (<c>0x140c01390</c>) goes through the test <c>0x14290f9b0</c>, which takes a support gem into
    /// kind 1 only (2: jewels, 3: augments); for any other it says "This support can't be socketed into this skill" and sends
    /// nothing.</summary>
    public static SocketColour SupportSocketColour => (SocketColour)1;

    /// <summary>The type's implicit mods with each value rolled (none for a type without Implicit_Mods; nothing is drawn
    /// from <paramref name="random"/> then).</summary>
    public static IReadOnlyList<ItemMod> RollImplicits(ItemType type, Random random) =>
        type.Implicits is not { Length: > 0 } implicits ? []
            : [.. implicits.Select(m => new ItemMod(ModSection.Implicit, m.Hash, [.. m.Stats.Select(s => random.Next(s.Min, s.Max + 1))]))];

    /// <summary>Whether a saved implicit can be sent for the type: one of its Implicit_Mods, a value per stat.</summary>
    public static bool ImplicitFits(ItemType type, ItemMod mod) =>
        type.Implicits?.Any(m => m.Hash == mod.Hash && m.Stats.Length == mod.Values.Count) == true;

    /// <summary>The skill a weapon grants by itself (ItemInherentSkills: the Withered Wand's Chaos Bolt): its
    /// GrantedEffects row, cast time and per level [level, GEPL row, GESSPL row, minimum, maximum spell damage].</summary>
    public sealed record GrantedSkill(int Effect, string Id, string? Name, int CastMs, int[][] Levels);

    /// <summary>ArmourTypes: an armour's base defences (wave 33).</summary>
    // MovementPercent is ArmourTypes.IncreasedMovementSpeed, in hundredths of a percent (-300 is 3% slower).
    public sealed record ArmourValues(int Armour, int Evasion, int EnergyShield, int MovementPercent = 0, int Ward = 0);

    /// <summary>Flasks.datc64 and ComponentCharges.datc64 (wave 32): the flask's type (1 life, 2 mana), what a use
    /// recovers over <paramref name="RecoveryTenths"/> tenths of a second, the charges it holds and a use's cost.</summary>
    public sealed record FlaskValues(int Type, int LifePerUse, int ManaPerUse, int RecoveryTenths, int MaxCharges, int PerCharge,
        CharmBuff[]? Buffs = null, CharmEmpowerment[]? Empowerment = null);

    /// <summary>CharmEmpowerments: a Wildwood Empowerment bonus, a buff with its stats; <paramref name="Word"/>: the unique charm it is for.</summary>
    public sealed record CharmEmpowerment(string Id, Dictionary<string, int> Stats, uint? Word = null);

    /// <summary>A charm's effect (Flasks UtilityBuff, wave 70): a BuffDefinitions Id and its UtilityFlaskBuffs stat
    /// values; the charm's <see cref="FlaskValues.RecoveryTenths"/> is its duration.</summary>
    public sealed record CharmBuff(string Id, int[] Values);

    /// <summary>The Flasks Type of a charm (wave 70; 1 life, 2 mana).</summary>
    public const int CharmFlaskType = 3;

    /// <summary>The two flasks a new PoE2 character has.</summary>
    public const string LesserLifeFlask = "Metadata/Items/Flasks/FourFlaskLife1", LesserManaFlask = "Metadata/Items/Flasks/FourFlaskMana1";

    /// <summary>A flask or charm of the type, without charges: KeywordPopups row 132 "Flasks can only hold charges while in
    /// a Flask slot".</summary>
    public static Item CreateFlask(ItemType type) => Create(type) with { Charges = 0 };

    /// <summary>WeaponTypes: damage, attack time, reach in cells and critical chance (hundredths of a percent).</summary>
    public sealed record WeaponValues(int MinimumDamage, int MaximumDamage, int AttackMs, int Range, int Critical, int ReloadMs = 0)
    {
        /// <summary>On an equipped weapon with nonphysical damage, retain the split alongside the total hit range.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public Poe2ItemProperties.WeaponStats? DamageByType { get; init; }
    }

    /// <summary>A weapon's basic attack (ActiveSkills player_melee_*): its GEPL and GESSPL rows at level 1;
    /// <paramref name="Projectile"/> for a bow's Bow Shot and a crossbow's Crossbow Shot (item_types.py, K2).</summary>
    public sealed record BasicAttack(uint EffectsPerLevelRow, uint StatSetsPerLevelRow, bool Projectile = false);

    /// <summary>The WieldableClasses rows of the ranged weapons (bow 6, crossbow 18): their attacks fire projectiles.</summary>
    public const int BowWieldable = 6, CrossbowWieldable = 18;

    /// <summary>The WieldableClasses row of a dagger.</summary>
    public const int DaggerWieldable = 1;

    /// <summary>WieldableClasses row of a talisman.</summary>
    public const int TalismanWieldable = 26;

    /// <summary>The WieldableClasses rows of the swords, one and two handed.</summary>
    public const int SwordWieldable = 3, TwoHandSwordWieldable = 8, TwoHandMaceWieldable = 10;

    /// <summary>The weapon a class starts with (Characters StartWeapons), or null.</summary>
    public static ItemType? StartingWeapon(IReadOnlyDictionary<string, ItemType> types, int classRow) =>
        types.Values.FirstOrDefault(t => t.StartingClasses?.Contains(classRow) == true);

    /// <summary>How many of its <see cref="StartingWeapon"/> a class starts with: Characters StartWeapons lists the Shadow's
    /// Glass Shank twice.</summary>
    public static int StartingWeapons(ItemType weapon, int classRow) =>
        Math.Max(1, weapon.StartingClasses?.Count(c => c == classRow) ?? 1);

    /// <summary>How the player's model shows a weapon in the main hand: visual slot 0, type ItemClasses row + 1.</summary>
    public static VisibleItem Visible(ItemType weapon) =>
        new(CharacterPreviewPoe2.Weapon1, weapon.VisualIdentity, weapon.Stance ?? 0xff, (byte)((weapon.ItemClass ?? -1) + 1));

    public const string DefaultPath = "data/poe2/item-types.json";

    /// <summary>The item types by Id, or an empty table without the file.</summary>
    public static IReadOnlyDictionary<string, ItemType> Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return new Dictionary<string, ItemType>();
        var rows = JsonSerializer.Deserialize<ItemType[]>(File.ReadAllText(path), JsonOptions) ?? [];
        // BaseItemTypes repeats a few Ids (FourOneHandSword1 ...): the first row keeps the Id.
        return rows.GroupBy(t => t.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    }

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>An item of the type, a stack of <paramref name="stack"/> (clamped to the type's stack size), with the
    /// type's implicit mods (wave 42) rolled on <paramref name="random"/>. Without one the roll is the type's own fixed one
    /// (a generator seeded by its HASH32): a vendor's line shows the item it sells, the starting weapon is always alike.</summary>
    public static Item Create(ItemType type, int stack = 1, Random? random = null) =>
        new(type.Hash, type.Components, type.VisualIdentity)
        {
            StackSize = (ushort)Math.Clamp(stack, 1, Math.Max(1, type.MaxStack)),
            Mods = type.Implicits is { Length: > 0 } ? RollImplicits(type, random ?? new Random(unchecked((int)type.Hash))) : [],
            // These sockets are inherent. The .it socket_info limit is two on the Primordial Blade.
            Sockets = IsBejewelled(type) && type.Components.Contains("Sockets")
                ? [.. Enumerable.Repeat(new ItemSocket(JewelSocketColour), Math.Clamp(type.RuneSockets ?? 2, 1, 6))]
                : AugmentSockets(OwnSockets(type)),
        };

    /// <summary>The augment sockets a base always has: "Has 3 Sockets" (Kalguuran Forgehammer, Runemastered Spiritbone Crown), an
    /// implicit's local_has_X_sockets.</summary>
    public static int OwnSockets(ItemType type) => type.Components.Contains("Sockets")
        ? type.Implicits?.SelectMany(m => m.Stats).Where(s => s.Id == "local_has_X_sockets").Sum(s => s.Min) ?? 0 : 0;

    public static ItemSocket[] AugmentSockets(int count) => [.. Enumerable.Repeat(new ItemSocket(Poe2Crafting.AugmentSocketColour), Math.Clamp(count, 0, 6))];

    public const int DefaultDropChance = 5;

    static int _dropChance = DefaultDropChance;

    /// <summary>The chance (percent) that a monster without item quantity drops an item (gold piles apart,
    /// <see cref="Poe2Drops.GoldChance"/>); item quantity multiplies it (<see cref="Poe2Drops.Count"/>). Measured, the
    /// number is not in the client: 31 items from 616 normal monsters on the official server (27 Dec 2026, areas 1 to 5; 95 %: 3.4 to 7.1). The Gateway sets
    /// it from Game_POE2_DROP_CHANCE.</summary>
    public static int DropChance
    {
        get => Volatile.Read(ref _dropChance);
        set => Volatile.Write(ref _dropChance, Math.Clamp(value, 0, 100));
    }

    /// <summary>PoE2's gold, a pile on the ground that the character's gold takes (BaseItemTypes row 1943).</summary>
    public const string GoldCoin = "Metadata/Items/Currency/GoldCoin";

    /// <summary>The weapon classes 1.0 has bases for but does not use: UniqueStashTypes (build 27491293) has Claw, Axe,
    /// AxeTwoHand and Flail disabled. Trap has no unique either but is not disabled: it is the Shadow's weapon (Characters
    /// StartingWeapon). Sword (30) counts both hands, as Mace (48) does: their two-handed rows are 0 and disabled. The fishing rod is not a drop either (it has no unique
    /// and is no PoE2 equipment slot).</summary>
    public static readonly IReadOnlySet<string> UnreleasedClasses = new HashSet<string>(StringComparer.Ordinal)
    {
        "Claw", "One Hand Axe", "Two Hand Axe", "Flail", "FishingRod",
    };

    // Equipment without WeaponTypes or ArmourTypes values.
    static readonly HashSet<string> ValuelessGear = new(StringComparer.Ordinal) { "Wand", "Staff", "Sceptre", "Quiver" };

    /// <summary>The equipment bases that may drop: PoE2's own bases (their file names start with "Four", as
    /// FourOneHandMace1, and the talismans' with "Talisman"; the rest are PoE1's, dev items and skill-made ones), weapons,
    /// armours, quivers and jewellery, of a released class (<see cref="UnreleasedClasses"/>).</summary>
    // Not the gamble placeholders ("Random Belt", ".../FourBeltGamble": ItemClasses HiddenItem, BaseItemTypes' unsellable
    // flag), which the game never drops (live 2026-11-29 a "Random Belt" with no stats dropped), nor the ascendancy's own
    // gloves (unsellable too).
    public static bool IsGearBase(ItemType type) =>
        (type.Id.Contains("/Four", StringComparison.Ordinal) || type.Id.Contains("/Talismans/Talisman", StringComparison.Ordinal))
        && type.ClassName != "HiddenItem" && !type.Unsellable
        && !type.Id.EndsWith("Gamble", StringComparison.Ordinal) && (type.ClassName is null || !UnreleasedClasses.Contains(type.ClassName))
        && (type.Weapon is not null || type.Armour is not null || (type.ClassName is { } name && ValuelessGear.Contains(name))
            || type.Id.StartsWith("Metadata/Items/Rings/") || type.Id.StartsWith("Metadata/Items/Amulets/") || type.Id.StartsWith("Metadata/Items/Belts/"));

    // The bases that BaseItemTypes has no flag for, though they have a source of their own; nearly all have DropLevel 1,
    // so the item level does not hold them back (build 27491293). By the words of their file names:
    // - Verisium: made from the plain base (Expedition2VerisiumCrafts: 778 of the 791 are a NewBaseType there, the others
    //   the forms of uniques and of the ascendancy's gloves); they have the runeforged tag;
    // - Demigod: "Golden ...", a league race's prize (their PoE1 forms are tagged demigods and not_for_sale);
    // - Lake: what a Fragmented Mirror offers (KeywordPopups FragmentedMirror lists the eight);
    // - Delirium, Breach: these leagues' jewellery, by the Ids only;
    // - Unique, RingBase ("Ring"), StrDexIntBase ("Garment"): what uniques are made on (uniques.json).
    static readonly string[] SpecialBases = ["Verisium", "Demigod", "Lake", "Delirium", "Breach", "Unique", "RingBase", "StrDexIntBase"];

    /// <summary>Whether a base has a source of its own (<see cref="SpecialBases"/>) and so is none of what any monster,
    /// chest or vendor has.</summary>
    public static bool IsSpecialBase(ItemType type)
    {
        string file = type.Id[(type.Id.LastIndexOf('/') + 1)..];
        return type.Tags?.Contains("runeforged") == true || SpecialBases.Any(s => file.Contains(s, StringComparison.Ordinal));
    }

    /// <summary>A gear base of the general pool: what any monster, chest or vendor may have.</summary>
    public static bool IsGeneralGearBase(ItemType type) => IsGearBase(type) && !IsSpecialBase(type);
}
