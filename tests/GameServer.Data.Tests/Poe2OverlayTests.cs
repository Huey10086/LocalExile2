using System.Text;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Data.Tests;

/// <summary>Where the 1.0 client lets an overlay room go (<c>0x1423fd5a0</c> closes the map's cells, <c>0x1423fe310</c>
/// tests a spot, <c>0x1423feec0</c> places the room), on a made-up map. The Grim Tangle's and Sandswept Marsh's tile
/// hashes of the real client depend on each of them.</summary>
public class Poe2OverlayTests
{
    const string Ground = "Metadata/a.gt", Edge = "Metadata/a.et";

    static TerrainCache Files()
    {
        var files = new Dictionary<string, string>
        {
            [Ground] = "A\n1 1 1 0 0",
            [Edge] = "AEdge\nMetadata/a.gt\nMetadata/a.gt\n0 1 0",
            ["Metadata/special.arm"] = Arm("special3"),
            ["Metadata/signpost.arm"] = Arm("post_cnr"),
        };
        return new TerrainCache(p => files.TryGetValue(p, out var s) ? Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(s)).ToArray() : null);
    }

    /// <summary>A 1 × 1 room as the .arm files write one: version 36, no dictionary, unit 1 with overlap 0, the tag.</summary>
    static string Arm(string tag) =>
        $"version 36\n0\n1 0\n1 1\n\"{tag}\"\n1 1\nk 1 1 0 0 0 0 3 3 3 3 3 3 3 3 0 0 0 0 0 0 0 0 0 0\n0 0 0 0\n-1\n-1\n-1\n-1\n-1\n-1\n\"\"\nn\n";

    static TileKey Key(int size, int edgeSide = -1)
    {
        var key = new TileKey { Width = (byte)size, Height = (byte)size };
        for (int i = 0; i < 4; i++)
        {
            key.Grounds[i] = Ground;
            key.PointA[i] = key.PointB[i] = (byte)(3 * size);
        }
        if (edgeSide >= 0)
        {
            key.Edges[edgeSide] = Edge;
            key.PointA[edgeSide] = 1;
        }
        return key;
    }

    /// <summary>A map of open 1 × 1 tiles, every vertex at height 5, and one pass over it with one overlay room of no
    /// tiles; returns what the pass noted.</summary>
    static (List<string> Notes, TileGrid Grid) Run(TileKey key, int size, params PlacedRoom[] rooms)
    {
        var files = Files();
        var grid = new TileGrid(size, size) { GroundFlags = g => files.Ground(g)?.Flags ?? 0 };
        var tile = new TileDef("Metadata/open.tdt", "", Key(1)) { VertexGrounds = [Ground, Ground, Ground, Ground], VertexHeights = [5, 5, 5, 5] };
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++) grid.Place(tile, 0, x, y, 0);
        var overlay = new RoomDef("Metadata/overlay.arm", "", key, new RoomSlot[key.Width, key.Height]);
        var group = new OverlayGroup(key, 0x18, [new OverlayRoom(overlay, 1, 1, 100, [])]);
        var rng = new LevelRandom(1);
        var notes = new List<string>();
        var tiler = new RoomTiler(rng, grid, 0, 0, new TileStore(files, []));
        new Overlays(files, rng, notes, grid, 0, 0, size, size, tiler, rooms, 0, dungeon: true).Run(new OverlayPass(3, 1, [group]), saveTiles: false);
        return (notes, grid);
    }

    [Theory]
    [InlineData("Metadata/special.arm", "", true)]
    [InlineData("Metadata/signpost.arm", "post_cnr", false)]
    public void ASpecialRoomLosesItsTagAndTakesOverlays(string arm, string tag, bool open)
    {
        var room = Files().Room(arm)!;
        Assert.Equal(tag, room.Tag);
        var (notes, _) = Run(Key(1), 1, new PlacedRoom(room, 0, 0, 1, 1, []));
        Assert.Equal(open, notes.Any(n => n.StartsWith("overlay overlay.arm", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    public void AnEdgeMayNotRunOutOfTheMap(int side, bool fits)
    {
        var (notes, _) = Run(Key(1, side), 1);
        Assert.Equal(fits, notes.Any(n => n.StartsWith("overlay overlay.arm", StringComparison.Ordinal)));
    }

    [Fact]
    public void TheVerticesInsideAnOverlayLoseTheirHeight()
    {
        var (notes, grid) = Run(Key(2), 2);
        Assert.Contains(notes, n => n.StartsWith("overlay overlay.arm", StringComparison.Ordinal));
        Assert.Equal((0, 0), ((int)grid.Corner(1, 1).Height, grid.Corner(1, 1).Flags & 2));
        Assert.Equal((5, 2), ((int)grid.Corner(0, 1).Height, grid.Corner(0, 1).Flags & 2));
    }
}
