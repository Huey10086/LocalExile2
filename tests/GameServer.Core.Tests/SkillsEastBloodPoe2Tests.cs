using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Blood Rage (InstanceSessionPoe2.BloodRage.cs) and Bloodhound's Mark (InstanceSessionPoe2.BloodhoundsMark.cs) at their first and last level.</summary>
public class SkillsEastBloodPoe2Tests
{
    const string Rage = "BloodRagePlayer", Mark = "BloodhoundsMarkPlayer", Explosion = "BloodhoundsMarkExplosionPlayer";

    static int Charged(int level, int seed, int rage)
    {
        var s = InFight(Rage, level, seed, Still(300, 200));
        if (rage > 0) s.GainRageNow(rage, 0.95);
        Use(s, 1, 2);
        Assert.Equal(0, s.CurrentRage);
        return s.Charges(ChargeTypePoe2.Frenzy, 2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Blood_Rage_turns_all_Rage_into_Frenzy_Charges_by_a_surpassing_chance(int level)
    {
        if (!Ready) return;
        int each = Data(Rage, level, 0, "blood_rage_surpassing_chance_%_to_gain_frenzy_charge_per_rage_consumed");
        Assert.Equal(0, Charged(level, 1, 0));
        Assert.All(Enumerable.Range(1, 10), seed => Assert.Equal(1, Charged(level, seed, 100 / each)));
        var many = Enumerable.Range(1, 60).Select(seed => Charged(level, seed, 30)).ToList();
        Assert.All(many, n => Assert.InRange(n, 30 * each / 100, 30 * each / 100 + 1));
        Assert.InRange(many.Average(), 30 * each / 100.0 - 0.2, 30 * each / 100.0 + 0.2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Blood_Rage_waits_for_its_cooldown_and_a_use_without_Rage_does_not_start_it(int level)
    {
        if (!Ready) return;
        double wait = Gem(Rage).At(level)!.Combat!.CooldownMs / 1000.0;
        var s = InFight(Rage, level, 1, Still(300, 200));
        Use(s, 1, 2);
        s.GainRageNow(20, 2);
        Use(s, 2.05, 3);
        Assert.Equal(0, s.CurrentRage);
        s.GainRageNow(20, wait + 1.5);
        Use(s, wait + 1.6, wait + 1.9);
        Assert.NotEqual(0, s.CurrentRage);
        s.GainRageNow(20, wait + 2.1);
        // The cooldown runs from the contact of the use at 2.05 (player-clips.json: 310 ms into the clip of 750, the same share of the shorter ones).
        var (_, start, seconds) = s.LastPlayerAction!.Value;
        Assert.Equal(2.05, start, 3);
        Use(s, start + seconds * 310 / 750 + wait + 0.02, wait + 3);
        Assert.Equal(0, s.CurrentRage);
    }

    static double Threshold(InstanceSessionPoe2 s) => (double)Call(s, "MonsterStunThreshold", 0)!;

    // The first monster marked, and bleeding for a share of its threshold a second.
    static InstanceSessionPoe2 Hunted(int level, int seed, double share, double seconds, params (int X, int Y)[] others)
    {
        var s = InFight(Mark, level, seed, [Still(220, 200), .. others.Select(o => Still(o.X, o.Y))]);
        Use(s, 1, 1.6, target: 0);
        Assert.Contains(Mark, s.MonsterDebuffs(0, 1.6));
        if (seconds > 0) Call(s, "SpellAddDot", 0, "bleeding", Threshold(s) * share, 1.6 + seconds, 1.6);
        return s;
    }

    static List<Loss> Watch(InstanceSessionPoe2 s, double from, double until, int monsters)
    {
        var lost = new List<Loss>();
        var life = Enumerable.Range(0, monsters).Select(i => (int)s.MonsterLife(i)).ToArray();
        for (double t = from; t <= until; t += 0.02)
        {
            s.Tick(t);
            for (int i = 0; i < monsters; i++)
            {
                int left = (int)s.MonsterLife(i);
                if (left < life[i]) lost.Add(new(t, i, life[i] - left));
                life[i] = left;
            }
        }
        return lost;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Blood_Loss_builds_up_three_times_itself_and_the_Heavy_Stun_explodes_the_blood(int level)
    {
        if (!Ready) return;
        double times = Data(Mark, level, 0, "hunters_mark_%_of_phys_damage_over_time_as_build_up") / 100.0;
        double radius = InstanceSessionPoe2.AreaCells(BoltData(Explosion, level, 0, "active_skill_base_area_of_effect_radius"));
        // Within the largest explosion only, and beyond it.
        var s = Hunted(level, 1, 0.1, 20, (220, 200 + (int)(radius * 1.25)), (220, 200 + (int)(radius * Math.Sqrt(2)) + 9));
        Watch(s, 1.62, 3.6, 3);
        // The damage over time comes in whole steps, so by the Blood Loss there is.
        double built = s.MonsterBloodLoss(0) * times / Threshold(s);
        Assert.InRange(built, 0.1 * times * 1.7, 0.1 * times * 2.05);
        Assert.Equal(built, s.MonsterBloodStun(0), 6);
        Assert.Equal(built, s.MonsterStunShare(0), 6);
        Assert.Contains(Mark, s.MonsterDebuffs(0, 3.6));
        var lost = Watch(s, 3.62, 6, 3);
        Assert.DoesNotContain(Mark, s.MonsterDebuffs(0, 6));
        Assert.True(s.MonsterHeavyStunned(0, 5.2));
        // At the first of the quarter seconds the bleeding comes in that has the whole threshold.
        double full = 1.6 + Math.Ceiling(1 / (0.1 * times) / InstanceSessionPoe2.DotTickSeconds) * InstanceSessionPoe2.DotTickSeconds;
        Assert.InRange(Assert.Single(lost, l => l.Monster == 1).At, full - 0.03, full + 0.06);
        Assert.DoesNotContain(lost, l => l.Monster == 2);

        var other = InFight(Mark, level, 1, Still(220, 200));
        Call(other, "SpellAddDot", 0, "bleeding", Threshold(other) * 0.1, 20.0, 1.6);
        Watch(other, 1.62, 3.6, 1);
        Assert.Equal(0, other.MonsterStunShare(0));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_explosion_has_its_levels_damage_and_up_to_100_percent_more_of_it_and_of_its_area()
    {
        if (!Ready) return;
        double Burst(int level, int seed, double share)
        {
            double radius = InstanceSessionPoe2.AreaCells(BoltData(Explosion, level, 0, "active_skill_base_area_of_effect_radius"));
            var s = Hunted(level, seed, share, 20, (220, 200 + (int)radius - 3), (220, 200 + (int)(radius * 1.4)));
            Watch(s, 1.62, 2.6, 3);
            SetLife(s, 0, 1);
            var lost = Watch(s, 2.62, 3.4, 3);
            Assert.DoesNotContain(lost, l => l.Monster == 2);   // the area of a small build-up
            return lost.Where(l => l.Monster == 1).Sum(l => l.Life);
        }
        double Own(int level)
        {
            var set = PresetWorldPoe2.Gems.Triggered(Explosion)!.At(level)!.Combat!.Sets![0];
            var (min, max) = set.Weapon!["physical"];
            return (min + max) / 2.0 * (1 + set.Multiplier / 10_000.0);
        }
        Assert.InRange(Mean(k => Burst(20, k, 0.1)) / Mean(k => Burst(1, k, 0.1)), Own(20) / Own(1) * 0.93, Own(20) / Own(1) * 1.07);
        double little = Mean(k => Burst(20, k, 0.05)), more = Mean(k => Burst(20, k, 0.15));   // 15 and 45 % of the threshold
        Assert.InRange(more / little, 1.45 / 1.15 * 0.93, 1.45 / 1.15 * 1.07);
        Assert.Equal(0, Burst(20, 1, 0.01));   // 3 %: under the 5 % a kill needs
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_mark_lasts_eight_seconds_that_do_not_pass_while_the_target_bleeds(int level)
    {
        if (!Ready) return;
        double seconds = Data(Mark, level, 0, "base_skill_effect_duration") / 1000.0;
        var plain = Hunted(level, 1, 0, 0);
        double end = Enumerable.Range(0, 2000).Select(k => 1.6 + k * 0.01).First(t => { plain.Tick(t); return !plain.MonsterDebuffs(0, t).Contains(Mark); });
        Assert.InRange(end, 1 + seconds - 0.1, 1 + seconds + 0.6);
        var bled = Hunted(level, 1, 0.0001, 5);
        double later = Enumerable.Range(0, 2000).Select(k => 1.6 + k * 0.01).First(t => { bled.Tick(t); return !bled.MonsterDebuffs(0, t).Contains(Mark); });
        Assert.InRange(later - end, 4.9, 5.1);
    }
}
