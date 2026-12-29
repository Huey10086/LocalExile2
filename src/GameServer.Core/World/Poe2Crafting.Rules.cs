using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The crafting rules of Agents/docs/poe2-items-crafting.md (2026-12-05, behind <see cref="Poe2Crafting.Rules"/>): the
/// Vaal Orb's outcomes per item kind, desecration with the Abyss bones and the reveal at the Well of Souls, the fluxes and
/// the distilled emotions. The client's data gives the targets and pools (CurrencyItems texts, AbyssBenchTicketTypes,
/// LiquidEmotionOutcomes, the Mods domains); the odds and outcome lists the client cannot hold come from poe2wiki.net and
/// are labelled "web:" where they are used.
/// </summary>
public static partial class Poe2Crafting
{
    const string Abyss = "Metadata/Items/Currency/AbyssalBenchTicket";

    /// <summary>The fluxes (CurrencyItems convert_elemental_resists_to_*), by BaseItemTypes Id: the element they turn the
    /// item's resistance mods into.</summary>
    public const string BlazingFlux = C + "CurrencyArcaneFluxFire", ChillingFlux = C + "CurrencyArcaneFluxCold",
        CracklingFlux = C + "CurrencyArcaneFluxLightning", VoidFlux = C + "CurrencyArcaneFluxChaos";

    /// <summary>The unrevealed desecrated placeholders (Mods VeiledPrefix / VeiledSuffix, Domain 27) and their stats'
    /// order: unveiled_mod_level_range_percent_override_from_essence, veiled_mod_type, veiled_mod_seed (0–32767),
    /// veiled_mod_X_remaining_rerolls, have_veiled_mod_choices_ever_been_revealed.</summary>
    public const string VeiledPrefix = "VeiledPrefix", VeiledSuffix = "VeiledSuffix";
    /// <summary>The Mark of the Abyssal Lord (Mods rows of the Essence of the Abyss).</summary>
    public const string AbyssMarkPrefix = "EssenceAbyssPrefix", AbyssMarkSuffix = "EssenceAbyssSuffix";
    public const int VeiledTypeStat = 1, VeiledSeedStat = 2, VeiledRerollsStat = 3, VeiledRevealedStat = 4;

    /// <summary>The lich of a lich omen (veiled_mod_type, ours: the omens' own numbering LichTypeMod1–3) and the mod tag
    /// its mods carry (Mods.ImplicitTags).</summary>
    public static readonly IReadOnlyDictionary<int, string> LichTags = new Dictionary<int, string>
    {
        [1] = "ulaman_mod", [2] = "amanamu_mod", [3] = "kurgal_mod",
    };

    /// <summary>How many options a reveal offers ("granting a choice of one of three modifiers",
    /// web:poe2wiki.net/wiki/Desecrated_modifier).</summary>
    public const int RevealOptions = 3;

    /// <summary>The item level from which a reveal offers at least one desecration-exclusive mod on a non-jewel ("typically
    /// ilvl 65+ for non-jewels", web:poe2wiki.net/wiki/Desecrated_modifier).</summary>
    public const int ExclusiveRevealLevel = 65;

    // ---- Corruption ---------------------------------------------------------------------------------------------------

    /// <summary>What a Vaal Orb's outcome did (for logs and tests).</summary>
    public enum CorruptionOutcome { None, Reroll, Enchant, Socket, Magnitude, AddOrRemoveMod, Quality, NoSocketRoom, GemLevel, WaystoneTier, OneKind, MoreMods }

    /// <summary>
    /// A Vaal Orb: "Modifies an item unpredictably and Corrupts it" (CurrencyItems). One of the outcomes for the item's
    /// kind at random, "all equally likely" (web:poe2wiki.net/wiki/Corrupted, "Corruption outcomes"):
    /// <list type="bullet">
    /// <item>non-unique equipment: no change; "reroll up to three modifiers into new modifiers" (ours: min(3, the
    /// unfractured explicits) of them, each replaced by a new mod of an open kind); a Vaal enchantment (Mods
    /// GenerationType 5); a socket on a weapon or armour past the base's limit but never more than the item's cells
    /// (jewellery: no change);</item>
    /// <item>unique equipment: no change; each explicit's values × 0.78–1.22 ("trunc(value + 0.5)"); an enchantment; a
    /// socket as above;</item>
    /// <item>non-unique jewels: no change; reroll up to three; an enchantment; add or remove an explicit mod, past the
    /// 2 + 2 limit (an added one upgrades a normal or magic jewel at its limit);</item>
    /// <item>unique jewels: no change; an enchantment; the magnitude; no change;</item>
    /// <item>flasks and charms: "±10% to Quality, up to 23%" (ours: a uniform change of −10..+10, 0 to 23).</item>
    /// </list>
    /// With the Omen of Corruption the orb "will always result in change" (1.0 CurrencyItems): outcomes that would leave the item
    /// as it is are drawn again. The client's text wins over the wiki, where a jewellery's missing socket stays possible. A skill gem's outcomes are <see cref="CorruptGem"/>'s. A value of 1 never becomes 0 ("Using a Vaal Orb ... can no longer cause a
    /// modifier with a value of 1 to be reduced to 0", 0.2.0).
    /// </summary>
    public static Outcome? Corrupt(Item item, Poe2Items.ItemType type, Context c) => Corrupt(item, type, c, out _);

