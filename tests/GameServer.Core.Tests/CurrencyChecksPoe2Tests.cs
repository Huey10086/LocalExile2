using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the 1.0 client says about currencies beside each one's own rule: the item data's bits for a mirrored, a
/// sanctified and a catalyst's item, the by-type message, the tiered orbs' floor and the catalysts' effect.</summary>
public class CurrencyChecksPoe2Tests
{
    const uint Main = 1;
    static readonly Poe2Items.ItemType Ring = new("Metadata/Items/Rings/FourRing1", 100, "Iron Ring", 0x11110001, 1, 1, 1, 1,
        ["Base", "Mods"], ClassName: "Ring", Tags: ["default", "ring"]);
    static readonly Poe2Items.ItemType Exalt = Orb(Poe2Crafting.ExaltedOrb, 0x601), Greater = Orb(Poe2Crafting.ExaltedOrb + "2", 0x602),
        Flesh = Orb("Metadata/Items/Currency/CurrencyJewelleryQualityLife", 0x603), Neural = Orb("Metadata/Items/Currency/CurrencyJewelleryQualityMana", 0x604),
        Omen = Orb("Metadata/Items/Currency/" + Poe2Crafting.OmenCatalysing, 0x605) with { Components = ["Base", "Stack", "Toggleable"] };
    static Poe2Items.ItemType Orb(string id, uint hash) => new(id, (int)hash, id, hash, 1, 1, 1, 1, ["Base", "Stack", "Usable"], 20);

