using System.Runtime.CompilerServices;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Every PoE2 crafting item the server applies to another item (PORTING-POE2.md, wave 72): the orbs and their Greater /
/// Perfect tiers, the quality currencies, Artificer's and Jeweller's Orbs, essences, runes and soul cores into augment
/// sockets, and the omens that bend the next orb. The rules are the CurrencyItems descriptions of build 26744644 (quoted
/// per method), TieredCurrency's minimum modifier levels and the Essences / SoulCores tables
/// (<see cref="Poe2CraftingData"/>); where the data says nothing the choice is marked "ours" or "unconfirmed".
/// <para>Wave 39's Transmutation, Augmentation and Scroll of Wisdom stay in <see cref="Poe2Currency"/>; everything goes
/// through <see cref="Apply"/>. A null outcome means the item refuses the currency: nothing is spent.</para>
/// <para>Seam for wave 69 (I1's roll API): <see cref="RollOne"/> filters <see cref="Poe2ModTable.Candidates"/> itself
/// (minimum level, kind, omen filters); once <c>ModRollOptions</c> is in, it can pass them instead.</para>
/// <para>2026-12-05 (Agents/docs/poe2-items-crafting.md, behind <see cref="Rules"/>): the Orb of Alchemy's 2 + 2, the
/// Divine Orb's implicits and uniques, the Vaal Orb's outcomes per item kind, the Orb of Chance's classes and the Omen of
/// the Ancients, the essences' outcome choice, desecration (the Abyss bones and their omens), the fluxes, the distilled
/// emotions, the Omen of Sanctification, and the corrupted / sanctified refusals of the Mirror.</para>
/// </summary>
public static partial class Poe2Crafting
{
    /// <summary>Whether the rules of Agents/docs/poe2-items-crafting.md apply (env <c>Game_POE2_CRAFTING_RULES</c>, on
    /// unless "0"). Off: wave 72's rules (Alchemy's kinds by weight, Divine on explicits only, Vaal's four equipment
    /// outcomes with a Divine reroll, Chance on any equipment) and no desecration, fluxes or distilled emotions.</summary>
    public static bool Rules { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_CRAFTING_RULES") != "0";

    const string C = "Metadata/Items/Currency/";
    public const string RegalOrb = C + "CurrencyUpgradeMagicToRare", ExaltedOrb = C + "CurrencyAddModToRare", ChaosOrb = C + "CurrencyRerollRare",
        OrbOfAlchemy = C + "CurrencyUpgradeToRare", OrbOfAlteration = C + "CurrencyRerollMagic", OrbOfScouring = C + "CurrencyConvertToNormal",
        OrbOfAnnulment = C + "CurrencyRemoveMod", DivineOrb = C + "CurrencyModValues", BlessedOrb = C + "CurrencyRerollImplicit",
        SacredOrb = C + "CurrencyRerollDefences", VaalOrb = C + "CurrencyCorrupt", OrbOfChance = C + "CurrencyUpgradeRandomly",
        FracturingOrb = C + "CurrencyFractureRare", MirrorOfKalandra = C + "CurrencyDuplicate", HinekorasLock = C + "CurrencyHinekorasLock",
        ArtificersOrb = C + "CurrencyAddEquipmentSocket", BlacksmithsWhetstone = C + "CurrencyWeaponQuality", ArmourersScrap = C + "CurrencyArmourQuality",
        ArcanistsEtcher = C + "CurrencyMagicQuality", GlassblowersBauble = C + "CurrencyFlaskQuality", GemcuttersPrism = C + "CurrencyGemQuality",
        LesserJewellersOrb = C + "CurrencyAddSkillGemSocket3", GreaterJewellersOrb = C + "CurrencyAddSkillGemSocket4",
        PerfectJewellersOrb = C + "CurrencyAddSkillGemSocket5";

    /// <summary>Omen rules match the last part of the Id for both Currency/Omen... and Omens/... paths.</summary>
    public const string OmenWhittling = "OmenOnChaosLowestLevelMod", OmenSinistralErasure = "OmenOnChaosPrefix", OmenDextralErasure = "OmenOnChaosSuffix",
        OmenSinistralAlchemy = "OmenOnAlchemyMaximumPrefixes", OmenDextralAlchemy = "OmenOnAlchemyMaximumSuffixes",
        OmenSinistralCoronation = "OmenOnRegalPrefix", OmenDextralCoronation = "OmenOnRegalSuffix", OmenHomogenisingCoronation = "OmenOnRegalAddExistingModType",
        OmenChaoticRarity = "OmenOnChaosMapItemRarity", OmenChaoticQuantity = "OmenOnChaosMapPackSize",
        OmenChaoticMonsters = "OmenOnChaosMapMonsterRarity", OmenChaoticEffectiveness = "OmenOnChaosMapMonsterEffectiveness",
        OmenCorruption = "OmenOnVaalRemoveDoNothingOutcome", OmenGreaterExaltation = "OmenOnExaltAddTwoMods",
        OmenSinistralExaltation = "OmenOnExaltAddPrefixes", OmenDextralExaltation = "OmenOnExaltAddSuffixes", OmenHomogenisingExaltation = "OmenOnExaltAddExistingModType", OmenCatalysing = "OmenOnExaltConsumeQuality",
        OmenGreaterAnnulment = "OmenOnAnnulRemoveTwoMods", OmenSinistralAnnulment = "OmenOnAnnulRemovePrefixes", OmenDextralAnnulment = "OmenOnAnnulRemoveSuffixes",
        OmenBlessed = "OmenOnDivineRerollImplicits", OmenChance = "OmenOnChanceNotDestroy",
        OmenSinistralCrystallisation = "OmenOnPerfectEssencePrefix", OmenDextralCrystallisation = "OmenOnPerfectEssenceSuffix",
        OmenAncients = "OmenOnChanceAncientOrb", OmenSanctification = "OmenOnDivineSanctify", OmenLight = "OmenOnAnnulRemoveAbyssMod",
        OmenAbyssalEchoes = "OmenOnAbyssRerollOptions", OmenSovereign = "OmenOnAbyssGuarenteeLichTypeMod1",
        OmenLiege = "OmenOnAbyssGuarenteeLichTypeMod2", OmenBlackblooded = "OmenOnAbyssGuarenteeLichTypeMod3",
        OmenPutrefaction = "OmenOnAbyssVeilAllAndCorrupt", OmenSinistralNecromancy = "OmenOnAbyssAddPrefixes",
        OmenDextralNecromancy = "OmenOnAbyssAddSuffixes";

    /// <summary>The highest quality (the .it files' Quality max_quality = 20; the 1.0 client: "up to a default maximum of 20%").</summary>
    public const int MaximumQuality = 20;

    /// <summary>The highest quality a corruption reaches ("±10% to Quality, up to 23%", web:poe2wiki.net/wiki/Corrupted).</summary>
    public const int MaximumCorruptedQuality = 23;

    /// <summary>The kind an augment (rune) socket is sent with: 3. The 1.0 client's Sockets reader keeps the byte's upper
    /// seven bits as the socket's kind (<c>0x1429101ff</c>, build 27491293), and its test whether the held item fits
    /// (<c>0x14290f9b0</c>) lets a SoulCores item into kind 3 only (1: support gems, 2: jewels). Any other kind draws
    /// the socket, but a click on it with a rune sends nothing.</summary>
    public const SocketColour AugmentSocketColour = (SocketColour)3;

    /// <summary>TieredCurrency (build 26744644) for a run without data/poe2/crafting.json.</summary>
    public static readonly IReadOnlyDictionary<string, int> DefaultTiered = new Dictionary<string, int>
    {
        [C + "CurrencyUpgradeToMagic2"] = 44, [C + "CurrencyUpgradeToMagic3"] = 70, [C + "CurrencyAddModToMagic2"] = 44,
        [C + "CurrencyAddModToMagic3"] = 70, [C + "CurrencyUpgradeMagicToRare2"] = 35, [C + "CurrencyUpgradeMagicToRare3"] = 50,
        [C + "CurrencyAddModToRare2"] = 35, [C + "CurrencyAddModToRare3"] = 50, [C + "CurrencyRerollRare2"] = 35, [C + "CurrencyRerollRare3"] = 50,
    };

    public enum OutcomeKind { Changed, Destroyed, Copied }

    /// <summary>What a currency made: the changed item (<see cref="OutcomeKind.Changed"/>), the target destroyed (Orb of
    /// Chance), or a new item beside the unchanged target (<see cref="OutcomeKind.Copied"/>: Mirror of Kalandra), and the
    /// omens it used up.</summary>
    public sealed record Outcome(Item Item, OutcomeKind Kind = OutcomeKind.Changed, IReadOnlyList<string>? OmensUsed = null)
    {
        /// <summary>What comes into the main inventory beside it (Orb of Extraction: the augments, Core Destabiliser: a core).</summary>
        public IReadOnlyList<Item>? Returned { get; init; }

        /// <summary>Each item a random outcome could bring into the main inventory, the drawn one or not (null: only <see cref="Returned"/>).</summary>
        public IReadOnlyList<Item>? MayReturn { get; init; }
    }

    /// <summary>What a currency use may read: the mod table and generator, the crafting data, the active omens (their
    /// Ids or the Ids' last part), the type of an item by Id (a rune's) and the unique an Orb of Chance makes of a base
    /// (null: none, the orb is refused). Without <see cref="Unique"/> the Orb of Chance is refused.</summary>
    public sealed record Context(Poe2ModTable Mods, Random Random)
    {
        public Poe2CraftingData Data { get; init; } = Poe2CraftingData.Empty;
        public IReadOnlyCollection<string> Omens { get; init; } = [];
        public Func<string, Poe2Items.ItemType?>? TypeOf { get; init; }
        public Func<Poe2Items.ItemType, Random, Item?>? Unique { get; init; }

        /// <summary>The Omen of the Ancients' unique: a random unique of the item's class (any base of it), or null when
        /// the class has none; without it the omen is not used.</summary>
        public Func<Poe2Items.ItemType, int, Random, Item?>? UniqueOfClass { get; init; }

        /// <summary>The unique items' table, for a Divine Orb on a unique (its mods' ranges); null: <see cref="Poe2Uniques.Current"/>.</summary>
        public Poe2Uniques? Uniques { get; init; }

        /// <summary>The socket a click names (the client's put message), for a rune, soul core or idol. Null: the use
        /// names none, and <see cref="Socket"/> picks it.</summary>
        public int? ClickedSocket { get; init; }

        /// <summary>The character's level: a Masterwork Rune makes no augment above it.</summary>
        public int CharacterLevel { get; init; } = int.MaxValue;

        /// <summary>The target is worn, or a jewel in the passive tree: the client refuses some currencies there.</summary>
        public bool Worn { get; init; }

        /// <summary>The other worn items of a worn target: their augments count towards a limit.</summary>
        public IReadOnlyList<Item> OtherWorn { get; init; } = [];

        /// <summary>The type hashes of the runes on a Martial Artist's body, for a worn target: they count towards a limit too.</summary>
        public IReadOnlyList<uint> Tattoos { get; init; } = [];

        /// <summary>A gem at a level it has as an item, and the levels its table has: for a corrupted gem.</summary>
        public Func<Item, (int Level, int Maximum)?>? GemLevel { get; init; }

        /// <summary>A gem as an item at another level, for the Thaumaturgic Fluxes.</summary>
        public Func<Item, int, Item?>? GemAtLevel { get; init; }

        /// <summary>An item's type by its HASH32 (a socketed augment's).</summary>
        public Func<uint, Poe2Items.ItemType?>? TypeByHash { get; init; }

        /// <summary>Whether Hinekora's Lock may be used (<see cref="Poe2Foresight"/>); refused without it.</summary>
        public bool Locks { get; init; }

        internal bool Has(string omen) => Omens.Any(o => o == omen || o.EndsWith("/" + omen, StringComparison.Ordinal));
    }

    // The currencies whose target must be corrupted ("Target is not corrupted", ItemErrorTargetNotCorrupted: 0x142b978f0, 0x142152790).
    static readonly HashSet<string> WantsCorrupted = [ArchitectsOrb, CrystallisedCorruption, SacrificeWeapon, SacrificeArmour, SacrificeJewellery, SacrificeJewel, VaalSiphoner];

    /// <summary>What <paramref name="currency"/> (a BaseItemTypes Id: an orb, an essence, a rune) makes of the target, or
    /// null when it refuses it. On an item under Hinekora's Lock that is settled already (<see cref="Poe2Foresight"/>), and
    /// what comes out is not locked.</summary>
    public static Outcome? Apply(string currency, Item target, Poe2Items.ItemType type, Context c)
    {
        if (currency == HinekorasLock) return c.Locks && (!Rules || Refusal(currency, target, c) is null) ? Changed(Poe2Foresight.Lock(target, c.Random)) : null;
        return target.Foresight == 0 ? Make(currency, target, type, c)
            : Make(currency, target with { Foresight = 0 }, type, c with { Random = Poe2Foresight.RandomOf(target.Foresight, currency) });
    }

    static Outcome? Make(string currency, Item target, Poe2Items.ItemType type, Context c)
    {
        // Before every other rule: the client's check of the scroll (0x14214d6b0) asks for modifiers and "not identified yet" alone, not
        // for corruption (Prospero's Coins drop corrupted and unidentified), a mirrored copy or a sanctified item.
        if (currency == Poe2Currency.ScrollOfWisdom) return Changed(Poe2Currency.Apply(currency, target, type, c.Mods, c.Random));
        if (target.Mirrored) return null;                            // "Mirrored copies cannot be modified"
        // "Can be modified while Corrupted" (0x142916b20): as if it were not, and corrupted it stays; the client looks at a mirrored and a
        // sanctified item first, so those stay as they are.
        // A Vaal Orb may be used on it again and again: its check (0x14214ed90) asks for corruption only through that function, with
        // the argument that lets the stat count, and for nothing else about it (what the live server answers is inferred from that).
        // The currencies that ask for a corrupted item see the true flag.
        if (target.Corrupted && !target.Sanctified && !WantsCorrupted.Contains(currency) && Own(target, type, c, "local_item_allow_modification_while_corrupted") != 0)
            return Make(currency, target with { Corrupted = false }, type, c) is { } made ? made with { Item = made.Item with { Corrupted = true } } : null;
        if (Rules && Refusal(currency, target, c) is not null) return null;
        // Before the sanctified check: SoulCores.CanSocketInCorruptedSanctified lets most augments into such items.
        if (c.Data.SoulCoreOf(currency) is { } core) return Changed(Socket(core, currency, target, type, c));
        // "Sanctified items cannot be modified further with crafting items" (web:poe2wiki.net/wiki/Sanctified).
        if (target.Sanctified && Rules) return null;
        // The 1.0 dataset can include SoulCoreStats in item-types.json without crafting.json. It lacks
        // CanSocketInUniqueItems and CanSocketInCorruptedSanctified, so only the full table above can authorise use on such an item.
        if (c.TypeOf?.Invoke(currency) is { Socketable: { } values } rune)
            return target.Rarity == ItemRarity.Unique || target.Corrupted || target.Sanctified || Poe2ItemProperties.SocketedStats(rune, type).Count == 0
                ? null : Changed(FillAugmentSocket(target, type, rune, values.Jewellery, at: c.ClickedSocket));
        if (c.Data.EssenceOf(currency) is { } essence) return Essence(essence, target, type, c);
        if (Rules && c.Data.AbyssBones.TryGetValue(currency, out var bone)) return Desecrate(bone, target, type, c);
        if (Rules && c.Data.LiquidEmotions.TryGetValue(currency, out var emotion)) return Changed(Emotion(emotion, target, type, c));
        if (c.Data.CatalystOf(currency) is { } catalyst) return Changed(Catalyse(catalyst, target, type, c));
        if (Rules && FluxElement(currency) is { } element) return Changed(Flux(element, target, type, c));
        if (Rules && Temple.Contains(currency)) return UseTemple(currency, target, type, c);
        if (Rules && FluxLevel(currency) is { } level) return Changed(RaiseKalguuran(level, target, type, c));
        if (Rules && currency == PerfectFlux) return Changed(RaiseGranted(target, c));
        if (Rules && currency == VaalSiphoner) return Changed(ApplySiphoner(target, type, c));
        int minimum = c.Data.Tiered.Count > 0 ? c.Data.MinimumModLevel(currency) : DefaultTiered.GetValueOrDefault(currency);
        string family = Family(currency);
        switch (currency)
        {
            case BlacksmithsWhetstone: return Changed(Quality(target, target.Components.Contains("Weapon"), maximum: MaximumQualityOf(target, type, c)));
            case ArmourersScrap: return Changed(Quality(target, target.Components.Contains("Armour"), maximum: MaximumQualityOf(target, type, c)));
            case ArcanistsEtcher: return Changed(Quality(target, HasTag(type, "wand", "staff", "sceptre"), maximum: MaximumQualityOf(target, type, c)));
            case GlassblowersBauble: return Changed(Quality(target, target.Components.Contains("Flask"), maximum: MaximumQualityOf(target, type, c)));
            case GemcuttersPrism: return Changed(Quality(target, target.Components.Contains("SkillGem") && target.Components.Contains("Sockets"), GemQuality));
            case ArtificersOrb: return Changed(Artificer(target, type, c));
            case LesserJewellersOrb: return Changed(Jeweller(target, 3));
            case GreaterJewellersOrb: return Changed(Jeweller(target, 4));
            case PerfectJewellersOrb: return Changed(Jeweller(target, 5));
            // "It cannot be used on corrupted, mirrored, or sanctified items" (web:poe2wiki.net/wiki/Mirror_of_Kalandra).
            case MirrorOfKalandra: return Rules && target.Corrupted ? null : Mirror(target);
        }
        if (Rules && currency == VaalOrb) return Corrupt(target, type, c);
        if (!target.Components.Contains("Mods") || target.Corrupted) return null;
        if (currency == VaalOrb) return Vaal(target, type, c);
        if (currency == SacredOrb) return Changed(Sacred(target, c.Random));
        if (currency == Poe2Currency.OrbOfTransmutation || currency == Poe2Currency.OrbOfAugmentation)
            return Changed(Poe2Currency.Apply(currency, target, type, c.Mods, c.Random));
        if (!target.Identified || c.Mods.Count == 0) return null;
        return family switch
        {
            _ when family == Poe2Currency.OrbOfTransmutation => Changed(Transmute(target, type, c, minimum)),
            _ when family == Poe2Currency.OrbOfAugmentation => Changed(Augment(target, type, c, minimum)),
            RegalOrb => Regal(target, type, c, minimum),
            ExaltedOrb => Exalt(target, type, c, minimum),
            ChaosOrb => Chaos(target, type, c, minimum),
            OrbOfAlchemy => Alchemy(target, type, c),
            OrbOfAlteration => Changed(Alteration(target, type, c)),
            OrbOfScouring => Changed(Scour(target, type, c)),
            OrbOfAnnulment => Annul(target, type, c),
            DivineOrb => Divine(target, type, c),
            BlessedOrb => Changed(Blessed(target, type, c.Random)),
            // A tablet cannot be fractured (ItemClasses.CanBeFractured; every other class with modifiers here can).
            FracturingOrb => Poe2ModTable.DomainOf(type) == Poe2ModTable.TabletDomain ? null : Changed(Fracture(target, c.Random, c.Mods)),
            OrbOfChance => Chance(target, type, c),
            _ => null,
        };
    }

    // "...Rare2" / "...Rare3": the Greater / Perfect orb of the family (not the Jeweller's Orbs, matched before).
    static string Family(string id) => id.Length > 0 && id[^1] is '2' or '3' ? id[..^1] : id;

    static Outcome? Changed(Item? item, params string[] omens) => item is null ? null : new(item, OutcomeKind.Changed, omens.Length > 0 ? omens : null);

    // ---- Orbs that add mods -------------------------------------------------------------------------------------------
    // The Greater and Perfect tiers have a Minimum Modifier Level and cannot be "used on items with an item level below" it
    // (KeywordPopups BetterCurrencyMinimumLevel, build 27491293): refused before anything is drawn, removed or used up.

    /// <summary>Orb of Transmutation, Greater (min. mod level 44) and Perfect (70): "Upgrades a Normal item to a Magic item
    /// with 1 modifier".</summary>
    public static Item? Transmute(Item item, Poe2Items.ItemType type, Context c, int minimum)
    {
        if (item.Rarity != ItemRarity.Normal || item.ItemLevel < minimum) return null;
        return RollOpen(item, type, c, ItemRarity.Magic, [], minimum) is { } mod ? Finish(item, type, c, ItemRarity.Magic, [mod]) : null;
    }

    /// <summary>Orb of Augmentation (+ Greater 44 / Perfect 70): "Augments a Magic item with a new random modifier".</summary>
    public static Item? Augment(Item item, Poe2Items.ItemType type, Context c, int minimum)
    {
        if (item.Rarity != ItemRarity.Magic || item.ItemLevel < minimum) return null;
        var have = Explicits(item);
        return RollOpen(item, type, c, ItemRarity.Magic, have, minimum) is { } mod ? Finish(item, type, c, ItemRarity.Magic, [.. have, mod]) : null;
    }

    /// <summary>Regal Orb (+ Greater 35 / Perfect 50): "Upgrades a Magic item to a Rare item, adding 1 modifier"; the magic
    /// mods stay and the item gets a rare name. Omens of Sinistral / Dextral Coronation: only a prefix / suffix; Omen of
    /// Homogenising Coronation: a mod of the same type as one on the item.</summary>
    public static Outcome? Regal(Item item, Poe2Items.ItemType type, Context c, int minimum)
    {
        if (item.Rarity != ItemRarity.Magic || item.ItemLevel < minimum || !Poe2ModTable.AllowsRarity(type, ItemRarity.Rare)) return null;
        var (only, omens) = OnlyKind(c, OmenSinistralCoronation, OmenDextralCoronation);
        var have = Explicits(item);
        var filter = Homogenising(c, OmenHomogenisingCoronation, have, omens);
        if (RollOpen(item, type, c, ItemRarity.Rare, have, minimum, only, filter) is not { } mod) return null;
        return Changed(Finish(item, type, c, ItemRarity.Rare, [.. have, mod], newName: true), [.. omens]);
    }

    /// <summary>Exalted Orb (+ Greater 35 / Perfect 50): "Augments a Rare item with a new random modifier". Omen of Greater
    /// Exaltation: two mods; Sinistral / Dextral: only prefixes / suffixes; Homogenising: of a type already on it.</summary>
    public static Outcome? Exalt(Item item, Poe2Items.ItemType type, Context c, int minimum)
    {
        if (item.Rarity != ItemRarity.Rare || item.ItemLevel < minimum) return null;
        var (only, omens) = OnlyKind(c, OmenSinistralExaltation, OmenDextralExaltation);
        var have = Explicits(item);
        var filter = Homogenising(c, OmenHomogenisingExaltation, have, omens);
        var favoured = c.Has(OmenCatalysing) ? CatalystFavour(item) : null;
        if (favoured is not null) omens.Add(OmenCatalysing);
        if (RollOpen(item, type, c, ItemRarity.Rare, have, minimum, only, filter, favoured) is not { } first) return null;
        have.Add(first);
        if (c.Has(OmenGreaterExaltation))
        {
            omens.Add(OmenGreaterExaltation);
            if (RollOpen(item, type, c, ItemRarity.Rare, have, minimum, only, filter, favoured) is { } second) have.Add(second);
            // With a Homogenising omen both must match, or the use fails (the same page).
            else if (filter is not null) return null;
        }
        return Changed(Finish(favoured is null ? item : WithoutCatalyst(item), type, c, ItemRarity.Rare, have), [.. omens]);
    }

    /// <summary>Chaos Orb (+ Greater 35 / Perfect 50; PoE2's): "Removes a random modifier and augments a Rare item with a
    /// new random modifier". A fractured mod is never removed. Omen of Whittling: the lowest level mod goes; Sinistral /
    /// Dextral Erasure: only a prefix / suffix goes. The new mod may be of either open kind (the removed one's included).</summary>
    public static Outcome? Chaos(Item item, Poe2Items.ItemType type, Context c, int minimum)
    {
        if (item.Rarity != ItemRarity.Rare || item.ItemLevel < minimum) return null;
        if (Rules && ChaoticWaystone(item, type, c, minimum) is { } waystone) return waystone;
        var (onlyRemove, omens) = OnlyKind(c, OmenSinistralErasure, OmenDextralErasure);
        var have = Explicits(item);
        var removable = Removable(item, have, c, onlyRemove);
        if (c.Has(OmenWhittling) && removable.Count > 0)
        {
            omens.Add(OmenWhittling);
            int lowest = removable.Min(i => c.Mods.ByHash(have[i].Hash)?.Level ?? 0);
            removable = [.. removable.Where(i => (c.Mods.ByHash(have[i].Hash)?.Level ?? 0) == lowest)];
        }
        if (removable.Count == 0) return null;
        have.RemoveAt(removable[c.Random.Next(removable.Count)]);
        if (RollOpen(item, type, c, ItemRarity.Rare, have, minimum) is not { } mod) return null;
        return Changed(Finish(item, type, c, ItemRarity.Rare, [.. have, mod]), [.. omens]);
    }

    /// <summary>Orb of Alchemy: "Upgrades a Normal or Magic item to a Rare item with 4 random modifiers" ("Current
    /// modifiers are not retained"). Omens of Sinistral / Dextral Alchemy: the most prefixes / suffixes the item may have.</summary>
    public static Outcome? Alchemy(Item item, Poe2Items.ItemType type, Context c)
    {
        if (item.Rarity is not (ItemRarity.Normal or ItemRarity.Magic) || !Poe2ModTable.AllowsRarity(type, ItemRarity.Rare)) return null;
        var (most, omens) = OnlyKind(c, OmenSinistralAlchemy, OmenDextralAlchemy);
        var have = new List<ItemMod>();
        var bare = item with { Mods = [.. item.Mods.Where(m => m.Section != ModSection.Explicit)] };
        if (Rules)
        {
            // "guaranteeing four affixes - 2 prefixes and 2 suffixes" (web:poe2wiki.net/wiki/Rarity); the Sinistral /
            // Dextral Alchemy omens: "the maximum number of prefix / suffix modifiers" (CurrencyItems), the rest of the
            // four of the other kind.
            var (maxPrefixes, maxSuffixes) = Poe2Currency.AffixLimits(bare, type, ItemRarity.Rare);
            int prefixes = most == Poe2ModTable.Prefix ? maxPrefixes : most == Poe2ModTable.Suffix ? 4 - maxSuffixes : 2;
            prefixes = Math.Clamp(prefixes, 0, maxPrefixes);
            int suffixes = Math.Min(maxSuffixes, 4 - prefixes);
            foreach (var (kind, count) in new[] { (Poe2ModTable.Prefix, prefixes), (Poe2ModTable.Suffix, suffixes) })
                for (int n = 0; n < count && RollOne(bare, type, c, kind, have, 0) is { } mod; n++) have.Add(mod);
            return have.Count == 0 ? null : Changed(Finish(bare, type, c, ItemRarity.Rare, have, newName: true), [.. omens]);
        }
        for (int n = 0; n < 4; n++)
        {
            // The favoured kind first, up to its limit; then whatever is open.
            var mod = (most is not null ? RollOpen(bare, type, c, ItemRarity.Rare, have, 0, most) : null) ?? RollOpen(bare, type, c, ItemRarity.Rare, have, 0);
            if (mod is null) break;
            have.Add(mod);
        }
        return have.Count == 0 ? null : Changed(Finish(bare, type, c, ItemRarity.Rare, have, newName: true), [.. omens]);
    }

    /// <summary>Orb of Alteration: "Reforges a magic item with new random modifiers": one or two (as likely; ours).</summary>
    public static Item? Alteration(Item item, Poe2Items.ItemType type, Context c)
    {
        if (item.Rarity != ItemRarity.Magic) return null;
        var bare = item with { Mods = [.. item.Mods.Where(m => m.Section != ModSection.Explicit)], FracturedCount = 0 };
        var have = new List<ItemMod>();
        for (int n = c.Random.Next(1, 3); n > 0 && RollOpen(bare, type, c, ItemRarity.Magic, have, 0) is { } mod; n--) have.Add(mod);
        return have.Count == 0 ? null : Finish(bare, type, c, ItemRarity.Magic, have);
    }

    // ---- Orbs that remove or change mods ------------------------------------------------------------------------------

    /// <summary>Orb of Scouring: "Removes all modifiers from an item" (a magic or rare one). Fractured mods stay, and so
    /// does the rarity then; otherwise the item is normal again.</summary>
    public static Item? Scour(Item item, Poe2Items.ItemType type, Context c)
    {
        if (item.Rarity is not (ItemRarity.Magic or ItemRarity.Rare)) return null;
        var kept = Explicits(item).Take(item.FracturedCount).ToList();
        if (kept.Count == 0)
            return item with { Rarity = ItemRarity.Normal, NameWords = [], Mods = [.. item.Mods.Where(m => m.Section != ModSection.Explicit)],
                RequiredLevel = Poe2Currency.RequiredLevel(type.DropLevel, c.Mods, []) };
        return Finish(item, type, c, item.Rarity, kept);
    }

    /// <summary>Orb of Annulment: "Removes a random modifier from an item" (magic or rare; never a fractured mod). Omen of
    /// Greater Annulment: two; Sinistral / Dextral Annulment: only prefixes / suffixes.</summary>
    public static Outcome? Annul(Item item, Poe2Items.ItemType type, Context c)
    {
        if (item.Rarity is not (ItemRarity.Magic or ItemRarity.Rare)) return null;
        var (only, omens) = OnlyKind(c, OmenSinistralAnnulment, OmenDextralAnnulment);
        var have = Explicits(item);
        int count = 1;
        if (c.Has(OmenGreaterAnnulment)) { count = 2; omens.Add(OmenGreaterAnnulment); }
        // Omen of Light: "your next Orb of Annulment will remove only Desecrated modifiers" (revealed or not).
        bool light = Rules && c.Has(OmenLight);
        if (light) omens.Add(OmenLight);
        int removed = 0;
        for (; removed < count; removed++)
        {
            var removable = Removable(item, have, c, only).Where(i => !light || IsDesecrated(c.Mods, have[i])).ToList();
            if (removable.Count == 0) break;
            have.RemoveAt(removable[c.Random.Next(removable.Count)]);
        }
        return removed == 0 ? null : Changed(Finish(item, type, c, item.Rarity, have), [.. omens]);
    }

    /// <summary>Divine Orb: "Randomises the numeric values of modifiers on an item": each explicit mod's values anew in its
    /// row's ranges (fractured mods keep theirs). Omen of the Blessed: the implicit mods instead.</summary>
    public static Outcome? Divine(Item item, Poe2Items.ItemType type, Context c)
    {
        if (c.Has(OmenBlessed)) return Changed(Blessed(item, type, c.Random), OmenBlessed);
        if (Rules && c.Has(OmenSanctification))
            return item.Rarity == ItemRarity.Rare ? Changed(Sanctify(item, c.Random, (m, i) => Scales(m, i, type, c)), OmenSanctification) : null;
        var fractured = item.FracturedIndexes();
        bool any = false;
        var mods = item.Mods.Select((m, i) =>
        {
            if (fractured.Contains(i) || RerollRanges(m, item, type, c) is not { } ranges) return m;
            any = true;
            return m with { Values = [.. ranges.Select(s => c.Random.Next(s.Min, s.Max + 1))] };
        }).ToList();
        return any ? Changed(item with { Mods = mods }) : null;
    }

    // The ranges a Divine Orb rolls a modifier's values in, or null when it leaves the modifier as it is.
    // "Divine Orbs reroll the values within the range of all implicit and explicit modifiers on an item"
    // (web:poe2wiki.net/wiki/Divine_Orb; the CurrencyItems text, "the numeric values of modifiers on an item", names
    // no section). A unique's mods take their ranges from the unique table.
    static IReadOnlyList<(int Min, int Max)>? RerollRanges(ItemMod m, Item item, Poe2Items.ItemType type, Context c)
    {
        IReadOnlyList<(int Min, int Max)>? ranges = m.Section switch
        {
            ModSection.Explicit when c.Mods.ByHash(m.Hash) is { } row => [.. row.Stats.Select(s => (s.Min, s.Max))],
            ModSection.Explicit or ModSection.Implicit when Rules && item.Rarity == ItemRarity.Unique && (c.Uniques ?? Poe2Uniques.Current).ModByHash(m.Hash) is { } u
                => [.. u.Stats.Select(s => (Math.Min(s.Min, s.Max), Math.Max(s.Min, s.Max)))],
            ModSection.Implicit when Rules && type.Implicits?.FirstOrDefault(r => r.Hash == m.Hash) is { } row => [.. row.Stats.Select(s => (s.Min, s.Max))],
            _ => null,
        };
        return ranges?.Count == m.Values.Count ? ranges : null;
    }

    /// <summary>The Omen of Sanctification's Divine Orb on a rare item: "a modifier magnitude multiplier of 0.78x to 1.22x
    /// (in 0.01 increments) is applied to each modifier independently and then rounds up the value"; the item is then
    /// Sanctified and "cannot be modified further with crafting items" (web:poe2wiki.net/wiki/Sanctified). Fractured mods
    /// are left as they are (ours: the Divine Orb never touches them).</summary>
    public static Item Sanctify(Item item, Random random, Func<ItemMod, int, bool>? scales = null)
    {
        var fractured = item.FracturedIndexes();
        var mods = item.Mods.Select((m, i) => m.Section is not (ModSection.Explicit or ModSection.Implicit) || fractured.Contains(i) ? m
            : m with { Values = [.. m.Values.Select((v, k) => scales?.Invoke(m, k) == false ? v : Magnitude(v, random.Next(78, 123), roundUp: true))] }).ToList();
        return item with { Mods = mods, Sanctified = true };
    }

    /// <summary>A value times <paramref name="percent"/> / 100: rounded up (away from zero) for sanctification, or as the
    /// corruption's multiplier rounds, "trunc(value + 0.5)" (web:poe2wiki.net/wiki/Corrupted, the players' measurement).</summary>
    public static int Magnitude(int value, int percent, bool roundUp)
    {
        double scaled = value * percent / 100.0;
        return roundUp ? (int)(Math.Sign(scaled) * Math.Ceiling(Math.Abs(scaled) - 1e-9)) : (int)Math.Truncate(scaled + 0.5);
    }

    /// <summary>Blessed Orb: "Randomises the numeric values of the implicit modifiers of an item" (the type's rows).</summary>
    public static Item? Blessed(Item item, Poe2Items.ItemType type, Random random)
    {
        bool any = false;
        var mods = item.Mods.Select(m =>
        {
            if (m.Section != ModSection.Implicit || type.Implicits?.FirstOrDefault(i => i.Hash == m.Hash) is not { } row) return m;
            any = true;
            return m with { Values = [.. row.Stats.Select(s => random.Next(s.Min, s.Max + 1))] };
        }).ToList();
        return any && !item.Corrupted ? item with { Mods = mods } : null;
    }

    /// <summary>Sacred Orb: "Randomises the numeric values of base defences on an armour": the Armour component's base roll
    /// (0–31, wave 33's byte).</summary>
    public static Item? Sacred(Item item, Random random) =>
        item.Components.Contains("Armour") ? item with { DefenceBaseRoll = (byte)random.Next(Item.MaximumDefenceBaseRoll + 1) } : null;

    /// <summary>Fracturing Orb: "Fracture a random modifier on a rare item with at least 4 Fracturable modifiers, locking it
    /// in place";
    /// "Cannot be used on Fractured items". The fractured mod moves to the front of the explicits
    /// (<see cref="Item.FracturedCount"/> 1, sent as the magic properties' +0x7a).</summary>
    public static Item? Fracture(Item item, Random random, Poe2ModTable? mods = null)
    {
        var have = Explicits(item);
        if (item.Rarity != ItemRarity.Rare || item.FracturedCount > 0) return null;
        // A desecrated modifier is not fracturable (KeywordPopups) and does not count towards the four: the 1.0 client counts
        // the fracturable ones (0x142151b70 with 0x142b4d320). Its own text wins over the wiki, which counts them all.
        var eligible = Enumerable.Range(0, have.Count).Where(i => mods is null || !Rules || !IsDesecrated(mods, have[i])).ToList();
        if (eligible.Count < 4) return null;
        int pick = eligible[random.Next(eligible.Count)];
        var order = have.Skip(pick).Take(1).Concat(have.Where((_, i) => i != pick)).ToList();
        return item with { Mods = [.. item.Mods.Where(m => m.Section != ModSection.Explicit), .. order], FracturedCount = 1 };
    }

    /// <summary>Vaal Orb: "Modifies an item unpredictably and Corrupts it". Equipment only here. The outcomes (unconfirmed
    /// odds, ours: as likely among those the item allows): nothing but the corruption; a corruption implicit (Mods
    /// GenerationType 5, sent in the enchant list); one more augment socket, past the base's limit; the explicit mods'
    /// values rerolled (as a Divine Orb). Omen of Corruption takes the "nothing" outcome away.</summary>
    public static Outcome? Vaal(Item item, Poe2Items.ItemType type, Context c)
    {
        if (!IsEquipment(type) || item.Corrupted) return null;
        var outcomes = new List<int>();
        var omens = new List<string>();
        if (c.Has(OmenCorruption)) omens.Add(OmenCorruption); else outcomes.Add(0);
        var enchant = item.Mods.Any(m => m.Section == ModSection.Enchant) ? null : RollCorruption(item, type, c);
        if (enchant is not null) outcomes.Add(1);
        if (!Poe2Items.IsBejewelled(type, item) && !SocketsClosed(item, type) && item.Components.Contains("Sockets")
            && (item.Components.Contains("Weapon") || item.Components.Contains("Armour") || HasTag(type, "wand", "staff", "sceptre")))
            outcomes.Add(2);
        // Only when the Divine Orb would change something: without the rules a unique's modifiers have no ranges.
        var fractured = item.FracturedIndexes();
        if (item.Mods.Where((m, i) => !fractured.Contains(i) && RerollRanges(m, item, type, c) is not null).Any()) outcomes.Add(3);
        if (outcomes.Count == 0) outcomes.Add(0);
        var corrupted = item with { Corrupted = true };
        var result = outcomes[c.Random.Next(outcomes.Count)] switch
        {
            1 => corrupted with { Mods = [.. item.Mods, enchant! with { Section = ModSection.Enchant }] },
            2 => corrupted with { Sockets = [.. item.Sockets, new ItemSocket(AugmentSocketColour)] },
            3 => Divine(item, type, c with { Omens = [] })!.Item with { Corrupted = true },
            _ => corrupted,
        };
        return Changed(result, [.. omens]);
    }

    // A corruption enchantment (I1's table, GenerationType 5) the item can have.
    static ItemMod? RollCorruption(Item item, Poe2Items.ItemType type, Context c) => c.Mods.RollCorruptedImplicit(item, type, c.Random);

    /// <summary>Orb of Chance: "Unpredictably either upgrades a Normal item to Unique rarity or destroys it". The unique (and
    /// whether there is one) is the unique items' code's (<see cref="Context.Unique"/>); without it the orb is refused.
    /// Omen of Chance: "your next Orb of Chance will not destroy the Item" (it stays as
    /// it was, the orb is spent). The omen is for the next orb, so it goes also when that one makes the unique (inferred from the text).
    /// The orb upgrades the item, as Transmutation and Alchemy do, so the unique has the base's item level (inferred from
    /// that text, not seen live); its level requirement is the unique's own.</summary>
    public static Outcome? Chance(Item item, Poe2Items.ItemType type, Context c)
    {
        if (item.Rarity != ItemRarity.Normal) return null;
        if (Rules)
        {
            // The classes Chanceableitemclasses lists (equipment, flasks, charms, traps, tablets); an older crafting.json
            // without the list: equipment. "Fractured items cannot be upgraded to unique" (web:poe2wiki.net/wiki/Fracturing_Orb).
            bool chanceable = c.Data.Chanceable.Count > 0 ? type.ClassName is { } klass && c.Data.Chanceable.Contains(klass) : IsEquipment(type);
            if (!chanceable || item.FracturedCount > 0) return null;
            // Omen of the Ancients: "will upgrade the Item to a random Unique of the same Item Class".
            if (c.Has(OmenAncients) && HoldsJewel(item)) return null;
            if (c.Has(OmenAncients) && c.UniqueOfClass?.Invoke(type, item.ItemLevel, c.Random) is { } ancient) return new(ancient, OutcomeKind.Changed, [OmenAncients]);
        }
        else if (!IsEquipment(type)) return null;
        // A base without a unique is refused. Web, not client: "If a base type has no corresponding Unique item, Orb of Chance cannot be
        // used on it", the Bombard Crossbow for one (iggm.com/news/poe-2-orb-of-chance-farming-trading-gambling, 1.0.0; also
        // poe2wiki.net/wiki/Orb_of_Chance). The client looks up only the item class (0x14214f860: ChanceableItemClasses), so it
        // sends the use, and the server lets it be without an answer, as every use it refuses.
        if (c.Unique?.Invoke(type, c.Random) is not { } unique) return null;
        if (c.Random.Next(100) < ChanceSuccessPercent) return new(KeptByChance(item, unique) with { ItemLevel = item.ItemLevel }, OutcomeKind.Changed, c.Has(OmenChance) ? [OmenChance] : null);
        return c.Has(OmenChance) ? new(item, OutcomeKind.Changed, [OmenChance]) : new(item, OutcomeKind.Destroyed);
    }

    // "The resulting Unique item will retain the original item's additional sockets and quality"; with the Omen of the Ancients they are
    // lost (web:iggm.com/news/poe-2-orb-of-chance-farming-trading-gambling). What is in the sockets stays with them, and the base's own
    // implicits keep their values: ours.
    static Item KeptByChance(Item item, Item unique)
    {
        if (unique.TypeHash != item.TypeHash) return unique;
        IEnumerable<ItemMod> Implicits(Item of) => of.Mods.Where(m => m.Section == ModSection.Implicit);
        return unique with
        {
            Quality = item.Quality, QualityType = item.QualityType, CatalystQuality = item.CatalystQuality, DefenceBaseRoll = item.DefenceBaseRoll,
            Sockets = item.Sockets.Count > 0 ? item.Sockets : unique.Sockets,
            Mods = Implicits(item).Select(m => m.Hash).SequenceEqual(Implicits(unique).Select(m => m.Hash))
                ? [.. Implicits(item), .. unique.Mods.Where(m => m.Section != ModSection.Implicit)] : unique.Mods,
        };
    }

    /// <summary>Whether a jewel sits in one of the item's sockets. A currency that makes an item of another base would lose it: refused (ours).</summary>
    static bool HoldsJewel(Item item) => item.Sockets.Any(s => s.Colour == Poe2Items.JewelSocketColour && s.Gem is not null);

    /// <summary>Mirror of Kalandra: "Creates a Mirrored copy of an item" ("an equipable non-unique item"; "Mirrored copies
    /// cannot be modified"). The target stays; the copy is mirrored, with its augments and its jewels, neither of which come out of it again, and without the supports in the target's granted skill, which
    /// are items of their own (ours).</summary>
    public static Outcome? Mirror(Item item) =>
        !item.Components.Contains("Mods") || item.Rarity == ItemRarity.Unique || item.Mirrored ? null : new(item with { Mirrored = true, Foresight = 0, InherentSkills = [], KeptSupports = null }, OutcomeKind.Copied);

    // ---- Quality and sockets ------------------------------------------------------------------------------------------

    /// <summary>Whetstone (martial weapon: the Weapon component), Armourer's Scrap (Armour), Arcanist's Etcher (wand, staff,
    /// sceptre), Glassblower's Bauble (Flask): <see cref="QualityPerUse"/> by item level, Gemcutter's Prism (SkillGem):
    /// <see cref="GemQuality"/>, up to the item's highest (<see cref="MaximumQualityOf"/>); refused
    /// there and on corrupted items, a Gemcutter's Prism also on support gems, which have no sockets ("Support Gems cannot be
    /// Modified", 0x14214d9d0).</summary>
    public static Item? Quality(Item item, bool fits, int? amount = null, int maximum = MaximumQuality)
    {
        if (!fits || !item.Components.Contains("Quality") || item.Corrupted || item.Quality >= maximum) return null;
        int add = amount ?? QualityPerUse(item.ItemLevel);
        return item with { Quality = (byte)Math.Min(maximum, item.Quality + add) };
    }

    /// <summary>The augment sockets a base may get from Artificer's Orbs: its .it Sockets socket_info entries, 2 for body
    /// armours and two-handed weapons ("1:5:100 2:5:100"), 1 for the rest.</summary>
    public static int MaximumSockets(Poe2Items.ItemType type) =>
        Poe2Items.IsBejewelled(type) ? 0 : HasTag(type, "body_armour", "twohand") ? 2 : 1;

    /// <summary>The client's own limit of an item (0x142910e60): the base's and "+1 to maximum Sockets" (Runic Shortsword), never more than
    /// the item's cells (0x1429109c0).</summary>
    public static int MaximumSockets(Item item, Poe2Items.ItemType type, Context c) => Poe2Items.IsBejewelled(type, item) ? 0 : SocketsClosed(item, type) ? item.Sockets.Count
        : Math.Min(MaximumSockets(type) + Poe2ItemProperties.Stats(item, type, c.Mods, c.Uniques ?? Poe2Uniques.Current)
            .Where(s => s.Id == "local_item_max_sockets_+").Sum(s => s.Value), type.Width * type.Height);

    /// <summary>Artificer's Orb: "Adds an Augment Socket to a Martial Weapon, wand, staff or Armour" (empty), up to
    /// <see cref="MaximumSockets"/>; not on corrupted items.</summary>
    public static Item? Artificer(Item item, Poe2Items.ItemType type, Context c)
    {
        bool fits = item.Components.Contains("Weapon") || item.Components.Contains("Armour") || HasTag(type, "wand", "staff");
        if (!fits || !item.Components.Contains("Sockets") || item.Corrupted || item.Sockets.Count >= MaximumSockets(item, type, c)) return null;
        return item with { Sockets = [.. item.Sockets, new ItemSocket(AugmentSocketColour)] };
    }

    /// <summary>Lesser / Greater / Perfect Jeweller's Orb: "Sets a Skill Gem to have 3 / 4 / 5 Support Gem Sockets"; "Can
    /// only apply to Skill Gems with fewer than" that many.</summary>
    public static Item? Jeweller(Item item, int sockets)
    {
        if (!item.Components.Contains("SkillGem") || !item.Components.Contains("Sockets") || item.Corrupted || item.Sockets.Count >= sockets) return null;
        return item with { Sockets = [.. item.Sockets, .. Enumerable.Repeat(new ItemSocket(Poe2Items.SupportSocketColour), sockets - item.Sockets.Count)] };
    }

    /// <summary>A rune, soul core or idol into the item's first empty augment socket, or in place of the augment in its only
    /// socket that can change ("Once socketed it cannot be retrieved but can be replaced by other Augment items", ClientStrings;
    /// not a socket-bound one). <see cref="Context.ClickedSocket"/> names the socket instead. With several filled sockets the request does not say which one is meant, so it is refused. The core must have a SoulCoreStats row for the item's class (its category's
    /// classes, or "Martial Weapon" / "Armour" / "All" by the item's components), and a unique item or jewellery only
    /// takes the cores that allow it, as does a corrupted or sanctified one. The socket holds the core as a nested item; the client reads its stats from its own
    /// SoulCoreStats.</summary>
    public static Item? Socket(Poe2CraftingData.SoulCore core, string coreId, Item item, Poe2Items.ItemType type, Context c)
    {
        if (coreId == MasterworkRune) return UpgradeAugment(item, type, c);
        if (item.Rarity == ItemRarity.Unique && !core.Unique || (item.Corrupted || item.Sanctified) && !core.Corrupted) return null;
        string? asClass = Poe2ItemProperties.AugmentClass(item, type, c.Mods, c.Uniques ?? Poe2Uniques.Current);
        if (!core.Stats.Any(s => Fits(s, item, type, asClass))) return null;
        // SocketErrorAldursLegacySourceBaseType (client 0x142b593f0).
        if (item.Rarity == ItemRarity.Unique && core.LegacyOf.Any(u => u.Base == type.Id && item.NameWords.Contains(u.Word))) return null;
        // "Only Soul Cores can be Socketed in this item" (0x14213eee5: the core's SoulCoreTypes row is 1).
        if (core.Type != "SoulCore" && Own(item, type, c, "local_can_only_socket_soul_cores") != 0) return null;
        if (core.Type != "Rune" && Own(item, type, c, "local_can_only_socket_runes") != 0) return null;   // 0x14213ef2d: row 0
        if (c.TypeOf?.Invoke(coreId) is not { } coreType) return null;
        if (LimitReached(core, coreType.Hash, item, c) || !AugmentAllowed(core, item, type, c)) return null;
        bool Bound(Item old) => c.Data.SoulCores.Any(k => k.Bound && c.TypeOf(k.Id)?.Hash == old.TypeHash);
        if (coreId == JewelSocketRune) return MakeJewelSocket(item, type, coreType, Bound, c);
        var filled = FillAugmentSocket(item, type, coreType, core.Jewellery, Bound, c.ClickedSocket);
        return filled is not null && Array.IndexOf(ConvertingRunes, coreId) is >= 0 and var element ? Convert(filled, element, type, c) : filled;
    }

    /// <summary>Cadigan's Epiphany.</summary>
    public const string JewelSocketRune = "Metadata/Items/SoulCores/RuneWarpingCreateJewelSocket";

    // Passion, Breath, Ire and Betrayal of Aldur, in the order of Poe2CraftingData.Conversions.
    static readonly string[] ConvertingRunes = [.. new[] { "Fire", "Cold", "Lightning", "Chaos" }.Select(e => "Metadata/Items/SoulCores/RuneConvert" + e)];

    // "Transforms all Fire and Lightning modifiers to equivalent Cold modifiers": every explicit one, not fractured, that the client's table has
    // an equivalent for (0x142b706d0 with 0x142b6ff60, build 27643583). Refused: an item that is not Magic or Rare, one without such a modifier
    // (ItemErrorRuneConvertNoModToConvert), a mirrored one. Two that become the same stay two: the client does not ask for
    // the family here, as it does for a Flux. Inferred: the new modifier's values are rolled anew, as a Flux's here.
    static Item? Convert(Item item, int element, Poe2Items.ItemType type, Context c)
    {
        if (item.Mirrored || item.Rarity is not (ItemRarity.Magic or ItemRarity.Rare)) return null;
        var fractured = item.FracturedIndexes();
        var mods = item.Mods.ToList();
        bool any = false;
        for (int i = 0; i < mods.Count; i++)
        {
            if (mods[i].Section != ModSection.Explicit || fractured.Contains(i)) continue;
            ushort hash = c.Data.Conversions.Where(r => !r.Resistance).Select(r => r.Mods)
                .FirstOrDefault(m => Enumerable.Range(0, 3).Any(e => e != element && m[e] == mods[i].Hash))?[element] ?? 0;
            if (hash == 0 || c.Mods.ByHash(hash) is not { } made) continue;
            mods[i] = Poe2ModTable.Rolled(made, c.Random) with { Flags = mods[i].Flags };
            any = true;
        }
        return any ? item with { Mods = mods, RequiredLevel = Poe2Currency.RequiredLevel(type.DropLevel, c.Mods, mods) } : null;
    }

    // "Destroys all Augment Sockets on the item to create a Jewel Socket" (0x142b70a60): not with a socket-bound augment in it, nor on an item
    // that cannot have two sockets. Inferred: the rune itself keeps one socket and the jewel socket is behind it. It is
    // socket-bound, the check asks for two sockets, and the client gives an item with the rune in a socket no more of them (0x142926160).
    static Item? MakeJewelSocket(Item item, Poe2Items.ItemType type, Poe2Items.ItemType rune, Func<Item, bool> bound, Context c)
    {
        if (item.Mirrored || !item.Identified || c.ClickedSocket is { } at && (uint)at >= (uint)item.Sockets.Count || item.Sockets.Count == 0
            || type.Width * type.Height < 2 || item.Sockets.Any(s => s.Unresolved is not null || s.Gem is { } old && bound(old))) return null;
        return item with { Sockets = [new ItemSocket(AugmentSocketColour, Poe2Items.Create(rune)), new ItemSocket(Poe2Items.JewelSocketColour)] };
    }

    // An item with a jewel socket of its own rune gets no more sockets (0x142926160, 0x142926260).
    static bool SocketsClosed(Item item, Poe2Items.ItemType type) => !Poe2Items.IsBejewelled(type) && item.Sockets.Any(s => s.Colour == Poe2Items.JewelSocketColour);

    /// <summary>The Masterwork Rune.</summary>
    public const string MasterworkRune = "Metadata/Items/SoulCores/RuneUpgrade";

    // A Masterwork Rune makes the next tier of the augment in the socket (0x142b6f900, build 27643583, from the click 0x1405164ea). Refused:
    // an empty socket (SocketErrorNoAugmentToUpgrade), an augment without a next tier (SocketErrorCannotUpgradeAugment), a next tier
    // above the character's level (SocketErrorAugmentUpgradeIsTooHighLevel). Ours: the next tier must be one the item takes.
    static Item? UpgradeAugment(Item item, Poe2Items.ItemType type, Context c)
    {
        var filled = Enumerable.Range(0, item.Sockets.Count).Where(i => item.Sockets[i].Gem is not null).ToList();
        int at = c.ClickedSocket ?? (filled.Count == 1 ? filled[0] : -1);
        if (!filled.Contains(at) || c.Data.SoulCores.FirstOrDefault(k => c.TypeOf?.Invoke(k.Id)?.Hash == item.Sockets[at].Gem!.TypeHash)?.Higher is not { } higher
            || c.Data.SoulCoreOf(higher) is not { } next || next.Level > c.CharacterLevel) return null;
        return Socket(next, higher, item, type, c with { ClickedSocket = at });
    }

    // The item's own stat, as its mods and its unique's give it.
    static int Own(Item item, Poe2Items.ItemType type, Context c, string stat) =>
        Poe2ItemProperties.Stats(item, type, c.Mods, c.Uniques ?? Poe2Uniques.Current).Where(s => s.Id == stat).Sum(s => s.Value);

    // The client's own refusals, build 27491293: an unidentified item (0x14290fa90), a socket-bound augment in the socket
    // (0x1429114f0, SocketErrorLockedSocket), the same augment again (0x1405142c7, SocketErrorCannotReplaceSoulCoreWithSameItem).
    static Item? FillAugmentSocket(Item item, Poe2Items.ItemType type, Poe2Items.ItemType coreType, bool jewellery, Func<Item, bool>? bound = null, int? at = null)
    {
        if (!item.Identified) return null;
        if (!item.Components.Contains("Mods") || !item.Components.Contains("Sockets") || Poe2Items.IsBejewelled(type, item)) return null;
        if (!jewellery && (HasTag(type, "ring", "amulet", "belt")
            || Poe2Equipment.KindOf(type) is Poe2Equipment.Kind.Ring or Poe2Equipment.Kind.Amulet or Poe2Equipment.Kind.Belt)) return null;
        var sockets = item.Sockets.ToList();
        int free = at ?? sockets.FindIndex(s => s.IsEmpty && s.Colour != Poe2Items.JewelSocketColour);
        if (at is not null)
        {
            if ((uint)free >= (uint)sockets.Count || sockets[free].Unresolved is not null || sockets[free].Colour == Poe2Items.JewelSocketColour) return null;
            if (sockets[free].Gem is { } old && (bound is null || bound(old) || old.TypeHash == coreType.Hash)) return null;
        }
        else if (free < 0)
        {
            if (bound is null) return null;                      // item-types.json does not say which are bound
            var filled = Enumerable.Range(0, sockets.Count).Where(i => sockets[i].Gem is { } old && sockets[i].Colour != Poe2Items.JewelSocketColour && !bound(old)).ToList();
            if (filled.Count != 1) return null;
            free = filled[0];
        }
        sockets[free] = sockets[free] with { Gem = Poe2Items.Create(coreType) };
        return item with { Sockets = sockets };
    }

    // The client's rule (0x142b5bd60): the category lists the class, or the class's ItemClassFlags have the category's group.
    // For every class with augment sockets those flags say the same as the component, but the fishing rod, which has none.
    // An item that counts as another piece (`asClass`) is that piece and no longer its own (0x14290f9b0 with 0x142911590).
    static bool Fits(Poe2CraftingData.SoulCoreStat stat, Item item, Poe2Items.ItemType type, string? asClass = null) =>
        asClass is not null ? stat.Classes.Contains(asClass) || stat.Category == "All" || stat.ItemGroup == Poe2CraftingData.SoulCoreStat.ArmourGroup :
        type.ClassName is { } name && stat.Classes.Contains(name) || stat.Category == "All" || stat.ItemGroup switch
        {
            Poe2CraftingData.SoulCoreStat.MartialGroup => item.Components.Contains("Weapon") && type.ClassName != "FishingRod",
            Poe2CraftingData.SoulCoreStat.ArmourGroup => item.Components.Contains("Armour"),
            _ => false,
        };

    // ---- Essences -----------------------------------------------------------------------------------------------------

    /// <summary>An essence. Lesser, normal and Greater ones: "Upgrades a Magic item to a Rare item, adding a guaranteed
    /// modifier" (the magic mods stay). Perfect and Corrupted ones (and the alloys): "Removes a random modifier and
    /// augments a Rare item with a new guaranteed modifier"; Omens of Sinistral / Dextral Crystallisation: only a prefix /
    /// suffix is removed. The mod is EssenceMods' for the item's class, or one of its OutcomeMods rows (<see
    /// cref="EssenceOutcome"/>). Refused when the class has none, the mod is not in the mod table (an essence-only mod needs I1's
    /// table), it cannot fit (its kind full, a family on the item), the item has a crafted modifier already, or the row is a
    /// special effect nothing here does (<see cref="Poe2CraftingData.EssenceMod.Special"/>, <see cref="SpecialDone"/>). The
    /// Essence of the Breach's modifier is fractured.</summary>
    public static Outcome? Essence(Poe2CraftingData.Essence essence, Item item, Poe2Items.ItemType type, Context c)
    {
        if (!item.Components.Contains("Mods") || item.Corrupted || !item.Identified || type.ClassName is not { } klass) return null;
        if (essence.Mods.FirstOrDefault(m => m.Classes.Contains(klass)) is not { } row) return null;
        // A special effect may name a mod too (the notable's holds a passive nobody picked): it is no guaranteed modifier.
        if (row.Special && !SpecialDone(row, c)) return null;
        if (Rules && CraftedFull(item, c)) return null;
        var tags = Poe2ModTable.TagsOf(item, type);
        var have = Explicits(item);
        var (only, omens) = essence.Removes ? OnlyKind(c, OmenSinistralCrystallisation, OmenDextralCrystallisation) : (null, []);
        List<int> RemovableFor(Poe2ModTable.Mod joins) =>
            [.. Removable(item, have, c, only).Where(i => FitsBeside(item, type, c, [.. have.Where((_, k) => k != i)], joins))];
        // Of several outcomes only those that fit take part (ours: no source says what the orb does with one that does not).
        bool Fits(Poe2ModTable.Mod joins) => essence.Removes ? RemovableFor(joins).Count > 0 : FitsBeside(item, type, c, have, joins);
        var mod = row.Mod is { } id ? ById(c.Mods, id) : EssenceOutcome(row, tags, c, Fits);
        if (mod is null || mod.Kind is not (Poe2ModTable.Prefix or Poe2ModTable.Suffix)) return null;
        // The Essence of the Abyss on a desecrated item: "Item already has a revealed modifier" (client 0x14214e3e0), and the
        // same for an unrevealed one (web:poe2wiki.net/wiki/Desecrated_modifier).
        if (Rules && mod.Id is AbyssMarkPrefix or AbyssMarkSuffix && have.Any(m => IsDesecrated(c.Mods, m))) return null;
        if (!essence.Removes)
        {
            if (item.Rarity != ItemRarity.Magic || !FitsBeside(item, type, c, have, mod)) return null;
            return Changed(WithCrafted(item, type, c, have, mod, essence.Fractures, newName: true));
        }
        if (item.Rarity != ItemRarity.Rare) return null;
        var removable = RemovableFor(mod);
        if (removable.Count == 0) return null;
        have.RemoveAt(removable[c.Random.Next(removable.Count)]);
        return Changed(WithCrafted(item, type, c, have, mod, essence.Fractures), [.. omens]);
    }

    /// <summary>An EssenceMods row's outcome (the row names no single mod): by its OutcomeModWeights when it has them
    /// (Perfect Essence of the Infinite 50 / 50 / 50, Essence of the Abyss 50 / 50), else among the outcomes the base can
    /// roll (a spawn weight for its tags: Essence of Enhancement's armour row on a strength armour, the Essence of the
    /// Infinite's three attributes on an amulet) by those spawn weights (ours: the client gives no other weight), else
    /// any outcome that fits, each as likely.</summary>
    static Poe2ModTable.Mod? EssenceOutcome(Poe2CraftingData.EssenceMod row, IReadOnlyCollection<string> tags, Context c, Func<Poe2ModTable.Mod, bool> fits)
    {
        var known = row.Outcomes.Select((o, i) => (Mod: ById(c.Mods, o), i)).Where(p => p.Mod is not null && fits(p.Mod)).ToList();
        List<(Poe2ModTable.Mod Mod, int Weight)> pool = row.Weights is { Count: > 0 } w
            ? [.. known.Select(p => (p.Mod!, p.i < w.Count ? w[p.i] : 0)).Where(p => p.Item2 > 0)]
            : [.. known.Select(p => (p.Mod!, Poe2ModTable.Weight(p.Mod!, tags))).Where(p => p.Item2 > 0)];
        return Poe2ModTable.Pick(pool, c.Random) ?? (known.Count == 0 ? null : known[known.Count == 1 ? 0 : c.Random.Next(known.Count)].Mod);
    }

    // The special rows the server does: the Mark of the Abyssal Lord (Rules; the Well of Souls turns it into a desecrated modifier) and
    // the notable passive while the data has the passives it is drawn from (WithCrafted).
    static bool SpecialDone(Poe2CraftingData.EssenceMod row, Context c) => Rules
        && (row.Mod is { } id ? c.Data.Instilling is { } instilling && ById(c.Mods, id)?.Hash == instilling.EssenceMod
            : row.Outcomes.Count > 0 && row.Outcomes.All(o => o is AbyssMarkPrefix or AbyssMarkSuffix));

    // Whether a mod can join these explicits on a rare item: its kind open, no family or the same row on it.
    static bool FitsBeside(Item item, Poe2Items.ItemType type, Context c, IReadOnlyList<ItemMod> have, Poe2ModTable.Mod mod)
    {
        var (maxPrefixes, maxSuffixes) = LimitsWith(have, item, type, c, ItemRarity.Rare);
        int kinds = have.Count(m => c.Mods.KindOf(m) == mod.Kind);
        if (kinds >= (mod.Kind == Poe2ModTable.Prefix ? maxPrefixes : maxSuffixes)) return false;
        var rows = have.Select(m => c.Mods.ByHash(m.Hash)).OfType<Poe2ModTable.Mod>().ToList();
        return !rows.Any(r => r.Hash == mod.Hash || r.Families.Any(mod.Families.Contains));
    }

    static readonly ConditionalWeakTable<Poe2ModTable, Dictionary<string, Poe2ModTable.Mod>> _byId = new();

    static Poe2ModTable.Mod? ById(Poe2ModTable mods, string id) =>
        _byId.GetValue(mods, t => t.Mods.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First())).GetValueOrDefault(id);

