namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The server frames of a lockstep PoE2 client (Agents/docs/poe2-hit-latency.md), with each frame as long as the time it
/// really covers, so that a frame can end at any moment instead of only on a fixed 33 ms beat.
///
/// What the client does with them (Steam build 26744644):
/// <list type="bullet">
/// <item>S→C 0x2f5 (wire 0x2f8; vtable 0x143522758) sets the world's frame length, world <c>+0x124</c>, at once when read
/// (the intake 0x1421439a0 calls the world's vtable <c>+0x178</c> = 0x140b2afc0, <c>mov [rcx+0x124], edx</c>);</item>
/// <item>S→C 0x2f4 (wire 0x2f7; vtable 0x14351ca00) ends a frame: the intake puts a separator after the world messages
/// read so far (vector <c>+0x6d8</c>) and queues the frame with the <c>+0x124</c> of that moment (0x14181a300, deque
/// <c>+0x6b0</c>, count <c>+0x6d0</c>), so every frame keeps its own length;</item>
/// <item>each client update (0x14213fac0) adds its time to the accumulator <c>+0x698</c> (× the catch-up speed
/// <c>+0x69c</c>: 1.01 one frame behind, 1.5 from 2, 2 from 30, 5 from 60) and runs every queued frame the accumulator
/// covers, each by its own length (world vtable <c>+0x3c0</c> → 0x14213fec0: the frame's messages, then the objects
/// advance by the frame's length); after that the accumulator is capped at the next frame's length, or at
/// <c>+0x124</c> when none is queued (0x14213fdca).</item>
/// </list>
/// So a message waits on the client for the end of its frame, and is applied at the frame's start. With the fixed beat a
/// use's answer (its 0x1c8) waited a median 17 ms longer than a message sent just before a frame end (live 2026-12-01: read
/// 24 ms after it was sent against 7 ms), and the client then played the action as if it had started at the frame's start.
/// <see cref="Flush"/> ends the frame just before such answers and again 1 ms after them; <see cref="End"/> ends a frame
/// on the beat, as long as the time since the last end. The lengths are whole milliseconds and add up to the real time,
/// so the client's world keeps the server's clock. After a frame shorter than the beat the length goes back to the beat,
/// so that a client waiting for frames keeps a whole beat of time banked (the cap above) and runs the next one on arrival.
/// </summary>
public sealed class Poe2FrameClock
{
    /// <summary>The beat's length (ms): the frame length the session sends on entering (InstanceSessionPoe2.FrameMs).</summary>
    public byte RegularMs { get; }

    private readonly double _start;
    private long _worldMs;     // the world time the client has been sent, ms after _start
    private byte _setting;     // the client's +0x124 (the length the next 0x2f4 queues)

