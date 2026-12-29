using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Stats of nodes that the server had for Stealth, Ambushing, Darkness and Shades, each measured by the amount its text says.</summary>
public class StealthStatsPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready;

    static Dictionary<string, int> Stats(params (string Stat, int Value)[] stats) => stats.ToDictionary(s => s.Stat, s => s.Value);

    static double Hide(InstanceSessionPoe2 s, double t) { s.EnterStealth(t).Count(); return t; }

    static readonly Bench.Scene Far = new("far", Stats(("stealth_undetectable", 1)), Targets: [new(400, 400)]);

    [Theory]
    [InlineData("movement_speed_+%_while_in_stealth", "movement", 20, true)]
    [InlineData("mana_regeneration_+%_while_in_stealth", "mana in a second", 40, false)]
    public void An_increase_while_in_Stealth_counts_there_alone(string stat, string probe, int value, bool percent)
    {
        if (!Ready) return;
        double Of(bool hidden, int v) => Bench.Probes[probe](hidden ? Far with { Before = Hide } : Far, Stats((stat, v)));
        // The probe of the movement speed gives the increase itself, the other one an amount.
        double More(bool hidden) => percent ? 1 + (Of(hidden, value) - Of(hidden, 0)) / 100 : Of(hidden, value) / Of(hidden, 0);
        Assert.Equal(1 + value / 100.0, More(true), 0.012);
        Assert.Equal(1, More(false), 0.0001);
    }

    // The bonus of a critical hit alone, over the same hit without one.
    [Fact]
    public void An_ambush_has_a_greater_critical_damage_bonus()
    {
        if (!Ready) return;
        double Of(bool hidden, bool critical, int v) => Bench.Strike(new Bench.Scene("made", Stats(("critical_strike_chance_+%", critical ? 100_000 : -1000), ("stealth_undetectable", 1),
            ("attack_minimum_added_physical_damage", 10_000), ("attack_maximum_added_physical_damage", 10_000)), Weapon: Bench.BaseOf(5), Roll: 0.5, CriticalRoll: 0, Before: hidden ? Hide : null),
            Stats(("ambushing_skill_critical_strike_damage_+%", v)), null).Hit;
        double plain = Of(true, false, 0), critical = Of(true, true, 0);
        Assert.True(critical > plain * 1.5);
        Assert.Equal(1.4, (Of(true, true, 40) - plain) / (critical - plain), 0.01);
        Assert.Equal(1, Of(false, true, 40) / Of(false, true, 0), 0.0001);
    }

    // Stun, freeze, electrocution and pin; a thousand of each by the attack's share, as more of it would immobilise at once.
    [Fact]
    public void An_ambush_immobilises_more()
    {
        if (!Ready) return;
        double[] Of(bool hidden, int v)
        {
            var s = Bench.Strike(new Bench.Scene("made", Stats(("critical_strike_chance_+%", -1000), ("stealth_undetectable", 1), ("base_physical_damage_can_pin", 1), ("base_lightning_damage_can_electrocute", 1),
                ("attack_minimum_added_physical_damage", 320), ("attack_maximum_added_physical_damage", 320), ("attack_minimum_added_cold_damage", 320), ("attack_maximum_added_cold_damage", 320),
                ("attack_minimum_added_lightning_damage", 320), ("attack_maximum_added_lightning_damage", 320)), Weapon: Bench.BaseOf(5), Roll: 0.5, Before: hidden ? Hide : null),
                Stats(("ambushing_skill_immobilisation_buildup_+%", v)), null).Session;
            return [s.MonsterStunShare(0), s.MonsterBars(0).Freeze, s.MonsterBars(0).Electrocute, s.MonsterPinShare(0)];
        }
        var (plain, more, seen, seenMore) = (Of(true, 0), Of(true, 50), Of(false, 0), Of(false, 50));
        Assert.All(plain, x => Assert.True(x > 0, string.Join(" ", plain)));
        string all = $"stun, freeze, electrocute, pin: {string.Join(" ", plain)}; more {string.Join(" ", more)}; seen {string.Join(" ", seen)}; more {string.Join(" ", seenMore)}";
        for (int k = 0; k < plain.Length; k++)
        {
            Assert.True(Math.Abs(more[k] / plain[k] - 1.5) < 0.02, all);
            Assert.True(Math.Abs(seenMore[k] / seen[k] - 1) < 0.001, all);
        }
    }

    [Theory]
    [InlineData("damage_+%_against_enemies_on_high_alert", 30)]
    [InlineData("critical_damage_bonus_+_against_enemies_on_high_alert", 40)]
    public void An_enemy_on_High_Alert_takes_more(string stat, int value)
    {
        if (!Ready) return;
        // Stealth is entered and left again: the enemies near stay on High Alert for eight seconds.
        static double Alerted(InstanceSessionPoe2 s, double t) { s.EnterStealth(t).Count(); s.BreakStealth(t).Count(); return t; }
        double Of(bool alert, bool critical, int v) => Bench.Strike(new Bench.Scene("made", Stats(("critical_strike_chance_+%", critical ? 100_000 : -1000), ("stealth_undetectable", 1),
            ("attack_minimum_added_physical_damage", 10_000), ("attack_maximum_added_physical_damage", 10_000)), Weapon: Bench.BaseOf(5), Roll: 0.5, CriticalRoll: 0, Before: alert ? Alerted : null),
            Stats((stat, v)), null).Hit;
        bool bonus = stat.StartsWith("critical", StringComparison.Ordinal);
        double base0 = bonus ? Of(true, false, 0) : 0;
        Assert.Equal(1 + value / 100.0, (Of(true, bonus, value) - base0) / (Of(true, bonus, 0) - base0), 0.01);
        Assert.Equal(1, Of(false, bonus, value) / Of(false, bonus, 0), 0.0001);
    }

    [Fact]
    public void An_enemy_killed_on_High_Alert_gives_more_flask_charges()
    {
        if (!Ready) return;
        double Of(bool alert, int v) => Bench.Probes["flask charges from a rare kill"](new Bench.Scene("made", Stats(("stealth_undetectable", 1)), Before: alert ? Hide : null),
            Stats(("flask_charges_gained_+%_from_enemy_on_high_alert_killed", v)));
        double plain = Of(true, 0);
        Assert.True(plain > 0);
        Assert.Equal(plain * 1.3, Of(true, 30), 1.0);
        Assert.Equal(plain * 2, Of(true, 100), 1.0);
        Assert.Equal(plain, Of(false, 100), 0.0001);
    }

    [Fact]
    public void Entering_Stealth_holds_the_shields_recharge_back_a_second_longer()
    {
        if (!Ready) return;
        double Of(int ms)
        {
            var (s, t) = Bench.Enter(Far with { Stats = Stats(("stealth_undetectable", 1), ("base_maximum_energy_shield", 100_000), ("base_maximum_life", 1000), ("energy_shield_recharge_current_delay_+ms_on_entering_stealth", ms)) });
            t = Bench.Play(s, t, t + 0.5);
            s.LayGround(new GroundSpecPoe2("CausticCloud", 0, s.PlayerCellAt(t), 10, 0.55, Hostile: true, Dot: [(Poe2DamageType.Physical, 1000)]), t);
            t = Bench.Play(s, t, t + 1.2);
            int low = s.PlayerEnergyShield;
            Assert.True(low < s.Sheet.MaximumEnergyShield);
            double from = Hide(s, t);
            for (; t < from + 10 && s.PlayerEnergyShield <= low; t += 1 / 30.0) s.Tick(t);
            return t - from;
        }
        Assert.Equal(1, Of(1000) - Of(0), 0.05);
    }

    [Theory]
    [InlineData(10, 1, 10)]
    [InlineData(30, 1, 30)]
    [InlineData(20, 2, 30)]
    public void Chaos_damage_is_greater_for_Darkness_spent_in_the_past_eight_seconds(int spent, int each, int percent)
    {
        if (!Ready) return;
        double Of(int v, double wait) => Bench.Probes["chaos spell hit"](new Bench.Scene("made", Stats(("base_darkness_regeneration_per_minute", 1), ("critical_strike_chance_+%", -1000)), Roll: 0.5, Before: (s, t) =>
        {
            t = Bench.Play(s, t, t + 0.1);
            s.GainDarkness(30, t).Count();
            Assert.Equal(spent, s.SpendDarkness(spent, t, []));
            return Bench.Play(s, t, t + wait);
        }), Stats(("chaos_damage_+%_per_darkness_spent_in_the_past_8_seconds_up_to_30%", v)));
        Assert.Equal(1 + percent / 100.0, Of(each, 1) / Of(0, 1), 0.02);
        Assert.Equal(1, Of(each, 8.1) / Of(0, 8.1), 0.0001);
    }

    [Fact]
    public void Shades_live_longer_and_have_more_life()
    {
        if (!Ready) return;
        (double Seconds, int Life) Of(params (string, int)[] stats)
        {
            var (s, t) = Bench.Enter(Far with { Stats = Stats(stats) }, null, "ShadowAssaultPlayer");
            s.CreateShade(InstanceGemsPoe2.GemSkillId(0), (210, 200), t).Count();
            var shade = Assert.Single(s.Shades(t));
            return (shade.Until - t, shade.Life);
        }
        var plain = Of();
        Assert.Equal(plain.Seconds * 1.3, Of(("shade_duration_+%", 30)).Seconds, 0.001);
        Assert.Equal(plain.Life * 1.5, Of(("shade_maximum_life_+%", 50)).Life, 0.5);
    }

    [Fact]
    public void Increased_damage_with_Shades_is_that_much_of_a_demons_strike()
    {
        if (!Ready) return;
        double Of(int more)
        {
            const string Nightmare = "NightmarePlayer";
            var (s, t) = Bench.Enter(new Bench.Scene("made", Stats(("critical_strike_chance_+%", -1000), ("damage_with_shades_+%", more), ("attack_minimum_added_physical_damage", 1000), ("attack_maximum_added_physical_damage", 1000)), Targets: [new(210, 200)], Roll: 0.5,
                Weapon: Bench.BaseOf(Bench.GemOf(Nightmare).Weapons![0])), null, Nightmare);
            t = Bench.Play(s, t, t + 0.4);
            s.FillGlory(t);
            s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 10, 0), t);
            s.Handle(Convert.FromHexString("01AC00"), t + 0.05);
            // The first strike that wounds is a demon's: the use itself has no hit.
            for (double end = t + 10; t < end && s.MonsterLife(0) == 100_000_000;) t = Bench.Play(s, t, t + 1 / 30.0);
            return 100_000_000 - s.MonsterLife(0);
        }
        Assert.True(Of(0) > 0);
        Assert.Equal(1.4, Of(40) / Of(0), 0.02);
    }
}
