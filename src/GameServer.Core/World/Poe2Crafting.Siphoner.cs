using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>A Vaal Siphoner at work on an item: the Incubators row's HASH32, the kills so far and the level that sets how many
/// it takes. The client reads the three in this order after the Mods component's flag bit 5 (1.0: 0x1429070d0).</summary>
public sealed record Siphon(ushort Incubator, ushort Kills, byte Level);

/// <summary>
/// The Vaal Siphoner (CurrencyItems action apply_incubator) and the Thaumaturgic Fluxes (set_kalguuran_skill_gem_level).
/// </summary>
public static partial class Poe2Crafting
{
    public const string VaalSiphoner = C + "CurrencyIncursionVaalIncubator", KalguuranFlux = C + "CurrencySetKalguuranSkillGemLevel";

    /// <summary>The tag of a Kalguuran gem (Tags HASH32 0x424e9f87, asked by the check 0x142150bd0).</summary>
    public const string KalguuranTag = "runeforged";

    /// <summary>The level a Thaumaturgic Flux sets (KalguuranGemLevelCurrency: the number its Id ends with, for all 20 rows), or null
    /// for another currency.</summary>
    public static int? FluxLevel(string currency) =>
        currency.StartsWith(KalguuranFlux, StringComparison.Ordinal) && int.TryParse(currency.AsSpan(KalguuranFlux.Length), out int level) ? level : null;

    // "Upgrades a Kalguuran Skill Gem to level N". The client (0x142150bd0) wants a gem with the tag that is no support (SkillGems
    // GemType 1) and is below the flux's level ("Gem Level is too high"), and a flux not above the gem's highest level. It asks
    // nothing about corruption. As for the Gemcutter's Prism, a support is the gem without sockets.
    static Item? RaiseKalguuran(int level, Item item, Poe2Items.ItemType type, Context c) =>
        item.Components.Contains("SkillGem") && item.Components.Contains("Sockets") && HasTag(type, KalguuranTag) && c.GemLevel?.Invoke(item) is { } gem && gem.Level < level && level <= gem.Maximum
            ? c.GemAtLevel?.Invoke(item, level) : null;

    /// <summary>The Perfect Flux (CurrencyItems action set_skill_gem_level_20) and the level its text names.</summary>
    public const string PerfectFlux = C + "CurrencyUpgradeInherentTo20";
    public const int PerfectFluxLevel = 20;

    /// <summary>Whether a Perfect Flux works (<c>Game_POE2_PERFECT_FLUX=0</c> turns it off). Seen in the real client on 2026-12-27: both skills of The Thaumic Draw at level 20.</summary>
    public static bool PerfectFluxEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_PERFECT_FLUX") != "0";

    // "Upgrades the Skills on an item to Level 20". The client (0x142150a60) looks through the gems nested in the item and wants one that is
    // no support, is below level 20 and below its highest level, which is 20 or more. It asks nothing about rarity or corruption. Every
    // skill that fits goes up, as the text says; its sockets follow its level (Poe2ModSkills.Socketed). A base's own skill
    // (ItemInherentSkills) is not nested yet, so an item with only that is refused.
    static Item? RaiseGranted(Item item, Context c)
    {
        bool Fits(Item skill) => c.GemLevel?.Invoke(skill) is { } gem && gem.Level < PerfectFluxLevel && gem.Maximum >= PerfectFluxLevel;
        return !PerfectFluxEnabled || c.GemAtLevel is not { } at || !item.InherentSkills.Any(Fits) ? null
            : item with { InherentSkills = [.. item.InherentSkills.Select(s => Fits(s) && at(s, PerfectFluxLevel) is { } raised ? Poe2ModSkills.Current.Socketed(raised, PerfectFluxLevel) : s)] };
    }

