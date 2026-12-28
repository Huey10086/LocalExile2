using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Corrupted Blood (KeywordPopups CorruptedBlood) and the Ritualist's Blood Boil, which inflicts it (InstanceSessionPoe2.CorruptedBlood.cs).</summary>
public class CorruptedBloodPoe2Tests : SpiritKitPoe2
{
    static double Inflict(InstanceSessionPoe2 s, int i, double amount) => (double)WornStats.Call(s, "InflictCorruptedBlood", i, amount)!;

    static InstanceSessionPoe2 Bled(params uint[] lives) => Fight("ArmourBreakerPlayer", 1, null, 1, null, null, [.. lives.Select((l, n) => Still(205 + n * 3, l))]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]      // damage over time removes it as well
    public void Corrupted_Blood_doubles_the_life_lost_to_damage_until_it_is_gone(bool hit)
    {
        if (!Ready) return;
        var s = Bled(100_000);
        int plain = Hurt(s, 0, 100, 1, hit);
        Assert.True(plain > 0);
        Assert.Equal(plain * 1.5, Inflict(s, 0, plain * 1.5));
        Assert.Equal(plain * 2, Hurt(s, 0, 100, 1, hit));
        Assert.Equal(plain * 0.5, s.MonsterCorruptedBlood(0));
        Assert.InRange(Hurt(s, 0, 100, 1, hit), plain * 1.5 - 1, plain * 1.5 + 1);      // the excess is not doubled
        Assert.Equal(0, s.MonsterCorruptedBlood(0));
        Assert.Equal(plain, Hurt(s, 0, 100, 1, hit));
    }

    // KeywordPopups ArmourBreak: "Fully Broken for 15 seconds, or 4 seconds for players", and only "non-player targets" take 25 % increased
    // physical damage from hits.
    [Fact]
    public void The_players_armour_is_fully_broken_for_four_seconds_and_that_is_all()
    {
        if (!Ready) return;
        var s = Bled(100_000);
        s.BonusPlayerStats["base_physical_damage_reduction_rating"] = 10_000;
        s.Tick(0.5);
        int Taken(double t) => (int)WornStats.Call(s, "MitigatePart", Poe2DamageType.Physical, 1000, t, -1)!;
        int whole = Taken(1);
        Assert.InRange(whole, 1, 900);
        s.BreakPlayerArmour(1_000_000, 1);
        Assert.Equal(1000, Taken(1.1));
        for (double t = 1.1; t < 4.9; t += 0.1) s.Tick(t);
        Assert.Equal(1000, Taken(4.9));
        for (double t = 5.01; t < 5.2; t += 0.1) s.Tick(t);
        Assert.Equal(whole, Taken(5.2));
    }

    [Fact]
    public void A_target_holds_half_its_life_of_Corrupted_Blood()
    {
        if (!Ready) return;
        var s = Bled(1000);
        Assert.Equal(400, Inflict(s, 0, 400));
        Assert.Equal(100, Inflict(s, 0, 400));
        Assert.Equal(500, s.MonsterCorruptedBlood(0));
        Assert.Equal(0, Inflict(s, 0, 1));
    }

    [Fact]
    public void Life_lost_without_damage_and_the_hit_that_inflicts_it_remove_no_Corrupted_Blood()
    {
        if (!Ready) return;
        var s = Bled(100_000);
        Inflict(s, 0, 5000);
        Assert.Equal(100, Hurt(s, 0, 100, 1, hit: false, lifeLoss: true));
        Hurt(s, 0, 100, 1, keepsBlood: true);
        Assert.Equal(5000, s.MonsterCorruptedBlood(0));
    }

