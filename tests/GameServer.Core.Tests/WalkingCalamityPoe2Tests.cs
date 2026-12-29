using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Walking Calamity (InstanceSessionPoe2.WalkingCalamity.cs) at its first and last gem level.</summary>
public class WalkingCalamityPoe2Tests
{
    const string Calamity = "WalkingCalamityPlayer", Meteor = "WalkingCalamityMeteorPlayer";

    static InstanceSessionPoe2 Bear(int level, params Poe2Monster[] monsters)
    {
        var s = Fight(Calamity, level, monsters, CharacterClass.Druid);
        s.FillGlory(0.9);
        Use(s, 1, 2.5, 5);
        return s;
    }

    static object Private(object of, string field) =>
        of.GetType().GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)!.GetValue(of)!;

    static double Shaking(InstanceSessionPoe2 s) => s.WalkingCalamity.Until;

    // Every point of Rage above the maximum is one Glory, and it needs fifty.
    [Theory]
    [Trait("Confirms", Calamity)]
    [InlineData(1)]
    [InlineData(20)]
    public void Rage_beyond_the_maximum_is_its_Glory(int level)
    {
        if (!Ready) return;
        var s = Fight(Calamity, level, [Still(205, 200)], CharacterClass.Druid);
        Run(s, 0.1, 0.2);
        s.GainRageNow(s.MaximumRage, 0.2);
        Assert.Equal(0, s.GloryOf(Calamity));
        s.GainRageNow(49, 0.3);
        Assert.Equal(49, s.GloryOf(Calamity), 3);
        Use(s, 0.4, 0.5, 5);
        Assert.Equal(0, Shaking(s));
        s.GainRageNow(1, 0.5);
        Use(s, 0.6, 3, 5);
        Assert.InRange(Shaking(s), 10.6, 13);
        Assert.Contains("walking_calamity", s.BuffsOn(s.PlayerId));
        // No Glory while it lasts.
        s.GainRageNow(200, 3);
        Assert.Equal(0, s.GloryOf(Calamity));
    }

    [Theory]
    [Trait("Confirms", Calamity)]
    [InlineData(1)]
    [InlineData(20)]
    public void A_bear_regenerates_Rage_and_gains_fire_damage_for_ten_seconds(int level)
    {
        if (!Ready) return;
        var s = Bear(level);
        int Fire(double at) => s.CombatStats(at).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_fire");
        Assert.Equal(30, Fire(2.5));
        int before = s.CurrentRage;
        Run(s, 2.5, 4.5);
        Assert.InRange(s.CurrentRage - before, 9, 11);          // five a second
        Run(s, 4.5, Shaking(s) + 0.1);
        Assert.Equal(0, Fire(Shaking(s) + 0.1));
        // Suppressed in another form.
        s = Bear(level);
        WornStats.Set(s, "_form", Poe2ShapeShiftForm.Human);
        WornStats.Call(s, "ForgetCombatStats");
        Assert.Equal(0, Fire(3));
        var fallen = s.WalkingCalamity.Fallen;
        Run(s, 3, 5);
        Assert.Equal(fallen, s.WalkingCalamity.Fallen);
        WornStats.Set(s, "_form", Poe2ShapeShiftForm.Bear);
        WornStats.Call(s, "ForgetCombatStats");
        Run(s, 5, 6);
        Assert.InRange(s.WalkingCalamity.Fallen - fallen, 6, 7);
        Assert.Equal(30, Fire(6));
    }

    // One each 150 ms; half as many more for each enemy after the first, three times as many at the most; every fifteenth is large.
    [Theory]
    [Trait("Confirms", Calamity)]
    [InlineData(1, 0, 1.0)]
    [InlineData(20, 1, 1.0)]
    [InlineData(1, 3, 2.0)]
    [InlineData(20, 3, 2.0)]
    [InlineData(20, 9, 3.0)]
    public void Meteors_fall_more_often_the_more_enemies_are_near(int level, int enemies, double often)
    {
        if (!Ready) return;
        var s = Bear(level, [.. Enumerable.Range(0, enemies).Select(i => Still(210 + 5 * i, 200)), Still(200, 290)]);     // the last one is out of its radius
        Run(s, 2.5, 13);
        // The first after 150 ms, whoever is near, the others at the higher rate; one that would fall as it ends does not count for sure.
        double expected = 1 + Math.Floor((10 - 0.150) / 0.150 * often + 1e-6);
        Assert.InRange(s.WalkingCalamity.Fallen, expected - 1, expected);
        Assert.Equal(s.WalkingCalamity.Fallen / 15, s.WalkingCalamity.Large);
        for (int i = 0; i < enemies; i++) Assert.True(Lost(s, i) > 0);
        Assert.Equal(0, Lost(s, enemies));
    }

    // A meteor's share of the weapon's damage, the small one's and the large one's, and how far each reaches.
    [Theory]
    [Trait("Confirms", Calamity)]
    [Trait("Confirms", Meteor)]
    [InlineData(1, 0.60, 1.50)]
    [InlineData(20, 2.45, 6.12)]
    public void A_large_meteor_hits_harder_and_wider(int level, double small, double large)
    {
        if (!Ready) return;
        var s = Fight(Calamity, level, [Still(205, 200)], CharacterClass.Druid);
        s.BonusPlayerStats["damage_+%"] = 99_900;
        object use = WornStats.Call(s, "TriggeredUse", Slot(), PresetWorldPoe2.Gems.Triggered(Meteor)!, 0.5)!;
        double Mean(int set)
        {
            var (min, max) = ((int, int))use.GetType().GetMethod("Damage", [typeof(int)])!.Invoke(use, [set])!;
            return (min + max) / 2.0 / 1000;
        }
        double weapon = WeaponMean(Base(Gem(Calamity).Weapons![0]));
        Assert.Equal(weapon * small, Mean(0), weapon * 0.01);
        Assert.Equal(weapon * large, Mean(1), weapon * 0.01);
        Assert.Equal(InstanceSessionPoe2.AreaCells(8), (double)WornStats.Call(s, "SetRadius", use, 0)!, 3);
        Assert.Equal(InstanceSessionPoe2.AreaCells(14), (double)WornStats.Call(s, "SetRadius", use, 1)!, 3);
    }

    // Two seconds lie between two large meteors at one enemy: with one alone the next goes elsewhere.
    [Fact]
    [Trait("Confirms", Calamity)]
    public void A_large_meteor_does_not_aim_at_the_same_enemy_for_two_seconds()
    {
        if (!Ready) return;
        var s = Bear(20, Still(210, 200), Still(215, 200), Still(220, 200), Still(225, 200), Still(230, 200));       // a large one each 0.75 s
        var aimed = (Dictionary<int, double>)Private(Private(s, "_calamity"), "AimedAt");
        var last = new Dictionary<int, double>();
        int seen = 0;
        for (double t = 2.5; t < 12; t += 1 / 30.0)
        {
            s.Tick(t);
            foreach (var (i, until) in aimed.ToList())
            {
                if (last.GetValueOrDefault(i) == until) continue;
                Assert.True(until - last.GetValueOrDefault(i, double.NegativeInfinity) >= 2 - 1e-6, $"{i} at {t}");
                (last[i], seen) = (until, seen + 1);
            }
        }
        Assert.True(seen >= 8, $"{seen}");
    }

    // "Ignited Ground duration is 5 seconds" is the large meteor's alone.
    [Fact]
    [Trait("Confirms", Meteor)]
    public void A_large_meteor_leaves_ignited_ground_for_five_seconds()
    {
        if (!Ready) return;
        var s = Fight(Calamity, 20, [Still(210, 200)], CharacterClass.Druid);
        s.GroundEffectsEnabled = true;
        s.FillGlory(0.9);
        Use(s, 1, 2.5, 3);
        int large = 0;
        for (double t = 3; t < 12 && large == 0; t += 1 / 30.0)
        {
            s.Tick(t);
            large = s.WalkingCalamity.Large;
            var ground = s.GroundEffectsNow.Where(g => g.Type == "IgnitedGround").ToList();
            Assert.Equal(large, ground.Count);
            if (large == 0) continue;
            Run(s, t, t + 4.9);
            Assert.Contains(s.GroundEffectsNow, g => Math.Abs(g.Centre.X - ground[0].Centre.X) < 0.01 && Math.Abs(g.Centre.Y - ground[0].Centre.Y) < 0.01);
        }
        Assert.Equal(1, large);
    }

    // Blood's talisman suffix, "Walking Calamity works in all Shapeshifted forms".
    [Theory]
    [InlineData(0, Poe2ShapeShiftForm.Wolf, 0)]
    [InlineData(1, Poe2ShapeShiftForm.Wolf, 30)]
    [InlineData(1, Poe2ShapeShiftForm.Wyvern, 30)]
    [InlineData(1, Poe2ShapeShiftForm.Human, 0)]
    public void It_goes_on_in_the_forms_it_is_allowed_in(int allowed, Poe2ShapeShiftForm form, int fire)
    {
        if (!Ready) return;
        var s = Bear(1);
        s.BonusPlayerStats["walking_calamity_is_allowed_in_wolf_and_wyvern_form"] = allowed;
        WornStats.Set(s, "_form", form);
        WornStats.Call(s, "ForgetCombatStats");
        Assert.Equal(fire, s.CombatStats(3).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_fire"));
        int fallen = s.WalkingCalamity.Fallen;
        Run(s, 3, 6);
        Assert.Equal(fire > 0, s.WalkingCalamity.Fallen > fallen);
    }
}
