using Microsoft.Win32.SafeHandles;

namespace GameServer.Data.Ggpk;

/// <summary>Read-only access to PoE2's loose <c>Bundles2</c> files using a caller-supplied decoder. Of a bundle
/// only its chunk table and the chunks asked for are read: a level reads over a thousand small
/// files out of large bundles. The chunks unpacked last are kept, since neighbouring files share them.</summary>
public sealed class GameFileSystem : IDisposable
{
    private const int KeptChunks = 256;   // of 256 KiB: 64 MiB

    private sealed record Bundle(SafeFileHandle File, BundleFile.Layout Layout);

    private readonly string _installRoot, _bundlesDir;
    private readonly IOodleDecoder _oodle;
    private readonly Dictionary<int, Bundle> _bundles = new();
    private readonly Dictionary<(int Bundle, int Chunk), LinkedListNode<((int, int) Key, byte[] Raw)>> _chunks = new();
    private readonly LinkedList<((int, int) Key, byte[] Raw)> _lastUsed = new();

    public GameIndex Index { get; }

    private GameFileSystem(string installRoot, string bundlesDir, GameIndex index, IOodleDecoder oodle)
    {
        (_installRoot, _bundlesDir) = (installRoot, bundlesDir);
        Index = index;
        _oodle = oodle;
    }

    /// <summary>Opens a loose <c>Bundles2</c> folder (a Steam install): the index is <c>Bundles2/_.index.bin</c> and
    /// the bundle names it lists are relative to the install root, the folder's parent.</summary>
    public static GameFileSystem OpenBundles(string bundlesDir, IOodleDecoder oodle)
    {
        var index = ReadIndex(bundlesDir, oodle, paths: false);
        string root = Path.GetDirectoryName(Path.GetFullPath(bundlesDir).TrimEnd(Path.DirectorySeparatorChar, '/'))
            ?? throw new ArgumentException($"no parent folder: {bundlesDir}", nameof(bundlesDir));
        return new GameFileSystem(root, bundlesDir, index, oodle);
    }

    private static GameIndex ReadIndex(string bundlesDir, IOodleDecoder oodle, bool paths) =>
        GameIndex.Parse(BundleFile.DecompressWhole(File.ReadAllBytes(Path.Combine(bundlesDir, "_.index.bin")), oodle), paths);

    public bool TryReadFile(string path, out byte[] data)
    {
        if (!Index.TryGetFile(path, out var loc))
        {
            data = Array.Empty<byte>();
            return false;
        }
        lock (_bundles)
        {
            var bundle = Open(loc.BundleIndex);
            data = bundle.Layout.Slice(loc.Offset, loc.Size, chunk => Chunk(loc.BundleIndex, bundle, chunk));
        }
        return true;
    }

    /// <summary>Every file path in the bundle index (reads the index anew with its path table, once per call: only tools list paths).</summary>
    public IEnumerable<string> EnumeratePaths()
    {
        var index = ReadIndex(_bundlesDir, _oodle, paths: true);
        return index.Paths(BundleFile.DecompressWhole(index.PathTableBundle, _oodle));
    }

    public byte[] ReadFile(string path)
    {
        if (!TryReadFile(path, out var data))
            throw new FileNotFoundException($"file not present in bundle index: {path}", path);
        return data;
    }

    /// <summary>Forgets what was read of the bundles, and closes them.</summary>
    public void ClearBundleCache()
    {
        lock (_bundles)
        {
            foreach (var bundle in _bundles.Values) bundle.File.Dispose();
            _bundles.Clear();
            _chunks.Clear();
            _lastUsed.Clear();
        }
    }

    private Bundle Open(int index)
    {
        if (_bundles.TryGetValue(index, out var known)) return known;
        // Shared in every way: an update of the game is not held up.
        var file = File.OpenHandle(Path.Combine(_installRoot, Index.BundleFiles[index]), FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete, FileOptions.RandomAccess);
        try { return _bundles[index] = new(file, BundleFile.Layout.Read((at, size) => Read(file, at, size))); }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private byte[] Chunk(int index, Bundle bundle, int chunk)
    {
        if (_chunks.TryGetValue((index, chunk), out var known))
        {
            _lastUsed.Remove(known);
            _lastUsed.AddFirst(known);
            return known.Value.Raw;
        }
        byte[] raw = bundle.Layout.Unpack(chunk, Read(bundle.File, bundle.Layout.Start(chunk), bundle.Layout.CompressedSize(chunk)), _oodle);
        _chunks[(index, chunk)] = _lastUsed.AddFirst(((index, chunk), raw));
        if (_chunks.Count > KeptChunks)
        {
            _chunks.Remove(_lastUsed.Last!.Value.Key);
            _lastUsed.RemoveLast();
        }
        return raw;
    }

    private static byte[] Read(SafeFileHandle file, long at, int size)
    {
        var data = new byte[size];
        for (int got = 0; got < size;)
        {
            int n = RandomAccess.Read(file, data.AsSpan(got), at + got);
            if (n == 0) throw new GgpkFormatException($"bundle ends at {at + got}, needed up to {at + size}");
            got += n;
        }
        return data;
    }

    public void Dispose() => ClearBundleCache();
}
