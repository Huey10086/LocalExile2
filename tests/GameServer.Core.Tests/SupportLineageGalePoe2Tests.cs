using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Lundara's Gale (InstanceSessionPoe2.LineageGale.cs).
public class SupportLineageGalePoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData("Firestorm", 1, 0)]
    [InlineData("Firestorm", 20, 0)]
    [InlineData("Thunderstorm", 20, 0)]
    [InlineData("Tornado", 20, 0)]
    [InlineData("Firestorm", 20, 100)]
    public void Lundaras_Gale_sends_five_twisters_every_interval(string storm, int level, int recovery)
    {
        if (!HitSupports) return;
        var gale = PresetWorldPoe2.Gems.Triggered("TriggeredLundarasGalePlayer")!;
        var (least, most) = gale.At(level)!.Combat!.Sets![0].Damage["physical"];
        double interval = 2.5 / (1 + recovery / 100.0), mean = (least + most) / 2.0;
        // A ring round the storm, out of its own reach, which every twister has to pass.
        (int X, int Y) middle = (200, 200);
        var ring = Enumerable.Range(0, 120).Select(k => Still(middle.X + (int)Math.Round(60 * Math.Cos(k * Math.PI / 60)), middle.Y + (int)Math.Round(60 * Math.Sin(k * Math.PI / 60)), Many)).ToArray();
        (List<(double At, int I, int Lost)> Hits, List<(double At, int Flying)> Flying) Run(string? with)
        {
            var s = Equipped($"{storm}:{level}", with, [], ring);
            if (recovery != 0) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "GiveSpiritStats", "test", 0.5, new[] { ("base_cooldown_speed_+%", SkillCooldownPoe2.BaseCooldownSpeedStat, recovery) })!).Count();
            s.Handle(PresetWorldPoe2.UseAt(First, 1, 0), 0.5);
            s.Handle(Release, 0.52);
            var hits = new List<(double, int, int)>();
            var flying = new List<(double, int)>();
            double began = double.NaN;
            int[] life = [.. ring.Select((_, i) => s.MonsterLife(i))];
            for (double t = 0.53; t < 7; t += Frame)
            {
                s.Tick(t);
                if (double.IsNaN(began) && (s.SpellStorms.Count > 0 || ((System.Collections.ICollection)Hidden(s, "_spellGrounds")!).Count > 0)) began = t;
                if (double.IsNaN(began)) continue;
                flying.Add((t - began, s.GaleTwisters.Count));
                for (int i = 0; i < ring.Length; i++)
                    if (s.MonsterLife(i) is var left && left < life[i]) { hits.Add((t - began, i, life[i] - left)); life[i] = left; }
            }
            Assert.False(double.IsNaN(began));
            return (hits, flying);
        }
        var plain = Run(null);
        Assert.Empty(plain.Hits);
        Assert.All(plain.Flying, f => Assert.Equal(0, f.Flying));
        var (hits, flying) = Run("Lundara's Gale");
        double first = flying.First(f => f.Flying > 0).At;
        output.WriteLine($"{storm} {level} +{recovery}%: first at {first:0.00}, {hits.Count} hits, {string.Join(" ", hits.Take(12).Select(h => $"{h.At:0.00}/{h.I}:{h.Lost}"))} of {least}-{most}");
        Assert.InRange(first, interval - 0.02, interval + 0.04);
        // One more every 2.2 / 5 seconds; each flies for two.
        if (recovery == 0)
            foreach (var (after, twisters) in new[] { (0.2, 1), (0.6, 2), (1.0, 3), (1.45, 4), (1.9, 5), (2.2, 4) })
                Assert.Equal(twisters, flying.Last(f => f.At <= first + after).Flying);
        Assert.NotEmpty(hits);
        // Whole hits, and none on the same target within 0.66 s, whichever twister of one Gale it is (the next Gale has a list of its own).
        Assert.All(hits, h => Assert.InRange(h.Lost, mean * 0.97 - 1, mean * 1.03 + 1));
        foreach (var one in hits.Where(h => h.At < first + Math.Min(2.4, interval)).GroupBy(h => h.I))
            for (int k = 1; k < one.Count(); k++) Assert.True(one.ElementAt(k).At - one.ElementAt(k - 1).At > 0.64);
        SupportProof.Of("Lundara's Gale", "support_lundaras_gale_base_repeat_interval_ms", "support_lundaras_gale_cooldown_recovery_modifiers_also_apply_to_repeat_interval");
    }

    [Theory]
    [InlineData("IgnitedGround", true)]
    [InlineData("ChilledGround", true)]
    [InlineData("ShockedGround", true)]
    [InlineData("CausticCloud", false)]
    public void A_twister_of_Lundaras_Gale_gains_the_element_of_the_ground(string ground, bool gains)
    {
        if (!HitSupports) return;
        double First1(string? laid)
        {
            var ring = Enumerable.Range(0, 120).Select(k => Still(200 + (int)Math.Round(60 * Math.Cos(k * Math.PI / 60)), 200 + (int)Math.Round(60 * Math.Sin(k * Math.PI / 60)), Many)).ToArray();
            var s = Equipped("Firestorm", "Lundara's Gale", [], ring);
            s.GroundEffectsEnabled = true;
            if (laid is not null) s.LayGround(new GroundSpecPoe2(laid, 0, (200, 200), 20, 60, Hostile: false, Dot: [], Key: "test"), 0.5);
            s.Handle(PresetWorldPoe2.UseAt(First, 1, 0), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 6; t += Frame)
            {
                s.Tick(t);
                for (int i = 0; i < ring.Length; i++) if (s.MonsterLife(i) < Many) return Many - s.MonsterLife(i);
            }
            return 0;
        }
        double plain = First1(null), with = First1(ground);
        output.WriteLine($"{ground}: {plain} {with}");
        Assert.True(plain > 0);
        Assert.InRange(with / plain, (gains ? 1.5 : 1) - 0.02, (gains ? 1.5 : 1) + 0.02);
        SupportProof.Of("Lundara's Gale", "support_lundaras_gale_base_repeat_interval_ms");
    }

    // The way of 0x141fac9c0: forward at the speed on the whole, each leg as long as it may be, to one side and then the other.
    [Fact]
    public void A_twister_swings_from_side_to_side_and_goes_straight_on()
    {
        var legs = InstanceSessionPoe2.TwisterWay(new Poe2TinyMt(7, 2, 100, 0, 0, 0, 0, 0), (10, 20), 0, 69, 2);
        Assert.All(legs, l => Assert.InRange(l.Seconds, 0.6, 1.2));
        Assert.True(legs.Sum(l => l.Seconds) >= 2 && legs.SkipLast(1).Sum(l => l.Seconds) < 2);
        for (int k = 0; k < legs.Count; k++)
        {
            Assert.Equal(0, legs[k].Ax, 9);
            Assert.InRange(Math.Abs(legs[k].Ay) * InstanceSessionPoe2.UnitsPerCell, 400, 800);
            Assert.Equal(69, legs[k].Vx, 6);
            if (k > 0) Assert.Equal(-Math.Sign(legs[k - 1].Ay), Math.Sign(legs[k].Ay));
            if (k > 0) Assert.Equal(legs[k - 1].At(legs[k].From).Y, legs[k].Y, 6);
        }
        Assert.Equal(20, legs[0].At(legs[0].Seconds).Y, 6);         // the first swing ends on the line it began on
        Assert.Equal(10 + 69 * legs[0].Seconds, legs[0].At(legs[0].Seconds).X, 6);
    }
}
