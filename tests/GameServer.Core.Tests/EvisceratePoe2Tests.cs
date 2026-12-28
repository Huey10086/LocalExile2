using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Eviscerate's kill zone (InstanceSessionPoe2.KillZone.cs) at its first and last gem level.</summary>
public class EvisceratePoe2Tests
{
    const string Eviscerate = "EvisceratePlayer";

    static InstanceSessionPoe2 World(int level, int charges, IReadOnlyList<Poe2Monster> monsters, string? second = null)
    {
        string sword = Base(3);
        var s = Fight(Eviscerate, level, 0, monsters, wear: second is null ? [sword] : [sword, second]);
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        s.GainCharges(ChargeTypePoe2.Frenzy, charges, 0.9);
        return s;
    }

    static double Seconds(InstanceSessionPoe2 s) => 1 / (PresetWorldPoe2.Items[Base(3)].Weapon!.AttackMs is var ms ? 1000.0 / ms * 1.4 : 1);

    // Three strikes for each Frenzy Charge, the first after the opening animation; each deals 5 % more for every one before it.
    [Theory]
    [Trait("Confirms", Eviscerate)]
    [InlineData(1, 1, 0.65)]
    [InlineData(20, 1, 2.65)]
    [InlineData(1, 3, 0.65)]
    [InlineData(20, 3, 2.65)]
    public void It_strikes_three_times_for_each_charge_ever_harder(int level, int charges, double share)
    {
        if (!Ready) return;
        var s = World(level, charges, [Still(206, 200)]);
        var hits = Hits(s, 1, 5, 1, target: 0);
        Assert.Equal(3 * charges, hits.Count);
        double weapon = WeaponMean(Base(3)) + 10_000, time = Seconds(s), start = hits[0].At - 1, each = (hits[^1].At - hits[0].At) / (hits.Count - 1);
        for (int k = 0; k < hits.Count; k++) Assert.InRange(hits[k].Life / (weapon * share * (1 + 0.05 * k)), 0.995, 1.005);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 5));
        // The opening takes a whole attack, a strike a 5.8th of one.
        Assert.InRange(start, time, time * (1 + 1 / 5.8) + 0.05);
        Assert.InRange(each, time / 5.8 - 0.02, time / 5.8 + 0.02);
    }

    // A killing blow gives one, two or three more by rarity.
    [Theory]
    [Trait("Confirms", Eviscerate)]
    [InlineData(1, MonsterRarity.Normal, 1)]
    [InlineData(20, MonsterRarity.Normal, 1)]
    [InlineData(1, MonsterRarity.Magic, 2)]
    [InlineData(20, MonsterRarity.Rare, 3)]
    [InlineData(1, MonsterRarity.Unique, 3)]
    public void A_kill_prolongs_it(int level, MonsterRarity rarity, int more)
    {
        if (!Ready) return;
        // The first strike goes to the named one and kills it; the others to the one that lives.
        var s = World(level, 1, [Still(206, 200, life: 1, rarity: rarity), Still(190, 200)]);
        Hits(s, 1, 5, 2, target: 0);
        var struck = Struck(s);
        Assert.Equal(3 + more, struck.Count);
        Assert.Equal(0, struck[0]);
        Assert.All(struck.Skip(1), i => Assert.Equal(1, i));
    }

    // Enemies within six metres of where it began; ten per cent further for each kill, a hundred at most.
    [Theory]
    [Trait("Confirms", Eviscerate)]
    [InlineData(1, 0)]
    [InlineData(20, 0)]
    [InlineData(1, 3)]
    [InlineData(20, 12)]
    public void Its_zone_grows_with_each_kill(int level, int dying)
    {
        if (!Ready) return;
        double radius = InstanceSessionPoe2.AreaCells(60) * (1 + Math.Min(100, 10 * dying) / 100.0);
        foreach (bool inside in new[] { true, false })
        {
            // Past the tenth kill the far one would be struck before the others are dead.
            int kills = inside ? Math.Min(10, dying) : dying;
            // The dying ones first, then one at the zone's edge.
            var s = World(level, 1, [.. Enumerable.Range(0, kills).Select(k => Still(204 + k % 4 * 4, 194 + k / 4 * 4, life: 1)), Still(200 - (int)(radius + (inside ? -1 : 5)), 200)]);
            Hits(s, 1, 8, kills + 1, target: kills > 0 ? 0 : null, aim: kills > 0 ? null : (5, 0));
            var struck = Struck(s);
            Assert.Equal(kills, struck.Count(i => i < kills));
            Assert.Equal(inside, struck.Contains(kills));
            Assert.Equal(inside ? 3 + kills : kills, struck.Count);
        }
    }

    // The rarer an enemy, the likelier it is struck; each strike takes a quarter off, never below ten.
    [Fact]
    [Trait("Speed", "Slow")]
    [Trait("Confirms", Eviscerate)]
    public void A_rarer_enemy_is_struck_more_often_and_each_strike_makes_it_less_likely()
    {
        if (!Ready) return;
        int unique = 0, all = 0, again = 0;
        for (Seed = 0; Seed < 200; Seed++)
        {
            var s = World(1, 1, [Still(206, 200, rarity: MonsterRarity.Unique), Still(194, 200)]);
            for (int n = 0; n < Seed; n++) WornStats.Call(s, "NextActionSequence", s.PlayerId);
            Hits(s, 1, 4, 2, aim: (0, 5));
            var struck = Struck(s);
            Assert.Equal(3, struck.Count);
            all++;
            if (struck[0] == 0) { unique++; if (struck[1] == 0) again++; }
        }
        Seed = 0;
        Assert.InRange(unique / (double)all, 100 / 110.0 - 0.07, 100 / 110.0 + 0.07);
        Assert.InRange(again / (double)unique, 75 / 85.0 - 0.08, 75 / 85.0 + 0.08);
    }

    [Theory]
    [Trait("Confirms", Eviscerate)]
    [InlineData(1)]
    [InlineData(20)]
    public void It_needs_a_charge_gains_none_and_ends_where_it_began(int level)
    {
        if (!Ready) return;
        var none = World(level, 0, [Still(206, 200)]);
        Assert.Empty(Hits(none, 1, 4, 1, target: 0));
        var s = World(level, 2, [Still(230, 200), Still(170, 200)]);
        double time = Seconds(s);
        Hits(s, 1, 1 + time + 0.2, 2, aim: (0, 5));
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, 1 + time + 0.2);
        Assert.Equal(0, s.Charges(ChargeTypePoe2.Frenzy, 1 + time + 0.2));
        Run(s, 1 + time + 0.2, 5);
        Assert.Equal(6, Struck(s).Count);
        Assert.Equal((200, 200), s.Walk.Cell(5));
        s.GainCharges(ChargeTypePoe2.Frenzy, 1, 5);
        Assert.Equal(1, s.Charges(ChargeTypePoe2.Frenzy, 5));
    }

    static IReadOnlyList<int> Struck(InstanceSessionPoe2 s) =>
        (IReadOnlyList<int>)typeof(InstanceSessionPoe2).GetProperty("KillZoneStruck", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;
}
