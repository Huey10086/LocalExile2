using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

// Fights with supports whose effect the server had: each shows the amount of the support's text.
public class SupportFightsPoe2Tests(Xunit.Abstractions.ITestOutputHelper output) : SkillSurveyKitPoe2
{
    // The nearest of three, however they are placed; then the next, and none twice (0x141d02ea3).
    [Theory]
    [InlineData("Snipe")]
    [InlineData("Essence Drain")]
    public void A_chain_goes_to_the_nearest_enemy_not_yet_struck(string skill)
    {
        if (!HitSupports) return;
        (int X, int Y)[] around = [(232, 200), (215, 206), (215, 218)];     // 17, 6 and 18 cells from the first
        foreach (int[] order in new[] { new[] { 0, 1, 2 }, [2, 1, 0], [1, 2, 0], [2, 0, 1] })
        {
            Poe2Monster[] all = [Still(215, 200, Many), .. order.Select(k => Still(around[k].X, around[k].Y, Many))];
            var once = Shoot(skill, "Chain I", all).Lost;
            Assert.Equal([1], Enumerable.Range(0, 3).Where(k => once[1 + Array.IndexOf(order, k)] > 0));
            var twice = Shoot(skill, "Chain II", all).When;
            Assert.True(twice[1 + Array.IndexOf(order, 1)] > twice[0]);
            Assert.True(twice[1 + Array.IndexOf(order, 2)] > twice[1 + Array.IndexOf(order, 1)]);     // 12 from the second, the other 18
            Assert.Equal(0, twice[1 + Array.IndexOf(order, 0)]);
        }
    }

    [Theory]
    [InlineData("Snipe", "Chain I", 1, 0.7)]
    [InlineData("Snipe", "Chain II", 2, 0.5)]
    [InlineData("Snipe", "Chain III", 2, 0.6)]
    [InlineData("Essence Drain", "Chain I", 1, 0.7)]
    public void Chain_strikes_more_enemies_for_less(string skill, string support, int chains, double share)
    {
        if (!HitSupports) return;
        Poe2Monster[] three = [Still(215, 200, Many), Still(220, 210, Many), Still(212, 214, Many), Still(205, 222, Many)];
        var plain = Shoot(skill, null, three).Lost;
        var chained = Shoot(skill, support, three).Lost;
        output.WriteLine($"{string.Join(",", plain)} | {string.Join(",", chained)}");
        Assert.Equal(1, plain.Count(l => l > 0));
        Assert.Equal(plain[0], chained[0]);
        Assert.Equal(1 + chains, chained.Count(l => l > 0));
        Assert.All(chained.Skip(1).Where(l => l > 0), l => Assert.Equal(share, l / (double)chained[0], 2));
        SupportProof.Of(support, "number_of_chains", "support_chain_hit_damage_+%_final_after_chaining");
    }

    [Theory]
    [InlineData("Snipe", "Pierce I", 0.8)]
    [InlineData("Essence Drain", "Pierce I", 0.8)]
    [InlineData("Snipe", "Pierce II", 1)]
    [InlineData("Essence Drain", "Pierce II", 1)]
    public void Pierce_goes_through_one_enemy_for_less(string skill, string support, double share)
    {
        if (!HitSupports) return;
        Poe2Monster[] line = [Still(215, 200, Many), Still(222, 200, Many), Still(229, 200, Many)];
        var plain = Shoot(skill, null, line).Lost;
        var pierced = Shoot(skill, support, line).Lost;
        Assert.Equal((0, 0), (plain[1], plain[2]));
        Assert.Equal((plain[0], 0), (pierced[0], pierced[2]));
        Assert.Equal(share, pierced[1] / (double)pierced[0], 2);
        SupportProof.Of(support, share < 1 ? ["base_chance_to_pierce_%", "support_pierce_projectile_damage_+%_final_if_pierced_enemy"] : ["base_chance_to_pierce_%"]);
    }

    [Theory]
    [InlineData("Snipe", "Heavy Projectiles I", 0.75)]
    [InlineData("Essence Drain", "Heavy Projectiles I", 0.75)]
    [InlineData("Snipe", "Heavy Projectiles II", 0.7)]
    [InlineData("Snipe", "Projectile Acceleration", 1.4)]
    [InlineData("Essence Drain", "Projectile Acceleration", 1.4)]
    public void A_support_of_the_speed_changes_the_flight(string skill, string support, double factor)
    {
        if (!HitSupports) return;
        // From two distances, so that the action's own time drops out.
        double Speed(string? with) => 40 / (Shoot(skill, with, Still(260, 200, Many)).When[0] - Shoot(skill, with, Still(220, 200, Many)).When[0]);
        double plain = Speed(null), changed = Speed(support);
        output.WriteLine($"{plain} {changed}");
        Assert.InRange(changed / plain, factor * 0.94, factor * 1.06);
        Assert.Equal((int)Math.Round(factor * 100 - 100), Equipped(skill, support, []).RecordStat(First, InstanceSessionPoe2.ProjectileSpeedStat));
        SupportProof.Of(support, support == "Projectile Acceleration" ? "base_projectile_speed_+%" : "support_slower_projectiles_projectile_speed_+%_final");
    }

