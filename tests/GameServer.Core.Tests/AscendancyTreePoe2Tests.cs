using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Every ascendancy the client offers, walked on the real tree with the client's own messages: the start, the points,
/// the choices, a refund and a relog, for each of its nodes.</summary>
public class AscendancyTreePoe2Tests
{
    static readonly string[] AllPoints = ["AscendancyPoints1", "AscendancyPoints2", "AscendancyPoints3", "AscendancyPoints4"];

    static bool Ready => PresetWorldPoe2.Ready && GameServer.Core.Protocol.Poe2Build.Is100;
    static Poe2PassiveTree Tree => PresetWorldPoe2.PassiveTree;
    static Poe2Passives Nodes => PresetWorldPoe2.PassiveNodes;

    static byte[] Allocate(ushort node, ushort choice = 0, byte set = 0) =>
        new LoginWriter().U16(InstancePassivesPoe2.AllocateId).U8(0).U16(node).U8(set).U16(choice).U8(0).ToArray();
    static byte[] Refund(ushort node) => new LoginWriter().U16(InstancePassivesPoe2.RefundId).U8(0).U16(node).U8(0).ToArray();
    static byte[] Choose(int row) => new LoginWriter().U16(InstancePassivesPoe2.AscendancyChoiceId).U8(0).U8((byte)row).ToArray();

    static InstanceSessionPoe2 Enter(CharacterClass c, IEnumerable<int> passives, IEnumerable<string>? flags = null) =>
        PresetWorldPoe2.WithTree(c, [.. passives], 90, questFlags: flags ?? [.. AllPoints, .. Flagged().Select(f => Tree.Find((ushort)f[0])!.QuestFlag!).Distinct()]);

    // The ascendancy nodes behind a quest flag.
    public static IEnumerable<object[]> Flagged() => !Ready ? [[(ushort)0]] :
        Enumerable.Range(1, ushort.MaxValue).Select(n => Tree.Find((ushort)n)).Where(n => n is { QuestFlag: not null, Ascendancy: not null }).Select(n => new object[] { n!.GraphId });

    public static IEnumerable<object[]> Ascendancies() => !Ready ? [["", 0, 0]] :
        Tree.Ascendancies.Where(a => !a.Disabled && a.Base is null && !a.Name.StartsWith("[DNT", StringComparison.Ordinal))
            .Select(a => new object[] { a.Name, a.Row, (int)Enum.GetValues<CharacterClass>().First(c => Poe2Classes.Of(c).Index == a.Character) });

    // The nodes to take, in order, from the start to the node (without the start); a node's locks come first.
    internal static List<ushort> Way(ushort start, ushort to)
    {
        var from = new Dictionary<ushort, ushort> { [start] = start };
        var queue = new Queue<ushort>([start]);
        while (queue.Count > 0)
        {
            ushort at = queue.Dequeue();
            foreach (ushort next in Tree.Find(at)!.Adjacent)
                if (Tree.Find(next)?.Ascendancy == Tree.Find(start)!.Ascendancy && from.TryAdd(next, at)) queue.Enqueue(next);
        }
        var way = new List<ushort>();
        for (ushort back = to; back != start; back = from[back]) way.Insert(0, back);
        return way;
    }

