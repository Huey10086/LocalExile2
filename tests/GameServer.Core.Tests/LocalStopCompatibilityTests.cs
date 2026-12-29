using GameServer.Core.Diagnostics;

namespace GameServer.Core.Tests;

public class LocalStopCompatibilityTests
{
    [Theory]
    [InlineData("LocalExile2")]
    [InlineData("ExileX2")]
    public async Task A_launcher_can_request_graceful_shutdown_before_or_after_the_rename(string name)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var shutdown = new CancellationTokenSource();
        using var listener = LocalStop.Listen(shutdown);
        using var signal = EventWaitHandle.OpenExisting($@"Local\{name}.Stop.{Environment.ProcessId}");
        var notified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = shutdown.Token.Register(() => notified.TrySetResult());
        Assert.False(shutdown.IsCancellationRequested);
        Assert.True(signal.Set());
        await notified.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(shutdown.IsCancellationRequested);
    }
}
