using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Gas Grenade, Voltaic Grenade, Explosive Shot and Galvanic Rounds at their first and last level, and what Detonator
/// skills set off (InstanceSessionPoe2.GasClouds.cs).</summary>
public class SkillsEastGrenadesPoe2Tests
{
    const string Gas = "ToxicGrenadePlayer", Fire = "ExplosiveGrenadePlayer", Flash = "FlashGrenadePlayer", Voltaic = "ShockGrenadePlayer",
        Shot = "ExplosiveShotAmmoPlayer", ShotBolt = "ExplosiveShotPlayer", Galvanic = "GalvanicRoundsAmmoPlayer", GalvanicBolt = "GalvanicRoundsPlayer";

    static uint Second => InstanceGemsPoe2.GemSkillId(1);

    // The burst of a grenade thrown at 1, 25 cells away: when, and what it takes from the monster there.
    static Loss Burst(InstanceSessionPoe2 s, int monsters = 1) => Use(s, 1, 5, x: 25, monsters: monsters).Where(l => l.Monster == 0).MaxBy(l => l.Life)!;

    static double Cells(string gem, int level) => InstanceSessionPoe2.AreaCells(Data(gem, level, 0, "active_skill_base_area_of_effect_radius"));

    // ---- nodes of the passive tree ----

