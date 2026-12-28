using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;
using Low = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>Shrine effects of unique weapons, explosions of the slain, Chaos Incarnate, the lowest resistance, the parry's range and
/// spells in a circle.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponShrinesPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Bag(InstanceSessionPoe2 s, double at) => (Dictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", at)!;
    static void Play(InstanceSessionPoe2 s, double from, double to) { for (double t = from; t < to; t += 1 / 30.0) s.Tick(t); }

    static SavedItem Of(string unique, params (string Stat, int Value)[] local)
    {
        string id = ItemWorldPoe2.Uniques.All.First(u => u.Name == unique).Base;
        var type = ItemWorldPoe2.Types.Values.First(t => t.Id == id);
        return Low.Worn(type, local) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) };
    }

    [Fact]
    public void The_hammer_gives_a_shrine_every_ten_seconds()
    {
        if (Off) return;
        InstanceSessionPoe2 With(int on, double roll)
        {
            var s = ItemWorldPoe2.World([Of("The Hammer of Faith", ("local_gain_shrine_buff_every_10_seconds", on))], monsters: ItemWorldPoe2.Dummies(null, (205, 200)), roll: roll);
            s.CombatRandom = new ItemWorldPoe2.Always(0.999);
            s.Tick(1);
            return s;
        }
        (string Id, int Value)[][] gives =
        [
            [("skill_speed_+%", 60), ("base_movement_velocity_+%", 40)], [("global_armour_evasion_energy_shield_+%", 100), ("maximum_life_+%", 50)],
            [("mana_regeneration_rate_per_minute_%", 600), ("life_regeneration_rate_per_minute_%", 600)],
            [("base_resist_all_elements_%", 50), ("additional_maximum_all_resistances_%", 10)], [("always_crit", 1)],
        ];
        for (int k = 0; k < gives.Length; k++)
        {
            var s = With(1, (k + 0.5) / gives.Length);
            var before = gives[k].Select(g => Bag(s, 1).GetValueOrDefault(g.Id)).ToList();
            int life = s.Sheet.MaximumLife;
            Play(s, 1.1, 10.9);
            Assert.Empty(s.HammerShrineBuffs(10.9));
            Play(s, 10.9, 11.2);
            string buff = Assert.Single(s.HammerShrineBuffs(11.2));
            Assert.True(s.HasBuff(s.PlayerId, buff, 11.2));
            Assert.Equal(gives[k].Select((g, n) => before[n] + g.Value), gives[k].Select(g => Bag(s, 11.2).GetValueOrDefault(g.Id)));
            if (k == 1) Assert.True(s.Sheet.MaximumLife > life);
            Assert.True(ItemWorldPoe2.Attack(s, 11.3).Damage > 0);
            Assert.Equal(k == 4, s.LastAttackCritical);
        }
        // Each lasts 20 seconds: the first is gone when the third is not.
        var once = With(1, 0.1);
        Play(once, 1.1, 12);
        ItemWorldPoe2.TakeOff(once, Poe2Equipment.Weapon1Row, 12);
        Play(once, 12, 30.8);
        Assert.Single(once.HammerShrineBuffs(30.8));
        Play(once, 30.8, 31.3);
        Assert.Empty(once.HammerShrineBuffs(31.3));
        Assert.Equal(0, Bag(once, 31.3).GetValueOrDefault("skill_speed_+%"));
        var none = With(0, 0.1);
        Play(none, 1.1, 12);
        Assert.Empty(none.HammerShrineBuffs(12));
    }

    [Fact]
    public void The_slain_explode_for_a_quarter_of_their_life_as_chaos()
    {
        if (Off) return;
        int Lost(int on)
        {
            var s = ItemWorldPoe2.World([Of("Palm of the Dreamer", ("has_unique_chaos_shrine_effect", on))], monsters: ItemWorldPoe2.Dummies(null, (205, 200), (208, 200)));
            s.Tick(1);
            Assert.Equal(on != 0, s.HasBuff(s.PlayerId, "shrine_gloom_2", 1));
            WornStats.Call(s, "OnMonsterKilled", 0, 0, 1.0);
            Play(s, 1.01, 1.3);
            return 100_000_000 - s.MonsterLife(1);
        }
        Assert.Equal(25_000_000, Lost(1));
        Assert.Equal(0, Lost(0));
    }

    [Theory]
    [InlineData("has_unique_fire_shrine_effect", "Guiding Palm of the Heart", "shrine_fire_2")]
    [InlineData("has_unique_lightning_shrine_effect", "Guiding Palm of the Mind", "shrine_lightning_2")]
    [InlineData("has_unique_cold_shrine_effect", "Guiding Palm of the Eye", "shrine_cold_2")]
    public void A_guiding_palm_shows_its_shrine(string stat, string unique, string buff)
    {
        if (Off) return;
        var s = ItemWorldPoe2.World([Of(unique, (stat, 1))]);
        s.Tick(1);
        Assert.True(s.HasBuff(s.PlayerId, buff, 1));
        ItemWorldPoe2.TakeOff(s, Poe2Equipment.Weapon1Row, 1.1);
        s.Tick(1.2);
        Assert.False(s.HasBuff(s.PlayerId, buff, 1.2));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    public void A_critical_kill_explodes(int percent)
    {
        if (Off) return;
        int Lost(int share, int critical)
        {
            var type = ItemWorldPoe2.Plain("One Hand Mace");
            var s = ItemWorldPoe2.World([Low.Worn(type, ("local_explode_on_kill_with_crit_%_physical_damage_to_deal", share)) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }],
                monsters: ItemWorldPoe2.Dummies(null, (205, 200), (211, 200)));
            s.BonusPlayerStats["critical_strike_chance_+%"] = critical;
            s.Tick(0.5);
            East.SetLife(s, 0, 1);
            ItemWorldPoe2.Attack(s, 1);
            Play(s, 2, 2.5);
            Assert.Equal(0, s.MonsterLife(0));
            return 100_000_000 - s.MonsterLife(1);
        }
        Assert.Equal(1_000_000.0 * percent, Lost(percent, 10_000_000), 10_000.0);
        Assert.True(Lost(percent, -100) < 100_000 && Lost(0, 10_000_000) < 100_000);
    }

    [Fact]
    public void Chaos_incarnate_makes_attacks_chaos_and_their_ignites_too()
    {
        if (Off) return;
        const string Stat = "keystone_chaos_incarnate";
        (double Hit, bool Fire, bool Chaos) Of_(int on, int chaosResist, params (string, int)[] more)
        {
            var type = ItemWorldPoe2.Plain("One Hand Mace");
            var s = Hits.World([Low.Worn(type, (Stat, on)) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }], Hits.Level, monsterStats: ("base_chaos_damage_resistance_%", 50));
            foreach (var (id, v) in more) s.BonusPlayerStats[id] = v;
            s.BonusPlayerStats["base_reduce_enemy_chaos_resistance_%"] = chaosResist;
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            s.BonusPlayerStats["ailment_chance_+%"] = 100_000_000;
            var (damage, seconds) = ItemWorldPoe2.Attack(s, 1);
            var dots = s.MonsterDots(0).Select(d => d.Key).ToList();
            return (damage, dots.Contains("ignite"), dots.Contains(InstanceSessionPoe2.ChaosIgnite));
        }
        (string, int)[] cold = [("attack_minimum_added_cold_damage", 1000), ("attack_maximum_added_cold_damage", 1000)];
        var with = Of_(1, 0, cold);
        var without = Of_(0, 0, cold);
        Assert.Equal((false, true), (with.Fire, with.Chaos));
        Assert.Equal((false, false), (without.Fire, without.Chaos));     // physical and cold damage ignite nobody
        // Penetrating chaos resistance counts for all of it, and for nothing without the keystone.
        Assert.Equal(without.Hit, Of_(0, 50, cold).Hit);
        Assert.Equal(2.0, Of_(1, 50, cold).Hit / with.Hit, 0.01);
    }

    [Fact]
    public void Enemies_resist_by_their_lowest_resistance()
    {
        if (Off) return;
        const string Stat = "enemies_in_presence_elemental_damage_resisted_by_lowest_elemental_resistance";
        double Taken(int on, Poe2DamageType type, double distance = 5)
        {
            var s = ItemWorldPoe2.World([Of("Sacred Flame", (Stat, on))], monsters: ItemWorldPoe2.Dummies(null, (200 + (int)distance, 200)));
            s.Tick(1);
            // The Frost Bomb's kind of Exposure on every element, then fire alone 40 points further down.
            ((System.Collections.IDictionary)East.Field(s, "_exposed")!)[(0, Poe2DamageType.Fire, false)] = (40.0, 100.0);
            return (double)WornStats.Call(s, "RulesTaken", 0, type, 1.0, true, 0u, false)!;
        }
        Assert.Equal((1.4, 1.0, 1.0), (Taken(0, Poe2DamageType.Fire), Taken(0, Poe2DamageType.Cold), Taken(0, Poe2DamageType.Chaos)));
        Assert.Equal((1.4, 1.4, 1.4, 1.0), (Taken(1, Poe2DamageType.Fire), Taken(1, Poe2DamageType.Cold), Taken(1, Poe2DamageType.Lightning), Taken(1, Poe2DamageType.Chaos)));
        Assert.Equal(1.0, Taken(1, Poe2DamageType.Cold, 150));
    }

    [Fact]
    public void The_parry_strikes_back_at_a_shooter_too()
    {
        if (Off) return;
        int Lost(int on, bool near)
        {
            var s = ItemWorldPoe2.World([Of("Calgyra's Arc", ("infinite_active_block_distance", on))], monsters: ItemWorldPoe2.Dummies(null, (260, 200)));
            s.Tick(0.5);
            East.Raise(s, 260, 200, 1);
            WornStats.Call(s, "StrikeBackFromParry", 0, near, 1.1);
            Play(s, 1.11, 1.3);
            return 100_000_000 - s.MonsterLife(0);
        }
        Assert.True(Lost(1, false) > 0);
        Assert.Equal((0, Lost(1, false)), (Lost(0, false), Lost(0, true)));
    }

    [Fact]
    public void Spells_fire_in_a_circle_with_four_more()
    {
        if (Off) return;
        const string Stat = "spell_projectile_skills_fire_X_additional_projectiles_in_a_circle";
        // The angles of the projectiles round the release, in whole degrees.
        double[] Angles(int more)
        {
            var use = Bench.Strike(Bench.Scenes["plain"] with { Roll = 0.5 }, new Dictionary<string, int> { [Stat] = more }, "FireballPlayer", after: 0.05);
            var release = use.Session.LastRelease!.Value;
            return [.. release.Points.Select(p => (double)Math.Round(Math.Atan2(p.Y - release.Release.Spawn.Y, p.X - release.Release.Spawn.X) * 180 / Math.PI)).Order()];
        }
        double[] one = Angles(0), all = Angles(4);
        Assert.Equal((1, 5), (one.Length, all.Length));
        var gaps = all.Select((a, k) => k + 1 < all.Length ? all[k + 1] - a : all[0] + 360 - a);
        Assert.All(gaps, g => Assert.InRange(g, 71, 73));
    }
}
