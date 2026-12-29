using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// The soldiers the Red Vale's obelisks call (InstanceSessionPoe2.ObeliskFights.cs), kept back until the click.
partial class Program
{
    // Recorded on the official server, 27 and 28 Dec, 1.0.1, in five calls: of 75 28 with a sword, 33 with sword and shield, 14 with a bow.
    private static readonly string[] Poe2ObeliskKinds = [.. new[] { "OneHandSwordQuest", "OneHandSwordShieldQuest", "BowQuest" }.Select(k => "Metadata/Monsters/SkeletonSoldier/Rusted/RustedSoldier" + k)];

    // No table links them to the daemon. The pack of the same soldiers in this area (MonsterPacks G1-rustedsoldier) weighs them 35, 35, 15 and the
    // crossbow 15, which none of the 75 had: 31, 31 and 13 of 75. That these weights hold here is inferred from the counts; a third each (25) fits badly.
    private static readonly int[] Poe2ObeliskWeights = [35, 35, 15];

    /// <summary>Mostly swords, few bows (env <c>Game_POE2_OBELISK_KINDS</c>, on unless "0": a third each).</summary>
    internal static bool Poe2ObeliskKindsWeighed { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_OBELISK_KINDS") != "0";

    private static string Poe2ObeliskKind(Random random)
    {
        if (!Poe2ObeliskKindsWeighed) return Poe2ObeliskKinds[random.Next(Poe2ObeliskKinds.Length)];
        int k = 0;
        for (int at = random.Next(Poe2ObeliskWeights.Sum()); at >= Poe2ObeliskWeights[k]; k++) at -= Poe2ObeliskWeights[k];
        return Poe2ObeliskKinds[k];
    }

    internal static IReadOnlyList<Poe2Monster> Poe2ObeliskSoldiers(string remote, IReadOnlyList<(int X, int Y)> obelisks, byte level, Random random, List<string> notes)
    {
        if (!InstanceSessionPoe2.ObeliskFights || obelisks.Count == 0) return [];
        var soldiers = new List<Poe2Monster>();
        foreach (var o in obelisks)
            soldiers.AddRange(Poe2Monsters.InArea([.. Enumerable.Range(0, InstanceSessionPoe2.ObeliskSoldiers)
                    .Select(_ => new Poe2Areas.PlacedObject(Poe2ObeliskKind(random), null, null, o.X, o.Y, 0))], Poe2Varieties.Value, level, Poe2MonsterLevels.Value, notes)
                .Select(m => m with { Dormant = true, ObeliskSoldier = (o.X, o.Y) }));
        Console.WriteLine($"[gateway] {remote} {soldiers.Count} soldiers kept back for {obelisks.Count} obelisks");
        return soldiers;
    }
}
