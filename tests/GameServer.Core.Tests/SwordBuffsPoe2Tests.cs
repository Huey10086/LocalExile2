using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Slicing Winds (InstanceSessionPoe2.MonkBuffs.cs) and Shock and Awe (.ShockAndAwe.cs) at their first and last gem level.
/// The player stands at (200, 200); Skewer is the plain sword attack.</summary>
public class SwordBuffsPoe2Tests
{
    const string Winds = "SlicingWindsPlayer", Wave = "SlicingWindsShockwavePlayer", Awe = "ShockAndAwePlayer", Bolts = "ChargedArcBoltsPlayer", Strike = "SkewerPlayer";

    static readonly string Sword = Ready ? Base(3) : "", Axe = Ready ? Base(4) : "";

    static InstanceSessionPoe2 Winded(int level, int charges, params Poe2Monster[] monsters)
    {
        var s = Fight(Winds, level, monsters, CharacterClass.Duelist, [Sword], Strike);
        s.BonusPlayerStats["damage_+%"] = 99_900;       // a thousand times, so that whole numbers say enough
        if (charges > 0) _ = s.GainCharges(ChargeTypePoe2.Frenzy, charges, 0.9).Count();
        Use(s, 1, 2, 5);
        return s;
    }

    static double Share(string action, int level) => (10_000 + PresetWorldPoe2.Gems.Triggered(action)!.At(level)!.Combat!.Hits[0].Multiplier) / 10_000.0;

    static double Mean(InstanceSessionPoe2 s, uint skill, string action)
    {
        object use = WornStats.Call(s, "TriggeredUse", skill, PresetWorldPoe2.Gems.Triggered(action)!, 2.0)!;
        var (min, max) = ((int, int))use.GetType().GetMethod("Damage", [typeof(int)])!.Invoke(use, [0])!;
        return (min + max) / 2.0 / 1000;
    }

