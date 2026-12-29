using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The camp vendors (PORTING-POE2.md, wave 41): a BuyItems option opens the buy window on the NPC's stock
/// (<see cref="Poe2Shops"/>: one manager-1 inventory per tab, Sâ†’C 0xdf + 0xde, then 0xaf naming them), and a buy (Câ†’S
/// 0xa9 into a cell, 0xad with Ctrl) takes the price from the character's gold and puts the item in the main inventory.
/// PoE1's Program.Npcs.cs OpenNpcShop / BuyFromShop are the template.</summary>
public sealed partial class InstanceSessionPoe2
{
    // A line of the open window; Sold is set for a Buyback line (the item sold, given back as it was).
    private sealed record ShopLine(uint Tab, uint ItemId, byte X, byte Y, Poe2Shops.Offer Offer, Poe2Items.ItemType Type, Item Priced,
        SoldItem? Sold = null);

    /// <summary>An item sold to a vendor this session, and the gold paid for it (what buying it back costs).</summary>
    public sealed record SoldItem(Item Item, Poe2Items.ItemType Type, int Gold);

    /// <summary>How many sold items the Buyback tab keeps (the oldest go first).</summary>
    public const int BuybackLimit = 24;

    // Items sold this session, oldest first; any vendor's Buyback tab shows them, newest first.
    private readonly List<SoldItem> _sold = [];

    /// <summary>The items the Buyback tab offers, oldest first.</summary>
    public IReadOnlyList<SoldItem> Buyback { get { lock (_lock) return [.. _sold]; } }

    // Reward picks and vendor buys are the same message, 0xa9. Keep ids unique across windows in this session so a
    // delayed pick cannot buy a new shop or buyback line.
    private readonly Dictionary<uint, ShopLine> _shop = [];
    private uint _nextShopItemId = InstanceNpcsPoe2.FirstShopItemId;
    private bool _shopOpen;

    // C→S 0xae with the vendor window open: the item on the cursor is sold for gold (Poe2Shops.SellPrice): it leaves the
    // cursor (0xde) and the gold goes up (0x2db), both saved. Nothing with no window open or nothing held.
    private IReadOnlyList<byte[]> SellHeld() =>
        _cursor.Items.FirstOrDefault() is { } held ? Sell(_cursor, held) : [];

    // C→S 0xad on a main inventory item (Ctrl + click with the vendor window open, wave 52): sold as a held one is.
    // An id of the open shop's lines is still a buy (wave 41's reading of 0xad).
    private IReadOnlyList<byte[]> CtrlClickWithVendor(uint itemId) =>
        _shop.ContainsKey(itemId) ? BuyFromShop(itemId, null, 0, 0)
        : _mainInventory.Find(itemId) is { } entry ? Sell(_mainInventory, entry) : [];

    // What a vendor pays for an item, on every way to sell it. A gem goes by its level and quality; one the gem table has no
    // row for by its base's own cost, as any other item.
    private int SellPrice(Item item, Poe2Items.ItemType type)
    {
        var gem = _gemTable.FindHash(item.TypeHash);
        return Poe2Shops.SellPrice(item, type, _modTable, gem, gem?.ItemLevel(item.GemExperience) ?? 1, _gemTable);
    }

    private IReadOnlyList<byte[]> Sell(Poe2Inventory from, Poe2Inventory.Entry entry)
    {
        if (!_shopOpen || entry.Item.HasUnresolvedSocket || _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { } type) return [];
        int gold = SellPrice(entry.Item, type);
        // Without room for the whole price nothing is sold: a part would still take the item, and Buyback asks for all of it.
        if (gold <= 0 || gold > uint.MaxValue - _gold || from.Remove(entry.Id) is not { } removed) return [];
        // An idol is sold once: its used flag goes with the gold, or it could be taken and sold again.
        using var together = IsIdol(entry.Item) ? SaveTogether() : default;
        _gold += (uint)gold;
        TradeChanged();
        return [removed, GoldMessage(), .. IdolsSold([entry.Item]), .. RememberSold([new(entry.Item, type, gold)]), .. VendorLine(InstanceNpcsPoe2.VendorEvent.Sell)];
    }

    /// <summary>Saves a vendor trade (a buy, a sale, a buyback): the whole inventory after it with the experience and gold,
    /// to be written together. Without it the two go out apart, through onItems and onProgress.</summary>
    public Action<IReadOnlyList<SavedItem>, SavedProgress>? OnTrade { get; set; }

