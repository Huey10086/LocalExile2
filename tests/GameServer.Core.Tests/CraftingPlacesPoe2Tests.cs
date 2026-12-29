using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using ItemRecord = GameServer.Core.Protocol.Instance.Item;

namespace GameServer.Core.Tests;

/// <summary>Where an item lies and what it says of itself when a currency is used on it: jewels in the passive tree, the cells of the special
/// stash tabs, items that can be modified while corrupted, corrupted items not identified yet; and the shards' own exchange.</summary>
[Collection(SharedState.Name)]
public class CraftingPlacesPoe2Tests : SharedState
{
    const uint Main = 1, Tree = 24, Tab4 = 0x804;
    static readonly Lazy<Poe2CraftingData> Loaded = new(() => Poe2CraftingData.Load(PresetWorldPoe2.Table("crafting.json")));
    static Poe2CraftingData Data => Loaded.Value;
    static bool Ready => ItemWorldPoe2.Ready && Data.Tiered.Count > 0;

    public CraftingPlacesPoe2Tests() { if (ItemWorldPoe2.Ready) Poe2Uniques.Current = ItemWorldPoe2.Uniques; }

    static uint Hash(string id) => ItemWorldPoe2.Types[id].Hash;
    static Poe2Items.ItemType TypeOf(uint hash) => ItemWorldPoe2.Types.Values.First(t => t.Hash == hash);
    static SavedItem Orb(string id, int count, byte x = 11, byte y = 4) => new(Main, x, y, Hash(id), count);

