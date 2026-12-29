using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.ItemWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Titan's Colossal Capacity (node 60634), "Carry a Chest which adds 20 Inventory Slots" (InstanceSessionPoe2.TitanChest.cs).</summary>
public class TitanChestPoe2Tests
{
    static bool Off => !ItemWorldPoe2.Ready;
    const ushort Capacity = 60634;
    const uint Chest = 98;

    static Poe2Items.ItemType Scroll => Types["Metadata/Items/Currency/CurrencyIdentification"];
    static SavedItem Ring(uint inventory, int x, int y) => Item(Plain("Ring")) with { InventoryId = inventory, X = (byte)x, Y = (byte)y };

    // Every one of the main inventory's 60 cells has a ring.
    static List<SavedItem> Full => [.. from x in Enumerable.Range(0, 12) from y in Enumerable.Range(0, 5) select Ring(Main, x, y)];

    static InstanceSessionPoe2 Player(bool node, IEnumerable<SavedItem> items, List<IReadOnlyList<SavedItem>>? saves = null) =>
        ItemWorldPoe2.World(items, node: node ? Capacity : null, onItems: i => saves?.Add(i));

    static byte[]? Give(InstanceSessionPoe2 s, Poe2Items.ItemType type) =>
        ((Poe2Inventory)SkillsEastWorldPoe2.Field(s, "_mainInventory")!).Add(Poe2Items.Create(type), type.Width, type.Height, type.MaxStack);

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 20)]
    public void With_a_full_inventory_twenty_things_more_can_be_carried(bool node, int more)
    {
        if (Off) return;
        var s = Player(node, Full);
        int taken = 0;
        while (taken < 30 && Give(s, Plain("Ring")) is not null) taken++;
        Assert.Equal((more, more), (taken, s.Chest.Count));
        Assert.Equal(60 + more, s.MainInventory.Count);
    }

    [Fact]
    public void What_is_taken_goes_to_the_main_inventory_while_it_has_room()
    {
        if (Off) return;
        var s = Player(true, Full[1..]);
        Assert.NotNull(Give(s, Plain("Ring")));
        Assert.Empty(s.Chest);
        Assert.NotNull(Give(s, Plain("Ring")));
        Assert.Single(s.Chest);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_item_is_moved_there_and_back_and_saved_there(bool node)
    {
        if (Off) return;
        var saves = new List<IReadOnlyList<SavedItem>>();
        var s = Player(node, [Ring(Main, 0, 0)], saves);
        s.Handle(PickUp(Main, s.MainInventory.Single().Id), 1);
        s.Handle(Place(Chest, 3), 1.1);
        Assert.Equal(node ? 1 : 0, s.Chest.Count);
        if (!node) return;
        var saved = Assert.Single(saves[^1]);
        Assert.Equal((Chest, (byte)3, (byte)0), (saved.InventoryId, saved.X, saved.Y));

        var again = Player(true, saves[^1]);
        var there = Assert.Single(again.Chest);
        Assert.Equal((byte)3, there.X);
        again.Handle(PickUp(Chest, there.Id), 1);
        again.Handle(Place(Main), 1.1);
        Assert.Empty(again.Chest);
        Assert.Single(again.MainInventory);
    }

    [Fact]
    public void Without_the_passive_the_chest_keeps_its_things_out_of_reach()
    {
        if (Off) return;
        var saves = new List<IReadOnlyList<SavedItem>>();
        var s = Player(false, [Ring(Chest, 2, 1), Ring(Main, 0, 0)], saves);
        Assert.Single(s.MainInventory);
        uint kept = Assert.Single(s.Chest).Id;
        s.Handle(PickUp(Chest, kept), 1);
        Assert.Null(s.Held);
        // Another change saves it all.
        s.Handle(PickUp(Main, s.MainInventory.Single().Id), 2);
        Assert.Equal(1, saves[^1].Count(i => i.InventoryId == Chest));
    }

    [Fact]
    public void A_ring_is_put_on_from_the_chest_and_the_one_worn_takes_its_cell()
    {
        if (Off) return;
        byte left = Poe2Equipment.Ring1Row;
        var worn = Item(Plain("Ring"), [With(("additional_strength", 30))]) with { InventoryId = Inventory(left) };
        var s = Player(true, [Ring(Chest, 1, 2), worn]);
        int before = s.Sheet.Strength;
        s.Handle(Convert.FromHexString("00350000" + Chest.ToString("X8") + s.Chest.Single().Id.ToString("X8") + Inventory(left).ToString("X8")), 1);
        var there = Assert.Single(s.Chest);
        Assert.Equal(((byte)1, (byte)2), (there.X, there.Y));
        Assert.Equal(before - 30, s.Sheet.Strength);
    }

    [Fact]
    public void The_chests_items_have_ids_of_their_own()
    {
        if (Off) return;
        var s = Player(true, [Ring(Main, 0, 0), Ring(Chest, 0, 0)]);
        Assert.Equal(2, s.MainInventory.Select(e => e.Id).Distinct().Count());
    }
}
