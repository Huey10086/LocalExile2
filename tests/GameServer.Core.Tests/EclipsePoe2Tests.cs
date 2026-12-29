using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Eclipse (InstanceSessionPoe2.Eclipse.cs) at its first and last gem level.</summary>
public class EclipsePoe2Tests
{
    const string Eclipse = "EclipsePlayer", Assault = "ShadowAssaultPlayer";

    static void Gain(InstanceSessionPoe2 s, double amount, double now) => _ = s.GainDarkness(amount, now).Count();

    static int Stat(InstanceSessionPoe2 s, string id) => (int)WornStats.Call(s, "DarknessStat", id)!;

    static double Drain(int level) => Gem(Eclipse).Effect.Stat(Gem(Eclipse).At(level)!.Combat, 0, "eclipse_base_darkness_drain_per_minute");

    // Thirty Darkness, and with `glory` the skill used at 1.
    static InstanceSessionPoe2 World(int level, bool glory = true, double until = 2)
    {
        var s = Fight(Eclipse, level, [Still(400, 400)], others: Assault);
        Run(s, 0.1, 0.8);
        s.BonusPlayerStats["maximum_darkness"] = 970;       // a thousand, to measure the drain with
        Gain(s, 1000, 0.8);
        s.FillGlory(0.9);
        if (!glory) Private(s).Clear();
        Use(s, 1, until, 5);
        return s;
    }

