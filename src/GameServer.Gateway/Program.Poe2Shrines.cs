using System.Collections.Concurrent;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// Shrines (Poe2Shrines), none with Game_POE2_SHRINES=0: drawn once for an area instance.
partial class Program
{
    static readonly Lazy<Poe2Shrines.Table> Poe2ShrineTable = new(() =>
    {
        var table = Poe2Shrines.Load();
        Console.WriteLine($"[gateway] Game_POE2_SHRINES: {table.Shrines.Count} shrines, {table.Areas.Count} areas" +
            (table.Shrines.Count == 0 ? $" (no {Poe2Shrines.DefaultPath}: scripts/re/poe2/shrines.py)" : ""));
        return table;
    });

    // What a session of the instance uses: nothing while the shrines are off, unless some stand there from before.
    static Poe2Shrines.Table Poe2ShrinesServed(string instanceKey) =>
        Poe2Shrines.Enabled || Poe2PlacedShrines.GetValueOrDefault(instanceKey) is { Count: > 0 } ? Poe2ShrineTable.Value : Poe2Shrines.Table.Empty;

    // Each area instance's shrines and those used, kept while the Gateway runs, as Poe2PlacedStrongboxes.
    static readonly ConcurrentDictionary<string, IReadOnlyList<Poe2Shrines.Placed>> Poe2PlacedShrines = new();
    static readonly ConcurrentDictionary<(string Instance, int Shrine), bool> Poe2UsedShrines = new();

    static IReadOnlyList<ServerObjectPoe2> Poe2ShrineObjects(string remote, string area, string instanceKey, ServerLevelsPoe2.AreaData layout,
        IReadOnlyList<(int X, int Y)> clear, IReadOnlyList<(int X, int Y)> taken) => !Poe2Shrines.Enabled ? [] : [.. Poe2PlacedShrines.GetOrAdd(instanceKey, _ =>
        {
            if (layout.Walkable is not { } walkable) return [];
            var shrines = Poe2Shrines.InArea(Poe2ShrineTable.Value, area, walkable, layout.Width, layout.Height, clear, taken, ServerRandom.Create());
            foreach (var s in shrines) Console.WriteLine($"[gateway] {remote} {area}: {s.Shrine.Name} ({s.X}, {s.Y})");
            return shrines;
        }).Select(s => Poe2Shrines.ObjectOf(Poe2ShrineTable.Value, s, Poe2UsedShrines.ContainsKey((instanceKey, s.Number)))).OfType<ServerObjectPoe2>()];
}
