using System.Reflection;
using System.Runtime.CompilerServices;

namespace GameServer.TestSupport;

/// <summary>
/// The base of the tests' generators that give a fixed value. .NET's NextInt64 draws 64 bits with Next(int) and draws again
/// until they fit under the limit; with the same value each time it never ends, and the test run hangs without a word. Here
/// NextInt64 is the same share of its range as NextDouble.
/// </summary>
abstract class SteadyRandom(int seed = 1) : Random(seed)
{
    public override long NextInt64() => NextInt64(long.MaxValue);
    public override long NextInt64(long max) => NextInt64(0, max);
    public override long NextInt64(long min, long max) => max <= min ? min : Math.Min(max - 1, min + (long)(NextDouble() * (max - min)));
}

/// <summary>Finds the generators of a test project that can hang in NextInt64. It runs when the test assembly is loaded: as a
/// test it could come after the one that hangs.</summary>
static class SteadyRandomGuard
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        var faults = typeof(SteadyRandomGuard).Assembly.GetTypes().Where(CanHang).Select(t => t.FullName).ToList();
        if (faults.Count > 0)
            // An exception here reaches the console without its text; the runner prints what the process ended with.
            Environment.FailFast("These test generators fix Next(int) or Sample() but keep .NET's NextInt64, which draws "
                + $"again until a value fits and never ends with a fixed one. Derive them from SteadyRandom instead of Random: {string.Join(", ", faults)}");
    }

    internal static bool CanHang(Type type)
    {
        if (!type.IsSubclassOf(typeof(Random))) return false;
        bool Own(string name, params Type[] arguments) => type.GetMethod(name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, arguments)!.DeclaringType != typeof(Random);
        return (Own("Next", typeof(int)) || Own("Sample"))
            && !(Own("NextInt64") && Own("NextInt64", typeof(long)) && Own("NextInt64", typeof(long), typeof(long)));
    }
}
