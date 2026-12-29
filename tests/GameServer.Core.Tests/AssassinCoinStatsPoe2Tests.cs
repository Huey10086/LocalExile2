using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>What the suffixes of Prospero's Coins give whose stats only they have (of the build's coin mods): each with and without, at
/// the lowest and the highest value a coin can have.</summary>
public class AssassinCoinStatsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready;

    static readonly (string, int) NoCrit = ("critical_strike_chance_+%", -1000);
    static readonly (string, int)[] Heavy = [("attack_minimum_added_physical_damage", 5000), ("attack_maximum_added_physical_damage", 5000)];
    static readonly string Mace = Bench.BaseOf(5), Bow = Bench.BaseOf(Poe2Items.BowWieldable);

    static Bench.Scene Of(string? weapon, Bench.Target target, params (string Stat, int Value)[] stats) =>
        new("made", stats.ToDictionary(s => s.Stat, s => s.Value), Weapon: weapon, Targets: [target]);

    static Dictionary<string, int> With(string stat, int value) => new() { [stat] = value };

    static (double Without, double With) Hits(Bench.Scene scene, string? gem, string stat, int value) =>
        (Bench.Strike(scene, null, gem).Hit, Bench.Strike(scene, With(stat, value), gem).Hit);

    static (InstanceSessionPoe2 Session, double At) Enter(Bench.Scene scene, string? gem = null, IReadOnlyDictionary<string, int>? stats = null)
    {
        var (s, t) = Bench.Enter(scene, stats, gem);
        return (s, Bench.Play(s, t, t + 0.1));
    }

    static List<byte[]> Call(InstanceSessionPoe2 s, string method, params object?[] with) => [.. (IEnumerable<byte[]>)WornStats.Call(s, method, with)!];

    [Theory]
    [InlineData("strength_skill_gem_level_+", "armour breaker level")]
    [InlineData("dexterity_skill_gem_level_+", "lightning arrow level")]
    [InlineData("intelligence_skill_gem_level_+", "fireball level")]
    public void An_attributes_skills_have_a_level_more(string stat, string own)
    {
        if (!Ready) return;
        foreach (string probe in new[] { "armour breaker level", "lightning arrow level", "fireball level" })
        {
            var (without, with) = Bench.Measure(probe, Bench.Plain, stat, 1);
            Assert.Equal(probe == own ? 1 : 0, with - without);
        }
    }

    [Fact]
    public void A_new_Shade_leaves_Critical_Weakness_within_three_metres()
    {
        if (!Ready) return;
        double[] Of(int stacks)
        {
            var scene = new Bench.Scene("made", Targets: [new(215, 200), new(300, 200)]);
            var (s, t) = Enter(scene, "ShadowAssaultPlayer", With("apply_X_stacks_of_critical_weakness_on_enemies_within_3m_of_shades_you_create", stacks));
            s.CreateShade(InstanceGemsPoe2.GemSkillId(0), (210, 200), t).Count();
            Assert.Single(s.Shades(t));
            return [s.MonsterCriticalWeakness(0, t), s.MonsterCriticalWeakness(1, t)];
        }
        var (other, at) = Enter(new Bench.Scene("made"));
        other.WeakenToCriticals(0, 1, 0, at).Count();
        Assert.True(other.MonsterCriticalWeakness(0, at) > 0);
        Assert.Equal([0, 0], Of(0));
        Assert.Equal([other.MonsterCriticalWeakness(0, at), 0], Of(1));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void Poison_is_stronger_for_each_Shade(int percent)
    {
        if (!Ready) return;
        double Poison(int shades, int value)
        {
            var scene = Of(Bow, new(), [NoCrit, .. Heavy, ("base_chance_to_poison_on_hit_%", 100)]) with
            {
                Also = "ShadowAssaultPlayer",
                Before = (s, t) =>
                {
                    for (int k = 0; k < shades; k++) s.CreateShade(InstanceGemsPoe2.GemSkillId(1), (150, 190 + 10 * k), t).Count();
                    Assert.Equal(shades, s.Shades(t).Count);
                    return t;
                },
            };
            var use = Bench.Strike(scene, With("poison_effect_+%_per_shade_you_have", value), "LightningArrowPlayer", after: 0.05);
            return use.Session.MonsterSpellDot(0);
        }
        double plain = Poison(0, 0);
        Assert.True(plain > 0);
        Assert.Equal(1, Poison(0, percent) / plain, 0.001);
        Assert.Equal(1, Poison(2, 0) / plain, 0.001);
        Assert.Equal(1 + 2 * percent / 100.0, Poison(2, percent) / plain, 0.002);
    }

    [Theory]
    [InlineData(35)]
    [InlineData(50)]
    public void A_hit_may_ignore_physical_damage_reduction(int chance)
    {
        if (!Ready) return;
        const int Much = 2_000_000;
        const string ignores = "hits_ignore_enemy_monster_physical_damage_reduction_%_chance";
        foreach (var (weapon, gem, stats) in new (string?, string?, (string, int)[])[]
            { (Mace, null, Heavy), (null, "FireballPlayer", [("spell_minimum_added_physical_damage", 100_000), ("spell_maximum_added_physical_damage", 100_000)]) })
        {
            double Hit(int armour, double roll, int value) =>
                Bench.Strike(Of(weapon, new(Armour: armour), [NoCrit, .. stats]) with { CriticalRoll = roll }, With(ignores, value), gem).Hit;
            double under = (chance - 1) / 100.0, over = (chance + 1) / 100.0;
            double bare = Hit(0, under, 0), armoured = Hit(Much, under, 0);
            Assert.True(armoured < bare * 0.95, $"{armoured} of {bare}");
            Assert.Equal(1, Hit(Much, under, chance) / bare, 0.001);
            Assert.Equal(Hit(Much, over, 0), Hit(Much, over, chance));
        }
    }

    [Fact]
    public void Strikes_are_Vampirically_Boosted_every_six_seconds()
    {
        if (!Ready) return;
        bool[] Taken(int value)
        {
            var (s, t) = Enter(new Bench.Scene("made"), null, With("assassin_coin_mod_strikes_are_vampirically_boosted_once_every_6_sec", value));
            var strike = PresetWorldPoe2.Gems.Gems.First(g => g.Is("Strike"));
            return [.. new[] { 0, 5.9, 6, 11.9, 12 }.Select(after => (bool)WornStats.Call(s, "TakeVampiricBoost", strike, t + after)!)];
        }
        Assert.Equal([false, false, false, false, false], Taken(0));
        Assert.Equal([true, false, true, false, true], Taken(1));
        var scene = Of(Mace, new(), [NoCrit, .. Heavy]);
        var (without, with) = Hits(scene, null, "assassin_coin_mod_strikes_are_vampirically_boosted_once_every_6_sec", 1);
        Assert.Equal(1.3, with / without, 0.002);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void Cold_hurts_more_for_each_Freeze_consumed_in_eight_seconds(int percent)
    {
        if (!Ready) return;
        double Hit(string gem, int freezes, double ago, int value) => Bench.Strike(Of(null, new(), NoCrit) with
        {
            Before = (s, t) =>
            {
                for (int k = 0; k < freezes; k++)
                {
                    s.FreezeMonster(0, t + 1);   // a normal enemy's freeze is gone after one consumption
                    Call(s, "ConsumeFreeze", 0, t);
                    Assert.False(s.IsMonsterFrozen(0, t));
                }
                return Bench.Play(s, t, t + ago);
            },
        }, With("enemy_cold_damage_taken_+%_per_freeze_consumed_in_past_8_seconds", value), gem).Hit;
        double cold = Hit("IceNovaPlayer", 2, 0.1, 0);
        Assert.Equal(1 + 2 * percent / 100.0, Hit("IceNovaPlayer", 2, 0.1, percent) / cold, (1 + 2 * percent / 100.0) / cold);     // both hits are rounded down: less than a point each
        Assert.Equal(1, Hit("IceNovaPlayer", 0, 0.1, percent) / cold, 0.005);
        Assert.Equal(1, Hit("IceNovaPlayer", 2, 8, percent) / Hit("IceNovaPlayer", 2, 8, 0), 0.001);
        Assert.Equal(1, Hit("FireballPlayer", 2, 0.1, percent) / Hit("FireballPlayer", 2, 0.1, 0), 0.001);
    }

    [Fact]
    public void Entering_Stealth_gives_a_Tailwind()
    {
        if (!Ready) return;
        int[] Stages(int value)
        {
            var (s, t) = Enter(new Bench.Scene("made"), null, With("gain_X_tailwind_stacks_when_entering_stealth", value));
            var seen = new List<int> { s.Tailwind };
            s.EnterStealth(t, 5).Count();
            seen.Add(s.Tailwind);
            s.EnterStealth(t, 5).Count();     // it is in Stealth already
            seen.Add(s.Tailwind);
            return [.. seen];
        }
        Assert.Equal([0, 0, 0], Stages(0));
        Assert.Equal([0, 1, 1], Stages(1));
    }

    [Theory]
    [InlineData(Poe2DamageType.Lightning, 18)]
    [InlineData(Poe2DamageType.Lightning, 30)]
    [InlineData(Poe2DamageType.Cold, 18)]
    [InlineData(Poe2DamageType.Cold, 30)]
    public void Lightning_and_cold_are_taken_as_fire(Poe2DamageType type, int percent)
    {
        if (!Ready) return;
        string own = type.ToString().ToLowerInvariant(), stat = $"{own}_damage_taken_%_as_fire";
        var scene = new Bench.Scene("made", new Dictionary<string, int> { ["base_fire_damage_resistance_%"] = 100 });
        var (s, t) = Bench.Enter(scene);
        double fire = 1 - s.PlayerResistance(Poe2DamageType.Fire, t) / 100.0, first = 1 - s.PlayerResistance(type, t) / 100.0;
        Assert.True(fire < first);
        var (without, with) = Bench.Measure($"{own} damage taken", scene, stat, percent);
        Assert.Equal(((100 - percent) * first + percent * fire) / (100 * first), with / without, 0.005);
        var (plain, same) = Bench.Measure("chaos damage taken", scene, stat, percent);
        Assert.Equal(plain, same);
    }

    [Theory]
    [InlineData(700, 700)]
    [InlineData(1500, 1500)]
    [InlineData(1800, 1500)]
    public void A_spells_base_critical_chance_stops_at_fifteen(int own, int capped)
    {
        if (!Ready) return;
        int Base(Dictionary<string, int> stats) =>
            (int)typeof(InstanceSessionPoe2).GetMethod("SpellCriticalBase", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [stats, own])!;
        Assert.Equal(own, Base([]));
        Assert.Equal(capped, Base(With("base_spell_critical_strike_chance_cap_is_15%", 1)));
    }

    // Strike True's coin, "increased Magnitude of Critical Weakness inflicted": of each stack, whatever left it.
    [Theory]
    [InlineData(40)]
    [InlineData(50)]
    public void Critical_Weakness_is_stronger(int percent)
    {
        if (!Ready) return;
        double Of(int value)
        {
            var (s, t) = Enter(new Bench.Scene("made"), null, With("critical_weakness_effect_+%", value));
            s.WeakenToCriticals(0, 3, 0, t).Count();
            return s.MonsterCriticalWeakness(0, t);
        }
        Assert.Equal(3, Of(0));
        Assert.Equal(3 * (1 + percent / 100.0), Of(percent), 0.001);
    }

    // Reaper's coin: every Power Charge goes for as many stacks of Reaper's Touch.
    [Fact]
    public void Entering_Stealth_turns_Power_Charges_into_Reapers_Touch()
    {
        if (!Ready) return;
        (int Charges, int Touch) Of(int value, int charges)
        {
            var (s, t) = Enter(new Bench.Scene("made"), null, With("consume_all_power_charges_on_entering_stealth_to_gain_reapers_touch_per_power_charge_consumed", value));
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Power, charges, t);
            s.EnterStealth(t, 5).Count();
            return (s.Charges(ChargeTypePoe2.Power, t), s.ReapersTouch(t));
        }
        Assert.Equal((3, 0), Of(0, 3));
        Assert.Equal((0, 3), Of(1, 3));
        Assert.Equal((0, 0), Of(1, 0));
    }

    // Hollow Form's coin: the damage of a hit that lands while the player channels.
    [Theory]
    [InlineData(40)]
    [InlineData(50)]
    public void Damage_is_increased_while_channelling(int percent)
    {
        if (!Ready) return;
        double First(string gem, int value)
        {
            var (s, t) = Enter(new Bench.Scene("made", new Dictionary<string, int> { [NoCrit.Item1] = NoCrit.Item2 }, Targets: [new(215, 200)]), gem, With("damage_+%_while_channelling", value));
            if (gem == "IncineratePlayer") Call(s, "GainFuel", 1_000);      // it burns only what mana spent on other skills gave it
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 215, 200), t);      // held: no release is sent
            for (double end = t + 4; t < end && s.MonsterLife(0) == life; t += 1 / 30.0) s.Tick(t);
            return life - s.MonsterLife(0);
        }
        Assert.True(First("IncineratePlayer", 0) > 0);
        Assert.Equal(1 + percent / 100.0, First("IncineratePlayer", percent) / First("IncineratePlayer", 0), 0.02);
        Assert.Equal(1, First("FireballPlayer", percent) / First("FireballPlayer", 0), 0.001);
    }

    // The other half of that coin.
    [Theory]
    [InlineData(150)]
    [InlineData(300)]
    public void Spells_have_critical_chance_added(int permyriad)
    {
        if (!Ready) return;
        var (without, with) = Bench.Measure("fire spell critical chance", Bench.Plain, "spell_additional_critical_strike_chance_permyriad", permyriad);
        Assert.Equal(permyriad / 100.0, with - without, 0.01);
    }

    [Fact]
    public void Critical_chance_gathers_ten_a_second_up_to_forty()
    {
        if (!Ready) return;
        int[] Gathered(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(new Bench.Scene("made", stats.ToDictionary(x => x.Item1, x => x.Item2)));
            double start = t = Bench.Play(s, t, t + 0.05);
            var seen = new List<int>();
            foreach (double after in new[] { 0.5, 1.5, 3.5, 4.5, 20 })
            {
                t = Bench.Play(s, t, start + after);
                seen.Add(s.CombatStats(t).GetValueOrDefault("critical_strike_chance_+%"));
            }
            WornStats.Set(s, "_criticalAt", t);
            foreach (double after in new[] { 0.5, 1.5 })
            {
                double at = Bench.Play(s, t, t + after);
                seen.Add(s.CombatStats(at).GetValueOrDefault("critical_strike_chance_+%"));
            }
            return [.. seen];
        }
        Assert.Equal([0, 0, 0, 0, 0, 0, 0], Gathered());
        Assert.Equal([0, 10, 30, 40, 40, 0, 10], Gathered(("has_killstreak_inevitable_criticals", 1),
            ("killstreak_inevitable_criticals_critical_strike_chance_+%_per_second", 10), ("killstreak_inevitable_criticals_critical_strike_chance_+%_cap", 40)));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    public void Physical_damage_is_gained_as_a_random_element(int percent)
    {
        if (!Ready) return;
        const string stat = "non_skill_base_physical_damage_%_to_gain_as_random_element";
        var (without, with) = Hits(Of(Mace, new(), [NoCrit, .. Heavy]), null, stat, percent);
        Assert.Equal(1 + percent / 100.0, with / without, 0.002);
        // An element: the target's resistances take their part of it and nothing of the rest.
        (without, with) = Hits(Of(Mace, new(Resist: 50), [NoCrit, .. Heavy]), null, stat, percent);
        Assert.Equal(1 + percent / 200.0, with / without, 0.002);
        // Each of the three comes.
        var (s, t) = Enter(Of(Mace, new(), [NoCrit, .. Heavy]), null, With(stat, percent));
        var kinds = new HashSet<string>();
        for (int k = 0; k < 60; k++)
            foreach (var (id, _) in (IEnumerable<KeyValuePair<string, int>>)WornStats.Call(s, "OffenceBag", null, null, t)!)
                if (id.StartsWith("non_skill_base_physical_damage_%_to_gain_as_", StringComparison.Ordinal) && id != stat) kinds.Add(id.Split('_')[^1]);
        Assert.Equal(["cold", "fire", "lightning"], kinds.Order());
    }

    [Fact]
    public void Physical_damage_can_chill()
    {
        if (!Ready) return;
        double Slow(string stat, int value)
        {
            var use = Bench.Strike(Of(Mace, new(Life: 20_000), [NoCrit, .. Heavy]), With(stat, value), null, after: 0.05);
            Assert.True(use.Hit > 0);
            return use.Session.MonsterChillSlow(0, use.At);
        }
        Assert.Equal(0, Slow("physical_damage_can_chill", 0));
        Assert.True(Slow("physical_damage_can_chill", 1) > 0);
        Assert.Equal(Slow("all_damage_can_chill", 1), Slow("physical_damage_can_chill", 1));
    }

    [Theory]
    [InlineData("fire_skill_limit_+", "FirestormPlayer")]
    [InlineData("lightning_skill_limit_+", "OrbOfStormsPlayer")]
    [InlineData("cold_skill_limit_+", "IceNovaPlayer")]
    public void An_elements_skills_have_one_more_of_their_limit(string stat, string gem)
    {
        if (!Ready) return;
        foreach (string id in new[] { "fire_skill_limit_+", "cold_skill_limit_+", "lightning_skill_limit_+" })
        {
            var (s, t) = Enter(Of(null, new()), gem, With(id, 1));
            Assert.Equal(id == stat ? 1 : 0, s.GemModifiers(InstanceGemsPoe2.GemSkillId(0)).LimitAdded);
        }
        if (gem == "IceNovaPlayer") return;     // it leaves nothing that a limit counts
        int Standing(int value)
        {
            var (s, t) = Enter(Of(null, new()), gem, With(stat, value));
            for (int k = 0; k < 3; k++)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
                t = Bench.Play(s, t, t + 1.5);
            }
            return s.SpellStorms.Count + s.SpellOrbs.Count;
        }
        Assert.Equal((1, 2), (Standing(0), Standing(1)));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(30)]
    public void Energy_shield_recovers_faster(int percent)
    {
        if (!Ready) return;
        (double Recharged, double Recovered, double Life) Of(int value)
        {
            var (s, t) = Enter(new Bench.Scene("made", new Dictionary<string, int> { ["base_maximum_energy_shield"] = 100_000 }), null, With("energy_shield_recovery_rate_+%", value));
            s.SetPools(shield: 0);
            Call(s, "RecoverShield", 1000.0, t);
            int recovered = s.PlayerEnergyShield;
            t = Bench.Play(s, t, t + 0.1);
            int from = s.PlayerEnergyShield;
            Bench.Play(s, t, t + 1);
            return (s.PlayerEnergyShield - from, recovered, (double)WornStats.Call(s, "LifeRechargeFactor", t + 1)!);
        }
        var (plain, more) = (Of(0), Of(percent));
        Assert.True(plain.Recharged > 0);
        Assert.Equal(1000, plain.Recovered);
        Assert.Equal(1 + percent / 100.0, more.Recharged / plain.Recharged, 0.002);
        Assert.Equal(1000 + 10 * percent, more.Recovered);
        Assert.Equal(plain.Life, more.Life);        // the factor of a life that recharges in its place
    }

    // The client's 0x142656f70 on 1000 energy shield, run: 7500 a minute, 15000 with 50 and 50, 6750 with 50 and -60.
    [Theory]
    [InlineData("energy_shield_recovery_rate_+%", "RechargeFactor", 50, 2)]
    [InlineData("energy_shield_recovery_rate_+%", "RechargeFactor", -60, 0.9)]
    [InlineData("life_recovery_rate_+%", "LifeRechargeFactor", 50, 2)]
    public void The_recharge_adds_the_recovery_rate_to_its_own_increases(string recovery, string factor, int percent, double expected)
    {
        if (!Ready) return;
        var (s, t) = Enter(new Bench.Scene("made", new Dictionary<string, int> { ["base_maximum_energy_shield"] = 1000, ["energy_shield_recharge_rate_+%"] = 50, [recovery] = percent }));
        s.SetPools(shield: 900);                    // not on low energy shield
        Assert.Equal(expected, (double)WornStats.Call(s, factor, t)!, 6);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    public void Unarmed_attacks_deal_more(int percent)
    {
        if (!Ready) return;
        double Punch(int value)
        {
            var (s, t) = Enter(Of(null, new(), [NoCrit, .. Heavy]), null, With("unarmed_damage_+%", value));
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.PunchId, s.MonsterId(0), 205, 200), t);
            for (double end = t + 4; t < end && s.MonsterLife(0) == life;) t = Bench.Play(s, t, t + 1 / 30.0);
            return life - s.MonsterLife(0);
        }
        Assert.True(Punch(0) > 0);
        Assert.Equal(1 + percent / 100.0, Punch(percent) / Punch(0), 0.002);
        var (without, with) = Hits(Of(Mace, new(), [NoCrit, .. Heavy]), null, "unarmed_damage_+%", percent);
        Assert.Equal(without, with);
        (without, with) = Hits(Of(null, new(), NoCrit), "FireballPlayer", "unarmed_damage_+%", percent);
        Assert.Equal(without, with);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(25)]
    public void Aftershocks_have_a_larger_area(int percent)
    {
        if (!Ready) return;
        double Radius(int value)
        {
            var (s, _) = Enter(Of(Mace, new()), "EarthquakePlayer", With("your_aftershock_area_of_effect_+%", value));
            return (double)WornStats.Call(s, "AftershockRadius", s.GemModifiers(InstanceGemsPoe2.GemSkillId(0)), 20.0)!;
        }
        Assert.Equal(Math.Sqrt(1 + percent / 100.0), Radius(percent) / Radius(0), 1e-9);
    }
}
