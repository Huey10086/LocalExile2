using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The crossbow bolts' own effects, Heat, the strikes with a sequence and the attacks that consume a shock or Power
/// Charges, at their first and last level (InstanceSessionPoe2.Bolts.cs, .ComboStrikes.cs). The bolts' tests need the gem
/// table with the bolts' effects (HasBolts).</summary>
public class SkillsEastBoltsPoe2Tests
{
    // The fight with the crossbow's bolts loaded: the ammunition skill's first use is the loading.
    static InstanceSessionPoe2 Loaded(string[] effects, int level, int seed, params Poe2Monster[] monsters)
    {
        var s = InFight(effects, level, seed, monsters);
        Use(s, 0.1, 4);
        return s;
    }

    static double Sum(IEnumerable<Loss> lost, int monster) => lost.Where(l => l.Monster == monster).Sum(l => (double)l.Life);

    // The client's draw (0x141d13d40): the same seed gives the same pellets, inside two deviations but for the fifth draw, round the aim.
    [Fact]
    public void A_burst_spreads_normally_round_the_aim_and_repeats_with_its_seed()
    {
        Poe2Projectiles.FireSeed Seed(int k) => new((ushort)k, 0, 0, 0, 7);
        var one = Poe2Projectiles.Burst((1, 0), 10, 3, 20, 0, 8, Seed(5));
        Assert.Equal(one, Poe2Projectiles.Burst((1, 0), 10, 3, 20, 0, 8, Seed(5)));
        Assert.NotEqual(one, Poe2Projectiles.Burst((1, 0), 10, 3, 20, 0, 8, Seed(6)));
        var angles = Enumerable.Range(1, 400).SelectMany(k => Poe2Projectiles.Burst((1, 0), 10, 0, 0, 0, 8, Seed(k))).Select(d => Math.Atan2(d.Y, d.X) * 180 / Math.PI).ToList();
        Assert.InRange(angles.Average(), -0.5, 0.5);
        Assert.True(angles.Count(a => Math.Abs(a) > 16.001) <= 2);
        Assert.InRange(Math.Sqrt(angles.Average(a => a * a)), 6.7, 7.4);               // 8 cut at two deviations: 0.880 x 8 = 7.04
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(1, 26)]
    [InlineData(20, 45)]
    public void Rapid_Shot_builds_heat_that_falls_and_that_Explosive_Grenade_consumes_for_fire(int level, int most)
    {
        if (!Ready || !HasBolts) return;
        Assert.Equal(most, BoltData("RapidShotPlayer", level, 0, "maximum_number_of_crossbow_heat_stacks"));
        var s = Loaded(["RapidShotAmmoPlayer", "ExplosiveGrenadePlayer"], level, 1, Still(225, 200));
        double t = 4;
        for (int shot = 1; shot <= 3; shot++, t += 0.5)
        {
            Use(s, t, t + 0.45, target: 0);
            Assert.Equal(shot, s.Heat(t + 0.45));
        }
        double last = 5;                                                             // the third bolt's use
        Assert.Equal(3, s.Heat(last + 3.99));
        Assert.Equal(2, s.Heat(last + 4.05));
        Assert.Equal(0, s.Heat(last + 4.35));
        int wants = Data("ExplosiveGrenadePlayer", level, 0, "consume_X_heat_on_skill_use");
        double Blast(int seed, bool hot)
        {
            var g = Loaded(["RapidShotAmmoPlayer", "ExplosiveGrenadePlayer"], level, seed, Still(225, 200));
            if (hot) for (int k = 0; k < wants; k++) Call(g, "HeatUp", PresetWorldPoe2.Gems.Triggered("RapidShotPlayer"), PresetWorldPoe2.Gems.Triggered("RapidShotPlayer")!.At(level)!.Combat, 3.9);
            if (hot) Assert.Equal(wants, g.Heat(4));
            var lost = Use(g, 4, 9, x: 25, monsters: 1, skill: InstanceGemsPoe2.GemSkillId(1));
            if (hot) Assert.Equal(0, g.Heat(4.5));
            return lost.Count == 0 ? 0 : lost.Max(l => l.Life);
        }
        double share = Data("ExplosiveGrenadePlayer", level, 0, "active_skill_all_damage_%_as_fire_if_heat_is_consumed") / 100.0;
        double ratio = Mean(k => Blast(k, true)) / Mean(k => Blast(k, false));
        Assert.InRange(ratio, (1 + share) * 0.9, (1 + share) * 1.1);
    }

