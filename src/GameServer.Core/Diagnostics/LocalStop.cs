using System.Runtime.InteropServices;

namespace GameServer.Core.Diagnostics;

// Whoever started the server asks it for a normal shutdown: by a named event of this machine on Windows, by SIGTERM elsewhere.
public sealed class LocalStop : IDisposable
{
    readonly EventWaitHandle? signal;
    readonly RegisteredWaitHandle? registration;
    readonly EventWaitHandle? legacySignal;
    readonly RegisteredWaitHandle? legacyRegistration;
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
        // Launchers built before the rename still request a graceful save using the old event.
        signal = new(false, EventResetMode.AutoReset, $@"Local\ExileX2.Stop.{Environment.ProcessId}");
        legacySignal = new(false, EventResetMode.AutoReset, $@"Local\LocalExile2.Stop.{Environment.ProcessId}");
        registration = Register(signal);
        legacyRegistration = Register(legacySignal);

        RegisteredWaitHandle Register(EventWaitHandle handle) =>
            ThreadPool.RegisterWaitForSingleObject(handle, (_, _) =>
            {
                try { shutdown.Cancel(); } catch (ObjectDisposedException) { }
            }, null, Timeout.Infinite, true);
    }

    public void Dispose()
    {
        terminate?.Dispose();
        registration?.Unregister(null);
        legacyRegistration?.Unregister(null);
        signal?.Dispose();
        legacySignal?.Dispose();
    }
}
