using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What unique weapons and off-hand items change in the rules of the character (InstanceSessionPoe2.UniqueWeaponRules): each
/// with the stat and without it, by the amount its text says.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponRulesPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static (string, int)[] Added(string type, int amount) => [($"attack_minimum_added_{type}_damage", amount), ($"attack_maximum_added_{type}_damage", amount)];
    static readonly (string, int) NoCritical = ("critical_strike_chance_+%", -100);

    // One use of a gem on the plain target with every roll the same, or of the weapon's own attack.
    static double Hit(string? gem, string? weapon, params (string, int)[] stats) =>
        Bench.Strike(Bench.Scenes["plain"] with { Roll = 0.4, Weapon = weapon }, Stats([NoCritical, .. stats]), gem).Hit;

    static string WeaponOf(int wieldable) => PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == wieldable && Poe2Items.IsGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id;

    // ---- Damage by the kind of skill ----

    // What a hit of the skill leaves of its types: read from the calculators' inputs.
    static Dictionary<string, int> Inputs(string gem, params (string, int)[] stats)
    {
        var (s, _) = Bench.Enter(Bench.Scenes["plain"], Stats(stats), gem);
        var g = Bench.GemOf(gem);
        var t = stats.ToDictionary(x => x.Item1, x => x.Item2);
        WornStats.Call(s, "AddSkillGains", t, g, g.Effect.Types);
        return t;
    }

    [Theory]
    [InlineData("unique_sword_physical_damage_with_sword_skills_%_to_convert_to_chaos", "FlameSlicePlayer", "EarthquakePlayer", "non_skill_base_physical_damage_%_to_convert_to_chaos")]
    [InlineData("unique_mace_fire_damage_with_mace_skills_%_to_convert_to_cold", "EarthquakePlayer", "FlameSlicePlayer", "non_skill_base_fire_damage_%_to_convert_to_cold")]
    [InlineData("non_skill_physical_damage_%_to_convert_to_fire_with_bear_skills", "BearMaulPlayer", "WolfShredPlayer", "non_skill_base_physical_damage_%_to_convert_to_fire")]
    [InlineData("wolf_and_ice_fragment_non_skill_base_all_damage_%_to_convert_to_lightning", "WolfShredPlayer", "BearMaulPlayer", "non_skill_base_cold_damage_%_to_convert_to_lightning")]
    public void A_kind_of_skill_converts_its_damage(string stat, string with, string other, string converts)
    {
        if (Off) return;
        Assert.Equal(73, Inputs(with, (stat, 73)).GetValueOrDefault(converts));
        Assert.Equal(0, Inputs(other, (stat, 73)).GetValueOrDefault(converts));
        Assert.Equal(83, Inputs(with, (stat, 73), (converts, 10)).GetValueOrDefault(converts));
    }

    // Converted damage does the same whole hit on a monster without resistances; what tells the types apart is a resistance.
    [Fact]
    public void A_mace_skills_fire_damage_meets_the_cold_resistance()
    {
        if (Off) return;
        const string Stat = "unique_mace_fire_damage_with_mace_skills_%_to_convert_to_cold";
        int Of(string type, params (string, int)[] player)
        {
            var s = Hits.World([Mace()], Hits.Level, monsterStats: ($"base_{type}_damage_resistance_%", 60));
            foreach (var (id, v) in ((string, int)[])[.. Added("fire", 1000), .. player]) s.BonusPlayerStats[id] = v;
            return ItemWorldPoe2.Attack(s, 1).Damage;
        }
        // The mace's own attack is a mace skill.
        Assert.True(Of("cold") - Of("cold", (Stat, 100)) > 500);
        Assert.True(Of("fire", (Stat, 100)) - Of("fire") > 500);
        Assert.Equal(Of("fire", (Stat, 100)), Of("cold"));
    }

    static SavedItem Mace(params (string, int)[] local) => Worn("One Hand Mace", local);

    static SavedItem Worn(string className, params (string Stat, int Value)[] stats)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var type = ItemWorldPoe2.Plain(className);
        var item = ItemWorldPoe2.Item(type);
        if (stats.Length > 0)
        {
            var (unique, mod) = (from u in ItemWorldPoe2.Uniques.All from m in u.Mods where u.Word is not null && stats.All(s => m.Stats.Any(x => x.Id == s.Stat)) select (u, m)).First();
            item = ItemWorldPoe2.Item(type, [new SavedMod(mod.Hash, [.. mod.Stats.Select(x => stats.FirstOrDefault(s => s.Stat == x.Id).Value)])], unique: true, word: unique.Word);
        }
        return item with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    [Fact]
    public void Spells_that_are_not_channelled_gain_by_the_maximum_life()
    {
        if (Off) return;
        const string Damage = "spell_damage_+%_per_100_max_life_with_non_channelling_skills", Chance = "spell_critical_strike_chance_+%_per_100_max_life_with_non_channelling_skills";
        var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats((Damage, 6), (Chance, 3)), "IceNovaPlayer");
        int hundreds = s.Sheet.MaximumLife / 100;
        Assert.True(hundreds >= 5);
        Assert.Equal(Hit("IceNovaPlayer", null, ("spell_damage_+%", 6 * hundreds)), Hit("IceNovaPlayer", null, (Damage, 6)));
        Assert.True(Hit("IceNovaPlayer", null, (Damage, 6)) > Hit("IceNovaPlayer", null) * 1.2);
        Assert.Equal(3 * hundreds, Inputs("IceNovaPlayer", (Chance, 3)).GetValueOrDefault("spell_critical_strike_chance_+%"));
        Assert.Equal(0, Inputs("IncineratePlayer", (Chance, 3)).GetValueOrDefault("spell_critical_strike_chance_+%"));
        Assert.Equal(0, Inputs("IncineratePlayer", (Damage, 6)).GetValueOrDefault("spell_damage_+%"));
    }

    [Fact]
    public void Spells_that_are_not_channelled_cost_a_share_of_the_maximum_life_too()
    {
        if (Off) return;
        int Spent(string gem, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(stats), gem);
            s.Arrange("mana", t, "off");
            int before = s.PlayerLife;
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 210, 200), t + 0.1);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.11);
            int least = s.PlayerLife;
            for (double end = t + 1.5; t < end; t += 1 / 30.0) { s.Tick(t + 0.1); least = Math.Min(least, s.PlayerLife); }
            return before - least;
        }
        const string Stat = "base_life_cost_+_with_non_channelling_spells_%_maximum_life";
        int life = Bench.Enter(Bench.Scenes["plain"], Stats((Stat, 6)), "IceNovaPlayer").Session.Sheet.MaximumLife;
        Assert.Equal(life * 6 / 100, Spent("IceNovaPlayer", (Stat, 6)));
        Assert.Equal((0, 0), (Spent("IceNovaPlayer"), Spent("IncineratePlayer", (Stat, 6))));
    }

    [Fact]
    public void Damage_is_gained_as_fire_by_the_chance_to_block()
    {
        if (Off) return;
        const string Stat = "non_skill_all_damage_%_to_gain_as_fire_+_per_1%_attack_block_chance";
        (double Hit, int Block) Of(params (string, int)[] stats)
        {
            var use = Bench.Strike(Bench.Scenes["plain"] with { Roll = 0.4, Weapon = WeaponOf(5), OffHand = ItemWorldPoe2.Plain("TowerShield").Id }, Stats([NoCritical, ("global_no_attribute_requirements", 1), .. Added("physical", 1000), .. stats]), null);
            return (use.Hit, use.Session.PlayerBlockChance(use.At));
        }
        var (plain, block) = Of();
        Assert.True(block > 10);
        Assert.Equal(plain * (1 + block / 100.0), Of((Stat, 1)).Hit, 2.01);
    }

    [Fact]
    public void Increased_minion_damage_raises_the_players_too()
    {
        if (Off) return;
        const string Stat = "minion_damage_increases_and_reductions_also_affects_you";
        Assert.Equal(Hit(null, WeaponOf(5), ("damage_+%", 80)), Hit(null, WeaponOf(5), ("minion_damage_+%", 80), (Stat, 1)));
        Assert.Equal(Hit(null, WeaponOf(5)), Hit(null, WeaponOf(5), ("minion_damage_+%", 80)));
    }

    // ---- By the target ----

    [Fact]
    public void Hits_on_frozen_monsters_gain_cold_damage()
    {
        if (Off) return;
        const string Stat = "non_skill_all_damage_%_to_gain_as_cold_vs_frozen_enemies";
        int Of(bool frozen, params (string, int)[] stats) => Low.Swing([], [NoCritical, .. Added("physical", 1000), .. stats], before: s => { if (frozen) East.Freeze(s, 0, 30); }).Damage;
        Assert.Equal(Of(true) * 1.2, Of(true, (Stat, 20)), 1.01);
        Assert.Equal(Of(false), Of(false, (Stat, 20)));
        double Spell(bool frozen, params (string, int)[] stats) => Bench.Strike(Bench.Scenes["plain"] with { Roll = 0.4, Before = (s, t) => { if (frozen) East.Freeze(s, 0, 30); return t; } }, Stats([NoCritical, .. stats]), "FireballPlayer").Hit;
        Assert.Equal(Spell(true) * 1.2, Spell(true, (Stat, 20)), 2.01);
        Assert.Equal(Spell(false), Spell(false, (Stat, 20)));
    }

    // Enfeeble and Despair cast on the target, with these stats.
    static (InstanceSessionPoe2 S, double At) Cursed(params (string, int)[] stats)
    {
        var (s, t) = Bench.Enter(Bench.Scenes["plain"] with { Also = "TemporalChainsPlayer" }, Stats(stats), "EnfeeblePlayer");
        foreach (uint k in new[] { 0u, 1u })
        {
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId((int)k), s.MonsterId(0), 205, 200), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
            t = Bench.Play(s, t + 0.05, t + 2.5);
        }
        return (s, t);
    }

    [Fact]
    public void Curses_of_no_magnitude_stay_beside_each_other_and_feed_the_spells()
    {
        if (Off) return;
        var (one, t1) = Cursed();
        Assert.Single(one.MonsterDebuffs(0, t1));
        Assert.True(one.MonsterActionSpeed(0, t1) < 1);
        var (both, t2) = Cursed(("curse_ignores_curse_limit", 1));
        Assert.Equal(2, both.MonsterDebuffs(0, t2).Count);
        Assert.True(both.MonsterDamageMore(0, t2) < 1 && both.MonsterActionSpeed(0, t2) < 1);
        var (none, t3) = Cursed(("curse_ignores_curse_limit", 1), ("coil_of_undoing_curse_magnitude_+%_final", -100));
        Assert.Equal((2, 1.0, 1.0), (none.MonsterDebuffs(0, t3).Count, none.MonsterDamageMore(0, t3), none.MonsterActionSpeed(0, t3)));
        // The gains for two curses, one and none.
        List<(string Stat, int Value)> Gains(InstanceSessionPoe2 s, double t, bool spell) => (List<(string, int)>)WornStats.Call(s, "TargetGains", 0, spell, t)!;
        (string, int)[] gains = [("spells_gain_%_of_damage_as_extra_chaos_per_curse_on_target", 23), ("spells_gain_%_of_damage_as_extra_phys_per_curse_on_target", 31)];
        var (two, t4) = Cursed([("curse_ignores_curse_limit", 1), .. gains]);
        Assert.Equal([("non_skill_base_all_damage_%_to_gain_as_chaos", 46), ("non_skill_base_all_damage_%_to_gain_as_physical", 62)], Gains(two, t4, true));
        Assert.Empty(Gains(two, t4, false));
        Assert.Empty(Gains(both, t2, true));
        var (single, t5) = Cursed(gains);
        Assert.Equal(23, Gains(single, t5, true)[0].Value);
        double Spell(bool cursed, params (string, int)[] stats) => Bench.Strike(Bench.Scenes["plain"] with { Roll = 0.4, Also = "EnfeeblePlayer", Before = (s, t) =>
        {
            if (!cursed) return t;
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 205, 200), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
            return Bench.Play(s, t + 0.05, t + 2.5);
        } }, Stats([NoCritical, .. stats]), "FireballPlayer").Hit;
        double plain = Spell(true);
        Assert.Equal(plain * 1.5, Spell(true, ("spells_gain_%_of_damage_as_extra_chaos_per_curse_on_target", 20), ("spells_gain_%_of_damage_as_extra_phys_per_curse_on_target", 30)), 3.01);
        Assert.Equal(Spell(false), Spell(false, gains));
    }

    // ---- Projectiles that pierced ----

    [Fact]
    public void Each_pierced_monster_raises_the_projectiles_damage_and_critical_chance()
    {
        if (Off) return;
        int[] Of(double roll, params (string, int)[] player)
        {
            var s = ItemWorldPoe2.World([Worn("Bow")], monsters: ItemWorldPoe2.Dummies(Hits.Level, (215, 200), (225, 200), (235, 200)));
            s.CombatRandom = new ItemWorldPoe2.Always(roll);
            foreach (var (id, v) in ((string, int)[])[.. Added("fire", 1000), ("base_chance_to_pierce_%", 200), .. player]) s.BonusPlayerStats[id] = v;
            double t = 1 + ItemWorldPoe2.Attack(s, 1, x: 215).Seconds;
            Bench.Play(s, t, t + 2);
            return [.. Enumerable.Range(0, 3).Select(i => 100_000_000 - s.MonsterLife(i))];
        }
        var plain = Of(0.55);
        Assert.True(plain[0] > 0 && plain[0] == plain[1] && plain[1] == plain[2], string.Join(" ", plain));
        var raised = Of(0.55, ("projectile_damage_+%_per_pierced_enemy", 50));
        Assert.Equal(plain[0], raised[0]);
        Assert.Equal(plain[0] * 1.5, raised[1], 1.01);
        Assert.Equal(plain[0] * 2, raised[2], 1.01);
        // Of a chance of 5 %: 45 % after one, 85 % after two, against a roll of 55.
        var critical = Of(0.55, ("projectiles_crit_chance_+%_for_each_time_they_have_pierced", 800));
        Assert.True(critical[0] == plain[0] && critical[1] == plain[0] && critical[2] > plain[0], string.Join(" ", critical));
    }

    // ---- The roll, power ----

    // The better of two rolls lies at two thirds of the range, one at half: 500 of 3000 more, times what the attack deals of it.
    [Theory]
    [InlineData("physical", 350, 650)]
    [InlineData("fire", -150, 150)]
    [Trait("Speed", "Slow")]
    public void The_physical_part_of_a_hit_is_rolled_twice(string part, double least, double most)
    {
        if (Off) return;
        double Mean(string type, bool lucky) => Enumerable.Range(1, 400).Average(seed =>
        {
            var s = Hits.World([Mace()], Hits.Level);
            typeof(InstanceSessionPoe2).GetField("_random", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, new Random(seed));
            foreach (var (id, v) in ((string, int)[])[NoCritical, ($"attack_minimum_added_{type}_damage", 1000), ($"attack_maximum_added_{type}_damage", 4000), .. lucky ? [("physical_damage_is_lucky", 1)] : Array.Empty<(string, int)>()]) s.BonusPlayerStats[id] = v;
            return (double)ItemWorldPoe2.Attack(s, 1).Damage;
        });
        Assert.InRange((Mean(part, true) - Mean(part, false)) / PlainAttackPoe2.Grown, least, most);
    }

    [Fact]
    public void The_power_of_the_enemies_hit_is_added_lightning_damage()
    {
        if (Off) return;
        const string Stat = "local_maximum_added_lightning_damage_equal_to_total_monster_power_of_enemies_hit_in_past_20_seconds_up_to_X";
        int Of(MonsterRarity rarity, int most, double wait)
        {
            var s = Hits.World([Mace((Stat, most))], Hits.Level, rarity);
            double t = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
            return (int)WornStats.Call(s, "LightningOfPower", t + wait, most)!;
        }
        Assert.Equal((1, 20), (Of(MonsterRarity.Normal, 500, 0), Of(MonsterRarity.Unique, 500, 0)));
        Assert.Equal((15, 0), (Of(MonsterRarity.Unique, 15, 0), Of(MonsterRarity.Unique, 500, 20)));
        // The second hit is higher by it at its highest roll.
        var with = Hits.World([Mace((Stat, 500))], Hits.Level, MonsterRarity.Unique);
        var t = new Dictionary<string, int>();
        ItemWorldPoe2.Attack(with, 1);
        WornStats.Call(with, "AddUniqueWeaponDamage", t, false);
        Assert.Equal(20, t.GetValueOrDefault("main_hand_weapon_maximum_lightning_damage"));
    }

    [Fact]
    public void Enemies_in_the_presence_have_double_power()
    {
        if (Off) return;
        double Of(int x, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"] with { Targets = [new Bench.Target(x, 200, Rarity: MonsterRarity.Rare)] }, Stats(stats));
            s.Tick(t + 0.05);
            return (double)WornStats.Call(s, "PowerOf", 0)!;
        }
        const string Stat = "enemies_in_presence_have_double_monster_power";
        Assert.Equal((10, 5, 5), (Of(210, (Stat, 1)), Of(210), Of(290, (Stat, 1))));
    }

    // ---- Ailments ----

    static double After(string type, (string, int)[] stats, Func<InstanceSessionPoe2, double, double> read, params (string, int)[] local) =>
        Low.Swing(local, [NoCritical, .. Added(type, (int)(50_000 / PlainAttackPoe2.Grown)), .. stats], 0.0) is var (s, t, _) ? read(s, t) : 0;

    [Fact]
    public void Chaos_damage_electrocutes()
    {
        if (Off) return;
        const string Stat = "base_chaos_damage_can_electrocute";
        double Of(string type, params (string, int)[] stats) => After(type, [("hit_damage_electrocute_multiplier_+%", 1_000_000), .. stats], (s, t) => s.MonsterElectrocuted(0, t) ? 1 : 0);
        Assert.Equal((1, 0, 0), (Of("chaos", (Stat, 1)), Of("chaos"), Of("fire", (Stat, 1))));
        Assert.Equal((0, 1), (Of("lightning", (Stat, 1)), Of("lightning", ("base_lightning_damage_can_electrocute", 1))));   // the one stat does not give the other
    }

    [Fact]
    public void Every_elemental_type_counts_for_every_elemental_ailment()
    {
        if (Off) return;
        (string, int)[] all = [("elemental_damage_also_contributes_to_flammability_ignite_chill_freeze_and_shock", 1)], none = [];
        double Chill(string type, (string, int)[] stats) => After(type, stats, (s, t) => s.MonsterChillSlow(0, t));
        double Shock(string type, (string, int)[] stats) => After(type, [("shock_chance_+%", 100_000), .. stats], (s, t) => s.MonsterShockFactor(0, t) - 1);
        double Ignite(string type, (string, int)[] stats) => After(type, [("ignite_chance_+%", 100_000), .. stats], (s, _) => s.MonsterSpellDot(0));
        double Freeze(string type, (string, int)[] stats) => After(type, [("hit_damage_freeze_multiplier_+%", 100_000), .. stats], (s, t) => s.IsMonsterFrozen(0, t) ? 1 : 0);
        Assert.Equal(Chill("cold", none), Chill("fire", all), 0.001);
        Assert.Equal(Shock("lightning", none), Shock("cold", all), 0.001);
        Assert.Equal(Ignite("fire", none), Ignite("lightning", all), 0.01);
        Assert.Equal((1, 0), (Freeze("fire", all), Freeze("fire", none)));
        Assert.True(Chill("cold", none) > 0 && Shock("lightning", none) > 0 && Ignite("fire", none) > 0);
        Assert.Equal((0, 0, 0), (Chill("fire", none), Shock("cold", none), Ignite("lightning", none)));
        Assert.Equal((0, 0), (Chill("chaos", all), Shock("physical", all)));
    }

    [Fact]
    public void The_weapons_ignites_are_greater()
    {
        if (Off) return;
        double Of(params (string, int)[] local) => After("fire", [("ignite_chance_+%", 100_000)], (s, _) => s.MonsterSpellDot(0), local);
        double plain = Of();
        Assert.True(plain > 0);
        Assert.Equal(plain * 3, Of(("local_ignite_effect_+%", 200)), plain * 0.01);
    }

    // ---- Leech ----

    [Fact]
    public void Leech_recovers_from_other_types()
    {
        if (Off) return;
        (double Life, double Mana) Of(string type, params (string, int)[] stats)
        {
            var (s, _, _) = Low.Swing([], [NoCritical, .. Added(type, 20_000), ("base_maximum_life", 100_000), ("base_maximum_mana", 100_000), ("base_life_leech_from_physical_attack_damage_permyriad", 100), ("base_mana_leech_from_physical_attack_damage_permyriad", 100), .. stats], before: x => x.SetPools(life: 1000, mana: 1000));
            return s.LeechLeft;
        }
        var physical = Of("physical");
        Assert.True(physical.Life > 0 && physical.Mana > 0);
        var lightning = Of("lightning");
        var life = Of("lightning", ("life_leech_also_recovers_based_on_lightning_damage", 1));
        var mana = Of("lightning", ("mana_leech_also_recovers_based_on_lightning_damage", 1));
        Assert.True(life.Life > lightning.Life * 5 && life.Mana == lightning.Mana, $"{lightning} {life}");
        Assert.True(mana.Mana > lightning.Mana * 5 && mana.Life == lightning.Life, $"{lightning} {mana}");
        const string Instead = "life_leech_recovers_based_on_your_chaos_damage_instead_of_physical_damage";
        Assert.True(Of("chaos", (Instead, 1)).Life > Of("chaos").Life * 5);
        Assert.Equal((0, physical.Mana), Of("physical", (Instead, 1)));
    }

    [Fact]
    public void Life_leech_goes_on_at_full_life()
    {
        if (Off) return;
        double Of(params (string, int)[] stats)
        {
            var (s, t, _) = Low.Swing([], [NoCritical, .. Added("physical", 20_000), ("base_life_leech_from_physical_attack_damage_permyriad", 1000), .. stats]);
            s.Tick(t + 0.05);
            s.Tick(t + 0.1);
            return s.LeechLeft.Life;
        }
        Assert.Equal(0, Of());
        Assert.True(Of(("base_life_leech_does_not_stop_at_full_life", 1)) > 0);
    }

    // ---- Energy ----

    [Fact]
    public void Energy_is_doubled_and_half_of_what_is_spent_comes_back()
    {
        if (Off) return;
        var meta = InstanceGemsPoe2.GemSkillId(1);
        InstanceSessionPoe2 Fight(params (string, int)[] stats)
        {
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, [new SavedGem(Bench.GemOf("EarthquakePlayer").Hash, 1, 0), new SavedGem(Bench.GemOf("MetaCastOnCritPlayer").Hash, 1, 1), new SavedGem(Bench.GemOf("SparkPlayer").Hash, 1, 1, 0)], ItemWorldPoe2.Dummies(Hits.Level, (205, 200)));
            s.CombatRules = true;
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            Bench.Play(s, 0.1, 1);
            return s;
        }
        void Gain(InstanceSessionPoe2 s, double units) => WornStats.Call(s, "GainEnergy", EnergyOnCrit, units, 0u, 0, 1.0, null);
        var plain = Fight();
        Gain(plain, 10);
        double ten = plain.EnergyOf(meta);
        Assert.True(ten > 0);
        var doubled = Fight(("energy_generation_is_doubled", 1));
        Gain(doubled, 10);
        Assert.Equal(2 * ten, doubled.EnergyOf(meta), 0.001);
        Gain(plain, 1000);
        Assert.Equal(0, plain.EnergyOf(meta));
        var half = Fight(("trigger_skills_refund_half_energy_spent_chance_%", 100));
        Gain(half, 1000);
        Assert.Equal(35, half.EnergyOf(meta), 0.001);      // Spark's 700 ms ask for 70
    }

    static string EnergyOnCrit => (string)typeof(InstanceSessionPoe2).GetField("EnergyOnCrit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetRawConstantValue()!;

    // ---- The Presence ----

    [Fact]
    public void Enemies_in_the_presence_are_hindered_and_exposed()
    {
        if (Off) return;
        (double Speed, int Exposure) Of(int x, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"] with { Targets = [new Bench.Target(x, 200)] }, Stats(stats));
            t = Bench.Play(s, t, t + 5);
            return (s.MonsterMoveSpeed(0, t), s.MonsterExposure(0, Poe2DamageType.Cold, t));
        }
        (string, int) hinder = ("base_enemies_in_your_presence_are_hindered", 1), expose = ("enemies_in_presence_have_exposure", 1);
        Assert.Equal((1.0, 0), Of(210));
        Assert.Equal((0.7, 0), Of(210, hinder));
        Assert.Equal((1.0, InstanceSessionPoe2.ExposurePercent), Of(210, expose));
        Assert.Equal((1.0, 0), Of(290, hinder, expose));
    }

    // ---- Sundered Armour, Pacified, Jagged Ground ----

    [Fact]
    public void Fully_broken_armour_is_sundered_by_the_chance()
    {
        if (Off) return;
        const string Stat = "local_chance_%_to_inflict_sundered_armour_on_hit";
        (bool Sundered, int Second) Of(bool broken, double chance, params (string, int)[] local)
        {
            var (s, t, _) = Low.Swing(local, [NoCritical, .. Added("physical", 1000)], chance, s => { s.MaimRandom = new ItemWorldPoe2.Always(chance); if (broken) East.FullyBreakArmour(s, 0, 30); });
            return (s.MonsterSundered(0, t), ItemWorldPoe2.Attack(s, t + 0.5).Damage);
        }
        int plain = Of(false, 0.24, (Stat, 0)).Second, broken = Of(true, 0.24, (Stat, 0)).Second;
        var with = Of(true, 0.24, (Stat, 25));
        Assert.True(with.Sundered);
        Assert.Equal(plain * 1.25, broken, 2.01);
        Assert.Equal(plain * 1.5, with.Second, 2.01);
        Assert.False(Of(false, 0.24, (Stat, 25)).Sundered);
        Assert.False(Of(true, 0.26, (Stat, 25)).Sundered);
    }

    [Fact]
    public void Pinned_enemies_deal_no_damage()
    {
        if (Off) return;
        double Of(bool pinned, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(stats));
            if (pinned) East.Call(s, "Pin", 0, 3.0, 0u, t);
            SetPinned(s, pinned ? t + 3 : t);
            return s.MonsterDamageMore(0, t + 0.1);
        }
        const string Stat = "enemies_you_pin_are_pacified";
        Assert.Equal((0, 1, 1), (Of(true, (Stat, 1)), Of(false, (Stat, 1)), Of(true)));
    }

    static void SetPinned(InstanceSessionPoe2 s, double until)
    {
        var held = (System.Collections.IDictionary)East.Field(s, "_pinned")!;
        var type = held.GetType().GetGenericArguments()[1];
        held[0] = Activator.CreateInstance(type, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, [until, 0, 0, 0], null);
    }

    [Fact]
    public void Slams_create_jagged_ground_by_the_chance()
    {
        if (Off) return;
        double Of(double roll, int chance)
        {
            var use = Bench.Strike(Bench.Scenes["plain"] with { Weapon = WeaponOf(5), Roll = roll }, Stats(("slams_create_jagged_ground_chance_%", chance)), "LeapSlamPlayer", after: 1);
            Assert.True(use.Hit > 0);
            return use.Session.MonsterOnJagged(0, use.At);
        }
        Assert.Equal(0.6, Of(0.24, 25), 0.001);
        Assert.Equal((1.0, 1.0), (Of(0.26, 25), Of(0.24, 0)));
    }

    // ---- Marks, reservation, shields, minions ----

    [Fact]
    public void One_more_mark_may_be_out()
    {
        if (Off) return;
        int Marked(params (string, int)[] stats)
        {
            // Voltaic Mark comes back after 0.5 s; Sniper's Mark, 6 s, cannot be on three at once within its 8 s.
            var (s, t) = Bench.Enter(Bench.Scenes["plain"] with { Targets = [new Bench.Target(210, 200), new Bench.Target(210, 210), new Bench.Target(210, 190)] }, Stats(stats), "VoltaicMarkPlayer");
            for (int i = 0; i < 3; i++)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(i), 210, 200), t);
                s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
                t = Bench.Play(s, t + 0.05, t + 2);
            }
            Assert.NotEmpty(s.MonsterDebuffs(2, t));   // the newest is always there
            return Enumerable.Range(0, 3).Count(i => s.MonsterDebuffs(i, t).Count > 0);
        }
        Assert.Equal((1, 2), (Marked(), Marked(("number_of_marks_allowed_per_type", 1))));
    }

    [Fact]
    public void Buff_and_totem_skills_reserve_less()
    {
        if (Off) return;
        double Of(string[] types, params (string, int)[] stats) => Poe2PassiveStats.ReservationEfficiency(Stats(stats), types);
        Assert.Equal((2.0, 1.0, 1.0), (Of(["Totem"], ("totem_reservation_efficiency_+%", 100), ("keystone_ancestral_bond", 1)), Of(["Totem"], ("totem_reservation_efficiency_+%", 100)),
            Of(["Buff"], ("totem_reservation_efficiency_+%", 100), ("keystone_ancestral_bond", 1))));
        var (s, _) = Bench.Enter(Bench.Scenes["plain"], Stats(("buff_skills_spirit_reservation_efficiency_+%_per_100_maximum_life", 1), ("base_maximum_life", 3000)));
        var bag = s.PassiveStatBag();
        Assert.Equal(1 + s.Sheet.MaximumLife / 100 / 100.0, Poe2PassiveStats.ReservationEfficiency(bag, ["Buff"]), 0.0001);
        Assert.Equal(1, Poe2PassiveStats.ReservationEfficiency(bag, ["Minion"]));
    }

    [Fact]
    public void A_raised_shield_does_not_slow_the_walk()
    {
        if (Off) return;
        var gem = Bench.GemOf("ShieldBlockPlayer").Effect;
        int Penalty(int value) => Poe2SkillRecordStats.PlayerPaceStats(gem, id => id == InstanceSessionPoe2.NoRaisedPenalty ? value : 0)
            .Where(s => s.Key == Poe2SkillStatKeys.ByName[Poe2SkillRecordStats.PacePenalty]).Sum(s => s.Value);
        Assert.Equal((0, -100), (Penalty(0), Penalty(1)));
    }

    [Fact]
    public void Minions_have_the_players_resistances()
    {
        if (Off) return;
        const string Stat = "minion_resistances_equal_yours";
        int Taken(Poe2DamageType type, params (string, int)[] stats)
        {
            var s = MinionCostSupportsPoe2Tests.World("Skeletal Warrior", null);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            MinionCostSupportsPoe2Tests.Run(s, 0.1, 1);
            int left = MinionCostSupportsPoe2Tests.Takes(s, MinionCostSupportsPoe2Tests.MinionOf(s), type, 1000, 1);
            if (type != Poe2DamageType.Physical && stats.Any(x => x.Item1 == Stat)) Assert.Equal(1000 - 10 * s.PlayerResistance(type, 1), left);
            return left;
        }
        Assert.Equal(1000, Taken(Poe2DamageType.Fire, ("base_fire_damage_resistance_%", 90)));
        Assert.InRange(Taken(Poe2DamageType.Fire, ("base_fire_damage_resistance_%", 90), (Stat, 1)), 250, 700);
        // In the place of their own.
        Assert.Equal(Taken(Poe2DamageType.Cold, (Stat, 1)), Taken(Poe2DamageType.Cold, (Stat, 1), ("minion_elemental_resistance_%", 50)));
        Assert.Equal(Taken(Poe2DamageType.Physical), Taken(Poe2DamageType.Physical, (Stat, 1), ("base_fire_damage_resistance_%", 90)));
    }
}
