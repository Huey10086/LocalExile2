using System.Runtime.CompilerServices;
using GameServer.Core.World;

namespace GameServer.TestSupport;

/// <summary>Ends a test run on another client build's data at once and with one message: every test on the real tables would fail in a
/// way of its own (the setting itself: ClientBuildCheck). Without private data nothing is checked, and the tests that need it are skipped as ever.</summary>
static class ClientDataCheck
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        string? stage = Environment.GetEnvironmentVariable("LE2_STAGE"), other = Environment.GetEnvironmentVariable("Game_POE2_TEST_DATA");
        string? refusal = (string.IsNullOrWhiteSpace(other) ? Checkout() is { } root ? Poe2DataBuild.Refusal(Path.Combine(root, "data", "poe2")) : null
                : Poe2DataBuild.Refusal(other))
            ?? (string.IsNullOrWhiteSpace(stage) ? null : Poe2DataBuild.Refusal(Path.Combine(stage, "data", "poe2")));
        if (refusal is null) return;
        Console.Error.WriteLine(refusal);
        Environment.Exit(1);
    }

    static string? Checkout([CallerFilePath] string source = "")
    {
        foreach (string? start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(source) })
            for (string? at = start; at is not null; at = Path.GetDirectoryName(at))
                if (File.Exists(Path.Combine(at, "GameServer.slnx"))) return at;
        return null;
    }
}
