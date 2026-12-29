using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// Supports for which a use spends or gathers something: Rage, Combo, charges, Voltaic Charge, a perfect release; and those that
// leave a Blind or an Impale with the hit.
public class SupportUsesPoe2Tests : SkillSurveyKitPoe2
{
    // ---- Rage ----

    [Theory]
    [InlineData("Rageforged I", 1)]
    [InlineData("Rageforged II", 1)]
    [InlineData("Rageforged I", 1, "Ice Nova")]
    public void Rageforged_spends_Rage_for_its_damage(string support, int level, string skill = "Mace Strike")
    {
        if (!HitSupports) return;
        (int Lost, int Rage) Fight(string? with, int rage, double roll = 0.99)
        {
            var s = WithMana(Leveled(skill, with, level, Still(205, 200, Many)));
            s.ChargeRandom = new Percent(roll);
            s.GainRageNow(rage, 0.49);
            return (Lost(s, 0.5, 1.5), s.CurrentRage);
        }
        var (plain, with) = (Fight(null, 20), Fight(support, 20));
        Assert.Equal(20, plain.Rage);
        Assert.Equal(10, with.Rage);
        // An attack's damage has 1 % more for each Rage the player has: the ten spent are gone when the hit lands.
        double own = skill == "Ice Nova" ? 1 : 1.10 / 1.20;
        Assert.Equal(1.35 * own, with.Lost / (double)plain.Lost, 0.015);
        // Nine are too few: nothing spent, nothing more.
        var (plain9, few) = (Fight(null, 9), Fight(support, 9));
        Assert.Equal((plain9.Lost, 9), few);
        if (support == "Rageforged II")
        {
            var kept = Fight(support, 20, 0.29);
            Assert.Equal(20, kept.Rage);
            Assert.Equal(1.35, kept.Lost / (double)plain.Lost, 0.015);
            Assert.Equal(10, Fight(support, 20, 0.31).Rage);
        }
        SupportProof.Of(support, support == "Rageforged II"
            ? ["support_rageforged_consumes_X_rage_to_enrage_skill_use", "support_rageforged_enraged_damage_+%_final", "rage_skip_consume_chance_%"]
            : ["support_rageforged_consumes_X_rage_to_enrage_skill_use", "support_rageforged_enraged_damage_+%_final"]);
    }

    [Theory]
    [InlineData("Rage I", 3)]
    [InlineData("Rage II", 5)]
    [InlineData("Rage III", 5)]
    public void Rage_comes_with_a_melee_hit(string support, int each)
    {
        if (!HitSupports) return;
        int Gained(string? with, string skill)
        {
            var s = WithMana(Leveled(skill, with, 1, Still(205, 200, Many)));
            Assert.True(Lost(s, 0.5, 1.5) > 0);
            return s.CurrentRage;
        }
        Assert.Equal(0, Gained(null, "Mace Strike"));
        Assert.Equal(each, Gained(support, "Mace Strike"));
        SupportProof.Of(support, "gain_x_rage_on_melee_hit");
    }

    [Fact]
    public void Rage_III_quickens_the_attack_until_the_Rage_is_full()
    {
        if (!HitSupports) return;
        double Seconds(string? with, int rage)
        {
            var s = WithMana(Leveled("Mace Strike", with, 1, Still(205, 200, Many)));
            s.GainRageNow(rage, 0.49);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            return (double)Hidden(s, "_attackFreeAt")! - 0.5;
        }
        double plain = Seconds(null, 0);
        Assert.Equal(1.1, plain / Seconds("Rage III", 0), 0.01);
        Assert.Equal(1.1, plain / Seconds("Rage III", RagePoe2.BaseMaximum - 1), 0.01);
        Assert.Equal(1, plain / Seconds("Rage III", RagePoe2.BaseMaximum), 0.01);
        SupportProof.Of("Rage III", "support_rage_attack_speed_+%_while_not_at_maximum_rage");
    }