    const string TwoEnchantments = "local_force_corruption_outcome_two_enchants";

    public static Outcome? Corrupt(Item item, Poe2Items.ItemType type, Context c, out CorruptionOutcome what)
    {
        what = CorruptionOutcome.None;
        if (item.Corrupted || item.Sanctified) return null;
        if (item.Components.Contains("SkillGem")) return CorruptGem(item, c, out what);
        if (!item.Components.Contains("Mods")) return null;
        var omens = new List<string>();
        bool omen = c.Has(OmenCorruption);
        // Essence of Insanity, "On Corruption, Item gains two Enchantments": instead of a random outcome (inferred from its stat's name). One
        // the item has already stays, and the omen for the next Vaal Orb goes with this one (ours).
        if (Explicits(item).Any(m => c.Mods.ByHash(m.Hash) is { } row && row.Stats.Select((s, i) => s.Id == TwoEnchantments && m.Values.ElementAtOrDefault(i) > 0).Any(on => on)))
        {
            what = CorruptionOutcome.Enchant;
            var twice = item with { Corrupted = true };
            for (int i = 0; i < 2; i++)
                if (RollCorruption(twice, type, c) is { } gained) twice = twice with { Mods = [.. twice.Mods, gained with { Section = ModSection.Enchant }] };
            return Changed(twice, omen ? new[] { OmenCorruption } : []);
        }
        if (Poe2ModTable.DomainOf(type) == Poe2ModTable.TabletDomain) return null;      // ItemClasses.CanBeCorrupted is false
        bool waystone = Poe2ModTable.DomainOf(type) == Poe2ModTable.WaystoneDomain;
        bool unique = item.Rarity == ItemRarity.Unique;
        bool jewel = Poe2ModTable.DomainOf(type) is Poe2ModTable.JewelDomain or Poe2ModTable.WaystoneDomain;   // a waystone's own ones start at level 1
        bool flask = Poe2ModTable.DomainOf(type) == Poe2ModTable.FlaskDomain;
        var list = new List<CorruptionOutcome>();
        if (waystone) list.AddRange(WaystoneOutcomes(item));
        else if (flask) list.Add(CorruptionOutcome.Quality);
        else if (jewel && unique) list.AddRange([CorruptionOutcome.None, CorruptionOutcome.Enchant, CorruptionOutcome.Magnitude, CorruptionOutcome.NoSocketRoom]);
        else if (jewel) list.AddRange([CorruptionOutcome.None, CorruptionOutcome.Reroll, CorruptionOutcome.Enchant, CorruptionOutcome.AddOrRemoveMod]);
        // "Wands and staves": the quality outcome instead of the socket (web:maxroll.gg/poe2/resources/corruption-outcomes,
        // updated for 1.0; the wiki has the 0.2.0g note that a socket replaced it).
        else list.AddRange([CorruptionOutcome.None, unique ? CorruptionOutcome.Magnitude : CorruptionOutcome.Reroll, CorruptionOutcome.Enchant,
            HasTag(type, "wand", "staff") ? CorruptionOutcome.Quality : CorruptionOutcome.Socket]);
        if (omen) omens.Add(OmenCorruption);
        // Atziri's Soul Cores, "Corrupting will always result in change": the same promise as the omen's, by one in the item.
        bool certain = omen || item.Sockets.Any(s => s.Gem is { } g && c.TypeByHash?.Invoke(g.TypeHash) is { } core
            && Poe2ItemProperties.SocketedStats(core, type).Any(x => x.Id == "soul_core_cannot_roll_no_outcome_with_corruption"));
        var corrupted = item with { Corrupted = true };
        Item result;
        int draws = 0;
        do result = Drawn(what = list[c.Random.Next(list.Count)]);
        while (certain && Unchanged(corrupted, result) && ++draws < 200);   // an item nothing can change ends it
        return Changed(result, [.. omens]);

        Item Drawn(CorruptionOutcome outcome) => outcome switch
        {
            CorruptionOutcome.Reroll => RerollUpToThree(corrupted, type, c),
            CorruptionOutcome.Enchant => item.Mods.Any(m => m.Section == ModSection.Enchant) || RollCorruption(item, type, c) is not { } enchant
                ? corrupted : corrupted with { Mods = [.. item.Mods, enchant with { Section = ModSection.Enchant }] },
            CorruptionOutcome.Socket => CorruptionSocket(corrupted, type),
            CorruptionOutcome.Magnitude => corrupted with
            {
                Mods = [.. item.Mods.Select(m => m.Section != ModSection.Explicit ? m
                    : m with { Values = [.. m.Values.Select((v, i) => Scales(m, i, type, c) ? KeepNonZero(v, Magnitude(v, c.Random.Next(78, 123), roundUp: false)) : v)] })],
            },
            CorruptionOutcome.AddOrRemoveMod => AddOrRemove(corrupted, type, c),
            CorruptionOutcome.WaystoneTier or CorruptionOutcome.OneKind or CorruptionOutcome.MoreMods => CorruptWaystone(corrupted, type, c, outcome),
            CorruptionOutcome.Quality => item.Components.Contains("Quality")
                ? corrupted with { Quality = (byte)Math.Clamp(item.Quality + c.Random.Next(-10, 11), 0, MaximumCorruptedQuality) } : corrupted,
            _ => corrupted,
        };
    }

