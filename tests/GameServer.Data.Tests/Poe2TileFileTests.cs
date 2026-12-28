using System.Text;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Data.Tests;

/// <summary>A .tdt read front to back as the 1.0 client does (<c>0x142d93f40</c>), and the height a master file gives its
/// outer fill tiles, on made-up data. `lg.ps1 poe2 tdtscan` checks the first on every tile of the installation.</summary>
public class Poe2TileFileTests
{
    const string Table = "Metadata/Base.tdt\0Metadata/a.gt\0Metadata/b.gt\0Metadata/Own.tmd\0";
    static uint At(string s) => (uint)Table.IndexOf(s, StringComparison.Ordinal);
    static readonly uint A = At("Metadata/a.gt"), B = At("Metadata/b.gt");

    /// <summary>A 1 × 1 tile with its own key (corner grounds a b b a), sub-tile and vertex block; over a base tile when
    /// <paramref name="own"/> is given, with the fields its bits ask for, else on its own.</summary>
    internal static byte[] Tile(byte? own, uint[] corners, sbyte[] heights, string table = Table, string objects = "Metadata/Own.tmd", bool vertices = true)
    {
        var d = new List<byte>();
        void U32(uint v) => d.AddRange(BitConverter.GetBytes(v));
        void U16(int v) => d.AddRange(BitConverter.GetBytes((ushort)v));
        bool Has(int bit) => own is null || (own & bit) != 0;
        U32(15);
        U32((uint)table.Length);
        d.AddRange(Encoding.Unicode.GetBytes(table));
        U32(own is null ? uint.MaxValue : 0);
        if (own is { } flags) d.Add(flags);
        if (Has(1)) U32(uint.MaxValue);                                   // no mesh
        U32(uint.MaxValue);                                               // tag
        for (int i = 0; i < 4; i++) U32(uint.MaxValue);                   // edges
        d.AddRange([1, 1]);
        foreach (uint c in corners) U32(c);
        d.AddRange(heights.Select(h => (byte)h));
        d.AddRange([3, 3, 3, 3, 3, 3, 3, 3]);                             // points
        U16(vertices ? 0x3 : 0);                                                         // vertex grounds and heights
        if (Has(0x20)) d.Add(0);                                          // orientations
        if (Has(0x10)) d.Add(1);                                          // one hull plane
        U16(1);
        if (Has(0x10)) d.AddRange([0b011, 0]);                            // uniform, with a height map
        d.Add(0);
        if (Has(0x10)) d.Add(0xa0);                                       // one height for the sub-tile: 5
        if (vertices)
        {
            foreach (int c in new[] { 0, 1, 3, 2 }) U32(corners[c]);      // the vertices row by row
            foreach (int c in new[] { 0, 1, 3, 2 }) d.Add((byte)heights[c]);
        }
        if (Has(2)) U32((uint)table.IndexOf(objects + "\0", StringComparison.Ordinal));
        if (Has(4)) U32(uint.MaxValue);
        if (Has(0x10)) d.AddRange([0, 0, 0, 0, 0]);                       // the cell maps of version 11 and later
        if (Has(0x40)) { d.Add(1); U16(1); U16('x'); U16(1); U16('y'); }  // a string pair
        return [.. d];
    }

    static TileDef Read(byte own)
    {
        var files = new Dictionary<string, byte[]>
        {
            ["Metadata/Base.tdt"] = Tile(null, [A, A, A, A], [0, 0, 0, 0]),
            ["Metadata/Over.tdt"] = Tile(own, [A, B, B, A], [1, 2, 3, 4]),
        };
        return new TerrainCache(p => files.GetValueOrDefault(p)).Tile("Metadata/Over.tdt")!;
    }

