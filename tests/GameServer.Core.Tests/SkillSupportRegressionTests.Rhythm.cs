using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

public partial class SkillSupportRegressionTests
{
    [Theory]
    [InlineData(9, true, 700)]
    [InlineData(10, true, 400)]
    [InlineData(15, true, 200)]
    [InlineData(30, true, 100)]
    [InlineData(0, false, 100)]
    public void Tremors_rolls_independently_once_per_slam(int roll, bool slam, int expected)
    {
        var s = Strike(0, new() {
            ["support_slam_chance_for_one_additional_aftershock_%"] = 30,
            ["support_slam_chance_for_two_additional_aftershocks_%"] = 15,
            ["support_slam_chance_for_three_additional_aftershocks_%"] = 10
        }, slam: slam);
        s.ChargeRandom = new FixedRoll(roll);
        Assert.Equal(expected, Swing(s, frames: 100));
    }

    [Theory]
    [InlineData(30, 100)]
    [InlineData(60, 0)]
    public void Charged_shots_counts_paid_uses_by_skill_and_refunds_the_third(int lightning, int refund)
    {
        var s = Strike(0, new() {
            ["support_charged_shots_applies_every_X_shots"] = 3,
            ["support_charged_shots_%_damage_to_gain_as_lightning"] = lightning,
            ["support_charged_shots_recover_%_mana_cost_on_use"] = refund
        }, manaCost: 10, second: new());
        Assert.Equal(100, Swing(s));
        Assert.Equal(100, Swing(s, 2, slot: 1));
        Assert.Equal(100, Swing(s, 4));
        int mana = s.PlayerMana;
        Assert.NotEmpty(s.Handle(Convert.FromHexString("01A500" + Id.ToString("X8") + "0400FF0800001001000000C9000000C8"), 6));
        Assert.Equal(mana - 10 + refund / 10, s.PlayerMana);
        s.Handle(Release, 6.01);
        int before = s.MonsterLife(0);
        for (int t = 1; t <= 60; t++) s.Tick(6 + t / 30d);
        Assert.Equal(100 + lightning, before - s.MonsterLife(0));
        Assert.Equal(100, Swing(s, 8));
    }

    [Fact]
    public void Reload_and_fuse_increases_stack_additively_before_more_modifiers()
    {
        var m = new SkillModifiers();
        SupportsPoe2.ApplyStat(m, "reload_speed_+%", 40);
        SupportsPoe2.ApplyStat(m, "reload_speed_+%", 60);
        SupportsPoe2.ApplyStat(m, "support_ammo_conservation_crossbow_reload_speed_+%_final", -30);
        SupportsPoe2.ApplyStat(m, "skill_detonation_time_+%", 40);
        SupportsPoe2.ApplyStat(m, "skill_detonation_time_+%", 60);
        SupportsPoe2.ApplyStat(m, "support_fast_forward_detonation_time_+%_final", -30);
        Assert.Equal(1.4, m.EffectiveReload, 6);
        Assert.Equal(2.8, m.FuseSeconds(2000), 6);
    }
}
