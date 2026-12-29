using System.Collections.Concurrent;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>Rares with all their modifiers, as a player wears them (three prefixes and three suffixes where the class has them): every
/// one counts, once, with its rolled value. The items come from the server's own rolls, what they have to give from
/// <see cref="WholeItemsPoe2"/>. What a single stat then does is measured by the tests that poe2-gear-stats.md names.</summary>
[Collection(SharedState.Name)]
public class WholeItemsPoe2Tests(ITestOutputHelper output) : SharedState
{
    static bool Off => !ItemWorldPoe2.Ready;
    static bool Worn(Poe2Items.ItemType t) => ItemWorldPoe2.RowOf(t) != 0xff;
    static bool Local(string id) => id.StartsWith("local_", StringComparison.Ordinal);

    // A quiver needs its bow; it is plain and adds nothing global.
    static SavedItem[] With(SavedItem item, Poe2Items.ItemType type) => type.ClassName == "Quiver"
        ? [ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Bow")) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) }, item] : [item];

    static IEnumerable<string> Differences(IReadOnlyDictionary<string, int> expected, IReadOnlyDictionary<string, int> actual) => expected.Keys.Union(actual.Keys)
        .Where(k => expected.GetValueOrDefault(k) != actual.GetValueOrDefault(k)).Select(k => $"{k} {actual.GetValueOrDefault(k)} instead of {expected.GetValueOrDefault(k)}");

    // The character without the item, and the types: the same for all.
    static readonly ConcurrentDictionary<bool, IReadOnlyDictionary<string, int>> Before = new();
    static readonly Lazy<Dictionary<uint, Poe2Items.ItemType>> ByHash = new(() => ItemWorldPoe2.Types.Values.DistinctBy(t => t.Hash).ToDictionary(t => t.Hash));

    // What is wrong with the worn item, or nothing.
    internal static string? Check(SavedItem item, Poe2Items.ItemType type)
    {
        var s = ItemWorldPoe2.World(With(item, type));
        var before = Before.GetOrAdd(type.ClassName == "Quiver", _ => ItemWorldPoe2.World([.. With(item, type).SkipLast(1)]).PlayerStatBag());
        if (!s.Worn[ItemWorldPoe2.RowOf(type)].Any(e => e.Item.TypeHash == type.Hash)) return "not worn";
        var sums = WholeItemsPoe2.Sum(WholeItemsPoe2.Lines(item, type));
        var expected = new Dictionary<string, int>(before);
        foreach (var (id, value) in sums) if (!Local(id)) expected[id] = expected.GetValueOrDefault(id) + value;
        var wrong = Differences(expected, s.PlayerStatBag()).ToList();
        // The item's own values, and each other local stat where the fights ask for it.
        var piece = WholeItemsPoe2.Made(item, type, sums);
        var worn = s.Worn[ItemWorldPoe2.RowOf(type)].First().Item;
        var (mods, uniques, types) = (ItemWorldPoe2.Mods, Poe2Uniques.Current, ByHash.Value);
        var weapon = Poe2ItemProperties.Weapon(worn, type, mods, uniques, types);
        var made = Poe2ItemProperties.Defences(worn, type, mods, uniques, types);
        var actual = new WholeItemsPoe2.Piece(made.Armour, made.Evasion, made.EnergyShield, Poe2ItemProperties.Ward(worn, type, mods, uniques, types),
            Poe2ItemProperties.Block(worn, type, mods, uniques, types), Poe2ItemProperties.Spirit(worn, type, mods, uniques, types), null);
        if (actual != piece with { Weapon = null }) wrong.Add($"{actual} instead of {piece}");
        if (piece.Weapon is { } w)
        {
            var hands = new WholeItemsPoe2.Hands([(weapon!.PhysicalMinimum, weapon.PhysicalMaximum), (weapon.FireMinimum, weapon.FireMaximum), (weapon.ColdMinimum, weapon.ColdMaximum),
                (weapon.LightningMinimum, weapon.LightningMaximum), (weapon.ChaosMinimum, weapon.ChaosMaximum)], weapon.AttackMs, weapon.ReloadMs, weapon.Critical);
            if (hands.ToString() != w.ToString()) wrong.Add($"{hands} instead of {w}");
        }
        byte row = ItemWorldPoe2.RowOf(type);
        foreach (var (id, value) in sums)
            if (Local(id) && (int)WornStats.Call(s, "WeaponLocal", row, id)! is var own && own != value) wrong.Add($"{id} of the item {own} instead of {value}");
        return wrong.Count == 0 ? null : string.Join("; ", wrong);
    }

    void Report(ConcurrentBag<string> faults, int n)
    {
        output.WriteLine($"{n} items");
        Assert.True(faults.IsEmpty, $"{faults.Count} of {n}:\n{string.Join("\n", faults.Order(StringComparer.Ordinal).Take(60))}");
    }

    // A half can fall on either side in the client's single precision (0x142b5b420, 0x142b533e0): 31.5 is 31, 0.6 s at 20 % more is 0.499.
    [Theory]
    [InlineData(30, 5, 31)]
    [InlineData(10, 5, 11)]
    [InlineData(100, 20, 120)]
    public void An_items_own_values_are_rounded_as_the_client_rounds_them(int armour, int increased, int expected)
    {
        if (Off) return;
        var made = ItemWorldPoe2.Plain("Belt") with { Armour = new(armour, 0, 0, 0, 0) };
        var item = new Item(made.Hash, ["Mods"], 0) { Mods = [new(ModSection.Explicit, ItemWorldPoe2.With(("local_physical_damage_reduction_rating_+%", increased)).Hash, [increased])] };
        Assert.Equal(expected, Poe2ItemProperties.Defences(item, made, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques, null).Armour);
        Assert.Equal(expected, WholeItemsPoe2.Client(armour, 0, increased));
    }

    // "{0}% increased Explicit Resistance Modifier magnitudes" (ModEffectStats row 29) and "... Cold Modifier magnitudes" (row 18).
    [Fact]
    public void A_modifier_that_raises_the_others_of_its_tag_does_so()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var ring = ItemWorldPoe2.Plain("Ring");
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(ring, [ItemWorldPoe2.Mod("AlloyEffectOfResistanceMods1", 30), ItemWorldPoe2.Mod("ColdResist3", 18), ItemWorldPoe2.Mod("Strength3", 16)])
            with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Ring1Row) }]).PlayerStatBag();
        Assert.Equal((23, 16, 30), (s["base_cold_damage_resistance_%"], s["additional_strength"], s["heist_enchantment_resistance_mod_effect_+%"]));
    }

    // The runes that let an item roll the modifiers of an influence, and the one that gives it a fourth suffix.
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("RuneWarpingTimeInfluence", "Boots", "chronomancy")]
    [InlineData("RuneWarpingSoulInfluence", "Body Armour", "soul")]
    [InlineData("RuneWarpingBerserkerInfluence", "Helmet", "berserking")]
    [InlineData("RuneWarpingMarksmanInfluence", "Gloves", "marksman")]
    [InlineData("RuneWarpingDecayInfluence", "Gloves", "decay")]
    [InlineData("RuneWarpingDestructionInfluence", "Bow", "destruction")]
    public void A_warping_rune_lets_its_item_roll_the_modifiers_of_its_influence(string rune, string className, string tag)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        uint hash = ItemWorldPoe2.Types.Values.First(t => t.Id == "Metadata/Items/SoulCores/" + rune).Hash;
        var seen = new HashSet<ushort>();
        var faults = new ConcurrentBag<string>();
        foreach (var type in WholeItemsPoe2.Bases(t => t.ClassName == className)) Influenced(type, hash, tag, seen, faults);
        var all = ItemWorldPoe2.Mods.Mods.Where(m => m.SpawnWeights.Any(w => w.Tag == tag && w.Weight > 0)).Select(m => m.Id);
        Assert.Equal(all.Order(StringComparer.Ordinal), ItemWorldPoe2.Mods.Mods.Where(m => seen.Contains(m.Hash)).Select(m => m.Id).Order(StringComparer.Ordinal));
        Report(faults, seen.Count);
    }

    static void Influenced(Poe2Items.ItemType type, uint hash, string tag, HashSet<ushort> seen, ConcurrentBag<string> faults)
    {
        var plain = Poe2Items.Create(type, random: new Random(1)) with { Rarity = ItemRarity.Rare, ItemLevel = 100 };
        var warped = plain with { Sockets = [new(Poe2Crafting.AugmentSocketColour) { Gem = new Item(hash, ["Base"], 0) }] };
        var own = ItemWorldPoe2.Mods.Mods.Where(m => m.SpawnWeights.Any(w => w.Tag == tag && w.Weight > 0) && Poe2ModTable.Weight(m, Poe2ModTable.TagsOf(warped, type)) > 0).ToList();
        var hashes = own.Select(m => m.Hash).ToHashSet();
        var options = new Poe2ModTable.ModRollOptions(Filter: m => hashes.Contains(m.Hash));
        Assert.Null(ItemWorldPoe2.Mods.RollAffix(plain, type, new Random(1), options));
        foreach (var mod in own)
        {
            var item = plain;
            // Rolled on the item with the rune, worn with it, every one of its modifiers once.
            for (var next = ItemWorldPoe2.Mods.RollAffix(warped, type, new Random(mod.Hash), new(Filter: m => m.Hash == mod.Hash)); next is not null;
                next = ItemWorldPoe2.Mods.RollAffix(warped with { Mods = item.Mods }, type, new Random(mod.Hash + item.Mods.Count), options))
            {
                if (item == plain) Assert.Equal(mod.Hash, next.Hash);
                item = item with { Mods = [.. item.Mods, next] };
                seen.Add(next.Hash);
            }
            Checked(item);
            // Beside whatever else the item can have; the influence of destruction raises the others of a tag (ModEffectStats).
            bool raised = tag != "destruction";
            for (int k = 0; k < 40 && (k < 1 || !raised); k++)
            {
                var random = new Random(mod.Hash * 100 + k);
                item = plain with { Mods = [.. plain.Mods, ItemWorldPoe2.Mods.RollAffix(warped, type, random, new(Filter: m => m.Hash == mod.Hash))!] };
                while (ItemWorldPoe2.Mods.RollAffix(warped with { Mods = item.Mods }, type, random) is { } next) item = item with { Mods = [.. item.Mods, next] };
                Checked(item);
                raised |= WholeItemsPoe2.Lines(WholeItemsPoe2.Saved(item, type), type).Where(l => l.Id != "").Sum(l => (long)l.Value) != item.Mods.Sum(m => m.Values.Sum(v => (long)v));
            }
            if (!raised) faults.Add($"{mod.Id} raised nothing on {type.Name}");
        }

        void Checked(Item item)
        {
            var saved = WholeItemsPoe2.Saved(item, type, 0, [hash]);
            if (Check(saved, type) is { } fault) lock (faults) faults.Add($"{WholeItemsPoe2.Text(saved, type)}\n    {fault}");
        }
    }

    [Fact]
    public void Serles_Triumph_gives_its_item_a_fourth_suffix()
    {
        if (Off) return;
        var type = ItemWorldPoe2.Plain("Ring");
        var ring = Poe2Items.Create(type, random: new Random(1)) with { Rarity = ItemRarity.Rare, ItemLevel = 100 };
        Assert.Equal((3, 3), Poe2Currency.AffixLimits(ring, type, ItemRarity.Rare, ItemWorldPoe2.Mods));
        var more = ring with { Sockets = [new(Poe2Crafting.AugmentSocketColour) { Gem = new Item(Poe2ModTable.AdditionalSuffixRune, ["Base"], 0) }] };
        Assert.Equal((3, 4), Poe2Currency.AffixLimits(more, type, ItemRarity.Rare, ItemWorldPoe2.Mods));
        Assert.Equal(7, ItemWorldPoe2.Mods.RollAffixes(more, type, ItemRarity.Rare, 9, new Random(1)).Count);
        Assert.Equal(Poe2ModTable.AdditionalSuffixRune, ItemWorldPoe2.Types.Values.First(t => t.Id == "Metadata/Items/SoulCores/RuneWarpingAdditionalSuffix").Hash);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InParts(8)]
    public void Every_modifier_of_a_rare_counts_once(int part, int parts)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var every = WholeItemsPoe2.Bases(Worn).ToList();
        // Weapons, armour, and the rest are all there.
        Assert.Equal(3, every.Select(t => t.Weapon is not null || t.ClassName is "Wand" or "Staff" or "Sceptre" ? "weapons" : t.Armour is not null ? "armour" : "the rest").Distinct().Count());
        var bases = InPartsAttribute.Of(every, part, parts);
        var faults = new ConcurrentBag<string>();
        var table = new ConcurrentBag<string>();
        int n = 0, full = 0;
        Parallel.ForEach(bases, new ParallelOptions { MaxDegreeOfParallelism = 8 }, type =>
        {
            var random = new Random(type.Row);
            var (wanted, rares) = WholeItemsPoe2.Rares(type);
            var seen = new HashSet<ushort>();
            int items = 0;
            foreach (var item in rares)
            {
                int quality = random.Next(3) switch { 0 => 0, 1 => 20, _ => random.Next(1, 20) };
                if (!item.Components.Contains("Quality")) quality = 0;
                var saved = WholeItemsPoe2.Saved(item, type, quality);
                items++;
                Interlocked.Increment(ref n);
                if (saved.Mods!.Count == 6) Interlocked.Increment(ref full);
                seen.UnionWith(item.Mods.Select(m => m.Hash));
                if (Check(saved, type) is { } fault) faults.Add($"{WholeItemsPoe2.Text(saved, type)}\n    {fault}");
            }
            if (wanted.FirstOrDefault(m => !seen.Contains(m.Hash)) is { } never) faults.Add($"{type.Name}: {never.Id} on no item");
            table.Add($"{type.ClassName}\t{type.Name}\t{items}\t{wanted.Select(WholeItemsPoe2.FamilyOf).Distinct().Count()}\t{wanted.Count}");
        });
        foreach (string line in table.Order(StringComparer.Ordinal)) output.WriteLine(line);
        output.WriteLine($"{full} of {n} with six modifiers");
        Report(faults, n);
    }
}