    // Exposure lowers elemental resistances: neither the bolt's physical hit, nor what Riven Armour stores of it, nor the hit that
    // takes that takes more by it, whatever the Exposure Effect.
    [Fact]
    public void Exposure_raises_neither_Riven_Armour_nor_the_hit_that_takes_it()
    {
        if (!Ready || !HasBolts) return;
        var zombie = Attacker(225, 200);
        zombie = zombie with { LevelStats = zombie.LevelStats! with { Armour = 0, Evasion = 0 }, Variety = zombie.Variety! with { ArmourRatio = null } };
        (double First, double Riven, double Next, int Exposure) Fight(bool exposed)
        {
            var s = Loaded(["HighVelocityRoundsAmmoPlayer"], 20, 1, zombie);
            s.CombatRules = true;
            s.Arrange("life", 3.9, "on");              // the zombie kills between the shots else
            s.BonusPlayerStats["exposure_effect_+%"] = 20;
            FullyBreakArmour(s, 0, 100);
            if (exposed) Call(s, "ExposeMonster", 0, 20.0, 3.9, 50);
            double first = Sum(Use(s, 4, 4.9, target: 0, monsters: 1), 0), riven = s.MonsterRiven(0, 4.9);
            double next = Sum(Use(s, 5.5, 8.5, target: 0, monsters: 1), 0);              // reloads, when the shot was the last bolt
            if (next == 0) next = Sum(Use(s, 9, 9.9, target: 0, monsters: 1), 0);
            return (first, riven, next, s.MonsterExposure(0, Poe2DamageType.Fire, 5));
        }
        var (plain, under) = (Fight(false), Fight(true));
        Assert.Equal((0, 60), (plain.Exposure, under.Exposure));
        Assert.True(plain.First > 0 && plain.Riven > 0 && plain.Next > plain.Riven, $"{plain}");
        Assert.Equal((plain.First, plain.Riven, plain.Next), (under.First, under.Riven, under.Next));
    }

