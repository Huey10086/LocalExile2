using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>What desecrated modifiers, essences and the conquerors' modifiers bring, measured by the amount.</summary>
public class ItemStatRarePoe2Tests
{
    static bool Off => !Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Stats(params (string Stat, int Value)[] stats) => stats.ToDictionary(s => s.Stat, s => s.Value);

    // The most damage over time a monster has from one use, without what an ailment deals.
    static double Dot(string effect, params (string, int)[] stats)
    {
        // Flame Wall stands at least 15 cells away.
        int x = effect == "FlameWallPlayer" ? 230 : 210;
        var s = Fight(effect, 10, [Still(x, 200)], CharacterClass.Witch);
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        s.CombatRandom = s.AilmentRandom = new ItemWorldPoe2.Always(0.9999);
        s.BonusPlayerStats["base_chance_to_poison_on_hit_%"] = s.BonusPlayerStats["base_chance_to_inflict_bleeding_%"] = -1000;
        s.FillGlory(1);
        double most = 0;
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), x, 200), 1);
        s.Handle(Convert.FromHexString("01AC00"), 1.2);
        for (double t = 1.2; t < 6; t += 1 / 30.0)
        {
            s.Tick(t);
            most = Math.Max(most, s.MonsterSpellDot(0));
        }
        return most;
    }

    [Theory]
    [InlineData("fire", "FlameWallPlayer")]
    [InlineData("chaos", "EssenceDrainPlayer")]
    [InlineData("chaos", "ContagionPlayer")]
    [InlineData("physical", "TornadoPlayer")]
    public void The_multiplier_of_a_type_multiplies_its_damage_over_time(string type, string effect)
    {
        if (Off) return;
        double plain = Dot(effect);
        Assert.True(plain > 0);
        foreach (string of in new[] { "fire", "cold", "chaos", "physical" })
            Assert.Equal(of == type ? 1.18 : 1, Dot(effect, (of + "_dot_multiplier_+", 18)) / plain, 6);
    }

    [Fact]
    public void The_cold_multiplier_is_a_factor_of_cold_alone()
    {
        if (Off) return;
        var s = Fight("IceNovaPlayer", 1, [Still(210, 200)], CharacterClass.Witch);
        s.BonusPlayerStats["cold_dot_multiplier_+"] = 18;
        Assert.Equal((1.18, 1.0), ((double)WornStats.Call(s, "DotMultiplier", Poe2DamageType.Cold)!, (double)WornStats.Call(s, "DotMultiplier", Poe2DamageType.Fire)!));
    }

    static InstanceSessionPoe2 Stunned(string effect, int armour, params (string, int)[] stats)
    {
        var monster = Still(210, 200) with { LevelStats = new(60, 1_000_000, 0, 0, 0, 0, armour) };
        var s = Fight(effect, 1, [monster]);
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        WornStats.Set(s, "_lastHitSkill", new Dictionary<int, uint> { [0] = Slot() });
        WornStats.Call(s, "OnMonsterHeavyStunned", 0, 1.0);
        return s;
    }

    static int Armour(InstanceSessionPoe2 s) => s.MonsterArmour(0, 1.1);

    [Fact]
    public void A_heavy_stun_breaks_armour()
    {
        if (Off) return;
        const string Share = "armour_break_%_of_armour_on_heavy_stunning", Shield = "fully_break_enemies_armour_on_heavy_stun_with_shield_skills";
        int whole = Armour(Stunned("ArmourBreakerPlayer", 1000));
        Assert.True(whole >= 1000);
        Assert.Equal(whole - whole * 25 / 100, Armour(Stunned("ArmourBreakerPlayer", 1000, (Share, 25))));
        // Twice: of all its armour, not of what is left.
        var s = Stunned("ArmourBreakerPlayer", 1000, (Share, 25));
        WornStats.Call(s, "OnMonsterHeavyStunned", 0, 1.05);
        Assert.Equal(whole - 2 * (whole * 25 / 100), Armour(s));
        Assert.Equal(whole, Armour(Stunned("ArmourBreakerPlayer", 1000, (Shield, 1))));
        Assert.Equal((whole, true), (Armour(Stunned("ShieldChargePlayer", 1000)), Armour(Stunned("ShieldChargePlayer", 1000, (Shield, 1))) <= 0));
    }

    // "Increases and Reductions to Projectile Speed also apply to Damage with Bows".
    [Fact]
    public void Projectile_speed_is_bow_damage()
    {
        if (Off) return;
        const string Rule = "arrow_speed_additive_modifiers_also_apply_to_bow_damage";
        double Hit(string? gem, params (string, int)[] stats) => Bench.Strike(Bench.Plain with { Weapon = Bench.BaseOf(6), Class = CharacterClass.Ranger,
            Stats = Stats(("attack_minimum_added_physical_damage", 10_000), ("attack_maximum_added_physical_damage", 10_000)) }, Stats(stats), gem).Hit;
        double plain = Hit(null);
        Assert.Equal(plain, Hit(null, ("base_projectile_speed_+%", 40)), 1.01);
        Assert.Equal(plain, Hit(null, (Rule, 1)), 1.01);
        Assert.Equal(Hit(null, ("bow_damage_+%", 40)), Hit(null, (Rule, 1), ("base_projectile_speed_+%", 40)), 1.01);
        Assert.Equal(Hit(null, ("bow_damage_+%", 70)), Hit(null, (Rule, 1), ("base_projectile_speed_+%", 40), ("base_arrow_speed_+%", 30)), 1.01);
        Assert.Equal(Hit(null, ("bow_damage_+%", -20)), Hit(null, (Rule, 1), ("base_projectile_speed_+%", -20)), 1.01);
    }

    // Three metres are 30 units of radius: five enemies at a cell a third further are only within reach with the larger area.
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(100)]
    public void The_surrounded_area_grows(int value)
    {
        if (Off) return;
        double reach = 0;
        for (int x = 1; x < 60; x++)
        {
            var s = Fight("ArmourBreakerPlayer", 1, [.. Enumerable.Range(0, 5).Select(k => Still(200 + x, 200))]);
            if (value > 0) s.BonusPlayerStats["surrounded_area_of_effect_+%"] = value;
            if (s.PlayerState("virtual_is_surrounded", 1) != 0) reach = x;
        }
        double metres = InstanceSessionPoe2.AreaCells(30.0 * Math.Sqrt(1 + value / 100.0));
        Assert.InRange(reach, metres - 1, metres + 3);
    }

    static (InstanceSessionPoe2 S, uint Meta) Invoker(params (string, int)[] stats)
    {
        List<SavedGem> gems = [new(Gem("ArmourBreakerPlayer").Hash, 1, 0), new(Gem("MetaElementalInvocationPlayer").Hash, 1, 1), new(Gem("IceNovaPlayer").Hash, 1, 1, 0)];
        var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Witch, gems, [Still(210, 200)]);
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.Arrange("mana", 0.01, "on");
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        for (double t = 0.05; t < 1; t += 0.05) s.Tick(t);
        return (s, Slot(1));
    }

    static void Energise(InstanceSessionPoe2 s, uint meta, double energy) =>
        WornStats.Call(s, "AddEnergy", meta, WornStats.Call(s, "SkillStatBag", meta), energy * 100, 0, 1.0, null);

    [Fact]
    public void Invocations_hold_more_energy_and_spend_less()
    {
        if (Off) return;
        double Most(int value) { var (s, meta) = Invoker(("invocation_skill_maximum_energy_+%", value)); Energise(s, meta, 100_000); return s.EnergyOf(meta); }
        double most = Most(0);
        Assert.True(most > 0);
        Assert.Equal(Math.Round(most * 1.3, MidpointRounding.AwayFromZero), Most(30), 6);

        double needs = Gem("IceNovaPlayer").Effect.CastMs / 10.0;
        double Left(double roll, int chance)
        {
            var (s, meta) = Invoker(("invocation_spell_chance_to_cost_half_energy_%", chance));
            Energise(s, meta, needs * 1.2);
            double held = s.EnergyOf(meta);
            s.MaimRandom = new ItemWorldPoe2.Always(roll);
            s.Handle(PresetWorldPoe2.UseOn(meta, s.MonsterId(0), 210, 200), 1.1);
            for (double t = 1.1; t < 2; t += 0.05) s.Tick(t);
            return held - s.EnergyOf(meta);
        }
        Assert.Equal((needs, needs, needs / 2), (Left(0, 0), Left(0.21, 20), Left(0.19, 20)));
    }

    [Theory]
    [InlineData(0.24, 25, true)]
    [InlineData(0.26, 25, false)]
    [InlineData(0, 0, false)]
    public void A_killing_hit_with_the_weapon_gives_onslaught(double roll, int chance, bool gained)
    {
        if (Off) return;
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(mace, chance == 0 ? [] : [ItemWorldPoe2.With(("local_chance_to_gain_onslaught_on_killing_blow_%", chance))])
            with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(mace)) }], monsters: [Still(205, 200, 1)]);
        s.MaimRandom = new ItemWorldPoe2.Always(roll);
        double killed = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
        Assert.Equal(0, s.MonsterLife(0));
        Assert.Equal((gained, false), (s.HasBuff(s.PlayerId, "onslaught", killed + 3.9), s.HasBuff(s.PlayerId, "onslaught", killed + 4.1)));
    }

    [Theory]
    [InlineData(0.29, 8)]
    [InlineData(0.31, 0)]
    public void Glory_is_kept_by_chance(double roll, double left)
    {
        if (Off) return;
        var s = Fight("HammerOfTheGodsPlayer", 1, [Still(215, 200)]);
        s.BonusPlayerStats["chance_to_retain_40%_of_glory_on_use_%"] = 30;
        s.MaimRandom = new ItemWorldPoe2.Always(roll);
        s.FillGlory(1);
        Use(s, 1, 4, 15);
        Assert.Equal(left, s.GloryOf("HammerOfTheGodsPlayer"), 6);      // 40 % of 20
    }

    [Theory]
    [InlineData(25, 0, 5)]
    [InlineData(25, 50, 7.4)]      // 37.5 % cut to 37
    public void A_marks_activation_gives_a_skill_glory(int percent, int generation, double glory)
    {
        if (Off) return;
        var s = Fight("HammerOfTheGodsPlayer", 1, [Still(215, 200)]);
        s.BonusPlayerStats["mark_grants_%_max_glory_to_random_skill_on_activate"] = percent;
        s.BonusPlayerStats["glory_generation_+%"] = generation;
        WornStats.Call(s, "GloryOfMark", 1.0);
        Assert.Equal(glory, s.GloryOf("HammerOfTheGodsPlayer"), 6);
    }

    // The last bolt of the magazine bleeds, the ones before it do not.
    [Fact]
    public void The_final_bolt_bleeds()
    {
        if (Off) return;
        var crossbow = ItemWorldPoe2.Types.Values.First(t => t.Name == "Tense Crossbow");
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Armour Piercing Rounds");
        foreach (bool worn in new[] { false, true })
        {
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(crossbow) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(crossbow)) }],
                monsters: ItemWorldPoe2.Dummies(null, (215, 200)), gems: [new(gem.Hash, 1, 0)]);
            if (worn) s.BonusPlayerStats["crossbow_final_bolt_inflicts_bleed"] = 1;
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            double t = 1;
            // The gem's skill loads, its shot's fires.
            void Shoot() { s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(skill), s.MonsterId(0), 215, 200), t); s.Handle(Convert.FromHexString("01AC00"), t + 0.01); for (double end = t + 3; t < end; t += 1 / 30.0) s.Tick(t); }
            Shoot();
            Assert.True(s.LoadedBolts(skill) > 1);
            for (int left = s.LoadedBolts(skill); left > 0; left--)
            {
                Assert.Equal(left, s.LoadedBolts(skill));
                Assert.False(s.HasBuff(s.MonsterId(0), "bleeding", t));
                Shoot();
            }
            Assert.Equal(0, s.LoadedBolts(skill));
            Assert.Equal(worn, s.HasBuff(s.MonsterId(0), "bleeding", t));
        }
    }

    [Fact]
    public void Two_more_projectiles_while_moving()
    {
        if (Off) return;
        const string Stat = "projectile_attacks_%_chance_to_fire_2_additional_projectiles_while_moving";
        double Mean(string effect, int value, bool moving)
        {
            var s = Fight(effect, 1, [Still(260, 200)], CharacterClass.Ranger);
            if (value > 0) s.BonusPlayerStats[Stat] = value;
            for (double t = 0.05; t < 1; t += 0.05) s.Tick(t);
            if (moving) s.Handle(Convert.FromHexString("00630080B400000000"), 1);     // walks east
            s.Tick(1.1);
            Assert.Equal(moving ? 1 : 0, s.PlayerState("is_moving", 1.1));
            return Enumerable.Range(1, 2000).Average(k => (int)WornStats.Call(s, "AttackProjectileCount", Slot(), 1, (ushort)k, null)!);
        }
        double plain = Mean("LightningArrowPlayer", 0, true);
        Assert.Equal(plain, Mean("LightningArrowPlayer", 100, false));
        Assert.Equal(plain + 2, Mean("LightningArrowPlayer", 100, true));
        Assert.InRange(Mean("LightningArrowPlayer", 15, true) - plain, 0.24, 0.36);
    }

    // A spell's critical hit breaks armour by its physical damage; another hit breaks none.
    [Fact]
    public void A_spells_critical_hit_breaks_armour()
    {
        if (Off) return;
        const string Stat = "armour_break_equal_to_%_physical_damage_dealt_on_critical_strike_with_spells";
        int Of(bool critical, int value)
        {
            var monster = Still(210, 200, 90_000_000) with { LevelStats = new(60, 90_000_000, 0, 0, 0, 0, 50_000) };
            var s = Fight("IceNovaPlayer", 1, [monster], CharacterClass.Witch);
            s.CombatRules = true;
            s.BonusPlayerStats["spell_minimum_added_physical_damage"] = s.BonusPlayerStats["spell_maximum_added_physical_damage"] = 3000;
            if (value > 0) s.BonusPlayerStats[Stat] = value;
            s.CombatRandom = new ItemWorldPoe2.Always(critical ? 0 : 0.99);
            int before = Armour(s);
            Use(s, 1, 3, 10);
            Assert.Equal(critical, s.LastSpellCritical);
            return before - Armour(s);
        }
        Assert.Equal((0, 0, 0), (Of(true, 0), Of(false, 20), Of(false, 0)));
        int twenty = Of(true, 20), ten = Of(true, 10);
        Assert.True(twenty > 0);
        Assert.InRange(ten * 2, twenty - 6, twenty + 6);
        // A normal monster loses three armour for each point (ArmourBreakPoe2Tests); a critical hit is 3000 or more, times its bonus.
        Assert.InRange(twenty, 3 * 3000 * 0.2 * 1.9, 3 * 3000 * 0.2 * 3.2);
    }

    // Blocked while the shield is raised: the share gets through, and so much of the physical damage as lightning.
    [Fact]
    public void A_raised_shield_lets_its_share_through()
    {
        if (Off) return;
        const string Share = "block_%_damage_taken_while_active_blocking", Lightning = "physical_hit_and_dot_damage_%_taken_as_lightning_while_active_blocking";
        int Taken(bool raised, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["blocking all"] with { Foe = new(1000), Stats = Stats(("additional_block_%", 500), ("maximum_block_chance_override", 100), ("base_maximum_life", 100_000), ("life_regeneration_rate_+%", -100_000)) }, Stats(stats));
            s.HitTypes = new([.. Enumerable.Repeat((1_000_000, 1000), 100)], new Dictionary<string, Poe2HitTypes.VarietyHits>
            { ["Metadata/Monsters/Test/Brute"] = new(new Poe2HitTypes.Hit("blow", new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Physical] = 100 }, new Dictionary<string, int>()) { Attack = true }, null) });
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            if (raised)
            {
                var up = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SkillCastPoe2));
                typeof(SkillCastPoe2).GetProperty("Seconds")!.SetValue(up, 1000.0);     // it stays up: nobody holds its button here
                WornStats.Set(s, "_block", up);
            }
            int before = s.PlayerLife;
            for (double end = t + 10; t < end && s.LastDefence == InstanceSessionPoe2.DefenceOutcome.None;) t = Bench.Play(s, t, t + 1 / 30.0);
            Assert.Equal(InstanceSessionPoe2.DefenceOutcome.Blocked, s.LastDefence);
            return before - s.PlayerLife;
        }
        Assert.Equal((0, 0, 0), (Taken(false), Taken(true), Taken(false, (Share, 15))));
        int base15 = Taken(false, ("base_block_%_damage_taken", 15));
        Assert.True(base15 > 0);
        Assert.Equal(base15, Taken(true, (Share, 15)));
        Assert.Equal(Taken(false, ("base_block_%_damage_taken", 25)), Taken(true, ("base_block_%_damage_taken", 10), (Share, 15)));
        Assert.Equal(Taken(false, ("base_block_%_damage_taken", 100), ("physical_hit_and_dot_damage_%_taken_as_lightning", 50)), Taken(true, (Share, 100), (Lightning, 50)));
        Assert.Equal(Taken(false, ("base_block_%_damage_taken", 100)), Taken(false, ("base_block_%_damage_taken", 100), (Lightning, 50)));
    }

    // Each infusion's own type for eight seconds, and nothing of the other types.
    [Theory]
    [InlineData("fire_damage_+%_if_fire_infusion_collected_last_8_seconds", InfusionPoe2.Fire, "fire")]
    [InlineData("cold_damage_+%_cold_infusion_collected_last_8_seconds", InfusionPoe2.Cold, "cold")]
    [InlineData("lightning_damage_+%_if_lightning_infusion_collected_last_8_seconds", InfusionPoe2.Lightning, "lightning")]
    public void Damage_after_an_infusion_of_the_type(string stat, InfusionPoe2 type, string added)
    {
        if (Off) return;
        double Hit(double before, InfusionPoe2? gained, params (string, int)[] stats) => Bench.Strike(Bench.Plain with
        {
            Weapon = Bench.BaseOf(5), Stats = Stats(($"attack_minimum_added_{added}_damage", 10_000), ($"attack_maximum_added_{added}_damage", 10_000)),
            Before = (s, t) => { if (gained is { } g) _ = s.GainInfusion(g, 1, t).ToList(); return Bench.Play(s, t, t + before); },
        }, Stats(stats), null).Hit;
        double plain = Hit(1, type), more = Hit(1, type, ($"{added}_damage_+%", 50));
        Assert.True(more > plain + 4000);
        Assert.Equal(more, Hit(1, type, (stat, 50)), 1.01);
        Assert.Equal(plain, Hit(8.5, type, (stat, 50)), 1.01);
        Assert.Equal(plain, Hit(1, null, (stat, 50)), 1.01);
        Assert.Equal(plain, Hit(1, type == InfusionPoe2.Fire ? InfusionPoe2.Cold : InfusionPoe2.Fire, (stat, 50)), 1.01);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void Damage_with_five_blades_in_the_presence(int blades, bool counts)
    {
        if (Off) return;
        double Hit(params (string, int)[] stats) => Bench.Strike(Bench.Plain with
        {
            Weapon = Bench.BaseOf(5), Also = "EarthrendPlayer", Stats = Stats(("attack_minimum_added_physical_damage", 10_000), ("attack_maximum_added_physical_damage", 10_000)),
            Before = (s, t) =>
            {
                for (int k = 0; k < blades; k++) WornStats.Call(s, "TriggerBlade", InstanceGemsPoe2.GemSkillId(1), "EarthrendPlayer", (185 - k, 200), t);
                Assert.Equal(blades, s.PlayerState("number_of_blade_pillars_in_presence", t));
                return t;
            },
        }, Stats(stats), null).Hit;
        Assert.Equal(Hit(("damage_+%", counts ? 70 : 0)), Hit(("damage_+%_while_5_blade_pillar_in_presence", 70)), 1.01);
    }

    // ---- Desecrated and conquerors' modifiers ----

    static int OfRecord(string gem, uint key, params (string, int)[] stats)
    {
        var (s, _) = Bench.Enter(Bench.Plain, Stats(stats), gem);
        return s.PlayerSkills.First(k => k.Id == Slot()).RecordStats!.Where(x => x.Key == key).Sum(x => x.Value);
    }

    // The client rolls it after the chances of more projectiles, of a skill that says it is a dagger's (0x141d7c1ac).
    [Fact]
    public void Dagger_skills_fire_twice_the_projectiles_by_chance()
    {
        if (Off) return;
        const string Stat = "dagger_skills_%_chance_to_fire_doubled_amount_of_projectiles";
        Assert.Equal((20, 1), (OfRecord("PestilentVolleyPlayer", Protocol.Poe2Build.Stat(0x70d9), (Stat, 20)), OfRecord("PestilentVolleyPlayer", Protocol.Poe2Build.Stat(0x62e9), (Stat, 20))));
        Assert.Equal((0, 0), (OfRecord("PestilentVolleyPlayer", Protocol.Poe2Build.Stat(0x62e9)), OfRecord("LightningArrowPlayer", Protocol.Poe2Build.Stat(0x70d9), (Stat, 20))));
        double Mean(string gem, int wieldable, int chance)
        {
            var (s, _) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(wieldable) }, Stats((Stat, chance)), gem);
            return Enumerable.Range(1, 2000).Average(k => (int)WornStats.Call(s, "AttackProjectileCount", Slot(), 1, (ushort)k, null)!);
        }
        double plain = Mean("PestilentVolleyPlayer", 1, 0);
        Assert.True(plain >= 6);
        Assert.Equal(2 * plain, Mean("PestilentVolleyPlayer", 1, 100));
        Assert.InRange(Mean("PestilentVolleyPlayer", 1, 20) / plain, 1.17, 1.23);
        Assert.Equal(Mean("LightningArrowPlayer", 6, 0), Mean("LightningArrowPlayer", 6, 100));
    }

    // Loaded, a bolt fired, reloaded: full at once by the client's roll, of the action's sequence (0x141c7e530).
    [Fact]
    public void A_crossbow_reloads_at_once_by_chance()
    {
        if (Off) return;
        const string Stat = "%_chance_for_crossbow_reload_to_be_instant";
        Assert.Equal((15, 0), (OfRecord("FragmentationRoundsAmmoPlayer", Protocol.Poe2Build.Stat(0x5a3f), (Stat, 15)), OfRecord("LightningArrowPlayer", Protocol.Poe2Build.Stat(0x5a3f), (Stat, 15))));
        int rolled = 0, n = 0;
        foreach (int chance in new[] { 0, 50, 100 })
            for (int k = 0; k < 12; k++)
            {
                var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(Poe2Items.CrossbowWieldable), Targets = [new(X: 215)] }, Stats((Stat, chance)), "FragmentationRoundsAmmoPlayer");
                // Steps the action's sequence on.
                for (int w = 0; w < k; w++) { s.Handle(PresetWorldPoe2.UseAt(ActorSkillsPoe2.FirstSkillId, 1, 0), t); t = Bench.Play(s, t, t + 0.5); }
                s.Handle(PresetWorldPoe2.UseAt(Slot(), 15, 0), t);
                t = Bench.Play(s, t, t + 1);
                int loaded = s.LoadedBolts(Slot());
                Assert.True(loaded > 0);
                s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(Slot()), 15, 0), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
                t = Bench.Play(s, t + 0.01, t + 2);
                Assert.Equal(loaded - 1, s.LoadedBolts(Slot()));
                bool expected = Poe2ProjectileCount.Rolled(chance, (ushort)WornStats.Call(s, "UpcomingSequence", s.PlayerId)!, s.PlayerId, 0) > 0;
                s.Handle(PresetWorldPoe2.UseAt(Slot(), 15, 0), t);
                Bench.Play(s, t, t + 0.1);
                Assert.Equal(expected, s.LoadedBolts(Slot()) == loaded);
                Assert.True(chance is 50 || expected == (chance == 100));
                if (chance == 50) { n++; if (expected) rolled++; }
            }
        Assert.True(n == 12 && rolled >= 0);
    }

    // Each kind of totem has its own (0x14276bf1b). Shockwave Totem strikes, Dark Effigy casts.
    [Theory]
    [InlineData("ShockwaveTotemPlayer", "additional_melee_attacking_totems_allowed", "additional_spell_casting_totems_allowed")]
    [InlineData("DarkEffigyPlayer", "additional_spell_casting_totems_allowed", "additional_melee_attacking_totems_allowed")]
    public void One_more_totem_of_the_kind_may_stand(string gem, string own, string other)
    {
        if (Off) return;
        int Standing(params (string, int)[] stats)
        {
            var s = Fight(gem, 1, [Still(230, 200)], CharacterClass.Warrior);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            double t = 1;
            for (int k = 0; k < 4; k++)
            {
                s.Handle(PresetWorldPoe2.UseAt(Slot(), 8, 3 * k), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.1);
                for (double end = t + 2; t < end; t += 1 / 30.0) s.Tick(t);
            }
            return s.MinionIds.Count;
        }
        int plain = Standing();
        Assert.InRange(plain, 1, 2);
        Assert.Equal((plain + 1, plain), (Standing((own, 1)), Standing((other, 1))));
    }

    [Fact]
    public void Warcries_blind_whom_they_reach()
    {
        if (Off) return;
        (bool Near, bool Far, bool Later) Blinded(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(5), Targets = [new(X: 210), new(X: 900)] }, Stats(("warcries_inflict_blind", value)), "InfernalCryPlayer");
            s.Handle(PresetWorldPoe2.UseAt(Slot(), 1, 0), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.1);
            double at = t;
            for (; at < t + 3 && !s.MonsterBlinded(0, at); at += 1 / 30.0) s.Tick(at);
            return (s.MonsterBlinded(0, at), s.MonsterBlinded(1, at), s.MonsterBlinded(0, at + InstanceSessionPoe2.BlindSeconds + 0.1));
        }
        Assert.Equal((true, false, false), Blinded(1));
        Assert.Equal((false, false, false), Blinded(0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    [InlineData(35)]
    public void A_spear_inflicts_corrupted_blood_by_its_physical_damage(int percent)
    {
        if (Off) return;
        var spear = ItemWorldPoe2.Plain("Spear");
        double Blood(string type)
        {
            var s = ItemStatWeaponOnHitPoe2Tests.World([ItemWorldPoe2.Item(spear, percent == 0 ? [] : [ItemWorldPoe2.With(("local_inflict_%_of_physical_damage_as_corrupted_blood_on_hit", percent))])
                with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(spear)) }]);
            s.BonusPlayerStats[$"attack_minimum_added_{type}_damage"] = s.BonusPlayerStats[$"attack_maximum_added_{type}_damage"] = 1000;
            int damage = ItemWorldPoe2.Attack(s, 1).Damage;
            Assert.True(damage > 1000);
            Assert.InRange(s.MonsterCorruptedBlood(0), (type == "fire" ? damage - 1000 : damage) * percent / 100.0 - 1, (type == "fire" ? damage - 1000 : damage) * percent / 100.0 + 1);
            // "Hits that inflict Corrupted Blood cannot also remove Corrupted Blood with their damage" (KeywordPopups).
            double one = s.MonsterCorruptedBlood(0);
            Assert.Equal(damage, ItemWorldPoe2.Attack(s, 4).Damage);
            Assert.InRange(s.MonsterCorruptedBlood(0), 2 * one - 0.01, 2 * one + 0.01);
            return one;
        }
        Assert.Equal(percent > 0, Blood("physical") > Blood("fire"));
    }

    // Life lost to damage takes as much Corrupted Blood with it; Anaemia makes that part larger, from the hit after the one that inflicts it.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(50)]
    public void Anaemia_makes_corrupted_blood_cost_more_life(int percent)
    {
        if (Off) return;
        (int First, int Second, InstanceSessionPoe2 Session) Lost(int anaemia, double wait = 3)
        {
            var mace = ItemWorldPoe2.Plain("One Hand Mace");
            var s = ItemStatWeaponOnHitPoe2Tests.World([ItemWorldPoe2.Item(mace) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(mace)) }]);
            s.BonusPlayerStats["attack_minimum_added_physical_damage"] = s.BonusPlayerStats["attack_maximum_added_physical_damage"] = 1000;
            s.BonusPlayerStats["apply_anaemia_magnitude_on_hit"] = anaemia;
            WornStats.Call(s, "InflictCorruptedBlood", 0, 1_000_000.0);
            int first = ItemWorldPoe2.Attack(s, 1).Damage;
            return (first, ItemWorldPoe2.Attack(s, 1 + wait).Damage, s);
        }
        var plain = Lost(0);
        Assert.True(plain.First > 2000);
        Assert.Equal(plain.First, plain.Second);                                            // half of either is the blood's
        var with = Lost(percent);
        Assert.Equal(plain.First, with.First);
        Assert.Equal(plain.Second / 2.0 * (1 + percent / 100.0), with.Second - plain.Second / 2.0, 1.01);
        Assert.True(with.Session.HasBuff(with.Session.MonsterId(0), "anaemia", 5));
        Assert.False(plain.Session.HasBuff(plain.Session.MonsterId(0), "anaemia", 5));
        Assert.Equal(plain.Second, Lost(percent, wait: 70).Second);                         // it lasts 60 seconds
    }

    [Theory]
    [InlineData("Flourished Longsword", false, "ParrySwordTwoHandPlayer")]
    [InlineData("Balanced Longsword", false, "ParrySwordTwoHandPlayer")]
    [InlineData("Parrying Dagger", true, "ParryDaggerPlayer")]
    [InlineData("Parrying Dagger", false, null)]
    public void A_parrying_blade_grants_its_parry(string name, bool offHand, string? granted)
    {
        if (Off) return;
        string blade = PresetWorldPoe2.Items.Values.First(t => t.Name == name).Id;
        var (s, _) = Bench.Enter(Bench.Plain with { Weapon = offHand ? Bench.BaseOf(Poe2Items.DaggerWieldable) : blade, OffHand = offHand ? blade : null },
            Stats(("additional_strength", 300), ("additional_dexterity", 300), ("additional_intelligence", 300)));
        Assert.Equal(granted, WornStats.Call(s, "BlockingEffect"));
        Assert.Equal(granted is not null, s.PlayerSkills.Any(k => k.Id == Poe2StartingSkills.BlockingSkillId));
    }

    [Fact]
    public void Invocated_spells_deal_more_damage()
    {
        if (Off) return;
        double Dealt(bool invocated, params (string, int)[] stats)
        {
            if (!invocated) return Bench.Strike(Bench.Plain, Stats([("spell_minimum_added_cold_damage", 10_000), ("spell_maximum_added_cold_damage", 10_000), .. stats]), "IceNovaPlayer").Hit;
            var (s, meta) = Invoker([("spell_minimum_added_cold_damage", 10_000), ("spell_maximum_added_cold_damage", 10_000), .. stats]);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            Energise(s, meta, Gem("IceNovaPlayer").Effect.CastMs / 10.0 * 1.2);
            int before = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(meta, s.MonsterId(0), 210, 200), 1.1);
            for (double t = 1.1; t < 2 && s.MonsterLife(0) == before; t += 0.05) s.Tick(t);
            return before - s.MonsterLife(0);
        }
        const string Stat = "abyss_mod_damage_+%_final_with_invocated_spells";
        double plain = Dealt(true);
        Assert.True(plain > 1000);
        Assert.InRange(Dealt(true, (Stat, 50)) / plain, 1.495, 1.505);
        Assert.Equal(Dealt(false), Dealt(false, (Stat, 50)), 1.01);
    }

    // Lightning turned to cold meets the cold resistance.
    [Fact]
    public void Lightning_damage_is_converted_to_cold()
    {
        if (Off) return;
        double Hit(string resisted, params (string, int)[] stats)
        {
            var mace = ItemWorldPoe2.Plain("One Hand Mace");
            var s = ItemStatWeaponOnHitPoe2Tests.World([ItemWorldPoe2.Item(mace) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(mace)) }], monsterStats: ($"base_{resisted}_damage_resistance_%", 50));
            s.BonusPlayerStats["attack_minimum_added_lightning_damage"] = s.BonusPlayerStats["attack_maximum_added_lightning_damage"] = 10_000;
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            return ItemWorldPoe2.Attack(s, 1).Damage;
        }
        double all = Hit("fire");
        Assert.Equal(all - 5000, Hit("lightning"), 1.01);
        Assert.Equal(all, Hit("cold"), 1.01);
        Assert.Equal(all - 2000, Hit("cold", ("non_skill_base_lightning_damage_%_to_convert_to_cold", 40)), 1.01);
        Assert.Equal(all - 3000, Hit("lightning", ("non_skill_base_lightning_damage_%_to_convert_to_cold", 40)), 1.01);
    }

    // ---- Ready Stance ------------------------------------------------------------------------------------------------

    static string Sword(string name) => PresetWorldPoe2.Items.Values.First(t => t.Name == name && t.Wieldable == Poe2Items.SwordWieldable).Id;

    // A Duelist with Bloodied Blade in the first slot, its key held since 0.5 s: in Ready Stance at 4 s, unless it was let go at once.
    static InstanceSessionPoe2 Readied(bool stance, string sword, string? offHand, (int X, int Y)[] monsters, params (string, int)[] stats)
    {
        var (s, _) = Bench.Enter(Bench.Plain with { Class = CharacterClass.Duelist, Weapon = sword, OffHand = offHand, Targets = [.. monsters.Select(m => new Bench.Target(m.X, m.Y))] },
            Stats([("additional_strength", 300), ("additional_dexterity", 300), .. stats]), "ChannelledBloodiedBladePlayer");
        s.PlayerClips = PresetWorldPoe2.Clips;
        s.CombatRandom = new ItemWorldPoe2.Always(0.5);
        var type = PresetWorldPoe2.Items.Values.First(i => i.Id == sword);
        if (offHand is null && type.Implicits is { Length: > 0 })       // the bench's sword has no implicit
        {
            var sent = new List<byte[]>();
            SceneSetup.Undress(s, 0.3, sent);
            Assert.True(SceneSetup.PutOn(s, Poe2Items.Create(type), type, Poe2Equipment.MainRow(0), sent));
            SceneSetup.Dressed(s, sent);
        }
        Use(s, 0.5, 4, -10, hold: stance ? 9 : 0.05);       // away from the monsters
        Assert.Equal(stance, s.StanceBuff(4) is not null);
        return s;
    }

    static uint StanceSkill => InstanceGemsPoe2.FurtherSkillId(0);

    // The clone strikes another monster within 40 cells for half, or the same one when nobody else is there (0x141d8069b).
    [Fact]
    public void A_swords_attack_from_ready_stance_is_echoed_by_chance()
    {
        if (Off) return;
        const string Stat = "sword_skills_used_from_readied_stance_gain_additional_echoing_strike_chance_%";
        int[] Lost(bool stance, int chance, int moment, params (int X, int Y)[] others)
        {
            var s = Readied(stance, Bench.BaseOf(Poe2Items.SwordWieldable), null, [(205, 200), .. others], (Stat, chance), ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000));
            double at = 4 + moment / 100.0;
            int[] had = [.. Enumerable.Range(0, 1 + others.Length).Select(i => (int)s.MonsterLife(i))];
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), at);
            s.Handle(Release, at + 0.02);
            Run(s, at + 0.03, at + 1.5);
            return [.. had.Select((life, i) => life - (int)s.MonsterLife(i))];
        }
        int whole = Lost(true, 0, 0)[0];
        Assert.True(whole > 1000);
        Assert.InRange(Lost(true, 100, 0)[0] / (double)whole, 1.495, 1.505);
        Assert.Equal([whole], Lost(false, 100, 0));                                         // not from the stance
        var two = Lost(true, 100, 0, (200, 230));
        Assert.Equal(whole, two[0]);
        Assert.InRange(two[1] / (double)whole, 0.495, 0.505);
        Assert.Equal(0, Lost(true, 100, 0, (200, 250))[1]);                                 // too far: the first one takes it
        var three = Lost(true, 100, 0, (200, 230), (200, 175));
        Assert.Equal(whole, three[0]);
        Assert.Equal(1, three.Skip(1).Count(l => l > 0));                                   // one clone
        Assert.Equal((15, 1), (OfRecord("EarthrendPlayer", Protocol.Poe2Build.Stat(0x6faf), (Stat, 15)), OfRecord("EarthrendPlayer", Protocol.Poe2Build.Stat(0x62e6), (Stat, 15))));
        Assert.Equal(0, OfRecord("LightningArrowPlayer", Protocol.Poe2Build.Stat(0x6faf), (Stat, 15)));
    }

    // The chance is the client's own roll of the action's sequence.
    [Fact]
    public void The_echo_comes_when_the_client_rolls_it()
    {
        if (Off) return;
        const string Stat = "sword_skills_used_from_readied_stance_gain_additional_echoing_strike_chance_%";
        var s = Readied(true, Bench.BaseOf(Poe2Items.SwordWieldable), null, [(205, 200)], (Stat, 15));
        WornStats.Call(s, "BeginUse", 4.0);
        var m = s.GemModifiers(Slot());
        Assert.Equal(15, m.Stat(Stat));
        int came = 0;
        for (uint k = 1; k <= 2000; k++)
        {
            int echoes = (int)WornStats.Call(s, "StanceEchoes", m, k)!;
            Assert.Equal(Poe2ProjectileCount.Rolled(15, k, s.PlayerId, 0), echoes);
            came += echoes;
        }
        Assert.InRange(came / 2000.0, 0.12, 0.18);
    }

    // What the walk loses in the stance (half of it): less by the increases, and less again by the sword's own.
    [Fact]
    public void Ready_stance_slows_the_walk_less()
    {
        if (Off) return;
        const string Stat = "movement_speed_penalty_+%_while_performing_ready_stance";
        uint penalty = Poe2SkillStatKeys.ByName[Poe2SkillRecordStats.PacePenalty];
        string plain = Bench.BaseOf(Poe2Items.SwordWieldable);
        (int Record, double Cells) Walked(string sword, bool stance, params (string, int)[] stats)
        {
            var s = Readied(stance, sword, null, [(260, 260)], stats);
            var from = s.PlayerCellAt(4);
            s.Handle(Convert.FromHexString("00630080B400000000"), 4);
            Run(s, 4, 9);
            var to = s.PlayerCellAt(9);
            return (s.RecordStat(StanceSkill, penalty), Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Y - from.Y, 2)));
        }
        double free = Walked(plain, false).Cells;
        void Slowed(int record, double share, (int Record, double Cells) walked)
        {
            Assert.Equal(record, walked.Record);
            Assert.InRange(walked.Cells / free, share - 0.03, share + 0.03);
        }
        Slowed(0, 0.5, Walked(plain, true));
        Slowed(-20, 0.6, Walked(plain, true, (Stat, -20)));
        Slowed(-25, 0.625, Walked(Sword("Cutlass"), true));                                 // "25% less Movement Speed Penalty", its implicit
        Slowed(-40, 0.7, Walked(Sword("Cutlass"), true, (Stat, -20)));
        Assert.InRange(Walked(plain, false, (Stat, -100)).Cells / free, 0.99, 1.01);
    }

    [Fact]
    public void A_shields_parry_keeps_ready_stance()
    {
        if (Off) return;
        const string Stat = "shield_parry_mantains_readied_stance_state";
        string? After(string offHand, params (string, int)[] stats)
        {
            var s = Readied(true, Bench.BaseOf(Poe2Items.SwordWieldable), offHand, [(260, 260)], stats);
            s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.BlockingSkillId, -5, 0), 4);
            Run(s, 4.03, 5);
            return s.StanceBuff(5);
        }
        string buckler = Bench.BaseOf("Buckler"), sword = Bench.BaseOf(Poe2Items.SwordWieldable);
        Assert.Null(After(buckler));
        Assert.NotNull(After(buckler, (Stat, 1)));
        Assert.Null(After(sword, (Stat, 1)));                                               // a parrying sword is no shield
    }

    // ---- Built before, not measured ------------------------------------------------------------------------------------

    static int MaceHit(string? resisted, (string, int)[] local, params (string, int)[] stats) => MaceHit(resisted, local, null, stats);

    // A mace with this mod and this rune or soul core in its socket.
    static int MaceHit(string? resisted, (string, int)[] local, string? socketed, params (string, int)[] stats)
    {
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        var s = ItemStatWeaponOnHitPoe2Tests.World([ItemWorldPoe2.Item(mace, local.Length == 0 ? [] : [ItemWorldPoe2.With(local)],
            sockets: socketed is null ? null : [ItemWorldPoe2.Types.Values.First(t => t.Name == socketed).Hash]) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(mace)) }],
            monsterStats: ($"base_{resisted ?? "fire"}_damage_resistance_%", resisted is null ? 0 : 50));
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        return ItemWorldPoe2.Attack(s, 1).Damage;
    }

    // Each element gains the share of the whole, and meets its own resistance.
    [Theory]
    [InlineData(5)]
    [InlineData(50)]
    public void Damage_is_gained_as_all_three_elements(int percent)
    {
        if (Off) return;
        const string Stat = "non_skill_base_all_damage_%_to_gain_as_cold_fire_lightning";
        (string, int)[] big = [("attack_minimum_added_physical_damage", 10_000), ("attack_maximum_added_physical_damage", 10_000)];
        double plain = MaceHit(null, [], big);
        Assert.InRange(MaceHit(null, [], [.. big, (Stat, percent)]) / plain, 1 + 3 * percent / 100.0 - 0.001, 1 + 3 * percent / 100.0 + 0.001);
        foreach (string type in new[] { "fire", "cold", "lightning" })
            Assert.InRange(MaceHit(type, [], [.. big, (Stat, percent)]) / plain, 1 + 2.5 * percent / 100.0 - 0.001, 1 + 2.5 * percent / 100.0 + 0.001);
    }

    [Theory]
    [InlineData("fire")]
    [InlineData("cold")]
    [InlineData("lightning")]
    public void A_weapon_penetrates_every_element(string type)
    {
        if (Off) return;
        (string, int)[] added = [($"local_minimum_added_{type}_damage", 1000), ($"local_maximum_added_{type}_damage", 1000)];
        int all = MaceHit(null, added);
        Assert.Equal(all - 500, MaceHit(type, added));
        Assert.Equal(all - 250, MaceHit(type, added, "Soul Core of Topotante"));    // 25%
        Assert.Equal(all, MaceHit(null, added, "Soul Core of Topotante"));          // no resistance to lower
    }

    [Theory]
    [InlineData(50)]
    [InlineData(-30)]
    public void A_caster_weapons_rune_multiplies_the_mana_regeneration(int percent)
    {
        if (Off) return;
        const string Stat = "mana_regeneration_rate_+%_final_from_caster_weapon_runic_ward_socketable";
        var gained = Bench.Probes["mana in a second"];
        double plain = gained(Bench.Plain, null), increased = gained(Bench.Plain, Stats(("mana_regeneration_rate_+%", 100)));
        Assert.True(plain > 100);
        double more = 1 + percent / 100.0;
        Assert.InRange(gained(Bench.Plain, Stats((Stat, percent))) / plain, more - 0.01, more + 0.01);
        Assert.InRange(gained(Bench.Plain, Stats((Stat, percent), ("mana_regeneration_rate_+%", 100))) / increased, more - 0.01, more + 0.01);    // more, not increased
    }

    // The bonus grows with each critical hit of a spell in the last four seconds.
    [Fact]
    public void Spell_criticals_raise_the_bonus_of_the_next()
    {
        if (Off) return;
        const string Stat = "spell_crit_bonus_+%_per_spell_crit_recently";
        int[] Novas(int chance, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats([("spell_minimum_added_cold_damage", 10_000), ("spell_maximum_added_cold_damage", 10_000), ("spell_critical_strike_chance_+%", chance), .. stats]), "IceNovaPlayer");
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            return [.. new[] { 0, 1.5, 3, 14 }.Select(after =>
            {
                double at = t + after;
                Bench.Play(s, at - 0.5, at);
                int before = s.MonsterLife(0);
                s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 205, 200), at);
                s.Handle(Release, at + 0.02);
                Bench.Play(s, at + 0.02, at + 1.4);
                return before - s.MonsterLife(0);
            })];
        }
        int[] none = Novas(-100), critical = Novas(100_000), grown = Novas(100_000, (Stat, 40));     // each use rolls its own damage
        Assert.True(none[0] > 5000 && critical[0] - none[0] > 1000);
        double Bonus(int k) => (grown[k] - none[k]) / (double)(critical[k] - none[k]);
        Assert.InRange(Bonus(0), 0.999, 1.001);
        Assert.InRange(Bonus(1), 1.395, 1.405);
        Assert.InRange(Bonus(2), 1.795, 1.805);
        Assert.InRange(Bonus(3), 0.999, 1.001);                                             // ten seconds later
    }
}
