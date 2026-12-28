using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

// Spell Echo and Spell Cascade (InstanceSessionPoe2.SpellCopies.cs), each against the same spell without it.
public class SpellCopiesPoe2Tests : SkillSurveyKitPoe2
{
    // One cast of Ice Nova among monsters on a grid 5 cells apart: when each of them lost life (seconds after the first) and how much.
    static Dictionary<(int X, int Y), List<(double After, double Lost)>> NovaHits(string? support)
    {
        var gem = GemNamed("Ice Nova");
        List<SavedGem> gems = [new(gem.Hash, 20, 0)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 0, 0));
        (int X, int Y)[] cells = [.. from x in Enumerable.Range(-14, 29) from y in Enumerable.Range(-14, 29) where (x, y) != (0, 0) select (x * 5, y * 5)];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), gems, [.. cells.Select(c => Still(200 + c.X, 200 + c.Y, Many))], new Middle(0.5));
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        for (double t = 0.02; t < 0.5; t += Frame) s.Tick(t);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 1, 0), 0.5);
        s.Handle(Release, 0.52);
        double[] life = [.. cells.Select((_, i) => (double)s.MonsterLife(i))];
        var hits = cells.ToDictionary(c => c, _ => new List<(double, double)>());
        double first = double.NaN;
        for (double t = 0.53; t < 4; t += Frame)
        {
            s.Tick(t);
            for (int i = 0; i < cells.Length; i++)
            {
                double left = s.MonsterLife(i);
                if (left >= life[i]) continue;
                if (double.IsNaN(first)) first = t;
                hits[cells[i]].Add((t - first, life[i] - left));
                life[i] = left;
            }
        }
        return hits;
    }

    [Theory]
    [InlineData("Spell Echo", 1)]
    [InlineData("Zarokh's Refrain", 3)]
    public void Spell_Echo_casts_again_after_half_a_second_with_forty_percent_more_area(string support, int times)
    {
        if (!HitSupports) return;
        var plain = NovaHits(null);
        Assert.All(plain.Values, h => Assert.True(h.Count <= 1));
        var with = NovaHits(support);
        Assert.Equal(plain.Where(h => h.Value.Count == 1).Select(h => h.Key), with.Where(h => h.Value.Any(x => x.After < 0.1)).Select(h => h.Key));
        var echo = with.Where(h => h.Value.Any(x => x.After > 0.1)).ToList();
        // Each echo half a second after the one before.
        Assert.All(echo, h => Assert.Equal(times, h.Value.Count(x => x.After > 0.1)));
        Assert.All(echo, h => Assert.All(h.Value.Where(x => x.After > 0.1).Select((x, k) => (x.After, k)), x => Assert.InRange(x.After, 0.5 * (x.k + 1) - 2 * Frame, 0.5 * (x.k + 1) + 2 * Frame)));
        double was = Reach(plain.Where(h => h.Value.Count == 1), (0, 0)), now = Reach(echo, (0, 0));
        Assert.InRange(now / was, Math.Sqrt(1.4) - 0.1, Math.Sqrt(1.4) + 0.1);
        SupportProof.Of(support, "support_spell_echo_number_of_echo_cascades", "echoed_spell_area_of_effect_+%");
    }

    [Fact]
    public void Spell_Cascade_casts_again_to_both_sides()
    {
        if (!HitSupports) return;
        var with = NovaHits("Spell Cascade");
        var middle = with.Where(h => h.Value.Any(x => x.After < 0.1)).ToList();
        var sides = with.Where(h => h.Value.Any(x => x.After > 0.1)).ToList();
        Assert.All(sides, h => Assert.All(h.Value.Where(x => x.After > 0.1), x => Assert.InRange(x.After, 0.25 - 2 * Frame, 0.25 + 2 * Frame)));
        // Two circles, one on each side of the player, at the same distance, each a fifth smaller in area than the middle one.
        var far = sides.MaxBy(h => h.Key.X * h.Key.X + h.Key.Y * h.Key.Y).Key;
        var one = sides.Where(h => h.Key.X * far.X + h.Key.Y * far.Y > 0 && h.Value.Count(x => x.After > 0.1) == 1).ToList();
        var other = sides.Where(h => h.Key.X * far.X + h.Key.Y * far.Y < 0 && h.Value.Count(x => x.After > 0.1) == 1).ToList();
        Assert.InRange(one.Count / (double)other.Count, 0.85, 1.18);
        Assert.InRange(sides.Sum(h => h.Value.Count(x => x.After > 0.1)) / (2.0 * middle.Count), 0.7, 0.9);
        SupportProof.Of("Spell Cascade", "support_spell_cascade_number_of_cascades_per_side", "support_spell_cascade_area_of_effect_+%_for_cascade");
    }

    [Fact]
    public void Cascades_lie_on_the_clients_axis()
    {
        Assert.Equal((10, 32.16, 50), (InstanceSessionPoe2.CascadeStep(5), Math.Round(InstanceSessionPoe2.CascadeStep(24), 2), InstanceSessionPoe2.CascadeStep(60)));
        var axes = Enumerable.Range(1, 50).Select(n => InstanceSessionPoe2.CascadeAxis((ushort)(0x8000 + n), 7)).ToList();
        Assert.Equal(axes[0], InstanceSessionPoe2.CascadeAxis(0x8001, 7));
        Assert.True(axes.Distinct().Count() > 40);
        Assert.All(axes, a => Assert.InRange(Math.Sqrt(a.X * a.X + a.Y * a.Y), 98, 100.01));
    }
}