    /// <summary>Whether the Gateway sends whole frames only (env <c>Game_POE2_WHOLE_FRAMES=1</c>; off: frames as long as the time they cover, and the
    /// answers in one of their own). Recorded on the official server, 28 Dec, 1.0.1: in 194,971 frames no 0x2f5 at all, one frame end every 33 ms. Off: in
    /// the one start with it (29 Dec) the client drew no world after entering, three entries of three.</summary>
    public static bool WholeFrames { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_WHOLE_FRAMES") == "1";

    /// <summary>Whether a frame end carries its number (env <c>Game_POE2_FRAME_COUNT</c>, on unless "0": always the same, as before).</summary>
    public static bool Counts { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_FRAME_COUNT") != "0";

    private readonly bool _whole;
    private uint? _number;      // the last frame end's

    /// <summary>The number of the last frame end; null when they carry none.</summary>
    public uint? Number => _number;

    /// <summary>The next whole beat after <paramref name="now"/>: the beats keep their places in time, however late one ran.</summary>
    public double NextBeat(double now) => _start + (Math.Floor((ElapsedMs(now) + 1) / (double)RegularMs) + 1) * RegularMs / 1000;

    private byte[] NextEnd()
    {
        if (_number is not { } n) return InstanceProtocolPoe2.FrameEnd();
        _number = n + 1;
        return InstanceProtocolPoe2.FrameEnd(n + 1);
    }

    /// <param name="start">The session time (seconds) the frames start from (the session sent the beat's 0x2f5 before).</param>
    /// <param name="regularMs">The beat's length.</param>
    /// <param name="whole">Frames of the beat's length only (<see cref="WholeFrames"/>): what is sent between two beats belongs to the frame under way.</param>
    /// <param name="before">The number of the area's last frame before these; null: the ends carry none.</param>
    public Poe2FrameClock(double start, byte regularMs = InstanceSessionPoe2.FrameMs, bool whole = false, uint? before = null)
    {
        (_whole, _number) = (whole, before);
        if (regularMs == 0) throw new ArgumentOutOfRangeException(nameof(regularMs));
        (_start, RegularMs, _setting) = (start, regularMs, regularMs);
    }

    /// <summary>The session time (seconds) the frames sent so far reach.</summary>
    public double WorldEnd => _start + _worldMs / 1000.0;

    /// <summary>The frame length the client queues with the next frame end (its world <c>+0x124</c>).</summary>
    public byte Setting => _setting;

    // Whole milliseconds since the start; a micro-second's slack so that 33 ms worked out in doubles (10.033 - 10.0) is 33.
    private long ElapsedMs(double now) => (long)Math.Floor((now - _start) * 1000 + 1e-3);

    /// <summary>The messages that end the frame at <paramref name="now"/>: the frame is as long as the whole milliseconds
    /// since the last end, less <paramref name="reserveMs"/>, at least 1 and at most 255 (the rest goes with the next
    /// frames).</summary>
    public IReadOnlyList<byte[]> End(double now, int reserveMs = 0)
    {
        if (_whole)
        {
            // One for each beat that has passed; a beat may run half a millisecond early.
            var ends = new List<byte[]>(1);
            for (long beats = (ElapsedMs(now) + 1) / RegularMs; _worldMs < beats * RegularMs; _worldMs += RegularMs) ends.Add(NextEnd());
            return ends;
        }
        long due = ElapsedMs(now) - reserveMs;
        byte length = (byte)Math.Clamp(due - _worldMs, 1, 255);
        var sent = new List<byte[]>(3);
        if (length != _setting) sent.Add(InstanceProtocolPoe2.FrameLength(length));
        sent.Add(NextEnd());
        _worldMs += length;
        _setting = length;
        if (length < RegularMs)
        {
            sent.Add(InstanceProtocolPoe2.FrameLength(RegularMs));
            _setting = RegularMs;
        }
        return sent;
    }

    /// <summary>
    /// <paramref name="messages"/> sent at <paramref name="now"/> in a frame of their own that ends at once: the frame in
    /// progress ends first (1 ms short of now, when it is at least 2 ms long), then the messages, then a frame end. The
    /// client applies them at the start of their frame, so they start where the server dates them (within 1 ms) and are
    /// read as soon as they arrive. Nothing when there are no messages.
    /// </summary>
    public IReadOnlyList<byte[]> Flush(double now, IReadOnlyList<byte[]> messages)
    {
        if (messages.Count == 0 || _whole) return messages;
        var sent = new List<byte[]>(messages.Count + 6);
        if (ElapsedMs(now) - _worldMs >= 2) sent.AddRange(End(now, reserveMs: 1));
        sent.AddRange(messages);
        sent.AddRange(End(now));
        return sent;
    }

    /// <summary>
    /// The frame in progress ends just past the player's due work that sent nothing, at <paramref name="now"/>: an arrow's or a bolt's
    /// release. The client's clip reaches its contact, and makes the projectile, when it plays the frame that covers it; in the lab
    /// (2026-12-27) that was seen at the end of a whole beat, up to 33 ms after the release that the server counts the flight from. The
    /// millisecond past now covers the contact itself: the action began at most 1 ms before the server's time. Nothing when the last end
    /// is less than 2 ms ago.
    /// </summary>
    public IReadOnlyList<byte[]> Mark(double now) => _whole || ElapsedMs(now) + 1 - _worldMs < 2 ? [] : End(now + 0.001);
}
