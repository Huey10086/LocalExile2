using System.Security.Cryptography;
using System.Text.Json;

// Whether data/poe2 was made from the client files this Gateway opens: both can outlive a Steam update. install_data.py
// leaves data/poe2/stage.json with the data it makes, with the hash of the bundles' index and of each file, and the format
// number of each file whose content has changed (data-formats.json here, which is built into this Gateway).
partial class Program
{
    // Beside the start, for it reads some hundred megabytes.
    static void StartPoe2StageCheck() => Task.Run(() =>
    {
        foreach (string line in Poe2OlderData("data", Poe2DataFormats.Value)) Console.WriteLine($"[gateway] {line}");
        Console.WriteLine($"[gateway] poe2 data: {Poe2StageCheck("data", ServerLevelsPoe2.Bundles)}");
    });

    /// <summary>The number of a data file's format, and what goes wrong in play with an older file.</summary>
    internal sealed record Poe2DataFormat(int Format, string Older);

    // By file name, for the files whose content has changed since numbers are kept; any other has 1.
    internal static readonly Lazy<IReadOnlyDictionary<string, Poe2DataFormat>> Poe2DataFormats = new(() =>
    {
        using var list = typeof(Program).Assembly.GetManifestResourceStream("data-formats.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Poe2DataFormat>>(list, JsonSerializerOptions.Web)!;
    });

    /// <summary>What to print of the files of <paramref name="data"/>'s poe2 folder that were made before this server's <paramref name="formats"/>:
    /// a line on what to do and one for each file; nothing when there is none.
    /// A stamp without numbers is from before they were kept. A file written again since the stamp is left out, for its format is not
    /// known (<see cref="Poe2StageCheck"/> names it); without a stamp nothing is. The server starts all the same.</summary>
    internal static List<string> Poe2OlderData(string data, IReadOnlyDictionary<string, Poe2DataFormat> formats)
    {
        try
        {
            string stamp = Path.Combine(data, "poe2", "stage.json");
            if (!File.Exists(stamp)) return [];
            using var made = JsonDocument.Parse(File.ReadAllText(stamp));
            var files = made.RootElement.GetProperty("files");
            bool numbered = made.RootElement.TryGetProperty("formats", out var numbers);
            var lines = new List<string>();
            foreach (var (name, needed) in formats.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                string key = $"poe2/{name}", path = Path.Combine(data, "poe2", name);
                int has = numbered && numbers.TryGetProperty(key, out var number) ? number.GetInt32() : 1;
                if (has >= needed.Format || !files.TryGetProperty(key, out var hash) || !File.Exists(path) || HashOf(path) != hash.GetString()) continue;
                lines.Add($"  {name}: {needed.Older}");
            }
            if (lines.Count > 0)
                lines.Insert(0, $"WARNING: {(lines.Count == 1 ? "1 file of data/poe2 is" : $"{lines.Count} files of data/poe2 are")} older than this server. Run scripts/re/poe2/install_data.py and put its files in place. Until then:");
            return lines;
        }
        // Poe2StageCheck says what is wrong with the stamp.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException) { return []; }
    }

    private static string HashOf(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(file));
    }

    /// <summary>What the start's log says of <paramref name="data"/>'s poe2 folder and the client's <paramref name="bundles"/>. The
    /// server starts with any of the answers: another build's data it has refused before (Poe2DataBuild).</summary>
    internal static string Poe2StageCheck(string data, string bundles)
    {
        string stamp = Path.Combine(data, "poe2", "stage.json"), index = Path.Combine(bundles, "_.index.bin");
        try
        {
            if (!File.Exists(stamp)) return "not known whether it fits the client files: no stage.json (install_data.py writes it)";
            if (!File.Exists(index)) return $"not known whether it fits the client files: no _.index.bin in {bundles}";
            using var made = JsonDocument.Parse(File.ReadAllText(stamp));
            string build = made.RootElement.GetProperty("steamBuild").GetString() ?? "unknown";
            if (made.RootElement.GetProperty("index").GetString() != HashOf(index))
                return $"ERROR: made from other client files (Steam build {build}) than those in {bundles}. Generate it again from these (install_data.py)";
            var files = made.RootElement.GetProperty("files").EnumerateObject().ToDictionary(f => f.Name, f => f.Value.GetString());
            var changed = files.Where(f => Path.Combine(data, f.Key) is var path && (!File.Exists(path) || HashOf(path) != f.Value)).Select(f => f.Key).ToList();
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
    }
}
