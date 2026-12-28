using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The currencies of Atziri's Temple that change a corrupted item or corrupt one (CurrencyItems actions incursion_*). What a
/// target must be is the 1.0 client's check (build 27491293, scripts/re/poe2/currency_actions.py); the odds are the web's,
/// named at each and in Poe2Crafting.Numbers.cs. The Vaal Siphoner is in Poe2Crafting.Siphoner.cs.
/// </summary>
public static partial class Poe2Crafting
{
    public const string ArchitectsOrb = C + "CurrencyIncursionDoubleCorrupt", CrystallisedCorruption = C + "CurrencyIncursionDoubleCorruptGem",
        ArmourersInfuser = C + "CurrencyIncursionWeaponOrArmourQualityHigh", BlacksmithsInfuser = C + "CurrencyIncursionMartialWeaponQuality",
        ArcanistsInfuser = C + "CurrencyIncursionCasterWeaponQuality", CatalysingInfuser = C + "CurrencyIncursionJewelleryQuality",
        OrbOfExtraction = C + "CurrencyIncursionExtractAllSocketablesCurrency", SacrificeWeapon = C + "CurrencyIncursionMutateCorruptionEnchantWeapon",
        SacrificeArmour = C + "CurrencyIncursionMutateCorruptionEnchantArmour", SacrificeJewellery = C + "CurrencyIncursionMutateCorruptionEnchantJewellery",
        SacrificeJewel = C + "CurrencyIncursionMutateCorruptionEnchantJewel", CoreDestabiliser = C + "CurrencyIncursionModifySoulCore",
        AncientInfuser = C + "CurrencyIncursionCorruptTablet", VaalCultivationOrb = C + "CurrencyIncursionMutateUnique";

    /// <summary>An infuser goes "exceeding maximum quality by up to 10%" (CurrencyItems).</summary>
    public const int InfuserQualityOver = 10;

    static readonly HashSet<string> Temple = [ArchitectsOrb, CrystallisedCorruption, ArmourersInfuser, BlacksmithsInfuser, ArcanistsInfuser, CatalysingInfuser,
        OrbOfExtraction, SacrificeWeapon, SacrificeArmour, SacrificeJewellery, SacrificeJewel, CoreDestabiliser, AncientInfuser, VaalCultivationOrb];

    static Outcome? UseTemple(string currency, Item item, Poe2Items.ItemType type, Context c)
    {
        if (!item.Identified) return null;
        bool worn = currency is ArmourersInfuser or BlacksmithsInfuser or ArcanistsInfuser or CatalysingInfuser;
        if (c.Worn && !worn) return null;                                                 // "Item is currently equipped"
        bool jewellery = type.ClassName is "Ring" or "Amulet";
        return currency switch
        {
            ArchitectsOrb => CorruptTwice(item, type, c),
            CrystallisedCorruption => CorruptGemTwice(item, c),
            ArmourersInfuser => Infuse(item, type, c, item.Components.Contains("Armour")),
            BlacksmithsInfuser => Infuse(item, type, c, item.Components.Contains("Weapon")),
            ArcanistsInfuser => Infuse(item, type, c, HasTag(type, "wand", "staff", "sceptre")),
            CatalysingInfuser => Infuse(item, type, c, jewellery),
            OrbOfExtraction => Extract(item, c),
            SacrificeWeapon => Sacrifice(item, type, c, item.Components.Contains("Weapon") || HasTag(type, "wand", "staff", "sceptre") || type.ClassName == "Quiver"),
            SacrificeArmour => Sacrifice(item, type, c, item.Components.Contains("Armour")),
            SacrificeJewellery => Sacrifice(item, type, c, jewellery || type.ClassName == "Belt"),
            SacrificeJewel => Sacrifice(item, type, c, Poe2ModTable.DomainOf(type) == Poe2ModTable.JewelDomain),
            CoreDestabiliser => Destabilise(item, type, c),
            AncientInfuser => InfuseTablet(item, type, c),
            VaalCultivationOrb => Cultivate(item, type, c),
            _ => null,
        };
    }

    // Architect's Orb: "The chance of either outcome (additional enchantment or destroy the item) is 50% ... it cannot roll an
    // enchantment of the same mod group" (web:poe2wiki.net/wiki/Architect's_Orb; web:maxroll.gg/poe2/resources/corruption-outcomes
    // says the same). Equipment and jewels, corrupted once.
    static Outcome? CorruptTwice(Item item, Poe2Items.ItemType type, Context c)
    {
        if (!item.Corrupted || item.TwiceCorrupted || !item.Components.Contains("Mods") || Poe2ModTable.DomainOf(type) == Poe2ModTable.FlaskDomain) return null;
        if (RollCorruption(item, type, c) is not { } enchant) return null;
        return c.Random.Next(100) < SecondCorruptionDestroysPercent ? new(item, OutcomeKind.Destroyed)
            : Changed(item with { TwiceCorrupted = true, Mods = [.. item.Mods, enchant with { Section = ModSection.Enchant }] });
    }

