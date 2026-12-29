using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The character's skill gems (PORTING-POE2.md, wave 30): the gems socketed in the skill slots, kept per
/// character, each granting its skill; the gem window cuts an uncut gem from the inventory into a free slot. Wave 46: a
/// skill gem has <see cref="InstanceGemsPoe2.SupportSocketCount"/> support sockets, the socket panel's 0x38 / 0x39 put
/// a held support gem in and take it out, and the supports go in the skill's record and change its cost and hits.</summary>
public sealed partial class InstanceSessionPoe2
{
    // slot → the gem and its level.
    internal readonly SortedDictionary<byte, (Poe2Gems.Gem Gem, int Level)> _gems = [];
    // slot → socket → the support gem in it and its level.
    internal readonly Dictionary<byte, SortedList<int, (Poe2Gems.Gem Gem, int Level)>> _supports = [];
    // slot → that gem and those in its sockets as items: what they have beyond the gem and its level (quality, a corruption,
    // the number of sockets). SlotItem reads and renews it; _gems and _supports say which gems are there.
    internal readonly Dictionary<byte, Item> _gemItems = [];
    // Saved gems that are not in play (the gem table does not have them, or the gem they are in, or another gem has their place):
    // saved again with the others (Poe2SavedGems.Split).
    private IReadOnlyList<SavedGem> _unknownGems = [];
    internal Poe2Gems _gemTable = Poe2Gems.Empty;
    internal Action<IReadOnlyList<SavedGem>>? _onGems;
    internal readonly Poe2Inventory _skillSlots = new(InstanceGemsPoe2.SkillSlotsInventoryId, InstanceGemsPoe2.SkillSlotCount, 1);
    private readonly List<byte[]> _gemChanges = [];

    /// <summary>Gets the gem list (<see cref="SavedGems"/>) of a change that also changed the items (a gem cut or upgraded, a
    /// support put in or taken out), right before the item save it belongs to, so both can be saved in one write. Without it
    /// the list goes to the gems' own callback, a write of its own.</summary>
    public Action<IReadOnlyList<SavedGem>>? OnGemsWithItems { get; init; }

    private void GemsAndItemsChanged()
    {
        (OnGemsWithItems ?? _onGems)?.Invoke(GemsToSave());
        ItemsChanged();
    }

    /// <summary>The socketed gems as the character record keeps them.</summary>
    public IReadOnlyList<SavedGem> SavedGems { get { lock (_lock) return GemsToSave(); } }

    /// <summary>The socketed gems by row, level and place only (<see cref="Poe2Gems.Encode"/>, and the supports
    /// <see cref="Poe2Gems.EncodeSupport"/>).</summary>
    public IReadOnlyCollection<int> Gems { get { lock (_lock) return EncodedGems(); } }

    /// <summary>The skill gems in the skill slots, as items.</summary>
    public IReadOnlyList<Poe2Inventory.Entry> SkillSlots { get { lock (_lock) return [.. _skillSlots.Items]; } }

    private IReadOnlyCollection<int> EncodedGems() =>
    [
        .. _gems.Select(g => Poe2Gems.Encode(g.Value.Gem.Row, g.Value.Level, g.Key)),
        .. _supports.Where(s => _gems.ContainsKey(s.Key))
            .SelectMany(s => s.Value.Select(x => Poe2Gems.EncodeSupport(x.Value.Gem.Row, x.Value.Level, s.Key, x.Key))),
        // A support's quality and corruption (its item keeps them). The entry has room for the first 16 slots only.
        .. _supports.Where(s => s.Key < 16 && _gems.ContainsKey(s.Key)).SelectMany(s => s.Value.Keys.Order()
            .Select(socket => (Socket: socket, Item: _gemItems.GetValueOrDefault(s.Key)?.Sockets.ElementAtOrDefault(socket)?.Gem))
            .Where(x => x.Item is { } i && (i.Quality > 0 || i.Corrupted))
            .Select(x => Poe2Gems.EncodeSupportState(x.Item!.Quality, x.Item.Corrupted, s.Key, x.Socket))),
    ];

    internal IReadOnlyList<SavedGem> GemsToSave()
    {
        SavedGem Of(Poe2Gems.Gem gem, int level, byte slot, int? socket, Item item)
        {
            SavedItem Whole(Item i) => Saved(_skillSlots.InventoryId, slot, 0, i);
            // A gem in a slot's gem is an entry of its own; one deeper (a skill gem of a meta gem) keeps its gems in its item.
            var whole = Whole(socket is null ? item with { Sockets = [.. item.Sockets.Select(s => s with { Gem = null })] } : item);
            return new(gem.Hash, level, slot, socket, whole == Whole(GemItem(gem, level, item.Components)) ? null : whole);
        }
        var items = _gems.Keys.ToDictionary(slot => slot, SlotItem);
        return
        [
            .. _gems.Select(g => Of(g.Value.Gem, g.Value.Level, g.Key, null, items[g.Key])),
            .. _supports.Where(s => items.ContainsKey(s.Key))
                .SelectMany(s => s.Value.Select(x => Of(x.Value.Gem, x.Value.Level, s.Key, x.Key, items[s.Key].Sockets[x.Key].Gem!))),
            .. _unknownGems,
        ];
    }

