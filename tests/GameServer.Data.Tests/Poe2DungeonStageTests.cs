using System.Text;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Data.Tests;

/// <summary>Stages of the 1.0 dungeon generator on a made-up level: the third overlay pass (<c>0x142450f60</c>) and the
/// rooms that give their open vertices their own ground (<c>0x1423f4d00</c>). The real client's tile hashes of Aggorat
/// (G3_11) and of G3_2_1 depend on them.</summary>
public class Poe2DungeonStageTests
{
    static TerrainCache Files(Dictionary<string, string> files, byte[]? tile = null) =>
        new(p => p == "Metadata/a.tdt" ? tile : files.TryGetValue(p, out var s) ? [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(s)] : null);

    static string Arm(string tag, string dictionary, int ground, string slot) =>
        $"version 36\n{dictionary}\n1 0\n1 1\n\"{tag}\"\n1 1\nk 1 1 0 0 0 0 3 3 3 3 3 3 3 3 {ground} {ground} {ground} {ground} 0 0 0 0 0 0\n" +
        $"0 0 0\n0 0 0\n0 0 0\n0 0 0\n-1\n-1\n-1\n-1\n-1\n-1\n\"\"\n{slot}\n";

    const string TwoGrounds = "2\n\"Metadata/open.gt\"\n\"Metadata/walk.gt\"";

    [Theory]
    [InlineData("", TwoGrounds, 1, 1, true)]          // a fill room of one ground
    [InlineData("special1", TwoGrounds, 1, 1, true)]  // the reader empties the tag: a fill room too (incursion_01.arm)
    [InlineData("landmark", TwoGrounds, 1, 1, false)] // a tag
    [InlineData("special1", TwoGrounds, 1, 2, false)] // a slot of the other class of ground
    [InlineData("landmark", "1\n\"Metadata/open.gt\"", 1, 1, true)] // fewer than two dictionary entries: always
    public void A_room_gives_its_own_ground(string tag, string dictionary, int ground, int slotGround, bool own)
    {
        var files = Files(new()
        {
            ["Metadata/open.gt"] = "Open\n0 1 1 1",
            ["Metadata/walk.gt"] = "Walk\n0 0 0 0",
            ["Metadata/room.arm"] = Arm(tag, dictionary, ground, $"k 1 1 0 0 0 0 3 3 3 3 3 3 3 3 {slotGround} {slotGround} {slotGround} {slotGround} 0 0 0 0 0 0"),
        });
        Assert.NotEqual(files.Ground("Metadata/open.gt")!.Flags & 4, files.Ground("Metadata/walk.gt")!.Flags & 4);
        var room = DungeonRoomSet.Parse(files, "Metadata/room.arm", 1, 0xff)!;
        Assert.Equal(own, DungeonTiler.OwnGround(files, room));
    }

    const string Slot = "k 1 1 0 0 0 0 3 3 3 3 3 3 3 3 0 0 0 0 0 0 0 0 0 0";

    [Theory]
    [InlineData("0 0 1", 1)]
    [InlineData("0 1 0", 1)]
    [InlineData("0 0 0", 0)]
    public void The_third_overlay_switch_runs_a_pass_over_the_finished_record(string switches, int placed)
    {
        var files = Files(new()
        {
            ["Metadata/level.dgr"] = "version 25\nSize: 1 1\nMasterFile: \"master.tsi\"\nNodes: 1\nEdges: 0\n\"\"\n\"\"\n\"\"\nDefault%: 0 0 0\n0\n" +
                "0 0 0 \"hall\" I 0 100 0 0 0 0 0 0 0 0 N 0\n",
            ["Metadata/master.tsi"] = "version 3\nRoomUnitSize 8\nRoomOverlap 0\nRoomSet \"rooms.rs\"\nFillTiles \"fills.gft\"\nOverlays \"overlays.toy\"\n",
            ["Metadata/rooms.rs"] = "version 2\n1 \"Metadata/hall.arm\"\n",
            // A hall of 8 x 8 plain slots, which the fill gives the tile a.tdt; the room's own inner vertices are a ring of
            // ground 1 around open ground 2.
            ["Metadata/a.gt"] = "A\n0 1 1 1",
            ["Metadata/b.gt"] = "B\n0 0 0 0",
            ["Metadata/fills.gft"] = "version 2\n\"default\"\n1 \"Metadata/a.tdt\"\n",
            ["Metadata/hall.arm"] = "version 36\n2\n\"Metadata/b.gt\"\n\"Metadata/a.gt\"\n8 0\n1 1\n\"hall\"\n1 1\nk 8 8 0 0 0 0 24 24 24 24 24 24 24 24 0 0 0 0 0 0 0 0 0 0\n" +
                "0 0 0\n0 0 0\n0 0 0\n0 0 0\n-1\n-1\n-1\n-1\n-1\n-1\n\"\"\n" + string.Concat(Enumerable.Repeat(string.Join(' ', Enumerable.Repeat(Slot, 8)) + "\n", 8)) +
                string.Join(' ', from y in Enumerable.Range(0, 7) from x in Enumerable.Range(0, 7) select x is 0 or 6 || y is 0 or 6 ? 1 : 2) + "\n",
            ["Metadata/overlay.arm"] = Arm("", "1\n\"Metadata/a.gt\"", 1, "n"),
            ["Metadata/overlays.toy"] = $"version 1\n{switches} +OverlayFeatureRooms +OverlayFeatureRoomOverlap\n100 \"Metadata/overlay.arm\" I limit=1\n",
        }, Poe2TileFileTests.Tile(null, [uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue], [0, 0, 0, 0]));
        var notes = new List<string>();
        new DungeonTiler(files, new LevelRandom(1), notes, ExtraRoomPool.Create(_ => null, [])).Generate("Metadata/level.dgr", 0);
        Assert.Equal(placed, notes.Count(n => n.StartsWith("overlay overlay.arm", StringComparison.Ordinal)));
    }

