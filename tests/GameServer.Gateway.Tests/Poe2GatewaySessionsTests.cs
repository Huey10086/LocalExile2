using GameServer.Core.Protocol.Instance;

namespace GameServer.Gateway.Tests;

public class Poe2GatewaySessionsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stop_waits_for_disconnecting_and_connected_sessions_to_finish_saving(bool alreadyCancelled)
    {
        using var shutdown = new CancellationTokenSource();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var sessions = new Poe2GatewaySessions(shutdown, Assert.Fail);
        var first = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // This client has already disconnected, but its write is still in progress.
        var earlier = new Poe2InventorySaves(1, (_, ct) => first.Task.WaitAsync(ct), Assert.Fail);
        earlier.SaveProgress(10, 12);
        sessions.Run(_ => earlier.Drain());
        sessions.Run(_ => Task.CompletedTask);
        sessions.Run(async stop =>
        {
            var active = new Poe2InventorySaves(2, (_, ct) => second.Task.WaitAsync(ct), Assert.Fail);
            active.SaveProgress(20, 34);
            try { await Task.Delay(Timeout.Infinite, stop); }
            finally
            {
                closing.SetResult();
                Assert.True(await active.Drain());
                released.SetResult();
            }
        });

        if (alreadyCancelled) shutdown.Cancel();
        var drain = sessions.StopAsync(TimeSpan.FromSeconds(5));
        await closing.Task.WaitAsync(deadline.Token);
        Assert.False(drain.IsCompleted);
        second.SetResult(new() { Ok = true });
        await released.Task.WaitAsync(deadline.Token);
        Assert.False(drain.IsCompleted);
        first.SetResult(new() { Ok = true });
        Assert.True(await drain.WaitAsync(deadline.Token));
        Assert.True(await earlier.Drain());
    }

    [Fact]
    public async Task A_stalled_handler_reports_an_incomplete_shutdown_instead_of_waiting_forever()
    {
        using var shutdown = new CancellationTokenSource();
        var reports = new List<string>();
        var sessions = new Poe2GatewaySessions(shutdown, reports.Add);
        var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sessions.Run(_ => stalled.Task);
        try
        {
            Assert.False(await sessions.StopAsync(TimeSpan.Zero).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(shutdown.IsCancellationRequested);
            Assert.Contains("Saves may be incomplete", Assert.Single(reports));
        }
        finally { stalled.TrySetResult(); }
    }

    [Fact]
    public async Task A_session_that_fails_does_not_end_the_wait_for_anothers_last_save()
    {
        using var shutdown = new CancellationTokenSource();
        var reports = new List<string>();
        var sessions = new Poe2GatewaySessions(shutdown, reports.Add);
        var save = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool saved = false;
        sessions.Run(_ => throw new InvalidDataException("broken"));
        sessions.Run(async _ => { await save.Task; saved = true; });
        var stop = sessions.StopAsync(TimeSpan.FromSeconds(20));
        await Task.Delay(50);
        Assert.False(stop.IsCompleted);
        Assert.Contains("broken", Assert.Single(reports));
        save.SetResult();
        Assert.True(await stop);
        Assert.True(saved);
        Assert.Single(reports);
    }

    [Fact]
    public async Task A_second_stop_after_a_late_save_finds_the_work_done()
    {
        using var shutdown = new CancellationTokenSource();
        var reports = new List<string>();
        var sessions = new Poe2GatewaySessions(shutdown, reports.Add);
        var save = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int entered = 0, saves = 0;
        sessions.Run(async _ => { entered++; await save.Task; saves++; });
        Assert.False(await sessions.StopAsync(TimeSpan.Zero));
        Assert.Contains("1 session(s) pending", Assert.Single(reports));
        save.SetResult();
        Assert.True(await sessions.StopAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal((1, 1, 1), (entered, saves, reports.Count));
    }

    [Fact]
    public async Task The_shutdown_report_counts_the_unfinished_sessions_only()
    {
        using var shutdown = new CancellationTokenSource();
        var reports = new List<string>();
        var sessions = new Poe2GatewaySessions(shutdown, reports.Add);
        var stalled = Enumerable.Range(0, 2).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var cleaned = new int[4];
        async Task Session(int i, Func<Task> work) { try { await work(); } finally { Interlocked.Increment(ref cleaned[i]); } }
        sessions.Run(_ => Session(0, () => Task.CompletedTask));
        sessions.Run(stop => Session(1, () => Task.Delay(Timeout.Infinite, stop)));
        sessions.Run(_ => Session(2, () => stalled[0].Task));
        sessions.Run(_ => Session(3, () => stalled[1].Task));
        Assert.False(await sessions.StopAsync(TimeSpan.FromMilliseconds(300)));
        Assert.Contains("2 session(s) pending", Assert.Single(reports));
        Assert.Equal([1, 1, 0, 0], cleaned);
        foreach (var one in stalled) one.SetResult();
        Assert.True(await sessions.StopAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal([1, 1, 1, 1], cleaned);
    }
}
