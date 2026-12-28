using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the timeless jewels' own passives do: tribute, Heroic Tragedy's keystones, Sacrifice of Blood.</summary>
public class AbyssalKeystonesPoe2Tests
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static (InstanceSessionPoe2 S, double At) Fresh(params (string, int)[] stats) => Bench.Enter(Bench.Plain, Stats(stats));
    static object? Call(InstanceSessionPoe2 s, string name, params object?[] args) => WornStats.Call(s, name, args);
    static Poe2CharacterStats.Sheet Sheet(params (string, int)[] stats) =>
        Poe2CharacterStats.For(Poe2Classes.Rows[1], 20, stats.Select(s => (s.Item1, 0u, s.Item2)));

    [Theory]
    [InlineData("evasion_rating_+%_per_10_tribute", 2, 39, "evasion_rating_+%", 6)]              // whole tens
    [InlineData("evasion_rating_+%_per_10_tribute", 2, 9, "evasion_rating_+%", 0)]
    [InlineData("energy_shield_recharge_rate_+%_per_25_tribute", -2, 50, "energy_shield_recharge_rate_+%", -4)]
    [InlineData("maximum_life_+%_if_you_have_at_least_100_tribute", 5, 99, "maximum_life_+%", 0)]
    [InlineData("maximum_life_+%_if_you_have_at_least_100_tribute", 5, 100, "maximum_life_+%", 5)]
    [InlineData("curse_duration_+%_if_you_have_at_least_100_tribute", 50, 130, "base_curse_duration_+%", 50)]
    [InlineData("maximum_power_charges_+_if_you_have_at_least_100_tribute", 1, 100, "max_power_charges", 1)]
    public void Stats_count_by_the_tribute(string stat, int value, int tribute, string plain, int more)
    {
        var bag = Stats((stat, value), ("base_tribute", tribute), (plain, 7));
        Poe2Tribute.Apply(bag);
        Assert.Equal(7 + more, bag[plain]);
    }

    [Fact]
    public void Tribute_has_its_own_increases_and_no_line_counts_twice()
    {
        var bag = Stats(("base_tribute", 50), ("tribute_+%", 20), ("attack_damage_+%_per_10_tribute", 8));
        Poe2Tribute.Apply(bag);
        Assert.Equal(48, bag["attack_damage_+%"]);
        // The sheet, the flask slots and the conditions of the client's calculators read these under their own names.
        foreach (string id in new[] { "light_radius_+%_per_10_tribute", "accuracy_rating_+%_per_10_tribute", "spirit_+%_if_you_have_at_least_100_tribute" }) Assert.Null(Poe2Tribute.Of(id));
    }

    [Fact]
    public void Tribute_reaches_the_sheet_and_the_combat_stats()
    {
        if (Off) return;
        (string, int)[] own = [("base_maximum_energy_shield", 1000), ("maximum_energy_shield_+%_per_10_tribute", 4), ("base_strength_per_25_tribute", 2)];
        var (without, with) = (Sheet(own), Sheet([.. own, ("base_tribute", 35)]));
        Assert.Equal(1000, without.MaximumEnergyShield);
        Assert.Equal((1120, without.Strength + 2), (with.MaximumEnergyShield, with.Strength));
        var (s, _) = Fresh(("base_tribute", 35), ("evasion_rating_+%_per_10_tribute", 2));
        Assert.Equal(6, s.PassiveStatBag()["evasion_rating_+%"]);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(41)]
    public void Heroic_Tragedys_keystones_change_what_an_attribute_gives(int more)
    {
        if (Off) return;
        (string, int)[] own = [("base_maximum_energy_shield", 1000), ("base_strength", more), ("base_dexterity", more), ("base_intelligence", more)];
        var plain = Sheet(own);
        var strength = Sheet([.. own, (Poe2PassiveStats.AlternateStrength, 1)]);
        Assert.Equal(plain.MaximumLife - 2 * plain.Strength, strength.MaximumLife);
        Assert.Equal(1000 + plain.Strength / 2 * 10, strength.MaximumEnergyShield);
        var intelligence = Sheet([.. own, (Poe2PassiveStats.AlternateIntelligence, 1)]);
        Assert.Equal((plain.MaximumMana - 2 * plain.Intelligence, plain.MaximumLife), (intelligence.MaximumMana, intelligence.MaximumLife));

        (int Armour, int Evasion, double Accuracy) Of(params (string, int)[] stats)
        {
            var (s, t) = Fresh([.. own, .. stats]);
            var bag = s.PassiveStatBag();
            return (bag.GetValueOrDefault("physical_damage_reduction_rating_+%"), bag.GetValueOrDefault("evasion_rating_+%"), Poe2PassiveStats.SheetOf(bag).AccuracyPerDexterity);
        }
        var (world, _) = Fresh(own);
        var sheet = (Poe2CharacterStats.Sheet)Call(world, "CurrentSheet")!;
        var before = Of();
        Assert.Equal((before.Armour + sheet.Dexterity / 2, before.Evasion, 0), Of((Poe2PassiveStats.AlternateDexterity, 1)));
        Assert.Equal((before.Armour, before.Evasion + sheet.Intelligence / 2, before.Accuracy), Of((Poe2PassiveStats.AlternateIntelligence, 1)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Sacrifice_of_Blood_costs_a_fifth_more_life_and_gives_it_back_by_regeneration(int level)
    {
        if (Off) return;
        (InstanceSessionPoe2 S, int Paid) Pay(bool keystone)
        {
            var s = East.InFight(["VaultingImpactPlayer", "FireballPlayer"], level, 1);
            s.BonusPlayerStats["base_skill_cost_life_instead_of_mana_%"] = 100;
            if (keystone) s.BonusPlayerStats[Poe2PassiveStats.TecrodsBrutality] = 1;
            WornStats.Set(s, "_maximumLife", 5000);
            WornStats.Set(s, "_playerLife", 4000);
            Assert.True((bool)Call(s, "SpendPools", InstanceGemsPoe2.GemSkillId(1), null)!);
            return (s, 4000 - s.PlayerLife);
        }
        int own = Pay(false).Paid;
        var (world, paid) = Pay(true);
        Assert.True(own > 0);
        Assert.Equal((int)Math.Round(own * 1.2, MidpointRounding.AwayFromZero), paid);
        double at = (double)WornStats.Get(world, "observationTime")!;
        int Regeneration(double t) => (int)Call(world, "SpentLifeRegeneration", world.PassiveStatBag(), t)!;
        Call(world, "SpentLife", 160, at);
        Assert.Equal((paid + 160) / 16 * 60, Regeneration(at + 3.9));
        Assert.Equal(0, Regeneration(at + 4));
    }
}
