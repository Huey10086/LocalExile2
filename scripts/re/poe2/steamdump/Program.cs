// usage: dotnet run --project scripts/re/poe2/steamdump -- <Bundles2 dir> <outDir> <path>...
//        dotnet run --project scripts/re/poe2/steamdump -- <Bundles2 dir> <outDir> --serve
//        dotnet run --project scripts/re/poe2/steamdump -- <Bundles2 dir> --list <regex>
// Writes each path to <outDir>/<path with / as _>, or prints "<path>: not found". PoE2's index needs the Node ooz
// decoder (npm ci in Tools/ooz). --serve: paths on stdin, one a line; an empty line ends a request, answered with #done.
using GameServer.Data.Ggpk;
using GgDump;
// The repository root: the first parent of the build output that has Tools/ooz.
string root = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(root, "Tools", "ooz", "ooz_worker.mjs")))
    root = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar))
        ?? throw new InvalidOperationException("Tools/ooz/ooz_worker.mjs not found above the build output");
using var oodle = new NodeOodleDecoder("node", Path.Combine(root, "Tools", "ooz", "ooz_worker.mjs"));
using var files = GameFileSystem.OpenBundles(args[0], oodle);
if (args[1] == "--list")
{
    var re = new System.Text.RegularExpressions.Regex(args[2], System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    foreach (var p in files.EnumeratePaths()) if (re.IsMatch(p)) Console.WriteLine(p);
    return;
}
Directory.CreateDirectory(args[1]);
if (args is [_, _, "--serve"])
{
    Console.OutputEncoding = new System.Text.UTF8Encoding(false);
    using var input = new StreamReader(Console.OpenStandardInput(), new System.Text.UTF8Encoding(false));
    var asked = new List<string>();
    while (input.ReadLine() is { } line)
    {
        if (line.Length > 0) { asked.Add(line); continue; }
        Dump(asked);
        asked.Clear();
        Console.WriteLine("#done");
    }
    return;
}
Dump(args.Skip(2));

void Dump(IEnumerable<string> paths)
{
    // In the order they lie in: neighbours share the chunks that are unpacked.
    foreach (var path in paths.OrderBy(p => files.Index.TryGetFile(p, out var at) ? (at.BundleIndex, at.Offset) : (-1, 0)))
    {
        if (!files.TryReadFile(path, out byte[] data)) { Console.WriteLine($"{path}: not found"); continue; }
        string o = Path.Combine(args[1], path.Replace('/', '_'));
        File.WriteAllBytes(o, data);
        Console.WriteLine($"{path} -> {o} ({data.Length} bytes)");
    }
}
