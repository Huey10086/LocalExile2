using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Leap Slam (InstanceSessionPoe2.WarriorLeaps.cs). The player stands at (200, 200).</summary>
public class WarriorLeapsPoe2Tests
{
    const string Leap = "LeapSlamPlayer";

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    static void Break(InstanceSessionPoe2 s, int i) =>
        ((Dictionary<int, double>)typeof(InstanceSessionPoe2).GetField("_armourFullyBrokenUntil", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!)[i] = 40;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_lands_where_it_aims_and_takes_longer_the_farther_it_jumps(int level)
    {
        if (!Ready) return;
        // Where he is at the contact, and after his clip's last 40.5 units (3.7 cells), which it runs on after the landing.
        (double At, int X, int Stands) Jump(int x)
        {
            var s = Fight(Leap, level, 0, [Still(200 + x, 206)]);
            var hit = Assert.Single(Hits(s, 1, 5, 1, aim: (x, 0)));
            var again = Fight(Leap, level, 0, [Still(200 + x, 206)]);
            Hits(again, 1, hit.At + 0.001, 1, aim: (x, 0));
            return (hit.At, again.Walk.Cell(hit.At).X - 200, s.Walk.Cell(5).X - 200);
        }
        var (near, middle, far) = (Jump(10), Jump(35), Jump(60));
        Assert.Equal((10, 35, 60), (near.X, middle.X, far.X));
        Assert.Equal((14, 39, 64), (near.Stands, middle.Stands, far.Stands));
        // Half a second for the whole distance, and the contact at the same share of the time.
        Assert.True(near.At < middle.At && middle.At < far.At, $"{near} {middle} {far}");
        Assert.InRange(far.At - near.At, 0.1, 0.5);
        // No farther than 60 cells and the step of 5, and the run-out.
        var beyond = Fight(Leap, level, 0, [Still(300, 200)]);
        Assert.Empty(Hits(beyond, 1, 5, 1, aim: (120, 0)));
        Assert.InRange(beyond.Walk.Cell(5).X, 264, 270);
    }

    // Half a second over the whole distance (60 cells and a step of 5 over the speed), which the attack speed shortens like the swing.
    [Theory]
    [InlineData(1, 0, 0.5 * 50 / 65)]
    [InlineData(20, 0, 0.5 * 50 / 65)]
    [InlineData(1, 150, 0.5 * 50 / 62 / 2.5)]
    [InlineData(20, 150, 0.5 * 50 / 62 / 2.5)]
    public void The_time_of_the_distance_is_shortened_by_attack_speed(int level, int speed, double more)
    {
        if (!Ready) return;
        double Seconds(int x)
        {
            var s = Fight(Leap, level, 0, [Still(200 + x, 206)]);
            if (speed != 0) s.BonusPlayerStats["attack_speed_+%"] = speed;
            Hits(s, 1, 5, 1, aim: (x, 0));
            return s.LastPlayerAction!.Value.Seconds;
        }
        Assert.Equal(more, Seconds(60) - Seconds(10), 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_knocks_back_whom_it_lands_near_and_breaks_no_armour(int level)
    {
        if (!Ready) return;
        var s = Fight(Leap, level, 0, [Still(236, 200).With(armour: 50_000), Still(300, 200)], rules: true);
        Assert.Equal(0, Assert.Single(Hits(s, 1, 5, 2, aim: (30, 0))).Monster);
        Assert.Equal(236 + (int)Poe2Knockback.Cells(0), s.MonsterCell(0, 5).X);
        Assert.Equal(300, s.MonsterCell(1, 5).X);
        Assert.Equal(50_000, s.MonsterArmour(0, 5));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_consumes_a_fully_broken_armour_for_six_times_the_stun_and_quality_is_more_damage_to_it(int level)
    {
        if (!Ready) return;
        (double Life, double Stun, bool Broken) Land(int quality, bool broken)
        {
            var s = Fight(Leap, level, quality, [Still(230, 206).With(armour: 1)], rules: true);
            if (broken) Break(s, 0);
            double life = Assert.Single(Hits(s, 1, 5, 1, aim: (30, 0))).Life;
            return (life, ((StunPoe2.Poise)WornStats.Call(s, "PoiseOf", 0)!).Buildup, s.MonsterArmourFullyBroken(0, 5));
        }
        var (whole, broken, wholeBetter, better) = (Land(0, false), Land(0, true), Land(20, false), Land(20, true));
        Assert.True(whole.Stun > 0);
        Assert.False(broken.Broken);
        Near(whole.Life * 1.25, broken.Life);                                   // the hit itself still finds the armour broken
        Near(whole.Stun * 6 * broken.Life / whole.Life, broken.Stun, 0.03);     // "500% more"
        Near(whole.Life, wholeBetter.Life);
        Near(broken.Life * 1.2, better.Life);
    }
}