    [Theory]
    [InlineData(0x08)]          // the block ends the file
    [InlineData(0x0a)]          // Oriath's DomesRoofTopAbyss_cv_01: the .tmd follows
    [InlineData(0x1a)]          // its st_01: the .tmd and the cell maps follow
    [InlineData(0x0e)]
    [InlineData(0x29)]
    [InlineData(0x4a)]          // a string pair at the end, which the client drops
    public void A_tile_over_a_base_tile_keeps_its_own_vertices_whatever_follows_them(byte own)
    {
        var tile = Read(own);

        Assert.Equal<string?[]>(["Metadata/a.gt", "Metadata/b.gt", "Metadata/a.gt", "Metadata/b.gt"], tile.VertexGrounds);
        Assert.Equal([1, 2, 4, 3], tile.VertexHeights.Select(h => (int)h));
    }

    /// <summary>The reader hands the vertices of a tile with its own key on even when the file has none
    /// (<c>0x1421813e0</c> clears the base tile's): the statue in G5_11's lower floor.</summary>
    [Fact]
    public void A_tile_with_its_own_key_does_not_take_the_base_tiles_vertices()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["Metadata/Base.tdt"] = Tile(null, [A, A, A, A], [5, 5, 5, 5]),
            ["Metadata/Over.tdt"] = Tile(0x08, [uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue], [0, 0, 0, 0], vertices: false),
        };
        var tile = new TerrainCache(p => files.GetValueOrDefault(p)).Tile("Metadata/Over.tdt")!;

        Assert.All([(0, 0), (1, 0), (0, 1), (1, 1)], v => Assert.Equal((null, 0), (tile.VertexGround(v.Item1, v.Item2), (int)tile.VertexHeight(v.Item1, v.Item2))));
    }

    /// <summary>The Gardens' "_blank" lawn tiles (G5_9) name an empty .tmd, and with it lose the base tile's spawner, which
    /// would place them without their mirror (<c>0x142180b80</c>).</summary>
    [Theory]
    [InlineData(0x0a, "Metadata/Own.tmd\0", "Metadata/Own.tmd", "Metadata/Own.tmd")]
    [InlineData(0x0a, "\0", "", null)]
    [InlineData(0x08, "\0", "", "Metadata/Own.tmd")]   // no file of its own: the base tile's
    public void A_tile_over_a_base_tile_can_name_no_objects_file(byte own, string end, string objects, string? expected)
    {
        var files = new Dictionary<string, byte[]>
        {
            ["Metadata/Base.tdt"] = Tile(null, [A, A, A, A], [0, 0, 0, 0]),
            ["Metadata/Over.tdt"] = Tile(own, [A, B, B, A], [1, 2, 3, 4], "Metadata/Base.tdt\0Metadata/a.gt\0Metadata/b.gt\0" + end, objects),
        };
        Assert.Equal(expected, new TerrainCache(p => files.GetValueOrDefault(p)).Tile("Metadata/Over.tdt")!.ObjectsFile);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("0", 0)]
    [InlineData("1", 1)]        // the Cenotes map's master
    public void Outer_fill_tiles_take_the_masters_override_height(string? text, int height)
    {
        var master = new Dictionary<string, string>();
        if (text is not null) master["OuterFillHeightOverride"] = text;
        var grid = new TileGrid(3, 2);
        var tile = new TileDef("outer.tdt", "", new TileKey { Width = 1, Height = 1 });

        Assert.Null(DungeonTiler.OuterGroundStart(grid, tile, (0, 0, 3, 2), fixHeights: false, master));

        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 3; x++) Assert.Equal(height, grid[x, y]!.Value.HeightOffset);
        Assert.Equal(height, grid.HeightAt(1, 1));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("0", false)]    // Ravine, Mesa: heights that nothing could settle stopped the generation
    public void A_master_that_gives_the_height_has_no_height_fixing(string? text, bool fixes)
    {
        var master = new Dictionary<string, string>();
        if (text is not null) master["OuterFillHeightOverride"] = text;

        Assert.Equal(fixes, DungeonTiler.FixesHeights(raised: true, new GroundType("a.gt", "a", 0), master));
        Assert.False(DungeonTiler.FixesHeights(raised: false, new GroundType("a.gt", "a", 0), master));
    }
}