    /// <summary>A Vaal Orb on a skill gem (web:poe2wiki.net/wiki/Corrupted, "Gems"; the outcomes as likely as each other as
    /// everywhere on that page): no change; one level more or less for good, past the gem's highest level but not below 1;
    /// one support socket more or less; "±10% to Quality, up to 23%". A support gem is refused, as a gem with supports in it
    /// (<see cref="Refusal"/>). The level is the SkillGem component's own addition (+0x34, <see cref="Item.GemLevelBonus"/>),
    /// so it stays when the gem is upgraded.</summary>
    static Outcome? CorruptGem(Item item, Context c, out CorruptionOutcome what)
    {
        bool omen = c.Has(OmenCorruption);
        if (GemOutcome(item, c, null, omen, out what) is not { } result) return null;
        result = result with { CorruptionResult = (byte)what };
        return omen ? Changed(result, OmenCorruption) : Changed(result);
    }

    // One of a gem's outcomes, never the one already had (null: the first corruption); omen: never one that changes nothing.
    static Item? GemOutcome(Item item, Context c, byte? had, bool omen, out CorruptionOutcome what)
    {
        what = CorruptionOutcome.None;
        if (!item.Components.Contains("Sockets") || c.GemLevel?.Invoke(item) is not { } level) return null;
        var corrupted = item with { Corrupted = true };
        CorruptionOutcome[] list = [.. new[] { CorruptionOutcome.None, CorruptionOutcome.GemLevel, CorruptionOutcome.Socket, CorruptionOutcome.Quality }
            .Where(o => had is null || (byte)o != had)];
        Item result;
        int draws = 0;
        do
        {
            what = list[c.Random.Next(list.Length)];
            int way = c.Random.Next(2) * 2 - 1;
            result = what switch
            {
                CorruptionOutcome.GemLevel => corrupted with { GemLevelBonus = (sbyte)(item.GemLevelBonus + Math.Clamp(way, 1 - level.Level, Math.Max(0, level.Maximum - level.Level))) },
                CorruptionOutcome.Socket when way > 0 && item.Sockets.Count < InstanceGemsPoe2.MaximumSupportSockets =>
                    corrupted with { Sockets = [.. item.Sockets, new ItemSocket(Poe2Items.SupportSocketColour)] },
                CorruptionOutcome.Socket when way < 0 && item.Sockets.Count > 1 => corrupted with { Sockets = [.. item.Sockets.SkipLast(1)] },
                CorruptionOutcome.Quality => corrupted with { Quality = (byte)Math.Clamp(item.Quality + c.Random.Next(-10, 11), 0, MaximumCorruptedQuality) },
                _ => corrupted,
            };
        } while (omen && result.GemLevelBonus == item.GemLevelBonus && result.Sockets.Count == item.Sockets.Count && result.Quality == item.Quality && ++draws < 200);
        return result;
    }

    static bool Unchanged(Item before, Item after) => before.TypeHash == after.TypeHash && before.Quality == after.Quality && before.Sockets.Count == after.Sockets.Count
        && before.Mods.Count == after.Mods.Count
        && before.Mods.OrderBy(m => (m.Section, m.Hash)).Zip(after.Mods.OrderBy(m => (m.Section, m.Hash)))
            .All(p => p.First.Section == p.Second.Section && p.First.Hash == p.Second.Hash && p.First.Values.SequenceEqual(p.Second.Values));

