using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;
using Unique = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>Stats of items that are a rule of their own: what counts as on low life or full mana, resistances and Energy Shield by what is
/// worn, damage gained by a count, armour broken by the damage dealt, and what a hit leaves on either side.</summary>
[Collection(SharedState.Name)]
public class ItemStatSingleRulesPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SharedState
{
    static bool Off => !ItemWorldPoe2.Ready;
    static readonly (string, int)[] Large = [("attack_minimum_added_physical_damage", 10_000), ("attack_maximum_added_physical_damage", 10_000)];

    static int Mace((string, int)[] stats, Action<InstanceSessionPoe2>? before = null) => Unique.Swing([], [.. Large, .. stats], before: before).Damage;

    static void Ratio(double expected, double plain, double with) => Assert.InRange(with / plain, expected - 0.001, expected + 0.001);

    static SavedItem Worn(Poe2Items.ItemType type, params (string, int)[] stats) =>
        ItemWorldPoe2.Item(type, stats.Select(s => ItemWorldPoe2.With(s))) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };

    [Fact]
    public void The_player_counts_as_on_low_life_at_any_life()
    {
        if (Off) return;
        const string Low = "damage_+%_when_on_low_life";
        int plain = Mace([]);
        Assert.Equal(plain, Mace([(Low, 60)]));
        Ratio(1.6, plain, Mace([(Low, 60), ("you_count_as_low_life", 1)]));
    }

    // Ninety percent of the maximum, rounded: that much mana is enough, one less is not.
    [Theory]
    [InlineData(90, 0, true)]
    [InlineData(90, -1, false)]
    [InlineData(0, 0, false)]
    public void Full_mana_begins_at_the_share(int percent, int beside, bool full)
    {
        if (Off) return;
        const string Full = "damage_+%_on_full_mana";
        double Hit(params (string, int)[] stats) => Mace([("no_mana_regeneration", 1), ("full_mana_threshold_%_override", percent), .. stats],
            s => s.SetPools(mana: (int)Math.Round(s.Sheet.MaximumMana * 0.9, MidpointRounding.AwayFromZero) + beside));
        Ratio(full ? 1.6 : 1, Hit(), Hit((Full, 60)));
    }

    [Theory]
    [InlineData("cold_and_lightning_resist_+_per_equipped_item_with_a_fire_resistance_mod", "base_fire_damage_resistance_%", Poe2DamageType.Cold, Poe2DamageType.Lightning, Poe2DamageType.Fire)]
    [InlineData("fire_and_lightning_resist_+_per_equipped_item_with_a_cold_resistance_mod", "base_cold_damage_resistance_%", Poe2DamageType.Fire, Poe2DamageType.Lightning, Poe2DamageType.Cold)]
    public void Resistances_rise_with_each_item_that_has_the_other(string stat, string counted, Poe2DamageType one, Poe2DamageType two, Poe2DamageType own)
    {
        if (Off) return;
        // None, one and two of the worn items have it; a third resists something else.
        for (int n = 0; n <= 2; n++)
        {
            string[] kinds = ["Amulet", "Belt", "Ring"];
            var items = kinds.Select((k, i) => Worn(ItemWorldPoe2.Plain(k), (i < n ? counted : "base_chaos_damage_resistance_%", 10))).ToList();
            var (with, without) = (ItemWorldPoe2.World(items), ItemWorldPoe2.World(items));
            with.BonusPlayerStats[stat] = 7;
            Assert.Equal(7 * n, with.PlayerResistance(one, 1) - without.PlayerResistance(one, 1));
            Assert.Equal(7 * n, with.PlayerResistance(two, 1) - without.PlayerResistance(two, 1));
            Assert.Equal(0, with.PlayerResistance(own, 1) - without.PlayerResistance(own, 1));
        }
    }

    // Half of what the body armour and the gloves ask for; the belt and the mace, which are no armour, add nothing.
    [Fact]
    public void Energy_shield_comes_from_the_armours_strength_requirements()
    {
        if (Off) return;
        Poe2Items.ItemType Strong(string kind) => ItemWorldPoe2.Types.Values.Where(t => t.ClassName == kind && Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components)
            && t.Requirements is { Strength: > 20, Dexterity: 0, Intelligence: 0 }).MaxBy(t => t.Requirements!.Strength)!;
        Poe2Items.ItemType body = Strong("Body Armour"), gloves = Strong("Gloves"), mace = Strong("One Hand Mace");
        int Shield(params Poe2Items.ItemType[] worn)
        {
            int Of(int percent)
            {
                var amulet = Worn(ItemWorldPoe2.Plain("Amulet"));
                var s = ItemWorldPoe2.World([amulet, .. worn.Select(t => Worn(t))]);
                if (percent > 0) s.BonusPlayerStats["gain_maximum_energy_shield_equal_to_%_total_strength_requirement_of_equipped_armour_items"] = percent;
                WornStats.Call(s, "ForgetCombatStats");
                return s.CombatStats(1).GetValueOrDefault("base_maximum_energy_shield");
            }
            return Of(50) - Of(0);
        }
        Assert.Equal(0, Shield(mace));
        Assert.Equal(body.Requirements!.Strength / 2, Shield(body, mace));
        Assert.Equal((body.Requirements.Strength + gloves.Requirements!.Strength) / 2, Shield(body, gloves));
    }

    // Fire of a hit whose own damage is physical, by the whole 2 % of block.
    [Fact]
    public void Damage_is_gained_as_fire_for_every_two_percent_of_block()
    {
        if (Off) return;
        const string Stat = "non_skill_all_damage_%_to_gain_as_fire_+_per_2%_attack_block_chance";
        int plain = Mace([]);
        Assert.Equal(plain, Mace([(Stat, 1)]));
        Ratio(1.10, plain, Mace([(Stat, 1), ("additional_block_%", 20)]));
        Ratio(1.10, plain, Mace([(Stat, 1), ("additional_block_%", 21)]));
        Ratio(1.20, plain, Mace([(Stat, 2), ("additional_block_%", 20)]));
    }

    [Theory]
    [InlineData(1.0, 0)]
    [InlineData(0.91, 0)]
    [InlineData(0.55, 8)]
    [InlineData(0.0, 20)]
    public void Damage_is_gained_as_physical_for_every_missing_tenth_of_mana(double left, int percent)
    {
        if (Off) return;
        double Hit(params (string, int)[] stats) => Mace([("no_mana_regeneration", 1), .. stats], s => s.SetPools(mana: (int)(s.Sheet.MaximumMana * left)));
        Ratio(1 + percent / 100.0, Hit(), Hit(("non_skill_base_all_damage_%_to_gain_as_physical_per_10%_missing_mana_permyriad", 200)));
    }

    // An enemy of so much evasion that the hit misses.
    [Fact]
    public void Enemies_on_full_life_do_not_evade()
    {
        if (Off) return;
        bool Lands(int life, params (string, int)[] stats)
        {
            var s = Hits.World([Worn(ItemWorldPoe2.Plain("One Hand Mace"))], Hits.Level with { Evasion = 1_000_000 });
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            WornStats.SetMonsterLife(s, 0, life);
            return ItemWorldPoe2.Attack(s, 1).Damage > 0;
        }
        const string Stat = "cannot_miss_against_full_life_enemies";
        Assert.False(Lands(100_000));
        Assert.True(Lands(100_000, (Stat, 1)));
        Assert.False(Lands(99_999, (Stat, 1)));
    }

    [Fact]
    public void A_hit_gives_onslaught_by_its_chance()
    {
        if (Off) return;
        bool Gained(double roll, bool dies = false)
        {
            var (s, t, _) = Unique.Swing([], [("base_onlsaught_on_hit_%_chance", 20)], roll, s => { if (dies) WornStats.SetMonsterLife(s, 0, 1); });
            Assert.False(s.HasBuff(s.PlayerId, "onslaught", t + 4.1));
            return s.HasBuff(s.PlayerId, "onslaught", t + 3.9);
        }
        Assert.True(Gained(0.19));
        Assert.True(Gained(0.19, dies: true));
        Assert.False(Gained(0.20));
        foreach (var (percent, there) in new[] { (100, true), (0, false) })
        {
            var spell = PlayerStatBenchPoe2.Strike(PlayerStatBenchPoe2.Plain, new Dictionary<string, int> { ["base_onlsaught_on_hit_%_chance"] = percent }, "SparkPlayer");
            Assert.Equal(there, spell.Session.HasBuff(spell.Session.PlayerId, "onslaught", spell.At + 3));
        }
    }

    [Fact]
    public void The_weapon_exposes_what_it_hits_to_every_element()
    {
        if (Off) return;
        foreach (var (roll, exposed) in new[] { (0.09, InstanceSessionPoe2.ExposurePercent), (0.10, 0) })
        {
            var (s, t, _) = Swing("Greater Rune of Nobility", roll);
            foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning })
                Assert.Equal((exposed, 0), (s.MonsterExposure(0, type, t + 3.9), s.MonsterExposure(0, type, t + 4.1)));
        }
    }

    // A mace with this rune in its socket strikes once.
    static (InstanceSessionPoe2 S, double At, int Damage) Swing(string rune, double roll)
    {
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        var s = Hits.World([ItemWorldPoe2.Item(mace, sockets: [ItemWorldPoe2.Types.Values.First(t => t.Name == rune).Hash]) with
            { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(mace)) }], Hits.Level, chance: roll);
        var (damage, seconds) = ItemWorldPoe2.Attack(s, 1);
        Assert.True(damage > 0);
        return (s, 1 + seconds, damage);
    }

    // The base's chance and the rune's flat one are what the shield's own increase raises.
    [Fact]
    public void The_shields_own_block_has_the_flat_chance_before_its_increase()
    {
        if (Off) return;
        var shield = ItemWorldPoe2.Plain("TowerShield");
        uint aegis = ItemWorldPoe2.Types.Values.First(t => t.Name == "Legacy of Aegis Aurora").Hash;
        int Block(bool rune, int increase) => ItemWorldPoe2.World([ItemWorldPoe2.Item(shield, increase == 0 ? [] : [ItemWorldPoe2.With(("local_block_chance_+%", increase))],
            sockets: rune ? [aegis] : null) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(shield)) }]).PlayerBlockChance(1);
        int own = shield.Block!.Value;
        Assert.Equal((own, own + 5), (Block(false, 0), Block(true, 0)));
        Assert.Equal(((own * 140) / 100, (own + 5) * 140 / 100), (Block(false, 40), Block(true, 40)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(7)]
    public void Armour_breaks_by_the_physical_damage_dealt(int percent)
    {
        if (Off) return;
        const int Armour = 1_000_000;
        (int Broken, double Hit) Of(params (string, int)[] stats)
        {
            var s = Hits.World([Worn(ItemWorldPoe2.Plain("One Hand Mace"))], Hits.Level with { Armour = Armour });
            foreach (var (id, v) in Large.Concat(stats)) s.BonusPlayerStats[id] = v;
            var (damage, seconds) = ItemWorldPoe2.Attack(s, 1);
            return (Armour - s.MonsterArmour(0, 1 + seconds), damage);
        }
        const string Stat = "armour_break_physical_damage_%_dealt_as_armour_break";
        Assert.Equal(0, Of().Broken);
        var (broken, hit) = Of((Stat, percent));
        // A normal monster's armour breaks threefold.
        Assert.InRange(broken / 3.0, hit * percent / 100 - 1, hit * percent / 100 + 1);
        // Fire breaks none.
        var fire = Of((Stat, percent), ("attack_minimum_added_fire_damage", 10_000), ("attack_maximum_added_fire_damage", 10_000));
        Assert.Equal(broken, fire.Broken);
    }

    [Theory]
    [InlineData(65_000, true)]
    [InlineData(64_999, false)]
    public void Opening_blows_leech_their_share(int life, bool opening)
    {
        if (Off) return;
        var (s, _, damage) = Unique.Swing([], [.. Large, ("base_life_leech_from_physical_attack_damage_permyriad_on_opening_strike", 3000)], before: s => WornStats.SetMonsterLife(s, 0, life));
        if (opening) Assert.InRange(s.LeechLeft.Life, damage * 0.3 - 1.5, damage * 0.3 + 1.5);
        else Assert.Equal(0, s.LeechLeft.Life);
        // Physical damage alone: fire on the same blow leeches nothing more (little enough that the hit stays under the 40,000 leech counts).
        var (burning, _, more) = Unique.Swing([], [.. Large, ("base_life_leech_from_physical_attack_damage_permyriad_on_opening_strike", 3000),
            ("attack_minimum_added_fire_damage", 2_500), ("attack_maximum_added_fire_damage", 2_500)], before: s => WornStats.SetMonsterLife(s, 0, life));
        Assert.True(more > damage + 5000);
        Assert.Equal(s.LeechLeft.Life, burning.LeechLeft.Life, 0.01);
    }

    [Theory]
    [InlineData(9, 0)]
    [InlineData(10, 12)]
    [InlineData(25, 12)]
    public void Ten_combo_spent_at_once_recovers(int combo, int percent)
    {
        if (Off) return;
        var s = ItemWorldPoe2.World([]);
        s.BonusPlayerStats["recover_%_maximum_life_when_spending_at_least_10_combo"] = 12;
        s.BonusPlayerStats["recover_%_maximum_mana_when_spending_at_least_10_combo"] = 6;
        s.SetPools(life: 1, mana: 1);
        WornStats.Call(s, "TailwindOfCombo", combo, 0u, 1.0);
        Assert.Equal((1 + s.Sheet.MaximumLife * percent / 100, 1 + s.Sheet.MaximumMana * (percent / 2) / 100), (s.PlayerLife, s.PlayerMana));
    }

    [Fact]
    public void Iron_reflexes_from_a_rune_turns_evasion_into_armour()
    {
        if (Off) return;
        var boots = ItemWorldPoe2.Types.Values.First(t => t.ClassName == "Boots" && Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components) && t.Armour is { Evasion: > 20, Armour: 0 });
        InstanceSessionPoe2 World(bool rune) => ItemWorldPoe2.World([ItemWorldPoe2.Item(boots, sockets: rune
            ? [ItemWorldPoe2.Types.Values.First(t => t.Name == "Legacy of The Knight-errant").Hash] : null) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(boots)) }]);
        var (plain, iron) = (World(false), World(true));
        Assert.True(plain.PlayerEvasion(1) > 0);
        Assert.Equal((plain.PlayerArmour(1) + plain.PlayerEvasion(1), 0.0), (iron.PlayerArmour(1), iron.PlayerEvasion(1)));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void Spells_are_increased_for_every_hundred_of_life(int percent)
    {
        if (Off) return;
        double Hit(int life, int p)
        {
            var s = PlayerStatBenchPoe2.Strike(PlayerStatBenchPoe2.Plain, new Dictionary<string, int> { ["base_maximum_life"] = life, ["spell_damage_+%_per_100_max_life"] = p }, "FireballPlayer");
            hundreds = s.Session.Sheet.MaximumLife / 100;
            return s.Hit;
        }
        foreach (int life in new[] { 0, 1000 })
        {
            double plain = Hit(life, 0), with = Hit(life, percent);
            Assert.True(hundreds >= life / 100);
            Assert.InRange(with, plain * (1 + hundreds * percent / 100.0) - 2, plain * (1 + hundreds * percent / 100.0) + 2);
        }
    }
    int hundreds;

    // The unique that lets a two-handed mace be held in one hand is worn: a shield then goes beside the mace.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_worn_item_lets_a_shield_beside_a_two_handed_mace(bool worn)
    {
        if (Off) return;
        const string Stat = "can_wield_2h_axe_sword_mace_in_one_hand";
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var unique = ItemWorldPoe2.Uniques.All.First(u => u.Mods.Any(m => m.Stats.Any(x => x.Id == Stat)));
        var type = ItemWorldPoe2.Types[unique.Base];
        var mod = unique.Mods.First(m => m.Stats.Any(x => x.Id == Stat));
        Poe2Items.ItemType mace = ItemWorldPoe2.Plain("Two Hand Mace"), shield = ItemWorldPoe2.Plain("TowerShield");
        output.WriteLine($"{unique.Name} on {type.Name}");
        var s = ItemWorldPoe2.World([Worn(mace), ItemWorldPoe2.Item(shield),
            ItemWorldPoe2.Item(type, worn ? [new SavedMod(mod.Hash, [.. mod.Stats.Select(x => x.Max)])] : [], unique: true, word: unique.Word ?? 0)
                with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }]);
        Assert.Equal(worn, ItemWorldPoe2.PutOn(s, shield.Hash, Poe2Equipment.Offhand1Row, 1));
    }

    // The generator is ANSI C's: from 1 its first numbers are 16838, 5758 and 10113.
    [Fact]
    public void The_clients_generator_gives_its_known_numbers()
    {
        Assert.Equal((16838, 16838 % 128, 0), (Poe2Lcg.Below(32768, 1), Poe2Lcg.Below(100, 1), Poe2Lcg.Below(1, 7)));
        // Numbers past the bound are drawn again.
        Assert.All(Enumerable.Range(0, 2000), k => Assert.InRange(Poe2Lcg.Below(100, (uint)k), 0, 99));
    }

    // Two uses one after the other differ in their sequence, so the chance is met by some and not by others: about a third.
    [Theory]
    [InlineData(0)]
    [InlineData(33)]
    [InlineData(100)]
    public void Skills_keep_their_use_by_the_chance(int percent)
    {
        if (Off) return;
        int kept = 0;
        const int Uses = 300;
        var (s, at) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, new Dictionary<string, int> { ["base_chance_to_avoid_cooldown_%"] = percent }, "FrostBombPlayer");
        uint skill = InstanceGemsPoe2.GemSkillId(0);
        for (ushort sequence = 1; sequence <= Uses; sequence++) if ((bool)WornStats.Call(s, "AvoidsCooldown", skill, sequence)!) kept++;
        Assert.InRange(kept / (double)Uses, percent / 100.0 - 0.09, percent / 100.0 + 0.09);
        // In play: the use costs the skill its cooldown or does not.
        double t = at + 0.1;
        s.Tick(t);
        s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 205, 200), t);
        for (double end = t + 1.5; t < end; t += 1 / 30.0) s.Tick(t);
        if (percent is 0 or 100) Assert.Equal(percent == 0, s.CooldownEnds(skill) is not null);
    }

    // Each grenade explodes again half a second after its first explosion.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 2)]
    public void Grenades_explode_a_second_time(int percent, int times)
    {
        if (Off) return;
        var (s, at) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf("Crossbow") },
            new Dictionary<string, int> { ["grenade_skill_%_chance_to_explode_twice"] = percent }, "ExplosiveGrenadePlayer");
        double t = at + 0.1;
        s.Tick(t);
        var cell = s.MonsterCell(0, t);
        s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), cell.X, cell.Y), t);
        s.Handle(Convert.FromHexString("01AC00"), t + 0.02);
        var hits = new List<(double At, int Lost)>();
        int life = s.MonsterLife(0);
        for (double end = t + 8; t < end; t += 1 / 60.0)
        {
            s.Tick(t);
            if (life - s.MonsterLife(0) is > 0 and var lost) hits.Add((t, lost));
            life = s.MonsterLife(0);
        }
        output.WriteLine(string.Join(" ", hits));
        // An ignite burns between them, far below a hit.
        int most = hits.Count == 0 ? 0 : hits.Max(h => h.Lost);
        hits.RemoveAll(h => h.Lost * 2 < most);
        Assert.Equal(times, hits.Count);
        if (times == 2) Assert.InRange(hits[1].At - hits[0].At, 0.47, 0.53);
    }

    // Half the chance, over sixty grenades: each explodes once or twice, and three standard deviations round thirty twice.
    [Fact]
    public void Half_of_the_grenades_explode_a_second_time()
    {
        if (Off) return;
        const int Uses = 60;
        var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf("Crossbow") },
            Of(("grenade_skill_%_chance_to_explode_twice", 50), ("critical_strike_chance_+%", -100)), "ExplosiveGrenadePlayer");
        int full = s.MonsterLife(0), twice = 0;
        for (int n = 0; n < Uses; n++)
        {
            // Long enough for the cooldown.
            t = PlayerStatBenchPoe2.Play(s, t, t + 8);
            WornStats.SetMonsterLife(s, 0, full);
            var cell = s.MonsterCell(0, t);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), cell.X, cell.Y), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.02);
            var lost = new List<int>();
            int life = s.MonsterLife(0);
            for (double end = t + 6; t < end; t += 1 / 30.0)
            {
                s.Tick(t);
                if (life - s.MonsterLife(0) is > 0 and var hit) lost.Add(hit);
                life = s.MonsterLife(0);
            }
            Assert.NotEmpty(lost);
            int times = lost.Count(l => l * 3 >= lost.Max());
            Assert.InRange(times, 1, 2);
            if (times == 2) twice++;
        }
        output.WriteLine($"{twice} of {Uses}");
        Assert.InRange(twice, 18, 42);
    }

    static Dictionary<string, int> Of(params (string Stat, int Value)[] stats) => stats.ToDictionary(s => s.Stat, s => s.Value);

    // Against a monster with the ailment the hit is that of the same damage added without a condition; against another it adds nothing.
    [Theory]
    [InlineData("global_{0}_added_lightning_damage_vs_shocked_enemies", "global_{0}_added_lightning_damage", "shocked an enemy", true)]
    [InlineData("{0}_added_cold_damage_vs_chilled_enemies", "global_{0}_added_cold_damage", "chilled an enemy", true)]
    [InlineData("{0}_added_fire_damage_vs_ignited_enemies", "attack_{0}_added_fire_damage", "ignited an enemy", false)]
    public void Damage_is_added_against_an_ailment(string stat, string plain, string scene, bool spells)
    {
        if (Off) return;
        Dictionary<string, int> Adds(string id) => Of((string.Format(id, "minimum"), 4000), (string.Format(id, "maximum"), 4000));
        // The hit is the largest loss of life: an Ignite burns before it, and what the hit itself ignites burns after it.
        double Hit(PlayerStatBenchPoe2.Scene on, Dictionary<string, int>? with, string? gem)
        {
            var use = PlayerStatBenchPoe2.Strike(on, with, gem);
            double most = use.Hit;
            int life = use.Session.MonsterLife(0);
            for (double t = use.At; t < use.At + 1; t += 1 / 30.0)
            {
                use.Session.Tick(t);
                (most, life) = (Math.Max(most, life - use.Session.MonsterLife(0)), use.Session.MonsterLife(0));
            }
            return most;
        }
        foreach (string? gem in new[] { null, scene == "chilled an enemy" ? "SparkPlayer" : "IceNovaPlayer" })
        {
            var on = Unique.Scene(scene) with { Weapon = PlayerStatBenchPoe2.BaseOf("One Hand Mace") };
            double none = Hit(on, null, gem), added = Hit(on, Adds(stat), gem), same = Hit(on, Adds(plain), gem);
            output.WriteLine($"{gem ?? "attack"}: {none} {added} {same}");
            Assert.True(none > 0);
            Assert.Equal(same, added, 1.0);
            if (gem is null || spells) Assert.True(added > none + 1000);
            else Assert.Equal(none, added);
            var off = PlayerStatBenchPoe2.Plain with { Weapon = on.Weapon };
            Assert.Equal(Hit(off, null, gem), Hit(off, Adds(stat), gem));
        }
    }

    [Fact]
    public void Slows_have_no_potency_while_sprinting()
    {
        if (Off) return;
        int Slow(string scene, int stat)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(Unique.Scene(scene), Of(("slows_have_no_potency_on_you_while_sprinting", stat)));
            Assert.Equal(scene == "sprinting", s.Sprinting);
            s.HinderPlayer(t).ToList();
            return s.PlayerMovementSlow(t);
        }
        Assert.Equal((-30, 0), (Slow("sprinting", 0), Slow("sprinting", 1)));
        Assert.Equal(-30, Slow("plain", 1));
    }

    [Fact]
    public void Slows_are_stronger_for_four_seconds_after_a_charm()
    {
        if (Off) return;
        const string Stat = "slow_potency_+%_if_you_have_used_a_charm_recently";
        int Slow(string scene, int stat, double later)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(Unique.Scene(scene), Of((Stat, stat)));
            t = PlayerStatBenchPoe2.Play(s, t, t + later);
            s.HinderPlayer(t).ToList();
            return s.PlayerMovementSlow(t);
        }
        Assert.Equal((-30, -45), (Slow("a charm at work", 0, 1), Slow("a charm at work", 50, 1)));
        Assert.Equal((-30, -30), (Slow("a charm at rest", 50, 1), Slow("a charm at work", 50, 4.2)));
    }

    // With all the chance no infusion is taken, for six seconds after the Archon is lost.
    [Fact]
    public void Infusions_are_kept_for_six_seconds_after_a_lost_archon()
    {
        if (Off) return;
        InfusionPoe2[] all = [InfusionPoe2.Fire, InfusionPoe2.Cold, InfusionPoe2.Lightning];
        int Left(int chance, double? since)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, Of(("chance_to_not_consume_infusion_%_if_lost_archon_in_past_6_seconds", chance)), "IceNovaPlayer");
            if (since is { } ago)
            {
                s.GainArchon(InstanceSessionPoe2.ElementalArchon, t).ToList();
                s.LoseArchon(t).ToList();
                t = PlayerStatBenchPoe2.Play(s, t, t + ago);
            }
            foreach (var type in all) s.GainInfusion(type, 1, t).ToList();
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            PlayerStatBenchPoe2.Play(s, t, t + 2);
            return all.Sum(s.Infusions);
        }
        int taken = Left(0, 1);
        Assert.True(taken < 3);
        Assert.Equal(3, Left(100, 1));
        Assert.Equal(taken, Left(100, null));
        Assert.Equal(taken, Left(100, 6.1));
    }

    // A kept infusion was consumed all the same: what comes of consuming one comes, and the infusion stays.
    [Fact]
    public void A_kept_infusion_counts_as_consumed()
    {
        if (Off) return;
        (int Power, int Left) Cast(int chance, bool infused)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain,
                Of(("chance_to_not_consume_infusion_%", chance), ("gain_a_power_charge_when_you_consume_an_elemental_infusion", 1)), "IceNovaPlayer");
            if (infused) s.GainInfusion(InfusionPoe2.Cold, 1, t).ToList();
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.02);   // one cast
            t = PlayerStatBenchPoe2.Play(s, t + 0.02, t + 2);
            return (s.Charges(ChargeTypePoe2.Power, t), s.Infusions(InfusionPoe2.Cold));
        }
        Assert.Equal((0, 0), Cast(100, false));
        Assert.Equal((1, 0), Cast(0, true));
        Assert.Equal((1, 1), Cast(100, true));
    }

    // Half of the cost is life, for the skill of a corrupted gem alone.
    [Fact]
    public void Skills_of_corrupted_gems_cost_life()
    {
        if (Off) return;
        const string Stat = "skills_from_corrupted_gems_cost_life_instead_of_%_mana_cost";
        (int Life, int Mana) Paid(bool corrupted, int percent)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, Of((Stat, percent), ("no_mana_regeneration", 1), ("base_maximum_mana", 5000), ("base_maximum_life", 5000)), "FireballPlayer");
            Assert.Single(s.SkillSlots);
            if (corrupted)
            {
                var gems = (Dictionary<byte, Item>)SkillsEastWorldPoe2.Field(s, "_gemItems")!;
                gems[0] = s.SkillSlots[0].Item with { Corrupted = true };
                // The skill is made of its item, as on entering and after a currency (LoadGems, CraftSlottedGem).
                var skills = (SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)SkillsEastWorldPoe2.Field(s, "_gems")!;
                skills[0] = (skills[0].Gem.As(gems[0]), skills[0].Level);
            }
            s.Arrange("mana", t, "off");
            var (life, mana) = (s.PlayerLife, s.PlayerMana);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            return (life - s.PlayerLife, mana - s.PlayerMana);
        }
        var (_, cost) = Paid(true, 0);
        Assert.True(cost > 10);
        Assert.Equal((0, cost), Paid(false, 50));
        Assert.Equal(((int)Math.Round(cost / 2.0, MidpointRounding.AwayFromZero), cost / 2), Paid(true, 50));
    }

    // While the ring is worn: 30 % less Chaos Resistance, by a curse.
    [Fact]
    public void Despair_lies_on_its_wearer()
    {
        if (Off) return;
        var ring = Unique.Worn(ItemWorldPoe2.Plain("Ring"), ("you_are_cursed_with_despair", 1)) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(ItemWorldPoe2.Plain("Ring"))) };
        InstanceSessionPoe2 s = ItemWorldPoe2.World([ring]), bare = ItemWorldPoe2.World([Worn(ItemWorldPoe2.Plain("Ring"), ("base_chaos_damage_resistance_%", 0))]);
        foreach (var x in new[] { s, bare }) { x.Tick(1); x.Tick(1.1); }
        Assert.Equal([InstanceSessionPoe2.DespairCurse], s.PlayerCurses(1.1));
        Assert.Empty(bare.PlayerCurses(1.1));
        Assert.Equal(-30, s.PlayerResistance(Poe2DamageType.Chaos, 1.1) - bare.PlayerResistance(Poe2DamageType.Chaos, 1.1));
        Assert.Equal(0, s.PlayerResistance(Poe2DamageType.Fire, 1.1) - bare.PlayerResistance(Poe2DamageType.Fire, 1.1));
        ItemWorldPoe2.TakeOff(s, ItemWorldPoe2.RowOf(ItemWorldPoe2.Plain("Ring")), 1.2);
        s.Tick(1.3);
        Assert.Empty(s.PlayerCurses(1.3));
        Assert.Equal(bare.PlayerResistance(Poe2DamageType.Chaos, 1.3), s.PlayerResistance(Poe2DamageType.Chaos, 1.3));
    }

    // Two percent of the maximum life a second, inside the banner alone.
    [Fact]
    public void A_banner_regenerates_life()
    {
        if (Off) return;
        const double Seconds = 3;
        (int Gained, int Maximum) Life(int perMinute, bool planted)
        {
            var (s, t) = PlayerStatBenchPoe2.Bannered(PlayerStatBenchPoe2.Plain, Of(("base_banner_life_regeneration_rate_per_minute_%_to_apply", perMinute)));
            for (int k = 0; k < 200; k++) { t = PlayerStatBenchPoe2.Play(s, t, t + 0.51); WornStats.Call(s, "GainGlory", 0, t); }
            if (planted)
            {
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.FurtherSkillId(1), 0, 0), t);
                t = PlayerStatBenchPoe2.Play(s, t, t + 1);
                Assert.NotNull(s.WarBanner);
            }
            s.SetPools(life: s.Sheet.MaximumLife / 2);
            int before = s.PlayerLife;
            PlayerStatBenchPoe2.Play(s, t, t + Seconds);
            return (s.PlayerLife - before, s.Sheet.MaximumLife);
        }
        var (plain, maximum) = Life(0, true);
        Assert.Equal(maximum * 0.02 * Seconds, Life(120, true).Gained - plain, maximum * 0.02 * 0.05 + 1);
        Assert.Equal(Life(0, false), Life(120, false));
    }

    [Fact]
    public void Elemental_skills_have_a_higher_limit()
    {
        if (Off) return;
        // The most that stand while the skill is cast five times, one use a second.
        int Most(string gem, string standing, int value)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, Of(("elemental_skill_limit_+", value), ("base_cooldown_speed_+%", 900)), gem);
            s.Arrange("mana", t, "off");
            int most = 0;
            for (int use = 0; use < 5; use++)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.01);
                for (double end = t + 1; t < end; t += 1 / 30.0)
                {
                    s.Tick(t);
                    most = Math.Max(most, ((System.Collections.ICollection)typeof(InstanceSessionPoe2)
                        .GetField(standing, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!).Count);
                }
            }
            return most;
        }
        foreach (var (gem, standing) in new[] { ("FrostBombPlayer", "_frostBombs"), ("LivingBombPlayer", "_spellBombs") })
            Assert.Equal((gem, 1, 2, 3), (gem, Most(gem, standing, 0), Most(gem, standing, 1), Most(gem, standing, 2)));
        // The client is told Frost Bomb's.
        int Told(int value) => InstanceGemsPoe2.Skill(PlayerStatBenchPoe2.GemOf("FrostBombPlayer"), 1, 0, playerStats: Of(("elemental_skill_limit_+", value)))!
            .RecordStats!.Single(x => x.Key == Poe2SkillRecordStats.FrostBombLimitStat).Value;
        Assert.Equal((1, 2), (Told(0), Told(1)));
        int Added(string gem) => SupportsPoe2.Modifiers(PlayerStatBenchPoe2.GemOf(gem), [], Of(("elemental_skill_limit_+", 1))).LimitAdded;
        Assert.Equal((1, 0), (Added("OrbOfStormsPlayer"), Added("SummonSkeletalWarriorsPlayer")));
    }

    // The debuff of Essence Drain, and not the hit that inflicts it.
    [Fact]
    public void Damage_over_time_is_increased()
    {
        if (Off) return;
        (double Hit, double OverTime) Drain(int percent)
        {
            var use = PlayerStatBenchPoe2.Strike(PlayerStatBenchPoe2.Plain, Of(("damage_over_time_+%", percent)), "EssenceDrainPlayer", after: 0.5);
            int before = use.Session.MonsterLife(0);
            PlayerStatBenchPoe2.Play(use.Session, use.At, use.At + 2);
            return (use.Hit, before - use.Session.MonsterLife(0));
        }
        var (plain, more) = (Drain(0), Drain(80));
        Assert.True(plain.OverTime > 100);
        Assert.Equal(plain.Hit, more.Hit);
        Assert.Equal(1.8, more.OverTime / plain.OverTime, 0.02);
    }

    // All of a mace's damage once more as physical, or its physical damage as chaos; a spell gains nothing.
    [Theory]
    [InlineData("non_skill_base_all_damage_%_to_gain_as_physical_with_attacks")]
    [InlineData("non_skill_base_physical_damage_%_to_gain_as_chaos_with_attacks")]
    public void Attacks_gain_damage(string stat)
    {
        if (Off) return;
        Ratio(1.2, Mace([]), Mace([(stat, 20)]));
        double Spell(int value) => PlayerStatBenchPoe2.Strike(PlayerStatBenchPoe2.Plain, Of((stat, value)), "FireballPlayer").Hit;
        Assert.Equal(Spell(0), Spell(20));
    }

    // One percent for every three whole points of life that the skill costs.
    [Fact]
    public void Damage_is_gained_as_chaos_for_the_life_a_skill_costs()
    {
        if (Off) return;
        (double Hit, int Life) Fireball(int value)
        {
            var stats = Of(("non_skill_all_damage_%_to_gain_as_chaos_per_3_life_cost", value), ("base_skill_cost_life_instead_of_mana_%", 100), ("base_maximum_life", 5000));
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, stats, "FireballPlayer");
            s.Arrange("mana", t, "off");
            // The middle of every roll: the types a hit has draw from the same row, and one more would shift the others.
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            s.CombatRandom = s.AilmentRandom = new ItemWorldPoe2.Always(0.5);
            int life = s.PlayerLife, target = s.MonsterLife(0), most = 0;
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            int paid = life - s.PlayerLife;
            for (double at = t; at < t + 3; at += 1 / 30.0)
            {
                s.Tick(at);
                if (s.MonsterLife(0) != target) output.WriteLine($"{value} +{at - t:0.00}: {target - s.MonsterLife(0)}");
                (most, target) = (Math.Max(most, target - s.MonsterLife(0)), s.MonsterLife(0));
            }
            return (most, paid);
        }
        var (plain, with, ten) = (Fireball(0), Fireball(1), Fireball(10));
        Assert.True(plain.Life >= 9);
        Assert.Equal(plain.Life, with.Life);
        foreach (var (value, hit) in new[] { (1, with.Hit), (10, ten.Hit) })
            {
            // Both are whole numbers: half a point of the plain hit is that many times as much of the other, whose two types are rounded too.
            double times = 1 + value * (plain.Life / 3) / 100.0;
            Assert.InRange(hit, plain.Hit * times - times / 2 - 1, plain.Hit * times + times / 2 + 1);
        }
    }

    // Boots with it walk by the Spirit alone, whole fifteens of it, up to 40 %; the sprint still counts.
    [Fact]
    public void Movement_goes_by_the_spirit_alone()
    {
        if (Off) return;
        const string Stat = Poe2CharacterStats.MovementOnlyBySpirit;
        int Walk(int spirit, params (string, int)[] stats) =>
            PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, Of([("base_spirit", spirit), .. stats])).Session.Sheet.MovementPermyriad;
        int own = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain).Session.Sheet.Spirit;
        foreach (int total in new[] { 14, 15, 29, 30, 150, 599, 600, 900 })
        {
            if (total < own) continue;
            Assert.Equal(Math.Min(40, total / 15) * 100, Walk(total - own, (Stat, 1)));
            Assert.Equal(Math.Min(40, total / 15 * 2) * 100, Walk(total - own, (Stat, 2)));
        }
        Assert.Equal(3000, Walk(0, ("base_movement_velocity_+%", 30)));
        Assert.Equal(1000, Walk(150 - own, (Stat, 1), ("base_movement_velocity_+%", 30)));
        Assert.Equal(1000, Walk(150 - own, (Stat, 1), (Poe2CharacterStats.ArmourMovementStat, -500)));
        var sheet = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, Of(("base_spirit", 150 - own), (Stat, 1))).Session.Sheet;
        Assert.Equal(6000, sheet.MovementPermyriadWith(50));
        Assert.Equal(1000, (sheet with { MovementSlowPercent = -30 }).MovementPermyriad);
    }

    [Fact]
    public void Curses_on_the_player_last_shorter()
    {
        if (Off) return;
        const string Curse = InstanceSessionPoe2.EnfeebleCurse;
        double Seconds(int stat)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, Of(("self_curse_duration_+%", stat)));
            s.CursePlayer(Curse, 6, [("base_total_damage_+%_final", -10)], t).ToList();
            double from = t;
            while (s.HasBuff(s.PlayerId, Curse, t) && t < from + 12) t = PlayerStatBenchPoe2.Play(s, t, t + 0.05);
            return t - from;
        }
        Assert.InRange(Seconds(0), 5.9, 6.11);
        Assert.InRange(Seconds(-50), 2.9, 3.11);
        Assert.InRange(Seconds(50), 8.9, 9.11);
        Assert.Equal(0, Seconds(-100));
        // An aura's curse has no end: a shorter one has none either, and none holds at all without a duration.
        bool Aura(int stat)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, Of(("self_curse_duration_+%", stat)));
            s.CursePlayer(Curse, double.PositiveInfinity, [("base_total_damage_+%_final", -10)], t).ToList();
            return s.HasBuff(s.PlayerId, Curse, PlayerStatBenchPoe2.Play(s, t, t + 20));
        }
        Assert.Equal((true, true, false), (Aura(0), Aura(-50), Aura(-100)));
    }

    [Fact]
    public void The_player_cannot_be_hindered()
    {
        if (Off) return;
        int Slow(int stat, bool maim)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain, Of(("you_cannot_be_hindered", stat)));
            (maim ? s.MaimPlayer(t) : s.HinderPlayer(t)).ToList();
            return s.PlayerMovementSlow(t);
        }
        Assert.Equal((-30, 0), (Slow(0, false), Slow(1, false)));
        Assert.True(Slow(0, true) < 0);
        Assert.Equal(Slow(0, true), Slow(1, true));
    }

    // Each projectile rolls for it: just under the chance it forks, just over it does not; a spell's as an arrow.
    [Theory]
    [InlineData(0.10, true)]
    [InlineData(0.16, false)]
    public void Projectiles_fork_by_chance(double roll, bool forks)
    {
        if (Off) return;
        const string Stat = ProjectileContinuationPoe2.ForkChance;
        InstanceSessionPoe2 Used(string gem, int stat, out double t)
        {
            var scene = PlayerStatBenchPoe2.Plain;
            if (gem != "FireballPlayer") scene = scene with { Weapon = PlayerStatBenchPoe2.BaseOf("Bow") };
            (var s, t) = PlayerStatBenchPoe2.Enter(scene, Of((Stat, stat)), gem);
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
            s.CombatRandom = s.AilmentRandom = new ItemWorldPoe2.Always(roll);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            return s;
        }
        int Arrow(int stat)
        {
            var s = Used("LightningArrowPlayer", stat, out double t);
            for (double end = t + 3; t < end; t = PlayerStatBenchPoe2.Play(s, t, t + 1 / 60.0)) if (s.ArrowForks is [var left, ..]) return left;
            throw new InvalidOperationException("no arrow");
        }
        Assert.Equal((0, forks ? 1 : 0, 1), (Arrow(0), Arrow(15), Arrow(100)));
        int Sent(int stat)
        {
            var s = Used("FireballPlayer", stat, out double t);
            int n = 0;
            for (double at = t; at < t + 3; at += 1 / 30.0) n += s.Tick(at).Count;
            return n;
        }
        var (without, with, always) = (Sent(0), Sent(15), Sent(100));
        Assert.NotEqual(without, always);     // what flies on is sent otherwise than what bursts
        Assert.Equal(forks ? always : without, with);
    }

    // For four seconds after a block by the raised shield; a block by chance alone gives nothing.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_block_maximum_is_higher_after_a_blocking_skill(bool raised)
    {
        if (Off) return;
        (int Before, int After, int Later) Chance(int stat)
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Scenes["blocking all"] with { Foe = new(100, SwingMs: 1000) },
                Of(("additional_block_%", 500), ("base_maximum_life", 100_000), ("additional_maximum_block_%_if_blocked_with_active_block_recently", stat)));
            s.CombatRandom = new ItemWorldPoe2.Always(0.2);     // under the most block chance of 50 %
            int before = s.PlayerBlockChance(t);
            if (raised) s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.BlockingSkillId, 5, 0), t);     // towards the monster
            for (double end = t + 10; t < end && s.LastDefence != InstanceSessionPoe2.DefenceOutcome.Blocked;) t = PlayerStatBenchPoe2.Play(s, t, t + 1 / 30.0);
            Assert.Equal(InstanceSessionPoe2.DefenceOutcome.Blocked, s.LastDefence);
            return (before, s.PlayerBlockChance(t), s.PlayerBlockChance(t + 4.1));
        }
        var plain = Chance(0);
        Assert.Equal((plain.Before, plain.Before), (plain.After, plain.Later));
        Assert.Equal((plain.Before, plain.Before + (raised ? 5 : 0), plain.Before), Chance(5));
    }

    // Forty percent of the other two attributes' requirement becomes this one's; what an own mod adds stays its own.
    [Theory]
    [InlineData("strength")]
    [InlineData("dexterity")]
    [InlineData("intelligence")]
    public void Requirements_are_converted(string to)
    {
        if (Off) return;
        string stat = $"local_requirements_%_to_convert_to_{to}";
        var rune = ItemWorldPoe2.Types.Values.First(t => t.Socketable?.Effects.Any(e => e.Stats.Any(x => x.Id == stat)) == true);
        int[] Needs(Item item, Poe2Items.ItemType type) => Poe2ItemProperties.Requirements(item, type, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques,
            ItemWorldPoe2.Types.Values.ToDictionary(t => t.Hash)) is var r ? [r.Strength, r.Dexterity, r.Intelligence] : [];
        int which = Array.IndexOf(["strength", "dexterity", "intelligence"], to), n = 0;
        foreach (var type in new[] { "One Hand Mace", "Bow", "Body Armour", "Shield", "Buckler", "Gloves" }
            .SelectMany(c => ItemWorldPoe2.Types.Values.Where(t => t.ClassName == c && Poe2Items.IsGeneralGearBase(t) && t.Requirements is not null)))
        {
            var plain = Poe2Items.Create(type);
            int value = Poe2ItemProperties.SocketedStats(rune, type).First(x => x.Id == stat).Value;
            Assert.Equal(40, value);
            var had = Needs(plain, type);
            var now = Needs(plain with { Sockets = [new ItemSocket(default, Poe2Items.Create(rune))] }, type);
            for (int i = 0; i < 3; i++)
                Assert.Equal(i == which ? had[i] + (had.Sum() - had[i]) * 40 / 100 : had[i] * 60 / 100, now[i]);
            n++;
        }
        Assert.True(n > 20);
    }

    // ---- What a socketed augment gives its weapon ----

    static Poe2Items.ItemType Augment(string stat) =>
        ItemWorldPoe2.Types.Values.First(t => t.Socketable?.Effects.Any(e => e.Stats.Any(x => x.Id == stat)) == true);

    // A plain weapon of the first class whose entry has the stat.
    static Poe2Items.ItemType HostOf(string stat) => new[] { "One Hand Mace", "Two Hand Mace", "Spear", "Warstaff", "Bow", "Crossbow" }.Select(ItemWorldPoe2.Plain)
        .First(t => Poe2ItemProperties.SocketedStats(Augment(stat), t).Any(x => x.Id == stat));

    static SavedItem Socketed(Poe2Items.ItemType type, params Poe2Items.ItemType[] augments) => ItemWorldPoe2.Item(type, [])
        with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)), Craft = new SavedCraft(Sockets: [.. augments.Select(a => a.Hash)]) };

    static int Given(string stat, Poe2Items.ItemType host) => Poe2ItemProperties.SocketedStats(Augment(stat), host).First(x => x.Id == stat).Value;

    static int SwingOf(InstanceSessionPoe2 s, double at, double roll)
    {
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
        return ItemWorldPoe2.Attack(s, at).Damage;
    }

    [Fact]
    public void A_weapon_adds_cold_by_the_maximum_mana()
    {
        if (Off) return;
        const string Low = "local_attacks_have_added_min_cold_damage_equal_to_%_of_maximum_mana", High = "local_attacks_have_added_max_cold_damage_equal_to_%_of_maximum_mana";
        var mace = HostOf(High);
        (int, int) Hit(bool with, double roll)
        {
            var s = Hits.World([with ? Socketed(mace, Augment(High)) : Socketed(mace)], Hits.Level, chance: 0.5);
            s.Tick(0.5);
            return (SwingOf(s, 1, roll), s.Sheet.MaximumMana);
        }
        foreach (var (stat, roll) in new[] { (Low, 0.0), (High, 0.999999) })
        {
            var ((plain, _), (with, mana)) = (Hit(false, roll), Hit(true, roll));
            Assert.True(mana > 100 && Given(stat, mace) > 0);
            double dealt = mana * Given(stat, mace) / 100 * PlainAttackPoe2.Grown;     // the attack's share of what is added
            Assert.InRange(with - plain, dealt - 1, dealt + 1);
        }
    }

    // A Rare monster has a power of five: nothing at the first hit, then five however often it was hit; that of others hit is added, never over
    // the most; gone after twenty seconds.
    [Fact]
    public void A_weapon_gains_cold_by_the_power_it_hit()
    {
        if (Off) return;
        const string Stat = "local_maximum_added_cold_damage_equal_to_total_monster_power_of_enemies_hit_in_past_20_seconds_up_to_X";
        var mace = HostOf(Stat);
        int power = (int)Poe2FlaskRules.MonsterPower(MonsterRarity.Rare), most = Given(Stat, mace);
        // `others`: so many more enemies of the same power were hit after the second blow.
        int[] Hit(bool with, double roll, int others = 0)
        {
            var s = Hits.World([with ? Socketed(mace, Augment(Stat)) : Socketed(mace)], Hits.Level, MonsterRarity.Rare, chance: 0.5);
            return [.. new double[] { 1, 3, 5, 45 }.Select(at =>
            {
                if (at == 5) for (int k = 1; k <= others; k++) ((Dictionary<int, (double At, int Power)>)WornStats.Get(s, "_coldPowerHit")!)[k] = (at - 1, power);
                return SwingOf(s, at, roll);
            })];
        }
        var plain = Hit(false, 0.999999);
        int[] Gained(int others) => [.. Hit(true, 0.999999, others).Zip(plain, (a, b) => a - b)];
        // The attack deals its share of what is added.
        void Is(int[] expected, int[] gained) => Assert.All(expected.Zip(gained), x => Assert.InRange(x.Second, x.First * PlainAttackPoe2.Grown - 1, x.First * PlainAttackPoe2.Grown + 1));
        Assert.True(8 * power > most && most > 2 * power);
        Is([0, power, power, 0], Gained(0));
        Is([0, power, 2 * power, 0], Gained(1));
        Is([0, power, most, 0], Gained(8));
        Assert.Equal(Hit(false, 0), Hit(true, 0));
    }

    [Fact]
    public void A_weapon_rolls_only_the_ends_of_its_physical_damage()
    {
        if (Off) return;
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        int Hit(bool with, Random random)
        {
            var s = Hits.World([with ? Socketed(mace, Augment("local_physical_damage_roll_always_min_or_max")) : Socketed(mace)], Hits.Level, chance: 0.5);
            WornStats.Set(s, "_random", random);
            return ItemWorldPoe2.Attack(s, 1).Damage;
        }
        var (low, high) = (Hit(false, new ItemWorldPoe2.Always(0)), Hit(false, new ItemWorldPoe2.Always(0.999999)));
        Assert.True(high > low + 3);
        var (plain, ends) = (Enumerable.Range(1, 40).Select(k => Hit(false, new Random(k))).ToList(), Enumerable.Range(1, 40).Select(k => Hit(true, new Random(k))).ToList());
        Assert.Contains(plain, d => d > low + 1 && d < high - 1);
        Assert.All(ends, d => Assert.True(Math.Abs(d - low) <= 1 || Math.Abs(d - high) <= 1, $"{d} of {low} to {high}"));
        Assert.InRange(ends.Count(d => Math.Abs(d - high) <= 1), 10, 30);
    }

    [Fact]
    public void A_weapon_gives_ward_by_its_maximum_damage()
    {
        if (Off) return;
        const string Stat = "local_socketable_%_maximum_weapon_damage_to_gain_as_maximum_ward";
        var mace = HostOf(Stat);
        int Ward(params Poe2Items.ItemType[] augments) => ItemWorldPoe2.World([Socketed(mace, augments)]).Sheet.MaximumWard;
        Assert.Equal((0, mace.Weapon!.MaximumDamage * Given(Stat, mace) / 100), (Ward(), Ward(Augment(Stat))));
        Assert.True(Ward(Augment(Stat)) > 0);
    }

    // Each Rune in what is worn counts, not a Soul Core and not an Idol; attacks and spells.
    [Fact]
    public void Damage_is_gained_for_every_socketed_rune()
    {
        if (Off) return;
        const string Stat = "non_skill_base_all_damage_%_to_gain_as_random_element_per_socketed_rune";
        var (mace, body) = (ItemWorldPoe2.Plain("One Hand Mace"), ItemWorldPoe2.Plain("Body Armour"));
        Poe2Items.ItemType Kind(string kind) => ItemWorldPoe2.Types.Values.Where(t => t.Socketable?.Type == kind)
            .First(t => Poe2ItemProperties.SocketedStats(t, body) is [_, ..] of
                && !of.Any(x => new[] { "damage", "attack", "critical", "gain", "strength", "attributes" }.Any(x.Id.Contains)));
        int Hit(int each, params string[] kinds)
        {
            var s = Hits.World([Socketed(mace), Socketed(body, [.. kinds.Select(Kind)])], Hits.Level, chance: 0.5);
            foreach (var (id, v) in Large) s.BonusPlayerStats[id] = v;
            s.BonusPlayerStats[Stat] = each;
            return SwingOf(s, 1, 0.5);
        }
        int plain = Hit(0, "Rune", "Rune");
        Ratio(1.2, plain, Hit(10, "Rune", "Rune"));
        Ratio(1.1, plain, Hit(10, "Rune", "SoulCore"));
        Ratio(1, plain, Hit(10, "SoulCore", "Idol"));
        Ratio(1, plain, Hit(10));
    }

    // The idol that says so gives the others in the item their bonded stats, itself none.
    [Fact]
    public void Other_idols_give_their_bonded_stats()
    {
        if (Off) return;
        const string Stat = "local_non_fox_idols_gain_additional_socketable_mods";
        var fox = Augment(Stat);
        var byHash = ItemWorldPoe2.Types.Values.ToDictionary(t => t.Hash);
        int n = 0;
        foreach (string word in new[] { "Helmet", "Gloves", "Boots", "Body Armour", "One Hand Mace", "Bow" })
        {
            var host = ItemWorldPoe2.Plain(word);
            if (!Poe2ItemProperties.SocketedStats(fox, host).Any(x => x.Id == Stat)) continue;
            List<(string, int)> Of(params Poe2Items.ItemType[] guests) => [.. Poe2ItemProperties.Stats(Poe2Items.Create(host)
                with { Sockets = [.. guests.Select(g => new ItemSocket(default, Poe2Items.Create(g)))] }, host, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques, byHash).Order()];
            foreach (var guest in ItemWorldPoe2.Types.Values.Where(t => t.Socketable is not null && t != fox))
            {
                var bonded = Poe2ItemProperties.SocketedStats(guest, host, bonded: true).Select(x => (x.Id, x.Value)).ToList();
                if (bonded.Count == 0) continue;
                bool idol = guest.Socketable!.Type == "Idol";
                Assert.Equal([.. Of(guest).Concat(Of(fox)).Concat(idol ? bonded : []).Order()], Of(guest, fox));
                if (idol) n++;
            }
        }
        Assert.True(n > 5, $"{n}");
    }

    [Fact]
    public void Remnant_skills_reserve_less_and_others_the_same()
    {
        if (Off) return;
        double Of25(string gem) => Poe2PassiveStats.ReservationEfficiency(Of(("reservation_efficiency_+%_of_remnant_skills", 25)), PlayerStatBenchPoe2.GemOf(gem).Effect.Types);
        Assert.Equal((1.25, 1.0), (Of25("GrimFeastPlayer"), Of25("HeraldOfIcePlayer")));
    }

    // Armour takes the same off the hit with and without the stat; that share comes back.
    [Fact]
    public void Prevented_physical_damage_is_recouped()
    {
        if (Off) return;
        (int Prevented, int Recouped) Hit(int value, int armour)
        {
            var scene = PlayerStatBenchPoe2.Plain with { Foe = new(1000, SwingMs: 60_000) };
            var (s, t) = PlayerStatBenchPoe2.Enter(scene, Of(("physical_damage_prevented_recouped_as_life_%", value), ("base_maximum_life", 20_000), ("base_physical_damage_reduction_rating", armour)));
            int full = s.PlayerLife;
            for (double end = t + 200; t < end && s.PlayerLife >= full;) t = PlayerStatBenchPoe2.Play(s, t, t + 1 / 30.0);
            int low = s.PlayerLife;
            Assert.True(low < full);
            PlayerStatBenchPoe2.Play(s, t, t + 10);
            return (1000 - (full - low), s.PlayerLife - low);
        }
        var with = Hit(50, 5000);
        Assert.True(with.Prevented > 100);
        Assert.InRange(with.Recouped, with.Prevented * 0.5 - 2, with.Prevented * 0.5 + 2);
        Assert.Equal(0, Hit(0, 5000).Recouped);
        Assert.InRange(Hit(50, 0).Recouped, 0, 1);
    }

    // The life the attack costs is added to its physical damage: twice the share adds twice as much, without a life cost nothing.
    [Fact]
    public void Attacks_add_a_share_of_their_life_cost()
    {
        if (Off) return;
        const string Stat = "attack_added_physical_damage_%_of_life_cost";
        double Slam(int value, bool life) => PlayerStatBenchPoe2.Strike(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf(5) },
            Of((Stat, value), ("base_skill_cost_life_instead_of_mana_%", life ? 100 : 0), ("base_maximum_life", 5000)), "EarthquakePlayer").Hit;
        double none = Slam(0, true), some = Slam(1000, true), twice = Slam(2000, true);
        Assert.True(some > none);
        Assert.InRange((twice - none) / (some - none), 1.97, 2.03);
        Assert.Equal(Slam(0, false), Slam(1000, false));
    }

    // Ancestral Bond: twice the totems, 75 Spirit each, and none without the Spirit; a totem that needs charges needs none.
    [Fact]
    public void Ancestral_Bond_doubles_the_totems_for_spirit()
    {
        if (Off) return;
        (int Totems, int Reserved) Placed(int bond, int spirit, string gem = "ShockwaveTotemPlayer")
        {
            var (s, t) = PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf(5) },
                Of(("keystone_ancestral_bond", bond), ("totem_duration_+%", 1000)), gem);
            s.BonusSpirit += spirit - s.SpiritMaximum;
            int before = s.SpiritReserved;
            for (int k = 0; k < 5; k++)
            {
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 205, 200 + k), t);
                t = PlayerStatBenchPoe2.Play(s, t, t + 2);
            }
            return (s.MinionIds.Count, s.SpiritReserved - before);
        }
        var plain = Placed(0, 1000);
        Assert.True(plain.Totems > 0);
        Assert.Equal(0, plain.Reserved);
        Assert.Equal((plain.Totems * 2, plain.Totems * 150), Placed(1, 1000));
        Assert.Equal((1, 75), Placed(1, 100));
        // Asked of the rule alone: this server has no Ancestral Warrior Totem to place yet.
        bool Refused(int bond) => PlayerStatBenchPoe2.Enter(PlayerStatBenchPoe2.Plain with { Weapon = PlayerStatBenchPoe2.BaseOf(5) }, Of(("keystone_ancestral_bond", bond)), "AncestralWarriorTotemPlayer")
            is var (s, t) && (bool)WornStats.Call(s, "ChargesRefused", InstanceGemsPoe2.GemSkillId(0), t)!;
        Assert.Equal((true, false), (Refused(0), Refused(1)));
    }
}
