using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

public class ScatteredFragmentsPoe2Tests : SkillSurveyKitPoe2
{
    [Fact]
    public void Scattered_Haemocrystals_fly_from_one_cell_instead_of_two()
    {
        if (!HitSupports) return;
        int Distance(string? support)
        {
            var s = Equipped("Escape Shot", support, [], Still(225, 200, Many));
            s.TriggerRandom = new ItemWorldPoe2.Always(0);
            var gem = PresetWorldPoe2.Gems.Triggered("TriggeredHaemocrystalsPlayer");
            var ready = WornStats.Call(s, "Ready", First, gem, (205, 200), 1.0, 1.0, 0, new[] { (Poe2DamageType.Physical, 100) });
            WornStats.Call(s, "ScatterFragments", ready, (205, 200), 1, 1.0, (0d, 0d));
            var fragment = Assert.Single(s.FragmentsWaiting);
            Assert.Equal(200, fragment.Y);
            return fragment.X - 205;
        }
        Assert.Equal(2, Distance(null));
        Assert.Equal((int)Math.Round(Flies(0)), Distance("Scattered Fragments"));
        SupportProof.Of("Scattered Fragments", "skill_fragment_min_firing_distance_override");
    }

    [Fact]
    public void Scattered_fragments_draw_their_distance_from_a_normal_distribution()
    {
        if (!HitSupports) return;
        const double roll = 0.999;
        List<(double Angle, double Far)> Places(string? support)
        {
            var s = Equipped("Escape Shot", support, [], Still(225, 200, Many));
            s.TriggerRandom = new ItemWorldPoe2.Always(roll);
            var gem = PresetWorldPoe2.Gems.Triggered("TriggeredSupportFrozenSpiteIceFragmentPlayer");
            var ready = WornStats.Call(s, "Ready", First, gem, (205, 200), 1.0, 1.0, 0, new[] { (Poe2DamageType.Cold, 100) });
            WornStats.Call(s, "ScatterFragments", ready, (205, 200), 16, 1.0, (0d, 1d));
            return [.. s.FragmentsWaiting.Select(f => (Math.Atan2(f.Y - 200, f.X - 205), Math.Sqrt(Math.Pow(f.X - 205, 2) + Math.Pow(f.Y - 200, 2))))];
        }
        Assert.All(Places(null), p => Assert.InRange(p.Angle, 0.97, 1.03));
        var places = Places("Scattered Fragments");
        Assert.Equal(16, places.Count);
        Assert.All(places, p => Assert.InRange(p.Angle, 0.97, 1.03));       // the support changes how far, not which way
        Assert.All(places, p => Assert.InRange(p.Far, Flies(roll) - 1, Flies(roll) + 1));
        SupportProof.Of("Scattered Fragments", "skill_fragments_use_normal_distribution");
    }

    // The client's distance (0x141ed3bdf) from the support's 1 to 90 cells when both draws give `roll`.
    static double Flies(double roll) =>
        1 + 89 * (Math.Sqrt(0.5) + Math.Sqrt(-2 * Math.Log(1 - roll)) * Math.Cos(Math.Tau * roll) / 3);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_warcry_can_only_detonate_scattered_ice_after_each_fragment_lands(bool attack)
    {
        if (!HitSupports) return;
        var s = Equipped("Escape Shot", "Scattered Fragments", [], Still(225, 200, Many));
        s.TriggerRandom = s.DebuffRandom = new ItemWorldPoe2.Always(0.25);
        var gem = PresetWorldPoe2.Gems.Triggered(attack ? "EscapeShotIceFragmentPlayer" : "TriggeredSupportFrozenSpiteIceFragmentPlayer");
        var ready = WornStats.Call(s, "Ready", First, gem, (205, 200), 1.0, 1.0, 0, new[] { (Poe2DamageType.Cold, 100) })!;
        const int count = 5;
        if (attack) WornStats.Call(s, "ScatterFragments", Member(ready, "Use"), count, (205, 200), 1.0);
        else WornStats.Call(s, "ScatterFragments", ready, (205, 200), count, 1.0, null);
        var cry = new SkillModifiers();
        cry.Stats["support_warcries_detonate_your_ice_fragments"] = 1;
        int Break(double t) => (int)WornStats.Call(s, "BreakIce", cry, (205, 200), 100d, new List<byte[]>(), t)!;
        Assert.Equal(count, s.WaitingFragments + s.FragmentsWaiting.Count);
        Assert.Equal(0, Break(1.01));
        var sequence = (ushort)Member(ready, "Sequence");
        if (sequence == InstanceSessionPoe2.NoActionSequence) sequence = (ushort)Hidden(s, "_clientSequence")!;
        // All five cover the same way. The variation is rolled separately for each clone.
        double speed = 320 / Poe2AnimationClock.UnitsPerCell * (attack ? 1.8 : 1) * 1.30;
        var times = Enumerable.Range(2, count).Select(clone =>
            1.0 + Flies(0.25) / speed / (1 + new Poe2TinyMt(sequence, (byte)clone, s.PlayerId, 0, 0, 0, 0, 0).Uniform(-0.45f, 0.45f))).Order().ToArray();
        foreach (double t in times)
        {
            Assert.Equal(0, Break(t - 0.0001));
            Assert.Equal(1, Break(t + 0.0001));
        }
        Assert.Equal(0, s.WaitingFragments + s.FragmentsWaiting.Count);
        SupportProof.Of("Scattered Fragments", "support_scattered_fragments_projectile_speed_+%_final",
            "support_scattered_fragments_projectile_speed_+%_variation_final");
    }

    [Fact]
    public void Escape_shot_obeys_the_ice_fragment_distance_override()
    {
        if (!HitSupports) return;
        static double Span(string? support)
        {
            var s = Equipped("Escape Shot", support, [], Still(225, 200, Many));
            s.DebuffRandom = new ItemWorldPoe2.Always(0.999);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 25, 0), 0.6);
            s.Handle(Release, 0.62);
            To(s, 0.63, 2);
            var cells = ((System.Collections.IEnumerable)Hidden(s, "_fragments")!).Cast<object>().SelectMany(g => (List<(int X, int Y)>)Member(g, "Cells")).ToList();
            return cells.Max(p => cells.Max(q => Math.Sqrt(Math.Pow(p.X - q.X, 2) + Math.Pow(p.Y - q.Y, 2))));
        }
        Assert.InRange(Span(null), 36, 73);      // where the client itself draws them
        Assert.InRange(Span("Scattered Fragments"), 1.9 * Flies(0.999), 2 * Flies(0.999) + 2);
        SupportProof.Of("Scattered Fragments", "skill_fragment_max_firing_distance_override");
    }
}
