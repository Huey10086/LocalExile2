using System.Collections.Concurrent;
using System.Text.Json;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Which probes of <see cref="PlayerStatBenchPoe2"/> each stat moves, and by how much: the raw measurements behind the
/// ledger, and the quick way to see what a stat does before a case is written for it.</summary>
public class PlayerStatFingerprintPoe2Tests(ITestOutputHelper output)
{
    /// <summary>Game_POE2_STAT_FINGERPRINT_OUT=&lt;file&gt;: every stat of the small and notable nodes (or those of the file
    /// Game_POE2_STAT_FINGERPRINT_ONLY, one a line) at 20 (or Game_POE2_STAT_FINGERPRINT_VALUE) in the plain scene: {stat: {probe: [without, with]}} of the probes that move.</summary>
    [Fact]
    public void Every_node_stat_is_measured()
    {
        if (!PresetWorldPoe2.Ready || !Protocol.Poe2Build.Is100 || Environment.GetEnvironmentVariable("Game_POE2_STAT_FINGERPRINT_OUT") is not { } file) return;
        var stats = Environment.GetEnvironmentVariable("Game_POE2_STAT_FINGERPRINT_ONLY") is { } only
            ? File.ReadAllLines(only).Where(l => l.Length > 0).ToList()
            : [.. Enumerable.Range(4, 65500).Select(id => PresetWorldPoe2.Passives.Find((ushort)id)).Where(n => n is { Keystone: false })
                .SelectMany(n => n!.Stats.Select(s => s.Id)).Distinct().Order(StringComparer.Ordinal)];
        int value = int.Parse(Environment.GetEnvironmentVariable("Game_POE2_STAT_FINGERPRINT_VALUE") ?? "20");
        var probes = PlayerStatBenchPoe2.Probes;
        var plain = probes.ToDictionary(p => p.Key, p => p.Value(PlayerStatBenchPoe2.Plain, null));
        foreach (var (name, v) in plain) output.WriteLine($"{name}: {v}");
        var moved = new ConcurrentDictionary<string, Dictionary<string, double[]>>();
        Parallel.ForEach(stats, new ParallelOptions { MaxDegreeOfParallelism = 4 }, stat =>
        {
            var d = new Dictionary<string, double[]>();
            foreach (var (name, probe) in probes)
            {
                double with;
                try { with = probe(PlayerStatBenchPoe2.Plain, new Dictionary<string, int> { [stat] = value }); }
                catch (InvalidOperationException e) { output.WriteLine($"{stat}: {name}: {e.Message}"); with = double.NaN; }
                if (!with.Equals(plain[name])) d[name] = [Finite(plain[name]), Finite(with)];
            }
            moved[stat] = d;
        });
        File.WriteAllText(file, JsonSerializer.Serialize(moved.OrderBy(m => m.Key, StringComparer.Ordinal).ToDictionary(m => m.Key, m => m.Value), new JsonSerializerOptions { WriteIndented = true }));
        output.WriteLine($"{stats.Count} stats, {moved.Count(m => m.Value.Count > 0)} move a probe");
    }

    static double Finite(double v) => double.IsFinite(v) ? v : -1;
}
