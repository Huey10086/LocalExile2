using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;
using Minions = GameServer.Core.Tests.MinionCostSupportsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>The counting buffs and debuffs of unique weapons, and what their kills and minions set off
/// (InstanceSessionPoe2.UniqueWeaponStacks): each with the stat and without it.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponStacksPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);

    [Fact]
    public void Parrying_gives_magic_barriers_that_deflect()
    {
        if (Off) return;
        (int Barriers, int[] Taken) Of(int parries, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"] with { Foe = new(1000) }, Stats([("base_maximum_life", 100_000), .. stats]));
            for (int k = 0; k < parries; k++) East.Parry(s, 0, t + k * 0.001);
            int had = s.MagicBarriers;
            var taken = new List<int>();
            for (double end = t + 60; t < end && taken.Count < 3;)
            {
                int before = s.PlayerLife;
                t = Bench.Play(s, t, t + 1 / 30.0);
                if (s.PlayerLife < before - 50) taken.Add(before - s.PlayerLife);
            }
            Assert.Equal(3, taken.Count);
            return (had, [.. taken]);
        }
        const string Stat = "gain_magic_barrier_when_you_inflict_parried", More = "base_damage_%_deflected_if_you_have_magic_barrier";
        var plain = Of(2);
        Assert.Equal(0, plain.Barriers);
        double whole = plain.Taken[0];
        Assert.All(plain.Taken, d => Assert.Equal(whole, d, whole * 0.02));
        // Two of them: two hits of 40 % less, then none is left.
        var two = Of(2, (Stat, 1));
        Assert.Equal(2, two.Barriers);
        Assert.Equal(whole * 0.6, two.Taken[0], whole * 0.02);
        Assert.Equal(whole * 0.6, two.Taken[1], whole * 0.02);
        Assert.Equal(whole, two.Taken[2], whole * 0.02);
        Assert.Equal(whole * 0.5, Of(2, (Stat, 1), (More, 10)).Taken[0], whole * 0.02);
        Assert.Equal(whole, Of(2, (More, 10)).Taken[0], whole * 0.02);
        Assert.Equal(5, Of(7, (Stat, 1)).Barriers);
    }

    [Fact]
    public void Gruelling_madness_slows_and_is_lost_again()
    {
        if (Off) return;
        (InstanceSessionPoe2 S, double At) Of(params (string, int)[] local) => Low.Swing(local, []) is var (s, t, _) ? (s, t) : default;
        var (plain, p) = Of();
        Assert.Equal((0, 1.0), (plain.MonsterMadness(0, p), plain.MonsterMoveSpeed(0, p)));
        var (s, t) = Of(("local_inflict_x_stacks_of_gruelling_madness_on_hit", 3));
        Assert.Equal((3, 3, 2, 0), (s.MonsterMadness(0, t), s.MonsterMadness(0, t + 1.9), s.MonsterMadness(0, t + 2.1), s.MonsterMadness(0, t + 6.1)));
        s.Tick(t + 0.01);
        Assert.Equal(1 - 0.15 * 1.2, s.MonsterMoveSpeed(0, t + 0.01), 0.0001);
        for (int k = 0; k < 5; k++) t += 0.2 + ItemWorldPoe2.Attack(s, t + 0.2).Seconds;
        Assert.Equal(10, s.MonsterMadness(0, t));
    }

    [Fact]
    public void Madness_in_the_presence_is_power()
    {
        if (Off) return;
        const string Stat = "monsters_in_your_presence_have_additional_power_equal_to_their_gruelling_madness_stacks";
        double Of(params (string, int)[] player)
        {
            var (s, t, _) = Low.Swing([("local_inflict_x_stacks_of_gruelling_madness_on_hit", 4)], player);
            s.Tick(t + 0.01);
            return (double)WornStats.Call(s, "PowerOf", 0)!;
        }
        Assert.Equal(Of() + 4, Of((Stat, 1)));
    }

    static InstanceSessionPoe2 WithMinions(params (string, int)[] stats)
    {
        var s = Minions.World(["Skeletal Warrior"], [], monsterAt: 205);
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        Minions.Run(s, 0.1, 1);
        return s;
    }

    [Fact]
    public void Minions_madden()
    {
        if (Off) return;
        object minion(InstanceSessionPoe2 s) => East.Call(s, "FindMinion", s.MinionIds[0])!;
        InstanceSessionPoe2 Struck(double chance, params (string, int)[] stats)
        {
            var s = WithMinions(stats);
            s.MaimRandom = new ItemWorldPoe2.Always(chance);
            WornStats.Call(s, "MinionDamagesMonster", minion(s), 0, 100, 1.0);
            return s;
        }
        const string Madness = "minion_chance_to_apply_gruelling_madness_on_hit_%";
        Assert.Equal((1, 0, 0), (Struck(0.14, (Madness, 15)).MonsterMadness(0, 1), Struck(0.16, (Madness, 15)).MonsterMadness(0, 1), Struck(0.14).MonsterMadness(0, 1)));
    }

    [Fact]
    public void Revived_minions_have_unholy_might()
    {
        if (Off) return;
        int Of(double revived, params (string, int)[] stats)
        {
            var s = WithMinions(stats);
            var minion = East.Call(s, "FindMinion", s.MinionIds[0])!;
            minion.GetType().GetField("RevivedAt")!.SetValue(minion, revived);
            int before = s.MonsterLife(0);
            WornStats.Call(s, "MinionDamagesMonster", minion, 0, 10_000, 5.0);
            return before - s.MonsterLife(0);
        }
        (string, int) stat = ("grant_unholy_might_to_minions_for_X_ms_when_they_revive", 10_000);
        int plain = Of(1);
        Assert.Equal(plain * 1.3, Of(1, stat), 2.01);
        Assert.Equal(plain * 1.3, Of(-4.9, stat), 2.01);     // 9.9 seconds after it
        Assert.Equal((plain, plain), (Of(-6, stat), Of(double.NegativeInfinity, stat)));
    }

    [Fact]
    public void A_dying_minion_explodes()
    {
        if (Off) return;
        (int Lost, int Life) Of(int share)
        {
            var s = Minions.World(["Skeletal Warrior"], [], monsterAt: 205);
            if (share > 0) s.BonusPlayerStats["unique_minions_explode_on_death_for_%_max_life_as_physical_damage_in_2m_radius"] = share;
            Minions.Run(s, 0.1, 1);
            int life = s.MinionLife(s.MinionIds[0])!.Value, before = s.MonsterLife(0);
            var minion = East.Call(s, "FindMinion", s.MinionIds[0])!;
            var cell = ((int, int))typeof(InstanceSessionPoe2).GetMethod("MinionCell", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [minion, 1.0])!;
            Assert.True(Math.Abs(cell.Item1 - 205) + Math.Abs(cell.Item2 - 200) < 15);
            WornStats.Call(s, "MinionExplodes", minion, 1.0);
            s.Tick(1.001);
            return (before - s.MonsterLife(0), life);
        }
        var with = Of(10);
        Assert.Equal(with.Life * 0.1, with.Lost - Of(0).Lost, 1.01);
    }

    [Fact]
    public void A_revived_minion_gives_unholy_might()
    {
        if (Off) return;
        (bool Before, bool On, bool Gone, int Chaos) Of(params (string, int)[] stats)
        {
            var s = WithMinions(stats);
            uint first = s.MinionIds[0];
            var list = (System.Collections.IList)East.Field(s, "_minions")!;
            bool before = s.PlayerUnholyMight(1);
            Assert.NotNull(WornStats.Call(s, "Unsummon", 0, 1.0));
            double t = 1;
            int count = list.Count;
            for (; t < 12 && list.Count == count; t += 1 / 30.0) s.Tick(t);
            Assert.True(list.Count > count);
            return (before, s.PlayerUnholyMight(t) && s.PlayerUnholyMight(t + 9.9), s.PlayerUnholyMight(t + 10.1), s.CombatStats(t).GetValueOrDefault("non_skill_base_all_damage_%_to_gain_as_chaos"));
        }
        Assert.Equal((false, true, false, 30), Of(("gain_unholy_might_for_X_ms_when_one_of_your_minions_is_revived", 10_000)));
        Assert.Equal((false, false, false, 0), Of());
    }

    [Fact]
    public void A_kill_with_the_weapon_explodes_by_the_impales()
    {
        if (Off) return;
        (int Lost, int Impales) Of(int impales, params (string, int)[] local)
        {
            var s = ItemWorldPoe2.World([Low.Worn(ItemWorldPoe2.Plain("One Hand Mace"), local) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(ItemWorldPoe2.Plain("One Hand Mace"))) }], monsters: [ItemWorldPoe2.Dummies(null, (205, 200))[0] is var m ? m with { Object = m.Object with { Life = 1000 } } : null!, ItemWorldPoe2.Dummies(null, (205, 215))[0]]);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            foreach (string end in new[] { "minimum", "maximum" }) s.BonusPlayerStats[$"attack_{end}_added_fire_damage"] = 5000;
            s.BonusPlayerStats["cannot_extract_impale"] = 1;
            var on = (Dictionary<int, List<(double Stored, double Until, GameServer.Core.World.DamageType Type)>>)East.Field(s, "_impales")!;
            on[0] = [.. Enumerable.Range(0, impales).Select(_ => (10.0, 60.0, GameServer.Core.World.DamageType.Physical))];
            double t = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
            Assert.Equal(0, s.MonsterLife(0));
            s.Tick(t + 0.05);
            return (100_000_000 - s.MonsterLife(1), impales);
        }
        const string Stat = "local_explode_on_kill_%_maximum_life_as_physical_damage_per_impale";
        Assert.Equal((0, 0, 30), (Of(3).Lost, Of(0, (Stat, 1)).Lost, Of(3, (Stat, 1)).Lost));
    }

    [Fact]
    public void Glory_comes_every_two_seconds()
    {
        if (Off) return;
        double Of(double seconds, params (string, int)[] stats)
        {
            const string gem = "HammerOfTheGodsPlayer";
            var (s, t) = Bench.Enter(Bench.Scenes["plain"] with { Weapon = null }, Stats(stats), gem);
            s.Tick(t);
            Bench.Play(s, t, t + seconds);
            return s.GloryOf(gem);
        }
        const string Stat = "skill_glory_gain_per_2_seconds";
        Assert.Equal((0, 0, 5, 10), (Of(5), Of(1.5, (Stat, 5)), Of(2.5, (Stat, 5)), Of(4.5, (Stat, 5))));
        Assert.Equal(7.5, Of(2.5, (Stat, 5), ("glory_generation_+%", 50)), 0.001);
    }

    [Fact]
    public void Spent_combo_gives_guard()
    {
        if (Off) return;
        (int Guard, bool Later, bool Gone) Of(int combo, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(stats));
            WornStats.Call(s, "ComboSpent", combo, t);
            return (s.PlayerGuard(t), s.PlayerGuard(t + 0.5 * combo - 0.01) > 0, s.PlayerGuard(t + 0.5 * combo + 0.01) == 0);
        }
        const string Stat = "unique_gain_x_guard_for_500_ms_per_combo_lost_using_skills";
        Assert.Equal((700, true, true), Of(4, (Stat, 700)));
        Assert.Equal((0, 0), (Of(4).Guard, Of(0, (Stat, 700)).Guard));
    }

    [Fact]
    public void Endurance_charges_cost_life()
    {
        if (Off) return;
        double Of(int charges, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats([("base_maximum_life", 100_000), .. stats]));
            for (int k = 0; k < charges; k++) s.GainChargesWithStats(ChargeTypePoe2.Endurance, 1, t, null).ToList();
            t = Bench.Play(s, t, t + 0.5);
            int before = s.PlayerLife + s.PlayerEnergyShield;
            Bench.Play(s, t, t + 5);
            return before - s.PlayerLife - s.PlayerEnergyShield;
        }
        const string Stat = "self_chaos_damage_taken_per_minute_per_endurance_charge";
        double none = Of(2);
        double Resisted(int amount) => 5 * amount * (1 - Bench.Enter(Bench.Scenes["plain"], Stats()).Session.PlayerResistance(Poe2DamageType.Chaos, 1) / 100.0);
        Assert.Equal(Resisted(200), Of(2, (Stat, 6000)) - none, 40.0);
        Assert.Equal(Resisted(100), Of(1, (Stat, 6000)) - none, 25.0);
        Assert.Equal(0, Of(0, (Stat, 6000)) - none, 1.0);
    }

    [Fact]
    public void The_first_dodge_roll_goes_further_and_the_next_less_far()
    {
        if (Off) return;
        double Of(double since, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats([("base_movement_velocity_+%", 0), .. stats]));
            s.Tick(t);
            typeof(InstanceSessionPoe2).GetField("_rolledAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(s, t - since);
            object sums = WornStats.Call(s, "RollSumsAt", t)!;
            return (int)sums.GetType().GetProperty("Distance")!.GetValue(sums)!;
        }
        (string, int) first = ("dodge_roll_travel_distance_+_if_not_dodge_rolled_recently", 20), next = ("dodge_roll_travel_distance_+_if_dodge_rolled_recently", -10);
        double plain = Of(100);
        Assert.Equal((plain + 20, plain - 10, plain), (Of(4.1, first, next), Of(3.9, first, next), Of(3.9)));
    }

    static int Volley(string gem, params (string, int)[] stats)
    {
        string bow = PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 6 && Poe2Items.IsGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
        var (s, _) = Bench.Enter(Bench.Scenes["plain"] with { Weapon = bow }, Stats(stats), gem);
        return (int)WornStats.Call(s, "AttackProjectileCount", InstanceGemsPoe2.GemSkillId(0), 1, (ushort)1)!;
    }

    [Fact]
    public void Rain_skills_fire_more_projectiles()
    {
        if (Off) return;
        const string One = "rain_skills_fire_X_additional_projectiles", More = "bow_rain_skills_number_of_arrows_+%";
        int rain = Volley("RainOfArrowsPlayer"), other = Volley("LightningArrowPlayer");
        Assert.Equal((rain + 1, other), (Volley("RainOfArrowsPlayer", (One, 1)), Volley("LightningArrowPlayer", (One, 1))));
        Assert.Equal(((int)((rain + 6) * 1.5), other), (Volley("RainOfArrowsPlayer", (One, 6), (More, 50)), Volley("LightningArrowPlayer", (More, 50))));
    }

    [Fact]
    public void More_bells_stand()
    {
        if (Off) return;
        const string Bell = "TempestBellPlayer", Strike = "KillingPalmPlayer";
        int Standing(int added)
        {
            var s = East.InFight([Bell, Strike], 1, 1, East.Still(206, 200));
            if (added > 0) s.BonusPlayerStats["bell_limit_+"] = added;
            double at = 1;
            for (int k = 0; k < 5; k++)
            {
                East.GiveCombo(s, InstanceGemsPoe2.GemSkillId(0), 4, at);
                East.Use(s, at, at + 1.2, x: 6);
                at += 1.2;
            }
            return s.StandingObjects.Count;
        }
        Assert.Equal((1, 3), (Standing(0), Standing(2)));
    }

    [Fact]
    public void A_kill_loads_a_bolt()
    {
        if (Off) return;
        const string Stat = "chance_to_load_a_bolt_on_killing_an_enemy_%";
        var crossbow = ItemWorldPoe2.Types.Values.First(t => t.Name == "Tense Crossbow");
        int Of(int kills, params (string, int)[] stats)
        {
            var gem = PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Fragmentation Rounds");
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(crossbow) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(crossbow)) }],
                monsters: ItemWorldPoe2.Dummies(null, (215, 200)), gems: [new(gem.Hash, 1, 0)]);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            for (int k = 0; k < kills; k++) WornStats.Call(s, "KillRewards", 0, 1.0 + k);
            return s.LoadedBolts(InstanceGemsPoe2.GemSkillId(0));
        }
        Assert.Equal((0, 1), (Of(1), Of(1, (Stat, 100))));
        Assert.Equal(Of(50, (Stat, 100)), Of(51, (Stat, 100)));   // no more than a load
    }

    [Fact]
    public void An_attack_takes_an_endurance_charge_for_chaos_damage()
    {
        if (Off) return;
        (int Damage, int Left) Of(int charges, params (string, int)[] stats)
        {
            var (s, _, damage) = Low.Swing([], [("critical_strike_chance_+%", -100), ("attack_minimum_added_fire_damage", 1000), ("attack_maximum_added_fire_damage", 1000), .. stats],
                before: x => { if (charges > 0) x.GainChargesWithStats(ChargeTypePoe2.Endurance, charges, 0.9, null).ToList(); });
            return (damage, s.Charges(ChargeTypePoe2.Endurance, 2));
        }
        const string Stat = "attack_consume_endurance_charge_to_gain_%_of_damage_as_chaos";
        var plain = Of(2);
        var with = Of(2, (Stat, 150));
        Assert.Equal((2, 1), (plain.Left, with.Left));
        Assert.Equal(plain.Damage * 2.5, with.Damage, 2.01);
        Assert.Equal(Of(0).Damage, Of(0, (Stat, 150)).Damage);
    }

    [Fact]
    public void Full_energy_shield_is_sacrificed_for_maximum_resistances()
    {
        if (Off) return;
        (int Shield, int[] Fire) Of(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats([("base_maximum_energy_shield", 500), ("base_fire_damage_resistance_%", 1000), .. stats]));
            s.SetPools(shield: s.Sheet.MaximumEnergyShield);
            s.Tick(t);
            int left = s.PlayerEnergyShield, now = s.PlayerResistance(Poe2DamageType.Fire, t + 0.3);
            return (left, [now, s.PlayerResistance(Poe2DamageType.Fire, t + 3.9), s.PlayerResistance(Poe2DamageType.Fire, t + 4.1)]);
        }
        var plain = Of();
        Assert.True(plain.Shield >= 500);
        Assert.Equal([75, 75, 75], plain.Fire);
        var with = Of(("keystone_everlasting_sacrifice", 1));
        Assert.InRange(with.Shield, 0, 20);   // what it recharged since
        Assert.Equal([80, 80, 75], with.Fire);
    }

    [Fact]
    public void A_reviving_minion_is_sacrificed_for_arrows()
    {
        if (Off) return;
        const string Arrows = "sacrifice_minion_to_fire_X_additional_arrows", Physical = "sacrificed_minion_bow_attacks_gain_%_of_damage_as_extra_physical";
        string bow = PresetWorldPoe2.Items.Values.Where(t => t.Wieldable == 6 && Poe2Items.IsGearBase(t)).OrderBy(t => t.DropLevel).ThenBy(t => t.Row).First().Id;
        (int Gain, int Count, int Waiting) Of(bool dead, string gem, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"] with { Weapon = bow }, Stats(stats), gem);
            if (dead) WornStats.Call(s, "ReviveLater", InstanceGemsPoe2.GemSkillId(1), 1000, t);
            int gain = (int)WornStats.Call(s, "SacrificeForArrows", Bench.GemOf(gem), t)!;
            var arrows = ((ushort Sequence, int Count))East.Field(s, "_minionArrows")!;
            int count = (int)WornStats.Call(s, "AttackProjectileCount", InstanceGemsPoe2.GemSkillId(0), 1, arrows.Sequence)!;
            return (gain, count, ((System.Collections.ICollection)East.Field(s, "_reviving")!).Count);
        }
        var plain = Of(true, "LightningArrowPlayer");
        Assert.Equal(0, plain.Gain);
        Assert.Equal((35, plain.Count + 3, 1), Of(true, "LightningArrowPlayer", (Arrows, 3), (Physical, 35)));
        Assert.Equal((0, plain.Count, 0), Of(false, "LightningArrowPlayer", (Arrows, 3), (Physical, 35)));
        Assert.Equal(0, Of(true, "SparkPlayer", (Arrows, 3), (Physical, 35)).Gain);
    }

    [Fact]
    public void A_freeze_is_consumed_once_more()
    {
        if (Off) return;
        bool[] Of(string method, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(stats));
            East.Freeze(s, 0, t + 60);
            var frozen = new List<bool>();
            for (int k = 0; k < 3 && s.IsMonsterFrozen(0, t); k++, t += 0.1)
            {
                if (method == "ConsumeAilment") WornStats.Call(s, method, 0, InfusionPoe2.Cold, t);
                else WornStats.Call(s, method, 0, t);
                frozen.Add(s.IsMonsterFrozen(0, t + 0.01));
            }
            return [.. frozen];
        }
        foreach (string method in new[] { "ConsumeFreeze", "ConsumeAilment" })
        {
            Assert.Equal([false], Of(method));
            Assert.Equal([true, false], Of(method, ("freeze_consumptions_+", 1)));
        }
    }

    [Fact]
    public void Electrocuted_monsters_count_as_frozen_for_skills()
    {
        if (Off) return;
        const string Stat = "skills_treat_electrocuted_targets_as_frozen";
        double Of(bool held, params (string, int)[] stats) => Bench.Strike(Bench.Scenes["plain"] with { Roll = 0.4, Before = (s, t) =>
            { if (held) WornStats.Call(s, "Electrocute", 0, t); return t; } }, Stats([("critical_strike_chance_+%", -100), .. stats]), "FireballPlayer").Hit;
        double plain = Of(true);
        (string, int) more = ("damage_+%_vs_frozen_enemies", 100);
        Assert.Equal(plain, Of(true, more));
        Assert.Equal(plain * 2, Of(true, more, (Stat, 1)), 2.01);
        Assert.Equal(Of(false), Of(false, more, (Stat, 1)));
        (bool Before, bool After) Consumed(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["plain"], Stats(stats));
            WornStats.Call(s, "Electrocute", 0, t);
            bool was = s.MonsterElectrocuted(0, t + 0.01);
            WornStats.Call(s, "ConsumeFreeze", 0, t + 0.01);
            return (was, s.MonsterElectrocuted(0, t + 0.02));
        }
        Assert.Equal(((true, false), (true, true)), (Consumed((Stat, 1)), Consumed()));
    }
}