    // Whether a modifier's value may be multiplied: not when the client's Stats row says it is not scalable ("Fixed a bug where corrupting
    // an item could reroll the values of unscalable stats", GGG's 1.0.0 patch notes, quoted by maxroll.gg). That sanctification
    // leaves them too is inferred from the same row.
    static bool Scales(ItemMod mod, int index, Poe2Items.ItemType type, Context c) => c.Data.Unscalable.Count == 0
        || Poe2ItemProperties.StatsOf(mod, type, c.Mods, c.Uniques ?? Poe2Uniques.Current) is not { } stats || index >= stats.Count || !c.Data.Unscalable.Contains(stats[index]);

    static int KeepNonZero(int before, int after) => before != 0 && after == 0 ? Math.Sign(before) : after;

    // Up to three unfractured explicits replaced by new mods of an open kind (the item's own rarity limits).
    static Item RerollUpToThree(Item item, Poe2Items.ItemType type, Context c)
    {
        var have = Explicits(item);
        var removable = Removable(item, have, c, null);
        int count = Math.Min(3, removable.Count);
        for (int n = 0; n < count; n++)
        {
            removable = Removable(item, have, c, null);
            have.RemoveAt(removable[c.Random.Next(removable.Count)]);
        }
        for (int n = 0; n < count && RollOpen(item, type, c, item.Rarity, have, 0) is { } mod; n++) have.Add(mod);
        return Finish(item, type, c, item.Rarity, have) with { Corrupted = true };
    }

    // One more augment socket on a weapon (wands, staves and sceptres included) or an armour, past the base's limit but
    // never more than the item's cells ("an item can never have more sockets than the number of grid space the item takes
    // up", web:poe2wiki.net/wiki/Augment_socket); jewellery and anything else: no change.
    static Item CorruptionSocket(Item item, Poe2Items.ItemType type)
    {
        bool fits = item.Components.Contains("Sockets") && (item.Components.Contains("Weapon") || item.Components.Contains("Armour")
            || HasTag(type, "wand", "staff", "sceptre"));
        // A bejewelled base takes no augments, and its save would make a jewel socket of it.
        if (!fits || Poe2Items.IsBejewelled(type, item) || item.Sockets.Count >= type.Width * type.Height) return item;
        return item with { Sockets = [.. item.Sockets, new ItemSocket(AugmentSocketColour)] };
    }

    // A jewel gains or loses an explicit (as likely, ours): an added one ignores the 2 + 2 limit and raises a normal jewel
    // to magic, and a magic one at its limit to rare.
    static Item AddOrRemove(Item item, Poe2Items.ItemType type, Context c)
    {
        var have = Explicits(item);
        var removable = Removable(item, have, c, null);
        if (removable.Count > 0 && c.Random.Next(2) == 0)
        {
            have.RemoveAt(removable[c.Random.Next(removable.Count)]);
            return Finish(item, type, c, item.Rarity, have) with { Corrupted = true };
        }
        if (RollOne(item, type, c, null, have, 0) is not { } mod) return item;
        var (maxPrefixes, maxSuffixes) = Poe2Currency.AffixLimits(item, type, item.Rarity == ItemRarity.Normal ? ItemRarity.Magic : item.Rarity, c.Mods);
        var rarity = item.Rarity switch
        {
            ItemRarity.Normal => ItemRarity.Magic,
            ItemRarity.Magic when have.Count >= maxPrefixes + maxSuffixes => ItemRarity.Rare,
            var r => r,
        };
        return Finish(item, type, c, rarity, [.. have, mod], newName: rarity == ItemRarity.Rare && item.Rarity != ItemRarity.Rare) with { Corrupted = true };
    }

    // ---- Desecration --------------------------------------------------------------------------------------------------

    /// <summary>Whether a mod on an item is desecrated: unrevealed (the veiled placeholder) or revealed (Mods Domain 28,
    /// the "desecrated" pool, or a regular mod the reveal gave, which carries the flag).</summary>
    public static bool IsDesecrated(Poe2ModTable mods, ItemMod mod) =>
        mod.Desecrated || mods.ByHash(mod.Hash) is { } row && (row.Source is Poe2ModTable.Desecrated || row.Id is VeiledPrefix or VeiledSuffix);

