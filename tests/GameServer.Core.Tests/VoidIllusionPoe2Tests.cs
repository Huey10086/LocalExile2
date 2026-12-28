using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>Void Illusion (InstanceSessionPoe2.VoidIllusion.cs).</summary>
public class VoidIllusionPoe2Tests : SpiritKitPoe2
{
    const int VoidLife = 100_000_000;

    // One enemy that destroys the Shade, one at `x`; the player is worlds away from neither, but does not strike.
    static InstanceSessionPoe2 Voider(int level, int x = 215, bool on = true)
    {
        var s = Fight("ArmourBreakerPlayer", 1, on ? "VoidIllusionPlayer" : null, level, null, null, Still(300, VoidLife), Still(x, VoidLife));
        Even(s);
        return s;
    }

    [Theory]
    [Trait("Confirms", "VoidIllusionPlayer")]
    [InlineData(1, 3.50)]
    [InlineData(20, 12.68)]
    public void A_dodge_roll_leaves_a_Shade_that_explodes_when_an_enemy_destroys_it(int level, double share)
    {
        if (!Ready) return;
        var s = Voider(level);
        Roll(s, 2);
        var shade = Assert.Single(s.Shades(2.1));
        Assert.Equal(1, shade.Life);
        Assert.Equal(200, shade.Cell.X);                                     // where the roll began
        Assert.Equal(VoidLife, s.MonsterLife(1));
        HitIllusion(s, shade.Id, 1, 2.5);
        Run(s, 2.5, 2.6);
        Assert.Empty(s.Shades(2.6));
        var (low, high) = s.MainHandRange();
        Assert.InRange((VoidLife - s.MonsterLife(1)) / ((low + high) / 2.0 * share), 0.97, 1.03);
        Assert.Equal(VoidLife, s.MonsterLife(0));                            // out of its reach
        int once = s.MonsterLife(1);
        Run(s, 2.6, 3.5);
        Assert.Equal(once, s.MonsterLife(1));

        var more = With(Voider(level), ("damage_with_shades_+%", 100));      // on top of what the character has
        Roll(more, 2);
        HitIllusion(more, more.Shades(2.1)[0].Id, 1, 2.5);
        Run(more, 2.5, 2.6);
        Assert.True(VoidLife - more.MonsterLife(1) > (VoidLife - once) * 1.2);
    }

    [Theory]
    [Trait("Confirms", "VoidIllusionPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void The_explosion_reaches_thirty_units(int level)
    {
        if (!Ready) return;
        int farthest = 0;
        for (int x = 215; x < 245; x++)
        {
            var s = Voider(level, x);
            Roll(s, 2);
            HitIllusion(s, s.Shades(2.1)[0].Id, 1, 2.5);
            Run(s, 2.5, 2.6);
            if (s.MonsterLife(1) < VoidLife) farthest = x - 200;
        }
        Assert.InRange(farthest - 30 * Unit, 0, 4);                          // and the enemy's own size
    }

    [Theory]
    [Trait("Confirms", "VoidIllusionPlayer")]
    [InlineData(1)]
    [InlineData(20)]
    public void A_Shade_nobody_destroys_goes_after_two_seconds_without_an_explosion(int level)
    {
        if (!Ready) return;
        var s = Voider(level);
        Roll(s, 2);
        Run(s, 2.1, 3.9);
        Assert.Single(s.Shades(3.9));
        Run(s, 3.9, 4.2);
        Assert.Empty(s.Shades(4.2));
        Run(s, 4.2, 5);
        Assert.Equal(VoidLife, s.MonsterLife(1));
        var without = Voider(level, on: false);
        Roll(without, 2);
        Assert.Empty(without.Shades(2.1));
    }
}
