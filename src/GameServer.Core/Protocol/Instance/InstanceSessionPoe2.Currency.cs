using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Currency used on items (PORTING-POE2.md, wave 39): C→S 0x8f names the orb and the target, the server rolls
/// the change (<see cref="Poe2Currency"/>), replaces the target and spends one orb, each as an inventory change (0xde).
/// The crafted item is saved with its rarity and mods (<see cref="SavedItem"/>), the main hand's too.</summary>
public sealed partial class InstanceSessionPoe2
{
    internal Poe2ModTable _modTable = Poe2ModTable.Empty;

    private void InitCurrency(Poe2ModTable? mods) => _modTable = mods ?? Poe2ModTable.Empty;

    /// <summary>The spell the main hand grants (the wand's Chaos Bolt) as the server hits with it, or null.</summary>
    public AttackPoe2? WeaponSpell { get { lock (_lock) return _player.Skills?.FirstOrDefault(s => s.Id == Poe2StartingSkills.WeaponGrantedSkillId)?.Spell; } }

    /// <summary>A line for each currency use that did nothing, and why.</summary>
    public Action<string>? CurrencyLog { get; set; }

    /// <summary>The inventories an orb and its target may be in: the main inventory, the cursor and the equipment.</summary>
    private Poe2Inventory? CraftingInventoryOf(uint id) => InventoryOf(id);

    /// <summary>The crafting data (wave 72: essences, runes, the Greater / Perfect orbs' minimum levels); the Gateway's
    /// data/poe2/crafting.json by default.</summary>
    public Poe2CraftingData CraftingData { get; set; } = Poe2CraftingData.Shared;

    /// <summary>The unique an Orb of Chance makes of a base, or null when the base has none (the unique items'
    /// code sets it); without it the Orb of Chance is refused.</summary>
    public Func<Poe2Items.ItemType, Random, Item?>? UniqueRoller { get; set; }

    /// <summary>The Omen of the Ancients' unique of the item's class (Poe2Uniques.ClassUnique); without it the omen is
    /// not used.</summary>
    public Func<Poe2Items.ItemType, int, Random, Item?>? ClassUniqueRoller { get; set; }

    /// <summary>The bases that unique can come on (Poe2Uniques.ClassBases).</summary>
    public Func<Poe2Items.ItemType, IReadOnlyList<Poe2Items.ItemType>>? ClassUniqueBases { get; set; }

    /// <summary>Whether Hinekora's Lock may be used (Game_POE2_HINEKORAS_LOCK, off by default). An item that is locked stays
    /// so either way.</summary>
    public bool HinekorasLock { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_HINEKORAS_LOCK") == "1";

    /// <summary>The item types (Ids) of the omens in the main inventory that a right-click (0x70) set active
    /// (<see cref="Item.Active"/>, not saved). The next currency an omen changes uses it.</summary>
    public IReadOnlyList<string> ActiveOmens { get { lock (_lock) return [.. ActiveOmenEntries().Select(o => o.Type.Id)]; } }

    private IEnumerable<(Poe2Inventory.Entry Entry, Poe2Items.ItemType Type)> ActiveOmenEntries() =>
        _mainInventory.Items.Where(e => e.Item.Active)
            .Select(e => (e, _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash))).Where(p => p.Item2 is not null).Select(p => (p.e, p.Item2!));

    /// <summary>Whether an item type is an omen: the types with the Toggleable component. Their Ids moved from
    /// Metadata/Items/Omens/ to Metadata/Items/Currency/ in 1.0; the older path counts too.</summary>
    public static bool IsOmen(Poe2Items.ItemType type) =>
        type.Components.Contains("Toggleable") || type.Id.Contains("/Omens/", StringComparison.Ordinal);

    // C→S 0x70 on an omen: it becomes active, or inactive again. The client shows it from the item's own data, so the
    // item is replaced. An active omen only counts in the main inventory (ClientStrings: "Omens can only be triggered while
    // in your main inventory").
    private IReadOnlyList<byte[]> ToggleOmen(Poe2Inventory.Entry omen) =>
        _mainInventory.Replace(omen.Id, omen.Item with { Active = !omen.Item.Active }) is { } change ? [change] : [];

    // C→S 0x90: the used item is named by its type and its cell. The client sends it instead of 0x8f when it goes on using a
    // currency whose item id it cannot know any more (0x140513b00: byte +0x30 of the use; the cursor's repeated use 0x140bff270).
    private IReadOnlyList<byte[]> UseItemOn(InstanceItemsPoe2.UseTypeOn use, ushort? preview = null)
    {
        var same = CraftingInventoryOf(use.InventoryId)?.Items.Where(e => e.Item.TypeHash == use.TypeHash).ToList() ?? [];
        var orb = same.FirstOrDefault(e => e.X == use.X && e.Y == use.Y) ?? same.FirstOrDefault();
        return UseItemOn(new InstanceItemsPoe2.UseOn(use.InventoryId, orb?.Id ?? 0, use.TargetInventoryId, use.TargetId), preview);
    }

    // A full stack of shards in the main inventory becomes its orb (CurrencyItems.FullStack_BaseItemType: ten Transmutation
    // Shards an Orb of Transmutation), whichever way it was filled: a pickup, a click, a vendor. It joins a stack
    // of that orb with room in the same bag or tab (a tester knows it so from the official game), else it takes the shards' place.
    // In the stash too, for what a tab keeps no more of than one stack (CurrencyTab_StackSize 0: the orbs' shards; the splinters
    // lie there by thousands): the orb goes where a Ctrl + click would put it, in a slotted tab its own slot, and takes the
    // shards' place elsewhere. Without room the shards stay as they are.
    // Looked for after a change of the inventory or tab only: what stayed for want of room waits for the same tab to change.
    // And only once the change has stood for ShardsSettleSeconds: the client was told of the full stack and of its removal within a
    // millisecond, and went on drawing ten shards in a cell that was free (live 2026-12-29, twice in the bag).
    private readonly Dictionary<Poe2Inventory, (uint Revision, double? Due)> _shardsSeen = [];

