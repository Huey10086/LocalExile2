using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>
/// The server's numbers against Path of Building's for PoE2 (scripts/pob-parity/README.md). PobParity/expected.json holds
/// the cases (gems, supports, passives, item stats) and what PoB makes of each; <see cref="PobParityBench"/> builds a
/// session with the same loadout, casts, and measures what happens. A difference is an error unless PobParity/known.json
/// lists it with a reason. Skipped unless POB_PARITY=1 asks for it: a difference is something to look into, not a failure of
/// the suite.
/// </summary>
public class PobParityPoe2Tests(ITestOutputHelper output)
{
    sealed class ParityFactAttribute : FactAttribute { public ParityFactAttribute() => Skip = PobParityBench.SkipReason; }
    sealed class ParityTheoryAttribute : TheoryAttribute { public ParityTheoryAttribute() => Skip = PobParityBench.SkipReason; }

    enum Verdict { Match, Mismatch, SameAsBase, Known, StaleKnown }

    sealed record Row(PobParityBench.Case Case, string Quantity, double Server, double Pob, Verdict Verdict, string Note)
    {
        public double Ratio => Pob == 0 ? (Math.Abs(Server) < 1e-9 ? 1 : double.PositiveInfinity) : Server / Pob;
        // How far the ratio is from 1, the same for a half as for a double; nothing measured is the largest.
        public double Size => double.IsNaN(Ratio) || Ratio <= 0 || double.IsInfinity(Ratio) ? double.PositiveInfinity : Math.Abs(Math.Log(Ratio));
    }

    sealed record Known(Regex Case, string Quantity, string Reason);

    static readonly Lazy<PobParityBench?> Bench = new(PobParityBench.Load);

    static readonly Lazy<IReadOnlyDictionary<string, Row[]>> Results = new(Compare);

