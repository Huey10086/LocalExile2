using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Thunderous Leap at its first and last level: the leap of AttackShapePoe2.Leap (InstanceSessionPoe2.Attacks.cs).</summary>
public class SkillsEastThunderousLeapPoe2Tests
{
    const string Leap = "ThunderousLeapPlayer";

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_lands_at_the_cell_aimed_at_and_its_shockwave_strikes_all_within_its_radius_once(int level)
    {
        if (!Ready) return;
        int radius = (int)InstanceSessionPoe2.AreaCells(Data(Leap, level, 0, "active_skill_base_area_of_effect_radius"));
        var s = InFight(Leap, level, 1, Still(240, 200 + radius - 1), Still(240 + radius - 1, 200), Still(240, 200 - radius - 9), Still(206, 200 + radius));
        var way = new List<(double At, int X)>();
        var lost = Use(s, 1, 4, x: 40, monsters: 4, each: t => way.Add((t, s.PlayerCellAt(t).X)));
        // It strikes as it lands there; the clip then runs on (ClipMovesPoe2Tests: 7.7 cells).
        Assert.InRange(way.MinBy(w => Math.Abs(w.At - lost[0].At)).X, 239, 241);
        if (PresetWorldPoe2.Clips.HasMoveEnds) Assert.InRange(way[^1].X, 246, 249);
        else Assert.InRange(way[^1].X, 239, 241);
        // Aimed farther than it reaches, it goes as far as the spear and its attack_maximum_action_distance_+ do.
        var far = InFight(Leap, level, 1, Still(300, 300));
        Use(far, 1, 4, x: 95);
        Assert.InRange(far.PlayerCellAt(4).X - 200, Data(Leap, level, 0, "attack_maximum_action_distance_+") + 1, Data(Leap, level, 0, "attack_maximum_action_distance_+") + 30);
        Assert.Equal([0, 1], lost.Select(l => l.Monster).Order());
        Assert.Single(lost.Select(l => l.At).Distinct());
        Assert.True(lost[0].At >= 1 + Data(Leap, level, 0, "skill_minimum_use_time_ms") / 1000.0 / 2);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void It_has_its_levels_share_and_most_of_it_is_lightning()
    {
        if (!Ready) return;
        DealsItsShare(Leap, 0, (level, k) => Use(InFight(Leap, level, k, Still(240, 200)), 1, 4, x: 40, monsters: 1)[0].Life);
        foreach (int level in new[] { 1, 20 })
        {
            double Struck(Poe2DamageType? lowered, int seed)
            {
                var s = InFight(Leap, level, seed, Still(240, 200));
                s.CombatRules = true;
                s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
                if (lowered is { } type) ((Dictionary<(int, Poe2DamageType, bool), (double, double)>)Field(s, "_exposed")!)[(0, type, false)] = (50, 99);
                return Use(s, 1, 4, x: 40, monsters: 1).Sum(l => l.Life);
            }
            double plain = Mean(k => Struck(null, k)), part = Data(Leap, level, 0, "active_skill_base_physical_damage_%_to_convert_to_lightning") / 100.0;
            Assert.InRange(Mean(k => Struck(Poe2DamageType.Lightning, k)) / plain, 1 + part * 0.5 - 0.05, 1 + part * 0.5 + 0.05);
            Assert.InRange(Mean(k => Struck(Poe2DamageType.Cold, k)) / plain, 0.97, 1.03);
        }
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void It_shocks_twice_as_often_as_its_lightning_would(int level)
    {
        if (!Ready) return;
        double hit = Mean(k => Use(Weighed(InFight(Leap, level, k, Still(240, 200))), 1, 4, x: 40, monsters: 1)[0].Life), part = Data(Leap, level, 0, "active_skill_base_physical_damage_%_to_convert_to_lightning") / 100.0;
        double threshold = hit;
        double chance = hit * part / threshold * Poe2AilmentConstants.ShockChanceMultiplier / 100 * (1 + Data(Leap, level, 0, "active_skill_shock_chance_+%_final") / 100.0);
        Assert.InRange(chance, 0.1, 0.9);
        int shocked = Enumerable.Range(1, 400).Count(k =>
        {
            var s = Weighed(InFight(Leap, level, k, Still(240, 200)));
            AilmentThreshold(s, threshold);
            Use(s, 1, 2.6, x: 40);
            return ShockUntil(s, 0) > 2.6;
        });
        Assert.InRange(shocked / 400.0, chance - 0.07, chance + 0.07);
    }
}
