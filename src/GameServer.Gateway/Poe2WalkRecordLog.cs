using System.Diagnostics;
using System.Globalization;
using GameServer.Core.Protocol.Instance;

/// <summary>One line for each record of the walk contract (Game_POE2_WALK_RECORDS), written to the file that
/// Game_POE2_WALK_RECORDS_LOG names: when its bytes were read, how long it waited for the session, how long the session took, and
/// how far it was from the server's cell.</summary>
internal sealed class Poe2WalkRecordLog : IDisposable
{
    private readonly StreamWriter _file;
    private readonly List<InstanceSessionPoe2.WalkRecord> _seen = [];
    private long _arrived = Stopwatch.GetTimestamp();
    private int _lines;
    private double _away, _paused;
    private TimeSpan _pauses = GC.GetTotalPauseDuration();

    public static Poe2WalkRecordLog? For(InstanceSessionPoe2 session) =>
        session.WalkRecords && Environment.GetEnvironmentVariable("Game_POE2_WALK_RECORDS_LOG") is { Length: > 0 } path ? new(session, path) : null;

    private Poe2WalkRecordLog(InstanceSessionPoe2 session, string path)
    {
        _file = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite));
        _file.WriteLine("read_qpc\tqueue_ms\thandling_ms\tx\ty\tserver_x\tserver_y\tgap\tallowed\tresult\taway_ms\tgc_ms");
        session.WalkRecordSeen = _seen.Add;   // called by Handle, on the read loop
    }

    /// <summary>The read loop has read again. <paramref name="asked"/> is when it asked for these bytes: from the read before until then
    /// it was busy with the messages before (away_ms), and bytes that came meanwhile waited unread. gc_ms is how long the
    /// runtime stood still for garbage collection since the read before.</summary>
    public void Arrived(long asked)
    {
        _away = Stopwatch.GetElapsedTime(_arrived, asked).TotalMilliseconds;
        _arrived = Stopwatch.GetTimestamp();
        var pauses = GC.GetTotalPauseDuration();
        (_paused, _pauses) = ((pauses - _pauses).TotalMilliseconds, pauses);
        if (_paused > 5 && GC.GetGCMemoryInfo(GCKind.Any) is var last)
            Console.WriteLine(FormattableString.Invariant($"[gateway] garbage collection stood {_paused:0} ms; the last: generation {last.Generation}, concurrent {last.Concurrent}, compacted {last.Compacted}, heap {last.HeapSizeBytes >> 20} MB, promoted {last.PromotedBytes >> 20} MB, the PC's memory in use {last.MemoryLoadBytes >> 20} of {last.TotalAvailableMemoryBytes >> 20} MB, high from {last.HighMemoryLoadThresholdBytes >> 20}"));
    }

    public void Handled()
    {
        long done = Stopwatch.GetTimestamp();
        foreach (var r in _seen)
            _file.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{_arrived}\t{Stopwatch.GetElapsedTime(_arrived, r.Locked).TotalMilliseconds:0.000}\t{Stopwatch.GetElapsedTime(r.Locked, done).TotalMilliseconds:0.000}\t{r.Cell.X}\t{r.Cell.Y}\t{r.Before.X}\t{r.Before.Y}\t{r.Gap:0.00}\t{r.Allowed:0.00}\t{r.Result}\t{_away:0.000}\t{_paused:0.000}"));
        _lines += _seen.Count;
        _seen.Clear();
        if (_lines < 60) return;
        _file.Flush();
        _lines = 0;
    }

    public void Dispose() => _file.Dispose();
}
