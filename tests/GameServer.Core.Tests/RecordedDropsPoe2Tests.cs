using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Monster drops, gold and the vendors' stock as recorded on the official server, 28 Dec, 1.0.1, levels 1 to 14; on the real tables, fixed seeds.</summary>
[Collection(SharedState.Name)]
public sealed class RecordedDropsPoe2Tests : SharedState
{
    static readonly string? Dir = VendorsPoe2Tests.RealData();
    static readonly IReadOnlyDictionary<string, Poe2Items.ItemType>? Types = Dir is null ? null : Poe2Items.Load(Path.Combine(Dir, "item-types.json"));
    static readonly Poe2ModTable? Mods = Dir is null ? null : Poe2ModTable.Load(Path.Combine(Dir, "mods.json"));
    static readonly Poe2Gems? Gems = Dir is null ? null : Poe2Gems.Load(Path.Combine(Dir, "gems.json"));

    public RecordedDropsPoe2Tests() => (Poe2Drops.Recorded, Poe2Drops.RecordedGold, Poe2Shops.Recorded) = (true, true, true);

    static List<IReadOnlyList<Item>> Kills(Poe2DropContext c, int kills) =>
        [.. Enumerable.Range(0, kills).Select(seed => Poe2Drops.Roll(new(Types!, Gems, Mods), c, new Random(seed)))];

    static Poe2Items.ItemType TypeOf(Item i) => Types!.Values.First(t => t.Hash == i.TypeHash);
    static bool IsGold(Item i) => i.TypeHash == Types![Poe2Items.GoldCoin].Hash;
    static bool IsGear(Item i) => Poe2Items.IsGeneralGearBase(TypeOf(i));

    [Fact]
    public void Normal_monsters_up_to_level_13_drop_an_eighth_magic_gear_and_no_rare()
    {
        if (Dir is null) return;
        var gear = Kills(new(8), 40000).SelectMany(k => k).Where(IsGear).ToList();
        Assert.True(gear.Count > 500);
        Assert.DoesNotContain(gear, i => i.Rarity >= ItemRarity.Rare);
        Assert.InRange(gear.Count(i => i.Rarity == ItemRarity.Magic) / (double)gear.Count, 0.09, 0.16);   // recorded 9 of 72
    }

    [Fact]
    public void The_kinds_have_the_recorded_shares_and_no_transmutation_shard()
    {
        if (Dir is null) return;
        var items = Kills(new(8), 40000).SelectMany(k => k).Where(i => !IsGold(i)).ToList();
        Assert.DoesNotContain(items, i => TypeOf(i).Id.EndsWith("CurrencyUpgradeToMagicShard", StringComparison.Ordinal));
        Assert.DoesNotContain(items, i => TypeOf(i).Id.Contains("ReservationGemUncut", StringComparison.Ordinal));
        Assert.InRange(items.Count(i => TypeOf(i).Id.StartsWith("Metadata/Items/Currency/", StringComparison.Ordinal)) / (double)items.Count, 0.12, 0.16);   // 13 of 91
        Assert.InRange(items.Count(IsGear) / (double)items.Count, 0.74, 0.84);
    }

    [Fact]
    public void A_boss_gives_one_rare_piece_and_the_rest_at_most_magic()
    {
        if (Dir is null) return;
        var kills = Kills(new(10, MonsterRarity.Unique, ItemRarity: 1600, Source: Poe2DropSource.Boss), 300);
        Assert.All(kills, k => Assert.Equal(1, k.Count(i => IsGear(i) && i.Rarity == ItemRarity.Rare)));
    }

    // The Miller's and the Hag's data have the stat of half magic items in place of a rare: neither gave one.
    [Fact]
    public void A_boss_with_half_magic_items_gives_no_rare()
    {
        if (Dir is null) return;
        var kills = Kills(new(4, MonsterRarity.Unique, Source: Poe2DropSource.Boss, HalfMagic: true), 300);
        Assert.DoesNotContain(kills.SelectMany(k => k), i => IsGear(i) && i.Rarity == ItemRarity.Rare);
    }

    [Fact]
    public void A_rare_monster_gives_a_magic_piece_and_gold()
    {
        if (Dir is null) return;
        Assert.All(Kills(new(8, MonsterRarity.Rare), 300), k =>
        {
            Assert.Contains(k, i => IsGear(i) && i.Rarity == ItemRarity.Magic);
            Assert.Contains(k, IsGold);
        });
    }

