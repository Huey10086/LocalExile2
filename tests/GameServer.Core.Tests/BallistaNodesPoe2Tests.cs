using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The passives of ballistas (InstanceSessionPoe2.Ballistas.cs), with the real game data.</summary>
public class BallistaNodesPoe2Tests
{
    const string Artillery = "ArtilleryBallistaPlayer", Siege = "SiegeBallistaPlayer", Cannon = "MetaMortarCannonPlayer", Grenade = "ExplosiveGrenadePlayer";

    static bool Here => Ready && HasBolts;

    internal static InstanceSessionPoe2 Placed(string gem, params (string Stat, int Value)[] stats)
    {
        var s = Supported([gem], gem == Cannon ? Grenade : null, 1, 1, Still(250, 200));
        foreach (var (stat, value) in stats) s.BonusPlayerStats[stat] = value;
        s.Tick(0.5);
        Use(s, 1, 2, x: 15);
        Assert.Single(s.MinionIds);
        return s;
    }

    // The same with critical hits, which the combat rules bring.
    static double Rolled(string gem, params (string Stat, int Value)[] stats)
    {
        var s = Placed(gem, stats);
        s.CombatRules = s.OffenceCalc = true;
        return SkillsMercenaryPoe2Tests.Watch(s, 2, 11, 1)[0].Life;
    }

    static List<Loss> Hits(string gem, params (string Stat, int Value)[] stats) => SkillsMercenaryPoe2Tests.Watch(Placed(gem, stats), 2, 11, 1);

    [Theory]
    [InlineData(Artillery)]
    [InlineData(Siege)]
    [InlineData(Cannon)]
    public void A_ballistas_damage_counts_with_the_other_increases(string gem)
    {
        if (!Here) return;
        (string, int) never = ("critical_strike_chance_+%", -100);
        double plain = Hits(gem, never)[0].Life, with = Hits(gem, never, ("ballista_damage_+%", 40))[0].Life, any = Hits(gem, never, ("damage_+%", 40))[0].Life;
        Assert.True(with > plain * 1.2);
        Assert.Equal(any, with, 1.0);
    }

    [Theory]
    [InlineData(Artillery)]
    [InlineData(Siege)]
    [InlineData(Cannon)]
    public void A_ballistas_critical_hits_deal_more(string gem)
    {
        if (!Here) return;
        (string, int) always = ("critical_strike_chance_+%", 1_000_000);
        double plain = Rolled(gem, always), with = Rolled(gem, always, ("ballista_critical_damage_+%", 50));
        // Each of its two types, physical and fire, is rounded down: under two points of the hit that is doubled; the roll itself is whole.
        double bare = Rolled(gem, ("critical_strike_chance_+%", -100));
        Assert.InRange(plain, 2 * bare - 1, 2 * (bare + 2));
        // A critical hit deals twice the damage: half as much bonus again is a quarter more of the hit.
        Assert.Equal(1.25, with / plain, 0.01);
    }

    [Theory]
    [InlineData(Artillery)]
    [InlineData(Siege)]
    [InlineData(Cannon)]
    public void A_ballistas_critical_chance_counts_with_the_other_increases(string gem)
    {
        if (!Here) return;
        // The increases add up: 100 % less than nothing is left of the chance, and as much again brings it back.
        double never = Rolled(gem, ("critical_strike_chance_+%", -100)), sure = Rolled(gem, ("critical_strike_chance_+%", 1_000_000));
        Assert.Equal(sure, Rolled(gem, ("critical_strike_chance_+%", -100), ("ballista_critical_hit_chance_+%", 1_000_100)), 1.0);
        Assert.True(sure > never * 1.9);
    }

    // What adds to the limit of every totem or ballista adds to each ballista's.
    [Theory]
    [InlineData(Cannon, "number_of_additional_totems_allowed", 1, 2)]
    [InlineData(Cannon, "additional_ballista_totems_allowed", 1, 2)]
    [InlineData(Cannon, "additional_ballista_totems_allowed", 0, 1)]
    [InlineData(Siege, "number_of_additional_totems_allowed", 1, 2)]
    public void A_ballista_stands_as_often_as_the_limit_allows(string gem, string stat, int added, int stand)
    {
        if (!Here) return;
        var s = Placed(gem, (stat, added));
        for (double t = 2; t < 9; t += 1 / 60.0) s.Tick(t);      // the cannon waits for its own cooldown and its grenade's
        Use(s, 9, 10, x: -15);
        Assert.Equal(stand, s.MinionIds.Count());
    }

