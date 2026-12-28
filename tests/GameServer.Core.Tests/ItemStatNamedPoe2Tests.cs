using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Stats of unique items that the server reads and no case measured: each against its text. A stat that adds damage by something of
/// the character's is held against the plain added damage of the same amount, in the same scene.</summary>
[Collection(SharedState.Name)]
public class ItemStatNamedPoe2Tests : SharedState
{
    static bool Off => !PresetWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Of(params (string Stat, int Value)[] stats) => stats.ToDictionary(s => s.Stat, s => s.Value);
    static double P(string probe, string scene, params (string, int)[] stats) => Bench.Probes[probe](Bench.Scenes[scene], Of(stats));
    static void Near(double expected, double actual, double share = 0.002) => Assert.InRange(actual, expected - Math.Abs(expected) * share - 1e-6, expected + Math.Abs(expected) * share + 1e-6);

    static (string, int)[] Added(string type, int least, int most) => [($"attack_minimum_added_{type}_damage", least), ($"attack_maximum_added_{type}_damage", most)];

    // ---- What the player takes ----

    [Fact]
    public void Armour_counts_twice()
    {
        if (Off) return;
        var s = Bench.World(Bench.Plain);
        double Reduction(double armour, params (string, int)[] stats) => (double)WornStats.Call(s, "PhysicalReduction", 100, armour, 0.0, Of(stats))!;
        Assert.True(Reduction(300) > 0 && Reduction(600) > Reduction(300) * 1.2);
        Near(Reduction(600), Reduction(300, ("double_armour_effect", 1)));
    }

    [Fact]
    public void The_most_evasion_and_reduction_are_lower()
    {
        if (Off) return;
        var s = Bench.World(Bench.Plain);
        int Hit(params (string, int)[] stats) => (int)WornStats.Call(s, "MonsterHitChance", 100, 1e7, Of(stats))!;
        double Reduction(double armour, params (string, int)[] stats) => (double)WornStats.Call(s, "PhysicalReduction", 100, armour, 0.0, Of(stats))!;
        Assert.InRange(Hit(), 4, 5);
        Assert.InRange(Hit(("maximum_chance_to_evade_is_50%", 1)), 49, 50);
        Near(0.9, Reduction(1e7));
        Near(0.5, Reduction(1e7, ("maximum_physical_damage_reduction_is_50%", 1)));
        Near(Reduction(300), Reduction(300, ("maximum_physical_damage_reduction_is_50%", 1)));
    }

    [Fact]
    public void Armour_gives_deflection()
    {
        if (Off) return;
        double armour = P("armour", "armoured");
        Assert.True(armour > 100);
        Assert.InRange(P("deflection", "armoured", ("base_deflection_rating_%_of_armour", 30)) - P("deflection", "armoured"), armour * 0.3 - 1, armour * 0.3 + 1);
    }

