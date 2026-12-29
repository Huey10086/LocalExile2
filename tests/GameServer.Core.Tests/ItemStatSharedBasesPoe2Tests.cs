using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;
using Unique = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What the implicits of base types do that no other mod does (InstanceSessionPoe2.BaseImplicits.cs).</summary>
public class ItemStatSharedBasesPoe2Tests
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static readonly double CellsOfAMetre = InstanceSessionPoe2.AreaCells(10);
    static readonly (string, int)[] Large = [("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)];

    // The base with its implicits, each at its highest, or without them.
    static Accounts.SavedItem Base(string name, bool implicits = true)
    {
        var type = PresetWorldPoe2.Items.Values.First(t => t.Name == name && t.Implicits is { Length: > 0 });
        return ItemWorldPoe2.Item(type, null, implicits ? type.Implicits!.Select(m => new Accounts.SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)])) : [])
            with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    // One swing of the base at the monster next to the player.
    static (InstanceSessionPoe2 S, double At, int Damage) Swing(string name, bool implicits, (string, int)[]? player = null, double chance = 0.5, Action<InstanceSessionPoe2>? before = null)
    {
        var s = Hits.World([Base(name, implicits)], Hits.Level, chance: chance);
        foreach (var (id, v) in player ?? []) s.BonusPlayerStats[id] = v;
        before?.Invoke(s);
        var (damage, seconds) = ItemWorldPoe2.Attack(s, 1);
        Assert.True(damage > 0);
        return (s, 1 + seconds, damage);
    }

    // ---- The sheet ----

    [Fact]
    public void Accuracy_equal_to_the_intelligence_and_armour_from_the_evasion()
    {
        if (Off) return;
        double Of(string probe, Bench.Scene scene, params (string, int)[] stats) => Bench.Probes[probe](scene, Stats(stats));
        var smart = Unique.Scene("plain", ("additional_intelligence", 200));
        Assert.Equal(Of("intelligence", smart), Of("accuracy", smart, ("gain_accuracy_rating_equal_to_intelligence", 1)) - Of("accuracy", smart), 1.01);
        var quick = Unique.Scene("plain", ("base_evasion_rating", 1000));
        double evasion = Of("evasion", quick);
        Assert.True(evasion >= 1000);
        Assert.Equal(evasion * 0.08, Of("armour", quick, ("evasion_rating_%_to_gain_as_armour", 8)) - Of("armour", quick), 1.01);
        Assert.Equal(evasion, Of("evasion", quick, ("evasion_rating_%_to_gain_as_armour", 8)), 0.01);
    }

    [Fact]
    public void Worn_cooldown_recovery_works_as_a_nodes()
    {
        if (Off) return;
        int Recovery(params (string, int)[] ring)
        {
            var type = ItemWorldPoe2.Plain("Ring");
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type, ring.Select(r => ItemWorldPoe2.With(r))) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }],
                gems: [new Accounts.SavedGem(Bench.GemOf("SeismicCryPlayer").Hash, 20, 0)]);
            return s.PlayerSkills.First(k => k.Id == InstanceGemsPoe2.GemSkillId(0)).RecordStats!.Where(x => x.Key == SkillCooldownPoe2.CooldownSpeedStat).Sum(x => x.Value);
        }
        Assert.Equal(50, Recovery(("base_cooldown_speed_+%", 50)) - Recovery());
    }

    // ---- The hit ----

    [Fact]
    public void Chaos_damage_counts_the_corrupted_items()
    {
        if (Off) return;
        double Hit(int corrupted, int each)
        {
            var items = new[] { "Ring", "Amulet", "Belt" }.Select(ItemWorldPoe2.Plain).Select((t, i) => ItemWorldPoe2.Item(t) with
                { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(t)), Craft = i < corrupted ? new Accounts.SavedCraft(0, true) : null });
            var mace = ItemWorldPoe2.Plain("One Hand Mace");
            var s = Hits.World([ItemWorldPoe2.Item(mace) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(mace)) }, .. items], Hits.Level, chance: 0.5);
            (s.BonusPlayerStats["attack_minimum_added_chaos_damage"], s.BonusPlayerStats["attack_maximum_added_chaos_damage"]) = (10_000, 10_000);
            if (each != 0) s.BonusPlayerStats["chaos_damage_+%_per_equipped_corrupted_item"] = each;
            return ItemWorldPoe2.Attack(s, 1).Damage;
        }
        double plain = Hit(3, 0);
        Assert.True(plain > 9000);
        foreach (int n in new[] { 0, 1, 3 }) Assert.Equal(0.1 * n, (Hit(n, 10) - Hit(n, 0)) / (10_000 * PlainAttackPoe2.Grown), 0.002);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Speed", "Slow")]
    public void Lucky_physical_damage_counts_the_better_of_two_rolls(bool attack)
    {
        if (Off) return;
        double Mean(bool lucky)
        {
            string kind = attack ? "attack" : "spell";
            var scene = Unique.Scene(attack ? "with a mace" : "plain", ($"{kind}_minimum_added_physical_damage", 0), ($"{kind}_maximum_added_physical_damage", 100_000));
            double sum = 0;
            const int N = 250;
            for (int k = 0; k < N; k++)
            {
                int seed = 1000 + k;
                scene = scene with { Before = (s, t) => { WornStats.Set(s, "_random", new Random(seed)); return t; } };
                sum += Bench.Strike(scene, lucky ? Stats(("physical_damage_is_lucky", 1)) : null, attack ? null : "FireballPlayer").Hit;
            }
            return sum / N;
        }
        Assert.InRange(Mean(true) / Mean(false), 1.2, 1.48);   // 2/3 against 1/2 of the range, each within three errors of the mean
    }

    [Fact]
    public void Aimed_shot_scales_with_the_way()
    {
        if (Off) return;
        int At(double? metres, int value = 100)
        {
            var (s, _) = Bench.Enter(Bench.Plain, Stats(("critical_strike_chance_+%_from_far_combat_distance", value)));
            if (metres is { } far) WornStats.Set(s, "_hitFlown", far * CellsOfAMetre);
            return (int)WornStats.Call(s, "AimedShot")!;
        }
        Assert.Equal((0, 0, 0, 50, 100, 100, 40), (At(null), At(1), At(3.5), At(5.25), At(7.001), At(12), At(9, 40)));
    }

    [Fact]
    public void Aimed_shot_reaches_the_arrow_that_flew_far()
    {
        if (Off) return;
        // Rolled just over the bow's own chance: only what the way adds makes it critical.
        double Hit(int x, bool aims)
        {
            var scene = Unique.Scene("with a bow", Large) with { Targets = [new(X: x)], Before = (s, t) => { s.CombatRandom = new ItemWorldPoe2.Always(0.075); return t; } };
            return Bench.Strike(scene, aims ? Stats(("critical_strike_chance_+%_from_far_combat_distance", 100)) : null, "LightningArrowPlayer").Hit;
        }
        Assert.Equal(Hit(280, false), Hit(210, true), 0.01);
        Assert.True(Hit(280, true) > Hit(280, false) * 1.4);
    }

    [Fact]
    public void An_axe_of_the_range_loses_no_accuracy()
    {
        if (Off) return;
        int Landed(bool implicits, int from)
        {
            var s = Hits.World([Base("Extended Cleaver", implicits)], Hits.Level with { Evasion = 1500 });
            s.CombatRandom = new Random(5);
            int landed = 0;
            for (int k = 0; k < 400; k++) if (WornStats.Call(s, "PlayerAttackRoll", 0, Poe2StartingSkills.WeaponAttackId, (from, 200), 2 + k * 10.0, 100) is not null) landed++;
            return landed;
        }
        int near = Landed(true, 204);
        Assert.InRange(near, 20, 390);
        Assert.Equal(near, Landed(true, 105));
        Assert.True(Landed(false, 105) < near * 0.9);
    }

    // ---- Ailments and debuffs ----

    // The damage over time on the first monster after so many blows of a mace.
    static double Dot(int blows, (string, int)[] scene, params (string, int)[] stats)
    {
        var (s, t) = Bench.Enter(Unique.Scene("with a mace", scene), Stats(stats));
        for (int k = 0; k < blows; k++)
        {
            var c = s.MonsterCell(0, t);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), c.X, c.Y), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
            t = Bench.Play(s, t + 0.01, t + 1.2);
        }
        return s.MonsterSpellDot(0);
    }

    [Fact]
    public void One_more_poison_deals_its_damage()
    {
        if (Off) return;
        (string, int)[] poisons = [.. Large, ("base_chance_to_poison_on_hit_%", 100), ("base_poison_duration_+%", 400)];
        double one = Dot(1, poisons);
        Assert.True(one > 0);
        Assert.Equal(one, Dot(5, poisons), one * 0.02);      // about one swing in 1.5 s
        Assert.Equal(2 * one, Dot(5, poisons, ("number_of_additional_poison_stacks", 1)), one * 0.04);
        Assert.Equal(3 * one, Dot(6, poisons, ("number_of_additional_poison_stacks", 2)), one * 0.06);
    }

    [Fact]
    public void Cold_damage_bleeds()
    {
        if (Off) return;
        (string, int)[] bleeds = [.. Large, ("base_chance_to_inflict_bleeding_%", 100)];
        double plain = Dot(1, bleeds), more = Dot(1, [.. bleeds, ("attack_minimum_added_cold_damage", 1000), ("attack_maximum_added_cold_damage", 1000)]);
        Assert.True(plain > 0);
        Assert.Equal(plain, more, plain * 0.01);
        double cold = Dot(1, [.. bleeds, ("attack_minimum_added_cold_damage", 1000), ("attack_maximum_added_cold_damage", 1000)], ("cold_damage_can_inflict_bleeding", 1));
        Assert.InRange(cold / plain, 1.9, 2.05);
    }

    [Fact]
    public void Physical_damage_pins()
    {
        if (Off) return;
        // Less than Large: that much would pin at once, which ends the build-up.
        double Share(params (string, int)[] stats) => Bench.Strike(Unique.Scene("with a mace", ("attack_minimum_added_physical_damage", 320), ("attack_maximum_added_physical_damage", 320)), Stats(stats), null) is var u ? u.Session.MonsterPinShare(0) : 0;
        Assert.Equal(0, Share());
        Assert.True(Share(("base_physical_damage_can_pin", 1)) > 0);
    }

    [Fact]
    public void Sundered_armour_doubles_the_broken_armours_share()
    {
        if (Off) return;
        (bool Sundered, double Taken, double Later) On(bool implicits, bool broken, double chance)
        {
            var (s, t, _) = Swing("Morning Star", implicits, chance: chance, before: w =>
            {
                if (broken) ((Dictionary<int, double>)SkillsEastWorldPoe2.Field(w, "_armourFullyBrokenUntil")!)[0] = 4;
            });
            double Taken(double at) => (double)WornStats.Call(s, "MonsterDamageTaken", 0, at, true)! - (double)WornStats.Call(s, "MonsterDamageTaken", 0, at, false)!;
            return (s.MonsterSundered(0, t), Taken(t), Taken(t + 14.5));
        }
        Assert.Equal((true, 0.5, 0.5), On(true, true, 0.1));
        Assert.Equal((false, 0.25, 0.0), On(true, true, 0.5));
        Assert.Equal((false, 0.0, 0.0), On(true, false, 0.1));
        Assert.Equal((false, 0.25, 0.0), On(false, true, 0.1));
    }

    [Fact]
    public void A_hit_refreshes_the_bleeding()
    {
        if (Off) return;
        double Left(bool implicits, double chance)
        {
            var s = Hits.World([Base("Rippled Longsword", implicits)], Hits.Level, chance: chance);
            WornStats.Call(s, "SpellAddDot", 0, "bleeding", 0.001, 6.0, 1.0, "bleeding");
            var (damage, seconds) = ItemWorldPoe2.Attack(s, 1);
            Assert.True(damage > 0);
            return Bleeds(s) - (1 + seconds);
        }
        static double Bleeds(InstanceSessionPoe2 s)
        {
            foreach (object d in (System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_spellDots")!)
                if ((string)d.GetType().GetField("Key")!.GetValue(d)! == "bleeding") return (double)d.GetType().GetField("Until")!.GetValue(d)!;
            return 0;
        }
        Assert.InRange(Left(true, 0.1), 4.9, 5.1);
        Assert.InRange(Left(true, 0.5), 0, 4.9);
        Assert.InRange(Left(false, 0.1), 0, 4.9);
    }

    [Fact]
    public void The_blackfire_crossbow_ignites_for_longer()
    {
        if (Off) return;
        double Seconds(bool implicits)
        {
            // A crossbow shoots its loaded ammunition: the first use loads.
            var s = ItemWorldPoe2.World([Base("Blackfire Crossbow", implicits)], monsters: ItemWorldPoe2.Dummies(Hits.Level, (212, 200)),
                gems: [new Accounts.SavedGem(Bench.GemOf("FragmentationRoundsAmmoPlayer").Hash, 20, 0)]);
            (s.CombatRandom, s.AilmentRandom) = (new ItemWorldPoe2.Always(0.5), new ItemWorldPoe2.Always(0));
            foreach (var (id, v) in new[] { ("attack_minimum_added_fire_damage", 90_000), ("attack_maximum_added_fire_damage", 90_000), ("ignite_chance_+%", 100_000) }) s.BonusPlayerStats[id] = v;
            for (double t = 1; t < 8; t += 1 / 30.0)
            {
                if (Math.Abs(t % 1.5) < 1 / 30.0) s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(InstanceGemsPoe2.GemSkillId(0)), s.MonsterId(0), 212, 200), t);
                s.Tick(t);
                if (s.BuffsOn(s.MonsterId(0)).Contains("ignited"))
                {
                    double from = t;
                    s.Handle(Convert.FromHexString("01AC00"), t);
                    foreach (object d in (System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_spellDots")!)
                        if ((string)d.GetType().GetField("Key")!.GetValue(d)! == "ignite") return (double)d.GetType().GetField("Seconds")!.GetValue(d)!;
                }
            }
            return 0;
        }
        double plain = Seconds(false);
        Assert.True(plain > 0);
        Assert.Equal(plain * 1.2, Seconds(true), 0.001);
    }

    [Fact]
    public void Broken_stance_stores_more()
    {
        if (Off) return;
        double Stored(int more)
        {
            var (s, t) = Bench.Enter(Unique.Scene("plain", Large) with { Weapon = Bench.BaseOf(16) }, more == 0 ? null : Stats(("broken_stance_magnitude_+%", more)), "VaultingImpactPlayer");
            WornStats.Call(s, "DazeMonster", 0, t);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
            for (double end = t + 3; t < end; t += 1 / 30.0) { s.Tick(t); if (s.MonsterBrokenStance(0, t) is > 0 and var stored) return stored; }
            return 0;
        }
        double plain = Stored(0);
        Assert.True(plain > 0);
        Assert.Equal(plain * 1.5, Stored(50), 0.01 * plain);
    }

    // ---- Glory, Intimidate, Rage, infusions ----

    [Fact]
    public void Glory_comes_of_a_hit_taken_and_of_a_warcry()
    {
        if (Off || !SkillsWestWorldPoe2.Ready) return;
        double Gained(string stat, int value, int generation, string method, params object[] args)
        {
            var s = SkillsWestWorldPoe2.Fight("HammerOfTheGodsPlayer", 1, [SkillsWestWorldPoe2.Still(215, 200)]);
            s.BonusPlayerStats[stat] = value;
            if (generation != 0) s.BonusPlayerStats["glory_generation_+%"] = generation;
            WornStats.Call(s, method, args);
            return s.GloryOf("HammerOfTheGodsPlayer");
        }
        object[] hit = [new Poe2Monsters.Attack(1, 1, 1000, 7, 21391, 26777), 1.0, 0, false], cry = [0u, Bench.GemOf("SeismicCryPlayer"), 0, 1.0];
        const string Hit = "gain_X_glory_when_hit_by_an_enemy", Cry = "glory_skills_generate_X_glory_when_you_warcry";
        Assert.Equal((1.0, 2.0, 0.0), (Gained(Hit, 1, 0, "DamagePlayer", hit), Gained(Hit, 1, 100, "DamagePlayer", hit), Gained(Hit, 1, 0, "WarcrySupports", cry)));
        Assert.Equal((5.0, 7.5, 0.0), (Gained(Cry, 5, 0, "WarcrySupports", cry), Gained(Cry, 5, 50, "WarcrySupports", cry), Gained(Cry, 5, 0, "DamagePlayer", hit)));
    }

    [Fact]
    public void Enemies_are_intimidated_when_they_hit_and_when_another_dies_in_the_presence()
    {
        if (Off) return;
        (InstanceSessionPoe2 S, double At) World(params (string, int)[] stats) => Bench.Enter(Bench.Plain with { Targets = [new(), new(X: 215), new(X: 900)] }, Stats(stats));
        var attack = new Poe2Monsters.Attack(1, 1, 1000, 7, 21391, 26777);
        var (s, t) = World(("intimidate_enemies_for_X_seconds_when_they_hit_you", 4));
        WornStats.Call(s, "DamagePlayer", attack, t, 1, false);
        Assert.Equal((false, true, false), (s.MonsterIntimidated(0, t), s.MonsterIntimidated(1, t + 3.9), s.MonsterIntimidated(1, t + 4.1)));
        (s, t) = World();
        WornStats.Call(s, "DamagePlayer", attack, t, 1, false);
        Assert.False(s.MonsterIntimidated(1, t));

        bool[] Killed(int chance, double roll = 0.5)
        {
            var (w, at) = World(("chance_to_intimidate_enemies_in_presence_on_killing_blow_%", chance));
            w.ChargeRandom = new ItemWorldPoe2.Always(roll);
            WornStats.Call(w, "DamageMonster", 0, 200_000_000, at);
            Assert.Equal(0, w.MonsterLife(0));
            return [w.MonsterIntimidated(1, at + 3.9), w.MonsterIntimidated(1, at + 4.1), w.MonsterIntimidated(2, at)];
        }
        Assert.Equal([true, false, false], Killed(100));
        Assert.Equal([false, false, false], Killed(0));
        Assert.Equal((true, false), (Killed(30, 0.29)[0], Killed(30, 0.31)[0]));
    }

    [Fact]
    public void A_warcry_grants_rage_by_the_power_in_range()
    {
        if (Off) return;
        int Rage(int value, int power)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(5) }, value == 0 ? null : Stats(("warcry_grant_X_rage_per_5_power", value)), "SeismicCryPlayer");
            WornStats.Call(s, "WarcrySupports", InstanceGemsPoe2.GemSkillId(0), Bench.GemOf("SeismicCryPlayer"), power, t);
            return s.CurrentRage;
        }
        Assert.Equal((0, 0, 2, 8), (Rage(0, 20), Rage(2, 0), Rage(2, 9), Rage(2, 20)));
    }

    [Fact]
    public void A_verisium_infusion_comes_every_five_seconds()
    {
        if (Off) return;
        int After(double seconds, bool has)
        {
            var (s, t) = Bench.Enter(Bench.Plain, has ? Stats(("gain_1_verisium_infusion_every_X_seconds", 5)) : null);
            Bench.Play(s, t, t + 0.05);
            Bench.Play(s, t + 0.05, t + seconds);
            return s.Infusions(InfusionPoe2.Verisium);
        }
        Assert.Equal((0, 1, 2, 3, 0), (After(4.8, true), After(5.3, true), After(10.3, true), After(25, true), After(10.3, false)));
    }

    // ---- What skills make ----

    [Fact]
    public void Rain_skills_bolts_traps_and_projectile_attacks_take_their_stats()
    {
        if (Off) return;
        SkillModifiers Of(Poe2Gems.Gem gem, string stat, int value) => SupportsPoe2.Modifiers(gem, [], Stats((stat, value)));
        int counted = 0;
        foreach (var gem in PresetWorldPoe2.Gems.Gems.Where(g => g.Kind != Poe2Gems.SupportKind))
        {
            var types = gem.Effect.Types ?? [];
            Assert.Equal(types.Contains("Rain") ? 1 : 0, Of(gem, "rain_skills_fire_X_additional_projectiles", 1).AdditionalProjectiles);
            Assert.Equal(types.Contains("CrossbowSkill") ? 1 : 0, Of(gem, "crossbow_bolt_additional_number_of_targets_to_pierce", 1).PierceCount);
            Assert.Equal(types.Contains("ThrowsTrap") ? 1 : 0, Of(gem, "trap_skill_added_cooldown_count", 1).Stat("base_added_cooldown_count"));
            // Beside the gem's own base_projectile_speed_+%.
            Assert.Equal(types.Contains("CrossbowSkill") || types.Contains("CrossbowAmmoSkill") ? 30 : 0, Of(gem, "projectile_speed_+%_with_crossbow_skills", 30).ProjectileSpeedIncrease
                - Of(gem, "projectile_speed_+%_with_crossbow_skills", 0).ProjectileSpeedIncrease);
            Assert.Equal(types.Contains("Attack") ? -50 : 0, Of(gem, "projectile_attack_range_+%", -50).Stat("projectile_attack_range_+%"));
            if (types.Contains("Rain") || types.Contains("ThrowsTrap")) counted++;
        }
        Assert.True(counted > 4);
    }

    [Fact]
    public void An_arrow_flies_half_as_far()
    {
        if (Off) return;
        double Hit(int x, bool less) => Bench.Strike(Unique.Scene("with a bow", Large) with { Targets = [new(X: x)] }, less ? Stats(("projectile_attack_range_+%", -50)) : null, "LightningArrowPlayer").Hit;
        Assert.True(Hit(265, true) > 0 && Hit(285, false) > 0);
        Assert.Equal(0, Hit(285, true));
    }

    [Fact]
    public void Slams_leave_jagged_ground_for_four_seconds()
    {
        if (Off) return;
        (bool On, bool Late) Slam(int chance, double roll)
        {
            var use = Bench.Strike(Unique.Scene("with a mace", Large) with { Roll = roll }, chance == 0 ? null : Stats(("slams_create_jagged_ground_chance_%", chance)), "LeapSlamPlayer", after: 1);
            bool on = use.Session.MonsterOnJagged(0, use.At) < 1;
            double t = Bench.Play(use.Session, use.At, use.At + 4);
            return (on, use.Session.MonsterOnJagged(0, t) < 1);
        }
        Assert.Equal((true, false), Slam(25, 0.2));
        Assert.Equal((false, false), Slam(25, 0.3));
        Assert.Equal((false, false), Slam(0, 0.2));
    }

    [Fact]
    public void Only_an_empowered_slam_gets_the_aftershock()
    {
        if (Off) return;
        double Lost(bool empowered, int chance)
        {
            var scene = Unique.Scene("with a mace", Large) with { Before = (s, t) => { if (empowered) Empower(s); return t; } };
            var use = Bench.Strike(scene, chance == 0 ? null : Stats(("empowered_slam_aftershock_chance_%", chance)), "LeapSlamPlayer", after: 2);
            return 100_000_000 - use.Session.MonsterLife(0);
        }
        static void Empower(InstanceSessionPoe2 s)
        {
            WornStats.Set(s, "_empowersAnyAttack", true);
            WornStats.Set(s, "_empowered", 1);
        }
        Assert.Equal(2, Lost(true, 100) / Lost(true, 0), 0.01);
        Assert.Equal(3, Lost(true, 200) / Lost(true, 0), 0.01);
        Assert.Equal(1, Lost(false, 100) / Lost(false, 0), 0.001);
    }

    [Fact]
    public void The_dark_blade_adds_chaos_damage_for_each_rage()
    {
        if (Off) return;
        int Hit(bool implicits, int rage) => Swing("Dark Blade", implicits, before: s => { if (rage > 0) s.GainRageNow(rage, 0.99); }).Damage;
        int none = Hit(false, 30);
        Assert.Equal(none, Hit(true, 0) + none - Hit(false, 0));
        // 1 to 2 for each of thirty Rage, with the attack damage the Rage itself gives.
        double rage = none / (double)Hit(false, 0);
        Assert.InRange(rage, 1.1, 1.5);
        // Near both ends of the roll: a tenth of the way from 30 to 60, and nine tenths.
        double Added(double roll)
        {
            int Of(bool implicits) => Swing("Dark Blade", implicits, before: s => { WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll)); s.GainRageNow(30, 0.99); }).Damage;
            return (Of(true) - Of(false)) / rage / PlainAttackPoe2.Grown;     // the attack's share of what is added
        }
        Assert.Equal((33.0, 57.0), (Added(0.1), Added(0.9)), new Near(2));
    }

    sealed class Near(double by) : IEqualityComparer<(double A, double B)>
    {
        public bool Equals((double A, double B) x, (double A, double B) y) => Math.Abs(x.A - y.A) <= by && Math.Abs(x.B - y.B) <= by;
        public int GetHashCode((double A, double B) x) => 0;
    }

    [Fact]
    public void Melee_strikes_reach_farther()
    {
        if (Off) return;
        var seen = new List<string>();
        double From(int added)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["with a mace"] with { Targets = [new(X: 270)] }, added == 0 ? null : Stats(("melee_range_+", added)), null);
            s.Tick(t);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 270, 200), t);
            // Farther off than the longer reach (42 cells); where the swing starts: its clip moves him on from there.
            double end = t + 4;
            while (t < end && !(s.LastPlayerAction is { } a && a.SkillId == Poe2StartingSkills.WeaponAttackId && a.Start <= t)) s.Tick(t += 0.005);
            Assert.True(t < end);
            var (p, m) = (s.PlayerCellAt(t), s.MonsterCell(0, t));
            seen.Add($"+{added}: from {p} at {m}, {t:0.000} s");
            return Math.Sqrt(Math.Pow(p.X - m.X, 2) + Math.Pow(p.Y - m.Y, 2));
        }
        double plain = From(0), far = From(20);
        Assert.True(far - plain is >= 19 and <= 21, string.Join("; ", seen));     // in the same unit as the hand's attack distance
    }

    [Fact]
    public void Banners_give_more_of_their_aura()
    {
        if (Off || PresetWorldPoe2.Gems.Triggered("WarBannerPlayer") is null) return;
        int[] Given(params (string, int)[] stats)
        {
            var s = PresetWorldPoe2.InWorld(1, MonsterRarity.Normal, (225, 200));
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            s.Tick(0.5);
            WornStats.Call(s, "GainFlatGlory", WornStats.Call(s, "PlayerStatBag"), 1000, 1.0);
            s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("War Banner") | 1u << 12, 0, 0), 1);
            Assert.NotNull(s.WarBanner);
            object banner = SkillsEastWorldPoe2.Field(s, "_banner")!;
            return [.. ((System.Collections.IEnumerable)banner.GetType().GetProperty("Stats")!.GetValue(banner)!).Cast<object>().Select(x => ((ValueTuple<string, uint, int>)x).Item3)];
        }
        int[] plain = Given();
        Assert.NotEmpty(plain);
        Assert.All(plain, v => Assert.True(v > 0));
        Assert.Equal(plain.Select(v => (int)Math.Round(v * 1.2, MidpointRounding.AwayFromZero)), Given(("banner_aura_effect_+%", 20)));
        Assert.Equal(plain.Select(v => (int)Math.Round(v * 1.35, MidpointRounding.AwayFromZero)), Given(("banner_aura_effect_+%", 20), ("aura_effect_+%", 15)));
    }

    [Fact]
    public void An_offering_gives_more_of_its_buff()
    {
        if (Off) return;
        int Spells(int effect)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Also = "SummonSkeletalSnipersPlayer" }, effect == 0 ? null : Stats(("offering_spells_effect_+%", effect)), "SoulOfferingPlayer");
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 5, 0), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
            t = Bench.Play(s, t + 0.01, t + 3);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 5, 0), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
            Bench.Play(s, t, t + 2);
            foreach (object o in (System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_offerings")!) return (int)o.GetType().GetProperty("SpellIncrease")!.GetValue(o)!;
            return 0;
        }
        int plain = Spells(0);
        Assert.True(plain > 0);
        Assert.Equal(plain * 130 / 100, Spells(30));
    }

    [Fact]
    public void A_charm_gives_more_of_its_buff()
    {
        if (Off) return;
        int Resistance(bool drinks, int effect)
        {
            var type = ItemWorldPoe2.Types.Values.First(t => t.Name == "Ruby Charm" && t.Flask is not null);
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type) with { InventoryId = 12, X = 2 }]);
            s.CharmTriggers = true;
            if (effect != 0) s.BonusPlayerStats["charm_effect_+%"] = effect;
            s.Tick(0.5);
            if (drinks) WornStats.Call(s, "TriggerCharms", Poe2FlaskRules.CharmTrigger.FireDamage, 1.0, WornStats.Call(s, "PlayerStatBag"));
            return s.PlayerResistance(Poe2DamageType.Fire, 1.1);
        }
        int plain = Resistance(true, 0) - Resistance(false, 0);
        Assert.True(plain > 0);
        Assert.Equal(plain * 120 / 100, Resistance(true, 20) - Resistance(false, 20));
    }

    [Fact]
    public void The_commanders_sword_rallies_the_allies()
    {
        if (Off) return;
        double Added(bool implicits)
        {
            var s = ItemWorldPoe2.World([Base("Commander Sword", implicits)], gems: [new Accounts.SavedGem(Bench.GemOf("SummonSkeletalWarriorsPlayer").Hash, 20, 0)]);
            s.BonusPlayerStats["base_spirit"] = 1000;
            WornStats.Set(s, "_random", new Random(3));
            Bench.Play(s, 0.5, 3);
            foreach (object m in (System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_minions")!) return Enumerable.Range(0, 400).Average(_ => (double)WornStats.Call(s, "PresenceAddedDamage", m, 3.0)!);
            return double.NaN;
        }
        var weapon = PresetWorldPoe2.Items.Values.First(t => t.Name == "Commander Sword").Weapon!;
        Assert.Equal(0, Added(false));
        Assert.InRange(Added(true), (weapon.MinimumDamage + weapon.MaximumDamage) / 2 * 0.12 - 1.5, (weapon.MinimumDamage + weapon.MaximumDamage) / 2 * 0.12 + 1);
    }
}
