using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

public class ScatteredFragmentsPoe2Tests : SkillSurveyKitPoe2
{
    [Fact]
    public void Scattered_Haemocrystals_can_land_one_cell_away_instead_of_two()
    {
        if (!HitSupports || !Protocol.Poe2Build.Is101) return;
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
        Assert.Equal(1, Distance("Scattered Fragments"));
        SupportProof.Of("Scattered Fragments", "skill_fragment_min_firing_distance_override");
    }

    [Fact]
    public void Scattered_fragments_draw_angles_about_the_centre_of_their_cone()
    {
        if (!HitSupports || !Protocol.Poe2Build.Is101) return;
        const int samples = 256;
        double[] Angles(string? support)
        {
            var s = Equipped("Escape Shot", support, [], Still(225, 200, Many));
            s.TriggerRandom = new ItemWorldPoe2.Always(0.999);
            var gem = PresetWorldPoe2.Gems.Triggered("TriggeredSupportFrozenSpiteIceFragmentPlayer");
            var ready = WornStats.Call(s, "Ready", First, gem, (205, 200), 1.0, 1.0, 0, new[] { (Poe2DamageType.Cold, 100) });
            WornStats.Call(s, "ScatterFragments", ready, (205, 200), samples, 1.0, (0d, 1d));
            return [.. s.FragmentsWaiting.Select(f => Math.Atan2(f.Y - 200, f.X - 205))];
        }
        Assert.All(Angles(null), a => Assert.InRange(a, 0.97, 1.03));
        var angles = Angles("Scattered Fragments");
        Assert.Equal(samples, angles.Length);
        Assert.All(angles, a => Assert.InRange(a, -1.01, 1.01));
        Assert.InRange(angles.Average(), -0.1, 0.1);
        Assert.InRange(Math.Sqrt(angles.Average(a => a * a)), 0.36, 0.52);
        Assert.True(angles.Count(a => Math.Abs(a) < 0.25) > angles.Count(a => Math.Abs(a) >= 0.75));
        SupportProof.Of("Scattered Fragments", "skill_fragments_use_normal_distribution");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_warcry_can_only_detonate_scattered_ice_after_each_fragment_lands(bool attack)
    {
        if (!HitSupports || !Protocol.Poe2Build.Is101) return;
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
        // All five cover the same 23.25 cells. The variation is rolled separately for each clone.
        double speed = 320 / Poe2AnimationClock.UnitsPerCell * (attack ? 1.8 : 1) * 1.30;
        var times = Enumerable.Range(2, count).Select(clone =>
            1.0 + 23.25 / speed / (1 + new Poe2TinyMt(sequence, (byte)clone, s.PlayerId, 0, 0, 0, 0, 0).Uniform(-0.45f, 0.45f))).Order().ToArray();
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
        if (!HitSupports || !Protocol.Poe2Build.Is101) return;
        static double Span(string? support)
        {
            var s = Equipped("Escape Shot", support, [], Still(225, 200, Many));
            s.DebuffRandom = new ItemWorldPoe2.Always(0.999);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 25, 0), 0.6);
            s.Handle(Release, 0.62);
            To(s, 0.63, 2);
            var g = ((System.Collections.IEnumerable)Hidden(s, "_fragments")!).Cast<object>().First();
            var cells = (List<(int X, int Y)>)Member(g, "Cells");
            return cells.Max(p => cells.Max(q => Math.Sqrt(Math.Pow(p.X - q.X, 2) + Math.Pow(p.Y - q.Y, 2))));
        }
        Assert.InRange(Span(null), 64, 72);
        Assert.InRange(Span("Scattered Fragments"), 170, 182);
        SupportProof.Of("Scattered Fragments", "skill_fragment_max_firing_distance_override");
    }
}
