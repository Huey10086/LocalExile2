using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>
/// What PoE2's support gems do and which skills they can support (PORTING-POE2.md, wave 46 follow-up), from
/// data/poe2/supports.json (scripts/re/poe2/supports.py): per support gem its type expressions (GrantedEffects
/// AllowedActiveSkillTypes, AddedActiveSkillTypes, ExcludedActiveSkillTypes as ActiveSkillType Ids, "AND" / "OR" / "NOT"
/// postfix), SkillGems CraftingLevel and, per level, GEPL CostMultiplier and the stats (constant, per level, and the
/// implicit ones as 1); per skill gem its ActiveSkillTypes and MinionActiveSkillTypes. Keyed by the gem's BaseItemTypes
/// row, as gems.json is. <see cref="Protocol.Instance.SupportsPoe2"/> applies them.
/// </summary>
public sealed class Poe2Supports
{
    /// <param name="ReservationMultiplier">GEPL ReservationMultiplier in percent (Hulking Minions 130), 100 for most.</param>
    /// <param name="CooldownMs">GEPL Cooldown and StoredUses: what it gives a skill without one (Burst Nova 4 s, Breachlord's Amalgam 6 s
    /// and three uses); 0 for all but ten.</param>
    public sealed record SupportLevel(int Level, int CostMultiplier, IReadOnlyDictionary<string, int> Stats, int ReservationMultiplier = 100, int CooldownMs = 0, int Uses = 0);

    /// <param name="CraftingLevel">SkillGems CraftingLevel: the lowest Uncut Support Gem level that cuts it (Act 1's
    /// Level 1 cuts the 84 of level 1); 0 cannot be cut (lineage and other supports).</param>
    /// <param name="Lineage">SupportGems IsLineage (it sells for more).</param>
    public sealed record Support(int Row, string Name, string Effect, int CraftingLevel, int Tier,
        IReadOnlyList<string> Allowed, IReadOnlyList<string> Added, IReadOnlyList<string> Excluded,
        bool GemsOnly, bool IgnoreMinionTypes, IReadOnlyList<SupportLevel> Levels, bool Lineage = false)
    {
        /// <summary>The attribute it asks 5 points of: 1 strength, 2 dexterity, 3 intelligence, 0 none.</summary>
        public int Attribute { get; init; }

        /// <summary>SupportGems Family: a skill takes one support of each.</summary>
        public IReadOnlyList<string> Family { get; init; } = [];

        /// <summary>The weapon classes (WieldableClasses rows) of the skills it supports; empty for any.</summary>
        public IReadOnlyList<int> Weapons { get; init; } = [];

        /// <summary>A character can have one of it (Precision, Clarity ...).</summary>
        public bool OncePerCharacter { get; init; }

        /// <summary>Where a player gets one that no uncut gem becomes: "exchange" (CurrencyExchange has it), "expedition" (Expedition2Recipes
        /// gives it); empty: no table of the client names a source.</summary>
        public string Source { get; init; } = "";

        /// <summary>A player can have it.</summary>
        public bool Obtainable => CraftingLevel > 0 || Source != "";

        /// <summary>It counts for the Kalguuran limit (tag "runeforged").</summary>
        public bool Kalguuran { get; init; }

        /// <summary>The level's values: the highest level the table has up to it (the first one below the table).</summary>
        public SupportLevel? At(int level)
        {
            for (int i = Levels.Count - 1; i >= 0; i--) if (Levels[i].Level <= level) return Levels[i];
            return Levels.Count > 0 ? Levels[0] : null;
        }

        /// <summary>The highest level the table has (supports are level 1 on this build but three).</summary>
        public int MaxLevel => Levels.Count == 0 ? 1 : Levels[^1].Level;
    }

    public sealed record Skill(int Row, string Effect, IReadOnlyList<string> Types, IReadOnlyList<string> MinionTypes, bool CannotBeSupported)
    {
        /// <summary>The gem's further effects (GemEffects AdditionalGrantedEffects): the gem takes a support that one of them takes.</summary>
        public IReadOnlyList<Skill> More { get; init; } = [];

