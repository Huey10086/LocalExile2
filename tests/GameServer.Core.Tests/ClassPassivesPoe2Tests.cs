using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The passives that are another one for some classes (ClassPassiveSkillOverrides, <see cref="Poe2PassiveTree.ClassOverrides"/>):
/// the node keeps its id, its place and its kind and grants the other's stats.</summary>
[Collection(SharedState.Name)]
public class ClassPassivesPoe2Tests : SharedState
{
    const int Ranger = 2, Duelist = 3, Warrior = 6;
    const ushort Own = 100, ForDuelist = 101, ForVariant = 102, Hulking = 103;

    static readonly bool Ready = PresetWorldPoe2.Ready && PresetWorldPoe2.TreeRows.ClassOverrides.Count > 0;

    static Dictionary<int, IReadOnlyDictionary<ushort, ushort>> For(int row, ushort node, ushort other) =>
        new() { [row] = new Dictionary<ushort, ushort> { [node] = other } };

    // As in the client's tree, the other nodes are not in the graph.
    static readonly Poe2PassiveTree Tree = new(new Dictionary<ushort, Poe2PassiveTree.Node> { [Own] = new(Own, []), [Hulking] = new(Hulking, []) },
        new Dictionary<ushort, IReadOnlyList<int>>(), [new(7, "Base", "Base", Duelist, 1), new(8, "Variant", "Variant", Duelist, 2, Base: 7)])
    { ClassOverrides = For(Duelist, Own, ForDuelist), Overrides = For(8, Own, ForVariant) };

    static readonly Poe2Passives Nodes = new(new[]
    {
        new Poe2Passives.Node(Own, "own", "Own", [("projectile_damage_+%", 1, 10)]), new(ForDuelist, "duelist", "For the Duelist", [("attack_damage_+%", 2, 10)]),
        new(ForVariant, "variant", "For the variant", [("spell_damage_+%", 3, 10)]), new(Hulking, "hulking", "Hulking", [("small_passives_effect_+%", 4, 50)], Notable: true),
    }.ToDictionary(n => n.GraphId));

    [Fact]
    public void The_ascendancys_override_goes_before_the_classes()
    {
        Assert.Equal(ForDuelist, Tree.EffectOf(Own, Duelist, 0));
        Assert.Equal(ForDuelist, Tree.EffectOf(Own, Duelist, 1));
        Assert.Equal(ForVariant, Tree.EffectOf(Own, Duelist, 2));
        Assert.Equal(Own, Tree.EffectOf(Own, Ranger, 0));
        Assert.Equal(Hulking, Tree.EffectOf(Hulking, Duelist, 0));
    }

    [Fact]
    public void An_overridden_node_stays_small_and_keeps_what_a_jewel_does_to_it()
    {
        List<(string, int)> Of(int row, Poe2Passives.JewelEffects? jewels, params ushort[] nodes) =>
            [.. Nodes.Modifiers(nodes.Select(n => (n, (ushort)0)), Tree, jewels, n => Tree.EffectOf(n, row, 0)).Where(s => s.Key != 4).Select(s => (s.Id, s.Value))];
        Assert.Equal([("projectile_damage_+%", 10)], Of(Ranger, null, Own));
        Assert.Equal([("attack_damage_+%", 10)], Of(Duelist, null, Own));
        Assert.Equal([("attack_damage_+%", 15)], Of(Duelist, null, Own, Hulking));
        var jewels = new Poe2Passives.JewelEffects();
        jewels.Raise(Own, 20);
        jewels.Add(Own, "maximum_life_+%", 5, 5);
        Assert.Equal([("attack_damage_+%", 12), ("maximum_life_+%", 6)], Of(Duelist, jewels, Own));
        jewels.Nothing.Add(Own);
        Assert.Empty(Of(Duelist, jewels, Own));
    }

    [Fact]
    public void A_save_counts_its_classs_nodes()
    {
        Assert.Equal(["attack_damage_+%"], Nodes.ModifiersOf([Own], 0, Tree, Duelist).Select(s => s.Id));
        Assert.Equal(["projectile_damage_+%"], Nodes.ModifiersOf([Own], 0, Tree, Ranger).Select(s => s.Id));
        Assert.Equal(["spell_damage_+%"], Nodes.ModifiersOf([Own, Poe2Passives.EncodeAscendancy(2)], 0, Tree, Duelist).Select(s => s.Id));
    }

    [Theory]
    [InlineData(""", "classOverrides":{"3":{"100":101}}""", ForDuelist)]
    [InlineData("", Own)]   // a file from before the script wrote it
    public void The_overrides_load_from_the_file(string more, ushort granted)
    {
        string path = Path.Combine(Path.GetTempPath(), $"tree-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{"roots":{},"nodes":{"100":{"adj":[]}}""" + more + "}");
        try { Assert.Equal(granted, Poe2PassiveTree.Load(path).EffectOf(Own, Duelist, 0)); }
        finally { File.Delete(path); }
    }

