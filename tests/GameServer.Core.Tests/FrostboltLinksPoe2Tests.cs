using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using static GameServer.Core.Tests.SkillsWestWorldPoe2;

namespace GameServer.Core.Tests;

public class FrostboltLinksPoe2Tests
{
    [Fact]
    public void A_planned_fork_is_not_a_second_target_and_consuming_the_parent_cancels_it()
    {
        var first = new InstanceSessionPoe2.FlyingBolt((0, 0), (1, 0), 10, 1, null) { End = 2 };
        var fork = new InstanceSessionPoe2.FlyingBolt((10, 0), (0, 1), 10, 2, first) { End = 4 };
        Assert.True(first.Active(1.8));
        Assert.False(fork.Active(1.8));
        Assert.True(fork.Active(2));
        first.Consumed = true;
        Assert.False(fork.Active(2));
        Assert.True(fork.Used);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_bolt_is_a_source_for_Ice_Nova_only_while_in_flight(bool geometry)
    {
        if (!Ready) return;
        var s = Fight("IceNovaPlayer", 20, [Still(250, 218, level: 1)], CharacterClass.Sorceress, [], "FrostboltPlayer");
        s.ProjectileGeometry = geometry;
        s.CombatRules = true;
        Use(s, 1, 2.2, 100, slot: 1);
        Assert.Empty(s.Frostbolts(0.5));
        Assert.Single(s.Frostbolts(2.2));
        int before = s.MonsterLife(0);
        Use(s, 2.2, 3.6, 70);
        Assert.True(s.MonsterLife(0) < before);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Snap_consumes_a_bolt_and_cancels_its_later_hit(bool geometry)
    {
        if (!Ready) return;
        InstanceSessionPoe2 World(int x)
        {
            var s = Fight("SnapPlayer", 20, [Still(x, 200, level: 1)], CharacterClass.Sorceress, [], "FrostboltPlayer");
            s.ProjectileGeometry = geometry;
            s.CombatRules = true;
            Use(s, 1, 1.7, 100, slot: 1);
            return s;
        }
        var probe = World(420);
        var aim = Assert.Single(probe.Frostbolts(2.45));
        int target = aim.X + 40;
        var plain = World(target);
        var snap = World(target);
        int before = snap.MonsterLife(0);
        Run(plain, 1.7, 6);
        Use(snap, 1.7, 2.8, aim.X - 200);
        Assert.Empty(snap.Frostbolts(2.8));
        Run(snap, 2.8, 6);
        Assert.True(plain.MonsterLife(0) < before);
        Assert.Equal(before, snap.MonsterLife(0));
    }
}
