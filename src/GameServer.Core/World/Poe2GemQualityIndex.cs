using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>Default gem quality from local client tables. Do not mix alternate quality
/// or effect rows from another build with the active gem's primary effect.</summary>
internal sealed class Poe2GemQualityIndex
{
    internal sealed record Entry(string Effect, int[] Sets, (string Stat, int Permille)[] Bonuses);
    private readonly Dictionary<int, Entry> _rows = [];

    public Poe2GemQualityIndex(Poe2ClientTables tables)
    {
        if (!tables.Counts.ContainsKey("GrantedEffectQualityStats") || !tables.Counts.ContainsKey("Stats")
            || !tables.Counts.ContainsKey("GrantedEffects")) return;

        static Dictionary<int, string> Ids(JsonDocument doc) => doc.RootElement.EnumerateArray()
            .ToDictionary(r => r.GetProperty("_row").GetInt32(), r => r.GetProperty("Id").GetString()!);
        static int[] Values(JsonElement row, string name) =>
            [.. row.GetProperty(name).EnumerateArray().Select(v => v.GetInt32())];

        using var stats = tables.Read("Stats");
        using var effects = tables.Read("GrantedEffects");
        using var quality = tables.Read("GrantedEffectQualityStats");
        var names = Ids(stats);
        var ids = Ids(effects);
        var seen = new HashSet<int>();
        foreach (var row in quality.RootElement.EnumerateArray())
        {
            if (!row.GetProperty("GrantedEffect").TryGetInt32(out int effect)
                || !ids.TryGetValue(effect, out var id)) continue;
            if (!seen.Add(effect)) { _rows.Remove(effect); continue; }
            if (row.GetProperty("AddTypes").GetArrayLength() != 0 || row.GetProperty("AddMinionTypes").GetArrayLength() != 0) continue;
            var keys = Values(row, "Stats");
            var values = Values(row, "StatsValuesPermille");
            if (keys.Length == 0 || keys.Length != values.Length || !keys.All(names.ContainsKey)) continue;
            _rows[effect] = new(id, Values(row, "ApplyToStatSets"),
                [.. keys.Select((key, i) => (names[key], values[i]))]);
        }
    }

    internal Entry? Find(Poe2Gems.Effect effect) =>
        _rows.TryGetValue(effect.Row, out var entry) && entry.Effect == effect.Id ? entry : null;
}
