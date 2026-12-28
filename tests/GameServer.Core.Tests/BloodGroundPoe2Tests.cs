using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The player's Blood Ground (InstanceSessionPoe2.BloodGround.cs): Blade Plunge from Blood Stance, and the passive nodes on it.</summary>
public class BloodGroundPoe2Tests
{
    const string Plunge = "BladePlungePlayer", Bloodied = "ChannelledBloodiedBladePlayer";

    // Blade Plunge held from 4 s on, after a stance with or without the Frenzy Charge that makes it Blood Stance.
    static InstanceSessionPoe2 Plunged(int level, bool blood, IReadOnlyList<Poe2Monster> monsters, params (string Stat, int Value)[] stats)
    {
        var s = Fight(Plunge, level, monsters, CharacterClass.Duelist, others: [Bloodied]);
        s.GroundEffectsEnabled = true;
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        if (blood) s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
        s.AllGlides = false;     // the set-up's own clip would carry him away from the scene
        Use(s, 1, 4, 10, hold: 9, slot: 1);
        s.AllGlides = true;
        Assert.Equal(blood ? "blood_stance" : "readied_stance", s.StanceBuff(4));
        Use(s, 4, 6.4, 20, hold: 9);
        Assert.Equal(3, s.BuriedBlades.Count);
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Blade_Plunge_from_Blood_Stance_leaves_a_pool_round_each_blade_while_it_is_held(int level)
    {
        if (!Ready) return;
        Assert.Empty(Plunged(level, false, []).GroundEffectsNow);
        var s = Plunged(level, true, []);
        var pools = s.GroundEffectsNow;
        Assert.Equal([.. s.BuriedBlades.Select(b => ((double)b.X, (double)b.Y)).Order()], pools.Select(p => p.Centre).Order());
        var set = Gem(Plunge).Effect.Sets![BladePlungePoe2.BloodPool].Stats;
        Assert.All(pools, p => Assert.Equal(("Blood", false, InstanceSessionPoe2.AreaCells(set["active_skill_base_area_of_effect_radius"])), (p.Type, p.Hostile, p.RadiusCells)));
        s.Handle(Release, 6.4);
        Run(s, 6.4, 7.5);
        Assert.Empty(s.GroundEffectsNow);
    }

    // The damage a second of a pool on an enemy off the blade's own blow: the set's a minute, and what raises it.
    static double PerSecond(int level, params (string Stat, int Value)[] stats)
    {
        var s = Plunged(level, true, [Still(280, 208)], [.. stats, ("critical_strike_chance_+%", -1000)]);
        double at = Lost(s, 0);
        Assert.True(at > 0);
        Run(s, 6.4, 7.4 + 1 / 60.0);
        return Lost(s, 0) - at;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_pool_deals_the_skills_physical_damage_and_bleedings_magnitude_with_the_node(int level)
    {
        if (!Ready) return;
        double own = Gem(Plunge).At(level)!.Combat!.Sets!.First(x => x.Set == BladePlungePoe2.BloodPool).Dot["physical"] / 60.0;
        const string Node = "bleeding_effect_+%_also_applies_to_blood_ground_physical_damage_over_time";
        double plain = PerSecond(level);
        Assert.InRange(plain, own * 0.9 - 1, own * 1.1 + 1);
        Assert.InRange(PerSecond(level, ("base_bleeding_effect_+%", 100)), plain - 1.5, plain + 1.5);
        Assert.InRange(PerSecond(level, (Node, 1), ("base_bleeding_effect_+%", 100)), 2 * plain * 0.97 - 2, 2 * plain * 1.03 + 2);
        // One sum with the increases of damage over time: 1 + 1 + 1, not 2 × 2.
        Assert.InRange(PerSecond(level, (Node, 1), ("base_bleeding_effect_+%", 100), ("physical_damage_over_time_+%", 100)), 3 * plain * 0.97 - 2, 3 * plain * 1.03 + 2);
    }

    static InstanceSessionPoe2 Standing(IReadOnlyList<Poe2Monster> monsters, double seconds, double dot, params (string Stat, int Value)[] stats)
    {
        var s = Fight(Plunge, 1, monsters, CharacterClass.Duelist);
        s.GroundEffectsEnabled = true;
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        Run(s, 0.1, 1);
        s.LayGround(new GroundSpecPoe2("Blood", 0, (200, 200), 20, seconds, Hostile: false, Dot: [(Poe2DamageType.Physical, dot)]), 1);
        return s;
    }

    [Fact]
    public void One_Satiated_a_second_up_to_ten_and_all_gone_eight_seconds_after_the_last()
    {
        if (!Ready) return;
        const string Every = "gain_stack_of_satiated_every_X_ms_while_on_blood_ground", Onslaught = "gain_onslaught_while_at_maximum_stacks_of_satiated";
        var s = Standing([], 12.5, 0, (Every, 1000), (Onslaught, 1));
        int life = s.Sheet.MaximumLife;
        Run(s, 1, 1.95);
        Assert.Equal(0, s.Satiated);
        Run(s, 1.95, 4.2);
        Assert.Equal(3, s.Satiated);
        Assert.Equal(3, Gained(s, 4.2));
        Assert.Equal(1.03, s.Sheet.MaximumLife / (double)life, 0.004);
        Assert.False(s.HasBuff(s.PlayerId, "onslaught", 4.2));
        Run(s, 4.2, 13);
        Assert.Equal(10, s.Satiated);
        Assert.Equal(10, Gained(s, 13));
        Assert.Equal(1.10, s.Sheet.MaximumLife / (double)life, 0.004);
        Assert.True(s.HasBuff(s.PlayerId, "onslaught", 13));
        Run(s, 13, 20.9);
        Assert.Equal(10, s.Satiated);
        Assert.True(s.HasBuff(s.PlayerId, "onslaught", 20.9));
        Run(s, 20.9, 22.3);
        Assert.Equal(0, s.Satiated);
        Assert.Equal(life, s.Sheet.MaximumLife);
        Assert.False(s.HasBuff(s.PlayerId, "onslaught", 22.3));
        var none = Standing([], 12.5, 0, (Every, 1000));
        Run(none, 1, 13);
        Assert.Equal(10, none.Satiated);
        Assert.False(none.HasBuff(none.PlayerId, "onslaught", 13));
        var without = Standing([], 12.5, 0);
        Run(without, 1, 13);
        Assert.Equal(0, without.Satiated);
    }

    [Fact]
    public void Satiated_and_Blood_Fever_stand_still_while_the_client_is_paused()
    {
        if (!Ready) return;
        const int Whole = 1_000_000;
        var s = Standing([Still(210, 200, Whole)], 30, 0, ("gain_stack_of_satiated_every_X_ms_while_on_blood_ground", 1000),
            ("blood_ground_applies_%_target_max_life_as_corrupted_blood_per_minute", 120));
        Run(s, 1, 4.2);
        Assert.Equal(3, s.Satiated);
        double blood = s.MonsterCorruptedBlood(0);
        HeldSkillsPoe2TestsLockout.Pause(s, true, 4.2);
        Run(s, 4.2, 24.2);   // longer than the eight seconds Satiated lasts
        HeldSkillsPoe2TestsLockout.Pause(s, false, 24.2);
        Run(s, 24.2, 24.4);
        Assert.Equal(3, s.Satiated);
        Assert.InRange(s.MonsterCorruptedBlood(0), blood, blood + Whole * 0.02 * 0.5);
        Run(s, 24.4, 25.4);
        Assert.Equal(4, s.Satiated);
    }

    [Fact]
    public void A_pause_makes_nobody_satiated()
    {
        if (!Ready) return;
        var s = Standing([], 12.5, 0, ("gain_stack_of_satiated_every_X_ms_while_on_blood_ground", 1000));
        Run(s, 1, 4.2);
        Assert.Equal(3, s.Satiated);
        PauseTimersPoe2Tests.Pause(s, 4.2, 34.2);
        Run(s, 34.2, 34.8);
        Assert.Equal(3, s.Satiated);
        Run(s, 34.8, 35.5);
        Assert.Equal(4, s.Satiated);
    }

    // How many Satiated the physical damage gained is of, two percent each.
    static double Gained(InstanceSessionPoe2 s, double now) => ((Dictionary<string, int>)typeof(InstanceSessionPoe2).GetMethod("CombatStatsLocked",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(s, [now])!).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_physical") / 2.0;

    [Fact]
    public void Blood_Fever_gives_two_percent_of_the_life_a_second_as_Corrupted_Blood_that_damage_over_time_keeps()
    {
        if (!Ready) return;
        const string Node = "blood_ground_applies_%_target_max_life_as_corrupted_blood_per_minute";
        const int Whole = 1_000_000;
        var s = Standing([Still(210, 200, Whole), Still(300, 200, Whole)], 30, 100, (Node, 120));
        Run(s, 1, 6 + 1 / 60.0);
        Assert.Equal(Whole * 0.02 * 5, s.MonsterCorruptedBlood(0), Whole * 0.02 * 0.05);
        Assert.Equal(0, s.MonsterCorruptedBlood(1));
        Assert.True(s.HasBuff(s.MonsterId(0), "blood_fever", 6));
        // The ground's own damage was not doubled by it.
        Assert.InRange(Lost(s, 0, Whole), 400, 520);
        var plain = Standing([Still(210, 200, Whole)], 30, 100);
        Run(plain, 1, 6);
        Assert.Equal(0, plain.MonsterCorruptedBlood(0));
        Assert.False(plain.HasBuff(plain.MonsterId(0), "blood_fever", 6));
    }

    [Fact]
    public void An_enemy_killed_on_the_ground_explodes_for_a_tenth_of_its_life_as_physical_damage()
    {
        if (!Ready) return;
        const string Node = "enemies_you_kill_affected_by_blood_ground_explode_for_10%_of_maximum_life_as_physical_damage_chance_%";
        const int Small = 10_000;
        double Blast(int chance, int y)
        {
            // The first is killed; the second is beside it, off the ground's own damage only by there being none.
            var s = Standing([Still(200, y, Small), Still(200, y + 5, Small)], 30, 0, (Node, chance));
            s.SetMonsterLife(0, 1);
            s.LayGround(new GroundSpecPoe2("CausticCloud", 0, (200, y - 4), 5, 1, Hostile: false, Dot: [(Poe2DamageType.Physical, 1000)]), 1);
            Run(s, 1, 1.8);
            Assert.Equal(0, s.MonsterLife(0));
            return Lost(s, 1, Small);
        }
        double without = Blast(0, 206);
        Assert.InRange(Blast(100, 206) - without, Small * 0.1 * 0.8, Small * 0.1 * 1.01);
        Assert.Equal(Blast(0, 240), Blast(100, 240));    // killed off the ground
    }
}
