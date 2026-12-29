using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The monsters imprisoned in essences (poe2-items-crafting.md, "Essence prisons"): data/poe2/essence-prisons.json
/// (essence_prisons.py) says which essences there are, from which area level and with which weight, and how often an area has one.
/// <list type="bullet">
/// <item>From the client: the area's chance and the chance of a further one, the essences with their levels and weights, the four
/// stages of the crystal, the message that names its essences.</item>
/// <item>From the web (poe2wiki.net/wiki/Essence_encounter): three clicks free it, "a single rare monster and several normal minions", the
/// rare one drops the essence.</item>
/// <item>Recorded on the official server, 28 Dec, 1.0.1, ONCE (G1_13_1, level 12): six more monsters, each in a small crystal of its own
/// (<see cref="SmallPath"/>) 14 to 30 cells from the big one, which crack and break with it.</item>
/// <item>Ours: one essence each (no source has a number), the place, the pack it comes from, at most <see cref="Maximum"/>.</item>
/// </list>
/// </summary>
public static class Poe2EssencePrisons
{
    public const string DefaultPath = "data/poe2/essence-prisons.json", ObjectPath = "Metadata/MiscellaneousObjects/Monolith", SmallPath = "Metadata/MiscellaneousObjects/MiniMonolith";

    /// <summary>On unless Game_POE2_SMALL_CRYSTALS=0: the small crystals round the big one, as recorded once. Without them the other monsters come out of nothing.</summary>
    public static bool SmallEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SMALL_CRYSTALS") != "0";

    /// <summary>How far from the big crystal the small ones stood (cells, six seen), and how many there are at most.</summary>
    public const int SmallNearest = 14, SmallFarthest = 30, SmallMost = 6;

    /// <summary>On unless Game_POE2_ESSENCES=0. Seen in the real client on 2026-12-27: the crystal, its clicks and the freed monster.</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ESSENCES") != "0";

    /// <summary>On unless Game_POE2_ESSENCE_NAMES=0: the rare monster stands in the crystal, by which the client writes the monster's name and the
    /// essences over it (<see cref="MonolithPart"/>). Not seen in the real client yet; needs "varietyHashes" in the file.</summary>
    public static bool NamesEnabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_ESSENCE_NAMES") != "0";

    /// <summary>The most an area gets by chance, beside a room's own (ours).</summary>
    public const int Maximum = 3;

    /// <summary>The crystal's last stage (Transitionable num_states = 4): each click goes one on, from 1.</summary>
    public const byte Shattered = 4;

    public sealed record Essence(string Type, uint Hash, int Tier, IReadOnlyList<int> Levels, IReadOnlyList<int> Weights)
    {
        /// <summary>The modifier its monster gets (Mods Id), or "".</summary>
        public string Mod { get; init; } = "";

        /// <summary>Its weight at an area level: that of the last of its levels reached.</summary>
        public int WeightAt(int level)
        {
            int weight = 0;
            for (int i = 0; i < Levels.Count; i++) if (level >= Levels[i]) weight = Weights[i];
            return weight;
        }
    }

    public sealed record AreaChance(int Chance, int Repeat);

    public sealed record Table(IReadOnlyList<Essence> Essences, IReadOnlyDictionary<string, AreaChance> Areas,
        IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> Objects)
    {
        /// <summary>MonsterVarieties HASH16 by row; empty in a file made before 2026-12-27.</summary>
        public IReadOnlyList<ushort> VarietyHashes { get; init; } = [];

        public static readonly Table Empty = new([], new Dictionary<string, AreaChance>(), new Dictionary<string, Poe2ServerObjects.ObjectType>());
    }

    /// <summary>A prison a room places, with the flag its essence sets when it is picked up. <paramref name="Essence"/> null: no source
    /// names it, so it is drawn as any other (ours).</summary>
    public sealed record RoomPlace(string Object, string Flag, string? Essence);

    /// <summary>The flags are the client's; the essence of G2_10_2 is from the web (Maxroll's Campaign Walkthrough, 1.0): Lesser Essence of
    /// Insulation.</summary>
    public static readonly IReadOnlyList<RoomPlace> Rooms =
    [
        new("Metadata/Terrain/Gallows/Act2/2_10_2/Objects/QuestEssence", "G2_10_2_EssenceReward_PickedUp", "Metadata/Items/Currency/CurrencyLesserEssenceFireResist"),
        new("Metadata/Terrain/Gallows/Act2/2_6/Objects/QuestEssence", "G2_6_EssenceReward_PickedUp", null),
    ];

    /// <summary>A prison in an area: drawn once for the instance.</summary>
    public sealed record Placed(int Number, string Object, int X, int Y, IReadOnlyList<Essence> Essences, string? Flag = null)
    {
        /// <summary>The cells of its small crystals, each with one of the other monsters.</summary>
        public IReadOnlyList<(int X, int Y)> Small { get; init; } = [];
    }

    public static bool IsPrison(string type) => string.Equals(type, ObjectPath, StringComparison.OrdinalIgnoreCase)
        || Rooms.Any(r => string.Equals(r.Object, type, StringComparison.OrdinalIgnoreCase));

