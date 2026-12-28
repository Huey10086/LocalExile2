using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The 1.0 client's own check before it sends a use of a currency on an item (build 27491293: slot 0 of each CurrencyItems
/// action's vtable, scripts/re/poe2/currency_actions.py), asked again by the server, which must not trust the client. Each
/// refusal has the ClientStrings Id the client shows for it, so the log says what the player would read.
/// </summary>
public static partial class Poe2Crafting
{
    const string NotEquipped = "ItemErrorItemEquipped", SocketsNotEmpty = "ItemErrorSocketsNotEmpty", LevelTooLow = "ItemErrorItemLevelTooLow",
        NotIdentified = "ItemErrorTargetNotIdentified", NotRare = "ItemErrorTargetNotRare", IsCorrupted = "ItemErrorTargetCorrupted";

    /// <summary>The stats that move an item's highest quality (client 0x14214a550): the first sets it, the second adds.</summary>
    public const string QualityIs = "local_maximum_quality_is_%", QualityMore = "local_maximum_quality_+";

    /// <summary>The highest quality a currency gives this item: <see cref="QualityIs"/> when a mod of it has one, else
    /// <see cref="MaximumQuality"/> with its <see cref="QualityMore"/> (Breach Ring, Essence of the Breach), at most <see cref="QualityCap"/>.</summary>
    public static int MaximumQualityOf(Item item, Poe2Items.ItemType type, Context c)
    {
        int set = 0, more = 0;
        foreach (var (id, value) in Poe2ItemProperties.Stats(item, type, c.Mods, c.Uniques ?? Poe2Uniques.Current))
            if (id == QualityIs) set += value;
            else if (id == QualityMore) more += value;
        return Math.Clamp(set != 0 ? set : MaximumQuality + more, 0, QualityCap);
    }

    // Whether a support sits in the item's sockets: a skill gem's own, or those of any skill the item grants (0x142907980).
    static bool HoldsSupports(Item item) =>
        (item.InherentSkills.Count > 0 ? item.InherentSkills.SelectMany(s => s.Sockets) : item.Components.Contains("SkillGem") ? item.Sockets : []).Any(s => s.Gem is not null);

    static readonly HashSet<string> NeverWorn = [VaalOrb, OrbOfChance, FracturingOrb, HinekorasLock], EmptySockets = [ChaosOrb, OrbOfAnnulment, OrbOfChance, VaalOrb];

    /// <summary>Why the client would not send this use, as far as the item's state alone says it (null: no objection). The
    /// rules of each currency's own effect are the methods'.</summary>
    public static string? Refusal(string currency, Item item, Context c)
    {
        string family = Family(currency);
        // An essence, a bone, a distilled emotion and the resistance fluxes: 0x14214e3e0, 0x142b72a10, 0x14214e9c0, 0x142155a90.
        bool special = c.Data.EssenceOf(currency) is not null || c.Data.AbyssBones.ContainsKey(currency) || c.Data.LiquidEmotions.ContainsKey(currency)
            || FluxElement(currency) is not null;
        if (c.Worn && (special || NeverWorn.Contains(family))) return NotEquipped;
        // The tiered orbs (0x14214d030): the item level reaches the orb's own minimum modifier level.
        int minimum = c.Data.Tiered.Count > 0 ? c.Data.MinimumModLevel(currency) : DefaultTiered.GetValueOrDefault(currency);
        if (item.ItemLevel < minimum) return LevelTooLow;
        if (EmptySockets.Contains(family) && HoldsSupports(item)) return SocketsNotEmpty;
        if (!item.Identified && (special || family is VaalOrb or OrbOfChance or HinekorasLock)) return NotIdentified;
        if (FluxElement(currency) is not null && item.Rarity != ItemRarity.Rare) return NotRare;
        return null;
    }
}
