using System.Runtime.CompilerServices;
using GameServer.Core.Protocol;

namespace GameServer.TestSupport;

/// <summary>Ends a test run set to another client build at once and with one message: every test would fail in a way of its own.</summary>
static class ClientBuildCheck
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        if (Poe2Build.Refusal(Environment.GetEnvironmentVariable("Game_POE2_BUILD")) is not { } refusal) return;
        Console.Error.WriteLine(refusal);
        Environment.Exit(1);
    }
}