    /// <summary>
    /// A desecration bone (AbyssBenchTicketTypes): "Desecrates a Rare ..." (CurrencyItems) of one of the row's classes, an
    /// item level no higher than the row's maximum (the Gnawed bones 64), not corrupted. It adds an unrevealed desecrated
    /// mod (VeiledPrefix / VeiledSuffix) in an open slot of either kind, on a full item in place of a random mod, and always in
    /// place of the Mark of the Abyssal Lord; "an item can only usually have one desecrated
    /// modifier through crafting" (web:poe2wiki.net/wiki/Desecrated_modifier). The bone's MinimumModLevel is kept on the
    /// item for the reveal. Omens: Sinistral / Dextral Necromancy (only a prefix / suffix); the Sovereign, the Liege and
    /// the Blackblooded (an Ulaman / Amanamu / Kurgal mod guaranteed at the reveal: veiled_mod_type 1 / 2 / 3; only with
    /// the bones whose AbyssBenchTicketTypes _7 is set, the weapon and jewellery bones); Putrefaction ("replace all
    /// modifiers on the item creating an item with up to 6 Unrevealed modifiers and Corrupting the item"; fractured mods
    /// stay). Abyssal Echoes is used at the reveal (<see cref="Reveal"/>).
    /// </summary>
    public static Outcome? Desecrate(Poe2CraftingData.AbyssBone bone, Item item, Poe2Items.ItemType type, Context c)
    {
        if (item.Rarity != ItemRarity.Rare || item.Corrupted || !item.Identified || type.ClassName is not { } klass || !bone.Classes.Contains(klass)) return null;
        if (bone.MaximumItemLevel > 0 && item.ItemLevel > bone.MaximumItemLevel) return null;
        if (c.Mods.ById(VeiledPrefix) is not { } prefix || c.Mods.ById(VeiledSuffix) is not { } suffix) return null;
        var (only, omens) = OnlyKind(c, OmenSinistralNecromancy, OmenDextralNecromancy);
        int lich = 0;
        if (bone.LichOmens)
            foreach (var (omen, id) in new[] { (OmenSovereign, 1), (OmenLiege, 2), (OmenBlackblooded, 3) })
                if (c.Has(omen)) { lich = id; omens.Add(omen); break; }
        var have = Explicits(item);
        ItemMod Veiled(Poe2ModTable.Mod row) => new(ModSection.Explicit, row.Hash,
            [.. row.Stats.Select((s, i) => i == VeiledTypeStat ? lich : i == VeiledSeedStat ? c.Random.Next(0, 32768) : 0)])
            { Veil = new(bone.Id, Poe2ModExperiments.RevealsOn) };
        var result = item with { DesecratedMinimumLevel = (byte)Math.Max(item.DesecratedMinimumLevel, bone.MinimumModLevel) };
        if (c.Has(OmenPutrefaction))
        {
            omens.Add(OmenPutrefaction);
            var kept = have.Take(item.FracturedCount).ToList();
            var (maxPrefixes, maxSuffixes) = LimitsWith(kept, item, type, c, ItemRarity.Rare);
            int prefixes = kept.Count(m => c.Mods.KindOf(m) == Poe2ModTable.Prefix), suffixes = kept.Count(m => c.Mods.KindOf(m) == Poe2ModTable.Suffix);
            var veiled = Enumerable.Repeat(prefix, Math.Max(0, maxPrefixes - prefixes)).Concat(Enumerable.Repeat(suffix, Math.Max(0, maxSuffixes - suffixes)))
                .Select(Veiled);
            return Changed(Finish(result, type, c, ItemRarity.Rare, [.. kept, .. veiled]) with { Corrupted = true }, [.. omens]);
        }
        if (have.Any(m => IsDesecrated(c.Mods, m))) return null;
        // The Mark of the Abyssal Lord: desecrating "always removes that modifier, replacing it with an Unrevealed Desecrated
        // modifier" (KeywordPopups). Its kind decides, so a Necromancy omen for the other one is kept.
        int mark = have.FindIndex(m => c.Mods.ByHash(m.Hash)?.Id is AbyssMarkPrefix or AbyssMarkSuffix);
        if (mark >= item.FracturedCount)
        {
            var kind = c.Mods.KindOf(have[mark]);
            have.RemoveAt(mark);
            if (only is not null && only != kind) omens.RemoveAll(o => o is OmenSinistralNecromancy or OmenDextralNecromancy);
            return Changed(Finish(result, type, c, ItemRarity.Rare, [.. have, Veiled(kind == Poe2ModTable.Prefix ? prefix : suffix)]), [.. omens]);
        }
        List<Poe2ModTable.Mod> Open(IReadOnlyList<ItemMod> with)
        {
            var (maxPrefixes, maxSuffixes) = LimitsWith(with, item, type, c, ItemRarity.Rare);
            var open = new List<Poe2ModTable.Mod>();
            if (only != Poe2ModTable.Suffix && with.Count(m => c.Mods.KindOf(m) == Poe2ModTable.Prefix) < maxPrefixes) open.Add(prefix);
            if (only != Poe2ModTable.Prefix && with.Count(m => c.Mods.KindOf(m) == Poe2ModTable.Suffix) < maxSuffixes) open.Add(suffix);
            return open;
        }
        var kinds = Open(have);
        if (kinds.Count == 0)
        {
            // "If modifiers are full then a random modifier is also removed" (KeywordPopups): one that makes room, so with a
            // Necromancy omen one of its kind (ours).
            var removable = Removable(item, have, c, null).Where(i => Open([.. have.Where((_, k) => k != i)]).Count > 0).ToList();
            if (removable.Count == 0) return null;
            have.RemoveAt(removable[c.Random.Next(removable.Count)]);
            kinds = Open(have);
        }
        return Changed(Finish(result, type, c, ItemRarity.Rare, [.. have, Veiled(kinds[c.Random.Next(kinds.Count)])]), [.. omens]);
    }

