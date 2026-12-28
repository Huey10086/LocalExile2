using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using ItemRecord = GameServer.Core.Protocol.Instance.Item;

namespace GameServer.Core.Tests;

/// <summary>The Vaal Siphoner (Poe2Crafting.Siphoner.cs, InstanceSessionPoe2.Siphoner.cs) on the real 1.0 tables: which monsters
/// count, how many it takes, what it makes of the item and what the client is told.</summary>
[Collection(SharedState.Name)]
public class CurrencySiphonerPoe2Tests : SharedState
{
    static readonly Lazy<Poe2CraftingData> Loaded = new(() => Poe2CraftingData.Load(PresetWorldPoe2.Table("crafting.json")));
    static bool Ready => ItemWorldPoe2.Ready && Loaded.Value.Siphoner is not null;
    static Poe2CraftingData.SiphonerTable Table => Loaded.Value.Siphoner!;
    static Poe2ModTable Mods => ItemWorldPoe2.Mods;
    static Poe2Items.ItemType Ring => ItemWorldPoe2.Plain("Ring");
    static readonly byte Row = 6;   // the left ring: inventory 7

    static Poe2Crafting.Context With(int seed) => new(Mods, new Random(seed)) { Data = Loaded.Value };
    static ItemMod Mod(string id, bool lowest = false) => new(ModSection.Explicit, Mods.ById(id)!.Hash, [.. Mods.ById(id)!.Stats.Select(s => lowest ? s.Min : s.Max)]);
    static ItemRecord Item(params ItemMod[] mods) => Poe2Items.Create(Ring) with { ItemLevel = 60, Rarity = ItemRarity.Rare, Mods = mods, NameWords = [1, 2], Corrupted = true };
    static List<ItemMod> Explicits(ItemRecord item) => [.. item.Mods.Where(m => m.Section == ModSection.Explicit)];

    [Fact]
    public void The_kills_and_the_monsters_level_are_the_clients()
    {
        if (!Ready) return;
        Assert.Equal((180, 8000, 3000, 3000), (Poe2Crafting.SiphonKills(Table, 1), Poe2Crafting.SiphonKills(Table, 100), Poe2Crafting.SiphonKills(Table, 0), Poe2Crafting.SiphonKills(Table, 101)));
        Assert.Equal((1, 1, 2, 50, 65, 65), (Poe2Crafting.SiphonMonsterLevel(Table, 1), Poe2Crafting.SiphonMonsterLevel(Table, 11), Poe2Crafting.SiphonMonsterLevel(Table, 12),
            Poe2Crafting.SiphonMonsterLevel(Table, 60), Poe2Crafting.SiphonMonsterLevel(Table, 75), Poe2Crafting.SiphonMonsterLevel(Table, 100)));
    }

    // The highest tiers of the ring's life and its two attributes, at the lowest value of their range.
    static Poe2ModTable.Mod Top(string stat) => Mods.Mods.Where(m => m is { Source: Poe2ModTable.Regular, Domain: Poe2ModTable.ItemDomain } && m.Stats.Count == 1 && m.Stats[0].Id == stat
        && Poe2ModTable.Weight(m, Poe2ModTable.TagsOf(Ring)) > 0).OrderByDescending(m => m.Level).First();

