using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

public sealed partial class InstanceSessionPoe2
{
    // The 1.0 client's left click with a rune, soul core or idol on the cursor on a socket of a weapon or armour
    // (0x140513f20, build 27491293): it tests the socket and the item (Poe2Crafting.AugmentSocketColour), asks first when
    // the augment is socket-bound or the socket is taken, and sends the put message (0x1424f8fc0, wire 0x3e) with the
    // socket's index. One augment leaves the held stack. A filled socket gives nothing back ("Once socketed it cannot
    // be retrieved"), so a click on an item with augment sockets never becomes a grid pick up.
    private IReadOnlyList<byte[]>? SocketAugment(InstanceGemsPoe2.SocketClick click)
    {
        var worn = EquipmentOf(click.InventoryId);
        var inventory = worn ?? (IsBag(click.InventoryId) ? _mainInventory : null);
        if (inventory?.Find(click.ItemId) is not { } host || host.Item.Sockets.Count == 0
            || !host.Item.Components.Contains("Mods") || !_itemTypesByHash.TryGetValue(host.Item.TypeHash, out var type)) return null;
        var held = _cursor.Items.FirstOrDefault();
        var augment = held is null ? null : _itemTypesByHash.GetValueOrDefault(held.Item.TypeHash);
        bool fits = click.Place && augment is not null && (augment.Socketable is not null || CraftingData.SoulCoreOf(augment.Id) is not null);
        // Before 1.0 both messages also move items in the grid.
        if (!fits) return [];
        var context = new Poe2Crafting.Context(_modTable, _random)
        {
            Data = CraftingData, TypeOf = id => _itemTypes.GetValueOrDefault(id), ClickedSocket = (int)Math.Min(click.Socket, int.MaxValue), CharacterLevel = _level,
            TypeByHash = hash => _itemTypesByHash.GetValueOrDefault(hash), OtherWorn = worn is null ? [] : OtherWorn(host.Item), Tattoos = worn is null ? [] : Tattooed(),
        };
        if (host.Item.Original is not null) return [];   // gloves worn as Fists of Stone are unmodifiable
        if (Poe2Crafting.Apply(augment!.Id, host.Item, type, context) is not { } outcome) return [];
        var sheet = worn is null ? null : CurrentSheet().Stats;
        if (_cursor.Take(held!.Id, 1) is not { } spent) return [];
        // Under the session lock the host is still in its cell. Replace gives it a fresh inventory id.
        List<byte[]> replies = [spent, inventory.Replace(host.Id, outcome.Item)!];
        EquipmentCrafted(inventory, sheet, replies);
        return replies;
    }
}
