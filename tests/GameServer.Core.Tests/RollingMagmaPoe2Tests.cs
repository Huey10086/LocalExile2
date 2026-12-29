using GameServer.Core.Protocol.Instance;
using Xunit;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Rolling Magma: thrown 25 cells far, it bounces on by 2r + 3 cells, r being 40 % of the leg before
/// (InstanceSessionPoe2.RollingMagma.cs). The player stands at (200, 200) and throws along x.</summary>
public class RollingMagmaPoe2Tests
{
    const string Magma = "RollingMagmaPlayer";

    static InstanceSessionPoe2 Thrower(int level, params Poe2Monster[] monsters) =>
        InFight(Magma, level, MiddleDice, monsters);

    [Theory]
    [InlineData(25.0, 10, 23)]
    [InlineData(17.0, 7, 17)]       // a leg of 17 cells is followed by its like
    [InlineData(23.0, 9, 21)]
    public void A_leg_follows_from_the_one_before(double leg, int least, int cells) =>
        Assert.Equal((least, cells), InstanceSessionPoe2.MagmaBounce(leg, 40));

    [Theory]
    [Trait("Confirms", Magma)]
    [InlineData(1, 3)]
    [InlineData(20, 5)]
    public void The_ball_comes_down_once_more_than_it_chains(int level, int chains)
    {
        if (!Ready) return;
        // It comes down at 225, 242, 259 and so on: the first stands between two impacts, the second near the last alone.
        var s = Thrower(level, Still(233, 200), Still(225 + 17 * chains + 10, 200), Still(240, 260));
        var hits = Use(s, 1, 6, x: 30, monsters: 3);
        Assert.DoesNotContain(hits, h => h.Monster == 2);
        double[] first = [.. hits.Where(h => h.Monster == 0).Select(h => h.At)];
        Assert.True(first.Length >= 2, $"{first.Length} impacts on the first");
        Assert.All(first.Zip(first.Skip(1)), p => Assert.InRange(p.Second - p.First, 0.512 - 0.04, 0.512 + 0.04));
        double last = Assert.Single(hits.Where(h => h.Monster == 1).Select(h => h.At).TakeLast(1));
        Assert.InRange(last - first[0], chains * 0.512 - 0.05, chains * 0.512 + 0.05);       // number_of_chains
    }

    [Theory]
    [Trait("Confirms", Magma)]
    [InlineData(4)]
    [InlineData(48)]
    public void It_is_thrown_as_far_whatever_the_aim(int aim)
    {
        if (!Ready) return;
        var near = Thrower(20, Still(225, 200));
        Assert.Equal(Use(near, 1, 6, x: 25, monsters: 1).Select(h => Math.Round(h.At, 2)), Use(Thrower(20, Still(225, 200)), 1, 6, x: aim, monsters: 1).Select(h => Math.Round(h.At, 2)));
        // On its way it strikes nobody: one at 5 cells is out of the first impact's area.
        Assert.Empty(Use(Thrower(20, Still(203, 200)), 1, 6, x: aim, monsters: 1));
    }

    // "Impacts on Volcanos will activate them as though they were Slammed": the tenth slam ends one, long before its 8 seconds do.
    [Theory]
    [Trait("Confirms", Magma)]
    [InlineData(0, 1)]
    [InlineData(5, 0)]
    public void Its_impacts_slam_a_Volcano(int throws, int left)
    {
        if (!Ready) return;
        var s = SkillsWestWorldPoe2.Fight(Magma, 20, [Still(290, 290)], GameServer.Core.Accounts.CharacterClass.Druid, null, "VolcanoPlayer");
        SkillsWestWorldPoe2.Use(s, 1, 2, 40, hold: 0.6, slot: 1);
        Assert.Equal([(240, 200)], s.Volcanoes);
        double now = 2;
        for (int k = 0; k < throws; k++, now += 0.9) SkillsWestWorldPoe2.Use(s, now, now + 0.9, 40);
        for (; now < 7.5; now += 0.02) s.Tick(now);
        Assert.Equal(left, s.Volcanoes.Count);
    }
}
