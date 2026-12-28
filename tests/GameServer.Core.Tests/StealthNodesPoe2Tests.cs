using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>The passive nodes on losing Stealth, Ambushing hits, Darkness spent and Shades (InstanceSessionPoe2.StealthNodes.cs).</summary>
public class StealthNodesPoe2Tests
{
    const string Shades = "ShadowAssaultPlayer", Tool = "Metadata/Items/Weapons/TwoHandWeapons/Traps/FourTrap1";
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    static readonly (string, int) NoCrit = ("critical_strike_chance_+%", -1000);

    static Bench.Scene Of(double? roll, IReadOnlyList<Bench.Target> targets, params (string Stat, int Value)[] stats) =>
        new("made", stats.ToDictionary(s => s.Stat, s => s.Value), Targets: targets, Roll: roll);

    static uint Skill => InstanceGemsPoe2.GemSkillId(0);

    static void Shade(InstanceSessionPoe2 s, double t, int x = 210, int y = 200) => s.CreateShade(Skill, (x, y), t).Count();

    // ---- traps triggered by breaking Stealth ----

    static readonly Bench.Target[] Around = [new(222, 200), new(200, 222), new(178, 200)];

    // What three traps, thrown in this order at three enemies from Stealth, do once Stealth ends (or without it): the life each took, its
    // stun's share and its chill. No cooldown recovers in Stealth, and the Freezing Trap has two uses: the player gives one more.
    static (double[] Lost, double[] Stun, double[] Slow) Traps(string gem, Random? luck, params (string Stat, int Value)[] stats) => Freed(gem, luck, 1.5, stats);

