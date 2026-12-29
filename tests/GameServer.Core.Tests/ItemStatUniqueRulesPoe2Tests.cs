using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;
using Unique = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>The stats of low-level uniques that change a rule: what counts as low life, corpses, leech, resistances, projectiles.</summary>
[Collection(SharedState.Name)]
public class ItemStatUniqueRulesPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static readonly (string, int)[] Large = [("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)];
    static readonly (string, int) Never = ("critical_strike_chance_+%", -100);

    static double Mace(Func<InstanceSessionPoe2, double, double>? before, params (string, int)[] stats) =>
        Bench.Strike(Unique.Scene("with a mace", Large) with { Before = before }, Stats(stats), null).Hit;

    static Accounts.SavedItem Wearing(string kind, params (string, int)[][] mods)
    {
        var type = ItemWorldPoe2.Plain(kind);
        return ItemWorldPoe2.Item(type, mods.Select(m => ItemWorldPoe2.With(m))) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    // ---- What counts as low ----

    [Fact]
    public void Low_mana_counts_as_low_life_and_low_life_as_low_mana()
    {
        if (Off) return;
        Func<InstanceSessionPoe2, double, double> Pools(int life, int mana) => (s, t) => { s.SetPools(life: s.Sheet.MaximumLife * life / 100, mana: s.Sheet.MaximumMana * mana / 100); return t; };
        double plain = Mace(Pools(100, 100));
        (string, int) life = ("damage_+%_when_on_low_life", 50), mana = ("damage_+%_while_on_low_mana", 50);
        (string, int) asLife = ("unique_you_count_as_on_low_life_while_at_%_of_maximum_mana_or_below", 35), asMana = ("unique_you_count_as_on_low_mana_while_at_%_of_maximum_health_or_below", 35);
        Assert.Equal(plain * 1.5, Mace(Pools(100, 30), life, asLife), 1.01);
        Assert.Equal(plain, Mace(Pools(100, 30), life), 0.01);
        Assert.Equal(plain, Mace(Pools(100, 40), life, asLife), 0.01);
        Assert.Equal(plain * 1.5, Mace(Pools(30, 100), mana, asMana), 1.01);
        Assert.Equal(plain, Mace(Pools(30, 100), mana), 0.01);
        Assert.Equal(plain, Mace(Pools(40, 100), mana, asMana), 0.01);
    }

    [Fact]
    public void Low_life_reached_counts_for_twenty_seconds()
    {
        if (Off) return;
        Func<InstanceSessionPoe2, double, double> Healed(double after) => (s, t) =>
        {
            s.SetPools(life: s.Sheet.MaximumLife / 5);
            t = Bench.Play(s, t, t + 0.1);
            s.SetPools(life: s.Sheet.MaximumLife);
            return Bench.Play(s, t, t + after);
        };
        (string, int) life = ("damage_+%_when_on_low_life", 50), stat = ("unique_count_as_low_life_for_X_ms_on_reaching_low_life", 20_000);
        double plain = Mace(null);
        Assert.Equal(plain * 1.5, Mace(Healed(18), life, stat), 1.01);
        Assert.Equal(plain, Mace(Healed(20.5), life, stat), 0.01);
        Assert.Equal(plain, Mace(Healed(1), life), 0.01);
        Assert.Equal(plain, Mace(null, life, stat), 0.01);
    }

    [Fact]
    public void Enemies_roll_the_lower_damage_on_low_life_alone()
    {
        if (Off) return;
        int Taken(bool low, int value)
        {
            var (s, t) = Bench.Enter(Unique.Scene("plain", ("base_maximum_life", 5000)), Stats(("enemy_extra_damage_rolls_when_on_low_life", value)));
            if (low) s.SetPools(life: s.Sheet.MaximumLife / 4);
            WornStats.Set(s, "_random", new InTurn(0.9, 0.1));
            s.CombatRandom = new ItemWorldPoe2.Always(0.99);
            int before = s.PlayerLife;
            WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(0, 999, 1000, 7, 21391, 26777), t, -1, false);
            return before - s.PlayerLife;
        }
        Assert.Equal((900, 900, 100), (Taken(false, -1), Taken(true, 0), Taken(true, -1)));
    }

    sealed class InTurn(params double[] rolls) : SteadyRandom(1)
    {
        int _n;
        protected override double Sample() => rolls[_n++ % rolls.Length];
        public override double NextDouble() => Sample();
        public override int Next(int max) => (int)(Sample() * max);
        public override int Next(int min, int max) => min + (int)(Sample() * (max - min));
    }

    // ---- The sheet and the resistances ----

    [Fact]
    public void Energy_shield_is_increased_by_the_uncapped_cold_resistance()
    {
        if (Off) return;
        int Shield(int cold, int flag)
        {
            var s = ItemWorldPoe2.World([Wearing("Amulet", [("base_maximum_energy_shield", 1000)])]);
            s.BonusPlayerStats["base_cold_damage_resistance_%"] = cold;
            if (flag != 0) s.BonusPlayerStats["energy_shield_increased_by_uncapped_cold_resistance"] = flag;
            return ((Poe2CharacterStats.Sheet)WornStats.Call(s, "MakeSheet")!).MaximumEnergyShield;
        }
        int plain = Shield(200, 0), at200 = Shield(200, 1), at300 = Shield(300, 1);
        Assert.True(plain >= 1000 && at200 > plain);
        // A hundred more, past the cap: as much as a hundred percent of what is there without increases.
        Assert.InRange(at300 - at200, 999, 1200);
        Assert.Equal(plain, Shield(300, 0));
    }

    [Fact]
    public void Maximum_block_raises_the_maximum_resistances_instead()
    {
        if (Off) return;
        const string Flag = "maximum_block_modifiers_apply_to_maximum_resistances_instead";
        (int Fire, int Chaos, int Block) Of(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Unique.Scene("with a shield", ("base_fire_damage_resistance_%", 300), ("base_chaos_damage_resistance_%", 300), ("block_chance_+%", 1000)), Stats(stats));
            return (s.PlayerResistance(Poe2DamageType.Fire, t), s.PlayerResistance(Poe2DamageType.Chaos, t), s.PlayerBlockChance(t));
        }
        Assert.Equal((75, 75, 53), Of(("additional_maximum_block_%", 3)));
        Assert.Equal((78, 78, 50), Of(("additional_maximum_block_%", 3), (Flag, 1)));
    }

    [Fact]
    public void Items_with_a_lightning_resistance_mod_give_fire_and_cold_resistance()
    {
        if (Off) return;
        const string Stat = "fire_and_cold_resist_+_per_equipped_item_with_a_lightning_resistance_mod";
        (int, int, int) More(params Accounts.SavedItem[] items)
        {
            int[] Of(int value)
            {
                var s = ItemWorldPoe2.World(items);
                s.BonusPlayerStats[Stat] = value;
                return [.. new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning }.Select(t => s.PlayerResistance(t, 1))];
            }
            var (without, with) = (Of(0), Of(7));
            return (with[0] - without[0], with[1] - without[1], with[2] - without[2]);
        }
        (string, int)[] lightning = [("base_lightning_damage_resistance_%", 10)];
        Assert.Equal((0, 0, 0), More(Wearing("Amulet", [("base_fire_damage_resistance_%", 10)])));
        Assert.Equal((7, 7, 0), More(Wearing("Amulet", lightning)));
        // All-element resistance qualifies for each element, but the same item must only count once.
        (string, int)[] all = [("base_resist_all_elements_%", 15)];
        Assert.Equal((7, 7, 0), More(Wearing("Amulet", all)));
        Assert.Equal((7, 7, 0), More(Wearing("Amulet", all, lightning)));
        Assert.Equal((14, 14, 0), More(Wearing("Amulet", all), Wearing("Belt", all)));
        Assert.Equal((14, 14, 0), More(Wearing("Amulet", lightning), Wearing("Belt", lightning)));
    }

    [Fact]
    public void Item_armour_raises_the_block_chance_by_whole_hundreds()
    {
        if (Off) return;
        int Block(string stat, int value)
        {
            var s = ItemWorldPoe2.World([Wearing("Body Armour"), Wearing("TowerShield")]);
            s.BonusPlayerStats[stat] = value;
            return s.PlayerBlockChance(1);
        }
        var world = ItemWorldPoe2.World([Wearing("Body Armour"), Wearing("TowerShield")]);
        int armour = new[] { Poe2Equipment.BodyArmourRow, Poe2Equipment.Offhand1Row }.Sum(row => (((int Armour, int, int))WornStats.Call(world, "WornDefences", row)!).Armour);
        Assert.True(armour >= 200, $"{armour}");
        int plain = Block("block_chance_+%", 0), with = Block("block_chance_+X%_per_100_base_armour_on_armours", 5);
        Assert.True(with > plain);
        Assert.Equal(Block("block_chance_+%", 5 * (armour / 100)), with);
    }

    [Fact]
    public void Armour_and_evasion_take_turns()
    {
        if (Off) return;
        (double Armour, double Evasion) At(double at, int value)
        {
            var s = ItemWorldPoe2.World([Wearing("Amulet", [("base_evasion_rating", 1000)])]);
            s.BonusPlayerStats["base_physical_damage_reduction_rating"] = 1000;
            s.BonusPlayerStats["has_alternating_armour_and_evasion_+%"] = value;
            return (s.PlayerArmour(at), s.PlayerEvasion(at));
        }
        var ((armour, evasion), first, second) = (At(2, 0), At(2, 100), At(7, 100));
        Assert.True(armour >= 1000 && evasion >= 1000);
        Assert.True(first.Armour >= armour + 999 && first.Evasion == evasion, $"{first}");
        Assert.True(second.Armour == armour && second.Evasion >= evasion + 999, $"{second}");
        Assert.Equal(first, At(12, 100));
    }

    [Fact]
    public void A_hit_rolls_the_movement_speed_until_the_next()
    {
        if (Off) return;
        int Speed(double roll, int value)
        {
            var s = Hits.World([], Hits.Level);
            s.BonusPlayerStats["maximum_random_movement_velocity_+%_when_hit"] = value;
            s.AilmentRandom = new ItemWorldPoe2.Always(roll);
            if (roll >= 0) WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(1, 1, 1000, 7, 21391, 26777), 1.0, 0, false);
            s.Tick(1.1);
            s.Tick(1.2);
            return S(s);
        }
        static int S(InstanceSessionPoe2 s) => (int)typeof(InstanceSessionPoe2).GetProperty("MovementPermyriad", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;
        int plain = Speed(0.5, 0);
        Assert.Equal((plain, plain + 2000, plain + 4000), (Speed(-1, 40), Speed(0.5, 40), Speed(0.9999, 40)));
    }

    // ---- Stuns, leech and corpses ----

    [Fact]
    public void Leech_that_life_has_no_room_for_goes_to_the_energy_shield()
    {
        if (Off) return;
        (int Life, int Shield) After(int lifeMissing, int value)
        {
            var s = ItemWorldPoe2.World([Wearing("Amulet", [("base_maximum_energy_shield", 1000)])]);
            s.BonusPlayerStats["life_leech_excess_goes_to_energy_shield"] = value;
            s.Tick(0.9);
            s.SetPools(life: s.Sheet.MaximumLife - lifeMissing, shield: 100, lostAt: 1);
            s.Tick(1);
            WornStats.Call(s, "Leech", InstanceCombatPoe2.LifePool, 300.0);
            Bench.Play(s, 1, 2.2);
            return (s.PlayerLife - s.Sheet.MaximumLife, s.PlayerEnergyShield - 100);
        }
        Assert.Equal((0, 0), After(0, 0));
        Assert.True(After(0, 1) is { Life: 0, Shield: >= 298 and <= 300 }, $"{After(0, 1)}");
        Assert.True(After(200, 1) is { Life: 0, Shield: >= 98 and <= 101 }, $"{After(200, 1)}");
    }

    // Three monsters, the last two dead beside the player.
    static InstanceSessionPoe2 Dead(params (string, int)[] stats)
    {
        var s = ItemWorldPoe2.World([], monsters: ItemWorldPoe2.Dummies(null, (260, 200), (205, 200), (207, 200)));
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        s.MaimRandom = new ItemWorldPoe2.Always(0.5);
        foreach (int i in new[] { 1, 2 }) WornStats.Call(s, "DamageMonster", i, 200_000_000, 0.5);
        return s;
    }
    static int Corpses(InstanceSessionPoe2 s, double at) => ((System.Collections.ICollection)WornStats.Call(s, "AllCorpses", at)!).Count;

    [Fact]
    public void A_corpse_in_the_presence_is_consumed_every_three_seconds()
    {
        if (Off) return;
        var s = Dead(("unique_body_armour_consume_nearest_corpse_in_presence_every_x_seconds", 3));
        Assert.Equal(2, Corpses(s, 0.6));
        double t = Bench.Play(s, 0.6, 1);
        Assert.Equal(1, Corpses(s, t));
        t = Bench.Play(s, t, 3);
        Assert.Equal(1, Corpses(s, t));
        t = Bench.Play(s, t, 4);
        Assert.Equal(0, Corpses(s, t));
        Assert.Equal(2, Corpses(Dead(), Bench.Play(Dead(), 0.6, 1)));
    }

    [Fact]
    public void A_corpse_every_three_seconds_gives_back_the_life()
    {
        if (Off) return;
        var s = Dead(("consume_nearby_corpse_every_3_seconds_to_recover_%_maximum_life", 20));
        s.SetPools(life: 1);
        double t = Bench.Play(s, 0.6, 1);
        Assert.Equal((1, 1 + s.Sheet.MaximumLife * 20 / 100.0), (Corpses(s, t), s.PlayerLife + 0.0), Within(1));
        t = Bench.Play(s, t, 4);
        Assert.Equal((0, 1 + s.Sheet.MaximumLife * 40 / 100.0), (Corpses(s, t), s.PlayerLife + 0.0), Within(1.5));
    }
    static EqualityComparer<(int, double)> Within(double slack) => EqualityComparer<(int, double)>.Create((a, b) => a.Item1 == b.Item1 && Math.Abs(a.Item2 - b.Item2) <= slack);

    [Fact]
    public void Consuming_a_corpse_gives_the_charges_and_may_leave_it()
    {
        if (Off) return;
        object Corpse(InstanceSessionPoe2 s) => ((System.Collections.IList)WornStats.Call(s, "AllCorpses", 1.0)!)[0]!;
        int Frenzy(int chance)
        {
            var s = Dead(("add_frenzy_charge_on_consuming_corpse_%_chance", chance));
            WornStats.Call(s, "UseCorpse", Corpse(s), 1.0);
            Assert.Equal(1, Corpses(s, 1));
            return s.Charges(ChargeTypePoe2.Frenzy, 1);
        }
        Assert.Equal((1, 0), (Frenzy(51), Frenzy(50)));
        int Left(int chance)
        {
            var s = Dead(("base_chance_to_not_consume_corpse_%", chance));
            s.ChargeRandom = new ItemWorldPoe2.Always(0.5);
            WornStats.Call(s, "UseCorpse", Corpse(s), 1.0);
            return Corpses(s, 1);
        }
        Assert.Equal((2, 1), (Left(51), Left(50)));
    }

    [Fact]
    public void Hindered_monsters_are_dazed()
    {
        if (Off) return;
        bool Dazed(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(("enemies_you_hinder_are_dazed", value)));
            foreach (var _ in s.HinderMonster(0, 0u, t)) { }
            Assert.True(s.MonsterHindered(0, t) < 1);
            return s.MonsterDazed(0, t);
        }
        Assert.Equal((true, false), (Dazed(1), Dazed(0)));
    }

    // ---- Hits ----

    [Fact]
    public void Heavily_stunned_monsters_are_always_hit_critically()
    {
        if (Off) return;
        int Hit(bool stunned, params (string, int)[] local) => Unique.Swing(local, [.. Large, Never], before: s =>
        {
            if (!stunned) return;
            object poise = WornStats.Call(s, "PoiseOf", 0)!;
            poise.GetType().GetField("Heavy")!.SetValue(poise, true);
            poise.GetType().GetField("StunnedUntil")!.SetValue(poise, 20.0);
        }) is var (s, _, d) && s.LastAttackCritical ? 1 : 0;
        (string, int) stat = ("local_always_crit_heavy_stunned_enemies", 1);
        Assert.Equal((1, 0, 0), (Hit(true, stat), Hit(false, stat), Hit(true)));
    }

    [Fact]
    public void Chaos_resistance_is_nothing_in_the_presence()
    {
        if (Off) return;
        double Hit(int resistance, params (string, int)[] stats)
        {
            var s = Hits.World([], Hits.Level, monsterStats: ("base_chaos_damage_resistance_%", resistance));
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            return s.MonsterTakenMore(0, Poe2SkillKinds.Element.Chaos, 1);
        }
        (string, int) stat = ("enemies_in_presence_have_no_chaos_resistance", 1);
        Assert.Equal(0.4, Hit(60), 1e-9);
        Assert.Equal((1.0, 1.0), (Hit(60, stat), Hit(-40, stat)));
        Assert.Equal(0.4, Hit(60, stat, ("presence_area_+%", -100)), 1e-9);
    }

    [Fact]
    public void Block_chance_and_levels_add_damage_to_the_weapon()
    {
        if (Off) return;
        double Shielded(params (string, int)[] stats) => Bench.Strike(Unique.Scene("with a shield") with { Weapon = Bench.BaseOf(5) }, Stats(stats), null).Hit;
        int block = Bench.Enter(Unique.Scene("with a shield") with { Weapon = Bench.BaseOf(5) }, null) is var (s, t) ? s.PlayerBlockChance(t) : 0;
        Assert.True(block > 0);
        Assert.Equal(Shielded(("attack_minimum_added_physical_damage", 7 * block), ("attack_maximum_added_physical_damage", 7 * block)),
            Shielded(("main_hand_attacks_with_this_weapon_minimum_added_physical_damage_per_1%_block_chance", 7), ("main_hand_attacks_with_this_weapon_maximum_added_physical_damage_per_1%_block_chance", 7)), 0.01);

        // Agnar's cold on a mace, at level 100.
        double Cold(bool agnar, params (string, int)[] player)
        {
            var type = ItemWorldPoe2.Plain("One Hand Mace");
            Poe2Uniques.Current = ItemWorldPoe2.Uniques;
            var unique = ItemWorldPoe2.Uniques.All.First(u => u.Name == "Agnar");
            var mod = unique.Mods.First(m => m.Stats.Any(x => x.Id == "local_minimum_added_cold_damage_per_player_level"));
            var mace = ItemWorldPoe2.Item(type, agnar ? [new(mod.Hash, [6, 6])] : [], unique: true, word: unique.Word) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
            var world = Hits.World([mace], null);
            foreach (var (id, v) in player) world.BonusPlayerStats[id] = v;
            return ItemWorldPoe2.Attack(world, 1).Damage;
        }
        Assert.Equal(Cold(false, ("attack_minimum_added_cold_damage", 600), ("attack_maximum_added_cold_damage", 600)), Cold(true), 0.01);
        Assert.True(Cold(true) > Cold(false) + 500);
    }

    [Fact]
    public void Frozen_monsters_lose_cold_resistance_to_the_weapon()
    {
        if (Off) return;
        double Hit(bool frozen, int penetration)
        {
            var type = ItemWorldPoe2.Plain("One Hand Mace");
            var mace = Unique.Worn(type, penetration > 0 ? [("local_cold_penetration_%_vs_frozen_enemies", penetration)] : []) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
            var s = Hits.World([mace], Hits.Level, monsterStats: ("base_cold_damage_resistance_%", 60));
            (s.BonusPlayerStats["attack_minimum_added_cold_damage"], s.BonusPlayerStats["attack_maximum_added_cold_damage"], s.BonusPlayerStats["never_freeze"]) = (1000, 1000, 1);
            if (frozen) SkillsEastWorldPoe2.Freeze(s, 0, 20);
            return ItemWorldPoe2.Attack(s, 1).Damage;
        }
        Assert.Equal(Hit(false, 0), Hit(false, 50), 0.01);
        Assert.Equal(500 * PlainAttackPoe2.Grown, Hit(true, 50) - Hit(true, 0), 2.0);
    }

    [Fact]
    public void Life_leech_counts_cold_damage_too()
    {
        if (Off) return;
        const string Stat = "life_leech_also_recovers_based_on_cold_damage";
        double Leeched(string type, params (string, int)[] stats)
        {
            var (s, t, _) = Unique.Swing([], [($"attack_minimum_added_{type}_damage", 1000), ($"attack_maximum_added_{type}_damage", 1000), Never, ("never_freeze", 1), ("base_life_leech_from_physical_attack_damage_permyriad", 1000), .. stats],
                before: w => w.SetPools(life: 1));
            return ((System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_leech")!).Cast<object>().Sum(l => (double)l.GetType().GetField("PerSecond")!.GetValue(l)!);
        }
        double plain = Leeched("cold");
        Assert.InRange((Leeched("cold", (Stat, 1)) - plain) / PlainAttackPoe2.Grown, 40, 101);     // 10 % of a thousand and its share, less the level's leech resistance
        Assert.Equal(Leeched("fire"), Leeched("fire", (Stat, 1)), 1e-6);
    }

    [Fact]
    public void Projectiles_pierce_ignited_monsters_alone()
    {
        if (Off) return;
        int Second(bool ignited, params (string, int)[] stats)
        {
            var scene = Unique.Scene("with a bow") with { Targets = [new Bench.Target(212, 200), new Bench.Target(225, 200)], Before = (s, t) =>
            {
                if (ignited) WornStats.Call(s, "ApplyBuff", s.MonsterId(0), "ignited", 20.0, t, 0u);
                return t;
            } };
            return Bench.Strike(scene, Stats(stats), null, after: 1).Session is var w && w.MonsterLife(1) < 100_000_000 ? 1 : 0;
        }
        (string, int) stat = ("always_pierce_burning_enemies", 1);
        Assert.Equal((1, 0, 0), (Second(true, stat), Second(false, stat), Second(true)));
    }

    [Fact]
    public void The_weapon_speeds_up_the_projectiles_of_attacks()
    {
        if (Off) return;
        double Speed(string gem, int value)
        {
            var type = ItemWorldPoe2.Plain("Bow");
            var bow = Unique.Worn(type, value > 0 ? [("local_projectile_speed_+%", value)] : []) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
            return ItemWorldPoe2.World([bow], gems: [new(Bench.GemOf(gem).Hash, 20, 0)]).GemModifiers(InstanceGemsPoe2.GemSkillId(0)).ProjectileSpeedMultiplier;
        }
        Assert.Equal(Speed("LightningArrowPlayer", 0) * 1.3, Speed("LightningArrowPlayer", 30), 1e-6);
        Assert.Equal(Speed("FireballPlayer", 0), Speed("FireballPlayer", 30), 1e-9);
    }

    // ---- Ailments and types ----

    static double Frozen(params (string, int)[] stats)
    {
        var use = Bench.Strike(Unique.Scene("plain", ("hit_damage_freeze_multiplier_+%", 100_000_000)), Stats(stats), "IceNovaPlayer", after: 0.05);
        double t = use.At;
        while (use.Session.IsMonsterFrozen(0, t) && t < use.At + 20) t += 0.01;
        return t - use.At;
    }

    [Fact]
    public void The_dagger_freezes_for_less_time()
    {
        if (Off) return;
        Assert.InRange(Frozen(), 3.8, 4.01);
        Assert.InRange(Frozen(("unique_dagger_freeze_duration_+%_final", -50)), 1.8, 2.01);
    }

    [Fact]
    public void Ignites_burn_faster_by_those_inflicted_recently()
    {
        if (Off) return;
        const string Stat = "ignites_you_inflict_deal_damage_+%_faster_per_ignite_inflicted_recently_up_to_200%";
        double Dot(int before, int value)
        {
            var scene = Unique.Scene("plain", ("ignite_chance_+%", 1_000_000), Never) with { Before = (s, t) =>
            {
                object recent = SkillsEastWorldPoe2.Field(s, "_ignites")!;
                recent.GetType().GetMethod("Add")!.Invoke(recent, [t, before]);
                return t;
            } };
            return Bench.Strike(scene, Stats((Stat, value)), "FireballPlayer", after: 0.05).Session.MonsterSpellDot(0);
        }
        double plain = Dot(0, 0);
        Assert.True(plain > 0);
        // The ignite itself is one inflicted recently.
        Assert.Equal((1.1, 1, 1.4, 3), (Math.Round(Dot(0, 10) / plain, 6), Dot(3, 0) / plain, Math.Round(Dot(3, 10) / plain, 6), Math.Round(Dot(30, 10) / plain, 6)));
    }

    [Fact]
    public void Light_radius_raises_the_ignites()
    {
        if (Off) return;
        double Dot(params (string, int)[] stats) =>
            Bench.Strike(Unique.Scene("plain", ("ignite_chance_+%", 1_000_000), Never), Stats(stats), "FireballPlayer", after: 0.05).Session.MonsterSpellDot(0);
        (string, int) flag = ("additive_modifiers_to_light_radius_also_apply_to_ignite_magnitude", 1), light = ("light_radius_+%", 40);
        Assert.Equal(Dot(), Dot(light), 1e-6);
        Assert.Equal(1.4, Dot(light, flag) / Dot(), 1e-6);
    }

    [Fact]
    public void No_elemental_ailment_is_inflicted_and_bleeding_still_is()
    {
        if (Off) return;
        (string, int) stat = ("cannot_inflict_elemental_ailments", 1);
        Assert.Equal(0, Frozen(stat), 0.02);
        bool Any(string gem, string buff, params (string, int)[] stats) =>
            Bench.Strike(Unique.Scene("plain", ("ignite_chance_+%", 1_000_000), ("shock_chance_+%", 1_000_000), ("damage_+%", 500)), Stats(stats), gem, after: 0.05) is var u && u.Session.HasBuff(u.Session.MonsterId(0), buff, u.At);
        foreach (var (gem, buff) in new[] { ("FireballPlayer", "ignited"), ("SparkPlayer", "shocked"), ("IceNovaPlayer", "chilled") })
            Assert.Equal((true, false), (Any(gem, buff), Any(gem, buff, stat)));
        Assert.True(Unique.Swing([], [stat, ("base_chance_to_inflict_bleeding_%", 100)]).S.MonsterSpellDot(0) > 0);
    }

    [Fact]
    public void No_elemental_damage_is_dealt()
    {
        if (Off) return;
        (string, int) stat = ("deal_no_elemental_damage", 1);
        (string, int)[] fire = [("attack_minimum_added_fire_damage", 500), ("attack_maximum_added_fire_damage", 500)];
        Assert.Equal(Mace(null), Mace(null, [stat, .. fire]), 0.01);
        Assert.True(Mace(null, fire) > Mace(null) + 400);
        Assert.Equal(0, Bench.Strike(Bench.Plain, Stats(stat), "FireballPlayer").Hit);
        Assert.True(Bench.Strike(Bench.Plain, Stats(stat), "EssenceDrainPlayer").Hit > 0);
    }

    [Theory]
    [InlineData("fire", "cold", 33)]
    [InlineData("cold", "fire", 33)]
    [InlineData("lightning", "fire", 33)]
    [InlineData("chaos", "fire", 100)]
    public void Elemental_damage_is_converted(string into, string from, int share)
    {
        if (Off) return;
        // What is converted takes the increases of its new type.
        double Hit(params (string, int)[] stats) => Mace(null, [($"attack_minimum_added_{from}_damage", 1000), ($"attack_maximum_added_{from}_damage", 1000), Never, .. stats]);
        (string, int) stat = ($"non_skill_base_elemental_damage_%_to_convert_to_{into}", share), increase = ($"{into}_damage_+%", 100);
        double plain = Hit();
        Assert.Equal(plain, Hit(increase), 0.01);
        Assert.Equal(plain, Hit(stat), 2.01);
        Assert.Equal(plain + 10 * share * PlainAttackPoe2.Grown, Hit(stat, increase), 2.01);
    }

    // ---- Use ----

    [Fact]
    public void Bolts_are_kept_by_the_chance_for_four_seconds_after_a_reload()
    {
        if (Off) return;
        int Spent(double after, double roll)
        {
            var crossbow = ItemWorldPoe2.Types.Values.First(t => t.Name == "Tense Crossbow");
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(crossbow) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(crossbow)) }],
                monsters: ItemWorldPoe2.Dummies(null, (215, 200)), gems: [new(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Fragmentation Rounds").Hash, 1, 0)]);
            s.BonusPlayerStats["crossbow_attack_%_chance_to_not_consume_ammo_if_reloaded_recently"] = 50;
            s.ChargeRandom = new ItemWorldPoe2.Always(roll);
            uint skill = InstanceGemsPoe2.GemSkillId(0);
            s.Handle(PresetWorldPoe2.UseAt(skill, 15, 0), 1);
            s.Handle(Convert.FromHexString("01AC00"), 1.01);
            Bench.Play(s, 1.01, 1 + after);
            int loaded = s.LoadedBolts(skill);
            Assert.True(loaded > 0);
            s.Handle(PresetWorldPoe2.UseAt(s.NextAmmoUse(skill), 15, 0), 1 + after);
            s.Handle(Convert.FromHexString("01AC00"), 1 + after + 0.01);
            Bench.Play(s, 1 + after + 0.01, 1 + after + 0.6);
            return loaded - s.LoadedBolts(skill);
        }
        Assert.Equal((0, 1, 1), (Spent(2, 0.49), Spent(2, 0.51), Spent(5.5, 0.49)));
    }

    [Fact]
    public void Warcries_cannot_be_used()
    {
        if (Off) return;
        int Empowered(int value)
        {
            var (s, t) = Bench.Enter(Unique.Scene("with a mace") with { Targets = [new Bench.Target(Rarity: MonsterRarity.Unique)] }, Stats(("cannot_use_warcries", value)), "InfernalCryPlayer");
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            Bench.Play(s, t, t + 1.5);
            return s.EmpoweredAttacks;
        }
        Assert.True(Empowered(0) > 0);
        Assert.Equal(0, Empowered(1));
    }

    [Fact]
    public void Channelling_is_not_ended_by_a_light_stun()
    {
        if (Off) return;
        bool Stunned(bool channels, int value)
        {
            var (s, t) = Bench.Enter(Unique.Scene("plain", ("base_maximum_life", 1000)), Stats(("cannot_be_light_stunned_while_channelling", value)), "FlameblastPlayer");
            s.StunRandom = new ItemWorldPoe2.Always(0);
            if (channels)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
                t = Bench.Play(s, t, t + 0.4);
                Assert.NotNull(SkillsEastWorldPoe2.Field(s, "_spellChannel"));
            }
            WornStats.Call(s, "StunPlayer", -1, 800, new Poe2Monsters.Attack(800, 800, 2000, 7, 21391, 26777), t);
            return (StunPoe2.Outcome)SkillsEastWorldPoe2.Field(s, "_playerHitStun")! == StunPoe2.Outcome.Light;
        }
        Assert.Equal((true, false, true), (Stunned(true, 0), Stunned(true, 1), Stunned(false, 1)));
    }
}