    // ---- Shared helpers -----------------------------------------------------------------------------------------------

    static bool IsEquipment(Poe2Items.ItemType type) =>
        type.Components.Contains("Mods") && !type.Components.Contains("SkillGem") && !type.Components.Contains("Flask");

    static bool HasTag(Poe2Items.ItemType type, params string[] tags) => type.Tags is { } t && tags.Any(t.Contains);

    // The affix limits of the item with these explicits: one of them may move them.
    static (int Prefixes, int Suffixes) LimitsWith(IReadOnlyList<ItemMod> have, Item item, Poe2Items.ItemType type, Context c, ItemRarity rarity) =>
        Poe2Currency.AffixLimits(item with { Mods = [.. item.Mods.Where(m => m.Section != ModSection.Explicit), .. have] }, type, rarity, c.Mods);

    // A guaranteed modifier joins the explicits as a crafted one; a fractured one goes to the front, where the fractured are.
    static Item WithCrafted(Item item, Poe2Items.ItemType type, Context c, IReadOnlyList<ItemMod> have, Poe2ModTable.Mod mod, bool fractured, bool newName = false)
    {
        var rolled = Poe2ModTable.Rolled(mod, c.Random) with { Flags = ItemMod.CraftedFlag };
        // Essence of Delirium, "Allocates a random Notable Passive Skill": among those Instilling can give (inferred: the game data's
        // only list of skills an item allocates; no table names the essence's own).
        if (c.Data.Instilling is { } instilling && mod.Hash == instilling.EssenceMod)
            rolled = rolled with { Values = [instilling.Recipes.Values.Distinct().Order().ToList() is var pool ? pool[c.Random.Next(pool.Count)] : 0] };
        return fractured
            ? Finish(item, type, c, ItemRarity.Rare, [rolled, .. have], newName) with { FracturedCount = (byte)(item.FracturedCount + 1) }
            : Finish(item, type, c, ItemRarity.Rare, [.. have, rolled], newName);
    }

