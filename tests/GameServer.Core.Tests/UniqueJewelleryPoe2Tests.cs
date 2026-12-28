using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatWeaponOnHitPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What the lines of unique rings, amulets, belts, flasks and charms do, each with and without the line and by the amount it
/// says (Agents/docs/poe2-uniques-jewellery.md lists them, Data/item-stat-marks-jewellery.tsv names the test of each).</summary>
[Collection(SharedState.Name)]
public class UniqueJewelleryPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static object? Call(InstanceSessionPoe2 s, string name, params object?[] args) => WornStats.Call(s, name, args);
    static (InstanceSessionPoe2 S, double At) World(params (string, int)[] stats) => On(Bench.Plain, stats);
    static (InstanceSessionPoe2 S, double At) On(Bench.Scene scene, params (string, int)[] stats) => Bench.Enter(scene, Stats(stats));

    // Whole-number rolls in this order, then the lowest; no chance comes off.
    sealed class Script(params int[] rolls) : SteadyRandom(1)
    {
        int _next;
        public override int Next(int a, int b) => _next < rolls.Length ? Math.Clamp(rolls[_next++], a, Math.Max(a, b - 1)) : a;
        public override int Next(int b) => 0;
        public override double NextDouble() => 0.999999;
    }

    // One hit of 1000 (or the rolls) of a type by the monster beside the player: what its pools lost.
    internal static int Struck(InstanceSessionPoe2 s, double t, int low = 1000, int high = 1000, params int[] rolls)
    {
        WornStats.Set(s, "_random", new Script(rolls));
        s.CombatRandom = new ItemWorldPoe2.Always(0.999999);
        int before = s.PlayerLife + s.PlayerEnergyShield;
        Call(s, "DamagePlayer", new Poe2Monsters.Attack(low, high, 2000, 7, 21391, 26777), t, 1, false);
        return before - s.PlayerLife - s.PlayerEnergyShield;
    }
    internal static Bench.Scene Foe(Poe2DamageType type, params (string, int)[] stats) => Bench.Plain with { Foe = new(1, type, SwingMs: 600_000), Stats = Stats([("base_maximum_life", 50_000), .. stats]) };

    // ---- Recovery ----

    static readonly (string, int)[] Regenerates = [("base_life_regeneration_rate_per_minute", 6000), ("base_maximum_energy_shield", 5000), ("base_maximum_life", 5000)];

    static (int Life, int Shield) Recovered(bool full, params (string, int)[] stats)
    {
        var (s, t) = World([.. Regenerates, .. stats]);
        s.Tick(t);
        s.SetPools(life: full ? s.Sheet.MaximumLife : 1000, shield: 0, lostAt: t);
        int life = s.PlayerLife;
        Bench.Play(s, t, t + 1);
        return (s.PlayerLife - life, s.PlayerEnergyShield);
    }

    [Fact]
    public void Life_regeneration_goes_to_the_energy_shield()
    {
        if (Off) return;
        var (life, none) = Recovered(false);
        Assert.InRange(life, 99, 101);
        Assert.Equal(0, none);
        Assert.Equal((0, life), Recovered(false, ("regenerate_energy_shield_instead_of_life", 1)));
        Assert.Equal((0, 0), Recovered(true));
        Assert.Equal((0, life), Recovered(true, ("regenerate_energy_shield_instead_of_life", 1)));
        // Zealot's Oath: only what the full life has no room for.
        Assert.Equal((0, life), Recovered(true, ("keystone_zealots_oath", 1)));
        Assert.Equal((life, 0), Recovered(false, ("keystone_zealots_oath", 1)));
    }

    [Fact]
    public void Regeneration_that_is_not_applied_comes_every_four_seconds()
    {
        if (Off) return;
        int After(double seconds, params (string, int)[] stats)
        {
            var (s, t) = World([.. Regenerates, .. stats]);
            s.Tick(t);
            s.SetPools(life: 1000);
            Bench.Play(s, t, t + seconds);
            return s.PlayerLife - 1000;
        }
        (string, int) not = ("life_recovery_from_regeneration_is_not_applied", 1), every = ("recover_4_life_per_30_life_regeneration_per_minute_every_4_seconds", 1);
        Assert.Equal(0, After(4.2, not));
        Assert.Equal(0, After(3.9, not, every));
        // 100 a second: 200 times 4 life.
        Assert.Equal(800, After(4.2, not, every));
        Assert.Equal(1600, After(8.2, not, every));
    }

    [Fact]
    public void Only_flasks_recover_life_above_low_life()
    {
        if (Off) return;
        (string, int) stat = ("cannot_recover_above_low_life_except_flasks", 1);
        int After(bool flask, params (string, int)[] stats)
        {
            var (s, t) = World([("base_maximum_life", 5000), ("base_life_regeneration_rate_per_minute", flask ? 0 : 600_000), .. stats]);
            s.Tick(t);
            s.SetPools(life: s.Sheet.MaximumLife * (flask ? 35 : 34) / 100);
            if (flask) s.Handle(Convert.FromHexString("008C0000000000"), t);
            else Call(s, "RecoverPlayer", InstanceCombatPoe2.LifePool, 100_000.0);
            Bench.Play(s, t, t + 5);
            return s.PlayerLife - s.Sheet.MaximumLife * 35 / 100;
        }
        Assert.InRange(After(false, stat), -1, 1);
        Assert.True(After(false) > 1000);
        Assert.Equal(After(true), After(true, stat));
        Assert.True(After(true, stat) > 10);
    }

    [Fact]
    public void Life_from_a_flask_goes_to_the_energy_shield_too()
    {
        if (Off) return;
        (int Life, int Shield) Drunk(params (string, int)[] stats)
        {
            var (s, t) = World([("base_maximum_energy_shield", 5000), ("base_maximum_life", 5000), ("energy_shield_delay_-%", -99), .. stats]);
            s.Tick(t);
            s.SetPools(life: 1000, shield: 0, lostAt: t);
            s.Handle(Convert.FromHexString("008C0000000000"), t);
            Bench.Play(s, t, t + 5);
            return (s.PlayerLife - 1000, s.PlayerEnergyShield);
        }
        var (life, none) = Drunk();
        Assert.True(life > 10 && none == 0, $"{life} {none}");
        Assert.Equal((life, life), Drunk(("life_recovery_from_flasks_also_recovers_energy_shield", 1)));
        // At once too.
        Assert.Equal((life, life), Drunk(("life_recovery_from_flasks_also_recovers_energy_shield", 1), ("life_flask_recovery_is_instant", 1)));
    }

    [Fact]
    public void Flasks_on_a_low_pool_recover_at_once()
    {
        if (Off) return;
        int AtOnce(bool mana, bool low, params (string, int)[] stats)
        {
            var (s, t) = World([("base_maximum_life", 5000), ("base_maximum_mana", 5000), .. stats]);
            s.Tick(t);
            int from = low ? 500 : 3000;
            s.SetPools(life: from, mana: from);
            s.Handle(Convert.FromHexString("008C000000000" + (mana ? "1" : "0")), t);
            return (mana ? s.PlayerMana : s.PlayerLife) - from;
        }
        Assert.True(AtOnce(false, true, ("life_flask_recovery_is_instant_while_on_low_life", 1)) > 10);
        Assert.Equal((0, 0), (AtOnce(false, true), AtOnce(false, false, ("life_flask_recovery_is_instant_while_on_low_life", 1))));
        Assert.True(AtOnce(true, true, ("mana_flask_recovery_is_instant_while_on_low_mana", 1)) > 10);
        Assert.Equal((0, 0), (AtOnce(true, true), AtOnce(true, false, ("mana_flask_recovery_is_instant_while_on_low_mana", 1))));
    }

    [Fact]
    public void The_end_of_a_life_flask_gives_rage_to_the_strong()
    {
        if (Off) return;
        int Rage(int strength, params (string, int)[] stats)
        {
            var (s, t) = World([("base_maximum_life", 5000), ("additional_strength", strength), .. stats]);
            s.Tick(t);
            s.SetPools(life: 1000);
            s.Handle(Convert.FromHexString("008C0000000000"), t);
            var flowing = (System.Collections.ICollection)SkillsEastWorldPoe2.Field(s, "_recoveries")!;
            for (double end = t + 20; t < end && flowing.Count > 0;) t = Bench.Play(s, t, t + 1 / 30.0);
            return s.CurrentRage;
        }
        (string, int) stat = ("gain_x_rage_on_life_flask_effect_ended_if_at_least_200_strength", 20);
        Assert.InRange(Rage(500, stat), 19, 20);
        Assert.Equal((0, 0), (Rage(500), Rage(-1000, stat)));
    }

    [Fact]
    public void Missing_life_is_recovered_before_the_hit()
    {
        if (Off) return;
        int Left(params (string, int)[] stats)
        {
            var (s, t) = On(Foe(Poe2DamageType.Physical), stats);
            s.SetPools(life: 10_000);
            Struck(s, t);
            return s.PlayerLife;
        }
        int missing = On(Foe(Poe2DamageType.Physical)).S.Sheet.MaximumLife - 10_000;
        foreach (int share in new[] { 20, 30 }) Assert.Equal(Left() + missing * share / 100, Left(("missing_life_%_gained_as_life_before_hit", share)), 1.0);
        // It is there before the hit: one that would have killed does not.
        var (s, t) = On(Foe(Poe2DamageType.Physical), ("missing_life_%_gained_as_life_before_hit", 20));
        s.SetPools(life: 500);
        Struck(s, t);
        Assert.True(s.PlayerLife > 1000);
    }

    [Fact]
    public void Prevented_fire_damage_is_recouped()
    {
        if (Off) return;
        double Recouped(Poe2DamageType type, params (string, int)[] stats)
        {
            var (s, t) = On(Foe(type, ($"base_{type.ToString().ToLowerInvariant()}_damage_resistance_%", 500)), stats);
            Assert.Equal(250, Struck(s, t));
            return s.RecoupLeft;
        }
        Assert.Equal(75, Recouped(Poe2DamageType.Fire, ("fire_damage_prevented_recouped_as_life_%", 10)), 0.01);
        Assert.Equal((0, 0), (Recouped(Poe2DamageType.Fire), Recouped(Poe2DamageType.Cold, ("fire_damage_prevented_recouped_as_life_%", 10))));
    }

    [Fact]
    public void Maximum_life_is_lost_by_the_second()
    {
        if (Off) return;
        (int Lost, int Of) Lost(params (string, int)[] stats)
        {
            var (s, t) = World([("base_maximum_life", 5000), .. stats]);
            s.Tick(t);
            Bench.Play(s, t, t + 1);
            return (s.Sheet.MaximumLife - s.PlayerLife, s.Sheet.MaximumLife);
        }
        var (lost, life) = Lost(("life_degeneration_%_per_minute_not_in_grace", 300));
        Assert.Equal(life * 0.05, lost, 1.0);
        Assert.Equal(0, Lost().Lost);
    }

    // ---- Hits on the player ----

    [Fact]
    public void Lightning_damage_of_enemies_is_rolled_twice_and_the_worse_counts()
    {
        if (Off) return;
        int Took(Poe2DamageType type, int first, int second, params (string, int)[] stats)
        {
            var (s, t) = On(Foe(type), stats);
            return Struck(s, t, 100, 1000, first, second);
        }
        (string, int) stat = ("enemies_extra_damage_rolls_with_lightning_damage", -1);
        int plain = Took(Poe2DamageType.Lightning, 1000, 500), low = Took(Poe2DamageType.Lightning, 500, 1000);
        Assert.Equal(plain / 2.0, low, 1.0);
        Assert.Equal((low, low), (Took(Poe2DamageType.Lightning, 1000, 500, stat), Took(Poe2DamageType.Lightning, 500, 1000, stat)));
        Assert.Equal(Took(Poe2DamageType.Fire, 1000, 500), Took(Poe2DamageType.Fire, 1000, 500, stat));
    }

    static int TookOf(Bench.Scene scene, params (string, int)[] stats)
    {
        var (s, t) = On(scene, stats);
        return Struck(s, t);
    }

    [Fact]
    public void Enemies_in_the_presence_gain_extra_damage()
    {
        if (Off) return;
        int Took(Poe2DamageType type, params (string, int)[] stats) => TookOf(Foe(type), stats);
        double Passes(Poe2DamageType type)
        {
            var (s, t) = On(Foe(type));
            return 1 - s.PlayerResistance(type, t) / 100.0;
        }
        int physical = Took(Poe2DamageType.Physical), cold = Took(Poe2DamageType.Cold);
        (string, int) chaos = ("enemies_in_presence_non_skill_base_all_damage_%_to_gain_as_chaos", 12), fire = ("enemies_in_presence_physical_damage_%_to_gain_as_fire", 10), nowhere = ("presence_area_+%", -100);
        Assert.Equal(physical + 120 * Passes(Poe2DamageType.Chaos), Took(Poe2DamageType.Physical, chaos), 1.0);
        Assert.Equal(cold + 120 * Passes(Poe2DamageType.Chaos), Took(Poe2DamageType.Cold, chaos), 1.0);
        Assert.Equal(physical + 100 * Passes(Poe2DamageType.Fire), Took(Poe2DamageType.Physical, fire), 1.0);
        Assert.Equal((cold, physical, physical), (Took(Poe2DamageType.Cold, fire), Took(Poe2DamageType.Physical, chaos, nowhere), Took(Poe2DamageType.Physical, fire, nowhere)));
    }

    [Fact]
    public void Damage_that_is_not_fire_is_taken_as_fire()
    {
        if (Off) return;
        int Took(Poe2DamageType type, params (string, int)[] stats) => TookOf(Foe(type, ("base_fire_damage_resistance_%", 500)), stats);
        (string, int) stat = ("all_damage_taken_%_as_fire_damage", 20);
        foreach (var type in new[] { Poe2DamageType.Physical, Poe2DamageType.Cold, Poe2DamageType.Lightning, Poe2DamageType.Chaos })
            Assert.Equal(Took(type) * 0.8 + 200 * 0.25, Took(type, stat), 1.0);
        Assert.Equal(Took(Poe2DamageType.Fire), Took(Poe2DamageType.Fire, stat));
    }

    [Fact]
    public void Enemies_far_away_are_less_accurate()
    {
        if (Off) return;
        int Accuracy(int x, params (string, int)[] stats)
        {
            var (s, t) = On(Bench.Plain with { Targets = [new(X: x, Evasion: 1)] }, stats);     // with a level's numbers
            return Convert.ToInt32(Call(s, "AccuracyAgainstPlayer", 0, t));
        }
        (string, int) stat = ("enemy_hits_against_you_have_distance_based_accuracy_falloff", 1);
        // 90 % less at 120 cells, from 20 cells on.
        int whole = Accuracy(270);
        Assert.True(whole > 0);
        Assert.Equal(whole, Accuracy(220, stat));
        Assert.Equal(0.55, Accuracy(270, stat) / (double)whole, 0.01);
        Assert.Equal(0.1, Accuracy(330, stat) / (double)whole, 0.01);
    }

    [Fact]
    public void At_most_half_of_the_hits_are_evaded()
    {
        if (Off) return;
        int Lands(params (string, int)[] stats)
        {
            var (s, t) = World([("base_evasion_rating", 10_000_000), .. stats]);
            return Convert.ToInt32(Call(s, "MonsterHitChance", 1, s.PlayerEvasion(t), s.CombatStats(t)));
        }
        Assert.Equal((5, 50), (Lands(), Lands(("maximum_chance_to_evade_is_50%", 1))));
    }

    [Fact]
    public void Armour_counts_twice_and_reduces_by_half_at_most()
    {
        if (Off) return;
        int Took(int armour, params (string, int)[] stats) => TookOf(Foe(Poe2DamageType.Physical, ("base_physical_damage_reduction_rating", armour)), stats);
        Assert.Equal(Took(4000), Took(2000, ("double_armour_effect", 1)));
        Assert.True(Took(2000) > Took(4000));
        Assert.Equal((100, 500), (Took(10_000_000), Took(10_000_000, ("maximum_physical_damage_reduction_is_50%", 1))));
        Assert.Equal(Took(2000), Took(2000, ("maximum_physical_damage_reduction_is_50%", 1)));
    }

    [Theory]
    [InlineData("bleeding", "all_damage_taken_chills_you_while_bleeding")]
    [InlineData("poison", "all_damage_taken_chills_you_while_poisoned")]
    public void All_damage_chills_the_ailing_player(string kind, string stat)
    {
        if (Off) return;
        double Chill(bool ailing, params (string, int)[] stats)
        {
            var (s, t) = On(Bench.Plain with { Foe = new(1, Poe2DamageType.Physical, SwingMs: 600_000), Stats = Stats(("base_maximum_life", 3000)) }, stats);
            if (ailing) Call(s, "AddPlayerDot", kind, 1.0, 5.0, false, kind, t);
            Struck(s, t);
            return s.PlayerChill(t);
        }
        Assert.True(Chill(true, (stat, 1)) >= 5);
        Assert.Equal((0, 0), (Chill(true), Chill(false, (stat, 1))));
    }

    [Theory]
    [InlineData(true, "all_damage_to_bleeding_enemies_contributes_to_chill")]
    [InlineData(false, "all_damage_to_poisoned_enemies_contributes_to_chill")]
    public void All_damage_chills_an_ailing_monster(bool bleeding, string stat)
    {
        if (Off) return;
        double Chill(bool ailing, params (string, int)[] stats)
        {
            var (s, t, _) = ItemStatUniqueHitsPoe2Tests.Swing([], [("attack_minimum_added_physical_damage", 40_000), ("attack_maximum_added_physical_damage", 40_000), .. stats], before: w =>
            {
                if (!ailing) return;
                if (bleeding) w.BleedMonster(0, 1, 20, 0.9); else w.PoisonMonster(0, 1, 20, 0.9);
            });
            return s.MonsterChillSlow(0, t);
        }
        // No chill is under 30 %: the hit is some 40 % of the threshold.
        Assert.InRange(Chill(true, (stat, 1)), 0.3, 0.5);
        Assert.Equal((0, 0), (Chill(true), Chill(false, (stat, 1))));
    }

    // ---- The player's hits and ailments ----

    static InstanceSessionPoe2 Against(string type, int resistance, params (string, int)[] stats)
    {
        var s = Hits.World([], Hits.Level, monsterStats: ($"base_{type}_damage_resistance_%", resistance));
        foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
        return s;
    }

    [Fact]
    public void Bleeding_dealt_can_be_fire_damage()
    {
        if (Off) return;
        // The life it costs, not the rate it is kept with: a resistance counted at both would show in the life alone.
        double Bleeds(int resistance, params (string, int)[] stats)
        {
            var s = Against("fire", resistance, stats);
            s.Tick(0.9);
            int life = s.MonsterLife(0);
            s.BleedMonster(0, 100, 5, 1);
            Bench.Play(s, 1, 5);
            Assert.True(s.MonsterLife(0) > 0);
            return life - s.MonsterLife(0);
        }
        (string, int) stat = ("bleed_damage_applies_as_fire_instead_of_physical", 1), avatar = ("keystone_avatar_of_fire", 1);
        double plain = Bleeds(60);
        // By hand: 100 a second x 4 seconds, and 40 % of it against 60 % fire resistance.
        Assert.Equal(400, plain, 20.0);
        Assert.Equal(160, Bleeds(60, stat), 8.0);
        Assert.Equal(plain, Bleeds(0, stat), plain * 0.03);
        Assert.Equal(plain * 0.4, Bleeds(60, stat), plain * 0.03);
        Assert.Equal(0, Bleeds(0, avatar));
        Assert.Equal(plain, Bleeds(0, stat, avatar), plain * 0.03);
    }

    [Fact]
    public void Resistances_are_inverted_or_lowered()
    {
        if (Off) return;
        double Taken(bool frozen, params (string, int)[] stats)
        {
            var s = Against("fire", 60, stats);
            if (frozen) SkillsEastWorldPoe2.Freeze(s, 0, 20);
            return (double)Call(s, "RulesTaken", 0, Poe2DamageType.Fire, 1.0, true)!;
        }
        (string, int) inverts = ("treat_frozen_enemy_monster_resistances_as_inverted", 1), lower = ("enemies_in_presence_have_fire_resistance_%", -25);
        Assert.Equal(0.4, Taken(true), 1e-9);
        Assert.Equal(1.6, Taken(true, inverts), 1e-9);
        Assert.Equal(0.4, Taken(false, inverts), 1e-9);
        Assert.Equal(0.65, Taken(false, lower), 1e-9);
        Assert.Equal(0.4, Taken(false, lower, ("presence_area_+%", -100)), 1e-9);
    }

    [Fact]
    public void Critical_hits_ignore_resistances()
    {
        if (Off) return;
        double Hit(string gem, string type, int critical, params (string, int)[] stats) => Bench.Strike(Bench.Plain with
        {
            Stats = Stats(("critical_strike_chance_+%", critical)),
            Before = (s, t) =>
            {
                var monsters = ((IReadOnlyList<Poe2Monster>)SkillsEastWorldPoe2.Field(s, "_monsters")!).ToArray();
                WornStats.Set(s, "_monsters", monsters);
                monsters[0] = monsters[0] with { Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { [$"base_{type}_damage_resistance_%"] = 60 }) };
                return t;
            },
        }, Stats(stats), gem).Hit;
        (string, int) all = ("critical_strikes_ignore_elemental_resistances", 1), lightning = ("critical_strikes_ignore_lightning_resistance", 1);
        foreach (var (gem, type) in new[] { ("FireballPlayer", "fire"), ("IceNovaPlayer", "cold"), ("SparkPlayer", "lightning") })
        {
            double plain = Hit(gem, type, 1_000_000), never = Hit(gem, type, -100);
            Assert.Equal(plain / 0.4, Hit(gem, type, 1_000_000, all), 3.0);
            Assert.Equal(never, Hit(gem, type, -100, all));
            if (type == "lightning") Assert.Equal(plain / 0.4, Hit(gem, type, 1_000_000, lightning), 3.0);
            else Assert.Equal(plain, Hit(gem, type, 1_000_000, lightning));
        }
        double chaos = Hit("EssenceDrainPlayer", "chaos", 1_000_000);
        Assert.Equal(chaos, Hit("EssenceDrainPlayer", "chaos", 1_000_000, all));
    }

    [Fact]
    public void Critical_hits_deal_no_more_without_a_bonus()
    {
        if (Off) return;
        (string, int) stat = ("no_critical_strike_multiplier", 1);
        double Hit(string? gem, int critical, params (string, int)[] stats) => Bench.Strike(Bench.Plain with { Weapon = gem is null ? Bench.BaseOf(5) : null, Stats = Stats(("critical_strike_chance_+%", critical)) }, Stats(stats), gem).Hit;
        foreach (string? gem in new[] { null, "FireballPlayer" })
        {
            Assert.Equal(Hit(gem, -100), Hit(gem, 1_000_000, stat));
            Assert.True(Hit(gem, 1_000_000) > 1.8 * Hit(gem, -100));
        }
    }

    [Fact]
    public void Ignites_keep_the_withering_and_withering_hurts_fire_hits()
    {
        if (Off) return;
        (int, int) Withered(params (string, int)[] stats)
        {
            var (s, t) = World(stats);
            Call(s, "SpellAddDot", 0, "ignite", 1.0, t + 3, t, "ignited");
            Call(s, "Wither", 0, 1.0, 0u, t);
            Bench.Play(s, t, t + 2.5);
            int during = s.MonsterWithered(0, t + 2.5);
            Bench.Play(s, t + 2.5, t + 5);
            return (during, s.MonsterWithered(0, t + 5));
        }
        Assert.Equal((0, 0), Withered());
        Assert.Equal((1, 0), Withered(("enemies_you_ignite_wither_does_not_expire", 1)));

        double Hit(string gem, int stacks, params (string, int)[] stats) => Bench.Strike(Bench.Plain with
            { Before = (s, t) => { for (int k = 0; k < stacks; k++) Call(s, "Wither", 0, 20.0, 0u, t); return t; } }, Stats(stats), gem).Hit;
        (string, int) fire = ("wither_inflicted_also_does_fire_hits", 1);
        Assert.Equal(Hit("FireballPlayer", 0) * 1.5, Hit("FireballPlayer", 10, fire), 1.01);
        Assert.Equal((Hit("FireballPlayer", 0), Hit("SparkPlayer", 0)), (Hit("FireballPlayer", 10), Hit("SparkPlayer", 10, fire)));
    }

    [Fact]
    public void A_kill_gives_onslaught_for_its_seconds()
    {
        if (Off) return;
        (int, int) Speeds(double after, params (string, int)[] stats)
        {
            var (s, t) = World(stats);
            Call(s, "DamageMonster", 0, 200_000_000, t);
            Assert.Equal(0, s.MonsterLife(0));
            t = Bench.Play(s, t, t + after);
            return (s.CombatStats(t).GetValueOrDefault("skill_speed_+%"), s.CombatStats(t).GetValueOrDefault("base_movement_velocity_+%"));
        }
        (string, int) stat = ("onslaught_buff_duration_on_kill_ms", 4000);
        Assert.Equal(((0, 0), (20, 10), (0, 0)), (Speeds(0.5), Speeds(3.5, stat), Speeds(4.5, stat)));
    }

    [Fact]
    public void Thorns_gain_a_share_of_the_maximum_life()
    {
        if (Off) return;
        (string, int)[] tenth = [("gain_minimum_physical_thorns_damage_equal_to_x%_of_maximum_life", 10), ("gain_maximum_physical_thorns_damage_equal_to_x%_of_maximum_life", 10)];
        double Dealt(params (string, int)[] stats)
        {
            var (s, t) = On(Foe(Poe2DamageType.Physical), stats);
            int before = s.MonsterLife(1);
            Call(s, "Retaliate", 1, t);
            return before - s.MonsterLife(1);
        }
        int life = On(Foe(Poe2DamageType.Physical)).S.Sheet.MaximumLife;
        Assert.Equal(0, Dealt());
        Assert.Equal(life * 0.1, Dealt(tenth), 1.0);
        // The least and the most are two stats: 10 % and 20 %.
        List<double> Rolls()
        {
            var (s, t) = On(Foe(Poe2DamageType.Physical), tenth[0], (tenth[1].Item1, 20));
            return Enumerable.Range(0, 60).Select(_ => { int before = s.MonsterLife(1); Call(s, "Retaliate", 1, t); return (double)(before - s.MonsterLife(1)); }).ToList();
        }
        var rolls = Rolls();
        Assert.InRange(rolls.Min(), life * 0.1 - 1, life * 0.12);
        Assert.InRange(rolls.Max(), life * 0.18, life * 0.2 + 1);
        (string, int)[] thousand = [("thorns_minimum_base_physical_damage", 1000), ("thorns_maximum_base_physical_damage", 1000)];
        Assert.Equal(Dealt(thousand) + life * 0.1, Dealt([.. thousand, .. tenth]), 1.0);
    }

    [Theory]
    [InlineData("non_skill_base_lightning_damage_%_to_convert_to_cold", "SparkPlayer", "cold")]
    [InlineData("non_skill_base_cold_damage_%_to_convert_to_lightning", "IceNovaPlayer", "lightning")]
    public void All_damage_of_a_type_is_converted(string stat, string gem, string to)
    {
        if (Off) return;
        double Hit(params (string, int)[] stats) => Bench.Strike(Bench.Plain, Stats(stats), gem).Hit;
        (string, int) more = ($"{to}_damage_+%", 100);
        Assert.Equal(Hit(), Hit(more));
        Assert.Equal(Hit() * 2, Hit((stat, 100), more), 2.0);
    }

    [Fact]
    public void Attacks_add_a_share_of_the_maximum_life()
    {
        if (Off) return;
        var scene = Bench.Plain with { Weapon = Bench.BaseOf(5), Stats = Stats(("base_maximum_life", 50_000)) };
        double Hit(params (string, int)[] stats) => Bench.Strike(scene, Stats(stats), null).Hit;
        // What a point of added damage gives, by a thousand of them.
        double each = (Hit(("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)) - Hit()) / 1000;
        Assert.Equal(On(scene).S.Sheet.MaximumLife * 0.03 * each, Hit(("attack_added_physical_damage_%_of_maximum_life", 3)) - Hit(), 2.0);
    }

    // ---- What a unique does to its wearer ----

    [Fact]
    public void Igniting_burns_the_wearer()
    {
        if (Off) return;
        int Lost(params (string, int)[] stats)
        {
            // One hit of the weapon, one ignite (Fireball's bolt and its explosion each ignite).
            var s = Bench.Strike(Bench.Plain with { Weapon = Bench.BaseOf(5), Stats = Stats(("ignite_chance_+%", 1_000_000), ("base_fire_damage_resistance_%", 500),
                ("attack_minimum_added_fire_damage", 1000), ("attack_maximum_added_fire_damage", 1000)) }, Stats(stats), null, after: 0.05).Session;
            return s.Sheet.MaximumLife + s.Sheet.MaximumEnergyShield - s.PlayerLife - s.PlayerEnergyShield;
        }
        Assert.Equal((0, 25), (Lost(), Lost(("fire_damage_taken_when_enemy_ignited", 100))));
    }

    [Fact]
    public void Consecrated_ground_regenerates_while_the_player_stands()
    {
        if (Off) return;
        double Gained(params (string, int)[] stats)
        {
            var (s, t) = World([("base_maximum_life", 5000), .. stats]);
            s.Tick(t);
            s.SetPools(life: 1000);
            Bench.Play(s, t, t + 1);
            return (s.PlayerLife - 1000.0) / s.Sheet.MaximumLife;
        }
        Assert.Equal(0, Gained());
        Assert.Equal(0.05, Gained(("gifts_from_above_consecrated_ground_while_stationary", 1)), 0.0005);
        Assert.Equal(0.05, Gained(("consecrated_ground_while_stationary_radius", 25)), 0.0005);
    }

    // By hand: 25 is 2.5 metres, 250 units of the world, 23 cells; 14 is 12.9 cells. Gifts from Above's stat is a flag: 14 at least.
    [Fact]
    public void Consecrated_ground_reaches_as_far_as_its_radius()
    {
        if (Off) return;
        bool Holds(int radius, int cells, int gift = 0)
        {
            var (s, t) = World(("consecrated_ground_while_stationary_radius", radius), ("gifts_from_above_consecrated_ground_while_stationary", gift));
            var at = s.Walk.Cell(t);
            return (bool)Call(s, "OnConsecratedGround", ((int, int))((int)at.X + cells, (int)at.Y), t)!;
        }
        Assert.Equal("True False False", $"{Holds(25, 22)} {Holds(25, 24)} {Holds(12, 22)}");
        Assert.Equal("True False True False", $"{Holds(0, 12, gift: 1)} {Holds(0, 14, gift: 1)} {Holds(25, 22, gift: 1)} {Holds(0, 0)}");
    }

    // ---- Unique charms ----

    // The unique charm at its highest roll, set off at 1 s.
    internal static InstanceSessionPoe2 Charmed(string? unique, Action<InstanceSessionPoe2> trigger, Poe2DamageType foe = Poe2DamageType.Physical)
    {
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        List<SavedItem> items = [];
        if (unique is not null)
        {
            var u = ItemWorldPoe2.Uniques.All.First(x => x.Name == unique);
            items.Add(ItemWorldPoe2.Item(ItemWorldPoe2.Types[u.Base], u.Mods.Where(m => !m.Implicit).Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => s.Max)])), unique: true, word: u.Word) with { InventoryId = 12, X = 2 });
        }
        var s = ItemWorldPoe2.World(items, monsters: ItemWorldPoe2.Dummies(null, (205, 200), (195, 200)));
        s.HitTypes = new([], new Dictionary<string, Poe2HitTypes.VarietyHits> { ["Metadata/Monsters/Zombies/CourtGuardZombieUnarmed"] = new(new Poe2HitTypes.Hit("x", new Dictionary<Poe2DamageType, int> { [foe] = 100 }, new Dictionary<string, int>()), null) });
        (s.CharmTriggers, s.PlayerAilments, s.GroundEffectsEnabled) = (true, true, true);
        s.Tick(0.5);
        trigger(s);
        return s;
    }

    [Fact]
    public void Sanguis_Heroum_leaves_consecrated_ground()
    {
        if (Off) return;
        var s = Charmed("Sanguis Heroum", w => w.OnPlayerAilment(PlayerAilmentPoe2.Bleed, 1));
        // 1.4 metres for 4 seconds, from the charm's own stats.
        var ground = Assert.Single(s.GroundEffectsNow);
        Assert.Equal((InstanceSessionPoe2.AreaCells(14), 5.0), (ground.RadiusCells, ground.Ends));
        int Gained(InstanceSessionPoe2 w, double from) { w.Tick(from); w.SetPools(life: 100); Bench.Play(w, from, from + 1); return w.PlayerLife - 100; }
        int plain = Gained(Charmed(null, _ => { }), 2);
        Assert.Equal(s.Sheet.MaximumLife * 0.05, Gained(s, 2) - plain, 1.5);
    }

    [Fact]
    public void The_Black_Cat_makes_lightning_unlucky_during_its_effect()
    {
        if (Off) return;
        int Took(double at, string? charm)
        {
            var s = Charmed(charm, w => w.OnPlayerAilment(PlayerAilmentPoe2.Shock, 1), Poe2DamageType.Lightning);
            s.Tick(at);
            return Struck(s, at, 10, 100, 100, 50);
        }
        int plain = Took(1.5, null);
        Assert.True(plain > 1);
        Assert.Equal(plain / 2.0, Took(1.5, "The Black Cat"), 1.0);
        Assert.Equal(plain, Took(60, "The Black Cat"));
    }
}
