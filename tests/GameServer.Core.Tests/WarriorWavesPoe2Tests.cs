using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Sunder's waves, their shockwaves and Sundered Armour (InstanceSessionPoe2.WarriorWaves.cs). The player stands at (200, 200).</summary>
public class WarriorWavesPoe2Tests
{
    const string Sunder = "SunderPlayer";

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Sunders_five_waves_go_on_one_after_the_other_and_hit_once(int level)
    {
        if (!Ready) return;
        (double At, double Life) At(int x, int y = 200)
        {
            var hit = Assert.Single(Hits(Fight(Sunder, level, 0, [Still(x, y)]).FromAStand(), 1, 5, 1, aim: (10, 0)));
            return (hit.At, hit.Life);
        }
        var first = At(207);
        // The areas' centres: 7, then 12, 14, 16 and 18 cells on. A place only the k-th area covers.
        foreach (var (wave, x) in new[] { (1, 223), (2, 238), (3, 255), (4, 275) })
        {
            var hit = At(x);
            Assert.InRange(hit.At - first.At, wave * 0.135 - 0.02, wave * 0.135 + 0.02);
            Near(first.Life, hit.Life);
        }
        Assert.Empty(Hits(Fight(Sunder, level, 0, [Still(300, 200), Still(207, 225), Still(180, 200)]).FromAStand(), 1, 5, 3, aim: (10, 0)));
        // The corner of the last square, further from its centre than half its side.
        Near(first.Life, At(279, 213).Life);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Up_to_seven_of_the_enemies_in_an_area_release_a_shockwave_that_hits_the_others(int level)
    {
        if (!Ready) return;
        double one = Hits(Fight(Sunder, level, 0, [Still(207, 200)]).FromAStand(), 1, 5, 1, aim: (10, 0)).Sum(h => h.Life);
        double share = Share(Sunder, level, 1) / Share(Sunder, level, 0);
        foreach (int count in new[] { 2, 7, 9 })
        {
            var crowd = Enumerable.Range(0, count).Select(k => Still(205 + k % 3 * 2, 198 + k / 3 * 2)).ToList();
            double all = Hits(Fight(Sunder, level, 0, crowd).FromAStand(), 1, 5, count, aim: (10, 0)).Sum(h => h.Life);
            Near(one * (count + Math.Min(7, count) * (count - 1) * share), all);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_fully_broken_armour_is_sundered_for_a_quarter_more_physical_damage(int level)
    {
        if (!Ready) return;
        const int Lasts = 15;
        // With a body, which stops the way its clip carries him.
        InstanceSessionPoe2 World() => Fight(Sunder, level, 0, [Solid(207, 200).With(armour: 1)], rules: true);
        var whole = World();
        Hits(whole, 1, 5, 1, aim: (10, 0));
        Assert.False(whole.MonsterSundered(0, 5));

        var s = World();
        var broken = (Dictionary<int, double>)typeof(InstanceSessionPoe2).GetField("_armourFullyBrokenUntil", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
        broken[0] = 6;          // over soon, if Sunder did not refresh it
        var first = Assert.Single(Hits(s, 1, 5, 1, aim: (10, 0)));
        Assert.True(s.MonsterSundered(0, first.At + Lasts - 0.1));
        Assert.False(s.MonsterSundered(0, first.At + Lasts + 0.1));
        Assert.True(s.HasBuff(s.MonsterId(0), "sundered_armour", 5));
        var second = Assert.Single(Hits(s, 5, 9, 1, aim: (10, 0)));
        Near(first.Life * 1.5 / 1.25, second.Life);
        Assert.False(s.MonsterSundered(0, second.At + Lasts + 0.1));
        Assert.True(s.MonsterSundered(0, second.At + Lasts - 0.1));
        // "The duration is refreshed when applied": Fully Broken Armour runs on with it.
        Assert.Equal(second.At + Lasts, broken[0], 0.02);
        Assert.True(s.MonsterArmourFullyBroken(0, second.At + Lasts - 0.1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Sunders_quality_takes_from_the_accuracy_lost_over_the_distance(int level)
    {
        if (!Ready) return;
        double Misses(int quality)
        {
            int landed = 0;
            const int Uses = 60;
            var s = Fight(Sunder, level, quality, [Still(270, 200).With(armour: 0, evasion: 3000)], rules: true);
            s.CombatRandom = new Random(5);
            s.BonusPlayerStats.Remove("global_always_hit");
            s.BonusPlayerStats["attack_speed_+%"] = 300;
            s.Tick(0.2);
            s.ClipMoves = false;            // from the same place each time, not 20 cells nearer
            for (int k = 0; k < Uses; k++) landed += Hits(s, 1 + 2 * k, 3 + 2 * k, 1, aim: (10, 0), step: 1 / 30.0).Count;
            return Uses - landed;
        }
        var (plain, better) = (Misses(0), Misses(20));
        Assert.True(plain > better, $"{plain} {better}");
    }
}
