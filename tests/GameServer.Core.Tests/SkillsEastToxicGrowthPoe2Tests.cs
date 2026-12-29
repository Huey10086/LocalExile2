using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Toxic Growth at its first and last level (InstanceSessionPoe2.ToxicGrowth.cs).</summary>
public class SkillsEastToxicGrowthPoe2Tests
{
    const string Growth = "ToxicGrowthPlayer", Poisoner = "PoisonBurstArrowPlayer";
    static uint Second => InstanceGemsPoe2.GemSkillId(1);
    static double Fuse(int level) => Data(Growth, level, 0, "base_skill_detonation_time") / 1000.0;
    static double Radius(int units) => InstanceSessionPoe2.AreaCells(units);
    static int Base(int level) => Data(Growth, level, 1, "active_skill_base_area_of_effect_radius");

    // The first pustule stands at (230, 200): the others fall where the seed says, so what is measured stands by it alone.
    static InstanceSessionPoe2 Fight(int level, int seed, params (int X, int Y)[] at) => InFight([Growth, Poisoner], level, seed, [.. at.Select(c => Still(c.X, c.Y))]);

    static void OnlyTheFirst(InstanceSessionPoe2 s)
    {
        var all = (System.Collections.IList)Field(s, "_pustules")!;
        while (all.Count > 1) all.RemoveAt(1);
    }