    [Fact]
    public void Bloodthirst_gives_Rage_for_a_bleeding_target()
    {
        if (!HitSupports) return;
        int Gained(string? with, bool bleeds)
        {
            var s = WithMana(Leveled("Mace Strike", with, 1, Still(205, 200, Many)));
            if (bleeds) SkillsEastWorldPoe2.Call(s, "SpellAddDot", 0, "bleeding", 1.0, 9.0, 0.45, "bleeding");
            Lost(s, 0.5, 1.5);
            return s.CurrentRage;
        }
        Assert.Equal(0, Gained(null, true));
        Assert.Equal(0, Gained("Bloodthirst", false));
        Assert.Equal(6, Gained("Bloodthirst", true));
        SupportProof.Of("Bloodthirst", "gain_x_rage_on_hit_bleeding_enemy");
    }

    // ---- Combo ----

    [Theory]
    [InlineData("Combo Finisher I", 6, 1.4)]
    [InlineData("Combo Finisher II", 8, 1.5)]
    public void Combo_Finisher_waits_for_its_Combo_and_hits_harder(string support, int needed, double more)
    {
        if (!HitSupports) return;
        (int Lost, int Left) Fight(string? with, int combo)
        {
            var s = WithMana(Leveled("Mace Strike", with, 1, Still(205, 200, Many)));
            if (combo > 0) GiveCombo(s, First, combo, 0.49);
            return (Lost(s, 0.5, 1.5), s.Combo(First, 2));
        }
        int plain = Fight(null, 0).Lost;
        Assert.True(plain > 0);
        Assert.Equal((0, needed - 1), Fight(support, needed - 1));
        var with = Fight(support, needed);
        Assert.Equal(0, with.Left);
        Assert.Equal(more, with.Lost / (double)plain, 0.01);
        SupportProof.Of(support, "support_combo_finisher_required_number_of_combo_stacks", "support_combo_finisher_damage_+%_final");
    }

    [Theory]
    [InlineData("Culmination I", 0.03)]
    [InlineData("Culmination II", 0.04)]
    public void Culmination_spends_the_Combo_of_other_strikes(string support, double each)
    {
        if (!HitSupports) return;
        var (s, at) = Struck("Boneshatter", support, 3);
        Assert.Equal(3, s.Combo(First, at));
        Assert.Equal(0, Struck("Boneshatter", null, 3).World.Combo(First, at));
        int Fight(string? with, int combo)
        {
            var w = WithMana(Leveled("Boneshatter", with, 1, Still(205, 200, Many)));
            if (combo > 0) GiveCombo(w, First, combo, 0.49);
            int lost = Lost(w, 0.5, 1.5);
            Assert.Equal(0, w.Combo(First, 2));
            return lost;
        }
        int plain = Fight(null, 0);
        Assert.Equal(plain, Fight(support, 0));                 // it can be used without
        foreach (int combo in new[] { 1, 3, 10 }) Assert.Equal(1 + each * combo, Fight(support, combo) / (double)plain, 0.01);
        // Ten at most.
        (s, at) = Struck("Boneshatter", support, 1);
        GiveCombo(s, First, 10, at);
        s.Handle(PresetWorldPoe2.UseOn(Slot(1), s.MonsterId(0), 205, 200), at);
        s.Handle(Release, at + 0.02);
        To(s, at + 0.03, at + 1.5);
        Assert.Equal(10, s.Combo(First, at + 1.5));
        SupportProof.Of(support, "support_culmination_damage_+%_final_per_combo_stack", "skill_maximum_number_of_combo_stacks");
    }