    static System.Collections.IDictionary Private(InstanceSessionPoe2 s) =>
        (System.Collections.IDictionary)typeof(InstanceSessionPoe2).GetField("_glory", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;

    static double Glory(InstanceSessionPoe2 s) => Private(s)[Eclipse] is { } held ? (double)held.GetType().GetField("Amount")!.GetValue(held)! : 0;

    // The client uses it on herself, and its action does not start without a target that lives (1.0.1: 0x141d99db0).
    [Fact]
    public void Its_action_has_her_as_its_target()
    {
        if (!Ready) return;
        var s = World(1, glory: false);
        s.FillGlory(3);
        var (x, y) = s.PlayerCellAt(3);
        var action = s.Handle(PresetWorldPoe2.UseOn(Slot(0), s.PlayerId, x, y), 3).Select(Convert.ToHexString).Single(m => m.StartsWith("01C8"));
        Assert.Contains(s.PlayerId.ToString("X8"), action[12..]);
    }

    [Theory]
    [Trait("Confirms", Eclipse)]
    [InlineData(1, 17)]
    [InlineData(20, 116)]
    public void Darkness_gained_is_its_Glory_and_it_needs_a_hundred(int level, int mana)
    {
        if (!Ready) return;
        Assert.Equal(mana, Gem(Eclipse).At(level)!.Combat!.Mana);
        Assert.False(World(level, glory: false).Eclipse.On);
        var s = World(level, glory: false);
        s.SpendDarkness(500, 2, []);
        Gain(s, 60, 2);
        Assert.Equal(60, Glory(s), 6);
        Use(s, 2.1, 3.5, 5);
        Assert.False(s.Eclipse.On);
        Gain(s, 60, 3.5);
        Assert.Equal(100, Glory(s), 6);
        Use(s, 3.6, 5, 5);
        Assert.True(s.Eclipse.On);
        Assert.Contains("eclipse", s.BuffsOn(s.PlayerId));
        // It gains none while it lasts, and four fifths less Darkness come.
        int had = s.CurrentDarkness;
        Assert.Equal(0, Glory(s));
        Gain(s, 100, 5);
        Assert.Equal(had + 20, s.CurrentDarkness);
        Assert.Equal(0, Glory(s));
    }

    // Nothing for three seconds, then the first rate, and the same again on top for each second.
    [Theory]
    [Trait("Confirms", Eclipse)]
    [InlineData(1, 552)]
    [InlineData(20, 438)]
    public void The_Darkness_drains_faster_and_faster_after_three_seconds(int level, int rate)
    {
        if (!Ready) return;
        Assert.Equal(rate, Drain(level));
        var s = World(level, until: 1.05);
        double on = 1.05;
        for (; !s.Eclipse.On && on < 3; on += 1 / 30.0) _ = s.Tick(on).Count();
        Run(s, on, on + 2.9);
        Assert.Equal((true, 0), s.Eclipse);
        Assert.Equal(1000, s.CurrentDarkness);
        for (int second = 0; second < 4; second++)
        {
            Run(s, on + 2.9 + second, on + 3.5 + second);
            Assert.Equal(rate * (second + 1), s.Eclipse.LossPerMinute);
            Run(s, on + 3.5 + second, on + 3.9 + second);
        }
        // 1 + 2 + 3 + 4 times a second's, the last tenth of a second not yet.
        double lost = 1000 - s.CurrentDarkness;
        Assert.InRange(lost, rate / 60.0 * (10 - 4 * 0.2), rate / 60.0 * 10 + 1);
    }

    [Theory]
    [Trait("Confirms", Eclipse)]
    [InlineData(1)]
    [InlineData(20)]
    public void It_ends_with_the_last_Darkness(int level)
    {
        if (!Ready) return;
        var s = World(level);
        Assert.True(s.Eclipse.On);
        Assert.Equal(1, Stat(s, "base_skills_count_as_used_from_stealth"));
        s.SpendDarkness(990, 2, []);
        Run(s, 2, 4.5);
        Assert.True(s.Eclipse.On);
        Run(s, 4.5, 6.5);
        Assert.Equal((false, 0), s.Eclipse);
        Assert.Equal(0, s.CurrentDarkness);
        Assert.DoesNotContain("eclipse", s.BuffsOn(s.PlayerId));
        Assert.Equal(0, Stat(s, "base_skills_count_as_used_from_stealth"));
        // What comes then is whole again, and Glory.
        Gain(s, 10, 6.5);
        Assert.Equal((10, 10.0), (s.CurrentDarkness, Math.Round(Glory(s), 6)));
    }

    // An Ambushing attack takes no Darkness and counts as having consumed all there could be.
    [Theory]
    [Trait("Confirms", Eclipse)]
    [InlineData(1)]
    [InlineData(20)]
    public void An_ambush_takes_nothing_and_counts_as_the_maximum(int level)
    {
        if (!Ready) return;
        var s = World(level);
        s.SpendDarkness(800, 2, []);
        Assert.Equal(1000, s.ExpendForAmbush(2, []));
        Assert.Equal(200, s.CurrentDarkness);
        var without = World(level, glory: false);
        without.SpendDarkness(800, 2, []);
        Assert.Equal(200, without.ExpendForAmbush(2, []));
        Assert.Equal(0, without.CurrentDarkness);
    }

    [Theory]
    [Trait("Confirms", Eclipse)]
    [InlineData(1)]
    [InlineData(20)]
    public void Shades_outlast_their_time(int level)
    {
        if (!Ready) return;
        bool Stands(bool glory)
        {
            var s = World(level, glory);
            s.BonusPlayerStats["maximum_darkness"] = 9970;
            Gain(s, 50_000, 2);
            _ = s.CreateShade(Slot(1), (210, 200), 2).Count();
            double until = Assert.Single(s.Shades(2)).Until;
            Run(s, until - 0.2, until + 1);
            Assert.Equal(glory, s.Eclipse.On);
            return s.Shades(until + 1).Count == 1;
        }
        Assert.True(Stands(true));
        Assert.False(Stands(false));
    }

    // Its quality: 1.25 % each to keep 40 % of the Glory.
    [Fact]
    [Trait("Confirms", Eclipse)]
    public void Quality_may_keep_a_part_of_the_Glory()
    {
        if (!Ready) return;
        foreach (int quality in new[] { 0, 80 })
        {
            var s = WarriorWorldPoe2.Fight(Eclipse, 1, quality, [Still(400, 400)]);
            s.FillGlory(2);
            WornStats.Call(s, "SpendGlory", Slot(), 2.0);
            Assert.Equal(quality == 0 ? 0 : 40, Glory(s), 6);
        }
        Assert.Equal(25, Gem(Eclipse).WithQuality(20).Effect.Stat(Gem(Eclipse).WithQuality(20).At(1)!.Combat, 0, "chance_to_retain_40%_of_glory_on_use_%"));
    }
}
