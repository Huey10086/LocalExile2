using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Brambleslam's brambles are plants (ActiveSkills 973) with "plant_skill_damage_+%_final_when_wet" 50: overgrown ones deal half as much again
/// (InstanceSessionPoe2.Thunderstorm.cs says when a plant is).</summary>
public class GemsKnownBramblesPoe2Tests : SkillSurveyKitPoe2
{
    static void Lay(InstanceSessionPoe2 s, string type, int x, double now)
    {
        s.GroundEffectsEnabled = true;
        s.LayGround(new(type, 0, (x, 200), 60, 60, Hostile: false, Dot: [], Key: "test"), now);
    }

    // What the monsters round the brambles lose to them alone.
    static double Lost(int level, string? ground = null, double laid = 0.9, int at = 225, bool all = false)
    {
        var s = Equipped($"Leap Slam:{level}", "Brambleslam", [], [.. from x in Enumerable.Range(-5, 11) from y in Enumerable.Range(-5, 11) select Still(225 + 6 * x, 200 + 6 * y, Many)]);
        s.BonusPlayerStats["damage_+%"] = 9_900;
        s.BonusPlayerStats["critical_strike_chance_+%"] = -100;
        if (all) s.BonusPlayerStats["all_plants_spawn_overgrown"] = 1;
        if (ground is not null && laid < 1) Lay(s, ground, at, laid);
        object slam = WornStats.Call(s, "TriggeredUse", InstanceGemsPoe2.GemSkillId(0), GemNamed("Leap Slam"), 1.0)!;
        WornStats.Call(s, "GrowBrambles", slam, (225, 200), 25.0, 1.0);
        Assert.Equal(3, s.Brambles.Count);
        if (ground is not null && laid > 1) Lay(s, ground, at, laid);
        for (double t = 1; t < 3; t += Frame) s.Tick(t);
        Assert.Empty(s.Brambles);
        return Enumerable.Range(0, 121).Sum(i => (double)(Many - s.MonsterLife(i)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void Overgrown_brambles_deal_half_as_much_again(int level)
    {
        if (!HitSupports) return;
        double dry = Lost(level);
        Assert.True(dry > 1000);
        Assert.Equal(1, Lost(level, "ChilledGround") / dry, 0.01);
        Assert.Equal(1.5, Lost(level, "Oasis") / dry, 0.01);
        Assert.Equal(1.5, Lost(level, "Oasis", laid: 1.1) / dry, 0.01);     // grown before the ground came
        Assert.Equal(1, Lost(level, "Oasis", at: 400) / dry, 0.01);
        Assert.Equal(1.5, Lost(level, all: true) / dry, 0.01);
        SupportProof.Of("Brambleslam", "support_trigger_brambleslam_on_slam");
    }
}