    [Fact]
    public void One_modifier_falls_a_tier_and_the_others_roll_up_to_a_tenth_above_their_maximum()
    {
        if (!Ready) return;
        Poe2ModTable.Mod life = Top("base_maximum_life"), mana = Top("base_maximum_mana");
        var item = Item(Mod(life.Id, lowest: true), Mod(mana.Id, lowest: true));
        var fallen = new HashSet<int>(); var rolled = new HashSet<int>();
        for (int seed = 0; seed < 400; seed++)
        {
            var done = Explicits(Poe2Crafting.CompleteSiphon(item with { Siphon = new(1, 5, 60) }, Ring, With(seed)));
            int down = done[0].Hash == life.Hash ? 1 : 0;
            fallen.Add(down);
            var (was, now, other) = down == 0 ? (life, done[0], done[1]) : (mana, done[1], done[0]);
            var ladder = Mods.Ladder(was, Poe2ModTable.TagsOf(Ring));
            Assert.Equal(ladder[1].Hash, now.Hash);
            Assert.InRange(now.Values[0], ladder[1].Stats[0].Min, ladder[1].Stats[0].Max);
            Assert.Equal((down == 0 ? mana : life).Hash, other.Hash);
            if (down == 1) rolled.Add(other.Values[0]);
        }
        Assert.Equal(2, fallen.Count);
        Assert.Equal((life.Stats[0].Min, life.Stats[0].Max * 11 / 10), (rolled.Min(), rolled.Max()));
        // A value never falls, not even one already above the limit.
        var over = item with { Mods = [item.Mods[0], item.Mods[1] with { Values = [mana.Stats[0].Max * 2] }] };
        Assert.All(Enumerable.Range(0, 40).Select(seed => Explicits(Poe2Crafting.CompleteSiphon(over, Ring, With(seed)))).Where(m => m[1].Hash == mana.Hash), m => Assert.Equal(mana.Stats[0].Max * 2, m[1].Values[0]));
    }

    [Fact]
    public void Without_a_lower_tier_nothing_falls_and_a_fractured_modifier_stays_as_it_is()
    {
        if (!Ready) return;
        var life = Top("base_maximum_life");
        var lowest = Mods.Ladder(life, Poe2ModTable.TagsOf(Ring))[^1];
        var values = Enumerable.Range(0, 200).Select(seed => Assert.Single(Explicits(Poe2Crafting.CompleteSiphon(Item(Mod(lowest.Id, lowest: true)), Ring, With(seed))))).ToList();
        Assert.All(values, m => Assert.Equal(lowest.Hash, m.Hash));
        Assert.Equal((lowest.Stats[0].Min, lowest.Stats[0].Max * 11 / 10), (values.Min(m => m.Values[0]), values.Max(m => m.Values[0])));
        var fractured = Item(Mod(life.Id, lowest: true)) with { FracturedCount = 1 };
        Assert.All(Enumerable.Range(0, 40), seed => Assert.Equal(fractured.Mods[0].Values, Explicits(Poe2Crafting.CompleteSiphon(fractured, Ring, With(seed)))[0].Values));
        Assert.Equal((11, 10, 0, -9), (Poe2Crafting.SiphonMaximum(10), Poe2Crafting.SiphonMaximum(10) - 1, Poe2Crafting.SiphonMaximum(0), Poe2Crafting.SiphonMaximum(-10)));
    }

    [Fact]
    public void The_modifier_that_falls_is_never_a_fractured_one()
    {
        if (!Ready) return;
        Poe2ModTable.Mod life = Top("base_maximum_life"), mana = Top("base_maximum_mana");
        var item = Item(Mod(life.Id), Mod(mana.Id)) with { FracturedCount = 1 };
        uint lower = Mods.Ladder(mana, Poe2ModTable.TagsOf(Ring))[1].Hash;
        Assert.All(Enumerable.Range(0, 40), seed => Assert.Equal([life.Hash, lower], Explicits(Poe2Crafting.CompleteSiphon(item, Ring, With(seed))).Select(m => (uint)m.Hash)));
    }

    [Fact]
    public void A_monster_without_rewards_does_not_count()
    {
        if (!Ready) return;
        var s = World(7, 5, 2, 60);
        s.NoRewards(0);
        Assert.DoesNotContain(Kill(s, 0), m => m.StartsWith("00E4", StringComparison.Ordinal));
        Assert.Equal(5, (int)s.Worn[Row].Single().Item.Siphon!.Kills);
        Assert.Contains(Kill(s, 1), m => m.StartsWith("00E4", StringComparison.Ordinal));
        Assert.Equal(6, (int)s.Worn[Row].Single().Item.Siphon!.Kills);
    }

