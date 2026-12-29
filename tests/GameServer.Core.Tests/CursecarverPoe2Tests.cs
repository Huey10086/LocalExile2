using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

[Collection(SharedState.Name)]
public class CursecarverPoe2Tests : SharedState
{
    static bool Ready => Poe2Build.Is101 && PresetWorldPoe2.Ready && ItemWorldPoe2.Ready;

    public CursecarverPoe2Tests()
    {
        if (!Ready) return;
        (Poe2Uniques.Current, Poe2ModSkills.Current, Poe2UniqueJewels.Current) =
            (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills, Poe2UniqueJewels.Load(PresetWorldPoe2.Table("unique-jewels.json")));
    }

    [Fact]
    public void New_wands_roll_one_of_five_curses_and_preserve_it_after_restore()
    {
        if (!Ready) return;
        var table = ItemWorldPoe2.Uniques;
        var u = table.ByName("Cursecarver")!;
        var group = Assert.Single(Poe2UniqueJewels.Current.RollsOf(u.Name));
        Assert.Equal((1, 1, 5), (group.Min, group.Max, group.Mods.Count));
        var seen = new HashSet<ushort>();
        var rng = new Random(4462);
        for (int n = 0; n < 100; n++)
        {
            var wand = table.Create(u, ItemWorldPoe2.Types, rng, 90, identified: false)!;
            var rolled = Assert.Single(wand.Mods, m => Poe2UniqueJewels.Current.Rolls(u.Name, m));
            Assert.Equal(4, Assert.Single(rolled.Values));
            seen.Add(rolled.Hash);
            var restored = table.Restore(wand, u.Word!.Value, wand.Mods, true)!;
            var saved = Assert.Single(restored.Mods, m => Poe2UniqueJewels.Current.Rolls(u.Name, m));
            Assert.Equal(rolled.Hash, saved.Hash);
            Assert.Equal(4, Assert.Single(saved.Values));
        }
        Assert.Equal(5, seen.Count);
        // A wand saved by the old table did not have this roll. Loading cannot reroll it.
        var old = table.Create(u, ItemWorldPoe2.Types, rng, 90)!;
        var legacy = old.Mods.Where(m => !Poe2UniqueJewels.Current.Rolls(u.Name, m)).ToList();
        Assert.Equal(legacy, table.Restore(old, u.Word!.Value, legacy, true)!.Mods);
    }

    [Theory]
    [InlineData(34344, "ElementalWeaknessPlayer", "elemental_weakness_gem_level_+", 21515u)]
    [InlineData(45088, "VulnerabilityPlayer", "vulnerability_gem_level_+", 21516u)]
    [InlineData(42691, "DespairPlayer", "despair_gem_level_+", 21517u)]
    [InlineData(29537, "EnfeeblePlayer", "enfeeble_gem_level_+", 21518u)]
    [InlineData(56274, "TemporalChainsPlayer", "temporal_chains_gem_level_+", 21519u)]
    public void Only_the_named_curse_gains_four_levels_while_equipped(int hash, string effect, string stat, uint key)
    {
        if (!Ready) return;
        var u = ItemWorldPoe2.Uniques.ByName("Cursecarver")!;
        var type = ItemWorldPoe2.Types[u.Base];
        var row = ItemWorldPoe2.RowOf(type);
        var wand = ItemWorldPoe2.Item(type, [.. u.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)])),
            new SavedMod((ushort)hash, [4])], unique: true, word: u.Word) with { InventoryId = ItemWorldPoe2.Inventory(row) };
        var skills = new[] { effect, effect == "DespairPlayer" ? "EnfeeblePlayer" : "DespairPlayer", "SparkPlayer" };
        var gems = skills.Select((e, slot) => new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == e).Hash, 12, (byte)slot)).ToArray();
        var s = ItemWorldPoe2.World([wand], CharacterClass.Witch, gems: gems);
        Assert.Equal(key, Poe2GemLevelStats.Of(PresetWorldPoe2.Gems.ClientTables).Key(stat));
        Assert.Equal(16, s.GemLevelInUse(0));
        Assert.Equal(12, s.GemLevelInUse(1));
        Assert.Equal(12, s.GemLevelInUse(2));
        ItemWorldPoe2.TakeOff(s, row, 1);
        Assert.Equal(12, s.GemLevelInUse(0));
        Assert.Equal(12, s.GemLevelInUse(1));
    }
}
