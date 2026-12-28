using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>How wide the Warrior's slams reach, and how much of their damage is fire: the numbers of the gems' texts.</summary>
public class WarriorReachPoe2Tests
{
    // Targets on a grid above the line of the blow. The widest one hit from `after` seconds on tells the radius of the circle there.
    static int Widest(string effect, int level, double from, double until, Func<List<(double At, int Monster, double Life)>, IEnumerable<int>> of, int near, int far)
    {
        var grid = new List<(int X, int Y)>();
        for (int x = 200; x <= 236; x += 3) for (int y = near; y <= far; y++) grid.Add((x, y));
        var s = Fight(effect, level, 0, [.. grid.Select(c => Still(c.X, 200 + c.Y))]);
        s.FillGlory(1);
        var hits = Hits(s, 1, until, grid.Count, aim: (10, 0)).Where(h => h.At >= from).ToList();
        var struck = of(hits).ToList();
        Assert.NotEmpty(struck);
        return struck.Max(i => grid[i].Y);
    }

    static void Reaches(int units, int widest)
    {
        // The circle's middle is a clip's contact, up to a cell or two beside a row of the grid; half as wide again is out.
        double cells = InstanceSessionPoe2.AreaCells(units) + InstanceSessionPoe2.AreaSlack;
        Assert.InRange(widest, cells - 2.5, cells + 3.5);
    }

    static IEnumerable<int> FirstBlow(List<(double At, int Monster, double Life)> hits) => hits.Where(h => h.At < hits[0].At + 0.02).Select(h => h.Monster);
    static IEnumerable<int> LastBlow(List<(double At, int Monster, double Life)> hits) => hits.Where(h => h.At > hits[^1].At - 0.02).Select(h => h.Monster);

    [Theory]
    [InlineData("MoltenForgeFallPlayer", 24)]
    [InlineData("EarthquakePlayer", 18)]
    [InlineData("RollingSlamPlayer", 14)]
    [InlineData("ForgeHammerPlayer", 18)]
    [InlineData("ResonatingShieldPlayer", 23)]
    [InlineData("HammerOfTheGodsPlayer", 24)]
    [InlineData("SuperchargedSlamPlayer", 16)]
    public void The_first_blow_reaches_as_far_as_its_radius(string effect, int units)
    {
        if (!Ready) return;
        foreach (int level in (int[])[1, 20]) Reaches(units, Widest(effect, level, 1, 6, FirstBlow, 6, 34));
    }

    [Fact]
    public void Rolling_slams_second_slam_is_wider()
    {
        if (!Ready) return;
        foreach (int level in (int[])[1, 20]) Reaches(18, Widest("RollingSlamPlayer", level, 1, 6, LastBlow, 6, 30));
    }

    [Fact]
    public void Earthquakes_aftershock_grows_with_the_gem()
    {
        if (!Ready) return;
        // The patch is 18 wide and its aftershock 6 (12 at level 20) wider: both numbers are the gem's text.
        Reaches(24, Widest("EarthquakePlayer", 1, 4, 8, LastBlow, 8, 40));
        Reaches(30, Widest("EarthquakePlayer", 20, 4, 8, LastBlow, 8, 40));
    }

    // A fire Exposure (-30 % resistance) raises the part that is fire by 30 %.
    [Theory]
    [InlineData("PerfectStrikePlayer", 40, 4)]
    [InlineData("ForgeHammerPlayer", 30, 0.05)]
    [InlineData("VolcanicFissurePlayer", 80, 0.05)]
    [InlineData("EarthquakePlayer", 0, 0.05)]
    public void Its_share_of_the_physical_damage_is_fire(string effect, int percent, double hold)
    {
        if (!Ready) return;
        foreach (int level in (int[])[1, 20])
        {
            double First(bool exposed)
            {
                var s = Fight(effect, level, 0, [Still(206, 200)], rules: true);
                if (exposed) _ = s.ExposeMonster(0, 30, 0.9).ToList();
                Assert.Equal(exposed, s.MonsterExposure(0, Poe2DamageType.Fire, 1) != 0);
                return (hold > 1 ? Hits(s, 1, 8, 1, target: 0, hold: hold) : Hits(s, 1, 8, 1, aim: (6, 0))).First().Life;
            }
            double ratio = First(true) / First(false);
            Assert.InRange(ratio, 1 + percent * 0.003 - 0.01, 1 + percent * 0.003 + 0.01);
        }
    }

    [Fact]
    public void A_boosted_slam_of_a_fixed_attack_speed_keeps_it()
    {
        if (!Ready) return;
        double Seconds(bool boosted)
        {
            var s = Fight("SuperchargedSlamPlayer", 1, 0, [Still(206, 200)], others: ("AncestralCryPlayer", 1));
            s.BonusPlayerStats["attack_speed_+%"] = 50;
            s.FillGlory(0.2);
            if (boosted) Hits(s, 1, 3, 1, aim: (1, 0), slot: 1);
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 6, 0), 3);
            return s.LastPlayerAction!.Value.Seconds;
        }
        Assert.Equal(Seconds(false), Seconds(true), 3);
    }
}
