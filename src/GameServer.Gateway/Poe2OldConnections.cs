using System.Collections.Concurrent;
using GameServer.Core.Protocol.Instance;

/// <summary>
/// The end of the connection a player leaves with an area change. Recorded on the official server, 28 Dec, 1.0.1 (57 of 60 changes, the
/// others in unread stretches): the old connection gets 0x28 when the new one has sent its first messages (median 0.03 s after its
/// 0x21, from 0.23 s before to 0.10 s after). The client stores the reason in that connection's own object and closes its socket
/// (0x14251b240 in 27643583), so the new one is not touched. The recording does not hold the reason; the one without a text is sent.
/// </summary>
internal static class Poe2OldConnections
{
    /// <summary><c>Game_POE2_OLD_CONNECTION_END=0</c>: nothing is sent, the client closes the old connection by itself.</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_OLD_CONNECTION_END") != "0";

    /// <summary>How long an arrival is waited for.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(2);

    private static readonly ConcurrentDictionary<uint, TaskCompletionSource> Waiting = [];

    /// <summary>Tells the old connection of its end once the player has arrived with <paramref name="ticket"/>.</summary>
    public static async Task End(uint ticket, Func<byte[], string?, Task> send, TimeSpan? longest = null)
    {
        var arrival = Waiting[ticket] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await arrival.Task.WaitAsync(longest ?? Longest);
            if (Enabled) await send(InstanceProtocolPoe2.Disconnect(InstanceProtocolPoe2.NoDisconnectReason), "0x28 disconnect: the player is in the next area");
        }
        // Nobody arrived, or the client had closed the old connection already.
        catch (Exception e) when (e is TimeoutException or IOException or ObjectDisposedException or OperationCanceledException or System.Net.Sockets.SocketException) { }
        finally { Waiting.TryRemove(new(ticket, arrival)); }
    }

    /// <summary>The player's new connection has its area (0x1e).</summary>
    public static void Arrived(uint ticket)
    {
        if (Waiting.TryGetValue(ticket, out var arrival)) arrival.TrySetResult();
    }
}
