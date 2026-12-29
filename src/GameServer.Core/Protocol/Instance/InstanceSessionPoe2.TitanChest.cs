namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Titan's Colossal Capacity, "Carry a Chest which adds 20 Inventory Slots" (titan_expanded_main_inventory): Inventories' ExpandedInventory1,
/// four by five cells. The client takes it for a part of the main inventory: what it asks of an item's inventory it answers alike for the rows 0
/// and 97 (build 27643583, 0x1404ec0da, 0x1404ec65b, 0x1404ebf18). So here it is the grid beside the main one (<see cref="Poe2Inventory.Further"/>).
/// Its item ids are a range of their own, as some messages name an item by its id alone.
/// Inferred: what the player takes goes to the main inventory first. Ours: without the passive what lies in the chest stays there, out of reach,
/// until it is taken again.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private const byte ChestRow = 97;
    private const uint FirstChestItem = 0x40000000;

    private readonly Poe2Inventory _chest = new(InstanceInventoriesPoe2.InventoryId(ChestRow),
        InstanceInventoriesPoe2.PlayerDefaults[ChestRow].Width, InstanceInventoriesPoe2.PlayerDefaults[ChestRow].Height, firstItemId: FirstChestItem);

    private bool ChestOpen => NodesGive("titan_expanded_main_inventory") != 0;

    /// <summary>What lies in the chest.</summary>
    public IReadOnlyList<Poe2Inventory.Entry> Chest { get { lock (_lock) return [.. _chest.Items]; } }

    /// <summary>Whether the id is the main inventory's or the open chest's.</summary>
    private bool IsBag(uint inventoryId) => inventoryId == _mainInventory.InventoryId || inventoryId == _chest.InventoryId && ChestOpen;

    private Poe2Inventory BagOf(uint inventoryId) => inventoryId == _chest.InventoryId ? _chest : _mainInventory;
}
