using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Volcano (InstanceSessionPoe2.Volcano.cs): what its text says, with the real game data at its first and last level.</summary>
public class VolcanoPoe2Tests
{
    static InstanceSessionPoe2 Raised(int level, double hold, double until, params Poe2Monster[] monsters)
    {
        var s = Fight("VolcanoPlayer", level, monsters, CharacterClass.Druid);
        Use(s, 1, until, 40, hold: hold);
        return s;
    }

    // Use time 0.8 s: the first stage after half of it, one more with each further use time, four at most.
    [Theory]
    [InlineData(0.3, 0)]
    [InlineData(0.41, 1)]
    [InlineData(1.19, 1)]
    [InlineData(1.21, 2)]
    [InlineData(2.81, 4)]
    [InlineData(9, 4)]
    public void Stages_come_with_the_time_held(double held, int stages) =>
        Assert.Equal(stages, VolcanoPoe2.Stages(held, 0.8, 0.5, 1, 4));

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_stands_eight_seconds_where_it_was_aimed_and_needs_a_stage(int level)
    {
        if (!Ready) return;
        Assert.Empty(Raised(level, 0.2, 2).Volcanoes);
        var s = Raised(level, 0.6, 2);
        Assert.Equal([(240, 200)], s.Volcanoes);
        Run(s, 2, 9.4);
        Assert.Single(s.Volcanoes);
        Run(s, 9.4, 9.9);
        Assert.Empty(s.Volcanoes);
    }

    // The eruption: +150 % for each further stage, so four stages hit for 5.5 times one stage's. The monster on the volcano is
    // out of the projectiles' reach, which land 5 cells away at the nearest and are not there yet.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Holding_longer_makes_the_eruption_more_violent(int level)
    {
        if (!Ready) return;
        double Hit(double hold)
        {
            var s = Raised(level, hold, 1 + hold + 0.07, Still(240, 200, level: 1));
            return Lost(s, 0);
        }
        double one = Hit(0.6), four = Hit(3.2);
        Assert.True(one > 0);
        Assert.InRange(four / one, 5.5 * 0.6, 5.5 * 1.6);   // each a roll of the gem's own range (4-6)
    }

    // A ring of monsters where the projectiles land: the volcano goes on hurting them after the eruption, for its duration only.
    static Poe2Monster[] Ring => [.. Enumerable.Range(0, 24).Select(k => Still(240 + (int)(18 * Math.Cos(k * Math.PI / 12)), 200 + (int)(18 * Math.Sin(k * Math.PI / 12)), level: 1))];

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_throws_projectiles_while_it_stands(int level)
    {
        if (!Ready) return;
        var s = Raised(level, 0.6, 3.5, Ring);
        double Sum() => Enumerable.Range(0, 24).Sum(i => Lost(s, i));
        double early = Sum();
        Run(s, 3.5, 11);
        double all = Sum();
        Assert.True(all > early);
        Run(s, 11, 16);
        Assert.Equal(all, Sum());
    }

    // The slam's own set has 3 projectiles at level 1 and 5 at 20, the volcano itself one at a time.
    [Theory]
    [InlineData(1, 3)]
    [InlineData(20, 5)]
    public void A_slams_spray_has_the_projectiles_of_its_own_set(int level, int count)
    {
        if (!Ready) return;
        var s = Raised(level, 0.6, 1.7);
        object volcano = ((System.Collections.IEnumerable)WornStats.Get(s, "_volcanoes")!).Cast<object>().Single();
        int Thrown() => Convert.ToInt32(volcano.GetType().GetProperty("Thrown")?.GetValue(volcano) ?? volcano.GetType().GetField("Thrown")!.GetValue(volcano));
        int before = Thrown();
        WornStats.Call(s, "SlamVolcanoes", (240, 200), 10.0, 1.7);
        Assert.Equal(count, Thrown() - before);
    }

    // "Slamming it will cause another Projectile spray", ten times at most.
    [Fact]
    public void A_slam_makes_it_throw_more_and_the_tenth_ends_it()
    {
        if (!Ready) return;
        var slam = typeof(InstanceSessionPoe2).GetMethod("SlamVolcanoes", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        double Total(int slams, (int, int) at)
        {
            var s = Raised(20, 0.6, 2, Ring);
            for (int k = 0; k < slams; k++) slam.Invoke(s, [at, 10.0, 2.0]);
            Assert.Equal(slams < 10 || at != (240, 200) ? 1 : 0, s.Volcanoes.Count);
            Run(s, 2, 4);
            return Enumerable.Range(0, 24).Sum(i => Lost(s, i));
        }
        double none = Total(0, (240, 200));
        Assert.True(Total(5, (240, 200)) > none);
        Assert.Equal(none, Total(5, (300, 200)));
        Total(10, (240, 200));
    }

    [Fact]
    public void Projectiles_land_between_five_cells_and_the_radius()
    {
        var (cells, speed) = VolcanoPoe2.Landing(77, 2, 5, 0, 200, 27);
        Assert.Equal(200, cells.Count);
        Assert.InRange(speed, 0.8, 1.2);
        Assert.All(cells, c => Assert.InRange(Math.Sqrt(c.X * c.X + c.Y * c.Y), 0, 27));
        Assert.True(cells.Count(c => c.X * c.X + c.Y * c.Y > 25) > 190);
        Assert.Equal(cells, VolcanoPoe2.Landing(77, 2, 5, 0, 200, 27).Cells);
        Assert.NotEqual(cells, VolcanoPoe2.Landing(77, 2, 5, 1, 200, 27).Cells);
    }

    // Its throws over a pause are not made up for in one burst.
    [Fact]
    public void It_throws_nothing_while_the_client_is_paused()
    {
        if (!Ready) return;
        double Sum(InstanceSessionPoe2 s) => Enumerable.Range(0, 24).Sum(i => Lost(s, i));
        InstanceSessionPoe2 plain = Raised(20, 0.6, 3.5, Ring), paused = Raised(20, 0.6, 3.5, Ring);
        paused.Handle(Convert.FromHexString("01FF0001"), 3.5);
        double before = Sum(paused);
        Run(paused, 3.53, 23.48);
        Assert.Equal(before, Sum(paused));
        paused.Handle(Convert.FromHexString("01FF0000"), 23.5);
        Run(plain, 3.53, 4.5);
        Run(paused, 23.53, 24.5);
        Assert.InRange(Sum(paused), Sum(plain) * 0.6, Sum(plain) * 1.6);
        Run(paused, 24.5, 29.4);
        Assert.Single(paused.Volcanoes);
        Run(paused, 29.4, 29.9);
        Assert.Empty(paused.Volcanoes);
    }
}
