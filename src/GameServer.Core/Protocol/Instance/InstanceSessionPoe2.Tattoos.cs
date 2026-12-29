using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The Martial Artist's Runic Meridians, "Can tattoo Runes onto your body, gaining additional Rune-only sockets" (enable_chakras): the
/// Inventories row Chakra1, five cells whose item classes the table ChakraSlots names: Helmet, Body Armour twice, Gloves, Boots. The cell is
/// filled with the grid's own put message. The rules are the client's (build 27643583, 0x142148f01 with 0x14214a070 and 0x14211a320): a Rune with
/// an effect for the cell's class, of the player's level, whose limit is not reached with those in the worn items, and of the ones that
/// SoulCores.CanSocketInMartialArtistSlots lets in. A Masterwork Rune makes the next tier of the rune that is there. The client's view has
/// no way to take a rune out, only to put another in its place ("Replace {0} with {1}?").
/// Inferred: the rune that is replaced is gone, as in an item's socket; a tattooed rune counts as a socketed one, and its Bonded modifiers with
/// the passive for those. Ours: without the passive the runes stay where they are and count for nothing.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The Inventories row Chakra1.</summary>
    public const byte TattooRow = 105;

    // ChakraSlots.ItemClass by its Id, the cell: Helmet, Body Armour, Body Armour, Gloves, Boots.
    private static readonly int[] TattooClasses = [25, 24, 24, 22, 23];

    private readonly Poe2Inventory _tattoos = new(InstanceInventoriesPoe2.InventoryId(TattooRow), (byte)TattooClasses.Length, 1);

    /// <summary>The runes on the player's body.</summary>
    public IReadOnlyList<Poe2Inventory.Entry> Tattoos { get { lock (_lock) return [.. _tattoos.Items]; } }

    private bool TattooSockets => NodesGive("enable_chakras") != 0;

    private IReadOnlyList<uint> Tattooed() => TattooSockets ? [.. _tattoos.Items.Select(e => e.Item.TypeHash)] : [];

    private static IReadOnlyList<Poe2Items.SocketableStat> TattooStatsOf(Poe2Items.ItemType rune, int cell, bool bonded = false) =>
        Poe2ItemProperties.SocketedStats(rune, rune, bonded, TattooClasses[cell]);

    private IEnumerable<(string Id, int Value)> TattooStats(bool bonded)
    {
        if (_tattoos.Items.Count == 0 || !TattooSockets) yield break;
        foreach (var e in _tattoos.Items)
            if (_itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) is { } rune)
                foreach (var stat in TattooStatsOf(rune, e.X).Concat(bonded ? TattooStatsOf(rune, e.X, bonded: true) : [])) yield return (stat.Id, stat.Value);
    }

    // The held rune goes into a cell; one leaves the held stack.
    private IReadOnlyList<byte[]> Tattoo(InstanceItemsPoe2.Place place)
    {
        if (!TattooSockets || place.Y != 0 || place.X >= TattooClasses.Length || _cursor.Items.FirstOrDefault() is not { } held
            || _itemTypesByHash.GetValueOrDefault(held.Item.TypeHash) is not { } rune) return [];
        int cell = (int)place.X;
        var there = _tattoos.Items.FirstOrDefault(e => e.X == cell);
        if (rune.Id == Poe2Crafting.MasterworkRune)
        {
            if (there is null || _itemTypesByHash.GetValueOrDefault(there.Item.TypeHash) is not { } old
                || CraftingData.SoulCoreOf(old.Id)?.Higher is not { } higher || _itemTypes.GetValueOrDefault(higher) is not { } next) return [];
            rune = next;
        }
        if (CraftingData.SoulCoreOf(rune.Id) is not { Type: "Rune", Tattoo: true, Bound: false } core || core.Level > _level
            || TattooStatsOf(rune, cell).Count == 0 && TattooStatsOf(rune, cell, bonded: true).Count == 0
            || Poe2Crafting.TattooLimitReached(core, rune.Hash, _tattoos.Items.Where(e => e != there).Select(e => e.Item.TypeHash),
                Poe2Equipment.Rows.Select(row => Equipment[row].Items.FirstOrDefault()?.Item).OfType<Item>(), CraftingData, hash => _itemTypesByHash.GetValueOrDefault(hash))
            || _cursor.Take(held.Id, 1) is not { } spent) return [];
        List<byte[]> messages = [spent];
        if (there is not null) messages.Add(_tattoos.Remove(there.Id)!);
        messages.Add(_tattoos.Restore(Poe2Items.Create(rune), 1, 1, (byte)cell, 0)!);
        ItemsChanged();
        return [.. messages, .. EquipmentChanged()];
    }
}
