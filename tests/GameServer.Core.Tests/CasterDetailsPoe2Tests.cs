using System.Reflection;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Single values of the Sorceress' gems that no other test notices: each test fails when the value is taken away or half as
/// large again (some of them switch the ground effects on for the whole process).</summary>
[Collection(SharedState.Name)]
public class CasterDetailsPoe2Tests
{
    const double Cells = InstanceSessionPoe2.CellsPerRadiusUnit;

    static readonly Lazy<Poe2HitTypes> HitTypes = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));

    static InstanceSessionPoe2 Cast(string effect, int level, double roll, params Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Sorceress, []);
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);   // no critical hits
        (s.CombatRules, s.StunBar, s.HitTypes) = (true, true, HitTypes.Value);
        return s;
    }

    static void Quality(InstanceSessionPoe2 s, int percent)
    {
        var gems = (SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)typeof(InstanceSessionPoe2)
            .GetField("_gems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s)!;
        gems[0] = (gems[0].Gem.WithQuality(percent), gems[0].Level);
    }

    // "{0}% more Projectile Damage after Piercing an Enemy" (its quality, 1 % each): the first enemy takes the plain hit, the second the harder.
    [Fact]
    public void Frostbolts_quality_hits_harder_after_a_pierce()
    {
        if (!Ready) return;
        double[] Two(int quality)
        {
            var s = Cast("FrostboltPlayer", 20, 0.9999, Still(215, 200, level: 1), Still(235, 200, level: 1));
            if (quality > 0) Quality(s, quality);
            Use(s, 1, 6, 30);
            return [Lost(s, 0), Lost(s, 1)];
        }
        double[] plain = Two(0), with = Two(20);
        Assert.True(plain[0] > 0);
        Assert.Equal(plain[0], plain[1]);
        Assert.Equal(plain[0], with[0]);
        Assert.Equal(Math.Round(plain[1] * 1.2), with[1]);
    }

    // "{0}% chance to Echo" (its quality, half a percent each): 10 of 100 casts fall a second time half a second later, and the record
    // tells the client the chance, which rolls the same.
    [Fact]
    public void Comets_quality_echoes_one_cast_in_ten()
    {
        if (!Ready) return;
        Assert.InRange(Enumerable.Range(1, 20_000).Count(n => InstanceSessionPoe2.EchoesByChance((ushort)n, 7, 10)) / 20_000.0, 0.09, 0.11);
        int Twice(int quality)
        {
            var s = Cast("CometPlayer", 20, 0.5, Still(240, 200, level: 1));   // from 30 cells on the caster does not jump back
            if (quality > 0) Quality(s, quality);
            Assert.Equal(quality / 2, InstanceGemsPoe2.Skill(Gem("CometPlayer").WithQuality(quality), 20, 0)!.RecordStats?.FirstOrDefault(x => x.Key == Protocol.Poe2Build.Stat(0x4bb3)).Value ?? 0);
            int twice = 0;
            for (int k = 0; k < 80; k++)
            {
                var at = new List<double>();
                double had = Lost(s, 0), from = 1 + 4 * k;
                Use(s, from, from + 0.1, 40);
                for (double t = from + 0.1; t < from + 4; t += 1 / 60.0)
                {
                    Run(s, t, t + 0.001);
                    if (Lost(s, 0) is var now && now != had) { at.Add(t); had = now; }
                }
                Assert.InRange(at.Count, 1, 2);
                if (at.Count == 2) { twice++; Assert.InRange(at[1] - at[0], 0.46, 0.54); }
            }
            return twice;
        }
        Assert.Equal(0, Twice(0));
        Assert.InRange(Twice(20), 2, 18);
    }

    // "Deals {0}% more Damage against Chilled Enemies" (its quality, 1 % each): the first nova finds nothing chilled, the second does.
    [Fact]
    public void Ice_novas_quality_hits_the_chilled_harder()
    {
        if (!Ready) return;
        double[] Two(int quality)
        {
            var s = Cast("IceNovaPlayer", 20, 0.9999, Still(210, 200, level: 1));
            if (quality > 0) Quality(s, quality);
            Use(s, 1, 2.5, 30);
            double first = Lost(s, 0);
            Assert.True(s.MonsterChillSlow(0, 2.5) > 0);
            Use(s, 2.5, 4, 30);
            return [first, Lost(s, 0) - first];
        }
        int most = Gem("IceNovaPlayer").At(20)!.Combat!.Sets![0].Damage["cold"].Max;
        Assert.Equal([most, most], Two(0));
        Assert.Equal([most, Math.Round(most * 1.2)], Two(20));
        Assert.Equal([most, Math.Round(most * 1.1)], Two(10));
    }

    // "{0}% more Freeze Buildup": 100 % at level 1, 157 % at level 20, for the same damage.
    [Fact]
    public void Ice_nova_freezes_more()
    {
        if (!Ready) return;
        double PerDamage(int level)
        {
            var s = Cast("IceNovaPlayer", level, 0.9999, Still(210, 200, level: 60));
            Use(s, 1, 2, 30);
            Assert.True(s.MonsterBars(0).Freeze > 0);
            return s.MonsterBars(0).Freeze / Lost(s, 0);
        }
        int More(int level) => Gem("IceNovaPlayer").At(level)!.Combat!.Sets![0].Stats["active_skill_hit_damage_freeze_multiplier_+%_final"];
        Assert.Equal((100, 157), (More(1), More(20)));
        Assert.Equal((100.0 + 157) / (100 + 100), PerDamage(20) / PerDamage(1), 1e-6);
    }

    // "Consumes a Cold Infusion": the nova reaches 1.6 metres farther and leaves Chilled Ground for 8 seconds.
    [Fact]
    public void Ice_novas_infusion_widens_it_and_chills_the_ground()
    {
        if (!Ready) return;
        bool on = InstanceSessionPoe2.GroundEffectsOn;
        InstanceSessionPoe2.GroundEffectsOn = true;
        try
        {
            int edge = (int)((32 + 16) * Cells);
            var s = Cast("IceNovaPlayer", 1, 0.5, Still(200 + edge, 200), Still(200 + edge + 7, 200));
            _ = s.GainInfusion(InfusionPoe2.Cold, 1, 0.9).Count();
            Use(s, 1, 3, 30);
            Assert.True(Lost(s, 0) > 0);
            Assert.Equal(0, Lost(s, 1));
            var ground = Assert.Single(s.GroundEffectsNow);
            Assert.Equal("ChilledGround", ground.Type);
            double cast = Gem("IceNovaPlayer").Effect.CastMs / 1000.0;
            Assert.InRange(ground.Ends, 1 + 8, 1 + cast + 8 + 0.05);
        }
        finally { InstanceSessionPoe2.GroundEffectsOn = on; }
    }

    // The infused circle has a damage and a critical chance of its own, both of them other than the plain cast's.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Sparks_infused_circle_deals_its_own_damage_at_its_own_chance(int level)
    {
        if (!Ready) return;
        var set = Gem("SparkPlayer").At(level)!.Combat!.Sets!.First(x => x.Set == 1);
        double Hit(double roll, double critical)
        {
            // Ready for the circle: a monster each way, near enough that a spark meets it at once.
            var s = Cast("SparkPlayer", level, roll, [.. Enumerable.Range(0, 12).Select(k => k * Math.PI / 6).Select(a => Still(200 + (int)Math.Round(9 * Math.Cos(a)), 200 + (int)Math.Round(9 * Math.Sin(a))))]);
            s.CombatRandom = new ItemWorldPoe2.Always(critical);
            _ = s.GainInfusion(InfusionPoe2.Cold, 1, 0.9).Count();
            Use(s, 1, 1.5, 12);                                  // the first strikes, before the second is over
            var lost = Enumerable.Range(0, 12).Select(i => Lost(s, i)).Where(x => x > 0).ToList();
            Assert.NotEmpty(lost);
            return lost.Min();
        }
        double chance = (Gem("SparkPlayer").At(level)!.Combat!.Sets![0].SpellCritical + set.SpellCritical) / 10000.0;
        int least = set.Damage.Values.Sum(d => d.Min), most = set.Damage.Values.Sum(d => d.Max);
        Assert.Equal(least, Hit(0.0001, 0.9999));
        Assert.Equal(most, Hit(0.9999, 0.9999));
        Assert.Equal(2 * most, Hit(0.9999, chance - 0.0001));
        Assert.Equal(most, Hit(0.9999, chance + 0.0001));
    }
}
