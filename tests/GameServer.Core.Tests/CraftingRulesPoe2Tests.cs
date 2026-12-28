using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The crafting rules of Agents/docs/poe2-items-crafting.md (2026-12-05, <c>Game_POE2_CRAFTING_RULES</c>): the
/// Orb of Alchemy's 2 + 2, Divine on implicits and uniques, sanctification, the Vaal Orb per item kind, the Orb of
/// Chance's classes and the Omen of the Ancients, essence outcomes, desecration and the reveal, fluxes, distilled
/// emotions, and the refusals.</summary>
[Collection(SharedState.Name)]
public class CraftingRulesPoe2Tests : SharedState
{
    const string Cur = "Metadata/Items/Currency/";

    static readonly Poe2Items.ItemType Ring = new("Metadata/Items/Rings/FourRing1", 100, "Iron Ring", 0x11110001, 1, 1, 1, 1,
        ["Base", "Mods"], ClassName: "Ring", Tags: ["default", "ring"]);
    static readonly Poe2Items.ItemType Bow = new("Metadata/Items/Weapons/TwoHandWeapons/Bows/FourBow1", 101, "Crude Bow", 0x11110002, 2, 3, 1, 2,
        ["Base", "Mods", "Weapon", "Quality", "Sockets"], ClassName: "Bow", Tags: ["default", "weapon", "bow", "twohand"]);
    static readonly Poe2Items.ItemType Ruby = new("Metadata/Items/Jewels/FourJewelStr", 102, "Ruby", 0x11110003, 1, 1, 1, 3,
        ["Base", "Mods"], ClassName: "Jewel", Tags: ["default", "jewel", "strjewel"]);
    static readonly Poe2Items.ItemType Flask = new("Metadata/Items/Flasks/FourFlaskLife1", 103, "Lesser Life Flask", 0x11110004, 1, 2, 1, 4,
        ["Base", "Mods", "Flask", "Quality", "Charges"], ClassName: "LifeFlask", Tags: ["default", "flask", "life_flask"]);
    static readonly Poe2Items.ItemType Gem = new("Metadata/Items/Gems/SkillGemFireball", 104, "Fireball", 0x11110005, 1, 1, 1, 5,
        ["Base", "Quality", "Sockets", "SkillGem"], Tags: ["default", "gem"]);

    static Poe2ModTable.Mod Mod(string id, ushort hash, string kind, int level, string family, string tag, int weight = 1000,
        string source = Poe2ModTable.Regular, int domain = Poe2ModTable.ItemDomain, string[]? modTags = null, int type = -1,
        params (string Id, int Min, int Max)[] stats) =>
        new(id, hash, id, kind, level, type >= 0 ? type : hash, [family], [.. stats.Select(s => new Poe2ModTable.ModStat(s.Id, s.Min, s.Max))],
            [(tag, weight), ("default", 0)], Source: source, Domain: domain, ModTags: modTags);

    const string P = Poe2ModTable.Prefix, S = Poe2ModTable.Suffix;
    static readonly Poe2ModTable.Mod Life = Mod("IncreasedLife1", 1, P, 1, "Life", "ring", stats: ("base_maximum_life", 10, 20));
    static readonly Poe2ModTable.Mod Mana = Mod("IncreasedMana1", 2, P, 1, "Mana", "ring", stats: ("base_maximum_mana", 10, 20));
    static readonly Poe2ModTable.Mod Phys = Mod("AddedPhysical1", 3, P, 1, "Phys", "ring", stats: ("added_phys", 1, 3));
    static readonly Poe2ModTable.Mod Fire = Mod("FireResist1", 11, S, 1, "FireResistance", "ring", stats: ("base_fire_damage_resistance_%", 6, 10));
    static readonly Poe2ModTable.Mod Cold = Mod("ColdResist1", 12, S, 1, "ColdResistance", "ring", stats: ("base_cold_damage_resistance_%", 6, 10));
    static readonly Poe2ModTable.Mod Light = Mod("LightningResist1", 13, S, 1, "LightningResistance", "ring", stats: ("base_lightning_damage_resistance_%", 6, 10));
    static readonly Poe2ModTable.Mod Chaos = Mod("ChaosResist1", 14, S, 1, "ChaosResistance", "ring", stats: ("base_chaos_damage_resistance_%", 4, 7));
    static readonly Poe2ModTable.Mod FireHigh = Mod("FireResist5", 15, S, 50, "FireResistance", "ring", type: 11, stats: ("base_fire_damage_resistance_%", 30, 35));
    static readonly Poe2ModTable.Mod ColdHigh = Mod("ColdResist5", 16, S, 50, "ColdResistance", "ring", type: 12, stats: ("base_cold_damage_resistance_%", 30, 35));
    static readonly Poe2ModTable.Mod Str = Mod("Strength1", 21, S, 1, "Strength", "ring", stats: ("additional_strength", 5, 8));
    static readonly Poe2ModTable.Mod Dex = Mod("Dexterity1", 22, S, 1, "Dexterity", "ring", stats: ("additional_dexterity", 5, 8));
    static readonly Poe2ModTable.Mod Rarity = Mod("ItemRarity1", 23, S, 1, "Rarity", "ring", stats: ("item_rarity", 5, 8));
    // Desecrated (Domain 28) and the veiled placeholders (Domain 27, five stats).
    static readonly Poe2ModTable.Mod Ulaman = Mod("AbyssModRingUlamanSuffix", 31, S, 65, "UlamanRing", "ring", 1, Poe2ModTable.Desecrated,
        Poe2ModTable.DesecratedDomain, ["unveiled_mod", "ulaman_mod"], stats: ("ulaman_stat", 1, 2));
    static readonly Poe2ModTable.Mod Kurgal = Mod("AbyssModRingKurgalSuffix", 32, S, 65, "KurgalRing", "ring", 1, Poe2ModTable.Desecrated,
        Poe2ModTable.DesecratedDomain, ["unveiled_mod", "kurgal_mod"], stats: ("kurgal_stat", 1, 2));
    // Essence and distilled emotion rows: the Mark of the Abyssal Lord, the Breach's and the Contempts' extra affixes.
    static readonly Poe2ModTable.Mod AbyssMark = Mod(Poe2Crafting.AbyssMarkSuffix, 33, S, 1, "EssenceAbyss", "none", source: "essence", stats: ("essence_abyss_guaranteed_pick", 1, 1));
    static readonly Poe2ModTable.Mod Breach = Mod("EssenceBreach", 34, P, 72, "LocalMaximumQuality", "none", source: "essence", stats: ("local_maximum_quality_+", 20, 20));
    static readonly Poe2ModTable.Mod MoreSuffixes = Mod("CraftedJewelAdditionalSuffixAllowed", 35, P, 1, "MaxPrefixMaxSuffix", "none", source: "liquid",
        domain: Poe2ModTable.JewelDomain, stats: [(Poe2Currency.PrefixesAllowed, 0, 0), (Poe2Currency.SuffixesAllowed, 1, 1)]);
    static readonly Poe2ModTable.Mod VeiledP = Veiled("VeiledPrefix", 65000, P), VeiledS = Veiled("VeiledSuffix", 63099, S);
    // Jewel mods and a distilled emotion's.
    static readonly Poe2ModTable.Mod JewelArmour = Mod("JewelArmour", 41, P, 1, "Armour", "strjewel", domain: Poe2ModTable.JewelDomain, stats: ("armour_+%", 10, 20));
    static readonly Poe2ModTable.Mod JewelLife = Mod("JewelLife", 42, P, 1, "JLife", "strjewel", domain: Poe2ModTable.JewelDomain, stats: ("life_+%", 2, 3));
    static readonly Poe2ModTable.Mod JewelAtk = Mod("JewelAttack", 43, S, 1, "JAtk", "strjewel", domain: Poe2ModTable.JewelDomain, stats: ("atk_+%", 2, 3));
    static readonly Poe2ModTable.Mod JewelCrit = Mod("JewelCrit", 44, S, 1, "JCrit", "strjewel", domain: Poe2ModTable.JewelDomain, stats: ("crit_+%", 2, 3));
    static readonly Poe2ModTable.Mod JewelSpeed = Mod("JewelSpeed", 46, S, 1, "JSpeed", "strjewel", domain: Poe2ModTable.JewelDomain, stats: ("speed_+%", 2, 3));
    static readonly Poe2ModTable.Mod JewelFire = Mod("JewelFireDamage", 45, P, 1, "JFire", "strjewel", 0, domain: Poe2ModTable.JewelDomain, stats: ("fire_+%", 5, 15));
    static readonly Poe2ModTable.Mod Corruption = new("CorruptionLife1", 51, "", Poe2ModTable.Corrupted, 1, 51, ["CorruptionLife"],
        [new("maximum_life_+%", 4, 6)], [("default", 1)], Source: Poe2ModTable.CorruptedPool);
    static readonly Poe2ModTable.Mod PercentStr = Mod("EssencePercentStrength1", 61, S, 72, "PercentStr", "ring", 0, Poe2ModTable.Essence, stats: ("str_+%", 7, 10));
    static readonly Poe2ModTable.Mod PercentDex = Mod("EssencePercentDexterity1", 62, S, 72, "PercentDex", "ring", 0, Poe2ModTable.Essence, stats: ("dex_+%", 7, 10));

