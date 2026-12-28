using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Shades (InstanceSessionPoe2.Shades.cs): life, duration, limit, their end, and that they are no minions.</summary>
public class ShadesPoe2Tests
{
    const string Effect = "ShadowAssaultPlayer";

    static InstanceSessionPoe2 World(int level = 1)
    {
        var s = Fight(Effect, level, [Still(400, 400)]);
        Run(s, 0.1, 0.2);
        return s;
    }

    static List<byte[]> Make(InstanceSessionPoe2 s, double now, int x = 210) => [.. s.CreateShade(Slot(), (x, 200), now)];

    // The client's own calculator gave 161 for 100, 15 and 40 (0x14272e430).
    [Theory]
    [InlineData(100, 0, 15, 40, 161)]
    [InlineData(20, 0, 0, 0, 20)]
    [InlineData(20, 10, 0, 0, 120)]
    public void Life_is_the_skills_own_and_a_share_of_the_players(int own, int percent, int increased, int final, int life) =>
        Assert.Equal(life, ShadesPoe2.Life(own, percent, 1000, increased, final));

    [Theory]
    [InlineData(0, 6)]
    [InlineData(15000, 15)]
    public void Six_seconds_unless_the_skill_has_its_own(int own, double seconds)
    {
        Assert.Equal(seconds, ShadesPoe2.Seconds(own, 0, 0, 1), 6);
        Assert.Equal(seconds * 1.5 * 1.2, ShadesPoe2.Seconds(own, 0, 50, 1.2), 6);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void A_Shade_has_its_gem_levels_life_and_goes_after_six_seconds(int level)
    {
        if (!Ready) return;
        var s = World(level);
        Make(s, 1);
        var shade = Assert.Single(s.Shades(1));
        Assert.Equal(Gem(Effect).At(level)!.Combat!.Sets![0].Stats["skill_shade_base_maximum_life"], shade.Life);
        Run(s, 1, 6.9);
        Assert.Single(s.Shades(6.9));
        var sent = Run(s, 6.9, 7.1);
        Assert.Empty(s.Shades(7.1));
        Assert.Contains(sent, m => m.Message.SequenceEqual(InstanceProtocolPoe2.RemoveObject(shade.Id)));
    }

    [Fact]
    public void The_fourth_drives_the_oldest_out_and_the_limit_can_grow()
    {
        if (!Ready) return;
        var s = World();
        for (int i = 0; i < 4; i++) Make(s, 1 + i * 0.1, 210 + i);
        Assert.Equal([211, 212, 213], s.Shades(1.4).Select(x => x.Cell.X));
        s.BonusPlayerStats["base_number_of_shades_limit_+"] = 1;
        Make(s, 1.5, 214);
        Assert.Equal(4, s.Shades(1.5).Count);
    }

    [Fact]
    public void Shades_are_no_minions_and_leave_no_corpse()
    {
        if (!Ready) return;
        var s = World();
        s.BonusPlayerStats["minion_maximum_life_+%"] = 100;
        s.BonusPlayerStats["minion_duration_+%"] = 100;
        Make(s, 1);
        Assert.Equal(20, Assert.Single(s.Shades(1)).Life);
        Run(s, 1, 7.1);
        Assert.Empty(s.Shades(7.1));
        Assert.Empty((System.Collections.ICollection)typeof(InstanceSessionPoe2).GetField("_minionCorpses", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!);
    }
}