    static Dictionary<string, int> Stats(InstanceSessionPoe2 s) =>
        ((IEnumerable<(string Id, uint Key, int Value)>)WornStats.Call(s, "PassiveModifiers")!).GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.Sum(m => m.Value));

    static string Text(Dictionary<string, int> stats) => string.Join(" ", stats.Where(s => s.Value != 0).OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key}={s.Value}"));

    static Dictionary<string, int> Plus(Dictionary<string, int> stats, Poe2Passives.Node node)
    {
        var sum = new Dictionary<string, int>(stats);
        // Gem Studded's parts hold for the most numerous colour of support alone, and nothing is socketed here
        // (AscendancyGemsPoe2Tests has them with gems).
        foreach (var (id, _, value) in node.Stats)
            if (!id.EndsWith("_support_count_highest", StringComparison.Ordinal)) sum[id] = sum.GetValueOrDefault(id) + value;
        return sum;
    }

    // GoldRespecPrices at level 50 is 1089, GameConstants AscendancyRespecCost 5.
    [Fact]
    public void At_level_50_a_refund_costs_1089_gold_and_an_ascendancy_nodes_5445()
    {
        if (!Ready) return;
        var titan = Tree.Ascendancies.Single(a => a.Name == "Titan");
        ushort start = Enumerable.Range(1, ushort.MaxValue).Select(n => Tree.Find((ushort)n)).Single(n => n is { AscendancyStart: true } && n.Ascendancy == titan.Row)!.GraphId;
        ushort own = Tree.Find(start)!.Adjacent.First(n => Tree.Find(n) is { Ascendancy: not null, Free: false, MultipleChoice: false, Option: false });
        ushort main = Enumerable.Range(1, ushort.MaxValue).Select(n => (ushort)n).First(n => Tree.Find(n) is { Ascendancy: null, Free: false, MultipleChoice: false } && Nodes.Find(n) is { Attribute: false, JewelSocket: false });
        foreach (var (node, price) in new[] { (own, 5445u), (main, 1089u) })
        {
            var s = PresetWorldPoe2.WithTree(CharacterClass.Warrior, [node, Poe2Passives.EncodeAscendancy((byte)titan.ClassNo)], 50, questFlags: AllPoints);
            uint before = s.Gold;
            s.Handle(Refund(node), 0);
            Assert.DoesNotContain((int)node, s.Passives.Select(p => (int)p));
            Assert.Equal(price, before - s.Gold);
        }
    }

    [Theory]
    [MemberData(nameof(Ascendancies))]
    public void Every_node_is_taken_from_its_start_gives_its_stats_and_choices_and_comes_back(string name, int row, int of)
    {
        if (!Ready) return;
        var c = (CharacterClass)of;
        var nodes = Enumerable.Range(1, ushort.MaxValue).Select(n => Tree.Find((ushort)n)).Where(n => n?.Ascendancy == row).Select(n => n!).ToList();
        ushort start = Assert.Single(nodes, n => n.AscendancyStart).GraphId;
        var wrong = new List<string>();
        void Check(bool ok, string what) { if (!ok) wrong.Add(what); }
        int walked = 0;
        foreach (var node in nodes.Where(n => !n.AscendancyStart && !n.SetOnly && n.UnlockedBy.Count == 0))
        {
            var skill = Nodes.Find(node.GraphId)!;
            var way = Way(start, node.GraphId);
            string at = $"{name} {node.GraphId} {skill.Name}";
            // Without the ascendancy the start is no root.
            var s = Enter(c, []);
            s.Handle(Allocate(way[0], Nodes.Find(way[0])!.Choices?[0] ?? 0), 1);
            Check(s.Passives.Count == 0, $"{at}: taken without the ascendancy");
            s.Handle(Choose(row), 1);
            foreach (ushort step in way[..^1]) s.Handle(Allocate(step, Nodes.Find(step)!.Choices?[0] ?? 0), 1);
            var (before, points, passives, sets) = (Stats(s), s.AscendancyPointsLeft, s.PassivePointsLeft, s.WeaponSetPointsLeft);
            Check(points == 8 - way[..^1].Count(n => Tree.Find(n) is { Free: false, Option: false }), $"{at}: {points} points before");
            if (skill.Choices is not null)
            {
                s.Handle(Allocate(node.GraphId), 1);
                Check(!s.Passives.Contains(node.GraphId), $"{at}: taken without a choice");
            }
            foreach (ushort choice in skill.Choices ?? [0])
            {
                s.Handle(Allocate(node.GraphId, choice), 1);
                walked++;
                var effect = choice == 0 ? skill : Nodes.Find(choice)!;
                Check(s.Passives.Contains(Poe2Passives.Encode(node.GraphId, choice)), $"{at}: not taken as {choice}");
                Check(Text(Stats(s)) == Text(Plus(before, effect)), $"{at} {effect.Name}: stats {Text(Stats(s))}, expected {Text(Plus(before, effect))}");
                Check(s.AscendancyPointsLeft == points - (node.Free || node.Option ? 0 : 1), $"{at}: {s.AscendancyPointsLeft} points left of {points}");
                Check(s.PassivePointsLeft == passives + skill.Points, $"{at}: {s.PassivePointsLeft} passive points, {passives} before");
                Check(s.WeaponSetPointsLeft == sets + node.WeaponPoints, $"{at}: {s.WeaponSetPointsLeft} weapon set points, {sets} before");
                if (effect.GrantedGem is { } gem)
                    Check(s.AscendancySkills.Count(e => PresetWorldPoe2.Gems.Gems.First(g => g.Id == gem).Hash == e.Item.TypeHash) == 1, $"{at}: no {gem}");
                var again = Enter(c, s.Passives);
                Check(again.Passives.Order().SequenceEqual(s.Passives.Order()) && Text(Stats(again)) == Text(Stats(s)), $"{at}: another tree after a relog");
            }
            if (way.Count > 1)
            {
                s.Handle(Refund(way[0]), 2);
                // Unless it hangs on another way too.
                Check(s.Passives.Contains(Poe2Passives.Encode(way[0], Nodes.Find(way[0])!.Choices?[0] ?? 0)), $"{at}: its way was refunded under it");
            }
            s.Handle(Refund(node.GraphId), 2);
            Check(Text(Stats(s)) == Text(before) && s.AscendancyPointsLeft == points && s.PassivePointsLeft == passives, $"{at}: not given back");
        }
        Assert.True(walked >= 10, $"{walked} nodes");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Theory]
    [MemberData(nameof(Flagged))]
    public void A_node_behind_a_quest_flag_needs_it(ushort node)
    {
        if (!Ready) return;
        int row = Tree.Find(node)!.Ascendancy!.Value;
        var pick = Tree.Ascendancies.First(a => a.Row == row);
        var c = Enum.GetValues<CharacterClass>().First(x => Poe2Classes.Of(x).Index == pick.Character);
        ushort start = Enumerable.Range(1, ushort.MaxValue).Select(n => Tree.Find((ushort)n)).Single(n => n is { AscendancyStart: true } && n.Ascendancy == row)!.GraphId;
        foreach (bool unlocked in new[] { false, true })
        {
            var s = Enter(c, [], unlocked ? null : AllPoints);
            s.Handle(Choose(row), 1);
            foreach (ushort step in Way(start, node)) s.Handle(Allocate(step, Nodes.Find(step)!.Choices?[0] ?? 0), 1);
            Assert.Equal(unlocked, s.Passives.Contains(node));
        }
    }

    [Fact]
    public void The_Unseen_Path_opens_the_passives_only_an_Oracle_can_take()
    {
        if (!Ready) return;
        const ushort UnseenPath = 5571;
        int row = Tree.Find(UnseenPath)!.Ascendancy!.Value;
        var pick = Tree.Ascendancies.First(a => a.Row == row);
        var c = Enum.GetValues<CharacterClass>().First(x => Poe2Classes.Of(x).Index == pick.Character);
        var all = Enumerable.Range(1, ushort.MaxValue).Select(n => Tree.Find((ushort)n)).OfType<Poe2PassiveTree.Node>().ToList();
        ushort oracle = all.Single(n => n.AscendancyStart && n.Ascendancy == row).GraphId;
        var opened = all.Where(n => n.UnlockedBy.SequenceEqual([UnseenPath])).Select(n => n.GraphId).ToHashSet();
        Assert.True(opened.Count > 150, $"{opened.Count}");
        // The nearest of them that lies beside ordinary passives: taken by its way from the class's start.
        ushort root = Tree.ClassRoots(pick.Character!.Value).First();
        int Encoded(ushort n) => Poe2Passives.Encode(n, Nodes.Find(n)?.Choices?[0] ?? 0);
        var first = opened.Where(n => Nodes.Find(n) is { Stats.Count: > 0, Choices: null }).Select(n => (Node: n, Way: Way(root, n)))
            .Where(w => w.Way[..^1].All(n => !opened.Contains(n))).OrderBy(w => w.Way.Count).Take(5).ToList();
        Assert.Equal(5, first.Count);
        foreach (var (node, way) in first)
            foreach (bool open in new[] { false, true })
            {
                var s = Enter(c, [Poe2Passives.EncodeAscendancy((byte)pick.ClassNo), .. way[..^1].Select(Encoded), .. open ? Way(oracle, UnseenPath).Select(Encoded) : []]);
                var before = Stats(s);
                s.Handle(Allocate(node), 1);
                Assert.Equal(open, s.Passives.Contains(node));
                Assert.Equal(Text(open ? Plus(before, Nodes.Find(node)!) : before), Text(Stats(s)));
            }
    }

    [Fact]
    public void Path_Seeker_opens_the_other_classes_nodes_beside_its_paths()
    {
        if (!Ready) return;
        const ushort PathSeeker = 16433;
        int row = Tree.Find(PathSeeker)!.Ascendancy!.Value;
        ushort start = Enumerable.Range(1, ushort.MaxValue).Select(n => Tree.Find((ushort)n)).Single(n => n is { AscendancyStart: true } && n.Ascendancy == row)!.GraphId;
        var paths = Tree.Find(PathSeeker)!.Adjacent.Where(n => Tree.Find(n)!.Option).ToList();
        Assert.Equal(2, paths.Count);
        foreach (ushort path in paths)
        {
            ushort beside = Tree.Find(path)!.Adjacent.First(n => Tree.Find(n) is { Ascendancy: null });
            var s = Enter(CharacterClass.Ranger, []);
            s.Handle(Choose(row), 1);
            foreach (ushort step in Way(start, PathSeeker)) s.Handle(Allocate(step), 1);
            ushort choice = Nodes.Find(beside)!.Choices?[0] ?? 0;
            s.Handle(Allocate(beside, choice), 1);
            Assert.DoesNotContain(Poe2Passives.Encode(beside, choice), s.Passives);
            s.Handle(Allocate(path), 1);
            s.Handle(Allocate(beside, choice), 1);
            Assert.Contains(Poe2Passives.Encode(beside, choice), s.Passives);
        }
    }
}
