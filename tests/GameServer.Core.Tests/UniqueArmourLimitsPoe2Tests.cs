using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.UniqueArmourHitsPoe2Tests;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>Curses, limits, leech, armour of life and what being hit gives, of unique helmets, body armours, gloves and boots and of the body
/// armours' implicits (InstanceSessionPoe2.UniqueArmourLimits.cs), each with its stat and without it.</summary>
public class UniqueArmourLimitsPoe2Tests
{
    static double Probe(string name, params (string, int)[] stats) => Bench.Probes[name](Bench.Plain, Stats(stats));
    static List<byte[]> Now(object? messages) => [.. (IEnumerable<byte[]>)messages!];
    static readonly int Mace = 5;

    // ---- Curses -----------------------------------------------------------------------------------------------------

    [Fact]
    public void Curses_last_longer_cost_less_and_come_at_once()
    {
        if (Off) return;
        double seconds = Probe("curse seconds");
        foreach (int longer in new[] { 30, 50 }) Assert.Equal(seconds * (1 + longer / 100.0), Probe("curse seconds", ("curse_skill_effect_duration_+%", longer)), 0.15);
        double Cost(string gem, int efficiency) => Bench.Cost(gem)(Bench.Plain, Stats(("base_mana_cost_efficiency_+%_of_curse_skills", efficiency)));
        double whole = Cost("EnfeeblePlayer", 0);
        Assert.True(whole >= 10);
        foreach (int efficiency in new[] { 40, 60 }) Assert.Equal(whole / (1 + efficiency / 100.0), Cost("EnfeeblePlayer", efficiency), 0.51);
        Assert.Equal(Cost("FireballPlayer", 0), Cost("FireballPlayer", 60));
        Assert.True(Probe("curse delay") > 0.3);
        Assert.InRange(Probe("curse delay", ("unique_no_curse_delay", 1)), 0, 0.12);
        double Cast(int faster, string gem) => Bench.Strike(Bench.Plain, Stats(("curse_cast_speed_+%", faster)), gem).Seconds;
        foreach (int faster in new[] { 10, 20 }) Assert.Equal(Cast(0, "EnfeeblePlayer") / (1 + faster / 100.0), Cast(faster, "EnfeeblePlayer"), 0.003);
        Assert.Equal(Cast(0, "FireballPlayer"), Cast(20, "FireballPlayer"));
    }

    [Fact]
    public void Curses_never_expire()
    {
        if (Off) return;
        int After(int value)
        {
            var use = Bench.Strike(Bench.Plain, Stats(("curses_never_expire", value)), "EnfeeblePlayer");
            Assert.Single(use.Session.MonsterDebuffs(0, use.At));
            return use.Session.MonsterDebuffs(0, use.At + 10_000).Count;
        }
        Assert.Equal((0, 1), (After(0), After(1)));
    }

    [Fact]
    public void Whispers_of_Doom_allows_a_second_curse_with_twice_the_delay()
    {
        if (Off) return;
        int Limit(int value) => (int)typeof(InstanceSessionPoe2).GetProperty("CurseLimit", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(Bench.Enter(Bench.Plain, Stats(("keystone_hex_master", value))).Session)!;
        Assert.Equal((1, 2), (Limit(0), Limit(1)));
        Assert.Equal(2 * Probe("curse delay"), Probe("curse delay", ("keystone_hex_master", 1)), 0.12);
    }

    [Fact]
    public void Withered_never_expires()
    {
        if (Off) return;
        int After(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(("wither_never_expires", value)));
            Now(WornStats.Call(s, "Wither", 0, 4.0, 0u, t));
            Assert.Equal(1, s.MonsterWithered(0, t + 3.9));
            return s.MonsterWithered(0, t + 10_000);
        }
        Assert.Equal((0, 1), (After(0), After(1)));
    }

    // ---- Limits -----------------------------------------------------------------------------------------------------