    // A trade only moves items between the vendor and the character: a stash move was saved when it was made.
    private void TradeChanged()
    {
        if (OnTrade is null || _saveTogether is not null) { ProgressChanged(); ItemsChanged(); return; }
        OnTrade(SaveItems(), new(_experience, _gold));
        if (measure is not null) MeasureLoadout();
    }

    // The vendor's line for a sale or a buyback (S→C 0x2e5; the client plays open, close and buy itself): the NPC's
    // NPCVendorDialogue row for the event, picked by the client (Renly 2 Sell 12205, Finn 21 Sell 13313, Una 26 Sell 13414;
    // no Act 1 vendor has a Buyback row, the client then says nothing). With the barks (Game_POE2_BARKS=0 turns both off).
    private IEnumerable<byte[]> VendorLine(InstanceNpcsPoe2.VendorEvent kind) =>
        Barks && _talkingTo != 0 ? [InstanceNpcsPoe2.VendorDialogue(_talkingTo, kind)] : [];

    // Sold items join the Buyback list (the oldest past BuybackLimit go); with the window open its Buyback tab is laid
    // out again (0xde manager 1).
    private IEnumerable<byte[]> RememberSold(IEnumerable<SoldItem> sold)
    {
        _sold.AddRange(sold.Select(s => s with { Item = s.Item with { Price = [] } }));
        if (_sold.Count > BuybackLimit) _sold.RemoveRange(0, _sold.Count - BuybackLimit);
        if (!_shopOpen) return [];
        // Recorded (28 Dec, 1.0.1, 52 windows): the window lists the Buyback grid only once something was sold, and comes again with every sale.
        bool listed = _shopIds.Contains(InstanceNpcsPoe2.BuybackTabId);
        if (listed && !Poe2Shops.Recorded) return BuybackChange() is { } change ? [change] : [];
        List<byte[]> sent = [];
        if (!listed) sent.Add(AddBuyback());
        if (BuybackChange() is { } laid) sent.Add(laid);
        sent.Add(ShopWindowMessage());
        return sent;
    }

    // The open window's inventories and named tabs, and how many tabs it numbers itself.
    private List<uint> _shopIds = [];
    private List<InstanceNpcsPoe2.ShopTab> _shopTabs = [];
    private int _shopUnnamed;

    private byte[] AddBuyback()
    {
        _shopRevisions[InstanceNpcsPoe2.BuybackTabId] = 0;
        _shopIds.Add(InstanceNpcsPoe2.BuybackTabId);
        return InstanceInventoriesPoe2.AddInventory(InstanceNpcsPoe2.BuybackTabId, InstanceNpcsPoe2.ShopTabSlot, InstanceNpcsPoe2.ShopManager);
    }

    private byte[] ShopWindowMessage() =>
        InstanceNpcsPoe2.ShopWindow(_talkingTo, _shopOpen ? _shopRow : (ushort)0, _shopIds, _shopTabs, unnamed: _shopUnnamed);

    // The Buyback tab's contents, newest first, each at the gold paid: its old lines leave the window and every sold
    // item comes back under a new shop item id (one 0xde with the inventory's next revision). Null without gold's type.
    private byte[]? BuybackChange()
    {
        if (!_itemTypes.TryGetValue(Poe2Items.GoldCoin, out var gold)) return null;
        uint tab = InstanceNpcsPoe2.BuybackTabId;
        var removed = _shop.Values.Where(l => l.Tab == tab).Select(l => l.ItemId).ToList();
        foreach (uint id in removed) _shop.Remove(id);
        var slot = InstanceNpcsPoe2.ShopTabSlot;
        var grid = new Poe2Inventory(tab, slot.Width, slot.Height, InstanceNpcsPoe2.ShopManager);
        var items = new List<InventoryItem>();
        for (int i = _sold.Count - 1; i >= 0; i--)
        {
            var s = _sold[i];
            if (grid.FreeCell(s.Type.Width, s.Type.Height) is not { } cell) continue;   // a smaller one may still fit
            var priced = s.Item with { Price = [(gold.Hash, (uint)s.Gold)] };
            grid.Restore(priced, s.Type.Width, s.Type.Height, cell.X, cell.Y);
            uint id = _nextShopItemId++;
            items.Add(new(id, cell.X, cell.Y, priced));
            _shop[id] = new(tab, id, cell.X, cell.Y, new(s.Type.Id, s.Item.StackSize, s.Gold), s.Type, priced, s);
        }
        uint revision = _shopRevisions[tab] = _shopRevisions.GetValueOrDefault(tab) + 1;
        return InstanceInventoriesPoe2.InventoryChange(tab, revision, removed, items, InstanceNpcsPoe2.ShopManager);
    }
    private readonly Dictionary<uint, uint> _shopRevisions = [];

