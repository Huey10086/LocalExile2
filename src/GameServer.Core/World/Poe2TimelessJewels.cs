using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>
/// What a timeless jewel (Heroic Tragedy, Undying Hate) makes of a passive in its radius, from data/poe2/timeless-jewels.json
/// (scripts/re/poe2/timeless_jewels.py) by the client's own rules (0x1422c8dc0, build 27491293). Client and server work it out
/// alike: the random numbers are TinyMT32's, seeded with the passive's graph id, a stat of the jewel and 12345.
/// </summary>
/// <remarks>
/// That stat is <c>local_unique_jewel_break_timeless_jewel_calculators</c>, not the seed the jewel's text shows
/// (local_unique_jewel_alternate_tree_seed, which this function never reads). The game's data give it the range 0 to 0, so two
/// jewels of one kind and conqueror conquer a passive alike here; what the official server puts there is in no file.
/// </remarks>
public sealed class Poe2TimelessJewels
{
    public const string DefaultPath = "data/poe2/timeless-jewels.json";

    /// <summary>The passive types of the tables.</summary>
    public const int Attribute = 1, Small = 2, Notable = 3, Keystone = 4;

    public sealed record Stat(string Id, int Min, int Max);
    public sealed record Version(string Name, bool Attributes, bool Small, (int Min, int Max) AttributeAdditions, (int Min, int Max) SmallAdditions, (int Min, int Max) NotableAdditions, int NotableWeight);
    public sealed record Skill(string Id, int Version, string Name, IReadOnlyList<int> Types, int Weight, int Conqueror, (int Min, int Max) Additions, (int Min, int Max) Revisions, IReadOnlyList<Stat> Stats);
    public sealed record Extra(string Jewel, string Stat, int Type, int Version);

    /// <summary>A conquered passive: the passive that stands in for it (null when it stays) and the stats that come in.</summary>
    public sealed record Conquest(Skill? Instead, IReadOnlyList<(string Id, int Value)> Stats);

    private readonly IReadOnlyList<Version> _versions;
    private readonly IReadOnlyList<Skill> _skills, _additions;
    private readonly IReadOnlyList<Extra> _extra;

    private Poe2TimelessJewels(IReadOnlyList<Version> versions, IReadOnlyList<Skill> skills, IReadOnlyList<Skill> additions, IReadOnlyList<Extra> extra) =>
        (_versions, _skills, _additions, _extra) = (versions, skills, additions, extra);

    public static readonly Poe2TimelessJewels Empty = new([], [], [], []);

    private static Poe2TimelessJewels? _current;
    private static readonly Lazy<Poe2TimelessJewels> Loaded = new(() => Load());

    /// <summary>The table the sessions use, read at its first use.</summary>
    public static Poe2TimelessJewels Current
    {
        get => Volatile.Read(ref _current) ?? Loaded.Value;
        set => Volatile.Write(ref _current, value);
    }

    public IReadOnlyList<Skill> Skills => _skills;

