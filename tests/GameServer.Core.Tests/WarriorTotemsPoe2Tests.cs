using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The Warrior's totems in a fight (InstanceSessionPoe2.WarriorTotems.cs). The player stands at (200, 200).</summary>
public class WarriorTotemsPoe2Tests
{
    const string Shockwave = "ShockwaveTotemPlayer", Earthquake = "EarthquakePlayer";

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    static double Set(int level, int set) =>
        1 + PresetWorldPoe2.Gems.Triggered("ShockwaveTotemQuakePlayer")!.At(level)!.Combat!.Sets!.First(s => s.Set == set).Multiplier / 10_000.0;

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_shockwave_totem_slams_and_makes_jagged_ground_erupt(int level)
    {
        if (!Ready) return;
        InstanceSessionPoe2 World() => Fight(Shockwave, level, 0, [Still(212, 200), Still(200, 222)], wear: [Base(5)], others: (Earthquake, 1));
        var plain = Hits(World(), 1, 6, 2, aim: (10, 0));
        var slams = plain.Where(h => h.Monster == 0).ToList();
        Assert.True(slams.Count > 1);
        Assert.All(slams, h => Near(slams[0].Life, h.Life));

        // The first enemy stands on jagged ground, the second does not.
        var s = World();
        double impact = Hits(s, 1, 2.5, 2, slot: 1, aim: (10, 0)).Where(h => h.Monster == 0).Sum(h => h.Life);
        Assert.True(impact > 0);
        Assert.Equal(0.6, s.MonsterOnJagged(0, 2.5), 3);
        Assert.Equal(1, s.MonsterOnJagged(1, 2.5));
        var erupts = Hits(s, 2.5, 5, 2, aim: (10, 0));
        Near(slams[0].Life * (1 + Set(level, 1) / Set(level, 0)), erupts.First(h => h.Monster == 0).Life);
        Near(slams[0].Life, erupts.First(h => h.Monster == 1).Life);
    }

    // Placing it costs the gem's 30 of level 20, and so does each slam, by the efficiency of skills used by totems.
    [Theory]
    [InlineData(0, 0, 30)]
    [InlineData(50, 0, 20)]
    [InlineData(0, 50, 20)]
    [InlineData(60, 40, 15)]
    public void The_player_pays_for_each_slam(int mana, int all, int each)
    {
        if (!Ready) return;
        var paid = Paid(mana, all, 5000);
        Assert.Equal(30, paid[0]);
        Assert.True(paid.Count > 3);
        Assert.All(paid.Skip(1), p => Assert.Equal(each, p));
        Assert.Equal([30], Paid(mana, all, 30 + each - 1));       // short of a point: it stands and does nothing
    }

    // What left the player's mana, one after another; nothing comes back meanwhile.
    static List<int> Paid(int mana, int all, int has)
    {
        var s = Fight(Shockwave, 20, 0, [Still(212, 200)], wear: [Base(5)]);
        s.BonusPlayerStats["skills_used_by_totem_mana_cost_efficiency_+%"] = mana;
        s.BonusPlayerStats["skills_used_by_totem_cost_efficiency_+%"] = all;
        s.BonusPlayerStats["no_inherent_mana_regeneration"] = 1;
        s.Tick(0.5);
        s.Arrange("mana", 0.6, "off");
        WornStats.Set(s, "_playerMana", has);
        s.Handle(PresetWorldPoe2.UseAt(Slot(), 10, 0), 1);
        s.Handle(Release, 1.05);
        var paid = new List<int>();
        int held = has;
        for (double t = 1.05; t < 9; t += 1 / 60.0)
        {
            if (s.PlayerMana < held) paid.Add(held - s.PlayerMana);
            held = s.PlayerMana;
            s.Tick(t);
        }
        return paid;
    }

    [Theory]
    [InlineData(1, 0, 12)]
    [InlineData(20, 0, 12)]
    [InlineData(1, 20, 16)]
    [InlineData(20, 20, 16)]
    public void The_shockwave_totems_quality_is_a_longer_life(int level, int quality, double seconds)
    {
        if (!Ready) return;
        var s = Fight(Shockwave, level, quality, [Still(212, 200)], wear: [Base(5)]);
        Hits(s, 1, 5, 1, aim: (10, 0));
        Assert.Single(s.MinionIds);
        double t = 5;
        for (; s.MinionIds.Count > 0 && t < 40; t += 0.05) s.Tick(t);
        Assert.InRange(t, 1 + seconds, 2.3 + seconds);
        var two = Fight(Shockwave, level, quality, [Still(212, 200)], wear: [Base(5)]);
        Hits(two, 1, 4, 1, aim: (10, 0));
        Hits(two, 4, 7, 1, aim: (-10, 0));
        Assert.Single(two.MinionIds);       // "Limit 1 Totem"
    }
}
