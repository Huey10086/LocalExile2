using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// PoE2's unique items (PORTING-POE2.md, wave 70), from data/poe2/uniques.json (scripts/re/poe2/uniques.py): each one's
/// base, fixed mods (Mods rows, GenerationType 3, matched by stats and ranges to poe2db's lines), name word and art.
/// The client knows a unique only by what the item data says: rarity 3 (<see cref="ItemRarity.Unique"/>), the name as
/// one Words HASH32 (the magic properties' bit 8, as PoE1's uniques and the rares' two words), the art as the Base
/// component's ItemVisualIdentity (the UniqueStashLayout row's, not the base's), and the mods by HASH16.
/// This class makes such items; which unique drops where and how often is the drop code's (<see cref="Droppable"/>).
/// </summary>
public sealed class Poe2Uniques
{
    public const string DefaultPath = "data/poe2/uniques.json";

    /// <summary>A unique mod: its Mods Id and HASH16, the stats in the row's order with their ranges, and whether the
    /// tooltip shows it among the implicits (a unique's own implicit replaces the base's).</summary>
    public sealed record UniqueMod(string Id, ushort Hash, Poe2Items.ModRange[] Stats, bool Implicit = false, string? Text = null);

    /// <summary>A unique: name, Words HASH32 (null: the client's words have no such name), base BaseItemTypes Id, art
    /// (null: the base's), UniqueStashTypes Id, the level and attributes the game requires, poe2db's section and release,
    /// <paramref name="Legacy"/> when this client's UniqueStashLayout has no row for it (not in the unique collection: an
    /// older or removed unique), its mods, and <paramref name="Gold"/>: UniqueGoldPrices' Price for its name word, the gold
    /// the client adds to the base's value (0x1426fb140; 0 without a row; uniques.py writes it). <paramref name="Wraps"/>: unique
    /// gloves' mods as Fists of Stone (<see cref="Poe2HandWraps"/>). <paramref name="Source"/>:
    /// the only monster or area it drops from, confirmed and entered by hand; null: <see cref="Sources"/>, else the global pool.</summary>
    public sealed record Unique(string Name, uint? Word, string Base, ushort? VisualIdentity, string? Stash, int Level,
        Poe2Items.AttributeValues? Attributes, string? Section, string? Release, bool Legacy, UniqueMod[] Mods, int Gold = 0, bool Corrupted = false, UniqueMod[]? Wraps = null, int WebAugmentSockets = 0,
        Poe2UniqueSource? Source = null);

    // The empty augment sockets a unique comes with (The Bringer of Rain, Darkness Enthroned). WebAugmentSockets is poe2db's "Has N Augment
    // Sockets (Hidden)": the client has the number nowhere, and that a drop has them all is inferred from the word "Has".
    static IReadOnlyList<ItemSocket> SocketsOf(Unique unique, Item item)
    {
        if (item.Sockets.Count > 0 || !item.Components.Contains("Sockets")) return item.Sockets;
        // The colour-restricted rings have no socket implicit on their base.
        if (unique.Mods.Any(m => m.Stats.Any(s => s.Min > 0 && Poe2Crafting.RestrictsJewel(s.Id))))
            return [new ItemSocket(Poe2Items.JewelSocketColour)];
        return unique.WebAugmentSockets > 0
            ? [.. Enumerable.Repeat(new ItemSocket(Poe2Crafting.AugmentSocketColour), unique.WebAugmentSockets)] : item.Sockets;
    }

    /// <summary>The gems each value of unique_jewel_specific_skill_level_+_skill names (SkillGemsForUniqueStat by Index): "+3 to Level of
    /// all Fireball Skills" (Prism of Belief).</summary>
    public IReadOnlyDictionary<int, string[]> SpecificSkills { get; private init; } = new Dictionary<int, string[]>();

    public static readonly Poe2Uniques Empty = new([]);

    static Poe2Uniques _current = Empty;

    /// <summary>The table the sessions use (a save's uniques, a worn unique's stats); the Gateway loads it at start
    /// (<see cref="Load"/>), as it sets <see cref="Poe2Items.DropChance"/>. Empty until then.</summary>
    public static Poe2Uniques Current
    {
        get => Volatile.Read(ref _current);
        set => Volatile.Write(ref _current, value ?? Empty);
    }

