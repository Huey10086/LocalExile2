using System.Reflection;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>When the client's frame begins that takes in what a call sends (InstanceSessionPoe2.ClientFrames.cs), against the frames the Gateway makes.</summary>
public class ClientFramesPoe2Tests
{
    static InstanceSessionPoe2 Entered()
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 1000));
        s.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 1);
        return s;
    }

    static double Begins(InstanceSessionPoe2 s) => (double)typeof(InstanceSessionPoe2).GetMethod("FrameBegins", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(s, null)!;

    // Never later than it does, and at most two milliseconds earlier: what waits for it comes too late rather than too soon.
    [Fact]
    public void The_frame_a_message_goes_into_begins_when_the_session_says()
    {
        var s = Entered();
        var clock = new Poe2FrameClock(1);
        s.FramesReach = () => clock.WorldEnd;
        var dice = new Random(3);
        byte[] message = [0x01, 0xcf];
        double told = 0, beat = 1.033, now = 1;
        for (int k = 0; k < 3000; k++)
        {
            double next = now + dice.NextDouble() * 0.04;
            bool tick = next >= beat;
            if (tick) (next, beat) = (beat + (dice.Next(20) == 0 ? dice.NextDouble() * 0.4 : 0), beat + 0.033);
            now = Math.Max(now, next);
            WornStats.Set(s, "_playerWork", true);
            s.Schedule(now, _ => { told = Begins(s); return []; });
            WornStats.Set(s, "_playerWork", false);
            told = double.NaN;
            _ = tick ? s.Tick(now) : s.DueTick(now);
            if (beat <= now) beat = now + 0.033;
            // The Gateway's own order: a tick's messages and the frame's end, or a frame of their own.
            double begins = clock.WorldEnd;
            if (tick) clock.End(now);
            else
            {
                int ends = clock.Flush(now, [message]).ToList().FindIndex(m => ReferenceEquals(m, message));
                if (ends > 0) begins = Math.Max(begins, Math.Floor((now - 1) * 1000 + 1e-3) / 1000 + 1 - 0.001);
            }
            Assert.InRange(begins - told, -1e-6, 0.002 + 1e-6);
        }
    }

    // Whole frames: a message between two beats is in the frame that began at the last one, and what must come behind it waits for the next, without spinning.
    [Fact]
    public void In_whole_frames_what_comes_behind_waits_for_the_next_beat()
    {
        var s = Entered();
        var clock = new Poe2FrameClock(1, whole: true);
        s.FramesReach = () => clock.WorldEnd;
        s.WholeFrames = true;
        double told = 0, ran = 0, began = 0;
        int calls = 0;
        WornStats.Set(s, "_playerWork", true);
        s.Schedule(1.010, _ =>
        {
            told = Begins(s);
            typeof(InstanceSessionPoe2).GetMethod("ScheduleBehindThis", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(s, [(Func<IEnumerable<byte[]>>)(() => { ran = calls; began = Begins(s); return []; })]);
            return [];
        });
        WornStats.Set(s, "_playerWork", false);
        double beat = 1.033;
        while (ran == 0 && ++calls < 60)
        {
            double now = Math.Min(beat, s.PlayerDueAt(0) ?? beat);
            if (now < beat) { s.DueTick(now); continue; }
            s.Tick(now);
            clock.End(now);
            beat = clock.NextBeat(now);
        }
        Assert.Equal(1, told, 6);
        Assert.Equal(1.033, began, 6);
        Assert.InRange(ran, 2, 8);
    }

    // Without the frame clock every tick ends a frame: its time counts, and nothing waits for ever.
    [Fact]
    public void Without_a_frame_clock_the_last_tick_counts()
    {
        var s = Entered();
        double told = 0;
        s.Tick(1.5);
        s.Schedule(1.6, _ => { told = Begins(s); return []; });
        s.Tick(1.6);
        Assert.Equal(1.5, told, 6);
    }
}
