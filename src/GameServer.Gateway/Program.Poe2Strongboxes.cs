using System.Collections.Concurrent;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// Strongboxes (Poe2Strongboxes), not with Game_POE2_STRONGBOXES=0: drawn once for an area instance, with their guards.
partial class Program
{
    // Which guards can be written depends on the components Game_POE2_BOSSES allows: a table for each.
    static Lazy<Poe2Strongboxes.Table> Poe2StrongboxTable => MonsterObjectPoe2.AllowNoDataExtras ? Poe2StrongboxTableWithExtras : Poe2StrongboxTableAlone;
    static readonly Lazy<Poe2Strongboxes.Table> Poe2StrongboxTableAlone = new(LoadPoe2StrongboxTable), Poe2StrongboxTableWithExtras = new(LoadPoe2StrongboxTable);

    static Poe2Strongboxes.Table LoadPoe2StrongboxTable()
    {
        var leftOut = new List<string>();
        var table = Poe2Strongboxes.WithWorking(Poe2Strongboxes.Load(), id => Poe2Varieties.Value.GetValueOrDefault(id) is { } v
            && MonsterObjectPoe2.CanSerialize(v.Components) && (v.AttackEffect >= 0 || v.Ranged is not null), leftOut);
        Console.WriteLine($"[gateway] Game_POE2_STRONGBOXES: {table.Kinds.Count} kinds, {table.Areas.Count} areas, {table.Groups.Count} groups of guards" +
            (table.Kinds.Count == 0 ? $" (no {Poe2Strongboxes.DefaultPath}: scripts/re/poe2/strongboxes.py)" : "") +
            (leftOut.Count == 0 ? "" : $"; left out: {string.Join(", ", leftOut)}"));
        return table;
    }

    // What a session of the instance uses: nothing while the boxes are off, unless some stand there from before.
    static Poe2Strongboxes.Table Poe2StrongboxesServed(string instanceKey) =>
        Poe2Strongboxes.Enabled || Poe2PlacedStrongboxes.GetValueOrDefault(instanceKey) is { Count: > 0 } ? Poe2StrongboxTable.Value : Poe2Strongboxes.Table.Empty;

    // Each area instance's boxes and what became of them, kept while the Gateway runs, as Poe2OpenedChests.
    static readonly ConcurrentDictionary<string, IReadOnlyList<Poe2Strongboxes.Placed>> Poe2PlacedStrongboxes = new();
    static readonly ConcurrentDictionary<(string Instance, int Box), Poe2Strongboxes.State> Poe2OpenedStrongboxes = new();

    static IReadOnlyList<Poe2Strongboxes.State> Poe2StrongboxStates(string instanceKey) =>
        [.. (Poe2PlacedStrongboxes.GetValueOrDefault(instanceKey) ?? []).Select(b => Poe2OpenedStrongboxes.GetValueOrDefault((instanceKey, b.Number))).OfType<Poe2Strongboxes.State>()];

    /// <summary>The instance's strongboxes, drawn at the first entry; its monsters' roll asks first, for the guards.</summary>
    static IReadOnlyList<Poe2Strongboxes.Placed> Poe2StrongboxesOf(string remote, string area, string instanceKey, int level, ServerLevelsPoe2.AreaData layout,
        IReadOnlyList<(int X, int Y)> clear, IReadOnlyList<(int X, int Y)> taken) => !Poe2Strongboxes.Enabled ? [] : Poe2PlacedStrongboxes.GetOrAdd(instanceKey, _ =>
        {
            if (layout.Walkable is not { } walkable) return [];
            var boxes = Poe2Strongboxes.InArea(Poe2StrongboxTable.Value, area, level, walkable, layout.Width, layout.Height, clear, taken, ServerRandom.Create());
            foreach (var b in boxes)
                Console.WriteLine($"[gateway] {remote} {area}: {b.Kind.Name} {b.Number} ({b.X}, {b.Y}), rarity {b.Rarity}, {b.Packs.Count} packs of group {b.Group}, " +
                    string.Join(", ", b.Stats.Select(s => $"{s.Key} {s.Value}")));
            return boxes;
        });

    /// <summary>The boxes' guards, kept back until their box is opened.</summary>
    internal static IReadOnlyList<Poe2Monster> Poe2StrongboxGuards(IReadOnlyList<Poe2Strongboxes.Placed> boxes, IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties,
        byte level, IReadOnlyList<Poe2Monsters.LevelStats> levels, Poe2MonsterRarity.Table mods, Func<int, int, bool> walkable, Random random, List<string> notes)
    {
        var guards = new List<Poe2Monster>();
        foreach (var box in boxes)
        {
            // Where a guard goes back to after the player's death: a free cell of its own round the box.
            var cells = Enumerable.Range(-15, 31).SelectMany(x => Enumerable.Range(-15, 31).Select(y => (X: box.X + x * 2, Y: box.Y + y * 2)))
                .Where(c => Math.Max(Math.Abs(c.X - box.X), Math.Abs(c.Y - box.Y)) > 4 && walkable(c.X, c.Y))
                .OrderBy(c => Math.Pow(c.X - box.X, 2) + Math.Pow(c.Y - box.Y, 2)).ToList();
            int number = 0;
            for (int p = 0; p < box.Drawn.Count; p++)
            {
                var made = new List<Poe2Monster>();
                foreach (string member in box.Drawn[p].Members)
                {
                    var at = cells.Count == 0 ? (box.X, box.Y) : cells[number % cells.Count];
                    if (Poe2Monsters.InArea([new(member, null, null, at.Item1, at.Item2, 0)], varieties, level, levels, notes) is [var one, ..])
                        made.Add(one with { Dormant = true, StrongboxGuard = (box.Number, p, number++) });
                }
                guards.AddRange(mods.Affixes.Count == 0 || made.Count == 0 ? made
                    : Poe2MonsterRarity.Apply(mods, made, _ => 0, [box.Drawn[p].Rarity], random));
            }
        }
        return guards;
    }
}