    static readonly Lazy<Known[]> KnownDifferences = new(() =>
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(PobParityBench.Fixture("known.json")));
        return [.. doc.RootElement.EnumerateArray().Select(e => new Known(new Regex("^(?:" + e.GetProperty("case").GetString() + ")$"),
            e.GetProperty("quantity").GetString()!, e.GetProperty("reason").GetString()!))];
    });

    public static IEnumerable<object[]> Cases() => PobParityBench.Cases().Select(c => new object[] { c.Name });

    [ParityTheory]
    [MemberData(nameof(Cases))]
    public void Server_matches_PoB(string name)
    {
        var wrong = Results.Value[name].Where(r => r.Verdict is Verdict.Mismatch or Verdict.StaleKnown).ToList();
        Assert.True(wrong.Count == 0, string.Join("; ", wrong.Select(r => $"{r.Quantity}: server {Number(r.Server)}, PoB {Number(r.Pob)} {r.Note}")));
    }

    /// <summary>The whole table, the largest difference first; to POB_PARITY_REPORT too when that names a file, with the matching
    /// rows when POB_PARITY_ALL is set (scripts/pob-parity/pob_parity.py report).</summary>
    [ParityFact]
    public void Report()
    {
        bool all = Environment.GetEnvironmentVariable("POB_PARITY_ALL") is { Length: > 0 };
        var rows = Results.Value.Values.SelectMany(r => r).ToList();
        int Count(Verdict v) => rows.Count(r => r.Verdict == v);
        var lines = new List<string>
        {
            $"PoB {PobParityBench.PobVersion} against the server: {rows.Count} values of {Results.Value.Count} cases, {Count(Verdict.Match)} match, "
                + $"{Count(Verdict.Mismatch)} differ, {Count(Verdict.SameAsBase)} differ only as their base case does, {Count(Verdict.Known)} known differences, "
                + $"{Count(Verdict.StaleKnown)} listed as known that match now.",
            "",
        };
        int width = Math.Min(90, rows.Max(r => r.Case.Name.Length));
        foreach (var (verdict, title) in new[] { (Verdict.Mismatch, "DIFFERENT"), (Verdict.StaleKnown, "MATCHES NOW (take it off known.json)"),
            (Verdict.Known, "KNOWN"), (Verdict.SameAsBase, "AS ITS BASE CASE"), (Verdict.Match, "MATCH") })
        {
            if (!all && verdict is Verdict.Match or Verdict.SameAsBase) continue;
            var some = rows.Where(r => r.Verdict == verdict).OrderByDescending(r => r.Size).ThenBy(r => r.Case.Name, StringComparer.Ordinal).ToList();
            if (some.Count == 0) continue;
            lines.Add($"{title} ({some.Count})");
            lines.Add($"{"case".PadRight(width)} | {"quantity",-14} | {"server",10} | {"PoB",10} | ratio");
            foreach (var r in some)
                lines.Add($"{r.Case.Name.PadRight(width)} | {r.Quantity,-14} | {Number(r.Server),10} | {Number(r.Pob),10} | {Number(r.Ratio)}{(r.Note == "" ? "" : "  " + r.Note)}");
            lines.Add("");
        }
        foreach (var line in lines) output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("POB_PARITY_REPORT") is { Length: > 0 } file) File.WriteAllLines(file, lines);
    }

    static string Number(double v) => double.IsNaN(v) ? "none" : double.IsInfinity(v) ? "inf" : Math.Abs(v) >= 100 ? v.ToString("F1") : v.ToString("0.###");

    static IReadOnlyDictionary<string, Row[]> Compare()
    {
        var bench = Bench.Value!;
        var measured = new ConcurrentDictionary<(string Case, string Quantity), (double Server, string Note)>();
        Parallel.ForEach(PobParityBench.Cases(), new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) }, c =>
        {
            foreach (var (quantity, pob) in c.Want)
            {
                try { measured[(c.Name, quantity)] = (bench.Measure(c, quantity, pob), ""); }
                catch (PobParityBench.CannotMeasure e) { measured[(c.Name, quantity)] = (double.NaN, e.Message); }
            }
        });
        var byName = PobParityBench.Cases().ToDictionary(c => c.Name);
        bool Matches(string quantity, double server, double pob, double seconds) => Math.Abs(server - pob) <= PobParityBench.Tolerance(quantity, pob, seconds);
        Row Judge(PobParityBench.Case c, string quantity, double pob)
        {
            var (server, note) = measured[(c.Name, quantity)];
            double lasts = c.Want.GetValueOrDefault("seconds", 4);
            bool match = Matches(quantity, server, pob, lasts);
            if (KnownDifferences.Value.FirstOrDefault(k => (k.Quantity == "*" || k.Quantity == quantity) && k.Case.IsMatch(c.Name)) is { } known)
                // One entry may cover several cases: it is stale only when it names this one.
                return new(c, quantity, server, pob, !match ? Verdict.Known : PobParityBench.Cases().Count(x => known.Case.IsMatch(x.Name)) == 1 ? Verdict.StaleKnown : Verdict.Match, known.Reason);
            if (match) return new(c, quantity, server, pob, Verdict.Match, note);
            // The base case (the gem alone) is as wrong in the same way: only that one counts.
            if (c.Base is { } b && byName[b].Want.TryGetValue(quantity, out double basePob) && basePob != 0 && pob != 0
                && measured[(b, quantity)].Server is var baseServer && !Matches(quantity, baseServer, basePob, lasts)
                && (double.IsNaN(server) && double.IsNaN(baseServer) || server == 0 && baseServer == 0 || Matches(quantity, server * basePob / Math.Max(1e-9, baseServer), pob, lasts)))
                return new(c, quantity, server, pob, Verdict.SameAsBase, $"as {b}");
            return new(c, quantity, server, pob, Verdict.Mismatch, note);
        }
        return byName.Values.ToDictionary(c => c.Name, c => c.Want.Select(w => Judge(c, w.Key, w.Value)).ToArray());
    }
}
