using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The item stats about Parry, measured on a zombie that strikes a raised buckler and is struck back.</summary>
public class ItemStatParryPoe2Tests
{
    sealed record Parried(InstanceSessionPoe2 S, double At, int Back, double Threshold);

    // A zombie strikes the raised buckler; everything the player rolls is even, nothing is critical.
    static Parried Fight(params (string Stat, int Value)[] stats)
    {
        var s = InFight(["DisengagePlayer", "SparkPlayer"], 1, 1, Attacker(206, 200));
        WearBuckler(s);
        s.StunBar = true;
        s.BonusPlayerStats["global_no_attribute_requirements"] = 1;
        s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 1000;
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
        s.CombatRandom = new ItemWorldPoe2.Always(0.9999);
        Raise(s, 206, 200, 0.5);
        for (double t = 0.5; t < 6; t += 0.01)
        {
            s.Tick(t);
            if (s.MonsterParried(0, t)) return new(s, t, Many - s.MonsterLife(0), s.PlayerStunThreshold(t));
        }
        throw new InvalidOperationException("not parried");
    }

    static double Seconds(params (string, int)[] stats)
    {
        var f = Fight(stats);
        double t = f.At;
        while (f.S.MonsterParried(0, t)) t += 0.01;
        return t - f.At;
    }

    [Fact]
    public void Parry_Damage_and_its_cold_part()
    {
        if (!Ready) return;
        double plain = Fight().Back;
        Assert.InRange(Fight(("parry_damage_+%", 50)).Back / plain, 1.49, 1.51);
        // All of it cold: the zombie's cold resistance instead of its armour, and it freezes.
        Assert.Equal(0, Fight().S.MonsterBars(0).Freeze);
        double Frozen(string stat, int percent) => Fight((stat, percent)).S.MonsterBars(0).Freeze;
        const string Own = "parry_physical_damage_%_to_convert_to_cold", Any = "non_skill_base_physical_damage_%_to_convert_to_cold";
        Assert.True(Frozen(Own, 100) > 0);
        Assert.Equal(Frozen(Any, 100), Frozen(Own, 100), 6);
        Assert.Equal(Frozen(Any, 40), Frozen(Own, 40), 6);
        Assert.True(Frozen(Own, 40) < Frozen(Own, 100));
    }

    [Fact]
    public void The_debuffs_time_is_longer_by_both_stats()
    {
        if (!Ready) return;
        double plain = Seconds();
        Assert.InRange(plain, 1.98, 2.02);
        Assert.InRange(Seconds(("parry_skill_effect_duration_+%", 50)), 2.98, 3.02);
        Assert.InRange(Seconds(("parry_duration_ms_+", 1000)), 2.98, 3.02);
        Assert.InRange(Seconds(("parry_duration_ms_+", 1000), ("parry_skill_effect_duration_+%", 50)), 4.48, 4.52);
    }

    [Fact]
    public void The_debuffs_magnitude_and_what_it_makes_the_monster_take_more_of()
    {
        if (!Ready) return;
        // The debuff's two values: attack damage and spell damage taken.
        static (double Attack, double Spell) More(params (string, int)[] stats)
        {
            var f = Fight(stats);
            var values = ((Dictionary<int, (int Attack, int Spell)>)Field(f.S, "_parriedMore")!)[0];
            return (values.Attack, (double)SkillsEastWorldPoe2.Call(f.S, "ParriedSpellMore", 0, f.At)!);
        }
        Assert.Equal((50, 1.0), More());
        Assert.Equal((75, 1.0), More(("parried_magnitude_+%", 50)));
        Assert.Equal((0, 1.5), More(("parry_applies_spell_damage_debuff_instead", 1)));
        Assert.Equal((0, 1.75), More(("parry_applies_spell_damage_debuff_instead", 1), ("parried_magnitude_+%", 50)));
    }

    // The first hit of a weapon attack or a Spark on the monster just Parried, the parry's own magnitude being the only difference.
    static double Next(bool spell, params (string, int)[] stats)
    {
        var f = Fight(stats);
        double t = f.At + 0.02;
        f.S.Handle(Release, t);
        t = PlayerStatBenchPoe2.Play(f.S, t, t + 0.4);
        int before = f.S.MonsterLife(0);
        var c = f.S.MonsterCell(0, t);
        f.S.Handle(PresetWorldPoe2.UseOn(spell ? InstanceGemsPoe2.GemSkillId(1) : Poe2StartingSkills.WeaponAttackId, f.S.MonsterId(0), c.X, c.Y), t);
        f.S.Handle(Release, t + 0.05);
        for (double end = t + 1.4; t < end && f.S.MonsterLife(0) == before; t += 0.01) f.S.Tick(t);
        Assert.True(f.S.MonsterParried(0, t));
        return before - f.S.MonsterLife(0);
    }

