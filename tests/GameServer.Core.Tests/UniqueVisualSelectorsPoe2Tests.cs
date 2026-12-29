using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class UniqueVisualSelectorsPoe2Tests : SharedState
{
    [Theory]
    [InlineData("Adonia's Ego", 0x56e4, 22245u, 1)]
    [InlineData("Adonia's Ego", 0x56e5, 22246u, 1)]
    [InlineData("Bluetongue", 0x69ab, 27055u, 1)]
    [InlineData("Twisted Empyrean", 0x6405, 25609u, 1)]
    [InlineData("Sylvan's Effigy", 0x620a, 25101u, 1)]
    [InlineData("Ancestral Arbalest", 0x6bf6, 27642u, 10)]
    [InlineData("Decree of Flight", 0x4ce2, 19684u, 1)]
    [InlineData("Decree of Flight", 0x64f1, 25845u, 100)]
    [InlineData("Fidelio", 0x7250, 29269u, 1)]
    [InlineData("Blackflame", 0x301e, 12319u, 1)]
    [InlineData("Nocturne", 0x55b5, 21944u, 2)]
    [InlineData("Calgyra's Arc", 0x55b5, 21944u, 1)]
    [InlineData("The Master's Reach", 0x6a48, 27212u, 1)]
    [InlineData("Rathpith Globe", 0x5562, 21861u, 1)]
    [InlineData("Vile Communion", 0x4cf3, 19701u, 1)]
    public void A_real_item_sets_its_visual_selector_and_taking_it_off_clears_it(string name, int key100, uint key101, int value)
    {
        if (!Poe2Build.Is100 || !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready) return;
        var key = Poe2Build.Stat((uint)key100);
        if (Poe2Build.Is101) Assert.Equal(key101, key);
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
