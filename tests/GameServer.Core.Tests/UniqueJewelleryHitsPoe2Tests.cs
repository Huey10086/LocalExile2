using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;
using Jewellery = GameServer.Core.Tests.UniqueJewelleryPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>More lines of unique rings, amulets, belts and charms (<see cref="UniqueJewelleryPoe2Tests"/>): critical hits, blinded enemies,
/// ailments of another damage type, minions, Glory and the flask slots.</summary>
[Collection(SharedState.Name)]
public class UniqueJewelleryHitsPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static object? Call(InstanceSessionPoe2 s, string name, params object?[] args) => WornStats.Call(s, name, args);
    static T Of<T>(object of, string field) => (T)of.GetType().GetField(field)!.GetValue(of)!;
    static List<object> Dots(InstanceSessionPoe2 s) => [.. ((System.Collections.IEnumerable)East.Field(s, "_spellDots")!).Cast<object>()];

    // Fractions in this order, then 0.
    sealed class Rolls(params double[] rolls) : Random(1)
    {
        int _next;
        public override double NextDouble() => _next < rolls.Length ? rolls[_next++] : 0;
    }

    [Fact]
    public void Attacks_roll_for_a_critical_hit_until_it_is_one()
    {
        if (Off) return;
        (int Damage, bool Critical) Rolled(int failed, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(5) }, Stats(stats));
            object? Roll() => Call(s, "PlayerAttackRoll", 0, Poe2StartingSkills.WeaponAttackId, (200, 200), t, 1000);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            Assert.NotNull(Roll());   // the first one begins the evasion's count
            s.CombatRandom = new Rolls([.. Enumerable.Repeat(0.9999, failed)]);
            object roll = Roll()!;
            return ((int)roll.GetType().GetProperty("Damage")!.GetValue(roll)!, s.LastAttackCritical);
        }
        (string, int) stat = ("attack_hits_eventually_crit_with_critical_strike_multiplier_+%_final_per_failed_roll", -50);
        int bonus = Rolled(0).Damage - 1000;
        Assert.True(bonus >= 100);
        Assert.Equal((1000, false), Rolled(1));
        Assert.Equal((1000 + bonus, true), Rolled(0, stat));
        var once = Rolled(1, stat);
        Assert.True(once.Critical);
        Assert.InRange(once.Damage, 1000 + bonus / 2 - 5, 1000 + bonus / 2 + 5);
        Assert.Equal(((1000, true), (1000, true)), (Rolled(2, stat), Rolled(9, stat)));
        Assert.Equal((1000, false), Rolled(1, stat, ("critical_strike_chance_+%", -100)));   // no chance, no critical hit
    }

    // A range gives its lowest value at the first roll and its highest from then on.
    sealed class LowThenHigh(bool high) : SteadyRandom(1)
    {
        readonly HashSet<(int, int)> _seen = [];
        public override int Next(int a, int b) => _seen.Add((a, b)) && !high ? a : Math.Max(a, b - 1);
        public override int Next(int b) => 0;
        public override double NextDouble() => 0.999999;
    }

    [Fact]
    public void Critical_spell_damage_can_be_lucky()
    {
        if (Off) return;
        double Hit(bool critical, double chance, bool high, params (string, int)[] stats) => Bench.Strike(Bench.Plain with
        {
            Stats = Stats(("critical_strike_chance_+%", critical ? 1_000_000 : -100)),
            Before = (s, t) => { WornStats.Set(s, "_random", new LowThenHigh(high)); s.MaimRandom = new ItemWorldPoe2.Always(chance); return t; },
        }, Stats(stats), "IceNovaPlayer").Hit;
        (string, int) stat = ("spell_critical_hit_chance_%_for_lucky_damage", 30);
        double low = Hit(true, 0, false), most = Hit(true, 0, true);
        Assert.True(most > 1.1 * low);
        Assert.Equal((most, low), (Hit(true, 0.295, false, stat), Hit(true, 0.305, false, stat)));
        Assert.Equal(Hit(false, 0, false), Hit(false, 0, false, stat));
    }

    [Theory]
    [InlineData(80)]
    [InlineData(100)]
    public void Ignites_on_blinded_enemies_burn_faster(int value)
    {
        if (Off) return;
        (double Rate, double Seconds) Ignite(bool blind, params (string, int)[] stats)
        {
            var (s, t, _) = ItemStatUniqueHitsPoe2Tests.Swing([], [("ignite_chance_+%", 1_000_000), ("attack_minimum_added_fire_damage", 1000), ("attack_maximum_added_fire_damage", 1000), .. stats],
                before: w => { if (blind) Call(w, "BlindMonster", 0, 1.0); });
            object dot = Dots(s).Single(d => Of<string>(d, "Key") == "ignite");
            return (Of<double>(dot, "PerSecond"), Of<double>(dot, "Until") - t);
        }
        (string, int) stat = ("ignites_you_inflict_on_blinded_targets_deal_damage_+%_faster", value);
        var plain = Ignite(true);
        var faster = Ignite(true, stat);
        Assert.Equal(1 + value / 100.0, faster.Rate / plain.Rate, 0.01);
        Assert.Equal(1 + value / 100.0, plain.Seconds / faster.Seconds, 0.03);
        Assert.Equal(Ignite(false), Ignite(false, stat));
    }

    [Fact]
    public void Blinded_enemies_inflict_no_damaging_ailments()
    {
        if (Off) return;
        bool Ails(Poe2DamageType type, string ailment, bool blind, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Jewellery.Foe(type, ("receive_bleeding_chance_%_when_hit", 100)), Stats(stats));
            (s.PlayerAilments, s.AilmentRandom) = (true, new ItemWorldPoe2.Always(0));
            if (blind) Call(s, "BlindMonster", 1, t);
            Assert.True(Jewellery.Struck(s, t) > 0);
            return s.HasBuff(s.PlayerId, ailment, t);
        }
        (string, int) stat = ("enemies_blinded_by_you_cannot_inflict_damaging_ailments", 1);
        foreach (var (type, ailment, stops) in new[] { (Poe2DamageType.Physical, "bleeding", true), (Poe2DamageType.Fire, "ignited", true), (Poe2DamageType.Lightning, "shocked", false) })
        {
            Assert.Equal((true, true), (Ails(type, ailment, true), Ails(type, ailment, false, stat)));
            Assert.Equal(!stops, Ails(type, ailment, true, stat));
        }
    }

    [Fact]
    public void Bleeding_on_the_wearer_can_be_fire_damage()
    {
        if (Off) return;
        double Bleeds(string resistance, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Jewellery.Foe(Poe2DamageType.Physical, ("receive_bleeding_chance_%_when_hit", 100), ($"base_{resistance}_damage_resistance_%", 500)), Stats(stats));
            (s.PlayerAilments, s.AilmentRandom) = (true, new ItemWorldPoe2.Always(0));
            Jewellery.Struck(s, t);
            return s.PlayerDots(t)["bleeding"];
        }
        (string, int) stat = ("bleeding_damage_on_self_taken_as_fire_instead", 1);
        double plain = Bleeds("fire");
        Assert.Equal(plain / 4, Bleeds("fire", stat), 0.01);   // 75 % fire resistance
        Assert.Equal(plain, Bleeds("cold"), 0.01);
        Assert.True(Bleeds("cold", stat) > plain / 2);
    }

    [Fact]
    public void Ignites_dealt_can_be_chaos_damage()
    {
        if (Off) return;
        (string Key, double Lost) Burns(string resistance, params (string, int)[] stats)
        {
            var type = ItemWorldPoe2.Plain("One Hand Mace");
            var s = Hits.World([ItemWorldPoe2.Item(type) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }], Hits.Level, monsterStats: ($"base_{resistance}_damage_resistance_%", 50));
            foreach (var (id, v) in stats.Concat([("ignite_chance_+%", 1_000_000), ("attack_minimum_added_fire_damage", 1000), ("attack_maximum_added_fire_damage", 1000)])) s.BonusPlayerStats[id] = v;
            double t = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
            string key = Of<string>(Dots(s).Single(), "Key");
            int life = s.MonsterLife(0);
            Bench.Play(s, t, t + 2);
            return (key, life - s.MonsterLife(0));
        }
        (string, int)[] ring = [("base_ignite_deals_chaos_instead", 1), ("use_unique_blackflame_ignite_effect", 1)];
        var (key, burnt) = Burns("chaos");
        var (chaosKey, chaos) = Burns("chaos", ring);
        Assert.Equal(burnt / 2, Burns("fire").Lost, burnt * 0.03);
        Assert.Equal(burnt, Burns("fire", ring).Lost, burnt * 0.03);   // the fire resistance is not its own
        Assert.Equal(("ignite", InstanceSessionPoe2.ChaosIgnite), (key, chaosKey));
        Assert.Equal(burnt / 2, chaos, burnt * 0.03);
        // By hand: 1000 fire damage x the attack's share x 20 % a second x 2 seconds, and half of it against 50 % chaos resistance.
        double dealt = 400 * PlainAttackPoe2.Grown;
        Assert.Equal(dealt, burnt, dealt * 0.05);
        Assert.Equal(dealt / 2, chaos, dealt * 0.025);
        Assert.Equal(dealt, Burns("fire", ring).Lost, dealt * 0.05);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(25)]
    public void Allies_in_the_presence_gain_chaos_damage(int value)
    {
        const string Stat = "allies_in_presence_non_skill_base_all_damage_%_to_gain_as_chaos";
        int Damage(int gain, int area = 1) => GearPresencePoe2Tests.Raised(s =>
        {
            foreach (string end in new[] { "minimum", "maximum" }) s.BonusPlayerStats[$"allies_in_presence_attack_{end}_added_fire_damage"] = 190;   // 200 a hit
            if (gain > 0) s.BonusPlayerStats[Stat] = gain;
            s.BonusPlayerStats["presence_area_+%"] = area;
        }, (WornStats.Other, 50)).Damage;
        if (Off) return;
        int plain = Damage(0);
        Assert.True(plain is > 0 and < 5000);
        Assert.Equal(plain * (100 + value) / 100, Damage(value));
        Assert.Equal(Damage(0, -100), Damage(value, -100));
    }

    [Fact]
    public void A_minions_death_hurts_the_wearer()
    {
        int Lost(int value)
        {
            int lost = 0;
            void Dies(InstanceSessionPoe2 s)
            {
                if (value > 0) s.BonusPlayerStats["physical_damage_taken_on_minion_death"] = value;
                int life = s.PlayerLife;
                foreach (var _ in (IEnumerable<byte[]>)Call(s, "HurtMinion", ((System.Collections.IEnumerable)East.Field(s, "_minions")!).Cast<object>().Single(), 100_000, 0.7)!) { }
                lost = life - s.PlayerLife;
            }
            try { GearPresencePoe2Tests.Raised(Dies, (WornStats.Other, 50)); } catch (InvalidOperationException) { }   // it then reads the life of the minion, which is gone
            return lost;
        }
        if (Off) return;
        Assert.Equal((0, 20), (Lost(0), Lost(20)));   // of the 42 this one has
    }

    [Fact]
    public void Prevented_chaos_damage_is_recouped_while_the_Forsaken_Bangle_lasts()
    {
        if (Off) return;
        (double Life, double Mana) Recouped(string? charm, double at)
        {
            var s = Jewellery.Charmed(charm, w => w.OnPlayerDamageTaken(DamageType.Chaos, 1, 1), Poe2DamageType.Chaos);
            s.BonusPlayerStats["base_chaos_damage_resistance_%"] = 500;
            s.Tick(at);
            Assert.Equal(10, Jewellery.Struck(s, at, 40, 40));
            var recoups = ((System.Collections.IEnumerable)East.Field(s, "_recoup")!).Cast<object>().ToList();
            double Pool(byte pool) => recoups.Where(r => Convert.ToByte(r.GetType().GetProperty("Pool")?.GetValue(r) ?? r.GetType().GetField("Pool")!.GetValue(r)) == pool)
                .Sum(r => Convert.ToDouble(r.GetType().GetProperty("Left")?.GetValue(r) ?? r.GetType().GetField("Left")!.GetValue(r)));
            return (Pool(InstanceCombatPoe2.LifePool), Pool(InstanceCombatPoe2.ManaPool));
        }
        Assert.Equal((15, 15), Recouped("Forsaken Bangle", 1.2));   // half of the 30 prevented
        Assert.Equal(((0, 0), (0, 0)), (Recouped(null, 1.2), Recouped("Forsaken Bangle", 60)));
    }

    [Fact]
    public void A_life_flask_drunk_recently_gives_glory()
    {
        if (!SkillsWestWorldPoe2.Ready || Off) return;
        double Glory(int value, double drunkAt)
        {
            var s = SkillsWestWorldPoe2.Fight("HammerOfTheGodsPlayer", 1, [SkillsWestWorldPoe2.Still(215, 200)]);
            if (value > 0) s.BonusPlayerStats["glory_skills_generate_x_glory_per_second_if_you_have_used_a_life_flask_recently"] = value;
            WornStats.Set(s, "_lifeFlaskAt", drunkAt);
            WornStats.Set(s, "_uniqueFrom", 10.0);
            Call(s, "JewelleryTick", 11.0);
            return s.GloryOf("HammerOfTheGodsPlayer");
        }
        Assert.Equal(10, Glory(10, 9), 6);
        Assert.Equal((0, 0), (Glory(0, 9), Glory(10, 1)));
    }

    [Fact]
    public void Enemies_score_fewer_critical_hits_on_the_chilled()
    {
        if (Off) return;
        int Chance(bool chilled, int value)
        {
            var s = MonsterCriticalsPoe2Tests.Session(0);
            if (value != 0) s.BonusPlayerStats["enemy_hit_critical_strike_chance_+%_against_self_while_chilled"] = value;
            if (chilled) Call(s, "ApplyBuff", s.PlayerId, "chilled", 20.0, 0.0);
            return s.MonsterCriticalChance(0, new Poe2Monsters.Attack(100, 100, 2000, 7, 21391, 26777), 0.1);
        }
        Assert.Equal((250, 325, 500), (Chance(true, -50), Chance(true, -35), Chance(true, 0)));
        Assert.Equal(500, Chance(false, -50));
    }

    [Fact]
    public void Physical_attack_damage_has_a_wider_range()
    {
        if (Off) return;
        const string Most = "unique_ryslathas_coil_maximum_physical_attack_damage_+%_final", Least = "unique_ryslathas_coil_minimum_physical_attack_damage_+%_final";
        double Hit(bool high, params (string, int)[] stats) => Bench.Strike(Bench.Plain with
        {
            Weapon = Bench.BaseOf(5), Stats = Stats(("attack_minimum_added_physical_damage", 10_000), ("attack_maximum_added_physical_damage", 10_000)),
            Before = (s, t) => { WornStats.Set(s, "_random", new Edge(high)); return t; },
        }, Stats(stats), null).Hit;
        double low = Hit(false), high = Hit(true);
        foreach (int more in new[] { 30, 40 })
        {
            Assert.Equal(0.7, Hit(false, (Most, more), (Least, -30)) / low, 0.001);
            Assert.Equal(1 + more / 100.0, Hit(true, (Most, more), (Least, -30)) / high, 0.001);
        }
    }

    // Every range at its end.
    sealed class Edge(bool high) : SteadyRandom(1)
    {
        public override int Next(int a, int b) => high ? Math.Max(a, b - 1) : a;
        public override int Next(int b) => 0;
        public override double NextDouble() => 0.999999;
    }

    [Fact]
    public void Life_and_mana_flasks_fit_in_either_slot()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        Poe2Items.ItemType life = ItemWorldPoe2.Types.Values.First(t => t.Name == "Greater Life Flask"), mana = ItemWorldPoe2.Types.Values.First(t => t.Name == "Greater Mana Flask");
        InstanceSessionPoe2 Bar(bool belt)
        {
            var waistgate = ItemWorldPoe2.Uniques.ByName("Waistgate")!;
            SavedItem[] worn = belt ? [ItemWorldPoe2.Item(ItemWorldPoe2.Types[waistgate.Base], [ItemWorldPoe2.With(("life_and_mana_flasks_can_be_equipped_in_either_slot", 1))], unique: true, word: waistgate.Word) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BeltRow) }] : [];
            return ItemWorldPoe2.World([.. worn, ItemWorldPoe2.Item(life) with { InventoryId = ItemWorldPoe2.Main, X = 0 }, ItemWorldPoe2.Item(mana) with { InventoryId = ItemWorldPoe2.Main, X = 4 }]);
        }
        List<(uint, uint)> Put(bool belt, uint lifeAt, uint manaAt)
        {
            var s = Bar(belt);
            double t = 1;
            Assert.Equal((belt, belt), (WornStats.Call(s, "PlayerStatBag") is Dictionary<string, int> bag && bag.ContainsKey("life_and_mana_flasks_can_be_equipped_in_either_slot"), (bool)Call(s, "get_EitherFlaskSlot")!));
            foreach (var (type, x) in new[] { (life, lifeAt), (mana, manaAt) })
            {
                uint id = s.MainInventory.Single(i => i.Item.TypeHash == type.Hash).Id;
                s.Handle(Convert.FromHexString("002A00" + ItemWorldPoe2.Main.ToString("X8") + id.ToString("X8") + "000000"), t++);
                s.Handle(Convert.FromHexString("002C00" + 12.ToString("X8") + x.ToString("X8") + "00000000" + "000000"), t++);
                if (!s.Flasks.Any(f => f.Item.TypeHash == type.Hash)) return [];
            }
            return [.. s.Flasks.OrderBy(f => f.X).Select(f => (f.Item.TypeHash, (uint)f.X))];
        }
        Assert.Equal([(life.Hash, 0u), (mana.Hash, 1u)], Put(false, 0, 1));
        Assert.Equal([(life.Hash, 0u), (mana.Hash, 1u)], Put(true, 0, 1));
        Assert.Equal([(mana.Hash, 0u), (life.Hash, 1u)], Put(true, 1, 0));
        Assert.Empty(Put(false, 1, 0));
    }

    static object Minion(InstanceSessionPoe2 s) => ((System.Collections.IEnumerable)East.Field(s, "_minions")!).Cast<object>().Single();

    // Umbilicus Immortalis.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Undead_minions_cannot_be_killed(bool worn)
    {
        if (Off) return;
        int left = -1;
        void Struck(InstanceSessionPoe2 s)
        {
            if (worn) s.BonusPlayerStats["undead_minions_cannot_die"] = 1;
            uint id = s.MinionIds.Single();
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            var states = (System.Collections.IList)East.Field(s, "_monsterStates")!;
            object cell = typeof(InstanceSessionPoe2).GetMethod("MinionCell", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [Minion(s), 0.7])!;
            states[1]!.GetType().GetField("SwingFrom")!.SetValue(states[1], cell);
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "MonsterHitMinion", 1, new Poe2Monsters.Attack(5000, 5000, 1000, 6, 21391, 26777), id, 0.7)!) { }
            left = s.MinionLife(id) ?? 0;
        }
        try { GearPresencePoe2Tests.Raised(Struck, true, (WornStats.Other, 1)); } catch (InvalidOperationException) { }   // it then reads the life of the minion, which may be gone
        Assert.Equal(worn ? 1 : 0, left);
    }

    [Fact]
    public void Hurt_undead_minions_deal_less()
    {
        if (Off) return;
        double More(int lifePercent, int value, bool undead = true)
        {
            double more = 0;
            GearPresencePoe2Tests.Raised(s =>
            {
                if (value != 0) s.BonusPlayerStats["undead_minions_damage_+%_final_per_5%_of_maximum_life_missing"] = value;
                var m = Minion(s);
                m.GetType().GetField("Life")!.SetValue(m, (int)m.GetType().GetProperty("MaximumLife")!.GetValue(m)! * lifePercent / 100);
                more = (double)Call(s, "UndeadMore", m)!;
            }, undead, (WornStats.Other, 1));
            return more;
        }
        Assert.Equal((1.0, 0.95, 0.5, 1.0, 1.0), (More(100, -5), More(94, -5), More(50, -5), More(50, 0), More(50, -5, undead: false)));
    }

    [Fact]
    public void The_life_flask_heals_the_minions_too()
    {
        if (Off) return;
        (int Minion, int Player) Healed(bool worn)
        {
            var type = ItemWorldPoe2.Types.Values.First(t => t.Name == "Greater Life Flask");
            (int, int) gained = (-1, -1);
            GearPresencePoe2Tests.Raised(s =>
            {
                if (worn) s.BonusPlayerStats["your_life_flasks_also_apply_to_your_minions"] = 1;
                Call(s, "ForgetCombatStats");
                ((Dictionary<uint, Poe2Items.ItemType>)East.Field(s, "_itemTypesByHash")!)[type.Hash] = type;
                ((Poe2Inventory)East.Field(s, "_flasks")!).Restore(Poe2Items.CreateFlask(type) with { Charges = type.Flask!.MaxCharges }, 1, 2, 0, 0);
                s.SetPools(life: 1);
                uint minion = s.MinionIds.Single();
                int before = s.MinionLife(minion)!.Value;
                s.Handle(Convert.FromHexString("007000" + 12.ToString("X8") + s.Flasks.Single().Id.ToString("X8")), 0.7);
                foreach (var _ in (IEnumerable<byte[]>)Call(s, "FlaskTick", 1.2)!) { }
                gained = (s.MinionLife(minion)!.Value - before, s.PlayerLife - 1);
            }, (WornStats.Other, 1));
            return gained;
        }
        var (alone, both) = (Healed(false), Healed(true));
        Assert.True(alone.Player > 10);
        Assert.Equal((0, alone.Player, alone.Player), (alone.Minion, both.Player, both.Minion));
    }

    // Kalandra's Touch and Thief's Torment.
    [Fact]
    public void One_ring_reflects_the_other_and_one_disables_it()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        SavedItem Unique(string name, byte row)
        {
            var u = ItemWorldPoe2.Uniques.ByName(name)!;
            return ItemWorldPoe2.Item(ItemWorldPoe2.Types[u.Base], [.. u.Mods.Where(m => !m.Implicit).Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]))], unique: true, word: u.Word) with { InventoryId = ItemWorldPoe2.Inventory(row) };
        }
        SavedItem Strength(byte row) => ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Ring"), [ItemWorldPoe2.With(("additional_strength", 30))]) with { InventoryId = ItemWorldPoe2.Inventory(row) };
        int Of(params SavedItem[] rings) => ItemWorldPoe2.World(rings).Sheet.Strength;
        const byte Left = Poe2Equipment.Ring1Row, Right = Poe2Equipment.Ring2Row;
        int none = Of();
        Assert.Equal((none + 30, none + 60, none + 60), (Of(Strength(Left)), Of(Strength(Left), Unique("Kalandra's Touch", Right)), Of(Unique("Kalandra's Touch", Left), Strength(Right))));
        Assert.Equal((none, none), (Of(Unique("Kalandra's Touch", Left)), Of(Unique("Kalandra's Touch", Left), Unique("Kalandra's Touch", Right))));
        string torment = ItemWorldPoe2.Uniques.All.First(u => u.Mods.Any(m => m.Stats.Any(s => s.Id == "local_ring_disable_other_ring"))).Name;
        Assert.Equal((none, none), (Of(Strength(Left), Unique(torment, Right)), Of(Unique(torment, Left), Strength(Right))));
    }
}