    static Poe2ModTable.Mod Mod(string id, ushort hash, string kind, int level, int type, string? tag, string stat) =>
        new(id, hash, id, kind, level, type, [$"family{type}"], [new(stat, 10, 10)], [("ring", 1000), ("default", 0)], ModTags: tag is null ? null : [tag]);
    static readonly Poe2ModTable.Mod LifeLow = Mod("Life1", 1, Poe2ModTable.Prefix, 1, 1, "life", "life"), LifeHigh = Mod("Life2", 2, Poe2ModTable.Prefix, 40, 1, "life", "life"),
        Mana = Mod("Mana1", 3, Poe2ModTable.Prefix, 20, 2, "mana", "mana"), ManaLow = Mod("Mana0", 4, Poe2ModTable.Prefix, 1, 2, "mana", "mana"),
        Fire = Mod("Fire1", 5, Poe2ModTable.Suffix, 1, 3, null, "fire");
    static readonly Poe2ModTable Table = new([LifeLow, LifeHigh, Mana, ManaLow, Fire]);
    static readonly Poe2CraftingData Data = new(new Dictionary<string, int> { [Greater.Id] = 35 }, [], [])
    {
        Catalysts = [new(Flesh.Id, 15508, 0, "life", ["Ring", "Amulet"]), new(Neural.Id, 11127, 1, "mana", ["Ring", "Amulet"])],
    };
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Ring, Exalt, Greater, Flesh, Neural, Omen }.ToDictionary(t => t.Id);

    static InstanceSessionPoe2 Enter(int seed, params SavedItem[] items)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), itemTypes: Types, items: items, mods: Table, random: new Random(seed)) { CraftingData = Data };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }

    static SavedItem RareRing(byte level = 60, SavedCraft? craft = null, params Poe2ModTable.Mod[] mods) =>
        new(Main, 0, 0, Ring.Hash, 1, ItemLevel: level, Rarity: 2, Mods: [.. mods.Select(m => new SavedMod(m.Hash, [10]))], Craft: craft);

    static Item RingOf(InstanceSessionPoe2 s) => s.MainInventory.Single(e => e.Item.TypeHash == Ring.Hash).Item;

    static IReadOnlyList<byte[]> Use(InstanceSessionPoe2 s, Poe2Items.ItemType orb) => s.Handle(Convert.FromHexString("008F00" + Main.ToString("X8")
        + s.MainInventory.First(e => e.Item.TypeHash == orb.Hash).Id.ToString("X8") + Main.ToString("X8") + s.MainInventory.Single(e => e.Item.TypeHash == Ring.Hash).Id.ToString("X8")), 0);

    [Fact]
    public void Mirrored_sanctified_and_catalyst_quality_are_sent_where_the_client_reads_them()
    {
        var plain = Poe2Items.Create(Ring) with { RequiredLevel = 1 };
        string Hex(Item i) => Convert.ToHexString(i.Payload());
        // Base: 11 bytes after the type and flags; Mods: level, requirement, usable, flags (bit 0 mirrored, bit 6 sanctified).
        Assert.Equal("00", Hex(plain).Substring(32, 2));
        Assert.Equal("01", Hex(plain with { Mirrored = true }).Substring(32, 2));
        Assert.Equal("40", Hex(plain with { Sanctified = true }).Substring(32, 2));
        // Magic properties: u16 flags 0x0208 (identified, typed quality), u8 fractured, u8 row, u8 amount.
        Assert.EndsWith("080200" + "0114", Hex(plain with { Quality = 20, QualityType = Data.Catalysts[1].Kind }));
        Assert.EndsWith("080000", Hex(plain with { Quality = 20 }));
    }

    [Fact]
    public void A_currency_named_by_its_type_is_used_once()
    {
        var s = Enter(1, RareRing(mods: Fire), new SavedItem(Main, 3, 2, Exalt.Hash, 2));
        uint ring = s.MainInventory.Single(e => e.Item.TypeHash == Ring.Hash).Id;
        Assert.NotEmpty(s.Handle(Convert.FromHexString("009000" + Exalt.Hash.ToString("X8") + "00000001" + ring.ToString("X8") + "00" + "00000001" + "0003" + "0002"), 0));
        Assert.Equal(2, RingOf(s).Mods.Count);
        Assert.Equal(1, s.MainInventory.Single(e => e.Item.TypeHash == Exalt.Hash).Item.StackSize);
        Assert.Empty(s.Handle(Convert.FromHexString("009000" + Greater.Hash.ToString("X8") + "00000001" + ring.ToString("X8") + "00" + "00000001" + "0003" + "0002"), 0));
    }

    // Greater Exalted Orb, minimum modifier level 35: no tier below it, except the best of a modifier that has none above.
    [Fact]
    public void The_floor_keeps_the_best_tier_of_a_modifier_below_it()
    {
        var seen = new HashSet<ushort>();
        for (int seed = 0; seed < 200; seed++)
        {
            var s = Enter(seed, RareRing(mods: Fire), new SavedItem(Main, 3, 2, Greater.Hash, 2));
            Assert.NotEmpty(Use(s, Greater));
            seen.Add(RingOf(s).Mods.Single(m => m.Hash != Fire.Hash).Hash);
        }
        Assert.Equal([LifeHigh.Hash, Mana.Hash], seen.Order());
        Assert.Empty(Use(Enter(1, RareRing(level: 34, mods: Fire), new SavedItem(Main, 3, 2, Greater.Hash, 2)), Greater));
    }

    [Fact]
    public void A_catalyst_adds_its_quality_replaces_another_and_raises_only_its_tag()
    {
        var s = Enter(1, RareRing(craft: null, mods: [LifeLow, Mana]), new SavedItem(Main, 3, 2, Flesh.Hash, 20), new SavedItem(Main, 4, 2, Flesh.Hash, 20), new SavedItem(Main, 5, 2, Neural.Hash, 2));
        for (int n = 1; n <= 10; n++)                                                   // item level 60: 2 each
        {
            Assert.NotEmpty(Use(s, Flesh));
            Assert.Equal((2 * n, (byte)0), (RingOf(s).Quality, RingOf(s).QualityType!.Row));
        }
        Assert.Empty(Use(s, Flesh));                                                   // the highest
        Assert.Equal([("life", 12), ("mana", 10)], Poe2ItemProperties.Stats(RingOf(s), Ring, Table, null));
        Assert.NotEmpty(Use(s, Neural));
        Assert.Equal((2, (byte)1), (RingOf(s).Quality, RingOf(s).QualityType!.Row));
        Assert.Equal([("life", 10), ("mana", 10)], Poe2ItemProperties.Stats(RingOf(s), Ring, Table, null));
    }

    // CurrencyItems.FullStack_BaseItemType: ten shards are the orb, nine are not; a click that fills the stack is enough.
    [Fact]
    public void A_full_stack_of_shards_becomes_its_orb()
    {
        var shard = Orb("Metadata/Items/Currency/CurrencyUpgradeToMagicShard", 0x606) with { MaxStack = 10 };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), itemTypes: new[] { shard, Exalt }.ToDictionary(t => t.Id),
            items: [new(Main, 0, 0, shard.Hash, 9), new(Main, 3, 0, shard.Hash, 1)], mods: Table, random: new Random(1))
        { CraftingData = new(new Dictionary<string, int>(), [], []) { Shards = new Dictionary<string, (int, string)> { [shard.Id] = (10, Exalt.Id) } } };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Tick(0.1);
        Assert.Equal([9, 1], s.MainInventory.Select(e => (int)e.Item.StackSize));
        s.Handle(Convert.FromHexString("003900" + Main.ToString("X8") + s.MainInventory[1].Id.ToString("X8") + "00000000FF0000"), 0.2);
        s.Handle(Convert.FromHexString("003800" + Main.ToString("X8") + "0000000000000000" + "00FF0000"), 0.3);
        s.Tick(0.4);
        s.Tick(0.4 + InstanceSessionPoe2.ShardsSettleSeconds + 0.01);
        var orb = Assert.Single(s.MainInventory);
        Assert.Equal((Exalt.Hash, (ushort)1, (byte)0), (orb.Item.TypeHash, orb.Item.StackSize, orb.X));
        Assert.Equal(Exalt.Hash, Assert.Single(s.SavedItems).TypeHash);
    }

    // The orb joins a stack of its own that has room, the fuller cells of the bag left alone; beside a full stack it takes the shards' place.
    [Theory]
    [InlineData(4, 5)]
    [InlineData(20, 1)]
    public void The_shards_orb_joins_its_stack(int had, int has)
    {
        var shard = Orb("Metadata/Items/Currency/CurrencyUpgradeToMagicShard", 0x606) with { MaxStack = 10 };
        var orbs = Exalt with { MaxStack = 20 };
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), itemTypes: new[] { shard, orbs }.ToDictionary(t => t.Id),
            items: [new(Main, 0, 0, shard.Hash, 10), new(Main, 3, 0, orbs.Hash, had)], mods: Table, random: new Random(1))
        { CraftingData = new(new Dictionary<string, int>(), [], []) { Shards = new Dictionary<string, (int, string)> { [shard.Id] = (10, orbs.Id) } } };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        s.Tick(0.1);
        s.Tick(0.2);
        Assert.DoesNotContain(s.MainInventory, e => e.Item.TypeHash == shard.Hash);
        Assert.Equal(had + 1, s.MainInventory.Sum(e => (int)e.Item.StackSize));
        Assert.Equal(had == 20 ? 2 : 1, s.MainInventory.Count);
        Assert.Contains(s.MainInventory, e => e.Item.StackSize == has && e.X == (had == 20 ? 0 : 3));
    }

    // Web, 1.0.0 (Poe2Crafting.Numbers.cs): 5 % at item level 30, 2 % at 60, 1 % above 80, whatever the rarity.
    [Theory]
    [InlineData(1, 5)] [InlineData(30, 5)] [InlineData(31, 4)] [InlineData(35, 4)] [InlineData(36, 3)] [InlineData(43, 3)] [InlineData(44, 2)] [InlineData(60, 2)]
    [InlineData(61, 1)] [InlineData(82, 1)] [InlineData(100, 1)]
    public void Quality_per_use_goes_by_the_item_level(byte level, int amount)
    {
        foreach (byte rarity in new byte[] { 0, 1, 2 })
        {
            var s = Enter(1, RareRing(level) with { Rarity = rarity }, new SavedItem(Main, 3, 2, Flesh.Hash, 2));
            Assert.NotEmpty(Use(s, Flesh));
            Assert.Equal(amount, RingOf(s).Quality);
        }
    }

    static readonly Poe2Items.ItemType TransmuteShard = Orb("Metadata/Items/Currency/CurrencyUpgradeToMagicShard", 0x606) with { MaxStack = 10 },
        Splinter = Orb("Metadata/Items/Currency/CurrencyBreachShard", 0x607) with { MaxStack = 300 };

    // A session with a normal tab (0x800) and a bought Currency tab (0x804): slots for the shard, its orb and a spare one.
    static InstanceSessionPoe2 WithStash(List<IReadOnlyList<SavedItem>>? stashes, params SavedItem[] stash)
    {
        const byte currency = InstanceStashTabsPoe2.CurrencyStash;
        var layouts = new Poe2StashLayouts([new(0, "NormalStash", 12, 12), new(currency, "CurrencyStash", 53, 4)], [("StashTab", 0), ("CurrencyTab", currency)],
            new Dictionary<byte, IReadOnlyList<Poe2StashLayouts.Slot>> { [currency] = [new(0, Exalt.Id, Exalt.Id, 1, 1), new(1, TransmuteShard.Id, TransmuteShard.Id, 1, 1), new(2, Splinter.Id, Splinter.Id, 1, 1)] },
            new Dictionary<byte, IReadOnlySet<string>> { [currency] = new HashSet<string> { Exalt.Id, TransmuteShard.Id, Splinter.Id } }, new Dictionary<string, int> { [Exalt.Id] = 5000, [Splinter.Id] = 5000 });
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), itemTypes: new[] { TransmuteShard, Splinter, Exalt }.ToDictionary(t => t.Id),
            mods: Table, random: new Random(1), stash: stash, stashLayouts: layouts, stashTabs: [new(currency, "C")], onStashMove: stashes is null ? null : (_, saved) => stashes.Add(saved))
        { CraftingData = new(new Dictionary<string, int>(), [], []) { Shards = new Dictionary<string, (int, string)> { [TransmuteShard.Id] = (10, Exalt.Id), [Splinter.Id] = (300, Exalt.Id) } } };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }

    static (uint, int, byte)[] Tab(InstanceSessionPoe2 s, int tab) => [.. s.StashTab(tab).Select(e => (e.Item.TypeHash, (int)e.Item.StackSize, e.X)).OrderBy(e => e.X)];

    // CurrencyTab_StackSize 0: a tab keeps no more than a stack of the orbs' shards, so a full one becomes the orb there too, in a
    // Currency tab in the orb's own slot. The splinters (5000) are kept there.
    [Fact]
    public void A_full_stack_of_shards_becomes_its_orb_in_the_stash_too()
    {
        var saves = new List<IReadOnlyList<SavedItem>>();
        var s = WithStash(saves, new(0x800, 4, 0, TransmuteShard.Hash, 10), new(0x800, 5, 0, TransmuteShard.Hash, 9),
            new(0x804, 0, 0, Exalt.Hash, 7), new(0x804, 1, 0, TransmuteShard.Hash, 10), new(0x804, 2, 0, Splinter.Hash, 300));
        var sent = s.Tick(0.1).Where(m => Convert.ToHexString(m, 0, 2) == "00DE").ToList();
        Assert.Equal(3, sent.Count);                                                   // the normal tab's change; the slot emptied, the orb's slot grown
        Assert.Equal([(Exalt.Hash, 1, 4), (TransmuteShard.Hash, 9, 5)], Tab(s, 0));
        Assert.Equal([(Exalt.Hash, 8, 0), (Splinter.Hash, 300, 2)], Tab(s, 4));
        Assert.Equal([(0x800u, Exalt.Hash, 1), (0x800u, TransmuteShard.Hash, 9), (0x804u, Exalt.Hash, 8), (0x804u, Splinter.Hash, 300)],
            Assert.Single(saves).Select(i => (i.InventoryId, i.TypeHash, i.Stack)).Order());
        Assert.DoesNotContain(s.Tick(0.2), m => Convert.ToHexString(m, 0, 2) == "00DE");
        // The orb's slot is full: the shards stay.
        var full = WithStash(null, new(0x804, 0, 0, Exalt.Hash, 5000), new(0x804, 1, 0, TransmuteShard.Hash, 10));
        full.Tick(0.1);
        Assert.Equal([(Exalt.Hash, 5000, 0), (TransmuteShard.Hash, 10, 1)], Tab(full, 4));
    }

    // "At 20% quality, this omen multiplies the weight of the corresponding tagged modifiers by 5x"
    // (web:poe2wiki.net/wiki/Omen_of_Catalysing_Exaltation), and the quality is gone.
    [Fact]
    public void The_catalysing_omen_spends_the_quality_for_five_times_the_weight()
    {
        int life = 0, fire = 0;
        for (int seed = 0; seed < 1500; seed++)
        {
            var item = Poe2Items.Create(Ring) with { Rarity = ItemRarity.Rare, ItemLevel = 1, Quality = 20, QualityType = Data.Catalysts[0].Kind };
            var made = Poe2Crafting.Apply(Exalt.Id, item, Ring, new(Table, new Random(seed)) { Data = Data, Omens = [Omen.Id] })!;
            Assert.Equal([Poe2Crafting.OmenCatalysing], made.OmensUsed);
            Assert.Equal((0, null), (made.Item.Quality, made.Item.QualityType));
            ushort hash = Assert.Single(made.Item.Mods).Hash;
            if (hash == LifeLow.Hash) life++; else if (hash == Fire.Hash) fire++;
        }
        // Life 5000, mana 1000, fire 1000: 1071 and 214 of 1500; four standard deviations.
        Assert.InRange(life, 1001, 1141);
        Assert.InRange(fire, 160, 268);
        // Without such a quality the omen is not used.
        var plain = Poe2Crafting.Apply(Exalt.Id, Poe2Items.Create(Ring) with { Rarity = ItemRarity.Rare }, Ring, new(Table, new Random(1)) { Data = Data, Omens = [Omen.Id] })!;
        Assert.Null(plain.OmensUsed);
    }
}
