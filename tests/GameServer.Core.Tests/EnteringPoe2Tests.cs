using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The order of the messages on entering an area, as recorded on the official server (28 Dec, 1.0.1).</summary>
[Collection(nameof(EnteringPoe2Tests)), CollectionDefinition(nameof(EnteringPoe2Tests), DisableParallelization = true)]
public sealed class EnteringPoe2Tests : IDisposable
{
    readonly bool _before = InstanceSessionPoe2.EnterAreaLast;
    public void Dispose() => InstanceSessionPoe2.EnterAreaLast = _before;

    const int CreateObject = 0x2f7, Area = 0x23, Skills = 0x66, Tree = 0x3a, Gold = 0x2db, Waypoints = 0x5a, Inventories = 0xdf, Player = 0x24;

    static ServerObjectPoe2 Npc(int x) => new("Metadata/NPC/Four_Act1/Renly", x, 200,
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable"]) { NpcRow = 275 };

    static List<byte[]> Enter(bool last, out InstanceSessionPoe2 session)
    {
        InstanceSessionPoe2.EnterAreaLast = last;
        session = new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30), walkSpeed: 10, serverObjects: [Npc(210), Npc(900)],
            questFlags: ["Met-Renly"], quests: new Poe2Quests(["Met-Renly"], [new("G1_town", 0x3f70, 1, true)]), area: Poe2Areas.ById("G1_town"));
        return [.. session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0)];
    }

    static int Id(byte[] m) => m[0] << 8 | m[1];
    static int At(List<byte[]> sent, int id) => sent.FindIndex(m => Id(m) == id);
    static int Created(List<byte[]> sent, uint id) =>
        sent.FindIndex(m => Id(m) == CreateObject && System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2)) == id);

    [Fact]
    public void Enter_area_follows_what_the_player_has_and_the_objects_near_her()
    {
        var sent = Enter(true, out var session);
        int[] order = [At(sent, Player), At(sent, Inventories), At(sent, Skills), At(sent, Tree), At(sent, Gold), At(sent, Waypoints),
            Created(sent, session.PlayerId), Created(sent, session.ServerObjectId(0)), At(sent, Area), Created(sent, session.ServerObjectId(1))];
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);
    }

    [Fact]
    public void Both_orders_send_the_same_messages()
    {
        static List<string> Texts(List<byte[]> sent) => [.. sent.Select(Convert.ToHexString).Order()];
        var before = Enter(false, out var session);
        Assert.True(Created(before, session.ServerObjectId(0)) > At(before, Area));
        Assert.Equal(Texts(before), Texts(Enter(true, out _)));
    }
}
