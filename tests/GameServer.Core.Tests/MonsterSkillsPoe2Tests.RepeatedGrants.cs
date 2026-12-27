using GameServer.Core.World;

namespace GameServer.Core.Tests;

public partial class MonsterSkillsPoe2Tests
{
    [Fact]
    public void RepeatedEffectIdsKeepBothActorSlotsAndTheirLevelRows()
    {
        var monster = Monster("RepeatedGrants", 100);
        var melee = new Poe2MonsterSkills.Skill(1195, "Melee", "melee", 1000, [[1, 101, 201]]);
        var second = melee with { Levels = [[1, 102, 202], [10, 103, 203]] };
        var kit = Poe2MonsterSkills.Build(new("RepeatedGrants", null, [melee, second]), monster);

        Assert.NotNull(kit);
        Assert.Equal(0x102u, kit.MeleeSkillId);
        Assert.Equal(new uint[] { 0x102, 0x103 }, kit.Records.Select(s => s.Id));
        Assert.Equal(new uint[] { 101, 103 }, kit.Records.Select(s => s.EffectsPerLevelRow));
        Assert.Equal(new uint[] { 201, 203 }, kit.Records.Select(s => s.StatSetsPerLevelRow));
        Assert.Equal(new uint[] { 0x102, 0x103 }, kit.Moves.Select(move => move.SkillId));
    }
}