    /// <summary>
    /// The three options the Well of Souls offers for the unrevealed mod at <paramref name="explicitIndex"/> (its index
    /// among the item's explicits): mods of the placeholder's kind the item can roll at its item level, at least the
    /// desecration's minimum level (unless that would leave a mod type out: the type's highest tier then stays, "at least
    /// one tier of each mod will always be eligible", web:poe2wiki.net/wiki/Ancient_Jawbone), distinct families, drawn
    /// by weight ("Regular affixes appear to use their usual weights") from the regular pool and the desecrated one
    /// (Domain 28: mods.json's guessed weights, no source publishes them), with "at least one" desecration-exclusive mod when one fits and
    /// the item level is <see cref="ExclusiveRevealLevel"/> or more (any level for jewels). A lich type (Sovereign, Liege,
    /// Blackblooded) keeps only that lich's desecrated mods and makes them the exclusive option. Seeded by the
    /// placeholder's veiled_mod_seed (and <paramref name="reroll"/>), so the same item always offers the same choice.
    /// The session's Well of Souls (InstanceSessionPoe2.Reforging.cs) offers them.
    /// With <paramref name="bones"/>, a placeholder that remembers its bone (<see cref="ItemMod.Veil"/>) goes by that bone's minimum
    /// level, and by its odds when it was made with that experiment on (Poe2Crafting.RevealOdds.cs).
    /// </summary>
    public static IReadOnlyList<ItemMod> Reveal(Item item, Poe2Items.ItemType type, Poe2ModTable mods, int explicitIndex, int reroll = 0,
        IReadOnlyDictionary<string, Poe2CraftingData.AbyssBone>? bones = null)
    {
        var have = Explicits(item);
        if (explicitIndex < 0 || explicitIndex >= have.Count || mods.ByHash(have[explicitIndex].Hash) is not { } veiled
            || veiled.Id is not (VeiledPrefix or VeiledSuffix)) return [];
        var placeholder = have[explicitIndex];
        int lich = placeholder.Values.Count > VeiledTypeStat ? placeholder.Values[VeiledTypeStat] : 0;
        int seed = placeholder.Values.Count > VeiledSeedStat ? placeholder.Values[VeiledSeedStat] : 0;
        var random = new Random(seed * 31 + reroll);
        var others = have.Where((_, i) => i != explicitIndex).ToList();
        var tags = Poe2ModTable.TagsOf(item, type);
        // Its own bone's level: the item's is the highest of any bone it ever took, also after that modifier is gone.
        var bone = placeholder.Veil is { } veil ? bones?.GetValueOrDefault(veil.Bone) : null;
        int minimum = bone?.MinimumModLevel ?? item.DesecratedMinimumLevel;
        bool jewel = Poe2ModTable.DomainOf(type) == Poe2ModTable.JewelDomain;
        List<(Poe2ModTable.Mod Mod, int Weight)> Pool(string source)
        {
            var all = mods.Candidates(tags, item.ItemLevel, veiled.Kind, others, new Poe2ModTable.ModRollOptions(source,
                Domain: source == Poe2ModTable.Desecrated ? null : Poe2ModTable.DomainOf(type))).ToList();
            if (source == Poe2ModTable.Desecrated && LichTags.TryGetValue(lich, out var tag)) all = [.. all.Where(p => p.Mod.HasModTag(tag))];
            // The minimum level, keeping each type's best tier when all of its tiers are below it.
            return [.. all.Where(p => p.Mod.Level >= minimum || !all.Any(q => q.Mod.Type == p.Mod.Type && q.Mod.Level > p.Mod.Level))];
        }
        var regular = Pool(Poe2ModTable.Regular);
        var exclusive = Pool(Poe2ModTable.Desecrated);
        if (bone is not null && placeholder.Veil!.OwnOdds && HasOwnOdds(bone, jewel, lich))
            return [.. OwnOddsOptions(regular, item.ItemLevel >= ExclusiveRevealLevel ? exclusive : [], bone.CertainExclusive, bone.ExclusiveChance, random)
                .Select(m => Poe2ModTable.Rolled(m, random))];
        var options = new List<Poe2ModTable.Mod>();
        bool Fresh(Poe2ModTable.Mod m) => !options.Any(o => o.Hash == m.Hash || o.Families.Any(m.Families.Contains));
        if (exclusive.Count > 0 && (jewel || lich > 0 || item.ItemLevel >= ExclusiveRevealLevel)
            && Poe2ModTable.Pick(exclusive, random) is { } first) options.Add(first);
        var both = regular.Concat(lich > 0 ? exclusive : exclusive.Where(_ => jewel || item.ItemLevel >= ExclusiveRevealLevel)).ToList();
        while (options.Count < RevealOptions && Poe2ModTable.Pick([.. both.Where(p => Fresh(p.Mod))], random) is { } next) options.Add(next);
        return [.. options.Select(m => Poe2ModTable.Rolled(m, random))];
    }

