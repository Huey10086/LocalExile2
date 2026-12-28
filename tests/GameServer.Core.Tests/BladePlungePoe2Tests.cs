using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Blade Plunge (InstanceSessionPoe2.BladePlunge.cs) with the real game data, at the first and last level.</summary>
public class BladePlungePoe2Tests
{
    static InstanceSessionPoe2 Duelist(int level, params Poe2Monster[] monsters) => Fight("BladePlungePlayer", level, monsters, CharacterClass.Duelist);

    [Fact]
    public void Three_fissures_share_the_turn_and_seek_blades()
    {
        var free = BladePlungePoe2.Ways((20, 0), 3, []);
        Assert.Equal([(1000, 0), (-500, 866), (-500, -866)], free);
        // One blade in the first share, one too far in the second.
        Assert.Equal([(30, 20), (-500, 866), (-500, -866)], BladePlungePoe2.Ways((20, 0), 3, [(30, 20), (-50, 50)]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_plunge_leaves_three_blades_that_explode_when_the_channel_ends(int level)
    {
        if (!Ready) return;
        // Beside the player; at the first fissure's end, out of its line.
        var s = Duelist(level, Still(200, 208), Still(280, 208));
        Use(s, 1, 3.4, 20, hold: 9);
        Assert.Equal(3, s.BuriedBlades.Count);
        Assert.Contains((280, 200), s.BuriedBlades);
        Assert.True(Lost(s, 0) > 0);
        double before = Lost(s, 1);
        Assert.True(before > 0);   // the blade coming up
        s.Handle(Release, 3.4);
        Run(s, 3.4, 4.2);
        Assert.Empty(s.BuriedBlades);
        Assert.True(Lost(s, 1) > before);
    }

    // "Channelling for an additional attack time": 150 % more damage (the same rolls apart from the hit's own spread).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_longer_channel_makes_the_explosion_far_stronger(int level)
    {
        if (!Ready) return;
        // Let go as soon as the blades have come up (their own hit is 50 ms later), or after a long channel.
        double Blast(bool wait)
        {
            double sum = 0;
            for (int n = 0; n < 6; n++)
            {
                var s = Duelist(level, Still(280, 208));
                double t = 1 + n * 0.01;
                s.Handle(PresetWorldPoe2.UseAt(Slot(), 20, 0), t);
                for (; s.BuriedBlades.Count < 3 && t < 4; t += 1 / 60.0) s.Tick(t);
                Assert.Equal(3, s.BuriedBlades.Count);
                double until = wait ? 4.4 : t + 0.1;
                Run(s, t, until);
                double before = Lost(s, 0);
                Assert.Equal(3, s.BuriedBlades.Count);
                s.Handle(Release, until);
                Run(s, until, until + 1.5);
                Assert.Empty(s.BuriedBlades);
                sum += Lost(s, 0) - before;
            }
            return sum;
        }
        Assert.InRange(Blast(true) / Blast(false), 1.9, 3.2);
    }

    [Fact]
    public void It_lets_go_by_itself_after_four_seconds()
    {
        if (!Ready) return;
        var s = Duelist(1);
        Use(s, 1, 4.5, 20, hold: 9);
        Assert.Equal(3, s.BuriedBlades.Count);
        Run(s, 4.5, 7);
        Assert.Empty(s.BuriedBlades);
    }
}
