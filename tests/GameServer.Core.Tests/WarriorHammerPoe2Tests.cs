using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;
using static GameServer.Core.Tests.WarriorWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Forge Hammer (InstanceSessionPoe2.WarriorHammer.cs). The player stands at (200, 200).</summary>
public class WarriorHammerPoe2Tests
{
    const string Hammer = "ForgeHammerPlayer", Cry = "InfernalCryPlayer";

    static void Near(double expected, double actual, double part = 0.02) => Assert.InRange(actual, expected * (1 - part), expected * (1 + part));

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void It_lodges_where_it_lands_and_comes_back_to_the_player(int level)
    {
        if (!Ready) return;
        var s = Fight(Hammer, level, 0, [Still(230, 200), Still(200, 210), Still(260, 200)]);
        var thrown = Assert.Single(Hits(s, 1, 4, 3, aim: (30, 0)));
        Assert.Equal(0, thrown.Monster);
        Assert.True(s.HammerLodged(4));
        // Used again on its cooldown: it hits round the player, and can be thrown at once.
        var back = Assert.Single(Hits(s, 4, 6, 3, aim: (30, 0)));
        Assert.Equal(1, back.Monster);
        Assert.False(s.HammerLodged(6));
        Near(thrown.Life * Share(Hammer, level, 2) / Share(Hammer, level, 0), back.Life);
        Assert.True(back.At - 4 < thrown.At - 1, "recalled faster than thrown");
        Assert.Equal(0, Assert.Single(Hits(s, 6, 9, 3, aim: (30, 0))).Monster);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(20, 0)]
    [InlineData(1, 20)]
    [InlineData(20, 20)]
    public void Its_cooldown_waits_for_the_hammer_and_the_quality_shortens_it(int level, int quality)
    {
        if (!Ready) return;
        var s = Fight(Hammer, level, quality, [Still(230, 200)]);
        double lodged = Assert.Single(Hits(s, 1, 4, 1, aim: (30, 0))).At;
        Hits(s, 4, lodged + 11.9, 1);
        Assert.True(s.HammerLodged(lodged + 11.9));
        Hits(s, lodged + 11.9, lodged + 12.1, 1);
        Assert.False(s.HammerLodged(lodged + 12.1));
        double wait = 8 / (1 + quality * 0.005);        // "increased Cooldown Recovery Rate": 0.5 % a quality
        Assert.Empty(Hits(s, lodged + 12 + wait - 0.3, lodged + 12 + wait - 0.2, 1, aim: (30, 0)));
        Hits(s, lodged + 12 + wait - 0.2, lodged + 12 + wait + 0.1, 1);
        Assert.Single(Hits(s, lodged + 12 + wait + 0.1, lodged + 12 + wait + 3, 1, aim: (30, 0)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_warcry_near_it_shatters_it_into_five_molten_fissures(int level)
    {
        if (!Ready) return;
        // The fissures leave it at (225, 200) every 72 degrees from the way it was thrown: one enemy on the first, one between two.
        var s = Fight(Hammer, level, 0, [Still(262, 200), Still(255, 222)], others: (Cry, 1));
        Assert.Empty(Hits(s, 1, 4, 2, aim: (25, 0)));
        Assert.Equal(0, s.MoltenFissures(4));
        var hit = Assert.Single(Hits(s, 4, 7, 2, aim: (1, 0), slot: 1));
        Assert.Equal(0, hit.Monster);
        Assert.Equal(5, s.MoltenFissures(7));
        Assert.False(s.HammerLodged(7));
        double strike = Hits(Fight(Hammer, level, 0, [Still(225, 200)]), 1, 4, 1, aim: (25, 0)).Sum(h => h.Life);
        Near(strike * Share(Hammer, level, 1) / Share(Hammer, level, 0), hit.Life);
        Assert.Equal(0, s.MoltenFissures(hit.At + 8.2));

        var far = Fight(Hammer, level, 0, [Still(262, 200)], others: (Cry, 1));
        Hits(far, 1, 3, 1, aim: (45, 0));
        Hits(far, 3, 6, 1, aim: (1, 0), slot: 1);
        Assert.True(far.HammerLodged(6));       // past the warcry's 40 cells
    }
}
