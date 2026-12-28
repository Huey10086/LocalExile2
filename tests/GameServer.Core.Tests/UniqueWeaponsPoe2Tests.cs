using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Every unique weapon and off-hand item as the server makes it: put on, saved, brought back from the save, taken off.</summary>
[Collection(SharedState.Name)]
public class UniqueWeaponsPoe2Tests : SharedState
{
    internal static IEnumerable<(Poe2Uniques.Unique Unique, Poe2Items.ItemType Type)> All =>
        from u in ItemWorldPoe2.Uniques.All
        where u.Word is not null && ItemWorldPoe2.Types.TryGetValue(u.Base, out var t) && Item.CanSerialize(t.Components)
            && Poe2Equipment.KindOf(t) is Poe2Equipment.Kind.OneHandWeapon or Poe2Equipment.Kind.TwoHandWeapon or Poe2Equipment.Kind.Offhand or Poe2Equipment.Kind.Quiver
        select (u, ItemWorldPoe2.Types[u.Base]);

    static string Of(SavedItem i) => JsonSerializer.Serialize(i with { InventoryId = 0, X = 0, Y = 0 });
    static string Sum(InstanceSessionPoe2 s) => string.Join(";", s.PlayerStatBag().Where(x => x.Value != 0).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.Value}"));

    [Fact]
    public void Each_is_made_worn_saved_brought_back_and_taken_off()
    {
        if (!ItemWorldPoe2.Ready) return;
        (Poe2Uniques.Current, Poe2ModSkills.Current) = (ItemWorldPoe2.Uniques, ItemWorldPoe2.ModSkills);
        var faults = new List<string>();
        int n = 0;
        foreach (var (unique, type) in All)
        {
            n++;
            byte row = ItemWorldPoe2.RowOf(type);
            // A quiver needs its bow.
            SavedItem[] beside = type.ClassName == "Quiver" ? [ItemWorldPoe2.Item(ItemWorldPoe2.Plain("Bow")) with { InventoryId = ItemWorldPoe2.Inventory(Poe2Equipment.Weapon1Row) }] : [];
            var s = ItemWorldPoe2.World(beside, roll: 0.5);
            string bare = Sum(s);
            if (s.Arrange("unique", 0.5, unique.Name).Result is not { Ok: true }) { faults.Add($"{unique.Name}: not made"); continue; }
            var made = s.SavedItems.Single(i => i.TypeHash == type.Hash && i.Name?.Contains(unique.Word!.Value) == true);
            int rolled = unique.Name == "The Unborn Lich" ? 4 : 0;      // its desecrated modifiers
            if ((made.Mods?.Count() ?? 0) != unique.Mods.Count(m => !m.Implicit) + rolled) faults.Add($"{unique.Name}: {made.Mods?.Count()} mods of {unique.Mods.Length}");
            if (!ItemWorldPoe2.PutOn(s, type.Hash, row, 1)) { faults.Add($"{unique.Name}: not worn"); continue; }
            string worn = Sum(s);
            // Through the text of the account file into a new session.
            var saved = JsonSerializer.Deserialize<List<SavedItem>>(JsonSerializer.Serialize(s.SavedItems))!;
            var again = ItemWorldPoe2.World(saved, roll: 0.5);
            var back = again.SavedItems.SingleOrDefault(i => i.InventoryId == ItemWorldPoe2.Inventory(row));
            if (back is null || Of(back) != Of(made)) faults.Add($"{unique.Name}: saved {Of(made)}, back {(back is null ? "nothing" : Of(back))}");
            if (Sum(again) != worn) faults.Add($"{unique.Name}: other stats after the save");
            ItemWorldPoe2.TakeOff(again, row, 1);
            if (again.Worn[row].Any() || Sum(again) != bare) faults.Add($"{unique.Name}: leaves something when taken off");
        }
        Assert.True(faults.Count == 0, $"{faults.Count} of {n}: {string.Join("\n", faults.Take(30))}");
        Assert.True(n >= 165, $"only {n}");
    }
}