    static (double[] Lost, double[] Stun, double[] Slow) Freed(string gem, Random? luck, double seconds, params (string Stat, int Value)[] stats)
    {
        var (s, t) = Bench.Enter(Of(0.5, Around, [NoCrit, ("stealth_undetectable", 1), ("attack_minimum_added_physical_damage", 600), ("attack_maximum_added_physical_damage", 1400), ("added_cooldown_count_if_not_instant", 1), .. stats]) with { Weapon = Tool, Class = Accounts.CharacterClass.Ranger }, null, gem);
        t = Bench.Play(s, t, t + 0.1);
        s.EnterStealth(t).Count();
        foreach (var (x, y) in new[] { (22, 0), (0, 22), (-22, 0) })
        {
            s.SetPools(mana: s.Sheet.MaximumMana);
            s.Handle(PresetWorldPoe2.UseAt(Skill, x, y), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
            t = Bench.Play(s, t, t + 2);
        }
        Assert.True(s.Traps.Count == 3, $"{gem}: traps at {string.Join(" ", s.Traps)}, next use at {s.CooldownEnds(Skill)} of {t}");
        Assert.True(s.InStealth);
        s.LuckRandom = luck;
        s.BreakStealth(t).Count();
        t = Bench.Play(s, t, t + seconds);
        Assert.Empty(s.Traps);
        double Lost(int i) => 100_000_000 - s.MonsterLife(i);
        return ([Lost(0), Lost(1), Lost(2)], [s.MonsterStunShare(0), s.MonsterStunShare(1), s.MonsterStunShare(2)],
            [s.MonsterChillSlow(0, t), s.MonsterChillSlow(1, t), s.MonsterChillSlow(2, t)]);
    }

    [Fact]
    public void The_first_trap_deals_more_the_second_immobilises_more_and_the_third_chills_more()
    {
        if (!Ready) return;
        (string, int)[] node = [("first_trap_triggered_by_breaking_stealth_damage_+%", 40), ("second_trap_triggered_by_breaking_stealth_immobilisation_buildup_+%", 60),
            ("third_trap_triggered_by_breaking_stealth_non_damaging_ailment_effect_+%", 30)];
        var (plain, with) = (Traps("ShrapnelTrapThrowPlayer", null), Traps("ShrapnelTrapThrowPlayer", null, node));
        Assert.All(plain.Lost, l => Assert.True(l > 0));
        Assert.All(plain.Stun, l => Assert.True(l > 0));
        Assert.Equal(1.4, with.Lost[0] / plain.Lost[0], 0.01);
        Assert.Equal(1, with.Lost[1] / plain.Lost[1], 0.001);
        Assert.Equal(1, with.Lost[2] / plain.Lost[2], 0.001);
        Assert.Equal(1.6, with.Stun[1] / plain.Stun[1], 0.01);
        Assert.Equal(1, with.Stun[2] / plain.Stun[2], 0.001);
        // A hit that chills by a little more than the least a chill has, so that 30 % more is still under the most.
        double[] Slow(double cold, params (string, int)[] more) =>
            Traps("FreezingTrapThrowPlayer", null, [("attack_minimum_added_cold_damage", (int)cold), ("attack_maximum_added_cold_damage", (int)cold), .. more]).Slow;
        double low = 1, high = 10_000_000;
        while (high / low > 1.05) if (Slow(Math.Sqrt(low * high)).Min() < 0.31) low = Math.Sqrt(low * high); else high = Math.Sqrt(low * high);
        var (cold, colder) = (Slow(high), Slow(high, node));
        Assert.All(cold, l => Assert.InRange(l, 0.31, 0.38));
        Assert.Equal(1.3, colder[2] / cold[2], 0.01);
        Assert.Equal(1, colder[1] / cold[1], 0.001);
    }

    // A surpassing chance: every whole hundred is a sure one more. The player's own chance is in the same sum.
    [Theory]
    [InlineData("first", 0)]
    [InlineData("second", 1)]
    [InlineData("third", 2)]
    public void A_freed_trap_rearms_by_its_chance(string which, int index)
    {
        if (!Ready) return;
        double[] Lost(int own, int chance) => Freed("ShrapnelTrapThrowPlayer", null, 14, ("hazard_rearm_surpassing_%_chance", own),
            ($"{which}_trap_triggered_by_breaking_stealth_surpassing_rearm_chance_+%", chance)).Lost;
        var once = Lost(0, 0);
        foreach (var (own, chance, times) in new[] { (0, 100, 2), (0, 200, 3), (100, 0, 2), (100, 100, 3), (60, 40, 2) })
        {
            var lost = Lost(own, chance);
            Assert.InRange(lost[index] / once[index], times - 0.1, times + 0.1);
            if (own % 100 == 0) foreach (int other in Enumerable.Range(0, 3).Where(k => k != index)) Assert.InRange(lost[other] / once[other], 0.9 + own / 100, 1.1 + own / 100);
        }
    }

    [Theory]
    [InlineData("first", 0)]
    [InlineData("second", 1)]
    [InlineData("third", 2)]
    public void A_freed_traps_damage_is_lucky_by_its_chance(string which, int index)
    {
        if (!Ready) return;
        // The second roll of a hit is higher than the first: a Lucky hit deals the second.
        double Hit(bool rising, int chance) =>
            Traps("ShrapnelTrapThrowPlayer", rising ? new Highest() : null, ($"{which}_trap_triggered_by_breaking_stealth_lucky_damage_chance_+%", chance)).Lost[index];
        double plain = Hit(false, 0);
        Assert.True(plain > 0);
        Assert.Equal(plain, Hit(true, 0));
        Assert.True(Hit(true, 100) > plain * 1.05);
        Assert.Equal(plain, Hit(true, 50));       // the chance's roll is 50 of 100: not under 50
        Assert.True(Hit(true, 51) > plain * 1.05);
    }

    sealed class Highest() : GameServer.TestSupport.SteadyRandom
    {
        public override int Next(int a, int b) => b - 1;
        public override int Next(int b) => b / 2;
    }

    // ---- remnants ----

    [Fact]
    public void All_remnants_in_the_presence_are_collected_when_Stealth_breaks()
    {
        if (!Ready) return;
        int Got(int value, int far)
        {
            var (s, t) = Bench.Enter(Of(null, [new(400, 400)], ("collect_all_remnants_in_presence_when_losing_stealth", value)));
            t = Bench.Play(s, t, t + 0.1);
            s.EnterStealth(t).Count();
            s.LeaveInfusion(InfusionPoe2.Cold, (200, 200 + far), 0, t);
            t = Bench.Play(s, t, t + 0.1);
            Assert.Equal(0, s.Infusions(InfusionPoe2.Cold));
            s.BreakStealth(t).Count();
            Assert.Equal(value != 0 && far < 40 ? 0 : 1, s.Remnants.Count);
            return s.Infusions(InfusionPoe2.Cold);
        }
        Assert.Equal(1, Got(1, 25));
        Assert.Equal(0, Got(0, 25));
        Assert.Equal(0, Got(1, 150));
    }

    // ---- Blind by Darkness ----

    [Theory]
    [InlineData(1, 10, 10)]
    [InlineData(2, 10, 20)]
    [InlineData(1, 30, 30)]
    [InlineData(2, 25, 30)]
    public void Blind_is_stronger_for_Darkness_spent_in_the_past_eight_seconds(int each, int spent, int percent)
    {
        if (!Ready) return;
        double Radius(int value, double wait)
        {
            var (s, t) = Bench.Enter(Of(null, [new(210, 200)], ("blind_effect_+%_per_darkness_spent_in_the_past_8_seconds_up_to_30%", value), ("base_darkness_regeneration_per_minute", 1)));
            t = Bench.Play(s, t, t + 0.1);
            s.GainDarkness(30, t).Count();
            Assert.Equal(spent, s.SpendDarkness(spent, t, []));
            t = Bench.Play(s, t, t + wait);
            s.BlindMonster(0, t).Count();
            return s.DetectionRadiusOf(0, t);
        }
        double plain = Radius(0, 1);
        Assert.Equal(InstanceSessionPoe2.BlindedDetectionRadius, plain, 0.01);
        Assert.Equal(plain * (100 - percent) / 100, Radius(each, 1), 0.01);
        Assert.Equal(plain * (100 - percent) / 100, Radius(each, 7.8), 0.01);
        Assert.Equal(plain, Radius(each, 8.1), 0.01);
    }

    // ---- Shades ----

    [Fact]
    public void A_share_of_the_damage_Shades_take_is_recouped_as_life()
    {
        if (!Ready) return;
        (int Lost, double Left) Hit(int percent)
        {
            var (s, t) = Bench.Enter(Of(0.5, [], ("recoup_%_of_damage_taken_by_your_shades_as_life", percent), ("shade_maximum_life_+%", 100_000), ("evasion_rating_+%", -100), ("stealth_undetectable", 1)) with { Foe = new(100) }, null, Shades);
            t = Bench.Play(s, t, t + 0.05);
            s.EnterStealth(t).Count();      // the foe sees the Shade only
            Shade(s, t, 193);
            int life = s.Shades(t)[0].Life, now = life;
            for (double end = t + 5; t < end && now == life;) { t = Bench.Play(s, t, t + 1 / 30.0); now = s.Shades(t)[0].Life; }
            return (life - now, s.RecoupLeft);
        }
        var (lost, left) = Hit(25);
        Assert.True(lost > 0);
        Assert.Equal(lost * 0.25, left, lost * 0.25 / 100);
        Assert.Equal(0, Hit(0).Left);
    }

    // Sorrowshroud, "Shades cannot be damaged by enemies while you have no Equipped Helmet".
    [Fact]
    public void Shades_cannot_be_damaged_while_no_helmet_is_worn()
    {
        if (!Ready || !ItemWorldPoe2.Ready) return;
        int Lost(int value, bool helmet)
        {
            var (s, t) = Bench.Enter(Of(0.5, [], ("shades_cannot_be_damaged_by_enemies_while_no_helmet", value), ("shade_maximum_life_+%", 100_000), ("stealth_undetectable", 1)) with { Foe = new(100) }, null, Shades);
            if (helmet) s.Arrange("wear", t, ItemWorldPoe2.Plain("Helmet").Id);
            Assert.Equal(helmet, s.SavedItems.Any(i => i.TypeHash == ItemWorldPoe2.Plain("Helmet").Hash && i.InventoryId == InstanceInventoriesPoe2.InventoryId(Poe2Equipment.HelmRow)));
            t = Bench.Play(s, t, t + 0.05);
            s.EnterStealth(t).Count();
            Shade(s, t, 193);
            int life = s.Shades(t)[0].Life;
            t = Bench.Play(s, t, t + 5);
            return life - s.Shades(t)[0].Life;
        }
        Assert.Equal(0, Lost(1, false));
        Assert.True(Lost(0, false) > 0 && Lost(1, true) > 0);
    }

    // Fidelio, "Surprise enemies in your Presence when you break Stealth"; the debuff by KeywordPopups Surprised.
    [Fact]
    public void Enemies_in_the_presence_are_surprised_when_Stealth_ends()
    {
        if (!Ready) return;
        (InstanceSessionPoe2 S, double At) Broken(int value)
        {
            var (s, t) = Bench.Enter(Of(0.5, [new(205, 200), new(330, 200)], ("surprise_enemies_in_presence_when_you_lose_stealth", value)) with { Weapon = Bench.BaseOf(5) });
            t = Bench.Play(s, t, t + 0.05);
            s.EnterStealth(t).Count();
            s.BreakStealth(t).Count();
            return (s, t);
        }
        bool Surprised(InstanceSessionPoe2 s, int i, double at) => s.HasBuff(s.MonsterId(i), "surprised", at);
        double Roll(InstanceSessionPoe2 s, int i, double at)
        {
            s.CombatRandom = new ItemWorldPoe2.Always(0.1);
            return (double)WornStats.Call(s, "LuckyCritical", 50.0, i, at)!;
        }
        var (with, t) = Broken(1);
        Assert.Equal((true, false), (Surprised(with, 0, t), Surprised(with, 1, t)));
        Assert.Equal((10.0, 50.0, 10.0, 50.0), (Roll(with, 0, t), Roll(with, 1, t), Roll(with, 0, t + 3.9), Roll(with, 0, t + 4.1)));
        // A hit ends it.
        Assert.True(ItemWorldPoe2.Attack(with, t).Damage > 0);
        Assert.Equal((false, 50.0), (Surprised(with, 0, t), Roll(with, 0, t)));
        var (without, at) = Broken(0);
        Assert.Equal((false, 50.0), (Surprised(without, 0, at), Roll(without, 0, at)));
    }

    [Fact]
    public void A_killed_Shade_gives_a_Power_Charge_by_its_chance_and_one_whose_time_is_over_none()
    {
        if (!Ready) return;
        int Charges(int percent, bool killed)
        {
            var (s, t) = Bench.Enter(Of(0.5, [], ("gain_power_charge_on_shade_death_%_chance", percent), ("stealth_undetectable", 1)) with { Foe = new(killed ? 100_000 : 0) }, null, Shades);
            t = Bench.Play(s, t, t + 0.05);
            s.EnterStealth(t).Count();      // the foe sees the Shade only
            Shade(s, t, killed ? 193 : 260);
            for (double end = t + 7; t < end && s.Shades(t).Count > 0;) t = Bench.Play(s, t, t + 1 / 30.0);
            Assert.Empty(s.Shades(t));
            return s.Charges(ChargeTypePoe2.Power, t);
        }
        Assert.Equal(1, Charges(100, true));
        Assert.Equal(0, Charges(0, true));
        Assert.Equal(0, Charges(100, false));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 3)]
    public void All_Power_Charges_are_consumed_for_as_many_more_Shades_fifteen_to_thirty_away(int charges, int shades)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Made(int value, out double t)
        {
            (var s, t) = Bench.Enter(Of(null, [new(400, 400)], ("consume_all_power_charges_to_create_an_additional_shade_per_power_charge_consumed", value)), null, Shades);
            t = Bench.Play(s, t, t + 0.05);
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Power, charges, t);
            Shade(s, t);
            return s;
        }
        var with = Made(1, out double at);
        var cells = with.Shades(at).Select(x => x.Cell).ToList();
        Assert.Equal(shades, cells.Count);
        Assert.Equal((210, 200), cells[0]);
        Assert.All(cells.Skip(1), c => Assert.InRange(Math.Sqrt(Math.Pow(c.X - 210, 2) + Math.Pow(c.Y - 200, 2)), InstanceSessionPoe2.FarShadeMinimum - 1, InstanceSessionPoe2.FarShadeMaximum + 1));
        Assert.Equal(0, with.Charges(ChargeTypePoe2.Power, at));
        var without = Made(0, out at);
        Assert.Single(without.Shades(at));
        Assert.Equal(charges, without.Charges(ChargeTypePoe2.Power, at));
    }

    [Fact]
    public void Enemies_within_two_metres_of_a_Shade_are_Haunted_while_it_stands()
    {
        if (!Ready) return;
        (bool Near, bool Far, bool After) Haunted(int value)
        {
            var (s, t) = Bench.Enter(Of(null, [new(250, 200), new(300, 200)], ("enemies_in_2m_of_your_shades_are_haunted", value)), null, Shades);
            t = Bench.Play(s, t, t + 0.05);
            Shade(s, t, 260);
            t = Bench.Play(s, t, t + 0.1);
            var (near, far) = (s.MonsterHaunted(0, t), s.MonsterHaunted(1, t));
            t = Bench.Play(s, t, t + 6.5);
            return (near, far, s.MonsterHaunted(0, t));
        }
        Assert.Equal((true, false, false), Haunted(1));
        Assert.Equal((false, false, false), Haunted(0));
    }

    // All of a Spectral Shade's physical damage is chaos: armour that takes most of the plain one's leaves it whole.
    [Fact]
    public void A_Spectral_Shades_physical_damage_is_all_chaos()
    {
        if (!Ready) return;
        double Demon(int spectral, int armour)
        {
            const string Nightmare = "NightmarePlayer";
            var (s, t) = Bench.Enter(Of(0.5, [new(210, 200, Armour: armour)], NoCrit, ("your_shades_are_spectral", spectral)) with { Weapon = Bench.BaseOf(Bench.GemOf(Nightmare).Weapons![0]) }, null, Nightmare);
            t = Bench.Play(s, t, t + 0.4);
            s.FillGlory(t);
            s.Handle(PresetWorldPoe2.UseAt(Skill, 10, 0), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
            Bench.Play(s, t, t + 8);
            return 100_000_000 - s.MonsterLife(0);
        }
        double plain = Demon(0, 0);
        Assert.True(plain > 0);
        Assert.Equal(1, Demon(1, 0) / plain, 0.01);
        Assert.True(Demon(0, 50_000) < plain / 2);
        Assert.Equal(1, Demon(1, 50_000) / plain, 0.01);
    }

    // ---- Withered from an ambush ----

    [Theory]
    [InlineData("Dagger", true, 1)]
    [InlineData("Dagger", false, 0)]
    [InlineData("Sword", true, 0)]
    public void Ambushing_with_a_dagger_withers_for_four_seconds(string weapon, bool hidden, int count)
    {
        if (!Ready) return;
        string held = PresetWorldPoe2.Items.Values.First(i => i.ClassName == (weapon == "Dagger" ? "Dagger" : "One Hand Sword") && Poe2Items.IsGearBase(i)).Id;
        (int Now, int Later) Stacks(int percent)
        {
            var (s, t) = Bench.Enter(Of(0.5, [new(205, 200)], NoCrit, ("withered_on_hit_%_chance_with_ambushing_dagger_skills", percent), ("base_skill_always_hit", 1)) with { Weapon = held });
            t = Bench.Play(s, t, t + 0.1);
            if (hidden) s.EnterStealth(t).Count();
            int life = s.MonsterLife(0);
            var c = s.MonsterCell(0, t);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), c.X, c.Y), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
            for (double end = t + 4; t < end && s.MonsterLife(0) == life;) t = Bench.Play(s, t, t + 1 / 30.0);
            Assert.True(s.MonsterLife(0) < life);
            int now = s.MonsterWithered(0, t);
            Assert.Equal(now, s.MonsterWithered(0, t + 3.8));
            return (now, s.MonsterWithered(0, t + 4.1));
        }
        Assert.Equal((count, 0), Stacks(100));
        Assert.Equal((0, 0), Stacks(0));
    }
}
