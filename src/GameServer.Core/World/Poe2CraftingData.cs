using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// What PoE2's crafting items need beyond the mod table (PORTING-POE2.md, wave 72), from data/poe2/crafting.json
/// (scripts/re/poe2/crafting.py): the Greater / Perfect orbs' minimum modifier level (TieredCurrency), the essences'
/// guaranteed mods per item class (Essences, EssenceMods, EssenceTargetItemCategories) and the runes' and soul cores'
/// target classes and stats (SoulCores, SoulCoreStats).
/// </summary>
public sealed class Poe2CraftingData
{
    public const string DefaultPath = "data/poe2/crafting.json";

    /// <summary>An EssenceMods row: the ItemClasses Ids it applies to, the guaranteed Mods Id (null: one of
    /// <paramref name="Outcomes"/>, the one the base can have) and its text (a special effect when there is no mod).
    /// <paramref name="Weights"/> are OutcomeModWeights, the outcomes' weights when the row has them (Perfect Essence of
    /// the Infinite 50 / 50 / 50); null or empty: the base decides.</summary>
    public sealed record EssenceMod(IReadOnlyList<string> Classes, string? Mod, IReadOnlyList<string> Outcomes, string Text,
        IReadOnlyList<int>? Weights = null)
    {
        /// <summary>A row with a text of its own does something its mod alone does not: on build 27491293 two of the 180
        /// rows, "Allocates a random Notable Passive Skill" (body armours; its mod's value is the passive, 0 in the data) and
        /// "Mark of the Abyssal Lord" (all equipment; a mark that desecrating turns into a desecrated modifier). Such an
        /// essence is refused but for what <see cref="Poe2Crafting"/> does itself.</summary>
        public bool Special => Text.Length > 0;
    }

    /// <summary>An AbyssBenchTicketTypes row (a desecration bone): its BaseItemTypes Id, the ItemClasses Ids it
    /// desecrates, the highest item level it takes (0: any; the Gnawed bones 64) and the lowest level of the desecrated
    /// mod it reveals (the Ancient bones 40). <paramref name="LichOmens"/> is the unnamed bool _7, set on the Preserved
    /// and Ancient Jawbones and Collarbones only: the weapons and jewellery the lich omens (Sovereign, Liege,
    /// Blackblooded: "your next Weapon or Jewellery Desecration") name; our reading of the column.</summary>
    public sealed record AbyssBone(string Id, IReadOnlyList<string> Classes, int MaximumItemLevel, int MinimumModLevel, bool LichOmens = false,
        int CertainExclusive = 0, double ExclusiveChance = 0, string? Tag = null);

    /// <summary>A LiquidEmotionOutcomes row: the distilled emotion's BaseItemTypes Id, whether it is for Time-Lost
    /// (radius) jewels, and per jewel kind ("Ruby", "Emerald", "Sapphire", "Diamond") its prefix and suffix Mods Ids
    /// (either may be null). <paramref name="Fractures"/>: the mod comes fractured (Potent Liquid Contempt).</summary>
    public sealed record LiquidEmotion(string Id, bool Radius, IReadOnlyDictionary<string, (string? Prefix, string? Suffix)> Mods, bool Fractures = false);

    /// <summary>An essence: its BaseItemTypes Id, Perfect, whether it removes a mod first (a rare item: the Perfect and
    /// Corrupted essences, the alloys) or upgrades a magic item to rare, its mods by class, and whether the mod comes fractured (Breach).</summary>
    public sealed record Essence(string Id, bool Perfect, bool Removes, IReadOnlyList<EssenceMod> Mods, bool Fractures = false);

