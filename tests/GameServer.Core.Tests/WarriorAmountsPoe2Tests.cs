using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Amounts of the Warrior's gems that the fights in the other Warrior tests leave open: two maces, the warcries' counting and
/// reach, the Glory. The numbers are those of the gems' texts.</summary>
public class WarriorAmountsPoe2Tests
{
    static void Near(double expected, double actual, double part = 0.01) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    // "While Dual Wielding, both weapons hit with 30% less damage".
    [Theory]
    [InlineData("RollingSlamPlayer", -30)]
    [InlineData("MoltenForgeFallPlayer", -35)]
    [InlineData("EarthquakePlayer", -30)]
    [InlineData("PerfectStrikePlayer", -30)]
    [InlineData("LeapSlamPlayer", -30)]
    [InlineData("ForgeHammerPlayer", -30)]
    [InlineData("HammerOfTheGodsPlayer", -30)]
    [InlineData("SunderPlayer", -30)]
    [InlineData("StampedePlayer", -30)]
    [InlineData("BoneshatterPlayer", -30)]
    public void With_two_maces_both_hit_for_less(string effect, int less)
    {
        if (!Ready) return;
        foreach (int level in (int[])[1, 20])
        {
            double First(params string[] wear)
            {
                var s = Fight(effect, level, 0, [Still(206, 200)], wear: wear);
                s.FillGlory(1);
                // Perfect Strike let go too late is the strike alone.
                return (effect == "PerfectStrikePlayer" ? Hits(s, 1, 8, 1, target: 0, hold: 4) : effect == "BoneshatterPlayer" ? Hits(s, 1, 8, 1, target: 0)
                    : Hits(s, 1, 8, 1, aim: (6, 0))).First().Life;
            }
            Near(2 * (1 + less / 100.0) * First(Base(5)), First(Base(5), Base(5)));
        }
    }

    [Theory]
    [InlineData("ArmourBreakerPlayer", 30)]
    [InlineData("EarthshatterPlayer", -30)]
    [InlineData("VolcanicFissurePlayer", -30)]
    [InlineData("MoltenBlastPlayer", -15)]
    public void With_two_maces_the_attack_speed_is_the_gems(string effect, int faster)
    {
        if (!Ready) return;
        foreach (int level in (int[])[1, 20])
        {
            double Swing(params string[] wear)
            {
                var s = Fight(effect, level, 0, [Still(206, 200)], wear: wear);
                s.Handle(PresetWorldPoe2.UseAt(Slot(), 6, 0), 1);
                return s.LastPlayerAction!.Value.Seconds;
            }
            Near(Swing(Base(5)) / (1 + faster / 100.0), Swing(Base(5), Base(5)));
        }
    }

    // One attack for every X Power, of at most 50 Power: three uniques are 60.
    [Theory]
    [InlineData("InfernalCryPlayer", 10)]
    [InlineData("SeismicCryPlayer", 10)]
    [InlineData("FortifyingCryPlayer", 5)]
    public void A_warcry_counts_the_power_within_its_radius_up_to_its_limit(string effect, int per)
    {
        if (!Ready) return;
        double edge = InstanceSessionPoe2.AreaCells(40);
        foreach (int level in (int[])[1, 20])
        {
            int Empowered(params int[] distances)
            {
                var s = Fight(effect, level, 0, [.. distances.Select((d, k) => Still(200 + (k % 2 == 0 ? d : -d), 200, rarity: MonsterRarity.Unique))]);
                for (int i = 0; i < distances.Length; i++) Prime(s, i, 1, 0.999);      // Seismic Cry empowers when it stuns heavily
                Hits(s, 1, 3, distances.Length, aim: (1, 0));
                return s.EmpoweredAttacks;
            }
            Assert.Equal(20 / per, Empowered(6));
            Assert.Equal(50 / per, Empowered(6, 6, 9));
            // The radius of 40: the second one stands just within it, then well outside.
            Assert.Equal(40 / per, Empowered(6, (int)edge - 1));
            Assert.Equal(20 / per, Empowered(6, (int)edge + 8));
        }
    }

    // "Requires 20 Glory", "100% of Monster Power as Glory when you Heavy Stun a target": a normal monster has 1.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_hammer_of_the_gods_needs_twenty_heavy_stuns_of_normal_monsters(int level)
    {
        if (!Ready) return;
        var s = Fight("HammerOfTheGodsPlayer", level, 0, [Still(206, 200)]);
        void Stuns(int count, double now) { for (int k = 0; k < count; k++) WornStats.Call(s, "GainGemGlory", InstanceSessionPoe2.GloryPerHeavyStun, 0, now); }
        Stuns(19, 1);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 6, 0), 1.1);
        Assert.Null(s.LastPlayerAction);
        Stuns(1, 1.2);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 6, 0), 1.3);
        Assert.NotNull(s.LastPlayerAction);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_hammer_of_the_gods_hits_whom_another_attack_misses(int level)
    {
        if (!Ready) return;
        int Struck(int slot)
        {
            var s = Fight("HammerOfTheGodsPlayer", level, 0, [Still(206, 200).With(armour: 0, evasion: 1_000_000)], rules: true, others: ("BoneshatterPlayer", 1));
            s.BonusPlayerStats.Remove("global_always_hit");
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);      // of 100 the first roll starts at 50: a chance of 5 % does not reach
            s.FillGlory(1);
            return Hits(s, 1, 8, 1, aim: (6, 0), slot: slot).Count;
        }
        Assert.Equal((1, 0), (Struck(0), Struck(1)));
    }
}
