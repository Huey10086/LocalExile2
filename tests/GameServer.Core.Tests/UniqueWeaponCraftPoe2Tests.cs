using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What unique weapons change in how they are crafted and worn: quality past 20 %, sockets, the hand, the level.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponCraftPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static readonly Lazy<Poe2CraftingData> Data = new(() => Poe2CraftingData.Load(Path.Combine(Path.GetDirectoryName(ItemWorldPoe2.Table("uniques.json"))!, "crafting.json")));
    static Poe2Items.ItemType TypeOf(Item item) => ItemWorldPoe2.Types.Values.First(t => t.Hash == item.TypeHash);
    static Item Unique(string name) => ItemWorldPoe2.Uniques.Create(name, ItemWorldPoe2.Types, new Random(1), 100)!;
    static Poe2Crafting.Context Bench => new(ItemWorldPoe2.Mods, new Random(1))
    { Data = Data.Value, Uniques = ItemWorldPoe2.Uniques, TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id) };

    static int Best(string currency, Item item)
    {
        for (int n = 0; n < 200 && Poe2Crafting.Apply(currency, item, TypeOf(item), Bench) is { } next; n++) item = next.Item!;
        return item.Quality;
    }

    [Fact]
    public void Quality_goes_as_far_as_the_item_says()
    {
        if (Off) return;
        Assert.Equal(40, Best(Poe2Crafting.BlacksmithsWhetstone, Unique("Serle's Grit")));
        var windripper = Unique("Windripper");
        int more = Poe2ItemProperties.Stats(windripper, TypeOf(windripper), ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques).Where(s => s.Id == "local_maximum_quality_+").Sum(s => s.Value);
        Assert.True(more > 0);
        Assert.Equal(20 + more, Best(Poe2Crafting.BlacksmithsWhetstone, windripper));
        Assert.Equal(20, Best(Poe2Crafting.BlacksmithsWhetstone, Unique("Tidebreaker")));
    }

    [Fact]
    public void Serles_grit_comes_with_its_sockets()
    {
        if (Off) return;
        var item = Unique("Serle's Grit");
        int says = TypeOf(item).Implicits!.SelectMany(m => m.Stats).Single(s => s.Id == "local_has_X_sockets").Max;
        Assert.Equal((says, says), (item.Sockets.Count, 3));
        Assert.Empty(Unique("Brutus' Lead Sprinkler").Sockets);
    }

    [Fact]
    public void Only_runes_go_into_runeseekers_call()
    {
        if (Off) return;
        const string Rune = "Metadata/Items/SoulCores/RuneFireLesser", Core = "Metadata/Items/SoulCores/SoulCoreVision";
        bool Takes(Item item, string what) => Poe2Crafting.Apply(what, item, TypeOf(item), Bench) is not null;
        Item Socketed(Item item) => item with { Sockets = [new ItemSocket(Poe2Crafting.AugmentSocketColour)] };
        var own = Socketed(Unique("Runeseeker's Call"));
        Assert.Equal((true, false), (Takes(own, Rune), Takes(own, Core)));
        var other = Socketed(Unique("Lifesprig"));
        Assert.Equal((true, true), (Takes(other, Rune), Takes(other, Core)));
    }

    [Fact]
    public void Echo_of_kalandra_is_for_the_main_hand_at_level_90()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var echo = Unique("Echo of Kalandra");
        Assert.Equal(90, echo.RequiredLevel);
        var type = TypeOf(echo);
        var blade = ItemWorldPoe2.Base("Broadsword");
        bool Wears(Accounts.SavedItem item, byte row, int level)
        {
            // Another sword is in the main hand when the off hand is asked for.
            var s = ItemWorldPoe2.World([item, .. row == Poe2Equipment.Offhand1Row ? [ItemWorldPoe2.Item(blade) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) }] : Array.Empty<Accounts.SavedItem>()], level: level);
            s.BonusPlayerStats["keystone_giants_blood"] = 1;
            Assert.True(s.MainInventory.Any(e => e.Item.TypeHash == item.TypeHash), $"{row} {level}: {string.Join(", ", s.MainInventory.Select(e => e.Item.TypeHash))}; {item}");
            return ItemWorldPoe2.PutOn(s, item.TypeHash, row, 1);
        }
        Accounts.SavedItem Saved(bool own) => ItemWorldPoe2.Item(type, own ? echo.Mods.Where(m => m.Section == ModSection.Explicit).Select(m => new Accounts.SavedMod(m.Hash, m.Values)) : [],
            unique: own, level: own ? echo.RequiredLevel!.Value : 1, word: own ? echo.NameWords[0] : null);
        Assert.Equal((true, false), (Wears(Saved(true), Poe2Equipment.Weapon1Row, 90), Wears(Saved(true), Poe2Equipment.Weapon1Row, 89)));
        Assert.Equal((false, true), (Wears(Saved(true), Poe2Equipment.Offhand1Row, 90), Wears(Saved(false), Poe2Equipment.Offhand1Row, 90)));
    }
}
