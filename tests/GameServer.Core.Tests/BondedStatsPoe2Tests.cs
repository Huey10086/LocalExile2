using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The bonded modifiers of runes and idols, which only the Shaman's Wisdom of the Maji gives, and the stats that raise
/// what is socketed (Poe2ItemProperties.Stats).</summary>
[Collection(SharedState.Name)]
public class BondedStatsPoe2Tests : SharedState
{
    static Poe2Items.ItemType Named(string name) => ItemWorldPoe2.Types.Values.Single(t => t.Name == name);

    // A body armour with this in its socket and at most one mod of a unique. The item needs that unique's name to keep it.
    static InstanceSessionPoe2 Worn(Poe2Items.ItemType socketed, bool maji, params SavedMod[] mods)
    {
        uint? word = mods is [var mod] ? ItemWorldPoe2.Uniques.All.First(u => u.Mods.Any(m => m.Hash == mod.Hash)).Word : null;
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Body Armour"), mods, unique: word is not null, word: word, sockets: [socketed.Hash]) with
            { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) }], node: maji ? ItemWorldPoe2.WisdomOfTheMaji : null);
        Assert.Equal(mods.Length, s.Worn[Poe2Equipment.BodyArmourRow].Single().Item.Mods.Count);
        return s;
    }

    static int Fire(InstanceSessionPoe2 s) => s.PlayerResistance(Poe2DamageType.Fire, 0);

    [Fact]
    public void The_notable_has_the_stat()
    {
        if (!ItemWorldPoe2.Ready) return;
        Assert.Equal([Poe2ItemProperties.GainsBonded], PresetWorldPoe2.Passives.ModifiersOf([ItemWorldPoe2.WisdomOfTheMaji]).Select(m => m.Id));
    }

    // In an armour the Desert Rune's own is fire resistance, its bonded 20 life and 20 mana.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 2)]
    public void A_runes_bonded_stats_count_with_the_notable_only_and_with_the_runes_effect(int effect, int times)
    {
        if (!ItemWorldPoe2.Ready) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var rune = Named("Lesser Desert Rune");
        var armour = rune.Socketable!.Effects.Single(e => e.Category == "Armour");
        Assert.Equal([new Poe2Items.SocketableStat("base_maximum_life", 20), new("base_maximum_mana", 20)], armour.Bonded!);
        SavedMod[] mods = effect == 0 ? [] : [ItemWorldPoe2.With(("local_rune_effect_+%", effect))];
        var (without, with) = (Worn(rune, false, mods), Worn(rune, true, mods));
        Assert.Equal(20 * times, with.Sheet.MaximumLife - without.Sheet.MaximumLife);
        Assert.Equal(20 * times, with.Sheet.MaximumMana - without.Sheet.MaximumMana);
        Assert.Equal(Fire(without), Fire(with));
    }

    [Fact]
    public void Each_kinds_effect_raises_its_own_kind()
    {
        if (!ItemWorldPoe2.Ready) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var rune = Named("Lesser Desert Rune");
        int own = rune.Socketable!.Effects.Single(e => e.Category == "Armour").Stats.Single().Value;
        SavedMod runes = ItemWorldPoe2.With(("local_rune_effect_+%", 100)), cores = ItemWorldPoe2.With(("local_soul_core_effect_+%", 300));
        int plain = Fire(Worn(rune, false));
        Assert.Equal(plain + own, Fire(Worn(rune, false, runes)));
        Assert.Equal(plain, Fire(Worn(rune, false, cores)));

        // The first soul core that gives an armour a scaled stat of the player.
        static Poe2Items.SocketableStat? Given(Poe2Items.ItemType t) => Poe2ItemProperties.SocketedStats(t, ItemWorldPoe2.Plain("Body Armour")) is [{ Fixed: false } only]
            && !only.Id.StartsWith("local_", StringComparison.Ordinal) ? only : null;
        var core = ItemWorldPoe2.Types.Values.Where(t => t.Socketable is { Type: "SoulCore" }).OrderBy(t => t.Row).First(t => Given(t) is not null);
        var stat = Given(core)!;
        int Bag(params SavedMod[] mods) => Worn(core, false, mods).PlayerStatBag().GetValueOrDefault(stat.Id);
        Assert.Equal((stat.Value, stat.Value, stat.Value * 4), (Bag(), Bag(runes), Bag(cores)));
    }
}