    static InstanceSessionPoe2 World(uint inventory, int kills, int monsters, int level, List<IReadOnlyList<SavedItem>>? saves = null)
    {
        var item = ItemWorldPoe2.Item(Ring, [ItemWorldPoe2.Mod(Top("base_maximum_life").Id)]);
        var s = ItemWorldPoe2.World([item with { InventoryId = inventory, ItemLevel = 60, Name = [1, 2], Craft = new(Corrupted: true, Siphon: new(Table.Hash, (ushort)kills, 60)) }],
            monsters: [.. ItemWorldPoe2.Dummies(null, [.. Enumerable.Range(0, monsters).Select(n => (210 + n, 200))]).Select(m => m with { Level = (byte)level })], onItems: saves is null ? null : saves.Add);
        s.CraftingData = Loaded.Value;
        return s;
    }
    static List<string> Kill(InstanceSessionPoe2 s, int i) => [.. s.DamageMonsterQuietly(i, s.MonsterLife(i), 1).Select(m => Convert.ToHexString(m))];

    [Fact]
    public void A_worn_siphoner_counts_the_kills_and_completes_with_the_last()
    {
        if (!Ready) return;
        int needed = Poe2Crafting.SiphonKills(Table, 60);
        var saves = new List<IReadOnlyList<SavedItem>>();
        var s = World(7, needed - 2, 2, 50, saves);
        uint id = s.Worn[Row].Single().Id;
        // One monster of level 50 (hex 32): the client counts it, so the item keeps its id and is not sent.
        Assert.Contains("00E400013200" + "01", Kill(s, 0));
        Assert.Equal((id, needed - 1), (s.Worn[Row].Single().Id, (int)s.Worn[Row].Single().Item.Siphon!.Kills));
        Assert.Equal(needed - 1, (int)saves[^1].Single(i => i.TypeHash == Ring.Hash).Craft!.Siphon!.Kills);
        var last = Kill(s, 1);
        Assert.Contains("00E40001320001", last);
        Assert.Contains(last, m => m.StartsWith("00DE", StringComparison.Ordinal));
        var done = s.Worn[Row].Single();
        Assert.True(done.Id != id && done.Item is { Siphon: null, Corrupted: true });
        Assert.NotEqual(Top("base_maximum_life").Hash, Explicits(done.Item).Single().Hash);
        Assert.Null(saves[^1].Single(i => i.TypeHash == Ring.Hash).Craft!.Siphon);
    }

    [Theory]
    [InlineData(1, 60)]    // in the bag
    [InlineData(7, 49)]    // a monster more than ten levels below
    public void Other_kills_do_not_count(int inventory, int level)
    {
        if (!Ready) return;
        var s = World((uint)inventory, 5, 1, level);
        Assert.DoesNotContain(Kill(s, 0), m => m.StartsWith("00E4", StringComparison.Ordinal));
        Assert.Equal(5, (int)(inventory == 1 ? s.MainInventory : s.Worn[Row]).Single(e => e.Item.TypeHash == Ring.Hash).Item.Siphon!.Kills);
    }

    // The Mods component (1.0 reader 0x1429070d0): level, level requirement, usable, flags with bit 5, then row, kills (little-endian) and level.
    [Fact]
    public void The_client_is_told_of_the_siphoner_on_the_item()
    {
        if (!Ready) return;
        var item = Item() with { RequiredLevel = 5 };
        string plain = Convert.ToHexString(item.Payload()), with = Convert.ToHexString((item with { Siphon = new(0xEA3E, 0x0102, 60) }).Payload());
        Assert.Contains("3C050700", plain);
        Assert.Equal(plain.Replace("3C050700", "3C050720" + "3EEA" + "0201" + "3C"), with);
        Assert.Equal((0xEA3E, 100, -10, 65, 100), (Table.Hash, Table.Percent, Table.MonsterLevelOffset, Table.HighestMonsterLevel, Table.Kills.Count));
    }
}
