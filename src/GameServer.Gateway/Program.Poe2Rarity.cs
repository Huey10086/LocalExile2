using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

// Magic, rare and unique PoE2 monsters (PORTING-POE2.md, waves 49 and 58): each spread pack is rolled normal, magic or
// rare by the area's WorldAreas rules (Poe2MonsterRarity.AreaRules; the wave 49 percentages where the area has none)
// and its members get their mods; the area's bosses are unique. The capture's other monsters stay normal.
partial class Program
{
    static readonly Lazy<Poe2MonsterRarity.Table> Poe2MonsterMods = new(() => Poe2MonsterRarity.Load());

    /// <param name="rows">Each pack's MonsterPacks row (by pack index), or null: every pack can be magic or rare.</param>
    internal static IReadOnlyList<Poe2Monster> Poe2RarityMonsters(string remote, string area, IReadOnlyList<Poe2Monster> monsters,
        IReadOnlyDictionary<(int X, int Y), int> packCells, int packs, Random random,
        IReadOnlyList<Poe2MonsterPacks.Pack>? rows = null, Func<Poe2MonsterRarity.AreaRules?, Poe2MonsterRarity.AreaRules?>? adjust = null,
        Poe2MonsterRarity.Table? mods = null, IReadOnlySet<(int X, int Y)>? companions = null)
    {
        bool Companion(Poe2Monster m) => companions!.Contains((m.Object.GridX, m.Object.GridY));
        var table = mods ?? Poe2MonsterMods.Value;
        if (table.Affixes.Count == 0)
        {
            if (packs > 0)
                Console.WriteLine($"[gateway] {remote} {area}: no {Poe2MonsterRarity.DefaultPath} (scripts/re/poe2/monster_mods.py): every monster normal");
            return Kept([]);
        }
        // A waystone's magic and rare pack increases (wave 105) change the area's rules.
        var rules = adjust is null ? table.RulesFor(area) : adjust(table.RulesFor(area));
        if (packs == 0 && rules is not { Bosses.Count: > 0 }) return monsters;
        IReadOnlyList<Poe2Monster> Kept(IReadOnlyList<MonsterRarity> of) => companions is null ? monsters : Poe2MonsterRarity.Companions(monsters, PackOf, of, Companion);
        int? PackOf(Poe2Monster m) => packCells.TryGetValue((m.Object.GridX, m.Object.GridY), out int p) ? p : null;
        // A pack without a monster (none of its members found a spot or can be written) cannot take the area's magic or rare.
        var withMonsters = monsters.Select(PackOf).ToHashSet();
        var made = Enumerable.Range(0, packs).Select(p => withMonsters.Contains(p)).ToList();
        MonsterRarity[] rarities;
        if (rules is null)
            rarities = Poe2MonsterRarity.PackRarities(made, random);
        else
        {
            var upgrade = made.Select((m, p) => m && (rows is null || p >= rows.Count || rows[p].Upgrade)).ToList();
            rarities = Poe2MonsterRarity.PackRarities(upgrade, rules, random,
                withAdditional: rows is null ? null : [.. Enumerable.Range(0, packs).Select(p => p < rows.Count && rows[p].Additional is { Count: > 0 })]);
            Console.WriteLine($"[gateway] {remote} {area}: rarity rules: at least {rules.MagicPacks} magic packs and " +
                              $"{rules.RareMonsters} rares, per pack {rules.MagicChance / 100.0}% magic, {rules.RareChance / 100.0}% rare; " +
                              $"{rarities.Count(r => r == MonsterRarity.Magic)} magic, {rarities.Count(r => r == MonsterRarity.Rare)} rare of {packs} packs");
        }
        var result = Poe2MonsterRarity.Apply(table, Kept(rarities), PackOf, rarities, random, rules, rareFirst: companions is null ? null : Companion,
            leads: m => PackOf(m) is int p && p < rows?.Count && rows[p].Leader?.Varieties.Contains(m.VarietyId) == true);
        foreach (var m in result.Where(m => m.Rolled is not null))
            Console.WriteLine($"[gateway] {remote} {area}: {m.VarietyId.Split('/')[^1]} ({m.Object.GridX}, {m.Object.GridY}) " +
                              $"{Poe2MonsterRarity.Describe(table, m.Rolled!)} life {m.Object.Life}");
        return result;
    }

    /// <summary>The rares the level's rooms place by name (<see cref="Poe2NamedRares"/>): Areagne in the Witch Hut, Og the Mangler ...</summary>
    internal static IEnumerable<Poe2Monster> Poe2NamedRareMonsters(string remote, string area, IReadOnlyList<Poe2Bosses.RoomPoint> points, byte level, Random random,
        IReadOnlyDictionary<string, Poe2Monsters.Variety>? varieties = null)
    {
        foreach (var at in Poe2NamedRares.In(points))
        {
            var notes = new List<string>();
            var made = Poe2Monsters.InArea([at], varieties ?? Poe2Varieties.Value, level, Poe2MonsterLevels.Value, notes).FirstOrDefault();
            if (made is null && notes.Count == 0) notes.Add($"{at.Type} is in no monster-varieties file (monster_varieties.py)");
            foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {area}: named rare {note}");
            if (made is null) continue;
            yield return Poe2MonsterMods.Value.Affixes.Count == 0 ? made
                : Poe2MonsterRarity.With(made, Poe2MonsterRarity.Roll(Poe2MonsterMods.Value, made.VarietyId, made.Level, MonsterRarity.Rare, random));
        }
    }

    /// <summary>The monsters of the area's tests (<see cref="Poe2ArenaTests"/>), kept back until their wave.</summary>
    internal static IEnumerable<Poe2Monster> Poe2ArenaTestMonsters(string remote, string area, IReadOnlyList<Poe2Areas.PlacedObject> objects, byte level, Random random,
        IReadOnlyDictionary<string, Poe2Monsters.Variety>? varieties = null, IReadOnlyList<Poe2Monsters.LevelStats>? stats = null, Poe2MonsterRarity.Table? affixes = null)
    {
        affixes ??= Poe2MonsterMods.Value;
        foreach (var (at, test, wave) in Poe2ArenaTests.Spawns(area, objects))
        {
            var notes = new List<string>();
            var made = Poe2Monsters.InArea([at], varieties ?? Poe2Varieties.Value, level, stats ?? Poe2MonsterLevels.Value, notes).FirstOrDefault();
            if (made is null && notes.Count == 0) notes.Add($"{at.Type} is in no monster-varieties file (monster_varieties.py)");
            foreach (var note in notes) Console.WriteLine($"[gateway] {remote} {area}: arena test {note}");
            if (made is null) continue;
            if (test.Test.Waves[wave] is { Rare: true } or { Magic: true } && affixes.Affixes.Count > 0)
                made = Poe2MonsterRarity.With(made, Poe2MonsterRarity.Roll(affixes, made.VarietyId, made.Level,
                    test.Test.Waves[wave].Rare ? MonsterRarity.Rare : MonsterRarity.Magic, random));
            yield return made with { Dormant = true, ArenaWave = ((test.X, test.Y), wave) };
        }
    }
}
