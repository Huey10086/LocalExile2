using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class TargetedSupportEffectsPoe2Tests : SkillSurveyKitPoe2
{
    [Fact]
    public void Shock_Conduction_II_guarantees_shock_only_while_Drenched()
    {
        if (!HitSupports) return;
        bool Shocked(string support, double until)
        {
            var s = WithMana(Leveled("Lightning Bolt", support, 1, Still(205, 200, Many)));
            Put(s, "_random", new Middle(0.99));
            s.DrenchForTest(0, until, 50, 50);
            Assert.True(Lost(s, 0.5, 1.5) > 0);
            return s.MonsterShockFactor(0, 1.9) > 1;
        }
        Assert.False(Shocked("Shock Conduction I", 4));
        Assert.False(Shocked("Shock Conduction II", 0.4));
        Assert.True(Shocked("Shock Conduction II", 4));
        SupportProof.Of("Shock Conduction II", "always_shock_wet_enemies");
    }

    [Fact]
    public void Leverage_increases_critical_chance_until_the_target_thaws()
    {
        if (!HitSupports) return;
        var s = Equipped("Lightning Arrow", "Leverage", []);
        double Chance(double now) =>
            (double)Of(WornStats.Call(s, "PlayerAttackRoll", 0, First, (200, 200), now, 1000, false, false, true)!, "CriticalChance");
        double plain = Chance(0.5);
        Assert.True(plain > 0);
        s.FreezeMonster(0, 2);
        Assert.True(s.IsMonsterFrozen(0, 1));
        Assert.Equal(plain * 1.5, Chance(1), 6);
        Assert.Equal(plain, Chance(3), 6);
        SupportProof.Of("Leverage", "critical_strike_chance_+%_vs_immobilised_enemies");
    }

    [Theory]
    [InlineData(40)]
    [InlineData(-30)]
    public void Fire_Penetration_II_ignores_resistance_only_on_the_supported_fire_hit(int resistance)
    {
        if (!HitSupports) return;
        var target = Still(205, 200, Many) with
        {
            Rolled = new(MonsterRarity.Magic, [], [], new Dictionary<string, int>
            {
                ["base_fire_damage_resistance_%"] = resistance, ["base_cold_damage_resistance_%"] = resistance,
            }),
        };
        var s = Equipped("Fireball", "Fire Penetration II", [], target);
        double Taken(Poe2DamageType type, bool player, uint skill) =>
            (double)WornStats.Call(s, "RulesTaken", 0, type, 1d, player, skill)!;
        double normal = 1 - resistance / 100.0;
        Assert.Equal(normal, Taken(Poe2DamageType.Fire, true, 0), 6);
        Assert.Equal(1, Taken(Poe2DamageType.Fire, true, First), 6);
        Assert.Equal(normal, Taken(Poe2DamageType.Cold, true, First), 6);
        Assert.Equal(normal, Taken(Poe2DamageType.Fire, false, First), 6);
        SupportProof.Of("Fire Penetration II", "hits_ignore_enemy_fire_resistance");
    }

    [Theory]
    [InlineData("Admixture")]
    [InlineData("Poison III")]
    public void Ailment_supports_use_the_previous_hit_and_do_not_leak_across_targets(string support)
    {
        if (!HitSupports) return;
        var s = Equipped("Mace Strike", support, [], Still(205, 200, Many), Still(204, 200, Many));
        var mods = s.GemModifiers(First);
        void Apply(int target, double now)
        {
            Func<string, int> stat = _ => 0;
            Func<string, bool> flag = id => id is "global_poison_on_hit" or "global_bleed_on_hit";
            WornStats.Call(s, "ApplyPoisonAndBleeding", First, stat, flag, mods, target, 100d, 0d, true, now);
        }
        double Rate(int i, string prefix) => ((System.Collections.IEnumerable)Hidden(s, "_spellDots")!).Cast<object>()
            .Where(d => (int)Of(d, "Monster") == i && ((string)Of(d, "Key")).StartsWith(prefix))
            .Max(d => (double)Of(d, "PerSecond"));
        Apply(0, 0.5);
        var poison = Rate(0, "poison");
        var bleed = Rate(0, "bleeding");
        Assert.True(poison > 0 && bleed > 0);
        Apply(0, 1);
        Assert.Equal(poison * 1.2, Rate(0, "poison"), 6);
        Assert.Equal(bleed * (support == "Admixture" ? 1.2 : 1), Rate(0, "bleeding"), 6);
        Apply(1, 1.5);
        Assert.Equal(poison, Rate(1, "poison"), 6);
        Assert.Equal(bleed, Rate(1, "bleeding"), 6);
        SupportProof.Of(support, "mixed_maladies_poison_effect_+%_final_vs_bleeding");
        if (support == "Admixture") SupportProof.Of(support, "mixed_maladies_bleed_effect_+%_final_vs_poisoned");
    }
}