    // The gems of a list take their slots, with their supports in their sockets; whole has the items of those that have one.
    // A skill gem's quality is in its item, or for a save without items in the list (Poe2Gems.EncodeQuality). A gem of the
    // table that is no item type comes back with what its item had too, or the next save would lose that.
    internal List<byte[]> LoadGems(IReadOnlyCollection<int> rows, IEnumerable<SavedGem> whole)
    {
        var changes = new List<byte[]>();
        var items = Poe2SavedGems.Split(_gemTable, whole).InPlay.Where(g => g.Item is not null).ToDictionary(g => (g.Slot, g.Socket), g => g.Item!);
        Item? ItemOf(Poe2Gems.Gem gem, int slot, int? socket) =>
            items.TryGetValue((slot, socket), out var saved) && saved.TypeHash == gem.Hash
                ? Restored(_itemTypesByHash.GetValueOrDefault(gem.Hash) ?? new(gem.Id, gem.Row, gem.Name, gem.Hash, 1, 1, 1, 0,
                    gem.Kind == Poe2Gems.SupportKind ? ["Base", "SkillGem", "Quality"] : ["Base", "SkillGem", "Quality", "Sockets"]), saved with { Stack = 1 }) : null;
        var supports = InstanceGemsPoe2.SavedSupports(_gemTable, rows);
        var quality = Poe2Gems.Qualities(rows);
        // A list without items has a support's quality and corruption in an entry of its own (Poe2Gems.EncodeSupportState).
        var states = rows.Where(Poe2Gems.IsSupportState).Select(Poe2Gems.DecodeSupportState).ToLookup(s => (s.Slot, s.Socket));
        Item? OfState(Poe2Gems.Gem gem, int level, int slot, int socket) => states[(slot, socket)].Any()
            && states[(slot, socket)].First() is var state
            ? GemItem(gem, level, ["Base", "SkillGem", "Quality"]) with { Quality = Math.Min(state.Quality, (byte)Poe2Crafting.MaximumQuality), Corrupted = state.Corrupted } : null;
        foreach (var (row, savedLevel, slot) in rows.Where(v => !Poe2Gems.IsSupport(v)).Select(Poe2Gems.Decode))
        {
            if (_gemTable.FindRow(row) is not { } gem || _gems.ContainsKey((byte)slot) || slot >= InstanceGemsPoe2.GemSlotCount) continue;
            int level = Math.Max(1, savedLevel);
            var item = ItemOf(gem, slot, null)
                ?? GemItem(gem, level, ["Base", "SkillGem", "Quality", "Sockets"]) with { Quality = (byte)quality.GetValueOrDefault(slot) };
            _gems[(byte)slot] = (gem.As(item), level);
            _gemItems[(byte)slot] = item;
            if (supports.TryGetValue(slot, out var sockets))
            {
                _supports[(byte)slot] = sockets;
                foreach (var (socket, support) in sockets.ToList())
                    if ((ItemOf(support.Gem, slot, socket) ?? OfState(support.Gem, support.Level, slot, socket)) is { } nested)
                    {
                        sockets[socket] = (support.Gem.As(nested), support.Level);
                        KeepSocketed((byte)slot, socket, nested);
                    }
            }
            if (SocketItem((byte)slot) is { } change) changes.Add(change);
        }
        return changes;
    }

    // The saved gems take their slots and become items (0xde on entering, after the starting weapon), with their saved
    // supports in their sockets. Outside campaign mode the gateway can seed an empty loadout
    // from Characters.StartSkillGem for testing; the test knob startingUncutGem puts an Uncut Skill Gem (Level
    // 1) in its inventory as well (once: not while one is there).
    // Called after InitLoot: the item types are needed.
    private void InitGems(IEnumerable<int>? gems, IReadOnlyList<SavedGem>? savedGems, Poe2Gems? table, Action<IReadOnlyList<SavedGem>>? onGems, bool startingGem, bool startingUncutGem)
    {
        ForgetCombatStats();   // summed while the worn items were still being restored
        (_gemTable, _onGems) = (table ?? Poe2Gems.Empty, onGems);
        IReadOnlyList<int> rows = savedGems is null ? [.. gems ?? []] : Poe2SavedGems.ToRows(_gemTable, savedGems, out _unknownGems);
        _gemChanges.AddRange(LoadGems(rows, savedGems ?? []));
        GemsAtQuality();
        ForgetCombatStats();   // the supports count among them
        // InitEquipment runs before the saved gems and their supports are available. The records it
        // made then have the plain hand: no support, no cost. Those, and a hand's that adds sword levels or nonphysical damage,
        // are made again with the restored sockets and hand.
        if (_gems.Count > 0 && (_recordsBeforeGems || _gems.Any(g => EquippedLevel(g.Value.Gem, g.Value.Level, g.Key) != g.Value.Level || AddedGemQuality() != 0) || _gemLevelStats?.Any(s => s.Key == Thaumaturgy) == true || _supports.Values.Any(s => s.Values.Any(g => g.Gem.Quality > 0)) || _handsWorn.SwordLevels != 0 || _handsWorn.Weapon?.DamageByType is not null))
        {
            var hand = HandOf(_player.Skills);
            var restored = _gems.Keys.ToList().Select(slot => GemSkill(InstanceGemsPoe2.GemSkillId(slot), hand))
                .OfType<GrantedSkillPoe2>().ToDictionary(s => s.Id);
            _player = _player with { Skills = [.. (_player.Skills ?? []).Where(s => !restored.ContainsKey(s.Id)), .. restored.Values] };
            _clientSkills.UnionWith(restored.Keys);
        }
        if (startingGem && _gems.Count == 0 && _gemTable.StartingGem(_objectType) is { } first
            && InstanceGemsPoe2.Skill(first, EquippedLevel(first, 1), 0, HandOf(_player.Skills), playerRecoveryPercent: PlayerCooldownRecovery(), playerStats: SkillPlayerStats()) is { } skill)
        {
            OwnKept(0);
            _gems[0] = (first, 1);
            if (SocketItem(0) is { } change) _gemChanges.Add(change);
            _player = _player with { Skills = [.. (_player.Skills ?? []).Where(s => s.Id != skill.Id), skill] };
            _onGems?.Invoke(GemsToSave());
        }
        if (startingUncutGem && _gemTable.UncutFor(Poe2Gems.SkillKind, 1) is { } uncut
            && !_mainInventory.Items.Any(e => e.Item.TypeHash == uncut.Hash)
            && _itemTypesByHash.GetValueOrDefault(uncut.Hash) is { } type
            && _mainInventory.Add(Poe2Items.Create(type), type.Width, type.Height, type.MaxStack) is { } given)
            _gemChanges.Add(given);
    }

