using GameServer.Core.Diagnostics;
using GameServer.Core.Protocol.Instance;

if (!GameServer.Core.Protocol.Poe2Build.AcceptsClient(Environment.GetEnvironmentVariable("Game_CLIENT")))
{
    Console.Error.WriteLine("Only PoE2 is supported. Unset Game_CLIENT or use poe2.");
    return 2;
}
if (GameServer.Core.Protocol.Poe2Build.Refusal(Environment.GetEnvironmentVariable("Game_POE2_BUILD")) is { } otherBuild)
{
    Console.Error.WriteLine($"[gateway] {otherBuild}");
    return 2;
}

ServerLog.Install("gateway");

// dotnet run --project src/GameServer.Gateway -- poe2-gem-coverage <out.json> [gems.json]
// Writes what the server does with each PoE2 gem (GemCoveragePoe2: each skill gem's path, each support stat's
// modifier) for scripts/re/poe2/gem_coverage.py, without starting the servers.
if (args.Length > 1 && args[0].Equals("poe2-gem-coverage", StringComparison.OrdinalIgnoreCase))
{
    var table = GameServer.Core.World.Poe2Gems.Load(args.Length > 2 ? args[2] : GameServer.Core.World.Poe2Gems.DefaultPath);
    File.WriteAllText(args[1], GemCoveragePoe2.Export(table));
    Console.WriteLine($"[gateway] gem coverage: {table.Gems.Count()} gems -> {args[1]}");
    return 0;
}

int port = int.TryParse(Environment.GetEnvironmentVariable("Game_GATEWAY_PORT"), out var p) ? p : 6112;
var keyring = InstanceKeyring.LoadOrCreate(Environment.GetEnvironmentVariable("Game_INSTANCE_SECRET")
    ?? Path.Combine("data", "instance-secret.bin"));
return await RunPoe2Gateway(port, keyring);
