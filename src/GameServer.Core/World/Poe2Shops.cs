using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The camp vendors' stock (PORTING-POE2.md, waves 41 and 71). The client files name the shops (NPCShop G1_Weapons,
/// G1_Magic, G1_Gamble ...) but not what they sell, so the lines are the server's; what each vendor sells follows the
/// game (wave 71, I3-drops.md):
/// <list type="bullet">
/// <item>Renly (NPCShop G1_Weapons): martial weapons, quivers and armour, normal and magic, rolled at the character's
/// level (<see cref="RenlyClasses"/>);</item>
/// <item>Una (G1_Magic): Scrolls of Wisdom and flasks (<see cref="Supplies"/>), then caster weapons and jewellery
/// (<see cref="UnaClasses"/>); her SellItems option is the Disenchant (<see cref="Disenchant"/>);</item>
/// <item>Finn (G1_Gamble): the gamble bases ("Random Ring" ...), each bought once and turned into a random item of its
/// class (<see cref="Gamble"/>);</item>
/// <item>any other BuyItems NPC: the supplies.</item>
/// </list>
/// Every price is the item's own gold value as the client computes it (<see cref="ItemValue"/>): the Scroll of Wisdom's
/// GoldBaseTypePrices cost is 25 and Una asks 25 for one (public guides), and GameConstants has no buy multiplier (its
/// SellPriceMultiplier 0.11 is the sale's). Rolled lines are sold once; the supplies are restocked. A part of the stock
/// rerolls at each level up (<see cref="Refresh"/>: "vendors refresh a portion of their stock whenever you level up").
/// </summary>
public static class Poe2Shops
{
    /// <summary>One line of a vendor's stock: an item type (BaseItemTypes Id), its stack, its price in gold, the rolled
    /// item it sells (null: a new item of the type, <see cref="Create"/>), and whether the line stays after a buy (the
    /// supplies) or goes (a rolled item, a gamble base).</summary>
    public sealed record Offer(string TypeId, int Stack, int Gold, Item? Item = null, bool Restock = true);

    /// <summary>A tab of a vendor's buy window: its name and its lines. A tab with a ClientStrings row is named by the
    /// client from that row (0xaf's tab element: the row's text when the name sent is empty, reader 0x1426faa40 → row
    /// lookup 0x142567f30, rows of 0x34 bytes); <paramref name="Name"/> then only tells the server's tabs apart.</summary>
    public sealed record Tab(string Name, IReadOnlyList<Offer> Offers, uint? ClientString = null);

    /// <summary>The vendors of the Act 1 camp, by what they sell.</summary>
    public enum Vendor { Supplies, Weapons, Magic, Gamble, CampArmour, CampWeapons }

    /// <summary>The vendor an NPC type is: the last segment of its path starting with Renly, Una or Finn (their
    /// post-quest variants RenlyAfterIronCount, UnaHoodedOneInjured, FinnHoodedMentorInjured ... sell the same).</summary>
    public static Vendor VendorOf(string npcType)
    {
        if (NpcShops.TryGetValue(npcType, out var shop)) return shop.Vendor;
        string last = npcType[(npcType.LastIndexOf('/') + 1)..];
        return last.StartsWith("Renly", StringComparison.OrdinalIgnoreCase) ? Vendor.Weapons
            : last.StartsWith("Una", StringComparison.OrdinalIgnoreCase) ? Vendor.Magic
            : last.StartsWith("Finn", StringComparison.OrdinalIgnoreCase) ? Vendor.Gamble
            : Vendor.Supplies;
    }

    /// <summary>The NPCShop row the buy window names (0xaf): G1_Weapons 12, G1_Magic 13, G1_Gamble 14 (NPCShop.datc64,
    /// build 26744644; Act 1's rows; the other acts' are G2_* 15–17 ... ), 0 (NoRandomItems) for the supplies.</summary>
    public static ushort ShopRow(Vendor vendor) => vendor switch
    {
        Vendor.Weapons => 12,
        Vendor.Magic => 13,
        Vendor.Gamble => 14,
        _ => 0,
    };

    /// <summary>The NPCShop row an NPC's buy window names: its own shop when <see cref="NpcShops"/> has it (the later
    /// acts, wave 99), else its vendor's Act 1 row (<see cref="ShopRow(Vendor)"/>).</summary>
    public static ushort ShopRow(string npcType) =>
        NpcShops.TryGetValue(npcType, out var shop) ? shop.Row : ShopRow(VendorOf(npcType));

    /// <summary>
    /// The shops of NPCs past Act 1 (wave 99; empty unless the Gateway serves the later acts): NPC type → what it sells
    /// and its NPCShop row. The client data links them: NPCs +ShopSet → NPCShops (Id, Shop) → NPCShop, the row the
    /// buy window names. Act 1's three resolve to wave 71's constants (Renly → G1_weapons → 12, Una → G1_Magic → 13,
    /// Finn → G1_Gamble → 14); Act 2: Shambrin (MarakethTrader) G2_Weapons 15, Zarka (MarakethMystic) G2_Magic 16, Risu
    /// G2_Gamble 17; Act 3: Oswald G3_Weapons 18, Servi G3_Magic 19, Alva G3_Gamble 20; Act 4: Dannig G4_Weapons 21, Rog
    /// G4_Magic 22, Tujen G4_Gamble 23; each interlude's three G6_Weapons / G6_Magic / G6_Gamble 27–29.
    /// </summary>
    public static IReadOnlyDictionary<string, (Vendor Vendor, ushort Row)> NpcShops { get; set; } =
        new Dictionary<string, (Vendor, ushort)>(StringComparer.OrdinalIgnoreCase);

