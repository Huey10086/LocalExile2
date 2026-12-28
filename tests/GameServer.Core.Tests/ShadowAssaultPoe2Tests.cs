using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Shadow Assault: the final strike leaves a Shade that dashes on, and the other Shades repeat the dash at the target.</summary>
public class ShadowAssaultPoe2Tests
{
    // Three strikes at the first monster without a pause, and the world run on.
    static List<(double At, byte[] Message)> Assault(InstanceSessionPoe2 s, double at, double seconds = 3)
    {
        double End() => (((uint, int, double End)?)typeof(InstanceSessionPoe2).GetField("_comboStrike",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(s))!.Value.End;
        var sent = new List<(double, byte[])>();
        double t = at;
        for (int k = 0; k < 3; k++)
        {
            sent.AddRange(s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), 206, 200), t).Select(m => (t, m)));
            Assert.Equal(k, s.ComboPart);
            sent.AddRange(s.Handle(Release, t + 0.01).Select(m => (t, m)));
            double end = End();
            sent.AddRange(Run(s, t + 0.02, end));
            t = end + 0.01;
        }
        sent.AddRange(Run(s, t, at + seconds));
        return sent;
    }

    [Theory]
    [Trait("Confirms", "ShadowAssaultPlayer")]
    [InlineData(1, 20)]
    [InlineData(20, 1533)]
    public void The_final_strike_leaves_a_Shade_that_dashes_through_what_stands_behind(int level, int life)
    {
        if (!Ready) return;
        // One in reach, one far behind it on the line, one as far to the side.
        var s = Fight("ShadowAssaultPlayer", level, [Still(206, 200), Still(240, 200), Still(200, 240)]);
        Run(s, 0.1, 0.5);
        var sent = Assault(s, 0.5);
        var shade = Assert.Single(s.Shades(3.5));
        Assert.Equal(life, shade.Life);
        Assert.InRange(shade.Cell.X, 240, 270);
        Assert.True(Lost(s, 0) > Lost(s, 1), $"{Lost(s, 0)} {Lost(s, 1)}");
        Assert.True(Lost(s, 1) > 0);
        Assert.Equal(0, Lost(s, 2));
        Assert.Contains(sent, m => InstanceSkillsPoe2.ActionStarted(shade.Id, 0, 0, 0, 0, Slot(), 0x400).AsSpan(0, 6).SequenceEqual(m.Message.AsSpan(0, Math.Min(6, m.Message.Length))));
    }

    // base_melee_dash_range 60 and the step of 10, less one.
    [Theory]
    [InlineData(10, 60, 1, 69)]
    [InlineData(10, 60, 0.8, 69)]
    [InlineData(10, 60, 2, 64)]
    public void A_dash_goes_its_full_way(int step, int range, double speed, double cells) => Assert.Equal(cells, InstanceSessionPoe2.ShadeDashCells(step, range, speed));

    [Fact]
    public void The_other_Shades_repeat_the_dash_at_the_target()
    {
        if (!Ready) return;
        double First(bool twice)
        {
            var s = Fight("ShadowAssaultPlayer", 20, [Still(206, 200)]);
            Run(s, 0.1, 0.5);
            Assault(s, 0.5);
            double one = Lost(s, 0);
            if (!twice) return one;
            Assault(s, 3.5);
            Assert.Equal(2, s.Shades(6.5).Count);
            return Lost(s, 0) - one;
        }
        double once = First(false), again = First(true);
        // The second use has one dash more.
        Assert.True(again > once * 1.1, $"{once} {again}");
    }

    // Shares of the weapon's damage: each of the three strikes 40 % and 125 %, the Shade's dash 90 % and 281 %.
    [Theory]
    [Trait("Confirms", "ShadowAssaultPlayer")]
    [InlineData(1, 0.40, 0.90)]
    [InlineData(20, 1.25, 2.81)]
    public void The_strikes_and_the_dash_deal_their_shares_of_the_weapons_damage(int level, double strike, double dash)
    {
        if (!Ready) return;
        const int Runs = 60;
        double near = 0, far = 0;
        try
        {
            for (Seed = 0; Seed < Runs; Seed++)
            {
                var s = Fight("ShadowAssaultPlayer", level, [Still(206, 200), Still(240, 200)]);
                Run(s, 0.1, 0.5);
                Assault(s, 0.5);
                near += Lost(s, 0) / Runs;
                far += Lost(s, 1) / Runs;
            }
        }
        finally { Seed = 0; }
        double weapon = WeaponMean(Base(1));
        Assert.InRange(far / weapon, dash * 0.87, dash * 1.13);
        Assert.InRange(near / weapon, (3 * strike + dash) * 0.9, (3 * strike + dash) * 1.1);
    }
}
