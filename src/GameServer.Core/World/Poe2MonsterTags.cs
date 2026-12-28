using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>
/// The monster categories ("undead", "demon", "beast", "construct", "humanoid", "eldritch") each variety is tagged with, from
/// data/poe2/monster-tags.json (scripts/re/poe2/monster_tags.py). A variety can have several; the client shows one of them.
/// That "against Undead enemies" goes by the tags, not by the one shown, is inferred from the names of the client's
/// calculators (attacker_conditional_damage_stats_requires_tags); the test itself is not in the client.
/// </summary>
public sealed class Poe2MonsterTags(IReadOnlyDictionary<string, string[]> tags)
{
    public const string DefaultPath = "data/poe2/monster-tags.json";
    public const string Undead = "undead", Demon = "demon", Beast = "beast", Construct = "construct", Humanoid = "humanoid", Eldritch = "eldritch";

    private static readonly Lazy<Poe2MonsterTags> Default = new(() => Load());

    /// <summary>The server's own table; empty without the file.</summary>
    public static Poe2MonsterTags Shared => Default.Value;

    public int Count => tags.Count;
    public bool Has(string variety, string tag) => tags.TryGetValue(variety, out var own) && own.Contains(tag);

    public static Poe2MonsterTags Load(string path = DefaultPath) => new(File.Exists(path)
        ? new Dictionary<string, string[]>(JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(path)) ?? [], StringComparer.OrdinalIgnoreCase)
        : new Dictionary<string, string[]>());
}
