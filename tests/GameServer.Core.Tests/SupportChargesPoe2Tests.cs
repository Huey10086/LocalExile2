using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

// The charges that a skill's supports consume with each use, an attack's as well as a spell's, and what they give for them.
public class SupportChargesPoe2Tests : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData("Mace Strike")]
    [InlineData("Ice Nova")]
    public void Ferocity_gives_its_speed_for_a_frenzy_charge_only(string skill)
    {
        if (!HitSupports) return;
        double Seconds(string? support, int charges, out int left)
        {
            var s = Charged(skill, support, ChargeTypePoe2.Frenzy, charges);
            Hit(s, 0.5);
            left = s.Charges(ChargeTypePoe2.Frenzy, 1);
            return (double)Hidden(s, "_attackFreeAt")! - 0.5;
        }
        double plain = Seconds(null, 2, out int kept), without = Seconds("Ferocity", 0, out _), with = Seconds("Ferocity", 2, out int left);
        Assert.Equal((2, 1), (kept, left));
        Assert.Equal(plain, without, 2);
        Assert.Equal(1.4, plain / with, 2);
    }

    [Fact]
    public void Potential_gives_its_critical_chance_for_a_power_charge_only()
    {
        if (!HitSupports) return;
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        double Chance(string? support, int charges, out int left)
        {
            var s = Charged("Mace Strike", support, ChargeTypePoe2.Power, charges);
            Hit(s, 0.5);
            left = s.Charges(ChargeTypePoe2.Power, 1);
            return s.PlayerAttackCriticalChance(skill, 1);
        }
        double plain = Chance(null, 1, out _);
        Assert.Equal(plain, Chance("Potential", 0, out _), 3);
        Assert.Equal(1.4, Chance("Potential", 1, out int left) / plain, 2);
        Assert.Equal(0, left);
    }

    [Fact]
    public void Rally_recovers_life_for_every_endurance_charge()
    {
        if (!HitSupports) return;
        int Life(int charges)
        {
            var s = Charged("Mace Strike", "Rally", ChargeTypePoe2.Endurance, charges);
            WornStats.Set(s, "_playerLife", 1);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), 0.5);
            Assert.Equal(0, s.Charges(ChargeTypePoe2.Endurance, 0.5));
            return (int)Hidden(s, "_playerLife")! * 100 / (int)Hidden(s, "_maximumLife")!;
        }
        Assert.InRange(Life(2) - Life(0), 19, 21);
    }

    [Fact]
    public void Tumult_breaks_armour_for_a_frenzy_charge_only()
    {
        if (!HitSupports) return;
        (double Broken, double Hit) Fight(int charges)
        {
            var s = Armed("Mace Strike", "Tumult", armour: 10_000);
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Frenzy, charges, 0.45);
            double hit = Hit(s, 0.5);
            return (((Dictionary<int, int>)Hidden(s, "_armourBroken")!).GetValueOrDefault(0), hit);
        }
        Assert.Equal(0, Fight(0).Broken);
        var (broken, dealt) = Fight(1);
        Assert.InRange(broken, 3 * dealt * 0.5 - 3, 3 * dealt * 0.5 + 3);   // three times on a normal monster
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(null, 1, 0)]
    [InlineData("Potential", 0, 0)]
    [InlineData("Potential", 1, 0)]
    [InlineData(null, 1, 10)]
    public void A_spells_critical_chance_takes_the_charge_and_the_weakness(string? support, int charges, int weakness)
    {
        if (!HitSupports) return;
        // The highest roll that still is a critical hit.
        double Chance(string? with, int count, int weak)
        {
            for (int roll = 995; roll >= 0; roll -= 5)
            {
                var s = Charged("Ice Nova", with, ChargeTypePoe2.Power, count);
                s.OffenceCalc = true;
                s.CombatRandom = new Middle(roll / 1000.0);
                if (weak > 0) foreach (var _ in s.WeakenToCriticals(0, weak, First, 0.45)) { }
                Hit(s, 0.5);
                if (s.LastSpellCritical) return roll / 10.0;
            }
            return 0;
        }
        double plain = Chance(null, 0, 0);
        Assert.True(plain > 5, $"{plain}");
        Assert.InRange(Chance(support, charges, weakness), plain * (support is not null && charges > 0 ? 1.4 : 1) + weakness - 0.6,
            plain * (support is not null && charges > 0 ? 1.4 : 1) + weakness + 0.9);
    }
}