    /// <summary>The reader keeps one orientation, the last word's (<c>0x142db1650</c>). G4_1_2, G4_9_, G5_3_1 and G5_8_1
    /// have such lines.</summary>
    [Theory]
    [InlineData("", 8)]
    [InlineData(" R90", 1)]
    [InlineData(" I FR270", 7)]
    [InlineData(" I FI R180 FR180", 6)]
    public void Of_a_fill_tiles_orientations_the_last_stands(string words, int orientation)
    {
        var files = Files(new() { ["Metadata/fills.gft"] = $"version 2\n\"default\"\n1 \"Metadata/a.tdt\"{words}\n" });
        Assert.Equal(orientation, Assert.Single(files.FillTiles("Metadata/fills.gft")["default"]).Orientation);
    }

    /// <summary>A room under a virtual door type is filed under the first edge of it too (<c>0x1423f72f0</c>), and a fill
    /// room counts each time. G3_12's open rooms have such edges.</summary>
    [Theory]
    [InlineData("", 3)]
    [InlineData("virtual\nMetadata/plain.et 1\nMetadata/plain.et 0\n0 0", 6)]
    public void A_fill_room_of_a_virtual_edge_type_counts_twice(string type, int weight)
    {
        var files = Files(new()
        {
            ["Metadata/plain.et"] = "Plain\nwildcard\nwildcard\n0 1 0\n",
            ["Metadata/side.et"] = $"Side\nwildcard\nwildcard\n0 1 0\n{type}\n",
            ["Metadata/a.gt"] = "A\n0 1 1 1",
            ["Metadata/fill.arm"] = Arm("", "2\n\"Metadata/a.gt\"\n\"Metadata/side.et\"", 1, "n").Replace("k 1 1 0 0 0 0", "k 1 1 2 2 2 2"),
            ["Metadata/rooms.rs"] = "version 2\n3 \"Metadata/fill.arm\"\n",
        });
        var set = new DungeonRoomSet(files, "Metadata/rooms.rs");
        Assert.Equal(weight, set.FillSizes("Metadata/a.gt").Sum(s => s.Weight));
        Assert.Equal(weight, set.FillRooms("Metadata/a.gt", 1, 1).Sum(r => r.Weight));
    }

    /// <summary>Fourteen lines of the installation have no space behind the weight (G4_4_1, G5_5).</summary>
    [Theory]
    [InlineData("25 \"Metadata/a.tdt\" FI", 25, 16)]
    [InlineData("25\"Metadata/a.tdt\" FI", 25, 16)]
    [InlineData("\"Metadata/a.tdt\"", 1, 0xff)]
    public void A_tile_lists_weight_may_touch_the_name(string line, int weight, int mask)
    {
        var files = Files(new() { ["Metadata/tiles.tst"] = $"version 2\n{line}\n" });
        Assert.Equal((weight, "Metadata/a.tdt", mask), Assert.Single(files.TileList("Metadata/tiles.tst")));
    }

    /// <summary>The Trial of Chaos (G3_10, level 38) ends without the way to the trialmaster.</summary>
    [Theory]
    [InlineData(38, "end_lowlevel", 1)]
    [InlineData(75, "end", 2)]
    public void The_trial_of_chaos_ends_by_the_areas_level(int level, string tag, int descriptions)
    {
        var graph = new TileGraph { Nodes = [new GraphNode { Tag = "entrance" }, new GraphNode { Tag = "end", Descriptions = ["teleport1", "end"] }] };
        DungeonTiler.UltimatumGraph(graph, level);
        Assert.Equal(["entrance", tag], graph.Nodes.Select(n => n.Tag));
        Assert.Equal(descriptions, graph.Nodes[1].Descriptions.Count);
    }

