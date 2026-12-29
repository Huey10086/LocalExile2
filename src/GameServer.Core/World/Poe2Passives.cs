using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>
/// The PoE2 passive skill tree's nodes (PORTING-POE2.md, wave 28), from data/poe2/passives.json
/// (scripts/re/poe2/passives.py): by PassiveSkillGraphId, the id the client allocates (C→S 0x3c) and the server lists
/// (S→C 0x3a), with the stats each grants. An attribute node ("Attribute", +5 to an attribute of the player's choice)
/// carries no stat of its own: the client sends the chosen generic node (generic_attribute_strength ...) with the
/// allocation, and that node's stat counts instead. With it, what a refund costs in gold at each level
/// (data/poe2/gold-respec-prices.json, GoldRespecPrices.datc64).
/// </summary>
public sealed class Poe2Passives
{
    /// <param name="Choices">The nodes it must be allocated as one of (PassiveSkillVariants of its VariantType), null for
    /// none.</param>
    /// <param name="AttributeChoices">The choices it adds to every attribute node's (Traveller's Wisdom), null for none.</param>
    /// <param name="GrantedGem">The BaseItemTypes Id of the gem whose skill the node grants (GrantedSkill), null for none.</param>
    public sealed record Node(ushort GraphId, string Id, string Name, IReadOnlyList<(string Id, uint Key, int Value)> Stats,
        int Points = 0, bool Attribute = false, bool Keystone = false, bool Notable = false,
        IReadOnlyList<ushort>? Choices = null, IReadOnlyList<ushort>? AttributeChoices = null,
        bool JewelSocket = false, string? GrantedGem = null);

    public const string DefaultPath = "data/poe2/passives.json", DefaultPricesPath = "data/poe2/gold-respec-prices.json",
        FlatDamageFile = "flat-physical-damage.json";

    readonly IReadOnlyDictionary<ushort, Node> _nodes;
    readonly IReadOnlyList<int> _respecPrices;
    readonly Lazy<Dictionary<string, uint>> _keys;

    /// <param name="respecPrices">The gold a refund of one node costs, by level from 1.</param>
    public Poe2Passives(IReadOnlyDictionary<ushort, Node> nodes, IReadOnlyList<int>? respecPrices = null) =>
        (_nodes, _respecPrices, HasChoices, _keys) = (nodes, respecPrices ?? [], nodes.Values.Any(n => n.Choices is not null),
            new(() => nodes.Values.SelectMany(n => n.Stats).DistinctBy(s => s.Id).ToDictionary(s => s.Id, s => s.Key)));

    public static readonly Poe2Passives Empty = new(new Dictionary<ushort, Node>());

    public int Count => _nodes.Count;

    public Node? Find(ushort graphId) => _nodes.GetValueOrDefault(graphId);

    /// <summary>Whether the nodes' choices are known (a passives.json from before them has none).</summary>
    public bool HasChoices { get; }

    /// <summary>The gold a refund of one node costs at <paramref name="level"/> (clamped to the table); 0 without the
    /// table, so refunds are free.</summary>
    public int RefundCost(int level) => _respecPrices.Count == 0 ? 0 : _respecPrices[Math.Clamp(level, 1, _respecPrices.Count) - 1];

    /// <summary>The tables of <paramref name="path"/> and <paramref name="pricesPath"/>; a missing file leaves its
    /// table empty (<see cref="Empty"/> without both).</summary>
    public static Poe2Passives Load(string path = DefaultPath, string pricesPath = DefaultPricesPath)
    {
        var table = LoadTree(path, pricesPath);
        return ReferenceEquals(table, Empty) ? table
            : new(table._nodes, table._respecPrices) { FlatPhysicalDamage = LoadDamage(Path.Combine(Path.GetDirectoryName(path) ?? "", FlatDamageFile)) };
    }

