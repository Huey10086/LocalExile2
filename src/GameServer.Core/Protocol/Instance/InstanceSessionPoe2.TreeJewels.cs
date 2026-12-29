using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

// Jewels in the passive tree's sockets (Agents/docs/poe2-passive-tree.md, "Jewel sockets"): the inventory PassiveJewels1, whose
// cell x is the PassiveJewelSlots row. The client moves them with the grid messages of every other inventory.
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The Inventories row PassiveJewels1.</summary>
    public const byte TreeJewelRow = 23;

    internal readonly Poe2Inventory _treeJewels = new(InstanceInventoriesPoe2.InventoryId(TreeJewelRow),
        InstanceInventoriesPoe2.PlayerDefaults.First(s => s.Row == TreeJewelRow).Width, 1);

    /// <summary>The jewels in the tree, each at the cell of its socket.</summary>
    public IReadOnlyList<Poe2Inventory.Entry> TreeJewels { get { lock (_lock) return [.. _treeJewels.Items]; } }

    private Dictionary<string, int> JewelStats(Item jewel, Poe2Items.ItemType type) =>
        Poe2ItemProperties.Stats(jewel, type, _modTable, Poe2Uniques.Current).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.Sum(s => s.Value));

    private static string? UniqueName(Item item) =>
        item is { Rarity: ItemRarity.Unique, Identified: true, NameWords: [uint word, ..] } ? Poe2Uniques.Current.ByWord(word)?.Name : null;

    // The client's check for a jewel over a socket (0x140b15880): an allocated one, a rarity it takes, and how many of its kind the
    // tree may hold, the jewel it replaces not counted. The character's level is the server's own rule, as for worn items.
    internal bool TreeSocketTakes(Item jewel, uint cell, int level = 0)
    {
        if (_itemTypesByHash.GetValueOrDefault(jewel.TypeHash) is not { } type || !Poe2Items.IsJewel(type)) return false;
        var slots = _passiveTree.Jewels.Slots;
        if (cell >= slots.Count || !_passives.ContainsKey(slots[(int)cell].Node) || !slots[(int)cell].Takes((int)jewel.Rarity)) return false;
        if (Math.Max(_level, level) < (jewel.RequiredLevel ?? 0)) return false;
        var stats = JewelStats(jewel, type);
        if (_passiveNodes.Find(slots[(int)cell].Node)?.Stats.Any(s => s.Id == "phylactery_can_only_contain_non_unique_jewel") == true
            && (jewel.Rarity == ItemRarity.Unique || S(stats, "local_jewel_effect_base_radius") != 0)) return false;
        var others = _treeJewels.Items.Where(e => e.X != cell).ToList();
        foreach (string only in new[] { "local_is_survival_jewel", "local_is_alternate_tree_jewel" })
            if (S(stats, only) != 0 && others.Any(e => _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) is { } t && S(JewelStats(e.Item, t), only) != 0)) return false;
        return UniqueName(jewel) is not { } name || !_passiveTree.Jewels.Limits.TryGetValue(name, out int limit)
            || others.Count(e => UniqueName(e.Item) == name) < limit;
    }

    // Whether a currency may make this of a jewel in the tree: the socket takes it, and no passive skill that hangs on the jewel
    // would lose its connection (ours: the client's checks look at neither). The level is not asked, as for a worn item.
    private bool StaysInTree(Poe2Inventory.Entry jewel, Item made)
    {
        if (TreeSocketTakes(jewel.Item, jewel.X, int.MaxValue) && !TreeSocketTakes(made, jewel.X, int.MaxValue)) return false;
        if (!_passiveRules) return true;
        var before = Unconnected(Allocations());
        _treeJewels.Keep(jewel.Id, made);
        bool stays = !Unconnected(Allocations()).Except(before).Any();
        _treeJewels.Keep(jewel.Id, jewel.Item);
        return stays;
    }

    private bool HoldsJewel(ushort node) => _treeJewels.Items.Any(e => e.X < _passiveTree.Jewels.Slots.Count && _passiveTree.Jewels.Slots[e.X].Node == node);

    // Whether jewels of both kinds are in allocated sockets of the tree. That a Time-Lost Ruby is a Ruby too is inferred from the
    // weapons that count their jewels so (Poe2ItemProperties).
    private bool TreeHolds(string one, string other)
    {
        bool Holds(string kind) => _treeJewels.Items.Any(e => e.X < _passiveTree.Jewels.Slots.Count && _passives.ContainsKey(_passiveTree.Jewels.Slots[e.X].Node)
            && _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash)?.Id is { } id && (id == "Metadata/Items/Jewels/Jewel" + kind || id == "Metadata/Items/Jewels/JewelRadius" + kind));
        return Holds(one) && Holds(other);
    }

    // A jewel went into or came out of the tree: the player's stats and the skills' records that follow them, as after an allocation.
    private IEnumerable<byte[]> TreeJewelsChanged()
    {
        ForgetCombatStats();
        if (measure is not null) MeasureLoadout();
        return [.. PassiveStatsMessages(), .. PassiveSkillRecordsChanged()];
    }

    // The allocated nodes without a connection, with what the jewels and Entwined Realities allow.
    internal IReadOnlySet<ushort> Unconnected(IReadOnlyDictionary<ushort, byte> allocations, Poe2Inventory.Entry? without = null, byte? ascendancy = null)
    {
        var free = new HashSet<ushort>();
        var starts = new List<int>();
        var sockets = _passiveTree.Jewels;
        // "Non-Keystone Passive Skills in Medium Radius of allocated Keystone Passive Skills" (0x1422bbf00): no jewel socket and no
        // ascendancy node either.
        if (allocations.Keys.Any(n => _passiveNodes.Find(n)?.Stats.Any(s => s.Id == "ascendancy_disconnected_passives_can_be_allocated_around_allocated_keystones") == true))
            foreach (ushort keystone in allocations.Keys)
                foreach (var (node, distance) in sockets.Keystones.GetValueOrDefault(keystone) ?? [])
                    if (distance > sockets.Medium) break;
                    else if (node != keystone && _passiveNodes.Find(node) is { Keystone: false, JewelSocket: false } && _passiveTree.Find(node)?.Ascendancy is null) free.Add(node);
        foreach (var e in _treeJewels.Items)
        {
            if (e == without || e.X >= sockets.Slots.Count || !allocations.ContainsKey(sockets.Slots[e.X].Node) || _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) is not { } type) continue;
            var (slot, stats) = (sockets.Slots[e.X], JewelStats(e.Item, type));
            starts.AddRange(StartJewels.Where(s => S(stats, s.Stat) != 0).Select(s => s.Character));
            // From Nothing's radius is round the keystone it names, by its graph id, which is not freed itself (0x1422beae1, 0x1422bec7d).
            var round = (ushort)S(stats, "local_unique_jewel_disconnected_passives_can_be_allocated_around_keystone_hash");
            if (slot.Sinister || round == 0 && S(stats, "local_unique_jewel_nearby_disconnected_passives_can_be_allocated") == 0 || sockets.Reach(stats, 0) is not { } reach) continue;
            free.UnionWith((round == 0 ? slot.Near : sockets.Keystones.GetValueOrDefault(round) ?? []).Where(n => n.Node != round && _passiveNodes.Find(n.Node) is { JewelSocket: false }).Where(n => n.Distance >= reach.Inner && n.Distance <= reach.Outer).Select(n => n.Node));
        }
        return _passiveTree.Unconnected(allocations, _player.ClassRow, ascendancy ?? _ascendancyClass, free, starts);
    }

    // The Characters row whose start each stat opens (0x1422ceeb0).
    internal static readonly (string Stat, int Character)[] StartJewels =
    [
        ("local_jewel_can_allocate_passives_from_str_start", 0), ("local_jewel_can_allocate_passives_from_int_start", 1),
        ("local_jewel_can_allocate_passives_from_dex_start", 2), ("local_jewel_can_allocate_passives_from_strdex_start", 3),
        ("local_jewel_can_allocate_passives_from_dexint_start", 4), ("local_jewel_can_allocate_passives_from_strint_start", 5),
    ];

    // Whether nodes hang on this jewel: it stays in the tree then (the client's check at 0x1422cd570 asks for the same stats).
    private bool HoldsNodes(Poe2Inventory.Entry jewel) =>
        _passiveRules && Unconnected(Allocations(), jewel).Except(Unconnected(Allocations())).Any();

    private Poe2Passives.JewelEffects? _treeJewelEffects;
    private (uint Revision, uint Coins, int Nodes, int Sum, Poe2PassiveTree? Tree) _treeJewelEffectsOf;
    // Those for the other counts of worn items, of the same jewels and nodes: the weapon sets have different ones, and so has the check of the
    // requirements within a swap. The same counts give the same object, so what was made from it stays too (NodeModifiers).
    private readonly List<(int[] Counts, Poe2Passives.JewelEffects Made)> _treeJewelEffectsByCounts = [];
    private int[] _affinityCounts = [];

    // What the jewels do to the allocated passives; null without one. Made again when a jewel moves or a node is taken or given back.
    private Poe2Passives.JewelEffects? TreeJewelEffects()
    {
        if (_treeJewels.Items.Count == 0 && _coins.Items.Count == 0 || !Poe2PassiveStats.Enabled) return null;
        var of = (_treeJewels.Revision, _coins.Revision, _passives.Count, _passives.Keys.Sum(n => n), _passiveTree);
        // Pale Sovereign's Demand counts the worn items.
        var counts = _treeJewels.Items.Any(e => UniqueName(e.Item) == "Pale Sovereign's Demand") ? Poe2UniqueJewels.Current.Count(WornItems().OfType<Item>()) : [];
        if (_treeJewelEffectsOf != of) { _treeJewelEffectsByCounts.Clear(); (_treeJewelEffects, _treeJewelEffectsOf) = (null, of); }
        if (!counts.AsSpan().SequenceEqual(_affinityCounts)) (_affinityCounts, _treeJewelEffects) = (counts, _treeJewelEffectsByCounts.Find(k => k.Counts.AsSpan().SequenceEqual(counts)).Made);
        if (_treeJewelEffects is not null)
        {
            if (KeptCheck.Now) KeptCheck.Same("jewels", _treeJewelEffects, MakeTreeJewelEffects());
            return _treeJewelEffects;
        }
        _treeJewelEffects = MakeTreeJewelEffects();
        if (_treeJewelEffectsByCounts.Count == 8) _treeJewelEffectsByCounts.RemoveAt(0);
        _treeJewelEffectsByCounts.Add((counts, _treeJewelEffects));
        return _treeJewelEffects;
    }

    private static readonly IReadOnlyDictionary<string, string> PerStackableJewel = new Dictionary<string, string>
    {
        // maximum_life_+% is the sheet's own sum (UniqueSheetStats).
        ["spirit_+%_per_stackable_unique_jewel"] = "spirit_+%",
        ["elemental_resistance_%_per_stackable_unique_jewel"] = "base_resist_all_elements_%",
    };

    // "Increases and Reductions to Cold and Fire Damage in Radius are transformed to apply to Lightning Damage". No code of the client reads
    // these, only its text; that they turn the plain increases alone, not those with a condition of their own, is inferred.
    internal static readonly (string Stat, string[] From, string To)[] Transformed =
    [
        ("local_jewel_transform_damage_increases_from_cold_lightning_to_fire", ["cold_damage_+%", "lightning_damage_+%"], "fire_damage_+%"),
        ("local_jewel_transform_damage_increases_from_fire_lightning_to_cold", ["fire_damage_+%", "lightning_damage_+%"], "cold_damage_+%"),
        ("local_jewel_transform_damage_increases_from_cold_fire_to_lightning", ["cold_damage_+%", "fire_damage_+%"], "lightning_damage_+%"),
    ];

    private Poe2Passives.JewelEffects MakeTreeJewelEffects()
    {
        var sockets = _passiveTree.Jewels;
        var made = new Poe2Passives.JewelEffects();
        var jewels = _treeJewels.Items.Where(e => e.X < sockets.Slots.Count && _passives.ContainsKey(sockets.Slots[e.X].Node) && _itemTypesByHash.ContainsKey(e.Item.TypeHash))
            .OrderBy(e => e.X)     // the order matters for conquered passives only; that the client goes by the sockets is inferred
            .Select(e => (e.Item, Type: _itemTypesByHash[e.Item.TypeHash], Slot: sockets.Slots[e.X]))
            .Select(j => (j.Item, j.Type, j.Slot, Mods: j.Item.Mods.Select(m => (Kind: sockets.RadiusMods.GetValueOrDefault(ModId(m) ?? ""), Mod: m)).ToList(),
                // The item's quality and magnitudes raise a radius modifier first, what the tree adds after that (0x1422c60bf, 0x1422c61f6).
                Values: Poe2ItemProperties.ModValues(j.Item, j.Type, _modTable, Poe2Uniques.Current).ToLookup(v => v.Mod, v => (v.Id, v.Value), ReferenceEqualityComparer.Instance))).ToList();
        // The client keeps the mods that the passives in the radius grant out of the jewel's own stats (0x142926c2a).
        var own = jewels.Select(j => JewelStats(j.Item with { Mods = [.. j.Mods.Where(m => m.Kind == 0).Select(m => m.Mod)] }, j.Type)).ToList();
        const string raises = "local_unique_jewel_passive_jewel_socket_mod_effect_+%_with_corrupted_";
        int magic = own.Sum(s => S(s, raises + "magic_jewel_socketed")), rare = own.Sum(s => S(s, raises + "rare_jewel_socketed"));
        int wider = _passiveNodes.Modifiers(ActiveAllocations()).Where(m => m.Id == "ascendancy_non_unique_jewel_radius_+%").Sum(m => m.Value);
        var told = new HashSet<int>();
        var conquered = new HashSet<ushort>();
        foreach (var ((item, _, slot, mods, values), stats) in jewels.Zip(own))
        {
            int effect = !item.Corrupted ? 0 : item.Rarity switch { ItemRarity.Magic => magic, ItemRarity.Rare => rare, _ => 0 };
            // The socket grants the jewel's own stats; the Crystalline Phylactery's effect stands in for the other (0x1422c667f).
            int socket = _passiveNodes.Find(slot.Node)?.Stats.Where(s => s.Id == "phylactery_jewel_socket_effect_+%").Sum(s => s.Value) is > 0 and var more ? more : effect;
            foreach (var (id, value) in stats)
                if (!id.StartsWith("local_", StringComparison.Ordinal))
                    made.Add(slot.Node, id, _passiveNodes.KeyOf(id), sockets.Scaled(id, value, slot.Sinister ? 0 : socket));
            // "They will grant the following bonuses sequentially for each Equipped Item": the first with one item, the second with two.
            // The client counts nothing itself, its text reads these two stats.
            foreach (var affinity in Poe2UniqueJewels.Current.AffinitiesOf(stats))
            {
                var kind = Poe2UniqueJewels.Current.Kinds[affinity.Kind];
                int count = affinity.Kind < _affinityCounts.Length ? _affinityCounts[affinity.Kind] : 0;
                if (told.Add(affinity.Kind))
                {
                    made.Add(slot.Node, kind.Asked.Id, kind.Asked.Key, 1);
                    if (count > 0) made.Add(slot.Node, kind.Count.Id, kind.Count.Key, count);
                }
                foreach (var (id, key, value) in affinity.Bonuses.Take(count)) made.Add(slot.Node, id, key, value);
            }
            // No radius from a Sinister socket (0x1422be91c).
            if (slot.Sinister || sockets.Reach(stats, item.Rarity == ItemRarity.Unique ? 0 : wider) is not { } reach) continue;
            int both = S(stats, "local_jewel_small_and_notable_passive_in_radius_effect_+%"), any = S(stats, "local_unique_jewel_non_keystone_passive_in_radius_effect_+%"),
                smallEffect = S(stats, "local_jewel_small_passive_in_radius_effect_+%"), notableEffect = S(stats, "local_jewel_notable_passive_in_radius_effect_+%");
            foreach (var (node, distance) in slot.Near)
            {
                if (distance > reach.Outer) break;
                if (distance < reach.Inner || _passiveNodes.Find(node) is not { } passive) continue;
                // What a timeless jewel has conquered no later one changes (0x1422bf026).
                if (conquered.Contains(node)) continue;
                bool small = passive is { Keystone: false, Notable: false, Attribute: false };
                if (Poe2TimelessJewels.Current.Conquer(node, passive.Keystone ? Poe2TimelessJewels.Keystone : passive.Notable ? Poe2TimelessJewels.Notable
                    : passive.Attribute ? Poe2TimelessJewels.Attribute : Poe2TimelessJewels.Small, stats) is { } conquest)
                {
                    conquered.Add(node);
                    var granted = conquest.Stats.Select(s => (s.Id, _passiveNodes.KeyOf(s.Id), s.Value)).ToList();
                    if (conquest.Instead is not null) made.Instead[node] = granted;
                    else foreach (var (id, key, value) in granted) made.Add(node, id, key, value);
                    continue;
                }
                foreach (var (stat, from, to) in Transformed) if (S(stats, stat) != 0) made.Transform(node, from, to, _passiveNodes.KeyOf(to));
                made.Raise(node, (passive.Keystone ? 0 : any) + (passive.Notable ? notableEffect + both : small ? smallEffect + both : 0));
                foreach (var (kind, mod) in mods)
                    if (kind == 1 && small || kind == 2 && passive.Notable)
                        foreach (var (id, value) in values[mod])
                            made.Add(node, id, _passiveNodes.KeyOf(id), sockets.Scaled(id, value, effect));
            }
        }
        // "Allocated Small Passive Skills in Radius grant nothing", "Grants all bonuses of Unallocated Small Passive Skills in Radius"
        // (0x1422c4fc9, 0x1422c747c): here every passive but a keystone, a notable and a socket, also an attribute's. What is copied comes with
        // what the jewels add to it and how they raise it, so after all of them. Open: whether Hulking Form raises a copied one.
        foreach (var ((item, _, slot, _, _), stats) in jewels.Zip(own))
        {
            bool copies = S(stats, "local_jewel_copy_stats_from_unallocated_non_notable_passives_in_radius") != 0,
                silences = S(stats, "local_jewel_allocated_non_notable_passives_in_radius_grant_nothing") != 0;
            if (!copies && !silences || slot.Sinister || sockets.Reach(stats, item.Rarity == ItemRarity.Unique ? 0 : wider) is not { } reach) continue;
            foreach (var (node, distance) in slot.Near)
            {
                if (distance > reach.Outer) break;
                if (distance < reach.Inner || _passiveNodes.Find(node) is not { Keystone: false, Notable: false, JewelSocket: false }) continue;
                if (_passives.ContainsKey(node)) { if (silences) made.Nothing.Add(node); }
                else if (copies)
                    foreach (var (id, key, value) in _passiveNodes.Modifiers([_passiveTree.Counting(node, 0, _player.ClassRow, _ascendancyClass)], _passiveTree, made).ToList()) made.Add(slot.Node, id, key, value);
            }
        }
        // Grand Spectrum, "per socketed Grand Spectrum": each jewel is one, and its bonus counts once for every one. The increases that
        // are conditions of the damage read these stats themselves (Poe2OffenceConditions100).
        int stackable = own.Sum(s => S(s, "number_of_stackable_unique_jewels"));
        if (stackable > 0)
            foreach (var added in made.Added.Values)
                foreach (var (id, _, value) in added.ToList())
                    if (PerStackableJewel.GetValueOrDefault(id) is { } plain) added.Add((plain, _passiveNodes.KeyOf(plain), value * stackable));
        AddCoinStats(made);
        return made;

        string? ModId(ItemMod mod) => _modTable?.ByHash(mod.Hash)?.Id ?? Poe2Uniques.Current.ModByHash(mod.Hash)?.Id;
    }
}