    /// <summary>The stat of an augment (Astrid's Creativity) that lets its item hold one more crafted modifier.</summary>
    public const string MoreCrafted = "local_can_have_additional_crafted_mods";

    // "An item can only have one Crafted Modifier" (KeywordPopups). The 1.0 client refuses a further essence or distilled
    // emotion (0x1422e79d0, called by both their use checks) instead of replacing the first.
    static bool CraftedFull(Item item, Context c)
    {
        int limit = 1;
        foreach (var core in c.Data.SoulCores)
            if (core.Stats.SelectMany(s => s.Stats).FirstOrDefault(s => s.Id == MoreCrafted) is { Value: > 0 } more && c.TypeOf?.Invoke(core.Id) is { } type)
                limit += more.Value * item.Sockets.Count(s => s.Gem?.TypeHash == type.Hash);
        return Explicits(item).Count(m => m.Crafted) >= limit;
    }

    static List<ItemMod> Explicits(Item item) => [.. item.Mods.Where(m => m.Section == ModSection.Explicit)];

    // The indexes in `have` of the mods a currency may remove: not fractured (the first FracturedCount), of the kind.
    static List<int> Removable(Item item, IReadOnlyList<ItemMod> have, Context c, string? onlyKind) =>
        [.. Enumerable.Range(0, have.Count).Where(i => i >= item.FracturedCount && (onlyKind is null || c.Mods.KindOf(have[i]) == onlyKind))];

