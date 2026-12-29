using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    private readonly List<byte> _guildTypes = [];
    private readonly List<SubStashTab> _guildPages = [];

    // 0x10000..0x163ff belongs to the 100 personal tabs. Keep the same stable page
    // numbering in its own range for manager 2, including after a purchase or reload.
    private const uint GuildPageBase = 0x20000;

    private bool GuildLayoutReady(byte type)
    {
        if (type == Poe2StashLayouts.NormalStash) return true;
        if (_stashLayouts.Type(type) is not { Width: > 0, Height: > 0 }) return false;
        if (type == Poe2StashLayouts.QuadStash) return true;
        // Allow only special layouts with an implemented storage path. Exclude trade tabs and folders.
        if (type is not (Poe2StashLayouts.CurrencyStash or Poe2StashLayouts.UniqueStash or Poe2StashLayouts.MapStash
            or InstanceStashTabsPoe2.EssenceStash or InstanceStashTabsPoe2.FragmentStash or InstanceStashTabsPoe2.DeliriumStash
            or InstanceStashTabsPoe2.FlaskStash or InstanceStashTabsPoe2.GemStash or InstanceStashTabsPoe2.SocketableStash
            or InstanceStashTabsPoe2.ExpeditionStash or InstanceStashTabsPoe2.RitualStash or InstanceStashTabsPoe2.BreachStash
            or InstanceStashTabsPoe2.AbyssStash or InstanceStashTabsPoe2.RelicStash)) return false;
        if (Poe2StashLayouts.NotLaidOut(type))
        {
            var pages = _stashLayouts.SubStashKeys(type);
            return pages.Count != 0 && pages.All(p => p.Sub is >= 0 and < 256)
                && pages.DistinctBy(p => p.Sub).Count() == pages.Count && pages.DistinctBy(p => p.Key).Count() == pages.Count;
        }
        return type is InstanceStashTabsPoe2.GemStash or InstanceStashTabsPoe2.FlaskStash or InstanceStashTabsPoe2.RelicStash
            ? _stashLayouts.HasAffinity(type) : _stashLayouts.Slots(type).Any(s => s.Item != null);
    }

    private byte? GuildProduct(string id)
    {
        if (id == InstanceGuildPoe2.GuildStashTabItem) return Poe2StashLayouts.NormalStash;
        if (!id.StartsWith("Guild", StringComparison.Ordinal)) return null;
        // 1.0.1 has the personal layout and matching guild offers but omits these two guild mappings.
        var type = _stashLayouts.ShopType(id) ?? (id switch
        {
            "GuildAbyssTab" when _stashLayouts.ShopType("AbyssTab") == InstanceStashTabsPoe2.AbyssStash => InstanceStashTabsPoe2.AbyssStash,
            "GuildRelicTab" when _stashLayouts.ShopType("RelicTab") == InstanceStashTabsPoe2.RelicStash => InstanceStashTabsPoe2.RelicStash,
            _ => (byte?)null
        });
        return type is > 0 && GuildLayoutReady(type.Value) ? type : null;
    }

    private void AppendGuildTab(byte type)
    {
        int index = _guildTabs.Count;
        var (w, h) = _stashLayouts.Size(type);
        _guildTypes.Add(type);
        _guildTabs.Add(new(InstanceGuildPoe2.TabInventoryId(index), w, h, InstanceGuildPoe2.GuildManager));
        if (!Poe2StashLayouts.NotLaidOut(type)) return;
        foreach (var (key, name, sub) in _stashLayouts.SubStashKeys(type))
        {
            var inventory = new Poe2Inventory(GuildPageBase + (uint)(index * 256 + sub), w, h,
                InstanceGuildPoe2.GuildManager, InstanceStashPoe2.SubStashFirstItemId(sub));
            _guildPages.Add(new(index, sub, key, name, type == Poe2StashLayouts.MapStash ? MapPageColour : 0, inventory));
        }
    }

    private IEnumerable<byte[]> GuildInventories(int index)
    {
        var slot = InstanceStashTabsPoe2.Slot(_stashLayouts, _guildTypes[index]);
        yield return InstanceInventoriesPoe2.AddInventory(_guildTabs[index].InventoryId, slot, InstanceGuildPoe2.GuildManager);
        foreach (var page in _guildPages.Where(p => p.Storage == index))
            yield return InstanceInventoriesPoe2.AddInventory(page.Inventory.InventoryId, slot, InstanceGuildPoe2.GuildManager, subStash: page.Key);
    }

    private byte[] GuildList()
    {
        List<InstanceStash.Tab> tabs = [.. InstanceGuildPoe2.Tabs(_guildTabs.Count)];
        for (int i = 0; i < tabs.Count; i++)
        {
            byte type = _guildTypes[i];
            if (type == Poe2StashLayouts.NormalStash) continue;
            string name = InstanceStashTabsPoe2.DefaultName(_stashLayouts, type, i);
            tabs[i] = new((ushort)i, name, _guildTabs[i].InventoryId, type, 0x3c, 0x6e, 0x3c,
                Flags: InstanceStash.TabFlags.Premium, Position: (ushort)i, Loaded: true);
        }
        foreach (var page in _guildPages)
        {
            ushort index = checked((ushort)tabs.Count);
            tabs.Add(new(index, page.Name, page.Inventory.InventoryId, _guildTypes[page.Storage], 0x3c, 0x6e, 0x3c,
                Position: index, Parent: (ushort)page.Storage, Loaded: true, U2c: page.Colour, SubStash: page.Key));
        }
        return InstanceStashPoe2.TabList(tabs, InstanceGuildPoe2.StashKind);
    }

    private byte? GuildTypeOf(Poe2Inventory inventory) =>
        InstanceGuildPoe2.TabIndex(inventory.InventoryId) is int i && i < _guildTabs.Count && _guildTabs[i] == inventory
            ? _guildTypes[i] : null;

    private SubStashTab? GuildPage(int index) =>
        _guildTabsSent && HasGuild && index >= _guildTabs.Count ? _guildPages.ElementAtOrDefault(index - _guildTabs.Count) : null;

    private bool RestoreSpecialGuildItem(SavedItem saved, Poe2Items.ItemType type, Poe2Inventory tab)
    {
        int limit = StackLimit(tab, type);
        if (saved.Stack <= 0 || saved.Stack > Math.Min(ushort.MaxValue, limit)) return false;
        var item = Restored(type, saved) with { StackSize = (ushort)saved.Stack };
        var entry = new Poe2Inventory.Entry(0, saved.X, saved.Y, type.Width, type.Height, limit, item);
        if (!KeepsPlace(tab, entry, item) ||
            tab.Restore(item, type.Width, type.Height, saved.X, saved.Y) is not { } change) return false;
        _guildChanges.Add(change);
        return true;
    }

    // Recovers a saved item whose cell no longer fits its special guild tab: tries the item's own slot first, then normal
    // guild tabs (splitting oversized stacks to normal stack limits), returning any count that still found no room.
    private int RelocateSpecialGuildItem(SavedItem saved, Poe2Items.ItemType type, Poe2Inventory tab)
    {
        int left = saved.Stack;
        if (left <= 0) return 0;
        int limit = Math.Min(ushort.MaxValue, StackLimit(tab, type));
        if (GuildTypeOf(tab) is byte tabType && _stashLayouts.SlotOf(tabType, type.Id) is { } own
            && type.Width <= own.Width && type.Height <= own.Height && TabHolds(tab, type.Hash))
        {
            var over = tab.Overlaps((byte)own.X, (byte)own.Y, type.Width, type.Height);
            if (over.Count == 0 && left <= limit)
            {
                var item = Restored(type, saved) with { StackSize = (ushort)left };
                if (tab.Restore(item, type.Width, type.Height, (byte)own.X, (byte)own.Y) is { } change)
                {
                    _guildChanges.Add(change);
                    return 0;
                }
            }
            else if (over is [var existing] && existing.Item.TypeHash == type.Hash && limit > 1 && existing.Item.StackSize < limit)
            {
                int put = Math.Min(left, limit - existing.Item.StackSize);
                var item = Restored(type, saved) with { StackSize = (ushort)put };
                if (tab.Place(item, type.Width, type.Height, (byte)own.X, (byte)own.Y, limit) is { } placed)
                {
                    _guildChanges.Add(placed.Change);
                    left -= put - (placed.Rest?.StackSize ?? 0);
                }
            }
        }
        int normalMax = Math.Max(1, type.MaxStack);
        while (left > 0)
        {
            int chunk = Math.Min(left, normalMax);
            var item = Restored(type, saved with { Stack = chunk });
            byte[]? change = _guildTabs.Where(t => GuildTypeOf(t) == Poe2StashLayouts.NormalStash)
                .Select(t => t.Add(item, type.Width, type.Height, normalMax)).FirstOrDefault(c => c is not null);
            if (change is null) break;
            _guildChanges.Add(change);
            left -= chunk;
        }
        return left;
    }

    private IReadOnlyList<byte[]> GuildQuickDeposit(uint itemId, IEnumerable<ushort> tabs, ulong shown = 0)
    {
        if (_mainInventory.Find(itemId) is not { } entry) return [];
        foreach (int index in tabs)
        {
            if (GuildPage(index) is { } page)
                return MoveWhole(_mainInventory, itemId, page.Inventory);
            if (index >= _guildTabs.Count) continue;
            if (!Poe2StashLayouts.NotLaidOut(_guildTypes[index])) return MoveWhole(_mainInventory, itemId, _guildTabs[index]);
            var target = _guildPages.Where(p => p.Storage == index).OrderByDescending(p => p.Key == shown)
                .FirstOrDefault(p => SubStashFree(p, entry) is not null);
            return target is null ? [] : MoveWhole(_mainInventory, itemId, target.Inventory);
        }
        return [];
    }

    private IReadOnlyList<byte[]> GuildQuickWithdraw(ushort index, uint itemId, bool bulk)
    {
        var from = index >= _guildTabs.Count ? GuildPage(index)?.Inventory
            : Poe2StashLayouts.NotLaidOut(_guildTypes[index])
                ? _guildPages.FirstOrDefault(p => p.Storage == index && p.Inventory.Find(itemId) != null)?.Inventory
                : _guildTabs[index];
        if (from?.Find(itemId) is not { } entry) return [];
        if (_stashLayouts.TabStacksOn && (bulk || entry.Item.StackSize > ItemStack(entry)))
            return MoveStacks(from, entry, _mainInventory, bulk ? entry.Item.StackSize : ItemStack(entry));
        return MoveWhole(from, itemId, _mainInventory);
    }
}