    [Fact]
    public void One_more_totem_stands()
    {
        if (Off) return;
        int Standing(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(Mace) }, Stats([.. stats, ("base_maximum_mana", 5000)]), "ShockwaveTotemPlayer");
            for (int k = 0; k < 5; k++)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205 + 3 * k, 205), t);
                t = Bench.Play(s, t, t + 1.8);
            }
            return s.MinionIds.Count;
        }
        const string More = "number_of_additional_totems_allowed", Bond = "keystone_ancestral_bond";
        Assert.Equal((1, 2, 4), (Standing(), Standing((More, 1)), Standing((More, 1), (Bond, 1))));
    }

    [Fact]
    public void One_more_temporary_minion_stands()
    {
        if (Off) return;
        int Standing(int more)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Also = "RagingSpiritsPlayer", Before = Bench.Scenes["plain"].Before }, Stats(("temporary_minion_limit_+", more)), "FireballPlayer");
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 200, 200), t);
            t = Bench.Play(s, t, t + 1);
            for (ushort action = 1; action <= 20; action++) Now(WornStats.Call(s, "SummonRagingSpirits", action, 2, t));
            return s.MinionIds.Count;
        }
        int limit = Standing(0);
        Assert.InRange(limit, 3, 30);
        Assert.Equal(limit + 1, Standing(1));
    }

    [Fact]
    public void Corrupted_gems_have_a_level_more()
    {
        if (Off) return;
        (int First, int Second) Levels(int value)
        {
            var (s, _) = Bench.Enter(Bench.Plain with { Also = "IceNovaPlayer" }, Stats(("corrupted_skill_gem_level_+", value)), "FireballPlayer");
            var gems = (Dictionary<byte, Item>)SkillsEastWorldPoe2.Field(s, "_gemItems")!;
            gems[0] = gems[0] with { Corrupted = true };
            return (s.GemLevelInUse(0), s.GemLevelInUse(1));
        }
        var plain = Levels(0);
        Assert.Equal((plain.First + 1, plain.Second), Levels(1));
    }

    [Fact]
    public void No_body_armour_beside_the_Bringer_of_Rain()
    {
        if (Off) return;
        bool Wears(int value, string className)
        {
            var type = ItemWorldPoe2.Plain(className);
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type)]);
            s.BonusPlayerStats["disable_chest_slot"] = value;
            return ItemWorldPoe2.PutOn(s, type.Hash, ItemWorldPoe2.RowOf(type), 1);
        }
        Assert.Equal((true, false, true), (Wears(0, "Body Armour"), Wears(1, "Body Armour"), Wears(1, "Boots")));
    }

    // ---- Life, armour and energy shield --------------------------------------------------------------------------------

    [Fact]
    public void Life_is_converted_to_armour_by_the_chaos_resistance()
    {
        if (Off) return;
        const string Loyalty = "maximum_life_%_to_convert_to_twice_as_much_armour_per_1%_chaos_resistance";
        (int Life, double Armour) Of(int value, int resistance, params (string, int)[] more)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats([(Loyalty, value), ("base_chaos_damage_resistance_%", resistance), ("base_maximum_life", 10_000), .. more]));
            return (s.Sheet.MaximumLife, s.PlayerArmour(t));
        }
        var (life, armour) = Of(0, 40);
        Assert.Equal((life, armour), Of(1, 0));
        Assert.Equal((life, armour), Of(1, -20));
        var with = Of(1, 40);
        Assert.Equal(life * 0.6, with.Life, 1.0);
        Assert.Equal(armour + life * 0.4 * 2, with.Armour, 2.0);
        // Of the capped resistance, and the armour with its own increases.
        Assert.Equal(life * 0.25, Of(1, 120).Life, 1.0);
        Assert.Equal((armour + life * 0.4 * 2) * 2, Of(1, 40, ("physical_damage_reduction_rating_+%", 100)).Armour, 4.0);
        // The life's increases do not count for the armour.
        var increased = Of(1, 40, ("maximum_life_+%", 100));
        Assert.Equal((life * 1.2, armour + life * 0.8), (increased.Life, increased.Armour), new Near(2));
    }

    sealed class Near(double by) : IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double) a, (double, double) b) => Math.Abs(a.Item1 - b.Item1) <= by && Math.Abs(a.Item2 - b.Item2) <= by;
        public int GetHashCode((double, double) a) => 0;
    }

    [Fact]
    public void Armour_defends_better_behind_an_energy_shield()
    {
        if (Off) return;
        int Lost(int percent, int shield)
        {
            var (life, es) = Struck(Arena(shield: shield, stats: [("base_physical_damage_reduction_rating", 5000), ("defend_with_%_armour_while_you_have_energy_shield", percent)]));
            return life + es;
        }
        int By(double armour) => (int)Math.Round(1000 * (1 - Poe2CombatRules.ArmourReduction(armour, 1000)), MidpointRounding.AwayFromZero);
        Assert.Equal((By(5000), By(7500), By(10_000), By(5000)), (Lost(0, 1000), Lost(150, 1000), Lost(200, 1000), Lost(200, 0)));
    }

    [Fact]
    public void Damage_over_time_cannot_pass_the_energy_shield()
    {
        if (Off) return;
        (int Life, int Shield) Dot(params (string, int)[] stats)
        {
            var s = Arena(shield: 1000, stats: stats);
            var (life, shield) = (s.PlayerLife, s.PlayerEnergyShield);
            Now(WornStats.Call(s, "GroundDamagePlayer", 100, 1.0, true));   // as a poison or bleeding
            return (life - s.PlayerLife, shield - s.PlayerEnergyShield);
        }
        Assert.Equal(((100, 0), (0, 100)), (Dot(), Dot(("unique_body_armour_unfaltering_faith_damage_over_time_does_not_bypass_energy_shield", 1))));
    }

    [Fact]
    public void Only_regeneration_recovers_mana()
    {
        if (Off) return;
        (string, int) only = ("cannot_recover_mana_except_regeneration", 1);
        Assert.True(Probe("mana on a kill", ("base_mana_gained_on_enemy_death", 50)) >= 50);
        Assert.Equal(Probe("mana on a kill"), Probe("mana on a kill", ("base_mana_gained_on_enemy_death", 50), only));
        // What the flask gave beside the regeneration.
        double drunk = Probe("mana from a flask"), regenerated = Probe("mana from a flask", only), dry = Probe("mana from a flask", ("no_mana_regeneration", 1));
        Assert.True(drunk > regenerated + 20, $"{drunk} {regenerated} {dry}");
        Assert.Equal(Probe("mana in a second"), Probe("mana in a second", only));
        Assert.True(Probe("life from a flask") > 0);
        Assert.Equal(Probe("life from a flask"), Probe("life from a flask", only));
    }

    // ---- Leech ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Life_is_leeched_from_ignited_enemies_by_fire_damage_and_for_allies()
    {
        if (Off) return;
        const string Ignited = "base_life_leech_from_physical_attack_damage_permyriad_vs_ignited_enemies", Plain = "base_life_leech_from_physical_attack_damage_permyriad", Fire = "life_leech_also_recovers_based_on_fire_damage";
        double Leeched(double physical, double fire, bool ignited, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats([.. stats, ("base_maximum_life", 20_000)]));
            s.SetPools(life: 100);
            if (ignited) Now(WornStats.Call(s, "ApplyBuff", s.MonsterId(0), "ignited", 4.0, t));
            WornStats.Set(s, "_leechTypes", DamagePoe2.From(d => d == DamageType.Physical ? physical : d == DamageType.Fire ? fire : 0));
            Now(WornStats.Call(s, "LeechFromHit", null, 0, 10_000, physical, t));
            return Math.Round(s.LeechLeft.Life);
        }
        Assert.Equal((0, 1000, 500), (Leeched(1, 0, false, (Ignited, 1000)), Leeched(1, 0, true, (Ignited, 1000)), Leeched(1, 0, true, (Ignited, 500))));
        Assert.Equal((600, 1000), (Leeched(0.6, 0.4, true, (Ignited, 1000)), Leeched(0.6, 0.4, true, (Ignited, 1000), (Fire, 1))));
        Assert.Equal((600, 1000), (Leeched(0.6, 0.4, false, (Plain, 1000)), Leeched(0.6, 0.4, false, (Plain, 1000), (Fire, 1))));
        Assert.Equal(2500, Leeched(1, 0, true, (Ignited, 1500), (Plain, 1000)));

        // The same for an ally.
        (double Life, double You) Ally(int value)
        {
            var use = Bench.Strike(Bench.Plain, Stats(("life_leeched_from_hits_also_leeches_same_amount_to_allies_in_presence", value), (Plain, 1000), ("base_maximum_life", 20_000), ("minion_maximum_life_+%", 2000)), "SummonSkeletalWarriorsPlayer", after: 0);
            var s = use.Session;
            double t = Bench.Play(s, use.At, use.At + 1);
            uint id = s.MinionIds[0];
            var ally = ((System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_minions")!).Cast<object>().First();
            ally.GetType().GetField("Life")!.SetValue(ally, 10);
            s.SetPools(life: 1000);
            Now(WornStats.Call(s, "LeechFromHit", null, 0, 2000, 1.0, t));
            double had = s.PlayerLife;
            Bench.Play(s, t, t + 1.2);
            return (s.MinionLife(id)!.Value - 10, s.PlayerLife - had);
        }
        var (alone, both) = (Ally(0), Ally(1));
        Assert.Equal(0, alone.Life);
        Assert.InRange(both.Life, 198, 201);
        Assert.Equal(alone.You, both.You);
    }

    // ---- Being hit and rolling ----------------------------------------------------------------------------------------

    [Fact]
    public void An_enemy_that_hits_is_intimidated()
    {
        if (Off) return;
        (bool Then, bool Later) Of(int seconds)
        {
            var s = Arena(stats: ("intimidate_enemies_for_X_seconds_when_they_hit_you", seconds));
            Struck(s);
            return (s.MonsterIntimidated(0, 4.9), s.MonsterIntimidated(0, 5.1));
        }
        Assert.Equal(((false, false), (true, false)), (Of(0), Of(4)));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(50, 1.5)]
    public void A_hit_by_an_enemy_gives_glory(int generation, double glory)
    {
        if (!SkillsWestWorldPoe2.Ready) return;
        double After(int value)
        {
            var s = SkillsWestWorldPoe2.Fight("HammerOfTheGodsPlayer", 1, [SkillsWestWorldPoe2.Still(215, 200)]);
            s.BonusPlayerStats["gain_X_glory_when_hit_by_an_enemy"] = value;
            s.BonusPlayerStats["glory_generation_+%"] = generation;
            WornStats.Call(s, "DamagePlayer", new Poe2Monsters.Attack(1, 1, 1000, 7, 21391, 26777), 1.0, 0, false);
            return s.GloryOf("HammerOfTheGodsPlayer");
        }
        Assert.Equal((0, glory), (After(0), After(1)));
    }

    [Fact]
    public void A_dodge_roll_is_faster_and_gives_guard()
    {
        if (Off) return;
        double Seconds(int faster)
        {
            var s = Arena(stats: ("dodge_roll_speed_+%", faster));
            s.RollStats = true;
            WornStats.Call(s, "RollRecordChanged", 1.0);
            return (double)WornStats.Call(s, "RollSeconds")!;
        }
        double whole = Seconds(0);
        Assert.Equal((Math.Round(whole / Math.Sqrt(1.2), 6), Math.Round(whole / Math.Sqrt(1.3), 6)), (Math.Round(Seconds(20), 6), Math.Round(Seconds(30), 6)));

        const string Gives = "gain_guard_equal_to_%_of_your_missing_energy_shield_for_4_seconds_on_dodge_roll";
        (int Then, int Later) Guard(int share, int shield)
        {
            var s = Arena(stats: (Gives, share));
            WornStats.Set(s, "_maximumEnergyShield", 1000);
            s.SetPools(shield: shield, lostAt: 1);
            s.Handle(DodgeUse, 1);
            return (s.PlayerGuard(1.01), s.PlayerGuard(5.1));
        }
        Assert.Equal(((0, 0), (70, 0), (140, 0), (0, 0)), (Guard(0, 300), Guard(10, 300), Guard(20, 300), Guard(20, 1000)));

        int Most(int value)
        {
            var s = Arena(stats: ("maximum_guard_is_based_on_energy_shield", value));
            WornStats.Set(s, "_maximumEnergyShield", 1000);
            Now(WornStats.Call(s, "GainGuard", 1_000_000, 4.0, 1.0));
            return s.PlayerGuard(1);
        }
        Assert.Equal((40_000, 2000), (Most(0), Most(1)));
    }

    // ---- Lines the server had already -----------------------------------------------------------------------------------

    [Fact]
    public void Rage_adds_damage_to_melee_attacks()
    {
        if (Off) return;
        double Hit(int rage, string scene, int each, int most = 1) => Bench.Strike(Hits.Scene(scene, ("critical_strike_chance_+%", -100)) with { Before = (s, t) => { if (rage > 0) s.GainRageNow(rage, t); return t; } },
            Stats(("minimum_physical_melee_attack_damage_+_per_rage", each * 100), ("maximum_physical_melee_attack_damage_+_per_rage", each * most * 100)), null).Hit;
        double none = Hit(0, "with a mace", 1), ten = Hit(10, "with a mace", 1) - Hit(10, "with a mace", 0), twenty = Hit(20, "with a mace", 1) - Hit(20, "with a mace", 0);
        Assert.Equal(Hit(0, "with a mace", 0), none);
        // A thousand and two thousand added, more by the Rage's own share, times the attack's.
        Assert.InRange(ten / PlainAttackPoe2.Grown, 1000, 1200);
        Assert.InRange(twenty / PlainAttackPoe2.Grown, 2000, 2600);
        // The maximum counts by itself: the same roll takes twice as much of a maximum raised by twice as much.
        double same = Hit(10, "with a mace", 1), three = Hit(10, "with a mace", 1, 3) - same, five = Hit(10, "with a mace", 1, 5) - same;
        Assert.True(three > 0);
        Assert.InRange(five, 2 * three - 2, 2 * three + 2);
        Assert.Equal(Hit(10, "with a bow", 0), Hit(10, "with a bow", 1));
    }

    [Fact]
    public void Rage_comes_by_itself_and_is_not_lost()
    {
        if (Off) return;
        int After(int from, double seconds, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(stats));
            if (from > 0) s.GainRageNow(from, t);
            Bench.Play(s, t, t + seconds);
            return s.CurrentRage;
        }
        (string, int) regenerates = ("base_rage_regeneration_per_minute", 300), keeps = ("no_inherent_rage_loss", 1);
        Assert.Equal((0, 30), (After(0, 4), After(30, 8, keeps)));
        Assert.InRange(After(30, 8), 9, 11);   // 5 a second, after the first four
        Assert.InRange(After(0, 4, regenerates, keeps), 19, 20);
        Assert.Equal(0, After(0, 4, keeps));
    }

    [Fact]
    public void Spell_damage_is_leeched_as_life()
    {
        if (Off) return;
        double Leeched(int permyriad)
        {
            var use = Bench.Strike(Hits.Scene("plain", ("base_maximum_life", 20_000), ("critical_strike_chance_+%", -100)) with { Before = (s, t) => { s.SetPools(life: 100); return t; } },
                Stats(("base_life_leech_from_all_spell_damage_permyriad", permyriad)), "IceNovaPlayer");   // it hits once
            return use.Session.LeechLeft.Life / use.Hit;
        }
        Assert.Equal(0, Leeched(0));
        Assert.InRange(Leeched(1000), 0.09, 0.101);
    }

    [Fact]
    public void Attributes_needed_by_items_and_gems()
    {
        if (Off) return;
        bool Wears(int needs, params (string, int)[] stats)
        {
            var s = ItemWorldPoe2.World([], requirements: true);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            var type = ItemWorldPoe2.Plain("Boots") with { Requirements = new(needs, 0, 0) };
            return (bool)WornStats.Call(s, "MeetsRequirements", Poe2Items.Create(type), type, WornStats.Call(s, "PlayerStatBag")!, Poe2Equipment.BootsRow)!;
        }
        int strength = ItemWorldPoe2.World([]).Sheet.Strength, share = (int)(strength / 1.25);
        const string More = "global_item_attribute_requirements_+%";
        Assert.Equal((true, false, true, false), (Wears(strength), Wears(strength, (More, 25)), Wears(share, (More, 25)), Wears(share + 1, (More, 25))));

        bool Socketed(params (string, int)[] stats)
        {
            var s = ItemWorldPoe2.World([], CharacterClass.Warrior, requirements: true);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            return (bool)WornStats.Call(s, "MeetsGemRequirements", Bench.GemOf("FireballPlayer"), 20)!;
        }
        Assert.Equal((false, true), (Socketed(), Socketed(("global_skill_gems_no_attribute_requirements", 1))));
    }

    [Fact]
    public void Spell_damage_rises_with_the_mana_spent()
    {
        if (Off) return;
        double Hit(int spent, int value) => Bench.Strike(Hits.Scene("plain", ("critical_strike_chance_+%", -100), ("spell_minimum_added_fire_damage", 1_000_000), ("spell_maximum_added_fire_damage", 1_000_000)) with
            { Before = (s, t) => { if (spent > 0) WornStats.Call(s, "SpentMana", spent, t); return t; } }, Stats(("spell_damage_+%_per_200_mana_spent_recently", value)), "FireballPlayer").Hit;
        double plain = Hit(0, 0), near = plain * 0.003;
        foreach (int value in new[] { 10, 15 })
        {
            Assert.Equal(plain, Hit(0, value), near);
            Assert.Equal(plain * (1 + 2 * value / 100.0), Hit(450, value), near);
        }
    }

    [Fact]
    public void Remnant_skills_reserve_less()
    {
        if (Off) return;
        double Of(int value, params string[] types) => Poe2PassiveStats.ReservationEfficiency(new Dictionary<string, int> { ["reservation_efficiency_+%_of_remnant_skills"] = value }, types);
        Assert.Equal((1, 1.8, 2, 1), (Of(0, "GeneratesRemnants"), Of(80, "GeneratesRemnants"), Of(100, "GeneratesRemnants"), Of(100, "Herald")));
    }

    [Fact]
    public void The_energy_shield_stays_with_Eldritch_Battery()
    {
        if (Off) return;
        int Shield(params (string, int)[] stats) => Bench.Enter(Bench.Plain, Stats([.. stats, ("base_maximum_energy_shield", 500)])).Session.Sheet.MaximumEnergyShield;
        (string, int) battery = (Poe2PassiveStats.EldritchBattery, 1);
        Assert.True(Shield() >= 500);
        Assert.Equal((0, Shield()), (Shield(battery), Shield(battery, ("energy_shield_cannot_be_converted", 1))));
    }

    [Fact]
    public void Attacks_gain_part_of_their_life_cost_as_damage()
    {
        if (Off) return;
        double Hit(int share, bool life) => Bench.Strike(Hits.Scene("with a mace", ("critical_strike_chance_+%", -100), ("base_life_cost_+%", 50_000), ("base_maximum_life", 50_000), ("base_skill_cost_life_instead_of_mana_%", life ? 100 : 0)),
            Stats(("attack_added_physical_damage_%_of_life_cost", share)), "BoneshatterPlayer").Hit;
        double plain = Hit(0, true);
        double fifteen = Hit(15, true) - plain, twenty = Hit(20, true) - plain;
        Assert.True(fifteen > 0);
        Assert.Equal(20 / 15.0, twenty / fifteen, 0.05);
        Assert.Equal(Hit(0, false), Hit(20, false));
    }

    // ---- Culling, broken armour, Reaper's Touch ---------------------------------------------------------------------------

    [Fact]
    public void Culling_strike_of_an_item()
    {
        if (Off) return;
        // The life left of a monster that had 4.9% or 60% of its life, hit for little.
        bool Dies(double share, string? gem, int value)
        {
            var use = Bench.Strike(Hits.Scene(gem is null ? "with a mace" : "plain") with { Before = (s, t) => { s.SetMonsterLife(0, (int)(100_000_000 * share)); return t; } }, Stats(("kill_enemy_on_hit_if_under_10%_life", value)), gem);
            return use.Session.MonsterLife(0) == 0;
        }
        foreach (string? gem in new[] { null, "FireballPlayer" })
            Assert.Equal((false, true, false), (Dies(0.049, gem, 0), Dies(0.049, gem, 1), Dies(0.6, gem, 1)));
    }

    [Fact]
    public void Critical_hits_break_armour()
    {
        if (Off) return;
        int Broken(int value, int critical)
        {
            var use = Bench.Strike(Hits.Scene("with a mace", ("critical_strike_chance_+%", critical)) with { Targets = [new Bench.Target(Armour: 1_000_000)] }, Stats(("global_apply_X_armour_break_on_crit", value)), null);
            return 1_000_000 - use.Session.MonsterArmour(0, use.At);
        }
        // Armour Break counts three times on a Normal monster.
        Assert.Equal((0, 1500, 2250, 0), (Broken(0, 1_000_000), Broken(500, 1_000_000), Broken(750, 1_000_000), Broken(750, -100)));
    }

    [Fact]
    public void Fully_broken_armour_counts_as_full_life()
    {
        if (Off) return;
        (bool Before, bool Broken) FullLife(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Targets = [new Bench.Target(Armour: 100)] }, Stats(("enemies_you_fully_armour_break_count_as_on_full_life", value)));
            s.Tick(t);
            s.SetMonsterLife(0, 50_000_000);
            bool Counts() => s.HitConditionsOn(0).Contains(SupportsPoe2.Conditions.TargetFullLife);
            bool before = Counts();
            var breaks = typeof(InstanceSessionPoe2).GetMethod("BreakArmour", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, [typeof(uint), typeof(int), typeof(int), typeof(double), typeof(bool)])!;
            Now(breaks.Invoke(s, [0u, 0, 1000, t, false]));
            Assert.True(s.MonsterArmourFullyBroken(0, t));
            return (before, Counts());
        }
        Assert.Equal(((false, false), (false, true)), (FullLife(0), FullLife(1)));
    }

    [Theory]
    [InlineData(MonsterRarity.Rare)]
    [InlineData(MonsterRarity.Unique)]
    public void Slain_rare_enemies_give_Reapers_Touch(MonsterRarity slain)
    {
        if (Off) return;
        const string Touch = "gain_X_reapers_touch_per_monster_power_of_slain_rare_or_unique_enemies";
        (int Gained, bool Culled, int Left, bool RareCulled, int Later) Of(int value)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Targets = [new(), new(X: 260, Rarity: slain), new(X: 270, Rarity: MonsterRarity.Rare)] }, Stats((Touch, value)));
            s.Tick(t);
            int Stacks(double at) => s.ReapersTouch(at);
            Now(WornStats.Call(s, "DamageMonster", 1, s.MonsterLife(1), t));
            int gained = Stacks(t);
            Now(WornStats.Call(s, "KillsOutright", 2, s.MonsterLife(2), t));
            bool rare = s.MonsterLife(2) == 0;
            Now(WornStats.Call(s, "KillsOutright", 0, s.MonsterLife(0), t));
            int left = Stacks(t);
            Bench.Play(s, t, t + 10.1);
            return (gained, s.MonsterLife(0) == 0, left, rare, Stacks(t + 10.1));
        }
        int power = (int)Poe2FlaskRules.MonsterPower(slain);
        Assert.Equal((0, false, 0, false, 0), Of(0));
        Assert.Equal((power, true, power - 1, false, 0), Of(1));
    }

    // ---- Recovery, blindness, skills --------------------------------------------------------------------------------------

    [Fact]
    public void Less_life_regeneration_and_less_from_life_flasks()
    {
        if (Off) return;
        double regained = Probe("life in a second"), drunk = Probe("life from a flask");
        Assert.True(regained > 50 && drunk > 40, $"{regained} {drunk}");
        Assert.Equal(regained / 2, Probe("life in a second", ("life_regeneration_rate_+%_final_from_zerips_serape", -50)), 1.0);
        foreach (int less in new[] { 60, 70 })
            Assert.Equal(drunk * (1 - less / 100.0), Probe("life from a flask", ("unique_body_armour_life_flask_life_recovery_+%_final", -less)), 2.0);
        Assert.Equal(Probe("mana from a flask"), Probe("mana from a flask", ("unique_body_armour_life_flask_life_recovery_+%_final", -70)));
    }

    [Fact]
    public void Blind_on_you_and_reversed()
    {
        if (Off) return;
        (string, int) blind = ("blind_from_sightless_conviction_unique", 1), reversed = ("effects_from_blinded_are_inverted", 1);
        foreach (string of in new[] { "accuracy", "evasion" })
        {
            (string, int)[] flat = [("accuracy_rating", 1000), ("base_evasion_rating", 1000)];
            double plain = Probe(of, flat);
            Assert.Equal(plain * 0.8, Probe(of, [.. flat, blind]), 1.0);
            Assert.Equal(plain * 1.2, Probe(of, [.. flat, blind, reversed]), 1.0);
            Assert.Equal(plain, Probe(of, [.. flat, reversed]));
        }
        var (s, t) = Bench.Enter(Bench.Plain, Stats(blind));
        Bench.Play(s, t, t + 0.5);
        Assert.True((bool)WornStats.Call(s, "HasBuff", s.PlayerId, "blinded", t + 0.5)!);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(150)]
    public void A_longer_perfect_timing_window(int value)
    {
        if (!SkillsEastWorldPoe2.Ready) return;
        double? End(int longer)
        {
            var s = SkillsEastWorldPoe2.InFight("SnipePlayer", 1, 1);
            s.BonusPlayerStats["perfect_timing_window_ms_+%"] = longer;
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 10, 0), 1);
            return s.PerfectWindow?.To;
        }
        if (End(0) is not double plain) return;
        int window = SkillsEastWorldPoe2.Gem("SnipePlayer").Effect.Sets![0].Stats["perfect_strike_timing_window_base_ms"];
        double stretch = SupportRecordFinalsPoe2Tests.Stretch(SkillsEastWorldPoe2.InFight("SnipePlayer", 1, 1), SkillsEastWorldPoe2.Gem("SnipePlayer"));
        Assert.Equal(plain + window * stretch * value / 100_000.0, End(value)!.Value, 3);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(30)]
    public void Offerings_give_more(int value)
    {
        if (Off) return;
        int Given(int effect)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Also = "SummonSkeletalSnipersPlayer" }, Stats(("offering_spells_effect_+%", effect)), "SoulOfferingPlayer");
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(1), s.MonsterId(0), 203, 200), t);
            t = Bench.Play(s, t, t + 3);
            s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 203, 200), t);
            for (double end = t + 4; t < end && s.OfferedSpellDamage(t) == 0;) t = Bench.Play(s, t, t + 0.05);
            return s.OfferedSpellDamage(t);
        }
        int plain = Given(0);
        Assert.True(plain > 0);
        Assert.Equal((int)(plain * (1 + value / 100.0)), Given(value));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(30)]
    public void Banners_give_more(int value)
    {
        if (!PresetWorldPoe2.Ready || PresetWorldPoe2.Gems.Triggered("WarBannerPlayer") is null) return;
        int Given(int effect)
        {
            var s = PresetWorldPoe2.InWorld(1_000_000, MonsterRarity.Normal, (225, 200));
            s.BonusPlayerStats["banner_aura_effect_+%"] = effect;
            s.BonusPlayerStats["gain_X_glory_when_an_enemy_is_killed"] = 100;
            s.Tick(0.5);
            int before = s.CombatStats(0.5).GetValueOrDefault("attack_speed_+%");
            Now(WornStats.Call(s, "DamageMonster", 0, s.MonsterLife(0), 1.0));
            Assert.Equal(100, s.Glory);
            s.Handle(PresetWorldPoe2.UseAt(PresetWorldPoe2.Skill("War Banner") | 1u << 12, 0, 0), 1.1);
            s.Tick(1.2);
            return s.CombatStats(1.5).GetValueOrDefault("attack_speed_+%") - before;
        }
        int plain = Given(0);
        Assert.Equal(25, plain);
        // To the nearest whole number, as the client's combined_aura_magnitude_+% has it (0x142797000, AuraMagnitude).
        Assert.Equal((int)Math.Round(plain * (1 + value / 100.0), MidpointRounding.AwayFromZero), Given(value));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    public void All_skills_have_more_quality(int value)
    {
        if (Off) return;
        (int Quality, int Without) Of(int added)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(("all_skill_gem_quality_+", added)), "FireballPlayer");
            int Quality() => ((IDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)SkillsEastWorldPoe2.Field(s, "_gems")!)[0].Gem.Quality;
            t = Bench.Play(s, t, t + 0.1);
            int with = Quality();
            s.BonusPlayerStats["all_skill_gem_quality_+"] = -added;   // taken off
            WornStats.Call(s, "ForgetCombatStats");
            Now(WornStats.Call(s, "EquipmentChanged"));    // what taking an item off does
            Bench.Play(s, t, t + 0.1);
            return (with, Quality());
        }
        var plain = Of(0);
        Assert.Equal((plain.Quality + value, plain.Quality), Of(value));
    }

    [Fact]
    public void Some_remnants_are_power_charge_remnants()
    {
        if (Off) return;
        (int Power, int Cold) Collected(int chance, double roll)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(("created_remnants_have_%_chance_to_be_power_charge_remnants", chance)));
            s.ChargeRandom = new ItemWorldPoe2.Always(roll);
            s.LeaveInfusion(InfusionPoe2.Cold, (200, 200), 0, t);
            t = Bench.Play(s, t, t + 2);
            return (Charges(s, ChargeTypePoe2.Power, t), s.Infusions(InfusionPoe2.Cold));
        }
        Assert.Equal(((0, 1), (1, 0), (0, 1)), (Collected(0, 0.19), Collected(20, 0.19), Collected(20, 0.21)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Allies_regenerate_by_your_life(int value)
    {
        if (Off) return;
        double Gained(int percent)
        {
            var use = Bench.Strike(Bench.Plain, Stats(("allies_in_your_presence_gain_x_life_regen_per_second_equal_to_%_of_your_maximum_life", percent), ("base_maximum_life", 20_000), ("minion_maximum_life_+%", 2000)), "SummonSkeletalWarriorsPlayer");
            var s = use.Session;
            double t = Bench.Play(s, use.At, use.At + 1);
            uint id = s.MinionIds[0];
            var ally = ((System.Collections.IEnumerable)SkillsEastWorldPoe2.Field(s, "_minions")!).Cast<object>().First();
            ally.GetType().GetField("Life")!.SetValue(ally, 10);
            Bench.Play(s, t, t + 2.05);
            return (s.MinionLife(id)!.Value - 10) / (double)s.Sheet.MaximumLife;
        }
        Assert.Equal(0, Gained(0));
        Assert.InRange(Gained(value), value * 0.02 * 0.98, value * 0.02 * 1.1);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    public void A_body_armour_gives_allies_near_a_share_of_its_own_armour(int value)
    {
        if (Off) return;
        (double Armour, double Item) Of(bool worn, bool near)
        {
            var type = ItemWorldPoe2.Base("Champion Cuirass");
            var item = ItemWorldPoe2.Item(type, implicits: [new SavedMod(type.Implicits!.Single(m => m.Id == "BodyArmourImplicitInspiring1").Hash, [value])]) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.BodyArmourRow) };
            var s = ItemWorldPoe2.World(worn ? [item] : [], CharacterClass.Witch, ItemWorldPoe2.Dummies(new(60, 20, 600, 10, 100, 0, 0), (500, 200)),
                [new SavedGem(PresetWorldPoe2.Gems.Gems.First(g => g.Name == "Skeletal Warrior").Hash, 20, 0)]);
            s.BonusSpirit = 1000;
            double t = Bench.Play(s, 0.1, 2);
            var ally = WornStats.Call(s, "FindMinion", s.MinionIds[0])!;
            if (!near) ((MonsterWalk)ally.GetType().GetField("Walk")!.GetValue(ally)!).Place((900, 900), t);
            return ((double)WornStats.Call(s, "AllyArmour", ally, t)!, (int)WornStats.Call(s, "WornBodyArmour")!);
        }
        var (plain, with, far) = (Of(false, true), Of(true, true), Of(true, false));
        Assert.True(plain.Armour > 0 && plain.Item == 0 && with.Item >= 446);
        Assert.Equal(plain.Armour + Math.Floor(with.Item * value / 100), with.Armour, 6);
        Assert.Equal(plain.Armour, far.Armour, 6);
    }

    // ---- Pledge of Absolution ---------------------------------------------------------------------------------------

    static readonly (string, int) Armoured = ("base_physical_damage_reduction_rating", 1000);

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    public void Deflection_rating_for_the_missing_armour(int value)
    {
        if (Off) return;
        int Of(int share, double broken)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(Armoured, ("base_deflection_rating_%_of_missing_armour", share)));
            double armour = s.PlayerArmour(t);
            Assert.True(armour >= 1000);
            if (broken > 0) s.BreakPlayerArmour(broken * armour, t);
            return (int)Math.Round(s.PlayerDeflection(t) * 100.0 / armour);
        }
        Assert.Equal((0, 0, value / 2, value), (Of(0, 0.5), Of(value, 0), Of(value, 0.5), Of(value, 5)));
    }

    [Fact]
    public void Your_armour_is_fully_broken_for_four_seconds_and_no_more_is_taken()
    {
        if (Off) return;
        var s = Arena(stats: [Armoured]);
        int whole = Struck(Arena()).Life, armoured = Struck(Arena(stats: [Armoured])).Life;
        Assert.True(armoured < whole);
        s.BreakPlayerArmour(1_000_000, 1);
        Assert.Equal(whole, Struck(s).Life);      // no 25 % more: KeywordPopups ArmourBreak, "non-player targets"
        Assert.Equal((double.PositiveInfinity, double.PositiveInfinity), (s.PlayerArmourBroken(1), s.PlayerArmourBroken(4.99)));
        s.Tick(5.01);
        Assert.Equal(0, s.PlayerArmourBroken(5.01));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(60)]
    public void Hits_against_you_break_your_armour(int value)
    {
        if (Off) return;
        (double Broken, int Life) Of(Poe2DamageType type, int share)
        {
            var s = Arena(type, stats: [("base_physical_damage_reduction_rating", 100_000), ("hits_against_self_have_armour_break_physical_damage_%_dealt_as_armour_break", share)]);
            int life = Struck(s).Life;
            return (s.PlayerArmourBroken(1), life);
        }
        var hit = Of(Poe2DamageType.Physical, value);
        Assert.True(hit.Life > 0);
        Assert.Equal(hit.Life * value / 100.0, hit.Broken, 0.5);
        Assert.Equal((0, 0), (Of(Poe2DamageType.Physical, 0).Broken, Of(Poe2DamageType.Fire, value).Broken));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void Your_own_hits_break_your_armour(int value)
    {
        if (Off) return;
        (double Broken, int Damage) Of(int share, params (string, int)[] more)
        {
            var s = ItemWorldPoe2.World([], monsters: ItemWorldPoe2.Dummies(new(60, 20, 600, 10, 100, 0, 0), (205, 200)));
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            foreach (var (id, v) in new[] { ("base_physical_damage_reduction_rating", 100_000), ("armour_break_physical_damage_%_dealt_as_armour_break_to_self", share),
                ("attack_minimum_added_physical_damage", 992), ("attack_maximum_added_physical_damage", 992) }.Concat(more)) s.BonusPlayerStats[id] = v;
            var (damage, seconds) = ItemWorldPoe2.Attack(s, 1, skill: Poe2StartingSkills.PunchId);
            return (s.PlayerArmourBroken(1 + seconds), damage);
        }
        var hit = Of(value);
        Assert.True(hit.Damage > 900);
        Assert.Equal(hit.Damage * value / 100.0, hit.Broken, 0.1);
        Assert.Equal(0, Of(0).Broken);
        var both = Of(value, ("attack_minimum_added_fire_damage", 500), ("attack_maximum_added_fire_damage", 500));   // the fire breaks nothing
        Assert.Equal(hit.Damage + PlainAttackPoe2.Of(500), both.Damage);
        Assert.Equal(hit.Broken, both.Broken, 0.1);
    }

    [Fact]
    public void Divine_Strikes_while_your_armour_is_fully_broken()
    {
        if (Off) return;
        const string Grants = "divine_strikes_buff_grant_while_armour_fully_broken";
        int[] Of(bool broken, params (string, int)[] stats)
        {
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(ItemWorldPoe2.Plain("One Hand Mace")) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) }],
                monsters: ItemWorldPoe2.Dummies(new(60, 20, 600, 10, 100, 0, 0), (205, 200), (194, 200), (225, 200)));   // struck, behind the player, too far
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            foreach (var (id, v) in stats.Append(Armoured).Append(("attack_minimum_added_physical_damage", 1000)).Append(("attack_maximum_added_physical_damage", 1000))) s.BonusPlayerStats[id] = v;
            if (broken) s.BreakPlayerArmour(1_000_000, 1);
            Assert.Equal(broken && stats.Any(x => x.Item1 == Grants), s.DivineStrikes(1));
            double at = 1 + ItemWorldPoe2.Attack(s, 1).Seconds;
            Bench.Play(s, at, at + 0.5);
            s.Tick(5.5);
            Assert.False(s.DivineStrikes(5.5));
            return [.. Enumerable.Range(0, 3).Select(i => 100_000_000 - s.MonsterLife(i))];
        }
        var plain = Of(false, (Grants, 1));
        Assert.True(plain[0] > 1000 && plain[1] == 0 && plain[2] == 0, string.Join(" ", plain));
        Assert.Equal(plain, Of(true));
        var divine = Of(true, (Grants, 1));
        Assert.Equal(plain[0] * 1.15, divine[0], 2.0);
        Assert.Equal(plain[0] * 1.15, divine[1], 2.0);
        Assert.Equal(0, divine[2]);
        // By the increases of lightning damage: 15 % of the strike's own hit, all of its splash.
        var lightning = Of(true, (Grants, 1), ("lightning_damage_+%", 100));
        Assert.Equal(plain[0] * 1.30, lightning[0], 3.0);
        Assert.Equal(plain[0] * 2.30, lightning[1], 3.0);
    }

    [Theory]
    [InlineData(70)]
    [InlineData(100)]
    public void Deflection_rating_for_the_missing_energy_shield(int value)
    {
        if (Off) return;
        int Of(int each, int missing)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats(("+_deflection_rating_per_50_missing_maximum_energy_shield", each), ("base_maximum_energy_shield", 1000)));
            s.SetPools(shield: s.Sheet.MaximumEnergyShield - missing, lostAt: t);
            return s.PlayerDeflection(t);
        }
        Assert.Equal((0, 0, value, value * 10), (Of(0, 500), Of(value, 49), Of(value, 99), Of(value, 500)));
    }

    [Fact]
    public void Enemies_stay_frozen_longer()
    {
        if (Off) return;
        double Frozen(int longer)
        {
            var use = Bench.Strike(Hits.Scene("plain", ("hit_damage_freeze_multiplier_+%", 100_000_000)), Stats(("freeze_duration_+%", longer)), "IceNovaPlayer");
            double t = use.At;
            Assert.True(use.Session.IsMonsterFrozen(0, t));
            while (use.Session.IsMonsterFrozen(0, t) && t < use.At + 30) t += 0.01;
            return t - use.At;
        }
        double plain = Frozen(0);
        Assert.True(plain > 1);
        Assert.Equal(plain * 1.25, Frozen(25), 0.06);
    }
}