    // Every Frenzy Charge is a stack and 6 seconds; a use while it lasts adds to both.
    [Theory]
    [Trait("Confirms", Winds)]
    [InlineData(1, 1, 1)]
    [InlineData(20, 2, 4)]
    public void Slicing_Winds_turns_every_Frenzy_Charge_into_a_stack_and_time(int level, int least, int most)
    {
        if (!Ready) return;
        Assert.Equal(0, Winded(level, 0, Still(203, 200)).ChargedSword(2).Stacks);
        var s = Winded(level, 2, Still(203, 200));
        var (stacks, until) = s.ChargedSword(2);
        Assert.Equal(2, stacks);
        Assert.InRange(until, 1 + 12, 2 + 12);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 2));
        Assert.Contains("charged_sword", s.BuffsOn(s.PlayerId));
        Assert.Equal((2 * least, 2 * most), ((int, int))WornStats.Call(s, "SwordPhysical", 2.0)!);
        _ = s.GainCharges(ChargeTypePoe2.Frenzy, 1, 3).Count();
        Use(s, 3, 4, 5);
        Assert.Equal((3, Math.Round(until + 6, 3)), (s.ChargedSword(4).Stacks, Math.Round(s.ChargedSword(4).Until, 3)));
        Assert.Equal(0, s.ChargedSword(until + 6.01).Stacks);
        Assert.Equal((0, 0), ((int, int))WornStats.Call(s, "SwordPhysical", until + 6.01)!);
    }

    // The damage is in the weapon hit of an attack with a sword, and in no attack with another weapon.
    [Theory]
    [Trait("Confirms", Winds)]
    [InlineData(1, 1.0)]
    [InlineData(20, 3.0)]
    public void Slicing_Winds_adds_physical_damage_to_sword_attacks(int level, double mean)
    {
        if (!Ready) return;
        double Hit(int charges) => Mean(Winded(level, charges, Still(203, 200)), Slot(), Wave);
        Assert.Equal(3 * mean * Share(Wave, level), Hit(3) - Hit(0), 0.02);
        var s = Winded(level, 3, Still(203, 200));
        s.Arrange("wear", 2, Axe);
        Assert.Equal((0, 0), ((int, int))WornStats.Call(s, "SwordPhysical", 2.0)!);
    }

    // A band 36.8 cells long (its radius of 40, 10 / 10.87 a cell; these enemies have no size) and 39 wide (|sin 75| x 275 / 10.87, and 15) towards
    // the aim, a quarter to two thirds of the weapon's damage.
    [Theory]
    [Trait("Confirms", Winds)]
    [Trait("Confirms", Wave)]
    [InlineData(1, 0.25)]
    [InlineData(20, 0.66)]
    public void Slicing_Winds_sends_a_wave_with_each_sword_attack(int level, double share)
    {
        if (!Ready) return;
        Poe2Monster[] field = [Still(203, 200), Still(236, 200), Still(238, 200), Still(220, 217), Still(220, 228), Still(182, 200)];
        var s = Winded(level, 1, field);
        s.BonusPlayerStats["accuracy_rating"] = 1_000_000;      // no attack misses, whatever the distance
        Assert.All(field.Select((_, i) => Lost(s, i)), x => Assert.Equal(0, x));
        Use(s, 2, 5, 3, slot: 1, target: 0);
        Assert.Equal([true, true, false, true, false, false], Enumerable.Range(0, field.Length).Select(i => Lost(s, i) > 0));
        var without = Winded(level, 0, field);
        Use(without, 2, 5, 3, slot: 1, target: 0);
        Assert.Equal([true, false, false, false, false, false], Enumerable.Range(0, field.Length).Select(i => Lost(without, i) > 0));
        Assert.Equal(share, Share(Wave, level), 4);
        Assert.InRange(Mean(without, Slot(), Wave), WeaponMean(Sword) * share - 0.02, WeaponMean(Sword) * share + 0.02);
        // Over with the buff.
        var late = Winded(level, 1, field);
        Use(late, 9, 12, 3, slot: 1, target: 0);
        Assert.All(Enumerable.Range(1, field.Length - 1), i => Assert.Equal(0, Lost(late, i)));
    }

    // Each hit of a sword attack applies one Wind Blade while the buff lasts, and the wave one of its own: two on the enemy both strike.
    [Theory]
    [Trait("Confirms", Winds)]
    [Trait("Confirms", Wave)]
    [InlineData(1)]
    [InlineData(20)]
    public void Slicing_Winds_makes_sword_attacks_apply_Wind_Blades(int level)
    {
        if (!Ready) return;
        Poe2Monster[] field = [Still(203, 200), Still(230, 200)];
        int[] Blades(int charges, double at)
        {
            var s = Winded(level, charges, field);
            s.BonusPlayerStats["accuracy_rating"] = 1_000_000;
            var most = new int[field.Length];
            s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 203, 200), at);
            s.Handle(Release, at + 0.05);
            for (double t = at + 0.06; t < at + 2; t += 1 / 60.0)
            {
                _ = s.Tick(t).Count();
                for (int i = 0; i < most.Length; i++) most[i] = Math.Max(most[i], s.MonsterWindBlades(i).Count);
            }
            return most;
        }
        Assert.Equal([2, 1], Blades(1, 2));
        Assert.Equal([0, 0], Blades(0, 2));
        Assert.Equal([0, 0], Blades(1, 9));     // over with the buff
    }

    // The client's picture of its wave waits for the lab.
    [Theory]
    [InlineData("-all", 0)]
    [InlineData("", 1)]
    [InlineData("slicing_winds_wave", 1)]
    public void The_client_gets_Slicing_Winds_wave_only_when_it_is_opened(string open, int waves)
    {
        if (!Ready) return;
        var s = Winded(1, 1, Still(203, 200));
        s.Untried = InstanceSessionPoe2.UntriedFrom(open);
        var sent = s.Handle(PresetWorldPoe2.UseAt(Slot(1), 3, 0), 2).ToList();
        sent.AddRange(s.Handle(Convert.FromHexString("01AC00"), 2.05));
        for (double t = 2.05; t < 3.5; t += 1 / 60.0) sent.AddRange(s.Tick(t));
        string id = InstanceSkillsPoe2.TriggeredActionId.ToString("X4");
        Assert.Equal(waves, sent.Count(m => m.Length > 40 && Convert.ToHexString(m).StartsWith(id)));
    }

    // ---- Shock and Awe ----

    static InstanceSessionPoe2 Awed(int level, bool glory, params Poe2Monster[] monsters)
    {
        var s = Fight(Awe, level, monsters, CharacterClass.Duelist, [Sword], Strike);
        s.BonusPlayerStats["damage_+%"] = 99_900;
        if (glory) s.FillGlory(0.9);
        Use(s, 1, 2, 5);
        return s;
    }

    [Theory]
    [Trait("Confirms", Awe)]
    [InlineData(1, 1, 7)]
    [InlineData(2, 1, 8)]
    [InlineData(3, 1, 10)]
    [InlineData(20, 2, 47)]
    public void Shock_and_Awe_gives_attacks_lightning_damage_for_ten_seconds_and_takes_its_Glory(int level, int least, int most)
    {
        if (!Ready) return;
        Assert.Equal((0, 0), ((int, int))WornStats.Call(Awed(level, false, Still(203, 200)), "AweLightning", 2.0)!);
        var s = Awed(level, true, Still(203, 200));
        Assert.Equal((least, most), ((int, int))WornStats.Call(s, "AweLightning", 2.0)!);
        Assert.InRange(s.ShockAndAweUntil, 11, 12);
        Assert.Contains("fulgurating_strikes", s.BuffsOn(s.PlayerId));
        Assert.Equal((0, 0), ((int, int))WornStats.Call(s, "AweLightning", s.ShockAndAweUntil)!);
        Assert.Equal(0, s.GloryOf(Awe));
        double until = s.ShockAndAweUntil;
        Use(s, 3, 4, 5);                                    // no Glory again
        Assert.Equal(until, s.ShockAndAweUntil);
        // The damage is in the hit: that of the bolt has its share of it.
        double added = Mean(s, Slot(), Bolts) - Mean(Awed(level, false, Still(203, 200)), Slot(), Bolts);
        Assert.Equal((least + most) / 2.0 * Share(Bolts, level), added, 0.02);
    }

    // The bolt strikes whom the attack hit and chains three times, up to 35 cells: the fourth in the row is out of chains, and one that
    // stands 45 cells away out of reach.
    [Theory]
    [Trait("Confirms", Awe)]
    [Trait("Confirms", Bolts)]
    [InlineData(1, 0.30)]
    [InlineData(20, 0.94)]
    public void Shock_and_Awe_fires_a_bolt_that_chains_with_each_melee_hit(int level, double share)
    {
        if (!Ready) return;
        Poe2Monster[] row = [Still(203, 200), Still(203, 233), Still(203, 266), Still(203, 299), Still(203, 332)];
        bool[] Struck(InstanceSessionPoe2 s, int n)
        {
            Use(s, 2, 6, 3, slot: 1, target: 0);
            return [.. Enumerable.Range(0, n).Select(i => Lost(s, i) > 0)];
        }
        Assert.Equal([true, true, true, true, false], Struck(Awed(level, true, row), row.Length));
        Assert.Equal([true, false, false, false, false], Struck(Awed(level, false, row), row.Length));
        Assert.Equal([true, false], Struck(Awed(level, true, Still(203, 200), Still(203, 245)), 2));
        Assert.Equal(share, Share(Bolts, level), 4);
        var alone = Awed(level, false, row);
        Assert.InRange(Mean(alone, Slot(), Bolts), WeaponMean(Sword) * share - 0.02, WeaponMean(Sword) * share + 0.02);
    }

    // Three stored uses, one back every 100 ms.
    [Theory]
    [Trait("Confirms", Bolts)]
    [InlineData(1)]
    [InlineData(20)]
    public void The_bolts_have_three_uses_and_get_one_back_in_a_tenth_of_a_second(int level)
    {
        if (!Ready) return;
        var s = Awed(level, true, Still(203, 200));
        bool Fires(double at) => ((IEnumerable<byte[]>)WornStats.Call(s, "FireChargedBolts", 0, at)!).Any();
        Assert.Equal([true, true, true, false], new[] { Fires(3), Fires(3), Fires(3), Fires(3) });
        Assert.Equal([false, true, false], new[] { Fires(3.09), Fires(3.101), Fires(3.15) });
        Assert.Equal([true, true, true, false], new[] { Fires(4), Fires(4), Fires(4), Fires(4) });
        Assert.False(Fires(s.ShockAndAweUntil));
    }
}