    /// <summary>What a shop sells by its NPCShops Id: "…_Weapons" / "…Weapon…" Renly's lines, "…_Magic" / "…Caster…"
    /// Una's, "…_Gamble" Finn's gamble (not a rune gamble), anything else (runes, jewellery, maps) the supplies, whose
    /// stock the client data does not name either.</summary>
    public static Vendor VendorOfShop(string shopId) =>
        shopId.EndsWith("_Gamble", StringComparison.OrdinalIgnoreCase) && !shopId.Contains("Rune", StringComparison.OrdinalIgnoreCase) ? Vendor.Gamble
        : shopId == "DepthVendor" ? Vendor.CampArmour : shopId == "OutskirtsVendor" ? Vendor.CampWeapons
        : shopId.Contains("Weapon", StringComparison.OrdinalIgnoreCase) ? Vendor.Weapons
        : shopId.EndsWith("_Magic", StringComparison.OrdinalIgnoreCase) || shopId.Contains("Caster", StringComparison.OrdinalIgnoreCase) ? Vendor.Magic
        : Vendor.Supplies;

    /// <summary>The <see cref="NpcShops"/> of object types that name a shop (server-objects-later.json "shop" /
    /// "shopRow") and offer BuyItems (a glyph's ShopSet is not a shop).</summary>
    public static Dictionary<string, (Vendor Vendor, ushort Row)> ShopsOf(IEnumerable<Poe2ServerObjects.ObjectType> types) =>
        types.Where(t => t.Shop is not null && t.ShopRow is >= 0 and <= ushort.MaxValue && (t.Talk ?? []).Any(o => o.Category == "BuyItems"))
            .ToDictionary(t => t.Id, t => (VendorOfShop(t.Shop!), (ushort)t.ShopRow!.Value), StringComparer.OrdinalIgnoreCase);

    /// <summary>The item classes Renly sells (poe2wiki: "martial weapons and armours": weapons, body armours, helmets,
    /// gloves, boots, shields (one class before 1.0, three there), quivers and belts), weapons and quivers in his first tab, the rest in the second. The martial weapons are ActiveSkillWeaponRequirement
    /// row 44's ("Any Martial Weapon"), of the released classes.</summary>
    public static readonly IReadOnlySet<string> RenlyWeapons = new HashSet<string>
        { "One Hand Mace", "Two Hand Mace", "One Hand Sword", "Two Hand Sword", "Dagger", "Talisman", "Warstaff", "Spear", "Bow", "Crossbow", "Quiver" };

    public static readonly IReadOnlySet<string> RenlyArmour = new HashSet<string>
        { "Body Armour", "Helmet", "Gloves", "Boots", "Shield", "TowerShield", "CrestShield", "Targe", "Buckler", "Belt" };

    public static IEnumerable<string> RenlyClasses => RenlyWeapons.Concat(RenlyArmour);

    /// <summary>The item classes Una sells after her supplies (she is the "magic items merchant": caster weapons and
    /// jewellery; medium confidence, the wiki's list could not be read).</summary>
    public static readonly IReadOnlySet<string> UnaClasses = new HashSet<string> { "Wand", "Staff", "Sceptre", "Focus", "Ring", "Amulet" };

    /// <summary>How many rolled lines a tab holds (ours: the window's 12 × 11 grid holds far more; PoE2's vendors show
    /// one to two dozen items).</summary>
    public const int WeaponLines = 12, ArmourLines = 16, CasterLines = 12;

    /// <summary>The chance (percent) that a rolled vendor line is magic (ours, low confidence; the rest are normal; PoE2's
    /// campaign vendors sell normal and magic items, never rare).</summary>
    public const int MagicLinePercent = 40;

    /// <summary>The share (percent) of the rolled lines rerolled at each level up. Not derived: ours, from the public
    /// "vendors refresh a portion of their stock whenever you level up". The client has no refresh rule (the stock is
    /// the server's, sent as inventories at each opening), and neither NPCShop nor NPCShops (build 26744644) has a
    /// level or refresh column (PORTING-POE2.md, "Vendor stock refresh").</summary>
    public const int RefreshPercent = 34;

    // ---- The stock as recorded ----

