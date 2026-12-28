using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The rules of 1.0's two reforging benches (Agents/docs/poe2-crafting-systems.md): the Forgemaster's Bench's three to
/// one (ThreeToOneRecipes and the client's own check 0x14212e530) and the Conquerors league's Reforging Bench with its
/// Forgemarks, Bloodmarks and Upgrading Forgemarks (ConquerorsCurrencyTypes, checks 0x142b64530, 0x142b64880 and
/// 0x142b64a70, KeywordPopups Forgemark, Bloodmark, UpgradingForgemark).
/// </summary>
public static partial class Poe2Crafting
{
    /// <summary>The three to one bench takes three items (0x14212e530).</summary>
    public const int ThreeToOneItems = 3;

    /// <summary>The widest item a slot of the bench holds: its 6 cells are three slots.</summary>
    public const int ThreeToOneSlotWidth = 2;

    // The recipes the client has in code: one of each gives the last (0x14212e530).
    static readonly (string A, string B, string C, string Output)[] ThreeDifferent =
    [
        ("Metadata/Items/Amulets/FourAmulet3", "Metadata/Items/Amulets/FourAmulet4", "Metadata/Items/Amulets/FourAmulet5", "Metadata/Items/Amulets/FourAmulet11"),
        ("Metadata/Items/Jewels/JewelStr", "Metadata/Items/Jewels/JewelDex", "Metadata/Items/Jewels/JewelInt", "Metadata/Items/Jewels/JewelDiamond"),
        ("Metadata/Items/Jewels/JewelRadiusStr", "Metadata/Items/Jewels/JewelRadiusDex", "Metadata/Items/Jewels/JewelRadiusInt", "Metadata/Items/Jewels/JewelRadiusDiamond"),
    ];

    // The kinds whose recipe names no output ("a random Greater Essence", web:poe2wiki.net/wiki/Reforging_Bench): the
    // inputs of the same kind, by the Ids' common start.
    static readonly string[] RandomKinds =
    [
        C + "CurrencyGreaterEssence", C + "CurrencyPerfectEssence", "Metadata/Items/SoulCores/SoulCore",
        C + "CurrencyJewelleryQuality", C + "CurrencyJewelQuality", "Metadata/Items/Brequel/Fruit",
    ];

    const string CanBeInstilled = "local_item_can_be_instilled";

    /// <summary>Whether the Instilling window takes the item (0x142b600b0: an amulet, the uniques of BlightCraftingUniques, or
    /// local_item_can_be_instilled, its own or a socketed Raven-Touched Shard's: the client asks the item's whole stat set) and may change it (0x14212a8a0: not corrupted without
    /// local_item_allow_modification_while_corrupted, not mirrored, not sanctified).</summary>
    public static bool CanInstil(Item item, Poe2Items.ItemType type, Context c)
    {
        if (c.Data.Instilling is not { } table || !item.Components.Contains("Mods") || item.Mirrored || item.Sanctified) return false;
        var stats = Poe2ItemProperties.Stats(item, type, c.Mods, c.Uniques).ToList();
        if (item.Corrupted && !stats.Any(s => s is { Id: "local_item_allow_modification_while_corrupted", Value: not 0 })) return false;
        return type.ClassName == "Amulet" || item.Rarity == ItemRarity.Unique && item.NameWords.Any(table.Uniques.Contains)
            || stats.Any(s => s is { Id: CanBeInstilled, Value: not 0 }) || item.Sockets.Any(s => s.Gem is { } g
                && c.TypeByHash?.Invoke(g.TypeHash) is { } augment && c.Data.SoulCoreOf(augment.Id) is { } core
                && core.Stats.Any(k => Fits(k, item, type) && k.Stats.Any(v => v is { Id: CanBeInstilled, Value: not 0 })));
    }

