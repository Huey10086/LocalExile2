using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The waves of blood and the Sand Disks that Perforate and Cyclone make from Blood and Sand Stance (build 27491293).</summary>
public class BloodSlashesPoe2Tests
{
    const string Perforate = "PerforatePlayer", Cyclone = "CyclonePlayer", Blood = "ChannelledBloodiedBladePlayer", Sand = "ChannelledSandScourPlayer";

    // In the stance of a gem by a Frenzy Charge, at 4 s.
    static InstanceSessionPoe2 InStance(string effect, int level, string stance, params Poe2Monster[] monsters) => InStance(effect, level, stance, null, monsters);
    static InstanceSessionPoe2 InStance(string effect, int level, string stance, string[]? wear, Poe2Monster[] monsters)
    {
        var s = Fight(effect, level, monsters, CharacterClass.Duelist, wear, stance);
        s.BonusPlayerStats["damage_+%"] = 99_900;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, 0.9);
        s.AllGlides = false;     // the set-up's own clip would carry him away from the scene
        Use(s, 1, 4, 10, hold: 9, slot: 1);
        s.AllGlides = true;
        Assert.Equal(stance == Blood ? "blood_stance" : "sand_stance", s.StanceBuff(4));
        return s;
    }

    static double Weapon(string effect) => WeaponMean(Blade(effect));

    // The first loss of a monster from 4 s on, a thousandth of it; 0 without one.
    static double FirstLoss(InstanceSessionPoe2 s, int i, double until)
    {
        double life = s.MonsterLife(i);
        for (double t = 4 + 1 / 60.0; t < until; t += 1 / 60.0)
        {
            _ = s.Tick(t).Count();
            if (s.MonsterLife(i) < life) return (life - s.MonsterLife(i)) / 1000;
        }
        return 0;
    }

    static double Drilled(int level, string stance, int dx, int dy)
    {
        var s = InStance(Perforate, level, stance, Still(245, 200), Still(245 + dx, 200 + dy));
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 4);
        s.Handle(Release, 4.02);
        return FirstLoss(s, 1, 8);
    }

    // Beside the drill's way, 14 cells from the target it hits: only a wave of the nova comes there.
    [Theory]
    [Trait("Confirms", Perforate)]
    [InlineData(1, 0.85)]
    [InlineData(20, 2.65)]
    public void The_drill_makes_a_Blood_Nova_from_Blood_Stance(int level, double share)
    {
        if (!Ready) return;
        double loss = Drilled(level, Blood, 3, 14);
        Assert.InRange(loss, Weapon(Perforate) * share * 0.6, Weapon(Perforate) * share * 1.5);
        Assert.Equal(0, Drilled(level, Blood, 3, 28));
    }

    // 35 degrees off the drill's way.
    [Theory]
    [Trait("Confirms", Perforate)]
    [InlineData(1, 0.50)]
    [InlineData(20, 1.56)]
    public void The_drill_makes_two_Sand_Disks_from_Sand_Stance(int level, double share)
    {
        if (!Ready) return;
        double loss = Drilled(level, Sand, 13, 10);
        Assert.InRange(loss, Weapon(Perforate) * share * 0.6, Weapon(Perforate) * share * 1.5);
        Assert.Equal(0, Drilled(level, Sand, -10, 16));      // behind the target, beside the drill's way
    }

    // Out of the spin's own reach, in the waves': one in 620 ms at the weapon's plain speed, one way after another.
    [Theory]
    [Trait("Confirms", Cyclone)]
    [InlineData(1, 0.70)]
    [InlineData(20, 2.18)]
    public void Cyclone_sends_waves_from_Blood_Stance(int level, double share)
    {
        if (!Ready) return;
        double Struck(string stance)
        {
            var s = InStance(Cyclone, level, stance, Still(231, 200));
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 4);
            return FirstLoss(s, 0, 9);
        }
        Assert.InRange(Struck(Blood), Weapon(Cyclone) * share * 0.6, Weapon(Cyclone) * share * 1.5);
    }

    // Their set has the main one's "both weapons hit": two swords strike twice as hard as one two-handed one, for what each deals.
    [Theory]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", Cyclone)]
    [InlineData(1)]
    [InlineData(20)]
    public void Cyclones_waves_hit_with_both_weapons(int level)
    {
        if (!Ready) return;
        string sword = Base(Gem(Cyclone).Weapons![0]);
        double Mean(params string[] wear)
        {
            double sum = 0;
            try
            {
                for (Seed = 1; Seed <= 30; Seed++)
                {
                    var s = InStance(Cyclone, level, Blood, wear, [Still(231, 200)]);
                    s.BonusPlayerStats["global_always_hit"] = 1;
                    s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 4);
                    sum += FirstLoss(s, 0, 9);
                }
            }
            finally { Seed = 0; }
            return sum;
        }
        string great = Blade(Cyclone);
        double one = Mean(great) / WeaponMean(great), two = Mean(sword, sword) / WeaponMean(sword);
        Assert.InRange(two / one, 1.8, 2.2);
    }

    [Fact]
    public void A_wave_is_fast_at_first()
    {
        Assert.Equal(0, InstanceSessionPoe2.BloodWaveWay(0));
        Assert.Equal(0.875, InstanceSessionPoe2.BloodWaveWay(0.25), 6);
        Assert.Equal(1, InstanceSessionPoe2.BloodWaveWay(0.5), 6);
    }
}
