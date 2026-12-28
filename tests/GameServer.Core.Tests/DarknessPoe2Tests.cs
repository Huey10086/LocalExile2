using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Accounts;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Darkness (InstanceSessionPoe2.Darkness.cs): who has it, its maximum, loss and regeneration, Rage, and what the client is sent.</summary>
public class DarknessPoe2Tests
{
    static InstanceSessionPoe2 World(string effect = "ShadowAssaultPlayer")
    {
        var s = Fight(effect, 1, [Still(400, 400)]);
        Run(s, 0.1, 0.2);
        return s;
    }

    static IEnumerable<byte[]> Gain(InstanceSessionPoe2 s, double amount, double now) => [.. s.GainDarkness(amount, now)];

    [Fact]
    public void Only_a_character_with_a_skill_or_stat_of_Darkness_has_it()
    {
        if (!Ready) return;
        var without = World("EvisceratePlayer");
        Assert.Equal(0, without.MaximumDarkness);
        Assert.Empty(Gain(without, 5, 1));
        without.BonusPlayerStats["maximum_darkness"] = 10;
        Assert.Equal(40, without.MaximumDarkness);
        Assert.Equal(30, World().MaximumDarkness);
    }

    [Fact]
    public void The_maximum_adds_and_doubles_and_caps_a_gain()
    {
        if (!Ready) return;
        var s = World();
        s.BonusPlayerStats["maximum_darkness"] = 7;
        s.BonusPlayerStats["maximum_darkness_is_doubled"] = 1;
        Assert.Equal(74, s.MaximumDarkness);
        Gain(s, 500, 1);
        Assert.Equal(74, s.CurrentDarkness);
    }

