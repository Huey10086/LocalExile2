using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Every skill of the action Blink: it puts the player blink_travel_distance ahead at once and its clip takes him on.</summary>
public class BlinkGemsPoe2Tests
{
    // Recorded in the real client on 2026-12-27 at level 1: 39.6 cells in the first update, 67.9 to 69.3 at the end.
    [Theory]
    [InlineData("BlinkSandPlayer")]
    [InlineData("ShadowstepPlayer")]
    public void A_gem_of_a_blink_moves_as_in_the_real_client(string id)
    {
        if (!Ready || !Has(PresetWorldPoe2.Clips.HasMoveEnds, "player-clips.json does not say how the client takes the movements")) return;
        var s = InFight(id, 1, 1);
        s.ClipMoves = true;
        s.Handle(PresetWorldPoe2.UseAt(Skill, 30, 0), 1);
        s.Handle(Release, 1.02);
        s.Tick(1.03);
        Assert.InRange(s.PlayerCellAt(1.03).X, 239, 243);
        for (double t = 1.04; t < 3; t += 0.01) s.Tick(t);
        Assert.InRange(s.PlayerCellAt(3).X, 266, 270);
        Assert.Equal(200, s.PlayerCellAt(3).Y);
    }

    // The two are all the gems with that action besides Blink's own, whose skill the dodge key uses.
    [Fact]
    public void No_gem_of_a_blink_is_left_out()
    {
        if (!Ready) return;
        int action = PresetWorldPoe2.Gems.Triggered("BlinkPlayer")!.Effect.Action;
        var all = PresetWorldPoe2.Gems.Gems.Where(g => g.Effect.Action == action).Select(g => g.Effect.Id).Distinct().Order(StringComparer.Ordinal);
        Assert.Equal(InstanceSessionPoe2.BlinkGems.Order(StringComparer.Ordinal), all);
    }
}
