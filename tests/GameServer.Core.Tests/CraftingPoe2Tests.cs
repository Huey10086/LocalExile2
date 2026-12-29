using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>PoE2 crafting (PORTING-POE2.md, wave 72; written without a live test): every currency of
/// <see cref="Poe2Crafting"/>, the omens, essences and runes, and the session's use of them.</summary>
[Collection(SharedState.Name)]
public partial class CraftingPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const uint Main = 1, Weapon1 = 3;
    const string Cur = "Metadata/Items/Currency/";

    static readonly Poe2Items.ItemType Wand = new("Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1", 2154, "Withered Wand",
        303032520, 1, 3, 1, 35395, ["Base", "LocalStats", "Mods", "AttributeRequirements", "Wieldable", "Quality", "Sockets"],
        ItemClass: 8, Stance: 2, Wieldable: 2, StartingClasses: [1], ClassName: "Wand", Tags: ["default", "wand", "onehand"],
        Implicits: [new("WandImplicit", 777, [new("spell_damage_+%", 5, 10)])]);
    [Theory]
    [InlineData("ruby", 0x400e3ab8u)]
    [InlineData("emerald", 0x3f84d517u)]
    [InlineData("sapphire", 0xfa642dd7u)]
    public void Each_colour_of_jewel_is_restricted_by_both_catalog_spellings(string colour, uint allowed)
    {
        var type = new Poe2Items.ItemType("TestRing", 1, "Test Ring", 97, 1, 1, 1, 1, ["Base", "Mods", "Sockets"], ClassName: "Ring");
        foreach (string stat in new[] { $"local_can_only_socket_{colour}_gems", $"local_can_socket_x_{colour}_jewels_exclude_disallowed_types" })
        {
            var unique = new Poe2Uniques.Unique("Test Ring", 123, type.Id, null, null, 1, null, "other", null, false,
                [new("TestOnly", 9876, [new(stat, 1, 1)])]);
            var book = new Poe2Uniques([unique]);
            var ring = Poe2Items.Create(type) with { Rarity = ItemRarity.Unique, NameWords = [123], Mods = [new ItemMod(ModSection.Explicit, 9876, [1])] };
            foreach (uint test in new[] { 0x400e3ab8u, 0x3f84d517u, 0xfa642dd7u, 99u })
                Assert.Equal(test == allowed, Poe2Crafting.JewelAllowed(test, ring, type, null, book));
        }
    }

    static readonly Poe2Items.ItemType Cuirass = new("Metadata/Items/Armours/BodyArmours/FourBodyStr1", 2259, "Rusted Cuirass",
        2537089471, 2, 3, 1, 45422, ["Base", "LocalStats", "Mods", "AttributeRequirements", "Quality", "Armour", "Sockets"],
        Armour: new(45, 0, 0), ClassName: "Body Armour", Tags: ["default", "armour", "body_armour", "str_armour"]);
    static readonly Poe2Items.ItemType Helmet = new("Metadata/Items/Armours/Helmets/FourHelmetStr1", 2300, "Iron Cap",
        0x55667788, 2, 2, 1, 45500, ["Base", "LocalStats", "Mods", "AttributeRequirements", "Quality", "Armour", "Sockets"],
        Armour: new(20, 0, 0), ClassName: "Helmet", Tags: ["default", "armour", "helmet"]);
    static readonly Poe2Items.ItemType Gem = new("Metadata/Items/Gems/SkillGemFireball", 900, "Fireball",
        0x01020304, 1, 1, 1, 100, ["Base", "Quality", "Sockets", "SkillGem"], Tags: ["default", "gem"]);
    static readonly Poe2Items.ItemType Rune = new("Metadata/Items/SoulCores/RuneFire", 3000, "Desert Rune",
        0x0a0b0c0d, 1, 1, 31, 200, ["Base", "Stack"], 10);

    static Poe2Items.ItemType Orb(string id, uint hash) => new(Cur + id, 1, id, hash, 1, 1, 1, 2000, ["Base", "Usable", "Stack"], 20);
    static Poe2Items.ItemType OmenType(string id, uint hash) => new(Cur + id, 1, id, hash, 1, 1, 1, 2001, ["Base", "Stack", "Toggleable", "Usable"], 10);

    static readonly Poe2Items.ItemType MirrorType = Orb("CurrencyDuplicate", 0x70000001), ChanceType = Orb("CurrencyUpgradeRandomly", 0x70000002),
        ExaltType = Orb("CurrencyAddModToRare", 0x70000003), PerfectExaltType = Orb("CurrencyAddModToRare3", 0x70000006), ScrapType = Orb("CurrencyArmourQuality", 0x70000004),
        GreaterExaltationOmen = OmenType(Poe2Crafting.OmenGreaterExaltation, 0x70000005);

    static readonly IReadOnlyDictionary<string, Poe2Items.ItemType> Types = new Dictionary<string, Poe2Items.ItemType>
    {
        [Wand.Id] = Wand, [Cuirass.Id] = Cuirass, [Helmet.Id] = Helmet, [Rune.Id] = Rune, [MirrorType.Id] = MirrorType,
        [ChanceType.Id] = ChanceType, [ExaltType.Id] = ExaltType, [PerfectExaltType.Id] = PerfectExaltType, [ScrapType.Id] = ScrapType, [GreaterExaltationOmen.Id] = GreaterExaltationOmen,
    };

    static Poe2ModTable.Mod Mod(string id, ushort hash, string kind, int level, string family, string tag, params (string Id, int Min, int Max)[] stats) =>
        new(id, hash, id, kind, level, hash % 3, [family], [.. stats.Select(s => new Poe2ModTable.ModStat(s.Id, s.Min, s.Max))], [(tag, 1), ("default", 0)]);

    // Wand mods: four prefixes, four suffixes, two of them high level; armour mods for the essences.
    static readonly Poe2ModTable.Mod Spell = Mod("SpellDamage1", 101, Poe2ModTable.Prefix, 1, "SpellDamage", "wand", ("spell_damage_+%", 25, 34));
    static readonly Poe2ModTable.Mod Mana = Mod("Mana1", 102, Poe2ModTable.Prefix, 1, "Mana", "wand", ("base_maximum_mana", 10, 20));
    static readonly Poe2ModTable.Mod Fire = Mod("FireSpell1", 103, Poe2ModTable.Prefix, 5, "FireSpell", "wand", ("fire_damage_+%", 10, 20));
    static readonly Poe2ModTable.Mod BigSpell = Mod("SpellDamage8", 104, Poe2ModTable.Prefix, 60, "SpellDamageHigh", "wand", ("spell_damage_+%", 90, 99));
    static readonly Poe2ModTable.Mod Cast = Mod("CastSpeed1", 201, Poe2ModTable.Suffix, 1, "CastSpeed", "wand", ("base_cast_speed_+%", 9, 12));
    static readonly Poe2ModTable.Mod Int = Mod("Intelligence1", 202, Poe2ModTable.Suffix, 1, "Intelligence", "wand", ("additional_intelligence", 5, 8));
    static readonly Poe2ModTable.Mod Regen = Mod("ManaRegen1", 203, Poe2ModTable.Suffix, 2, "ManaRegen", "wand", ("mana_regeneration_rate_+%", 10, 20));
    static readonly Poe2ModTable.Mod BigCast = Mod("CastSpeed6", 204, Poe2ModTable.Suffix, 55, "CastSpeedHigh", "wand", ("base_cast_speed_+%", 30, 32));
    static readonly Poe2ModTable.Mod Life = Mod("IncreasedLife3", 301, Poe2ModTable.Prefix, 11, "IncreasedLife", "body_armour", ("base_maximum_life", 30, 39));
    static readonly Poe2ModTable.Mod Armour = Mod("LocalArmour1", 302, Poe2ModTable.Prefix, 1, "LocalArmour", "body_armour", ("local_base_physical_damage_reduction_rating", 10, 20));
    static readonly Poe2ModTable.Mod StrRes = Mod("FireRes1", 303, Poe2ModTable.Suffix, 1, "FireResistance", "body_armour", ("base_fire_damage_resistance_%", 6, 10));
    static readonly Poe2ModTable.Mod Corruption = new("CorruptionIncreasedLife1", 401, "", "corrupted", 1, 9, ["CorruptionLife"],
        [new("maximum_life_+%", 4, 6)], [("default", 1)], Source: Poe2ModTable.CorruptedPool);
    static readonly Poe2ModTable Table = new([Spell, Mana, Fire, BigSpell, Cast, Int, Regen, BigCast, Life, Armour, StrRes]);
    static readonly Poe2ModTable WithCorruption = new([Spell, Mana, Fire, BigSpell, Cast, Int, Regen, BigCast, Life, Armour, StrRes, Corruption]);

    static readonly Poe2CraftingData Data = new(new Dictionary<string, int> { [Cur + "CurrencyUpgradeToMagic2"] = 44, [Cur + "CurrencyAddModToRare3"] = 50 },
        [
            new(Cur + "CurrencyLesserEssenceLife", false, false, [new(["Body Armour", "Belt"], "IncreasedLife3", [], "")]),
            new(Cur + "CurrencyPerfectEssenceLife", true, true, [new(["Body Armour"], "IncreasedLife3", [], "")]),
            new(Cur + "CurrencyCorruptedEssenceDelirium", false, true, [new(["Body Armour"], null, [], "Allocates a random Notable Passive Skill")]),
        ],
        [new(Rune.Id, "Rune", 31, true, true, [new("Armour", [], [("base_fire_damage_resistance_%", 14)]), new("Martial Weapon", [], [])])]);

    static Poe2Crafting.Context Ctx(int seed, params string[] omens) =>
        new(Table, new Random(seed)) { Data = Data, Omens = omens, TypeOf = id => Types.GetValueOrDefault(id) };

    static ItemMod Ex(Poe2ModTable.Mod mod, params int[] values) => new(ModSection.Explicit, mod.Hash, values.Length > 0 ? values : [mod.Stats[0].Min]);

    static Item WandItem(ItemRarity rarity, int level = 1, params ItemMod[] mods) =>
        Poe2Items.Create(Wand) with { Rarity = rarity, ItemLevel = (byte)level, Mods = [.. Poe2Items.Create(Wand).Mods, .. mods] };

    static List<ItemMod> Explicits(Item item) => [.. item.Mods.Where(m => m.Section == ModSection.Explicit)];

    static Item Rare4() => WandItem(ItemRarity.Rare, 10, Ex(Spell), Ex(Mana), Ex(Cast), Ex(Int));

    static Poe2Crafting.Outcome? Use(string currency, Item item, Poe2Items.ItemType type, int seed = 1, params string[] omens) =>
        Poe2Crafting.Apply(currency, item, type, Ctx(seed, omens));

    [Fact]
    public void Greater_orbs_only_roll_mods_of_their_minimum_level()
    {
        // Two tiers of the same modifier: the one below the minimum never comes. A modifier without a tier that high keeps its best.
        var high = Mod("Mana6", 105, Poe2ModTable.Prefix, 60, "Mana", "wand", ("base_maximum_mana", 80, 90)) with { Type = Mana.Type };
        var table = new Poe2ModTable([Mana, high, Cast]);
        var seen = new HashSet<ushort>();
        for (int seed = 0; seed < 40; seed++)
            seen.Add(Explicits(Poe2Crafting.Apply(Cur + "CurrencyUpgradeToMagic2", WandItem(ItemRarity.Normal, 70), Wand, Ctx(seed) with { Mods = table })!.Item).Single().Hash);
        Assert.Equal([high.Hash, Cast.Hash], seen.Order());
        Assert.Null(Use(Cur + "CurrencyUpgradeToMagic2", WandItem(ItemRarity.Normal, 40), Wand));   // item level below 44
        Assert.Equal(44, Poe2Crafting.DefaultTiered[Cur + "CurrencyUpgradeToMagic2"]);
        Assert.Equal(50, Poe2Crafting.DefaultTiered[Cur + "CurrencyRerollRare3"]);
    }

    [Fact]
    public void Regal_makes_a_magic_item_rare_keeping_its_mod_and_coronation_omens_pick_the_kind()
    {
        var magic = WandItem(ItemRarity.Magic, 10, Ex(Spell));
        var regal = Use(Poe2Crafting.RegalOrb, magic, Wand)!;
        Assert.Equal(ItemRarity.Rare, regal.Item.Rarity);
        Assert.Equal(Spell.Hash, Explicits(regal.Item)[0].Hash);
        Assert.Equal(2, Explicits(regal.Item).Count);
        for (int seed = 0; seed < 20; seed++)
        {
            var o = Use(Poe2Crafting.RegalOrb, magic, Wand, seed, Poe2Crafting.OmenSinistralCoronation)!;
            Assert.Equal(Poe2ModTable.Prefix, Table.KindOf(Explicits(o.Item)[1]));
            Assert.Equal([Poe2Crafting.OmenSinistralCoronation], o.OmensUsed);
        }
        Assert.Null(Use(Poe2Crafting.RegalOrb, WandItem(ItemRarity.Normal), Wand));
    }

    [Fact]
    public void Exalted_adds_one_mod_to_a_rare_and_greater_exaltation_two()
    {
        var item = Use(Poe2Crafting.ExaltedOrb, Rare4(), Wand)!.Item;
        Assert.Equal(5, Explicits(item).Count);
        var two = Use(Poe2Crafting.ExaltedOrb, Rare4(), Wand, 2, Poe2Crafting.OmenGreaterExaltation)!;
        Assert.Equal(6, Explicits(two.Item).Count);
        Assert.Contains(Poe2Crafting.OmenGreaterExaltation, two.OmensUsed!);
        Assert.Null(Use(Poe2Crafting.ExaltedOrb, two.Item, Wand));                         // 3 prefixes, 3 suffixes
        Assert.Null(Use(Poe2Crafting.ExaltedOrb, WandItem(ItemRarity.Magic, 1, Ex(Spell)), Wand));
        Assert.Null(Use(Cur + "CurrencyAddModToRare3", Rare4(), Wand));                        // perfect: level 50, item level 10
    }

    [Fact]
    public void Chaos_removes_one_mod_and_adds_one_never_touching_a_fractured_mod()
    {
        var fractured = Rare4() with { FracturedCount = 1 };
        for (int seed = 0; seed < 40; seed++)
        {
            var item = Use(Poe2Crafting.ChaosOrb, fractured, Wand, seed)!.Item;
            Assert.Equal(4, Explicits(item).Count);
            Assert.Equal(Spell.Hash, Explicits(item)[0].Hash);
        }
        // Dextral Erasure: only a suffix goes; Whittling: the lowest level one (Cast or Int at 1, never Regen at 2)
        var withFire = WandItem(ItemRarity.Rare, 10, Ex(Fire), Ex(Cast), Ex(Int), Ex(Regen));
        for (int seed = 0; seed < 20; seed++)
        {
            var o = Use(Poe2Crafting.ChaosOrb, withFire, Wand, seed, Poe2Crafting.OmenWhittling, Poe2Crafting.OmenDextralErasure)!;
            var kept = Explicits(o.Item).Take(3).Select(m => m.Hash).ToList();
            Assert.Contains(Fire.Hash, kept);
            Assert.Contains(Regen.Hash, kept);
            Assert.Equal(2, o.OmensUsed!.Count);
        }
        Assert.Null(Use(Poe2Crafting.ChaosOrb, WandItem(ItemRarity.Magic, 1, Ex(Spell)), Wand));
    }

    [Fact]
    public void Alchemy_makes_a_normal_or_magic_item_rare_with_four_mods()
    {
        foreach (var start in new[] { WandItem(ItemRarity.Normal, 10), WandItem(ItemRarity.Magic, 10, Ex(Spell)) })
        {
            var item = Use(Poe2Crafting.OrbOfAlchemy, start, Wand)!.Item;
            Assert.Equal((ItemRarity.Rare, 4), (item.Rarity, Explicits(item).Count));
            Assert.Single(item.Mods, m => m.Section == ModSection.Implicit);
        }
        var sinistral = Use(Poe2Crafting.OrbOfAlchemy, WandItem(ItemRarity.Normal, 10), Wand, 3, Poe2Crafting.OmenSinistralAlchemy)!.Item;
        Assert.Equal(3, Explicits(sinistral).Count(m => Table.KindOf(m) == Poe2ModTable.Prefix));
        Assert.Null(Use(Poe2Crafting.OrbOfAlchemy, Rare4(), Wand));
    }

    [Fact]
    public void Alteration_rerolls_a_magic_item_with_one_or_two_mods()
    {
        var counts = new HashSet<int>();
        for (int seed = 0; seed < 30; seed++)
        {
            var item = Use(Poe2Crafting.OrbOfAlteration, WandItem(ItemRarity.Magic, 10, Ex(Spell)), Wand, seed)!.Item;
            Assert.Equal(ItemRarity.Magic, item.Rarity);
            counts.Add(Explicits(item).Count);
        }
        Assert.Equal([1, 2], counts.Order());
    }

    [Fact]
    public void Scouring_makes_the_item_normal_unless_a_fractured_mod_stays()
    {
        var item = Use(Poe2Crafting.OrbOfScouring, Rare4(), Wand)!.Item;
        Assert.Equal((ItemRarity.Normal, 0), (item.Rarity, Explicits(item).Count));
        Assert.Single(item.Mods);                                                              // the implicit
        var kept = Use(Poe2Crafting.OrbOfScouring, Rare4() with { FracturedCount = 1 }, Wand)!.Item;
        Assert.Equal((ItemRarity.Rare, Spell.Hash), (kept.Rarity, Explicits(kept).Single().Hash));
    }

    [Fact]
    public void Annulment_removes_one_mod_or_two_with_its_omen_and_spares_fractured_mods()
    {
        Assert.Equal(3, Explicits(Use(Poe2Crafting.OrbOfAnnulment, Rare4(), Wand)!.Item).Count);
        Assert.Equal(2, Explicits(Use(Poe2Crafting.OrbOfAnnulment, Rare4(), Wand, 1, Poe2Crafting.OmenGreaterAnnulment)!.Item).Count);
        var onlyPrefix = Use(Poe2Crafting.OrbOfAnnulment, Rare4() with { FracturedCount = 1 }, Wand, 1, Poe2Crafting.OmenSinistralAnnulment)!.Item;
        Assert.Equal([Spell.Hash, Cast.Hash, Int.Hash], Explicits(onlyPrefix).Select(m => m.Hash));   // Mana, the only free prefix
        Assert.Null(Use(Poe2Crafting.OrbOfAnnulment, WandItem(ItemRarity.Magic, 1, Ex(Spell)) with { FracturedCount = 1 }, Wand));
        Assert.Null(Use(Poe2Crafting.OrbOfAnnulment, WandItem(ItemRarity.Normal), Wand));
    }

    [Fact]
    public void Divine_rerolls_the_explicit_values_and_blessed_the_implicits()
    {
        var start = WandItem(ItemRarity.Rare, 10, Ex(Spell, 25), Ex(Mana, 10), Ex(Cast, 9), Ex(Int, 5)) with { FracturedCount = 1 };
        var changed = false;
        for (int seed = 0; seed < 20; seed++)
        {
            var item = Use(Poe2Crafting.DivineOrb, start, Wand, seed)!.Item;
            Assert.Equal(25, Explicits(item)[0].Values[0]);                                   // fractured
            foreach (var m in Explicits(item)) Assert.InRange(m.Values[0], Table.ByHash(m.Hash)!.Stats[0].Min, Table.ByHash(m.Hash)!.Stats[0].Max);
            changed |= Explicits(item)[1].Values[0] != 10;
            Assert.InRange(item.Mods[0].Values[0], 5, 10);                                    // the implicit is rerolled too
        }
        Assert.True(changed);
        var blessed = Use(Poe2Crafting.DivineOrb, start, Wand, 4, Poe2Crafting.OmenBlessed)!;
        Assert.Equal(Explicits(start), Explicits(blessed.Item));
        Assert.InRange(Use(Poe2Crafting.BlessedOrb, start, Wand, 5)!.Item.Mods[0].Values[0], 5, 10);
        Assert.Null(Use(Poe2Crafting.DivineOrb, Poe2Items.Create(Cuirass), Cuirass));                // no mod at all
    }

    [Fact]
    public void Sacred_rerolls_an_armours_defence_roll()
    {
        var rolls = Enumerable.Range(0, 30).Select(s => Use(Poe2Crafting.SacredOrb, Poe2Items.Create(Cuirass), Cuirass, s)!.Item.DefenceBaseRoll).ToHashSet();
        Assert.True(rolls.Count > 5 && rolls.All(r => r <= Item.MaximumDefenceBaseRoll));
        Assert.Null(Use(Poe2Crafting.SacredOrb, WandItem(ItemRarity.Normal), Wand));
    }

    [Fact]
    public void Vaal_always_corrupts_and_picks_among_its_outcomes()
    {
        // Non-unique equipment (web:poe2wiki.net/wiki/Corrupted): no change, up to three mods rerolled into new ones, an
        // enchantment, a socket past the limit; as likely.
        var seen = new HashSet<Poe2Crafting.CorruptionOutcome>();
        var start = Poe2Items.Create(Cuirass) with { Rarity = ItemRarity.Magic, Mods = [Ex(Life, 30)] };
        for (int seed = 0; seed < 80; seed++)
        {
            var item = Poe2Crafting.Corrupt(start, Cuirass, Ctx(seed) with { Mods = WithCorruption }, out var what)!.Item;
            Assert.True(item.Corrupted);
            seen.Add(what);
            switch (what)
            {
                case Poe2Crafting.CorruptionOutcome.Socket: Assert.Single(item.Sockets); break;
                case Poe2Crafting.CorruptionOutcome.Enchant: Assert.Contains(item.Mods, m => m.Section == ModSection.Enchant); break;
                case Poe2Crafting.CorruptionOutcome.Reroll: Assert.NotEqual(Life.Hash, Explicits(item).Single().Hash); break;
                default: Assert.Equal(start.Mods, item.Mods); break;
            }
        }
        Assert.Equal([Poe2Crafting.CorruptionOutcome.None, Poe2Crafting.CorruptionOutcome.Reroll, Poe2Crafting.CorruptionOutcome.Enchant,
            Poe2Crafting.CorruptionOutcome.Socket], seen.Order());
        for (int seed = 0; seed < 30; seed++)
        {
            var o = Poe2Crafting.Corrupt(Poe2Items.Create(Cuirass), Cuirass, Ctx(seed, Poe2Crafting.OmenCorruption), out var what)!;
            Assert.NotEqual(Poe2Crafting.CorruptionOutcome.None, what);
            Assert.Equal([Poe2Crafting.OmenCorruption], o.OmensUsed);
        }
        // The socket outcome stops at the item's cells (a 2x2 helmet: four).
        var full = Poe2Items.Create(Helmet) with { Sockets = [.. Enumerable.Repeat(new ItemSocket(SocketColour.White), 4)] };
        for (int seed = 0; seed < 30; seed++) Assert.Equal(4, Poe2Crafting.Corrupt(full, Helmet, Ctx(seed))!.Item.Sockets.Count);
        var corrupted = Poe2Items.Create(Cuirass) with { Corrupted = true };
        Assert.Null(Use(Poe2Crafting.VaalOrb, corrupted, Cuirass));
        Assert.Null(Use(Poe2Crafting.OrbOfAlchemy, corrupted, Cuirass));
        Assert.Null(Use(Poe2Crafting.ArmourersScrap, corrupted, Cuirass));
    }

    [Fact]
    public void The_corruption_implicit_goes_in_the_enchant_list_on_the_wire()
    {
        var item = Poe2Items.Create(Cuirass) with { Corrupted = true, Mods = [new(ModSection.Enchant, 401, [5])] };
        string hex = Convert.ToHexString(item.Payload());
        Assert.Contains("4800" + "00" + "01" + "9101" + "00" + "05", hex);     // flags 0x48: identified, bit 6; one mod
    }

    [Fact]
    public void Chance_needs_the_unique_items_and_may_destroy_unless_its_omen_is_active()
    {
        var normal = Poe2Items.Create(Cuirass);
        Assert.Null(Use(Poe2Crafting.OrbOfChance, normal, Cuirass));
        var unique = normal with { Rarity = ItemRarity.Unique };
        Assert.Null(Poe2Crafting.Apply(Poe2Crafting.OrbOfChance, normal, Cuirass, Ctx(1) with { Unique = (_, _) => null }));   // the base has no unique
        int made = 0, lost = 0, kept = 0;
        for (int seed = 0; seed < 200; seed++)
        {
            var plain = Poe2Crafting.Apply(Poe2Crafting.OrbOfChance, normal, Cuirass, Ctx(seed) with { Unique = (_, _) => unique })!;
            if (plain.Kind == Poe2Crafting.OutcomeKind.Destroyed) lost++; else { made++; Assert.Equal(unique.Mods, plain.Item.Mods); Assert.Equal(unique with { Mods = plain.Item.Mods }, plain.Item); }
            var omen = Poe2Crafting.Apply(Poe2Crafting.OrbOfChance, normal, Cuirass, Ctx(seed, Poe2Crafting.OmenChance) with { Unique = (_, _) => unique })!;
            Assert.Equal(Poe2Crafting.OutcomeKind.Changed, omen.Kind);
            if (omen.Item == normal) kept++;
        }
        Assert.True(made > 0 && lost > 0 && kept > 0);                                 // the odds themselves have no source
    }

    [Fact]
    public void Fracturing_locks_one_mod_of_a_rare_with_four()
    {
        var item = Use(Poe2Crafting.FracturingOrb, Rare4(), Wand, 2)!.Item;
        Assert.Equal(1, item.FracturedCount);
        Assert.Equal(Explicits(Rare4()).Select(m => m.Hash).Order(), Explicits(item).Select(m => m.Hash).Order());
        Assert.Null(Use(Poe2Crafting.FracturingOrb, item, Wand));
        Assert.Null(Use(Poe2Crafting.FracturingOrb, WandItem(ItemRarity.Rare, 10, Ex(Spell), Ex(Cast), Ex(Int)), Wand));
    }

    [Fact]
    public void A_mirror_copy_is_mirrored_and_nothing_changes_it()
    {
        var o = Use(Poe2Crafting.MirrorOfKalandra, Rare4(), Wand)!;
        Assert.Equal((Poe2Crafting.OutcomeKind.Copied, true), (o.Kind, o.Item.Mirrored));
        Assert.Null(Use(Poe2Crafting.MirrorOfKalandra, o.Item, Wand));
        Assert.Null(Use(Poe2Crafting.ExaltedOrb, o.Item, Wand));
        Assert.Null(Use(Poe2Crafting.MirrorOfKalandra, Rare4() with { Rarity = ItemRarity.Unique }, Wand));
    }

    [Fact]
    public void Quality_currencies_add_by_rarity_up_to_twenty_on_their_own_items()
    {
        Assert.Equal(5, Use(Poe2Crafting.ArmourersScrap, Poe2Items.Create(Cuirass), Cuirass)!.Item.Quality);
        Assert.Equal(2, Use(Poe2Crafting.ArmourersScrap, Poe2Items.Create(Cuirass) with { ItemLevel = 60 }, Cuirass)!.Item.Quality);
        Assert.Equal(1, Use(Poe2Crafting.ArmourersScrap, Poe2Items.Create(Cuirass) with { ItemLevel = 82 }, Cuirass)!.Item.Quality);
        Assert.Equal(20, Use(Poe2Crafting.ArmourersScrap, Poe2Items.Create(Cuirass) with { Quality = 18 }, Cuirass)!.Item.Quality);
        Assert.Null(Use(Poe2Crafting.ArmourersScrap, Poe2Items.Create(Cuirass) with { Quality = 20 }, Cuirass));
        Assert.Null(Use(Poe2Crafting.ArmourersScrap, WandItem(ItemRarity.Normal), Wand));
        Assert.Null(Use(Poe2Crafting.BlacksmithsWhetstone, WandItem(ItemRarity.Normal), Wand));      // a wand is no martial weapon
        Assert.Equal(5, Use(Poe2Crafting.ArcanistsEtcher, WandItem(ItemRarity.Normal), Wand)!.Item.Quality);
        Assert.Equal(5, Use(Poe2Crafting.GemcuttersPrism, Poe2Items.Create(Gem), Gem)!.Item.Quality);
        Assert.Null(Use(Poe2Crafting.GlassblowersBauble, Poe2Items.Create(Gem), Gem));
    }

    [Fact]
    public void Artificers_orb_adds_augment_sockets_up_to_the_bases_limit()
    {
        var one = Use(Poe2Crafting.ArtificersOrb, Poe2Items.Create(Cuirass), Cuirass)!.Item;
        var two = Use(Poe2Crafting.ArtificersOrb, one, Cuirass)!.Item;
        Assert.Equal(2, two.Sockets.Count);
        Assert.Null(Use(Poe2Crafting.ArtificersOrb, two, Cuirass));
        var helmet = Use(Poe2Crafting.ArtificersOrb, Poe2Items.Create(Helmet), Helmet)!.Item;
        Assert.Null(Use(Poe2Crafting.ArtificersOrb, helmet, Helmet));
        Assert.NotNull(Use(Poe2Crafting.ArtificersOrb, WandItem(ItemRarity.Normal), Wand));
        Assert.Equal((2, 1), (Poe2Crafting.MaximumSockets(Cuirass), Poe2Crafting.MaximumSockets(Helmet)));
    }

    [Fact]
    public void Jewellers_orbs_set_a_skill_gems_support_sockets()
    {
        var gem = Poe2Items.Create(Gem) with { Sockets = [new(Poe2Items.SupportSocketColour), new(Poe2Items.SupportSocketColour)] };
        Assert.Equal(3, Use(Poe2Crafting.LesserJewellersOrb, gem, Gem)!.Item.Sockets.Count);
        var perfect = Use(Poe2Crafting.PerfectJewellersOrb, gem, Gem)!.Item;
        Assert.Equal(5, perfect.Sockets.Count);
        Assert.All(perfect.Sockets, socket => Assert.Equal(new ItemSocket(Poe2Items.SupportSocketColour), socket));   // the added ones too
        Assert.Null(Use(Poe2Crafting.LesserJewellersOrb, gem with { Sockets = [.. gem.Sockets, new(Poe2Items.SupportSocketColour)] }, Gem));
        Assert.Null(Use(Poe2Crafting.LesserJewellersOrb, WandItem(ItemRarity.Normal), Wand));
    }

    [Fact]
    public void An_essence_upgrades_a_magic_item_with_its_guaranteed_mod()
    {
        var magic = Poe2Items.Create(Cuirass) with { Rarity = ItemRarity.Magic, ItemLevel = 1, Mods = [Ex(StrRes)] };
        var item = Use(Cur + "CurrencyLesserEssenceLife", magic, Cuirass)!.Item;
        Assert.Equal(ItemRarity.Rare, item.Rarity);
        Assert.Equal([StrRes.Hash, Life.Hash], Explicits(item).Select(m => m.Hash));        // item level 1: essences ignore it
        Assert.Null(Use(Cur + "CurrencyLesserEssenceLife", Poe2Items.Create(Cuirass) with { Rarity = ItemRarity.Magic, Mods = [Ex(Life)] }, Cuirass));
        Assert.Null(Use(Cur + "CurrencyLesserEssenceLife", Poe2Items.Create(Helmet) with { Rarity = ItemRarity.Magic }, Helmet));   // no row
        Assert.Null(Use(Cur + "CurrencyLesserEssenceLife", magic with { Rarity = ItemRarity.Rare }, Cuirass));
        Assert.Null(Use(Cur + "CurrencyCorruptedEssenceDelirium", magic with { Rarity = ItemRarity.Rare }, Cuirass));    // special effect
    }

    [Fact]
    public void A_perfect_essence_swaps_a_mod_of_a_rare_for_its_own()
    {
        var rare = Poe2Items.Create(Cuirass) with { Rarity = ItemRarity.Rare, Mods = [Ex(Armour), Ex(StrRes)] };
        var item = Use(Cur + "CurrencyPerfectEssenceLife", rare, Cuirass)!.Item;
        Assert.Equal(2, Explicits(item).Count);
        Assert.Contains(Life.Hash, Explicits(item).Select(m => m.Hash));
        var keepPrefix = Use(Cur + "CurrencyPerfectEssenceLife", rare, Cuirass, 1, Poe2Crafting.OmenDextralCrystallisation)!.Item;
        Assert.Equal([Armour.Hash, Life.Hash], Explicits(keepPrefix).Select(m => m.Hash));
    }

    [Fact]
    public void A_rune_goes_into_an_empty_augment_socket_of_an_item_it_fits()
    {
        var socketed = Poe2Items.Create(Cuirass) with { Sockets = [new(Poe2Crafting.AugmentSocketColour)] };
        var item = Use(Rune.Id, socketed, Cuirass)!.Item;
        Assert.Equal(Rune.Hash, item.Sockets.Single().Gem!.TypeHash);
        Assert.Null(Use(Rune.Id, Poe2Items.Create(Cuirass), Cuirass));                         // no socket
        Assert.Null(Use(Rune.Id, WandItem(ItemRarity.Normal) with { Sockets = [new(SocketColour.White)] }, Wand));   // no row for a wand
    }

    [Fact]
    public void A_rune_replaces_the_one_in_the_only_socket_unless_that_is_bound()
    {
        Item Held(params Poe2Items.ItemType[] runes) =>
            Poe2Items.Create(Cuirass) with { Sockets = [.. runes.Select(r => new ItemSocket(Poe2Crafting.AugmentSocketColour, Poe2Items.Create(r)))] };
        Assert.Equal([Rune.Hash], Put(Rune, Held(OtherRune), Cuirass)!.Sockets.Select(s => s.Gem!.TypeHash));
        Assert.Null(Put(Rune, Held(BoundRune), Cuirass));
        Assert.Equal([BoundRune.Hash, Rune.Hash], Put(Rune, Held(BoundRune, OtherRune), Cuirass)!.Sockets.Select(s => s.Gem!.TypeHash));
        Assert.Null(Put(Rune, Held(OtherRune, OtherRune), Cuirass));                           // which one is not said
    }

    [Fact]
    public void A_weapon_rune_goes_into_martial_weapons_beside_its_caster_classes()
    {
        Item Socketed(Poe2Items.ItemType type) => Poe2Items.Create(type) with { Sockets = [new(Poe2Crafting.AugmentSocketColour)] };
        Assert.NotNull(Put(OtherRune, Socketed(Mace), Mace));
        Assert.NotNull(Put(OtherRune, Socketed(Wand), Wand));
        Assert.Null(Put(OtherRune, Socketed(Cuirass) with { Sockets = [new(Poe2Crafting.AugmentSocketColour)] }, Cuirass));
    }

    [Fact]
    public void Only_the_runes_that_may_go_into_corrupted_and_sanctified_items()
    {
        var empty = Poe2Items.Create(Cuirass) with { Sockets = [new(Poe2Crafting.AugmentSocketColour)] };
        foreach (var item in new[] { empty with { Corrupted = true }, empty with { Sanctified = true } })
        {
            Assert.NotNull(Put(Rune, item, Cuirass));
            Assert.Null(Put(BoundRune, item, Cuirass));
        }
        Assert.NotNull(Put(BoundRune, empty, Cuirass));
    }

    static readonly Poe2Items.ItemType OtherRune = new("Metadata/Items/SoulCores/WeaponRune", 1, "Weapon Rune", 0x71000001, 1, 1, 1, 1, ["Base", "Stack", "SoulCore"], 10),
        BoundRune = new("Metadata/Items/SoulCores/BoundRune", 1, "Bound Rune", 0x71000002, 1, 1, 1, 1, ["Base", "Stack", "SoulCore"], 10),
        Mace = new("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1", 1, "Mace", 0x71000003, 2, 3, 1, 1,
            ["Base", "Mods", "Weapon", "Quality", "Sockets"], ClassName: "One Hand Mace", Tags: ["default", "weapon", "mace"]);

    static Item? Put(Poe2Items.ItemType rune, Item item, Poe2Items.ItemType type)
    {
        var data = new Poe2CraftingData(new Dictionary<string, int>(), [],
            [new(Rune.Id, "Rune", 0, true, true, [new("Armour", [], [], 5)]),
             new(OtherRune.Id, "Rune", 0, true, true, [new("Martial Or Caster Weapon", ["Wand", "Staff", "Sceptre"], [], 0)]),
             new(BoundRune.Id, "Rune", 0, true, true, [new("Armour", [], [], 5)], Corrupted: false, Bound: true)]);
        var runes = new[] { Rune, OtherRune, BoundRune }.ToDictionary(r => r.Id);
        return Poe2Crafting.Apply(rune.Id, item, type, new(Table, new Random(1)) { Data = data, TypeOf = id => runes.GetValueOrDefault(id) })?.Item;
    }

    // ---- The session ------------------------------------------------------------------------------------------------

    static InstanceSessionPoe2 InWorld(IEnumerable<SavedItem> items, List<IReadOnlyList<SavedItem>>? saved = null,
        Func<Poe2Items.ItemType, Random, Item?>? unique = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), itemTypes: Types,
            weapon: Wand, items: items, onItems: saved is null ? null : saved.Add, mods: Table, random: new Random(1))
        { CraftingData = Data, UniqueRoller = unique };
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static byte[] UseOn(uint inventory, uint item, uint targetInventory, uint target) =>
        Convert.FromHexString("008F00" + inventory.ToString("X8") + item.ToString("X8") + targetInventory.ToString("X8") + target.ToString("X8"));

    static byte[] RightClick(uint item) => Convert.FromHexString("007000" + Main.ToString("X8") + item.ToString("X8"));

    static IEnumerable<string> Ids(IEnumerable<byte[]> messages) => messages.Select(m => Convert.ToHexString(m, 0, 2));

    static uint IdOf(InstanceSessionPoe2 session, Poe2Items.ItemType type) => session.MainInventory.First(e => e.Item.TypeHash == type.Hash).Id;

    [Fact]
    public void A_mirror_puts_a_mirrored_copy_in_the_main_inventory()
    {
        var session = InWorld([new SavedItem(Main, 0, 0, MirrorType.Hash, 1), new SavedItem(Main, 2, 0, Cuirass.Hash, 1)]);
        uint cuirass = IdOf(session, Cuirass);
        var reply = session.Handle(UseOn(Main, IdOf(session, MirrorType), Main, cuirass), 0);
        Assert.Equal(["00DE", "00DE"], Ids(reply));
        var cuirasses = session.MainInventory.Where(e => e.Item.TypeHash == Cuirass.Hash).ToList();
        Assert.Equal(2, cuirasses.Count);
        Assert.Equal([false, true], cuirasses.Select(e => e.Item.Mirrored).Order());
        Assert.DoesNotContain(session.MainInventory, e => e.Item.TypeHash == MirrorType.Hash);
        Assert.Contains(session.SavedItems, s => s.Craft is { Mirrored: true });
    }

    [Fact]
    public void An_orb_of_chance_may_destroy_the_item()
    {
        var session = InWorld([new SavedItem(Main, 0, 0, ChanceType.Hash, 2), new SavedItem(Main, 2, 0, Cuirass.Hash, 1),
            new SavedItem(Weapon1, 0, 0, Wand.Hash, 1)], unique: (type, _) => Poe2Items.Create(type) with { Rarity = ItemRarity.Unique });
        var reply = session.Handle(UseOn(Main, IdOf(session, ChanceType), Main, IdOf(session, Cuirass)), 0);
        Assert.Equal(["00DE", "00DE"], Ids(reply));
        Assert.DoesNotContain(session.MainInventory, e => e.Item.TypeHash == Cuirass.Hash && e.Item.Rarity == ItemRarity.Normal);
        // a worn item is not destroyed: the use is refused
        Assert.Empty(session.Handle(UseOn(Main, IdOf(session, ChanceType), Weapon1, session.Weapon1.Single().Id), 0));
    }

    [Fact]
    public void An_active_omen_bends_the_next_orb_and_is_used_up()
    {
        var session = InWorld([new SavedItem(Main, 0, 0, ExaltType.Hash, 2), new SavedItem(Main, 1, 0, GreaterExaltationOmen.Hash, 1),
            new SavedItem(Main, 2, 0, Wand.Hash, 1, ItemLevel: 10, Rarity: 2, Mods: [new(Spell.Hash, [30]), new(Cast.Hash, [10])])]);
        Assert.Equal(["00DE"], Ids(session.Handle(RightClick(IdOf(session, GreaterExaltationOmen)), 0)));
        Assert.Equal([GreaterExaltationOmen.Id], session.ActiveOmens);

        var reply = session.Handle(UseOn(Main, IdOf(session, ExaltType), Main, IdOf(session, Wand)), 0);

        Assert.Equal(["00DE", "00DE", "00DE"], Ids(reply));
        Assert.Equal(4, Explicits(session.MainInventory.First(e => e.Item.TypeHash == Wand.Hash).Item).Count);
        Assert.Empty(session.ActiveOmens);
        Assert.DoesNotContain(session.MainInventory, e => e.Item.TypeHash == GreaterExaltationOmen.Hash);
    }

    [Fact]
    public void The_bone_of_an_unrevealed_modifier_comes_through_the_save()
    {
        var veil = new SavedVeil("Metadata/Items/Currency/AbyssalBenchTicketWeapon", true);
        var wand = new SavedItem(Main, 2, 0, Wand.Hash, 1, ItemLevel: 49, Rarity: 2, Mods: [new(Spell.Hash, [30], Veil: veil), new(Cast.Hash, [10])]);
        string json = System.Text.Json.JsonSerializer.Serialize(wand);
        Assert.Equal(1, json.Split("\"Veil\"").Length - 1);   // nothing is written for the other modifiers
        var session = InWorld([System.Text.Json.JsonSerializer.Deserialize<SavedItem>(json)!]);
        var item = session.MainInventory.Single().Item;
        Assert.Equal([veil, null], Explicits(item).Select(m => m.Veil));
        var saved = session.SavedItems.Single(i => i.TypeHash == Wand.Hash);
        Assert.Equal([veil, null], saved.Mods!.Select(m => m.Veil));
        // It is the server's own: the client gets the same bytes without it. A save must still see the difference.
        var without = item with { Mods = [.. item.Mods.Select(m => m with { Veil = null })] };
        Assert.Equal(without.Payload(), item.Payload());
        var comparer = InstanceSessionPoe2.SavedItemComparer.Instance;
        Assert.False(comparer.Equals(saved, saved with { Mods = [.. saved.Mods!.Select(m => m with { Veil = null })] }));
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<SavedMod>("""{"Hash":5,"Values":[1],"Flags":1}""")!.Veil);
    }

    [Fact]
    public void A_refused_Perfect_orb_stays_and_so_does_the_active_omen()
    {
        var session = InWorld([new SavedItem(Main, 0, 0, PerfectExaltType.Hash, 2), new SavedItem(Main, 1, 0, GreaterExaltationOmen.Hash, 1),
            new SavedItem(Main, 2, 0, Wand.Hash, 1, ItemLevel: 49, Rarity: 2, Mods: [new(Spell.Hash, [30]), new(Cast.Hash, [10])])]);
        session.Handle(RightClick(IdOf(session, GreaterExaltationOmen)), 0);
        var before = session.SavedItems.ToList();

        session.Handle(UseOn(Main, IdOf(session, PerfectExaltType), Main, IdOf(session, Wand)), 0);

        Assert.Equal([GreaterExaltationOmen.Id], session.ActiveOmens);
        Assert.Equal(2, session.MainInventory.Single(e => e.Item.TypeHash == PerfectExaltType.Hash).Item.StackSize);
        Assert.Equal(2, Explicits(session.MainInventory.First(e => e.Item.TypeHash == Wand.Hash).Item).Count);
        Assert.Equal(before.Count, session.SavedItems.Count());
    }

    [Fact]
    public void Unsupported_omen_components_survive_entry_stash_and_recovery_without_an_active_effect()
    {
        var type = GreaterExaltationOmen with
        {
            Components = ["Base", "Stack", "Toggleable", "Usable", "NoWriterYet"]
        };
        var bag = new SavedItem(Main, 1, 0, type.Hash, 3);
        var stash = new SavedItem(InstanceStashPoe2.TabInventoryId(0), 2, 1, type.Hash, 5);
        var guild = new SavedItem(InstanceGuildPoe2.TabInventoryId(0), 3, 2, type.Hash, 7);

        InstanceSessionPoe2 Join(Poe2Items.ItemType known, SavedItem a, SavedItem b, SavedItem c)
        {
            var session = new InstanceSessionPoe2(new(200, 200, 58),
                itemTypes: new Dictionary<string, Poe2Items.ItemType> { [known.Id] = known },
                items: [a], stash: [b]);
            session.SetUpGuild(true, "test", null, [c], null, null);
            session.Handle(AreaGenerated, 0);
            Assert.True(session.InWorld);
            return session;
        }

        var first = Join(type, bag, stash, guild);
        Assert.Empty(first.MainInventory);
        Assert.Empty(first.StashTab(0));
        Assert.Empty(first.ActiveOmens);
        Assert.Equal(bag, Assert.Single(first.SavedItems));
        Assert.Equal(stash, Assert.Single(first.SavedStash));
        Assert.Equal(guild, Assert.Single(first.SavedGuildStash));

        // A later session with a supported test catalogue can restore each original record once.
        var next = Join(GreaterExaltationOmen, first.SavedItems.Single(),
            first.SavedStash.Single(), first.SavedGuildStash.Single());
        Assert.Equal(3, Assert.Single(next.MainInventory).Item.StackSize);
        Assert.Equal(5, Assert.Single(next.StashTab(0)).Item.StackSize);
        Assert.Equal(7, Assert.Single(next.SavedGuildStash).Stack);
        Assert.Empty(next.ActiveOmens);
    }

    [Fact]
    public void Currency_omens_use_the_1_0_path_and_toggle_component()
    {
        var current = GreaterExaltationOmen;
        Assert.True(InstanceSessionPoe2.IsOmen(current));
        Assert.False(InstanceSessionPoe2.IsOmen(current with { Components = ExaltType.Components }));
        Assert.True(InstanceSessionPoe2.IsOmen(ExaltType with { Components = current.Components }));    // the component alone makes one, wherever its row lies
        Assert.True(InstanceSessionPoe2.IsOmen(current with
        {
            Id = "Metadata/Items/Omens/" + Poe2Crafting.OmenGreaterExaltation, Components = ExaltType.Components
        }));

        var result = Use(Poe2Crafting.ExaltedOrb, Rare4(), Wand, 2, current.Id)!;
        Assert.Equal(6, Explicits(result.Item).Count);
        Assert.Equal([Poe2Crafting.OmenGreaterExaltation], result.OmensUsed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Refused_and_unrelated_crafts_preserve_an_omen_until_use_or_cancellation(bool cancel)
    {
        var session = InWorld([new(Main, 0, 0, ExaltType.Hash, 2), new(Main, 1, 0, GreaterExaltationOmen.Hash, 1),
            new(Main, 2, 0, Wand.Hash, 1, ItemLevel: 10, Rarity: 2, Mods: [new(Spell.Hash, [30]), new(Cast.Hash, [10])]),
            new(Main, 3, 0, ScrapType.Hash, 2), new(Main, 4, 0, Cuirass.Hash, 1)]);
        int Count(Poe2Items.ItemType type) => session.SavedItems.Where(i => i.TypeHash == type.Hash).Sum(i => i.Stack);
        IReadOnlyList<byte[]> Apply(Poe2Items.ItemType currency, Poe2Items.ItemType target) =>
            session.Handle(UseOn(Main, IdOf(session, currency), Main, IdOf(session, target)), 0);

        Assert.Equal(["00DE"], Ids(session.Handle(RightClick(IdOf(session, GreaterExaltationOmen)), 0)));
        Assert.Equal([GreaterExaltationOmen.Id], session.ActiveOmens);
        Assert.Empty(Apply(ExaltType, Cuirass));
        Assert.Equal(2, Count(ExaltType));
        Assert.Equal(1, Count(GreaterExaltationOmen));
        Assert.Equal([GreaterExaltationOmen.Id], session.ActiveOmens);

        Assert.Equal(["00DE", "00DE"], Ids(Apply(ScrapType, Cuirass)));
        Assert.Equal(1, Count(ScrapType));
        Assert.Equal(1, Count(GreaterExaltationOmen));
        Assert.Equal([GreaterExaltationOmen.Id], session.ActiveOmens);
        if (cancel)
        {
            Assert.Equal(["00DE"], Ids(session.Handle(RightClick(IdOf(session, GreaterExaltationOmen)), 0)));
            Assert.Empty(session.ActiveOmens);
        }

        var reply = Apply(ExaltType, Wand);
        Assert.Equal(cancel ? 2 : 3, reply.Count);
        Assert.Equal(cancel ? 3 : 4, Explicits(session.MainInventory.Single(e => e.Item.TypeHash == Wand.Hash).Item).Count);
        Assert.Equal(1, Count(ExaltType));
        Assert.Equal(cancel ? 1 : 0, Count(GreaterExaltationOmen));
        Assert.Empty(session.ActiveOmens);
    }

    [Fact]
    public void A_right_click_on_an_active_omen_turns_it_off()
    {
        var session = InWorld([new SavedItem(Main, 1, 0, GreaterExaltationOmen.Hash, 1)]);
        uint first = IdOf(session, GreaterExaltationOmen);
        session.Handle(RightClick(first), 0);
        Assert.Equal([GreaterExaltationOmen.Id], session.ActiveOmens);
        session.Handle(RightClick(IdOf(session, GreaterExaltationOmen)), 0);
        Assert.Empty(session.ActiveOmens);
        Assert.Empty(session.Handle(RightClick(first), 0));   // the id of before the first click is gone
        Assert.Empty(session.ActiveOmens);
    }

    [Fact]
    public void The_client_is_sent_the_omen_again_with_its_active_byte()
    {
        var session = InWorld([new SavedItem(Main, 1, 0, GreaterExaltationOmen.Hash, 3)]);
        foreach (bool active in new[] { true, false })
        {
            uint old = IdOf(session, GreaterExaltationOmen);
            var reply = Assert.Single(session.Handle(RightClick(old), 0));
            var omen = Assert.Single(session.MainInventory);
            Assert.NotEqual(old, omen.Id);
            Assert.Equal((1, 0, 3, active), (omen.X, omen.Y, omen.Item.StackSize, omen.Item.Active));
            Assert.Contains(Convert.ToHexString(omen.Item.Payload()), Convert.ToHexString(reply));
            // Base, then Stack (u16 LE), then Toggleable (u8), which is last: Usable has no data.
            Assert.Equal(active ? "030001" : "030000", Convert.ToHexString(omen.Item.Payload()[^3..]));
        }
    }

    [Fact]
    public void One_activation_of_a_stack_is_good_for_one_use()
    {
        var session = InWorld([new SavedItem(Main, 0, 0, ExaltType.Hash, 2), new SavedItem(Main, 1, 0, GreaterExaltationOmen.Hash, 3),
            new SavedItem(Main, 2, 0, Wand.Hash, 1, ItemLevel: 10, Rarity: 2, Mods: [new(Spell.Hash, [30]), new(Cast.Hash, [10])])]);
        session.Handle(RightClick(IdOf(session, GreaterExaltationOmen)), 0);
        Assert.Equal(["00DE", "00DE", "00DE"], Ids(session.Handle(UseOn(Main, IdOf(session, ExaltType), Main, IdOf(session, Wand)), 0)));
        var left = session.MainInventory.Single(e => e.Item.TypeHash == GreaterExaltationOmen.Hash);
        Assert.Equal((1, 0, 2, false), (left.X, left.Y, left.Item.StackSize, left.Item.Active));
        Assert.Empty(session.ActiveOmens);
    }

    [Fact]
    public void An_omen_put_anywhere_is_inactive()
    {
        var omen = Poe2Items.Create(GreaterExaltationOmen, 3) with { Active = true };
        var grid = new Poe2Inventory(Main, 12, 5);
        grid.Add(omen, 1, 1, 10);
        grid.Restore(omen, 1, 1, 5, 0);
        grid.Place(omen, 1, 1, 6, 0, 10);
        Assert.Equal(3, grid.Items.Count);
        Assert.All(grid.Items, e => Assert.False(e.Item.Active));
        // A stack that grows or shrinks where it lies keeps its state.
        grid.Replace(grid.Items[1].Id, grid.Items[1].Item with { Active = true });
        uint active = grid.Items[1].Id;
        grid.Take(active);
        Assert.True(grid.Items.Single(e => e.X == 5).Item.Active);
    }

    // The numbers are the server's provisional values. Check what the session actually sends and persists.
    [Theory]
    [InlineData(ItemRarity.Normal, 0)]
    [InlineData(ItemRarity.Magic, 0)]
    [InlineData(ItemRarity.Normal, 19)]
    [InlineData(ItemRarity.Magic, 19)]
    [InlineData(ItemRarity.Rare, 1)]
    [InlineData(ItemRarity.Unique, 1)]
    public void Armour_quality_spends_one_scrap_per_change_and_survives_a_reload(ItemRarity rarity, byte initial)
    {
        int gain = Poe2Crafting.QualityPerUse(30);       // by the item's level, whatever its rarity
        Assert.InRange(gain, 1, 5);
        const uint word = 4567;
        var previous = Poe2Uniques.Current;
        try
        {
            Poe2Uniques.Current = new([new Poe2Uniques.Unique("Test Cuirass", word, Cuirass.Id, null, null, 1,
                null, "armour", null, false, [])]);
            var saved = new List<IReadOnlyList<SavedItem>>();
            // Leave a scrap for the refused use at the cap, even with one-point increments.
            var armour = new SavedItem(Main, 2, 0, Cuirass.Hash, 1, ItemLevel: 30, Rarity: (byte)rarity,
                Mods: rarity is ItemRarity.Magic or ItemRarity.Rare ? [new(Life.Hash, [30])] : null,
                Name: rarity == ItemRarity.Unique ? [word] : null, Craft: new(Quality: initial));
            var session = InWorld([new(Main, 0, 0, ScrapType.Hash, 20), armour, new(Main, 5, 0, Wand.Hash, 1)], saved);
            void Check(int quality, int remaining)
            {
                var item = Assert.Single(session.MainInventory, e => e.Item.TypeHash == Cuirass.Hash).Item;
                Assert.Equal(rarity, item.Rarity);
                Assert.Equal(30, item.ItemLevel);
                Assert.Equal(quality, item.Quality);
                Assert.Equal(remaining, Assert.Single(session.SavedItems, s => s.TypeHash == ScrapType.Hash).Stack);
            }
            IReadOnlyList<byte[]> ApplyTo(Poe2Items.ItemType target) =>
                session.Handle(UseOn(Main, IdOf(session, ScrapType), Main, IdOf(session, target)), 0);

            Check(initial, 20);
            Assert.Empty(ApplyTo(Wand));
            Check(initial, 20);
            int left = 20;
            for (int quality = initial; quality < 20;)
            {
                Assert.Equal(["00DE", "00DE"], Ids(ApplyTo(Cuirass)));
                quality = Math.Min(20, quality + gain);
                Check(quality, --left);
                var snapshot = Assert.Single(saved);
                Assert.Equal(quality, Assert.Single(snapshot, s => s.TypeHash == Cuirass.Hash).Craft!.Quality);
                session = InWorld(snapshot, saved);
                saved.Clear();
                Check(quality, left);
            }
            Assert.Empty(ApplyTo(Cuirass));
            Assert.Empty(saved);
            Check(20, left);
        }
        finally { Poe2Uniques.Current = previous; }
    }

    [Fact]
    public void An_omen_tells_the_client_whether_it_is_active()
    {
        // Base, Stack, Toggleable (u8), Usable (nothing): the active state is the last byte.
        var omen = Poe2Items.Create(GreaterExaltationOmen);
        Assert.Equal(0, omen.Payload()[^1]);
        Assert.Equal(1, (omen with { Active = true }).Payload()[^1]);
    }

    [Fact]
    public void An_active_omen_is_off_after_a_relog_and_so_is_the_rest_of_a_used_stack()
    {
        var saved = new List<IReadOnlyList<SavedItem>>();
        var session = InWorld([new SavedItem(Main, 1, 0, GreaterExaltationOmen.Hash, 3)], saved);
        session.Handle(RightClick(IdOf(session, GreaterExaltationOmen)), 0);
        var kept = Assert.Single(session.SavedItems, s => s.TypeHash == GreaterExaltationOmen.Hash);

        var again = InWorld([kept, new SavedItem(Main, 0, 0, ExaltType.Hash, 2),
            new SavedItem(Main, 2, 0, Wand.Hash, 1, ItemLevel: 10, Rarity: 2, Mods: [new(Spell.Hash, [30]), new(Cast.Hash, [10])])]);
        Assert.Empty(again.ActiveOmens);      // which are active is not saved
        Assert.Equal(3, again.MainInventory.Single(e => e.Item.TypeHash == GreaterExaltationOmen.Hash).Item.StackSize);
        WornStats.SwitchOn(again, 0, GreaterExaltationOmen.Hash);
        Assert.Equal([GreaterExaltationOmen.Id], again.ActiveOmens);
        again.Handle(UseOn(Main, IdOf(again, ExaltType), Main, IdOf(again, Wand)), 0);
        Assert.Empty(again.ActiveOmens);
        Assert.Equal(2, again.MainInventory.Single(e => e.Item.TypeHash == GreaterExaltationOmen.Hash).Item.StackSize);
    }

    [Fact]
    public void Quality_corruption_fractures_and_sockets_come_back_after_a_relog()
    {
        var saved = new List<IReadOnlyList<SavedItem>>();
        var session = InWorld([new SavedItem(Main, 0, 0, ScrapType.Hash, 3), new SavedItem(Main, 2, 0, Cuirass.Hash, 1)], saved);
        session.Handle(UseOn(Main, IdOf(session, ScrapType), Main, IdOf(session, Cuirass)), 0);
        var craft = Assert.Single(saved[^1], s => s.TypeHash == Cuirass.Hash).Craft!;
        Assert.Equal(5, craft.Quality);

        var full = new SavedItem(Main, 2, 0, Cuirass.Hash, 1, Rarity: 2, Mods: [new(Life.Hash, [30]), new(Armour.Hash, [12]), new(StrRes.Hash, [7]), new(Life.Hash, [31])],
            Craft: new(Quality: 12, Corrupted: true, Fractured: 1, Enchants: [new(0xdead, [1])], Sockets: [Rune.Hash, 0], DefenceRoll: 9));
        var again = InWorld([full]).MainInventory.Single().Item;
        Assert.Equal((12, true, 1, 9), ((int)again.Quality, again.Corrupted, (int)again.FracturedCount, (int)again.DefenceBaseRoll));
        Assert.DoesNotContain(again.Mods, m => m.Section == ModSection.Enchant);       // a mod the table does not know is dropped
        Assert.Equal([Rune.Hash, 0u], again.Sockets.Select(s => s.Gem?.TypeHash ?? 0u));
    }

    [Fact]
    public void A_crafted_modifier_is_still_one_after_a_relog_and_older_saves_load()
    {
        var saved = new List<IReadOnlyList<SavedItem>>();
        var session = InWorld([new SavedItem(Main, 0, 0, ScrapType.Hash, 3), new SavedItem(Main, 2, 0, Cuirass.Hash, 1, Rarity: 2,
            Mods: [new(Life.Hash, [30], ItemMod.CraftedFlag), new(StrRes.Hash, [7], ItemMod.DesecratedFlag), new(Armour.Hash, [12])])], saved);
        session.Handle(UseOn(Main, IdOf(session, ScrapType), Main, IdOf(session, Cuirass)), 0);
        var record = Assert.Single(saved[^1], s => s.TypeHash == Cuirass.Hash);
        string json = System.Text.Json.JsonSerializer.Serialize(record);
        var again = InWorld([System.Text.Json.JsonSerializer.Deserialize<SavedItem>(json)!]).MainInventory.Single().Item;
        Assert.Equal([(true, false), (false, true), (false, false)], again.Mods.Select(m => (m.Crafted, m.Desecrated)));
        Assert.Equal(0, System.Text.Json.JsonSerializer.Deserialize<SavedMod>("""{"Hash":301,"Values":[30]}""")!.Flags);
    }

    [Fact]
    public void The_crafting_data_is_read_from_its_file()
    {
        string path = Path.Combine(Path.GetTempPath(), $"poe2-crafting-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {"tiered":{"Metadata/Items/Currency/CurrencyRerollRare2":35},
             "essences":[{"id":"Metadata/Items/Currency/CurrencyEssenceLife","perfect":false,"removes":false,
               "mods":[{"classes":["Body Armour"],"mod":"IncreasedLife7","outcomes":[],"text":""},{"classes":["Ring"],"mod":null,"outcomes":["A","B"],"text":"x"}]}],
             "soulCores":[{"id":"Metadata/Items/SoulCores/RuneFire","type":"Rune","level":15,"unique":true,"jewellery":true,
               "stats":[{"category":"Armour","classes":[],"stats":[["base_fire_damage_resistance_%",14]]}]}]}
            """);
        try
        {
            var data = Poe2CraftingData.Load(path);
            Assert.Equal(35, data.MinimumModLevel(Cur + "CurrencyRerollRare2"));
            var essence = data.EssenceOf(Cur + "CurrencyEssenceLife")!;
            Assert.Equal(("IncreasedLife7", (string?)null, 2), (essence.Mods[0].Mod, essence.Mods[1].Mod, essence.Mods[1].Outcomes.Count));
            Assert.Equal(("Rune", 14), (data.SoulCoreOf(Rune.Id)!.Type, data.SoulCoreOf(Rune.Id)!.Stats[0].Stats[0].Value));
            Assert.Same(Poe2CraftingData.Empty, Poe2CraftingData.Load(path + ".missing"));
        }
        finally { File.Delete(path); }
    }

    static InstanceSessionPoe2 Bench(IEnumerable<SavedItem> items, Poe2ModTable? mods = null, int seed = 1) =>
        Bench(items, mods, new Random(seed));

    static InstanceSessionPoe2 Bench(IEnumerable<SavedItem> items, Poe2ModTable? mods, Random random)
    {
        string[] orbs = [Poe2Crafting.ChaosOrb, Poe2Crafting.OrbOfAnnulment, Poe2Crafting.OrbOfScouring, Poe2Crafting.DivineOrb, Poe2Crafting.BlessedOrb,
            Poe2Crafting.SacredOrb, Poe2Crafting.VaalOrb, Poe2Crafting.ArtificersOrb, Poe2Crafting.RegalOrb];
        string[] omens = [Poe2Crafting.OmenGreaterAnnulment, Poe2Crafting.OmenBlessed, Poe2Crafting.OmenCorruption];
        var types = Types.Values.Concat(orbs.Select(o => new Poe2Items.ItemType(o, 1, o, OrbHash(o), 1, 1, 1, 2000, ["Base", "Usable", "Stack"], 20)))
            .Concat(omens.Select(o => new Poe2Items.ItemType(o, 1, o, OrbHash(o), 1, 1, 1, 2001, ["Base", "Stack", "Toggleable", "Usable"], 10)))
            .GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), itemTypes: types,
            weapon: Wand, items: items, mods: mods ?? Table, random: random) { CraftingData = Data };
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static uint OrbHash(string id) => 0x71000000u + (uint)(id.Aggregate(7, (h, c) => h * 31 + c) & 0xffffff);

    static uint Id(InstanceSessionPoe2 s, uint hash) => s.MainInventory.First(e => e.Item.TypeHash == hash).Id;

    static bool Craft(InstanceSessionPoe2 s, string orb, Poe2Items.ItemType target) =>
        s.Handle(UseOn(Main, Id(s, OrbHash(orb)), Main, Id(s, target.Hash)), 0).Count > 0;

    static int Left(InstanceSessionPoe2 s, string orb) => s.MainInventory.Where(e => e.Item.TypeHash == OrbHash(orb)).Sum(e => (int)e.Item.StackSize);

    static Item ItemOf(InstanceSessionPoe2 s, Poe2Items.ItemType type) => s.MainInventory.Single(e => e.Item.TypeHash == type.Hash).Item;

    static string Json(object o) => System.Text.Json.JsonSerializer.Serialize(o);

    static SavedItem RareWand(int fractured, params ItemMod[] mods) => new(Main, 4, 0, Wand.Hash, 1, ItemLevel: 10, Rarity: 2, RequiredLevel: 1,
        Mods: [.. mods.Select(m => new SavedMod(m.Hash, m.Values))], Craft: new SavedCraft(Fractured: (byte)fractured));

    [Fact]
    public void Chaos_without_a_legal_replacement_changes_and_costs_nothing()
    {
        SavedItem[] items = [new(Main, 0, 0, OrbHash(Poe2Crafting.ChaosOrb), 2), RareWand(1, Ex(BigSpell), Ex(BigCast))];
        var none = Bench(items, new([BigSpell, BigCast]));               // both are above the wand's level: neither can come back
        string before = Json(none.SavedItems);
        Assert.False(Craft(none, Poe2Crafting.ChaosOrb, Wand));
        Assert.Equal(before, Json(none.SavedItems));

        var one = Bench(items, new([BigSpell, BigCast, Mana]));
        Assert.True(Craft(one, Poe2Crafting.ChaosOrb, Wand));
        Assert.Equal([BigSpell.Hash, Mana.Hash], Explicits(ItemOf(one, Wand)).Select(m => m.Hash));
        Assert.Equal((1, 1), (Left(one, Poe2Crafting.ChaosOrb), (int)ItemOf(one, Wand).FracturedCount));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Greater_annulment_takes_what_is_removable_and_is_used_up(int removable)
    {
        string orb = Poe2Crafting.OrbOfAnnulment, omen = Poe2Crafting.OmenGreaterAnnulment;
        ItemMod[] mods = [Ex(Spell), Ex(Cast), .. removable == 2 ? new[] { Ex(Int) } : []];
        var session = Bench([new(Main, 0, 0, OrbHash(orb), 2), new(Main, 1, 0, OrbHash(omen), 1), RareWand(1, mods)]);
        Assert.NotEmpty(session.Handle(RightClick(Id(session, OrbHash(omen))), 0));
        Assert.True(Craft(session, orb, Wand));
        Assert.Equal([Spell.Hash], Explicits(ItemOf(session, Wand)).Select(m => m.Hash));
        Assert.Equal((1, 0), (Left(session, orb), Left(session, omen)));
        Assert.False(Craft(session, orb, Wand));                         // only the fractured one is left
        Assert.Equal(1, Left(session, orb));
    }

    [Fact]
    public void A_regal_with_a_kind_and_a_type_omen_needs_a_modifier_of_both()
    {
        Poe2ModTable.Mod T(string id, ushort hash, string kind, string tag) => Mod(id, hash, kind, 1, id, "wand", (id, 1, 2)) with { ModTags = [tag] };
        Poe2ModTable.Mod own = T("Own", 501, Poe2ModTable.Prefix, "caster"), kindOnly = T("KindOnly", 502, Poe2ModTable.Prefix, "life"),
            tagOnly = T("TagOnly", 503, Poe2ModTable.Suffix, "caster"), both = T("Both", 504, Poe2ModTable.Prefix, "caster");
        var magic = WandItem(ItemRarity.Magic, 10, Ex(own));
        string[] omens = [Poe2Crafting.OmenSinistralCoronation, Poe2Crafting.OmenHomogenisingCoronation];
        Poe2Crafting.Outcome? Regal(int seed, params Poe2ModTable.Mod[] mods) =>
            Poe2Crafting.Apply(Poe2Crafting.RegalOrb, magic, Wand, Ctx(seed, omens) with { Mods = new Poe2ModTable(mods) });
        for (int seed = 0; seed < 30; seed++)
        {
            var o = Regal(seed, own, kindOnly, tagOnly, both)!;
            Assert.Equal([own.Hash, both.Hash], Explicits(o.Item).Select(m => m.Hash));
            Assert.Equal(omens.Order(), o.OmensUsed!.Order());
            Assert.Null(Regal(seed, own, kindOnly, tagOnly));            // refused, no filter is given up
        }
    }

    [Fact]
    public void The_second_exalted_modifier_sees_the_tags_the_first_one_blocks()
    {
        Poe2ModTable.Mod P(string id, ushort hash, params (string, int)[] w) => new(id, hash, id, Poe2ModTable.Prefix, 1, hash, [id], [new(id, 1, 2)], w);
        Poe2ModTable.Mod fire = P("FireP", 601, ("no_fire", 0), ("wand", 1), ("default", 0)) with { AddsTags = ["no_cold"] },
            cold = P("ColdP", 602, ("no_cold", 0), ("wand", 1), ("default", 0)) with { AddsTags = ["no_fire"] }, plain = P("PlainP", 603, ("wand", 1), ("default", 0));
        var table = new Poe2ModTable([fire, cold, plain, Cast]);
        var rare = WandItem(ItemRarity.Rare, 10, Ex(Cast));
        var seen = new HashSet<string>();
        for (int seed = 0; seed < 80; seed++)
        {
            var two = Explicits(Poe2Crafting.Apply(Poe2Crafting.ExaltedOrb, rare, Wand, Ctx(seed, Poe2Crafting.OmenGreaterExaltation) with { Mods = table })!.Item).Skip(1).ToList();
            Assert.Equal(2, two.Count);
            Assert.Contains(table.Candidates(Poe2ModTable.TagsOf(Wand), 10, null, [Ex(Cast)]), p => p.Mod.Hash == two[0].Hash);
            Assert.Contains(table.Candidates(Poe2ModTable.TagsOf(Wand), 10, null, [Ex(Cast), two[0]]), p => p.Mod.Hash == two[1].Hash);
            seen.Add(string.Join('+', two.Select(m => table.ByHash(m.Hash)!.Id)));
        }
        Assert.Equal(["ColdP+PlainP", "FireP+PlainP", "PlainP+ColdP", "PlainP+FireP"], seen.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Scouring_keeps_a_fractured_suffix_that_a_later_orb_never_replaces()
    {
        var session = Bench([new(Main, 0, 0, OrbHash(Poe2Crafting.OrbOfScouring), 1), new(Main, 1, 0, OrbHash(Poe2Crafting.ChaosOrb), 20),
            new(Main, 2, 0, ExaltType.Hash, 1), RareWand(1, Ex(Cast, 11), Ex(Spell), Ex(Mana))]);
        Assert.True(Craft(session, Poe2Crafting.OrbOfScouring, Wand));
        for (int visit = 0; visit < 2; visit++)
        {
            Assert.Equal((Cast.Hash, 11), (Assert.Single(Explicits(ItemOf(session, Wand))).Hash, Explicits(ItemOf(session, Wand))[0].Values[0]));
            Assert.Equal(1, ItemOf(session, Wand).FracturedCount);
            session = Bench(session.SavedItems);
        }
        Assert.False(Craft(session, Poe2Crafting.ChaosOrb, Wand));       // nothing to remove
        Assert.NotEmpty(session.Handle(UseOn(Main, Id(session, ExaltType.Hash), Main, Id(session, Wand.Hash)), 0));
        for (int i = 0; i < 20; i++)
        {
            Assert.True(Craft(session, Poe2Crafting.ChaosOrb, Wand));
            var mods = Explicits(ItemOf(session, Wand));
            Assert.Equal(2, mods.Count);
            Assert.Equal((Cast.Hash, 11), (mods[0].Hash, mods[0].Values[0]));
        }
    }

    sealed class Drawn(params int[] draws) : SteadyRandom
    {
        public readonly List<(int Min, int Max)> Asked = [];
        public override int Next(int min, int max) { Asked.Add((min, max)); return draws[Asked.Count - 1]; }
    }

    [Fact]
    public void Divine_passes_over_a_fractured_modifier_between_two_others()
    {
        Poe2ModTable.Mod one = Mod("One", 701, Poe2ModTable.Prefix, 1, "One", "wand", ("a", 1, 9)),
            locked = Mod("Locked", 702, Poe2ModTable.Prefix, 1, "Locked", "wand", ("b", 20, 29), ("c", 30, 39)),
            three = Mod("Three", 703, Poe2ModTable.Suffix, 1, "Three", "wand", ("d", 40, 49), ("e", 50, 59), ("f", 60, 69));
        var item = Poe2Items.Create(Wand) with
        {
            Rarity = ItemRarity.Rare, ItemLevel = 10, FracturedCount = 1,
            Mods = [Ex(locked, 25, 35), Ex(one, 5), Ex(three, 45, 55, 65)],
        };
        // The save holds the fractured modifier first among the explicits; an enchantment and an implicit may stand around it.
        item = item with { Mods = [new ItemMod(ModSection.Implicit, 777, [6]), .. item.Mods] };
        var random = new Drawn(7, 1, 42, 53, 64);
        var made = Poe2Crafting.Apply(Poe2Crafting.DivineOrb, item, Wand, Ctx(0) with { Mods = new([one, locked, three]), Random = random })!.Item;
        Assert.Equal([(5, 11), (1, 10), (40, 50), (50, 60), (60, 70)], random.Asked);
        Assert.Equal(["7", "25,35", "1", "42,53,64"], made.Mods.Select(m => string.Join(',', m.Values)));
        Assert.Equal(1, made.FracturedCount);
    }

    [Fact]
    public void The_blessed_omen_turns_a_divine_orb_to_the_implicits_or_the_use_is_refused()
    {
        string divine = Poe2Crafting.DivineOrb, omen = Poe2Crafting.OmenBlessed;
        SavedItem[] With(SavedItem target) => [new(Main, 0, 0, OrbHash(divine), 2), new(Main, 1, 0, OrbHash(omen), 1), new(Main, 2, 0, OrbHash(Poe2Crafting.BlessedOrb), 1), target];
        var wand = RareWand(0, Ex(Spell, 25)) with { Implicits = [new SavedMod(777, [5])] };
        bool moved = false;
        for (int seed = 0; seed < 10; seed++)
        {
            var session = Bench(With(wand), null, seed);
            session.Handle(RightClick(Id(session, OrbHash(omen))), 0);
            Assert.True(Craft(session, divine, Wand));
            Assert.Equal(25, Explicits(ItemOf(session, Wand)).Single().Values[0]);
            moved |= ItemOf(session, Wand).Mods[0].Values[0] != 5;
            Assert.Equal((1, 0), (Left(session, divine), Left(session, omen)));
            var blessed = Bench(With(wand), null, seed);
            Assert.True(Craft(blessed, Poe2Crafting.BlessedOrb, Wand));
            Assert.Equal(25, Explicits(ItemOf(blessed, Wand)).Single().Values[0]);
        }
        Assert.True(moved);
        var bare = Bench(With(new(Main, 4, 0, Cuirass.Hash, 1, ItemLevel: 20, Rarity: 2, RequiredLevel: 1, Mods: [new SavedMod(Life.Hash, [30])])));
        bare.Handle(RightClick(Id(bare, OrbHash(omen))), 0);
        Assert.False(Craft(bare, divine, Cuirass));
        Assert.Equal((2, 1, 30), (Left(bare, divine), Left(bare, omen), Explicits(ItemOf(bare, Cuirass)).Single().Values[0]));
    }

    [Fact]
    public void The_corruption_omen_leaves_out_only_the_unchanged_outcome()
    {
        var start = Poe2Items.Create(Cuirass) with { Rarity = ItemRarity.Magic, ItemLevel = 20, Mods = [Ex(Life, 30)] };
        IEnumerable<Poe2Crafting.CorruptionOutcome> Seen(params string[] omens) => Enumerable.Range(0, 200).Select(seed =>
        {
            var o = Poe2Crafting.Corrupt(start, Cuirass, Ctx(seed, omens) with { Mods = WithCorruption }, out var what)!;
            Assert.Equal(omens, o.OmensUsed ?? []);
            Assert.True(o.Item.Corrupted);
            return what;
        }).Distinct().Order();
        Assert.Equal(Enum.GetValues<Poe2Crafting.CorruptionOutcome>().Where(o => o <= Poe2Crafting.CorruptionOutcome.Socket).Order(), Seen());
        Assert.Equal(Seen().Where(o => o != Poe2Crafting.CorruptionOutcome.None), Seen(Poe2Crafting.OmenCorruption));

        string vaal = Poe2Crafting.VaalOrb, omen = Poe2Crafting.OmenCorruption;
        var session = Bench([new(Main, 0, 0, OrbHash(vaal), 2), new(Main, 1, 0, OrbHash(omen), 1), new(Main, 4, 0, Cuirass.Hash, 1)]);
        session.Handle(RightClick(Id(session, OrbHash(omen))), 0);
        Assert.True(Craft(session, vaal, Cuirass));
        Assert.Equal((1, 0), (Left(session, vaal), Left(session, omen)));
    }

    [Fact]
    public void A_corruption_enchantment_stays_beside_the_implicit_and_the_affix_after_a_reload()
    {
        var wands = new Poe2ModTable([Spell, Cast, Corruption]);
        for (int seed = 0; seed < 100; seed++)
        {
            var session = Bench([new(Main, 0, 0, OrbHash(Poe2Crafting.VaalOrb), 1), RareWand(0, Ex(Spell, 30)) with { Implicits = [new SavedMod(777, [8])] }], wands, seed);
            Assert.True(Craft(session, Poe2Crafting.VaalOrb, Wand));
            if (!ItemOf(session, Wand).Mods.Any(m => m.Section == ModSection.Enchant)) continue;
            string Rows() => string.Join(' ', ItemOf(session, Wand).Mods.OrderBy(m => m.Section).ThenBy(m => m.Hash).Select(m => $"{m.Section}:{m.Hash}:{string.Join(',', m.Values)}"));
            string made = Rows();
            Assert.Contains("Implicit:777:8", made);
            Assert.Contains("Explicit:101:30", made);
            Assert.Matches("Enchant:401:[456]", made);
            session = Bench(session.SavedItems, wands);
            Assert.Equal(made, Rows());
            return;
        }
        Assert.Fail("no enchantment in 100 corruptions");
    }

    [Fact]
    public void A_refused_mirror_copies_once_there_is_a_rectangle_for_the_copy()
    {
        var items = from y in Enumerable.Range(0, 5) from x in Enumerable.Range(0, 12) where !(x is 2 or 3 && y < 3) && (x, y) is not (11, 0) and not (0, 4)
                    select new SavedItem(Main, (byte)x, (byte)y, Rune.Hash, 10);
        var session = Bench([.. items, new(Main, 2, 0, Cuirass.Hash, 1), new(Main, 11, 0, MirrorType.Hash, 1)]);   // one free cell
        bool Copy() => session.Handle(UseOn(Main, Id(session, MirrorType.Hash), Main, session.MainInventory.First(e => e.Item.TypeHash == Cuirass.Hash).Id), 0).Any(m => m[0] == 0 && m[1] == 0xde);
        string before = Json(session.SavedItems);
        Assert.False(Copy());
        Assert.Equal(before, Json(session.SavedItems));
        session = Bench(session.SavedItems.Where(i => !(i.X is 6 or 7 && i.Y < 3)));
        Assert.True(Copy());
        Assert.Equal([false, true], session.MainInventory.Where(e => e.Item.TypeHash == Cuirass.Hash).Select(e => e.Item.Mirrored).Order());
        Assert.DoesNotContain(session.MainInventory, e => e.Item.TypeHash == MirrorType.Hash);
    }

    [Fact]
    public void The_last_augment_socket_keeps_the_filled_one()
    {
        var session = Bench([new(Main, 0, 0, OrbHash(Poe2Crafting.ArtificersOrb), 3), new(Main, 4, 0, Cuirass.Hash, 1, Craft: new SavedCraft(Sockets: [Rune.Hash]))]);
        Assert.True(Craft(session, Poe2Crafting.ArtificersOrb, Cuirass));
        Assert.False(Craft(session, Poe2Crafting.ArtificersOrb, Cuirass));
        for (int visit = 0; visit < 2; visit++)
        {
            Assert.Equal([Rune.Hash, null], ItemOf(session, Cuirass).Sockets.Select(s => s.Gem?.TypeHash));
            Assert.Equal(2, Left(session, Poe2Crafting.ArtificersOrb));
            session = Bench(session.SavedItems);
        }
    }

    [Fact]
    public void A_sacred_orb_changes_the_stored_roll_alone()
    {
        var hybrid = Cuirass with { Id = Poe2Crafting.SacredOrb + "Coat", Armour = new(100, 60, 0) };
        var both = Mod("LocalBoth", 710, Poe2ModTable.Prefix, 1, "LocalBoth", "body_armour", ("local_armour_and_evasion_+%", 50, 50));
        var table = new Poe2ModTable([both]);
        var start = Poe2Items.Create(hybrid) with { Rarity = ItemRarity.Magic, ItemLevel = 20, Quality = 20, Mods = [Ex(both, 50)], Sockets = [new(SocketColour.White, Poe2Items.Create(Rune))] };
        foreach (int roll in new[] { 0, Item.MaximumDefenceBaseRoll })
        {
            var made = Poe2Crafting.Apply(Poe2Crafting.SacredOrb, start, hybrid, Ctx(0) with { Mods = table, Random = new Drawn1(roll) })!.Item;
            Assert.Equal(roll, made.DefenceBaseRoll);
            Assert.Equal((180, 108, 0), Poe2ItemProperties.Defences(made, hybrid, table));   // (base) x 1.2 x 1.5, whatever the roll
            Assert.Equal((start.Quality, start.Mods, start.Sockets), (made.Quality, made.Mods, made.Sockets));
        }
        var session = Bench([new(Main, 0, 0, OrbHash(Poe2Crafting.SacredOrb), 1), new(2, 0, 0, Cuirass.Hash, 1, Craft: new SavedCraft(Quality: 15, Sockets: [Rune.Hash]))], null, new Drawn1(29));
        uint worn = session.Worn.Values.SelectMany(w => w).Single(e => e.Item.TypeHash == Cuirass.Hash).Id;
        Assert.NotEmpty(session.Handle(UseOn(Main, Id(session, OrbHash(Poe2Crafting.SacredOrb)), 2, worn), 0));
        for (int visit = 0; visit < 2; visit++)
        {
            var item = session.Worn.Values.SelectMany(w => w).Single(e => e.Item.TypeHash == Cuirass.Hash).Item;
            Assert.Equal((29, 15, Rune.Hash), ((int)item.DefenceBaseRoll, (int)item.Quality, item.Sockets.Single().Gem!.TypeHash));
            session = Bench(session.SavedItems);
        }
    }

    sealed class Drawn1(int value) : SteadyRandom { public override int Next(int max) => Math.Min(value, max - 1); }

    [Fact]
    public void Jewellers_orbs_only_ever_raise_a_gem_and_keep_its_supports()
    {
        var support = Poe2Items.Create(Rune);
        var gem = Poe2Items.Create(Gem) with { Sockets = [new(Poe2Items.SupportSocketColour), new(Poe2Items.SupportSocketColour, support)] };
        (string Orb, int Sockets)[] orbs = [(Poe2Crafting.LesserJewellersOrb, 3), (Poe2Crafting.GreaterJewellersOrb, 4), (Poe2Crafting.PerfectJewellersOrb, 5)];
        for (int from = 2; from <= 5; from++)
            foreach (var (orb, to) in orbs)
            {
                var start = gem with { Sockets = [.. gem.Sockets, .. Enumerable.Repeat(new ItemSocket(Poe2Items.SupportSocketColour), from - 2)] };
                var made = Use(orb, start, Gem);
                Assert.Equal((from, orb, from < to ? to : 0), (from, orb, made?.Item.Sockets.Count ?? 0));
                if (made is not null) Assert.Equal([null, support], made.Item.Sockets.Take(2).Select(s => s.Gem));
            }
    }
}
