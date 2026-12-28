using System.Runtime.CompilerServices;
using GameServer.Core.World;

namespace GameServer.TestSupport;

/// <summary>Every generator the server makes in a test starts from the same seed, so a test rolls the same in every run and
/// whatever runs next to it. Game_TEST_SEED=n runs the tests with other rolls.</summary>
static class SeededRandom
{
    /// <summary>Set by a test about unseeded rolls: on its thread the server's own generator is used.</summary>
#pragma warning disable CS0649   // only the Core tests set it
    [ThreadStatic] internal static bool Unseeded;
#pragma warning restore CS0649

    [ModuleInitializer]
    internal static void Initialize()
    {
        int seed = int.TryParse(Environment.GetEnvironmentVariable("Game_TEST_SEED"), out int n) ? n : 1;
        ServerRandom.Create = () => Unseeded ? Random.Shared : new Random(seed);
        DirectionWalk.ThrowAhead = true;   // nothing may walk the player ahead of the session's time
    }
}