    /// <summary>The item with the passive skill of three Distilled Emotions in their order, as an enchantment; null without a
    /// recipe. It takes the place of an instilled one, unless the item can have more
    /// (local_item_can_have_x_additional_enchantments: then the last goes when all places are taken, ours).</summary>
    public static Item? Instil(Item item, Poe2Items.ItemType type, IReadOnlyList<string> emotions, Context c)
    {
        if (!CanInstil(item, type, c) || c.Data.Instilling is not { } table || emotions.Count != 3) return null;
        int Of(int i) => table.Emotions.ToList().FindIndex(e => string.Equals(e, emotions[i], StringComparison.OrdinalIgnoreCase));
        if (!table.Recipes.TryGetValue((Of(0), Of(1), Of(2)), out ushort passive)) return null;
        int places = Math.Min(table.Mods.Count, 1 + Poe2ItemProperties.Stats(item, type, c.Mods, c.Uniques)
            .Where(s => s.Id == "local_item_can_have_x_additional_enchantments").Sum(s => s.Value));
        var free = table.Mods.Take(places).Where(h => !item.Mods.Any(m => m.Section == ModSection.Enchant && m.Hash == h)).ToList();
        ushort hash = free.Count > 0 ? free[0] : table.Mods[places - 1];
        return item with { Mods = [.. item.Mods.Where(m => m.Section != ModSection.Enchant || m.Hash != hash), new(ModSection.Enchant, hash, [passive])] };
    }

    /// <summary>The most maps a Precursor Tablet made of three holds (web:poe2wiki.net/wiki/Reforging_Bench: "number of uses
    /// is the sum of the input, max 10").</summary>
    public const int MaximumTabletUses = 10;

    const string TabletClass = "TowerAugmentation", WaystoneClass = "Map";

