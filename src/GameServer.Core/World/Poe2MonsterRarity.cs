using System.Text.Json;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Magic and rare PoE2 monsters (PORTING-POE2.md, wave 49), from data/poe2/monster-mods.json
/// (scripts/re/poe2/monster_mods.py: Mods.datc64, Words.datc64, MonsterVarieties.datc64).
/// <list type="bullet">
/// <item>Which packs are magic or rare follows the area's WorldAreas row (<see cref="AreaRules"/>, PORTING-POE2.md
/// wave 66; the columns are unnamed, their meaning is ours): each pack's chance to be magic or to have a rare, and the
/// least magic packs and rare monsters the area has. A magic pack is magic throughout (its members of one variety
/// share one roll), a rare pack has one rare member among normal ones. Without the area's row (or with
/// <c>Game_POE2_RARITY=ours</c>) the wave 49 rule: <see cref="MagicPackChance"/> and <see cref="RarePackChance"/>
/// percent of packs, at least one rare in an area of <see cref="PacksForARare"/> packs.</item>
/// <item>The area's bosses (WorldAreas Bosses_MonsterVarietiesKeys) are unique wherever they are placed.</item>
/// <item>Every monster of a rarity has the rarity's own mods (MonsterMagic1–14, MonsterRare1–16): data, applied by the
/// server only (PoE2's magic properties have no hidden list to send them in).</item>
/// <item>The affixes are the monster domain's (Domain 3) prefixes and suffixes, by their spawn weights against the
/// monster's tags (its MonsterVarieties Tags, "default", "magic" / "rare"); a family once. How many: the area's
/// weights of 1, 2, 3, ... affixes (<see cref="AreaRules.MagicMods"/>, <see cref="AreaRules.RareMods"/>), with no
/// prefix or suffix cap; an area without them: magic 1–2, at most one prefix and one suffix, rare 2–4, at most three
/// of each (poe2wiki: "up to 2 or 4 monster modifiers").</item>
/// <item>A rare monster's name is a Words list 3 (prefix) and a list 4 (suffix) word by the same tags.</item>
/// </list>
/// </summary>
public static class Poe2MonsterRarity
{
    public const string DefaultPath = "data/poe2/monster-mods.json";

    /// <summary>Percent of packs that are magic, and that have a rare member, where the area has no rules (ours; PoE1's
    /// server uses 12 and 6). <c>Game_POE2_MAGIC_PACKS</c> / <c>Game_POE2_RARE_PACKS</c> set them, and then also replace
    /// every area's own per-pack chance (<see cref="AreaRules.MagicChance"/>, <see cref="AreaRules.RareChance"/>).</summary>
    public static int MagicPackChance { get; set; } = EnvPercent("Game_POE2_MAGIC_PACKS", 15);
    public static int RarePackChance { get; set; } = EnvPercent("Game_POE2_RARE_PACKS", 8);

