using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;
using West = GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What makes plants Overgrown (InstanceSessionPoe2.Thunderstorm.cs) and what each has from it, on Navira's Oasis ("Plants in the area
/// become Overgrown") against chilled ground, which does nothing to them. With the node that makes the Oasis: DjinnPoe2Tests; Thorny Ground:
/// BriarpatchPoe2Tests; the rain and the flask: ThrashingVinesPoe2Tests, EntanglePoe2Tests.</summary>
public class OvergrownPlantsPoe2Tests
{
    const string Oasis = "Oasis", Chilled = "ChilledGround", Vine = "VineArrowPlayer", Growth = "ToxicGrowthPlayer";

    static void Lay(InstanceSessionPoe2 s, string type, int x, double now, double radius = 60, double seconds = 60)
    {
        s.GroundEffectsEnabled = true;
        s.LayGround(new(type, 0, (x, 200), radius, seconds, Hostile: false, Dot: [], Key: "test"), now);
        Assert.Contains(s.GroundEffectsNow, g => g.Type == type);
    }

    [Fact]
    public void Thrashing_Vines_deal_half_as_much_again()
    {
        if (!West.Ready) return;
        double Worst(string ground)
        {
            double worst = 0;
            for (West.Seed = 1; West.Seed <= 12; West.Seed++)
            {
                var s = West.Fight("ThrashingVinesPlayer", 20, [West.Still(220, 200, 1_000_000_000)], CharacterClass.Druid, []);
                s.BonusPlayerStats["damage_+%"] = 99_900;
                s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
                Lay(s, ground, 220, 0.9);
                West.Use(s, 1, 1.1, 20);
                for (double t = 1.1, life = s.MonsterLife(0); t < 8; t += 1 / 30.0)
                {
                    _ = s.Tick(t).Count();
                    worst = Math.Max(worst, life - s.MonsterLife(0));
                    life = s.MonsterLife(0);
                }
            }
            West.Seed = 0;
            return worst;
        }
        Assert.InRange(Worst(Oasis) / Worst(Chilled), 1.3, 1.7);
    }

    // The pieces on the ground or within 3 cells of it, also when the ground comes after the fissure.
    [Theory]
    [InlineData(Oasis, 0.9)]
    [InlineData(Oasis, 4)]
    [InlineData(Chilled, 0.9)]
    public void Entangles_fissure_is_overgrown_where_the_ground_lies(string ground, double laid)
    {
        if (!West.Ready) return;
        var s = West.Fight("EntanglePlayer", 20, [], CharacterClass.Druid, []);
        if (laid < 1) Lay(s, ground, 200, laid, radius: 10);
        West.Use(s, 1, 4, 20);
        if (laid > 1)
        {
            Assert.DoesNotContain(s.VineFissures[0], p => p.Overgrown);
            Lay(s, ground, 200, laid, radius: 10);
        }
        West.Run(s, 4, 4.5);
        var pieces = s.VineFissures[0];
        Assert.Equal(ground == Oasis, pieces[0].Overgrown);
        Assert.False(pieces[^1].Overgrown);
    }

