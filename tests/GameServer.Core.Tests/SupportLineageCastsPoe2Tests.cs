using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Solerai's Spite, Trickster's Shard and Morgana's Tempest (InstanceSessionPoe2.LineageCasts.cs, Spells.cs).
public class SupportLineageCastsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    static double IgniteOn(InstanceSessionPoe2 s, int i, double now)
    {
        double most = 0;
        foreach (object d in (System.Collections.IEnumerable)Hidden(s, "_spellDots")!)
            if ((int)Member(d, "Monster") == i && (string)Member(d, "Key") == "ignite" && now < (double)Member(d, "Until")) most = Math.Max(most, (double)Member(d, "PerSecond"));
        return most;
    }

    static void Burn(InstanceSessionPoe2 s, int i, double perSecond, double until, double now) =>
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "SpellAddDot", i, "ignite", perSecond, until, now, "ignited")!).Count();

    [Theory]
    [InlineData("Solerai's Spite")]
    [InlineData(null)]
    public void Solerais_Spite_makes_a_sun_of_the_ignite(string? support)
    {
        if (!HitSupports) return;
        // The bolt flies on through the first: the others stand beside its way. The one struck; one within the Sun's 3 metres; one it reaches as it follows; one it never does.
        double near = InstanceSessionPoe2.AreaCells(20), later = InstanceSessionPoe2.AreaCells(30) + 25;
        var s = Equipped("Frostbolt", support, [], Still(230, 200, Many), Still(230, 200 - (int)near, Many), Still(230, 200 + (int)later, Many), Still(500, 500, Many));
        Burn(s, 0, 1000, 60, 0.6);
        s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 230, 200), 1);
        s.Handle(Release, 1.02);
        double hit = double.NaN, reached = double.NaN, gone = double.NaN;
        double[] burns = [];
        for (double t = 1.03; t < 9; t += Frame)
        {
            s.Tick(t);
            if (double.IsNaN(hit) && s.SoleraisSuns.Count > 0) hit = t;
            if (s.SoleraisSuns.Count == 0) { if (burns.Length > 0 && double.IsNaN(gone)) gone = t; continue; }
            if (burns.Length == 0 && t > hit + 0.1) burns = [.. Enumerable.Range(0, 4).Select(i => IgniteOn(s, i, t))];
            if (double.IsNaN(reached) && IgniteOn(s, 2, t) > 0) reached = t;
        }
        output.WriteLine($"{support}: hit {hit:0.##}, burns {string.Join(",", burns)}, reached {reached:0.##}, gone {gone:0.##}");
        if (support is null) { Assert.Empty(burns); Assert.Equal(0, IgniteOn(s, 1, 8)); return; }
        Assert.Equal([1000.0, 1000.0, 0.0, 0.0], burns);
        Assert.InRange(reached - hit, 1.5, 3.5);         // 25 cells beyond its reach, at 10 cells a second, less the body's size
        Assert.InRange(gone - hit, 4.9, 5.2);
        Assert.Equal(0, IgniteOn(s, 3, 8));
        SupportProof.Of(support, "trigger_solerais_spite_orb_on_hit_vs_ignited_enemies");
    }

    [Fact]
    public void Solerais_Spite_takes_the_ignite_away_and_has_three_uses()
    {
        if (!HitSupports) return;
        Assert.False(GemNamed("Solerai's Spite").Effect.Is("Minion"));
        // A hit of fire as large as the enemy's life, with every roll in its favour.
        bool Ignited(string? with)
        {
            var s = Equipped("Fireball", with, [], Still(230, 200, Many));
            Put(s, "_random", new Middle(0));
            _ = ((IEnumerable<byte[]>)SkillsEastWorldPoe2.Call(s, "ApplyHitAilments", First, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false),
                s.GemModifiers(First), 0, new List<(Poe2DamageType, int)> { (Poe2DamageType.Fire, Many) }, 0.5, true)!).Count();
            return s.BuffsOn(s.MonsterId(0)).Contains("ignited");
        }
        Assert.True(Ignited(null));
        Assert.False(Ignited("Solerai's Spite"));
        var world = Equipped("Frostbolt", "Solerai's Spite", [], Still(230, 200, Many));
        var m = WornStats.Call(world, "GemModifiers", First)!;
        for (int k = 0; k < 5; k++)
        {
            Burn(world, 0, 1000, 60, 1);
            _ = ((IEnumerable<byte[]>)WornStats.Call(world, "SoleraisSpite", First, m, 0, (230, 200), 1.0)!).Count();
        }
        Assert.Equal(3, world.SoleraisSuns.Count);
        Assert.Equal(1000, IgniteOn(world, 0, 1));       // on cooldown nothing is consumed
        SupportProof.Of("Solerai's Spite", "never_ignite");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Tricksters_Shard_casts_again_with_its_fourth_mimic(int level)
    {
        if (!HitSupports) return;
        (List<int> Lost, List<int> Standing, int Later) Fight(string? with)
        {
            var s = Equipped($"Ice Nova:{level}", with, [], Still(208, 200, Many));
            List<int> lost = [], standing = [];
            for (int k = 0; k < 4; k++)
            {
                int before = s.MonsterLife(0);
                double at = 1 + k * 1.1;
                s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 208, 200), at);
                s.Handle(Release, at + 0.02);
                To(s, at + 0.03, at + 1.05);
                lost.Add(before - s.MonsterLife(0));
                standing.Add(s.FracturedMimics(at + 1.05));
            }
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 208, 200), 6);
            s.Handle(Release, 6.02);
            To(s, 6.03, 7.2);
            int one = s.FracturedMimics(7.2);
            To(s, 7.2, 12.5);
            return (lost, standing, one * 10 + s.FracturedMimics(12.5));
        }
        var plain = Fight(null);
        var with = Fight("Trickster's Shard");
        output.WriteLine($"{level}: {string.Join(",", plain.Lost)} -> {string.Join(",", with.Lost)}; {string.Join(",", with.Standing)}");
        Assert.Equal([0, 0, 0, 0], plain.Standing);
        Assert.Equal([1, 2, 3, 0], with.Standing);
        for (int k = 0; k < 3; k++) Assert.Equal(plain.Lost[k], with.Lost[k]);
        // Four casts, each with 50 % less damage, each a whole number of its own.
        Assert.InRange(with.Lost[3] - plain.Lost[3], 4 * (plain.Lost[3] * 0.5 - 1), 4 * (plain.Lost[3] * 0.5 + 1));
        Assert.Equal(10, with.Later);                    // one more, gone after its 5 seconds
        SupportProof.Of("Trickster's Shard", "support_tricksters_shard_trigger_fractured_self_on_cast", "skill_used_by_fractured_mimic_spell_damage_+%_final");
    }

    [Fact]
    public void Morganas_Tempest_moves_smaller_storms_faster_and_one_more()
    {
        if (!HitSupports) return;
        const string Support = "Morgana's Tempest";
        (List<(double After, int X)> Way, int Storms, double Radius) Cast(string? support)
        {
            var s = Armed("Firestorm", support);
            List<(double, int)> way = [];
            double began = double.NaN, radius = 0;
            int storms = 0;
            for (int k = 0; k < 6; k++)
            {
                double at = 0.5 + k * 1.2;
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), at);
                s.Handle(Release, at + 0.02);
                for (double t = at + 0.03; t < at + 1.2; t += Frame)
                {
                    s.Tick(t);
                    storms = Math.Max(storms, s.SpellStorms.Count);
                    if (k > 0 || s.SpellStorms is not [var place, ..]) continue;
                    if (double.IsNaN(began)) began = t;
                    way.Add((t - began, place.X - 200));
                    if (radius == 0)
                        foreach (object storm in (System.Collections.IEnumerable)Hidden(s, "_spellStorms")!) radius = (double)storm.GetType().GetMethod("Radius")!.Invoke(storm, [t])!;
                }
            }
            return (way, storms, radius);
        }
        var plain = Cast(null);
        var with = Cast(Support);
        output.WriteLine($"{plain.Storms} at {plain.Radius:0.##} -> {with.Storms} at {with.Radius:0.##}; {with.Way[^1]}");
        Assert.All(plain.Way, w => Assert.Equal(20, w.X));
        Assert.Equal(0, with.Way[0].X);
        Assert.All(with.Way, w => Assert.InRange(w.X, Math.Max(0, w.After - 0.25) * 40 - 1.01, Math.Max(0, w.After - 0.25) * 40 + 1.01));
        Assert.Equal(plain.Storms + 1, with.Storms);
        Assert.InRange(with.Radius / plain.Radius, Math.Sqrt(0.75) - 0.04, Math.Sqrt(0.75) + 0.04);
        SupportProof.Of(Support, "storm_skills_spawn_at_initiator_location", "support_storm_base_movement_speed", "support_approaching_storms_movement_speed_+%_final",
            "support_approaching_storms_area_of_effect_+%_final", "support_storm_skill_limit_+");
    }

    [Fact]
    public void Lineage_casts_support_by_their_types()
    {
        if (!HitSupports) return;
        foreach (var (support, takes, refuses) in new[] { ("Solerai's Spite", "Frostbolt", "Boneshatter"), ("Trickster's Shard", "Ice Nova", "Boneshatter"), ("Morgana's Tempest", "Firestorm", "Frostbolt") })
            Assert.Equal((support, true, false), (support, Supports(takes, support), Supports(refuses, support)));
    }
}
