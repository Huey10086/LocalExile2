using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The client ends at a monster whose variety and level no 0x21 has named (InstanceSessionPoe2.TypesTold.cs).</summary>
[Collection(SharedState.Name)]
public sealed class TypesToldPoe2Tests : IDisposable
{
    const string Zombie = "Metadata/Monsters/Tests/TypesTold";      // no other test's
    const ushort Row = 61736;
    readonly bool _before = InstanceSessionPoe2.TypesTold;
    readonly List<string> _untold = [];
    public void Dispose() => InstanceSessionPoe2.TypesTold = _before;

    InstanceSessionPoe2 Entered(out IReadOnlyList<byte[]> entering, byte level = 7)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58, Mana: 48, ClassRow: 6),
            monsters: [new Poe2Monster(Zombie, Row, level, new MonsterObjectPoe2(230, 200, 100, MonsterObjectPoe2.BaseComponents))], random: new Random(1))
        { MonsterTrace = l => { if (l.StartsWith("lab-untold ", StringComparison.Ordinal)) _untold.Add(l); } };
        entering = s.EnterWorld();
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        return s;
    }

    static ushort Id(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);
    static byte[] Told(byte level) => InstanceProtocolPoe2.MonsterTypes([(Row, level)]);
    static bool Creates(byte[] m, byte level)
    {
        byte[] type = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(type, InstanceEntities.ObjectTypeHash($"{Zombie}@{level}"));
        return Id(m) == InstanceProtocolPoe2.CreateObjectId && m.AsSpan(13, 4).SequenceEqual(type);
    }

    static void Raise(InstanceSessionPoe2 s, byte level)      // as a server would that changes a monster's level and tells nobody
    {
        var all = ((IReadOnlyList<Poe2Monster>)WornStats.Get(s, "_monsters")!).ToList();
        all[0] = all[0] with { Level = level };
        WornStats.Set(s, "_monsters", all);
    }

    // The monster is created so many times over, and that leaves as every batch does.
    static List<byte[]> Created(InstanceSessionPoe2 s, int times)
    {
        var made = Enumerable.Range(0, times).SelectMany(_ => (IEnumerable<byte[]>)WornStats.Call(s, "MonsterCreated", 0, null)!).ToList();
        return [.. (IReadOnlyList<byte[]>)WornStats.Call(s, "WithTypesTold", made)!];
    }

    [Fact]
    public void A_type_nobody_told_is_told_before_its_monster_and_traced_once()
    {
        InstanceSessionPoe2.TypesTold = true;
        var s = Entered(out _);
        Assert.Empty(_untold);
        Raise(s, 9);
        var sent = Created(s, 2);
        int first = sent.FindIndex(m => Creates(m, 9));
        Assert.Equal(Told(9), sent[first - 1]);
        Assert.Equal(2, sent.Count(m => Creates(m, 9)));
        Assert.Single(sent, m => Id(m) == InstanceProtocolPoe2.MonsterTypesId);
        Assert.EndsWith($" {Zombie}@9", Assert.Single(_untold));
    }

    [Fact]
    public void Without_the_switch_it_leaves_as_it_is()
    {
        InstanceSessionPoe2.TypesTold = false;
        var s = Entered(out _);
        Raise(s, 9);
        var sent = Created(s, 1);
        Assert.Contains(sent, m => Creates(m, 9));
        Assert.DoesNotContain(sent, m => Id(m) == InstanceProtocolPoe2.MonsterTypesId);
    }
}
