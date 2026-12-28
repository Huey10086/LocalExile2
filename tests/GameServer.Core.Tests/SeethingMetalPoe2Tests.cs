using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Seething Metal (InstanceSessionPoe2.SeethingMetal.cs) with the real game data.</summary>
public class SeethingMetalPoe2Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    // Earthrend in slot 0, the skill that enters Ready Stance in 1, Seething Metal in 2.
    static InstanceSessionPoe2 Duelist(int? level, params Poe2Monster[] monsters)
    {
        List<SavedGem> gems = [new(Gem("EarthrendPlayer").Hash, 1, 0), new(Gem("ChannelledBloodiedBladePlayer").Hash, 1, 1)];
        if (level is int l) gems.AddRange([new(Gem("SeethingMetalReservationPlayer").Hash, l, 2), .. SpiritKitPoe2.QualityOf("SeethingMetalReservationPlayer", 2)]);
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Duelist, gems, monsters);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("wear", 0.01, Base(3));
        s.Arrange("mana", 0.01, "on");
        return s;
    }

    static void PutBlade(InstanceSessionPoe2 s, double now, int x = 230) => WornStats.Call(s, "TriggerBlade", Slot(), "EarthrendPlayer", (x, 200), now);

    [Theory]
    [Trait("Confirms", "SeethingMetalReservationPlayer")]
    [InlineData(1, 6, 12)]
    [InlineData(20, 9, 18)]
    public void A_buried_blade_near_becomes_a_sword_every_two_seconds(int level, int most, int seconds)
    {
        if (!Ready) return;
        var s = Duelist(level);
        double t = 1;
        for (int n = 1; n <= most; n++)
        {
            PutBlade(s, t);
            double from = t;
            for (; s.FloatingSwords < n && t < from + 3; t += 1 / 30.0) s.Tick(t);
            Assert.Equal(n, s.FloatingSwords);
            Assert.InRange(t - from, 1.95, 2.1);
            Assert.Empty(s.BuriedBlades);
        }
        PutBlade(s, t);
        Run(s, t, t + 1);
        Assert.Equal((most, 1), (s.FloatingSwords, s.BuriedBlades.Count));       // no more than that
        Assert.True(s.HasBuff(s.PlayerId, "sword_assault_count", t));
        // Each goes after its own time (the client's: 0x141f7dbe0), and the first makes room for the blade left over.
        Run(s, t + 1, t + 3.5);
        Assert.Equal((most, 0), (s.FloatingSwords, s.BuriedBlades.Count));
        Run(s, t + 3.5, t + seconds - 0.3);
        Assert.InRange(s.FloatingSwords, 1, 3);
        Run(s, t + seconds - 0.3, t + seconds + 4.2);
        Assert.Equal(0, s.FloatingSwords);
        Assert.False(s.HasBuff(s.PlayerId, "sword_assault_count", t + seconds + 4.2));

        // One out of the presence stays, and without the gem all do.
        t += 40;
        PutBlade(s, t, 200 + 90);
        Run(s, t, t + 5);
        Assert.Equal((0, 1), (s.FloatingSwords, s.BuriedBlades.Count));
        var without = Duelist(null);
        PutBlade(without, 1);
        Run(without, 1, 6);
        Assert.Equal((0, 1), (without.FloatingSwords, without.BuriedBlades.Count));
    }

    [Theory]
    [Trait("Confirms", "SeethingMetalReservationPlayer")]
    [InlineData(1, 6)]
    [InlineData(20, 9)]
    public void Seething_Metals_quality_holds_two_swords_more(int level, int most)
    {
        if (!Ready) return;
        foreach (int quality in new[] { 0, 20 })
        {
            var s = SpiritConfirmPoe2Tests.At(quality, () => Duelist(level));
            s.BonusPlayerStats["number_of_additional_projectiles"] = 2;     // two swords of a blade: one of each only makes up for those that go
            double t = 1;
            for (int n = 0; n < most + 4; n++) { PutBlade(s, t); double from = t; for (; t < from + 2.1; t += 1 / 30.0) s.Tick(t); }
            Assert.Equal(most + quality / 10, s.FloatingSwords);
        }
    }

    // "+50% chance to generate another Sword per additional Projectile"; one blade of two is taken at a time.
    [Theory]
    [Trait("Confirms", "SeethingMetalReservationPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void Additional_projectiles_make_more_swords_of_one_blade(int level)
    {
        if (!Ready) return;
        double Swords(int projectiles, int fights)
        {
            int swords = 0;
            for (int k = 0; k < fights; k++)
            {
                var s = Duelist(level);
                s.BonusPlayerStats["number_of_additional_projectiles"] = projectiles;
                WornStats.SkipRolls(s, k);
                PutBlade(s, 1);
                PutBlade(s, 1, 235);
                for (double t = 1; t < 3.3; t += 1 / 10.0) s.Tick(t);
                Assert.Single(s.BuriedBlades);
                swords += s.FloatingSwords;
            }
            return swords / (double)fights;
        }
        Assert.Equal(1, Swords(0, 3));
        Assert.Equal(2, Swords(2, 3));
        Assert.InRange(Swords(1, 150), 1.34, 1.66);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", "SeethingMetalReservationPlayer")]
    [InlineData(1, 0.8)]
    [InlineData(20, 3.27)]
    public void A_skill_from_Ready_Stance_fires_the_swords_at_what_is_before_the_player(int level, double share)
    {
        if (!Ready) return;
        double Mean(int? on, double times)
        {
            // Out of Earthrend's fissure and its blades' reach; the last behind the player. A sword deals its mean.
            var s = WornStats.Roll(Duelist(on, Still(215, 230), Still(180, 200)), new ItemWorldPoe2.Always(0.5));
            const double t = 1;
            PutBlade(s, t, 201);
            Run(s, t, t + 2.4);
            PutBlade(s, t + 2.4, 201);
            Run(s, t + 2.4, t + 4.8);
            Assert.Equal(on is null ? 0 : 2, s.FloatingSwords);
            s.AllGlides = false;     // the set-up's own clip would carry him past the enemy that is to stand before him
            Use(s, t + 4.8, t + 7, 10, hold: 9, slot: 1);          // the stance; its own attack comes from none
            s.AllGlides = true;
            Assert.NotNull(s.StanceBuff(t + 7));
            Assert.Equal(on is null ? 0 : 2, s.FloatingSwords);
            double before = Lost(s, 0), behind = Lost(s, 1);
            int fewest = s.FloatingSwords;
            Use(s, t + 7, t + 7.2, 40);
            for (double at = t + 7.2; at < t + 9; at += 1 / 30.0) { s.Tick(at); fewest = Math.Min(fewest, s.FloatingSwords); }
            Assert.Equal(0, fewest);                               // Earthrend's own blades make new ones
            Assert.Equal(behind, Lost(s, 1));
            return (Lost(s, 0) - before) / 2 / times;
        }
        Assert.Equal(0, Mean(null, 1));
        double weapon = Mean(level, share), first = Mean(1, 0.8);
        output.WriteLine($"level {level}: {weapon} of the weapon");
        Assert.InRange(weapon / first, 0.98, 1.02);
        var sword = PresetWorldPoe2.Items.Values.First(i => i.Id == Base(3)).Weapon!;
        Assert.InRange(weapon, sword.MinimumDamage * 0.95, sword.MaximumDamage * 1.15);
    }
}
