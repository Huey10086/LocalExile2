using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.UniqueArmourHitsPoe2Tests;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Pragmatism's Wildwood Empowerment (InstanceSessionPoe2.Pragmatism.cs): the bonus of each charm, and each bonus by its amount.</summary>
[Collection(SharedState.Name)]
public class UniqueArmourPragmatismPoe2Tests : SharedState
{
    static bool Off => !ItemWorldPoe2.Ready;

    static SavedItem Armour()
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var own = ItemWorldPoe2.Uniques.ByName("Pragmatism")!;
        return ItemWorldPoe2.Item(ItemWorldPoe2.Types[own.Base], [.. own.Mods.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]))], unique: true, word: own.Word)
            with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) };
    }

    static SavedItem Charm(Poe2Items.ItemType type, int cell, uint? word = null) => ItemWorldPoe2.Item(type, [], unique: word is not null, word: word) with { InventoryId = 12, X = (byte)(2 + cell) };

    static InstanceSessionPoe2 World(params SavedItem[] items)
    {
        var s = ItemWorldPoe2.World(items, monsters: ItemWorldPoe2.Dummies(new(60, 20, 600, 10, 100, 0, 0), (205, 200)));
        s.CharmTriggers = true;
        for (double t = 0.1; t < 1; t += 0.1) s.Tick(t);
        return s;
    }

    static List<Poe2Items.ItemType> Charms => [.. ItemWorldPoe2.Types.Values.Where(t => t.Flask?.Empowerment is not null)];

    [Fact]
    public void Each_charm_gives_its_own_bonus()
    {
        if (Off) return;
        Assert.Equal((13, 25), (Charms.Count, Charms.Sum(t => t.Flask!.Empowerment!.Length)));
        var alone = World(Armour()).CombatStats(1).ToDictionary();
        foreach (var type in Charms)
            foreach (var bonus in type.Flask!.Empowerment!)
            {
                var s = World(Armour(), Charm(type, 0, bonus.Word));
                Assert.Equal([bonus.Id], s.WildwoodBonuses);
                var now = s.CombatStats(1);
                Assert.All(bonus.Stats, x => Assert.Equal(x.Value, now.GetValueOrDefault(x.Key) - alone.GetValueOrDefault(x.Key)));
                var without = World(Charm(type, 0, bonus.Word));
                Assert.Empty(without.WildwoodBonuses);
                Assert.All(bonus.Stats, x => Assert.Equal(0, without.CombatStats(1).GetValueOrDefault(x.Key)));
            }
    }

    [Fact]
    public void Two_of_one_charm_give_one_bonus_and_they_go_with_the_armour()
    {
        if (Off) return;
        var (ruby, stone) = (Charms.First(t => t.Name == "Ruby Charm"), Charms.First(t => t.Name == "Stone Charm"));
        var s = World(Armour(), Charm(ruby, 0), Charm(ruby, 1), Charm(stone, 2));
        Assert.Equal(["wildwood_empowerment_ruby", "wildwood_empowerment_stone"], s.WildwoodBonuses);
        Assert.Equal((20, 1000), (s.CombatStats(1)["base_fire_damage_resistance_%"], s.CombatStats(1)["stun_threshold_+"]));
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.BodyArmourRow, 1);
        s.Tick(1.5);
        Assert.Empty(s.WildwoodBonuses);
        Assert.Equal((0, 0), (s.CombatStats(1.5).GetValueOrDefault("base_fire_damage_resistance_%"), s.CombatStats(1.5).GetValueOrDefault("stun_threshold_+")));
    }

    [Theory]
    [InlineData(Poe2DamageType.Fire)]
    [InlineData(Poe2DamageType.Cold)]
    [InlineData(Poe2DamageType.Lightning)]
    [InlineData(Poe2DamageType.Chaos)]
    public void Less_damage_of_a_type_is_taken(Poe2DamageType type)
    {
        if (Off) return;
        string stat = $"charm_empowerment_{type.ToString().ToLowerInvariant()}_damage_taken_+%_final";
        int whole = Taken(type);
        Assert.True(whole >= 1000);
        Assert.Equal(whole * 0.95, Taken(type, (stat, -5)), 1.0);
        var other = type == Poe2DamageType.Fire ? Poe2DamageType.Cold : Poe2DamageType.Fire;
        Assert.Equal(Taken(other), Taken(other, (stat, -5)));
        double Dot(int value) => (double)WornStats.Call(Arena(stats: [(stat, value)]), "DotTaken", type, 1000.0, 1.0)!;
        Assert.Equal(Dot(0) * 0.95, Dot(-5), 6);
    }

    [Fact]
    public void Less_damage_over_time_is_taken_while_poisoned()
    {
        if (Off) return;
        int Lost(bool poisoned, int value)
        {
            var s = Arena(life: 10_000, stats: [("wildwood_empowerment_damage_over_time_taken_+%_final_while_poisoned", value)]);
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "AddPlayerDot", poisoned ? "poison" : "bleeding", 1000.0, 2.0, false, poisoned ? "poison" : "bleeding", 1.0)!).ToList();
            for (double t = 1.05; t < 3.2; t += 0.05) s.Tick(t);
            return 10_000 - s.PlayerLife;
        }
        int whole = Lost(true, 0);
        Assert.True(whole > 1500, $"{whole}");
        Assert.Equal(whole * 0.65, Lost(true, -35), whole * 0.03);
        Assert.Equal(Lost(false, 0), Lost(false, -35));
    }

    // The highest roll first, then the lowest.
    sealed class FirstHigh : Random
    {
        int _calls;
        public FirstHigh() : base(0) { }
        public override int Next(int minValue, int maxValue) => _calls++ == 0 ? maxValue - 1 : minValue;
    }

    [Fact]
    public void Hits_of_rare_and_unique_enemies_are_unlucky()
    {
        if (Off) return;
        int Took(MonsterRarity rarity, int value)
        {
            var s = ItemWorldPoe2.World([], monsters: [.. ItemWorldPoe2.Dummies(new(60, 20, 600, 10, 100, 0, 0), (205, 200)).Select(m => m with { Object = m.Object with { Rarity = rarity } })]);
            s.BonusPlayerStats["enemy_hits_are_unlucky_vs_rare_and_unique_enemies"] = value;
            s.Tick(0.9);
            WornStats.Set(s, "_maximumLife", 20_000);
            s.SetPools(life: 10_000);
            WornStats.Set(s, "_random", new FirstHigh());
            return Struck(s, 1000, least: 500).Life;
        }
        int high = Took(MonsterRarity.Rare, 0);
        Assert.Equal(high / 2.0, Took(MonsterRarity.Rare, 1), 1.0);
        Assert.Equal(high / 2.0, Took(MonsterRarity.Unique, 1), 1.0);
        Assert.Equal((high, high), (Took(MonsterRarity.Normal, 1), Took(MonsterRarity.Magic, 1)));
    }

    [Fact]
    public void Prevented_chaos_damage_is_recouped_as_life_and_mana()
    {
        if (Off) return;
        (double Life, double Mana) Recouped(Poe2DamageType type, int value)
        {
            var s = Arena(type, stats: [("base_chaos_damage_resistance_%", 50), ("base_fire_damage_resistance_%", 100), ("x%_of_chaos_damage_from_hits_prevented_recouped_as_life_and_mana", value)]);
            Struck(s);
            var all = ((System.Collections.IEnumerable)WornStats.Get(s, "_recoup")!).Cast<object>().Select(r => (Pool: r.GetType().GetField("Pool")?.GetValue(r) ?? r.GetType().GetProperty("Pool")!.GetValue(r),
                Left: Convert.ToDouble(r.GetType().GetField("Left")?.GetValue(r) ?? r.GetType().GetProperty("Left")!.GetValue(r)))).ToList();
            return (all.Where(r => Equals(r.Pool, InstanceCombatPoe2.LifePool)).Sum(r => r.Left), all.Where(r => Equals(r.Pool, InstanceCombatPoe2.ManaPool)).Sum(r => r.Left));
        }
        var chaos = Recouped(Poe2DamageType.Chaos, 10);
        Assert.InRange(chaos.Life, 1, 100);
        Assert.Equal(chaos.Life, chaos.Mana);
        Assert.Equal(chaos.Life * 2, Recouped(Poe2DamageType.Chaos, 20).Life, 0.5);
        Assert.Equal(((0, 0), (0, 0)), (Recouped(Poe2DamageType.Chaos, 0), Recouped(Poe2DamageType.Fire, 10)));
    }

    [Fact]
    public void A_kill_may_give_onslaught()
    {
        if (Off) return;
        bool On(int chance, double roll, double after)
        {
            var s = ItemWorldPoe2.World([], monsters: ItemWorldPoe2.Dummies(null, (205, 200), (230, 200)));
            s.BonusPlayerStats["chance_to_gain_onslaught_on_kill_%"] = chance;
            s.ChargeRandom = new ItemWorldPoe2.Always(roll);
            WornStats.SetMonsterLife(s, 0, 1);
            double at = 1 + ItemWorldPoe2.Attack(s, 1, skill: Poe2StartingSkills.PunchId).Seconds;
            Assert.Equal(0, s.MonsterLife(0));
            Bench.Play(s, at, at + after);
            return (bool)WornStats.Call(s, "HasBuff", InstanceSessionPoe2.DefaultPlayerId, "onslaught", at + after)!;
        }
        Assert.Equal((true, false, false), (On(20, 0.195, 0.1), On(20, 0.205, 0.1), On(0, 0, 0.1)));
        Assert.Equal((true, false), (On(100, 0.5, 3.8), On(100, 0.5, 4.2)));   // for 4 seconds
    }

    [Theory]
    [InlineData("power")]
    [InlineData("frenzy")]
    public void A_charge_comes_every_ten_seconds(string kind)
    {
        if (Off) return;
        var type = kind == "power" ? ChargeTypePoe2.Power : ChargeTypePoe2.Frenzy;
        int At(int ms, double until)
        {
            var s = ItemWorldPoe2.World([]);
            s.BonusPlayerStats[$"body_armour_implicit_gain_{kind}_charge_every_x_ms"] = ms;
            for (double t = 0; t < until; t += 0.05) s.Tick(t);
            return Charges(s, type, until);
        }
        Assert.Equal((0, 1, 2, 0), (At(10_000, 9.8), At(10_000, 10.3), At(10_000, 20.3), At(0, 20.3)));
    }

    // By the texts of KeywordPopups; each of these stats has its amount measured by ItemStatCasesPoe2Tests.
    [Fact]
    public void Edyrns_Tusks_have_the_Spirit_of_the_Boar()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var own = ItemWorldPoe2.Uniques.ByName("Edyrn's Tusks")!;
        SavedItem Tusks(bool possessed) => ItemWorldPoe2.Item(ItemWorldPoe2.Types[own.Base], [.. own.Mods.Where(m => possessed || !m.Stats.Any(s => s.Id == "has_spirit_of_the_boar_player"))
            .Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)]))], unique: true, word: own.Word) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) };
        (InstanceSessionPoe2 S, int Dealt, int Taken) Of(bool possessed)
        {
            var s = World(Tusks(possessed));
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            s.BonusPlayerStats["attack_minimum_added_cold_damage"] = s.BonusPlayerStats["attack_maximum_added_cold_damage"] = 1000;
            int dealt = ItemWorldPoe2.Attack(s, 1, skill: Poe2StartingSkills.PunchId).Damage;
            WornStats.Set(s, "_maximumLife", 20_000);
            s.SetPools(life: 10_000);
            return (s, dealt, Struck(s, 1000, 3).Life);
        }
        var (without, with) = (Of(false), Of(true));
        Assert.Equal((null, "Boar"), (without.S.PossessedBy, with.S.PossessedBy));
        foreach (var (stat, value) in InstanceSessionPoe2.SpiritsOfTheAzmeri["Boar"])
            Assert.Equal(value, with.S.CombatStats(1).GetValueOrDefault(stat) - without.S.CombatStats(1).GetValueOrDefault(stat));
        Assert.Equal(without.Dealt * 1.20, with.Dealt, 2.0);
        Assert.Equal(without.Taken * 0.92, with.Taken, 1.0);
        ItemWorldPoe2.TakeOff(with.S, Poe2Equipment.BodyArmourRow, 4);
        with.S.Tick(4.5);
        Assert.Null(with.S.PossessedBy);
        Assert.Equal(0, with.S.CombatStats(4.5).GetValueOrDefault("base_bleeding_effect_+%"));
    }

    [Fact]
    public void A_random_spirit_comes_every_twenty_seconds()
    {
        if (Off) return;
        var kinds = InstanceSessionPoe2.SpiritsOfTheAzmeri.Keys.Order(StringComparer.Ordinal).ToList();
        Assert.Equal(9, kinds.Count);
        for (int k = 0; k < kinds.Count; k++)
        {
            var s = ItemWorldPoe2.World([]);
            s.ChargeRandom = new ItemWorldPoe2.Always((k + 0.5) / kinds.Count);
            s.BonusPlayerStats["randomly_possessed_every_x_ms"] = 20_000;
            for (double t = 0; t < 19.5; t += 0.1) s.Tick(t);
            Assert.Null(s.PossessedBy);
            var before = s.CombatStats(19.5).ToDictionary();
            for (double t = 19.5; t < 20.5; t += 0.1) s.Tick(t);
            Assert.Equal(kinds[k], s.PossessedBy);
            foreach (var (stat, value) in InstanceSessionPoe2.SpiritsOfTheAzmeri[kinds[k]])
                Assert.Equal(value, s.CombatStats(20.5).GetValueOrDefault(stat) - before.GetValueOrDefault(stat));
            s.BonusPlayerStats["randomly_possessed_every_x_ms"] = 0;
            for (double t = 20.5; t < 21; t += 0.1) s.Tick(t);
            Assert.Null(s.PossessedBy);
        }
    }

    [Fact]
    public void Armour_is_broken_by_a_share_of_the_hit()
    {
        if (Off) return;
        (int Broken, int Damage) Of(int share)
        {
            var s = ItemWorldPoe2.World([], monsters: ItemWorldPoe2.Dummies(new(60, 20, 600, 10, 100, 0, 0) { Armour = 10_000 }, (205, 200)));
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            foreach (var (id, v) in new[] { ("attack_minimum_added_cold_damage", 1000), ("attack_maximum_added_cold_damage", 1000), ("armour_break_damage_%_dealt_as_armour_break", share) }) s.BonusPlayerStats[id] = v;
            int before = s.MonsterArmour(0, 1);
            var (damage, seconds) = ItemWorldPoe2.Attack(s, 1, skill: Poe2StartingSkills.PunchId);
            return (before - s.MonsterArmour(0, 1 + seconds), damage);
        }
        var hit = Of(3);
        Assert.True(hit.Damage >= 1000);
        Assert.Equal(hit.Damage * 0.03 * 3, hit.Broken, 3.01);     // three times as much of a normal monster's
        Assert.Equal(0, Of(0).Broken);
    }

    [Fact]
    public void Ignited_ground_is_dropped_while_moving()
    {
        if (Off) return;
        const string stat = "unique_boots_secondary_ground_ignite_while_moving_base_fire_damage_%_of_life";
        (int Lying, double Burn, int Life) Walked(int share, bool moves = true, byte level = 1)
        {
            var s = ItemWorldPoe2.World([], monsters: [.. ItemWorldPoe2.Dummies(null, (205, 200)).Select(m => m with { Level = level })]);
            s.HitTypes = Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json"));   // the threshold of its level, not its life
            s.BonusPlayerStats[stat] = share;
            s.GroundEffectsEnabled = true;
            for (double t = 1; t < 4; t += 0.05) { if (moves) s.Walk.Place(200 + (int)((t - 1) * 10), 200, t); s.Tick(t); }
            Assert.All(s.GroundEffectsNow, g => Assert.Equal("IgnitedGround", g.Type));
            return (s.GroundEffectsNow.Count(), s.MonsterDots(0).Where(d => d.Key == "ignite").Sum(d => d.PerSecond), s.Sheet.MaximumLife);
        }
        Assert.Equal((0, 0), (Walked(20, moves: false).Lying, Walked(0).Lying));
        var one = Walked(20);
        Assert.InRange(one.Lying, 4, 6);
        // The ground ignites at 50 % Flammability (KeywordPopups IgnitedGround). A tick of it gives 20 % x the fire damage / the ailment
        // threshold: at level 1 (15) the first one is enough, at level 60 (6959) under 1 %, too little in the time of this walk.
        Assert.Equal(0, Walked(20, level: 60).Burn);
        // An ignite deals 20 % of the fire damage it was made with each second.
        Assert.Equal(one.Life * 0.20 * Poe2AilmentConstants.IgnitePercentPerMinute / 6000.0, one.Burn, 1.0);
        Assert.Equal(one.Burn * 2, Walked(40).Burn, 1.0);
    }
}