    // The Sinistral (prefix) / Dextral (suffix) omen pair: the kind and the omen used.
    static (string? Kind, List<string> Omens) OnlyKind(Context c, string sinistral, string dextral) =>
        c.Has(sinistral) ? (Poe2ModTable.Prefix, [sinistral]) : c.Has(dextral) ? (Poe2ModTable.Suffix, [dextral]) : (null, []);

    // Homogenising omens: "a Modifier of the same type as an existing Modifier on the Item": one that shares a tag
    // (Mods.ImplicitTags) with one of them, any tag; without such a modifier the use fails
    // (web:poe2wiki.net/wiki/Omen_of_Homogenising_Exaltation).
    static Func<Poe2ModTable.Mod, bool>? Homogenising(Context c, string omen, IReadOnlyList<ItemMod> have, List<string> omens)
    {
        if (!c.Has(omen)) return null;
        omens.Add(omen);
        var tags = have.SelectMany(m => c.Mods.ByHash(m.Hash)?.ModTags ?? []).ToHashSet();
        return m => m.ModTags?.Any(tags.Contains) == true;
    }

    /// <summary>One more explicit of a kind open under the rarity's limits (<paramref name="onlyKind"/> forces one), at
    /// least <paramref name="minimum"/> mod level, or null.</summary>
    static ItemMod? RollOpen(Item item, Poe2Items.ItemType type, Context c, ItemRarity rarity, IReadOnlyList<ItemMod> have, int minimum,
        string? onlyKind = null, Func<Poe2ModTable.Mod, bool>? filter = null, Func<Poe2ModTable.Mod, double>? favour = null)
    {
        var (maxPrefixes, maxSuffixes) = LimitsWith(have, item, type, c, rarity);
        int prefixes = have.Count(m => c.Mods.KindOf(m) == Poe2ModTable.Prefix), suffixes = have.Count(m => c.Mods.KindOf(m) == Poe2ModTable.Suffix);
        bool prefix = prefixes < maxPrefixes && onlyKind != Poe2ModTable.Suffix, suffix = suffixes < maxSuffixes && onlyKind != Poe2ModTable.Prefix;
        string? kind = (prefix, suffix) switch { (true, true) => null, (true, false) => Poe2ModTable.Prefix, (false, true) => Poe2ModTable.Suffix, _ => "" };
        return kind == "" ? null : RollOne(item, type, c, kind, have, minimum, filter, favour: favour);
    }

