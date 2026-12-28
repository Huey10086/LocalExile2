using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;
using Unique = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>The volleys the client rolls itself, the boosted strikes and what else implicits do to marks, freezes, Combo and Impales
/// (Poe2ProjectileCount.RolledVolley, InstanceSessionPoe2.BaseImplicits.cs).</summary>
public class ItemStatSharedBoostsPoe2Tests
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static readonly (string, int)[] Large = [("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)];

    // The base with its implicits, each at its highest, or without them.
    static Accounts.SavedItem Base(string name, bool implicits)
    {
        var type = PresetWorldPoe2.Items.Values.First(t => t.Name == name && t.Implicits is { Length: > 0 });
        return ItemWorldPoe2.Item(type, null, implicits ? type.Implicits!.Select(m => new Accounts.SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)])) : [])
            with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    static InstanceSessionPoe2 With(string name, bool implicits, params (string, int)[] player)
    {
        var s = Hits.World([Base(name, implicits)], Hits.Level, chance: 0.5);
        foreach (var (id, v) in player) s.BonusPlayerStats[id] = v;
        return s;
    }

    static object? Field(InstanceSessionPoe2 s, string name) => SkillsEastWorldPoe2.Field(s, name);

    // ---- The volley ----

    [Fact]
    public void A_volleys_rolls_come_one_after_the_other()
    {
        int two = 0, doubled = 0;
        for (uint n = 1; n <= 4000; n++)
        {
            // Alone each has the first roll of the source; behind another one it has the second.
            Assert.Equal(Poe2ProjectileCount.RolledExtra(30, n, 0x1000), Poe2ProjectileCount.RolledVolley(30, 0, 0, n, 0x1000).Extra);
            Assert.Equal(Poe2ProjectileCount.RolledExtra(30, n, 0x1000) > 0, Poe2ProjectileCount.RolledVolley(0, 30, 0, n, 0x1000).Extra == 2);
            Assert.Equal(Poe2ProjectileCount.RolledExtra(30, n, 0x1000) > 0, Poe2ProjectileCount.RolledVolley(0, 0, 30, n, 0x1000).Doubled);
            var all = Poe2ProjectileCount.RolledVolley(100, 25, 20, n, 0x1000);
            Assert.True(all.Extra is 1 or 3);
            two += all.Extra == 3 ? 1 : 0;
            doubled += all.Doubled ? 1 : 0;
        }
        Assert.InRange(two / 4000.0, 0.22, 0.28);
        Assert.InRange(doubled / 4000.0, 0.17, 0.23);
    }

    static int Arrows(string gem, int wieldable, ushort sequence, params (string, int)[] stats)
    {
        var (s, _) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(wieldable) }, Stats(stats), gem);
        return (int)WornStats.Call(s, "AttackProjectileCount", InstanceGemsPoe2.GemSkillId(0), 1, sequence, null)!;
    }

    [Fact]
    public void A_bows_rain_skills_fire_half_as_many_arrows_again()
    {
        if (Off) return;
        int plain = Arrows("RainOfArrowsPlayer", 6, 0x8001);
        Assert.True(plain > 3);
        Assert.Equal(plain * 150 / 100, Arrows("RainOfArrowsPlayer", 6, 0x8001, ("bow_rain_skills_number_of_arrows_+%", 50)));
        Assert.Equal(Arrows("LightningArrowPlayer", 6, 0x8001), Arrows("LightningArrowPlayer", 6, 0x8001, ("bow_rain_skills_number_of_arrows_+%", 50)));
        // The client counts them from the record.
        Assert.Equal(50, Record("RainOfArrowsPlayer", 6, Protocol.Poe2Build.Stat(0x7582), ("bow_rain_skills_number_of_arrows_+%", 50)));
    }

    // "Bow Attacks fire an additional Arrow".
    [Fact]
    public void A_bow_attack_fires_an_additional_arrow()
    {
        if (Off) return;
        Assert.Equal(1, Arrows("LightningArrowPlayer", 6, 0x8001));
        Assert.Equal(2, Arrows("LightningArrowPlayer", 6, 0x8001, ("number_of_additional_arrows", 1)));
        uint unscaled = Poe2SkillStatKeys.ByName["unscaled_number_of_additional_projectiles"];
        Assert.Equal(1, Record("LightningArrowPlayer", 6, unscaled, ("number_of_additional_arrows", 1)) - Record("LightningArrowPlayer", 6, unscaled));
        // Not a spell's projectile, nor a spear's.
        foreach (var (gem, weapon) in new[] { ("FireballPlayer", 6), ("LightningSpearPlayer", 17) })
            Assert.Equal(Record(gem, weapon, unscaled), Record(gem, weapon, unscaled, ("number_of_additional_arrows", 1)));
    }

    static int Record(string gem, int wieldable, uint key, params (string, int)[] stats)
    {
        var (s, _) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(wieldable) }, Stats(stats), gem);
        return s.PlayerSkills.First(k => k.Id == InstanceGemsPoe2.GemSkillId(0)).RecordStats!.Where(x => x.Key == key).Sum(x => x.Value);
    }

    [Fact]
    public void The_client_reads_the_chances_it_rolls_from_the_record()
    {
        if (Off) return;
        Assert.Equal(20, Record("FragmentationRoundsAmmoPlayer", 18, Protocol.Poe2Build.Stat(0x758b), ("merging_skills_%_chance_to_fire_doubled_amount_of_projectiles", 20)));
        Assert.Equal(0, Record("LightningArrowPlayer", 6, Protocol.Poe2Build.Stat(0x758b), ("merging_skills_%_chance_to_fire_doubled_amount_of_projectiles", 20)));
        Assert.Equal(25, Record("LightningArrowPlayer", 6, Protocol.Poe2Build.Stat(0x757e), ("repeatable_attacks_repeat_chance_%", 25)));
        Assert.Equal(8, Record("FireballPlayer", 6, Protocol.Poe2Build.Stat(0x5bf9), ("spell_skills_fire_2_additional_projectiles_final_chance_%", 8)));
        Assert.Equal(0, Record("LightningArrowPlayer", 6, Protocol.Poe2Build.Stat(0x5bf9), ("spell_skills_fire_2_additional_projectiles_final_chance_%", 8)));
    }

    [Fact]
    public void Lightning_skills_chain_once_more_by_the_one_roll_of_the_action()
    {
        if (Off) return;
        const string lightning = "lightning_skill_additional_chain_chance_%";
        Assert.Equal(50, Record("LightningArrowPlayer", 6, Protocol.Poe2Build.Stat(0x1f6d), (lightning, 50)));
        Assert.Equal(75, Record("LightningArrowPlayer", 6, Protocol.Poe2Build.Stat(0x1f6d), (lightning, 50), ("base_additional_chain_chance_%", 25)));
        Assert.Equal(50, Record("SparkPlayer", 6, Protocol.Poe2Build.Stat(0x1f6d), (lightning, 50)));
        Assert.Equal(0, Record("FireballPlayer", 6, Protocol.Poe2Build.Stat(0x1f6d), (lightning, 50)));
        Assert.InRange(Enumerable.Range(1, 4000).Count(n => Poe2ProjectileCount.ChainsOnceMore(50, (uint)n, 0x1000)) / 4000.0, 0.47, 0.53);
        int Chains(string gem, int chance)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(6) }, chance == 0 ? null : Stats((lightning, chance)), gem);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 30, 0), t);
            return s.ArrowChains.First();
        }
        // Lightning Arrow's own arrow cannot chain (base_projectiles_cannot_chain).
        Assert.Equal((0, 1, 0), (Chains("StormcallerArrowPlayer", 0), Chains("StormcallerArrowPlayer", 100), Chains("LightningArrowPlayer", 100)));
    }

    [Fact]
    public void A_merging_shot_fires_twice_its_fragments()
    {
        if (Off) return;
        // The fragments in flight after the shot, and the life they take. Each rolls its own critical hit, and one among twenty is a
        // fragment's damage more: so none is critical here, and twice the fragments take twice the life.
        (int Fragments, int Damage) Shot(int chance)
        {
            var (s, at) = Bench.Enter(Unique.Scene("with a crossbow", Large) with
            {
                // The first use loads.
                Before = (s, t) => { s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 10, 0), t); s.Handle(Convert.FromHexString("01AC00"), t + 0.01); return Bench.Play(s, t + 0.01, t + 2.5); },
            }, Stats(("merging_skills_%_chance_to_fire_doubled_amount_of_projectiles", chance), ("critical_strike_chance_+%", -100)), "FragmentationRoundsAmmoPlayer");
            Assert.Equal(0, s.SkillProjectilesInFlight);
            var cell = s.MonsterCell(0, at);
            s.Handle(PresetWorldPoe2.UseOn(s.NextAmmoUse(InstanceGemsPoe2.GemSkillId(0)), s.MonsterId(0), cell.X, cell.Y), at);
            s.Handle(Convert.FromHexString("01AC00"), at + 0.01);
            int most = 0, life = s.MonsterLife(0);
            for (double t = at; t < at + 1; t += 1 / 60.0) { most = Math.Max(most, s.SkillProjectilesInFlight); s.Tick(t); }
            return (most, life - s.MonsterLife(0));
        }
        var (plain, doubled) = (Shot(0), Shot(100));
        Assert.True(plain is { Fragments: > 1, Damage: > 0 });
        Assert.Equal(2 * plain.Fragments, doubled.Fragments);
        Assert.InRange((double)doubled.Damage / plain.Damage, 1.99, 2.01);   // the weapon's own damage is rolled
        // The chance itself, and the roll it is taken against, are the record's.
        Assert.Equal(30, Record("FragmentationRoundsAmmoPlayer", 14, Protocol.Poe2Build.Stat(0x758b), ("merging_skills_%_chance_to_fire_doubled_amount_of_projectiles", 30)));
    }

    [Fact]
    public void A_spell_fires_two_more_projectiles()
    {
        if (Off) return;
        int Flying(int chance)
        {
            var (s, t) = Bench.Enter(Bench.Plain, chance == 0 ? null : Stats(("spell_skills_fire_2_additional_projectiles_final_chance_%", chance)), "SparkPlayer");
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 40, 0), t);
            for (double at = t; at < t + 1.5 && s.LastRelease is null; at += 0.02) s.Tick(at);
            return s.LastRelease!.Value.Points.Length;
        }
        int plain = Flying(0);
        Assert.True(plain > 0);
        Assert.Equal(plain + 2, Flying(100));
    }

    [Fact]
    public void A_repeatable_attack_repeats_an_additional_time()
    {
        if (Off) return;
        double Dealt(string gem, int chance) => 100_000_000 - Bench.Strike(Unique.Scene("with a bow", Large) with { Roll = 0.5, Before = (s, t) => { s.PlayerClips = PresetWorldPoe2.Clips; return t; } }, chance == 0 ? null : Stats(("repeatable_attacks_repeat_chance_%", chance)), gem, after: 2).Session.MonsterLife(0);
        double plain = Dealt("LightningArrowPlayer", 0);
        Assert.True(plain > 0);
        Assert.InRange(Dealt("LightningArrowPlayer", 100) / plain, 1.8, 2.2);
    }

    // ---- Marks and freezes ----

    [Fact]
    public void A_second_monster_may_be_marked()
    {
        if (Off) return;
        int Marked(int more)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Targets = [new(X: 215), new(X: 220), new(X: 225)] }, more == 0 ? null : Stats(("number_of_marks_allowed_per_type", more)), "SnipersMarkPlayer");
            var kind = ((Poe2Gems.Gem Gem, int Level, Poe2Gems.Combat Combat, Poe2SkillKinds.Info Info))WornStats.Call(s, "SkillKind", InstanceGemsPoe2.GemSkillId(0))!;
            for (int i = 0; i < 3; i++)
                WornStats.Call(s, "Curse", InstanceGemsPoe2.GemSkillId(0), kind.Gem.Effect.Id, kind.Info, kind.Combat, (0, 0), (uint?)s.MonsterId(i), t + i * 0.1);
            Assert.NotEmpty(s.MonsterDebuffs(2, t + 1));     // the newest stays
            return Enumerable.Range(0, 3).Count(i => s.MonsterDebuffs(i, t + 1).Count > 0);
        }
        Assert.Equal((1, 2, 3), (Marked(0), Marked(1), Marked(2)));
    }

    [Fact]
    public void A_freeze_may_be_consumed_once_more()
    {
        if (Off) return;
        bool[] Frozen(int more)
        {
            var (s, t) = Bench.Enter(Bench.Plain, more == 0 ? null : Stats(("freeze_consumptions_+", more)));
            s.FreezeMonster(0, t + 10);
            return [.. Enumerable.Range(1, 2).Select(n => { WornStats.Call(s, "ConsumeFreeze", 0, t + n * 0.1); return s.IsMonsterFrozen(0, t + n * 0.1); })];
        }
        Assert.Equal([false, false], Frozen(0));
        Assert.Equal([true, false], Frozen(1));
    }

    [Fact]
    public void Expended_combo_gives_tailwind()
    {
        if (Off) return;
        var (s, t) = Bench.Enter(Bench.Plain, Stats(("gain_tailwind_per_x_combo_lost_using_skills_with_global_persistent_remainder", 10)));
        int[] after = [.. new[] { 4, 4, 4, 18, 9, 1 }.Select(combo => { WornStats.Call(s, "TailwindOfCombo", combo, 0u, t); return (int)Field(s, "_tailwind")!; })];
        Assert.Equal([0, 0, 1, 3, 3, 4], after);
        (s, t) = Bench.Enter(Bench.Plain);
        WornStats.Call(s, "TailwindOfCombo", 40, 0u, t);
        Assert.Equal(0, (int)Field(s, "_tailwind")!);
    }

    [Fact]
    public void Blood_loss_is_leeched_on_the_killing_blow()
    {
        if (Off) return;
        double Leeched(int percent)
        {
            var (s, t) = Bench.Enter(Bench.Plain, percent == 0 ? null : Stats(("leech_%_blood_loss_of_target_on_kill", percent)));
            ((Dictionary<int, double>)Field(s, "_bloodLoss")!)[0] = 1000;
            WornStats.Call(s, "OnKillingBlow", 0, t);
            var all = (System.Collections.IEnumerable)Field(s, "_leech")!;
            return all.Cast<object>().Sum(l => (double)l.GetType().GetField("PerSecond")!.GetValue(l)! * (l.GetType().GetField("SecondsLeft")!.GetValue(l) is double left ? left : 0));
        }
        Assert.Equal((0.0, 200.0), (Leeched(0), Math.Round(Leeched(20), 6)));
    }

    // ---- The weapon's strikes ----

    [Fact]
    public void Vampirically_boosted_strikes_deal_and_leech_more()
    {
        if (Off) return;
        (int Damage, double Leech)[] Swings(bool implicits)
        {
            var s = With("Gothic Sword", implicits, Large);
            double at = 1;
            return [.. Enumerable.Range(0, 2).Select(_ =>
            {
                var (damage, seconds) = ItemWorldPoe2.Attack(s, at);
                at += seconds + 0.5;
                return (damage, (double)((System.Collections.ICollection)Field(s, "_leech")!).Count);
            })];
        }
        var plain = Swings(false);
        var boosted = Swings(true);
        Assert.InRange(boosted[0].Damage / (double)plain[0].Damage, 1.28, 1.32);
        Assert.Equal(plain[1].Damage, boosted[1].Damage);            // no more than once every six seconds
        Assert.True(boosted[0].Leech > plain[0].Leech);
    }

    [Fact]
    public void Holyflame_boosted_strikes_turn_to_fire_and_leave_consecrated_ground()
    {
        if (Off) return;
        var s = With("Lumen Mace", true, Large);
        s.GroundEffectsEnabled = true;
        var (_, seconds) = ItemWorldPoe2.Attack(s, 1);
        var ground = Assert.Single(s.GroundEffectsNow);
        Assert.Equal(("Consecration", false), (ground.Type, ground.Hostile));
        s.Tick(1 + seconds + 4.2);
        Assert.Empty(s.GroundEffectsNow);
        s = With("Lumen Mace", false, Large);
        s.GroundEffectsEnabled = true;
        ItemWorldPoe2.Attack(s, 1);
        Assert.Empty(s.GroundEffectsNow);
        // All of it is fire: doubled by 100 % increased fire damage, and none of it without the boost.
        double Hit(bool implicits, int fire)
        {
            var w = With("Lumen Mace", implicits, [.. Large, ("fire_damage_+%", fire)]);
            return ItemWorldPoe2.Attack(w, 1).Item1;
        }
        Assert.InRange(Hit(true, 100) / Hit(true, 0), 1.99, 2.01);
        Assert.Equal(Hit(false, 0), Hit(false, 100));
    }

    // "Your Strikes are ... Boosted once every 6 seconds" (the mace: 8), from the strike that took it.
    [Theory]
    [InlineData("Gothic Sword", 6)]
    [InlineData("Lumen Mace", 8)]
    [InlineData("Seaglass Spear", 6)]
    public void Boosted_strikes_come_every_so_many_seconds(string name, int seconds)
    {
        if (Off) return;
        var every = PresetWorldPoe2.Items.Values.First(t => t.Name == name && t.Implicits is { Length: > 0 }).Implicits!
            .SelectMany(m => m.Stats).Single(x => x.Id.EndsWith("_boosted_once_every_x_ms"));
        Assert.Equal(seconds * 1000, every.Max);
        var s = With(name, true, Large);
        double Next() => (double)Field(s, "_nextStrikeBoost")!;
        ItemWorldPoe2.Attack(s, 1);
        double next = Next();
        Assert.InRange(next, 1 + seconds, 1.1 + seconds);
        ItemWorldPoe2.Attack(s, seconds - 0.1);
        Assert.Equal(next, Next());
        ItemWorldPoe2.Attack(s, 1.2 + seconds);
        Assert.InRange(Next(), 1.2 + 2 * seconds, 1.3 + 2 * seconds);
    }

    // "Snares targets Hit", of the trap's own hits: for the four seconds a Maim lasts.
    [Fact]
    public void The_snare_traps_hits_snare()
    {
        if (Off) return;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Shrapnel Trap" && g.Kind == Poe2Gems.SkillKind);
        foreach (bool implicits in new[] { true, false })
        {
            var s = ItemWorldPoe2.World([Base("Snare Trap", implicits)], Accounts.CharacterClass.Ranger, ItemWorldPoe2.Dummies(null, (225, 200)), [new(gem.Hash, 1, 0)], roll: 0.5);
            int whole = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 20, 0), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.05);
            double struck = 1.05;
            for (; struck < 6 && s.MonsterLife(0) == whole; struck += 1 / 30.0) s.Tick(struck);
            Assert.True(s.MonsterLife(0) < whole);
            var until = (Dictionary<int, double>)Field(s, "_snaredUntil")!;
            Assert.Equal(implicits, until.ContainsKey(0));
            if (implicits) Assert.InRange(until[0] - struck, 3.9, 4.1);
        }
    }

    // Each spirit strikes another monster, the nearest first, at half the damage: not the one struck, nor one more than 40 cells away.
    [Fact]
    public void Two_spirits_echo_an_ancestrally_boosted_strike()
    {
        if (Off) return;
        int[][] Lost(bool implicits, params (int X, int Y)[] others)
        {
            var s = ItemWorldPoe2.World([Base("Seaglass Spear", implicits)], monsters: ItemWorldPoe2.Dummies(Hits.Level, [(205, 200), .. others]));
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            foreach (var (id, v) in Large) s.BonusPlayerStats[id] = v;
            double at = 1;
            int[] Lives() => [.. Enumerable.Range(0, 1 + others.Length).Select(i => (int)s.MonsterLife(i))];
            return [.. Enumerable.Range(0, 2).Select(_ =>
            {
                int[] had = Lives();
                var (_, seconds) = ItemWorldPoe2.Attack(s, at);
                at += seconds + 0.5;
                return had.Zip(Lives(), (a, b) => a - b).ToArray();
            })];
        }
        int whole = Lost(false)[0][0];
        Assert.True(whole > 0);
        Assert.Equal([whole], Lost(true)[0]);                                                        // nobody else is there
        var boosted = Lost(true, (205, 232), (205, 176), (205, 218), (205, 270));
        Assert.Equal(whole, boosted[0][0]);
        Assert.Equal((0, 0), (boosted[0][1], boosted[0][4]));
        foreach (int i in new[] { 2, 3 }) Assert.InRange(boosted[0][i] / (double)whole, 0.49, 0.51);
        Assert.Equal([whole, 0, 0, 0, 0], boosted[1]);                                                // six seconds have not passed
        Assert.Equal([0, 0], Lost(false, (205, 218), (205, 176))[0][1..]);
    }

    [Fact]
    public void A_final_strike_is_performed_twice()
    {
        if (Off) return;
        int[] Parts(int again)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(16) }, again == 0 ? null : Stats(("repeat_last_step_of_combo_attack", 1)), "IceStrikePlayer");
            s.PlayerClips = PresetWorldPoe2.Clips;
            var parts = new List<int>();
            for (int use = 0; use < 9; use++)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 215, 200), t);
                parts.Add(s.ComboPart);
                double end = (((uint, int, double End)?)Field(s, "_comboStrike"))!.Value.End;
                for (; t < end; t += 0.01) s.Tick(t);
                t = end + 0.01;
            }
            return [.. parts];
        }
        int[] plain = Parts(0);
        int final = plain.Max();
        Assert.True(final is > 0 and < 5);
        Assert.Equal(Enumerable.Range(0, 9).Select(k => k % (final + 1)), plain);
        int[] once = [.. Enumerable.Range(0, final + 1), final];
        Assert.Equal(Enumerable.Range(0, 9).Select(k => once[k % once.Length]), Parts(1));
        Assert.Equal(1, Record("IceStrikePlayer", 16, Protocol.Poe2Build.Stat(0x48e0), ("repeat_last_step_of_combo_attack", 1)));
    }

    [Fact]
    public void Targets_ignited_by_a_holyflame_strike_take_more()
    {
        if (Off) return;
        var (s, t) = Bench.Enter(Bench.Plain);
        double Taken() => (double)WornStats.Call(s, "MonsterDamageTaken", 0, t, false)!;
        double before = Taken();
        ((Dictionary<int, double>)Field(s, "_holyflameUntil")!)[0] = t + 4;
        Assert.Equal(before, Taken(), 6);                             // it does not burn
        WornStats.Call(s, "SpellAddDot", 0, "ignite", 10.0, t + 4, t);
        Assert.Equal(0.20, Taken() - before, 6);
    }

    [Fact]
    public void Snared_targets_take_more_melee_damage()
    {
        if (Off) return;
        var (s, t) = Bench.Enter(Bench.Plain);
        double Taken(bool melee) { WornStats.Set(s, "_stunHitMelee", melee); return (double)WornStats.Call(s, "MonsterDamageTaken", 0, t, false)!; }
        double before = Taken(true);
        ((Dictionary<int, double>)Field(s, "_snaredUntil")!)[0] = t + 4;
        Assert.Equal((0.20, 0.0), (Math.Round(Taken(true) - before, 6), Math.Round(Taken(false) - before, 6)));
        t += 4.1;
        Assert.Equal(before, Taken(true), 6);
    }

    [Fact]
    public void Buried_blades_are_ancestrally_boosted()
    {
        if (Off) return;
        (double Damage, double Area) Of(bool boosted)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(3) }, boosted ? Stats(("buried_blade_is_ancestrally_boosted", 1)) : null, "EarthrendPlayer");
            var gem = PresetWorldPoe2.Gems.Triggered("TriggeredBladePillarPlayer")!;
            object use = WornStats.Call(s, "AncestralBlade", WornStats.Call(s, "TriggeredUse", InstanceGemsPoe2.GemSkillId(0), gem, t), gem, t)!;
            var damage = ((int Minimum, int Maximum))use.GetType().GetMethod("Damage", [typeof(int)])!.Invoke(use, [0])!;
            return (damage.Maximum, ((SkillModifiers)use.GetType().GetProperty("Modifiers")!.GetValue(use)!).AreaIncrease);
        }
        var (plain, more) = (Of(false), Of(true));
        Assert.True(plain.Damage > 0);
        Assert.InRange(more.Damage / plain.Damage, 1.25, 1.35);
        Assert.Equal(25, more.Area - plain.Area);
    }

    // ---- Impales ----

    [Fact]
    public void Electrified_impales_give_lightning_and_explode()
    {
        if (Off) return;
        (double Extracted, double Electric) Of(string weapon)
        {
            var s = With(weapon, true);
            WornStats.Call(s, "ImpaleMonster", 0, 1000.0, 1, 0u, 0.5, false, null, true);
            var extracted = (DamagePoe2)WornStats.Call(s, "ExtractImpale", 0, 0u, 0.6, new List<byte[]>(), 0, false, false, true, null, 0)!;
            return (extracted.Total, extracted.Lightning);
        }
        Assert.Equal((300.0, 300.0), Of("Charged Dirk"));
        Assert.Equal((300.0, 0.0), Of("Gothic Sword"));

        var (w, t) = Bench.Enter(Bench.Plain with { Targets = [new(X: 215), new(X: 220), new(X: 260)] });
        int[] before = [.. Enumerable.Range(0, 3).Select(w.MonsterLife)];
        WornStats.Call(w, "AfterExtraction", 0, 0u, DamagePoe2.Of(DamageType.Lightning, 10_000), false, t);
        int[] lost = [.. Enumerable.Range(0, 3).Select(i => before[i] - w.MonsterLife(i))];
        Assert.InRange(lost[0], 1, 4000);
        Assert.Equal((lost[0], 0), (lost[1], lost[2]));
    }

    [Fact]
    public void Weapons_add_impales_and_extract_more()
    {
        if (Off) return;
        double Extracted(string weapon, bool implicits)
        {
            var s = With(weapon, implicits);
            WornStats.Call(s, "ImpaleMonster", 0, 1000.0, 3, 0u, 0.5, false, null, true);
            return ((DamagePoe2)WornStats.Call(s, "ExtractImpale", 0, 0u, 0.6, new List<byte[]>(), 0, false, false, true, null, 0)!).Total;
        }
        Assert.Equal((300.0, 600.0), (Extracted("Cinquedea", false), Extracted("Cinquedea", true)));

        int Inflicted(bool implicits, int own)
        {
            var s = With("Spike Trap", implicits, ("inflict_impale_X_times_on_hit", own));
            return (int)WornStats.Call(s, "ImpalesInflicted", 0, 0u, false, Bench.GemOf("LeapSlamPlayer").Effect, 1.0, false)!;
        }
        Assert.Equal((1, 2, 0), (Inflicted(false, 1), Inflicted(true, 1), Inflicted(true, 0)));
    }
}
