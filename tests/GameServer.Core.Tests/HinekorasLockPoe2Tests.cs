using System.Buffers.Binary;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using ItemRecord = GameServer.Core.Protocol.Instance.Item;

namespace GameServer.Core.Tests;

/// <summary>Hinekora's Lock and the limits of augments with the client's own messages, on the real 1.0 tables.</summary>
[Collection(SharedState.Name)]
public class HinekorasLockPoe2Tests : SharedState
{
    const string Cur = "Metadata/Items/Currency/", Cores = "Metadata/Items/SoulCores/", LockId = Cur + "CurrencyHinekorasLock",
        Exalted = Cur + "CurrencyAddModToRare", Chaos = Cur + "CurrencyRerollRare", Divine = Cur + "CurrencyModValues";
    const uint Main = 1;
    static readonly Lazy<Poe2CraftingData> Loaded = new(() => Poe2CraftingData.Load(PresetWorldPoe2.Table("crafting.json")));
    static bool Ready => ItemWorldPoe2.Ready && Loaded.Value.SoulCores.Any(c => c.Limit is not null);

    public HinekorasLockPoe2Tests() { if (ItemWorldPoe2.Ready) Poe2Uniques.Current = ItemWorldPoe2.Uniques; }

    static byte[] Hex(FormattableString s) => Convert.FromHexString(FormattableString.Invariant(s).Replace(" ", ""));

    static InstanceSessionPoe2 World(IEnumerable<SavedItem> items, int seed = 1)
    {
        var s = ItemWorldPoe2.World(items, CharacterClass.Ranger, random: new Random(seed));
        (s.CraftingData, s.Benches, s.HinekorasLock) = (Loaded.Value, true, true);
        return s;
    }

    // The bag: a rare bow of three modifiers, then the currencies in a row below it (each a stack of five).
    static readonly string[] Bag = [LockId, Exalted, Chaos, Divine, Cur + "CurrencyAddModToRare2", Cur + "CurrencyWeaponQuality", Cur + "CurrencyAddEquipmentSocket", Cores + "RuneFire", Cur + "CurrencyDuplicate"];

    static Poe2Items.ItemType Bow => ItemWorldPoe2.Plain("Bow");

    static InstanceSessionPoe2 WithBow(int seed = 1, Func<SavedItem, SavedItem>? change = null)
    {
        var bow = ItemWorldPoe2.Item(Bow, [ItemWorldPoe2.Mod("Strength1"), ItemWorldPoe2.Mod("LocalAddedFireDamage1"), ItemWorldPoe2.Mod("LocalAddedColdDamage1")], level: 1) with { ItemLevel = 82 };
        return World([(change?.Invoke(bow) ?? bow) with { X = 0, Y = 0 }, .. Bag.Select((id, i) => new SavedItem(Main, (byte)(2 + i), 0, ItemWorldPoe2.Types[id].Hash, 5))], seed);
    }

    static Poe2Inventory.Entry Of(InstanceSessionPoe2 s, string id) => s.MainInventory.First(e => e.Item.TypeHash == ItemWorldPoe2.Types[id].Hash);
    static Poe2Inventory.Entry BowOf(InstanceSessionPoe2 s) => s.MainInventory.First(e => e.Item.TypeHash == Bow.Hash);

    static bool Use(InstanceSessionPoe2 s, string id, double at) =>
        s.Handle(Hex($"008F 00 {Main:X8} {Of(s, id).Id:X8} {Main:X8} {BowOf(s).Id:X8}"), at).Count > 0;