    /// <summary>A SoulCoreStats row: its category's Id and target ItemClasses Ids, and the stats it grants.
    /// <paramref name="Group"/> is the category's unnamed _3: <see cref="MartialGroup"/> on the three categories named for
    /// martial weapons, <see cref="ArmourGroup"/> on Armour, <see cref="NoGroup"/> on every other one. The group counts beside
    /// the classes: "Martial Or Caster Weapon" lists wand, staff and sceptre only. Null (an older file): by the Id.</summary>
    public sealed record SoulCoreStat(string Category, IReadOnlyList<string> Classes, IReadOnlyList<(string Id, int Value)> Stats, int? Group = null)
    {
        public const int MartialGroup = 0, ArmourGroup = 5, NoGroup = 8;

        public int ItemGroup => Group ?? Category switch
        {
            "Martial Weapon" or "Martial Or Caster Weapon" or "Martial Weapon Wand or Staff" => MartialGroup,
            "Armour" => ArmourGroup,
            _ => NoGroup,
        };
    }

    /// <summary>A SoulCores row (rune, soul core, idol ...): its BaseItemTypes Id, SoulCoreTypes Id, required level and
    /// whether a unique item / jewellery / a corrupted or sanctified item may hold it. <paramref name="Bound"/>
    /// (IsSocketBound): nothing replaces it once it is in a socket.</summary>
    public sealed record SoulCore(string Id, string Type, int Level, bool Unique, bool Jewellery, IReadOnlyList<SoulCoreStat> Stats,
        bool Corrupted = true, bool Bound = false)
    {
        /// <summary>The uniques an Aldur's Legacy rune is of (base Id, name word): it does not go into them.</summary>
        public IReadOnlyList<(string Base, uint Word)> LegacyOf { get; init; } = [];

        /// <summary>Whether it can be tattooed onto a Martial Artist (CanSocketInMartialArtistSlots).</summary>
        public bool Tattoo { get; init; }

        /// <summary>The next tier's BaseItemTypes Id (TierHigher), which a Masterwork Rune makes of it.</summary>
        public string? Higher { get; init; }

        /// <summary>How many of it a character can have, null for any number.</summary>
        public AugmentLimit? Limit { get; init; }
    }

    /// <summary>A SoulCoreLimits row: its Id, its number, and whether every augment of the row counts (one Ancient Augment, one
    /// Aldur's Legacy) or only those of the same type (the row's +0x14, 0x14213db30).</summary>
    public sealed record AugmentLimit(string Id, int Count, bool Shared);

    /// <summary>An AlternateQualityTypes row: the catalyst's BaseItemTypes Id, the quality type's HASH16 (saved) and row (sent),
    /// the tag of the modifiers its quality raises (ModEffectStats) and the ItemClasses Ids it is for.</summary>
    public sealed record Catalyst(string Id, ushort Hash, byte Row, string Tag, IReadOnlyList<string> Classes)
    {
        public QualityKind Kind => new(Hash, Row, Tag);
    }

    public static readonly Poe2CraftingData Empty = new(new Dictionary<string, int>(), [], []);

    readonly Dictionary<string, Essence> _essences;
    readonly Dictionary<string, SoulCore> _cores;