    /// <summary>"Increased Desecrated Modifier magnitudes" (The Unborn Lich), and the tag of the modifiers it is about.</summary>
    public const string DesecratedEffect = "unveiled_mod_effect_+%", UnveiledTag = "unveiled_mod";

    /// <summary>The mod table, for a unique that rolls modifiers besides its own (<see cref="Desecrated"/>); without it none does.</summary>
    public Poe2ModTable? Affixes { get; set; }

    static bool RollsDesecrated(Unique unique) => unique.Mods.Any(m => m.Stats.Any(s => s.Id == DesecratedEffect));

    // The slots of the four desecrated modifiers, by the tag of the pool; null: the three liches' pools for its class.
    static readonly (string? Own, bool Prefix, bool Suffix)[] DesecratedSlots =
        [("kulemak_abyss_prefix", true, false), ("kulemak_abyss_special_prefix", true, false), (null, false, true), (null, true, true)];

    /// <summary>
    /// The four desecrated modifiers The Unborn Lich comes with: a prefix that grants a skill and a special prefix of its own, a suffix
    /// of the liches', and a prefix or suffix of theirs. The liches' two are published (web:metabot.gg); that it has one of each of its
    /// own pools is inferred: the data keeps them apart by their tags, and every copy grants a skill (web:rankedboost.com). They come
    /// revealed, as the Well of Souls is not wired. The table gives these mods no published weights, so each is as likely.
    /// A skill without server code (His Grave Command) does not roll: the slot takes another, so that every copy grants one that works.
    /// </summary>
    IEnumerable<ItemMod> Desecrated(Unique unique, Poe2Items.ItemType type, Random random)
    {
        if (Affixes is not { } table || !RollsDesecrated(unique)) yield break;
        var taken = new List<Poe2ModTable.Mod>();
        var tags = type.Tags?.ToHashSet() ?? [];
        foreach (var (own, prefix, suffix) in DesecratedSlots)
        {
            var pool = table.Mods.Where(m => m.Source == Poe2ModTable.Desecrated && (prefix && m.Kind == Poe2ModTable.Prefix || suffix && m.Kind == Poe2ModTable.Suffix)
                && m.HasModTag(UnveiledTag) && (own is not null ? m.HasModTag(own) : Poe2ModTable.Weight(m, tags) > 0
                    && Poe2Crafting.LichTags.Values.Any(m.HasModTag))
                && (Poe2ModSkills.Current.Of(m.Hash) is { } grant ? grant.Plays : m.Stats.Count > 0)
                && !taken.Any(t => t.Hash == m.Hash || t.Families.Any(m.Families.Contains))).ToList();
            if (pool.Count == 0) continue;
            var mod = pool[random.Next(pool.Count)];
            taken.Add(mod);
            yield return Poe2ModTable.Rolled(mod, random) with { Flags = ItemMod.DesecratedFlag };
        }
    }

    // A modifier of a unique that rolls some, a desecrated one or one of its own pool (Poe2UniqueJewels): not fixed, but its.
    bool RolledOn(Unique unique, ItemMod mod) => Poe2UniqueJewels.Current.Rolls(unique.Name, mod) || RollsDesecrated(unique) && Affixes is { } table && table.Fits(mod)
        && table.ByHash(mod.Hash) is { Source: Poe2ModTable.Desecrated } row && row.HasModTag(UnveiledTag);

    private readonly IReadOnlyList<Unique> _all;
    private readonly Dictionary<string, Unique> _byName;
    private readonly Dictionary<uint, Unique> _byWord;
    private readonly Dictionary<ushort, UniqueMod> _mods;

    public Poe2Uniques(IEnumerable<Unique> uniques)
    {
        _all = [.. uniques];
        _byName = _all.GroupBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        _byWord = _all.Where(u => u.Word is not null).GroupBy(u => u.Word!.Value).ToDictionary(g => g.Key, g => g.First());
        _mods = _all.SelectMany(u => u.Mods).Concat(_all.SelectMany(u => u.Wraps ?? [])).GroupBy(m => m.Hash).ToDictionary(g => g.Key, g => g.First());
    }

    public IReadOnlyList<Unique> All => _all;
    public int Count => _all.Count;

