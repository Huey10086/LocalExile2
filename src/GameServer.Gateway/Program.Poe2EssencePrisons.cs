using System.Collections.Concurrent;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// Monsters imprisoned in essences (Poe2EssencePrisons), none with Game_POE2_ESSENCES=0: drawn once for an area instance.
partial class Program
{
    static readonly Lazy<Poe2EssencePrisons.Table> Poe2PrisonTable = new(() =>
    {
        var table = Poe2EssencePrisons.Load();
        Console.WriteLine($"[gateway] Game_POE2_ESSENCES: {table.Essences.Count} essences, {table.Areas.Count} areas" +
            (table.Essences.Count == 0 ? $" (no {Poe2EssencePrisons.DefaultPath}: scripts/re/poe2/essence_prisons.py)" : ""));
        return table;
    });

    // Each area instance's prisons and those whose essence has dropped, kept while the Gateway runs, as Poe2PlacedStrongboxes.
    static readonly ConcurrentDictionary<string, IReadOnlyList<Poe2EssencePrisons.Placed>> Poe2PlacedPrisons = new();
    static readonly ConcurrentDictionary<(string Instance, int Prison), bool> Poe2EmptiedPrisons = new();

    static IReadOnlyList<Poe2EssencePrisons.Placed> Poe2PrisonsOf(string remote, string area, string instanceKey, int level, ServerLevelsPoe2.AreaData layout,
        IReadOnlyList<(int X, int Y)> clear, IReadOnlyList<(int X, int Y)> taken) => Poe2PlacedPrisons.GetOrAdd(instanceKey, _ =>
        {
            if (layout.Walkable is not { } walkable) return [];
            var prisons = Poe2EssencePrisons.InArea(Poe2PrisonTable.Value, area, level, walkable, layout.Width, layout.Height,
                layout.Objects ?? [], clear, taken, ServerRandom.Create());
            foreach (var p in prisons)
                Console.WriteLine($"[gateway] {remote} {area}: essence prison {p.Number} ({p.X}, {p.Y}), {string.Join(", ", p.Essences.Select(e => e.Type.Split('/')[^1]))}");
            return prisons;
        });

    static IReadOnlyList<ServerObjectPoe2> Poe2PrisonObjects(string instanceKey) =>
        [.. (Poe2PlacedPrisons.GetValueOrDefault(instanceKey) ?? []).SelectMany(p =>
        {
            bool emptied = Poe2EmptiedPrisons.ContainsKey((instanceKey, p.Number));
            return (IEnumerable<ServerObjectPoe2>)[.. Poe2EssencePrisons.ObjectOf(Poe2PrisonTable.Value, p, emptied) is { } big ? [big] : Array.Empty<ServerObjectPoe2>(),
                .. Poe2EssencePrisons.SmallOf(Poe2PrisonTable.Value, p, emptied)];
        })];

    /// <summary>The prisons with their small crystals where their other monsters stand; one without a monster could never be emptied and is left out.</summary>
    internal static IReadOnlyList<Poe2EssencePrisons.Placed> Poe2PrisonsWith(IReadOnlyList<Poe2EssencePrisons.Placed> prisons, IReadOnlyList<Poe2Monster> imprisoned) =>
        [.. prisons.Where(p => imprisoned.Any(m => m.EssencePrison == p.Number)).Select(p => p with { Small = !Poe2EssencePrisons.SmallEnabled ? []
            : [.. imprisoned.Where(m => m.EssencePrison == p.Number && m.Rolled?.Rarity != MonsterRarity.Rare).Select(m => (m.Object.GridX, m.Object.GridY)).Distinct()] })];

