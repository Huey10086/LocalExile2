namespace GameServer.Core.World;

/// <summary>
/// The numbers of the currencies that the client's data does not hold, each once and with where it comes from: "web" a public
/// source, "ours" a choice no source gives. Agents/docs/poe2-items-crafting.md ("Numbers without a source in the data") has
/// the same list. The client's own numbers are read from the data (crafting.json, mods.json) or named at their check.
/// </summary>
public static partial class Poe2Crafting
{
    /// <summary>A Gemcutter's Prism on a skill gem, whatever its level. Web: "+5% (previously +1%)" since 0.1.0c
    /// (poe2wiki.net/wiki/Gemcutter's_Prism); "always gives a skill gem 5% quality" (raiddex.com/en/path-of-exile-2/guides/quality).</summary>
    public const int GemQuality = 5;

    // Web, 1.0.0: "Armourer's Scrap consumption is determined by Item Level instead" of the rarity (PoE1's 5 / 2 / 1); item level 82
    // needs about 20 for 20 %, levels 30 to 60 need 4 to 10 (poecurrency.com/news/poe-2-armourers-scrap-quality-item-level-usage,
    // 2026-12-21). The newest, iggm.com/news/poe-2-armourers-scrap-armor-quality-improvements-farming (2026-12-23), has 20 above
    // level 80 and 8 to 9 around level 50. So 5 % at level 30, 2 % at 60 and 1 % above 80 are the web's.
    // Ours: the steps between. The uses for 20 % go up by one per five levels from 4 at level 30 to 10 at 60, which gives the newest
    // source's 8 at level 50, and a use gives the whole per cent of 20 / uses. As quality is whole, 2 % at level 50 takes 10
    // uses, not the 8 to 9 named; and that levels 61 to 80 have the 1 % of those above is ours.
    static readonly (int UpToItemLevel, int Quality)[] QualityByItemLevel = [(30, 5), (35, 4), (43, 3), (60, 2), (byte.MaxValue, 1)];

    /// <summary>What a whetstone, scrap, etcher, bauble or catalyst gives an item of this level. That catalysts follow the item
    /// level too is web (timesaver.gg/blog/poe2-catalysts-guide, 0.5.2, without numbers); poe2.stratlore.com names 5 %
    /// each and calls itself unconfirmed.</summary>
    public static int QualityPerUse(int itemLevel) => QualityByItemLevel.First(q => itemLevel <= q.UpToItemLevel).Quality;

    /// <summary>How often an Orb of Chance makes the unique. Ours: "depends on the relative unique item tier"
    /// (web:poe2wiki.net/wiki/Orb_of_Chance) comes without a number, and no other source has one. The item's text names two
    /// outcomes; they are as likely as each other here.</summary>
    public const int ChanceSuccessPercent = 50;

    /// <summary>How often the Architect's Orb and Crystallised Corruption destroy. Web: 50 % (poe2wiki.net/wiki/Architect's_Orb,
    /// maxroll.gg/poe2/resources/corruption-outcomes).</summary>
    public const int SecondCorruptionDestroysPercent = 50;

    /// <summary>How often a Vaal infuser corrupts instead of adding 1 to 2 %. Ours: every source says "a chance", none how
    /// large (maxroll.gg/poe2/resources/corruption-outcomes names the outcomes); 1 % as likely as 2 % is ours too.</summary>
    public const int InfuserCorruptsPercent = 50;

    /// <summary>The most quality an item has of its own, whatever raises its maximum. Web, GGG's 1.0.0 patch notes: "The hard cap on item
    /// quality is now 50% (previously 40%)", for the item's own quality, not what another source gives it (quoted by
    /// maxroll.gg/poe2/news/path-of-exile-2-1-0-full-release-patch-notes). The client's own check (0x14214a550) has no such limit. A guide's
    /// 60 % of a Breach Ring with the Essence of the Breach is above it.</summary>
    public const int QualityCap = 50;

    /// <summary>The most uses an Ancient Infuser adds to a tablet. Web: "Add up to 10 additional uses" (maxroll.gg, the same
    /// page); each number as likely is ours.</summary>
    public const int InfusedTabletUses = 10;
}