    /// <summary>
    /// Env <c>Game_POE2_RECORDED_VENDORS</c>, on unless "0" (then the two tabs above): the stock of a weapon vendor and of a caster vendor as Renly's
    /// and Una's was on the official server, 28 Dec, 1.0.1, at levels 3 to 14 (365 gear lines, 11 stocks of Una, 4 of Renly, 9 level-ups):
    /// <list type="bullet">
    /// <item>one list of lines in the order of their classes, laid column by column into tabs of 12 x 11, the next tab begun when a line has no
    /// room: Una 22 with the Scroll of Wisdom in the corner, Renly 53 to 55;</item>
    /// <item>each line's class by the share it had there (<see cref="RenlyShares"/>, <see cref="UnaShares"/>), its base among those the character's
    /// level reaches, newer ones more often (<see cref="BaseAge"/>), the same one as often as it comes;</item>
    /// <item>item levels even from three below to three above the character's, 2 at least and 15, the town's level, at most: the 15 only
    /// for a character up to that level, as a higher one was not recorded;</item>
    /// <item>normal 21 %, magic 78 %, rare 1.1 % (75, 286 and 4 lines); flasks half magic, never rare;</item>
    /// <item>at a level-up a line with an item level outside the new range goes (24 of 24), another stays with 41 % (62 of 150), a flask with
    /// half (23 of 46), and new ones fill the list up.</item>
    /// </list>
    /// Above level 14 and in the later acts nothing was recorded: the same rules hold there, which is ours. The tabs have no names: the client
    /// numbers them, and "Buyback" follows once something was sold (52 windows; looked at on the film).
    /// </summary>
    public static bool Recorded { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RECORDED_VENDORS") != "0";

    public const int LevelSpread = 3, LowestItemLevel = 2, TownLevel = 15, KeptPercent = 41, KeptFlaskPercent = 50, UnaLines = 22, RenlyLeast = 53, RenlyMost = 55;
    public const int RarePermille = 11, MagicPermille = 784;

    /// <summary>A base's weight falls to 1/e in so many levels between its drop level and the character's: fitted to 279 lines (8 to 12 fit alike,
    /// every base alike is worse by 9 log units).</summary>
    public const double BaseAge = 10;

    /// <summary>The classes in the order of the window, with their recorded lines (214 of Renly's in four stocks, 210 of Una's in ten).</summary>
    public static readonly IReadOnlyList<(string Class, int Share)> RenlyShares =
    [
        ("Two Hand Sword", 11), ("Two Hand Mace", 9), ("Warstaff", 12), ("Bow", 16), ("Crossbow", 16), ("TowerShield", 5), ("One Hand Sword", 10),
        ("One Hand Mace", 7), ("Body Armour", 25), ("Targe", 3), ("CrestShield", 5), ("Quiver", 1), ("TrapTool", 7), ("Talisman", 6), ("Helmet", 20),
        ("Gloves", 18), ("Boots", 15), ("Buckler", 7), ("Belt", 3), ("Spear", 12), ("Dagger", 6),
    ];
    public static readonly IReadOnlyList<(string Class, int Share)> UnaShares =
    [
        ("Sceptre", 54), ("Focus", 17), ("Staff", 33), ("Wand", 37), ("LifeFlask", 27), ("ManaFlask", 28), ("Amulet", 7), ("Ring", 4), ("UtilityFlask", 3),
    ];

    static bool IsFlask(Poe2Items.ItemType type) => type.ClassName is "LifeFlask" or "ManaFlask" or "UtilityFlask";

    static (int Least, int Most) ItemLevels(int level) =>
        (Math.Max(LowestItemLevel, level - LevelSpread), level <= TownLevel ? Math.Min(TownLevel, level + LevelSpread) : Math.Min(100, level + LevelSpread));

    static List<Offer> RecordedLines(IReadOnlyDictionary<string, Poe2Items.ItemType> types, IReadOnlyList<(string Class, int Share)> shares, int count, int level,
        Random random, Poe2ModTable? mods)
    {
        var pools = shares.Select(s => (s.Share, Bases: types.Values.Where(t => t.ClassName == s.Class && t.DropLevel <= level && Item.CanSerialize(t.Components)
                && (Poe2Items.IsGeneralGearBase(t) || IsFlask(t) && t.Id.Contains("/Four", StringComparison.Ordinal)))
            .GroupBy(t => t.Hash).Select(g => g.First()).OrderBy(t => t.Row).ToList())).Where(p => p.Bases.Count > 0).ToList();
        var lines = new List<Offer>();
        if (pools.Count == 0) return lines;
        var (least, most) = ItemLevels(level);
        while (lines.Count < count)
        {
            var bases = Pick(pools, p => p.Share).Bases;
            var type = Pick(bases, t => Math.Exp((t.DropLevel - level) / BaseAge));
            int roll = random.Next(1000);
            var rarity = IsFlask(type) ? random.Next(2) == 0 ? ItemRarity.Normal : ItemRarity.Magic
                : roll < RarePermille ? ItemRarity.Rare : roll < RarePermille + MagicPermille ? ItemRarity.Magic : ItemRarity.Normal;
            var item = Create(type, new(type.Id, 1, 0)) is var made && IsFlask(type) ? made : Poe2Items.Create(type, 1, random);
            item = item with { ItemLevel = (byte)random.Next(least, most + 1), RequiredLevel = type.DropLevel };
            if (rarity != ItemRarity.Normal && mods is { Count: > 0 })
                item = Poe2Currency.RollDropRarity(item, type, mods, random, 0, rarity, rarity) with { Identified = true };
            lines.Add(Line(type, item, mods, restock: false));
        }
        return lines;

        T Pick<T>(IReadOnlyList<T> all, Func<T, double> weight)
        {
            double at = random.NextDouble() * all.Sum(weight);
            foreach (var one in all) if ((at -= weight(one)) < 0) return one;
            return all[^1];
        }
    }

    // The lines in the window's order, a new tab where one has no room.
    static List<Tab> Laid(IEnumerable<Offer> lines, IReadOnlyList<(string Class, int Share)> shares, IReadOnlyDictionary<string, Poe2Items.ItemType> types, string[] names,
        Offer? corner)
    {
        var order = shares.Select((s, i) => (s.Class, i)).ToDictionary(s => s.Class, s => s.i);
        var sorted = lines.Where(o => types.ContainsKey(o.TypeId)).OrderBy(o => order.GetValueOrDefault(types[o.TypeId].ClassName ?? "", int.MaxValue)).ThenBy(o => types[o.TypeId].Row);
        List<List<Offer>> tabs = [corner is null ? [] : [corner]];
        var slot = InstanceNpcsPoe2.ShopTabSlot;
        Poe2Inventory New() => new(0, slot.Width, slot.Height);
        var grid = New();
        if (corner is not null) grid.Restore(Create(types[corner.TypeId], corner), 1, 1, (byte)(slot.Width - 1), 0);
        foreach (var o in sorted)
        {
            var type = types[o.TypeId];
            if (grid.FreeCellByColumn(type.Width, type.Height) is not { } cell)
            {
                grid = New();
                tabs.Add([]);
                if (grid.FreeCellByColumn(type.Width, type.Height) is not { } first) continue;
                cell = first;
            }
            grid.Restore(Create(type, o), type.Width, type.Height, cell.X, cell.Y);
            tabs[^1].Add(o);
        }
        return [.. tabs.Where(t => t.Count > 0).Select((t, i) => new Tab(names[Math.Min(i, names.Length - 1)] + (i >= names.Length ? $" {i + 1}" : ""), t))];
    }

    // The recorded stock, old lines first; null for a vendor of another kind.
    static List<Tab>? RecordedStock(string npcType, IReadOnlyDictionary<string, Poe2Items.ItemType> types, int level, Random random, Poe2ModTable? mods, IReadOnlyList<Tab>? old)
    {
        var vendor = VendorOf(npcType);
        if (!Recorded || vendor is not (Vendor.Weapons or Vendor.Magic)) return null;
        bool una = vendor == Vendor.Magic;
        var shares = una ? UnaShares : RenlyShares;
        var scroll = una && types.TryGetValue(ScrollOfWisdom, out var wisdom) ? Line(wisdom, Poe2Items.Create(wisdom), mods) : null;
        int count = una ? UnaLines - 1 : random.Next(RenlyLeast, RenlyMost + 1);
        var (least, most) = ItemLevels(level);
        List<Offer> lines = [.. (old ?? []).SelectMany(t => t.Offers).Where(o => !o.Restock && o.Item is { } item && types.TryGetValue(o.TypeId, out var type)
            && item.ItemLevel >= least && item.ItemLevel <= most && random.Next(100) < (IsFlask(type) ? KeptFlaskPercent : KeptPercent)).Take(count)];
        lines.AddRange(RecordedLines(types, shares, count - lines.Count, level, random, mods));
        return Laid(lines, shares, types, una ? ["Equipment"] : ["Weapons", "Weapons and Armour", "Armour"], scroll);
    }

    /// <summary>The supplies (Una's first tab, and any other vendor's): Scrolls of Wisdom and the life and mana flasks of
    /// the two highest tiers the character's level reaches (flasks: ours, medium confidence), restocked.</summary>
    public static IReadOnlyList<Offer> Supplies(IReadOnlyDictionary<string, Poe2Items.ItemType> types, Poe2ModTable? mods, int level)
    {
        var lines = new List<Offer>();
        foreach (bool life in new[] { true, false })
        {
            var flasks = types.Values.Where(t => t.Id.StartsWith(life ? "Metadata/Items/Flasks/FourFlaskLife" : "Metadata/Items/Flasks/FourFlaskMana",
                    StringComparison.Ordinal) && t.DropLevel <= Math.Max(1, level))
                .OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).Take(2).OrderBy(t => t.DropLevel);
            lines.AddRange(flasks.Select(t => Line(t, Create(t, new(t.Id, 1, 0)), mods)));
        }
        if (types.TryGetValue(ScrollOfWisdom, out var wisdom)) lines.Add(Line(wisdom, Poe2Items.Create(wisdom), mods));
        return lines;
    }

