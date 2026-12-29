using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.ItemWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Ritualist's Unfurled Finger (node 34785), "+1 Ring Slot": Inventories' Ring3.</summary>
[Collection(SharedState.Name)]
public class ThirdRingPoe2Tests : SharedState
{
    static bool Off => !ItemWorldPoe2.Ready;
    const ushort Finger = 34785;
    const byte Left = Poe2Equipment.Ring1Row, Right = Poe2Equipment.Ring2Row, Third = Poe2Equipment.Ring3Row;

    static SavedItem Strength(byte row) => Item(Plain("Ring"), [With(("additional_strength", 30))]) with { InventoryId = Inventory(row) };

    static SavedItem Unique(Poe2Uniques.Unique u, byte row) => Item(Types[u.Base], [.. u.Mods.Where(m => !m.Implicit).Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]))],
        unique: true, word: u.Word) with { InventoryId = Inventory(row) };

    static int Of(ushort? node, params SavedItem[] rings) => ItemWorldPoe2.World(rings, node: node).Sheet.Strength;

    [Fact]
    public void A_third_ring_counts_with_the_node_only()
    {
        if (Off) return;
        int none = Of(null);
        Assert.Equal((none + 60, none + 60), (Of(null, Strength(Left), Strength(Right)), Of(Finger, Strength(Left), Strength(Right))));
        Assert.Equal((none + 60, none + 90), (Of(null, Strength(Left), Strength(Right), Strength(Third)), Of(Finger, Strength(Left), Strength(Right), Strength(Third))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void It_is_put_on_and_taken_off_and_saved(bool node)
    {
        if (Off) return;
        IReadOnlyList<SavedItem> saved = [];
        var ring = Strength(Third) with { InventoryId = Main };
        var s = ItemWorldPoe2.World([ring], node: node ? Finger : null, onItems: items => saved = items);
        int none = s.Sheet.Strength;
        Assert.Equal(node, PutOn(s, ring.TypeHash, Third, 1));
        Assert.Equal(none + (node ? 30 : 0), s.Sheet.Strength);
        if (!node) return;
        Assert.Equal(Inventory(Third), Assert.Single(saved, i => i.TypeHash == ring.TypeHash).InventoryId);
        TakeOff(s, Third, 2);
        Assert.Equal(none, s.Sheet.Strength);
    }

    [Fact]
    public void Only_a_ring_goes_there()
    {
        if (Off) return;
        var amulet = Item(Plain("Amulet"));
        Assert.False(PutOn(ItemWorldPoe2.World([amulet], node: Finger), amulet.TypeHash, Third, 1));
    }

    [Fact]
    public void Thiefs_Torment_disables_it_and_does_so_from_there()
    {
        if (Off) return;
        Poe2Uniques.Current = Uniques;
        var torment = Uniques.All.First(u => u.Mods.Any(m => m.Stats.Any(s => s.Id == "local_ring_disable_other_ring")));
        int none = Of(Finger);
        Assert.Equal((none, none), (Of(Finger, Unique(torment, Left), Strength(Third)), Of(Finger, Strength(Left), Strength(Right), Unique(torment, Third))));
    }

    [Fact]
    public void A_rings_skill_works_from_the_third_slot()
    {
        if (Off) return;
        Poe2Uniques.Current = Uniques;
        Poe2ModSkills.Current = ModSkills;
        // No unique ring of this build grants a skill; a staff's modifier stands on one.
        uint[] Skills(ushort? node, byte row) => [.. ItemWorldPoe2.World([Item(Plain("Ring"), [Mod("UniqueKulemakHisVileIntrusion_1")]) with { InventoryId = Inventory(row) }], node: node).PlayerSkills.Select(k => k.Id)];
        // The client's code of the row (0x1422b8493): 0x10, after the other rings' 0xe and 0xf.
        Assert.Contains(0x80000000 | 0xeu << 22, Skills(null, Left));
        Assert.Contains(0x80000000 | 0x10u << 22, Skills(Finger, Third));
        Assert.DoesNotContain(0x80000000 | 0x10u << 22, Skills(null, Third));
    }

    [Fact]
    public void The_character_screen_leaves_it_out() =>
        Assert.Empty(Off ? [] : Poe2Equipment.Preview([Strength(Third)], Types.Values.DistinctBy(t => t.Hash).ToDictionary(t => t.Hash)));
}
