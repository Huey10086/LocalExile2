using GameServer.Core.Accounts;
using GameServer.Core.World;

namespace GameServer.Core.Protocol.Instance;

/// <summary>What a saved item has that this server's data does not (<see cref="Item.Kept"/>): its unknown explicit mods, the
/// fractured ones apart, implicits and enchants. <see cref="Shown"/> is the saved rarity, name and unidentified state of a
/// magic or rare item none of whose mods is known, which is shown as a normal one; an item crafted since has its own.</summary>
public sealed record KeptMods(IReadOnlyList<SavedMod> Fractured, IReadOnlyList<SavedMod> Explicit, IReadOnlyList<SavedMod> Implicit,
    IReadOnlyList<SavedMod> Enchants, (byte Rarity, IReadOnlyList<uint> Name, bool Unidentified)? Shown);

/// <summary>The mods of saved items that the loaded data does not know: 1.0 has 278 of the 0.5.5 mods no more. The client
/// must not get one, but the next save must not lose it either, so they travel with the item and go back into its record.</summary>
public sealed partial class InstanceSessionPoe2
{
    private Item WithKeptMods(Item item, Poe2Items.ItemType type, SavedItem saved)
    {
        uint? unique = saved.Rarity == (byte)ItemRarity.Unique && saved.Name is [uint word, ..] ? word : null;
        ItemMod Mod(SavedMod m) => new(ModSection.Explicit, m.Hash, m.Values);
        bool Known(SavedMod m) => unique is uint w ? Poe2Uniques.Current.Owns(w, Mod(m)) : _modTable.Fits(Mod(m));
        bool KnownImplicit(SavedMod m) => Poe2Items.ImplicitFits(type, Mod(m)) || unique is uint w && Poe2Uniques.Current.Owns(w, Mod(m));
        var mods = saved.Mods ?? [];
        int fractured = Math.Min(saved.Craft?.Fractured ?? 0, mods.Count);
        var kept = new KeptMods([.. mods.Take(fractured).Where(m => !Known(m))], [.. mods.Skip(fractured).Where(m => !Known(m))],
            [.. (saved.Implicits ?? []).Where(m => !KnownImplicit(m))],
            [.. (saved.Craft?.Enchants ?? []).Where(m => !_modTable.Fits(Mod(m)))],
            item.Rarity == ItemRarity.Normal && saved.Rarity != (byte)ItemRarity.Normal ? (saved.Rarity, saved.Name ?? [], saved.Unidentified) : null);
        if (kept.Fractured.Count + kept.Explicit.Count + kept.Implicit.Count + kept.Enchants.Count == 0) return item;
        // The fractured mods are the first ones: an unknown one among them must not pass its fracture on to another.
        return item with { Kept = kept, FracturedCount = (byte)Math.Min(item.FracturedCount, fractured - kept.Fractured.Count) };
    }
}
