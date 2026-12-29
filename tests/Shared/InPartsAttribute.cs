using System.Reflection;
using Xunit;
using Xunit.Sdk;

namespace GameServer.TestSupport;

/// <summary>A test over a long list as a theory of so many parts (its two arguments: the part, and how many there are), which run side by side
/// (QueuedRun). Each takes its share with <see cref="Of"/>; together they are the whole list.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class InPartsAttribute(int parts) : DataAttribute
{
    public int Parts => parts;

    public override IEnumerable<object[]> GetData(MethodInfo test) => Enumerable.Range(0, parts).Select(n => new object[] { n, parts });

    /// <summary>Every parts-th of the list. `whole`: a run that writes everything into one file, which the first part does alone.</summary>
    public static List<T> Of<T>(IEnumerable<T> all, int part, int parts, bool whole = false) =>
        whole ? part == 0 ? [.. all] : [] : [.. all.Where((_, i) => i % parts == part)];

    /// <summary>For what only the whole list has to fulfil: each part leaves its numbers, and the one that finds those of all parts gets their
    /// sums, the others null. The programs that share a run's parts have its queue in common; without one it is a single program.</summary>
    public static double[]? Together(string test, int part, int parts, params double[] mine)
    {
        string folder = Path.Combine(Environment.GetEnvironmentVariable("LE2_TEST_QUEUE") is { Length: > 0 } queue ? queue : Path.Combine(Path.GetTempPath(), $"gameserver-parts-{Environment.ProcessId}"), "sums");
        Directory.CreateDirectory(folder);
        string At(int n) => Path.Combine(folder, $"{test}.{n}");
        File.WriteAllText(At(part) + ".new", string.Join(' ', mine.Select(m => m.ToString("R", System.Globalization.CultureInfo.InvariantCulture))));
        File.Move(At(part) + ".new", At(part), true);
        if (!Enumerable.Range(0, parts).All(n => File.Exists(At(n)))) return null;
        var all = Enumerable.Range(0, parts).Select(n => File.ReadAllText(At(n)).Split(' ').Select(m => double.Parse(m, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList();
        return [.. mine.Select((_, i) => all.Sum(a => a[i]))];
    }

    /// <summary>The parts of every divided test of a suite are together the whole list, with nothing twice.</summary>
    public static void Check(Assembly suite)
    {
        var tests = suite.GetTypes().SelectMany(t => t.GetMethods()).Select(m => (Method: m, In: m.GetCustomAttribute<InPartsAttribute>())).Where(m => m.In is not null).ToList();
        Assert.NotEmpty(tests);
        Assert.All(tests, t =>
        {
            Assert.NotNull(t.Method.GetCustomAttribute<TheoryAttribute>());
            var cases = t.In!.GetData(t.Method).Select(d => ((int)d[0], (int)d[1])).ToList();
            foreach (int count in new[] { 0, 1, t.In.Parts, 1000 * t.In.Parts + 7 })
            {
                var all = Enumerable.Range(0, count).ToList();
                Assert.Equal(all, cases.SelectMany(p => Of(all, p.Item1, p.Item2)).Order());
                Assert.Equal(all, cases.SelectMany(p => Of(all, p.Item1, p.Item2, whole: true)));
            }
        });
    }
}
