using System.Text.Json;

namespace GameServer.Core.World;

/// <summary>The jewel sockets of the PoE2 passive tree (data/poe2/jewel-sockets.json, scripts/re/poe2/jewel_sockets.py): the
/// sockets by their cell in the inventory PassiveJewels1, the passives around each, the radii, the uniques' limits and which
/// jewel mods the passives in the radius grant.</summary>
public sealed class Poe2JewelSockets
{
    /// <summary>One PassiveJewelSlots row. <paramref name="Rarities"/> 16 takes any jewel, else the rarities as bits (1 normal, 2
    /// magic, 4 rare, 8 unique). <paramref name="Near"/>: the passives a radius jewel can reach here, the nearest first.</summary>
    public sealed record Slot(ushort Node, int Rarities, bool Sinister, IReadOnlyList<(ushort Node, float Distance)> Near)
    {
        public const int AnyRarity = 16;

        public bool Takes(int rarity) => Rarities == AnyRarity || (Rarities >> rarity & 1) != 0;
    }

    /// <summary>One PassiveJewelRadii row.</summary>
    public readonly record struct Ring(int Radius, int Inner, int Outer);

    public const string FileName = "jewel-sockets.json";

    public static readonly Poe2JewelSockets Empty = new();

    public IReadOnlyList<Slot> Slots { get; init; } = [];
    /// <summary>The passives around each keystone, the nearest first, by the keystone's graph id.</summary>
    public IReadOnlyDictionary<ushort, IReadOnlyList<(ushort Node, float Distance)>> Keystones { get; init; } = new Dictionary<ushort, IReadOnlyList<(ushort, float)>>();

    /// <summary>The Medium radius on the tree (0x142b731a0: PassiveJewelRadii row 3).</summary>
    public int Medium => Radii.Count > 3 ? OnTree(Radii[3].Radius) : 0;

    public IReadOnlyList<Ring> Radii { get; init; } = [];

    /// <summary>GameConstants PassiveTreeJewelDistanceMultiplier: what every jewel radius is multiplied with.</summary>
    public float DistanceScale { get; init; } = 1;

    /// <summary>How many jewels of a unique's name the tree holds (UniqueJewelLimits); a name not listed has no limit.</summary>
    public IReadOnlyDictionary<string, int> Limits { get; init; } = new Dictionary<string, int>();

    /// <summary>Mods.RadiusJewelType by the mod's id: 1, every small passive in the radius grants it; 2, every notable one.</summary>
    public IReadOnlyDictionary<string, int> RadiusMods { get; init; } = new Dictionary<string, int>();

    /// <summary>The stats no "increased effect" changes.</summary>
    public IReadOnlySet<string> Unscalable { get; init; } = new HashSet<string>();

    /// <summary>A stat's value with an increased effect, the part towards 0; one that cannot be scaled as it is.</summary>
    public int Scaled(string stat, int value, int effect) => effect == 0 || Unscalable.Contains(stat) ? value : (int)((long)value * (100 + effect) / 100);

    /// <summary>The same for a node's stats, in the client's own arithmetic (0x1422b9612: 1 + effect / 100 as a float).</summary>
    public int Grown(string stat, int value, int effect) => effect == 0 || Unscalable.Contains(stat) ? value : (int)((effect / 100f + 1f) * value);

    /// <summary>From where to where a jewel with these stats reaches (0x142b73260, 0x142b735e0), null for one without a radius.</summary>
    /// <param name="increase">The tree's increased jewel radius, which a unique jewel does not get.</param>
    public (int Inner, int Outer)? Reach(IReadOnlyDictionary<string, int> jewel, int increase)
    {
        int radius = jewel.GetValueOrDefault("local_jewel_effect_base_radius"), row = jewel.GetValueOrDefault("local_jewel_variable_ring_radius_value") - 1;
        Ring? ring = row >= 0 && row < Radii.Count ? Radii[row] : null;
        int outer = OnTree(radius != 0 ? radius * (100 + increase) / 100 : ring?.Outer ?? 0);
        if (outer <= 0) return null;
        int width = jewel.GetValueOrDefault("local_jewel_minimum_radius_difference");
        return (width > 0 ? Math.Max(0, outer - OnTree(width)) : OnTree(ring?.Inner ?? 0), outer);
    }

    int OnTree(int radius) => (int)(radius * DistanceScale);

    /// <summary>The table of <paramref name="path"/>; <see cref="Empty"/> without the file.</summary>
    public static Poe2JewelSockets Load(string path)
    {
        if (!File.Exists(path)) return Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        return new()
        {
            Slots = [.. root.GetProperty("slots").EnumerateArray().Select(s => new Slot((ushort)s.GetProperty("node").GetUInt32(), s.GetProperty("rarities").GetInt32(),
                s.TryGetProperty("sinister", out var sinister) && sinister.GetBoolean(),
                Near(s.GetProperty("near"))))],
            Keystones = root.GetProperty("keystones").EnumerateObject().ToDictionary(p => ushort.Parse(p.Name), p => Near(p.Value)),
            Radii = [.. root.GetProperty("radii").EnumerateArray().Select(r => new Ring(r.GetProperty("radius").GetInt32(), r.GetProperty("inner").GetInt32(), r.GetProperty("outer").GetInt32()))],
            DistanceScale = root.GetProperty("distanceScale").GetSingle(),
            Limits = root.GetProperty("limits").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32()),
            RadiusMods = root.GetProperty("radiusMods").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32()),
            Unscalable = root.GetProperty("unscalable").EnumerateArray().Select(s => s.GetString() ?? "").ToHashSet(),
        };

        static IReadOnlyList<(ushort, float)> Near(JsonElement list) => [.. list.EnumerateArray().Select(n => ((ushort)n[0].GetUInt32(), n[1].GetSingle()))];
    }
}