    public Unique? ByName(string name) => _byName.GetValueOrDefault(name);

    // Uniques of several kinds under one name; the published table has the first of each (web), the client's Mods all of them, and its
    // UniqueStashLayout three rows for Grand Spectrum, with a picture for each of the three gems. By Path of Building's list: which
    // of Grand Spectrum's modifiers is on which gem.
    static readonly (string Name, string? Base, ushort? Art, string Mod, ushort Hash, Poe2Items.ModRange[] Stats)[] OtherKinds =
    [
        ("Grand Spectrum", "Metadata/Items/Jewels/JewelDex", 1262, "UniqueMaximumSpiritPerStackableJewel1", 621, [new("spirit_+%_per_stackable_unique_jewel", 2, 2), new("number_of_stackable_unique_jewels", 1, 1)]),
        ("Grand Spectrum", "Metadata/Items/Jewels/JewelInt", 59035, "UniqueAllResistancePerStackableJewel1", 994, [new("elemental_resistance_%_per_stackable_unique_jewel", 6, 6), new("number_of_stackable_unique_jewels", 1, 1)]),
        ("Voices", null, null, "UniqueJewelGrantsVoicesJewelSockets2", 7027, [new("unique_jewel_grants_x_voices_jewel_sockets", 3, 3)]),
        ("Voices", null, null, "UniqueJewelGrantsVoicesJewelSockets3", 29821, [new("unique_jewel_grants_x_voices_jewel_sockets", 4, 4)]),
        ("Split Personality", null, null, "UniqueJewelSplitPersonalityClassStart1", 54879, [new("local_jewel_can_allocate_passives_from_str_start", 1, 1)]),
        ("Split Personality", null, null, "UniqueJewelSplitPersonalityClassStart2", 31311, [new("local_jewel_can_allocate_passives_from_dex_start", 1, 1)]),
        ("Split Personality", null, null, "UniqueJewelSplitPersonalityClassStart4", 16757, [new("local_jewel_can_allocate_passives_from_strdex_start", 1, 1)]),
        ("Split Personality", null, null, "UniqueJewelSplitPersonalityClassStart5", 47520, [new("local_jewel_can_allocate_passives_from_strint_start", 1, 1)]),
        ("Split Personality", null, null, "UniqueJewelSplitPersonalityClassStart6", 59187, [new("local_jewel_can_allocate_passives_from_dexint_start", 1, 1)]),
    ];

    static void AddKinds(List<Unique> uniques)
    {
        foreach (var kind in OtherKinds)
            if (uniques.Find(u => u.Name == kind.Name) is { } first && !uniques.Exists(u => u.Name == kind.Name && u.Mods.Any(m => m.Hash == kind.Hash)))
                uniques.Add(first with { Base = kind.Base ?? first.Base, VisualIdentity = kind.Art ?? first.VisualIdentity, Mods = [new(kind.Mod, kind.Hash, kind.Stats)] });
    }

    // One of the unique's kinds on its base, each as likely as the others (inferred: no weights in the data).
    Unique AnyKind(Unique unique, Random random) =>
        _all.Where(u => u.Name == unique.Name && u.Base == unique.Base && u.Source == unique.Source).ToList() is { Count: > 1 } kinds ? kinds[random.Next(kinds.Count)] : unique;

    /// <summary>The unique of a name word made anew on the same base, in any of the kinds that base has; null when the word names none there.</summary>
    public Item? Another(uint word, string baseId, IReadOnlyDictionary<string, Poe2Items.ItemType> types, Random random, int itemLevel) =>
        _all.FirstOrDefault(u => u.Word == word && string.Equals(u.Base, baseId, StringComparison.OrdinalIgnoreCase)) is { } unique
            ? Create(AnyKind(unique, random), types, random, itemLevel) : null;

    static IEnumerable<Unique> EachOnce(IEnumerable<Unique> uniques) => uniques.DistinctBy(u => (u.Name, u.Base));

    /// <summary>The unique an item's name word names (what a save keeps), or null.</summary>
    public Unique? ByWord(uint word) => _byWord.GetValueOrDefault(word);

