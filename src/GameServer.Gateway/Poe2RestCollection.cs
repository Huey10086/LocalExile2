using System.Diagnostics;

/// <summary>A full garbage collection at a moment when nobody plays: a character has entered an area, its first frame is not sent yet, and
/// no other character is in the world. When the PC's memory is nearly used up (the runtime's own limit, 90 %), the runtime makes such a
/// collection soon after the loading in any case, and everything stands still for it, 142 ms in the middle of a fight. After one made
/// here there is no reason left for that one. With enough memory nothing is done. <c>Game_POE2_REST_COLLECTION=0</c> turns it off.</summary>
internal sealed class Poe2RestCollection(Func<(long InUse, long High)> memory, Action collect)
{
    public static readonly Poe2RestCollection Server = new(
        () => Environment.GetEnvironmentVariable("Game_POE2_REST_COLLECTION") != "0" && GC.GetGCMemoryInfo(GCKind.Any) is var last ? (last.MemoryLoadBytes, last.HighMemoryLoadThresholdBytes) : (0, 0),
        () =>
        {
            long start = Stopwatch.GetTimestamp();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            Console.WriteLine(FormattableString.Invariant($"[gateway] garbage collected before the first frame: {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms, {GC.GetTotalMemory(false) >> 20} MB in use"));
        });

    private readonly Lock _lock = new();
    private int _playing;

    /// <summary>A character's frames are about to begin.</summary>
    public void Enter()
    {
        lock (_lock)
        {
            // From nine tenths of the limit on: a fight adds to it.
            if (_playing++ == 0 && memory() is (var inUse, > 0 and var high) && inUse >= high / 10 * 9) collect();
        }
    }

    /// <summary>Its frames have ended.</summary>
    public void Leave()
    {
        lock (_lock) _playing--;
    }
}
