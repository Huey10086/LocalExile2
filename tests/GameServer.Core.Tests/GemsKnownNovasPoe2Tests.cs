using GameServer.Core.Protocol.Instance;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>The attacks that are novas (InstanceSessionPoe2.AttackNovas.cs): where they land, with Astral Projection and without.</summary>
public class GemsKnownNovasPoe2Tests
{
    private const int Many = 100_000_000;

    // One enemy on each side of the player and one 80 cells off, where the attack is aimed; what each loses.
    private static (InstanceSessionPoe2 Session, int[] Lost) Aimed(string gem, string? support, int near = 212, int far = 280, double until = 3)
    {
        var s = Supported([gem], support, 9, MiddleDice, SkillSurveyKitPoe2.Still(near, 200, Many), SkillSurveyKitPoe2.Still(188, 200, Many), SkillSurveyKitPoe2.Still(far, 200, Many));
        if (gem != InstanceSessionPoe2.BladeConduit)
            for (int i = 0; i < 3; i++) _ = ((IEnumerable<byte[]>)WornStats.Call(s, "ShockWith", i, 0.2, 60.0, 0u, 0.5)!).Count();
        s.Handle(PresetWorldPoe2.UseAt(InstanceGemsPoe2.GemSkillId(0), 80, 0), 1);
        s.Handle(Release, 1.02);
        for (double t = 1.03; t < until; t += 0.01) s.Tick(t);
        return (s, [.. Enumerable.Range(0, 3).Select(i => Many - s.MonsterLife(i))]);
    }

    // It walks until the place is within its hand's reach, some 14 cells before it, and goes 46 cells round him there.
    [Fact]
    public void Elemental_Sundering_goes_round_the_player_where_he_has_walked_to_or_with_Astral_Projection_round_the_target()
    {
        if (!Ready) return;
        var plain = Aimed("ElementalSunderingPlayer", null, 225, 318, 6).Lost;
        Assert.True(plain[0] > 0 && plain[1] == 0 && plain[2] == 0, string.Join(' ', plain));
        var with = Aimed("ElementalSunderingPlayer", "SupportAstralProjectionPlayer", 225, 318, 6).Lost;
        Assert.True(with[0] == 0 && with[1] == 0 && with[2] > 0, string.Join(' ', with));
    }

    [Theory]
    [InlineData("BladeConduitPlayer")]
    public void An_attack_that_is_a_nova_goes_round_the_player_or_with_Astral_Projection_round_the_target(string gem)
    {
        if (!Ready) return;
        var plain = Aimed(gem, null).Lost;
        Assert.True(plain[0] > 0 && plain[1] > 0 && plain[2] == 0, string.Join(' ', plain));
        var with = Aimed(gem, "SupportAstralProjectionPlayer").Lost;
        Assert.True(with[0] == 0 && with[1] == 0 && with[2] > 0, string.Join(' ', with));
    }

    [Fact]
    public void Blade_Conduit_leaves_shocked_ground_for_four_seconds()
    {
        if (!Ready) return;
        var s = Aimed(InstanceSessionPoe2.BladeConduit, null).Session;
        var ground = Assert.Single(s.GroundEffectsNow, g => g.Type == "ShockedGround");
        Assert.Equal((200.0, 200.0), ground.Centre);
        Assert.Equal(InstanceSessionPoe2.AreaCells(30), ground.RadiusCells, 0.01);
        Assert.InRange(ground.Ends, 5, 6.5);
        for (double t = 3; t < 7; t += 0.02) s.Tick(t);
        Assert.DoesNotContain(s.GroundEffectsNow, g => g.Type == "ShockedGround");
    }
}
