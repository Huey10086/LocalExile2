using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Supports of Perfect Timing, of Ready Stance, those that daze, and Vampirism and Fluke.</summary>
public class TimingSupportsPoe2Tests : SkillSurveyKitPoe2
{
    [Theory]
    [InlineData("Window of Opportunity I", 1.35)]
    [InlineData("Window of Opportunity II", 1.45)]
    public void A_shorter_window_deals_more_with_Perfect_Timing(string support, double more)
    {
        if (!HitSupports) return;
        (double Lost, double Window) Of(string? with, bool perfect) => Snipe(Armed("Snipe", with), 1, perfect);
        double window = GemNamed("Snipe").Effect.Sets![0].Stats["perfect_strike_timing_window_base_ms"] / 1000.0;
        Assert.Equal((window - Math.Round(window * 1000 * 0.65) / 1000) * SnipeStretch, Of(null, true).Window - Of(support, true).Window, 3);
        Assert.Equal(more, Of(support, true).Lost / Of(null, true).Lost, 2);
        Assert.Equal(1, Of(support, false).Lost / Of(null, false).Lost, 3);
        SupportProof.Of(support, "perfect_timing_window_ms_+%", "support_window_of_opportunity_perfect_timing_damage_+%_final");
    }

    // 8 % more a stack, at most three, all gone with one that fails or after ten seconds.
    [Fact]
    public void Perfection_builds_with_each_Perfect_Timing()
    {
        if (!HitSupports) return;
        double[] Of(string? with)
        {
            var s = Armed("Snipe", with);
            var lost = new List<double>();
            foreach (var (at, perfect) in new[] { (1.0, true), (5, true), (9, true), (13, true), (17, false), (21, true) }) lost.Add(Snipe(s, at, perfect).Lost);
            Assert.Equal(with is not null, s.HasBuff(s.PlayerId, "perfection_buff", 24));
            for (double t = 25; t < 34; t += Frame) s.Tick(t);
            lost.Add(Snipe(s, 34, false).Lost / Snipe(s, 38, false).Lost);
            return [.. lost];
        }
        var (plain, with) = (Of(null), Of("Perfection"));
        Assert.Equal([1.08, 1.16, 1.24, 1.24, 1.0, 1.08, 1.0], with.Zip(plain, (a, b) => Math.Round(a / b, 2)));
        SupportProof.Of("Perfection", "gain_X_perfection_on_successful_perfect_timing");
    }

    [Fact]
    public void Perfected_Endurance_gives_an_endurance_charge_for_a_hit_with_Perfect_Timing()
    {
        if (!HitSupports) return;
        int Of(string? with, bool perfect)
        {
            var s = Armed("Snipe", with);
            Snipe(s, 1, perfect);
            return s.Charges(ChargeTypePoe2.Endurance, 3);
        }
        Assert.Equal(0, Of(null, true));
        Assert.Equal(0, Of("Perfected Endurance", false));
        Assert.True(Of("Perfected Endurance", true) >= 1);
        SupportProof.Of("Perfected Endurance", "chance_to_gain_endurance_charge_on_perfect_timing_hit_%");
    }

    // ---- Daze ----

    [Fact]
    public void Opening_Move_dazes_what_is_on_full_life()
    {
        if (!HitSupports) return;
        bool Of(string? with, bool full)
        {
            var s = Armed("Leap Slam", with);
            if (!full) WornStats.Call(s, "DamageMonster", 0, 1000, 0.5);
            Assert.False(double.IsNaN(Strike(s, 1, 3)));
            return s.HasBuff(s.MonsterId(0), "dazed", 3);
        }
        Assert.False(Of(null, true));
        Assert.True(Of("Opening Move", true));
        Assert.False(Of("Opening Move", false));
        SupportProof.Of("Opening Move", "daze_on_hit_vs_enemies_at_full_life");
    }