    static void Poison(InstanceSessionPoe2 s, double perSecond, double until, double now)
    {
        object p = ((System.Collections.IList)Field(s, "_pustules")!)[0]!;
        ((List<(double, double, int)>)p.GetType().GetField("Poisons")!.GetValue(p)!).Add((perSecond, until, 1));
        _ = now;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_arrow_leaves_a_pustule_that_bursts_after_its_time_and_the_oldest_go_over_the_limit(int level)
    {
        if (!Ready) return;
        int arrows = Data(Growth, level, 0, "base_number_of_projectiles"), limit = Data(Growth, level, 0, "number_of_poisonbloom_arrow_bloom_allowed");
        var s = Fight(level, 1, (230, 200));
        var lost = Use(s, 1, 4, x: 30, monsters: 1);
        Assert.Equal(arrows, s.Pustules.Count);
        Assert.NotEmpty(lost);   // the impact
        OnlyTheFirst(s);
        double landed = lost[0].At;
        var burst = Later(s, 4, landed + Fuse(level) + 1)[0];   // then the poison it leaves, which always comes with it (set 1)
        Assert.InRange(burst.At - landed, Fuse(level) - 0.03, Fuse(level) + 0.03);
        Assert.Empty(s.Pustules);

        var many = Fight(level, 1, (100, 100));
        for (int k = 0; k < limit / arrows + 1; k++) Use(many, 1 + 2 * k, 3 + 2 * k, x: 20 + 5 * k);
        Assert.Equal(limit, many.Pustules.Count);
        Assert.DoesNotContain((220, 200), many.Pustules.Select(p => p.Cell));
    }

    // A pustule is poisoned as an enemy's poison would.
    [Fact]
    public void The_trainer_lists_the_pustules_and_poisons_the_one_it_is_shown()
    {
        if (!Ready) return;
        var s = Fight(20, 1, (230, 200));
        Use(s, 1, 2.5, x: 30, monsters: 1);
        OnlyTheFirst(s);
        var cell = Assert.Single(s.Pustules).Cell;
        var listed = ((List<object>)s.Arrange("effects", 2.5).Result.Data!).Where(e => (string)e.GetType().GetProperty("kind")!.GetValue(e)! == "pustule");
        Assert.Single(listed);
        Assert.False(s.Arrange("poison-plant", 2.5, $"{cell.X + 5}", $"{cell.Y}", "1000").Result.Ok);
        Assert.True(s.Arrange("poison-plant", 2.5, $"{cell.X}", $"{cell.Y}", "1000").Result.Ok);
        s.Tick(2.6);
        Assert.InRange(Assert.Single(s.Pustules).Stored, 90, 110);
    }

    static List<Loss> Later(InstanceSessionPoe2 s, double from, double until, int monsters = 1)
    {
        var lost = new List<Loss>();
        var lives = Enumerable.Range(0, monsters).Select(i => (int)s.MonsterLife(i)).ToArray();
        for (double t = from; t < until; t += 0.01)
        {
            s.Tick(t);
            for (int i = 0; i < monsters; i++)
                if ((int)s.MonsterLife(i) is var left && left != lives[i]) { lost.Add(new(t, i, lives[i] - left)); lives[i] = left; }
        }
        return lost;
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Poison_brings_the_burst_sooner_and_makes_it_larger_and_stronger(int level)
    {
        if (!Ready) return;
        int most = Data(Growth, level, 0, "toxic_pustule_poison_damage_taken_for_max_damage_and_area_bonus"), faster = Data(Growth, level, 0, "toxic_pustule_duration_expires_1%_faster_per_x_poison_millidamage_taken"),
            wider = Data(Growth, level, 0, "toxic_pustule_max_additional_burst_base_radius_+");
        double more = 1 + Data(Growth, level, 0, "toxic_pustule_max_burst_damage_+%_final_from_stored_poison") / 100.0;
        // One by the pustule, one that only a grown burst reaches.
        int beyond = (int)Radius(Base(level) + wider) - 1;
        Assert.True(beyond > Radius(Base(level)) + 3);
        (double Took, double Life, bool Far) Burst(int seed, double perSecond)
        {
            var s = Fight(level, seed, (230, 200), (230, 200 + beyond));
            double landed = Use(s, 1, 4, x: 30, monsters: 1)[0].At;
            OnlyTheFirst(s);
            if (perSecond > 0) Poison(s, perSecond, 100, 4);
            var lost = Later(s, 4, landed + Fuse(level) + 0.5, 2).Where(l => l.Life > 0).ToList();
            var first = lost.First(l => l.Monster == 0);
            return (first.At - landed, first.Life, lost.Any(l => l.Monster == 1 && Math.Abs(l.At - first.At) < 0.005));
        }
        double plain = Mean(k => Burst(k, 0).Life);
        Assert.False(Burst(1, 0).Far);
        // The whole amount within a second: the clock runs at 1 + damage x 10 / faster.
        double rate = most * 1.02;
        var full = Burst(1, rate);
        Assert.True(full.Far);
        double at = Solve(4, rate * 10 / faster, level, full.Took);
        Assert.InRange(at, 0.97, 1.03);
        // It bursts before it has taken all when that is soon enough: the share it had by then.
        double had = Math.Min(1, (full.Took - (4 - Landed(level))) * rate / most);
        Assert.InRange(Mean(k => Burst(k, rate).Life) / plain, 1 + (more - 1) * had * 0.9 - 0.05, 1 + (more - 1) * had * 1.1 + 0.05);
    }

    static double Landed(int level) => Use(Fight(level, 1, (230, 200)), 1, 4, x: 30, monsters: 1)[0].At;

    // The clock of a pustule at `took`, of its fuse: 1 a second before the poison at `from`, then growing by `grows` a second each second.
    static double Solve(double from, double grows, int level, double took)
    {
        double before = from - Landed(level), after = took - before;
        return (before + after + grows * after * after / 2) / Fuse(level);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Another_skills_poison_reaches_it_and_its_own_does_not(int level)
    {
        if (!Ready) return;
        var s = Fight(level, 1, (230, 200));
        Use(s, 1, 4, x: 30);
        OnlyTheFirst(s);
        Assert.Equal(0, s.Pustules[0].Stored);
        for (double at = 4; at < 5; at += 1) Use(s, at, at + 0.9, target: 0, skill: Second);
        Assert.True(s.Pustules.Count == 0 || s.Pustules[0].Stored > 0);
        // Without the other skill it still stands then, unpoisoned.
        var alone = Fight(level, 1, (230, 200));
        Use(alone, 1, 4.9, x: 30);
        OnlyTheFirst(alone);
        Assert.Equal(0, Assert.Single(alone.Pustules).Stored);
    }

    // A pustule alone at (230, 200), the second gem used at 4 s by a character whose hits poison or do not.
    static InstanceSessionPoe2 Alone(string second, int level, bool poisons, params (int X, int Y)[] at)
    {
        var s = InFight([Growth, second], level, 1, [.. at.Select(c => Still(c.X, c.Y))]);
        Use(s, 1, 3.5, x: 30);
        OnlyTheFirst(s);
        if (poisons) s.BonusPlayerStats["base_chance_to_poison_on_hit_%"] = 100;
        return s;
    }

    [Theory]
    [InlineData("ReapPlayer", 1)]
    [InlineData("ReapPlayer", 20)]
    [InlineData("EssenceDrainPlayer", 1)]
    [InlineData("EssenceDrainPlayer", 20)]
    [Trait("Confirms", Growth)]
    public void A_spells_poison_reaches_a_pustule(string spell, int level)
    {
        if (!Ready) return;
        double Stored(bool poisons)
        {
            var s = Alone(spell, level, poisons);
            double most = 0;
            Use(s, 3.5, 4.6, x: 30, skill: Second, each: _ => most = Math.Max(most, s.Pustules.Select(p => p.Stored).DefaultIfEmpty().Max()));
            return most;
        }
        Assert.Equal(0, Stored(false));
        Assert.True(Stored(true) > 0);
    }

    // Poisonbloom.ot: an enemy that projectiles collide with, one cell in size.
    [Theory]
    [InlineData("MeleeBowPlayer", 1)]
    [InlineData("SpiralVolleyPlayer", 20)]
    [InlineData("EssenceDrainPlayer", 1)]
    [InlineData("EssenceDrainPlayer", 20)]
    [Trait("Confirms", Growth)]
    public void A_projectile_ends_at_a_pustule_and_poisons_it(string skill, int level)
    {
        if (!Ready) return;
        (bool Beyond, double Stored) Shoot(bool pustule, bool pierces)
        {
            var s = Alone(skill, level, true, (265, 200));
            if (!pustule) ((System.Collections.IList)Field(s, "_pustules")!).Clear();
            if (pierces) s.BonusPlayerStats["base_chance_to_pierce_%"] = 100;
            double most = 0;
            var lost = Use(s, 3.5, 5, x: 80, skill: Second, monsters: 1, each: _ => most = Math.Max(most, s.Pustules.Select(p => p.Stored).DefaultIfEmpty().Max()));
            return (lost.Count > 0, most);
        }
        Assert.Equal((true, 0), Shoot(false, false));
        var ended = Shoot(true, false);
        Assert.False(ended.Beyond);
        Assert.True(ended.Stored > 0);
        var through = Shoot(true, true);
        Assert.True(through.Beyond);
        Assert.True(through.Stored > 0);
    }

    // Poisonbloom.ot: "poisons_on_you_do_not_expire"; the strongest count, as on an enemy.
    [Fact]
    [Trait("Confirms", Growth)]
    public void The_poison_of_a_pustule_does_not_end()
    {
        if (!Ready) return;
        var s = Alone("EssenceDrainPlayer", 1, true);
        Use(s, 3.5, 4.3, x: 30, skill: Second);
        object p = ((System.Collections.IList)Field(s, "_pustules")!)[0]!;
        var poisons = (List<(double PerSecond, double Until, int Limit)>)p.GetType().GetField("Poisons")!.GetValue(p)!;
        Assert.NotEmpty(poisons);
        Assert.All(poisons, x => Assert.Equal(double.PositiveInfinity, x.Until));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_impact_and_the_burst_have_their_levels_share()
    {
        if (!Ready) return;
        DealsItsShare(Growth, 0, (level, k) => Use(Fight(level, k, (230, 200)), 1, 4, x: 30, monsters: 1)[0].Life);
        DealsItsShare(Growth, 1, (level, k) =>
        {
            var s = Fight(level, k, (230, 200));
            Use(s, 1, 4, x: 30);
            OnlyTheFirst(s);
            return Later(s, 4, 4 + Fuse(level))[0].Life;
        });
    }
}
