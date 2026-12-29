using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using GameServer.Core.Protocol.Instance;

// The lockstep frames of a PoE2 connection when Game_POE2_PRECISE_FRAMES is on (the default; Agents/docs/poe2-hit-latency.md):
// frames as long as the time they cover (Poe2FrameClock), the beat's tick every 33 ms as before, the client's answers in
// a frame of their own at once, and the player's due work (InstanceSessionPoe2.PlayerDueAt, Game_POE2_PLAYER_DUE) at its
// time instead of at the next beat. With Game_POE2_ANSWERS_IN_BEAT (on) both wait for the beat, as on the official server.
partial class Program
{
    // One connection's frames: the clock once they run (null before: the answers then go as they always did), and the
    // read loop's nudge that a use may have made player work due before the frame loop's next wake.
    internal sealed class Poe2Frames
    {
        private volatile Poe2FrameClock? _clock;
        // The last frame's number in each area instance: it goes on when the player comes back (recorded).
        private static readonly ConcurrentDictionary<string, uint> LastNumbers = new();
        // The frames an area has had before the player's first (recorded: her first is number 11 to 24, the middle about 16).
        private const uint BeforeHer = 15;
        internal static uint? NumberBefore(string instance) => Poe2FrameClock.Counts ? LastNumbers.GetValueOrDefault(instance) + BeforeHer : null;
        internal static void Ended(string instance, uint? number) { if (number is { } n) LastNumbers[instance] = n; }

        public Poe2FrameClock? Clock { get => _clock; set => _clock = value; }
        public readonly SemaphoreSlim Wake = new(0, 1);
        private readonly SemaphoreSlim _turn = new(1, 1);

        // The session's messages reach the wire in the order the session made them: who made them sends them before the other loop asks the
        // session for more. With the session's lock and the wire's gate each on its own, an answer made after a swing could be sent before
        // it: in the lab (2026-12-28), after a stall of 44 ms, the mana a swing cost went out ahead of the swing, and the client dropped it.
        public async Task InTurn(Func<IReadOnlyList<byte[]>> work, Func<IReadOnlyList<byte[]>, Task> send, CancellationToken stop)
        {
            await _turn.WaitAsync(stop);
            try { await send(work()); }
            finally { _turn.Release(); }
        }

        // What the client sent since the last beat, in its order (InstanceSessionPoe2.AnswersInBeat); the beat answers it before its own tick.
        private readonly System.Collections.Concurrent.ConcurrentQueue<Func<double, IReadOnlyList<byte[]>>> _waiting = new();
        private readonly TaskCompletionSource _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Done once a message answered in a beat has asked for the character selection: the read loop comes round for it.</summary>
        public Task Exit => _exit.Task;

        public void Wait(Func<double, IReadOnlyList<byte[]>> answer) => _waiting.Enqueue(answer);

        public IReadOnlyList<byte[]> Beat(InstanceSessionPoe2 session, double now)
        {
            var made = new List<byte[]>();
            while (_waiting.TryDequeue(out var answer)) made.AddRange(answer(now));
            if (session.ExitRequested) _exit.TrySetResult();
            made.AddRange(session.Tick(now));
            return made;
        }

        public void Poke()
        {
            if (Clock is null || Wake.CurrentCount > 0) return;
            try { Wake.Release(); } catch (SemaphoreFullException) { }
        }
    }

    // A frame clock message goes out without a log line (one 0x2f4, sometimes a 0x2f5 either side, every frame).
    static (byte[] Message, string? Log) Poe2FrameLog(byte[] message) =>
        (message, (message[0] << 8 | message[1]) is InstanceProtocolPoe2.FrameEndId or InstanceProtocolPoe2.FrameLengthId
            ? null : DescribePoe2(message));

    // An I/O error of the session's own work (a file it reads or saves) is not a dead connection: as it is, it would end
    // the frame loop below without a word. Handed on as a session bug, it is logged and the frames go on.
    internal static T SessionWork<T>(Func<T> work)
    {
        try { return work(); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException)
        {
            throw new InvalidOperationException($"{e.GetType().Name} in the session: {e.Message}", e);
        }
    }

    /// <summary>What the log says of work that took longer than a server frame: nothing reached the client meanwhile. Null when
    /// it did not. (PORTING-POE2.md, "The pause when a pack dies".) Game_POE2_SLOW_MS sets another limit, to measure.</summary>
    internal static string? SlowWork(string what, double seconds, IReadOnlyCollection<byte[]> sent) => seconds * 1000 <= SlowMs ? null
        : FormattableString.Invariant($"[gateway] slow {what}: {seconds * 1000:0} ms, {sent.Count} messages, {sent.Count(m => (m[0] << 8 | m[1]) == InstanceCombatPoe2.StatsUpdateId)} stat updates");

    static double SlowMs = double.TryParse(Environment.GetEnvironmentVariable("Game_POE2_SLOW_MS"), System.Globalization.CultureInfo.InvariantCulture, out double slow) && slow > 0
        ? slow : InstanceSessionPoe2.FrameMs;

