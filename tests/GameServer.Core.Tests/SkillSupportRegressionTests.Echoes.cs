using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public partial class SkillSupportRegressionTests
{
    private static void ReleaseAt(InstanceSessionPoe2 s, int dx, double now)
    {
        var use = Convert.FromHexString("01A500" + Id.ToString("X8") + "0400FF00" + dx.ToString("X8") + "00000000");
        Assert.NotEmpty(s.Handle(use, now));
        s.Handle(Release, now + .01);
        for (int k = 1; k <= 45; k++) s.Tick(now + k / 30d);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Echoes_hit_once_each_and_only_expand_repeats(int count)
    {
        var support = Support(4260, new() { ["support_spell_echo_number_of_echo_cascades"] = count,
            ["echoed_spell_area_of_effect_+%"] = 40 });
        int edge = (int)(28 * InstanceSessionPoe2.CellsPerRadiusUnit + InstanceSessionPoe2.SpellSlack) + 1;
        var s = Session(Nova("physical"), [support], monsters: [Target(), Target(200 + edge)]);
        ReleaseAt(s, 5, 0);
        Assert.Equal(100 * (1 + count), 10000 - s.MonsterLife(0));
        Assert.Equal(100 * count, 10000 - s.MonsterLife(1));
    }

    [Fact]
    public void Echo_cooldown_comes_from_support_level_data()
    {
        var support = Support(4953, new() { ["support_spell_echo_number_of_echo_cascades"] = 3 });
        support = support with { Levels = [support.Levels[0] with { Combat = new(0, 0, [], CooldownMs: 5000) }] };
        var s = Session(Nova("physical"), [support], monsters: [Target()]);
        ReleaseAt(s, 6, 0);
        Assert.Empty(s.Handle(Use(), 2));
        ReleaseAt(s, 6, 6);
        Assert.Equal(800, 10000 - s.MonsterLife(0));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(12, 4)]
    public void Avalanche_seals_need_pairs_of_blocks_and_are_consumed(int blocks, int echoes)
    {
        var support = Support(4993, new() { ["base_skill_is_sealed_skill"] = 1, ["base_maximum_seals_for_skill"] = 4,
            ["skill_gain_seal_every_x_hits_blocked"] = 2, ["skill_echoes_per_seal_broken"] = 1 });
        var s = Session(Nova("physical"), [support], monsters: [Target()]);
        var block = typeof(InstanceSessionPoe2).GetMethod("NoteBlock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        for (int i = 0; i < blocks; i++) block.Invoke(s, [i * .1]);
        ReleaseAt(s, 6, 2);
        ReleaseAt(s, 6, 6);
        Assert.Equal(100 * (2 + echoes), 10000 - s.MonsterLife(0));
    }

    [Fact]
    public void Expand_spends_seals_on_area_without_creating_repeats()
    {
        var support = Support(4261, new() { ["base_skill_is_sealed_skill"] = 1, ["base_maximum_seals_for_skill"] = 3,
            ["support_%_of_total_cast_time_as_base_skill_seal_gain_interval"] = 200, ["skill_area_of_effect_+%_per_broken_seal"] = 30 });
        int edge = (int)(28 * InstanceSessionPoe2.CellsPerRadiusUnit + InstanceSessionPoe2.SpellSlack) + 1;
        var s = Session(Nova("physical"), [support], monsters: [Target(200 + edge)]);
        ReleaseAt(s, 6, 0);
        Assert.Equal(10000, s.MonsterLife(0));
        ReleaseAt(s, 6, 7);
        Assert.Equal(9900, s.MonsterLife(0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Projected_nova_moves_centre_without_a_second_self_hit(int enabled)
    {
        var s = Session(Nova("physical"), [Support(4656, new() { ["nova_skills_cast_at_target_location"] = enabled })],
            monsters: [Target(199), Target(235)]);
        ReleaseAt(s, 35, 0);
        Assert.Equal(100 * (1 - enabled), 10000 - s.MonsterLife(0));
        Assert.Equal(100 * enabled, 10000 - s.MonsterLife(1));
    }

    [Fact]
    public void Cascade_releases_on_opposite_sides_without_recursing()
    {
        var gem = SpellsPoe2Tests.SpellGem("LightningBoltPlayer", ["Spell", "Area", "Lightning"], 850,
            [new("LightningBoltPlayer", ["is_area_damage"], new() { ["active_skill_base_area_of_effect_radius"] = 8 },
                new() { ["spell_minimum_base_lightning_damage"] = 100, ["spell_maximum_base_lightning_damage"] = 100 })]);
        int distance = (int)Math.Round(8 * InstanceSessionPoe2.CellsPerRadiusUnit + InstanceSessionPoe2.SpellSlack) + 3;
        var s = Session(gem, [Support(4327, new() { ["support_spell_cascade_number_of_cascades_per_side"] = 1,
            ["support_spell_cascade_area_of_effect_+%_for_cascade"] = -20 })],
            monsters: [Target(230 - distance), Target(230 + distance), Target(260)], dice: new Fraction(0));
        ReleaseAt(s, 30, 0);
        Assert.Equal(9900, s.MonsterLife(0));
        Assert.Equal(9900, s.MonsterLife(1));
        Assert.Equal(10000, s.MonsterLife(2));
    }

    [Theory]
    [InlineData(19, true)]
    [InlineData(20, false)]
    public void Wildshards_launches_an_additional_circle_without_redirecting_the_normal_shot(int roll, bool expected)
    {
        var spell = SpellsPoe2Tests.SpellGem("FrostboltPlayer", ["Spell", "Projectile", "ProjectilesFromUser", "Cold"], 800,
            [new("FrostboltPlayer", ["base_is_projectile", "always_pierce"], new() { ["projectile_maximum_range_override"] = 60 },
                new() { ["spell_minimum_base_cold_damage"] = 50, ["spell_maximum_base_cold_damage"] = 50 })]);
        var s = Session(spell, [Support(4648, new() { ["spell_skill_%_chance_to_fire_8_additional_projectiles_in_nova"] = 20 })],
            monsters: [Target(215), Target(185)]);
        s.ChargeRandom = new FixedRoll(roll);
        ReleaseAt(s, 30, 0);
        Assert.True(s.MonsterLife(0) < 10000);
        Assert.Equal(expected, s.MonsterLife(1) < 10000);
    }

    [Fact]
    public void Sione_resets_stacks_after_a_successful_circle()
    {
        var spell = SpellsPoe2Tests.SpellGem("FrostboltPlayer", ["Spell", "Projectile", "ProjectilesFromUser", "Cold"], 800,
            [new("FrostboltPlayer", ["base_is_projectile", "always_pierce"], new() { ["projectile_maximum_range_override"] = 60 },
                new() { ["spell_minimum_base_cold_damage"] = 50, ["spell_maximum_base_cold_damage"] = 50 })]);
        var s = Session(spell, [Support(4650, new() { ["gain_X_wildshard_stacks_on_cast"] = 1,
            ["spell_skill_%_chance_to_fire_8_additional_projectiles_in_nova_per_wildshard_stack"] = 20 })],
            monsters: [Target(215), Target(185)]);
        s.ChargeRandom = new FixedRoll(30);
        ReleaseAt(s, 30, 0);
        Assert.Equal(10000, s.MonsterLife(1));
        ReleaseAt(s, 30, 2);
        int after = s.MonsterLife(1);
        Assert.True(after < 10000);
        ReleaseAt(s, 30, 4);
        Assert.Equal(after, s.MonsterLife(1));
    }

    [Fact]
    public void Propulsion_applies_only_increased_cast_speed_once()
    {
        var mods = SupportsPoe2.Modifiers(Nova(), [(Support(4179, new() {
            ["base_cast_speed_+%"] = 40, ["support_multicast_cast_speed_+%_final"] = -30,
            ["cast_speed_additive_modifiers_also_apply_to_projectile_speed_at_%_value"] = 75 }), 1)]);
        Assert.Equal(1.3, mods.ProjectileSpeedMultiplier, 6);
    }
}
