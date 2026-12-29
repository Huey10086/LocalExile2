using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

/// <summary>The lineage and Expedition supports (from the currency exchange and Expedition2Recipes, not cut from an uncut gem):
/// InstanceSessionPoe2.LineageSupports.cs and the conditions they share with the others.</summary>
public class LineageSupportsPoe2Tests : SkillSurveyKitPoe2
{
    // ---- Ailments of chaos and of physical damage ----

    [Theory]
    [InlineData("Xoph's Pyre", "Fireball", Poe2DamageType.Fire, "base_chaos_damage_can_ignite")]
    [InlineData("Esh's Radiance", "Spark", Poe2DamageType.Lightning, "chaos_damage_can_shock")]
    [InlineData("Tul's Stillness", "Ice Nova", Poe2DamageType.Cold, "chaos_damage_can_freeze")]
    public void Chaos_damage_does_what_the_element_does(string support, string skill, Poe2DamageType element, string stat)
    {
        if (!HitSupports) return;
        var none = Inflicted(skill, null, Poe2DamageType.Chaos);
        Assert.Equal((false, 0, 0), none);
        var own = Inflicted(skill, null, element);
        Assert.True(own.Frozen || own.Shock > 0 || own.Ignite > 0);
        var with = Inflicted(skill, support, Poe2DamageType.Chaos);
        // As much as the same hit of the element, and nothing else of it.
        Assert.Equal((element == Poe2DamageType.Cold, element == Poe2DamageType.Lightning ? own.Shock : 0, element == Poe2DamageType.Fire ? own.Ignite : 0), with);
        double plain = Dealt(Leveled(skill, null, 1, Still(205, 200, Many))), more = Dealt(Leveled(skill, support, 1, Still(205, 200, Many)));
        Assert.Equal(1.4, more / plain, 0.02);
        SupportProof.Of(support, stat, GemNamed(support).SupportData!.At(1)!.Stats.Keys.Single(k => k.EndsWith("_to_gain_as_chaos", StringComparison.Ordinal)));
    }

    // ---- What is counted of the player ----

    [Fact]
    public void Rigwalds_Ferocity_goes_by_the_weapon_set()
    {
        if (!HitSupports) return;
        const string skill = "Mace Strike", wolf = "Rigwald's Ferocity";
        (double Damage, double Seconds) Fight(string? support, byte set)
        {
            var s = WithMana(Leveled(skill, support, 1, Still(205, 200, Many)));
            if (set == 1)
            {
                WornStats.Call(s, "SwapWeaponSet", set);
                s.Arrange("wear", 0.49, BestFor(GemNamed(skill))!);
            }
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            double seconds = (double)Hidden(s, "_attackFreeAt")! - 0.5;
            s.Handle(Release, 0.52);
            To(s, 0.53, 3);
            return (life - s.MonsterLife(0), seconds);
        }
        foreach (var (set, damage, speed) in new[] { ((byte)0, 0.85, 1.3), ((byte)1, 1.3, 0.9) })
        {
            var (plain, with) = (Fight(null, set), Fight(wolf, set));
            Assert.True(plain.Damage > 100);
            Assert.Equal(damage, with.Damage / plain.Damage, 0.01);
            Assert.Equal(speed, plain.Seconds / with.Seconds, 0.02);
        }
        SupportProof.Of(wolf, "support_rigwald_attack_speed_+%_in_weapon_set_one", "support_rigwald_damage_+%_final_in_weapon_set_one",
            "support_rigwald_attack_speed_+%_in_weapon_set_two", "support_rigwald_damage_+%_final_in_weapon_set_two");
    }

    [Fact]
    public void Varashtas_Blessing_counts_the_different_commands_of_fifteen_seconds()
    {
        if (!HitSupports) return;
        double Fight(string? support, params (int Which, double At)[] commands)
        {
            var s = Equipped("Ice Nova", support, ["Skeletal Sniper", "Skeletal Reaver"], Still(205, 200, Many));
            var ids = ((System.Collections.IEnumerable)WornStats.Call(s, "SecondSkills")!).Cast<object>().Select(h => (uint)Read(h, "Id")).ToList();
            Assert.Equal(2, ids.Count);
            ((System.Collections.IList)Hidden(s, "_minions")!).Clear();     // their own hits
            foreach (var (which, at) in commands) WornStats.Call(s, "NoteActionOf", ids[which], at);
            return Lost(s, 20);
        }
        double plain = Fight(null, (0, 19), (1, 19));
        double Of(params (int, double)[] commands) => Fight("Varashta's Blessing", commands) / plain;
        Assert.Equal(1, Of(), 0.01);
        Assert.Equal(1.1, Of((0, 19)), 0.01);
        Assert.Equal(1.1, Of((0, 17), (0, 19)), 0.01);        // the same one twice
        Assert.Equal(1.2, Of((0, 6.5), (1, 19)), 0.01);
        Assert.Equal(1.1, Of((0, 4.5), (1, 19)), 0.01);       // more than 15 seconds ago
        SupportProof.Of("Varashta's Blessing", "support_djinn_lineage_damage_+%_final_per_different_command_in_last_8_seconds");
    }

