using GameServer.Core.Protocol.Instance;
using SocketTypes = System.Collections.Generic.IReadOnlyDictionary<uint, GameServer.Core.World.Poe2Items.ItemType>;

namespace GameServer.Core.World;

/// <summary>
/// What a PoE2 item's base and its own (local) mods and quality make of its properties (PORTING-POE2.md, wave 70): a
/// weapon's damage, attack time and critical chance, an armour's defences, a shield's block, a sceptre's Spirit, a
/// flask's or charm's charges and recovery, the attribute requirements, the rune sockets a base may have. The base values
/// are the client's tables (<see cref="Poe2Items.ItemType"/>: WeaponTypes, ArmourTypes, ShieldTypes, ItemSpirit, Flasks,
/// ComponentCharges, AttributeRequirements). The weapon, defence and requirement rules are the 1.0 client's own (build
/// 27491293; the functions are named at each): quality multiplies, it is not added to the local increases. Block, Spirit,
/// flasks and charms are checked against poe2db's pages only.
/// </summary>
public static class Poe2ItemProperties
{
    /// <summary>The highest quality currency gives an item (an Armourer's Scrap, a Blacksmith's Whetstone, a Glassblower's
    /// Bauble, a Gemcutter's Prism ...): 20 %.</summary>
    public const int MaximumQuality = 20;

    /// <summary>The stat ids of an item's mod, by its section: an implicit is one of the type's Implicit_Mods rows, an
    /// explicit a prefix or suffix of the mod table, either a unique's own mod (<see cref="Poe2Uniques"/>).</summary>
    public delegate IReadOnlyList<string>? ModStats(ItemMod mod);

    /// <summary>The stat ids of <paramref name="mod"/> on an item of <paramref name="type"/>: the type's implicit rows, then
    /// the mod table, then the uniques' mods; null for a mod none of them knows.</summary>
    public static IReadOnlyList<string>? StatsOf(ItemMod mod, Poe2Items.ItemType type, Poe2ModTable? mods, Poe2Uniques? uniques) =>
        (mod.Section == ModSection.Implicit ? type.Implicits?.FirstOrDefault(i => i.Hash == mod.Hash)?.Stats.Select(s => s.Id).ToList() : null)
        ?? mods?.ByHash(mod.Hash)?.Stats.Select(s => s.Id).ToList()
        ?? uniques?.ModByHash(mod.Hash)?.Stats.Select(s => s.Id).ToList()
        ?? mods?.WrapByHash(mod.Hash)?.Stats.Select(s => s.Id).ToList();

