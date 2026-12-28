using Xunit.Abstractions;
using Xunit.Sdk;

namespace GameServer.TestSupport;

/// <summary>xUnit's own order, or with Game_TEST_ORDER=n the n-th random one, of the collections and of the tests of a class:
/// a test that needs another to have run before it fails there.</summary>
public sealed class ShuffledOrder(IMessageSink sink) : ITestCaseOrderer, ITestCollectionOrderer
{
    static readonly int? Order = int.TryParse(Environment.GetEnvironmentVariable("Game_TEST_ORDER"), out int n) ? n : null;

    public IEnumerable<T> OrderTestCases<T>(IEnumerable<T> testCases) where T : ITestCase =>
        Order is int n ? Shuffled(testCases, t => t.UniqueID, n) : new DefaultTestCaseOrderer(sink).OrderTestCases(testCases);

    public IEnumerable<ITestCollection> OrderTestCollections(IEnumerable<ITestCollection> testCollections) =>
        Order is int n ? Shuffled(testCollections, c => c.DisplayName, n) : new DefaultTestCollectionOrderer().OrderTestCollections(testCollections);

    static T[] Shuffled<T>(IEnumerable<T> items, Func<T, string> name, int order)
    {
        T[] all = [.. items.OrderBy(name, StringComparer.Ordinal)];
        new Random(order).Shuffle(all);
        return all;
    }
}
