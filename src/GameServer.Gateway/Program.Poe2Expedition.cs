using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

/// <summary>What the explosives of Plunder's Point dig up (<see cref="Poe2Expedition"/>, Game_POE2_EXPLOSIVES).</summary>
partial class Program
{
    internal static IReadOnlyList<Poe2Expedition.Target> Poe2BuriedTargets(ushort hash, uint seed, ulong instance, IReadOnlyList<Poe2Areas.PlacedObject> objects,
        ServerLevelsPoe2.AreaData layout) =>
        Poe2Expedition.Enabled && layout.Walkable is { } walkable && objects.FirstOrDefault(o => o.Type == Poe2Expedition.Detonator) is { } detonator
            ? Poe2Expedition.Bury((detonator.X, detonator.Y), walkable, layout.Width, layout.Height, new Random(ServerRandom.Seed(hash, seed, instance, Poe2Expedition.Ruleset)))
            : [];

    // Most of what is buried is in the later acts' and the maps' files, whatever Game_POE2_LATER_ACTS and Game_POE2_ENDGAME say.
    static readonly Lazy<IReadOnlyDictionary<string, Poe2Monsters.Variety>> Poe2BuriedVarieties = new(() =>
    {
        var known = Poe2Varieties.Value;
        return Poe2Expedition.Fodder.Concat(Poe2Expedition.Elites).SelectMany(p => p.Entries).All(e => known.ContainsKey(e.Variety)) ? known
            : Poe2ResistantVarieties(Poe2ArmedVarieties(Poe2EndgameVarieties(Poe2Monsters.WithLater(known, Poe2Monsters.Load(Poe2Monsters.LaterPath)), on: true)));
    });

    /// <summary>The monsters under the targets, kept back until a blast.</summary>
    internal static IReadOnlyList<Poe2Monster> Poe2BuriedMonsters(string remote, ushort hash, IReadOnlyList<Poe2Expedition.Target> targets, ServerLevelsPoe2.AreaData layout,
        byte? areaLevel, IReadOnlyDictionary<string, Poe2Monsters.Variety>? varieties = null)
    {
        if (targets.Count == 0 || layout.Walkable is not { } walkable) return [];
        string id = Poe2AreaId(hash);
        byte level = areaLevel ?? Poe2Areas.ByHash(hash)?.Level ?? 1;
        var random = ServerRandom.Create();
        var notes = new List<string>();
        var made = new List<Poe2Monster>();
        varieties ??= Poe2BuriedVarieties.Value;
        for (int t = 0; t < targets.Count; t++)
        {
            var under = Poe2Expedition.Under(targets[t], walkable, random).ToList();
            notes.AddRange(under.Where(m => !varieties.ContainsKey(m.Variety)).Select(m => $"{m.Variety}: not in the variety files"));
            made.AddRange(Poe2Monsters.InArea([.. under.Select(m => new Poe2Areas.PlacedObject(m.Variety, null, null, m.X, m.Y, 0))],
                varieties, level, Poe2MonsterLevels.Value, notes).Select(m => m with { Dormant = true, Buried = t }));
        }
        foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {id}: buried {note}");
        Console.WriteLine($"[gateway] {remote} {id}: {made.Count} monsters buried; markers: {string.Join(", ", targets.Select(t => $"{t.Kind} ({t.X}, {t.Y})"))}");
        return Poe2SkilledMonsters(remote, id, made);
    }

    /// <summary>The chests under the targets: after the area's own, so that those keep their places in the opened list.</summary>
    internal static IEnumerable<ChestObjectPoe2> Poe2BuriedChests(IReadOnlyList<Poe2Expedition.Target> targets, Poe2Chests.Table? table = null)
    {
        if (!(table ?? Poe2ChestTable.Value).Types.TryGetValue(Poe2Expedition.Chest, out var type)) yield break;
        for (int t = 0; t < targets.Count; t++)
            if (targets[t].Kind == Poe2Expedition.Kind.Chest) yield return Poe2Chests.Of(type, targets[t].X, targets[t].Y) with { Buried = t };
    }
}