    [Fact]
    public void Break_Posture_dazes_for_eight_seconds_when_the_armour_is_broken()
    {
        if (!HitSupports) return;
        (bool Broken, double Seconds) Of(string? with, int armour)
        {
            var s = Armed("Armour Breaker", with, armour: armour);
            double hit = Strike(s, 1, 3, _ => s.MonsterLife(0) < Many), t = hit;
            bool broken = s.MonsterArmourFullyBroken(0, hit);
            for (; s.HasBuff(s.MonsterId(0), "dazed", t); t += 0.05) s.Tick(t);
            return (broken, t - hit);
        }
        Assert.Equal((true, 0), Of(null, 10));
        Assert.Equal((false, 0), Of("Break Posture", 1_000_000));
        var (gone, seconds) = Of("Break Posture", 10);
        Assert.True(gone);
        Assert.InRange(seconds, 7.9, 8.1);
        SupportProof.Of("Break Posture", "support_apply_daze_on_armour_break", "support_daze_break_duration_ms");
    }

    [Theory]
    [InlineData(null, "Unearth", true, false)]
    [InlineData("Concussive Spells", "Unearth", true, true)]
    [InlineData("Concussive Spells", "Unearth", false, false)]
    [InlineData("Concussive Spells", "Ice Nova", true, false)]      // no physical damage
    public void Concussive_Spells_daze_with_a_physical_critical_hit(string? support, string skill, bool critical, bool dazes)
    {
        if (!HitSupports) return;
        var s = Armed(skill, support);
        s.CombatRandom = new Middle(critical ? 0 : 0.999);
        Assert.False(double.IsNaN(Strike(s, 1, 3.5)));
        Assert.Equal(critical, s.LastSpellCritical);
        Assert.Equal(dazes, s.HasBuff(s.MonsterId(0), "dazed", 3.5));
        if (dazes) SupportProof.Of(support!, "spell_daze_on_critical_hit_dealing_physical_damage");
    }

    // ---- Ready Stance ----

