using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

public class ManaTempestInteractionsPoe2Tests
{
    const int Life = 100_000_000;

    static InstanceSessionPoe2 Storm(string spell, bool geometry, params Poe2Monster[] targets)
    {
        var s = Fight("ManaTempestPlayer", 20, targets, CharacterClass.Sorceress, [], spell);
        WornStats.Set(s, "_random", new ItemWorldPoe2.Always(0.5));
        s.CombatRules = true;
        s.ProjectileGeometry = geometry;
        s.SparkPaths = true;
        Use(s, 1, 3, 20);
        s.Arrange("mana", 3, "off");
        s.SetPools(mana: SceneSetupPoe2.Plenty);
        Assert.NotNull(s.ManaTempestDrain);
        return s;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Both_projectile_modes_split_to_the_target_outside_the_fireball_blast(bool geometry)
    {
        if (!Ready) return;
        var s = Storm("FireballPlayer", geometry, Still(230, 200, Life), Still(230, 245, Life), Still(300, 200, Life));
        Use(s, 3, 6, 30, slot: 1, target: 0);
        Assert.True(s.MonsterLife(0) < Life);
        Assert.True(s.MonsterLife(1) < Life);
        Assert.Equal(Life, s.MonsterLife(2));
    }

    [Fact]
    public void A_split_spark_first_travels_to_the_chosen_target_behind_the_caster()
    {
        if (!Ready) return;
        // The level-one Spark fan has no guaranteed centre shot. Put the first target on the
        // measured first leg of the same cast, then put the split target well behind it.
        var probe = Storm("SparkPlayer", true, Still(420, 420, Life, level: 1));
        Use(probe, 3, 6, 100, slot: 1);
        var first = probe.LastSparks[0].Flight.Legs[0].To;
        var s = Storm("SparkPlayer", true, Still(first.X, first.Y, Life, level: 1),
            Still(first.X - 44, first.Y, Life, level: 1));
        Use(s, 3, 6, 100, slot: 1);
        Assert.NotEmpty(s.LastSparks);
        Assert.True(s.MonsterLife(0) < Life);
        Assert.True(s.MonsterLife(1) < Life);
    }

    [Fact]
    public void Running_out_of_mana_ends_the_storm_before_another_whole_point_is_due()
    {
        if (!Ready) return;
        var s = Storm("FireballPlayer", true, Still(230, 200, Life));
        s.SetPools(mana: 0);
        s.Tick(3.0001);
        Assert.Equal(0, s.PlayerMana);
        Assert.Null(s.ManaTempestDrain);
    }
}
