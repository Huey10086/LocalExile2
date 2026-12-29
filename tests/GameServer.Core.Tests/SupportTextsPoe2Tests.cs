using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// The parts of the supports' texts that no stat of theirs has, and the last level of those whose values grow with it.
public class SupportTextsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    // ---- Spirit: GrantedEffectsPerLevel ReservationMultiplier (0x1427d1280) ----

    [Theory]
    [InlineData("Skeletal Sniper", "Hulking Minions", 130)]
    [InlineData("Skeletal Sniper", "Essence Harvest", 110)]
    [InlineData("Skeletal Sniper", "Find Weakness", 120)]
    [InlineData("Skeletal Sniper", "Meat Shield I", 100)]
    public void A_minion_reserves_its_spirit_times_the_supports_multiplier(string skill, string support, int percent)
    {
        if (!HitSupports) return;
        Assert.Equal(percent, GemNamed(support).SupportData!.At(1)!.ReservationMultiplier);
        var gem = GemNamed(skill);
        int each = gem.At(20)!.Combat!.Reservation;
        Assert.True(each > 0);
        int Reserved(params string[] supports)
        {
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch,
                [new(gem.Hash, 20, 0), .. supports.Select((n, k) => new SavedGem(GemNamed(n).Hash, 1, 0, k))], [Still(400, 200, Many)]);
            s.CombatRules = true;
            for (double t = 0.02; t < 1.5; t += Frame) s.Tick(t);
            Assert.NotEmpty(s.MinionIds);
            return s.SpiritReserved;
        }
        int plain = Reserved(), minions = plain / each;
        Assert.True(minions > 0 && plain == each * minions, $"{plain} of {each}");
        Assert.Equal(each * percent / 100 * minions, Reserved(support));
        // Two multiply: 1.3 x 1.1.
        if (support == "Hulking Minions") Assert.Equal(each * 14300 / 10000 * minions, Reserved(support, "Essence Harvest"));
    }

    [Fact]
    public void A_curse_in_blasphemy_and_heightened_curse_reserve_in_the_record_as_on_the_server()
    {
        if (!HitSupports) return;
        var (blasphemy, enfeeble, heightened) = (GemNamed("Blasphemy"), GemNamed("Enfeeble"), GemNamed("Heightened Curse"));
        int plain = InstanceGemsPoe2.PanelSpiritCost(blasphemy, 20, [(enfeeble, 20)]);
        Assert.True(plain > 0);
        Assert.Equal(plain * 140 / 100, InstanceGemsPoe2.PanelSpiritCost(blasphemy, 20, [(enfeeble, 20), (heightened, 1)]));
    }

    // ---- The last level ----

    [Theory]
    [InlineData("Vanguard I", 146, 400)]
    [InlineData("Vanguard II", 146, 600)]
    public void Vanguard_guards_at_its_last_level(string support, int light, int heavy)
    {
        if (!HitSupports) return;
        Assert.Equal(40, GemNamed(support).SupportData!.MaxLevel);
        VanguardGuards(support, 40, light, heavy);
        // 10 % more mana at the first level, none at the last: what a use takes.
        int Paid(int? level)
        {
            var gem = GemNamed("Shield Wall");
            var s = Leveled(gem.Name, level is null ? null : support, level ?? 1, Still(205, 200, Many));
            int before = (int)Hidden(s, "_playerMana")!;
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            return before - (int)Hidden(s, "_playerMana")!;
        }
        int plain = Paid(null);
        Assert.True(plain >= 10, $"{plain}");
        Assert.Equal(plain * 1.1, Paid(1), 1.0);
        Assert.Equal(plain, Paid(40));
        SupportProof.At(support, 40, SupportProof.Cost);
    }

    [Fact]
    public void Perpetual_Charge_costs_no_more_mana_at_its_last_level()
    {
        if (!HitSupports) return;
        var barrage = GemNamed("Barrage");
        int Cost(int? level) => InstanceGemsPoe2.SupportedCombat(barrage, 20, level is { } l ? [(GemNamed("Perpetual Charge"), l)] : [])!.Mana;
        int plain = Cost(null);
        Assert.True(plain > 5);
        Assert.Equal((plain * 130 / 100, plain), (Cost(1), Cost(3)));
        (int Left, int Repeats) Fight(double roll)
        {
            var s = Leveled("Barrage", "Perpetual Charge", 3, Still(205, 200, Many));
            s.ChargeRandom = new At(roll);
            s.GainCharges(ChargeTypePoe2.Frenzy, 2, 0.45);
            s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 1.5);
            return (s.Charges(ChargeTypePoe2.Frenzy, 1.5), s.ReadiedAttackRepeats(1.5));
        }
        var (kept, spent) = (Fight(0.24), Fight(0.26));
        Assert.Equal((2, 0), (kept.Left, spent.Left));
        Assert.True(kept.Repeats > 0 && kept.Repeats == spent.Repeats);
        SupportProof.At("Perpetual Charge", 3, "charge_skip_consume_chance_%", SupportProof.Cost);
    }

    // ---- What the distance does ----

    // "further than 7 metres from you, scaling down to no bonus at 3.5 metres or closer"; "within 1 metre of you, scaling down
    // to no bonus at 3.5 metres or further". That the way between is even is ours (the client has no calculator for it).
    [Theory]
    [InlineData("Longshot I", 25)]
    [InlineData("Longshot II", 35)]
    [InlineData("Close Combat I", 20)]
    [InlineData("Close Combat II", 30)]
    public void The_distance_scales_the_damage(string support, int most)
    {
        if (!HitSupports) return;
        double metre = InstanceSessionPoe2.AreaCells(10);
        bool far = support.StartsWith("Longshot");
        double last = double.NaN;
        foreach (double metres in new[] { 0.9, 2.2, 3.4, 3.6, 5.2, 6.8, 7.2, 9 })
        {
            int x = 200 + (int)Math.Round(metres * metre);
            double real = (x - 200) / metre;
            double share = far ? Math.Clamp((real - 3.5) / 3.5, 0, 1) : Math.Clamp((3.5 - real) / 2.5, 0, 1);
            double ratio = Shoot("Electrocuting Arrow", support, Still(x, 200, Many)).Lost[0] / (double)Shoot("Electrocuting Arrow", null, Still(x, 200, Many)).Lost[0];
            output.WriteLine($"{real:0.00} m: {ratio:0.000}, {1 + share * most / 100.0:0.000}");
            Assert.Equal(1 + share * most / 100.0, ratio, 0.01);
            if (!double.IsNaN(last)) Assert.True(far ? ratio >= last - 0.01 : ratio <= last + 0.01);
            last = ratio;
        }
        SupportProof.Of(support, far ? "support_far_combat_attack_damage_+%_final_from_distance" : "support_close_combat_attack_damage_+%_final_from_distance");
    }

    [Fact]
    public void A_shot_at_the_ground_lands_where_it_is_aimed_beyond_sixty_cells()
    {
        if (!HitSupports) return;
        foreach (int cells in new[] { 50, 83, 140 })
            Assert.True(Shoot("Electrocuting Arrow", null, Still(200 + cells, 200, Many)).Lost[0] > 0, $"{cells} cells");
    }

    [Theory]
    [InlineData("Frostbolt", 10)]
    [InlineData("Arc", 10)]
    [InlineData("Lightning Arrow", 20)]
    [InlineData("Lightning Arrow", 60)]   // beyond its own distance limit of 30, which does nothing alone (0x141c13ab7)
    public void Knockback_comes_with_every_skill_that_hits(string skill, int cells)
    {
        if (!HitSupports) return;
        Assert.Equal(0, PushedBy(skill, null, cells), 1);
        Assert.InRange(PushedBy(skill, "Knockback", cells), Poe2Knockback.Cells(40) - 1, Poe2Knockback.Cells(40) + 1);
    }

    // Ice Nova: 50 % farther beside the player, 90 % less at 20 cells and beyond; the support's limit makes that 50 cells.
    [Theory]
    [InlineData(5)]
    [InlineData(12)]
    [InlineData(18)]
    public void Ice_Nova_pushes_less_with_the_distance(int cells)
    {
        if (!HitSupports) return;
        static double Of(double cells, double limit) => 50 - 140 * Math.Min(1, cells * cells / (limit * limit));
        Assert.InRange(PushedBy("Ice Nova", null, cells), Poe2Knockback.Cells((int)Of(cells, 20)) - 1, Poe2Knockback.Cells((int)Of(cells, 20)) + 1);
        double both = ((1 + Of(cells, 50) / 100) * 1.4 - 1) * 100;
        Assert.InRange(PushedBy("Ice Nova", "Knockback", cells), Poe2Knockback.Cells((int)both) - 1, Poe2Knockback.Cells((int)both) + 1);
        if (cells == 18) SupportProof.Of("Knockback", "generic_knockback_distance_limit");
    }

    // ---- The conditions, brought about by what the text says and not by a field ----

    [Fact]
    public void A_hit_meets_the_conditions_at_the_edges_of_the_texts()
    {
        if (!HitSupports) return;
        var s = Equipped("Mace Strike", null, []);
        bool Has(string condition) => s.HitConditionsOn(0).Contains(condition);
        // Low Life: 35 %.
        s.LeaveMonsterLife(0, (int)(Many * 0.36)); Assert.False(Has(SupportsPoe2.Conditions.TargetLowLife));
        s.LeaveMonsterLife(0, (int)(Many * 0.34)); Assert.True(Has(SupportsPoe2.Conditions.TargetLowLife));
        Assert.True(Has(SupportsPoe2.Conditions.TargetLessLife));
        Assert.False(Has(SupportsPoe2.Conditions.TargetMoreLife));
        int full = s.PlayerLife;
        WornStats.Set(s, "_playerLife", (int)(full * 0.36)); Assert.False(Has(SupportsPoe2.Conditions.UserLowLife));
        WornStats.Set(s, "_playerLife", (int)(full * 0.33)); Assert.True(Has(SupportsPoe2.Conditions.UserLowLife));
        Assert.True(Has(SupportsPoe2.Conditions.TargetMoreLife));
        // "above 90% of your maximum Mana".
        int mana = (int)Hidden(s, "_maximumMana")!;
        WornStats.Set(s, "_playerMana", (int)(mana * 0.92) + 1); Assert.True(Has(SupportsPoe2.Conditions.UserHighMana));
        WornStats.Set(s, "_playerMana", (int)(mana * 0.89)); Assert.False(Has(SupportsPoe2.Conditions.UserHighMana));
    }

    [Fact]
    public void A_melee_strike_is_remembered_for_eight_seconds()
    {
        if (!HitSupports) return;
        var s = Equipped("Mace Strike", null, []);
        Assert.DoesNotContain(SupportsPoe2.Conditions.MeleeHit8, s.HitConditionsOn(0));
        double hit = Strike(s, 0.5, 3);
        Assert.False(double.IsNaN(hit));
        foreach (var (after, four, eight) in new[] { (3.5, true, true), (4.5, false, true), (7.5, false, true), (8.5, false, false) })
        {
            s.Tick(hit + after);
            var met = s.HitConditionsOn(0);
            Assert.Equal((four, eight), (met.Contains(SupportsPoe2.Conditions.MeleeHit4), met.Contains(SupportsPoe2.Conditions.MeleeHit8)));
            Assert.DoesNotContain(SupportsPoe2.Conditions.ProjectileAttackHit8, met);
        }
    }

    [Fact]
    public void A_travel_skill_takes_the_time_of_Stoicism()
    {
        if (!HitSupports) return;
        var travel = Player().First(g => g.Name == "Leap Slam");
        var s = Equipped("Mace Strike", "Stoicism I", [travel.Name]);
        To(s, 0.5, 6);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 5, 0), 6);
        Assert.Equal(6, (double)Hidden(s, "_noFearFrom")!, 2);
    }

    // ---- Electrocution, the other half of Innervate's and Thrill of the Kill's texts ----

    [Fact]
    public void Innervate_comes_with_an_electrocution_too()
    {
        if (!HitSupports) return;
        // The time of the first gain and whether the monster was electrocuted then; nothing shocks here.
        (double Gain, bool Held) Fight(params string[] supports)
        {
            var arc = GemNamed("Arc");
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Sorceress,
                [new(arc.Hash, 20, 0), .. supports.Select((n, k) => new SavedGem(GemNamed(n).Hash, 1, 0, k))], [Still(208, 200, 2_000)]);
            s.CombatRules = true;
            s.StunBar = true;
            s.BonusPlayerStats["shock_chance_+%"] = -100;
            s.Arrange("mana", 0.01, "on");
            for (double t = 0.02; t < 30; t += 0.02)
            {
                if ((int)Math.Round(t * 50) % 60 == 0)
                {
                    s.LeaveMonsterLife(0, 2_000);
                    s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 208, 200), t);
                    s.Handle(Release, t + 0.01);
                }
                s.Tick(t);
                if (s.PassiveStatBag().GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_lightning") == 25) return (t, s.MonsterElectrocuted(0, t));
            }
            return (double.NaN, false);
        }
        Assert.True(double.IsNaN(Fight("Innervate").Gain));
        Assert.True(Fight("Innervate", "Electrocute").Held);
    }

    // "Supported Skills fire Projectiles in a circle": the client gives each projectile the same share of a full turn, the
    // first along the aim (0x141d13b10). A monster behind the player is hit only with the support.
    [Theory]
    [InlineData("Lightning Arrow", "Nova Projectiles", 0)]
    [InlineData("Lightning Arrow", "Burst Nova", 6)]
    [InlineData("Spark", "Nova Projectiles", 0)]
    [InlineData("Spark", "Burst Nova", 6)]
    public void A_nova_fires_its_projectiles_in_a_circle(string skill, string support, int more)
    {
        if (!HitSupports) return;
        double[] Angles(string? with)
        {
            // Burst Nova brings its own projectiles; Nova Projectiles needs the skill's, so both runs get Multishot II's two.
            string[] all = with is null ? ["Multishot II"] : ["Multishot II", with];
            var s = EquippedWith(skill, all, 1, Still(300, 300, Many));
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 60, 0), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 2.5 && s.LastRelease is null; t += Frame) s.Tick(t);
            var (release, points) = s.LastRelease!.Value;
            double aim = Math.Atan2(release.Target.Y - release.Spawn.Y, release.Target.X - release.Spawn.X);
            return [.. points.Select(p => ((Math.Atan2(p.Y - release.Spawn.Y, p.X - release.Spawn.X) - aim) / Math.Tau + 2.0001) % 1 - 0.0001)];
        }
        var plain = Angles(null);
        var nova = Angles(support);
        Assert.True(plain.Length >= 3);
        Assert.Equal(plain.Length + more, nova.Length);
        Assert.All(plain, a => Assert.True(a is < 0.25 or > 0.75, $"{a}"));       // a fan stays before the player
        for (int k = 0; k < nova.Length; k++) Assert.Equal((double)k / nova.Length, nova[k], 3);
        SupportProof.Of(support, more > 0 ? ["projectiles_nova", "number_of_additional_projectiles"] : ["projectiles_nova"]);
    }

    // ---- supports whose rule was there and had no fight of its own ----

    [Fact]
    public void Focused_Curse_halves_the_time_until_the_curse_lands()
    {
        if (!HitSupports) return;
        double Lands(string? support)
        {
            var s = Leveled("Enfeeble", support, 1, Still(205, 200, Many));
            s.Arrange("mana", 0.49, "on");
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 6; t += Frame) { s.Tick(t); if (s.MonsterDamageMore(0, t) < 0.999) return t; }
            return double.NaN;
        }
        double delay = GemNamed("Enfeeble").At(20)!.Combat!.Stat("curse_delay_duration_ms", 0) / 1000.0;
        Assert.True(delay > 0.5, $"{delay}");
        Assert.Equal(delay / 2, Lands(null) - Lands("Focused Curse"), 1);
        SupportProof.Of("Focused Curse", "support_focus_curse_curse_delay_+%_final");
    }

    [Fact]
    public void Heightened_Curse_magnifies_the_curse()
    {
        if (!HitSupports) return;
        double Less(string? support)
        {
            var s = WithMana(Leveled("Enfeeble", support, 1, Still(205, 200, Many)));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 4);
            return 1 - s.MonsterDamageMore(0, 4);
        }
        double plain = Less(null);
        Assert.True(plain > 0.05, $"{plain}");
        Assert.InRange(Less("Heightened Curse") / plain, 1.2, 1.3);
        SupportProof.Of("Heightened Curse", "curse_effect_+%");
    }

    [Theory]
    [InlineData(MonsterRarity.Normal)]
    [InlineData(MonsterRarity.Unique)]
    public void Potent_Exposure_takes_more_resistance(MonsterRarity rarity)
    {
        if (!HitSupports) return;
        int Exposed(params string[] supports)
        {
            var s = EquippedWith("Seismic Cry", supports, 1, Still(205, 200, Many, rarity));
            s.Arrange("mana", 0.49, "on");
            s.Handle(PresetWorldPoe2.UseAt(First, 205, 200), 0.5);
            s.Handle(Release, 0.52);
            int most = 0;
            for (double t = 0.53; t < 3; t += Frame) { s.Tick(t); most = Math.Max(most, s.MonsterExposure(0, Poe2DamageType.Cold, t)); }
            return most;
        }
        Assert.Equal(0, Exposed("Potent Exposure"));
        int plain = Exposed("Exposing Cry");
        Assert.True(plain > 0);
        Assert.Equal((int)Math.Round(plain * 1.3, MidpointRounding.AwayFromZero), Exposed("Exposing Cry", "Potent Exposure"));
        SupportProof.Of("Potent Exposure", "exposure_effect_+%");
    }

    // Frost Bomb lays an exposure of its own, 50 % after its last pulse: the support makes that stronger too.
    [Fact]
    public void Potent_Exposure_makes_the_supported_skills_own_exposure_stronger()
    {
        if (!HitSupports) return;
        int Exposed(params string[] supports)
        {
            var s = EquippedWith("Frost Bomb", supports, 1, Still(205, 200, Many));
            s.Arrange("mana", 0.49, "on");
            s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), 0.5);
            s.Handle(Release, 0.52);
            int most = 0;
            for (double t = 0.53; t < 8; t += Frame) { s.Tick(t); most = Math.Max(most, s.MonsterExposure(0, Poe2DamageType.Fire, t)); }
            return most;
        }
        var (plain, stronger) = (Exposed(), Exposed("Potent Exposure"));
        Assert.True((plain, stronger) == (50, 65), $"{plain} % alone, {stronger} % with the support");
    }

    [Fact]
    public void Infusion_Inhibitor_keeps_the_infusion_and_deals_more_with_one()
    {
        if (!HitSupports) return;
        (double Dealt, int Left) Cast(string? support, int infusions)
        {
            var s = Leveled("Ice Nova", support, 1, Still(205, 200, Many));
            s.Arrange("mana", 0.49, "on");
            if (infusions > 0) _ = s.GainInfusion(InfusionPoe2.Cold, infusions, 0.49).Count();
            return (Hit(s, 0.5), s.Infusions(InfusionPoe2.Cold));
        }
        var plain = Cast(null, 0);
        Assert.Equal(0, Cast(null, 1).Left);
        Assert.Equal(plain.Dealt, Cast("Infusion Inhibitor", 0).Dealt, 1.5);
        var kept = Cast("Infusion Inhibitor", 1);
        Assert.Equal(1, kept.Left);
        Assert.Equal(1.15, kept.Dealt / plain.Dealt, 2);
        SupportProof.Of("Infusion Inhibitor", "cannot_consume_infusions", "support_infusion_inhibitor_damage_+%_final_if_you_have_infusion");
    }

    // The damage a hit gains as fire comes as cold: a monster that fire cannot hurt takes it, one that cold cannot does not.
    [Fact]
    public void Embitter_turns_what_is_gained_as_fire_into_cold()
    {
        if (!HitSupports) return;
        double Fight(string resistance, params string[] supports) => Hit(WithMana(EquippedWith("Mace Strike", supports, 1, Still(205, 200, Many) with
        {
            Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { [resistance] = 100 }),
        })), 0.5);
        const string Fire = "base_fire_damage_resistance_%", Cold = "base_cold_damage_resistance_%";
        double none = Fight(Cold);
        Assert.InRange(Fight(Cold, "Fire Attunement") / none, 1.23, 1.27);
        Assert.InRange(Fight(Fire, "Fire Attunement") / none, 0.98, 1.08);     // the most a monster resists is less than all
        // Fire Attunement halves the skill's cold damage, and so what it now gains.
        Assert.InRange(Fight(Fire, "Fire Attunement", "Embitter") / none, 1.115, 1.135);
        Assert.InRange(Fight(Cold, "Fire Attunement", "Embitter") / none, 1.02, 1.045);
        SupportProof.Of("Embitter", "all_damage_gained_as_cold_instead");
    }

    [Theory]
    [InlineData("Mace Strike", 1.3)]
    [InlineData("Ice Nova", 0)]
    [InlineData("Essence Drain", 0)]
    public void Pure_Brutality_leaves_the_physical_damage_only(string skill, double share)
    {
        if (!HitSupports) return;
        double Fight(string? support) => Hit(WithMana(Leveled(skill, support, 1, Still(205, 200, Many))), 0.5);
        double plain = Fight(null);
        Assert.True(plain > 5, $"{plain}");
        Assert.Equal(share, Fight("Pure Brutality") / plain, 1.5 / plain + 0.005);
        SupportProof.Of("Pure Brutality", skill switch { "Ice Nova" => ["deal_no_elemental_damage"], "Essence Drain" => ["base_deal_no_chaos_damage"], _ => ["support_brutality_physical_damage_+%_final"] });
    }

    [Fact]
    public void Supercritical_makes_the_critical_hits_stronger()
    {
        if (!HitSupports) return;
        double Cast(string? support, double roll)
        {
            var s = WithMana(Leveled("Ice Nova", support, 1, Still(205, 200, Many)));
            s.OffenceCalc = true;
            s.CombatRandom = new Middle(roll);
            return Hit(s, 0.5);
        }
        double hit = Cast(null, 0.999), bonus = Cast(null, 0) / hit - 1;
        Assert.InRange(bonus, 0.9, 1.3);
        Assert.InRange((Cast("Supercritical", 0) / hit - 1) / bonus, 1.72, 1.78);
        SupportProof.Of("Supercritical", "base_critical_strike_multiplier_+");
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, false)]
    [InlineData(MonsterRarity.Magic, false)]
    [InlineData(MonsterRarity.Rare, true)]
    [InlineData(MonsterRarity.Unique, true)]
    public void Culling_Strike_kills_the_rare_and_the_unique_at_little_life(MonsterRarity rarity, bool culls)
    {
        if (!HitSupports) return;
        bool Dies(string? support, int left)
        {
            var s = Armed("Mace Strike", support, rarity: rarity, gemLevel: 1);
            s.LeaveMonsterLife(0, left);
            Strike(s, 0.5, 3, _ => s.MonsterLife(0) < left);
            return s.MonsterLife(0) == 0;
        }
        Assert.False(Dies(null, Many / 100));
        Assert.Equal(culls, Dies("Culling Strike I", Many / 100));
        Assert.False(Dies("Culling Strike I", Many / 2));
        if (culls) SupportProof.Of("Culling Strike I", "culling_strike_vs_rare_or_unique_enemy");
    }

    [Fact]
    public void Nimble_Reload_loads_the_bolts_faster()
    {
        if (!HitSupports) return;
        double Loads(string? support)
        {
            string ammo = PresetWorldPoe2.Gems.Gems.First(g => g.Kind == Poe2Gems.SkillKind && g.CraftingLevel > 0 && AttacksPoe2.ShapeOf(g, g.At(20)?.Combat) == AttackShapePoe2.Ammo).Name;
            return Reloads(WithMana(Leveled(ammo, support, 1, Still(230, 200, Many))));
        }
        double plain = Loads(null), fast = Loads("Nimble Reload");
        Assert.True(plain > 0.2, $"{plain}");
        Assert.InRange(plain / fast, 1.5, 1.62);
        SupportProof.Of("Nimble Reload", "reload_speed_+%");
    }

    // The same through Blasphemy, whose own part makes every value smaller.
    [Fact]
    public void Heightened_Curse_magnifies_the_curse_of_Blasphemy()
    {
        if (!HitSupports) return;
        double Less(bool heightened)
        {
            var gem = GemNamed("Blasphemy");
            List<SavedGem> gems = [new(gem.Hash, 20, 0), new(GemNamed("Enfeeble").Hash, 20, 0, 0)];
            if (heightened) gems.Add(new(GemNamed("Heightened Curse").Hash, 1, 0, 1));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), gems, [Still(205, 200, Many)]);
            s.CombatRules = true;
            To(s, 0.1, 2);
            return 1 - s.MonsterDamageMore(0, 2);
        }
        double plain = Less(false);
        Assert.True(plain > 0.03, $"{plain}");
        Assert.InRange(Less(true) / plain, 1.1, 1.4);       // whole percents of a small value
    }

    // The player's own gains of the skill count for Embitter as well, a spell's and an attack's.
    [Theory]
    [InlineData("Mace Strike")]
    [InlineData("Ice Nova")]
    public void Embitter_takes_the_players_own_gains_too(string skill)
    {
        if (!HitSupports) return;
        double Fight(string? support, int gain)
        {
            var s = EquippedWith(skill, support is null ? [] : [support], 1, Still(205, 200, Many) with
            {
                Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { ["base_fire_damage_resistance_%"] = 75 }),
            });
            s.BonusPlayerStats["non_skill_base_all_damage_%_to_gain_as_fire"] = gain;
            return Hit(WithMana(s), 0.5);
        }
        double none = Fight(null, 0);
        Assert.InRange(Fight(null, 40) / none, 1.02, 1.13);         // a quarter of the fire gets through
        Assert.InRange(Fight("Embitter", 40) / none, 1.37, 1.43);
    }

    [Fact]
    public void Supercritical_makes_an_attacks_critical_hits_stronger()
    {
        if (!HitSupports) return;
        double Bonus(string? support)
        {
            var s = WithMana(Leveled("Mace Strike", support, 1, Still(205, 200, Many)));
            return s.PlayerAttackCriticalBonus(0.5, First);
        }
        Assert.Equal(Bonus(null) + 75, Bonus("Supercritical"), 1.5);
    }

    [Fact]
    public void Deadly_Herald_makes_the_Heralds_damage_more()
    {
        if (!HitSupports) return;
        int Hurt(string? support)
        {
            List<SavedGem> gems = [new(GemNamed("Armour Breaker").Hash, 20, 0), new(GemNamed("Herald of Ice").Hash, 20, 1)];
            if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 1, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [Still(205, 200, 1), Still(214, 200, Many)], new Middle());
            s.CombatRules = true;
            s.CombatRandom = new Middle(0.999);
            s.Arrange("wear", 0.01, HeldFor(GemNamed("Armour Breaker"))!);
            To(s, 0.02, 0.5);
            s.FreezeMonster(0, 10);
            Hit(WithMana(s), 0.5);
            To(s, 1.5, 2.5);
            return Many - s.MonsterLife(1);
        }
        double plain = Hurt(null);
        Assert.True(plain > 20, $"{plain}");
        Assert.Equal(1.3, Hurt("Deadly Herald") / plain, 1.5 / plain + 0.01);
        SupportProof.Of("Deadly Herald", "support_deadly_heralds_damage_+%_final");
    }

    [Fact]
    public void Cadence_speeds_up_with_each_use_and_stops_after_the_sixth()
    {
        if (!HitSupports) return;
        // Each use at the end of the one before, or `apart` seconds after it: how long each took, 0 for one that was refused.
        List<(double At, double Took)> Uses(string? support, double until, double apart = 0)
        {
            var s = WithMana(Leveled("Mace Strike", support, 1, Still(205, 200, Many)));
            var took = new List<(double, double)>();
            double at = 0.5;
            while (at < until)
            {
                s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), at);
                s.Handle(Release, at + 0.02);
                double lasts = Math.Max(0, (double)Hidden(s, "_attackFreeAt")! - at);
                took.Add((at, lasts));
                double next = Math.Max(at + Math.Max(lasts, 0.1) + 0.01, at + apart);
                To(s, at + 0.03, next);
                at = next;
            }
            return took;
        }
        double plain = Uses(null, 0.6)[0].Took;
        Assert.InRange(plain, 0.2, 0.9);          // so that six come within four seconds
        var fast = Uses("Cadence", 20);
        for (int n = 0; n < 6; n++) Assert.Equal(1 + 0.08 * n, plain / fast[n].Took, 0.02);
        double stopped = fast[5].At;
        Assert.All(fast.Where(u => u.At > stopped && u.At < stopped + 9.9), u => Assert.Equal(0, u.Took));
        var after = fast.First(u => u.At > stopped && u.Took > 0);
        Assert.InRange(after.At, stopped + 9.9, stopped + 10.3);
        Assert.Equal(1, plain / after.Took, 0.02);
        // Two seconds apart: only the use before counts, and it never stops.
        var rare = Uses("Cadence", 20, 2.02);
        Assert.All(rare, u => Assert.True(u.Took > 0));
        Assert.Equal(1.08, plain / rare[^1].Took, 0.02);
        SupportProof.Of("Cadence", "support_measured_speed_attack_speed_+%_final_per_stack", "support_measured_speed_maximum_stacks", "support_measured_speed_disabled_ms");
    }

    [Fact]
    public void Armour_Explosion_blasts_when_the_armour_breaks_fully()
    {
        if (!HitSupports) return;
        // What the struck monster and its neighbour lose, with its armour.
        (int Struck, int Beside, int Blasts) Fight(string? support, int armour, int second)
        {
            var s = WithMana(Leveled("Armour Breaker", support, 1, Still(205, 200, Many) with { LevelStats = new(HighLevel, Many, 0, 0, 0, 0, armour) },
                Still(205, second, Many) with { LevelStats = new(HighLevel, Many, 0, 0, 0, 0, 10) }));
            int blasts = 0, life = s.MonsterLife(1);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 2.5; t += Frame) { s.Tick(t); if (s.MonsterLife(1) < life) (blasts, life) = (blasts + 1, s.MonsterLife(1)); }
            Assert.False(s.MonsterArmourFullyBroken(1, 2.5));       // the explosion breaks no armour
            return (Many - s.MonsterLife(0), Many - s.MonsterLife(1), blasts);
        }
        var plain = Fight(null, 10, 210);
        Assert.Equal(0, plain.Beside);
        var with = Fight("Armour Explosion", 10, 210);
        output.WriteLine($"{plain} {with}");
        Assert.Equal(1, with.Blasts);
        Assert.Equal(0, Fight("Armour Explosion", 100_000, 210).Beside);       // not fully broken
        Assert.Equal(0, Fight("Armour Explosion", 10, 225).Beside);           // out of its area
        double own = GemNamed("Armour Breaker").At(20)!.Combat!.Hits[0].Multiplier + 10_000, blast = PresetWorldPoe2.Gems.Triggered("TriggeredArmourExplosionPlayer")!.At(20)!.Combat!.Hits[0].Multiplier + 10_000;
        Assert.InRange(with.Beside / (double)plain.Struck / (blast / own), 0.97, 1.03);
        SupportProof.Of("Armour Explosion", "support_armour_explosion");
    }

    [Theory]
    [InlineData("Imminent Doom", false)]
    [InlineData("Impending Doom", true)]
    public void A_doom_blast_follows_the_end_of_the_curse(string support, bool dies)
    {
        if (!HitSupports) return;
        // When the curse began and ended on the first monster, and when the one beside it was hurt, by how much.
        (double On, double Off, double Hurt, int Lost) Fight(string? with, bool kill)
        {
            var s = WithMana(Leveled("Enfeeble", with, 1, Still(205, 200, Many), Still(212, 200, Many)));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            double on = double.NaN, off = double.NaN, hurt = double.NaN;
            bool dead = false;
            for (double t = 0.53; t < 40; t += Frame)
            {
                s.Tick(t);
                bool cursed = s.MonsterDebuffs(0, t).Count > 0;
                if (cursed && double.IsNaN(on)) on = t;
                if (!double.IsNaN(on) && !cursed && double.IsNaN(off)) off = t;
                if (kill && !dead && t > on + 0.5) { s.Arrange("killall", t, "6"); dead = true; off = t; Assert.Equal(0, s.MonsterLife(0)); Assert.True(s.MonsterLife(1) > 0); }
                if (double.IsNaN(hurt) && s.MonsterLife(1) < Many) hurt = t;
            }
            return (on, off, hurt, Many - s.MonsterLife(1));
        }
        Assert.Equal(0, Fight(null, dies).Lost);
        Assert.Equal(0, Fight(support, !dies).Lost * (dies ? 1 : 0));
        var (on, off, hurt, lost) = Fight(support, dies);
        output.WriteLine($"{on} {off} {hurt} {lost}");
        Assert.InRange(hurt - off, -0.001, dies ? 0.07 : 0.47);
        // Its own damage of level 20, at the middle of the roll. The curse was on both monsters: where it runs out, both blast.
        var damage = PresetWorldPoe2.Gems.Triggered(dies ? "DoomBlastPlayer" : "DoomBlastPlayerTwo")!.At(20)!.Combat!;
        Assert.InRange(lost / (dies ? 1 : 2) / ((damage.BaseMinimum + damage.BaseMaximum) / 2.0), 0.97, 1.03);
        if (dies) SupportProof.Of(support, "trigger_doom_blast_when_target_is_killed");
        else
        {
            var plain = Fight(null, false);
            Assert.Equal(0.4, (off - on) / (plain.Off - plain.On), 0.02);
            SupportProof.Of(support, "trigger_doom_blast_when_curse_is_removed", "support_impending_doom_curse_duration_+%_final", "vicious_hex_explosion_delay_ms_maximum");
        }
    }
}
