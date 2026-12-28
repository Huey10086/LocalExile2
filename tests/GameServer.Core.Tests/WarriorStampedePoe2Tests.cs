using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Stampede (InstanceSessionPoe2.WarriorStampede.cs). The player stands at (200, 200).</summary>
public class WarriorStampedePoe2Tests
{
    const string Stampede = "StampedePlayer";

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    // The steps fall 14.6 and 39.7 cells along; the run is its clip's 46.6, the leap 24.3 more.
    static readonly (int X, int Y)[] Places = [(215, 206), (240, 194), (271, 226), (271, 240)];

    // The start clip, the run's and the end's until its contact.
    const double Slams = 0.27 + 0.666 + 0.498;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_step_hits_and_the_slam_makes_the_ground_explode(int level)
    {
        if (!Ready) return;
        var s = Fight(Stampede, level, 0, [.. Places.Select(p => Still(p.X, p.Y))]);
        var hits = Hits(s, 1, 4, 4, aim: (50, 0));
        double slam = 1 + Slams;
        // The first stands where the right foot falls and too far from the slam; its patch is within reach of the second one's.
        var first = hits.Where(h => h.Monster == 0).ToList();
        Assert.Equal(2, first.Count);
        Assert.InRange(first[0].At, 1.47, 1.51);
        Assert.InRange(first[1].At, slam - 0.03, slam + 0.03);
        var second = hits.Where(h => h.Monster == 1).ToList();
        Assert.InRange(second[0].At, 1.82, 1.87);
        Near(first[0].Life, second[0].Life);
        // Round the place it leaps to: the slam alone.
        var third = Assert.Single(hits, h => h.Monster == 2);
        Assert.InRange(third.At, slam - 0.03, slam + 0.03);
        Assert.DoesNotContain(hits, h => h.Monster == 3);
        Near(first[0].Life * Share(Stampede, level, 1) / Share(Stampede, level, 0), third.Life);
        Near(first[0].Life * Share(Stampede, level, 2) / Share(Stampede, level, 0), first[1].Life);
        Assert.Equal(271, s.Walk.Cell(4).X, 1.0);
        Assert.Equal(1, s.MonsterOnJagged(0, 4));       // the ground is gone
    }

    // The start clip has a step of its own, 0.4618 of its 0.5 s: who stands beside him is hit before he runs.
    [Fact]
    public void The_start_clips_step_hits_round_where_he_stands()
    {
        if (!Ready) return;
        var s = Fight(Stampede, 1, 0, [Still(200, 207), Still(223, 200)]);
        var hits = Hits(s, 1, 1.4, 2, aim: (50, 0));
        Assert.InRange(Assert.Single(hits).At, 1.24, 1.28);
        Assert.Equal(0, hits[0].Monster);
        Run(s, 1.4, 1.9);
        Assert.Equal(0.6, s.MonsterOnJagged(0, 1.9), 3);       // the next steps' ground lies too far from him
    }

    // At the contact the leap has gone 0.4977 / 1.25 of its 24.3 cells, and the clip strikes 95.3 units ahead of him: 18.4 cells on from
    // the end of the run, not 24.3.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_end_strikes_where_the_clip_does_before_the_leap_is_over(int level)
    {
        if (!Ready) return;
        double slam = 1 + Slams;
        var s = Fight(Stampede, level, 0, [Still(239, 200), Still(300, 200)]);
        var hits = Hits(s, 1, slam + 0.1, 2, aim: (50, 0));
        Assert.Contains(hits, h => h.Monster == 0 && h.At > slam - 0.03);
        Assert.DoesNotContain(hits, h => h.Monster == 1);
        Assert.InRange(s.Walk.Cell(slam).X, 255, 259);
        Run(s, slam + 0.1, 4);
        Assert.Equal(271, s.Walk.Cell(4).X, 1.0);
    }

    [Fact]
    public void An_enemy_stops_the_leap()
    {
        if (!Ready) return;
        var s = Fight(Stampede, 1, 0, [Still(265, 200)]);
        Hits(s, 1, 4, 1, aim: (50, 0));
        Assert.InRange(s.Walk.Cell(4).X, 253, 264);
    }