    // The /gold chat command (wave 41's vendors have no other source than loot): adds to or sets the character's gold,
    // saved, and says the balance in chat.
    private IReadOnlyList<byte[]> GoldCommand(InstanceShopPoe2.PointsAction action, uint amount, string? error)
    {
        if (error is not null) return [InstanceShopPoe2.ChatLine(error + ". Type /gold <amount> or /gold set <amount>.")];
        if (action != InstanceShopPoe2.PointsAction.Show)
        {
            _gold = InstanceShopPoe2.Apply(action, _gold, amount);
            ProgressChanged();
        }
        VendorLog?.Invoke($"/gold {action} {amount}: {_gold} gold");
        return [GoldMessage(), InstanceShopPoe2.ChatLine($"Gold: {_gold:N0}.")];
    }

    /// <summary>A line per buy from a vendor: what was bought, or why it was refused.</summary>
    public Action<string>? VendorLog { get; set; }

    /// <summary>The shop item ids of the open buy window (empty when none is open).</summary>
    public IReadOnlyCollection<uint> ShopItems { get { lock (_lock) return [.. _shop.Keys]; } }

    // BuyItems: every tab as a manager-1 inventory with its priced items, then the Buyback grid with what the player sold
    // (InstanceNpcsPoe2.BuybackTabId), then 0xaf naming the stock tabs (+0x36 = their count, so the grid after them is the
    // client's "Buyback" tab). Without the item types (or gold's) the window opens empty, as before.
    // Each vendor's stock (wave 71): rolled at the character's level on the first opening, part of it rerolled at each
    // level up since (Poe2Shops.RefreshTo, applied when the vendor is next opened: the stock is only seen in the window,
    // which every opening sends whole); a rolled line bought leaves it. By the NPCShop row (wave 99: Act 2's weapon vendor
    // is not Renly; Act 1's rows are one per vendor, as before).
    /// <summary>The character's vendor stocks. The Gateway gives every session of a character the same one, so a stock
    /// outlives the area visit; left alone it is the session's own.</summary>
    public Poe2VendorStocks VendorStocks { get; set; } = new();
    private ushort _shopRow;

    private IReadOnlyList<Poe2Shops.Tab> StockOf(string npcType)
    {
        var vendor = Poe2Shops.ShopRow(npcType);
        int level = Math.Max(1, _level);
        var had = VendorStocks.Get(vendor);
        var stock = had is null ? new Poe2VendorStocks.Stock(npcType, level, Poe2Shops.Stock(npcType, _itemTypes, level, _random, _modTable))
            : had.Level < level ? new Poe2VendorStocks.Stock(npcType, level, Poe2Shops.RefreshTo(had.Tabs, had.Level, level, npcType, _itemTypes, _random, _modTable))
            : had;
        VendorStocks.Set(vendor, stock);
        return stock.Tabs;
    }

    /// <summary>Gets, right before an item save, what to undo outside the character should that save fail or never go out.</summary>
    public Action<Action>? OnNextItemsLost { get; init; }

    /// <summary>The unique items a gamble can give (null: none); <see cref="Uniques"/> unless set apart.</summary>
    private Poe2UniquePool? GambleUniques => Uniques;