    static Poe2Crafting.Context With(int seed) => new(ItemWorldPoe2.Mods, new Random(seed))
    {
        Data = Data, TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id), Uniques = ItemWorldPoe2.Uniques,
        TypeByHash = hash => ItemWorldPoe2.Types.Values.FirstOrDefault(t => t.Hash == hash), GemLevel = _ => (10, 20),
    };

    static ItemRecord Unique(string name) => ItemWorldPoe2.Uniques.Create(name, ItemWorldPoe2.Types, new Random(1), 80)! with { Identified = true };

    static IReadOnlyList<byte[]> UseOn(InstanceSessionPoe2 s, string orb, uint inventory, uint target) =>
        s.Handle(Convert.FromHexString($"008F00{Main:X8}{s.MainInventory.First(e => e.Item.TypeHash == Hash(orb)).Id:X8}{inventory:X8}{target:X8}"), 1);

    static int Count(InstanceSessionPoe2 s, string id) => s.MainInventory.Where(e => e.Item.TypeHash == Hash(id)).Sum(e => e.Item.StackSize);

    // The older rules' Vaal Orb offered the reroll for modifiers that have no ranges there, and the use ended with an exception.
    [Fact]
    public void The_older_vaal_orb_rule_rerolls_only_what_has_ranges()
    {
        if (!Ready) return;
        Poe2Crafting.Rules = false;
        var item = Unique("Glimpse of Chaos");
        for (int seed = 0; seed < 40; seed++)
        {
            var made = Poe2Crafting.Apply(Poe2Crafting.VaalOrb, item, TypeOf(item.TypeHash), With(seed))!.Item;
            Assert.True(made.Corrupted);
            Assert.Equal(item.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => string.Join(',', m.Values)),
                made.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => string.Join(',', m.Values)));
        }
        // A rare item's have them: some seed rerolls.
        var life = ItemWorldPoe2.Mods.ById("IncreasedLife1")!;
        var type = ItemWorldPoe2.Plain("Body Armour");
        var rare = Poe2Items.Create(type) with { Rarity = ItemRarity.Rare, ItemLevel = 80, Mods = [new(ModSection.Explicit, life.Hash, [life.Stats[0].Min - 1])] };
        Assert.Contains(Enumerable.Range(0, 40), seed => Poe2Crafting.Apply(Poe2Crafting.VaalOrb, rare, type, With(seed))!.Item.Mods.Any(m => m.Hash == life.Hash && m.Values[0] >= life.Stats[0].Min));
    }

    // Glimpse of Chaos, "Can be modified while Corrupted": it is corrupted all the same to what asks for a corrupted item.
    [Fact]
    public void A_corrupted_item_that_can_be_modified_is_corrupted_to_what_asks_for_it()
    {
        if (!Ready) return;
        var item = Unique("Glimpse of Chaos") with { Corrupted = true };
        var type = TypeOf(item.TypeHash);
        for (int seed = 0; seed < 20; seed++)
        {
            var twice = Poe2Crafting.Apply(Poe2Crafting.ArchitectsOrb, item, type, With(seed));
            Assert.NotNull(twice);
            Assert.True(twice.Kind == Poe2Crafting.OutcomeKind.Destroyed || twice.Item is { Corrupted: true, TwiceCorrupted: true });
            // The client's check of the Vaal Orb lets the stat count (0x14214ed90): again and again.
            Assert.True(Poe2Crafting.Apply(Poe2Crafting.VaalOrb, item, type, With(seed))!.Item.Corrupted);
        }
        Assert.Null(Poe2Crafting.Apply(Poe2Crafting.ArchitectsOrb, item with { Corrupted = false }, type, With(1)));
        Assert.Null(Poe2Crafting.Apply(Poe2Crafting.ArchitectsOrb, item with { TwiceCorrupted = true }, type, With(1)));
    }

    // The client's check of the scroll (0x14214d6b0) asks for modifiers and an item not identified yet.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_scroll_of_wisdom_identifies_a_corrupted_item(bool corrupted)
    {
        if (!Ready) return;
        var ring = ItemWorldPoe2.Plain("Ring");
        var life = ItemWorldPoe2.Mod("IncreasedLife1");
        var item = Poe2Items.Create(ring) with { Rarity = ItemRarity.Magic, ItemLevel = 80, Identified = false, Corrupted = corrupted, Mods = [new(ModSection.Explicit, life.Hash, [.. life.Values])] };
        foreach (var made in new[] { Poe2Currency.Apply(Poe2Currency.ScrollOfWisdom, item, ring, ItemWorldPoe2.Mods, new Random(1)),
            Poe2Crafting.Apply(Poe2Currency.ScrollOfWisdom, item, ring, With(1))?.Item })
        {
            Assert.NotNull(made);
            Assert.Equal((true, corrupted), (made.Identified, made.Corrupted));
        }
        // Nor about a mirrored copy.
        Assert.True(Poe2Crafting.Apply(Poe2Currency.ScrollOfWisdom, item with { Mirrored = true }, ring, With(1))!.Item is { Identified: true, Mirrored: true });
        Assert.Null(Poe2Crafting.Apply(Poe2Currency.ScrollOfWisdom, item with { Identified = true }, ring, With(1)));
        // The last scroll, in a full bag.
        var s = Session([new(Main, 0, 0, ring.Hash, 1, 80, (byte)ItemRarity.Magic, 1, [life], Unidentified: true, Craft: new(Corrupted: corrupted)), Orb(Poe2Currency.ScrollOfWisdom, 1), .. Full(new(0, 0), new(11, 4))]);
        int before = s.MainInventory.Count;
        Assert.NotEmpty(UseOn(s, Poe2Currency.ScrollOfWisdom, Main, s.MainInventory.Single(e => e.Item.TypeHash == ring.Hash).Id));
        Assert.True(s.MainInventory.Single(e => e.Item.TypeHash == ring.Hash).Item.Identified);
        Assert.Equal((before - 1, 0), (s.MainInventory.Count, Count(s, Poe2Currency.ScrollOfWisdom)));
    }

    // One-cell filler in every cell of the bag but these.
    static IEnumerable<SavedItem> Full(params (int X, int Y)[] but) =>
        from x in Enumerable.Range(0, 12) from y in Enumerable.Range(0, 5) where !but.Contains((x, y))
        select new SavedItem(Main, (byte)x, (byte)y, Hash("Metadata/Items/SoulCores/RuneFire"), 10);

    static InstanceSessionPoe2 Session(IEnumerable<SavedItem> items, int seed = 1, Poe2StashLayouts? layouts = null, IEnumerable<SavedItem>? stash = null, byte tab = 0,
        List<IReadOnlyList<SavedItem>>? stashes = null, List<IReadOnlyList<SavedItem>>? bags = null)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), itemTypes: ItemWorldPoe2.Types, items: items, mods: ItemWorldPoe2.Mods, random: new Random(seed),
            stash: stash, stashLayouts: layouts, stashTabs: layouts is null ? null : [new(tab, "T")], onStashMove: (_, saved) => stashes?.Add(saved), onItems: saved => bags?.Add(saved))
        { CraftingData = Data };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return s;
    }

    // --- a jewel in the passive tree -------------------------------------------------------------------------------------------------------------

    const ushort Socket = 36578, AttackDamage = 7096;
    const byte Cell = 31;

    static InstanceSessionPoe2 InTree(SavedItem jewel, string orb, int count, params ushort[] nodes)
    {
        var s = PresetWorldPoe2.WithTree(CharacterClass.Mercenary, [Socket, .. nodes.Select(n => (int)n)], items: [jewel, Orb(orb, count)]);
        s.CraftingData = Data;
        return s;
    }

    static SavedItem Ruby(int attack, bool corrupted = false) => new(Tree, Cell, 0, Hash("Metadata/Items/Jewels/JewelStr"), 1, 80, (byte)ItemRarity.Magic, 1, [new(AttackDamage, [attack])],
        Craft: corrupted ? new(Corrupted: true) : null);

    [Theory]
    [InlineData(Poe2Crafting.VaalOrb)]
    [InlineData(Poe2Crafting.ArchitectsOrb)]
    [InlineData(Poe2Crafting.HinekorasLock)]
    public void A_jewel_in_the_tree_is_refused_what_a_worn_item_is(string orb)
    {
        if (!Ready) return;
        var s = InTree(Ruby(5, corrupted: orb == Poe2Crafting.ArchitectsOrb), orb, 1);
        s.HinekorasLock = true;
        string before = Convert.ToHexString(s.TreeJewels.Single().Item.Payload());
        Assert.Empty(UseOn(s, orb, Tree, s.TreeJewels.Single().Id));
        Assert.Equal((before, 1), (Convert.ToHexString(s.TreeJewels.Single().Item.Payload()), Count(s, orb)));
    }

    [Fact]
    public void A_changed_jewel_in_the_tree_counts_at_once()
    {
        if (!Ready) return;
        var s = InTree(Ruby(1), Poe2Crafting.DivineOrb, 1);
        Assert.Equal(1, s.PlayerStatBag().GetValueOrDefault("attack_damage_+%"));
        var sent = UseOn(s, Poe2Crafting.DivineOrb, Tree, s.TreeJewels.Single().Id);
        var jewel = s.TreeJewels.Single();
        Assert.Equal((Cell, 0), (jewel.X, Count(s, Poe2Crafting.DivineOrb)));
        int now = jewel.Item.Mods.Single(m => m.Hash == AttackDamage).Values[0];
        Assert.True(now > 1);
        Assert.Equal(now, s.PlayerStatBag().GetValueOrDefault("attack_damage_+%"));
        // What a jewel put in sends besides the two grids.
        static HashSet<string> Beside(IEnumerable<byte[]> sent) => [.. sent.Select(m => Convert.ToHexString(m, 0, 2)).Where(id => id != "00DE")];
        var placed = PresetWorldPoe2.WithTree(CharacterClass.Mercenary, [Socket], items: [Ruby(now) with { InventoryId = Main, X = 0 }]);
        placed.Handle(Convert.FromHexString($"002A00{Main:X8}{placed.MainInventory[0].Id:X8}000000"), 1);
        var put = Beside(placed.Handle(Convert.FromHexString($"002C00{Tree:X8}{(uint)Cell:X8}00000000000000"), 1));
        Assert.Single(placed.TreeJewels);
        Assert.NotEmpty(put);
        Assert.Subset(Beside(sent), put);
    }

    // From Nothing: passives round the keystone it names hang on it. Another keystone would leave them loose: refused, nothing spent (ours).
    [Fact]
    public void A_jewel_that_passives_hang_on_keeps_them()
    {
        if (!Ready) return;
        var jewels = PresetWorldPoe2.PassiveTree.Jewels;
        var unique = ItemWorldPoe2.Uniques.ByName("From Nothing")!;
        ushort keystone = (ushort)unique.Mods.Single().Stats[0].Pick![0];
        ushort inside = jewels.Keystones[keystone].Last(n => n.Distance <= 840 && PresetWorldPoe2.Passives.Find(n.Node) is { Keystone: false, JewelSocket: false }
            && PresetWorldPoe2.PassiveTree.Find(n.Node) is { Ascendancy: null }).Node;
        var made = Unique("From Nothing");
        var s = InTree(new(Tree, Cell, 0, made.TypeHash, 1, 80, (byte)ItemRarity.Unique, 1, [new(50631, [keystone, 1000])], Name: [.. made.NameWords]), Poe2Crafting.DivineOrb, 10, inside);
        for (int i = 0; i < 10; i++)
        {
            int orbs = Count(s, Poe2Crafting.DivineOrb);
            if (orbs == 0) break;
            var old = s.TreeJewels.Single();
            bool used = UseOn(s, Poe2Crafting.DivineOrb, Tree, old.Id).Count > 0;
            Assert.Equal(used ? orbs - 1 : orbs, Count(s, Poe2Crafting.DivineOrb));
            Assert.Equal(keystone, s.TreeJewels.Single().Item.Mods.Single().Values[0]);
        }
        s.Handle(Convert.FromHexString($"002A00{Tree:X8}{s.TreeJewels.Single().Id:X8}000000"), 3);
        Assert.Single(s.TreeJewels);                                                 // still held by the passive
    }

    // --- the Salvage Bench ---------------------------------------------------------------------------------------------------------------------

    // It started from the same seed in every session. ServerRandom gives the process' own generator, in the tests a seeded one.
    [Fact]
    public void The_salvage_bench_rolls_by_the_servers_generator()
    {
        var (before, own) = (ServerRandom.Create, new Random(7));
        try
        {
            ServerRandom.Create = () => own;
            Assert.Same(own, new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58)).SalvageRandom);
        }
        finally { ServerRandom.Create = before; }
    }

    // --- stash tabs with cells of their own ----------------------------------------------------------------------------------------------------

    static string Waystone(int tier) => $"Metadata/Items/Maps/MapKeyTier{tier}";

    static Poe2StashLayouts MapTab() => new([new(0, "NormalStash", 12, 12), new(5, "MapStash", 12, 8)], [("MapTab", 5)], new Dictionary<byte, IReadOnlyList<Poe2StashLayouts.Slot>>(),
        new Dictionary<byte, IReadOnlySet<string>> { [5] = Enumerable.Range(4, 3).Select(Waystone).ToHashSet() }, tabStacks: new Dictionary<string, int>(),
        mapTiers: [new(4, "IV", "Map"), new(5, "V", "Map"), new(6, "VI", "Map")], waystones: Enumerable.Range(4, 3).ToDictionary(Waystone, t => t), uniqueTypes: [], uniqueSlots: []);

    static readonly uint TierFive = InstanceStashPoe2.SubStashInventoryId(4, 6);

    static SavedItem Tier5() => new(TierFive, 3, 4, Hash(Waystone(5)), 1, 80, (byte)ItemRarity.Magic, 1, [ItemWorldPoe2.Mod(ItemWorldPoe2.Mods.Mods.First(m =>
        m.Domain == Poe2ModTable.WaystoneDomain && m.Stats.Count > 0).Id)]);

    // A Vaal Orb may make a waystone of another tier: the page of the old one does not hold it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // a full bag, but the last orb's cell
    public void A_waystone_of_another_tier_leaves_the_page_for_the_bag(bool last)
    {
        if (!Ready) return;
        int moved = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            var (stashes, bags) = (new List<IReadOnlyList<SavedItem>>(), new List<IReadOnlyList<SavedItem>>());
            var s = Session([Orb(Poe2Crafting.VaalOrb, last ? 1 : 2), .. last ? Full((11, 4)) : []], seed, MapTab(), [Tier5()], 5, stashes, bags);
            int before = s.MainInventory.Count;
            Assert.NotEmpty(UseOn(s, Poe2Crafting.VaalOrb, TierFive, s.SubStashItems(4, Poe2StashLayouts.MapKey(5, 0)).Single().Id));
            Assert.Equal(last ? 0 : 1, Count(s, Poe2Crafting.VaalOrb));
            var (page, bag) = (s.SubStashItems(4, Poe2StashLayouts.MapKey(5, 0)), s.MainInventory.Where(e => TypeOf(e.Item.TypeHash).Id.StartsWith("Metadata/Items/Maps/", StringComparison.Ordinal)).ToList());
            var made = Assert.Single(page.Concat(bag));
            Assert.True(made.Item.Corrupted);
            bool same = made.Item.TypeHash == Hash(Waystone(5));
            Assert.Equal((same ? 1 : 0, same ? 0 : 1), (page.Count, bag.Count));
            if (same) { Assert.Equal((3, 4), (made.X, made.Y)); continue; }
            moved++;
            if (last) Assert.Equal((11, 4, before), (made.X, made.Y, s.MainInventory.Count));
            // The bag and the stash in one write, and both as they are.
            Assert.Empty(bags);
            Assert.DoesNotContain(Assert.Single(stashes), i => i.InventoryId == TierFive);
            Assert.Contains(s.SavedItems, i => i.TypeHash == made.Item.TypeHash);
        }
        Assert.InRange(moved, 1, 59);
    }

    // Without room in the bag nothing is drawn: the refusal says nothing of what would have come, and nothing is spent.
    [Fact]
    public void Without_room_in_the_bag_a_waystone_on_its_page_is_not_corrupted()
    {
        if (!Ready) return;
        for (int seed = 0; seed < 20; seed++)
        {
            var s = Session([Orb(Poe2Crafting.VaalOrb, 2), .. Full((11, 4))], seed, MapTab(), [Tier5()], 5);
            Assert.Empty(UseOn(s, Poe2Crafting.VaalOrb, TierFive, s.SubStashItems(4, Poe2StashLayouts.MapKey(5, 0)).Single().Id));
            var kept = Assert.Single(s.SubStashItems(4, Poe2StashLayouts.MapKey(5, 0)));
            Assert.Equal((false, 2, 60), (kept.Item.Corrupted, Count(s, Poe2Crafting.VaalOrb), s.MainInventory.Count));
        }
    }

    // A Unique tab's cell is its one unique's.
    [Fact]
    public void Another_unique_leaves_the_cell_of_the_first()
    {
        if (!Ready) return;
        var first = Unique("Lifesprig");
        var type = TypeOf(first.TypeHash);
        var other = ItemWorldPoe2.Uniques.All.Where(u => u.Name != "Lifesprig").Select(u => ItemWorldPoe2.Uniques.Create(u.Name, ItemWorldPoe2.Types, new Random(1), 80))
            .First(i => i is not null && TypeOf(i.TypeHash).ClassName == type.ClassName)!;
        var layouts = new Poe2StashLayouts([new(0, "NormalStash", 12, 12), new(4, "UniqueStash", 146, 4)], [("UniqueTab", 4)], new Dictionary<byte, IReadOnlyList<Poe2StashLayouts.Slot>>(),
            new Dictionary<byte, IReadOnlySet<string>>(), tabStacks: new Dictionary<string, int>(), mapTiers: [], waystones: new Dictionary<string, int>(),
            uniqueTypes: [new(5, "Wand", "Wand", 1, 4, false)], uniqueSlots: [new(first.NameWords[0], first.VisualIdentity, 5, 4, 0, type.Width, type.Height, false)]);
        var key = Poe2StashLayouts.UniqueKey(5);
        uint page = InstanceStashPoe2.SubStashInventoryId(4, 5);
        var saved = new SavedItem(page, 4, 0, first.TypeHash, 1, 80, (byte)ItemRarity.Unique, 1, [.. first.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => new SavedMod(m.Hash, [.. m.Values]))],
            Name: [.. first.NameWords]);
        foreach (bool full in new[] { false, true })
        {
            var s = Session([Orb(Poe2Crafting.VaalCultivationOrb, 2), .. full ? Full((11, 4)) : []], 1, layouts, [saved], 4);
            s.ClassUniqueRoller = (_, _, _) => other;
            s.ClassUniqueBases = _ => [type, TypeOf(other.TypeHash)];
            var before = s.SubStashItems(4, key).Single();
            Assert.Equal(!full, UseOn(s, Poe2Crafting.VaalCultivationOrb, page, before.Id).Count > 0);
            Assert.Equal(full ? 2 : 1, Count(s, Poe2Crafting.VaalCultivationOrb));
            if (full) { Assert.Equal(before.Item.NameWords, Assert.Single(s.SubStashItems(4, key)).Item.NameWords); continue; }
            Assert.Empty(s.SubStashItems(4, key));
            Assert.Equal(other.NameWords, Assert.Single(s.MainInventory, e => e.Item.TypeHash == other.TypeHash).Item.NameWords);
        }
    }

    // A tablet's slot takes that tablet.
    [Fact]
    public void A_tablet_of_another_kind_leaves_its_slot()
    {
        if (!Ready || Data.Tablets.Count < 2) return;
        string first = Data.Tablets[0];
        const byte tab = 3;
        var layouts = new Poe2StashLayouts([new(0, "NormalStash", 12, 12), new(tab, "CurrencyStash", 53, 4)], [("CurrencyTab", tab)],
            new Dictionary<byte, IReadOnlyList<Poe2StashLayouts.Slot>> { [tab] = [.. Data.Tablets.Select((id, i) => new Poe2StashLayouts.Slot(i, id, id, 1, 1))] },
            new Dictionary<byte, IReadOnlySet<string>> { [tab] = Data.Tablets.ToHashSet() }, new Dictionary<string, int>());
        int moved = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            var s = Session([Orb(Poe2Crafting.AncientInfuser, 2)], seed, layouts, [new(Tab4, 0, 0, Hash(first), 1, 80, 0, 1, [])], tab);
            if (UseOn(s, Poe2Crafting.AncientInfuser, Tab4, s.StashTab(4).Single().Id).Count == 0) { Assert.Equal(2, Count(s, Poe2Crafting.AncientInfuser)); Assert.Single(s.StashTab(4)); continue; }
            Assert.Equal(1, Count(s, Poe2Crafting.AncientInfuser));
            Assert.All(s.StashTab(4), e => Assert.Equal(Hash(first), e.Item.TypeHash));
            var there = s.MainInventory.Where(e => Data.Tablets.Contains(TypeOf(e.Item.TypeHash).Id)).ToList();
            Assert.InRange(there.Count + s.StashTab(4).Count, 0, 1);                 // none: the infuser destroys some
            moved += there.Count;
        }
        Assert.True(moved > 0);
    }

    // --- shards --------------------------------------------------------------------------------------------------------------------------------

    sealed class Asked(IReadOnlyDictionary<string, (int, string)> of) : IReadOnlyDictionary<string, (int, string)>
    {
        public int Times;
        public (int, string) this[string key] => of[key];
        public IEnumerable<string> Keys => of.Keys;
        public IEnumerable<(int, string)> Values => of.Values;
        public int Count => of.Count;
        public bool ContainsKey(string key) => of.ContainsKey(key);
        public bool TryGetValue(string key, out (int, string) value) { Times++; return of.TryGetValue(key, out value); }
        public IEnumerator<KeyValuePair<string, (int, string)>> GetEnumerator() => of.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    const string Shard = "Metadata/Items/Currency/CurrencyUpgradeToMagicShard";

    [Fact]
    public void Shards_are_looked_for_after_a_change_and_become_their_orb_however_they_were_filled()
    {
        if (!Ready || !Data.Shards.TryGetValue(Shard, out var full)) return;
        uint whole = Hash(full.Item), shard = Hash(Shard);
        (InstanceSessionPoe2, Asked) World(params SavedItem[] items)
        {
            var asked = new Asked(Data.Shards);
            var s = Session(items.Where(i => i.InventoryId == Main), layouts: new([new(0, "NormalStash", 12, 12)], [("StashTab", 0)], new Dictionary<byte, IReadOnlyList<Poe2StashLayouts.Slot>>(),
                new Dictionary<byte, IReadOnlySet<string>>(), new Dictionary<string, int>()), stash: items.Where(i => i.InventoryId != Main));
            s.CraftingData = new(new Dictionary<string, int>(), [], []) { Shards = asked };
            return (s, asked);
        }
        SavedItem Shards(uint inventory, byte x, int count) => new(inventory, x, 0, shard, count);
        void Becomes(InstanceSessionPoe2 s, uint inventory, double at)
        {
            s.Tick(at).ToList();
            var items = inventory == Main ? s.MainInventory : s.StashTab(0);
            Assert.Equal((whole, (ushort)1), (Assert.Single(items).Item.TypeHash, items[0].Item.StackSize));
            Assert.DoesNotContain(s.MainInventory.Concat(s.StashTab(0)), e => e.Item.TypeHash == shard);
        }

        // Nothing changes: looked at once.
        var (still, times) = World(Shards(Main, 0, full.Count - 1), Shards(0x800, 0, full.Count - 1));
        for (int i = 1; i < 6; i++) still.Tick(i * 0.1).ToList();
        int first = times.Times;
        for (int i = 6; i < 60; i++) still.Tick(i * 0.1).ToList();
        Assert.Equal((first, true), (times.Times, first >= 2));

        // Filled from a save.
        Becomes(World(Shards(Main, 0, full.Count)).Item1, Main, 0.1);
        Becomes(World(Shards(0x800, 0, full.Count)).Item1, 0x800, 0.1);
        // Filled while the client looks: it is shown the full stack for a moment, then the orb.
        void BecomesAfterAMoment(InstanceSessionPoe2 s, uint inventory, double at)
        {
            s.Tick(at).ToList();
            s.Tick(at + InstanceSessionPoe2.ShardsSettleSeconds - 0.01).ToList();
            var shards = Assert.Single(inventory == Main ? s.MainInventory : s.StashTab(0));
            Assert.Equal((shard, full.Count), (shards.Item.TypeHash, (int)shards.Item.StackSize));
            Becomes(s, inventory, at + InstanceSessionPoe2.ShardsSettleSeconds + 0.01);
        }

        // By a click, one stack put on the other.
        var (s, _) = World(Shards(Main, 0, full.Count - 1), Shards(Main, 3, 1));
        for (int i = 1; i < 6; i++) s.Tick(i * 0.1).ToList();
        s.Handle(Convert.FromHexString($"002A00{Main:X8}{s.MainInventory.Single(e => e.X == 3).Id:X8}000000"), 1);
        s.Handle(Convert.FromHexString($"002C00{Main:X8}0000000000000000000000"), 1.1);
        BecomesAfterAMoment(s, Main, 1.2);
        // By a Ctrl + click into the stash, whose tab was looked at before, and back into the bag.
        (s, _) = World(Shards(0x800, 0, full.Count - 1), Shards(Main, 3, 1));
        for (int i = 1; i < 6; i++) s.Tick(i * 0.1).ToList();
        Assert.NotEmpty(s.Handle(new Protocol.Login.LoginWriter().U16(InstanceStashPoe2.QuickDepositId).U8(0).U16(0).U32(s.MainInventory.Single().Id).U8(0).U16(0).RawU64(0).ToArray(), 1));
        BecomesAfterAMoment(s, 0x800, 1.2);
        (s, _) = World(Shards(Main, 0, full.Count - 1), Shards(0x800, 3, 1));
        for (int i = 1; i < 6; i++) s.Tick(i * 0.1).ToList();
        Assert.NotEmpty(s.Handle(new Protocol.Login.LoginWriter().U16(InstanceStashPoe2.QuickWithdrawId).U8(0).U16(0).U32(s.StashTab(0).Single().Id).U8(0).U16(0).ToArray(), 1));
        BecomesAfterAMoment(s, Main, 1.2);
    }
}