    static InstanceSessionPoe2 InStance(string? support, int life, params Poe2Monster[] monsters)
    {
        var s = Equipped("Bloodied Blade", support, ["Ice Nova"], monsters);
        if (life > 0) s.SetPools(life: life);
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), -10, 0), 1);
        for (double t = 1.02; t < 4 && s.StanceBuff(t) is null; t += Frame) s.Tick(t);
        return s;
    }

    // The first and the last level of the support, which has a guard of its own at each.
    [Theory]
    [InlineData(1, 5)]
    [InlineData(40, 200)]
    public void Defensive_Stance_gives_guard_on_entering_the_stance(int level, int flat)
    {
        if (!HitSupports) return;
        double now = 0;
        int Guard(string? support)
        {
            var s = Equipped("Bloodied Blade", support, [], level, Still(400, 200, Many));
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 10, 0), 1);
            for (now = 1.02; s.StanceBuff(now) is null && now < 6; now += Frame) { Assert.Equal(0, s.PlayerGuard(now)); s.Tick(now); }
            Assert.NotNull(s.StanceBuff(now));
            int guard = s.PlayerGuard(now);
            if (support is not null)
            {
                Assert.Equal((int)(Maximum(s, "_maximumLife") * 5L / 100) + flat, guard);
                Assert.True(s.PlayerGuard(now + 3.8) > 0);
                Assert.Equal(0, s.PlayerGuard(now + 4.05));
            }
            return guard;
        }
        Assert.Equal(0, Guard(null));
        Assert.True(Guard("Defensive Stance") > 0);
        SupportProof.At("Defensive Stance", level, "entering_readied_stance_guard_duration_X_ms", "gain_%_of_maximum_life_as_guard_on_entering_readied_stance", "gain_X_guard_on_entering_readied_stance");
    }

    // How far Ice Nova reaches from the stance, and Earthrend's sword beside it.
    [Fact]
    public void Cleaving_Stance_widens_the_skill_used_from_the_stance()
    {
        if (!HitSupports) return;
        int Reach(string? support, bool stance)
        {
            var ring = Enumerable.Range(15, 40).Select(d => Still(200, 200 + d, Many)).ToArray();
            var s = Equipped("Bloodied Blade", support, ["Ice Nova"], ring);
            double at = 1;
            if (stance)
            {
                s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), -10, 0), 1);
                for (at = 1.02; s.StanceBuff(at) is null && at < 6; at += Frame) s.Tick(at);
                Assert.NotNull(s.StanceBuff(at));
            }
            var before = ring.Select((_, i) => s.MonsterLife(i)).ToArray();
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(1), 0, 5), at + 0.1);
            for (double t = at + 0.12; t < at + 2; t += Frame) s.Tick(t);
            return 15 + Enumerable.Range(0, ring.Length).Last(i => s.MonsterLife(i) < before[i]);
        }
        int plain = Reach(null, true), wide = Reach("Cleaving Stance", true);
        Assert.Equal(plain, Reach("Cleaving Stance", false));
        double radius = InstanceSessionPoe2.AreaCells(GemNamed("Ice Nova").At(20)!.Combat!.Stat("active_skill_base_area_of_effect_radius")) * (Math.Sqrt(1.25) - 1);
        Assert.InRange(wide - plain, (int)radius, (int)radius + 1);
        SupportProof.Of("Cleaving Stance", "support_next_skill_used_from_readied_gains_area_of_effect_+%");
    }

    // ---- Vampirism ----

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Vampirism_boosts_a_strike_every_six_seconds(int level)
    {
        if (!HitSupports) return;
        List<(double Lost, double Leech)> Of(string? with)
        {
            var s = Armed("Mace Strike", with, gemLevel: level);
            s.SetPools(life: 1);
            var all = new List<(double, double)>();
            foreach (double at in new[] { 1, 4, 7.1 })
            {
                double before = s.MonsterLife(0), leech = 0, had = s.LeechLeft.Life;
                Strike(s, at, at + 2.8, _ =>
                {
                    if (leech == 0) leech = s.LeechLeft.Life - Math.Min(had, s.LeechLeft.Life);
                    return false;
                });
                all.Add((before - s.MonsterLife(0), leech));
            }
            return all;
        }
        var (plain, with) = (Of(null), Of("Vampirism"));
        Assert.All(plain, p => Assert.Equal(0, p.Leech));
        double[] more = [1.3, 1, 1.3];
        for (int n = 0; n < 3; n++) Assert.Equal(more[n], with[n].Lost / plain[n].Lost, level == 1 ? 1 : 2);
        double share = Poe2CombatRules.LeechDamage((int)with[0].Lost) * 0.3;
        Assert.InRange(with[0].Leech, share * 0.9, share * 1.02);
        Assert.Equal(0, with[1].Leech);
        SupportProof.Of("Vampirism", "support_vampiric_strikes_empower_after_x_ms");
    }

    // ---- Fluke ----

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Fluke")]
    [InlineData("Ixchel's Torment")]
    public void Fluke_rolls_the_damage_of_every_triggered_spell(string support)
    {
        if (!HitSupports) return;
        double[] Of(string? with)
        {
            var s = Equipped("Armour Breaker", null, [], Still(205, 200, 1_000_000_000));
            List<SavedGem> gems = [new(GemNamed("Armour Breaker").Hash, 20, 0), new(GemNamed("Cast on Critical").Hash, 20, 1), new(GemNamed("Ice Nova").Hash, 20, 1, 0)];
            if (with is not null) gems.Add(new(GemNamed(with).Hash, 1, 1, 1));
            s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [Still(205, 200, 1_000_000_000)], new Middle());
            s.CombatRules = true;
            s.CombatRandom = new Middle(0.999);
            s.Arrange("mana", 0.01, "on");
            for (double t = 0.02; t < 1; t += Frame) s.Tick(t);
            var dealt = new List<double>();
            for (int n = 0; n < 200; n++)
            {
                double at = 1 + n, before = s.MonsterLife(0);
                // The nova knocks back: each comes from close by, from the one side and from the other.
                var (x, y) = s.MonsterCell(0, at);
                s.Arrange("tp", at, $"{x + (n % 2 == 0 ? -5 : 5)}", $"{y}");
                WornStats.Call(s, "GainEnergy", "_gain_X_centienergy_per_monster_power_on_crit", 100_000, 0u, 0, at, null);
                for (double t = at; t < at + 1; t += Frame) s.Tick(t);
                dealt.Add(before - s.MonsterLife(0));
            }
            return [.. dealt];
        }
        double plain = Of(null)[0];
        Assert.True(plain > 0);
        var with = Of(support).Select(d => d / plain).ToArray();
        Assert.All(with, r => Assert.InRange(r, 0.595, 1.605));
        Assert.InRange(with.Min(), 0.595, 0.65);
        Assert.InRange(with.Max(), 1.55, 1.605);
        Assert.InRange(with.Average(), 1.05, 1.15);
        SupportProof.Of(support, "support_randomise_lower_damage_+%_final", "support_randomise_higher_damage_+%_final");
    }

    // "recover between 0% and 20% of cost on use": of the triggered spell's own mana cost, whole points.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("Fluke")]
    [InlineData("Ixchel's Torment")]
    public void Fluke_gives_back_a_part_of_every_triggered_spells_cost(string support)
    {
        if (!HitSupports) return;
        int cost = GemNamed("Ice Nova").At(20)!.Combat!.Mana;
        int[] Of(string? with)
        {
            List<SavedGem> gems = [new(GemNamed("Armour Breaker").Hash, 20, 0), new(GemNamed("Cast on Critical").Hash, 20, 1), new(GemNamed("Ice Nova").Hash, 20, 1, 0)];
            if (with is not null) gems.Add(new(GemNamed(with).Hash, 1, 1, 1));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, CharacterClass.Warrior, gems, [Still(205, 200, 1_000_000_000)], new Middle());
            for (double t = 0.02; t < 1; t += Frame) s.Tick(t);
            var had = new List<int>();
            for (int n = 0; n < 200; n++)
            {
                s.SetPools(mana: cost);     // it is paid in full first: without it nothing is triggered
                WornStats.Call(s, "GainEnergy", "_gain_X_centienergy_per_monster_power_on_crit", 100_000, 0u, 0, 1.0 + n, null);
                for (double t = 1 + n; t < 1.2 + n; t += Frame) s.Tick(t);
                had.Add(s.PlayerMana);
            }
            return [.. had];
        }
        var back = Of(support).Zip(Of(null), (a, b) => a - b).ToArray();
        Assert.Equal((0, cost * 20 / 100), (back.Min(), back.Max()));
        Assert.InRange(back.Average(), cost * 0.08, cost * 0.11);
        Assert.Equal(0, GemNamed(support).SupportData!.At(1)!.Stats["support_randomise_lower_recover_%_cost_on_use"]);
        SupportProof.Of(support, "support_randomise_higher_recover_%_cost_on_use");
    }

    // The parts of a sequence and how long each takes: the final strike twice, then from the first; II's others at 25 % more of the base speed.
    [Theory]
    [InlineData("Ice Strike", 1)]
    [InlineData("Ice Strike", 20)]
    [InlineData("Tempest Flurry", 20)]
    public void Crescendo_repeats_the_final_strike(string skill, int level)
    {
        if (!HitSupports) return;
        List<(int Part, double Seconds)> Of(string? with)
        {
            var s = Armed(skill, with, Many, gemLevel: level);
            s.PlayerClips = PresetWorldPoe2.Clips;
            var seen = new List<(int, double)>();
            double t = 1;
            for (int k = 0; k < 10; k++)
            {
                s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
                double end = (((uint, int, double End)?)SkillsEastWorldPoe2.Field(s, "_comboStrike"))!.Value.End;
                seen.Add((s.ComboPart, end - t));
                for (double at = t; at < end; at += 0.005) s.Tick(at);
                t = end + 0.01;
            }
            return seen;
        }
        double weapon = PresetWorldPoe2.Items[BestFor(GemNamed(skill))!].Weapon!.AttackMs / 1000.0;
        var plain = Of(null);
        int parts = plain.Max(p => p.Part) + 1;
        int[] twice = [.. Enumerable.Range(0, parts), parts - 1];
        Assert.Equal(Enumerable.Range(0, 10).Select(k => k % parts), plain.Select(p => p.Part));
        foreach (string with in new[] { "Crescendo I", "Crescendo II" })
        {
            var s = Of(with);
            Assert.Equal(Enumerable.Range(0, 10).Select(k => twice[k % twice.Length]), s.Select(p => p.Part));
            foreach (var (part, seconds) in s)
            {
                double without = plain.First(p => p.Part == part).Seconds;
                if (with == "Crescendo I" || part == parts - 1) Assert.Equal(without, seconds, 1e-6);
                else Assert.Equal(0.25, (1 / seconds - 1 / without) * weapon, 0.01);     // flat on the whole percent of the weapon's speed
            }
            SupportProof.Of(with, "repeat_last_step_of_combo_attack");
        }
        SupportProof.Of("Crescendo II", "support_crescendo_non_final_strike_attack_speed_+%");
    }
}
