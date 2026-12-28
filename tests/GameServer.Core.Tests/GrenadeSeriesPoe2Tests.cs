using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Several grenades of one use are thrown one after another, each for a use of the cooldown (InstanceSessionPoe2.GrenadeSeries.cs).</summary>
[Collection(SharedState.Name)]
public class GrenadeSeriesPoe2Tests
{
    const string Support = "SupportMultishotPlayer";

    static T With<T>(bool series, Func<T> run)
    {
        bool before = InstanceSessionPoe2.GrenadeSeries;
        InstanceSessionPoe2.GrenadeSeries = series;
        try { return run(); }
        finally { InstanceSessionPoe2.GrenadeSeries = before; }
    }

    // When each grenade's burst strikes the enemy, the uses left right after the throws, and how long the action takes.
    static (List<double> Bursts, int Left, double Seconds) Throw(string gem, int level, bool series) => With(series, () =>
    {
        var s = Supported([gem], Support, level, 1, Still(220, 200));
        double seconds = 0;
        int left = -1;
        var hits = Use(s, 2, 8, x: 20, monsters: 1, each: t =>
        {
            if (seconds == 0) seconds = s.LastPlayerAction?.Seconds ?? 0;
            if (left < 0 && t >= 3.9) left = s.SkillUsesLeft(Skill, t) ?? -2;
        });
        return (hits.Select(h => h.At).ToList(), left, seconds);
    });

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Three_grenades_leave_one_after_another_and_spend_a_use_each(int level)
    {
        if (!Ready || !HasBolts) return;
        var together = Throw("ExplosiveGrenadePlayer", level, false);
        var series = Throw("ExplosiveGrenadePlayer", level, true);
        Assert.Equal(2, together.Left);
        Assert.Equal(0, series.Left);
        Assert.Equal(3, series.Bursts.Count);
        // Two throws of 30 % of the attack's time and one of all of it.
        Assert.InRange(series.Seconds / together.Seconds, 1.59, 1.61);
        Assert.InRange(series.Bursts[1] - series.Bursts[0], 0.3 * together.Seconds - 0.021, 0.3 * together.Seconds + 0.021);
        // Each leaves at the same share of its throw's time: the fuse is 3 s, the use at 2. The last throw is the slow one.
        double leaves = together.Bursts[0] - 5;
        Assert.InRange(leaves, 0, together.Seconds);
        Assert.InRange(series.Bursts[0] - 5, 0.3 * leaves - 0.021, 0.3 * leaves + 0.021);
        Assert.InRange(series.Bursts[2] - series.Bursts[1], 0.3 * together.Seconds + 0.7 * leaves - 0.021, 0.3 * together.Seconds + 0.7 * leaves + 0.021);
    }

    [Fact]
    public void A_grenade_with_one_use_is_thrown_once_whatever_the_support_adds()
    {
        if (!Ready || !HasBolts) return;
        var series = Throw("FlashGrenadePlayer", 1, true);
        Assert.Single(series.Bursts);
        Assert.Equal(0, series.Left);
        // No series, so not a shortened throw.
        Assert.InRange(series.Seconds / Throw("FlashGrenadePlayer", 1, false).Seconds, 0.99, 1.01);
    }

    // Three uses, of which one is spent already: two of the three grenades are thrown.
    [Fact]
    public void A_series_ends_with_the_last_use()
    {
        if (!Ready || !HasBolts) return;
        var (bursts, left) = With(true, () =>
        {
            var s = Supported(["ExplosiveGrenadePlayer"], Support, 1, 1, Still(220, 200));
            ((SkillCooldownsPoe2)Field(s, "_skillCooldowns")!).TrySpend(Skill, new(5000, 3, 0), 1.9);
            var hits = Use(s, 2, 6, x: 20, monsters: 1);
            return (hits.Count, s.SkillUsesLeft(Skill, 4));
        });
        Assert.Equal((2, 0), (bursts, left));
    }

    [Fact]
    public void Without_a_support_nothing_changes()
    {
        if (!Ready || !HasBolts) return;
        (List<Loss>, int?) One(bool series) => With(series, () =>
        {
            var s = InFight("ExplosiveGrenadePlayer", 20, 1, Still(220, 200));
            return (Use(s, 2, 6, x: 20, monsters: 1), s.SkillUsesLeft(Skill, 6));
        });
        var (off, on) = (One(false), One(true));
        Assert.Equal(off.Item1, on.Item1);
        Assert.Equal(off.Item2, on.Item2);
    }

    // 60 % of 100 less the distance: 48 degrees at 20 cells, 24 to a side; 12 at 80, and never less than 5.
    [Theory]
    [InlineData(20, 24.0)]
    [InlineData(80, 6.0)]
    [InlineData(120, 2.5)]
    public void The_later_grenades_scatter_less_the_farther_they_are_thrown(int cells, double side)
    {
        double most = 0;
        for (ushort sequence = 1; sequence < 400; sequence++)
        {
            var (x, y) = Poe2Projectiles.Scattered((200, 200), (200 + cells, 200), 60, new(sequence, 0, 0, 0, 7));
            Assert.InRange(Math.Sqrt((x - 200) * (x - 200) + (y - 200) * (y - 200)), cells - 1.5, cells + 1.5);
            most = Math.Max(most, Math.Abs(Math.Atan2(y - 200, x - 200)) * 180 / Math.PI);
        }
        double cell = Math.Atan2(1, cells) * 180 / Math.PI;
        Assert.InRange(most, side * 0.85 - cell, side + cell);
        Assert.Equal((200 + cells, 200), Poe2Projectiles.Scattered((200, 200), (200 + cells, 200), 0, new(1, 0, 0, 0, 7)));
    }

    [Theory]
    [InlineData("ExplosiveGrenadePlayer", 30, 3, 3)]
    [InlineData("FlashGrenadePlayer", 30, 1, 1)]
    [InlineData("OilGrenadePlayer", 30, 3, 3)]
    [InlineData("ToxicGrenadePlayer", 30, 3, 6)]
    [InlineData("ShockGrenadePlayer", 30, 3, 3)]
    [InlineData("ClusterGrenadePlayer", 35, 1, 1)]
    public void The_record_says_what_the_server_does(string gem, int share, int first, int last)
    {
        if (!Ready) return;
        foreach (var (level, uses) in new[] { (1, first), (20, last) })
        {
            (uint, int)[] series = [(InstanceSessionPoe2.SeriesFlagKey, 1), (InstanceSessionPoe2.SeriesShareKey, share), (InstanceSessionPoe2.SeriesCooldownKey, 1),
                (InstanceSessionPoe2.SeriesMostKey, uses), (InstanceSessionPoe2.SeriesAngleKey, 60)];
            (uint, int)[] Sent(bool on) => With(on, () => InstanceGemsPoe2.Skill(Gem(gem), level, 0)!.SkillStats!
                .Where(s => series.Any(x => x.Item1 == s.Key)).Select(s => (s.Key, s.Value)).ToArray());
            Assert.Equal(series, Sent(true));
            Assert.Empty(Sent(false));
        }
    }
}
