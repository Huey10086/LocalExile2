using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A change of ascendancy drops the old one's nodes, so it is refused while other nodes or spent points hang on
/// them, as a refund is. Refusing is ours: what the game does then is not known.</summary>
public class PassiveRulesPoe2TestsAscendancyChange
{
    const byte WarriorRow = 6, Titan = 3, Warbringer = 4;
    // Titan's: Opener beside the main node Far, Key that unlocks the main node Closed, Skill with a passive point and Weapon
    // with a weapon set point. A is a main node beside the start.
    const ushort Root = 47175, A = 100, Far = 101, Closed = 102, S = 200, Opener = 201, Key = 202, Skill = 203, Weapon = 204, S2 = 300;

    static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>
    {
        [Root] = new(Root, [A, Closed, S, S2]),
        [A] = new(A, [Root]),
        [Far] = new(Far, [Opener]),
        [Closed] = new(Closed, [Root]) { UnlockedBy = [Key] },
        [S] = new(S, [Root, Opener, Key, Skill, Weapon], Ascendancy: Titan, AscendancyStart: true),
        [Opener] = new(Opener, [S, Far], Ascendancy: Titan, Option: true),
        [Key] = new(Key, [S], Ascendancy: Titan),
        [Skill] = new(Skill, [S], Ascendancy: Titan, Points: 1),
        [Weapon] = new(Weapon, [S], Ascendancy: Titan, WeaponPoints: 1),
        [S2] = new(S2, [Root], Ascendancy: Warbringer, AscendancyStart: true),
    }, new Dictionary<ushort, IReadOnlyList<int>> { [Root] = [WarriorRow] },
    [new(Titan, "Warrior1", "Titan", WarriorRow, 1), new(Warbringer, "Warrior2", "Warbringer", WarriorRow, 2)],
    new Dictionary<string, int> { ["AscendancyPoints1"] = 2 });

    static readonly Poe2Passives Nodes = new(new ushort[] { A, Far, Closed, Opener, Key, Skill, Weapon }
        .ToDictionary(n => n, n => new Poe2Passives.Node(n, $"n{n}", $"N{n}", [], Points: n == Skill ? 1 : 0)), respecPrices: [10]);

    static byte[] Allocate(ushort node, byte set = 0) =>
        new LoginWriter().U16(InstancePassivesPoe2.AllocateId).U8(0).U16(node).U8(set).U16(0).U8(0).ToArray();

    [Theory]
    [InlineData(Opener, Far, (byte)0, (ushort)1, "node 101 unconnected")]
    [InlineData(Key, Closed, (byte)0, (ushort)1, "node 102 locked")]
    [InlineData(Skill, A, (byte)0, (ushort)0, "1 passive points too many spent")]
    [InlineData(Weapon, A, (byte)1, (ushort)1, "1 weapon set points too many spent")]
    public void A_change_waits_until_nothing_hangs_on_the_nodes_that_go(ushort node, ushort main, byte set, ushort points, string why)
    {
        List<string> log = [];
        List<IReadOnlyCollection<int>> saves = [];
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, ClassRow: WarriorRow),
            passives: [Poe2Passives.EncodeAscendancy(1)], onPassives: saves.Add, questPassivePoints: points, passiveNodes: Nodes, gold: 1000,
            questFlags: ["AscendancyPoints1", InstanceSessionPoe2.HaveAscendancyFlag, Poe2PassiveTree.CanRespecFlag]) { PassiveLog = log.Add };
        session.SetUpPassiveRules(Tree, rules: true, ascendancy: true);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        session.Handle(Allocate(node), 0);
        session.Handle(Allocate(main, set), 0);
        Assert.Empty(log);
        var (before, saved) = (session.Passives, saves.Count);
        byte[] choice = new LoginWriter().U16(InstancePassivesPoe2.AscendancyChoiceId).U8(0).U8(Warbringer).ToArray();

        var reply = session.Handle(choice, 0)[0];
        Assert.Equal(InstancePassivesPoe2.CharacterPassivesId, reply[0] << 8 | reply[1]);   // the tree as it is
        Assert.Equal($"ascendancy choice row {Warbringer} refused: would leave {why}", Assert.Single(log));
        reply = session.Handle(new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/ascendancy Warbringer").U8(0).ToArray(), 0)[^1];
        Assert.Equal(InstanceShopPoe2.ChatLine($"Ascendancy unchanged: would leave {why}."), reply);
        Assert.Equal((1, saved), (session.AscendancyClass, saves.Count));
        Assert.Equal(before, session.Passives);
        Assert.Equal(1000u, session.Gold);

        session.Handle(new LoginWriter().U16(InstancePassivesPoe2.RefundId).U8(0).U16(main).U8(0).ToArray(), 0);
        session.Handle(choice, 0);
        Assert.Equal([Poe2Passives.EncodeAscendancy(2)], session.Passives);
        Assert.Equal(session.Passives, saves[^1]);
    }
}
