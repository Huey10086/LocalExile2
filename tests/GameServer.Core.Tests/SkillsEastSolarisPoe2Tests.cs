using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Spear of Solaris (InstanceSessionPoe2.SpearOfSolaris.cs) at its first and last level.</summary>
public class SkillsEastSolarisPoe2Tests
{
    const string Solaris = "SpearOfSolarisPlayer";

    static InstanceSessionPoe2 Fight(int level, int seed, params (int X, int Y)[] at)
    {
        var s = InFight(Solaris, level, seed, [.. at.Select(c => Still(c.X, c.Y))]);
        s.FillGlory(0.9);
        return s;
    }

    static bool Burns(InstanceSessionPoe2 s, int i) => ((System.Collections.IList)Field(s, "_spellDots")!).Cast<object>()
        .Any(d => (int)d.GetType().GetField("Monster")!.GetValue(d)! == i && ((string)d.GetType().GetField("Key")!.GetValue(d)!).StartsWith("ignite", StringComparison.Ordinal));

    // "Jumping backwards": the root of its clip goes 431.16 units back (player-clips.json).
    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_throw_carries_the_player_back_as_far_as_its_clip_goes(int level)
    {
        if (!Ready || PresetWorldPoe2.Clips.ClassCount == 0) return;
        int Ends(bool clip)
        {
            var s = Fight(level, 1, (240, 200));
            s.ClipMoves = clip;
            Assert.NotEmpty(Use(s, 1, 6, x: 40, monsters: 1));
            Assert.Equal(200, s.Walk.Cell(6).Y);
            return s.Walk.Cell(6).X;
        }
        Assert.Equal(200, Ends(false));
        Assert.InRange(200 - Ends(true), (int)(431.16 / 10.87) - 1, (int)(431.16 / 10.87) + 1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void With_all_its_Glory_the_spear_lands_and_pulses_twenty_times_over_growing_ignited_ground(int level)
    {
        if (!Ready) return;
        int pulses = Data(Solaris, level, 1, "solaris_spear_number_of_pulses");
        double each = Data(Solaris, level, 1, "solaris_spear_pulse_delay_ms") / 1000.0, radius = InstanceSessionPoe2.AreaCells(Data(Solaris, level, 0, "active_skill_base_area_of_effect_radius"));
        (int, int)[] at = [(240, 200), (240, 200 + (int)radius - 2), (240, 200 + (int)(radius * 1.6)), (240, 200 + (int)(radius * 2) + 9)];
        var none = InFight(Solaris, level, 1, Still(240, 200));
        Assert.Empty(Use(none, 1, 4, x: 40, monsters: 1));

        var s = Fight(level, 1, at);
        AilmentThreshold(s, 1);   // so that the ground ignites at once
        double burns = 0;
        int most = 0;
        var lost = Use(s, 1, 9, x: 40, monsters: 4, each: t =>
        {
            if (burns == 0 && Burns(s, 2)) burns = t;
            most = Math.Max(most, s.GroundEffectsNow.Count(g => g.Type == "IgnitedGround"));
        });
        double landed = lost.First(l => l.Monster == 1).At;
        // Every hit is one of a rhythm; between them it only burns.
        var hits = Enumerable.Range(0, pulses + 1).Select(k => landed + k * each).ToList();
        Assert.All(hits, h => Assert.Contains(lost, l => l.Monster == 1 && Math.Abs(l.At - h) < 0.015));
        Assert.Equal(1, most);
        // It reaches the farther one when it has grown by 60 %, and never the last.
        Assert.InRange(burns, landed + 0.4 * pulses * each, landed + pulses * each + 0.1);
        Assert.False(Burns(s, 3));
        Assert.DoesNotContain(lost, l => l.Monster == 3);
        Assert.Empty(s.GroundEffectsNow);
        // The Glory is spent (here nothing ignites, which would give it back).
        var once = Fight(level, 1, at);
        Assert.NotEmpty(Use(once, 1, 9, x: 40, monsters: 2));
        Assert.Empty(Use(once, 9.5, 12, x: 40, monsters: 2));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_impact_and_the_pulses_have_their_levels_share()
    {
        if (!Ready) return;
        DealsItsShare(Solaris, 0, (level, k) => Use(Fight(level, k, (240, 200)), 1, 3, x: 40, monsters: 1)[0].Life);
        DealsItsShare(Solaris, 1, (level, k) =>
        {
            var lost = Use(Fight(level, k, (240, 200)), 1, 3, x: 40, monsters: 1);
            return lost.First(l => Math.Abs(l.At - lost[0].At - 0.2) < 0.015).Life;
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Each_ignite_and_shock_gives_one_Glory(int level)
    {
        if (!Ready) return;
        var s = InFight(Solaris, level, 1, Still(240, 200));
        double Held() => s.GloryOf(Solaris);
        Assert.Equal(0, Held());
        Call(s, "GainGemGlory", InstanceSessionPoe2.GloryEachIgnite, 0, 1.0);
        Assert.Equal(1, Held());
        Call(s, "GainGemGlory", InstanceSessionPoe2.GloryEachShock, 0, 1.0);
        Assert.Equal(2, Held());
        Call(s, "GainGemGlory", InstanceSessionPoe2.GloryPerFreeze, 0, 1.0);
        Assert.Equal(2 + Poe2SkillKinds.Power(MonsterRarity.Normal), Held());
    }
}