    /// <summary>One mod by weight among the table's candidates (<see cref="Poe2ModTable.Candidates"/>: tags, item level,
    /// families) of the kind that pass <paramref name="filter"/>, at least <paramref name="minimum"/> mod level; null when
    /// none. A modifier whose best tier for the item is below the minimum keeps that tier in the pool: "at least one tier of
    /// each mod will always be eligible" (web:poe2wiki.net/wiki/Ancient_Jawbone, the same column of the Ancient bones and the
    /// Greater / Perfect orbs). <paramref name="favour"/> multiplies weights.</summary>
    static ItemMod? RollOne(Item item, Poe2Items.ItemType type, Context c, string? kind, IReadOnlyList<ItemMod> have, int minimum,
        Func<Poe2ModTable.Mod, bool>? filter = null, bool affixOnly = true, Func<Poe2ModTable.Mod, double>? favour = null)
    {
        var all = c.Mods.Candidates(Poe2ModTable.TagsOf(item, type), item.ItemLevel, kind, have)
            .Where(p => (!affixOnly || p.Mod.Kind is Poe2ModTable.Prefix or Poe2ModTable.Suffix) && (filter?.Invoke(p.Mod) ?? true)).ToList();
        var pool = minimum <= 0 ? all : AtLeast(all, minimum);
        double Weight((Poe2ModTable.Mod Mod, int Weight) p) => p.Weight * (favour?.Invoke(p.Mod) ?? 1);
        double total = pool.Sum(Weight);
        if (total <= 0) return null;
        double pick = c.Random.NextDouble() * total;
        foreach (var p in pool)
        {
            if (pick < Weight(p)) return Poe2ModTable.Rolled(p.Mod, c.Random);
            pick -= Weight(p);
        }
        return Poe2ModTable.Rolled(pool.Last(p => Weight(p) > 0).Mod, c.Random);
    }

