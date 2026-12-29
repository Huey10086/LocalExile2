using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.UniqueArmourHitsPoe2Tests;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;
using Hits = GameServer.Core.Tests.ItemStatUniqueHitsPoe2Tests;

namespace GameServer.Core.Tests;

/// <summary>What unique helmets, body armours, gloves and boots change of charges, Rage, kills, the pools and their recovery, and of
/// the enemies in the Presence (InstanceSessionPoe2.UniqueArmour.cs), each with its stat and without it. The amounts are the texts' or
/// the client's calculators' (scripts/re/poe2/client_calc.py).</summary>
public class UniqueArmourRulesPoe2Tests
{
    // ---- Charges, Rage and kills ------------------------------------------------------------------------------------

    [Fact]
    public void Maximum_power_charges_shock_and_are_lost()
    {
        if (Off) return;
        (int Charges, double Shock, double Later) Of(int gained, params (string, int)[] stats)
        {
            var s = Arena(stats: stats);
            for (int i = 0; i < gained; i++) s.GainCharges(ChargeTypePoe2.Power, 1, 1);
            return (Charges(s, ChargeTypePoe2.Power, 1.01), Math.Round(s.PlayerShock(4.9), 4), s.PlayerShock(5.1));
        }
        (string, int) lose = ("lose_all_power_charges_on_reaching_maximum_power_charges", 1), shock = ("shocked_for_4_seconds_on_reaching_maximum_power_charges", 1);
        Assert.Equal((3, 0, 0), Of(3));
        Assert.Equal((2, 0, 0), Of(2, lose, shock));
        Assert.Equal((0, 0, 0), Of(3, lose));
        Assert.Equal((3, 0.2, 0), Of(3, shock));
        Assert.Equal((1, 0.2, 0), Of(4, lose, shock));
    }

    [Fact]
    public void Hits_and_critical_hits_give_power_charges_by_their_chance()
    {
        if (Off) return;
        int Gained(string scene, string? gem, string stat, int value) => Bench.Strike(Hits.Scene(scene, ("critical_strike_chance_+%", scene == "always critical" ? 1_000_000 : -100)), Stats((stat, value)), gem) is var use
            ? Charges(use.Session, ChargeTypePoe2.Power, use.At) : -1;
        const string Any = "add_power_charge_on_skill_hit_%", Critical = "add_power_charge_on_critical_strike_%";
        // The fireball hits with its bolt and with its explosion.
        Assert.Equal((1, 2, 0), (Gained("with a mace", null, Any, 100), Gained("plain", "FireballPlayer", Any, 100), Gained("with a mace", null, Any, 0)));
        Assert.Equal((0, 1), (Gained("with a mace", null, Critical, 100), Gained("always critical", null, Critical, 100)));
        // The chance itself.
        int Rolled(string stat, double roll, int value, bool critical)
        {
            var s = Arena(stats: (stat, value));
            s.ChargeRandom = new ItemWorldPoe2.Always(roll);
            WornStats.Call(s, "GainsOnHit", critical, true, 0u, 1.0);
            return Charges(s, ChargeTypePoe2.Power, 1);
        }
        Assert.Equal((1, 0), (Rolled(Any, 0.195, 20, false), Rolled(Any, 0.205, 20, false)));
        Assert.Equal((1, 0), (Rolled(Critical, 0.245, 25, true), Rolled(Critical, 0.255, 25, true)));
    }

    [Fact]
    public void A_critical_hit_gives_Tailwind_once_a_second()
    {
        if (Off) return;
        int After(int value, bool critical, params double[] at)
        {
            var s = Arena(stats: ("gain_tailwind_on_critical_hit", value));
            foreach (double t in at) WornStats.Call(s, "GainsOnHit", critical, true, 0u, t);
            return (int)SkillsEastWorldPoe2.Field(s, "_tailwind")!;
        }
        Assert.Equal((1, 1, 2), (After(1, true, 1), After(1, true, 1, 1.9), After(1, true, 1, 2)));
        Assert.Equal((0, 0), (After(0, true, 1), After(1, false, 1)));
    }

    [Fact]
    public void Every_hit_gives_Rage()
    {
        if (Off) return;
        int Rage(string scene, string? gem, int value) => Bench.Strike(Hits.Scene(scene), Stats(("base_gain_x_rage_on_hit", value)), gem).Session.CurrentRage;
        foreach (int value in new[] { 3, 6 }) Assert.Equal((value, value), (Rage("with a mace", null, value), Rage("plain", "FireballPlayer", value)));
        Assert.Equal(0, Rage("with a mace", null, 0));
    }

