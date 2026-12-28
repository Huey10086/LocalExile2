using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The strongboxes' guards as the Gateway makes them (Program.Poe2StrongboxGuards), on the generated tables; without
/// them the test checks nothing.</summary>
public sealed class StrongboxGuardsPoe2Tests
{
    [Fact]
    public void Every_member_of_every_group_is_made_and_written_with_its_skills()
    {
        if (!File.Exists(Poe2Strongboxes.DefaultPath) || !File.Exists(Poe2Strongboxes.PacksPath) || !File.Exists(Poe2Strongboxes.VarietiesPath)) return;
        var varieties = Poe2Monsters.Load(Poe2Strongboxes.VarietiesPath);
        var table = Poe2Strongboxes.WithWorking(Poe2Strongboxes.Load(), id => varieties.GetValueOrDefault(id) is { } v
            && MonsterObjectPoe2.CanSerialize(v.Components) && (v.AttackEffect >= 0 || v.Ranged is not null));
        var (levels, mods, kits) = (Poe2Monsters.LoadLevels(), Poe2MonsterRarity.Load(), Poe2MonsterSkills.Load());
        var random = new Random(1);
        var groups = new HashSet<string>();
        var kinds = new HashSet<string>();
        for (int n = 0; n < 400; n++)
        {
            byte level = (byte)random.Next(10, 85);
            var box = Poe2Strongboxes.Roll(table, level, [1, 1, 1, 0], (200, 200), 0, random)!;
            groups.Add(box.Group);
            var notes = new List<string>();
            var guards = Program.Poe2StrongboxGuards([box], varieties, level, levels, mods, (_, _) => true, random, notes);
            Assert.Empty(notes);
            Assert.Equal(box.Drawn.Sum(p => p.Members.Count), guards.Count);
            Assert.Equal(guards.Count, guards.Select(g => (g.Object.GridX, g.Object.GridY)).Distinct().Count());
            Assert.Equal(Enumerable.Range(0, guards.Count), guards.Select(g => g.StrongboxGuard!.Value.Number));
            for (int p = 0; p < box.Drawn.Count; p++)
            {
                var pack = guards.Where(g => g.StrongboxGuard!.Value.Pack == p).ToList();
                if (box.Drawn[p].Rarity == MonsterRarity.Magic) Assert.All(pack, g => Assert.Equal(MonsterRarity.Magic, g.Object.Rarity));
                if (box.Drawn[p].Rarity == MonsterRarity.Rare) Assert.Single(pack, g => g.Object.Rarity == MonsterRarity.Rare);
            }
            foreach (var g in guards)
            {
                Assert.True(g.Dormant);
                Assert.NotEmpty((kits.Equip(g) ?? g).Object.Blob());
                if (kits.Equip(g) is not null) kinds.Add(g.VarietyId);
            }
        }
        Assert.Equal(table.Groups.Count, groups.Count);
        // Nearly all have a skill set of their own (monster_skills.py run after the varieties were written).
        Assert.True(kinds.Count > 100, $"{kinds.Count} varieties with skill sets");
    }
}