    // "plant_skill_damage_+%_final_when_wet" 50 and "vine_arrow_area_of_effect_+%_final_when_wet" 50: the damage, and the square root on the reach.
    [Theory]
    [InlineData(1, 0.9)]
    [InlineData(20, 0.9)]
    [InlineData(20, 5)]
    public void Vine_Arrows_plant_deals_half_as_much_again_and_reaches_further(int level, double laid)
    {
        if (!East.Ready) return;
        Assert.Equal((50, 50), (East.Data(Vine, level, 0, "plant_skill_damage_+%_final_when_wet"), East.Data(Vine, level, 0, "vine_arrow_area_of_effect_+%_final_when_wet")));
        double near = InstanceSessionPoe2.AreaCells(East.Data(Vine, level, 1, "active_skill_base_area_of_effect_radius"));
        int further = (int)Math.Round(near * (1 + Math.Sqrt(1.5)) / 2);     // between the two reaches
        (double Lost, bool Far) After(string ground)
        {
            var s = East.InFight(Vine, level, 1, East.Still(230, 200 + (int)near - 3), East.Still(230, 200 - further - 1));
            if (laid < 1) Lay(s, ground, 230, laid);
            East.Use(s, 1, 5, x: 30, monsters: 2);
            Assert.Equal([0], Assert.Single(s.VinePlants).Holds.Where(i => i == 0));
            if (laid > 1)
            {
                Assert.DoesNotContain(1, s.VinePlants[0].Holds);
                Lay(s, ground, 230, laid);
            }
            for (double t = 5; t < 5.5; t += 0.01) s.Tick(t);
            double before = s.MonsterLife(0);
            for (double t = 5.5; t < 9.5; t += 0.01) s.Tick(t);
            return (before - s.MonsterLife(0), s.VinePlants[0].Holds.Contains(1));
        }
        var (wet, reaches) = After(Oasis);
        var (dry, not) = After(Chilled);
        Assert.True(dry > 0);
        Assert.InRange(wet, dry * 1.45 - 2, dry * 1.55 + 2);
        Assert.Equal((true, false), (reaches, not));
    }

    // "{0}% chance for Plants to Overgrow when entering your Presence": a plant out of it turns when the player comes near, and is asked once.
    [Theory]
    [InlineData(100, true)]
    [InlineData(1, false)]
    public void A_plant_overgrows_as_it_enters_the_presence(int chance, bool grows)
    {
        if (!East.Ready) return;
        var s = East.InFight(Vine, 20, 1);
        s.BonusPlayerStats["presence_area_+%"] = -100;    // of its own it is wider than the arrow flies
        East.Use(s, 1, 3, x: 30, monsters: 0);
        Assert.Single(s.VinePlants);
        s.BonusPlayerStats["chance_%_for_plants_to_overgrow_when_entering_your_presence"] = chance;
        for (double t = 3; t < 3.5; t += 0.05) s.Tick(t);
        Assert.Equal(0, s.OvergrownVinePlants);
        s.BonusPlayerStats.Remove("presence_area_+%");
        for (double t = 3.5; t < 4; t += 0.05) s.Tick(t);
        Assert.Equal(grows ? 1 : 0, s.OvergrownVinePlants);
        s.BonusPlayerStats["chance_%_for_plants_to_overgrow_when_entering_your_presence"] = 100;
        for (double t = 4; t < 4.5; t += 0.05) s.Tick(t);
        Assert.Equal(grows ? 1 : 0, s.OvergrownVinePlants);          // met already
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Toxic_Growths_pustule_grows_by_itself(int level)
    {
        if (!East.Ready) return;
        int minute = East.Data(Growth, level, 0, "pustules_grow_as_though_taking_X_additional_poison_damage_per_minute_when_overgrown");
        double Stored(string ground)
        {
            var s = East.InFight(Growth, level, 1, East.Still(320, 200));
            Lay(s, ground, 230, 0.9);
            East.Use(s, 1, 1.01, x: 30);
            double from = Enumerable.Range(0, 400).Select(k => 1.03 + k * 0.01).First(t => { s.Tick(t); return s.Pustules.Count > 0; });
            for (double t = from + 0.01; t < from + 1.001; t += 0.02) s.Tick(t);
            return s.Pustules[0].Stored;
        }
        Assert.Equal(0, Stored(Chilled));
        Assert.InRange(Stored(Oasis), minute / 60.0 * 0.93, minute / 60.0 * 1.05);
    }

    [Fact]
    public void A_plant_beside_the_Oasis_or_after_it_is_not_overgrown()
    {
        if (!West.Ready) return;
        bool Overgrown(int x, double seconds)
        {
            var s = West.Fight("EntanglePlayer", 20, [], CharacterClass.Druid, []);
            Lay(s, Oasis, x, 0.5, radius: 10, seconds: seconds);
            West.Run(s, 0.5, 2);
            West.Use(s, 2, 4, 20);
            return s.VineFissures[0].Any(p => p.Overgrown);
        }
        Assert.True(Overgrown(200, 60));
        Assert.False(Overgrown(100, 60));
        Assert.False(Overgrown(200, 1));
    }
}
