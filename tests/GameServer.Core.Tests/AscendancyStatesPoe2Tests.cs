using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Ascendancy nodes that hold a state on the player or on the enemies about it (InstanceSessionPoe2.AscendancyStates.cs),
/// each in play with the node and without it.</summary>
public class AscendancyStatesPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;

    static Bench.Scene Of(params (string Stat, int Value)[] stats) => new("made", stats.ToDictionary(s => s.Stat, s => s.Value));

    static (InstanceSessionPoe2 Session, double At) Enter(Bench.Scene scene, string? gem, params int[] nodes)
    {
        var (s, t) = Bench.Enter(scene, null, gem, [.. nodes.Select(n => (ushort)n)]);
        return (s, Bench.Play(s, t, t + 0.1));
    }

    static double Hit(Bench.Scene scene, string? gem, params int[] nodes) => Bench.Strike(scene, null, gem, nodes: [.. nodes.Select(n => (ushort)n)]).Hit;

    static string Mace => Bench.BaseOf(5);

    static readonly (string, int) NoCrit = ("critical_strike_chance_+%", -1000);

    // ---- Lich ----

    [Fact]
    public void Necromantic_Conduit_gives_three_tenths_as_extra_chaos_until_mana_is_low_and_burns_a_twentieth_a_second()
    {
        if (!Ready) return;
        // A moment first: the state comes with the frames.
        // Much added damage, so that whole points and the weapon's own range do not show.
        var scene = Of(NoCrit, ("attack_minimum_added_physical_damage", 20_000), ("attack_maximum_added_physical_damage", 20_000),
            ("spell_minimum_added_fire_damage", 20_000), ("spell_maximum_added_fire_damage", 20_000)) with { Weapon = Mace, Before = (x, at) => Bench.Play(x, at, at + 0.05) };
        Assert.Equal(1.3, Hit(scene, null, 26085) / Hit(scene, null), 0.03);
        var (spell, extra) = (Hit(scene, "FireballPlayer"), Hit(scene, "FireballPlayer", 26085));
        Assert.True(spell > 1000 && Math.Abs(extra / spell - 1.3) < 0.03, $"{spell} -> {extra}");
        var low = scene with { Before = (x, at) => { x.SetPools(mana: x.Sheet.MaximumMana / 5); return Bench.Play(x, at, at + 0.05); } };
        Assert.Equal(1, Hit(low, null, 26085) / Hit(low, null), 0.001);

        var (s, t) = Enter(Of(("no_inherent_mana_regeneration", 1)), null, 26085);
        Assert.True(s.HasBuff(s.PlayerId, "unholy_might", t));
        int full = s.PlayerMana;
        t = Bench.Play(s, t, t + 4);
        Assert.Equal(0.2 * s.Sheet.MaximumMana, full - s.PlayerMana, 0.01 * s.Sheet.MaximumMana);
        t = Bench.Play(s, t, t + 11);
        Assert.True(s.PlayerMana <= s.Sheet.MaximumMana * 0.35 && !s.HasBuff(s.PlayerId, "unholy_might", t));
        t = Bench.Play(s, t, t + 10);
        Assert.Equal(0, s.PlayerMana);
    }

    [Fact]
    public void Price_of_Power_takes_a_power_charge_for_two_fifths_more_spell_damage()
    {
        if (!Ready) return;
        Bench.Scene With(int charges) => Of(NoCrit) with { Weapon = Mace, Before = (s, t) => { if (charges > 0) s.GainCharges(ChargeTypePoe2.Power, charges, t); return t + 0.05; } };
        double plain = Hit(With(2), "FireballPlayer");
        Assert.Equal(1.4, Hit(With(2), "FireballPlayer", 2516) / plain, 0.02);
        Assert.Equal(1, Hit(With(0), "FireballPlayer", 2516) / Hit(With(0), "FireballPlayer"), 0.001);
        var used = Bench.Strike(With(2), null, "FireballPlayer", nodes: [2516]);
        Assert.Equal(1, used.Session.Charges(ChargeTypePoe2.Power, used.At));
        // An attack takes none.
        var struck = Bench.Strike(With(2), null, null, nodes: [2516]);
        Assert.Equal(2, struck.Session.Charges(ChargeTypePoe2.Power, struck.At));
        Assert.Equal(1, struck.Hit / Hit(With(2), null), 0.001);
    }

    [Fact]
    public void Eternal_Life_holds_the_life_while_there_is_energy_shield()
    {
        if (!Ready) return;
        (int Life, int Shield) After(int damage, bool past, params int[] nodes)
        {
            var (s, t) = Enter(Of(("base_maximum_energy_shield", 1000)), null, nodes);
            s.SetPools(life: s.Sheet.MaximumLife / 2);
            int life = s.PlayerLife;
            ((IEnumerable<byte[]>)WornStats.Call(s, "GroundDamagePlayer", damage, t, past, 0, 0.0, "test")!).Count();
            return (s.PlayerLife - life, s.PlayerEnergyShield);
        }
        Assert.True(After(100, true).Life == -100);
        Assert.Equal(0, After(100, true, 28431).Life);
        // More than the shield: once it is gone the rest is the life's.
        var plain = After(1200, false);
        Assert.Equal(0, plain.Shield);
        Assert.Equal(plain, After(1200, false, 28431));
        // Neither does it grow.
        int Healed(params int[] nodes)
        {
            var (s, t) = Enter(Of(("base_maximum_energy_shield", 1000), ("base_life_regeneration_rate_per_minute", 6000)), null, nodes);
            s.SetPools(life: s.Sheet.MaximumLife / 2);
            int life = s.PlayerLife;
            Bench.Play(s, t, t + 2);
            return s.PlayerLife - life;
        }
        Assert.InRange(Healed(), 150, 250);
        Assert.Equal(0, Healed(28431));
    }

    // ---- presence ----

    static Bench.Scene At(int x, MonsterRarity rarity = MonsterRarity.Normal, params (string, int)[] stats) =>
        Of(stats) with { Targets = [new(x, 200, Rarity: rarity)] };

    [Fact]
    public void Apex_of_the_Moment_slows_enemies_in_the_presence_by_a_fifth()
    {
        if (!Ready) return;
        var (s, t) = Enter(At(210), null, 49049);
        Assert.Equal(0.8, s.MonsterActionSpeed(0, t), 0.001);
        Assert.True(s.HasBuff(s.MonsterId(0), "chronomancer_aura_slow", t));
        int far = (int)(200 + s.PresenceReach + 15);
        s.Walk.Place(200 - (far - 210), 200, t);
        t = Bench.Play(s, t, t + 0.1);
        Assert.Equal(1, s.MonsterActionSpeed(0, t), 0.001);
        Assert.False(s.HasBuff(s.MonsterId(0), "chronomancer_aura_slow", t));
        var (plain, at) = Enter(At(210), null);
        Assert.Equal(1, plain.MonsterActionSpeed(0, at), 0.001);
    }

    [Theory]
    [InlineData(MonsterRarity.Normal, 1.3)]
    [InlineData(MonsterRarity.Unique, 1.15)]
    public void Turning_of_the_Seasons_exposes_enemies_in_the_presence(MonsterRarity rarity, double more)
    {
        if (!Ready) return;
        var scene = At(205, rarity, NoCrit);
        // The tenth gained as a random element beside it: a fire spell's hit is 30 % larger by the Exposure, and by a tenth more.
        Assert.Equal(more * 1.1, Hit(scene, "FireballPlayer", 62523) / Hit(scene, "FireballPlayer"), 0.03);
        var (s, t) = Enter(scene, null, 62523);
        Assert.True(s.HasBuff(s.MonsterId(0), "exposure_cold", t));
        Assert.Equal(0, s.MonsterExposure(0, Poe2DamageType.Chaos, t));
        s.Walk.Place((int)(200 - s.PresenceReach - 15), 200, t);
        t = Bench.Play(s, t, t + 0.1);
        Assert.Equal(0, s.MonsterExposure(0, Poe2DamageType.Fire, t));
        Assert.False(s.HasBuff(s.MonsterId(0), "exposure_cold", t));
    }

    [Fact]
    public void Turning_of_the_Seasons_draws_the_element_anew()
    {
        if (!Ready) return;
        // A physical attack: what ails the target tells the element.
        var seen = new HashSet<string>();
        for (int seed = 0; seed < 24; seed++)
        {
            int n = seed;
            var (s, t) = Enter(Of(NoCrit) with { Before = (x, at) => { x.CombatRandom = new Random(n); return at; } }, null, 62523);
            var bag = (Dictionary<string, int>)WornStats.Call(s, "OffenceBag", null!, null!, t)!;
            foreach (string type in new[] { "physical", "fire", "cold", "lightning", "chaos" })
                if (bag.GetValueOrDefault($"non_skill_base_all_damage_%_to_gain_as_{type}") == 10) seen.Add(type);
        }
        Assert.Equal(["cold", "fire", "lightning"], seen.Order());
    }

    // ---- Witchhunter ----

    [Theory]
    [InlineData(MonsterRarity.Normal, 65)]
    [InlineData(MonsterRarity.Magic, 80)]
    [InlineData(MonsterRarity.Rare, 90)]
    [InlineData(MonsterRarity.Unique, 95)]
    public void Decimating_strikes_take_a_share_of_the_life_with_an_opening_blow(MonsterRarity rarity, int threshold)
    {
        if (!Ready) return;
        const int life = 100_000_000;
        Poe2Waystones.MapRun? run = null;
        double Removed(int percent, params int[] nodes)
        {
            var scene = At(205, rarity, NoCrit) with { Weapon = Mace, Before = (s, t) =>
            {
                WornStats.Set(s, "<MapRun>k__BackingField", run!);
                s.SetMonsterLife(0, (int)(life / 100L * percent));
                return t;
            } };
            return Hit(scene, null, nodes) / life;
        }
        Assert.InRange(Removed(threshold, 17646), 0.05, 0.31);
        Assert.InRange(Removed(100, 17646), 0.05, 0.31);
        Assert.InRange(Removed(threshold - 1, 17646), 0, 0.01);
        Assert.InRange(Removed(100), 0, 0.01);
        run = new(1, 65, MonsterPotency: 900);   // a tenth of the damage taken: what is removed stays
        Assert.InRange(Removed(100, 17646), 0.05, 0.31);
    }

    // ---- Tactician ----

    [Fact]
    public void Right_Where_We_Want_Them_keeps_the_pinned_from_acting()
    {
        if (!Ready) return;
        double Held(params int[] nodes)
        {
            var (s, t) = Enter(Of(), null, nodes);
            ((IEnumerable<byte[]>)WornStats.Call(s, "Pin", 0, 3.0, Poe2StartingSkills.WeaponAttackId, t)!).Count();
            var poise = WornStats.Call(s, "PoiseOf", 0)!;
            return (double)poise.GetType().GetField("StunnedUntil")!.GetValue(poise)! - t;
        }
        Assert.InRange(Held(), 0.01, 1);
        Assert.Equal(3, Held(54838), 0.001);
    }

    [Fact]
    public void Right_Where_We_Want_Them_pins_with_projectiles_alone()
    {
        if (!Ready) return;
        double Built(string gem, string weapon, params int[] nodes)
        {
            var use = Bench.Strike(Of(NoCrit) with { Weapon = weapon, Targets = [new(212, 200)] }, null, gem, 0.05, [.. nodes.Select(n => (ushort)n)]);
            Assert.True(use.Hit > 0, gem);
            return use.Session.MonsterPinShare(0);
        }
        string bow = Bench.BaseOf(6);
        Assert.Equal(0, Built("LightningArrowPlayer", bow));
        Assert.True(Built("LightningArrowPlayer", bow, 54838) > 0, "no pin build-up");
        Assert.Equal(0, Built("LeapSlamPlayer", Bench.BaseOf(5), 54838));
    }

    // ---- Stormweaver ----

    [Fact]
    public void Heavy_Snows_lays_two_chills_of_at_most_35_percent()
    {
        if (!Ready) return;
        (double One, double Two) Chilled(int percent, params int[] nodes)
        {
            var (s, t) = Enter(Of(NoCrit), null, nodes);
            double threshold = s.MonsterAilmentThreshold(0);
            void Cold()
            {
                Func<string, int> none = _ => 0;
                Func<string, bool> no = _ => false;
                ((IEnumerable<byte[]>)WornStats.Call(s, "ApplyHitAilments", Poe2StartingSkills.WeaponAttackId, none, no, new SkillModifiers(), 0,
                    new List<(Poe2DamageType, int)> { (Poe2DamageType.Cold, (int)(threshold * percent / 100)) }, t, true)!).Count();
            }
            Cold();
            double one = s.MonsterChillSlow(0, t);
            Cold();
            return (one, s.MonsterChillSlow(0, t));
        }
        var plain = Chilled(40);
        Assert.Equal(0.4, plain.One, 0.01);
        Assert.Equal(plain.One, plain.Two, 0.001);
        // A quarter less magnitude, twice.
        var two = Chilled(44, 61985);
        Assert.Equal(0.33, two.One, 0.01);
        Assert.Equal(0.66, two.Two, 0.02);
        Assert.Equal(0, Chilled(39, 61985).One);   // less than the 30 % that count
        // The most of each: 50 % without the node.
        Assert.Equal(0.5, Chilled(90).Two, 0.001);
        Assert.Equal(0.35, Chilled(90, 61985).One, 0.001);
        Assert.Equal(0.7, Chilled(90, 61985).Two, 0.001);
    }

    // ---- Weaponmaster, Shaman ----

    [Fact]
    public void Abundance_lets_leech_overfill_the_life_by_half_at_a_fifth_of_the_speed()
    {
        if (!Ready) return;
        // A leech of a tenth of the life a second for a while; from full life and from below it.
        double After(double seconds, double from, params int[] nodes)
        {
            var (s, t) = Enter(Of(), null, nodes);
            int maximum = s.Sheet.MaximumLife;
            s.SetPools(life: (int)(maximum * from));
            for (int k = 0; k < (int)seconds; k++)
            {
                WornStats.Call(s, "Leech", InstanceCombatPoe2.LifePool, maximum * 0.2);
                t = Bench.Play(s, t, t + 1);
            }
            return (s.PlayerLife - (int)(maximum * from)) / (double)maximum;
        }
        Assert.Equal(0.2, After(1, 0.5), 0.02);
        Assert.Equal(After(1, 0.5), After(1, 0.5, 14514), 0.005);
        Assert.Equal(0, After(1, 1), 0.001);
        Assert.Equal(0.04, After(1, 1, 14514), 0.006);
        Assert.Equal(0.5, After(30, 1, 14514), 0.002);
    }

    [Fact]
    public void Furious_Wellspring_makes_skills_cost_rage_and_gives_a_sixteenth_of_the_most_each_second()
    {
        if (!Ready) return;
        var (plain, _) = Enter(Of(), "FireballPlayer");
        var (s, t) = Enter(Of(), "FireballPlayer", 35762);
        Assert.Equal(plain.MaximumRage + 7, s.MaximumRage);
        // 360 % of the maximum a minute, and no loss of its own.
        int before = s.CurrentRage;
        double until = Bench.Play(s, t, t + 5);
        Assert.Equal(s.MaximumRage * 6 / 100.0 * 5, s.CurrentRage - before, 1.5);
        t = Bench.Play(s, until, until + 30);
        Assert.Equal(s.MaximumRage, s.CurrentRage);
        // Increased mana regeneration counts too.
        var (faster, at) = Enter(Of(("mana_regeneration_rate_+%", 100)), null, 35762);
        int from = faster.CurrentRage;
        Bench.Play(faster, at, at + 3);
        Assert.Equal(faster.MaximumRage * 12 / 100.0 * 3, faster.CurrentRage - from, 1.5);

        // A spell takes five, and cannot be used without them.
        s.Arrange("mana", t, "off");
        double Life() => s.MonsterLife(0);
        void Cast(double when) => s.Handle(PresetWorldPoe2.UseOn(InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), when);
        int rage = s.CurrentRage;
        Cast(t);
        Assert.Equal(rage - 5, s.CurrentRage);
        t = Bench.Play(s, t, t + 12);   // its ignite too
        WornStats.Set(s, "_rage", 4);
        double life = Life();
        Cast(t);
        Assert.Equal(4, s.CurrentRage);
        Bench.Play(s, t, t + 0.1);
        Assert.Equal(life, Life());
    }
}