    // A slot changes hands: the kept supports there that name no gem are of the gem in it, or without one of the first kept gem.
    // Named after that one, they do not go into the next gem.
    internal void OwnKept(int slot)
    {
        uint host = _gems.TryGetValue((byte)slot, out var g) ? g.Gem.Hash : _unknownGems.FirstOrDefault(k => k.Slot == slot && k.Socket is null)?.TypeHash ?? 0;
        _unknownGems = [.. _unknownGems.Select(k => k.Slot == slot && k.Host is null && k.Socket is not (null or Poe2Gems.QualitySocket) ? k with { Host = host } : k)];
    }

    internal void OwnKept()
    {
        foreach (int slot in _unknownGems.Select(k => k.Slot).Distinct().ToList()) OwnKept(slot);
    }

    // On entering (ours): a kept gem that the data has again, but whose slot or socket another gem took, comes back in the main
    // inventory with its supports in it. It stays aside while there is no room, or a gem of it is still unknown. The gem that
    // a passive node grants is no item: only its supports come back.
    private void ReturnKeptGems()
    {
        SavedItem? Whole(SavedGem g) => _gemTable.FindHash(g.TypeHash) is { } gem && _itemTypesByHash.ContainsKey(g.TypeHash)
            ? g.Item ?? Saved(_mainInventory.InventoryId, 0, 0, GemItem(gem, g.Level, [])) : null;
        bool ComesWith(SavedGem support, SavedGem gem) => gem.Slot == support.Slot && gem.Socket is null
            && (support.Host is { } host ? gem.TypeHash == host : !_gems.ContainsKey((byte)gem.Slot))
            && !(IsGranted((byte)gem.Slot) && _gemTable.FindHash(gem.TypeHash) is not null);
        var returned = new HashSet<SavedGem>(ReferenceEqualityComparer.Instance);
        foreach (var kept in _unknownGems.Where(k => k.Socket != Poe2Gems.QualitySocket))
        {
            if (Whole(kept) is not { } whole) continue;
            List<SavedGem> gone = [kept];
            if (kept.Socket is not null)
            {
                if (_unknownGems.Any(gem => ComesWith(kept, gem))) continue;
            }
            else
            {
                if (IsGranted((byte)kept.Slot) || !_gems.ContainsKey((byte)kept.Slot)) continue;
                var craft = whole.Craft ?? new();
                var supports = new Dictionary<int, SavedItem>(craft.InherentSupports ?? new Dictionary<int, SavedItem>());
                bool all = true;
                foreach (var g in _unknownGems.Where(g => g.Socket is not null && g.Slot == kept.Slot && !returned.Contains(g)))
                    if (g.Socket == Poe2Gems.QualitySocket)
                    {
                        if (g.TypeHash != kept.TypeHash) continue;
                        gone.Add(g);
                        if (craft.Quality == 0) craft = craft with { Quality = (byte)Math.Clamp(g.Level, 0, Poe2Gems.MaximumQuality) };
                    }
                    else if (ComesWith(g, kept))
                    {
                        if (Whole(g) is not { } support) all = false;
                        else if (supports.TryAdd(g.Socket!.Value, support)) gone.Add(g);
                    }
                if (!all) continue;
                if (supports.Count > 0) craft = craft with { InherentSupports = supports, GemSockets = (byte)Math.Max(craft.GemSockets, supports.Keys.Max() + 1) };
                whole = whole with { Craft = craft };
            }
            if (_mainInventory.Add(Restored(_itemTypesByHash[kept.TypeHash], whole with { Stack = 1 }), 1, 1, 1) is not { } change) continue;
            _gemChanges.Add(change);
            returned.UnionWith(gone);
        }
        if (returned.Count == 0) return;
        _unknownGems = [.. _unknownGems.Where(g => !returned.Contains(g))];
        GemsAndItemsChanged();
    }

    // The level of a gem that is an item.
    private static int LevelOf(Poe2Gems.Gem gem, Item item) =>
        gem.Kind == Poe2Gems.SupportKind ? gem.SupportLevel(item.GemExperience) : gem.ItemLevel(item.GemExperience);

    // A gem as an item: its .it components (Base, SkillGem, Quality, and Sockets for a skill gem).
    // The SkillGem component carries the level as the client reads it (Poe2Gems.Gem.ItemExperience): live 2026-11-29 an
    // Unearth upgraded to level 2 still showed level 1, with experience 0.
    // kept: the item it was so far, for all but its level.
    private Item GemItem(Poe2Gems.Gem gem, int level, IReadOnlyList<string> fallback, Item? kept = null)
    {
        if (kept?.TypeHash == gem.Hash)
        {
            return LevelOf(gem, kept) == level ? kept : kept with { GemExperience = gem.ItemExperience(level) };
        }
        var type = _itemTypesByHash.GetValueOrDefault(gem.Hash);
        return new Item(gem.Hash, type?.Components ?? fallback, type?.VisualIdentity ?? 0) { GemExperience = gem.ItemExperience(level) };
    }

