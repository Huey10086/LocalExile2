using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using When = GameServer.Core.Protocol.Instance.SupportsPoe2.Conditions;

namespace GameServer.Core.Tests;

/// <summary>The supports whose "more" depends on what a hit finds: Zenith, Pursuit, Retreat, Clash, Elemental Confluence,
/// Longshot and Close Combat (the client's texts, gem_stat_descriptions.csd).</summary>
public class ConditionalSupportsPoe2Tests
{
    static readonly byte[] Release = Convert.FromHexString("01AC00");

    static double More(string[] types, HitConditionsPoe2 met, params (string Stat, int Value)[] stats)
    {
        var m = new SkillModifiers();
        m.SkillTypes.UnionWith(types);
        foreach (var (stat, value) in stats)
            Assert.Equal("More", SupportsPoe2.ApplyStat(m, stat, value));
        return m.MoreFor(DamageType.Physical, conditions: met);
    }

    [Theory]
    [InlineData("support_spell_damage_+%_final_while_above_90%_maximum_mana", "Spell", When.UserHighMana)]
    [InlineData("support_advancing_assault_melee_damage_+%_final_if_projectile_attack_damage_hit_in_past_8_seconds", "Melee", When.ProjectileAttackHit8)]
    [InlineData("support_advancing_assault_melee_damage_+%_final_if_projectile_attack_damage_hit_in_past_4_seconds", "Melee", When.ProjectileAttackHit4)]
    [InlineData("support_retreating_assault_projectile_damage_+%_final_if_melee_hit_in_past_8_seconds", "Projectile", When.MeleeHit8)]
    [InlineData("support_retreating_assault_projectile_damage_+%_final_if_melee_hit_in_past_4_seconds", "Projectile", When.MeleeHit4)]
    [InlineData("support_melee_damage_+%_final_vs_higher_percent_life_target", "Melee", When.TargetMoreLife)]
    [InlineData("support_melee_damage_+%_final_vs_lower_percent_life_target", "Melee", When.TargetLessLife)]
    public void Counts_only_when_the_hit_meets_it(string stat, string type, string condition)
    {
        Assert.Equal(1.25, More([type], [condition], (stat, 25)), 6);
        Assert.Equal(1, More([type], [], (stat, 25)), 6);
        Assert.Equal(1, More(["Attack"], [condition], (stat, 25)), 6);
    }

    [Theory]
    [InlineData("support_elemental_armament_attack_damage_+%_final_per_elemental_ailment_on_target", When.ElementalAilments, 3, 1.15)]
    [InlineData("support_far_combat_attack_damage_+%_final_from_distance", When.FarAway, 0.5, 1.025)]
    [InlineData("support_close_combat_attack_damage_+%_final_from_distance", When.CloseBy, 1, 1.05)]
    public void Counts_as_often_or_as_far_as_the_hit_meets_it(string stat, string condition, double times, double expected)
    {
        var met = new HitConditionsPoe2();
        met.Add(condition, times);
        Assert.Equal(expected, More(["Attack"], met, (stat, 5)), 6);
        met = [];
        met.Add(condition, 0);
        Assert.Empty(met);
    }

    [Fact]
    public void An_arrows_hit_is_remembered_for_eight_seconds()
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(100_000_000, (230, 200));
        Assert.DoesNotContain(When.ProjectileAttackHit8, s.HitConditionsOn(0));
        double t = 1, hit = double.NaN;
        int life = s.MonsterLife(0), frame = 0;
        for (; t < 9 && double.IsNaN(hit); t += 0.02)
        {
            if (frame++ % 50 == 0)   // a shot can miss
            {
                s.Handle(PresetWorldPoe2.UseOn(PresetWorldPoe2.Skill("Bow Shot"), s.MonsterId(0), 230, 200), t);
                s.Handle(Release, t + 0.01);
            }
            s.Tick(t);
            if (s.MonsterLife(0) < life) hit = t;
        }
        Assert.False(double.IsNaN(hit), "no shot has hit");
        Assert.Contains(When.ProjectileAttackHit4, s.HitConditionsOn(0));
        Assert.DoesNotContain(When.MeleeHit8, s.HitConditionsOn(0));
        s.Tick(hit + 6);
        Assert.DoesNotContain(When.ProjectileAttackHit4, s.HitConditionsOn(0));
        Assert.Contains(When.ProjectileAttackHit8, s.HitConditionsOn(0));
        s.Tick(hit + 8.5);
        Assert.DoesNotContain(When.ProjectileAttackHit8, s.HitConditionsOn(0));
    }

    [Theory]
    [InlineData(10, When.CloseBy, 1)]        // 1 m
    [InlineData(15, When.CloseBy, 0.8)]      // 1.5 m
    [InlineData(48, When.FarAway, 0.371)]    // 4.8 m
    [InlineData(80, When.FarAway, 1)]
    public void The_distance_counts_from_the_player(int cells, string condition, double times)
    {
        if (!PresetWorldPoe2.Ready) return;
        var s = PresetWorldPoe2.InWorld(100_000_000, (200 + cells, 200));
        var met = s.HitConditionsOn(0);
        Assert.Equal(times, met.Times[condition], 3);
        Assert.DoesNotContain(condition == When.CloseBy ? When.FarAway : When.CloseBy, met);
    }
}