    // The answer to a request for the result: whether it failed, and the first item's bytes.
    static (bool Failed, byte[]? Item) Ask(InstanceSessionPoe2 s, string id, ushort number = 7, bool byType = false)
    {
        var orb = Of(s, id);
        uint bow = BowOf(s).Id;
        string before = System.Text.Json.JsonSerializer.Serialize(s.SavedItems);
        var sent = Assert.Single(s.Handle(byType ? Hex($"02D0 00 {number:X4} {orb.Item.TypeHash:X8} {Main:X8} {(ushort)orb.X:X4} {(ushort)orb.Y:X4} {Main:X8} {bow:X8} 00")
            : Hex($"02CE 00 {number:X4} {Main:X8} {orb.Id:X8} {Main:X8} {bow:X8}"), 5));
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(s.SavedItems));             // asking costs and changes nothing
        Assert.Equal(Hex($"02D1 00 {number:X4}"), sent[..5]);
        ulong count = BinaryPrimitives.ReadUInt64LittleEndian(sent.AsSpan(9));
        if (count == 0) { Assert.Equal(17, sent.Length); return (BinaryPrimitives.ReadUInt32LittleEndian(sent.AsSpan(5)) != 0, null); }
        Assert.Equal((1UL, 0u), (count, BinaryPrimitives.ReadUInt32LittleEndian(sent.AsSpan(5))));
        Assert.Equal(sent.Length - 19, BinaryPrimitives.ReadUInt16BigEndian(sent.AsSpan(17)));
        return (false, sent[19..]);
    }

    /// <summary>For ten seeds: what the client is shown is what the currency then does, asked twice, by type, and after a new login.</summary>
    [Fact]
    public void The_result_shown_is_the_result_the_currency_has()
    {
        if (!Ready) return;
        foreach (string id in new[] { Exalted, Chaos, Divine, Cur + "CurrencyAddModToRare2", Cur + "CurrencyWeaponQuality", Cur + "CurrencyAddEquipmentSocket" })
            for (int seed = 1; seed <= 10; seed++)
            {
                var s = WithBow(seed);
                Assert.True(Use(s, LockId, 1));
                Assert.Equal(4, Of(s, LockId).Item.StackSize);
                Assert.NotEqual(0u, BowOf(s).Item.Foresight);
                var shown = Ask(s, id).Item!;
                Assert.Equal(shown, Ask(s, id, 8).Item);
                Assert.Equal(shown, Ask(s, id, 9, byType: true).Item);
                s = World(s.SavedItems, seed + 100);                                    // another random source: the item's own counts
                Assert.Equal(shown, Ask(s, id).Item);
                Assert.True(Use(s, id, 2));
                Assert.Equal(shown, BowOf(s).Item.Payload());
                Assert.Equal(0u, BowOf(s).Item.Foresight);
                Assert.Equal((true, null), Ask(s, id));                                    // the lock is spent
                Assert.Equal(0u, BowOf(World(s.SavedItems)).Item.Foresight);
            }
    }

    [Fact]
    public void Another_currency_or_an_omen_shows_another_result()
    {
        if (!Ready) return;
        int differs = 0;
        for (int seed = 1; seed <= 10; seed++)
        {
            var s = WithBow(seed);
            Use(s, LockId, 1);
            if (!Ask(s, Exalted).Item!.SequenceEqual(Ask(s, Cur + "CurrencyAddModToRare2").Item!)) differs++;
            foreach (var (omen, kind) in new[] { (Poe2Crafting.OmenSinistralExaltation, Poe2ModTable.Prefix), (Poe2Crafting.OmenDextralExaltation, Poe2ModTable.Suffix) })
            {
                uint type = ItemWorldPoe2.Types[Cur + omen.Split('/')[^1]].Hash;
                var with = WornStats.SwitchOn(World([.. s.SavedItems, new SavedItem(Main, 11, 4, type, 1)]), 1, type);
                var shown = Ask(with, Exalted).Item!;
                Assert.True(Use(with, Exalted, 2));
                Assert.Equal(shown, BowOf(with).Item.Payload());
                Assert.Equal(kind, ItemWorldPoe2.Mods.KindOf(BowOf(with).Item.Mods[^1]));
            }
        }
        Assert.True(differs > 5);
    }

    /// <summary>The client's flag: bit 7 of the Mods component's flags, the only byte the lock changes.</summary>
    [Fact]
    public void The_lock_is_one_bit_on_the_item_and_no_modifier()
    {
        if (!Ready) return;
        var item = BowOf(WithBow()).Item;
        byte[] plain = item.Payload(), locked = (item with { Foresight = 12345 }).Payload();
        Assert.Equal(plain.Length, locked.Length);
        int at = Assert.Single(Enumerable.Range(0, plain.Length), i => plain[i] != locked[i]);
        Assert.Equal(plain[at] | 0x80, locked[at]);
    }

    [Fact]
    public void Items_the_lock_refuses_and_a_second_lock()
    {
        if (!Ready) return;
        // The client's own check (0x142155950) names neither corruption nor sanctification.
        foreach (var (craft, takes) in new (SavedCraft, bool)[] { (new(Corrupted: true), true), (new(Sanctified: true), true), (new(Mirrored: true), false) })
        {
            var s = WithBow(change: b => b with { Craft = craft });
            Assert.Equal(takes, Use(s, LockId, 1));
            Assert.Equal((takes ? 4 : 5, takes), ((int)Of(s, LockId).Item.StackSize, BowOf(s).Item.Foresight != 0));
        }
        Assert.False(Use(WithBow(change: b => b with { Unidentified = true }), LockId, 1));
        var twice = WithBow();
        Assert.True(Use(twice, LockId, 1));
        uint seed = BowOf(twice).Item.Foresight;
        Assert.False(Use(twice, LockId, 2));
        Assert.Equal((4, seed), ((int)Of(twice, LockId).Item.StackSize, BowOf(twice).Item.Foresight));
        // A worn one: "Item is currently equipped".
        var worn = WithBow(change: b => b with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) });
        uint row = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row);
        Assert.Empty(worn.Handle(Hex($"008F 00 {Main:X8} {Of(worn, LockId).Id:X8} {row:X8} {worn.Worn[Poe2Equipment.Weapon1Row].Single().Id:X8}"), 1));
    }

    [Fact]
    public void Without_the_lock_or_with_a_currency_that_does_not_apply_the_preview_fails()
    {
        if (!Ready) return;
        var s = WithBow();
        Assert.Equal((true, null), Ask(s, Exalted));
        Use(s, LockId, 1);
        Assert.Equal((true, null), Ask(s, LockId));
        Assert.Equal((true, null), Ask(s, Cores + "RuneFire"));                       // no socket
        Assert.NotEqual(0u, BowOf(s).Item.Foresight);
        // An item that is not there, and the form with two used items.
        var none = Assert.Single(s.Handle(Hex($"02CE 00 0001 {Main:X8} {0xFFFF:X8} {Main:X8} {BowOf(s).Id:X8}"), 6));
        Assert.NotEqual(0u, BinaryPrimitives.ReadUInt32LittleEndian(none.AsSpan(5)));
        var two = Assert.Single(s.Handle(Hex($"02CF 00 0002 {Main:X8} {Of(s, Exalted).Id:X8} {Main:X8} {Of(s, Chaos).Id:X8} {Main:X8} {BowOf(s).Id:X8}"), 6));
        Assert.Equal(Hex($"02D1 00 0002"), two[..5]);
        Assert.NotEqual(0u, BinaryPrimitives.ReadUInt32LittleEndian(two.AsSpan(5)));
    }

    [Fact]
    public void A_rune_takes_the_lock_off_and_moving_the_item_does_not()
    {
        if (!Ready) return;
        var s = WithBow(change: b => b with { Craft = new SavedCraft(Sockets: [0u]) });
        Use(s, LockId, 1);
        uint seed = BowOf(s).Item.Foresight;
        s.Handle(Hex($"002A 00 {Main:X8} {BowOf(s).Id:X8} 000000"), 2);
        s.Handle(Hex($"002C 00 {Main:X8} {8:X8} {1:X8} 000000"), 2);
        Assert.Equal((8, seed), ((int)BowOf(s).X, BowOf(s).Item.Foresight));
        s.Handle(Hex($"002A 00 {Main:X8} {Of(s, Cores + "RuneFire").Id:X8} 000000"), 3);
        s.Handle(Hex($"0039 00 {Main:X8} {BowOf(s).Id:X8} {0:X8} FF 0000"), 3);
        Assert.NotNull(BowOf(s).Item.Sockets[0].Gem);
        Assert.Equal(0u, BowOf(s).Item.Foresight);
    }

    /// <summary>One seed on the item, but each currency has its own draw from it, the same every time.</summary>
    [Fact]
    public void Each_currency_draws_its_own_result_from_the_lock()
    {
        int[] Draws(string currency) { var r = Poe2Foresight.RandomOf(12345, currency); return [r.Next(), r.Next(), r.Next()]; }
        Assert.Equal(Draws(Exalted), Draws(Exalted));
        Assert.NotEqual(Draws(Exalted), Draws(Chaos));
    }

    /// <summary>"The Lock is removed when this item is modified": used charges and a price are no modification, a level is.</summary>
    [Fact]
    public void Charges_and_a_price_leave_the_lock_on()
    {
        var bag = new Poe2Inventory(1, 12, 5);
        var item = new GameServer.Core.Protocol.Instance.Item(1, ["Base", "Mods"], 0) { Foresight = 12345, Charges = 60 };
        bag.Add(item, 1, 1, 1);
        GameServer.Core.Protocol.Instance.Item Now(GameServer.Core.Protocol.Instance.Item next) { bag.Replace(bag.Items[0].Id, next); return bag.Items[0].Item; }
        Assert.Equal((12345u, 40), (Now(item with { Charges = 40 }).Foresight, (int)bag.Items[0].Item.Charges));
        Assert.Equal(12345u, Now(bag.Items[0].Item with { Note = "~price 1 exalted" }).Foresight);
        Assert.Equal(0u, Now(bag.Items[0].Item with { Quality = 1 }).Foresight);
    }

    [Fact]
    public void The_mirrored_copy_has_no_lock()
    {
        if (!Ready) return;
        var s = WithBow();
        Use(s, LockId, 1);
        Assert.True(Use(s, Cur + "CurrencyDuplicate", 2));
        Assert.Equal(0u, s.MainInventory.Single(e => e.Item.TypeHash == Bow.Hash && e.Item.Mirrored).Item.Foresight);
    }

    // ---- The limits of augments ---------------------------------------------------------------------------------------

    static uint Core(string name) => ItemWorldPoe2.Types[Cores + name].Hash;

    static SavedItem Piece(string className, params uint[] sockets) => ItemWorldPoe2.Item(ItemWorldPoe2.Plain(className), sockets: sockets) with { ItemLevel = 82 };

    static SavedItem Worn(string className, params uint[] sockets) =>
        Piece(className, sockets) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(ItemWorldPoe2.Plain(className))) };

    // The augment from the bag into the socket of the item in the inventory; whether it went in.
    static bool Put(InstanceSessionPoe2 s, string className, uint core, int socket, bool worn)
    {
        var type = ItemWorldPoe2.Plain(className);
        byte row = ItemWorldPoe2.RowOf(type);
        s.Handle(Hex($"002A 00 {Main:X8} {s.MainInventory.First(e => e.Item.TypeHash == core).Id:X8} 000000"), 1);
        var host = (worn ? s.Worn[row] : s.MainInventory).First(e => e.Item.TypeHash == type.Hash);
        s.Handle(Hex($"0039 00 {(worn ? ItemWorldPoe2.Inventory(row) : Main):X8} {host.Id:X8} {socket:X8} FF 0000"), 1);
        bool done = s.Held is null;
        var now = (worn ? s.Worn[row] : s.MainInventory).First(e => e.Item.TypeHash == type.Hash).Item.Sockets[socket].Gem?.TypeHash;
        Assert.Equal(done, now == core);
        return done;
    }

    static SavedItem Loose(uint core) => new(Main, 11, 4, core, 1);

    [Theory]
    [InlineData("SoulCoreMaxLife", "SoulCoreMaxLife", false)]              // one of a kind
    [InlineData("SoulCoreMaxLife", "SoulCoreCrit", true)]                  // each has its own limit of one
    [InlineData("AmanamusGaze", "UlamansGaze", false)]                     // one Ancient Augment, whichever
    [InlineData("AmanamusGaze", "SoulCoreMaxLife", true)]
    [InlineData("RuneFire", "RuneFire", true)]                             // no limit
    public void The_items_own_other_socket_counts_towards_the_limit(string first, string second, bool goes)
    {
        if (!Ready) return;
        Assert.Equal(goes, Put(World([Piece("Body Armour", Core(first), 0), Loose(Core(second))]), "Body Armour", Core(second), 1, worn: false));
        // In place of the limited one itself the limit is free again.
        if (first != second) Assert.True(Put(World([Piece("Body Armour", Core(first), 0), Loose(Core(second))]), "Body Armour", Core(second), 0, worn: false));
    }

    [Fact]
    public void Of_a_worn_item_every_other_worn_item_counts_and_of_one_in_the_bag_none()
    {
        if (!Ready) return;
        uint amanamu = Core("AmanamusGaze"), kurgal = Core("KurgalsGaze"), life = Core("SoulCoreMaxLife"), fire = Core("RuneFire");
        Assert.False(Put(World([Worn("Helmet", amanamu), Worn("Boots", 0), Loose(kurgal)]), "Boots", kurgal, 0, worn: true));
        Assert.True(Put(World([Worn("Helmet", 0), Worn("Boots", 0), Loose(kurgal)]), "Boots", kurgal, 0, worn: true));
        Assert.True(Put(World([Worn("Helmet", amanamu), Piece("Boots", 0), Loose(kurgal)]), "Boots", kurgal, 0, worn: false));
        Assert.False(Put(World([Worn("Bow", life), Worn("Body Armour", 0, 0), Loose(life)]), "Body Armour", life, 0, worn: true));
        Assert.True(Put(World([Worn("Bow", fire), Worn("Body Armour", 0, 0), Loose(fire)]), "Body Armour", fire, 0, worn: true));
    }

    /// <summary>Two Ancient Augments worn: neither item gives anything, until one of them is taken off.</summary>
    [Fact]
    public void Items_worn_with_too_many_of_an_augment_give_nothing()
    {
        if (!Ready) return;
        uint amanamu = Core("AmanamusGaze"), kurgal = Core("KurgalsGaze");
        List<(uint, int)> Sheet(params SavedItem[] items) => [.. World(items).Sheet.Stats.OrderBy(x => x.Key).ThenBy(x => x.Value).Select(x => (x.Key, x.Value))];
        var bare = Sheet();
        SavedItem helmet = Worn("Helmet", amanamu), boots = Worn("Boots", kurgal);
        Assert.NotEqual(bare, Sheet(helmet));
        Assert.NotEqual(bare, Sheet(boots));
        Assert.Equal(bare, Sheet(helmet, boots));
        Assert.NotEqual(bare, Sheet(helmet, Worn("Boots", 0)));
        var s = World([helmet, boots]);
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.HelmRow, 1);
        Assert.Equal(Sheet(boots), s.Sheet.Stats.OrderBy(x => x.Key).ThenBy(x => x.Value).Select(x => (x.Key, x.Value)));
    }

    /// <summary>A bow changed for another with the same limited augment (the lab's "it gives nothing" of 27 Dec 2026): the one in the hand and the one on
    /// the cursor never count together. At each step the character has what a new login with the same items worn gives it.</summary>
    [Fact]
    public void A_bow_changed_for_one_with_the_same_augment_works_at_every_step()
    {
        if (!Ready) return;
        uint life = Core("SoulCoreIgnite");
        List<(string, int)> Now(InstanceSessionPoe2 of) => [.. ((Dictionary<string, int>)WornStats.Call(of, "PlayerStatBag")!).Where(x => x.Value != 0).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => (x.Key, x.Value))];
        SavedItem one = Worn("Bow", life), other = Piece("Bow", life);
        var bare = Now(World([]));
        var worn = Now(World([one]));
        Assert.NotEqual(bare, worn);
        var s = World([one, other]);
        Assert.Equal(worn, Now(s));                       // the one in the bag does not count
        uint first = s.Worn[Poe2Equipment.Weapon1Row].Single().Id;
        for (int n = 0; n < 4; n++)
        {
            // Picked up in the bag, put on over the one worn, which goes to the cursor and then into the bag.
            s.Handle(ItemWorldPoe2.PickUp(Main, BowOf(s).Id), n);
            Assert.Equal(worn, Now(s));
            s.Handle(ItemWorldPoe2.Place(ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row)), n + 0.2);
            Assert.Equal(worn, Now(s));
            Assert.NotNull(s.Held);
            s.Handle(ItemWorldPoe2.Place(Main), n + 0.4);
            Assert.Null(s.Held);
            Assert.Equal(worn, Now(s));
        }
        Assert.Single(s.Worn[Poe2Equipment.Weapon1Row]);
        // Taken off and put on again.
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.Weapon1Row, 10);
        Assert.Equal(bare, Now(s));
        Assert.True(ItemWorldPoe2.PutOn(s, Bow.Hash, Poe2Equipment.Weapon1Row, 11));
        Assert.Equal(worn, Now(s));
    }

    /// <summary>The weapon sets exchanged: a limited augment in one set works whenever that set is in the hand. In both it is one too many (the client's own
    /// count at the socket, 0x14213db30, takes the inactive set too), and either works again as soon as the other bow is off or has another augment.</summary>
    [Fact]
    public void An_augment_in_one_weapon_set_survives_the_exchange_of_the_sets()
    {
        if (!Ready) return;
        static byte[] Swap(byte set) => new LoginWriter().U16(InstanceEquipmentPoe2.SwapWeaponSetId).U8(0).U8(set).ToArray();
        List<(string, int)> Now(InstanceSessionPoe2 of) => [.. ((Dictionary<string, int>)WornStats.Call(of, "PlayerStatBag")!).Where(x => x.Value != 0).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => (x.Key, x.Value))];
        uint life = Core("SoulCoreIgnite"), crit = Core("SoulCoreShock");
        SavedItem Second(uint core) => Piece("Bow", core) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon2Row) };
        var worn = Now(World([Worn("Bow", life)]));
        var s = World([Worn("Bow", life), Second(crit)]);
        for (int n = 0; n < 3; n++)
        {
            Assert.Equal(worn, Now(s));
            s.Handle(Swap(1), 2 * n + 1);
            Assert.NotEqual(worn, Now(s));
            s.Handle(Swap(0), 2 * n + 2);
        }
        Assert.Equal(worn, Now(s));
        var both = World([Worn("Bow", life), Second(life)]);
        Assert.NotEqual(worn, Now(both));
        ItemWorldPoe2.TakeOff(both, Poe2Equipment.Weapon2Row, 1);
        Assert.Equal(worn, Now(both));
    }
}