    // Cells for a prison's monsters round it, one more than the small crystals as the rare one leaves its own: 14 to 30 cells away, 12 apart (the
    // nearest two recorded), on ground in a straight line from the big one.
    static List<(int X, int Y)> SmallCells(Poe2EssencePrisons.Placed prison, Func<int, int, bool> walkable, Random random)
    {
        var cells = new List<(int X, int Y)>();
        for (int n = 0; n < 300 && cells.Count <= Poe2EssencePrisons.SmallMost; n++)
        {
            double far = Poe2EssencePrisons.SmallNearest + random.NextDouble() * (Poe2EssencePrisons.SmallFarthest - Poe2EssencePrisons.SmallNearest), angle = random.NextDouble() * Math.Tau;
            double x = Math.Cos(angle) * far, y = Math.Sin(angle) * far;
            (int X, int Y) at = (prison.X + (int)Math.Round(x), prison.Y + (int)Math.Round(y));
            int steps = (int)far;
            if (cells.Any(c => Math.Pow(c.X - at.X, 2) + Math.Pow(c.Y - at.Y, 2) < 12 * 12)
                || !Enumerable.Range(1, steps).All(s => walkable(prison.X + (int)Math.Round(x * s / steps), prison.Y + (int)Math.Round(y * s / steps)))) continue;
            cells.Add(at);
        }
        return cells;
    }

    /// <summary>The prisons' monsters: one of the area's packs each with one rare monster (which pack: ours), kept back until it is broken.</summary>
    internal static IReadOnlyList<Poe2Monster> Poe2PrisonMonsters(IReadOnlyList<Poe2EssencePrisons.Placed> prisons, IReadOnlyList<Poe2MonsterPacks.Pack> packs,
        IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties, byte level, IReadOnlyList<Poe2Monsters.LevelStats> levels, Poe2MonsterRarity.Table mods,
        Func<int, int, bool> walkable, Random random, List<string> notes, IReadOnlyList<ushort>? varietyHashes = null)
    {
        var all = new List<Poe2Monster>();
        foreach (var prison in prisons)
        {
            bool small = Poe2EssencePrisons.SmallEnabled;
            var cells = small ? SmallCells(prison, walkable, random) : Enumerable.Range(-8, 17).SelectMany(x => Enumerable.Range(-8, 17).Select(y => (X: prison.X + x * 2, Y: prison.Y + y * 2)))
                .Where(c => Math.Max(Math.Abs(c.X - prison.X), Math.Abs(c.Y - prison.Y)) > 5 && walkable(c.X, c.Y))
                .OrderBy(c => Math.Pow(c.X - prison.X, 2) + Math.Pow(c.Y - prison.Y, 2)).ToList();
            var made = new List<Poe2Monster>();
            // A pack may have only members the server does not write: another one then.
            for (int tries = 0; tries < 20 && packs.Count > 0 && made.Count == 0; tries++)
                foreach (string member in Poe2MonsterPacks.Members(packs[random.Next(packs.Count)], random, Poe2MonsterPacks.Salt((prison.X, prison.Y), tries)))
                {
                    var at = cells.Count == 0 ? (prison.X, prison.Y) : cells[made.Count % cells.Count];
                    if (Poe2Monsters.InArea([new(member, null, null, at.Item1, at.Item2, 0)], varieties, level, levels, notes) is [{ Attack: not null } one, ..])
                        made.Add(one with { Dormant = true, EssencePrison = prison.Number,
                            VarietyHash = varietyHashes is { } hashes && one.Row < hashes.Count ? hashes[one.Row] : (ushort)0 });
                }
            // One monster to a small crystal (recorded: six and the rare one, which stands in the big one).
            if (small && made.Count > Math.Max(1, cells.Count)) made.RemoveRange(Math.Max(1, cells.Count), made.Count - Math.Max(1, cells.Count));
            if (made.Count == 0) notes.Add($"essence prison {prison.Number}: no pack for its monster");
            else all.AddRange(Poe2MonsterRarity.Apply(mods, made, _ => 0, [MonsterRarity.Rare], random)
                .Select(m => m.Rolled?.Rarity == MonsterRarity.Rare ? m with { EssenceMods = [.. prison.Essences.Select(e => e.Mod)] } : m));
        }
        return all;
    }
}
