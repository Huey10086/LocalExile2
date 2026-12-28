using System.Buffers.Binary;
using System.Text;

namespace GameServer.Data.Ggpk;

/// <summary>A located file inside a bundle.</summary>
public readonly record struct FileLocation(int BundleIndex, string BundleFile, int Offset, int Size);

/// <summary>
/// The decoded <c>Bundles2/_.index.bin</c> file table.
/// Format per Game-tool-dev Bundle-scheme wiki (see also Game-dat-viewer index-bundle.ts).
/// </summary>
public sealed class GameIndex
{
    private const int FileRecordSize = 20; // u64 hash + i32 bundleIdx + i32 offset + i32 size

    // Millions of records that stay for as long as the server runs: sorted by hash, without a dictionary over them.
    private readonly ulong[] _hashes;
    private readonly (int Bundle, int Offset, int Size)[] _files;
    private readonly string[] _bundleFiles;

    public int FileCount { get; }
    public IReadOnlyList<string> BundleFiles => _bundleFiles;

    /// <summary>Directory records (u64 hash, i32 offset, i32 size, i32 recursive size) into the path table.</summary>
    public IReadOnlyList<(int Offset, int Size)> Directories { get; private init; } = [];

    /// <summary>The path representation table: itself a compressed bundle (decompress with BundleFile). Empty when read without paths.</summary>
    public byte[] PathTableBundle { get; private init; } = [];

    private GameIndex(ReadOnlySpan<byte> filesInfo, string[] bundleFiles, int fileCount)
    {
        _bundleFiles = bundleFiles;
        FileCount = fileCount;

        _hashes = new ulong[fileCount];
        var records = new int[fileCount];
        for (int i = 0; i < fileCount; i++) (_hashes[i], records[i]) = (BinaryPrimitives.ReadUInt64LittleEndian(filesInfo[(i * FileRecordSize)..]), i);
        Array.Sort(_hashes, records);
        // Of several records of one hash the first in the file counts.
        for (int i = 0, end; i < fileCount; i = end)
        {
            for (end = i + 1; end < fileCount && _hashes[end] == _hashes[i];) end++;
            if (end - i > 1) Array.Sort(records, i, end - i);
        }
        _files = new (int, int, int)[fileCount];
        for (int i = 0; i < fileCount; i++)
        {
            var r = filesInfo.Slice(records[i] * FileRecordSize, FileRecordSize);
            _files[i] = (BinaryPrimitives.ReadInt32LittleEndian(r[8..]), BinaryPrimitives.ReadInt32LittleEndian(r[12..]), BinaryPrimitives.ReadInt32LittleEndian(r[16..]));
        }
    }

    /// <summary>Reads the decompressed index; without <paramref name="paths"/> only what finds a file by its path.</summary>
    public static GameIndex Parse(byte[] indexContent, bool paths = true)
    {
        ArgumentNullException.ThrowIfNull(indexContent);
        int offset = 0;

        // Bundles.
        int bundlesCount = BinaryPrimitives.ReadInt32LittleEndian(indexContent.AsSpan(offset));
        offset += 4;

        var bundleFiles = new string[bundlesCount];
        for (int i = 0; i < bundlesCount; i++)
        {
            int nameLen = BinaryPrimitives.ReadInt32LittleEndian(indexContent.AsSpan(offset));
            offset += 4;
            string name = Encoding.UTF8.GetString(indexContent, offset, nameLen);
            offset += nameLen;
            _ = BinaryPrimitives.ReadInt32LittleEndian(indexContent.AsSpan(offset)); // decompressed size
            offset += 4;

            bundleFiles[i] = ToBundlePath(name);
        }

        // Files.
        int filesCount = BinaryPrimitives.ReadInt32LittleEndian(indexContent.AsSpan(offset));
        offset += 4;
        var filesInfo = indexContent.AsSpan(offset, filesCount * FileRecordSize);
        offset += filesCount * FileRecordSize;
        if (!paths) return new GameIndex(filesInfo, bundleFiles, filesCount);

        // Directories (only needed to list paths).
        int dirsCount = BinaryPrimitives.ReadInt32LittleEndian(indexContent.AsSpan(offset));
        offset += 4;
        var dirs = new (int, int)[dirsCount];
        for (int i = 0; i < dirsCount; i++)
        {
            var d = indexContent.AsSpan(offset + i * 20);
            dirs[i] = (BinaryPrimitives.ReadInt32LittleEndian(d[8..]), BinaryPrimitives.ReadInt32LittleEndian(d[12..]));
        }
        offset += dirsCount * 20;

        // Remaining bytes: the path representation table, a bundle of its own.
        return new GameIndex(filesInfo, bundleFiles, filesCount) { Directories = dirs, PathTableBundle = indexContent[offset..] };
    }

