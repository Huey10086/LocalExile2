using System.Reflection;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The portals behind Draven and Asinia (official server, 28 Dec, 1.0.1): there from the start, closed; opened once by 0x2f9
/// (component 8, state 2) 3.16 s after his death and 3.50 s after hers.</summary>
[Collection(SharedState.Name)]
public class PortalExitsPoe2Tests : SharedState
{
    const string Kill = "BitterGuyHusbandDefeated", Flag = "BitterGuyWifeDestroyedOpenPortal";

    static readonly Poe2Bosses Table = Poe2Bosses.Parse($$"""
        {"bosses": [{"id":"{{Act1BossScripts.Draven}}","row":1,"name":"Draven","areas":[{"area":"G1_8","level":10}],"bar":true,"skills":[]}]}
        """);

    static (InstanceSessionPoe2 Session, List<string> Sent) Enter(params string[] flags)
    {
        var variety = new Poe2Monsters.Variety(Act1BossScripts.Draven, 1, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "disable_life_bar", "first_aggro", "dead", "bb_visible", "bb_collidable"], AttackSpeed: 1500, MaximumAttackDistance: 6, MaxAgroRange: 60);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000), area: Poe2Areas.ById("G1_8"), questFlags: flags,
            quests: new Poe2Quests([Kill, Flag], []), random: new Random(1),
            exits: [new AreaTransitionObjectPoe2(230, 200, Poe2Areas.ById("G1_7")!.Hash, OpenFlag: Poe2ScriptedWays.Portals["G1_8"].Flag) { Type = AreaTransitionObjectPoe2.MausoleumPortal }],
            monsters: Poe2Monsters.InArea(Table.Place("G1_8", [], [(400, 200, 0f)], new HashSet<string>()),
                new Dictionary<string, Poe2Monsters.Variety> { [variety.Id] = variety }, 10, [], [])) { BossTable = Table };
        return (s, [.. s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0).Concat(s.Tick(0)).Select(Convert.ToHexString)]);
    }

    static string Created(InstanceSessionPoe2 s, bool open) => Convert.ToHexString(InstanceProtocolPoe2.CreateObject(s.ExitId(0),
        InstanceEntities.ObjectTypeHash(AreaTransitionObjectPoe2.MausoleumPortal), s._exits[0].Blob(open)));

    [Fact]
    public void The_portal_stands_closed_and_opens_after_his_death()
    {
        var (s, sent) = Enter();
        Assert.Contains(Created(s, open: false), sent);
        ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("DamageMonsterQuietly", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, [0, 1_000_000, 1.0])!).ToList();
        Assert.Contains(Kill, s.QuestFlags);
        string opens = Convert.ToHexString(InstanceProgressionPoe2.ComponentUpdate(s.ExitId(0), 8, [2]));
        Assert.EndsWith("020802", opens);                                               // the recorded end of the message
        double? at = null;
        for (double t = 1.05; t < 6; t += 0.05)
            foreach (var m in s.Tick(t).Select(Convert.ToHexString))
            {
                Assert.NotEqual(Created(s, open: true), m);
                if (m == opens) at = t;
            }
        Assert.InRange(at ?? 0, 4.1, 4.3);
        Assert.Contains(Flag, s.QuestFlags);
    }

    [Fact]
    public void Who_comes_back_after_his_death_finds_it_open()
    {
        var (s, sent) = Enter(Kill);
        Assert.Contains(Created(s, open: true), sent);
        Assert.Contains(Flag, s.QuestFlags);
    }

    [Fact]
    public void Off_it_is_a_plain_exit()
    {
        AreaTransitionObjectPoe2.PortalExits = false;
        try
        {
            var exit = new AreaTransitionObjectPoe2(230, 200, 1) { Type = AreaTransitionObjectPoe2.MausoleumPortal };
            Assert.Equal((AreaTransitionObjectPoe2.MetadataPath, false), (exit.TypePath, exit.StandsClosed));
        }
        finally { AreaTransitionObjectPoe2.PortalExits = true; }
    }
}
