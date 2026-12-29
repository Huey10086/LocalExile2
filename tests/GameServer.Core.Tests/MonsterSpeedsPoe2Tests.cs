using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The attacks' and walks' own speeds (<see cref="Poe2MonsterSpeeds"/>) against what the official server showed (1.0.1, recorded once on 27 Dec 2026).</summary>
public class MonsterSpeedsPoe2Tests
{
    const string Urchin = "Metadata/Monsters/Urchins/SlingUrchin1", Wolf = "Metadata/Monsters/Wolves/RottenWolfHagSummonedDead",
        Miller = "Metadata/Monsters/SwollenMiller/SwollenMillerBoss", Retch = "Metadata/Monsters/Skeletons/RetchSkeletonOneHandSword";

    static Poe2MonsterSpeeds? Table() =>
        File.Exists(ItemWorldPoe2.Table("monster-speeds.json")) ? Poe2MonsterSpeeds.Load(ItemWorldPoe2.Table("monster-speeds.json")) : null;

    static InstanceSessionPoe2 With(string variety, Poe2MonsterSpeeds speeds)
    {
        var kind = Poe2Monsters.Load(ItemWorldPoe2.Table("monster-varieties.json"))[variety];
        return new(new PlayerObjectPoe2(GridX: 300, GridY: 400, Life: 1000, Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [new(variety, 1, 3, new MonsterObjectPoe2(400, 400, 1000, MonsterObjectPoe2.BaseComponents), kind)])
        {
            MonsterSpeeds = speeds, AnimationClips = Poe2AnimationClips.Load(ItemWorldPoe2.Table("animation-clips.json")),
        };
    }

    [Fact]
    public void An_attack_plays_at_the_skills_speed_and_the_varietys_added()
    {
        if (Table() is not { } speeds) return;
        var s = With(Urchin, speeds);
        Assert.Equal(0.66, s.MonsterAttackSpeed(0, effect: "UrchinSlingProjectile"), 3);
        Assert.Equal(0.9, s.MonsterAttackSpeed(0, effect: "UrchinLeapGeometryAttack"), 3);
        Assert.Equal(1, s.MonsterAttackSpeed(0, spell: true, effect: "UrchinLeapGeometryAttack"), 3);
        Assert.Equal(-25, speeds.Attack("Metadata/Monsters/RustKing/TheRustKingBoss", "RustKingHurricaneProjectile"));
        Assert.Equal(-25, speeds.Attack(null, "RisenArbalestSnipe"));
        Assert.All(speeds.Record(Urchin, "UrchinSlingProjectile"), r => Assert.Equal(-34, r.Value));
        Assert.Empty(speeds.Record(Urchin, "UrchinLeapGeometryAttack"));   // the monster's own stat has it
        Assert.Equal(42, Poe2MonsterSpeeds.Told(18, 20));                  // Lightning Rod's record
    }

    [Theory]
    [InlineData(Wolf, "ChangeToStance2", 1.8)]
    [InlineData(Miller, null, 1)]
    [InlineData(Miller, "ChangeToStance2", 2.2)]
    [InlineData(Retch, null, 2.92)]     // created in stance5
    public void A_walk_has_its_stances_speed(string variety, string? change, double share)
    {
        if (Table() is not { } speeds) return;
        var s = With(variety, speeds);
        if (change is not null) WornStats.Call(s, "NoteStance", 0, change);
        Assert.Equal(share, s.MonsterMoveSpeed(0, 1), 3);
    }
}
