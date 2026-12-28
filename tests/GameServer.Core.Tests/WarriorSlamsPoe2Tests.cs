using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Boneshatter, Earthquake, Molten Forge and Rolling Slam in a fight, by the amounts their texts give
/// (InstanceSessionPoe2.WarriorSlams.cs), each against the same use without the part.</summary>
public class WarriorSlamsPoe2Tests
{
    const string Boneshatter = "BoneshatterPlayer", Earthquake = "EarthquakePlayer", Forge = "MoltenForgeFallPlayer", Rolling = "RollingSlamPlayer";

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    [Theory]
    [InlineData(1, MonsterRarity.Normal, 1)]
    [InlineData(20, MonsterRarity.Magic, 1)]
    [InlineData(1, MonsterRarity.Rare, 2)]
    [InlineData(20, MonsterRarity.Unique, 3)]
    public void Boneshatter_makes_a_shockwave_and_charges_of_a_primed_enemy_alone(int level, MonsterRarity rarity, int charges)
    {
        if (!Ready) return;
        InstanceSessionPoe2 World() => Fight(Boneshatter, level, 0, [Still(206, 200, rarity: rarity), Still(214, 200)]);
        var plain = World();
        var strike = Assert.Single(Hits(plain, 1, 4, 2, target: 0));
        Assert.Equal((0, 0), (strike.Monster, plain.Charges(ChargeTypePoe2.Endurance, 4)));
        Assert.Equal(0, plain.MonsterStunShare(0));       // "Cannot cause Stun Buildup"

        var primed = World();
        Prime(primed, 0, 1);
        var hits = Hits(primed, 1, 4, 2, target: 0);
        Assert.Equal(charges, primed.Charges(ChargeTypePoe2.Endurance, 4));
        double wave = Share(Boneshatter, level, 1) / Share(Boneshatter, level, 0) * (rarity == MonsterRarity.Unique ? 1.5 : 1);
        Near(strike.Life * wave, hits.Where(h => h.Monster == 1).Sum(h => h.Life));
        Near(strike.Life * (1 + wave), hits.Where(h => h.Monster == 0).Sum(h => h.Life));
    }