    /// <summary>The item with the unrevealed mod at <paramref name="explicitIndex"/> replaced by <paramref name="choice"/>
    /// (one of <see cref="Reveal"/>'s options); the minimum level is cleared when no placeholder is left.</summary>
    public static Item? Revealed(Item item, Poe2Items.ItemType type, Poe2ModTable mods, int explicitIndex, ItemMod choice)
    {
        var have = Explicits(item);
        if (explicitIndex < 0 || explicitIndex >= have.Count || mods.ByHash(have[explicitIndex].Hash)?.Id is not (VeiledPrefix or VeiledSuffix)) return null;
        have[explicitIndex] = choice with { Flags = ItemMod.DesecratedFlag };
        var all = (IReadOnlyList<ItemMod>)[.. item.Mods.Where(m => m.Section != ModSection.Explicit), .. have];
        bool more = have.Any(m => mods.ByHash(m.Hash)?.Id is VeiledPrefix or VeiledSuffix);
        return item with
        {
            Mods = all, DesecratedMinimumLevel = more ? item.DesecratedMinimumLevel : (byte)0,
            RequiredLevel = Poe2Currency.RequiredLevel(type.DropLevel, mods, all),
        };
    }

    // ---- Fluxes -------------------------------------------------------------------------------------------------------

    static readonly string[] Elements = ["Fire", "Cold", "Lightning", "Chaos"];

    static string? FluxElement(string currency) => currency switch
    {
        BlazingFlux => "Fire", ChillingFlux => "Cold", CracklingFlux => "Lightning", VoidFlux => "Chaos", _ => null,
    };

    /// <summary>
    /// A flux: "Transforms a random Cold or Lightning Resistance modifier on an item to an equivalent Fire Resistance
    /// modifier" (1.0 CurrencyItems; Chilling, Crackling and Void the same way). 0.5.5 turns every one: "Transforms all Cold
    /// and Lightning Resistance modifiers on an item to equivalent Fire Resistance modifiers" (build 26744644;
    /// <see cref="Context.FluxTurnsAll"/>). An explicit resistance mod of another element, as likely each, becomes the mod
    /// of the target element at "a similar tier", "the numeric value ... rerolled"; hybrid resistances that do not hold the
    /// target element turn too, "all (elemental) resistance" mods and maximum resistances count only by their
    /// element names; fractured mods stay ("can no longer be transformed by Fluxes", 0.5.1)
    /// (web:poe2wiki.net/wiki/Blazing_Flux). The equivalent is our match on the data: the row of the same pool, kind
    /// and domain whose Id is the source's with the element swapped (ColdResist3 → FireResist3, MaximumColdResist2 →
    /// MaximumFireResist2_, SoulInfluenceColdAndChaosResistance → ...FireAndChaos...); a mod without such a row stays.
    /// Null when nothing changes.
    /// </summary>
    public static Item? Flux(string element, Item item, Poe2Items.ItemType type, Context c)
    {
        if (!item.Components.Contains("Mods") || item.Corrupted || !item.Identified || Rules && item.Rarity != ItemRarity.Rare) return null;
        var fractured = item.FracturedIndexes();
        var mods = item.Mods.ToList();
        var choices = Enumerable.Range(0, mods.Count).Where(i => mods[i].Section == ModSection.Explicit && !fractured.Contains(i))
            .Select(i => (Index: i, Target: c.Mods.ByHash(mods[i].Hash) is { } row ? Equivalent(row, element, c.Mods) : null))
            .Where(p => p.Target is { } t && !HasFamily(mods.Where((_, k) => k != p.Index), t, c)).ToList();
        if (choices.Count == 0) return null;
        if (!c.FluxTurnsAll) choices = [choices[c.Random.Next(choices.Count)]];
        foreach (var (index, target) in choices)
            mods[index] = Poe2ModTable.Rolled(target!, c.Random) with { Flags = mods[index].Flags };
        return item with { Mods = mods, RequiredLevel = Poe2Currency.RequiredLevel(type.DropLevel, c.Mods, mods) };
    }

