using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Rage (InstanceSessionPoe2.Rage.cs) against the client's calculators and KeywordPopups Rage.</summary>
public class RagePoe2Tests
{
    static Func<string, int> Stats(params (string, int)[] stats) => id => stats.FirstOrDefault(s => s.Item1 == id).Item2;

    [Fact]
    public void The_client_s_formulas()
    {
        Assert.Equal(30, RagePoe2.Maximum(Stats(), false, false, false));
        var more = Stats(("maximum_rage", 7), ("maximum_rage_+_while_wielding_axe", 5), ("maximum_rage_+_while_shapeshifted", 3), ("keystone_druidic_rage", 1));
        Assert.Equal(74, RagePoe2.Maximum(more, false, false, false));
        Assert.Equal(90, RagePoe2.Maximum(more, true, true, false));
        Assert.Equal(5, RagePoe2.LossPerSecond(Stats()));
        Assert.Equal(2.5, RagePoe2.LossPerSecond(Stats(("rage_decay_speed_+%", -50))));
        Assert.Equal(0, RagePoe2.LossPerSecond(Stats(("no_inherent_rage_loss", 1))));
        Assert.Equal(4, RagePoe2.LossDelaySeconds(Stats()));
        Assert.Equal(6, RagePoe2.LossDelaySeconds(Stats(("rage_loss_delay_ms_+", 2000))));
        Assert.Equal(36, RagePoe2.Effective(Stats(("rage_effect_+%", 20)), 30));
        Assert.Equal(0, RagePoe2.Effective(more, 30));
        Assert.Equal(150, RagePoe2.RegenerationPerMinute(Stats(("base_rage_regeneration_rate_per_minute_%", 500)), 30));
    }

    [Fact]
    public void Rage_stays_for_four_seconds_and_then_goes_by_one_every_fifth_of_a_second()
    {
        if (!Ready) return;
        var s = Fight("EarthquakePlayer", 1, [Still(400, 400)]);
        Run(s, 0.1, 1);
        var gained = s.GainRage(40, 1).ToList();
        Assert.Equal(30, s.CurrentRage);                        // the most there is
        Assert.Contains(gained, m => m.SequenceEqual(InstanceCombatPoe2.LifeUpdate(s.PlayerId, 30, RagePoe2.Pool)));
        Assert.Contains(gained, m => m.SequenceEqual(InstanceCombatPoe2.StatsUpdate(s.PlayerId, [(RagePoe2.CurrentStat, 30)])));
        Run(s, 1, 5.1);
        Assert.Equal(30, s.CurrentRage);
        Run(s, 5.1, 6.1);
        Assert.InRange(s.CurrentRage, 24, 25);
        _ = s.GainRage(1, 6.1).Count();                         // a gain holds the loss off again
        int held = s.CurrentRage;
        Run(s, 6.1, 10);
        Assert.Equal(held, s.CurrentRage);
        Run(s, 10, 17);
        Assert.Equal(0, s.CurrentRage);
    }

    [Fact]
    public void No_rage_goes_while_the_client_is_paused()
    {
        if (!Ready) return;
        var s = Fight("EarthquakePlayer", 1, [Still(400, 400)]);
        Run(s, 0.1, 1);
        _ = s.GainRage(40, 1).Count();
        Run(s, 1, 2);
        HeldSkillsPoe2TestsLockout.Pause(s, true, 2);
        Run(s, 2, 12);
        HeldSkillsPoe2TestsLockout.Pause(s, false, 12);
        Run(s, 12, 15.1);
        Assert.Equal(30, s.CurrentRage);
        Run(s, 15.1, 16.1);
        Assert.InRange(s.CurrentRage, 24, 25);
    }

    [Fact]
    public void A_hit_of_the_player_gives_rage_once_every_half_second()
    {
        if (!Ready) return;
        var s = Fight("EarthquakePlayer", 1, [Still(400, 400)]);
        foreach (double t in new[] { 1, 1.2, 1.49, 1.5, 1.7, 2.0 }) _ = s.GainRage(2, t, fromHit: true).Count();
        Assert.Equal(6, s.CurrentRage);
        _ = s.GainRage(2, 2.1).Count();                         // not from a hit
        Assert.Equal(8, s.CurrentRage);
        var sent = new List<byte[]>();
        Assert.False(s.SpendRage(9, 2.1, sent));
        Assert.True(s.SpendRage(8, 2.1, sent));
        Assert.Equal(0, s.CurrentRage);
        Assert.NotEmpty(sent);
    }

    // "1% more Attack damage per 1 Rage": the same rolls with and without.
    [Theory]
    [InlineData("EarthquakePlayer", 0, 1.0)]
    [InlineData("EarthquakePlayer", 10, 1.10)]
    [InlineData("EarthquakePlayer", 30, 1.30)]
    [InlineData("SparkPlayer", 30, 1.0)]                        // a spell gains nothing
    public void Rage_gives_attacks_one_percent_more_damage_each(string effect, int rage, double factor)
    {
        if (!Ready) return;
        double Dealt(int with)
        {
            // Large added damage: whole numbers and armour, which takes less of a larger hit, do not blur the factor, and a part
            // of the skill that Rage missed would still show.
            var s = Fight(effect, 20, [Still(206, 200, level: 1), Still(208, 201, level: 1)]);
            s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 100_000;
            if (with > 0) _ = s.GainRage(with, 0.9).Count();
            Use(s, 1, 4.5, 6);
            return Lost(s, 0) + Lost(s, 1);
        }
        double plain = Dealt(0);
        Assert.True(plain > 0);
        Assert.InRange(Dealt(rage) / plain, factor * 0.995, factor * 1.005);
    }

    [Fact]
    public void Attack_speed_for_rage_is_in_the_skill_s_time()
    {
        if (!Ready) return;
        double Seconds(int rage)
        {
            var s = Fight("ArmourBreakerPlayer", 1, [Still(206, 200)]);
            s.BonusPlayerStats["attack_speed_+%_per_rage"] = 1;
            if (rage > 0) _ = s.GainRage(rage, 0.9).Count();
            Use(s, 1, 1.1, 6);
            return s.LastPlayerAction!.Value.Seconds;
        }
        // The gem's added attack time is sped up too.
        Assert.Equal(1.3, Seconds(0) / Seconds(30), 2);
    }

    // Rage III: "10% increased Attack Speed with Supported Skills while not at Maximum Rage"; Rage II has no such line.
    [Theory]
    [InlineData("SupportRagePlayerThree", 0, 1.1)]
    [InlineData("SupportRagePlayerThree", 29, 1.1)]
    [InlineData("SupportRagePlayerThree", 30, 1.0)]
    [InlineData("SupportRagePlayerTwo", 0, 1.0)]
    public void Rage_III_speeds_attacks_up_below_the_maximum(string support, int rage, double faster)
    {
        if (!Ready) return;
        double Seconds(string? with)
        {
            var s = SkillsEastWorldPoe2.Supported(["ArmourBreakerPlayer"], with, 1, 1, Still(206, 200));
            if (rage > 0) _ = s.GainRage(rage, 0.9).Count();
            Assert.Equal(rage, s.CurrentRage);
            Use(s, 1, 1.1, 6);
            return s.LastPlayerAction!.Value.Seconds;
        }
        Assert.Equal(faster, Seconds(null) / Seconds(support), 3);
    }
}
