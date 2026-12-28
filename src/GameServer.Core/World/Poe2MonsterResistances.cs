using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The resistances the PoE2 monsters have of their own (data/poe2/monster-resistances.json,
/// scripts/re/poe2/monster_resistances.py): the MonsterResistances rows of a variety's MonsterTypes row.
/// <para>A row has four pairs of lists for each element, values and the levels they stand at. Inferred, both: the pairs are the
/// rarities normal, magic, rare and unique (by Path of Building's names, and only the fourth changes with the level), and between two
/// levels the value goes in a line (15, 15, 20, 45 at 0, 45, 64, 76: in steps the second would say nothing). The client only loads
/// the table. It has no column for a difficulty.</para>
/// </summary>
public sealed class Poe2MonsterResistances
{
    /// <summary>One MonsterResistances row: [fire, cold, lightning, chaos][rarity] → [level, value], by level.</summary>
    public sealed record Row(int[][][][] Values)
    {
        /// <summary>Its value (percent) for a rarity at a level, to the nearest whole point.</summary>
        public int At(int element, MonsterRarity rarity, int level)
        {
            var points = Values[element][(int)rarity];
            int next = Array.FindIndex(points, p => p[0] > level);
            if (next < 0) return points[^1][1];
            if (next == 0) return points[0][1];
            var (from, to) = (points[next - 1], points[next]);
            return (int)Math.Round(from[1] + (to[1] - from[1]) * (level - from[0]) / (double)(to[0] - from[0]), MidpointRounding.AwayFromZero);
        }
    }

    sealed record Table(Dictionary<string, int[][][][]>? Rows, Dictionary<string, string[]>? Monsters);

    public const string DefaultPath = "data/poe2/monster-resistances.json";

    /// <summary>Monsters resist by their type (default on; env <c>Game_POE2_MONSTER_BASE_RESISTANCES=0</c>: only by their modifiers and
    /// auras, as before).</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_BASE_RESISTANCES") != "0";

    readonly Dictionary<string, Row[]> _byId;

    Poe2MonsterResistances(Dictionary<string, Row[]> byId) => _byId = byId;

    public int Count => _byId.Count;

    public Row[]? Find(string varietyId) => _byId.GetValueOrDefault(varietyId);

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The table, or an empty one without the file.</summary>
    public static Poe2MonsterResistances Load(string path = DefaultPath) =>
        File.Exists(path) ? Parse(File.ReadAllText(path)) : new(new(StringComparer.OrdinalIgnoreCase));

    public static Poe2MonsterResistances Parse(string json)
    {
        var table = JsonSerializer.Deserialize<Table>(json, JsonOptions);
        var rows = (table?.Rows ?? []).ToDictionary(r => r.Key, r => new Row(r.Value));
        var byId = new Dictionary<string, Row[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, names) in table?.Monsters ?? []) byId[id] = [.. names.Select(n => rows[n])];
        return new(byId);
    }

    /// <summary>The varieties with their rows attached (<see cref="Poe2Monsters.Variety.ResistanceRows"/>); unchanged while
    /// <see cref="Enabled"/> is off or the table is empty.</summary>
    public IReadOnlyDictionary<string, Poe2Monsters.Variety> Attach(IReadOnlyDictionary<string, Poe2Monsters.Variety> varieties)
    {
        if (!Enabled || Count == 0) return varieties;
        var result = new Dictionary<string, Poe2Monsters.Variety>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, v) in varieties) result[id] = Find(id) is { } own ? v with { ResistanceRows = own } : v;
        return result;
    }
}
