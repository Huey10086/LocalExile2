using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>A skill that can be used while moving starts where he stands, however far its enemy is (InstanceSessionPoe2.PlayerAttackTime.cs, NeverWalks).</summary>
public class UsableWhileMovingPoe2Tests
{
    // The lab's scene of 2026-12-27: 29.7 cells away, each struck 360 ms after its contact, for the server walked up first.
    [Theory]
    [InlineData("StormWavePlayer")]
    [InlineData("GlacialCascadePlayer")]
    [InlineData("GaleStrikePlayer")]
    public void A_wave_leaves_from_where_he_stands(string effect)
    {
        if (!Ready) return;
        double StruckAt(int away, bool stays)
        {
            var s = Fight(effect, 20, [Still(200 + away, 200 + away)]);
            s.PlayerClientReach = true;
            var there = s.MonsterCell(0, 1);
            s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), there.X, there.Y), 1);
            s.Handle(Release, 1.02);
            for (double t = 1.03; t < 4; t += 0.01)
            {
                s.Tick(t);
                if (stays) Assert.InRange(s.PlayerCellAt(t).X, 197, 203);
                if (Lost(s, 0) > 0) return t;
            }
            return double.NaN;
        }
        // The spikes of the cascade run on to him, 30 ms each.
        Assert.InRange(StruckAt(21, true) - StruckAt(3, false), -0.011, effect == "GlacialCascadePlayer" ? 0.25 : 0.011);
    }

    // Its data has no such flag, but its class says so of itself (0x141647ce0): the lab's client stood, where the server walked up.
    [Fact]
    public void Perfect_Strike_is_not_walked_into_reach_with()
    {
        if (!Ready) return;
        var s = Fight("PerfectStrikePlayer", 20, [Still(221, 221)]);
        s.PlayerClientReach = true;
        var there = s.MonsterCell(0, 1);
        s.Handle(PresetWorldPoe2.UseOn(Slot(), s.MonsterId(0), there.X, there.Y), 1);
        for (double t = 1.01; t < 4; t += 0.01)
        {
            s.Tick(t);
            Assert.Equal((200, 200), (s.PlayerCellAt(t).X, s.PlayerCellAt(t).Y));
        }
    }
}
