namespace GameServer.Core.World;

/// <summary>
/// Item rarity and item quantity: how the player's, the monster's and the area's go together (PORTING-POE2.md, wave 67,
/// "Item rarity"). The one place for it; <see cref="Poe2Drops"/> takes the result (<see cref="Poe2DropContext.ItemRarity"/>).
/// <list type="bullet">
/// <item>Client (build 27491293, its calculators run under the emulator): what adds up to the player's rarity
/// (<see cref="FoundRarity"/> 0x142769e50, <see cref="KilledRarity"/> 0x14277bad0, their sum 0x142753700), and that a
/// monster's own rarity and quantity are sums of their own (0x1427a87f0, 0x1427a8ed0).</item>
/// <item>Web: the player's, the monster's and the area's are groups that multiply, and only the player's has diminishing
/// returns (GGG's patch notes 0.9.9 for PoE1, the community wiki for PoE2). PoE2's 0.2.0g notes: quantity is how many items,
/// rarity how good they are.</item>
/// <item>Web, PoE1: the size of the diminishing returns (<see cref="PlayerRarityFactor"/>, <see cref="PlayerQuantityFactor"/>),
/// fitted by a player to 2500 kills of one monster (official forum, thread 1210745). GGG has never published PoE2's.</item>
/// </list>
/// Open, not applied: the party's bonus, the unidentified tiers high rarity turns into, how much 0.2.0g weakened the player's.
/// </summary>
public static class Poe2ItemFind
{
    public const string BaseFound = "base_item_found_rarity_+%", LowLifeFound = "item_found_rarity_+%_when_on_low_life",
        GlovesOnly = "unique_gloves_item_rarity_only_+%", BodyOnly = "unique_body_armour_item_rarity_only_+%",
        CannotIncrease = "cannot_increase_rarity_of_dropped_items", BaseKilled = "base_killed_monster_dropped_item_rarity_+%",
        KilledByCritical = "killed_monster_dropped_item_rarity_+%_on_crit",
        BaseFoundQuantity = "base_item_found_quantity_+%", BaseKilledQuantity = "base_killed_monster_dropped_item_quantity_+%",
        GoldFromEnemies = "gold_+%_from_enemies",
        MonsterQuantity = "monster_dropped_item_quantity_+%", MonsterRarityStat = "monster_dropped_item_rarity_+%",
        MonsterItemLevels = "monster_drop_higher_level_gear", HalfMagicGuarantee = "unique_monster_guarantee_50%_magic_items",
        RareGuarantee = "unique_monster_guarantee_one_rare", CharmBuff = "utility_charm_item_rarity",
        NoDrops = "monster_no_drops", NoDropsOrExperience = "monster_no_drops_or_experience";

    /// <summary>What no data give, together: the percent of a source without item rarity's gear that is magic, rare and unique,
    /// and the diminishing returns of the player's own rarity and quantity: (1 + <paramref name="RaritySlope"/> × r) to the power
    /// of <paramref name="RarityPower"/>, and the same for the quantity.</summary>
    public sealed record Chances(double Magic, double Rare, double Unique, double RaritySlope, double RarityPower, double QuantitySlope, double QuantityPower);

    /// <summary>LOW CONFIDENCE (web, PoE1): one player's count of Hillock's drops (official forum, thread 1210745: 500 kills at 0 %
    /// rarity, 2500 in all for the curves), a unique
    /// monster whose own bonus is not known, so the first three may be too high for a normal one. No PoE2 count of normal
    /// monsters' drops at 0 % rarity was found (searched 2026-12-26). They are kept because magic and rare together fit what is
    /// said of PoE2: normal items end at 100 / 38.76 = 2.58 times, just under a rare monster's 2.67, and the guides to
    /// farming normal items see rare monsters drop them only once the player's rarity is well below 0.</summary>
    public static readonly Chances Counted = new(Magic: 32.1, Rare: 6.66, Unique: 0.12, RaritySlope: 3, RarityPower: 1 / 3.0, QuantitySlope: 4.5, QuantityPower: 0.25);

    /// <summary>The server's own from before (waves 67 and 71), from no source: the player's rarity did nothing then, here it counts
    /// in full, without diminishing returns.</summary>
    public static readonly Chances Before = new(Magic: 24, Rare: 6, Unique: 0.25, RaritySlope: 1, RarityPower: 1, QuantitySlope: 1, QuantityPower: 1);