    public const string ScrollOfWisdom = "Metadata/Items/Currency/CurrencyIdentification";

    static Offer Line(Poe2Items.ItemType type, Item item, Poe2ModTable? mods, bool restock = true) =>
        new(type.Id, item.StackSize, Math.Max(1, ItemValue(item, type, mods ?? Poe2ModTable.Empty)), restock ? null : item, restock);

    /// <summary>
    /// A vendor's tabs at a character level, rolled on <paramref name="random"/>: see the class summary. A tab with
    /// nothing in it is left out. A gamble base only turns into its item when bought (<see cref="Gamble"/>).
    /// </summary>
    public static IReadOnlyList<Tab> Stock(string npcType, IReadOnlyDictionary<string, Poe2Items.ItemType> types, int level, Random random,
        Poe2ModTable? mods = null)
    {
        level = Math.Clamp(level, 1, 100);
        if (RecordedStock(npcType, types, level, random, mods, null) is { } recorded) return recorded;
        var tabs = VendorOf(npcType) switch
        {
            Vendor.Weapons => new List<Tab>
            {
                new("Weapons", RollLines(types, RenlyWeapons, WeaponLines, level, random, mods)),
                new("Armour", RollLines(types, RenlyArmour, ArmourLines, level, random, mods)),
            },
            Vendor.Magic => [new("Supplies", Supplies(types, mods, level)), new("Equipment", RollLines(types, UnaClasses, CasterLines, level, random, mods))],
            // The Troubled Camps' Gwendolyn and Sebastian (web, Maxroll's "Campaign Secrets"): armour and martial weapons, all at least magic.
            Vendor.CampArmour => [new("Armour", RollLines(types, RenlyArmour, ArmourLines, level, random, mods, magic: true))],
            Vendor.CampWeapons => [new("Weapons", RollLines(types, RenlyWeapons, WeaponLines, level, random, mods, magic: true))],
            Vendor.Gamble => GambleTabs(GambleLines(types, level, mods)),
            _ => [new("Supplies", Supplies(types, mods, level))],
        };
        return [.. tabs.Where(t => t.Offers.Count > 0)];
    }

    /// <summary>Up to <paramref name="count"/> rolled lines of different bases of the classes, item level the character's
    /// level and bases its level reaches (and the server can write), normal or magic (<see cref="MagicLinePercent"/>), identified (the window shows
    /// the mods), priced at their value.</summary>
    public static IReadOnlyList<Offer> RollLines(IReadOnlyDictionary<string, Poe2Items.ItemType> types, IReadOnlySet<string> classes, int count,
        int level, Random random, Poe2ModTable? mods, bool magic = false)
    {
        var pool = types.Values.Where(t => Poe2Items.IsGeneralGearBase(t) && t.ClassName is { } c && classes.Contains(c) && t.DropLevel <= level && Item.CanSerialize(t.Components))
            .GroupBy(t => t.Hash).Select(g => g.First()).OrderBy(t => t.Row).ToList();
        var lines = new List<Offer>();
        while (lines.Count < count && pool.Count > 0)
        {
            int i = random.Next(pool.Count);
            var type = pool[i];
            pool.RemoveAt(i);
            lines.Add(Line(type, RollItem(type, level, random, mods, magic), mods, restock: false));
        }
        return [.. lines.OrderBy(o => types[o.TypeId].Row)];
    }

