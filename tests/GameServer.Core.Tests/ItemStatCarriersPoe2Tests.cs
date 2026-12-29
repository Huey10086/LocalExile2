using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>The way in: every global stat of every mod, implicit, unique and rune is in the player's stats with its rolled
/// value as soon as the item is on, and gone as soon as it is off. What the stat then does is measured elsewhere.</summary>
[Collection(SharedState.Name)]
public class ItemStatCarriersPoe2Tests(ITestOutputHelper output) : SharedState
{
    // The stats of what is worn, by both of the server's bags and by the character sheet's.
    static Dictionary<string, int> Of(InstanceSessionPoe2 s) => s.CombatStats(1).Where(p => p.Value != 0).ToDictionary(p => p.Key, p => p.Value);

    static bool Local(string id) => id.StartsWith("local_", StringComparison.Ordinal);

    // Puts the item on and off at one moment; what is wrong, or null.
    static string? Check(string what, Poe2Items.ItemType type, SavedItem item, IEnumerable<(string Id, int Value)> stats)
    {
        byte row = ItemWorldPoe2.RowOf(type);
        // A quiver needs its bow; the bow is plain, so it adds nothing global.
        SavedItem[] items = type.ClassName == "Quiver"
            ? [ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Bow")) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) }, item] : [item];
        var s = ItemWorldPoe2.World(items);
        var before = Of(s);
        if (!ItemWorldPoe2.PutOn(s, type.Hash, row, 1)) return $"{what}: not worn on {type.Name}, {s.MainInventory.Count} left, worn {string.Join(",", s.Worn.Where(w => w.Value.Count > 0).Select(w => w.Key))}";
        var expected = new Dictionary<string, int>(before);
        foreach (var (id, value) in stats) if (!Local(id)) expected[id] = expected.GetValueOrDefault(id) + value;
            // A piece's own slot is one of the wearer's (WornGlobalStats).
            else if (id == "local_item_additional_skill_slots") expected["num_additional_skill_slots"] = expected.GetValueOrDefault("num_additional_skill_slots") + value;
            // "-1 to all Attributes per Level", for the 99 levels after the first.
            else if (id == "local_all_attributes_-_per_level") expected["additional_all_attributes"] = expected.GetValueOrDefault("additional_all_attributes") - 99 * value;
        // Mageblood's lines are numbers of the legacies it gives (UniqueFlasksPoe2Tests has their values); this one has four of a kind.
        if (stats.Where(s => s.Id.StartsWith("local_unique_mages_legacy_", StringComparison.Ordinal)).ToList() is [(_, var legacy), _, _, _, (_, var each)])
            foreach (var (id, value) in legacy == 1 ? [("base_chaos_damage_resistance_%", 45)]
                : new[] { ("base_lightning_damage_resistance_%", 60), ("base_maximum_lightning_damage_resistance_%", 5) })
                expected[id] = expected.GetValueOrDefault(id) + value * (100 + 3 * each) / 100;
        // "Players possessed by the Spirit Of The Boar Gain 20% of Damage as Extra Physical Damage, 50% increased Magnitude of Bleeding you inflict
        // and have 8% reduced damage taken" (KeywordPopups SpiritOfTheBoarPossessedPlayer): for as long as Edyrn's Tusks are worn.
        if (stats.Any(s => s.Id == "has_spirit_of_the_boar_player"))
            foreach (var (id, value) in new[] { ("non_skill_base_all_damage_%_to_gain_as_physical", 20), ("base_bleeding_effect_+%", 50), ("base_damage_taken_+%", -8) })
                expected[id] = expected.GetValueOrDefault(id) + value;
        // A stat that counts while a condition holds (standing still, at full life) is in the sum of its plain counterpart too then;
        // PlayerStatCasesPoe2Tests has those.
        var also = Poe2ConditionalStats.Rows.Where(r => stats.Any(s => s.Id == r.Stat)).Select(r => r.Plain + " ")
            .Concat(InstanceSessionPoe2.SumsOfSums.Where(p => stats.Any(s => s.Id == p.Key)).Select(p => p.Value + " ")).ToList();   // and one that adds a sum to another
        var wrong = Differences(expected, Of(s)).Concat(Differences(expected, s.PlayerStatBag())).Distinct()
            .Where(d => !also.Any(a => d.StartsWith(a, StringComparison.Ordinal))).ToList();
        ItemWorldPoe2.TakeOff(s, row, 1);
        var left = Differences(before, Of(s)).ToList();
        return wrong.Count > 0 ? $"{what} on {type.Name}: {string.Join("; ", wrong)}" : left.Count > 0 ? $"{what} off {type.Name}: {string.Join("; ", left)}" : null;

        static IEnumerable<string> Differences(Dictionary<string, int> expected, Dictionary<string, int> actual) => expected.Keys.Union(actual.Keys)
            .Where(k => expected.GetValueOrDefault(k) != actual.GetValueOrDefault(k)).Select(k => $"{k} {actual.GetValueOrDefault(k)} instead of {expected.GetValueOrDefault(k)}");
    }

    void Assert_(List<string> faults, int checkedCount, int least)
    {
        foreach (var f in faults) output.WriteLine(f);
        output.WriteLine($"{checkedCount} checked");
        Assert.True(faults.Count == 0, $"{faults.Count} of {checkedCount}: {string.Join("\n", faults.Take(40))}");
        Assert.True(checkedCount >= least, $"only {checkedCount} checked");
    }

    [Theory]
    [InParts(4)]
    [Trait("Speed", "Slow")]
    public void Every_affix_and_corruption_of_equipment(int part, int parts)
    {
        if (!ItemWorldPoe2.Ready) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var bases = ItemWorldPoe2.Types.Values.Where(t => Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components) && t.Implicits is not { Length: > 0 })
            .GroupBy(t => string.Join(",", t.Tags ?? [])).Select(g => g.First()).ToList();
        var anyBase = ItemWorldPoe2.Types.Values.Where(t => Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components)).ToList();
        var faults = new List<string>();
        int n = 0;
        foreach (var mod in InPartsAttribute.Of(ItemWorldPoe2.Mods.Mods.Where(m => m.Domain is Poe2ModTable.ItemDomain or Poe2ModTable.DesecratedDomain && m.Stats.Count > 0), part, parts))
        {
            bool Takes(Poe2Items.ItemType t) => mod.SpawnWeights.FirstOrDefault(w => w.Tag == "default" || t.Tags?.Contains(w.Tag) == true).Weight > 0
                || mod.Essences?.Any(e => e.Classes.Contains(t.ClassName)) == true;
            // A mod nothing rolls (a corruption's upgrade, a weightless one) goes on a ring: the way in is the same.
            var type = bases.FirstOrDefault(Takes) ?? ItemWorldPoe2.Plain("Body Armour");
            foreach (bool high in new[] { false, true })
            {
                var values = mod.Stats.Select(s => high ? s.Max : s.Min).ToList();
                n++;
                if (Check($"{mod.Id} ({(high ? "highest" : "lowest")})", type, ItemWorldPoe2.Item(type, [new(mod.Hash, values)]), mod.Stats.Select((s, i) => (s.Id, values[i]))) is { } fault) faults.Add(fault);
            }
        }
        Assert_(faults, n, 1);
        if (InPartsAttribute.Together(nameof(Every_affix_and_corruption_of_equipment), part, parts, n) is { } all) Assert.True(all[0] >= 3000, $"only {all[0]} checked");
    }

    [Fact]
    public void Every_implicit_of_a_base()
    {
        if (!ItemWorldPoe2.Ready) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new List<string>();
        var done = new HashSet<ushort>();
        int n = 0;
        foreach (var type in ItemWorldPoe2.Types.Values.Where(t => Poe2Items.IsGearBase(t) && Item.CanSerialize(t.Components) && t.Implicits is { Length: > 0 }))
        {
            if (type.Implicits!.All(i => !done.Add(i.Hash))) continue;
            foreach (bool high in new[] { false, true })
            {
                var implicits = type.Implicits!.Select(m => new SavedMod(m.Hash, [.. m.Stats.Select(s => high ? s.Max : s.Min)])).ToList();
                n++;
                if (Check($"{string.Join("+", type.Implicits!.Select(i => i.Id))} ({(high ? "highest" : "lowest")})", type, ItemWorldPoe2.Item(type, implicits: implicits),
                    type.Implicits!.SelectMany(m => m.Stats.Select(s => (s.Id, high ? s.Max : s.Min)))) is { } fault) faults.Add(fault);
            }
        }
        Assert_(faults, n, 100);
    }

    [Fact]
    public void Every_unique()
    {
        if (!ItemWorldPoe2.Ready) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new List<string>();
        int n = 0;
        foreach (var unique in ItemWorldPoe2.Uniques.All)
        {
            // Without a name word this client does not have the unique (it cannot drop or be saved).
            if (unique.Word is null || !ItemWorldPoe2.Types.TryGetValue(unique.Base, out var type) || ItemWorldPoe2.RowOf(type) == 0xff || !Item.CanSerialize(type.Components)) continue;
            foreach (bool high in new[] { false, true })
            {
                SavedMod Saved(Poe2Uniques.UniqueMod m) => new(m.Hash, [.. m.Stats.Select(s => high ? s.Max : s.Min)]);
                n++;
                if (Check($"{unique.Name} ({(high ? "highest" : "lowest")})", type, ItemWorldPoe2.Item(type, unique.Mods.Where(m => !m.Implicit).Select(Saved),
                    unique.Mods.Where(m => m.Implicit).Select(Saved), unique: true, word: unique.Word),
                    unique.Mods.SelectMany(m => m.Stats.Select(s => (s.Id, high ? s.Max : s.Min)))) is { } fault) faults.Add(fault);
            }
        }
        Assert_(faults, n, 700);
    }

    [Theory]
    [InParts(3)]
    public void Every_rune_soul_core_and_idol_in_every_kind_of_item_it_is_for(int part, int parts)
    {
        if (!ItemWorldPoe2.Ready) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var hosts = ItemWorldPoe2.Types.Values.Where(t => Poe2Items.IsGeneralGearBase(t) && Item.CanSerialize(t.Components)
            && t.Components.Contains("Sockets")).GroupBy(t => t.ItemClass).Select(g => g.OrderBy(t => t.Implicits?.Length ?? 0).First()).ToList();
        var faults = new List<string>();
        int n = 0;
        foreach (var rune in ItemWorldPoe2.Types.Values.Where(t => t.Socketable is not null))
            foreach (var host in hosts)
            {
                // Every category that has the item: by its class, or by the kind of the broad ones that list none.
                bool martial = host.Weapon is not null, armour = host.Armour is not null || host.Block is not null;
                var effects = rune.Socketable!.Effects.Where(e => e.ItemClasses.Contains(host.ItemClass ?? -1) || e.Category == "All"
                    || e.Category == "Martial Weapon" && martial || e.Category == "Armour" && armour).ToList();
                if (effects.Count == 0) continue;
                if (n++ % parts != part) continue;       // the count is of the whole list
                if (Check($"{rune.Name} as {string.Join(" and ", effects.Select(e => e.Category))}", host, ItemWorldPoe2.Item(host, sockets: [rune.Hash]),
                    effects.SelectMany(e => e.Stats).Select(s => (s.Id, s.Value))) is { } fault) faults.Add(fault);
            }
        Assert_(faults, n, 1000);
    }
}
