using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Perfect Strike (InstanceSessionPoe2.PerfectTiming.cs). The player stands at (200, 200).</summary>
public class WarriorPerfectStrikePoe2Tests
{
    const string Perfect = "PerfectStrikePlayer";

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    /// <summary>What the enemies lose to a use let go `after` the perfect window opens (or its share of it).</summary>
    static List<(double At, int Monster, double Life)> Released(InstanceSessionPoe2 s, int monsters, Func<double, double, double> when)
    {
        var c = s.MonsterCell(0, 1);
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), c.X, c.Y), 1);
        var (from, to) = s.PerfectWindow!.Value;
        double release = when(from, to);
        for (double t = 1.02; t < release; t += 1 / 60.0) s.Tick(t);
        for (int i = 0; i < monsters; i++) Assert.Equal(Life, s.MonsterLife(i));       // nothing before it is let go
        s.Handle(Release, release);
        return Hits(s, release, release + 2, monsters);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Only_a_perfect_release_makes_the_wave(int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2 World() => Fight(Perfect, level, 0, [Still(206, 200), Still(230, 200)]);
        foreach (var early in new[] { true, false })
        {
            var plain = Released(World(), 2, (from, to) => early ? from - 0.05 : to + 0.05);
            Assert.Equal([0], plain.Select(h => h.Monster));
            var wave = Released(World(), 2, (from, to) => (from + to) / 2);
            Assert.Equal([0, 1], wave.Select(h => h.Monster).Order());
            // The wave's share in the strike's place; both convert 40 % to fire.
            Near(plain[0].Life * Share(Perfect, level, 1) / Share(Perfect, level, 0), wave.First(h => h.Monster == 0).Life);
            Near(wave[0].Life, wave[1].Life);
        }
    }

    // Both are charged up walking, 70 % slower than free; once let go he stands until the blow is done.
    [Theory]
    [InlineData(Perfect)]
    [InlineData("SuperchargedSlamPlayer")]
    public void It_is_charged_up_walking_slowly_and_struck_standing(string effect)
    {
        if (!Ready) return;
        var s = Fight(effect, 20, 0, [Still(206, 200)]);
        s.Handle(Convert.FromHexString("00630080B400000000"), 0.9);
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 206, 200), 1);
        for (double t = 1.02; t < 2; t += 1 / 60.0) s.Tick(t);
        Assert.Equal(0.3, s.Walk.Pace!.At(1.95), 3);
        Assert.True(s.Walk.PausedUntil <= 2, $"{s.Walk.PausedUntil}");
        s.Handle(Release, 2);
        for (double t = 2; t < 2.2; t += 1 / 60.0) s.Tick(t);
        Assert.True(s.Walk.PausedUntil > 2.3, $"{s.Walk.PausedUntil}");
    }

    // The window after the clip's last mark goes with the attack's speed as the marks do: the client counts its milliseconds over it (0x141effea0).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_perfect_window_goes_with_the_attack_as_its_marks_do(int level)
    {
        if (!Ready) return;
        (double From, double To) Window(int faster)
        {
            var s = Fight(Perfect, level, 0, [Still(206, 200)]);
            if (faster != 0) s.BonusPlayerStats["attack_speed_+%"] = faster;
            WornStats.Call(s, "ForgetCombatStats");
            s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 206, 200), 1);
            var (from, to) = s.PerfectWindow!.Value;
            return (from - 1, to - 1);
        }
        var (slow, fast) = (Window(0), Window(100));
        Assert.True(fast.From < slow.From * 0.8, $"{slow} {fast}");
        Assert.Equal(slow.From / fast.From, slow.To / fast.To, 2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_quality_is_more_flammability(int level)
    {
        if (!Ready) return;
        double Built(int quality)
        {
            var s = Fight(Perfect, level, quality, [Still(206, 200)]);
            double at = Released(s, 1, (from, to) => (from + to) / 2)[0].At;
            return s.MonsterFlammability(0, at + 0.1);
        }
        Assert.True(Built(0) > 0);
        Near(Built(0) * 1.2, Built(20));
    }
}
