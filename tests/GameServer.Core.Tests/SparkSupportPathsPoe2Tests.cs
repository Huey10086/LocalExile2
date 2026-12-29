using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class SparkSupportPathsPoe2Tests : SkillSurveyKitPoe2
{
    // Concentric rings test distance without prescribing the angles of wandering sparks.
    static IEnumerable<Poe2Monster> Ring(int radius, int count) =>
        Enumerable.Range(0, count).Select(k => Still(200 + (int)Math.Round(radius * Math.Cos(k * Math.Tau / count)),
            200 + (int)Math.Round(radius * Math.Sin(k * Math.Tau / count)), Many));

    static InstanceSessionPoe2 Cast(string? support, bool geometry, params Poe2Monster[] targets)
    {
        var s = WithMana(Leveled("Spark", support, 1, targets));
        s.ProjectileGeometry = geometry;
        s.SparkPaths = true;
        SkillsWestWorldPoe2.Use(s, 1, 4, 100);
        Assert.NotEmpty(s.LastSparks);
        return s;
    }

    [Theory]
    [InlineData("Chain I")]
    [InlineData("Chain II")]
    [InlineData("Fork")]
    public void A_supported_volley_can_reach_more_targets_than_it_fired_sparks(string support)
    {
        if (!HitSupports || !ProjectileContinuationPoe2.Enabled) return;
        // A dense pack in the fan rather than rings: the nine initial projectiles need
        // nine distinct targets before a continuation can be distinguished by this count.
        var targets = (from x in Enumerable.Range(0, 9)
                       from y in Enumerable.Range(-6, 13)
                       select Still(208 + 4 * x, 200 + 4 * y, Many)).ToArray();
        int Struck(InstanceSessionPoe2 s) => Enumerable.Range(0, targets.Length).Count(i => s.MonsterLife(i) < Many);
        var plain = Cast(null, true, targets);
        var linked = Cast(support, true, targets);
        Assert.Equal(plain.LastSparks.Count, linked.LastSparks.Count);
        Assert.InRange(Struck(plain), 1, plain.LastSparks.Count);
        Assert.True(Struck(linked) > linked.LastSparks.Count,
            $"{support}, fired {linked.LastSparks.Count}, plain hit {Struck(plain)}, supported hit {Struck(linked)}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Phasing_skips_nearby_monsters_and_can_still_damage_distant_ones(bool geometry)
    {
        if (!HitSupports) return;
        const int near = 36, far = 100;
        var targets = Ring(24, near).Concat(Ring(80, far)).ToArray();
        var linked = Cast("Phasing", geometry, targets);
        Assert.All(Enumerable.Range(0, near), i => Assert.Equal(Many, linked.MonsterLife(i)));
        Assert.Contains(Enumerable.Range(near, far), i => linked.MonsterLife(i) < Many);
    }

    [Fact]
    public void A_legacy_spark_chains_off_the_first_monster_to_one_behind_the_player()
    {
        if (!HitSupports || !ProjectileContinuationPoe2.Enabled) return;
        var linked = Cast("Chain I", false, Still(200, 200, Many), Still(180, 200, Many));
        Assert.True(linked.MonsterLife(0) < Many);
        Assert.True(linked.MonsterLife(1) < Many);
    }
}