    // The gem of a slot as an item of the skill slots inventory, with its support sockets and the supports in
    // them (each as its own item, the Sockets component's nested item data).
    private Item SlotItem(byte slot)
    {
        var item = GemItem(_gems[slot].Gem, _gems[slot].Level, ["Base", "SkillGem", "Quality", "Sockets"], _gemItems.GetValueOrDefault(slot));
        var sockets = _supports.GetValueOrDefault(slot);
        // A granted gem has the sockets of its level (GrantedSkillSocketNumbers), and those beyond that still hold a support.
        int open = GrantedSockets(slot) ?? 0;
        int count = Math.Clamp(Math.Max(open > 0 ? 0 : item.Sockets.Count, sockets is { Count: > 0 } ? sockets.Keys.Max() + 1 : 0),
            open > 0 ? open : item.Corrupted && item.Sockets.Count > 0 ? 1
                : _gems[slot].Gem.Effect.Id == Poe2Squire.Effect ? Poe2Squire.SocketsAt(_gems[slot].Level) : InstanceGemsPoe2.SupportSocketCount, InstanceGemsPoe2.MaximumSupportSockets);
        return _gemItems[slot] = item with
        {
            Sockets = [.. Enumerable.Range(0, count).Select(i => new ItemSocket(Poe2Items.SupportSocketColour, sockets is not null && sockets.TryGetValue(i, out var s)
                ? GemItem(s.Gem, s.Level, ["Base", "SkillGem", "Quality"], item.Sockets.ElementAtOrDefault(i)?.Gem) : null))],
        };
    }

    // The gem in a socket is this item (_supports has it there already).
    private void KeepSocketed(byte slot, int socket, Item gem)
    {
        var item = SlotItem(slot);
        _gemItems[slot] = item with { Sockets = [.. item.Sockets.Select((s, i) => i == socket ? s with { Gem = gem } : s)] };
    }

    // The slot's gem goes to its own cell of the skill slots (x = slot), the first free one if that is taken.
    private byte[]? SocketItem(byte slot) =>
        GemInventory(slot).Restore(SlotItem(slot), 1, 1, GemCell(slot), 0) ?? GemInventory(slot).Add(SlotItem(slot), 1, 1, 1);

    // The level a socketed gem's skill has: its own with the worn items' and passives' "+N to Level of all ... Skills"
    // (Poe2SkillKinds.GemLevelsAdded). Only sword-specific socketed gems (Seething Metal, a spirit gem, too) get Echo's bonus. Preserve the item's level and experience,
    // the saved level, and the fixed level of Reflection granted by the weapon.
    internal int EquippedLevel(Poe2Gems.Gem gem, int level, byte slot) => EquippedLevel(gem, level, SupportsOf(slot));

    internal int EquippedLevel(Poe2Gems.Gem gem, int level, IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> supports) =>
        EquippedLevel(gem, level + (gem.Kind == Poe2Gems.SupportKind ? 0 : SupportedLevels(gem, supports)));

    // The masteries: "+1 to Level of Supported Cold Skills". A support of one element supports only its skills, and
    // supported_minion_skill_gem_level_+ is the minions' (SkillModifiers.MinionLevelAdded).
    // Dialla's Desire: "+1 to Level of Supported Skill Gems"; Uhtred's three count the other supports that "are modifying" the skill, so
    // those that support it.
    private static int SupportedLevels(Poe2Gems.Gem gem, IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> supports)
    {
        if (supports.Count == 0) return 0;
        var fit = SupportsPoe2.FitOf(gem, supports);
        return fit.LevelsAdded != SupportsPoe2.Fit.Unknown ? fit.LevelsAdded : fit.LevelsAdded = LevelsOf(fit.Accepted);
    }

    private static int LevelsOf(IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> accepted)
    {
        var modifying = accepted.Where(s => s.Gem.Kind == Poe2Gems.SupportKind).ToList();
        string? others = modifying.Count switch
        {
            1 => "supported_active_skill_gem_level_+_if_no_other_supports", 2 => "supported_active_skill_gem_level_+_if_one_other_support",
            3 => "supported_active_skill_gem_level_+_if_two_other_supports", _ => null,
        };
        return modifying.Sum(s => s.Gem.SupportData?.At(s.Level)?.Stats
            .Where(x => MasteryStats.Contains(x.Key) || x.Key == "supported_active_skill_gem_level_+" || x.Key == others).Sum(x => x.Value) ?? 0);
    }

    // The gem of a slot with the quality its supports add ("+5% to Quality of Supported Skills").
    private Poe2Gems.Gem WithSupportQuality(Poe2Gems.Gem gem, byte slot) => WithPactCost(WithQualityOfSupports(gem, slot), slot);

    private Poe2Gems.Gem WithQualityOfSupports(Poe2Gems.Gem gem, byte slot)
    {
        if (gem.Kind == Poe2Gems.SupportKind || SupportsOf(slot) is not { Count: > 0 } supports) return gem;
        var fit = SupportsPoe2.FitOf(gem, supports);
        int more = fit.QualityAdded != SupportsPoe2.Fit.Unknown ? fit.QualityAdded : fit.QualityAdded = fit.Accepted.Sum(s => s.Gem.SupportData?.At(s.Level)?.Stats.GetValueOrDefault("supported_active_skill_gem_quality_%") ?? 0);
        if (more == 0 || _gemTable.FindRow(gem.Row) is not { } plain) return gem;
        if (!_supportedQuality.TryGetValue((gem.Row, gem.Quality + more, gem.FurtherQuality), out var made))
            _supportedQuality[(gem.Row, gem.Quality + more, gem.FurtherQuality)] = made = plain.WithQuality(gem.Quality + more, gem.FurtherQuality);
        return made;
    }

