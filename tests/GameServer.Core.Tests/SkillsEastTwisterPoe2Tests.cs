using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Twister (InstanceSessionPoe2.Twister.cs) and Elemental Sundering (InstanceSessionPoe2.ElementalSundering.cs) at their first and last level.</summary>
public class SkillsEastTwisterPoe2Tests
{
    const string Twister = "TwisterPlayer", Slash = "WhirlingSlashPlayer", Sunder = "ElementalSunderingPlayer";
    static uint Second => InstanceGemsPoe2.GemSkillId(1);

    static InstanceSessionPoe2 Fight(int level, int seed, params (int X, int Y)[] at) => InFight([Twister, Slash], level, seed, [.. at.Select(c => Still(c.X, c.Y))]);

    // A row of enemies across its way, wider than it strays: 800 units of acceleration for 1.2 s make 13 cells.
    const int Wide = 7;
    static (int X, int Y)[] Row(int x) => [.. Enumerable.Range(0, Wide).Select(k => (x, 200 + (k - Wide / 2) * 6))];

    // "Moves forward erratically": to one side and back to the other (the client's 0x141fbd7a0), not the same way each time, and never far from its line.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_goes_to_one_side_and_the_other_and_on_the_whole_straight_on(int level)
    {
        if (!Ready) return;
        var s = Fight(level, 1);
        List<(double X, double Y)> Way(double at)
        {
            var way = new List<(double, double)>();
            Use(s, at, at + 6, x: 20, monsters: 0, each: _ => { if (s.Twisters.Count > 0) way.Add((s.Twisters[^1].X, s.Twisters[^1].Y)); });
            return way;
        }
        var (one, other) = (Way(1), Way(8));
        foreach (var way in new[] { one, other })
        {
            double off = way.Max(p => Math.Abs(p.Y - 200));
            Assert.InRange(off, 2, 45);
            Assert.True(way.Zip(way.Skip(1)).All(p => p.Second.X > p.First.X), string.Join(" ", way.Where((_, k) => k % 10 == 0).Select(p => $"{p.X:0},{p.Y:0}")));
        }
        Assert.Contains(one.Zip(other), p => Math.Abs(p.First.Y - p.Second.Y) > 1);
    }

    // It comes back from a wall in its way and flies on for the time that is left.
    [Fact]
    public void A_wall_turns_it_back()
    {
        if (!Ready) return;
        var s = Fight(1, 1);
        typeof(InstanceSessionPoe2).GetField("_walkable", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, (Func<int, int, bool>)((x, _) => x < 260));
        double most = 0, last = 0;
        Use(s, 1, 6, x: 20, monsters: 0, each: _ => { if (s.Twisters.Count > 0) { last = s.Twisters[0].X; most = Math.Max(most, last); } });
        Assert.InRange(most, 250, 260);
        Assert.True(last < 200, $"ends at {last}");
    }

