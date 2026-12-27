using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

public class AreaReentryPoe2Tests
{
    [Fact]
    public void Ordinary_reentry_keeps_kills_but_preserves_dormant_and_hidden_monsters()
    {
        string key = Guid.NewGuid().ToString();
        Poe2Monster Monster(int x) => new("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736, 2,
            new MonsterObjectPoe2(x, 200, 1, MonsterObjectPoe2.BaseComponents));
        var first = Program.Poe2InstanceMonstersFor("test", key, () =>
            [Monster(202), Monster(280) with { Dormant = true },
             Monster(290) with { Emerge = new("Emerge", 16641, 257, Hidden: true) }]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58,
            Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Witch))), monsters: first.Monsters, random: new Random(1));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        session.Handle(Convert.FromHexString($"01A500{Poe2StartingSkills.PunchId:X8}0400FF08{session.MonsterId(0):X8}000000CA000000C8"), 0);
        session.Handle(Convert.FromHexString("01AC00"), 0);
        for (int tick = 1; tick <= 40; tick++) session.Tick(tick / 30.0);
        Assert.Equal(0, session.MonsterLife(0));
        Assert.True(session.IsDormant(1));
        Assert.True(session.IsWaitingToEmerge(2));
        Program.Poe2LeaveInstance(first.Visit, session);
        var next = Program.Poe2InstanceMonstersFor("test", key, () => throw new InvalidOperationException("Rerolled"));
        Assert.Equal([280, 290], next.Monsters.Select(m => m.Object.GridX));
        Program.Poe2LeaveInstance(next.Visit, new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 58), monsters: next.Monsters));
    }
}
