using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Accelerated Growth and Malignant Growth: a plant that becomes Overgrown triggers an explosive flower (InstanceSessionPoe2.ExplosiveGrowth.cs).</summary>
public class ExplosiveGrowthPoe2Tests
{
    const string Accelerated = "SupportExplosiveGrowthPlayer", Malignant = "SupportExplosiveGrowthPlayerTwo";
    const int Much = 1_000_000_000;

    static bool HasData => Ready && PresetWorldPoe2.Gems.Triggered("TriggeredExplosiveGrowthPlayer") is not null;

    static InstanceSessionPoe2 World(string plant, string? support, string? ground, params Poe2Monster[] monsters)
    {
        List<SavedGem> gems = [new(Gem(plant).Hash, 20, 0)];
        if (support is not null) gems.Add(new(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == support).Hash, 1, 0, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Druid, gems, monsters, random: new Random(1));
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("mana", 0.01, "on");
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.GroundEffectsEnabled = true;
        if (ground is not null) s.LayGround(new(ground, 0, (200, 200), 100, 60, Hostile: false, Dot: [], Key: "test"), 0.9);
        return s;
    }

    static double Far((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // One flower for a fissure, 5 cells to the secondary radius off it, that bursts over its area after its delay.
    [Theory]
    [InlineData(Accelerated, 10, 18, 1.2, 150, 225)]
    [InlineData(Malignant, 20, 25, 3.0, 225, 338)]
    public void A_fissure_that_overgrows_sets_off_one_flower(string support, int range, int radius, double delay, int least, int most)
    {
        if (!HasData) return;
        // A field of enemies round the fissure, so that some stand in the burst and some do not.
        var field = Enumerable.Range(0, 60).Select(k => Still(190 + k % 10 * 12, 155 + k / 10 * 18, Much)).ToArray();
        var s = World("EntanglePlayer", support, "Oasis", field);
        ((int X, int Y) Cell, double At)? seen = null;
        double grew = 0;
        s.Handle(PresetWorldPoe2.UseAt(Slot(0), 20, 0), 1);
        s.Handle(Release, 1.05);
        double t = 1.06;
        for (; t < 4 && seen is null; t += 0.01)
        {
            s.Tick(t).Count();
            if (s.ExplosiveFlowers is [var flower, ..]) (seen, grew) = (flower, t);
        }
        Assert.NotNull(seen);
        var (cell, at) = seen.Value;
        Assert.InRange(at - grew, delay - 0.31, delay + 0.31);
        double off = s.VineFissures[0].Min(p => Math.Min(Far(p.From, cell), Far(p.To, cell)));
        Assert.True(off <= range + 8, $"{off}");
        // Just before the burst and just after it: what stands in the area loses the spell's damage, the rest at most a vine's.
        for (; t < at - 0.02; t += 0.01) { s.Tick(t).Count(); Assert.Single(s.ExplosiveFlowers); }
        var before = field.Select((_, i) => s.MonsterLife(i)).ToList();
        for (; t < at + 0.02; t += 0.01) s.Tick(t).Count();
        Assert.Empty(s.ExplosiveFlowers);
        double reach = InstanceSessionPoe2.AreaCells(radius);
        int inside = 0;
        for (int i = 0; i < field.Length; i++)
        {
            double lost = before[i] - s.MonsterLife(i), far = Far(s.MonsterCell(i, t), cell);
            if (far <= reach - 1) { inside++; Assert.True(lost >= least * 0.8, $"{lost} at {far}"); Assert.True(lost <= most + 100, $"{lost}"); }
            else if (far > reach + 5) Assert.True(lost < least * 0.8, $"{lost} at {far}");
        }
        Assert.True(inside > 0);
        for (; t < 9; t += 0.02) { s.Tick(t).Count(); Assert.Empty(s.ExplosiveFlowers); }     // once for a fissure
        SupportProof.Of(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == support).Name, "support_explosive_growth_trigger_explosion_on_plant_growth");
    }

    [Theory]
    [InlineData(null, "Oasis")]
    [InlineData(Malignant, null)]
    [InlineData(Malignant, "ChilledGround")]
    public void No_flower_without_the_support_or_the_water(string? support, string? ground)
    {
        if (!HasData) return;
        var s = World("EntanglePlayer", support, ground);
        s.Handle(PresetWorldPoe2.UseAt(Slot(0), 20, 0), 1);
        s.Handle(Release, 1.05);
        for (double t = 1.06; t < 6; t += 0.02) { s.Tick(t).Count(); Assert.Empty(s.ExplosiveFlowers); }
    }

    // Each vine is a plant of its own.
    [Fact]
    public void Every_overgrown_vine_sets_one_off()
    {
        if (!HasData) return;
        var s = World("ThrashingVinesPlayer", Malignant, "Oasis", Still(220, 200, Much));
        s.Handle(PresetWorldPoe2.UseAt(Slot(0), 20, 0), 1);
        s.Handle(Release, 1.05);
        var flowers = new HashSet<((int, int), double)>();
        for (double t = 1.06; t < 6; t += 0.02) { s.Tick(t).Count(); foreach (var f in s.ExplosiveFlowers) flowers.Add(f); }
        Assert.True(flowers.Count >= 4, $"{flowers.Count}");
    }

    // The client is sent the action (0x1f9) once for a plant, without a name in Game_POE2_UNTRIED since the lab has seen it.
    [Fact]
    public void The_client_hears_of_it_once()
    {
        if (!HasData) return;
        Assert.DoesNotContain("explosive_growth", InstanceSessionPoe2.UntriedNames);
        var s = World("EntanglePlayer", Malignant, "Oasis", Still(220, 200, Much));
        s.Untried = InstanceSessionPoe2.UntriedFrom("");
        var sent = Use(s, 1, 6, 20);
        Assert.Equal(1, sent.Count(m => m.Message[0] == 0x01 && m.Message[1] == 0xf9));
    }

    // 0x141fbedd0: 5 cells to the range away, up to 0.3 seconds beside the delay, and off closed ground when there is any way.
    [Fact]
    public void The_place_is_the_clients_own_roll()
    {
        var rolls = Enumerable.Range(1, 400).Select(n => InstanceSessionPoe2.GrowthPlace((ushort)n, 77, (200, 200), 20, (_, _) => true)).ToList();
        Assert.All(rolls, r => { Assert.InRange(r.Beside, -0.3001, 0.3001); Assert.InRange(Far(r.Cell, (200, 200)), 3.5, 20.01); });
        Assert.True(rolls.Select(r => r.Cell).Distinct().Count() > 200);
        Assert.Equal(rolls[0], InstanceSessionPoe2.GrowthPlace(1, 77, (200, 200), 20, (_, _) => true));
        // A wall on one side: ten tries leave hardly any beyond it.
        Assert.True(Enumerable.Range(1, 400).Count(n => InstanceSessionPoe2.GrowthPlace((ushort)n, 77, (200, 200), 20, (x, _) => x <= 200).Cell.X > 200) < 4);
    }
}