    static IReadOnlyList<byte[]> Timed(string what, Func<IReadOnlyList<byte[]>> work)
    {
        long start = Stopwatch.GetTimestamp();
        var sent = work();
        if (SlowWork(what, Stopwatch.GetElapsedTime(start).TotalSeconds, sent) is { } line) Console.WriteLine(line);
        return sent;
    }

    // The frame loop: wakes at the next beat or at the player's next due work, whichever comes first (or when the read
    // loop nudges it, to look again). On the beat: the session's tick, then the frame's end. Before it, for due work: the
    // player's work alone (DueTick), framed so the client reads it at once (Poe2FrameClock.Flush).
    internal static async Task RunPoe2PreciseFrames(Func<Func<IEnumerable<(byte[] Message, string? Log)>>, Task> sendBatch,
        InstanceSessionPoe2 session, Stopwatch clock, Poe2Frames frames, string instance, CancellationToken stop)
    {
        // The waits are timer waits; the Gateway asked Windows for 1 ms timers at startup (RunPoe2Gateway, timeBeginPeriod), so
        // a wait for due work 3 ms away ends about then, not at the next 15.6 ms system tick.
        double beat = InstanceSessionPoe2.FrameMs / 1000.0;
        double start = clock.Elapsed.TotalSeconds;
        var frameClock = new Poe2FrameClock(start, whole: session.WholeFrames, before: Poe2Frames.NumberBefore(instance));
        frames.Clock = frameClock;
        double nextBeat = start + beat, ranDue = double.NegativeInfinity;
        bool due = InstanceSessionPoe2.PlayerDueDefault;
        var beats = Poe2BeatLog.New();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                double now = clock.Elapsed.TotalSeconds, wake = nextBeat;
                // Work due at or before the last due run that is still there is not the player's to run alone (a stun
                // holds the hold): it waits for the beat rather than spinning.
                if (due && !InstanceSessionPoe2.AnswersInBeat && session.PlayerDueAt(now) is double at && at > ranDue) wake = Math.Min(wake, at);
                if (wake - now > 0.0005)
                {
                    await frames.Wake.WaitAsync(TimeSpan.FromSeconds(wake - now), stop);
                    continue;   // woken or timed out: look again at the clock and the due work
                }
                // A session bug in one frame must not stop the frames: the client would freeze with no close and nothing
                // in the log. Log it and keep ticking; a dead socket still ends the loop below.
                try
                {
                    if (now >= nextBeat - 0.0005)
                    {
                        double ticked = now;
                        await frames.InTurn(() =>
                        {
                            now = clock.Elapsed.TotalSeconds;      // the other loop may have had its turn meanwhile
                            var made = SessionWork(() => Timed("tick", () => frames.Beat(session, now)));
                            ticked = clock.Elapsed.TotalSeconds;
                            return made;
                        }, sent => sendBatch(() => [.. sent.Select(m => (m, (string?)DescribePoe2(m))),
                            .. frameClock.End(session.WholeFrames ? now : clock.Elapsed.TotalSeconds).Select(Poe2FrameLog)]), stop);
                        foreach (string line in beats?.Sent(nextBeat, now, ticked, clock.Elapsed.TotalSeconds) ?? []) Console.WriteLine(line);
                        nextBeat += beat;
                        if (session.WholeFrames) nextBeat = frameClock.NextBeat(now);
                        else if (nextBeat <= now) nextBeat = now + beat;   // a stall: no burst of beats to catch up
                        ranDue = now;
                    }
                    else
                    {
                        bool releases = false;
                        await frames.InTurn(() =>
                        {
                            now = clock.Elapsed.TotalSeconds;
                            releases = InstanceSessionPoe2.ReleaseFrames && session.ReleasesBy(now);
                            var made = SessionWork(() => Timed("due work", () => session.DueTick(now)));
                            ranDue = now;
                            return made;
                        }, sent => sent.Count > 0 ? sendBatch(() => frameClock.Flush(clock.Elapsed.TotalSeconds, sent).Select(Poe2FrameLog))
                            : releases ? sendBatch(() => frameClock.Mark(clock.Elapsed.TotalSeconds).Select(Poe2FrameLog)) : Task.CompletedTask, stop);
                        beats?.DueWork(clock.Elapsed.TotalSeconds - now);
                    }
                }
                catch (Exception e) when (e is not (IOException or ObjectDisposedException or OperationCanceledException or SocketException))
                {
                    Console.WriteLine($"[gateway] frame tick: {e.GetType().Name}: {e.Message}");
                    nextBeat = session.WholeFrames ? frameClock.NextBeat(now) : Math.Max(nextBeat, now + beat);
                    ranDue = now;
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException or SocketException) { }
        finally { Poe2Frames.Ended(instance, frameClock.Number); }
    }
}