    // Crystallised Corruption: "This has a 50/50 chance to destroy the gem", else "a second corruption outcome, but cannot choose
    // the same one twice" (web:maxroll.gg/poe2/resources/corruption-outcomes). The other outcomes as likely as each other: inferred
    // from the Vaal Orb's. A gem from a save before Item.CorruptionResult was kept counts as one nothing happened to.
    static Outcome? CorruptGemTwice(Item item, Context c)
    {
        if (!item.Corrupted || item.TwiceCorrupted || !item.Components.Contains("SkillGem") || HoldsSupports(item)) return null;
        if (GemOutcome(item, c, item.CorruptionResult, omen: false, out _) is not { } changed) return null;
        return c.Random.Next(100) < SecondCorruptionDestroysPercent ? new(item, OutcomeKind.Destroyed) : Changed(changed with { TwiceCorrupted = true });
    }

    // The Vaal infusers, on an item at its highest quality ("Item is not 20% or higher Quality"): "Each use of this infuser has a
    // chance to add 1-2% quality or Corrupt the item" (web:maxroll.gg/poe2/resources/corruption-outcomes). The odds: Numbers.cs.
    static Outcome? Infuse(Item item, Poe2Items.ItemType type, Context c, bool fits)
    {
        int maximum = MaximumQualityOf(item, type, c), highest = Math.Min(QualityCap, maximum + InfuserQualityOver);
        if (!fits || item.Corrupted || item.Quality < maximum || item.Quality >= highest) return null;
        return Changed(c.Random.Next(100) < InfuserCorruptsPercent ? item with { Corrupted = true }
            : item with { Quality = (byte)Math.Min(item.Quality + c.Random.Next(1, 3), highest) });
    }

    // Orb of Extraction: "Destroys an Equipment item, returning any non Socket-Bound Augments socketed in it". A jewel in a socket
    // is refused: it "can be removed at any time".
    static Outcome? Extract(Item item, Context c)
    {
        if (!item.Components.Contains("Mods") || item.Components.Contains("SkillGem")) return null;
        var held = item.Sockets.Select(s => s.Gem).OfType<Item>().ToList();
        var back = held.Where(g => g.TypeHash is var hash && c.TypeByHash?.Invoke(hash) is { } t && !Poe2Items.IsJewel(t)
            && c.Data.SoulCoreOf(t.Id) is not { Bound: true }).ToList();
        return back.Count == 0 ? null : new(item, OutcomeKind.Destroyed) { Returned = back };
    }

    // An Orb of Sacrifice: "Upgrades a Corruption Enchantment on a Rare ... and removes a random Modifier". The upgrade of
    // Mods row Corruption... is the row CorruptionUpgrade... (107 of the 111 rows; the four immunities of jewels have none).
    static Outcome? Sacrifice(Item item, Poe2Items.ItemType type, Context c, bool fits)
    {
        if (!fits || item.Rarity != ItemRarity.Rare || !item.Corrupted) return null;
        var open = item.Mods.Select((m, i) => (Index: i, Up: m.Section == ModSection.Enchant ? UpgradeOf(c.Mods, m) : null)).Where(p => p.Up is not null).ToList();
        var have = Explicits(item);
        var removable = Removable(item, have, c, null);
        if (open.Count == 0 || removable.Count == 0) return null;
        var (index, up) = open[c.Random.Next(open.Count)];
        var enchants = item.Mods.Select((m, i) => i == index ? Poe2ModTable.Rolled(up!, c.Random) with { Section = ModSection.Enchant } : m).ToList();
        have.RemoveAt(removable[c.Random.Next(removable.Count)]);
        return Changed(Finish(item with { Mods = enchants }, type, c, ItemRarity.Rare, have) with { Corrupted = true });
    }

    // Core Destabiliser: "Modifies a Soul Core unpredictably, with a chance to destroy it", on SoulCores of the type SoulCore (0x1421523a0).
    // Web: one more of it, another of its tier, an Ancient one, or none left (poe2wiki.net/wiki/Core_Destabiliser,
    // vhpg.com/poe-2-core-destabiliser, "The exact probabilities ... are not established"); a quarter each is ours. The tiers are the
    // rows' RequiredLevel (0, 50, 60); the four of 60 are those with the limit AncientAugment. One core of a stack changes.
    static Outcome? Destabilise(Item item, Poe2Items.ItemType type, Context c)
    {
        if (c.Data.SoulCoreOf(type.Id) is not { Type: "SoulCore" } core) return null;
        var cores = c.Data.SoulCores.Where(s => s.Type == core.Type && s.Id != core.Id).OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
        int ancient = c.Data.SoulCores.Where(s => s.Type == core.Type).Max(s => s.Level);
        List<Poe2Items.ItemType> Of(int level) => [.. cores.Where(s => s.Level == level).Select(s => c.TypeOf?.Invoke(s.Id)).OfType<Poe2Items.ItemType>()];
        var (same, higher) = (Of(core.Level), Of(ancient));
        if (same.Count == 0 || higher.Count == 0) return null;                            // whatever is drawn, so that a refusal tells nothing
        List<Item> any = [Poe2Items.Create(type), .. same.Concat(higher).Select(t => Poe2Items.Create(t))];
        int outcome = c.Random.Next(4);
        if (outcome == 0) return new(item, OutcomeKind.Changed) { Returned = [Poe2Items.Create(type)], MayReturn = any };
        var made = outcome switch { 1 => same[c.Random.Next(same.Count)], 2 => higher[c.Random.Next(higher.Count)], _ => null };
        var left = item with { StackSize = (ushort)(item.StackSize - 1) };
        return new(left.StackSize == 0 ? item : left, left.StackSize == 0 ? OutcomeKind.Destroyed : OutcomeKind.Changed)
            { Returned = made is null ? null : [Poe2Items.Create(made)], MayReturn = any };
    }