    private IEnumerable<byte[]> OpenShop(int npc)
    {
        _shop.Clear();
        _shopOpen = _itemTypes.TryGetValue(Poe2Items.GoldCoin, out var gold);
        _shopRow = Poe2Shops.ShopRow(_objects[npc].TypePath);
        var tabs = _shopOpen ? StockOf(_objects[npc].TypePath) : [];
        _shopIds = [];
        _shopTabs = [];
        // Recorded: only a gambler's tabs have names (the client's own strings), a weapon or caster vendor's the client numbers.
        bool named = !(Poe2Shops.Recorded && _shopOpen && tabs.All(t => t.ClientString is null));
        _shopUnnamed = named ? 0 : tabs.Count;
        for (int t = 0; t < tabs.Count; t++)
        {
            uint tab = InstanceNpcsPoe2.FirstShopTabId + (uint)t;
            var grid = new Poe2Inventory(tab, InstanceNpcsPoe2.ShopTabSlot.Width, InstanceNpcsPoe2.ShopTabSlot.Height);
            var items = new List<InventoryItem>();
            foreach (var offer in tabs[t].Offers)
            {
                // A base the item table no longer has is not shown and stays in the stock, for a table that has it again.
                if (!_itemTypes.TryGetValue(offer.TypeId, out var type)) continue;
                // Recorded: the Scroll of Wisdom in the corner, the rest column by column.
                if ((Poe2Shops.Recorded ? offer is { Restock: true, TypeId: Poe2Shops.ScrollOfWisdom } && items.Count == 0 ? ((byte)(InstanceNpcsPoe2.ShopTabSlot.Width - 1), (byte)0)
                    : grid.FreeCellByColumn(type.Width, type.Height) : grid.FreeCell(type.Width, type.Height)) is not (byte X, byte Y) cell) break;   // the tab is full
                var priced = Poe2Shops.Priced(type, offer, gold!);
                grid.Restore(priced, type.Width, type.Height, cell.X, cell.Y);
                uint itemId = _nextShopItemId++;
                items.Add(new(itemId, cell.X, cell.Y, priced));
                _shop[itemId] = new(tab, itemId, cell.X, cell.Y, offer, type, priced);
            }
            _shopRevisions[tab] = 1;
            _shopIds.Add(tab);
            // Colour 0: the tab bar's default. A tab with a ClientStrings row (the gamble's) goes with an empty name, so the
            // window shows the row's text.
            if (named) _shopTabs.Add(tabs[t].ClientString is uint row ? new(0, "", ClientString: row) : new(0, tabs[t].Name));
            yield return InstanceInventoriesPoe2.AddInventory(tab, InstanceNpcsPoe2.ShopTabSlot, InstanceNpcsPoe2.ShopManager);
            yield return InstanceInventoriesPoe2.InventoryChange(tab, 1, [], items, InstanceNpcsPoe2.ShopManager);
        }
        if (_shopOpen && (!Poe2Shops.Recorded || _sold.Count > 0))
        {
            yield return AddBuyback();
            yield return BuybackChange()!;
        }
        // The NPCShop row (wave 71: G1_Weapons / G1_Magic / G1_Gamble; wave 99: the later acts' own), 0 without stock.
        yield return ShopWindowMessage();
    }

