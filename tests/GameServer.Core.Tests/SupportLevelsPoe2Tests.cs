using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The supports whose stats no code read when the lab used every gem in the real client (26 Dec 2026): the levels a support
// adds to its skill, the bolts it loads or keeps, an infusion held, the poisons on the target, a perfectly timed release.
public partial class SkillSurveyPoe2Tests
{
    static int Value(string support, string stat) => GemNamed(support).SupportData!.At(1)!.Stats[stat];

    [Theory]
    [InlineData("Fireball", "Fire Mastery", "supported_fire_skill_gem_level_+")]
    [InlineData("Ice Nova", "Cold Mastery", "supported_cold_skill_gem_level_+")]
    [InlineData("Spark", "Lightning Mastery", "supported_lightning_skill_gem_level_+")]
    [InlineData("Essence Drain", "Chaos Mastery", "supported_chaos_skill_gem_level_+")]
    [InlineData("Rake", "Physical Mastery", "supported_physical_skill_gem_level_+")]
    [InlineData("Spark", "Esh's Prowess", "supported_lightning_skill_gem_level_+")]
    public void A_mastery_adds_its_level_to_the_supported_skill(string skill, string support, string stat)
    {
        if (!HitSupports) return;
        int more = Value(support, stat);
        Assert.True(more > 0);
        var (plain, with) = (Equipped(skill, null, []), Equipped(skill, support, []));
        Assert.Equal((20, 20 + more), (plain.GemLevelInUse(0), with.GemLevelInUse(0)));
        // The record the client gets names the row of that level.
        Assert.Equal((uint)GemNamed(skill).At(20)!.EffectsPerLevelRow, Row(plain));
        Assert.Equal((uint)GemNamed(skill).At(20 + more)!.EffectsPerLevelRow, Row(with));
        if (support != "Esh's Prowess") SupportProof.Of(support, stat);
        static uint Row(InstanceSessionPoe2 s) => ((PlayerObjectPoe2)Hidden(s, "_player")!).Skills!.First(k => k.Id == InstanceGemsPoe2.GemSkillId(0)).EffectsPerLevelRow;
    }

