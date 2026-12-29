using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Rain of Arrows (InstanceSessionPoe2.ArrowRain.cs) and Vine Arrow (InstanceSessionPoe2.VineArrow.cs) at their first and last level.</summary>
public class SkillsEastBowRainsPoe2Tests
{
    const string Rain = "RainOfArrowsPlayer", Vine = "VineArrowPlayer", Poisoner = "PoisonBurstArrowPlayer";
    static uint Second => InstanceGemsPoe2.GemSkillId(1);

    // 21 enemies in the rain's area, too far apart for one arrow to strike two: with 1.2 s between two arrows at the same one there is always one
    // to send the next to, so each arrow is one loss of life.
    static (int, int)[] Grid() => [.. from x in Enumerable.Range(-2, 5) from y in Enumerable.Range(-2, 5) where x * x + y * y <= 5 select (240 + 14 * x, 200 + 14 * y)];

    static InstanceSessionPoe2 RainFight(int level, int seed, params (int X, int Y)[] at)
    {
        var s = InFight(Rain, level, seed, [.. at.Select(c => Still(c.X, c.Y))]);
        s.StormRandom = new(seed);
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Rain_of_Arrows_lets_an_arrow_fall_on_an_enemy_at_its_pace_and_a_Frenzy_Charge_brings_more(int level)
    {
        if (!Ready) return;
        int arrows = Data(Rain, level, 0, "base_number_of_projectiles");
        // The gem's own attack speed slows its rain too (ArrowRainSpeedPoe2Tests).
        double apart = Data(Rain, level, 0, "rain_of_arrows_delay_per_arrow") / 1000.0 / (1 + Gem(Rain).At(level)!.Combat!.AttackSpeed / 100.0), again = Data(Rain, level, 0, "rain_of_arrows_target_delay_ms") / 1000.0;
        var grid = Grid();
        Assert.True(grid.Length * apart > again);
        foreach (int charges in new[] { 0, 1, 3 })
        {
            var s = RainFight(level, 1, grid);
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Frenzy, charges, 0.9);
            var lost = Use(s, 1, 20, x: 40, monsters: grid.Length);
            int more = charges == 0 ? arrows : (int)(arrows * (1 + Data(Rain, level, 0, "rain_of_arrows_projectile_count_multiplier_per_frenzy_charge") / 100.0));
            Assert.Equal(more, lost.Count);
            Assert.InRange((lost[^1].At - lost[0].At) / (more - 1), apart * 0.98, apart * 1.02);
            Assert.Equal(Math.Max(0, charges - 1), s.Charges(ChargeTypePoe2.Frenzy, 5));
            // None is chosen again before its time.
            foreach (var one in lost.GroupBy(l => l.Monster))
                Assert.All(one.Zip(one.Skip(1)), p => Assert.True(p.Second.At - p.First.At > again - 0.02));
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Rain_of_Arrows_arrows_have_their_levels_share()
    {
        if (!Ready) return;
        DealsItsShare(Rain, 0, (level, k) => Use(RainFight(level, k, (240, 200)), 1, 5, x: 40, monsters: 1)[0].Life);
    }

    [Fact]
    public void Rain_of_Arrows_falls_in_its_area_alone_and_a_new_rain_ends_the_old()
    {
        if (!Ready) return;
        int beyond = (int)(InstanceSessionPoe2.AreaCells(Data(Rain, 1, 0, "active_skill_base_area_of_effect_radius")) + InstanceSessionPoe2.AreaCells(Data(Rain, 1, 0, "active_skill_base_secondary_area_of_effect_radius"))) + 8;
        Assert.Empty(Use(RainFight(1, 1, (240, 200 + beyond)), 1, 6, x: 40, monsters: 1));
        var grid = Grid();
        var s = RainFight(1, 1, grid);
        int first = Use(s, 1, 4, x: 40, monsters: grid.Length).Count, second = Use(s, 4, 12, x: 40, monsters: grid.Length).Count, all = Data(Rain, 1, 0, "base_number_of_projectiles");
        Assert.InRange(first, 5, all - 5);
        Assert.InRange(first + second, all + 5, 2 * all - 5);
    }

    static InstanceSessionPoe2 VineFight(int level, int seed, params (int X, int Y)[] at) => InFight([Vine, Poisoner], level, seed, [.. at.Select(c => Still(c.X, c.Y))]);

    static double PerSecond(int level) => Gem(Vine).At(level)!.Combat!.Sets!.First(s => s.Set == 1).Dot["chaos"] / 60.0;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Vine_Arrows_plant_slows_and_hurts_what_is_near_it_until_it_goes(int level)
    {
        if (!Ready) return;
        double near = InstanceSessionPoe2.AreaCells(Data(Vine, level, 1, "active_skill_base_area_of_effect_radius")), lasts = Data(Vine, level, 0, "base_skill_effect_duration") / 1000.0;
        // One by the plant but out of the arrow's own area, one out of the vines' reach.
        var s = VineFight(level, 1, (230, 200 + (int)near - 3), (230, 200 + (int)near + 12));
        double free = s.MonsterMoveSpeed(0, 0.9);
        var held = new List<double>();
        var lost = Use(s, 1, 5, x: 30, monsters: 2, each: t => { if (s.VinePlants.Any(p => p.Holds.Contains(0))) held.Add(t); });
        Assert.Equal([0], Assert.Single(s.VinePlants).Holds);
        Assert.Equal(1 + Data(Vine, level, 1, "active_skill_base_slow_debuff_movement_speed_+%_final") / 100.0, s.MonsterMoveSpeed(0, 5) / free, 3);
        Assert.Equal(free, s.MonsterMoveSpeed(1, 5), 6);
        Assert.DoesNotContain(lost, l => l.Monster == 1);
        double before = s.MonsterLife(0);
        for (double t = 5; t < 9; t += 0.01) s.Tick(t);
        Assert.InRange((before - s.MonsterLife(0)) / 4, PerSecond(level) * 0.95 - 0.5, PerSecond(level) * 1.05 + 0.5);
        for (double t = 9; t < held[0] + lasts - 0.05; t += 0.01) s.Tick(t);
        Assert.Single(s.VinePlants);
        for (double t = held[0] + lasts - 0.05; t < held[0] + lasts + 0.2; t += 0.01) s.Tick(t);
        Assert.Empty(s.VinePlants);
        Assert.Equal(free, s.MonsterMoveSpeed(0, held[0] + lasts + 0.2), 6);
        before = s.MonsterLife(0);
        for (double t = held[0] + lasts + 0.2; t < held[0] + lasts + 2; t += 0.01) s.Tick(t);
        Assert.Equal(before, s.MonsterLife(0));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_poisoned_plant_deals_the_poisons_share_more_and_the_oldest_plant_goes_over_the_limit(int level)
    {
        if (!Ready) return;
        double near = InstanceSessionPoe2.AreaCells(Data(Vine, level, 1, "active_skill_base_area_of_effect_radius"));
        var s = VineFight(level, 1, (230, 200 + (int)near - 3));
        Use(s, 1, 4, x: 30);
        object plant = ((System.Collections.IList)Field(s, "_vinePlants")!)[0]!;
        double poison = PerSecond(level) * 4, share = 1 + Data(Vine, level, 1, "poison_vine_arrow_vine_stored_poison_damage_+%_final") / 100.0;
        ((List<(double, double, int)>)plant.GetType().GetField("Poisons")!.GetValue(plant)!).Add((poison, 7, 1));
        double Rate(double from, double to)
        {
            for (double t = from - 0.5; t < from; t += 0.01) s.Tick(t);
            double before = s.MonsterLife(0);
            for (double t = from; t < to; t += 0.01) s.Tick(t);
            return (before - s.MonsterLife(0)) / (to - from);
        }
        Assert.InRange(Rate(4.6, 6.6), (PerSecond(level) + poison * share) * 0.95 - 1, (PerSecond(level) + poison * share) * 1.05 + 1);
        Assert.InRange(Rate(7.6, 9.6), PerSecond(level) * 0.95 - 1, PerSecond(level) * 1.05 + 1);

        // "poisons_can_stack_infinitely_on_self" (VineArrowBloom.ot): all its poisons count, whatever the limit of who inflicts them.
        var several = VineFight(level, 1, (230, 200));
        Use(several, 1, 4, x: 30);
        for (int k = 0; k < 2; k++) Use(several, 4 + k, 4.9 + k, target: 0, skill: Second);
        object bloom = ((System.Collections.IList)Field(several, "_vinePlants")!)[0]!;
        var on = ((List<(double PerSecond, double Until, int Limit)>)bloom.GetType().GetField("Poisons")!.GetValue(bloom)!).Where(x => x.Until > 5.9).ToList();
        Assert.True(on.Count > 1);
        Assert.Equal(on.Sum(x => x.PerSecond), (double)bloom.GetType().GetMethod("Rate")!.Invoke(bloom, [5.9])!, 6);

        // An arrow that poisons where the plant stands poisons it.
        var other = VineFight(level, 1, (230, 200));
        Use(other, 1, 4, x: 30);
        Use(other, 4, 5.2, target: 0, skill: Second);
        object there = ((System.Collections.IList)Field(other, "_vinePlants")!)[0]!;
        Assert.NotEmpty((List<(double, double, int)>)there.GetType().GetField("Poisons")!.GetValue(there)!);

        int limit = Data(Vine, level, 0, "number_of_vine_arrow_pod_allowed");
        var many = VineFight(level, 1, (100, 100));
        for (int k = 0; k <= limit; k++) Use(many, 1 + 2 * k, 3 + 2 * k, x: 20 + 5 * k);
        Assert.Equal(limit, many.VinePlants.Count);
        Assert.DoesNotContain((220, 200), many.VinePlants.Select(p => p.Cell));
    }

    [Fact]
    public void Vine_Arrows_impact_has_its_levels_share()
    {
        if (!Ready) return;
        DealsItsShare(Vine, 0, (level, k) => Use(VineFight(level, k, (230, 200)), 1, 4, x: 30, monsters: 1)[0].Life);
    }
}
