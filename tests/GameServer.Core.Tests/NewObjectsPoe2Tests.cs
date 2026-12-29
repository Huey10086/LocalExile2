using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Objects are made and removed at the end of the client's frame, and nothing about a new one is done before that
/// (InstanceSessionPoe2.NewObjects.cs, Game_POE2_OBJECTS_AT_END).</summary>
[Collection(SharedState.Name)]
public class NewObjectsPoe2Tests : SharedState
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const string Zombie = "Metadata/Monsters/Zombies/CourtGuardZombieUnarmed";
    const uint New = 0x7001, End = uint.MaxValue;

    static (InstanceSessionPoe2 Session, IReadOnlyList<byte[]> Entry) Enter()
    {
        var variety = new Poe2Monsters.Variety(Zombie, 1736, MonsterObjectPoe2.BaseComponents, null, AttackSpeed: 1000, MaximumAttackDistance: 4,
            MovementSpeed: 7, MaxAgroRange: 40);
        var zombie = new Poe2Monster(Zombie, 1736, 2, new MonsterObjectPoe2(230, 200, 100, MonsterObjectPoe2.BaseComponents), variety, null, new Poe2Monsters.Attack(1, 1, 2000, 7, 21391, 26777));
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), monsters: [zombie], random: new Random(1));
        return (s, s.Handle(AreaGenerated, 0));
    }

    static ushort Kind(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);
    static uint Who(byte[] m) => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2));
    static uint Cause(byte[] m) => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(6));
    static bool About(byte[] m) => m.Length >= 13 && Who(m) == New;

    [Theory]
    [InlineData(true, End)]
    [InlineData(false, 0u)]
    public void Objects_are_made_and_removed_at_the_frames_end(bool on, uint cause)
    {
        InstanceProtocolPoe2.ObjectsAtEnd = on;
        Assert.Equal(cause, Cause(InstanceProtocolPoe2.RemoveObject(New)));
        Assert.Equal(cause, Cause(InstanceProtocolPoe2.CreateObject(New, 1, [])));
        var made = Enter().Entry.Where(m => Kind(m) == InstanceProtocolPoe2.CreateObjectId).ToList();
        Assert.True(made.Count >= 2);
        Assert.All(made, m => Assert.Equal(cause, Cause(m)));
    }

    // Of all that is said on entering, nothing about an object is done before the object is made.
    [Fact]
    public void On_entering_nothing_about_an_object_is_done_before_its_creation()
    {
        if (!PresetWorldPoe2.Ready) return;
        InstanceProtocolPoe2.ObjectsAtEnd = true;
        var made = new HashSet<uint>();
        int after = 0;
        foreach (var m in PresetWorldPoe2.InWorld(100, (210, 200)).EnterWorld().Where(m => m.Length >= 13))
            if (Kind(m) == InstanceProtocolPoe2.CreateObjectId) made.Add(Who(m));
            else if (Kind(m) is (>= 0x1c5 and <= 0x1ee) or 0x2f9 or 0x2ff or 0x324 && made.Contains(Who(m))) { after++; Assert.Equal(End, Cause(m)); }
        Assert.True(after > 0);
    }

    // The order, a buff, the heading and its begin, with whatever header: behind the creation, in the order they were said. One about another object keeps its header.
    [Fact]
    public void What_comes_with_a_creation_is_done_behind_it_in_order()
    {
        InstanceProtocolPoe2.ObjectsAtEnd = true;
        var (s, _) = Enter();
        byte[][] said =
        [
            InstanceProtocolPoe2.RemoveObject(New), InstanceProtocolPoe2.CreateObject(New, 1, []),
            InstanceSkillsPoe2.ActionStarted(New, 1, 1, 2, 2, 1, 0), InstanceBuffsPoe2.AddBuff(New, 1, 5),
            InstanceSessionPoe2.InFrame(InstanceBuffsPoe2.RemoveBuff(New, 1), New, 9, 3), InstanceSkillsPoe2.ActionBegins(New),
            InstanceBuffsPoe2.RemoveBuff(0x7002, 1),
        ];
        s.Schedule(1, _ => said);
        var sent = s.Tick(1);
        var about = sent.Where(About).ToList();
        Assert.Equal(said.Take(6).Select(Kind), about.Select(Kind));
        Assert.All(about, m => Assert.Equal((End, (byte)0, (ushort)0), (Cause(m), m[10], BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(11)))));
        Assert.Equal(0u, Cause(Assert.Single(sent, m => m.Length >= 13 && Who(m) == 0x7002)));
        for (int k = 0; k < 6; k++) Assert.Equal(said[k][13..], about[k][13..]);
    }

    // In a later batch the client may still be in the frame that makes it: what would be done at a frame's start waits, what belongs to its own update is right.
    [Fact]
    public void Just_after_a_creation_only_what_has_no_cause_goes_to_the_end()
    {
        InstanceProtocolPoe2.ObjectsAtEnd = true;
        var (s, _) = Enter();
        byte[] plain = InstanceBuffsPoe2.RemoveBuff(New, 1), own = InstanceSessionPoe2.InFrame(plain, New, 9, 3);
        s.Schedule(1, _ => [InstanceProtocolPoe2.CreateObject(New, 1, [])]);
        foreach (double at in new[] { 1.1, 2 }) s.Schedule(at, _ => [plain, own]);
        s.Tick(1);
        Assert.Equal([End, New], s.Tick(1.1).Where(About).Select(Cause));
        Assert.Equal([0u, New], s.Tick(2).Where(About).Select(Cause));
    }
}