    // "Item already has a modifier of this family" (ItemErrorHasModOfFamily, 0x142155a90): the new one could not be there twice.
    static bool HasFamily(IEnumerable<ItemMod> others, Poe2ModTable.Mod mod, Context c) =>
        others.Any(m => m.Section == ModSection.Explicit && c.Mods.ByHash(m.Hash) is { } row && row.Families.Any(mod.Families.Contains));

    static Poe2ModTable.Mod? Equivalent(Poe2ModTable.Mod row, string element, Poe2ModTable mods)
    {
        if (!row.Id.Contains("Resist", StringComparison.Ordinal) || row.Id.Contains("AllResist", StringComparison.Ordinal)
            || row.Id.Contains("Elemental", StringComparison.Ordinal)) return null;
        if (row.Id.Contains("Minion", StringComparison.Ordinal)) return null;
        // The sources: the two other elements (Blazing, Chilling, Crackling), the three elements (Void); chaos is never one.
        var present = Elements.Where(e => row.Id.Contains(e, StringComparison.Ordinal)).ToList();
        var sources = present.Where(e => e != "Chaos" && e != element).ToList();
        if (sources.Count == 0 || present.Contains(element)) return null;
        // Swap the element for the target (a hybrid keeps its other one), as the Ids are written; the Ids' trailing
        // underscores (MaximumFireResist2_ / MaximumColdResist2) are not part of the name.
        string id = ReplaceFirst(row.Id, sources[0], element).TrimEnd('_');
        return mods.Mods.FirstOrDefault(m => m.Id.TrimEnd('_') == id && m.Source == row.Source && m.Kind == row.Kind && m.Domain == row.Domain);
    }

    static string ReplaceFirst(string s, string from, string to)
    {
        int i = s.IndexOf(from, StringComparison.Ordinal);
        return i < 0 ? s : s[..i] + to + s[(i + from.Length)..];
    }

    // ---- Distilled emotions -------------------------------------------------------------------------------------------

    /// <summary>
    /// A distilled emotion (CurrencyItems use_liquid_emotion): "Removes a random modifer and Augments a Rare Basic Jewel
    /// (Time-Lost Jewel for the Ancient ones) with a new guaranteed Crafted modifier". The mod is LiquidEmotionOutcomes'
    /// for the jewel's kind (Ruby, Emerald, Sapphire, Diamond, by the jewel's tags strjewel / dexjewel / intjewel or their
    /// radius forms); a random unfractured mod that makes room for it goes first (ours: as a Perfect Essence picks it).
    /// Refused when the kind has no mod for the jewel, it cannot fit, or the jewel has a crafted modifier already. A Potent
    /// Liquid Contempt's (use_liquid_emotion_then_fracture) comes fractured, and a jewel with a fractured one refuses it
    /// (client 0x14214e9c0).
    /// </summary>
    public static Item? Emotion(Poe2CraftingData.LiquidEmotion emotion, Item item, Poe2Items.ItemType type, Context c)
    {
        if (item.Rarity != ItemRarity.Rare || item.Corrupted || !item.Identified || Poe2ModTable.DomainOf(type) != Poe2ModTable.JewelDomain) return null;
        bool radius = HasTag(type, "radius_jewel");
        if (radius != emotion.Radius || JewelKind(type) is not { } kind || !emotion.Mods.TryGetValue(kind, out var pair)) return null;
        if (CraftedFull(item, c) || emotion.Fractures && item.FracturedCount > 0) return null;
        var choices = new[] { pair.Prefix, pair.Suffix }.OfType<string>().Select(id => c.Mods.ById(id)).OfType<Poe2ModTable.Mod>().ToList();
        if (choices.Count == 0) return null;
        var mod = choices[c.Random.Next(choices.Count)];
        var have = Explicits(item);
        var removable = Removable(item, have, c, null).Where(i => FitsBeside(item, type, c, [.. have.Where((_, k) => k != i)], mod)).ToList();
        if (removable.Count == 0) return null;
        have.RemoveAt(removable[c.Random.Next(removable.Count)]);
        return WithCrafted(item, type, c, have, mod, emotion.Fractures);
    }

    /// <summary>A jewel's kind by its tags: all three attributes Diamond, else Ruby (str), Emerald (dex), Sapphire (int).</summary>
    public static string? JewelKind(Poe2Items.ItemType type)
    {
        bool str = HasTag(type, "strjewel", "str_radius_jewel"), dex = HasTag(type, "dexjewel", "dex_radius_jewel"), @int = HasTag(type, "intjewel", "int_radius_jewel");
        return (str, dex, @int) switch
        {
            (true, true, true) => "Diamond",
            (true, false, false) => "Ruby",
            (false, true, false) => "Emerald",
            (false, false, true) => "Sapphire",
            _ => null,
        };
    }
}