    public Poe2CraftingData(IReadOnlyDictionary<string, int> tiered, IEnumerable<Essence> essences, IEnumerable<SoulCore> cores)
    {
        Tiered = tiered;
        _essences = essences.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        _cores = cores.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A Greater / Perfect orb's minimum modifier level, by its BaseItemTypes Id.</summary>
    public IReadOnlyDictionary<string, int> Tiered { get; }

    public int MinimumModLevel(string currency) => Tiered.GetValueOrDefault(currency);

    public Essence? EssenceOf(string id) => _essences.GetValueOrDefault(id);

    public SoulCore? SoulCoreOf(string id) => _cores.GetValueOrDefault(id);

    public IReadOnlyCollection<SoulCore> SoulCores => _cores.Values;

    public IReadOnlyCollection<Essence> Essences => _essences.Values;

    public int EssenceCount => _essences.Count;

    /// <summary>Chanceableitemclasses: the ItemClasses Ids an Orb of Chance may be used on; empty in an older file (the
    /// rule then falls back to equipment).</summary>
    public IReadOnlySet<string> Chanceable { get; init; } = new HashSet<string>();

    /// <summary>The stats of modifiers no multiplier changes (Stats.IsScalable false).</summary>
    public IReadOnlySet<string> Unscalable { get; init; } = new HashSet<string>();

    /// <summary>Expedition2ElementalModConversions: the HASH16 of the same modifier of fire, cold, lightning and chaos (0: none), and whether it
    /// is a resistance's row, which the runes of Aldur leave alone.</summary>
    public IReadOnlyList<(IReadOnlyList<ushort> Mods, bool Resistance)> Conversions { get; init; } = [];

    /// <summary>The ItemClasses Ids whose items can be corrupted (CanBeCorrupted).</summary>
    public IReadOnlySet<string> Corruptible { get; init; } = new HashSet<string>();

    /// <summary>The Vaal Siphoner's Incubators row: its HASH32, its number in per cent of the kills (IncubatorBaseRequiredKillsPerLevel, from
    /// level 1), how far below its level a monster may be, and the highest level a monster needs (GameConstants EndgameStartLevel).</summary>
    public sealed record SiphonerTable(ushort Hash, int Percent, int MonsterLevelOffset, int HighestMonsterLevel, IReadOnlyList<int> Kills);

    /// <summary>The Vaal Siphoner's numbers; null in an older file (the siphoner is then refused).</summary>
    public SiphonerTable? Siphoner { get; init; }

    /// <summary>The BaseItemTypes Ids of the tablets (ItemClasses TowerAugmentation).</summary>
    public IReadOnlyList<string> Tablets { get; init; } = [];

    /// <summary>Incursion2MutatedUniqueModsClient OriginalMods (HASH16): a unique with one of them is a Vaal Unique.</summary>
    public IReadOnlySet<ushort> VaalUniqueMods { get; init; } = new HashSet<ushort>();

    /// <summary>The desecration bones (AbyssBenchTicketTypes) by BaseItemTypes Id.</summary>
    public IReadOnlyDictionary<string, AbyssBone> AbyssBones { get; init; } = new Dictionary<string, AbyssBone>();

    /// <summary>The distilled emotions (LiquidEmotionOutcomes) by BaseItemTypes Id.</summary>
    public IReadOnlyDictionary<string, LiquidEmotion> LiquidEmotions { get; init; } = new Dictionary<string, LiquidEmotion>();

    /// <summary>A ConquerorsCurrencyTypes row (1.0): a Forgemark, Bloodmark or Upgrading Forgemark currency of the league's
    /// Reforging Bench. <paramref name="Classes"/> are the ItemClasses Ids it marks, <paramref name="MaximumItemLevel"/> the
    /// highest item level (0: any), <paramref name="MinimumModLevel"/> the lowest level of the modifier it becomes and the
    /// lowest item level it takes, <paramref name="Hash"/> the number the marked item keeps (reforged_currency_hash),
    /// <paramref name="Tag"/> the tag of a Bloodmark's modifiers, <paramref name="Bloodmark"/>: one per item,
    /// <paramref name="SuffixOnly"/>: only in place of a suffix, <paramref name="Upgrades"/>: the modifier gains one tier
    /// instead of being replaced.</summary>
    public sealed record Forgemark(string Id, IReadOnlyList<string> Classes, int MaximumItemLevel, int MinimumModLevel, int Hash,
        string? Tag, bool Bloodmark, bool SuffixOnly, bool Upgrades);

    /// <summary>The league Reforging Bench's currencies by BaseItemTypes Id.</summary>
    public IReadOnlyDictionary<string, Forgemark> Forgemarks { get; init; } = new Dictionary<string, Forgemark>();

    /// <summary>ThreeToOneRecipes: what three items of a BaseItemTypes Id become at the Forgemaster's Bench (null: a random
    /// item of the same kind).</summary>
    public IReadOnlyDictionary<string, string?> ThreeToOne { get; init; } = new Dictionary<string, string?>();

    /// <summary>The gold the Gem Reshaping window takes for an uncut gem, by its BaseItemTypes Id (GoldBaseTypePrices).</summary>
    public IReadOnlyDictionary<string, int> UncutGold { get; init; } = new Dictionary<string, int>();

    /// <summary>Instilling (BlightCraftingRecipes): the Distilled Emotions, the passive skill (graph id) three of them give in their
    /// order, the modifiers an item holds it in, one after another, the essence's modifier of the same kind, and the uniques that can
    /// be instilled besides amulets (Words HASH32).</summary>
    public sealed record InstillingTable(IReadOnlyList<string> Emotions, IReadOnlyDictionary<(int, int, int), ushort> Recipes, IReadOnlyList<ushort> Mods,
        ushort EssenceMod, IReadOnlyList<uint> Uniques);

    public InstillingTable? Instilling { get; init; }

    /// <summary>A recipe of the Verisium Anvil (Expedition2VerisiumCrafts): the base and the unique's name (Words HASH32, 0: none) it
    /// takes, the new base (and unique), what happens to the implicits, the league quest flags it wants and the materials.</summary>
    public sealed record Runeforging(string Base, uint Unique, string NewBase, uint NewUnique, int Kind, IReadOnlyList<int> Flags,
        IReadOnlyList<(string Id, int Count)> Materials);

    public IReadOnlyList<Runeforging> Runeforgings { get; init; } = [];

    /// <summary>The catalysts (AlternateQualityTypes).</summary>
    public IReadOnlyList<Catalyst> Catalysts { get; init; } = [];

    /// <summary>Per tag of a catalyst's quality the HASH16 of the implicit and unique modifiers that have it.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<ushort>> QualityTags { get; init; } = new Dictionary<string, IReadOnlySet<ushort>>();

    /// <summary>CurrencyItems.FullStack_BaseItemType: how many of a shard become which item (BaseItemTypes Ids).</summary>
    public IReadOnlyDictionary<string, (int Count, string Item)> Shards { get; init; } = new Dictionary<string, (int, string)>();

    public Catalyst? CatalystOf(string id) => Catalysts.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    public Catalyst? CatalystByHash(ushort hash) => Catalysts.FirstOrDefault(c => c.Hash == hash);

    static readonly Lazy<Poe2CraftingData> _shared = new(() => Load());

    /// <summary>The data from <see cref="DefaultPath"/>, read once (empty without the file).</summary>
    public static Poe2CraftingData Shared => _shared.Value;

    public static Poe2CraftingData Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        var tiered = root.GetProperty("tiered").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32(), StringComparer.OrdinalIgnoreCase);
        static bool Flag(JsonElement e, string name, bool missing = false) => e.TryGetProperty(name, out var v) ? v.GetBoolean() : missing;
        static List<string> Strings(JsonElement e) => [.. e.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.String).Select(s => s.GetString()!)];
        var essences = root.GetProperty("essences").EnumerateArray().Where(e => e.GetProperty("id").ValueKind == JsonValueKind.String)
            .Select(e => new Essence(e.GetProperty("id").GetString()!, e.GetProperty("perfect").GetBoolean(), e.GetProperty("removes").GetBoolean(),
                [.. e.GetProperty("mods").EnumerateArray().Select(m => new EssenceMod(Strings(m.GetProperty("classes")),
                    m.GetProperty("mod").ValueKind == JsonValueKind.String ? m.GetProperty("mod").GetString() : null,
                    Strings(m.GetProperty("outcomes")), m.GetProperty("text").GetString() ?? "",
                    m.TryGetProperty("weights", out var w) ? [.. w.EnumerateArray().Select(x => x.GetInt32())] : null))], Flag(e, "fractures"))).ToList();
        var cores = root.GetProperty("soulCores").EnumerateArray().Where(c => c.GetProperty("id").ValueKind == JsonValueKind.String)
            .Select(c => new SoulCore(c.GetProperty("id").GetString()!, c.GetProperty("type").GetString() ?? "", c.GetProperty("level").GetInt32(),
                c.GetProperty("unique").GetBoolean(), c.GetProperty("jewellery").GetBoolean(),
                [.. c.GetProperty("stats").EnumerateArray().Select(s => new SoulCoreStat(s.GetProperty("category").GetString() ?? "",
                    Strings(s.GetProperty("classes")), [.. s.GetProperty("stats").EnumerateArray().Select(v => (v[0].GetString()!, v[1].GetInt32()))],
                    s.TryGetProperty("group", out var g) ? g.GetInt32() : null))],
                Flag(c, "corrupted", missing: true), Flag(c, "bound"))
            { Tattoo = Flag(c, "tattoo"), Higher = c.TryGetProperty("higher", out var higher) ? higher.GetString() : null, LegacyOf = !c.TryGetProperty("legacyOf", out var of) ? [] : [.. of.EnumerateArray().Select(u => (u[0].GetString()!, u[1].GetUInt32()))],
                Limit = c.TryGetProperty("limit", out var lim) ? new(lim[0].GetString()!, lim[1].GetInt32(), lim[2].GetBoolean()) : null }).ToList();
        static string? Str(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : null;
        var chanceable = root.TryGetProperty("chanceable", out var ch) ? Strings(ch).ToHashSet(StringComparer.Ordinal) : [];
        var bones = !root.TryGetProperty("abyssBones", out var ab) ? [] : ab.EnumerateArray().Where(b => Str(b.GetProperty("id")) is not null)
            .Select(b => new AbyssBone(b.GetProperty("id").GetString()!, Strings(b.GetProperty("classes")), b.GetProperty("maxItemLevel").GetInt32(),
                b.GetProperty("minModLevel").GetInt32(), b.TryGetProperty("_7", out var l) && l.ValueKind == JsonValueKind.True,
                b.TryGetProperty("_3", out var certain) ? certain.GetInt32() : 0, b.TryGetProperty("_6", out var chance) ? chance.GetDouble() : 0,
                b.TryGetProperty("tag", out var tag) ? Str(tag) : null))
            .ToDictionary(b => b.Id, StringComparer.OrdinalIgnoreCase);
        var emotions = !root.TryGetProperty("liquidEmotions", out var le) ? [] : le.EnumerateArray().Where(x => Str(x.GetProperty("id")) is not null)
            .Select(x => new LiquidEmotion(x.GetProperty("id").GetString()!, x.GetProperty("radius").GetBoolean(),
                x.GetProperty("mods").EnumerateObject().ToDictionary(p => p.Name, p => (Str(p.Value[0]), Str(p.Value[1]))), Flag(x, "fractures")))
            .ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        var three = !root.TryGetProperty("threeToOne", out var tt) ? [] : tt.EnumerateArray().Where(r => Str(r[0]) is not null)
            .GroupBy(r => r[0].GetString()!, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => Str(g.First()[1]), StringComparer.OrdinalIgnoreCase);
        var marks = !root.TryGetProperty("forgemarks", out var fm) ? [] : fm.EnumerateArray().Where(x => Str(x.GetProperty("id")) is not null)
            .Select(x => new Forgemark(x.GetProperty("id").GetString()!, Strings(x.GetProperty("classes")), x.GetProperty("maxItemLevel").GetInt32(),
                x.GetProperty("minModLevel").GetInt32(), x.GetProperty("hash").GetInt32(), Str(x.GetProperty("tag")), Flag(x, "bloodmark"), Flag(x, "suffixOnly"), Flag(x, "upgrades")))
            .ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
        // A file from before the tags: no catalysts, as then.
        var catalysts = !root.TryGetProperty("catalysts", out var cat) ? [] : cat.EnumerateArray()
            .Where(x => Str(x.GetProperty("id")) is not null && x.TryGetProperty("tag", out _))
            .Select(x => new Catalyst(x.GetProperty("id").GetString()!, x.GetProperty("hash").GetUInt16(), x.GetProperty("row").GetByte(),
                x.GetProperty("tag").GetString()!, Strings(x.GetProperty("classes")))).ToList();
        var tags = !root.TryGetProperty("qualityTags", out var qt) ? [] : qt.EnumerateObject().ToDictionary(p => p.Name,
            p => (IReadOnlySet<ushort>)p.Value.EnumerateArray().Select(h => h.GetUInt16()).ToHashSet());
        var shards = !root.TryGetProperty("shards", out var sh) ? [] : sh.EnumerateArray()
            .ToDictionary(x => x.GetProperty("id").GetString()!, x => (x.GetProperty("count").GetInt32(), x.GetProperty("item").GetString()!), StringComparer.OrdinalIgnoreCase);
        return new(tiered, essences, cores) { Shards = shards, Catalysts = catalysts, QualityTags = tags, Chanceable = chanceable, AbyssBones = bones, LiquidEmotions = emotions,
            ThreeToOne = three, Forgemarks = marks, Tablets = root.TryGetProperty("tablets", out var tab) ? Strings(tab) : [],
            Corruptible = root.TryGetProperty("corruptible", out var cor) ? Strings(cor).ToHashSet(StringComparer.Ordinal) : [],
            Unscalable = root.TryGetProperty("unscalable", out var fixedStats) ? Strings(fixedStats).ToHashSet(StringComparer.Ordinal) : [],
            Conversions = !root.TryGetProperty("conversions", out var con) ? [] : [.. con.EnumerateArray().Select(r =>
                ((IReadOnlyList<ushort>)[.. r.EnumerateArray().Take(4).Select(h => h.GetUInt16())], r[4].GetBoolean()))],
            VaalUniqueMods = root.TryGetProperty("vaalUniqueMods", out var vu) ? vu.EnumerateArray().Select(h => h.GetUInt16()).ToHashSet() : [],
            Siphoner = !root.TryGetProperty("siphoner", out var si) ? null : new(si.GetProperty("hash").GetUInt16(), si.GetProperty("percent").GetInt32(),
                si.GetProperty("monsterLevel").GetInt32(), si.GetProperty("highestMonsterLevel").GetInt32(), [.. si.GetProperty("kills").EnumerateArray().Select(k => k.GetInt32())]),
            Instilling = !root.TryGetProperty("instilling", out var ins) ? null : new(Strings(ins.GetProperty("emotions")),
                ins.GetProperty("recipes").EnumerateArray().ToDictionary(r => (r[0].GetInt32(), r[1].GetInt32(), r[2].GetInt32()), r => r[3].GetUInt16()),
                [.. ins.GetProperty("mods").EnumerateArray().Select(m => m.GetUInt16())], ins.GetProperty("essenceMod").GetUInt16(),
                [.. ins.GetProperty("uniques").EnumerateArray().Select(u => u.GetUInt32())]),
            Runeforgings = !root.TryGetProperty("runeforging", out var rf) ? [] : [.. rf.EnumerateArray().Select(r => new Runeforging(
                r[0].GetString()!, r[1].GetUInt32(), r[2].GetString()!, r[3].GetUInt32(), r[4].GetInt32(), [.. r[5].EnumerateArray().Select(f => f.GetInt32())],
                [.. r[6].EnumerateArray().Select(m => (m[0].GetString()!, m[1].GetInt32()))]))],
            UncutGold = !root.TryGetProperty("uncutGold", out var ug) ? new Dictionary<string, int>()
                : ug.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32(), StringComparer.OrdinalIgnoreCase) };
    }
}
