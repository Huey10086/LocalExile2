using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What the stats of unique weapons and off-hand items do at a hit, a block and in the air (InstanceSessionPoe2.UniqueWeapons).</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponHitsPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static (string, int)[] Added(string type, int amount) => [($"attack_minimum_added_{type}_damage", amount), ($"attack_maximum_added_{type}_damage", amount)];
    static readonly (string, int) Critical = ("critical_strike_chance_+%", 1_000_000);

    static (InstanceSessionPoe2 S, double At, int Damage) Swing((string, int)[] local, (string, int)[]? player = null, double chance = 0.5, Action<InstanceSessionPoe2>? before = null) =>
        Low.Swing(local, player, chance, before);

    // The character sheet with the stats just put in.
    static void Again(InstanceSessionPoe2 s) => WornStats.Call(s, "ForgetCombatStats");

    // A weapon of the class with one mod of a unique, its stats at these values (the others of it 0).
    static SavedItem Local(string className, params (string Stat, int Value)[] stats)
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

    static bool Aggravated(InstanceSessionPoe2 s, string key) => ((IEnumerable)East.Field(s, "_spellDots")!).Cast<object>()
        .Where(d => (string)Member(d, "Key")! == key).Any(d => (bool)Member(d, "Aggravated")!);

    static object? Member(object o, string name) => o.GetType().GetProperty(name)?.GetValue(o) ?? o.GetType().GetField(name)?.GetValue(o);
    static void SetMember(object o, string name, object value)
    {
        if (o.GetType().GetProperty(name) is { } p) p.SetValue(o, value);
        else o.GetType().GetField(name)!.SetValue(o, value);
    }

    // ---- Opening blows, full life ----

    [Fact]
    public void An_opening_blow_freezes_each_enemy_once()
    {
        if (Off) return;
        const string Stat = "local_always_freeze_on_opening_strike";
        var (s, t, _) = Swing([(Stat, 1)]);
        Assert.True(s.IsMonsterFrozen(0, t));
        Assert.False(Swing([]) is var (b, u, _) && b.IsMonsterFrozen(0, u));
        Assert.False(Swing([(Stat, 1)], before: x => x.SetMonsterLife(0, 60_000)) is var (c, v, _) && c.IsMonsterFrozen(0, v));   // a normal monster's opening blow ends at 65 %
        t = Bench.Play(s, t, t + 20);
        Assert.False(s.IsMonsterFrozen(0, t));
        s.SetMonsterLife(0, 100_000);
        double again = t + ItemWorldPoe2.Attack(s, t).Seconds;
        Assert.False(s.IsMonsterFrozen(0, again));
    }

    [Fact]
    public void An_opening_blow_heavy_stuns()
    {
        if (Off) return;
        const string Stat = "local_always_heavy_stun_on_opening_strike";
        bool Stuns(int life, params (string, int)[] local) => Swing(local, before: s => s.SetMonsterLife(0, life)) is var (s, t, _) && s.MonsterHeavyStunned(0, t);
        Assert.Equal((true, false, false), (Stuns(100_000, (Stat, 1)), Stuns(60_000, (Stat, 1)), Stuns(100_000)));
    }

    [Fact]
    public void The_weapon_stuns_for_longer()
    {
        if (Off) return;
        double Lasts(params (string, int)[] local)
        {
            var (s, t, _) = Swing(local, [("hit_damage_stun_multiplier_+%", 100_000_000)]);
            double from = t;
            while (s.MonsterHeavyStunned(0, t) && t < from + 10) t += 0.01;
            return t - from;
        }
        Assert.Equal(StunPoe2.HeavyStunSeconds, Lasts(), 0.03);
        Assert.Equal(StunPoe2.HeavyStunSeconds * 1.2, Lasts(("local_base_stun_duration_+%", 20)), 0.03);
    }

    [Fact]
    public void Hits_ignite_monsters_on_full_life()
    {
        if (Off) return;
        const string Stat = "local_always_ignite_on_full_life";
        double Burns(int life, params (string, int)[] local) => Swing(local, Added("fire", 100), 0.9999, s => s.SetMonsterLife(0, life)).S.MonsterSpellDot(0);
        Assert.True(Burns(100_000, (Stat, 1)) > 0);
        Assert.Equal((0.0, 0.0), (Burns(99_999, (Stat, 1)), Burns(100_000)));
    }

    // ---- Crushed ----

    [Fact]
    public void A_crushed_monster_has_15_percent_less_physical_damage_reduction_for_four_seconds()
    {
        if (Off) return;
        var (s, t, first) = Swing([("local_crush_on_hit", 1)], Added("physical", 1000));
        Assert.True(s.MonsterCrushed(0, t + 3.9) && !s.MonsterCrushed(0, t + 4.1));
        Assert.Equal(first * 1.15, ItemWorldPoe2.Attack(s, t + 1).Damage, 1.01);
        var (plain, u, same) = Swing([], Added("physical", 1000));
        Assert.False(plain.MonsterCrushed(0, u));
        Assert.Equal(same, ItemWorldPoe2.Attack(plain, u + 1).Damage);
        // Fire damage has no such reduction.
        var (f, v, _) = Swing([("local_crush_on_hit", 1)], Added("fire", 1000));
        int crushed = ItemWorldPoe2.Attack(f, v + 1).Damage;
        Assert.InRange(crushed, 1000, (first - 1000) * 1.15 + 1001);
    }

    [Fact]
    public void A_heavy_stun_crushes_for_good()
    {
        if (Off) return;
        const string Stat = "enemies_you_heavy_stun_are_permanently_crushed";
        bool Crushed(bool stuns, params (string, int)[] player) =>
            Swing(stuns ? [("local_always_heavy_stun_on_opening_strike", 1)] : [], player) is var (s, t, _) && s.MonsterCrushed(0, t + 10_000);
        Assert.Equal((true, false, false), (Crushed(true, (Stat, 1)), Crushed(false, (Stat, 1)), Crushed(true)));
    }

    // ---- Ailments ----

    [Fact]
    public void Poisons_of_the_weapon_ignore_the_limit()
    {
        if (Off) return;
        double After3(params (string, int)[] local)
        {
            var (s, t, _) = Swing(local, [("base_chance_to_poison_on_hit_%", 100), .. Added("physical", 1000), ("base_poison_duration_+%", 900)]);
            ItemWorldPoe2.Attacks(s, t + 0.5, 2);
            return s.MonsterSpellDot(0);
        }
        double one = After3();
        Assert.True(one > 0);
        Assert.Equal(3 * one, After3(("local_hits_with_this_weapon_ignore_poison_limit", 1)), one * 0.02);
    }

    [Fact]
    public void All_damage_of_the_weapon_chills()
    {
        if (Off) return;
        double Chill(params (string, int)[] local) => Swing(local, Added("physical", (int)(50_000 / PlainAttackPoe2.Grown))) is var (s, t, _) ? s.MonsterChillSlow(0, t) : 0;
        Assert.Equal(0, Chill());
        Assert.True(Chill(("local_all_damage_can_chill", 1)) > 0);
    }

    [Fact]
    public void A_hit_aggravates_bleeding_by_the_chance_and_the_ignites_with_it()
    {
        if (Off) return;
        const string Chance = "local_aggravate_bleeding_on_hit_chance_%", Too = "local_aggravating_bleeds_also_causes_you_to_aggravate_ignites";
        (bool Bleed, bool Ignite) After(double roll, bool bleeds, params (string, int)[] local)
        {
            var (s, _, _) = Swing(local, chance: roll, before: x =>
            {
                x.MaimRandom = new ItemWorldPoe2.Always(roll);
                if (bleeds) x.BleedMonster(0, 10, 50, 0.9);
                WornStats.Call(x, "SpellAddDot", 0, "ignite", 10.0, 50.0, 0.9);
            });
            Bench.Play(s, 1.1, 3);   // what the two deal is seen before the strike lands
            return (Aggravated(s, "bleeding"), Aggravated(s, "ignite"));
        }
        Assert.Equal((true, true), After(0.39, true, (Chance, 40), (Too, 1)));
        Assert.Equal((false, false), After(0.41, true, (Chance, 40), (Too, 1)));
        Assert.Equal((true, false), After(0.39, true, (Chance, 40)));
        Assert.Equal((false, false), After(0.39, false, (Chance, 40), (Too, 1)));   // nothing newly aggravated
    }

    [Fact]
    public void An_aggravated_ignite_deals_double()
    {
        if (Off) return;
        double Lost(bool aggravated)
        {
            var s = Hits.World([], Hits.Level);
            WornStats.Call(s, "SpellAddDot", 0, "ignite", 1000.0, 50.0, 1.0);
            foreach (object d in (IEnumerable)East.Field(s, "_spellDots")!) SetMember(d, "Aggravated", aggravated);
            Bench.Play(s, 1, 4);
            return 100_000 - s.MonsterLife(0);
        }
        double plain = Lost(false);
        Assert.InRange(plain, 2500, 3100);
        Assert.Equal(2 * plain, Lost(true), 5.0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Spells_poison_and_bleed_by_their_chances()
    {
        if (Off) return;
        double Dot(bool critical, params (string, int)[] stats) => Bench.Strike(Bench.Scenes["plain"] with { Roll = 0.4 },
            Stats([.. stats, critical ? Critical : ("critical_strike_chance_+%", -100)]), "IceNovaPlayer", after: 0.05) is { Hit: > 0 } use ? use.Session.MonsterSpellDot(0) : double.NaN;
        (string, int) all = ("all_damage_can_poison", 1), cold = ("cold_damage_can_inflict_bleeding", 1);
        const string Poison = "spells_chance_to_poison_on_hit_%", Bleed = "bleed_on_crit_%_with_spells";
        Assert.True(Dot(false, all, (Poison, 100)) > 0);
        Assert.Equal((0, 0), (Dot(false, all), Dot(false, (Poison, 100))));
        Assert.True(Dot(true, cold, (Bleed, 100)) > 0);
        Assert.Equal((0, 0), (Dot(false, cold, (Bleed, 100)), Dot(true, (Bleed, 100))));
        // The share of 200 casts, each with a seed of its own.
        double Share(bool critical, params (string, int)[] stats) => Enumerable.Range(1, 200).Count(seed => Bench.Strike(Bench.Scenes["plain"] with
        { Before = (s, t) => { s.AilmentRandom = new Random(seed); return t; } }, Stats([.. stats, critical ? Critical : ("critical_strike_chance_+%", -100)]), "IceNovaPlayer", after: 0.05).Session.MonsterSpellDot(0) > 0) / 200.0;
        Assert.InRange(Share(false, all, (Poison, 30)), 0.2, 0.4);
        Assert.InRange(Share(true, cold, (Bleed, 30)), 0.2, 0.4);
    }

    [Fact]
    public void A_freeze_aggravates_the_bleeding()
    {
        if (Off) return;
        bool After(int freeze, params (string, int)[] stats) => Swing([], [.. Added("cold", 5000), ("hit_damage_freeze_multiplier_+%", freeze), .. stats], before: s => s.BleedMonster(0, 1, 50, 0.9)) is var (s, t, _)
            && s.IsMonsterFrozen(0, t) == (freeze > 0) && Aggravated(s, "bleeding");
        const string Stat = "aggravate_bleeding_when_freezing_targets";
        Assert.Equal((true, false, false), (After(1_000_000, (Stat, 100)), After(1_000_000), After(-100, (Stat, 100))));
    }

    [Fact]
    public void Poisoning_blinds()
    {
        if (Off) return;
        bool Blinds(int poison, params (string, int)[] stats) => Swing([], [("base_chance_to_poison_on_hit_%", poison), .. stats]) is var (s, t, _) && s.MonsterBlinded(0, t);
        Assert.Equal((true, false, false), (Blinds(100, ("blind_on_poison_inflicted", 1)), Blinds(0, ("blind_on_poison_inflicted", 1)), Blinds(100)));
    }

    // ---- The roll ----

    [Fact]
    public void The_weapon_rolls_the_least_or_the_most()
    {
        if (Off) return;
        // The weapon's own damage and fire damage of `least` to 1000; every other roll of the session is its highest.
        int Of(double roll, int least, params (string, int)[] local) =>
            Swing(local, [("attack_minimum_added_fire_damage", least), ("attack_maximum_added_fire_damage", 1000)], before: s => s.CombatRandom = new ItemWorldPoe2.Always(roll)).Damage;
        (string, int) stat = ("local_damage_roll_always_min_or_max", 1);
        Assert.Equal(Of(0.6, 100), Of(0.6, 100, stat));
        // Of the weapon and the added damage the attack deals its share.
        Assert.Equal(100 * PlainAttackPoe2.Grown, Of(0.4, 200, stat) - Of(0.4, 100, stat), 1.01);
        Assert.InRange((Of(0.6, 100, stat) - Of(0.4, 100, stat)) / PlainAttackPoe2.Grown, 900, 1000);
    }

    [Fact]
    public void Two_critical_rolls_apply_the_bonus_twice()
    {
        if (Off) return;
        double Of(params (string, int)[] rest) => Swing([], [.. Added("physical", 1000), .. rest]).Damage;
        double plain = Of(("critical_strike_chance_+%", -100)), once = Of(Critical);
        Assert.True(once > plain * 1.5);
        double twice = Swing([("local_weapon_roll_crits_twice", 1)], [.. Added("physical", 1000), Critical]).Damage;
        Assert.Equal(plain + 2 * (once - plain), twice, 1.01);
        Assert.Equal(once, Swing([("local_weapon_roll_crits_twice", 1)], [.. Added("physical", 1000), Critical, ("critical_strike_chance_cannot_be_rerolled", 1)]).Damage, 1.01);
    }

    [Fact]
    public void The_weapon_always_hits()
    {
        if (Off) return;
        int Of(params (string, int)[] local) =>
            ItemWorldPoe2.Attack(Hits.World([Local("One Hand Mace", local)], Hits.Level with { Evasion = 100_000_000 }), 1).Damage;
        Assert.Equal(0, Of());
        Assert.True(Of(("local_always_hit", 1)) > 0);
    }

    // ---- Damage ----

    [Fact]
    public void Physical_damage_is_gained_as_each_element()
    {
        if (Off) return;
        const string Stat = "local_non_skill_physical_damage_%_to_gain_as_each_element_with_attacks_while_have_this_two_handed_hand_weapon";
        int Of(string weapon, params (string, int)[] local)
        {
            var w = Hits.World([Local(weapon, local)], Hits.Level);
            foreach (var (id, v) in Added("physical", 1000)) w.BonusPlayerStats[id] = v;
            return ItemWorldPoe2.Attack(w, 1).Damage;
        }
        double plain = Of("Two Hand Mace");
        Assert.Equal(4 * plain, Of("Two Hand Mace", (Stat, 100)), 3.01);
        Assert.Equal(2.5 * plain, Of("Two Hand Mace", (Stat, 50)), 3.01);
    }

    [Fact]
    public void Damage_is_added_by_strength_spirit_and_mana()
    {
        if (Off) return;
        // Every roll is the middle of its range, so either end moves the damage.
        (string, int) strong = ("additional_strength", 100);
        void Middle(InstanceSessionPoe2 s) { Again(s); WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5)); }
        double plain = Swing([strong], [], before: Middle).Damage;
        var (s, _, burnt) = Swing([strong], [("minimum_added_fire_damage_to_attacks_per_25_strength", 50), ("maximum_added_fire_damage_to_attacks_per_25_strength", 150)], before: Middle);
        Assert.True(s.Sheet.Strength >= 100);
        Assert.Equal(100 * (s.Sheet.Strength / 25) * PlainAttackPoe2.Grown, burnt - plain, 1.01);
        (int Damage, InstanceSessionPoe2 S) Of(params (string, int)[] local)
        {
            var type = ItemWorldPoe2.Plain("One Hand Mace");
            var w = Hits.World([Low.Worn(type, [.. local, ("base_spirit_from_equipment", 105)]) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }], Hits.Level);
            Middle(w);
            return (ItemWorldPoe2.Attack(w, 1).Damage, w);
        }
        var none = Of();
        var spirit = Of(("local_hits_minimum_added_physical_damage_per_10_spirit", 20), ("local_hits_maximum_added_physical_damage_per_10_spirit", 40));
        Assert.True(spirit.S.Sheet.Spirit >= 100);
        Assert.Equal(30 * (spirit.S.Sheet.Spirit / 10) * PlainAttackPoe2.Grown, spirit.Damage - none.Damage, 1.01);
        var mana = Of(("local_attacks_have_added_min_cold_damage_equal_to_%_of_maximum_mana", 5), ("local_attacks_have_added_max_cold_damage_equal_to_%_of_maximum_mana", 15));
        Assert.Equal(mana.S.Sheet.MaximumMana / 10 * PlainAttackPoe2.Grown, mana.Damage - none.Damage, 2.01);     // the cold's ends and its roll in whole points, then the sum with the physical part's
    }

    [Theory]
    [InlineData("lightning", "local_hits_with_this_weapon_penetrate_infinite_lightning_resistance_on_shocked_monsters")]
    [InlineData("cold", "local_hits_with_weapon_penetrate_infinite_cold_resistance_on_chilled_monsters")]
    public void The_ailing_monsters_resistance_is_passed(string type, string stat)
    {
        if (Off) return;
        int Of(int resistance, bool ailing, params (string, int)[] local)
        {
            var s = Hits.World([Local("One Hand Mace", local)], Hits.Level, monsterStats: ($"base_{type}_damage_resistance_%", resistance));
            foreach (var (id, v) in Added(type, 1000)) s.BonusPlayerStats[id] = v;
            if (ailing)
            {
                East.Shock(s, 0, 30);
                object a = East.Call(s, "SpellAilmentOf", 0)!;
                SetMember(a, "ChillUntil", 30.0);
                SetMember(a, "Slow", 0.3);
                Assert.True(s.MonsterChillSlow(0, 1) > 0);
            }
            return ItemWorldPoe2.Attack(s, 1).Damage;
        }
        int bare = Of(0, true);
        Assert.Equal(bare, Of(60, true, (stat, 1)));
        Assert.True(Of(60, true) < bare - 500);
        Assert.Equal(Of(60, false), Of(60, false, (stat, 1)));
    }

    [Fact]
    public void Armour_is_broken_by_a_share_of_the_damage()
    {
        if (Off) return;
        (int Broken, int Damage) Of(params (string, int)[] local)
        {
            var s = Hits.World([Local("One Hand Mace", local)], Hits.Level with { Armour = 10_000 });
            foreach (var (id, v) in Added("fire", 1000)) s.BonusPlayerStats[id] = v;
            int before = s.MonsterArmour(0, 1);
            var (damage, seconds) = ItemWorldPoe2.Attack(s, 1);
            return (before - s.MonsterArmour(0, 1 + seconds), damage);
        }
        var with = Of(("local_armour_break_damage_%_dealt_as_armour_break", 40));
        Assert.Equal(with.Damage * 0.4 * 3, with.Broken, 3.01);   // three times as much of a normal monster's
        Assert.Equal(0, Of().Broken);
    }

    [Fact]
    public void Killing_a_fully_broken_monster_leaves_no_corpse()
    {
        if (Off) return;
        const string Stat = "shatter_on_kill_if_fully_broken_armour";
        bool Corpse(bool broken, params (string, int)[] player) => (bool)WornStats.Call(Swing([], player, before: s =>
        {
            s.SetMonsterLife(0, 1);
            if (broken) East.FullyBreakArmour(s, 0, 50);
        }).S, "UsableCorpse", 0)!;
        Assert.Equal((false, true, true), (Corpse(true, (Stat, 1)), Corpse(false, (Stat, 1)), Corpse(true)));
    }

    // ---- Strikes and projectiles ----

    static IReadOnlyList<Poe2Monster> Close => ItemWorldPoe2.Dummies(Hits.Level, (205, 200), (206, 202), (225, 200));

    [Fact]
    public void Strikes_splash_onto_those_beside()
    {
        if (Off) return;
        int[] Of(params (string, int)[] player)
        {
            var s = ItemWorldPoe2.World([Local("One Hand Mace")], monsters: ItemWorldPoe2.Dummies(Hits.Level, (205, 200), (194, 200), (225, 200)));   // struck, behind the player, too far
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            foreach (var (id, v) in player) s.BonusPlayerStats[id] = v;
            double at = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
            Bench.Play(s, at, at + 0.5);
            return [.. Enumerable.Range(0, 3).Select(i => 100_000_000 - s.MonsterLife(i))];
        }
        var plain = Of();
        Assert.True(plain[0] > 0 && plain[1] == 0 && plain[2] == 0, string.Join(" ", plain));
        Assert.Equal([plain[0], plain[0], 0], Of(("melee_splash", 1)));
    }

    [Fact]
    public void A_weapon_that_cannot_be_thrown_makes_no_projectile_attack()
    {
        if (Off) return;
        int Of(string gem, params (string, int)[] local)
        {
            var s = ItemWorldPoe2.World([Local("Spear", local)], monsters: Close, gems: [new SavedGem(Bench.GemOf(gem).Hash, 20, 0)]);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            return ItemWorldPoe2.Attack(s, 1, skill: InstanceGemsPoe2.GemSkillId(0)).Damage;
        }
        Assert.True(Of("LightningSpearPlayer") > 0);
        Assert.Equal(0, Of("LightningSpearPlayer", ("local_cannot_be_thrown", 1)));
        Assert.True(Of("WhirlingSlashPlayer", ("local_cannot_be_thrown", 1)) > 0);
    }

    // Which of those at the cells one arrow at the first of them strikes. Its burst reaches about 22 cells: they stand 40 and 80 away.
    static int[] Struck(IEnumerable<(int X, int Y)> cells, params (string, int)[] player)
    {
        var at = cells.ToArray();
        var s = ItemWorldPoe2.World([Local("Bow")], monsters: ItemWorldPoe2.Dummies(Hits.Level, at), gems: [new SavedGem(Bench.GemOf("PoisonBurstArrowPlayer").Hash, 20, 0)]);
        s.CombatRandom = new ItemWorldPoe2.Always(0.5);
        foreach (var (id, v) in player) s.BonusPlayerStats[id] = v;
        double t = 1 + ItemWorldPoe2.Attack(s, 1, skill: InstanceGemsPoe2.GemSkillId(0), x: at[0].X, y: at[0].Y).Seconds;
        Bench.Play(s, t, t + 2);
        return [.. Enumerable.Range(0, at.Length).Where(i => s.MonsterLife(i) < 100_000_000)];
    }

    [Fact]
    public void Arrows_fork_and_split()
    {
        if (Off) return;
        (int, int)[] ahead = [(220, 200), (248, 228), (248, 172)], behind = [(220, 200), (192, 228), (192, 172)];
        Assert.Equal([0], Struck(ahead));
        // A split aims at whoever is near, also behind.
        Assert.Equal([0, 1, 2], Struck(ahead, ("projectile_number_to_split", 2)));
        Assert.Equal([0, 1, 2], Struck(behind, ("projectile_number_to_split", 2)));
        // A fork makes two that go on forwards and end at the first they strike, or with the other stat go through it.
        (int X, int Y)[] rows = [.. ahead, (277, 257), (277, 143)];
        (int Near, int Far) Of(params (string, int)[] stats) => Struck(rows, stats) is var hit ? (hit.Count(i => i is 1 or 2), hit.Count(i => i > 2)) : default;
        Assert.Equal((0, 0), Of());
        Assert.Equal((0, 0), Of(("arrows_always_pierce_after_forking", 1)));
        Assert.Equal([0], Struck(behind, ("arrows_fork", 1)));
        var fork = Of(("arrows_fork", 1));
        Assert.Equal((2, 0), fork);
        var through = Of(("arrows_fork", 1), ("arrows_always_pierce_after_forking", 1));
        Assert.Equal((2, 2), through);
    }


    // ---- Blocks ----

    [Fact]
    public void A_block_poisons_and_gives_energy_shield()
    {
        if (Off) return;
        double Poison(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(stats));
            WornStats.Call(s, "Blocked", 0, 100, t);
            return s.MonsterSpellDot(0);
        }
        const string Stat = "poison_as_though_dealing_X_damage_on_block";
        Assert.Equal(0, Poison());
        Assert.Equal(40, Poison((Stat, 200)), 0.01);   // 20 % a second
        Assert.Equal(60, Poison((Stat, 200), ("chaos_damage_+%", 50)), 0.01);
        (int Half, int All, double Armour) Shield(int value)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(("base_physical_damage_reduction_rating", 5000), ("base_maximum_energy_shield", 5000), ("recover_energy_shield_equal_to_%_of_armour_rating_over_4_seconds_on_block", value)));
            s.LeaveEnergyShield(0, t + 100);
            WornStats.Call(s, "Blocked", 0, 100, t);
            t = Bench.Play(s, t, t + 2);
            int half = s.PlayerEnergyShield;
            Bench.Play(s, t, t + 4);
            return (half, s.PlayerEnergyShield, s.PlayerArmour(t));
        }
        Assert.Equal(0, Shield(0).All);
        var with = Shield(2);
        Assert.Equal(with.Armour * 0.02, with.All, 1.01);
        Assert.Equal(with.All / 2.0, with.Half, 2.01);
    }

    // ---- What the player takes and pays ----

    [Fact]
    public void Elemental_damage_is_taken_as_chaos()
    {
        if (Off) return;
        var stats = Stats(("elemental_damage_taken_%_as_chaos", 20));
        foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning })
            Assert.Equal([(type, 800), (Poe2DamageType.Chaos, 200)], Poe2PassiveStats.TakenAs(stats, [(type, 1000)]));
        Assert.Equal([(Poe2DamageType.Physical, 1000)], Poe2PassiveStats.TakenAs(stats, [(Poe2DamageType.Physical, 1000)]));
    }

    [Fact]
    public void Resistances_fall_by_the_power_charges()
    {
        if (Off) return;
        double Of(int charges, int value)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(("resist_all_elements_%_per_power_charge", value)));
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Power, charges, t);
            s.Tick(t + 0.1);
            return s.PlayerResistance(Poe2DamageType.Fire, t + 0.1);
        }
        Assert.Equal((0.0, -10.0, -30.0), (Of(0, -10) - Of(0, 0), Of(1, -10) - Of(1, 0), Of(3, -10) - Of(3, 0)));
    }

    [Fact]
    public void Sword_skills_are_used_without_the_mana()
    {
        if (Off) return;
        int Of(bool empty, params (string, int)[] player)
        {
            var s = ItemWorldPoe2.World([Local("One Hand Sword")], monsters: Close, gems: [new SavedGem(Bench.GemOf("EngagePlayer").Hash, 20, 0)]);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            foreach (var (id, v) in player) s.BonusPlayerStats[id] = v;
            if (empty) s.SetPools(mana: 0);
            return ItemWorldPoe2.Attack(s, 1, skill: InstanceGemsPoe2.GemSkillId(0)).Damage;
        }
        (string, int) stat = ("insufficient_mana_does_not_prevent_use_of_sword_skills", 1);
        Assert.True(Of(false) > 0);
        Assert.Equal((0, Of(false)), (Of(true), Of(true, stat)));
    }
}
