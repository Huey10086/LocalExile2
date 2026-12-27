using GameServer.Core.Protocol.Instance;

// Each gateway connection can hand off one area. A server frame can request that
// handoff while the input loop is asleep in ReadAsync. Wake only that read when
// the leave acknowledgement times out, keeping the connection open for 0x29.
internal sealed class Poe2LeaveWait(TimeSpan timeout, CancellationToken stop) : IDisposable
{
    private readonly CancellationTokenSource _read = CancellationTokenSource.CreateLinkedTokenSource(stop);
    private int _armed;

    // Inspect outgoing ids before build-specific translation and encryption.
    public void Observe(ReadOnlySpan<byte> message)
    {
        if (message.Length >= 2 && (message[0] << 8 | message[1]) == InstanceProtocolPoe2.ChangeAreaId
            && Interlocked.Exchange(ref _armed, 1) == 0)
            _read.CancelAfter(timeout);
    }

    public bool Due(bool acknowledged) =>
        !stop.IsCancellationRequested && Volatile.Read(ref _armed) != 0 && (acknowledged || _read.IsCancellationRequested);

    public CancellationToken ReadToken(bool transferred) => transferred ? stop : _read.Token;
    public void Dispose() => _read.Dispose();
}
