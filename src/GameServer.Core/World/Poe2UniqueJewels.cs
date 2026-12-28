using System.Numerics;
using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The unique jewels that roll their modifiers from a pool of their own (Pale Sovereign's Demand, Against the Darkness), and what the
/// affinities of the first grant, and what Serpent's Egg hatches into, from data/poe2/unique-jewels.json (scripts/re/poe2/unique_jewels.py). None without the file.
/// </summary>
public sealed class Poe2UniqueJewels
{
    public const string DefaultPath = "data/poe2/unique-jewels.json";

    /// <summary>A pool: an item has <paramref name="Min"/> to <paramref name="Max"/> different ones of <paramref name="Mods"/>.</summary>
    public sealed record Group(int Min, int Max, IReadOnlyList<Poe2Uniques.UniqueMod> Mods);

    /// <summary>A unique that gets one of the modifiers after so many kills while it is worn.</summary>
    public sealed record Hatch(int Kills, IReadOnlyList<Poe2Uniques.UniqueMod> Mods);

    /// <summary>AffinityTypes: the mod tag it counts, and the stats of the count and of its being asked for, with their keys.</summary>
    public sealed record Kind(string Tag, (string Id, uint Key) Count, (string Id, uint Key) Asked);

    /// <summary>Affinities: the tier, its number there, the row of <see cref="Kinds"/> and the bonuses in the order they are granted.</summary>
    public sealed record Affinity(int Tier, int Number, string Name, int Kind, IReadOnlyList<(string Id, uint Key, int Value)> Bonuses);

    public static readonly Poe2UniqueJewels Empty = new();

    private static Poe2UniqueJewels? _current;
    private static readonly Lazy<Poe2UniqueJewels> Loaded = new(() => Load());

    // PassiveKeystoneList: its 38 keystones in their order, by their graph ids.
    private static readonly ushort[] Keystones =
    [
        45202, 32349, 14540, 18684, 51749, 44017, 55048, 56349, 57513, 45918, 47759, 39935, 33979, 25520, 33404, 37484, 59451, 34497, 25100,
        33369, 28492, 19288, 46742, 56605, 41861, 9085, 64601, 42680, 11230, 49547, 61942, 49363, 52, 16498, 55208, 14793, 33420, 33255,
    ];

    /// <summary>The keystone (graph id) of Flesh Crucible's local_vivisection_random_keystone_index: the row before it, counted from 0
    /// (the client's tree, 0x1422c6e57); 0 for none.</summary>
    public static int KeystoneOf(int index) => index > 0 && index <= Keystones.Length ? Keystones[index - 1] : 0;

    /// <summary>The table the sessions use, read at its first use.</summary>
    public static Poe2UniqueJewels Current
    {
        get => Volatile.Read(ref _current) ?? Loaded.Value;
        set => Volatile.Write(ref _current, value);
    }

    private IReadOnlyDictionary<string, IReadOnlyList<Group>> _rolls = new Dictionary<string, IReadOnlyList<Group>>();
    private IReadOnlyDictionary<string, Hatch> _hatches = new Dictionary<string, Hatch>();
    private IReadOnlyDictionary<ushort, Poe2Uniques.UniqueMod> _mods = new Dictionary<ushort, Poe2Uniques.UniqueMod>();
    private IReadOnlyDictionary<ushort, int> _kindsOf = new Dictionary<ushort, int>();

    /// <summary>Per tier the stat of the jewel that holds the affinity's number.</summary>
    public IReadOnlyList<string> Tiers { get; private init; } = [];
    public IReadOnlyList<Kind> Kinds { get; private init; } = [];
    public IReadOnlyList<Affinity> Affinities { get; private init; } = [];

    public IReadOnlyList<Group> RollsOf(string unique) => _rolls.GetValueOrDefault(unique) ?? [];

    public Hatch? HatchOf(string unique) => _hatches.GetValueOrDefault(unique);

    public Poe2Uniques.UniqueMod? ModByHash(ushort hash) => _mods.GetValueOrDefault(hash);

    /// <summary>Whether the unique can have rolled this modifier, or hatched into it.</summary>
    public bool Rolls(string unique, ItemMod mod) =>
        RollsOf(unique).SelectMany(g => g.Mods).Concat(HatchOf(unique)?.Mods ?? []).Any(m => m.Hash == mod.Hash && m.Stats.Length == mod.Values.Count);

    private static ItemMod Rolled(Poe2Uniques.UniqueMod mod, Random random) => new(ModSection.Explicit, mod.Hash, [.. mod.Stats.Select(s => random.Next(s.Min, s.Max + 1))]);

    /// <summary>The modifier a unique hatches into; each as likely as the others (inferred: no weights in the data).</summary>
    public ItemMod? Hatched(string unique, Random random) => HatchOf(unique) is { Mods.Count: > 0 } hatch ? Rolled(hatch.Mods[random.Next(hatch.Mods.Count)], random) : null;

    /// <summary>The modifiers a new one of the unique comes with; each as likely as the others (inferred: no weights in the data).</summary>
    public IEnumerable<ItemMod> Roll(string unique, Random random)
    {
        foreach (var group in RollsOf(unique))
        {
            var left = group.Mods.ToList();
            for (int n = random.Next(group.Min, group.Max + 1); n > 0 && left.Count > 0; n--)
            {
                int at = random.Next(left.Count);
                var mod = left[at];
                left.RemoveAt(at);
                yield return Rolled(mod, random);
            }
        }
    }

    /// <summary>The affinities a jewel with these stats has, the lowest tier first.</summary>
    public IEnumerable<Affinity> AffinitiesOf(IReadOnlyDictionary<string, int> jewel)
    {
        for (int tier = 0; tier < Tiers.Count; tier++)
            if (jewel.GetValueOrDefault(Tiers[tier]) is var number and > 0 && Affinities.FirstOrDefault(a => a.Tier == tier && a.Number == number) is { } affinity)
                yield return affinity;
    }

    /// <summary>
    /// How many of the items have a modifier of each kind: "Items are not counted more than once if they have multiple modifiers with a
    /// matching tag" (KeywordPopups AffinityModifier). Inferred: an implicit modifier counts too, the text makes no difference; a rune's
    /// or soul core's bonus does not, it is no modifier with tags.
    /// </summary>
    public int[] Count(IEnumerable<Item> equipped)
    {
        var counts = new int[Kinds.Count];
        foreach (var item in equipped)
            for (int kinds = item.Mods.Aggregate(0, (sum, m) => sum | _kindsOf.GetValueOrDefault(m.Hash)); kinds != 0; kinds &= kinds - 1)
                if (BitOperations.TrailingZeroCount(kinds) is var kind && kind < counts.Length) counts[kind]++;
        return counts;
    }

    // Cursecarver rolls one named curse. The +4 is specific to that effect, independently of its gem tags.
    // Older 1.0.1 catalogs omit the group. These are the five matching Mods rows, with the 1.0 Stats keys.
    internal static readonly (string Mod, ushort Hash, string Stat, string Effect, uint Key100)[] NamedCurses =
    [
        ("UniqueElementalWeaknessGemLevel1", 34344, "elemental_weakness_gem_level_+", "ElementalWeaknessPlayer", 21512),
        ("UniqueVulnerabilityGemLevel1", 45088, "vulnerability_gem_level_+", "VulnerabilityPlayer", 21513),
        ("UniqueDespairGemLevel1", 42691, "despair_gem_level_+", "DespairPlayer", 21514),
        ("UniqueEnfeebleGemLevel1", 29537, "enfeeble_gem_level_+", "EnfeeblePlayer", 21515),
        ("UniqueTemporalChainsGemLevel1", 56274, "temporal_chains_gem_level_+", "TemporalChainsPlayer", 21516),
    ];

    public static Poe2UniqueJewels Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        static (string, uint) Named(JsonElement e) => (e[0].GetString()!, e[1].GetUInt32());
        static Poe2Uniques.UniqueMod Mod(JsonElement m) => new(m.GetProperty("id").GetString()!, m.GetProperty("hash").GetUInt16(),
            [.. m.GetProperty("stats").EnumerateArray().Select(s => new Poe2Items.ModRange(s.GetProperty("id").GetString()!, s.GetProperty("min").GetInt32(), s.GetProperty("max").GetInt32()))]);
        var rolls = root.GetProperty("rolls").EnumerateObject().ToDictionary(p => p.Name, p => (IReadOnlyList<Group>)[.. p.Value.EnumerateArray().Select(g =>
            new Group(g.GetProperty("min").GetInt32(), g.GetProperty("max").GetInt32(), [.. g.GetProperty("mods").EnumerateArray().Select(Mod)]))]);
        if (Protocol.Poe2Build.Is101 && !rolls.ContainsKey("Cursecarver"))
            rolls["Cursecarver"] = [new Group(1, 1, [.. NamedCurses.Select(c =>
                new Poe2Uniques.UniqueMod(c.Mod, c.Hash, [new(c.Stat, 4, 4)]))])];
        var hatches = root.GetProperty("hatches").EnumerateObject().ToDictionary(p => p.Name, p => new Hatch(p.Value.GetProperty("kills").GetInt32(),
            [.. p.Value.GetProperty("mods").EnumerateArray().Select(Mod)]));
        return new()
        {
            _rolls = rolls, _hatches = hatches,
            _mods = rolls.Values.SelectMany(g => g).SelectMany(g => g.Mods).Concat(hatches.Values.SelectMany(h => h.Mods)).DistinctBy(m => m.Hash).ToDictionary(m => m.Hash),
            _kindsOf = root.GetProperty("modTypes").EnumerateObject().ToDictionary(p => ushort.Parse(p.Name), p => p.Value.GetInt32()),
            Tiers = [.. root.GetProperty("tiers").EnumerateArray().Select(t => t.GetString()!)],
            Kinds = [.. root.GetProperty("types").EnumerateArray().Select(t => new Kind(t.GetProperty("tag").GetString()!, Named(t.GetProperty("count")), Named(t.GetProperty("asked"))))],
            Affinities = [.. root.GetProperty("affinities").EnumerateArray().Select(a => new Affinity(a.GetProperty("tier").GetInt32(), a.GetProperty("number").GetInt32(),
                a.GetProperty("id").GetString()!, a.GetProperty("type").GetInt32(),
                [.. a.GetProperty("stats").EnumerateArray().Select(s => (s[0].GetString()!, s[1].GetUInt32(), s[2].GetInt32()))]))],
        };
    }
}
