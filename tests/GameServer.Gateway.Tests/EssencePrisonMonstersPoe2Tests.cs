using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The essence prisons' monsters as the Gateway makes them (Program.Poe2PrisonMonsters), from each area's own packs, on
/// the generated tables; without them the test checks nothing.</summary>
public sealed class EssencePrisonMonstersPoe2Tests
{
    [Fact]
    public void Every_area_with_packs_gives_a_prison_one_rare_monster()
    {
        if (!File.Exists(Poe2EssencePrisons.DefaultPath) || !File.Exists(Poe2MonsterPacks.DefaultPath)) return;
        var (table, packs, varieties) = (Poe2EssencePrisons.Load(), Poe2MonsterPacks.Load(), Poe2Monsters.Load());
        var (levels, mods) = (Poe2Monsters.LoadLevels(), Poe2MonsterRarity.Load());
        var random = new Random(1);
        int areas = 0;
        foreach (string area in table.Areas.Keys.Where(packs.ContainsKey))
        {
            areas++;
            var notes = new List<string>();
            var prison = new Poe2EssencePrisons.Placed(3, Poe2EssencePrisons.ObjectPath, 200, 200, [table.Essences[0]]);
            var made = Program.Poe2PrisonMonsters([prison], packs[area], varieties, 20, levels, mods, (_, _) => true, random, notes);
            Assert.True(made.Count > 0, $"{area}: {string.Join("; ", notes)}");
            Assert.All(made, m => Assert.True(m.Dormant && m.EssencePrison == 3, area));
            Assert.True(made.Count(m => m.Rolled?.Rarity == MonsterRarity.Rare) == 1, $"{area}: {string.Join(", ", made.Select(m => m.VarietyId + " " + m.Rolled?.Rarity))}");
            // Each of the others in a small crystal of its own, 14 to 30 cells away (recorded 28 Dec, 1.0.1, once: six).
            var small = Assert.Single(Program.Poe2PrisonsWith([prison], made)).Small;
            Assert.Equal(made.Count - 1, small.Count);
            Assert.InRange(small.Count, 0, 6);
            Assert.All(small, c => Assert.InRange(Math.Sqrt(Math.Pow(c.X - 200, 2) + Math.Pow(c.Y - 200, 2)), 13, 31));
        }
        Assert.True(areas > 0);
        var none = new List<string>();
        Assert.Empty(Program.Poe2PrisonMonsters([new(0, Poe2EssencePrisons.ObjectPath, 200, 200, [table.Essences[0]])], [], varieties, 20, levels, mods, (_, _) => true, random, none));
        Assert.Single(none);
    }
}
