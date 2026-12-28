using System.Buffers.Binary;
using System.Text;
using GameServer.Core.Protocol;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Data.Tests;

/// <summary>The PoE2 side of the generator's inputs (<see cref="Poe2Data"/>, <see cref="TerrainFileCensus"/>), on
/// synthetic tables and files laid out as PoE2's (no game data in the repository).</summary>
public class Poe2TerrainTests
{
    [Theory]
    [InlineData("Data/WorldAreas.datc64", "Data/Balance/WorldAreas.datc64")]
    [InlineData("Data/Topologies.datc64", "Data/Balance/Topologies.datc64")]
    [InlineData("Data/Balance/WorldAreas.datc64", "Data/Balance/WorldAreas.datc64")]
    [InlineData("Metadata/Terrain/Gallows/Act1/1_2/master.tsi", "Metadata/Terrain/Gallows/Act1/1_2/master.tsi")]
    public void TablePathsMoveUnderBalance(string input, string expected) => Assert.Equal(expected, Poe2Data.Path(input));

    /// <summary>A .datc64: u32 count, the rows, 8 × 0xbb, then the variable data (offsets count from the 0xbb run).</summary>
    sealed class DatBuilder(int rowSize, int rows)
    {
        readonly byte[] _rows = new byte[rowSize * rows];
        readonly List<byte> _var = [.. Enumerable.Repeat((byte)0xbb, 8)];