    [Theory]
    [InlineData(1, MonsterRarity.Normal, 1, 10, 0.11)]
    [InlineData(13, MonsterRarity.Normal, 1, 10, 0.11)]
    [InlineData(13, MonsterRarity.Rare, 1, 10, 0.68)]
    [InlineData(13, MonsterRarity.Unique, 10, 100, 0.125)]
    public void A_gold_pile_is_the_line_times_one_ten_or_a_hundred(int level, MonsterRarity rarity, int usual, int large, double share)
    {
        if (Dir is null) return;
        double line = Poe2Drops.GoldLine(level);
        var piles = Kills(new(level, rarity, Source: rarity == MonsterRarity.Unique ? Poe2DropSource.Boss : Poe2DropSource.Monster), 6000)
            .SelectMany(k => k).Where(IsGold).Select(i => (int)i.StackSize).ToList();
        Assert.All(piles, p => Assert.Contains(new[] { 1, 10, 100 }, f => p >= Math.Max(1, Math.Floor(line * 0.57 * f)) && p <= line * 1.43 * f));
        Assert.InRange(piles.Count(p => p >= Math.Floor(line * 0.57 * large)) / (double)piles.Count, share * 0.8, share * 1.2);
        Assert.Contains(piles, p => p <= line * 1.43 * usual);
    }

    [Fact]
    public void Above_the_recorded_levels_the_drops_are_as_before()
    {
        if (Dir is null) return;
        Assert.False(Poe2Drops.RecordedAt(new(14)));
        Assert.Contains(Kills(new(60), 20000).SelectMany(k => k), i => IsGear(i) && i.Rarity == ItemRarity.Rare);
    }

    // ---- The vendors ----

    static readonly string[] Armed = ["One Hand Sword", "Two Hand Sword", "One Hand Mace", "Two Hand Mace", "Warstaff", "Bow", "Crossbow", "Spear", "Dagger", "Talisman"];
    static List<Poe2Shops.Offer> Lines(IReadOnlyList<Poe2Shops.Tab> tabs) => [.. tabs.SelectMany(t => t.Offers).Where(o => !o.Restock)];

    [Fact]
    public void Una_has_22_lines_and_Renly_53_to_55_with_the_recorded_rarities_and_item_levels()
    {
        if (Dir is null) return;
        List<Poe2Shops.Offer> gear = [];
        for (int seed = 0; seed < 60; seed++)
        {
            var una = Poe2Shops.Stock("Metadata/NPC/Four_Act1/Una", Types!, 8, new Random(seed), Mods);
            var renly = Poe2Shops.Stock("Metadata/NPC/Four_Act1/Renly", Types!, 8, new Random(seed), Mods);
            Assert.Equal((1, 22), (una.Count, una.Sum(t => t.Offers.Count)));
            Assert.InRange(renly.Sum(t => t.Offers.Count), 53, 55);
            Assert.DoesNotContain(Lines(renly), o => Types![o.TypeId].ClassName is "Wand" or "Staff" or "Sceptre" or "Focus" or "Amulet" or "Ring");
            Assert.DoesNotContain(Lines(una), o => Armed.Contains(Types![o.TypeId].ClassName));
            gear.AddRange(Lines(una).Concat(Lines(renly)).Where(o => Poe2Items.IsGeneralGearBase(Types![o.TypeId])));
        }
        Assert.Equal(Enumerable.Range(5, 7), gear.Select(o => (int)o.Item!.ItemLevel).Distinct().Order());   // three below to three above
        Assert.InRange(gear.Count(o => o.Item!.Rarity == ItemRarity.Magic) / (double)gear.Count, 0.75, 0.82);   // 286 of 365
        Assert.InRange(gear.Count(o => o.Item!.Rarity == ItemRarity.Rare) / (double)gear.Count, 0.004, 0.025);   // 4 of 365
    }

    [Fact]
    public void A_level_up_keeps_two_fifths_and_none_out_of_the_range()
    {
        if (Dir is null) return;
        int within = 0, kept = 0;
        for (int seed = 0; seed < 40; seed++)
        {
            var old = Poe2Shops.Stock("Metadata/NPC/Four_Act1/Renly", Types!, 8, new Random(seed), Mods);
            var fresh = Lines(Poe2Shops.Refresh(old, "Metadata/NPC/Four_Act1/Renly", Types!, 9, new Random(1000 + seed), Mods));
            Assert.InRange(fresh.Count, 53, 55);
            foreach (var o in Lines(old))
            {
                bool stays = fresh.Any(f => ReferenceEquals(f, o));
                if (o.Item!.ItemLevel < 6) { Assert.False(stays); continue; }   // 24 of 24 went
                within++;
                if (stays) kept++;
            }
        }
        Assert.InRange(kept / (double)within, 0.36, 0.46);   // 62 of 150
    }
}
