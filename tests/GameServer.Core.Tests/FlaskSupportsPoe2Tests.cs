using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// Ambrosia, Concoct, Gorge, Corpse Conservation and Shocking Leap (InstanceSessionPoe2.FlaskSupports.cs).
public class FlaskSupportsPoe2Tests : SkillSurveyKitPoe2
{
    static void SetCharges(InstanceSessionPoe2 s, int charges)
    {
        if (s.Flasks.Count == 0) WornStats.Call(s, "InitFlasks", true);
        var bar = (Poe2Inventory)typeof(InstanceSessionPoe2).GetField("_flasks", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;
        foreach (var f in s.Flasks) bar.Replace(f.Id, f.Item with { Charges = charges });
    }

    // The two flasks of a new character hold 60 charges.
    [Theory]
    [InlineData("Mace Strike", "Ambrosia I", 60, 8, 1.16)]
    [InlineData("Mace Strike", "Ambrosia II", 60, 21, 1.21)]
    [InlineData("Mace Strike", "Ambrosia II", 5, 5, 1.05)]
    [InlineData("Mace Strike", "Ambrosia II", 0, 0, 1)]
    [InlineData("Ice Nova", "Ambrosia I", 60, 8, 1.16)]
    [InlineData("Ice Nova", "Ambrosia II", 60, 21, 1.21)]
    [InlineData("Fireball", "Ambrosia I", 60, 8, 1.16)]
    public void Ambrosia_consumes_mana_flask_charges_for_lightning_damage(string skill, string support, int held, int taken, double more)
    {
        if (!HitSupports) return;
        double Blow(string? with)
        {
            var s = Armed(skill, with);
            SetCharges(s, held);
            Assert.Equal(held, Charges(s, Poe2FlaskRules.Kind.Mana));
            Assert.False(double.IsNaN(Strike(s, 0.5, 3, _ => s.MonsterLife(0) < Many)));
            Assert.Equal((held, held - (with is null ? 0 : taken)), (Charges(s, Poe2FlaskRules.Kind.Life), Charges(s, Poe2FlaskRules.Kind.Mana)));
            return Many - s.MonsterLife(0);
        }
        double plain = Blow(null);
        Assert.True(plain > 100, $"{plain}");
        Assert.Equal(more, Blow(support) / plain, 2);
        if (taken > 0) SupportProof.Of(support, "consume_%_of_maximum_mana_flask_charges_on_skill_use", "gain_%_damage_as_lighting_per_mana_flask_charge_consumed");
    }

    [Theory]
    [InlineData("Concoct I", 12, 1.36)]
    [InlineData("Concoct II", 0, 0)]
    public void Concoct_consumes_life_flask_charges_for_stronger_bleeding(string support, int taken, double more)
    {
        if (!HitSupports) return;
        var stats = GemNamed(support).SupportData!.At(1)!.Stats;
        if (taken == 0) (taken, more) = (60 * stats["consume_%_of_maximum_life_flask_charges_on_skill_use"] / 100, 0);
        if (more == 0) more = 1 + taken * stats["support_concoct_bleed_effect_+%_final_per_life_flask_charge_consumed"] / 100.0;
        Assert.True(taken > 0);
        double Bleeds(string? with)
        {
            var s = Armed("Mace Strike", with);
            SetCharges(s, 60);
            s.BonusPlayerStats["base_chance_to_inflict_bleeding_%"] = 100;
            double hit = Strike(s, 0.5, 3, _ => s.MonsterLife(0) < Many);
            Assert.False(double.IsNaN(hit));
            Assert.Equal((60 - (with is null ? 0 : taken), 60), (Charges(s, Poe2FlaskRules.Kind.Life), Charges(s, Poe2FlaskRules.Kind.Mana)));
            int after = s.MonsterLife(0);
            for (double t = hit; t < hit + 3; t += Frame) s.Tick(t);
            return after - s.MonsterLife(0);
        }
        double plain = Bleeds(null);
        Assert.True(plain > 50, $"{plain}");
        Assert.Equal(more, Bleeds(support) / plain, 1);
        SupportProof.Of(support, "consume_%_of_maximum_life_flask_charges_on_skill_use", "support_concoct_bleed_effect_+%_final_per_life_flask_charge_consumed");
    }

    // One corpse used by the skill: the charges both flasks have after it, and whether it still lies there.
    internal static (int Life, int Mana, bool Lies) Consumes(string skill, string? support, double roll, params (string Stat, int Value)[] worn)
    {
        var s = Equipped(skill, support, [], Still(203, 200, 100), Still(260, 200, Many));
        foreach (var (stat, value) in worn) s.BonusPlayerStats[stat] = value;
        WornStats.Call(s, "DamageMonster", 0, 1_000, 0.45, 0, false, true, false);
        Assert.True((bool)WornStats.Call(s, "UsableCorpse", 0)!);
        SetCharges(s, 20);
        s.ChargeRandom = new Fixed((int)(roll * 100));
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 3, 0), 0.5);
        s.Handle(Release, 0.52);
        for (double t = 0.53; t < 4; t += Frame) s.Tick(t);
        return (Charges(s, Poe2FlaskRules.Kind.Life), Charges(s, Poe2FlaskRules.Kind.Mana), (bool)WornStats.Call(s, "UsableCorpse", 0)!);
    }

    [Theory]
    [InlineData("Detonate Dead")]
    [InlineData("Raise Zombie")]
    [InlineData("Unearth")]
    public void Gorge_and_Corpse_Conservation_change_what_a_consumed_corpse_gives(string skill)
    {
        if (!HitSupports) return;
        Assert.Equal((20, 20, false), Consumes(skill, null, 0));
        Assert.Equal((30, 30, false), Consumes(skill, "Gorge", 0));
        Assert.Equal((20, 20, true), Consumes(skill, "Corpse Conservation", 0.24));
        Assert.Equal((20, 20, false), Consumes(skill, "Corpse Conservation", 0.25));
        SupportProof.Of("Gorge", "gain_X_life_flask_charges_on_using_corpse", "gain_X_mana_flask_charges_on_using_corpse");
        SupportProof.Of("Corpse Conservation", "base_chance_to_not_consume_corpse_%");
    }

    [Fact]
    public void Shocking_Leap_leaves_shocked_ground_at_its_first_critical_hit()
    {
        if (!HitSupports) return;
        List<GroundEffectInfoPoe2> Leap(string? support, bool critical, int area, out double at)
        {
            var s = Armed("Leap Slam", support, others: [(205, 206)]);
            s.GroundEffectsEnabled = true;
            if (area != 0) s.BonusPlayerStats["base_skill_area_of_effect_+%"] = area;
            s.CombatRandom = new Middle(critical ? 0 : 0.999);
            at = Strike(s, 0.5, 4, _ => s.MonsterLife(0) < Many && s.MonsterLife(1) < Many);
            Assert.False(double.IsNaN(at));
            Assert.Equal(critical, s.LastAttackCritical);
            return [.. s.GroundEffectsNow.Where(g => g.Type == "ShockedGround")];
        }
        Assert.Empty(Leap(null, true, 0, out _));
        Assert.Empty(Leap("Shocking Leap", false, 0, out _));
        var ground = Assert.Single(Leap("Shocking Leap", true, 0, out double hit));   // both are struck critically
        Assert.Equal(hit + 4, ground.Ends, 1);
        Assert.Equal(InstanceSessionPoe2.AreaCells(20), ground.RadiusCells, 1);
        Assert.False(ground.Hostile);
        var wide = Assert.Single(Leap("Shocking Leap", true, 100, out _));
        Assert.True(wide.RadiusCells > ground.RadiusCells * 1.3);
        SupportProof.Of("Shocking Leap", "support_shocking_leap_create_shocked_ground_on_leap", "support_shocking_leap_shocked_ground_duration_ms", "support_shocking_leap_shocked_ground_radius");
    }

    // Archmage on with the support: Ice Nova with less mana than it costs, `after` seconds after low mana was reached.
    [Theory]
    [InlineData(null, 0.5, false)]
    [InlineData("Atmospheric Mana", 0.5, true)]
    [InlineData("Atmospheric Mana", 3.8, true)]
    [InlineData("Atmospheric Mana", 4.2, false)]
    public void Atmospheric_Mana_lets_spells_be_cast_without_the_mana(string? support, double after, bool cast)
    {
        if (!HitSupports) return;
        var s = Equipped("Mana Remnants", support, ["Ice Nova"], Still(205, 200, Many));
        s.Arrange("mana", 0.5, "off");
        s.BonusPlayerStats["mana_regeneration_rate_+%"] = -1000;
        s.Tick(0.55);
        s.SetPools(mana: 5);
        for (double t = 0.6; t < 0.6 + after; t += Frame) s.Tick(t);
        Assert.InRange(s.PlayerMana, 0, 10);
        double at = 0.6 + after;
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 5, 0), at);
        s.Handle(Release, at + 0.02);
        for (double t = at + 0.03; t < at + 2; t += Frame) s.Tick(t);
        Assert.Equal(cast, s.MonsterLife(0) < Many);
        if (cast) Assert.InRange(s.PlayerMana, 0, 10);
        if (support is not null) SupportProof.Of(support, "support_atmospheric_mana_spells_usable_without_mana_cost_for_X_ms_on_reaching_low_mana");
    }
}
