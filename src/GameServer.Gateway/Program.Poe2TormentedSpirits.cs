using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

partial class Program
{
    /// <summary>Where the area's rooms place the waiting spirit (the Hunting Grounds, beside Delwyn); null: none.</summary>
    internal static (int X, int Y)? Poe2SpiritPlace(IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        InstanceSessionPoe2.TormentedSpirits && objects.FirstOrDefault(o => o.Type == InstanceSessionPoe2.SpiritWaits) is { } at ? (at.X, at.Y) : null;

    /// <summary>The spirit that flees, its helper beside the possessed monster and the stag it calls: kept back until the hunt.</summary>
    internal static IReadOnlyList<Poe2Monster> Poe2SpiritMonsters(string remote, string area, IReadOnlyList<Poe2Areas.PlacedObject> objects, byte level)
    {
        if (Poe2SpiritPlace(objects) is not { } place) return [];
        var notes = new List<string>();
        Poe2Monster[] made = [.. Poe2Monsters.InArea([.. new[] { InstanceSessionPoe2.SpiritFlees, InstanceSessionPoe2.SpiritHelper, InstanceSessionPoe2.SpiritStag }
            .Select(v => new Poe2Areas.PlacedObject(v, null, null, place.X, place.Y, 0))], Poe2Varieties.Value, level, Poe2MonsterLevels.Value, notes)
            .Select(m => m with { Dormant = true })];
        foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {area}: tormented spirit {note}");
        return made.Length == 3 ? made : [];
    }
}
