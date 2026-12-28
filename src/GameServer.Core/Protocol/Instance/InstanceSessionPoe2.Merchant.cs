using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Merchant's tabs' listings and their sale (PORTING-POE2.md "Wave 109"): the client's price dialog prices an item
/// (C→S 0x1bb, 0x1bc: <see cref="InstanceAsyncTradePoe2"/>), the server keeps the price as the item's note (saved with the
/// stash) and sends the item again with it. No other player can buy here, so a local buyer stands in for them: with
/// <see cref="MerchantSales"/> (Game_POE2_MERCHANT_SALES, on unless =0) it buys every listed item at its asking price when
/// the character next enters an area, and <c>/merchant sell</c> sells at once. That buyer is the server's own (the client
/// only shows a sale's result); a sale is told with the client's own message and texts (S→C 0x2e1: the notification
/// "Your {} has sold for {}." and the Sales History).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The local buyer buys the listed items (Game_POE2_MERCHANT_SALES=0 turns it off; listing still works).</summary>
    public bool MerchantSales { get; init; } = true;

    /// <summary>The Earnings and Sales History: the account's own, as its record had them on entering, or, when none is given, the
    /// character's history kept by the Gateway across its area visits (no Earnings then: they would be gone with the Gateway).</summary>
    public Poe2MerchantLedger MerchantLedger { get => _ownLedger ?? VendorStocks.MerchantLedger; init => _ownLedger = value; }

    private readonly Poe2MerchantLedger? _ownLedger;

    /// <summary>Told the ledger after a sale or a withdrawal, just before the items are saved: both belong into one write
    /// (as <see cref="OnGemsWithItems"/>), or a restart between them would lose the price or pay it twice.</summary>
    public Action<SavedMerchant>? OnMerchantWithItems { get; init; }

    /// <summary>The value a sale's record carries in its first u64 (read raw by the client, meaning not decoded): the
    /// Unix time in seconds by default.</summary>
    public Func<ulong> MerchantClock { get; init; } = () => (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Whether a sale's currency goes to the Merchant's Earnings tab (S→C 0x2e2, taken out with C→S 0x2e4; wave
    /// 110) instead of straight into the main inventory. <c>Game_POE2_EARNINGS=0</c> pays into the main inventory as
    /// wave 109 did, and so does a session without the account's own <see cref="MerchantLedger"/>.</summary>
    public bool EarningsOn { get => field && _ownLedger is not null; init; } = Environment.GetEnvironmentVariable("Game_POE2_EARNINGS") != "0";

    /// <summary>Without an own ledger the Gateway associates each batch with the inventory write just queued by ItemsChanged.</summary>
    public Poe2MerchantLedger.RecordBatch? RecordMerchantSales { get; init; }

    private bool _merchantSalesDone;

    private bool IsMerchantTab(Poe2Inventory inventory) => StashTypeOf(inventory) == InstanceStashPoe2.TradeStash;

    // C→S 0x1bb: a price on an item of a Merchant's tab (it stays where it is), or on the held item before the client
    // places it into a tab. The item goes out again with its note (the same cell, a new id); a note-less 0x1bb unlists it.
    private IReadOnlyList<byte[]> SetItemPrice(InstanceAsyncTradePoe2.SetPrice price)
    {
        if (price.InventoryId == _cursor.InventoryId && _cursor.Find(price.ItemId) is { } held)
            return _cursor.Replace(held.Id, held.Item with { Note = price.Note }) is { } change ? [change] : [];
        if (StashTabOf(price.InventoryId) is not { } tab || !IsMerchantTab(tab) || tab.Find(price.ItemId) is not { } entry) return [];
        if (tab.Replace(entry.Id, entry.Item with { Note = price.Note }) is not { } replaced) return [];
        ItemsChanged();
        return [replaced];
    }

    // C→S 0x1bc: a main inventory item priced and moved into a Merchant's tab, at the cell named when it is free there,
    // else at the tab's first free cell; nothing moves when the tab has no room or is not a Merchant's tab.
    private IReadOnlyList<byte[]> PriceAndMoveItem(InstanceAsyncTradePoe2.PriceAndMove move)
    {
        if (StashTabOf(move.TabInventoryId) is not { } tab || !IsMerchantTab(tab) || _mainInventory.Find(move.ItemId) is not { } entry) return [];
        var item = entry.Item with { Note = move.Note };
        bool cellFree = move.X + entry.Width <= tab.Width && move.Y + entry.Height <= tab.Height
            && tab.Overlaps(move.X, move.Y, entry.Width, entry.Height).Count == 0;
        if (!cellFree && tab.FreeCell(entry.Width, entry.Height) is null) return [];
        if (_mainInventory.Remove(entry.Id) is not { } removed) return [];
        var added = (cellFree ? tab.Restore(item, entry.Width, entry.Height, move.X, move.Y) : null) ?? tab.Add(item, entry.Width, entry.Height, 1);
        if (added is null)   // unreachable after the room check
            return _mainInventory.Restore(entry.Item, entry.Width, entry.Height, entry.X, entry.Y) is { } back ? [removed, back] : [removed];
        ItemsChanged();
        return [removed, added];
    }

    // An item taken out of a Merchant's tab into any other inventory is no longer for sale: its note goes.
    private Item Unlisted(Poe2Inventory from, Item item) => IsMerchantTab(from) && item.Note is not null ? item with { Note = null } : item;

    /// <summary>
    /// The local buyer: every item of the Merchant's tabs whose note names a price (<see cref="InstanceAsyncTradePoe2.ParseNote"/>)
    /// is bought at that price. The item leaves its tab (0xde); without <see cref="EarningsOn"/> the currency goes into the main inventory in stacks of the
    /// type's size (0xde; a sale whose currency does not fit waits, the item stays listed), the sale joins the Sales
    /// History and the client is told (S→C 0x2e1, new). With <see cref="EarningsOn"/> the price goes to the Earnings tab
    /// instead (the seller's currency, S→C 0x2e2; wave 110), from which the player takes it (C→S 0x2e4).
    /// </summary>
    private IReadOnlyList<byte[]> SellListed()
    {
        var messages = new List<byte[]>();
        var sales = new List<InstanceAsyncTradePoe2.Sale>();
        foreach (var tab in _stashTabs.Where(IsMerchantTab))
            foreach (var entry in tab.Items.ToList())
            {
                if (entry.Item.HasUnresolvedSocket || InstanceAsyncTradePoe2.ParseNote(entry.Item.Note) is not { } price || !_itemTypes.TryGetValue(price.TypeId, out var currency)) continue;
                int per = Math.Max(1, currency.MaxStack);
                if (!EarningsOn && !HasRoomFor([(currency, price.Amount)])) continue;   // the Earnings have no stacks: any price fits
                if (tab.Remove(entry.Id) is not { } removed) continue;
                messages.Add(removed);
                if (EarningsOn) MerchantLedger.Earn(currency.Hash, (uint)price.Amount);
                else
                    for (int left = price.Amount; left > 0; left -= per)
                        if (_mainInventory.Add(Poe2Items.Create(currency, Math.Min(left, per)), currency.Width, currency.Height, currency.MaxStack) is { } paid)
                            messages.Add(paid);
                sales.Add(_ownLedger is { } own ? own.Add(currency.Hash, (uint)price.Amount, Saved(tab.InventoryId, entry), entry.Item)
                    : new(MerchantClock(), currency.Hash, (uint)price.Amount, entry.Item));
            }
        if (sales.Count == 0) return messages;
        MerchantChanged();
        // An own ledger went out with the items.
        if (_ownLedger is null)
        {
            if (RecordMerchantSales is not null) RecordMerchantSales(sales, SaveItems(), _savedStash);
            else foreach (var sale in sales) MerchantLedger.Add(sale);
        }
        messages.Add(InstanceAsyncTradePoe2.SoldItems(sales, isNew: true));
        if (EarningsOn) messages.Add(EarningsMessage());
        return messages;
    }

    // The ledger goes out with the item save of the sale or the withdrawal.
    private void MerchantChanged()
    {
        if (_ownLedger is { } own) OnMerchantWithItems?.Invoke(own.Saved);
        ItemsChanged();
    }

    /// <summary>S→C 0x2e2: the Earnings tab's currency.</summary>
    private byte[] EarningsMessage() => InstanceAsyncTradePoe2.Earnings(MerchantLedger.Earnings);

    // C→S 0x2e4: currency out of the Earnings into the main inventory, in stacks of the type's size, as much as fits; the
    // Earnings go out again (0x2e2) either way, so the page shows what is left.
    private IReadOnlyList<byte[]> WithdrawEarnings(uint hash, uint amount)
    {
        var messages = new List<byte[]>();
        if (_itemTypes.Values.FirstOrDefault(t => t.Hash == hash) is { } currency)
        {
            int per = Math.Max(1, currency.MaxStack);
            uint want = Math.Min(amount, MerchantLedger.Earnings.FirstOrDefault(e => e.Hash == hash).Amount);
            uint moved = 0;
            while (moved < want)
            {
                int n = (int)Math.Min(want - moved, _mainInventory.RoomFor(hash, currency.Width, currency.Height, per));
                if (n == 0 || _mainInventory.Add(Poe2Items.Create(currency, n), currency.Width, currency.Height, currency.MaxStack) is not { } paid) break;
                messages.Add(paid);
                moved += (uint)n;
            }
            if (moved > 0)
            {
                MerchantLedger.Take(hash, moved);
                MerchantChanged();
            }
        }
        messages.Add(EarningsMessage());
        return messages;
    }

    // The Merchant's messages of wave 110: the Sales History asked for (0x2e0) and the Earnings taken out (0x2e4).
    private IReadOnlyList<byte[]>? HandleMerchantRequests(ReadOnlySpan<byte> message)
    {
        if (message.Length == 3 && System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(message) == InstanceAsyncTradePoe2.SalesHistoryRequestId)
            return [SalesHistory()];
        if (InstanceAsyncTradePoe2.ReadWithdrawEarnings(message) is { } take) return EarningsOn ? WithdrawEarnings(take.Hash, take.Amount) : [];   // paid into the main inventory already
        return null;
    }

    // The offline sale: once per area visit, at the first tick in the area (the character was away while it sold). The
    // Earnings go with it whenever the character has a Merchant's tab: the page reads them when it is built.
    private IEnumerable<byte[]> MerchantSalesTick()
    {
        if (_merchantSalesDone) return [];
        _merchantSalesDone = true;
        var sold = MerchantSales ? SellListed() : [];
        bool earnings = EarningsOn && _stashTabs.Any(IsMerchantTab) && !sold.Any(m => m.Length >= 2 && (m[0] << 8 | m[1]) == InstanceAsyncTradePoe2.EarningsId);
        return earnings ? [.. sold, EarningsMessage()] : sold;
    }

    /// <summary>The Sales History as the client keeps it (S→C 0x2e1, not new), sent with the panel. A sale whose item the
    /// loaded data does not know is left out, and stays in the record.</summary>
    private byte[] SalesHistory() => InstanceAsyncTradePoe2.SoldItems(_ownLedger is null ? MerchantLedger.Sales : [.. MerchantLedger.Records
        .Where(s => _itemTypesByHash.ContainsKey(s.Item.TypeHash) && !IsUnresolvedUnique(s.Item))
        .Select(s => new InstanceAsyncTradePoe2.Sale(s.Number, s.Currency, s.Amount, Restored(_itemTypesByHash[s.Item.TypeHash], s.Item)))], isNew: false);

    private static bool IsMerchantSellCommand(string text) =>
        text.Trim().Equals("/merchant sell", StringComparison.OrdinalIgnoreCase);

    // /merchant sell: the local buyer buys now (also with Game_POE2_MERCHANT_SALES=0); a chat line when nothing sold.
    private IReadOnlyList<byte[]> MerchantSellNow()
    {
        var sold = SellListed();
        return sold.Count > 0 ? sold
            : [InstanceShopPoe2.ChatLine("Nothing sold: no Merchant's tab item has a price the buyer knows (\"~b/o <amount> <currency>\"), or the main inventory has no room for the currency.")];
    }
}
