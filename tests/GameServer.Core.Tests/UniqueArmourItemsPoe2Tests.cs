using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.UniqueArmourHitsPoe2Tests;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What single unique helmets, body armours, gloves and boots do of their own (InstanceSessionPoe2.UniqueArmourItems.cs),
/// each with its stat and without it. The amounts are the texts' and KeywordPopups' (Onslaught, Valour, Fragile Regrowth).</summary>
[Collection(SharedState.Name)]
public class UniqueArmourItemsPoe2Tests : SharedState
{
    static readonly byte[] East = Convert.FromHexString("00630080B400000000"), Stop = Convert.FromHexString("0063000000000000");

    static InstanceSessionPoe2 Beside(IReadOnlyList<Poe2Monster> monsters, params (string, int)[] stats)
    {
        var s = ItemWorldPoe2.World([], monsters: monsters);
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        s.Tick(0.9);
        return s;
    }

    // ---- Hits -------------------------------------------------------------------------------------------------------

    [Fact]
    public void Thorns_answer_a_projectile_too()
    {
        if (Off) return;
        // An imp that throws from 20 cells away (RangedMonstersPoe2Tests), and a zombie that strikes.
        int Lost(int value)
        {
            var level = new Poe2Monsters.LevelStats(1, 20, 10, 10, 0, 0, 0);
            var v = RangedMonstersPoe2Tests.SlingImp;
            var imp = new Poe2Monster(v.Id, v.Row, 1, new MonsterObjectPoe2(220, 200, 1_000_000, MonsterObjectPoe2.BaseComponents), v, level, Poe2Monsters.AttackOf(v, level), Poe2Monsters.RangedOf(v, level));
            var s = Beside([imp], ("thorns_minimum_base_physical_damage", 100), ("thorns_maximum_base_physical_damage", 100), ("thorns_proc_off_any_hit", value));
            int life = s.PlayerLife;
            for (double t = 1; t < 12 && s.PlayerLife == life; t += 0.033) s.Tick(t);
            Assert.True(s.PlayerLife < life);
            return 1_000_000 - s.MonsterLife(0);
        }
        Assert.Equal((0, 100), (Lost(0), Lost(1)));
    }

    [Fact]
    public void Thorns_answer_a_strike_once()
    {
        if (Off) return;
        double Lost(int value) => Bench.Probes["thorns"](Bench.Plain, Stats(("thorns_minimum_base_physical_damage", 100), ("thorns_maximum_base_physical_damage", 100), ("thorns_proc_off_any_hit", value)));
        Assert.True(Lost(0) > 0);
        Assert.Equal(Lost(0), Lost(1));
    }

