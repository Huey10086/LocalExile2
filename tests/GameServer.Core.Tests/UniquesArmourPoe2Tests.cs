using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;
using Xunit.Abstractions;

namespace GameServer.Core.Tests;

/// <summary>The unique helmets, body armours, gloves and boots as items (scripts/re/poe2/unique_coverage.py names this class), and
/// gloves worn as Fists of Stone. What their stats do is measured by the tests the mark files name.</summary>
[Collection(SharedState.Name)]
public class UniquesArmourPoe2Tests(ITestOutputHelper output) : SharedState
{
    static bool Off => !ItemWorldPoe2.Ready;

    static IEnumerable<(Poe2Uniques.Unique Unique, Poe2Items.ItemType Type)> Armour() => ItemWorldPoe2.Uniques.All
        .Where(u => u.Word is not null && ItemWorldPoe2.Types.GetValueOrDefault(u.Base)?.ClassName is "Helmet" or "Body Armour" or "Gloves" or "Boots")
        .Select(u => (u, ItemWorldPoe2.Types[u.Base]));

    // An item as the save has it, without where it lies.
    static string Saved(SavedItem i) => System.Text.Json.JsonSerializer.Serialize(i with { InventoryId = 0, X = 0, Y = 0 });

    // The item as made for a drop, put into a character's inventory by way of its save.
    internal static SavedItem Made(Poe2Uniques.Unique unique, Poe2Items.ItemType type, double roll)
    {
        var made = ItemWorldPoe2.Uniques.Create(unique, ItemWorldPoe2.Types, new ItemWorldPoe2.Always(roll), unique.Level)!;
        static List<SavedMod> Of(Item i, ModSection section) => [.. i.Mods.Where(m => m.Section == section).Select(m => new SavedMod(m.Hash, [.. m.Values]))];
        return ItemWorldPoe2.Item(type, Of(made, ModSection.Explicit), Of(made, ModSection.Implicit), unique: true, level: made.RequiredLevel ?? 1, word: unique.Word);
    }

