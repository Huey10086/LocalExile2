using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Several bolts of one shot leave a crossbow one after another and cost one loaded bolt (InstanceSessionPoe2.GrenadeSeries.cs).</summary>
[Collection(SharedState.Name)]
public sealed class BoltSeriesPoe2Tests : IDisposable
{
    // Its shots leave and land at their own times here, not at the beats after them (ArrowArrivalPoe2Tests).
    readonly bool _onBeats = InstanceSessionPoe2.ArrowsOnBeats;
    public BoltSeriesPoe2Tests() => InstanceSessionPoe2.ArrowsOnBeats = false;
    public void Dispose() => InstanceSessionPoe2.ArrowsOnBeats = _onBeats;

    const string Support = "SupportMultishotPlayer";   // two more projectiles

    static T With<T>(bool series, Func<T> run)
    {
        bool before = InstanceSessionPoe2.BoltSeries;
        InstanceSessionPoe2.BoltSeries = series;
        try { return run(); }
        finally { InstanceSessionPoe2.BoltSeries = before; }
    }

    sealed record Shot(List<double> Leaves, List<(double X, double Y)> Ways, List<Loss> Hits, int Spent, double Seconds, double Reload, List<(double X, double Y)> Flying);

    static Shot Fire(string ammo, int level, bool series, string? support = Support) => With(series, () =>
    {
        var s = Supported([ammo], support, level, 1, Still(230, 200));
        Use(s, 1, 2);
        int full = s.LoadedBolts(Skill);
        List<double> leaves = [];
        List<(double, double)> ways = [], flying = [];
        List<object> bolts = [];
        double seconds = 0;
        var hits = Use(s, 2, 2.03, x: 30, monsters: 1, each: _ =>
        {
            if (leaves.Count > 0) return;
            foreach (object p in (System.Collections.IEnumerable)Field(s, "_skillProjectiles")!)
            {
                bolts.Add(p);
                leaves.Add((double)Of(p, "Release"));
                ways.Add(((double)Of(p, "Ux"), (double)Of(p, "Uy")));
            }
            seconds = s.LastPlayerAction!.Value.Seconds;
        });
        int life = (int)s.MonsterLife(0);
        for (double t = 2.03; t < 7; t += 0.01)
        {
            s.Tick(t);
            if (flying.Count == 0 && bolts.Count > 0 && !(bool)Of(bolts[0], "FromPlayer")) flying = [.. bolts.Select(p => ((double)Of(p, "Ux"), (double)Of(p, "Uy")))];
            if ((int)s.MonsterLife(0) is var left && left != life) { hits.Add(new(t, 0, life - left)); life = left; }
        }
        int spent = full - s.LoadedBolts(Skill);
        s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 7);
        return new Shot(leaves, ways, hits, spent, seconds, s.LastPlayerAction!.Value.Seconds, flying);
    });

    static object Of(object p, string name) => p.GetType().GetProperty(name)?.GetValue(p) ?? p.GetType().GetField(name)!.GetValue(p)!;

    // Three bolts: the first two take `share` of the attack's time each, the last one all of it.
    [Theory]
    [InlineData("ArmourPiercingBoltsAmmoPlayer", 0.5)]
    [InlineData("RapidShotAmmoPlayer", 0.5)]
    [InlineData("GalvanicRoundsAmmoPlayer", 0.5)]
    [InlineData("IceShardsAmmoPlayer", 0.5)]
    [InlineData("HighVelocityRoundsAmmoPlayer", 0.1)]
    [InlineData("ExplosiveShotAmmoPlayer", 0.1)]
    [InlineData("GlacialBoltAmmoPlayer", 0.1)]
    public void Three_bolts_leave_one_after_another_for_one_loaded_bolt(string ammo, double share)
    {
        if (!Ready || !HasBolts) return;
        foreach (int level in new[] { 1, 20 })
        {
            var together = Fire(ammo, level, false);
            var series = Fire(ammo, level, true);
            Assert.Equal((3, 3), (together.Leaves.Count, series.Leaves.Count));
            Assert.Single(together.Leaves.Distinct());
            Assert.Equal(3, together.Ways.Distinct().Count());
            Assert.Single(series.Ways.Distinct());                           // no fan: all to the aim
            double all = together.Seconds, at = together.Leaves[0] - 2;
            Assert.Equal((2 * share + 1) * all, series.Seconds, 6);
            Assert.Equal(2 + share * at, series.Leaves[0], 6);
            Assert.Equal(2 + share * all + share * at, series.Leaves[1], 6);
            Assert.Equal(2 + 2 * share * all + at, series.Leaves[2], 6);
            // One loaded bolt, and the reload as before.
            Assert.Equal((1, 1), (together.Spent, series.Spent));
            Assert.Equal(together.Reload, series.Reload, 6);
        }
    }

    // Without a fan all three bolts strike the one enemy ahead, each at its own time and for a bolt's damage.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_bolt_of_a_series_strikes_the_enemy_ahead(int level)
    {
        if (!Ready || !HasBolts) return;
        var one = Fire("ArmourPiercingBoltsAmmoPlayer", level, true, support: null).Hits;
        var three = Fire("ArmourPiercingBoltsAmmoPlayer", level, true);
        Assert.Single(one);
        Assert.Equal(3, three.Hits.Count);
        for (int k = 1; k < 3; k++)
            Assert.InRange(three.Hits[k].At - three.Hits[k - 1].At, three.Leaves[k] - three.Leaves[k - 1] - 0.021, three.Leaves[k] - three.Leaves[k - 1] + 0.021);
        // The weapon's own range is 1 to 3 at the widest; the exact share: A_supports_damage_counts_once_for_each_bolt.
        Assert.All(three.Hits, h => Assert.InRange(h.Life / (double)one[0].Life, 0.65 / 3, 0.65 * 3));
    }

    // Ammunition that fires all its bolts at once goes on doing so, with a support's bolts among them.
    [Theory]
    [InlineData("FragmentationRoundsAmmoPlayer")]
    [InlineData("IncendiaryShotAmmoPlayer")]
    [InlineData("PermafrostBoltsAmmoPlayer")]
    [InlineData("ShockburstShardsAmmoPlayer")]
    public void A_burst_stays_a_burst(string ammo)
    {
        if (!Ready || !HasBolts) return;
        foreach (int level in new[] { 1, 20 })
        {
            var (off, on) = (Fire(ammo, level, false), Fire(ammo, level, true));
            int own = Fire(ammo, level, true, null).Leaves.Count;
            Assert.True(own > 1, $"{own}");
            Assert.Equal(own + 2, on.Leaves.Count);
            Assert.Single(on.Leaves.Distinct());
            Assert.Equal(off.Leaves, on.Leaves);
            Assert.Equal(off.Ways, on.Ways);
            Assert.Equal(on.Ways, on.Flying);                                // scattered as the client's burst, no even fan
            Assert.Equal(off.Hits, on.Hits);
            Assert.Equal((off.Spent, off.Seconds, off.Reload), (on.Spent, on.Seconds, on.Reload));
        }
    }

    // Supports for projectiles, areas and durations fit the shot and not the ammunition skill: they work on the shot, and loading
    // stays as fast as without them.
    [Theory]
    [InlineData("SupportPiercePlayer", "ArmourPiercingBoltsAmmoPlayer")]
    [InlineData("SupportMultishotPlayer", "ArmourPiercingBoltsAmmoPlayer")]
    [InlineData("SupportConcentratedAreaPlayer", "GlacialBoltAmmoPlayer")]
    [InlineData("ProlongedDurationSupportPlayer", "GlacialBoltAmmoPlayer")]
    public void A_support_that_fits_the_shot_works_on_it(string support, string ammo)
    {
        if (!Ready || !HasBolts) return;
        var gem = PresetWorldPoe2.Gems.Gems.FirstOrDefault(g => g.Effect.Id == support);
        Assert.True(gem is not null, support + " is no support's id");
        InstanceSessionPoe2 With(string? socketed) => Supported([ammo], socketed, 20, 1, Still(230, 200));
        var (without, with) = (With(null), With(support));
        Assert.Empty(SupportsPoe2.Compatible(Gem(ammo), [(gem!, 1)]));
        foreach (var (stat, value) in gem!.SupportData!.At(1)!.Stats) Assert.Equal(value, with.GemModifiers(Skill).Stat(stat) - without.GemModifiers(Skill).Stat(stat));
        double Reload(InstanceSessionPoe2 s)
        {
            Use(s, 1, 2);
            Use(s, 2, 2.6);
            s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), 7);
            return s.LastPlayerAction!.Value.Seconds;
        }
        Assert.Equal(Reload(without), Reload(with), 6);
    }

    // What a shot costs an enemy ten cells ahead that all its bolts strike, and how many there are; no critical hits.
    static (double Life, int Bolts) Dealt(string ammo, string? support, int level, int seed)
    {
        var s = Supported([ammo], support, level, seed, Still(210, 200));
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        Use(s, 1, 2);
        int before = (int)s.MonsterLife(0), bolts = 0;
        Use(s, 2, 4, x: 10, each: _ =>
        {
            int count = 0;
            foreach (object p in (System.Collections.IEnumerable)Field(s, "_skillProjectiles")!) count++;
            bolts = Math.Max(bolts, count);
        });
        return (before - (int)s.MonsterLife(0), bolts);
    }

    // The damage of supports for the shot alone reaches its bolts, that of supports which fit the ammunition too counts once.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("ArmourPiercingBoltsAmmoPlayer")]
    [InlineData("FragmentationRoundsAmmoPlayer")]
    public void A_supports_damage_counts_once_for_each_bolt(string ammo)
    {
        if (!Ready || !HasBolts) return;
        const string less = "SupportMultishotPlayer", more = "SupportProjectileDecelerationPlayerTwo",
            both = "SupportDeadlyIgnitesPlayerThree", bothMore = "SupportDeliberationPlayer";
        var shotOnly = new[] { less, more };
        foreach (string id in new[] { less, more, both, bothMore })
            Assert.Equal(shotOnly.Contains(id) ? 0 : 1, SupportsPoe2.Compatible(Gem(ammo), [(PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == id), 1)]).Count());
        foreach (int level in new[] { 1, 20 })
        {
            double Each(string? support) => Enumerable.Range(1, 24).Select(k => Dealt(ammo, support, level, k)).Average(d => d.Life / d.Bolts);
            double plain = Each(null);
            foreach (var (support, factor) in new[]
                { (less, 0.65), (more, 1.15), (both, 0.6), (bothMore, 1.2), (less + "+" + both, 0.65 * 0.6), (more + "+" + bothMore, 1.15 * 1.2) })
            {
                double ratio = Each(support) / plain;
                Assert.True(Math.Abs(ratio / factor - 1) < 0.06, $"{ammo} level {level} {support}: x{ratio:F3}, has to be x{factor:F3}");
            }
        }
    }

    // An Ice Crystal's burst is an area, the bolt that raises it is not.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Concentrated_Area_strengthens_the_crystals_burst_and_not_the_bolt(int level)
    {
        if (!Ready || !HasBolts) return;
        const string ammo = "GlacialBoltAmmoPlayer", support = "SupportConcentratedAreaPlayer";
        double Burst(string? with) => Enumerable.Range(1, 12).Average(seed =>
        {
            var s = Supported([ammo], with, level, seed, Still(300, 300));
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            Use(s, 1, 2);
            Use(s, 2, 2.8, x: 30);
            var crystal = ((System.Collections.IList)Field(s, "_standing")!)[0];
            s.PlaceMonster(0, s.StandingObjects[0].Cell, 2.8);
            int life = (int)s.MonsterLife(0);
            Call(s, "BreakCrystal", crystal, false, 2.8);
            return (double)(life - (int)s.MonsterLife(0));
        });
        double Bolt(string? with) => Enumerable.Range(1, 12).Average(seed =>
        {
            var s = Supported([ammo], with, level, seed, Still(215, 200));
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            Use(s, 1, 2);
            return (double)Use(s, 2, 2.8, x: 60, monsters: 1)[0].Life;   // the first loss: the bolt; crystals may burst later
        });
        Assert.InRange(Burst(support) / Burst(null), 1.3 * 0.94, 1.3 * 1.06);
        Assert.InRange(Bolt(support) / Bolt(null), 0.94, 1.06);
    }

    [Theory]
    [InlineData("RapidShotAmmoPlayer")]
    [InlineData("HighVelocityRoundsAmmoPlayer")]
    [InlineData("GlacialBoltAmmoPlayer")]
    public void One_bolt_is_shot_as_before(string ammo)
    {
        if (!Ready || !HasBolts) return;
        var (off, on) = (Fire(ammo, 20, false, null), Fire(ammo, 20, true, null));
        Assert.Single(on.Leaves);
        Assert.Equal(off.Leaves, on.Leaves);
        Assert.Equal(off.Hits, on.Hits);
        Assert.Equal((off.Spent, off.Seconds), (on.Spent, on.Seconds));
    }

    [Theory]
    [InlineData("ArmourPiercingBoltsPlayer", 0)]
    [InlineData("RapidShotPlayer", 0)]
    [InlineData("GalvanicRoundsPlayer", 0)]
    [InlineData("IceShardsPlayer", 0)]
    [InlineData("HighVelocityRoundsPlayer", 10)]
    [InlineData("ExplosiveShotPlayer", 10)]
    [InlineData("GlacialBoltPlayer", 10)]
    [InlineData("FragmentationRoundsPlayer", null)]
    [InlineData("HailstormRoundsPlayer", null)]
    [InlineData("SiegeCascadePlayer", null)]
    [InlineData("StormblastBoltsPlayer", null)]
    public void The_shots_record_says_what_the_server_does(string bolt, int? share)
    {
        if (!Ready || !HasBolts) return;
        uint[] keys = [InstanceSessionPoe2.SeriesFlagKey, InstanceSessionPoe2.SeriesShareKey, InstanceSessionPoe2.SeriesCooldownKey, InstanceSessionPoe2.SeriesMostKey, InstanceSessionPoe2.SeriesAngleKey];
        List<(uint, int)> says = share is null ? [] : [(InstanceSessionPoe2.SeriesFlagKey, 1)];
        if (share is > 0 and int part) says.Add((InstanceSessionPoe2.SeriesShareKey, part));
        (uint, int)[] Sent(bool on) => With(on, () => (InstanceGemsPoe2.Skill(PresetWorldPoe2.Gems.Triggered(bolt)!, 20, 0)!.SkillStats ?? [])
            .Where(s => keys.Contains(s.Key)).Select(s => (s.Key, s.Value)).ToArray());
        Assert.Equal(says, Sent(true));
        Assert.Empty(Sent(false));
    }

    // The mirage shoots as the player does, and its record has what the client draws a crossbow's bolt with.
    [Fact]
    public void The_mirage_shoots_its_bolts_one_after_another()
    {
        if (!Ready || !HasBolts) return;
        (List<double> Leaves, double Next, bool Crossbow) Mirage(bool series) => With(series, () =>
        {
            var gems = PresetWorldPoe2.Gems;
            uint Hash(string id) => gems.Gems.First(g => g.Effect.Id == id).Hash;
            var s = PresetWorldPoe2.Bare(gems, CharacterClass.Mercenary, [new(Gem("ArmourPiercingBoltsAmmoPlayer").Hash, 1, 0), new(Hash("MetaMirageDeadeyePlayer"), 20, 1),
                new(Gem("RapidShotAmmoPlayer").Hash, 1, 1, 0), new(Hash(Support), 1, 1, 1)], [Still(225, 200)], new Random(1));
            s.PlayerClips = PresetWorldPoe2.Clips;
            s.Arrange("wear", 0.01, Best(18));
            s.Arrange("mana", 0.01, "on");
            Use(s, 0.5, 1.5, x: 10);
            Use(s, 1.5, 1.6, x: 10, y: 60);
            s.Handle(Convert.FromHexString("01AC00"), 1.6);
            for (double t = 1.6; t < 6; t += 0.01)
            {
                s.Tick(t);
                List<double> leaves = [.. ((System.Collections.IEnumerable)Field(s, "_skillProjectiles")!).Cast<object>().Where(p => Of(p, "Use") is { } use && use.GetType().GetProperty("Actor")!.GetValue(use) is uint).Select(p => (double)Of(p, "Release") - t)];
                if (leaves.Count > 0 && Field(s, "_mirage") is { } mirage)
                    return (leaves, (double)Of(mirage, "Next") - t, ((GrantedSkillPoe2)Of(mirage, "Skill")).SkillStats!.Any(x => x == (0x4522u, 1)));
            }
            return ([], 0, false);
        });
        var (off, on) = (Mirage(false), Mirage(true));
        Assert.Equal((3, 3), (off.Leaves.Count, on.Leaves.Count));
        Assert.Single(off.Leaves.Distinct());
        Assert.Equal(0.5 * off.Next, on.Leaves[1] - on.Leaves[0], 6);
        Assert.Equal(2 * off.Next, on.Next, 6);
        Assert.True(on.Crossbow);
    }
}