    /// <summary>
    /// What the Forgemaster's Bench makes of the items in its slots, or null when the client would not offer it. Three
    /// items: of one type with a recipe (runes, essences, liquid emotions, waystones ... a stack counts by its size), the
    /// three amulets or jewels of <see cref="ThreeDifferent"/>, or three pieces of one base. Identified, not corrupted or
    /// mirrored; equipment not normal, all of one rarity (waystones of any); uniques of one name. The result has the
    /// rarity, the base and the lowest item level; its modifiers are rolled anew and it has neither quality nor sockets
    /// (web:poe2wiki.net/wiki/Reforging_Bench). Ours: it comes identified; a waystone's rarity is the lowest of the three;
    /// where the recipe names no output each item of the kind is as likely (the weights are the server's).
    /// </summary>
    public static Item? ThreeToOne(IReadOnlyList<(Item Item, Poe2Items.ItemType Type)> inputs, Context c, Func<string, Poe2Items.ItemType?> typeOf,
        Func<Item, Random, int, Item?>? sameUnique = null)
    {
        if (inputs.Count is 0 or > ThreeToOneItems || inputs.Sum(i => (int)i.Item.StackSize) < ThreeToOneItems) return null;
        if (inputs.Any(i => !i.Item.Identified || i.Item.Corrupted || i.Item.Mirrored || i.Type.Width > ThreeToOneSlotWidth)) return null;
        var type = inputs[0].Type;
        bool same = inputs.All(i => i.Item.TypeHash == type.Hash), mods = type.Components.Contains("Mods"), waystone = type.ClassName == WaystoneClass;
        if (mods && !waystone && (inputs.Any(i => i.Item.Rarity == ItemRarity.Normal) || inputs.Any(i => i.Item.Rarity != inputs[0].Item.Rarity))) return null;
        Poe2Items.ItemType? output;
        if (same && c.Data.ThreeToOne.TryGetValue(type.Id, out string? recipe))
            output = recipe is not null ? typeOf(recipe) : RandomOfKind(type.Id, c, typeOf);
        else if (same) output = mods ? type : null;
        else
        {
            var ids = inputs.Select(i => i.Type.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            output = ThreeDifferent.FirstOrDefault(r => ids.Count == 3 && ids.Contains(r.A) && ids.Contains(r.B) && ids.Contains(r.C)).Output is { } id ? typeOf(id) : null;
        }
        if (output is null) return null;
        if (!mods) return Poe2Items.Create(output, 1, c.Random);
        int level = inputs.Min(i => i.Item.ItemLevel);
        var rarity = inputs.Min(i => i.Item.Rarity);
        if (rarity == ItemRarity.Unique)
            // One base too (ours): Grand Spectrum is on three gems, and none of its kinds on the Diamond that three different ones give.
            return same && inputs.All(i => i.Item.NameWords.SequenceEqual(inputs[0].Item.NameWords)) ? sameUnique?.Invoke(inputs[0].Item, c.Random, level) : null;
        var made = Poe2Items.Create(output, 1, c.Random) with { ItemLevel = (byte)level, RequiredLevel = output.DropLevel };
        if (output.ClassName == TabletClass) made = WithUses(made, inputs.Sum(i => Uses(i.Item)));
        if (rarity == ItemRarity.Normal) return made;
        var rolled = Poe2Currency.RollDropRarity(made, output, c.Mods, c.Random, 0, rarity, rarity);
        return rolled.Rarity == rarity ? rolled with { Identified = true } : null;
    }

    // A tablet's maps left are its implicit's one value (tower_add_..._to_X_maps).
    static int Uses(Item tablet) => tablet.Mods.FirstOrDefault(m => m.Section == ModSection.Implicit)?.Values.FirstOrDefault() ?? 0;

    static Item WithUses(Item tablet, int uses, int maximum = MaximumTabletUses) => tablet with
    {
        Mods = [.. tablet.Mods.Select(m => m.Section == ModSection.Implicit && m.Values.Count > 0 ? m with { Values = [Math.Min(uses, maximum), .. m.Values.Skip(1)] } : m)],
    };

    static Poe2Items.ItemType? RandomOfKind(string id, Context c, Func<string, Poe2Items.ItemType?> typeOf)
    {
        if (RandomKinds.FirstOrDefault(k => id.StartsWith(k, StringComparison.OrdinalIgnoreCase)) is not { } kind) return null;
        var all = c.Data.ThreeToOne.Where(r => r.Value is null && r.Key.StartsWith(kind, StringComparison.OrdinalIgnoreCase))
            .Select(r => typeOf(r.Key)).OfType<Poe2Items.ItemType>().OrderBy(t => t.Id, StringComparer.Ordinal).ToList();
        return all.Count == 0 ? null : all[c.Random.Next(all.Count)];
    }

    // ---- Forgemarks ---------------------------------------------------------------------------------------------------

    /// <summary>The modifiers a Forgemark is on an item until it is reforged (Mods Domain 29), in mods.json "source".</summary>
    public const string ReforgedPool = "reforged", BloodforgedPool = "conqueror";

    /// <summary>The placeholders' stats: reforged_currency_hash (the currency's number), its twin for the text, and
    /// reforged_from_mod_database_hash (ours: the marked modifier's HASH16; the client's reader is not found).</summary>
    public const int ReforgedCurrencyStat = 0, ReforgedDisplayStat = 1, ReforgedFromStat = 2;

    public static bool IsForgemark(Poe2ModTable mods, ItemMod mod) => mods.ByHash(mod.Hash)?.Source == ReforgedPool;

    static Poe2CraftingData.Forgemark? MarkOf(ItemMod mod, Context c) =>
        c.Data.Forgemarks.Values.FirstOrDefault(f => mod.Values.Count > ReforgedCurrencyStat && f.Hash == mod.Values[ReforgedCurrencyStat]);

    /// <summary>
    /// A Forgemark, Bloodmark or Upgrading Forgemark in place of the explicit modifier the player chose (its index among
    /// the explicits). The client's checks, in its order: a class the currency marks, identified, not mirrored, corrupted or
    /// sanctified, magic or rare, no fractured modifier, an item level from the minimum modifier level to the maximum item
    /// level, one Bloodmark only (0x142b64530); not a Forgemark already, a prefix or suffix, a suffix for a Bloodmark, a tier
    /// left above for an Upgrading Forgemark (0x142b64880). Null when one of them refuses.
    /// </summary>
    public static Item? Forgemark(Poe2CraftingData.Forgemark mark, Item item, Poe2Items.ItemType type, int index, Context c)
    {
        if (type.ClassName is not { } klass || !mark.Classes.Contains(klass) || !item.Identified || item.Mirrored || item.Corrupted || item.Sanctified) return null;
        if (item.Rarity is not (ItemRarity.Magic or ItemRarity.Rare) || item.FracturedCount > 0) return null;
        if (item.ItemLevel < mark.MinimumModLevel || mark.MaximumItemLevel > 0 && item.ItemLevel > mark.MaximumItemLevel) return null;
        var have = Explicits(item);
        if (mark.Bloodmark && have.Any(m => IsForgemark(c.Mods, m) && MarkOf(m, c) is { Bloodmark: true })) return null;
        if (index < 0 || index >= have.Count || c.Mods.ByHash(have[index].Hash) is not { IsAffix: true } marked || marked.Source == ReforgedPool) return null;
        if (mark.SuffixOnly && marked.Kind != Poe2ModTable.Suffix) return null;
        if (mark.Upgrades && NextTier(marked, item, type, c) is null) return null;
        // Ours: the client lets a Bloodmark on classes its bloodline has no modifier for (Komaki's on a claw, an axe, a flail, a
        // sceptre), which no reforging could ever turn into anything. Refused before the currency is spent.
        if (mark.Tag is { } tag && !c.Mods.Candidates(Poe2ModTable.TagsOf(item, type), item.ItemLevel, marked.Kind,
                [.. item.Mods.Where(m => m.Section != ModSection.Explicit), .. have.Where((_, i) => i != index)], BloodforgedOf(tag)).Any()) return null;
        // One placeholder row per mark of a kind, so that each keeps its own line.
        string start = marked.Kind == Poe2ModTable.Prefix ? "ReforgedPrefix" : "ReforgedSuffix";
        if (Enumerable.Range(1, 7).Select(n => c.Mods.ById(start + n)).FirstOrDefault(r => r is not null && have.All(m => m.Hash != r.Hash)) is not { } row) return null;
        have[index] = new ItemMod(ModSection.Explicit, row.Hash, [mark.Hash, mark.Hash, marked.Hash]);
        return Finish(item, type, c, item.Rarity, have);
    }

    /// <summary>
    /// The Reforging Bench: "transforming them into new Fractured Modifiers from the pool of Modifiers that could normally
    /// appear on the item" (KeywordPopups Forgemark): every Forgemark becomes a modifier of its kind, at the currency's
    /// minimum modifier level or above; a Bloodmark one of its bloodline's Bloodforged ones; an Upgrading Forgemark the
    /// marked modifier one tier up, whatever the item level (the client's tier search 0x142b4cdf0 has no level test). They are
    /// all fractured then. Null for an unidentified, mirrored, corrupted or sanctified item, one without a Forgemark
    /// (0x142b64a70), or when a mark has nothing to become. The other modifiers stay as they are.
    /// </summary>
    public static Item? Reforge(Item item, Poe2Items.ItemType type, Context c)
    {
        if (!item.Identified || item.Mirrored || item.Corrupted || item.Sanctified) return null;
        var have = Explicits(item);
        var marks = have.Where(m => IsForgemark(c.Mods, m)).ToList();
        if (marks.Count == 0) return null;
        var kept = have.Where(m => !IsForgemark(c.Mods, m)).ToList();
        var forged = new List<ItemMod>();
        // The upgrades first: what they become is fixed, so the rolls after them leave its family out.
        foreach (var placeholder in marks.OrderByDescending(m => MarkOf(m, c)?.Upgrades == true))
        {
            if (MarkOf(placeholder, c) is not { } mark || c.Mods.ByHash(placeholder.Hash) is not { } row) return null;
            IReadOnlyList<ItemMod> beside = [.. item.Mods.Where(m => m.Section != ModSection.Explicit), .. kept, .. forged];
            ItemMod? made = mark.Upgrades
                ? c.Mods.ByHash((ushort)placeholder.Values[ReforgedFromStat]) is { } from && NextTier(from, item, type, c) is { } better ? Poe2ModTable.Rolled(better, c.Random) : null
                : mark.Tag is { } tag
                ? c.Mods.Roll(Poe2ModTable.TagsOf(item, type), item.ItemLevel, row.Kind, beside, c.Random, BloodforgedOf(tag))
                : Poe2ModTable.Pick(AtLeast([.. c.Mods.Candidates(Poe2ModTable.TagsOf(item, type), item.ItemLevel, row.Kind, beside)], mark.MinimumModLevel), c.Random) is { } picked
                    ? Poe2ModTable.Rolled(picked, c.Random) : null;
            if (made is null) return null;
            forged.Add(made);
        }
        return Finish(item, type, c, item.Rarity, [.. forged, .. kept]) with { FracturedCount = (byte)forged.Count };
    }

    // A bloodline's Bloodforged modifiers.
    static Poe2ModTable.ModRollOptions BloodforgedOf(string tag) => new(BloodforgedPool, RequiredModTag: tag, Domain: Poe2ModTable.ConquerorDomain);

    /// <summary>The tier above a modifier for an item of the type (0x142b4cdf0: the same ModType, kind and domain, with a
    /// spawn weight for the item's tags), or null at the highest one.</summary>
    static Poe2ModTable.Mod? NextTier(Poe2ModTable.Mod mod, Item item, Poe2Items.ItemType type, Context c)
    {
        var ladder = c.Mods.Ladder(mod, Poe2ModTable.TagsOf(item, type));
        for (int i = 1; i < ladder.Count; i++)
            if (ladder[i].Hash == mod.Hash) return ladder[i - 1];
        return null;
    }

    // ---- The Verisium Anvil (build 27491293, static; Agents/docs/poe2-crafting-systems.md) ----------------------------

    /// <summary>The anvil's recipe for an item (0x14212d920): by its base and, of an identified unique, its name; null for the 18
    /// items with several rows, whose result the client does not show and whose odds are not in its data.</summary>
    public static Poe2CraftingData.Runeforging? RuneforgingOf(Item item, Poe2Items.ItemType type, Context c)
    {
        uint unique = item.Rarity != ItemRarity.Unique ? 0 : item.Identified && item.NameWords is [var word, ..] ? word : uint.MaxValue;
        var rows = c.Data.Runeforgings.Where(r => r.Unique == unique && string.Equals(r.Base, type.Id, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>Why the client does not forge the item (0x14212d0c0, in its order), or null: corrupted, sanctified, mirrored, supports in
    /// its sockets, a recipe not learned (<paramref name="leagueBits"/>: the flags' ids − 1).</summary>
    public static string? ForgingRefusal(Item item, Poe2CraftingData.Runeforging recipe, IReadOnlyCollection<int> leagueBits) =>
        item.Sanctified ? "Item is Sanctified" : item.Corrupted ? IsCorrupted : item.Mirrored ? "ItemErrorItemMirrored"
        : HoldsSupports(item) ? SocketsNotEmpty : recipe.Flags.Any(f => !leagueBits.Contains(f - 1)) ? "ItemErrorQuestState" : null;

    /// <summary>The forged item (0x142b95a60): the new base with everything of the old item (level, rarity, name, explicits, sockets with
    /// what is in them, quality). The implicits by the recipe's kind: 0 the new base's, 1 the item's, 2 both, 3 the item's and those of the
    /// new base it does not have. Null for a recipe that makes another unique (Starlit Ores): not served.</summary>
    public static Item? Runeforge(Item item, Poe2CraftingData.Runeforging recipe, Context c)
    {
        if (recipe.NewUnique != 0 || c.TypeOf?.Invoke(recipe.NewBase) is not { } type) return null;
        var old = item.Mods.Where(m => m.Section == ModSection.Implicit).ToList();
        var its = Poe2Items.Create(type, random: c.Random).Mods.Where(m => m.Section == ModSection.Implicit);
        IEnumerable<ItemMod> implicits = recipe.Kind switch
        {
            0 => its, 1 => old, 2 => old.Concat(its),
            _ => old.Concat(its.Where(m => old.All(o => o.Hash != m.Hash))),
        };
        return item with
        {
            TypeHash = type.Hash, Components = type.Components, VisualIdentity = type.VisualIdentity,
            Mods = [.. implicits, .. item.Mods.Where(m => m.Section != ModSection.Implicit)],
            // A new base that "Has 3 Sockets" has them (ours: the old ones stay with what is in them, the missing ones are added empty).
            Sockets = recipe.Kind == 1 ? item.Sockets : [.. item.Sockets, .. Poe2Items.AugmentSockets(Poe2Items.OwnSockets(type) - item.Sockets.Count)],
        };
    }
}
