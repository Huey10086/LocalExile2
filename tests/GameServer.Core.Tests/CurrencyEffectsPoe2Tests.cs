using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using ItemRecord = GameServer.Core.Protocol.Instance.Item;

namespace GameServer.Core.Tests;

/// <summary>What the currencies refuse, one state at a time, their minimum levels, the omens that bend them and the Vaal Orb on a
/// waystone, on the real 1.0 tables. Each was found by taking the effect out of the server and seeing no test fail; the other steps
/// of crafting are in CraftingEffectsPoe2Tests.</summary>
[Collection(SharedState.Name)]
public class CurrencyEffectsPoe2Tests : SharedState
{
    const string Cur = "Metadata/Items/Currency/";
    static readonly Lazy<Poe2CraftingData> Loaded = new(() => Poe2CraftingData.Load(PresetWorldPoe2.Table("crafting.json")));
    static bool Ready => ItemWorldPoe2.Ready && Loaded.Value.Tiered.Count > 0;
    static Poe2CraftingData Data => Loaded.Value;
    static Poe2ModTable Mods => ItemWorldPoe2.Mods;

    public CurrencyEffectsPoe2Tests() { if (ItemWorldPoe2.Ready) Poe2Uniques.Current = ItemWorldPoe2.Uniques; }

    static Poe2Crafting.Context With(int seed, params string[] omens) => new(Mods, new Random(seed))
    {
        Data = Data, Omens = [.. omens.Select(o => Cur + o)], TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id), Uniques = ItemWorldPoe2.Uniques,
        TypeByHash = hash => ItemWorldPoe2.Types.Values.FirstOrDefault(t => t.Hash == hash), GemLevel = _ => (10, 20),
    };

    static ItemMod Mod(string id) => new(ModSection.Explicit, Mods.ById(id)!.Hash, [.. Mods.ById(id)!.Stats.Select(s => s.Max)]);
    static ItemRecord Item(Poe2Items.ItemType type, ItemRarity rarity, params ItemMod[] mods) =>
        Poe2Items.Create(type) with { ItemLevel = 82, Rarity = rarity, Mods = [.. mods], NameWords = rarity == ItemRarity.Rare ? [1, 2] : [] };
    static List<ItemMod> Explicits(ItemRecord item) => [.. item.Mods.Where(m => m.Section == ModSection.Explicit)];
    static string Text(ItemMod m) => $"{m.Section} {m.Hash} {string.Join(',', m.Values)}";
    static int Of(ItemRecord item, string kind) => Explicits(item).Count(m => Mods.KindOf(m) == kind);

    static Poe2Items.ItemType Bow => ItemWorldPoe2.Plain("Bow");
    static Poe2Items.ItemType Body => ItemWorldPoe2.Plain("Body Armour");
    static Poe2Items.ItemType Gem => ItemWorldPoe2.Types["Metadata/Items/Gems/SkillGemIceNova"];
    static Poe2Items.ItemType Waystone(int tier) => ItemWorldPoe2.Types["Metadata/Items/Maps/MapKeyTier" + tier];
    static ItemMod[] Two => [Mod("LocalAddedFireDamage1"), Mod("Dexterity1")];
    static ItemMod[] Four => [Mod("LocalAddedFireDamage1"), Mod("LocalAddedColdDamage1"), Mod("Dexterity1"), Mod("LocalIncreasedAttackSpeed1")];

    static ItemRecord In(ItemRecord item, string state) => state switch
    {
        "" => item, "twice" => item with { TwiceCorrupted = true }, "not corrupted" => item with { Corrupted = false }, "corrupted" => item with { Corrupted = true },
        "all fractured" => item with { FracturedCount = (byte)Explicits(item).Count }, "rare" => item with { Rarity = ItemRarity.Rare }, "magic" => item with { Rarity = ItemRarity.Magic },
        "unidentified" => item with { Identified = false }, "supports" => item with { Sockets = [new(Poe2Items.SupportSocketColour, Poe2Items.Create(Gem))] },
        "gem" => item with { Components = [.. item.Components, "SkillGem"] }, "Vaal Unique" => item with { Mods = [new(ModSection.Explicit, Data.VaalUniqueMods.First(), [1])] },
        "worn" or "another class" => item,
        _ => item with { Components = [.. item.Components.Where(c => c != state)] },
    };

    // The first corruption enchantment with an upgrade that a body armour can have.
    static ItemMod Enchant
    {
        get
        {
            var row = Mods.Mods.First(m => m.Source == Poe2ModTable.CorruptedPool && Poe2ModTable.Weight(m, [.. Body.Tags!]) > 0
                && Poe2Crafting.UpgradeOf(Mods, new(ModSection.Enchant, m.Hash, [1])) is not null);
            return new(ModSection.Enchant, row.Hash, [.. row.Stats.Select(s => s.Max)]);
        }
    }

    // Whether any of forty draws changes or destroys the item: an outcome that a draw decides may refuse on its own.
    static bool Works(string orb, string state)
    {
        var corrupted = Item(Body, ItemRarity.Rare, Mod("Strength1")) with { Corrupted = true };
        var rune = Data.SoulCores.First(s => s.Type == "Rune" && !s.Bound && ItemWorldPoe2.Types.ContainsKey(s.Id));
        var (type, item) = orb switch
        {
            Poe2Crafting.ArchitectsOrb => (Body, corrupted),
            Poe2Crafting.CrystallisedCorruption => (Gem, Poe2Items.Create(Gem) with { Corrupted = true, Sockets = [new(Poe2Items.SupportSocketColour)] }),
            Poe2Crafting.OrbOfExtraction => (Body, corrupted with { Sockets = [new(Poe2Crafting.AugmentSocketColour, Poe2Items.Create(ItemWorldPoe2.Types[rune.Id]))] }),
            Poe2Crafting.SacrificeArmour => (Body, corrupted with { Mods = [Enchant, .. corrupted.Mods] }),
            Poe2Crafting.VaalCultivationOrb => (Body, Item(Body, ItemRarity.Unique)),
            Poe2Crafting.AncientInfuser when ItemWorldPoe2.Types[Data.Tablets.First()] is var t => (t, Item(t, ItemRarity.Magic)),
            Poe2Crafting.OrbOfChance => (Body, Item(Body, ItemRarity.Normal)),
            _ => throw new ArgumentException(orb),
        };
        if (state == "another class") type = type with { ClassName = "None" };
        return Enumerable.Range(0, 40).Any(seed => Poe2Crafting.Apply(orb, In(item, state), type, With(seed) with
        {
            Worn = state == "worn", Unique = (_, _) => Item(Body, ItemRarity.Unique), UniqueOfClass = (_, _, _) => Item(Body, ItemRarity.Unique),
        }) is not null);
    }

    [Theory]
    [InlineData(Poe2Crafting.ArchitectsOrb, "Mods|twice|not corrupted|unidentified|worn")]
    [InlineData(Poe2Crafting.CrystallisedCorruption, "SkillGem|Sockets|twice|not corrupted|supports|worn")]
    [InlineData(Poe2Crafting.OrbOfExtraction, "Mods|gem|unidentified|worn")]
    [InlineData(Poe2Crafting.SacrificeArmour, "Armour|magic|not corrupted|all fractured|unidentified|worn")]
    [InlineData(Poe2Crafting.VaalCultivationOrb, "rare|corrupted|Vaal Unique|another class|unidentified|worn")]
    [InlineData(Poe2Crafting.AncientInfuser, "corrupted|another class|unidentified|worn")]
    [InlineData(Poe2Crafting.OrbOfChance, "magic|rare|unidentified|another class")]
    public void Each_state_refuses_the_currency_on_its_own(string orb, string states)
    {
        if (!Ready) return;
        Assert.True(Works(orb, ""), orb);
        foreach (string state in states.Split('|')) Assert.False(Works(orb, state), $"{orb} on {state}");
    }

    [Fact]
    public void An_architects_orb_leaves_a_flask_alone_and_an_infuser_wants_another_tablet_to_make()
    {
        if (!Ready) return;
        var flask = ItemWorldPoe2.Types.Values.First(t => Poe2ModTable.DomainOf(t) == Poe2ModTable.FlaskDomain && t.Components.Contains("Mods"));
        for (int seed = 0; seed < 20; seed++)
            Assert.Null(Poe2Crafting.Apply(Poe2Crafting.ArchitectsOrb, Item(flask, ItemRarity.Magic) with { Corrupted = true }, flask, With(seed)));
        var tablet = ItemWorldPoe2.Types[Data.Tablets.First()];
        var only = new Poe2CraftingData(Data.Tiered, [], []) { Tablets = [tablet.Id] };
        int refused = 0;
        for (int seed = 0; seed < 40; seed++)
            if (Poe2Crafting.Apply(Poe2Crafting.AncientInfuser, Item(tablet, ItemRarity.Magic), tablet, With(seed) with { Data = only }) is not { } o) refused++;
            else Assert.Equal(tablet.Hash, o.Item.TypeHash);
        Assert.True(refused > 0);
    }

    // The client refuses an item below the orb's own minimum modifier level, and every tiered orb has one.
    [Fact]
    public void Each_greater_and_perfect_orb_wants_its_item_level()
    {
        if (!Ready) return;
        Assert.All(Data.Tiered, t =>
        {
            Assert.True(t.Value > 1);
            var item = Item(Bow, ItemRarity.Rare, Four);
            Assert.NotNull(Poe2Crafting.Refusal(t.Key, item with { ItemLevel = (byte)(t.Value - 1) }, With(1)));
            Assert.Null(Poe2Crafting.Refusal(t.Key, item with { ItemLevel = (byte)t.Value }, With(1)));
        });
        foreach (string family in new[] { "UpgradeToMagic", "AddModToMagic", "UpgradeMagicToRare", "AddModToRare", "RerollRare" })
            Assert.True(Data.Tiered[$"{Cur}Currency{family}2"] < Data.Tiered[$"{Cur}Currency{family}3"], family);
    }

    // What the omen says of the modifier that goes or comes: with it always that kind, without it both.
    [Theory]
    [InlineData(Poe2Crafting.RegalOrb, Poe2Crafting.OmenSinistralCoronation, Poe2ModTable.Prefix)]
    [InlineData(Poe2Crafting.RegalOrb, Poe2Crafting.OmenDextralCoronation, Poe2ModTable.Suffix)]
    [InlineData(Poe2Crafting.ExaltedOrb, Poe2Crafting.OmenSinistralExaltation, Poe2ModTable.Prefix)]
    [InlineData(Poe2Crafting.ExaltedOrb, Poe2Crafting.OmenDextralExaltation, Poe2ModTable.Suffix)]
    [InlineData(Poe2Crafting.OrbOfAnnulment, Poe2Crafting.OmenSinistralAnnulment, Poe2ModTable.Prefix)]
    [InlineData(Poe2Crafting.OrbOfAnnulment, Poe2Crafting.OmenDextralAnnulment, Poe2ModTable.Suffix)]
    [InlineData(Poe2Crafting.ChaosOrb, Poe2Crafting.OmenSinistralErasure, Poe2ModTable.Prefix)]
    [InlineData(Poe2Crafting.ChaosOrb, Poe2Crafting.OmenDextralErasure, Poe2ModTable.Suffix)]
    public void An_omen_picks_the_kind_and_is_used_up(string orb, string omen, string kind)
    {
        if (!Ready) return;
        bool takes = orb is Poe2Crafting.OrbOfAnnulment or Poe2Crafting.ChaosOrb;
        var item = orb == Poe2Crafting.RegalOrb ? Item(Bow, ItemRarity.Magic, Two) : Item(Bow, ItemRarity.Rare, Four);
        var before = Explicits(item).Select(Text).ToHashSet();
        var plain = new HashSet<string>();
        for (int seed = 0; seed < 40; seed++)
        {
            HashSet<string> Kinds(Poe2Crafting.Outcome o)
            {
                var after = Explicits(o.Item).Select(Text).ToHashSet();
                return [.. (takes ? Explicits(item).Where(m => !after.Contains(Text(m))) : Explicits(o.Item).Where(m => !before.Contains(Text(m)))).Select(m => Mods.KindOf(m)!)];
            }
            var with = Poe2Crafting.Apply(orb, item, Bow, With(seed, omen))!;
            Assert.Equal([omen], with.OmensUsed!);
            Assert.Equal([kind], Kinds(with));
            plain.UnionWith(Kinds(Poe2Crafting.Apply(orb, item, Bow, With(seed))!));
        }
        Assert.Equal(2, plain.Count);
    }

    [Fact]
    public void A_crystallisation_omen_picks_what_a_perfect_essence_removes()
    {
        if (!Ready) return;
        var essence = Data.EssenceOf(Cur + "CurrencyPerfectEssenceLife")!;
        string kind = Mods.ById(essence.Mods.First(m => m.Classes.Contains("Body Armour")).Mod!)!.Kind;
        var pool = Mods.Mods.Where(m => m.Source == Poe2ModTable.Regular && m.Domain == 1 && m.Level <= 82 && Poe2ModTable.Weight(m, [.. Body.Tags!]) > 0
            && m.Stats.All(s => !s.Id.Contains("life", StringComparison.Ordinal))).ToList();
        ItemMod[] Of(string of, int count)
        {
            var got = new List<Poe2ModTable.Mod>();
            foreach (var m in pool.Where(m => m.Kind == of))
                if (got.Count < count && !got.Any(g => g.Families.Any(m.Families.Contains))) got.Add(m);
            return [.. got.Select(m => Mod(m.Id))];
        }
        var item = Item(Body, ItemRarity.Rare, [.. Of(Poe2ModTable.Prefix, 2), .. Of(Poe2ModTable.Suffix, 2)]);
        for (int seed = 0; seed < 20; seed++)
            foreach (var (omen, only) in new[] { (Poe2Crafting.OmenSinistralCrystallisation, Poe2ModTable.Prefix), (Poe2Crafting.OmenDextralCrystallisation, Poe2ModTable.Suffix) })
            {
                var made = Poe2Crafting.Essence(essence, item, Body, With(seed, omen))!;
                Assert.Equal([omen], made.OmensUsed!);
                Assert.Equal(2 - (only == Poe2ModTable.Prefix ? 1 : 0) + (kind == Poe2ModTable.Prefix ? 1 : 0), Explicits(made.Item).Count(m => Mods.KindOf(m) == Poe2ModTable.Prefix));
                Assert.Equal(4, Explicits(made.Item).Count);
            }
        // Its own kind is full and the omen takes only the other: there is no room for it.
        string other = kind == Poe2ModTable.Prefix ? Poe2ModTable.Suffix : Poe2ModTable.Prefix;
        var full = Item(Body, ItemRarity.Rare, [.. Of(kind, 3), .. Of(other, 1)]);
        Assert.NotNull(Poe2Crafting.Essence(essence, full, Body, With(1)));
        Assert.Null(Poe2Crafting.Essence(essence, full, Body, With(1, kind == Poe2ModTable.Prefix ? Poe2Crafting.OmenDextralCrystallisation : Poe2Crafting.OmenSinistralCrystallisation)));
    }

    // Greater Exaltation with Homogenising Exaltation: both modifiers must be of a type on the item, or nothing happens.
    [Fact]
    public void Two_homogenised_modifiers_or_none()
    {
        if (!Ready) return;
        static Poe2ModTable.Mod Row(string id, ushort hash, string kind, string tag) =>
            new(id, hash, id, kind, 1, hash, [id], [new("stat_" + id, 1, 1)], [("default", 1)], ModTags: [tag]);
        Poe2ModTable.Mod have = Row("a", 1, Poe2ModTable.Prefix, "life"), same = Row("b", 2, Poe2ModTable.Suffix, "life"), third = Row("c", 3, Poe2ModTable.Prefix, "life"), other = Row("d", 4, Poe2ModTable.Prefix, "mana");
        var item = Item(Bow, ItemRarity.Rare, new ItemMod(ModSection.Explicit, 1, [1]));
        Poe2Crafting.Outcome? Exalt(int seed, Poe2ModTable.Mod[] rows, params string[] omens) => Poe2Crafting.Exalt(item, Bow, With(seed, omens) with { Mods = new([have, .. rows]) }, 0);
        for (int seed = 0; seed < 20; seed++)
        {
            Assert.Equal(3, Explicits(Exalt(seed, [same, other], Poe2Crafting.OmenGreaterExaltation)!.Item).Count);
            Assert.Null(Exalt(seed, [same, other], Poe2Crafting.OmenGreaterExaltation, Poe2Crafting.OmenHomogenisingExaltation));
            var both = Exalt(seed, [same, third, other], Poe2Crafting.OmenGreaterExaltation, Poe2Crafting.OmenHomogenisingExaltation)!;
            Assert.Equal([1, 2, 3], Explicits(both.Item).Select(m => (int)m.Hash).Order());
            Assert.Equal(new[] { Poe2Crafting.OmenGreaterExaltation, Poe2Crafting.OmenHomogenisingExaltation }.Order(), both.OmensUsed!.Order());
        }
    }

    static ItemRecord Rare(Poe2Items.ItemType type, int count, Random random)
    {
        while (true)
            if (Poe2Currency.RollDropRarity(Item(type, ItemRarity.Normal), type, Mods, random, 0, ItemRarity.Rare, ItemRarity.Rare) is var item && Explicits(item).Count == count)
                return item with { Identified = true };
    }

    [Theory]
    [InlineData(Poe2Crafting.OmenChaoticRarity, "map_item_rarity")]
    [InlineData(Poe2Crafting.OmenChaoticQuantity, "map_pack_size")]
    [InlineData(Poe2Crafting.OmenChaoticMonsters, "map_monster_rarity")]
    [InlineData(Poe2Crafting.OmenChaoticEffectiveness, "map_monster_potency")]
    public void A_chaotic_omen_rerolls_a_waystone_without_what_it_names(string omen, string tag)
    {
        if (!Ready) return;
        var type = Waystone(10);
        bool Has(ItemRecord i) => Explicits(i).Any(m => Mods.ByHash(m.Hash)!.HasModTag(tag));
        int without = 0;
        for (int seed = 0; seed < 40; seed++)
        {
            var item = Rare(type, 6, new Random(seed));
            var o = Poe2Crafting.Apply(Poe2Crafting.ChaosOrb, item, type, With(seed, omen))!;
            Assert.Equal([omen], o.OmensUsed!);
            Assert.False(Has(o.Item));
            foreach (string kind in new[] { Poe2ModTable.Prefix, Poe2ModTable.Suffix }) Assert.Equal(Of(item, kind), Of(o.Item, kind));
            if (Has(item)) without++;
            // A plain Chaos Orb changes one modifier; the omen waits when the item is no waystone.
            Assert.True(Explicits(Poe2Crafting.Apply(Poe2Crafting.ChaosOrb, item, type, With(seed))!.Item).Count(m => Explicits(item).Any(b => Text(b) == Text(m))) >= 5);
            Assert.Null(Poe2Crafting.Apply(Poe2Crafting.ChaosOrb, Item(Bow, ItemRarity.Rare, Four), Bow, With(seed, omen))!.OmensUsed);
        }
        Assert.True(without > 0);
    }

    // "+1 Tier/-1 Tier (Min 1, max 16)"; "0 to 4" more modifiers, eight at most; a waystone corrupted once takes nothing more.
    [Theory]
    [InlineData(1, new[] { 1, 2 })]
    [InlineData(10, new[] { 9, 11 })]
    [InlineData(16, new[] { 15, 16 })]
    public void A_vaal_orb_moves_a_waystone_one_tier_or_adds_up_to_four_modifiers(int tier, int[] tiers)
    {
        if (!Ready) return;
        var type = Waystone(tier);
        HashSet<int> seen = [], fromFour = [], fromSix = [];
        for (int seed = 0; seed < 400; seed++)
        {
            var item = Rare(type, seed % 2 == 0 ? 4 : 6, new Random(seed));
            var made = Poe2Crafting.Corrupt(item, type, With(seed), out var what)!.Item;
            Assert.True(made.Corrupted);
            if (what == Poe2Crafting.CorruptionOutcome.WaystoneTier)
            {
                int now = ItemWorldPoe2.Types.Values.First(t => t.Hash == made.TypeHash).WaystoneTier!.Value;
                seen.Add(now);
                Assert.Equal(Explicits(item).Count, Explicits(made).Count);
                Assert.Equal(Waystone(now).VisualIdentity, made.VisualIdentity);
                if (now == tier) Assert.Equal(Explicits(item).Select(Text), Explicits(made).Select(Text));   // at the end of the tiers nothing changes
            }
            else Assert.Equal(type.Hash, made.TypeHash);
            if (what == Poe2Crafting.CorruptionOutcome.OneKind)
            {
                string kind = Mods.KindOf(Explicits(made)[0])!;
                Assert.All(Explicits(made), m => Assert.Equal(kind, Mods.KindOf(m)));
                Assert.Empty(Explicits(item).Where(m => Mods.KindOf(m) == kind).Select(Text).Except(Explicits(made).Select(Text)));   // those of the kind stay
            }
            if (what == Poe2Crafting.CorruptionOutcome.MoreMods)
            {
                (seed % 2 == 0 ? fromFour : fromSix).Add(Explicits(made).Count);
                Assert.Empty(Explicits(item).Select(Text).Except(Explicits(made).Select(Text)));
            }
            Assert.Null(Poe2Crafting.Apply(Poe2Crafting.VaalOrb, made, type, With(seed)));
        }
        Assert.Equal(tiers, seen.Order());
        Assert.Equal([4, 5, 6, 7, 8], fromFour.Order());
        Assert.Equal([6, 7, 8], fromSix.Order());
    }

    // A currency that is taken and leaves the item as it was would pass a test that only looks at the answer.
    [Fact]
    public void Each_tiered_orb_adds_one_modifier_not_below_its_level()
    {
        if (!Ready) return;
        // A higher tier of the row's line that the bow can have at item level 82.
        bool HasTier(Poe2ModTable.Mod row, int from) => Mods.Mods.Any(m => m.Source == row.Source && m.Domain == row.Domain && m.Kind == row.Kind && m.Type == row.Type
            && m.Level >= from && m.Level <= 82 && Poe2ModTable.Weight(m, [.. Bow.Tags!]) > 0);
        foreach (var (family, item, count) in new[]
        {
            ("UpgradeToMagic", Item(Bow, ItemRarity.Normal), 1), ("AddModToMagic", Item(Bow, ItemRarity.Magic, Two[0]), 2),
            ("UpgradeMagicToRare", Item(Bow, ItemRarity.Magic, Two), 3), ("AddModToRare", Item(Bow, ItemRarity.Rare, Four), 5), ("RerollRare", Item(Bow, ItemRarity.Rare, Four), 4),
        })
            foreach (string tier in new[] { "2", "3" })
                for (int seed = 0; seed < 40; seed++)
                {
                    string id = $"{Cur}Currency{family}{tier}";
                    var made = Explicits(Poe2Crafting.Apply(id, item, Bow, With(seed))!.Item);
                    Assert.Equal(count, made.Count);
                    var before = Explicits(item).Select(Text).ToHashSet();
                    var row = Mods.ByHash(Assert.Single(made, m => !before.Contains(Text(m))).Hash)!;
                    Assert.True(row.Level >= Data.Tiered[id] || !HasTier(row, Data.Tiered[id]), $"{id}: {row.Id} of level {row.Level}");
                }
    }

    [Fact]
    public void Each_catalyst_bone_and_augment_leaves_its_mark()
    {
        if (!Ready) return;
        Poe2Items.ItemType Of(string klass) => klass.Contains("Jewel", StringComparison.Ordinal)
            ? ItemWorldPoe2.Types.Values.Where(t => t.ClassName == klass && t.Components.Contains("Mods")).OrderBy(t => t.Row).First() : ItemWorldPoe2.Plain(klass);
        Assert.NotEmpty(Data.Catalysts);
        foreach (var catalyst in Data.Catalysts)
        {
            var type = Of(catalyst.Classes[0]);
            var made = Poe2Crafting.Apply(catalyst.Id, Item(type, ItemRarity.Rare), type, With(1))!.Item;
            Assert.Equal((catalyst.Hash, (byte)1), (made.QualityType!.Hash, made.Quality));      // item level 82: one
        }
        Assert.NotEmpty(Data.AbyssBones);
        foreach (var bone in Data.AbyssBones.Values)
            foreach (string klass in bone.Classes.Where(k => ItemWorldPoe2.Types.Values.Any(t => t.ClassName == k && t.Components.Contains("Mods"))))
            {
                var type = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == klass && t.Components.Contains("Mods")).OrderBy(t => t.Row).First();
                var item = Item(type, ItemRarity.Rare) with { ItemLevel = (byte)(bone.MaximumItemLevel > 0 ? bone.MaximumItemLevel : 82) };
                var made = Poe2Crafting.Apply(bone.Id, item, type, With(1))!.Item;
                Assert.Contains(Mods.ByHash(Assert.Single(Explicits(made)).Hash)!.Id, new[] { Poe2Crafting.VeiledPrefix, Poe2Crafting.VeiledSuffix });
                Assert.Equal(bone.MinimumModLevel, made.DesecratedMinimumLevel);
                if (bone.MaximumItemLevel > 0) Assert.Null(Poe2Crafting.Apply(bone.Id, item with { ItemLevel = (byte)(bone.MaximumItemLevel + 1) }, type, With(1)));
            }
        int held = 0;
        foreach (var core in Data.SoulCores.Where(c => ItemWorldPoe2.Types.ContainsKey(c.Id)))
            foreach (var type in new[] { Bow, Body, ItemWorldPoe2.Plain("Wand"), ItemWorldPoe2.Plain("Helmet"), ItemWorldPoe2.Plain("Gloves"), ItemWorldPoe2.Plain("Boots") })
                if (Poe2Crafting.Apply(core.Id, Item(type, ItemRarity.Rare) with { Sockets = [new(Poe2Crafting.AugmentSocketColour)] }, type, With(1)) is { } o)
                {
                    held++;
                    Assert.Equal(ItemWorldPoe2.Types[core.Id].Hash, Assert.Single(o.Item.Sockets, s => s.Colour == Poe2Crafting.AugmentSocketColour).Gem!.TypeHash);
                }
        Assert.True(held > 0);
    }

    // Each infuser on its own kind of item at 20 %, and on no other's.
    [Theory]
    [InlineData(Poe2Crafting.ArmourersInfuser, "Body Armour", "Bow")]
    [InlineData(Poe2Crafting.BlacksmithsInfuser, "Bow", "Wand")]
    [InlineData(Poe2Crafting.ArcanistsInfuser, "Wand", "Bow")]
    [InlineData(Poe2Crafting.CatalysingInfuser, "Ring", "Belt")]
    public void Each_infuser_has_its_own_kind_of_item(string orb, string klass, string other)
    {
        if (!Ready) return;
        var catalyst = Data.Catalysts.First(c => c.Classes.Contains("Ring"));
        Poe2Crafting.Outcome? Use(string on, int seed) => Poe2Crafting.Apply(orb, Item(ItemWorldPoe2.Plain(on), ItemRarity.Rare) with
            { Quality = 20, QualityType = on == "Ring" ? catalyst.Kind : null }, ItemWorldPoe2.Plain(on), With(seed));
        for (int seed = 0; seed < 20; seed++)
        {
            var made = Use(klass, seed)!.Item;
            Assert.True(made.Corrupted ? made.Quality == 20 : made.Quality is 21 or 22);
            Assert.Null(Use(other, seed));
        }
    }

    [Fact]
    public void A_blessed_orb_rolls_the_implicit()
    {
        if (!Ready) return;
        var type = ItemWorldPoe2.Types.Values.First(t => t.ClassName == "Ring" && t.Implicits is [{ Stats: [var s] }] && s.Max - s.Min is > 2 and < 12);
        var row = type.Implicits![0];
        var item = Item(type, ItemRarity.Rare, new ItemMod(ModSection.Implicit, row.Hash, [row.Stats[0].Min]));
        Assert.True(Enumerable.Range(0, 40).Select(seed => Poe2Crafting.Apply(Poe2Crafting.BlessedOrb, item, type, With(seed))!.Item.Mods.Single().Values[0]).Distinct().Count() > 2);
    }

    [Theory]
    [InlineData(Poe2Crafting.LesserJewellersOrb, 3)]
    [InlineData(Poe2Crafting.GreaterJewellersOrb, 4)]
    [InlineData(Poe2Crafting.PerfectJewellersOrb, 5)]
    public void A_jewellers_orb_sets_its_number_of_sockets(string orb, int sockets)
    {
        if (!Ready) return;
        ItemRecord With(int count) => Poe2Items.Create(Gem) with { ItemLevel = 82, Sockets = [.. Enumerable.Repeat(new ItemSocket(Poe2Items.SupportSocketColour), count)] };
        Assert.Equal(sockets, Poe2Crafting.Apply(orb, With(2), Gem, CurrencyEffectsPoe2Tests.With(1))!.Item.Sockets.Count);
        Assert.Null(Poe2Crafting.Apply(orb, With(sockets), Gem, CurrencyEffectsPoe2Tests.With(1)));
    }

    // Another core of the same tier, an Ancient one (the highest), one more or none.
    [Fact]
    public void A_core_destabiliser_keeps_to_the_cores_tier()
    {
        if (!Ready) return;
        var cores = Data.SoulCores.Where(s => s.Type == "SoulCore" && ItemWorldPoe2.Types.ContainsKey(s.Id)).ToList();
        int ancient = cores.Max(s => s.Level);
        var core = cores.First(s => s.Level > 0 && s.Level < ancient && cores.Count(o => o.Level == s.Level) > 1);
        var type = ItemWorldPoe2.Types[core.Id];
        var levels = new HashSet<int>();
        for (int seed = 0; seed < 100; seed++)
            foreach (var made in Poe2Crafting.Apply(Poe2Crafting.CoreDestabiliser, Poe2Items.Create(type), type, With(seed))!.Returned ?? [])
                levels.Add(cores.Single(s => ItemWorldPoe2.Types[s.Id].Hash == made.TypeHash).Level);
        Assert.Equal([core.Level, ancient], levels.Order());
    }

    // "a 50/50 chance to destroy the gem", else a second outcome that is not the first one again, and no third time.
    [Fact]
    public void A_crystallised_corruption_destroys_a_gem_or_corrupts_it_a_second_time()
    {
        if (!Ready) return;
        var gem = Poe2Items.Create(Gem) with { Corrupted = true, CorruptionResult = (byte)Poe2Crafting.CorruptionOutcome.None, Quality = 10,
            Sockets = [new(Poe2Items.SupportSocketColour), new(Poe2Items.SupportSocketColour)] };
        int gone = 0, changed = 0;
        for (int seed = 0; seed < 400; seed++)
        {
            var o = Poe2Crafting.Apply(Poe2Crafting.CrystallisedCorruption, gem, Gem, With(seed))!;
            if (o.Kind == Poe2Crafting.OutcomeKind.Destroyed) { gone++; continue; }
            Assert.True(o.Item.Corrupted && o.Item.TwiceCorrupted);
            if ((o.Item.GemLevelBonus, o.Item.Sockets.Count, o.Item.Quality) != (gem.GemLevelBonus, gem.Sockets.Count, gem.Quality)) changed++;
        }
        Assert.InRange(gone, 160, 240);                                                 // 200 of 400, four standard deviations
        Assert.True(changed > 100);
    }

    [Theory]
    [InlineData(Poe2Crafting.SacrificeWeapon, "Bow")]
    [InlineData(Poe2Crafting.SacrificeWeapon, "Wand")]
    [InlineData(Poe2Crafting.SacrificeWeapon, "Quiver")]
    [InlineData(Poe2Crafting.SacrificeArmour, "Body Armour")]
    [InlineData(Poe2Crafting.SacrificeJewellery, "Ring")]
    [InlineData(Poe2Crafting.SacrificeJewellery, "Belt")]
    [InlineData(Poe2Crafting.SacrificeJewel, "Jewel")]
    public void Each_orb_of_sacrifice_upgrades_the_enchantment_on_its_own_kind_of_item(string orb, string klass)
    {
        if (!Ready) return;
        var type = klass == "Jewel" ? ItemWorldPoe2.Types.Values.Where(t => t.ClassName == klass && t.Components.Contains("Mods")).OrderBy(t => t.Row).First() : ItemWorldPoe2.Plain(klass);
        var item = Item(type, ItemRarity.Rare, Mod("Strength1"), Mod("Dexterity1")) with { Corrupted = true };
        item = item with { Mods = [Enchant, .. item.Mods] };
        var up = Poe2Crafting.UpgradeOf(Mods, Enchant)!;
        foreach (string other in new[] { Poe2Crafting.SacrificeWeapon, Poe2Crafting.SacrificeArmour, Poe2Crafting.SacrificeJewellery, Poe2Crafting.SacrificeJewel })
        {
            var made = Poe2Crafting.Apply(other, item, type, With(1));
            if (other != orb) { Assert.Null(made); continue; }
            Assert.Equal(up.Hash, made!.Item.Mods.Single(m => m.Section == ModSection.Enchant).Hash);
            Assert.Single(Explicits(made.Item));
        }
    }

    // A saved modifier with another number of values than its row has stays as it is.
    [Fact]
    public void A_divine_orb_leaves_a_modifier_of_another_length()
    {
        if (!Ready) return;
        var odd = new ItemMod(ModSection.Explicit, Mods.ById("Strength1")!.Hash, [1, 2, 3]);
        for (int seed = 0; seed < 10; seed++)
            Assert.Equal([1, 2, 3], Explicits(Poe2Crafting.Apply(Poe2Crafting.DivineOrb, Item(Bow, ItemRarity.Rare, odd, Mod("Dexterity1")), Bow, With(seed))!.Item)[0].Values);
    }

    // A jewel's modifier that allows a third suffix is the one a Chaos Orb takes: the new one finds two suffixes and no third place.
    [Fact]
    public void A_modifier_that_raised_the_limit_takes_it_along()
    {
        if (!Ready) return;
        var type = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Jewel" && t.Components.Contains("Mods") && t.Tags?.Contains("radius_jewel") != true).OrderBy(t => t.Row).First();
        var got = new List<Poe2ModTable.Mod>();
        foreach (string kind in new[] { Poe2ModTable.Suffix, Poe2ModTable.Suffix, Poe2ModTable.Prefix })
            got.Add(Mods.Candidates([.. type.Tags!], 82, kind, [.. got.Select(m => Mod(m.Id))]).First(c => c.Mod.Kind == kind).Mod);
        var item = Item(type, ItemRarity.Rare, [.. got.Select(m => Mod(m.Id)), Mod("CraftedJewelAdditionalSuffixAllowed")]) with { FracturedCount = 3 };
        for (int seed = 0; seed < 40; seed++)
        {
            var made = Poe2Crafting.Chaos(item, type, With(seed), 0)!.Item;
            Assert.Equal((2, 2), (Of(made, Poe2ModTable.Prefix), Of(made, Poe2ModTable.Suffix)));
        }
    }

    [Fact]
    public void An_orb_of_alteration_wants_a_magic_item_and_replaces_every_modifier()
    {
        if (!Ready) return;
        Assert.Null(Poe2Crafting.Alteration(Item(Bow, ItemRarity.Normal), Bow, With(1)));
        Assert.Null(Poe2Crafting.Alteration(Item(Bow, ItemRarity.Rare, Four), Bow, With(1)));
        for (int seed = 0; seed < 20; seed++)
            Assert.Equal(0, Poe2Crafting.Alteration(Item(Bow, ItemRarity.Magic, Two) with { FracturedCount = 1 }, Bow, With(seed))!.FracturedCount);
    }
}