    static Item RollItem(Poe2Items.ItemType type, int level, Random random, Poe2ModTable? mods, bool magic = false)
    {
        var item = Poe2Items.Create(type, 1, random) with { ItemLevel = (byte)level, RequiredLevel = type.DropLevel };
        if (mods is not { Count: > 0 }) return item;
        if (magic) return Poe2Currency.RollDropRarity(item, type, mods, random, 0, ItemRarity.Magic, ItemRarity.Rare) with { Identified = true };
        if (random.Next(100) >= MagicLinePercent) return item;
        return Poe2Currency.RollDropRarity(item, type, mods, random, 0, ItemRarity.Magic, ItemRarity.Magic) with { Identified = true };
    }

    /// <summary>Finn's gamble lines: every gamble base ("Random X", <c>...Gamble</c>) of a released class whose DropLevel
    /// the level reaches and which has at least one base to become, at its GoldBaseTypePrices price, each bought once.</summary>
    public static IReadOnlyList<Offer> GambleLines(IReadOnlyDictionary<string, Poe2Items.ItemType> types, int level, Poe2ModTable? mods) =>
        [.. types.Values.Where(t => t.Id.EndsWith("Gamble", StringComparison.Ordinal) && t.DropLevel <= level && Item.CanSerialize(t.Components)
                && GambleBases(types, t, level).Count > 0)
            .OrderBy(t => t.Row).Select(t => Line(t, Poe2Items.Create(t), mods, restock: false))
            .Select(o => Recorded && GamblePrice(o.TypeId) is { } price ? o with { Gold = price } : o)];

    /// <summary>
    /// What a gamble costs, as recorded on the official server, 28 Dec, 1.0.1: all 35 lines of one visit at level 2. The rule is not in the
    /// client: GamblePrices (a base cost, a cost per level and an exponent per level, by the schema) is not in its bundles, and one level does not give
    /// three numbers. So these hold at EVERY level, which is ours and surely too cheap for a high one; GoldBaseTypePrices, used before, was
    /// wrong in all 35 (300, 350, 250, 500, 1000, 1500, 800). Null: a base that was not in the window (its table price stays).
    /// </summary>
    public static int? GamblePrice(string typeId)
    {
        string name = typeId[(typeId.LastIndexOf('/') + 1)..];
        if (!name.StartsWith("Four", StringComparison.Ordinal) || !name.EndsWith("Gamble", StringComparison.Ordinal)) return null;
        name = name[4..^6];
        return name is "OneHandSword" or "OneHandMace" or "Spear" or "Dagger" or "Wand" or "Bow" or "Sceptre" ? 349
            : name is "TwoHandSword" or "TwoHandMace" or "Quarterstaff" or "Staff" or "Crossbow" or "Trap" or "Talisman" || Kind("Body") ? 437
            : Kind("Helmet") || Kind("Shield") || name == "Focus" ? 316
            : Kind("Gloves") || Kind("Boots") ? 306
            : name switch { "Quiver" => 1030, "Ring" => 2060, "Amulet" => 3090, "Belt" => 1648, _ => null };

        bool Kind(string kind) => name.StartsWith(kind, StringComparison.Ordinal);
    }

    /// <summary>
    /// The gamble window's tabs, named by the client's own strings: ClientStrings rows 9001 GambleTabNameWeapons
    /// "Weapons", 9002 GambleTabNameArmour "Armour", 9003 GambleTabNameOffHands "Off-Hands", 9004 GambleTabNameJewellery
    /// "Jewellery", 9005 GambleTabNameAugments "Augments" (1.0; 8994 to 8998 on build 26744644, whose client code never
    /// names these rows, no immediate 0x2322 … 0x2327 near the buy window): they reach the window only as the 0xaf tab element's
    /// ClientStrings row, so the server picks them, as it picks the window's lines.
    /// <para>Which base goes in which tab: GamblePrices, whose schema has each base's TabName (ClientStrings) and NewTab,
    /// is not in this build's bundles, and every gamble base's ItemClass is HiddenItem, so no table says it. The tabs
    /// follow the gamble bases' own folders (BaseItemTypes Id, NPCShopGamblerVisualIdentity rows 0–51 list them in this
    /// order): Items/Weapons/ Weapons; Armours/BodyArmours, Helmets, Gloves, Boots Armour; Armours/Shields (with the
    /// buckler), Armours/Focii and Quivers Off-Hands; Amulets, Rings, Belts Jewellery; Runes Augments (SoulCore's
    /// ItemClassCategories text is "[Augment]"). Any other base (none on this build) goes in the Weapons tab.</para>
    /// </summary>
    public static IReadOnlyList<Tab> GambleTabs(IReadOnlyList<Offer> lines) =>
        [.. lines.GroupBy(o => GambleTabOf(o.TypeId)).OrderBy(g => g.Key.Row)
            .Select(g => new Tab(g.Key.Name, [.. g], g.Key.Row))];

    /// <summary>ClientStrings rows of the gamble tabs (see <see cref="GambleTabs"/>).</summary>
    public static uint GambleTabWeapons => 9001u;
    public static uint GambleTabArmour => GambleTabWeapons + 1;
    public static uint GambleTabOffHands => GambleTabWeapons + 2;
    public static uint GambleTabJewellery => GambleTabWeapons + 3;
    public static uint GambleTabAugments => GambleTabWeapons + 4;

    static (string Name, uint Row) GambleTabOf(string typeId)
    {
        bool In(string folder) => typeId.Contains("/Items/" + folder, StringComparison.Ordinal);
        return In("Armours/BodyArmours/") || In("Armours/Helmets/") || In("Armours/Gloves/") || In("Armours/Boots/") ? ("Armour", GambleTabArmour)
            : In("Armours/Shields/") || In("Armours/Focii/") || In("Quivers/") ? ("Off-Hands", GambleTabOffHands)
            : In("Amulets/") || In("Rings/") || In("Belts/") ? ("Jewellery", GambleTabJewellery)
            : In("Runes/") || In("SoulCores/") ? ("Augments", GambleTabAugments)
            : ("Weapons", GambleTabWeapons);
    }

