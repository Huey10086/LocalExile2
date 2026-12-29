using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class JewelSocketsPoe2Tests : SharedState
{
    const uint Main = 1, Hand = 3, Tab = 0x800;
    static readonly Poe2Items.ItemType Blade = new("PrimordialBlade", 2019, "Primordial Blade", 168880640, 2, 4, 90, 4959,
        ["Base", "LocalStats", "Mods", "AttributeRequirements", "Wieldable", "Weapon", "Quality", "Sockets"],
        ItemClass: 15, Stance: 6, Weapon: new(64, 119, 800, 16, 700), Attack: new(280, 240), Wieldable: 8,
        ClassName: "Two Hand Sword", Tags: ["twohand", "sword"],
        Implicits: [new("SwordImplicitBejewelledDummyStat1", 28411, [new("dummy_display_stat_bejewelled_base", 1, 1)])], RuneSockets: 2);
    static readonly Poe2Items.ItemType Ruby = new("Metadata/Items/Jewels/JewelStr", 624, "Ruby", 1074674360, 1, 1, 20, 51176,
        ["Base", "LocalStats", "Mods"], ItemClass: 42, ClassName: "Jewel");
    static readonly Poe2Items.ItemType Sword = Blade with { Id = "Sword", Hash = 1012345, Implicits = null };
    static readonly Poe2Items.ItemType Rune = new("Rune", 3000, "Desert Rune", 123456, 1, 1, 1, 101, ["Base", "Stack", "SoulCore"], 10,
        Socketable: new(15, "Rune", true, [new("Martial Weapon", [], [new("local_minimum_added_fire_damage", 7),
            new("local_maximum_added_fire_damage", 11)])]));
    static readonly Poe2Items.ItemType Emerald = Ruby with { Id = "Emerald", Name = "Emerald", Hash = 1074674361 };
    static readonly Poe2Items.ItemType OtherRune = Rune with { Id = "OtherRune", Name = "Glacial Rune", Hash = 123457 };
    static readonly Poe2Items.ItemType Mirror = new(Poe2Crafting.MirrorOfKalandra, 41, "Mirror of Kalandra", 123458, 1, 1, 1, 1,
        ["Base", "Usable", "Stack"], 10);
    static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Blade, Ruby, Rune, Sword, Emerald, OtherRune, Mirror }.ToDictionary(t => t.Id);
    static readonly Poe2ModTable Mods = new([new("Life", 101, "Life", Poe2ModTable.Prefix, 1, 1, ["Life"],
        [new("base_maximum_life", 10, 20)], [("jewel", 1)], Domain: Poe2ModTable.JewelDomain)]);

    static InstanceSessionPoe2 Enter(IEnumerable<SavedItem> items, Action<IReadOnlyList<SavedItem>>? save = null,
        IReadOnlyDictionary<string, Poe2Items.ItemType>? types = null, IEnumerable<SavedItem>? stash = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48),
            itemTypes: types ?? Types, mods: Mods, items: items, onItems: save, stash: stash);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    static byte[] Pick(uint inventory, uint id) => Convert.FromHexString($"002A00{inventory:X8}{id:X8}000000");
    static byte[] Put(uint inventory, uint id, uint socket) => Convert.FromHexString(GameServer.Core.Protocol.Poe2Build.Is100 ? $"003900{inventory:X8}{id:X8}{socket:X8}FF0000" : $"003800{inventory:X8}{id:X8}{socket:X8}00FF0000");
    static byte[] Take(uint inventory, uint id, uint socket) => Convert.FromHexString(GameServer.Core.Protocol.Poe2Build.Is100 ? $"003800{inventory:X8}{id:X8}{socket:X8}00FF0000" : $"003900{inventory:X8}{id:X8}{socket:X8}FF0000");

    [Theory]
    [InlineData("003E00000000030000000100000000FF7978", true)]
    [InlineData("003D0000000003000000010000000000FF7F7F", false)]
    public void Live_one_point_zero_jewel_clicks_match_the_server_direction(string hex, bool place)
    {
        if (!GameServer.Core.Protocol.Poe2Build.Is100) return;
        var bytes = Convert.FromHexString(hex);
        Assert.True(Poe2WireIds.Client100.TryFromWire(bytes[1], out var id));
        bytes[1] = checked((byte)id);
        Assert.Equal(new InstanceGemsPoe2.SocketClick(place, Hand, 1, 0), InstanceGemsPoe2.ReadSocketClick(bytes));
    }

    [Fact]
    public void A_unique_on_a_plain_ring_base_accepts_only_its_jewel_and_restores_the_socket()
    {
        var type = new Poe2Items.ItemType("Plain", 1, "Plain", 123009, 1, 1, 1, 1, ["Base", "LocalStats", "Mods", "Sockets"],
            ClassName: "Ring", RuneSockets: 0);
        var types = new Dictionary<string, Poe2Items.ItemType>(Types) { [type.Id] = type };
        var unique = new Poe2Uniques.Unique("Test Ring", 987, type.Id, null, null, 1, null, "other", null, false,
            [new("OnlyRuby", 9876, [new("local_can_socket_x_ruby_jewels_exclude_disallowed_types", 1, 1)])]);
        var old = Poe2Uniques.Current;
        try
        {
            Poe2Uniques.Current = new([unique]);
            Assert.Empty(Poe2Items.Create(type).Sockets);
            var item = new SavedItem(Main, 0, 0, type.Hash, 1, ItemLevel: 70, Rarity: 3, Name: [987],
                Mods: [new(9876, [1])]);
            {
                var oldSave = Enter([item with { Craft = new(Sockets: [Rune.Hash]) }], types: types);
                var socket = Assert.Single(oldSave.MainInventory).Item.Sockets[0];
                Assert.Equal(Poe2Crafting.AugmentSocketColour, socket.Colour);
                Assert.Equal(Rune.Hash, socket.Gem!.TypeHash);
            }
            var s = Enter([item, new(Main, 1, 0, Ruby.Hash, 1, Rarity: 2, Mods: [new(101, [16])])], types: types);
            var host = s.MainInventory.Single(e => e.Item.TypeHash == type.Hash);
            Assert.Equal(Poe2Items.JewelSocketColour, Assert.Single(host.Item.Sockets).Colour);
            Assert.False(Poe2Crafting.JewelAllowed(Emerald.Hash, host.Item, type, Mods, Poe2Uniques.Current));
            s.Handle(Pick(Main, s.MainInventory.Single(e => e.Item.TypeHash == Ruby.Hash).Id), 0);
            var wire = s.Held!.Item.Wire();
            s.Handle(Put(Main, host.Id, 0), 0);
            Assert.Null(s.Held);
            var next = Enter(JsonSerializer.Deserialize<SavedItem[]>(JsonSerializer.Serialize(s.SavedItems))!, types: types);
            var loaded = Assert.Single(next.MainInventory);
            Assert.Equal(Ruby.Hash, loaded.Item.Sockets[0].Gem!.TypeHash);
            Assert.Equal(Poe2Items.JewelSocketColour, loaded.Item.Sockets[0].Colour);
            Assert.Contains(Poe2ItemProperties.Stats(loaded.Item, type, Mods, Poe2Uniques.Current,
                types.Values.ToDictionary(t => t.Hash)), v => v is ("base_maximum_life", 16));
            next.Handle(Take(Main, loaded.Id, 0), 0);
            Assert.Equal(wire, next.Held!.Item.Wire());
        }
        finally { Poe2Uniques.Current = old; }
    }

    [Fact]
    public void A_rolled_jewel_round_trips_through_the_equipped_sword_and_the_save()
    {
        var saves = new List<IReadOnlyList<SavedItem>>();
        var first = Enter([new(Hand, 0, 0, Blade.Hash, 1), new(Main, 0, 0, Ruby.Hash, 1, ItemLevel: 75, Rarity: 2,
            RequiredLevel: 44, Mods: [new(101, [16])], Name: [9, 12], Craft: new(Corrupted: true))], saves.Add);
        var sword = first.Weapon1.Single();
        Assert.Equal(2, sword.Item.Sockets.Count);
        Assert.All(sword.Item.Sockets, socket => Assert.Equal(2, (int)socket.Colour));
        first.Handle(Pick(Main, first.MainInventory.Single().Id), 0);
        var original = first.Held!.Item;
        var reply = first.Handle(Put(Hand, sword.Id, 1), 0);
        Assert.Null(first.Held);
        var socketed = first.Weapon1.Single();
        Assert.NotEqual(sword.Id, socketed.Id);
        Assert.Null(socketed.Item.Sockets[0].Gem);
        Assert.Equal(original, socketed.Item.Sockets[1].Gem);
        Assert.Equal(InstanceInventoriesPoe2.InventoryChange(Hand, 2, [sword.Id], [new(socketed.Id, 0, 0, socketed.Item)]), reply[1]);
        Assert.True(reply.Count > 2); // equipped stats were refreshed
        Assert.Empty(first.Handle(Take(Hand, sword.Id, 1), 0)); // stale item
        var save = Assert.Single(saves[^1]);
        Assert.Equal([0u, Ruby.Hash], save.Craft!.Sockets);
        var next = Enter(JsonSerializer.Deserialize<SavedItem[]>(JsonSerializer.Serialize(saves[^1]))!);
        Assert.All(next.Weapon1.Single().Item.Sockets, socket => Assert.Equal(2, (int)socket.Colour));
        next.Handle(Take(Hand, next.Weapon1.Single().Id, 1), 0);
        Assert.Equal(original.Wire(), next.Held!.Item.Wire());
        Assert.All(next.Weapon1.Single().Item.Sockets, s => Assert.Null(s.Gem));
        Assert.Null(next.SavedItems.Single(i => i.InventoryId == Hand).Craft!.Jewels);
    }

    [Fact]
    public void A_refused_socket_click_never_takes_the_sword_or_loses_the_held_item()
    {
        var session = Enter([new(Hand, 0, 0, Blade.Hash, 1, Craft: new(Sockets: [Ruby.Hash, 0])), new(Main, 0, 0, Rune.Hash, 1)]);
        uint sword = session.Weapon1.Single().Id;
        Assert.Empty(session.Handle(Take(Hand, sword, 1), 0));
        Assert.Empty(session.Handle(Take(Hand, sword, uint.MaxValue), 0));
        Assert.Empty(session.Handle(Put(Hand, sword, 1), 0));
        session.Handle(Pick(Main, session.MainInventory.Single().Id), 0);
        Assert.Empty(session.Handle(Put(Hand, sword, 1), 0));
        Assert.Empty(session.Handle(Take(Hand, sword, 0), 0));
        Assert.Equal(Rune.Hash, session.Held!.Item.TypeHash);
        Assert.Equal(Ruby.Hash, session.Weapon1.Single().Item.Sockets[0].Gem!.TypeHash);
        Assert.Null(session.Weapon1.Single().Item.Sockets[1].Gem);
    }

    [Fact]
    public void A_sword_in_the_pack_takes_a_second_jewel_and_can_still_be_moved()
    {
        var session = Enter([new(Main, 0, 0, Blade.Hash, 1, Craft: new(Sockets: [0, Ruby.Hash])), new(Main, 2, 0, Ruby.Hash, 1)]);
        session.Handle(Pick(Main, session.MainInventory.Single(e => e.Item.TypeHash == Ruby.Hash).Id), 0);
        uint sword = session.MainInventory.Single().Id;
        Assert.Empty(session.Handle(Put(Main, sword, 1), 0));
        Assert.Empty(session.Handle(Put(Main, sword, 2), 0));
        Assert.Equal(2, session.Handle(Put(Main, sword, 0), 0).Count);
        session.Handle(Pick(Main, session.MainInventory.Single().Id), 0);
        Assert.Equal(Blade.Hash, session.Held!.Item.TypeHash);
        Assert.All(session.Held.Item.Sockets, s => Assert.Equal(Ruby.Hash, s.Gem!.TypeHash));
    }

    [Fact]
    public void A_rune_can_use_item_type_effects_when_the_crafting_table_is_missing()
    {
        var session = Enter([new(Hand, 0, 0, Sword.Hash, 1, Craft: new(Sockets: [0])), new(Main, 0, 0, Rune.Hash, 2)]);
        session.CraftingData = Poe2CraftingData.Empty;
        byte[] UseOn() => Convert.FromHexString($"008F00{Main:X8}{session.MainInventory.Single().Id:X8}{Hand:X8}{session.Weapon1.Single().Id:X8}");
        Assert.NotEmpty(session.Handle(UseOn(), 0));
        Assert.Equal(1, session.MainInventory.Single().Item.StackSize);
        Assert.Empty(session.Handle(UseOn(), 0)); // no free socket
        var restored = Enter(session.SavedItems);
        Assert.Equal(1, restored.MainInventory.Single().Item.StackSize);
        Assert.Equal(Rune.Hash, Assert.Single(restored.Weapon1.Single().Item.Sockets).Gem!.TypeHash);

        var context = new Poe2Crafting.Context(Mods, new Random(1)) { TypeOf = id => Types.GetValueOrDefault(id) };
        var unique = Poe2Items.Create(Sword) with { Rarity = ItemRarity.Unique, Sockets = [new(SocketColour.White)] };
        Assert.Null(Poe2Crafting.Apply(Rune.Id, unique, Sword, context));
        Assert.Null(Poe2Crafting.Apply(Rune.Id, Poe2Items.Create(Blade), Blade, context));
    }

    [Fact]
    public void Bejewelled_sockets_are_inherent_and_never_take_augments()
    {
        var sword = Poe2Items.Create(Blade);
        var core = new Poe2CraftingData.SoulCore(Rune.Id, "Rune", 1, true, true, [new("Martial Weapon", [], [])]);
        var context = new Poe2Crafting.Context(Mods, new Random(1)) { TypeOf = id => Types.GetValueOrDefault(id) };
        Assert.Equal(0, Poe2Crafting.MaximumSockets(Blade));
        Assert.Null(Poe2Crafting.Artificer(sword with { Sockets = [] }, Blade, context));
        Assert.Null(Poe2Crafting.Socket(core, Rune.Id, sword, Blade, context));
        for (int i = 0; i < 20; i++) Assert.Equal(2, Poe2Crafting.Vaal(sword, Blade, context)!.Item.Sockets.Count);
        var drawn = new HashSet<Poe2Crafting.CorruptionOutcome>();
        foreach (var rarity in new[] { ItemRarity.Normal, ItemRarity.Unique })
            for (int seed = 0; seed < 60; seed++)
            {
                Assert.Equal(2, Poe2Crafting.Corrupt(sword with { Rarity = rarity }, Blade, context with { Random = new Random(seed) }, out var what)!.Item.Sockets.Count);
                drawn.Add(what);
            }
        Assert.Contains(Poe2Crafting.CorruptionOutcome.Socket, drawn);
    }

    // A copy has the jewels, which never come out of it (A_mirrored_swords_jewels_never_leave_it), and none is lost to another base.
    [Fact]
    public void Jewels_stay_with_a_chanced_sword_and_with_a_mirrored_copy()
    {
        var ruby = Poe2Items.Create(Ruby);
        var blade = Poe2Items.Create(Blade);
        var sword = blade with { Sockets = [blade.Sockets[0] with { Gem = ruby }, blade.Sockets[1]] };
        var copy = Poe2Crafting.Mirror(sword)!.Item;
        Assert.True(copy.Mirrored && copy.Sockets.Count == 2 && copy.Sockets.All(s => s.Colour == Poe2Items.JewelSocketColour));
        Assert.Equal([Ruby.Hash, null], copy.Sockets.Select(s => s.Gem?.TypeHash));
        Assert.Same(ruby, sword.Sockets[0].Gem);
        var rune = Poe2Items.Create(Sword) with { Sockets = [new(Poe2Crafting.AugmentSocketColour, Poe2Items.Create(Rune))] };
        Assert.NotNull(Poe2Crafting.Mirror(rune)!.Item.Sockets[0].Gem);                 // an augment never comes out
        var support = new Item(5, ["Base", "SkillGem"], 0);
        var granted = Poe2Items.Create(Sword) with { InherentSkill = new Item(6, ["Base", "SkillGem", "Sockets"], 0) { Sockets = [new(Poe2Items.SupportSocketColour, support)] } };
        Assert.Null(Poe2Crafting.Mirror(granted)!.Item.InherentSkill);

        var unique = blade with { Rarity = ItemRarity.Unique };
        var context = new Poe2Crafting.Context(Mods, new Random(1)) { Unique = (_, _) => unique, UniqueOfClass = (_, _, _) => unique, Data = Classes };
        var chanced = Enumerable.Range(0, 40).Select(seed => Poe2Crafting.Chance(sword, Blade, context with { Random = new Random(seed) })!).First(o => o.Kind == Poe2Crafting.OutcomeKind.Changed);
        Assert.Same(ruby, chanced.Item.Sockets[0].Gem);
        var omen = context with { Omens = [Poe2Crafting.OmenAncients] };
        Assert.Null(Poe2Crafting.Chance(sword, Blade, omen));
        Assert.NotNull(Poe2Crafting.Chance(blade, Blade, omen));
        Assert.Null(Poe2Crafting.Apply(Poe2Crafting.VaalCultivationOrb, sword with { Rarity = ItemRarity.Unique }, Blade, context));
        Assert.NotNull(Poe2Crafting.Apply(Poe2Crafting.VaalCultivationOrb, unique, Blade, context));
    }

    static readonly Poe2CraftingData Classes = new(new Dictionary<string, int>(), [], []) { Chanceable = new HashSet<string> { "Two Hand Sword" }, Corruptible = new HashSet<string> { "Two Hand Sword" } };

    // Without crafting.json nothing says which augments a corrupted item takes.
    [Fact]
    public void Without_the_table_a_corrupted_item_takes_no_augment()
    {
        var context = new Poe2Crafting.Context(Mods, new Random(1)) { TypeOf = id => Types.GetValueOrDefault(id) };
        var sword = Poe2Items.Create(Sword) with { Sockets = [new(Poe2Crafting.AugmentSocketColour)] };
        Assert.NotNull(Poe2Crafting.Apply(Rune.Id, sword, Sword, context));
        Assert.Null(Poe2Crafting.Apply(Rune.Id, sword with { Corrupted = true }, Sword, context));
        Assert.Null(Poe2Crafting.Apply(Rune.Id, sword with { Sanctified = true }, Sword, context));
    }

    static readonly SavedItem RolledRuby = new(0, 0, 0, Ruby.Hash, 1, ItemLevel: 75, Rarity: 2, RequiredLevel: 44, Mods: [new(101, [16])],
        Name: [9, 12], Craft: new(Quality: 12, Corrupted: true));

    static Poe2Inventory.Entry Host(InstanceSessionPoe2 s) => s.MainInventory.Concat(s.Weapon1).Concat(s.StashTab(0))
        .Single(e => e.Item.TypeHash == Blade.Hash || e.Item.TypeHash == Sword.Hash);
    static SavedCraft SavedHost(IEnumerable<SavedItem> items) => items.Single(i => i.TypeHash == Blade.Hash || i.TypeHash == Sword.Hash).Craft!;
    static SavedItem[] Json(IEnumerable<SavedItem> items) => JsonSerializer.Deserialize<SavedItem[]>(JsonSerializer.Serialize(items))!;

    // One session whose item types lack what is in the socket, or do not say that it is a jewel.
    [Theory]
    [InlineData("missing jewel", Main)]
    [InlineData("missing jewel", Hand)]
    [InlineData("missing jewel", Tab)]
    [InlineData("jewel without its class", Main)]
    [InlineData("missing rune", Main)]
    [InlineData("missing rune", Hand)]
    [InlineData("missing rune", Tab)]
    public void A_socketed_item_the_data_does_not_have_stays_in_the_save_and_comes_back_in_its_socket(string gap, uint where)
    {
        bool rune = gap == "missing rune";
        var (lost, other) = rune ? (Rune, OtherRune) : (Ruby, Emerald);
        var host = new SavedItem(where, 0, 0, rune ? Sword.Hash : Blade.Hash, 1, Craft: new(Sockets: [lost.Hash, 0],
            Jewels: rune ? null : new Dictionary<int, SavedItem> { [0] = RolledRuby }));
        var loose = new SavedItem(Main, 4, 0, other.Hash, 1);
        InstanceSessionPoe2 Load(SavedItem h, SavedItem[] rest, IReadOnlyDictionary<string, Poe2Items.ItemType>? types = null)
        {
            var s = where == Tab ? Enter(rest, types: types, stash: [h]) : Enter([h, .. rest], types: types);
            s.CraftingData = Poe2CraftingData.Empty;
            return s;
        }
        string whole = Convert.ToHexString(Host(Load(host, [])).Item.Sockets[0].Gem!.Wire());

        var partial = new Dictionary<string, Poe2Items.ItemType>(Types);
        if (gap == "jewel without its class") partial[Ruby.Id] = Ruby with { ClassName = null };
        else partial.Remove(lost.Id);
        var session = Load(host, [loose], partial);
        session.Handle(Pick(Main, session.MainInventory.Single(e => e.Item.TypeHash == other.Hash).Id), 0);
        Assert.Null(Host(session).Item.Sockets[0].Gem);
        if (where != Tab)
        {
            Assert.Empty(session.Handle(Put(where, Host(session).Id, 0), 0));       // taken, by what the player cannot see
            Assert.NotNull(session.Held);
            Assert.NotEmpty(session.Handle(Put(where, Host(session).Id, 1), 0));
        }
        var written = where == Tab ? session.SavedStash : session.SavedItems;
        Assert.Equal([lost.Hash, where == Tab ? 0 : other.Hash], SavedHost(written).Sockets!);
        Assert.Equal(!rune, SavedHost(written).Jewels?.ContainsKey(0) == true);

        var again = Load(Json(written).Single(i => i.InventoryId == where && i.TypeHash == host.TypeHash), []);
        Assert.Equal(whole, Convert.ToHexString(Host(again).Item.Sockets[0].Gem!.Wire()));
        Assert.Equal(where == Tab ? (uint?)null : other.Hash, Host(again).Item.Sockets[1].Gem?.TypeHash);
    }

    [Fact]
    public void An_augment_never_replaces_one_the_data_does_not_have()
    {
        var core = new Poe2CraftingData.SoulCore(Rune.Id, "Rune", 1, true, true, [new("Martial Weapon", ["Two Hand Sword"], [])]);
        var kept = new ItemSocket(Poe2Crafting.AugmentSocketColour) { Unresolved = new(999, null) };
        Item? Socket(int? clicked, params ItemSocket[] sockets) => Poe2Crafting.Socket(core, Rune.Id, Poe2Items.Create(Sword) with { Sockets = sockets }, Sword,
            new Poe2Crafting.Context(Mods, new Random(1)) { TypeOf = id => Types.GetValueOrDefault(id), ClickedSocket = clicked });
        Assert.Null(Socket(null, kept));
        Assert.Null(Socket(0, kept));
        var second = Socket(null, kept, new(Poe2Crafting.AugmentSocketColour))!;
        Assert.Equal((kept, Rune.Hash), (second.Sockets[0], second.Sockets[1].Gem!.TypeHash));
    }

    // Megalomaniac and seven others have no modifiers of their own in uniques.json, so nothing but the table tells them from the base.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_unique_jewel_missing_from_the_catalogue_stays_in_its_socket(bool modded)
    {
        const uint word = 777;
        var catalogue = new Poe2Uniques([new("Old Mind", word, Ruby.Id, 1, "Jewel", 1, null, "jewel", null, false,
            modded ? [new("OldMind1", 15644, [new("base_maximum_life", 10, 20)])] : [])]);
        var jewel = new SavedItem(0, 0, 0, Ruby.Hash, 1, Rarity: (byte)ItemRarity.Unique, Name: [word], Mods: modded ? [new(15644, [16])] : null);
        SavedItem[] items = [new(Main, 0, 0, Blade.Hash, 1, Craft: new(Sockets: [0, Ruby.Hash], Jewels: new Dictionary<int, SavedItem> { [1] = jewel })),
            new(Main, 4, 0, Emerald.Hash, 1)];

        Poe2Uniques.Current = Poe2Uniques.Empty;
        var session = Enter(items);
        Assert.Empty(session.Handle(Take(Main, Host(session).Id, 1), 0));
        Assert.Null(session.Held);
        session.Handle(Pick(Main, session.MainInventory.Single(e => e.Item.TypeHash == Emerald.Hash).Id), 0);
        Assert.Empty(session.Handle(Put(Main, Host(session).Id, 1), 0));
        Assert.Equal([0u, Ruby.Hash], SavedHost(session.SavedItems).Sockets!);
        Assert.Same(jewel, SavedHost(session.SavedItems).Jewels![1]);

        Poe2Uniques.Current = catalogue;
        var again = Enter(Json(session.SavedItems).Where(i => i.TypeHash == Blade.Hash));
        Assert.NotEmpty(again.Handle(Take(Main, Host(again).Id, 1), 0));
        Assert.Equal((ItemRarity.Unique, word, modded ? 1 : 0), (again.Held!.Item.Rarity, Assert.Single(again.Held.Item.NameWords), again.Held.Item.Mods.Count));
    }

    [Fact]
    public void A_mirrored_swords_jewels_never_leave_it()
    {
        var session = Enter([new(Main, 0, 0, Blade.Hash, 1, Craft: new(Sockets: [Ruby.Hash, 0], Jewels: new Dictionary<int, SavedItem> { [0] = RolledRuby })),
            new(Main, 6, 0, Mirror.Hash, 1), new(Main, 7, 0, Emerald.Hash, 1)]);
        Poe2Inventory.Entry Of(Poe2Items.ItemType type, bool mirrored = false) =>
            session.MainInventory.Single(e => e.Item.TypeHash == type.Hash && e.Item.Mirrored == mirrored);
        Assert.NotEmpty(session.Handle(Convert.FromHexString($"008F00{Main:X8}{Of(Mirror).Id:X8}{Main:X8}{Of(Blade).Id:X8}"), 0));
        for (int visit = 0; visit < 2; visit++)
        {
            var copy = Of(Blade, mirrored: true);
            Assert.Empty(session.Handle(Take(Main, copy.Id, 0), 0));
            Assert.Null(session.Held);
            session.Handle(Pick(Main, Of(Emerald).Id), 0);
            Assert.Empty(session.Handle(Put(Main, copy.Id, 1), 0));
            Assert.Equal(Emerald.Hash, session.Held!.Item.TypeHash);
            Assert.Equal([Ruby.Hash, null], Of(Blade, mirrored: true).Item.Sockets.Select(s => s.Gem?.TypeHash));
            session = Enter(Json(session.SavedItems));   // what was held is in the bag again
        }
        Assert.NotEmpty(session.Handle(Take(Main, Of(Blade).Id, 0), 0));
        Assert.Equal(Ruby.Hash, session.Held!.Item.TypeHash);
        Assert.DoesNotContain(session.MainInventory, e => e.Item.TypeHash == Ruby.Hash);
    }

    [Fact]
    public void A_socket_click_for_a_sword_no_longer_worn_changes_nothing()
    {
        var session = Enter([new(Hand, 0, 0, Blade.Hash, 1, Craft: new(Sockets: [0, 0])), new(Main, 0, 0, Blade.Hash, 1, Craft: new(Sockets: [0, Emerald.Hash])), new(Main, 5, 0, Ruby.Hash, 1)]);
        uint old = session.Weapon1.Single().Id;
        uint next = session.MainInventory.Single(e => e.Item.TypeHash == Blade.Hash).Id;
        byte[] Place(uint inventory, int x) => Convert.FromHexString($"002C00{inventory:X8}{x:X8}00000000000000");
        session.Handle(Pick(Main, next), 0);
        session.Handle(Place(Hand, 0), 0);                                                   // swapped: the old one is in the hand of the cursor
        if (session.Held is not null) session.Handle(Place(Main, 8), 0);
        Assert.Null(session.Held);
        session.Handle(Pick(Main, session.MainInventory.Single(e => e.Item.TypeHash == Ruby.Hash).Id), 0);
        Assert.Empty(session.Handle(Put(Hand, old, 0), 0));
        Assert.Equal(Ruby.Hash, session.Held!.Item.TypeHash);
        Assert.Equal([null, Emerald.Hash], session.Weapon1.Single().Item.Sockets.Select(s => s.Gem?.TypeHash));
        Assert.NotEmpty(session.Handle(Put(Hand, session.Weapon1.Single().Id, 0), 0));
        for (int visit = 0; visit < 2; visit++)
        {
            Assert.Equal([Ruby.Hash, Emerald.Hash], session.Weapon1.Single().Item.Sockets.Select(s => s.Gem?.TypeHash));
            Assert.All(session.MainInventory.Single(e => e.Item.TypeHash == Blade.Hash).Item.Sockets, s => Assert.Null(s.Gem));
            Assert.DoesNotContain(session.MainInventory, e => e.Item.TypeHash == Ruby.Hash);
            session = Enter(Json(session.SavedItems));
        }
    }

    [Fact]
    public void A_mirror_copy_keeps_its_jewels_when_the_original_loses_them()
    {
        var session = Enter([new(Main, 0, 0, Blade.Hash, 1, Craft: new(Sockets: [Ruby.Hash, 0], Jewels: new Dictionary<int, SavedItem> { [0] = RolledRuby })), new(Main, 6, 0, Mirror.Hash, 1)]);
        Item Of(bool mirrored) => session.MainInventory.Single(e => e.Item.TypeHash == Blade.Hash && e.Item.Mirrored == mirrored).Item;
        uint Id(uint hash) => session.MainInventory.First(e => e.Item.TypeHash == hash && !e.Item.Mirrored).Id;
        string Jewels(Item item) => string.Join('|', item.Sockets.Select(s => s.Gem is { } g ? Convert.ToHexString(g.Payload()) : "-"));
        Assert.NotEmpty(session.Handle(Convert.FromHexString($"008F00{Main:X8}{Id(Mirror.Hash):X8}{Main:X8}{Id(Blade.Hash):X8}"), 0));
        string copied = Jewels(Of(true));
        Assert.Equal(Jewels(Of(false)), copied);
        Assert.NotEmpty(session.Handle(Take(Main, Id(Blade.Hash), 0), 0));
        for (int visit = 0; visit < 2; visit++)
        {
            Assert.Equal(("-|-", copied), (Jewels(Of(false)), Jewels(Of(true))));
            session = Enter(Json(session.SavedItems));
        }
        Assert.Empty(session.Handle(Take(Main, session.MainInventory.Single(e => e.Item.Mirrored).Id, 0), 0));
    }
}