    [Fact]
    public void Uhtreds_Constellation_counts_the_skills_with_a_cooldown()
    {
        if (!HitSupports) return;
        const string support = "Uhtred's Constellation";
        // One whose damage has come before its next use below (Molten Forge's comes after 1.55 seconds).
        string skill = SkillFor(support, g => g.At(20)?.Combat is { CooldownMs: > 3000 } && Lost(WithMana(Leveled(g.Name, null, 1, Still(205, 200, Many))), 0.5, 1.4) > 200);
        double Fight(string? with, double? other)
        {
            var s = WithMana(Leveled(skill, with, 1, Still(205, 200, Many)));
            if (other is { } at) ((Dictionary<string, double>)Hidden(s, "_cooldownSkillAt")!)["Another"] = at;
            return Lost(s, 10, 4);
        }
        double plain = Fight(null, null);
        Assert.Equal(1.08, Fight(support, null) / plain, 0.01);        // its own use is one
        Assert.Equal(1.16, Fight(support, 9) / plain, 0.01);
        Assert.Equal(1.08, Fight(support, 1.5) / plain, 0.01);
        var gem = GemNamed(skill);
        SkillCooldownPoe2 Cooldown(params (Poe2Gems.Gem, int)[] with) => SkillCooldownPoe2.Of(gem.At(20)!.Combat!, SupportsPoe2.Modifiers(gem, with));
        Assert.Equal(0.5, Cooldown((GemNamed(support), 1)).Rate / Cooldown().Rate, 6);
        Assert.Equal(Cooldown().Uses + 2, Cooldown((GemNamed(support), 1)).Uses);
        // Three uses in a row, and the fourth is refused.
        var s = WithMana(Leveled(skill, support, 1, Still(205, 200, Many)));
        int[] used = [.. Enumerable.Range(0, 4).Select(k =>
        {
            s.Arrange("tp", 0.45 + 1.5 * k, "200", "200");      // the skill may have moved the player
            return Lost(s, 0.5 + 1.5 * k, 1.4) > 0 ? 1 : 0;
        })];
        Assert.Equal(Cooldown((GemNamed(support), 1)).Uses, used.TakeWhile(u => u == 1).Count());
        SupportProof.Of(support, "support_uhtred_damage_+%_final_per_different_cooldown_skill_in_last_8_seconds", "added_cooldown_count_if_not_instant", "base_cooldown_speed_+%_final");
    }

    [Fact]
    public void Tasalios_Rhythm_grows_with_each_Perfect_Timing_and_narrows_the_window()
    {
        if (!HitSupports) return;
        List<(double Lost, double Window)> Of(string? with)
        {
            var s = Armed("Snipe", with);
            return [.. new[] { (1.0, true), (5, true), (9, true), (13, true), (17, false), (21, true) }.Select(u => Snipe(s, u.Item1, u.Item2))];
        }
        var (plain, rhythm) = (Of(null), Of("Tasalio's Rhythm"));
        double[] more = [1.15, 1.3, 1.45, 1.45, 1, 1.15];
        for (int k = 0; k < more.Length; k++) Assert.Equal(more[k], rhythm[k].Lost / plain[k].Lost, 0.01);
        // 100 % longer, and 50 % less for each stack before the use.
        double own = GemNamed("Snipe").Effect.Sets![0].Stats["perfect_strike_timing_window_base_ms"] / 1000.0, stretch = SupportRecordFinalsPoe2Tests.Stretch(Armed("Snipe", null), GemNamed("Snipe"));
        double[] wider = [1, 0.5, 0, -0.5, -0.5, 1];
        for (int k = 0; k < wider.Length; k++) Assert.Equal(Math.Max(0.1, own * stretch * (1 + wider[k])) - own * stretch, rhythm[k].Window - plain[k].Window, 0.002);
        SupportProof.Of("Tasalio's Rhythm", "gain_X_tasalios_perfection_on_perfect_timing", "perfect_timing_window_ms_+%");
    }

    [Fact]
    public void Arakaalis_Lust_counts_the_poisons_on_the_enemy()
    {
        if (!HitSupports) return;
        double Fight(string? support, int poisons, double until = 60)
        {
            var s = Leveled("Ice Nova", support, 1, Still(205, 200, Many));
            for (int k = 0; k < poisons; k++) Afflict(s, 0, $"poison:{k}", 0.0001, until);
            return Dealt(s);
        }
        double plain = Fight(null, 3);
        double[] more = [1, 1.08, 1.16, 1.24, 1.32, 1.4, 1.4];
        for (int k = 0; k < more.Length; k++) Assert.Equal(more[k], Fight("Arakaali's Lust", k) / plain, 0.01);
        SupportProof.Of("Arakaali's Lust", "support_debilitate_hit_damage_+%_final_per_poison_stack", "support_debilitate_hit_damage_+%_final_max");
    }

