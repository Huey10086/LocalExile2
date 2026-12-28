using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>What single unique flasks do beside their recovery, and the lines of Vile Communion, Hinekora's Will and Belmund's
/// Bandolier (InstanceSessionPoe2.FlaskUniques.cs), each with the line and without it.</summary>
[Collection(SharedState.Name)]
public class UniqueFlasksPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static object? Call(InstanceSessionPoe2 s, string name, params object?[] args) => WornStats.Call(s, name, args);
    static T Of<T>(object of, string field) => (T)of.GetType().GetField(field)!.GetValue(of)!;
    static List<object> Recoveries(InstanceSessionPoe2 s) => [.. ((System.Collections.IEnumerable)East.Field(s, "_recoveries")!).Cast<object>()];

    const string Nova = "local_unique_flask_nova_with_chaos_damage_equal_to_%_mana_spent_during_flask_effect",
        End = "local_unique_flask_take_chaos_damage_equal_to_current_mana_%_when_flask_effect_ends";

    // The unique flask in its slot, with only the lines of these stats (all its lines when none is named).
    static InstanceSessionPoe2 With(string name, byte x, int charges, params string[] lines)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var u = ItemWorldPoe2.Uniques.ByName(name)!;
        var mods = u.Mods.Where(m => !m.Implicit && (lines.Length == 0 || m.Stats.Any(s => lines.Contains(s.Id)))).Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)])).ToList();
        var item = ItemWorldPoe2.Item(ItemWorldPoe2.Types[u.Base], mods, unique: true, word: u.Word) with { InventoryId = 12, X = x };
        var s = ItemWorldPoe2.World([item], monsters: ItemWorldPoe2.Dummies(null, (205, 200), (300, 200)));
        s.Tick(0.5);
        return Charged(s, charges);
    }

    // The one flask with so many charges.
    static InstanceSessionPoe2 Charged(InstanceSessionPoe2 s, int charges)
    {
        var flask = s.Flasks.Single();
        ((Poe2Inventory)East.Field(s, "_flasks")!).Replace(flask.Id, flask.Item with { Charges = charges });
        return s;
    }

    [Fact]
    public void Melting_Maelstrom_deals_the_mana_spent_to_enemies_within_three_metres()
    {
        if (Off) return;
        (int Near, int Far) Lost(params string[] lines)
        {
            var s = With("Melting Maelstrom", 1, 60, lines);
            s.SetPools(mana: 1);
            s.Handle(Convert.FromHexString("008C0000000001"), 1);
            Assert.Single(Recoveries(s));
            Recoveries(s)[0].GetType().GetField("Start")!.SetValue(Recoveries(s)[0], 1.0);
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "FlaskNovaTick", 1.0)!) { }
            if (East.Field(s, "_novaAt") is not null) WornStats.Set(s, "_novaMana", 80.0);
            int[] before = [s.MonsterLife(0), s.MonsterLife(1)];
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "FlaskNovaTick", 3.9)!) { }
            Assert.Equal((before[0], before[1]), (s.MonsterLife(0), s.MonsterLife(1)));
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "FlaskNovaTick", 4.0)!) { }
            var lost = (before[0] - s.MonsterLife(0), before[1] - s.MonsterLife(1));
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "FlaskNovaTick", 7.0)!) { }
            Assert.Equal(before[0] - lost.Item1, s.MonsterLife(0));   // nothing was spent since
            return lost;
        }
        Assert.Equal(((80, 0), (0, 0)), (Lost(Nova), Lost("local_flask_duration_+%")));
    }

    [Fact]
    public void Mana_spent_during_the_effect_is_counted()
    {
        if (Off) return;
        double Counted(bool during)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Targets = [new(X: 390)] }, null, "FireballPlayer");
            s.Arrange("mana", 0.05, "off");
            if (during) WornStats.Set(s, "_novaAt", 100.0);
            int mana = s.PlayerMana;
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 210, 200), t);
            Assert.True(s.PlayerMana < mana);
            return (double)East.Field(s, "_novaMana")! - (during ? mana - s.PlayerMana : 0);
        }
        Assert.Equal((0, 0), (Counted(true), Counted(false)));
    }

    [Fact]
    public void Melting_Maelstrom_burns_its_drinker_when_it_ends()
    {
        if (Off) return;
        int Lost(params string[] lines)
        {
            var s = With("Melting Maelstrom", 1, 60, lines);
            s.SetPools(mana: 1);
            s.Handle(Convert.FromHexString("008C0000000001"), 1);
            var r = Recoveries(s).Single();
            s.SetPools(mana: 40);
            int life = s.PlayerLife;
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "ManaFlaskEnded", r, 1.0)!) { }
            return life - s.PlayerLife;
        }
        double taken = 10;   // a quarter of 40
        var bare = With("Melting Maelstrom", 1, 60, Nova);
        taken = (double)Call(bare, "DotTaken", Poe2DamageType.Chaos, taken, 1.0)!;
        Assert.Equal(((int)Math.Round(taken, MidpointRounding.AwayFromZero), 0), (Lost(End), Lost(Nova)));
    }

    [Fact]
    public void Laviangas_Spirits_drinks_itself()
    {
        if (Off) return;
        (int Mana, int Charges, int Running, int ByHand) After(params string[] lines)
        {
            var s = With("Lavianga's Spirits", 1, 60, lines);
            int charges = s.Flasks.Single().Item.Charges;
            s.SetPools(mana: 1);
            for (double t = 0.6; t < 12; t += 0.1) foreach (var _ in (IEnumerable<byte[]>)Call(s, "FlaskTick", t)!) { }
            int mana = s.PlayerMana, running = Recoveries(s).Count, byHand = s.Handle(Convert.FromHexString("008C0000000001"), 12).Count;
            return (mana, charges - s.Flasks.Single().Item.Charges, running, byHand);
        }
        var with = After();
        var without = After("local_flask_amount_to_recover_+%");
        Assert.True(with.Mana > without.Mana);
        Assert.Equal((0, 1), (with.Charges, with.Running));
        Assert.Equal((1, 0), (without.Mana, without.Running));
        Assert.True(without.ByHand > with.ByHand);
    }

    [Fact]
    public void Opportunity_is_used_by_perfect_timing_only()
    {
        if (Off) return;
        int Spent(bool byHand, params string[] lines)
        {
            var s = With("Opportunity", 0, 60, lines);
            int charges = s.Flasks.Single().Item.Charges;
            s.SetPools(life: 1);
            if (byHand) s.Handle(Convert.FromHexString("008C0000000000"), 1);
            else foreach (var _ in (IEnumerable<byte[]>)Call(s, "FlasksOfPerfectTiming", 1.0)!) { }
            return charges - s.Flasks.Single().Item.Charges;
        }
        const string Manual = "local_flask_cannot_be_used_manually", Perfect = "local_flask_use_on_perfect_timing", Amount = "local_flask_amount_to_recover_+%";
        Assert.True(Spent(true, Amount) > 0);
        Assert.Equal((0, 0), (Spent(true, Manual), Spent(false, Amount)));
        Assert.True(Spent(false, Perfect) > 0);
    }

    [Fact]
    public void Opportunity_widens_the_window_of_perfect_timing()
    {
        if (Off || !PresetWorldPoe2.Ready) return;
        (double From, double To)? Window(int percent)
        {
            var s = East.InFight("SnipePlayer", 1, 1);
            if (percent > 0)
            {
                var type = typeof(InstanceSessionPoe2).GetNestedType("Recovery", System.Reflection.BindingFlags.NonPublic)!;
                object r = Activator.CreateInstance(type, InstanceCombatPoe2.LifePool, 100, 0.0, 50.0)!;
                type.GetField("Start")!.SetValue(r, 0.0);
                type.GetField("Local")!.SetValue(r, new Dictionary<string, int> { ["local_flask_grant_perfect_timing_window_+%_during_flask_effect"] = percent });
                ((System.Collections.IList)East.Field(s, "_recoveries")!).Add(r);
            }
            s.Handle(PresetWorldPoe2.UseAt(East.Skill, 10, 0), 1);
            return s.PerfectWindow;
        }
        Assert.NotNull(Window(0));
        Assert.NotNull(Window(100));
        var (plain, wide) = (Window(0)!.Value, Window(100)!.Value);
        Assert.Equal(plain.From, wide.From, 6);
        double widened = wide.To - plain.To;
        Assert.True(widened > 0.05);
        Assert.Equal(widened / 2, Window(50)!.Value.To - plain.To, 2);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(1000)]
    public void Recouped_life_and_mana_may_come_faster(int increased)
    {
        if (Off) return;
        double Seconds(double roll, bool worn, int speed = 0)
        {
            var (s, _) = Bench.Enter(Bench.Plain);
            s.MaimRandom = new ItemWorldPoe2.Always(roll);
            Dictionary<string, int> stats = new() { ["recoup_speed_+%"] = speed };
            if (worn) (stats["chance_%_for_life_mana_recoup_speed_+%_from_stat"], stats["life_mana_recoup_speed_+%_from_chance"]) = (33, increased);
            return (double)Call(s, "RecoupSecondsRolled", 8.0 / (1 + speed / 100.0), stats)!;
        }
        Assert.Equal((8.0, 8.0), (Seconds(0.32, false), Seconds(0.34, true)));
        Assert.Equal(8 / (1 + increased / 100.0), Seconds(0.32, true), 6);
        Assert.Equal(8 / (1.5 + increased / 100.0), Seconds(0.32, true, 50), 6);
    }

    // By the client's own roll (0x14222ea58): 0 to 99 from the player's id, the action's sequence and the skill's id.
    [Fact]
    public void A_skill_may_keep_its_cooldown()
    {
        if (Off) return;
        const int Chance = 33;
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        // The player has done so many actions before.
        (bool Cooling, bool Keeps) Use(ushort actions, bool worn)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Targets = [new(X: 390)] }, worn ? new Dictionary<string, int> { ["base_chance_to_avoid_cooldown_%"] = Chance } : null, "FrostBombPlayer");
            ((Dictionary<uint, ushort>)East.Field(s, "_actionSequences")!)[s.PlayerId] = actions;
            bool keeps = Poe2Lcg.Below(100, unchecked(s.PlayerId + InstanceSessionPoe2.ActionSequence(actions + 1) + skill)) < Chance;
            s.Handle(PresetWorldPoe2.UseAt(skill, 210, 200), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.02);   // let go: a held button uses the skill again when its cooldown was kept
            Bench.Play(s, t + 0.02, t + 1.5);
            return (s.CooldownEnds(skill) is not null, keeps);
        }
        var uses = Enumerable.Range(0, 12).Select(k => Use((ushort)k, true)).ToList();
        Assert.All(uses, u => Assert.Equal(!u.Keeps, u.Cooling));
        Assert.Equal(2, uses.Select(u => u.Keeps).Distinct().Count());
        // Without the stat, the same uses that kept it spend it.
        foreach (int k in Enumerable.Range(0, uses.Count).Where(i => uses[i].Keeps)) Assert.True(Use((ushort)k, false).Cooling);
    }

    [Fact]
    public void Vile_Communion_feeds_a_spell_from_the_mana_flask()
    {
        if (Off) return;
        const string Line = "consume_up_to_50%_mana_flask_charges_on_spell_cast_for_chaos_damage_over_time_+%_final_per_charge";
        var type = ItemWorldPoe2.Types.Values.First(t => t.Name == "Greater Mana Flask" && t.Flask is not null);
        int most = Poe2FlaskRules.UseOf(type.Flask!, 0, null, null).MaxCharges, half = (most + 1) / 2;
        (int Left, double Chaos, double Fire) Cast(int charges, bool worn)
        {
            var s = Charged(ItemWorldPoe2.World([ItemWorldPoe2.Item(type) with { InventoryId = 12, X = 1 }]), charges);
            if (worn) s.BonusPlayerStats[Line] = 2;
            Call(s, "FeedSpellFromFlask", 77u, 1.0);
            return (s.Flasks.Single().Item.Charges, (double)Call(s, "FlaskSpellMore", 77u, Poe2DamageType.Chaos)!, (double)Call(s, "FlaskSpellMore", 77u, Poe2DamageType.Fire)!);
        }
        Assert.Equal((most, 1.0, 1.0), Cast(most, false));
        Assert.Equal((half, 1 + 2 * (most - half) / 100.0, 1.0), Cast(most, true));
        Assert.Equal((half, 1.0, 1.0), Cast(half, true));
    }

    [Fact]
    public void Power_charges_fill_the_mana_flasks_every_eight_seconds()
    {
        if (Off) return;
        var type = ItemWorldPoe2.Types.Values.First(t => t.Name == "Greater Mana Flask" && t.Flask is not null);
        (int Gained, int Charges) After(double at, int value)
        {
            var s = Charged(ItemWorldPoe2.World([ItemWorldPoe2.Item(type) with { InventoryId = 12, X = 1 }]), 5);
            var stats = new Dictionary<string, int> { ["mana_flasks_gain_X_charges_per_power_charge_consumed_every_8_seconds"] = value };
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "GainChargesWithStats", ChargeTypePoe2.Power, 2, 1.0, new Dictionary<string, int>())!) { }
            Assert.Equal(2, s.Charges(ChargeTypePoe2.Power, 1));
            foreach (double t in new[] { 1.0, at }) foreach (var _ in (IEnumerable<byte[]>)Call(s, "PowerToFlasks", stats, t)!) { }
            return (s.Flasks.Single().Item.Charges - 5, s.Charges(ChargeTypePoe2.Power, at));
        }
        Assert.Equal(((40, 0), (20, 0), (0, 2), (0, 2)), (After(9, 20), After(9, 10), After(8.9, 20), After(9, 0)));
    }

    [Fact]
    public void Armour_and_evasion_grow_by_the_same_amount()
    {
        if (Off) return;
        (double Armour, double Evasion) Of(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain, value == 0 ? null : new Dictionary<string, int> { ["armour_and_evasion_rating_+"] = value });
            return ((double, double))Call(s, "ArmourAndEvasionLocked", t)!;
        }
        var plain = Of(0);
        foreach (int value in new[] { 200, 300 })
            Assert.Equal((plain.Armour + value, plain.Evasion + value), Of(value));
    }

    [Fact]
    public void Sprinting_is_faster_by_the_line()
    {
        if (Off) return;
        Assert.Equal((110, 100), (Poe2PassiveStats.SprintBonus(new Dictionary<string, int> { ["sprint_movement_speed_+%"] = 10 }, 100), Poe2PassiveStats.SprintBonus(new Dictionary<string, int>(), 100)));
    }

    static Dictionary<string, int> Legacies(params (string, int)[] lines) => ((IEnumerable<(string Id, int Value)>)typeof(InstanceSessionPoe2)
        .GetMethod("LegacyStats", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [lines.Select(l => (l.Item1, l.Item2)).ToList()])!)
        .ToDictionary(s => s.Id, s => s.Value);

    // The values the client's popups name, by the number of the legacy.
    [Theory]
    [InlineData(1, "base_chaos_damage_resistance_%", 45)]
    [InlineData(2, "physical_damage_reduction_rating_+%", 150)]
    [InlineData(3, "base_resist_all_elements_%", 45)]
    [InlineData(4, "critical_strike_chance_+%", 75)]
    [InlineData(5, "base_item_found_rarity_+%", 45)]
    [InlineData(6, "base_physical_damage_reduction_rating", 2000)]
    [InlineData(7, "base_evasion_rating", 2000)]
    [InlineData(8, "base_movement_velocity_+%", 30)]
    [InlineData(9, "base_fire_damage_resistance_%", 60)]
    [InlineData(9, "base_maximum_fire_damage_resistance_%", 5)]
    [InlineData(10, "base_cold_damage_resistance_%", 60)]
    [InlineData(10, "base_maximum_cold_damage_resistance_%", 5)]
    [InlineData(11, "skill_speed_+%", 30)]
    [InlineData(12, "evasion_rating_+%", 150)]
    [InlineData(13, "damage_+%", 60)]
    [InlineData(13, "consecrated_ground_while_stationary_radius", 25)]
    [InlineData(14, "base_lightning_damage_resistance_%", 60)]
    [InlineData(14, "base_maximum_lightning_damage_resistance_%", 5)]
    public void Each_mages_legacy_gives_its_bonus_once(int legacy, string stat, int value)
    {
        const string Each = "local_unique_mages_legacy_effect_+%_per_duplicate_mages_legacy";
        int other = legacy == 1 ? 2 : 1;
        Assert.Equal(value, Legacies(("local_unique_mages_legacy_1", legacy), (Each, 50))[stat]);
        Assert.Equal(value, Legacies(("local_unique_mages_legacy_1", legacy), ("local_unique_mages_legacy_2", other), (Each, 50))[stat]);
        Assert.Equal(value * 150 / 100, Legacies(("local_unique_mages_legacy_1", legacy), ("local_unique_mages_legacy_4", legacy), (Each, 50))[stat]);
        Assert.Equal(value * 150 / 100, Legacies(("local_unique_mages_legacy_1", legacy), ("local_unique_mages_legacy_2", other), ("local_unique_mages_legacy_3", legacy),
            ("local_unique_mages_legacy_4", legacy), (Each, 25))[stat]);
    }

    [Fact]
    public void Mageblood_gives_its_wearer_the_legacies()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var u = ItemWorldPoe2.Uniques.ByName("Mageblood")!;
        InstanceSessionPoe2 Worn(params int[] legacies)
        {
            int k = 0;
            var mods = u.Mods.Where(m => !m.Implicit).Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => k < 4 ? legacies[k++] : 50)])).ToList();
            return ItemWorldPoe2.World([ItemWorldPoe2.Item(ItemWorldPoe2.Types[u.Base], mods, unique: true, word: u.Word) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BeltRow) }]);
        }
        double Armour(InstanceSessionPoe2 s) => (((double, double))Call(s, "ArmourAndEvasionLocked", 1.0)!).Item1;
        double plain = Armour(Worn(1, 3, 4, 7));
        Assert.Equal((plain + 2000, plain + 4000), (Armour(Worn(1, 3, 4, 6)), Armour(Worn(1, 6, 6, 6))));   // two duplicates: twice 50 %
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void Cradle_of_Blood_turns_life_costs_into_Bloodwell(int perPercent)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var u = ItemWorldPoe2.Uniques.ByName("Cradle of Blood")!;
        var mods = u.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Id.Contains("maximum_life_spent") ? perPercent : s.Max)])).ToList();
        var s = Charged(ItemWorldPoe2.World([ItemWorldPoe2.Item(ItemWorldPoe2.Types[u.Base], mods, unique: true, word: u.Word) with { InventoryId = 12, X = 1 }]), 1);
        s.Tick(0.5);
        int life = Convert.ToInt32(East.Field(s, "_maximumLife")), mana = s.PlayerMana;
        Call(s, "FlaskChargesOfLifeCost", life / 10);
        int charges = s.Flasks.Single().Item.Charges;
        Assert.InRange(charges, 10 * perPercent, 1 + 10 * perPercent);
        int Physical() => ((Dictionary<string, int>)Call(s, "PassiveStatBag")!).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_physical");
        byte[] drink = Convert.FromHexString("008C0000000001");
        Assert.Equal(0, Physical());
        s.SetPools(mana: 5);
        Assert.NotEmpty(s.Handle(drink, 1));
        Assert.Equal((0, charges / 10), (s.Flasks.Single().Item.Charges, Physical()));
        Assert.Empty(Recoveries(s));                     // no mana recovery
        Assert.Empty(s.Handle(drink, 1.9));              // once a second
        Assert.NotEmpty(s.Handle(drink, 2.1));           // without a charge
        foreach (var _ in (IEnumerable<byte[]>)Call(s, "SupportBuffsTick", 12.9)!) { }
        Assert.Equal(charges / 10, Physical());
        foreach (var _ in (IEnumerable<byte[]>)Call(s, "SupportBuffsTick", 13.1)!) { }
        Assert.Equal(0, Physical());
    }

    [Fact]
    public void Dark_Whispers_strengthen_curses_and_take_their_toll()
    {
        if (Off) return;
        (int Whispers, int Curse, double Life, double Mana) After(bool worn, bool cursed, int seconds, int later)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Targets = [new(X: 205)] }, null);
            if (cursed)
            {
                var debuff = typeof(InstanceSessionPoe2).GetNestedType("Debuff", System.Reflection.BindingFlags.NonPublic)!;
                var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(debuff))!;
                list.Add(Activator.CreateInstance(debuff, "DespairPlayer", Poe2SkillKinds.Kind.Curse, null, t + 1000, 1.0, 1.0, new Dictionary<Poe2SkillKinds.Element, int>(), 1000.0, 1.0));
                ((System.Collections.IDictionary)East.Field(s, "_debuffs")!)[0] = list;
                Assert.Equal(["DespairPlayer"], s.MonsterDebuffs(0, t));
            }
            var stats = new Dictionary<string, int> { ["gain_dark_whispers_every_second_there_is_a_cursed_enemy_in_presence"] = worn ? 1 : 0 };
            void Run(double at) { foreach (var _ in (IEnumerable<byte[]>)Call(s, "WhispersTick", stats, 1.0, at)!) { } }
            for (int k = 0; k <= seconds; k++) Run(t + k * 1.001);
            int whispers = s.DarkWhispers, curse = ((Dictionary<string, int>)Call(s, "PassiveStatBag")!).GetValueOrDefault("curse_effect_+%");
            stats.Clear();
            double end = t + seconds * 1.001 + 8.1;
            Run(end);
            double life = Convert.ToInt32(Call(s, "WhisperLossPerMinute", end + 1)) * 4 / 60.0;
            s.SetPools(mana: Convert.ToInt32(East.Field(s, "_maximumMana")));
            int before = s.PlayerMana;
            for (int k = 1; k <= later; k++) Run(end + k * 0.999);
            return (whispers, curse, life, (before - s.PlayerMana) * 100.0 / Convert.ToInt32(East.Field(s, "_maximumMana")));
        }
        Assert.Equal((0, 0, 0.0, 0.0), After(false, true, 3, 4));
        Assert.Equal((0, 0, 0.0, 0.0), After(true, false, 3, 4));
        var three = After(true, true, 3, 6);
        Assert.Equal((3, 12, 9.0), (three.Whispers, three.Curse, three.Life));
        Assert.InRange(three.Mana, 7.5, 9.1);
    }

    // Headhunter: a rare monster's own stats and those of its aura for its allies, for sixty seconds, and only a rare one's.
    [Fact]
    public void A_killed_rare_monster_leaves_its_modifiers()
    {
        if (Off) return;
        Poe2MonsterRarity.Mod Affix(string id, string? aura, params (string, int, int)[] stats) => new(id, 1, id, true, 1, [], stats, [], false) { AuraBuff = aura };
        Dictionary<string, int> After(double later, bool worn, MonsterRarity rarity, Action<InstanceSessionPoe2>? give = null)
        {
            var monster = ItemWorldPoe2.Dummies(null, (205, 200))[0];
            monster = monster with
            {
                Object = monster.Object with { Rarity = rarity },
                Rolled = new(rarity, [], [], new Dictionary<string, int>())
                {
                    Affixes = [Affix("Speed", null, ("attack_and_cast_speed_+%", 30, 30), ("base_movement_velocity_+%", 30, 30)), Affix("Aura", "monster_aura_physical_damage", ("physical_damage_+%", 40, 40)),
                        Affix("Ghost", null, ("retaliation_godmode_ghost_duration_ms", 10000, 10000))],
                },
            };
            var s = ItemWorldPoe2.World([], monsters: [monster]);
            s.Tick(0.5);
            var before = new Dictionary<string, int>((Dictionary<string, int>)Call(s, "PassiveStatBag")!);
            if (worn) s.BonusPlayerStats["gain_rare_monster_mods_on_kill_ms"] = 1;
            if (give is null) Call(s, "OnMonsterKilled", 0, 0, 1.0); else give(s);
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "SupportBuffsTick", 1 + later)!) { }
            var now = (Dictionary<string, int>)Call(s, "PassiveStatBag")!;
            return new[] { "attack_and_cast_speed_+%", "base_movement_velocity_+%", "physical_damage_+%", "retaliation_godmode_ghost_duration_ms" }
                .ToDictionary(k => k, k => now.GetValueOrDefault(k) - before.GetValueOrDefault(k));
        }
        Assert.Equal("30 30 40 0", string.Join(" ", After(59.9, true, MonsterRarity.Rare).Values));
        Assert.All(After(60.1, true, MonsterRarity.Rare).Values, v => Assert.Equal(0, v));
        Assert.All(After(1, false, MonsterRarity.Rare).Values, v => Assert.Equal(0, v));
        Assert.All(After(1, true, MonsterRarity.Magic).Values, v => Assert.Equal(0, v));

        // Another source: its own time and number. One of the three at random is one whole modifier, or the one that cannot be passed on.
        string Given(double later, int seed, int count) => string.Join(" ", After(later, false, MonsterRarity.Rare, s =>
            { s.ChargeRandom = new Random(seed); s.GiveRareMods(0, 1, "other", 20, count); }).Values);
        Assert.Equal(("30 30 40 0", "0 0 0 0"), (Given(19.9, 1, 3), Given(20.1, 1, 3)));
        Assert.Equal(["0 0 0 0", "0 0 40 0", "30 30 0 0"], Enumerable.Range(0, 40).Select(seed => Given(1, seed, 1)).Distinct().Order(StringComparer.Ordinal));
        // Both at once: the shorter leaves the longer alone.
        Assert.Equal("30 30 40 0", string.Join(" ", After(20.1, true, MonsterRarity.Rare, s => { Call(s, "GainModsOfRare", 0, 1.0); s.GiveRareMods(0, 1, "other", 20); }).Values));
    }

    // Eventide Petals: the crystal of Frozen Locus, for every whole 5 % of cold resistance.
    [Theory]
    [InlineData(-3)]
    [InlineData(3)]
    public void Ice_Crystals_have_life_by_the_cold_resistance(int each)
    {
        if (Off) return;
        (double Left, int Cold) Crystal(int value)
        {
            var s = SkillsEastWorldPoe2.InFight("FrozenLocusPlayer", 20, 1, SkillsEastWorldPoe2.Still(206, 200));
            s.BonusPlayerStats["base_cold_damage_resistance_%"] = 103;   // 50 less by the campaign penalty
            if (value != 0) s.BonusPlayerStats["ice_crystal_maximum_life_+%_per_5%_cold_resistance"] = value;
            int cold = s.PlayerResistance(Poe2DamageType.Cold, 3);
            SkillsEastWorldPoe2.Use(s, 1, 3, x: 10);
            return (Assert.Single(s.StandingObjects).Left, cold);
        }
        var (plain, cold) = Crystal(0);
        Assert.Equal(53, cold);
        Assert.InRange(Crystal(each).Left - plain * (100 + each * (cold / 5)) / 100, -1, 1 + 30 / 100.0);   // both are cut to a whole number, once
    }

    [Fact]
    public void Ice_Crystals_have_more_life_by_the_passive_tree()
    {
        if (Off) return;
        double Crystal(int value)
        {
            var s = SkillsEastWorldPoe2.InFight("FrozenLocusPlayer", 20, 1, SkillsEastWorldPoe2.Still(206, 200));
            s.BonusPlayerStats["ice_crystal_maximum_life_+%"] = value;
            SkillsEastWorldPoe2.Use(s, 1, 3, x: 10);
            return Assert.Single(s.StandingObjects).Left;
        }
        Assert.InRange(Crystal(40) - Crystal(0) * 1.4, -1, 1.4);
    }

    // Belmund's Bandolier: no bolt goes for four seconds after an empty crossbow is loaded, in one of four loads.
    [Fact]
    public void A_loaded_crossbow_may_keep_its_bolts()
    {
        if (Off) return;
        const string Stat = "crossbow_attack_%_chance_to_not_consume_ammo_for_4_seconds_after_reloading_an_empty_clip";
        var crossbow = ItemWorldPoe2.Types.Values.First(t => t.Name == "Tense Crossbow");
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        InstanceSessionPoe2 World(int chance)
        {
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(crossbow) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(crossbow)) }],
                monsters: ItemWorldPoe2.Dummies(null, (215, 200)), gems: [new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Fragmentation Rounds").Hash, 10, 0)]);
            if (chance > 0) s.BonusPlayerStats[Stat] = chance;
            return s;
        }
        int Spent(int chance, double after)
        {
            var s = World(chance);
            double t = 1;
            void Press(double until)
            {
                s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(skill), 15, 0), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
                t = Bench.Play(s, t + 0.01, until);
            }
            Press(t + 2);
            int full = s.LoadedBolts(skill);
            for (int left = full; left > 0; left--) Press(t + 2);
            Assert.Equal(0, s.LoadedBolts(skill));
            // The load of the empty clip.
            s.Handle(PresetWorldPoe2.UseAt(skill, 15, 0), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
            for (double end = t + 5; s.LoadedBolts(skill) == 0 && t < end; t += 0.01) s.Tick(t);
            Assert.Equal(full, s.LoadedBolts(skill));
            t = Bench.Play(s, t, t + after);
            Press(t + 0.8);
            return full - s.LoadedBolts(skill);
        }
        Assert.Equal("1 0 1", $"{Spent(0, 3.9)} {Spent(100, 3.9)} {Spent(100, 4.1)}");
        var many = World(25);
        var free = (Dictionary<uint, double>)SkillsEastWorldPoe2.Field(many, "_freeBolts")!;
        int kept = 0;
        for (int i = 0; i < 400; i++) { free.Clear(); Call(many, "MayKeepBolts", skill, 1.0); kept += free.Count; }
        Assert.InRange(kept, 70, 130);
    }

    // Feral: a talisman's skill with a mace too, not with a bow or a wand; no second martial weapon, but a sceptre or a shield.
    [Fact]
    public void Feral_shapeshifts_with_melee_weapons_and_holds_one()
    {
        if (Off) return;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Molten Crash");
        Assert.Equal([26], gem.Weapons!);
        bool Allows(int wieldable, bool worn, string name = "Molten Crash")
        {
            var (s, _) = Bench.Enter(Bench.Plain);
            if (worn) s.BonusPlayerStats["keystone_feral"] = 1;
            return (bool)Call(s, "FeralAllows", PresetWorldPoe2.Gems.Gems.First(g => g.Name == name), wieldable)!;
        }
        Assert.Equal("False True True False False False", $"{Allows(5, false)} {Allows(5, true)} {Allows(16, true)} {Allows(6, true)} {Allows(2, true)} {Allows(5, true, "Boneshatter")}");
        Assert.Contains(PresetWorldPoe2.Gems.Gems, g => g.Name == "Hollow Form" && g.Weapons!.Order().SequenceEqual([1, 3, 4, 5, 8, 9, 10, 14, 16, 17, 20, 26]));

        var feral = new Dictionary<string, int> { ["keystone_feral"] = 1 };
        bool Holds(string main, string off, bool worn) => Poe2Equipment.Together(ItemWorldPoe2.Plain(main), ItemWorldPoe2.Plain(off), worn ? feral : null);
        Assert.Equal("True False", $"{Holds("One Hand Mace", "One Hand Mace", false)} {Holds("One Hand Mace", "One Hand Mace", true)}");
        Assert.Equal("True True", $"{Holds("One Hand Mace", "Sceptre", true)} {Holds("One Hand Mace", "Focus", true)}");
    }

    // Zerphi's Genesis: a corrupted gem's skill costs less while a flask works, at the lowest and the highest roll.
    [Theory]
    [InlineData(15)]
    [InlineData(25)]
    public void Corrupted_gems_cost_less_during_a_flask(int efficiency)
    {
        if (Off || !PresetWorldPoe2.Ready) return;
        int Cost(bool worn, bool corrupted, bool flask)
        {
            var s = East.InFight(["VaultingImpactPlayer", "FireballPlayer"], 20, 1);
            s.Arrange("mana", 0.02, "off");
            if (worn) s.BonusPlayerStats["corrupted_skills_have_+%_increased_skill_cost_efficiency_during_flask_effect"] = efficiency;
            var items = (Dictionary<byte, Item>)East.Field(s, "_gemItems")!;
            byte slot = (byte)InstanceGemsPoe2.SlotOf(InstanceGemsPoe2.GemSkillId(1));
            Assert.True(items.ContainsKey(slot));
            items[slot] = items[slot] with { Corrupted = corrupted };
            if (flask)
            {
                var type = typeof(InstanceSessionPoe2).GetNestedType("Recovery", System.Reflection.BindingFlags.NonPublic)!;
                object r = Activator.CreateInstance(type, InstanceCombatPoe2.LifePool, 100, 0.0, 50.0)!;
                type.GetField("Start")!.SetValue(r, 0.0);
                ((System.Collections.IList)East.Field(s, "_recoveries")!).Add(r);
            }
            return s.SkillManaCost(InstanceGemsPoe2.GemSkillId(1));
        }
        int plain = Cost(false, true, true);
        Assert.True(plain > 20, $"cost {plain}");
        Assert.Equal((int)Math.Round(plain / (1 + efficiency / 100.0), MidpointRounding.AwayFromZero), Cost(true, true, true));
        Assert.Equal((plain, plain), (Cost(true, false, true), Cost(true, true, false)));
    }

    // Nighthowl: "Every Rage also Grants 2% increased Freeze Buildup".
    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void Rage_adds_to_freeze_buildup(int rage)
    {
        if (Off) return;
        double Freeze(int perRage, int gained)
        {
            var (s, t) = Bench.Enter(Bench.Plain, perRage == 0 ? null : new Dictionary<string, int> { ["freeze_buildup_+%_per_rage"] = perRage });
            if (gained > 0) s.GainRageNow(gained, t);
            IReadOnlyList<(Poe2DamageType, int)> cold = [(Poe2DamageType.Cold, 5)];
            Call(s, "ApplyHitAilments", 0u, (Func<string, int>)(_ => 0), (Func<string, bool>)(_ => false), new SkillModifiers(), 0, cold, t, false);
            return s.MonsterBars(0).Freeze;
        }
        double plain = Freeze(0, rage);
        Assert.True(plain > 0);
        Assert.Equal(1 + 2 * rage / 100.0, Freeze(2, rage) / plain, 3);
        Assert.Equal(Freeze(0, 0), Freeze(2, 0), 9);
    }

    // Dreadroar: the Rage a warcry finds becomes empowered attacks, and life when it was full.
    [Fact]
    public void A_warcry_spends_rage_on_attacks_and_life()
    {
        if (Off || !PresetWorldPoe2.Ready) return;
        (string, int) lose = ("lose_all_rage_on_warcry_use_to_empower_1_additional_attack_per_x_rage_lost", 15), heal = ("recover_x%_of_max_life_per_max_rage_over_4_seconds_when_you_warcry_at_max_rage", 1);
        (int Attacks, int Rage) Cry(int rage, params (string, int)[] stats)
        {
            var s = East.InFight(["VaultingImpactPlayer", "InfernalCryPlayer"], 10, 1, East.Still(206, 200));
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            Assert.Equal(30, s.MaximumRage);
            s.GainRageNow(rage, 1);
            Call(s, "RageOfWarcry", false, 0.5, new List<byte[]>());   // one that empowers nothing
            Assert.Equal(stats.Contains(lose) ? 0 : rage, s.CurrentRage);
            s.GainRageNow(rage - s.CurrentRage, 1);
            East.Use(s, 1, 2.5, monsters: 1, skill: InstanceGemsPoe2.GemSkillId(1));
            return (s.EmpoweredAttacks, s.CurrentRage);
        }
        var (plain, kept) = Cry(30);
        Assert.True(plain > 0 && kept == 30, $"{plain} attacks, {kept} Rage");
        Assert.Equal("2 1 0", $"{Cry(30, lose).Attacks - plain} {Cry(29, lose).Attacks - plain} {Cry(14, lose).Attacks - plain}");
        Assert.Equal(0, Cry(30, lose).Rage);

        double Healed(int rage, double after, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, stats.Append(("base_maximum_life", 5000)).ToDictionary(x => x.Item1, x => x.Item2));
            s.GainRageNow(rage, t);
            s.Tick(t);
            s.SetPools(life: 1000);
            Call(s, "RageOfWarcry", true, t, new List<byte[]>());
            Bench.Play(s, t, t + after);
            return (s.PlayerLife - 1000.0) / s.Sheet.MaximumLife;
        }
        // By hand: 1 % for each of the 30 most is 30 % of the maximum life, half of it after two seconds.
        double alone = Healed(30, 5);
        Assert.Equal(0.30, Healed(30, 5, heal) - alone, 0.005);
        Assert.Equal(0.15, Healed(30, 2, heal) - Healed(30, 2), 0.01);
        Assert.Equal(0.30, Healed(30, 5, heal, lose) - alone, 0.005);
        Assert.Equal(Healed(29, 5), Healed(29, 5, heal), 0.0005);
    }

    // "of Giants" taken from a rare monster: 100 % more area, so the radius grows by the root of two.
    [Fact]
    public void A_giants_area_grows_the_players_skills()
    {
        if (Off || !PresetWorldPoe2.Ready) return;
        double Radius(int more)
        {
            var s = East.InFight(["VaultingImpactPlayer", "FireballPlayer"], 20, 1);
            if (more != 0) s.BonusPlayerStats["rare_monster_mod_area_of_effect_+%_final"] = more;
            return s.GemModifiers(InstanceGemsPoe2.GemSkillId(1)).RadiusMultiplier;
        }
        Assert.Equal(Math.Round(Math.Sqrt(2), 2), Radius(100) / Radius(0), 6);   // the radius counts in hundredths
    }
}