        public void U8(int row, int at, byte v) => _rows[row * rowSize + at] = v;
        public void U16(int row, int at, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(_rows.AsSpan(row * rowSize + at), v);
        public void I32(int row, int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(_rows.AsSpan(row * rowSize + at), v);
        void U64(int row, int at, ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(_rows.AsSpan(row * rowSize + at), v);

        public void String(int row, int at, string s)
        {
            U64(row, at, (ulong)_var.Count);
            _var.AddRange(Encoding.Unicode.GetBytes(s + "\0"));
        }

        public void Ref(int row, int at, int value)
        {
            U64(row, at, value < 0 ? 0xfefefefefefefefe : (ulong)value);
            U64(row, at + 8, value < 0 ? 0xfefefefefefefefe : 0);
        }

        public void I32List(int row, int at, params int[] values)
        {
            U64(row, at, (ulong)values.Length);
            U64(row, at + 8, (ulong)_var.Count);
            foreach (int v in values) _var.AddRange(BitConverter.GetBytes(v));
        }

        public void RefList(int row, int at, params int[] rowsRef)
        {
            U64(row, at, (ulong)rowsRef.Length);
            U64(row, at + 8, (ulong)_var.Count);
            foreach (int r in rowsRef) { _var.AddRange(BitConverter.GetBytes((ulong)r)); _var.AddRange(new byte[8]); }
        }

        public byte[] Build() => [.. BitConverter.GetBytes(rows), .. _rows, .. _var];
    }

    [Fact]
    public void Poe2AreaReadsPoe2Offsets()
    {
        // WorldAreas rows of 0x2e0 bytes, Topologies of 0x44 (PoE2 0.5.5f).
        var areas = new DatBuilder(0x2e0, 2);
        areas.String(0, 0, "G1_town");
        areas.U8(0, 0x14, 1);
        areas.U16(0, 0x2a, 0x3f70);
        areas.RefList(0, 0x60, 0);
        areas.I32(0, 0x1b4, 1);
        areas.String(1, 0, "G1_4");
        areas.U16(1, 0x2a, 53098);
        areas.RefList(1, 0x60, 1, 2);
        areas.I32(1, 0x1b4, 2);
        var tops = new DatBuilder(0x44, 3);
        tops.String(0, 8, "Metadata/town.tgr");
        tops.I32List(0, 0x2c, 0);
        tops.I32(0, 0x40, 57);
        tops.String(1, 8, "Metadata/forest_E_N.tgr");
        tops.I32List(1, 0x1c, 1, 2, 8, 8); // the exit sides, not the orientations
        tops.I32List(1, 0x2c, 0, 1, 2, 3);
        tops.I32(1, 0x40, 57);
        tops.String(2, 8, "Metadata/forest_E_S.tgr");
        tops.I32List(2, 0x2c, 4, 5, 6, 7);
        tops.I32(2, 0x40, 57);
        var files = new Dictionary<string, byte[]>
        {
            ["Data/Balance/WorldAreas.datc64"] = areas.Build(),
            ["Data/Balance/Topologies.datc64"] = tops.Build(),
        };
        byte[]? Read(string p) => files.GetValueOrDefault(p);

        var town = Poe2Data.LoadArea(Read, "G1_town", 15);
        Assert.True(town.IsTown);
        Assert.Equal(0x3f70, town.Hash16);
        Assert.Equal(1, town.AreaType);
        Assert.Equal(Poe2Build.Is100 ? 58 : 57, town.DefaultVariant);
        Assert.Equal("Metadata/town.tgr", Assert.Single(town.Topologies).Graph);

        var forest = Poe2Data.LoadArea(Read, "G1_4", 4);
        Assert.False(forest.IsTown);
        Assert.Equal(["Metadata/forest_E_N.tgr", "Metadata/forest_E_S.tgr"], forest.Topologies.Select(t => t.Graph));
        Assert.Equal([0, 1, 2, 3], forest.Topologies[0].Orientations);
        Assert.Equal([4, 5, 6, 7], forest.Topologies[1].Orientations);
        Assert.All(forest.Topologies, t => Assert.Equal(57, t.Variant));
        Assert.Equal(["Metadata/forest_E_S.tgr"], forest.SubArea!("G1_4")!.Skip(1).Select(t => t.Graph));
    }

    /// <summary>The islands of Act 4 have the terrain plugin ShipPlugin, whose hook (1.0 0x14228f100) adds the world area
    /// G4_ship beside the level, before the graph's own sub-areas (0x14244e670), with the draws of any sub-area. Without it
    /// every later draw of the nine areas is shifted (the client's G4_1_1 28 and G4_11_1b 15).</summary>
    [Fact]
    public void The_ship_plugin_adds_the_ship_before_the_graphs_sub_areas()
    {
        var areas = new DatBuilder(0x2e0, 3);
        string[] ids = ["G4_1_1", "G4_ship", "Cave"];
        for (int i = 0; i < 3; i++)
        {
            areas.String(i, 0, ids[i]);
            areas.RefList(i, 0x60, i);
            areas.I32(i, 0x1b4, 2);
            areas.Ref(i, 0x1cc, i == 0 ? 1 : -1);
            areas.Ref(i, 0x20e, -1);
        }
        var tops = new DatBuilder(0x44, 3);
        for (int i = 0; i < 3; i++)
        {
            tops.String(i, 8, $"Metadata/{ids[i]}.dgr");
            tops.I32List(i, 0x2c, i);
            tops.I32(i, 0x40, 1);
        }
        var plugins = new DatBuilder(14, 2);
        plugins.String(0, 0, "UltimatumPlugin");
        plugins.String(1, 0, "ShipPlugin");
        const string graph = "version 25\nSize: 1 1\nMasterFile: \"m.tsi\"\nNodes: 1\nEdges: 0\n\"\"\n\"\"\n\"\"\nDefault%: 0 0 0\n0\n" +
            "12 12 0 \"boat\" (best) 1 \"subarea=Cave\" 100 0 0 0 0 0 0 0 0 N 0\n";
        var files = new Dictionary<string, byte[]>
        {
            ["Data/Balance/WorldAreas.datc64"] = areas.Build(),
            ["Data/Balance/Topologies.datc64"] = tops.Build(),
            ["Data/Balance/TerrainPlugins.datc64"] = plugins.Build(),
            ["Metadata/G4_1_1.dgr"] = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(graph)],
        };
        byte[]? Read(string p) => files.GetValueOrDefault(p);
        (string?, string[], long) Added(string id)
        {
            var area = Poe2Level.LoadArea(Read, id, 1);
            var rng = new LevelRandom(1);
            var added = LevelGenerator.SubAreas(new TerrainCache(Read), area, "Metadata/G4_1_1.dgr", 1, ExtraRoomPool.Create(Read, []), rng, []);
            return (area.Plugin, [.. added.Select(a => $"{a.Graph} {a.Orientation}")], rng.Draws);
        }

        var (plugin, graphs, draws) = Added("G4_1_1");
        Assert.Equal("ShipPlugin", plugin);
        Assert.Equal(["Metadata/G4_ship.dgr 1", "Metadata/Cave.dgr 2"], graphs);
        Assert.Equal(2, draws); // Next(840) each; Next(1) takes no value from the generator
        (plugin, graphs, draws) = Added("Cave");
        Assert.Null(plugin);
        Assert.Equal(["Metadata/Cave.dgr 2"], graphs);
        Assert.Equal(1, draws);
    }

    /// <summary>Synthetic PoE2 version 25 graph with Clearfell-style edge points.</summary>
    const string Graph = """
        version 25
        Size: 30 20
        MasterFile: "Metadata/Test/master.tsi"
        Nodes: 3
        Edges: 2
        ""
        ""
        ""
        10 12 1 0 "town" I 3 "default" "entrance1" "entrance2north" 100 0 0 0 0 0 0 0 0 1 1
        300 200 2 0 1 "" (any) 0 100 0 0 0 0 0 0 0 0 1 1
        500 400 1 1 "boss" (best) 1 "unique1" 60 2 0 0 0 0 0 0 0 0 0
        0 1 1 120 150 100 0 0 "Metadata/Test/path.et" 0 0
        1 2 0 100 1 0 "Metadata/Test/path.et" 0 0
        """;

    [Fact]
    public void Version25GraphParses()
    {
        var g = TileGraph.Parse(Graph);
        Assert.Equal(25, g.Version);
        Assert.Equal((30, 20), (g.Width, g.Height));
        Assert.Equal("Metadata/Test/master.tsi", g.MasterFile);
        Assert.Equal(3, g.Nodes.Count);
        Assert.Equal(2, g.Edges.Count);
        var town = g.Nodes[0];
        Assert.Equal(("town", 0, (10, 12)), (town.Tag, (int)town.Orientation, (town.X, town.Y)));
        Assert.Equal(["default", "entrance1", "entrance2north"], town.Descriptions);
        Assert.True(town.LockX && town.LockY);
        var boss = g.Nodes[2];
        Assert.Equal(("boss", 60, 2), (boss.Tag, boss.Exist, boss.Height));
        Assert.False(boss.LockX || boss.LockY);
        Assert.Equal([(120, 150)], g.Edges[0].Points);
        Assert.Equal((g.Nodes[0], g.Nodes[1], 100), (g.Edges[0].A, g.Edges[0].B, g.Edges[0].Exist));
        Assert.Equal(1, g.Edges[1].Chirality);
    }

    [Fact]
    public void CensusListsFilesAndMissingOnes()
    {
        static byte[] Text(string s) => [0xff, 0xfe, .. Encoding.Unicode.GetBytes(s)];
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Metadata/Test/graph.tgr"] = Text(Graph),
            ["Metadata/Test/master.tsi"] = Text("version 3\r\nTileSet \"tiles.tst\"\r\nCritters \"critters.clt\"\r\n"),
            ["Metadata/Test/tiles.tst"] = Text("\"Metadata/Test/missing.tdt\"\r\n"),
            ["Metadata/Test/path.et"] = Text("Path #ffffff\r\nwildcard\r\n\"Metadata/Test/path.gt\"\r\n0 3 0 0 0\r\n"),
            ["Metadata/Test/path.gt"] = Text("path\r\n"),
        };
        var census = TerrainFileCensus.Run(new TerrainCache(p => files.GetValueOrDefault(p)), ["Metadata/Test/graph.tgr"]);
        var byPath = census.ToDictionary(e => e.Path, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("25", byPath["Metadata/Test/graph.tgr"].Version);
        Assert.Equal("3", byPath["Metadata/Test/master.tsi"].Version);
        Assert.All(census, e => Assert.Null(e.Error));
        Assert.True(byPath["Metadata/Test/missing.tdt"].Missing);
        Assert.True(byPath["Metadata/Test/critters.clt"].Missing);
        Assert.False(byPath["Metadata/Test/path.gt"].Missing);
    }
}
