using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Dark Effigy: a totem that fires one projectile for each Debuff of chaos damage over time at every enemy near it that has one.</summary>
public class DarkEffigyPoe2Tests
{
    const int Big = 10_000_000;

    // Damage the effigy does to each of three monsters in `seconds`: the first with `debuffs`, the second beside it, the third with one but too far away.
    static (double First, double Beside, double Far, int Projectiles) Fires(int level, int debuffs, double until = 9)
    {
        var s = Fight("DarkEffigyPlayer", level, [Still(260, 200, Big, level: 1), Still(260, 206, Big, level: 1), Still(400, 200, Big, level: 1)], CharacterClass.Witch, []);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        for (int n = 0; n < debuffs; n++) Dot(s, 0, $"test{n}:Chaos");
        Dot(s, 1, "test:Fire");
        Dot(s, 2, "test:Chaos");
        Use(s, 1, until, 30);
        return (Big - s.MonsterLife(0), Big - s.MonsterLife(1), Big - s.MonsterLife(2), 0);

        // One of a tiny amount: it counts, and its damage is under one life.
        static void Dot(InstanceSessionPoe2 s, int i, string key) => SkillsEastWorldPoe2.Call(s, "SpellAddDot", i, key, 0.0001, 100.0, 0.5);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_fires_once_for_each_debuff_of_chaos_damage_over_time(int level)
    {
        if (!Ready) return;
        Assert.Equal((0, 0, 0, 0), Fires(level, 0));
        var one = Fires(level, 1);
        var three = Fires(level, 3);
        var (min, max) = PresetWorldPoe2.Gems.Triggered("DarkEffigyProjectilePlayer")!.At(level)!.Combat!.Sets!.First(x => x.Set == 0).Damage["chaos"];
        // About seven uses of a second each in the totem's eight; the one beside it is within the burst.
        Assert.InRange(one.First, 6 * min * 0.95, 8 * max * 1.6);
        Assert.InRange(one.Beside, 6 * min * 0.95, 8 * max * 1.6);
        // The same uses of the totem, three projectiles each instead of one.
        double mean = (min + max) / 2.0, uses = Math.Round(one.First / mean);
        Assert.InRange(three.First, 3 * (uses - 1) * mean * 0.9, 3 * (uses + 1) * mean * 1.1);
        Assert.Equal(0, one.Far);
    }

    [Fact]
    public void It_lasts_its_eight_seconds_and_only_one_stands()
    {
        if (!Ready) return;
        var s = Fight("DarkEffigyPlayer", 1, [Still(400, 400, Big)], CharacterClass.Witch, []);
        Use(s, 1, 3, 20);
        Use(s, 3, 5, 20);
        Assert.Single(s.MinionsOf(Slot()));
        Run(s, 5, 10.9);
        Assert.Single(s.MinionsOf(Slot()));
        Run(s, 10.9, 12.7);
        Assert.Empty(s.MinionsOf(Slot()));
    }

    [Fact]
    public void Its_spell_has_a_projectile_record_with_its_time()
    {
        if (!Ready) return;
        var s = Fight("DarkEffigyPlayer", 1, [Still(400, 400, Big)], CharacterClass.Witch, []);
        Use(s, 1, 3, 20);
        var totem = ((System.Collections.IList)SkillsEastWorldPoe2.Field(s, "_minions")!)[0]!;
        var skill = Assert.Single(((Poe2Monster)totem.GetType().GetField("Monster")!.GetValue(totem)!).Object.Skills!);
        var stats = skill.SkillStats!.ToDictionary(x => x.Item1, x => x.Item2);
        Assert.Equal(1000, stats[InstanceGemsPoe2.VirtualBaseSpellCastTimeMsStat]);
        Assert.Equal(ActorSkillsPoe2.FirstSkillId, skill.Id);
        Assert.Equal(1, stats[0x1e9]);   // base_is_projectile
    }
}
