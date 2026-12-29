using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The strongboxes of a PoE2 area (poe2-items-crafting.md, "Strongboxes"): data/poe2/strongboxes.json (strongboxes.py) says which
/// kinds there are, how often an area has one and what modifiers they roll; data/poe2/monster-packs-strongbox.json their guards.
/// <list type="bullet">
/// <item>From the client: the area's chance and the chance of a further one (WorldAreaLeagueChances +0x5c, +0x60), the kinds'
/// weights and levels, the number of packs, the packs of a group, an area's group (<see cref="PickGroup"/>), the modifiers with their weights.</item>
/// <item>Inferred: the box's own rarity (the table's column _4 as weights of normal, magic, rare; the fourth, unique, is not
/// drawn), the number of its modifiers (Rarity's, as an item's), the number of items (the Strongboxes column _2) and the rarity a
/// kind adds (its chest_hidden_item_rarity_+% against the plain Strongbox's of the same levels).</item>
/// <item>Ours: the place, the model (the kind's plain one), and at most <see cref="Maximum"/> boxes.</item>
/// </list>
/// </summary>
public static class Poe2Strongboxes
{
    public const string DefaultPath = "data/poe2/strongboxes.json", PacksPath = "data/poe2/monster-packs-strongbox.json",
        VarietiesPath = "data/poe2/monster-varieties-strongbox.json";

    /// <summary>Game_POE2_STRONGBOXES=0 turns them off. The real client has opened one on 2026-12-27: five packs of guards, then the items.</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STRONGBOXES") != "0";

    /// <summary>The most an area gets (ours), and how far one stays from the arrival, the exits and other things (cells; ours).</summary>
    public const int Maximum = 3, ClearOfArrival = 60, ClearOfOthers = 15;

    public sealed record StatRange(string Stat, int Min, int Max);

    public sealed record Mod(string Id, ushort Hash, int Level, int Generation, IReadOnlyList<int> Families, IReadOnlyList<StatRange> Stats,
        IReadOnlyList<(string Tag, int Weight)> Weights)
    {
        /// <summary>Its weight on a box: the first of its tags the box has.</summary>
        public int WeightOn(IReadOnlyList<string> tags) => Weights.FirstOrDefault(w => w.Tag == "default" || tags.Contains(w.Tag)).Weight;

        /// <summary>Whether the server does all it says.</summary>
        public bool Works => Stats.All(s => Known.Contains(s.Stat));
    }

    public sealed record Kind(string Type, string Name, int Weight, int Items, int MinLevel, int MaxLevel, int MinPacks, int MaxPacks,
        IReadOnlyList<string> Tags, IReadOnlyList<Mod> Implicits)
    {
        public int HiddenRarity => Implicits.SelectMany(m => m.Stats).Where(s => s.Stat == "chest_hidden_item_rarity_+%").Sum(s => s.Min);
    }

    public sealed record AreaChance(int Chance, int Repeat, IReadOnlyList<int> Rarities)
    {
        /// <summary>The groups of guards an area's boxes call, with their weights; empty: its row names no culture.</summary>
        public IReadOnlyList<(string Group, int Weight)> Guards { get; init; } = [];
    }

    public sealed record Table(IReadOnlyList<Kind> Kinds, IReadOnlyDictionary<string, AreaChance> Areas, IReadOnlyList<Mod> Mods,
        IReadOnlyDictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>> Groups)
    {
        public static readonly Table Empty = new([], new Dictionary<string, AreaChance>(), [], new Dictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>>());
    }

    const string Quantity = "chest_item_quantity_+%_final_from_mod", Rarity = "chest_item_rarity_+%_final_from_mod",
        ItemLevel = "chest_dropped_item_level_+", Identified = "chest_items_drop_identified", Runes = "drop_additional_runes",
        NormalPacks = "number_of_additional_normal_packs_to_summon", MagicPacks = "number_of_additional_magic_packs_to_summon",
        RarePacks = "number_of_additional_rare_packs_to_summon";

    /// <summary>"of Monstrous Bounty": the guards' effectiveness (<see cref="Poe2MonsterEffectiveness"/>).</summary>
    public const string Potency = "strongbox_monster_potency_+%";

