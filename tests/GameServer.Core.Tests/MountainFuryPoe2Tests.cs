using System.Collections;
using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Fury of the Mountain (InstanceSessionPoe2.MountainFury.cs). The player stands at (200, 200); what is expected stands here as the
/// client's data has it (build 27491293).</summary>
public class MountainFuryPoe2Tests
{
    const string Fury = "BearFuryOfTheMountainPlayer";
    const int Much = 1_000_000_000;

    // One round of two pounds: the talisman's time at 30 % less attack speed; the start and the end are 36 % of it.
    static double Round => PresetWorldPoe2.Items[Base(26)].Weapon!.AttackMs / 1000.0 / 0.7;
    static double Pound(int n) => 1 + Round * (0.36 + n / 2 + (n % 2 == 0 ? 1 / 6.0 : 0.675));

    static T Get<T>(object of, string name) => (T)of.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)!.GetValue(of)!;

    static InstanceSessionPoe2 World(int level, params Poe2Monster[] monsters)
    {
        var s = Fight(Fury, level, monsters, CharacterClass.Druid);
        s.BonusPlayerStats["damage_+%"] = 99_900;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        return s;
    }

    static Poe2Monster At(double degrees, double cells) => Still(200 + (int)Math.Round(cells * Math.Cos(degrees * Math.PI / 180)), 200 + (int)Math.Round(cells * Math.Sin(degrees * Math.PI / 180)), Much);

    // The directions of the fissures that lie, oldest first, in degrees from where the player aims.
    static List<double> Ways(InstanceSessionPoe2 s) => [.. Get<IList>(s, "_moltenFissures").Cast<object>().Select(f => (double)f.GetType().GetProperty("Way")!.GetValue(f)! * 180 / Math.PI)];

    static void Hold(InstanceSessionPoe2 s) => s.Handle(PresetWorldPoe2.UseAt(Slot(), 30, 0), 1);

    static List<(int I, double At, double Loss)> Losses(InstanceSessionPoe2 s, double from, double until, int count)
    {
        var losses = new List<(int, double, double)>();
        double[] life = [.. Enumerable.Range(0, count).Select(i => (double)s.MonsterLife(i))];
        for (double t = from; t < until; t += 1 / 120.0)
        {
            _ = s.Tick(t).Count();
            for (int i = 0; i < count; i++)
            {
                if (s.MonsterLife(i) != life[i]) losses.Add((i, t, (life[i] - s.MonsterLife(i)) / 1000));
                life[i] = s.MonsterLife(i);
            }
        }
        return losses;
    }

    // 45 % less damage at the first level and 45 % more at the last. The second pound makes the first fissure aftershock, at 70 % less damage (40 % in 1.0.1).
    [Theory]
    [Trait("Confirms", Fury)]
    [InlineData(1, 0.55)]
    [InlineData(20, 1.45)]
    public void A_fissure_runs_to_its_enemy_and_aftershocks_at_the_next_pound(int level, double share)
    {
        if (!Ready) return;
        double runs = (45 - 70 / 10.87) / 150;
        List<double> first = [], again = [];
        for (Seed = 1; Seed <= 30; Seed++)
        {
            var s = World(level, At(0, 45));
            Hold(s);
            var losses = Losses(s, 1.01, Pound(1) + runs + 0.1, 1);
            Assert.Equal(Poe2ShapeShiftForm.Bear, s.Form);
            if (Math.Abs(Ways(s)[1]) < 28 || losses.Count != 2) continue;      // the second fissure strikes it too, or a miss
            Assert.InRange(losses[0].At, Pound(0) + runs - 0.05, Pound(0) + runs + 0.05);
            Assert.InRange(losses[1].At, Pound(1) - 0.02, Pound(1) + runs + 0.05);
            first.Add(losses[0].Loss);
            again.Add(losses[1].Loss);
        }
        Seed = 0;
        Assert.True(first.Count >= 10, $"{first.Count}");
        Assert.InRange(first.Average() / (WeaponMean(Base(26)) * share), 0.88, 1.12);
        Assert.InRange(again.Average() / first.Average(), 0.57, 0.63);
    }

    // 80 % of it is fire: as much increased fire damage again adds 80 %.
    [Theory]
    [Trait("Confirms", Fury)]
    [InlineData(1)]
    [InlineData(20)]
    public void Four_fifths_of_the_damage_are_fire(int level)
    {
        if (!Ready) return;
        double Loss(int fire)
        {
            var s = World(level, At(0, 45));
            s.BonusPlayerStats["fire_damage_+%"] = fire;
            Hold(s);
            return Losses(s, 1.01, Pound(0) + 0.4, 1).Sum(l => l.Loss);
        }
        Assert.InRange(Loss(100_000) / Loss(0), 1.77, 1.83);
    }

    // Each goes to the nearest enemy of the 120 degrees ahead to which none lies yet, then into the widest gap.
    [Theory]
    [Trait("Confirms", Fury)]
    [InlineData(1)]
    [InlineData(20)]
    public void Fissures_seek_the_enemies_ahead_and_then_the_gaps(int level)
    {
        if (!Ready) return;
        for (Seed = 1; Seed <= 8; Seed++)
        {
            var s = World(level, At(66, 25), At(0, 30), At(54, 40), At(-54, 45));
            Hold(s);
            Losses(s, 1.01, Pound(3) + 0.05, 4);
            var ways = Ways(s);
            Assert.Equal(4, ways.Count);
            Assert.InRange(ways[0], -1.5, 1.5);
            Assert.InRange(ways[1], 52.5, 55.5);
            Assert.InRange(ways[2], -55.5, -52.5);
            Assert.InRange(Math.Abs(ways[3]), 13.5, 40.5);
        }
        Seed = 0;
    }

    [Fact]
    public void A_fissure_looks_fifty_cells_far()
    {
        if (!Ready) return;
        double First(double cells)
        {
            var s = World(1, At(20, cells));
            Hold(s);
            Losses(s, 1.01, Pound(0) + 0.05, 1);
            return Assert.Single(Ways(s));
        }
        for (Seed = 1; Seed <= 5; Seed++) Assert.InRange(First(48), 19, 21);
        var free = new List<double>();
        for (Seed = 1; Seed <= 10; Seed++) free.Add(First(54));
        Seed = 0;
        Assert.All(free, w => Assert.InRange(w, -45.001, 45.001));
        Assert.True(free.Max() - free.Min() > 15);
    }

    // Twelve at most, for twelve seconds each.
    [Theory]
    [Trait("Confirms", Fury)]
    [InlineData(1)]
    [InlineData(20)]
    public void Twelve_fissures_lie_for_twelve_seconds(int level)
    {
        if (!Ready) return;
        var s = World(level, Still(240, 260, Much));
        Hold(s);
        Losses(s, 1.01, Pound(5) + 0.05, 1);
        Assert.Equal(6, s.MoltenFissures(Pound(5) + 0.05));
        Assert.Equal(6, ((System.Collections.IEnumerable)s.Arrange("effects", Pound(5) + 0.05).Result.Data!).Cast<object>().Count(e => e.GetType().GetProperty("kind")!.GetValue(e) is "fissure"));
        Losses(s, Pound(5) + 0.05, Pound(13) + 0.05, 1);
        double last = Pound(13) + 0.05;
        Assert.Equal(12, s.MoltenFissures(last));
        s.Handle(Release, last);
        Losses(s, last, last + 1, 1);
        Assert.Equal(1, s.MoltenFissures(Pound(13) + 11.95));
        Assert.Equal(0, s.MoltenFissures(Pound(13) + 12.05));
    }

    // A pound strikes all within a metre of the paw, and its fissure strikes them again; farther out neither does.
    [Theory]
    [Trait("Confirms", Fury)]
    [InlineData(1)]
    [InlineData(20)]
    public void A_pound_and_its_fissure_strike_within_a_metre(int level)
    {
        if (!Ready) return;
        var paw = MountainFuryPoe2.Strike((200, 200), 0, -40);
        Assert.Equal((206, 204), (paw.X, 200 + Math.Abs(paw.Y - 200)));
        object body = WornStats.Call(World(level, At(0, 45)), "MonsterBody", 0)!;
        double reach = 10 + InstanceSessionPoe2.AreaSlack + (int)body.GetType().GetProperty("TargetingSize")!.GetValue(body)!;
        double Loss(int away)
        {
            var s = World(level, Still(paw.X - away, paw.Y, Much));
            Hold(s);
            return Losses(s, 1.01, Pound(0) + 0.1, 1).Sum(l => l.Loss);
        }
        double mean = WeaponMean(Base(26)) * (level == 1 ? 0.55 : 1.45);
        Assert.InRange(Loss((int)reach) / mean, 1.3, 2.7);
        Assert.Equal(0, Loss((int)reach + 1));
    }

    // Let go: no pound any more and 36 % of a round to the end, but at least 0.2 s of the channel.
    [Theory]
    [Trait("Confirms", Fury)]
    [InlineData(1, 0.05, 0.2)]
    [InlineData(20, 0.05, 0.2)]
    [InlineData(1, 2, 2)]
    [InlineData(20, 2, 2)]
    public void Letting_go_ends_it(int level, double held, double ends)
    {
        if (!Ready) return;
        var s = World(level, At(0, 45));
        Hold(s);
        Losses(s, 1.01, 1 + held, 1);
        s.Handle(Release, 1 + held);
        int lie = s.MoltenFissures(1 + held);
        for (double t = 1 + held; t < 1 + ends + 0.05; t += 0.005) _ = s.Tick(t).Count();
        Assert.InRange(Get<double>(s, "_attackFreeAt"), 1 + ends + 0.36 * Round - 0.001, 1 + ends + 0.36 * Round + 0.01);
        Losses(s, 1 + ends + 0.05, 6, 1);
        Assert.Equal(lie, s.MoltenFissures(6));
    }

    // 3 Rage for a hit, 5 with 20 % quality.
    [Theory]
    [Trait("Confirms", Fury)]
    [InlineData(1, 0, 3)]
    [InlineData(20, 0, 3)]
    [InlineData(1, 20, 5)]
    [InlineData(20, 20, 5)]
    public void Each_hit_gives_rage(int level, int quality, int rage)
    {
        if (!Ready) return;
        var s = WarriorWorldPoe2.Fight(Fury, level, quality, [At(0, 45)]);
        Hold(s);
        int most = 0;
        for (double t = 1.01; t < Pound(0) + 0.4; t += 1 / 60.0)
        {
            _ = s.Tick(t).Count();
            most = Math.Max(most, s.CurrentRage);
        }
        Assert.Equal(rage, most);
    }

    // Of two gaps as wide the first counts, as in the client.
    [Theory]
    [InlineData(0, -45, "")]
    [InlineData(1, 45, "")]
    [InlineData(0, -45, "0")]
    [InlineData(1, -15, "0")]
    [InlineData(0, 15, "0 -40")]
    [InlineData(1, 45, "0 -40")]
    [InlineData(0.9, -50, "-40 -20 0 20 40")]      // no gap of 30 degrees: the middle
    [InlineData(0.5, 0, "100 -90")]                   // what lies outside the cone does not count
    public void The_widest_gap(double roll, double expected, string ways)
    {
        double got = MountainFuryPoe2.GapWay(1, 120 * Math.PI / 180, ways.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => 1 + int.Parse(w) * Math.PI / 180), roll);
        Assert.Equal(expected, (got - 1) * 180 / Math.PI, 6);
    }
}