    [Fact]
    public void Corrupted_Blood_can_kill_and_the_death_counts_once()
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, "BloodBoilPlayer", 1, null, null, Still(205, 1000), Still(208, 100_000));
        s.LeaveMonsterLife(0, 150);
        Inflict(s, 0, 500);
        Run(s, 1, 3);      // one boil on each
        Assert.Equal(1, s.MonsterBloodBoils(0));
        Hurt(s, 0, 100, 3);
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal(0, s.MonsterCorruptedBlood(0));
        Run(s, 3, 4.5);
        Assert.Equal(20, s.MonsterCorruptedBlood(1));      // 2 % of 1000 for its one boil: popped once
    }

    // ---- Blood Boil ----

    [Theory]
    [Trait("Confirms", "BloodBoilPlayer")]
    [InlineData(1, 2.0)]
    [InlineData(20, 1.525)]
    public void Blood_Boil_boils_every_enemy_in_the_presence_that_is_not_unique(int level, double every)
    {
        if (!Ready) return;
        InstanceSessionPoe2 With(string? spirit) => Fight("ArmourBreakerPlayer", 1, spirit, level, null, null,
            Still(205, 100_000), Still(208, 100_000, MonsterRarity.Rare), Still(211, 100_000, MonsterRarity.Unique), Still(400, 100_000));
        var s = With("BloodBoilPlayer");
        Run(s, 1, 0.1 + every * 4 + 0.3);
        Assert.Equal([4, 4, 0, 0], Enumerable.Range(0, 4).Select(s.MonsterBloodBoils));
        Assert.Contains("blood_boil_stack", s.BuffsOn(s.MonsterId(0)));
        var none = With(null);
        Run(none, 1, 10);
        Assert.Equal(0, none.MonsterBloodBoils(0));
    }

    [Theory]
    [Trait("Confirms", "BloodBoilPlayer")]
    [InlineData(1, 1)]
    [InlineData(1, 3)]
    [InlineData(20, 3)]
    public void The_boils_of_the_slain_pop_a_second_later_for_two_percent_each_in_an_area_that_grows(int level, int boils)
    {
        if (!Ready) return;
        // Every enemy is a tile further away; which of them the pop reaches gives its radius.
        var s = Fight("ArmourBreakerPlayer", 1, "BloodBoilPlayer", level, null, null, [Still(205, 10_000), .. Enumerable.Range(1, 40).Select(n => Still(205 + n, 100_000))]);
        ((Dictionary<int, int>)Field(s, "_bloodBoils"))[0] = boils;
        Hurt(s, 0, 1_000_000, 1);
        Run(s, 1, 1.9);
        Assert.Equal(0, s.MonsterCorruptedBlood(1));
        Run(s, 1.9, 2.1);
        Assert.Equal(200 * boils, s.MonsterCorruptedBlood(1));
        int reached = Enumerable.Range(1, 40).Count(i => s.MonsterCorruptedBlood(i) > 0);
        double radius = InstanceSessionPoe2.AreaCells(15) * Math.Sqrt(1 + 0.2 * boils);
        Assert.InRange(reached, radius - 1, radius + 4);      // and the enemy's own size
    }

    [Theory]
    [Trait("Confirms", "BloodBoilPlayer")]
    [InlineData(1, 10)]
    [InlineData(20, 20)]
    public void A_boil_makes_its_target_take_a_share_of_its_Corrupted_Blood(int level, int perMinute)
    {
        if (!Ready) return;
        int Lost(double blood)
        {
            var s = Fight("ArmourBreakerPlayer", 1, "BloodBoilPlayer", level, null, null, Still(205, 1_000_000));
            Inflict(s, 0, blood);
            Run(s, 1, 3.4);      // one boil, and the whole second after it
            return 1_000_000 - s.MonsterLife(0);
        }
        Assert.Equal(0, Lost(0));
        double damage = 120_000 * perMinute / 100.0 / 60;
        Assert.InRange(Lost(120_000), damage * 2 * 0.9, damage * 2 * 1.02);      // and as much life again, for the blood it removes
    }

    [Fact]
    public void Corrupted_Lifeforce_hits_enemies_with_boils_harder()
    {
        if (!Ready) return;
        double More(int node, bool boil)
        {
            var s = Fight("ArmourBreakerPlayer", 1, "BloodBoilPlayer", 1);
            s.BonusPlayerStats["ascendancy_ritualist_damage_+%_final_vs_enemies_affected_by_blood_boil"] = node;
            WornStats.Call(s, "BuiltUpChanged", 1.0);
            if (boil) ((Dictionary<int, int>)Field(s, "_bloodBoils"))[0] = 1;
            return (double)((DamagePoe2)WornStats.Call(s, "SpiritHitMore", 0, 1.0, false)!)[DamageType.Physical];
        }
        Assert.Equal(1.15, More(15, true), 3);
        Assert.Equal(1, More(15, false), 3);
        Assert.Equal(1, More(0, true), 3);
    }
}
