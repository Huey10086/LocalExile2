using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the worn items do together: the sheet's keystone rules from an item, two sources of one stat, both rings, the
/// weapon sets, and requirements that are no longer met.</summary>
[Collection(SharedState.Name)]
public class ItemStatRulesPoe2Tests : SharedState
{
    static SavedItem Worn(string name, string className, params SavedMod[] mods)
    {
        var type = name.Length > 0 ? ItemWorldPoe2.Base(name) : ItemWorldPoe2.Plain(className);
        return ItemWorldPoe2.Item(type, mods) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    static SavedMod Of(string stat, int value) => ItemWorldPoe2.With((stat, value));

    [Fact]
    public void A_keystone_on_an_item_changes_the_sheet()
    {
        if (!ItemWorldPoe2.Ready) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        SavedItem ring = Worn("", "Amulet", Of("base_maximum_energy_shield", 40));
        var plain = ItemWorldPoe2.World([ring]);
        // Eldritch Battery "Converts all Energy Shield to Mana".
        var battery = ItemWorldPoe2.World([ring, Unique("Visage of Ayah", "keystone_eldritch_battery")]);
        Assert.Equal(40, plain.Sheet.MaximumEnergyShield);
        Assert.Equal(0, battery.Sheet.MaximumEnergyShield);
        int helmet = ItemWorldPoe2.World([ring, Unique("Visage of Ayah")]).Sheet.MaximumEnergyShield;
        Assert.Equal(plain.Sheet.MaximumMana + helmet, battery.Sheet.MaximumMana);
        // Giant's Blood "Inherent Life granted by Strength is halved".
        var giant = ItemWorldPoe2.World([Unique("Treefingers", "keystone_giants_blood")]);
        Assert.Equal(ItemWorldPoe2.World([]).Sheet.MaximumLife - giant.Sheet.Strength, giant.Sheet.MaximumLife);
    }

    // A unique with only the mod of the stat, so that nothing else of it changes what is measured.
    static SavedItem Unique(string name, string? stat = null)
    {
        var unique = ItemWorldPoe2.Uniques.ByName(name)!;
        var type = ItemWorldPoe2.Types[unique.Base];
        var mods = unique.Mods.Where(m => m.Stats.Any(s => s.Id == stat)).Take(1).Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)])).ToList();
        return ItemWorldPoe2.Item(type, mods, unique: true, word: unique.Word ?? 0) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    [Fact]
    public void Two_sources_add_up_and_both_rings_count()
    {
        if (!ItemWorldPoe2.Ready) return;
        var ring = ItemWorldPoe2.Plain("Ring");
        SavedItem In(byte row, string stat, int value) => ItemWorldPoe2.Item(ring, [Of(stat, value)]) with { InventoryId = ItemWorldPoe2.Inventory(row) };
        int life = ItemWorldPoe2.World([]).Sheet.MaximumLife;
        Assert.Equal(life + 30, ItemWorldPoe2.World([In(Poe2Equipment.Ring1Row, "base_maximum_life", 30)]).Sheet.MaximumLife);
        Assert.Equal(life + 50, ItemWorldPoe2.World([In(Poe2Equipment.Ring1Row, "base_maximum_life", 30), In(Poe2Equipment.Ring2Row, "base_maximum_life", 20)]).Sheet.MaximumLife);
    }

    [Fact]
    public void Only_the_weapon_set_in_use_counts()
    {
        if (!ItemWorldPoe2.Ready) return;
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        SavedItem In(byte row, int value) => ItemWorldPoe2.Item(mace, [Of("additional_strength", value)]) with { InventoryId = ItemWorldPoe2.Inventory(row) };
        int strength = ItemWorldPoe2.World([]).Sheet.Strength;
        Assert.Equal(strength + 10, ItemWorldPoe2.World([In(Poe2Equipment.Weapon1Row, 10), In(Poe2Equipment.Weapon2Row, 25)]).Sheet.Strength);
    }

    [Fact]
    public void An_item_whose_requirements_are_no_longer_met_gives_nothing()
    {
        if (!ItemWorldPoe2.Ready) return;
        int strength = Poe2Classes.Of(CharacterClass.Warrior).Strength;
        var body = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == "Body Armour" && Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components)
            && Poe2ItemProperties.Requirements(Poe2Items.Create(t), t, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques) is { Dexterity: 0, Intelligence: 0 } r && r.Strength > strength + 5)
            .MinBy(t => Poe2ItemProperties.Requirements(Poe2Items.Create(t), t, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques).Strength)!;
        int missing = Poe2ItemProperties.Requirements(Poe2Items.Create(body), body, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques).Strength - strength;
        SavedItem amulet = Worn("", "Amulet", Of("additional_strength", missing)), armour = ItemWorldPoe2.Item(body, [Of("base_maximum_life", 30)]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) };
        var s = ItemWorldPoe2.World([amulet, armour], requirements: true);
        int Armour() => s.Sheet.Stats.Where(x => x.Key == Poe2CharacterStats.Armour).Sum(x => x.Value);
        int life = s.Sheet.MaximumLife;
        Assert.Equal(body.Armour!.Armour, Armour());
        Assert.Equal(30, s.CombatStats(1).GetValueOrDefault("base_maximum_life"));

        ItemWorldPoe2.TakeOff(s, Poe2Equipment.AmuletRow, 1);
        Assert.Equal(0, Armour());
        Assert.Equal(0, s.CombatStats(1).GetValueOrDefault("base_maximum_life"));
        Assert.Equal(life - 30 - 2 * missing, s.Sheet.MaximumLife);

        Assert.True(ItemWorldPoe2.PutOn(s, amulet.TypeHash, Poe2Equipment.AmuletRow, 2));
        Assert.Equal(body.Armour.Armour, Armour());
        Assert.Equal(life, s.Sheet.MaximumLife);
    }
}