    // Repeating Explosives, here with certainty: a second burst half a second after the first (0x141d3fb3e).
    [Fact]
    public void A_nodes_chance_sets_a_grenade_off_a_second_time()
    {
        if (!Ready) return;
        List<Loss> Bursts(int chance)
        {
            var s = InFight(Fire, 1, 1, Still(225, 200));
            s.BonusPlayerStats["grenade_skill_%_chance_to_explode_twice"] = chance;
            return Use(s, 1, 6, x: 25, monsters: 1);
        }
        Assert.Single(Bursts(0));
        var twice = Bursts(100);
        Assert.Equal(2, twice.Count);
        Assert.Equal(0.5, twice[1].At - twice[0].At, 0.05);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_node_adds_a_grenade_to_the_throw(int more)
    {
        if (!Ready) return;
        int Clouds(int value)
        {
            var s = InFight(Gas, 1, 1, Still(225, 200));
            s.BonusPlayerStats["grenade_skill_number_of_additional_projectiles"] = value;
            int most = 0;
            Use(s, 1, 6, x: 25, each: t => most = Math.Max(most, s.GasClouds(t).Count));
            return most;
        }
        Assert.Equal((1, 1 + more), (Clouds(0), Clouds(more)));
    }

    // ---- Gas Grenade ----

    [Fact]
    [Trait("Speed", "Slow")]
    public void Gas_Grenades_burst_and_poison_have_their_levels_shares()
    {
        if (!Ready) return;
        DealsItsShare(Gas, 0, (level, k) => Burst(InFight(Gas, level, k, Still(225, 200))).Life);
        DealsItsShare(Gas, 1, (level, k) => { var s = InFight(Gas, level, k, Still(225, 200)); double at = Burst(s).At; Assert.True(at < 5); return s.MonsterDots(0).Where(d => d.Key.StartsWith(InstanceSessionPoe2.GasPoison)).Sum(d => d.PerSecond); });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_gas_cloud_grows_for_its_duration_and_poisons_once_whatever_the_number_of_clouds(int level)
    {
        if (!Ready) return;
        double radius = Cells(Gas, level), per = Data(Gas, level, 1, "active_skill_ground_effect_radius_+%_final_per_second") / 100.0,
            most = Data(Gas, level, 1, "active_skill_ground_effect_radius_+%_final_per_second_max") / 100.0, seconds = Data(Gas, level, 1, "base_skill_effect_duration") / 1000.0;
        // The second stands where the cloud comes only after two seconds.
        int late = (int)(radius * (1 + 2.5 * per)) + 3;
        var s = InFight(Gas, level, 1, Still(225, 200), Still(225, 200 + late));
        double burst = 0, reached = 0, gone = 0;
        Use(s, 1, 12, x: 25, each: t =>
        {
            var clouds = s.GasClouds(t);
            if (burst == 0 && clouds.Count > 0) burst = t;
            if (burst > 0 && gone == 0 && clouds.Count == 0) gone = t;
            if (reached == 0 && s.BuffsOn(s.MonsterId(1)).Contains(InstanceSessionPoe2.GasPoisonBuff)) reached = t;
            if (burst > 0 && gone == 0) Assert.Equal(radius * (1 + Math.Min(most, per * (t - burst))), clouds[0].Radius, 0.3);
        });
        Assert.InRange(gone - burst, seconds - 0.03, seconds + 0.03);
        Assert.InRange(reached - burst, 1.5, seconds);

        var two = InFight(Gas, level, 1, Still(225, 200));
        Use(two, 1, 2.2, x: 25);
        Use(two, 2.2, 6, x: 25);
        Assert.Equal(2, two.GasClouds(6).Count);
        Assert.Single(two.MonsterDots(0), d => d.Key.StartsWith(InstanceSessionPoe2.GasPoison));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void A_detonator_grenade_explodes_the_cloud_and_another_does_not(int level)
    {
        if (!Ready) return;
        // The second monster stands in the cloud but outside every grenade's own area.
        InstanceSessionPoe2 Fight(string other, int seed) => InFight([Gas, other], level, seed, Still(225, 200), Still(225, 226));
        (double Far, bool Left) Then(string other, int seed)
        {
            var s = Fight(other, seed);
            Use(s, 1, 3.5, x: 25);
            Assert.Single(s.GasClouds(3.5));
            var lost = Use(s, 3.5, 8.5, x: 25, monsters: 2, skill: Second);
            return (lost.Where(l => l.Monster == 1).Select(l => (double)l.Life).DefaultIfEmpty(0).Max(), s.GasClouds(8.5).Count > 0);
        }
        Assert.False(Then(Fire, 1).Left);
        Assert.True(Then(Flash, 1).Left);
        double own = Mean(k => Burst(Fight(Fire, k)).Life), blast = Mean(k => Then(Fire, k).Far);
        double ratio = Share(Gas, level, 2) / Share(Gas, level, 0);
        Assert.InRange(blast / own, ratio * 0.92, ratio * 1.08);
    }

    // ---- Gas Arrow ----

    const string GasBow = "GasArrowPlayer";

    [Fact]
    [Trait("Speed", "Slow")]
    public void Gas_Arrows_impact_and_poison_have_their_levels_shares()
    {
        if (!Ready) return;
        DealsItsShare(GasBow, 0, (level, k) => Use(InFight(GasBow, level, k, Still(215, 200)), 1, 2.5, x: 15, monsters: 1)[0].Life);
        DealsItsShare(GasBow, 1, (level, k) => { var s = InFight(GasBow, level, k, Still(215, 200)); Use(s, 1, 2.5, x: 15); return s.MonsterDots(0).Where(d => d.Key.StartsWith(InstanceSessionPoe2.GasPoison)).Sum(d => (double)d.PerSecond); });
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void Gas_Arrows_cloud_lasts_its_time_and_a_detonator_alone_explodes_it(int level)
    {
        if (!Ready) return;
        double seconds = Data(GasBow, level, 1, "base_skill_effect_duration") / 1000.0, came = 0, gone = 0;
        var alone = InFight(GasBow, level, 1, Still(215, 200));
        Use(alone, 1, 8, x: 15, each: t => { if (alone.GasClouds(t).Count > 0) came = came == 0 ? t : came; else if (came > 0 && gone == 0) gone = t; });
        Assert.InRange(gone - came, seconds - 0.03, seconds + 0.03);

        double Beside(int seed)
        {
            var s = InFight([GasBow, "DetonatingArrowPlayer"], level, seed, Still(215, 200), Still(215, 200 + (int)Cells(GasBow, level) + 1));
            Use(s, 1, 2.2, x: 15);
            Assert.Single(s.GasClouds(2.2));
            var lost = Use(s, 2.2, 4.8, target: 0, monsters: 2, skill: Second);
            Assert.Empty(s.GasClouds(4.8));
            return lost.Where(l => l.Monster == 1).Select(l => (double)l.Life).DefaultIfEmpty(0).Max();
        }
        double impact = Mean(k => Use(InFight(GasBow, level, k, Still(215, 200)), 1, 2.5, x: 15, monsters: 1)[0].Life);
        double ratio = Share(GasBow, level, 2) / Share(GasBow, level, 0);
        Assert.InRange(Mean(Beside) / impact, ratio * 0.92, ratio * 1.08);

        var plain = InFight([GasBow, "ElectrocutingArrowPlayer"], level, 1, Still(215, 200));
        Use(plain, 1, 2.2, x: 15);
        Use(plain, 2.2, 3.4, x: 15, skill: Second);
        Assert.Single(plain.GasClouds(3.4));
    }

    // ---- Voltaic Grenade ----

    static double Bar(InstanceSessionPoe2 s) => ((Dictionary<int, InstanceSessionPoe2.Bar>)Field(s, "_electrocuteBars")!).TryGetValue(0, out var b) ? b.Value : 0;

    [Fact]
    [Trait("Speed", "Slow")]
    public void Voltaic_Grenade_deals_its_share_and_builds_up_more_electrocution_at_its_last_level()
    {
        if (!Ready) return;
        DealsItsShare(Voltaic, 0, (level, k) => Burst(InFight(Voltaic, level, k, Still(225, 200))).Life);
        double PerDamage(int level) => Mean(k =>
        {
            var s = InFight(Voltaic, level, k, Still(225, 200));
            s.StunBar = true;
            double bar = 0;
            Use(s, 1, 5, x: 25, each: _ => { if (bar == 0) bar = Bar(s); });
            return bar / Burst(InFight(Voltaic, level, k, Still(225, 200))).Life;
        });
        double More(int level) => 1 + Data(Voltaic, level, 0, "active_skill_electrocutes_as_though_dealt_damage_+%_final") / 100.0;
        Assert.InRange(PerDamage(20) / PerDamage(1), More(20) / More(1) * 0.95, More(20) / More(1) * 1.05);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void For_six_seconds_every_lightning_hit_electrocutes_what_the_voltaic_grenade_hit(int level)
    {
        if (!Ready || !HasBolts) return;
        Assert.Equal(6000, Data(Voltaic, level, 0, "base_secondary_skill_effect_duration"));
        // What a bolt of Galvanic Rounds adds to the bar, `after` seconds after the grenade's burst (null: without the grenade).
        double Adds(double? after)
        {
            var s = InFight([Voltaic, Galvanic], level, 1, Still(225, 200));
            s.StunBar = true;
            Use(s, 0.1, 4, skill: Second);
            double burst = 4;
            if (after is not null) { var lost = Use(s, 4, 7.5, x: 25, monsters: 1); burst = lost[0].At; }
            double at = burst + (after ?? 0), before = 0, added = 0;
            for (double t = 7.5; t < at; t += 0.01) s.Tick(t);
            int life = (int)s.MonsterLife(0);
            Use(s, at, at + 0.6, target: 0, skill: Second, each: _ =>
            {
                if ((int)s.MonsterLife(0) == life) before = Bar(s);
                else if (added == 0) added = Bar(s) - before;
            });
            Assert.NotEqual(life, (int)s.MonsterLife(0));
            return added;
        }
        Assert.Equal(0, Adds(null));
        Assert.True(Adds(4) > 0);
        Assert.True(Adds(6.5) <= 0);
    }

    // ---- Explosive Shot ----

    [Fact]
    public void Explosive_Shots_explosion_deals_its_levels_share_beside_the_target()
    {
        if (!Ready || !HasBolts) return;
        double Beside(int level) => Mean(k =>
        {
            int radius = (int)InstanceSessionPoe2.AreaCells(BoltData(ShotBolt, level, 1, "active_skill_base_area_of_effect_radius"));
            var s = InFight(Shot, level, k, Still(225, 200), Still(225, 200 + radius - 1), Still(225, 200 + radius + 7));
            Use(s, 0.1, 4);
            var lost = Use(s, 4, 4.9, target: 0, monsters: 3);
            Assert.Contains(lost, l => l.Monster == 0);
            Assert.DoesNotContain(lost, l => l.Monster == 2);
            return lost.Where(l => l.Monster == 1).Sum(l => (double)l.Life);
        });
        double ratio = BoltShare(ShotBolt, 20, 0) / BoltShare(ShotBolt, 1, 0);
        Assert.InRange(Beside(20) / Beside(1), ratio * 0.92, ratio * 1.08);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_explosion_sets_off_grenades_in_its_area_alone(int level)
    {
        if (!Ready || !HasBolts) return;
        // When the grenade bursts, thrown at 4 at the cell, with the shot at 5 on the monster 25 cells away.
        double Bursts(int x, int y)
        {
            var s = InFight([Shot, Fire], level, 1, Still(225, 200), Still(200 + x, 200 + y));
            Use(s, 0.1, 4);
            Use(s, 4, 5, x: x, y: y, skill: Second);
            var lost = Use(s, 5, 9, target: 0, monsters: 2);
            return lost.Where(l => l.Monster == 1).MaxBy(l => l.Life)!.At;
        }
        Assert.InRange(Bursts(25, 10), 5, 6);
        Assert.InRange(Bursts(25, 60), 7, 8.5);
    }

    // ---- Galvanic Rounds ----

    [Theory]
    [InlineData(1, 10)]
    [InlineData(20, 19)]
    public void Galvanic_Rounds_loads_its_bolts_and_each_hits_beam_chains_twice(int level, int bolts)
    {
        if (!Ready || !HasBolts) return;
        var s = InFight(Galvanic, level, 1, [.. Enumerable.Range(0, 7).Select(k => Still(225, 200 + 8 * k))]);
        Use(s, 0.1, 4);
        Assert.Equal(bolts, s.LoadedBolts(Skill));
        var lost = Use(s, 4, 4.4, target: 0, monsters: 7);
        Assert.Equal(bolts - 1, s.LoadedBolts(Skill));
        // The monster struck, the beam's first and two more by its chains.
        Assert.Equal([0, 1, 2, 3], lost.Select(l => l.Monster).Distinct().Order());
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Galvanic_Rounds_bolt_and_beam_deal_their_levels_share()
    {
        if (!Ready || !HasBolts) return;
        (double Bolt, double Beam) Fight(int level)
        {
            var fights = Enumerable.Range(1, 40).Select(k =>
            {
                var s = InFight(Galvanic, level, k, Still(225, 200), Still(225, 210));
                Use(s, 0.1, 4);
                var lost = Use(s, 4, 4.4, target: 0, monsters: 2);
                return (Bolt: (double)lost.First(l => l.Monster == 0).Life, Beam: (double)lost.First(l => l.Monster == 1).Life);
            }).ToList();
            return (fights.Average(f => f.Bolt), fights.Average(f => f.Beam));
        }
        var (first, last) = (Fight(1), Fight(20));
        double ratio = BoltShare(GalvanicBolt, 20, 0) / BoltShare(GalvanicBolt, 1, 0);
        Assert.InRange(last.Bolt / first.Bolt, ratio * 0.92, ratio * 1.08);
        Assert.InRange(last.Beam / first.Beam, ratio * 0.92, ratio * 1.08);
    }
}
