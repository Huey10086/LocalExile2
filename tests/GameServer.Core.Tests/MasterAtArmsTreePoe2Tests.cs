using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>What the Master at Arms' choices open: the skills, the passives of a warband, the cultures' artefacts and the Weapon Masteries.</summary>
public class MasterAtArmsTreePoe2Tests
{
    static bool Ready => PresetWorldPoe2.Ready && GameServer.Core.Protocol.Poe2Build.Is100;
    static Poe2PassiveTree Tree => PresetWorldPoe2.PassiveTree;
    static Poe2Passives Nodes => PresetWorldPoe2.PassiveNodes;
    const int Row = 19;
    const ushort Start = 62386, Youth = 30726, War = 635, Culture = 34566, Manifold = 50042;

    static byte[] Allocate(ushort node, ushort choice = 0, byte set = 0) =>
        new LoginWriter().U16(InstancePassivesPoe2.AllocateId).U8(0).U16(node).U8(set).U16(choice).U8(0).ToArray();

    // A Master at Arms on the way to a node, without it.
    static InstanceSessionPoe2 Before(ushort node)
    {
        var from = new Dictionary<ushort, ushort> { [Start] = Start };
        var queue = new Queue<ushort>([Start]);
        while (queue.Count > 0)
        {
            ushort at = queue.Dequeue();
            foreach (ushort next in Tree.Find(at)!.Adjacent)
                if (Tree.Find(next)?.Ascendancy == Row && from.TryAdd(next, at)) queue.Enqueue(next);
        }
        var way = new List<ushort>();
        for (ushort back = from[node]; back != Start; back = from[back]) way.Insert(0, back);
        var s = PresetWorldPoe2.WithTree(CharacterClass.Duelist, [], 90, questFlags: ["AscendancyPoints1", "AscendancyPoints2", "AscendancyPoints3", "AscendancyPoints4"]);
        s.Handle(new LoginWriter().U16(InstancePassivesPoe2.AscendancyChoiceId).U8(0).U8(Row).ToArray(), 1);
        foreach (ushort step in way) s.Handle(Allocate(step, Nodes.Find(step)!.Choices?[0] ?? 0), 1);
        return s;
    }

    static bool Takes(InstanceSessionPoe2 s, ushort node, ushort choice = 0, byte set = 0)
    {
        s.Handle(Allocate(node, choice, set), 1);
        return s.Passives.Any(p => (ushort)p == node || p == Poe2Passives.Encode(node, choice));
    }

    [Theory]
    [InlineData(Youth, new[] { 19496, 49529, 52303 })]
    [InlineData(War, new[] { 19007, 19993, 20051 })]
    public void A_selection_gives_the_skill_of_the_option_and_no_other(ushort node, int[] options)
    {
        if (!Ready) return;
        string[] Skills(InstanceSessionPoe2 s) => [.. s.AscendancySkills.Select(e => PresetWorldPoe2.Gems.Gems.First(g => g.Hash == e.Item.TypeHash).Id)];
        Assert.Equal(options, Nodes.Find(node)!.Choices!.Select(c => (int)c));
        Assert.DoesNotContain(Skills(Before(node)), g => options.Any(o => Nodes.Find((ushort)o)!.GrantedGem == g));
        foreach (int option in options)
        {
            var s = Before(node);
            Assert.True(Takes(s, node, (ushort)option));
            foreach (int other in options) Assert.Equal(other == option, Skills(s).Contains(Nodes.Find((ushort)other)!.GrantedGem));
        }
    }

    [Theory]
    [InlineData(19007, new[] { 52449, 15479, 29066, 15234 })]
    [InlineData(19993, new[] { 40578, 26959, 54987, 38214 })]
    [InlineData(20051, new[] { 2349, 5252, 9029, 62321 })]
    public void A_warband_reveals_its_own_four_passives(ushort warband, int[] opened)
    {
        if (!Ready) return;
        var all = Tree.Find(War)!.Adjacent.Where(n => Tree.Find(n)!.UnlockedBy.Count > 0).Select(n => (int)n).ToList();
        Assert.Equal(12, all.Count);
        Assert.All(all, n => Assert.False(Takes(Before(War), (ushort)n)));      // no warband yet
        foreach (int node in all)
        {
            var s = Before(War);
            Assert.True(Takes(s, War, warband));
            Assert.Equal(opened.Contains(node), Takes(s, (ushort)node));
        }
        // The four in their place until then do nothing.
        foreach (ushort blank in new ushort[] { 65349, 2714, 56149, 36093 })
            Assert.All(Nodes.Find(blank)!.Stats, x => Assert.Equal("dummy_master_at_arms_warband_required", x.Id));
    }

    [Fact]
    public void Traditions_of_Combat_opens_one_of_three_cultures()
    {
        if (!Ready) return;
        ushort[] cultures = [37, 1718, 49874];
        Assert.All(cultures, c => Assert.False(Takes(Before(Culture), c)));
        foreach (ushort c in cultures)
        {
            var s = Before(Culture);
            Assert.True(Takes(s, Culture));
            Assert.True(Takes(s, c));
        }
    }

    [Fact]
    public void Manifold_Master_opens_one_free_mastery_for_each_weapon_set()
    {
        if (!Ready) return;
        var s = Before(Manifold);
        Assert.False(Takes(s, 32805, set: 1));
        Assert.True(Takes(s, Manifold));
        int points = s.AscendancyPointsLeft;
        Assert.False(Takes(s, 32805));          // never on the main tree
        Assert.True(Takes(s, 32805, set: 1));
        Assert.False(Takes(s, 46444, set: 1));  // one a set
        Assert.True(Takes(s, 46444, set: 2));
        Assert.Equal(points, s.AscendancyPointsLeft);
    }
}
