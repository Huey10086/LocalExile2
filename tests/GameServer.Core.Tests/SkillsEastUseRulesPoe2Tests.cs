using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsEastWorldPoe2;

namespace GameServer.Core.Tests;

/// <summary>Rules of a use that stand in the gem's stats: its shortest time, and that it always hits.</summary>
public class SkillsEastUseRulesPoe2Tests
{
    [Theory]
    [InlineData("EscapeShotPlayer", 1, 500)]
    [InlineData("EscapeShotPlayer", 20, 500)]
    public void However_fast_the_player_attacks_Escape_Shot_takes_its_least_time(string id, int level, int least)
    {
        if (!Ready) return;
        Assert.Equal(least, Data(id, level, 0, "skill_minimum_use_time_ms"));
        double Took(int speed)
        {
            var s = InFight(id, level, 1, Still(206, 200));
            if (speed > 0) s.BonusPlayerStats["attack_speed_+%"] = speed;
            s.Handle(PresetWorldPoe2.UseOn(Skill, s.MonsterId(0), 206, 200), 1);
            return (double)Field(s, "_attackFreeAt")! - 1;
        }
        Assert.InRange(Took(5000), least / 1000.0 - 0.001, least / 1000.0 + 0.001);
        Assert.True(Took(0) >= Took(5000));
    }

    [Theory]
    [InlineData("CullTheWeakPlayer", 1, true)]
    [InlineData("CullTheWeakPlayer", 20, true)]
    [InlineData("KillingPalmPlayer", 1, true)]
    [InlineData("StaggeringPalmPlayer", 1, true)]
    [InlineData("ShatteringPalmPlayer", 1, true)]
    [InlineData("HandOfChayulaPlayer", 1, true)]
    [InlineData("RapidAssaultPlayer", 1, false)]
    public void An_attack_that_always_hits_never_misses(string id, int level, bool always)
    {
        if (!Ready) return;
        Assert.Equal(always, Gem(id).Effect.Flag(0, "global_always_hit"));
        int missed = 0;
        for (int k = 1; k <= 30; k++)
        {
            // It evades, and the player has hardly any accuracy.
            var s = InFight(id, level, k, Still(206, 200) with { LevelStats = Attacker(206, 200).LevelStats });
            s.CombatRules = true;
            s.BonusPlayerStats["accuracy_rating_+%"] = -99;
            Assert.True(s.MonsterEvasion(0, 1) > 0);
            if (Use(s, 1, 1.9, target: 0, monsters: 1).Count == 0) missed++;
        }
        Assert.Equal(always, missed == 0);
    }
}