    static Poe2ModTable.Mod Veiled(string id, ushort hash, string kind) => new(id, hash, id, kind, 1, 6605, [id],
        [new("unveiled_mod_level_range_percent_override_from_essence", 0, 0), new("veiled_mod_type", 0, 0), new("veiled_mod_seed", 0, 32767),
            new("veiled_mod_X_remaining_rerolls", 0, 0), new("have_veiled_mod_choices_ever_been_revealed", 0, 0)], [], Source: "veiled", Domain: 27);

    static readonly Poe2ModTable Table = new([Life, Mana, Phys, Fire, Cold, Light, Chaos, FireHigh, ColdHigh, Str, Dex, Rarity, Ulaman, Kurgal,
        VeiledP, VeiledS, JewelArmour, JewelLife, JewelAtk, JewelCrit, JewelSpeed, JewelFire, Corruption, PercentStr, PercentDex, AbyssMark, Breach, MoreSuffixes]);

    static readonly Poe2CraftingData Data = new(new Dictionary<string, int>(),
        [
            new(Cur + "CurrencyPerfectEssenceAttribute", true, true, [new(["Ring"], null, ["EssencePercentStrength1", "EssencePercentDexterity1"], "", [50, 50])]),
            new(Cur + "CurrencyCorruptedEssenceAbyss", false, true, [new(["Ring"], null, [Poe2Crafting.AbyssMarkSuffix], "", [50])]),
            new(Cur + "CurrencyCorruptedEssenceBreach", false, true, [new(["Ring"], "EssenceBreach", [], "")], Fractures: true),
            new(Cur + "CurrencyLesserEssenceAttribute", false, false, [new(["Ring"], null, ["Strength1", "Dexterity1"], "")]),
        ], [])
    {
        Chanceable = new HashSet<string> { "Ring", "Bow", "LifeFlask" },
        AbyssBones = new Dictionary<string, Poe2CraftingData.AbyssBone>
        {
            [Cur + "AbyssalBenchTicketJewelleryLow"] = new(Cur + "AbyssalBenchTicketJewelleryLow", ["Ring", "Amulet", "Belt"], 64, 0),
            [Cur + "AbyssalBenchTicketJewellery"] = new(Cur + "AbyssalBenchTicketJewellery", ["Ring", "Amulet", "Belt"], 0, 0, LichOmens: true, 1, 0.08),
            [Cur + "AbyssalBenchTicketJewelleryHigh"] = new(Cur + "AbyssalBenchTicketJewelleryHigh", ["Ring", "Amulet", "Belt"], 0, 40, LichOmens: true, 1, 0.08),
        },
        LiquidEmotions = new Dictionary<string, Poe2CraftingData.LiquidEmotion>
        {
            [Cur + "DistilledEmotion2"] = new(Cur + "DistilledEmotion2", false, new Dictionary<string, (string?, string?)> { ["Ruby"] = ("JewelFireDamage", null) }),
            [Contempt] = new(Contempt, false, new Dictionary<string, (string?, string?)> { ["Ruby"] = ("CraftedJewelAdditionalSuffixAllowed", null) }, Fractures: true),
        },
    };

    static Poe2Crafting.Context Ctx(int seed, params string[] omens) => new(Table, new Random(seed)) { Data = Data, Omens = omens };

    static ItemMod Ex(Poe2ModTable.Mod mod, params int[] values) => new(ModSection.Explicit, mod.Hash, values.Length > 0 ? values : [.. mod.Stats.Select(s => s.Min)]);

    static Item Make(Poe2Items.ItemType type, ItemRarity rarity, int level, params ItemMod[] mods) =>
        Poe2Items.Create(type) with { Rarity = rarity, ItemLevel = (byte)level, Mods = mods };

    static List<ItemMod> Explicits(Item item) => [.. item.Mods.Where(m => m.Section == ModSection.Explicit)];

    static Poe2Crafting.Outcome? Use(string currency, Item item, Poe2Items.ItemType type, int seed = 1, params string[] omens) =>
        Poe2Crafting.Apply(currency, item, type, Ctx(seed, omens));

    static Item Rare(int level = 70, params ItemMod[] mods) => Make(Ring, ItemRarity.Rare, level, mods.Length > 0 ? mods : [Ex(Life), Ex(Mana), Ex(Fire), Ex(Cold)]);

