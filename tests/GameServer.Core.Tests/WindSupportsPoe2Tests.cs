using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>Fan The Flames I and II (InstanceSessionPoe2.FanTheFlames.cs).</summary>
public class WindSupportsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    // The first is struck; the second and third stand behind it, near and far; the fourth beside the cone, the fifth behind but past its end.
    static readonly (int X, int Y)[] Fanned = [(205, 200), (222, 200), (234, 203), (212, 222), (245, 200)];

    [Theory]
    [InlineData("Fan The Flames I", 1)]
    [InlineData("Fan The Flames I", 20)]
    [InlineData("Fan The Flames II", 1)]
    [InlineData("Fan The Flames II", 20)]
    public void Fan_The_Flames_explodes_in_a_cone_behind_an_ignited_enemy(string support, int level)
    {
        if (!HitSupports) return;
        (int[] Lost, bool[] Burns) Fight(string? with, bool ignited)
        {
            var s = Equipped($"Staggering Palm:{level}", with, [], [.. Fanned.Select(c => Still(c.X, c.Y, Many))]);
            if (ignited)
            {
                Afflict(s, 0, "ignite", 0.001, 60);
                foreach (object dot in (System.Collections.IList)Hidden(s, "_spellDots")!) dot.GetType().GetField("Seconds")!.SetValue(dot, 4.0);
            }
            UseFirst(s, 0.5, 2.5);
            return (Losses(s, Fanned.Length), [.. Enumerable.Range(0, Fanned.Length).Select(i => s.BuffsOn(s.MonsterId(i)).Contains("ignited"))]);
        }
        var plain = Fight(null, true);
        var with = Fight(support, true);
        var cold = Fight(support, false);
        int[] more = [.. with.Lost.Zip(plain.Lost, (a, b) => a - b)];
        var fan = Effect(support.EndsWith("II") ? "TriggeredFanTheFlamesPlayerTwo" : "TriggeredFanTheFlamesPlayer").At(level)!.Combat!;
        var fire = fan.Sets![0].Weapon!["fire"];
        output.WriteLine($"{support} {level}: plain {string.Join(",", plain.Lost)} with {string.Join(",", with.Lost)} cold {string.Join(",", cold.Lost)} fire {fire} x{1 + fan.Hits[0].Multiplier / 10000.0}");
        Assert.True(more[0] > 0 && more[1] > 0 && more[2] > 0);
        Assert.Equal((0, 0), (more[3], more[4]));
        // The triggered skill's own fire damage times its own attack multiplier (-55 % at level 1, +63 % at level 20).
        double share = 1 + fan.Hits[0].Multiplier / 10000.0;
        Assert.InRange(more[1], Math.Floor(fire.Item1 * share), Math.Ceiling(fire.Item2 * share));
        Assert.Equal(more[1], more[2]);
        Assert.Equal(cold.Lost[1], plain.Lost[1]);                  // nobody burns: no explosion
        Assert.Equal([true, false, false, false, false], plain.Burns);
        Assert.Equal(support.EndsWith("II") ? [true, true, true, false, false] : [true, false, false, false, false], with.Burns);
        SupportProof.Of(support, "support_fan_the_flames_trigger_explosion_on_hit_vs_ignited_enemies");
    }
}
