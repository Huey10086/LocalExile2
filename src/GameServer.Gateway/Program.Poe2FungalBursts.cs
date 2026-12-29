using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

partial class Program
{
    static bool HasFungalSpawners(IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        InstanceSessionPoe2.FungalBursts && objects.Any(o => o.Type is InstanceSessionPoe2.FungalSpawner or InstanceSessionPoe2.FungalPit);

    /// <summary>What bursts out of the area's fungal mushrooms at its level; null without any.</summary>
    internal static FungalBurstPoe2? Poe2FungalBurst(IReadOnlyList<Poe2Areas.PlacedObject> objects, int level) =>
        HasFungalSpawners(objects) ? FungalBurstPoe2.Of(Poe2MonsterSkillTable.Value.Find(InstanceSessionPoe2.FungalDaemon), level) : null;

    /// <summary>Their daemons, kept back: as many as can be out at once (each stays 4.8 s; the largest group in the recording has fourteen).</summary>
    internal static IReadOnlyList<Poe2Monster> Poe2FungalDaemons(string remote, string area, IReadOnlyList<Poe2Areas.PlacedObject> objects, byte level)
    {
        if (!HasFungalSpawners(objects)) return [];
        var at = objects.First(o => o.Type is InstanceSessionPoe2.FungalSpawner or InstanceSessionPoe2.FungalPit);
        int count = Math.Min(20, objects.Count(o => o.Type is InstanceSessionPoe2.FungalSpawner or InstanceSessionPoe2.FungalPit));
        var notes = new List<string>();
        Poe2Monster[] made = [.. Poe2Monsters.InArea([.. Enumerable.Repeat(new Poe2Areas.PlacedObject(InstanceSessionPoe2.FungalDaemon, null, null, at.X, at.Y, 0), count)],
            Poe2Varieties.Value, level, Poe2MonsterLevels.Value, notes).Select(m => m with { Dormant = true })];
        foreach (var note in notes.Distinct()) Console.WriteLine($"[gateway] {remote} {area}: fungal burst {note}");
        return made;
    }
}
