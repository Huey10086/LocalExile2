using System.Text.Json;
using System.Text.Json.Nodes;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The gem table with something of a gem changed, for a test that plays the same case with and without it: "cut" takes stats and flags
/// out of the gems of certain effects, "other quality" gives those their other quality (Advanced Thaumaturgy's). A copy: the table everybody
/// uses stays as it is. </summary>
internal sealed class Poe2GemsChanged
{
    // Kept only while somebody has it, and made one after the other: there are hundreds of them in a run.
    private readonly Dictionary<string, WeakReference<Poe2Gems>> _tables = [];

    /// <param name="plain">The table as it is; its client tables are taken over.</param>
    /// <param name="path">The gems.json it was read from, with supports.json beside it.</param>
    public Poe2Gems With(Poe2Gems plain, string path, IReadOnlySet<string> cut, IReadOnlySet<string> effects, bool otherQuality)
    {
        string key = $"{path}|{string.Join(',', cut.Order())}|{string.Join(',', effects.Order())}|{otherQuality}";
        lock (_tables)
        {
            if (_tables.TryGetValue(key, out var kept) && kept.TryGetTarget(out var table)) return table;
            table = Make(plain, path, cut, effects, otherQuality);
            _tables[key] = new(table);
            return table;
        }
    }

    private static Poe2Gems Make(Poe2Gems plain, string path, IReadOnlySet<string> cut, IReadOnlySet<string> effects, bool otherQuality)
    {
        static string? Word(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.ToString() : null;
        void Take(JsonNode? n)
        {
            if (n is JsonObject o)
            {
                foreach (string stat in cut) o.Remove(stat);
                if (cut.Contains("attack_maximum_action_distance_+")) o.Remove("reach");      // a level's row has that stat by this name
                // The hits' own values (gems.py combat()) are written from these stats.
                if (o["hits"] is JsonArray hits)
                    foreach (var (stat, at) in new[] { ("projectile_base_number_of_targets_to_pierce", 3), ("always_pierce", 3), ("number_of_chains", 4), ("active_skill_hit_damage_stun_multiplier_+%_final", 5) })
                        if (cut.Contains(stat))
                            foreach (var hit in hits.OfType<JsonArray>()) if (hit.Count > at) hit[at] = 0;
                foreach (var (_, v) in o.ToList()) Take(v);
            }
            else if (n is JsonArray a)
                for (int i = a.Count - 1; i >= 0; i--)
                    if (Word(a[i]) is { } word && cut.Contains(word) || a[i] is JsonArray { Count: > 0 } pair && Word(pair[0]) is { } first && cut.Contains(first)) a.RemoveAt(i);
                    else Take(a[i]);
        }
        var folder = Directory.CreateTempSubdirectory("gemcase");
        try
        {
            foreach (string name in (string[])["gems.json", "supports.json"])
            {
                var all = JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, name)))!;
                foreach (var gem in all.AsObject().Select(p => p.Value).OfType<JsonArray>().SelectMany(a => a).OfType<JsonObject>())
                {
                    if (((gem["effect"] as JsonObject)?["id"] ?? gem["effect"])?.ToString() is not { } id || !effects.Contains(id)) continue;
                    Take(gem);
                    if (otherQuality && gem["altQuality"] is { } second) gem["quality"] = second.DeepClone();
                }
                File.WriteAllText(Path.Combine(folder.FullName, name), all.ToJsonString());
            }
            var made = Poe2Gems.Load(Path.Combine(folder.FullName, "gems.json"));
            made.ClientTables = plain.ClientTables;
            return made;
        }
        finally { folder.Delete(true); }
    }
}
