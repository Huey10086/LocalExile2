using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit;

namespace GameServer.Core.Tests;

// Supports that take a state off the target for their damage, that leave one there, and that raise the skill's level.
public class SupportConsumePoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData("Mace Strike")]
    [InlineData("Ice Nova")]
    public void Exploit_Weakness_takes_the_broken_armour_for_its_damage(string skill)
    {
        if (!HitSupports) return;
        // Two uses, and whether the armour is still broken between them.
        (int, int, bool) Two(string? support, bool broken)
        {
            var s = WithMana(Leveled(skill, support, 1, Armoured(10)));
            if (broken) BreakFully(s, 0, 0.5);
            int first = Lost(s, 0.5);
            bool still = s.MonsterArmourFullyBroken(0, 2.6);
            s.Arrange("tp", 2.55, "200", "200");
            return (first, Lost(s, 2.6), still);
        }
        var plain = Two(null, true);
        var with = Two("Exploit Weakness", true);
        var whole = Two("Exploit Weakness", false);
        Assert.True(plain.Item3);
        Assert.False(with.Item3);
        Assert.InRange(with.Item1 / (double)plain.Item1, 1.38, 1.42);
        Assert.InRange(whole.Item1 / (double)Two(null, false).Item1, 0.97, 1.03);
        SupportProof.Of("Exploit Weakness", "cannot_break_armour", "support_gem_consume_enemy_fully_broken_armour_to_gain_damage_+%_final");
    }

    [Theory]
    [InlineData("Mace Strike", "Biting Frost I")]
    [InlineData("Ice Nova", "Biting Frost I")]
    [InlineData("Ice Nova", "Biting Frost II")]
    public void Biting_Frost_takes_the_freeze_for_its_damage(string skill, string frost)
    {
        if (!HitSupports) return;
        (int Lost, bool Frozen) Fight(string? support, bool frozen)
        {
            var s = WithMana(Leveled(skill, support, 1, Still(205, 200, Many)));
            if (frozen) s.FreezeMonster(0, 60);
            Assert.Equal(frozen, s.IsMonsterFrozen(0, 0.5));
            return (Lost(s, 0.5), s.IsMonsterFrozen(0, 2.5));
        }
        var plain = Fight(null, true);
        var with = Fight(frost, true);
        Assert.True(plain.Frozen);
        Assert.False(with.Frozen);
        Assert.InRange(with.Lost / (double)plain.Lost, 1.38, 1.42);
        Assert.InRange(Fight(frost, false).Lost / (double)Fight(null, false).Lost, 0.97, 1.03);
        // It builds up no freeze.
        bool Freezes(string? support)
        {
            var s = WithMana(Leveled("Ice Nova", support, 1, Still(205, 200, 4_000)));
            for (double t = 0.5; t < 20 && s.MonsterLife(0) > 0; t += 1)
            {
                s.Arrange("tp", t, "200", "200");
                Lost(s, t, 0.9);
                if (s.IsMonsterFrozen(0, t + 0.9)) return true;
            }
            return false;
        }
        Assert.True(Freezes(null));
        Assert.False(Freezes(frost));
        SupportProof.Of(frost, "never_freeze", "support_active_skill_consume_enemy_freeze_to_gain_damage_+%_final");
    }

    // KeywordPopups Freeze: consumed once, "1 additional time from Rare enemies before being removed, or 2 additional times from Unique".
    [Theory]
    [InlineData("Ice Nova", "Biting Frost I", MonsterRarity.Normal, 1)]
    [InlineData("Ice Nova", "Biting Frost I", MonsterRarity.Magic, 1)]
    [InlineData("Ice Nova", "Biting Frost I", MonsterRarity.Rare, 2)]
    [InlineData("Ice Nova", "Biting Frost II", MonsterRarity.Unique, 3)]
    [InlineData("Mace Strike", "Biting Frost I", MonsterRarity.Unique, 3)]
    [InlineData("Snap", null, MonsterRarity.Normal, 1)]
    [InlineData("Snap", null, MonsterRarity.Rare, 2)]
    [InlineData("Snap", null, MonsterRarity.Unique, 3)]
    public void A_stronger_enemys_freeze_is_consumed_more_often(string skill, string? support, MonsterRarity rarity, int times)
    {
        if (!HitSupports) return;
        var s = WithMana(Leveled(skill, support, 1, Still(205, 200, Many, rarity)));
        s.FreezeMonster(0, 200);
        int uses = 0;
        for (double t = 0.5; uses < 6 && s.IsMonsterFrozen(0, t); t += 8, uses++)
        {
            s.Arrange("tp", t, "200", "200");
            Assert.True(Lost(s, t + 0.1, 3) > 0);
        }
        Assert.Equal(times, uses);
    }

    [Theory]
    [InlineData("Mark for Death I", 1.3)]
    [InlineData("Mark for Death II", 1.4)]
    public void Mark_for_Death_breaks_more_of_the_marked(string support, double more)
    {
        if (!HitSupports) return;
        int Broken(string? with, bool marked)
        {
            var s = Marked("Armour Breaker", with, marked, Armoured(1_000_000));
            return After(s, x => 1_000_000 - x.MonsterArmour(0, 9));
        }
        double plain = Broken(null, true);
        Assert.InRange(Broken(support, true) / plain, more - 0.01, more + 0.01);
        Assert.Equal(plain, Broken(support, false));
        SupportProof.Of(support, "marked_enemy_armour_break_taken_+%");
    }

    // The first skill beside Sniper's Mark with the support; the mark is on the monster at 5.
    static InstanceSessionPoe2 Marked(string skill, string? support, bool marked, params Poe2Monster[] monsters)
    {
        var gem = GemNamed(skill);
        List<SavedGem> gems = [new(gem.Hash, 20, 0), new(GemNamed("Freezing Mark").Hash, 20, 1)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 1, 0));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), gems, monsters, new Middle());
        s.CombatRules = true;
        s.CombatRandom = new Middle(0.999);
        if (HeldFor(gem) is { } weapon) s.Arrange("wear", 0.01, weapon);
        s.Arrange("mana", 0.4, "on");
        if (marked)
        {
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
        }
        To(s, 0.53, 5);
        Assert.Equal(marked, s.MonsterDebuffs(0, 5).Count > 0);
        return s;
    }

    [Theory]
    [InlineData("Mark of Siphoning I", false)]
    [InlineData("Mark of Siphoning II", true)]
    public void Mark_of_Siphoning_leeches_from_the_marked(string support, bool life)
    {
        if (!HitSupports) return;
        // What the player got back of life and of mana, and what the hit dealt.
        (int Life, int Mana, int Dealt) Fight(string? with, bool marked)
        {
            var s = Marked("Mace Strike", with, marked, Still(205, 200, Many));
            Put(s, "_playerLife", 100);
            Put(s, "_playerMana", 100);
            int lost = After(s, x => Many - x.MonsterLife(0));
            return ((int)Hidden(s, "_playerLife")!, (int)Hidden(s, "_playerMana")!, lost);
        }
        var plain = Fight(null, true);
        var with = Fight(support, true);
        output.WriteLine($"{plain} {with}");
        Assert.InRange((with.Mana - plain.Mana) / (with.Dealt * 0.08), 0.9, 1.1);
        if (life) Assert.InRange((with.Life - plain.Life) / (with.Dealt * 0.08), 0.9, 1.1); else Assert.InRange(with.Life - plain.Life, -2, 2);
        Assert.InRange(Fight(support, false).Mana - Fight(null, false).Mana, -1, 1);
        if (life) SupportProof.Of(support, "marked_enemies_leech_physical_attack_damage_taken_as_mana_to_you_permyriad", "marked_enemies_leech_physical_attack_damage_taken_as_life_to_you_permyriad");
        else SupportProof.Of(support, "marked_enemies_leech_physical_attack_damage_taken_as_mana_to_you_permyriad");
    }

    [Theory]
    [InlineData("Fire Exposure", "Fireball", "inflict_exposure_for_x_ms_on_ignite", "ignited")]
    [InlineData("Cold Exposure", "Ice Nova", "support_apply_exposure_for_X_ms_on_freeze", "frozen")]
    [InlineData("Lightning Exposure", "Spark", "inflict_exposure_for_x_ms_on_shock", "shocked")]
    public void An_exposure_support_exposes_what_its_skill_afflicts(string support, string skill, string stat, string ailment)
    {
        if (!HitSupports) return;
        // How long the monster was exposed to every element after the ailment came, and by how much.
        (double Seconds, int Percent, bool Before) Fight(string? with)
        {
            var s = WithMana(Leveled(skill, with, 1, Still(205, 200, 4_000)));
            Put(s, "_random", new Middle(0.001));      // every chance to ignite and to shock comes true
            double from = double.NaN, until = double.NaN;
            int percent = 0;
            bool before = false;
            for (double t = 0.5; t < 40; t += Frame)
            {
                if (double.IsNaN(from) && (int)((t - 0.5) / Frame) % 30 == 0 && s.MonsterLife(0) > 0)
                {
                    s.Arrange("tp", t, "200", "200");
                    s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), t);
                    s.Handle(Release, t + 0.01);
                }
                s.Tick(t + 0.02);
                bool exposed = s.MonsterExposure(0, Poe2DamageType.Fire, t + 0.02) > 0;
                if (exposed && double.IsNaN(from))
                {
                    from = t;
                    percent = s.MonsterExposure(0, Poe2DamageType.Fire, t + 0.02);
                    Assert.Equal(percent, s.MonsterExposure(0, Poe2DamageType.Cold, t + 0.02));
                    Assert.Equal(percent, s.MonsterExposure(0, Poe2DamageType.Lightning, t + 0.02));
                    before = s.BuffsOn(s.MonsterId(0)).Contains(ailment);
                    output.WriteLine($"{t}: {string.Join(", ", s.BuffsOn(s.MonsterId(0)))}, life {s.MonsterLife(0)}");
                }
                if (exposed) until = t;
            }
            return (until - from, percent, before);
        }
        Assert.Equal(0, Fight(null).Percent);
        var with = Fight(support);
        output.WriteLine($"{with}");
        Assert.True(with.Before, with.ToString());
        Assert.Equal(InstanceSessionPoe2.ExposurePercent, with.Percent);
        Assert.True(with.Seconds >= 7.9, $"{with.Seconds}");     // a later ailment renews it
        SupportProof.Of(support, stat);
    }

    [Theory]
    [InlineData("Cold Mastery", "Ice Nova", "cold")]
    [InlineData("Fire Mastery", "Fireball", "fire")]
    [InlineData("Lightning Mastery", "Spark", "lightning")]
    [InlineData("Chaos Mastery", "Essence Drain", "chaos")]
    [InlineData("Physical Mastery", "Bone Cage", "physical")]
    public void A_mastery_gives_its_skills_one_level_more(string support, string skill, string element)
    {
        if (!HitSupports) return;
        InstanceSessionPoe2 At(int level, string? with)
        {
            var gem = GemNamed(skill);
            List<SavedGem> gems = [new(gem.Hash, level, 0)];
            if (with is not null) gems.Add(new(GemNamed(with).Hash, 1, 0, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), gems, [Still(skill == "Bone Cage" ? 217 : 205, 200, Many)], new Middle());      // the cage strikes who touches its ring
            s.CombatRules = true;
            s.CombatRandom = new Middle(0.999);
            return WithMana(s);
        }
        Assert.Equal(20, At(19, support).GemLevelInUse(0));
        Assert.Equal(19, At(19, null).GemLevelInUse(0));
        double Dealt(InstanceSessionPoe2 s)
        {
            if (skill != "Bone Cage") return Lost(s, 0.5, 3);
            // Cast at the ground: a monster aimed at comes, and is off the ring before its spikes are up.
            s.Handle(PresetWorldPoe2.UseAt(First, 17, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 3.5);
            return Many - s.MonsterLife(0);
        }
        double higher = Dealt(At(20, null)), lower = Dealt(At(19, null));
        Assert.True(higher > lower && lower > 0, $"{higher} {lower}");
        Assert.InRange(Dealt(At(19, support)) / higher, 0.995, 1.005);
        string other = element == "cold" ? "Fireball" : "Ice Nova";     // of another element: no level
        var foreign = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed(other)), [new(GemNamed(other).Hash, 19, 0), new(GemNamed(support).Hash, 1, 0, 0)], [Still(205, 200, Many)], new Middle());
        Assert.Equal(19, foreign.GemLevelInUse(0));
        SupportProof.Of(support, $"supported_{element}_skill_gem_level_+");
    }

    [Theory]
    [InlineData("Mace Strike")]
    [InlineData("Ice Nova")]
    public void Blazing_Critical_burns_the_attacks_after_a_critical_hit(string skill)
    {
        if (!HitSupports) return;
        // The attacks' gain while and after the buff, without and with a critical hit.
        (int During, int After) Fight(string? support, double roll)
        {
            var s = WithMana(Leveled(skill, support, 1, Still(205, 200, Many)));
            s.CombatRandom = new Middle(roll);
            Lost(s, 0.5, 1.5);
            int during = s.CombatStats(2).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_fire_with_attacks");
            To(s, 2, 8);
            return (during, s.CombatStats(8).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_fire_with_attacks"));
        }
        Assert.Equal((0, 0), Fight(null, 0));
        Assert.Equal((0, 0), Fight("Blazing Critical", 0.999));
        Assert.Equal((15, 0), Fight("Blazing Critical", 0));
        // And the next attack has it.
        if (skill == "Mace Strike")
        {
            int Second(string? support)
            {
                var s = WithMana(Leveled(skill, support, 1, Still(205, 200, Many)));
                s.CombatRandom = new Middle(0);
                Lost(s, 0.5, 1.5);
                return Lost(s, 2);
            }
            Assert.InRange(Second("Blazing Critical") / (double)Second(null), 1.13, 1.17);
        }
        SupportProof.Of("Blazing Critical", "support_blazing_crits_gain_%_fire_damage_with_attacks_on_critical_hit", "support_blazing_crits_base_duration_ms");
    }

    [Fact]
    public void Overpowering_Fury_gives_physical_damage_after_a_heavy_stun()
    {
        if (!HitSupports) return;
        const string Stat = "non_skill_base_all_damage_%_to_gain_as_physical";
        (int During, int After) Fight(string? support, bool stuns)
        {
            var s = Armed("Boneshatter", support);
            if (stuns) NearlyStunned(s);
            double hit = Strike(s, 0.5, 2.5);
            Assert.False(double.IsNaN(hit));
            To(s, 2.5, 4);
            int during = s.PassiveStatBag().GetValueOrDefault(Stat);
            To(s, 4, hit + 5.2);
            return (during, s.PassiveStatBag().GetValueOrDefault(Stat));
        }
        Assert.Equal((0, 0), Fight(null, true));
        Assert.Equal((0, 0), Fight("Overpowering Fury", false));
        Assert.Equal((25, 0), Fight("Overpowering Fury", true));
        // What it is worth.
        int Damage(int gain)
        {
            var s = Armed("Mace Strike", null);
            s.BonusPlayerStats[Stat] = gain;
            Strike(s, 0.5, 2.5);
            return Many - s.MonsterLife(0);
        }
        Assert.Equal(1.25, Damage(25) / (double)Damage(0), 0.02);
        SupportProof.Of("Overpowering Fury", "support_fury_buff_grant_%_added_physical_damage", "support_fury_base_buff_duration");
    }

    [Fact]
    public void Ritualistic_Curse_takes_longer_and_covers_more()
    {
        if (!HitSupports) return;
        // When the curse lands, and whether it reaches a monster so far from its middle.
        (double At, bool Reaches) Lands(string? support, int far)
        {
            var s = WithMana(Leveled("Enfeeble", support, 1, Still(205, 200, Many), Still(205, 200 + far, Many)));
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 6; t += 0.01) { s.Tick(t); if (s.MonsterDebuffs(0, t).Count > 0) return (t, s.MonsterDebuffs(1, t).Count > 0); }
            return (double.NaN, false);
        }
        double delay = GemNamed("Enfeeble").At(20)!.Combat!.Stat("curse_delay_duration_ms", 0) / 1000.0;
        Assert.Equal(delay * 0.3, Lands("Ritualistic Curse", 5).At - Lands(null, 5).At, 0.03);
        // The furthest that is reached: a circle of half as much area more.
        int Furthest(string? support) => Enumerable.Range(5, 60).Last(d => Lands(support, d).Reaches);
        double plain = Furthest(null), with = Furthest("Ritualistic Curse");
        output.WriteLine($"{plain} {with}");
        Assert.InRange(with / plain, Math.Sqrt(1.5) - 0.05, Math.Sqrt(1.5) + 0.05);
        SupportProof.Of("Ritualistic Curse", "support_ritual_curse_curse_delay_+%_final", "curse_area_of_effect_+%");
    }

    [Theory]
    [InlineData("Charge Profusion I", 0.29, 0.31, 0)]
    [InlineData("Charge Profusion II", 0.29, 0.31, 0.14)]
    public void Charge_Profusion_gives_a_charge_more_in_a_fight(string support, double hits, double misses, double random)
    {
        if (!HitSupports) return;
        int[] Charges(string? with, double roll)
        {
            var s = WithMana(Leveled("Killing Palm", with, 1, Still(205, 200, 10)));
            s.ChargeRandom = new At(roll);
            Lost(s, 0.5, 1.5);
            Assert.True(s.MonsterLife(0) <= 0);
            return [.. Enum.GetValues<ChargeTypePoe2>().Select(t => s.Charges(t, 2))];
        }
        int power = Array.IndexOf(Enum.GetValues<ChargeTypePoe2>(), ChargeTypePoe2.Power);
        int own = Charges(null, hits)[power];
        Assert.True(own > 0);
        Assert.Equal(own, Charges(support, misses).Sum());
        Assert.Equal(own + 1, Charges(support, hits)[power]);
        Assert.Equal(own + 1, Charges(support, hits).Sum());
        if (random > 0) Assert.Equal(own + 2, Charges(support, random).Sum());
        if (random > 0) SupportProof.Of(support, "chance_to_gain_1_more_charge_%", "chance_to_gain_1_more_random_charge_%");
        else SupportProof.Of(support, "chance_to_gain_1_more_charge_%");
    }

    [Fact]
    public void Shifting_Rapid_Casting_counts_the_different_spells_of_eight_seconds()
    {
        if (!HitSupports) return;
        // How long the first spell takes, `wait` seconds after the others.
        double Seconds(string? support, string[] others, double wait)
        {
            string[] names = ["Ice Nova", .. others];
            List<SavedGem> gems = [.. names.Select((n, k) => new SavedGem(GemNamed(n).Hash, 20, k))];
            if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 0, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed("Ice Nova")), gems, [Still(205, 200, Many)], new Middle());
            s.Arrange("mana", 0.01, "on");
            double at = 0.5;
            for (int k = 1; k < names.Length; k++)
                for (int twice = 0; twice < 2; twice++)     // the same spell again counts once
                {
                    s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(k), s.MonsterId(0), 205, 200), at);
                    s.Handle(Release, at + 0.01);
                    To(s, at + 0.02, at + 1.4);
                    at += 1.4;
                }
            To(s, at, at + wait);
            at += wait;
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), at);
            return (double)Hidden(s, "_attackFreeAt")! - at;
        }
        double plain = Seconds(null, ["Fireball", "Arc"], 0);
        Assert.Equal(1, plain / Seconds("Shifting Rapid Casting", [], 0), 0.01);
        Assert.Equal(1.1, plain / Seconds("Shifting Rapid Casting", ["Fireball"], 0), 0.01);
        Assert.Equal(1.2, plain / Seconds("Shifting Rapid Casting", ["Fireball", "Arc"], 0), 0.01);
        Assert.Equal(1, plain / Seconds("Shifting Rapid Casting", ["Fireball", "Arc"], 7), 0.01);
        SupportProof.Of("Shifting Rapid Casting", "support_cast_speed_+%_per_num_unique_spells_cast_in_last_8_seconds");
    }

    [Fact]
    public void Shock_Conduction_shocks_what_is_near_too()
    {
        if (!HitSupports) return;
        // Whether the struck monster, one near it and one far from it are shocked by a use of Mace Strike with lightning damage.
        bool[] Shocked(string? support, double roll, int near)
        {
            var s = WithMana(Leveled("Lightning Bolt", support, 1, Still(205, 200, 4_000), Still(205, 200 + near, Many)));
            Put(s, "_random", new Middle(0.001));
            s.AilmentRandom = new Middle(roll);
            Lost(s, 0.5, 1.5);
            return [s.MonsterShockFactor(0, 1.9) > 1, s.MonsterShockFactor(1, 1.9) > 1];
        }
        Assert.Equal([true, false], Shocked(null, 0, 20));
        Assert.Equal([true, true], Shocked("Shock Conduction I", 0.49, 20));
        Assert.Equal([true, false], Shocked("Shock Conduction I", 0.51, 20));
        Assert.Equal([true, false], Shocked("Shock Conduction I", 0.49, 32));
        // What it passes on is the hit's own shock, a larger one with the supports' increase counted once.
        double[] Taken(params string[] supports)
        {
            var s = WithMana(EquippedWith("Lightning Bolt", supports, 1, Still(205, 200, 4_000), Still(205, 220, Many)));
            Put(s, "_random", new Middle(0.001));
            s.AilmentRandom = new Middle(0.49);
            Lost(s, 0.5, 1.5);
            return [s.MonsterShockFactor(0, 1.9) - 1, s.MonsterShockFactor(1, 1.9) - 1];
        }
        double[] plain = Taken("Shock Conduction I"), more = Taken("Shock Conduction I", "Amplification");
        Assert.Equal(plain[0], plain[1], 3);
        Assert.Equal(1.3 * plain[0], more[0], 3);
        Assert.Equal(more[0], more[1], 3);
        SupportProof.Of("Shock Conduction I", "support_%_chance_to_shock_nearby_enemy_on_shock", "shock_nearby_enemy_base_area_of_effect_radius");
    }

    [Fact]
    public void Heavy_Projectiles_II_deals_more_damage()
    {
        if (!HitSupports) return;
        int plain = Shoot("Snipe", null, Still(215, 200, Many)).Lost[0], with = Shoot("Snipe", "Heavy Projectiles II", Still(215, 200, Many)).Lost[0];
        Assert.Equal(1.15, with / (double)plain, 2);
        SupportProof.Of("Heavy Projectiles II", "support_deceleration_projectile_damage_+%_final");
    }

    [Theory]
    [InlineData("Snipe")]
    [InlineData("Essence Drain")]
    public void Pierce_III_goes_through_all_and_loses_with_each(string skill)
    {
        if (!HitSupports) return;
        Poe2Monster[] line = [.. Enumerable.Range(0, 5).Select(k => Still(212 + 7 * k, 200, Many))];
        var plain = Shoot(skill, null, line).Lost;
        var pierced = Shoot(skill, "Pierce III", line).Lost;
        output.WriteLine(string.Join(", ", pierced));
        Assert.Equal(1, plain.Count(l => l > 0));
        for (int k = 0; k < line.Length; k++) Assert.Equal(1 - 0.2 * k, pierced[k] / (double)plain[0], 0.02);
        SupportProof.Of("Pierce III", "always_pierce", "support_pierce_damage_+%_final_per_pierced_target");
    }

    [Fact]
    public void Life_Leech_III_goes_on_at_full_life()
    {
        if (!HitSupports) return;
        // The life back one second after the player, full when it hit, lost half of it.
        int Back(string? support)
        {
            var s = Armed("Mace Strike", support, gemLevel: 20);
            double hit = Strike(s, 0.5, 3, _ => s.MonsterLife(0) < Many);
            To(s, hit + 0.02, hit + 0.2);
            int half = (int)Hidden(s, "_maximumLife")! / 2;
            Put(s, "_playerLife", half);
            To(s, hit + 0.2, hit + 1.2);
            return (int)Hidden(s, "_playerLife")! - half;
        }
        int none = Back(null), second = Back("Life Leech II"), third = Back("Life Leech III");
        output.WriteLine($"{none} {second} {third}");
        Assert.InRange(second - none, -1, 1);
        Assert.True(third - none > 5);
        SupportProof.Of("Life Leech III", "life_leech_from_source_not_removed_at_full_life");
    }

    [Fact]
    public void Culling_Strike_II_culls_from_higher_after_a_cull()
    {
        if (!HitSupports) return;
        // Two rare monsters: the first is culled, then the second is struck at a share of its life.
        bool Second(string support, double share, double wait, bool first = true)
        {
            Poe2Monster[] two = [Still(205, 200, Many, MonsterRarity.Rare), Still(200, 205, Many, MonsterRarity.Rare)];
            var s = WithMana(Leveled("Mace Strike", support, 1, two));
            if (first)
            {
                s.LeaveMonsterLife(0, Many / 100);
                Lost(s, 0.5, 2);
                Assert.Equal(0, s.MonsterLife(0));
            }
            To(s, 2.5, 2.5 + wait);
            int left = (int)(Many * share);
            s.LeaveMonsterLife(1, left);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(1), 200, 205), 2.5 + wait);
            s.Handle(Release, 2.52 + wait);
            To(s, 2.53 + wait, 4.5 + wait);
            Assert.True(s.MonsterLife(1) < left);
            return s.MonsterLife(1) == 0;
        }
        double own = 0.10;
        Assert.True(Second("Culling Strike II", own * 0.98, 0, first: false));
        Assert.False(Second("Culling Strike II", own * 1.15, 0, first: false));
        Assert.True(Second("Culling Strike II", own * 1.15, 0));
        Assert.False(Second("Culling Strike II", own * 1.25, 0));
        Assert.False(Second("Culling Strike II", own * 1.15, 19));
        Assert.True(Second("Culling Strike II", own * 1.15, 16));
        Assert.False(Second("Culling Strike I", own * 1.15, 0));
        SupportProof.Of("Culling Strike II", "culling_strike_vs_rare_or_unique_enemy", "support_culling_strike_threshold_+%_on_cull_for_seconds_from_code");
    }

    [Theory]
    [InlineData("Fire Inhibitor", InfusionPoe2.Fire, "Fireball", "Ice Nova", "support_fire_inhibitor_cold_and_lightning_damage_+%_final_if_you_have_a_fire_infusion")]
    [InlineData("Cold Inhibitor", InfusionPoe2.Cold, "Ice Nova", "Fireball", "support_cold_inhibitor_fire_and_lightning_damage_+%_final_if_you_have_a_cold_infusion")]
    [InlineData("Lightning Inhibitor", InfusionPoe2.Lightning, "Arc", "Fireball", "support_lightning_inhibitor_fire_and_cold_damage_+%_final_if_you_have_a_lightning_infusion")]
    public void An_inhibitor_keeps_its_infusion_and_makes_the_other_elements_stronger(string support, InfusionPoe2 type, string own, string other, string stat)
    {
        if (!HitSupports) return;
        (double Dealt, int Left) Cast(string skill, string? with, InfusionPoe2? infused)
        {
            var s = WithMana(Leveled(skill, with, 1, Still(205, 200, Many)));
            if (infused is { } t) _ = s.GainInfusion(t, 1, 0.49).Count();
            return (Lost(s, 0.5, 2), infused is { } left ? s.Infusions(left) : 0);
        }
        Assert.Equal(1, Cast(own, support, type).Left);
        double plain = Cast(other, null, null).Dealt;
        Assert.Equal(1.15, Cast(other, support, type).Dealt / plain, 0.02);
        Assert.Equal(1, Cast(other, support, null).Dealt / plain, 0.02);
        // Its own element is no stronger; the skills that take the infusion do so without the support.
        Assert.Equal(0, Cast(own, null, type).Left);
        Assert.Equal(1, Cast(own, support, type).Dealt / Cast(own, null, null).Dealt, 0.02);
        SupportProof.Of(support, $"cannot_consume_{type.ToString().ToLowerInvariant()}_infusions", stat);
    }

    [Fact]
    public void Bounty_fills_the_flasks_at_the_kill_and_four_seconds_later()
    {
        if (!HitSupports) return;
        // The charges of a life flask, a mana flask and a charm, soon after the kill and five seconds after it.
        int[][] Charges(string? support)
        {
            SavedItem Of(string name, int x) => ItemWorldPoe2.Item(PresetWorldPoe2.Items.Values.First(t => t.Name == name && t.Flask is not null), []) with { InventoryId = 12, X = (byte)x };
            List<SavedGem> gems = [new(GemNamed("Mace Strike").Hash, 20, 0)];
            if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 0, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [Still(205, 200, 1)], new Middle(),
                [Of("Greater Life Flask", 0), Of("Greater Mana Flask", 1), Of("Thawing Charm", 2)]);
            s.Arrange("wear", 0.01, Best(5)!);
            s.Arrange("mana", 0.01, "on");
            s.CharmTriggers = true;
            s.Tick(0.1);
            foreach (byte cell in new byte[] { 0, 1 })
                for (int n = 0; n < 12; n++)
                {
                    s.SetPools(life: 1, mana: 1);
                    s.Handle(Convert.FromHexString("008C00" + ((int)cell).ToString("X8")), 0.2);
                }
            s.OnPlayerAilment(PlayerAilmentPoe2.Freeze, 0.2);
            s.SetPools(life: 200, mana: 200);
            int[] Now() => [.. s.Flasks.OrderBy(f => f.X).Select(f => f.Item.Charges)];
            Lost(s, 0.5, 1.5);
            Assert.Equal(0, s.MonsterLife(0));
            var soon = Now();
            To(s, 2, 6.5);
            return [soon, Now()];
        }
        var plain = Charges(null);
        var with = Charges("Bounty");
        output.WriteLine($"{string.Join(",", plain[0])} {string.Join(",", plain[1])} | {string.Join(",", with[0])} {string.Join(",", with[1])}");
        for (int k = 0; k < 3; k++)
        {
            Assert.Equal(5, with[0][k] - plain[0][k]);
            Assert.Equal(15, with[1][k] - plain[1][k]);
        }
        SupportProof.Of("Bounty", "gain_X_flask_and_charm_charges_on_kill", "gain_X_flask_and_charm_charges_after_4_seconds_after_on_kill");
    }

    [Theory]
    [InlineData("Boundless Energy I", 1.35)]
    [InlineData("Boundless Energy II", 1.45)]
    public void Boundless_Energy_gathers_faster(string support, double factor)
    {
        if (!HitSupports) return;
        foreach (var (meta, from) in new[] { ("MetaElementalInvocationPlayer", "EnergyOnFreeze"), ("MetaCastOnCritPlayer", "EnergyOnCrit") })
        {
            double Held(string? with)
            {
                var s = Meta(meta, with);
                Energy(s, from, 1, 1);
                return s.EnergyOf(First);
            }
            double plain = Held(null);
            Assert.True(plain > 0);
            Assert.Equal(factor, Held(support) / plain, 2);
        }
        SupportProof.Of(support, "energy_generated_+%");
    }

    [Fact]
    public void Energy_Capacitor_holds_more()
    {
        if (!HitSupports) return;
        double Full(string? with)
        {
            var s = Meta("MetaElementalInvocationPlayer", with);
            Energy(s, "EnergyOnFreeze", 100_000, 1);
            return s.EnergyOf(First);
        }
        Assert.True(Full(null) > 0);
        Assert.Equal(1.8, Full("Energy Capacitor") / Full(null), 3);
        SupportProof.Of("Energy Capacitor", "skill_maximum_energy_+%");
    }

    // What the client writes on the icon: the energy in percent of the most. 10 for each of a frozen unique's 20 Power, of 500.
    [Theory]
    [InlineData(null, 40)]
    [InlineData("Boundless Energy I", 54)]
    [InlineData("Energy Capacitor", 22)]
    public void A_frozen_uniques_energy_shows_on_an_invocation(string? support, int percent)
    {
        if (!HitSupports) return;
        List<SavedGem> gems = [new(GemNamed("Elemental Invocation").Hash, 1, 0), new(GemNamed("Ice Nova").Hash, 1, 0, 0)];
        if (support is not null) gems.Add(new(GemNamed(support).Hash, 1, 0, 1));
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed("Ice Nova")), gems, [new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 60,
            new MonsterObjectPoe2(205, 200, Many, MonsterObjectPoe2.BaseComponents) { Rarity = MonsterRarity.Unique }) { LevelStats = new(60, 1000, 0, 0, 0, 0, 0) }], new Middle());
        To(s, 0.1, 1);
        Assert.True(s.Arrange("afflict", 1, "frozen", "1").Result.Ok);
        To(s, 1, 1.2);
        Assert.Equal(percent, (int)WornStats.Call(s, "EnergyPercent", First)!);
    }

    [Fact]
    public void Energy_Retention_gives_half_back()
    {
        if (!HitSupports) return;
        double needs = GemNamed("Ice Nova").Effect.CastMs / 10.0;
        // What an Invocation has left of a casting's energy and a fifth more, and whether it cast.
        (double Left, bool Cast) Invoked(string? with, double roll)
        {
            var s = Meta("MetaElementalInvocationPlayer", with);
            s.ChargeRandom = new At(roll);
            Energy(s, "EnergyOnFreeze", 0.1, 1);
            double each = s.EnergyOf(First);
            Energy(s, "EnergyOnFreeze", 0.1 * (1.2 * needs / each - 1), 1);
            Assert.Equal(1.2 * needs, s.EnergyOf(First), 1);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 1.1);
            To(s, 1.1, 3);
            return (s.EnergyOf(First) / needs, s.MonsterLife(0) < Many);
        }
        Assert.Equal(0.2, Invoked(null, 0).Left, 2);
        Assert.Equal(0.7, Invoked("Energy Retention", 0.34).Left, 2);
        Assert.Equal(0.2, Invoked("Energy Retention", 0.36).Left, 2);
        Assert.True(Invoked("Energy Retention", 0.34).Cast);
        // One that triggers at its maximum loses all energy but that half.
        double AtMaximum(double roll)
        {
            var s = Meta("MetaCastOnCritPlayer", "Energy Retention");
            s.ChargeRandom = new At(roll);
            Energy(s, "EnergyOnCrit", 100_000, 1);
            return s.EnergyOf(First) / needs;
        }
        Assert.Equal(0.5, AtMaximum(0.34), 2);
        Assert.Equal(0, AtMaximum(0.36), 2);
        SupportProof.Of("Energy Retention", "trigger_skills_refund_half_energy_spent_chance_%");
    }

    [Theory]
    [InlineData("Double Barrel I", 0.7)]
    [InlineData("Double Barrel II", 0.8)]
    [InlineData("Double Barrel III", 1)]
    public void Double_Barrel_loads_one_more_and_slower(string support, double speed)
    {
        if (!HitSupports) return;
        (int Bolts, double Seconds) Load(string? with)
        {
            var s = Equipped("Armour Piercing Rounds", with, []);
            double seconds = Reloads(s);
            return (s.LoadedBolts(First), seconds);
        }
        var plain = Load(null);
        var with = Load(support);
        Assert.Equal(plain.Bolts + 1, with.Bolts);
        Assert.Equal(1 / speed, with.Seconds / plain.Seconds, 0.01);
        if (speed < 1) SupportProof.Of(support, "support_double_barrel_number_of_crossbow_bolts_+", "support_double_barrel_crossbow_reload_speed_-%_final");
        else SupportProof.Of(support, "support_double_barrel_number_of_crossbow_bolts_+");
    }

    [Theory]
    [InlineData("Ammo Conservation I", 0.19, 0.21)]
    [InlineData("Ammo Conservation II", 0.24, 0.26)]
    [InlineData("Measured Ammo Conservation", 0.34, 0.36)]
    public void Ammo_Conservation_keeps_the_bolt_sometimes(string support, double kept, double spent)
    {
        if (!HitSupports) return;
        // The bolts a shot takes; it strikes either way.
        int Takes(string? with, double roll)
        {
            var s = Equipped("Armour Piercing Rounds", with, []);
            s.ChargeRandom = new At(roll);
            Hit(s, 0.5, held: 0.02);
            int loaded = s.LoadedBolts(First);
            To(s, 3.6, 4);
            Assert.True(Hit(s, 4) > 0);
            return loaded - s.LoadedBolts(First);
        }
        int plain = Takes(null, 0);
        Assert.True(plain > 0);
        Assert.Equal(0, Takes(support, kept));
        Assert.Equal(plain, Takes(support, spent));
        if (support != "Measured Ammo Conservation") { SupportProof.Of(support, "crossbow_attack_%_chance_to_not_consume_ammo"); return; }
        double Reload(string? with) => Reloads(Equipped("Armour Piercing Rounds", with, []));
        Assert.Equal(1 / 0.8, Reload(support) / Reload(null), 0.01);
        SupportProof.Of(support, "crossbow_attack_%_chance_to_not_consume_ammo", "support_ammo_conservation_crossbow_reload_speed_+%_final");
    }

    [Theory]
    [InlineData("Charged Shots I", 1.3, true)]
    [InlineData("Charged Shots II", 1.6, false)]
    public void Every_third_shot_is_charged(string support, double more, bool recovers)
    {
        if (!HitSupports) return;
        // What each of six shots deals and what mana it leaves.
        (double[] Dealt, int[] Mana) Shots(string? with)
        {
            var s = Leveled("Lightning Arrow", with, 1, Still(205, 200, Many));
            var dealt = new double[6];
            var mana = new int[6];
            for (int k = 0; k < 6; k++)
            {
                double at = 0.5 + 2.5 * k;
                int maximum = (int)Hidden(s, "_maximumMana")!;
                Put(s, "_playerMana", maximum / 2);
                dealt[k] = Lost(s, at, 2.4);
                mana[k] = (int)Hidden(s, "_playerMana")! - maximum / 2;
            }
            return (dealt, mana);
        }
        var plain = Shots(null);
        var with = Shots(support);
        output.WriteLine($"{string.Join(",", plain.Dealt)} {string.Join(",", plain.Mana)} | {string.Join(",", with.Dealt)} {string.Join(",", with.Mana)}");
        for (int k = 0; k < 6; k++) Assert.Equal(k % 3 == 2 ? more : 1, with.Dealt[k] / plain.Dealt[k], 0.02);
        // The support's own part of the cost is in every shot.
        int cost = ((Poe2Gems.Combat)WornStats.Call(Leveled("Lightning Arrow", support, 1, Still(205, 200, Many)), "GemCombat", First)!).Mana;
        Assert.True(cost > 0);
        Assert.InRange(with.Mana[2] - with.Mana[1], recovers ? cost - 1 : -1, recovers ? cost + 1 : 1);
        SupportProof.Of(support, recovers ? ["support_charged_shots_applies_every_X_shots", "support_charged_shots_recover_%_mana_cost_on_use", "support_charged_shots_%_damage_to_gain_as_lightning"]
            : ["support_charged_shots_applies_every_X_shots", "support_charged_shots_%_damage_to_gain_as_lightning"]);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Wildshards I", 0.20)]
    [InlineData("Wildshards II", 0.25)]
    public void Wildshards_fires_eight_more_all_round(string support, double chance)
    {
        if (!HitSupports) return;
        // The casts that strike a monster behind the player.
        int Behind(string? with, int casts, out int circles)
        {
            var s = WithMana(Leveled("Essence Drain", with, 1, Still(212, 200, Many), Still(189, 204, Many)));   // the fifth of nine is 160 degrees round
            int struck = 0;
            circles = 0;
            for (int k = 0; k < casts; k++)
            {
                double at = 0.5 + 10 * k;                  // its damage over time is over by the next
                int before = s.MonsterLife(1);
                Lost(s, at, 9.9);
                if (s.MonsterLife(1) < before) struck++;
                int n = s.LastRelease!.Value.Points.Length;
                Assert.True(n is 1 or 9, $"{n}");
                if (n == 9) circles++;
            }
            return struck;
        }
        Assert.Equal(0, Behind(null, 10, out int none));
        Assert.Equal(0, none);
        int struck = Behind(support, 300, out int circles);
        output.WriteLine($"{struck} {circles}");
        Assert.Equal(circles, struck);
        Assert.InRange(circles / 300.0, chance - 0.06, chance + 0.06);
        SupportProof.Of(support, "spell_skill_%_chance_to_fire_8_additional_projectiles_in_nova");
    }

    [Theory]
    [InlineData("Mysticism I", 1.15)]
    [InlineData("Mysticism II", 1.20)]
    public void Mysticism_strengthens_spells_at_full_energy_shield(string support, double more)
    {
        if (!HitSupports) return;
        InstanceSessionPoe2 World(string? with, bool free)
        {
            List<SavedGem> gems = [new(GemNamed("Ice Nova").Hash, 20, 0), new(GemNamed("Arctic Armour").Hash, 1, 1)];
            if (with is not null) gems.Add(new(GemNamed(with).Hash, 1, 1, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed("Ice Nova")), gems, [Still(205, 200, Many)], new Middle());
            if (free) s.Arrange("mana", 0.01, "on");
            s.Arrange("wear", 0.02, PresetWorldPoe2.Items.Values.Where(t => t.ClassName == "Body Armour" && t.Armour is { EnergyShield: > 100 } && Poe2Items.IsGearBase(t)).OrderBy(t => t.Row).First().Id);
            s.Arrange("heal", 0.03);
            To(s, 0.1, 1.2);
            return s;
        }
        // With a shield that is full, one short of it for longer than it lingers, or for less.
        double Dealt(string? with, double shortFor)
        {
            var s = World(with, true);
            if (shortFor > 0) { Put(s, "_playerEnergyShield", 1); To(s, 1.2, 1.2 + shortFor); }
            return Lost(s, 1.2 + shortFor, 2);
        }
        double plain = Dealt(null, 0);
        Assert.True((int)Hidden(World(null, true), "_maximumEnergyShield")! > 0);
        Assert.Equal(more, Dealt(support, 0) / plain, 0.01);
        Assert.Equal(1, Dealt(support, 0.4) / plain, 0.01);
        // The spell's mana is paid by the energy shield.
        (int Mana, int Shield) Paid(string? with)
        {
            var s = World(with, false);
            (int mana, int shield) = ((int)Hidden(s, "_playerMana")!, (int)Hidden(s, "_playerEnergyShield")!);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 1.2);
            return (mana - (int)Hidden(s, "_playerMana")!, shield - (int)Hidden(s, "_playerEnergyShield")!);
        }
        var usual = Paid(null);
        Assert.True(usual is { Mana: > 0, Shield: 0 });
        Assert.Equal((0, usual.Mana), Paid(support));
        SupportProof.Of(support, support == "Mysticism I" ? ["you_have_mysticism_while_on_full_energy_shield", "skill_mysticism_lingers_x_ms"]
            : ["you_have_mysticism_while_on_full_energy_shield", "skill_mysticism_effect_+%", "skill_mysticism_lingers_x_ms"]);
    }

    [Fact]
    public void Overamplification_shocks_more_and_the_player_too()
    {
        if (!HitSupports) return;
        (double Monster, double Player) Shocked(string? with)
        {
            var s = WithMana(Leveled("Lightning Bolt", with, 1, Still(205, 200, 4_000)));
            Put(s, "_random", new Middle(0.001));
            Lost(s, 0.5, 1.5);
            return (s.MonsterShockFactor(0, 1.9) - 1, s.PlayerShock(1.9));
        }
        var plain = Shocked(null);
        Assert.True(plain is { Monster: > 0, Player: 0 });
        var with = Shocked("Overamplification");
        Assert.Equal(1.5, with.Monster / plain.Monster, 2);
        Assert.Equal(with.Monster, with.Player, 3);
        SupportProof.Of("Overamplification", "shocks_reflected_to_self", "shock_effect_+%");
    }

    [Fact]
    public void Drain_Ailments_takes_one_type_and_deals_more()
    {
        if (!HitSupports) return;
        foreach (string skill in new[] { "Contagion", "Essence Drain" })
        {
            // The debuff's rate; whether the monster is still shocked, still poisoned.
            (double Rate, bool Shock, bool Poison) Inflict(string? with, bool shock, bool poison, double roll = 0)
            {
                var s = WithMana(Leveled(skill, with, 1, Still(205, 200, Many)));
                s.AilmentRandom = new At(roll);
                To(s, 0.4, 0.5);
                if (shock) { var a = WornStats.Call(s, "SpellAilmentOf", 0)!; a.GetType().GetField("ShockUntil")!.SetValue(a, 60.0); a.GetType().GetField("Shock")!.SetValue(a, 0.2); }
                if (poison) foreach (int k in new[] { 0, 1 }) WornStats.Call(s, "SpellAddDot", 0, $"poison:{k}", 1.0, 60.0, 0.5, "poison", null, null);
                double rate = 0;
                Strike(s, 0.6, 4, _ => (rate = s.MonsterSpellDot(0)) > 2.5);
                int left = ((System.Collections.IEnumerable)Hidden(s, "_spellDots")!).Cast<object>().Count(d => ((string)d.GetType().GetField("Key")!.GetValue(d)!).StartsWith("poison"));
                Assert.True(left is 0 or 2);
                return (rate - left, s.MonsterShockFactor(0, 5) > 1, left > 0);
            }
            double plain = Inflict(null, false, false).Rate;
            Assert.True(plain > 0);
            Assert.Equal((true, true), (Inflict(null, true, true).Shock, Inflict(null, true, true).Poison));
            Assert.Equal(1, Inflict("Drain Ailments", false, false).Rate / plain, 0.02);
            var shocked = Inflict("Drain Ailments", true, false);
            Assert.False(shocked.Shock);
            Assert.Equal(1.35, shocked.Rate / plain, 0.02);
            var first = Inflict("Drain Ailments", true, true, 0);
            var second = Inflict("Drain Ailments", true, true, 0.9);
            Assert.True(first.Shock != first.Poison && second.Shock != second.Poison && first.Shock != second.Shock);
            Assert.Equal(1.35, first.Rate / plain, 0.02);
        }
        SupportProof.Of("Drain Ailments", "support_drained_ailment_damage_over_time_+%_final_if_ailment_consumed");
    }

    [Fact]
    public void Acrimony_deals_more_damage_over_time()
    {
        if (!HitSupports) return;
        double Rate(string? with)
        {
            var s = WithMana(Leveled("Contagion", with, 1, Still(205, 200, Many)));
            double rate = 0;
            Strike(s, 0.6, 4, _ => (rate = s.MonsterSpellDot(0)) > 0);
            return rate;
        }
        Assert.Equal(1.2, Rate("Acrimony") / Rate(null), 0.02);
        SupportProof.Of("Acrimony", "support_acrimony_damage_over_time_+%_final");
    }

    // ---- Flights: what is too near, and walls ----

    [Theory]
    [InlineData("Snipe")]
    [InlineData("Essence Drain")]
    public void Phasing_passes_what_is_near(string skill)
    {
        if (!HitSupports) return;
        // 60 cells from the start; it flies 40 % faster.
        int[] near = Shoot(skill, "Phasing", Still(230, 200, Many), Still(250, 200, Many), Still(272, 200, Many)).Lost;
        output.WriteLine(string.Join(",", near));
        Assert.True(near[0] == 0 && near[1] == 0 && near[2] > 0);
        int[] plain = Shoot(skill, null, Still(230, 200, Many), Still(250, 200, Many), Still(272, 200, Many)).Lost;
        Assert.True(plain[0] > 0 && plain[2] == 0);
        // From leaving her to the hit, the same way with and without it, by ticks of less than a millisecond: both are seen with a tick.
        double Takes(string? with)
        {
            var s = Equipped(skill, with, [], [Still(270, 200, Many)]);
            double t = 0.53, left = 0;
            s.MonsterTrace = l => { if (left == 0 && l.StartsWith("lab-shot ", StringComparison.Ordinal)) left = t; };
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 270, 200), 0.5);
            s.Handle(Release, 0.52);
            for (; t < 5 && s.MonsterLife(0) == Many; t += Frame / 40) s.Tick(t);
            Assert.True(left > 0 && s.MonsterLife(0) < Many, $"{skill} {with}: left at {left}");
            return t - Frame / 40 - left;
        }
        double without = Takes(null), faster = Takes("Phasing");
        output.WriteLine($"{without} {faster}");
        Assert.Equal(1.4, without / faster, 0.03);
        SupportProof.Of("Phasing", "enemies_within_x_units_avoid_your_projectiles", "base_projectile_speed_+%");
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Snipe", "Ricochet I", 0.75)]
    [InlineData("Essence Drain", "Ricochet I", 0.75)]
    [InlineData("Snipe", "Ricochet II", 1)]
    [InlineData("Essence Drain", "Ricochet II", 1)]
    public void Ricochet_goes_on_from_a_wall(string skill, string support, double chance)
    {
        if (!HitSupports) return;
        double every = skill == "Snipe" ? 3 : 10;      // its damage over time is over by the next
        // A wall at x 220; the shots fly at it past a monster beside the way, which only one that turns back reaches.
        int Struck(string? with, int uses, int beside)
        {
            var s = WithMana(Leveled(skill, with, 1, Still(214, 200 + beside, Many)));
            Put(s, "_walkable", (Func<int, int, bool>)((x, _) => x < 220));
            int struck = 0;
            for (int k = 0; k < uses; k++)
            {
                double at = 0.5 + every * k;
                int before = s.MonsterLife(0);
                s.Handle(PresetWorldPoe2.UseAt(First, 15, 0), at);
                s.Handle(Release, at + 0.02);
                To(s, at + 0.03, at + every - 0.1);
                if (s.MonsterLife(0) < before) struck++;
            }
            return struck;
        }
        Assert.Equal(0, Struck(null, 5, 14));
        Assert.Equal(0, Struck(support, 5, 90));       // nothing in its chaining distance
        int n = chance < 1 ? 200 : 20, struck = Struck(support, n, 14);
        output.WriteLine($"{struck} of {n}");
        Assert.InRange(struck / (double)n, chance - 0.08, Math.Min(1, chance + 0.08));
        SupportProof.Of(support, "projectile_chance_to_chain_1_extra_time_from_terrain_%");
    }

    // The same chance on what the player wears, without a support, and in the skill's record. Not with Lightning Arrow: it cannot
    // chain (base_projectiles_cannot_chain), and its beams reach the monster from the wall.
    [Theory]
    [InlineData("Snipe", 0, 0, 0)]
    [InlineData("Snipe", 5, 0, 0.2)]
    [InlineData("Snipe", 100, 1, 1)]
    [InlineData("Essence Drain", 0, 0, 0)]
    [InlineData("Essence Drain", 100, 1, 1)]
    public void An_items_chance_makes_projectiles_go_on_from_a_wall(string skill, int percent, double least, double most)
    {
        if (!HitSupports) return;
        var s = WithMana(Leveled(skill, null, 1, Still(214, 214, Many)));
        s.BonusPlayerStats["projectile_chance_to_chain_1_extra_time_from_terrain_%"] = percent;
        Put(s, "_walkable", (Func<int, int, bool>)((x, _) => x < 220));
        const int uses = 40;
        int struck = 0;
        for (int k = 0; k < uses; k++)
        {
            double at = 0.5 + 10 * k;
            int before = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseAt(First, 15, 0), at);
            s.Handle(Release, at + 0.02);
            To(s, at + 0.03, at + 9.9);
            if (s.MonsterLife(0) < before) struck++;
        }
        output.WriteLine($"{struck} of {uses}");
        Assert.InRange(struck / (double)uses, least, most);
        Assert.Equal(percent, InstanceGemsPoe2.RolledStats(s.GemModifiers(First)).Where(x => x.Key == 0x491eu).Sum(x => x.Value));
    }

    [Fact]
    public void Salvo_fires_an_arrow_more_for_each_seal_all_about()
    {
        if (!HitSupports) return;
        (double X, double Y)[] Fired(string? with, double wait)
        {
            var s = WithMana(Leveled("Lightning Arrow", with, 1, Still(240, 200, Many)));
            To(s, 0.1, wait);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 240, 200), wait);
            s.Handle(Release, wait + 0.02);
            for (double t = wait + 0.03; t < wait + 2; t += Frame / 4)
            {
                s.Tick(t);
                var flying = ((System.Collections.IEnumerable)Hidden(s, "_skillProjectiles")!).Cast<object>().Where(p => !(bool)Of(p, "FromPlayer")!).ToList();
                if (flying.Count > 0) return [.. flying.Select(p => ((double)Of(p, "Ux")!, (double)Of(p, "Uy")!))];
            }
            return [];
        }
        static object? Of(object p, string name) => p.GetType().GetProperty(name) is { } own ? own.GetValue(p) : p.GetType().GetField(name)!.GetValue(p);
        Assert.Single(Fired(null, 8));
        Assert.True(Fired(null, 8)[0].X > 0.99);
        Assert.Equal(4, Fired("Salvo", 3.5).Length);
        var all = Fired("Salvo", 9);
        Assert.Equal(7, all.Length);     // six seals at most
        output.WriteLine(string.Join(" ", all.Select(d => $"{Math.Atan2(d.Y, d.X) * 180 / Math.PI:0}")));
        Assert.All(all, d => Assert.Equal(1, d.X * d.X + d.Y * d.Y, 3));
        Assert.True(all.Count(d => d.X < 0) is > 0 and < 7 && all.Select(d => Math.Round(d.X, 3)).Distinct().Count() == 7);
        SupportProof.Of("Salvo", "random_projectile_direction", "base_skill_is_sealed_skill", "base_skill_seal_gain_interval_ms",
            "skill_additional_projectiles_per_seal_broken", "base_maximum_seals_for_skill");
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Defy I")]
    [InlineData("Defy II")]
    public void Defy_is_lucky_among_five_enemies(string support)
    {
        if (!HitSupports) return;
        InstanceSessionPoe2 World(string? with, int near) => Leveled("Mace Strike", with, 1,
            [Still(205, 200, Many), .. Enumerable.Range(1, near - 1).Select(k => Still(200, 200 + 3 * k, Many))]);
        // The mean of a hit in the span between the least and the most it can deal: a half, two thirds of the better of two.
        List<int> Dealt(string? with, int near)
        {
            var s = WithMana(World(with, near));
            Put(s, "_random", new Random(7));
            var dealt = new List<int>();
            for (int k = 0; k < 400; k++) dealt.Add(Lost(s, 0.5 + 2 * k, 1.9));
            return dealt;
        }
        List<int> without = [], amongFour = [], amongFive = [];
        Parallel.Invoke(() => without = Dealt(null, 5), () => amongFour = Dealt(support, 4), () => amongFive = Dealt(support, 5));
        int low = without.Min(), high = without.Max();
        double Mean(List<int> dealt)
        {
            Assert.DoesNotContain(0, dealt);
            return (dealt.Average() - low) / (high - low);
        }
        double plain = Mean(without), few = Mean(amongFour), five = Mean(amongFive);
        output.WriteLine($"{plain} {few} {five}");
        Assert.Equal(0.5, plain, 0.04);
        Assert.Equal(0.5, few, 0.04);
        Assert.Equal(2 / 3.0, five, 0.04);
        if (support == "Defy I") { SupportProof.Of(support, "attack_damage_is_lucky_if_surrounded"); return; }
        // Without mana.
        bool Strikes(string? with, int near)
        {
            var s = Leveled("Boneshatter", with, 1, [Still(205, 200, Many), .. Enumerable.Range(1, near - 1).Select(k => Still(200, 200 + 3 * k, Many))]);
            Put(s, "_playerMana", 1);
            return Lost(s, 0.5, 2) > 0;
        }
        Assert.False(Strikes(null, 5));
        Assert.False(Strikes(support, 4));
        Assert.True(Strikes(support, 5));
        SupportProof.Of(support, "attack_damage_is_lucky_if_surrounded", "skills_are_usable_without_mana_cost_while_surrounded");
    }

    // ---- What a support sets off or takes away: the triggered effects' own data ----

    [Fact]
    public void Fiery_Death_explodes_for_a_tenth_of_the_corpses_life()
    {
        if (!HitSupports) return;
        int Second(string? with, double roll)
        {
            var s = WithMana(Leveled("Fireball", with, 1, Still(205, 200, 100_000), Still(212, 200, Many)));
            Put(s, "_random", new Middle(0.001));       // it ignites
            s.DoomRandom = new Middle(roll);
            Lost(s, 0.5, 1.5);
            Assert.True(s.MonsterLife(0) > 0);
            ((int[])Hidden(s, "_monsterLife")!)[0] = 1;
            int before = s.MonsterLife(1);
            Lost(s, 2, 1.5);
            Assert.Equal(0, s.MonsterLife(0));
            return before - s.MonsterLife(1);
        }
        int plain = Second(null, 0.5), with = Second("Fiery Death", 0.59), not = Second("Fiery Death", 0.61);
        output.WriteLine($"{plain} {with} {not}");
        Assert.InRange(with - not, 9_900, 10_100);
        Assert.InRange(not / (double)plain, 0.97, 1.03);
        SupportProof.Of("Fiery Death", "chance_to_trigger_fiery_death_on_ignited_enemy_death_%");
    }

    [Theory]
    [InlineData("cold")]
    [InlineData("lightning")]
    [InlineData("fire")]
    public void Elemental_Discharge_takes_the_ailments_for_damage_of_their_types(string type)
    {
        if (!HitSupports) return;
        // What the monster loses to one cast, and whether it still has the ailment.
        (int Lost, bool Still) Fight(string? with, bool ailing)
        {
            var s = WithMana(Leveled("Ice Nova", with, 1, Still(205, 200, Many)));
            To(s, 0.4, 0.5);
            if (ailing && type == "cold") s.FreezeMonster(0, 60);
            if (ailing && type == "lightning") { var a = WornStats.Call(s, "SpellAilmentOf", 0)!; a.GetType().GetField("ShockUntil")!.SetValue(a, 60.0); }
            if (ailing && type == "fire") WornStats.Call(s, "SpellAddDot", 0, "ignite", 0.001, 60.0, 0.5, "ignited", null, null);
            int lost = Lost(s, 0.6, 1.5);
            return (lost, type switch { "cold" => s.IsMonsterFrozen(0, 2.2), "lightning" => s.MonsterShockFactor(0, 2.2) != 1 || (double)Of(s, "ShockUntil") > 2.2, _ => s.MonsterSpellDot(0) > 0 });
        }
        static object Of(InstanceSessionPoe2 s, string f) { var a = WornStats.Call(s, "SpellAilmentOf", 0)!; return a.GetType().GetField(f)!.GetValue(a)!; }
        var damage = PresetWorldPoe2.Gems.Triggered("TriggeredElementalDischargePlayer")!.At(20)!.Combat!.Sets!.First(x => x.Set == 0).Damage[type];
        var plain = Fight(null, true);
        var with = Fight("Elemental Discharge", true);
        output.WriteLine($"{plain} {with} {damage}");
        Assert.True(plain.Still);
        Assert.False(with.Still);
        Assert.InRange(with.Lost - plain.Lost, damage.Min * 0.98, damage.Max * 1.02);
        Assert.InRange(Fight("Elemental Discharge", false).Lost / (double)Fight(null, false).Lost, 0.98, 1.02);
        if (type != "cold") return;
        // The supported skill itself builds up no freeze.
        bool Freezes(string? support)
        {
            var s = WithMana(Leveled("Ice Nova", support, 1, Still(205, 200, 4_000)));
            for (double t = 0.5; t < 20 && s.MonsterLife(0) > 0; t += 1)
            {
                s.Arrange("tp", t, "200", "200");
                Lost(s, t, 0.9);
                if (s.IsMonsterFrozen(0, t + 0.9)) return true;
            }
            return false;
        }
        Assert.True(Freezes(null));
        Assert.False(Freezes("Elemental Discharge"));
        SupportProof.Of("Elemental Discharge", "consume_ignite_freeze_shock_on_hit_to_trigger_elemental_discharge", "active_skill_never_freeze_shock_ignite");
    }

    [Fact]
    public void Wasting_Hex_lays_its_damage_on_each_cursed_enemy()
    {
        if (!HitSupports) return;
        (double Now, double Other, double Later) Rate(string? with)
        {
            var s = WithMana(Leveled("Enfeeble", with, 1, Still(205, 200, Many), Still(208, 204, Many)));
            Lost(s, 0.5, 4);
            var now = (s.MonsterSpellDot(0), s.MonsterSpellDot(1));
            To(s, 4.5, 14);
            return (now.Item1, now.Item2, s.MonsterSpellDot(0));
        }
        int level = PresetWorldPoe2.Gems.Triggered("TriggeredWastingHexPlayer")!.At(20)!.Combat!.Sets!.First(x => x.Set == 0).Dot["chaos"];
        var with = Rate("Wasting Hex");
        output.WriteLine($"{with} {level}");
        Assert.Equal(0, Rate(null).Now);
        Assert.Equal((5000 + level) / 60.0, with.Now, 0.5);
        Assert.Equal(with.Now, with.Other, 0.001);
        Assert.Equal(0, with.Later);
        SupportProof.Of("Wasting Hex", "curse_triggers_wasting_hex");
    }

    [Fact]
    public void Reprieve_slows_those_near_once_in_ten_seconds()
    {
        if (!HitSupports) return;
        var s = WithMana(Leveled("Contagion", "Reprieve", 1, Still(205, 200, Many), Still(260, 200, Many)));
        double[] Speeds(double at, double after)
        {
            Lost(s, at, after);
            return [s.MonsterActionSpeed(0, at + after), s.MonsterActionSpeed(1, at + after)];
        }
        Assert.Equal([0.6, 1.0], Speeds(0.5, 0.5).Select(x => Math.Round(x, 3)));
        Assert.Equal(1, s.MonsterActionSpeed(0, 1.6), 3);
        Assert.Equal(1, Speeds(5, 0.5)[0], 3);
        Assert.Equal(0.6, Speeds(11, 0.5)[0], 3);
        var plain = WithMana(Leveled("Contagion", null, 1, Still(205, 200, Many)));
        Lost(plain, 0.5, 0.5);
        Assert.Equal(1, plain.MonsterActionSpeed(0, 1), 3);
        SupportProof.Of("Reprieve", "skill_triggers_reprieve_on_skill_use");
    }

    [Fact]
    public void Frostfire_takes_the_freeze_for_a_stronger_ignite()
    {
        if (!HitSupports) return;
        (double Rate, bool Frozen) Fight(string? with, bool frozen, MonsterRarity rarity = MonsterRarity.Normal)
        {
            var s = WithMana(Leveled("Fireball", with, 1, Still(205, 200, 100_000, rarity)));
            Put(s, "_random", new Middle(0.001));
            if (frozen) s.FreezeMonster(0, 60);
            double rate = 0;
            Strike(s, 0.6, 4, _ => (rate = s.MonsterSpellDot(0)) > 0);
            return (rate, s.IsMonsterFrozen(0, 5));
        }
        var plain = Fight(null, true);
        var with = Fight("Frostfire", true);
        output.WriteLine($"{plain} {with}");
        Assert.True(plain.Frozen && plain.Rate > 0);
        Assert.False(with.Frozen);
        Assert.Equal(1.25 * 1.25, with.Rate / plain.Rate, 0.01);
        // "Consume all remaining consumptions": two of a rare enemy's freeze, three of a unique one's.
        foreach (var (rarity, more) in new[] { (MonsterRarity.Rare, 1.50), (MonsterRarity.Unique, 1.75) })
        {
            var all = Fight("Frostfire", true, rarity);
            Assert.False(all.Frozen);
            Assert.Equal(1.25 * more, all.Rate / Fight(null, true, rarity).Rate, 0.01);
        }
        Assert.Equal(1, Fight("Frostfire", false).Rate / Fight(null, false).Rate, 0.01);
        bool Freezes(string? support)
        {
            var s = WithMana(Leveled("Ice Nova", support, 1, Still(205, 200, 4_000)));
            for (double t = 0.5; t < 20 && s.MonsterLife(0) > 0; t += 1)
            {
                s.Arrange("tp", t, "200", "200");
                Lost(s, t, 0.9);
                if (s.IsMonsterFrozen(0, t + 0.9)) return true;
            }
            return false;
        }
        Assert.True(Freezes(null));
        Assert.False(Freezes("Frostfire"));
        SupportProof.Of("Frostfire", "never_freeze", "consume_all_freeze_on_ignite", "ignite_effect_+%_final_against_frozen_enemies",
            "support_frostfire_ignite_effect_+%_final_per_freeze_consumption");
    }

    [Fact]
    public void Brittle_Armour_makes_cold_hit_harder_and_the_frozen_lose_armour()
    {
        if (!HitSupports) return;
        // A cold hit on armour the skill has broken fully.
        int Cold(string? with, bool broken)
        {
            var s = WithMana(Leveled("Ice Nova", with, 1, Still(205, 200, Many) with { LevelStats = new(HighLevel, Many, 0, 0, 0, 0, 100) }));
            if (broken) _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("BreakArmour", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                [typeof(uint), typeof(int), typeof(int), typeof(double), typeof(bool)])!.Invoke(s, [First, 0, 1000, 0.5, false])!).ToList();
            Assert.Equal(broken, s.MonsterArmourFullyBroken(0, 0.6));
            return Lost(s, 0.6);
        }
        Assert.Equal(1.25, Cold("Brittle Armour", true) / (double)Cold(null, true), 0.01);
        Assert.Equal(1, Cold("Brittle Armour", false) / (double)Cold(null, false), 0.01);
        // Frozen by the skill, then struck by another.
        const int Armour = 1_000_000;
        (int Physical, int Broken) Strikes(string? with)
        {
            List<SavedGem> gems = [new(GemNamed("Ice Nova").Hash, 20, 0), new(GemNamed("Mace Strike").Hash, 20, 1)];
            if (with is not null) gems.Add(new(GemNamed(with).Hash, 1, 0, 0));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(GemNamed("Mace Strike")), gems,
                [Still(205, 200, 4_000) with { LevelStats = new(HighLevel, 4_000, 0, 0, 0, 0, Armour) }], new Middle());
            s.CombatRules = true;
            s.CombatRandom = new Middle(0.999);
            s.Arrange("wear", 0.01, HeldFor(GemNamed("Mace Strike"))!);
            s.Arrange("mana", 0.02, "on");
            To(s, 0.03, 0.5);
            double t = 0.5;
            for (; t < 20 && !s.IsMonsterFrozen(0, t); t += 1) { s.Arrange("tp", t, "200", "200"); Lost(s, t, 1); }
            Assert.True(s.IsMonsterFrozen(0, t) && s.MonsterLife(0) > 0);
            int life = s.MonsterLife(0), armour = s.MonsterArmour(0, t);
            Assert.Equal(Armour, armour);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 205, 200), t);
            s.Handle(Release, t + 0.02);
            for (double u = t + 0.03; u < t + 2 && s.MonsterLife(0) == life; u += Frame) s.Tick(u);
            return (life - s.MonsterLife(0), armour - s.MonsterArmour(0, t + 1));
        }
        var plain = Strikes(null);
        var brittle = Strikes("Brittle Armour");
        output.WriteLine($"{plain} {brittle}");
        Assert.True(plain is { Physical: > 0, Broken: 0 });
        // "equal to 100% of Physical damage dealt", three times on a normal monster (KeywordPopups ArmourBreak).
        Assert.Equal(3, brittle.Broken / (double)brittle.Physical, 0.05);
        SupportProof.Of("Brittle Armour", "fully_broken_armour_and_sundered_armour_you_inflict_also_applies_to_cold_damage", "freeze_applies_%_physical_damage_taken_as_armour_break");
    }

    [Theory]
    [InlineData("Brittle Armour", 1.25)]
    [InlineData(null, 1)]
    public void Brittle_Armour_raises_the_cold_part_of_an_attack_on_fully_broken_armour(string? with, double more)
    {
        if (!HitSupports) return;
        var s = WithMana(Leveled("Ice Nova", with, 1, Still(205, 200, Many) with { LevelStats = new(HighLevel, Many, 0, 0, 0, 0, 100) }));
        s.CombatRules = true;
        // What the monster takes of an attack's 1000 cold and 1000 fire damage.
        DamagePoe2 Taken()
        {
            var roll = Activator.CreateInstance(typeof(InstanceSessionPoe2).GetNestedType("AttackRoll", System.Reflection.BindingFlags.NonPublic)!, 2000, 0.0, null, false);
            return (DamagePoe2)WornStats.Call(s, "MitigateAttack", 0, First, roll, new DamagePoe2(0, 1000, 1000, 0, 0), 0.6)!;
        }
        var whole = Taken();
        WornStats.Call(s, "BreakArmour", First, 0, 1000, 0.5, false);
        Assert.True(s.MonsterArmourFullyBroken(0, 0.6));
        var broken = Taken();
        Assert.True(whole is { Cold: > 0, Fire: > 0 });
        Assert.Equal(more, broken.Cold / whole.Cold, 0.001);
        Assert.Equal(1, broken.Fire / whole.Fire, 0.001);
    }

    const string BrokenAll = "fully_broken_armour_and_sundered_armour_you_inflict_applies_to_all_damage",
        BrokenFire = "fully_broken_armour_and_sundered_armour_you_inflict_also_applies_to_fire_damage",
        BrokenColdLightning = "fully_broken_armour_and_sundered_armour_you_inflict_also_applies_to_cold_and_lightning_damage";

    // Brittle Armour, Imploding Impacts, The Molten One's Gift and Storm's Rebuke say for what the fully broken armour counts: the
    // debuff's 25 % is there once, however many of them say it of one type. For Brittle Armour with Storm's Rebuke that is from data
    // (broken_armour_debuff has one amount and one flag for cold); for Imploding Impacts with another it is inferred.
    [Theory]
    [InlineData(null, new string[0], 1, 1, 1)]
    [InlineData("Brittle Armour", new string[0], 1, 1.25, 1)]
    [InlineData(null, new[] { BrokenColdLightning }, 1, 1.25, 1.25)]
    [InlineData("Brittle Armour", new[] { BrokenColdLightning }, 1, 1.25, 1.25)]
    [InlineData("Brittle Armour", new[] { BrokenAll }, 1.25, 1.25, 1.25)]
    [InlineData(null, new[] { BrokenAll, BrokenColdLightning }, 1.25, 1.25, 1.25)]
    [InlineData(null, new[] { BrokenAll, BrokenFire }, 1.25, 1.25, 1.25)]
    [InlineData("Brittle Armour", new[] { BrokenAll, BrokenFire, BrokenColdLightning }, 1.25, 1.25, 1.25)]
    public void Fully_broken_armour_counts_once_for_a_type_whatever_applies_it(string? with, string[] stats, double fire, double cold, double lightning)
    {
        if (!HitSupports) return;
        InstanceSessionPoe2 World(bool broken)
        {
            var s = WithMana(Leveled("Ice Nova", with, 1, Still(205, 200, Many) with { LevelStats = new(HighLevel, Many, 0, 0, 0, 0, 100) }));
            foreach (string stat in stats) s.BonusPlayerStats[stat] = 1;
            if (broken) foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "BreakArmour", First, 0, 1000, 0.5, false)!) { }
            Assert.Equal(broken, s.MonsterArmourFullyBroken(0, 0.6));
            return s;
        }
        // An attack's parts.
        DamagePoe2 Attack(bool broken) => (DamagePoe2)WornStats.Call(World(broken), "MitigateAttack", 0, First,
            Activator.CreateInstance(typeof(InstanceSessionPoe2).GetNestedType("AttackRoll", System.Reflection.BindingFlags.NonPublic)!, 3000, 0.0, null, false),
            new DamagePoe2(0, 1000, 1000, 1000, 0), 0.6)!;
        var (whole, open) = (Attack(false), Attack(true));
        Assert.True(whole is { Fire: > 0, Cold: > 0, Lightning: > 0 });
        Assert.Equal(fire, open.Fire / whole.Fire, 0.001);
        Assert.Equal(cold, open.Cold / whole.Cold, 0.001);
        Assert.Equal(lightning, open.Lightning / whole.Lightning, 0.001);
        // The cold spell itself.
        Assert.Equal(cold, Lost(World(true), 0.6) / (double)Lost(World(false), 0.6), 0.01);
    }

    // Without the rules a cold spell has Brittle Armour's part too, in one sum with the rest of the damage taken (Intimidate's 10 %).
    [Theory]
    [InlineData("Brittle Armour", false, 1.25)]
    [InlineData("Brittle Armour", true, 1.35 / 1.1)]
    [InlineData(null, false, 1)]
    public void Brittle_Armour_makes_a_cold_spell_hit_harder_without_the_combat_rules(string? with, bool intimidated, double more)
    {
        if (!HitSupports) return;
        int Cold(bool broken)
        {
            var s = WithMana(Leveled("Ice Nova", with, 1, Still(205, 200, Many) with { LevelStats = new(HighLevel, Many, 0, 0, 0, 0, 100) }));
            s.CombatRules = false;
            if (intimidated) WornStats.Call(s, "IntimidateMonster", 0, 10.0, 0.5);
            if (broken) WornStats.Call(s, "BreakArmour", First, 0, 1000, 0.5, false);
            Assert.Equal((broken, intimidated), (s.MonsterArmourFullyBroken(0, 0.6), s.MonsterIntimidated(0, 0.6)));
            return Lost(s, 0.6);
        }
        int whole = Cold(false);
        Assert.True(whole > 0);
        Assert.Equal(more, Cold(true) / (double)whole, 0.01);
    }

    // Brittle Armour's 25 % and a hindered enemy's 20 % are one sum, with Intimidate's 10 % in it: 1.45 and 1.55 / 1.1, not 1.2 x 1.25.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Brittle_Armour_is_one_sum_with_the_other_increased_damage_taken(bool intimidated)
    {
        if (!HitSupports) return;
        const double At = 1;
        double Cold(bool more)
        {
            var s = Leveled("Ice Nova", "Brittle Armour", 1, Still(205, 200, Many) with { LevelStats = new(HighLevel, Many, 0, 0, 0, 0, 100) });
            s.BonusPlayerStats["hinder_enemy_elemental_damage_taken_+%"] = 20;
            if (intimidated) WornStats.Call(s, "IntimidateMonster", 0, 10.0, 0.5);
            if (more)
            {
                WornStats.Call(s, "HinderMonster", 0, First, At);
                WornStats.Call(s, "BreakArmour", First, 0, 1000, 0.5, false);
            }
            Assert.Equal((more, more), (s.MonsterArmourFullyBroken(0, At), s.MonsterHindered(0, At) < 1));
            var roll = Activator.CreateInstance(typeof(InstanceSessionPoe2).GetNestedType("AttackRoll", System.Reflection.BindingFlags.NonPublic)!, 1000, 0.0, null, false);
            return ((DamagePoe2)WornStats.Call(s, "MitigateAttack", 0, First, roll, new DamagePoe2(0, 0, 1000, 0, 0), At)!).Cold;
        }
        double whole = Cold(false);
        Assert.True(whole > 0);
        Assert.Equal(intimidated ? 1.55 / 1.1 : 1.45, Cold(true) / whole, 0.001);
    }


    // Heft, "Supported Skills deal {0}% more Maximum Physical Hit Damage": the least of a hit stays.
    [Fact]
    public void Heft_raises_the_maximum_physical_damage_alone()
    {
        if (!HitSupports) return;
        (double Low, double High) Range(string? support)
        {
            var s = Leveled("Rolling Slam", support, 1, Still(205, 200, Many));
            object use = WornStats.Call(s, "HeraldUse", "RollingSlamPlayer", 0.5)!;
            object typed = ((Delegate)use.GetType().GetProperty("Typed")!.GetValue(use)!).DynamicInvoke(0, 0)!;
            double Of(string end) => ((DamagePoe2)typed.GetType().GetProperty(end)!.GetValue(typed)!).Physical;
            return (Of("Minimum"), Of("Maximum"));
        }
        var (plain, heft) = (Range(null), Range("Heft"));
        Assert.True(plain.Low > 0 && plain.High > plain.Low);
        Assert.Equal(1, heft.Low / plain.Low, 0.005);
        Assert.Equal(1.3, heft.High / plain.High, 0.005);
        SupportProof.Of("Heft", "support_heft_maximum_physical_damage_+%_final");
    }
}