    /// <summary>The bases a gamble base can become: the gear bases (<see cref="Poe2Items.IsGearBase"/>) whose Id is the
    /// gamble's without "Gamble" and a number (FourBodyStrGamble: FourBodyStr1, FourBodyStr2 ...; not FourBodyStrDex1),
    /// which the level reaches. Only the file name counts: FourSceptreGamble is in the maces' folder, and FourTalismanGamble
    /// stands for Talisman1, Talisman2 ... in another.</summary>
    public static IReadOnlyList<Poe2Items.ItemType> GambleBases(IReadOnlyDictionary<string, Poe2Items.ItemType> types, Poe2Items.ItemType gamble, int level)
    {
        string stem = Name(gamble.Id)[..^"Gamble".Length];
        return [.. types.Values.Where(t => Name(t.Id) is var name && name.Length > stem.Length && name.StartsWith(stem, StringComparison.Ordinal)
                && name.AsSpan(stem.Length).IndexOfAnyExceptInRange('0', '9') < 0 && Poe2Items.IsGearBase(t) && t.DropLevel <= Math.Max(1, level)
                && Item.CanSerialize(t.Components))
            .GroupBy(t => t.Hash).Select(g => g.First()).OrderBy(t => t.Row)];

        static string Name(string id) => id[(id.LastIndexOf('/') + 1)..] is var file && file.StartsWith("Four", StringComparison.Ordinal) ? file[4..] : file;
    }

    /// <summary>
    /// The gamble's odds (percent): magic, rare, the rest unique. <b>Not derived: ours</b>, kept until a rule is found;
    /// a unique needs one of the base in the pool, else rare. Searched for build 26744644: GamblePrices (the schema's
    /// gamble table: price per level and tab, no rarity column) is not in the bundles; NPCShop G1_Gamble … Endgame_Gamble
    /// (rows 14 … 35) have empty arrays and only mode 3 (the window's "Gamble" title); NPCVendorDialogue's
    /// FinnGambleNormal / Magic / Rare / Unique (rows 16–19, likewise Alva, Risu, Hilda, the Cruelty gambler) are the
    /// voice lines for each outcome (NPCVendorDialogueConditions 9–12 BuyNormal/Magic/Rare/UniqueGeneric, a rarity each)
    /// with no weight; ItemClasses has no gamble weight. The dialogue rows show that a gamble can also give a normal
    /// item, which these odds never do. The real rule is the server's (the client only shows the result).
    /// </summary>
    public const int GambleMagic = 70, GambleRare = 27;

    /// <summary>What a gamble base turns into when bought: a random base of its class at the character's level, magic, rare
    /// or unique by the gamble's odds, unidentified as a drop. Null when it has no base to become.</summary>
    public static Item? Gamble(IReadOnlyDictionary<string, Poe2Items.ItemType> types, Poe2Items.ItemType gamble, int level, Random random,
        Poe2ModTable? mods = null, Poe2UniquePool? uniques = null)
    {
        level = Math.Clamp(level, 1, 100);
        var bases = GambleBases(types, gamble, level);
        if (bases.Count == 0) return null;
        var type = bases[random.Next(bases.Count)];
        int roll = random.Next(100);
        if (roll >= GambleMagic + GambleRare && uniques is not null)
        {
            var tables = new Poe2DropTables(types, Mods: mods, Uniques: uniques with { Drops = [.. uniques.Drops.Where(u => u.BaseId == type.Id && u.OnlyFrom is null)] });
            if (Poe2Drops.RollUnique(tables, level, random) is { } unique) return unique;
        }
        var item = Poe2Items.Create(type, 1, random) with { ItemLevel = (byte)level, RequiredLevel = type.DropLevel };
        if (mods is not { Count: > 0 }) return item;
        var rarity = roll < GambleMagic ? ItemRarity.Magic : ItemRarity.Rare;
        return Poe2Currency.RollDropRarity(item, type, mods, random, 0, rarity, rarity);
    }

    /// <summary>A stock after a level up to <paramref name="level"/>: each rolled line (not the supplies) is rerolled with
    /// <see cref="RefreshPercent"/> %, gamble lines come back (the gamble refills), and lines missing from a tab are filled
    /// up again; the supplies follow the new level.</summary>
    public static IReadOnlyList<Tab> Refresh(IReadOnlyList<Tab> old, string npcType, IReadOnlyDictionary<string, Poe2Items.ItemType> types,
        int level, Random random, Poe2ModTable? mods = null)
    {
        if (RecordedStock(npcType, types, level, random, mods, old) is { } recorded) return recorded;
        var fresh = Stock(npcType, types, level, random, mods);
        var tabs = new List<Tab>();
        foreach (var tab in fresh)
        {
            var before = old.FirstOrDefault(t => t.Name == tab.Name);
            if (before is null || tab.Offers.All(o => o.Restock) || VendorOf(npcType) == Vendor.Gamble) { tabs.Add(tab); continue; }
            var kept = before.Offers.Where(o => !o.Restock && random.Next(100) >= RefreshPercent).ToList();
            var keptTypes = kept.Select(o => o.TypeId).ToHashSet();
            int room = Math.Max(0, tab.Offers.Count(o => !o.Restock) - kept.Count);
            var added = tab.Offers.Where(o => !o.Restock && !keptTypes.Contains(o.TypeId)).Take(room);
            tabs.Add(tab with { Offers = [.. tab.Offers.Where(o => o.Restock), .. kept.Concat(added).OrderBy(o => types.TryGetValue(o.TypeId, out var t) ? t.Row : 0)] });
        }
        return tabs;
    }