    // A whirlwind of so many stages stands there.
    static void Storm(InstanceSessionPoe2 s, int x, int y, int stages)
    {
        s.AllGlides = false;     // the set-up's own clip would carry him away from the scene
        Use(s, 1, 2.5, x: 10, skill: Second);
        s.AllGlides = true;
        var all = (System.Collections.IList)Field(s, "_whirlwinds")!;
        Assert.True(all.Count > 0, "no whirlwind");
        object storm = all[0]!;
        storm.GetType().GetField("Cell")!.SetValue(storm, (x, y));
        storm.GetType().GetField("Stages")!.SetValue(storm, stages);
        storm.GetType().GetField("Inside")!.SetValue(storm, false);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_runs_for_its_time_and_hits_and_blinds_what_it_passes_once_a_second(int level)
    {
        if (!Ready) return;
        double lasts = Data(Twister, level, 0, "base_skill_effect_duration") / 1000.0, speed = 750 / 10.87;     // its Projectiles row
        // Two rows it must cross, and one enemy it never comes to.
        var s = Fight(level, 1, [.. Row(215), .. Row(260), (230, 250)]);
        double first = 0, last = 0, far = 0;
        var blind = new HashSet<int>();
        var lost = Use(s, 1, 6, x: 20, monsters: 2 * Wide + 1, each: t =>
        {
            for (int i = 0; i < 2 * Wide; i++) if (s.HasBuff(s.MonsterId(i), InstanceSessionPoe2.BlindBuff, t)) blind.Add(i);
            if (s.Twisters.Count == 0) return;
            if (first == 0) first = t;
            (last, far) = (t, s.Twisters[0].X);
        });
        Assert.InRange(last - first, lasts - 0.05, lasts + 0.05);
        Assert.InRange((far - 200) / lasts, speed * 0.97, speed * 1.03);
        Assert.Contains(lost, l => l.Monster < Wide);
        Assert.Contains(lost, l => l.Monster is >= Wide and < 2 * Wide);
        Assert.DoesNotContain(lost, l => l.Monster == 2 * Wide);
        Assert.Equal(lost.Count, lost.Select(l => l.Monster).Distinct().Count());   // each once: it is past them within the second
        Assert.Equal(lost.Select(l => l.Monster).Order(), blind.Order());

        // One that stands still on an enemy strikes it once a second.
        var slow = Fight(level, 1, (215, 200));
        var hits = Use(slow, 1, 6, x: 20, monsters: 1, each: _ => { foreach (object t in (System.Collections.IList)Field(slow, "_twisters")!) { t.GetType().GetField("Rolls")!.SetValue(t, null); t.GetType().GetField("Speed")!.SetValue(t, 0.0); t.GetType().GetField("X")!.SetValue(t, 215.0); t.GetType().GetField("Y")!.SetValue(t, 200.0); } });
        double again = Data(Twister, level, 0, "twister_hit_interval_ms") / 1000.0;
        Assert.Equal((int)Math.Ceiling(lasts / again), hits.Count);
        Assert.All(hits.Zip(hits.Skip(1)), p => Assert.InRange(p.Second.At - p.First.At, again - 0.02, again + 0.05));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void A_whirlwind_gives_a_twister_and_80_percent_more_damage_for_each_stage(int level)
    {
        if (!Ready) return;
        double each = Data(Twister, level, 0, "twister_damage_+%_final_per_whirling_slash_stage") / 100.0;
        double Hit(int stages, int seed)
        {
            var s = Fight(level, seed, Row(270));
            if (stages > 0) Storm(s, 235, 200, stages);
            int most = 0;
            double life = 0;
            var lost = Use(s, 3, 8, x: 20, monsters: Wide, each: _ => most = Math.Max(most, s.Twisters.Count));
            Assert.Equal(1 + stages, most);
            if (stages > 0) Assert.Empty(s.Whirlwinds);
            life = lost[0].Life;
            // "Twisters fired at the same time can Hit the same target no more than once per second."
            Assert.All(lost.GroupBy(l => l.Monster), g => Assert.All(g.Zip(g.Skip(1)), p => Assert.True(p.Second.At - p.First.At > 0.98)));
            return life;
        }
        double plain = Mean(k => Hit(0, k));
        foreach (int stages in new[] { 1, 3 }) Assert.InRange(Mean(k => Hit(stages, k)) / plain, (1 + each * stages) * 0.93, (1 + each * stages) * 1.07);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void An_elemental_whirlwind_gives_it_half_its_damage_as_that_element(int level)
    {
        if (!Ready) return;
        double gain = Data(Twister, level, 0, "twister_gain_%_elemental_damage_of_corresponding_type") / 100.0;
        double Hit(DamageType? element, int seed)
        {
            var s = Fight(level, seed, Row(270));
            Storm(s, 235, 200, 1);
            object storm = ((System.Collections.IList)Field(s, "_whirlwinds")!)[0]!;
            if (element is { } on) ((System.Collections.IDictionary)storm.GetType().GetField("Boosts")!.GetValue(storm)!)[on] = null;
            DamageType? had = null;
            var lost = Use(s, 3, 8, x: 20, monsters: Wide, each: _ => had ??= s.Twisters.Select(t => t.Element).FirstOrDefault(e => e is not null));
            Assert.Equal(element, had);
            return lost[0].Life;
        }
        double plain = Mean(k => Hit(null, k));
        foreach (var element in new[] { DamageType.Fire, DamageType.Cold, DamageType.Lightning })
            Assert.InRange(Mean(k => Hit(element, k)) / plain, (1 + gain) * 0.93, (1 + gain) * 1.07);
    }

    // KeywordPopups BloodGroundBoost: "Twister: Gains 50% of damage as extra Physical damage."
    [Fact]
    public void Blood_ground_gives_it_half_its_damage_as_physical()
    {
        if (!Ready) return;
        double Hit(bool bloody, int seed)
        {
            var s = Fight(20, seed, Row(215));
            s.GroundEffectsEnabled = true;
            if (bloody) foreach (var _ in (IEnumerable<byte[]>)Call(s, "AddGround", new GroundSpecPoe2("Blood", 0, (203, 200), 6, 20, Hostile: true, Dot: []), 0.5)!) { }
            return Use(s, 1, 4, x: 20, monsters: Wide)[0].Life;
        }
        Assert.InRange(Mean(k => Hit(true, k)) / Mean(k => Hit(false, k)), 1.42, 1.58);
    }

    [Fact]
    public void Twister_has_its_levels_share()
    {
        if (!Ready) return;
        DealsItsShare(Twister, 0, (level, k) => Use(Fight(level, k, Row(215)), 1, 4, x: 20, monsters: Wide)[0].Life);
    }

    static void Ail(InstanceSessionPoe2 s, int set, int i)
    {
        if (set == 1) Freeze(s, i, 60);
        else if (set == 3) Shock(s, i, 60);
        else Call(s, "SpellAddDot", i, "ignite", 0.001, 60.0, 0.9);
    }

    static InstanceSessionPoe2 Sundered(int level, int seed, params (int X, int Y)[] at) => InFight(Sunder, level, seed, [.. at.Select(c => Still(c.X, c.Y))]);

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Elemental_Sunderings_pulse_consumes_each_ailment_for_an_explosion_of_its_own(int level)
    {
        if (!Ready) return;
        // Nothing without an ailment, nor beyond the pulse.
        int reach = (int)InstanceSessionPoe2.AreaCells(Data(Sunder, level, 0, "active_skill_base_area_of_effect_radius"));
        Assert.Empty(Use(Sundered(level, 1, (210, 200)), 1, 3, monsters: 1));
        var beyond = Sundered(level, 1, (200, 200 + reach + 12));
        Ail(beyond, 1, 0);
        Assert.Empty(Use(beyond, 1, 3, monsters: 1));

        foreach (int set in new[] { 1, 2, 3 })
        {
            double wide = InstanceSessionPoe2.AreaCells(Data(Sunder, level, set, "active_skill_base_area_of_effect_radius"));
            // The one with the ailment, one in its explosion and one out of it.
            var s = Sundered(level, 1, (215, 200), (215, 200 + (int)wide - 2), (215, 200 - (int)wide - 10));
            Ail(s, set, 0);
            Assert.Equal([0, 1], Use(s, 1, 3, monsters: 3).Where(l => l.Life > 0).Select(l => l.Monster).Order());
            // Consumed: a second pulse finds none.
            Assert.Empty(Use(s, 3, 5, monsters: 3));
        }
        // An enemy with all three explodes three times.
        double Sum(int seed, params int[] sets)
        {
            var s = Sundered(level, seed, (215, 200));
            foreach (int set in sets) Ail(s, set, 0);
            return Use(s, 1, 3, monsters: 1).Sum(l => l.Life);
        }
        double one = Mean(k => Sum(k, 1)), two = Mean(k => Sum(k, 2)), three = Mean(k => Sum(k, 3));
        Assert.InRange(Mean(k => Sum(k, 1, 2, 3)) / (one + two + three), 0.95, 1.05);
        Assert.InRange(one / two, Share(Sunder, level, 1) / Share(Sunder, level, 2) * 0.93, Share(Sunder, level, 1) / Share(Sunder, level, 2) * 1.07);
        Assert.InRange(three / two, Share(Sunder, level, 3) / Share(Sunder, level, 2) * 0.9, Share(Sunder, level, 3) / Share(Sunder, level, 2) * 1.1);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Elemental_Sundering_consumes_no_more_than_twenty_ailments_and_has_its_levels_share()
    {
        if (!Ready) return;
        int most = Data(Sunder, 1, 0, "elemental_sundering_number_of_explosion_allowed");
        (int, int)[] crowd = [.. Enumerable.Range(0, most + 5).Select(k => (195 + k % 5 * 2, 195 + k / 5 * 2))];
        var s = Sundered(1, 1, crowd);
        for (int i = 0; i < crowd.Length; i++) Ail(s, 3, i);
        Use(s, 1, 3);
        Assert.Equal(crowd.Length - most, Enumerable.Range(0, crowd.Length).Count(i => ShockUntil(s, i) > 3));
        foreach (int set in new[] { 1, 2, 3 })
            DealsItsShare(Sunder, set, (level, k) => { var f = Sundered(level, k, (215, 200)); Ail(f, set, 0); return Use(f, 1, 3, monsters: 1)[0].Life; });
    }
}