    /// <summary>A unique mod by HASH16 (for the stats of a worn unique), or null.</summary>
    public UniqueMod? ModByHash(ushort hash) => _mods.GetValueOrDefault(hash) ?? Poe2UniqueJewels.Current.ModByHash(hash);

    /// <summary>The uniques of a base (BaseItemTypes Id).</summary>
    public IReadOnlyList<Unique> ForBase(string baseId) => [.. _all.Where(u => string.Equals(u.Base, baseId, StringComparison.OrdinalIgnoreCase))];

    /// <summary>The bosses that alone drop some uniques, by the "Dropped by" of each unique's page on poe2db (web): the boss's name there, the
    /// MonsterVarieties Ids that have this name in the client's data, and the uniques. The King in the Mists is the one of the Ritual, not
    /// the campaign's (inferred: the levels of his uniques). The Master's Reach needs him "fully empowered by the Liches" (patch 0.5.4),
    /// which is not asked for here. The pages name a league and no monster for 22 more ("Breach", "Fate of the Vaal"): those stay general.</summary>
    public static readonly IReadOnlyList<(string Boss, string[] Varieties, string[] Uniques)> BossUniques =
    [
        ("Kosis, The Revelation", [M + "LeagueDelirium/DeliriumDemonBossFinal", M + "LeagueDelirium/DeliriumDemonBossFinalWild"],
            ["Assailum", "Collapsing Horizon", "Megalomaniac", "Melting Maelstrom", "Perfidy", "Strugglescream"]),
        ("Olroth, Origin of the Fall", [M + "LeagueExpeditionNew/Olroth/Olroth"], ["Heroic Tragedy", "Keeper of the Arc", "Olroth's Resolve", "Olrovasara", "Svalinn"]),
        ("Sevira, Sovereign of Silas", [M + "LeagueConquerors/Vampire/VampireQueen/VampireQueenConquerorsBoss"],
            ["Belmund's Bane", "Pale Sovereign's Demand", "Reins of the Lord", "Sable Edge"]),
        ("The Aberration", [M + "CyclopsSpiderBoss/CyclopsSpiderBoss"], ["Eyes of the Runefather", "The Unleashed", "Twisted Empyrean"]),
        ("The Arbiter of Ash", [M + "AtlasBosses/DemonClawBoss/DemonClawBoss"],
            ["Ab Aeterno", "Morior Invictus", "Prism of Belief", "Sacred Flame", "Sine Aequo", "Solus Ipse"]),
        ("The Arbiter of Divinity", [M + "AtlasBosses/ArbiterOfDivinityBoss/ArbiterofDivinity_"],
            ["Decree of Acuity", "Decree of Flight", "Decree of Loyalty", "Opportunity", "The Ordained"]),
        ("The Bodach", [M + "RitualWendigo/RitualWendigoBoss"], ["Forgotten Warden", "Liminal Coil", "Periphery", "Sylvan's Effigy", "Vestige of Darkness"]),
        ("The King in the Mists", [M + "VoodooKing/VoodooKingBoss2MAP", M + "VoodooKing/VoodooKingBoss3MAP"],
            ["From Nothing", "Ingenuity", "Pragmatism", "The Burden of Shadows"]),
        ("The Raven Trickster", [M + "DeliriumTangmazu/TangmazuBoss"],
            ["Horror's Flight", "Sadist's Mercy", "Split Personality", "The Auspex", "The Raven's Flock", "Veilpiercer"]),
        ("The Trialmaster", [M + "TrialMaster/TheTrialmaster_"], ["Glimpse of Chaos", "Hateforge", "Mahuxotl's Machination", "The Adorned", "Zerphi's Genesis"]),
        ("Vessel of Kulemak", [M + "LeagueAbyss/LichBoss/KulemakBoss"], ["The Master's Reach"]),
        ("Xesht, We That Are One", [M + "Breach/BreachOverseerBoss/ItThatReturned"],
            ["Beyond Reach", "Choir of the Storm", "Controlled Metamorphosis", "Hand of Wisdom and Action", "Skin of the Loyal", "The Pandemonius", "Xoph's Blood"]),
        ("Zarokh, the Temporal", [M + "ApparitionBoss/SilentSpiresApparition"],
            ["Against the Darkness", "Eshtera's Path", "Grand Spectrum", "Safrin's Resolve", "Sandstorm Visage", "Temporalis", "Zaida's Longevity"]),
    ];
    const string M = "Metadata/Monsters/";