    // The pool counts in hundredths (0x1421e786f: virtual_maximum_centi_darkness), the stat in whole Darkness.
    [Fact]
    public void The_client_gets_hundredths_in_pool_six_and_whole_ones_in_the_stat()
    {
        if (!Ready) return;
        var s = World();
        s.Untried = InstanceSessionPoe2.UntriedFrom("-darkness_pool");
        Assert.DoesNotContain(Gain(s, 12.5, 1), m => m.SequenceEqual(InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 1250, 6)));
        Assert.Equal(12, s.CurrentDarkness);
        s = World();
        s.Untried = InstanceSessionPoe2.UntriedFrom("darkness_pool");
        var sent = Gain(s, 12.5, 1).ToList();
        Assert.Contains(sent, m => m.SequenceEqual(InstanceCombatPoe2.LifeUpdate(InstanceSessionPoe2.DefaultPlayerId, 1250, 6)));
        Assert.Contains(sent, m => m.SequenceEqual(InstanceCombatPoe2.PlayerStatsUpdate(InstanceSessionPoe2.DefaultPlayerId, [(Protocol.Poe2Build.Stat(0x6f5c), 12)]).First()));
    }

    [Fact]
    public void It_stays_for_thirty_seconds_and_then_loses_five_a_second()
    {
        if (!Ready) return;
        var s = World();
        Gain(s, 20, 1);
        Run(s, 1, 30.9);
        Assert.Equal(20, s.CurrentDarkness);
        Run(s, 30.9, 33.05);
        Assert.InRange(s.CurrentDarkness, 9, 10);
        Run(s, 33.05, 36);
        Assert.Equal(0, s.CurrentDarkness);
    }

    [Fact]
    public void Regeneration_after_a_critical_hit_counts_only_with_one()
    {
        Assert.Equal(0, Rate(false));
        Assert.Equal(180, Rate(true));
        static int Rate(bool crit) => DarknessPoe2.RegenerationPerMinute(n => n == "base_darkness_regeneration_per_minute_if_have_crit_recently" ? 180 : 0, 30, crit);
        Assert.Equal(3, DarknessPoe2.RegenerationPerMinute(n => n == "base_darkness_regeneration_rate_per_minute_%" ? 10 : 0, 30, false));
    }

    [Fact]
    public void Spending_returns_what_there_was()
    {
        if (!Ready) return;
        var s = World();
        Gain(s, 12.5, 1);
        Assert.Equal(12, s.SpendDarkness(int.MaxValue, 1.1, []));
        Assert.Equal(0, s.SpendDarkness(int.MaxValue, 1.2, []));
    }

    // Grim Bargain's 3 % and 22 % (its first and last level), and the 2 % more damage for each.
    [Theory]
    [InlineData(30, 3, 31, 62)]
    [InlineData(30, 22, 37, 74)]
    [InlineData(0, 22, 0, 0)]
    public void What_is_spent_counts_for_more_and_each_gives_two_percent(int spent, int increased, int counted, int more)
    {
        Assert.Equal(counted, DarknessPoe2.Counted(spent, increased, 0));
        Assert.Equal(more, DarknessPoe2.MoreDamage(counted));
    }

    [Fact]
    public void Darkness_and_Rage_drive_each_other_out()
    {
        if (!Ready) return;
        var s = World();
        s.GainRageNow(20, 1);
        Gain(s, 25, 1.1);
        Assert.Equal((5, 25), (s.CurrentRage, s.CurrentDarkness));
        s.GainRageNow(10, 1.2);
        Assert.Equal((15, 15), (s.CurrentRage, s.CurrentDarkness));
    }

    // Row 3502: 4 Guard at the first level, 22 at the last for each Darkness, for 4 seconds.
    [Theory]
    [Trait("Confirms", "CloakOfDarknessPlayer")]
    [InlineData(1, 4)]
    [InlineData(20, 22)]
    public void Cloak_of_Darkness_turns_the_Darkness_spent_into_Guard(int level, int each)
    {
        if (!Ready) return;
        var s = Fight("CloakOfDarknessPlayer", level, [Still(400, 400)]);
        s.Arrange("level", 0.01, "90");
        Run(s, 0.1, 0.5);
        Assert.Equal(30, s.MaximumDarkness);
        Gain(s, 10, 0.5);
        List<byte[]> sent = [];
        Assert.Equal(7, s.SpendDarkness(7, 1, sent));
        Assert.Equal(7 * each, s.PlayerGuard(4.9));
        Assert.Equal(0, s.PlayerGuard(5.1));
        Assert.Equal(3, s.SpendDarkness(100, 6, sent));
        Assert.Equal(3 * each, s.PlayerGuard(6.1));
    }

    // Row 3501: 3 % more counted at the first level, 22 % at the last; 3 Darkness a second for 4 s after a critical hit.
    [Theory]
    [Trait("Confirms", "GrimBargainPlayer")]
    [InlineData(1, 3)]
    [InlineData(20, 22)]
    public void Grim_Bargain_regenerates_after_a_critical_hit_and_counts_for_more(int level, int more)
    {
        if (!Ready) return;
        var s = Fight("GrimBargainPlayer", level, [Still(205, 200)], CharacterClass.Warrior, [Base(5)], "SunderPlayer");
        var sent = Run(s, 0.1, 0.5);
        byte[] told = InstanceCombatPoe2.PlayerStatsUpdate(InstanceSessionPoe2.DefaultPlayerId, [(Protocol.Poe2Build.Stat(0x7078), more)]).First();
        Assert.Contains(sent, m => m.Message.AsSpan().IndexOf(told.AsSpan(15)) >= 0);      // the key and the value
        Run(s, 0.5, 3);
        Assert.Equal(0, s.CurrentDarkness);
        s.CombatRules = s.OffenceCalc = true;      // without them nothing is critical
        s.BonusPlayerStats["critical_strike_chance_+%"] = 1_000_000;
        Use(s, 3, 10, 5, slot: 1);
        Assert.InRange(s.CurrentDarkness, 11, 12);
    }
}
