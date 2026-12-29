using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

/// <summary>The chests of an area instance: scattered over the level that is served, the same at every entry, the opened ones known again.</summary>
[Collection(SharedState.Name)]
public sealed class InstanceChestsPoe2Tests : SharedState
{
    static readonly string[] Components = ["Positioned", "BaseEvents", "Animated", "Chest", "Stats", "ObjectMagicProperties", "InteractionAction"];
    static readonly Poe2Chests.Table Table = Poe2Chests.Parse(
        [.. Poe2Chests.Woods.Chests.Select(id => new Poe2Chests.ChestType(id, Components)), new("Boulder", Components, Breakable: true)],
        [.. Poe2Chests.Woods.Clusters.Select(id => new Poe2Chests.Cluster(id, ["Boulder"], Max: 3))]);

    // A generated level: its grid is in the layout and in no capture file.
    static ServerLevelsPoe2.AreaData Level(byte[]? cells) => new("generated", cells, 400, 400, [], new Dictionary<string, int>());
    static readonly ServerLevelsPoe2.AreaData Open = Level([.. Enumerable.Repeat((byte)1, 160_000)]);

    static List<ChestObjectPoe2> Roll(ServerLevelsPoe2.AreaData level, (int, int) arrival, IReadOnlyList<(int X, int Y)> monsters, bool scatter = true) =>
        Program.Poe2RollChests("G1_7", [], level, Table, [arrival], new Random(5), null, monsters, null, scatter);

    [Fact]
    public void Chests_are_scattered_over_a_generated_level()
    {
        var chests = Roll(Open, (10, 10), []);
        Assert.Single(chests, c => !c.Breakable);
        Assert.InRange(chests.Count(c => c.Breakable), 4, 12);
        Assert.Empty(Roll(Open, (10, 10), [], scatter: false));
        Assert.Empty(Roll(Level(null), (10, 10), []));
        Assert.Empty(Roll(Level(new byte[160_000]), (10, 10), []));
    }

    [Fact]
    public void An_instance_keeps_its_chests_and_knows_the_opened_ones_whatever_comes_after_them()
    {
        string key = Guid.NewGuid().ToString(), other = Guid.NewGuid().ToString();
        var first = Program.Poe2InstanceChests(key, () => Roll(Open, (10, 10), []));
        // Another arrival and a monster, each on a chest of the first entry: rolled again the chests would be elsewhere.
        List<ChestObjectPoe2> Again() => Roll(Open, (first[0].GridX, first[0].GridY), [(first[^1].GridX, first[^1].GridY)]);
        Assert.NotEqual(first.Select(c => (c.GridX, c.GridY)), Again().Select(c => (c.GridX, c.GridY)));
        Assert.Same(first, Program.Poe2InstanceChests(key, Again));
        Assert.NotSame(first, Program.Poe2InstanceChests(other, Again));

        // Two quest chests at the first entry, one opened with a scattered one; its quest is done at the second, so only the other comes.
        ChestObjectPoe2 a = Poe2Chests.Of(new("QuestA", Components), 1, 1), b = Poe2Chests.Of(new("QuestB", Components), 2, 2);
        Assert.Empty(Program.Poe2OpenedOf(key, [.. first, a, b]));
        Program.Poe2KeepOpened(key, [.. first, a, b], [1, first.Count]);
        Assert.Equal([1], Program.Poe2OpenedOf(key, [.. first, b]));
        Assert.Equal([1, first.Count + 1], Program.Poe2OpenedOf(key, [.. first, b, a]));
        Assert.Empty(Program.Poe2OpenedOf(other, first));
    }
}
