using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The crafting benches' objects and the camp's Salvage Bench (PORTING-POE2.md, wave 106; <see cref="InstanceBenchesPoe2"/>
/// has the messages, <see cref="Poe2Benches"/> the objects and the rule; InstanceSessionPoe2.Reforging.cs the benches with
/// an inventory). Only with <see cref="Benches"/> (Game_POE2_BENCHES, on by default on 1.0): Renly's
/// "Finding the Forge" hand-in (his option with <c>craftingbench.DirtyTransition()</c>) takes the smithing tools and sets
/// the league flag <see cref="Poe2Benches.ToolsUsed"/>; a click on the bench walks up and opens its window (0x98 kind
/// 0x47); each item clicked there (C→S 0x7a) is salvaged into its quality currency and Artificer's Shards.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Whether the crafting stations are used (Game_POE2_BENCHES; the Gateway's <see cref="Poe2Benches.Enabled"/>).</summary>
    public bool Benches { get; set; }

    /// <summary>The roll of the quality between 5 % steps.</summary>
    public Random SalvageRandom { get; set; }

    /// <summary>The smithing tools Renly takes back (Finding the Forge).</summary>
    public const string CraftingBenchTools = Poe2QuestObjects.BenchTools;

    // The bench whose window is open (0: none).
    private uint _salvageBench;

    /// <summary>Whether the Salvage Bench window is open.</summary>
    public bool SalvageBenchOpen { get { lock (_lock) return _salvageBench != 0; } }

    // The player's creation blob: with the benches on, its league quest flag set holds the character's (the bench's
    // Targetable wants CraftingBenchToolsUsed); a flag set later reaches the client on the next area entry.
    private byte[] PlayerBlob() =>
        ((Benches ? ShownPlayer() with { LeagueQuestFlags = Poe2Benches.LeagueBits(_questFlags) } : ShownPlayer()) with { ClassRow = ShownClass(), InputDevice = PlayerInputPoe2.Mode(_clientDevice) }).Blob();

    private bool IsSalvageBench(int i) =>
        Benches && string.Equals(_objects[i].TypePath, Poe2Benches.SalvageBenchPath, StringComparison.OrdinalIgnoreCase);

    private bool IsBench(int i) => Benches && Poe2Benches.UiOf(_objects[i].TypePath) is not null;

    private bool BenchUnlocked(int i) => Poe2Benches.UnlockFlag(_objects[i].TypePath) is not { } flag || _questFlags.Contains(flag);

    // A click on a bench, once in reach: its window (the client keeps it untargetable without the league flag, but the
    // server checks the flag too).
    private byte[]? OpenBench(uint id)
    {
        if (ServerObjectIndex(id) is not int i || !IsBench(i) || !BenchUnlocked(i)) return null;
        byte ui = Poe2Benches.UiOf(_objects[i].TypePath)!.Value;
        (_salvageBench, _benchUi, _revealed) = (0, 0, []);
        if (ui != InstanceBenchesPoe2.SalvageBenchUi)
        {
            _benchUi = ui;
            return InstanceWaypointsPoe2.OpenUi(ui, id);
        }
        _salvageBench = id;
        return InstanceBenchesPoe2.OpenSalvageBench(id);
    }

    // C→S 0x7a (salvage an item) and code 0x36e (wire 0x371: a window closed); null for any other message.
    private IReadOnlyList<byte[]>? HandleBench(ReadOnlySpan<byte> message)
    {
        if (!Benches) return null;
        if (InstanceBenchesPoe2.ReadCloseUi(message) is byte kind)
        {
            if (kind == InstanceBenchesPoe2.SalvageBenchUi) _salvageBench = 0;
            else if (kind == _benchUi) (_benchUi, _revealed) = (0, []);
            return [];
        }
        if (HandleReforging(message) is { } reforging) return reforging;
        if (InstanceBenchesPoe2.ReadSalvage(message) is not { } salvage) return null;
        return SalvageItem(salvage.InventoryId, salvage.ItemId);
    }

    // The item goes and what it salvages into goes into the main inventory (onto its stacks first); nothing happens
    // without the window, for an item outside the main inventory, one that gives nothing, or without room. A reward whose
    // currency type is not loaded cannot be paid, so the item stays rather than go for a part of what it gives.
    private IReadOnlyList<byte[]> SalvageItem(uint inventoryId, uint itemId)
    {
        if (_salvageBench == 0 || inventoryId != _mainInventory.InventoryId || _mainInventory.Find(itemId) is not { } entry
            || entry.Item.HasUnresolvedSocket || _itemTypesByHash.GetValueOrDefault(entry.Item.TypeHash) is not { } type) return [];
        var rewards = Poe2Benches.Salvage(entry.Item, type, SalvageRandom);
        if (rewards.Count == 0 || rewards.Any(r => !_itemTypes.ContainsKey(r.Currency))) return [];
        var given = rewards.Select(r => (Type: _itemTypes[r.Currency], r.Count)).ToList();
        var stacks = given.SelectMany(g => Enumerable.Repeat(((byte)g.Type.Width, (byte)g.Type.Height),
            (g.Count + Math.Max(1, g.Type.MaxStack) - 1) / Math.Max(1, g.Type.MaxStack))).ToArray();
        if (!_mainInventory.CanHold(entry, stacks)) return [];
        var sent = new List<byte[]>();
        if (_mainInventory.Remove(itemId) is { } removed) sent.Add(removed);
        foreach (var (currency, count) in given)
            for (int left = count, stack = Math.Max(1, currency.MaxStack); left > 0; left -= stack)
                if (_mainInventory.Add(Poe2Items.Create(currency, Math.Min(left, stack)), currency.Width, currency.Height, currency.MaxStack) is { } added)
                    sent.Add(added);
        ItemsChanged();
        return sent;
    }

    // Renly's hand-in of the smithing tools (NPCTalk Script globals.craftingbench.DirtyTransition()): the tools leave the
    // inventory with their held flag, and the league flag goes on (the bench and its doodads are created again). With the
    // benches or with the quest objects on (wave 102: the Blacksmith's Chest gives the tools); the bench itself, its
    // transition and its window stay the benches' (Game_POE2_BENCHES=1).
    // Oswald takes the Hammer of Kamasa (globals.craftingbenchthreetoone, the Forgemaster's Bench) and Varek the Reforging
    // Hammer (globals.craftingbenchconquerors, the league's) the same way.
    private List<byte[]> DeliverBenchTools(NpcTalk talk)
    {
        var sent = new List<byte[]>();
        if (!(Benches || QuestObjectsOn) || Poe2Benches.HandInOf(talk.Script) is not { } handIn || _questFlags.Contains(handIn.Unlocks)) return sent;
        using var together = SaveTogether();
        if (handIn.Item is not null && _itemTypes.TryGetValue(handIn.Item, out var tools))
            foreach (var e in _mainInventory.Items.Where(e => e.Item.TypeHash == tools.Hash).ToList())
                if (_mainInventory.Remove(e.Id) is { } removed) sent.Add(removed);
        _questFlags.Remove(handIn.Held);
        ItemsChanged();
        sent.AddRange(SetQuestFlags([handIn.Unlocks]));
        return sent;
    }
}
