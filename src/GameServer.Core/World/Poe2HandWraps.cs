using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The hand wraps: "Gloves you equip have their Base Type transformed to Fists of Stone while equipped, and their Explicit
/// Modifiers are transformed into more powerful related Modifiers" (the Martial Artist's Way of the Stonefist,
/// <see cref="PassiveStat"/>). The worn item is another one, with the gloves inside (<see cref="Item.Original"/>).
/// <list type="bullet">
/// <item>The base is Fists of Stone, the Runeforged one for gloves of a runeforged base; its implicits replace the gloves' and
/// say the player's level, by which it has evasion rating and energy shield.</item>
/// <item>An explicit mod becomes the Mods row "HandWraps..." of its name (mods.json "wraps"), a unique's what its page shows
/// (uniques.json "wraps"). One without such a row stays as it is.</item>
/// <item>The roll: no source says it. Inferred: the same part of the new range as the gloves' mod has of its own.</item>
/// <item>Quality, sockets, corruption and enchantments stay (inferred: the text names the base and the explicit mods only).</item>
/// </list>
/// </summary>
public static class Poe2HandWraps
{
    public const string PassiveStat = "ascendancy_hand_wraps", LevelStat = "local_hand_wraps_player_level_to_use";
    public const string FistsOfStone = "Metadata/Items/Armours/Gloves/FourGlovesDexIntAscendancy", Runeforged = FistsOfStone + "Verisium";

    /// <summary>The gloves as Fists of Stone at the player's level, or null for what is none (or is one already).</summary>
    public static Item? Transform(Item gloves, Poe2Items.ItemType type, Func<string, Poe2Items.ItemType?> typeOf, Poe2ModTable mods, Poe2Uniques uniques, int level)
    {
        if (type.ClassName != "Gloves" || gloves.Original is not null || type.Components.Contains("Transformed")) return null;
        if (typeOf(type.Tags?.Contains("runeforged") == true ? Runeforged : FistsOfStone) is not { Implicits: { } own } fists) return null;
        var unique = gloves.Rarity == ItemRarity.Unique && gloves.NameWords is [uint word, ..] ? uniques.ByWord(word) : null;
        var implicits = own.Select(m => new ItemMod(ModSection.Implicit, m.Hash, [.. m.Stats.Select(s => s.Id == LevelStat ? level : s.Max)]));
        var explicits = gloves.Mods.Where(m => m.Section == ModSection.Explicit);
        return gloves with
        {
            TypeHash = fists.Hash, Components = fists.Components, Original = gloves, RequiredLevel = 1, Kept = null,
            VisualIdentity = unique is null ? fists.VisualIdentity : gloves.VisualIdentity,
            Mods = [.. implicits, .. unique?.Wraps is { } wraps ? OfUnique(unique, wraps, [.. explicits]) : explicits.Select(m => OfMod(m, mods)),
                .. gloves.Mods.Where(m => m.Section is not (ModSection.Explicit or ModSection.Implicit))],
        };
    }

    /// <summary>The transformed item at another player level (the same one when it is that already).</summary>
    public static Item AtLevel(Item wraps, Poe2Items.ItemType fists, int level)
    {
        int at = -1;
        ushort hash = 0;
        foreach (var m in fists.Implicits ?? [])
            if (Array.FindIndex(m.Stats, s => s.Id == LevelStat) is >= 0 and var i) (at, hash) = (i, m.Hash);
        if (at < 0 || wraps.Mods.FirstOrDefault(m => m.Section == ModSection.Implicit && m.Hash == hash) is not { } own || own.Values[at] == level) return wraps;
        return wraps with { Mods = [.. wraps.Mods.Select(m => ReferenceEquals(m, own) ? m with { Values = [.. m.Values.Select((v, i) => i == at ? level : v)] } : m)] };
    }

    static ItemMod OfMod(ItemMod mod, Poe2ModTable mods) =>
        mods.ByHash(mod.Hash) is { Wraps: { } to } from
            ? mod with { Hash = to.Hash, Values = [.. to.Stats.Select((s, i) => Same(mod.Values, [.. from.Stats.Select(f => (f.Min, f.Max))], i, s.Min, s.Max))] } : mod;

    // The page lists the lines in another order than the gloves' own, so each finds its mod by the row's name; the others in turn.
    static IEnumerable<ItemMod> OfUnique(Poe2Uniques.Unique unique, Poe2Uniques.UniqueMod[] wraps, List<ItemMod> rolled)
    {
        Poe2Uniques.UniqueMod? Of(ItemMod m) => unique.Mods.FirstOrDefault(u => u.Hash == m.Hash);
        var to = wraps.Where(w => !w.Id.StartsWith("HandWrapsImplicit", StringComparison.Ordinal)).ToList();
        var from = to.Select(w => rolled.FirstOrDefault(m => Of(m)?.Id is { } id && (id == w.Id || "HandWraps" + id == w.Id))).ToList();
        var left = new Queue<ItemMod>(rolled.Where(m => !from.Contains(m)));
        for (int i = 0; i < to.Count; i++)
        {
            var source = from[i] ?? (left.TryDequeue(out var next) ? next : rolled.FirstOrDefault());
            var ranges = source is null ? [] : (Of(source)?.Stats ?? []).Select(s => (s.Min, s.Max)).ToList();
            yield return new(ModSection.Explicit, to[i].Hash, [.. to[i].Stats.Select((s, k) => source is null ? s.Max : Same(source.Values, ranges, k, s.Min, s.Max))]);
        }
    }

    // The value of a new range at the place the old roll has in its own: by the same stat, else by the last one there is.
    static int Same(IReadOnlyList<int> values, IReadOnlyList<(int Min, int Max)> ranges, int index, int min, int max)
    {
        int n = Math.Min(values.Count, ranges.Count);
        if (n == 0) return max;
        var (low, high) = ranges[Math.Min(index, n - 1)];
        int value = values[Math.Min(index, n - 1)];
        return high == low ? max : (int)Math.Round(min + (double)(max - min) * Math.Clamp(value - low, 0, high - low) / (high - low), MidpointRounding.AwayFromZero);
    }
}