    static readonly HashSet<string> Known =
        [Potency, Quantity, Rarity, ItemLevel, Identified, Runes, NormalPacks, MagicPacks, RarePacks, "chest_delay_drops_until_daemons_finish"];

    /// <summary>One pack of guards: its rarity, its members' varieties, and as the how manieth additional pack of its rarity it comes
    /// (0: one of the box's own).</summary>
    public sealed record Guards(MonsterRarity Rarity, IReadOnlyList<string> Members, int Extra = 0);

    /// <summary>A strongbox in an area: everything drawn when the area was made, the same at every entry. <paramref name="Drawn"/>
    /// has every pack its modifiers could ever call, so that a currency changes only which of them come (<see cref="Packs"/>).</summary>
    public sealed record Placed(int Number, Kind Kind, int X, int Y, byte Rarity, IReadOnlyList<ItemMod> Mods,
        IReadOnlyDictionary<string, int> Stats, string Group, IReadOnlyList<Guards> Drawn, int KindRarity)
    {
        /// <summary>The packs its opening calls, with its modifiers of now.</summary>
        public IReadOnlyList<Guards> Packs => [.. Drawn.Where(Calls)];
        public bool Calls(Guards pack) => pack.Extra <= Stat(PacksOf(pack.Rarity));
        public int Stat(string id) => Stats.GetValueOrDefault(id);
        public int ItemQuantity => Stat(Quantity);
        public int ItemRarity => Poe2ItemFind.Together(1, KindRarity, Stat(Poe2Strongboxes.Rarity));
        public int ItemLevelBonus => Stat(ItemLevel);
        public bool DropsIdentified => Stat(Identified) != 0;
        public int AdditionalRunes => Stat(Runes);
    }

    static string PacksOf(MonsterRarity rarity) => rarity switch { MonsterRarity.Magic => MagicPacks, MonsterRarity.Rare => RarePacks, _ => NormalPacks };

    /// <summary>What a connection leaves of a box somebody has used: the guards killed (by their number in the box), whether its
    /// items have come out, whether it is open at all, the box as currency left it, whether it has had its additional opening
    /// (a Cryptic Key, an Omen of Secret Compartments), and whether that is still to come.</summary>
    public sealed record State(int Box, IReadOnlyList<int> Killed, bool Done, bool Opened = true, Placed? Now = null, bool Keyed = false, bool Again = false);

    public static Table Load(string path = DefaultPath, string packsPath = PacksPath)
    {
        if (!File.Exists(path)) return Table.Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        return new([.. root.GetProperty("boxes").EnumerateArray().Select(b => new Kind(b.GetProperty("type").GetString()!, b.GetProperty("name").GetString()!,
                b.GetProperty("weight").GetInt32(), b.GetProperty("items").GetInt32(), b.GetProperty("minLevel").GetInt32(), b.GetProperty("maxLevel").GetInt32(),
                b.GetProperty("packs")[0].GetInt32(), b.GetProperty("packs")[1].GetInt32(),
                [.. b.GetProperty("tags").EnumerateArray().Select(t => t.GetString()!)], [.. b.GetProperty("implicits").EnumerateArray().Select(ReadMod)]))],
            root.GetProperty("areas").EnumerateObject().ToDictionary(a => a.Name, a => new AreaChance(a.Value.GetProperty("chance").GetInt32(),
                a.Value.GetProperty("repeat").GetInt32(), [.. a.Value.GetProperty("rarities").EnumerateArray().Select(r => r.GetInt32())])
                { Guards = a.Value.TryGetProperty("guards", out var guards) ? [.. guards.EnumerateArray().Select(g => (g[0].GetString()!, g[1].GetInt32()))] : [] }),
            [.. root.GetProperty("mods").EnumerateArray().Select(ReadMod)], Poe2MonsterPacks.Load(packsPath));
    }

