using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Spiral Volley and Cluster Grenade at their first and last level (InstanceSessionPoe2.SpiralVolley.cs).</summary>
public class SkillsEastSpiralVolleyPoe2Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    const string Volley = "SpiralVolleyPlayer", Cluster = "ClusterGrenadePlayer";
    static int Arrows => Gem(Volley).Effect.Sets![0].Stats["base_number_of_projectiles"];

    static (int X, int Y) Round(int k, int of, double far) => (200 + (int)Math.Round(far * Math.Cos(2 * Math.PI * k / of)), 200 + (int)Math.Round(far * Math.Sin(2 * Math.PI * k / of)));

    static InstanceSessionPoe2 Fight(int level, int seed, int charges, params (int X, int Y)[] at)
    {
        var s = InFight(Volley, level, seed, [.. at.Select(c => Still(c.X, c.Y))]);
        if (charges > 0) s.GainCharges(ChargeTypePoe2.Frenzy, charges, 0.9);
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Its_arrows_go_straight_at_enemies_all_round_and_hit_each_once(int level)
    {
        if (!Ready) return;
        // Between the ways of a plain circle of 25, and at different distances.
        var at = Enumerable.Range(0, 7).Select(k => Round(k, 7, 25 + 3 * k)).ToArray();
        var lost = Use(Fight(level, 1, 0, at), 1, 4, x: 30, monsters: at.Length);
        Assert.Equal(Enumerable.Range(0, at.Length), lost.Select(l => l.Monster).Order());
        // An arrow for each: with more enemies than arrows some are left out.
        var crowd = Enumerable.Range(0, Arrows + 5).Select(k => Round(k, Arrows + 5, 40)).ToArray();
        Assert.Equal(Arrows, Use(Fight(level, 1, 0, crowd), 1, 4, x: 30, monsters: crowd.Length).Select(l => l.Monster).Distinct().Count());
        // One enemy alone, with all the arrows for it.
        Assert.Single(Use(Fight(level, 1, 0, (225, 200)), 1, 4, x: 30, monsters: 1));
        // Beyond the radius nothing aims at it: this one stands between two ways.
        double far = InstanceSessionPoe2.AreaCells(Data(Volley, level, 0, "active_skill_base_area_of_effect_radius")) + 15;
        double half = Math.PI / Arrows;
        Assert.Empty(Use(Fight(level, 1, 0, (200 + (int)Math.Round(far * Math.Cos(half)), 200 + (int)Math.Round(far * Math.Sin(half)))), 1, 4, x: 30, monsters: 1));
    }

    // The real client, ten uses (2026-12-27): 6.4 cells ahead at most, 3 to the side, 5 cells from the start at the end. Here he ends at 7 by the course of
    // the clip's root and at 8 without it (open: why the client stops earlier); in a straight line it was 15.
    [Fact]
    public void He_glides_the_way_he_faces_while_he_turns_once_round()
    {
        if (!Ready) return;
        var s = Fight(1, 1, 0);
        var way = new List<(int X, int Y)>();
        Use(s, 1, 4, x: 30, each: t => way.Add(s.PlayerCellAt(t)));
        output.WriteLine(string.Join(" ", way.Distinct()));
        Assert.InRange(way.Min(c => c.Y), 196, 199);
        Assert.InRange(way.Max(c => c.Y), 200, 201);
        Assert.InRange(way[^1].Y, 198, 201);
        Assert.InRange(way[^1].X, 206, PresetWorldPoe2.Clips.HasCourses ? 208 : 209);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_arrows_leave_along_the_clips_window(int level)
    {
        if (!Ready) return;
        var at = Enumerable.Range(0, Arrows).Select(k => Round(k, Arrows, 30)).ToArray();
        var lost = Use(Fight(level, 1, 0, at), 1, 4, x: 30, monsters: at.Length).OrderBy(l => l.At).ToList();
        Assert.Equal(Arrows, lost.Count);
        // All fly equally far: the first and the last hit are the window apart (0.196 to 0.777 of a clip of 1.25 s).
        double seconds = lost[^1].At - lost[0].At;
        Assert.InRange(seconds, 0.05, 1);
        Assert.InRange(lost[Arrows / 2].At - lost[0].At, seconds * 0.4, seconds * 0.6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Frenzy_Charges_make_it_deal_more_and_chain(int level)
    {
        if (!Ready) return;
        double any = 1 + Data(Volley, level, 0, "spiral_volley_damage_+%_final_when_frenzy_charges_consumed") / 100.0,
            each = Data(Volley, level, 0, "spiral_volley_damage_+%_final_per_frenzy_charge_consumed") / 100.0;
        double Hit(int charges) => Mean(k => Use(Fight(level, k, charges, (225, 200)), 1, 4, x: 30, monsters: 1).Single().Life);
        double plain = Hit(0);
        foreach (int charges in new[] { 1, 3 }) Assert.InRange(Hit(charges) / plain, any * (1 + each * charges) * 0.95, any * (1 + each * charges) * 1.05);

        // Enemies out of the radius, reached by a chain from the one before alone.
        double radius = InstanceSessionPoe2.AreaCells(Data(Volley, level, 0, "active_skill_base_area_of_effect_radius"));
        double half = Math.PI / Arrows;
        (int, int) Out(double far) => (200 + (int)Math.Round(far * Math.Cos(half)), 200 + (int)Math.Round(far * Math.Sin(half)));
        (int, int)[] line = [Out(radius - 5), Out(radius + 25), Out(radius + 55), Out(radius + 85)];
        Assert.Equal([0], Use(Fight(level, 1, 0, line), 1, 5, x: 30, monsters: 4).Select(l => l.Monster));
        var s = Fight(level, 1, 1, line);
        var chained = Use(s, 1, 5, x: 30, monsters: 4).Select(l => l.Monster).ToList();
        Assert.Equal(chained.Distinct().Count(), chained.Count);
        Assert.Equal(1 + Data(Volley, level, 0, "spiral_volley_X_chains_per_frenzy_charge_consumed"), chained.Count);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 5));
    }

    [Fact]
    public void An_arrow_has_its_levels_share()
    {
        if (!Ready) return;
        DealsItsShare(Volley, 0, (level, k) => Use(Fight(level, k, 0, (225, 200)), 1, 4, x: 30, monsters: 1).Single().Life);
    }

    // ---- Cluster Grenade ----

    static double Own(int set, string which = "") => InstanceSessionPoe2.AreaCells(Data(Cluster, 1, set, $"active_skill_base_{which}area_of_effect_radius"));

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_grenade_bursts_and_the_small_ones_three_seconds_later(int level)
    {
        if (!Ready) return;
        double fuse = Data(Cluster, level, 1, "base_skill_detonation_time") / 1000.0;
        // Where the grenade bursts, and out of every small one's reach (301 units and their radius).
        int beyond = (int)(301 / InstanceSessionPoe2.UnitsPerCell + Own(1)) + 8;
        var s = InFight(Cluster, level, 1, Still(230, 200), Still(230, 200 + beyond));
        int most = 0;
        double lie = 0, gone = 0;
        var lost = Use(s, 1, 9, x: 30, monsters: 2, each: t =>
        {
            int now = s.SmallGrenades.Count;
            if (most == 0 && now > 0) lie = t;
            if (most > 0 && now == 0 && gone == 0) gone = t;
            most = Math.Max(most, now);
        });
        Assert.Equal(Data(Cluster, level, 1, "base_number_of_projectiles"), most);
        Assert.InRange(lost[0].At - lie, -0.03, 0.03);
        Assert.InRange(gone - lie, fuse - 0.03, fuse + 0.03);
        Assert.DoesNotContain(lost, l => l.Monster == 1);
        Assert.InRange(SmallGrenadeHit(level, 1), 1, int.MaxValue);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_small_grenades_scatter_by_the_variances(int level)
    {
        if (!Ready) return;
        int count = Data(Cluster, level, 1, "base_number_of_projectiles");
        double turn = Data(Cluster, level, 1, "projectile_angle_variance") / 2.0, far = Data(Cluster, level, 1, "projectile_distance_variance");
        var lengths = new List<double>();
        var turns = new List<double>();
        for (int seed = 1; seed <= 40; seed++)
        {
            var s = InFight(Cluster, level, seed, Still(390, 390));
            s.DebuffRandom = new(seed);
            Use(s, 1, 4.5, x: 30);
            var lie = s.SmallGrenades;
            Assert.Equal(count, lie.Count);
            for (int k = 0; k < count; k++)
            {
                double x = lie[k].X - 230, y = lie[k].Y - 200, length = Math.Sqrt(x * x + y * y) * InstanceSessionPoe2.UnitsPerCell;
                lengths.Add(length);
                if (length > 150) turns.Add(Math.IEEERemainder(Math.Atan2(y, x) * 180 / Math.PI - 360.0 * k / count, 360));
            }
        }
        // An even roll over 1 to 301 units and over 35 degrees either way; a cell is some 11 units and here at most 4 degrees.
        Assert.InRange(lengths.Max(), far - 15, far + 1 + 8);
        Assert.InRange(lengths.Average(), far / 2 - 12, far / 2 + 12);
        Assert.InRange(lengths.Count(l => l < far / 4) / (double)lengths.Count, 0.19, 0.31);
        Assert.InRange(turns.Max(), turn - 4, turn + 4);
        Assert.InRange(turns.Min(), -turn - 4, -turn + 4);
        Assert.InRange(turns.Average(), -4, 4);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_grenade_and_the_small_ones_have_their_levels_share()
    {
        if (!Ready) return;
        DealsItsShare(Cluster, 0, (level, k) => Use(InFight(Cluster, level, k, Still(230, 200)), 1, 4, x: 30, monsters: 1).First().Life);
        DealsItsShare(Cluster, 1, (level, k) => SmallGrenadeHit(level, k));
    }
}
