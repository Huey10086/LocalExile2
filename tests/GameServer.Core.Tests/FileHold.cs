namespace GameServer.Core.Tests;

/// <summary>Holds a file open for a moment and lets it go, as an antivirus scan or the search indexer does.</summary>
static class FileHold
{
    /// <summary>Opens <paramref name="path"/> for reading with the given sharing and closes it after
    /// <paramref name="ms"/> milliseconds, else when it is disposed. FileShare.ReadWrite (no Delete) lets others read but not replace the file;
    /// FileShare.None lets nobody even read it.</summary>
    public static FileStream For(string path, FileShare share, int? ms = null)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, share);
        // On a thread of its own: the pool's are busy with other tests, and a late release outlasts the writer's patience.
        if (ms is int wait) new Thread(() => { Thread.Sleep(wait); stream.Dispose(); }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        return stream;
    }
}