    static int Bleeding(InstanceSessionPoe2 s, int i, ref double now)
    {
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "SpellAddDot", i, "bleeding", 100.0, now + 60, now, "bleeding")!).ToList();
        return Lost(s, i, ref now);
    }

    // The life a monster loses in a second: 100 to the bleeding, twice that when it is aggravated.
    static int Lost(InstanceSessionPoe2 s, int i, ref double now)
    {
        int life = s.MonsterLife(i);
        now = Bench.Play(s, now, now + 1);
        return (int)(Math.Round((life - s.MonsterLife(i)) / 20.0) * 20);
    }

    [Fact]
    public void A_critical_attack_aggravates_the_bleeding_on_its_target()
    {
        if (Off) return;
        int After(int chance, bool critical, bool attack, double roll = 0)
        {
            var s = Beside(ItemWorldPoe2.Dummies(null, (205, 200)), ("aggravate_bleeding_on_attack_crit_chance_%", chance));
            double t = 1;
            Assert.Equal(100, Bleeding(s, 0, ref t));
            s.MaimRandom = new ItemWorldPoe2.Always(roll);
            WornStats.Set(s, "<LastAttackCritical>k__BackingField", critical);
            WornStats.Set(s, "<LastSpellCritical>k__BackingField", critical);
            WornStats.Call(s, "UniqueAfterHit", 0, 100_000_000, attack, 0u, t);
            return Lost(s, 0, ref t);
        }
        Assert.Equal((100, 200), (After(0, true, true), After(100, true, true)));
        Assert.Equal((100, 100), (After(100, false, true), After(100, true, false)));
        Assert.Equal((200, 100), (After(50, true, true, 0.49), After(50, true, true, 0.51)));
    }

    [Theory]
    [InlineData(0, 0.0, false)]
    [InlineData(100, 0.99, true)]
    [InlineData(10, 0.09, true)]
    [InlineData(10, 0.11, false)]
    public void Attack_hits_aggravate_bleeding_by_the_chance(int chance, double roll, bool aggravated)
    {
        if (Off) return;
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(ItemWorldPoe2.Plain("One Hand Mace")) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) }], monsters: ItemWorldPoe2.Dummies(null, (205, 200)), roll: roll);
        s.BonusPlayerStats["base_aggravate_bleeding_on_attack_hit_chance_%"] = chance;
        s.Tick(0.9);
        double t = 1;
        Assert.Equal(100, Bleeding(s, 0, ref t));
        ItemWorldPoe2.Attacks(s, t, 1);
        object bleeding = Assert.Single(((System.Collections.IEnumerable)WornStats.Get(s, "_spellDots")!).Cast<object>());
        Assert.Equal(aggravated, (bool)bleeding.GetType().GetField("Aggravated")!.GetValue(bleeding)!);
    }

    [Fact]
    public void Entering_the_presence_aggravates_bleeding()
    {
        if (Off) return;
        (int Outside, int Inside, int Already) Of(int value)
        {
            var s = Beside(ItemWorldPoe2.Dummies(null, (260, 200), (205, 200)), ("aggravate_bleeding_on_enemies_when_they_enter_your_presence", value));
            double t = Bench.Play(s, 1, 2);
            int outside = Bleeding(s, 0, ref t);
            _ = Bleeding(s, 1, ref t);   // the second one stands in the presence all along
            s.BonusPlayerStats["presence_area_+%"] = 900;   // the presence comes to the first
            WornStats.Call(s, "ForgetCombatStats");
            t = Bench.Play(s, t, t + 1);
            int life = s.MonsterLife(1);
            int inside = Lost(s, 0, ref t);
            return (outside, inside, (int)(Math.Round((life - s.MonsterLife(1)) / 20.0) * 20));
        }
        Assert.Equal((100, 100, 100), Of(0));
        Assert.Equal((100, 200, 100), Of(1));
    }

    [Fact]
    public void Overkill_damage_goes_to_the_enemies_within_two_metres()
    {
        if (Off) return;
        // Two metres are 18.4 cells: the third stands outside. The first has a tenth of the life the blow takes.
        (int Near, int Far, int Dealt) Killed(int percent)
        {
            var monsters = ItemWorldPoe2.Dummies(null, (205, 200), (215, 200), (240, 200)).ToList();
            monsters[0] = monsters[0] with { Object = monsters[0].Object with { Life = 1000 } };
            var s = Beside(monsters, ("overkill_damage_%_to_nearby_enemies", percent));
            WornStats.Call(s, "DamageMonster", 0, 11_000, 1.0);
            Bench.Play(s, 1, 1.2);
            return (100_000_000 - s.MonsterLife(1), 100_000_000 - s.MonsterLife(2), s.LastOverkill);
        }
        Assert.Equal((0, 0, 10_000), Killed(0));
        Assert.Equal((3000, 0, 10_000), Killed(30));
    }

    [Fact]
    public void Accuracy_does_not_fall_off_with_the_distance()
    {
        if (Off) return;
        // The chance to hit an evading target near and far away.
        bool Lands(int x, double roll, int value)
        {
            var s = Beside(ItemWorldPoe2.Dummies(new(60, 20, 600, 10, 100, Evasion: 3000, 0), (x, 200)), ("deadeye_accuracy_unaffected_by_range", value), ("accuracy_rating", 1000));
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            return WornStats.Call(s, "PlayerAttackRoll", 0, 0u, (200, 200), 1.0, 100) is not null;
        }
        int Chance(int x, int value) => Enumerable.Range(0, 100).Count(k => Lands(x, (k + 0.5) / 100, value));
        int near = Chance(202, 0), far = Chance(290, 0);
        Assert.True(far < near - 5, $"{near} {far}");
        Assert.Equal((near, near), (Chance(202, 1), Chance(290, 1)));
    }

    // ---- Skills and movement ----------------------------------------------------------------------------------------

    [Fact]
    public void Onslaught_lasts_while_the_item_is_worn()
    {
        if (Off) return;
        var s = Beside([], ("base_should_have_onslaught_from_stat", 1));
        double t = Bench.Play(s, 1, 10), walk = s.Walk.Speed;
        Assert.Equal((1, 20), (s.PlayerState("currently_has_onslaught", t), s.CombatStats(t).GetValueOrDefault("skill_speed_+%")));
        // A charm's own lasts its time and leaves this one.
        WornStats.Call(s, "GrantSupportBuff", 0u, "onslaught", 1.0, t, new (string, uint, int)[] { ("skill_speed_+%", 19624, 20), ("base_movement_velocity_+%", 173, 10) });
        Assert.Equal(20, s.CombatStats(t).GetValueOrDefault("skill_speed_+%"));
        t = Bench.Play(s, t, t + 3);
        Assert.Equal((1, 20), (s.PlayerState("currently_has_onslaught", t), s.CombatStats(t).GetValueOrDefault("skill_speed_+%")));
        s.BonusPlayerStats.Clear();
        WornStats.Call(s, "ForgetCombatStats");
        t = Bench.Play(s, t, t + 1);
        Assert.Equal((0, 0), (s.PlayerState("currently_has_onslaught", t), s.CombatStats(t).GetValueOrDefault("skill_speed_+%")));
        Assert.Equal(walk / 1.1, s.Walk.Speed, 0.01);
    }

    [Fact]
    public void A_dodge_roll_passes_through_enemies()
    {
        if (Off) return;
        (int X, int Y) Rolled(int value, params (int, int)[] at)
        {
            var s = Beside(ItemWorldPoe2.Dummies(null, at), ("dodge_roll_phasing_without_visual", value));
            s.WalkArea = new(460, 460, (_, _) => 255);
            s.Handle(East, 1);
            s.Handle(DodgeUse, 1);
            return s.RollEnd!.Value;
        }
        (int, int)[] wall = [.. Enumerable.Range(-25, 51).Select(y => (212, 200 + 2 * y))];
        var free = Rolled(0);
        Assert.True(free.X > 220 && free.Y == 200, $"{free}");
        // The client's roll ends at a wall of enemies too long to go around.
        Assert.True(Rolled(0, wall).X < 212, $"{free} {Rolled(0, wall)}");
        Assert.Equal(free, Rolled(1, wall));
    }

    [Fact]
    public void A_sprint_is_faster_by_its_own_increase()
    {
        if (Off) return;
        double Factor(params (string, int)[] stats)
        {
            var s = Beside([], stats);
            double walk = s.Walk.Speed;
            s.Handle(East, 1);
            s.Handle(DodgeUse, 1.05);
            Bench.Play(s, 1.05, 3);
            Assert.True(s.Sprinting);
            return Math.Round(s.Walk.Speed / walk, 4);
        }
        Assert.Equal((1.5, 1.7, 1.8), (Factor(), Factor(("sprint_movement_speed_+%", 20)), Factor(("sprint_movement_speed_+%", 30))));
    }

    [Fact]
    public void Every_metre_gives_Valour()
    {
        if (Off) return;
        var s = Beside([], ("gain_X_valour_per_metre_travelled", 1), ("base_evasion_rating", 993), ("base_physical_damage_reduction_rating", 1000));
        Assert.Equal((0, 1000, 1000), (s.Valour, Rounded(s.PlayerArmour(1)), Rounded(s.PlayerEvasion(1))));
        var from = s.Walk.Cell(1);
        s.Handle(East, 1);
        double t = Bench.Play(s, 1, 4);
        // A metre is a hundred units of the ground.
        double metres = (s.Walk.Cell(t).X - from.X) * InstanceSessionPoe2.UnitsPerCell / 100;
        Assert.True(metres > 5);
        Assert.InRange(s.Valour, metres - 1.6, metres);
        Assert.Equal((1000 + 10 * s.Valour, 1000 + 10 * s.Valour), (Rounded(s.PlayerArmour(t)), Rounded(s.PlayerEvasion(t))));
        t = Bench.Play(s, t, 20);
        Assert.Equal(InstanceSessionPoe2.MaximumValour, s.Valour);
        // No Rage beside it.
        s.GainRageNow(10, t);
        Assert.Equal(0, s.CurrentRage);
        s.Handle(Stop, t);
        t = Bench.Play(s, t, t + 19);
        Assert.Equal(40, s.Valour);
        t = Bench.Play(s, t, t + 2);
        Assert.Equal((0, 1000), (s.Valour, Rounded(s.PlayerArmour(t))));
        // It takes the Rage away first.
        var raging = Beside([], ("gain_X_valour_per_metre_travelled", 1));
        raging.GainRageNow(10, 1);
        WornStats.Call(raging, "GainValour", 4, 1.0);
        Assert.Equal((6, 0), (raging.CurrentRage, raging.Valour));
        WornStats.Call(raging, "GainValour", 8, 1.0);
        Assert.Equal((0, 2), (raging.CurrentRage, raging.Valour));
        Assert.Equal(0, Walked());

        static int Walked()
        {
            var still = Beside([]);
            still.Handle(East, 1);
            Bench.Play(still, 1, 4);
            return still.Valour;
        }
        static int Rounded(double v) => (int)Math.Round(v);
    }

    // ---- Recovery ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Fragile_Regrowth_gives_back_a_tenth_for_each_second()
    {
        if (Off) return;
        (int Stacks, double Life, double Mana, int Left) After(double seconds, int value)
        {
            var s = Arena(stats: ("gain_x_fragile_regrowth_per_second", value));
            foreach (string pool in new[] { "_maximumLife", "_maximumMana" }) WornStats.Set(s, pool, 100_000);
            s.SetPools(life: 1000, mana: 0);
            double t = Bench.Play(s, 1, 1 + seconds);
            int stacks = s.FragileRegrowth, life = s.PlayerLife, mana = s.PlayerMana;
            WornStats.Set(s, "_playerLife", 1000);
            WornStats.Set(s, "_playerMana", 0);
            Struck(s, 1, t);
            int left = s.FragileRegrowth;
            s.BonusPlayerStats.Clear();
            WornStats.Call(s, "ForgetCombatStats");
            Bench.Play(s, t, t + 5);
            return (stacks, Math.Round((s.PlayerLife - 999) / 100_000.0, 2), Math.Round(s.PlayerMana / 100_000.0, 2), left);
        }
        var plain = After(3.5, 0);
        Assert.Equal((0, 0), (plain.Stacks, plain.Left));
        double mana = plain.Mana;
        var (three, most) = (After(3.5, 1), After(15, 1));
        Assert.Equal((3, 0, 10, 0), (three.Stacks, three.Left, most.Stacks, most.Left));
        Assert.Equal(plain.Life + 0.3, three.Life, 0.011);
        Assert.Equal(mana + 0.3, three.Mana, 0.011);
        Assert.True(most.Life > 0.98 && most.Mana > 0.98, $"{most}");
    }

    [Fact]
    public void The_Black_Doubt_turns_mana_into_life()
    {
        if (Off) return;
        const string Drain = "unique_body_armour_black_doubt_drain_%_mana_to_recover_life_until_full_and_dot_bypasses_es";
        (int Mana, int Life) Second(int percent, int life, int mana = 1000)
        {
            var s = Arena(stats: (Drain, percent));
            WornStats.Set(s, "_maximumMana", 1000);
            s.SetPools(life: life, mana: mana);
            WornStats.Set(s, "_playerMana", mana);
            Bench.Play(s, 1, 2);
            return (s.PlayerMana - mana, s.PlayerLife - life);
        }
        var plain = Second(0, 5000);
        var with = Second(10, 5000);
        Assert.InRange(with.Life - plain.Life, 95, 105);
        Assert.InRange(plain.Mana - with.Mana, 95 - 60, 105);   // the mana regenerates once it is not full
        Assert.Equal(0, Second(10, 20_000).Mana);               // full life: nothing sacrificed
        // Only what is missing.
        Assert.Equal(20, Second(10, 19_980).Life);

        // "Damage over Time bypasses your Energy Shield".
        (int Life, int Shield) Dot(int percent)
        {
            var s = Arena(shield: 1000, stats: (Drain, percent));
            WornStats.Set(s, "_playerMana", 0);
            var (life, shield) = (s.PlayerLife, s.PlayerEnergyShield);
            WornStats.Call(s, "GroundDamagePlayer", 100, 1.0);
            return (life - s.PlayerLife, shield - s.PlayerEnergyShield);
        }
        Assert.Equal(((0, 100), (100, 0)), (Dot(0), Dot(10)));
        Assert.Equal((0, 1000), Struck(Arena(shield: 1000, stats: (Drain, 10))));   // a hit does not
    }

    [Fact]
    public void A_consumed_corpse_fills_the_flasks()
    {
        if (Off) return;
        (int Life, int Mana) Gained(int life, int mana)
        {
            Poe2Items.ItemType Flask(string name) => ItemWorldPoe2.Types.Values.First(t => t.Name == name && t.Flask is not null);
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(Flask("Greater Life Flask"), []) with { InventoryId = 12 }, ItemWorldPoe2.Item(Flask("Greater Mana Flask"), []) with { InventoryId = 12, X = 1 }]);
            (s.BonusPlayerStats["gain_X_life_flask_charges_on_using_corpse"], s.BonusPlayerStats["gain_X_mana_flask_charges_on_using_corpse"]) = (life, mana);
            s.Tick(0.9);
            var bar = SkillsEastWorldPoe2.Field(s, "_flasks")!;
            foreach (var f in s.Flasks.ToList()) bar.GetType().GetMethod("Replace")!.Invoke(bar, [f.Id, f.Item with { Charges = 0 }]);
            WornStats.Call(s, "CorpseConsumed", 1.0);
            return (s.Flasks.First(f => f.X == 0).Item.Charges, s.Flasks.First(f => f.X == 1).Item.Charges);
        }
        Assert.Equal(((0, 0), (3, 0), (0, 2), (1, 1)), (Gained(0, 0), Gained(3, 0), Gained(0, 2), Gained(1, 1)));
    }

    // ---- Attributes and keystones -----------------------------------------------------------------------------------

    [Fact]
    public void Greymake_takes_an_attribute_for_every_level_after_the_first()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var greymake = ItemWorldPoe2.Uniques.ByName("Greymake")!;
        // Its attributes at 200 each, with and without the line.
        (int, int, int) Attributes(int level, bool line)
        {
            var type = ItemWorldPoe2.Base("Brimmed Helm");
            var mods = greymake.Mods.Where(m => line || m.Stats[0].Id != "local_all_attributes_-_per_level").Select(m => new SavedMod(m.Hash, [m.Stats[0].Id.StartsWith("local_") ? 1 : 200]));
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type, mods, unique: true, word: greymake.Word) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }]);
            WornStats.Set(s, "_level", level);
            return (s.Sheet.Strength, s.Sheet.Dexterity, s.Sheet.Intelligence);
        }
        foreach (int level in new[] { 1, 2, 90 })
        {
            var (strength, dexterity, intelligence) = Attributes(level, false);
            Assert.True(strength >= 200 && dexterity >= 200 && intelligence >= 200);
            Assert.Equal((strength - (level - 1), dexterity - (level - 1), intelligence - (level - 1)), Attributes(level, true));
        }
    }

    [Fact]
    public void Iron_Will_and_Iron_Grip_turn_Strength_into_damage()
    {
        if (Off) return;
        var plain = Bench.Enter(Bench.Plain).Session.Sheet;
        foreach (string keystone in new[] { "keystone_iron_will", "keystone_iron_grip" })
        {
            var sheet = Bench.Enter(Bench.Plain, Stats((keystone, 1))).Session.Sheet;
            Assert.Equal((plain.Strength, plain.MaximumLife - 2 * plain.Strength), (sheet.Strength, sheet.MaximumLife));
        }
        double Hit(string? gem, string scene, string keystone, int value, int more = 0) =>
            Bench.Strike(Hits.Scene(scene, ("critical_strike_chance_+%", -100), ("damage_+%", more), ("spell_minimum_added_fire_damage", 10_000), ("spell_maximum_added_fire_damage", 10_000), ("attack_minimum_added_physical_damage", 10_000), ("attack_maximum_added_physical_damage", 10_000)), Stats((keystone, value), ("additional_strength", 205 - plain.Strength)), gem).Hit;
        // 205 Strength: 102 % increased.
        Assert.Equal(Hit("FireballPlayer", "plain", "keystone_iron_will", 0) * 2.02, Hit("FireballPlayer", "plain", "keystone_iron_will", 1), Hit("FireballPlayer", "plain", "keystone_iron_will", 0) * 0.02);
        Assert.Equal(Hit("FireballPlayer", "plain", "keystone_iron_grip", 0), Hit("FireballPlayer", "plain", "keystone_iron_grip", 1));
        Assert.Equal(Hit(null, "with a mace", "keystone_iron_will", 0), Hit(null, "with a mace", "keystone_iron_will", 1));
        Assert.Equal(Hit(null, "with a mace", "keystone_iron_grip", 0), Hit(null, "with a mace", "keystone_iron_grip", 1));
        double bow = Hit(null, "with a bow", "keystone_iron_grip", 0);
        Assert.Equal(bow * 2.02, Hit(null, "with a bow", "keystone_iron_grip", 1), bow * 0.02);
    }

    [Fact]
    public void Strength_or_nothing_meets_the_requirements_of_weapons()
    {
        if (Off) return;
        bool Wears(string className, byte row, (int, int, int) needs, params (string, int)[] stats)
        {
            var s = ItemWorldPoe2.World([], requirements: true);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            var type = ItemWorldPoe2.Plain(className) with { Requirements = new(needs.Item1, needs.Item2, needs.Item3) };
            return (bool)WornStats.Call(s, "MeetsRequirements", Poe2Items.Create(type), type, WornStats.Call(s, "PlayerStatBag")!, row)!;
        }
        byte main = Poe2Equipment.MainRow(0), off = Poe2Equipment.OffRow(0);
        int strength = ItemWorldPoe2.World([]).Sheet.Strength, over = strength + 1;
        const string Satisfies = "strength_can_satisfy_dexterity_and_intelligence_requirements_of_melee_weapons_and_skills", Ignores = "ignore_strength_requirements_of_weapons_equipped_in_main_hand";
        var needs = (0, strength, strength);
        Assert.Equal((false, true), (Wears("One Hand Sword", main, needs), Wears("One Hand Sword", main, needs, (Satisfies, 1))));
        Assert.Equal((false, false), (Wears("One Hand Sword", main, (0, over, 0), (Satisfies, 1)), Wears("Bow", main, needs, (Satisfies, 1))));
        Assert.Equal((false, true), (Wears("One Hand Mace", main, (over, 0, 0)), Wears("One Hand Mace", main, (over, 0, 0), (Ignores, 1))));
        Assert.Equal((false, false), (Wears("One Hand Mace", off, (over, 0, 0), (Ignores, 1)), Wears("One Hand Sword", main, (over, over, 0), (Ignores, 1))));
        Assert.True(Wears("Bow", main, (over, 0, 0), (Ignores, 1)));
    }

    // The Bringer of Rain: "This item gains bonuses from Socketed Items as though it was a Body Armour", so it takes a body armour's augments and
    // no longer a helmet's.
    [Fact]
    public void A_helmet_that_counts_as_a_body_armour_takes_its_augments()
    {
        string table = ItemWorldPoe2.Table("crafting.json");
        if (Off || !File.Exists(table)) return;
        var data = Poe2CraftingData.Load(table);
        var rain = ItemWorldPoe2.Uniques.Create("The Bringer of Rain", ItemWorldPoe2.Types, new Random(1), 80)!;
        var type = ItemWorldPoe2.Types[ItemWorldPoe2.Uniques.ByName("The Bringer of Rain")!.Base];
        var plain = Poe2Items.Create(type) with { Rarity = ItemRarity.Unique };
        var context = new Poe2Crafting.Context(ItemWorldPoe2.Mods, new Random(1)) { Data = data, Uniques = ItemWorldPoe2.Uniques, TypeOf = id => ItemWorldPoe2.Types.GetValueOrDefault(id) };
        bool Takes(Item item, Poe2CraftingData.SoulCore core) =>
            Poe2Crafting.Socket(core, core.Id, item with { Sockets = [new ItemSocket(Poe2Crafting.AugmentSocketColour)] }, type, context) is { } made && made.Sockets.Single().Gem is not null;
        // The cores for uniques that name one of the two pieces alone, and nothing that has every armour or everything.
        List<Poe2CraftingData.SoulCore> Only(string piece, string other) => [.. data.SoulCores.Where(k => k.Unique && ItemWorldPoe2.Types.ContainsKey(k.Id) && k.Stats.Any(s => s.Classes.Contains(piece))
            && !k.Stats.Any(s => s.Classes.Contains(other) || s.Category == "All" || s.ItemGroup == Poe2CraftingData.SoulCoreStat.ArmourGroup))];
        var (bodies, helmets) = (Only("Body Armour", "Helmet"), Only("Helmet", "Body Armour"));
        Assert.NotEmpty(bodies);
        Assert.NotEmpty(helmets);
        Assert.All(bodies, k => Assert.Equal((k.Id, true, false), (k.Id, Takes(rain, k), Takes(plain, k))));
        Assert.All(helmets, k => Assert.Equal((k.Id, false, true), (k.Id, Takes(rain, k), Takes(plain, k))));
    }

    // "Has 4 Augment Sockets (Hidden)": the number is poe2db's, set here by hand so that the rule is what is tested, not the table.
    [Fact]
    public void A_unique_comes_with_its_augment_sockets_and_keeps_what_was_saved()
    {
        if (Off) return;
        const string name = "The Bringer of Rain";
        Poe2Uniques Table(int sockets) => new([ItemWorldPoe2.Uniques.ByName(name)! with { WebAugmentSockets = sockets }]);
        Assert.Empty(Table(0).Create(name, ItemWorldPoe2.Types, new Random(1), 80)!.Sockets);
        try
        {
            var table = Poe2Uniques.Current = Table(4);
            var made = table.Create(name, ItemWorldPoe2.Types, new Random(1), 80)!;
            Assert.Equal(Enumerable.Repeat(new ItemSocket(Poe2Crafting.AugmentSocketColour), 4), made.Sockets);
            var s = ItemWorldPoe2.World([]);
            Item Back(SavedItem saved) => (Item)WornStats.Call(s, "Restored", ItemWorldPoe2.Types[table.ByName(name)!.Base], saved)!;
            var saved = (SavedItem)WornStats.Call(s, "Saved", 0u, (byte)0, (byte)0, made)!;
            Assert.Equal(4, Back(saved).Sockets.Count);
            Assert.Equal(4, Back(saved with { Craft = null }).Sockets.Count);           // saved before the sockets were known
            Assert.Single(Back(saved with { Craft = new SavedCraft(Sockets: [0u]) }).Sockets);     // one made with a currency then: as saved
        }
        finally { Poe2Uniques.Current = ItemWorldPoe2.Uniques; }
    }

    // Rake asks for dexterity alone, Ice Strike for dexterity and intelligence, both melee; Lightning Arrow for dexterity and is none.
    [Theory]
    [InlineData("Rake", true)]
    [InlineData("Ice Strike", true)]
    [InlineData("Lightning Arrow", false)]
    public void Strength_meets_the_requirements_of_melee_gems(string name, bool melee)
    {
        if (Off) return;
        var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == name && g.Kind == Poe2Gems.SkillKind);
        Assert.Equal((melee, 0), (gem.Is("Melee"), gem.Strength));
        InstanceSessionPoe2 With(int strength, int satisfies)
        {
            var amulet = ItemWorldPoe2.Base("Crimson Amulet");
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(amulet, [ItemWorldPoe2.With(("additional_strength", strength))]) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(amulet)) }], requirements: true);
            if (satisfies != 0) s.BonusPlayerStats["strength_can_satisfy_dexterity_and_intelligence_requirements_of_melee_weapons_and_skills"] = 1;
            WornStats.Call(s, "ForgetCombatStats");
            return s;
        }
        bool Meets(InstanceSessionPoe2 s, int level) => (bool)WornStats.Call(s, "MeetsGemRequirements", gem, level)!;
        int Need(int level) => Math.Max(Poe2Gems.RequiredAttribute(gem.AskedLevel(level), gem.Dexterity), Poe2Gems.RequiredAttribute(gem.AskedLevel(level), gem.Intelligence));
        var plain = With(300, 0);
        int first = Enumerable.Range(1, 20).First(l => Need(l) > Math.Max(plain.Sheet.Dexterity, plain.Sheet.Intelligence));
        foreach (int level in new[] { first, 20 })
        {
            Assert.InRange(Need(level), 8, plain.Sheet.Strength);
            Assert.Equal((false, melee), (Meets(plain, level), Meets(With(300, 1), level)));
        }
        Assert.True(Need(20) > With(0, 1).Sheet.Strength);
        Assert.False(Meets(With(0, 1), 20));             // the strength has to be there
    }

    [Fact]
    public void Armour_and_a_share_of_every_hit_past_the_shield()
    {
        if (Off) return;
        int By(double armour) => (int)Math.Round(1000 * (1 - Poe2CombatRules.ArmourReduction(armour, 1000)), MidpointRounding.AwayFromZero);
        (string, int) armour = ("base_physical_damage_reduction_rating", 5000), none = ("base_resist_all_elements_%", 50), all = ("base_armour_applies_to_lightning_damage", 1);
        Assert.Equal((1000, By(5000), 1000), (Taken(Poe2DamageType.Lightning, armour, none), Taken(Poe2DamageType.Lightning, armour, none, all), Taken(Poe2DamageType.Fire, armour, none, all)));
        (int, int) Past(int share) => Struck(Arena(shield: 1000, stats: ("base_all_damage_bypass_energy_shield_%", share)), 500);
        Assert.Equal(((0, 500), (50, 450), (150, 350)), (Past(0), Past(10), Past(30)));
    }

    [Fact]
    public void Deflection_rating_comes_from_the_armour()
    {
        if (Off) return;
        double Of(string probe, int share, int armour) => Bench.Probes[probe](Bench.Plain, Stats(("base_deflection_rating_%_of_armour", share), ("base_physical_damage_reduction_rating", armour)));
        Assert.Equal(0, Of("deflection", 0, 1000));
        foreach (int share in new[] { 20, 40 })
            foreach (int added in new[] { 0, 1000 })
                Assert.Equal(Of("armour", 0, added) * share / 100, Of("deflection", share, added), 0.51);
        Assert.True(Of("armour", 0, 1000) >= Of("armour", 0, 0) + 1000);
    }

    [Fact]
    public void A_sprinting_wearer_is_not_stunned_heavily()
    {
        if (Off) return;
        bool Felled(int value)
        {
            var s = Arena(life: 20_000, stats: ("cannot_be_heavy_stunned_while_sprinting", value));
            s.StunMessages = true;
            s.Handle(East, 1);
            s.Handle(DodgeUse, 1.05);
            double t = Bench.Play(s, 1.05, 3);
            Assert.True(s.Sprinting);
            Struck(s, 100, t);
            return !s.Sprinting;
        }
        Assert.Equal((true, false), (Felled(0), Felled(1)));
    }
}