    [Theory]
    [InlineData("Uhtred's Exodus", "supported_active_skill_gem_level_+_if_no_other_supports", 0)]
    [InlineData("Uhtred's Omen", "supported_active_skill_gem_level_+_if_one_other_support", 1)]
    [InlineData("Uhtred's Augury", "supported_active_skill_gem_level_+_if_two_other_supports", 2)]
    public void Uhtreds_supports_count_the_others_modifying_the_skill(string support, string stat, int others)
    {
        if (!HitSupports) return;
        var skill = GemNamed("Fireball");
        // Double Barrel cannot modify a spell and is not one of the "other Supports".
        string[] more = ["Double Barrel I", "Considered Casting", "Hourglass", "Deliberation"];
        for (int n = 0; n < more.Length; n++)
            Assert.Equal(n == others ? Value(support, stat) : 0,
                (int)typeof(InstanceSessionPoe2).GetMethod("SupportedLevels", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                    .Invoke(null, [skill, (IReadOnlyList<(Poe2Gems.Gem Gem, int Level)>)[(GemNamed(support), 1), .. more.Take(n + 1).Select(m => (GemNamed(m), 1))]])!);
        SupportProof.Of(support, stat);
    }

    [Theory]
    [InlineData("Double Barrel I")]
    [InlineData("Double Barrel II")]
    [InlineData("Double Barrel III")]
    [InlineData("Streamlined Rounds")]
    public void A_load_has_the_supports_bolts_too(string support)
    {
        if (!HitSupports) return;
        const string Stat = "support_double_barrel_number_of_crossbow_bolts_+";
        int Load(string? with)
        {
            var s = Equipped("Fragmentation Rounds", with, []);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 15, 0), 0.5);
            for (double t = 0.51; t < 4 && s.LoadedBolts(InstanceGemsPoe2.GemSkillId(0)) == 0; t += Frame) s.Tick(t);   // the load is an action of its own
            Assert.True(s.LoadedBolts(InstanceGemsPoe2.GemSkillId(0)) > 0);
            return s.LoadedBolts(InstanceGemsPoe2.GemSkillId(0));
        }
        Assert.Equal(Load(null) + Value(support, Stat), Load(support));
        SupportProof.Of(support, Stat);
    }

    [Theory]
    [InlineData("Ammo Conservation I")]
    [InlineData("Ammo Conservation II")]
    [InlineData("Measured Ammo Conservation")]
    public void Ammo_Conservation_keeps_its_share_of_the_bolts(string support)
    {
        if (!HitSupports) return;
        const string Stat = "crossbow_attack_%_chance_to_not_consume_ammo";
        const int Shots = 4000;
        int kept = 0;
        var s = Equipped("Fragmentation Rounds", support, []);
        s.ChargeRandom = new Random(1);
        var keeps = typeof(InstanceSessionPoe2).GetMethod("KeepsBolt", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        for (int k = 0; k < Shots; k++) if ((bool)keeps.Invoke(s, [InstanceGemsPoe2.GemSkillId(0), 1.0])!) kept++;
        Assert.InRange(100.0 * kept / Shots, Value(support, Stat) - 4, Value(support, Stat) + 4);
        SupportProof.Of(support, Stat);
    }

    [Theory]
    [InlineData("Infusion Inhibitor", "support_infusion_inhibitor_damage_+%_final_if_you_have_infusion", "Ice Nova", InfusionPoe2.Chaos)]
    [InlineData("Fire Inhibitor", "support_fire_inhibitor_cold_and_lightning_damage_+%_final_if_you_have_a_fire_infusion", "Ice Nova", InfusionPoe2.Fire)]
    [InlineData("Cold Inhibitor", "support_cold_inhibitor_fire_and_lightning_damage_+%_final_if_you_have_a_cold_infusion", "Fireball", InfusionPoe2.Cold)]
    [InlineData("Lightning Inhibitor", "support_lightning_inhibitor_fire_and_cold_damage_+%_final_if_you_have_a_lightning_infusion", "Ice Nova", InfusionPoe2.Lightning)]
    public void An_inhibitor_deals_more_while_its_infusion_is_held(string support, string stat, string skill, InfusionPoe2 infusion)
    {
        if (!HitSupports) return;
        double Fight(string? with, InfusionPoe2? held)
        {
            var s = Equipped(skill, with, []);
            if (held is { } type) _ = s.GainInfusion(type, 1, 0.45).Count();
            return Hit(s, 0.5);
        }
        double plain = Fight(null, null);
        Assert.True(plain > 100, $"{plain}");
        Assert.Equal(1 + Value(support, stat) / 100.0, Fight(support, infusion) / plain, 2);
        Assert.Equal(1, Fight(support, null) / plain, 2);
        if (support != "Infusion Inhibitor") Assert.Equal(1, Fight(support, InfusionPoe2.Chaos) / plain, 2);
        SupportProof.Of(support, stat);
    }

    [Theory]
    [InlineData("Upheaval", "support_additional_fissures_damage_+%_final", "support_additional_fissures_skill_speed_+%_final")]
    [InlineData("Seismic Upheaval", "support_additional_fissures_damage_+%_final", "support_additional_fissures_skill_speed_+%_final")]
    [InlineData("Kaom's Madness", "support_additional_fissures_damage_+%_final", "support_additional_fissures_skill_speed_+%_final")]
    [InlineData("Streamlined Rounds", "support_auto_shotgun_damage_+%_final", "support_auto_shotgun_attack_speed_+%_final")]
    [InlineData("Mobility", "support_mobility_damage_+%_final", null)]
    [InlineData("Sacrificial Offering", "support_ablation_offering_skill_damage_+%_final", null)]
    [InlineData("Deadly Herald", "support_deadly_heralds_damage_+%_final", null)]
    public void The_supports_own_name_is_no_condition(string support, string damage, string? speed)
    {
        if (!HitSupports) return;
        var m = new SkillModifiers();
        foreach (var (stat, value) in GemNamed(support).SupportData!.At(1)!.Stats) SupportsPoe2.ApplyStat(m, stat, value);
        var more = Assert.Single(m.More, x => x.Percent == Value(support, damage));
        Assert.Null(more.Condition);
        if (speed is not null) Assert.Equal(1 + Value(support, speed) / 100.0, m.AttackSpeedMore, 6);
    }

    [Fact]
    public void Bloodthirst_gives_rage_for_a_hit_on_a_bleeding_enemy_alone()
    {
        if (!HitSupports) return;
        double Rage(bool bleeding)
        {
            var s = Equipped("Mace Strike", "Bloodthirst", []);
            if (bleeding) s.BleedMonster(0, 1, 5, 0.45);
            Assert.True(Hit(s, 0.5) > 0);
            return Convert.ToDouble(Hidden(s, "_rage"));
        }
        Assert.Equal(0, Rage(false));
        Assert.InRange(Rage(true), Value("Bloodthirst", "gain_x_rage_on_hit_bleeding_enemy") - 0.5, Value("Bloodthirst", "gain_x_rage_on_hit_bleeding_enemy"));
        SupportProof.Of("Bloodthirst", "gain_x_rage_on_hit_bleeding_enemy");
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(100, 100)]
    public void Arakaalis_Lust_counts_the_poisons_up_to_its_most(int poisons, int counted)
    {
        if (!HitSupports) return;
        const string Each = "support_debilitate_hit_damage_+%_final_per_poison_stack", Most = "support_debilitate_hit_damage_+%_final_max";
        var m = new SkillModifiers();
        foreach (var (stat, value) in GemNamed("Arakaali's Lust").SupportData!.At(1)!.Stats) { SupportsPoe2.ApplyStat(m, stat, value); m.Stats[stat] = value; }
        var s = Equipped("Mace Strike", null, []);
        var add = typeof(InstanceSessionPoe2).GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .First(x => x.Name == "SpellAddDot");
        for (int k = 0; k < poisons; k++)
        {
            object?[] args = [.. add.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : null)];
            (args[0], args[1], args[2], args[3], args[4]) = (0, $"poison:{k}", 1.0, 9.0, 0.5);
            if (args.Length > 5) args[5] = "poison";
            _ = ((IEnumerable<byte[]>)add.Invoke(s, args)!).Count();
        }
        double times = Math.Min(counted, Value("Arakaali's Lust", Most) / (double)Value("Arakaali's Lust", Each));
        Assert.Equal(1 + times * Value("Arakaali's Lust", Each) / 100, m.DamageMultiplier(DamageType.Physical, conditions: s.HitConditionsOn(0, m)), 6);
        if (counted == 100) SupportProof.Of("Arakaali's Lust", Each, Most);
    }

    // No player ACT has the animation the heralds, Blasphemy and Overwhelming Presence ask for: switching them starts no action.
    [Theory]
    [InlineData("Herald of Ash")]
    [InlineData("Herald of Blood")]
    [InlineData("Blasphemy")]
    [InlineData("Overwhelming Presence")]
    [InlineData("Scavenged Plating")]
    public void A_buff_no_clip_plays_is_switched_without_an_action(string gem)
    {
        if (!HitSupports || PresetWorldPoe2.Clips.ClassCount == 0) return;
        var s = Equipped(gem, null, ["Spark"]);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.BonusPlayerStats["base_spirit"] = 200;
        bool Acts(byte slot, double at) => s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(slot), 10, 0), at).Any(m => m.Length > 1 && m[0] == 0x01 && m[1] == 0xC8);
        bool On() => ((System.Collections.IDictionary)Hidden(s, "_activePersistent")!).Contains((byte)0);
        Assert.Equal(!On(), Switched(1));
        Assert.Equal(!On(), Switched(2));
        Assert.True(Acts(1, 3));   // a spell still has its action
        bool Switched(double at) { Assert.False(Acts(0, at)); return On(); }
    }

    [Fact]
    public void Energy_Capacitor_raises_the_most_an_invocation_holds()
    {
        if (!HitSupports) return;
        double Most(string? support)
        {
            var s = Equipped("Barrier Invocation", support, []);
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            typeof(InstanceSessionPoe2).GetMethod("AddEnergy", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(s, [skill, s.SkillStatBag(skill), 1e9, 0, 1.0, null]);
            return s.EnergyOf(skill);
        }
        Assert.True(Most(null) > 0);
        Assert.Equal(Most(null) * (1 + Value("Energy Capacitor", "skill_maximum_energy_+%") / 100.0), Most("Energy Capacitor"), 6);
        SupportProof.Of("Energy Capacitor", "skill_maximum_energy_+%");
    }

    [Theory]
    [InlineData("Rageforged I")]
    [InlineData("Rageforged II")]
    public void Rageforged_spends_its_rage_for_more_damage(string support)
    {
        if (!HitSupports) return;
        const string Cost = "support_rageforged_consumes_X_rage_to_enrage_skill_use", More = "support_rageforged_enraged_damage_+%_final";
        (double Hit, double Left) Fight(string? with, int rage)
        {
            var s = Equipped("Mace Strike", with, []);
            s.ChargeRandom = new Middle(0.999);   // no chance comes true
            s.GainRageNow(rage, 0.49);
            double hit = Hit(s, 0.5);
            return (hit, Convert.ToDouble(Hidden(s, "_rage")));
        }
        int cost = Value(support, Cost);
        var (plain, few, enough) = (Fight(null, cost + 5), Fight(support, cost - 1), Fight(support, cost + 5));
        double spent = Fight(null, 5).Hit;   // Rage gives attack damage: the hit has what the use left of it
        Assert.True(plain.Hit > 100, $"{plain.Hit}");
        Assert.InRange(plain.Left - enough.Left, cost - 0.5, cost + 0.5);
        Assert.Equal(1 + Value(support, More) / 100.0, enough.Hit / spent, 2);
        Assert.InRange(few.Hit / plain.Hit, 0.9, 1.01);   // Rage itself gives attack damage: a little less with less of it
        SupportProof.Of(support, Cost, More);
    }

    [Theory]
    [InlineData("Combo Finisher I", "support_combo_finisher_required_number_of_combo_stacks", "support_combo_finisher_damage_+%_final", false)]
    [InlineData("Combo Finisher II", "support_combo_finisher_required_number_of_combo_stacks", "support_combo_finisher_damage_+%_final", false)]
    [InlineData("Culmination I", "skill_maximum_number_of_combo_stacks", "support_culmination_damage_+%_final_per_combo_stack", true)]
    [InlineData("Culmination II", "skill_maximum_number_of_combo_stacks", "support_culmination_damage_+%_final_per_combo_stack", true)]
    public void Combo_supports_expend_their_combo_for_more_damage(string support, string stacks, string more, bool each)
    {
        if (!HitSupports) return;
        double Fight(string? with, int combo)
        {
            var s = Equipped("Mace Strike", with, []);
            s.ChargeRandom = new Middle(0.999);
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            var held = (Dictionary<uint, (int Count, double Until)>)Hidden(s, "_combo")!;
            if (combo > 0) held[skill] = (combo, 6);
            double hit = Hit(s, 0.5);
            if (hit > 0) Assert.Equal(0, s.Combo(skill, 0.6));
            return hit;
        }
        int most = Value(support, stacks), value = Value(support, more);
        double plain = Fight(null, 0);
        Assert.True(plain > 100, $"{plain}");
        Assert.Equal(1 + (each ? most : 1) * value / 100.0, Fight(support, most) / plain, 2);
        if (each) Assert.Equal(1.0, Fight(support, 0) / plain, 2); else Assert.Equal(0, Fight(support, most - 1));
        SupportProof.Of(support, stacks, more);
    }
}
