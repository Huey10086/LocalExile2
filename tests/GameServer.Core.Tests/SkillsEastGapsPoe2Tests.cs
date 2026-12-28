using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Parts of the texts of Gas Arrow and Rapid Assault that no other test proves.</summary>
public class SkillsEastGapsPoe2Tests
{
    const string Gas = "GasArrowPlayer", Stabs = "RapidAssaultPlayer", Leap = "ThunderousLeapPlayer";
    static uint Second => InstanceGemsPoe2.GemSkillId(1);

    // 20 % of its first radius a second, 80 % at most.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Gas_Arrows_cloud_grows_a_fifth_a_second(int level)
    {
        if (!Ready) return;
        Assert.Equal((20, 80), (Data(Gas, level, 1, "active_skill_ground_effect_radius_+%_final_per_second"), Data(Gas, level, 1, "active_skill_ground_effect_radius_+%_final_per_second_max")));
        double first = InstanceSessionPoe2.AreaCells(Data(Gas, level, 0, "active_skill_base_area_of_effect_radius")), came = 0;
        var s = InFight(Gas, level, 1, Still(215, 200));
        var seen = new List<(double After, double Radius)>();
        Use(s, 1, 6, x: 15, each: t =>
        {
            if (s.GasClouds(t) is not [var cloud]) return;
            if (came == 0) came = t;
            seen.Add((t - came, cloud.Radius));
        });
        Assert.NotEmpty(seen);
        Assert.All(seen, c => Assert.InRange(c.Radius / first, 1 + 0.2 * c.After - 0.01, 1 + 0.2 * c.After + 0.01));
    }

    // Its hit reaches as far as its radius, its gas what the cloud has grown to: the one beyond the first radius is poisoned later.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Gas_Arrows_gas_reaches_what_its_hit_does_not(int level)
    {
        if (!Ready) return;
        int radius = (int)InstanceSessionPoe2.AreaCells(Data(Gas, level, 0, "active_skill_base_area_of_effect_radius"));
        var s = InFight(Gas, level, 1, Still(215, 200), Still(215, 200 + radius - 1), Still(215, 200 + (int)(radius * 1.45)), Still(215, 200 + radius * 2 + 4));
        var lost = Use(s, 1, 6, x: 15, monsters: 4);
        double First(int monster) => lost.First(l => l.Monster == monster).At;
        Assert.InRange(First(1) - First(0), 0, 0.02);
        Assert.InRange(First(2) - First(0), 1.4, 2.8);
        Assert.DoesNotContain(lost, l => l.Monster == 3);
    }

    // All of the explosion is fire, and none of the impact.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Gas_Arrows_explosion_is_all_fire(int level)
    {
        if (!Ready) return;
        int beside = 200 + (int)InstanceSessionPoe2.AreaCells(Data(Gas, level, 0, "active_skill_base_area_of_effect_radius")) + 1;
        double Blast(int seed, bool lowered)
        {
            var s = Weighed(InFight([Gas, "DetonatingArrowPlayer"], level, seed, Still(215, 200), Still(215, beside)));
            if (lowered) Lower(s, 1, Poe2DamageType.Fire);
            Use(s, 1, 2.2, x: 15);
            return Use(s, 2.2, 4.8, target: 0, monsters: 2, skill: Second).Where(l => l.Monster == 1).Select(l => (double)l.Life).DefaultIfEmpty(0).Max();
        }
        double Impact(int seed, bool lowered)
        {
            var s = Weighed(InFight(Gas, level, seed, Still(215, 200)));
            if (lowered) Lower(s, 0, Poe2DamageType.Fire);
            return Use(s, 1, 2.5, x: 15, monsters: 1)[0].Life;
        }
        Assert.InRange(Mean(k => Blast(k, true)) / Mean(k => Blast(k, false)), 1.47, 1.53);
        Assert.InRange(Mean(k => Impact(k, true)) / Mean(k => Impact(k, false)), 0.98, 1.02);
    }

    // Spearheads explode in their area, and what they hit bleeds.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Rapid_Assaults_spearheads_explode_as_far_as_their_radius_and_make_it_bleed(int level)
    {
        if (!Ready) return;
        int radius = (int)InstanceSessionPoe2.AreaCells(Data(Stabs, level, 2, "active_skill_base_area_of_effect_radius"));
        // The leap's own blow is told apart by the same fight without a spearhead.
        (HashSet<int> Struck, bool Bleeds) Fight(bool stabbed)
        {
            var s = InFight([Stabs, Leap], level, 1, Still(206, 200), Still(206, 200 + radius - 2), Still(206, 200 + radius + 7));
            if (stabbed) Use(s, 1, 4, target: 0);
            for (double t = 4; t < 20; t += 0.05) s.Tick(t);
            bool bleeds = false;
            var lost = Use(s, 20, 24, target: 0, monsters: 3, skill: Second, each: t => bleeds |= (bool)Call(s, "HasBuff", s.MonsterId(1), "bleeding", t)!);
            return ([.. lost.Where(l => l.Monster > 0).Select(l => l.Monster)], bleeds);
        }
        var with = Fight(true);
        var without = Fight(false);
        Assert.Contains(1, with.Struck);
        Assert.DoesNotContain(2, with.Struck.Except(without.Struck));
        Assert.Equal((true, false), (with.Bleeds, without.Bleeds));
    }
}
