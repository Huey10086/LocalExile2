using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Replays inventory saves and the vendor's grid and quick-sale paths without client data.</summary>
[Collection(SharedState.Name)]
public class ItemSafetyPoe2Tests : SharedState
{
    readonly Poe2Uniques _previous = Poe2Uniques.Current;
    public override void Dispose()
    {
        Poe2Uniques.Current = _previous;
        base.Dispose();
    }

    const uint Main = 1, MainHand = 3, Tab = 0x800, GuildTab = 0x900;
    static readonly Poe2Items.ItemType Scroll = new("Metadata/Items/Currency/CurrencyIdentification", 2, "Scroll of Wisdom",
        1351093167, 1, 1, 1, 2083, ["Base", "Usable", "Stack"], 40);
    static readonly Poe2Items.ItemType Gold = new(Poe2Items.GoldCoin, 1943, "Gold", 0xaabbccdd, 1, 1, 1, 1,
        ["Base", "Stack"], MaxStack: 10000);
    static readonly Poe2Items.ItemType Flask = new(Poe2Items.LesserLifeFlask, 20, "Lesser Life Flask", 0x22222222, 1, 2, 1, 3,
        ["Base", "Quality", "Mods", "Flask", "Charges"], Flask: new(1, 50, 0, 30, 60, 10));
    static readonly Poe2Items.ItemType Bound = new("Test/Bound", 25, "Bound Item", 0x33333333, 1, 1, 1, 4, ["Base"], Unsellable: true);
    static readonly Poe2Items.ItemType Wand = new("Metadata/Items/Weapons/OneHandWeapons/Wands/FourWand1", 2154, "Withered Wand",
        303032520, 1, 3, 1, 35395, ["Base", "LocalStats", "Mods", "AttributeRequirements", "Wieldable", "Quality", "Sockets"],
        ItemClass: 8, ClassName: "Wand", Stance: 2, Wieldable: 2, StartingClasses: [1], Tags: ["default", "wand", "onehand"]);
    const uint QuillWord = 1150629299;
    static readonly Poe2Uniques Catalogue = new([new("The Wicked Quill", QuillWord, Wand.Id, 47799, "Wand", 1, null, "weapon", null, false,
        [new("UniqueSpellDamageOnWeapon6", 15644, [new("spell_damage_+%", 60, 100)])])]);

    static byte[] Pick(uint inventory, uint id) => Convert.FromHexString($"002A00{inventory:X8}{id:X8}000000");
    static byte[] Place(uint inventory) => Convert.FromHexString($"002C00{inventory:X8}0000000000000000000000");

