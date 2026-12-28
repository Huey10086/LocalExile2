using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Inevitable Agony: a quarter of what hits deal within 12 seconds is lost again, at the end or as soon as that kills.</summary>
[Trait("Confirms", Agony)]
public class InevitableAgonyPoe2Tests
{
    const string Agony = "InevitableAgonyPlayer", Buff = "curse_pain_synchronisation";

    // The first stands where the skill is aimed, the second out of its area; an Ice Nova reaches both.
    static InstanceSessionPoe2 World(int level, int life = Life)
    {
        var s = Fight(Agony, level, [Still(215, 200, life), Still(180, 200)], others: "IceNovaPlayer");
        s.BonusPlayerStats["damage_+%"] = 99_900;                   // a thousand times, so that whole numbers say enough
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        return s;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_quarter_of_the_hits_is_lost_when_it_ends(int level)
    {
        if (!Ready) return;
        var s = World(level);
        Use(s, 1, 3, 15, target: 0);
        Assert.Equal(0, Lost(s, 0));
        Assert.True(s.HasBuff(s.MonsterId(0), Buff, 3));
        Assert.False(s.HasBuff(s.MonsterId(1), Buff, 3));
        Use(s, 3, 12.9, 20, slot: 1);
        double hits = Lost(s, 0), other = Lost(s, 1);
        Assert.True(hits > 1000);
        Assert.True(other > 0);
        Run(s, 12.9, 14.5);
        Assert.Equal(hits * 1.25, Lost(s, 0), 1.0);
        Assert.Equal(other, Lost(s, 1));
        Assert.False(s.HasBuff(s.MonsterId(0), Buff, 14.5));
    }

    [Theory]
    [InlineData(1.2, true)]
    [InlineData(1.3, false)]
    public void It_ends_at_once_when_what_it_tracked_kills(double lives, bool dies)
    {
        if (!Ready) return;
        int Left(int life, bool agony)
        {
            var s = World(20, life);
            if (agony) Use(s, 1, 3, 15, target: 0); else Run(s, 1, 3);
            Use(s, 3, 6, 20, slot: 1);
            return s.MonsterLife(0);
        }
        int life = (int)((Life - Left(Life, true)) * lives);
        Assert.Equal(!dies, Left(life, true) > 0);
        Assert.True(Left(life, false) > 0);
    }

    // The life that the hits leave is one and a half times what was tracked: damage over time takes the rest, or not enough of it.
    [Theory]
    [InlineData(0.7, true)]
    [InlineData(0.3, false)]
    public void It_ends_at_once_when_damage_over_time_leaves_no_more_than_it_tracked(double burnt, bool dies)
    {
        if (!Ready) return;
        InstanceSessionPoe2 Hit(int life, bool agony)
        {
            var s = World(20, life);
            if (agony) Use(s, 1, 3, 15, target: 0); else Run(s, 1, 3);
            Use(s, 3, 6, 20, slot: 1);
            return s;
        }
        int hits = Life - Hit(Life, true).MonsterLife(0), tracked = hits / 4;
        int After(bool agony)
        {
            var s = Hit(hits + tracked * 3 / 2, agony);
            Assert.InRange(s.MonsterLife(0), tracked * 1.4, tracked * 1.6);
            WornStats.Call(s, "SpellAddDot", 0, "test:Physical", tracked * burnt, 7.0, 6.0);
            Run(s, 6, 8);
            return s.MonsterLife(0);
        }
        double left = tracked * (1.5 - burnt);
        Assert.InRange(After(false), left * 0.95, left * 1.05);
        if (dies) Assert.Equal(0, After(true)); else Assert.InRange(After(true), left * 0.95, left * 1.05);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resurrect_at_checkpoint_forgets_what_it_tracked(bool killed)
    {
        if (!Ready) return;
        var s = World(20);
        Use(s, 1, 3, 15, target: 0);
        Use(s, 3, 5, 20, slot: 1);
        Assert.True(Lost(s, 0) > 1000);
        Assert.True(s.HasBuff(s.MonsterId(0), Buff, 5));
        if (killed) WornStats.SetMonsterLife(s, 0, 0);
        foreach (string message in new[] { "01FF0001", "006C0000", "01FF0000" }) s.Handle(Convert.FromHexString(message), 5);   // from the menu
        Assert.False(s.HasBuff(s.MonsterId(0), Buff, 5));
        Assert.Equal(Life, s.MonsterLife(0));
        Run(s, 5, 15);
        Assert.Equal(Life, s.MonsterLife(0));
    }
}
