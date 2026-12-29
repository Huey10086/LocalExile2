using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Infernal, Fortifying and Seismic Cry in a fight, by the amounts their texts give (InstanceSessionPoe2.WarriorCries.cs).</summary>
[Collection(SharedState.Name)]
public class WarriorCriesPoe2Tests : SharedState
{
    const string Infernal = "InfernalCryPlayer", Fortifying = "FortifyingCryPlayer", Seismic = "SeismicCryPlayer",
        Boneshatter = "BoneshatterPlayer", Rolling = "RollingSlamPlayer", Charge = "ShieldChargePlayer";

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    static int Stat(string effect, int level, string stat) => Gem(effect).Effect.Stat(Gem(effect).At(level)!.Combat, 0, stat);

    [Fact]
    public void Seismic_Cry_tells_the_lab_what_it_hits_and_of_which_type()
    {
        if (!Ready) return;
        var s = Fight(Seismic, 20, 0, [Still(206, 200)], wear: [Base(5)]);
        var lines = new List<string>();
        s.MonsterTrace = lines.Add;
        double lost = Assert.Single(Hits(s, 1, 3, 1, aim: (1, 0))).Life;
        string hit = Assert.Single(lines, l => l.StartsWith("lab-hit ", StringComparison.Ordinal));
        Assert.StartsWith($"lab-hit {s.MonsterId(0)} by {Seismic} actor {s.PlayerId} ", hit);
        string part = Assert.Single(lines, l => l.StartsWith("lab-part ", StringComparison.Ordinal));
        double[] types = [.. part.Split(' ')[2..7].Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture))];
        Assert.InRange(types.Sum(), lost - 1, lost + 1);
        Assert.InRange(types[0], lost - 1, lost + 1);      // all of it physical
        Assert.True(lines.IndexOf(part) < lines.IndexOf(hit));
    }

    [Theory]
    [InlineData(1, 0, 30)]
    [InlineData(20, 0, 49)]
    [InlineData(1, 20, 40)]
    [InlineData(20, 20, 59)]
    public void Infernal_Cry_gives_the_next_melee_attack_its_share_as_fire(int level, int quality, int gain)
    {
        if (!Ready) return;
        List<(double At, int Monster, double Life)> Strikes(bool cry)
        {
            var s = Fight(Infernal, level, quality, [Still(206, 200)], wear: [Base(5)], others: (Boneshatter, 1));
            if (cry) Hits(s, 1, 3, 1, aim: (1, 0));
            Assert.Equal(cry ? 1 : 0, s.EmpoweredAttacks);
            var hits = Hits(s, 3, 5, 1, target: 0, slot: 1);
            hits.AddRange(Hits(s, 5, 7, 1, target: 0, slot: 1));
            return hits;
        }
        var (plain, cried) = (Strikes(false), Strikes(true));
        Assert.Equal((2, 2), (plain.Count, cried.Count));
        Near(plain[0].Life * (1 + gain / 100.0), cried[0].Life);
        Near(plain[1].Life, cried[1].Life);      // one attack for 10 Power
    }

    [Theory]
    [InlineData(1, MonsterRarity.Normal)]
    [InlineData(20, MonsterRarity.Normal)]
    [InlineData(1, MonsterRarity.Rare)]
    [InlineData(20, MonsterRarity.Rare)]
    public void A_destabilised_enemy_combusts_at_its_death(int level, MonsterRarity rarity)
    {
        if (!Ready) return;
        // Its corpse is 12 cells from the other one, inside the explosion's 16; the strike reaches the first alone.
        InstanceSessionPoe2 World() => Fight(Infernal, level, 0, [Still(206, 200, life: 1, rarity: rarity), Still(218, 200)], wear: [Base(5)], others: (Boneshatter, 1));
        var plain = World();
        Assert.Equal(0, Assert.Single(Hits(plain, 3, 5, 2, target: 0, slot: 1)).Monster);
        double strike = Assert.Single(Hits(Fight(Infernal, level, 0, [Still(206, 200)], wear: [Base(5)], others: (Boneshatter, 1)), 3, 5, 1, target: 0, slot: 1)).Life;

        var s = World();
        Hits(s, 1, 3, 2, aim: (1, 0));
        Assert.True(s.MonsterDestabilised(0, 3) && s.HasBuff(s.MonsterId(0), "infernal_cry", 3));
        Assert.False(s.HasBuff(s.PlayerId, "infernal_cry", 3));
        var hits = Hits(s, 3, 5, 2, target: 0, slot: 1);
        Assert.Equal((0, 1, 2), (hits[0].Monster, hits[1].Monster, hits.Count));
        Assert.InRange(hits[1].At - hits[0].At, 0.18, 0.24);
        double share = 1 + PresetWorldPoe2.Gems.Triggered("InfernalCryCorpseExplosionPlayer")!.At(level)!.Combat!.Sets![0].Multiplier / 10_000.0;
        int power = (int)Poe2FlaskRules.MonsterPower(rarity);
        Near(strike * share / Share(Boneshatter, 1, 0) * (1 + power / 10.0), hits[1].Life);

        var late = World();
        Hits(late, 1, 11, 2, aim: (1, 0));
        Assert.False(late.MonsterDestabilised(0, 11));      // "Destabilisation duration 8 seconds"
        Assert.Equal(0, Assert.Single(Hits(late, 11, 13, 2, target: 0, slot: 1)).Monster);
    }

    [Theory]
    [InlineData(1, MonsterRarity.Normal)]
    [InlineData(20, MonsterRarity.Normal)]
    [InlineData(1, MonsterRarity.Unique)]
    [InlineData(20, MonsterRarity.Unique)]
    public void Fortifying_Cry_guards_and_gives_shield_attacks_a_wave(int level, MonsterRarity rarity)
    {
        if (!Ready) return;
        InstanceSessionPoe2 World() => Fight(Fortifying, level, 0, [Still(206, 200, rarity: rarity) with { Variety = ItemWorldPoe2.ZombieBody }], wear: [Base(5), Base(12)], added: 0, others: [(Charge, 1), (Boneshatter, 1)]);
        int power = Poe2SkillKinds.Power(rarity);
        var s = World();
        double cry = 1, guarded = double.NaN, ended = double.NaN;
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 1, 0), cry);
        s.Handle(Release, 1.05);
        for (double t = 1.05; t < 7; t += 0.02)
        {
            s.Tick(t);
            if (double.IsNaN(guarded) && s.PlayerGuard(t) > 0)
            {
                guarded = t;
                Assert.Equal(Math.Min(2 * s.Sheet.MaximumLife, Stat(Fortifying, level, "shielding_cry_grant_X_guard_per_5_mp") * Math.Max(1, Math.Min(power, 20) / 5)), s.PlayerGuard(t));
            }
            else if (!double.IsNaN(guarded) && double.IsNaN(ended) && s.PlayerGuard(t) == 0) ended = t;
        }
        Assert.InRange(ended - guarded, 3.95, 4.05);
        int waves = Math.Max(1, Math.Min(power, 50) / 5);
        Assert.Equal(waves, s.EmpoweredAttacks);
        Hits(s, 7, 9, 1, target: 0, slot: 2);
        Assert.Equal(waves, s.EmpoweredAttacks);        // not a shield attack

        var plain = World();
        double Charged(InstanceSessionPoe2 w, double t) => Hits(w, t, t + 2, 1, aim: (6, 0), slot: 1, hold: 0.4).Sum(h => h.Life);
        double with = Charged(s, 9), without = Charged(plain, 9);
        Assert.Equal(waves - 1, s.EmpoweredAttacks);
        var wave = PresetWorldPoe2.Gems.Triggered("FortifyingCryShockwavePlayer")!.At(level)!.Combat!.Sets![0];
        var (armour, _) = ((int, int))WornStats.Call(s, "OffHandDefences")!;
        Assert.True(armour > 0);
        double low = level == 1 ? 3 : 85, high = level == 1 ? 5 : 128;
        double expected = (low + 5 * armour / 15 + high + 7 * armour / 15) / 2 * (1 + wave.Multiplier / 10_000.0);
        Assert.InRange(with - without, expected * 0.9 - 2, expected * 1.1 + 2);
    }

    [Theory]
    [InlineData(1, MonsterRarity.Normal, 1)]
    [InlineData(20, MonsterRarity.Normal, 1)]
    [InlineData(1, MonsterRarity.Unique, 2)]        // one attack for every 10 of its 20 Power
    [InlineData(20, MonsterRarity.Unique, 2)]
    public void Intimidate_empowers_by_power_and_each_such_attack_sends_its_wave_out_once(int level, MonsterRarity rarity, int attacks)
    {
        if (!Ready) return;
        const string Intimidate = "IntimidatePlayer", Breaker = "ArmourBreakerPlayer";
        InstanceSessionPoe2 World() => Fight(Intimidate, level, 0, [Still(206, 200, rarity: rarity), Still(206, 207)], wear: [Base(5)], others: [(Breaker, 1)]);
        var (s, plain) = (World(), World());
        Hits(s, 1, 3, 2, aim: (1, 0));
        Assert.True(s.MonsterIntimidated(0, 3) && s.MonsterIntimidated(1, 3));
        Assert.Equal(attacks, s.EmpoweredAttacks);
        double strike = Assert.Single(Hits(plain, 3, 3.9, 2, target: 0, slot: 1)).Life;
        double share = 1 + PresetWorldPoe2.Gems.Triggered("TriggeredIntimidateShockwavePlayer")!.At(level)!.Combat!.Sets![0].Multiplier / 10_000.0;
        for (int k = 0; k < attacks; k++)
        {
            // The one beside is out of the strike's reach: it has the wave alone, and both take 10 % more.
            var hits = Hits(s, 3 + 2 * k, 3.9 + 2 * k, 2, target: 0, slot: 1);
            Near(strike / Share(Breaker, 1, 0) * share * 1.1, Assert.Single(hits, h => h.Monster == 1).Life);
        }
        Assert.Equal(0, s.EmpoweredAttacks);
        Assert.DoesNotContain(Hits(s, 3 + 2 * attacks, 3.9 + 2 * attacks, 2, target: 0, slot: 1), h => h.Monster == 1);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 0)]
    [InlineData(1, 20)]
    [InlineData(20, 20)]
    public void Seismic_Cry_stuns_the_primed_and_gives_slams_an_aftershock(int level, int quality)
    {
        if (!Ready) return;
        InstanceSessionPoe2 World(bool primed)
        {
            var s = Fight(Seismic, level, quality, [Still(212, 200, life: 100_000_000)], wear: [Base(5)], others: [(Rolling, 1), (Boneshatter, 1)]);
            if (primed) Prime(s, 0, 1);
            var cry = Hits(s, 1, 3, 1, aim: (1, 0));
            Assert.Single(cry);
            Assert.True(s.MonsterCell(0, 3).X > 212, "knocked back");
            Assert.Equal(primed ? 1 : 0, s.EmpoweredAttacks);
            return s;
        }
        var (plain, empowered) = (World(false), World(true));
        double t = 12;      // the heavy stun is over
        foreach (var s in new[] { plain, empowered }) Hits(s, 3, t, 1);
        Hits(empowered, t, t + 2, 1, target: 0, slot: 2);
        Assert.Equal(1, empowered.EmpoweredAttacks);        // a Strike is no Slam
        Hits(plain, t, t + 2, 1, target: 0, slot: 2);
        t += 4;
        var free = Hits(plain, t, t + 5, 1, target: 0, slot: 1);
        var shaken = Hits(empowered, t, t + 5, 1, target: 0, slot: 1);
        Assert.Equal(0, empowered.EmpoweredAttacks);
        Assert.Equal(2 * free.Count, shaken.Count);
        Near(free.Sum(h => h.Life) * (2 + quality * 0.5 / 100), shaken.Sum(h => h.Life));
    }

    // A Sunder's wave hits an enemy once, whichever of its pieces reach it, and so does its aftershock. Beside it without the rule. From ten
    // cells on: nearer ones are behind her when the slam's step is over, for nothing stops her here.
    [Fact]
    public void The_aftershock_of_a_wave_hits_each_enemy_once()
    {
        if (!Ready) return;
        double Struck(int away, int chance)
        {
            var s = Fight("SunderPlayer", 20, 0, [Still(200 + away, 200, life: 100_000_000)], wear: [Base(5)]);
            s.BonusPlayerStats["your_slam_aftershock_chance_%"] = chance;
            return Hits(s, 1, 6, 1, target: 0).Sum(h => h.Life);
        }
        string Table() => string.Join(" ", Enumerable.Range(5, 11).Select(k => (Plain: Struck(2 * k, 0), Again: Struck(2 * k, 100), Twice: Struck(2 * k, 200)))
            .Select(x => FormattableString.Invariant($"{x.Again / x.Plain:0.0}/{x.Twice / x.Plain:0.0}")));
        string with = Table();
        InstanceSessionPoe2.WaveAftershockOnce = false;
        try { string without = Table(); if (without == with || with.Split(' ').Any(x => x != "2.0/3.0")) Assert.Fail($"{with} | without {without}"); }
        finally { InstanceSessionPoe2.WaveAftershockOnce = true; }
    }

    [Fact]
    public void An_attack_refused_for_its_mana_leaves_the_cry_for_the_next_one()
    {
        if (!Ready) return;
        (List<(double At, int Monster, double Life)> Hits, int Left) Strikes(bool refused)
        {
            var s = Fight(Infernal, 1, 0, [Still(206, 200)], wear: [Base(5)], others: (Boneshatter, 1));
            Hits(s, 1, 3, 1, aim: (1, 0));
            Assert.Equal(1, s.EmpoweredAttacks);
            if (refused)
            {
                s.Arrange("mana", 3, "off");
                WornStats.Set(s, "_playerMana", 0);
                s.BonusPlayerStats["base_mana_cost_+"] = 1000;
                Assert.Empty(Hits(s, 3, 5, 1, target: 0, slot: 1));
                Assert.Equal(1, s.EmpoweredAttacks);
                s.BonusPlayerStats.Remove("base_mana_cost_+");
                s.Arrange("mana", 5, "on");
            }
            var hits = Hits(s, 5, 7, 1, target: 0, slot: 1);
            hits.AddRange(Hits(s, 7, 9, 1, target: 0, slot: 1));
            return (hits, s.EmpoweredAttacks);
        }
        var (plain, after) = (Strikes(false), Strikes(true));
        Assert.Equal((2, 2), (plain.Hits.Count, after.Hits.Count));
        Assert.Equal(plain.Hits.Select(h => h.Life), after.Hits.Select(h => h.Life));
        Assert.True(after.Hits[0].Life > after.Hits[1].Life * 1.2);
        Assert.Equal((0, 0), (plain.Left, after.Left));
    }
}
