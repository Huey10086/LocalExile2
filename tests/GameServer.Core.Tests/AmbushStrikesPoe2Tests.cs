using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The dagger strikes that are another attack from Stealth: Blade of Night, Viper Strike, Shadow Assault, Dagger Stab.</summary>
public class AmbushStrikesPoe2Tests
{
    const string Blade = "BladeOfNightPlayer", Viper = "ViperStrikePlayer", Assault = "ShadowAssaultPlayer";

    static InstanceSessionPoe2 World(string effect, int level, bool dual, bool hidden, params Poe2Monster[] monsters)
    {
        string dagger = Base(Gem(effect).Weapons![0]);
        var s = Fight(effect, level, monsters, CharacterClass.Shadow, dual ? [dagger, dagger] : [dagger]);
        s.BonusPlayerStats["damage_+%"] = 99_900;                   // a thousand times, so that whole numbers say enough
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.BonusPlayerStats["global_always_hit"] = 1;
        if (hidden) foreach (var _ in s.EnterStealth(1)) { }
        return s;
    }

    static void Strike(InstanceSessionPoe2 s, double at, int target = 0, uint? skill = null)
    {
        var c = s.MonsterCell(target, at);
        s.Handle(PresetWorldPoe2.UseOn(skill ?? Slot(), s.MonsterId(target), c.X, c.Y), at);
        s.Handle(Release, at + 0.005);
    }

    // What the i-th monster loses in the first tick that hurts it, and when.
    static (double Lost, double At) First(InstanceSessionPoe2 s, int i, double from, double until)
    {
        double before = Lost(s, i);
        for (double t = from; t < until; t += 1 / 60.0)
        {
            foreach (var _ in s.Tick(t)) { }
            if (Lost(s, i) > before) return ((Lost(s, i) - before) / 1000, t);
        }
        return (0, double.NaN);
    }

    static double Mean(Func<double> one, int runs = 60)
    {
        double sum = 0;
        try { for (Seed = 1; Seed <= runs; Seed++) sum += one(); }
        finally { Seed = 0; }
        return sum / runs;
    }

    static double Weapon(string effect) => WeaponMean(Base(Gem(effect).Weapons![0]));

    // Shares of the weapon's damage. With two daggers: one hand's in the open, from Stealth both with 35 % less.
    [Theory]
    [Trait("Confirms", Blade)]
    [InlineData(1, false, false, 0.55)]
    [InlineData(20, false, false, 1.72)]
    [InlineData(1, false, true, 0.55)]
    [InlineData(20, false, true, 1.72)]
    [InlineData(1, true, false, 0.55)]
    [InlineData(20, true, false, 1.72)]
    [InlineData(1, true, true, 0.55 * 0.65 * 2)]
    [InlineData(20, true, true, 1.72 * 0.65 * 2)]
    public void Blade_of_Night_deals_its_share_and_engulfs(int level, bool dual, bool hidden, double share)
    {
        if (!Ready) return;
        double mean = Mean(() =>
        {
            var s = World(Blade, level, dual, hidden, Still(206, 200));
            Strike(s, 1.01);
            var (lost, at) = First(s, 0, 1.02, 3);
            Assert.True(s.HasBuff(s.MonsterId(0), InstanceSessionPoe2.EngulfedBuff, at));
            return lost;
        });
        Assert.Equal(Weapon(Blade) * share, mean, Weapon(Blade) * share * 0.1);
    }

