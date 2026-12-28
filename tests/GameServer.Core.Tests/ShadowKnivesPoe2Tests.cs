using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Ethereal Knives and Whirling Blades: how many knives fly, with two daggers and from Stealth.</summary>
public class ShadowKnivesPoe2Tests
{
    static InstanceSessionPoe2 World(string effect, int level, bool dual, params Poe2Monster[] monsters)
    {
        string dagger = Base(Gem(effect).Weapons![0]);
        var s = Fight(effect, level, monsters, CharacterClass.Shadow, dual ? [dagger, dagger] : [dagger]);
        s.BonusPlayerStats["base_darkness_regeneration_per_minute"] = 1;        // it gives the player Darkness
        return s;
    }

    // A guard as wide as in the game: a knife has no width of its own.
    static Poe2Monster Guard(int x, int y) => Still(x, y) with { Variety = ItemWorldPoe2.ZombieBody };

    static int Knives(InstanceSessionPoe2 s, double at)
    {
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 20, 0), at);
        return ((ICollection)typeof(InstanceSessionPoe2).GetField("_skillProjectiles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!).Count;
    }

    // 35 % more with a weapon in each hand, cut to a whole number.
    [Theory]
    [InlineData("EtherealKnivesPlayer", 1, false, 10)]
    [InlineData("EtherealKnivesPlayer", 20, false, 12)]
    [InlineData("EtherealKnivesPlayer", 1, true, 13)]
    [InlineData("EtherealKnivesPlayer", 20, true, 16)]
    [InlineData("WhirlingBladesPlayer", 1, false, 20)]
    [InlineData("WhirlingBladesPlayer", 20, false, 20)]
    [InlineData("WhirlingBladesPlayer", 1, true, 27)]
    [InlineData("WhirlingBladesPlayer", 20, true, 27)]
    [Trait("Confirms", "EtherealKnivesPlayer")]
    [Trait("Confirms", "WhirlingBladesPlayer")]
    public void Knives_of_a_throw(string effect, int level, bool dual, int count)
    {
        if (!Ready) return;
        Assert.Equal(count, Knives(World(effect, level, dual), 1));
    }

    static List<object> Thrown(InstanceSessionPoe2 s) => [.. ((IEnumerable)typeof(InstanceSessionPoe2)
        .GetField("_skillProjectiles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!).Cast<object>()];

    static double Of(object knife, string field) => Convert.ToDouble(knife.GetType().GetField(field)?.GetValue(knife) ?? knife.GetType().GetProperty(field)!.GetValue(knife));

    // 19 knives a turn, at most three turns, half a wedge from the aim on; evenly between the clip's contact and its contact_end.
    [Theory]
    [Trait("Confirms", "WhirlingBladesPlayer")]
    [InlineData(0)]
    [InlineData(30)]       // all the Darkness there is room for
    public void Whirling_Blades_throws_its_knives_in_a_spiral(int darkness)
    {
        if (!Ready) return;
        var s = World("WhirlingBladesPlayer", 1, false);
        foreach (var _ in s.GainDarkness(darkness, 1)) { }
        if (darkness > 0) foreach (var _ in s.EnterStealth(1)) { }
        int count = Knives(s, 1.01);
        Assert.Equal(20 + darkness, count);
        var knives = Thrown(s);
        var at = knives.Select(k => Of(k, "Release")).ToList();
        double step = (at[^1] - at[0]) / (count - 1);
        Assert.InRange(at[^1] - at[0], 0.2, 0.5);
        for (int k = 1; k < count; k++) Assert.Equal(step, at[k] - at[k - 1], 1e-6);
        Run(s, 1.02, at[^1] + 0.05);
        double wedge = 2 * Math.PI / Math.Max(19, count / 3);
        for (int k = 0; k < count; k++)
        {
            double angle = -wedge * (k + 0.5);
            Assert.Equal((Math.Cos(angle), Math.Sin(angle)), (Of(knives[k], "Ux"), Of(knives[k], "Uy")), new Near());
        }
    }

    // A knife flies at the enemy in its part of the circle, 7 cells beside its middle.
    [Fact]
    [Trait("Confirms", "WhirlingBladesPlayer")]
    public void A_knife_seeks_the_enemy_in_its_wedge()
    {
        if (!Ready) return;
        var s = World("WhirlingBladesPlayer", 1, false, Guard(211, 249), Guard(200, 280));
        s.BonusPlayerStats["global_always_hit"] = 1;
        Knives(s, 1);
        Run(s, 1.02, 3);
        Assert.True(Lost(s, 0) > 0);
        Assert.Equal(0, Lost(s, 1));        // beyond sixty cells none turns to it, and it lies beside every way
    }

    sealed class Near : IEqualityComparer<(double X, double Y)>
    {
        public bool Equals((double X, double Y) a, (double X, double Y) b) => Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(a.Y - b.Y) < 1e-6;
        public int GetHashCode((double X, double Y) a) => 0;
    }

    // From Stealth: no hit, no damage, no end of Stealth; each knife's Impale stores 30 % of the second set's share. In the open 30 % of
    // the hit's, twice as much.
    [Theory]
    [Trait("Confirms", "EtherealKnivesPlayer")]
    [InlineData(1, false, 0.3 * 2)]
    [InlineData(20, false, 0.79 * 2)]
    [InlineData(1, true, 1.05)]
    [InlineData(20, true, 3.05)]
    public void Ethereal_Knives_from_Stealth_leave_spectral_Impales_alone(int level, bool hidden, double share)
    {
        if (!Ready) return;
        var stored = new List<double>();
        for (Seed = 1; Seed <= 12; Seed++)
        {
            var s = World("EtherealKnivesPlayer", level, false, Guard(212, 200));
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            s.BonusPlayerStats["global_always_hit"] = 1;
            if (hidden) foreach (var _ in s.EnterStealth(1)) { }
            Knives(s, 1.01);
            Run(s, 1.02, 2);
            Assert.Equal(hidden, s.InStealth);
            Assert.Equal(hidden, Lost(s, 0) == 0);
            stored.AddRange(s.MonsterImpales(0, 2));
            if (hidden) Assert.Equal("Chaos", Kind(s));
        }
        Seed = 0;
        double mean = WeaponMean(Base(Gem("EtherealKnivesPlayer").Weapons![0])) * 0.3 * share;
        Assert.True(stored.Count >= 12);
        Assert.Equal(mean, stored.Average(), mean * 0.15 + 0.2);
    }

    static string Kind(InstanceSessionPoe2 s)
    {
        var all = (IDictionary)typeof(InstanceSessionPoe2).GetField("_impales", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
        return ((IEnumerable<(double Stored, double Until, DamageType Type)>)all[0]!).Select(x => x.Type.ToString()).Distinct().Single();
    }

    // The fan is 60 degrees wide in the open and 20 from Stealth.
    [Theory]
    [Trait("Confirms", "EtherealKnivesPlayer")]
    [InlineData(false, 60)]
    [InlineData(true, 20)]
    public void The_fan_is_tighter_from_Stealth(bool hidden, double degrees)
    {
        if (!Ready) return;
        var s = World("EtherealKnivesPlayer", 1, false);
        s.AllGlides = false;     // its clip takes him back, and the same fan is narrower from further away
        if (hidden) foreach (var _ in s.EnterStealth(1)) { }
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 50, 0), 1.01);
        var knives = Thrown(s);
        Run(s, 1.02, knives.Max(k => Of(k, "Release")) + 0.05);
        var ways = knives.Select(k => Math.Atan2(Of(k, "Uy"), Of(k, "Ux")) * 180 / Math.PI).ToList();
        Assert.Equal(degrees, ways.Max() - ways.Min(), degrees * 0.25);
    }

    // The same number in the record, from which the client makes it.
    [Theory]
    [InlineData("EtherealKnivesPlayer", true, 3500)]
    [InlineData("EtherealKnivesPlayer", false, 0)]
    [InlineData("WhirlingBladesPlayer", true, 3500)]
    public void The_record_says_it(string effect, bool dual, int permyriad)
    {
        if (!Ready) return;
        var s = World(effect, 1, dual);
        s.Tick(0.1);
        Assert.Equal(permyriad, s.PlayerSkills.First(k => k.Id == Slot()).SkillStats?.FirstOrDefault(k => k.Key == Protocol.Poe2Build.Stat(0x60cc)).Value ?? 0);
    }

    // "When Ambushing, throws additional knives based on the amount of Darkness expended": one for each.
    [Theory]
    [Trait("Confirms", "WhirlingBladesPlayer")]
    [InlineData(1, false, 0, 20)]
    [InlineData(1, false, 30, 50)]
    [InlineData(20, false, 30, 50)]
    [InlineData(20, true, 30, 67)]         // before the 35 % more
    public void An_ambush_throws_a_knife_more_for_each_Darkness(int level, bool dual, int darkness, int count)
    {
        if (!Ready) return;
        var s = World("WhirlingBladesPlayer", level, dual);
        foreach (var _ in s.GainDarkness(darkness, 1)) { }
        foreach (var _ in s.EnterStealth(1)) { }
        Assert.Equal(count, Knives(s, 1.01));
        Assert.False(s.InStealth);
        Assert.Equal(0, s.CurrentDarkness);
        Assert.Equal(dual ? 27 : 20, Knives(World("WhirlingBladesPlayer", level, dual), 1));
        // The Darkness stays without Stealth.
        var open = World("WhirlingBladesPlayer", level, dual);
        foreach (var _ in open.GainDarkness(darkness, 1)) { }
        Assert.Equal(dual ? 27 : 20, Knives(open, 1.01));
        Assert.Equal(darkness, open.CurrentDarkness);
    }
}
