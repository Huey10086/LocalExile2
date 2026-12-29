using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class SparkRedirectPoe2Tests : SkillSurveyKitPoe2
{
    // A known path with two right-angle turns, ending halfway into its last leg.
    static readonly Poe2SparkPath.Flight Spark = new([
        new((0, 0), (10, 0), 0, 1),
        new((10, 0), (10, 10), 1, 2),
        new((10, 10), (20, 10), 2, 3)], 2.5f, 2.5);

    [Fact]
    public void Fork_rotates_the_remaining_turns_without_restarting_time()
    {
        var fork = Poe2SparkPath.Redirect(Spark, 0.5, (0, 0), (5, 0), (0, 1), 0, null);
        Assert.Equal(new Poe2SparkPath.Leg((5, 0), (5, 5), 0.5, 1), fork.Legs[0]);
        Assert.Equal((-5, 5), fork.Legs[1].To);
        Assert.Equal((-5.0, 10.0), Poe2SparkPath.At(fork, fork.End));
        Assert.Equal(Spark.End, fork.End);
        var second = Poe2SparkPath.Redirect(fork, 1.5, (0, 0), (0, 5), (1, 0), 0, null);
        Assert.Equal(1.5, second.Legs[0].Start);
        Assert.Equal(Spark.End, second.End);
    }

    [Fact]
    public void Chain_aims_at_its_target_then_resumes_turns()
    {
        var chain = Poe2SparkPath.Redirect(Spark, 0.5, (0, 0), (5, 0), (0, 1), 12, null);
        Assert.Equal((5, 15), chain.Legs[1].To);
        Assert.Equal((15, 15), chain.Legs[2].To);
    }

    [Fact]
    public void Redirect_tests_its_own_terrain_and_keeps_the_original_distance_limit()
    {
        var blocked = Poe2SparkPath.Redirect(Spark, 0.5, (0, 0), (5, 0), (1, 0), 0, (x, _) => x < 8);
        Assert.All(blocked.Legs, leg => Assert.True(leg.To.X < 8));
        var limit = Poe2SparkPath.Redirect(Spark, 0.5, (0, 0), (147, 0), (1, 0), 0, null);
        Assert.Equal(0.8, limit.End, 8);
    }

    [Fact]
    public void A_child_uses_the_random_cursor_at_contact_even_if_the_parent_would_have_hit_a_wall()
    {
        var stats = new Poe2SparkPath.Stats(1200, 20, 5, 70);
        Poe2SparkPath.Flight Cast(Func<int, int, bool>? terrain) =>
            Poe2SparkPath.Fly(new(42, 2, 0, 3), (0, 0), (30, 0), 850, stats, terrain);
        var free = Cast(null);
        var clipped = Cast((x, _) => x < 6);
        Assert.Equal((5, 0), clipped.Legs[0].To);
        Assert.True(free.Legs[0].To.X >= 10);
        double hit = clipped.Legs[0].End * 0.4;
        Poe2SparkPath.Flight Child(Poe2SparkPath.Flight parent, int side) =>
            Poe2SparkPath.Redirect(parent, hit, (0, 0), (2, 0), (0, side), 0, null);
        var a = Child(clipped, 1);
        var b = Child(free, 1);
        Assert.Equal(b.Legs.ToArray(), a.Legs.ToArray());
        Assert.Equal((2, free.Legs[0].To.X - 2), a.Legs[0].To);
        Assert.Contains(a.Legs, l => l.To.X != 2);
        Assert.True(Child(clipped, -1).Legs[0].To.Y < 0);
        Assert.Equal(a.Legs.ToArray(), Child(clipped, 1).Legs.ToArray());
        Assert.Equal(free.Duration, a.Duration);
    }

    [Fact]
    public void A_redirect_before_the_boundary_can_travel_back_until_its_own_cutoff()
    {
        var parent = Poe2SparkPath.Fly(new(9, 2, 0, 8), (0, 0), (100, 0), 1000,
            new Poe2SparkPath.Stats(10000, 20, AbsoluteAngleOverrideDegrees: 15));
        Assert.True(parent.End < parent.Duration);
        double hit = parent.End - 0.01;
        var child = Poe2SparkPath.Redirect(parent, hit, (0, 0), (149, 0), (-1, 0), 25, null);
        Assert.Equal((124, 0), child.Legs[0].To);
        Assert.InRange(child.End, parent.End + 0.2, parent.Duration);
        Assert.Equal(parent.Duration, child.Duration);
        var next = Poe2SparkPath.Redirect(child, hit + 0.03, (0, 0), (146, 0), (1, 0), 10, null);
        Assert.InRange(next.End, hit + 0.03, hit + 0.13);
        Assert.Equal(150.0, Poe2SparkPath.At(next, next.End).X, 6);
    }

    [Fact]
    public void A_chain_turns_at_the_aimed_cell_and_measures_time_on_its_own_terrain()
    {
        var parent = Poe2SparkPath.Fly(new(4, 2, 0, 4), (0, 0), (100, 0), 830, new Poe2SparkPath.Stats(1200, 20));
        var open = Poe2SparkPath.Redirect(parent, 0.02, (0, 0), (2, 0), (0, 1), 23, null);
        var cut = Poe2SparkPath.Redirect(parent, 0.02, (0, 0), (2, 0), (0, 1), 23, (_, y) => y < 7);
        Assert.Equal((2, 23), open.Legs[0].To);
        Assert.Equal((2, 6), cut.Legs[0].To);
        Assert.Equal((open.Legs[0].End - 0.02) * 6 / 23, cut.Legs[0].End - 0.02, 6);
        Assert.All(cut.Legs, l => Assert.True(l.To.Y < 7));
    }

    [Fact]
    public void A_chain_can_turn_back_to_a_target_outside_the_original_fan()
    {
        if (!HitSupports || !ProjectileContinuationPoe2.Enabled) return;
        var s = WithMana(Leveled("Spark", "Chain I", 1, Still(208, 200, Many), Still(190, 200, Many)));
        s.ProjectileGeometry = s.SparkPaths = true;
        SkillsWestWorldPoe2.Use(s, 1, 4, 100);
        Assert.NotEmpty(s.LastSparks);
        Assert.True(s.MonsterLife(0) < Many);
        Assert.True(s.MonsterLife(1) < Many);
    }
}
