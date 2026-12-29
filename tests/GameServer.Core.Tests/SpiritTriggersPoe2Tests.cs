using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the audit of the marks found untested: each source of energy, the maximum and the cooldown of the trigger gems, the chances
/// and reach of Siphon Elements, and the times and radii of other Spirit gems.</summary>
public class SpiritTriggersPoe2Tests : SpiritKitPoe2
{
    // A hit's elemental ailments on monster 0 through the skills' own code, for so many times its ailment threshold.
    static void Afflict(InstanceSessionPoe2 s, Poe2DamageType type, double times, double at) =>
        WornStats.Call(s, "ApplyHitAilments", Slot(0), (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false), new SkillModifiers(), 0,
            new List<(Poe2DamageType, int)> { (type, (int)(times * s.MonsterAilmentThreshold(0))) }, at, false);

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "MetaCastOnElementalAilmentPlayer")]
    [Trait("Confirms", "MetaElementalInvocationPlayer")]
    [InlineData("MetaCastOnElementalAilmentPlayer", 1, 1.0)]
    [InlineData("MetaCastOnElementalAilmentPlayer", 20, 1.57)]
    [InlineData("MetaElementalInvocationPlayer", 1, 1.0)]
    [InlineData("MetaElementalInvocationPlayer", 20, 1.68)]
    public void Each_elemental_ailment_gives_its_energy(string meta, int level, double generated)
    {
        if (!Ready) return;
        double Of(Poe2DamageType type, double times, int seed = 27491293)
        {
            var s = Fight("SparkPlayer", 1, meta, level, socketed: "CometPlayer");      // 2.4 s: the energy stays below its maximum
            s.CombatRandom = new Random(seed);
            Afflict(s, type, times, 2);
            return s.EnergyOf(Slot(1));
        }
        // A normal enemy has Power 1. Ten for a freeze, one for a shock, and for an ignite one times its whole damage (20 % of the hit
        // a second for 5 s) over the ailment threshold, at most the Power (1.0.0's patch notes).
        Assert.Equal(10 * generated, Of(Poe2DamageType.Cold, 20), 2);
        Assert.Equal(1 * generated, Of(Poe2DamageType.Lightning, 20), 2);
        Assert.Equal(1 * generated, Of(Poe2DamageType.Fire, 20), 2);
        // Half a threshold: not every such hit ignites, each that does gives half.
        var halves = Enumerable.Range(1, 200).Select(seed => Of(Poe2DamageType.Fire, 0.5, seed)).Where(e => e > 0).ToList();
        Assert.NotEmpty(halves);
        Assert.All(halves, e => Assert.Equal(0.5 * generated, e, 2));
        Assert.Equal(0, Of(Poe2DamageType.Physical, 20));
    }

    // "Triggers at maximum energy", which is one for each 10 ms of the socketed spells' cast time: Ice Nova's 1 s asks for 100.
    [Theory]
    [Trait("Confirms", "MetaCastOnCritPlayer")]
    [InlineData("MetaCastOnCritPlayer", "EnergyOnCrit", 1, 1)]
    [InlineData("MetaCastOnCritPlayer", "EnergyOnCrit", 1, 20)]
    [Trait("Confirms", "MetaCastOnDodgePlayer")]
    [InlineData("MetaCastOnDodgePlayer", "EnergyOnDodge", 2, 1)]
    [InlineData("MetaCastOnDodgePlayer", "EnergyOnDodge", 2, 20)]
    [Trait("Confirms", "MetaCastOnElementalAilmentPlayer")]
    [InlineData("MetaCastOnElementalAilmentPlayer", "EnergyOnShock", 1, 1)]
    [InlineData("MetaCastOnElementalAilmentPlayer", "EnergyOnShock", 1, 20)]
    public void The_spell_is_triggered_at_the_maximum_energy_and_not_before(string meta, string source, double each, int level)
    {
        if (!Ready) return;
        double unit = 1 / each / (level == 1 ? 1 : 1.57);
        var s = Fight("ArmourBreakerPlayer", 1, meta, level, socketed: "IceNovaPlayer");
        int before = s.MonsterLife(0);
        Gain(s, source, 99 * unit, 2);
        Run(s, 2, 4);
        Assert.Equal(99, s.EnergyOf(Slot(1)), 1);
        Assert.Equal(before, s.MonsterLife(0));
        Gain(s, source, 1.5 * unit, 4);
        Run(s, 4, 6);
        Assert.Equal(0, s.EnergyOf(Slot(1)));                                    // all of it is lost
        Assert.True(s.MonsterLife(0) < before);
    }

    // 500 energy at most; a use spends 100 for each Ice Nova as often as it can, and the next comes 0.2 s later.
    [Theory]
    [Trait("Confirms", "MetaElementalInvocationPlayer")]
    [InlineData("MetaElementalInvocationPlayer", "EnergyOnFreeze", 10, 1, 1.0)]
    [InlineData("MetaElementalInvocationPlayer", "EnergyOnFreeze", 10, 20, 1.68)]
    [Trait("Confirms", "MetaReapersInvocationPlayer")]
    [InlineData("MetaReapersInvocationPlayer", "EnergyOnMeleeKill", 30, 1, 1.0)]
    [InlineData("MetaReapersInvocationPlayer", "EnergyOnMeleeKill", 30, 20, 1.57)]
    [Trait("Confirms", "MetaBarrierInvocationPlayer")]
    [InlineData("MetaBarrierInvocationPlayer", "", 0.1, 1, 1.0)]
    [InlineData("MetaBarrierInvocationPlayer", "", 0.1, 20, 1.57)]
    public void An_Invocation_holds_five_hundred_energy_and_spends_it_by_the_cast_time(string meta, string source, double each, int level, double generated)
    {
        if (!Ready) return;
        var s = Fight("ArmourBreakerPlayer", 1, meta, level, socketed: "IceNovaPlayer");
        void Give(double energy, double at)
        {
            if (source == "") WornStats.Call(s, "GainBarrierEnergy", (int)Math.Round(energy / each / generated), 0, at);
            else Gain(s, source, energy / each / generated, at);
        }
        void Invoke(double at) => s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 205, 200), at);
        double Held() => s.EnergyOf(Slot(1));
        Give(1, 2);
        Assert.Equal(1, Held(), 0);
        Give(5000, 2);
        Assert.Equal(500, Held(), 6);
        int before = s.MonsterLife(0);
        Invoke(2);
        Assert.Equal(0, Held(), 6);
        Assert.True(s.MonsterLife(0) <= before);
        Give(250, 2.1);
        double held = Held();
        Assert.InRange(held, 248, 252);
        Invoke(2.15);                                                            // too soon
        Assert.Equal(held, Held(), 6);
        Run(s, 2.15, 5);
        if (Held() == held) Invoke(5);                                           // the refused use may have waited for its turn
        Run(s, 5, 6);
        Assert.Equal(held - 200, Held(), 6);
        Assert.True(s.MonsterLife(0) < before);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "SiphonElementsPlayer")]
    [InlineData(1, 4)]
    [InlineData(20, 5)]                                      // 38 % more: 5.5 cells
    public void Siphon_Elements_leaves_the_infusion_of_each_ailment_at_five_percent_and_reaches_further(int level, int reach)
    {
        if (!Ready) return;
        foreach (var (type, infusion) in new[] { (Poe2DamageType.Fire, InfusionPoe2.Fire), (Poe2DamageType.Cold, InfusionPoe2.Cold), (Poe2DamageType.Lightning, InfusionPoe2.Lightning) })
        {
            // Whole percents: the fifth roll leaves one, the sixth none.
            foreach (var (roll, left) in new[] { (0.0499, 1), (0.0501, 0) })
            {
                var s = WornStats.Roll(Fight("SparkPlayer", 1, "SiphonElementsPlayer", level, null, null, Still(300, 1_000_000)), new ItemWorldPoe2.Always(roll));
                Afflict(s, type, 200, 100);
                Assert.Equal(left, s.Remnants.Count);
            }

            for (int far = reach; far <= reach + 1; far++)
            {
                var near = Fight("SparkPlayer", 1, "SiphonElementsPlayer", level);
                WornStats.Call(near, "LeaveInfusion", infusion, (200 + far, 200), Slot(1), 1.0);
                Run(near, 1, 1.2);
                Assert.Equal(far <= reach ? 1 : 0, near.Infusions(infusion));
            }
        }
    }

    // "{0}% chance per Power to spawn a Cold Remnant on Freezing a target": 5 % of a normal monster's freezes, 25 % of a rare one's (KeywordPopups
    // Power: 5), each of a unique one's (20).
    [Theory]
    [Trait("Confirms", "SiphonElementsPlayer")]
    [InlineData(MonsterRarity.Rare, "Cold", 0.25)]
    [InlineData(MonsterRarity.Rare, "Lightning", 0.05)]
    [InlineData(MonsterRarity.Rare, "Fire", 0.05)]
    [InlineData(MonsterRarity.Unique, "Cold", 1)]
    [InlineData(MonsterRarity.Unique, "Lightning", 0.05)]
    [InlineData(MonsterRarity.Unique, "Fire", 0.05)]
    public void Siphon_Elements_counts_the_Power_of_a_frozen_enemy(MonsterRarity rarity, string element, double expected)
    {
        if (!Ready) return;
        const int Hits = 2000;
        var s = Fight("SparkPlayer", 1, "SiphonElementsPlayer", 1, null, null, Still(300, 1_000_000, rarity));
        s.CombatRandom = new Random(27491293);
        for (int n = 0; n < Hits; n++) Afflict(s, Enum.Parse<Poe2DamageType>(element), 200, 100.0 * (n + 1));
        double spread = 4 * Math.Sqrt(expected * (1 - expected) / Hits);
        Assert.InRange(s.Remnants.Count / (double)Hits, expected - spread, expected + spread);
    }

    // "... on Igniting a non-Ignited target", "... on Shocking a non-Shocked target": hits that follow while it still has the ailment leave nothing.
    [Theory]
    [Trait("Confirms", "SiphonElementsPlayer")]
    [InlineData("Fire")]
    [InlineData("Lightning")]
    public void Siphon_Elements_leaves_nothing_for_an_enemy_that_has_the_ailment_already(string element)
    {
        if (!Ready) return;
        var s = Fight("SparkPlayer", 1, "SiphonElementsPlayer", 1, null, null, Still(300, 1_000_000));
        s.CombatRandom = new Random(27491293);
        for (int n = 0; n < 1000; n++) Afflict(s, Enum.Parse<Poe2DamageType>(element), 200, 100 + n * 0.5);
        Assert.InRange(s.Remnants.Count, 0, 1);                                  // the first one's own chance
    }

    [Theory]
    [Trait("Confirms", "ElementalConfluxPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Elemental_Conflux_changes_every_eight_seconds(int level)
    {
        if (!Ready) return;
        var s = Fight("SparkPlayer", 1, "ElementalConfluxPlayer", level);
        var turns = new List<double>();
        var last = s.ElementalConflux;
        for (double t = 1; t < 400; t += 1 / 30.0)
        {
            s.Tick(t);
            if (s.ElementalConflux != last) { turns.Add(t); last = s.ElementalConflux; }
        }
        var apart = turns.Zip(turns.Skip(1), (a, b) => b - a).ToList();
        Assert.True(apart.Count > 10);
        Assert.InRange(apart.Min(), 7.95, 8.1);                                 // the same element can come again: then a multiple
        Assert.All(apart, a => Assert.InRange(a / Math.Round(a / 8), 7.95, 8.1));
    }

    [Theory]
    [Trait("Confirms", "HeraldOfPlaguePlayer")]
    [InlineData(1, 15)]
    [InlineData(20, 18)]
    public void Herald_of_Plague_spreads_the_poison_as_far_as_its_radius(int level, int radius)
    {
        if (!Ready) return;
        int reach = 0;
        for (int far = 8; far < 30; far++)
        {
            var s = Fight("ArmourBreakerPlayer", 1, "HeraldOfPlaguePlayer", level, null, null, Still(205, 1_000_000), Still(205 + far, 1_000_000));
            s.PoisonMonster(0, 500, 4, 1);
            s.LeaveMonsterLife(0, 1);
            Run(s, 1, 1.5);
            Assert.Equal(0, s.MonsterLife(0));
            if (s.MonsterSpellDot(1) > 0) { Assert.Equal(far - 1, Math.Max(reach, 7)); reach = far; }
        }
        Assert.InRange(reach - radius, -1, 1);                     // the enemies stand on whole cells
    }

    [Theory]
    [Trait("Confirms", "LingeringIllusionPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void An_illusions_remnant_lies_for_five_seconds(int level)
    {
        if (!Ready) return;
        var s = Illusionist(level);
        WornStats.Call(s, "LeaveIllusion", (250, 200), 2.0);
        HitIllusion(s, s.Illusions[0].Id, 1000, 2);
        Assert.NotEmpty(s.Remnants);
        Run(s, 2, 6.9);
        Assert.NotEmpty(s.Remnants);
        Run(s, 6.9, 7.2);
        Assert.Empty(s.Remnants);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Power, 7.2));
    }

    [Theory]
    [Trait("Confirms", "DefianceBannerReservationPlayer")]
    [InlineData(MonsterRarity.Normal, 1, 1)]
    [InlineData(MonsterRarity.Magic, 2, 1)]
    [InlineData(MonsterRarity.Rare, 5, 20)]
    [InlineData(MonsterRarity.Unique, 10, 20)]
    public void Defiance_Banner_gets_its_Glory_from_attack_hits_and_needs_a_hundred(MonsterRarity rarity, double each, int level)
    {
        if (!Ready) return;
        const string Gem = "DefianceBannerReservationPlayer";
        var s = Fight("ArmourBreakerPlayer", 1, Gem, level, monsters: Still(205, 100_000_000, rarity));
        Use(s, Slot(0), 1);
        Assert.Equal(each, s.GloryOf(Gem), 6);
        double at = 4;
        byte[] place = PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0);
        for (double glory = each; glory < 100; at += 0.6)
        {
            s.Handle(place, at);
            Run(s, at, at + 0.1);
            Assert.Null(s.BannerOf(Gem));
            WornStats.Call(s, "GainGlory", 0, at + 0.1);
            Assert.Equal(glory = Math.Min(100, glory + each), s.GloryOf(Gem), 6);
        }
        s.Handle(place, at);
        Run(s, at, at + 0.1);
        Assert.InRange(s.BannerOf(Gem)!.Value.Until - at, 9.9, 10.2);
        Assert.Equal(0, s.GloryOf(Gem));
    }
}
