using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using East = GameServer.Core.Tests.SkillsEastWorldPoe2;
using Jewellery = GameServer.Core.Tests.UniqueJewelleryPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What lines of runes, soul cores, idols and talismans do (InstanceSessionPoe2.SocketableRules.cs), each with and without the line
/// and by the amount it says; Data/item-stat-marks-jewellery.tsv names the test of each.</summary>
public class SocketableRulesPoe2Tests
{
    static bool Off => !PresetWorldPoe2.Ready || !ItemWorldPoe2.Ready || !Protocol.Poe2Build.Is100;
    static Dictionary<string, int> Stats(params (string, int)[] stats) => stats.ToDictionary(s => s.Item1, s => s.Item2);
    static object? Call(InstanceSessionPoe2 s, string name, params object?[] args) => WornStats.Call(s, name, args);
    static (InstanceSessionPoe2 S, double At) World(params (string, int)[] stats) => Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(5) }, Stats(stats));
    static readonly Poe2Monsters.Attack Swing = new(100, 100, 2000, 7, 21391, 26777);

    sealed class Rolls(params double[] rolls) : SteadyRandom(1)
    {
        int _next;
        public override double NextDouble() => _next < rolls.Length ? rolls[_next++] : 0.9999;
        public override int Next(int a, int b) => _next < rolls.Length ? a + (int)(rolls[_next++] * (b - a)) : a;
    }

    static object? Roll(InstanceSessionPoe2 s, double t) => Call(s, "PlayerAttackRoll", 0, Poe2StartingSkills.WeaponAttackId, (200, 200), t, 1000);

    [Fact]
    public void Enemies_blinded_maimed_and_bleeding_cannot_evade()
    {
        if (Off) return;
        bool Misses(string[] ailments, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(5), Targets = [new(Evasion: 1000)] }, Stats([("accuracy_rating_+%", -100), .. stats]));
            foreach (string ailment in ailments) Call(s, "ApplyBuff", s.MonsterId(0), ailment, 20.0, t);
            return Enumerable.Range(0, 40).Any(k => Roll(s, t + k * 0.01) is null);
        }
        (string, int) stat = ("hits_cannot_be_evaded_vs_blinded_maimed_bleeding_enemies", 1);
        string[] all = ["blinded", "maim", "bleeding"];
        Assert.True(Misses(all));
        Assert.False(Misses(all, stat));
        foreach (string missing in all) Assert.True(Misses([.. all.Where(a => a != missing)], stat));
    }

    [Fact]
    public void Critical_hits_are_lucky_against_the_parried()
    {
        if (Off) return;
        bool Critical(bool parried, params (string, int)[] stats)
        {
            var (s, t) = World(stats);
            s.CombatRandom = new ItemWorldPoe2.Always(0.5);
            Assert.NotNull(Roll(s, t));   // the evasion's count begins
            if (parried) Call(s, "ParryMonster", 0, t);
            s.CombatRandom = new Rolls(0.9, 0.0);
            Assert.NotNull(Roll(s, t));
            return s.LastAttackCritical;
        }
        (string, int) stat = ("critical_chance_luck_against_parry_debuffed_enemies", 1);
        Assert.Equal((true, false, false), (Critical(true, stat), Critical(true), Critical(false, stat)));
        Assert.False(Critical(true, stat, ("critical_strike_chance_cannot_be_rerolled", 1)));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(10)]
    public void Attacks_break_armour_by_the_maximum_ward(int percent)
    {
        if (Off) return;
        int Broken(int ward, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = Bench.BaseOf(5), Targets = [new(Armour: 5000)] }, Stats(stats));
            WornStats.Set(s, "_maximumWard", ward);
            int armour = s.MonsterArmour(0, t);
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "SocketablesAfterAttack", 0, 0u, Call(s, "PassiveStatBag"), t)!) { }
            return armour - s.MonsterArmour(0, t);
        }
        (string, int) stat = ("break_armour_on_attack_hit_%_of_max_ward", percent);
        Assert.Equal((0, 3 * 20 * percent, 0), (Broken(2000), Broken(2000, stat), Broken(0, stat)));   // a normal monster loses three times what is broken
    }

    [Fact]
    public void Cursed_enemies_take_more()
    {
        if (Off) return;
        double Taken(string? gem, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain with { Weapon = null }, Stats(stats), gem);
            if (gem is not null)
            {
                uint skill = InstanceGemsPoe2.FirstGemSkillId;
                s.Handle(PresetWorldPoe2.UseOn(skill, s.MonsterId(0), 205, 200), t);
                Bench.Play(s, t, t + 4);
                Assert.NotEmpty(s.MonsterDebuffs(0, t + 4));
                t += 4;
            }
            return (double)Call(s, "MonsterDamageTaken", 0, t)!;
        }
        (string, int) stat = ("enemies_damage_taken_+%_while_cursed", 5);
        Assert.Equal(0.05, Taken("EnfeeblePlayer", stat) - Taken("EnfeeblePlayer"), 6);
        Assert.Equal(Taken(null), Taken(null, stat));
    }

    [Fact]
    public void Marks_that_activate_give_onslaught_and_glory()
    {
        if (Off || !SkillsWestWorldPoe2.Ready) return;
        double Onslaught(params (string, int)[] stats)
        {
            var (s, t) = World(stats);
            Call(s, "OnMarkActivated", t);
            double end = t;
            while (s.HasBuff(s.PlayerId, "onslaught", end) && end < t + 60) end += 0.1;
            return end - t;
        }
        Assert.Equal(4, Onslaught(("gain_onslaught_for_x_seconds_when_your_marks_activate", 4)), 0.11);
        Assert.Equal(0, Onslaught());
        double Glory(int value)
        {
            var s = SkillsWestWorldPoe2.Fight("HammerOfTheGodsPlayer", 1, [SkillsWestWorldPoe2.Still(215, 200)]);
            if (value > 0) s.BonusPlayerStats["mark_grants_%_max_glory_to_random_skill_on_activate"] = value;
            Call(s, "GloryOfMark", 1.0);
            return s.GloryOf("HammerOfTheGodsPlayer");
        }
        Assert.Equal((5, 0), (Glory(25), Glory(0)));   // it needs 20
    }

    [Fact]
    public void Enemies_blinded_lately_have_no_critical_bonus()
    {
        if (Off) return;
        int Takes(bool blind, double after, params (string, int)[] stats)
        {
            var s = MonsterCriticalsPoe2Tests.Session(0);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            if (blind) Call(s, "BlindMonster", 0, 1.0);
            return (int)Call(s, "MonsterCritical", 0, Swing, 100, 1 + after)!;
        }
        (string, int) stat = ("enemies_you_blind_have_no_crit_bonus_for_x_seconds", 8);
        Assert.Equal((100, 130), (Takes(true, 7.9, stat), Takes(true, 8.1, stat)));
        Assert.Equal((130, 130), (Takes(false, 1, stat), Takes(true, 1)));
    }

    [Fact]
    public void Critical_hits_do_no_more_on_consecrated_ground()
    {
        if (Off) return;
        int Takes(bool ground, params (string, int)[] stats)
        {
            var s = MonsterCriticalsPoe2Tests.Session(0);
            foreach (var (id, v) in stats) s.BonusPlayerStats[id] = v;
            if (ground) s.BonusPlayerStats["gifts_from_above_consecrated_ground_while_stationary"] = 1;
            return (int)Call(s, "MonsterCritical", 0, Swing, 100, 1.0)!;
        }
        (string, int) stat = ("self_take_no_extra_damage_from_critical_strikes_while_on_consecrated_ground", 1);
        Assert.Equal((100, 130, 130), (Takes(true, stat), Takes(true), Takes(false, stat)));
    }

    [Fact]
    public void Chaos_damage_is_taken_as_an_element()
    {
        List<(Poe2DamageType, int)> hit = [(Poe2DamageType.Physical, 100), (Poe2DamageType.Chaos, 200)];
        var parts = InstanceSessionPoe2.TakenAsRandomElement(hit, 15, new ItemWorldPoe2.Always(0), Poe2DamageType.Chaos);
        Assert.Equal([(Poe2DamageType.Physical, 100), (Poe2DamageType.Chaos, 170), (Poe2DamageType.Fire, 30)], parts.OrderBy(p => p.Type == Poe2DamageType.Fire).ThenBy(p => p.Type == Poe2DamageType.Chaos));
        if (Off) return;
        int Taken(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Jewellery.Foe(Poe2DamageType.Chaos, ("base_chaos_damage_resistance_%", 500)), Stats(stats));
            return Jewellery.Struck(s, t);
        }
        // 1000 at 75 % resistance; a fifth of it meets the fire resistance, negative here.
        var (plain, at) = Bench.Enter(Jewellery.Foe(Poe2DamageType.Chaos), Stats());
        int fire = 200 * (100 - Convert.ToInt32(Call(plain, "PlayerResistanceLocked", Poe2DamageType.Fire, at))) / 100;
        Assert.Equal((250, 200 + fire), (Taken(), Taken(("chaos_damage_from_hits_%_taken_as_random_element", 20))));
    }

    [Fact]
    public void Reaching_low_life_gives_an_endurance_charge_every_two_seconds()
    {
        if (Off) return;
        var (s, t) = World(("gain_endurance_charge_on_reaching_low_life_once_per_2s", 1));
        var bag = Call(s, "PassiveStatBag");
        int At(double at, bool low)
        {
            s.SetPools(life: low ? s.Sheet.MaximumLife / 4 : s.Sheet.MaximumLife);
            Call(s, "OnReachingLowLife", bag, at);
            return s.Charges(ChargeTypePoe2.Endurance, at);
        }
        Assert.Equal((0, 1, 1), (At(t, false), At(t + 0.1, true), At(t + 1, true)));
        Assert.Equal((1, 1), (At(t + 1.1, false), At(t + 1.2, true)));       // too soon
        Assert.Equal((1, 2), (At(t + 2.2, false), At(t + 2.3, true)));
    }

    [Fact]
    public void Sprinting_costs_life()
    {
        if (Off) return;
        int Lost(bool sprints, params (string, int)[] stats)
        {
            var (s, t) = World([("base_maximum_life", 5000), .. stats]);
            Call(s, "JewelleryTick", t);
            s.SetPools(life: s.Sheet.MaximumLife);
            int life = s.PlayerLife;
            WornStats.Set(s, "_sprinting", sprints);
            Call(s, "JewelleryTick", t + 1);
            return life - s.PlayerLife;
        }
        (string, int) stat = ("life_loss_%_per_minute_while_sprinting", 300);
        Assert.Equal(World(("base_maximum_life", 5000)).S.Sheet.MaximumLife * 0.05, Lost(true, stat), 1.0);
        Assert.Equal((0, 0), (Lost(false, stat), Lost(true)));
    }

    // The walk's increase of the sprint; 200 / 100 are the player's maximum life and the presence's allies in GearPresencePoe2Tests.
    [Fact]
    public void Persistent_minions_make_the_sprint_faster()
    {
        int Bonus(bool persistent, int value)
        {
            int bonus = 0;
            GearPresencePoe2Tests.Raised(s =>
            {
                if (value > 0) s.BonusPlayerStats["sprint_movement_speed_+%_per_active_persistent_minion"] = value;
                var minion = ((System.Collections.IEnumerable)East.Field(s, "_minions")!).Cast<object>().Single();
                minion.GetType().GetField("Persistent")!.SetValue(minion, persistent);
                WornStats.Set(s, "_sprintMinions", ((System.Collections.IEnumerable)Call(s, "ActiveMinions", 0.7)!).Cast<object>().Count(m => (bool)m.GetType().GetField("Persistent")!.GetValue(m)!));   // counted as the sprint begins
                bonus = (int)Call(s, "SprintBonusPercent")!;
                minion.GetType().GetField("Persistent")!.SetValue(minion, false);
            }, (WornStats.Other, 1));
            return bonus;
        }
        if (Off) return;
        Assert.Equal((50, 53, 50), (Bonus(true, 0), Bonus(true, 3), Bonus(false, 3)));
    }

    [Theory]
    [InlineData("allies_in_presence_life_regeneration_rate_per_minute_equal_to_your_maximum_life_%", 60)]
    public void Allies_regenerate_a_share_of_the_players_life(string stat, int onePercent)
    {
        if (Off) return;
        int maximum = 0;
        int Life(int value, int area = 1) => GearPresencePoe2Tests.Raised(s =>
        {
            WornStats.Set(s, "_maximumLife", maximum = 1000);
            if (value > 0) s.BonusPlayerStats[stat] = value;
            s.BonusPlayerStats["presence_area_+%"] = area;
        }, (WornStats.Other, 1)).Life;
        int plain = Life(0);
        Assert.InRange(Life(onePercent * 5) - plain, maximum * 0.05 * 4.5, maximum * 0.05 * 5.5);   // 5 % a second, over five seconds
        Assert.Equal(plain, Life(onePercent * 5, -100));
    }

    [Fact]
    public void Thorns_are_lucky_against_fully_broken_armour()
    {
        if (Off) return;
        int Dealt(bool broken, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Jewellery.Foe(Poe2DamageType.Physical, ("thorns_minimum_base_physical_damage", 1000), ("thorns_maximum_base_physical_damage", 2000)), Stats(stats));
            if (broken) ((Dictionary<int, double>)East.Field(s, "_armourFullyBrokenUntil")!)[1] = t + 20;
            WornStats.Set(s, "_random", new Rolls(0, 0.999));
            int before = s.MonsterLife(1);
            Call(s, "Retaliate", 1, t);
            return before - s.MonsterLife(1);
        }
        (string, int) stat = ("thorns_damage_is_lucky_against_enemies_with_fully_broken_armour", 1);
        int plain = Dealt(true);
        Assert.Equal(2.0, Dealt(true, stat) / (double)plain, 0.01);
        Assert.Equal(Dealt(false), Dealt(false, stat));
    }

    [Theory]
    [InlineData(2.0, 10)]
    [InlineData(10.0, 20)]
    public void The_end_of_a_sprint_gives_guard(double seconds, int expected)
    {
        if (Off) return;
        int Guard(params (string, int)[] stats)
        {
            var (s, t) = World([("base_maximum_life", 5000), .. stats]);
            WornStats.Set(s, "_sprinting", true);
            WornStats.Set(s, "_sprintingSince", t - seconds);
            Call(s, "EndSprint", t);
            Assert.Equal(0, s.PlayerGuard(t + 4.01));
            return (int)Math.Round(s.PlayerGuard(t + 3.99) * 100.0 / s.Sheet.MaximumLife);
        }
        Assert.Equal((0, expected), (Guard(), Guard(("gain_guard_after_sprinting_equal_to_x%_of_maximum_life_per_second_sprinted_up_to_20%", 5))));
    }

    static (InstanceSessionPoe2 S, double At, int Lost) HitFor(int percentOfLife, params (string, int)[] stats)
    {
        var (s, t) = Bench.Enter(Jewellery.Foe(Poe2DamageType.Chaos), Stats(stats));
        s.SetPools(life: s.Sheet.MaximumLife);
        int life = s.PlayerLife, damage = s.Sheet.MaximumLife * percentOfLife / 100;
        Jewellery.Struck(s, t, damage, damage);
        return (s, t, life - s.PlayerLife);
    }

    [Fact]
    public void A_pause_does_not_count()
    {
        if (Off) return;
        var (s, t) = World(("gain_guard_after_sprinting_equal_to_x%_of_maximum_life_per_second_sprinted_up_to_20%", 5), ("base_maximum_life", 5000));
        WornStats.Set(s, "_sprinting", true);
        WornStats.Set(s, "_sprintingSince", t - 2);
        PauseTimersPoe2Tests.Pause(s, t, t + 60);
        Call(s, "EndSprint", s.GameTime(t + 60));
        Assert.Equal(0.1, s.PlayerGuard(s.GameTime(t + 60.1)) / (double)s.Sheet.MaximumLife, 0.001);
    }

    [Theory]
    [InlineData(true, 10)]
    [InlineData(false, 0)]
    public void A_reviving_minions_death_recovers_ward(bool persistent, int expected)
    {
        if (Off) return;
        int gained = -1;
        void Dies(InstanceSessionPoe2 s)
        {
            s.BonusPlayerStats["recover_x%_of_maximum_ward_on_persistent_minion_death"] = 10;
            WornStats.Set(s, "_maximumWard", 100);
            WornStats.Set(s, "_playerWard", 50);
            var minion = ((System.Collections.IEnumerable)East.Field(s, "_minions")!).Cast<object>().Single();
            minion.GetType().GetField("Persistent")!.SetValue(minion, persistent);
            foreach (var _ in (IEnumerable<byte[]>)Call(s, "HurtMinion", minion, 100_000, 0.7)!) { }
            gained = (int)East.Field(s, "_playerWard")! - 50;
        }
        try { GearPresencePoe2Tests.Raised(Dies, (WornStats.Other, 1)); } catch (InvalidOperationException) { }   // it then reads the life of the minion, which is gone
        Assert.Equal(expected, gained);
    }

    [Fact]
    public void A_savage_hit_gives_guard()
    {
        if (Off) return;
        (string, int) stat = ("gain_guard_%_of_maximum_life_for_4_seconds_on_taking_savage_hit", 20);
        double Guard(int hit, params (string, int)[] stats) { var (s, t, _) = HitFor(hit, stats); return Math.Round(s.PlayerGuard(t + 3.99) * 100.0 / s.Sheet.MaximumLife); }
        Assert.Equal((20, 0, 0), (Guard(16, stat), Guard(14, stat), Guard(16)));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(100)]
    public void Life_lost_to_hits_is_armour_for_eight_seconds(int percent)
    {
        if (Off) return;
        (string, int) stat = ("gain_armour_from_%_life_loss_from_hits_lasting_8_seconds", percent);
        double[] Armour(params (string, int)[] stats)
        {
            var (s, t, lost) = HitFor(10, stats);
            Assert.True(lost > 1000);
            double at = s.PlayerArmour(t + 7.9), later = s.PlayerArmour(t + 8.1);
            return [(at - later) / lost, later];
        }
        var (with, without) = (Armour(stat), Armour());
        Assert.Equal(percent / 100.0, with[0], 0.001);
        Assert.Equal([0, with[1]], without);
    }

    [Fact]
    public void The_first_deflection_in_a_while_prevents_more()
    {
        if (Off) return;
        var (s, t) = World(("base_damage_%_deflected_if_you_have_not_deflected_recently", 15));
        var (plain, _) = World();
        int Prevents(InstanceSessionPoe2 of, double at) => (int)Call(of, "DamageDeflected", at)!;
        Assert.Equal(Prevents(plain, t) + 15, Prevents(s, t));
        WornStats.Set(s, "_deflectedAt", t);
        Assert.Equal((Prevents(plain, t), Prevents(plain, t) + 15), (Prevents(s, t + 3.9), Prevents(s, t + 4.1)));
    }

    [Fact]
    public void Movement_speed_speeds_the_recharge()
    {
        if (Off) return;
        double Factor(params (string, int)[] stats) { var (s, t) = World(stats); return (double)Call(s, "RechargeFactor", t)!; }
        (string, int) stat = ("increases_and_reductions_to_move_speed_apply_to_es_recharge_rate", 1), speed = ("base_movement_velocity_+%", 30), rate = ("energy_shield_recharge_rate_+%", 50);
        Assert.Equal((0.3, 0.0, 0.0), (Math.Round(Factor(stat, speed, rate) - Factor(speed, rate), 6), Math.Round(Factor(stat, rate) - Factor(rate), 6), Math.Round(Factor(speed) - Factor(), 6)));
    }

    static bool Recharges(InstanceSessionPoe2 s, double now, Action act)
    {
        WornStats.Set(s, "_lastHitAt", now);
        act();
        return (double)East.Field(s, "_lastHitAt")! < now;
    }

    [Fact]
    public void Two_thousand_mana_start_the_recharge()
    {
        if (Off) return;
        var (s, t) = World(("energy_shield_recharge_starts_after_spending_2000_mana_every_2_seconds", 1));
        bool Spend(int mana, double at) => Recharges(s, at, () => Call(s, "RechargeAfterMana", mana, at));
        Assert.Equal((false, true), (Spend(1999, t), Spend(1, t + 0.1)));
        Assert.Equal((false, true), (Spend(2000, t + 1), Spend(1, t + 2.2)));   // no more than once every 2 seconds
        (s, t) = World();
        Assert.False(Spend(4000, t));
    }

    [Fact]
    public void Minions_revived_by_the_timer_start_the_recharge()
    {
        if (Off) return;
        bool Starts(bool due, params (string, int)[] stats)
        {
            var (s, t) = World(stats);
            ((System.Collections.IList)East.Field(s, "_reviving")!).Add((1u, 100));
            WornStats.Set(s, "_reviveAt", due ? t : t + 1);
            return Recharges(s, t, () => { foreach (var _ in (IEnumerable<byte[]>)Call(s, "ResummonTick", t)!) { } });
        }
        (string, int) stat = ("energy_shield_recharge_start_when_minions_reform", 1);
        Assert.Equal((true, false, false), (Starts(true, stat), Starts(false, stat), Starts(true)));
    }
}
