using System.Buffers.Binary;
using GameServer.Data.Ggpk;

namespace GameServer.Data.Tests;

public class Poe2BundleTests
{
    // A single uncompressed test chunk exercises the real index and file lookup without any game files.
    sealed class TestDecoder : IOodleDecoder
    {
        public byte[] Decompress(ReadOnlyMemory<byte> compressed, int uncompressedSize)
        {
            Assert.Equal(uncompressedSize, compressed.Length);
            return compressed.ToArray();
        }
    }

    static byte[] Bundle(byte[] data, int chunk = 0)
    {
        if (chunk == 0) chunk = data.Length;
        int chunks = (data.Length + chunk - 1) / chunk;
        var header = new byte[60 + chunks * 4];
        BinaryPrimitives.WriteInt32LittleEndian(header, data.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(36), chunks);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(40), chunk);
        for (int i = 0; i < chunks; i++) BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(60 + i * 4), Math.Min(chunk, data.Length - i * chunk));
        return [.. header, .. data];
    }

    /// <summary>The game's index has millions of files and stays for as long as the server runs: twenty bytes for each, the path table
    /// only when asked for; of two records of one hash the first counts, as before.</summary>
    [Fact]
    public void The_index_finds_every_file_and_keeps_twenty_bytes_for_each()
    {
        const int count = 200_000;
        byte[] Index()
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            w.Write(1);
            w.Write(4);
            w.Write("test"u8);
            w.Write(0);
            w.Write(count + 2);
            for (int i = 0; i < count + 2; i++)
            {
                w.Write(MurmurHash64A.Hash(System.Text.Encoding.UTF8.GetBytes(i < count ? $"file{i}" : "file77")));
                w.Write(0);
                w.Write(i);
                w.Write(i * 2);
            }
            w.Write(1);
            w.Write(new byte[20]);
            w.Write("paths"u8);
            return stream.ToArray();
        }
        byte[] content = Index();
        var index = GameIndex.Parse(content, paths: false);
        for (int i = 0; i < count; i++)
        {
            Assert.True(index.TryGetFile($"file{i}", out var at));
            Assert.Equal(new FileLocation(0, "Bundles2/test.bundle.bin", i, i * 2), at);
        }
        Assert.False(index.TryGetFile("file", out _));
        Assert.Empty(index.PathTableBundle);
        Assert.Equal("paths"u8.ToArray(), GameIndex.Parse(content).PathTableBundle);

        // What the index holds: its arrays and nothing over them.
        long held = typeof(GameIndex).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Sum(f => f.GetValue(index) switch { ulong[] h => h.Length * 8L, (int, int, int)[] r => r.Length * 12L, string[] => 0, int => 0, System.Collections.ICollection { Count: 0 } => 0, var other => throw new InvalidOperationException($"{f.Name}: {other}") });
        Assert.Equal((count + 2) * 20L, held);
    }

    sealed class CountingDecoder : IOodleDecoder
    {
        public readonly List<byte> First = [];
        public byte[] Decompress(ReadOnlyMemory<byte> compressed, int uncompressedSize)
        {
            Assert.Equal(uncompressedSize, compressed.Length);
            First.Add(compressed.Span[0]);
            return compressed.ToArray();
        }
    }

    /// <summary>A level reads a thousand small files, many out of the same chunk: each chunk is unpacked once, the others never.</summary>
    [Fact]
    public void Only_the_chunks_of_a_file_are_unpacked_and_neighbours_share_them()
    {
        var root = Directory.CreateTempSubdirectory("le2-poe2-chunks-");
        try
        {
            string bundles = root.CreateSubdirectory("Bundles2").FullName;
            byte[] data = [.. Enumerable.Range(0, 38).Select(i => (byte)i)];   // chunks 0-9, 10-19, 20-29 and 30-37
            (string Path, int Offset, int Size)[] files = [("a", 11, 3), ("b", 14, 6), ("c", 18, 14), ("end", 32, 6), ("none", 38, 0)];
            using var stream = new MemoryStream();
            using var index = new BinaryWriter(stream);
            index.Write(1);
            index.Write(4);
            index.Write("test"u8);
            index.Write(data.Length);
            index.Write(files.Length);
            foreach (var f in files)
            {
                index.Write(MurmurHash64A.Hash(System.Text.Encoding.UTF8.GetBytes(f.Path)));
                index.Write(0);
                index.Write(f.Offset);
                index.Write(f.Size);
            }
            index.Write(0);
            File.WriteAllBytes(Path.Combine(bundles, "_.index.bin"), Bundle(stream.ToArray()));
            string bundle = Path.Combine(bundles, "test.bundle.bin");
            File.WriteAllBytes(bundle, Bundle(data, chunk: 10));

            var decoder = new CountingDecoder();
            using var game = GameFileSystem.OpenBundles(bundles, decoder);
            decoder.First.Clear();
            byte[] Expected(string path) => files.Where(f => f.Path == path).Select(f => data[f.Offset..(f.Offset + f.Size)]).Single();
            Assert.Equal(Expected("a"), game.ReadFile("a"));
            Assert.Equal(Expected("b"), game.ReadFile("b"));
            Assert.Equal([10], decoder.First);
            Assert.Equal(Expected("c"), game.ReadFile("c"));
            Assert.Equal(Expected("end"), game.ReadFile("end"));
            Assert.Empty(game.ReadFile("none"));
            Assert.Equal([10, 20, 30], decoder.First);

            // An update of the game may replace the file while the server has it open.
            File.Delete(bundle);
            game.ClearBundleCache();
            Assert.Throws<FileNotFoundException>(() => game.ReadFile("a"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void LooseBundlesResolveBalanceTablesAndRejectMissingPaths()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string bundles = root.CreateSubdirectory("Bundles2").FullName;
            using var stream = new MemoryStream();
            using var index = new BinaryWriter(stream);
            index.Write(1); // one bundle
            index.Write(4);
            index.Write("test"u8);
            index.Write(5); // uncompressed size
            index.Write(1); // one file at offset 1, length 3
            index.Write(MurmurHash64A.Hash("data/balance/worldareas.datc64"u8));
            index.Write(0);
            index.Write(1);
            index.Write(3);
            index.Write(0); // no directory records
            File.WriteAllBytes(Path.Combine(bundles, "_.index.bin"), Bundle(stream.ToArray()));
            File.WriteAllBytes(Path.Combine(bundles, "test.bundle.bin"), Bundle([0, 10, 20, 30, 0]));

            using var files = GameFileSystem.OpenBundles(bundles, new TestDecoder());
            Assert.Equal(new byte[] { 10, 20, 30 }, files.ReadFile("Data/Balance/WorldAreas.datc64"));
            // As the client looks a path up: Act 4's 4_2_2 tile set writes one of its tiles with "//".
            Assert.Equal(new byte[] { 10, 20, 30 }, files.ReadFile("Data//Balance\\WorldAreas.datc64"));
            Assert.False(files.TryReadFile("Data/WorldAreas.datc64", out var missing));
            Assert.Empty(missing);
            Assert.Throws<FileNotFoundException>(() => files.ReadFile("Data/Balance/Missing.datc64"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