    public static Poe2TimelessJewels Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        static (int, int) Range(JsonElement e) => (e[0].GetInt32(), e[1].GetInt32());
        static Skill Of(JsonElement e, bool skill) => new(e.GetProperty("id").GetString()!, e.GetProperty("version").GetInt32(),
            skill ? e.GetProperty("name").GetString()! : "", [.. e.GetProperty("types").EnumerateArray().Select(t => t.GetInt32())],
            e.GetProperty("weight").GetInt32(), e.GetProperty("conqueror").GetInt32(),
            skill ? Range(e.GetProperty("additions")) : default, skill ? Range(e.GetProperty("revisions")) : default,
            [.. e.GetProperty("stats").EnumerateArray().Select(s => new Stat(s[0].GetString()!, s[1].GetInt32(), s[2].GetInt32()))]);
        return new(
            [.. root.GetProperty("versions").EnumerateArray().Select(v => new Version(v.GetProperty("name").GetString()!, v.GetProperty("attributes").GetBoolean(),
                v.GetProperty("small").GetBoolean(), Range(v.GetProperty("attributeAdditions")), Range(v.GetProperty("smallAdditions")),
                Range(v.GetProperty("notableAdditions")), v.GetProperty("notableWeight").GetInt32()))],
            [.. root.GetProperty("skills").EnumerateArray().Select(e => Of(e, true))],
            [.. root.GetProperty("additions").EnumerateArray().Select(e => Of(e, false))],
            [.. root.GetProperty("extra").EnumerateArray().Select(e => new Extra(e.GetProperty("jewel").GetString()!, e.GetProperty("stat").GetString()!,
                e.GetProperty("type").GetInt32(), e.GetProperty("version").GetInt32()))]);
    }

    /// <summary>What the jewel with these stats makes of the passive; null without a timeless jewel's version.</summary>
    /// <param name="node">The passive's graph id.</param>
    /// <param name="type">Its type: <see cref="Attribute"/>, <see cref="Small"/>, <see cref="Notable"/> or <see cref="Keystone"/>.</param>
    public Conquest? Conquer(ushort node, int type, IReadOnlyDictionary<string, int> jewel)
    {
        int version = jewel.GetValueOrDefault("local_unique_jewel_alternate_tree_version");
        if (version <= 0 || version >= _versions.Count) return null;
        int conqueror = (byte)jewel.GetValueOrDefault("local_unique_jewel_alternate_tree_keystone");
        int revision = (byte)jewel.GetValueOrDefault("local_unique_jewel_alternate_tree_internal_revision");
        var v = _versions[version];
        var random = new Poe2TinyMt(node, (ushort)jewel.GetValueOrDefault("local_unique_jewel_break_timeless_jewel_calculators"), 12345);
        bool replaced = type switch
        {
            Keystone => true,
            // The number is drawn whatever the weight is.
            Notable => random.Range(0, 100) < v.NotableWeight || v.NotableWeight >= 100,
            Attribute => v.Attributes,
            _ => v.Small,
        };
        var (least, most) = type switch { Keystone => (0, 0), Notable => v.NotableAdditions, Attribute => v.AttributeAdditions, _ => v.SmallAdditions };
        var stats = new List<(string, int)>();
        Skill? instead = null;
        bool Of(Skill s) => s.Version == version && (s.Conqueror == 0 || s.Conqueror == conqueror) && s.Weight != 0;
        int Rolled(Stat s) => s.Max > s.Min ? random.Range(s.Min, s.Max) : s.Min;
        if (replaced)
        {
            uint total = 0;
            foreach (var s in _skills.Where(s => Of(s) && revision >= s.Revisions.Min && revision <= s.Revisions.Max))
                foreach (int _ in s.Types.Where(t => t == type))
                    if (random.Below(total += (uint)s.Weight) < s.Weight) instead = s;
            if (instead is not null)
            {
                foreach (var s in instead.Stats) stats.Add((s.Id, Rolled(s)));
                (least, most) = (least + instead.Additions.Min, most + instead.Additions.Max);
            }
        }
        if (most > 0)
        {
            int count = most > least ? random.Range(least, most) : least;
            var pool = _additions.Where(Of).SelectMany(s => s.Types.Where(t => t == type).Select(_ => s)).ToList();
            uint total = (uint)pool.Sum(s => s.Weight);
            for (int i = 0; i < count && total > 0; i++)
            {
                int left = (int)random.Below(total), k = 0;
                while (k < pool.Count - 1 && pool[k].Weight <= left) left -= pool[k++].Weight;
                foreach (var s in pool[k].Stats) stats.Add((s.Id, Rolled(s)));
            }
        }
        foreach (var e in _extra)
            if (e.Version == version && e.Type == type && jewel.GetValueOrDefault(e.Jewel) is var more and not 0) stats.Add((e.Stat, more));
        return new(instead, stats);
    }
}
