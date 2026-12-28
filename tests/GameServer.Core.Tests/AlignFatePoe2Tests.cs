using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Align Fate (InstanceSessionPoe2.AlignFate.cs).</summary>
public class AlignFatePoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SpiritKitPoe2
{
    const string Fate = "AlignFatePlayer";

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", Fate)]
    [InlineData(1, 12.0)]
    [InlineData(20, 9.15)]
    public void Align_Fate_casts_the_players_spells_in_its_time_and_makes_the_same_spell_stronger_once(int level, double every)
    {
        if (!Ready) return;
        List<(double At, int Dealt)> Visages(string first, string? second, bool on = true)
        {
            var s = Fight(first, 20, on ? Fate : null, level, second: second);
            Even(s);
            List<(double, int)> hits = [];
            int was = s.MonsterLife(0);
            for (double t = 1; t < 60; t += 1 / 60.0)
            {
                s.Tick(t);
                if (s.MonsterLife(0) < was) hits.Add((t, was - s.MonsterLife(0)));
                was = s.MonsterLife(0);
            }
            return hits;
        }
        var own = Fight("ArcPlayer", 20, null, 1);
        Even(own);
        int plain = Use(own, Slot(0), 1);
        var one = Visages("ArcPlayer", null);
        output.WriteLine($"{plain}; {string.Join(" ", one)}");
        Assert.True(one.Count >= 3);
        Assert.All(one, h => Assert.InRange(h.Dealt, plain - 1, plain + 1));
        Assert.All(one.Zip(one.Skip(1)), p => Assert.InRange(p.Second.At - p.First.At, every / 1.25 - 0.05, every / 1.25 + 0.05));
        var two = Visages("ArcPlayer", "IceNovaPlayer");                      // 25 % more often for each
        Assert.All(two.Zip(two.Skip(1)), p => Assert.InRange(p.Second.At - p.First.At, every / 1.5 - 0.8, every / 1.5 + 0.8));
        Assert.True(two.Count > one.Count);
        Assert.Empty(Visages("ArcPlayer", null, on: false));
        foreach (string unfit in new[] { "ArmourBreakerPlayer", "FrostBombPlayer", "IncineratePlayer" }) Assert.Empty(Visages(unfit, null));

        // The player's own cast after it: 30 % more, once.
        var fated = Fight("ArcPlayer", 20, Fate, level);
        Even(fated);
        Assert.InRange(Use(fated, Slot(0), 1), plain - 1, plain + 1);
        double t0 = 3.4;
        while (fated.FatedSpell == 0 && t0 < 20) { fated.Tick(t0); t0 += 1 / 60.0; }
        Assert.Equal(Slot(0), fated.FatedSpell);
        Run(fated, t0, t0 + 1.5);
        Assert.InRange(Use(fated, Slot(0), t0 + 1.5), plain * 1.3 - 1.5, plain * 1.3 + 1.5);
        Assert.InRange(Use(fated, Slot(0), t0 + 4), plain - 1, plain + 1);
    }
}
