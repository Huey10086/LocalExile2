using System.Buffers.Binary;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The benches with an inventory of their own (Agents/docs/poe2-crafting-systems.md): the Forgemaster's Bench (three to
/// one), the Well of Souls and the Conquerors league's Reforging Bench. <see cref="InstanceBenchesPoe2"/> has the messages,
/// <see cref="Poe2Crafting"/> the rules. What lies in a bench is the character's: it is saved with its bench and lies there
/// again after a new login, whatever ended the last one.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    private static Poe2Inventory BenchInventory(int row)
    {
        // The rows of the league's bench and of gem reshaping are 1.0's only; the older client never opens them.
        var slot = InstanceInventoriesPoe2.PlayerDefaults.FirstOrDefault(s => s.Row == row);
        return new(InstanceInventoriesPoe2.InventoryId((byte)row), Math.Max((byte)1, slot.Width), Math.Max((byte)1, slot.Height));
    }

    private readonly Poe2Inventory _threeIn = BenchInventory(InstanceBenchesPoe2.ThreeToOneInputRow), _threeOut = BenchInventory(InstanceBenchesPoe2.ThreeToOneOutputRow),
        _well = BenchInventory(InstanceBenchesPoe2.WellRow), _leagueBench = BenchInventory(InstanceBenchesPoe2.LeagueBenchRow),
        _reshaping = BenchInventory(InstanceBenchesPoe2.GemReshapingRow), _anvil = BenchInventory(InstanceBenchesPoe2.AnvilRow),
        _emotions = BenchInventory(InstanceBenchesPoe2.EmotionRow), _instilled = BenchInventory(InstanceBenchesPoe2.InstilledRow);

    private IEnumerable<Poe2Inventory> BenchInventories => [_threeIn, _threeOut, _well, _leagueBench, _reshaping, _emotions, _instilled, _anvil];

    private Poe2Inventory? BenchInventoryOf(uint id) => BenchInventories.FirstOrDefault(b => b.InventoryId == id);

    /// <summary>What lies in the benches, by inventory id.</summary>
    public IReadOnlyList<(uint InventoryId, Poe2Inventory.Entry Entry)> BenchItems
    {
        get { lock (_lock) return [.. BenchInventories.SelectMany(b => b.Items.Select(e => (b.InventoryId, e)))]; }
    }

    // The window that is open (its 0x98 kind, 0: none) and the options last sent for the well's item.
    private byte _benchUi;
    private IReadOnlyList<ItemMod> _revealed = [];
    private Item? _revealedOn;   // the item they were drawn for

    /// <summary>The 0x98 kind of the reforging bench or well whose window is open, 0 for none.</summary>
    public byte BenchUi { get { lock (_lock) return _benchUi; } }

    /// <summary>The options the Well of Souls shows now.</summary>
    public IReadOnlyList<ItemMod> RevealOptions { get { lock (_lock) return _revealed; } }

    /// <summary>The rolls of the benches.</summary>
    public Random BenchRandom { get; set; } = ServerRandom.Create();

    private Poe2Crafting.Context BenchContext() =>
        new(_modTable, BenchRandom) { Data = CraftingData, TypeOf = id => _itemTypes.GetValueOrDefault(id), Uniques = Poe2Uniques.Current,
            TypeByHash = hash => _itemTypesByHash.GetValueOrDefault(hash) };

    // Which window a bench's inventory belongs to.
    private byte BenchUiOf(Poe2Inventory bench) => bench == _well ? InstanceBenchesPoe2.WellOfSoulsUi
        : bench == _leagueBench ? InstanceBenchesPoe2.LeagueBenchUi : bench == _reshaping ? InstanceBenchesPoe2.GemReshapingUi
        : bench == _anvil ? InstanceBenchesPoe2.AnvilUi : bench == _emotions || bench == _instilled ? InstanceBenchesPoe2.InstillingUi
        : InstanceBenchesPoe2.ReforgingBenchUi;

    // Whether an item may be laid into a bench now, and at which cell: with the bench's window open; into the three to one
    // bench's three slots (every second column) what is at most two cells wide, never into its output; into the well an
    // identified item with an unrevealed modifier; into the league's bench one with a Forgemark.
    private (int X, int Y)? BenchCell(Poe2Inventory bench, Item item, int width, int x)
    {
        if (BenchUiOf(bench) != _benchUi || _itemTypesByHash.GetValueOrDefault(item.TypeHash) is null) return null;
        if (bench == _threeIn) return width <= Poe2Crafting.ThreeToOneSlotWidth && x < bench.Width ? (x / 2 * 2, 0) : null;
        if (bench == _well) return item.Identified && UnrevealedIndex(item) >= 0 ? (0, 0) : null;
        if (bench == _leagueBench) return item.Identified && !item.Mirrored && !item.Corrupted
            && item.Mods.Any(m => m.Section == ModSection.Explicit && Poe2Crafting.IsForgemark(_modTable, m)) ? (0, 0) : null;
        if (bench == _anvil) return Poe2Crafting.RuneforgingOf(item, _itemTypesByHash[item.TypeHash], BenchContext()) is not null ? (0, 0) : null;
        if (bench == _reshaping) return Reshaped(item) is not null ? (0, 0) : null;
        if (bench == _emotions) return x < Emotions && CraftingData.Instilling?.Emotions.Contains(_itemTypesByHash[item.TypeHash].Id) == true ? (x, 0) : null;
        if (bench == _instilled) return Poe2Crafting.CanInstil(item, _itemTypesByHash[item.TypeHash], BenchContext()) ? (0, 0) : null;
        return null;
    }

    // The index of the first unrevealed desecrated modifier among the explicits, or -1.
    private int UnrevealedIndex(Item item) => item.Mods.Where(m => m.Section == ModSection.Explicit).ToList()
        .FindIndex(m => _modTable.ByHash(m.Hash)?.Id is Poe2Crafting.VeiledPrefix or Poe2Crafting.VeiledSuffix);

    private IReadOnlyList<byte[]>? HandleReforging(ReadOnlySpan<byte> message)
    {
        if (InstanceBenchesPoe2.ReadMove(message) is { } move) return MoveToBench(move);
        if (InstanceBenchesPoe2.ReadForgemark(message) is { } mark) return ApplyForgemark(mark);
        if (message.Length < 2) return null;
        switch (BinaryPrimitives.ReadUInt16BigEndian(message))
        {
            case InstanceBenchesPoe2.ThreeToOneConfirmId: return ReforgeThree();
            case InstanceBenchesPoe2.LeagueReforgeId: return ReforgeMarks();
            case InstanceBenchesPoe2.GemReshapeId: return ReshapeGem();
            case InstanceBenchesPoe2.ForgeId: return ForgeItem();
            case InstanceBenchesPoe2.InstilId: return InstilItem();
            case InstanceBenchesPoe2.RevealId: return RevealItem(reroll: false);
            case InstanceBenchesPoe2.RerollId: return RevealItem(reroll: true);
            case InstanceBenchesPoe2.ChooseId when message.Length >= 4: return ChooseReveal(message[3]);
            default: return null;
        }
    }

    private IReadOnlyList<byte[]> RefusedAtBench(string why)
    {
        CurrencyLog?.Invoke($"bench 0x{_benchUi:x}: {why}");
        return [];
    }

    // Ctrl + click: from the main inventory into the open bench, or out of it. The item only leaves when the other side takes it.
    private IReadOnlyList<byte[]> MoveToBench(InstanceBenchesPoe2.BenchMove move)
    {
        var bench = move.Message switch
        {
            InstanceBenchesPoe2.ThreeToOneMoveId => move.FromOutput ? _threeOut : _threeIn,
            InstanceBenchesPoe2.WellMoveId => _well,
            InstanceBenchesPoe2.GemMoveId => _reshaping,
            InstanceBenchesPoe2.AnvilMoveId => _anvil,
            InstanceBenchesPoe2.InstilMoveId => move.FromOutput ? _instilled : _emotions,
            _ => _leagueBench,
        };
        if (BenchUiOf(bench) != _benchUi) return RefusedAtBench("its window is not open");
        var from = move.FromMain ? _mainInventory : bench;
        if (from.Find(move.ItemId) is not { } entry) return RefusedAtBench($"item {move.ItemId} is not there");
        byte[]? added;
        if (!move.FromMain) added = _mainInventory.Add(entry.Item, entry.Width, entry.Height, ItemStack(entry));
        else if (bench == _threeIn) return LayIntoSlot(entry);
        else if (bench == _emotions) return LayEmotion(entry);
        else added = BenchCell(bench, entry.Item, entry.Width, 0) is { } at && bench.Items.Count == 0
            ? bench.Restore(entry.Item, entry.Width, entry.Height, (byte)at.X, (byte)at.Y) : null;
        if (added is null) return RefusedAtBench("no room, or not an item for it");
        var removed = from.Remove(entry.Id)!;
        BenchChanged(bench);
        return [removed, added];
    }

    // Into the three to one bench: onto a stack of its type with room for all of it, else into the first free slot.
    private IReadOnlyList<byte[]> LayIntoSlot(Poe2Inventory.Entry entry)
    {
        int stack = ItemStack(entry);
        for (int pass = 0; pass < 2; pass++)
            for (int x = 0; x < _threeIn.Width; x += Poe2Crafting.ThreeToOneSlotWidth)
            {
                if (BenchCell(_threeIn, entry.Item, entry.Width, x) is null) return RefusedAtBench("not an item for it");
                var there = _threeIn.Items.FirstOrDefault(e => e.X == x);
                bool fits = pass == 0 ? there is not null && stack > 1 && there.Item.TypeHash == entry.Item.TypeHash && there.Item.StackSize + entry.Item.StackSize <= stack
                    : there is null;
                if (!fits || _threeIn.Place(entry.Item, entry.Width, entry.Height, (byte)x, 0, stack) is not { } placed) continue;
                var removed = _mainInventory.Remove(entry.Id)!;
                ItemsChanged();
                return [removed, placed.Change];
            }
        return RefusedAtBench("its slots are full");
    }

    // Into the Instilling window's first free cell, one of the stack (ours: a recipe may want the same emotion twice).
    private const int Emotions = 3;

    private IReadOnlyList<byte[]> LayEmotion(Poe2Inventory.Entry entry)
    {
        int x = Enumerable.Range(0, Emotions).FirstOrDefault(i => _emotions.Items.All(e => e.X != i), Emotions);
        if (BenchCell(_emotions, entry.Item, entry.Width, x) is null
            || _emotions.Restore(entry.Item with { StackSize = 1 }, entry.Width, entry.Height, (byte)x, 0) is not { } added) return RefusedAtBench("no room, or not an item for it");
        var spent = _mainInventory.Take(entry.Id, 1)!;
        ItemsChanged();
        return [spent, added];
    }

    // C→S 0x29f: one emotion of each cell goes, the item takes their passive skill.
    private IReadOnlyList<byte[]> InstilItem()
    {
        if (_benchUi != InstanceBenchesPoe2.InstillingUi || _instilled.Items.FirstOrDefault() is not { } entry) return RefusedAtBench("nothing to instil");
        var emotions = _emotions.Items.OrderBy(e => e.X).ToList();
        if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { } type
            || Poe2Crafting.Instil(entry.Item, type, [.. emotions.Select(e => _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash)?.Id ?? "")], BenchContext()) is not { } made
            || _instilled.Replace(entry.Id, made) is not { } change) return RefusedAtBench("no result for these emotions and this item");
        List<byte[]> sent = [change];
        foreach (var e in emotions) sent.Add(_emotions.Take(e.Id, 1)!);
        ItemsChanged();
        return sent;
    }

    // The passive skills the worn items allocate ("Allocates {0}"; by graph id), each once and not those the character has.
    private IEnumerable<(ushort Node, ushort Choice)> InstilledPassives()
    {
        List<(ushort, ushort)>? granted = null;
        void Grant(int node)
        {
            if (node is > 0 and <= ushort.MaxValue && !(_passives.ContainsKey((ushort)node) && (!_passiveSets.TryGetValue((ushort)node, out byte set) || set == _weaponSet + 1))
                && granted?.Contains(((ushort)node, 0)) != true) (granted ??= []).Add(((ushort)node, 0));
        }
        if (CraftingData.Instilling is { } table)
            foreach (var item in WornItems())
                foreach (var m in item?.Mods ?? [])
                    if ((table.Mods.Contains(m.Hash) || m.Hash == table.EssenceMod) && m.Values.Count > 0) Grant(m.Values[0]);
        // The jewels in the tree: Megalomaniac's notables by their graph ids, Flesh Crucible's keystone.
        foreach (var e in _treeJewels.Items)
            if (e.Item.Rarity == ItemRarity.Unique && e.X < _passiveTree.Jewels.Slots.Count && _passives.ContainsKey(_passiveTree.Jewels.Slots[e.X].Node)
                && _itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) is { } type)
                foreach (var (id, value) in JewelStats(e.Item, type))
                    if (id.StartsWith("unique_jewel_grants_notable_hash_", StringComparison.Ordinal)) Grant(value);
                    else if (id == "local_vivisection_random_keystone_index") Grant(Poe2UniqueJewels.KeystoneOf(value));
        return granted ?? [];
    }

    // The options shown belong to the item that lay in the well.
    private void BenchChanged(Poe2Inventory? bench)
    {
        if (bench == _well) _revealed = [];
        ItemsChanged();
    }

    // C→S 0x2cd: the three items go, the result comes into the output slot (onto a stack of the same type there). Of stacks
    // one is taken from each in turn until three are gone (ours: the client only counts them).
    private IReadOnlyList<byte[]> ReforgeThree()
    {
        if (_benchUi != InstanceBenchesPoe2.ReforgingBenchUi) return RefusedAtBench("the Forgemaster's Bench is not open");
        var slots = _threeIn.Items.OrderBy(e => e.X).ToList();
        var inputs = new List<(Item, Poe2Items.ItemType)>();
        foreach (var e in slots)
        {
            if (_itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) is not { } type) return RefusedAtBench("an unknown item type");
            inputs.Add((e.Item, type));
        }
        if (Poe2Crafting.ThreeToOne(inputs, BenchContext(), id => _itemTypes.GetValueOrDefault(id),
                (unique, random, level) => unique.NameWords is [uint word, ..] && _itemTypesByHash.GetValueOrDefault(unique.TypeHash) is { } kind
                    ? Poe2Uniques.Current.Another(word, kind.Id, _itemTypes, random, level) : null) is not { } made
            || _itemTypesByHash.GetValueOrDefault(made.TypeHash) is not { } made_) return RefusedAtBench("no recipe for these items");
        made = WithInherentSkill(made);
        if (_threeOut.Items.FirstOrDefault() is { } waiting && (waiting.Item.TypeHash != made.TypeHash || waiting.Item.StackSize >= made_.MaxStack))
            return RefusedAtBench("its output is not empty");
        var taken = slots.ToDictionary(e => e.Id, _ => 0);
        for (int left = Poe2Crafting.ThreeToOneItems; left > 0;)
            foreach (var e in slots)
                if (left > 0 && taken[e.Id] < e.Item.StackSize) { taken[e.Id]++; left--; }
        if (_threeOut.Add(made, made_.Width, made_.Height, made_.MaxStack) is not { } added) return RefusedAtBench("its output is not empty");
        var sent = new List<byte[]>();
        foreach (var (id, count) in taken)
            if (count > 0 && _threeIn.Take(id, count) is { } change) sent.Add(change);
        sent.Add(added);
        ItemsChanged();
        return sent;
    }

    // C→S 0x9d: a Forgemark from the inventory onto the modifier the player picked. Not on a worn item (0x142155d00).
    private IReadOnlyList<byte[]> ApplyForgemark(InstanceBenchesPoe2.Forgemark use)
    {
        if (InventoryOf(use.InventoryId) is not { } from || from.Find(use.ItemId) is not { } mark || InventoryOf(use.TargetInventoryId) is not { } into
            || into.Find(use.TargetId) is not { } target || ReferenceEquals(mark, target)) return RefusedAtBench("the Forgemark or its target is not there");
        if (EquipmentRowOf(into.InventoryId) is not null) return RefusedAtBench("the target is equipped");
        if (into == _well) return RefusedAtBench("Items in the Well of Souls slot cannot be modified");
        if (_itemTypesByHash.GetValueOrDefault(mark.Item.TypeHash) is not { } markType || _itemTypesByHash.GetValueOrDefault(target.Item.TypeHash) is not { } type
            || CraftingData.Forgemarks.GetValueOrDefault(markType.Id) is not { } rule || use.ModIndex > byte.MaxValue
            || Poe2Crafting.Forgemark(rule, target.Item, type, (int)use.ModIndex, BenchContext()) is not { } marked)
            return RefusedAtBench("this Forgemark does not go on this modifier");
        if (into.Replace(target.Id, marked) is not { } change || from.Take(mark.Id, 1) is not { } spent) return [];
        BenchChanged(into);
        return [change, spent];
    }

    // C→S 0x26d: every Forgemark of the item in the bench becomes a fractured modifier.
    private IReadOnlyList<byte[]> ReforgeMarks()
    {
        if (_benchUi != InstanceBenchesPoe2.LeagueBenchUi || _leagueBench.Items.FirstOrDefault() is not { } entry) return RefusedAtBench("nothing to reforge");
        if (_itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { } type || Poe2Crafting.Reforge(entry.Item, type, BenchContext()) is not { } made
            || _leagueBench.Replace(entry.Id, made) is not { } change) return RefusedAtBench("the item cannot be reforged");
        ItemsChanged();
        return [change];
    }

    // The uncut gem a gem becomes (the client's check 0x14212df10): not corrupted, mirrored or with a gem in its sockets, one
    // that an uncut gem can be cut into, of its own level; a support gem's is its tier, a spirit gem's starts at 4.
    private Poe2Gems.Uncut? Reshaped(Item item)
    {
        if (item.Corrupted || item.Mirrored || item.Sockets.Any(s => s.Gem is not null) || _gemTable.FindHash(item.TypeHash) is not { } gem) return null;
        int lowest = gem.CraftingLevel >= 0 ? gem.CraftingLevel : gem.SupportData?.CraftingLevel ?? 0;
        if (lowest <= 0) return null;
        int tier = gem.Kind == Poe2Gems.SupportKind ? Math.Clamp(lowest, 1, 5) : Math.Clamp(LevelOf(gem, item), gem.Kind == Poe2Gems.SpiritKind ? 4 : 1, 20);
        return _gemTable.UncutGems.FirstOrDefault(u => u.Kind == gem.Kind && u.Tier == tier && CraftingData.UncutGold.ContainsKey(u.Id));   // not a quest's own
    }

    // C→S wire 0x26e: the gem in the window becomes that uncut gem for its gold; quality and added sockets are lost. It lies
    // in the gem's place (inferred: the client only shows what it "will be"), so a full bag loses nothing.
    private IReadOnlyList<byte[]> ReshapeGem()
    {
        if (_benchUi != InstanceBenchesPoe2.GemReshapingUi || _reshaping.Items.FirstOrDefault() is not { } entry) return RefusedAtBench("no gem to reshape");
        if (Reshaped(entry.Item) is not { } uncut || _itemTypesByHash.GetValueOrDefault(uncut.Hash) is not { } type
            || !CraftingData.UncutGold.TryGetValue(type.Id, out int cost)) return RefusedAtBench("the gem cannot be reshaped");
        if (cost > _gold) return [.. RefusedAtBench($"{cost} gold needed"), GoldMessage()];
        if (_reshaping.Replace(entry.Id, Poe2Items.Create(type)) is not { } change) return [];
        using var together = SaveTogether();   // the uncut gem and its gold
        _gold -= (uint)cost;
        ItemsChanged();
        ProgressChanged();
        return [change, GoldMessage()];
    }

    // C→S 0x17e: the item in the anvil becomes its runeforged base for the recipe's materials, in its place. They are taken from the
    // main inventory (ours: where the client counts them is not traced).
    private IReadOnlyList<byte[]> ForgeItem()
    {
        if (_benchUi != InstanceBenchesPoe2.AnvilUi || _anvil.Items.FirstOrDefault() is not { } entry
            || _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { } type) return RefusedAtBench("nothing to forge");
        var context = BenchContext();
        if (Poe2Crafting.RuneforgingOf(entry.Item, type, context) is not { } recipe) return RefusedAtBench("no recipe for this item");
        if (Poe2Crafting.ForgingRefusal(entry.Item, recipe, Poe2Benches.LeagueBits(_questFlags)) is { } why) return RefusedAtBench(why);
        var needed = new List<(uint Hash, int Count)>();
        foreach (var (id, count) in recipe.Materials)
            if (_itemTypes.GetValueOrDefault(id) is { } material && _mainInventory.Items.Where(e => e.Item.TypeHash == material.Hash).Sum(e => e.Item.StackSize) >= count)
                needed.Add((material.Hash, count));
            else return RefusedAtBench($"{count} {id} needed");
        if (Poe2Crafting.Runeforge(entry.Item, recipe, context) is not { } made || _anvil.Replace(entry.Id, made) is not { } change)
            return RefusedAtBench("this recipe is not served");
        using var together = SaveTogether();   // the item, its materials and the anvil's flag
        List<byte[]> sent = [change];
        foreach (var (hash, count) in needed)
        {
            int left = count;
            foreach (var stack in _mainInventory.Items.Where(e => e.Item.TypeHash == hash).ToList())
            {
                int take = Math.Min(left, stack.Item.StackSize);
                if (take > 0 && _mainInventory.Take(stack.Id, take) is { } spent) sent.Add(spent);
                left -= take;
            }
        }
        ItemsChanged();
        sent.AddRange(SetQuestFlags([Poe2Benches.AnvilUsed]));
        return sent;
    }

    // C→S 0x278 / 0x279: the options of the well's unrevealed modifier. The first reveal uses an active Omen of Abyssal
    // Echoes ("reroll the choices once", web:poe2wiki.net/wiki/Omen_of_Abyssal_Echoes) and gives the modifier its reroll; a reroll
    // draws a new seed. The same item shows the same options again until then, in another session too.
    private IReadOnlyList<byte[]> RevealItem(bool reroll)
    {
        if (_benchUi != InstanceBenchesPoe2.WellOfSoulsUi || _well.Items.FirstOrDefault() is not { } entry || UnrevealedIndex(entry.Item) is not (>= 0 and int index)
            || _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { } type) return RefusedAtBench("nothing to reveal");
        var explicits = entry.Item.Mods.Where(m => m.Section == ModSection.Explicit).ToList();
        int[] values = [.. explicits[index].Values];
        if (values.Length <= Poe2Crafting.VeiledRevealedStat) return RefusedAtBench("an unknown unrevealed modifier");
        var sent = new List<byte[]>();
        Poe2Inventory.Entry? omen = null;
        if (reroll)
        {
            if (values[Poe2Crafting.VeiledRevealedStat] == 0 || values[Poe2Crafting.VeiledRerollsStat] <= 0) return RefusedAtBench("no reroll left");
            values[Poe2Crafting.VeiledRerollsStat]--;
            values[Poe2Crafting.VeiledSeedStat] = NextSeed(values[Poe2Crafting.VeiledSeedStat]);
        }
        else if (values[Poe2Crafting.VeiledRevealedStat] == 0)
        {
            values[Poe2Crafting.VeiledRevealedStat] = 1;
            if ((omen = ActiveOmenEntries().FirstOrDefault(o => o.Type.Id.EndsWith("/" + Poe2Crafting.OmenAbyssalEchoes, StringComparison.Ordinal)).Entry) is not null)
                values[Poe2Crafting.VeiledRerollsStat] = 1;
        }
        explicits[index] = explicits[index] with { Values = values };
        var item = entry.Item with { Mods = [.. entry.Item.Mods.Where(m => m.Section != ModSection.Explicit), .. explicits] };
        var options = Poe2Crafting.Reveal(item, type, _modTable, index, bones: CraftingData.AbyssBones);
        if (options.Count == 0) return RefusedAtBench("no modifier to reveal");
        if (!values.SequenceEqual(entry.Item.Mods.Where(m => m.Section == ModSection.Explicit).ElementAt(index).Values))
        {
            sent.Add(_well.Replace(entry.Id, item)!);
            if (omen is not null && SpendOmen(omen) is { } spent) sent.Add(spent);
            ItemsChanged();
        }
        _revealedOn = _well.Items[0].Item;
        _revealed = [.. options.Select(o => o with { Flags = ItemMod.DesecratedFlag })];
        sent.Add(InstanceBenchesPoe2.RevealOptions(_revealed));
        return sent;
    }

    // Another seed than the last (veiled_mod_seed: 0 to 32767).
    private int NextSeed(int last)
    {
        int next = BenchRandom.Next(0, 32767);
        return next >= last ? next + 1 : next;
    }

    // C→S 0x27b: the option takes the unrevealed modifier's place.
    private IReadOnlyList<byte[]> ChooseReveal(byte option)
    {
        if (_benchUi != InstanceBenchesPoe2.WellOfSoulsUi || option >= _revealed.Count || _well.Items.FirstOrDefault() is not { } entry || !ReferenceEquals(entry.Item, _revealedOn)
            || _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { } type
            || Poe2Crafting.Revealed(entry.Item, type, _modTable, UnrevealedIndex(entry.Item), _revealed[option]) is not { } made
            || _well.Replace(entry.Id, made) is not { } change) return RefusedAtBench($"no option {option}");
        BenchChanged(_well);
        return [change];
    }
}