    // The enemy's hit of 100: a fifth of it is life's, the shield has the rest; without a shield there is nothing to pass.
    [Fact]
    public void Damage_goes_past_the_energy_shield()
    {
        if (Off) return;
        (int Life, int Shield) Lost(int percent)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Foe = new(100) }, Of(("base_maximum_energy_shield", 5000), ("base_all_damage_bypass_energy_shield_%", percent), ("life_regeneration_rate_+%", -100)));
            s.SetPools(shield: 5000);
            var (life, shield) = (s.PlayerLife, s.PlayerEnergyShield);
            for (double end = t + 12; t < end && s.PlayerLife == life && s.PlayerEnergyShield == shield;) t = Bench.Play(s, t, t + 1 / 30.0);
            return (life - s.PlayerLife, shield - s.PlayerEnergyShield);
        }
        var (none, fifth, all) = (Lost(0), Lost(20), Lost(100));
        Assert.True(none.Life == 0 && none.Shield > 50);
        Assert.InRange(fifth.Life, none.Shield * 0.2 - 1, none.Shield * 0.2 + 1);
        Assert.Equal(none.Shield, fifth.Life + fifth.Shield);
        Assert.Equal((none.Shield, 0), all);
    }

    [Fact]
    public void Ignite_does_nothing_to_the_player()
    {
        if (Off) return;
        // The Ignite is there and takes no life; a Bleeding still does.
        int Lost(string scene, int unaffected)
        {
            var (s, t) = Bench.Enter(Bench.Scenes[scene], Of(("base_maximum_life", 20_000), ("life_regeneration_rate_+%", -100), ("unaffected_by_ignite", unaffected)));
            Assert.True(s.PlayerDots(t).Values.Sum() > 0);
            int life = s.PlayerLife;
            Bench.Play(s, t, t + 0.5);
            return life - s.PlayerLife;
        }
        Assert.True(Lost("ignited", 0) > 0 && Lost("bleeding", 0) > 0);
        Assert.Equal(0, Lost("ignited", 1));
        Assert.Equal(Lost("bleeding", 0), Lost("bleeding", 1));
    }

    [Fact]
    public void The_armour_cannot_be_broken()
    {
        if (Off) return;
        double Broken(int never)
        {
            var (s, t) = Bench.Enter(Bench.Scenes["armoured"], Of(("cannot_be_armour_broken", never)));
            WornStats.Call(s, "BreakPlayerArmour", 50.0, t);
            return s.PlayerArmourBroken(t);
        }
        Assert.Equal((50, 0), (Broken(0), Broken(1)));
    }

    // A fire hit chills by all of its damage as a cold one of the size does, and a reversed chill is as much faster as it was slower.
    [Fact]
    public void Chill_on_the_player_comes_from_all_damage_and_is_reversed()
    {
        if (Off) return;
        const string All = "base_all_damage_taken_can_chill", Reversed = "chill_effect_is_reversed", Slow = "action speed lost";
        Assert.Equal(0, P(Slow, "ignited"));
        Assert.True(P(Slow, "ignited", (All, 1)) > 0);
        // A hit the player of this probe lives through: 3840, the scene's own, is more than its life and shield.
        var hit = Bench.Scenes["chilled"];
        hit = hit with { Foe = hit.Foe! with { Damage = 1500 } };
        double Chilled(params (string, int)[] stats) => Bench.Probes[Slow](hit, Of(stats));
        double plain = Chilled();
        Assert.True(plain > 0);
        Assert.Equal(plain, Chilled((All, 1)));
        Assert.Equal(-plain, Chilled((Reversed, 1)));
        Assert.Equal(0, P(Slow, "plain", (Reversed, 1)));
    }

    [Fact]
    public void More_evasion_and_energy_shield()
    {
        if (Off) return;
        const string Stat = "hand_wraps_evasion_rating_and_energy_shield_+%_final";
        (string, int)[] defences = [("base_evasion_rating", 1000), ("evasion_rating_+%", 100), ("base_maximum_energy_shield", 1000), ("maximum_energy_shield_+%", 100), ("base_physical_damage_reduction_rating", 1000)];
        foreach (string probe in new[] { "evasion", "energy shield" })
        {
            Assert.True(P(probe, "plain", defences) > 1900, probe);
            Near(P(probe, "plain", defences) * 1.25, P(probe, "plain", [.. defences, (Stat, 25)]), 0.001);
        }
        Assert.Equal(P("armour", "plain", defences), P("armour", "plain", [.. defences, (Stat, 25)]));
    }

    // Also what neither evasion nor block stops, and only during the roll.
    [Fact]
    public void A_dodge_roll_avoids_all_hits()
    {
        if (Off) return;
        int Lost(int value, bool rolling)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Foe = new(100) }, Of(("dodge_roll_can_avoid_all_damage", value), ("base_maximum_life", 20_000)));
            if (rolling) s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 230, 200), t);
            Assert.Equal(rolling, s.Rolling(t));
            int life = s.PlayerLife + s.PlayerEnergyShield;
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(100, 100, 1000, 10, 0, 0), t, 0, false)!) { }
            return life - s.PlayerLife - s.PlayerEnergyShield;
        }
        Assert.True(Lost(0, true) > 0 && Lost(1, false) > 0);
        Assert.Equal(0, Lost(1, true));
    }

    // Fortified by a block with the raised shield: half as much again to block and its maximum, twice the Stun Threshold, and Heavy Stun
    // builds up from blocked hits. It ends four seconds after the first hit taken, and does not come again for four more.
    [Fact]
    public void A_block_with_the_raised_shield_fortifies()
    {
        if (Off) return;
        (InstanceSessionPoe2 S, double T) After(int value, bool raised)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Of(("gain_fortified_on_block_while_shield_raised", value), ("additional_block_%", 20)));
            Block(s, t, raised);
            return (s, Bench.Play(s, t, t + 0.6));
        }
        void Block(InstanceSessionPoe2 s, double t, bool raised)
        {
            if (raised) WornStats.Set(s, "_block", System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SkillCastPoe2)));
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "Blocked", -1, 10, t)!) { }
            WornStats.Set(s, "_block", null!);
        }
        (int, double, bool) Now(InstanceSessionPoe2 s, double at) => (s.PlayerBlockChance(at), s.PlayerStunThreshold(at), s.PlayerHeavyStunnable(at));
        var (none, passive, (s, t)) = (After(0, true), After(1, false), After(1, true));
        var plain = Now(none.S, none.T);
        Assert.Equal((20, false), (plain.Item1, plain.Item3));
        Assert.Equal(plain, Now(passive.S, passive.T));
        var fortified = (70, plain.Item2 * 2, true);
        Assert.Equal(fortified, Now(s, t = Bench.Play(s, t, t + 6)));     // no hit taken: it stays
        s.WasHit(t);
        Assert.Equal(fortified, Now(s, t = Bench.Play(s, t, t + 2)));
        s.WasHit(t);                                                      // the first one counts
        Assert.Equal(fortified, Now(s, t = Bench.Play(s, t, t + 1.8)));
        Assert.Equal(plain, Now(s, t = Bench.Play(s, t, t + 0.5)));
        Block(s, t, true);
        Assert.Equal(plain, Now(s, t = Bench.Play(s, t, t + 3.9)));
        Block(s, t, true);
        Assert.Equal(fortified, Now(s, Bench.Play(s, t, t + 0.1)));
    }

    // Each roll 10 % for four seconds, a further one adds its own and begins them anew.
    [Fact]
    public void A_dodge_roll_overencumbers()
    {
        if (Off) return;
        var (s, t) = Bench.Enter(Bench.Plain, Of(("overencumbrance_on_dodge_roll", 1)));
        void Roll() => s.Handle(PresetWorldPoe2.UseAt(Poe2StartingSkills.DodgeRollId, 230, 200), t);
        Assert.Equal(0, s.PlayerActionSlow(t));
        Roll();
        Assert.Equal(-10, s.PlayerActionSlow(t = Bench.Play(s, t, t + 2)));
        Roll();
        Assert.Equal(-20, s.PlayerActionSlow(t = Bench.Play(s, t, t + 3.8)));
        Assert.Equal(0, s.PlayerActionSlow(t = Bench.Play(s, t, t + 0.5)));
        (s, t) = Bench.Enter(Bench.Plain, Of());
        Roll();
        Assert.Equal(0, s.PlayerActionSlow(Bench.Play(s, t, t + 1)));
    }

    // One Soul for each dead in the presence, with 1 % Skill Speed; from the fourth second on one goes each half second.
    [Fact]
    public void Souls_are_eaten_and_lost()
    {
        if (Off) return;
        int Eaten(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Of(("unique_gain_soul_eater", value)));
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "SoulOfTheDead", 0, t)!) { }
            return s.EatenSouls;
        }
        Assert.Equal((0, 1), (Eaten(0), Eaten(1)));

        var (s, t) = Bench.Enter(Bench.Plain, Of());
        int speed = SkillSpeed();
        Eat(3);
        Assert.Equal((3, speed + 3), (s.EatenSouls, SkillSpeed()));
        t = Bench.Play(s, t, t + 4.4);
        Assert.Equal(3, s.EatenSouls);
        t = Bench.Play(s, t, t + 0.3);
        Assert.Equal((2, speed + 2), (s.EatenSouls, SkillSpeed()));
        t = Bench.Play(s, t, t + 1.1);
        Assert.Equal((0, speed), (s.EatenSouls, SkillSpeed()));
        Eat(80);
        Assert.Equal(50, s.EatenSouls);

        void Eat(int count) { foreach (var _ in s.EatSouls(count, t)) { } }
        int SkillSpeed() => ((Dictionary<string, int>)WornStats.Call(s, "CombatStatsLocked", t)!).GetValueOrDefault("skill_speed_+%");
    }

    // Zerphi's Serape: a hundredth of the life a second while there is a Soul, and regeneration by the number of them.
    [Fact]
    public void Souls_cost_life_and_raise_its_regeneration()
    {
        if (Off) return;
        double Change(int souls, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Of([("base_maximum_life", 100_000), .. stats]));
            int full = s.PlayerLife;
            WornStats.Set(s, "_playerLife", full / 2);
            foreach (var _ in s.EatSouls(souls, t)) { }
            t = Bench.Play(s, t, t + 0.5);
            int before = s.PlayerLife;
            Bench.Play(s, t, t + 2);
            return (double)(s.PlayerLife - before) / full;
        }
        const string Loss = "life_loss_%_per_minute_while_you_have_soul_eater", Rate = "life_regeneration_rate_+%_per_soul_eater_stack";
        double still = Change(0, (Loss, 60)), one = Change(1), lost = Change(1, (Loss, 60));
        Assert.InRange(one - still, -0.0001, 0.0001);
        Assert.InRange(one - lost, 0.0195, 0.0205);
        (string, int) regeneration = ("life_regeneration_rate_per_minute_%", 60);
        double plain = Change(0, regeneration, (Rate, 4)), ten = Change(10, regeneration, (Rate, 4));
        Assert.True(plain > 0.015);
        Assert.InRange(ten / plain, 1.35, 1.45);
    }

    // ---- Leech, Rage, warcries ----

    [Fact]
    public void Vaal_Pact_leeches_more_and_slower()
    {
        if (Off) return;
        Assert.Equal((1.5, 0.33), Poe2PassiveStats.Leech(Of(("keystone_vaal_pact", 1)), life: true));
        Assert.Equal((1.0, 1.0), Poe2PassiveStats.Leech(Of(("keystone_vaal_pact", 1)), life: false));
        // What is left a moment after the hit: half as much again, and a little more, as less of it has come by then.
        Assert.InRange(P("life leeched", "very low life", ("keystone_vaal_pact", 1)) / P("life leeched", "very low life"), 1.5, 1.6);
        Near(0.33, P("life leech a second", "wounded", ("keystone_vaal_pact", 1)) / P("life leech a second", "wounded") / 1.5, 0.03);
        Assert.True(P("life from a flask", "plain") > 0);
        Assert.Equal(0, P("life from a flask", "plain", ("keystone_vaal_pact", 1)));
        Near(P("mana from a flask", "plain"), P("mana from a flask", "plain", ("keystone_vaal_pact", 1)));
    }

    [Fact]
    public void Spells_leech_life_and_attacks_do_not()
    {
        if (Off) return;
        double Leech(string? gem, int permyriad)
        {
            var scene = Bench.Plain with { Targets = [new Bench.Target(Life: 100_000_000)] };
            var use = Bench.Strike(gem is null ? scene with { Weapon = Bench.BaseOf("One Hand Mace") } : scene, Of(("base_life_leech_from_all_spell_damage_permyriad", permyriad)), gem);
            Assert.True(use.Hit > 0);
            return use.Session.LeechLeft.Life / use.Hit;
        }
        Assert.Equal((0, 0), (Leech("IceNovaPlayer", 0), Leech(null, 2000)));
        Near(0.2, Leech("IceNovaPlayer", 2000), 0.03);
        Near(2, Leech("IceNovaPlayer", 2000) / Leech("IceNovaPlayer", 1000), 0.01);
    }

    [Fact]
    public void Rage_stays_or_comes_back()
    {
        if (Off) return;
        const string Lost = "thirty rage lost in five seconds";
        double plain = P(Lost, "plain");
        Assert.True(plain > 0);
        Assert.Equal(0, P(Lost, "plain", ("no_inherent_rage_loss", 1)));
        double Gained(int perMinute)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Of(("no_inherent_rage_loss", 1), ("base_rage_regeneration_per_minute", perMinute)));
            s.GainRageNow(5, t);
            double from = s.CurrentRage;
            Bench.Play(s, t, t + 5.2);   // whole points: the tenth is there after five seconds
            return s.CurrentRage - from;
        }
        Assert.Equal((0, 10), (Gained(0), Gained(120)));
    }

    [Fact]
    public void An_empowered_attack_is_not_counted_by_the_chance()
    {
        if (Off) return;
        int Left(int chance, double roll)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf("One Hand Mace"), Targets = [new Bench.Target(Rarity: MonsterRarity.Unique)] },
                Of(("chance_for_exerted_attacks_to_not_reduce_count_%", chance)), "InfernalCryPlayer");
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            t = Bench.Play(s, t, t + 2);
            int had = s.EmpoweredAttacks;
            Assert.True(had > 0);
            s.CombatRandom = s.AilmentRandom = s.ChargeRandom = new ItemWorldPoe2.Always(roll);
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t);
            Bench.Play(s, t, t + 0.2);
            return had - s.EmpoweredAttacks;
        }
        Assert.Equal((1, 0, 1), (Left(0, 0.2), Left(25, 0.2), Left(25, 0.3)));
    }

    // ---- What the player deals ----

    [Fact]
    public void Attacks_add_damage_by_the_characters_pools()
    {
        if (Off) return;
        var sheet = Bench.World(Bench.Scenes["with a mace"]).Sheet;
        double plain = P("mace hit", "plain");
        int life = sheet.MaximumLife / 10, mana = sheet.MaximumMana / 10;
        double byLife = P("mace hit", "plain", ("attack_added_physical_damage_%_of_maximum_life", 10));
        Assert.True(life > 20 && byLife > plain + life / 2);
        Near(P("mace hit", "plain", Added("physical", life, life)), byLife, 0.01);
        double byMana = P("mace hit", "plain", ("attack_minimum_added_lightning_damage_%_of_maximum_mana", 10), ("attack_maximum_added_lightning_damage_%_of_maximum_mana", 30));
        Assert.True(byMana > plain);
        Near(P("mace hit", "plain", Added("lightning", mana, mana * 3)), byMana, 0.02);
    }

    [Fact]
    public void Rage_adds_physical_damage_to_melee_attacks()
    {
        if (Off) return;
        (string, int)[] each = [("minimum_physical_melee_attack_damage_+_per_rage", 1), ("maximum_physical_melee_attack_damage_+_per_rage", 2)];
        double with = P("mace hit", "with twenty Rage", each);
        Assert.True(with > P("mace hit", "with twenty Rage"));
        Near(P("mace hit", "with twenty Rage", Added("physical", 20, 40)), with);
        Near(P("mace hit", "plain"), P("mace hit", "plain", each));
        Near(P("bow hit", "with twenty Rage"), P("bow hit", "with twenty Rage", each));
    }

    [Fact]
    public void Spells_grow_with_intelligence_and_with_the_mana_spent()
    {
        if (Off) return;
        const string Hit = "fire spell hit", Int = "spell_damage_+%_per_10_int", Spent = "spell_damage_+%_per_200_mana_spent_recently";
        const string More = "additional_intelligence";
        int tens = (int)P("intelligence", "plain", (More, 200)) / 10;
        Assert.True(tens >= 20);
        Near(1 + tens * 0.05, P(Hit, "plain", (More, 200), (Int, 5)) / P(Hit, "plain", (More, 200)), 0.01);
        Near(P("mace hit", "plain"), P("mace hit", "plain", (Int, 5)));
        double Fire(int spent, int value) => Bench.Probes[Hit](Bench.Plain with { Before = (s, t) => { if (spent > 0) WornStats.Set(s, "_manaSpent", new List<(double, int)> { (t, spent) }); return t; } }, Of((Spent, value)));
        double plain = Fire(0, 0);
        Near(1, Fire(0, 20) / plain);
        Near(1, Fire(150, 20) / plain);
        Near(1.2, Fire(200, 20) / plain, 0.01);
        Near(1.6, Fire(650, 20) / plain, 0.01);
    }

    [Fact]
    public void Spells_that_cost_life_gain_physical_damage()
    {
        if (Off) return;
        const string Stat = "spells_gain_%_physical_damage_if_they_cost_life", Life = "base_skill_cost_life_instead_of_mana_%";
        double Fire(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Of([("base_maximum_life", 5000), .. stats]), "FireballPlayer");
            s.Arrange("mana", t, "off");
            WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
            s.CombatRandom = s.AilmentRandom = new ItemWorldPoe2.Always(0.5);
            int before = s.MonsterLife(0), most = 0;
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            for (double at = t; at < t + 3; at += 1 / 30.0) { s.Tick(at); (most, before) = (Math.Max(most, before - s.MonsterLife(0)), s.MonsterLife(0)); }
            return most;
        }
        double plain = Fire();
        Near(1, Fire((Stat, 20)) / plain);
        Near(1, Fire((Life, 100)) / plain);
        Near(1.2, Fire((Life, 100), (Stat, 20)) / plain, 0.005);
    }

    [Fact]
    public void The_critical_bonus_is_higher_while_shocked()
    {
        if (Off) return;
        double Bonus(bool shocked, int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Of(("critical_bonus_+%_final_while_shocked", value)));
            if (shocked) WornStats.Set(s, "_playerShockUntil", t + 10);
            return s.PlayerAttackCriticalBonus(t);
        }
        Assert.True(Bonus(false, 0) > 0);
        Near(Bonus(false, 0), Bonus(false, 50));
        Near(Bonus(true, 0) * 1.5, Bonus(true, 50), 0.01);
    }

    [Theory]
    [InlineData("SnipePlayer")]
    public void Perfect_Timing_has_a_longer_window(string gem)
    {
        if (Off) return;
        double Window(int wider)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf("Bow") }, Of(("perfect_timing_window_ms_+%", wider)), gem);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            return s.PerfectWindow is { } w ? w.To - w.From : 0;
        }
        double plain = Window(0), with = Window(50);
        if (plain == 0) return;     // the client's clips are not there
        double window = GemWindow(gem);
        Assert.InRange(with - plain, window * 0.5 - 0.001, window * 0.5 + 0.001);
    }

    static double GemWindow(string gem) => SkillCooldownPoe2.SkillStats(Bench.GemOf(gem), 20)["perfect_strike_timing_window_base_ms"] / 1000.0;

    [Fact]
    public void Hits_expose_by_the_worn_amount()
    {
        if (Off) return;
        double Exposed(string? gem, int value)
        {
            var use = Bench.Strike(gem is null ? Bench.Scenes["with a mace"] : Bench.Plain, Of(("all_exposure_on_hit_magnitude", value)), gem);
            Assert.True(use.Hit > 0);
            var of = new[] { Poe2DamageType.Fire, Poe2DamageType.Cold, Poe2DamageType.Lightning }.Select(e => (double)use.Session.MonsterExposure(0, e, use.At)).Distinct().ToList();
            Assert.Equal(0, use.Session.MonsterExposure(0, Poe2DamageType.Chaos, use.At));
            return of.Single();
        }
        Assert.Equal((0, 0, 50, 50), (Exposed(null, 0), Exposed("IceNovaPlayer", 0), Exposed(null, 50), Exposed("IceNovaPlayer", 50)));
    }

    [Fact]
    public void Another_types_damage_builds_the_ailment()
    {
        if (Off) return;
        // Cold damage ignites as fire of the same amount does: by the hit's own share of the ignite.
        double Ignited(string gem, params (string, int)[] stats) => Bench.Strike(Bench.Plain, Of([("base_chance_to_ignite_%", 100), ("ignite_chance_+%", 100_000), .. stats]), gem, after: 0.1).Session.MonsterSpellDot(0);
        Assert.Equal(0, Ignited("IceNovaPlayer"));
        Assert.True(Ignited("IceNovaPlayer", ("cold_damage_can_ignite", 1)) > 0);
        Assert.Equal(0, Ignited("SparkPlayer", ("cold_damage_can_ignite", 1)));
        double Frozen(string gem, params (string, int)[] stats) => Bench.Strike(Bench.Plain, Of(stats), gem, after: 0.1) is var u ? u.Session.MonsterBars(0).Freeze / u.Hit : 0;
        double cold = Frozen("IceNovaPlayer");
        Assert.True(cold > 0);
        Assert.Equal(0, Frozen("EssenceDrainPlayer"));
        Assert.True(Frozen("EssenceDrainPlayer", ("chaos_damage_can_freeze", 1)) > 0);
        Assert.Equal(0, Frozen("SparkPlayer", ("chaos_damage_can_freeze", 1)));
        double Shocked(string gem, params (string, int)[] stats) => Bench.Strike(Bench.Plain, Of([("shock_chance_+%", 1_000_000), .. stats]), gem, after: 0.1) is var u ? u.Session.MonsterShockFactor(0, u.At) - 1 : 0;
        Assert.Equal(0, Shocked("EssenceDrainPlayer"));
        Assert.True(Shocked("EssenceDrainPlayer", ("chaos_damage_can_shock", 1)) > 0);
        Assert.Equal(0, Shocked("IceNovaPlayer", ("chaos_damage_can_shock", 1)));
    }

    [Fact]
    public void Hits_bleed_by_the_chance()
    {
        if (Off) return;
        bool Bleeds(int chance, double roll)
        {
            var scene = Bench.Scenes["with a mace"] with { Roll = roll };
            return Bench.Strike(scene, Of(("base_chance_to_inflict_bleeding_%", chance)), null, after: 0.1).Session.MonsterSpellDot(0) > 0;
        }
        Assert.Equal((false, true, false), (Bleeds(0, 0.01), Bleeds(25, 0.2), Bleeds(25, 0.3)));
    }

    [Fact]
    public void A_tenth_of_the_life_is_culled()
    {
        if (Off) return;
        const string Stat = "kill_enemy_on_hit_if_under_10%_life";
        // From 35 % of a normal monster's life, by an attack and by a spell.
        foreach (var (probe, scene) in new[] { ("culled", "with a great mace"), ("culled by a cold spell", "plain") })
        {
            Assert.InRange(P(probe, scene), 0, 340);
            Assert.InRange(P(probe, scene, (Stat, 1)), 349, 351);
        }
    }

    [Fact]
    public void Spells_fire_more_projectiles_in_a_circle()
    {
        if (Off) return;
        const string Stat = "spell_projectile_skills_fire_X_additional_projectiles_in_a_circle";
        // The angles of the volley's aims round the player, in turns.
        double[] Aims(int more)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Of((Stat, more)), "FireballPlayer");
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 40, 0), t);
            for (double at = t; at < t + 2 && s.LastRelease is null; at += 0.02) s.Tick(at);
            var (release, points) = s.LastRelease!.Value;
            return [.. points.Select(p => Math.Atan2(p.Y - release.Spawn.Y, p.X - release.Spawn.X) / Math.Tau).Select(a => a < -1e-6 ? a + 1 : a).Order()];
        }
        var (plain, round) = (Aims(0), Aims(4));
        Assert.True(plain.Length > 0);
        Assert.Equal(plain.Length + 4, round.Length);
        for (int k = 1; k < round.Length; k++) Assert.InRange(round[k] - round[k - 1], 1.0 / round.Length - 0.03, 1.0 / round.Length + 0.03);
        Assert.Equal(P("arrows", "with a bow"), P("arrows", "with a bow", (Stat, 4)));
    }

    // ---- Flasks ----

    [Fact]
    public void Flasks_recover_nothing_or_all_at_once()
    {
        if (Off) return;
        const string Life = "life from a flask", Mana = "mana from a flask", AtOnce = "life from a life flask at once";
        Assert.True(P(Life, "plain") > 0 && P(Mana, "plain") > 0);
        Assert.Equal(0, P(Life, "plain", ("base_life_flasks_do_not_recover_life", 1)));
        Near(P(Mana, "plain"), P(Mana, "plain", ("base_life_flasks_do_not_recover_life", 1)));
        // The share recovered at once is all of it on low life alone, on low mana likewise.
        double Instant(string stat, Poe2FlaskRules.Kind kind, bool low) => Used(FlaskOf(kind == Poe2FlaskRules.Kind.Life ? "LifeFlask" : "ManaFlask"), Of((stat, 1)), low).Instant;
        const string LowLife = "life_flask_recovery_is_instant_while_on_low_life", LowMana = "mana_flask_recovery_is_instant_while_on_low_mana";
        Assert.Equal((0, 1), (Instant(LowLife, Poe2FlaskRules.Kind.Life, false), Instant(LowLife, Poe2FlaskRules.Kind.Life, true)));
        Assert.Equal((0, 1), (Instant(LowMana, Poe2FlaskRules.Kind.Mana, false), Instant(LowMana, Poe2FlaskRules.Kind.Mana, true)));
        Assert.Equal((0, 0), (Instant(LowLife, Poe2FlaskRules.Kind.Mana, true), Instant(LowMana, Poe2FlaskRules.Kind.Life, true)));
        Assert.True(P(AtOnce, "low life", (LowLife, 1)) > P(AtOnce, "low life"));
        var flask = FlaskOf("ManaFlask").Flask!;
        Assert.True(Poe2FlaskRules.OwnValues(flask, 0, null).Mana > 0);
        Assert.Equal(0, Poe2FlaskRules.OwnValues(flask, 0, Of(("unique_local_flask_recovers_no_mana", 1))).Mana);
    }

    static Poe2Items.ItemType FlaskOf(string className) => ItemWorldPoe2.Types.Values.Where(t => t.ClassName == className && t.Flask is not null).OrderByDescending(t => t.DropLevel).ThenBy(t => t.Row).First();

    static Poe2FlaskRules.Use Used(Poe2Items.ItemType type, Dictionary<string, int> player, bool low) =>
        Poe2FlaskRules.UseOf(type.Flask!, 0, null, player, lowLife: low, lowMana: low);

    // ---- Weapons ----

    [Fact]
    public void A_weapons_own_critical_chance_and_jewels()
    {
        if (Off || !ItemWorldPoe2.Ready) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var types = ItemWorldPoe2.Types.Values.ToDictionary(t => t.Hash);
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        Item Of(Poe2Items.ItemType type, params (string, int)[] stats) => ItemStatWeaponOnHitPoe2Tests.World([ItemStatUniqueHitsPoe2Tests.Worn(type, stats)
            with { InventoryId = ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)) }], null).Worn[ItemWorldPoe2.RowOf(type)].Single().Item;
        Poe2ItemProperties.WeaponStats Values(Item item, Poe2Items.ItemType type) => Poe2ItemProperties.Weapon(item, type, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques, types)!;
        Assert.NotEqual(700, Values(Of(mace), mace).Critical);
        Assert.Equal(700, Values(Of(mace, ("local_weapon_base_crit_chance_permyriad_override", 700)), mace).Critical);

        var sword = types.Values.First(t => Poe2Items.IsBejewelled(t) && t.Weapon is not null);
        foreach (var (stat, jewel, gains) in new[]
        {
            ("local_physical_damage_%_to_gain_as_fire_per_ruby_jewel", "JewelStr", "fire"), ("local_physical_damage_%_to_gain_as_lightning_per_emerald_jewel", "JewelDex", "lightning"),
            ("local_physical_damage_%_to_gain_as_cold_per_sapphire_jewel", "JewelInt", "cold"), ("local_physical_damage_%_to_gain_as_each_type_per_diamond_jewel", "JewelDiamond", "each"),
        })
            foreach (string put in new[] { "JewelStr", "JewelDex", "JewelInt", "JewelDiamond" })
            {
                var item = Of(sword, (stat, 20));
                var guest = Poe2Items.Create(types.Values.First(t => t.Id == "Metadata/Items/Jewels/" + put));
                var (none, two) = (Values(item with { Sockets = [] }, sword), Values(item with { Sockets = [new ItemSocket(default, guest), new ItemSocket(default, guest)] }, sword));
                int Gain(string type) => put == jewel && gains is "each" || put == jewel && gains == type ? (int)Math.Round(none.PhysicalMaximum * 0.4, MidpointRounding.AwayFromZero) : 0;
                Assert.Equal((none.FireMaximum + Gain("fire"), none.ColdMaximum + Gain("cold"), none.LightningMaximum + Gain("lightning")), (two.FireMaximum, two.ColdMaximum, two.LightningMaximum));
            }
    }

    // ---- What the player must have ----

    [Fact]
    public void Requirements_are_ignored_or_tripled()
    {
        if (Off || !ItemWorldPoe2.Ready) return;
        // The gloves, a mace in either hand and a body armour that ask for more than the Warrior has: their requirement met or not.
        bool Meets(string word, byte row, params (string, int)[] stats)
        {
            var type = ItemWorldPoe2.Plain(word);
            var s = ItemWorldPoe2.World([]);
            var need = Poe2ItemProperties.Requirements(Poe2Items.Create(type), type, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques);
            Assert.True(need.Strength > s.Sheet.Strength || need.Dexterity > s.Sheet.Dexterity || need.Intelligence > s.Sheet.Intelligence, word);
            return (bool)WornStats.Call(s, "MeetsRequirements", Poe2Items.Create(type) with { RequiredLevel = 1 }, type, Of(stats), row)!;
        }
        var (main, off) = (Poe2Equipment.MainRow(0), Poe2Equipment.OffRow(0));
        const string Main = "ignore_strength_requirements_of_weapons_equipped_in_main_hand";
        Assert.Equal((false, true, false), (Meets("One Hand Mace", main), Meets("One Hand Mace", main, (Main, 1)), Meets("One Hand Mace", off, (Main, 1))));
        Assert.False(Meets("Bow", main, (Main, 1)));
        // Strength for the others: a dagger's Dexterity with much Strength, and not a bow's.
        const string Any = "strength_can_satisfy_dexterity_and_intelligence_requirements_of_melee_weapons_and_skills";
        bool Strong(string word, int flag)
        {
            var type = ItemWorldPoe2.Plain(word);
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Amulet"), [ItemWorldPoe2.With(("additional_strength", 500))]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.AmuletRow) }]);
            Assert.True(s.Sheet.Strength > 400);
            return (bool)WornStats.Call(s, "MeetsRequirements", Poe2Items.Create(type) with { RequiredLevel = 1 }, type, Of((Any, flag)), main)!;
        }
        Assert.Equal((false, true), (Strong("Spear", 0), Strong("Spear", 1)));
        Assert.Equal((false, false), (Strong("Bow", 0), Strong("Bow", 1)));
        // Giant's Blood: a weapon asks for three times as much, an armour not.
        int Least(string word, int flag)
        {
            var type = ItemWorldPoe2.Plain(word);
            for (int strength = 0; ; strength++)
            {
                var s = ItemWorldPoe2.World(strength == 0 ? [] : [ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Amulet"), [ItemWorldPoe2.With(("additional_strength", strength))]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.AmuletRow) }]);
                if ((bool)WornStats.Call(s, "MeetsRequirements", Poe2Items.Create(type) with { RequiredLevel = 1 }, type, Of(("keystone_giants_blood", flag)), Poe2Equipment.MainRow(0))!) return s.Sheet.Strength;
                Assert.True(strength < 900);
                if (strength > 0) strength += 4;
            }
        }
        var mace = ItemWorldPoe2.Plain("One Hand Mace");
        int asks = Poe2ItemProperties.Requirements(Poe2Items.Create(mace), mace, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques).Strength;
        Assert.InRange(Least("One Hand Mace", 0), asks, asks + 5);
        Assert.InRange(Least("One Hand Mace", 1), 3 * asks, 3 * asks + 5);
    }

    [Fact]
    public void Gems_ask_for_no_attributes()
    {
        if (Off) return;
        var s = ItemWorldPoe2.World([], requirements: true);
        var spark = Bench.GemOf("SparkPlayer");
        Assert.False((bool)WornStats.Call(s, "MeetsGemRequirements", spark, 20)!);
        s.BonusPlayerStats["global_skill_gems_no_attribute_requirements"] = 1;
        s.Tick(1);
        Assert.True((bool)WornStats.Call(s, "MeetsGemRequirements", spark, 20)!);
    }

    // The Unset Ring's implicit: a slot for each ring worn, and the client is told the number.
    [Fact]
    public void An_Unset_Ring_opens_a_skill_slot()
    {
        if (Off || !ItemWorldPoe2.Ready) return;
        var type = ItemWorldPoe2.Base("Unset Ring");
        (int Open, int Told) Slots(params byte[] rows)
        {
            var s = ItemWorldPoe2.World([.. rows.Select(r => ItemWorldPoe2.Item(type, implicits: [.. type.Implicits!.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(x => x.Max)]))]) with { InventoryId = ItemWorldPoe2.Inventory(r) })]);
            var sheet = (List<(uint Key, int Value)>)WornStats.Call(s, "SheetDefencesLocked", 1.0)!;
            return (s.OpenSkillSlots, sheet.Where(x => x.Key == InstanceGemsPoe2.AdditionalSkillSlots).Select(x => x.Value).DefaultIfEmpty(0).Single());
        }
        Assert.Equal((9, 0), Slots());
        Assert.Equal((10, 1), Slots(Poe2Equipment.Ring1Row));
        Assert.Equal((11, 2), Slots(Poe2Equipment.Ring1Row, Poe2Equipment.Ring2Row));
    }

    // The Vampiric Longsword's implicit: every hit of an attack bleeds, a spell's does not.
    [Fact]
    public void Fangs_of_Agnar_inflict_bleeding()
    {
        if (Off) return;
        const string Stat = "fangs_of_agnar_attacks_inflict_bleeding_on_hit";
        double Bleeds(string? gem, int value) => Bench.Strike((gem is null ? Bench.Scenes["with a mace"] : Bench.Plain) with { Roll = 0.99 },
            Of((Stat, value), ("spell_minimum_added_physical_damage", 1000), ("spell_maximum_added_physical_damage", 1000)), gem, after: 0.1).Session.MonsterSpellDot(0);
        Assert.Equal(0, Bleeds(null, 0));
        Assert.True(Bleeds(null, 1) > 0);
        Assert.Equal(Bleeds("IceNovaPlayer", 0), Bleeds("IceNovaPlayer", 1));
    }

    // Deathgrip: a minion's kill in the player's presence is the player's; one farther away is not.
    [Fact]
    public void Kills_in_the_presence_count_as_the_players()
    {
        if (Off) return;
        int Gained(int value, bool minions, int x)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Targets = [new Bench.Target(x, 200)] }, Of(("deathgrip_presence", value), ("base_life_gained_on_enemy_death", 100), ("base_maximum_life", 1000)));
            s.SetPools(life: 500);
            var by = typeof(InstanceSessionPoe2).GetNestedType("Minion", System.Reflection.BindingFlags.NonPublic)!;
            if (minions) WornStats.Set(s, "_hitBy", System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(by));
            foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "DamageMonster", 0, s.MonsterLife(0), t, 0, true)!) { }
            Assert.Equal(0, s.MonsterLife(0));
            return s.PlayerLife - 500;
        }
        Assert.Equal((100, 0), (Gained(0, false, 205), Gained(0, true, 205)));
        Assert.Equal((100, 100), (Gained(1, false, 205), Gained(1, true, 205)));
        Assert.Equal((100, 0), (Gained(1, false, 330), Gained(1, true, 330)));
    }

    const string BloodOfLife = "gain_corrupted_blood_equal_to_life_you_lose",
        Petrifies = "remove_corrupted_blood_when_corrupted_blood_reaches_maximum_to_gain_petrified_blood";

    // Plays until the bench's foe has hit: the time and the life it took.
    static (double At, int Lost) Struck(InstanceSessionPoe2 s, double t)
    {
        for (double end = t + 6; t < end; t += 1 / 60.0)
        {
            int was = s.PlayerLife;
            s.Tick(t);
            if (was - s.PlayerLife > 300) return (t, was - s.PlayerLife);
        }
        throw new InvalidOperationException("the foe did not hit");
    }

    // Reins of the Lord: all life lost comes back as Corrupted Blood, what Corrupted Blood itself took too, and what a skill takes or costs.
    [Fact]
    public void Lost_life_becomes_corrupted_blood()
    {
        if (Off) return;
        (int First, double Held, int Second, double After) Hits(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Foe = new(1000, Poe2DamageType.Chaos) }, Of((BloodOfLife, value), ("base_maximum_life", 20_000), ("no_life_regeneration", 1)));
            (t, int first) = Struck(s, t);
            double held = s.PlayerCorruptedBlood;
            (_, int second) = Struck(s, t + 1 / 60.0);
            return (first, held, second, s.PlayerCorruptedBlood);
        }
        var plain = Hits(0);
        Assert.Equal((0.0, 0.0), (plain.Held, plain.After));
        Assert.InRange(plain.Second, plain.First - 2, plain.First + 2);
        var bled = Hits(1);
        Assert.Equal(plain.First, bled.First);
        Assert.Equal(bled.First, bled.Held);
        // The second hit takes the first's again, and all of that is held afterwards.
        Assert.InRange(bled.Second, 2 * plain.First - 3, 2 * plain.First + 3);
        Assert.InRange(bled.After, bled.Second - 2, bled.Second + 2);

        double OfUse(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Of((BloodOfLife, value), ("base_maximum_life", 20_000), ("no_life_regeneration", 1), ("lose_x_life_when_you_use_skill", 700)), "FireballPlayer");
            s.Arrange("mana", t, "off");
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            return s.PlayerCorruptedBlood;
        }
        Assert.Equal((0, 700), (OfUse(0), OfUse(1)));

        // A skill's cost paid with life.
        (int Paid, double Held) OfCost(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Of((BloodOfLife, value), ("base_maximum_life", 20_000), ("no_life_regeneration", 1), ("base_skill_cost_life_instead_of_mana_%", 100)), "FireballPlayer");
            s.Arrange("mana", t, "off");
            int was = s.PlayerLife;
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            return (was - s.PlayerLife, s.PlayerCorruptedBlood);
        }
        var (free, cost) = (OfCost(0), OfCost(1));
        Assert.True(cost.Paid > 0);
        Assert.Equal((cost.Paid, 0.0, (double)cost.Paid), (free.Paid, free.Held, cost.Held));
    }

    // At half the maximum life the Corrupted Blood goes and Petrified Blood comes for ten seconds.
    [Fact]
    public void Half_the_life_in_corrupted_blood_petrifies()
    {
        if (Off) return;
        const string Buff = "petrified_blood";
        (InstanceSessionPoe2 S, double At) With(int value, double share, Bench.Foe? foe = null)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Foe = foe }, Of((Petrifies, value), ("base_maximum_life", 20_000), ("no_life_regeneration", 1)));
            s.InflictPlayerBlood(s.Sheet.MaximumLife * share);
            s.Tick(t += 1 / 60.0);
            return (s, t);
        }
        Assert.False(With(0, 0.5) is var (never, a) && never.HasPlayerBuff(Buff, a));
        Assert.False(With(1, 0.49) is var (below, b) && below.HasPlayerBuff(Buff, b));
        var (s, t) = With(1, 0.5);
        Assert.True(s.HasPlayerBuff(Buff, t));
        Assert.Equal(0, s.PlayerCorruptedBlood);
        Near(With(0, 0) is var (bare, c) ? bare.PlayerArmour(c) + bare.Sheet.MaximumLife : 0, s.PlayerArmour(t), 0.001);
        t = Bench.Play(s, t, t + 9.9);
        Assert.True(s.HasPlayerBuff(Buff, t));
        t = Bench.Play(s, t, t + 0.2);
        Assert.False(s.HasPlayerBuff(Buff, t));
        Assert.True(s.PlayerArmour(t) < s.Sheet.MaximumLife);

        // A hit of 5000: a fifth less at once, three tenths of it over the four seconds after. The next hit of the foe is later.
        (int Hit, int Half, int Later) Taken(int value)
        {
            var (p, at) = With(value, 0, new(5000, Poe2DamageType.Chaos, SwingMs: 6000));
            if (value != 0) { p.InflictPlayerBlood(p.Sheet.MaximumLife / 2.0); p.Tick(at += 1 / 60.0); Assert.True(p.HasPlayerBuff(Buff, at)); }
            (at, int hit) = Struck(p, at);
            int left = p.PlayerLife;
            double middle = Bench.Play(p, at + 1 / 60.0, at + 2);
            int half = left - p.PlayerLife;
            Bench.Play(p, middle, at + 4.2);
            return (hit, half, left - p.PlayerLife);
        }
        var (whole, petrified) = (Taken(0), Taken(1));
        // Evenly over the four seconds: half of it after two.
        Assert.InRange(petrified.Half - whole.Half, whole.Hit * 0.14, whole.Hit * 0.16);
        Assert.InRange(petrified.Hit, whole.Hit * 0.8 - 1, whole.Hit * 0.8 + 1);
        Assert.InRange(petrified.Later - whole.Later, whole.Hit * 0.3 - 3, whole.Hit * 0.3 + 3);
    }

    // Reins of the Lord has both: the lost life petrifies by itself, and what Petrified Blood takes later is Corrupted Blood again.
    [Fact]
    public void Lost_life_petrifies_by_itself()
    {
        if (Off) return;
        const string Buff = "petrified_blood";
        var (s, t) = Bench.Enter(Bench.Plain with { Foe = new(5000, Poe2DamageType.Chaos, SwingMs: 6000) },
            Of((BloodOfLife, 1), (Petrifies, 1), ("base_maximum_life", 18_000), ("no_life_regeneration", 1)));   // two hits are over half of it, one is not
        int most = s.Sheet.MaximumLife;
        (t, int first) = Struck(s, t);
        Assert.True(first < most / 2);
        t = Bench.Play(s, t + 1 / 60.0, t + 1);
        Assert.False(s.HasPlayerBuff(Buff, t));
        Assert.Equal(first, s.PlayerCorruptedBlood);
        s.SetPools(life: most);
        // The second takes the first's blood as well: over half the life, all of it gone at the next tick.
        (t, int second) = Struck(s, t);
        Assert.InRange(second, 2 * first - 3, 2 * first + 3);
        Assert.True(second >= most / 2.0);
        s.Tick(t += 1 / 60.0);
        Assert.True(s.HasPlayerBuff(Buff, t));
        Assert.Equal(0, s.PlayerCorruptedBlood);
        s.SetPools(life: most);
        // A hit under it: four fifths at once, three tenths over four seconds, and all of that is held.
        (t, int third) = Struck(s, t);
        Assert.InRange(third, first * 0.8 - 1, first * 0.8 + 1);
        Assert.InRange(s.PlayerCorruptedBlood, third - 1, third + 1);
        Bench.Play(s, t + 1 / 60.0, t + 4.2);
        Assert.InRange(s.PlayerCorruptedBlood, first * 1.1 - 4, first * 1.1 + 4);
        Assert.InRange(most - s.PlayerLife, first * 1.1 - 4, first * 1.1 + 4);
    }

    [Fact]
    public void Eldritch_Battery_turns_the_shield_into_mana()
    {
        if (Off) return;
        (string, int)[] shield = [("base_maximum_energy_shield", 1000)];
        double mana = P("mana", "plain");
        Assert.True(P("energy shield", "plain", shield) >= 1000);
        Assert.Equal(0, P("energy shield", "plain", [.. shield, ("keystone_eldritch_battery", 1)]));
        // The shield becomes base mana: the same as so much more base mana, increases and all (Poe2CharacterStats).
        Assert.True(P("mana", "plain", [.. shield, ("keystone_eldritch_battery", 1)]) >= mana + 1000);
        Assert.Equal(P("mana", "plain", ("base_maximum_mana", 1000), ("keystone_eldritch_battery", 1)), P("mana", "plain", [.. shield, ("keystone_eldritch_battery", 1)]));
        Near(2 * P("mana paid for a fireball", "plain"), P("mana paid for a fireball", "plain", ("keystone_eldritch_battery", 1)), 0.01);
    }
}
