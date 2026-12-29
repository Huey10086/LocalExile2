using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What a monster spell's damage grows by per level: the stat set's own IncrementalEffectiveness (Poe2BossesLate.SpellBase).</summary>
public sealed class SpellGrowthPoe2Tests
{
    // The damage per minute in the skill records of the official server, 28 Dec, 1.0.1: all seven that were recorded.
    [Theory]
    [InlineData("LivingBloodGroundSmall", 8, 8.0, 0.013, 0.22, 1.0, 1440)]
    [InlineData("LivingBloodGroundSmall", 13, 8.0, 0.013, 0.22, 1.0, 2202)]
    [InlineData("CGEArchnemesisFlameWalkerGround", 6, 8.0, 0.0175, null, 1.0, 847)]
    [InlineData("CoffinWretchBabySoulrend1", 7, 13.25, 0.0175, null, 1.0, 1523)]
    [InlineData("HusbandMonsterBlazingLance", 8, 8.65, 0.0175, null, 3.0, 3225)]
    [InlineData("CGEWifeGhostflameBurning", 9, 4.5, 0.0175, null, 3.0, 1808)]
    [InlineData("GSMonsterModBurningGroundNova", 10, 4.25, 0.0175, null, 0.8, 489)]
    public void The_recorded_damage_per_minute_comes_out(string skill, int level, double effectiveness, double incremental, double? growth, double factor, int recorded)
    {
        double perSecond = factor * Poe2BossesLate.SpellBase(new Poe2BossesLate.StatSet(skill, effectiveness, incremental, Growth: growth), level) / Poe2BossesLate.DotDivisor;
        Assert.Equal(recorded, (int)Math.Round(perSecond * 60));
    }

    // Finished numbers of the game's GrantedEffectStatSetsPerLevel (BaseResolvedValues).
    [Theory]
    [InlineData(20, 1.2, 0.038, 0.25, 0.1, 5)]     // ArcSkeletonMageMinion
    [InlineData(20, 1.2, 0.038, 0.25, 1.9, 103)]
    public void A_summoned_mages_hit_is_the_tables(int level, double effectiveness, double incremental, double growth, double factor, int resolved) =>
        Assert.Equal(resolved, (int)Math.Round(factor * Poe2BossesLate.SpellBase(new Poe2BossesLate.StatSet("", effectiveness, incremental, Growth: growth), level)));

    [Fact]
    public void The_monster_skills_carry_their_growth_into_hit_and_ground()
    {
        const string json = """
            {"monsters":[{"id":"Metadata/Monsters/Test/Blood","skills":[
              {"effect":1,"id":"LivingBloodGroundSmall","active":"geometry_spell","castMs":1000,"levels":[[1,1,1]],"stats":{"base_skill_effect_duration":4000},
               "spell":{"be":1.8,"inc":0.013,"min":0.8,"max":1.2,"growth":0.22},"dot":{"be":8.0,"inc":0.013,"perMinute":{"physical":1.0},"growth":0.22},"role":"move"}]}]}
            """;
        var skill = Poe2MonsterSkills.Parse(json).Find("Metadata/Monsters/Test/Blood")!.Skills[0];

        Assert.Equal(1440 / 60.0, Poe2MonsterSkills.DotPerSecond(skill, 8, scale: 1)!.Value.PerSecond, 1);
        double hit = 1.8 * 3.885209 * (1 + 0.22 * 7) * Math.Pow(1.013, 7);
        Assert.Equal(((int)Math.Round(hit * 0.8), (int)Math.Round(hit * 1.2)), Poe2MonsterSkills.SpellHit(skill.Spell!, 0, 8, scale: 1));
    }
}
