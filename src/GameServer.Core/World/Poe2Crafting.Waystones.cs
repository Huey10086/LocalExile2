using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Currencies on waystones (ItemClasses Map: CanBeCorrupted, CanBeFractured) beside the orbs that treat them as any item.
/// A tablet (TowerAugmentation) takes the orbs too, but neither flag is set for it: no Vaal Orb, no Fracturing Orb.
/// </summary>
public static partial class Poe2Crafting
{
    /// <summary>The most modifiers a corrupted waystone has ("up to a maximum of 8", web:poe2wiki.net/wiki/Waystone).</summary>
    public const int MaximumWaystoneMods = 8;

    /// <summary>The highest and lowest tier (MapKeyTier1 to 16).</summary>
    public const int MaximumWaystoneTier = 16;

    const string WaystoneId = "Metadata/Items/Maps/MapKeyTier";

    /// <summary>The Omens of Chaotic Rarity, Quantity, Monsters and Effectiveness: "your next Chaos Orb will replace all
    /// Modifiers on a Waystone with Modifiers that do not grant" item rarity, pack size, monster rarity, monster
    /// effectiveness: every waystone modifier has the tag of the one it grants (Mods.ImplicitTags). As many modifiers as before of
    /// each kind (inferred: "replace"). On anything but a waystone the omen stays.</summary>
    static readonly (string Omen, string Tag)[] Chaotic =
    [
        (OmenChaoticRarity, "map_item_rarity"), (OmenChaoticQuantity, "map_pack_size"),
        (OmenChaoticMonsters, "map_monster_rarity"), (OmenChaoticEffectiveness, "map_monster_potency"),
    ];

    static Outcome? ChaoticWaystone(Item item, Poe2Items.ItemType type, Context c, int minimum)
    {
        if (Poe2ModTable.DomainOf(type) != Poe2ModTable.WaystoneDomain) return null;
        var active = Chaotic.Where(o => c.Has(o.Omen)).ToList();
        if (active.Count == 0) return null;
        var have = Explicits(item);
        var kept = have.Take(item.FracturedCount).ToList();
        foreach (var old in have.Skip(item.FracturedCount))
            if (RollOne(item, type, c, c.Mods.KindOf(old), kept, minimum, m => !active.Any(o => m.HasModTag(o.Tag))) is { } mod)
                kept.Add(mod);
        return Changed(Finish(item, type, c, ItemRarity.Rare, kept), [.. active.Select(o => o.Omen)]);
    }

    // The Vaal Orb's outcomes for a waystone (web:maxroll.gg/poe2/resources/corruption-outcomes), a quarter each
    // (web:maxroll.gg/poe2/resources/rolling-waystones-and-precursor-tablets): nothing; a tier up or down; all modifiers of one
    // kind; more modifiers, on a rare one only. A normal one has no modifiers to turn.
    static IEnumerable<CorruptionOutcome> WaystoneOutcomes(Item item) => item.Rarity switch
    {
        ItemRarity.Rare => [CorruptionOutcome.None, CorruptionOutcome.WaystoneTier, CorruptionOutcome.OneKind, CorruptionOutcome.MoreMods],
        ItemRarity.Magic => [CorruptionOutcome.None, CorruptionOutcome.WaystoneTier, CorruptionOutcome.OneKind],
        ItemRarity.Normal => [CorruptionOutcome.None, CorruptionOutcome.WaystoneTier],
        _ => [CorruptionOutcome.None],
    };

    static Item CorruptWaystone(Item item, Poe2Items.ItemType type, Context c, CorruptionOutcome outcome)
    {
        var have = Explicits(item);
        var kept = have.Take(item.FracturedCount).ToList();
        switch (outcome)
        {
            case CorruptionOutcome.WaystoneTier:
                // "+1 Tier/-1 Tier (Min 1, max 16)"; the modifiers are random ones of the new tier (the second page), as many as before.
                int tier = type.WaystoneTier ?? 0, other = Math.Clamp(tier + (c.Random.Next(2) == 0 ? -1 : 1), 1, MaximumWaystoneTier);
                if (tier == 0 || other == tier || c.TypeOf?.Invoke(WaystoneId + other) is not { } next) return item;
                var moved = item with { TypeHash = next.Hash, VisualIdentity = next.VisualIdentity };
                foreach (var old in have.Skip(item.FracturedCount))
                    if (RollOne(moved, next, c, c.Mods.KindOf(old), kept, 0) is { } mod) kept.Add(mod);
                return Finish(moved, next, c, item.Rarity, kept);
            case CorruptionOutcome.OneKind:
                // "Convert all affixes into Prefixes or Suffixes": one kind stays, the other's modifiers become new ones of it.
                string kind = c.Random.Next(2) == 0 ? Poe2ModTable.Prefix : Poe2ModTable.Suffix;
                kept.AddRange(have.Skip(item.FracturedCount).Where(m => c.Mods.KindOf(m) == kind));
                while (kept.Count < have.Count && RollOne(item, type, c, kind, kept, 0) is { } mod) kept.Add(mod);
                return Finish(item, type, c, item.Rarity, kept);
            default:
                // "0 to 4" more, past the limits of a kind, at most eight in all (web:poe2wiki.net/wiki/Waystone); each count as
                // likely (inferred).
                int count = Math.Min(c.Random.Next(5), MaximumWaystoneMods - have.Count);
                for (int n = 0; n < count && RollOne(item, type, c, null, have, 0) is { } mod; n++) have.Add(mod);
                return Finish(item, type, c, item.Rarity, have);
        }
    }
}
