using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>"Conjure a thunderstorm which causes lightning strikes and torrential rain in an area. Enemies in the area are Drenched, causing them to
/// become Shocked or Frozen more easily. Plants in the area become Overgrown." (Plants: ThrashingVinesPoe2Tests.)</summary>
public class ThunderstormPoe2Tests
{
    const string Storm = "ThunderstormPlayer";
    const int Much = 1_000_000_000;

    static InstanceSessionPoe2 World(int level, params Poe2Monster[] monsters)
    {
        var s = Fight(Storm, level, monsters, CharacterClass.Druid, []);
        s.BonusPlayerStats["damage_+%"] = 99_900;                      // a thousand times, so that whole numbers say enough
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.BonusPlayerStats["lightning_damage_cannot_shock"] = 1;        // a shocked enemy would take more
        return s;
    }

    static List<(double At, double Loss)> Struck(InstanceSessionPoe2 s, int i, double from, double until)
    {
        var hits = new List<(double, double)>();
        for (double t = from, life = s.MonsterLife(i); t < until; t += 1 / 30.0)
        {
            _ = s.Tick(t).Count();
            if (s.MonsterLife(i) != life) hits.Add((t, life - s.MonsterLife(i)));
            life = s.MonsterLife(i);
        }
        return hits;
    }

    // Twelve seconds of strikes 0.35 s apart, 0.15 more or less, none on the same enemy within half a second; 1 to 5 lightning damage at the first
    // level and 5 to 179 at the last. An enemy out of the storm's 2.3 metres takes none.
    [Theory]
    [Trait("Confirms", Storm)]
    [InlineData(1, 1, 5)]
    [InlineData(20, 5, 179)]
    public void It_strikes_for_twelve_seconds(int level, int least, int most)
    {
        if (!Ready) return;
        var losses = new List<double>();
        for (Seed = 1; Seed <= 8; Seed++)
        {
            var s = World(level, Still(220, 200, Much), Still(220, 236, Much));
            Use(s, 1, 1.1, 20);
            var hits = Struck(s, 0, 1.1, 20);
            Assert.InRange(hits.Count, 12, 24);         // 34 strikes, each second one at most on the one enemy
            Assert.All(hits.Zip(hits.Skip(1)), p => Assert.True(p.Second.At - p.First.At >= 0.5 - 0.04, $"{p.Second.At - p.First.At}"));
            Assert.InRange(hits[^1].At - hits[0].At, 10.5, 12);
            Assert.Equal(0, Lost(s, 1, Much));
            losses.AddRange(hits.Select(h => h.Loss / 1000));
        }
        Seed = 0;
        Assert.All(losses, x => Assert.InRange(x, least * 0.99, most * 1.01));
        Assert.InRange(losses.Average(), (least + most) / 2.0 * 0.85, (least + most) / 2.0 * 1.15);
    }

    // 50 % more chance to be shocked and 25 % more freeze while it rains on them and for two seconds after; the first level's rain does nothing to
    // an enemy above level 20.
    [Theory]
    [Trait("Confirms", Storm)]
    [InlineData(1, 20, true)]
    [InlineData(1, 21, false)]
    [InlineData(20, 90, true)]
    public void Its_rain_drenches(int level, int of, bool wet)
    {
        if (!Ready) return;
        var s = World(level, Still(220, 200, Much, level: of), Still(220, 236, Much, level: of));
        Assert.Equal((0, 0), s.DrenchedOf(0, 1));
        Assert.Equal(1, s.FreezeBuildupForTest(0, 1));
        Use(s, 1, 6, 20);
        Assert.Equal(wet ? (50, 25) : (0, 0), s.DrenchedOf(0, 6));
        Assert.Equal(wet ? 1.25 : 1, s.FreezeBuildupForTest(0, 6), 6);
        Assert.Equal(wet, s.BuffsOn(s.MonsterId(0)).Contains("wet"));
        Assert.Equal((0, 0), s.DrenchedOf(1, 6));
        Run(s, 6, 15.5);
        double end = 1 + 0.9 + 12;      // at most: the cast, then the storm
        Assert.Equal((0, 0), s.DrenchedOf(0, end + 2.1));
        Assert.Equal(wet ? (50, 25) : (0, 0), s.DrenchedOf(0, end - 1 + 2 - 0.2));
        Run(s, 15.5, end + 2.5);
        Assert.DoesNotContain("wet", s.BuffsOn(s.MonsterId(0)));
    }

    // Its quality: 1 % more of both for each.
    [Theory]
    [Trait("Confirms", Storm)]
    [InlineData(0, 50, 25)]
    [InlineData(40, 70, 35)]
    public void Quality_drenches_more(int quality, int shock, int freeze)
    {
        if (!Ready) return;
        var s = WarriorWorldPoe2.Fight(Storm, 20, quality, [Still(220, 200, Much)]);
        Use(s, 1, 4, 20);
        Assert.Equal((shock, freeze), s.DrenchedOf(0, 4));
    }

    // A drenched enemy is shocked half as often again: the same hits with and without the rain on it.
    [Fact]
    [Trait("Confirms", Storm)]
    public void A_drenched_enemy_is_shocked_more_often()
    {
        if (!Ready) return;
        double Shocked(bool rain)
        {
            int n = 0, all = 0;
            for (Seed = 1; Seed <= 60; Seed++)
            {
                var field = Enumerable.Range(0, 12).Select(k => Still(214 + k % 4 * 4, 194 + k / 4 * 6, 1_000)).ToArray();
                var s = Fight("ArcPlayer", 1, field, CharacterClass.Druid, [], Storm);
                s.BonusPlayerStats["number_of_chains"] = 12;
                s.BonusPlayerStats["shock_chance_+%"] = 2_000;
                if (rain) for (int i = 0; i < field.Length; i++) s.DrenchForTest(i, 99, 50, 25);
                Use(s, 2, 3.5, 14);
                all += Enumerable.Range(0, field.Length).Count(i => Lost(s, i, 1_000) > 0);
                n += Enumerable.Range(0, field.Length).Count(i => s.BuffsOn(s.MonsterId(i)).Contains("shocked"));
            }
            Seed = 0;
            Assert.True(all > 200 && n > 40 && n < all * 0.6, $"{n} of {all}");
            return (double)n / all;
        }
        double dry = Shocked(false), wet = Shocked(true);
        Assert.InRange(wet / dry, 1.25, 1.8);
    }

    [Fact]
    [Trait("Confirms", Storm)]
    public void A_second_storm_ends_the_first()
    {
        if (!Ready) return;
        var s = World(20);
        Use(s, 1, 3, 20);
        Assert.Equal([(220, 200)], s.SpellStorms);
        Use(s, 3, 5, -20);
        Assert.Equal([(180, 200)], s.SpellStorms);
    }
}