    // ---- Rage ----

    [Fact]
    public void Prototype_Seventeen_turns_Rage_into_critical_hits_and_spends_it()
    {
        if (!HitSupports) return;
        const string support = "Prototype Seventeen";
        double Chance(string? with, int rage)
        {
            var s = Leveled("Mace Strike", with, 1, Still(205, 200, Many));
            Rage(s, rage);
            return s.PlayerAttackCriticalChance(First, 0.5);
        }
        double plain = Chance(null, 12);
        Assert.Equal([1, 1.2, 1.4], new[] { 4, 9, 12 }.Select(r => Math.Round(Chance(support, r) / plain, 3)));
        int Left(string? with, bool critical)
        {
            var s = WithMana(Leveled("Mace Strike", with, 1, Still(205, 200, Many)));
            s.CombatRandom = new Middle(critical ? 0 : 0.999);
            Rage(s, 20);
            WornStats.Set(s, "_rageHeldUntil", 100.0);
            Lost(s, 0.5);
            return s.CurrentRage;
        }
        Assert.Equal((20, 20, 0), (Left(null, true), Left(support, false), Left(support, true)));
        SupportProof.Of(support, "critical_strike_chance_+%_per_5_rage", "lose_%_of_maximum_rage_on_dealing_critical_strike");
    }

