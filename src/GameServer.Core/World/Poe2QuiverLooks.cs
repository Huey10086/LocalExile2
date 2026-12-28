using System.Globalization;
using System.Text.Json;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// Where the model shows a bow's quiver and arrow, as the 1.0 client's own function that dresses a model from inventories
/// does it (0x142b85980, build 27491293). The model's visual slots (names at 0x14342eaa0) are MainHand 0, OffHand 1, the
/// second set's 2 and 3, and the quivers' own: Quiver 11, Quiver2 12. A record's bone follows from its slot (0x1418dcda0):
/// the off hand's is L_Weapon, the hand that holds the bow, the quiver slots' is Back.
/// <list type="bullet">
/// <item>A quiver goes from the off hand's slot to its set's quiver slot.</item>
/// <item>Beside a bow the off hand's slot holds an arrow: type 0x79 (ItemClasses row 120 VisualBowArrow + 1), its art by
/// data/poe2/arrow-looks.json (ArrowSpearOverrides; scripts/re/poe2/arrow_looks.py) from the look the quiver shows, else
/// the bow's, else the table's first row.</item>
/// <item>A bow without a quiver gets the default one in the quiver slot (0x142b85680: type 0x7d, DefaultQuiver).</item>
/// </list>
/// The client does this to a finished record, so a skin of the off hand goes with the quiver and names the arrow.
/// </summary>
public sealed class Poe2QuiverLooks(ushort defaultArrow, IReadOnlyDictionary<ushort, ushort> arrows, IReadOnlyDictionary<ushort, int>? rows = null)
{
    public const string DefaultPath = "data/poe2/arrow-looks.json";

    public const byte QuiverSlot = 11, Quiver2Slot = 12;

    /// <summary>Record types: ItemClasses row + 1 of Bow, Quiver and VisualBowArrow, and the no-weapon type.</summary>
    public const byte BowType = 14, QuiverType = 21, ArrowType = 0x79, NoType = 0x7d;

    /// <summary>ItemVisualIdentity DefaultQuiver's HASH16, the constant in 0x142b85680.</summary>
    public const ushort DefaultQuiver = 0x328b;

    /// <summary>The records' sheath bytes (+0x78): an arrow's (0x142b85c92) and the default quiver's (0x142b85771).</summary>
    public const byte ArrowSheath = 0xb, DefaultQuiverSheath = 0xc;

    /// <summary>Without the table: quivers still go to their slots, no arrow is shown.</summary>
    public static readonly Poe2QuiverLooks Empty = new(0, new Dictionary<ushort, ushort>());

    static readonly Lazy<Poe2QuiverLooks> Loaded = new(() => Load());

    /// <summary>The table in <see cref="DefaultPath"/>, loaded on first use.</summary>
    public static Poe2QuiverLooks Current => Loaded.Value;

    public static Poe2QuiverLooks Load(string path = DefaultPath) => File.Exists(path) ? Parse(File.ReadAllText(path)) : Empty;

    public static Poe2QuiverLooks Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return new(doc.RootElement.GetProperty("default").GetUInt16(), doc.RootElement.GetProperty("arrows").EnumerateObject()
            .ToDictionary(a => ushort.Parse(a.Name, CultureInfo.InvariantCulture), a => a.Value.GetUInt16()),
            !doc.RootElement.TryGetProperty("rows", out var rows) ? null
                : rows.EnumerateObject().ToDictionary(r => ushort.Parse(r.Name, CultureInfo.InvariantCulture), r => r.Value.GetInt32()));
    }

    /// <summary>The ProjectileOverrides row of the arrow a look has: what an arrow in the ground (Lightning Rod's) is drawn
    /// by. Null when the look has none, or the table is one from before the field.</summary>
    public int? Row(VisibleItem? item) => item is not null && rows is not null && rows.TryGetValue(Shown(item), out int row) ? row : null;

    /// <summary>The records of a model, by equipment row and dressed in the cosmetics, with quivers and arrows in the
    /// slots the client gives them; the same list when there is neither a bow nor a quiver.</summary>
    public IReadOnlyList<VisibleItem> Place(IReadOnlyList<VisibleItem> looks)
    {
        if (!Poe2Build.Is100 || !looks.Any(v => v.Slot <= 3 && v.VisualIdentity != 0 && v.Type is BowType or QuiverType)) return looks;
        var placed = looks.ToList();
        foreach (var (main, off, back) in new (byte, byte, byte)[] { (0, 1, QuiverSlot), (2, 3, Quiver2Slot) })
        {
            var bow = placed.Find(v => v.Slot == main && v is { Type: BowType, VisualIdentity: not 0 });
            var quiver = placed.Find(v => v.Slot == off && v is { Type: QuiverType, VisualIdentity: not 0 });
            if (quiver is not null) placed[placed.IndexOf(quiver)] = quiver with { Slot = back };
            if (bow is null) continue;
            ushort arrow = Arrow(quiver) ?? Arrow(bow) ?? defaultArrow;
            if (arrow != 0) placed.Add(new(off, arrow, Type: ArrowType) { ArtOnly = true, Sheath = ArrowSheath });
            if (quiver is null) placed.Add(new(back, DefaultQuiver, Type: NoType) { ArtOnly = true, Sheath = DefaultQuiverSheath });
        }
        return placed;
    }

    // The look a record shows (+0x18: the skin over the item's own).
    static ushort Shown(VisibleItem item) => item.SkinVisual != 0 ? item.SkinVisual : item.VisualIdentity;

    ushort? Arrow(VisibleItem? item) => item is not null && arrows.TryGetValue(Shown(item), out ushort arrow) ? arrow : null;
}
