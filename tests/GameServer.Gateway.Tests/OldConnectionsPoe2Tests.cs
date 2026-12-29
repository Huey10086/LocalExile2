using GameServer.Core.Protocol.Instance;
using Xunit;

namespace GameServer.Gateway.Tests;

/// <summary>The left connection's 0x28 once the player is in the next area (official server, 28 Dec, 1.0.1).</summary>
[Collection(GameServer.TestSupport.SharedState.Name)]
public sealed class OldConnectionsPoe2Tests
{
    static readonly byte[] End = InstanceProtocolPoe2.Disconnect(InstanceProtocolPoe2.NoDisconnectReason);

    [Fact]
    public async Task The_old_connection_ends_when_the_player_has_arrived_and_not_before()
    {
        var sent = new List<byte[]>();
        var end = Poe2OldConnections.End(0xfffffff1, (m, _) => { sent.Add(m); return Task.CompletedTask; });
        Poe2OldConnections.Arrived(0xfffffff2);      // another player's
        await Task.Delay(50);
        Assert.Empty(sent);
        Poe2OldConnections.Arrived(0xfffffff1);
        await end;
        Assert.Equal(End, Assert.Single(sent));
    }

    [Fact]
    public async Task Nobody_arriving_or_a_connection_closed_already_is_no_error()
    {
        var sent = new List<byte[]>();
        await Poe2OldConnections.End(0xfffffff3, (m, _) => { sent.Add(m); return Task.CompletedTask; }, TimeSpan.FromMilliseconds(20));
        Assert.Empty(sent);
        var closed = Poe2OldConnections.End(0xfffffff4, (_, _) => throw new IOException());
        Poe2OldConnections.Arrived(0xfffffff4);
        await closed;
    }
}