    // The passives and the supports each brought projectile, attack and cast speed on a branch of its own: one of each at
    // once must count once each, and as increases of one sum.
    [Theory]
    [InlineData("Snipe", "Projectile Acceleration", 40, 1)]
    [InlineData("Essence Drain", "Projectile Acceleration", 40, 1)]
    [InlineData("Snipe", "Heavy Projectiles I", 0, 0.75)]
    public void A_passive_and_a_support_change_the_flight_once_each(string skill, string support, int increase, double more)
    {
        if (!HitSupports) return;
        double Flight(string? with, int passive, int x)
        {
            var s = Equipped(skill, with, [], Still(x, 200, Many));
            if (passive != 0) s.BonusPlayerStats["base_projectile_speed_+%"] = passive;
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), x, 200), 0.5);
            s.Handle(Release, 0.52);
            for (double t = 0.53; t < 5; t += Frame / 8) { s.Tick(t); if (s.MonsterLife(0) < Many) return t; }
            return double.NaN;
        }
        double Speed(string? with, int passive) => 40 / (Flight(with, passive, 260) - Flight(with, passive, 220));
        double plain = Speed(null, 0), node = Speed(null, 60) / plain, gem = Speed(support, 0) / plain, both = Speed(support, 60) / plain;
        output.WriteLine($"{plain}: passive {node}, support {gem}, both {both}");
        Assert.InRange(node, 1.6 * 0.95, 1.6 * 1.05);
        Assert.InRange(gem, (1 + increase / 100.0) * more * 0.95, (1 + increase / 100.0) * more * 1.05);
        Assert.InRange(both, (1.6 + increase / 100.0) * more * 0.95, (1.6 + increase / 100.0) * more * 1.05);
    }

    [Theory]
    [InlineData("Mace Strike", "Rapid Attacks I", "attack_speed_+%")]
    [InlineData("Essence Drain", "Rapid Casting I", "base_cast_speed_+%")]
    public void A_passive_and_a_support_quicken_a_use_once_each(string skill, string support, string stat)
    {
        if (!HitSupports) return;
        int increase = GemNamed(support).Effect.Sets!.Sum(set => set.Stats.GetValueOrDefault(stat));
        double Seconds(string? with, int passive)
        {
            var s = Armed(skill, with);
            if (passive != 0) s.BonusPlayerStats[stat] = passive;
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            return s.LastPlayerAction is { } a && a.SkillId == First ? a.Seconds : double.NaN;
        }
        double plain = Seconds(null, 0), node = plain / Seconds(null, 40), gem = plain / Seconds(support, 0), both = plain / Seconds(support, 40);
        output.WriteLine($"{plain}: passive {node}, support {gem} ({increase}), both {both}");
        Assert.Equal(1.4, node, 2);
        Assert.Equal(1 + increase / 100.0, gem, 2);
        Assert.Equal(1.4 + increase / 100.0, both, 2);
    }

    // The poisons on the monster half a second after the last of some hits: damage a second and how long they last.
    static (double PerSecond, double Lasts) Poisoned(string? support, int hits = 1, int longer = 0)
    {
        var s = Armed("Mace Strike", support);
        if (longer > 0) s.BonusPlayerStats["base_poison_duration_+%"] = longer;
        s.BonusPlayerStats["base_chance_to_poison_on_hit_%"] = 100;
        (double PerSecond, double Until)[] Now(double t) => [.. ((System.Collections.IEnumerable)Hidden(s, "_spellDots")!).Cast<object>()
            .Where(d => ((string)Of(d, "Key")).StartsWith("poison") && (double)Of(d, "Until") > t).Select(d => ((double)Of(d, "PerSecond"), (double)Of(d, "Until")))];
        double until = 0, at = 0.5, hit = 0;
        for (int n = 0; n < hits; n++)
        {
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), at);
            s.Handle(Release, at + 0.02);
            for (double t = at + 0.03; t < at + 2; t += Frame)
            {
                s.Tick(t);
                if (Now(t).Select(p => p.Until).DefaultIfEmpty(0).Max() is var last && last > until + 0.01) { (until, hit) = (last, t); break; }
            }
            at = hit + 0.5;
        }
        return (Now(hit).Sum(p => p.PerSecond), until - hit);

        static object Of(object o, string name) => o.GetType().GetProperty(name)?.GetValue(o) ?? o.GetType().GetField(name)!.GetValue(o)!;
    }

    [Theory]
    [InlineData("Swift Affliction I", 0.8)]
    [InlineData("Swift Affliction II", 0.9)]
    public void Swift_Affliction_makes_a_poison_stronger_and_shorter(string support, double lasts)
    {
        if (!HitSupports) return;
        var plain = Poisoned(null);
        var swift = Poisoned(support);
        Assert.True(plain.PerSecond > 1, $"{plain}");
        Assert.Equal(1.3, swift.PerSecond / plain.PerSecond, 2);
        Assert.InRange(swift.Lasts / plain.Lasts, lasts - 0.03, lasts + 0.03);
        SupportProof.Of(support, "support_swift_affliction_damaging_ailment_effect_+%_final");
    }

    [Fact]
    public void Escalating_Poison_lets_two_poisons_act()
    {
        if (!HitSupports) return;
        double one = Poisoned(null).PerSecond, still = Poisoned(null, 2).PerSecond, two = Poisoned("Escalating Poison", 2).PerSecond;
        Assert.InRange(still / one, 0.98, 1.02);
        Assert.InRange(two / one, 1.96, 2.04);
        // Not three, all of them still there.
        var (first, three) = (Poisoned("Escalating Poison", 1, 400), Poisoned("Escalating Poison", 3, 400));
        Assert.True(first.Lasts > 5, $"{first}");
        Assert.InRange(three.PerSecond / one, 1.96, 2.04);
        SupportProof.Of("Escalating Poison", "number_of_additional_poison_stacks");
    }

    [Theory]
    [InlineData("Life Leech I", "_playerLife", 0.12, "base_life_leech_from_physical_attack_damage_permyriad")]
    [InlineData("Life Leech II", "_playerLife", 0.16, "base_life_leech_from_physical_attack_damage_permyriad")]
    [InlineData("Life Leech III", "_playerLife", 0.16, "base_life_leech_from_physical_attack_damage_permyriad")]
    [InlineData("Mana Leech", "_playerMana", 0.08, "base_mana_leech_from_physical_attack_damage_permyriad")]
    public void A_leech_support_returns_its_share_of_the_physical_damage(string support, string pool, double share, string stat)
    {
        if (!HitSupports) return;
        (double Gained, double Dealt) Fight(string? with)
        {
            var s = Armed("Mace Strike", with, gemLevel: 1);
            WornStats.Set(s, pool, 1);
            double dealt = Hit(s, 0.5);
            To(s, 4, 6);
            return ((int)Hidden(s, pool)!, dealt);
        }
        var plain = Fight(null);
        var leech = Fight(support);
        output.WriteLine($"{plain} {leech}");
        Assert.Equal(plain.Dealt, leech.Dealt);
        Assert.InRange((leech.Gained - plain.Gained) / leech.Dealt, share - 0.02, share + 0.02);
        SupportProof.Of(support, stat);
    }

    [Fact]
    public void Electrocute_builds_up_with_the_lightning_damage()
    {
        if (!HitSupports) return;
        double Bar(string? support, string skill)
        {
            var s = Equipped(skill, support, []);
            s.StunBar = true;
            Hit(s, 0.5);
            return s.MonsterBars(0).Electrocute;
        }
        Assert.Equal(0, Bar(null, "Arc"));
        Assert.True(Bar("Electrocute", "Arc") > 0);
        Assert.Equal(0, Bar("Electrocute", "Ice Nova"));
        SupportProof.Of("Electrocute", "base_lightning_damage_can_electrocute");
    }

    [Fact]
    public void Freeze_builds_up_half_again_as_much()
    {
        if (!HitSupports) return;
        double Bar(string? support)
        {
            var s = Equipped("Frostbolt", support, []);
            s.StunBar = true;
            Hit(s, 0.5);
            return s.MonsterBars(0).Freeze;
        }
        double plain = Bar(null);
        Assert.True(plain > 0);
        Assert.InRange(Bar("Freeze") / plain, 1.47, 1.53);
        SupportProof.Of("Freeze", "support_hypothermia_hit_damage_freeze_multiplier_+%_final");
    }

    [Fact]
    public void Amplification_makes_the_shock_stronger()
    {
        if (!HitSupports) return;
        double Shock(string? support)
        {
            var s = Armed("Arc", support, share: 0);
            double hit = Strike(s, 0.5, 3, _ => s.MonsterLife(0) < Many);
            return s.MonsterShockFactor(0, hit) - 1;
        }
        double plain = Shock(null);
        Assert.InRange(plain, 0.19, 0.31);
        // Arc has 50 % of its own, and the client adds both in one sum (virtual_shock_effect_+%, 0x142788840).
        Assert.Equal(1.8 / 1.5, Shock("Amplification") / plain, 2);
        SupportProof.Of("Amplification", "shock_effect_+%");
    }

    [Theory]
    [InlineData("Ice Nova")]
    [InlineData("Ice Shot")]
    public void Elemental_Penetration_takes_thirty_off_the_resistance(string skill)
    {
        if (!HitSupports) return;
        double Fight(string? support, int resistance) => Hit(Equipped(skill, support, [], Still(205, 200, Many) with
        {
            Rolled = new(MonsterRarity.Normal, [], [], new Dictionary<string, int> { ["base_resist_all_elements_%"] = resistance }),
        }), 0.5);
        double none = Fight(null, 0);
        Assert.InRange(Fight(null, 30) / none, 0.65, 0.95);
        Assert.Equal(1, Fight("Elemental Penetration", 30) / none, 2);
        Assert.Equal(1, Fight("Elemental Penetration", 10) / none, 2);      // not under 0
        Assert.Equal(Fight(null, 20) / none, Fight("Elemental Penetration", 50) / none, 2);
        SupportProof.Of("Elemental Penetration", "base_penetrate_elemental_resistances_%");
    }

    [Fact]
    public void Perpetual_Charge_keeps_a_charge_that_still_counts()
    {
        if (!HitSupports) return;
        (int Left, int Repeats) Fight(string? support, double roll)
        {
            var s = Equipped("Barrage", support, []);
            s.ChargeRandom = new At(roll);
            s.GainCharges(ChargeTypePoe2.Frenzy, 2, 0.45);
            s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 1.5);
            return (s.Charges(ChargeTypePoe2.Frenzy, 1.5), s.ReadiedAttackRepeats(1.5));
        }
        var plain = Fight(null, 0.1);
        Assert.Equal(0, plain.Left);
        Assert.True(plain.Repeats > 0);
        Assert.Equal((2, plain.Repeats), Fight("Perpetual Charge", 0.24));
        Assert.Equal((0, plain.Repeats), Fight("Perpetual Charge", 0.26));
        SupportProof.Of("Perpetual Charge", "charge_skip_consume_chance_%");
    }

    // The same from what the player wears, with the support's in one sum (0x142826ab0).
    [Fact]
    public void The_players_chance_keeps_a_charge_too()
    {
        if (!HitSupports) return;
        (int Left, int Repeats) Fight(string? support, int chance, double roll)
        {
            var s = Equipped("Barrage", support, []);
            if (chance > 0) s.BonusPlayerStats["charge_skip_consume_chance_%"] = chance;
            s.ChargeRandom = new At(roll);
            s.GainCharges(ChargeTypePoe2.Frenzy, 2, 0.45);
            s.Handle(PresetWorldPoe2.UseAt(First, 5, 0), 0.5);
            s.Handle(Release, 0.52);
            To(s, 0.53, 1.5);
            return (s.Charges(ChargeTypePoe2.Frenzy, 1.5), s.ReadiedAttackRepeats(1.5));
        }
        int repeats = Fight(null, 0, 0.1).Repeats;
        Assert.True(repeats > 0);
        Assert.Equal((2, repeats), Fight(null, 20, 0.19));
        Assert.Equal((0, repeats), Fight(null, 20, 0.21));
        Assert.Equal((2, repeats), Fight("Perpetual Charge", 20, 0.44));      // its 25 % and the player's 20 %
        Assert.Equal((0, repeats), Fight("Perpetual Charge", 20, 0.46));
    }

    [Fact]
    public void Abiding_Hex_lengthens_the_curse_for_a_power_charge()
    {
        if (!HitSupports) return;
        double Lasts(string? support, int charges, out int left)
        {
            var s = Charged("Enfeeble", support, ChargeTypePoe2.Power, charges);
            s.Handle(PresetWorldPoe2.UseOn(First, s.MonsterId(0), 205, 200), 0.5);
            s.Handle(Release, 0.52);
            double from = double.NaN, until = double.NaN;
            for (double t = 0.53; t < 60; t += Frame)
            {
                s.Tick(t);
                bool cursed = s.MonsterDamageMore(0, t) < 0.999;
                if (cursed && double.IsNaN(from)) from = t;
                if (cursed) until = t;
            }
            left = s.Charges(ChargeTypePoe2.Power, 2);
            return until - from;
        }
        double plain = Lasts(null, 1, out int kept);
        Assert.Equal(1, kept);
        Assert.InRange(Lasts("Abiding Hex", 0, out _) / plain, 0.98, 1.02);
        Assert.InRange(Lasts("Abiding Hex", 1, out int left) / plain, 1.77, 1.83);
        Assert.Equal(0, left);
        SupportProof.Of("Abiding Hex", "support_consume_power_charge_to_gain_curse_duration_+%_final");
    }

    [Fact]
    public void Break_Endurance_gives_a_charge_for_a_full_break()
    {
        if (!HitSupports) return;
        int Charges(string? support, double roll)
        {
            var s = Armed("Armour Breaker", support, armour: 10);
            s.ChargeRandom = new At(roll);
            Strike(s, 0.5, 2.5, _ => s.MonsterLife(0) < Many);
            Assert.Equal(0, s.MonsterArmour(0, 2));
            return s.Charges(ChargeTypePoe2.Endurance, 2.5);
        }
        Assert.Equal(0, Charges(null, 0));
        Assert.Equal(1, Charges("Break Endurance", 0.09));
        Assert.Equal(0, Charges("Break Endurance", 0.11));
        SupportProof.Of("Break Endurance", "surpassing_chance_%_to_gain_endurance_charge_per_monster_power_on_full_armour_break");
    }

    [Theory]
    [InlineData("Life Drain", "_playerLife", "_maximumLife", "recover_%_maximum_life_on_cull")]
    [InlineData("Soul Drain", "_playerMana", "_maximumMana", "recover_%_maximum_mana_on_cull")]
    public void A_drain_recovers_its_pool_when_its_skill_culls(string support, string pool, string maximum, string stat)
    {
        if (!HitSupports) return;
        (double Early, double Whole) Gained(bool drain, int left)
        {
            var gem = GemNamed("Mace Strike");
            List<SavedGem> gems = [new(gem.Hash, 1, 0), new(GemNamed("Culling Strike I").Hash, 1, 0, 0)];
            if (drain) gems.Add(new(GemNamed(support).Hash, 1, 0, 1));
            var s = PresetWorldPoe2.Bare(PresetWorldPoe2.Gems, ClassOf(gem), gems, [Still(205, 200, Many, MonsterRarity.Rare)], new Middle());
            s.CombatRules = true;
            s.CombatRandom = new Middle(0.999);
            s.Arrange("wear", 0.01, HeldFor(gem)!);
            To(s, 0.02, 0.5);
            s.LeaveMonsterLife(0, left);
            double hit = Strike(s, 0.5, 3, _ => s.MonsterLife(0) < left);
            WornStats.Set(s, pool, 1);   // after the levels the kill gives, which fill it
            int from = (int)Hidden(s, pool)!, most = (int)Hidden(s, maximum)!;
            To(s, hit + 0.01, hit + 2);
            double early = ((int)Hidden(s, pool)! - from) / (double)most;
            To(s, hit + 2, hit + 6);
            return (early, ((int)Hidden(s, pool)! - from) / (double)most);
        }
        int low = Many / 100;
        var plain = Gained(false, low);
        var drained = Gained(true, low);
        Assert.True(drained.Whole > 0 || plain.Whole > 0, $"{plain} {drained}");
        Assert.InRange(drained.Whole - plain.Whole, 0.11, 0.13);
        Assert.InRange(drained.Early - plain.Early, 0.05, 0.07);
        Assert.InRange(Gained(true, Many / 2).Whole - plain.Whole, -0.01, 0.01);   // too much life left to cull
        SupportProof.Of(support, stat);
    }

    [Fact]
    public void Controlled_Destruction_never_scores_a_critical_hit()
    {
        if (!HitSupports) return;
        (double Hit, bool Critical) Cast(string? support, double roll)
        {
            var s = Equipped("Ice Nova", support, []);
            s.OffenceCalc = true;
            s.CombatRandom = new Middle(roll);
            return (Hit(s, 0.5), s.LastSpellCritical);
        }
        Assert.True(Cast(null, 0).Critical);
        Assert.False(Cast("Controlled Destruction", 0).Critical);
        Assert.Equal(1.3, Cast("Controlled Destruction", 0).Hit / Cast(null, 0.999).Hit, 2);
        SupportProof.Of("Controlled Destruction", "global_cannot_crit", "support_controlled_destruction_spell_damage_+%_final");
    }
}
