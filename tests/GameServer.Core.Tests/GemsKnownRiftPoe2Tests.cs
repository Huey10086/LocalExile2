using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>Electromagnetism: three shocked enemies near the one hit open a Shocking Rift (InstanceSessionPoe2.ShockingRift.cs).</summary>
public class GemsKnownRiftPoe2Tests : SkillSurveyKitPoe2
{
    // Mace Strike on the first of the monsters, so many of them shocked; when and how much the second one lost.
    private static (InstanceSessionPoe2 Session, List<(double At, int Lost)> Losses, double Hit) Strikes(string? support, int shocked, bool shown = false)
    {
        var s = Equipped("Mace Strike", support, [], Still(205, 200, Many), Still(206, 206, Many), Still(206, 194, Many), Still(217, 200, Many));
        s.ShockingRiftShown = shown;
        for (int i = 0; i < shocked; i++) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ShockWith", i, 0.2, 60.0, 0u, 0.5)!).Count();
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 0.5);
        s.Handle(Release, 0.52);
        var losses = new List<(double, int)>();
        double hit = double.NaN;
        for (double t = 0.53; t < 7; t += 0.005)
        {
            int had = s.MonsterLife(1);
            s.Tick(t);
            if (double.IsNaN(hit) && s.MonsterLife(0) < Many) hit = t;
            if (s.MonsterLife(1) < had) losses.Add((t, had - s.MonsterLife(1)));
            if (shocked == 3 && support is not null && !double.IsNaN(hit) && t < hit + 1) Assert.Single(s.ShockingRifts);
        }
        Assert.False(double.IsNaN(hit));
        Assert.Empty(s.ShockingRifts);
        return (s, losses, hit);
    }

    [Fact]
    public void Three_shocked_enemies_open_a_rift_that_pulses_five_times()
    {
        if (!HitSupports) return;
        var (s, losses, hit) = Strikes("Electromagnetism", 3);
        Assert.Equal(5, losses.Count);
        const double Every = 0.85 / (1 + 3 * 0.25);      // three shocks consumed
        for (int k = 0; k < 5; k++) Assert.Equal(hit + Every * (k + 1), losses[k].At, 0.02);
        for (int k = 1; k < 4; k++) Assert.Equal(1 + 0.2 * k, losses[k].Lost / (double)losses[0].Lost, 0.03);
        Assert.True(losses[4].Lost > 1.8 * 1.05 * losses[0].Lost, $"{losses[4].Lost} {losses[0].Lost}");     // the final one's own damage
        foreach (int i in new[] { 0, 1, 2 }) Assert.DoesNotContain("shocked", s.BuffsOn(s.MonsterId(i)));
        Assert.Empty(Strikes("Electromagnetism", 2).Losses);
        Assert.Empty(Strikes(null, 3).Losses);
        SupportProof.Of("Electromagnetism", "try_consuming_shock_or_electrocute_to_trigger_shocking_rift_in_radius_on_hit", "consume_shock_or_electrocute_of_X_enemies_to_trigger_shocking_rift");
    }

    [Fact]
    public void A_shown_rift_draws_enemies_in()
    {
        if (!HitSupports) return;
        double Far(bool shown)
        {
            var c = Strikes("Electromagnetism", 3, shown).Session.MonsterCell(3, 7);
            return Math.Sqrt((c.X - 205) * (c.X - 205) + (c.Y - 200) * (c.Y - 200));
        }
        Assert.Equal(12, Far(false), 0.01);
        Assert.InRange(Far(true), 0, 8);
    }
}
