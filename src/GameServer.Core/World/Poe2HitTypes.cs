using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>
/// The damage types and ailment stats of the monsters' hits, and the monster levels' poise and ailment thresholds
/// (PORTING-POE2.md, wave 92; data/poe2/monster-hit-types.json from scripts/re/poe2/monster_hit_types.py). Without the
/// file every hit is physical and the thresholds fall back to the monster's maximum life (wave 82's rule).
/// </summary>
public sealed class Poe2HitTypes
{
    public const string DefaultPath = "data/poe2/monster-hit-types.json";

    /// <summary>One effect's hit: its share of each damage type (percent, summing to 100) and its ailment stats.</summary>
    public sealed record Hit(string? Effect, IReadOnlyDictionary<Poe2DamageType, int> Types, IReadOnlyDictionary<string, int> Stats)
    {
        /// <summary>The skill is an attack: its critical hit chance is the variety's.</summary>
        public bool Attack { get; init; }

        /// <summary>The critical hit chance of a skill that is no attack (its SpellCritChance), 1/100 %; 0: it never scores one.</summary>
        public int Critical { get; init; }

        /// <summary>A dodge roll avoids it: the client's skill_can_be_avoided_by_dodge_roll (0x1427f9fc0), a strike, a projectile
        /// or a skill with base_skill_can_be_avoided_by_dodge_roll, without a stat that forbids it. False with data from
        /// before it had this.</summary>
        public bool Dodged { get; init; }

        public int Stat(string name) => Stats.TryGetValue(name, out int v) ? v : 0;

        public bool Has(string name) => Stats.TryGetValue(name, out int v) && v != 0;

        /// <summary>What the damage has gained as extra damage of a type, in percent of what it was before: 40 as fire makes 100 to 140, of
        /// which 40 are fire.</summary>
        public IReadOnlyList<(Poe2DamageType Type, int Percent)> Gained { get; init; } = [];

        /// <summary>The damage split by type (rounded; the physical share takes the rest, so the parts sum to the damage).</summary>
        public IReadOnlyList<(Poe2DamageType Type, int Amount)> Split(int damage)
        {
            if (Gained.Count == 0) return SplitOwn(damage);
            double whole = 100 + Gained.Sum(g => g.Percent);
            var extra = Gained.Select(g => (g.Type, Amount: (int)Math.Round(damage * g.Percent / whole, MidpointRounding.AwayFromZero))).ToList();
            return [.. SplitOwn(Math.Max(0, damage - extra.Sum(e => e.Amount))).Concat(extra).GroupBy(p => p.Item1).Select(g => (g.Key, g.Sum(p => p.Item2))).Where(p => p.Item2 > 0)];
        }

        private List<(Poe2DamageType, int)> SplitOwn(int damage)
        {
            var parts = new List<(Poe2DamageType, int)>();
            int given = 0;
            foreach (var (type, share) in Types.Where(t => t.Key != Poe2DamageType.Physical && t.Value > 0))
            {
                int amount = (int)Math.Round(damage * share / 100.0, MidpointRounding.AwayFromZero);
                amount = Math.Min(amount, damage - given);
                if (amount <= 0) continue;
                parts.Add((type, amount));
                given += amount;
            }
            if (damage - given > 0) parts.Insert(0, (Poe2DamageType.Physical, damage - given));
            return parts;
        }
    }

    /// <summary>A variety's hits: its melee attack, its ranged skill; its MonsterVarieties.PoiseThreshold (a percentage
    /// of the level's, 100 when not given).</summary>
    /// <param name="Mods">The ailment stats of the variety's own mods, in both hits already, for the hits of its other skills.</param>
    /// <param name="Critical">The critical hit chance of its attacks (MonsterVarieties.AttackCrit), 1/100 %.</param>
    public sealed record VarietyHits(Hit? Melee, Hit? Ranged, int PoisePercent = 100, IReadOnlyDictionary<string, int>? Mods = null, int Critical = 0);

    /// <summary>A plain physical hit.</summary>
    public static readonly Hit Physical = new(null, new Dictionary<Poe2DamageType, int> { [Poe2DamageType.Physical] = 100 },
        new Dictionary<string, int>());

    public static readonly Poe2HitTypes Empty = new([], new Dictionary<string, VarietyHits>());

    private static Poe2HitTypes? _shared;

    /// <summary>The file at <see cref="DefaultPath"/>, loaded once (empty without it).</summary>
    public static Poe2HitTypes Shared => _shared ??= Load();

    private readonly (int Poise, int Ailment)[] _levels;
    private readonly IReadOnlyDictionary<string, VarietyHits> _varieties;
    private readonly IReadOnlyDictionary<string, Hit> _effects;

    public Poe2HitTypes((int Poise, int Ailment)[] levels, IReadOnlyDictionary<string, VarietyHits> varieties,
        IReadOnlyDictionary<string, Hit>? effects = null)
    {
        _levels = levels;
        _varieties = varieties;
        _effects = effects ?? new Dictionary<string, Hit>();
    }

