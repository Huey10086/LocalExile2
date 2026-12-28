using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Shrines (poe2-items-crafting.md, "Shrines"): data/poe2/shrines.json (shrines.py) says which there are, what each gives and for how long, and
/// how often an area has one.
/// <list type="bullet">
/// <item>From the client: the effects with their values and 45 seconds, the areas' chances, the object's component.</item>
/// <item>Inferred: that Shrines column _4 is the weight of a draw.</item>
/// <item>Ours: the place, at most <see cref="Maximum"/>, and that the additional effect of the Omen of Answered Prayers is one
/// of the other shrines' by the same weights.</item>
/// </list>
/// </summary>
public static class Poe2Shrines
{
    public const string DefaultPath = "data/poe2/shrines.json", ObjectPath = "Metadata/Shrines/Shrine",
        OmenOfAnsweredPrayers = "Metadata/Items/Currency/OmenShrineAdditionalEffect";

    /// <summary>On unless Game_POE2_SHRINES=0. Seen in the real client on 2026-12-27: a Replenishing Shrine, used, with its buff; the other effects were not.</summary>
    public static bool Enabled { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_SHRINES") != "0";

    /// <summary>The most an area gets (ours).</summary>
    public const int Maximum = 3;

    /// <summary>The model the client gives every shrine, whatever the server names: its Shrine component (<c>0x14198ec2b</c>) takes the ShrineVarieties row
    /// of one of the area's tags (<c>0x1421041a0</c>), and no WorldAreas row has such a tag, so it is MiscAnimated's GenericShrine (hash 0xd1b98fdd).
    /// Its Hull closes the ground: the 113 cells within 6 of it.</summary>
    public const string ClientModel = "Metadata/Shrines/generic_shrine.ao";

    /// <summary>The open cells to each side of a shrine's place (ours): 6 are closed under it, the 6 beyond lead round it, so that it never shuts a passage.</summary>
    public const int Room = 12;

    public sealed record Shrine(byte Row, string Id, string Name, string Buff, int Weight, int Seconds, IReadOnlyList<(string Id, uint Key, int Value)> Stats);

    public sealed record Table(IReadOnlyList<Shrine> Shrines, IReadOnlyDictionary<string, Poe2EssencePrisons.AreaChance> Areas, Poe2ServerObjects.ObjectType? Object)
    {
        public static readonly Table Empty = new([], new Dictionary<string, Poe2EssencePrisons.AreaChance>(), null);
    }

    /// <summary>A shrine in an area: drawn once for the instance.</summary>
    public sealed record Placed(int Number, int X, int Y, Shrine Shrine);

    public static bool IsShrine(string type) => string.Equals(type, ObjectPath, StringComparison.OrdinalIgnoreCase);

    public static Table Load(string path = DefaultPath)
    {
        if (!File.Exists(path)) return Table.Empty;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        return new([.. root.GetProperty("shrines").EnumerateArray().Select(s => new Shrine(s.GetProperty("row").GetByte(), s.GetProperty("id").GetString()!,
                s.GetProperty("name").GetString()!, s.GetProperty("buff").GetString()!, s.GetProperty("weight").GetInt32(), s.GetProperty("seconds").GetInt32(),
                [.. s.GetProperty("stats").EnumerateArray().Select(v => (v[0].GetString()!, v[1].GetUInt32(), v[2].GetInt32()))]))],
            root.GetProperty("areas").EnumerateObject().ToDictionary(a => a.Name,
                a => new Poe2EssencePrisons.AreaChance(a.Value.GetProperty("chance").GetInt32(), a.Value.GetProperty("repeat").GetInt32())),
            Poe2ServerObjects.Read(root.GetProperty("objects")).FirstOrDefault());
    }

    /// <summary>One shrine by the weights, none of <paramref name="but"/>.</summary>
    public static Shrine? Draw(IReadOnlyList<Shrine> shrines, Random random, params Shrine[] but)
    {
        var open = shrines.Where(s => !but.Contains(s)).ToList();
        int total = open.Sum(s => s.Weight);
        if (total <= 0) return null;
        int at = random.Next(total);
        return open.First(s => (at -= s.Weight) < 0);
    }

    public static IReadOnlyList<Placed> InArea(Table table, string area, Func<int, int, bool> walkable, int width, int height,
        IReadOnlyList<(int X, int Y)> clear, IReadOnlyList<(int X, int Y)> taken, Random random)
    {
        var placed = new List<Placed>();
        if (width <= 0 || height <= 0 || !table.Areas.TryGetValue(area, out var chance)) return placed;
        for (int percent = chance.Chance; placed.Count < Maximum && random.Next(100) < percent; percent = chance.Repeat)
        {
            if (Draw(table.Shrines, random) is not { } shrine
                || Poe2Strongboxes.Spot(walkable, width, height, clear, [.. taken, .. placed.Select(p => (p.X, p.Y))], random, Room) is not { } at) break;
            placed.Add(new(placed.Count, at.X, at.Y, shrine));
        }
        return placed;
    }

    public static ServerObjectPoe2? ObjectOf(Table table, Placed placed, bool used) => table.Object is not { } type ? null
        : Poe2ServerObjects.InArea([new(type.Id, null, null, placed.X, placed.Y, 0)], new Dictionary<string, Poe2ServerObjects.ObjectType> { [type.Id] = type }, [])
            .FirstOrDefault() is { } o ? o with { Shrine = new(placed.Shrine.Row, used, []) } : null;
}