    public static Table Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Table.Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        static IReadOnlyList<int> Ints(JsonElement e) => [.. e.EnumerateArray().Select(v => v.GetInt32())];
        return new([.. root.GetProperty("essences").EnumerateArray().Select(e => new Essence(e.GetProperty("type").GetString()!, e.GetProperty("hash").GetUInt32(),
                e.GetProperty("tier").GetInt32(), Ints(e.GetProperty("levels")), Ints(e.GetProperty("weights")))
                { Mod = e.TryGetProperty("mod", out var mod) ? mod.GetString() ?? "" : "" })],
            root.GetProperty("areas").EnumerateObject().ToDictionary(a => a.Name, a => new AreaChance(a.Value.GetProperty("chance").GetInt32(), a.Value.GetProperty("repeat").GetInt32())),
            Poe2ServerObjects.Read(root.GetProperty("objects")).ToDictionary(o => o.Id, StringComparer.OrdinalIgnoreCase))
        { VarietyHashes = root.TryGetProperty("varietyHashes", out var hashes) ? [.. hashes.EnumerateArray().Select(h => h.GetUInt16())] : [] };
    }

    /// <summary>One essence for an area level by the weights; null below the lowest one's level.</summary>
    public static Essence? Draw(Table table, int level, Random random)
    {
        int total = table.Essences.Sum(e => e.WeightAt(level));
        if (total <= 0) return null;
        int at = random.Next(total);
        foreach (var e in table.Essences)
            if ((at -= e.WeightAt(level)) < 0) return e;
        return null;
    }

    /// <summary>The prisons of a new area: those its rooms place, then by chance.</summary>
    public static IReadOnlyList<Placed> InArea(Table table, string area, int level, Func<int, int, bool> walkable, int width, int height,
        IReadOnlyList<Poe2Areas.PlacedObject> rooms, IReadOnlyList<(int X, int Y)> clear, IReadOnlyList<(int X, int Y)> taken, Random random)
    {
        var placed = new List<Placed>();
        foreach (var o in rooms)
            if (Rooms.FirstOrDefault(r => string.Equals(r.Object, o.Type, StringComparison.OrdinalIgnoreCase)) is { } room
                && (room.Essence is { } named ? table.Essences.FirstOrDefault(e => e.Type == named) : Draw(table, level, random)) is { } essence)
                placed.Add(new(placed.Count, room.Object, o.X, o.Y, [essence], room.Flag));
        if (width <= 0 || height <= 0 || !table.Areas.TryGetValue(area, out var chance)) return placed;
        int drawn = 0;
        for (int percent = chance.Chance; drawn < Maximum && random.Next(100) < percent; percent = chance.Repeat, drawn++)
        {
            if (Draw(table, level, random) is not { } essence
                || Poe2Strongboxes.Spot(walkable, width, height, clear, [.. taken, .. placed.Select(p => (p.X, p.Y))], random) is not { } at) break;
            placed.Add(new(placed.Count, ObjectPath, at.X, at.Y, [essence]));
        }
        return placed;
    }

    /// <summary>The prison as an object: how many essences it holds and whether a Greater or Perfect one is among them (the shared states
    /// the crystal's size follows). An emptied one stays shattered, which the client does not draw. A room's own is not there for a
    /// character who has had its essence (ours).</summary>
    public static ServerObjectPoe2? ObjectOf(Table table, Placed prison, bool emptied) =>
        !table.Objects.TryGetValue(prison.Object, out var type) ? null
        : Poe2ServerObjects.InArea([new(prison.Object, null, null, prison.X, prison.Y, 0)], new Dictionary<string, Poe2ServerObjects.ObjectType> { [prison.Object] = type }, [])
            .FirstOrDefault() is not { } o ? null
        : o.WithState("num_essences", prison.Essences.Count).WithState("has_greater", prison.Essences.Any(e => e.Tier >= 2) ? 1 : 0)
            with { Monolith = new([.. prison.Essences.Select(e => e.Hash)]), TransitionState = emptied ? Shattered : (byte)1, GoneFlags = prison.Flag is { } flag ? [flag] : [] };

    /// <summary>Its small crystals as objects; they hold no essence of their own but follow the big one's states.</summary>
    public static IEnumerable<ServerObjectPoe2> SmallOf(Table table, Placed prison, bool emptied) => !table.Objects.TryGetValue(SmallPath, out var type) ? []
        : Poe2ServerObjects.InArea([.. prison.Small.Select(c => new Poe2Areas.PlacedObject(SmallPath, null, null, c.X, c.Y, 0))],
            new Dictionary<string, Poe2ServerObjects.ObjectType> { [SmallPath] = type }, [])
            .Select(o => o.WithState("num_essences", prison.Essences.Count).WithState("has_greater", prison.Essences.Any(e => e.Tier >= 2) ? 1 : 0)
                with { Monolith = new([]), TransitionState = emptied ? Shattered : (byte)1, GoneFlags = prison.Flag is { } flag ? [flag] : [] });
}