    // The mods of the level and above, "except if a specific Modifier type would be excluded entirely from being able to roll"
    // (KeywordPopups BetterCurrencyMinimumLevel). Which tier such a type (ModType) keeps is not said: its best one here, all of
    // them on a tie, as at the Well of Souls (Reveal). The weights stay as they are.
    static List<(Poe2ModTable.Mod Mod, int Weight)> AtLeast(List<(Poe2ModTable.Mod Mod, int Weight)> all, int minimum)
    {
        var best = all.GroupBy(p => (p.Mod.Kind, p.Mod.Type)).ToDictionary(g => g.Key, g => g.Max(p => p.Mod.Level));
        return [.. all.Where(p => p.Mod.Level >= Math.Min(minimum, best[(p.Mod.Kind, p.Mod.Type)]))];
    }

    // The item with these explicits (after its other mods), the rarity, identified, the level requirement from the base
    // and the mods (wave 39's rule), and a rare's name: kept, or new when asked or missing.
    static Item Finish(Item item, Poe2Items.ItemType type, Context c, ItemRarity rarity, IReadOnlyList<ItemMod> explicits, bool newName = false)
    {
        IReadOnlyList<ItemMod> mods = [.. item.Mods.Where(m => m.Section != ModSection.Explicit), .. explicits];
        var name = rarity != ItemRarity.Rare ? [] : newName || item.NameWords.Count == 0 ? c.Mods.RareName(Poe2Currency.Tags(type), c.Random) : item.NameWords;
        return item with
        {
            Rarity = rarity, Identified = true, Mods = mods, NameWords = name,
            RequiredLevel = Poe2Currency.RequiredLevel(type.DropLevel, c.Mods, mods),
        };
    }
}