    static InstanceSessionPoe2 Enter(IEnumerable<SavedItem>? items = null, IEnumerable<SavedItem>? stash = null,
        Action<IReadOnlyList<SavedItem>, IReadOnlyList<SavedItem>>? onMove = null,
        Action<IReadOnlyList<SavedItem>>? onItems = null, ServerObjectPoe2? npc = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30),
            walkSpeed: 10, itemTypes: new[] { Scroll, Gold, Flask, Bound, Wand }.ToDictionary(t => t.Id),
            items: items, stash: stash, onStashMove: onMove, onItems: onItems, serverObjects: npc is null ? [] : [npc],
            quests: Poe2Quests.Empty, area: Poe2Areas.ById("G1_town"), gold: 85);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    [Fact]
    public void An_equipped_flask_keeps_its_quality_when_refilled_on_entry()
    {
        var saved = new SavedItem(InstanceFlasksPoe2.FlaskInventoryId, 0, 0, Flask.Hash, 1, Craft: new SavedCraft(Quality: 10));
        var session = Enter(items: [saved]);
        var flask = Assert.Single(session.Flasks).Item;
        Assert.Equal(60, flask.Charges);
        Assert.Equal(saved, Assert.Single(session.SavedItems));
    }

    [Fact]
    public void An_oversized_currency_stack_survives_a_missing_layout_and_reloads_at_its_tab_limit()
    {
        var layouts = new Poe2StashLayouts([new(3, "CurrencyStash", 53, 4)], [],
            new Dictionary<byte, IReadOnlyList<Poe2StashLayouts.Slot>> { [3] = [new(14, Scroll.Id, Scroll.Id, 1, 1)] },
            tabStacks: new Dictionary<string, int> { [Scroll.Id] = 5000 });
        var saved = new SavedItem(Tab + 4, 14, 0, Scroll.Hash, 120);
        InstanceSessionPoe2 Restore(IReadOnlyList<SavedItem> stash, Poe2StashLayouts? layout) =>
            new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30),
                itemTypes: new Dictionary<string, Poe2Items.ItemType> { [Scroll.Id] = Scroll },
                stashTabs: [new(3, "Currency")], stashLayouts: layout, stash: stash);

        var missing = Restore([saved], null);
        Assert.Empty(missing.StashTab(4));
        Assert.Equal(saved, Assert.Single(missing.SavedStash));
        var again = Restore(missing.SavedStash, layouts);
        Assert.Equal(120, (int)Assert.Single(again.StashTab(4)).Item.StackSize);
        Assert.Equal(saved, Assert.Single(again.SavedStash));
    }

    [Fact]
    public void A_stash_withdrawal_keeps_unknown_entries_off_the_grid_and_in_the_save()
    {
        var unknown = new SavedItem(Tab, 2, 1, 0xdead, 7, Rarity: 2, Mods: [new SavedMod(1, [15])]);
        IReadOnlyList<SavedItem>? written = null;
        var session = Enter(stash: [new(Tab, 0, 0, Scroll.Hash, 1), unknown], onMove: (_, s) => written = s);
        var scroll = Assert.Single(session.StashTab(0));
        session.Handle(Pick(Tab, scroll.Id), 0);
        Assert.Empty(session.StashTab(0));
        Assert.Equal(unknown, Assert.Single(written!));
    }

    [Fact]
    public void An_overflow_stack_returns_when_a_stash_cell_becomes_free()
    {
        var full = Enumerable.Range(0, 4 * 144).Select(i =>
            new SavedItem(Tab + (uint)(i / 144), (byte)(i % 12), (byte)(i / 12 % 12), Scroll.Hash, 40));
        var extra = new SavedItem(Tab, 0, 0, Scroll.Hash, 7);
        IReadOnlyList<SavedItem>? written = null;
        var session = Enter(stash: full.Append(extra), onMove: (_, s) => written = s);
        session.Handle(Pick(Tab, session.StashTab(0)[0].Id), 0);
        Assert.Contains(extra, written!);
        var again = Enter(stash: written);
        Assert.Contains(again.StashTab(0), e => e.Item.StackSize == 7);
        Assert.Equal(4 * 144, again.SavedStash.Count);
    }

    [Fact]
    public void A_stash_pickup_survives_reconnect_with_a_full_bag_and_can_be_put_back()
    {
        var full = Enumerable.Range(0, 60).Select(i => new SavedItem(Main, (byte)(i % 12), (byte)(i / 12), Scroll.Hash, 40));
        var stack = new SavedItem(Tab, 0, 0, Scroll.Hash, 4);
        var moves = new List<(IReadOnlyList<SavedItem> Items, IReadOnlyList<SavedItem> Stash)>();
        var first = Enter(items: full, stash: [stack], onMove: (i, s) => moves.Add((i, s)));
        first.Handle(Pick(Tab, Assert.Single(first.StashTab(0)).Id), 0);
        var saved = Assert.Single(moves);
        Assert.Empty(saved.Stash);
        var again = Enter(saved.Items, saved.Stash, (i, s) => moves.Add((i, s)));
        Assert.Equal(2404, again.SavedItems.Sum(s => s.Stack));
        Assert.Equal(4, (int)again.Held!.Item.StackSize);
        again.Handle(Place(Tab), 1);
        Assert.Null(again.Held);
        Assert.Equal(stack, Assert.Single(moves[^1].Stash));
        Assert.Equal(2400, moves[^1].Items.Sum(s => s.Stack));
    }

    [Fact]
    public void A_character_save_preserves_unknown_and_unplaced_items_after_a_move()
    {
        var full = Enumerable.Range(0, 60).Select(i => new SavedItem(Main, (byte)(i % 12), (byte)(i / 12), Scroll.Hash, 40));
        var extra = new SavedItem(Main, 0, 0, Scroll.Hash, 7);
        var unknown = new SavedItem(Main, 1, 0, 0xdead, 1);
        IReadOnlyList<SavedItem>? written = null;
        var session = Enter(items: full.Append(extra).Append(unknown), onItems: i => written = i);
        session.Handle(Pick(Main, session.MainInventory[0].Id), 0);
        Assert.Contains(unknown, written!);
        Assert.Contains(extra, written!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_stack_too_big_for_the_bag_comes_back_in_stacks_of_its_own_size(bool held)
    {
        // 300 scrolls (own stack 40), saved before the wand at their cell and the first free one.
        var saved = new SavedItem(held ? InstanceItemsPoe2.CursorInventoryId : Main, 0, 0, Scroll.Hash, 300);
        var session = Enter(items: [saved, new(Main, 0, 0, Wand.Hash, 1), new(Main, 1, 0, Scroll.Hash, 30)]);

        Assert.Contains(session.MainInventory, e => e.Item.TypeHash == Wand.Hash && (e.X, e.Y) == (0, 0));
        Assert.Equal(330, session.MainInventory.Where(e => e.Item.TypeHash == Scroll.Hash).Sum(e => (int)e.Item.StackSize));
        Assert.All(session.MainInventory, e => Assert.InRange((int)e.Item.StackSize, 1, 40));
        Assert.Equal(330, session.SavedItems.Where(s => s.TypeHash == Scroll.Hash).Sum(s => s.Stack));

        // With room for two stacks only, the rest stays in the save and none is lost.
        var full = Enumerable.Range(0, 58).Select(i => new SavedItem(Main, (byte)(i % 12), (byte)(i / 12), Bound.Hash, 1));
        var tight = Enter(items: full.Prepend(saved));
        Assert.Equal(80, tight.MainInventory.Where(e => e.Item.TypeHash == Scroll.Hash).Sum(e => (int)e.Item.StackSize));
        Assert.Contains(saved with { Stack = 220 }, tight.SavedItems);
        Assert.Equal(300, tight.SavedItems.Where(s => s.TypeHash == Scroll.Hash).Sum(s => s.Stack));
    }

    static byte[] Split(uint id, int count) => Convert.FromHexString($"009900{Main:X8}{id:X8}{count:X8}000000");
    static byte[] PlaceAt(int x, int y) => Convert.FromHexString($"002C00{Main:X8}{x:X8}{y:X8}000000");
    static byte[] Offer(uint id) => Convert.FromHexString($"00D300{Main:X8}{id:X8}0000FFFF3412");
    static byte[] TakeBack(uint id) => Convert.FromHexString($"00D400{id:X8}000000000000");
    static readonly byte[] Cancel = Convert.FromHexString("00D2000000000000"), Goodbye = Convert.FromHexString("00A400");

    static uint At(InstanceSessionPoe2 session, int x, int y) => session.MainInventory.Single(e => e.X == x && e.Y == y).Id;

    // Before Una with "Buy or Sell items" open.
    static InstanceSessionPoe2 Selling(IEnumerable<SavedItem> items, Action<IReadOnlyList<SavedItem>>? onItems = null)
    {
        var una = new ServerObjectPoe2("Metadata/NPC/Four_Act1/Una", 210, 200,
            ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"],
            SharedStates: [1])
        {
            StateDefaults = [("visible", 1)],
            Talks = new Dictionary<int, NpcTalk> { [21] = new(21, "BuyItems"), [22] = new(22, "SellItems") },
        };
        var session = Enter(items: items, onItems: onItems, npc: una);
        session.SaleWithShop = true;
        session.Handle(Convert.FromHexString("01A5002000C2660400FF0800001001000000D2000000C8"), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(1);
        session.Handle(Convert.FromHexString("00A10015"), 2);
        return session;
    }

    // Every item the character has, by type and amount. SavedItems is the bag, the cursor, the offer and what is kept aside.
    static void HasAll(IReadOnlyList<SavedItem> saved)
    {
        Assert.Equal(new SavedCraft(Quality: 10), Assert.Single(saved, s => s.TypeHash == Flask.Hash).Craft);
        Assert.Equal(9, Assert.Single(saved, s => s.TypeHash == Scroll.Hash).Stack);
        Assert.Equal(5700, saved.Where(s => s.TypeHash == Gold.Hash).Sum(s => s.Stack));
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("goodbye")]
    [InlineData("disconnect")]
    public void Unsold_items_without_room_stay_in_the_save_once_and_come_back_when_there_is_space(string end)
    {
        // A flask on two cells, nine scrolls, and gold on the other 57 cells.
        SavedItem[] bag = [new(Main, 0, 0, Flask.Hash, 1, Craft: new SavedCraft(Quality: 10)), new(Main, 1, 0, Scroll.Hash, 9),
            .. Enumerable.Range(0, 60).Where(i => i is not (0 or 1 or 12)).Select(i => new SavedItem(Main, (byte)(i % 12), (byte)(i / 12), Gold.Hash, 100))];
        IReadOnlyList<SavedItem> written = [];
        var session = Selling(bag, i => written = i);
        session.Handle(Offer(At(session, 0, 0)), 3);
        session.Handle(Offer(At(session, 1, 0)), 3);
        Assert.Equal(2, session.SaleOffer.Count);
        Assert.True(session.SaleGold > 0);

        // Coins from three stacks into the free cells, and some on the cursor.
        foreach (var (x, y) in new[] { (0, 0), (1, 0), (0, 1) })
        {
            session.Handle(Split(At(session, x + 4, y), 30), 4);
            session.Handle(PlaceAt(x, y), 4);
        }
        session.Handle(Split(At(session, 11, 4), 30), 4);
        Assert.Equal(60, session.MainInventory.Count);
        Assert.Equal(30, (int)session.Held!.Item.StackSize);
        HasAll(written);

        if (end != "disconnect")
        {
            session.Handle(end == "cancel" ? Cancel : Goodbye, 5);
            Assert.Empty(session.SaleOffer);
            Assert.Equal(60, session.MainInventory.Count);
            Assert.Equal(Gold.Hash, session.Held.Item.TypeHash);
            HasAll(written);
            // Another move is saved with them.
            session.Handle(PlaceAt(11, 4), 6);
            Assert.Null(session.Held);
            HasAll(written);
        }
        Assert.Equal(85u, session.Gold);

        // Still no room: they wait. Another sale neither offers nor doubles them.
        var full = Selling(written, i => written = i);
        Assert.DoesNotContain(full.MainInventory, e => e.Item.TypeHash != Gold.Hash);
        HasAll(full.SavedItems);
        full.Handle(Cancel, 3);
        HasAll(full.SavedItems);

        // The coins go back together, which frees the three cells.
        if (full.Held is not null) full.Handle(PlaceAt(11, 4), 4);
        foreach (var (x, y) in new[] { (0, 0), (1, 0), (0, 1) })
        {
            full.Handle(Pick(Main, At(full, x, y)), 5);
            full.Handle(PlaceAt(x + 4, y), 5);
        }
        Assert.Null(full.Held);
        Assert.Equal(57, full.MainInventory.Count);
        HasAll(written);

        var again = Enter(items: written);
        Assert.Equal(59, again.MainInventory.Count);
        Assert.Equal(10, Assert.Single(again.MainInventory, e => e.Item.TypeHash == Flask.Hash).Item.Quality);
        Assert.Equal(9, (int)Assert.Single(again.MainInventory, e => e.Item.TypeHash == Scroll.Hash).Item.StackSize);
        HasAll(again.SavedItems);
        Assert.Equal(85u, again.Gold);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("goodbye")]
    [InlineData("take back")]
    public void Unsold_scrolls_go_back_onto_a_stack_with_room_when_no_cell_is_free(string end)
    {
        SavedItem[] bag = [new(Main, 0, 0, Scroll.Hash, 9), new(Main, 1, 0, Scroll.Hash, 30),
            .. Enumerable.Range(2, 58).Select(i => new SavedItem(Main, (byte)(i % 12), (byte)(i / 12), Gold.Hash, 100))];
        IReadOnlyList<SavedItem> written = [];
        var session = Selling(bag, i => written = i);
        session.Handle(Offer(At(session, 0, 0)), 3);
        session.Handle(Split(At(session, 4, 0), 30), 4);
        session.Handle(PlaceAt(0, 0), 4);
        session.Handle(Split(At(session, 5, 0), 30), 4);
        Assert.Equal(60, session.MainInventory.Count);

        session.Handle(end switch { "cancel" => Cancel, "goodbye" => Goodbye, _ => TakeBack(Assert.Single(session.SaleOffer).Id) }, 5);

        Assert.Empty(session.SaleOffer);
        Assert.Equal(39, (int)Assert.Single(session.MainInventory, e => e.Item.TypeHash == Scroll.Hash).Item.StackSize);
        Assert.Equal(39, Assert.Single(written, s => s.TypeHash == Scroll.Hash).Stack);
        Assert.Equal(5800, written.Where(s => s.TypeHash == Gold.Hash).Sum(s => s.Stack));
        Assert.Equal(85u, session.Gold);
    }

    static InstanceSessionPoe2 AtUna(Poe2Items.ItemType type, int option)
    {
        var una = new ServerObjectPoe2("Metadata/NPC/Four_Act1/Una", 210, 200,
            ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"],
            SharedStates: [1])
        {
            StateDefaults = [("visible", 1)],
            Talks = new Dictionary<int, NpcTalk> { [21] = new(21, "BuyItems"), [22] = new(22, "SellItems") },
        };
        var session = Enter(items: [new(Main, 0, 0, type.Hash, 1)], npc: una);
        session.Handle(Convert.FromHexString("01A5002000C2660400FF0800001001000000D2000000C8"), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(1);
        session.Handle(Convert.FromHexString($"00A100{option:X2}"), 2);
        return session;
    }

    [Fact]
    public void A_normal_flask_dragged_to_disenchant_is_still_held_after_accept()
    {
        var session = AtUna(Flask, 22);
        Assert.True(session.Disenchanting);
        session.Handle(Pick(Main, Assert.Single(session.MainInventory).Id), 3);
        session.Handle(Place(InstanceNpcsPoe2.SaleMineId), 4);
        session.Handle(Convert.FromHexString("00D70000000001"), 5);
        Assert.Equal(Flask.Hash, Assert.Single(session.SavedItems).TypeHash);
        Assert.Equal(Flask.Hash, session.Held!.Item.TypeHash);
        Assert.Empty(session.SaleOffer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Zero_value_items_cannot_be_sold_even_by_quick_sale(bool held)
    {
        var session = AtUna(Bound, 21);
        Assert.NotEmpty(session.ShopItems);
        var id = Assert.Single(session.MainInventory).Id;
        if (held) session.Handle(Pick(Main, id), 3);
        session.Handle(Convert.FromHexString(held ? "00AE00" : $"00AD00{id:X8}00"), 4);
        Assert.Equal(Bound.Hash, Assert.Single(session.SavedItems).TypeHash);
        Assert.Empty(session.Buyback);
        Assert.Equal(85u, session.Gold);
    }

    // The saved Wicked Quill: a base the server always knows, and a name only the unique catalogue does.
    static SavedItem Quill(uint inventory, byte x = 0, byte y = 0) => new(inventory, x, y, Wand.Hash, 1, ItemLevel: 30,
        Rarity: (byte)ItemRarity.Unique, RequiredLevel: 1, Mods: [new SavedMod(15644, [83])], Name: [QuillWord],
        Craft: new SavedCraft(Quality: 12, Corrupted: true, Sockets: [0]));

    static string Json(SavedItem item) => JsonSerializer.Serialize(item);

    static List<Poe2Inventory.Entry> Shown(InstanceSessionPoe2 session, uint inventory) =>
        [.. inventory switch { MainHand => session.Worn.Values.SelectMany(w => w), Tab => session.StashTab(0), GuildTab => session.GuildStashTab(0), _ => session.MainInventory }];

    static List<SavedItem> AllSaved(InstanceSessionPoe2 session) => [.. session.SavedItems, .. session.SavedStash, .. session.SavedGuildStash];

    static InstanceSessionPoe2 EnterWith(IEnumerable<SavedItem> saved)
    {
        var all = saved.ToList();
        var session = Enter(items: all.Where(i => i.InventoryId < Tab), stash: all.Where(i => i.InventoryId is >= Tab and < GuildTab));
        session.SetUpGuild(true, "Probe", new SavedGuild("Probe", "P"), all.Where(i => i.InventoryId >= GuildTab), null, null);
        return session;
    }

    [Theory]
    [InlineData(Main)]
    [InlineData(MainHand)]
    [InlineData(Tab)]
    [InlineData(GuildTab)]
    public void A_unique_missing_from_the_catalogue_stays_in_the_save_and_comes_back_once(uint inventory)
    {
        // In the bag, away from the first free cell, which the held scroll takes on the next entry.
        var quill = Quill(inventory, x: inventory == Main ? (byte)9 : (byte)0);
        var plain = new SavedItem(Main, 6, 0, Wand.Hash, 1, RequiredLevel: 1);
        Poe2Uniques.Current = Poe2Uniques.Empty;
        var without = EnterWith([quill, plain, new(Main, 3, 0, Scroll.Hash, 4)]);

        // The ordinary wand is there. The unique is not shown as one.
        var wand = Assert.Single(without.MainInventory, e => e.Item.TypeHash == Wand.Hash);
        Assert.Equal((6, ItemRarity.Normal), (wand.X, wand.Item.Rarity));
        if (inventory != Main) Assert.Empty(Shown(without, inventory));

        without.Handle(Pick(Main, without.MainInventory.Single(e => e.Item.TypeHash == Scroll.Hash).Id), 1);
        Assert.NotNull(without.Held);
        var saved = AllSaved(without);
        Assert.Equal(3, saved.Count);
        Assert.Equal(Json(quill), Json(Assert.Single(saved, i => i.Rarity == (byte)ItemRarity.Unique)));

        Poe2Uniques.Current = Catalogue;
        var again = EnterWith(saved);
        var item = Assert.Single(Shown(again, inventory), e => e.Item.Rarity == ItemRarity.Unique).Item;
        Assert.Equal([QuillWord], item.NameWords);
        Assert.Equal([83], Assert.Single(item.Mods).Values);
        Assert.Equal((12, true, 30), (item.Quality, item.Corrupted, item.ItemLevel));
        Assert.Equal(3, AllSaved(again).Count);
        Assert.Equal(Json(quill), Json(Assert.Single(AllSaved(again), i => i.Rarity == (byte)ItemRarity.Unique)));
        Assert.Equal(ItemRarity.Normal, Assert.Single(again.MainInventory, e => e.X == 6).Item.Rarity);
    }

    [Fact]
    public void A_unique_whose_cell_was_used_meanwhile_comes_back_in_a_free_one()
    {
        Poe2Uniques.Current = Poe2Uniques.Empty;
        var without = EnterWith([Quill(Main), new(Main, 3, 0, Scroll.Hash, 4)]);
        without.Handle(Pick(Main, Assert.Single(without.MainInventory).Id), 1);
        without.Handle(Place(Main), 2);
        Assert.Equal((0, 0), (Assert.Single(without.MainInventory).X, without.MainInventory[0].Y));

        Poe2Uniques.Current = Catalogue;
        var again = EnterWith(AllSaved(without));
        Assert.Equal(2, again.MainInventory.Count);
        var back = Assert.Single(again.MainInventory, e => e.Item.Rarity == ItemRarity.Unique);
        Assert.Equal(Json(Quill(Main, back.X, back.Y)), Json(Assert.Single(again.SavedItems, i => i.Rarity == (byte)ItemRarity.Unique)));
        Assert.Contains(again.MainInventory, e => (e.X, e.Y, e.Item.StackSize) == (0, 0, 4));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_unique_flask_whose_bar_cell_was_filled_meanwhile_comes_back_in_the_bag(bool fullBag)
    {
        const uint word = 77;
        uint bar = InstanceFlasksPoe2.FlaskInventoryId;
        var unique = new SavedItem(bar, 0, 0, Flask.Hash, 1, Rarity: (byte)ItemRarity.Unique, Mods: [new(500, [5])], Name: [word]);
        Poe2Uniques.Current = Poe2Uniques.Empty;
        var without = Enter(items: [new(Main, 0, 0, Flask.Hash, 1), unique]);
        without.Handle(Pick(Main, Assert.Single(without.MainInventory).Id), 1);
        Assert.NotEmpty(without.Handle(Place(bar), 1));
        Assert.Single(without.Flasks);

        Poe2Uniques.Current = new([new("Test Flask", word, Flask.Id, 1, "LifeFlask", 1, null, "flask", null, false, [new("TestMod", 500, [new("test", 1, 9)])])]);
        var saved = without.SavedItems.ToList();
        if (fullBag) saved.InsertRange(0, Enumerable.Range(0, 60).Select(i => new SavedItem(Main, (byte)(i % 12), (byte)(i / 12), Scroll.Hash, 40)));
        for (int entry = 0; entry < 2; entry++)
        {
            var again = Enter(items: saved);
            Assert.Equal(ItemRarity.Normal, Assert.Single(again.Flasks).Item.Rarity);
            if (fullBag) Assert.DoesNotContain(again.MainInventory, e => e.Item.Rarity == ItemRarity.Unique);
            else
            {
                var back = Assert.Single(again.MainInventory).Item;
                Assert.Equal((ItemRarity.Unique, 0, 5), (back.Rarity, (int)back.Charges, Assert.Single(Assert.Single(back.Mods).Values)));
            }
            Assert.Equal(saved.Count, again.SavedItems.Count);
            var kept = Assert.Single(again.SavedItems, i => i.Rarity == (byte)ItemRarity.Unique);
            Assert.Equal(fullBag ? bar : Main, kept.InventoryId);
            if (fullBag) Assert.Equal(Json(unique), Json(kept));
            saved = [.. again.SavedItems];
        }
    }

    // Its lists are made anew by every save: they are no change of the stash.
    [Theory]
    [InlineData(Tab)]
    [InlineData(GuildTab)]
    public void A_move_in_the_bag_saves_no_stash_that_holds_an_item_with_mods_a_name_and_sockets(uint inventory)
    {
        Poe2Uniques.Current = Catalogue;
        var quill = Quill(inventory) with { Implicits = [new(999, [5])], Craft = new(Quality: 12, Enchants: [new(998, [7], 1)], Sockets: [0]) };
        int bag = 0, stash = 0;
        var session = Enter(items: [new(Main, 3, 0, Scroll.Hash, 4)], stash: inventory == Tab ? [quill] : [], onMove: (_, _) => stash++, onItems: _ => bag++);
        session.SetUpGuild(true, "Probe", new SavedGuild("Probe", "P"), inventory == GuildTab ? [quill] : [], null, (_, _, _) => stash++);
        Assert.Equal(Json(quill), Json(Assert.Single(inventory == Tab ? session.SavedStash : session.SavedGuildStash)));

        session.Handle(Pick(Main, Assert.Single(session.MainInventory).Id), 1);
        session.Handle(Place(Main), 1);
        Assert.Equal((2, 0), (bag, stash));
        if (inventory != Tab) return;   // the guild stash is not open here
        session.Handle(Pick(Tab, Assert.Single(session.StashTab(0)).Id), 1);
        Assert.Equal((2, 1), (bag, stash));
    }

    [Fact]
    public void Saved_items_are_compared_by_all_that_is_in_them()
    {
        SavedItem Full() => Quill(Tab) with
        {
            Implicits = [new(1, [2])], Tamed = new(5, 1, [new(3, [4])]),
            Craft = new(Quality: 12, Enchants: [new(6, [7], 1)], Sockets: [0, 9], Jewels: new Dictionary<int, SavedItem> { [1] = Quill(0) },
                InherentSupports: new Dictionary<int, SavedItem> { [0] = new(0, 0, 0, 8, 1) }),
        };
        var comparer = InstanceSessionPoe2.SavedItemComparer.Instance;
        Assert.True(comparer.Equals(Full(), Full()));
        var (item, craft) = (Full(), Full().Craft!);
        SavedItem[] changed =
        [
            item with { Stack = 2 }, item with { Note = "~b/o 1 exalted" }, item with { Mods = [new(15644, [84])] }, item with { Mods = [new(15644, [83], 1)] },
            item with { Mods = null }, item with { Implicits = [new(1, [3])] }, item with { Name = [QuillWord + 1] }, item with { Craft = null },
            item with { Tamed = null }, item with { Tamed = new(6, 1, [new(3, [4])]) }, item with { Tamed = new(5, 1, [new(3, [5])]) },
            item with { Craft = craft with { Quality = 13 } }, item with { Craft = craft with { Enchants = [new(6, [8], 1)] } },
            item with { Craft = craft with { Sockets = [0, 0] } }, item with { Craft = craft with { Jewels = null } },
            item with { Craft = craft with { Jewels = new Dictionary<int, SavedItem> { [0] = Quill(0) } } },
            item with { Craft = craft with { Jewels = new Dictionary<int, SavedItem> { [1] = Quill(0) with { Mods = [new(15644, [84])] } } } },
            item with { Craft = craft with { InherentSupports = new Dictionary<int, SavedItem> { [0] = new(0, 0, 0, 8, 1, GemExperience: 1) } } },
        ];
        Assert.All(changed, other => Assert.False(comparer.Equals(Full(), other)));
    }

    // A new character's weapon and flask, stashed: the next entry is every change of area.
    [Fact]
    public void The_starting_items_are_given_once_whatever_the_player_does_with_them()
    {
        InstanceSessionPoe2 In(IEnumerable<SavedItem>? items, IEnumerable<SavedItem>? stash) => new(
            new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30), itemTypes: new[] { Flask, Wand }.ToDictionary(t => t.Id),
            weapon: Wand, items: items, stash: stash, startingFlasks: true);

        var first = In(null, []);
        Assert.Equal(new[] { Wand.Hash, Flask.Hash }.Order(), first.SavedItems.Select(i => i.TypeHash).Order());

        var stashed = first.SavedItems.Select((item, x) => item with { InventoryId = Tab, X = (byte)(x * 2), Y = 0 }).ToList();
        var next = In([], stashed);
        Assert.Empty(next.SavedItems);
        Assert.Equal(2, next.SavedStash.Count);
        Assert.Empty(In([new(Main, 0, 0, Flask.Hash, 1)], [stashed[0]]).Flasks);
    }

    // The mods 1.0 has no more (278 of the 0.5.5 table's) next to known ones, two of them fractured.
    static readonly Poe2ModTable Mods = new([new("Known1", 101, "", Poe2ModTable.Prefix, 1, 0, ["A"], [new("spell_damage_+%", 1, 50)], []),
        new("Known2", 102, "", Poe2ModTable.Suffix, 1, 0, ["B"], [new("base_cast_speed_+%", 1, 50)], [])]);
    static readonly SavedItem OldRare = new(Main, 0, 0, Wand.Hash, 1, ItemLevel: 30, Rarity: (byte)ItemRarity.Rare, RequiredLevel: 20,
        Mods: [new(901, [1, 2]), new(101, [30]), new(902, [3]), new(102, [10]), new(903, [])], Implicits: [new(904, [5])], Name: [11, 12],
        Craft: new SavedCraft(Quality: 5, Fractured: 2, Enchants: [new(905, [6])]));

    static InstanceSessionPoe2 WithMods(params SavedItem[] items) => new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30),
        itemTypes: new[] { Scroll, Flask, Wand }.ToDictionary(t => t.Id), items: items, mods: Mods);

    [Fact]
    public void Mods_the_table_does_not_know_are_not_shown_but_stay_in_the_save()
    {
        var session = WithMods(OldRare);
        var item = Assert.Single(session.MainInventory).Item;
        Assert.Equal((ItemRarity.Rare, 1), (item.Rarity, item.FracturedCount));   // the known one of the two fractured mods
        Assert.Equal([101, 102], item.Mods.Select(m => (int)m.Hash));

        var saved = Assert.Single(session.SavedItems);
        Assert.Equal([901, 101, 902, 102, 903], saved.Mods!.Select(m => (int)m.Hash).OrderBy(h => OldRare.Mods!.ToList().FindIndex(m => m.Hash == h)));
        Assert.Equal([101, 901], saved.Mods!.Take(2).Select(m => (int)m.Hash).Order());   // still the fractured ones
        Assert.Equal((2, 905, 904), (saved.Craft!.Fractured, saved.Craft.Enchants!.Single().Hash, saved.Implicits!.Single().Hash));
        Assert.Equal(Json(saved), Json(Assert.Single(WithMods(saved).SavedItems)));   // and stay the same from then on
        Assert.Equal(Json(OldRare with { Mods = null }), Json(saved with { Mods = null }));
    }

    [Fact]
    public void A_rare_without_a_known_mod_is_shown_as_a_normal_item_but_saved_as_the_rare_it_was()
    {
        var old = OldRare with { Mods = [new(902, [3]), new(901, [1, 2])], Unidentified = true, Craft = null };
        var session = WithMods(old);
        Assert.Equal(ItemRarity.Normal, Assert.Single(session.MainInventory).Item.Rarity);
        Assert.Equal(Json(old), Json(Assert.Single(session.SavedItems)));
    }

    [Fact]
    public void A_uniques_own_implicits_and_its_bases_are_saved_once()
    {
        Poe2Uniques.Current = Catalogue;
        var old = Quill(Main) with { Mods = [new(15644, [83]), new(901, [1])] };
        var session = WithMods(old);
        Assert.Equal([15644], Assert.Single(session.MainInventory).Item.Mods.Select(m => (int)m.Hash));
        Assert.Equal(Json(old), Json(Assert.Single(session.SavedItems)));
    }

    [Fact]
    public void An_overflow_item_of_several_cells_waits_for_its_whole_place()
    {
        var full = Enumerable.Range(0, 4 * 144).Select(i => new SavedItem(Tab + (uint)(i / 144), (byte)(i % 12), (byte)(i / 12 % 12), Scroll.Hash, 40)).ToList();
        var wand = new SavedItem(Tab, 0, 0, Wand.Hash, 1);
        List<SavedItem> Without(IEnumerable<SavedItem> items, params (int X, int Y)[] cells) =>
            [.. items.Where(i => !(i.InventoryId == Tab && i.TypeHash == Scroll.Hash && cells.Contains((i.X, i.Y))))];
        int Wands(InstanceSessionPoe2 s) => s.StashTab(0).Count(e => e.Item.TypeHash == Wand.Hash);
        var session = Enter(stash: full.Append(wand));
        Assert.Equal((0, 1), (Wands(session), session.SavedStash.Count(i => i.TypeHash == Wand.Hash)));
        session = Enter(stash: Without(session.SavedStash, (1, 1), (3, 2), (5, 5)));
        Assert.Equal((0, 1), (Wands(session), session.SavedStash.Count(i => i.TypeHash == Wand.Hash)));
        session = Enter(stash: Without(session.SavedStash, (7, 3), (7, 4), (7, 5)));
        for (int visit = 0; visit < 2; visit++)
        {
            var placed = session.StashTab(0).Single(e => e.Item.TypeHash == Wand.Hash);
            Assert.Equal((7, 3), (placed.X, placed.Y));
            Assert.Equal(4 * 144 - 6, session.SavedStash.Count(i => i.TypeHash == Scroll.Hash && i.Stack == 40));
            Assert.Equal(4 * 144 - 5, session.SavedStash.Count);
            session = Enter(stash: session.SavedStash);
        }
    }
}
