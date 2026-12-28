using System.Net.Sockets;

namespace GameServer.Core.Diagnostics;

/// <summary>The accept of the servers' listener loops.</summary>
public static class LocalAccept
{
    static readonly TimeSpan Again = TimeSpan.FromMilliseconds(50);   // an error that stays must not fill the log at full speed

    /// <summary>The next connection. One that was reset before it was accepted fails the accept, not the listener: it is told and the
    /// next one is taken. A stopped listener throws, as <paramref name="accept"/> does then.</summary>
    public static async Task<TcpClient> NextAsync(Func<CancellationToken, ValueTask<TcpClient>> accept, string who, CancellationToken stop = default)
    {
        while (true)
        {
            try { return await accept(stop); }
            catch (SocketException e) { Console.WriteLine($"[{who}] accept failed: {e.Message}"); }
            await Task.Delay(Again, stop);
        }
    }
}
