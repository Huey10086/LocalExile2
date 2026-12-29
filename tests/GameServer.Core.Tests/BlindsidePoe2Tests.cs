using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

public class BlindsidePoe2Tests : SkillSurveyKitPoe2
{
    [Fact]
    public void Blindside_checks_the_target_at_each_attack_and_cannot_supply_its_own_blind()
    {
        if (!HitSupports) return;
        var s = Equipped("Lightning Arrow", "Blindside", [], Still(205, 200, Many), Still(204, 200, Many));
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        s.CombatRandom = new Middle(0);
        (double Chance, int Damage) Roll(int target, double at)
        {
            var roll = WornStats.Call(s, "PlayerAttackRoll", target, skill, (200, 200), at, 1000, false, false, true)!;
            Assert.True(s.LastAttackCritical);
            return ((double)roll.GetType().GetProperty("CriticalChance")!.GetValue(roll)!,
                (int)roll.GetType().GetProperty("Damage")!.GetValue(roll)!);
        }

        Assert.Empty(s.BlindMonster(0, 0.5, skill));
        Assert.False(s.MonsterBlinded(0, 0.5));
        var plain = Roll(0, 0.6);
        Assert.NotEmpty(s.BlindMonster(0, 0.7));
        var blinded = Roll(0, 0.8);
        Assert.Equal(plain.Chance * 1.15, blinded.Chance, 6);
        Assert.Equal(1000 + (plain.Damage - 1000) * 1.15, blinded.Damage, 6);
        Assert.Equal(plain, Roll(1, 0.9));
        Assert.False(s.MonsterBlinded(0, 20));
        Assert.Equal(plain, Roll(0, 20));
        SupportProof.Of("Blindside", "cannot_inflict_blind", "support_unseen_critical_strike_chance_+%_final_vs_blinded_enemies",
            "support_unseen_critical_damage_multiplier_+%_final_vs_blinded_enemies");
    }

    [Fact]
    public void Blindside_multiplies_only_the_bonus_of_a_spell_critical()
    {
        if (!HitSupports) return;
        double Damage(bool blind, bool critical)
        {
            var s = Equipped("Ice Nova", "Blindside", []);
            s.OffenceCalc = true;
            s.CombatRandom = new Middle(critical ? 0 : 0.999);
            if (blind) Assert.NotEmpty(s.BlindMonster(0, 0.5));
            double damage = Hit(s, 0.6);
            Assert.Equal(critical, s.LastSpellCritical);
            return damage;
        }
        var normal = Damage(false, false);
        Assert.True(normal > 0);
        Assert.Equal(normal, Damage(true, false));
        double plain = Damage(false, true);
        Assert.True(plain > normal);
        Assert.InRange((Damage(true, true) - normal) / (plain - normal), 1.14, 1.16);
    }
}
