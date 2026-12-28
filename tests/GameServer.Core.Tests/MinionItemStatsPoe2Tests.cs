using System.Collections;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The stats of items and passives that count the player's minions, or change them, their deaths and their revival: each with
/// and without it, by the amount its text says, on the real gems' minions.</summary>
public class MinionItemStatsPoe2Tests
{
    const string Warriors = "SummonSkeletalWarriorsPlayer";

    static InstanceSessionPoe2 World(string effect, params (string Stat, int Value)[] stats) => WorldOf(effect, [], [], stats);

    static InstanceSessionPoe2 WorldOf(string effect, IReadOnlyList<Poe2Monster> monsters, string[] others, params (string Stat, int Value)[] stats)
    {
        var s = Fight(effect, 1, monsters, CharacterClass.Witch, [], others);
        (s.BonusSpirit, s.CombatRules) = (2000, true);
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        Run(s, 0.1, 1);
        return s;
    }

    const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

    static object? Call(InstanceSessionPoe2 s, string method, params object?[] with)
    {
        var m = typeof(InstanceSessionPoe2).GetMethod(method, Any) ?? throw new MissingMethodException(method);
        object? made = m.Invoke(s, [.. with, .. m.GetParameters().Skip(with.Length).Select(p => p.DefaultValue)]);
        return made is IEnumerable<byte[]> sent ? sent.ToList() : made;
    }
    static T Player<T>(InstanceSessionPoe2 s, string field) => (T)SkillsEastWorldPoe2.Field(s, field)!;
    static IList Minions(InstanceSessionPoe2 s) => (IList)SkillsEastWorldPoe2.Field(s, "_minions")!;
    static T Get<T>(object of, string field) => (T)of.GetType().GetField(field)!.GetValue(of)!;
    static int Most(object minion) => (int)minion.GetType().GetProperty("MaximumLife")!.GetValue(minion)!;
    static void SetPlayer(InstanceSessionPoe2 s, string field, object value) => typeof(InstanceSessionPoe2)
        .GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(s, value);
    static void Set(object of, string field, object value) => of.GetType().GetField(field)!.SetValue(of, value);

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void Block_and_armour_count_the_undead(int each)
    {
        if (!Ready) return;
        var s = World(Warriors, ("additional_block_%_per_active_undead_minion", each), ("physical_damage_reduction_rating_per_active_undead_minion", 10 * each));
        var none = World("EssenceDrainPlayer", ("additional_block_%_per_active_undead_minion", each), ("physical_damage_reduction_rating_per_active_undead_minion", 10 * each));
        Assert.Equal(2, Minions(s).Count);
        Assert.Equal(2 * each, s.PlayerBlockChance(1) - none.PlayerBlockChance(1));
        Assert.Equal(20 * each, s.PlayerArmour(1) - none.PlayerArmour(1), 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void Damage_counts_the_minions(int each)
    {
        if (!Ready) return;
        double Of(string stat, string sum)
        {
            var s = World(Warriors, (stat, each));
            var bag = (IDictionary)Call(s, "OffenceBag", null, null, 1.0)!;
            Assert.Equal(2, bag[sum]);
            return (int)(bag[stat] ?? 0);
        }
        Assert.Equal(each, Of("damage_+%_per_active_minion", "number_of_active_minions"));
        Assert.Equal(each, Of("non_skill_base_all_damage_%_to_gain_as_chaos_per_active_undead_minion", "number_of_active_undead_minions"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void A_sprint_is_faster_for_each_persistent_minion(int each)
    {
        if (!Ready) return;
        var s = World(Warriors, ("sprint_movement_speed_+%_per_active_persistent_minion", each));
        int before = (int)Call(s, "SprintBonusPercent")!;
        typeof(InstanceSessionPoe2).GetField("_sprintMinions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(s, ((IEnumerable)Call(s, "ActiveMinions", 1.0)!).Cast<object>().Count(m => Get<bool>(m, "Persistent")));
        Assert.Equal(2 * each, (int)Call(s, "SprintBonusPercent")! - before);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void Undead_minions_cannot_be_killed(int stat, bool lives)
    {
        if (!Ready) return;
        var s = World(Warriors, ("undead_minions_cannot_die", stat));
        var m = Minions(s)[0]!;
        Call(s, "HurtMinion", m, Get<int>(m, "Life") + 100, 1.0);
        Assert.Equal((lives, lives ? 1 : 0), (Minions(s).Contains(m), Get<int>(m, "Life")));
    }

    [Theory]
    [InlineData(1.0, 1)]
    [InlineData(0.95, 1.03)]
    [InlineData(0.5, 1.3)]
    public void Undead_minions_deal_more_for_each_twentieth_missing(double life, double more)
    {
        if (!Ready) return;
        var s = World(Warriors, ("undead_minions_damage_+%_final_per_5%_of_maximum_life_missing", 3));
        var m = Minions(s)[0]!;
        Set(m, "Life", (int)(Most(m) * life));
        Assert.Equal(more, (double)Call(s, "UndeadMore", m)!, 6);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(10, 0)]
    [InlineData(0, 7)]
    public void A_minions_death_gives_ward_and_hurts(int ward, int hurts)
    {
        if (!Ready) return;
        var s = World(Warriors, ("recover_x%_of_maximum_ward_on_persistent_minion_death", ward), ("physical_damage_taken_on_minion_death", hurts));
        // No shield, and no ward to stand in for the life.
        SetPlayer(s, "_maximumWard", 1000);
        s.SetPools(life: 40, shield: 0, ward: 0);
        Call(s, "OnMinionKilled", Minions(s)[0], 1.0);
        Assert.Equal(40 - hurts, Player<int>(s, "_playerLife"));
        Assert.Equal(10 * ward, Player<int>(s, "_playerWard"));
    }

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(1, 1000, false)]
    [InlineData(0, 0, false)]
    public void Minions_have_onslaught_on_low_ward(int stat, int now, bool has)
    {
        if (!Ready) return;
        var s = World(Warriors, ("minions_in_presence_have_onslaught_while_you_are_on_low_ward", stat));
        SetPlayer(s, "_maximumWard", 1000);
        s.SetPools(ward: now);
        Assert.Equal(has, (bool)Call(s, "HasOnslaught", Minions(s)[0], 1.0)!);
    }

    [Fact]
    public void Undead_minions_reserve_less()
    {
        if (!Ready) return;
        var types = PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == Warriors).Effect.Types;
        var with = new Dictionary<string, int> { ["reservation_efficiency_+%_of_undead_minion_skills"] = 25 };
        Assert.Equal(1.25, Poe2PassiveStats.ReservationEfficiency(with, types), 6);
        Assert.Equal(1, Poe2PassiveStats.ReservationEfficiency(with, ["CreatesMinion"]), 6);
        Assert.Equal(1, Poe2PassiveStats.ReservationEfficiency(new Dictionary<string, int>(), types), 6);
    }

    [Fact]
    public void Minion_attack_speed_also_affects_the_player()
    {
        var stats = new Dictionary<string, int> { ["minion_attack_speed_+%"] = 10, ["minion_attack_and_cast_speed_+%"] = 5, ["attack_speed_+%"] = 3 };
        int Speed() => Poe2PassiveStats.SkillStats(stats, ["Attack"]).Where(x => x.Stat == "attack_speed_+%").Sum(x => x.Value);
        Assert.Equal(3, Speed());
        stats["additive_modifiers_to_minion_attack_speed_also_affect_you"] = 1;
        Assert.Equal(18, Speed());
        Assert.DoesNotContain(Poe2PassiveStats.SkillStats(stats, ["Spell"]), x => x.Stat == "base_cast_speed_+%");
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(10, 50)]
    public void A_spell_takes_a_minions_life_and_deals_more(int life, int more)
    {
        if (!Ready) return;
        double Dealt(bool with)
        {
            // Minions that stay with the player: the spell alone hurts the monster.
            var s = WorldOf("EssenceDrainPlayer", [Still(260, 200, 10_000_000)], [Warriors], with
                ? [("spells_remove_%_of_maximum_life_from_a_nearby_minion", life), ("spells_deal_%_more_damage_when_life_removed_from_a_nearby_minion", more)] : []);
            SetPlayer(s, "_maximumLife", 100);
            foreach (object m in Minions(s)) Set(m, "Life", Most(m));
            Call(s, "SpellDrains", Slot(0), 1.0);
            int taken = Minions(s).Cast<object>().Sum(m => Most(m) - Get<int>(m, "Life"));
            Assert.Equal(with ? life : 0, taken);
            return (double)Call(s, "DrainedMore", Slot(0))!;
        }
        Assert.Equal(1 + more / 100.0, Dealt(true) / Dealt(false), 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2000)]
    public void Bunkerbuster_brings_the_revival_forward(int ms)
    {
        if (!Ready) return;
        var s = WorldOf("BunkerbusterPlayer", [], [Warriors], ("minion_resummon_time_ms_removed_on_bunkerbuster_use", ms));
        var at = typeof(InstanceSessionPoe2).GetField("_reviveAt", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        at.SetValue(s, 9.0);
        Call(s, "BunkerbusterRevives", Slot(1));
        Assert.Equal(9, (double)at.GetValue(s)!);
        Call(s, "BunkerbusterRevives", Slot(0));
        Assert.Equal(9 - ms / 1000.0, (double)at.GetValue(s)!, 6);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 6)]
    public void A_life_flask_heals_the_minions(int stat, int healed)
    {
        if (!Ready) return;
        var s = World(Warriors, ("your_life_flasks_also_apply_to_your_minions", stat));
        foreach (object m in Minions(s)) Set(m, "Life", 1);
        Call(s, "FlaskHealsAllies", InstanceCombatPoe2.LifePool, 6.0, (int)Call(s, "LifeFlaskToMinions", new Dictionary<string, int>(), new Dictionary<string, int>(s.BonusPlayerStats))!, 1.0);
        Assert.All(Minions(s).Cast<object>(), m => Assert.Equal(1 + healed, Get<int>(m, "Life")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public void Raising_a_zombie_hurts(int share)
    {
        if (!Ready) return;
        var s = World("RaiseZombiePlayer", ("raise_zombie_self_physical_damage_%_of_maximum_life_and_energy_shield", share));
        int life = Player<int>(s, "_maximumLife"), shield = Player<int>(s, "_maximumEnergyShield");
        s.SetPools(life: life, shield: 0);
        Call(s, "ZombieHurts", 1.0);
        Assert.Equal(life - (int)Math.Round((life + shield) * share / 100.0, MidpointRounding.AwayFromZero), Player<int>(s, "_playerLife"));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(40, 40)]
    public void Minions_take_physical_as_lightning(int share, double lightning)
    {
        if (!Ready) return;
        // With all lightning resisted at the cap of 75 %, a quarter of the shifted part is left.
        double Taken(int shifted)
        {
            var s = WorldOf(Warriors, [Still(300, 200, 1000)], [], ("minion_physical_hit_and_dot_damage_%_taken_as_lightning", shifted), ("minion_lightning_damage_resistance_%", 500));
            var m = Minions(s)[0]!;
            var attack = Get<Poe2Monster>(m, "Monster").Attack!;
            return (int)Call(s, "AllyTakes", m, 0, attack, 10_000, 1.0)!;
        }
        Assert.InRange(1 - Taken(share) / Taken(0), lightning * 0.0075 - 0.02, lightning * 0.0075 + 0.02);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 6)]
    [InlineData(30, 40)]
    public void Life_and_mana_regenerate_faster_for_each_minion(int each, int more)
    {
        if (!Ready) return;
        var s = World(Warriors, ("life_and_mana_regeneration_rate_+%_for_each_minion_in_your_presence_capped", each));
        var none = World(Warriors);
        foreach (string stat in new[] { "life_regeneration_rate_+%", "mana_regeneration_rate_+%" })
            Assert.Equal(more, Stats(s).GetValueOrDefault(stat) - Stats(none).GetValueOrDefault(stat));
        static Dictionary<string, int> Stats(InstanceSessionPoe2 w) => (Dictionary<string, int>)Call(w, "CombatStatsLocked", 1.0)!;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(44)]
    public void Offerings_reach_farther(int percent)
    {
        if (!Ready) return;
        double Reach(int more)
        {
            var s = WorldOf("PainOfferingPlayer", [], [Warriors], ("offering_area_of_effect_+%", more));
            Run(s, 1, 1.1);
            var m = Minions(s)[0]!;
            var at = ((int X, int Y))Call(s, "MinionCell", m, 1.1)!;
            Use(s, 1.1, 4, at.X - 200, at.Y - 200);
            var offering = ((IList)SkillsEastWorldPoe2.Field(s, "_offerings")!)[0]!;
            return (double)offering.GetType().GetProperty("Radius")!.GetValue(offering)! - InstanceSessionPoe2.AreaSlack;
        }
        Assert.Equal(Math.Sqrt(1 + percent / 100.0), Reach(percent) / Reach(0), 6);
    }

    // ---- Defiler ----

    const string Eats = "consume_nearby_corpse_every_3_seconds_to_gain_bones_buff";

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 1, 2)]
    public void A_corpse_every_three_seconds_gives_defiler(int stat, int first, int second)
    {
        if (!Ready) return;
        var s = WorldOf("BoneCagePlayer", [Still(210, 200, 100), Still(214, 200, 100)], [], (Eats, stat));
        for (int i = 0; i < 2; i++) _ = s.DamageMonsterQuietly(i, 1000, 1).Count();
        Run(s, 1, 3.8);
        Assert.Equal(first, s.Defiler);
        Run(s, 3.8, 5);
        Assert.Equal(second, s.Defiler);
        Run(s, 5, 9);
        Assert.Equal(second, s.Defiler);        // no corpse is left
        Assert.Equal(second > 0, s.BuffsOn(InstanceSessionPoe2.DefaultPlayerId).Contains("bones_buff"));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1.1)]
    [InlineData(10, 1.1)]
    public void Defiler_makes_physical_spells_hit_harder(int defiler, double more)
    {
        if (!Ready) return;
        double Hit(int count)
        {
            var s = WorldOf("UnearthPlayer", [Still(214, 200, 10_000_000)], [], ("critical_strike_chance_+%", -100), ("spell_minimum_added_physical_damage", 5000), ("spell_maximum_added_physical_damage", 5000));
            SetPlayer(s, "_defiler", count);
            Use(s, 1, 2.5, 14, target: 0);
            return 10_000_000 - (int)s.MonsterLife(0);
        }
        Assert.InRange(Hit(defiler) / Hit(0), more - 0.01, more + 0.01);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3, 0, 0)]
    [InlineData(3, -150, 1)]
    public void Defiler_takes_from_a_physical_hit_and_is_lost(int defiler, int taken, int lost)
    {
        if (!Ready) return;
        double Hurt(int count, int flat)
        {
            var s = WorldOf(Warriors, [Still(300, 200, 1000)], [], ("bones_buff_physical_damage_taken_+", flat), ("lose_x_bones_buff_when_hit_with_physical_damage", lost));
            SetPlayer(s, "_defiler", count);
            SetPlayer(s, "_maximumLife", 9000);
            s.SetPools(life: 9000, shield: 0);
            var attack = Get<Poe2Monster>(Minions(s)[0]!, "Monster").Attack! with { MinimumDamage = 1000, MaximumDamage = 1000 };
            Call(s, "DamagePlayer", attack, 1.0, 0, false);
            Assert.Equal(Math.Max(0, count - (count > 0 ? lost : 0)), s.Defiler);
            return 9000 - Player<int>(s, "_playerLife");
        }
        double plain = Hurt(0, taken);
        Assert.True(plain > 500);
        Assert.Equal(defiler > 0 ? taken : 0, Hurt(defiler, taken) - plain);
    }

    [Theory]
    [InlineData("BoneCagePlayer", 0, false)]
    [InlineData("BoneCagePlayer", 30, true)]
    [InlineData("EssenceDrainPlayer", 30, false)]
    public void A_bone_spell_spends_defiler_for_critical_chance(string effect, int percent, bool spends)
    {
        if (!Ready) return;
        var s = World(effect, ("skill_consume_bones_buff_to_gain_critical_strike_chance_+%", percent));
        SetPlayer(s, "_defiler", 1);
        for (int use = 0; use < 2; use++)       // the second use finds none
        {
            Call(s, "SpendDefiler", Slot(0), 1.0);
            Assert.Equal(spends ? 0 : 1, s.Defiler);
            var t = new Dictionary<string, int>();
            Call(s, "AddDefiler", t, Slot(0));
            Assert.Equal(spends && use == 0 ? percent : 0, t.GetValueOrDefault("critical_strike_chance_+%"));
        }
    }

    static readonly Lazy<Poe2HitTypes> Types = new(() => Poe2HitTypes.Load(PresetWorldPoe2.Table("monster-hit-types.json")));

    // ---- damage, speed, area, cooldowns and life of the minions ----

    [Theory]
    [InlineData("minion_damage_+%_if_enemy_hit_recently", 20, 1.2)]
    [InlineData("minion_damage_+%_per_rage", 1, 1.1)]
    [InlineData("minion_damage_+%_per_different_command_skills_used_in_last_15_seconds", 7, 1.14)]
    [InlineData("minion_damage_+%_while_you_have_at_least_two_different_active_offerings", 25, 1)]
    public void Minions_deal_more_by_the_moment(string stat, int value, double more)
    {
        if (!Ready) return;
        double Deals(int v)
        {
            var s = World(Warriors, (stat, v));
            SetPlayer(s, "_hitEnemyAt", 0.9);
            SetPlayer(s, "_rage", 10);
            var used = Player<Dictionary<uint, double>>(s, "_commandsUsed");
            (used[1], used[2], used[3]) = (0.9, 0.5, -20);
            return (double)Call(s, "MinionDamageMoreOn", Minions(s)[0], -1, 1.0)!;
        }
        Assert.Equal(more, Deals(value) / Deals(0), 6);
    }

    // "Offering Skills have {0}% increased Buff effect": Soul Offering's spell damage.
    [Fact]
    public void An_offerings_buff_is_stronger()
    {
        if (!Ready) return;
        int Gives(int more)
        {
            var s = WorldOf("SoulOfferingPlayer", [], [Warriors], ("offering_spells_effect_+%", more));
            Use(s, 1, 2, 5);
            return s.OfferedSpellDamage(2.1);
        }
        int plain = Gives(0);
        Assert.True(plain > 0);
        Assert.InRange(Gives(50), plain * 1.5 - 1, plain * 1.5 + 1);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1.25)]
    public void Minions_deal_more_with_two_offerings(int offerings, double more)
    {
        if (!Ready) return;
        double Deals(int v)
        {
            var s = WorldOf("BoneOfferingPlayer", [], ["SoulOfferingPlayer", Warriors, "SummonSkeletalClericsPlayer"], ("minion_damage_+%_while_you_have_at_least_two_different_active_offerings", v));
            for (int k = 0; k < offerings; k++) Use(s, 1 + k, 2 + k, 5, slot: k);
            var m = Minions(s).Cast<object>().First(x => Get<object?>(x, "Spike") is null);
            return (double)Call(s, "MinionDamageMoreOn", m, -1, 1.0 + offerings)!;
        }
        Assert.Equal(more, Deals(25) / Deals(0), 6);
    }

    [Theory]
    [InlineData("minion_attack_speed_+%_per_five_rage", 5, "MinionSpeedMore", 1.1)]
    [InlineData("minion_command_skill_skill_speed_+%", 20, "CommandSpeed", 1.2)]
    public void Minions_act_faster(string stat, int value, string by, double more)
    {
        if (!Ready) return;
        double Speed(int v)
        {
            var s = World(Warriors, (stat, v));
            SetPlayer(s, "_rage", 10);
            return (double)Call(s, by, Minions(s)[0], 1.0)!;
        }
        Assert.Equal(more, Speed(value) / Speed(0), 6);
    }

    [Theory]
    [InlineData("minion_command_skill_cooldown_speed_+%", 25)]
    [InlineData("minion_cooldown_recovery_+%", 25)]
    [InlineData("undead_minion_command_skill_cooldown_speed_+%", 100)]
    public void Commands_recover_faster(string stat, int value)
    {
        if (!Ready) return;
        double Cooldown(int v)
        {
            var s = World("SummonSkeletalBrutesPlayer", (stat, v));
            var m = Minions(s)[0]!;
            return (double)Call(s, "CommandCooldown", m, Get<Poe2Monster>(m, "Monster").Kit!.Command!)!;
        }
        Assert.Equal(1 + value / 100.0, Cooldown(0) / Cooldown(value), 6);
    }

    [Theory]
    [InlineData("minion_skill_area_of_effect_+%")]
    [InlineData("minion_area_of_effect_+%")]
    public void Minions_areas_are_larger(string stat)
    {
        if (!Ready) return;
        double Reach(int v) { var s = World(Warriors, (stat, v)); return (double)Call(s, "MinionReach", Minions(s)[0])!; }
        Assert.Equal(1.2, Reach(44) / Reach(0), 6);
    }

    [Theory]
    [InlineData(0, 0.1)]
    [InlineData(50, 0.15)]
    public void Minions_recover_life_faster(int rate, double share)
    {
        if (!Ready) return;
        var s = World(Warriors, ("minion_life_regeneration_rate_per_minute_%", 600), ("minion_life_recovery_rate_+%", rate));
        var m = Minions(s)[0]!;
        // A life long enough for a tenth of it to be measured.
        var row = Get<Poe2Monster>(m, "Monster");
        Set(m, "Monster", row with { Object = row.Object with { Life = 100_000 } });
        Set(m, "Life", 1000);
        Run(s, 1, 2);
        Assert.InRange((Get<int>(m, "Life") - 1000) / 100_000.0, share * 0.93, share * 1.05);
    }

    [Theory]
    [InlineData("minion_hit_damage_stun_multiplier_+%")]
    [InlineData("minion_hit_damage_immobilisation_multiplier_+%")]
    public void Minions_build_up_more_stun(string stat)
    {
        if (!Ready) return;
        double Share(int v)
        {
            var s = Fight(Warriors, 1, [Still(208, 200, 1_000_000_000, level: 60)], CharacterClass.Witch, []);
            (s.BonusSpirit, s.CombatRules, s.StunBar, s.HitTypes, s.BonusPlayerStats[stat]) = (2000, true, true, Types.Value, v);
            Run(s, 0.1, 0.3);
            Call(s, "MinionDamagesMonster", Minions(s)[0], 0, 300, 0.3);
            return s.MonsterStunShare(0);
        }
        double plain = Share(0);
        Assert.InRange(plain, 0.0001, 0.6);
        Assert.InRange(Share(40) / plain, 1.38, 1.42);
    }

    [Theory]
    [InlineData(0, 0.5, 0)]
    [InlineData(4000, 0.5, 300)]
    [InlineData(4000, -4, 0)]
    public void Revived_minions_have_unholy_might(int ms, double revived, double chaos)
    {
        if (!Ready) return;
        var s = World(Warriors, ("grant_unholy_might_to_minions_for_X_ms_when_they_revive", ms));
        var m = Minions(s)[0]!;
        Set(m, "RevivedAt", revived);
        Assert.Equal(chaos, Math.Round(((DamagePoe2)Call(s, "MinionParts", m, 1000.0, 1.0)!).Chaos, 6));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public void Minions_revive_faster(int percent)
    {
        if (!Ready) return;
        double Back(int v)
        {
            var s = World(Warriors, ("minion_resummon_speed_+%", v));
            Call(s, "Unsummon", 0, 1.0);
            return Player<double>(s, "_reviveAt") - 1;
        }
        Assert.Equal(InstanceSessionPoe2.ReviveSeconds, Back(0), 6);
        Assert.Equal(1 + percent / 100.0, Back(0) / Back(percent), 6);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 3)]
    public void One_more_temporary_minion(int more, int stand)
    {
        if (!Ready) return;
        var s = World(Warriors, ("temporary_minion_limit_+", more));
        var type = PresetWorldPoe2.Minion("Metadata/Monsters/RaisedZombies/RaisedZombieStandard", 2) ?? Get<Poe2Monster>(Minions(s)[0]!, "Monster");
        for (int k = 0; k < 5; k++) Call(s, "SpawnMinion", type, (204 + 3 * k, 200), 20.0, 0x7777u, 2, 1.0);
        Assert.Equal(stand, s.MinionsOf(0x7777u).Count);
    }

    // ---- offerings ----

    [Theory]
    [InlineData(0, false, 0)]
    [InlineData(1, true, 0)]
    [InlineData(1, false, 5)]
    public void A_new_offering_cannot_be_damaged(int stat, bool unharmed, double later)
    {
        if (!Ready) return;
        var s = WorldOf("BoneOfferingPlayer", [], [Warriors], ("offerings_cannot_be_damaged_if_created_recently", stat));
        Use(s, 1, 2.5, 5);
        var spike = Minions(s).Cast<object>().First(x => Get<object?>(x, "Spike") is not null);
        Assert.Equal(unharmed, (bool)Call(s, "SpikeUnharmed", spike, 2.5 + later)!);
        Assert.False((bool)Call(s, "SpikeUnharmed", Minions(s).Cast<object>().First(x => Get<object?>(x, "Spike") is null), 2.5)!);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(30, 300)]
    public void The_player_recoups_what_the_offerings_lose(int percent, double life)
    {
        if (!Ready) return;
        var s = WorldOf("BoneOfferingPlayer", [], [Warriors], ("recoup_life_equal_to_%_of_hit_damage_dealt_to_your_offerings", percent));
        Use(s, 1, 2.5, 5);
        SetPlayer(s, "_maximumLife", 10_000);
        s.SetPools(life: 1000);
        Call(s, "SpikeRecoups", Minions(s).Cast<object>().First(x => Get<object?>(x, "Spike") is null), 1000, 2.5);     // no other minion's loss counts
        Call(s, "SpikeRecoups", Minions(s).Cast<object>().First(x => Get<object?>(x, "Spike") is not null), 1000, 2.5);
        Run(s, 2.5, 12);
        Assert.InRange(s.PlayerLife - 1000, life - 2, life + 2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void An_offering_gives_life(int percent)
    {
        if (!Ready) return;
        var s = WorldOf("BoneOfferingPlayer", [], [Warriors], ("recover_%_life_when_you_create_an_offering", percent));
        SetPlayer(s, "_maximumLife", 1000);
        s.SetPools(life: 100);
        Use(s, 1, 2.5, 5);
        Assert.Equal(100 + 10 * percent, s.PlayerLife);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void The_shield_recharges_when_the_minions_come_back(int stat, bool starts)
    {
        if (!Ready) return;
        var s = World(Warriors, ("energy_shield_recharge_start_when_minions_reform", stat));
        Call(s, "Unsummon", 0, 1.0);
        s.SetPools(lostAt: 8.9);
        SetPlayer(s, "_reviveAt", 9.0);
        Call(s, "ResummonTick", 9.0, null);
        Assert.Equal(starts, double.IsNegativeInfinity(Player<double>(s, "_lastHitAt")));
    }

    // ---- zombies ----

    [Theory]
    [InlineData("raise_zombie_does_not_consume_corpse_or_power_charge")]
    [InlineData("raised_zombies_have_infinite_duration")]
    [InlineData("raised_zombies_are_always_empowered")]
    public void Raised_zombies_and_what_items_say_of_them(string stat)
    {
        if (!Ready) return;
        (int Corpses, bool Forever, bool Empowered, int Charges) Raise(int v)
        {
            var s = WorldOf("RaiseZombiePlayer", [Still(214, 200, 100)], [], (stat, v));
            _ = s.DamageMonsterQuietly(0, 1000, 1).Count();
            Use(s, 1.2, 3, 14);
            var zombie = Assert.Single(Minions(s).Cast<object>());
            int corpses = ((ICollection)Call(s, "AllCorpses", 3.0)!).Count;
            var charged = WorldOf("RaiseZombiePlayer", [], [], (stat, v));
            charged.GainCharges(ChargeTypePoe2.Power, 1, 0.5);
            Use(charged, 1.2, 3, 14);
            Assert.Equal(3, Minions(charged).Count);
            return (corpses, double.IsPositiveInfinity(Get<double>(zombie, "Expires")), s.MinionFactors(Get<uint>(zombie, "Id")).Hit > 1.5, charged.Charges(ChargeTypePoe2.Power, 3));
        }
        Assert.Equal((0, false, false, 0), Raise(0));
        Assert.Equal((stat.Contains("does_not") ? 1 : 0, stat.Contains("infinite"), stat.Contains("empowered"), stat.Contains("does_not") ? 1 : 0), Raise(1));
    }

    [Theory]
    [InlineData("damage_+%_if_you_have_consumed_a_corpse_recently", "CorpseConsumed", "number_of_corpses_consumed_recently")]
    [InlineData("spell_damage_+%_if_minion_died_recently", "_minionKilledAt", "has_player_minion_been_killed_recently")]
    public void Damage_goes_by_a_corpse_or_a_death_lately(string stat, string at, string state)
    {
        if (!Ready) return;
        double Damage(double when)
        {
            var s = WorldOf("UnearthPlayer", [Still(214, 200, 10_000_000)], [], (stat, 100), ("critical_strike_chance_+%", -100), ("spell_minimum_added_physical_damage", 5000), ("spell_maximum_added_physical_damage", 5000));
            if (at != "CorpseConsumed") SetPlayer(s, at, when);
            else if (when > 0) Call(s, at, when);
            Assert.Equal(when > 0 ? 1 : 0, ((Dictionary<string, int>)Call(s, "OffenceBag", null, null, 1.0)!).GetValueOrDefault(state));
            Use(s, 1, 2.5, 14, target: 0);
            return 10_000_000 - (int)s.MonsterLife(0);
        }
        Assert.InRange(Damage(0.9) / Damage(-10), 1.98, 2.02);
    }
}