    static readonly byte[] Release = Convert.FromHexString("01AC00");

    [Fact]
    public void An_attack_on_a_Parried_monster_deals_more_by_the_magnitude()
    {
        if (!Ready) return;
        double none = Next(false, ("parry_applies_spell_damage_debuff_instead", 1)), plain = Next(false), greater = Next(false, ("parried_magnitude_+%", 50));
        Assert.True(none > 0);
        Assert.InRange(plain / none, 1.499, 1.501);
        Assert.InRange(greater / none, 1.749, 1.751);
        // A spell: nothing more, or by the magnitude with "more Spell Damage instead". Sparks lit with added damage, for the rounding.
        (string, int) low = ("spell_minimum_added_lightning_damage", 5000), high = ("spell_maximum_added_lightning_damage", 5000), instead = ("parry_applies_spell_damage_debuff_instead", 1);
        double spark = Next(true, low, high);
        Assert.True(spark > 1000);
        Assert.InRange(Next(true, low, high, instead) / spark, 1.499, 1.501);
        Assert.InRange(Next(true, low, high, instead, ("parried_magnitude_+%", 50)) / spark, 1.749, 1.751);
    }

    [Fact]
    public void Parrying_raises_the_stun_threshold_only_while_it_lasts()
    {
        if (!Ready) return;
        var (plain, with) = (Fight(), Fight(("parry_stun_threshold_+%_during_parry", 40)));
        Assert.Equal(plain.Threshold * 1.4, with.Threshold, 0);
        with.S.Handle(Convert.FromHexString("01AC00"), with.At + 0.1);
        for (double t = with.At + 0.1; t < with.At + 2; t += 0.01) with.S.Tick(t);
        Assert.Equal(plain.Threshold, with.S.PlayerStunThreshold(with.At + 2), 0);
    }

    [Fact]
    public void Parrying_weakens_the_monster_to_criticals()
    {
        if (!Ready) return;
        var (plain, with) = (Fight(), Fight(("apply_X_stacks_of_critical_weakness_on_parry", 3)));
        Assert.Equal((0, 3), (plain.S.MonsterCriticalWeakness(0, plain.At), with.S.MonsterCriticalWeakness(0, with.At)));
    }

    [Fact]
    public void Stun_buildup_becomes_freeze_buildup_for_Parry()
    {
        if (!Ready) return;
        (string, int) cold = ("parry_physical_damage_%_to_convert_to_cold", 100), instead = ("parry_modifiers_to_stun_buildup_instead_apply_to_freeze", 1),
            more = ("hit_damage_stun_multiplier_+%", 100), small = ("attack_minimum_added_physical_damage", 10), large = ("attack_maximum_added_physical_damage", 10);
        // Cold builds up no heavy stun: the bar moves by the lightning part.
        (string, int) weak = ("attack_minimum_added_lightning_damage", 10), strong = ("attack_maximum_added_lightning_damage", 10);
        (double Freeze, double Stun) Of(params (string, int)[] stats) => Fight([small, large, weak, strong, cold, .. stats]) is var f ? (f.S.MonsterBars(0).Freeze, f.S.MonsterStunShare(0)) : default;
        var (plain, stunning, moved, both) = (Of(), Of(more), Of(instead), Of(instead, more));
        Assert.Equal(plain.Freeze, stunning.Freeze, 9);
        Assert.InRange(stunning.Stun / plain.Stun, 1.9, 2.1);
        // The skill's own 400 % more goes over, and the player's increase with it.
        Assert.InRange(moved.Freeze / plain.Freeze, 4.99, 5.01);
        Assert.InRange(both.Freeze / plain.Freeze, 9.98, 10.02);
        Assert.Equal(moved.Stun, both.Stun, 9);
        Assert.True(moved.Stun < plain.Stun);
    }

    [Fact]
    public void Freeze_buildup_is_greater_on_a_Parried_monster_alone()
    {
        if (!Ready) return;
        // A spell's cold hit of 5 on the monster, Parried or no more.
        static double Freeze(double later, params (string, int)[] stats)
        {
            var f = Fight(stats);
            IReadOnlyList<(Poe2DamageType, int)> cold = [(Poe2DamageType.Cold, 5)];
            WornStats.Call(f.S, "ApplyHitAilments", Skill, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false), new SkillModifiers(), 0, cold, f.At + later, false);
            return f.S.MonsterBars(0).Freeze;
        }
        const string stat = "freeze_buildup_+%_against_parried_enemy";
        Assert.InRange(Freeze(0, (stat, 60)) / Freeze(0), 1.599, 1.601);
        Assert.Equal(Freeze(2.5), Freeze(2.5, (stat, 60)), 9);
    }
}