    // In the open one enemy, from Stealth all that the cone of its clip covers, and not what stands behind.
    [Theory]
    [Trait("Confirms", Blade)]
    [InlineData(1, false)]
    [InlineData(20, false)]
    [InlineData(1, true)]
    [InlineData(20, true)]
    public void Blade_of_Night_sweeps_a_wide_swathe_from_Stealth(int level, bool hidden)
    {
        if (!Ready) return;
        var s = World(Blade, level, false, hidden, Still(206, 200), Still(201, 211), Still(201, 189), Still(190, 200));
        Strike(s, 1.01);
        Run(s, 1.02, 2.5);
        Assert.True(Lost(s, 0) > 0);
        Assert.Equal(hidden, Lost(s, 1) > 0);
        Assert.Equal(hidden, Lost(s, 2) > 0);
        Assert.Equal(0, Lost(s, 3));
        Assert.Equal(hidden, s.HasBuff(s.MonsterId(1), InstanceSessionPoe2.EngulfedBuff, 2.5));
    }

    // The way to a target 45 cells off: from Stealth a dash with the strike, in the open on foot.
    [Theory]
    [Trait("Confirms", Blade)]
    [Trait("Confirms", Assault)]
    [InlineData(Blade, 1)]
    [InlineData(Blade, 20)]
    [InlineData(Assault, 1)]
    [InlineData(Assault, 20)]
    public void An_Ambushing_strike_dashes_to_its_target(string effect, int level)
    {
        if (!Ready) return;
        double At(bool hidden)
        {
            var s = World(effect, level, false, hidden, Still(245, 200));
            Strike(s, 1.01);
            var (lost, at) = First(s, 0, 1.02, 6);
            Assert.True(lost > 0);
            if (hidden) Assert.InRange(s.Walk.Cell(at).X, 225, 245);
            return at;
        }
        double open = At(false), ambush = At(true);
        Assert.True(ambush < open - 0.5, $"{ambush} {open}");
    }

    // Dagger Stab, the daggers' own attack: a target 45 cells off, on foot in the open and by the dash from Stealth.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_Ambushing_Dagger_Stab_dashes_to_its_target(bool dual)
    {
        if (!Ready) return;
        double At(bool hidden)
        {
            var s = World(Blade, 1, dual, hidden, Still(245, 200));
            Strike(s, 1.01, skill: Poe2StartingSkills.WeaponAttackId);
            var (lost, at) = First(s, 0, 1.02, 6);
            Assert.True(lost > 0);
            return at;
        }
        double open = At(false), ambush = At(true);
        Assert.True(ambush < open - 0.4, $"{ambush} {open}");
    }

