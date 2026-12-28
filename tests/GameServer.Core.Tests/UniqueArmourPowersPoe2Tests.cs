using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.UniqueArmourHitsPoe2Tests;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>More of what unique helmets, body armours, gloves and boots do (InstanceSessionPoe2.UniqueArmourPowers.cs), each with its
/// stat and without it. The amounts are the texts' and KeywordPopups'.</summary>
public class UniqueArmourPowersPoe2Tests
{
    static double Probe(string name, params (string, int)[] stats) => Bench.Probes[name](Bench.Plain, Stats(stats));

    static InstanceSessionPoe2 Beside(IReadOnlyList<Poe2Monster> monsters, params (string, int)[] stats)
    {
        var s = ItemWorldPoe2.World([], monsters: monsters);
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        s.Tick(0.9);
        return s;
    }

    static void TakeOff(InstanceSessionPoe2 s)
    {
        s.BonusPlayerStats.Clear();
        WornStats.Call(s, "ForgetCombatStats");
    }

    static List<byte[]> Now(object? messages) => [.. (IEnumerable<byte[]>)messages!];

    // ---- Movement ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Queen_of_the_Forest_moves_by_the_evasion_rating_alone()
    {
        if (Off) return;
        const string Queen = "movement_speed_is_only_base_+1%_per_x_evasion_rating";
        (int Evasion, int Walk, int Sprint) Of(int evasion, int queen, int boots = 0)
        {
            var type = ItemWorldPoe2.Plain("Boots") with { Armour = null };
            var s = ItemWorldPoe2.World(boots == 0 ? [] : [ItemWorldPoe2.Item(type, [ItemWorldPoe2.With(("base_movement_velocity_+%", boots))]) with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }]);
            (s.BonusPlayerStats[Queen], s.BonusPlayerStats["base_evasion_rating"]) = (queen, evasion - (boots == 0 ? 0 : (int)Math.Round(s.PlayerEvasion(1)) - 7));
            s.Tick(0.9);
            return ((int)Math.Round(s.PlayerEvasion(1)), s.Sheet.MovementPermyriad, s.Sheet.MovementPermyriadWith(50));
        }
        // 7 of the character's own. The client's result for 600 with the sprint's 50 is 76.
        Assert.Equal((600, 2600, 7600), Of(593, 600));
        Assert.Equal((599, 2500, 7500), Of(592, 600));
        Assert.Equal((12_000, 4500, 9500), Of(11_993, 600));
        Assert.Equal((60_000, 7500, 12_500), Of(59_993, 600));
        // Nothing else counts, and without the item everything else does.
        Assert.Equal((600, 2600, 7600), Of(593, 600, boots: 30));
        Assert.Equal((600, 3000, 8000), Of(593, 0, boots: 30));
    }

    // ---- Costs ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Casting_a_spell_sacrifices_life_for_energy_shield()
    {
        if (Off) return;
        const string Stat = "sacrifice_%_maximum_life_to_gain_as_es_on_spell_cast";
        // What the scene of the cost has at most.
        int maximum = (int)SkillsEastWorldPoe2.Field(Bench.Enter(Hits.Scene("plain", ("base_maximum_mana", 5000), ("base_maximum_life", 5000)), null, "FireballPlayer").Session, "_maximumLife")!;
        Assert.True(maximum > 5000);
        Assert.Equal(0, Probe("fireball life cost"));
        foreach (int share in new[] { 5, 15 }) Assert.Equal(maximum * share / 100, Probe("fireball life cost", (Stat, share)));

        (int Life, int Shield) Cast(int share, int life)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats((Stat, share), ("base_maximum_energy_shield", 5000)), "FireballPlayer");
            WornStats.Set(s, "_maximumLife", 10_000);
            s.SetPools(life: life, shield: 0);
            Now(WornStats.Call(s, "SacrificeForShield", InstanceGemsPoe2.GemSkillId(0), t));
            return (life - s.PlayerLife, s.PlayerEnergyShield);
        }
        Assert.Equal(((0, 0), (500, 500), (1500, 1500)), (Cast(0, 8000), Cast(5, 8000), Cast(15, 8000)));
        Assert.Equal((99, 99), Cast(5, 100));   // never the last point
    }

    [Fact]
    public void Mana_costs_hurt()
    {
        if (Off) return;
        int cost = (int)Probe("fireball cost");
        Assert.True(cost >= 4, $"{cost}");
        // A hit (KeywordPopups TakeManaCostAsDamage): "damage taken" is added, armour takes off, chaos resistance nothing.
        int Lost(int share, params (string, int)[] more)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats([(PainOfCost, share), ("base_maximum_mana", 5000), ("base_maximum_life", 5000), .. more]), "FireballPlayer");
            s.Arrange("mana", t, "off");
            t = Bench.Play(s, t, t + 0.1);
            int before = s.PlayerLife;
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            s.Tick(t + 0.01);
            return before - s.PlayerLife;
        }
        Assert.Equal((0, cost * 25 / 100, cost), (Lost(0), Lost(25), Lost(100)));
        Assert.Equal(cost + 20, Lost(100, ("physical_damage_taken_+", 20)));
        Assert.InRange(Lost(100, ("base_physical_damage_reduction_rating", cost * 10)), cost * 0.4, cost * 0.6);   // armour of ten times the hit: half
        Assert.Equal(cost, Lost(100, ("base_chaos_damage_resistance_%", 50)));
        // It has no action hit, by which alone the client learns of a stun, so it stuns on neither side.
        var (big, now) = Bench.Enter(Bench.Plain, Stats((PainOfCost, 100_000), ("base_maximum_mana", 5000), ("base_maximum_life", 5000)), "FireballPlayer");
        big.StunMessages = true;
        big.Arrange("mana", now, "off");
        now = Bench.Play(big, now, now + 0.1);
        big.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), big.MonsterId(0), 205, 200), now);
        big.Tick(now + 0.01);
        Assert.False(big.PlayerStunned(now + 0.01));
    }

    const string PainOfCost = "skills_deal_you_x%_of_mana_cost_as_physical_damage";

    // Mana Tempest's cost a second: damage over time, which armour does not lower.
    [Theory]
    [InlineData(25)]
    [InlineData(100)]
    public void Mana_costs_per_second_hurt_over_time(int share)
    {
        if (Off) return;
        (int Mana, int Life) Lost(int of, int armour)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats((PainOfCost, of), ("base_maximum_mana", 5000), ("base_maximum_life", 5000), ("base_physical_damage_reduction_rating", armour)), "ManaTempestPlayer");
            s.Arrange("mana", t, "off");
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            t = Bench.Play(s, t, t + 1.5);
            Assert.NotNull(s.ManaTempestDrain);
            int mana = 0, life = 0;
            for (double at = t; at < t + 2; at += 0.05)
            {
                var (m, l) = ((int)SkillsEastWorldPoe2.Field(s, "_playerMana")!, s.PlayerLife);
                WornStats.Call(s, "TempestTick", at);
                mana += m - (int)SkillsEastWorldPoe2.Field(s, "_playerMana")!;
                life += l - s.PlayerLife;
            }
            return (mana, life);
        }
        var hurt = Lost(share, 100_000);
        Assert.True(hurt.Mana > 50, $"{hurt}");
        Assert.Equal(hurt.Mana * share / 100.0, hurt.Life, 1.0);
        Assert.Equal(0, Lost(0, 0).Life);
    }

    [Fact]
    public void Attacks_cost_a_share_of_the_maximum_mana_more()
    {
        if (Off) return;
        const string Stat = "attacks_base_mana_cost_+_%_of_maximum_mana";
        int maximum = (int)Bench.Probes["mana"](Bench.Plain with { Weapon = Bench.BaseOf(6) }, Stats(("base_maximum_mana", 5000)));
        Assert.Equal(maximum * 6 / 100, Probe("lightning arrow cost", (Stat, 6)) - Probe("lightning arrow cost"));
        Assert.Equal(Probe("fireball cost"), Probe("fireball cost", (Stat, 6)));
    }

    [Fact]
    public void Cooldowns_are_shorter_by_whole_seconds()
    {
        if (Off) return;
        double Seconds(int ms) => Probe("frost bomb cooldown", ("unique_cooldown_modifier_ms", ms));
        double whole = Seconds(0);
        Assert.True(whole > 2.2, $"{whole}");
        Assert.Equal(whole - 1, Seconds(-1000), 0.07);
        Assert.Equal(whole - 2, Seconds(-2000), 0.07);
        Assert.Equal(0.1, Seconds(-60_000), 0.07);
        // The record that the client keeps its own cooldown by.
        double cry = Probe("warcry cooldown");
        Assert.Equal((cry - 1000, cry - 2000), (Probe("warcry cooldown", ("unique_cooldown_modifier_ms", -1000)), Probe("warcry cooldown", ("unique_cooldown_modifier_ms", -2000))));
    }

    // ---- The player's hits ------------------------------------------------------------------------------------------

    static int Increase(InstanceSessionPoe2 s, int i, double now) =>
        (int)WornStats.Call(s, "TargetIncrease", i, s.CombatStats(now), true, false, now, false)!;

    [Fact]
    public void Rare_and_unique_enemies_take_more_for_each_second_in_the_presence()
    {
        if (Off) return;
        const string Stat = "unique_damage_+%_vs_rare_or_unique_enemy_per_second_ever_in_presence_up_to_max";
        InstanceSessionPoe2 Of(int each)
        {
            var monsters = ItemWorldPoe2.Dummies(null, (205, 200), (206, 200), (207, 200), (320, 200)).ToList();
            foreach (var (i, rarity) in new[] { (0, MonsterRarity.Rare), (1, MonsterRarity.Unique), (3, MonsterRarity.Rare) })
                monsters[i] = monsters[i] with { Object = monsters[i].Object with { Rarity = rarity } };
            return Beside(monsters, (Stat, each));
        }
        var (without, with) = (Of(0), Of(4));
        double t = Bench.Play(with, 0.9, 4.2);
        Bench.Play(without, 0.9, 4.2);
        Assert.Equal((12, 12, 0, 0), (Increase(with, 0, t), Increase(with, 1, t), Increase(with, 2, t), Increase(with, 3, t)));
        Assert.Equal(0, Increase(without, 0, t));
        t = Bench.Play(with, t, 56);
        Assert.Equal(200, Increase(with, 0, t));
    }

    [Fact]
    public void Spell_damage_counts_for_attacks()
    {
        if (Off) return;
        (string, int) flag = ("additive_spell_damage_modifiers_apply_to_attack_damage", 1);
        double Mace(string type, params (string, int)[] stats) => Bench.Strike(Hits.Scene("with a mace", ("critical_strike_chance_+%", -100),
            ($"attack_minimum_added_{type}_damage", 100_000), ($"attack_maximum_added_{type}_damage", 100_000)), Stats(stats), null).Hit;
        foreach (string type in new[] { "physical", "fire", "cold", "lightning" })
        {
            double plain = Mace(type);
            Assert.Equal(plain, Mace(type, ("spell_damage_+%", 50)));
            Assert.Equal(plain * 1.5, Mace(type, ("spell_damage_+%", 50), flag), plain * 0.001);
            Assert.Equal(plain * 0.7, Mace(type, ("spell_damage_+%", -30), flag), plain * 0.001);
        }
        Assert.Equal(Mace("fire") * 1.4, Mace("fire", ("spell_fire_damage_+%", 40), flag), Mace("fire") * 0.001);
        double Fireball(params (string, int)[] stats) => Bench.Strike(Hits.Scene("plain", ("critical_strike_chance_+%", -100)), Stats(stats), "FireballPlayer").Hit;
        Assert.Equal(Fireball(("spell_damage_+%", 50)), Fireball(("spell_damage_+%", 50), flag));
    }

    [Fact]
    public void Penetration_goes_down_to_minus_fifty()
    {
        if (Off) return;
        const string Stat = "elemental_penetration_can_go_down_to_override";
        double Taken(int penetration, int value, Poe2SkillKinds.Element element = Poe2SkillKinds.Element.Fire)
        {
            var s = Beside(ItemWorldPoe2.Dummies(null, (205, 200)), (Stat, value), ("base_reduce_enemy_fire_resistance_%", penetration), ("base_reduce_enemy_chaos_resistance_%", penetration));
            return Math.Round(s.MonsterTakenMore(0, element, 1), 4);
        }
        Assert.Equal((1, 1.3, 1.5), (Taken(30, 0), Taken(30, 1), Taken(80, 1)));
        Assert.Equal((1, 1), (Taken(0, 1), Taken(30, 1, Poe2SkillKinds.Element.Chaos)));
        var world = Beside([], (Stat, 1));
        int Left(Poe2DamageType type, int resistance, int penetration) => (int)WornStats.Call(world, "PenetratedBy", type, resistance, penetration)!;
        Assert.Equal((-30, -50, -60, 0), (Left(Poe2DamageType.Cold, 20, 50), Left(Poe2DamageType.Lightning, 20, 100), Left(Poe2DamageType.Fire, -60, 50), Left(Poe2DamageType.Chaos, 20, 50)));
    }

    // ---- Culling ----------------------------------------------------------------------------------------------------

    static double Threshold(InstanceSessionPoe2 s) => Math.Round((double)WornStats.Call(s, "CullThreshold", 0, 1.0)!, 4);

    [Fact]
    public void Executioner_doubles_the_culling_threshold_and_the_damage_on_low_life()
    {
        if (Off) return;
        (double Threshold, int Low, int Full, bool Buff) Of(int value, bool off = false)
        {
            var s = Beside(ItemWorldPoe2.Dummies(null, (205, 200), (206, 200)), ("has_executioner_buff", value));
            double t = Bench.Play(s, 0.9, 1.2);
            s.LeaveMonsterLife(0, 35_000_000);   // 35 %
            if (off) { TakeOff(s); t = Bench.Play(s, t, t + 0.2); }
            return (Threshold(s), Increase(s, 0, t), Increase(s, 1, t), s.WornStacks("executioner") == 1);
        }
        Assert.Equal((1, 0, 0, false), Of(0));
        Assert.Equal((2, 100, 0, true), Of(1));
        Assert.Equal((1, 0, 0, false), Of(1, off: true));
        double plain = Probe("culled from");
        Assert.True(plain > 0);
        Assert.Equal(2 * plain, Probe("culled from", ("has_executioner_buff", 1)), 0.01);
    }

    [Fact]
    public void Culling_a_target_gives_Fear_Incarnate()
    {
        if (Off) return;
        const string Stat = "grant_fear_incarnate_stack_on_culling_enemies", Buff = "fear_incarnate_buff";
        var s = Beside(ItemWorldPoe2.Dummies(null, [.. Enumerable.Range(0, 25).Select(k => (205 + k, 200))]), (Stat, 1));
        double t = 1;
        void Cull(int i) => Now(WornStats.Call(s, "OnCull", i, t));
        Cull(0);
        Assert.Equal((1, 1.1), (s.WornStacks(Buff), Threshold(s)));
        Cull(0);   // the same one is culled once
        Cull(1);
        Assert.Equal((2, 1.2), (s.WornStacks(Buff), Threshold(s)));
        t = Bench.Play(s, t, 10);
        Cull(2);
        t = Bench.Play(s, t, 19.8);
        Assert.Equal((3, 1.3), (s.WornStacks(Buff), Threshold(s)));
        t = Bench.Play(s, t, 20.3);
        Assert.Equal((0, 1), (s.WornStacks(Buff), Threshold(s)));
        for (int i = 3; i < 25; i++) Cull(i);
        Assert.Equal((20, 3), (s.WornStacks(Buff), Threshold(s)));

        // A real one: Power Siphon on a monster in its range, and with too much life.
        int Struck(int value, int life) => Bench.Strike(Bench.Plain with { Before = (w, at) => { w.SetMonsterLife(0, life); return at; } }, Stats((Stat, value)), "PowerSiphonPlayer").Session.WornStacks(Buff);
        Assert.Equal((0, 1, 0), (Struck(0, 5_000_000), Struck(1, 5_000_000), Struck(1, 90_000_000)));
    }

    [Fact]
    public void Culling_a_target_gives_Fear_Overwhelming()
    {
        if (Off) return;
        const string Stat = "grant_fear_overwhelming_stack_on_culling_enemies", Buff = "fear_overwhelming_buff";
        var s = Beside(ItemWorldPoe2.Dummies(null, [.. Enumerable.Range(0, 25).Select(k => (205 + k, 200))]), (Stat, 1));
        double t = 1;
        int Area() => ((Dictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", t)!).GetValueOrDefault("attack_area_of_effect_+%");
        void Cull(int i) => Now(WornStats.Call(s, "OnCull", i, t));
        int bare = Area();
        Cull(0);
        Cull(0);   // the same one is culled once
        Cull(1);
        Assert.Equal((2, 10, 0), (s.WornStacks(Buff), Area() - bare, s.WornStacks("fear_incarnate_buff")));
        t = Bench.Play(s, t, 10.8);
        Assert.Equal((2, 10), (s.WornStacks(Buff), Area() - bare));
        t = Bench.Play(s, t, 11.3);
        Assert.Equal((0, 0), (s.WornStacks(Buff), Area() - bare));
        for (int i = 2; i < 25; i++) Cull(i);
        Assert.Equal((20, 100), (s.WornStacks(Buff), Area() - bare));
    }

    // ---- Immobilising -----------------------------------------------------------------------------------------------

    // A monster of 100 000 life, whose bars take that much without the monsters' own table.
    static InstanceSessionPoe2 Bars(params (string, int)[] stats)
    {
        var monsters = ItemWorldPoe2.Dummies(null, (205, 200)).ToList();
        monsters[0] = monsters[0] with { Object = monsters[0].Object with { Life = 100_000 } };
        var s = Beside(monsters, stats);
        s.StunBar = s.StunMessages = true;
        s.StunRandom = new ItemWorldPoe2.Always(0.999999);
        return s;
    }

    [Fact]
    public void Enemies_are_immobilised_at_half_the_buildup()
    {
        if (Off) return;
        const string Stat = "crowd_control_effects_are_triggered_at_%_poise_threshold_instead";
        // How many hits of a thousand it takes.
        int Until(int value, Func<InstanceSessionPoe2, object?> hit, Func<InstanceSessionPoe2, bool> done)
        {
            var s = Bars((Stat, value));
            for (int n = 1; n < 5000; n++)
            {
                Now(hit(s));
                if (done(s)) return n;
            }
            return -1;
        }
        foreach (var (hit, done) in new (Func<InstanceSessionPoe2, object?>, Func<InstanceSessionPoe2, bool>)[]
        {
            (s => WornStats.Call(s, "BarColdLightning", 0, 1000, 0, 1.0, false, 1.0, 0u, 1.0), s => s.IsMonsterFrozen(0, 1)),
            (s => WornStats.Call(s, "BarColdLightning", 0, 0, 1000, 1.0, true, 1.0, 0u, 1.0), s => s.MonsterElectrocuted(0, 1)),
            (s => WornStats.Call(s, "StunMonster", 0, 1000, 0, 1.0), s => s.MonsterHeavyStunned(0, 1)),
        })
        {
            int whole = Until(0, hit, done);
            Assert.True(whole > 10, $"{whole}");
            Assert.InRange(Until(50, hit, done), whole / 2.0, whole / 2.0 + 1);
        }
    }

    [Fact]
    public void Some_hits_never_immobilise_and_lightning_or_physical_ones_can()
    {
        if (Off) return;
        (string, int)[] never = [("cannot_immobilise_enemies", 1)];
        (bool Frozen, bool Electrocuted, bool Pinned, bool Stunned, double Bars) After(string scene, string? gem, string type, params (string, int)[] stats)
        {
            string of = gem is null ? "attack" : "spell";
            var use = Bench.Strike(Hits.Scene(scene, ($"{of}_minimum_added_{type}_damage", 5_000_000), ($"{of}_maximum_added_{type}_damage", 5_000_000)), Stats(stats), gem);
            var s = use.Session;
            var bars = s.MonsterBars(0);
            return (s.IsMonsterFrozen(0, use.At), s.MonsterElectrocuted(0, use.At), s.MonsterPinned(0, use.At),
                s.MonsterHeavyStunned(0, use.At), bars.Freeze + bars.Electrocute + s.MonsterPinShare(0));
        }
        Assert.True(After("plain", "IceNovaPlayer", "cold").Frozen);
        Assert.Equal((false, false, false, false, 0), After("plain", "IceNovaPlayer", "cold", never));
        // Kitoko's Current, "Lightning damage from Hits Contributes to Electrocution Buildup".
        (string, int) electrocutes = ("base_lightning_damage_can_electrocute", 1), pins = ("base_physical_damage_can_pin", 1);
        Assert.Equal((false, true), (After("plain", "SparkPlayer", "lightning").Electrocuted, After("plain", "SparkPlayer", "lightning", electrocutes).Electrocuted));
        Assert.Equal((false, false, false, false, 0), After("plain", "SparkPlayer", "lightning", [electrocutes, .. never]));
        // Bushwhack, "Physical Damage is Pinning".
        var (plain, pinned, held) = (After("with a mace", null, "physical"), After("with a mace", null, "physical", pins), After("with a mace", null, "physical", [pins, .. never]));
        Assert.Equal((false, true, false), (plain.Pinned, pinned.Pinned, held.Pinned));
        Assert.Equal((true, false, 0), (plain.Stunned, held.Stunned, held.Bars));
    }

    // ---- What a damage type inflicts ----------------------------------------------------------------------------------

    static (double Ignites, double Chills, double Freezes, double Shocks) Inflicted(string gem, string type, params (string, int)[] stats)
    {
        var use = Bench.Strike(Hits.Scene("plain", ("critical_strike_chance_+%", -100), ($"spell_minimum_added_{type}_damage", 20_000), ($"spell_maximum_added_{type}_damage", 20_000)), Stats(stats), gem);
        var s = use.Session;
        bool ignited = s.MonsterFlammability(0, use.At) > 0 || s.MonsterSpellDot(0) > 0;
        bool frozen = s.IsMonsterFrozen(0, use.At) || s.MonsterBars(0).Freeze > 0;
        return (ignited ? 1 : 0, s.MonsterChillSlow(0, use.At) > 0 ? 1 : 0, frozen ? 1 : 0, s.MonsterShockFactor(0, use.At) > 1 ? 1 : 0);
    }

    [Fact]
    public void Converted_fire_inflicts_what_the_other_type_does()
    {
        if (Off) return;
        (string, int) cold = ("non_skill_base_fire_damage_%_to_convert_to_cold", 100), lightning = ("non_skill_base_fire_damage_%_to_convert_to_lightning", 100);
        Assert.Equal((1, 0, 0, 0), Inflicted("FireballPlayer", "fire"));
        Assert.Equal((0, 1, 1, 0), Inflicted("FireballPlayer", "fire", cold));
        Assert.Equal((0, 0, 0, 1), Inflicted("FireballPlayer", "fire", lightning));
        // Blueflame Bracers: "Cold Damage from Hits also Contributes to Flammability and Ignite Magnitudes".
        Assert.Equal((1, 1, 1, 0), Inflicted("FireballPlayer", "fire", cold, ("cold_damage_can_ignite", 1)));
        // "Physical damage from Hits Contributes to Chill Magnitude and Freeze Buildup" (0x142706820).
        Assert.Equal((1, 0, 0, 0), Inflicted("FireballPlayer", "physical"));
        Assert.Equal((1, 1, 1, 0), Inflicted("FireballPlayer", "physical", ("physical_damage_from_hits_also_contributes_to_chill_and_freeze", 1)));
        // A million added, beside which the gem's own roll is nothing; without a shock, which would raise its second hit.
        double Hit(params (string, int)[] stats) => Bench.Strike(Hits.Scene("plain", ("critical_strike_chance_+%", -100), ("shock_chance_+%", -100), ("spell_minimum_added_fire_damage", 1_000_000), ("spell_maximum_added_fire_damage", 1_000_000)),
            Stats(stats), "FireballPlayer").Hit;
        double plain = Hit(), near = plain * 0.002;
        Assert.True(plain > 500_000);
        Assert.Equal(plain, Hit(cold), near);
        Assert.Equal(plain, Hit(lightning), near);
        Assert.Equal(plain * 2, Hit(("lightning_damage_+%", 100), lightning), near);
        Assert.Equal(plain * 2, Hit(("cold_damage_+%", 100), cold), near);
        Assert.Equal(plain, Hit(("lightning_damage_+%", 100)), near);
    }

    [Fact]
    public void The_Three_Dragons_exchange_the_ailments()
    {
        if (Off) return;
        (string, int) fire = ("unique_fire_damage_shocks", 1), cold = ("unique_cold_damage_ignites", 1), lightning = ("unique_lightning_damage_freezes", 1);
        Assert.Equal((1, 0, 0, 0), Inflicted("FireballPlayer", "fire", cold, lightning));
        Assert.Equal((0, 0, 0, 1), Inflicted("FireballPlayer", "fire", fire));
        Assert.Equal((0, 1, 1, 0), Inflicted("IceNovaPlayer", "cold", fire, lightning));
        Assert.Equal((1, 0, 0, 0), Inflicted("IceNovaPlayer", "cold", cold));
        Assert.Equal((0, 0, 0, 1), Inflicted("SparkPlayer", "lightning", fire, cold));
        Assert.Equal((0, 0, 1, 0), Inflicted("SparkPlayer", "lightning", lightning));
    }

    // ---- Defence ----------------------------------------------------------------------------------------------------

    [Fact]
    public void The_energy_shield_reduces_elemental_damage()
    {
        if (Off) return;
        int Lost(Poe2DamageType type, int percent, int shield = 1000)
        {
            var (life, es) = Struck(Arena(type, shield: shield, stats: [("current_energy_shield_%_as_elemental_damage_reduction", percent), ("base_resist_all_elements_%", 50)]));
            return life + es;
        }
        // As a thousand armour against a hit of a thousand.
        int with = (int)Math.Round(1000 * (1 - Poe2CombatRules.ArmourReduction(1000, 1000)), MidpointRounding.AwayFromZero);
        Assert.Equal(909, with);
        foreach (var type in new[] { Poe2DamageType.Fire, Poe2DamageType.Cold }) Assert.Equal((1000, with, 1000), (Lost(type, 0), Lost(type, 100), Lost(type, 100, shield: 0)));
        Assert.Equal((1000, Lost(Poe2DamageType.Chaos, 0)), (Lost(Poe2DamageType.Physical, 100), Lost(Poe2DamageType.Chaos, 100)));
    }

    [Fact]
    public void Leviathan_Scales_grow_and_are_lost_to_stuns()
    {
        if (Off) return;
        const string Buff = "leviathan_plate_stack";
        (string, int)[] worn = [("unique_body_armour_gain_1_leviathan_plate_every_Xms", 4000), ("gain_X_leviathan_plate_stacks_per_endurance_charge_consumed", 3)];
        var s = Arena(stats: [.. worn, ("base_physical_damage_reduction_rating", 10_000)]);
        double t = Bench.Play(s, 0.9, 4.7);
        Assert.Equal((0, 10_000), (s.WornStacks(Buff), Math.Round(s.PlayerArmour(t))));
        t = Bench.Play(s, t, 9.2);
        Assert.Equal((2, 10_800, 50), (s.WornStacks(Buff), Math.Round(s.PlayerArmour(t)), s.CombatStats(t).GetValueOrDefault("base_armour_%_applies_to_lightning_damage")));
        s.GainCharges(ChargeTypePoe2.Endurance, 3, t);
        _ = s.ConsumeCharges(ChargeTypePoe2.Endurance, 2, t, out _).ToList();
        Assert.Equal(8, s.WornStacks(Buff));
        _ = s.ConsumeCharges(ChargeTypePoe2.Endurance, 1, t, out _).ToList();
        Assert.Equal((10, 14_000), (s.WornStacks(Buff), Math.Round(s.PlayerArmour(t))));
        s.StunMessages = true;
        s.StunRandom = new ItemWorldPoe2.Always(0);
        s.SetPools(life: 20_000);   // the zombie struck all the while
        Struck(s, 9000, t);
        Assert.Equal(9, s.WornStacks(Buff));
        TakeOff(s);
        t = Bench.Play(s, t, t + 0.2);
        Assert.Equal((0, 0), (s.WornStacks(Buff), s.CombatStats(t).GetValueOrDefault("armour_+%_final")));
        // Without the item a consumed charge gives none.
        var plain = Arena();
        plain.GainCharges(ChargeTypePoe2.Endurance, 1, 1);
        _ = plain.ConsumeCharges(ChargeTypePoe2.Endurance, 1, 1, out _).ToList();
        Bench.Play(plain, 1, 9);
        Assert.Equal(0, plain.WornStacks(Buff));
    }

    [Fact]
    public void Consumed_frenzy_charges_give_Daressos_Dance()
    {
        if (Off) return;
        const string Buff = "daressos_dance";
        (string, int) gain = ("gain_x_daressos_dance_when_you_consume_a_frenzy_charge", 1), lose = ("lose_x_daressos_dance_stacks_when_you_take_damage_from_a_hit", 1);
        InstanceSessionPoe2 With(params (string, int)[] stats)
        {
            var s = Arena(stats: [.. stats, ("base_evasion_rating", 9993)]);
            s.GainCharges(ChargeTypePoe2.Frenzy, 3, 1);
            _ = s.ConsumeCharges(ChargeTypePoe2.Frenzy, 3, 1, out _).ToList();
            return s;
        }
        Assert.Equal((0, 0), (With().WornStacks(Buff), With(lose).WornStacks(Buff)));
        var dancer = With(gain, lose);
        Assert.Equal((3, 3000, 6), (dancer.WornStacks(Buff), dancer.PlayerDeflection(1), dancer.CombatStats(1).GetValueOrDefault("skill_speed_+%")));
        Struck(dancer);
        Assert.Equal((2, 2000), (dancer.WornStacks(Buff), dancer.PlayerDeflection(1)));
        var kept = With(gain);
        Struck(kept);
        Assert.Equal(3, kept.WornStacks(Buff));
        for (int n = 0; n < 4; n++)
        {
            kept.GainCharges(ChargeTypePoe2.Frenzy, 3, 1);
            _ = kept.ConsumeCharges(ChargeTypePoe2.Frenzy, 3, 1, out _).ToList();
        }
        Assert.Equal((10, 20), (kept.WornStacks(Buff), kept.CombatStats(1).GetValueOrDefault("skill_speed_+%")));
    }

    [Fact]
    public void The_presence_drives_enemies_mad()
    {
        if (Off) return;
        var s = Beside(ItemWorldPoe2.Dummies(null, (205, 200), (320, 200)), ("enemies_in_your_presence_gain_a_stack_of_gruelling_madness_every_second", 1));
        (int, double) At(int i, double now) => (s.MonsterMadness(i), Math.Round(s.MonsterMoveSpeed(i, now), 4));
        Assert.Equal((0, 1), At(0, 1));
        double t = Bench.Play(s, 0.9, 2.1);
        Assert.Equal((1, 0.85), At(0, t));
        t = Bench.Play(s, t, 4.1);
        // Two more: the slow is 20 % stronger.
        Assert.Equal(((3, 0.82), (0, 1)), (At(0, t), At(1, t)));
        t = Bench.Play(s, t, 14);
        Assert.Equal((10, 0.715), At(0, t));
        // Another slow is stronger too: Maim's.
        TakeOff(s);
        double from = t;
        while (s.MonsterMadness(0) == 10 && t < from + 5) t = Bench.Play(s, t, t + 0.05);
        double first = t;
        while (s.MonsterMadness(0) == 9 && t < first + 5) t = Bench.Play(s, t, t + 0.05);
        Assert.Equal(2, t - first, 0.15);
        t = Bench.Play(s, t, t + 17);
        Assert.Equal((0, 1), At(0, t));
    }

    // ---- Recovery ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Life_leech_goes_to_the_energy_shield()
    {
        if (Off) return;
        (int Life, int Shield) Leeched(int value)
        {
            var s = Arena(shield: 1, stats: ("convert_all_life_leech_to_energy_shield_leech", value));
            WornStats.Set(s, "_maximumEnergyShield", 1000);
            s.SetPools(life: 5000, shield: 1, lostAt: 1);
            int life = s.PlayerLife;
            Now(WornStats.Call(s, "Leech", InstanceCombatPoe2.LifePool, 100.0));
            Bench.Play(s, 1, 3);
            return (s.PlayerLife - life, s.PlayerEnergyShield - 1);
        }
        var (plain, converted) = (Leeched(0), Leeched(1));
        Assert.InRange(plain.Life - converted.Life, 99, 101);
        Assert.Equal(0, plain.Shield);
        Assert.InRange(converted.Shield, 99, 101);
    }

    [Fact]
    public void Recouped_life_is_recouped_as_energy_shield_too()
    {
        if (Off) return;
        (int Life, int Shield) Back(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(("damage_taken_goes_to_life_over_4_seconds_%", 20), ("life_recoup_also_applies_to_energy_shield", value), ("base_maximum_life", 10_000), ("base_maximum_energy_shield", 1000)));
            s.SetPools(shield: 0, lostAt: t);
            Struck(s, at: t);
            int life = s.PlayerLife;
            Bench.Play(s, t, t + 3);   // before the shield recharges
            return (s.PlayerLife - life, s.PlayerEnergyShield);
        }
        var (plain, both) = (Back(0), Back(1));
        Assert.Equal((plain.Life, 0), (both.Life, plain.Shield));
        Assert.True(both.Life > 40);
        Assert.Equal(both.Life, both.Shield, 1.0);   // as much as the life
    }

    [Fact]
    public void Life_flasks_that_do_not_recover_life()
    {
        if (Off) return;
        Assert.True(Probe("life from a flask") > 0);
        Assert.Equal(0, Probe("life from a flask", ("base_life_flasks_do_not_recover_life", 1)));
        Assert.Equal(Probe("mana from a flask"), Probe("mana from a flask", ("base_life_flasks_do_not_recover_life", 1)));
    }
}