        /// <summary>The weapon classes it can be used with; null: not in the file, empty: any.</summary>
        public IReadOnlyList<int>? Weapons { get; init; }
    }

    public const string DefaultPath = "data/poe2/supports.json";

    readonly IReadOnlyDictionary<int, Support> _supports;
    readonly IReadOnlyDictionary<int, Skill> _skills;

    public Poe2Supports(IEnumerable<Support> supports, IEnumerable<Skill> skills)
    {
        _supports = supports.GroupBy(s => s.Row).ToDictionary(g => g.Key, g => g.First());
        _skills = skills.GroupBy(s => s.Row).ToDictionary(g => g.Key, g => g.First());
    }

    /// <summary>KalguuranSupportGemLimitPerLevel: from which level how many.</summary>
    public IReadOnlyList<(int Level, int Count)> KalguuranLimits { get; init; } = [];

    /// <summary>How many Kalguuran supports a character of this level can have; 1 where the table has no row (0x140535bfa).</summary>
    public int KalguuranLimit(int level) => KalguuranLimits.Where(l => l.Level <= level).Select(l => l.Count).DefaultIfEmpty(1).Last();

    public static readonly Poe2Supports Empty = new([], []);

    public int Count => _supports.Count;
    public IEnumerable<Support> Supports => _supports.Values;

    public Support? SupportOf(int row) => _supports.GetValueOrDefault(row);
    public Skill? SkillOf(int row) => _skills.GetValueOrDefault(row);

    /// <summary>The tables of <paramref name="path"/>, or <see cref="Empty"/> without the file.</summary>
    public static Poe2Supports Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var supports = doc.RootElement.GetProperty("supports").EnumerateArray().Select(s => new Support(
            s.GetProperty("row").GetInt32(), Str(s, "name"), Str(s, "effect"), Int(s, "craftingLevel"), Int(s, "tier"),
            Strings(s, "allowed"), Strings(s, "added"), Strings(s, "excluded"), Bool(s, "gemsOnly"), Bool(s, "ignoreMinionTypes"),
            [.. s.GetProperty("levels").EnumerateArray().Select(l => new SupportLevel(l[0].GetInt32(), l[1].GetInt32(),
                l[2].EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32()), l.GetArrayLength() > 3 ? l[3].GetInt32() : 100,
                l.GetArrayLength() > 5 ? l[4].GetInt32() : 0, l.GetArrayLength() > 5 ? l[5].GetInt32() : 0))], Bool(s, "lineage"))
            {
                Attribute = Int(s, "attribute"), Family = Strings(s, "family"), Weapons = Ints(s, "weapons") ?? [], OncePerCharacter = Bool(s, "oncePerCharacter"), Kalguuran = Bool(s, "kalguuran"), Source = Str(s, "source"),
            }).ToList();
        var skills = doc.RootElement.TryGetProperty("skills", out var list)
            ? list.EnumerateArray().Select(s => SkillOf(s, s.GetProperty("row").GetInt32())).ToList()
            : [];
        return new(supports, skills)
        {
            KalguuranLimits = doc.RootElement.TryGetProperty("kalguuranLimits", out var limits)
                ? [.. limits.EnumerateArray().Select(l => (l[0].GetInt32(), l[1].GetInt32())).OrderBy(l => l.Item1)] : [],
        };
    }

    static Skill SkillOf(JsonElement s, int row) => new(row, Str(s, "effect"), Strings(s, "types"), Strings(s, "minionTypes"), Bool(s, "cannotBeSupported"))
    {
        More = s.TryGetProperty("more", out var more) ? [.. more.EnumerateArray().Select(m => SkillOf(m, row))] : [],
        Weapons = Ints(s, "weapons"),
    };

    static IReadOnlyList<int>? Ints(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Select(x => x.GetInt32())] : null;

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
    static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    static IReadOnlyList<string> Strings(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Select(x => x.GetString() ?? "")] : [];
}