    [Fact]
    public void Maximum_Rage_gives_a_charge_and_is_lost()
    {
        if (Off) return;
        const string Charge = "gain_1_random_charge_on_reaching_maximum_rage_no_more_than_once_every_X_ms";
        (int Rage, int Charges) After((string, int)[] stats, params (int Rage, double At)[] gains)
        {
            var s = Arena(stats: stats);
            foreach (var (rage, at) in gains) s.GainRageNow(rage, at);
            return (s.CurrentRage, Enum.GetValues<ChargeTypePoe2>().Sum(t => Charges(s, t, gains[^1].At)));
        }
        (string, int) lose = ("lose_all_rage_on_reaching_maximum_rage", 1), charge = (Charge, 3000);
        Assert.Equal((30, 0), After([], (30, 1)));
        Assert.Equal((29, 0), After([lose, charge], (29, 1)));
        Assert.Equal((0, 0), After([lose], (30, 1)));
        Assert.Equal((0, 1), After([lose, charge], (30, 1)));
        Assert.Equal((0, 1), After([lose, charge], (30, 1), (30, 3.9)));
        Assert.Equal((0, 2), After([lose, charge], (30, 1), (30, 4)));
    }

    [Fact]
    public void A_kill_gives_life_for_the_Rage_and_everything_twice()
    {
        if (Off) return;
        (int Life, int Charges) Killed(int rage, params (string, int)[] stats)
        {
            var s = Arena(life: 1000, stats: stats);
            if (rage > 0) s.GainRageNow(rage, 1);
            WornStats.Call(s, "KillRewards", 0, 1.0);
            return (s.PlayerLife - 1000, Charges(s, ChargeTypePoe2.Frenzy, 1));
        }
        const string Raging = "life_recovered_on_kill_per_rage", Twice = "on_kill_effects_occur_twice", Frenzy = "add_frenzy_charge_on_kill_%_chance";
        Assert.Equal(((0, 0), (10, 0), (30, 0)), (Killed(0, (Raging, 1)), Killed(10, (Raging, 1)), Killed(30, (Raging, 1))));
        Assert.Equal(((20, 0), (0, 1), (0, 2)), (Killed(10, (Raging, 1), (Twice, 1)), Killed(0, (Frenzy, 100)), Killed(0, (Frenzy, 100), (Twice, 1))));
    }

    // ---- Pools, defences and recovery -------------------------------------------------------------------------------

    static Poe2CharacterStats.Sheet SheetOf(params (string, int)[] stats) => Bench.Enter(Bench.Plain, Stats(stats)).Session.Sheet;

    [Fact]
    public void Energy_shield_comes_from_life_or_from_Strength_alone()
    {
        if (Off) return;
        var plain = SheetOf();
        Assert.Equal(0, plain.MaximumEnergyShield);
        foreach (int share in new[] { 10, 15 })
        {
            (string, int) stat = ("maximum_life_%_to_gain_as_maximum_energy_shield", share);
            Assert.Equal(plain.MaximumLife * share / 100.0, SheetOf(stat).MaximumEnergyShield, 0.51);
            Assert.Equal(plain.MaximumLife * share / 100.0, SheetOf(stat, ("maximum_life_+%", 100)).MaximumEnergyShield, 0.51);   // of the base life
            Assert.Equal(plain.MaximumLife * share / 50.0, SheetOf(stat, ("maximum_energy_shield_+%", 100)).MaximumEnergyShield, 1.01);
            Assert.Equal(plain.MaximumLife, SheetOf(stat).MaximumLife);
        }
        foreach (int share in new[] { 200, 300 })
        {
            (string, int) stat = ("unique_body_armour_maximum_energy_shield_override_is_%_of_strength", share);
            Assert.Equal(plain.Strength * share / 100, SheetOf(stat, ("base_maximum_energy_shield", 777), ("maximum_energy_shield_+%", 100)).MaximumEnergyShield);
        }
    }