    // Câ†’S 0xa9 / 0xad: a shop line bought. A supplies line stays (sent again, as PoE1's gem vendors replenish); a rolled
    // line or gamble base leaves (wave 71); the item goes to the cell the client chose in the main inventory, else to the first free one. Not
    // enough gold or no room: only the gold is sent again (the client shows the price it cannot pay).
    private IReadOnlyList<byte[]> BuyFromShop(uint itemId, uint? inventory, byte x, byte y, uint count = 0)
    {
        string what = $"buy {(count > 0 ? $"{count} of " : "")}0x{itemId:x} into {(inventory is uint at ? $"0x{at:x}" : "any")} at {x},{y}";
        if (_talkingTo == 0 || !_shop.TryGetValue(itemId, out var line))
        {
            VendorLog?.Invoke($"{what}: refused, {(_talkingTo == 0 ? "no vendor open" : $"not a line of the window ({_shop.Count} lines)")}");
            return [];
        }
        if (inventory is uint into && !IsBag(into))
        {
            VendorLog?.Invoke($"{what}: refused, not the main inventory (0x{_mainInventory.InventoryId:x})");
            return [];
        }
        // A quantity: of a supply that stays up to a stack of the item; a line sold once goes whole. The client never asks for
        // part of a Buyback stack: with Shift it takes all of it (0x14051b61b, 0x14051caba), and with less gold than the
        // whole line costs it sends nothing (0x14051d9ec).
        int stack = Math.Max(1, line.Offer.Stack), pieces = count > 0 ? (int)Math.Min(count, int.MaxValue) : stack;
        bool once = !line.Offer.Restock || line.Sold is not null || line.Offer.Item is not null;
        if (pieces != stack && (once || pieces > line.Type.MaxStack))
        {
            VendorLog?.Invoke($"{what}: refused, the line is {stack} of {line.Type.Id}{(once ? ", once" : "")}");
            return [];
        }
        long price = Poe2Shops.PriceOf(line.Offer, pieces);
        if (price > _gold)
        {
            VendorLog?.Invoke($"{what}: refused, {price} gold asked, {_gold} held");
            return [GoldMessage()];
        }
        // A Buyback line gives back the very item sold (its mods, rarity, charges), not a new one of its type; a gamble
        // base turns into a random item of its class (wave 71).
        var type = line.Type;
        var item = line.Sold?.Item;
        bool gamble = false;
        if (item is null && line.Type.Id.EndsWith("Gamble", StringComparison.Ordinal))
        {
            item = Poe2Shops.Gamble(_itemTypes, line.Type, Math.Max(1, _level), _random, _modTable, GambleUniques);
            if (item is null || _itemTypesByHash.GetValueOrDefault(item.TypeHash) is not { } got) return [GoldMessage()];
            type = got;
            gamble = true;
        }
        item ??= Poe2Shops.Create(line.Type, line.Offer with { Stack = pieces });
        byte[]? change = inventory is not null ? PlaceBought(BagOf(inventory.Value), item, type, x, y) : null;
        change ??= _mainInventory.Add(item, type.Width, type.Height, type.MaxStack);
        if (change is null)
        {
            VendorLog?.Invoke($"{what}: refused, no room for {type.Id}");
            return [GoldMessage()];
        }
        // Omen of Gambling: "a 50% chance of costing no Gold and not consuming this Omen"; the other half pays and spends it.
        byte[]? omen = null;
        if (gamble && ActiveOmenEntries().Any(o => o.Type.Id.EndsWith("/" + OmenGambling, StringComparison.Ordinal)))
        {
            if (_random.Next(2) == 0) price = 0;
            else omen = SpendOmen(OmenGambling);
        }
        VendorLog?.Invoke($"{what}: {type.Id} for {price} gold");
        _gold -= (uint)price;
        byte[] shown;
        if (line.Sold is { } sold)
        {
            // Bought back: it leaves the list, and the Buyback tab is laid out again without it.
            _sold.Remove(sold);
            shown = BuybackChange()!;
        }
        else if (!line.Offer.Restock)
        {
            // A rolled item or a gamble base is sold once (wave 71): it leaves the tab and the vendor's stock.
            _shop.Remove(line.ItemId);
            // The stock outlives this session, the purchase only once it is saved.
            var putBack = VendorStocks.Take(_shopRow, line.Offer);
            OnNextItemsLost?.Invoke(putBack);
            uint revision = _shopRevisions[line.Tab] = _shopRevisions.GetValueOrDefault(line.Tab) + 1;
            shown = InstanceInventoriesPoe2.InventoryChange(line.Tab, revision, [line.ItemId], [], InstanceNpcsPoe2.ShopManager);
        }
        else
        {
            uint revision = _shopRevisions[line.Tab] = _shopRevisions.GetValueOrDefault(line.Tab) + 1;
            shown = InstanceInventoriesPoe2.InventoryChange(line.Tab, revision, [line.ItemId],
                [new InventoryItem(line.ItemId, line.X, line.Y, line.Priced)], InstanceNpcsPoe2.ShopManager);
        }
        TradeChanged();
        return line.Sold is not null ? [shown, change, GoldMessage(), .. VendorLine(InstanceNpcsPoe2.VendorEvent.Buyback)]
            : omen is null ? [shown, change, GoldMessage()] : [shown, change, GoldMessage(), omen];
    }

    // A bought item into the cell chosen: a free one, or onto a stack of its type with room for all of it. Null elsewhere
    // (nothing changes; it then goes to the first place free).
    private byte[]? PlaceBought(Poe2Inventory bag, Item item, Poe2Items.ItemType type, byte x, byte y)
    {
        var under = bag.Overlaps(x, y, type.Width, type.Height);
        bool fits = under.Count == 0 || under.Count == 1 && under[0].Item.TypeHash == item.TypeHash && under[0].Item.StackSize + item.StackSize <= type.MaxStack;
        return fits ? bag.Place(item, type.Width, type.Height, x, y, type.MaxStack)?.Change : null;
    }

    // C→S 0xab (1.0's wire 0xb8, a Ctrl + click), static and not seen live: a line of the open window at the first free
    // place, as it is (count 0) or a number of its items (with Shift). A message that is not exactly it buys nothing: it
    // is as long as an 0xa9, so one that was not understood must not be read as that.
    private IReadOnlyList<byte[]> BuyQuantity(ReadOnlySpan<byte> message)
    {
        if (InstanceNpcsPoe2.ReadBuyQuantity(message) is { } buy)
            return BuyFromShop(buy.ItemId, IsBag(buy.InventoryId) ? null : buy.InventoryId, 0, 0, buy.Count);
        VendorLog?.Invoke($"buy with Ctrl: not understood, nothing bought: {Convert.ToHexString(message)}");
        return [];
    }

    // The dialogue's end closes the buy window too (the Buyback list stays for the next one).
    private void CloseShop()
    {
        _shop.Clear();
        _shopOpen = false;
    }
}
