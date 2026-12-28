using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using GameServer.Data.Terrain.Generation;

namespace LevelGenTool;

/// <summary>`lg.ps1 poe2 layouts &lt;first-last seed&gt; [area regex] [--out file]`: one line per level that generates: area,
/// WorldAreas HASH16, seed, tile hash, a digest of every placed object in order, checkpoints. Two generators whose lines
/// agree make the same level; a plain diff of the two files names the ones that changed.</summary>
static class Poe2Layouts
{
    public static int Run(string[] args)
    {
        string? Option(string name) => Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
        var seeds = args[0].Split('-').Select(uint.Parse).ToArray();
        var filter = new Regex(args.Length > 1 && !args[1].StartsWith("--") ? args[1] : "^G[1-6]_");
        var read = Poe2.Open().Read;
        var areas = new RawDat(read("Data/Balance/WorldAreas.datc64")!);
        var lines = new List<string>();
        foreach (int row in Enumerable.Range(0, areas.Count).Where(r => filter.IsMatch(areas.String(r, 0)) && areas.RefList(r, 0x60).Any()))
            for (uint seed = seeds[0]; seed <= seeds[^1]; seed++)
            {
                string id = areas.String(row, 0);
                try
                {
                    var level = Poe2Level.Generate(Poe2.Files(), read, id, seed);
                    string objects = string.Join('\n', level.Objects.Select(o => FormattableString.Invariant($"{o.Type} {o.X} {o.Y}")));
                    lines.Add($"{id}\t{areas.U16(row, 0x2a)}\t{seed}\t{level.TileHash}\t{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(objects)))[..16]}\t" +
                        level.Objects.Count(o => o.Type.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase)));
                }
                catch (Exception e) { Console.WriteLine($"{id} seed {seed}: {e.Message}"); }
            }
        if (Option("--out") is { } file) File.WriteAllLines(file, lines); else lines.ForEach(Console.WriteLine);
        return 0;
    }
}