    /// <summary>The client's flat physical damage of a skill by its level from 1 (FlatPhysicalDamageValues, flat-physical-damage.json
    /// beside the nodes), what Hollow Palm Technique hits with; empty without the file.</summary>
    public IReadOnlyList<(int Minimum, int Maximum)> FlatPhysicalDamage { get; init; } = [];

    static IReadOnlyList<(int, int)> LoadDamage(string path)
    {
        if (!File.Exists(path)) return [];
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return [.. doc.RootElement.EnumerateArray().OrderBy(e => e[0].GetInt32()).Select(e => (e[1].GetInt32(), e[2].GetInt32()))];
    }

    static Poe2Passives LoadTree(string path, string pricesPath)
    {
        var prices = LoadPrices(pricesPath);
        if (!File.Exists(path)) return prices.Count == 0 ? Empty : new(new Dictionary<ushort, Node>(), prices);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var nodes = new Dictionary<ushort, Node>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            ushort id = (ushort)e.GetProperty("graphId").GetUInt32();
            var stats = e.TryGetProperty("stats", out var list)
                ? list.EnumerateArray().Select(s => (s[0].GetString() ?? "", s[1].GetUInt32(), s[2].GetInt32())).ToList() : [];
            nodes.TryAdd(id, new Node(id, e.GetProperty("id").GetString() ?? "", e.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                stats, e.TryGetProperty("points", out var p) ? p.GetInt32() : 0, Flag(e, "attribute"), Flag(e, "keystone"), Flag(e, "notable"),
                GraphIds(e, "choices"), GraphIds(e, "attributeChoices"), Flag(e, "jewelSocket"),
                e.TryGetProperty("grantedGem", out var gem) ? gem.GetString() : null));
        }
        return new(nodes, prices);
    }

    static IReadOnlyList<int> LoadPrices(string path)
    {
        if (!File.Exists(path)) return [];
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return [.. doc.RootElement.EnumerateArray().OrderBy(e => e[0].GetInt32()).Select(e => e[1].GetInt32())];
    }

    static IReadOnlyList<ushort>? GraphIds(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? [.. v.EnumerateArray().Select(g => (ushort)g.GetUInt32())] : null;

    static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>An allocation as the character record and the wire keep it: the node in the low 16 bits, the chosen
    /// attribute node (0 for none) in the high 16.</summary>
    public static int Encode(ushort node, ushort choice) => node | choice << 16;

    public static (ushort Node, ushort Choice) Decode(int allocation) => ((ushort)allocation, (ushort)(allocation >> 16));

    /// <summary>The lowest PassiveSkillGraphId (4): a saved entry whose low 16 bits are below it is not a node but a
    /// record of the wave 101 rules (<see cref="EncodeWeaponSet"/>, <see cref="EncodeAscendancy"/>), so the save keeps
    /// them without a new field (Auth sorts and dedupes the list).</summary>
    public const ushort FirstGraphId = 4;

    /// <summary>Whether a saved entry is a rules record rather than a node.</summary>
    public static bool IsRecord(int saved) => (ushort)saved < FirstGraphId;

    /// <summary>The record "node is on weapon set <paramref name="set"/>" (1 to 3; the low 16 bits the set, the high the
    /// node).</summary>
    public static int EncodeWeaponSet(ushort node, byte set) => Math.Clamp(set, (byte)1, (byte)3) | node << 16;

    /// <summary>The record of the character's ascendancy: the low 16 bits 0, the high its ClassNo (1 to 7).</summary>
    public static int EncodeAscendancy(byte classNo) => classNo << 16;

    /// <summary>A save split into its nodes (node → choice), their weapon sets (node → 1..3) and the ascendancy's ClassNo.</summary>
    public static (SortedDictionary<ushort, ushort> Nodes, Dictionary<ushort, byte> Sets, byte Ascendancy) Split(IEnumerable<int>? saved)
    {
        var nodes = new SortedDictionary<ushort, ushort>();
        var sets = new Dictionary<ushort, byte>();
        byte ascendancy = 0;
        foreach (int s in saved ?? [])
        {
            var (low, high) = Decode(s);
            if (low >= FirstGraphId) nodes[low] = high;
            else if (low == 0) ascendancy = (byte)Math.Min(high, (ushort)7);
            else sets[high] = (byte)low;
        }
        foreach (ushort orphan in sets.Keys.Where(n => !nodes.ContainsKey(n)).ToList()) sets.Remove(orphan);
        return (nodes, sets, ascendancy);
    }

    /// <summary>The stats of a save (<see cref="Split"/>) with weapon set <paramref name="activeSet"/> (0 or 1, the
    /// player's) in use: the main tree's nodes and the active set's (set byte <paramref name="activeSet"/> + 1), a node with an
    /// override for the character's ascendancy or class as that (<see cref="Poe2PassiveTree.EffectOf"/>, with <paramref name="tree"/>).</summary>
    public IEnumerable<(string Id, uint Key, int Value)> ModifiersOf(IEnumerable<int>? saved, int activeSet = 0,
        Poe2PassiveTree? tree = null, int characterRow = 0)
    {
        var (nodes, sets, ascendancy) = Split(saved);
        return Modifiers(nodes.Where(n => !sets.TryGetValue(n.Key, out byte s) || s == activeSet + 1)
            .Select(n => (n.Key, n.Value)), tree, grantedBy: tree is null ? null : n => tree.EffectOf(n, characterRow, ascendancy));
    }

    /// <summary>Whether an allocated node is a Small Passive Skill (KeywordPopups SmallPassive: "Passives that are not Notables,
    /// Keystones, Ascendancy Passive Skills or Passive Skills where you can select an Attribute").</summary>
    public bool IsSmall(ushort node, Poe2PassiveTree tree) =>
        Find(node) is { Keystone: false, Notable: false, Attribute: false, JewelSocket: false } && tree.Find(node) is { Ascendancy: null };

    /// <summary>Hulking Form, "{0}% increased effect of Small Passive Skills", of these allocations.</summary>
    /// <param name="grantedBy">As in <see cref="Modifiers"/>.</param>
    public int SmallEffect(IEnumerable<(ushort Node, ushort Choice)> allocations, Func<ushort, ushort>? grantedBy = null) =>
        allocations.Sum(a => a.Node < FirstGraphId ? 0 : Effective(grantedBy?.Invoke(a.Node) ?? a.Node, a.Choice)?.Stats.Where(s => s.Id == "small_passives_effect_+%").Sum(s => s.Value) ?? 0);

    // What the node Hulking Form itself gives (50 %).
    int HulkingForm => _nodes.Values.SelectMany(n => n.Stats).FirstOrDefault(s => s.Id == "small_passives_effect_+%").Value;

    /// <summary>The node an allocation counts as: the chosen one, or itself.</summary>
    public Node? Effective(ushort node, ushort choice) => choice != 0 && Find(choice) is { } chosen ? chosen : Find(node);

    /// <summary>The stats these allocations grant: each node's, or for a node allocated with a choice the chosen
    /// node's. Unknown nodes and rules records (<see cref="IsRecord"/>) grant nothing.</summary>
    /// <remarks>With <paramref name="tree"/> the small ones' values grow by <see cref="SmallEffect"/>. The client adds what
    /// <paramref name="jewels"/> do to a node to that same effect, and what they make it grant to its own stats first; then each stat
    /// that can be scaled grows, the part towards 0 (0x1422b9510, 0x1422bbba0).</remarks>
    /// <param name="grantedBy">The node whose stats a node grants (<see cref="Poe2PassiveTree.EffectOf"/>), itself without. Whether a
    /// node is small and what a jewel does to it go by the node itself, as a timeless jewel reads its kind (0x1422e2955); for Hulking
    /// Form and the radius jewels that is inferred.</param>
    public IEnumerable<(string Id, uint Key, int Value)> Modifiers(IEnumerable<(ushort Node, ushort Choice)> allocations, Poe2PassiveTree? tree = null,
        JewelEffects? jewels = null, Func<ushort, ushort>? grantedBy = null)
    {
        allocations = [.. allocations];
        int effect = tree is null || !Poe2PassiveStats.Enabled ? 0 : SmallEffect(allocations, grantedBy);
        if (tree is not null && Poe2PassiveStats.Enabled && jewels is not null)
        {
            // A Prospero's Coin's: a number of its own in 1.0.0. 1.0.1's coin says has_hulking_form: the node's own effect, which one who
            // has the node already does not get twice (inferred from the stat's name).
            var coins = jewels.Added.Values.SelectMany(a => a).ToList();
            effect += coins.Where(s => s.Id == "small_passives_effect_+%").Sum(s => s.Value);
            if (effect == 0 && coins.Any(s => s.Id == "has_hulking_form" && s.Value != 0)) effect = HulkingForm;
        }
        foreach (var (node, choice) in allocations)
        {
            if (node < FirstGraphId || jewels?.Nothing.Contains(node) == true) continue;
            IEnumerable<(string Id, uint Key, int Value)> stats = jewels?.Instead.GetValueOrDefault(node)
                ?? Effective(grantedBy?.Invoke(node) ?? node, choice)?.Stats ?? [];
            if (jewels?.Added.GetValueOrDefault(node) is { } added) stats = stats.Concat(added);
            if (jewels?.Transformed.GetValueOrDefault(node) is { } turned)
                stats = stats.Select(s => turned.TryGetValue(s.Id, out var to) ? (to.Id, to.Key, s.Value) : s);
            int more = (effect != 0 && IsSmall(node, tree!) ? effect : 0) + (jewels?.Effect.GetValueOrDefault(node) ?? 0);
            if (more != 0)
                stats = stats.GroupBy(s => s.Id).Select(g => (g.Key, g.First().Key, tree!.Jewels.Grown(g.Key, g.Sum(s => s.Value), more)));
            foreach (var s in stats) yield return s;
        }
    }

    /// <summary>What the jewels in the tree do to its nodes: the increased effect of each, and the stats they make it grant.</summary>
    public sealed class JewelEffects
    {
        public Dictionary<ushort, int> Effect { get; } = [];
        public Dictionary<ushort, List<(string Id, uint Key, int Value)>> Added { get; } = [];
        /// <summary>What a conquered node grants in the place of its own stats (Poe2TimelessJewels).</summary>
        public Dictionary<ushort, IReadOnlyList<(string Id, uint Key, int Value)>> Instead { get; } = [];
        /// <summary>The nodes that grant nothing, not what a jewel adds to them either (0x1422b9575, 0x1422b9712).</summary>
        public HashSet<ushort> Nothing { get; } = [];

        /// <summary>The stats of a node that count as another; what the first jewel turned stays (inferred).</summary>
        public Dictionary<ushort, Dictionary<string, (string Id, uint Key)>> Transformed { get; } = [];

        public void Transform(ushort node, IEnumerable<string> from, string to, uint key)
        {
            if (!Transformed.TryGetValue(node, out var turned)) Transformed[node] = turned = [];
            foreach (string stat in from) turned.TryAdd(stat, (to, key));
        }

        public void Raise(ushort node, int percent)
        {
            if (percent != 0) Effect[node] = Effect.GetValueOrDefault(node) + percent;
        }

        public void Add(ushort node, string stat, uint key, int value)
        {
            if (!Added.TryGetValue(node, out var list)) Added[node] = list = [];
            list.Add((stat, key, value));
        }
    }

    /// <summary>The key a stat goes to the client under, as the nodes have it; 0 for a stat no node grants.</summary>
    public uint KeyOf(string stat) => _keys.Value.GetValueOrDefault(stat);
}
