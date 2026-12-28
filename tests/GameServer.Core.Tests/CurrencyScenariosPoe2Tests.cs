using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using ItemRecord = GameServer.Core.Protocol.Instance.Item;

namespace GameServer.Core.Tests;

/// <summary>Crafting scenarios on the real 1.0 tables: the Orb of Chance on
/// normal Iron Rings and the Flesh Catalyst on a rare one.</summary>
[Collection(SharedState.Name)]
public class CurrencyScenariosPoe2Tests : SharedState
{
    const string RingId = "Metadata/Items/Rings/FourRing1", Catalyst = "Metadata/Items/Currency/CurrencyJewelleryQualityLife";
    static readonly Lazy<Poe2CraftingData> Loaded = new(() => Poe2CraftingData.Load(PresetWorldPoe2.Table("crafting.json")));
    static bool Ready => ItemWorldPoe2.Ready;
    static IReadOnlyDictionary<string, Poe2Items.ItemType> Types => ItemWorldPoe2.Types;

    // One use on the ring, two in the stack: whether it was spent, and the ring after it.
    static (bool Spent, ItemRecord? After) Use(string currency, SavedItem ring, int seed)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var s = ItemWorldPoe2.World([ring, new(ItemWorldPoe2.Main, 5, 0, Types[currency].Hash, 2)], random: new Random(seed));
        s.CraftingData = Loaded.Value;
        s.UniqueRoller = (type, random) => ItemWorldPoe2.Uniques.ChanceUnique(type, Types, random);
        uint Id(uint hash) => s.MainInventory.Single(e => e.Item.TypeHash == hash).Id;
        s.Handle(Convert.FromHexString($"008F00{ItemWorldPoe2.Main:X8}{Id(Types[currency].Hash):X8}{ItemWorldPoe2.Main:X8}{Id(ring.TypeHash):X8}"), 0);
        return (s.MainInventory.Single(e => e.Item.TypeHash == Types[currency].Hash).Item.StackSize == 1, s.MainInventory.SingleOrDefault(e => e.Item.TypeHash == ring.TypeHash)?.Item);
    }

    [Fact]
    public void An_orb_of_chance_makes_a_unique_of_the_ring_or_destroys_it()
    {
        if (!Ready) return;
        var seen = Enumerable.Range(1, 60).Select(seed => Use(Poe2Crafting.OrbOfChance, new(ItemWorldPoe2.Main, 0, 0, Types[RingId].Hash, 1, ItemLevel: 80), seed)).ToList();
        Assert.All(seen, r => Assert.True(r.Spent && r.After is null or { Rarity: ItemRarity.Unique }));
        Assert.Contains(seen, r => r.After is null);
        Assert.Contains(seen, r => r.After is not null);
    }

    // Essence of Insanity: "On Corruption, Item gains two Enchantments", each time, and none of the belt's modifiers goes.
    [Fact]
    public void A_belt_with_the_essence_of_insanity_gains_two_enchantments()
    {
        if (!Ready) return;
        var belt = ItemWorldPoe2.Plain("Belt");
        var essence = ItemWorldPoe2.Mods.ById("EssenceCorruptForTwoEnchantments1")!;
        var plain = Poe2Items.Create(belt) with { Rarity = ItemRarity.Rare, ItemLevel = 80, Mods = [new(ModSection.Explicit, essence.Hash, [1])] };
        for (int seed = 0; seed < 40; seed++)
        {
            Poe2Crafting.Context With(params string[] omens) => new(ItemWorldPoe2.Mods, new Random(seed)) { Data = Loaded.Value, Omens = omens };
            var made = Poe2Crafting.Apply(Poe2Crafting.VaalOrb, plain, belt, With())!;
            var enchants = made.Item.Mods.Where(m => m.Section == ModSection.Enchant).ToList();
            Assert.True(made.Item.Corrupted && enchants.Count == 2);
            Assert.Equal(2, enchants.SelectMany(m => ItemWorldPoe2.Mods.ByHash(m.Hash)!.Families).Distinct().Count());
            Assert.Contains(made.Item.Mods, m => m.Hash == essence.Hash && m.Section == ModSection.Explicit);
            Assert.Null(made.OmensUsed);
            Assert.Equal([Poe2Crafting.OmenCorruption], Poe2Crafting.Apply(Poe2Crafting.VaalOrb, plain, belt, With(Poe2Crafting.OmenCorruption))!.OmensUsed);
        }
        int most = Enumerable.Range(0, 40).Max(seed => Poe2Crafting.Apply(Poe2Crafting.VaalOrb, plain with { Mods = [] }, belt,
            new(ItemWorldPoe2.Mods, new Random(seed)) { Data = Loaded.Value })!.Item.Mods.Count(m => m.Section == ModSection.Enchant));
        Assert.Equal(1, most);                                                          // a belt without it
    }

    [Fact]
    public void A_flesh_catalyst_gives_a_rare_ring_quality_and_is_spent()
    {
        if (!Ready) return;
        string[] stats = ["base_maximum_life", "base_maximum_mana"];
        var mods = stats.Select(stat => ItemWorldPoe2.Mods.Mods.First(m => m is { Source: Poe2ModTable.Regular, Domain: Poe2ModTable.ItemDomain } && m.Stats.Count == 1 && m.Stats[0].Id == stat
            && Poe2ModTable.Weight(m, Poe2ModTable.TagsOf(Types[RingId])) > 0)).Select(m => new SavedMod(m.Hash, [m.Stats[0].Max]));
        var (spent, after) = Use(Catalyst, new(ItemWorldPoe2.Main, 0, 0, Types[RingId].Hash, 1, ItemLevel: 80, Rarity: 2, Mods: [.. mods], Name: [1, 2]), 1);
        Assert.True(spent && after!.Quality > 0);
    }
}
