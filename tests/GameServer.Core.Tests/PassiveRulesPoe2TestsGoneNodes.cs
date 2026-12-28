using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>A save from another build may hold nodes this build's tree does not have. The client drops them with what hangs on
/// them, so the server does the same on loading. Level 1, so the passive points are the quest's and the nodes'.</summary>
public class PassiveRulesPoe2TestsGoneNodes
{
    const byte WarriorRow = 6;
    const uint Gold = 1000, LifeKey = 0x51;
    // Gone was between A and Behind, Tail is behind Behind; Both has another way to the start; Weapon hung on Gone too and grants
    // 2 weapon set points; Island is an odd save's node without a connection.
    const ushort Root = 47175, A = 100, Gone = 101, Behind = 102, Tail = 103, Both = 104, Weapon = 105, Island = 106;

    static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node>
    {
        [Root] = new(Root, [A, Both]),
        [A] = new(A, [Root]), [Both] = new(Both, [Root]),
        [Behind] = new(Behind, [Tail]), [Tail] = new(Tail, [Behind]),
        [Weapon] = new(Weapon, [], WeaponPoints: 2), [Island] = new(Island, []),
    }, new Dictionary<ushort, IReadOnlyList<int>> { [Root] = [WarriorRow] });

    // The passive skills still list the gone node, with its stat, as the 1.0.1 files do.
    static readonly Poe2Passives Nodes = new(new ushort[] { A, Gone, Behind, Tail, Both, Weapon, Island }
        .ToDictionary(n => n, n => new Poe2Passives.Node(n, $"n{n}", $"N{n}", n is Gone or Tail ? [("base_maximum_life", LifeKey, 40)] : [])), respecPrices: [10]);

    static (InstanceSessionPoe2 Session, List<IReadOnlyCollection<int>> Saves, List<string> Log) Enter(Poe2PassiveTree? tree, bool rules, params int[] passives)
    {
        var (saves, log) = (new List<IReadOnlyCollection<int>>(), new List<string>());
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 500, Mana: 48, ClassRow: WarriorRow),
            passives: passives, onPassives: saves.Add, questPassivePoints: 5, passiveNodes: Nodes, gold: Gold) { PassiveLog = log.Add };
        session.SetUpPassiveRules(tree, rules, dropGone: true);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return (session, saves, log);
    }

    static int Set(ushort node, byte set) => Poe2Passives.EncodeWeaponSet(node, set);

    [Fact]
    public void A_node_the_tree_no_longer_has_goes_on_loading_with_what_hung_only_on_it()
    {
        var (session, saves, log) = Enter(Tree, true, A, Gone, Behind, Tail, Both);

        Assert.Equal([A, Both], session.Passives);
        Assert.Equal(session.Passives, Assert.Single(saves));
        Assert.Equal((3, Gold), (session.PassivePointsLeft, session.Gold));
        Assert.Contains($"{Gone}, {Behind}, {Tail}", Assert.Single(log));

        // Neither the sheet nor the life it enters with counts them.
        var clean = Enter(Tree, true, A, Both).Session;
        Assert.Equal(clean.Sheet.MaximumLife, session.Sheet.MaximumLife);
        Assert.Equal(clean.Sheet.MaximumLife, session.PlayerLife);

        // The next entry finds nothing to do.
        var again = Enter(Tree, true, [.. session.Passives]);
        Assert.Empty(again.Saves);
        Assert.Empty(again.Log);
    }

    [Fact]
    public void Set_nodes_go_too_when_the_weapon_set_points_went_with_the_gone_node()
    {
        var (session, saves, _) = Enter(Tree, true, A, Gone, Weapon, Both, Set(Both, 1));

        Assert.Equal([A], session.Passives);
        Assert.Equal([A], Assert.Single(saves));
        Assert.Equal((4, 0), (session.PassivePointsLeft, session.WeaponSetPointsLeft));
    }

    [Theory]
    [InlineData(false, true)]    // without the tree's file nothing is known to be gone
    [InlineData(true, false)]    // without the rules no connection is looked at
    public void Without_the_tree_or_the_rules_the_save_stays(bool tree, bool rules)
    {
        var (session, saves, _) = Enter(tree ? Tree : null, rules, A, Gone, Behind);
        Assert.Equal([A, Gone, Behind], session.Passives);
        Assert.Empty(saves);
    }

    [Fact]
    public void A_save_with_a_loose_node_but_none_gone_stays_as_it_is()
    {
        var (session, saves, _) = Enter(Tree, true, A, Island);
        Assert.Equal([A, Island], session.Passives);
        Assert.Empty(saves);
    }
}