    // As the client plays it: the run's clip once, however near the place is (0x141e81e30).
    [Theory]
    [InlineData(5)]
    [InlineData(50)]
    public void It_runs_as_long_as_its_clip_whatever_the_aim(int away)
    {
        if (!Ready) return;
        var s = Fight(Stampede, 1, 0, [Still(400, 400)]);
        Hits(s, 1, 4, 1, aim: (away, 0));
        Assert.Equal(271, s.Walk.Cell(4).X, 1.0);
    }

    // 0x141e81c10: the mace's 13 and the gem's 45, less one. Its record has to say so, or the client walks up to the 13 first.
    [Fact]
    public void From_further_than_its_distance_he_walks_first()
    {
        if (!Ready) return;
        double Step(int away)
        {
            var s = Fight(Stampede, 1, 0, [Still(400, 400)]);
            var record = s.PlayerSkills.First(k => k.Id == Slot()).RecordStats!;
            Assert.Equal(45, Assert.Single(record, r => r.Key == GameServer.Core.Protocol.Poe2Build.Stat(Poe2ActionStatReads100.Keys["attack_maximum_action_distance_+"])).Value);
            Assert.Equal(270, Assert.Single(record, r => r.Key == Poe2AttackTime.MainHandTotalBaseAttackDurationStat).Value);
            Hits(s, 1, 6, 1, aim: (away, 0));
            return s.Walk.Cell(6).X;
        }
        Assert.Equal(271, Step(57), 1.0);
        Assert.InRange(Step(80), 271 + 80 - 57 - 1, 271 + 80 - 57 + 2);
    }

    // The client drops what comes while the end's clip plays: Hammer of the Gods after it was struck by the server alone (lab part blow16b).
    [Fact]
    public void The_next_skill_waits_for_the_end_of_its_clip()
    {
        if (!Ready) return;
        var s = Fight(Stampede, 1, 0, [Still(400, 400)], others: ("EarthquakePlayer", 1));
        Hits(s, 1, 2.9, 1, aim: (50, 0));      // a use waits 0.4 s
        s.Handle(PresetWorldPoe2.UseAt(Slot(1), 10, 0), 2.9);
        double began = 0;
        for (double t = 2.9; t < 5 && began == 0; t += 1 / 60.0)
        {
            s.Tick(t);
            if (s.LastPlayerAction?.SkillId == Slot(1)) began = t;
        }
        Assert.InRange(began, 1 + 0.27 + 0.666 + 1.25 - 0.02, 1 + 0.27 + 0.666 + 1.25 + 0.05);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_leaves_jagged_ground_and_runs_faster_with_movement_speed_only(int level)
    {
        if (!Ready) return;
        double First(string? stat, bool swift = false)
        {
            var s = Fight(Stampede, level, 0, [Still(215, 206)]);
            if (stat is not null) s.BonusPlayerStats[stat] = 50;
            if (swift)
            {
                var field = typeof(InstanceSessionPoe2).GetField("_player", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                var player = (PlayerObjectPoe2)field.GetValue(s)!;
                field.SetValue(s, player with { Stats = [.. (player.Stats ?? []).Where(x => x.Key != Poe2CharacterStats.MovementVelocityPermyriad), (Poe2CharacterStats.MovementVelocityPermyriad, 5000)] });
            }
            Assert.Equal(1, s.MonsterOnJagged(0, 1));
            double at = Hits(s, 1, 1.9, 1, aim: (50, 0))[0].At;
            Assert.Equal(0.6, s.MonsterOnJagged(0, 1.9), 3);        // the ground has ticked, and has not exploded yet
            return at - 1.27;
        }
        double plain = First(null);
        Assert.Equal(plain, First("attack_speed_+%"), 2);
        Assert.InRange(First(null, swift: true), plain / 1.5 - 0.02, plain / 1.5 + 0.02);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_quality_is_a_chance_of_an_aftershock(int level)
    {
        if (!Ready) return;
        // 20 % at quality 20: of a hundred uses a fifth has one; none without.
        int With(int quality)
        {
            int n = 0;
            var s = Fight(Stampede, level, quality, [Still(271, 226)]);
            for (int k = 0; k < 40; k++)
            {
                s.Walk.Place(200, 200, 1 + k * 4);
                n += Hits(s, 1 + k * 4, 5 + k * 4, 1, aim: (50, 0)).Count - 1;
            }
            return n;
        }
        Assert.Equal(0, With(0));
        Assert.InRange(With(20), 2, 16);
    }
}
