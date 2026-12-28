using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Where these classes' skills meet the player's own stats from the tree: Heat with ignite magnitude, skills that never
/// shock with shock chance, the stags with Strike Twice's two shocks.</summary>
public class SkillsEastTogetherPoe2Tests
{
    const string Primal = "PrimalStrikesPlayer", Bolt = "IncendiaryShotPlayer", Ammo = "IncendiaryShotAmmoPlayer";

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Consumed_heat_multiplies_the_players_own_ignite_magnitude(int level)
    {
        if (!Ready || !HasBolts) return;
        int life = Many;
        double Burn(int seed, bool hot, int increase)
        {
            var s = InFight(Ammo, level, seed, Still(212, 200, life));
            s.BonusPlayerStats["base_ignite_effect_+%"] = increase;
            Use(s, 0.1, 4);
            if (hot)
            {
                var heats = PresetWorldPoe2.Gems.Triggered("RapidShotPlayer")!;
                for (int k = 0; k < BoltData(Bolt, level, 0, "consume_X_heat_on_skill_use"); k++) Call(s, "HeatUp", heats, heats.At(level)!.Combat, 3.9);
            }
            Use(s, 4, 4.5, target: 0, monsters: 1);
            return s.MonsterSpellDot(0);
        }
        var probe = InFight(Ammo, level, 1, Still(212, 200));
        Use(probe, 0.1, 4);
        life = 8 * (int)Use(probe, 4, 4.5, target: 0, monsters: 1).Sum(l => l.Life);
        double more = 1 + BoltData(Bolt, level, 0, "ignite_effect_+%_final_if_heat_is_consumed") / 100.0;
        var ignited = Enumerable.Range(1, 40).Where(seed => Burn(seed, false, 0) > 0).Take(3).ToList();
        Assert.NotEmpty(ignited);
        Assert.All(ignited, seed =>
        {
            double plain = Burn(seed, false, 0);
            Assert.Equal(1.6, Burn(seed, false, 60) / plain, 0.03);
            Assert.Equal(1.6 * more, Burn(seed, true, 60) / plain, 0.05);
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Primal_Strikes_first_attack_never_shocks_however_high_the_chance(int level)
    {
        if (!Ready) return;
        bool Shocks(string effect)
        {
            var s = InFight(effect, level, 1, Still(206, 200));
            s.BonusPlayerStats["shock_chance_+%"] = 100_000_000;
            Assert.NotEmpty(Use(s, 1, 1.9, target: 0, monsters: 1));
            return ShockUntil(s, 0) > 1;
        }
        Assert.True(Shocks("StormWavePlayer"));
        Assert.False(Shocks(Primal));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_stags_refresh_both_shocks_of_strike_twice(int level)
    {
        if (!Ready) return;
        var s = InFight(Primal, level, 1, Still(206, 200));
        s.BonusPlayerStats["can_apply_additional_shock"] = 1;
        object a = Call(s, "SpellAilmentOf", 0)!;
        var shocks = (List<InstanceSessionPoe2.ShockCopy>)a.GetType().GetField("Shocks")!.GetValue(a)!;
        shocks.AddRange([new(0.2, 2.5, 8, true), new(0.3, 3.5, 8, true)]);
        Shock(s, 0, 3.5);
        double hit = Use(s, 1, 2.4, target: 0, monsters: 1)[0].At;
        Assert.InRange(ShockUntil(s, 0) - hit, 7.9, 8.1);
        Assert.Equal(2, shocks.Count);
        Assert.All(shocks, x => Assert.InRange(x.Until - hit, 7.9, 8.1));
    }
}
