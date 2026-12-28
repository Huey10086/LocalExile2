using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Stash tabs bought in the shop (PORTING-POE2.md, wave 57; <see cref="InstanceStashTabsPoe2"/>): a purchase
/// (C→S 0x140) of a stash tab item (ShopItemToStashId) or of a bundle with tab parts pays its price and appends its tabs
/// after the free ones, each an inventory created at once (0xdf) and listed again (0x14e) with its loaded bit, so the
/// panel builds its page; the account saves the tabs and the points in one write. Premium tabs (every bought type but the
/// normal one) are renamed (C→S 0xed) and recoloured (0xee) from the tab settings. A slotted tab (Currency, Essence,
/// Delirium, Ritual, Augment, Abyss, Expedition, Fragment, Breach) keeps each item type in its own slot (its
/// *StashTabLayout); a special tab holds only what its affinities give it (<see cref="Poe2StashLayouts.Holds"/>).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private readonly List<SavedStashTab> _boughtTabs = [];
    // Upgrades change the settings of an existing inventory. Its storage index and item IDs stay fixed.
    private readonly SortedDictionary<int, SavedStashTab> _upgradedFree = [];
    public IReadOnlyList<SavedStashTab> UpgradedFreeTabs { get { lock (_lock) return [.. _upgradedFree.Values]; } }
    private Action<IReadOnlyList<SavedStashTab>, uint?>? _onStashTabs;
    private Poe2StashLayouts _stashLayouts = Poe2StashLayouts.Empty;

    /// <summary>The account's bought stash tabs as the session has them (tab 4 is the first).</summary>
    public IReadOnlyList<SavedStashTab> BoughtStashTabs { get { lock (_lock) return [.. _boughtTabs]; } }

    /// <summary>How many tabs the stash has: the free ones and those bought.</summary>
    public int StashTabCount { get { lock (_lock) return _stashTabs.Count; } }

    /// <summary>The stash tab types (data/poe2/stash-layouts.json): the shop's tab items, the sizes, the slots and what
    /// each special tab holds. Without them no tab can be bought and a special tab takes nothing but its slots' items. The
    /// saved tabs take their size from the constructor's table: set this one later and only the rules change.</summary>
    public Poe2StashLayouts StashLayouts { get { lock (_lock) return _stashLayouts; } set { lock (_lock) _stashLayouts = value ?? Poe2StashLayouts.Empty; } }

    // Called before InitStash, so the saved items of a bought tab find it. Every saved tab comes back (MaxTabs limits
    // purchases only, so a save is never cut short); a type the data has no size for is a 12 × 12 grid.
    private void InitStashTabs(IEnumerable<SavedStashTab>? bought, Action<IReadOnlyList<SavedStashTab>, uint?>? onStashTabs,
        Poe2StashLayouts? layouts)
    {
        _stashLayouts = layouts ?? Poe2StashLayouts.Empty;
        _onStashTabs = onStashTabs;
        foreach (var tab in bought ?? [])
        {
            if (tab.FreeTab is int index)
            {
                if (index is >= 0 and < InstanceStashPoe2.TabCount && tab.Type == Poe2StashLayouts.PremiumStash)
                    _upgradedFree.TryAdd(index, tab with { Name = string.IsNullOrEmpty(tab.Name) ? $"{index + 1}" : tab.Name });
                continue;
            }
            AppendStashTab(tab with { Name = string.IsNullOrEmpty(tab.Name) ? InstanceStashTabsPoe2.DefaultName(_stashLayouts, tab.Type, _stashTabs.Count) : tab.Name });
        }
    }

    private Poe2Inventory AppendStashTab(SavedStashTab tab)
    {
        var (w, h) = InstanceStashTabsPoe2.Size(_stashLayouts, tab.Type);
        int storage = _stashTabs.Count;
        var inventory = new Poe2Inventory(InstanceStashPoe2.TabInventoryId(storage), w, h);
        _stashTabs.Add(inventory);
        _boughtTabs.Add(tab);
        _ = AppendSubStashes(storage, tab.Type).ToList();   // a Map or Unique tab's (InstanceSessionPoe2.SubStashes.cs)
        return inventory;
    }

    /// <summary>The StashType row of tab <paramref name="index"/>.</summary>
    private byte StashTypeOf(int index) => StashSettings(index)?.Type ?? InstanceStashPoe2.NormalStash;

    private SavedStashTab? StashSettings(int storage) => storage < InstanceStashPoe2.TabCount
        ? _upgradedFree.GetValueOrDefault(storage) : _boughtTabs.ElementAtOrDefault(storage - InstanceStashPoe2.TabCount);

    private void SetStashSettings(int storage, SavedStashTab settings)
    {
        if (storage < InstanceStashPoe2.TabCount) _upgradedFree[storage] = settings;
        else _boughtTabs[storage - InstanceStashPoe2.TabCount] = settings;
    }

    private void SaveStashSettings(uint? points = null) =>
        _onStashTabs?.Invoke([.. _boughtTabs, .. _upgradedFree.Values], points);

    /// <summary>The StashType of a stash tab inventory, or null for any other inventory.</summary>
    private byte? StashTypeOf(Poe2Inventory inventory) =>
        InstanceStashPoe2.TabIndex(inventory.InventoryId, _stashTabs.Count) is int i && _stashTabs[i] == inventory ? StashTypeOf(i) : GuildTypeOf(inventory);

    /// <summary>Whether the inventory is a stash tab whose type gives item types slots of their own.</summary>
    private bool IsSlottedTab(Poe2Inventory inventory) => StashTypeOf(inventory) is byte type && _stashLayouts.IsSlotted(type);

    /// <summary>Whether the inventory may take an item of this type: anything but a stash tab always; a tab as its type
    /// holds (<see cref="Poe2StashLayouts.Holds"/>).</summary>
    private bool TabHolds(Poe2Inventory inventory, uint typeHash) =>
        StashTypeOf(inventory) is not byte type
        || _itemTypesByHash.GetValueOrDefault(typeHash) is { } t && _stashLayouts.Holds(type, t.Id);

    // A purchase (C→S 0x140) of a stash tab item (ShopItemToStashId), or null for any other item (Buy goes on: a bundle of
    // tabs is a bundle). Refused (0x141 with a BackendErrors code, nothing changes) for a guild tab, a stash already full,
    // or a price above the balance; else the price is paid and the tab appended.
    private IReadOnlyList<byte[]>? BuyStashTabs(InstanceShopPoe2.Purchase purchase)
    {
        if (purchase.ItemId == "UpgradeToPremiumStashTab") return UpgradeStashTab(purchase);
        if (InstanceStashTabsPoe2.Find(_stashLayouts, purchase.ItemId) is not { } product) return null;
        ushort refused = purchase.Guild ? InstanceShopPoe2.NotEnoughPoints
            : _stashTabs.Count + product.Count > InstanceStashTabsPoe2.MaxTabs ? InstanceShopPoe2.DoesNotExist
            : purchase.Price > _shopPoints ? InstanceShopPoe2.NotEnoughPoints
            : InstanceShopPoe2.Success;
        if (refused != InstanceShopPoe2.Success)
        {
            ShopLog?.Invoke($"stash tab purchase of {purchase.ItemId} for {purchase.Price} points{(purchase.Guild ? " (guild)" : "")} refused: " +
                $"code {refused}, {_stashTabs.Count} tabs, balance {_shopPoints}");
            return [InstanceShopPoe2.PurchaseResult(refused)];
        }
        _shopPoints -= purchase.Price;
        var messages = AddBoughtTabs([product]);
        SaveStashSettings(_shopPoints);
        ShopLog?.Invoke($"bought {purchase.ItemId}: {product.Count} tab(s) of StashType {product.Type} " +
            $"({_stashLayouts.Type(product.Type)?.Id ?? "?"}) for {purchase.Price} points; {_stashTabs.Count} tabs, balance {_shopPoints}");
        return InstanceShopPoe2.Completed([.. messages], _shopPoints, GuildPoints);
    }

    // A cart purchase has an empty extra string and no verified tab selector. The local rule is to upgrade
    // the first normal tab in storage order. Never reinterpret an unknown selector or replace an inventory.
    private IReadOnlyList<byte[]> UpgradeStashTab(InstanceShopPoe2.Purchase purchase)
    {
        const byte premium = Poe2StashLayouts.PremiumStash;
        if (purchase.Guild || purchase.Price == 0 || purchase.Extra.Length != 0
            || _stashLayouts.Type(premium) is not { Width: InstanceStashPoe2.TabWidth, Height: InstanceStashPoe2.TabHeight }
            || _stashLayouts.Size(InstanceStashPoe2.NormalStash) != _stashLayouts.Size(premium))
            return [InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist)];

        int storage = Enumerable.Range(0, _stashTabs.Count)
            .FirstOrDefault(i => StashTypeOf(i) == InstanceStashPoe2.NormalStash, -1);
        if (storage < 0)
        {
            var result = InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist);
            return ExplainOfflineShopFailures
                ? [PanelNotice("No ordinary personal stash tab left to upgrade. No points spent.", "没有可升级的个人普通仓库页，未扣点。"), result]
                : [result];
        }
        if (purchase.Price > _shopPoints)
            return [InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.NotEnoughPoints)];

        var upgraded = StashSettings(storage) is { } paid
            ? paid with { Type = premium }
            : new SavedStashTab(premium, $"{storage + 1}", FreeTab: storage);
        uint next = _shopPoints - purchase.Price;
        // Submit the debit and settings together. A synchronous save refusal leaves both untouched.
        if (_onStashTabs is not null)
        {
            List<SavedStashTab> snapshot = [.. _boughtTabs, .. _upgradedFree.Values];
            if (upgraded.FreeTab.HasValue) snapshot.Add(upgraded);
            else snapshot[storage - InstanceStashPoe2.TabCount] = upgraded;
            try { _onStashTabs(snapshot, next); }
            catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                ShopLog?.Invoke($"stash upgrade save rejected ({error.GetType().Name})");
                return [ShopSaveError(), InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist)];
            }
        }
        SetStashSettings(storage, upgraded);
        _shopPoints = next;
        ShopLog?.Invoke($"upgraded personal stash {storage} for {purchase.Price} points, balance {next}");
        List<byte[]> sent = [InstanceStashPoe2.TabList(StashTabs())];
        if (ExplainOfflineShopFailures)
            sent.Add(PanelNotice($"Upgraded personal tab {upgraded.Name}. Its contents stayed in place.",
                $"已将首个普通仓库页「{upgraded.Name}」升级为高级页，物品位置不变。"));
        return InstanceShopPoe2.Completed(sent, next, GuildPoints);
    }

    // Appends the tabs of the products: each tab's inventory (0xdf), then the whole tab list (0x14e: the new tabs loaded,
    // the folders moved up). The caller saves.
    //
    // With folders, the new tabs take the indices the first folders had, and the panel cannot turn a folder button into a
    // tab button: its rebuild (0x140b38d30) groups the records by index (a folder by its own, a tab in no folder by its
    // own), creates a button only for an index it has no button for (0x140c90f70 a tab's, 0x140c91130 a folder's, which
    // sets the button's +0x38 bit 0x02) and only renames, moves and recolours the button an index already has; it removes
    // the buttons whose index is no longer a group (their tabs' pages kept by index, 0x140c91860). So the old folder
    // button stayed, named after the new tab, with no tab in it: live 2026-12-01, a Currency tab bought with four
    // folders was not shown. First a list without the folders (every tab out of its folder, the new tabs not yet in
    // it) removes the folder buttons, as when the player takes each tab out (0xf1 to 0xffff); the full list then builds
    // the new tab's button and the folders' anew.
    //
    // A Merchant's tab (StashType 2) goes into the trade list instead (InstanceStashPoe2.TradeTabs): its inventory, then
    // the trade list (0x14e kind 2), which the client wraps in its own Merchant's folder; the personal list is sent only
    // when a personal tab was added.
    private List<byte[]> AddBoughtTabs(IEnumerable<InstanceStashTabsPoe2.Product> products)
    {
        var messages = new List<byte[]>();
        int boughtBefore = _boughtTabs.Count;
        foreach (var product in products)
            for (int i = 0; i < product.Count; i++)
            {
                int storage = _stashTabs.Count;
                var inventory = AppendStashTab(new(product.Type, InstanceStashTabsPoe2.DefaultName(_stashLayouts, product.Type, _stashTabs.Count)));
                messages.Add(InstanceInventoriesPoe2.AddInventory(inventory.InventoryId, InstanceStashTabsPoe2.Slot(_stashLayouts, product.Type)));
                // A Map or Unique tab's sub-stashes, before the list that names them.
                messages.AddRange(SubStashInventories(storage));
            }
        if (messages.Count == 0) return messages;
        var added = _boughtTabs.Skip(boughtBefore).ToList();
        if (added.Any(t => t.Type != InstanceStashPoe2.TradeStash))
        {
            if (_stashFolders.Count > 0)
                messages.Add(InstanceStashPoe2.TabList(InstanceStashPoe2.Tabs(bought: [.. _boughtTabs.Take(boughtBefore)],
                    subStashes: [.. SubStashRecords().Where(s => s.Storage < InstanceStashPoe2.TabCount + boughtBefore)],
                    upgradedFree: _upgradedFree,
                    // The order and affinities stay on this passing list too; its numbers are not kept (TakeNumbering).
                    settings: KeptTabSettings())));
            messages.Add(InstanceStashPoe2.TabList(StashTabs()));
        }
        if (added.Any(t => t.Type == InstanceStashPoe2.TradeStash))
            messages.Add(InstanceStashPoe2.TabList(TradeStashTabs(), InstanceStashPoe2.TradeKind));
        return messages;
    }

    // C→S 0xed: a premium tab's name (a bought tab but a normal one), or a folder's; kind 2 a Merchant's tab's. The client
    // renamed its record already; the list (0x14e) of that kind answers every rename, which puts a refused one back and
    // closes the settings (PoE1, 18 §5). With a sub-stash key it names a page of a Map tab, never the tab (SetPage).
    private IReadOnlyList<byte[]> RenameStashTab(byte kind, ushort tab, ulong sub, string name, double now)
    {
        if (kind is not (InstanceStash.Personal or InstanceStashPoe2.TradeKind)) return [];
        name = name.Trim();
        if (sub != 0)
        {
            if (name.Length is > 0 and <= InstanceStashTabsPoe2.MaxNameLength) SetPage(kind, tab, sub, name: name);
        }
        else if (name.Length is > 0 and <= InstanceStashTabsPoe2.MaxNameLength)
        {
            int folder = kind == InstanceStash.Personal ? tab - PersonalTabCount : -1;
            if (StorageOf(kind, tab) is int storage && StashSettings(storage) is { } old && InstanceStashTabsPoe2.IsPremium(old.Type))
            {
                if (old.Name != name)
                {
                    SetStashSettings(storage, old with { Name = name });
                    SaveStashSettings();
                }
            }
            else if (folder >= 0 && folder < _stashFolders.Count && _stashFolders[folder].Name != name)
            {
                _stashFolders[folder] = _stashFolders[folder] with { Name = name };
                SaveStashLayout();
            }
        }
        return [StashList(kind, now)];
    }

    /// <summary>The list of a kind (0x14e): the personal tabs, or the Merchant's (kind 2).</summary>
    private byte[] StashList(byte kind, double now)
    {
        _stashListSentAt = now;
        return kind == InstanceStashPoe2.TradeKind
            ? InstanceStashPoe2.TabList(TradeStashTabs(), InstanceStashPoe2.TradeKind) : InstanceStashPoe2.TabList(StashTabs());
    }

    // C→S 0xee: a premium tab's or a folder's colour, the u32 the client keeps at the record's +0x2c and is sent back there; with a
    // sub-stash key, a Map tab's page's (SetPage).
    private IReadOnlyList<byte[]> ColourStashTab(byte kind, ushort tab, ulong sub, uint colour, double now)
    {
        if (kind is not (InstanceStash.Personal or InstanceStashPoe2.TradeKind)) return [];
        if (sub != 0)
        {
            SetPage(kind, tab, sub, colour: colour);
            return [StashList(kind, now)];
        }
        if (StorageOf(kind, tab) is int storage && StashSettings(storage) is { } old
            && InstanceStashTabsPoe2.IsPremium(old.Type) && old.Colour != colour)
        {
            SetStashSettings(storage, old with { Colour = colour });
            SaveStashSettings();
        }
        else if (FolderOf(kind, tab) is int folder && _stashFolders[folder].Colour != colour)
        {
            _stashFolders[folder] = _stashFolders[folder] with { Colour = colour };
            SaveStashLayout();
        }
        return [StashList(kind, now)];
    }

    /// <summary>S→C 0x98 kind 0x49: the async trade stash panel (local player listeners +0x1050 → 0x140ff1820), what
    /// the NPCTalk "Manage Shop" script's <c>SendOpenScreen( AsyncTradeStashWindow )</c> sends (Ange, in the hideout).</summary>
    public const byte AsyncTradeStashUi = 0x49;

    private static bool IsMerchantCommand(string text) =>
        text.Trim().Equals("/merchant", StringComparison.OrdinalIgnoreCase);

    // The /merchant chat command (a dev way in while no hideout with Ange is served): opens the async trade stash, which
    // shows the Merchant's tabs (the trade list sent on entering and with each purchase), or says there is none.
    // With it goes the Sales History (S→C 0x2e1, not new; wave 109), which the panel's Sales History button shows.
    private IReadOnlyList<byte[]> OpenMerchantTabs() =>
        _boughtTabs.Any(t => t.Type == InstanceStashPoe2.TradeStash)
            ? [SalesHistory(), .. (EarningsOn ? [EarningsMessage()] : Array.Empty<byte[]>()), InstanceWaypointsPoe2.OpenUi(AsyncTradeStashUi)]
            : [InstanceShopPoe2.ChatLine("No Merchant's tab: buy one in the shop (Stash Tabs), then type /merchant.")];

    // Where a held item placed on a stash tab goes, or null to refuse the placement. Any other inventory, and a general
    // tab, keep the cell clicked. A special tab takes only what it holds (Poe2StashLayouts.Holds; the Map and Unique tabs
    // nothing). On a slotted tab an item with a slot of its own goes there (onto what is there) wherever it is dropped,
    // unless it is dropped on a spare slot (no item of its own), which takes it as it is; the crafting slot takes any item
    // that fits, at its corner; an item without a slot goes onto a spare slot only.
    private (uint X, uint Y)? StashPlacement(Poe2Inventory into, Poe2Inventory.Entry held, uint x, uint y)
    {
        if (SubStashOf(into) is { } sub) return SubStashPlacement(sub, held, x, y);   // a Map page, a Unique category
        if (StashTypeOf(into) is not byte type) return (x, y);
        if (!_stashLayouts.IsSlotted(type)) return TabHolds(into, held.Item.TypeHash) ? (x, y) : null;
        var at = _stashLayouts.SlotAt(type, x, y);
        bool Fits(Poe2StashLayouts.Slot s) => held.Width <= s.Width && held.Height <= s.Height;
        if (at is { Id: Poe2StashLayouts.CraftingSlot } && Fits(at)) return ((uint)at.X, (uint)at.Y);
        if (!TabHolds(into, held.Item.TypeHash)) return null;
        var own = _itemTypesByHash.GetValueOrDefault(held.Item.TypeHash) is { } t ? _stashLayouts.SlotOf(type, t.Id) : null;
        if (at is { Item: null } && at.Id != Poe2StashLayouts.CraftingSlot && Fits(at)) return ((uint)at.X, (uint)at.Y);
        return own is not null && Fits(own) ? ((uint)own.X, (uint)own.Y) : null;
    }

    // A whole stack into a slotted tab (Ctrl + click): its own slot when empty or of its type with room for all of it,
    // else a spare slot holding its type with room, else a free spare slot, else nowhere (null). Nothing goes there that
    // the tab does not hold.
    private (byte X, byte Y)? SlotTarget(Poe2Inventory tab, Poe2Inventory.Entry entry, int maxStack)
    {
        if (StashTypeOf(tab) is not byte type || !TabHolds(tab, entry.Item.TypeHash)
            || _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { } itemType)
            return null;
        bool Takes(Poe2StashLayouts.Slot s) => entry.Width <= s.Width && entry.Height <= s.Height
            && tab.Overlaps((byte)s.X, (byte)s.Y, entry.Width, entry.Height) switch
            {
                [] => true,
                [var there] => there.Item.TypeHash == entry.Item.TypeHash && there.Item.StackSize + entry.Item.StackSize <= maxStack,
                _ => false,
            };
        var spares = _stashLayouts.SpareSlots(type);
        var target = _stashLayouts.SlotOf(type, itemType.Id) is { } own && Takes(own) ? own
            : spares.FirstOrDefault(s => tab.Overlaps((byte)s.X, (byte)s.Y, 1, 1) is [var e] && e.Item.TypeHash == entry.Item.TypeHash && Takes(s))
                ?? spares.FirstOrDefault(s => tab.Overlaps((byte)s.X, (byte)s.Y, 1, 1).Count == 0 && Takes(s));
        return target is null ? null : ((byte)target.X, (byte)target.Y);
    }

    // A stack that no single slot takes whole (SlotTarget), whole or not at all: what its own slot has room for goes there, the rest
    // onto the spare slots with its type, then into free spare ones. The removal, then each cell's change (0xde), saved.
    private IReadOnlyList<byte[]> MoveIntoSlots(Poe2Inventory from, Poe2Inventory.Entry entry, Poe2Inventory into, int maxStack)
    {
        if (StashTypeOf(into) is not byte type || !TabHolds(into, entry.Item.TypeHash)
            || _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { } itemType)
            return [];
        int Room(Poe2StashLayouts.Slot s) => entry.Width > s.Width || entry.Height > s.Height ? 0
            : into.Overlaps((byte)s.X, (byte)s.Y, entry.Width, entry.Height) switch
            {
                [] => maxStack,
                [var there] when there.Item.TypeHash == entry.Item.TypeHash => Math.Max(0, maxStack - there.Item.StackSize),
                _ => 0,
            };
        var own = _stashLayouts.SlotOf(type, itemType.Id);
        var spares = _stashLayouts.SpareSlots(type).Where(s => s != own).ToList();
        bool Free(Poe2StashLayouts.Slot s) => into.Overlaps((byte)s.X, (byte)s.Y, 1, 1).Count == 0;
        var moved = IsMerchantTab(into) ? entry.Item : Unlisted(from, entry.Item);   // as MoveWhole
        int left = entry.Item.StackSize;
        var parts = new List<(Poe2StashLayouts.Slot Slot, int Count)>();
        foreach (var slot in (own is null ? [] : new[] { own }).Concat(spares.Where(s => !Free(s))).Concat(spares.Where(Free)))
        {
            if (left == 0) break;
            if (Math.Min(left, Room(slot)) is not (> 0 and var count)) continue;
            parts.Add((slot, count));
            left -= count;
        }
        if (left > 0 || parts.Count == 0 || from.Remove(entry.Id) is not { } removed) return [];
        var sent = new List<byte[]> { removed };
        foreach (var (slot, count) in parts)
        {
            if (into.Place(moved with { StackSize = (ushort)count }, entry.Width, entry.Height, (byte)slot.X, (byte)slot.Y, maxStack) is { } placed) sent.Add(placed.Change);
        }
        return [.. sent, .. ItemsChangedInto(into, entry.Item)];
    }
}
