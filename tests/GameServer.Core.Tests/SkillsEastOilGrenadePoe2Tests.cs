using GameServer.Core.World;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Oil Grenade at its first and last level (InstanceSessionPoe2.Oil.cs).</summary>
public class SkillsEastOilGrenadePoe2Tests
{
    const string Oil = "OilGrenadePlayer", Fire = "ExplosiveGrenadePlayer", Flash = "FlashGrenadePlayer";

    static uint Second => InstanceGemsPoe2.GemSkillId(1);
    static double Cells(int level) => InstanceSessionPoe2.AreaCells(Data(Oil, level, 0, "active_skill_base_area_of_effect_radius"));

    static InstanceSessionPoe2 Fight(int level, int seed, string? other, params (int X, int Y)[] at)
    {
        var s = InFight(other is null ? [Oil] : [Oil, other], level, seed, [.. at.Select(c => Still(c.X, c.Y))]);
        s.GroundEffectsEnabled = true;
        return s;
    }

    [Fact]
    public void Its_burst_has_its_levels_share()
    {
        if (!Ready) return;
        DealsItsShare(Oil, 0, (level, k) => Use(Fight(level, k, null, (225, 200)), 1, 4, x: 25, monsters: 1).Single().Life);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_bursts_where_it_strikes_an_enemy_and_else_when_its_fuse_is_through(int level)
    {
        if (!Ready) return;
        double At((int X, int Y) monster) => Use(Fight(level, 1, null, monster), 1, 5, x: 25, monsters: 1).Single().At;
        double struck = At((225, 200)), fuse = At((225, 200 + (int)Cells(level) - 1));
        Assert.True(struck < fuse - 0.3, $"{struck} {fuse}");
        Assert.InRange(fuse - 1, Data(Oil, level, 0, "base_skill_detonation_time") / 1000.0, Data(Oil, level, 0, "base_skill_detonation_time") / 1000.0 + 0.6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Oil_slows_and_exposes_what_it_covers_for_its_duration(int level)
    {
        if (!Ready) return;
        int radius = (int)Cells(level);
        double seconds = Data(Oil, level, 0, "base_secondary_skill_effect_duration") / 1000.0, came = 0, gone = 0;
        var s = Fight(level, 1, null, (225, 200), (225, 200 + radius + 4));
        Use(s, 1, 11, x: 25, each: t =>
        {
            Assert.Equal(1, s.MonsterMoveSpeed(1, t), 6);
            bool oiled = s.MonsterMoveSpeed(0, t) < 1;
            if (oiled && came == 0)
            {
                came = t;
                Assert.Equal(1 + Data(Oil, level, 0, "skill_base_oil_movement_speed_+%_final_to_apply") / 100.0, s.MonsterMoveSpeed(0, t), 6);
                foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning })
                    Assert.Equal(Data(Oil, level, 0, "skill_base_oil_exposure_-_to_total_elemental_resistance"), s.MonsterExposure(0, type, t));
            }
            if (!oiled && came > 0 && gone == 0) gone = t;
        });
        Assert.InRange(gone - came, seconds - 0.05, seconds + 1.5);   // the ground's last tick covers it a moment longer
        Assert.Empty(s.OilOnGround(11));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_burst_that_beats_a_boss_does_not_cover_him(bool beaten)
    {
        if (!Ready) return;
        var s = BossBeatenPoe2Tests.Boss(Fight(20, 1, null, (225, 200)), beaten);
        Use(s, 1, 4, x: 25);
        Assert.Equal((beaten, !beaten, !beaten), (s.MonsterLife(0) == 1, s.MonsterOiled(0, 4) < 1, s.MonsterExposure(0, Poe2DamageType.Fire, 4) > 0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_detonator_skill_lights_it_and_the_ignite_takes_the_slows_place(int level)
    {
        if (!Ready) return;
        // The one watched stands in the oil but outside the other grenade's area.
        int radius = (int)Cells(level), other = (int)InstanceSessionPoe2.AreaCells(Data(Fire, level, 0, "active_skill_base_area_of_effect_radius"));
        (InstanceSessionPoe2 Session, double Ignite) Then(string grenade, int seed)
        {
            var s = Fight(level, seed, grenade, (225, 200), (225, 200 + radius - 1));
            Use(s, 1, 3.2, x: 25);
            Use(s, 3.2, 7.2, x: 25, y: -other - 2, skill: Second);
            return (s, s.MonsterDots(1).Where(d => d.Key == "ignite").Sum(d => (double)d.PerSecond));
        }
        var (plain, none) = Then(Flash, 1);
        Assert.Equal(0, none);
        Assert.True(plain.MonsterMoveSpeed(1, 7.2) < 1);
        var (lit, some) = Then(Fire, 1);
        Assert.True(some > 0);
        Assert.Equal(1, lit.MonsterMoveSpeed(1, 7.2), 6);
        Assert.True(lit.MonsterExposure(1, Poe2DamageType.Fire, 7.2) > 0);
        // A fifth of that much fire damage a second (GameConstants ignite), of the grenade's own damage all turned to fire.
        double hit = Mean(k => Use(Fight(level, k, null, (225, 200)), 1, 4, x: 25, monsters: 1).Single().Life);
        double share = Data(Oil, level, 1, "skill_main_hand_total_attack_fire_damage_permyriad_to_add_as_unscalable_damage_to_oil_ground_ignite") / 10_000.0;
        Assert.InRange(some / hit, share * 0.2 * 0.9, share * 0.2 * 1.1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ignited_Ground_lights_it_too(int level)
    {
        if (!Ready) return;
        var s = Fight(level, 1, null, (225, 200));
        Use(s, 1, 3.2, x: 25);
        Assert.False(s.OilOnGround(3.2).Single().Burns);
        s.LayGround(new("IgnitedGround", 0, (225, 200), 3, 1, Hostile: false, Dot: []), 3.2);
        for (double t = 3.21; t < 4; t += 0.01) s.Tick(t);
        Assert.True(s.OilOnGround(4).Single().Burns);
        Assert.Contains(s.MonsterDots(0), d => d.Key == "ignite");
    }
}