    /// <summary>How long a full stack of shards is shown before its orb takes its place, in seconds (ours: some frames of a slow client).</summary>
    public const double ShardsSettleSeconds = 0.3;

    private IEnumerable<byte[]> ShardsTick(double now)
    {
        if (CraftingData.Shards.Count == 0) yield break;
        bool made = false;
        foreach (var tab in new[] { _mainInventory }.Concat(_stashTabs).Concat(_guildTabsSent ? _guildTabs : []))
        {
            uint revision = tab.Revision;
            bool known = _shardsSeen.TryGetValue(tab, out var seen);
            if (!known || seen.Revision != revision) _shardsSeen[tab] = seen = (revision, known ? now + ShardsSettleSeconds : now);
            if (seen.Due is not { } due || now < due) continue;
            foreach (var e in tab.Items.Where(e => e.Item.StackSize > 1).ToList())
            {
                if (_itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) is not { } type || !CraftingData.Shards.TryGetValue(type.Id, out var full)
                    || e.Item.StackSize < full.Count || _itemTypes.GetValueOrDefault(full.Item) is not { Width: 1, Height: 1 } whole) continue;
                var orb = Poe2Items.Create(whole);
                if (!IsSlottedTab(tab))
                {
                    int most = StackLimit(tab, whole);
                    if (tab.Items.Any(o => o.Id != e.Id && o.Item.TypeHash == whole.Hash && o.Item.StackSize < most))
                    {
                        if (tab.Remove(e.Id) is not { } left) continue;
                        made = true;
                        yield return left;
                        if (tab.Add(orb, 1, 1, most) is { } joined) yield return joined;
                        continue;
                    }
                    if (tab.Replace(e.Id, orb) is not { } change) continue;
                    made = true;
                    yield return change;
                    continue;
                }
                int limit = StackLimit(tab, whole);
                if (StackLimit(tab, type) > full.Count || SlotTarget(tab, new(0, 0, 0, 1, 1, limit, orb), limit) is not { } slot
                    || tab.Remove(e.Id) is not { } gone) continue;
                made = true;
                yield return gone;
                if (tab.Place(orb, 1, 1, slot.X, slot.Y, limit) is { } placed) yield return placed.Change;
            }
            _shardsSeen[tab] = (revision, null);   // the one before the scan: what it changed itself is looked at once more
        }
        if (made) ItemsChanged();
    }

    // C→S 0x8f: the target is replaced by what the orb makes of it (a new item id, as PoE1's server does: the client
    // replaces an item only by a removal and an addition), then one orb leaves its stack. An unknown item, an orb used on
    // itself, a currency without an effect here or a target it cannot change gets no answer and spends nothing, but a line in
    // the log (CurrencyLog). A gem in the skill panel is a target too (CraftSlottedGem). Wave 72:
    // every currency of Poe2Crafting; the Orb of Chance may destroy the target (0xde removal; refused on worn items), the
    // Mirror of Kalandra puts a mirrored copy in the main inventory (refused without room), and each omen the use
    // consumed leaves its stack.
    // With a preview's number the use is only answered with what it would make (0x2d1), and refused on an item that is not
    // locked: there the outcome is not settled yet.
    private IReadOnlyList<byte[]> UseItemOn(InstanceItemsPoe2.UseOn use, ushort? preview = null)
    {
        IReadOnlyList<byte[]> Refused(string why)
        {
            CurrencyLog?.Invoke($"use of item {use.ItemId} (inventory {use.InventoryId}) on item {use.TargetId} (inventory 0x{use.TargetInventoryId:x}) refused: {why}");
            return [];
        }
        if (CraftingInventoryOf(use.InventoryId) is not { } from || from.Find(use.ItemId) is not { } orb) return Refused("the used item is not there");
        if ((use.TargetInventoryId == _skillSlots.InventoryId ? _skillSlots : use.TargetInventoryId == _ascendancySkills.InventoryId ? _ascendancySkills : CraftingInventoryOf(use.TargetInventoryId)) is not { } into
            || into.Find(use.TargetId) is not { } target) return Refused("the target is not there");
        if (ReferenceEquals(orb, target)) return Refused("the item is its own target");
        // ClientStrings.ItemErrorInAsyncTrade: a listed item cannot be modified. This includes
        // spending from a priced stack. An ordinary stash item or a withdrawn listing remains usable.
        if (orb.Item.Note is not null && IsMerchantTab(from) || target.Item.Note is not null && IsMerchantTab(into)) return Refused("a listed item cannot be modified");
        if (into == _well) return Refused("Items in the Well of Souls slot cannot be modified");   // VeiledItemCannotBeModifiedError
        if (_itemTypesByHash.GetValueOrDefault(orb.Item.TypeHash) is not { } orbType
            || _itemTypesByHash.GetValueOrDefault(target.Item.TypeHash) is not { } targetType) return Refused("an unknown item type");
        if (target.Item.HasUnresolvedSocket) return Refused("something in its sockets is not known here");
        if (preview is not null && target.Item.Foresight == 0) return Refused("no preview of an item that is not locked");
        if (target.Item.Original is not null) return Refused("gloves worn as Fists of Stone cannot be modified");   // "Unmodifiable" on them
        bool worn = IsWorn(into);
        var context = CurrencyContext(target.Item, worn);
        // The skill panel keeps its gem: a currency that may destroy it is for a gem in a bag (the client: "Item is currently equipped").
        if (orbType.Id == Poe2Crafting.CrystallisedCorruption && (into == _skillSlots || into == _ascendancySkills)) return Refused("the gem is in the skill panel");
        // A granted gem's level follows the character's (SyncGrantedGems), so a flux would be undone at the next level: ours.
        if (into == _ascendancySkills && Poe2Crafting.FluxLevel(orbType.Id) is not null) return Refused("the level of a granted gem follows the character's");
        // A unique of the class may need more room than the item: asked for every base it could have, before one is drawn, so that a
        // refusal says nothing about the result (ours, as below). From a stash tab with cells of its own the result may have to go
        // into the main inventory (KeepsPlace): then the room is asked for there, also for a waystone's or a tablet's other base.
        bool ownCells = SubStashOf(into) is not null || StashTypeOf(into) is byte tab && _stashLayouts.IsSlotted(tab) && _stashLayouts.SlotAt(tab, target.X, target.Y)?.Id != Poe2StashLayouts.CraftingSlot;
        bool InBag((byte Width, byte Height) size) => _mainInventory.CanHold(IsBag(from.InventoryId) && orb.Item.StackSize == 1 ? orb : null, size);
        IEnumerable<(byte Width, byte Height)> sizes =
            orbType.Id == Poe2Crafting.VaalCultivationOrb || orbType.Id == Poe2Crafting.OrbOfChance && context.Has(Poe2Crafting.OmenAncients)
                ? ClassUniqueBases?.Invoke(targetType).Select(b => (b.Width, b.Height)).Distinct() ?? []
            : ownCells && (orbType.Id == Poe2Crafting.AncientInfuser || orbType.Id == Poe2Crafting.VaalOrb && (_stashLayouts.WaystoneTier(targetType.Id) ?? targetType.WaystoneTier) is not null)
                ? [(targetType.Width, targetType.Height)] : [];
        if (!worn && sizes.Any(size => ownCells ? !InBag(size) : size != (targetType.Width, targetType.Height) && !into.CanHold(target, size)))
            return Refused("no room for every outcome");
        if (Poe2Crafting.Apply(orbType.Id, target.Item, targetType, context) is not { } outcome) return Refused($"{orbType.Name} does not apply to this {targetType.Name}{(Poe2Crafting.Refusal(orbType.Id, target.Item, context) is { } why ? $" ({why})" : "")}");
        if (preview is not null && (into == _skillSlots || into == _ascendancySkills)) return Refused("no preview of a gem in the skill panel");
        if (into == _skillSlots || into == _ascendancySkills) return CraftSlottedGem(from, orb, into, target, outcome) is { Count: > 0 } done ? done : Refused($"no rule for {orbType.Name} on a gem in the skill panel");
        if (outcome.Kind == Poe2Crafting.OutcomeKind.Destroyed && worn) return Refused("it would destroy a worn item");
        if (into == _treeJewels && outcome.Kind == Poe2Crafting.OutcomeKind.Changed && !StaysInTree(target, outcome.Item)) return Refused("its socket or the passive skills round it would not keep the new jewel");
        if (outcome.Kind == Poe2Crafting.OutcomeKind.Copied && _mainInventory.FreeCell(targetType.Width, targetType.Height) is null) return Refused("no room for the copy");
        var back = outcome.Returned ?? [];
        // The room is asked for all a random outcome could bring, so that a refusal says nothing about the one that was drawn: ours.
        if (outcome.MayReturn is { } any && any.FirstOrDefault(i => CellsFor([i]) > _mainInventory.FreeCells
            + (IsBag(into.InventoryId) && target.Item.StackSize == 1 && i.TypeHash != target.Item.TypeHash ? targetType.Width * targetType.Height : 0)) is not null) return Refused("no room for every outcome");
        if (CellsFor(back) > _mainInventory.FreeCells + (IsBag(into.InventoryId) && outcome.Kind == Poe2Crafting.OutcomeKind.Destroyed ? targetType.Width * targetType.Height : 0)) return Refused("no room for what comes out of it");
        if (preview is ushort number)
            return [InstanceForesightPoe2.Result(number, outcome.Kind == Poe2Crafting.OutcomeKind.Destroyed ? null : outcome.Item)];
        bool socketed = into == _treeJewels || into == _coins;
        var sheet = worn && !socketed ? CurrentSheet().Stats : null;
        if (socketed) NoteSheetKeys();
        // Another base of the class may be of another size (a unique of the Omen of the Ancients or a Vaal Cultivation Orb): where the
        // old one was when it fits there, else the first free place. What a stash tab with cells of its own does not hold where the old
        // item lay (a waystone of another tier, another unique, a tablet of another kind) goes into the main inventory: ours, the client's
        // checks do not ask where the item lies. Without room there nothing happens.
        if (outcome.Kind == Poe2Crafting.OutcomeKind.Changed && _itemTypesByHash.GetValueOrDefault(outcome.Item.TypeHash) is { } made && !worn
            && KeepsPlace(into, target, target.Item) is var home && (home && !KeepsPlace(into, target, outcome.Item)) is var leaves
            && (leaves || (made.Width, made.Height) != (targetType.Width, targetType.Height)))
        {
            if (!(leaves ? InBag((made.Width, made.Height)) : into.CanHold(target, (made.Width, made.Height)))) return Refused("no room for the new item");
            if (into.Remove(target.Id) is not { } gone || from.Take(orb.Id, 1) is not { } used) return [];
            var given = WithInherentSkill(outcome.Item);
            // The room was asked for above, the cells of the old item and of the last orb counted as free.
            var placed = leaves ? _mainInventory.Add(Unlisted(into, given), made.Width, made.Height, made.MaxStack)
                : into.Restore(given, made.Width, made.Height, target.X, target.Y) ?? into.Add(given, made.Width, made.Height, 1);
            // In the order they were made: the orb and the item may be in one inventory, whose revisions count up.
            List<byte[]> moved = [gone, used, .. placed is null ? Array.Empty<byte[]>() : [placed]];
            foreach (string omen in outcome.OmensUsed ?? [])
                if (SpendOmen(omen) is { } spentOmen) moved.Add(spentOmen);
            EquipmentCrafted(into, null, moved);
            return moved;
        }
        byte[]? change = outcome.Kind switch
        {
            Poe2Crafting.OutcomeKind.Destroyed => into.Remove(target.Id),
            Poe2Crafting.OutcomeKind.Copied => _mainInventory.Add(Unlisted(into, outcome.Item), targetType.Width, targetType.Height, 1),
            _ => into.Replace(target.Id, WithInherentSkill(outcome.Item)),
        };
        if (change is null || from.Take(orb.Id, 1) is not { } spent) return [];
        List<byte[]> replies = [change, spent];
        foreach (var item in back)
            if (_mainInventory.Add(item, 1, 1, _itemTypesByHash.GetValueOrDefault(item.TypeHash)?.MaxStack ?? 1) is { } returned) replies.Add(returned);
        foreach (string used in outcome.OmensUsed ?? [])
            if (SpendOmen(used) is { } omen) replies.Add(omen);
        EquipmentCrafted(into, sheet, replies);
        return replies;
    }

    // Worn to a currency's check: the equipment, and the jewels in the passive tree (the client's checks answer "Item is currently
    // equipped" for the inventory of row 23 too, 0x14214ed90). The Assassin's coins count the same way (ours).
    private bool IsWorn(Poe2Inventory inventory) => inventory == _treeJewels || inventory == _coins || EquipmentRowOf(inventory.InventoryId) is not null;

    // What a currency's rules need to know. A locked item's result comes from its own seed (Poe2Crafting.Apply).
    private Poe2Crafting.Context CurrencyContext(Item target, bool worn) =>
        new(_modTable, _random)
        {
            Data = CraftingData, Omens = [.. ActiveOmenEntries().Select(o => o.Type.Id)], TypeOf = id => _itemTypes.GetValueOrDefault(id), Unique = UniqueRoller,
            UniqueOfClass = ClassUniqueRoller, Uniques = Poe2Uniques.Current, Worn = worn, GemLevel = GemLevels, GemAtLevel = GemAtLevel, TypeByHash = hash => _itemTypesByHash.GetValueOrDefault(hash),
            OtherWorn = worn ? OtherWorn(target) : [], Tattoos = worn ? Tattooed() : [], CharacterLevel = _level, Locks = HinekorasLock,
        };

    private IReadOnlyList<Item> OtherWorn(Item target) => [.. Poe2Equipment.Rows.Select(row => Equipment[row].Items.FirstOrDefault()?.Item).OfType<Item>()
        .Where(i => !ReferenceEquals(i, target))];

    // The cells of the main inventory that items of one cell take: they fill the stacks that are there first (Poe2Inventory.Add).
    private int CellsFor(IReadOnlyList<Item> items) => items.GroupBy(i => i.TypeHash).Sum(g =>
    {
        int most = Math.Max(1, _itemTypesByHash.GetValueOrDefault(g.Key)?.MaxStack ?? 1);
        int open = _mainInventory.Items.Where(e => e.Item.TypeHash == g.Key).Sum(e => Math.Max(0, most - e.Item.StackSize));
        return (Math.Max(0, g.Sum(i => i.StackSize) - open) + most - 1) / most;
    });

    // Currency on a gem in its skill slot (live 2026-12-25: the client sends the same request for it, with the skill slots'
    // inventory): the gem keeps its place, level and supports and takes the rest of the outcome (sockets, quality).
    private IReadOnlyList<byte[]> CraftSlottedGem(Poe2Inventory from, Poe2Inventory.Entry orb, Poe2Inventory into, Poe2Inventory.Entry target, Poe2Crafting.Outcome outcome)
    {
        if (SlottedGem(into.InventoryId, target.Id) is not var (_, slot)) return [];
        if (outcome.Kind != Poe2Crafting.OutcomeKind.Changed || outcome.Item.TypeHash != target.Item.TypeHash || !_gems.ContainsKey(slot)
            || from.Take(orb.Id, 1) is not { } spent) return [];
        _gemItems[slot] = outcome.Item;
        int had = _gems[slot].Level;
        // Its skill takes the new quality and level at once.
        if (_gemTable.FindHash(outcome.Item.TypeHash) is { } plain) _gems[slot] = (plain.As(outcome.Item, AddedGemQuality()),
            Poe2Crafting.FluxLevel(_itemTypesByHash.GetValueOrDefault(orb.Item.TypeHash)?.Id ?? "") ?? _gems[slot].Level);
        List<byte[]> replies = [.. RenewSlottedGem(target.Id, slot), spent];
        if (outcome.Item.Quality != target.Item.Quality || _gems[slot].Level != had) GemChanged(slot);   // another socket alone changes no minion
        GemsAndItemsChanged();
        return replies;
    }

    // A gem item's level and the highest its table has.
    private (int Level, int Maximum)? GemLevels(Item item) => _gemTable.FindHash(item.TypeHash) is { Levels.Count: > 0 } gem
        ? (LevelOf(gem, item), gem.Levels[^1].GemLevel) : null;

    private Item? GemAtLevel(Item item, int level) => _gemTable.FindHash(item.TypeHash) is { } gem ? item with { GemExperience = gem.ItemExperience(level) } : null;

    // After an item was changed in place: the save and, for a worn one (sheet: the character sheet before) or a jewel in the
    // passive tree, what its stats change on the character.
    private void EquipmentCrafted(Poe2Inventory into, IReadOnlyList<(uint Key, int Value)>? sheet, List<byte[]> replies)
    {
        if (sheet is not null) ForgetCombatStats();
        ItemsChanged();
        if (into == _treeJewels || into == _coins)
        {
            replies.AddRange(TreeJewelsChanged());
            return;
        }
        // Local weapon values are also embedded in attack records, separate from the character sheet.
        if (sheet is not null && EquippedHands() != _handsWorn)
            replies.AddRange(EquipmentChanged());
        else
        {
            if (into == MainHandInventory) WeaponModsChanged();
            if (sheet is not null && !sheet.SequenceEqual(CurrentSheet().Stats)) replies.AddRange(EquipmentStatsMessages());
            if (sheet is not null) replies.AddRange(PassiveSkillRecordsChanged());   // its attack or cast speed, cooldown recovery, gem levels
        }
    }

    private static SavedMod SavedModOf(ItemMod m) => new(m.Hash, [.. m.Values], m.Flags, m.Veil);

    private static ItemMod RestoredMod(ModSection section, SavedMod m) => new(section, m.Hash, [.. m.Values]) { Flags = m.Flags, Veil = m.Veil };

    // C→S 0x2ce, or 0x2d0 by the currency's type: what a currency would make of a locked item. Nothing changes; a use the server
    // would refuse is answered as failed, and so is the form with a second item, whose use it does not know (0x2cf).
    private IReadOnlyList<byte[]> Foresee(InstanceForesightPoe2.Request request)
    {
        var result = request.Use is { } use ? UseItemOn(use, request.Number)
            : request.ByType is { } byType ? UseItemOn(byType, request.Number) : [];
        return result.Count > 0 ? result : [InstanceForesightPoe2.Failure(request.Number)];
    }

    internal SavedItem Saved(uint inventoryId, Poe2Inventory.Entry e) => Saved(inventoryId, e.X, e.Y, e.Item);

    internal SavedItem Saved(uint inventoryId, byte x, byte y, Item item)
    {
        item = item.Original ?? item;   // the gloves, not the Fists of Stone they are worn as
        List<SavedMod> Of(ModSection section) =>
            [.. item.Mods.Where(m => m.Section == section).Select(SavedModOf)];
        var mods = Of(ModSection.Explicit);
        var implicits = Of(ModSection.Implicit);
        var shown = (Rarity: (byte)item.Rarity, Name: item.NameWords, Unidentified: !item.Identified);
        if (item.Kept is { } kept)
        {
            mods = [.. mods.Take(item.FracturedCount), .. kept.Fractured, .. mods.Skip(item.FracturedCount), .. kept.Explicit];
            implicits.AddRange(kept.Implicit);
            if (kept.Shown is { } before && item.Rarity == ItemRarity.Normal) shown = before;
        }
        return new(inventoryId, x, y, item.TypeHash, item.StackSize,
            ItemLevel: item.ItemLevel == 1 ? (byte)0 : item.ItemLevel, Rarity: shown.Rarity,
            RequiredLevel: item.RequiredLevel, Mods: mods.Count > 0 ? mods : null, Implicits: implicits.Count > 0 ? implicits : null,
            Name: shown.Name.Count > 0 ? [.. shown.Name] : null, Unidentified: shown.Unidentified, Craft: SavedCraftOf(item),
            Note: string.IsNullOrEmpty(item.Note) ? null : item.Note, GemExperience: item.GemExperience,
            Tamed: item.Tamed is { } beast ? new(beast.Variety, beast.Rarity, [.. beast.Mods.Select(SavedModOf)]) : null,
            FlaskCharges: SavedFlaskCharges(inventoryId, item));
    }

    /// <summary>What crafting changed beyond the mods (wave 72): quality, corruption, fractured mods, a mirror copy, the
    /// corruption implicit (enchant list), the defence roll and equipment sockets. Keep the old hash array for
    /// runes and old saves. Jewels can carry mods, so keep the whole nested item too.</summary>
    private SavedCraft? SavedCraftOf(Item item)
    {
        if (item.UnresolvedCraft is { } original) return original;
        var enchants = item.Mods.Where(m => m.Section == ModSection.Enchant).Select(SavedModOf).Concat(item.Kept?.Enchants ?? []).ToList();
        byte fractured = (byte)(item.FracturedCount + (item.Kept?.Fractured.Count ?? 0));
        var sockets = item.Components.Contains("Mods") && item.Components.Contains("Sockets") && item.Sockets.Count > 0
            ? item.Sockets.Select(s => s.Gem?.TypeHash ?? s.Unresolved?.TypeHash ?? 0u).ToList() : null;
        Dictionary<int, SavedItem>? supports = item.KeptSupports is { } unplaced ? new(unplaced) : null;
        // The supports of an item's granted skills (the skill's number above the socket's four bits), or of a skill gem out of its slot.
        IReadOnlyList<Item> holders = item.InherentSkills.Count > 0 ? item.InherentSkills : item.Components.Contains("SkillGem") ? [item] : [];
        for (int n = 0; n < holders.Count; n++)
            for (int i = 0; i < holders[n].Sockets.Count; i++)
                if (holders[n].Sockets[i].Gem is { } support) (supports ??= [])[n << 4 | i] = Saved(0, 0, 0, support);
                else if (holders[n].Sockets[i].Unresolved?.Saved is { } kept) (supports ??= [])[n << 4 | i] = kept;
        // A granted skill's experience where it is not what the item level gives.
        Dictionary<int, int>? experience = null;
        for (int n = 0; n < item.InherentSkills.Count; n++)
            if (_gemTable.FindHash(item.InherentSkills[n].TypeHash) is { } own && !Poe2Uniques.IsReflectionWeapon(item)
                && item.InherentSkills[n].GemExperience != own.ItemExperience(GrantedGemLevel(item.ItemLevel)))
                (experience ??= [])[n] = item.InherentSkills[n].GemExperience;
        byte gemSockets = item.Components.Contains("SkillGem") && item.Sockets.Count > 0 && item.Sockets.Count != InstanceGemsPoe2.SupportSocketCount
            ? (byte)item.Sockets.Count : (byte)0;
        if (item.Quality == 0 && gemSockets == 0 && !item.Corrupted && fractured == 0 && !item.Mirrored && enchants.Count == 0 && sockets is null && supports is null && experience is null
            && item.DefenceBaseRoll == 0 && !item.Sanctified && item.DesecratedMinimumLevel == 0 && item.QualityType is null && item.GemLevelBonus == 0
            && !item.TwiceCorrupted && item.CorruptionResult == 0 && item.Foresight == 0 && item.Hatching is null && item.Siphon is null) return null;
        Dictionary<int, SavedItem>? jewels = null;
        if (sockets is not null)
            for (int i = 0; i < sockets.Count; i++)
                if (item.Sockets[i].Unresolved?.Saved is { } kept) (jewels ??= [])[i] = kept;
                else if (item.Sockets[i].Gem is { } gem && _itemTypesByHash.TryGetValue(gem.TypeHash, out var type) && Poe2Items.IsJewel(type))
                    (jewels ??= [])[i] = Saved(0, 0, 0, gem);
        return new(item.Quality, item.Corrupted, fractured, item.Mirrored, enchants.Count > 0 ? enchants : null,
            sockets, item.DefenceBaseRoll, jewels, supports, item.Sanctified, item.DesecratedMinimumLevel, false, gemSockets,
            item.QualityType?.Hash ?? 0, item.GemLevelBonus, item.TwiceCorrupted, item.CorruptionResult, item.Foresight, experience, item.Hatching?.Left ?? 0,
            item.Siphon is { } s ? new(s.Incubator, s.Kills, s.Level) : null, item.CatalystQuality,
            _itemTypesByHash.TryGetValue(item.TypeHash, out var plain) && Poe2Items.IsBejewelled(plain) ? (byte)0
                : (byte)item.Sockets.Select((k, i) => k.Colour == Poe2Items.JewelSocketColour ? 1 << i : 0).Sum());
    }

    // Restore only known types; a socket keeps the record of any other, of a jewel the data does not know as one and of an
    // unresolved unique jewel (UnresolvedSocket). A nested jewel uses the same mod checks as a loose one. Ignore any deeper sockets.
    private ItemSocket RestoredSocket(SavedCraft craft, int index, uint hash, SocketColour colour)
    {
        if (hash == 0) return new(colour);
        var jewel = craft.Jewels?.GetValueOrDefault(index) is { } record && record.TypeHash == hash ? record : null;
        if (RestorableType(hash, jewel) is not { } type || jewel is not null && (!Poe2Items.IsJewel(type) || IsUnresolvedUnique(jewel)))
            return new(colour) { Unresolved = new(hash, jewel) };
        if (jewel is not null)
        {
            var state = jewel.Craft is { } saved ? saved with { Sockets = null, Jewels = null } : null;
            return new(colour, Restored(type, jewel with { Stack = 1, Craft = state }));
        }
        return new(colour, Poe2Items.Create(type));
    }

    // A loose gem may still use the equipment hash array, with full records in Jewels
    // or in an older writer's GemSupports extension. Only promote unambiguous layouts.
    private static SavedCraft? ImportGemSockets(Item item, SavedCraft craft)
    {
        var hashes = craft.Sockets ?? [];
        if (!item.Components.Contains("Sockets") || item.InherentSkill is not null
            || hashes.Count > InstanceGemsPoe2.MaximumSupportSockets) return null;

        Dictionary<int, SavedItem> supports = [];
        bool Add(int index, SavedItem? gem) =>
            index is >= 0 and < InstanceGemsPoe2.MaximumSupportSockets && gem is { TypeHash: > 0 }
            && (supports.TryAdd(index, gem) || supports[index] == gem);

        if (craft.InherentSupports is { } current && !current.All(p => Add(p.Key, p.Value))) return null;
        if (craft.Jewels is { } jewels && !jewels.All(p => Add(p.Key, p.Value))) return null;
        foreach (var (key, data) in craft.Unknown ?? [])
        {
            if (!key.Equals("GemSupports", StringComparison.OrdinalIgnoreCase) || data.ValueKind == JsonValueKind.Null) continue;
            if (data.ValueKind != JsonValueKind.Object) return null;
            try
            {
                foreach (var property in data.EnumerateObject())
                    if (!int.TryParse(property.Name, out int index) || !Add(index, property.Value.Deserialize<SavedItem>(InstanceControl.Json)))
                        return null;
            }
            catch (JsonException) { return null; }
        }
        for (int i = 0; i < hashes.Count; i++)
        {
            if (supports.TryGetValue(i, out var gem))
            {
                if (hashes[i] != gem.TypeHash) return null;
            }
            else if (hashes[i] != 0) supports[i] = new SavedItem(0, 0, 0, hashes[i], 1);
        }
        return craft with
        {
            Sockets = null, Jewels = null, InherentSupports = supports,
            GemSockets = (byte)Math.Max(craft.GemSockets, hashes.Count),
        };
    }

    private Item WithCraft(Item item, SavedCraft? craft)
    {
        if (craft is null) return item;
        if (item.Components.Contains("SkillGem") && (craft.Sockets is { Count: > 0 } || craft.Jewels is { Count: > 0 }
            || craft.Unknown?.Keys.Any(k => k.Equals("GemSupports", StringComparison.OrdinalIgnoreCase)) == true))
        {
            if (ImportGemSockets(item, craft) is { } imported) craft = imported;
            else
            {
                // Do not choose one of two incompatible records or send an untrusted layout.
                // The owner can move the gem. Its original sockets survive every save.
                item = item with { UnresolvedCraft = craft };
                craft = craft with { Sockets = null, Jewels = null, InherentSupports = null, GemSockets = 0 };
            }
        }
        var enchants = (craft.Enchants ?? []).Select(m => RestoredMod(ModSection.Enchant, m)).Where(_modTable.Fits);
        var colour = _itemTypesByHash.TryGetValue(item.TypeHash, out var host) && Poe2Items.IsBejewelled(host, item)
            ? Poe2Items.JewelSocketColour : Poe2Crafting.AugmentSocketColour;
        // Keep a filled augment layout from older catalogs. A saved rune must not turn into
        // an unremovable jewel when a plain base gains unique-specific jewel sockets.
        if (colour == Poe2Items.JewelSocketColour && host is not null && !Poe2Items.IsBejewelled(host)
            && craft.Sockets?.Any(h => h != 0 && _itemTypesByHash.TryGetValue(h, out var guest) && guest.Socketable is not null) == true)
            colour = Poe2Crafting.AugmentSocketColour;
        var sockets = (craft.Sockets ?? []).Select((hash, i) => RestoredSocket(craft, i, hash, (craft.JewelSockets >> i & 1) != 0 ? Poe2Items.JewelSocketColour : colour)).ToList();
        // Before the supports: a skill's level gives its sockets.
        if (craft.InherentExperience is { } experience)
            item = item with { InherentSkills = [.. item.InherentSkills.Select((s, n) => experience.TryGetValue(n, out int own)
                ? Poe2ModSkills.Current.Socketed(s with { GemExperience = own }, _gemTable.FindHash(s.TypeHash)?.ItemLevel(own) ?? 1) : s)] };
        bool skillGem = item.InherentSkill is null && item.Components.Contains("SkillGem");
        bool meta = skillGem && _gemTable.FindHash(item.TypeHash)?.Effect.Is("Meta") == true;
        var supports = craft.InherentSupports ?? new Dictionary<int, SavedItem>();
        IEnumerable<KeyValuePair<int, SavedItem>> unplaced = supports;
        // A base's granted skill is an item of its own only for its supports; one the server does not give keeps them unplaced.
        if (supports.Count > 0 && item.InherentSkill is null && !skillGem && Poe2GrantedSkillItems.Current?.For(item) is { } granted)
            item = item with { InherentSkill = granted };
        if (supports.Count > 0 && (item.InherentSkill is not null || skillGem) || skillGem && craft.GemSockets > 0)
        {
            // The holders of the supports: the granted skills, or the gem itself.
            ItemSocket[][] slots = item.InherentSkills.Count > 0 ? [.. item.InherentSkills.Select(s => s.Sockets.ToArray())]
                : [[.. Enumerable.Repeat(new ItemSocket(Poe2Items.SupportSocketColour), Math.Clamp(
                    (int)craft.GemSockets, craft.Corrupted && craft.GemSockets > 0 ? 1 : InstanceGemsPoe2.SupportSocketCount, InstanceGemsPoe2.MaximumSupportSockets))]];
            unplaced = supports.Where(s => s.Key < 0 || s.Key >> 4 >= slots.Length || (s.Key & 0xf) >= InstanceGemsPoe2.MaximumSupportSockets).ToList();
            foreach (var (index, saved) in supports)
            {
                if (index < 0 || index >> 4 >= slots.Length || (index & 0xf) >= InstanceGemsPoe2.MaximumSupportSockets) continue;
                // A support, in a meta gem a skill gem too; without a gem table every gem stays as it is.
                var type = RestorableType(saved.TypeHash, saved);
                bool usable = type is not null && type.Components.Contains("SkillGem")
                    && (_gemTable.Count == 0 || _gemTable.FindHash(saved.TypeHash) is { } inner && (inner.Kind == Poe2Gems.SupportKind || meta
                        || item.InherentSkills.ElementAtOrDefault(index >> 4) is { } holder && _gemTable.FindHash(holder.TypeHash) is { } holderGem && SocketsInto(holderGem, inner)));
                // More sockets than the skill's level gives it now: a support that was in one stays (Poe2ModSkills.Socketed).
                while (slots[index >> 4].Length <= (index & 0xf)) slots[index >> 4] = [.. slots[index >> 4], new ItemSocket(Poe2Items.SupportSocketColour)];
                slots[index >> 4][index & 0xf] = usable ? slots[index >> 4][index & 0xf] with { Gem = Restored(type!, saved with { Stack = 1 }) }
                    : slots[index >> 4][index & 0xf] with { Unresolved = new(saved.TypeHash, saved) };
            }
            item = item.InherentSkills.Count > 0 ? item with { InherentSkills = [.. item.InherentSkills.Select((s, n) => s with { Sockets = slots[n] })] }
                : item with { Sockets = slots[0] };
        }
        if (item.InherentSkills.Count > 0) item = item with { InherentSkills = [.. item.InherentSkills.Select(Socketed)] };
        int explicits = item.Mods.Count(m => m.Section == ModSection.Explicit);
        return item with
        {
            KeptSupports = unplaced.Any() ? unplaced.ToDictionary() : null,
            // As saved: the currencies keep their own limits, and a 1.0 item can be above the corruption's 23 %.
            QualityType = craft.QualityType == 0 ? null : CraftingData.CatalystByHash(craft.QualityType)?.Kind ?? new(craft.QualityType, 0, ""), GemLevelBonus = skillGem ? craft.GemLevelBonus : (sbyte)0,
            Quality = craft.Quality, CatalystQuality = craft.CatalystQuality, Corrupted = craft.Corrupted, TwiceCorrupted = craft.TwiceCorrupted, CorruptionResult = craft.CorruptionResult, Mirrored = craft.Mirrored,
            Siphon = craft.Siphon is { } siphon && item.Components.Contains("Mods") ? new(siphon.Incubator, siphon.Kills, siphon.Level) : null,
            Foresight = item.Components.Contains("Mods") ? craft.Foresight : 0, Sanctified = craft.Sanctified, DesecratedMinimumLevel = craft.DesecratedMinimumLevel,
            Hatching = craft.Hatching > 0 ? new(craft.Hatching) : null,
            FracturedCount = (byte)Math.Min(craft.Fractured, explicits), Mods = [.. item.Mods, .. enchants],
            Sockets = sockets.Count > 0 ? sockets : item.Sockets,
            DefenceBaseRoll = item.Components.Contains("Armour") ? Math.Min(craft.DefenceRoll, Item.MaximumDefenceBaseRoll) : (byte)0,
        };
    }

    /// <summary>An item of the type as saved: its stack, item level and level requirement, its implicits (the saved rolls
    /// that are still the type's, or the type's fixed roll for a save without them: wave 42), and as a magic or rare item
    /// the explicit mods the mod table still knows with a value per stat (an unknown mod would stop the client; it stays
    /// in the save, InstanceSessionPoe2.KeptMods.cs) and a rare's name.</summary>
    internal Item Restored(Poe2Items.ItemType type, SavedItem saved)
    {
        var item = WithKeptMods(RestoredItem(type, saved), type, saved);
        if (saved.FlaskCharges is int charges && type.Flask is { } flask)
            item = item with { Charges = Math.Clamp(charges, 0, FlaskMaxCharges(item, type, flask)) };
        return string.IsNullOrEmpty(saved.Note) ? item : item with { Note = saved.Note };
    }

    // Without a count, a flask starts full on the bar and empty elsewhere. An explicit zero on the bar matters.
    private int? SavedFlaskCharges(uint inventory, Item item)
    {
        if (_itemTypesByHash.GetValueOrDefault(item.TypeHash) is not { Flask: { } flask } type) return null;
        int defaultCharges = inventory == _flasks.InventoryId ? FlaskMaxCharges(item, type, flask) : 0;
        return item.Charges == defaultCharges ? null : item.Charges;
    }

    // A known hash may still need a component the writer cannot encode.
    // Keep the original record in overflow or in its unresolved socket until it can be sent intact.
    private Poe2Items.ItemType? RestorableType(uint hash, SavedItem? saved = null) =>
        _itemTypesByHash.TryGetValue(hash, out var type) && Item.CanSerialize(type.Components)
        && (saved?.FlaskCharges is null || type.Flask is not null) ? type : null;

    // A saved unique whose name word is not in the loaded table (data/poe2/uniques.json missing or older than the save).
    // Restored knows only its base, and the next save would then lose the unique for good. The inventory, the stash and the
    // guild stash keep the record aside instead, as an unknown type's, and try it again on the next entry.
    private static bool IsUnresolvedUnique(SavedItem saved) =>
        saved.Rarity == (byte)ItemRarity.Unique && saved.Name is [uint word, ..] && Poe2Uniques.Current.ByWord(word) is null;

    private Item RestoredItem(Poe2Items.ItemType type, SavedItem saved)
    {
        var item = Poe2Items.Create(type, saved.Stack);
        if (saved.GemExperience > 0 && item.Components.Contains("SkillGem"))
            item = item with { GemExperience = saved.GemExperience };
        if (saved.Tamed is { } beast && item.Components.Contains("SkillGem"))   // a beast's gem and a spectre's, whose item has no TamedMonster component
            item = item with { Tamed = new(beast.Monster, beast.Rarity, [.. beast.Mods.Select(m => RestoredMod(ModSection.Explicit, m))]) };
        if (saved.ItemLevel > 0) item = item with { ItemLevel = saved.ItemLevel };
        if (saved.RequiredLevel is int required) item = item with { RequiredLevel = required };
        if (saved.Implicits is { } implicits)
            item = item with { Mods = [.. implicits.Select(m => RestoredMod(ModSection.Implicit, m)).Where(m => Poe2Items.ImplicitFits(type, m))] };
        // A unique (wave 70): its name word names it in Poe2Uniques, which keeps the mods that are still its own; its
        // crafted state (wave 72: quality, corruption, sockets ...) comes back on top.
        if (saved.Rarity == (byte)ItemRarity.Unique && saved.Name is [uint word, ..])
            return WithCraft(WithInherentSkill(Poe2Uniques.Current.Restore(item, word, (saved.Implicits ?? []).Concat(saved.Mods ?? [])
                .Select(m => RestoredMod(ModSection.Explicit, m)), !saved.Unidentified) ?? item), saved.Craft);
        var mods = (saved.Mods ?? []).Select(m => RestoredMod(ModSection.Explicit, m)).Where(m => _modTable.Fits(m) || TrialsEnabled && Poe2Relics.Fits(type, m)).ToList();
        // A magic or rare item an Orb of Annulment emptied keeps its rarity (its save has no mods at all); one whose mods the
        // table no longer knows is shown as a normal one.
        if (saved.Rarity is not ((byte)ItemRarity.Magic or (byte)ItemRarity.Rare) || !item.Components.Contains("Mods")
            || mods.Count == 0 && saved.Mods is { Count: > 0 }) return WithCraft(item, saved.Craft);
        return WithCraft(WithInherentSkill(item with
        {
            Rarity = (ItemRarity)saved.Rarity, Identified = !saved.Unidentified, Mods = [.. item.Mods, .. mods],
            NameWords = saved.Rarity == (byte)ItemRarity.Rare ? saved.Name ?? [] : [],
        }), saved.Craft);
    }

    // The main hand's granted spell takes the weapon's mods (Poe2Currency.WithWeaponMods): its base values are the
    // type's (Poe2StartingSkills.Granted), so a change of mods never compounds.
    private void WeaponModsChanged()
    {
        if (MainHandInventory.Items.FirstOrDefault() is not { } weapon || _itemTypesByHash.GetValueOrDefault(weapon.Item.TypeHash) is not { } type
            || Poe2StartingSkills.Granted(MainHand ?? type)?.Spell is not { } spell
            || _player.Skills?.FirstOrDefault(s => s.Id == Poe2StartingSkills.WeaponGrantedSkillId) is not { } granted) return;
        // The time stays the record's, which has the cast speed (WithPlainSpeed).
        var scaled = granted with { Spell = Poe2Currency.WithWeaponMods(spell, weapon.Item, _modTable) with { AttackMs = granted.Spell?.AttackMs ?? spell.AttackMs } };
        _player = _player with { Skills = [.. _player.Skills.Select(s => s.Id == granted.Id ? scaled : s)] };
    }
}