    // ---- The client's own tables ----

    [Fact]
    public void Every_override_of_every_class_is_known_and_outside_the_graph()
    {
        if (!Ready) return;
        var tree = PresetWorldPoe2.TreeRows;
        Assert.Equal([0, 1, 3, 4, 6, 8, 9, 10, 11], tree.ClassOverrides.Keys.Order());
        Assert.Equal(255, tree.ClassOverrides.Values.Sum(c => c.Count));
        foreach (var (row, nodes) in tree.ClassOverrides)
            foreach (var (node, other) in nodes)
            {
                Assert.True(tree.Find(other) is null && PresetWorldPoe2.Passives.Find(other) is not null, $"{row}: {node} -> {other}");
                Assert.Equal(PresetWorldPoe2.Passives.Find(other)!.Stats, PresetWorldPoe2.Passives.ModifiersOf([node], 0, tree, row));
            }
    }

    static int Stat(CharacterClass @class, string stat, params int[] nodes) => PresetWorldPoe2.WithTree(@class, nodes).PassiveStatBag().GetValueOrDefault(stat);

    [Fact]
    public void Ricochet_is_Armed_to_the_Teeth_for_the_Duelist()
    {
        if (!Ready) return;
        Assert.Equal((15, 0), (Stat(CharacterClass.Ranger, "projectile_damage_+%", 41210), Stat(CharacterClass.Ranger, "melee_damage_+%", 41210)));
        Assert.Equal((0, 15), (Stat(CharacterClass.Duelist, "projectile_damage_+%", 41210), Stat(CharacterClass.Duelist, "melee_damage_+%", 41210)));
    }

    [Fact]
    public void Raw_Power_is_Raw_Destruction_for_the_Witch()
    {
        if (!Ready) return;
        Assert.Equal((20, 0), (Stat(CharacterClass.Sorceress, "spell_damage_+%", 51184), Stat(CharacterClass.Sorceress, "minion_damage_+%", 51184)));
        Assert.Equal((16, 16), (Stat(CharacterClass.Witch, "spell_damage_+%", 51184), Stat(CharacterClass.Witch, "minion_damage_+%", 51184)));
    }

    // 64284, a small Melee Damage, is another node of the same stats for the Warrior; Hulking Form (30115) still raises it.
    [Fact]
    public void Hulking_Form_raises_a_small_passive_that_is_another_one_for_the_class()
    {
        if (!Ready) return;
        Assert.NotEqual(64284, PresetWorldPoe2.TreeRows.EffectOf(64284, Warrior, 0));
        int plain = Stat(CharacterClass.Warrior, "melee_damage_+%", 64284);
        Assert.True(plain > 0);
        Assert.Equal(plain * 3 / 2, Stat(CharacterClass.Warrior, "melee_damage_+%", 64284, 30115));
    }

    [Fact]
    public void An_allocation_in_the_world_gives_the_classs_stats_and_a_refund_takes_them()
    {
        if (!Ready) return;
        // The Duelist's start and the way to 59915, Projectile Damage, for him Attack Damage.
        var tree = PresetWorldPoe2.TreeRows;
        ushort root = tree.ClassRoots(Duelist).Single();
        var way = Way(tree, root, 59915);
        var s = PresetWorldPoe2.WithTree(CharacterClass.Duelist, [.. way.SkipLast(1).Select(n => (int)n)]);
        int before = s.PassiveStatBag().GetValueOrDefault("attack_damage_+%");
        s.Handle(new LoginWriter().U16(InstancePassivesPoe2.AllocateId).U8(0).U16(59915).U8(0).U16(0).U8(0).ToArray(), 1);
        Assert.Contains(s.Passives, p => (ushort)p == 59915);
        Assert.Equal((before + 10, 0), (s.PassiveStatBag().GetValueOrDefault("attack_damage_+%"), s.PassiveStatBag().GetValueOrDefault("projectile_damage_+%")));
        s.Handle(new LoginWriter().U16(InstancePassivesPoe2.RefundId).U8(0).U16(59915).U8(0).ToArray(), 2);
        Assert.DoesNotContain(s.Passives, p => (ushort)p == 59915);
        Assert.Equal(before, s.PassiveStatBag().GetValueOrDefault("attack_damage_+%"));
    }

    static List<ushort> Way(Poe2PassiveTree tree, ushort from, ushort to)
    {
        var came = new Dictionary<ushort, ushort> { [from] = from };
        var queue = new Queue<ushort>([from]);
        while (queue.TryDequeue(out ushort at) && at != to)
            foreach (ushort next in tree.Find(at)!.Adjacent)
                if (tree.Find(next) is { Ascendancy: null } && came.TryAdd(next, at)) queue.Enqueue(next);
        List<ushort> way = [];
        for (ushort at = to; at != from; at = came[at]) way.Insert(0, at);
        return way;
    }
}