    private static string ToBundlePath(string name)
    {
        string file = name.EndsWith(".bundle.bin", StringComparison.OrdinalIgnoreCase)
            ? name
            : name + ".bundle.bin";
        return file.StartsWith("Bundles2/", StringComparison.OrdinalIgnoreCase)
            ? file
            : "Bundles2/" + file;
    }

    /// <summary>
    /// Every file path, from the decompressed path table. Per directory record: a stream of (u32 n, NUL-terminated
    /// UTF-8 string); n = 0 toggles "base" mode (entering it clears the base list); otherwise the string is appended to
    /// base entry n − 1 when one exists; in base mode the result is added to the base list, else it is a path.
    /// </summary>
    public IEnumerable<string> Paths(byte[] pathTable)
    {
        foreach (var (start, size) in Directories)
        {
            var bases = new List<string>();
            bool baseMode = false;
            int pos = start, end = start + size;
            while (pos + 4 <= end)
            {
                int n = BinaryPrimitives.ReadInt32LittleEndian(pathTable.AsSpan(pos));
                pos += 4;
                if (n == 0)
                {
                    baseMode = !baseMode;
                    if (baseMode) bases.Clear();
                    continue;
                }
                int z = Array.IndexOf(pathTable, (byte)0, pos);
                string str = Encoding.UTF8.GetString(pathTable, pos, z - pos);
                pos = z + 1;
                if (n - 1 < bases.Count) str = bases[n - 1] + str;
                if (baseMode) bases.Add(str);
                else yield return str;
            }
        }
    }

    /// <summary>The path as the client's file functions look it up (PoE2 1.0 <c>0x1425831c0</c>, called by
    /// <c>0x14120b450</c>): '\\' is '/', and a separator after another one is dropped. Act 4's 4_2_2 lists a tile as
    /// <c>…/Shipwrecks//OceanLedge_ShipwreckBypass_CvCv_01.tdt</c>. The client's "." and ".." are left alone: no terrain
    /// list has them.</summary>
    internal static string Normal(string path)
    {
        path = path.Replace('\\', '/');
        while (path.Contains("//", StringComparison.Ordinal)) path = path.Replace("//", "/");
        return path;
    }

    /// <summary>Look up a file by its path (case-insensitive, <see cref="Normal"/> first).</summary>
    public bool TryGetFile(string path, out FileLocation location)
    {
        ulong h = MurmurHash64A.Hash(Encoding.UTF8.GetBytes(Normal(path).ToLowerInvariant()));
        int record = Array.BinarySearch(_hashes, h);
        if (record < 0)
        {
            location = default;
            return false;
        }
        while (record > 0 && _hashes[record - 1] == h) record--;
        var (bundleIdx, fileOffset, size) = _files[record];

        if ((uint)bundleIdx >= (uint)_bundleFiles.Length)
        {
            location = default;
            return false;
        }

        location = new FileLocation(bundleIdx, _bundleFiles[bundleIdx], fileOffset, size);
        return true;
    }
}
