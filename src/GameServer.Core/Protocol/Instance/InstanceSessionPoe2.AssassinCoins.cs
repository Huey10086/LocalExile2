using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// Prospero's Coins (the Assassin's Prospero's Blade, has_ascendancy_assassin_contracts: "Unlocks: Soul Contracts", "Unique Bosses drop
/// Prospero's Coins when slain", "You can equip up to 2 Prospero's Coins"; KeywordPopups AssassinCoin). The Inventories row AssassinCoins1,
/// four cells of which the client opens GameConstants BaseAssassinCoinSlots + can_equip_ascendancy_assassin_coins_+, at most
/// MaxAssassinCoinSlots (0x140b0c151); without the node it keeps the row shut (0x14210b2bb). A coin is a corrupted magic item with one prefix
/// and one suffix of Mods' domain 40 (base type column IsCorrupted; the affixes, and that it drops unidentified, by
/// games.gg/path-of-exile-2/guides/path-of-exile-2-prosperos-coins-how-to-get-and-use). Its stats count as the node's own.
/// Inferred: one coin for each unique boss (no table has a number), both base types alike, every mod with a spawn weight equally likely, as the
/// table has them; a refund or another ascendancy that would shut the slot of a worn coin is refused until it is taken out (the client has no
/// text or check for it, only one for the jewels). The suffixes still without a rule are listed in Agents/docs/poe2-passive-tree.md (Prospero's Coins).
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The Inventories row AssassinCoins1.</summary>
    public const byte CoinRow = 132;

    /// <summary>GameConstants BaseAssassinCoinSlots and MaxAssassinCoinSlots (rows 227, 228).</summary>
    public const int CoinSlots = 2, MostCoinSlots = 4;

    private const string CoinPath = "Metadata/Items/AssassinCoins/", CoinNode = "has_ascendancy_assassin_contracts";

    private readonly Poe2Inventory _coins = new(InstanceInventoriesPoe2.InventoryId(CoinRow), MostCoinSlots, 1);

    /// <summary>The coins in the ascendancy's slots.</summary>
    public IReadOnlyList<Poe2Inventory.Entry> Coins { get { lock (_lock) return [.. _coins.Items]; } }

    private static bool IsCoin(Poe2Items.ItemType? type) => type?.Id.StartsWith(CoinPath, StringComparison.Ordinal) == true;

    // From the nodes alone: the coins count only while the node that opens their slots is there.
    private int NodesGive(string stat, IReadOnlyCollection<ushort>? without = null) => _passives.Keys.Where(n => without?.Contains(n) != true).Sum(n => _passiveNodes.Find(n)?.Stats.Where(s => s.Id == stat).Sum(s => s.Value) ?? 0);

    private ushort? CoinHolder(IReadOnlyCollection<ushort>? without = null) => _passives.Keys.Where(n => without?.Contains(n) != true && _passiveNodes.Find(n)?.Stats.Any(s => s.Id == CoinNode) == true).Select(n => (ushort?)n).FirstOrDefault();

    private int OpenCoinSlots(IReadOnlyCollection<ushort>? without = null) =>
        CoinHolder(without) is null ? 0 : Math.Min(MostCoinSlots, CoinSlots + NodesGive("can_equip_ascendancy_assassin_coins_+", without));

    // Whether a worn coin would lie in a shut slot without these nodes.
    private bool HoldsCoin(IReadOnlyCollection<ushort> nodes) => _coins.Items.Count > 0 && OpenCoinSlots(nodes) is var left && left < OpenCoinSlots() && _coins.Items.Any(e => e.X >= left);

    private bool CoinSlotTakes(Item coin, uint cell) => IsCoin(_itemTypesByHash.GetValueOrDefault(coin.TypeHash)) && cell < OpenCoinSlots() && _level >= (coin.RequiredLevel ?? 0);

    private void AddCoinStats(Poe2Passives.JewelEffects made)
    {
        if (_coins.Items.Count == 0 || CoinHolder() is not ushort node) return;
        int open = OpenCoinSlots();
        foreach (var e in _coins.Items.Where(e => e.X < open))
            if (_itemTypesByHash.GetValueOrDefault(e.Item.TypeHash) is { } type)
                foreach (var (id, value) in JewelStats(e.Item, type)) made.Add(node, id, _passiveNodes.KeyOf(id), value);
    }

    /// <summary>A coin with one prefix and one suffix; null without the tables.</summary>
    internal static Item? MakeCoin(IEnumerable<Poe2Items.ItemType> types, Poe2ModTable? mods, int itemLevel, Random random)
    {
        var coins = types.Where(IsCoin).OrderBy(t => t.Row).ToList();
        if (coins.Count == 0 || mods is null) return null;
        var options = new Poe2ModTable.ModRollOptions(Poe2ModTable.Coin, Domain: Poe2ModTable.CoinDomain);
        var type = coins[random.Next(coins.Count)];
        var tags = Poe2ModTable.TagsOf(type);
        if (mods.Roll(tags, itemLevel, Poe2ModTable.Prefix, [], random, options) is not { } prefix
            || mods.Roll(tags, itemLevel, Poe2ModTable.Suffix, [prefix], random, options) is not { } suffix) return null;
        return Poe2Items.Create(type) with { Rarity = ItemRarity.Magic, ItemLevel = (byte)Math.Clamp(itemLevel, 1, 100), Mods = [prefix, suffix], Identified = false, Corrupted = true };
    }

    // "Unique Bosses drop Prospero's Coins when slain".
    private Item? BossCoin(MonsterRarity rarity, int level) =>
        rarity == MonsterRarity.Unique && CoinHolder() is not null ? MakeCoin(_itemTypes.Values, _modTable, level, _random) : null;
}
