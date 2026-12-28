using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Catalysts: "Adds quality that enhances Life modifiers on a ring or amulet. Replaces other quality types" (CurrencyItems;
/// the Refined ones on a jewel). The quality has a type (AlternateQualityTypes), sent with its amount in the item's magic
/// properties, and each point raises the values of the implicit and explicit modifiers with the type's tag by 1 %
/// (ModEffectStats; "1% increased modifier magnitude", web:poe2wiki.net/wiki/Quality).
/// </summary>
public static partial class Poe2Crafting
{
    /// <summary>A catalyst on an item of its classes (0x14214db80): quality of its type, up to the item's highest; another
    /// type's quality goes first. The check does not ask for an identified item. One gives <see cref="QualityPerUse"/>. On a base that says so a
    /// ring's catalyst (inferred: it rolls a ring's modifiers) gives its quality beside the base's own.</summary>
    public static Item? Catalyse(Poe2CraftingData.Catalyst catalyst, Item item, Poe2Items.ItemType type, Context c)
    {
        if (item.Corrupted || !item.Components.Contains("Mods") || type.ClassName is not { } klass) return null;
        bool beside = Poe2ItemProperties.Stats(item, type, c.Mods, c.Uniques).Any(s => s is { Id: "item_can_have_catalyst_quality_in_addition_to_base_quality", Value: not 0 });
        if (!catalyst.Classes.Contains(klass) && !(beside && catalyst.Classes.Contains("Ring"))) return null;
        int had = item.QualityType?.Hash == catalyst.Hash ? item.KindQuality : 0, maximum = MaximumQualityOf(item, type, c);
        if (had >= maximum) return null;
        byte made = (byte)Math.Min(maximum, had + QualityPerUse(item.ItemLevel));
        return beside ? item with { QualityType = catalyst.Kind, CatalystQuality = made } : item with { QualityType = catalyst.Kind, Quality = made };
    }

    // The item without its catalyst's quality; the base's own stays.
    static Item WithoutCatalyst(Item item) =>
        item.CatalystQuality > 0 ? item with { CatalystQuality = 0, QualityType = null } : item with { Quality = 0, QualityType = null };

    // Omen of Catalysing Exaltation: "will consume all Catalyst Quality to increase the chance of the corresponding type of
    // Modifier". By the players' measurement 20 % make it 5 times as likely and 40 % 7.5 times
    // (web:poe2wiki.net/wiki/Omen_of_Catalysing_Exaltation); between and below the points a straight line (ours). Null: the
    // item has no such quality, and the omen stays.
    static Func<Poe2ModTable.Mod, double>? CatalystFavour(Item item)
    {
        if (item.KindQuality is not (> 0 and var quality) || item.QualityType is not { } kind) return null;
        double times = quality <= 20 ? 1 + 4 * quality / 20.0 : 5 + 2.5 * (quality - 20) / 20.0;
        return m => m.HasModTag(kind.Tag) ? times : 1;
    }
}