    /// <summary>Uniques of a known source, and that source's MonsterVarieties Ids (null: any): the bosses' (<see cref="BossUniques"/>), and
    /// Goldshaper, which the collection does not show, by the notes of patch 1.0.1 ("Enabled the Unique Mace Goldshaper to drop").
    /// Caged Mammoth has no page that names a source.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>?> Sources =
        BossUniques.SelectMany(b => b.Uniques.Select(u => (Name: u, From: (IReadOnlyList<string>?)b.Varieties))).Append(("Goldshaper", null)).ToDictionary(x => x.Item1, x => x.Item2);

    // From anywhere: what the general drops, an Orb of Chance and an Omen of the Ancients can give.
    private static bool General(Unique u) => u.Source is null && u.Word is not null && (Sources.TryGetValue(u.Name, out var from) ? from is null : !u.Legacy);

    /// <summary>The uniques that may drop at an item level: in this client's unique collection (not legacy) or of a known source (<see cref="Sources"/>), with a name
    /// word, a base the server knows and can send and that holds modifiers, and its drop level reached (<see cref="DropLevel"/>). No weights:
    /// those are the drop code's.</summary>
    public IEnumerable<Unique> Droppable(int itemLevel, IReadOnlyDictionary<string, Poe2Items.ItemType> types) =>
        EachOnce(_all.Where(u => (!u.Legacy || Sources.ContainsKey(u.Name)) && u.Word is not null && types.TryGetValue(u.Base, out var t) && DropLevel(u, t) <= itemLevel
            && t.Components.Contains("Mods") && Item.CanSerialize(t.Components)));

    /// <summary>The item level a unique drops from: its base's DropLevel, and not below the level it requires. The client has no drop level
    /// of a unique; that the required one bounds it is ours (Igniferis needs level 65, its base drops from 1).</summary>
    public static int DropLevel(Unique unique, Poe2Items.ItemType type) => Math.Max(type.DropLevel, unique.Level);

