using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace GameServer.TestSupport;

/// <summary>
/// Several test programs share one suite. LE2_TEST_QUEUE names a folder with a file "units": a line for each piece of work, the longest
/// first, either a test class or one method of it (Namespace.Class or Namespace.Class.Method; "split" names every method that has a line of
/// its own). Each program takes the next piece nobody has taken, runs it, and comes back for another, so all of them end at about the same
/// time. A piece is taken by making a file of its number, which only one program can do. Lines may still be added while the programs run,
/// until there is a file "end"; a file "broken" says that no more will come, and the programs die, so that nobody takes what ran for the whole.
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
            for (int next = 0; !cancel.IsCancellationRequested;)
            {
                bool ended = File.Exists(Path.Combine(folder, "end"));      // looked for before the lines are read: none comes after it
                string[] units = Units();
                if (next == units.Length)
                {
                    if (ended) break;
                    if (File.Exists(Path.Combine(folder, "broken")) || waited.Elapsed > TimeSpan.FromMinutes(10))
                        Environment.FailFast("The queue of tests was cut off: this is no whole run.");
                    await Task.Delay(100);
                    continue;
                }
                for (; next < units.Length && !cancel.IsCancellationRequested; next++)
                    if (work.TryGetValue(units[next], out var mine) && Take(next))
                        foreach (var collection in mine.GroupBy(c => c.TestMethod.TestClass.TestCollection, TestCollectionComparer.Instance))
                            sum.Aggregate(await RunTestCollectionAsync(bus, collection.Key, collection, cancel));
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

        bool Take(int unit)
        {
            try
            {
                using var mark = new FileStream(Path.Combine(folder, $"taken.{unit}"), FileMode.CreateNew);
                mark.Write(System.Text.Encoding.ASCII.GetBytes($"{Environment.ProcessId}\n"));
                return true;
            }
            catch (IOException) when (File.Exists(Path.Combine(folder, $"taken.{unit}"))) { return false; }
        }
    }
}
