using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Bench = GameServer.Core.Tests.PlayerStatBenchPoe2;

namespace GameServer.Core.Tests;

/// <summary>Cadigan's Masterwork (InstanceSessionPoe2.CadigansMasterwork.cs): how many Runic Modifiers an area has, what each brings to the
/// player's stats, and the rules that only they brought.</summary>
public class CadigansMasterworkPoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && Protocol.Poe2Build.Is100;
    const string Effect = "CadigansMasterworkPlayer";

    static readonly (string, int) NoCrit = ("critical_strike_chance_+%", -1000);
    static readonly (string, int)[] Heavy = [("attack_minimum_added_physical_damage", 5000), ("attack_maximum_added_physical_damage", 5000)];
    static readonly string Mace = !Ready ? "" : Bench.BaseOf(5);

    // Of a hundred this one; of anything else the first.
    sealed class Hundred(int roll) : SteadyRandom(0)
    {
        public override int Next(int max) => max == 100 ? roll : 0;
    }

    sealed class Rolls(double roll) : SteadyRandom(0)
    {
        public override double NextDouble() => roll;
        public override int Next(int max) => (int)(roll * max);
    }

    static InstanceSessionPoe2 World(int gemLevel, Random? runes = null, bool on = true)
    {
        var s = PresetWorldPoe2.WithTree(CharacterClass.Shadow, [Poe2Passives.EncodeAscendancy(2)], 90,
            on ? [new SavedGem(Bench.GemOf(Effect).Hash, gemLevel, 0)] : []);
        s.BonusSpirit = 1000;
        if (runes is not null) s.RuneRandom = runes;
        s.Tick(0.1);
        return s;
    }

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(1, 59, 1)]
    [InlineData(1, 60, 2)]
    [InlineData(1, 89, 2)]
    [InlineData(1, 90, 3)]
    [InlineData(40, 40, 1)]
    [InlineData(40, 41, 2)]
    [InlineData(40, 81, 2)]
    [InlineData(40, 82, 3)]
    public void An_area_has_one_two_or_three_modifiers(int gemLevel, int roll, int count)
    {
        if (!Ready) return;
        var s = World(gemLevel, new Hundred(roll));
        Assert.Equal(count, s.MasterworkRunes.Count);
        Assert.Equal(count, s.MasterworkRunes.Distinct().Count());
    }

    [Fact]
    public void They_stay_for_the_area_and_every_one_comes()
    {
        if (!Ready) return;
        Assert.Empty(World(1, on: false).MasterworkRunes);
        var s = World(20, new Random(3));
        var first = s.MasterworkRunes;
        for (double t = 0.2; t < 5; t += 0.1) s.Tick(t);
        Assert.Equal(first, s.MasterworkRunes);
        var seen = new HashSet<string>();
        var random = new Random(7);
        for (int area = 0; area < 200; area++)
        {
            WornStats.Set(s, "_runes", null!);
            s.RuneRandom = random;
            s.Tick(5 + area * 0.1);
            seen.UnionWith(s.MasterworkRunes);
        }
        Assert.Equal(InstanceSessionPoe2.RunicModifiers.Length, seen.Count);
    }

    [Theory]
    [InlineData("Arcane, vision,Arcane", new[] { "Arcane", "Vision" })]
    [InlineData("no such rune", new[] { "Fire" })]
    [InlineData(null, new[] { "Fire" })]
    public void The_lab_can_name_the_runes(string? names, string[] runes)
    {
        if (!Ready) return;
        var s = World(1, new Hundred(0));
        WornStats.Set(s, "_runes", null!);
        s.MasterworkRunesSet = names;
        s.Tick(0.2);
        Assert.Equal(runes, s.MasterworkRunes);
    }

    [Fact]
    public void Each_modifier_gives_its_stats()
    {
        if (!Ready) return;
        var s = World(20);
        int none = Array.FindIndex(InstanceSessionPoe2.RunicModifiers, r => r.Stats.Length == 0);
        double t = 0.2;
        Dictionary<string, int> With(int rune)
        {
            WornStats.Set(s, "_runes", new[] { rune });
            WornStats.Set(s, "_runesFrom", t - 7);   // Enraging's pause
            s.Tick(t += 0.1);
            return new(s.PlayerStatBag());
        }
        for (int k = 0; k < InstanceSessionPoe2.RunicModifiers.Length; k++)
        {
            var (plain, with) = (With(none), With(k));
            foreach (var (id, key, value) in InstanceSessionPoe2.RunicModifiers[k].Stats)
            {
                Assert.Equal(value, with.GetValueOrDefault(id) - plain.GetValueOrDefault(id));
                if (PresetWorldPoe2.NodeTable.KeyOf(id) is not 0 and var known) Assert.Equal(known, key);
            }
        }
    }

    [Theory]
    [InlineData("shock", Poe2DamageType.Lightning)]
    [InlineData("chill", Poe2DamageType.Cold)]
    public void A_shock_or_chill_is_avoided_by_chance(string ailment, Poe2DamageType type)
    {
        if (!Ready) return;
        bool Has(double roll, int value)
        {
            var (s, t) = Bench.Enter(new Bench.Scene("made", new Dictionary<string, int> { ["base_maximum_life"] = 20_000 },
                Foe: new(5000, type, new Dictionary<string, int> { ["shock_chance_+%"] = 100_000 })), new Dictionary<string, int> { [$"base_avoid_{ailment}_%"] = value });
            s.AilmentRandom = new Rolls(roll);
            int life = s.PlayerLife;
            for (double end = t + 6; t < end && s.PlayerLife == life;) t = Bench.Play(s, t, t + 1 / 30.0);
            Assert.True(s.PlayerLife < life);
            return (bool)WornStats.Call(s, "HasBuff", s.PlayerId, ailment == "shock" ? "shocked" : "chilled", t)!;
        }
        Assert.True(Has(0.59, 0));
        Assert.False(Has(0.59, 60));
        Assert.True(Has(0.61, 60));
    }

    [Theory]
    [InlineData("fire")]
    [InlineData("cold")]
    [InlineData("lightning")]
    public void Elemental_resistances_are_increased(string element)
    {
        if (!Ready) return;
        var scene = new Bench.Scene("made", new Dictionary<string, int> { [$"base_{element}_damage_resistance_%"] = 90 });
        var (without, with) = Bench.Measure($"{element} resistance", scene, "elemental_damage_resistance_+%", 30);
        Assert.InRange(without, 10, 55);
        Assert.Equal(Math.Floor(without * 1.3 + 1e-6), with);
        var (chaos, same) = Bench.Measure("chaos resistance", new("made", new Dictionary<string, int> { ["base_chaos_damage_resistance_%"] = 40 }), "elemental_damage_resistance_+%", 30);
        Assert.Equal(chaos, same);
    }

    [Theory]
    [InlineData("energy shield", "base_maximum_life_%_to_gain_as_total_energy_shield", 30, "maximum_energy_shield_+%")]
    [InlineData("ward", "maximum_life_%_to_gain_as_total_ward", 20, "maximum_ward_+%")]
    [InlineData("ward", "maximum_life_%_to_gain_as_total_ward", 35, "maximum_ward_+%")]
    public void A_share_of_maximum_life_is_added_and_not_increased(string pool, string stat, int percent, string increase)
    {
        if (!Ready) return;
        var scene = new Bench.Scene("made", new Dictionary<string, int> { [increase] = 100, ["base_maximum_ward"] = 100 });
        double life = Bench.Measure("life", scene, stat, 0).Without;
        var (without, with) = Bench.Measure(pool, scene, stat, percent);
        Assert.Equal(life * percent / 100, with - without, 0.51);
    }

    [Fact]
    public void Unholy_Might_gives_its_chaos_damage()
    {
        if (!Ready) return;
        var scene = new Bench.Scene("made", new[] { NoCrit }.Concat(Heavy).ToDictionary(x => x.Item1, x => x.Item2), Weapon: Mace);
        var (without, with) = Bench.Measure("mace hit", scene, "have_unholy_might", 1);
        Assert.Equal(1 + InstanceSessionPoe2.UnholyMightPercent / 100.0, with / without, 0.002);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("IceNovaPlayer")]
    public void Hits_wither_and_expose_by_chance(string? gem)
    {
        if (!Ready) return;
        (int Withered, bool Exposed, int Later) After(int roll, int value)
        {
            var (s, t) = Bench.Enter(new Bench.Scene("made", new Dictionary<string, int> { [NoCrit.Item1] = NoCrit.Item2 }, Weapon: gem is null ? Mace : null),
                new Dictionary<string, int> { ["withered_on_hit_for_4_seconds_%_chance"] = value, ["inflict_exposure_on_hit_%_chance"] = value }, gem);
            s.DebuffRandom = new Hundred(roll);
            t = Bench.Play(s, t, t + 0.1);
            int life = s.MonsterLife(0);
            s.Handle(PresetWorldPoe2.UseOn(gem is null ? Poe2StartingSkills.WeaponAttackId : InstanceGemsPoe2.GemSkillId(0), s.MonsterId(0), 205, 200), t);
            for (double end = t + 4; t < end && s.MonsterLife(0) == life;) t = Bench.Play(s, t, t + 1 / 30.0);
            Assert.True(s.MonsterLife(0) < life);
            s.Handle(Convert.FromHexString("01AC00"), t);
            var now = (s.MonsterWithered(0, t), Convert.ToDouble(WornStats.Call(s, "MonsterExposure", 0, Poe2DamageType.Cold, t)) != 0);
            return (now.Item1, now.Item2, s.MonsterWithered(0, t + 4.1));
        }
        Assert.Equal((0, false, 0), After(9, 0));
        Assert.Equal((1, true, 0), After(9, 10));
        Assert.Equal((0, false, 0), After(10, 10));
    }

    static int Row(string rune) => Array.FindIndex(InstanceSessionPoe2.RunicModifiers, r => r.Rune == rune);

    // The scene with the skill on and these runes from now on.
    static (InstanceSessionPoe2 Session, double At) WithRunes(Bench.Scene scene, params string[] runes)
    {
        var (s, t) = Bench.Enter(scene, null, Effect);
        t = Bench.Play(s, t, t + 0.1);
        Assert.NotEmpty(s.MasterworkRunes);
        WornStats.Set(s, "_runes", runes.Select(Row).ToArray());
        WornStats.Set(s, "_runesFrom", t);
        return (s, Bench.Play(s, t, t + 1 / 30.0));
    }

    [Fact]
    public void Enraging_comes_for_five_of_every_ten_seconds()
    {
        if (!Ready) return;
        (string, int)[] gains = [("damage_+%", 30), ("skill_speed_+%", 25), ("base_movement_velocity_+%", 25)];
        var (s, from) = WithRunes(new("made"), "Rage");
        var plain = WithRunes(new("made"), "Wisdom").Session.PlayerStatBag();
        double t = from;
        foreach (var (after, on) in new[] { (4.8, true), (5.1, false), (9.8, false), (10.1, true), (14.8, true), (15.1, false) })
        {
            t = Bench.Play(s, t, from + after);
            foreach (var (id, value) in gains) Assert.Equal(on ? value : 0, s.PlayerStatBag().GetValueOrDefault(id) - plain.GetValueOrDefault(id));
        }
    }

    [Theory]
    [InlineData(Poe2DamageType.Physical)]
    [InlineData(Poe2DamageType.Chaos)]
    public void Enraged_the_player_takes_a_third_less(Poe2DamageType type)
    {
        if (!Ready) return;
        double Lost(string rune, double from)
        {
            var (s, t) = WithRunes(new("made", new Dictionary<string, int> { ["base_maximum_life"] = 20_000 }, Foe: new(3000, type)), rune);
            WornStats.Set(s, "_runesFrom", t - from);
            int life = s.PlayerLife;
            for (double end = t + 4; t < end && s.PlayerLife == life;) t = Bench.Play(s, t, t + 1 / 30.0);
            Assert.True(s.PlayerLife < life);
            return life - s.PlayerLife;
        }
        double plain = Lost("Wisdom", 0);
        Assert.Equal(0.67, Lost("Rage", 0) / plain, 0.002);
        Assert.Equal(plain, Lost("Rage", 5));
    }

    [Fact]
    public void Arcane_bursts_and_builds_up_stun_when_the_shield_is_gone()
    {
        if (!Ready) return;
        var (low, high) = Poe2MonsterSkills.SpellHit(new(0.35, 0.0175, 0.8, 1.2), 0, 90, scale: 1);
        // 5, 32 and 60 cells away.
        var scene = new Bench.Scene("made", new Dictionary<string, int> { ["base_maximum_life"] = 20_000, ["base_maximum_energy_shield"] = 200 },
            Targets: [new(Life: 10 * high), new(X: 226, Life: 10 * high), new(X: 260, Life: 10 * high)], Foe: new(5000));
        (int[] Lost, double BuiltUp, InstanceSessionPoe2 Session, double At) Hit(string rune)
        {
            var (s, t) = WithRunes(scene, rune);
            int Shield() => (int)WornStats.Get(s, "_playerEnergyShield")!;
            s.SetPools(shield: 200, lostAt: t);   // the rune gives thirty percent of life as shield beside its nova
            int first = Shield(), life = s.PlayerLife;
            Assert.Equal(200, first);
            int[] before = [s.MonsterLife(0), s.MonsterLife(1), s.MonsterLife(2)];
            for (double end = t + 4; t < end && Shield() > 0;) t = Bench.Play(s, t, t + 1 / 30.0);
            Assert.True(Shield() == 0, $"shield {first} to {Shield()}, life {life} to {s.PlayerLife}, at {t}");
            return ([.. before.Select((b, i) => b - s.MonsterLife(i))], s.MonsterStunShare(0) * (double)WornStats.Call(s, "MonsterStunThreshold", 0)!, s, t);
        }
        Assert.Equal([0, 0, 0], Hit("Wisdom").Lost);
        var (lost, builtUp, with, at) = Hit("Arcane");
        Assert.InRange(lost[0], low, high);
        Assert.InRange(lost[1], low, high);
        Assert.Equal(0, lost[2]);
        // Its hit builds up stun as 71 of its size: active_skill_hit_damage_stun_multiplier_+%_final 7000.
        double plain = StunPoe2.StunDamage(lost[0], 0, physical: true, melee: false, byPlayer: true) * Poe2AilmentConstants.HeavyStunDamageScale;
        Assert.Equal(71, builtUp / plain, 0.01);
        // Not again for two and a half seconds.
        int Again(double t)
        {
            int left = with.MonsterLife(0);
            WornStats.Set(with, "_playerEnergyShield", 0);
            _ = ((IEnumerable<byte[]>)WornStats.Call(with, "ShieldDepleted", t)!).ToList();
            return left - with.MonsterLife(0);
        }
        Assert.Equal(0, Again(at + 2.4));
        Assert.InRange(Again(at + 2.6), low, high);
    }

    [Theory]
    [InlineData("shock", Poe2DamageType.Lightning)]
    [InlineData("chill", Poe2DamageType.Cold)]
    public void A_shock_or_chill_is_reflected(string ailment, Poe2DamageType type)
    {
        if (!Ready) return;
        string buff = ailment == "shock" ? "shocked" : "chilled";
        (bool Player, bool Monster, bool Other) After(string stat, int value, int roll)
        {
            var (s, t) = Bench.Enter(new Bench.Scene("made", new Dictionary<string, int> { ["base_maximum_life"] = 20_000 },
                Foe: new(5000, type, new Dictionary<string, int> { ["shock_chance_+%"] = 100_000 })), new Dictionary<string, int> { [stat] = value });
            s.DebuffRandom = new Hundred(roll);
            int life = s.PlayerLife;
            for (double end = t + 6; t < end && s.PlayerLife == life;) t = Bench.Play(s, t, t + 1 / 30.0);
            Assert.True(s.PlayerLife < life);
            bool On(uint id) => (bool)WornStats.Call(s, "HasBuff", id, buff, t)!;
            if (ailment == "chill" && On(s.MonsterId(1))) Assert.Equal((double)WornStats.Get(s, "_playerChill")! / 100, s.MonsterChillSlow(1, t), 1e-6);
            return (On(s.PlayerId), On(s.MonsterId(1)), On(s.MonsterId(0)));
        }
        Assert.Equal((true, false, false), After($"reflect_{ailment}s", 0, 0));
        Assert.Equal((true, true, false), After($"reflect_{ailment}s", 1, 99));
        Assert.Equal((true, true, false), After($"reflect_{ailment}s_%_chance", 50, 49));
        Assert.Equal((true, false, false), After($"reflect_{ailment}s_%_chance", 50, 50));
    }

    [Fact]
    public void The_client_is_told_the_runes_only_with_the_switch()
    {
        if (!Ready) return;
        string[] Told(bool on)
        {
            var (s, t) = WithRunes(new("made"), "Cold", "Rage");
            _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ShowMasterwork", t, false)!).Count();      // told at the entry already
            s.MasterworkBuff = on;
            return [.. ((IEnumerable<byte[]>)WornStats.Call(s, "ShowMasterwork", t, true)!).Select(Convert.ToHexString)];
        }
        Assert.Empty(Told(false));
        var told = Told(true);
        Assert.Equal(2, told.Length);
        Assert.EndsWith("00000002" + "00000000" + "00000000", told[0]);
        Assert.EndsWith("0007" + "00" + "0200" + "0100" + "1500", told[1]);
    }

    // ---- Vision's curses ----

    static readonly (string Buff, string Effect, (string, int)[] Stats)[] Curses =
    [
        (InstanceSessionPoe2.EnfeebleCurse, "EnfeeblePlayer", [("damage_+%_final_from_enfeeble", -20)]),
        (InstanceSessionPoe2.TemporalChainsCurse, "TemporalChainsPlayer", [("action_speed_+%_final_from_temporal_chains", -15), ("buff_time_passed_+%_other_than_temporal_chains", -25)]),
        (InstanceSessionPoe2.VulnerabilityCurse, "VulnerabilityPlayer", [("base_total_armour_-", 700)]),
        (InstanceSessionPoe2.ElementalWeaknessCurse, "ElementalWeaknessPlayer", [("elemental_resistance_%_from_curse", -24)]),
        (InstanceSessionPoe2.DespairCurse, "DespairPlayer", [("base_chaos_damage_resistance_%", -18)]),
    ];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_monsters_curse_is_reflected_at_its_own_strength(int which)
    {
        if (!Ready) return;
        var (buff, effect, stats) = Curses[which];
        double[] Of(InstanceSessionPoe2 s, int i, double t) => [s.MonsterDamageMore(i, t), s.MonsterActionSpeed(i, t), s.CursedArmour(i, t),
            s.MonsterResistance(i, Poe2DamageType.Cold, t), s.MonsterResistance(i, Poe2DamageType.Chaos, t)];
        (InstanceSessionPoe2 Session, double At) Cursed(int reflects)
        {
            var (s, t) = Bench.Enter(new Bench.Scene("made", Targets: [new(), new(X: 230)]), new Dictionary<string, int> { ["reflect_curses"] = reflects, ["curse_effect_on_self_+%"] = -50 });
            _ = s.CursePlayer(buff, 8, stats, t, s.MonsterId(1)).ToList();
            return (s, t);
        }
        var (without, at) = Cursed(0);
        Assert.Equal([buff], without.PlayerCurses(at));
        Assert.Empty(without.MonsterDebuffs(1, at));
        var plain = Of(without, 1, at);

        var (with, t) = Cursed(1);
        Assert.Equal([buff], with.PlayerCurses(t));
        Assert.Equal([effect], with.MonsterDebuffs(1, t));
        Assert.Empty(with.MonsterDebuffs(0, t));
        Assert.True((bool)WornStats.Call(with, "HasBuff", with.MonsterId(1), buff, t)!);
        var expected = plain.ToArray();
        int value = stats[0].Item2;
        expected[which] = which switch { 0 or 1 => plain[which] * (1 + value / 100.0), _ => plain[which] + value };
        var now = Of(with, 1, t);
        for (int k = 0; k < now.Length; k++) Assert.Equal(expected[k], now[k], 1e-6);
        Bench.Play(with, t, t + 7.8);
        Assert.Equal([effect], with.MonsterDebuffs(1, t + 7.8));
        Bench.Play(with, t + 7.8, t + 8.2);
        Assert.Empty(with.MonsterDebuffs(1, t + 8.2));
        Assert.False((bool)WornStats.Call(with, "HasBuff", with.MonsterId(1), buff, t + 8.2)!);
    }

    [Fact]
    public void A_reflected_auras_curse_ends_with_the_players()
    {
        if (!Ready) return;
        IReadOnlyList<string> After(double seconds)
        {
            var (s, t) = Bench.Enter(new Bench.Scene("made", Targets: [new(), new(X: 230)]), new Dictionary<string, int> { ["reflect_curses"] = 1 });
            _ = s.CursePlayer(Curses[0].Buff, seconds, Curses[0].Stats, t, s.MonsterId(1)).ToList();
            Assert.Equal(["EnfeeblePlayer"], s.MonsterDebuffs(1, t));
            _ = s.RemovePlayerCurses(1, t).ToList();
            Assert.Empty(s.PlayerCurses(t));
            return s.MonsterDebuffs(1, t);
        }
        Assert.Empty(After(double.PositiveInfinity));
        Assert.Equal(["EnfeeblePlayer"], After(8));
    }

    [Fact]
    public void Only_the_rune_reflects_curses_and_a_curse_without_a_monster_is_not_reflected()
    {
        if (!Ready) return;
        IReadOnlyList<string> After(string rune, bool named)
        {
            var (s, t) = WithRunes(new("made", Targets: [new(), new(X: 230)]), rune);
            _ = s.CursePlayer(Curses[0].Buff, 8, Curses[0].Stats, t, named ? s.MonsterId(1) : 0).ToList();
            Assert.Single(s.PlayerCurses(t));
            return [.. s.MonsterDebuffs(0, t), .. s.MonsterDebuffs(1, t)];
        }
        Assert.Equal(["EnfeeblePlayer"], After("Vision", true));
        Assert.Empty(After("Vision", false));
        Assert.Empty(After("Wisdom", true));
    }

    // ---- What the other rules make of the runes ----

    static void Ail(InstanceSessionPoe2 s, double t, Poe2DamageType type, int damage)
    {
        Func<string, int> none = _ => 0;
        Func<string, bool> no = _ => false;
        _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ApplyHitAilments", InstanceGemsPoe2.GemSkillId(0), none, no,
            WornStats.Call(s, "GemModifiers", InstanceGemsPoe2.GemSkillId(0)), 0, new List<(Poe2DamageType, int)> { (type, damage) }, t, true)!).ToList();
    }

    [Theory]
    [InlineData("Toxic", 0.34, true, false)]
    [InlineData("Toxic", 0.36, false, false)]     // 35 % chance
    [InlineData("Gasp", 0.34, false, true)]
    [InlineData("Prismatic", 0.34, false, true)]
    [InlineData("Wisdom", 0.34, false, false)]
    public void Cold_damage_poisons_or_ignites_with_the_rune(string rune, double roll, bool poisons, bool ignites)
    {
        if (!Ready) return;
        var (s, t) = WithRunes(new("made"), rune);
        s.AilmentRandom = new Rolls(roll);
        Ail(s, t, Poe2DamageType.Cold, 100_000_000);
        bool On(string buff) => (bool)WornStats.Call(s, "HasBuff", s.MonsterId(0), buff, t)!;
        Assert.Equal((poisons, ignites), (On("poison"), On("ignited")));
        Assert.Equal(poisons || ignites, s.MonsterSpellDot(0) > 0);
    }

    [Fact]
    public void Opulent_raises_the_rarity_of_what_a_kill_drops()
    {
        if (!Ready) return;
        int Rarity(string rune)
        {
            var (s, t) = WithRunes(new("made", Heavy.ToDictionary(x => x.Item1, x => x.Item2), Weapon: Mace, Targets: [new(Life: 1)]), rune);
            s.Handle(PresetWorldPoe2.UseOn(Poe2StartingSkills.WeaponAttackId, s.MonsterId(0), 205, 200), t);
            for (double end = t + 4; t < end && s.LastDrop is null;) t = Bench.Play(s, t, t + 1 / 30.0);
            return s.LastDrop!.ItemRarity;
        }
        Assert.Equal(0, Rarity("Wisdom"));
        Assert.Equal(Poe2ItemFind.Together(Poe2ItemFind.PlayerRarityFactor(80), 0, 0), Rarity("Opulent"));
    }

    [Fact]
    public void Momentum_halves_the_slows_on_the_player()
    {
        if (!Ready) return;
        int Slow(string rune)
        {
            var (s, t) = WithRunes(new("made"), rune);
            _ = s.HinderPlayer(t).ToList();
            return s.PlayerMovementSlow(t);
        }
        int plain = Slow("Wisdom");
        Assert.NotEqual(0, plain);
        Assert.Equal(plain / 2, Slow("Momentum"));
    }

    [Theory]
    [InlineData(MonsterRarity.Rare, 100, 99, true)]
    [InlineData(MonsterRarity.Rare, 50, 49, true)]
    [InlineData(MonsterRarity.Rare, 50, 50, false)]
    [InlineData(MonsterRarity.Rare, 0, 0, false)]
    [InlineData(MonsterRarity.Magic, 100, 0, false)]
    public void A_rare_monster_slain_by_an_attack_leaves_one_modifier_for_twenty_seconds(MonsterRarity rarity, int chance, int roll, bool gains)
    {
        if (!Ready || !ItemWorldPoe2.Ready) return;
        Poe2MonsterRarity.Mod Affix(string id, string stat, int value) => new(id, 1, id, true, 1, [], [(stat, value, value)], [], false);
        var monster = ItemWorldPoe2.Dummies(null, (205, 200))[0];
        monster = monster with
        {
            Object = monster.Object with { Rarity = rarity, Life = 1 },
            Rolled = new(rarity, [], [], new Dictionary<string, int>()) { Affixes = [Affix("Speed", "base_movement_velocity_+%", 30), Affix("Strong", "physical_damage_+%", 40)] },
        };
        var s = ItemWorldPoe2.World([], monsters: [monster]);
        Assert.True(s.Arrange("wear", 0.01, Mace).Result.Ok);
        s.Tick(0.5);
        string[] ids = ["base_movement_velocity_+%", "physical_damage_+%"];
        int[] Now() { var bag = (Dictionary<string, int>)WornStats.Call(s, "PassiveStatBag")!; return [.. ids.Select(id => bag.GetValueOrDefault(id))]; }
        var before = Now();
        string Gained() => string.Join(" ", Now().Zip(before, (a, b) => a - b));
        s.BonusPlayerStats["gain_1_rare_monster_mods_on_kill_for_20_seconds_%"] = chance;
        s.BonusPlayerStats["global_always_hit"] = 1;
        s.DebuffRandom = new Hundred(roll);
        var (damage, seconds) = ItemWorldPoe2.Attack(s, 1);
        Assert.Equal(1, damage);
        double t = 1 + seconds;
        Assert.False(s.MonsterAlive(0));
        s.Tick(t += 0.05);
        Assert.Contains(Gained(), gains ? ["30 0", "0 40"] : new[] { "0 0" });
        s.Tick(t + 19.8);
        Assert.Equal(gains, Gained() != "0 0");
        s.Tick(t + 20.2);
        Assert.Equal("0 0", Gained());
    }

    [Theory]
    [InlineData("all_damage_can_chill_ignite_shock", true)]
    [InlineData("all_damage_can_ignite", false)]
    public void All_damage_chills_ignites_and_shocks(string stat, bool chillsAndShocks)
    {
        if (!Ready) return;
        (double Chill, bool Shocked, bool Ignited) After(int value)
        {
            var scene = new Bench.Scene("made", new[] { NoCrit, ("shock_chance_+%", 100_000), ("ignite_chance_+%", 100_000) }.Concat(Heavy).ToDictionary(x => x.Item1, x => x.Item2),
                Weapon: Mace, Targets: [new(Life: 20_000)]);
            var use = Bench.Strike(scene, new Dictionary<string, int> { [stat] = value }, null, after: 0.05);
            bool On(string buff) => (bool)WornStats.Call(use.Session, "HasBuff", use.Session.MonsterId(0), buff, use.At)!;
            return (use.Session.MonsterChillSlow(0, use.At), On("shocked"), On("ignited"));
        }
        Assert.Equal((0, false, false), After(0));
        var all = After(1);
        Assert.Equal(chillsAndShocks, all.Chill > 0);
        Assert.Equal(chillsAndShocks, all.Shocked);
        Assert.True(all.Ignited);
    }
}