    /// <summary>A stock rolled at <paramref name="fromLevel"/> brought to <paramref name="toLevel"/>: one
    /// <see cref="Refresh"/> per level gained, each at that level (a stock the character has not seen for ten levels has
    /// been refreshed ten times, not once). Unchanged when the level did not go up.</summary>
    public static IReadOnlyList<Tab> RefreshTo(IReadOnlyList<Tab> stock, int fromLevel, int toLevel, string npcType,
        IReadOnlyDictionary<string, Poe2Items.ItemType> types, Random random, Poe2ModTable? mods = null)
    {
        for (int level = Math.Max(1, fromLevel) + 1; level <= Math.Min(100, toLevel); level++)
            stock = Refresh(stock, npcType, types, level, random, mods);
        return stock;
    }

    /// <summary>The disenchant (Una's SellItems): ItemDisenchantValues gives magic items Transmutation Shards, rare items
    /// Regal Shards and uniques Chance Shards, BaseValue 1 each (build 26744644); a rare with six explicit mods gives two
    /// (0.1 patch note). A normal item, a stack (currency, gems) or anything without Mods gives nothing: (null, 0).</summary>
    public static (string? ShardId, int Count) Disenchant(Item item)
    {
        if (!item.Components.Contains("Mods") || item.Components.Contains("SkillGem")) return (null, 0);
        return item.Rarity switch
        {
            ItemRarity.Magic => ("Metadata/Items/Currency/CurrencyUpgradeToMagicShard", 1),
            ItemRarity.Rare => ("Metadata/Items/Currency/CurrencyUpgradeMagicToRareShard", item.Mods.Count(m => m.Section == ModSection.Explicit) >= 6 ? 2 : 1),
            ItemRarity.Unique => ("Metadata/Items/Currency/CurrencyUpgradeRandomlyShard", 1),
            _ => (null, 0),
        };
    }

    // The client's own price (build 26744644): with the vendor window open the item tooltip (0x14178ae80) shows
    // 0x1426fb8e0's value, so the server pays that. GameConstants.datc64 rows, read by 0x14265e150 into 0x144731800 as
    // Value / Divisor in float: SellPriceMultiplier (+0xe8), Unidentified/IdentifiedMagic/RareMultiplier (+0xf0..+0xfc),
    // SupportGemGoldPrice (+0x1cc) and LineageSupportGemGoldPrice (+0x1d0).
    const float SellPriceMultiplier = 11f / 100f;
    static readonly float[] UnidentifiedMultiplier = [1f, 150f / 100f, 600f / 100f];
    static readonly float[] IdentifiedMultiplier = [1f, 100f / 100f, 200f / 100f];
    public const int SupportGemGoldPrice = 228, LineageSupportGemGoldPrice = 9091;

    // SkillGemGoldPricePerLevel (levels 1..23) and SkillGemGoldPricePerQuality (0..40): a level or quality past the
    // table takes its last row (0x1426fba30).
    static readonly int[] GemLevelPrice = [11, 161, 237, 314, 391, 477, 559, 642, 728, 927, 1032, 1186, 1310, 1505, 1886,
        2124, 2432, 2779, 3397, 13750, 28865, 45345, 63190];
    static readonly int[] GemQualityPrice = [0, 300, 601, 901, 1201, 1502, 1802, 2102, 2402, 2703, 3276, 3604, 3931, 4259,
        4586, 5324, 5678, 6497, 6880, 8299, 9828, 22932, 26426, 30139, 39312, 47775, 56784, 66339, 76440, 87087, 98280,
        110019, 122304, 135135, 148512, 162435, 176904, 191919, 207480, 223587, 240240];