    /// <summary>Whether the percentages above were set (by the environment or a test): they then override the areas'.</summary>
    public static bool MagicChanceSet { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MAGIC_PACKS") is not null;
    public static bool RareChanceSet { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RARE_PACKS") is not null;

    /// <summary>Whether the areas' rules are followed (<c>Game_POE2_RARITY=ours</c>: the wave 49 rule everywhere).</summary>
    public static bool UseAreaRules { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RARITY") != "ours";

    /// <summary>Whether an area's bosses are unique (<c>Game_POE2_UNIQUE_BOSSES=0</c>: normal, as before).</summary>
    public static bool UniqueBosses { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_UNIQUE_BOSSES") != "0";

    /// <summary>
    /// <c>Game_POE2_MONSTER_MODS=1</c> (wave 98; off by default until seen live): the mods the server now plays beyond
    /// their stats roll too (<see cref="Poe2MonsterModEffects.Supported"/>: the allied auras, Hinder, the grounds on death and
    /// the trails), and what the client is sent changes: a rare's <c>actor_scale_+%</c> in its Stats, the rarity's glow
    /// buff and the auras' buffs (S→C 0x1eb, InstanceSessionPoe2.MonsterMods.cs).
    /// </summary>
    public static bool ModsOn { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_MODS") == "1";

    /// <summary>
    /// What a WorldAreas row says of its monsters' rarity (scripts/re/poe2/monster_mods.py "areas"). The columns are
    /// unnamed in the community schema; the reading is ours (PORTING-POE2.md, wave 66):
    /// <list type="bullet">
    /// <item><see cref="MagicPacks"/> (+0x1f6 ÷ 1000) and <see cref="RareMonsters"/> (+0x1fa ÷ 1000): the least magic
    /// packs and rare monsters in the area, a fraction the chance of one more (maps 5 and 5, Utzaal 10 and 22, the
    /// Riverbank 0 and 0);</item>
    /// <item><see cref="MagicChance"/> (+0x297) and <see cref="RareChance"/> (+0x29b): each pack's chance in 1/10000 to
    /// be magic or to have a rare (0 in Clearfell, 400 and 0 in the Grelwood, 600 and 400 from act 2 and in maps; the
    /// unclaimed hideout's 5000 magic matches 0.1.1's "substantially more Magic Monsters");</item>
    /// <item><see cref="MagicMods"/> (+0x262) and <see cref="RareMods"/> (+0x252): weights of 1, 2, 3, ... affixes
    /// (Clearfell's rares [0, 70, 30]: two 70 %, three 30 %; maps' magic [100, 25, 8, 2]); empty: not set;</item>
    /// <item><see cref="Bosses"/>: Bosses_MonsterVarietiesKeys, unique.</item>
    /// </list>
    /// </summary>
    public sealed record AreaRules(double MagicPacks, double RareMonsters, int MagicChance, int RareChance,
        IReadOnlyList<int> MagicMods, IReadOnlyList<int> RareMods, IReadOnlySet<string> Bosses)
    {
        public static readonly AreaRules None = new(0, 0, 0, 0, [], [], new HashSet<string>());

        /// <summary>How many monsters the area's packs have together (WorldAreas +_44 / 100; 0: not known). What the column is, is inferred: in
        /// the five areas recorded on the official server it says 60, 120, 80, 250 and 200, and there were 37, 115, 86, 235 and 216.</summary>
        public int Monsters { get; init; }

        /// <summary>Whether the first pack that can have one gets a rare (<see cref="FirstRareAreas"/>).</summary>
        public bool FirstRare { get; init; }
    }

    /// <summary>What was recorded of the rarities in place of what the WorldAreas columns seem to say (env <c>Game_POE2_RECORDED_RARITY</c>, on
    /// unless "0"): how many affixes, which members of a magic pack share theirs, the rare of the Red Vale and the Grim Tangle.</summary>
    public static bool Recorded { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RECORDED_RARITY") != "0";

    /// <summary>The highest monster level at which affixes were counted. Above it the area's weights hold as before: nothing was recorded there.</summary>
    public const int RecordedToLevel = 13;

    /// <summary>How many affixes a magic and a rare monster have up to <see cref="RecordedToLevel"/>. Recorded on the official server, 28 and 27 Dec,
    /// 1.0.1: 105 of 105 magic monsters had one, 25 of 26 rares two; the other, the werewolf prowler of Ogham's landmark, three. The
    /// areas' columns (<see cref="AreaRules.MagicMods"/>, <see cref="AreaRules.RareMods"/>) would give six rares of the Farmlands two with a
    /// chance of 0.006 %, so they mean something else. The client has no rule: it loads the two columns (0x1429fce60) and never reads them.</summary>
    public const int RecordedMagicAffixes = 1, RecordedRareAffixes = 2;

    /// <summary>The areas with exactly one rare though their chance is 0. Recorded: one in each of three visits (the Red Vale twice, the Grim Tangle
    /// once), in the first, second and first pack that was made, of about 40; the one passed over has no additional monster in its row. That is
    /// no roll of each pack. What says so in the client's tables was not found.</summary>
    public static readonly IReadOnlySet<string> FirstRareAreas = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G1_5", "G1_6" };

    /// <summary>An area with this many packs or more has at least one with a rare (ours).</summary>
    public const int PacksForARare = 4;

    /// <summary>Stats that need a system the server lacks (a ghost after death, an invulnerability pulse, damage moved to
    /// the pack): a mod with one does not roll. Every other stat mod rolls; the client shows it, and the server applies
    /// the stats of <see cref="Effects"/>.</summary>
    public static readonly IReadOnlySet<string> NeedsSystem = new HashSet<string>
    {
        "retaliation_godmode_ghost_duration_ms", "corpse_cannot_be_destroyed", "cannot_be_dominated",
        "monster_allies_cannot_take_damage_pulse_owner", "damage_removed_from_pack_minions_before_life_or_es_%",
        "ignore_cannot_be_damaged_by_enemies",
    };

    public sealed record Mod(string Id, ushort Hash, string Name, bool Prefix, int Level, IReadOnlyList<string> Families,
        IReadOnlyList<(string Stat, int Min, int Max)> Stats, IReadOnlyList<(string Tag, int Weight)> SpawnWeights,
        bool NeedsMore)
    {
        /// <summary>The first spawn tag the monster has decides (0 = never), as in PoE1.</summary>
        public int WeightFor(IReadOnlySet<string> tags) => SpawnWeights.FirstOrDefault(w => tags.Contains(w.Tag)).Weight;

        /// <summary>Its aura (monster_mods.py <c>aura</c>, wave 98: BuffTemplates' BuffDefinition Id, AuraRadius and
        /// side); null without one or in a data file older than wave 98.</summary>
        public string? AuraBuff { get; init; }
        public int AuraRadius { get; init; }
        public bool AuraAllies { get; init; } = true;

        /// <summary>The daemon the official server spawns for it (Mods MonsterMetadata; wave 98), or null.</summary>
        public string? Monster { get; init; }
    }

    public sealed record Word(uint Hash, string Text, IReadOnlyList<(string Tag, int Weight)> SpawnWeights)
    {
        public int WeightFor(IReadOnlySet<string> tags) => SpawnWeights.FirstOrDefault(w => tags.Contains(w.Tag)).Weight;
    }

    /// <summary>The table: the rarities' own mods' stats, the affixes, the name words, the varieties' tags.</summary>
    public sealed record Table(IReadOnlyDictionary<MonsterRarity, IReadOnlyList<(string Stat, int Value)>> Innate,
        IReadOnlyList<Mod> Affixes, IReadOnlyList<Word> Prefixes, IReadOnlyList<Word> Suffixes,
        IReadOnlyDictionary<string, IReadOnlyList<string>> Tags, IReadOnlyDictionary<string, AreaRules>? Areas = null,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>>? Drops = null)
    {
        /// <summary>What the variety's own mods say about its drops (MonsterUniqueT2Boss's +1600 % rarity, the first act's
        /// penalties ...), by stat; none for most.</summary>
        public IReadOnlyDictionary<string, int> DropsOf(string varietyId) => Drops?.GetValueOrDefault(varietyId) ?? NoDrops;

        static readonly IReadOnlyDictionary<string, int> NoDrops = new Dictionary<string, int>();

        /// <summary>The area's rules, or null (the area has none, or <see cref="UseAreaRules"/> is off).</summary>
        public AreaRules? RulesFor(string area) =>
            UseAreaRules && Areas is not null && Areas.TryGetValue(area, out var r) ? r : null;

        public static readonly Table Empty = new(new Dictionary<MonsterRarity, IReadOnlyList<(string, int)>>(), [], [], [],
            new Dictionary<string, IReadOnlyList<string>>());

        public Mod? ByHash(ushort hash) => Affixes.FirstOrDefault(m => m.Hash == hash) ?? (RarePack?.Hash == hash ? RarePack : null);

        /// <summary>RareMonsterPack: what every other member of a rare monster's pack carries.</summary>
        public Mod? RarePack { get; init; }
    }

    /// <summary>A monster's rarity, its affixes (the explicit list it is sent with), its name and what its mods sum to.</summary>
    public sealed record Rolled(MonsterRarity Rarity, IReadOnlyList<ItemMod> Mods, IReadOnlyList<uint> NameWords,
        IReadOnlyDictionary<string, int> Stats, string Name = "")
    {
        public int this[string stat] => Stats.GetValueOrDefault(stat);

        /// <summary>The affixes' Mods Ids (in <see cref="Mods"/> order; an unknown hash left out): what
        /// <see cref="Poe2MonsterModEffects"/> keys its auras and grounds by.</summary>
        public IReadOnlyList<string> ModIds { get; init; } = [];

        /// <summary>The affixes themselves (their aura data).</summary>
        public IReadOnlyList<Mod> Affixes { get; init; } = [];
    }

    /// <summary>The table, or <see cref="Table.Empty"/> without the file (every monster stays normal).</summary>
    public static Table Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Table.Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        static IReadOnlyList<(string, int)> Weights(JsonElement e) =>
            [.. e.EnumerateArray().Select(w => (w[0].GetString()!, w[1].GetInt32()))];
        var innate = new Dictionary<MonsterRarity, IReadOnlyList<(string, int)>>();
        foreach (var (name, rarity) in new[] { ("magic", MonsterRarity.Magic), ("rare", MonsterRarity.Rare), ("unique", MonsterRarity.Unique) })
            if (root.GetProperty("innate").TryGetProperty(name, out var rows))
                innate[rarity] = [.. rows.EnumerateArray().SelectMany(r => r.GetProperty("stats").EnumerateArray())
                    .Select(s => (s[0].GetString()!, s[1].GetInt32()))];
        static Mod ReadMod(JsonElement m)
        {
            IReadOnlyList<(string, int, int)> stats = [.. m.GetProperty("stats").EnumerateArray()
                .Select(s => (s[0].GetString()!, s[1].GetInt32(), s[2].GetInt32()))];
            bool more = m.GetProperty("buff").GetBoolean() || m.GetProperty("skill").GetBoolean() || m.GetProperty("onDeath").GetBoolean();
            // Since wave 98: a daemon (MonsterMetadata) also needs more than the stats, and an aura's buff and radius.
            string? monster = m.TryGetProperty("monster", out var mm) && mm.ValueKind == JsonValueKind.String ? mm.GetString() : null;
            var aura = m.TryGetProperty("aura", out var au) && au.ValueKind == JsonValueKind.Object ? au : (JsonElement?)null;
            return new Mod(m.GetProperty("id").GetString()!, m.GetProperty("hash").GetUInt16(), m.GetProperty("name").GetString() ?? "",
                m.GetProperty("kind").GetString() == "prefix", m.GetProperty("level").GetInt32(),
                [.. m.GetProperty("families").EnumerateArray().Select(f => f.GetString()!)], stats,
                Weights(m.GetProperty("spawnWeights")), more || !string.IsNullOrEmpty(monster))
            {
                Monster = string.IsNullOrEmpty(monster) ? null : monster,
                AuraBuff = aura?.GetProperty("buff").GetString(),
                AuraRadius = aura?.GetProperty("radius").GetInt32() ?? 0,
                AuraAllies = aura is not { } x || !x.TryGetProperty("allies", out var al) || al.GetBoolean(),
            };
        }
        var affixes = root.GetProperty("affixes").EnumerateArray().Select(ReadMod).ToList();
        IReadOnlyList<Word> Words(string kind) => [.. root.GetProperty("words").GetProperty(kind).EnumerateArray()
            .Select(w => new Word(w[0].GetUInt32(), w[1].GetString() ?? "", Weights(w[2])))];
        var tags = root.GetProperty("tags").EnumerateObject().ToDictionary(p => p.Name,
            p => (IReadOnlyList<string>)[.. p.Value.EnumerateArray().Select(t => t.GetString()!)], StringComparer.OrdinalIgnoreCase);
        var areas = new Dictionary<string, AreaRules>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("areas", out var a))
            foreach (var p in a.EnumerateObject())
            {
                var r = p.Value;
                static IReadOnlyList<int> Ints(JsonElement e) => [.. e.EnumerateArray().Select(x => x.GetInt32())];
                areas[p.Name] = new(r.GetProperty("magicPacks").GetDouble(), r.GetProperty("rareMonsters").GetDouble(),
                    r.GetProperty("magicChance").GetInt32(), r.GetProperty("rareChance").GetInt32(),
                    Ints(r.GetProperty("magicMods")), Ints(r.GetProperty("rareMods")),
                    r.GetProperty("bosses").EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.OrdinalIgnoreCase)) { Monsters = r.TryGetProperty("monsters", out var most) ? most.GetInt32() : 0, FirstRare = FirstRareAreas.Contains(p.Name) };
            }
        // Absent in a file written before it was read: then only the rarity's own.
        var drops = root.TryGetProperty("drops", out var d)
            ? d.EnumerateObject().ToDictionary(p => p.Name, p => (IReadOnlyDictionary<string, int>)p.Value.EnumerateObject()
                .ToDictionary(s => s.Name, s => s.Value.GetInt32()), StringComparer.OrdinalIgnoreCase)
            : null;
        return new(innate, affixes, Words("prefix"), Words("suffix"), tags, areas, drops)
        {
            RarePack = root.TryGetProperty("rarePack", out var pack) && pack.ValueKind == JsonValueKind.Object ? ReadMod(pack) : null,
        };
    }

    /// <summary>Whether an affix can roll: it has stats, needs no aura, skill or on-death monster, and none of its stats
    /// is one of <see cref="NeedsSystem"/>.</summary>
    public static bool CanRoll(Mod m) => m.Stats.Count > 0 && !m.NeedsMore && !m.Stats.Any(s => NeedsSystem.Contains(s.Stat));

    /// <summary>Whether an affix can roll, with <paramref name="full"/> (<see cref="ModsOn"/>) also the ones the server
    /// plays beyond their stats (<see cref="Poe2MonsterModEffects.Supported"/>); and those whose helper acts
    /// (<see cref="Poe2ModHelper.Acts"/>).</summary>
    public static bool CanRoll(Mod m, bool full) => CanRoll(m) || Poe2ModHelper.Acts(m.Id) || RevivesMinions(m.Id) && InstanceSessionPoe2.RevivesMinions || full && Poe2MonsterModEffects.Supported(m)
        && !m.Stats.Any(s => NeedsSystem.Contains(s.Stat));

    /// <summary>The affix whose pack stands up again; the session plays it (InstanceSessionPoe2.RevivesMinions.cs).</summary>
    static bool RevivesMinions(string id) => id.StartsWith("MonsterRevivesMinions", StringComparison.Ordinal);

    /// <summary>The monster's tags for spawn weights.</summary>
    public static IReadOnlySet<string> TagsOf(Table table, string varietyId, MonsterRarity rarity)
    {
        var tags = new HashSet<string>(table.Tags.GetValueOrDefault(varietyId) ?? []) { "default" };
        if (rarity == MonsterRarity.Magic) tags.Add("magic");
        if (rarity == MonsterRarity.Rare) tags.Add("rare");
        return tags;
    }

    /// <summary>How many affixes: by the area's weights (index 0 = one affix) when it has them, else magic 1–2, rare
    /// 2–4.</summary>
    /// <param name="level">The monster's level: up to <see cref="RecordedToLevel"/> the recorded count holds; null: not asked.</param>
    public static int AffixCount(MonsterRarity rarity, Random random, AreaRules? rules = null, int? level = null)
    {
        if (Recorded && level <= RecordedToLevel && rarity is (MonsterRarity.Magic or MonsterRarity.Rare))
            return rarity == MonsterRarity.Magic ? RecordedMagicAffixes : RecordedRareAffixes;
        var weights = rarity switch
        {
            MonsterRarity.Magic => rules?.MagicMods,
            MonsterRarity.Rare => rules?.RareMods,
            _ => null,
        };
        if (weights is { Count: > 0 } && weights.Sum() > 0)
        {
            int roll = random.Next(weights.Sum());
            for (int i = 0; i < weights.Count; i++)
                if ((roll -= weights[i]) < 0) return i + 1;
        }
        return rarity switch
        {
            MonsterRarity.Magic => random.Next(1, 3),
            MonsterRarity.Rare => random.Next(2, 5),
            _ => 0,
        };
    }

    /// <summary>Whether the area's weights set the count, and with it no prefix or suffix cap.</summary>
    static bool AreaCounts(MonsterRarity rarity, AreaRules? rules) => rarity switch
    {
        MonsterRarity.Magic => rules?.MagicMods.Sum() > 0,
        MonsterRarity.Rare => rules?.RareMods.Sum() > 0,
        _ => false,
    };

    /// <summary>Rolls a monster of this rarity: its affixes (prefixes first, each value in its range), a rare's name,
    /// and the sum of its stats with the rarity's own.</summary>
    public static Rolled Roll(Table table, string varietyId, int level, MonsterRarity rarity, Random random, int? count = null,
        AreaRules? rules = null, bool? full = null)
    {
        if (rarity == MonsterRarity.Normal) return new(rarity, [], [], table.DropsOf(varietyId));
        var tags = TagsOf(table, varietyId, rarity);
        bool all = full ?? ModsOn;
        var pool = table.Affixes.Where(m => CanRoll(m, all) && m.Level <= level).Select(m => (m, m.WeightFor(tags)))
            .Where(p => p.Item2 > 0).ToList();
        int want = count ?? AffixCount(rarity, random, rules, level);
        int max = AreaCounts(rarity, rules) ? want : rarity == MonsterRarity.Magic ? 1 : 3;
        var chosen = new List<Mod>();
        while (chosen.Count < want)
        {
            var allowed = pool.Where(p => chosen.Count(c => c.Prefix == p.m.Prefix) < max
                && !chosen.Any(c => c.Hash == p.m.Hash || c.Families.Intersect(p.m.Families).Any())).ToList();
            if (allowed.Count == 0) break;
            chosen.Add(Pick(allowed, random));
        }
        var mods = chosen.OrderBy(m => m.Prefix ? 0 : 1)
            .Select(m => new ItemMod(ModSection.Explicit, m.Hash, [.. m.Stats.Select(s => random.Next(s.Min, s.Max + 1))])).ToList();
        IReadOnlyList<uint> name = [];
        string text = "";
        if (rarity == MonsterRarity.Rare && Draw(table.Prefixes, tags, random) is { } a && Draw(table.Suffixes, tags, random) is { } b)
            (name, text) = ([a.Hash, b.Hash], a.Text + b.Text);
        var rolled = Create(table, rarity, mods, name) with { Name = text };
        if (table.DropsOf(varietyId) is not { Count: > 0 } own) return rolled;
        var stats = new Dictionary<string, int>(rolled.Stats);
        foreach (var (stat, value) in own) stats[stat] = stats.GetValueOrDefault(stat) + value;   // the same stats as the rarity's own: one sum
        return rolled with { Stats = stats };
    }

    /// <summary>A set from known affixes: the stats of the rarity's own mods and of each affix's values.</summary>
    public static Rolled Create(Table table, MonsterRarity rarity, IReadOnlyList<ItemMod> mods, IReadOnlyList<uint> nameWords)
    {
        var stats = new Dictionary<string, int>();
        void Add(string stat, int value) => stats[stat] = stats.GetValueOrDefault(stat) + value;
        foreach (var (stat, value) in table.Innate.GetValueOrDefault(rarity) ?? []) Add(stat, value);
        var affixes = new List<Mod>();
        foreach (var m in mods)
            if (table.ByHash(m.Hash) is { } mod)
            {
                affixes.Add(mod);
                for (int i = 0; i < mod.Stats.Count && i < m.Values.Count; i++) Add(mod.Stats[i].Stat, m.Values[i]);
            }
        return new(rarity, mods, nameWords, stats) { Affixes = affixes, ModIds = [.. affixes.Select(a => a.Id)] };
    }

    /// <summary>The rarity of each pack (by index) by the wave 49 rule: magic, rare (one member) or normal, at least one
    /// with a rare once there are <see cref="PacksForARare"/>. Only the packs <paramref name="made"/> count, those with a
    /// monster.</summary>
    public static MonsterRarity[] PackRarities(IReadOnlyList<bool> made, Random random)
    {
        var packs = Enumerable.Range(0, made.Count).Where(i => made[i]).ToList();
        var r = new MonsterRarity[made.Count];
        foreach (int i in packs)
        {
            int roll = random.Next(100);
            r[i] = roll < RarePackChance ? MonsterRarity.Rare : roll < RarePackChance + MagicPackChance ? MonsterRarity.Magic : MonsterRarity.Normal;
        }
        if (packs.Count >= PacksForARare && !r.Contains(MonsterRarity.Rare)) r[packs[random.Next(packs.Count)]] = MonsterRarity.Rare;
        return r;
    }

    /// <summary>
    /// The rarity of each pack (by index) by the area's rules (<see cref="Minimums"/>: whether an area is filled up to its numbers): each pack that can be upgraded (<paramref name="upgrade"/>,
    /// the row's <see cref="Poe2MonsterPacks.Pack.Upgrade"/>) has a rare at <see cref="AreaRules.RareChance"/> / 10000,
    /// else is magic at <see cref="AreaRules.MagicChance"/> / 10000; then normal packs are made rare until the area has
    /// <see cref="AreaRules.RareMonsters"/>, and magic until it has <see cref="AreaRules.MagicPacks"/> (a fraction is
    /// the chance of one more). Packs that cannot be upgraded stay normal; there are never more than the packs.
    /// </summary>
    /// <param name="withAdditional">Whether each pack's row has an additional monster (<see cref="AreaRules.FirstRare"/>).</param>
    public static MonsterRarity[] PackRarities(IReadOnlyList<bool> upgrade, AreaRules rules, Random random, bool? minimums = null,
        IReadOnlyList<bool>? withAdditional = null)
    {
        int packs = upgrade.Count;
        var r = new MonsterRarity[packs];
        int rareChance = RareChanceSet ? RarePackChance * 100 : rules.RareChance;
        int magicChance = MagicChanceSet ? MagicPackChance * 100 : rules.MagicChance;
        for (int i = 0; i < packs; i++)
        {
            if (!upgrade[i]) continue;
            int roll = random.Next(10000);
            r[i] = roll < rareChance ? MonsterRarity.Rare : roll < rareChance + magicChance ? MonsterRarity.Magic : MonsterRarity.Normal;
        }
        // The rare of FirstRareAreas: withAdditional is null for the packs of a camp, which are no part of it.
        if (Recorded && rules.FirstRare && !RareChanceSet && withAdditional is not null && Enumerable.Range(0, packs).FirstOrDefault(i => upgrade[i] && withAdditional[i], -1) is >= 0 and var first)
            r[first] = MonsterRarity.Rare;
        if (!(minimums ?? Minimums)) return r;
        TopUp(r, upgrade, MonsterRarity.Rare, Least(rules.RareMonsters, random), random);
        TopUp(r, upgrade, MonsterRarity.Magic, Least(rules.MagicPacks, random), random);
        return r;
    }

    /// <summary>Whether an area has at least <see cref="AreaRules.MagicPacks"/> and <see cref="AreaRules.RareMonsters"/> (env
    /// <c>Game_POE2_RARITY_MINIMUMS</c>, off unless "1"): the official server's have not (recorded once: G1_2, which would have two and one, had no magic pack
    /// among some 106 in three instances). What the two columns are is open.</summary>
    public static bool Minimums { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RARITY_MINIMUMS") == "1";

    /// <summary>Whether the other members of a rare's pack carry RareMonsterPack and the rare's suffixes (recorded: 16 of 16 in three packs; env
    /// <c>Game_POE2_RARE_PACK_MOD</c>, on unless "0").</summary>
    public static bool RarePackMod { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RARE_PACK_MOD") != "0";

    // At least n packs of the rarity: normal, upgradable packs picked at random become it.
    static void TopUp(MonsterRarity[] r, IReadOnlyList<bool> upgrade, MonsterRarity rarity, int n, Random random)
    {
        var normal = Enumerable.Range(0, r.Length).Where(i => upgrade[i] && r[i] == MonsterRarity.Normal).ToList();
        for (int have = r.Count(x => x == rarity); have < n && normal.Count > 0; have++)
        {
            int k = random.Next(normal.Count);
            r[normal[k]] = rarity;
            normal.RemoveAt(k);
        }
    }

    /// <summary>A count with a fraction: 2.5 is 2, or 3 half the time.</summary>
    public static int Least(double count, Random random)
    {
        if (count <= 0) return 0;
        int whole = (int)Math.Floor(count);
        return whole + (random.NextDouble() < count - whole ? 1 : 0);
    }

    /// <summary>The monsters without the additional ones drawn for packs that got no rare
    /// (<see cref="Poe2MonsterPacks.AdditionalRule.None"/>); a pack that is its companion alone keeps it.</summary>
    public static IReadOnlyList<Poe2Monster> Companions(IReadOnlyList<Poe2Monster> monsters, Func<Poe2Monster, int?> packOf,
        IReadOnlyList<MonsterRarity> rarities, Func<Poe2Monster, bool> companion)
    {
        var others = monsters.Where(m => !companion(m)).Select(packOf).ToHashSet();
        return [.. monsters.Where(m => !companion(m) || packOf(m) is not int p || !others.Contains(p) || p < rarities.Count && rarities[p] == MonsterRarity.Rare)];
    }

    /// <summary>
    /// The monsters with their rarities: <paramref name="packOf"/> gives a monster's pack (null: a captured, scripted
    /// monster, which stays normal unless it is one of the area's bosses), <paramref name="rarities"/> each pack's.
    /// A rare pack has one rare member, picked at random among its members (<paramref name="rareFirst"/>: such a one if it has it); a magic pack's leader (<paramref name="leads"/>), its
    /// ranged members and the rest have one roll each (<see cref="Shares"/>).
    /// With <paramref name="rules"/> the affix counts are the area's and its bosses are unique.
    /// </summary>
    public static List<Poe2Monster> Apply(Table table, IReadOnlyList<Poe2Monster> monsters, Func<Poe2Monster, int?> packOf,
        IReadOnlyList<MonsterRarity> rarities, Random random, AreaRules? rules = null, bool? full = null, Func<Poe2Monster, bool>? rareFirst = null,
        Func<Poe2Monster, bool>? leads = null)
    {
        var packs = monsters.Select(m => packOf(m) is int p && p >= 0 && p < rarities.Count ? p : -1).ToList();
        var rare = new Dictionary<int, int>();
        foreach (var group in packs.Select((p, i) => (p, i)).Where(x => x.p >= 0 && rarities[x.p] == MonsterRarity.Rare).GroupBy(x => x.p))
        {
            var members = group.Select(x => x.i).ToList();
            int any = members[random.Next(members.Count)];
            rare[group.Key] = rareFirst is null ? any : members.Where(i => rareFirst(monsters[i])).DefaultIfEmpty(any).First();
        }
        var shared = new Dictionary<(int Pack, string Variety), Rolled>();
        var result = new List<Poe2Monster>(monsters.Count);
        for (int i = 0; i < monsters.Count; i++)
        {
            var m = monsters[i];
            int p = packs[i];
            if (UniqueBosses && rules is not null && rules.Bosses.Contains(m.VarietyId))
            {
                result.Add(With(m, Roll(table, m.VarietyId, m.Level, MonsterRarity.Unique, random), full));
                continue;
            }
            var rarity = p < 0 ? MonsterRarity.Normal
                : rarities[p] == MonsterRarity.Rare ? (rare[p] == i ? MonsterRarity.Rare : MonsterRarity.Normal)
                : rarities[p];
            if (rarity == MonsterRarity.Normal) { result.Add(m); continue; }
            if (rarity == MonsterRarity.Magic)
            {
                string share = Recorded ? Shares(table, m, leads) : m.VarietyId;
                if (!shared.TryGetValue((p, share), out var roll))
                    shared[(p, share)] = roll = Roll(table, m.VarietyId, m.Level, rarity, random, rules: rules, full: full);
                result.Add(With(m, roll, full));
                continue;
            }
            result.Add(With(m, Roll(table, m.VarietyId, m.Level, rarity, random, rules: rules, full: full), full));
        }
        if (RarePackMod && table.RarePack is { } own)
            for (int i = 0; i < result.Count; i++)
                if (packs[i] is >= 0 and var p && rare.TryGetValue(p, out int leader) && leader != i && result[i].Rolled is null && result[leader].Rolled is { } his)
                    result[i] = With(result[i], Create(table, MonsterRarity.Normal, [new(ModSection.Explicit, own.Hash, [.. own.Stats.Select(s => s.Min)]),
                        .. his.Mods.Where(m => table.ByHash(m.Hash) is { Prefix: false })], []), full);
        foreach (var (p, leader) in rare)
            if (result[leader].Rolled is { } affixes && affixes.ModIds.Any(RevivesMinions))
            {
                var band = new object();
                for (int i = 0; i < result.Count; i++) if (packs[i] == p) result[i] = result[i] with { RevivalBand = band };
            }
        foreach (var (p, leader) in rare)
            if (PackLifeExperience && result[leader].Rolled is { } affixes && affixes.ModIds.Contains(TakesPackDamage))
                for (int i = 0; i < result.Count; i++) if (packs[i] == p && i != leader) result[i] = result[i] with { PackExperience = 1.5 };
        return result;
    }

    /// <summary>The others of a rare monster's pack give half as much experience again while it has <see cref="TakesPackDamage"/>. Recorded on
    /// the official server, 28 Dec, 1.0.1: ONE such pack (G1_13_1, level 12), five of five members 325 instead of 217; 33 members of the other
    /// rare packs, and the soldiers beside them in the same seconds, the plain number. No stat of the affix (rows 5410 and 5412) says so.
    /// <c>Game_POE2_PACK_LIFE_EXPERIENCE=0</c>: as the others.</summary>
    public static bool PackLifeExperience { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PACK_LIFE_EXPERIENCE") != "0";
    public const string TakesPackDamage = "MonsterMinionsTakeLifeInstead1";

    /// <summary>Which members of a magic pack have the same affixes: its leader, those that only shoot or cast, and all others. Recorded on the
    /// official server, 28 Dec, 1.0.1: 10 of 10 mixed packs (four kinds of mercenaries with one, five of farmers; a bowman, a caster and a leader
    /// each with another).</summary>
    static string Shares(Table table, Poe2Monster m, Func<Poe2Monster, bool>? leads)
    {
        var tags = table.Tags.GetValueOrDefault(m.VarietyId) ?? [];
        return leads?.Invoke(m) == true ? "leader" : tags.Contains("ranged") && !tags.Contains("melee") ? "ranged" : "rest";
    }

    /// <summary>
    /// The monster made of its rolled mods, with what the server honours:
    /// <list type="bullet">
    /// <item>life: × (1 + monster_life_+%_final_from_rarity) × (1 + maximum_life_+%): magic × 2.48, rare × 8;</item>
    /// <item>energy shield, where its type has one: × (1 + monster_energy_shield_+%_final_from_rarity): magic × 1.21, rare × 2, unique × 5;</item>
    /// <item>damage: × (1 + damage_+% + physical_damage_+%) × (1 + the four non_skill_base_all_damage_%_to_gain_as_*),
    /// the gains added as more of the hit (the server's hit has no damage types); monster_rarity_damage_+%_final is 0
    /// for magic and rare in the data;</item>
    /// <item>attack time: ÷ (1 + attack_and_cast_speed_+% + attack_speed_+%);</item>
    /// <item>walk: MovementSpeed × (1 + base_movement_velocity_+%), and the client is sent movement_velocity_+permyriad
    /// (0xec) in the Stats;</item>
    /// <item>experience: ExperienceMultiplier × (1 + monster_slain_experience_+%): magic × 3.5, rare × 5;</item>
    /// <item>drops: the item quantity, rarity and higher-level gear stats go into the drop (<see cref="Poe2Drops.ForMonster"/>).</item>
    /// </list>
    /// </summary>
    public static Poe2Monster With(Poe2Monster m, Rolled rolled, bool? visuals = null)
    {
        double life = (1 + rolled["monster_life_+%_final_from_rarity"] / 100.0) * (1 + rolled["maximum_life_+%"] / 100.0);
        double shield = (1 + rolled["monster_energy_shield_+%_final_from_rarity"] / 100.0) * (1 + rolled["maximum_energy_shield_+%"] / 100.0);   // client 0x142648ee0
        double damage = (1 + (rolled["damage_+%"] + rolled["physical_damage_+%"]) / 100.0)
            * (1 + rolled["monster_rarity_damage_+%_final"] / 100.0)
            * (1 + (rolled["non_skill_base_all_damage_%_to_gain_as_fire"] + rolled["non_skill_base_all_damage_%_to_gain_as_cold"]
                + rolled["non_skill_base_all_damage_%_to_gain_as_lightning"] + rolled["non_skill_base_all_damage_%_to_gain_as_chaos"]) / 100.0);
        double speed = 1 + (rolled["attack_and_cast_speed_+%"] + rolled["attack_speed_+%"]) / 100.0;
        int movement = rolled["base_movement_velocity_+%"];
        var attack = m.Attack is { } a
            ? a with
            {
                MinimumDamage = Math.Max(1, (int)Math.Round(a.MinimumDamage * damage)),
                MaximumDamage = Math.Max(Math.Max(1, (int)Math.Round(a.MinimumDamage * damage)), (int)Math.Round(a.MaximumDamage * damage)),
                AttackMs = Math.Max(100, (int)Math.Round(a.AttackMs / Math.Max(0.1, speed))),
                ContactMs = (int)Math.Round(a.ContactMs / Math.Max(0.1, speed)),
            }
            : null;
        var skills = m.Object.Skills;
        // The first skill (the attack) carries the attack's numbers, as Poe2Monsters.InArea made it; the others stay.
        if (attack is not null && skills is { Count: > 0 } && skills[0].Stats is not null)
            skills = [skills[0] with { Stats = Poe2StartingSkills.WeaponStats(attack.MinimumDamage, attack.MaximumDamage, attack.AttackMs, attack.Reach) },
                .. skills.Skip(1)];
        skills = WithSkillModifiers(skills, rolled);
        if (skills is not null && rolled["attack_and_cast_speed_+%"] + rolled["attack_speed_+%"] is int faster and not 0)
            skills = [.. skills.Select(s => s with { SkillStats = Poe2MonsterSpeeds.Faster(s.SkillStats, faster) })];
        var variety = m.Variety is { } v
            ? v with
            {
                MovementSpeed = v.MovementSpeed <= 0 ? v.MovementSpeed : Math.Max(1, (int)Math.Round(v.MovementSpeed * (1 + movement / 100.0))),
                OwnExperience = v.OwnExperience ?? v.ExperienceMultiplier,
                ExperienceMultiplier = (int)Math.Round(v.ExperienceMultiplier * (1 + rolled["monster_slain_experience_+%"] / 100.0)),
            }
            : null;
        uint maximumLife = (uint)Math.Max(1, Math.Round(m.Object.Life * life));
        var o = m.Object with
        {
            Life = maximumLife,
            EnergyShield = (uint)(Math.Max(0, Math.Round(m.Object.EnergyShield * shield, MidpointRounding.AwayFromZero))
                + (Poe2Monsters.EnergyShields ? ShieldOfLife(maximumLife, rolled["base_maximum_life_%_to_gain_as_total_energy_shield"]) : 0)),
            Skills = skills,
            Rarity = rolled.Rarity,
            Mods = rolled.Mods,
            NameWords = rolled.NameWords,
            ExtraStats = ClientStats(rolled, visuals ?? ModsOn, Poe2MonsterSpeeds.Default.Attack(m.VarietyId, null)),
        };
        return m with { Object = o, Attack = attack, Variety = variety, Rolled = rolled };
    }

    /// <summary>
    /// The factor of its rarity on a monster's experience: 1 + monster_slain_experience_+% (magic 3.5, unique 8.5, as recorded), for a
    /// rare with two affixes of its own 7.5 (13 of 13) and with three 10 (seen once), on the official server, 28 Dec, 1.0.1. The data
    /// has 5 for every rare; what adds the rest is not in the client's data. One affix stays at the data's; more than three were not
    /// seen and count as three.
    /// </summary>
    public static double ExperienceFactor(Rolled? rolled, int bossPercent = 0)
    {
        if (rolled is null) return 1 + bossPercent / 100.0;
        double factor = 1 + (rolled["monster_slain_experience_+%"] + bossPercent) / 100.0;
        return rolled.Rarity != MonsterRarity.Rare ? factor : rolled.Affixes.Count switch { < 2 => factor, 2 => Math.Max(factor, 7.5), _ => Math.Max(factor, 10) };
    }

    // A captured beast keeps the same skill modifiers but must not inherit the wild monster's rarity scaling.
    internal static IReadOnlyList<GrantedSkillPoe2>? WithSkillModifiers(IReadOnlyList<GrantedSkillPoe2>? skills, Rolled rolled)
    {
        if (SkillModifiers && skills is not null && (rolled["number_of_additional_projectiles"] != 0 || rolled["rare_monster_mod_area_of_effect_+%_final"] != 0))
            skills = [.. skills.Select(s => s with { SkillStats = Poe2SkillRecordStats.WithMonsterModifiers(s.SkillStats,
                rolled["number_of_additional_projectiles"], rolled["rare_monster_mod_area_of_effect_+%_final"]) })];
        return skills;
    }

    /// <summary>Whether "of Splintering" and "of Giants" change the monster's projectiles and areas, on the server and in the records the
    /// client draws them from (Game_POE2_MONSTER_SKILL_MODIFIERS=0: not).</summary>
    public static bool SkillModifiers { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_MONSTER_SKILL_MODIFIERS") != "0";

    /// <summary>The energy shield that <paramref name="percent"/> of the maximum life gives on top of the shield (client 0x142820910:
    /// rounded half up; the life stays).</summary>
    public static int ShieldOfLife(uint life, int percent) =>
        percent <= 0 ? 0 : (int)Math.Round(life * (double)percent / 100, MidpointRounding.AwayFromZero);

    /// <summary>The client stat key of <c>actor_scale_+%</c> (Stats.datc64 row 1913 + 1 on build 26744644): the size the
    /// client draws an actor at (PoE1's server sends a rare's in its Stats, Agents/docs/protocol/14-monster-packs.md).</summary>
    public static uint ActorScaleKey => 0x766u;

    /// <summary>The stats a magic or rare monster's Stats component adds (after its life and attack): its walk, attack and
    /// cast speed (<see cref="SpeedStats"/>) and, with <paramref name="visuals"/>
    /// (<c>Game_POE2_MONSTER_MODS=1</c>), its size: MonsterRare9's <c>base_actor_scale_+%</c> 10 as
    /// <c>actor_scale_+%</c>.</summary>
    public static IReadOnlyList<(uint Key, int Value)> ClientStats(Rolled rolled, bool visuals, int final = 0)
    {
        var stats = new List<(uint, int)>();
        stats.AddRange(SpeedStats(s => rolled[s], final: final));
        if (visuals && rolled["base_actor_scale_+%"] is int scale and not 0) stats.Add((ActorScaleKey, scale));
        return stats;
    }

    /// <summary>A monster's attack, cast and movement speed as the client reads them (virtual stats, which it does not work
    /// out from attack_and_cast_speed_+% itself): the actions' clip lengths (PORTING-POE2.md, "Monster attack speed on the
    /// client") and the walk. <paramref name="all"/>: the zeros too, which take an ended aura's back.
    /// <paramref name="final"/>: the variety's own attack speed (<see cref="Poe2MonsterSpeeds"/>).</summary>
    public static IReadOnlyList<(uint Key, int Value)> SpeedStats(Func<string, int> stat, bool all = false, int final = 0)
    {
        int both = stat("attack_and_cast_speed_+%"), attack = Poe2MonsterSpeeds.Told(both + stat("attack_speed_+%"), final);
        return [.. new (uint Key, int Value)[]
        {
            (Poe2CharacterStats.MovementVelocityPermyriad, stat("base_movement_velocity_+%") * 100),
            (Poe2AttackTime.MainHandAttackSpeedStat, attack), (Poe2AttackTime.OffHandAttackSpeedStat, attack),
            (Poe2AttackTime.CombinedCastSpeedStat, both),
        }.Where(s => s.Key != 0 && (all || s.Value != 0))];
    }

    /// <summary>"rare Acidwhisper (MonsterIncreasedSpeed1, ...)" for the Gateway's log.</summary>
    public static string Describe(Table table, Rolled r) =>
        $"{r.Rarity.ToString().ToLowerInvariant()}{(r.Name.Length > 0 ? " " + r.Name : "")} " +
        $"({string.Join(", ", r.Mods.Select(x => table.ByHash(x.Hash)?.Id ?? $"0x{x.Hash:x4}"))})";

    static Word? Draw(IReadOnlyList<Word> words, IReadOnlySet<string> tags, Random random)
    {
        var choices = words.Select(w => (w, w.WeightFor(tags))).Where(p => p.Item2 > 0).ToList();
        return choices.Count == 0 ? null : Pick(choices, random);
    }

    static T Pick<T>(IReadOnlyList<(T Item, int Weight)> choices, Random random)
    {
        long roll = random.NextInt64(choices.Sum(c => (long)c.Weight));
        foreach (var (item, weight) in choices)
            if ((roll -= weight) < 0) return item;
        return choices[^1].Item;
    }

    static int EnvPercent(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int v) && v >= 0 && v <= 100 ? v : fallback;
}
