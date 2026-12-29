namespace GameServer.Gateway.Tests;

/// <summary>The frame loop tells the session's own I/O errors from a dead connection.</summary>
public class Poe2FramesTests
{
    [Fact]
    public void An_io_error_of_the_session_is_a_session_bug_and_not_a_dead_connection()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Program.SessionWork<int>(() => throw new IOException("disk full")));
        Assert.Contains("disk full", error.Message);
        Assert.IsType<IOException>(error.InnerException);
    }

    // A frame sends the player away while her client is silent: the read loop comes round for it at once and again when the client's time to answer is over.
    [Fact]
    public async Task The_read_loop_wakes_when_a_frame_sends_the_player_away()
    {
        var leaves = new TaskCompletionSource();
        var wait = Program.Poe2LeaveWait(leaves.Task, null, default);
        Assert.False(wait.IsCompleted);
        leaves.SetResult();
        Assert.True(wait.IsCompleted);
        Assert.False(Program.Poe2LeaveWait(leaves.Task, 0, default).IsCompleted);       // two seconds for the client's 0x355
        await Program.Poe2LeaveWait(leaves.Task, 2.1, default);
    }

    [Fact]
    public void Other_results_and_errors_pass_through()
    {
        Assert.Equal(3, Program.SessionWork(() => 3));
        Assert.Throws<OperationCanceledException>(() => Program.SessionWork<int>(() => throw new OperationCanceledException()));
    }

    [Fact]
    public void A_hit_table_that_does_not_say_what_a_roll_avoids_is_named_at_the_start()
    {
        GameServer.Core.World.Poe2HitTypes Table(bool dodged) => new([], new Dictionary<string, GameServer.Core.World.Poe2HitTypes.VarietyHits>(),
            new Dictionary<string, GameServer.Core.World.Poe2HitTypes.Hit> { ["Swing"] = GameServer.Core.World.Poe2HitTypes.Physical with { Dodged = dodged } });
        Assert.Contains("a dodge roll avoids nothing", Program.RollDataMissing(true, Table(false)));
        Assert.Contains("a dodge roll avoids nothing", Program.RollDataMissing(true, GameServer.Core.World.Poe2HitTypes.Empty));
        Assert.Null(Program.RollDataMissing(true, Table(true)));
        Assert.Null(Program.RollDataMissing(false, Table(false)));
    }

    [Fact]
    public void The_beat_log_tells_an_uneven_beat_from_work_between_two_beats()
    {
        double pauses = 5;
        var log = new Poe2BeatLog(() => pauses);
        var lines = new List<string>();
        for (int i = 0; i <= 304; i++)
        {
            double planned = i * .033, started = planned, ticked = started + .002, sent = ticked + .001;
            if (i == 100) log.DueWork(.004);                                   // between two beats: moves none of them
            if (i == 200) { log.DueWork(.012); pauses += 9; (started, ticked, sent) = (planned + .012, planned + .014, planned + .015); }
            lines.AddRange(log.Sent(planned, started, ticked, sent));
        }
        Assert.Equal(
        [
            "[gateway] beat: 304 beats, 99.3 % sent 30 to 37 ms after the one before; tick 2.0 ms in the middle, 95 % within 2.0, worst 2.0",
            "[gateway] beat: 3.42 s ago one after 45.0 ms: started 12.0 late, tick 2.0, sending 1.0, due work before it 12.0, garbage collection 9.0",
            "[gateway] beat: 3.40 s ago one after 21.0 ms: started 0.0 late, tick 2.0, sending 1.0, due work before it 0.0, garbage collection 0.0",
        ], lines);
    }

    [Fact]
    public void Garbage_is_collected_before_the_first_frame_only_when_memory_is_short_and_nobody_plays()
    {
        long inUse = 80;
        int collected = 0;
        var rest = new Poe2RestCollection(() => (inUse, 100), () => collected++);
        rest.Enter();                       // enough memory
        rest.Leave();
        Assert.Equal(0, collected);
        inUse = 91;
        rest.Enter();
        Assert.Equal(1, collected);
        rest.Enter();                       // another character plays: it would stand still too
        Assert.Equal(1, collected);
        rest.Leave();
        rest.Leave();
        rest.Enter();
        Assert.Equal(2, collected);
        var off = new Poe2RestCollection(() => (0, 0), () => collected++);
        off.Enter();
        Assert.Equal(2, collected);
    }

    [Fact]
    public void Work_longer_than_a_frame_is_named_in_the_log()
    {
        byte[][] sent = [[0x01, 0xd3, 0], [0x01, 0xcf, 0]];
        Assert.Null(Program.SlowWork("tick", 0.033, sent));
        Assert.Equal("[gateway] slow tick: 47 ms, 2 messages, 1 stat updates", Program.SlowWork("tick", 0.047, sent));
    }
}