    [Fact]
    public void Alchemy_gives_two_prefixes_and_two_suffixes_and_its_omens_the_maximum_of_one_kind()
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var item = Use(Poe2Crafting.OrbOfAlchemy, Make(Ring, ItemRarity.Normal, 10), Ring, seed)!.Item;
            Assert.Equal((2, 2), (Explicits(item).Count(m => Table.KindOf(m) == P), Explicits(item).Count(m => Table.KindOf(m) == S)));
            var sinistral = Use(Poe2Crafting.OrbOfAlchemy, Make(Ring, ItemRarity.Normal, 10), Ring, seed, Poe2Crafting.OmenSinistralAlchemy)!.Item;
            Assert.Equal((3, 1), (Explicits(sinistral).Count(m => Table.KindOf(m) == P), Explicits(sinistral).Count(m => Table.KindOf(m) == S)));
            var dextral = Use(Poe2Crafting.OrbOfAlchemy, Make(Ring, ItemRarity.Normal, 10), Ring, seed, Poe2Crafting.OmenDextralAlchemy)!.Item;
            Assert.Equal((1, 3), (Explicits(dextral).Count(m => Table.KindOf(m) == P), Explicits(dextral).Count(m => Table.KindOf(m) == S)));
        }
    }

    [Fact]
    public void A_rare_drop_has_four_five_or_six_mods_by_eight_three_one() =>
        Assert.Equal([(4, 8), (5, 3), (6, 1)], Poe2Currency.RareModCounts);

    [Fact]
    public void Gemcutters_prism_adds_five_quality_whatever_the_rarity()
    {
        var gem = Poe2Items.Create(Gem) with { Quality = 3 };
        Assert.Equal(8, Use(Poe2Crafting.GemcuttersPrism, gem, Gem)!.Item.Quality);
        Assert.Equal(20, Use(Poe2Crafting.GemcuttersPrism, gem with { Quality = 18 }, Gem)!.Item.Quality);
    }

    [Fact]
    public void Mirror_refuses_corrupted_items_and_nothing_crafts_a_sanctified_one()
    {
        Assert.Null(Use(Poe2Crafting.MirrorOfKalandra, Rare() with { Corrupted = true }, Ring));
        Assert.NotNull(Use(Poe2Crafting.MirrorOfKalandra, Rare(), Ring));
        var sanctified = Rare() with { Sanctified = true };
        foreach (var orb in new[] { Poe2Crafting.ExaltedOrb, Poe2Crafting.ChaosOrb, Poe2Crafting.DivineOrb, Poe2Crafting.OrbOfAnnulment, Poe2Crafting.VaalOrb })
            Assert.Null(Use(orb, sanctified, Ring));
    }

    [Fact]
    public void Sanctification_multiplies_each_mod_by_078_to_122_rounding_up_and_locks_the_item()
    {
        for (int seed = 0; seed < 30; seed++)
        {
            var o = Use(Poe2Crafting.DivineOrb, Rare(70, Ex(Life, 100), Ex(Fire, 10)), Ring, seed, Poe2Crafting.OmenSanctification)!;
            Assert.True(o.Item.Sanctified);
            Assert.Equal([Poe2Crafting.OmenSanctification], o.OmensUsed);
            Assert.InRange(Explicits(o.Item)[0].Values[0], 78, 122);
            Assert.InRange(Explicits(o.Item)[1].Values[0], 8, 13);
        }
        Assert.Equal(9, Poe2Crafting.Magnitude(8, 101, roundUp: true));                 // 8.08 → 9
        Assert.Equal(8, Poe2Crafting.Magnitude(8, 101, roundUp: false));                // trunc(8.08 + 0.5)
        Assert.Null(Use(Poe2Crafting.DivineOrb, Make(Ring, ItemRarity.Magic, 10, Ex(Life)), Ring, 1, Poe2Crafting.OmenSanctification));
    }

    [Fact]
    public void Divine_rerolls_a_uniques_mods_in_the_unique_tables_ranges()
    {
        var uniques = new Poe2Uniques([new("Test Ring", 77, Ring.Id, null, null, 1, null, null, null, false,
            [new("UniqueLife", 900, [new("base_maximum_life", 40, 60)])])]);
        var unique = Make(Ring, ItemRarity.Unique, 10, new ItemMod(ModSection.Explicit, 900, [40]));
        var values = Enumerable.Range(0, 30).Select(s => Poe2Crafting.Apply(Poe2Crafting.DivineOrb, unique, Ring, Ctx(s) with { Uniques = uniques })!
            .Item.Mods.Single().Values[0]).ToHashSet();
        Assert.True(values.Count > 3 && values.All(v => v is >= 40 and <= 60));
    }

    [Fact]
    public void Chance_takes_the_chanceable_classes_and_the_ancients_omen_any_unique_of_the_class()
    {
        var unique = Make(Ring, ItemRarity.Unique, 1);
        var ctx = Ctx(1) with { Unique = (_, _) => unique, UniqueOfClass = (_, _, _) => unique };
        Assert.Null(Poe2Crafting.Apply(Poe2Crafting.OrbOfChance, Make(Ring, ItemRarity.Normal, 1), Ring, ctx with { Unique = (_, _) => null }));   // no unique of the base
        var ancient = Poe2Crafting.Apply(Poe2Crafting.OrbOfChance, Make(Ring, ItemRarity.Normal, 1), Ring, ctx with { Omens = [Poe2Crafting.OmenAncients] })!;
        Assert.Same(unique, ancient.Item);
        Assert.Equal([Poe2Crafting.OmenAncients], ancient.OmensUsed);
        // A life flask is chanceable (Chanceableitemclasses), a jewel is not; a fractured item never.
        Assert.NotNull(Poe2Crafting.Apply(Poe2Crafting.OrbOfChance, Make(Flask, ItemRarity.Normal, 1), Flask, ctx));
        Assert.Null(Poe2Crafting.Apply(Poe2Crafting.OrbOfChance, Make(Ruby, ItemRarity.Normal, 1), Ruby, ctx));
        Assert.Null(Poe2Crafting.Apply(Poe2Crafting.OrbOfChance, Make(Ring, ItemRarity.Normal, 1) with { FracturedCount = 1 }, Ring, ctx));
    }

    // The plain orb keeps the base's sockets and quality, the Omen of the Ancients loses them (web, Poe2Crafting.KeptByChance).
    [Fact]
    public void Chance_keeps_quality_sockets_and_implicit_rolls_and_the_ancients_omen_does_not()
    {
        ItemMod Implicit(int value) => new(ModSection.Implicit, 700, [value]);
        var rune = new Item(0x77, ["Base"], 0);
        var bow = Make(Bow, ItemRarity.Normal, 60) with { Quality = 17, Mods = [Implicit(7)], Sockets = [new(Poe2Crafting.AugmentSocketColour, rune), new(Poe2Crafting.AugmentSocketColour)] };
        var unique = Make(Bow, ItemRarity.Unique, 60) with { Mods = [Implicit(3), new(ModSection.Explicit, 701, [1])] };
        var ctx = Ctx(1) with { UniqueOfClass = (_, _, _) => unique };
        Item Chanced(Item made) => Enumerable.Range(0, 40).Select(seed => Poe2Crafting.Chance(bow, Bow, ctx with { Random = new Random(seed), Unique = (_, _) => made })!)
            .First(o => o.Kind == Poe2Crafting.OutcomeKind.Changed).Item;
        var kept = Chanced(unique);
        Assert.Equal((ItemRarity.Unique, (byte)17), (kept.Rarity, kept.Quality));
        Assert.Equal(bow.Sockets, kept.Sockets);
        Assert.Equal([(700, 7), (701, 1)], kept.Mods.Select(m => ((int)m.Hash, m.Values[0])));
        Assert.Equal([702, 701], Chanced(unique with { Mods = [new(ModSection.Implicit, 702, [3]), unique.Mods[1]] }).Mods.Select(m => (int)m.Hash));   // its own implicit
        var ancient = Poe2Crafting.Chance(bow, Bow, ctx with { Omens = [Poe2Crafting.OmenAncients] })!.Item;
        Assert.Equal(((byte)0, 0), (ancient.Quality, ancient.Sockets.Count));
    }

    [Fact]
    public void An_essence_takes_only_an_outcome_that_fits()
    {
        for (int seed = 0; seed < 40; seed++)
        {
            Assert.Equal(Dex.Hash, Explicits(Use(Cur + "CurrencyLesserEssenceAttribute", Make(Ring, ItemRarity.Magic, 10, Ex(Str)), Ring, seed)!.Item)[^1].Hash);
            // Rare, a perfect one: the fractured modifier stays, so only the other outcome has a place.
            var ring = Rare(80, Ex(PercentStr), Ex(Life)) with { FracturedCount = 1 };
            Assert.Equal(PercentDex.Hash, Explicits(Use(Cur + "CurrencyPerfectEssenceAttribute", ring, Ring, seed)!.Item)[^1].Hash);
        }
        Assert.Null(Use(Cur + "CurrencyLesserEssenceAttribute", Make(Ring, ItemRarity.Magic, 10, Ex(Str), Ex(Dex)), Ring));
    }

    [Fact]
    public void A_perfect_essence_of_the_infinite_picks_its_outcome_by_its_weights()
    {
        var seen = new HashSet<ushort>();
        for (int seed = 0; seed < 40; seed++)
            seen.Add(Explicits(Use(Cur + "CurrencyPerfectEssenceAttribute", Rare(), Ring, seed)!.Item)[^1].Hash);
        Assert.Equal([PercentStr.Hash, PercentDex.Hash], seen.Order());
        var lesser = new HashSet<ushort>();
        for (int seed = 0; seed < 40; seed++)
            lesser.Add(Explicits(Use(Cur + "CurrencyLesserEssenceAttribute", Make(Ring, ItemRarity.Magic, 10, Ex(Life)), Ring, seed)!.Item)[^1].Hash);
        Assert.Equal([Str.Hash, Dex.Hash], lesser.Order());                              // both roll on a ring
    }

    [Fact]
    public void A_bone_adds_one_unrevealed_mod_to_a_rare_of_its_classes()
    {
        string gnawed = Cur + "AbyssalBenchTicketJewelleryLow", preserved = Cur + "AbyssalBenchTicketJewellery", ancient = Cur + "AbyssalBenchTicketJewelleryHigh";
        var item = Use(preserved, Rare(70, Ex(Life), Ex(Fire)), Ring)!.Item;
        var veiled = Explicits(item).Single(m => Poe2Crafting.IsDesecrated(Table, m));
        Assert.Contains(veiled.Hash, new[] { VeiledP.Hash, VeiledS.Hash });
        Assert.Equal(5, veiled.Values.Count);
        Assert.Null(Use(preserved, item, Ring));                                         // one desecrated mod
        Assert.Null(Use(gnawed, Rare(70, Ex(Life)), Ring));                              // ilvl 70 > 64
        Assert.NotNull(Use(gnawed, Rare(64, Ex(Life)), Ring));
        Assert.Null(Use(preserved, Make(Ring, ItemRarity.Magic, 70, Ex(Life)), Ring));   // rare only
        Assert.Null(Use(preserved, Make(Bow, ItemRarity.Rare, 70, Ex(Life)), Bow));      // not its class
        Assert.Equal(40, Use(ancient, Rare(70, Ex(Life)), Ring)!.Item.DesecratedMinimumLevel);
        // Necromancy picks the kind; the Sovereign marks Ulaman (veiled_mod_type 1) on the jewellery bones.
        for (int seed = 0; seed < 10; seed++)
        {
            var o = Use(preserved, Rare(70, Ex(Life)), Ring, seed, Poe2Crafting.OmenDextralNecromancy, Poe2Crafting.OmenSovereign)!;
            var v = Explicits(o.Item).Single(m => Poe2Crafting.IsDesecrated(Table, m));
            Assert.Equal((VeiledS.Hash, 1), (v.Hash, v.Values[Poe2Crafting.VeiledTypeStat]));
            Assert.Equal([Poe2Crafting.OmenDextralNecromancy, Poe2Crafting.OmenSovereign], o.OmensUsed);
        }
        var gnawedLich = Use(gnawed, Rare(10, Ex(Life)), Ring, 1, Poe2Crafting.OmenSovereign)!;
        Assert.Null(gnawedLich.OmensUsed);                                               // not a lich bone
    }

    [Fact]
    public void A_bone_on_a_full_item_also_removes_a_random_mod()
    {
        string bone = Cur + "AbyssalBenchTicketJewellery";
        var full = Rare(70, Ex(Life), Ex(Mana), Ex(Phys), Ex(Fire), Ex(Cold), Ex(Light)) with { FracturedCount = 1 };
        var gone = new HashSet<ushort>();
        for (int seed = 0; seed < 40; seed++)
        {
            var mods = Explicits(Use(bone, full, Ring, seed)!.Item);
            Assert.Equal((6, 3, 1), (mods.Count, mods.Count(m => Table.KindOf(m) == P), mods.Count(m => Poe2Crafting.IsDesecrated(Table, m))));
            Assert.Equal(Life.Hash, mods[0].Hash);                                       // the fractured mod stays
            gone.Add(Explicits(full).Single(m => mods.All(n => n.Hash != m.Hash)).Hash);
            var prefix = Use(bone, full, Ring, seed, Poe2Crafting.OmenSinistralNecromancy)!;
            Assert.Contains(Explicits(prefix.Item), m => m.Hash == VeiledP.Hash);
            Assert.Equal([Poe2Crafting.OmenSinistralNecromancy], prefix.OmensUsed);
        }
        Assert.Equal(5, gone.Count);
    }

    [Fact]
    public void A_bone_replaces_the_mark_of_the_abyssal_lord()
    {
        for (int seed = 0; seed < 10; seed++)
        {
            var o = Use(Cur + "AbyssalBenchTicketJewellery", Rare(70, Ex(Life), Ex(AbyssMark), Ex(Fire)), Ring, seed, Poe2Crafting.OmenSinistralNecromancy)!;
            Assert.Equal([Life.Hash, Fire.Hash, VeiledS.Hash], Explicits(o.Item).Select(m => m.Hash));   // a suffix for a suffix
            Assert.Null(o.OmensUsed);
        }
    }

    [Fact]
    public void Putrefaction_replaces_every_mod_with_unrevealed_ones_and_corrupts()
    {
        var o = Use(Cur + "AbyssalBenchTicketJewellery", Rare(70) with { FracturedCount = 1 }, Ring, 1, Poe2Crafting.OmenPutrefaction)!;
        Assert.True(o.Item.Corrupted);
        var mods = Explicits(o.Item);
        Assert.Equal(Life.Hash, mods[0].Hash);                                           // the fractured mod stays
        Assert.Equal((2, 3), (mods.Count(m => m.Hash == VeiledP.Hash), mods.Count(m => m.Hash == VeiledS.Hash)));
    }

    [Fact]
    public void A_reveal_offers_three_mods_of_the_kind_with_an_exclusive_one_and_the_lichs_when_marked()
    {
        var item = Rare(70, Ex(Life), Ex(Fire), new ItemMod(ModSection.Explicit, VeiledS.Hash, [0, 0, 1234, 0, 0]));
        var options = Poe2Crafting.Reveal(item, Ring, Table, 2);
        Assert.Equal(3, options.Count);
        Assert.All(options, o => Assert.Equal(S, Table.KindOf(o)));
        Assert.DoesNotContain(options, o => o.Hash == Fire.Hash);                       // its family is on the item
        Assert.Contains(options, o => Table.ByHash(o.Hash)!.Source == Poe2ModTable.Desecrated);
        Assert.Equal(options.Select(o => (o.Hash, o.Values[0])), Poe2Crafting.Reveal(item, Ring, Table, 2).Select(o => (o.Hash, o.Values[0])));   // seeded
        var kurgalOnly = Poe2Crafting.Reveal(item with { Mods = [Ex(Life), Ex(Fire), new(ModSection.Explicit, VeiledS.Hash, [0, 3, 99, 0, 0])] }, Ring, Table, 2);
        Assert.Contains(kurgalOnly, o => o.Hash == Kurgal.Hash);
        Assert.DoesNotContain(kurgalOnly, o => o.Hash == Ulaman.Hash);
        // Below item level 65 no exclusive is offered; the Ancient bone's level 40 culls the level 1 resistances but keeps
        // a type's best tier.
        Assert.DoesNotContain(Poe2Crafting.Reveal(item with { ItemLevel = 60 }, Ring, Table, 2), o => Table.ByHash(o.Hash)!.Source == Poe2ModTable.Desecrated);
        var culled = Poe2Crafting.Reveal(item with { DesecratedMinimumLevel = 40 }, Ring, Table, 2);
        Assert.DoesNotContain(culled, o => o.Hash == Cold.Hash);
        var revealed = Poe2Crafting.Revealed(item with { DesecratedMinimumLevel = 40 }, Ring, Table, 2, options[0])!;
        Assert.Equal((options[0].Hash, true), (Explicits(revealed)[2].Hash, Explicits(revealed)[2].Desecrated));
        // Also a regular one stays desecrated: no second bone, and the Fracturing Orb passes over it.
        var regular = Poe2Crafting.Revealed(item, Ring, Table, 2, Ex(Cold))!;
        Assert.Null(Use(Cur + "AbyssalBenchTicketJewellery", regular, Ring));
        Assert.Equal(0, revealed.DesecratedMinimumLevel);
    }

    [Fact]
    public void Omen_of_light_annuls_only_desecrated_mods_and_a_fracture_skips_them()
    {
        var three = Rare(70, Ex(Life), Ex(Mana), Ex(Fire), new ItemMod(ModSection.Explicit, VeiledS.Hash, [0, 0, 5, 0, 0]));
        Assert.Null(Use(Poe2Crafting.FracturingOrb, three, Ring));                       // three fracturable ones
        var item = three with { Mods = [.. three.Mods, Ex(Cold)] };
        for (int seed = 0; seed < 10; seed++)
        {
            var o = Use(Poe2Crafting.OrbOfAnnulment, item, Ring, seed, Poe2Crafting.OmenLight)!;
            Assert.DoesNotContain(Explicits(o.Item), m => m.Hash == VeiledS.Hash);
            Assert.Equal(4, Explicits(o.Item).Count);
            var fractured = Use(Poe2Crafting.FracturingOrb, item, Ring, seed)!.Item;
            Assert.NotEqual(VeiledS.Hash, Explicits(fractured)[0].Hash);
        }
        Assert.Null(Use(Poe2Crafting.OrbOfAnnulment, Rare(), Ring, 1, Poe2Crafting.OmenLight));   // nothing desecrated
    }

    [Fact]
    public void A_flux_turns_one_random_other_resistance_into_its_element_at_the_same_tier()
    {
        var item = Rare(70, Ex(Life), Ex(ColdHigh, 33), Ex(Light), Ex(Chaos));
        var turned = new HashSet<int>();
        for (int seed = 0; seed < 20; seed++)
        {
            var blazing = Explicits(Poe2Crafting.Apply(Poe2Crafting.BlazingFlux, item, Ring, Ctx(seed) with { FluxTurnsAll = false })!.Item);
            int at = blazing.FindIndex(m => m.Hash == FireHigh.Hash || m.Hash == Fire.Hash);
            turned.Add(at);
            Assert.Equal(at == 1 ? [Life.Hash, FireHigh.Hash, Light.Hash, Chaos.Hash] : [Life.Hash, ColdHigh.Hash, Fire.Hash, Chaos.Hash], blazing.Select(m => m.Hash));
            if (at == 1) Assert.InRange(blazing[1].Values[0], 30, 35);
        }
        Assert.Equal([1, 2], turned.Order());                                            // either; chaos stays
        var chilling = Explicits(Use(Poe2Crafting.ChillingFlux, Rare(70, Ex(Fire), Ex(Chaos)), Ring)!.Item);
        Assert.Equal([Cold.Hash, Chaos.Hash], chilling.Select(m => m.Hash));          // chaos is never a source
        Assert.Null(Use(Poe2Crafting.BlazingFlux, Rare(70, Ex(Life), Ex(Fire)), Ring));
        Assert.Null(Use(Poe2Crafting.ChillingFlux, Rare(70, Ex(Fire)) with { FracturedCount = 1 }, Ring));
    }

    [Fact]
    public void A_flux_of_0_5_5_turns_every_other_resistance_and_the_client_profile_picks_the_rule()
    {
        Assert.Equal(!GameServer.Core.Protocol.Poe2Build.Is100, Ctx(1).FluxTurnsAll);
        var item = Rare(70, Ex(Life), Ex(ColdHigh, 33), Ex(Light), Ex(Chaos));
        for (int seed = 0; seed < 20; seed++)
        {
            var blazing = Explicits(Poe2Crafting.Apply(Poe2Crafting.BlazingFlux, item, Ring, Ctx(seed) with { FluxTurnsAll = true })!.Item);
            Assert.Equal([Life.Hash, FireHigh.Hash, Fire.Hash, Chaos.Hash], blazing.Select(m => m.Hash));   // chaos stays
            Assert.InRange(blazing[1].Values[0], 30, 35);
        }
    }

    [Fact]
    public void A_distilled_emotion_swaps_a_rare_jewels_mod_for_its_own()
    {
        var jewel = Make(Ruby, ItemRarity.Rare, 30, Ex(JewelArmour), Ex(JewelLife), Ex(JewelAtk), Ex(JewelCrit));
        var item = Use(Cur + "DistilledEmotion2", jewel, Ruby)!.Item;
        Assert.Contains(Explicits(item), m => m.Hash == JewelFire.Hash);
        Assert.Equal(4, Explicits(item).Count);
        Assert.Null(Use(Cur + "DistilledEmotion2", jewel with { Rarity = ItemRarity.Magic }, Ruby));
        Assert.Equal("Ruby", Poe2Crafting.JewelKind(Ruby));
    }

    [Fact]
    public void An_item_holds_one_crafted_modifier()
    {
        var jewel = Use(Cur + "DistilledEmotion2", Make(Ruby, ItemRarity.Rare, 30, Ex(JewelArmour), Ex(JewelLife), Ex(JewelAtk), Ex(JewelCrit)), Ruby)!.Item;
        Assert.True(Explicits(jewel).Single(m => m.Hash == JewelFire.Hash).Crafted);
        Assert.Null(Use(Contempt, jewel, Ruby));
        var ring = Use(Cur + "CurrencyPerfectEssenceAttribute", Rare(), Ring)!.Item;
        Assert.Single(Explicits(ring), m => m.Crafted);
        foreach (string essence in new[] { "CurrencyPerfectEssenceAttribute", "CurrencyCorruptedEssenceBreach", "CurrencyCorruptedEssenceAbyss" })
            Assert.Null(Use(Cur + essence, ring, Ring));
        // The byte after the hash tells the client.
        var one = ring with { Mods = [new ItemMod(ModSection.Explicit, 0x1234, [5]) { Flags = ItemMod.CraftedFlag }] };
        Assert.Contains("3412" + "02" + "05", Convert.ToHexString(one.Payload()));
    }

    [Fact]
    public void An_augment_may_allow_a_second_crafted_modifier()
    {
        var astrid = new Poe2Items.ItemType("Astrid", 1, "Astrid", 0x7a, 1, 1, 1, 1, ["Base", "SoulCore"]);
        var ring = Use(Cur + "CurrencyPerfectEssenceAttribute", Rare(), Ring)!.Item with { Sockets = [new(SocketColour.White, Poe2Items.Create(astrid))] };
        var data = new Poe2CraftingData(new Dictionary<string, int>(), [Data.EssenceOf(Cur + "CurrencyCorruptedEssenceBreach")!],
            [new("Astrid", "Rune", 0, true, true, [new("All", [], [(Poe2Crafting.MoreCrafted, 1)])])]);
        var twice = Poe2Crafting.Apply(Cur + "CurrencyCorruptedEssenceBreach", ring, Ring, new(Table, new Random(1)) { Data = data, TypeOf = _ => astrid, Omens = [Poe2Crafting.OmenSinistralCrystallisation] })!.Item;
        Assert.Equal(2, Explicits(twice).Count(m => m.Crafted));
    }

    [Fact]
    public void The_breach_essence_and_the_contempt_emotion_give_a_fractured_modifier()
    {
        for (int seed = 0; seed < 10; seed++)
        {
            var ring = Use(Cur + "CurrencyCorruptedEssenceBreach", Rare(), Ring, seed)!.Item;
            Assert.Equal((1, Breach.Hash, 4), (ring.FracturedCount, Explicits(ring)[0].Hash, Explicits(ring).Count));
            var jewel = Use(Contempt, Make(Ruby, ItemRarity.Rare, 30, Ex(JewelArmour), Ex(JewelAtk), Ex(JewelCrit)), Ruby, seed)!.Item;
            Assert.Equal((1, MoreSuffixes.Hash), (jewel.FracturedCount, Explicits(jewel)[0].Hash));
        }
        Assert.Null(Use(Contempt, Make(Ruby, ItemRarity.Rare, 30, Ex(JewelArmour), Ex(JewelAtk), Ex(JewelCrit)) with { FracturedCount = 1 }, Ruby));
    }

    [Fact]
    public void An_explicit_modifier_may_allow_one_more_suffix()
    {
        var jewel = Make(Ruby, ItemRarity.Rare, 30, Ex(MoreSuffixes), Ex(JewelArmour), Ex(JewelAtk), Ex(JewelCrit));
        var full = Use(Poe2Crafting.ExaltedOrb, jewel, Ruby)!.Item;
        Assert.Equal((2, 3), (Explicits(full).Count(m => Table.KindOf(m) == P), Explicits(full).Count(m => Table.KindOf(m) == S)));
        Assert.Null(Use(Poe2Crafting.ExaltedOrb, full, Ruby));
        Assert.Null(Use(Poe2Crafting.ExaltedOrb, jewel with { Mods = [Ex(JewelLife), .. jewel.Mods.Skip(1)] }, Ruby));
    }

    [Fact]
    public void The_mark_of_the_abyssal_lord_is_refused_by_a_desecrated_item()
    {
        string abyss = Cur + "CurrencyCorruptedEssenceAbyss";
        Assert.Contains(Explicits(Use(abyss, Rare(), Ring)!.Item), m => m.Hash == AbyssMark.Hash);
        Assert.Null(Use(abyss, Rare(70, Ex(Life), Ex(Fire) with { Flags = ItemMod.DesecratedFlag }), Ring));
        Assert.Null(Use(abyss, Rare(70, Ex(Life), Ex(Ulaman)), Ring));
    }

    const string Contempt = Cur + "EndgameDistilledEmotion3";

    [Fact]
    public void Vaal_on_a_flask_moves_its_quality_and_on_a_unique_its_magnitude()
    {
        var qualities = Enumerable.Range(0, 40).Select(s => Poe2Crafting.Corrupt(Make(Flask, ItemRarity.Normal, 1) with { Quality = 15 }, Flask, Ctx(s))!.Item.Quality).ToHashSet();
        Assert.True(qualities.All(q => q is >= 5 and <= 23) && qualities.Count > 5);
        var unique = Make(Ring, ItemRarity.Unique, 10, new ItemMod(ModSection.Explicit, 900, [100]));
        var seen = new HashSet<Poe2Crafting.CorruptionOutcome>();
        for (int seed = 0; seed < 60; seed++)
        {
            var item = Poe2Crafting.Corrupt(unique, Ring, Ctx(seed) with { Mods = Table }, out var what)!.Item;
            seen.Add(what);
            if (what == Poe2Crafting.CorruptionOutcome.Magnitude) Assert.InRange(item.Mods.Single().Values[0], 78, 122);
        }
        Assert.Contains(Poe2Crafting.CorruptionOutcome.Magnitude, seen);
        Assert.DoesNotContain(Poe2Crafting.CorruptionOutcome.Reroll, seen);
        Assert.Null(Poe2Crafting.Corrupt(Poe2Items.Create(Gem), Gem, Ctx(1)));          // gems: not done
        // A jewel may gain a mod past 2 + 2.
        var jewel = Make(Ruby, ItemRarity.Rare, 30, Ex(JewelArmour), Ex(JewelLife), Ex(JewelAtk), Ex(JewelCrit));
        Assert.Contains(Enumerable.Range(0, 80).Select(s => Explicits(Poe2Crafting.Corrupt(jewel, Ruby, Ctx(s))!.Item).Count), n => n == 5);
    }

    // GGG's 1.0.0 patch notes: unscalable stats do not change; the client's Stats row names them.
    [Fact]
    public void Corruption_and_sanctification_leave_a_stat_that_does_not_scale()
    {
        var unique = Make(Ring, ItemRarity.Unique, 10, Ex(Life, 100));
        string stat = Life.Stats[0].Id;
        int scaled = 0, kept = 0;
        for (int seed = 0; seed < 80; seed++)
        {
            var free = Ctx(seed);
            var held = free with { Data = new Poe2CraftingData(new Dictionary<string, int>(), [], []) { Unscalable = new HashSet<string> { stat } } };
            if (Poe2Crafting.Corrupt(unique, Ring, free, out var what)!.Item is var a && what == Poe2Crafting.CorruptionOutcome.Magnitude && Explicits(a)[0].Values[0] != 100) scaled++;
            if (Poe2Crafting.Corrupt(unique, Ring, held, out what)!.Item is var b && what == Poe2Crafting.CorruptionOutcome.Magnitude) { kept++; Assert.Equal(100, Explicits(b)[0].Values[0]); }
            Assert.Equal(100, Explicits(Poe2Crafting.Sanctify(Rare(70, Ex(Life, 100)), new Random(seed), (_, _) => false))[0].Values[0]);
        }
        Assert.True(scaled > 0 && kept > 0);
    }

    // GGG's 1.0.0 patch notes: "The hard cap on item quality is now 50%".
    [Fact]
    public void An_items_own_quality_stops_at_fifty()
    {
        var ring = Rare(75, new ItemMod(ModSection.Explicit, Breach.Hash, [20]), new ItemMod(ModSection.Explicit, Breach.Hash, [25]));
        Assert.Equal(50, Poe2Crafting.MaximumQualityOf(ring, Ring, Ctx(1)));
        Assert.Equal(40, Poe2Crafting.MaximumQualityOf(Rare(75, new ItemMod(ModSection.Explicit, Breach.Hash, [20])), Ring, Ctx(1)));
        var forty = Rare(75, new ItemMod(ModSection.Explicit, Breach.Hash, [25])) with { Quality = 45 };
        for (int seed = 0; seed < 60; seed++)
        {
            var item = forty;
            for (int use = 0; use < 20 && Use(Poe2Crafting.CatalysingInfuser, item, Ring, seed * 20 + use) is { } o; use++) item = o.Item;
            Assert.InRange(item.Quality, 45, 50);
            Assert.True(item.Corrupted || item.Quality == 50);
        }
    }

    // "A currency that must add a modifier to a full side removes from that side" (the way players use the Perfect Essence of Battle).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_perfect_essence_on_a_full_side_takes_one_of_that_side(bool full)
    {
        var essence = new Poe2CraftingData.Essence("perfect", true, true, [new([Ring.ClassName!], Cold.Id, [], "")]);
        var item = full ? Rare(75, Ex(Life), Ex(Mana), Ex(Fire), Ex(Light), Ex(Chaos)) : Rare(75, Ex(Life), Ex(Mana), Ex(Fire), Ex(Light));
        var gone = new HashSet<string?>();
        for (int seed = 0; seed < 60; seed++)
        {
            var o = Poe2Crafting.Essence(essence, item, Ring, Ctx(seed))!;
            var left = Explicits(o.Item).Select(m => m.Hash).ToHashSet();
            gone.UnionWith(Explicits(item).Where(m => !left.Contains(m.Hash)).Select(m => Table.KindOf(m)));
        }
        Assert.Equal(full ? [S] : new[] { P, S }.Order(), gone.Order());
    }

    [Fact]
    public void With_the_omen_of_corruption_something_always_changes()
    {
        // A ring has no socket to gain; a flask's quality may be drawn as it was.
        var ring = Rare(70, Ex(Life), Ex(Fire));
        var flask = Make(Flask, ItemRarity.Normal, 1) with { Quality = 15 };
        for (int seed = 0; seed < 100; seed++)
        {
            var o = Use(Poe2Crafting.VaalOrb, ring, Ring, seed, Poe2Crafting.OmenCorruption)!;
            Assert.True(o.Item.Corrupted);
            Assert.NotEqual(ring.Mods.Select(m => (m.Section, m.Hash, m.Values[0])).Order(), o.Item.Mods.Select(m => (m.Section, m.Hash, m.Values[0])).Order());
            Assert.Equal([Poe2Crafting.OmenCorruption], o.OmensUsed);
            Assert.NotEqual(15, Use(Poe2Crafting.VaalOrb, flask, Flask, seed, Poe2Crafting.OmenCorruption)!.Item.Quality);
        }
    }

    [Fact]
    public void Without_the_switch_the_wave_72_rules_hold()
    {
        try
        {
            Poe2Crafting.Rules = false;
            Assert.Null(Use(Cur + "AbyssalBenchTicketJewellery", Rare(70, Ex(Life)), Ring));
            Assert.Null(Use(Poe2Crafting.BlazingFlux, Rare(70, Ex(Cold)), Ring));
        }
        finally { Poe2Crafting.Rules = true; }
    }

    [Fact]
    public void The_new_crafting_sections_are_read_from_the_file()
    {
        string path = Path.Combine(Path.GetTempPath(), $"crafting-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {"tiered":{},"essences":[{"id":"E","perfect":true,"removes":true,"mods":[{"classes":["Ring"],"mod":null,"outcomes":["A","B"],"weights":[50,50],"text":""}]}],
             "soulCores":[],"chanceable":["Ring","Bow"],
             "abyssBones":[{"id":"Bone","classes":["Ring"],"maxItemLevel":64,"minModLevel":0,"_3":0,"_6":0.0,"_7":true}],
             "liquidEmotions":[{"id":"Ire","radius":false,"mods":{"Ruby":["JewelArmour",null],"Emerald":["JewelEvasion",null],"Sapphire":["JewelEnergyShield",null],"Diamond":[null,null]}}],
             "catalysts":[]}
            """);
        try
        {
            var data = Poe2CraftingData.Load(path);
            Assert.Equal([50, 50], data.EssenceOf("E")!.Mods[0].Weights);
            Assert.True(data.Chanceable.SetEquals(["Ring", "Bow"]));
            Assert.Equal((64, true), (data.AbyssBones["Bone"].MaximumItemLevel, data.AbyssBones["Bone"].LichOmens));
            Assert.Equal(("JewelArmour", (string?)null), data.LiquidEmotions["Ire"].Mods["Ruby"]);
        }
        finally { File.Delete(path); }
    }

    // ---- What an unrevealed modifier remembers ------------------------------------------------------------------------

    const string Bone = Cur + "AbyssalBenchTicketJewellery";

    static Item Unrevealed(int seed, SavedVeil? veil, int level = 70, int lich = 0, int minimum = 0) =>
        Rare(level, Ex(Life), new ItemMod(ModSection.Explicit, VeiledS.Hash, [0, lich, seed, 0, 0]) { Veil = veil }) with { DesecratedMinimumLevel = (byte)minimum };

    static string Options(Item item, bool bones = true) =>
        string.Join(" ", Poe2Crafting.Reveal(item, Ring, Table, 1, 0, bones ? Data.AbyssBones : null).Select(m => $"{Table.ByHash(m.Hash)!.Id}:{m.Values[0]}"));

    [Fact]
    public void An_unrevealed_modifier_remembers_its_bone_and_the_odds_in_force_then()
    {
        const string name = "Game_POE2_EXPERIMENTAL_REVEALS";
        string? old = Environment.GetEnvironmentVariable(name);
        try
        {
            foreach (bool on in new[] { false, true })
            {
                Environment.SetEnvironmentVariable(name, on ? "1" : null);
                var one = Use(Bone, Rare(70, Ex(Life)), Ring)!.Item;
                Assert.Equal(new SavedVeil(Bone, on), Assert.Single(Explicits(one), m => m.Veil is not null).Veil);
                var all = Use(Bone, Rare(70, Ex(Life)), Ring, 1, Poe2Crafting.OmenPutrefaction)!.Item;
                Assert.All(Explicits(all), m => Assert.Equal(new SavedVeil(Bone, on), m.Veil));
                int at = Explicits(one).FindIndex(m => m.Veil is not null);
                var choice = Poe2Crafting.Reveal(one, Ring, Table, at, 0, Data.AbyssBones)[0];
                Assert.All(Explicits(Poe2Crafting.Revealed(one, Ring, Table, at, choice)!), m => Assert.Null(m.Veil));
            }
        }
        finally { Environment.SetEnvironmentVariable(name, old); }
    }

    [Fact]
    public void Only_the_bones_own_odds_change_the_options()
    {
        int two = 0;
        const int n = 6000;
        for (int seed = 0; seed < n; seed++)
        {
            string before = Options(Unrevealed(seed, null), bones: false);
            // Older saves, the switch off, a bone the data no longer has, and callers without the bones: all as before.
            Assert.Equal(before, Options(Unrevealed(seed, null)));
            Assert.Equal(before, Options(Unrevealed(seed, new(Bone))));
            Assert.Equal(before, Options(Unrevealed(seed, new("Gone", true))));
            Assert.Equal(before, Options(Unrevealed(seed, new(Bone, true)), bones: false));
            string own = Options(Unrevealed(seed, new(Bone, true)));
            Assert.Equal(own, Options(Unrevealed(seed, new(Bone, true))));
            int exclusive = own.Split(' ').Count(o => o.StartsWith("AbyssMod", StringComparison.Ordinal));
            Assert.InRange(exclusive, 1, 2);
            if (exclusive == 2) two++;
        }
        // Two exclusive families fit, so a second one comes at the second or else the third option: 1 - 0.92².
        Assert.InRange(two / (double)n, 0.1536 - 0.015, 0.1536 + 0.015);
    }

    [Fact]
    public void A_lichs_omen_a_low_item_and_a_Gnawed_bone_keep_their_rules()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            Assert.Equal(Options(Unrevealed(seed, null, lich: 1), bones: false), Options(Unrevealed(seed, new(Bone, true), lich: 1)));
            Assert.DoesNotContain("AbyssMod", Options(Unrevealed(seed, new(Bone, true), level: 64)));
            Assert.DoesNotContain("AbyssMod", Options(Unrevealed(seed, new(Bone + "Low", true), level: 64)));
        }
    }

    [Fact]
    public void The_minimum_level_is_that_of_the_modifiers_own_bone()
    {
        // The item once took an Ancient bone (40); this modifier came from a Preserved one later.
        var seen = Enumerable.Range(0, 300).Select(seed => Options(Unrevealed(seed, new(Bone), minimum: 40))).ToList();
        Assert.Contains(seen, o => o.Contains("FireResist1", StringComparison.Ordinal));
        var ancient = Enumerable.Range(0, 300).Select(seed => Options(Unrevealed(seed, new(Bone + "High")))).ToList();
        Assert.DoesNotContain(ancient, o => o.Contains("FireResist1", StringComparison.Ordinal) || o.Contains("ColdResist1", StringComparison.Ordinal));
        Assert.Contains(ancient, o => o.Contains("ColdResist5", StringComparison.Ordinal));
    }

    [Fact]
    public void Of_two_unrevealed_modifiers_each_goes_by_its_own_bone()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            var item = Rare(70, new ItemMod(ModSection.Explicit, VeiledS.Hash, [0, 0, seed, 0, 0]) { Veil = new(Bone + "High", true) },
                new ItemMod(ModSection.Explicit, VeiledS.Hash, [0, 0, seed, 0, 0]) { Veil = new(Bone) });
            var first = Poe2Crafting.Reveal(item, Ring, Table, 0, 0, Data.AbyssBones);
            Assert.DoesNotContain(first, m => m.Hash == Fire.Hash || m.Hash == Cold.Hash);
            var after = Poe2Crafting.Revealed(item, Ring, Table, 0, first[0])!;
            Assert.Equal([null, new SavedVeil(Bone)], Explicits(after).Select(m => m.Veil));
        }
    }
}