    /// <summary>A monster's gear up to level 13 (<see cref="Poe2Drops.RecordedAt"/>): of normal monsters' 72 pieces 9 were magic and none rare (28 and 27 Dec
    /// 2026, 1.0.1, official server). That bosses with 16 to 32 times the chance gave no rare piece beside their guaranteed one says the
    /// same: 0, or too little to see. The rest is <see cref="Counted"/>'s.</summary>
    public static readonly Chances RecordedLow = Counted with { Magic = 12.5, Rare = 0 };

    /// <summary>The ones in use. THIS LINE changes them back: <see cref="Before"/> in place of <see cref="Counted"/>. Everything
    /// that is from the client's data (what adds up, monsters' and chests' own modifiers) stays as it is.</summary>
    public static readonly Chances Base = Counted;

    /// <summary>item_found_rarity_+% as the client works it out: the plain one (the low life one is in it while it holds,
    /// <see cref="Poe2ConditionalStats"/>). "You cannot increase the Rarity of Items found": 0, a reduction included. "Other
    /// Modifiers to Rarity of Items found do not apply" (Deathgrip's gloves): that item's own only. Both such items: 0.</summary>
    public static int FoundRarity(IReadOnlyDictionary<string, int> stats)
    {
        if (stats.GetValueOrDefault(CannotIncrease) != 0) return 0;
        int gloves = stats.GetValueOrDefault(GlovesOnly), body = stats.GetValueOrDefault(BodyOnly);
        return (gloves, body) switch
        {
            (0, 0) => stats.GetValueOrDefault(BaseFound),
            (_, 0) => gloves,
            (0, _) => body,
            _ => 0,
        };
    }

    /// <summary>killed_monster_dropped_item_rarity_+%: 0 with "You cannot increase" and with the body armour's own (the client);
    /// the gloves leave it. "Enemies killed with a Critical Hit" is read by no calculator of the client: it joins this sum
    /// (inferred from its name).</summary>
    public static int KilledRarity(IReadOnlyDictionary<string, int> stats, bool criticalKill = false) =>
        stats.GetValueOrDefault(CannotIncrease) != 0 || stats.GetValueOrDefault(BodyOnly) != 0 ? 0
            : stats.GetValueOrDefault(BaseKilled) + (criticalKill ? stats.GetValueOrDefault(KilledByCritical) : 0);

    /// <summary>The player's rarity for a kill, in percent: the two sums added (the client's
    /// display_skill_increased_item_rarity_+%).</summary>
    public static int PlayerRarity(IReadOnlyDictionary<string, int> stats, bool criticalKill = false) =>
        FoundRarity(stats) + KilledRarity(stats, criticalKill);

    /// <summary>The player's quantity for a kill, in percent.</summary>
    public static int PlayerQuantity(IReadOnlyDictionary<string, int> stats) =>
        stats.GetValueOrDefault(BaseFoundQuantity) + stats.GetValueOrDefault(BaseKilledQuantity);

    /// <summary>What the player's rarity multiplies the chances by: <see cref="Base"/>'s curve; counted, 100 % is 1.59 times, 200 %
    /// 1.91. One curve for all outcomes; the same measurement fits magic items a little better with the exponent 0.375. Below 0 no
    /// source gives a number: 1 + r, the curve's own slope at 0, and nothing at -100 % (inferred).</summary>
    public static double PlayerRarityFactor(int percent) =>
        percent >= 0 ? Math.Pow(1 + Base.RaritySlope * percent / 100.0, Base.RarityPower) : Math.Max(0, 1 + percent / 100.0);

    /// <summary>What the player's quantity multiplies the number of items by: <see cref="Base"/>'s curve, counted, 50 % is
    /// 1.34 times; below 0 as <see cref="PlayerRarityFactor"/>.</summary>
    public static double PlayerQuantityFactor(int percent) =>
        percent >= 0 ? Math.Pow(1 + Base.QuantitySlope * percent / 100.0, Base.QuantityPower) : Math.Max(0, 1 + percent / 100.0);

    /// <summary>The increase, in whole percent, that the groups give together: each is a sum of its own and multiplies the
    /// others.</summary>
    public static int Together(double playerFactor, int monster, int area) =>
        (int)Math.Round((playerFactor * Math.Max(0, 1 + monster / 100.0) * Math.Max(0, 1 + area / 100.0) - 1) * 100, MidpointRounding.AwayFromZero);
}