    // On an identified, corrupted, rare ring or amulet (0x142153900, and slot 3 of the action, 0x142153c80, for "Target is not
    // corrupted"). A second one starts the count again (ClientStrings IncubationItemWarning). The level is the item's: ours, as
    // the client only reads the byte and the siphoner itself has no level.
    static Item? ApplySiphoner(Item item, Poe2Items.ItemType type, Context c) =>
        c.Data.Siphoner is { } siphoner && type.ClassName is "Ring" or "Amulet" && item is { Corrupted: true, Identified: true, Rarity: ItemRarity.Rare }
            ? item with { Siphon = new(siphoner.Hash, 0, item.ItemLevel) } : null;

    /// <summary>The kills a siphoner takes at a level (0x142907790: the Incubators row's number in per cent of
    /// IncubatorBaseRequiredKillsPerLevel; 3000 for a level without a row).</summary>
    public static int SiphonKills(Poe2CraftingData.SiphonerTable siphoner, int level) =>
        level >= 1 && level <= siphoner.Kills.Count ? siphoner.Kills[level - 1] * siphoner.Percent / 100 : 3000;

    /// <summary>The lowest level of a monster that counts (0x1424fefa0: the siphoner's level plus the Incubators row's number, -10,
    /// from 1 to GameConstants EndgameStartLevel).</summary>
    public static int SiphonMonsterLevel(Poe2CraftingData.SiphonerTable siphoner, int level) =>
        Math.Min(siphoner.HighestMonsterLevel, Math.Max(1, level + siphoner.MonsterLevelOffset));

    /// <summary>The item when the siphoner has its kills. KeywordPopups VaalSiphoner: "Once complete the tier of a random modifier on the
    /// item will be downgraded and all other modifiers will have their numeric values improved. These improved modifier will have their
    /// values randomised between their current value and 10% above their maximum value." Ours, where the text is silent: only
    /// explicit modifiers take part and fractured ones do not; one without a lower tier for this item is never the one downgraded, and when
    /// none has one nothing is, while all improve; the lower tier's values are rolled in its range; each value within the
    /// limits is as likely, the upper one without its fraction.</summary>
    public static Item CompleteSiphon(Item item, Poe2Items.ItemType type, Context c)
    {
        var have = Explicits(item);
        var lower = have.Select((m, i) => i < item.FracturedCount || c.Mods.ByHash(m.Hash) is not { } row ? null : LowerTier(row, item, type, c)).ToList();
        var open = Enumerable.Range(0, have.Count).Where(i => lower[i] is not null).ToList();
        int downgraded = open.Count == 0 ? -1 : open[c.Random.Next(open.Count)];
        var mods = have.Select((m, i) => i < item.FracturedCount ? m
            : i == downgraded ? Poe2ModTable.Rolled(lower[i]!, c.Random) with { Flags = m.Flags } : Improved(m, c)).ToList();
        return Finish(item, type, c, item.Rarity, mods) with { Siphon = null };
    }

    static ItemMod Improved(ItemMod mod, Context c) => c.Mods.ByHash(mod.Hash) is not { } row || row.Stats.Count != mod.Values.Count ? mod
        : mod with { Values = [.. mod.Values.Select((v, i) => c.Random.Next(v, Math.Max(v, SiphonMaximum(row.Stats[i].Max)) + 1))] };

    /// <summary>10 % above a value, without its fraction.</summary>
    public static int SiphonMaximum(int maximum) => maximum + Math.Abs(maximum) / 10;

    // The next tier below a modifier for the item (NextTier's ladder, the other way), or null for the lowest.
    static Poe2ModTable.Mod? LowerTier(Poe2ModTable.Mod mod, Item item, Poe2Items.ItemType type, Context c)
    {
        var ladder = c.Mods.Ladder(mod, Poe2ModTable.TagsOf(item, type));
        for (int i = 0; i + 1 < ladder.Count; i++)
            if (ladder[i].Hash == mod.Hash) return ladder[i + 1];
        return null;
    }
}