    /// <summary>DefaultMonsterStats PoiseThreshold at the level, or 0 when unknown.</summary>
    public int PoiseThreshold(int level) => level >= 1 && level <= _levels.Length ? _levels[level - 1].Poise : 0;

    /// <summary>DefaultMonsterStats AilmentThreshold at the level, or 0 when unknown.</summary>
    public int AilmentThreshold(int level) => level >= 1 && level <= _levels.Length ? _levels[level - 1].Ailment : 0;

    public VarietyHits? Of(string varietyId) => _varieties.GetValueOrDefault(varietyId);

    /// <summary>Whether the data says what a dodge roll avoids: some hit always is. Without it a roll avoids nothing.</summary>
    public bool KnowsDodged => _effects.Values.Any(h => h.Dodged) || _varieties.Values.Any(v => v.Melee?.Dodged == true || v.Ranged?.Dodged == true);

    /// <summary>Whether the data has the hit of a skill (GrantedEffects Id); it has none of a skill that deals no hit.</summary>
    public bool Knows(string? effect) => effect is not null && _effects.ContainsKey(effect);

    /// <summary>The hit of one of a variety's skills (<paramref name="effect"/>, a GrantedEffects Id) with the variety's own
    /// mods; without a skill the data knows, that of its melee attack or ranged skill; <see cref="Physical"/> when the data
    /// has none.</summary>
    public Hit HitOf(string varietyId, bool ranged, string? effect = null)
    {
        var v = Of(varietyId);
        if (effect is null || !_effects.TryGetValue(effect, out var own))
            return (ranged ? v?.Ranged ?? v?.Melee : v?.Melee ?? v?.Ranged) ?? Physical;
        if (v?.Mods is not { Count: > 0 } mods) return own;
        var stats = new Dictionary<string, int>(mods);
        foreach (var (id, value) in own.Stats) stats[id] = value;
        return own with { Stats = stats };
    }

    /// <summary>The base critical hit chance (1/100 %) of one of a variety's hits, chosen as by <see cref="HitOf"/>: an attack's is
    /// the variety's, any other skill's its own. 0 for a skill the data does not know, and with data from before it had the chances.</summary>
    public int CriticalChance(string varietyId, bool ranged, string? effect = null)
    {
        if (effect is not null && !_effects.ContainsKey(effect)) return 0;
        var hit = HitOf(varietyId, ranged, effect);
        return hit.Attack ? Of(varietyId)?.Critical ?? 0 : hit.Critical;
    }

    public static Poe2HitTypes Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        var levels = new List<(int, int)>();
        if (root.TryGetProperty("levels", out var ls))
            foreach (var l in ls.EnumerateArray())
                levels.Add((Int(l, "poise"), Int(l, "ailment")));
        var varieties = new Dictionary<string, VarietyHits>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("varieties", out var vs))
            foreach (var v in vs.EnumerateObject())
                varieties[v.Name] = new(HitFrom(v.Value, "melee"), HitFrom(v.Value, "ranged"),
                    v.Value.TryGetProperty("poise", out var p) && p.GetInt32() > 0 ? p.GetInt32() : 100, StatsFrom(v.Value, "mods"), Int(v.Value, "critical"));
        var effects = new Dictionary<string, Hit>(StringComparer.Ordinal);
        if (root.TryGetProperty("effects", out var es))
            foreach (var e in es.EnumerateObject())
                if (HitFrom(es, e.Name) is { } hit) effects[e.Name] = hit with { Effect = e.Name };
        return new([.. levels], varieties, effects);
    }

    private static Dictionary<string, int> StatsFrom(JsonElement e, string name)
    {
        var stats = new Dictionary<string, int>();
        if (e.TryGetProperty(name, out var ss))
            foreach (var s in ss.EnumerateObject())
                if (s.Value.ValueKind == JsonValueKind.Number) stats[s.Name] = s.Value.GetInt32();
        return stats;
    }

    private static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

    private static Hit? HitFrom(JsonElement v, string kind)
    {
        if (!v.TryGetProperty(kind, out var h)) return null;
        var types = new Dictionary<Poe2DamageType, int>();
        if (h.TryGetProperty("types", out var ts))
            foreach (var t in ts.EnumerateObject())
                if (TypeOf(t.Name) is { } type) types[type] = t.Value.GetInt32();
        if (types.Count == 0) types[Poe2DamageType.Physical] = 100;
        return new(h.TryGetProperty("effect", out var e) ? e.GetString() : null, types, StatsFrom(h, "stats"))
            { Attack = h.TryGetProperty("attack", out var a) && a.ValueKind == JsonValueKind.True, Critical = Int(h, "critical"),
              Dodged = h.TryGetProperty("dodge", out var r) && r.ValueKind == JsonValueKind.True };
    }

    public static Poe2DamageType? TypeOf(string name) => name switch
    {
        "physical" => Poe2DamageType.Physical,
        "fire" => Poe2DamageType.Fire,
        "cold" => Poe2DamageType.Cold,
        "lightning" => Poe2DamageType.Lightning,
        "chaos" => Poe2DamageType.Chaos,
        _ => null,
    };
}