    // One weapon's damage each time; with two daggers 30 % less when Ambushing.
    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(false, true, 1)]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 0.7)]
    public void Dagger_Stab_deals_less_with_two_daggers_from_Stealth(bool dual, bool hidden, double share)
    {
        if (!Ready) return;
        double mean = Mean(() =>
        {
            var s = World(Blade, 1, dual, hidden, Still(206, 200));
            Strike(s, 1.01, skill: Poe2StartingSkills.WeaponAttackId);
            return First(s, 0, 1.02, 3).Lost;
        });
        double expected = Weapon(Blade) * PlainAttackPoe2.Share("MeleeDaggerPlayer", 90) * share;
        Assert.Equal(expected, mean, expected * 0.1);
    }

    // Two daggers: 30 % more attack speed in the open, 40 % from Stealth instead.
    [Theory]
    [Trait("Confirms", Blade)]
    [InlineData(1)]
    [InlineData(20)]
    public void Blade_of_Nights_ambush_has_its_own_speed(int level)
    {
        if (!Ready) return;
        double Seconds(bool dual, bool hidden)
        {
            var s = World(Blade, level, dual, hidden, Still(206, 200));
            Strike(s, 1.01);
            return Convert.ToDouble(typeof(InstanceSessionPoe2).GetField("_attackFreeAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)) - 1.01;
        }
        double plain = Seconds(false, false);
        Assert.Equal(1.4, plain / Seconds(false, true), 0.02);
        Assert.Equal(1.3, plain / Seconds(true, false), 0.02);
        Assert.Equal(1.4, plain / Seconds(true, true), 0.02);
    }

    [Theory]
    [Trait("Confirms", Assault)]
    [InlineData(1)]
    [InlineData(20)]
    public void Shadow_Assault_skips_to_its_final_strike_from_Stealth(int level)
    {
        if (!Ready) return;
        foreach (bool hidden in new[] { false, true })
        {
            var s = World(Assault, level, false, hidden, Still(206, 200));
            Strike(s, 1.01);
            Assert.Equal(hidden ? 2 : 0, s.ComboPart);
            Run(s, 1.02, 1.9);
            Assert.Equal(hidden ? 1 : 0, s.Shades(1.9).Count);
        }
    }

    // The stab's share; with two daggers both hit with 30 % less, and the enemy can have one more poison at a time.
    [Theory]
    [Trait("Confirms", Viper)]
    [InlineData(1, false, 0.6, 1)]
    [InlineData(20, false, 2.17, 1)]
    [InlineData(1, true, 0.6 * 0.7 * 2, 2)]
    [InlineData(20, true, 2.17 * 0.7 * 2, 2)]
    public void Viper_Strike_stabs_and_poisons(int level, bool dual, double share, int poisons)
    {
        if (!Ready) return;
        double mean = Mean(() =>
        {
            var s = World(Viper, level, dual, false, Still(206, 200), Still(206, 206));
            Strike(s, 1.01);
            var (lost, _) = First(s, 0, 1.02, 3);
            Assert.Equal(poisons, s.MonsterDots(0).Count(d => d.Key.Contains("poison")));
            Assert.Equal(0, Lost(s, 1));        // near enough: no burst
            return lost;
        });
        Assert.Equal(Weapon(Viper) * share, mean, Weapon(Viper) * share * 0.1);
    }

    // Out of its own reach it dashes, and the burst strikes what stands within 1.5 metres of the target.
    [Theory]
    [Trait("Confirms", Viper)]
    [InlineData(1, 0.18)]
    [InlineData(20, 0.73)]
    public void Viper_Strike_dashes_and_triggers_Virulent_Burst(int level, double share)
    {
        if (!Ready) return;
        double mean = Mean(() =>
        {
            var s = World(Viper, level, false, false, Still(240, 200), Still(240, 209), Still(240, 230));
            Strike(s, 1.01);
            var (lost, at) = First(s, 1, 1.02, 2.5);
            Assert.True(Lost(s, 0) > 0);
            Assert.Contains(s.MonsterDots(1), d => d.Key.Contains("poison"));
            Run(s, at, at + 0.3);
            Assert.Equal(0, Lost(s, 2));
            return lost;
        });
        Assert.Equal(Weapon(Viper) * share, mean, Weapon(Viper) * share * 0.12);
    }

    [Theory]
    [Trait("Confirms", Viper)]
    [InlineData(1, 3)]
    [InlineData(20, 5)]
    public void An_Ambushing_Viper_Strike_empowers_the_next_attacks(int level, int attacks)
    {
        if (!Ready) return;
        var s = World(Viper, level, false, true, Still(206, 200), Still(197, 200));
        Strike(s, 1.01);
        Run(s, 1.02, 2.5);
        Assert.Equal(attacks, s.BurstingAttacks(2.5));
        Assert.Equal(0, Lost(s, 1));            // it dashed not, and is not empowered itself
        double t = 2.5;
        for (int k = 1; k <= attacks; k++, t += 1.5)
        {
            double before = s.MonsterDots(1).Count;
            Strike(s, t);
            Run(s, t + 0.01, t + 1.4);
            Assert.Equal(attacks - k, s.BurstingAttacks(t + 1.4));
            Assert.True(s.MonsterDots(1).Count > 0 && Lost(s, 1) > 0, $"attack {k}: {before}");
        }
        double end = Lost(s, 1);
        Assert.True(end > 0);
        // For twelve seconds.
        var late = World(Viper, level, false, true, Still(206, 200));
        Strike(late, 1.01);
        var (_, hit) = First(late, 0, 1.02, 3);
        Assert.Equal(attacks, late.BurstingAttacks(hit + 11.9));
        Assert.Equal(0, late.BurstingAttacks(hit + 12.1));
    }

    [Theory]
    [Trait("Confirms", Viper)]
    [InlineData(1)]
    [InlineData(20)]
    public void A_Viper_Strike_in_the_open_empowers_nothing(int level)
    {
        if (!Ready) return;
        var s = World(Viper, level, false, false, Still(206, 200));
        Strike(s, 1.01);
        Run(s, 1.02, 2.5);
        Assert.True(Lost(s, 0) > 0);
        Assert.Equal(0, s.BurstingAttacks(2.5));
    }

    // A refused use takes nothing of Stealth or of Viper Strike's bursts.
    [Fact]
    public void An_attack_refused_for_its_mana_takes_neither_a_burst_nor_Stealth()
    {
        if (!Ready) return;
        var s = World(Viper, 1, false, true, Still(206, 200));
        void Refused(double at)
        {
            int mana = s.PlayerMana;
            s.Arrange("mana", at, "off");
            WornStats.Set(s, "_playerMana", 0);
            var c = s.MonsterCell(0, at);
            Assert.DoesNotContain(s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), c.X, c.Y), at), m => m[0] == 1 && m[1] == 0xc8);    // no action
            s.Handle(Release, at + 0.005);
            WornStats.Set(s, "_playerMana", mana);
            s.Arrange("mana", at + 0.006, "on");
        }
        Refused(1.01);
        Assert.True(s.InStealth);
        Strike(s, 1.05);                        // an ambush still
        Assert.False(s.InStealth);
        Run(s, 1.06, 4);
        Assert.Equal(3, s.BurstingAttacks(4));
        Refused(4);
        Assert.Equal(3, s.BurstingAttacks(4.1));
        double before = Lost(s, 0);
        Strike(s, 4.2);
        Run(s, 4.21, 5.7);
        Assert.Equal(2, s.BurstingAttacks(5.7));
        Assert.True(Lost(s, 0) > before);
    }

    // The dash of Shadow Assault's Shade: display_skill_hits_with_both_weapons_when_dual_wielding.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void A_Shades_dash_strikes_with_each_dagger(bool dual, int hits)
    {
        if (!Ready) return;
        var s = World(Assault, 1, dual, false, Still(206, 200));
        Assert.Equal(hits, Stabs(s));
    }

    // Its second quality: a stack of Critical Weakness on hit at 20 %, on the effect the gem triggers and not on the gem.
    [Theory]
    [InlineData(20, true, 1)]
    [InlineData(20, false, 0)]
    [InlineData(0, true, 0)]
    public void A_Shades_dash_weakens_to_criticals_with_the_second_quality(int quality, bool further, int stacks)
    {
        if (!Ready) return;
        var s = World(Assault, 1, false, false, Still(206, 200));
        var gems = (SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)>)WornStats.Get(s, "_gems")!;
        byte slot = (byte)InstanceGemsPoe2.SlotOf(Slot());
        gems[slot] = (gems[slot].Gem.WithQuality(quality, further), gems[slot].Level);
        Assert.Equal(1, Stabs(s));
        Assert.Equal(stacks, s.MonsterCriticalWeakness(0, 3));
    }

    // One Shade made beside the monster dashes at it: how often it hits.
    static int Stabs(InstanceSessionPoe2 s)
    {
        int hits = 0;
        s.MonsterTrace = l => { if (l.StartsWith("lab-hit ") && l.Contains(" by ShadowAssaultShadeStabPlayer ")) hits++; };
        foreach (var _ in s.CreateShade(Slot(), (200, 200), 1)) { }
        var shade = WornStats.Call(s, "StandingShades")!;
        var made = ((System.Collections.IEnumerable)shade).Cast<object>().Last();
        foreach (var _ in (IEnumerable<byte[]>)WornStats.Call(s, "ShadeDash", made, Slot(), (6, 0), 1.0)!) { }
        Run(s, 1, 3);
        return hits;
    }
}