    [Theory]
    [InlineData(0, "abcd")]
    [InlineData(1, "dabc")]
    [InlineData(2, "cdab")]
    [InlineData(3, "bcda")]
    [InlineData(4, "adcb")]
    [InlineData(5, "badc")]
    public void An_estate_rooms_projection_key_turns_with_it(int orientation, string key) => Assert.Equal(key, EstatePlugin.Turn("abcd", orientation));

    static (EstatePlugin Plugin, DungeonMap Upper, DungeonMap Lower) Estate(int orientation, List<string> notes)
    {
        var files = Files(new()
        {
            ["Metadata/a.gt"] = "A\n0 1 1 1",
            ["Metadata/Upper_Left/a.arm"] = Arm("", "1\n\"Metadata/a.gt\"", 1, "n"),
            ["Metadata/Lower_Left/a.arm"] = Arm("", "1\n\"Metadata/a.gt\"", 1, "n"),
        });
        var upper = new DungeonMap(2, 2, 1, 0);
        var lower = new DungeonMap(2, 2, 1, 0);
        upper.Place(DungeonRoomSet.Parse(files, "Metadata/Upper_Left/a.arm", 1, 0xff), orientation, 1, 1, 1, 0, 0, [], null, true, false, 1, 0, null);
        lower.Place(null, 0, 1, 1, 1, 0, 0, [], null, true, false, 3, 0, null);
        return (new EstatePlugin(files, new LevelRandom(1), notes), upper, lower);
    }

    static Dictionary<string, IReadOnlyList<string>> Groups(string key) =>
        new() { ["Left_" + key] = ["Metadata/Upper_Left/a.arm", "Metadata/Lower_Left/a.arm"] };

    /// <summary>G5_11's lower floor keeps a place of the same size under each upper room (<c>0x142286360</c>).</summary>
    [Fact]
    public void The_estates_lower_floor_gets_a_node_under_each_upper_room()
    {
        var (plugin, upper, _) = Estate(0, []);
        var empty = new TileGraph();
        plugin.Graph(empty, 0, upper, Groups("abcd"));
        var added = Assert.Single(empty.Nodes);
        Assert.Equal((34, 11), (added.X, added.Y));
        Assert.Equal(["template", "size:1x1"], added.Descriptions);

        var near = new TileGraph { Nodes = [new GraphNode { X = 30, Y = 20 }] };
        plugin.Graph(near, 0, upper, Groups("abcd"));
        Assert.Equal(["size:1x1"], Assert.Single(near.Nodes).Descriptions);

        var tagged = new TileGraph { Nodes = [new GraphNode { X = 30, Y = 20, Tag = "entrance" }] };
        plugin.Graph(tagged, 0, upper, Groups("abcd"));
        Assert.Empty(Assert.Single(tagged.Nodes).Descriptions);
    }

    /// <summary>The hook sees the graph as it was turned (<c>0x142444e72</c>, then <c>0x142444f19</c>): the mirrored estate of
    /// seeds 4 to 6 stopped when it came before the turn.</summary>
    [Fact]
    public void In_a_mirrored_estate_the_turned_graphs_node_is_found()
    {
        var (_, upper, _) = Estate(4, []);
        var graph = new TileGraph { Width = 2, Height = 2, Nodes = [new GraphNode { X = 11, Y = 11 }] };
        graph.Turn(4, _ => throw new InvalidOperationException(), tileGraph: false);
        new EstatePlugin(Files([]), new LevelRandom(1), []).Graph(graph, 4, upper, Groups("abcd"));
        Assert.Equal(["size:1x1"], Assert.Single(graph.Nodes).Descriptions);
    }

    /// <summary>The room below is one of the upper room's key, turned as it is (<c>0x142286b80</c>).</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(6)]
    public void The_estates_lower_rooms_follow_the_upper_ones(int orientation)
    {
        var (plugin, upper, lower) = Estate(orientation, []);
        plugin.Project(upper, lower, Groups("abcd"), Groups("abcd"));
        Assert.Equal(("Metadata/Lower_Left/a.arm", orientation), (lower.Rooms[0].Room!.Path, lower.Rooms[0].Orientation));

        Assert.Throws<InvalidOperationException>(() => plugin.Project(upper, lower, Groups("abcd"), Groups("aabb")));
    }
}