    // The client draws the shockwave from an action of its own that the server names: TraumaStrike 0xb52, the strike's sequence, clone 2, then
    // 16 bytes: the place, the enemy, 0.
    [Fact]
    public void The_client_is_told_of_the_shockwave_of_a_primed_enemy_alone()
    {
        if (!Ready) return;
        // Withheld until the lab has tried it: the blow and the damage of its wave are the same without.
        var lives = new List<(int, int)>();
        foreach (var (prime, on) in ((bool, bool)[])[(true, true), (true, false), (false, true)])
        {
            var s = Fight(Boneshatter, 1, 0, [Still(206, 200), Still(214, 200)]);
            s.Untried = InstanceSessionPoe2.UntriedFrom(on ? "boneshatter_shockwave" : "-all");
            if (prime) Prime(s, 0, 1);
            var sent = Use(s, 1, 4, 6, target: 0).Select(m => m.Message).ToList();
            var waves = sent.Where(m => m[0] == 0x01 && m[1] == 0xfb).ToList();
            if (prime) lives.Add((s.MonsterLife(0), s.MonsterLife(1)));
            if (!prime || !on) { Assert.Empty(waves); continue; }
            var wave = Convert.ToHexString(Assert.Single(waves));
            string enemy = Convert.ToHexString(BitConverter.GetBytes(s.MonsterId(0)));
            Assert.StartsWith("01FB" + InstanceSessionPoe2.DefaultPlayerId.ToString("X8") + "00000000" + "00" + "0000" + "0B52" + Slot().ToString("X8"), wave);
            Assert.EndsWith("02" + "0010" + "CE000000" + "C8000000" + enemy + "00000000", wave);
            string sequence = wave[^42..^38];
            Assert.Contains(sent, m => m[0] == 0x01 && m[1] == 0xc8 && Convert.ToHexString(m).Contains(sequence));
        }
        Assert.Equal(lives[0], lives[1]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Boneshatters_quality_is_more_physical_damage(int level)
    {
        if (!Ready) return;
        double Hit(int quality) => Hits(Fight(Boneshatter, level, quality, [Still(206, 200)]), 1, 4, 1, target: 0).Sum(h => h.Life);
        Near(Hit(0) * 1.2, Hit(20), 0.06);
    }

    [Theory]
    [InlineData(1, 0, 2)]
    [InlineData(20, 0, 4)]
    [InlineData(1, 20, 4)]
    [InlineData(20, 20, 6)]
    public void Earthquake_slows_until_it_erupts_and_opens_no_more_than_its_limit(int level, int quality, int limit)
    {
        if (!Ready) return;
        var s = Fight(Earthquake, level, quality, [Still(210, 200)]);
        var one = Hits(s, 1, 4, 1, aim: (10, 0));
        var impact = Assert.Single(one);
        Assert.Equal(1, s.QuakePatches(Slot(), 4));
        Assert.Equal(0.6, s.MonsterOnJagged(0, 4), 3);
        var after = Assert.Single(Hits(s, 4, 8, 1));
        Assert.InRange(after.At - impact.At, 3.98, 4.05);      // "Detonation Time 4 seconds"
        Near(impact.Life * Share(Earthquake, level, 1) / Share(Earthquake, level, 0), after.Life);
        Assert.Equal(1, s.MonsterOnJagged(0, 8));
        Assert.Equal(0, s.QuakePatches(Slot(), 8));

        var many = Fight(Earthquake, level, quality, [Still(210, 200)]);
        many.BonusPlayerStats["attack_speed_+%"] = 400;
        many.Tick(0.2);
        var all = new List<(double At, int Monster, double Life)>();
        double t = 1;
        for (int k = 0; k < limit + 2; k++, t += 0.5) all.AddRange(Hits(many, t, t + 0.5, 1, aim: (10, 0)));
        Assert.Equal(limit, many.QuakePatches(Slot(), t));
        all.AddRange(Hits(many, t, t + 6, 1));
        Assert.Equal(limit + 2 + limit, all.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_molten_forges_anvil_falls_a_second_later_and_its_strikes_forge_the_weapon(int level)
    {
        if (!Ready) return;
        var anvil = PresetWorldPoe2.Gems.Triggered("MoltenForgeAnvilPlayer")!;
        double wave = 1 + anvil.At(level)!.Combat!.Sets!.First(x => x.Set == 1).Multiplier / 10_000.0;
        var s = Fight(Forge, level, 0, [Still(206, 210)], others: (Boneshatter, 1));
        s.AllGlides = false;     // each blow is aimed 6 cells ahead of him, where the anvil stands: he must not leave it
        var fall = Assert.Single(Hits(s, 1, 4, 1, aim: (6, 0)));
        Assert.True(fall.At > 2, $"{fall.At}");
        var stands = Assert.Single(s.StandingObjects);
        Assert.Equal(((206, 200), 6.0), (stands.Cell, stands.Left));
        Assert.InRange(stands.Until - fall.At, 9.95, 10.05);
        Assert.Equal(0, s.ForgedInFlame);

        // Strikes on it: a stack and a shockwave each, and the sixth hit is its last.
        double t = 4;
        for (int k = 1; k <= 6; k++, t += 0.9)
        {
            s.BonusPlayerStats["attack_speed_+%"] = 200;
            var shock = Hits(s, t, t + 0.9, 1, aim: (6, 0), slot: 1);
            Near(fall.Life * wave / Share(Forge, level, 0), shock.Sum(h => h.Life));
            Assert.Equal(k, s.ForgedInFlame);
            Assert.Equal(k == 6 ? 0 : 1, s.StandingObjects.Count);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void An_ignited_anvils_shockwave_gains_half_its_physical_damage_as_fire(int level)
    {
        if (!Ready) return;
        double Shock(bool ignited)
        {
            var s = Fight(Forge, level, 0, [Still(206, 210)], others: (Boneshatter, 1));
            Hits(s, 1, 4, 1, aim: (6, 0));
            if (ignited)
            {
                var o = ((System.Collections.IEnumerable)typeof(InstanceSessionPoe2).GetField("_standing", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s)!).Cast<object>().Single();
                o.GetType().GetField("IgnitedUntil")!.SetValue(o, 100.0);
            }
            return Hits(s, 4, 6, 1, aim: (6, 0), slot: 1).First().Life;
        }
        Near(Shock(false) * 1.5, Shock(true));
    }

    [Fact]
    public void A_burning_strike_ignites_the_anvil()
    {
        if (!Ready) return;
        double Until(int fire)
        {
            var s = Fight(Forge, 1, 0, [Still(206, 210)], others: (Boneshatter, 1));
            Hits(s, 1, 4, 1, aim: (6, 0));
            s.BonusPlayerStats["attack_minimum_added_fire_damage"] = s.BonusPlayerStats["attack_maximum_added_fire_damage"] = fire;
            Hits(s, 4, 5.5, 1, aim: (6, 0), slot: 1);
            return s.AnvilIgnitedUntil;
        }
        Assert.Equal(0, Until(0));
        Assert.InRange(Until(1000), 8, 11);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Rolling_slams_second_slam_deals_half_more_to_the_heavily_stunned(int level)
    {
        if (!Ready) return;
        List<(double At, int Monster, double Life)> Slams(bool stunned)
        {
            var s = Fight(Rolling, level, 0, [Still(212, 200)]);
            if (stunned && (StunPoe2.Poise)WornStats.Call(s, "PoiseOf", 0)! is var poise) (poise.Heavy, poise.StunnedUntil) = (true, 100);
            Assert.Equal(stunned, s.MonsterHeavyStunned(0, 2));
            return Hits(s, 1, 4, 1, aim: (12, 0));
        }
        var (free, held) = (Slams(false), Slams(true));
        Assert.Equal((2, 2), (free.Count, held.Count));
        Near(free[0].Life, held[0].Life);
        Near(free[0].Life * Share(Rolling, level, 2) / Share(Rolling, level, 1), free[1].Life);
        Near(free[1].Life * 1.5, held[1].Life);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Rolling_slams_quality_raises_the_stun_threshold_while_it_runs(int level)
    {
        if (!Ready) return;
        double At(int quality, double when)
        {
            var s = Fight(Rolling, level, quality, [Still(212, 200)]);
            Hits(s, 1, when, 1, aim: (12, 0));
            return (double)WornStats.Call(s, "PlayerStunThreshold", when)!;
        }
        Near(At(0, 1.3) * 2, At(20, 1.3), 0.001);
        Near(At(0, 6), At(20, 6), 0.001);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 0)]
    [InlineData(1, 20)]
    [InlineData(20, 20)]
    public void Armour_breaker_breaks_its_armour_and_knocks_back(int level, int quality)
    {
        if (!Ready) return;
        const string Breaker = "ArmourBreakerPlayer";
        var s = Fight(Breaker, level, quality, [Still(206, 200, rarity: MonsterRarity.Unique).With(armour: 5000), Still(206, 206).With(armour: 5000)], rules: true);
        const int armour = 5000;      // a unique enemy: common ones lose three times the amount, magic ones twice
        Assert.Equal(0, Assert.Single(Hits(s, 1, 4, 2, target: 0)).Monster);
        int broken = InstanceSessionPoe2.ArmourBreakAmount(level == 1 ? 3 : 4918, 0, 0, quality);      // "Breaks {0}% more Armour": 1 % a quality
        Assert.Equal(Math.Max(0, armour - broken), s.MonsterArmour(0, 4));
        Assert.Equal(broken >= armour, s.MonsterArmourFullyBroken(0, 4));
        Assert.Equal(206 + (int)Math.Round(Poe2Knockback.Cells(0)), s.MonsterCell(0, 4).X);      // the common knockback
        Assert.Equal(206, s.MonsterCell(1, 4).X);
    }
}
