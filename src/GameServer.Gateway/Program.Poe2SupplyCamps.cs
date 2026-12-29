using System.Collections.Concurrent;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// The camps of the Conquerors league (Poe2SupplyCamps), none with Game_POE2_SUPPLY_CAMPS=0 or in a world of another league.
partial class Program
{
    static readonly Lazy<Poe2SupplyCamps.Table> Poe2CampTable = new(() =>
    {
        var table = Poe2SupplyCamps.Load();
        Console.WriteLine($"[gateway] Game_POE2_SUPPLY_CAMPS: packs for {table.Areas.Count} areas" +
            (table.Areas.Count == 0 ? $" (no {Poe2SupplyCamps.DefaultPath}: scripts/re/poe2/supply_camps.py)" : ""));
        return table;
    });

    // Each area instance's camp chests, kept while the Gateway runs: their rarity is drawn once.
    static readonly ConcurrentDictionary<string, IReadOnlyList<ChestObjectPoe2>> Poe2PlacedCampChests = new();

    static IReadOnlyList<Poe2Monster> Poe2CampMonsters(string remote, string area, ServerLevelsPoe2.AreaData layout, IReadOnlyList<Poe2Monster> others,
        byte level, Random random)
    {
        if (!Poe2SupplyCamps.In(Poe2MapWorld.League) || layout.Camps.Count == 0) return [];
        var notes = new List<string>();
        var made = Poe2CampMonsters(area, layout, Poe2CampTable.Value, [.. others.Where(m => !m.Dormant).Select(m => (m.Object.GridX, m.Object.GridY))],
            Poe2Varieties.Value, level, Poe2MonsterLevels.Value, Poe2MonsterMods.Value, random, notes);
        foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {area}: camp {note}");
        return made;
    }

    /// <summary>The monsters of a level's camps, each with its camp's number.</summary>
    internal static IReadOnlyList<Poe2Monster> Poe2CampMonsters(string area, ServerLevelsPoe2.AreaData layout, Poe2SupplyCamps.Table table,
        IReadOnlyList<(int X, int Y)> taken, IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties, byte level, IReadOnlyList<Poe2Monsters.LevelStats> levels,
        Poe2MonsterRarity.Table mods, Random random, List<string> notes)
    {
        var all = new List<Poe2Monster>();
        if (layout.Walkable is not { } walkable) return all;
        for (int number = 0; number < layout.Camps.Count; number++)
        {
            var camp = layout.Camps[number];
            if (table.Of(area, camp.Spawner.Type) is not { } packs)
            {
                notes.Add($"{number} ({camp.Spawner.X}, {camp.Spawner.Y}): no packs for it");
                continue;
            }
            bool Known(string variety) => varieties.TryGetValue(variety, out var v) && MonsterObjectPoe2.CanSerialize(v.Components);
            foreach (string missing in (packs.Natives?.Additional ?? []).Select(a => a.Variety).Where(v => !Known(v)))
                notes.Add($"{number}: {missing} is in no monster-varieties file (monster_varieties.py)");
            var drawn = Poe2SupplyCamps.Draw(camp, packs, walkable, layout.Width, layout.Height, [.. taken, .. all.Select(m => (m.Object.GridX, m.Object.GridY))],
                v => varieties.GetValueOrDefault(v)?.Body.Size ?? 0, Known, random);
            var of = drawn.ToDictionary(m => (m.At.X, m.At.Y));
            var made = Poe2Monsters.InArea([.. drawn.Select(m => m.At)], varieties, level, levels, notes);
            Poe2SupplyCamps.Member Of(Poe2Monster m) => of[(m.Object.GridX, m.Object.GridY)];
            if (mods.Affixes.Count > 0 && made.Count > 0)
            {
                var rules = mods.RulesFor(area);
                bool[] upgrade = [packs.Guards?.Upgrade == true, packs.Natives?.Upgrade == true];
                // Rolled as any pack of the area, a rare for normal (ours); a pack with its rare is that.
                var rarities = (rules is null ? Poe2MonsterRarity.PackRarities(upgrade, random) : Poe2MonsterRarity.PackRarities(upgrade, rules, random, minimums: false))
                    .Select((r, side) => made.Any(m => Of(m) is { Rare: true } rare && rare.Pack == side) ? MonsterRarity.Rare
                        : r == MonsterRarity.Rare ? MonsterRarity.Normal : r).ToArray();
                made = Poe2MonsterRarity.Apply(mods, made, m => Of(m).Pack, rarities, random, rules, rareFirst: m => Of(m).Rare,
                    leads: m => (Of(m).Pack == 0 ? packs.Guards : packs.Natives)?.Leader?.Varieties.Contains(m.VarietyId) == true);
                made = [.. Poe2SupplyCamps.WithCampLife(made, packs, m => Of(m).Rare)];
            }
            notes.Add($"{number} ({camp.Spawner.X}, {camp.Spawner.Y}): {made.Count} monsters, " +
                      string.Join(", ", made.GroupBy(m => (Kind: m.VarietyId.Split('/')[^1], Rarity: m.Rolled?.Rarity ?? MonsterRarity.Normal)).Select(g => $"{g.Count()} {g.Key.Rarity} {g.Key.Kind}")));
            int own = number;
            all.AddRange(made.Select(m => m with { Camp = own }));
        }
        return all;
    }

    /// <summary>The chests of the instance's camps. A camp whose monsters could not be made has none: nothing would guard it.</summary>
    static IReadOnlyList<ChestObjectPoe2> Poe2InstanceCampChests(string instanceKey, ServerLevelsPoe2.AreaData layout, IReadOnlyList<Poe2Monster> monsters) =>
        !Poe2ChestsOn || !Poe2SupplyCamps.In(Poe2MapWorld.League) || layout.Camps.Count == 0 ? []
        : Poe2PlacedCampChests.GetOrAdd(instanceKey, _ => [.. Poe2CampChests(layout, monsters, Poe2ChestTable.Value, ServerRandom.Create())
            .Select(c => Poe2ChestRarity ? c with { SendRarity = true } : c)]);

    internal static IReadOnlyList<ChestObjectPoe2> Poe2CampChests(ServerLevelsPoe2.AreaData layout, IReadOnlyList<Poe2Monster> monsters, Poe2Chests.Table table, Random random) =>
        [.. layout.Camps.SelectMany((camp, number) => monsters.Any(m => m.Camp == number)
            ? new[] { Poe2SupplyCamps.ChestOf(camp, number, table, random), Poe2SupplyCamps.SmallChestOf(camp, number, table, random) } : []).OfType<ChestObjectPoe2>()];
}