    [Fact]
    public void Tacatis_Ire_makes_poison_faster_with_Rage()
    {
        if (!HitSupports) return;
        (double PerSecond, double Seconds) Fight(string? support, int rage)
        {
            var s = WithMana(Leveled("Mace Strike", support, 1, Still(205, 200, Many)));
            s.BonusPlayerStats["base_chance_to_poison_on_hit_%"] = 100;
            Rage(s, rage);
            WornStats.Set(s, "_rageHeldUntil", 100.0);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 3; t += 0.001)
            {
                s.Tick(t);
                foreach (object d in (System.Collections.IEnumerable)Hidden(s, "_spellDots")!)
                    if (((string)Read(d, "Key")).StartsWith("poison", StringComparison.Ordinal)) return ((double)Read(d, "PerSecond"), (double)Read(d, "Until") - t);
            }
            return default;
        }
        var plain = Fight(null, 15);
        var with = Fight("Tacati's Ire", 15);
        var none = Fight("Tacati's Ire", 0);
        // 2 % for each of 15: as much damage in all, in 1/1.3 of the time.
        Assert.Equal(1.3, with.PerSecond / plain.PerSecond, 3);
        Assert.Equal(1 / 1.3, with.Seconds / plain.Seconds, 2);
        Assert.Equal(Fight(null, 0).PerSecond, none.PerSecond, 6);
        SupportProof.Of("Tacati's Ire", "faster_poison_%_per_current_rage");
    }

    // ---- Critical hits: Garukhan's Resolve ----

    [Fact]
    public void Garukhans_Resolve_rolls_twice_and_has_a_most()
    {
        if (!HitSupports) return;
        const string support = "Garukhan's Resolve";
        double Fight(string? with, int combo, int increase, params double[] rolls)
        {
            var s = Leveled("Mace Strike", with, 1, Still(205, 200, Many));
            if (increase > 0) { s.BonusPlayerStats["critical_strike_chance_+%"] = increase; WornStats.Call(s, "ForgetCombatStats"); }
            if (combo > 0) GiveCombo(s, First, combo, 0.45);
            WithMana(s);
            s.CombatRandom = new InTurn(rolls);
            return Lost(s, 0.5);
        }
        double plain = Fight(null, 0, 0, 0.999), critical = Fight(null, 0, 100_000, 0.6);
        double bonus = critical / plain - 1;
        Assert.True(bonus > 0.5);
        Assert.Equal(0, Fight(support, 11, 100_000, 0.4));      // "Requires 12 Combo to use"
        double Of(params double[] rolls) => Fight(support, 12, 100_000, rolls) / plain;
        Assert.Equal(1, Of(0.51, 0.51), 0.01);                  // the most is 50 %
        Assert.Equal(1 + bonus, Of(0.49, 0.51), 0.01);
        Assert.Equal(1 + bonus, Of(0.51, 0.49), 0.01);
        Assert.Equal(1 + 2 * bonus, Of(0.49, 0.49), 0.01);      // the bonus twice
        SupportProof.Of(support, "attacks_roll_crits_twice", "maximum_critical_strike_chance_is_%_from_support_garukhans_resolve", "support_combo_finisher_required_number_of_combo_stacks");
    }

    // ---- Glory: Zerphi's Infamy, Meginord's Pride ----

    static double GloryHeld(InstanceSessionPoe2 s, string effect) => s.GloryOf(effect);

    [Fact]
    public void Zerphis_Infamy_needs_the_life_other_skills_cost()
    {
        if (!HitSupports) return;
        const string support = "Zerphi's Infamy";
        var strike = GemNamed("Mace Strike");
        var s = Equipped("Mace Strike", support, ["Ice Nova"], Still(205, 200, Many));
        double plain = Dealt(Leveled("Mace Strike", null, 1, Still(205, 200, Many)));
        Assert.Equal(0, Lost(s, 0.5));
        // Another skill that costs life: 5 % of it.
        var costly = Equipped("Mace Strike", support, ["Ice Nova"], Still(205, 200, Many));
        costly.Arrange("mana", 0.49, "off");
        costly.BonusPlayerStats["base_skill_cost_life_instead_of_mana_%"] = 0;
        costly.BonusPlayerStats[Poe2PassiveStats.BloodMagic] = 1;
        WornStats.Call(costly, "ForgetCombatStats");
        int before = costly.PlayerLife;
        costly.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), costly.MonsterId(0), 205, 200), 0.5);
        int spent = before - costly.PlayerLife;
        Assert.True(spent > 0);
        Assert.Equal(spent * 0.05, GloryHeld(costly, strike.Effect.Id), 6);
        s.FillGlory(3);
        Assert.Equal(50, GloryHeld(s, strike.Effect.Id));
        Assert.Equal(1.5, Lost(s, 3) / plain, 0.01);
        Assert.Equal(0, GloryHeld(s, strike.Effect.Id));
        var modifiers = SupportsPoe2.Modifiers(strike, [(GemNamed(support), 1)]);
        Assert.Equal(Math.Floor(100 * Math.Sqrt(1.5)) / 100, modifiers.RadiusMultiplier, 6);
        Assert.Contains((InstanceGemsPoe2.GloryRequiredStat, 50), InstanceGemsPoe2.Skill(strike, 20, 0, null, [(GemNamed(support), 1)])!.SkillStats!);
        SupportProof.Of(support, "active_skill_requires_X_glory", "active_skill_generates_%_of_life_spent_as_glory", "support_zerphis_legacy_area_of_effect_+%", "support_zerphis_legacy_damage_+%_final");
    }

    [Fact]
    public void Meginords_Pride_sunders_broken_armour_for_its_glory()
    {
        if (!HitSupports) return;
        const string support = "Meginord's Pride";
        string effect = GemNamed("Mace Strike").Effect.Id;
        double plain = Dealt(Leveled("Mace Strike", null, 1, Still(205, 200, Many)));
        var s = WithMana(Leveled("Mace Strike", support, 1, Still(205, 200, Many)));
        Assert.Equal(0, Lost(s, 0.5));
        s.FillGlory(2.6);
        Assert.Equal(30, GloryHeld(s, effect));
        Assert.Equal(1.2, Lost(s, 2.6) / plain, 0.01);
        Assert.Equal(0.5, GloryHeld(s, effect), 6);     // the hit's: half of a normal monster's Power
        Assert.False(s.MonsterSundered(0, 4.6));        // its armour was whole
        BreakFully(s, 0, 5);
        s.FillGlory(5);
        double broken = Lost(s, 5);
        Assert.Equal(1.25, broken / plain / 1.2, 0.01); // before it is sundered
        Assert.True(s.MonsterSundered(0, 7));
        Assert.Contains("sundered_armour", s.BuffsOn(s.MonsterId(0)));
        s.FillGlory(7.1);
        Assert.Equal(1.5, Lost(s, 7.1) / plain / 1.2, 0.01);
        Assert.True(s.MonsterSundered(0, 7.1 + 15));    // begun again
        Assert.False(s.MonsterSundered(0, 9.1 + 15.1));
        SupportProof.Of(support, "support_hits_inflict_sundered_armour_on_hit", "active_skill_requires_X_glory", "active_skill_generates_mp_%_glory_per_attack_hit", "support_meginord_damage_+%_final");
    }

    // ---- Projectiles ----

    [Fact]
    public void Dominus_Grasp_doubles_the_chains()
    {
        if (!HitSupports) return;
        const string support = "Dominus' Grasp";
        // Five in a row of ten cells each: how many one arrow reaches.
        int Struck(params string[] supports)
        {
            var s = WithMana(EquippedWith("Snipe", supports, 1, [.. Enumerable.Range(0, 6).Select(k => Still(215 + 10 * k, 200 + k % 2 * 6, Many))]));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 6);
            return Losses(s, 6).Count(l => l > 0);
        }
        Assert.Equal((1, 1), (Struck(), Struck(support)));
        int one = Struck("Chain I");
        Assert.Equal((2, 3), (one, Struck("Chain I", support)));
        int Told(params string[] supports) => InstanceGemsPoe2.Skill(GemNamed("Snipe"), 20, 0, null, [.. supports.Select(n => (GemNamed(n), 1))])!.SkillStats!
            .Where(x => x.Key == ProjectileContinuationPoe2.ChainsStat).Sum(x => x.Value);
        Assert.Equal((1, 2), (Told("Chain I"), Told("Chain I", support)));
        SupportProof.Of(support, "support_dominus_grasp_chain_count_+%_final");
    }

    // Each of Lightning Arrow's beams chains twice, with the support four times: two targets more for each of them.
    [Fact]
    public void Dominus_Grasp_doubles_the_chains_of_beams()
    {
        if (!HitSupports) return;
        const string skill = "Lightning Arrow", support = "Dominus' Grasp";
        int Struck(params string[] supports)
        {
            var s = WithMana(EquippedWith(skill, supports, 1, [.. Enumerable.Range(0, 48).Select(k => Still(215 + 5 * (k / 8), 180 + 5 * (k % 8), Many))]));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(4), 215, 200), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 4);
            return Losses(s, 48).Count(l => l > 0);
        }
        int beams = GemNamed(skill).At(20)!.Combat!.Sets![0].Stats["lightning_arrow_maximum_number_of_extra_targets"];
        Assert.Equal(2 * beams, Struck(support) - Struck());
        int Told(params string[] supports) => InstanceGemsPoe2.Skill(GemNamed(skill), 20, 0, null, [.. supports.Select(n => (GemNamed(n), 1))])!.SkillStats!
            .Where(x => x.Key == InstanceGemsPoe2.BeamChainsStat).Sum(x => x.Value);
        Assert.Equal((2, 4), (Told(), Told(support)));
    }

    // ---- Armour ----

    [Fact]
    public void Uul_Netols_Embrace_breaks_armour_by_the_chaos_damage()
    {
        if (!HitSupports) return;
        const string support = "Uul-Netol's Embrace";
        var s = WithMana(Leveled("Mace Strike", support, 1, Armoured(1_000_000, MonsterRarity.Rare) with { }));
        int life = s.MonsterLife(0);
        double chaos = 0;
        Lost(s, 0.5);
        int broken = ((Dictionary<int, int>)Hidden(s, "_armourBroken")!).GetValueOrDefault(0);
        // Nearly all of the physical part is held back by such an armour: at most 90 % by the rule; so take what a hit of a known chaos part breaks.
        chaos = life - s.MonsterLife(0);
        Assert.InRange(broken, 1, chaos * 0.05 + 1);
        ((Dictionary<int, int>)Hidden(s, "_armourBroken")!).Clear();
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ChaosBreaks", First, 0, 10_000.0, 3.0)!).Count();
        Assert.Equal(500, ((Dictionary<int, int>)Hidden(s, "_armourBroken")!)[0]);
        SupportProof.Of(support, "chaos_damage_%_dealt_as_armour_break");
    }

    [Fact]
    public void Breachlords_Rift_breaks_the_frozen_and_opens_them_to_cold_and_lightning()
    {
        if (!HitSupports) return;
        const string support = "Breachlord's Rift";
        double Fight(string skill, string? with, bool broken)
        {
            var s = WithMana(Leveled(skill, with, 1, Armoured(1_000)));
            if (broken) BreakBy(s, 1_000_000, 0.45);
            Assert.Equal(broken, s.MonsterArmourFullyBroken(0, 0.5));
            return Lost(s, 0.5);
        }
        foreach (string skill in new[] { "Ice Nova", "Spark" })
        {
            double plain = Fight(skill, null, false);
            Assert.Equal(1, Fight(skill, null, true) / plain, 0.01);
            Assert.Equal(1, Fight(skill, support, false) / plain, 0.01);
            Assert.Equal(1.25, Fight(skill, support, true) / plain, 0.01);
        }
        Assert.Equal(1, Fight("Fireball", support, true) / Fight("Fireball", null, false), 0.01);
        int Broken(bool froze, bool electrocuted)
        {
            var s = Leveled("Ice Nova", support, 1, Armoured(1_000, MonsterRarity.Rare));
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "AfterInflicted", First, SupportsPoe2.Modifiers(GemNamed("Ice Nova"), [(GemNamed(support), 1)]), 0, false, froze, false, electrocuted, 0.5)!).Count();
            return ((Dictionary<int, int>)Hidden(s, "_armourBroken")!).GetValueOrDefault(0);
        }
        Assert.Equal((500, 500, 0), (Broken(true, false), Broken(false, true), Broken(false, false)));
        SupportProof.Of(support, "fully_broken_armour_and_sundered_armour_you_inflict_also_applies_to_cold_and_lightning_damage", "support_break_%_armour_on_freeze_or_electrocute");
    }

    // ---- The rest of the hit ----

    [Fact]
    public void Eshs_Prowess_deals_the_least_or_the_most()
    {
        if (!HitSupports) return;
        const string support = "Esh's Prowess";
        double Fight(string? with, int level, double roll, double end)
        {
            var s = Armed("Spark", with, gemLevel: level, share: roll);
            s.CombatRandom = new Middle(end);
            WornStats.Set(s, "_random", new At(roll));
            s.BonusPlayerStats["global_cannot_crit"] = 1;
            return Strike(s, 0.5, 3) is double.NaN ? 0 : Many - s.MonsterLife(0);
        }
        Assert.Equal(21, LevelWith("Spark", support));
        double least = Fight(null, 21, 0, 0.999), most = Fight(null, 21, 0.9999, 0.999);
        Assert.True(most > least * 2);
        Assert.Equal(1, Fight(support, 20, 0.5, 0.999) / most, 0.02);
        SupportProof.Of(support, "lightning_damage_roll_always_min_or_max", "supported_lightning_skill_gem_level_+");
    }

    [Fact]
    public void Rakiatas_Flow_turns_the_resistance_for_empowered_hits()
    {
        if (!HitSupports) return;
        const string support = "Rakiata's Flow";
        double Taken(string? with, bool empowered, Poe2DamageType type)
        {
            var s = Leveled("Mace Strike", with, 1, Still(205, 200, Many));
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ExposeMonster", 0, 60.0, 0.45, 30, "exposure_elemental", 0u, 0)!).Count();   // -30 %
            WornStats.Set(s, "_hitEmpowered", empowered);
            return (double)SkillsEastWorldPoe2.Call(s, "RulesTaken", 0, type, 0.5, true, First, true)!;
        }
        foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning })
        {
            Assert.Equal(1.3, Taken(null, true, type), 6);
            Assert.Equal(1.3, Taken(support, false, type), 6);
            Assert.Equal(0.7, Taken(support, true, type), 6);
        }
        Assert.Equal(1, Taken(support, true, Poe2DamageType.Chaos), 6);
        SupportProof.Of(support, GemNamed(support).SupportData!.At(1)!.Stats.Keys.Single());
    }

    [Fact]
    public void Oisins_Oath_leeches_mana_by_the_elements()
    {
        if (!HitSupports) return;
        const string support = "Ois\u00edn's Oath";
        double Leeched(string? with, bool fire)
        {
            var s = WithMana(Leveled("Mace Strike", with, 1, Still(205, 200, Many)));
            s.BonusPlayerStats["base_mana_leech_from_physical_attack_damage_permyriad"] = 1000;
            if (fire) s.BonusPlayerStats["non_skill_base_all_damage_%_to_gain_as_fire"] = 50;
            WornStats.Call(s, "ForgetCombatStats");
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 3; t += 0.001)
            {
                s.Tick(t);
                if (((System.Collections.IEnumerable)Hidden(s, "_leech")!).Cast<object>().FirstOrDefault() is { } l) return (double)Read(l, "PerSecond");
            }
            return 0;
        }
        double plain = Leeched(null, true);
        Assert.True(plain > 0);
        Assert.Equal(plain, Leeched(null, false), 0.05 * plain);
        Assert.Equal(0, Leeched(support, false));
        Assert.Equal(0.5, Leeched(support, true) / plain, 0.02);
        SupportProof.Of(support, "mana_leech_from_elemental_instead");
    }

    // ---- What a use gives and takes ----

    [Fact]
    public void Atziris_Impatience_costs_a_quarter_of_every_pool()
    {
        if (!HitSupports) return;
        const string support = "Atziri's Impatience";
        string skill = SkillFor(support, g => g.Effect.Is("Spell") && g.At(20)?.Combat is { CooldownMs: > 0 } && (g.Weapons ?? []).Count == 0);
        (int Life, int Mana, int Shield) Taken(string? with, int life = 0)
        {
            var s = Leveled(skill, with, 1, Still(205, 200, Many));
            WornStats.Set(s, "_maximumEnergyShield", 400);
            WornStats.Set(s, "_playerEnergyShield", 400);
            if (life > 0) WornStats.Set(s, "_playerLife", life);
            WornStats.Set(s, "_maximumMana", 4000);
            WornStats.Set(s, "_playerMana", 4000);
            int before = s.PlayerLife;
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            return (before - s.PlayerLife, 4000 - (int)Hidden(s, "_playerMana")!, 400 - (int)Hidden(s, "_playerEnergyShield")!);
        }
        var (plain, with) = (Taken(null), Taken(support));
        var whole = Leveled(skill, support, 1, Still(205, 200, Many));
        Assert.Equal((whole.PlayerLife * 25 / 100, 1000, 100), (with.Life - plain.Life, with.Mana - plain.Mana, with.Shield - plain.Shield));
        Assert.Equal(9, Taken(support, 10).Life);   // one point stays
        SupportProof.Of(support, "lose_%_of_life_es_and_mana_when_skill_is_used");
    }

    [Fact]
    public void Ailiths_Chimes_gives_a_charge_for_each_Combo()
    {
        if (!HitSupports) return;
        const string support = "Ailith's Chimes";
        string skill = SkillFor(support);
        int Charges(string? with, int combo)
        {
            var s = Leveled(skill, with, 1, Still(205, 200, Many));
            GiveCombo(s, First, combo, 0.5);
            WornStats.Call(s, "ExpendCombo", First, 0.5);
            return ((SkillChargesPoe2)Hidden(s, "_charges")!).Count(ChargeTypePoe2.Power, 0.51);
        }
        Assert.Equal((0, 0, 2), (Charges(null, 2), Charges(support, 0), Charges(support, 2)));
        SupportProof.Of(support, "chance_%_to_gain_a_power_charge_per_combo_spent");
    }

    [Fact]
    public void Ailiths_Chimes_counts_the_Combo_of_Mantra_of_Destruction()
    {
        if (!HitSupports) return;
        int Charges(string? with)
        {
            var s = Leveled("Mantra of Destruction", with, 1, Still(205, 200, Many));
            GiveCombo(s, First, 8, 0.5);
            s.Handle(PresetWorldPoe2.UseAt(First, 0, 0), 1);
            return ((SkillChargesPoe2)Hidden(s, "_charges")!).Count(ChargeTypePoe2.Power, 1.1);
        }
        Assert.Equal((0, 3), (Charges(null), Charges("Ailith's Chimes")));
    }

    // ---- More of what other supports do ----

    // Straight ahead and to the sides in steps of 30 degrees, as Upheaval's; the fourth fissure is one more step out.
    [Fact]
    public void Kaoms_Madness_opens_three_more_fissures_of_less_area()
    {
        if (!HitSupports) return;
        const string support = "Kaom's Madness";
        const int Away = 28;
        double[] degrees = [0, 30, -30, 60, -60, 90, -90];
        (double[] Lost, double Seconds) Of(string? with)
        {
            var s = Equipped("Storm Wave", with, [], [.. degrees.Select(a => Still((int)Math.Round(200 + Away * Math.Cos(a * Math.PI / 180)), (int)Math.Round(200 + Away * Math.Sin(a * Math.PI / 180)), Many))]);
            s.Handle(PresetWorldPoe2.UseAt(First, Away, 0), 1);
            double seconds = AttackFreeAt(s) - 1;
            s.Handle(Release, 1.02);
            To(s, 1.03, 4);
            return ([.. degrees.Select((_, i) => (double)(Many - s.MonsterLife(i)))], seconds);
        }
        var (plain, with) = (Of(null), Of(support));
        Assert.Equal(1, plain.Lost.Count(l => l > 0));
        Assert.Equal(4, with.Lost.Count(l => l > 0));
        Assert.Equal(0.8, with.Lost[0] / plain.Lost[0], 0.02);
        Assert.Equal(1 / 0.8, with.Seconds / plain.Seconds, 0.02);
        Assert.Equal(Math.Floor(100 * Math.Sqrt(0.7)) / 100, SupportsPoe2.Modifiers(GemNamed("Storm Wave"), [(GemNamed(support), 1)]).RadiusMultiplier, 6);
        SupportProof.Of(support, "base_number_of_additional_fissures", "support_additional_fissures_damage_+%_final", "support_additional_fissures_skill_speed_+%_final", "support_upheaval_area_of_effect_+%_final");
    }

    [Fact]
    public void Hyrris_Draw_fires_two_more_slower_arrows()
    {
        if (!HitSupports) return;
        const string support = "Hyrri's Draw";
        (int Struck, double Seconds, double When, double First) Of(string? with)
        {
            var s = WithMana(Leveled("Lightning Arrow", with, 1, [.. new[] { 0, 1, -1, 2, -2, 3, -3 }.Select(k => Still(240, 200 + 8 * k, Many))]));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 240, 200), 0.5);
            double free = AttackFreeAt(s) - 0.5, when = 0, first = 0, spawned = 0;
            int most = 0;
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 4; t += 0.002)
            {
                s.Tick(t);
                int flying = ((System.Collections.ICollection)Hidden(s, "_skillProjectiles")!).Count;
                if (spawned == 0 && flying > 0) spawned = t;
                most = Math.Max(most, flying);
                if (when == 0 && s.MonsterLife(0) < Many) { when = t - spawned; first = Many - s.MonsterLife(0); }
            }
            return (most, free, when, first);
        }
        var (plain, with) = (Of(null), Of(support));
        Assert.Equal(plain.Struck + 2, with.Struck);
        Assert.Equal(1 / 0.8, with.Seconds / plain.Seconds, 0.02);
        Assert.Equal(1 / 0.8, with.When / plain.When, 0.03);
        Assert.Equal(1, with.First / plain.First, 0.01);
        SupportProof.Of(support, "number_of_additional_projectiles", "support_scattershot_skill_speed_+%_final", "support_multiple_arrows_projectile_speed_+%_final");
    }

    [Fact]
    public void Scouring_Flame_strengthens_the_ignite()
    {
        if (!HitSupports) return;
        double Ignite(string? with)
        {
            var s = Equipped("Fireball", with, [], Still(205, 200, 4_000));
            WornStats.Set(s, "_random", new Middle(0));
            var m = with is null ? new SkillModifiers() : SupportsPoe2.Modifiers(GemNamed("Fireball"), [(GemNamed(with), 1)]);
            SkillsEastWorldPoe2.Call(s, "ApplyHitAilments", First, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false), m, 0, new List<(Poe2DamageType, int)> { (Poe2DamageType.Fire, 1_000) }, 1.0, false);
            return ((System.Collections.IEnumerable)Hidden(s, "_spellDots")!).Cast<object>().Where(d => (string)Read(d, "Key") == "ignite").Max(d => (double)Read(d, "PerSecond"));
        }
        Assert.Equal(1.5, Ignite("Scouring Flame") / Ignite(null), 3);
        SupportProof.Of("Scouring Flame", "support_scouring_flame_ignite_effect_+%_final");
    }

    [Fact]
    public void Arbiters_Ignition_gives_Elemental_Archon_with_an_ignite()
    {
        if (!HitSupports) return;
        bool Archon(string? with, double roll)
        {
            var s = WithMana(Leveled("Fireball", with, 1, Still(205, 200, 4_000)));
            WornStats.Set(s, "_random", new Middle(roll));
            Lost(s, 0.5);
            return s.BuffsOn(s.PlayerId).Any(b => b.Contains("archon"));
        }
        Assert.Equal((false, true, false), (Archon(null, 0), Archon("Arbiter's Ignition", 0), Archon("Arbiter's Ignition", 0.9999)));
        SupportProof.Of("Arbiter's Ignition", "gain_archon_elemental_when_you_ignite_enemy_chance_%");
    }

    [Fact]
    public void Daressos_Passion_halves_the_glory_of_a_banner()
    {
        if (!HitSupports) return;
        string banner = Player().First(g => (g.Effect.Types ?? []).Contains("Banner") && SupportsPoe2.Compatible(g, [(GemNamed("Daresso's Passion"), 1)]).Count == 1).Name;
        var rules = ((Array)typeof(InstanceSessionPoe2).GetField("HandRules", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!).Cast<object>();
        object rule = rules.First(r => Read(r, "Banner") is not null && (string)Read(r, "Reservation") == GemNamed(banner).Effect.Id);
        int Needed(string? with) => ((ValueTuple<int, int, int, double, double>)WornStats.Call(Equipped(banner, with, []), "BannerValues", rule)!).Item1;
        Assert.True(Needed(null) > 1);
        Assert.Equal(Needed(null) / 2, Needed("Daresso's Passion"));
        SupportProof.Of("Daresso's Passion", "support_glory_required_+%_final");
    }

    // "Gain 2% of Damage as extra Physical Damage per 20 Life cost, up to 40%"; the mana cost is a life cost.
    [Fact]
    public void Ataluis_Bloodletting_gains_by_the_life_it_costs()
    {
        if (!HitSupports) return;
        const string support = "Atalui's Bloodletting";
        (double Damage, int Life, int Mana) Fight(string? with, int costMore)
        {
            var s = Leveled("Ice Nova", with, 1, Still(205, 200, Many));
            if (costMore > 0) s.BonusPlayerStats["base_cost_+%"] = costMore;
            WornStats.Set(s, "_maximumMana", 100_000);
            WornStats.Set(s, "_playerMana", 100_000);
            WornStats.Set(s, "_maximumLife", 100_000);
            WornStats.Set(s, "_playerLife", 100_000);
            WornStats.Call(s, "ForgetCombatStats");
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            var (life, mana) = (100_000 - s.PlayerLife, 100_000 - (int)Hidden(s, "_playerMana")!);
            s.Handle(Release, 0.52);
            To(s, 0.53, 2);
            return (Many - s.MonsterLife(0), life, mana);
        }
        var plain = Fight(null, 0);
        Assert.Equal((0, true), (plain.Life, plain.Mana > 20));
        foreach (int more in new[] { 0, 100, 5_000 })
        {
            var with = Fight(support, more);
            Assert.Equal(0, with.Mana);
            Assert.True(with.Life > 20);
            Assert.Equal(1 + Math.Min(40, with.Life / 20 * 2) / 100.0, with.Damage / plain.Damage, 0.012);
        }
        SupportProof.Of(support, "base_skill_cost_life_instead_of_mana_%", "gain_%_of_damage_as_physical_per_20_life_cost_up_to_40_%");
    }
}