    [Fact]
    public void Practiced_Combo_builds_one_more_half_of_the_time()
    {
        if (!HitSupports) return;
        // The roll is the client's, 0 to 99 by the action's number (0x1423db4f1).
        static int RollOfNext(InstanceSessionPoe2 s) =>
            new Poe2TinyMt((ushort)SkillsEastWorldPoe2.Call(s, "UpcomingSequence", s.PlayerId)!, 0, s.PlayerId, 0, 0, 0, 0, 0).Range(0, 99);
        // What each of five strikes adds.
        List<(int Roll, int Gained)> Strikes(string? onStrike) => [.. Enumerable.Range(0, 5).Select(k =>
        {
            var ((before, from), (after, to)) = (Struck("Boneshatter", "Culmination I", k, onStrike), Struck("Boneshatter", "Culmination I", k + 1, onStrike));
            return (RollOfNext(before), after.Combo(First, to) - before.Combo(First, from));
        })];
        Assert.All(Strikes(null), s => Assert.Equal(1, s.Gained));
        var practiced = Strikes("Practiced Combo");
        Assert.All(practiced, s => Assert.Equal(s.Roll < 50 ? 2 : 1, s.Gained));
        Assert.Equal([1, 2], practiced.Select(s => s.Gained).Distinct().Order());
        // Exactly 50: the player's own chance brings the sum to the roll, which adds none, and to one above it, which adds one.
        int WithSum(Func<int, int> sum)
        {
            var (s, at) = Struck("Boneshatter", "Culmination I", 1, "Practiced Combo",
                prepare: w => w.BonusPlayerStats["additional_combo_gain_chance_%"] = sum(RollOfNext(w)) - 50);
            return s.Combo(First, at);
        }
        Assert.Equal(1, WithSum(roll => roll));
        Assert.Equal(2, WithSum(roll => roll + 1));
        SupportProof.Of("Practiced Combo", "additional_combo_gain_chance_%");
    }

    // ---- Heightened Charges ----

    [Fact]
    public void Heightened_Charges_doubles_what_the_charges_give()
    {
        if (!HitSupports) return;
        // Rally: life for each Endurance Charge consumed.
        (int Healed, int Left) Rally(string[] with, double roll)
        {
            var s = WithMana(EquippedWith("Mace Strike", with, 1, Still(205, 200, Many)));
            s.ChargeRandom = new Middle(roll);
            SkillsEastWorldPoe2.Call(s, "GainChargesNow", ChargeTypePoe2.Endurance, 1, 0.49);
            var life = typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            life.SetValue(s, 10);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            return ((int)life.GetValue(s)! - 10, s.Charges(ChargeTypePoe2.Endurance, 0.51));
        }
        var plain = Rally(["Rally"], 0);
        Assert.True(plain.Healed > 0);
        Assert.Equal(0, plain.Left);
        var doubled = Rally(["Rally", "Heightened Charges"], 0.24);
        Assert.InRange(doubled.Healed, plain.Healed * 2 - 1, plain.Healed * 2 + 1);
        Assert.Equal(0, doubled.Left);
        Assert.Equal(plain, Rally(["Rally", "Heightened Charges"], 0.26));
        SupportProof.Of("Heightened Charges", "chance_%_to_double_effect_of_removing_charges");
    }

    // ---- Impale ----

    [Fact]
    public void Impale_leaves_one_with_each_hit_and_takes_none()
    {
        if (!HitSupports) return;
        (IReadOnlyList<double> On, int Lost) Hit(string? support, double already = 0)
        {
            var s = WithMana(Leveled("Mace Strike", support, 1, Still(205, 200, Many)));
            if (already > 0) _ = s.ImpaleMonster(0, already, 1, Slot(1), 0.45).Count();
            int lost = Lost(s, 0.5, 1.5);
            return (s.MonsterImpales(0, 2), lost);
        }
        var plain = Hit(null);
        var with = Hit("Impale");
        Assert.Empty(plain.On);
        Assert.Equal(plain.Lost, with.Lost);
        Assert.Equal(0.3 * with.Lost, Assert.Single(with.On), 0.02 * with.Lost);    // what the bare monster loses is the hit's physical damage
        // One lying there is taken by a plain hit; the supported one leaves it and adds its own.
        var takes = Hit(null, 1_000);
        Assert.Empty(takes.On);
        Assert.Equal(300, takes.Lost - plain.Lost, 1.5);
        var leaves = Hit("Impale", 1_000);
        Assert.Equal(2, leaves.On.Count);
        Assert.Equal(plain.Lost, leaves.Lost);
        SupportProof.Of("Impale", "inflict_impale_X_times_on_hit");
    }

