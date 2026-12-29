using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Ice-Tipped Arrows (InstanceSessionPoe2.IceTippedArrows.cs) at its first and last level.</summary>
public class SkillsEastIceTippedPoe2Tests
{
    const string Tips = "IceTippedArrowsPlayer", Fragment = "IceTippedArrowsIceFragmentPlayer", Arrow = "ElectrocutingArrowPlayer", Rod = "LightningRodPlayer";

    static uint Tipping => InstanceGemsPoe2.GemSkillId(1);

    static InstanceSessionPoe2 Archer(int level, int seed, bool tipped, params (int X, int Y)[] at)
    {
        var s = InFight([Arrow, Tips, Rod], level, seed, [.. at.Select(c => Still(c.X, c.Y))]);
        if (!tipped) return s;
        Use(s, 1, 2, skill: Tipping);
        Assert.Equal(Data(Tips, level, 0, "shearing_bolts_number_of_empowered_attacks"), s.IceTippedAttacks(2));
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_next_four_attacks_that_may_repeat_leave_ice_fragments_that_burst(int level)
    {
        if (!Ready) return;
        int fragments = BoltData(Fragment, level, 0, "base_number_of_projectiles");
        double fuse = BoltData(Fragment, level, 0, "base_skill_detonation_time") / 1000.0;
        var plain = Archer(level, 1, false, (230, 200));
        Use(plain, 2.1, 2.9, target: 0);
        Assert.Equal(0, plain.WaitingFragments);

        var s = Archer(level, 1, true, (230, 200));
        for (int k = 0; k < 4; k++)
        {
            Use(s, 2.1 + k * 3, 3.5 + k * 3, target: 0);
            Assert.Equal(3 - k, s.IceTippedAttacks(3.5 + k * 3));
            Assert.Equal(fragments, s.WaitingFragments);
            Use(s, 3.5 + k * 3, 5.05 + k * 3, x: 1, skill: 0);   // they burst
        }
        Use(s, 14.2, 15.5, target: 0);
        Assert.Equal(0, s.WaitingFragments);

        // A Sustained attack is not empowered, and the time runs out.
        var rod = Archer(level, 1, true, (230, 200));
        Use(rod, 2.1, 3.5, target: 0, skill: InstanceGemsPoe2.GemSkillId(2));
        Assert.Equal(4, rod.IceTippedAttacks(3.5));
        Assert.Equal(0, rod.IceTippedAttacks(2 + Data(Tips, level, 0, "base_osm_duration") / 1000.0));

        // What bursts strikes those near, once each.
        var near = Archer(level, 2, true, (230, 200), (230, 218), (230, 182), (248, 200));
        double struck = 0;
        var lost = Use(near, 2.1, 2.1 + 1.5 + fuse, target: 0, monsters: 4, each: t => { if (struck == 0 && near.WaitingFragments > 0) struck = t; });
        var burst = lost.Where(l => l.At > struck + fuse - 0.05).ToList();
        Assert.NotEmpty(burst);
        Assert.Equal(burst.Count, burst.Select(l => l.Monster).Distinct().Count());
        Assert.All(burst, l => Assert.InRange(l.At, struck + fuse - 0.03, struck + fuse + InstanceSessionPoe2.FragmentFuseMs / 1000.0 + 0.03));
    }

    // Olroth's Conviction: two attacks more, each with its fragments.
    [Fact]
    public void Olroths_Conviction_tips_six_attacks()
    {
        if (!Ready) return;
        var s = Supported([Tips, Arrow], "SupportOlrothsConvictionPlayer", 1, 1, Still(230, 200));
        s.Arrange("wear", 0.5, Best(6));      // a bow: Ice-Tipped Arrows takes a spear too
        s.Arrange("free", 0.5);      // the support costs Runic Ward too, and this player has none (after the bow: what is worn sets the ward anew)
        uint arrow = InstanceGemsPoe2.GemSkillId(1);
        Use(s, 1, 2);
        for (int k = 0; k < 6; k++)
        {
            Assert.Equal(6 - k, s.IceTippedAttacks(2 + k * 3));
            Use(s, 2.1 + k * 3, 3.5 + k * 3, target: 0, skill: arrow);
            Assert.True(s.WaitingFragments > 0, $"attack {k + 1}");
            for (double t = 3.52 + k * 3; t < 5 + k * 3; t += 0.02) s.Tick(t);      // they burst
        }
        Assert.Equal(0, s.IceTippedAttacks(20));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_attacks_physical_damage_becomes_cold(int level)
    {
        if (!Ready) return;
        double Struck(bool tipped, bool lowered, int seed)
        {
            var s = Archer(level, seed, tipped, (230, 200));
            s.CombatRules = true;
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            if (lowered) ((Dictionary<(int, Poe2DamageType, bool), (double, double)>)Field(s, "_exposed")!)[(0, Poe2DamageType.Cold, false)] = (50, 99);
            return Use(s, 2.1, 3.5, target: 0, monsters: 1)[0].Life;
        }
        double physical = 1 - Data(Arrow, level, 0, "active_skill_base_physical_damage_%_to_convert_to_lightning") / 100.0;
        Assert.InRange(Mean(k => Struck(true, true, k)) / Mean(k => Struck(true, false, k)), 1 + physical * 0.5 - 0.03, 1 + physical * 0.5 + 0.03);
        Assert.InRange(Mean(k => Struck(false, true, k)) / Mean(k => Struck(false, false, k)), 0.98, 1.02);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_Frenzy_Charge_goes_past_its_cooldown(int level)
    {
        if (!Ready) return;
        double wait = Gem(Tips).At(level)!.Combat!.CooldownMs / 1000.0;
        var s = Archer(level, 1, true, (230, 200));
        Use(s, 2.1, 3.5, target: 0);
        Use(s, 3.6, 5, skill: Tipping);
        Assert.Equal(3, s.IceTippedAttacks(5));
        s.GainCharges(ChargeTypePoe2.Frenzy, 2, 5);
        Use(s, 5.1, 6.5, skill: Tipping);
        Assert.Equal(4, s.IceTippedAttacks(6.5));
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Frenzy, 6.5));
        Use(s, 6.6, 8, target: 0);
        // The use that went past it started it anew: ready again a cooldown after that one, and no charge is taken.
        Use(s, 5.1 + wait + 0.8, 5.1 + wait + 2.2, skill: Tipping);
        Assert.Equal(4, s.IceTippedAttacks(5.1 + wait + 2.2));
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Frenzy, 5.1 + wait + 2.2));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_fragments_have_their_levels_share()
    {
        if (!Ready) return;
        double Burst(int level, int seed)
        {
            var s = Archer(level, seed, true, (230, 200), (230, 218), (230, 182), (248, 200), (212, 200));
            double struck = 0;
            var lost = Use(s, 2.1, 6.2, target: 0, monsters: 5, each: t => { if (struck == 0 && s.WaitingFragments > 0) struck = t; });
            return lost.Where(l => l.At > struck + 2.45).Average(l => l.Life);
        }
        double ratio = BoltShare(Fragment, 20, 0) / BoltShare(Fragment, 1, 0);
        Assert.InRange(Mean(k => Burst(20, k)) / Mean(k => Burst(1, k)), ratio * 0.92, ratio * 1.08);
    }
}
