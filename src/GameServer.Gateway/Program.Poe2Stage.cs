using System.Security.Cryptography;
using System.Text.Json;

// Whether data/poe2 was made from the client files this Gateway opens: both can outlive a Steam update. install_data.py
// leaves data/poe2/stage.json with the data it makes, with the hash of the bundles' index and of each file.
partial class Program
{
    // Beside the start, for it reads some hundred megabytes.
    static void StartPoe2StageCheck() => Task.Run(() => Console.WriteLine($"[gateway] poe2 data: {Poe2StageCheck("data", ServerLevelsPoe2.Bundles)}"));

    /// <summary>What the start's log says of <paramref name="data"/>'s poe2 folder and the client's <paramref name="bundles"/>. The
    /// server starts with any of the answers.</summary>
    internal static string Poe2StageCheck(string data, string bundles)
    {
        string stamp = Path.Combine(data, "poe2", "stage.json"), index = Path.Combine(bundles, "_.index.bin");
        try
        {
            if (!File.Exists(stamp)) return "not known whether it fits the client files: no stage.json (install_data.py writes it)";
            if (!File.Exists(index)) return $"not known whether it fits the client files: no _.index.bin in {bundles}";
            using var made = JsonDocument.Parse(File.ReadAllText(stamp));
            string build = made.RootElement.GetProperty("steamBuild").GetString() ?? "unknown";
            if (made.RootElement.GetProperty("index").GetString() != Hash(index))
                return $"ERROR: made from other client files (Steam build {build}) than those in {bundles}. Generate it again from these (install_data.py)";
            var files = made.RootElement.GetProperty("files").EnumerateObject().ToDictionary(f => f.Name, f => f.Value.GetString());
            var changed = files.Where(f => Path.Combine(data, f.Key) is var path && (!File.Exists(path) || Hash(path) != f.Value)).Select(f => f.Key).ToList();
            var others = Directory.GetFiles(Path.Combine(data, "poe2"), "*.json").Select(f => $"poe2/{Path.GetFileName(f)}")
                .Where(f => f != "poe2/stage.json" && !files.ContainsKey(f)).Order(StringComparer.Ordinal).ToList();
            string left = others.Count == 0 ? "" : $". Not from that run: {Few(others)}";
            return changed.Count == 0 ? $"made from these client files (Steam build {build}){left}"
                : $"WARNING: made from these client files (Steam build {build}), but {changed.Count} of {files.Count} files are gone or were written again since: {Few(changed)}{left}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return $"not known whether it fits the client files: {e.Message.Split('\n')[0]}";
        }

        static string Few(List<string> names) => string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" and {names.Count - 5} more" : "");

        static string Hash(string path)
        {
            using var file = File.OpenRead(path);
            return Convert.ToHexStringLower(SHA256.HashData(file));
        }
    }
}
