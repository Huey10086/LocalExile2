using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Four damage stats that both the skill's code and the client's calculators (Poe2OffenceConditions100) know, each measured by
/// its amount: it counts exactly once. The two fights compared have the same rolls.</summary>
public class SkillsEastOncePoe2Tests
{
    const string Thunder = "FallingThunderPlayer";

    // The strike's hit and one projectile's hit on a monster 60 cells on, with so many Power Charges.
    static (double Strike, double Projectile) Thunders(int level, int charges)
    {
        double Of(int monster) => Mean(seed =>
        {
            var s = InFight(Thunder, level, seed, Still(208, 200), Still(260, 200));
            s.GainCharges(ChargeTypePoe2.Power, charges, 0.9);
            return Use(s, 1, 3, target: 0, monsters: 2).First(l => l.Monster == monster).Life;
        });
        return (Of(0), Of(1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Once_lightning_strike_damage_final_per_power_charge(int level)
    {
        if (!Ready) return;
        double per = Data(Thunder, level, 1, "lightning_strike_damage_+%_final_per_power_charge") / 100.0;
        Assert.True(per > 0);
        double expected = (1 + 3 * per) / (1 + per);
        Assert.InRange(Thunders(level, 3).Projectile / Thunders(level, 1).Projectile, expected * 0.95, expected * 1.05);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Once_lightning_strike_damage_final_when_charged(int level)
    {
        if (!Ready) return;
        double charged = Data(Thunder, level, 1, "lightning_strike_damage_+%_final_when_charged") / 100.0,
            per = Data(Thunder, level, 1, "lightning_strike_damage_+%_final_per_power_charge") / 100.0;
        Assert.True(charged > 0);
        // No projectile flies without a charge, so the hit is held against the strike's, which has the same share of the weapon (the projectiles' set has none of its own).
        var (strike, projectile) = Thunders(level, 1);
        double expected = (1 + charged) * (1 + per);
        Assert.InRange(projectile / strike, expected * 0.9, expected * 1.1);
    }

    static void Heat(InstanceSessionPoe2 s, int level, int stacks)
    {
        var bolt = PresetWorldPoe2.Gems.Triggered("RapidShotPlayer")!;
        for (int k = 0; k < stacks; k++) Call(s, "HeatUp", bolt, bolt.At(level)!.Combat, 3.9);
        Assert.Equal(stacks, s.Heat(4));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Once_all_damage_as_fire_if_heat_is_consumed(int level)
    {
        if (!Ready || !HasBolts) return;
        const string grenade = "ExplosiveGrenadePlayer";
        double Blast(int seed, bool hot)
        {
            var s = InFight(grenade, level, seed, Still(225, 200));
            if (hot) Heat(s, level, Data(grenade, level, 0, "consume_X_heat_on_skill_use"));
            return Use(s, 4, 9, x: 25, monsters: 1).Max(l => l.Life);
        }
        double share = Data(grenade, level, 0, "active_skill_all_damage_%_as_fire_if_heat_is_consumed") / 100.0;
        Assert.True(share > 0);
        for (int seed = 1; seed <= 5; seed++) Assert.Equal(1 + share, Blast(seed, true) / Blast(seed, false), 0.03);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Once_ignite_effect_final_if_heat_is_consumed(int level)
    {
        if (!Ready || !HasBolts) return;
        const string bolt = "IncendiaryShotPlayer";
        // The chance to ignite goes by the damage against the monster's life: a life of eight such uses.
        int life = Many;
        double Burn(int seed, bool hot)
        {
            var s = InFight("IncendiaryShotAmmoPlayer", level, seed, Still(212, 200, life));
            Use(s, 0.1, 4);
            if (hot) Heat(s, level, BoltData(bolt, level, 0, "consume_X_heat_on_skill_use"));
            Use(s, 4, 4.5, target: 0, monsters: 1);
            return s.MonsterSpellDot(0);
        }
        {
            var probe = InFight("IncendiaryShotAmmoPlayer", level, 1, Still(212, 200));
            Use(probe, 0.1, 4);
            life = 8 * (int)Use(probe, 4, 4.5, target: 0, monsters: 1).Sum(l => l.Life);
        }
        Assert.True(life > 0);
        double more = BoltData(bolt, level, 0, "ignite_effect_+%_final_if_heat_is_consumed") / 100.0;
        Assert.True(more > 0);
        var ignited = Enumerable.Range(1, 40).Where(seed => Burn(seed, false) > 0).Take(5).ToList();
        Assert.NotEmpty(ignited);
        Assert.All(ignited, seed => Assert.Equal(1 + more, Burn(seed, true) / Burn(seed, false), 0.03));
    }
}