    private readonly Dictionary<(int Row, int Quality, bool Further), Poe2Gems.Gem> _supportedQuality = [];

    private static readonly IReadOnlySet<string> MasteryStats = new HashSet<string>(
        new[] { "cold", "fire", "lightning", "chaos", "physical" }.Select(e => $"supported_{e}_skill_gem_level_+"));

    internal int EquippedLevel(Poe2Gems.Gem gem, int level)
    {
        if (gem.LevelBonus != 0) level = Math.Max(1, gem.At(Math.Max(1, level + gem.LevelBonus))?.GemLevel ?? level);
        if (gem.Kind == Poe2Gems.SupportKind) return level;
        _gemLevelStats ??= GemLevelStats();
        int added = _gemLevelStats.Count == 0 ? 0 : LevelsAddedTo(gem, _gemLevelStats) + SpecificSkillLevels(_gemLevelStats, gem) + CorruptedLevels(gem)
            + (gem.Corrupted && gem.Is("Spell") ? _gemLevelStats.Where(s => s.Key == "corrupted_spell_skill_gem_level_+").Sum(s => s.Value) : 0);   // 0x14290d69d
        return SwordLevel(gem, added == 0 ? level : gem.At(level + added)?.GemLevel ?? level);
    }

    // The levels these stats add to a gem, for each gem once as long as the stats are the same list (each weapon set has its own).
    private int LevelsAddedTo(Poe2Gems.Gem gem, List<KeyValuePair<string, int>> stats)
    {
        var known = _levelsAdded.GetValue(stats, _ => new(ReferenceEqualityComparer.Instance));
        if (!known.TryGetValue(gem, out int added)) known[gem] = added = Worked();
        else if (KeptCheck.Now) KeptCheck.Same("levels added", added, Worked());
        return added;

        // A gem table without tags has the skill's types alone.
        int Worked() => CurseLevels() + (_gemTable.Tags(gem) is { Count: > 0 } tags ? Poe2SkillKinds.GemLevelsAdded(stats, tags)
            : stats.Where(s => RaisesLevelByType(s.Key, gem)).Sum(s => s.Value));

        int CurseLevels()
        {
            foreach (var curse in Poe2UniqueJewels.NamedCurses)
                if (gem.Effect.Id == curse.Effect) return stats.FirstOrDefault(x => x.Key == curse.Stat).Value;
            return 0;
        }
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<KeyValuePair<string, int>>, Dictionary<Poe2Gems.Gem, int>> _levelsAdded = [];

    /// <summary>The level the skill of the gem in a skill slot has now (<see cref="EquippedLevel"/>), 0 without one.</summary>
    internal int GemLevelInUse(byte slot)
    {
        lock (_lock) return _gems.TryGetValue(slot, out var g) ? EquippedLevel(g.Gem, g.Level, slot) : 0;
    }

    /// <summary>The gem of a skill slot as its skill uses it (quality and corruption applied), or null.</summary>
    internal Poe2Gems.Gem? GemOfSlot(byte slot) { lock (_lock) return _gems.TryGetValue(slot, out var g) ? g.Gem : null; }

    private List<KeyValuePair<string, int>>? _gemLevelStats;

    private List<KeyValuePair<string, int>> GemLevelStats() =>
        [.. CombatStatsLocked(observationTime).Where(s => s.Value != 0 && (s.Key.EndsWith("_gem_level_+", StringComparison.Ordinal) || s.Key.StartsWith(SpecificSkillLevel, StringComparison.Ordinal) || s.Key is "all_skill_gem_quality_+" or Thaumaturgy))];

    // Gemling Legionnaire's Advanced Thaumaturgy, "Gem Quality grants Socketed Skills an additional effect".
    private const string Thaumaturgy = "ascendancy_gemling_enable_thaumaturgy_quality_stats";

    private int SwordLevel(Poe2Gems.Gem gem, int level) =>
        _handsWorn.SwordLevels != 0 && gem.Kind != Poe2Gems.SupportKind && gem.Weapons is { Count: > 0 } weapons
            && weapons.All(w => w is 3 or 8)
        ? gem.At(level + _handsWorn.SwordLevels)?.GemLevel ?? level : level;

    // A gem as good as its item and what the player adds.
    private Poe2Gems.Gem AtQuality(Poe2Gems.Gem gem, Item? item)
    {
        _gemLevelStats ??= GemLevelStats();
        int added = _gemLevelStats.FirstOrDefault(s => s.Key == "all_skill_gem_quality_+").Value;
        bool further = _gemLevelStats.Any(s => s.Key == Thaumaturgy);
        int quality = Math.Clamp((item?.Quality ?? 0) + added, 0, Poe2Gems.MaximumQuality);
        if (gem.Quality == quality && (gem.FurtherQuality == further || quality == 0) || _gemTable.FindRow(gem.Row) is not { Quality: 0 } plain) return gem;
        return item is null ? plain.WithQuality(quality, further) : plain.As(item, added, further);
    }

    // "+{0}% to Quality of all Skills": the skill of a slot (and those socketed in a meta gem) as good as its item and that.
    private void SetGemQuality(byte slot)
    {
        if (_gems.TryGetValue(slot, out var g) && AtQuality(g.Gem, _gemItems.GetValueOrDefault(slot)) is var better && !ReferenceEquals(better, g.Gem)) _gems[slot] = (better, g.Level);
        if (_supports.TryGetValue(slot, out var sockets))
            foreach (var (socket, s) in sockets.Where(s => s.Value.Gem.Kind != Poe2Gems.SupportKind).ToList())
                sockets[socket] = (AtQuality(s.Gem, _gemItems.GetValueOrDefault(slot)?.Sockets.ElementAtOrDefault(socket)?.Gem), s.Level);
    }

    // The Actor skill of the gem behind a skill id (InstanceGemsPoe2.GemSkillId(slot)) with its supports, for a hand.
    internal GrantedSkillPoe2? GemSkill(uint skillId, InstanceGemsPoe2.Hand hand) =>
        SetOfRecord(skillId) is { } set ? UnderSetOf(set, () => GemSkillOf(skillId, HandNow())) : GemSkillOf(skillId, hand);

    private GrantedSkillPoe2? GemSkillOf(uint skillId, InstanceGemsPoe2.Hand hand)
    {
        uint slot = InstanceGemsPoe2.SlotOf(skillId);
        if (slot >= InstanceGemsPoe2.GemSlotCount) return null;
        SetGemQuality((byte)slot);
        if (!_gems.TryGetValue((byte)slot, out var g)) return null;
        if (MainHand is null) hand = UnarmedHand(g.Gem, WithoutUnarmed(hand));
        return WithFuse(InstanceGemsPoe2.Skill(WithSupportQuality(g.Gem, (byte)slot), EquippedLevel(g.Gem, g.Level, (byte)slot), (int)slot, hand, SupportsOf((byte)slot), playerRecoveryPercent: PlayerCooldownRecovery(), playerStats: SkillPlayerStats()))
            is { } skill ? WithMoreTraps(WithShiftingSpeed(WithPerfectWindow(WithSerpent(WithSquire(skill), g.Gem), g.Gem)), g.Gem) : null;
    }

    internal IReadOnlyList<(Poe2Gems.Gem Gem, int Level)> SupportsOf(byte slot) =>
        slot == byte.MaxValue && MainHandInventory.Items.FirstOrDefault()?.Item is { InherentSkill: { } innate } held && (Poe2Uniques.IsReflectionWeapon(held) || Poe2GrantedSkillItems.Current?.For(held)?.TypeHash == innate.TypeHash)
            ? [.. InherentSupports(innate)] :
        slot == byte.MaxValue - 1 && BlockingItem is { InherentSkill: { } blocks } && blocks.TypeHash == BlockingGem?.Hash ? [.. InherentSupports(blocks)] :
        slot is >= FirstModSkillSlot and < 128 ? ModSkillOf((byte)(slot - FirstModSkillSlot)) is { } own ? [.. InherentSupports(own.Nested)] : [] :
        !_supports.TryGetValue(slot, out var sockets) ? [] : GrantedSockets(slot) is { } open ? [.. sockets.Where(s => s.Key < open).Select(s => s.Value)] : [.. sockets.Values];

    private IEnumerable<byte[]> GemMessages() => _gemChanges;

    // C→S 0x5f / 0x60 / 0x61: the uncut gem named leaves its inventory, the chosen gem takes the first free slot (or the one
    // asked for) at the uncut gem's tier, and its skill goes to the client (Actor update, then the skill list: 0x66 in
    // full, as the skill is new to it, SkillListUpdate). A support gem cut from an uncut support gem goes to the main
    // inventory instead (wave 46), to be socketed. Nothing goes out when the request names no uncut gem of ours or no gem
    // of its kind, or there is no room: the client's window stays as it is.
    // The uncut gem may be in the main inventory or a stash tab (any inventory a click may name but the cursor): the
    // window keeps the inventory of the item it was opened on (+0x424) and sends it as is. Live 2026-11-30 an uncut gem
    // engraved in stash tab 0 sent 005F 00 900D0738 00000800 00000005, and the server, which took the main inventory
    // only, answered nothing; the same gem moved to the inventory (00000001 00000012) was cut.
    private IReadOnlyList<byte[]> CutGem(InstanceGemsPoe2.CutGem cut)
    {
        if (InventoryOf(cut.InventoryId) is not { } from || from == _cursor || from.Find(cut.ItemId) is not { } entry) return [];
        if (_gemTable.UncutByHash(entry.Item.TypeHash) is not { } uncut) return [];
        // 0x60 naming the skill slots and a gem item there is an upgrade, not a cut: live 2026-11-29 Gemcutting Unearth to
        // level 2 sent 0060 00 00000001 00000002 0000003F 00000001 FF (main inventory, the uncut gem, the skill slots'
        // inventory, Unearth's item), and reading the last u32 as the gem to cut made a Leap Slam.
        if (cut.Target == _skillSlots.InventoryId) return UpgradeGem(from, entry, uncut, cut.Key);
        if (cut.Target == _ascendancySkills.InventoryId) return [];   // a granted gem's level is the character's
        if (_gemTable.Resolve(cut.Key) is not { } gem) return [];
        // A support gem from an uncut support gem, a skill gem from an uncut skill gem, a spirit gem (Demon Magus ...) from an
        // uncut spirit gem (ReservationGemUncut), of at least the gem's SkillGems CraftingLevel (0: a lineage support or
        // another gem that is never cut). The Spirit a gem reserves is the persistent skills' (InstanceSessionPoe2.Buffs.cs).
        if (gem.Kind != uncut.Kind || !gem.CutFrom(uncut.Tier)) return [];
        if (gem.Kind == Poe2Gems.SupportKind) return cut.Into is { } into ? CutSupportInto(from, entry, gem, into) : CutSupport(from, entry, gem);
        // The slot the window was opened from; one that is taken or not the character's is refused, not replaced by another.
        if (cut.Slot is { } chosen && (chosen >= OpenSkillSlots || _gems.ContainsKey((byte)chosen))) return [];
        byte? free = (cut.Slot ?? cut.Target) is { } target && target < OpenSkillSlots && !_gems.ContainsKey((byte)target)
            ? (byte)target
            : Enumerable.Range(0, OpenSkillSlots).Select(s => (byte)s).FirstOrDefault(s => !_gems.ContainsKey(s), (byte)255) is var s && s != 255 ? s : null;
        if (free is not { } slot) return [];
        int level = Math.Max(1, uncut.Tier);
        if (!gem.HasLevel(level)) return [];    // the "Coming Soon" placeholders have level 1 only: the uncut gem is not spent on them
        if (InstanceGemsPoe2.Skill(gem, EquippedLevel(gem, level), slot, HandOf(_player.Skills), playerRecoveryPercent: PlayerCooldownRecovery(), playerStats: SkillPlayerStats()) is not { } skill) return [];
        var messages = new List<byte[]>();
        if (from.Take(entry.Id, 1) is { } taken) messages.Add(taken);
        OwnKept(slot);
        _gems[slot] = (gem, level);
        EnterSlot(slot);
        _nextPersistentCheck = 0;
        _supports.Remove(slot);
        _gemItems.Remove(slot);
        if (SocketItem(slot) is { } socketed) messages.Add(socketed);
        GemsAtQuality();
        messages.AddRange(SupportsCounted());
        skill = WithPanelDamage(skill);
        _player = _player with { Skills = [.. (_player.Skills ?? []).Where(s => s.Id != skill.Id), skill] };
        messages.Add(SkillsUpdate([skill]));
        messages.Add(SkillListUpdate([skill.Id]));
        GemsAndItemsChanged();
        return messages;
    }

    // An uncut skill or spirit gem used on a socketed gem of its kind (1.0's window asks for both, 0x140b8e163, and lists
    // only gems of the uncut gem's kind): the gem goes to the uncut gem's level (only upward), the uncut gem is spent, and the gem item, the skill (an Actor update adding the same id replaces it) and the save follow.
    private IReadOnlyList<byte[]> UpgradeGem(Poe2Inventory from, Poe2Inventory.Entry uncutEntry, Poe2Gems.Uncut uncut, uint gemItemId)
    {
        if (_skillSlots.Find(gemItemId) is not { } target || !_gems.TryGetValue(target.X, out var socketed)
            || socketed.Gem.Kind != uncut.Kind) return [];   // a corrupted one too: it keeps what the corruption added (web:poe2wiki.net/wiki/Corrupted)
        byte slot = target.X;
        int level = Math.Max(1, uncut.Tier);
        // A gem without that level (seven spirit gems have a single one) stays as it is, and so does the uncut gem.
        if (level <= socketed.Level || !socketed.Gem.HasLevel(level)) return [];
        var messages = new List<byte[]>();
        if (from.Take(uncutEntry.Id, 1) is not { } taken) return [];
        messages.Add(taken);
        _gems[slot] = (socketed.Gem, level);
        messages.AddRange(RenewSlottedGem(target.Id, slot));
        GemChanged(slot);
        GemsAndItemsChanged();
        return messages;
    }

    // A changed gem of a skill slot: its item again (0xde: a new id) and its skill (an Actor update adding the same id
    // replaces it).
    private List<byte[]> RenewSlottedGem(uint itemId, byte slot)
    {
        var messages = new List<byte[]>();
        if (GemInventory(slot).Replace(itemId, SlotItem(slot)) is { } renewed) messages.Add(renewed);
        if (GemSkill(InstanceGemsPoe2.GemSkillId(slot), HandOf(_player.Skills)) is { } made)
        {
            var skill = WithPanelDamage(made);
            _player = _player with { Skills = [.. (_player.Skills ?? []).Where(s => s.Id != skill.Id), skill] };
            messages.Add(SkillsUpdate([skill]));
        }
        return messages;
    }

    // A support gem cut: the uncut gem's stack loses one, the support gem joins the main inventory (where the room is
    // checked first: nothing is spent without it; the cell of a last uncut gem of the main inventory is room).
    private IReadOnlyList<byte[]> CutSupport(Poe2Inventory from, Poe2Inventory.Entry uncut, Poe2Gems.Gem gem)
    {
        if (_mainInventory.FreeCell(1, 1) is null && (!IsBag(from.InventoryId) || uncut.Item.StackSize > 1)) return [];
        var messages = new List<byte[]>();
        if (from.Take(uncut.Id, 1) is not { } taken) return [];
        messages.Add(taken);
        if (_mainInventory.Add(GemItem(gem, 1, ["Base", "SkillGem", "Quality"]), 1, 1, 1) is { } added) messages.Add(added);
        ItemsChanged();
        return messages;
    }

    // A support gem cut into a socket (1.0's 0x61 with a gem): it goes in as a held one does, by the same rules, and the
    // uncut gem is spent for it. Without a chosen socket it takes the first empty one.
    private IReadOnlyList<byte[]> CutSupportInto(Poe2Inventory from, Poe2Inventory.Entry uncut, Poe2Gems.Gem gem, InstanceGemsPoe2.CutSocket into)
    {
        var made = new NewSupport(GemItem(gem, 1, ["Base", "SkillGem", "Quality"]), () => from.Take(uncut.Id, 1));
        var click = new InstanceGemsPoe2.SocketClick(true, into.InventoryId, into.ItemId, into.Socket, into.GrantedSkill);
        return into.GrantedSkill != InstanceGemsPoe2.Absent ? SocketInherentSupport(click, made)
            : into.InventoryId == _skillSlots.InventoryId || into.InventoryId == _ascendancySkills.InventoryId ? SocketGem(click, made) : [];
    }

    // A support gem on its way into a socket, and what takes it (or the uncut gem it is cut from) out of its inventory.
    private sealed record NewSupport(Item Item, Func<byte[]?> Take);

    private NewSupport? HeldSupport() => _cursor.Items.FirstOrDefault() is { } held ? new(held.Item, () => _cursor.Remove(held.Id)) : null;

    // Whether a 0x38 / 0x39 names a socket of a gem in the skill slots: the item is one of them, and the inventory is
    // the skill slots or one the grid moves do not know (the panel's +0x318 is not seen live yet).
    private bool IsGemSocket(InstanceGemsPoe2.SocketClick click) =>
        SlottedGem(click.InventoryId, click.ItemId) is not null
        && (click.InventoryId == _skillSlots.InventoryId || InventoryOf(click.InventoryId) is null);

    // Whether a skill gem may go into a meta gem's socket: no meta gem in another, and the user of the skill meets its attributes: the
    // player, or the Squire for his own (that one's, with what this gem in his socket gives him: inferred). Which types each meta gem takes
    // the client checks before it asks; of those only the Squire's text is checked here.
    private bool MetaTakes(Poe2Gems.Gem meta, byte slot, Poe2Gems.Gem gem, int level)
    {
        if (!meta.Effect.Is("Meta") || gem.Effect.Is("Meta")) return false;
        return meta.Effect.Id == Poe2Squire.Effect && Poe2Squire.Enabled ? SquireMeetsGem(slot, gem, level) : MeetsGemRequirements(gem, level);
    }

    // Move a held support gem (a skill gem into a meta gem) into an empty socket, or return the support to the empty cursor.
    // ReadSocketClick normalizes the direction for this build. The gem item is sent again with its sockets (0xde: a new id), the skill again with its supports
    // (an Actor update adding the same id replaces it) and the gems saved. Refused, with nothing sent: no gem there, a
    // socket out of range, a held item that is not a support gem, one of the same support already in the gem (PoE2
    // takes a support once per gem), an occupied socket, a taken-out support with the cursor full.
    // With cut the support is one just cut (CutSupportInto), not the held one.
    private IReadOnlyList<byte[]> SocketGem(InstanceGemsPoe2.SocketClick click, NewSupport? cut = null)
    {
        if (SlottedGem(click.InventoryId, click.ItemId) is not var (entry, slot)) return [];
        var sockets = _supports.TryGetValue(slot, out var found) ? found : new SortedList<int, (Poe2Gems.Gem Gem, int Level)>();
        int socket = cut is not null && click.Socket == InstanceGemsPoe2.Absent
            ? Enumerable.Range(0, InstanceGemsPoe2.MaximumSupportSockets + 1).First(i => !sockets.ContainsKey(i))
            : (int)Math.Min(click.Socket, int.MaxValue);
        if (socket >= entry.Item.Sockets.Count) return [];
        var messages = new List<byte[]>();
        if (click.Place)
        {
            if ((cut ?? HeldSupport()) is not { } made || _gemTable.FindHash(made.Item.TypeHash) is not { } support
                || sockets.ContainsKey(socket) || sockets.Values.Any(s => s.Gem.Row == support.Row)) return [];
            // Wave 46 follow-up: the support's level is its item's SkillGem i32 (Poe2Gems.Gem.ItemExperience), and a support the
            // skill cannot take (its types, SupportsPoe2.Compatible) stays on the cursor, as the client refuses it.
            int level = LevelOf(support, made.Item);
            var gem = _gems[slot].Gem;
            if (support.Kind != Poe2Gems.SupportKind)
            {
                if (!MetaTakes(gem, slot, support, level)) return [];
                support = support.As(made.Item);
            }
            // A meta gem's supports support it or a skill in it.
            else if (!sockets.Values.Select(s => s.Gem).Where(g => g.Kind != Poe2Gems.SupportKind).Prepend(gem)
                    .Any(g => SupportsPoe2.Taken(g, [.. sockets.Values.Where(s => s.Gem.Kind == Poe2Gems.SupportKind), (support, level)]).Any(s => s.Gem.Row == support.Row))
                || SupportRefused(support, sockets.Values.Select(s => s.Gem)) is not null) return [];
            if (made.Take() is not { } gone) return [];
            messages.Add(gone);
            sockets[socket] = (support, level);
            _supports[slot] = sockets;
            KeepSocketed(slot, socket, made.Item);
        }
        else
        {
            if (SlotItem(slot).Sockets[socket].Gem is not { } support || _cursor.Items.Count > 0) return [];
            if (_cursor.Add(support, 1, 1, 1) is not { } held) return [];
            messages.Add(held);
            sockets.Remove(socket);
        }
        messages.AddRange(RenewSlottedGem(entry.Id, slot));
        GemChanged(slot);
        messages.AddRange(SupportsCounted());
        messages.AddRange(SupportColoursChanged());
        GemsAndItemsChanged();
        return messages;
    }
}
