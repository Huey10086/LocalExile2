using System.Runtime.InteropServices;

namespace GameServer.Core.Diagnostics;

// Whoever started the server asks it for a normal shutdown: by a named event of this machine on Windows, by SIGTERM elsewhere.
public sealed class LocalStop : IDisposable
{
    readonly EventWaitHandle? signal;
    readonly RegisteredWaitHandle? registration;
    readonly PosixSignalRegistration? terminate;
    public static LocalStop? Listen(CancellationTokenSource shutdown) => new(shutdown);

    LocalStop(CancellationTokenSource shutdown)
    {
        if (!OperatingSystem.IsWindows())
        {
            terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;   // the server ends by itself, after it saved
                try { shutdown.Cancel(); } catch (ObjectDisposedException) { }
            });
            return;
        }
        signal = new(false, EventResetMode.AutoReset, $@"Local\LocalExile2.Stop.{Environment.ProcessId}");
        registration = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) =>
        {
            try { shutdown.Cancel(); } catch (ObjectDisposedException) { }
        }, null, Timeout.Infinite, true);
    }

    public void Dispose()
    {
        terminate?.Dispose();
        registration?.Unregister(null);
        signal?.Dispose();
    }
}
