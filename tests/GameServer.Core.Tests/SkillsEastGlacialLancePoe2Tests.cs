using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Glacial Lance at its first and last level (InstanceSessionPoe2.GlacialLance.cs).</summary>
public class SkillsEastGlacialLancePoe2Tests
{
    const string Lance = "GlacialLancePlayer";

    static int Cells(int level, int set) => (int)InstanceSessionPoe2.AreaCells(Data(Lance, level, set, "active_skill_base_area_of_effect_radius"));

    static InstanceSessionPoe2 Fight(int level, int seed, bool charged, params (int X, int Y)[] at)
    {
        var s = InFight(Lance, level, seed, [.. at.Select(c => Still(c.X, c.Y))]);
        s.GroundEffectsEnabled = true;
        if (charged) s.GainCharges(ChargeTypePoe2.Frenzy, 2, 0.9);
        return s;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_lance_has_its_levels_share_and_the_explosion_its_own()
    {
        if (!Ready) return;
        DealsItsShare(Lance, 0, (level, k) => Use(Fight(level, k, false, (215, 200)), 1, 4, x: 25, monsters: 1).Single().Life);
        DealsItsShare(Lance, 1, (level, k) => Use(Fight(level, k, true, (215, 200)), 1, 4, x: 25, monsters: 1).Skip(1).Single().Life);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_pierces_and_strikes_nothing_beside_its_way(int level)
    {
        if (!Ready) return;
        int beside = 200 + Cells(level, 0) + 2;
        var lost = Use(Fight(level, 1, false, (210, 200), (220, 200), (215, beside)), 1, 9, x: 25, monsters: 3);
        Assert.Equal([0, 1], lost.Select(l => l.Monster));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Its_fragments_chill_what_is_near_for_their_duration(int level)
    {
        if (!Ready) return;
        double seconds = Data(Lance, level, 0, "base_skill_effect_duration") / 1000.0, first = 0, last = 0;
        int near = 200 + Cells(level, 0) - 1;
        var s = Fight(level, 1, false, (215, near), (215, near + 12));
        Use(s, 1, 10, x: 25, each: t =>
        {
            if (s.MonsterChillSlow(0, t) > 0) (first, last) = (first == 0 ? t : first, t);
            Assert.Equal(0, s.MonsterChillSlow(1, t));
        });
        Assert.InRange(last - first, seconds - 0.3, seconds + 0.6);   // the ground's ticks and its chill's own remainder
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void With_a_Frenzy_Charge_they_explode_a_second_later(int level)
    {
        if (!Ready) return;
        double after = Data(Lance, level, 0, "base_secondary_skill_effect_duration") / 1000.0;
        int edge = 200 + Cells(level, 1);
        var s = Fight(level, 1, true, (215, 200), (215, edge - 1), (215, edge + 7));
        var lost = Use(s, 1, 9, x: 25, monsters: 3);
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Frenzy, 1.5));
        Assert.Equal(2, lost.Count(l => l.Monster == 0));
        Assert.Single(lost, l => l.Monster == 1);
        Assert.DoesNotContain(lost, l => l.Monster == 2);
        var own = lost.Where(l => l.Monster == 0).ToList();
        // A fragment near it was passed a little before or after the lance reached it.
        Assert.InRange(own[1].At - own[0].At, after - 0.15, after + 0.15);
    }
}