    /// <summary>
    /// An item's gold value as the client computes it (0x1426fb140), before the vendor's sell share:
    /// <list type="number">
    /// <item>the base (0x1426fabf0): the type's GoldBaseTypePrices Cost; a skill gem's SkillGemGoldPricePerLevel price
    /// at its level plus SkillGemGoldPricePerQuality at its quality instead, a support gem
    /// <see cref="SupportGemGoldPrice"/>, a lineage one (SupportGems IsLineage, 1.0 0x142b93a52)
    /// <see cref="LineageSupportGemGoldPrice"/>; at least 1; a gem the server has no row for: the type's Cost;</item>
    /// <item>an item without Mods (currency, gems): the base;</item>
    /// <item>unidentified: base × UnidentifiedMagicMultiplier (1.5) or UnidentifiedRareMultiplier (6), normal × 1;</item>
    /// <item>identified: (base + per explicit mod its GoldModPrices Value + base × BasePricePercent / 100) ×
    /// IdentifiedMagicMultiplier (1) or IdentifiedRareMultiplier (2); a mod without a row adds nothing (the client logs
    /// "Tried to calculate price for mod without entry in GoldModPrices");</item>
    /// <item>then × (100 + quality) / 100.</item>
    /// </list>
    /// A unique is the base + its UniqueGoldPrices Price (by its name word, <see cref="Poe2Uniques.Unique.Gold"/>), before
    /// quality, whether identified or not (wave 109; before it the server priced uniques at the base alone). The client's
    /// sale price (0x1426fb8e0) also pays 1 per unit for ItemClasses rows 66 / 71 (HeistContract, HeistBlueprint: no PoE2
    /// item) and nothing for a few flags the server never sets. An item that carries a skill
    /// (<see cref="Item.InherentSkill"/>, the first item of the Mods component's first list) adds that skill's
    /// GoldInherentSkillPricesPerLevel price at the carried skill's own level to the base itself (0x142b93a7a ..
    /// 0x142b93b9a on build 27491293), so the rarity multiplier, the mods' percentages and the quality apply to it too.
    /// Only what is sent counts: an unidentified item is sent with the skill of its base alone (<see cref="Item.UnidentifiedSkills"/>). A caller without the gem table, and the grant
    /// of the base itself, take the price from <see cref="Poe2GrantedSkillItems.Price"/>, only while the server sends that
    /// skill. Echo's Reflection has no row there.
    /// Item level only affects which mods roll.
    /// </summary>
    public static int ItemValue(Item item, Poe2Items.ItemType type, Poe2ModTable mods, Poe2Gems.Gem? gem = null, int gemLevel = 1,
        Poe2Uniques? uniques = null, Poe2Gems? gems = null)
    {
        uint price;
        if (gem is not null && item.Components.Contains("SkillGem"))
            price = (uint)(gem.Kind == Poe2Gems.SupportKind ? gem.SupportData?.Lineage == true ? LineageSupportGemGoldPrice : SupportGemGoldPrice
                : GemLevelPrice[Math.Clamp(gem.ItemLevel(item.GemExperience), 1, GemLevelPrice.Length) - 1]
                    + GemQualityPrice[Math.Clamp((int)item.Quality, 0, GemQualityPrice.Length - 1)]);
        else
        {
            price = (uint)Math.Max(0, type.Gold ?? 0);
            // Once: by the skill the item carries, else by what its base grants while the server sends that (Poe2GrantedSkillItems).
            if (item is { Identified: true, InherentSkill: { } skill } && item.Components.Contains("Mods") &&
                gems?.FindHash(skill.TypeHash) is { } carried)
                price += (uint)Math.Max(0, carried.InherentPrice(carried.ItemLevel(skill.GemExperience)));
            else price += (uint)(Poe2GrantedSkillItems.Current?.Price(item) ?? 0);
        }
        price = Math.Max(1u, price);
        if (!item.Components.Contains("Mods")) return (int)price;
        int rarity = (int)item.Rarity;
        uint value;
        // A unique (rarity 3, identified or not): the base + UniqueGoldPrices' Price for its name word (0x1426fb1bd ..
        // 0x1426fb4b6: the Mods component's name list, looked up by 0x1406ade80; "Unique item without a name!" or "has no
        // entry in UniqueGoldPrices": the base alone).
        if (item.Rarity == ItemRarity.Unique)
            value = unchecked(price + (uint)(item.NameWords.Count > 0 && (uniques ?? Poe2Uniques.Current).ByWord(item.NameWords[0]) is { } u ? Math.Max(0, u.Gold) : 0));
        else if (!item.Identified) value = (uint)(long)(price * UnidentifiedMultiplier[rarity]);
        else
        {
            value = price;
            foreach (var mod in item.Mods)
                if (mod.Section == ModSection.Explicit && mods.ByHash(mod.Hash)?.Gold is { } gold)
                    value = unchecked(value + price * (uint)gold.BasePercent / 100 + (uint)gold.Value);
            value = (uint)(long)(value * IdentifiedMultiplier[rarity]);
        }
        uint quality = item.Components.Contains("Quality") ? item.Quality : 0u;
        return (int)unchecked((quality + 100) * value / 100);
    }

    /// <summary>What a vendor pays for an item, what the client's tooltip shows with the vendor window open
    /// (0x1426fb8e0; 1.0's 0x142b943d0 with 0x142b93bd0 and 0x142b935f0 has the same rules): <see cref="ItemValue"/> × SellPriceMultiplier (0.11), at least 1, times the stack. Nothing for a
    /// type marked not sellable (gold) or a quest item, but for the golden idols (the client gives 0 to an item with a Quest component unless its
    /// data's +0x78 is set; of the 204 only the idols have a gold value to sell for, 27273 to 54546, so 3000 to 6000 gold, and their
    /// text says "Can be exchanged with Oswald": that the byte is set for them is inferred).</summary>
    public static int SellPrice(Item item, Poe2Items.ItemType type, Poe2ModTable mods, Poe2Gems.Gem? gem = null, int gemLevel = 1,
        Poe2Gems? gems = null)
    {
        if (type.Unsellable || type.Id == Poe2Items.GoldCoin
            || type.Components.Contains("Quest") && !type.Id.StartsWith(Poe2QuestObjects.IdolItem, StringComparison.Ordinal)) return 0;
        long each = (long)(ItemValue(item, type, mods, gem, gemLevel, gems: gems) * SellPriceMultiplier);
        return (int)Math.Min(int.MaxValue, Math.Max(1L, each) * Math.Max(1, (int)item.StackSize));
    }

    /// <summary>What <paramref name="pieces"/> of a line cost, as the client reckons it before it asks (1.0 0x14051d91a, single
    /// precision): the line's gold / its stack for each, rounded up, at least 1; the line's gold for all of it.</summary>
    public static long PriceOf(Offer line, int pieces) =>
        pieces == line.Stack ? line.Gold : Math.Max(1L, (long)MathF.Ceiling(pieces * ((float)line.Gold / Math.Max(1, line.Stack))));

    /// <summary>The item a line sells, as it arrives in the inventory: its rolled item when it has one (wave 71), else a
    /// flask without charges, a base at its drop level (item level and requirement, as a monster's drop of that level).</summary>
    public static Item Create(Poe2Items.ItemType type, Offer offer) =>
        offer.Item is { } rolled ? rolled with { Price = [] }
        : type.Flask is not null ? Poe2Items.CreateFlask(type)
        : Poe2Items.IsGearBase(type) ? Poe2Items.Create(type) with { ItemLevel = (byte)Math.Max(1, type.DropLevel), RequiredLevel = type.DropLevel }
        : Poe2Items.Create(type, offer.Stack);

    /// <summary>The item a line puts in the shop tab: <see cref="Create"/> with its price in gold.</summary>
    public static Item Priced(Poe2Items.ItemType type, Offer offer, Poe2Items.ItemType gold) =>
        Create(type, offer) with { Price = [(gold.Hash, (uint)offer.Gold)] };
}