    // KeywordPopups RivenArmour: the time of the Fully Broken Armour "is refreshed when applied". It would have ended at 6 s.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Riven_Armour_starts_the_time_of_the_fully_broken_armour_anew(int level)
    {
        if (!Ready || !HasBolts) return;
        var s = Loaded(["HighVelocityRoundsAmmoPlayer"], level, 1, Attacker(225, 200));
        s.CombatRules = true;
        FullyBreakArmour(s, 0, 6);
        Use(s, 4, 4.9, target: 0, monsters: 1);
        Assert.True(s.MonsterRiven(0, 4.9) > 0);
        Assert.True(s.MonsterArmourFullyBroken(0, 4 + InstanceSessionPoe2.FullyBrokenSeconds));
        Assert.False(s.MonsterArmourFullyBroken(0, 4.9 + InstanceSessionPoe2.FullyBrokenSeconds));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void High_Velocity_Rounds_hits_broken_armour_harder_and_leaves_Riven_Armour(int level)
    {
        if (!Ready || !HasBolts) return;
        const string bolt = "HighVelocityRoundsPlayer";
        var zombie = Attacker(225, 200);                                             // level stats, so that its armour is reckoned with
        zombie = zombie with { LevelStats = zombie.LevelStats! with { Armour = 0, Evasion = 0 }, Variety = zombie.Variety! with { ArmourRatio = null } };
        (double Hit, double Riven, double Later) Fight(int seed, bool broken)
        {
            var s = Loaded(["HighVelocityRoundsAmmoPlayer"], level, seed, zombie);
            s.CombatRules = true;                                                    // armour and what breaks it count under these
            if (broken) FullyBreakArmour(s, 0, 100);
            var lost = Use(s, 4, 4.9, target: 0, monsters: 1);
            return (Sum(lost, 0), s.MonsterRiven(0, 4.9), s.MonsterRiven(0, 15));
        }
        Assert.Equal(0, Fight(1, false).Riven);
        // exploit_debuff_attack_damage_to_convert_to_magnitude_%: 5 % of the hit's physical damage before the broken armour's 25 % more.
        var riven = Fight(1, true);
        Assert.True(riven.Hit > 0);
        Assert.Equal(riven.Hit / (1 + InstanceSessionPoe2.FullyBrokenPhysicalTaken / 100.0) * BoltData(bolt, level, 1, "exploit_debuff_attack_damage_to_convert_to_magnitude_%") / 100, riven.Riven, 1.0);
        Assert.Equal(0, Fight(1, true).Later);                                       // base_skill_effect_duration 10000
        double broken = BoltShare(bolt, level, 1) / BoltShare(bolt, level, 0) * (1 + InstanceSessionPoe2.FullyBrokenPhysicalTaken / 100.0);
        double ratio = Mean(k => Fight(k, true).Hit) / Mean(k => Fight(k, false).Hit);
        Assert.InRange(ratio, broken * 0.9, broken * 1.1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Fragmentation_Rounds_shatters_a_frozen_monster(int level)
    {
        if (!Ready || !HasBolts) return;
        (double Beside, bool Frozen) Fight(bool frozen)
        {
            var s = Loaded(["FragmentationRoundsAmmoPlayer"], level, 1, Still(212, 200), Still(212, 214));
            if (frozen) Freeze(s, 0, 100);
            var lost = Use(s, 4, 4.9, target: 0, monsters: 2);
            return (Sum(lost, 1), s.IsMonsterFrozen(0, 4.9));
        }
        Assert.Equal((0.0, false), Fight(false));
        var shattered = Fight(true);
        Assert.True(shattered.Beside > 0);
        Assert.False(shattered.Frozen);
    }

    // The explosion's own share of the weapon (3.5 at level 1, 14.29 at level 20), on a monster no pellet reaches.
    [Fact]
    public void The_shatter_deals_its_own_share_of_the_weapon()
    {
        if (!Ready || !HasBolts) return;
        double Blast(int level) => Mean(seed =>
        {
            var s = Loaded(["FragmentationRoundsAmmoPlayer"], level, seed, Still(212, 200), Still(212, 214));
            Freeze(s, 0, 100);
            return Sum(Use(s, 4, 4.9, target: 0, monsters: 2), 1);
        });
        const string bolt = "FragmentationRoundsPlayer";
        double share = BoltShare(bolt, 20, 1) / BoltShare(bolt, 1, 1);
        Assert.InRange(Blast(20) / Blast(1), share * 0.9, share * 1.1);
    }

    [Theory]
    [InlineData(1, 7)]
    [InlineData(20, 11)]
    public void Escape_Shot_leaves_ice_fragments_that_detonate_once_a_monster(int level, int fragments)
    {
        if (!Ready || !HasBolts) return;
        var s = InFight("EscapeShotPlayer", level, 1, [.. Enumerable.Range(0, 9).Select(i => Still(220 + 8 * (i % 3), 192 + 8 * (i / 3)))]);
        int most = 0;
        double first = double.NaN;
        var lost = Use(s, 1, 6, target: 4, monsters: 9, each: t => { if (s.WaitingFragments > 0 && double.IsNaN(first)) first = t; most = Math.Max(most, s.WaitingFragments); });
        Assert.Equal(fragments, most);
        var late = lost.Where(l => l.At > first + 1).ToList();
        Assert.NotEmpty(late);
        Assert.All(late, l => Assert.InRange(l.At - first, 2.45, 2.55 + InstanceSessionPoe2.FragmentFuseMs / 1000.0));     // base_skill_detonation_time 2500, and what the client adds
        Assert.All(late.GroupBy(l => l.Monster), g => Assert.Single(g));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Siphoning_Strike_consumes_a_shock_for_a_shockwave_and_a_power_charge(int level)
    {
        if (!Ready) return;
        const string id = "SiphoningStrikePlayer";
        (double Struck, double Beside, int Charges, bool Shocked) Fight(int seed, bool shocked)
        {
            var s = InFight(id, level, seed, Still(206, 200), Still(206, 218));
            if (shocked) Shock(s, 0, 100);
            var lost = Use(s, 1, 1.9, target: 0, monsters: 2);
            return (Sum(lost, 0), Sum(lost, 1), s.Charges(ChargeTypePoe2.Power, 1.9), ShockUntil(s, 0) > 50);
        }
        var plain = Fight(1, false);
        Assert.Equal((0.0, 0), (plain.Beside, plain.Charges));
        var fed = Fight(1, true);
        Assert.Equal((1, false), (fed.Charges, fed.Shocked));
        double wave = Share(id, level, 1) / Share(id, level, 0);
        double ratio = Mean(k => Fight(k, true).Beside) / Mean(k => Fight(k, false).Struck);
        Assert.InRange(ratio, wave * 0.85, wave * 1.15);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Falling_Thunder_fires_three_projectiles_for_each_power_charge(int level)
    {
        if (!Ready) return;
        const string id = "FallingThunderPlayer";
        (int Volley, int Left, double Far) Fight(int charges)
        {
            var s = InFight(id, level, 1, Still(208, 200), Still(260, 200));
            if (charges > 0) s.GainCharges(ChargeTypePoe2.Power, charges, 0.9);
            int volley = 0;
            var shots = (System.Collections.ICollection)typeof(InstanceSessionPoe2).GetField("_skillProjectiles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!;
            var lost = Use(s, 1, 3, target: 0, monsters: 2, each: _ => volley = Math.Max(volley, shots.Count));
            return (volley, s.Charges(ChargeTypePoe2.Power, 3), Sum(lost, 1));
        }
        Assert.Equal((0, 0, 0.0), Fight(0));
        var one = Fight(1);
        var three = Fight(3);
        Assert.Equal((3, 0), (one.Volley, one.Left));
        Assert.Equal((9, 0), (three.Volley, three.Left));
        Assert.True(one.Far > 0 && three.Far > one.Far);
    }

    // A further set's own value adds to the one it inherits (Poe2Gems.Effect): the bolts' is_area_damage of -1 takes the slam's flag away.
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Falling_Thunders_bolts_are_no_area_damage(int level)
    {
        if (!Ready) return;
        Assert.Equal(-1, Gem("FallingThunderPlayer").At(level)!.Combat!.Sets!.First(s => s.Set == 1).Stats["is_area_damage"]);
        (double Slam, double Bolts) Fight(int area)
        {
            var s = InFight("FallingThunderPlayer", level, MiddleDice, Still(208, 200), Still(290, 200));
            s.BonusPlayerStats["area_damage_+%"] = area;
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            s.GainCharges(ChargeTypePoe2.Power, 1, 0.9);
            var by = new Dictionary<string, double>();
            s.MonsterTrace = line =>
            {
                if (!line.StartsWith("lab-hit ", StringComparison.Ordinal)) return;
                var life = line.Split(' ')[^1].Split("->");
                string part = line.Split(' ')[3];
                by.TryAdd(part, double.Parse(life[0]) - double.Parse(life[1]));
            };
            Use(s, 1, 3, target: 0, monsters: 2);
            return (by.GetValueOrDefault("FallingThunderPlayer"), by.GetValueOrDefault("FallingThunderProjectilePlayer"));
        }
        var (plain, wide) = (Fight(0), Fight(100));
        Assert.True(plain is { Slam: > 0, Bolts: > 0 } && Math.Abs(wide.Slam / plain.Slam - 2) < 0.05 && Math.Abs(wide.Bolts - plain.Bolts) <= 1, $"{plain} -> {wide}");
    }

    // "Deals up to 100% more Damage, based on the distance travelled", with 20 % quality up to 140 %. Even growth up to its dash range: inferred.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 0)]
    [InlineData(20, 20)]
    public void Rake_deals_more_the_further_it_dashed(int level, int quality)
    {
        if (!Ready) return;
        (double Hit, double Went) Fight(int away)
        {
            var s = Qualified(["RakePlayer"], null, quality, level, MiddleDice, Still(200 + away, 200));
            s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
            var lost = Use(s, 1, 2.5, target: 0, monsters: 1);
            return (lost.First().Life, s.Walk.Cell(2.5).X - 200);
        }
        var near = Fight(8);
        int most = Data("RakePlayer", level, 0, "base_additional_damage_from_distance_+%_final") + 2 * quality, range = Data("RakePlayer", level, 0, "base_melee_dash_range");
        foreach (int away in (int[])[25, 40, 50])
        {
            var far = Fight(away);
            double want = 1 + most / 100.0 * Math.Min(1, far.Went / range);
            Assert.True(near.Went <= 8 && far.Went > 10 && Math.Abs(far.Hit / near.Hit / (want / (1 + most / 100.0 * near.Went / range)) - 1) < 0.06, $"{near} -> {far} at {away}, wanted x{want:0.00}");
        }
    }

    [Theory]
    [InlineData("FallingThunderPlayer", ChargeTypePoe2.Power)]
    [InlineData("LightningSpearPlayer", ChargeTypePoe2.Frenzy)]
    [InlineData("ChannelledSandScourPlayer", ChargeTypePoe2.Frenzy)]
    [InlineData("BonestormPlayer", ChargeTypePoe2.Power)]
    [InlineData("WyvernFlameBreathPlayer", ChargeTypePoe2.Power)]
    public void Charge_Inhibitor_keeps_the_charges_a_skill_would_consume(string id, ChargeTypePoe2 type)
    {
        if (!Ready) return;
        int Left(string? support)
        {
            var s = Supported([id], support, 1, 1, Still(208, 200));
            s.GainCharges(type, 2, 0.9);
            Use(s, 1, 2, target: 0);
            return s.Charges(type, 2);
        }
        Assert.True(Left(null) < 2);
        Assert.Equal(2, Left("SupportChargeInhibitionPlayer"));
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("IceStrikePlayer", 1, 3)]
    [InlineData("IceStrikePlayer", 20, 3)]
    [InlineData("TempestFlurryPlayer", 1, 4)]
    [InlineData("TempestFlurryPlayer", 20, 4)]
    public void A_strike_with_a_sequence_goes_on_to_its_next_part_only_without_a_pause(string id, int level, int parts)
    {
        if (!Ready) return;
        double End(InstanceSessionPoe2 s) => (((uint, int, double End)?)typeof(InstanceSessionPoe2).GetField("_comboStrike",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s))!.Value.End;
        (List<int> Parts, List<double> Damage, List<int> Hits) Fight(int seed)
        {
            var s = InFight(id, level, seed, Still(206, 200));
            var seen = (new List<int>(), new List<double>(), new List<int>());
            double t = 1;
            for (int k = 0; k <= parts; k++)
            {
                s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 206, 200), t);
                double end = End(s);
                seen.Item1.Add(s.ComboPart);
                int life = (int)s.MonsterLife(0), hits = 0, before = life;
                for (double at = t; at < end; at += 0.005) { s.Tick(at); if ((int)s.MonsterLife(0) is var now && now != life) { hits++; life = now; } }
                seen.Item2.Add(before - life);
                seen.Item3.Add(hits);
                t = end + 0.01;
            }
            s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 206, 200), t + 1);
            Assert.Equal(0, s.ComboPart);                                            // a pause begins it anew
            s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 206, 200), End(s) + 0.5);
            Assert.Equal(1, s.ComboPart);                                            // one shorter than the client's 0.6 s does not
            return seen;
        }
        var one = Fight(1);
        Assert.Equal([.. Enumerable.Range(0, parts), 0], one.Parts);
        int final = Data(id, level, 0, "statset_index_for_final_animation_combo_index");
        double first = Mean(k => Fight(k).Damage[0]), last = Mean(k => Fight(k).Damage[parts - 1]);
        double share = Share(id, level, final) / Share(id, level, 0);
        Assert.InRange(last / first, share * 0.85, share * 1.15);
        if (id == "TempestFlurryPlayer") Assert.Equal(3, one.Hits[2]);               // "the third use strikes three times"
    }

