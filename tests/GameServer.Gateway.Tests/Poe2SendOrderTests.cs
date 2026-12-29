namespace GameServer.Gateway.Tests;

/// <summary>What the session makes reaches the client in the order it was made (Program.Poe2Frames.cs, InTurn).</summary>
public class Poe2SendOrderTests
{
    // The frame loop's swing takes long to make (a stall); the answer to a message, asked for meanwhile, tells what the swing cost.
    [Fact]
    public async Task An_answer_made_after_a_swing_does_not_overtake_it()
    {
        var frames = new Program.Poe2Frames();
        var session = new object();
        var (made, sent) = (new List<int>(), new List<int>());
        using var making = new ManualResetEventSlim();
        using var stall = new ManualResetEventSlim();
        IReadOnlyList<byte[]> Make(byte number)
        {
            lock (session)
            {
                if (number == 1) { making.Set(); stall.Wait(CancellationToken.None); }
                made.Add(number);
                return [[number]];
            }
        }
        // The swing's sending is slow to begin, as a thread that has just lost its core.
        async Task Send(IReadOnlyList<byte[]> messages)
        {
            if (messages[0][0] == 1) await Task.Delay(50, CancellationToken.None);
            sent.Add(messages[0][0]);
        }
        var swing = Task.Run(() => frames.InTurn(() => Make(1), Send, CancellationToken.None), CancellationToken.None);
        making.Wait(CancellationToken.None);
        var cost = Task.Run(() => frames.InTurn(() => Make(2), Send, CancellationToken.None), CancellationToken.None);
        stall.Set();
        await Task.WhenAll(swing, cost);
        Assert.Equal([1, 2], made);
        Assert.Equal(made, sent);
    }

    [Fact]
    public async Task A_failure_gives_the_turn_back()
    {
        var frames = new Program.Poe2Frames();
        await Assert.ThrowsAsync<InvalidOperationException>(() => frames.InTurn(() => throw new InvalidOperationException(), _ => Task.CompletedTask, CancellationToken.None));
        bool sent = false;
        await frames.InTurn(() => [], _ => { sent = true; return Task.CompletedTask; }, CancellationToken.None);
        Assert.True(sent);
    }
}
