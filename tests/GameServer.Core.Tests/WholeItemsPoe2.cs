using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Whole rare items for the tests that wear them, rolled by the server's own rules, and what they have to give, worked
/// out here from the rolled values alone: the stat names are read from mods.json by this class, the rules are the client's
/// (the addresses at each), and none of the server's sums is asked.</summary>
static class WholeItemsPoe2
{
    public sealed record Row(string Id, ushort Hash, string Kind, string Source, int Domain, IReadOnlyList<string> Stats, IReadOnlySet<string> Tags);

    static readonly Lazy<Dictionary<ushort, Row>> OwnRows = new(() =>
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(ItemWorldPoe2.Table("mods.json")));
        return doc.RootElement.EnumerateArray().Select(m => new Row(m.GetProperty("id").GetString()!, (ushort)m.GetProperty("hash").GetInt32(), m.GetProperty("kind").GetString()!,
            m.GetProperty("source").GetString()!, m.GetProperty("domain").GetInt32(), [.. m.GetProperty("stats").EnumerateArray().Select(s => s[0].GetString()!)],
            m.TryGetProperty("modTags", out var tags) ? tags.EnumerateArray().Select(t => t.GetString()!).ToHashSet() : [])).GroupBy(r => r.Hash).ToDictionary(g => g.Key, g => g.First());
    });
    static readonly Lazy<HashSet<string>> OwnUnscalable = new(() =>
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(ItemWorldPoe2.Table("crafting.json")));
        return [.. doc.RootElement.GetProperty("unscalable").EnumerateArray().Select(s => s.GetString()!)];
    });
    static readonly Lazy<Dictionary<string, HashSet<int>>> OwnTagged = new(() =>
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(ItemWorldPoe2.Table("crafting.json")));
        return doc.RootElement.GetProperty("qualityTags").EnumerateObject().ToDictionary(t => t.Name, t => t.Value.EnumerateArray().Select(h => h.GetInt32()).ToHashSet());
    });
    /// <summary>The catalysts: the quality type's hash, the tag of the modifiers it raises and the classes it can be used on.</summary>
    public static readonly Lazy<IReadOnlyList<(ushort Hash, string Tag, string[] Classes)>> Catalysts = new(() =>
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(ItemWorldPoe2.Table("crafting.json")));
        return [.. doc.RootElement.GetProperty("catalysts").EnumerateArray().Select(c => (c.GetProperty("hash").GetUInt16(), c.GetProperty("tag").GetString()!, c.GetProperty("classes").EnumerateArray().Select(x => x.GetString()!).ToArray()))];
    });
    public static Row Of(ushort hash) => OwnRows.Value[hash];

    /// <summary>ModEffectStats of build 27491293, the rows that raise an item's own explicit modifiers: which tag, or which kind.</summary>
    static readonly (string Stat, string[] Tags, string? Kind)[] Effects =
    [
        ("heist_enchantment_physical_mod_effect_+%", ["physical"], null), ("heist_enchantment_fire_mod_effect_+%", ["fire"], null),
        ("heist_enchantment_lightning_mod_effect_+%", ["lightning"], null), ("heist_enchantment_cold_mod_effect_+%", ["cold"], null),
        ("heist_enchantment_chaos_mod_effect_+%", ["chaos"], null), ("heist_enchantment_mana_mod_effect_+%", ["mana"], null),
        ("heist_enchantment_resistance_mod_effect_+%", ["resistance"], null), ("local_explicit_elemental_damage_mod_effect_+%", ["elemental_damage"], null),
        ("local_non_unique_item_explicit_prefix_mod_magnitudes_+%", [], "prefix"), ("local_non_unique_item_explicit_suffix_mod_magnitudes_+%", [], "suffix"),
    ];

    /// <summary>Every stat line of the item: the rolled values with what the item itself or its catalyst adds to them.</summary>
    public static List<(string Id, int Value)> Lines(SavedItem item, Poe2Items.ItemType type, string? catalyst = null)
    {
        var raw = (item.Mods ?? []).Concat(item.Craft?.Enchants ?? []).SelectMany(m => Of(m.Hash).Stats.Zip(m.Values)).ToList();
        var all = new List<(string, int)>();
        void Add(IEnumerable<string> ids, IReadOnlyList<int> values, int more) => all.AddRange(ids.Zip(values).Select(s =>
            (s.First, OwnUnscalable.Value.Contains(s.First) ? s.Second : (int)((long)s.Second * (100 + more) / 100))));
        int quality = item.Craft?.Quality ?? 0;
        catalyst ??= item.Craft is { QualityType: not 0 and var kindOf } ? Catalysts.Value.First(c => c.Hash == kindOf).Tag : null;
        foreach (var mod in item.Implicits ?? [])
        {
            var row = type.Implicits!.First(i => i.Hash == mod.Hash);
            // A catalyst raises the base's own modifier too (ModEffectStats has a column for each); which tags that one has is in no mods row.
            Add(row.Stats.Select(s => s.Id), mod.Values, catalyst is not null && OwnTagged.Value.GetValueOrDefault(catalyst)?.Contains(mod.Hash) == true ? quality : 0);
        }
        foreach (var mod in item.Mods ?? [])
        {
            var row = Of(mod.Hash);
            int more = catalyst is not null && row.Tags.Contains(catalyst) ? quality : 0;
            foreach (var (stat, tags, kind) in Effects)
                if (kind is null ? tags.Any(row.Tags.Contains) : row.Kind == kind) more += raw.Where(s => s.First == stat).Sum(s => s.Second);
            Add(row.Stats, mod.Values, more);
        }
        foreach (var mod in item.Craft?.Enchants ?? []) Add(Of(mod.Hash).Stats, mod.Values, 0);
        // "{0}% increased effect of Socketed Augment Items": the part of a point is lost.
        int augments = all.Where(s => s.Item1 == "local_socketed_items_effect_+%").Sum(s => s.Item2);
        bool martial = type.Weapon is not null, armour = type.Armour is not null || type.Block is not null;
        foreach (uint hash in item.Craft?.Sockets ?? [])
            if (hash != 0 && ItemWorldPoe2.Types.Values.First(t => t.Hash == hash).Socketable is { } rune)
                foreach (var stat in rune.Effects.Where(e => e.ItemClasses.Contains(type.ItemClass ?? -1) || e.Category == "All" || e.Category is "Martial Weapon" or "Martial Or Caster Weapon" or "Martial Weapon Wand or Staff" && martial
                    || e.Category == "Armour" && armour).SelectMany(e => e.Stats))
                    all.Add((stat.Id, stat.Fixed ? stat.Value : stat.Value + stat.Value * augments / 100));
        return all;
    }

    public static Dictionary<string, int> Sum(IEnumerable<(string Id, int Value)> lines) => lines.GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.Sum(l => l.Value));

    /// <summary>What the piece itself is, by the client's single precision: quality × increases × (base + flat), half a point added and the
    /// rest cut off (0x142b5b420, a weapon's 0x142b52ee0).</summary>
    public static int Client(int flat, int quality, int increased) =>
        Math.Max(0, (int)((float)((float)((float)(quality * 0.01f) + 1f) * (float)((float)(increased * 0.01f) + 1f)) * (float)flat + 0.5f));

    public sealed record Piece(int Armour, int Evasion, int Shield, int Ward, int Block, int Spirit, Hands? Weapon);

    /// <summary>Per type (physical, fire, cold, lightning, chaos) the least and the most, the attack's and the reload's time, the critical chance.</summary>
    public sealed record Hands((int Min, int Max)[] Damage, int AttackMs, int ReloadMs, int Critical)
    {
        public int Minimum => Damage.Sum(d => d.Min);
        public int Maximum => Damage.Sum(d => d.Max);
        public override string ToString() => $"{string.Join(" ", Damage)} in {AttackMs} ms, {ReloadMs} ms, critical {Critical}";
    }
    public static readonly string[] Kinds = ["physical", "fire", "cold", "lightning", "chaos"];

    public static Piece Made(SavedItem item, Poe2Items.ItemType type, IReadOnlyDictionary<string, int> s, bool catalysed = false)
    {
        int Get(string id) => s.GetValueOrDefault(id);
        int quality = catalysed || item.Craft?.QualityType is > 0 ? 0 : item.Craft?.Quality ?? 0;
        int all = Get("local_armour_and_evasion_and_energy_shield_+%");
        var a = type.Armour;
        int armour = a is null ? 0 : Client(a.Armour + Get("local_base_physical_damage_reduction_rating"), quality,
                Get("local_physical_damage_reduction_rating_+%") + Get("local_armour_and_evasion_+%") + Get("local_armour_and_energy_shield_+%") + all),
            evasion = a is null ? 0 : Client(a.Evasion + Get("local_base_evasion_rating"), quality,
                Get("local_evasion_rating_+%") + Get("local_armour_and_evasion_+%") + Get("local_evasion_and_energy_shield_+%") + all),
            shield = a is null ? 0 : Client(a.EnergyShield + Get("local_energy_shield"), quality,
                Get("local_energy_shield_+%") + Get("local_armour_and_energy_shield_+%") + Get("local_evasion_and_energy_shield_+%") + all),
            ward = a is null ? 0 : Client(a.Ward + Get("local_ward"), quality, Get("local_ward_+%"));
        int block = type.Block is int b ? (b + Get("local_additional_block_chance_%")) * (100 + Get("local_block_chance_+%")) / 100 : 0;
        int spirit = type.Spirit is int sp ? Client(sp + Get("local_spirit"), 0, Get("local_spirit_+%")) : 0;
        if (type.Weapon is not { } w) return new(armour, evasion, shield, ward, block, spirit, null);
        int Hidden(string kind) => Get($"local_weapon_implicit_hidden_%_base_damage_is_{kind}");
        int left = 100 - Kinds.Skip(1).Sum(Hidden);
        (int, int) Damage(string kind)
        {
            int End(int own, string end) => kind == "physical"
                ? Client(own * left / 100 + Get($"local_{end}_added_physical_damage"), quality, Get("local_physical_damage_+%"))
                : own * Hidden(kind) / 100 + Get($"local_weapon_implicit_hidden_added_{end}_{kind}_damage") + Get($"local_{end}_added_{kind}_damage");
            return (End(w.MinimumDamage, "minimum"), End(w.MaximumDamage, "maximum"));
        }
        int Time(int ms, int faster) => (int)((float)ms / (float)((float)(faster * 0.01f) + 1f));     // 0x142b533e0, 0x142b53480
        return new(armour, evasion, shield, ward, block, spirit, new([.. Kinds.Select(Damage)], Time(w.AttackMs, Get("local_attack_speed_+%")),
            Time(w.ReloadMs, Get("local_attack_speed_+%") + Get("local_reload_speed_+%")), (w.Critical + Get("local_critical_strike_chance")) * (100 + Get("local_critical_strike_chance_+%")) / 100));
    }

    // ---- the items ----

    /// <summary>A base of every kind the modifier pools tell apart: one for each class and set of tags, the highest of each.</summary>
    public static IReadOnlyList<Poe2Items.ItemType> Bases(Func<Poe2Items.ItemType, bool> of) => [.. ItemWorldPoe2.Types.Values
        .Where(t => Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components) && of(t))
        .GroupBy(t => (t.ClassName, string.Join(",", (t.Tags ?? []).Order(StringComparer.Ordinal)))).Select(g => g.OrderBy(t => (t.Implicits ?? []).Any(i => i.Stats.Any(s => s.Id.Contains("fixes_allowed")))).ThenByDescending(t => t.DropLevel).ThenBy(t => t.Row).First())
        .OrderBy(t => t.ClassName, StringComparer.Ordinal).ThenBy(t => t.Row)];

    /// <summary>Whether the pool of the modifier lets a player have it on this base: by weight, by an essence, or as a corruption.</summary>
    public static bool Takes(Poe2ModTable.Mod mod, Poe2Items.ItemType type) => Poe2ModTable.Weight(mod, Poe2ModTable.TagsOf(type)) > 0
        || mod.Essences?.Any(e => e.Classes.Contains(type.ClassName ?? "")) == true;

    /// <summary>Of each ladder of the pool that the base can have, the lowest and the highest rung.</summary>
    public static List<Poe2ModTable.Mod> Rungs(Poe2Items.ItemType type, params string[] sources)
    {
        int domain = Poe2ModTable.DomainOf(type);
        return [.. ItemWorldPoe2.Mods.Mods.Where(m => sources.Contains(m.Source) && m.Stats.Count > 0 && (m.Domain == domain || m.Domain == Poe2ModTable.DesecratedDomain && domain == Poe2ModTable.ItemDomain) && Takes(m, type))
            .GroupBy(m => (m.Source, m.Kind, m.Type, string.Join(",", m.Families), string.Join(",", m.Stats.Select(s => s.Id))))
            .SelectMany(g => new[] { g.MinBy(m => m.Level)!, g.MaxBy(m => m.Level)! }).Distinct()];
    }

    public static string FamilyOf(Poe2ModTable.Mod m) => $"{m.Source} {m.Kind} {string.Join("+", m.Families)}: {string.Join(", ", m.Stats.Select(s => s.Id))}";

    static ItemMod Rolled(Poe2ModTable.Mod mod, Random random, int part) => new(mod.Kind == Poe2ModTable.Corrupted ? ModSection.Enchant : ModSection.Explicit, mod.Hash,
        [.. mod.Stats.Select(s => part switch { 0 => s.Min, 1 => s.Max, _ => random.Next(s.Min, s.Max + 1) })]);

    /// <summary>Rares of the base that together have every one of the modifiers: each starts from one still missing, and the server's rules
    /// roll the others beside it, the missing ones first, up to the class's limits.</summary>
    public static IEnumerable<Item> Covering(Poe2Items.ItemType type, IEnumerable<Poe2ModTable.Mod> wanted, Random random, ItemRarity rarity = ItemRarity.Rare)
    {
        var missing = wanted.OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
        var open = missing.Select(m => m.Hash).ToHashSet();
        while (missing.Count > 0)
        {
            var first = missing[random.Next(missing.Count)];
            missing.RemoveAll(m => m.Hash == first.Hash);
            open.Remove(first.Hash);
            var item = Poe2Items.Create(type, random: random) with { Rarity = rarity, ItemLevel = (byte)Math.Max(first.Level, random.Next(1, 101)) };
            item = item with { Mods = [.. item.Mods, Rolled(first, random, random.Next(3))] };
            // Once with those still missing, then with whatever the rules give.
            foreach (bool any in new[] { false, true })
                while (ItemWorldPoe2.Mods.RollAffix(item, type, random, any ? null : new(Filter: m => open.Contains(m.Hash))) is { } next)
                {
                    if (missing.Find(m => m.Hash == next.Hash) is { } found) { missing.RemoveAll(m => m.Hash == found.Hash); open.Remove(found.Hash); next = Rolled(found, random, random.Next(3)); }
                    item = item with { Mods = [.. item.Mods, next] };
                }
            yield return item;
        }
    }

    /// <summary>The modifiers of the base's pools that its rares have to cover, and those rares: made once for all tests.</summary>
    public static (List<Poe2ModTable.Mod> Wanted, List<Item> Items) Rares(Poe2Items.ItemType type) => Made100.GetOrAdd(type.Row, _ => new(() =>
    {
        var wanted = Rungs(type, Poe2ModTable.Regular, Poe2ModTable.Essence, Poe2ModTable.Desecrated, Poe2ModTable.CorruptedPool);
        return (wanted, Covering(type, wanted, new Random(type.Row)).ToList());
    })).Value;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Lazy<(List<Poe2ModTable.Mod>, List<Item>)>> Made100 = new();

    /// <summary>The item as a save has it, worn in its place.</summary>
    public static SavedItem Saved(Item item, Poe2Items.ItemType type, int quality = 0, IReadOnlyList<uint>? sockets = null, uint? inventory = null)
    {
        static SavedMod Mod(ItemMod m) => new(m.Hash, m.Values);
        var enchants = item.Mods.Where(m => m.Section == ModSection.Enchant).Select(Mod).ToList();
        return new(inventory ?? ItemWorldPoe2.Inventory(ItemWorldPoe2.RowOf(type)), 0, 0, type.Hash, 1, ItemLevel: item.ItemLevel, Rarity: (byte)item.Rarity, RequiredLevel: 1,
            Mods: [.. item.Mods.Where(m => m.Section == ModSection.Explicit).Select(Mod)], Implicits: [.. item.Mods.Where(m => m.Section == ModSection.Implicit).Select(Mod)],
            Craft: quality != 0 || sockets is not null || enchants.Count > 0 ? new SavedCraft(Quality: (byte)quality, Sockets: sockets, Enchants: enchants, Corrupted: enchants.Count > 0) : null);
    }

    public static string Text(SavedItem item, Poe2Items.ItemType type) => $"{type.Name} (quality {item.Craft?.Quality ?? 0}{(item.Craft?.Sockets is { } r ? $", with {string.Join(" and ", r.Select(h => ItemWorldPoe2.Types.Values.First(t => t.Hash == h).Name))}" : "")}{(item.Craft?.QualityType is > 0 and var q ? " of " + Catalysts.Value.First(c => c.Hash == q).Tag : "")}): "
        + string.Join("; ", (item.Mods ?? []).Concat(item.Craft?.Enchants ?? []).Select(m => $"{Of(m.Hash).Id} {string.Join(",", m.Values)}"));
}
