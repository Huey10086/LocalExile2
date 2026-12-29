using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace GameServer.TestSupport;

/// <summary>
/// Several test programs share one suite. LE2_TEST_QUEUE names a folder with a file "units": a line for each piece of work, the longest
/// first, either a test class or one method of it (Namespace.Class or Namespace.Class.Method; "split" names every method that has a line of
/// its own). Each program takes the next piece nobody has taken, runs it, and comes back for another, so all of them end at about the same
/// time. A piece is taken by making a file of its number, which only one program can do. Lines may still be added while the programs run,
/// until there is a file "end". A program that finds no new piece takes single cases of the theories that others have begun, each by a file
/// too ("case.piece.name's hash"), so a long theory ends as soon as all programs together are through it. A file "broken" says that no more will come, and the programs die, so that nobody takes what ran for the whole.
/// In a program one test runs at a time: each has the process's shared state for itself, whatever its collection.
/// Tests no line names are taken by nobody; whoever wrote the list counts what ran against the list of all tests.
/// Without the variable xUnit runs as ever.
/// </summary>
public sealed class QueuedRun(IMessageSink sink) : XunitTestFramework(sink)
{
    protected override ITestFrameworkExecutor CreateExecutor(AssemblyName assembly) =>
        Environment.GetEnvironmentVariable("LE2_TEST_QUEUE") is { Length: > 0 } folder
            ? new Executor(folder, assembly, SourceInformationProvider, DiagnosticMessageSink) : base.CreateExecutor(assembly);

    sealed class Executor(string folder, AssemblyName assembly, ISourceInformationProvider source, IMessageSink diagnostics)
        : XunitTestFrameworkExecutor(assembly, source, diagnostics)
    {
        protected override async void RunTestCases(IEnumerable<IXunitTestCase> cases, IMessageSink messages, ITestFrameworkExecutionOptions options)
        {
            using var runner = new Runner(folder, TestAssembly, cases, DiagnosticMessageSink, messages, options);
            await runner.RunAsync();
        }
    }

    sealed class Runner(string folder, ITestAssembly assembly, IEnumerable<IXunitTestCase> cases, IMessageSink diagnostics, IMessageSink messages,
        ITestFrameworkExecutionOptions options) : XunitTestAssemblyRunner(assembly, cases, diagnostics, messages, options)
    {
        protected override async Task<RunSummary> RunTestCollectionsAsync(IMessageBus bus, CancellationTokenSource cancel)
        {
            var split = File.ReadLines(Path.Combine(folder, "split")).ToHashSet(StringComparer.Ordinal);
            // A method with a line of its own goes by it, the others of its class by the class's line.
            var work = TestCases.GroupBy(c => split.Contains(Method(c)) ? Method(c) : c.TestMethod.TestClass.Class.Name).ToDictionary(g => g.Key, g => g.ToList());
            var sum = new RunSummary();
            var waited = System.Diagnostics.Stopwatch.StartNew();
            var begun = new List<int>();            // the pieces that are the cases of one method, and may have some left
            async Task<bool> OneCase(int unit, string name)
            {
                foreach (var one in work[name].GroupBy(c => c.UniqueID))
                    if (Take("case", $"{unit}.{Hash(one.Key)}"))
                    {
                        sum.Aggregate(await RunTestCollectionAsync(bus, one.First().TestMethod.TestClass.TestCollection, one, cancel));
                        return true;
                    }
                return false;
            }
            for (int next = 0; !cancel.IsCancellationRequested;)
            {
                bool ended = File.Exists(Path.Combine(folder, "end"));      // looked for before the lines are read: none comes after it
                string[] units = Units();
                if (next == units.Length)
                {
                    if (begun.Count > 0)
                    {
                        if (!await OneCase(begun[0], units[begun[0]])) begun.RemoveAt(0);
                        waited.Restart();
                        continue;
                    }
                    if (ended) break;
                    if (File.Exists(Path.Combine(folder, "broken")) || waited.Elapsed > TimeSpan.FromMinutes(10))
                        Environment.FailFast("The queue of tests was cut off: this is no whole run.");
                    await Task.Delay(100);
                    continue;
                }
                for (; next < units.Length && !cancel.IsCancellationRequested; next++)
                {
                    if (!work.TryGetValue(units[next], out var mine)) continue;
                    bool shared = split.Contains(units[next]) && Divides(mine);
                    if (shared) begun.Add(next);
                    if (!Take("taken", $"{next}")) continue;
                    if (shared) while (!cancel.IsCancellationRequested && await OneCase(next, units[next])) { }
                    else foreach (var collection in mine.GroupBy(c => c.TestMethod.TestClass.TestCollection, TestCollectionComparer.Instance))
                            sum.Aggregate(await RunTestCollectionAsync(bus, collection.Key, collection, cancel));
                }
                waited.Restart();
            }
            return sum;
        }

        // The whole lines: the last one may still be on its way.
        string[] Units()
        {
            using var file = new StreamReader(new FileStream(Path.Combine(folder, "units"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            string text = file.ReadToEnd();
            return text[..(text.LastIndexOf('\n') + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }

        static string Method(IXunitTestCase c) => $"{c.TestMethod.TestClass.Class.Name}.{c.TestMethod.Method.Name}";

        // What a class keeps for all its cases (a fixture) is made anew for each: only the parts of a long list are worth that.
        static bool Divides(List<IXunitTestCase> cases) => cases.Count > 1 && (cases[0].TestMethod.Method.GetCustomAttributes(typeof(InPartsAttribute)).Any()
            || !cases[0].TestMethod.TestClass.Class.Interfaces.Any(i => i.Name.Contains("IClassFixture", StringComparison.Ordinal)));

        static string Hash(string id) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id)))[..32];

        bool Take(string what, string which)
        {
            string file = Path.Combine(folder, $"{what}.{which}");
            try
            {
                using var mark = new FileStream(file, FileMode.CreateNew);
                mark.Write(System.Text.Encoding.ASCII.GetBytes($"{Environment.ProcessId}\n"));
                return true;
            }
            catch (IOException) when (File.Exists(file)) { return false; }
        }
    }
}