    [Fact]
    public void Excision_takes_one_Impale_more()
    {
        if (!HitSupports) return;
        (int Left, int Lost) Hit(string? support)
        {
            var s = WithMana(Leveled("Mace Strike", support, 1, Still(205, 200, Many)));
            _ = s.ImpaleMonster(0, 1_000, 3, Slot(1), 0.45).Count();
            return (s.MonsterImpales(0, 0.46).Count - (Lost(s, 0.5, 1.5) is var lost ? s.MonsterImpales(0, 2).Count : 0), lost);
        }
        var (plain, with) = (Hit(null), Hit("Excision"));
        Assert.Equal((1, 2), (plain.Left, with.Left));
        Assert.Equal(300, with.Lost - plain.Lost, 1.5);
        SupportProof.Of("Excision", "extract_up_to_X_additional_impale_stacks_on_hit");
    }

    // ---- Blind ----

    [Theory]
    [InlineData("Mace Strike")]
    [InlineData("Ice Nova")]
    public void Surprise_Attack_blinds_who_is_on_full_life(string skill)
    {
        if (!HitSupports) return;
        bool Blind(string? support, bool full)
        {
            var s = WithMana(Leveled(skill, support, 1, Still(205, 200, Many)));
            if (!full) SkillsEastWorldPoe2.Call(s, "DamageMonster", 0, 100, 0.45);
            Assert.True(Lost(s, 0.5, 1.5) > 0);
            return s.MonsterBlinded(0, 2);
        }
        Assert.False(Blind(null, true));
        Assert.True(Blind("Surprise Attack", true));
        Assert.False(Blind("Surprise Attack", false));
        SupportProof.Of("Surprise Attack", "blind_on_hit_vs_enemies_on_full_life");
    }

    [Fact]
    public void Blinding_Potency_makes_the_Blind_stronger()
    {
        if (!HitSupports) return;
        // The accuracy that is left, as the monster's own attacks have it.
        double Left(params string[] supports)
        {
            var s = WithMana(EquippedWith("Mace Strike", supports, 1, Still(205, 200, Many) with { LevelStats = new(HighLevel, Many, 0, 0, 1_000, 0, 0) }));
            Lost(s, 0.5, 1.5);
            return Math.Round(100 * (1 - (double)WornStats.Call(s, "BlindMore", 0, 2.0)!), 6);
        }
        Assert.Equal(0, Left("Blinding Potency"));
        Assert.Equal(20, Left("Surprise Attack"));
        Assert.Equal(28, Left("Surprise Attack", "Blinding Potency"));
        SupportProof.Of("Blinding Potency", "blind_effect_+%");
    }

    // ---- Window of Opportunity ----

