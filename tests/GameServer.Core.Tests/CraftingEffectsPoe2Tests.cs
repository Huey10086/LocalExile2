using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using ItemRecord = GameServer.Core.Protocol.Instance.Item;

namespace GameServer.Core.Tests;

/// <summary>One effect of a crafting step at a time, on the real 1.0 tables: each state that refuses a step on its own, how much a step
/// gives or takes, the omens it uses, and that the save callback has every change. Each of these was found by taking the effect out of
/// the server and seeing no test fail.</summary>
[Collection(SharedState.Name)]
public class CraftingEffectsPoe2Tests : SharedState
{
    const string Cur = "Metadata/Items/Currency/", Bone = Cur + "AbyssalBenchTicketWeaponHigh", HighMark = Cur + "ConquerorsReforgeWeaponHigh";
    const uint Main = 1;
    static readonly Lazy<Poe2CraftingData> Loaded = new(() => Poe2CraftingData.Load(PresetWorldPoe2.Table("crafting.json")));
    static bool Ready => ItemWorldPoe2.Ready && Loaded.Value.Instilling is not null && ItemWorldPoe2.Mods.ById("ReforgedPrefix1") is not null;
    static Poe2CraftingData Data => Loaded.Value;
    static Poe2ModTable Mods => ItemWorldPoe2.Mods;

    public CraftingEffectsPoe2Tests() { if (ItemWorldPoe2.Ready) Poe2Uniques.Current = ItemWorldPoe2.Uniques; }

    static byte[] Hex(FormattableString s) => Convert.FromHexString(FormattableString.Invariant(s).Replace(" ", ""));

