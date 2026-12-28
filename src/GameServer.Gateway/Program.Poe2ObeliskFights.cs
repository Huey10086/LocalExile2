using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// The soldiers the Red Vale's obelisks call (InstanceSessionPoe2.ObeliskFights.cs), kept back until the click.
partial class Program
{
    // Recorded: of thirty 11 with a sword, 9 with sword and shield, 10 with a bow. By equal chances is inferred.
    private static readonly string[] Poe2ObeliskKinds = [.. new[] { "OneHandSwordQuest", "OneHandSwordShieldQuest", "BowQuest" }.Select(k => "Metadata/Monsters/SkeletonSoldier/Rusted/RustedSoldier" + k)];

    internal static IReadOnlyList<Poe2Monster> Poe2ObeliskSoldiers(string remote, IReadOnlyList<(int X, int Y)> obelisks, byte level, Random random, List<string> notes)
    {
        if (!InstanceSessionPoe2.ObeliskFights || obelisks.Count == 0) return [];
        var soldiers = new List<Poe2Monster>();
        foreach (var o in obelisks)
            soldiers.AddRange(Poe2Monsters.InArea([.. Enumerable.Range(0, InstanceSessionPoe2.ObeliskSoldiers)
                    .Select(_ => new Poe2Areas.PlacedObject(Poe2ObeliskKinds[random.Next(Poe2ObeliskKinds.Length)], null, null, o.X, o.Y, 0))], Poe2Varieties.Value, level, Poe2MonsterLevels.Value, notes)
                .Select(m => m with { Dormant = true, ObeliskSoldier = (o.X, o.Y) }));
        Console.WriteLine($"[gateway] {remote} {soldiers.Count} soldiers kept back for {obelisks.Count} obelisks");
        return soldiers;
    }
}