    [Theory]
    [InlineData("Window of Opportunity I", 1.35)]
    [InlineData("Window of Opportunity II", 1.45)]
    public void Window_of_Opportunity_rewards_the_perfect_release(string support, double more)
    {
        if (!HitSupports) return;
        (double Width, int Lost) Shot(string? with, bool perfect)
        {
            var s = WithMana(Leveled("Snipe", with, 1, Still(215, 200, Many)));
            s.PlayerClips = PresetWorldPoe2.Clips;
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), 0.5);
            var (from, to) = s.PerfectWindow!.Value;
            double let = perfect ? from + 0.001 : from - 0.05;
            To(s, 0.51, let);
            s.Handle(Release, let);
            To(s, let + 0.001, let + 3);
            return (to - from, Many - s.MonsterLife(0));
        }
        var (plain, with) = (Shot(null, true), Shot(support, true));
        Assert.Equal(more, with.Lost / (double)plain.Lost, 0.01);
        Assert.Equal(Shot(null, false).Lost, Shot(support, false).Lost);
        // The window itself is 35 % shorter; what comes before it, from the leeway to the last stage, stays.
        int own = GemNamed("Snipe").Effect.Sets![0].Stats["perfect_strike_timing_window_base_ms"];     // times SnipeStretch, as its clip is
        Assert.Equal((own - Math.Max(100, Math.Round(own * 0.65))) / 1000.0 * SnipeStretch, plain.Width - with.Width, 3);
        SupportProof.Of(support, "perfect_timing_window_ms_+%", "support_window_of_opportunity_perfect_timing_damage_+%_final");
    }

    // ---- Volt ----

    [Fact]
    public void Volt_gathers_on_the_way_and_goes_with_the_shot()
    {
        if (!HitSupports) return;
        // The player walks so many cells and back, then shoots: the charge before and after, what the struck monster and one aside lose.
        (int Charge, int After, int Lost, int Aside) Shot(string? with, int cells)
        {
            var s = WithMana(Leveled("Snipe", with, 1, Still(215, 200, Many), Still(227, 212, Many)));
            double at = 0.5;
            if (cells > 0) { at = WalkBy(s, -cells, at); at = WalkBy(s, cells, at); }
            Assert.Equal(200, s.PlayerCellAt(at).X);
            int Charge(double t) => (int)WornStats.Call(s, "VoltaicCharge", First, t)!;
            int before = Charge(at);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 215, 200), at);
            s.Handle(Release, at + 0.02);
            To(s, at + 0.03, at + 3);
            return (before, Charge(at + 3), Many - s.MonsterLife(0), Many - s.MonsterLife(1));
        }
        var none = Shot("Volt", 0);
        Assert.Equal((0, 0), (none.Charge, none.After));
        var plain = Shot(null, 0);
        Assert.Equal((plain.Lost, 0), (none.Lost, none.Aside));
        // Four for a metre of ten cells, 1 % of the damage for each.
        var half = Shot("Volt", 25);
        Assert.InRange(half.Charge, 19, 21);
        Assert.Equal(1 + half.Charge / 100.0, half.Lost / (double)plain.Lost, 0.01);
        Assert.Equal((0, 0), (half.After, half.Aside));
        // Forty at most, and with forty the arrow chains.
        var full = Shot("Volt", 70);
        Assert.Equal((40, 0), (full.Charge, full.After));
        Assert.Equal(1.4, full.Lost / (double)plain.Lost, 0.01);
        Assert.True(full.Aside > 0);
        SupportProof.Of("Volt", "support_static_charge_charge_gain_per_metre", "support_static_charge_%_damage_gained_as_lightning_per_10_charge",
            "support_static_charge_maximum_charge", "support_static_charge_X_chains_per_40_charge");
    }

    // ---- Frenzied Riposte ----

    [Fact]
    public void Frenzied_Riposte_takes_the_Parried_debuff_for_a_Frenzy_Charge()
    {
        if (!HitSupports) return;
        (int Charges, bool Parried) Fight(string? support, bool parried)
        {
            var s = WithMana(Leveled("Mace Strike", support, 1, Still(205, 200, Many)));
            if (parried) SkillsEastWorldPoe2.Parry(s, 0, 0.45, 9);
            Lost(s, 0.5, 1.5);
            return (s.Charges(ChargeTypePoe2.Frenzy, 2), s.MonsterParried(0, 2));
        }
        Assert.Equal((0, true), Fight(null, true));
        Assert.Equal((0, false), Fight("Frenzied Riposte", false));
        Assert.Equal((1, false), Fight("Frenzied Riposte", true));
        SupportProof.Of("Frenzied Riposte", "consume_parry_debuff_on_hit_to_gain_X_frenzy_charges");
    }
}