    static Mod ReadMod(JsonElement m) => new(m.GetProperty("id").GetString()!, m.GetProperty("hash").GetUInt16(), m.GetProperty("level").GetInt32(),
        m.GetProperty("generation").GetInt32(), [.. m.GetProperty("families").EnumerateArray().Select(f => f.GetInt32())],
        [.. m.GetProperty("stats").EnumerateArray().Select(s => new StatRange(s[0].GetString()!, s[1].GetInt32(), s[2].GetInt32()))],
        [.. m.GetProperty("weights").EnumerateArray().Select(w => (w[0].GetString()!, w[1].GetInt32()))]);

    /// <summary>The groups with only the members <paramref name="works"/> knows (a variety the server can write, with an attack); a
    /// pack or a group with none left is gone. What was left out goes to <paramref name="leftOut"/>.</summary>
    public static Table WithWorking(Table table, Func<string, bool> works, List<string>? leftOut = null)
    {
        var groups = new Dictionary<string, IReadOnlyList<Poe2MonsterPacks.Pack>>();
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        bool Has(string variety) => works(variety) || !missing.Add(variety) && false;
        foreach (var (group, packs) in table.Groups)
        {
            List<Poe2MonsterPacks.Pack> kept = [];
            foreach (var p in packs)
            {
                var pack = p with
                {
                    Entries = [.. p.Entries.Where(e => Has(e.Variety))],
                    Leader = p.Leader is { } l && l.Varieties.Where(Has).ToList() is { Count: > 0 } led ? l with { Varieties = led } : null,
                    Additional = p.Additional is { } more ? [.. more.Where(a => Has(a.Variety))] : null,
                };
                if (p.Max > 0 ? pack.Entries.Count > 0 : pack.Additional is { Count: > 0 }) kept.Add(pack);
            }
            if (kept.Count > 0) groups[group] = kept; else leftOut?.Add($"group {group}");
        }
        leftOut?.AddRange(missing);
        return table with { Groups = groups };
    }

