using GameServer.Core.Protocol;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The PoE2 camp vendors (PORTING-POE2.md, wave 41): the buy window's stock and buying for gold.</summary>
public class ShopPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] Goodbye = Convert.FromHexString("00A400");
    static byte[] Option(int index) => Convert.FromHexString("00A100" + index.ToString("X2"));
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");
    internal static byte[] Buy(uint item, byte x, byte y, uint inventory = 1) =>
        Convert.FromHexString("00A9" + "00" + item.ToString("X8") + inventory.ToString("X8") + x.ToString("X2") + y.ToString("X2") + "00" + "00" + "00");
    static byte[] Buy(uint item, byte x, byte y, byte tab, byte count) =>
        Convert.FromHexString("00A9" + "00" + item.ToString("X8") + "00000001" + x.ToString("X2") + y.ToString("X2") + tab.ToString("X2") + "00" + count.ToString("X2"));
    static byte[] CtrlBuy(uint item) => Convert.FromHexString("00AD" + "00" + item.ToString("X8") + "00");

    static readonly Poe2Items.ItemType Gold = new(Poe2Items.GoldCoin, 1943, "Gold", 0xaabbccdd, 1, 1, 1, 1, ["Base", "Stack"], MaxStack: 100000);
    static readonly Poe2Items.ItemType Wisdom = new("Metadata/Items/Currency/CurrencyIdentification", 10, "Scroll of Wisdom", 0x11111111, 1, 1, 1, 2,
        ["Base", "Usable", "Stack"], MaxStack: 40, Gold: 25);
    static readonly Poe2Items.ItemType LifeFlask = new(Poe2Items.LesserLifeFlask, 20, "Lesser Life Flask", 0x22222222, 1, 2, 1, 3,
        ["Base", "Mods", "Flask", "Charges"], Flask: new(1, 50, 0, 30, 60, 10), Gold: 30);
    static readonly Poe2Items.ItemType Mace = new("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1", 30, "Wooden Club",
        0x33333333, 2, 4, 1, 4, ["Base", "Mods"], Weapon: new(6, 10, 1450, 11, 500), ClassName: "One Hand Mace", Gold: 40);
    static readonly Poe2Items.ItemType Helmet = new("Metadata/Items/Armours/Helmets/FourHelmetStr1", 31, "Rusted Greathelm",
        0x44444444, 2, 2, 1, 5, ["Base", "Mods", "Armour"], Armour: new(20, 0, 0), ClassName: "Helmet", Gold: 50);
    static readonly Poe2Items.ItemType Late = Mace with { Id = "Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace9", Hash = 0x55555555, DropLevel = 50 };
    // A gamble base (Base alone, HiddenItem) that becomes the helmet.
    static readonly Poe2Items.ItemType HelmetGamble = new("Metadata/Items/Armours/Helmets/FourHelmetStrGamble", 32, "Random Helmet",
        0x66666666, 2, 2, 1, 6, ["Base"], ClassName: "HiddenItem", Gold: 90, Unsellable: true);
    static readonly Poe2Items.ItemType GamblingOmen = new("Metadata/Items/Currency/" + InstanceSessionPoe2.OmenGambling, 33, "Omen of Gambling",
        0x66666667, 1, 1, 1, 8, ["Base", "Stack", "Toggleable", "Usable"], 10, ClassName: "Omen");
    // Cut gems, as the data has them: no price of their own.
    static Poe2Items.ItemType GemType(string id, int row) => new("Metadata/Items/Gems/" + id, row, id, (uint)(0x77770000 + row), 1, 1, 1, 7, ["Base", "SkillGem", "Quality"]);
    static readonly Poe2Items.ItemType SkillGem = GemType("SkillGemTest", 40), SupportGem = GemType("SupportGemTest", 41), LineageGem = GemType("SupportGemLineage", 42);
    static Poe2Gems.Gem GemOf(Poe2Items.ItemType type, string kind, int gemType) => new(type.Id, type.Row, type.Name, type.Hash, type.Row, type.Row, 1, kind, 1, 0, 0, 0,
        new Poe2Gems.Effect(type.Row, type.Name, 1, null, null), [], GemType: gemType);
    static readonly Poe2Gems Gems = new([GemOf(SkillGem, Poe2Gems.SkillKind, 0), GemOf(SupportGem, Poe2Gems.SupportKind, 1),
        GemOf(LineageGem, Poe2Gems.SupportKind, 1) with { SupportData = new(42, "Lineage", "Lineage", 0, 0, [], [], [], false, false, [], Lineage: true) }], []);
    static readonly Dictionary<string, Poe2Items.ItemType> Types =
        new[] { Gold, Wisdom, LifeFlask, Mace, Helmet, Late, HelmetGamble, SkillGem, SupportGem, LineageGem, GamblingOmen }.ToDictionary(t => t.Id);

    static readonly string[] NpcComponents =
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"];

    static ServerObjectPoe2 Npc(string type) => new(type, 210, 200, NpcComponents, SharedStates: [1])
    {
        StateDefaults = [("visible", 1)],
        Talks = new Dictionary<int, NpcTalk> { [21] = new(21, "BuyItems") },
    };

    // In the camp before Una with her buy window open, with 100 gold.
    internal static InstanceSessionPoe2 AtVendor(string type, out IReadOnlyList<byte[]> opened, uint gold = 100, Action<IReadOnlyList<SavedItem>>? onItems = null,
        Action<uint, uint>? onProgress = null, Poe2VendorStocks? stocks = null, uint experience = 0, int seed = 0, bool barks = false, IEnumerable<SavedItem>? items = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, Experience: experience), walkSpeed: 10,
            itemTypes: Types, serverObjects: [Npc(type)], quests: Poe2Quests.Empty, area: Poe2Areas.ById("G1_town"), gold: gold,
            onItems: onItems, onProgress: onProgress, levelStarts: LevelStarts, random: new Random(seed), items: items, gemTable: Gems) { SaleWithShop = true, Barks = barks };
        if (stocks is not null) session.VendorStocks = stocks;
        session.Handle(AreaGenerated, 0);
        session.Handle(Click(0x1001), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(1);
        opened = session.Handle(Option(21), 1);
        return session;
    }

    // Levels 1 to 60, a hundred experience each.
    static readonly IReadOnlyList<uint> LevelStarts = [.. Enumerable.Range(0, 60).Select(i => (uint)(i * 100))];

    static IEnumerable<string> Ids(IEnumerable<byte[]> messages) => messages.Select(m => Convert.ToHexString(m, 0, 2));

    // The 0xde of the window's first stock tab (inventory 0x400) as sent.
    static byte[] FirstTab(IEnumerable<byte[]> opened) =>
        opened.First(m => m[1] == InstanceInventoriesPoe2.InventoryChangeId && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(4)) == 0x400);

    [Fact]
    public void A_vendor_s_stock_outlives_the_area_visit()
    {
        // Two visits of the same character (two sessions, as two areas are) share the Gateway's store: the second shows the
        // lines the first rolled, whatever its own random rolls.
        var stocks = new Poe2VendorStocks();
        var first = AtVendor("Metadata/NPC/Four_Act1/Renly", out var opened, stocks: stocks, seed: 1);
        var row = Poe2Shops.ShopRow("Metadata/NPC/Four_Act1/Renly");
        var kept = stocks.Get(row);
        Assert.NotNull(kept);
        Assert.Equal(1, kept.Level);

        AtVendor("Metadata/NPC/Four_Act1/RenlyAfterIronCount", out var again, stocks: stocks, seed: 2);

        Assert.Same(kept, stocks.Get(row));
        Assert.Equal(FirstTab(opened), FirstTab(again));
    }

    [Fact]
    public void A_line_bought_on_one_visit_is_gone_on_the_next()
    {
        var stocks = new Poe2VendorStocks();
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _, stocks: stocks);
        session.Handle(Buy(0x10000, 0, 0), 2);          // the mace, the Weapons tab's only line

        AtVendor("Metadata/NPC/Four_Act1/Renly", out var again, stocks: stocks);

        Assert.Equal(["Armour"], stocks.Get(12)!.Tabs.Select(t => t.Name));
        Assert.DoesNotContain(again, m => m[1] == InstanceInventoriesPoe2.InventoryChangeId
            && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(4)) == 0x401);   // one stock tab now
    }

    [Fact]
    public void A_stock_seen_levels_ago_is_refreshed_once_per_level_and_sent_whole()
    {
        var stocks = new Poe2VendorStocks();
        AtVendor("Metadata/NPC/Four_Act1/Renly", out _, stocks: stocks);
        Assert.Equal(1, stocks.Get(12)!.Level);

        // Back at level 50 (an area visit later): the stock is brought to the level and the window carries it.
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out var opened, stocks: stocks, experience: 4900);

        Assert.Equal(50, session.Level);
        var stock = stocks.Get(12)!;
        Assert.Equal(50, stock.Level);
        Assert.Contains(Late.Id, stock.Tabs[0].Offers.Select(o => o.TypeId));   // a level 50 base came in with a refresh
        // Every line of the refreshed stock is in the window (0xdf + 0xde per tab, then 0xaf).
        Assert.Equal(stock.Tabs.Sum(t => t.Offers.Count), session.ShopItems.Count);
        Assert.Contains(opened, m => m[0] == 0x00 && m[1] == InstanceNpcsPoe2.ShopWindowId);
    }

    [Fact]
    public void Refresh_to_a_level_applies_one_refresh_per_level_gained()
    {
        var old = Poe2Shops.Stock("Metadata/NPC/Four_Act1/Renly", Types, 5, new Random(1));

        Assert.Same(old, Poe2Shops.RefreshTo(old, 5, 5, "Metadata/NPC/Four_Act1/Renly", Types, new Random(2)));
        Assert.Same(old, Poe2Shops.RefreshTo(old, 7, 5, "Metadata/NPC/Four_Act1/Renly", Types, new Random(2)));

        var stepwise = old;
        var random = new Random(3);
        for (int level = 6; level <= 8; level++) stepwise = Poe2Shops.Refresh(stepwise, "Metadata/NPC/Four_Act1/Renly", Types, level, random);
        var at8 = Poe2Shops.RefreshTo(old, 5, 8, "Metadata/NPC/Four_Act1/Renly", Types, new Random(3));

        Assert.Equal(stepwise.Select(t => (t.Name, string.Join(",", t.Offers.Select(o => o.TypeId)))),
            at8.Select(t => (t.Name, string.Join(",", t.Offers.Select(o => o.TypeId)))));
    }

    [Fact]
    public void The_buy_window_lists_its_tab_inventories_and_tabs()
    {
        var bytes = InstanceNpcsPoe2.ShopWindow(0x1009, 3, [0x400, 0x401], [new(0, "Weapons"), new(1, "Armour", ClientString: 7)]);

        // +0x36: two named stock tabs; +0x37: not an async trade vendor.
        Assert.Equal("00AF" + "00" + "00001009" + "0003" + "02" + "00" + "0002" + "00000400" + "00000401" + "0002"
            + "00" + "FFFFFFFF" + Convert.ToHexString(new GameServer.Core.Protocol.Login.LoginWriter().WStr("Weapons").ToArray()) + "01"
            + "01" + "00000007" + Convert.ToHexString(new GameServer.Core.Protocol.Login.LoginWriter().WStr("Armour").ToArray()) + "01",
            Convert.ToHexString(bytes));
        // No stock: the old empty window.
        Assert.Equal("00AF" + "00" + "00001009" + "0000" + "00" + "00" + "0000" + "0000", Convert.ToHexString(InstanceNpcsPoe2.ShopWindow(0x1009)));
    }

    [Fact]
    public void A_poe2_price_carries_a_u8_and_a_u32_before_its_list()
    {
        var priced = Poe2Items.Create(Wisdom) with { Price = [(Gold.Hash, 300)] };

        // Base: u16 visual, u8, u8, u16 flags (bit 7), u8, then u8 0, u32 0, u8 1, the gold hash (LE), compact 300.
        Assert.Equal("11111111" + "0000" + "0200" + "00" + "00" + "8000" + "00" + "00" + "00000000" + "01" + "DDCCBBAA" + "812C" + "0100",
            Convert.ToHexString(priced.Payload()));
    }

    [Fact]
    public void Buy_messages_are_read_and_framed()
    {
        var buy = Buy(0x10001, 3, 1);
        Assert.Equal(new InstanceNpcsPoe2.Buy(0x10001, 1, 3, 1, 0, 0, 0), InstanceNpcsPoe2.ReadBuy(buy));
        Assert.Equal(0x10002u, InstanceNpcsPoe2.ReadCtrlBuy(CtrlBuy(0x10002)));
        var other = Convert.FromHexString("00AA00" + new string('0', 32) + "0000");

        var split = InstanceSessionPoe2.Split([.. buy, .. CtrlBuy(5), .. other, .. Goodbye], out int rest);

        Assert.Equal(4, split.Count);
        Assert.Equal(buy.Length + 8 + 21 + 3, rest);
        Assert.Null(InstanceNpcsPoe2.BuyLength(buy.AsSpan(0, 15)));
    }

    [Fact]
    public void Renly_sells_martial_gear_at_the_level_and_Una_the_supplies()
    {
        var renly = Poe2Shops.Stock("Metadata/NPC/Four_Act1/Renly", Types, 1, new Random(1));
        var una = Poe2Shops.Stock("Metadata/NPC/Four_Act1/UnaHoodedOneInjured", Types, 1, new Random(1));

        Assert.Equal(["Weapons", "Armour"], renly.Select(t => t.Name));
        Assert.Equal([Mace.Id], renly[0].Offers.Select(o => o.TypeId));          // the level 50 mace is left out
        Assert.Equal([Helmet.Id], renly[1].Offers.Select(o => o.TypeId));
        Assert.Equal(50, renly[1].Offers[0].Gold);                               // its GoldBaseTypePrices value
        Assert.All(renly.SelectMany(t => t.Offers), o => Assert.False(o.Restock)); // sold once
        Assert.Equal(["Supplies"], una.Select(t => t.Name));                     // no caster gear in these types
        Assert.Equal([LifeFlask.Id, Wisdom.Id], una[0].Offers.Select(o => o.TypeId));
        Assert.Equal([30, 25], una[0].Offers.Select(o => o.Gold));
        Assert.All(una[0].Offers, o => Assert.True(o.Restock));
        Assert.Contains(Late.Id, Poe2Shops.Stock("Metadata/NPC/Four_Act1/Renly", Types, 50, new Random(1))[0].Offers.Select(o => o.TypeId));
        Assert.Empty(Poe2Shops.Stock("Metadata/NPC/Four_Act1/Una", new Dictionary<string, Poe2Items.ItemType>(), 1, new Random(1)));
        Assert.Equal((12, 13, 14, 0), (Poe2Shops.ShopRow(Poe2Shops.Vendor.Weapons), Poe2Shops.ShopRow(Poe2Shops.Vendor.Magic),
            Poe2Shops.ShopRow(Poe2Shops.Vendor.Gamble), Poe2Shops.ShopRow(Poe2Shops.VendorOf("Metadata/NPC/Four_Act1/HoodedMentor"))));
    }

    [Fact]
    public void A_rolled_line_is_sold_once()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _);

        var sent = session.Handle(Buy(0x10000, 0, 0), 2);

        // The mace leaves its tab (no item in the change) and the window.
        Assert.Equal(InstanceInventoriesPoe2.InventoryChange(0x400, 2, [0x10000], [], InstanceNpcsPoe2.ShopManager), sent[0]);
        Assert.DoesNotContain(0x10000u, session.ShopItems);
        Assert.Equal(60u, session.Gold);
        Assert.Empty(session.Handle(Buy(0x10000, 0, 0), 3));
    }

    [Fact]
    public void Buy_items_sends_each_tab_inventory_with_its_priced_items_then_the_window()
    {
        AtVendor("Metadata/NPC/Four_Act1/Una", out var opened);

        // The stock tab, the (empty) Buyback grid, the window, then the sale (SalePoe2Tests).
        Assert.Equal(["00DF", "00DE", "00DF", "00DE", "00AF", "00DF", "00DF", "00D9"], Ids(opened));
        Assert.Equal(InstanceInventoriesPoe2.AddInventory(0x400, InstanceNpcsPoe2.ShopTabSlot, InstanceNpcsPoe2.ShopManager), opened[0]);
        // 12 × 11: the window's tab bar sits on its bottom edge, and a twelfth row pushed the tabs onto the title.
        Assert.Equal("00DF" + "00" + "01" + "00000400" + "35" + "4D" + "0C" + "0B" + "00" + "00", Convert.ToHexString(opened[0]));
        Assert.Equal(InstanceInventoriesPoe2.InventoryChange(0x400, 1, [],
            [new(0x10000, 0, 0, Poe2Shops.Priced(LifeFlask, new(LifeFlask.Id, 1, 30), Gold)),
             new(0x10001, 1, 0, Poe2Shops.Priced(Wisdom, new(Wisdom.Id, 1, 25), Gold))], InstanceNpcsPoe2.ShopManager), opened[1]);
        Assert.Equal(InstanceInventoriesPoe2.AddInventory(InstanceNpcsPoe2.BuybackTabId, InstanceNpcsPoe2.ShopTabSlot, InstanceNpcsPoe2.ShopManager), opened[2]);
        Assert.Equal(InstanceInventoriesPoe2.InventoryChange(InstanceNpcsPoe2.BuybackTabId, 1, [], [], InstanceNpcsPoe2.ShopManager), opened[3]);
        // One named tab, then the Buyback grid: the client names every inventory from +0x36 on "Buyback".
        Assert.Equal(InstanceNpcsPoe2.ShopWindow(0x1001, 13, [0x400, InstanceNpcsPoe2.BuybackTabId], [new(0, "Supplies")]), opened[4]);
        Assert.Equal(0x01, opened[4][9]);
    }

    [Fact]
    public void A_sold_item_shows_in_the_buyback_tab_at_the_gold_paid()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _);
        session.Handle(Buy(0x10000, 0, 0), 2);
        var club = Assert.Single(session.MainInventory);
        uint before = session.Gold;

        var sent = session.Handle(CtrlBuy(club.Id), 3);   // Ctrl + click: sold
        int price = (int)(session.Gold - before);   // whatever Poe2Shops.SellPrice paid

        Assert.Equal(["00DE", "02DB", "00DE"], Ids(sent));
        var sold = Assert.Single(session.Buyback);
        Assert.Equal((Mace.Hash, price), (sold.Item.TypeHash, sold.Gold));
        // The Buyback grid gets the club under the next shop item id (after Renly's two lines), priced in gold.
        uint id = 0x10002;
        Assert.Equal(InstanceInventoriesPoe2.InventoryChange(InstanceNpcsPoe2.BuybackTabId, 2, [],
            [new(id, 0, 0, club.Item with { Price = [(Gold.Hash, (uint)price)] })], InstanceNpcsPoe2.ShopManager), sent[2]);
        Assert.Contains(id, session.ShopItems);
    }

    [Fact]
    public void Buying_back_pays_the_sale_price_and_returns_the_same_item()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _);
        session.Handle(Buy(0x10000, 0, 0), 2);
        var club = Assert.Single(session.MainInventory).Item;
        uint before = session.Gold;
        session.Handle(CtrlBuy(Assert.Single(session.MainInventory).Id), 3);
        uint gold = session.Gold;
        int price = (int)(gold - before);

        var sent = session.Handle(Buy(0x10002, 3, 1), 4);

        Assert.Equal(["00DE", "00DE", "02DB"], Ids(sent));
        // The Buyback grid empties (revision 3: the old line leaves), the club is back at the cell, the gold down.
        Assert.Equal(InstanceInventoriesPoe2.InventoryChange(InstanceNpcsPoe2.BuybackTabId, 3, [0x10002], [], InstanceNpcsPoe2.ShopManager), sent[0]);
        var back = Assert.Single(session.MainInventory);
        Assert.Equal((3, 1), (back.X, back.Y));
        Assert.Equal(club.Payload(), back.Item.Payload());   // the same item, not a new one of its type
        Assert.Empty(back.Item.Price);
        Assert.Equal(gold - (uint)price, session.Gold);
        Assert.Empty(session.Buyback);
        Assert.Empty(session.Handle(Buy(0x10002, 0, 0), 5));   // gone: nothing to buy twice
    }

    [Fact]
    public void A_sale_and_a_buyback_have_the_vendor_say_its_line()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _, barks: true);
        session.Handle(Buy(0x10000, 0, 0), 2);

        var sold = session.Handle(CtrlBuy(Assert.Single(session.MainInventory).Id), 3);
        var back = session.Handle(Buy(0x10002, 3, 1), 4);

        // S→C 0x2e5: route 0, the event (NPCVendorDialogueConditions _5: 1 Sell, 7 Buyback), the vendor's object.
        Assert.Equal("02E5" + "00" + "0001" + "00001001", Convert.ToHexString(sold[^1]));
        Assert.Equal(InstanceNpcsPoe2.VendorDialogue(0x1001, InstanceNpcsPoe2.VendorEvent.Buyback), back[^1]);
    }

    [Fact]
    public void A_buy_has_no_vendor_line_from_the_server_and_the_barks_switch_turns_them_off()
    {
        // The client plays a buy's line itself (0x14064f640, with the item); with the barks off a sale sends none either.
        var on = AtVendor("Metadata/NPC/Four_Act1/Renly", out _, barks: true);
        Assert.DoesNotContain(on.Handle(Buy(0x10000, 0, 0), 2), m => Ids([m]).Single() == "02E5");
        var off = AtVendor("Metadata/NPC/Four_Act1/Renly", out _);
        off.Handle(Buy(0x10000, 0, 0), 2);
        Assert.DoesNotContain(off.Handle(CtrlBuy(Assert.Single(off.MainInventory).Id), 3), m => Ids([m]).Single() == "02E5");
    }

    [Fact]
    public void The_buyback_list_outlives_the_window_and_shows_at_the_next_vendor()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _);
        session.Handle(Buy(0x10000, 0, 0), 2);
        session.Handle(CtrlBuy(Assert.Single(session.MainInventory).Id), 3);
        session.Handle(Goodbye, 4);

        session.Handle(Click(0x1001), 5);
        session.Handle(InstanceCombatPoe2Tests.Release, 5);
        session.Tick(6);
        var opened = session.Handle(Option(21), 7);

        // Renly's Armour tab (the bought club left his Weapons tab, now empty), then the Buyback grid with the club (the id
        // after the helmet's), then 0xaf (G1_Weapons) with +0x36 = 1.
        Assert.Empty(session.Handle(Buy(0x10001, 0, 0), 8));   // stale helmet id from the first window
        var grid = opened[3];
        Assert.Equal(InstanceInventoriesPoe2.InventoryChange(InstanceNpcsPoe2.BuybackTabId, 1, [],
            [new(0x10004, 0, 0, Assert.Single(session.Buyback).Item with { Price = [(Gold.Hash, (uint)Assert.Single(session.Buyback).Gold)] })],
            InstanceNpcsPoe2.ShopManager), grid);
        Assert.Equal(InstanceNpcsPoe2.ShopWindow(0x1001, 12, [0x400, InstanceNpcsPoe2.BuybackTabId], [new(0, "Armour")]), opened[4]);
    }

    // Finn's window names its tabs with the client's GambleTabName strings: each tab element carries its ClientStrings row
    // and an empty name, which the window's setup (0x1406168d0) replaces with the row's text.
    [Fact]
    public void Finns_gamble_tabs_are_named_by_the_clients_strings()
    {
        AtVendor("Metadata/NPC/Four_Act1/Finn", out var opened);

        var window = opened.Single(m => m[0] == 0 && m[1] == InstanceNpcsPoe2.ShopWindowId);
        Assert.Equal(InstanceNpcsPoe2.ShopWindow(0x1001, 14, [0x400, InstanceNpcsPoe2.BuybackTabId],
            [new(0, "", ClientString: Poe2Shops.GambleTabArmour)]), window);
        Assert.EndsWith("0001" + "00" + (Poe2Build.Is100 ? "0000232A" : "00002323") + "0000" + "01", Convert.ToHexString(window));   // row 9002, 8995 before 1.0
    }

    // "a 50% chance of costing no Gold and not consuming this Omen": free and kept, or paid and spent.
    [Fact]
    public void An_omen_of_gambling_makes_half_the_gambles_free()
    {
        int free = 0;
        for (int seed = 0; seed < 200; seed++)
        {
            var session = AtVendor("Metadata/NPC/Four_Act1/Finn", out _, gold: 100000, seed: seed, items: [new SavedItem(1, 11, 4, GamblingOmen.Hash, 1)]);
            WornStats.SwitchOn(session, 1, GamblingOmen.Hash);
            Assert.NotEmpty(session.Handle(CtrlBuy(0x10000), 2));
            Assert.Contains(session.MainInventory, e => e.Item.TypeHash == Helmet.Hash);
            Assert.Equal(session.Gold == 100000, session.ActiveOmens.Count == 1);
            Assert.Equal(session.Gold == 100000 ? 1 : 0, session.MainInventory.Count(e => e.Item.TypeHash == GamblingOmen.Hash));
            if (session.Gold == 100000) free++;
        }
        Assert.InRange(free, 72, 128);                                                 // four standard deviations

        // Not a gamble: it is not spent.
        var una = AtVendor("Metadata/NPC/Four_Act1/Una", out _, gold: 10000, items: [new SavedItem(1, 11, 4, GamblingOmen.Hash, 1)]);
        WornStats.SwitchOn(una, 1, GamblingOmen.Hash);
        una.Handle(CtrlBuy(0x10001), 2);
        Assert.True(una.Gold < 10000);
        Assert.Single(una.ActiveOmens);
    }

    [Fact]
    public void The_buyback_list_keeps_the_latest_sales()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _, gold: 10000);
        for (int i = 0; i < InstanceSessionPoe2.BuybackLimit + 3; i++)
        {
            session.Handle(CtrlBuy(0x10001), 2 + 2 * i);                                        // a Scroll of Wisdom
            session.Handle(CtrlBuy(Assert.Single(session.MainInventory).Id), 3 + 2 * i);        // sold again
        }

        Assert.Equal(InstanceSessionPoe2.BuybackLimit, session.Buyback.Count);
    }

    [Fact]
    public void A_buy_pays_gold_and_puts_the_item_in_the_cell_chosen()
    {
        IReadOnlyList<SavedItem>? saved = null;
        uint? savedGold = null;
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _, onItems: i => saved = i, onProgress: (_, g) => savedGold = g);

        var sent = session.Handle(Buy(0x10000, 4, 2), 2);

        Assert.Equal(["00DE", "00DE", "02DB"], Ids(sent));
        Assert.Equal(InstanceInventoriesPoe2.InventoryChange(0x400, 2, [0x10000],
            [new(0x10000, 0, 0, Poe2Shops.Priced(LifeFlask, new(LifeFlask.Id, 1, 30), Gold))], InstanceNpcsPoe2.ShopManager), sent[0]);
        Assert.Equal(InstancePassivesPoe2.Gold(70), sent[2]);
        Assert.Equal(70u, session.Gold);
        Assert.Equal(70u, savedGold);
        var flask = Assert.Single(session.MainInventory);
        Assert.Equal((4, 2, LifeFlask.Hash), (flask.X, flask.Y, flask.Item.TypeHash));
        Assert.Empty(flask.Item.Price);
        Assert.Equal(0, flask.Item.Charges);   // "Flasks can only hold charges while in a Flask slot" (KeywordPopups row 132)
        Assert.Contains(saved!, s => s.TypeHash == LifeFlask.Hash);
    }

    [Fact]
    public void The_1_0_buy_message_buys_when_no_reward_window_is_open()
    {
        // 1.0 sends the buy as wire 0xb6, as it does the reward pick (live 2026-12-20).
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _);
        byte[] wire = [0x00, 0xb6, .. Buy(0x10000, 4, 2)[2..]];
        byte[] pick = Assert.Single(InstanceSessionPoe2.Split(wire, out _, Poe2WireIds.Client100));
        var lines = new List<string>();
        session.VendorLog = lines.Add;

        var sent = session.Handle(pick, 2);

        Assert.Equal(["00DE", "00DE", "02DB"], Ids(sent));
        Assert.Equal(70u, session.Gold);
        Assert.Equal(LifeFlask.Hash, Assert.Single(session.MainInventory).Item.TypeHash);
        Assert.Contains("for 30 gold", Assert.Single(lines));
    }

    // Wire 0xb8 as the 1.0 client's builder 0x1424f9290 fills it: item, inventory, tab, flags, compact count, sequence.
    static byte[] Quantity(uint item, byte count, byte flags = 0, byte tab = 0, uint inventory = 1) =>
        Convert.FromHexString("00AB" + "00" + item.ToString("X8") + inventory.ToString("X8") + tab.ToString("X2") + flags.ToString("X2") + count.ToString("X2") + "0001");

    [Fact]
    public void A_1_0_quantity_is_bought_whole_or_not_at_all()
    {
        if (!Poe2Build.Is100) return;
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _);
        var lines = new List<string>();
        session.VendorLog = lines.Add;
        uint gold = session.Gold;

        // One flask as a quantity of one; two do not stack; a message that is not exactly 0xab is logged and buys nothing.
        Assert.Empty(session.Handle(Quantity(0x10000, 2), 2));
        byte[] odd = Quantity(0x10000, 1, flags: 0x80);
        Assert.Empty(session.Handle(odd, 2));
        Assert.Contains(Convert.ToHexString(odd), lines[^1]);
        Assert.Empty(session.MainInventory);
        Assert.Equal(gold, session.Gold);

        Assert.NotEmpty(session.Handle(Quantity(0x10000, 1), 2));
        Assert.Equal(LifeFlask.Hash, Assert.Single(session.MainInventory).Item.TypeHash);
        Assert.Equal(gold - 30, session.Gold);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void A_1_0_ctrl_click_buys_the_line_once_whatever_its_tab(byte tab)
    {
        if (!Poe2Build.Is100) return;
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _);

        // Without Shift the count is 0. The byte before the flags is the tab: read as the count, the first tab sold nothing.
        Assert.NotEmpty(session.Handle(Quantity(0x10000, 0, tab: tab), 2));
        Assert.Equal((1, 70u), (session.MainInventory.Count, session.Gold));
        // Not another inventory of the player's, and not more than the gold reaches.
        Assert.Empty(session.Handle(Quantity(0x10000, 0, tab: tab, inventory: 2), 2));
        session.Handle(Quantity(0x10000, 0, tab: tab), 2);
        session.Handle(Quantity(0x10000, 0, tab: tab), 2);
        Assert.Equal(["02DB"], Ids(session.Handle(Quantity(0x10000, 0, tab: tab), 2)));
        Assert.Equal((3, 10u), (session.MainInventory.Count, session.Gold));
    }

    [Fact]
    public void A_stackable_goes_to_the_cell_chosen_and_onto_the_stack_there()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _);

        session.Handle(Buy(0x10001, 0, 0), 2);
        session.Handle(Buy(0x10001, 5, 3), 2);
        session.Handle(Buy(0x10001, 5, 3), 2);

        Assert.Equal([(0, 0, 1), (5, 3, 2)], session.MainInventory.Select(e => ((int)e.X, (int)e.Y, (int)e.Item.StackSize)).Order());
        // Bought so, it is a stack like any other: the next Ctrl + click fills it up.
        session.Handle(CtrlBuy(0x10001), 3);
        Assert.Equal((2, 4), (session.MainInventory.Count, session.MainInventory.Sum(e => e.Item.StackSize)));
    }

    [Fact]
    public void A_buy_into_a_cell_brings_the_number_picked_up()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _, gold: 1000);

        // Shift + click, then a click on the cell (the 1.0 sender 0x1405119d0 writes the count last), whatever the tab.
        session.Handle(Buy(0x10001, 5, 3, tab: 2, count: 5), 2);
        var scrolls = Assert.Single(session.MainInventory);
        Assert.Equal((5, 3, 5, 875u), (scrolls.X, scrolls.Y, scrolls.Item.StackSize, session.Gold));

        // One of a thing that does not stack keeps its cell; two are refused, as is more than a stack.
        session.Handle(Buy(0x10000, 7, 1, tab: 0, count: 1), 3);
        Assert.Contains(session.MainInventory, e => (e.X, e.Y, e.Item.TypeHash) == (7, 1, LifeFlask.Hash));
        Assert.Empty(session.Handle(Buy(0x10000, 9, 1, tab: 0, count: 2), 4));
        Assert.Empty(session.Handle(Buy(0x10001, 9, 1, tab: 0, count: 41), 5));
        Assert.Equal((2, 845u), (session.MainInventory.Count, session.Gold));
    }

    // The client asks for a Buyback stack whole: with Shift its count is all the line holds (1.0 0x14051b61b), and gold below
    // the whole price ends the purchase before anything is sent (0x14051d9ec). A part is no request of its own.
    [Fact]
    public void A_buyback_stack_is_bought_whole_or_not_at_all()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _, gold: 0, items: [new(1, 0, 0, Wisdom.Hash, 40)]);
        session.Handle(CtrlBuy(Assert.Single(session.MainInventory).Id), 2);
        Assert.Equal(80u, session.Gold);   // 40 at 2 each

        Assert.Empty(session.Handle(Buy(0x10002, 5, 3, tab: 1, count: 15), 3));
        Assert.Empty(session.Handle(Buy(0x10002, 5, 3, tab: 1, count: 41), 3));
        var kept = Assert.Single(session.Buyback);
        Assert.Equal((40, 80, 0, 80u), (kept.Item.StackSize, kept.Gold, session.MainInventory.Count, session.Gold));

        session.Handle(Buy(0x10002, 5, 3, tab: 1, count: 40), 4);
        var back = Assert.Single(session.MainInventory);
        Assert.Equal((5, 3, 40, 0u, 0), (back.X, back.Y, back.Item.StackSize, session.Gold, session.Buyback.Count));
    }

    [Theory]
    [InlineData(80, 40, 15, 30)]
    [InlineData(10, 4, 1, 3)]     // 2.5, rounded up
    [InlineData(10, 4, 4, 10)]
    [InlineData(0, 4, 1, 1)]
    public void A_part_of_a_line_costs_its_share_rounded_up(int gold, int stack, int pieces, int price) =>
        Assert.Equal(price, Poe2Shops.PriceOf(new(Wisdom.Id, stack, gold), pieces));

    // The client's value of a cut gem (1.0 0x142b935f0) x 0.11, cut: SkillGemGoldPricePerLevel 11, 161 (level 2, from 768
    // experience) ... 13750 (level 20) + SkillGemGoldPricePerQuality 9828 (20 %); GameConstants SupportGemGoldPrice 228 and
    // LineageSupportGemGoldPrice 9091. One price for the quick sale, the sell window's offer and the buyback.
    [Theory]
    [InlineData("SkillGemTest", 0, 0, 1)]
    [InlineData("SkillGemTest", 767, 0, 1)]
    [InlineData("SkillGemTest", 768, 0, 17)]
    [InlineData("SkillGemTest", int.MaxValue, 0, 1512)]
    [InlineData("SkillGemTest", 768, 20, 1098)]
    [InlineData("SupportGemTest", 1, 0, 25)]
    [InlineData("SupportGemLineage", 1, 0, 1000)]
    public void A_gem_sells_at_the_price_the_client_shows(string id, int experience, byte quality, uint price)
    {
        var type = Types["Metadata/Items/Gems/" + id];
        SavedItem[] held = [new(1, 0, 0, type.Hash, 1, GemExperience: experience, Craft: quality > 0 ? new(Quality: quality) : null)];
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _, gold: 0, items: held);
        uint gem = Assert.Single(session.MainInventory).Id;

        session.Handle(Convert.FromHexString("00D3" + "00" + "00000001" + gem.ToString("X8") + "0000" + "FFFF" + "3412"), 2);
        Assert.Equal((1, (int)price), (session.SaleOffer.Count, session.SaleGold));

        var quick = AtVendor("Metadata/NPC/Four_Act1/Una", out _, gold: 0, items: held);
        quick.Handle(CtrlBuy(Assert.Single(quick.MainInventory).Id), 2);
        Assert.Equal((price, (int)price), (quick.Gold, Assert.Single(quick.Buyback).Gold));
        quick.Handle(Buy(0x10002, 0, 0), 3);
        Assert.Equal((0u, experience), (quick.Gold, Assert.Single(quick.MainInventory).Item.GemExperience));
    }

    static byte[] Chat(string text) =>
        new GameServer.Core.Protocol.Login.LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr(text).U8(0).ToArray();

    [Theory]
    [InlineData("/gold 1,000", 1100u)]
    [InlineData("/gold set 5", 5u)]
    [InlineData("/gold", 100u)]
    public void The_gold_command_adds_or_sets_the_characters_gold(string line, uint gold)
    {
        uint? saved = null;
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _, onProgress: (_, g) => saved = g);

        var sent = session.Handle(Chat(line), 2);

        Assert.Equal(InstancePassivesPoe2.Gold(gold), sent[0]);
        Assert.Equal(gold, session.Gold);
        if (line != "/gold") Assert.Equal(gold, saved);
    }

    [Fact]
    public void A_ctrl_buy_stacks_currency_in_the_main_inventory()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _);

        session.Handle(CtrlBuy(0x10001), 2);
        session.Handle(CtrlBuy(0x10001), 3);

        var wisdom = Assert.Single(session.MainInventory);
        Assert.Equal((ushort)2, wisdom.Item.StackSize);
        Assert.Equal(50u, session.Gold);   // 25 each: the Scroll of Wisdom's GoldBaseTypePrices cost
    }

    [Fact]
    public void A_ctrl_click_on_an_inventory_item_sells_it_to_the_open_vendor()
    {
        var saved = new List<IReadOnlyList<SavedItem>>();
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _, onItems: saved.Add);
        session.Handle(Buy(0x10000, 0, 0), 2);
        var club = Assert.Single(session.MainInventory);
        uint gold = session.Gold;
        int price = Poe2Shops.SellPrice(club.Item, ShopType(club), Poe2ModTable.Empty);

        // 0xad with a main inventory item id (Ctrl + click, wave 52): the item leaves the inventory, the gold goes up.
        var sent = session.Handle(Convert.FromHexString("00AD" + "00" + club.Id.ToString("X8") + "00"), 3);

        // Then the club in the Buyback tab (A_sold_item_shows_in_the_buyback_tab_at_the_gold_paid).
        Assert.Equal(["00DE", Convert.ToHexString(InstancePassivesPoe2.Gold(gold + (uint)price), 0, 2), "00DE"], Ids(sent));
        Assert.Equal(InstancePassivesPoe2.Gold(gold + (uint)price), sent[1]);
        Assert.Empty(session.MainInventory);
        Assert.Empty(saved[^1]);
    }

    // Ctrl + click, the held item and the sell window's Accept, each with one gold too little room and with exactly enough.
    [Theory]
    [InlineData("quick")]
    [InlineData("held")]
    [InlineData("window")]
    public void A_sale_requires_room_for_the_whole_price(string route)
    {
        uint price = (uint)Poe2Shops.SellPrice(Poe2Items.Create(Mace), Mace, Poe2ModTable.Empty);
        Assert.InRange(price, 1u, 100u);
        foreach (uint room in new[] { price - 1, price })
        {
            var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _, gold: uint.MaxValue - room, items: [new SavedItem(1, 0, 0, Mace.Hash, 1)]);
            uint club = Assert.Single(session.MainInventory).Id;
            if (route == "window")
            {
                session.Handle(Convert.FromHexString($"00D30000000001{club:X8}0000FFFF3412"), 2);
                Assert.Equal((int)price, session.SaleGold);
            }
            if (route == "held") session.Handle(Convert.FromHexString($"002A0000000001{club:X8}000000"), 2);
            session.Handle(route switch { "held" => Convert.FromHexString("00AE00"), "window" => Convert.FromHexString("00D70000000001"), _ => CtrlBuy(club) }, 3);

            Assert.Equal(room == price ? uint.MaxValue : uint.MaxValue - room, session.Gold);
            Assert.Equal(room == price ? 0 : 1, session.SavedItems.Count(s => s.TypeHash == Mace.Hash));
        }
    }

    [Fact]
    public void A_ctrl_click_sells_nothing_without_the_vendor_window()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _);
        session.Handle(Buy(0x10000, 0, 0), 2);
        var club = Assert.Single(session.MainInventory);
        session.Handle(Goodbye, 3);

        Assert.Empty(session.Handle(Convert.FromHexString("00AD" + "00" + club.Id.ToString("X8") + "00"), 4));
        Assert.Single(session.MainInventory);
    }

    // The client's own sell price (0x1426fb8e0): GoldBaseTypePrices' cost × 0.11; a Golden Visage (3000) showed 330 live.
    [Fact]
    public void A_normal_item_sells_for_eleven_percent_of_its_base_cost()
    {
        var club = Types.Values.First(t => Poe2Items.IsGearBase(t)) with { Gold = 3000, Unsellable = false };
        Assert.Equal(330, Poe2Shops.SellPrice(Poe2Items.Create(club), club, Poe2ModTable.Empty));
        Assert.Equal(0, Poe2Shops.SellPrice(Poe2Items.Create(club), club with { Unsellable = true }, Poe2ModTable.Empty));
    }

    static Poe2Items.ItemType ShopType(Poe2Inventory.Entry e) => Types.Values.Single(t => t.Hash == e.Item.TypeHash);

    [Fact]
    public void Without_enough_gold_only_the_gold_is_sent_again()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _, gold: 10);

        var sent = session.Handle(Buy(0x10000, 0, 0), 2);

        Assert.Equal([InstancePassivesPoe2.Gold(10)], sent);
        Assert.Empty(session.MainInventory);
    }

    [Fact]
    public void After_the_dialogue_ends_nothing_can_be_bought()
    {
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _);

        session.Handle(Goodbye, 2);

        Assert.Empty(session.ShopItems);
        Assert.Empty(session.Handle(CtrlBuy(0x10001), 3));
        Assert.Equal(100u, session.Gold);
    }

    [Fact]
    public void A_line_picked_before_a_level_up_is_still_the_item_shown_and_a_new_window_has_new_ids()
    {
        var stocks = new Poe2VendorStocks();
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _, stocks: stocks, gold: 1000);
        var shown = stocks.Get(12)!.Tabs[0].Offers[0];
        uint[] old = [.. session.ShopItems];

        // Level 50 with the window still open: the stock is the one shown, so the old pick gives and costs what it says.
        WornStats.Set(session, "_level", 50);
        Assert.NotEmpty(session.Handle(CtrlBuy(old[0]), 2));
        Assert.Equal(1000u - (uint)shown.Gold, session.Gold);
        Assert.Equal(shown.TypeId, ShopType(Assert.Single(session.MainInventory)).Id);
        Assert.Equal(1, stocks.Get(12)!.Level);

        // Opened again the stock is of the level, every line has an id of its own, and an old id buys nothing.
        session.Handle(Goodbye, 3);
        Assert.Empty(session.Handle(CtrlBuy(old[1]), 3));
        session.Handle(Click(0x1001), 4);
        session.Handle(InstanceCombatPoe2Tests.Release, 4);
        session.Tick(5);
        session.Handle(Option(21), 6);
        Assert.Equal(50, stocks.Get(12)!.Level);
        Assert.NotEmpty(session.ShopItems);
        Assert.Empty(session.ShopItems.Intersect(old));
        foreach (uint id in old) Assert.Empty(session.Handle(CtrlBuy(id), 7));
        Assert.Equal(1000u - (uint)shown.Gold, session.Gold);
        Assert.Single(session.MainInventory);
    }

    [Fact]
    public void A_sold_line_is_not_sold_again_by_a_repeated_message_and_the_others_stay_on_sale()
    {
        var stocks = new Poe2VendorStocks();
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _, stocks: stocks, gold: 1000);
        session.Handle(Buy(0x10000, 0, 0), 2);
        Assert.Equal(960u, session.Gold);
        for (int again = 0; again < 3; again++) Assert.Empty(session.Handle(Buy(0x10000, 4, 0), 3 + again));
        session.Handle(Goodbye, 7);
        Assert.Empty(session.Handle(Buy(0x10000, 4, 0), 7));
        session.Handle(Click(0x1001), 8);
        session.Handle(InstanceCombatPoe2Tests.Release, 8);
        session.Tick(9);
        session.Handle(Option(21), 10);
        Assert.Empty(session.Handle(Buy(0x10000, 4, 0), 11));
        Assert.Equal((960u, 1), (session.Gold, session.MainInventory.Count));

        var other = stocks.Get(12)!.Tabs.Single().Offers[0];
        uint id = session.ShopItems.First();
        session.Handle(Buy(id, 4, 0), 12);
        Assert.Equal(960u - (uint)other.Gold, session.Gold);
        Assert.Equal([Mace.Hash, Types[other.TypeId].Hash], session.MainInventory.Select(e => e.Item.TypeHash));
    }

    [Fact]
    public void A_buyback_refused_for_want_of_room_stays_at_its_price_until_there_is_room()
    {
        // The mace has the only 2 x 4 cells; a flask moved into them once it is sold leaves no place for it.
        SavedItem At(int x, int y, Poe2Items.ItemType type) => new(1, (byte)x, (byte)y, type.Hash, 1);
        var session = AtVendor("Metadata/NPC/Four_Act1/Renly", out _, items: [At(0, 0, Mace), .. from x in Enumerable.Range(2, 10) from y in new[] { 0, 2 } select At(x, y, LifeFlask),
            .. Enumerable.Range(0, 12).Select(x => At(x, 4, Wisdom))]);
        void Flask(int fromX, int toX, double at)
        {
            uint id = session.MainInventory.Single(e => (e.X, e.Y) == (fromX, 0)).Id;
            session.Handle(Convert.FromHexString($"002A0000000001{id:X8}000000"), at);
            session.Handle(Convert.FromHexString($"002C0000000001{toX:X8}00000000000000"), at);
            Assert.Null(session.Held);
        }
        var club = session.MainInventory.Single(e => e.Item.TypeHash == Mace.Hash);
        session.Handle(CtrlBuy(club.Id), 2);
        var sold = Assert.Single(session.Buyback);
        uint gold = session.Gold, line = session.ShopItems.Max();
        Flask(2, 0, 3);

        for (int again = 0; again < 2; again++) Assert.Equal([InstancePassivesPoe2.Gold(gold)], session.Handle(CtrlBuy(line), 4));
        Assert.Equal((gold, 32), (session.Gold, session.MainInventory.Count));
        Assert.Equal(sold, Assert.Single(session.Buyback));

        Flask(0, 2, 5);
        session.Handle(CtrlBuy(line), 6);
        Assert.Equal(gold - (uint)sold.Gold, session.Gold);
        Assert.Equal(club.Item.Payload(), session.MainInventory.Single(e => e.Item.TypeHash == Mace.Hash).Item.Payload());
        Assert.Empty(session.Buyback);
        Assert.Empty(session.Handle(CtrlBuy(line), 7));
        Assert.Equal(33, session.MainInventory.Count);
    }

    [Fact]
    public void A_buyback_out_of_the_middle_makes_room_for_one_sale_before_the_oldest_goes()
    {
        const int limit = InstanceSessionPoe2.BuybackLimit;
        var session = AtVendor("Metadata/NPC/Four_Act1/Una", out _, gold: 50000,
            items: [.. Enumerable.Range(1, limit + 2).Select(n => new SavedItem(1, (byte)(n % 12), (byte)(n / 12), Wisdom.Hash, (ushort)n))]);
        void Sell(int stack) => session.Handle(CtrlBuy(session.MainInventory.Single(e => e.Item.StackSize == stack).Id), 2 + stack);
        IEnumerable<int> Listed() => session.Buyback.Select(b => (int)b.Item.StackSize);
        for (int n = 1; n <= limit; n++) Sell(n);
        Assert.Equal(Enumerable.Range(1, limit), Listed());

        uint line = session.ShopItems.OrderDescending().ElementAt(9);     // the tenth oldest: the newest line has the lowest id
        session.Handle(Buy(line, 11, 4), 50);
        Assert.Equal(10, session.MainInventory.Single(e => (e.X, e.Y) == (11, 4)).Item.StackSize);
        Assert.Equal(Enumerable.Range(1, limit).Where(n => n != 10), Listed());

        Sell(limit + 1);
        Assert.Equal(Enumerable.Range(1, limit + 1).Where(n => n != 10), Listed());
        Sell(limit + 2);
        Assert.Equal(Enumerable.Range(2, limit + 1).Where(n => n != 10), Listed());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_stack_with_room_for_a_part_only_is_bought_whole_or_not_at_all(int freeCells)
    {
        // Five scrolls for 125 gold, one free unit in the only stack of them, and none or one free cell.
        var stocks = new Poe2VendorStocks();
        const string una = "Metadata/NPC/Four_Act1/Una";
        stocks.Set(Poe2Shops.ShopRow(una), new(una, 1, [new("Supplies", [new(Wisdom.Id, 5, 125)])]));
        var session = AtVendor(una, out _, gold: 1000, stocks: stocks, items: [new(1, 0, 0, Wisdom.Hash, 39),
            .. Enumerable.Range(1, 59 - freeCells).Select(n => new SavedItem(1, (byte)(n % 12), (byte)(n / 12), SkillGem.Hash, 1))]);
        uint line = Assert.Single(session.ShopItems);

        foreach (byte[] ask in new[] { CtrlBuy(line), Buy(line, 0, 0) })
        {
            uint before = session.Gold;
            int had = session.MainInventory.Where(e => e.Item.TypeHash == Wisdom.Hash).Sum(e => e.Item.StackSize);
            session.Handle(ask, 2);
            int got = session.MainInventory.Where(e => e.Item.TypeHash == Wisdom.Hash).Sum(e => e.Item.StackSize) - had;
            Assert.Equal(freeCells * 5, got);
            Assert.Equal(before - (uint)(freeCells * 125), session.Gold);
            Assert.All(session.MainInventory, e => Assert.InRange((int)e.Item.StackSize, 1, 40));
        }
    }
}
