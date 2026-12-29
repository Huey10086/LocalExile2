namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// How far the client has played its world when it takes in what the server sends now. The client applies the messages of a frame at the
/// frame's start and then plays the frame through (<see cref="Poe2FrameClock"/>), each frame for itself, even when it has fallen behind. So a
/// message is certain to come after something of the client's own (a clip's end, a projectile's release, an action's start) when its frame
/// begins at or after that, and what has to come after it waits for such a frame, not for a time of ours.
/// The frames go on whatever happens; without the Gateway's frame clock (Game_POE2_PRECISE_FRAMES=0) every tick ends one, and its time counts.
/// So nothing can hang.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The time the frames ended so far reach (<see cref="Poe2FrameClock.WorldEnd"/>), on the clock of <see cref="Tick"/>; null while
    /// no frame clock runs: then the last tick's time. Not set (no Gateway): each call's messages are a frame of their own.</summary>
    public Func<double?>? FramesReach { get; set; }

    /// <summary>The frames are whole beats (<see cref="Poe2FrameClock.WholeFrames"/>; set by the Gateway): whatever is sent belongs to the frame under way, which the
    /// client plays from its start.</summary>
    public bool WholeFrames { get; set; }

    private double _framedAt = double.NegativeInfinity;     // without the clock: the time of the last call that ended a frame, the game's
    private bool _onBeat;                                   // a tick's messages go into the frame under way, all others begin one (Poe2FrameClock.Flush)

    // The official server never tells one, but its first frame end comes before "enter area". Ours comes 0.1 s after it, and in the three entries without this message
    // (29 Dec) the client's world stood still, whatever frame ends came.
    private static IEnumerable<byte[]> FrameLengthTold() => [InstanceProtocolPoe2.FrameLength(FrameMs)];

    // The start of the client's frame that takes in what this call sends, on the game's clock.
    private double FrameBegins()
    {
        if (FramesReach?.Invoke() is not { } reach) return _framedAt;
        reach -= _pausedSeconds;
        return _onBeat || WholeFrames ? reach : Math.Max(reach, observationTime - FlushedBefore);
    }

    private void CallOver(bool tick)
    {
        _onBeat = false;
        if (tick || FramesReach is null) _framedAt = Math.Max(Math.BitIncrement(_framedAt), observationTime);
    }

    // A frame of its own begins at the whole millisecond before the call's (Poe2FrameClock.Flush).
    private const double FlushedBefore = 0.002;

    // When a frame of the player's own work begins at or after `at`, at the latest.
    private static double FrameAfter(double at) => at + FlushedBefore + 1e-6;

    // What `run` sends goes into the first frame of the client's behind the one that takes in what this call sends.
    private void ScheduleBehindThis(Func<IEnumerable<byte[]>> run) => ScheduleBehind(Math.BitIncrement(FrameBegins()), run);

    // What `run` sends goes into the first client's frame that begins at or after `at`.
    private void ScheduleBehind(double at, Func<IEnumerable<byte[]>> run) => Schedule(Math.Max(FrameAfter(at), observationTime + 1e-6), _ => Behind(at, run));

    private IEnumerable<byte[]> Behind(double at, Func<IEnumerable<byte[]>> run)
    {
        if (FrameBegins() >= at) return run();
        // A tick's own frame began earlier: with the next work. Whole frames: not before the next one is under way.
        if (WholeFrames) Schedule(Math.Max(FrameBegins() + (FrameMs + 0.5) / 1000, observationTime + 1e-6), _ => Behind(at, run));
        else ScheduleBehind(at, run);
        return [];
    }
}
