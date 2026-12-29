using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>The limits of augments (SoulCores.Limit), read from the client of build 27491293.</summary>
public static partial class Poe2Crafting
{
    /// <summary>
    /// Whether an augment's limit is reached (0x14213d8f0 with 0x14213db30, "You have reached this Rune's limit"): the client counts the
    /// item's other sockets and, for a worn item, those of every other worn one.
    /// </summary>
    static bool LimitReached(Poe2CraftingData.SoulCore core, uint coreHash, Item item, Context c)
    {
        if (core.Limit is not { } limit) return false;
        var beside = item.Sockets.Where((_, i) => i != c.ClickedSocket).Concat(c.OtherWorn.SelectMany(o => o.Sockets));
        return beside.Select(s => s.Gem?.TypeHash).OfType<uint>().Concat(c.Tattoos).Count(g => Counts(limit, coreHash, g, c.Data, c.TypeByHash)) >= limit.Count;
    }

    /// <summary>The same for a rune that goes onto the body (0x14214a070): the other runes there and those in the worn items count.</summary>
    public static bool TattooLimitReached(Poe2CraftingData.SoulCore core, uint coreHash, IEnumerable<uint> others, IEnumerable<Item> worn,
        Poe2CraftingData data, Func<uint, Poe2Items.ItemType?> typeByHash) =>
        core.Limit is { } limit && worn.SelectMany(i => i.Sockets).Select(s => s.Gem?.TypeHash).OfType<uint>().Concat(others)
            .Count(g => Counts(limit, coreHash, g, data, typeByHash)) >= limit.Count;

    /// <summary>"Only Runes can be Socketed in this item" (Runeseeker's Call) and "Only Soul Cores ..." (Atziri's Splendour): the
    /// client asks for the augment's SoulCoreTypes row (0x14213eee5, 0x14213ef2d).</summary>
    static bool AugmentAllowed(Poe2CraftingData.SoulCore core, Item item, Poe2Items.ItemType type, Context c)
    {
        foreach (var (id, value) in Poe2ItemProperties.Stats(item, type, c.Mods, c.Uniques ?? Poe2Uniques.Current))
            if (value != 0 && (id == "local_can_only_socket_runes" && core.Type != "Rune" || id == "local_can_only_socket_soul_cores" && core.Type != "SoulCore")) return false;
        return true;
    }

    // The one jewel base each of these stats lets in, by its HASH32 (0x14213ee5b to 0x14213eec8): Ruby, Emerald, Sapphire, and so
    // neither their Time-Lost kinds nor any other jewel.
    internal static bool RestrictsJewel(string stat) => OnlyJewels.ContainsKey(stat);

    static readonly IReadOnlyDictionary<string, uint> OnlyJewels = new Dictionary<string, uint>(StringComparer.Ordinal)
    {
        ["local_can_only_socket_ruby_gems"] = 0x400e3ab8, ["local_can_only_socket_emerald_gems"] = 0x3f84d517,
        ["local_can_only_socket_sapphire_gems"] = 0xfa642dd7,
        // The alternate ring catalog expresses the same restriction as a non-zero socket count.
        ["local_can_socket_x_ruby_jewels_exclude_disallowed_types"] = 0x400e3ab8,
        ["local_can_socket_x_emerald_jewels_exclude_disallowed_types"] = 0x3f84d517,
        ["local_can_socket_x_sapphire_jewels_exclude_disallowed_types"] = 0xfa642dd7,
    };

    /// <summary>"You can only Socket Ruby / Emerald / Sapphire Jewels in this item" (Safrin's Resolve, Zaida's Longevity,
    /// Eshtera's Path).</summary>
    public static bool JewelAllowed(uint jewel, Item item, Poe2Items.ItemType type, Poe2ModTable? mods, Poe2Uniques? uniques) =>
        !Poe2ItemProperties.Stats(item, type, mods, uniques).Any(s => s.Value != 0 && OnlyJewels.TryGetValue(s.Id, out uint only) && only != jewel);

    static bool Counts(Poe2CraftingData.AugmentLimit limit, uint coreHash, uint other, Poe2CraftingData data, Func<uint, Poe2Items.ItemType?>? typeByHash) =>
        limit.Shared ? typeByHash?.Invoke(other) is { } type && data.SoulCoreOf(type.Id)?.Limit?.Id == limit.Id : other == coreHash;

    /// <summary>Which of the worn items hold more of a limited augment than a character can have: "the items socketed with these augments
    /// will be disabled" (web:poe2wiki.net/wiki/Augment), so all of them. The client's own check only stands at the socket.</summary>
    public static IEnumerable<Item> OverLimit(IReadOnlyList<Item> worn, Poe2CraftingData data, Func<uint, Poe2Items.ItemType?> typeByHash)
    {
        var limited = worn.SelectMany(i => i.Sockets.Select(s => (Item: i, Hash: s.Gem?.TypeHash ?? 0)))
            .Select(s => (s.Item, s.Hash, Limit: s.Hash != 0 && typeByHash(s.Hash) is { } type ? data.SoulCoreOf(type.Id)?.Limit : null)).Where(s => s.Limit is not null).ToList();
        return limited.Where(s => limited.Count(o => Counts(s.Limit!, s.Hash, o.Hash, data, typeByHash)) > s.Limit!.Count).Select(s => s.Item).Distinct(ReferenceEqualityComparer.Instance).Cast<Item>();
    }
}
