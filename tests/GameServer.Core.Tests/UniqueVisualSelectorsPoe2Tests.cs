using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class UniqueVisualSelectorsPoe2Tests : SharedState
{
    [Theory]
    [InlineData("Adonia's Ego", 22245u, 1)]
    [InlineData("Adonia's Ego", 22246u, 1)]
    [InlineData("Bluetongue", 27055u, 1)]
    [InlineData("Twisted Empyrean", 25609u, 1)]
    [InlineData("Sylvan's Effigy", 25101u, 1)]
    [InlineData("Ancestral Arbalest", 27642u, 10)]
    [InlineData("Decree of Flight", 19684u, 1)]
    [InlineData("Decree of Flight", 25845u, 100)]
    [InlineData("Fidelio", 29269u, 1)]
    [InlineData("Blackflame", 12319u, 1)]
    [InlineData("Nocturne", 21944u, 2)]
    [InlineData("Calgyra's Arc", 21944u, 1)]
    [InlineData("The Master's Reach", 27212u, 1)]
    [InlineData("Rathpith Globe", 21861u, 1)]
    [InlineData("Vile Communion", 19701u, 1)]
    public void A_real_item_sets_its_visual_selector_and_taking_it_off_clears_it(string name, uint key, int value)
    {
        if (!PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready) return;
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var u = ItemWorldPoe2.Uniques.ByName(name)!;
        var type = ItemWorldPoe2.Types[u.Base];
        var row = ItemWorldPoe2.RowOf(type);
        var mods = u.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]));
        var item = ItemWorldPoe2.Item(type, mods, unique: true, word: u.Word)
            with { InventoryId = ItemWorldPoe2.Inventory(row), ItemLevel = 90 };
        var s = ItemWorldPoe2.World([item], CharacterClass.Witch);
        int Shown() => ((PlayerObjectPoe2)SkillsEastWorldPoe2.Field(s, "_player")!).Stats!.SingleOrDefault(x => x.Key == key).Value;
        Assert.Equal(value, Shown());
        ItemWorldPoe2.TakeOff(s, row, 1);
        Assert.Equal(0, Shown());
    }
}
