using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;
using static GameServer.Core.Tests.SkillsMonkWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What 20 % quality changes of the Monk's older gems, measured in a fight.</summary>
public class SkillsMonkQualityPoe2Tests
{
    const string Thunder = "FallingThunderPlayer", Cascade = "GlacialCascadePlayer", Palm = "KillingPalmPlayer", Locus = "FrozenLocusPlayer", Ice = "IceStrikePlayer",
        Frost = "WaveOfFrostPlayer", Siphon = "SiphoningStrikePlayer", Storm = "StormWavePlayer", Gather = "GatheringStormPlayer", Flurry = "TempestFlurryPlayer", Vault = "VaultingImpactPlayer";

    static double Ratio(Func<int, int, double> fight) => Mean(k => fight(k, 20)) / Mean(k => fight(k, 0));

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Falling_Thunders_projectiles_gain_30_more_for_a_Power_Charge(int level)
    {
        if (!Ready) return;
        double per = Data(Thunder, level, 1, "lightning_strike_damage_+%_final_per_power_charge") / 100.0, expected = (1 + per + 0.3) / (1 + per);
        Assert.InRange(Ratio((seed, quality) =>
        {
            var s = Monk([Thunder], level, seed, quality, Still(208, 200), Still(260, 200));
            Charge(s, 1, 0.9);
            return Use(s, 1, 3, target: 0, monsters: 2).First(l => l.Monster == 1).Life;
        }), expected * 0.95, expected * 1.05);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Glacial_Cascade_gains_20_of_its_physical_damage_as_cold(int level)
    {
        if (Ready) Assert.InRange(Ratio((seed, quality) => Use(Monk([Cascade], level, seed, quality, Still(206, 200)), 1, 3, x: 30, monsters: 1)[0].Life), 1.14, 1.26);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Killing_Palm_recovers_4_of_the_mana_on_a_cull_over_four_seconds(int level)
    {
        if (!Ready) return;
        double PerSecond(int quality)
        {
            var s = Monk([Palm], level, 1, quality, Still(204, 200));
            SetLife(s, 0, Many / 100);
            Use(s, 1, 1.9, target: 0, monsters: 1);
            Assert.Equal(0, (int)s.MonsterLife(0));
            var all = (System.Collections.IDictionary)Field(s, "_cullRecovery")!;
            return all.Contains(InstanceCombatPoe2.ManaPool) ? (((double PerSecond, double, double))all[InstanceCombatPoe2.ManaPool]!).PerSecond / Convert.ToDouble(Field(s, "_maximumMana")) : 0;
        }
        Assert.Equal(0, PerSecond(0));
        Assert.Equal(0.01, PerSecond(20), 4);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Frozen_Locus_crystal_bursts_for_20_more_cold_damage(int level)
    {
        if (!Ready) return;
        Assert.InRange(Ratio((seed, quality) =>
        {
            var s = Monk([Locus], level, seed, quality, Still(206, 200));
            Use(s, 1, 3, x: 10);
            int before = (int)s.MonsterLife(0);
            Call(s, "StrikeStanding", ((System.Collections.IEnumerable)Field(s, "_standing")!).Cast<object>().Single(), 100_000, 100_000, 3.0);
            return before - (int)s.MonsterLife(0);
        }), 1.14, 1.26);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ice_Strike_is_faster(int level)
    {
        if (!Ready) return;
        double At(int quality) => Use(Monk([Ice], level, 1, quality, Still(204, 200)), 1, 2.5, target: 0, monsters: 1)[0].At - 1;
        Assert.InRange(At(0) / At(20), 1.08, 1.25);       // 20 % of its base, added to the player's own increases
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Wave_of_Frost_takes_20_off_the_cold_resistance(int level)
    {
        if (!Ready) return;
        var cold = Still(212, 200) with { Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { ["base_cold_damage_resistance_%"] = 50 }) };
        // 80 % of the damage is cold: (0.2 + 0.8 x 0.7) / (0.2 + 0.8 x 0.5).
        Assert.InRange(Ratio((seed, quality) =>
        {
            var s = Monk([Frost], level, seed, quality, cold);
            s.CombatRules = true;
            return Use(s, 1, 3, monsters: 1)[0].Life;
        }), 1.2, 1.34);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Siphoning_Strike_builds_up_more_stun(int level)
    {
        if (!Ready) return;
        double Builds(int seed, int quality)
        {
            var s = Monk([Siphon], level, seed, quality, Still(204, 200, rarity: MonsterRarity.Unique));
            s.StunBar = true;
            int life = Use(s, 1, 1.9, target: 0, monsters: 1)[0].Life;
            return s.MonsterStunShare(0) / life;          // for the damage it dealt
        }

        Assert.InRange(Ratio(Builds), 1.05, 1.35);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Storm_Waves_fissure_is_wider(int level)
    {
        if (!Ready) return;
        int side = (int)InstanceSessionPoe2.AreaCells(Data(Storm, level, 0, "active_skill_base_secondary_area_of_effect_radius") + 10);
        int y = 200 + side;
        Assert.Empty(Use(Monk([Storm], level, 1, 0, Still(220, y)), 1, 3, x: 30, monsters: 1));
        Assert.NotEmpty(Use(Monk([Storm], level, 1, 20, Still(220, y)), 1, 3, x: 30, monsters: 1));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Gathering_Storms_window_is_a_fifth_longer(int level)
    {
        if (!Ready) return;
        double To(int quality)
        {
            var s = Monk([Gather], level, 1, quality);
            s.Handle(PresetWorldPoe2.UseAt(Skill, 100, 0), 1);
            return s.PerfectWindow!.Value.To;
        }
        Assert.Equal(Data(Gather, level, 0, "perfect_strike_timing_window_base_ms") * 0.2 / 1000, To(20) - To(0), 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Tempest_Flurry_reaches_farther_and_Vaulting_Impacts_debuff_takes_more_hits(int level)
    {
        if (!Ready) return;
        double Range(int quality)
        {
            var s = Monk([Flurry], level, 1, quality);
            return AttackPoe2.Of(s.PlayerSkills.First(k => k.Id == Skill))!.Range;
        }
        Assert.Equal(4, Range(20) - Range(0));
        var gem = Gem(Vault);
        Assert.Equal(Data(Vault, level, 1, "broken_stance_hit_limit") + 2, gem.WithQuality(20).Effect.Stat(gem.WithQuality(20).At(level)!.Combat, 1, "broken_stance_hit_limit"));
    }

    [Fact]
    public void Quality_reaches_the_values_of_the_hits()
    {
        if (!Ready) return;
        Assert.Equal(Gem(Siphon).At(20)!.Combat!.Hits[0].Stun + 30, Gem(Siphon).WithQuality(20).At(20)!.Combat!.Hits[0].Stun);
        var gas = Gem("GasArrowPlayer");
        Assert.Equal(gas.At(20)!.Combat!.Hits[0].Radius + 4, gas.WithQuality(20).At(20)!.Combat!.Hits[0].Radius);
    }
}
