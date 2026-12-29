using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Resurrect at Checkpoint after a death: the area is loaded again (official server, 28 Dec, 1.0.1, one death).</summary>
public class DeathReloadPoe2Tests
{
    static readonly byte[] Resurrect = Convert.FromHexString("006C0000");

    static InstanceSessionPoe2 Session(ulong instance)
    {
        var monster = new Poe2Monster("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(260, 200, 20, MonsterObjectPoe2.BaseComponents), null, null, null);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), walkSpeed: 10, area: Poe2Areas.ById("G1_2"), monsters: [monster]) { PortalInstance = instance };
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        var life = (int[])typeof(InstanceSessionPoe2).GetField("_monsterLife", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(s)!;
        life[0] = 0;
        Assert.True(s.MonsterBeaten(0));
        return s;
    }

    static void Die(InstanceSessionPoe2 s) =>
        typeof(InstanceSessionPoe2).GetField("_playerLife", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(s, 0);

    [Fact]
    public void The_player_goes_to_the_same_instance_whose_enemies_are_back()
    {
        var s = Session(7);
        Die(s);
        Assert.Equal([InstanceProtocolPoe2.ChangeArea(Poe2Areas.ById("G1_2")!.Hash)], s.Handle(Resurrect, 1));
        Assert.Equal(Poe2Areas.ById("G1_2")!.Hash, s.LeavingTo);
        Assert.Equal(new InstanceSessionPoe2.PortalTravel(7, (200, 200)), s.LeavingByPortal);   // no checkpoint yet: the entry point
        Assert.False(s.MonsterBeaten(0));                                                       // what the instance keeps
        Assert.True(s.PlayerLife > 0);
    }

    [Fact]
    public void Without_an_instance_of_its_own_the_player_stays()
    {
        var s = Session(0);
        Die(s);
        Assert.Contains(s.Handle(Resurrect, 1), m => m.SequenceEqual(InstanceMovementPoe2.Teleport(s.PlayerId, 200, 200)));
        Assert.Null(s.LeavingTo);
    }
}
