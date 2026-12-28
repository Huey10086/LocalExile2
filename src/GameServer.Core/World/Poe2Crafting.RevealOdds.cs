namespace GameServer.Core.World;

/// <summary>
/// An experiment, off by default (<c>Game_POE2_EXPERIMENTAL_REVEALS</c>): another reading of how the Well of Souls draws its three
/// options. The client's AbyssBenchTicketTypes row of a Preserved or Ancient bone has the unnamed columns _3 = 1 and _6 = 0.08; read
/// as "this many exclusive options are certain, each further one has this chance", they fit 200 reveals on one bow that another
/// project counted (170 windows with one exclusive option, 30 with two). <see cref="Reveal"/> otherwise draws the further options
/// from one pool by weight, where the exclusive ones, of unknown weight, hardly ever come. The sample suggested the model, so it does
/// not prove it, and it is one item class; that it holds for the other weapons, armour and jewellery is inferred.
/// </summary>
public static partial class Poe2Crafting
{
    /// <summary>Nothing is known about these, so they keep the usual draw: jewels and waystones, a lich's omen, and a bone with a tag of
    /// its own (Breach: whether its modifiers come instead of the others or beside them).</summary>
    static bool HasOwnOdds(Poe2CraftingData.AbyssBone bone, bool jewel, int lich) =>
        !jewel && lich == 0 && bone.Tag is null && !bone.Classes.Contains("Map") && bone.CertainExclusive < RevealOptions;

    /// <summary>Up to three options from two pools, each already of one kind and legal for the item. An exclusive one is drawn for
    /// the first <paramref name="certain"/> options and with <paramref name="chance"/> for each other; a pool with nothing left
    /// gives way to the other (inferred). No family comes twice.</summary>
    public static IReadOnlyList<Poe2ModTable.Mod> OwnOddsOptions(IReadOnlyList<(Poe2ModTable.Mod Mod, int Weight)> ordinary,
        IReadOnlyList<(Poe2ModTable.Mod Mod, int Weight)> exclusive, int certain, double chance, Random random)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(certain);
        if (!(chance is >= 0 and <= 1)) throw new ArgumentOutOfRangeException(nameof(chance));
        var options = new List<Poe2ModTable.Mod>();
        bool Fresh((Poe2ModTable.Mod Mod, int Weight) p) =>
            p.Weight > 0 && !options.Any(o => o.Hash == p.Mod.Hash || o.Families.Any(p.Mod.Families.Contains));
        while (options.Count < RevealOptions)
        {
            var usual = ordinary.Where(Fresh).ToList();
            var special = certain == 0 && chance == 0 ? [] : exclusive.Where(Fresh).ToList();
            bool fromSpecial = special.Count > 0 && (usual.Count == 0 || options.Count < certain || random.NextDouble() < chance);
            if (Poe2ModTable.Pick(fromSpecial ? special : usual, random) is not { } next) break;
            options.Add(next);
        }
        return options;
    }
}