    [Fact]
    public void Each_charm_gives_life()
    {
        if (Off) return;
        int Life(int charms, int value)
        {
            var charm = ItemWorldPoe2.Types.Values.First(t => t.Name == "Thawing Charm" && t.Flask is not null);
            var flask = ItemWorldPoe2.Types.Values.First(t => t.Name == "Greater Life Flask" && t.Flask is not null);
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(flask, []) with { InventoryId = 12 },
                .. Enumerable.Range(0, charms).Select(k => ItemWorldPoe2.Item(charm, []) with { InventoryId = 12, X = (byte)(2 + k) })]);
            s.BonusPlayerStats["maximum_life_+_per_charm"] = value;
            return s.Sheet.MaximumLife;
        }
        int plain = Life(2, 0);
        Assert.Equal((plain, plain + 30, plain + 60, plain + 100), (Life(0, 50), Life(1, 30), Life(2, 30), Life(2, 50)));
    }

    [Fact]
    public void Evasion_and_armour_become_each_other()
    {
        if (Off) return;
        (int Armour, int Evasion) Of(params (string, int)[] stats)
        {
            var s = Arena(stats: [("base_evasion_rating", 993), ("base_physical_damage_reduction_rating", 500), .. stats]);
            return ((int)Math.Round(s.PlayerArmour(1)), (int)Math.Round(s.PlayerEvasion(1)));
        }
        (string, int) gain = ("evasion_rating_%_to_gain_as_armour", 20), convert = ("converts_all_armour_to_evasion_rating", 1),
            armour = ("physical_damage_reduction_rating_+%", 100), evasion = ("evasion_rating_+%", 100);
        Assert.Equal((500, 1000), Of());
        Assert.Equal((700, 1000), Of(gain));
        Assert.Equal(((1400, 1000), (700, 2000)), (Of(gain, armour), Of(gain, evasion)));
        Assert.Equal((0, 1500), Of(convert));
        Assert.Equal(((0, 1500), (0, 3000)), (Of(convert, armour), Of(convert, evasion)));
    }

    [Fact]
    public void Evasion_meets_chaos_damage_and_the_energy_shield_strengthens_armour()
    {
        if (Off) return;
        int By(double armour) => (int)Math.Round(1000 * (1 - Poe2CombatRules.ArmourReduction(armour, 1000)), MidpointRounding.AwayFromZero);
        int plain = Taken(Poe2DamageType.Chaos);
        foreach (int share in new[] { 40, 50 })
        {
            (string, int) evasion = ("base_evasion_rating", 9993), stat = ("chaos_damage_reduction_%_from_evasion_rating", share);
            Assert.Equal((plain, By(100.0 * share)), (Taken(Poe2DamageType.Chaos, evasion), Taken(Poe2DamageType.Chaos, evasion, stat)));
            Assert.Equal(Taken(Poe2DamageType.Fire, evasion), Taken(Poe2DamageType.Fire, evasion, stat));
        }
        int All((int Life, int Shield) hit) => hit.Life + hit.Shield;
        int At(int shield, int value) => All(Struck(Arena(shield: shield, stats: [("base_physical_damage_reduction_rating", 5000), ("armour_+%_final_vs_hits_per_1%_current_energy_shield", value)])));
        Assert.Equal((By(5000), By(5000), By(7500), By(10_000)), (At(1000, 0), At(0, 1), At(500, 1), At(1000, 1)));
    }

    [Fact]
    public void Life_and_mana_regenerate_faster()
    {
        if (Off) return;
        double Of(string probe, params (string, int)[] stats) => Bench.Probes[probe](Bench.Plain, Stats(stats));
        foreach (string probe in new[] { "life in a second", "mana in a second" })
        {
            double plain = Of(probe);
            foreach (int value in new[] { 10, 50 }) Assert.Equal(plain * (1 + value / 100.0), Of(probe, ("life_and_mana_regeneration_rate_+%", value)), 2.01);
        }
        int Rate(double since)
        {
            var s = Arena(stats: ("mana_regeneration_rate_+%_if_crit_recently", 100));
            if (since >= 0) WornStats.Set(s, "_criticalAt", 1.0);
            return s.CombatStats(1 + Math.Abs(since)).GetValueOrDefault("mana_regeneration_rate_+%");
        }
        Assert.Equal((0, 100, 100, 0), (Rate(-1), Rate(0.1), Rate(3.9), Rate(4.1)));
        double usual = Of("mana in a second"), doubled = Of("mana in a second", ("mana_regeneration_rate_+%", 100));
        Assert.Equal(usual * 2, doubled, 2.01);
    }

    [Fact]
    public void The_recharge_delay_has_another_base()
    {
        if (Off) return;
        double Delay(params (string, int)[] stats) => (double)WornStats.Call(Arena(stats: stats), "RechargeDelay", 1.0)!;
        (string, int) ten = ("energy_shield_recharge_delay_override_ms", 10_000), faster = ("energy_shield_delay_-%", 100);
        Assert.Equal((4.0, 10.0, 2.0, 5.0), (Delay(), Delay(ten), Delay(faster), Delay(ten, faster)));
    }

    [Fact]
    public void A_recharge_begun_recently_goes_on_after_a_hit()
    {
        if (Off) return;
        // The shield was last lost at 1 s, so the recharge begins at 5 s; what a second brings after a hit.
        int Gain(double hitAt, int value)
        {
            var s = Arena(shield: 10, stats: ("energy_shield_recharge_is_not_interrupted_if_recharge_begaen_recently", value));
            WornStats.Set(s, "_maximumEnergyShield", 100_000);
            s.SetPools(shield: 10, lostAt: 1);
            double t = Bench.Play(s, 1, hitAt);
            Struck(s, 1, t);
            int after = s.PlayerEnergyShield;
            Bench.Play(s, t, t + 1);
            return s.PlayerEnergyShield - after;
        }
        Assert.InRange(Gain(6, 1), 12_000, 13_000);   // 12.5 % a second
        Assert.Equal((0, 0), (Gain(6, 0), Gain(9.2, 1)));
        Assert.Equal(0, Gain(4, 1));                  // it had not begun
    }

    [Fact]
    public void Life_recharges_as_an_energy_shield_does()
    {
        if (Off) return;
        (int Early, int Later) Gain(int value)
        {
            var s = Arena(life: 5000, stats: ("base_life_recharges_like_energy_shield", value));
            Struck(s, 100);
            int from = s.PlayerLife;
            double t = Bench.Play(s, 1, 4.9);
            int early = s.PlayerLife - from;
            Bench.Play(s, t, 6);
            return (early, s.PlayerLife - from);
        }
        var (plain, with) = (Gain(0), Gain(1));
        Assert.Equal(plain.Early, with.Early);
        int maximum = (int)SkillsEastWorldPoe2.Field(Arena(), "_maximumLife")!;
        Assert.Equal(maximum * 0.125, with.Later - plain.Later, maximum * 0.006);
    }

    [Fact]
    public void Attacks_gain_lightning_damage_by_Intelligence()
    {
        if (Off) return;
        const string Low = "attack_minimum_added_lightning_damage", High = "attack_maximum_added_lightning_damage";
        (int Low, int High) Of(int intelligence, params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Bench.Plain, Stats([("additional_intelligence", intelligence), .. stats]));
            var d = s.CombatStats(t);
            return (d.GetValueOrDefault(Low), d.GetValueOrDefault(High));
        }
        int own = SheetOf().Intelligence;
        (string, int)[] both = [("minimum_added_lightning_damage_to_attacks_per_20_intelligence", 1), ("maximum_added_lightning_damage_to_attacks_per_20_intelligence", 10)];
        Assert.Equal(((5, 50), (6, 60), (0, 0)), (Of(119 - own, both), Of(120 - own, both), Of(120 - own)));
        // And they are dealt.
        double Hit(params (string, int)[] stats) => Bench.Strike(Hits.Scene("with a mace", ("critical_strike_chance_+%", -100)), Stats([("additional_intelligence", 120 - own), .. stats]), null).Hit;
        double plain = Hit();
        Assert.Equal(plain + 600 * PlainAttackPoe2.Grown, Hit(("minimum_added_lightning_damage_to_attacks_per_20_intelligence", 100), ("maximum_added_lightning_damage_to_attacks_per_20_intelligence", 100)), 1.01);
    }

    [Fact]
    public void Attacks_gain_maximum_lightning_damage_by_the_mana()
    {
        if (Off) return;
        // The least and the largest roll of a blow: the share is of the largest alone.
        double Hit(double roll, int share) => Bench.Strike(Hits.Scene("with a mace", ("critical_strike_chance_+%", -100), ("base_maximum_mana", 5000)) with
        {
            Before = (s, t) =>
            {
                s.CombatRandom = new ItemWorldPoe2.Always(roll);
                WornStats.Set(s, "_random", new ItemWorldPoe2.Always(roll));
                return t;
            },
        }, Stats(("attack_maximum_added_lightning_damage_%_of_maximum_mana", share)), null).Hit;
        int mana = SheetOf(("base_maximum_mana", 5000)).MaximumMana;
        foreach (int share in new[] { 6, 9 })
        {
            Assert.Equal(Hit(0.999999, 0) + mana * share / 100 * PlainAttackPoe2.Grown, Hit(0.999999, share), 1.01);
            Assert.Equal(Hit(0, 0), Hit(0, share), 1.01);
        }
    }

    // ---- The Presence, being surrounded, the sprint -----------------------------------------------------------------

    [Fact]
    public void Fewer_enemies_surround()
    {
        if (Off) return;
        int With(string scene, int offset) => Bench.Enter(Bench.Scenes[scene], Stats(("required_enemies_to_be_considered_surrounded_offset", offset))) is var (s, t) ? s.PlayerState("virtual_is_surrounded", t) : -1;
        Assert.Equal((0, 1, 1), (With("four enemies near", 0), With("four enemies near", -1), With("five enemies near", 0)));
        Assert.Equal((0, 1), (With("plain", -3), With("plain", -4)));   // one enemy
    }

    [Fact]
    public void The_presence_reaches_twice_as_far()
    {
        if (Off) return;
        double Reach(params (string, int)[] stats) => Arena(stats: stats).PresenceReach;
        Assert.Equal(2, Reach(("unique_double_presence_radius", 1)) / Reach(), 0.05);
        Assert.Equal(Math.Sqrt(2) * 2, Reach(("unique_double_presence_radius", 1), ("presence_area_+%", 100)) / Reach(), 0.05);
    }

    [Fact]
    public void Enemies_are_blinded_and_intimidated_while_in_the_presence()
    {
        if (Off) return;
        foreach (string stat in new[] { "enemies_in_presence_are_blinded", "enemies_in_presence_are_blinded_by_the_wendigo", "enemies_in_presence_are_intimidated", "" })
        {
            var s = Arena(stats: stat == "" ? [] : [(stat, 1)]);
            bool[] Are(double t) => [s.MonsterBlinded(0, t), s.MonsterIntimidated(0, t), s.MonsterBlinded(1, t), s.MonsterIntimidated(1, t)];
            double t = Bench.Play(s, 1, 12);   // longer than a blind of a hit's lasts
            bool[] expected = [stat.Contains("blinded"), stat.Contains("intimidated"), false, false];
            Assert.Equal(expected, Are(t));
            s.BonusPlayerStats["presence_area_+%"] = -100;   // it is outside now
            Bench.Play(s, t, t + 1);
            Assert.Equal([false, false, false, false], Are(t + 1));
        }
    }

    [Fact]
    public void Critical_Weakness_comes_every_second_in_the_presence()
    {
        if (Off) return;
        (int Near, int Far) After(double seconds, int value)
        {
            var s = Arena(stats: ("enemies_in_presence_gain_critical_weakness_every_second_for_seconds", value));
            double t = Bench.Play(s, 1, 1 + seconds);
            return ((int)s.MonsterCriticalWeakness(0, t), (int)s.MonsterCriticalWeakness(1, t));
        }
        Assert.Equal((0, 0), After(5, 0));
        var (three, six, most) = (After(3.5, 15), After(6.5, 15), After(14, 15));
        Assert.True(three is { Near: 4 or 5, Far: 0 } && six.Near - three.Near is 2 or 3 && most.Near == 10, $"{three} {six} {most}");
        // Each stays for as long as the item says.
        int Left(int value, double after)
        {
            var s = Arena(stats: ("enemies_in_presence_gain_critical_weakness_every_second_for_seconds", value));
            s.Tick(1);
            s.BonusPlayerStats.Clear();
            WornStats.Call(s, "ForgetCombatStats");
            Bench.Play(s, 1, after);
            return (int)s.MonsterCriticalWeakness(0, after);
        }
        Assert.True(Left(15, 14) > 0 && Left(15, 16.5) == 0 && Left(20, 16.5) > 0 && Left(20, 21.5) == 0);
    }

    [Fact]
    public void A_sprint_can_be_forbidden()
    {
        if (Off) return;
        bool Sprints(int value)
        {
            var s = Arena(stats: ("cannot_sprint", value));
            s.Handle(Convert.FromHexString("00630080B400000000"), 1);
            s.Handle(DodgeUse, 1.05);
            Bench.Play(s, 1.05, 3);
            return s.PlayerState("is_sprinting", 3) != 0;
        }
        Assert.Equal((true, false), (Sprints(0), Sprints(1)));
    }
}