    // An item's own stats that raise its other modifiers (ModEffectStats rows 30 and 35 to 37 of 1.0): all explicit ones, the
    // implicit ones, and the prefixes or suffixes of a non-unique item (a jewel's after a Distilled emotion). That they add
    // to a catalyst's quality is inferred: all of them are rows of the one table. ModEffects are its rows 15 to 29 and 32 to
    // 34, "{0}% increased Explicit Fire Modifier magnitudes": of the explicit modifiers with one of the tags.
    static readonly IReadOnlyDictionary<string, string[]> ModEffects = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["heist_enchantment_physical_mod_effect_+%"] = ["physical"], ["heist_enchantment_fire_mod_effect_+%"] = ["fire"], ["heist_enchantment_lightning_mod_effect_+%"] = ["lightning"],
        ["heist_enchantment_cold_mod_effect_+%"] = ["cold"], ["heist_enchantment_chaos_mod_effect_+%"] = ["chaos"], ["heist_enchantment_casterdamage_mod_effect_+%"] = ["caster_damage"],
        ["heist_enchantment_mana_mod_effect_+%"] = ["mana"], ["heist_enchantment_speed_mod_effect_+%"] = ["speed"], ["heist_enchantment_critical_mod_effect_+%"] = ["critical"],
        ["heist_enchantment_attribute_mod_effect_+%"] = ["attribute"], ["heist_enchantment_ailment_mod_effect_+%"] = ["ailment"], ["heist_enchantment_damage_mod_effect_+%"] = ["damage"],
        ["heist_enchantment_life_mod_effect_+%"] = ["life"], ["heist_enchantment_defence_mod_effect_+%"] = ["defences"], ["heist_enchantment_resistance_mod_effect_+%"] = ["resistance"],
        ["local_explicit_minion_mod_effect_+%"] = ["minion"], ["local_explicit_elemental_damage_mod_effect_+%"] = ["elemental_damage"],
        ["local_explicit_physical_and_chaos_damage_mod_effect_+%"] = ["physical_damage", "chaos_damage"],
    };
    const string ExplicitEffect = "local_explicit_mod_effect_+%", ImplicitMagnitude = "local_implicit_stat_magnitude_+%",
        PrefixMagnitude = "local_non_unique_item_explicit_prefix_mod_magnitudes_+%", SuffixMagnitude = "local_non_unique_item_explicit_suffix_mod_magnitudes_+%";

    /// <summary>"Gain the benefits of Bonded modifiers on Runes and Idols" (the Shaman's Wisdom of the Maji).</summary>
    public const string GainsBonded = "ascendancy_shaman_gain_additional_socketable_mods";

    /// <summary>The host's mods, then each socket's contribution. A jewel's local stats belong to the jewel itself
    /// (e.g. its passive-tree radius). A rune or soul core takes its effect from the host class.</summary>
    /// <param name="bonded">The player has <see cref="GainsBonded"/>: the socketed runes' and idols' bonded stats too. The client takes
    /// them through the same function, with the same increased effect (0x142b5bba0, by its last argument).</param>
    public static IEnumerable<(string Id, int Value)> Stats(Item item, Poe2Items.ItemType type, Poe2ModTable? mods,
        Poe2Uniques? uniques, SocketTypes? socketTypes = null, bool bonded = false)
    {
        foreach (var (_, id, value) in ModValues(item, type, mods, uniques)) yield return (id, value);
        if (socketTypes is null || item.Sockets.Count == 0) yield break;
        bool bejewelled = Poe2Items.IsBejewelled(type, item);
        Dictionary<string, int>? effect = null;
        // "Other Idols socketed in this item gain the benefits of their Bonded modifiers": not the idol that says so.
        bool GivesOthers(Poe2Items.ItemType guest) => SocketedStats(guest, type).Any(x => x.Id == "local_non_fox_idols_gain_additional_socketable_mods");
        bool idols = !bonded && item.Sockets.Any(x => x.Gem is { } g && socketTypes.TryGetValue(g.TypeHash, out var t) && GivesOthers(t));
        foreach (var socket in item.Sockets)
        {
            if (socket.Gem is not { } nested || !socketTypes.TryGetValue(nested.TypeHash, out var guest)) continue;
            if (Poe2Items.IsJewel(guest))      // a sword's, or the jewel socket of gloves with Cadigan's Epiphany
            {
                foreach (var (id, value) in Stats(nested, guest, mods, uniques))
                    if (!id.StartsWith("local_", StringComparison.Ordinal)) yield return (id, value);
            }
            else if (!bejewelled)
            {
                effect ??= SocketEffects(item, type, mods, uniques);
                int more = effect.GetValueOrDefault("local_socketed_items_effect_+%") + guest.Socketable?.Type switch
                {
                    "Rune" => effect.GetValueOrDefault("local_rune_effect_+%"),
                    "SoulCore" => effect.GetValueOrDefault("local_soul_core_effect_+%"),
                    _ => 0,
                };
                int? asClass = AsIfClasses.Where(a => effect.ContainsKey(a.Key)).Select(a => (int?)a.Value.Row).FirstOrDefault();
                foreach (var stat in SocketedStats(guest, type, asClass: asClass).Concat(bonded || idols && guest.Socketable?.Type == "Idol" && !GivesOthers(guest) ? SocketedStats(guest, type, bonded: true, asClass) : [])) yield return (stat.Id, stat.Fixed ? stat.Value : stat.Value + stat.Value * more / 100);
            }
        }
    }

    /// <summary>The item's own modifiers with their values, each raised by the item's quality and magnitudes (0x14292e1a0).</summary>
    public static IEnumerable<(ItemMod Mod, string Id, int Value)> ModValues(Item item, Poe2Items.ItemType type, Poe2ModTable? mods, Poe2Uniques? uniques)
    {
        var rows = item.Mods.Select(m => (Mod: m, Stats: StatsOf(m, type, mods, uniques) ?? [])).ToList();
        int Own(string stat) => rows.Sum(r => r.Stats.Zip(r.Mod.Values).Where(x => x.First == stat).Sum(x => x.Second));
        int desecrated = Own(Poe2Uniques.DesecratedEffect);
        // Without a query: every worn item's stats are read many times in a fight.
        List<(string Stat, int Value)>? effects = null;
        foreach (var (mod, stats) in rows)
            for (int i = 0; i < stats.Count && i < mod.Values.Count; i++)
                if (ModEffects.ContainsKey(stats[i])) (effects ??= []).Add((stats[i], mod.Values[i]));
        var fixedStats = mods?.Unscalable ?? Poe2CraftingData.Shared.Unscalable;
        bool magnified = rows.Any(r => r.Stats.Any(id => id is ImplicitMagnitude or ExplicitEffect or PrefixMagnitude or SuffixMagnitude));
        foreach (var (mod, stats) in rows)
        {
            int more = item.QualityType is { } kind && item.KindQuality > 0 && HasQualityTag(mod, kind.Tag, mods) ? item.KindQuality : 0;
            if (magnified) more += mod.Section switch
            {
                ModSection.Implicit => Own(ImplicitMagnitude),
                ModSection.Explicit => Own(ExplicitEffect) + (item.Rarity == ItemRarity.Unique ? 0 : mods?.KindOf(mod) switch
                {
                    Poe2ModTable.Prefix => Own(PrefixMagnitude), Poe2ModTable.Suffix => Own(SuffixMagnitude), _ => 0,
                }),
                _ => 0,
            };
            // "{0}% increased Desecrated Modifier magnitudes" (the client's code names no reader of the stat: with the others is inferred).
            if (desecrated != 0 && (mod.Desecrated || mods?.ByHash(mod.Hash)?.HasModTag(Poe2Uniques.UnveiledTag) == true)) more += desecrated;
            if (effects is not null && mod.Section == ModSection.Explicit)
                foreach (var (stat, value) in effects)
                    if (Array.Exists(ModEffects[stat], tag => HasQualityTag(mod, tag, mods))) more += value;
            // Stats.IsScalable false: no magnitude raises it, the magnitudes themselves among them.
            foreach (var (id, value) in stats.Zip(mod.Values))
                yield return (mod, id, more == 0 || id is ImplicitMagnitude or ExplicitEffect or PrefixMagnitude or SuffixMagnitude || fixedStats.Contains(id) ? value : value * (100 + more) / 100);
        }
    }

    // "This item gains bonuses from Socketed Items as though it was a Body Armour": those, and not its own class's. With the ItemClasses row
    // and its Id: the client's table 0x144a5ca90, which 0x142911590 goes through, also to say which augments fit.
    const string AsIf = "local_item_benefit_socketable_as_if_";
    static readonly IReadOnlyDictionary<string, (int Row, string Class)> AsIfClasses = new Dictionary<string, (int Row, string Class)>(StringComparer.Ordinal)
        { [AsIf + "helmet"] = (25, "Helmet"), [AsIf + "body_armour"] = (24, "Body Armour"), [AsIf + "gloves"] = (22, "Gloves"), [AsIf + "boots"] = (23, "Boots"), [AsIf + "shield"] = (26, "TowerShield") };

    /// <summary>The class whose augments the item takes and whose bonuses they give it instead of its own class's; null: its own.</summary>
    public static string? AugmentClass(Item item, Poe2Items.ItemType type, Poe2ModTable? mods, Poe2Uniques? uniques) =>
        SocketEffects(item, type, mods, uniques) is var own && AsIfClasses.FirstOrDefault(a => own.GetValueOrDefault(a.Key) != 0) is { Key: not null } found ? found.Value.Class : null;

    // Whether a catalyst's quality of the tag raises this mod: implicits and explicits (ModEffectStats ApplyToExplicit and
    // ApplyToImplicit), "the values are then truncated" (web:poe2wiki.net/wiki/Quality).
    static bool HasQualityTag(ItemMod mod, string tag, Poe2ModTable? mods) => mod.Section is ModSection.Explicit or ModSection.Implicit
        && (mods?.ByHash(mod.Hash) is { } row ? row.HasModTag(tag)
            : (mods?.QualityTags ?? Poe2CraftingData.Shared.QualityTags).TryGetValue(tag, out var tagged) && tagged.Contains(mod.Hash));

    // "{0}% increased effect of Socketed Augment Items" (Runes, Soul Cores: SoulCoreTypes.EffectStat) among the item's own mods. The
    // client (0x142910fd0) adds the two and gives each value v + v × that / 100, the part towards 0 (0x142b5bba0). That what is
    // socketed does not raise itself is ours.
    static Dictionary<string, int> SocketEffects(Item item, Poe2Items.ItemType type, Poe2ModTable? mods, Poe2Uniques? uniques)
    {
        var sums = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var mod in item.Mods)
            foreach (var (id, value) in (StatsOf(mod, type, mods, uniques) ?? []).Zip(mod.Values))
                if (AsIfClasses.ContainsKey(id) || id.EndsWith("_effect_+%", StringComparison.Ordinal)) sums[id] = sums.GetValueOrDefault(id) + value;
        return sums;
    }

    static Dictionary<string, int> Sum(Item item, Poe2Items.ItemType type, Poe2ModTable? mods, Poe2Uniques? uniques,
        SocketTypes? socketTypes = null)
    {
        var sums = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, value) in Stats(item, type, mods, uniques, socketTypes)) sums[id] = sums.GetValueOrDefault(id) + value;
        return sums;
    }

    // ---- Weapons ----

    /// <summary>
    /// A weapon's final local values, as the client works them out:
    /// <list type="bullet">
    /// <item>physical damage (0x142b52ee0, 0x142b52da0): (the base's physical share + the local flat additions) × (1 +
    /// quality) × (1 + local increased physical damage), rounded to nearest. The share is what a base's hidden implicits
    /// (<c>local_weapon_implicit_hidden_%_base_damage_is_fire</c> ...) leave of WeaponTypes' damage (0x142b52a60);</item>
    /// <item>fire, cold, lightning and chaos: that hidden share of the base (0x142b53020, 0x142b53140, 0x142b52be0,
    /// 0x142b52cc0), the hidden added damage and the local added damage. Quality and increased physical damage do not
    /// raise them;</item>
    /// <item>the attack time (0x142b533e0) and the reload (0x142b53480): the base ÷ (1 + local increased attack speed, and
    /// reload speed), rounded down;</item>
    /// <item>the critical chance in hundredths of a percent (0x142b53620): (the base + local_critical_strike_chance, "+1.00%
    /// to Critical Hit Chance" per 100) × (1 + local increased critical hit chance);</item>
    /// <item>the reach.</item>
    /// </list>
    /// </summary>
    public sealed record WeaponStats(int PhysicalMinimum, int PhysicalMaximum, int FireMinimum, int FireMaximum, int ColdMinimum,
        int ColdMaximum, int LightningMinimum, int LightningMaximum, int ChaosMinimum, int ChaosMaximum, int AttackMs, int Critical,
        int Range, int ReloadMs)
    {
        /// <summary>The sum of every damage type (the tooltip's total, what the server's hits use).</summary>
        public int TotalMinimum => PhysicalMinimum + FireMinimum + ColdMinimum + LightningMinimum + ChaosMinimum;
        public int TotalMaximum => PhysicalMaximum + FireMaximum + ColdMaximum + LightningMaximum + ChaosMaximum;
    }

    /// <summary>The weapon's final local values, or null for an item without WeaponTypes values (a wand, a staff).</summary>
    public static WeaponStats? Weapon(Item item, Poe2Items.ItemType type, Poe2ModTable? mods = null, Poe2Uniques? uniques = null,
        SocketTypes? socketTypes = null)
    {
        if (type.Weapon is not { } w) return null;
        var s = Sum(item, type, mods, uniques, socketTypes);
        int Get(string id) => s.GetValueOrDefault(id);
        int quality = Get("local_quality_does_not_increase_damage") != 0 ? 0 : QualityOf(item, s);
        // The base damage a Crackling Quarterstaff has as lightning, a Smithing Hammer half as fire.
        int Hidden(string damage) => Get($"local_weapon_implicit_hidden_%_base_damage_is_{damage}");
        int physicalShare = 100 - Hidden("fire") - Hidden("cold") - Hidden("lightning") - Hidden("chaos");
        int Physical(int value, string added) => Get("local_weapon_no_physical_damage") != 0 ? 0
            : Scaled(value * physicalShare / 100 + Get(added), quality, Get("local_physical_damage_+%"));
        int min = Physical(w.MinimumDamage, "local_minimum_added_physical_damage"), max = Physical(w.MaximumDamage, "local_maximum_added_physical_damage");
        (int Low, int High) Added(string damage) => (
            Math.Max(0, w.MinimumDamage * Hidden(damage) / 100 + Get($"local_weapon_implicit_hidden_added_minimum_{damage}_damage") + Get($"local_minimum_added_{damage}_damage")),
            Math.Max(0, w.MaximumDamage * Hidden(damage) / 100 + Get($"local_weapon_implicit_hidden_added_maximum_{damage}_damage") + Get($"local_maximum_added_{damage}_damage")));
        var (f, c, l, x) = (Added("fire"), Added("cold"), Added("lightning"), Added("chaos"));
        bool bejewelled = Poe2Items.IsBejewelled(type);
        // A jewel's gain, of the rounded physical damage.
        static int Percent(int value, int percent) => (int)Math.Round((double)value * percent / 100, MidpointRounding.AwayFromZero);
        int fire = 0, cold = 0, lightning = 0, each = 0;
        if (socketTypes is not null && item.Sockets.Count != 0 && bejewelled)
            foreach (var socket in item.Sockets)
            {
                if (socket.Gem is not { } nested || !socketTypes.TryGetValue(nested.TypeHash, out var jewel) || !Poe2Items.IsJewel(jewel)) continue;
                // Diamond carries all three colour tags. Match the base id so it counts only once.
                switch (jewel.Id)
                {
                    case "Metadata/Items/Jewels/JewelStr" or "Metadata/Items/Jewels/JewelRadiusStr":
                        fire += Get("local_physical_damage_%_to_gain_as_fire_per_ruby_jewel"); break;
                    case "Metadata/Items/Jewels/JewelDex" or "Metadata/Items/Jewels/JewelRadiusDex":
                        lightning += Get("local_physical_damage_%_to_gain_as_lightning_per_emerald_jewel"); break;
                    case "Metadata/Items/Jewels/JewelInt" or "Metadata/Items/Jewels/JewelRadiusInt":
                        cold += Get("local_physical_damage_%_to_gain_as_cold_per_sapphire_jewel"); break;
                    case "Metadata/Items/Jewels/JewelDiamond" or "Metadata/Items/Jewels/JewelRadiusDiamond":
                        each += Get("local_physical_damage_%_to_gain_as_each_type_per_diamond_jewel"); break;
                }
            }
        int speed = Get("local_attack_speed_+%");
        int Faster(int ms, int percent) => (int)(ms / Factor(Math.Max(-99, percent)));   // 600 ms at 20 % are 499
        int attackMs = Math.Max(1, Faster(w.AttackMs, speed)), reloadMs = Faster(w.ReloadMs, speed + Get("local_reload_speed_+%"));
        int baseCritical = Get("local_weapon_base_crit_chance_permyriad_override") is not 0 and var own ? own : w.Critical;
        int critical = Math.Max(0, (baseCritical + Get("local_critical_strike_chance")) * (100 + Get("local_critical_strike_chance_+%")) / 100);
        // The flat part before the percentage, as everywhere on an item; the client names neither in its code (ours).
        int range = (w.Range + Get("local_weapon_range_+")) * (100 + Get("local_+%_weapon_range")) / 100;
        return new(min + Percent(min, each), max + Percent(max, each),
            f.Low + Percent(min, fire + each), f.High + Percent(max, fire + each),
            c.Low + Percent(min, cold + each), c.High + Percent(max, cold + each),
            l.Low + Percent(min, lightning + each), l.High + Percent(max, lightning + each),
            x.Low + Percent(min, each), x.High + Percent(max, each),
            attackMs, critical, range, reloadMs);
    }

    /// <summary>The quality the client multiplies with (0x142b5b3b0): the item's and its local_item_quality_+.</summary>
    static int QualityOf(Item item, Dictionary<string, int> s) => item.Quality + s.GetValueOrDefault("local_item_quality_+");

    /// <summary>value × (1 + quality) × (1 + increase), rounded to nearest and never below 0, in the client's single precision and its
    /// order (0x142b52ee0, 0x142b5b420, 0x142b72450): a half can fall on either side there (30 with 5 % more is 31, 10 with 5 % is 11).</summary>
    static int Scaled(int value, int quality, int increase) => Math.Max(0, (int)(Factor(quality) * Factor(increase) * value + 0.5f));

    static float Factor(int percent) => percent * 0.01f + 1f;

    // ---- Armour, shields, Spirit ----

    static readonly Dictionary<string, int> LocalFlat = new(StringComparer.Ordinal)
    {
        ["local_base_physical_damage_reduction_rating"] = 0, ["local_base_evasion_rating"] = 1, ["local_energy_shield"] = 2,
    };

    static readonly Dictionary<string, int[]> LocalIncreased = new(StringComparer.Ordinal)
    {
        ["local_physical_damage_reduction_rating_+%"] = [0], ["local_evasion_rating_+%"] = [1], ["local_energy_shield_+%"] = [2],
        ["local_armour_and_evasion_+%"] = [0, 1], ["local_armour_and_energy_shield_+%"] = [0, 2],
        ["local_evasion_and_energy_shield_+%"] = [1, 2], ["local_armour_and_evasion_and_energy_shield_+%"] = [0, 1, 2],
    };

    /// <summary>An armour piece's armour, evasion and energy shield: (the base + the flat local mods) × (1 + quality) ×
    /// (1 + the local increases) each, rounded to nearest (the client's 0x142b5b420). (0, 0, 0) for an item without
    /// ArmourTypes values.</summary>
    public static (int Armour, int Evasion, int EnergyShield) Defences(Item item, Poe2Items.ItemType type, Poe2ModTable? mods = null,
        Poe2Uniques? uniques = null, SocketTypes? socketTypes = null)
    {
        if (type.Armour is null) return (0, 0, 0);
        var s = Sum(item, type, mods, uniques, socketTypes);
        return Defences(type, s, QualityOf(item, s));
    }

    /// <summary>The same from the sums of the piece's stats and its whole quality.</summary>
    public static (int Armour, int Evasion, int EnergyShield) Defences(Poe2Items.ItemType type, IReadOnlyDictionary<string, int> s, int ofQuality = 0)
    {
        if (type.Armour is not { } a) return (0, 0, 0);
        int[] flat = [a.Armour, a.Evasion, a.EnergyShield], increased = [0, 0, 0];
        foreach (var (id, value) in s)
        {
            if (LocalFlat.TryGetValue(id, out int f)) flat[f] += value;
            else if (LocalIncreased.TryGetValue(id, out var which)) foreach (int i in which) increased[i] += value;
        }
        // "Has +{0} to Evasion Rating per 2 player levels" and the energy shield are the base of the Fists of Stone (0x142b5b730,
        // 0x142b5b650: level x value / 2, cut), and so is the Runeforged ones' ward.
        flat[1] += PerTwoLevels(s, "local_hand_wraps_evasion_rating_per_2_levels");
        flat[2] += PerTwoLevels(s, "local_hand_wraps_energy_shield_per_2_levels");
        int quality = s.GetValueOrDefault("local_quality_does_not_increase_defences") != 0 ? 0 : ofQuality;
        int Final(int i) => Scaled(flat[i], quality, increased[i]);
        return (Final(0), Final(1), Final(2));
    }

    static int PerTwoLevels(IReadOnlyDictionary<string, int> s, string stat) =>
        s.GetValueOrDefault("local_hand_wraps_player_level_to_use") * s.GetValueOrDefault(stat) / 2;

    /// <summary>An armour piece's Runic Ward, by the same function (0x142b5b5f0): the base's Ward and local_ward, with quality and
    /// local_ward_+%. A piece without any has local_ward's.</summary>
    public static int Ward(Item item, Poe2Items.ItemType type, Poe2ModTable? mods = null, Poe2Uniques? uniques = null, SocketTypes? socketTypes = null)
    {
        if (type.Armour is not { } a) return 0;
        var s = Sum(item, type, mods, uniques, socketTypes);
        int quality = s.GetValueOrDefault("local_quality_does_not_increase_defences") != 0 ? 0 : QualityOf(item, s);
        return Scaled(a.Ward + s.GetValueOrDefault("local_ward") + PerTwoLevels(s, "local_hand_wraps_ward_per_2_levels"), quality, s.GetValueOrDefault("local_ward_+%"));
    }

    /// <summary>A shield's or buckler's chance to block (percent, 0x142b72760): (ShieldTypes Block + local_additional_block_chance_%) ×
    /// (100 + local_block_chance_+%) / 100; 0 for anything else and with local_no_block_chance.</summary>
    public static int Block(Item item, Poe2Items.ItemType type, Poe2ModTable? mods = null, Poe2Uniques? uniques = null,
        SocketTypes? socketTypes = null) =>
        type.Block is int block && Sum(item, type, mods, uniques, socketTypes) is var s && s.GetValueOrDefault("local_no_block_chance") == 0
            ? (block + s.GetValueOrDefault("local_additional_block_chance_%")) * (100 + s.GetValueOrDefault("local_block_chance_+%")) / 100 : 0;

    /// <summary>A sceptre's Spirit, as the client works it out (0x142b72450): (ItemSpirit + local_spirit) × (100 +
    /// local_spirit_+%) / 100 rounded to nearest, 0 with local_cannot_give_spirit ("Has No Spirit"); 0 for anything else.
    /// Quality does not raise it.</summary>
    public static int Spirit(Item item, Poe2Items.ItemType type, Poe2ModTable? mods = null, Poe2Uniques? uniques = null,
        SocketTypes? socketTypes = null)
    {
        if (type.Spirit is not int spirit) return 0;
        var s = Sum(item, type, mods, uniques, socketTypes);
        return s.GetValueOrDefault("local_cannot_give_spirit") != 0 ? 0
            : Scaled(spirit + s.GetValueOrDefault("local_spirit"), 0, s.GetValueOrDefault("local_spirit_+%"));
    }

    // ---- Requirements ----

    /// <summary>The attributes the item needs, as the client works them out (0x142b5f670): (the base's AttributeRequirements
    /// + the flat local_*_requirement_+ mods) × (100 + local_attribute_requirements_+% + local_*_requirement_+%) / 100, a
    /// unique's too; none with local_no_attribute_requirements. "Convert {0}% of Requirements to Strength" moves that share of the
    /// base's other two, before the flat ones, and the sum is cut off.</summary>
    public static Poe2Items.AttributeValues Requirements(Item item, Poe2Items.ItemType type, Poe2ModTable? mods = null,
        Poe2Uniques? uniques = null, SocketTypes? socketTypes = null)
    {
        var s = Sum(item, type, mods, uniques, socketTypes);
        if (s.GetValueOrDefault("local_no_attribute_requirements") != 0) return new(0, 0, 0);
        var b = type.Requirements ?? new(0, 0, 0);
        int scale = 100 + s.GetValueOrDefault("local_attribute_requirements_+%");
        int toStrength = s.GetValueOrDefault("local_requirements_%_to_convert_to_strength"), toDexterity = s.GetValueOrDefault("local_requirements_%_to_convert_to_dexterity"),
            toIntelligence = s.GetValueOrDefault("local_requirements_%_to_convert_to_intelligence");
        if ((toStrength | toDexterity | toIntelligence) != 0)
            b = new((b.Strength * (100 - toDexterity - toIntelligence) + (b.Dexterity + b.Intelligence) * toStrength) / 100,
                (b.Dexterity * (100 - toStrength - toIntelligence) + (b.Strength + b.Intelligence) * toDexterity) / 100,
                (b.Intelligence * (100 - toStrength - toDexterity) + (b.Strength + b.Dexterity) * toIntelligence) / 100);
        int Of(int value, string attribute) => Math.Max(0, (value + s.GetValueOrDefault($"local_{attribute}_requirement_+"))
            * (scale + s.GetValueOrDefault($"local_{attribute}_requirement_+%")) / 100);
        return new(Of(b.Strength, "strength"), Of(b.Dexterity, "dexterity"), Of(b.Intelligence, "intelligence"));
    }

    /// <summary>local_level_requirement_override: the item's level requirement instead of any other (0x142907d63); null without.</summary>
    public static int? LevelOverride(Item item, Poe2Items.ItemType type, Poe2ModTable? mods = null, Poe2Uniques? uniques = null) =>
        Sum(item, type, mods, uniques).GetValueOrDefault("local_level_requirement_override") is not 0 and var level ? Math.Max(0, level) : null;

    /// <summary>Whether a character with these attributes and level may use the item: each requirement met and the level
    /// requirement (the item's own, else the base's drop level) reached.</summary>
    public static bool MeetsRequirements(Item item, Poe2Items.ItemType type, int level, int strength, int dexterity, int intelligence,
        Poe2ModTable? mods = null, Poe2Uniques? uniques = null)
    {
        var r = Requirements(item, type, mods, uniques);
        return level >= (LevelOverride(item, type, mods, uniques) ?? item.RequiredLevel ?? type.DropLevel) && strength >= r.Strength && dexterity >= r.Dexterity
            && intelligence >= r.Intelligence;
    }

    // ---- Flasks and charms ----

    /// <summary>A flask's or charm's final values: the most charges it holds and a use's cost (ComponentCharges with
    /// local_max_charges_+% and local_charges_used_+%), the life and mana a use recovers, over which time, and a charm's
    /// duration in tenths of a second (<see cref="Poe2FlaskRules.OwnValues"/>).</summary>
    public sealed record FlaskStats(int MaxCharges, int PerUse, int Life, int Mana, int RecoveryTenths, int CharmTenths);

    /// <summary>The flask's or charm's final values, or null for an item without Flasks values.</summary>
    public static FlaskStats? Flask(Item item, Poe2Items.ItemType type, Poe2ModTable? mods = null, Poe2Uniques? uniques = null)
    {
        if (type.Flask is not { } f) return null;
        var s = Sum(item, type, mods, uniques);
        int Get(string id) => s.GetValueOrDefault(id);
        bool charm = f.Type == Poe2Items.CharmFlaskType;
        var own = Poe2FlaskRules.OwnValues(f, item.Quality, s);
        return new(f.MaxCharges * (100 + Get("local_max_charges_+%")) / 100, Poe2FlaskRules.ChargesPerUse(f, s, 0),
            own.Life, own.Mana, charm ? f.RecoveryTenths : own.Tenths, charm ? own.Tenths : 0);
    }

    // ---- Sockets ----

    /// <summary>
    /// The rune sockets a base may have (what an Artificer's Orb fills up to; a Vaal Orb's corruption may add one more):
    /// the type's <see cref="Poe2Items.ItemType.RuneSockets"/> (the .it chain's socket_info: "1:5:100 2:5:100" on
    /// AbstractBodyArmour, AbstractTwoHandWeapon and AbstractStaff, "1:5:100" on AbstractArmour, AbstractWeapon, AbstractWand
    /// and AbstractSceptre, none reachable on jewellery, belts and quivers). Without it (an older item-types.json) the same
    /// by kind: two on body armour and two-handed weapons, one on any other weapon or armour piece, none elsewhere.
    /// </summary>
    public static int MaxRuneSockets(Poe2Items.ItemType type) => Poe2Items.IsBejewelled(type) ? 0 : type.RuneSockets ?? Poe2Equipment.KindOf(type) switch
    {
        Poe2Equipment.Kind.BodyArmour or Poe2Equipment.Kind.TwoHandWeapon => 2,
        Poe2Equipment.Kind.OneHandWeapon or Poe2Equipment.Kind.Helmet or Poe2Equipment.Kind.Gloves or Poe2Equipment.Kind.Boots
            or Poe2Equipment.Kind.Offhand => 1,
        _ => 0,
    };

    /// <summary>The stats a socketed rune or soul core gives an item of <paramref name="host"/>: its SoulCoreStats entry
    /// for the host's class (an entry naming the class first, then Wand or Staff / Caster Weapon by class, then Martial
    /// Weapon for any other weapon, Armour for any armour piece, All Equipment); empty when none applies.</summary>
    public static IReadOnlyList<Poe2Items.SocketableStat> SocketedStats(Poe2Items.ItemType socketable, Poe2Items.ItemType host, bool bonded = false, int? asClass = null)
    {
        if (socketable.Socketable is not { } s || Poe2Items.IsBejewelled(host)) return [];
        var kind = Poe2Equipment.KindOf(host);
        // The martial classes by the client's ItemClassFlags (0x142b5bd60), traps too: those with weapon values but the fishing rod.
        bool martial = asClass is null && host.Weapon is not null && host.ClassName != "FishingRod";
        bool armour = asClass is not null || kind is Poe2Equipment.Kind.BodyArmour or Poe2Equipment.Kind.Helmet or Poe2Equipment.Kind.Gloves
            or Poe2Equipment.Kind.Boots or Poe2Equipment.Kind.Offhand;
        // Every category that has the item counts, as the client goes through them all (0x142b5ba30): an attribute rune's "All
        // Equipment" beside its rows for bonded stats, an Idol of Silk's Shield and Buckler on a buckler. For mixed categories the
        // explicit classes cover the caster side, the martial side is by WeaponTypes.
        return [.. s.Effects.Where(e => (asClass ?? host.ItemClass) is int c && e.ItemClasses.Contains(c) || (e.Category, martial, armour) switch
        {
            ("Martial Weapon" or "Martial Or Caster Weapon" or "Martial Weapon Wand or Staff", true, _) => true,
            ("Armour", _, true) => true,
            ("All", _, _) => true,
            _ => false,
        }).SelectMany(e => bonded ? e.Bonded ?? [] : e.Stats)];
    }
}