    /// <summary>Env <c>Game_POE2_STRONGBOX_CULTURE</c>, on unless "0" (then any group, each as likely): <see cref="PickGroup"/>.</summary>
    public static bool ByCulture { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_STRONGBOX_CULTURE") != "0";

    /// <summary>Which group of packs guards a box: that of the area's culture (strongboxes.py: WorldAreas' ContentCultures rows with their weights,
    /// whose last number is the group), as all three boxes recorded on the official server (levels 8, 9 and 12, 28 Dec, 1.0.1) had the Ezomytes'
    /// skeletons, ghouls and stalkers. Where the area names none, or no group of it is left, any, each as likely (ours).</summary>
    static string PickGroup(Table table, AreaChance? area, Random random)
    {
        if (ByCulture && area?.Guards.Where(g => g.Weight > 0 && table.Groups.ContainsKey(g.Group)).ToList() is { Count: > 0 } own)
            return Weighted(own, g => g.Weight, random).Group;
        var groups = table.Groups.Keys.Order(StringComparer.Ordinal).ToList();
        return groups[random.Next(groups.Count)];
    }

    /// <summary>The strongboxes of a new area.</summary>
    public static IReadOnlyList<Placed> InArea(Table table, string area, int level, Func<int, int, bool> walkable, int width, int height,
        IReadOnlyList<(int X, int Y)> clear, IReadOnlyList<(int X, int Y)> taken, Random random)
    {
        if (table.Groups.Count == 0 || width <= 0 || height <= 0 || !table.Areas.TryGetValue(area, out var chance)) return [];
        var placed = new List<Placed>();
        for (int percent = chance.Chance; placed.Count < Maximum && random.Next(100) < percent; percent = chance.Repeat)
        {
            if (Spot(walkable, width, height, clear, [.. taken, .. placed.Select(p => (p.X, p.Y))], random) is not { } at) break;
            if (Roll(table, level, chance.Rarities, at, placed.Count, random, chance) is not { } box) break;
            placed.Add(box);
        }
        return placed;
    }

    /// <summary>One strongbox for an area level; <paramref name="area"/>: whose guards it calls.</summary>
    public static Placed? Roll(Table table, int level, IReadOnlyList<int> rarities, (int X, int Y) at, int number, Random random, AreaChance? area = null)
    {
        var kinds = table.Kinds.Where(k => level >= k.MinLevel && level <= k.MaxLevel).ToList();
        if (kinds.Count == 0 || table.Groups.Count == 0) return null;
        var kind = Weighted(kinds, k => k.Weight, random)!;
        byte rarity = (byte)Weighted([0, 1, 2], r => r < rarities.Count ? rarities[r] : 0, random);
        var (mods, stats) = RollMods(table, kind, rarity, level, random);
        string group = PickGroup(table, area, random);
        var rows = table.Groups[group];
        List<Guards> packs = [];
        void Add(int count, MonsterRarity of, bool extra)
        {
            for (int i = 0; i < count; i++)
                if (Poe2MonsterPacks.Members(rows[random.Next(rows.Count)], random, Poe2MonsterPacks.Salt(at, packs.Count)) is { Count: > 0 } members) packs.Add(new(of, members, extra ? i + 1 : 0));
        }
        Add(random.Next(kind.MinPacks, kind.MaxPacks + 1), MonsterRarity.Normal, false);
        // As many as a modifier of this level can add, also on a box that has none: a currency may bring it.
        foreach (var of in new[] { MonsterRarity.Normal, MonsterRarity.Magic, MonsterRarity.Rare })
            Add(table.Mods.Where(m => m.Works && m.Level <= level && m.WeightOn(kind.Tags) > 0).SelectMany(m => m.Stats).Where(s => s.Stat == PacksOf(of))
                .Select(s => s.Max).DefaultIfEmpty(0).Max(), of, true);
        var plain = kinds.Where(k => k.Tags.Contains("basic_strongbox")).Select(k => k.HiddenRarity).DefaultIfEmpty(kind.HiddenRarity).Min();
        int own = Math.Max(0, (int)Math.Round((100.0 + kind.HiddenRarity) / (100 + plain) * 100 - 100));
        return new(number, kind, at.X, at.Y, rarity, mods, stats, group, packs, own);
    }

    // The explicit modifiers as an item's of the rarity: 1-2 for magic, 4-6 for rare, at most 1 or 3 of a side, one of a family; only
    // those whose every stat the server carries out.
    static (IReadOnlyList<ItemMod> Mods, IReadOnlyDictionary<string, int> Stats) RollMods(Table table, Kind kind, byte rarity, int level, Random random)
    {
        List<ItemMod> implicits = [];
        foreach (var m in kind.Implicits)
            if (m.Stats.All(s => !s.Stat.StartsWith("chest_hidden", StringComparison.Ordinal) && !s.Stat.StartsWith("chest_drop_", StringComparison.Ordinal)))
                implicits.Add(new(ModSection.Implicit, m.Hash, [.. m.Stats.Select(s => s.Min)]));
        List<(Mod Mod, int[] Values)> chosen = [];
        if (rarity > 0)
            for (int want = rarity == 1 ? random.Next(1, 3) : random.Next(4, 7); chosen.Count < want && Another(table, kind, rarity, level, 0, chosen, random) is { } mod;) chosen.Add(mod);
        return Together(implicits, chosen);
    }

    // One more modifier the box has room for, with its values.
    static (Mod Mod, int[] Values)? Another(Table table, Kind kind, byte rarity, int level, int minimum, List<(Mod Mod, int[] Values)> have, Random random)
    {
        int side = rarity == 1 ? 1 : 3;
        var open = table.Mods.Where(m => m.Works && m.Level <= level && m.Level >= minimum && m.WeightOn(kind.Tags) > 0
            && have.Count(c => c.Mod.Generation == m.Generation) < side && !have.Any(c => c.Mod.Families.Intersect(m.Families).Any())).ToList();
        return Weighted(open, m => m.WeightOn(kind.Tags), random) is { } mod ? (mod, Values(mod, random)) : null;
    }

    static int[] Values(Mod mod, Random random) => [.. mod.Stats.Select(s => random.Next(s.Min, s.Max + 1))];

    static (IReadOnlyList<ItemMod> Mods, IReadOnlyDictionary<string, int> Stats) Together(IEnumerable<ItemMod> implicits, IEnumerable<(Mod Mod, int[] Values)> chosen)
    {
        var stats = new Dictionary<string, int>();
        List<ItemMod> mods = [.. implicits];
        foreach (var (m, values) in chosen.OrderBy(c => c.Mod.Generation))
        {
            for (int i = 0; i < values.Length; i++) stats[m.Stats[i].Stat] = stats.GetValueOrDefault(m.Stats[i].Stat) + values[i];
            mods.Add(new(ModSection.Explicit, m.Hash, values));
        }
        return (mods, stats);
    }

    public const string CrypticKey = "Metadata/Items/Currency/StrongboxKey", OmenOfSecretCompartments = "OmenStrongboxOpenableAgain";

    /// <summary>What a currency makes of a closed box, or null and why not. Which currencies work on one, and on which rarity, are the
    /// client's own checks of a use on an object (0x142155e90 and its callers; the actions are registered from 0x14003e5f0 on). What
    /// each does is its text's, by the box's own modifiers and an item's numbers (inferred). A Vaal Orb is among them, but no source
    /// says what it does to a box: refused.</summary>
    public static Placed? Use(Table table, Placed box, string currency, int minimum, int level, Random random, out string why)
    {
        const string NoneLeft = "no modifier is left for it";
        why = "";
        var have = box.Mods.Where(m => m.Section == ModSection.Explicit)
            .Select(m => (Mod: table.Mods.FirstOrDefault(t => t.Hash == m.Hash), Values: m.Values.ToArray())).Where(m => m.Mod is not null).Select(m => (Mod: m.Mod!, m.Values)).ToList();
        byte rarity = box.Rarity;
        bool More(byte of) { if (Another(table, box.Kind, of, level, minimum, have, random) is not { } mod) return false; have.Add(mod); rarity = of; return true; }
        switch (currency.Length > 0 && currency[^1] is '2' or '3' ? currency[..^1] : currency)
        {
            case Poe2Currency.ScrollOfWisdom: why = "it is identified"; return null;
            case Poe2Crafting.VaalOrb: why = "what it does to a strongbox is not known"; return null;
            case Poe2Currency.OrbOfTransmutation:
                if (rarity != 0) { why = "it is not normal"; return null; }
                if (!More(1)) { why = NoneLeft; return null; }
                break;
            case Poe2Currency.OrbOfAugmentation:
                if (rarity != 1) { why = "it is not magic"; return null; }
                if (!More(1)) { why = NoneLeft; return null; }
                break;
            case Poe2Crafting.RegalOrb:
                if (rarity != 1) { why = "it is not magic"; return null; }
                if (!More(2)) { why = NoneLeft; return null; }
                break;
            case Poe2Crafting.OrbOfAlchemy:
                if (rarity > 1) { why = "it is not normal or magic"; return null; }
                have.Clear();
                while (have.Count < 4 && More(2)) { }
                if (have.Count == 0) { why = NoneLeft; return null; }
                break;
            case Poe2Crafting.ExaltedOrb:
                if (rarity != 2) { why = "it is not rare"; return null; }
                if (!More(2)) { why = NoneLeft; return null; }
                break;
            case Poe2Crafting.ChaosOrb:
                if (rarity != 2) { why = "it is not rare"; return null; }
                if (have.Count > 0) have.RemoveAt(random.Next(have.Count));
                if (!More(2)) { why = NoneLeft; return null; }
                break;
            case Poe2Crafting.OrbOfAnnulment:
                if (rarity == 0 || have.Count == 0) { why = "it has no modifier"; return null; }
                have.RemoveAt(random.Next(have.Count));
                break;
            case Poe2Crafting.DivineOrb:
                if (rarity == 0 || have.Count == 0) { why = "it has no modifier"; return null; }
                have = [.. have.Select(m => (m.Mod, Values(m.Mod, random)))];
                break;
            default: why = "it is not for strongboxes"; return null;
        }
        var (mods, stats) = Together(box.Mods.Where(m => m.Section != ModSection.Explicit), have);
        return box with { Rarity = rarity, Mods = mods, Stats = stats };
    }

    /// <summary>The chest object with the box as it is now.</summary>
    public static ChestObjectPoe2 Shown(ChestObjectPoe2 chest, Placed box) => chest with { Strongbox = box, Rarity = box.Rarity, Mods = Shown(box) };

    /// <summary>The box as the client's object. Its implicit names the number of packs that were drawn.</summary>
    public static ChestObjectPoe2? ObjectOf(Placed box, Poe2Chests.Table chests) =>
        chests.Types.GetValueOrDefault(box.Kind.Type) is { } type && Poe2Chests.Writable(type)
            ? Poe2Chests.Of(type, box.X, box.Y, 0, null, box.Rarity) with { Strongbox = box, SendRarity = true, Mods = Shown(box) } : null;

    static IReadOnlyList<ItemMod> Shown(Placed box)
    {
        var packs = box.Kind.Implicits.First(m => m.Stats.Any(s => s.Stat == "number_of_packs_to_summon"));
        int at = packs.Stats.ToList().FindIndex(s => s.Stat == "number_of_packs_to_summon"), own = box.Drawn.Count(p => p.Extra == 0);
        return [.. box.Mods.Select(m => m.Hash == packs.Hash ? m with { Values = [.. m.Values.Select((v, i) => i == at ? own : v)] } : m)];
    }

    /// <summary>What a kind's items are (its tag); null for any. By the client's own words for the kinds (KeywordPopups).</summary>
    public static Func<Poe2Items.ItemType, bool>? GearOf(Kind kind) =>
        kind.Tags.Contains("martial_strongbox") ? t => MartialClasses.Contains(t.ClassName ?? "")
        : kind.Tags.Contains("armourer_strongbox") ? t => ArmourClasses.Contains(t.ClassName ?? "")
        : kind.Tags.Contains("caster_strongbox") ? t => CasterClasses.Contains(t.ClassName ?? "")
        : kind.Tags.Contains("jeweller_strongbox") ? t => t.ClassName is "Ring" or "Amulet" : null;

    public static Poe2Drops.Kind? OnlyOf(Kind kind) => GearOf(kind) is not null ? Poe2Drops.Kind.Gear
        : kind.Tags.Contains("currency_strongbox") ? Poe2Drops.Kind.Currency : kind.Tags.Contains("waystone_strongbox") ? Poe2Drops.Kind.Waystone : null;

    static readonly HashSet<string> CasterClasses = ["Wand", "Staff", "Sceptre", "Focus"],
        ArmourClasses = ["Helmet", "Body Armour", "Gloves", "Boots", "Buckler", "Targe", "CrestShield", "TowerShield"],
        MartialClasses = ["Bow", "Crossbow", "Quiver", "One Hand Mace", "Two Hand Mace", "One Hand Sword", "Two Hand Sword", "One Hand Axe", "Two Hand Axe",
            "Spear", "Flail", "Warstaff", "Claw", "Dagger", "Talisman"];

    static T? Weighted<T>(IReadOnlyList<T> of, Func<T, int> weight, Random random)
    {
        int total = of.Sum(o => Math.Max(0, weight(o)));
        if (total <= 0) return default;
        int at = random.Next(total);
        foreach (var o in of) if ((at -= Math.Max(0, weight(o))) < 0) return o;
        return default;
    }

    internal static (int X, int Y)? Spot(Func<int, int, bool> walkable, int width, int height, IReadOnlyList<(int X, int Y)> clear,
        IReadOnlyList<(int X, int Y)> taken, Random random, int room = 4)
    {
        for (int tries = 0; tries < 2000; tries++)
        {
            var c = (X: random.Next(width), Y: random.Next(height));
            bool open = true;
            for (int dx = -room; dx <= room && open; dx++)
                for (int dy = -room; dy <= room && open; dy++) open = walkable(c.X + dx, c.Y + dy);
            if (open && !clear.Any(p => Near(p, c, ClearOfArrival)) && !taken.Any(p => Near(p, c, ClearOfOthers))) return c;
        }
        return null;
    }

    static bool Near((int X, int Y) a, (int X, int Y) b, int distance) => Math.Abs(a.X - b.X) < distance && Math.Abs(a.Y - b.Y) < distance;
}
