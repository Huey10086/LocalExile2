using System.Reflection;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace GameServer.TestSupport;

/// <summary>
/// Several test programs share one suite. LE2_TEST_QUEUE names a folder with a file "units": a line for each piece of work, the longest
/// first, either a test class or one method of it (Namespace.Class or Namespace.Class.Method). Each program takes the next piece nobody has
/// taken, runs it, and comes back for another, so all of them end at about the same time. A piece is taken by making a file of its number,
/// which only one program can do. In a program one test runs at a time: each has the process's shared state for itself, whatever its collection.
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
            string[] units = await File.ReadAllLinesAsync(Path.Combine(folder, "units"));
            var split = units.ToHashSet(StringComparer.Ordinal);
            // A method with a line of its own goes by it, the others of its class by the class's line.
            var work = TestCases.GroupBy(c => split.Contains(Method(c)) ? Method(c) : c.TestMethod.TestClass.Class.Name).ToDictionary(g => g.Key, g => g.ToList());
            var sum = new RunSummary();
            for (int i = 0; i < units.Length && !cancel.IsCancellationRequested; i++)
                if (work.TryGetValue(units[i], out var mine) && Take(i))
                    foreach (var collection in mine.GroupBy(c => c.TestMethod.TestClass.TestCollection, TestCollectionComparer.Instance))
                        sum.Aggregate(await RunTestCollectionAsync(bus, collection.Key, collection, cancel));
            return sum;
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
