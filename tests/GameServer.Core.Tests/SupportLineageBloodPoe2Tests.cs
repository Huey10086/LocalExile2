using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Sevira's Malice, Silas' Hunger, Ngamahu's Fire and Khatal's Rejuvenation (InstanceSessionPoe2.LineageBlood.cs, SlamSupports.cs).
public class SupportLineageBloodPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData("Boneshatter", 1)]
    [InlineData("Boneshatter", 20)]
    [InlineData("Frostbolt", 20)]
    public void Seviras_Malice_turns_the_freeze_into_corrupted_blood(string skill, int level)
    {
        if (!HitSupports) return;
        const string Support = "Sevira's Malice";
        (int Lost, double Blood, bool Frozen) Fight(string? with, bool frozen, double held = 0)
        {
            var s = Equipped($"{skill}:{level}", with, [], Still(205, 200, Many));
            if (frozen) SkillsEastWorldPoe2.Freeze(s, 0, 60);
            if (held > 0) WornStats.Call(s, "InflictCorruptedBlood", 0, held);
            UseFirst(s, 1, 2.4);
            return (Many - s.MonsterLife(0), s.MonsterCorruptedBlood(0), s.IsMonsterFrozen(0, 2.4));
        }
        var plain = Fight(null, true);
        var with = Fight(Support, true);
        output.WriteLine($"{skill} {level}: {plain} -> {with}");
        Assert.Equal((0.0, true), (plain.Blood, plain.Frozen));
        Assert.False(with.Frozen);
        Assert.Equal(plain.Lost, with.Lost);
        Assert.Equal(with.Lost * 0.6, with.Blood, 0);
        Assert.Equal(0, Fight(Support, false).Blood);
        // "does not remove Corrupted Blood": without the support the blood held doubles the loss and goes.
        var (without, kept) = (Fight(null, false, 1_000_000), Fight(Support, false, 1_000_000));
        Assert.Equal(2 * kept.Lost, without.Lost);
        Assert.Equal((1_000_000.0 - kept.Lost, 1_000_000.0), (without.Blood, kept.Blood));
        SupportProof.Of(Support, "consume_freeze_on_hit_to_inflict_corrupted_blood_%_damage_dealt", "hits_cannot_consume_corrupted_blood");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Silas_Hunger_boosts_every_strike_for_corrupted_blood(int level)
    {
        if (!HitSupports) return;
        (double[] Lost, double Leech, double[] Blood, InstanceSessionPoe2 S) Of(string? with)
        {
            var s = Armed("Mace Strike", with, gemLevel: level);
            s.SetPools(life: 1);
            List<double> lost = [], blood = [];
            double leech = 0;
            for (int k = 0; k < 7; k++)
            {
                double before = s.MonsterLife(0), at = 1 + k * 1.5;
                Strike(s, at, at + 1.45, _ => { if (k == 0 && leech == 0) leech = s.LeechLeft.Life; return false; });
                lost.Add(before - s.MonsterLife(0));
                blood.Add(s.PlayerCorruptedBlood);
            }
            return ([.. lost], leech, [.. blood], s);
        }
        var (plain, with) = (Of(null), Of("Silas' Hunger"));
        int life = Maximum(with.S, "_maximumLife");
        output.WriteLine($"{level}: {string.Join(",", plain.Lost)} -> {string.Join(",", with.Lost)}; of {life}: {string.Join(",", with.Blood)}");
        for (int k = 0; k < 7; k++) Assert.Equal(1.3, with.Lost[k] / plain.Lost[k], level == 1 ? 1 : 2);
        double share = Poe2CombatRules.LeechDamage((int)with.Lost[0]) * 0.3;
        Assert.InRange(with.Leech, share * 0.9, share * 1.02);
        Assert.All(plain.Blood, b => Assert.Equal(0, b));
        // 10 % of the maximum life a hit, at most half of it.
        for (int k = 0; k < 7; k++) Assert.Equal(Math.Min(0.5, 0.1 * (k + 1)) * life, with.Blood[k], 0);
        SupportProof.Of("Silas' Hunger", "your_strikes_are_vampirically_boosted", "gain_corrupted_blood_%_maximum_life_on_hit");
    }

    // "causes additional Life Loss when taking damage", and "Excess Life Recovery will harmlessly remove" it.
    [Fact]
    public void Corrupted_blood_on_the_player_doubles_the_life_lost()
    {
        if (!HitSupports) return;
        (int Lost, double Left) Taken(double blood)
        {
            var s = Equipped("Boneshatter", null, [], Still(205, 200, Many));
            s.BonusPlayerStats["life_regeneration_rate_+%"] = -1000;
            s.Tick(0.6);
            s.SetPools(life: Maximum(s, "_maximumLife"));
            if (blood > 0) WornStats.Call(s, "InflictPlayerBlood", blood);
            int before = s.PlayerLife;
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(100, 100, 1000, 7, 21391, 26777), 1.0, 0, false)!).Count();
            return (before - s.PlayerLife, s.PlayerCorruptedBlood);
        }
        var plain = Taken(0);
        Assert.True(plain.Lost > 10);
        Assert.Equal((2 * plain.Lost, 0.0), Taken(plain.Lost));
        Assert.Equal((2 * plain.Lost, 20.0), Taken(plain.Lost + 20));
        Assert.Equal((plain.Lost + 5, 0.0), Taken(5));       // "the excess is not doubled"
        var well = Equipped("Boneshatter", null, [], Still(205, 200, Many));
        well.BonusPlayerStats["life_regeneration_rate_+%"] = -1000;
        well.Tick(0.6);
        int full = Maximum(well, "_maximumLife");
        well.SetPools(life: full - 10);
        WornStats.Call(well, "InflictPlayerBlood", 50.0);
        _ = WornStats.Call(well, "RecoverPlayer", InstanceCombatPoe2.LifePool, 30.0);
        Assert.Equal((full, 30.0), (well.PlayerLife, well.PlayerCorruptedBlood));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Ngamahus_Fire_spends_an_endurance_charge_for_an_ancestral_boost(int level)
    {
        if (!HitSupports) return;
        (List<double> Lost, List<int> Charges) Of(string? support, int charges)
        {
            var s = Armed("Fireball", support, Many, gemLevel: level);
            if (charges > 0) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "GainChargesNow", ChargeTypePoe2.Endurance, charges, 0.6)!).Count();
            List<double> lost = [];
            List<int> left = [];
            foreach (double at in new[] { 1.0, 3.6 })
            {
                double before = s.MonsterLife(0);
                Strike(s, at, at + 2.5);
                lost.Add(before - s.MonsterLife(0));
                left.Add(s.Charges(ChargeTypePoe2.Endurance, at + 2.5));
            }
            return (lost, left);
        }
        var plain = Of(null, 1);
        var with = Of("Ngamahu's Fire", 1);
        output.WriteLine($"{level}: {string.Join(",", plain.Lost)} -> {string.Join(",", with.Lost)}");
        Assert.Equal([1, 1], plain.Charges);
        Assert.Equal([0, 0], with.Charges);
        Assert.Equal(1.3, with.Lost[0] / plain.Lost[0], level == 1 ? 1 : 2);
        Assert.Equal(1, with.Lost[1] / plain.Lost[1], 3);        // no charge, no boost
        // "25% increased area of effect": the farthest cell the burst reaches beside the one it strikes.
        bool Reaches(string? support, double cells)
        {
            var s = Armed("Fireball", support, Many, gemLevel: level, others: [(205, 200 + (int)cells)]);
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "GainChargesNow", ChargeTypePoe2.Endurance, 1, 0.6)!).Count();
            double before = s.MonsterLife(1);
            Strike(s, 1, 3.5);
            return s.MonsterLife(1) < before;
        }
        int Farthest(string? support) => Enumerable.Range(4, 60).TakeWhile(c => Reaches(support, c)).DefaultIfEmpty(3).Last();
        double radius = InstanceSessionPoe2.AreaCells(GemNamed("Fireball").At(level)!.Combat!.Stat("active_skill_base_area_of_effect_radius"));
        Assert.InRange(Farthest("Ngamahu's Fire") - Farthest(null), (int)(radius * (Math.Sqrt(1.25) - 1)), (int)(radius * (Math.Sqrt(1.25) - 1)) + 1);
        SupportProof.Of("Ngamahu's Fire", "spells_consume_x_endurance_charges_to_become_ancestrally_boosted");
    }

    [Fact]
    public void Khatals_Rejuvenation_quickens_cooldowns_for_each_remnant()
    {
        if (!HitSupports) return;
        const string Support = "Khatal's Rejuvenation";
        int Recovery(InstanceSessionPoe2 s) => (int)WornStats.Call(s, "PlayerCooldownRecovery")!;
        int[] Of(string? with)
        {
            var s = Remnant(with, 1);
            List<int> seen = [Recovery(s)];
            for (double t = 1; t < 1.2; t += Frame) s.Tick(t);
            seen.Add(Recovery(s));                               // one collected
            for (int k = 0; k < 11; k++)
            {
                WornStats.Call(s, "LeaveLifeRemnant", 0, 5.0 + k * 0.1);
                for (double t = 5 + k * 0.1; t < 5.1 + k * 0.1; t += Frame) s.Tick(t);
            }
            seen.Add(Recovery(s));                               // more than there may be
            s.Tick(14.5);
            seen.Add(Recovery(s));
            s.Tick(16.6);
            seen.Add(Recovery(s));                               // each ten seconds after its own remnant
            return [.. seen];
        }
        Assert.Equal([0, 0, 0, 0, 0], Of(null));
        var with = Of(Support);
        output.WriteLine(string.Join(",", with));
        Assert.Equal([0, 5, 40, 40, 0], with);
        SupportProof.Of(Support, "support_lineage_remnants_grant_cdr_buff_on_collection");
    }

    [Fact]
    public void Lineage_blood_supports_by_their_types()
    {
        if (!HitSupports) return;
        foreach (var (support, takes, refuses) in new[] { ("Sevira's Malice", "Frostbolt", "Enfeeble"), ("Silas' Hunger", "Mace Strike", "Leap Slam"),
            ("Ngamahu's Fire", "Fireball", "Frostbolt"), ("Khatal's Rejuvenation", "Life Remnants", "Boneshatter") })
            Assert.Equal((support, true, false), (support, Supports(takes, support), Supports(refuses, support)));
    }
}