    static Poe2Crafting.Context With(int seed, params string[] omens) => new(Mods, new Random(seed))
    {
        Data = Data, Omens = [.. omens.Select(o => o.StartsWith("Metadata", StringComparison.Ordinal) ? o : Cur + o)], TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id),
        Uniques = ItemWorldPoe2.Uniques, TypeByHash = hash => ItemWorldPoe2.Types.Values.FirstOrDefault(t => t.Hash == hash), GemLevel = _ => (10, 20),
    };

    static ItemMod Mod(string id, params int[] values) => new(ModSection.Explicit, Mods.ById(id)!.Hash, values.Length > 0 ? values : [.. Mods.ById(id)!.Stats.Select(s => s.Max)]);
    static ItemRecord Item(Poe2Items.ItemType type, ItemRarity rarity, params ItemMod[] mods) =>
        Poe2Items.Create(type) with { ItemLevel = 82, Rarity = rarity, Mods = [.. mods], NameWords = rarity == ItemRarity.Rare ? [1, 2] : [] };
    static List<ItemMod> Explicits(ItemRecord item) => [.. item.Mods.Where(m => m.Section == ModSection.Explicit)];
    static Poe2ModTable.Mod Row(ItemMod m) => Mods.ByHash(m.Hash)!;
    static string Text(ItemMod m) => $"{m.Section} {m.Hash} {string.Join(',', m.Values)}";

    static Poe2Items.ItemType Bow => ItemWorldPoe2.Plain("Bow");
    static Poe2Items.ItemType Ring => ItemWorldPoe2.Plain("Ring");
    static Poe2Items.ItemType Body => ItemWorldPoe2.Plain("Body Armour");
    static Poe2Items.ItemType Amulet => ItemWorldPoe2.Plain("Amulet");
    static Poe2Items.ItemType Gem => ItemWorldPoe2.Types["Metadata/Items/Gems/SkillGemIceNova"];
    static Poe2Items.ItemType Jewel => ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Jewel" && Poe2Crafting.JewelKind(t) == "Ruby" && t.Tags?.Contains("radius_jewel") != true)
        .OrderBy(t => t.Row).First();

    static ItemRecord Rolled(Poe2Items.ItemType type, ItemRarity rarity, Random random) =>
        Poe2Currency.RollDropRarity(Item(type, ItemRarity.Normal), type, Mods, random, 0, rarity, rarity) with { Identified = true };

    // Modifiers that can lie together on the bow: two prefixes, two suffixes; and one more of each.
    static ItemMod[] Four => [Mod("LocalAddedFireDamage1"), Mod("LocalAddedColdDamage1"), Mod("Dexterity1"), Mod("LocalIncreasedAttackSpeed1")];

    static ItemMod[] Six
    {
        get
        {
            var families = Four.SelectMany(m => Row(m).Families).ToHashSet();
            var suffix = Mods.Mods.First(m => m.Source == Poe2ModTable.Regular && m.Domain == 1 && m.Kind == Poe2ModTable.Suffix && m.Level <= 82
                && Poe2ModTable.Weight(m, [.. Bow.Tags!]) > 0 && !m.Families.Any(families.Contains));
            return [.. Four, Mod("LocalAddedLightningDamage1"), Mod(suffix.Id)];
        }
    }

    // A higher tier of the same line that the bow could have at this item level.
    static bool HasTier(Poe2ModTable.Mod row, int from, int itemLevel) => Mods.Mods.Any(m => m.Source == row.Source && m.Domain == row.Domain && m.Kind == row.Kind
        && m.Type == row.Type && m.Level >= from && m.Level <= itemLevel && Poe2ModTable.Weight(m, [.. Bow.Tags!]) > 0);

    static string[] Emotions((int, int, int) recipe) => [Data.Instilling!.Emotions[recipe.Item1], Data.Instilling.Emotions[recipe.Item2], Data.Instilling.Emotions[recipe.Item3]];
    static (int, int, int) AnyRecipe => Data.Instilling!.Recipes.First(r => r.Value != 0).Key;

    // ---- What refuses a step on its own ------------------------------------------------------------------------------

    static ItemRecord In(ItemRecord item, string state) => state switch
    {
        "" => item, "corrupted" => item with { Corrupted = true }, "mirrored" => item with { Mirrored = true }, "sanctified" => item with { Sanctified = true },
        "unidentified" => item with { Identified = false }, "normal" => item with { Rarity = ItemRarity.Normal }, "magic" => item with { Rarity = ItemRarity.Magic },
        "rare" => item with { Rarity = ItemRarity.Rare }, "unique" => item with { Rarity = ItemRarity.Unique },
        "all fractured" => item with { FracturedCount = (byte)Explicits(item).Count },
        _ => item with { Components = [.. item.Components.Where(c => c != state)] },
    };

    // The step on the item it is for, in this state.
    static object? Step(string step, string state)
    {
        var c = With(3);
        var bow = In(Item(Bow, ItemRarity.Rare, Four), state);
        ItemRecord gem = Poe2Items.Create(Gem) with { Sockets = [new ItemSocket(Poe2Items.SupportSocketColour)] };
        var jewel = Rolled(Jewel, ItemRarity.Rare, new Random(2));
        var core = Data.SoulCoreOf("Metadata/Items/SoulCores/SoulCoreMaxLife")!;
        return step switch
        {
            "instil" => Poe2Crafting.Instil(In(Item(Amulet, ItemRarity.Rare), state), Amulet, Emotions(AnyRecipe), c),
            "forgemark" => Poe2Crafting.Forgemark(Data.Forgemarks[HighMark], bow, Bow, 0, c),
            "reforge" => Poe2Crafting.Reforge(In(Poe2Crafting.Forgemark(Data.Forgemarks[HighMark], Item(Bow, ItemRarity.Rare, Four), Bow, 0, c)!, state), Bow, c),
            "catalyst" => Poe2Crafting.Catalyse(Data.Catalysts.First(x => x.Classes.Contains("Ring")), In(Item(Ring, ItemRarity.Rare), state), Ring, c),
            "vaal" => Poe2Crafting.Corrupt(bow, Bow, c),
            "vaal gem" => Poe2Crafting.Corrupt(In(gem, state), Gem, c),
            "bone" => Poe2Crafting.Desecrate(Data.AbyssBones[Bone], bow, Bow, c),
            "flux" => Poe2Crafting.Flux("Lightning", In(Item(Ring, ItemRarity.Rare, Mod("FireResist1"), Mod("ColdResist1")), state), Ring, c),
            "emotion" => Poe2Crafting.Emotion(Data.LiquidEmotions.Values.First(e => !e.Radius && !e.Fractures && e.Mods.ContainsKey("Ruby")
                && Poe2Crafting.Emotion(e, jewel, Jewel, With(3)) is not null), In(jewel, state), Jewel, c),
            "essence" => Poe2Crafting.Essence(Data.EssenceOf(Cur + "CurrencyPerfectEssenceLife")!, In(Item(Body, ItemRarity.Rare, Mod("Strength1")), state), Body, c),
            "transmutation" => Poe2Crafting.Transmute(In(Item(Bow, ItemRarity.Normal), state), Bow, c, 0),
            "augmentation" => Poe2Crafting.Augment(In(Item(Bow, ItemRarity.Magic, Four[0]), state), Bow, c, 0),
            "chaos" => Poe2Crafting.Chaos(bow, Bow, c, 0),
            "annulment" => Poe2Crafting.Annul(bow, Bow, c),
            "fracture" => Poe2Crafting.Fracture(bow, new Random(1), Mods),
            "regal, applied" => Poe2Crafting.Apply(Poe2Crafting.RegalOrb, In(Item(Bow, ItemRarity.Magic, Four[0]), state), Bow, c),
            "quality" => Poe2Crafting.Quality(In(Item(Bow, ItemRarity.Rare), state), true),
            "artificer" => Poe2Crafting.Artificer(In(Item(Body, ItemRarity.Rare) with { Sockets = [] }, state), Body, c),
            "jeweller" => Poe2Crafting.Jeweller(In(gem, state), 3),
            "augment" => Poe2Crafting.Socket(core, core.Id, In(Item(Body, ItemRarity.Rare) with { Sockets = [new ItemSocket(Poe2Crafting.AugmentSocketColour)] }, state), Body, c),
            "mirror" => Poe2Crafting.Mirror(bow),
            "wisdom" => Poe2Currency.Apply(Poe2Currency.ScrollOfWisdom, bow with { Identified = false }, Bow, Mods, new Random(1)),
            _ => throw new ArgumentException(step),
        };
    }

    [Theory]
    [InlineData("instil", "Mods|corrupted|mirrored|sanctified")]
    [InlineData("forgemark", "unidentified|corrupted|mirrored|sanctified|normal|unique|all fractured")]
    [InlineData("reforge", "unidentified|corrupted|mirrored|sanctified")]
    [InlineData("catalyst", "Mods|corrupted")]
    [InlineData("vaal", "Mods|corrupted|sanctified")]
    [InlineData("vaal gem", "Sockets|corrupted|sanctified")]
    [InlineData("bone", "unidentified|corrupted|normal|magic|unique")]
    [InlineData("flux", "Mods|unidentified|corrupted|magic|all fractured")]
    [InlineData("emotion", "unidentified|corrupted|magic|unique|all fractured")]
    [InlineData("essence", "Mods|unidentified|corrupted|magic|normal|all fractured")]
    [InlineData("transmutation", "magic|rare|unique")]
    [InlineData("augmentation", "normal|rare|unique")]
    [InlineData("chaos", "normal|magic|unique|all fractured")]
    [InlineData("annulment", "normal|unique|all fractured")]
    [InlineData("fracture", "normal|magic|unique|all fractured")]
    [InlineData("regal, applied", "Mods|unidentified|corrupted|normal|rare|unique")]
    [InlineData("quality", "Quality|corrupted")]
    [InlineData("artificer", "Sockets|corrupted")]
    [InlineData("jeweller", "Sockets|SkillGem|corrupted")]
    [InlineData("augment", "Mods|Sockets|unidentified")]
    [InlineData("mirror", "Mods|mirrored|unique")]
    [InlineData("wisdom", "Mods|normal")]
    public void Each_state_refuses_the_step_on_its_own(string step, string states)
    {
        if (!Ready) return;
        Assert.NotNull(Step(step, ""));
        foreach (string state in states.Split('|')) Assert.True(Step(step, state) is null, $"{step} on {state}");
    }

    [Fact]
    public void A_step_refuses_items_of_another_kind()
    {
        if (!Ready) return;
        var c = With(1);
        Assert.Null(Poe2Crafting.Catalyse(Data.Catalysts.First(x => x.Classes.Contains("Ring")), Item(Bow, ItemRarity.Rare), Bow, c));
        Assert.Null(Poe2Crafting.Forgemark(Data.Forgemarks[HighMark], Item(Body, ItemRarity.Rare, Mod("Strength1")), Body, 0, c));
        Assert.Null(Poe2Crafting.Instil(Item(Ring, ItemRarity.Rare), Ring, Emotions(AnyRecipe), c));
        var tablet = ItemWorldPoe2.Types.Values.First(t => t.ClassName == "TowerAugmentation" && t.Components.Contains("Mods"));
        Assert.Null(Poe2Crafting.Corrupt(Item(tablet, ItemRarity.Magic), tablet, c));
        // A jewel is no place for an augment, whatever its sockets, and a ring only for those of jewellery.
        var life = Data.SoulCoreOf("Metadata/Items/SoulCores/SoulCoreMaxLife")!;
        foreach (var type in new[] { Jewel, Ring })
            Assert.Null(Poe2Crafting.Socket(life, life.Id, Item(type, ItemRarity.Rare) with { Sockets = [new ItemSocket(Poe2Crafting.AugmentSocketColour)] }, type, c));
        // A unique takes only the augments the client's column allows.
        var unique = Item(Body, ItemRarity.Unique) with { Sockets = [new ItemSocket(Poe2Crafting.AugmentSocketColour)] };
        var no = Data.SoulCores.First(s => !s.Unique && Poe2Crafting.Socket(s, s.Id, unique with { Rarity = ItemRarity.Rare }, Body, c) is not null);
        Assert.Null(Poe2Crafting.Socket(no, no.Id, unique, Body, c));
        // A Time-Lost jewel's emotion on a plain jewel.
        var jewel = Rolled(Jewel, ItemRarity.Rare, new Random(2));
        Assert.Contains(Data.LiquidEmotions.Values, e => e.Radius && e.Mods.ContainsKey("Ruby"));
        Assert.All(Data.LiquidEmotions.Values.Where(e => e.Radius), e => Assert.Null(Poe2Crafting.Emotion(e, jewel, Jewel, c)));
    }

    /// <summary>The client's own check before a use, apart from what the step itself refuses.</summary>
    [Fact]
    public void The_clients_check_names_an_unidentified_and_a_wrong_rarity()
    {
        if (!Ready) return;
        var item = Item(Bow, ItemRarity.Rare, Four);
        foreach (string id in new[] { Poe2Crafting.VaalOrb, Poe2Crafting.OrbOfChance, Poe2Crafting.HinekorasLock, Bone, Cur + "CurrencyPerfectEssenceLife", Poe2Crafting.BlazingFlux })
        {
            Assert.Null(Poe2Crafting.Refusal(id, item, With(1)));
            Assert.NotNull(Poe2Crafting.Refusal(id, item with { Identified = false }, With(1)));
        }
        Assert.NotNull(Poe2Crafting.Refusal(Poe2Crafting.BlazingFlux, item with { Rarity = ItemRarity.Magic }, With(1)));
        Assert.Null(Poe2Crafting.Refusal(Poe2Crafting.VaalOrb, item with { Rarity = ItemRarity.Magic }, With(1)));
    }

    // ---- How much ----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_catalyst_adds_to_quality_of_its_kind_and_replaces_another()
    {
        if (!Ready) return;
        var ring = Data.Catalysts.Where(x => x.Classes.Contains("Ring")).ToList();
        var once = Poe2Crafting.Catalyse(ring[0], Item(Ring, ItemRarity.Rare), Ring, With(1))!;
        var twice = Poe2Crafting.Catalyse(ring[0], once, Ring, With(1))!;
        var other = Poe2Crafting.Catalyse(ring[1], twice, Ring, With(1))!;
        Assert.True(once.Quality > 0);
        Assert.Equal((2 * once.Quality, once.Quality), (twice.Quality, other.Quality));
        Assert.Equal(ring[1].Hash, other.QualityType!.Hash);
        // As much as the other quality currencies give an item of its level, whatever its rarity (Poe2Crafting.Numbers.cs).
        foreach (var (level, rarity, amount) in new[] { (30, ItemRarity.Rare, 5), (60, ItemRarity.Normal, 2), (82, ItemRarity.Magic, 1) })
        {
            once = Poe2Crafting.Catalyse(ring[0], Item(Ring, rarity) with { ItemLevel = (byte)level }, Ring, With(1))!;
            Assert.Equal((amount, 2 * amount), (once.Quality, Poe2Crafting.Catalyse(ring[0], once, Ring, With(1))!.Quality));
        }
    }

    /// <summary>What an Orb of Extraction takes out of an item in the stash goes to the bag: without room for all of it nothing happens.
    /// Two different runes: equal ones would lie in one cell.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public void Extraction_wants_room_for_all_it_gives_back(int free, bool works)
    {
        if (!Ready) return;
        const uint Tab = 0x800;
        var runes = ItemWorldPoe2.Types.Values.Where(t => t.Id.StartsWith("Metadata/Items/SoulCores/Rune", StringComparison.Ordinal) && Data.SoulCoreOf(t.Id) is { Bound: false })
            .Take(2).Select(t => t.Hash).ToList();
        var filler = ItemWorldPoe2.Types[Cur + "CurrencyRerollRare"];
        var orb = ItemWorldPoe2.Types[Poe2Crafting.OrbOfExtraction];
        var bag = Enumerable.Range(0, 60 - free).Select(i => new SavedItem(Main, (byte)(i / 5), (byte)(i % 5), i == 0 ? orb.Hash : filler.Hash, i == 0 ? 2 : 1));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), random: new Random(1), itemTypes: ItemWorldPoe2.Types, mods: Mods, items: bag,
            stash: [new(Tab, 0, 0, Bow.Hash, 1, ItemLevel: 82, Craft: new(Sockets: [.. runes]))]) { CraftingData = Data };
        s.Handle(Hex($"009A003533F5D53A64F181"), 0);
        uint orbs = s.MainInventory.Single(e => e.Item.TypeHash == orb.Hash).Id;
        var sent = s.Handle(Hex($"008F 00 {Main:X8} {orbs:X8} {Tab:X8} {s.StashTab(0).Single().Id:X8}"), 1);
        Assert.Equal(works, sent.Count > 0);
        Assert.Equal(works ? 0 : 1, s.StashTab(0).Count());
        Assert.Equal((works ? 2 : 0, works ? 1 : 2), (s.MainInventory.Where(e => runes.Contains(e.Item.TypeHash)).Sum(e => e.Item.StackSize), s.MainInventory.Single(e => e.Item.TypeHash == orb.Hash).Item.StackSize));
    }

    /// <summary>The orb a full stack of shards has become is saved then, not only with the next change.</summary>
    [Fact]
    public void The_orb_made_of_shards_is_saved()
    {
        if (!Ready) return;
        var (shard, full) = Data.Shards.OrderBy(x => x.Key, StringComparer.Ordinal).First();
        IReadOnlyList<SavedItem>? kept = null;
        var s = ItemWorldPoe2.World([new SavedItem(Main, 0, 0, ItemWorldPoe2.Types[shard].Hash, full.Count)], onItems: items => kept = items);
        s.CraftingData = Data;
        kept = null;
        s.Tick(1);
        Assert.Equal((ItemWorldPoe2.Types[full.Item].Hash, 1), (Assert.Single(kept!).TypeHash, kept![0].Stack));
    }

    [Fact]
    public void Corruption_and_sanctification_scale_a_value_by_78_to_122_percent()
    {
        if (!Ready) return;
        var item = Item(Bow, ItemRarity.Unique, Mod("LocalAddedFireDamage1", 1000, 1000), Mod("Dexterity1", 1));
        HashSet<int> corrupted = [], sanctified = [];
        for (int seed = 0; seed < 1500; seed++)
        {
            var made = Poe2Crafting.Corrupt(item, Bow, With(seed), out var what)!.Item;
            if (what == Poe2Crafting.CorruptionOutcome.Magnitude)
            {
                corrupted.UnionWith(Explicits(made)[0].Values);
                Assert.Equal(1, Explicits(made)[1].Values[0]);                          // a value of 1 never becomes 0
            }
            var holy = Poe2Crafting.Sanctify(item, new Random(seed));
            Assert.True(holy.Sanctified);
            sanctified.UnionWith(Explicits(holy)[0].Values);
        }
        Assert.Equal((780, 1220), (corrupted.Min(), corrupted.Max()));
        Assert.Equal((780, 1220), (sanctified.Min(), sanctified.Max()));
    }

    [Fact]
    public void Corruption_replaces_three_modifiers_and_adds_its_enchantment_as_one()
    {
        if (!Ready) return;
        var six = Six;
        var item = Item(Bow, ItemRarity.Rare, six) with { FracturedCount = 1 };
        var seen = new HashSet<Poe2Crafting.CorruptionOutcome>();
        int fewest = 6;
        for (int seed = 0; seed < 200; seed++)
        {
            var made = Poe2Crafting.Corrupt(item, Bow, With(seed), out var what)!.Item;
            seen.Add(what);
            Assert.True(made.Corrupted);
            int stay = Explicits(made).Count(m => six.Any(o => Text(o) == Text(m)));
            if (what == Poe2Crafting.CorruptionOutcome.Reroll)
            {
                Assert.Equal(6, Explicits(made).Count);
                Assert.Equal(Text(six[0]), Text(Explicits(made)[0]));
                fewest = Math.Min(fewest, stay);
            }
            else Assert.Equal(6, stay);
            Assert.Equal(what == Poe2Crafting.CorruptionOutcome.Enchant ? 1 : 0, made.Mods.Count(m => m.Section == ModSection.Enchant));
        }
        Assert.Equal(3, fewest);
        Assert.Equal(4, seen.Count);
    }

    [Fact]
    public void A_corrupted_jewel_gains_or_loses_a_modifier_and_a_full_magic_one_becomes_rare()
    {
        if (!Ready) return;
        var jewel = Enumerable.Range(0, 50).Select(seed => Rolled(Jewel, ItemRarity.Magic, new Random(seed))).First(j => Explicits(j).Count == 2);
        var counts = new HashSet<int>();
        for (int seed = 0; seed < 200; seed++)
        {
            var made = Poe2Crafting.Corrupt(jewel, Jewel, With(seed), out var what)!.Item;
            Assert.True(made.Corrupted);
            if (what != Poe2Crafting.CorruptionOutcome.AddOrRemoveMod) continue;
            counts.Add(Explicits(made).Count);
            Assert.Equal(Explicits(made).Count == 3 ? ItemRarity.Rare : ItemRarity.Magic, made.Rarity);
        }
        Assert.Equal([1, 3], counts.Order());
    }

    [Fact]
    public void A_corrupted_gem_remembers_its_outcome()
    {
        if (!Ready) return;
        ItemRecord gem = Poe2Items.Create(Gem) with { Sockets = [new ItemSocket(Poe2Items.SupportSocketColour), new ItemSocket(Poe2Items.SupportSocketColour)], Quality = 10 };
        var seen = new HashSet<byte>();
        for (int seed = 0; seed < 60; seed++)
        {
            var made = Poe2Crafting.Corrupt(gem, Gem, With(seed), out var what)!.Item;
            Assert.Equal((byte)what, made.CorruptionResult);
            seen.Add(made.CorruptionResult);
            // With the omen something always changes.
            var sure = Poe2Crafting.Corrupt(gem, Gem, With(seed, Poe2Crafting.OmenCorruption))!.Item;
            Assert.NotEqual((gem.GemLevelBonus, gem.Sockets.Count, gem.Quality), (sure.GemLevelBonus, sure.Sockets.Count, sure.Quality));
        }
        Assert.Equal(4, seen.Count);
    }

    [Fact]
    public void A_fracturing_orb_locks_any_of_the_modifiers_and_keeps_them_all()
    {
        if (!Ready) return;
        var locked = new HashSet<string>();
        for (int seed = 0; seed < 60; seed++)
        {
            var made = Poe2Crafting.Fracture(Item(Bow, ItemRarity.Rare, Four), new Random(seed), Mods)!;
            Assert.Equal(1, made.FracturedCount);
            Assert.Equal(Four.Select(Text).Order(), Explicits(made).Select(Text).Order());
            locked.Add(Text(Explicits(made)[0]));
        }
        Assert.Equal(4, locked.Count);
    }

    [Fact]
    public void A_blessed_divine_orb_rolls_the_implicits_alone_and_over_their_whole_range()
    {
        if (!Ready) return;
        var type = ItemWorldPoe2.Types.Values.First(t => t.ClassName == "Ring" && t.Implicits is [{ Stats: [var s] }] && s.Max - s.Min is > 2 and < 12);
        var row = type.Implicits![0];
        var item = Item(type, ItemRarity.Rare, new ItemMod(ModSection.Implicit, row.Hash, [row.Stats[0].Min]), Mod("Strength1", 5));
        var rolled = new HashSet<int>();
        for (int seed = 0; seed < 300; seed++)
        {
            var o = Poe2Crafting.Divine(item, type, With(seed, Poe2Crafting.OmenBlessed))!;
            Assert.Equal([Poe2Crafting.OmenBlessed], o.OmensUsed!);
            Assert.Equal(5, Explicits(o.Item).Single().Values[0]);
            rolled.Add(o.Item.Mods.Single(m => m.Section == ModSection.Implicit).Values[0]);
        }
        Assert.Equal(Enumerable.Range(row.Stats[0].Min, row.Stats[0].Max - row.Stats[0].Min + 1), rolled.Order());
    }

    [Fact]
    public void A_modifier_rolls_over_its_whole_range()
    {
        if (!Ready) return;
        var row = Mods.ById("Strength1")!;
        Assert.Equal(Enumerable.Range(row.Stats[0].Min, row.Stats[0].Max - row.Stats[0].Min + 1),
            Enumerable.Range(0, 200).Select(seed => Poe2ModTable.Rolled(row, new Random(seed)).Values[0]).Distinct().Order());
    }

    [Fact]
    public void An_exalted_orb_keeps_a_rares_name_and_a_regal_orb_gives_one()
    {
        if (!Ready) return;
        Assert.Equal([1u, 2u], Poe2Crafting.Exalt(Item(Bow, ItemRarity.Rare, Four), Bow, With(1), 0)!.Item.NameWords);
        Assert.NotEmpty(Poe2Crafting.Regal(Item(Bow, ItemRarity.Magic, Four[0]), Bow, With(1), 0)!.Item.NameWords);
    }

    [Theory]
    [InlineData("CraftedJewelAdditionalPrefixAllowed", 3, 2)]
    [InlineData("CraftedJewelAdditionalSuffixAllowed", 2, 3)]
    public void A_jewels_own_modifier_moves_its_limits(string mod, int prefixes, int suffixes)
    {
        if (!Ready) return;
        Assert.Equal((2, 2), Poe2Currency.AffixLimits(Item(Jewel, ItemRarity.Rare), Jewel, ItemRarity.Rare, Mods));
        Assert.Equal((prefixes, suffixes), Poe2Currency.AffixLimits(Item(Jewel, ItemRarity.Rare, Mod(mod)), Jewel, ItemRarity.Rare, Mods));
    }

    [Fact]
    public void A_flux_leaves_minion_and_two_element_modifiers_and_sets_the_level_requirement()
    {
        if (!Ready) return;
        var not = Mods.Mods.Where(m => m.Source == Poe2ModTable.Regular && m.Id.Contains("Resist", StringComparison.Ordinal)
            && (m.Id.Contains("Minion", StringComparison.Ordinal) || m.Id.Contains("Fire", StringComparison.Ordinal) && m.Id.Contains("Cold", StringComparison.Ordinal))).ToList();
        Assert.NotEmpty(not);
        foreach (var row in not) Assert.Null(Poe2Crafting.Flux("Fire", Item(Ring, ItemRarity.Rare, Mod(row.Id)), Ring, With(1)));
        var made = Poe2Crafting.Flux("Fire", Item(Ring, ItemRarity.Rare, Mod("ColdResist7")) with { RequiredLevel = 1 }, Ring, With(1))!;
        Assert.Equal("FireResist7", Row(Explicits(made).Single()).Id);
        Assert.Equal(56, made.RequiredLevel);                                             // 80 % of its level 71
    }

    /// <summary>What a tablet or a relic that is found can be: magic at most, one or two modifiers of its own kind.</summary>
    [Theory]
    [InlineData("TowerAugmentation")]
    [InlineData("Relic")]
    public void A_found_tablet_or_relic_is_magic_at_most(string className)
    {
        if (!Ready) return;
        var type = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == className && t.Components.Contains("Mods") && !Poe2Items.IsSpecialBase(t)).OrderBy(t => t.Row).First();
        var counts = new HashSet<int>();
        for (int seed = 0; seed < 200; seed++)
        {
            var item = Poe2Currency.RollDropRarity(Item(type, ItemRarity.Normal), type, Mods, new Random(seed), 0, ItemRarity.Magic);
            Assert.Equal(ItemRarity.Magic, item.Rarity);
            Assert.All(Explicits(item), m => Assert.Equal(Poe2ModTable.DomainOf(type), Row(m).Domain));
            counts.Add(Explicits(item).Count);
        }
        Assert.Equal([1, 2], counts.Order());
    }

    // ---- Omens -------------------------------------------------------------------------------------------------------

    static string[] Used(Poe2Crafting.Outcome? o) => [.. o?.OmensUsed ?? []];

    [Fact]
    public void Each_omen_a_step_follows_is_used_up()
    {
        if (!Ready) return;
        var bow = Item(Bow, ItemRarity.Rare, Four);
        var bone = Data.AbyssBones[Bone];
        Assert.Equal([Poe2Crafting.OmenPutrefaction], Used(Poe2Crafting.Desecrate(bone, bow, Bow, With(1, Poe2Crafting.OmenPutrefaction))));
        Assert.Equal([Poe2Crafting.OmenCorruption], Used(Poe2Crafting.Corrupt(bow, Bow, With(1, Poe2Crafting.OmenCorruption))));
        Assert.Equal([Poe2Crafting.OmenSanctification], Used(Poe2Crafting.Divine(bow, Bow, With(1, Poe2Crafting.OmenSanctification))));
        var two = Poe2Crafting.Annul(bow, Bow, With(1, Poe2Crafting.OmenGreaterAnnulment))!;
        Assert.Equal([Poe2Crafting.OmenGreaterAnnulment], Used(two));
        Assert.Equal(2, Explicits(two.Item).Count);
        // Omen of Light: the desecrated modifier and no other.
        var veiled = Poe2Crafting.Desecrate(bone, bow, Bow, With(1))!.Item;
        for (int seed = 0; seed < 20; seed++)
        {
            var light = Poe2Crafting.Annul(veiled, Bow, With(seed, Poe2Crafting.OmenLight))!;
            Assert.Equal([Poe2Crafting.OmenLight], Used(light));
            Assert.Equal(Four.Select(Text).Order(), Explicits(light.Item).Select(Text).Order());
        }
    }

    /// <summary>"A Modifier of the same type as an existing Modifier": never one of another type; without the omen most are.</summary>
    [Fact]
    public void A_homogenising_omen_adds_a_modifier_of_a_type_the_item_has()
    {
        if (!Ready) return;
        var types = Mods.Mods.Where(m => m.Source == Poe2ModTable.Regular && m.Domain == 1 && Poe2ModTable.Weight(m, [.. Bow.Tags!]) > 0).GroupBy(m => m.Type)
            .Where(g => g.SelectMany(m => m.Families).Distinct().Count() > 1).Select(g => g.First()).ToList();
        foreach (var row in types.Take(5))
            for (int seed = 0; seed < 20; seed++)
                if (Poe2Crafting.Regal(Item(Bow, ItemRarity.Magic, Mod(row.Id)), Bow, With(seed, Poe2Crafting.OmenHomogenisingCoronation), 0) is { } regal)
                {
                    Assert.Equal([Poe2Crafting.OmenHomogenisingCoronation], Used(regal));
                    Assert.All(Explicits(regal.Item), m => Assert.Equal(row.Type, Row(m).Type));
                }
        // One type, one family: nothing is left to add, whatever the seed.
        for (int seed = 0; seed < 20; seed++)
            Assert.Null(Poe2Crafting.Regal(Item(Bow, ItemRarity.Magic, Mod("Dexterity1")), Bow, With(seed, Poe2Crafting.OmenHomogenisingCoronation), 0));
    }

    [Fact]
    public void Catalysing_exaltation_wants_catalyst_quality()
    {
        if (!Ready) return;
        var catalyst = Data.Catalysts.First(x => x.Classes.Contains("Ring"));
        var ring = Item(Ring, ItemRarity.Rare, Mod("Strength1")) with { QualityType = catalyst.Kind };
        Assert.Empty(Used(Poe2Crafting.Exalt(ring, Ring, With(1, Poe2Crafting.OmenCatalysing), 0)));
        var o = Poe2Crafting.Exalt(ring with { Quality = 20 }, Ring, With(1, Poe2Crafting.OmenCatalysing), 0)!;
        Assert.Equal([Poe2Crafting.OmenCatalysing], Used(o));
        Assert.Equal(0, o.Item.Quality);
        Assert.Null(o.Item.QualityType);
    }

    // ---- Benches -----------------------------------------------------------------------------------------------------

    [Fact]
    public void An_amulet_with_room_for_more_keeps_every_instilled_skill()
    {
        if (!Ready) return;
        var recipes = Data.Instilling!.Recipes.Where(r => r.Value != 0).DistinctBy(r => r.Value).Take(5).ToList();
        int Enchants(ItemRecord item) => recipes.Aggregate(item, (i, r) => Poe2Crafting.Instil(i, Amulet, Emotions(r.Key), With(1))!).Mods.Count(m => m.Section == ModSection.Enchant);
        Assert.Equal(1, Enchants(Item(Amulet, ItemRarity.Rare)));
        // "Can have 3 additional Instilled Modifiers".
        var more = ItemWorldPoe2.Uniques.All.SelectMany(u => u.Mods).First(m => m.Id == "UniqueMultipleAnointments1");
        Assert.Equal(4, Enchants(Item(Amulet, ItemRarity.Unique, new ItemMod(ModSection.Explicit, more.Hash, [3]))));
    }

    [Fact]
    public void Three_to_one_wants_three_items_of_one_name_and_none_of_normal_rarity()
    {
        if (!Ready) return;
        ItemRecord? Make(params ItemRecord[] items) => Poe2Crafting.ThreeToOne([.. items.Select(i => (i, Ring))], With(1), id => ItemWorldPoe2.Types.GetValueOrDefault(id), (u, _, _) => u);
        var magic = Item(Ring, ItemRarity.Magic, Mod("Strength1"));
        Assert.NotNull(Make(magic, magic, magic));
        Assert.Null(Make(magic, magic, magic, magic));
        Assert.Null(Make(magic, magic));
        var normal = Item(Ring, ItemRarity.Normal);
        Assert.Null(Make(normal, normal, normal));
        var unique = Item(Ring, ItemRarity.Unique) with { NameWords = [7] };
        Assert.NotNull(Make(unique, unique, unique));
        Assert.Null(Make(unique, unique, unique with { NameWords = [8] }));
    }

    [Fact]
    public void A_forgemark_holds_to_its_level_and_a_bloodmark_to_its_line()
    {
        if (!Ready) return;
        var bow = Item(Bow, ItemRarity.Rare, Four);
        var high = Data.Forgemarks[HighMark];
        var marked = Poe2Crafting.Forgemark(high, bow, Bow, 0, With(1))!;
        var bloody = Poe2Crafting.Forgemark(Data.Forgemarks[Cur + "ConquerorsReforgeKarui"], bow, Bow, 2, With(1))!;
        var made = new HashSet<string>();
        for (int seed = 0; seed < 80; seed++)
        {
            var reforged = Poe2Crafting.Reforge(marked, Bow, With(seed))!;
            var row = Explicits(reforged).Select(Row).Single(r => Four.All(m => m.Hash != r.Hash) || r.Id == "LocalAddedFireDamage1");
            made.Add(row.Id);
            if (row.Level < 50) Assert.False(HasTier(row, 50, 82), row.Id);
            Assert.Contains(Explicits(Poe2Crafting.Reforge(bloody, Bow, With(seed))!), m => Row(m).HasModTag("conquerors_karui_mod"));
        }
        Assert.True(made.Count > 5);
        foreach (int index in new[] { -1, 4 }) Assert.Null(Poe2Crafting.Forgemark(high, bow, Bow, index, With(1)));
        // The Bloodstone of Sevira names a line that no modifier has.
        var jewel = Rolled(Jewel, ItemRarity.Rare, new Random(2));
        int suffix = Explicits(jewel).FindIndex(m => Mods.KindOf(m) == Poe2ModTable.Suffix);
        Assert.NotNull(Poe2Crafting.Forgemark(Data.Forgemarks[Cur + "ConquerorsReforgeJewel"], jewel, Jewel, suffix, With(1)));
        Assert.Null(Poe2Crafting.Forgemark(Data.Forgemarks[Cur + "ConquerorsReforgeVampireJewel"], jewel, Jewel, suffix, With(1)));
    }

    /// <summary>An amulet can have the modifiers of two lines: a Bloodmark gives its own only.</summary>
    [Theory]
    [InlineData("ConquerorsReforgeMaraketh", "conquerors_maraketh_mod")]
    [InlineData("ConquerorsReforgeVampireJewellery", "conquerors_vampire_mod")]
    public void A_bloodmark_gives_a_modifier_of_its_own_line(string mark, string tag)
    {
        if (!Ready) return;
        var marked = Poe2Crafting.Forgemark(Data.Forgemarks[Cur + mark], Item(Amulet, ItemRarity.Rare, Mod("Strength1")), Amulet, 0, With(1))!;
        for (int seed = 0; seed < 60; seed++)
            Assert.True(Row(Explicits(Poe2Crafting.Reforge(marked, Amulet, With(seed))!).Single()).HasModTag(tag));
    }

    [Fact]
    public void A_full_item_with_every_modifier_fractured_refuses_a_bone()
    {
        if (!Ready) return;
        var full = Item(Bow, ItemRarity.Rare, Six);
        Assert.NotNull(Poe2Crafting.Desecrate(Data.AbyssBones[Bone], full, Bow, With(1)));
        Assert.Null(Poe2Crafting.Desecrate(Data.AbyssBones[Bone], full with { FracturedCount = 6 }, Bow, With(1)));
    }

    [Fact]
    public void No_modifier_of_a_kind_that_is_full_is_added()
    {
        if (!Ready) return;
        var prefixes = Item(Bow, ItemRarity.Rare, [.. Six.Where(m => Mods.KindOf(m) == Poe2ModTable.Prefix)]);
        Assert.Equal(3, Explicits(prefixes).Count);
        for (int seed = 0; seed < 20; seed++)
        {
            Assert.Null(Mods.RollAffix(prefixes, Bow, new Random(seed), kind: Poe2ModTable.Prefix));
            Assert.Equal(Poe2ModTable.Suffix, Mods.KindOf(Mods.RollAffix(prefixes, Bow, new Random(seed))!));
        }
    }

    /// <summary>A Forgemark is on the item, but its state would refuse the button: it does not go into the league's bench at all.</summary>
    [Fact]
    public void An_item_the_league_bench_cannot_reforge_does_not_go_in()
    {
        if (!Ready) return;
        var l = new Followed(Poe2Benches.LeagueBenchPath, [Gear(Bow, 0, "LocalAddedFireDamage1", "Dexterity1"), Loose(Cur + "ConquerorsReforgeWeapon", 3)], Poe2Benches.LeagueBenchUnlocked);
        l.Do(Mark(l));
        var marked = l.S.SavedItems.Single(i => i.TypeHash == Bow.Hash);
        foreach (var (item, works) in new[] { (marked, true), (marked with { Craft = new SavedCraft(Corrupted: true) }, false), (marked with { Craft = new SavedCraft(Mirrored: true) }, false),
            (marked with { Unidentified = true }, false) })
        {
            var bench = new Followed(Poe2Benches.LeagueBenchPath, [item], Poe2Benches.LeagueBenchUnlocked);
            bench.Do(Hex($"8121 00 {bench.First:X8} 00 00"), works);
        }
    }

    /// <summary>What a save should not hold does not come in: a jewel in a socket is one and has no sockets of its own.</summary>
    [Fact]
    public void A_saved_jewel_in_a_socket_is_one_jewel_without_sockets()
    {
        if (!Ready) return;
        var host = ItemWorldPoe2.Types.Values.Where(t => Poe2Items.IsBejewelled(t)).OrderBy(t => t.Row).First();
        SavedItem Inner(SavedCraft craft, int stack) => new(Main, 0, 0, Jewel.Hash, stack, Craft: craft);
        var plain = Inner(new(Corrupted: true), 1);
        var odd = Inner(new(Corrupted: true, Sockets: [Jewel.Hash], Jewels: new Dictionary<int, SavedItem> { [0] = plain }), 7);
        var saved = new SavedItem(Main, 0, 0, host.Hash, 1, Craft: new(Sockets: [Jewel.Hash], Jewels: new Dictionary<int, SavedItem> { [0] = odd }));
        var inside = Assert.Single(Assert.Single(ItemWorldPoe2.World([saved]).MainInventory).Item.Sockets).Gem!;
        Assert.True(inside.Corrupted);
        Assert.Equal(1, inside.StackSize);
        Assert.Empty(inside.Sockets);
    }

    /// <summary>In a skill gem's support socket a save may only bring a support, and one of it.</summary>
    [Fact]
    public void A_saved_skill_gem_in_a_support_socket_is_left_out()
    {
        if (!Ready) return;
        var gems = PresetWorldPoe2.Gems.Gems.Where(g => ItemWorldPoe2.Types.Values.Any(t => t.Hash == g.Hash)).ToList();
        var skill = gems.First(g => g.Kind == Poe2Gems.SkillKind && !g.Effect.Is("Meta"));
        var support = gems.First(g => g.Kind == Poe2Gems.SupportKind);
        SavedItem Inner(Poe2Gems.Gem gem) => new(Main, 0, 0, gem.Hash, 3);
        var saved = new SavedItem(Main, 0, 0, skill.Hash, 1, Craft: new(GemSockets: 3, InherentSupports: new Dictionary<int, SavedItem> { [0] = Inner(support), [1] = Inner(skill) }));
        var sockets = Assert.Single(ItemWorldPoe2.World([saved]).MainInventory).Item.Sockets;
        Assert.Equal([support.Hash, null, null], sockets.Select(s => s.Gem?.TypeHash));
        Assert.Equal(1, sockets[0].Gem!.StackSize);
    }

    /// <summary>A Forgemark laid first and an Upgrading one after it, both on prefixes: the upgraded one keeps its family for itself.</summary>
    [Fact]
    public void Of_several_forgemarks_the_upgrading_one_is_made_first()
    {
        if (!Ready) return;
        var item = Item(Bow, ItemRarity.Rare, Four) with { ItemLevel = 35 };
        item = Poe2Crafting.Forgemark(Data.Forgemarks[Cur + "ConquerorsReforgeWeapon"], item, Bow, 0, With(1))!;
        item = Poe2Crafting.Forgemark(Data.Forgemarks[Cur + "ConquerorsReforgeWeaponModTier"], item, Bow, 1, With(1))!;
        for (int seed = 0; seed < 200; seed++)
        {
            var rows = Explicits(Poe2Crafting.Reforge(item, Bow, With(seed))!).Select(Row).ToList();
            Assert.Contains(rows, r => r.Id == "LocalAddedColdDamage2");
            var families = rows.SelectMany(r => r.Families).ToList();
            Assert.Equal(families.Count, families.Distinct().Count());
        }
    }

    /// <summary>The Well's options: of the bone's level, from item level 65 on one of the desecrated pool, no family twice, and the item's
    /// level requirement by the one chosen.</summary>
    [Fact]
    public void The_wells_options_follow_the_bone_and_the_item_level()
    {
        if (!Ready) return;
        var bone = Data.AbyssBones[Bone];
        foreach (int level in new[] { 64, 65, 82 })
            for (int seed = 0; seed < 60; seed++)
            {
                var item = Poe2Crafting.Desecrate(bone, Item(Bow, ItemRarity.Rare, Four) with { ItemLevel = (byte)level }, Bow, With(seed))!.Item;
                int at = Explicits(item).FindIndex(m => Row(m).Id is Poe2Crafting.VeiledPrefix or Poe2Crafting.VeiledSuffix);
                var options = Poe2Crafting.Reveal(item, Bow, Mods, at);
                Assert.Equal(3, options.Count);
                var rows = options.Select(Row).ToList();
                Assert.Equal(level >= 65, rows.Any(r => r.Source == Poe2ModTable.Desecrated));
                Assert.Equal(rows.Sum(r => r.Families.Count), rows.SelectMany(r => r.Families).Distinct().Count());
                Assert.All(rows.Where(r => r.Source == Poe2ModTable.Regular && r.Level < bone.MinimumModLevel), r => Assert.False(HasTier(r, r.Level + 1, level), r.Id));
                var low = Bow with { DropLevel = 1 };                                    // the modifier alone decides
                var taken = Poe2Crafting.Revealed(item, low, Mods, at, options[0])!;
                Assert.Equal(Math.Max(1, Explicits(taken).Max(m => Row(m).Level * 4 / 5)), taken.RequiredLevel);
                Assert.Equal(ItemMod.DesecratedFlag, Explicits(taken)[at].Flags);
                foreach (int bad in new[] { -1, 99 })
                {
                    Assert.Empty(Poe2Crafting.Reveal(item, Bow, Mods, bad));
                    Assert.Null(Poe2Crafting.Revealed(item, Bow, Mods, bad, options[0]));
                }
            }
    }

    [Theory]
    [InlineData(Poe2Crafting.OmenSovereign, "ulaman_mod")]
    [InlineData(Poe2Crafting.OmenLiege, "amanamu_mod")]
    [InlineData(Poe2Crafting.OmenBlackblooded, "kurgal_mod")]
    public void With_a_lichs_omen_every_desecrated_option_is_of_that_lich(string omen, string tag)
    {
        if (!Ready) return;
        int found = 0;
        for (int seed = 0; seed < 40; seed++)
        {
            var o = Poe2Crafting.Desecrate(Data.AbyssBones[Bone], Item(Bow, ItemRarity.Rare, Four), Bow, With(seed, omen))!;
            Assert.Equal([omen], Used(o));
            int at = Explicits(o.Item).FindIndex(m => Row(m).Id is Poe2Crafting.VeiledPrefix or Poe2Crafting.VeiledSuffix);
            foreach (var row in Poe2Crafting.Reveal(o.Item, Bow, Mods, at).Select(Row).Where(r => r.Source == Poe2ModTable.Desecrated))
            {
                Assert.True(row.HasModTag(tag), row.Id);
                found++;
            }
        }
        Assert.True(found > 0);
    }

    // ---- What is saved -----------------------------------------------------------------------------------------------

    static string Json(IEnumerable<SavedItem> items) => System.Text.Json.JsonSerializer.Serialize(items);

    /// <summary>Grasping Mail: "Can roll Ring Modifiers" (its implicit's own tags) and "Catalysts can be applied to this item", beside the armour's
    /// quality; another body armour of its attributes has neither.</summary>
    [Fact]
    public void Grasping_Mail_rolls_ring_modifiers_and_takes_catalysts_beside_its_quality()
    {
        if (!Ready) return;
        Poe2Items.ItemType mail = ItemWorldPoe2.Base("Grasping Mail"), regalia = ItemWorldPoe2.Base("Grand Regalia");
        var body = Poe2ModTable.TagsOf(regalia);
        string[] OfRings(Poe2Items.ItemType type) => [.. Enumerable.Range(0, 60).SelectMany(seed => Explicits(Rolled(type, ItemRarity.Rare, new Random(seed))))
            .Select(Row).Where(m => Poe2ModTable.Weight(m, body) == 0).Select(m => m.Id).Distinct()];
        Assert.Empty(OfRings(regalia));
        var rings = OfRings(mail);
        Assert.True(rings.Length > 10, string.Join(" ", rings));
        Assert.All(rings, id => Assert.True(Poe2ModTable.Weight(Mods.ById(id)!, Poe2ModTable.TagsOf(Ring)) > 0 || Mods.ById(id)!.SpawnWeights.Any(w => w.Tag.StartsWith("genesis_tree", StringComparison.Ordinal))));

        var life = Data.Catalysts.First(x => x.Classes.Contains("Ring") && x.Kind.Tag == "life");
        var other = Data.Catalysts.First(x => x.Classes.Contains("Ring") && x.Kind.Tag != "life");
        Assert.Null(Poe2Crafting.Catalyse(life, Item(regalia, ItemRarity.Rare), regalia, With(1)));
        Assert.Null(Poe2Crafting.Catalyse(Data.Catalysts.First(x => x.Classes.Contains("Jewel")), Item(mail, ItemRarity.Rare, [.. Poe2Items.Create(mail).Mods]), mail, With(1)));
        var plain = Item(mail, ItemRarity.Rare, [.. Poe2Items.Create(mail).Mods, Mod("IncreasedLife5")]) with { Quality = 20 };
        var item = plain;
        for (int n = 0; n < 20; n++) item = Poe2Crafting.Catalyse(life, item, mail, With(1))!;
        Assert.Null(Poe2Crafting.Catalyse(life, item, mail, With(1)));
        Assert.Equal((20, 20, 20), (item.Quality, item.CatalystQuality, item.KindQuality));
        int Life(ItemRecord of) => Poe2ItemProperties.ModValues(of, mail, Mods, ItemWorldPoe2.Uniques).Where(m => m.Id == "base_maximum_life").Sum(m => m.Value);
        Assert.Equal(Life(plain) * 120 / 100, Life(item));
        // Another kind takes the first one's place and leaves the armour's quality; so does the omen that spends it.
        var changed = Poe2Crafting.Catalyse(other, item, mail, With(1))!;
        Assert.Equal((20, 1, other.Hash), (changed.Quality, changed.CatalystQuality, changed.QualityType!.Hash));
        var exalted = Poe2Crafting.Exalt(item, mail, With(1, Poe2Crafting.OmenCatalysing), 0)!.Item;
        Assert.Equal((20, 0, null), (exalted.Quality, exalted.CatalystQuality, exalted.QualityType));
        // The client is told of it when the switch names it; without, the record is to the byte that of the item without a catalyst.
        static string Record(ItemRecord of) => Convert.ToHexString(of.Wire());
        var open = InstanceSessionPoe2.UntriedDefault;
        try
        {
            InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom("-all");
            string bare = Record(plain), ring = Record(Item(Ring, ItemRarity.Rare) with { Quality = 20, QualityType = life.Kind });
            Assert.Equal(bare, Record(item));
            Assert.NotEqual(Record(Item(Ring, ItemRarity.Rare) with { Quality = 20 }), ring);
            Assert.Equal(Life(plain) * 120 / 100, Life(item));
            InstanceSessionPoe2.UntriedDefault = InstanceSessionPoe2.UntriedFrom(InstanceSessionPoe2.CatalystBesideShown);
            Assert.Equal(bare, Record(plain));
            Assert.NotEqual(bare, Record(item));
            Assert.NotEqual(Record(item), Record(item with { CatalystQuality = 10 }));
            Assert.Equal(ring, Record(Item(Ring, ItemRarity.Rare) with { Quality = 20, QualityType = life.Kind }));
        }
        finally { InstanceSessionPoe2.UntriedDefault = open; }
    }

    /// <summary>Each crafted state alone on an otherwise plain item is still there after a new login.</summary>
    [Theory]
    [InlineData("corrupted")]
    [InlineData("mirrored")]
    [InlineData("sanctified")]
    [InlineData("desecrated level")]
    [InlineData("quality type")]
    [InlineData("quality beside")]
    [InlineData("twice")]
    [InlineData("result")]
    [InlineData("foresight")]
    [InlineData("defence")]
    [InlineData("socket")]
    [InlineData("enchantment")]
    [InlineData("fractured")]
    [InlineData("unidentified")]
    public void Each_crafted_state_alone_is_saved(string state)
    {
        if (!Ready) return;
        var enchant = Mods.Mods.First(m => m.Kind == "corrupted");
        SavedCraft? craft = state switch
        {
            "corrupted" => new(Corrupted: true), "mirrored" => new(Mirrored: true), "sanctified" => new(Sanctified: true), "desecrated level" => new(DesecratedMinimumLevel: 40),
            "quality type" => new(QualityType: Data.Catalysts[0].Hash), "quality beside" => new(QualityType: Data.Catalysts[1].Hash, CatalystQuality: 7), "twice" => new(TwiceCorrupted: true), "result" => new(CorruptionResult: 2), "foresight" => new(Foresight: 99),
            "defence" => new(DefenceRoll: 20), "socket" => new(Sockets: [0u]), "enchantment" => new(Enchants: [new(enchant.Hash, [.. enchant.Stats.Select(s => s.Max)])]),
            "fractured" => new(Fractured: 1), _ => null,
        };
        var saved = ItemWorldPoe2.Item(Body, [ItemWorldPoe2.Mod("Strength1")]) with { ItemLevel = 82, Craft = craft, Unidentified = state == "unidentified" };
        var first = ItemWorldPoe2.World([saved]);
        foreach (var s in new[] { first, ItemWorldPoe2.World(first.SavedItems) })
        {
            var item = Assert.Single(s.MainInventory).Item;
            string[] has = [.. new (string Name, bool Is)[]
            {
                ("corrupted", item.Corrupted), ("mirrored", item.Mirrored), ("sanctified", item.Sanctified), ("desecrated level", item.DesecratedMinimumLevel == 40),
                ("quality type", item.QualityType?.Hash == Data.Catalysts[0].Hash), ("quality beside", item.CatalystQuality == 7), ("twice", item.TwiceCorrupted), ("result", item.CorruptionResult == 2), ("foresight", item.Foresight == 99),
                ("defence", item.DefenceBaseRoll == 20), ("socket", item.Sockets.Count == 1), ("enchantment", item.Mods.Any(m => m.Section == ModSection.Enchant)),
                ("fractured", item.FracturedCount == 1), ("unidentified", !item.Identified),
            }.Where(x => x.Is).Select(x => x.Name)];
            Assert.Equal([state], has);
        }
    }

    /// <summary>A session whose save callback is followed: after each message the last save is what the session holds.</summary>
    sealed class Followed
    {
        public readonly InstanceSessionPoe2 S;
        IReadOnlyList<SavedItem> _saved = [];
        double _now = 2;

        public Followed(string? bench, IReadOnlyList<SavedItem> items, params string[] flags)
        {
            S = ItemWorldPoe2.World(items, CharacterClass.Ranger, serverObjects: bench is null ? []
                : Poe2Benches.WithTransitions([Poe2ServerObjects.Of(Poe2Benches.Types.First(t => t.Id == bench), 210, 200)]), flags: flags, random: new Random(1), onItems: i => _saved = i);
            (S.Benches, S.CraftingData, S.BenchRandom) = (true, Data, new Random(1));
            _saved = S.SavedItems;
            if (bench is null) return;
            S.Handle(Hex($"01A5 00 2000C266 0400 FF 08 00001001 000000D2 000000C8"), _now);
            S.Handle(InstanceCombatPoe2Tests.Release, _now);
            S.Tick(_now += 5);
        }

        public uint Bag(uint hash) => S.MainInventory.First(e => e.Item.TypeHash == hash).Id;
        public uint Bag(string id) => Bag(ItemWorldPoe2.Types[id].Hash);
        public uint First => S.MainInventory.OrderBy(e => e.X).First().Id;
        public uint OnBench => S.BenchItems.First().Entry.Id;

        /// <summary>The message: either it changes the items and all of it is saved, or it does nothing.</summary>
        public void Do(byte[] message, bool works = true)
        {
            string before = Json(S.SavedItems);
            Assert.Equal(works, S.Handle(message, _now += 1).Count > 0);
            Assert.Equal(works, before != Json(S.SavedItems));
            Assert.Equal(Json(S.SavedItems), Json(_saved));
        }
    }

    static SavedItem Loose(string id, int x, int count = 1) => new(Main, (byte)x, 0, ItemWorldPoe2.Types[id].Hash, count);
    static SavedItem Gear(Poe2Items.ItemType type, int x, params string[] mods) => ItemWorldPoe2.Item(type, mods.Select(m => ItemWorldPoe2.Mod(m))) with { X = (byte)x, ItemLevel = 82 };
    static SavedItem[] Rings => [Gear(Ring, 0, "Strength1"), Gear(Ring, 1, "Strength1"), Gear(Ring, 2, "Strength1")];
    static SavedItem Veiled(int x) => ItemWorldPoe2.Item(Bow, [ItemWorldPoe2.Mod("LocalAddedFireDamage1"),
        ItemWorldPoe2.Mod(Poe2Crafting.VeiledSuffix, [.. Mods.ById(Poe2Crafting.VeiledSuffix)!.Stats.Select(_ => 0)])]) with { X = (byte)x, ItemLevel = 82 };
    static byte[] Mark(Followed f) => Hex($"809D 00 {Main:X8} {f.Bag(Cur + "ConquerorsReforgeWeapon"):X8} {Main:X8} {f.Bag(Bow.Hash):X8} {0:X8}");

    [Fact]
    public void Every_step_at_the_benches_reaches_the_save()
    {
        if (!Ready) return;
        // The Forgemaster's Bench: three rings in, one out and in again, the button, the result out.
        var f = new Followed(Poe2Benches.ForgemastersBenchPath, Rings, Poe2Benches.VaalHammerUsed);
        for (int i = 0; i < 3; i++) f.Do(Hex($"010A 00 00 01 {f.First:X8}"));
        f.Do(Hex($"010A 00 00 00 {f.OnBench:X8}"));
        f.Do(Hex($"010A 00 00 01 {f.First:X8}"));
        f.Do(Hex($"02CD 00"));
        f.Do(Hex($"010A 00 01 00 {f.OnBench:X8}"));

        // The Well: in, reveal, choose, out.
        var w = new Followed(Poe2Benches.WellOfSoulsPath, [Veiled(0)]);
        w.Do(Hex($"0113 00 {w.First:X8} 01"));
        w.Do(Hex($"0278 00"));
        w.Do(Hex($"027B 00 00"));
        w.Do(Hex($"0113 00 {w.OnBench:X8} 00"));

        // The league's bench: the mark, in, the button, out.
        var l = new Followed(Poe2Benches.LeagueBenchPath, [Gear(Bow, 0, "LocalAddedFireDamage1", "Dexterity1"), Loose(Cur + "ConquerorsReforgeWeapon", 3)], Poe2Benches.LeagueBenchUnlocked);
        l.Do(Mark(l));
        l.Do(Hex($"8121 00 {l.Bag(Bow.Hash):X8} 00 00"));
        l.Do(Hex($"826D 00"));
        l.Do(Hex($"8121 00 {l.OnBench:X8} 00 01"));

        // A currency on itself, then on an item.
        var c = new Followed(null, [Gear(Bow, 0, "LocalAddedFireDamage1"), Loose(Cur + "CurrencyAddModToRare", 3, 2)]);
        uint orb = c.Bag(Cur + "CurrencyAddModToRare");
        c.Do(Hex($"008F 00 {Main:X8} {orb:X8} {Main:X8} {orb:X8}"), works: false);
        c.Do(Hex($"008F 00 {Main:X8} {orb:X8} {Main:X8} {c.Bag(Bow.Hash):X8}"));
    }

    /// <summary>The items stay in a bench that is left; at another bench its messages do nothing.</summary>
    [Fact]
    public void A_benchs_messages_do_nothing_at_another_bench()
    {
        if (!Ready) return;
        var f = new Followed(Poe2Benches.ForgemastersBenchPath, Rings, Poe2Benches.VaalHammerUsed);
        for (int i = 0; i < 3; i++) f.Do(Hex($"010A 00 00 01 {f.First:X8}"));
        var well = new Followed(Poe2Benches.WellOfSoulsPath, f.S.SavedItems, Poe2Benches.VaalHammerUsed);
        Assert.Equal(3, well.S.BenchItems.Count());
        well.Do(Hex($"02CD 00"), works: false);
        well.Do(Hex($"010A 00 00 00 {well.OnBench:X8}"), works: false);

        var l = new Followed(Poe2Benches.LeagueBenchPath, [Gear(Bow, 0, "LocalAddedFireDamage1", "Dexterity1"), Loose(Cur + "ConquerorsReforgeWeapon", 3)], Poe2Benches.LeagueBenchUnlocked);
        l.Do(Mark(l));
        l.Do(Hex($"8121 00 {l.Bag(Bow.Hash):X8} 00 00"));
        new Followed(Poe2Benches.WellOfSoulsPath, l.S.SavedItems).Do(Hex($"826D 00"), works: false);
    }

    [Fact]
    public void An_item_taken_out_of_the_well_takes_its_options_along()
    {
        if (!Ready) return;
        var w = new Followed(Poe2Benches.WellOfSoulsPath, [Veiled(0), Veiled(3)]);
        w.Do(Hex($"0113 00 {w.First:X8} 01"));
        w.Do(Hex($"0278 00"));
        Assert.Equal(3, w.S.RevealOptions.Count);
        Assert.All(w.S.RevealOptions, o => Assert.Equal(ItemMod.DesecratedFlag, o.Flags));
        w.Do(Hex($"0113 00 {w.OnBench:X8} 00"));
        Assert.Empty(w.S.RevealOptions);
        w.Do(Hex($"0113 00 {w.First:X8} 01"));
        w.Do(Hex($"027B 00 00"), works: false);
    }

    [Fact]
    public void A_worn_item_takes_no_forgemark_and_a_locked_bench_does_not_open()
    {
        if (!Ready) return;
        uint row = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row);
        var worn = new Followed(null, [Gear(Bow, 0, "LocalAddedFireDamage1") with { InventoryId = row }, Loose(Cur + "ConquerorsReforgeWeapon", 3)]);
        worn.Do(Hex($"809D 00 {Main:X8} {worn.Bag(Cur + "ConquerorsReforgeWeapon"):X8} {row:X8} {worn.S.Worn[Poe2Equipment.Weapon1Row].Single().Id:X8} {0:X8}"), works: false);
        foreach (string bench in new[] { Poe2Benches.ForgemastersBenchPath, Poe2Benches.LeagueBenchPath, Poe2Benches.SalvageBenchPath })
        {
            var locked = new Followed(bench, []);
            Assert.Equal(0, locked.S.BenchUi);
            Assert.False(locked.S.SalvageBenchOpen);
        }
    }

    [Fact]
    public void With_a_full_bag_the_Mirror_of_Kalandra_refuses_and_stays()
    {
        if (!Ready) return;
        string mirror = Cur + "CurrencyDuplicate";
        var full = new List<SavedItem> { Gear(Bow, 0, "LocalAddedFireDamage1") };
        for (int x = 0; x < 12; x++)
            for (int y = 0; y < 5; y++)
                if (x >= Bow.Width || y >= Bow.Height)
                    full.Add(new(Main, (byte)x, (byte)y, ItemWorldPoe2.Types[full.Count == 1 ? mirror : Cur + "CurrencyModValues"].Hash, 1));
        var f = new Followed(null, full);
        Assert.Equal(full.Count, f.S.MainInventory.Count());
        f.Do(Hex($"008F 00 {Main:X8} {f.Bag(mirror):X8} {Main:X8} {f.Bag(Bow.Hash):X8}"), works: false);
        // With room it copies.
        var room = new Followed(null, [full[0], Loose(mirror, 5)]);
        room.Do(Hex($"008F 00 {Main:X8} {room.Bag(mirror):X8} {Main:X8} {room.Bag(Bow.Hash):X8}"));
        Assert.Equal(1, room.S.MainInventory.Count(e => e.Item.Mirrored));
    }
}