    /// <summary>Sets a switch of the server (HitDebuffs), so it runs alone.</summary>
    [Collection(SharedState.Name)]
    public class BoltSwitchPoe2Tests
    {
        [Theory]
        [InlineData("IncendiaryShotAmmoPlayer", "IncendiaryShotPlayer", 1)]
        [InlineData("IncendiaryShotAmmoPlayer", "IncendiaryShotPlayer", 20)]
        [InlineData("PermafrostBoltsAmmoPlayer", "PermafrostBoltsPlayer", 1)]
        [InlineData("PermafrostBoltsAmmoPlayer", "PermafrostBoltsPlayer", 20)]
        public void A_burst_bolt_strikes_the_cone_behind_its_final_target(string ammo, string bolt, int level)
        {
            if (!Ready || !HasBolts) return;
            // As many monsters in a row as the bolt pierces, the final one, and one behind it that no bolt reaches.
            int pierced = level == 1 && bolt.StartsWith("Perma") ? 2 : bolt.StartsWith("Perma") ? 4 : 0;
            Poe2Monster[] row = [.. Enumerable.Range(0, pierced + 2).Select(i => Still(206 + 4 * i, 200))];
            int behind = pierced + 1;
            double Behind(bool on)
            {
                bool was = InstanceSessionPoe2.HitDebuffs;
                InstanceSessionPoe2.HitDebuffs = on;
                try { return Mean(k => Sum(Use(Loaded([ammo], level, k, row), 4, 4.9, target: 0, monsters: row.Length), behind), 20); }
                finally { InstanceSessionPoe2.HitDebuffs = was; }
            }
            double with = Behind(true), without = Behind(false);
            Assert.True(with > 3 * without && with > 0, $"{with} against {without}");
        }
    }
}