    [Fact]
    public void Every_unique_armour_is_made_worn_taken_off_and_saved()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var faults = new List<string>();
        int n = 0;
        foreach (var (unique, type) in Armour())
            foreach (double roll in new[] { 0, 0.999999 })
            {
                n++;
                var item = Made(unique, type, roll);
                if (item.Mods!.Count + item.Implicits!.Count < unique.Mods.Length) { faults.Add($"{unique.Name}: {item.Mods.Count} mods made"); continue; }
                byte row = ItemWorldPoe2.RowOf(type);
                var s = ItemWorldPoe2.World([item]);
                if (Saved(s.SavedItems.Single()) is var before && !ItemWorldPoe2.PutOn(s, type.Hash, row, 1)) { faults.Add($"{unique.Name}: not worn"); continue; }
                _ = s.Worn[row].Single().Item.Wire();
                var worn = s.SavedItems.Single();
                if (worn.InventoryId != ItemWorldPoe2.Inventory(row) || Saved(worn) != before) faults.Add($"{unique.Name}: saved as {Saved(worn)} instead of {before}");
                // The character comes back with it on, and takes it off.
                var again = ItemWorldPoe2.World([worn]);
                if (again.Worn[row].Count != 1) { faults.Add($"{unique.Name}: not worn again"); continue; }
                if (!again.CombatStats(1).OrderBy(p => p.Key).SequenceEqual(s.CombatStats(1).OrderBy(p => p.Key))) faults.Add($"{unique.Name}: other stats after the save");
                ItemWorldPoe2.TakeOff(again, row, 1);
                if (again.Worn[row].Count != 0 || Saved(again.SavedItems.Single()) != before) faults.Add($"{unique.Name}: off as {Saved(again.SavedItems.Single())}");
            }
        output.WriteLine($"{n} checked");
        Assert.True(faults.Count == 0, string.Join("\n", faults.Take(30)));
        Assert.True(n >= 380, $"only {n} checked");
    }

    static Item Gloves(InstanceSessionPoe2 s) => s.Worn[Poe2Equipment.GlovesRow].Single().Item;
    static int Stat(InstanceSessionPoe2 s, string id) => s.CombatStats(1).GetValueOrDefault(id);

    [Fact]
    public void Gloves_are_fists_of_stone_while_worn_with_the_passive_alone()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var type = ItemWorldPoe2.Plain("Gloves");
        var strength = ItemWorldPoe2.Mods.ById("Strength1")!;
        var gloves = ItemWorldPoe2.Item(type, [new(strength.Hash, [strength.Stats[0].Min])], quality: 20, level: 60);

        var plain = ItemWorldPoe2.World([gloves]);
        Assert.True(ItemWorldPoe2.PutOn(plain, type.Hash, Poe2Equipment.GlovesRow, 1));
        Assert.Null(Gloves(plain).Original);

        var s = ItemWorldPoe2.World([gloves], node: ItemWorldPoe2.WayOfTheStonefist);
        Assert.False(ItemWorldPoe2.PutOn(s, type.Hash, Poe2Equipment.GlovesRow, 1));   // what is worn is another type
        var worn = Gloves(s);
        Assert.Equal((2618240272u, type.Hash, 1), (worn.TypeHash, worn.Original!.TypeHash, worn.RequiredLevel));
        // Strength1 is HandWrapsStrength1 there: area of effect of attacks, and the lowest roll stays the lowest.
        Assert.Contains(worn.Mods, m => m.Hash == strength.Wraps!.Hash && m.Values.SequenceEqual(strength.Wraps.Stats.Select(x => x.Min)));
        Assert.DoesNotContain(worn.Mods, m => m.Hash == strength.Hash);
        Assert.Equal(strength.Wraps!.Stats[0].Min, Stat(s, strength.Wraps.Stats[0].Id));
        // Level 100: 3 x 100 / 2 evasion rating and 1 x 100 / 2 energy shield, with 20 % quality.
        Assert.Equal((0, 180, 60), Poe2ItemProperties.Defences(worn, ItemWorldPoe2.Types[Poe2HandWraps.FistsOfStone], ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques));
        // The save has the gloves; so has the hand that takes them off.
        Assert.Equal((type.Hash, strength.Hash), (s.SavedItems.Single().TypeHash, s.SavedItems.Single().Mods!.Single().Hash));
        var again = ItemWorldPoe2.World(s.SavedItems, node: ItemWorldPoe2.WayOfTheStonefist);
        Assert.NotNull(Gloves(again).Original);
        ItemWorldPoe2.TakeOff(again, Poe2Equipment.GlovesRow, 1);
        Assert.Equal((type.Hash, null), (again.MainInventory.Single().Item.TypeHash, again.MainInventory.Single().Item.Original));
        Assert.Equal(0, Stat(again, strength.Wraps.Stats[0].Id));
    }

    // "Ignore Attribute Requirements to equip Gloves": the strongest gloves of dexterity and intelligence on a warrior, and no other piece.
    [Theory]
    [InlineData("Gloves", Poe2Equipment.GlovesRow, true)]
    [InlineData("Boots", Poe2Equipment.BootsRow, false)]
    public void Way_of_the_Stonefist_needs_no_attributes_for_gloves(string className, byte row, bool worn)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var type = ItemWorldPoe2.Types.Values.Where(t => t.ClassName == className && Poe2Items.IsGeneralGearBase(t)).OrderByDescending(t => (t.Requirements?.Dexterity ?? 0) + (t.Requirements?.Intelligence ?? 0)).ThenBy(t => t.Row).First();
        bool Counts(ushort? node)
        {
            var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type) with { InventoryId = ItemWorldPoe2.Inventory(row) }], requirements: true, node: node);
            return !((HashSet<byte>)WornStats.Call(s, "UnmetRows")!).Contains(row);
        }
        Assert.False(Counts(null));
        Assert.Equal(worn, Counts(ItemWorldPoe2.WayOfTheStonefist));
    }

    // "Has +{0} to Evasion Rating per 2 player levels", the energy shield and the runeforged ones' Runic Ward: level x value / 2, cut.
    [Theory]
    [InlineData(false, 1, 1, 0, 0)]
    [InlineData(false, 99, 148, 49, 0)]
    [InlineData(false, 100, 150, 50, 0)]
    [InlineData(true, 1, 1, 0, 0)]
    [InlineData(true, 99, 99, 49, 49)]
    [InlineData(true, 100, 100, 50, 50)]
    public void Fists_of_stone_defend_by_the_players_level(bool runeforged, int level, int evasion, int shield, int ward)
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var type = ItemWorldPoe2.Types["Metadata/Items/Armours/Gloves/FourGlovesStr1" + (runeforged ? "Verisium" : "")];
        var gloves = ItemWorldPoe2.Item(type) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.GlovesRow) };
        Assert.Null(Gloves(ItemWorldPoe2.World([gloves], level: level)).Original);
        var worn = Gloves(ItemWorldPoe2.World([gloves], level: level, node: ItemWorldPoe2.WayOfTheStonefist));
        var fists = ItemWorldPoe2.Types[runeforged ? Poe2HandWraps.Runeforged : Poe2HandWraps.FistsOfStone];
        Assert.Equal(fists.Hash, worn.TypeHash);
        Assert.Equal(level, worn.Mods.Single(m => m.Hash == fists.Implicits![0].Hash).Values[0]);
        Assert.Equal((0, evasion, shield), Poe2ItemProperties.Defences(worn, fists, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques));
        Assert.Equal(ward, Poe2ItemProperties.Ward(worn, fists, ItemWorldPoe2.Mods, ItemWorldPoe2.Uniques));
    }

    [Fact]
    public void The_transformed_item_is_sent_with_the_gloves_inside()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        var type = ItemWorldPoe2.Plain("Gloves");
        var s = ItemWorldPoe2.World([ItemWorldPoe2.Item(type) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.GlovesRow) }], node: ItemWorldPoe2.WayOfTheStonefist);
        var worn = Gloves(s);
        // Transformed is the last component of the Fists of Stone: the client reads the item in it as any item's data (0x1429191d0).
        byte[] inner = worn.Original!.Payload(), all = worn.Payload();
        Assert.Equal("Transformed", worn.Components[^1]);
        Assert.Equal(inner, all[^inner.Length..]);
        Assert.Throws<ArgumentException>(() => (worn with { Original = null }).Payload());
        // So nothing makes one from its type alone: not a drop, a shop or a test's cheapest sword.
        var transformed = ItemWorldPoe2.Types.Values.Where(x => x.Components.Contains("Transformed")).ToList();
        Assert.Equal(4, transformed.Count);
        Assert.All(transformed, x => Assert.False(Item.CanSerialize(x.Components), x.Id));
    }

    [Fact]
    public void Every_unique_pair_of_gloves_has_its_own_mods_as_fists_of_stone()
    {
        if (Off) return;
        Poe2Uniques.Current = ItemWorldPoe2.Uniques;
        int n = 0;
        foreach (var (unique, type) in Armour().Where(u => u.Type.ClassName == "Gloves"))
            foreach (double roll in new[] { 0, 0.999999 })
            {
                var item = Made(unique, type, roll) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.GlovesRow) };
                var s = ItemWorldPoe2.World([item], node: ItemWorldPoe2.WayOfTheStonefist);
                var worn = Gloves(s);
                Assert.True(unique.Wraps is { Length: > 1 }, unique.Name);
                Assert.NotNull(worn.Original);
                var expected = unique.Wraps!.Where(w => !w.Id.StartsWith("HandWrapsImplicit")).ToList();
                foreach (var w in expected)
                {
                    var on = Assert.Single(worn.Mods, m => m.Hash == w.Hash);
                    Assert.True(w.Stats.Zip(on.Values).All(p => p.Second >= p.First.Min && p.Second <= p.First.Max), $"{unique.Name} {w.Id}: {string.Join(",", on.Values)}");
                }
                Assert.Equal(expected.Count, worn.Mods.Count(m => m.Section == ModSection.Explicit));
                _ = worn.Wire();
                Assert.Equal(type.Hash, s.SavedItems.Single().TypeHash);
                n++;
            }
        Assert.True(n >= 70, $"{n}");
    }
}
