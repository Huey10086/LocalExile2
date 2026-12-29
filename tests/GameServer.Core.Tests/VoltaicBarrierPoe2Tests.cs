using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Voltaic Barrier and the supports that lay it another way (InstanceSessionPoe2.VoltaicBarrier.cs). The player stands at (200, 200) and raises
/// it to the right, 30 cells away.</summary>
public class VoltaicBarrierPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    const string Barrier = "Voltaic Barrier";

    static InstanceSessionPoe2 Raised(string? support, string[] others, params Poe2Monster[] monsters)
    {
        var s = Equipped(Barrier, support, others, monsters);
        s.Arrange("free", 0.49);      // it costs Runic Ward too, and this player has none
        s.Arrange("tp", 0.98, "200", "200");
        s.Handle(PresetWorldPoe2.UseAt(First, 30, 0), 1);
        s.Handle(Release, 1.02);
        return s;
    }

    // When it stands, looked for at every frame.
    static double Stands(InstanceSessionPoe2 s)
    {
        for (double t = 1.03; t < 4; t += Frame)
        {
            s.Tick(t);
            if (s.VoltaicLines(t).Count > 0) return t;
        }
        throw new InvalidOperationException("no barrier");
    }

    static double Far((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    [Fact]
    public void A_pair_of_pylons_stands_across_the_aim_for_six_seconds()
    {
        if (!HitSupports) return;
        var s = Raised(null, [], Still(400, 400, Many));
        double from = Stands(s);
        Assert.Equal([((230, 230), (230, 170))], s.VoltaicLines(from));
        Assert.Single(s.VoltaicLines(from + 5.9));
        Assert.Empty(s.VoltaicLines(from + 6.05));
    }

    [Fact]
    public void Who_is_caught_between_them_is_hit_four_times_a_second()
    {
        if (!HitSupports) return;
        // On the line, at its end, before it and beyond the end.
        var s = Raised(null, [], Still(230, 200, Many), Still(230, 225, Many), Still(215, 200, Many), Still(230, 245, Many));
        double from = Stands(s);
        var hits = new List<double>();
        int life = s.MonsterLife(0), first = 0;
        for (double t = from + Frame; t < from + 7; t += Frame)
        {
            s.Tick(t);
            if (s.MonsterLife(0) == life) continue;
            if (first == 0) first = life - s.MonsterLife(0);
            life = s.MonsterLife(0);
            hits.Add(t - from);
        }
        Assert.Equal(23, hits.Count);               // 0.3 s, then each 0.25 s of 6
        Assert.Equal(0.3, hits[0], 0.04);
        Assert.Equal(0.3 + 22 * 0.25, hits[^1], 0.06);
        var (low, high) = s.MainHandRange();
        double share = GemNamed(Barrier).Levels.First(l => l.GemLevel == GemNamed(Barrier).Levels.Where(x => x.GemLevel <= 20).Max(x => x.GemLevel)).Combat!.Sets![0].Multiplier;
        output.WriteLine($"{first} of {low}-{high}, multiplier {share}");
        Assert.InRange(first, low * (1 + share / 10000) * 0.95, high * (1 + share / 10000) * 1.05);
        Assert.True(s.MonsterLife(1) < Many);
        Assert.Equal((Many, Many), (s.MonsterLife(2), s.MonsterLife(3)));
    }

    [Fact]
    public void A_second_barrier_ends_the_first()
    {
        if (!HitSupports) return;
        var s = Raised(null, [], Still(400, 400, Many));
        double from = Stands(s);
        To(s, from, from + 1.5);
        s.Handle(PresetWorldPoe2.UseAt(First, 0, 20), from + 1.5);
        s.Handle(Release, from + 1.52);
        To(s, from + 1.53, from + 3.5);
        Assert.Equal([((170, 220), (230, 220))], s.VoltaicLines(from + 3.5));
    }

    [Theory]
    [InlineData("Fortress I")]
    [InlineData("Fortress II")]
    public void Fortress_lays_it_round_the_aim(string support)
    {
        if (!HitSupports) return;
        var s = Raised(support, [], Still(230, 200, Many), Still(290, 200, Many));
        double from = Stands(s);
        var lines = s.VoltaicLines(from);
        Assert.Equal(10, lines.Count);              // 60 / 6
        Assert.All(lines, l => Assert.Equal((60.0, 60.0), (Far(l.A, (230, 200)), Far(l.B, (230, 200))), (a, b) => Math.Abs(a.Item1 - b.Item1) < 1.5 && Math.Abs(a.Item2 - b.Item2) < 1.5));
        Assert.All(lines.Zip(lines.Skip(1)), p => Assert.Equal(p.First.B, p.Second.A));
        Assert.Equal((290, 200), lines[0].A);
        To(s, from, from + 1);
        Assert.Equal(Many, s.MonsterLife(0));       // in the middle of the circle
        Assert.True(s.MonsterLife(1) < Many);
    }

    [Fact]
    public void Ahns_Citadel_lays_it_away_from_the_player()
    {
        if (!HitSupports) return;
        var s = Raised("Ahn's Citadel", [], Still(300, 200, Many), Still(230, 225, Many));
        double from = Stands(s);
        var lines = s.VoltaicLines(from);
        Assert.Equal((212, 200), lines[0].A);
        Assert.Equal((320, 200), lines[^1].B);      // twice the area radius of 60
        To(s, from, from + 1);
        Assert.True(s.MonsterLife(0) < Many);
        Assert.Equal(Many, s.MonsterLife(1));       // where a pylon stands without it
    }

    [Theory]
    [InlineData("Poisonburst Arrow")]
    [InlineData("Fireball")]
    public void A_projectile_through_it_sends_beams_from_whom_it_hits(string projectile)
    {
        if (!HitSupports) return;
        // One behind the barrier in the way, three round it within the beams' reach, out of the shot's own way.
        double low = 0, high = 0;
        int[] Lost(bool raised)
        {
            Poe2Monster[] all = [Still(250, 200, Many), Still(258, 212, Many), Still(258, 188, Many), Still(400, 400, Many)];
            var s = Equipped(projectile, null, [Barrier], all);
            if (projectile == "Fireball") s.Arrange("wear", 0.9, SpiritKitPoe2.Mace);       // the barrier and its beam deal a weapon's damage
            s.Arrange("free", 0.95);       // after the item: putting it on sets the Runic Ward to what the gear gives
            (low, high) = s.MainHandRange();
            uint wall = InstanceGemsPoe2.GemSkillId(1);
            s.Arrange("tp", 0.98, "200", "200");
            double at = 1;
            if (raised)
            {
                s.Handle(PresetWorldPoe2.UseAt(wall, 20, 0), 1);
                s.Handle(Release, 1.02);
                at = Stands(s) + 1;
                To(s, at - 1, at);
            }
            s.Handle(PresetWorldPoe2.UseAt(First, 50, 0), at);
            s.Handle(Release, at + 0.02);
            To(s, at + 0.03, at + 3);
            return [.. Enumerable.Range(0, 4).Select(i => Many - s.MonsterLife(i))];
        }
        var (with, without) = (Lost(true), Lost(false));
        var beam = PresetWorldPoe2.Gems.Triggered("VoltaicBarrierTriggeredChainLightningPlayer")!;
        double share = 1 + beam.Levels.Single(l => l.GemLevel == 20).Combat!.Sets![0].Multiplier / 10000.0;
        output.WriteLine($"{string.Join(' ', with)} / {string.Join(' ', without)}; {share} of {low}-{high}");
        Assert.True(without[0] > 0);
        foreach (int i in new[] { 1, 2 }) Assert.InRange(with[i] - without[i], low * share * 0.95, high * share * 1.05);
        Assert.Equal(0, with[3]);
    }
}