    // The Mortar Cannon's grenades cost what they cost the player; the bolts of the others are free.
    [Theory]
    [InlineData(Cannon)]
    [InlineData(Siege)]
    [InlineData(Artillery)]
    public void A_ballistas_shots_cost_what_their_skill_costs(string gem)
    {
        if (!Here) return;
        List<int> Paid(int efficiency)
        {
            var s = Placed(gem, ("skills_used_by_totem_mana_cost_efficiency_+%", efficiency), ("base_mana_cost_-%", 0));
            WornStats.Set(s, "_playerMana", 5000);
            var paid = new List<int>();
            for (double t = 2; t < 11; t += 1 / 60.0)
            {
                int held = s.PlayerMana;
                s.Tick(t);
                if (s.PlayerMana < held) paid.Add(held - s.PlayerMana);
            }
            return paid;
        }
        int cost = gem == Cannon ? PresetWorldPoe2.Gems.Gems.First(g => g.Effect.Id == Grenade).At(1)!.Combat!.Mana : 0;
        var (plain, half) = (Paid(0), Paid(100));
        Assert.Equal(cost > 0, plain.Count > 0);
        Assert.All(plain, p => Assert.Equal(cost, p));
        Assert.All(half, p => Assert.Equal((int)Math.Round(cost / 2.0, MidpointRounding.AwayFromZero), p));
        Assert.Equal(plain.Count, half.Count);
    }

    [Theory]
    [InlineData(Artillery, 4)]
    [InlineData(Siege, 0)]
    public void A_ballista_attacks_faster(string gem, int salvo)
    {
        if (!Here) return;
        double Between(int faster)
        {
            var hits = Hits(gem, ("ballista_attack_speed_+%", faster));
            if (salvo > 0) return hits[salvo].At - hits[0].At;
            // Every salvo's first bolt comes down on the enemy: the time of the whole series, by the starts of its actions.
            var s = Placed(gem, ("ballista_attack_speed_+%", faster));
            var starts = new List<double>();
            for (double t = 2; t < 10; t += 0.005)
                if (s.Tick(t).Any(m => m is [0x01, 0xC8, ..] && BitConverter.ToUInt32([m[5], m[4], m[3], m[2]]) == s.MinionIds.First())) starts.Add(t);
            Assert.True(starts.Count > 1);
            return starts[1] - starts[0];
        }
        Assert.Equal(1.5, Between(0) / Between(50), 0.03);
    }

    [Fact]
    public void A_ballista_pins_more()
    {
        if (!Here) return;
        double Pin(int more)
        {
            var s = Placed(Artillery, ("ballista_hit_damage_immobilisation_multiplier_+%", more), ("critical_strike_chance_+%", -100));
            for (double t = 2; t < 8 && s.MonsterPinShare(0) == 0; t += 0.005) s.Tick(t);
            return s.MonsterPinShare(0);
        }
        Assert.True(Pin(0) > 0);
        // The gem's own 600 % is a factor beside it (active_skill_pins_as_though_dealt_damage_+%_final).
        Assert.Equal(1.6, Pin(60) / Pin(0), 0.005);
    }

    [Theory]
    [InlineData(Siege)]
    [InlineData(Cannon)]
    public void A_ballista_stuns_more(string gem)
    {
        if (!Here) return;
        double Stun(int more)
        {
            var s = Placed(gem, ("ballista_hit_damage_immobilisation_multiplier_+%", more), ("critical_strike_chance_+%", -100));
            for (double t = 2; t < 10 && s.MonsterStunShare(0) == 0; t += 0.005) s.Tick(t);
            return s.MonsterStunShare(0);
        }
        Assert.True(Stun(0) > 0);
        Assert.Equal(1.6, Stun(60) / Stun(0), 0.01);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public void One_more_ballista_stands(int more, int stand)
    {
        if (!Here) return;
        var s = InFight([Artillery, Siege], 1, 1, Still(390, 390));
        s.BonusPlayerStats["additional_ballista_totems_allowed"] = more;
        s.Tick(0.5);
        for (int k = 0; k < 4; k++) Use(s, 1 + k, 2 + k, x: k % 2 == 0 ? 15 : -15, skill: InstanceGemsPoe2.GemSkillId(k % 2));
        Assert.Equal(stand, s.MinionIds.Count());
    }
}
