using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>Unique items (PORTING-POE2.md, wave 70): the test knob that hands one out. Making them is
/// <see cref="Poe2Uniques.Create(Poe2Uniques.Unique, IReadOnlyDictionary{string, Poe2Items.ItemType}, Random, int, bool)"/>;
/// a save brings one back through <see cref="Poe2Uniques.Restore"/> (<c>Restored</c>).</summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>The unique (by name) each entry puts in the main inventory when none of its name is there: a test aid, the
    /// Gateway's Game_POE2_UNIQUE (names separated by '|'). Null: none.</summary>
    public static string? TestUniques { get; set; }

    // Count each equipped item once for each resistance it grants directly.
    // Never feed the generated resistances back into this calculation. The
    // 1.0.1 colour names do not always match the source element of the mod.
    private IEnumerable<(string Id, int Value)> ResolveRingResistances()
    {
        bool ResolveRing(byte row) => Equipment[row].Items.FirstOrDefault() is { } slot
            && Poe2Uniques.RequiredJewel(slot.Item) != null;
        if (!ResolveRing(Poe2Equipment.Ring1Row) && !ResolveRing(Poe2Equipment.Ring2Row)) yield break;
        int fire = 0, cold = 0, lightning = 0, perFire = 0, perCold = 0, perLightning = 0;
        var uniques = Poe2Uniques.Current;
        foreach (var row in ActiveRows)
        {
            if (Equipment[row].Items.FirstOrDefault() is not { } slot
                || !_itemTypesByHash.TryGetValue(slot.Item.TypeHash, out var type)) continue;
            bool f = false, c = false, l = false;
            foreach (var (id, v) in Poe2ItemProperties.Stats(slot.Item, type, _modTable, uniques, _itemTypesByHash))
            {
                if (v == 0) continue;
                switch (id)
                {
                    case "base_fire_damage_resistance_%" or "fire_and_chaos_damage_resistance_%": f = true; break;
                    case "base_cold_damage_resistance_%" or "cold_and_chaos_damage_resistance_%": c = true; break;
                    case "base_lightning_damage_resistance_%" or "lightning_and_chaos_damage_resistance_%": l = true; break;
                    case "base_resist_all_elements_%": f = c = l = true; break;
                    case "cold_and_lightning_resist_+_per_equipped_item_with_a_fire_resistance_mod": perFire += v; break;
                    case "fire_and_lightning_resist_+_per_equipped_item_with_a_cold_resistance_mod": perCold += v; break;
                    case "fire_and_cold_resist_+_per_equipped_item_with_a_lightning_resistance_mod": perLightning += v; break;
                }
            }
            if (f) fire++;
            if (c) cold++;
            if (l) lightning++;
        }
        int fromFire = fire * perFire, fromCold = cold * perCold, fromLightning = lightning * perLightning;
        if (fromCold + fromLightning != 0) yield return ("base_fire_damage_resistance_%", fromCold + fromLightning);
        if (fromFire + fromLightning != 0) yield return ("base_cold_damage_resistance_%", fromFire + fromLightning);
        if (fromFire + fromCold != 0) yield return ("base_lightning_damage_resistance_%", fromFire + fromCold);
    }

    // After InitGems: the item types and the main inventory are ready; the item goes out with the entry's 0xde.
    private void InitTestUniques()
    {
        if (string.IsNullOrWhiteSpace(TestUniques)) return;
        var types = _itemTypesByHash.Values.GroupBy(t => t.Id, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (string name in TestUniques.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Poe2Uniques.Current.ByName(name) is not { ManualOnly: false, Source: null } unique || unique.Word is not uint word) continue;
            if (_mainInventory.Items.Any(e => e.Item.Rarity == ItemRarity.Unique && e.Item.NameWords.Contains(word))) continue;
            if (Poe2Uniques.Current.Create(unique, types, _random, itemLevel: Math.Max(1, unique.Level)) is not { } item
                || !types.TryGetValue(unique.Base, out var type)) continue;
            if (_mainInventory.Add(item, type.Width, type.Height, 1) is { } given) _gemChanges.Add(given);
        }
    }
}