    // Ancient Infuser: "Modifies a Tablet unpredictably and Corrupts it", on an identified tablet that is not corrupted (0x142b978f0,
    // Incursion2CorruptionCurrencies). Web (maxroll.gg/poe2/resources/corruption-outcomes): "Add a random tablet modifier,
    // bypassing its default modifier limit", "Add up to 10 additional uses", "Transform the tablet into a random type of
    // tablet, rerolling all of its modifiers", "Destroy the tablet"; the same likelihood for each is ours. Ours too: a normal tablet,
    // which has no modifiers, gets none, and a unique one is refused, as no source says what becomes of it.
    static Outcome? InfuseTablet(Item item, Poe2Items.ItemType type, Context c)
    {
        if (type.ClassName != TabletClass || item.Corrupted || item.Rarity == ItemRarity.Unique) return null;
        var have = Explicits(item);
        switch (c.Random.Next(item.Rarity == ItemRarity.Normal ? 1 : 0, 4))
        {
            case 0:
                return RollOne(item, type, c, null, have, 0) is { } mod
                    ? Changed(Finish(item, type, c, item.Rarity, [.. have, mod]) with { Corrupted = true }) : null;
            case 1:
                return Changed(WithUses(item, Uses(item) + 1 + c.Random.Next(InfusedTabletUses), int.MaxValue) with { Corrupted = true });
            case 2:
                var types = c.Data.Tablets.Where(t => t != type.Id).Select(t => c.TypeOf?.Invoke(t)).OfType<Poe2Items.ItemType>().ToList();
                if (types.Count == 0) return null;
                var next = types[c.Random.Next(types.Count)];
                var made = WithUses(Poe2Items.Create(next, 1, c.Random), Uses(item)) with { ItemLevel = item.ItemLevel, RequiredLevel = next.DropLevel };
                var rolled = new List<ItemMod>();
                foreach (var old in have)
                    if (RollOne(made, next, c, c.Mods.KindOf(old), rolled, 0) is { } other) rolled.Add(other);
                return Changed((item.Rarity == ItemRarity.Normal ? made : Finish(made, next, c, item.Rarity, rolled, newName: true)) with { Corrupted = true });
            default:
                return new(item, OutcomeKind.Destroyed);
        }
    }

    // Vaal Cultivation Orb: "Replaces other Uniques with a Corrupted Unique of the same Item Class". The client (0x1421524e0) wants an
    // identified unique of a class that can be corrupted, and one that is not a Vaal Unique must not be corrupted. A Vaal Unique is
    // one with a modifier of Incursion2MutatedUniqueModsClient's OriginalMods (0x142b97aa0); its "up to 2 modifiers" are replaced by
    // UniqueMutatedVaal... rows, but which of them a unique can get is the server's alone: refused.
    static Outcome? Cultivate(Item item, Poe2Items.ItemType type, Context c)
    {
        if (item.Rarity != ItemRarity.Unique || item.Corrupted || IsVaalUnique(item, c.Data) || HoldsJewel(item) || type.ClassName is not { } klass || !c.Data.Corruptible.Contains(klass)) return null;
        return c.UniqueOfClass?.Invoke(type, item.ItemLevel, c.Random) is { } other ? Changed(other with { Corrupted = true }) : null;
    }

    /// <summary>Whether a unique is a Vaal Unique to the client (0x142b97aa0).</summary>
    public static bool IsVaalUnique(Item item, Poe2CraftingData data) => item.Mods.Any(m => data.VaalUniqueMods.Contains(m.Hash));

    /// <summary>The upgraded row of a corruption enchantment, or null (upgraded already, or it has none).</summary>
    public static Poe2ModTable.Mod? UpgradeOf(Poe2ModTable mods, ItemMod enchant) =>
        mods.ByHash(enchant.Hash) is { Source: Poe2ModTable.CorruptedPool } row && row.Id.StartsWith("Corruption", StringComparison.Ordinal)
            ? mods.ById("CorruptionUpgrade" + row.Id["Corruption".Length..]) : null;
}
