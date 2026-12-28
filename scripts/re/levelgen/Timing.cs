using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using GameServer.Data.Ggpk;
using GameServer.Data.Terrain.Generation;
using GgDump;

namespace LevelGenTool;

/// <summary>`lg.ps1 poe2 time [seed] [area…]`: how long the Gateway takes for each area (without areas: Act 1 and every later
/// campaign area). Each is generated twice: with nothing of the game files kept ("first", as after a start of the server) and with
/// all it reads kept ("again"). The columns after them are the first time's reads: files, their time, and the chunks unpacked
/// for them (the unpacker's own time in brackets). The last column is a digest of the whole <see cref="Poe2Level"/>: a change
/// meant to be faster only must leave every one as it was.</summary>
static class Timing
{
    sealed class Meter(IOodleDecoder inner) : IOodleDecoder
    {
        public int Chunks;
        public readonly Stopwatch Time = new();
        public byte[] Decompress(ReadOnlyMemory<byte> compressed, int uncompressedSize)
        {
            Interlocked.Increment(ref Chunks);
            Time.Start();
            try { return inner.Decompress(compressed, uncompressedSize); }
            finally { Time.Stop(); }
        }
    }

    public static int Run(string bundles, string ooz, uint seed, IReadOnlyList<string> areas)
    {
        using var node = new NodeOodleDecoder("node", ooz);
        var meter = new Meter(node);
        var fs = GameFileSystem.OpenBundles(bundles, meter);
        var reading = new Stopwatch();
        int files = 0;
        byte[]? Read(string path)
        {
            reading.Start();
            files++;
            try { return fs.TryReadFile(path, out var d) ? d : null; }
            finally { reading.Stop(); }
        }
        if (areas.Count == 0) areas = [.. Poe2.Act1, .. Poe2Campaign.Load(Read).Areas.Select(a => a.Id)];
        Console.WriteLine("area\tfirst ms\tagain ms\tfiles\tread ms\tchunks (unpack ms)\tdigest");
        foreach (string area in areas)
        {
            fs.ClearBundleCache();
            var cache = new TerrainCache(Read);
            (files, meter.Chunks) = (0, 0);
            reading.Reset();
            meter.Time.Reset();
            try
            {
                var clock = Stopwatch.StartNew();
                var level = Poe2Level.Generate(cache, Read, area, seed);
                string first = $"{clock.ElapsedMilliseconds}", reads = $"{files}\t{reading.ElapsedMilliseconds}\t{meter.Chunks} ({meter.Time.ElapsedMilliseconds})";
                clock.Restart();
                Poe2Level.Generate(cache, Read, area, seed);
                string again = $"{clock.ElapsedMilliseconds}";
                string digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(level with { Milliseconds = 0 })))[..16];
                Console.WriteLine($"{area}\t{first}\t{again}\t{reads}\t{digest}");
            }
            catch (Exception e) { Console.WriteLine($"{area}\tstops: {e.GetType().Name}: {e.Message.Split('\n')[0]}"); }
        }
        return 0;
    }
}
