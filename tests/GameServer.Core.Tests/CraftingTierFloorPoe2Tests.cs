using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The Minimum Modifier Level of the Greater and Perfect orbs (KeywordPopups BetterCurrencyMinimumLevel, build
/// 27491293): "Added random Modifiers are at least this level or higher, except if a specific Modifier type would be excluded
/// entirely from being able to roll. Currency with a Minimum Modifier Level cannot be used on items with an item level below
/// the Minimum Modifier Level."</summary>
public class CraftingTierFloorPoe2Tests
{
    const string Cur = "Metadata/Items/Currency/";

    static readonly Poe2Items.ItemType Boots = new("Metadata/Items/Armours/Boots/FourBootsInt1", 1, "Straw Sandals", 0x51000001, 2, 2, 1, 1,
        ["Base", "Mods", "Armour"], ClassName: "Boots", Tags: ["default", "armour", "boots", "int_armour"]);


    static Poe2ModTable.Mod Tier(string id, string kind, int type, int level, int weight = 100) =>
        new(id, (ushort)(type * 1000 + level + (id.EndsWith("Other", StringComparison.Ordinal) ? 500 : 0)), id, kind, level, type, ["Family" + type], [new("stat" + type, level, level)], [("boots", weight), ("default", 0)]);

    // Six modifiers. Life, Fire and Mind have no tier of level 70; Fire's best tier is below every orb's level, and there are two of it.
    static readonly Poe2ModTable Table = new(
    [
        Tier("Life1", Poe2ModTable.Prefix, 1, 1), Tier("Life30", Poe2ModTable.Prefix, 1, 30), Tier("Life60", Poe2ModTable.Prefix, 1, 60),
        Tier("Speed10", Poe2ModTable.Prefix, 2, 10), Tier("Speed45", Poe2ModTable.Prefix, 2, 45), Tier("Speed70", Poe2ModTable.Prefix, 2, 70), Tier("Speed82", Poe2ModTable.Prefix, 2, 82),
        Tier("Mind1", Poe2ModTable.Prefix, 5, 1), Tier("Mind48", Poe2ModTable.Prefix, 5, 48),
        Tier("Fire1", Poe2ModTable.Suffix, 3, 1), Tier("Fire20", Poe2ModTable.Suffix, 3, 20), Tier("Fire20Other", Poe2ModTable.Suffix, 3, 20),
        Tier("Cast1", Poe2ModTable.Suffix, 4, 1), Tier("Cast35", Poe2ModTable.Suffix, 4, 35), Tier("Cast70", Poe2ModTable.Suffix, 4, 70),
        Tier("Wits1", Poe2ModTable.Suffix, 6, 1), Tier("Wits50", Poe2ModTable.Suffix, 6, 50), Tier("Wits75", Poe2ModTable.Suffix, 6, 75),
    ]);

    static ItemMod Ex(string id) => new(ModSection.Explicit, Table.ById(id)!.Hash, [Table.ById(id)!.Level]);

    static Item Make(ItemRarity rarity, int level, params string[] mods) =>
        Poe2Items.Create(Boots) with { Rarity = rarity, ItemLevel = (byte)level, Identified = true, Mods = [.. mods.Select(Ex)] };

    static List<string> Names(Item item) => [.. item.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => Table.ByHash(m.Hash)!.Id)];

    static Poe2Crafting.Outcome? Use(string currency, Item item, Random random, params string[] omens) =>
        Poe2Crafting.Apply(Cur + currency, item, Boots, new(Table, random) { Omens = omens });

    // An item each orb takes.
    static Item For(string currency, int level) => currency switch
    {
        _ when currency.StartsWith("CurrencyUpgradeToMagic", StringComparison.Ordinal) => Make(ItemRarity.Normal, level),
        _ when currency.Contains("Magic", StringComparison.Ordinal) => Make(ItemRarity.Magic, level, "Speed10"),
        _ => Make(ItemRarity.Rare, level, "Life1", "Cast1"),   // a Chaos Orb never brings these two back: they have better tiers
    };

    public static TheoryData<string, int> Orbs => new()
    {
        { "CurrencyUpgradeToMagic2", 44 }, { "CurrencyUpgradeToMagic3", 70 }, { "CurrencyAddModToMagic2", 44 }, { "CurrencyAddModToMagic3", 70 },
        { "CurrencyUpgradeMagicToRare2", 35 }, { "CurrencyUpgradeMagicToRare3", 50 }, { "CurrencyRerollRare2", 35 }, { "CurrencyRerollRare3", 50 },
        { "CurrencyAddModToRare2", 35 }, { "CurrencyAddModToRare3", 50 },
    };

    [Theory, MemberData(nameof(Orbs))]
    public void An_item_below_the_level_refuses_the_orb_and_nothing_is_drawn(string currency, int floor)
    {
        Assert.Equal(floor, Poe2Crafting.DefaultTiered[Cur + currency]);
        var random = new Random(42);
        Assert.Null(Use(currency, For(currency, floor - 1), random, Poe2Crafting.OmenGreaterExaltation, Poe2Crafting.OmenWhittling));
        Assert.Equal(new Random(42).Next(), random.Next());
        Assert.NotNull(Use(currency, For(currency, floor), new Random(42)));
        Assert.NotNull(Use(currency[..^1], For(currency, floor - 1), new Random(42)));   // the plain orb has no level
    }

    [Theory, MemberData(nameof(Orbs))]
    public void Each_modifier_keeps_its_tiers_from_the_level_up_or_else_its_best_one(string currency, int floor)
    {
        foreach (int level in new[] { floor, floor + 1, 82 })
        {
            var item = For(currency, level);
            var seen = new HashSet<string>();
            for (int seed = 0; seed < 400; seed++)
            {
                var made = Names(Use(currency, item, new Random(seed))!.Item);
                string added = Assert.Single(made, n => !Names(item).Contains(n));
                var mod = Table.ById(added)!;
                int best = Table.Mods.Where(m => m.Type == mod.Type && m.Level <= level).Max(m => m.Level);
                Assert.True(mod.Level >= floor && mod.Level <= level || mod.Level == best, $"{added} at item level {level}");
                seen.Add(added);
            }
            if (currency.StartsWith("CurrencyAddModToMagic", StringComparison.Ordinal))
                Assert.DoesNotContain(seen, n => Table.ById(n)!.Kind == Poe2ModTable.Prefix);   // it has its prefix
            Assert.Contains("Fire20", seen);
            Assert.Contains("Fire20Other", seen);
            Assert.DoesNotContain("Fire1", seen);
        }
    }

    [Fact]
    public void A_modifier_already_on_the_item_does_not_come_back_by_the_exception()
    {
        for (int seed = 0; seed < 200; seed++)
        {
            string added = Names(Use("CurrencyAddModToRare3", Make(ItemRarity.Rare, 82, "Fire1", "Life1"), new Random(seed))!.Item)[^1];
            Assert.False(added.StartsWith("Fire", StringComparison.Ordinal) || added.StartsWith("Life", StringComparison.Ordinal), added);
        }
    }

    [Fact]
    public void A_full_item_the_wrong_rarity_and_locked_modifiers_still_refuse_the_orb()
    {
        var full = Make(ItemRarity.Rare, 82, "Life1", "Speed10", "Mind1", "Fire1", "Cast1", "Wits1");
        Assert.Null(Use("CurrencyAddModToRare3", full, new Random(1), Poe2Crafting.OmenGreaterExaltation));
        Assert.Null(Use("CurrencyAddModToRare3", Make(ItemRarity.Magic, 82, "Life1"), new Random(1)));
        Assert.Null(Use("CurrencyUpgradeMagicToRare3", Make(ItemRarity.Normal, 82), new Random(1)));
        Assert.Null(Use("CurrencyUpgradeToMagic3", Make(ItemRarity.Magic, 82, "Life1"), new Random(1)));
        Assert.Null(Use("CurrencyRerollRare3", Make(ItemRarity.Rare, 82, "Life1", "Fire1") with { FracturedCount = 2 }, new Random(1)));
        for (int seed = 0; seed < 50; seed++)
            Assert.Equal("Life1", Names(Use("CurrencyRerollRare3", full with { FracturedCount = 1 }, new Random(seed))!.Item)[0]);
    }

    [Fact]
    public void An_omen_that_names_the_modifier_type_goes_before_the_level()
    {
        // Homogenising: of a type on the item. Its family is on it too, so with one family per type nothing is left, and the omen stays.
        Assert.Null(Use("CurrencyAddModToRare3", Make(ItemRarity.Rare, 82, "Fire1"), new Random(1), Poe2Crafting.OmenHomogenisingExaltation));
        for (int seed = 0; seed < 100; seed++)
        {
            var o = Use("CurrencyAddModToRare3", Make(ItemRarity.Rare, 82, "Speed10"), new Random(seed), Poe2Crafting.OmenDextralExaltation)!;
            Assert.Contains(Names(o.Item)[^1], new[] { "Fire20", "Fire20Other", "Cast70", "Wits50", "Wits75" });
            Assert.Equal([Poe2Crafting.OmenDextralExaltation], o.OmensUsed);
        }
    }

    [Fact]
    public void The_weights_stay_as_they_are()
    {
        var kept = Tier("Kept", Poe2ModTable.Prefix, 11, 60, 900);
        var high = Tier("High", Poe2ModTable.Prefix, 12, 70, 300);
        var table = new Poe2ModTable([Tier("KeptLow", Poe2ModTable.Prefix, 11, 1, 5000), kept, high, Tier("HighLow", Poe2ModTable.Prefix, 12, 1, 5000)]);
        const int n = 6000;
        int hits = 0;
        for (int seed = 0; seed < n; seed++)
        {
            ushort hash = Poe2Crafting.Apply(Cur + "CurrencyUpgradeToMagic3", Make(ItemRarity.Normal, 82), Boots, new(table, new Random(seed)))!.Item.Mods[^1].Hash;
            Assert.Contains(hash, new[] { kept.Hash, high.Hash });
            if (hash == kept.Hash) hits++;
        }
        Assert.InRange(hits / (double)n, 0.72, 0.78);
    }

    [Fact]
    public void Straw_Sandals_at_level_82_have_six_prefixes_for_a_Perfect_Orb_of_Transmutation()
    {
        string? path = null;
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null && path is null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "data/poe2/mods.json"))) path = Path.Combine(dir.FullName, "data/poe2/mods.json");
        if (path is null || Poe2ModTable.Load(path) is not { Count: > 0 } real) return;   // needs the extracted game data
        var seen = new HashSet<string>();
        for (int seed = 0; seed < 2000; seed++)
            foreach (var mod in Poe2Crafting.Apply(Cur + "CurrencyUpgradeToMagic3", Make(ItemRarity.Normal, 82), Boots, new(real, new Random(seed)))!.Item.Mods)
                if (real.ByHash(mod.Hash) is { Kind: Poe2ModTable.Prefix } row) seen.Add(row.Id);
        Assert.Equal(["IncreasedLife9", "IncreasedMana9", "LocalEnergyShieldAndStunThreshold6", "LocalIncreasedEnergyShield7", "LocalIncreasedEnergyShieldPercent7_", "MovementVelocity6"],
            seen.Order(StringComparer.Ordinal));
    }
}
