using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Nodes that read what is worn: Instruments of Power's halved Focus and Idolatry's Augments.</summary>
public class EquipmentNodesPoe2Tests
{
    static bool Ready => ItemWorldPoe2.Ready;

    static SavedItem On(string type, byte row, IReadOnlyList<uint>? sockets = null, params SavedMod[] mods) =>
        ItemWorldPoe2.Item(ItemWorldPoe2.Plain(type), mods, sockets: sockets) with { InventoryId = ItemWorldPoe2.Inventory(row) };

    static Dictionary<string, int> Wearing(CharacterClass @class, int[] nodes, params SavedItem[] items) =>
        Free(PresetWorldPoe2.WithTree(@class, nodes, 90, items: items)).PlayerStatBag();

    static InstanceSessionPoe2 Free(InstanceSessionPoe2 s)
    {
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        return s;
    }

    [Fact]
    public void Instruments_of_Power_lets_a_staff_go_with_a_focus_of_half_the_bonuses()
    {
        if (!Ready) return;
        int Life(string weapon, params int[] nodes) => Wearing(CharacterClass.Sorceress, nodes, On(weapon, Poe2Equipment.Weapon1Row),
            On("Focus", Poe2Equipment.Offhand1Row, null, ItemWorldPoe2.With(("base_maximum_mana", 100)))).GetValueOrDefault("base_maximum_mana");
        int plain = Life("Wand");
        Assert.True(plain >= 100, $"{plain}");
        Assert.Equal(plain - 50, Life("Wand", 20701));
        Assert.Equal(plain - 50, Life("Staff", 20701));
    }

    [Fact]
    public void Idolatry_counts_the_idols_and_the_other_augments()
    {
        if (!Ready) return;
        uint Augment(bool idol) => PresetWorldPoe2.Items.Values.Where(t => t.Socketable is { } s && (s.Type == "Idol") == idol).OrderBy(t => t.Row).First().Hash;
        uint totem = Augment(true), rune = Augment(false);
        (double Efficiency, int Resistance) Of(uint[] sockets, params int[] nodes)
        {
            var bag = Wearing(CharacterClass.Huntress, nodes, On("Body Armour", Poe2Equipment.BodyArmourRow, sockets));
            return (Poe2PassiveStats.ReservationEfficiency(bag, []), bag.GetValueOrDefault("base_resist_all_elements_%"));
        }
        foreach (var (sockets, idols, others) in new[] { (new[] { totem }, 1, 0), ([totem, totem], 2, 0), ([rune, totem], 1, 1), ([rune, rune], 0, 2) })
        {
            var (plain, with) = (Of(sockets), Of(sockets, 56489));
            Assert.Equal(0.02 * idols, with.Efficiency - plain.Efficiency, 0.0001);
            Assert.Equal(-4 * others, with.Resistance - plain.Resistance);
        }
    }
}