    /// <summary>
    /// The unique as an item: its base with rarity <see cref="ItemRarity.Unique"/>, the name word, the unique's art, the
    /// base's implicits rolled (or the unique's own implicits instead when it has any), each fixed mod rolled in its range
    /// on <paramref name="random"/>, the unique's level requirement, <paramref name="itemLevel"/>. Unidentified when
    /// <paramref name="identified"/> is false (a drop: the client then shows the base's name until a Scroll of Wisdom).
    /// Null when the base is not in <paramref name="types"/> or its components cannot be sent.
    /// </summary>
    public Item? Create(Unique unique, IReadOnlyDictionary<string, Poe2Items.ItemType> types, Random random, int itemLevel = 1,
        bool identified = true)
    {
        if (!types.TryGetValue(unique.Base, out var type) || !Item.CanSerialize(type.Components)) return null;
        var item = Poe2Items.Create(type, 1, random);
        if (!item.Components.Contains("Mods")) return null;
        // What the game picks one of (a passive, a skill), no passive twice; each as likely as the others (inferred: no weights in the data).
        // A passive is its graph id (inferred, as everywhere else on the wire: not yet seen on the client's tooltip).
        var picked = new HashSet<int>();
        int Value(Poe2Items.ModRange s)
        {
            if (s.Pick is not { Length: > 0 } pick) return random.Next(Math.Min(s.Min, s.Max), Math.Max(s.Min, s.Max) + 1);
            int at = random.Next(pick.Length);
            while (!picked.Add(pick[at]) && picked.Count < pick.Length) at = (at + 1) % pick.Length;
            return pick[at];
        }
        ItemMod Roll(UniqueMod m, ModSection section, Random random) => new(section, m.Hash, [.. m.Stats.Select(Value)]);
        var own = unique.Mods.Where(m => m.Implicit).Select(m => Roll(m, ModSection.Implicit, random)).ToList();
        var explicits = unique.Mods.Where(m => !m.Implicit).Select(m => Roll(m, ModSection.Explicit, random)).ToList();
        item = item with
        {
            Rarity = ItemRarity.Unique, Identified = identified, Corrupted = item.Corrupted || unique.Corrupted, ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100),
            VisualIdentity = unique.VisualIdentity is ushort art && art != 0 ? art : item.VisualIdentity,
            NameWords = unique.Word is uint word ? [word] : [],
            Mods = [.. own.Count > 0 ? own : item.Mods.Where(m => m.Section == ModSection.Implicit), .. explicits, .. Desecrated(unique, type, random), .. Poe2UniqueJewels.Current.Roll(unique.Name, random)],
            RequiredLevel = Math.Max(unique.Level, 1), Sockets = SocketsOf(unique, item),
            Hatching = Poe2UniqueJewels.Current.HatchOf(unique.Name) is { } hatch ? new(hatch.Kills) : null,
        };
        if (item.Sockets.Count == 0 && OwnSockets.TryGetValue(unique.Name, out int sockets) && item.Components.Contains("Sockets"))
            item = item with { Sockets = Poe2Items.AugmentSockets(sockets) };
        return Poe2ModSkills.Current.Nest(WithReflection(item, types), types);
    }

    // The augment sockets these uniques are found with. The client's tables have no number (the server says it with the item), so
    // web: poe2db.tw/us/Darkness_Enthroned and /Runeseekers_Call, "Has 2 / 5 Augment Sockets (Hidden)".
    static readonly IReadOnlyDictionary<string, int> OwnSockets = new Dictionary<string, int>(StringComparer.Ordinal)
        { ["Darkness Enthroned"] = 2, ["Runeseeker's Call"] = 5 };

    // UniqueGrantsReflection1 maps to SkillGems 1488. Earlier saves may have only the name word.
    internal const uint ReflectionGemHash = 1251456464;
    internal const int ReflectionLevel = 20;
    internal static bool IsReflectionWeapon(Item item) =>
        item is { TypeHash: 168880640, Rarity: ItemRarity.Unique } &&
        (item.Mods.Any(m => m.Hash == 61743) || item.NameWords is [2584912558u, ..]);

    // Drops and Orb of Chance share Create. Prepare the nested item even for an unidentified drop:
    // Item.Poe2Mods hides it until identification, which changes only the Identified flag.
    internal static Item WithReflection(Item item, IReadOnlyDictionary<string, Poe2Items.ItemType> types, Poe2Gems? gems = null)
    {
        if (!IsReflectionWeapon(item)) return item;
        var gem = gems?.FindHash(ReflectionGemHash);
        if (gem is not null && gem.Effect.Id != "ReflectionPlayer") return item;
        var type = types.GetValueOrDefault(gem?.Id ?? "Metadata/Items/Gems/SkillGemReflection");
        if (type is not null && type.Hash != ReflectionGemHash) return item;
        var nested = new Item(ReflectionGemHash, type?.Components ?? ["Base", "SkillGem", "Quality", "Sockets"],
            type?.VisualIdentity ?? 0)
        {
            GemExperience = gem?.ItemExperience(ReflectionLevel) ?? Poe2Gems.RegularExperience[ReflectionLevel - 1],
            Sockets = [.. Enumerable.Repeat(new ItemSocket(Poe2Items.SupportSocketColour), 5)],
        };
        return item with { InherentSkill = nested };
    }

    /// <summary>The unique named <paramref name="name"/> as an item (<see cref="Create(Unique, IReadOnlyDictionary{string, Poe2Items.ItemType}, Random, int, bool)"/>),
    /// or null for an unknown name.</summary>
    public Item? Create(string name, IReadOnlyDictionary<string, Poe2Items.ItemType> types, Random random, int itemLevel = 1,
        bool identified = true) => ByName(name) is { } u ? Create(AnyKind(u, random), types, random, itemLevel, identified) : null;

    /// <summary>The drops' unique pool (wave 71's <see cref="Poe2UniquePool"/>): every unique <see cref="Droppable"/> at
    /// any level, each as likely (no public weights), gated by <see cref="DropLevel"/> and its source; dropped unidentified.</summary>
    public Poe2UniquePool DropPool(IReadOnlyDictionary<string, Poe2Items.ItemType> types) => new(
        [.. Droppable(100, types).Select(u => new Poe2UniqueDrop(u.Name, u.Base, Weight: 1, DropLevel: DropLevel(u, types[u.Base]), 
            OnlyFrom: u.Source is { } source ? [source.Id] : Sources.GetValueOrDefault(u.Name), OnlyFromKind: u.Source?.Kind ?? Poe2UniqueSourceKind.Monster))],
        (drop, itemLevel, random) => _all.FirstOrDefault(u => u.Name == drop.Name && u.Base == drop.BaseId) is { } unique
            ? Create(AnyKind(unique, random), types, random, itemLevel, identified: false) : null) { OwnFirst = BossesOwnFirst };

    // Game_POE2_BOSS_UNIQUES=0: a boss's own uniques weigh as any other (Poe2UniquePool.OwnFirst).
    public static bool BossesOwnFirst { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_BOSS_UNIQUES") != "0";

    /// <summary>The Orb of Chance's unique for a base (wave 72's <c>UniqueRoller</c>): one of the base's uniques that the
    /// client can name (not legacy, a name word), as likely as each other, identified; null when the base has none. The orb
    /// itself puts the base's item level on it (<see cref="Poe2Crafting.Chance"/>).</summary>
    public Item? ChanceUnique(Poe2Items.ItemType type, IReadOnlyDictionary<string, Poe2Items.ItemType> types, Random random, int itemLevel = 1)
    {
        var candidates = EachOnce(ForBase(type.Id).Where(General)).ToList();
        return candidates.Count == 0 ? null : Create(AnyKind(candidates[random.Next(candidates.Count)], random), types, random, itemLevel);
    }

    /// <summary>The Omen of the Ancients' unique: "a random Unique of the same Item Class", any drop-enabled one of the
    /// class whatever its base, ignoring the item level (web:poe2wiki.net/wiki/Omen_of_the_Ancients); here every unique
    /// this client can name (not legacy, a name word) on a base of the type's class, as likely as each other (ours: the
    /// unique tiers' weights are not published); null when the class has none.</summary>
    public Item? ClassUnique(Poe2Items.ItemType type, IReadOnlyDictionary<string, Poe2Items.ItemType> types, Random random, int itemLevel)
    {
        var candidates = OfClass(type, types);
        return candidates.Count == 0 ? null : Create(AnyKind(candidates[random.Next(candidates.Count)], random), types, random, itemLevel);
    }

    /// <summary>Every base <see cref="ClassUnique"/> can come on: asked for room before one is drawn.</summary>
    public IReadOnlyList<Poe2Items.ItemType> ClassBases(Poe2Items.ItemType type, IReadOnlyDictionary<string, Poe2Items.ItemType> types) =>
        [.. OfClass(type, types).Select(u => types[u.Base]).Distinct()];

    private List<Unique> OfClass(Poe2Items.ItemType type, IReadOnlyDictionary<string, Poe2Items.ItemType> types) => type.ClassName is not { } klass ? []
        : [.. EachOnce(_all.Where(u => General(u) && types.TryGetValue(u.Base, out var b) && b.ClassName == klass))];

    /// <summary>A saved unique back (rarity 3 and its name word): the unique the word names, its art, and each saved mod
    /// that is still one of the unique's own with a value per stat (the client stops on an unknown mod or a wrong count);
    /// null when the word names no unique (the session keeps such a record out of its grids and in the save).</summary>
    public Item? Restore(Item baseItem, uint word, IEnumerable<ItemMod> saved, bool identified)
    {
        saved = [.. saved];
        // Of several kinds the one the saved modifiers are of.
        if (_all.Where(u => u.Word == word).MaxBy(u => saved.Count(m => u.Mods.Any(o => o.Hash == m.Hash))) is not { } unique) return null;
        // Each of the unique's mods once: tables written before 2026-12-25 had some twice, and so have the items saved with them.
        var mine = unique.Mods.GroupBy(m => m.Hash).ToDictionary(g => g.Key, g => g.First());
        var mods = saved.Where(m => mine.TryGetValue(m.Hash, out var u) ? u.Stats.Length == m.Values.Count : RolledOn(unique, m)).DistinctBy(m => m.Hash).ToList();
        return baseItem with
        {
            Rarity = ItemRarity.Unique, Identified = identified, NameWords = [word], Sockets = SocketsOf(unique, baseItem),
            VisualIdentity = unique.VisualIdentity is ushort art && art != 0 ? art : baseItem.VisualIdentity,
            Mods = [.. mods.Any(m => mine.GetValueOrDefault(m.Hash)?.Implicit == true) ? [] : baseItem.Mods.Where(m => m.Section == ModSection.Implicit),
                .. mods.Select(m => m with { Section = mine.GetValueOrDefault(m.Hash)?.Implicit == true ? ModSection.Implicit : ModSection.Explicit })],
        };
    }

    /// <summary>Whether <see cref="Restore"/> gives a saved mod back to the unique the word names.</summary>
    public bool Owns(uint word, ItemMod mod) =>
        ByWord(word) is { } unique && (_all.Any(u => u.Word == word && u.Mods.Any(m => m.Hash == mod.Hash && m.Stats.Length == mod.Values.Count)) || RolledOn(unique, mod));

    /// <summary>The uniques by the file; an empty table without it.</summary>
    public static Poe2Uniques Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var list = new List<Unique>();
        var skills = new Dictionary<int, string[]>();
        Poe2Items.ModRange Stat(JsonElement s)
        {
            int[]? pick = s.TryGetProperty("pick", out var p) ? [.. p.EnumerateArray().Select(v => v.GetInt32())] : null;
            if (pick is not null && s.TryGetProperty("gems", out var gems))
                foreach (var (index, names) in pick.Zip(gems.EnumerateArray())) skills[index] = [.. names.EnumerateArray().Select(n => n.GetString()!)];
            return new(s.GetProperty("id").GetString()!, s.GetProperty("min").GetInt32(), s.GetProperty("max").GetInt32(), pick);
        }
        foreach (var u in doc.RootElement.EnumerateArray())
        {
            if (u.GetProperty("base").ValueKind != JsonValueKind.String) continue;
            Poe2Items.AttributeValues? attributes = null;
            if (u.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object && a.EnumerateObject().Any())
                attributes = new(Int(a, "Str"), Int(a, "Dex"), Int(a, "Int"));
            list.Add(new(u.GetProperty("name").GetString()!, u.TryGetProperty("word", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetUInt32() : null,
                u.GetProperty("base").GetString()!,
                u.TryGetProperty("visualIdentity", out var v) && v.ValueKind == JsonValueKind.Number ? (ushort)v.GetInt32() : null,
                Str(u, "stash"), u.TryGetProperty("level", out var l) ? l.GetInt32() : 1, attributes, Str(u, "section"), Str(u, "release"),
                u.TryGetProperty("legacy", out var leg) && leg.GetBoolean(),
                Mods(u, "mods") ?? [], Int(u, "gold"), u.TryGetProperty("corrupted", out var corrupted) && corrupted.GetBoolean(), Mods(u, "wraps"), Int(u, "webAugmentSockets"), Source(u)));
        }
        AddKinds(list);
        return new(list) { SpecificSkills = skills };

        UniqueMod[]? Mods(JsonElement u, string name) => !u.TryGetProperty(name, out var mods) ? null :
                [.. mods.EnumerateArray().Select(m => new UniqueMod(m.GetProperty("id").GetString()!, (ushort)m.GetProperty("hash").GetInt32(),
                    [.. m.GetProperty("stats").EnumerateArray().Select(Stat)],
                    m.TryGetProperty("implicit", out var i) && i.GetBoolean(), Str(m, "text")))];
    }

    // "source": {"monster": MonsterVarieties Id} or {"area": WorldAreas Id}. One that cannot be read drops nowhere: a
    // restricted unique must not become a global drop.
    static Poe2UniqueSource? Source(JsonElement unique)
    {
        if (!unique.TryGetProperty("source", out var s) || s.ValueKind == JsonValueKind.Null) return null;
        var (monster, area) = s.ValueKind == JsonValueKind.Object ? (Str(s, "monster"), Str(s, "area")) : (null, null);
        return (monster, area) switch
        {
            (string id, null) => new(Poe2UniqueSourceKind.Monster, id),
            (null, string id) => new(Poe2UniqueSourceKind.Area, id),
            _ => new(Poe2UniqueSourceKind.Monster, ""),
        };
    }

    static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 0;

    static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}
