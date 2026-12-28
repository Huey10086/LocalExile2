using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Toxic Domain (InstanceSessionPoe2.ToxicDomain.cs) at its first and last level.</summary>
public class SkillsEastToxicDomainPoe2Tests
{
    const string Domain = "ToxicDomainPlayer", Pustule = "ToxicDomainPustulePlayer", Arrow = "ElectrocutingArrowPlayer", Growth = "ToxicGrowthPlayer";
    const uint Bow = Poe2StartingSkills.WeaponAttackId;

    // An archer with the domain planted at 1 (or not), and a second bow gem.
    static InstanceSessionPoe2 Archer(int level, int seed, bool planted, params Poe2Monster[] monsters)
    {
        var s = InFight([Arrow, Domain, Growth], level, seed, monsters);
        s.CombatRules = true;
        if (planted)
        {
            Use(s, 1, 2.2, skill: InstanceGemsPoe2.GemSkillId(1));
            Assert.True(s.InToxicBloom);
        }
        return s;
    }

    static void To(InstanceSessionPoe2 s, double until, double from) { for (double t = from; t < until; t += 0.02) s.Tick(t); }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_bloom_stays_its_time_and_gives_life_for_dearer_skills(int level)
    {
        if (!Ready) return;
        var far = Still(320, 200);
        int minute = Data(Domain, level, 0, "toxic_domain_healing_per_minute_+"), dearer = Data(Domain, level, 0, "toxic_domain_mana_cost_+%");
        double Regenerated(bool planted)
        {
            var s = Archer(level, 1, planted, far);
            typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(s, 1);
            To(s, 7.2, 2.2);
            return s.PlayerLife - 1;
        }
        Assert.InRange(Regenerated(true) - Regenerated(false), minute / 60.0 * 5 - 2, minute / 60.0 * 5 + 2);

        int Spent(bool planted)
        {
            var s = Archer(level, 1, planted, far);
            s.Arrange("mana", 2.2, "off");
            int before = s.PlayerMana;
            Assert.True((bool)WornStats.Call(s, "SpendPools", InstanceGemsPoe2.GemSkillId(0), null)!);
            return before - s.PlayerMana;
        }
        int plain = Spent(false);
        Assert.True(plain > 0);
        Assert.InRange(Spent(true), plain * (100 + dearer) / 100 - 1, plain * (100 + dearer) / 100 + 1);

        var gone = Archer(level, 1, true, far);
        double end = Enumerable.Range(0, 2000).Select(k => 2.2 + k * 0.01).First(t => { gone.Tick(t); return !gone.InToxicBloom; });
        Assert.InRange(end, 1 + Data(Domain, level, 0, "base_skill_effect_duration") / 1000.0, 2.2 + Data(Domain, level, 0, "base_skill_effect_duration") / 1000.0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_projectile_attack_attaches_one_pustule_to_each_enemy_that_bursts_and_poisons(int level)
    {
        if (!Ready) return;
        double radius = InstanceSessionPoe2.AreaCells(BoltData(Pustule, level, 0, "active_skill_base_area_of_effect_radius"));
        // Beside the enemy struck, and beyond the largest burst.
        Poe2Monster[] all = [Still(230, 200), Still(230, 200 + (int)radius - 2), Still(230, 200 + (int)(radius + InstanceSessionPoe2.AreaCells(BoltData(Pustule, level, 0, "toxic_pustule_max_additional_burst_base_radius_+"))) + 9)];
        var without = Archer(level, 1, false, all);
        Use(without, 2.3, 3.3, target: 0, skill: Bow);
        Assert.Empty(without.Pustules);

        var s = Archer(level, 1, true, all);
        Assert.NotEmpty(Use(s, 2.3, 3.3, target: 0, monsters: 1, skill: Bow));
        var one = Assert.Single(s.Pustules);
        Assert.Equal((s.MonsterCell(0, 3.3).X, s.MonsterCell(0, 3.3).Y), one.Cell);
        Use(s, 3.4, 4.4, target: 0, skill: Bow);
        Assert.Single(s.Pustules);
        // Outside the bloom's time it still bursts, by itself within its 15 seconds.
        double most = 2.3 + BoltData(Pustule, level, 0, "base_skill_detonation_time") / 1000.0 + 1;
        var lives = Enumerable.Range(0, 3).Select(i => (int)s.MonsterLife(i)).ToArray();
        double burst = Enumerable.Range(0, 2000).Select(k => 4.4 + k * 0.01).First(t => { s.Tick(t); return s.Pustules.Count == 0; });
        Assert.InRange(burst, 5, most);
        To(s, burst + 0.5, burst);
        Assert.True((int)s.MonsterLife(0) < lives[0] && (int)s.MonsterLife(1) < lives[1]);
        Assert.Equal(lives[2], (int)s.MonsterLife(2));
        Assert.Contains(((System.Collections.IList)Field(s, "_spellDots")!).Cast<object>(), d => (int)d.GetType().GetField("Monster")!.GetValue(d)! == 1
            && ((string)d.GetType().GetField("Key")!.GetValue(d)!).StartsWith("poison"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Toxic_Growth_planted_in_the_bloom_is_overgrown(int level)
    {
        if (!Ready) return;
        int minute = Data(Growth, level, 0, "pustules_grow_as_though_taking_X_additional_poison_damage_per_minute_when_overgrown");
        double Stored(bool planted)
        {
            var s = Archer(level, 1, planted, Still(320, 200));
            Use(s, 2.3, 2.31, x: 30, skill: InstanceGemsPoe2.GemSkillId(2));
            double from = Enumerable.Range(0, 400).Select(k => 2.33 + k * 0.01).First(t => { s.Tick(t); return s.Pustules.Count > 0; });
            To(s, from + 1.001, from + 0.01);
            return s.Pustules[0].Stored;
        }
        Assert.Equal(0, Stored(false));
        Assert.InRange(Stored(true), minute / 60.0 * 0.93, minute / 60.0 * 1.05);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_pustule_has_its_levels_share()
    {
        if (!Ready) return;
        double Burst(int level, int seed)
        {
            var s = Archer(level, seed, true, Still(230, 200), Still(230, 207));
            Use(s, 2.3, 3.0, target: 0, skill: Bow);
            int before = (int)s.MonsterLife(1);
            for (double t = 3; t < 20; t += 0.01)
            {
                s.Tick(t);
                if (before - (int)s.MonsterLife(1) is > 0 and var lost) return lost;
            }
            return 0;
        }
        double ratio = BoltShare(Pustule, 20, 0) / BoltShare(Pustule, 1, 0);
        // The poison damage a grown one has taken counts for its burst: both levels' share of it is their own.
        double Grown(int level) => 1 + BoltData(Pustule, level, 0, "toxic_pustule_max_burst_damage_+%_final_from_stored_poison") / 100.0
            * Math.Min(1, BoltData(Pustule, level, 0, "pustules_grow_as_though_taking_X_additional_poison_damage_per_minute_when_overgrown") / 60.0 * 14
                / BoltData(Pustule, level, 0, "toxic_pustule_poison_damage_taken_for_max_damage_and_area_bonus"));
        ratio *= Grown(20) / Grown(1);
        Assert.InRange(Mean(k => Burst(20, k)) / Mean(k => Burst(1, k)), ratio * 0.9, ratio * 1.1);
    }
}
