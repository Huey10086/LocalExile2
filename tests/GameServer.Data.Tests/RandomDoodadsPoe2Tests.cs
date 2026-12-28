using System.Text;
using GameServer.Data.Terrain.Generation;
using RoomDoodad = GameServer.Data.Terrain.RoomDoodad;

namespace GameServer.Data.Tests;

/// <summary>Which doodads of the stage close the ground. Seen on the client's own maps of G3_11 and G2_1: a .ddt's random doodads stand on it and
/// close nothing, the same models placed by a room do; a .ddt's fixed lines at the vertices are handed on as closing ones (read at 0x14244b5b0).</summary>
public class RandomDoodadsPoe2Tests
{
    static readonly byte[] Prop = Encoding.ASCII.GetBytes("version 2\nextends \"nothing\"\n\nBaseEvents\n{\n\tclient_only = true\n}\n\nPositioned\n{\n\tstatic = true\n}\n");

    // One open tile whose flags word (4) lets random doodads stand on it, a rock with a hull, and one doodad table.
    static TerrainCache Files(string table)
    {
        var tdt = new byte[8 + 2 + 58 + 4];
        (tdt[0], tdt[4]) = (12, 1);
        tdt[10 + 28] = tdt[10 + 29] = 1;   // its size
        tdt[10 + 58] = 4;
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["open.tdt"] = tdt,
            ["rock.ao"] = Encoding.ASCII.GetBytes("version 2\nHull\n{\n\twalk_circle = \"0 0 1\"\n}\n"),
            ["ground.ddt"] = Encoding.ASCII.GetBytes(table),
            ["Metadata/MiscellaneousObjects/DoodadNoOverlap.ot"] = Prop,
            ["Metadata/MiscellaneousObjects/DoodadNoOverlap3.ot"] = Prop,
            ["Prop.ot"] = Prop,
        };
        return new TerrainCache(path => files.GetValueOrDefault(path));
    }

    static (DoodadStage Stage, Walkability Map, byte[] Before) Run(string table, params RoomDoodad[] room)
    {
        var tile = new TileDef("open.tdt", "", new TileKey { Width = 1, Height = 1 });
        var grid = new TileGrid(4, 4);
        for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) grid.Place(tile, 0, x, y, 0);
        var map = Walkability.Build(grid, _ => new TileWalk([0], [new SubTileWalk(0x03, 0, null)]));
        byte[] before = [.. map.Walk];
        var stage = new DoodadStage(Files(table), new LevelRandom(1), grid, map, []);
        var rooms = room.Length == 0 ? new List<PlacedRoom>() :
            [new PlacedRoom(new RoomDef("room.arm", "", new TileKey { Width = 4, Height = 4 }, new RoomSlot[0, 0]) { Doodads = room }, 0, 0, 4, 4, [])];
        stage.Run([new DoodadRecord(0, 0, 4, 4, new() { ["Doodads"] = "ground.ddt" }, "master.dgr", rooms)]);
        return (stage, map, before);
    }

    const string Random = "version 3 4\nDefault\n1 \"rock.ao\"\n";

    [Fact]
    public void A_random_doodad_stands_on_the_ground_and_closes_nothing()
    {
        var (stage, map, before) = Run(Random);
        Assert.NotEmpty(stage.Placed);
        Assert.All(stage.Placed, d => Assert.Equal("rock.ao", d.Model));
        Assert.Equal(before, map.Walk);
    }

    [Fact]
    public void The_same_model_closes_the_ground_at_a_vertex_and_in_a_room()
    {
        var (atVertices, map, before) = Run("version 3 0\nDefault\nAll \"rock.ao\" 0\n");
        Assert.Equal(9, atVertices.Placed.Count);   // the inner vertices of 4 x 4 tiles
        Assert.All(atVertices.Placed, d => Assert.Equal(0, map.Walk[d.Y * map.Width + d.X]));
        Assert.NotEqual(before, map.Walk);

        var (inRoom, roomMap, _) = Run("version 3 0\nDefault\n", new RoomDoodad(40, 30, "rock.ao", "Prop"));
        var rock = Assert.Single(inRoom.Placed);
        Assert.Equal(0, roomMap.Walk[rock.Y * roomMap.Width + rock.X]);
    }

    [Fact]
    public void A_random_doodad_keeps_off_what_a_room_closed()
    {
        var (stage, map, _) = Run(Random, new RoomDoodad(40, 30, "rock.ao", "Prop"));
        Assert.True(stage.Placed.Count > 1);
        Assert.Equal((40, 30), (stage.Placed[0].X, stage.Placed[0].Y));
        Assert.All(stage.Placed.Skip(1), d => Assert.Equal(5, map.Walk[d.Y * map.Width + d.X]));
    }

    const string Apart = "Metadata/MiscellaneousObjects/DoodadNoOverlap", Apart3 = "Metadata/MiscellaneousObjects/DoodadNoOverlap3", None = "version 3 0\nDefault\n";

    /// <summary>1.0 0x1424493c0; on the client's maps of MapDocks and G5_1 one of the two bollards at a seam of harbour tiles stands.</summary>
    [Fact]
    public void Of_props_that_keep_apart_one_stands_and_the_others_wait_for_the_end()
    {
        var (stage, map, _) = Run(None, new RoomDoodad(20, 20, "rock.ao", Apart), new RoomDoodad(21, 21, "rock.ao", Apart),
            new RoomDoodad(60, 20, "rock.ao", Apart), new RoomDoodad(62, 20, "rock.ao", Apart), new RoomDoodad(40, 60, "rock.ao", "Prop"));
        Assert.Equal((40, 60), (stage.Placed[0].X, stage.Placed[0].Y));   // an ordinary prop does not wait
        Assert.Equal(4, stage.Placed.Count);
        Assert.Single(stage.Placed, d => d.X is 20 or 21);
        Assert.Equal(2, stage.Placed.Count(d => d.X >= 60));   // two cells off is far enough
        Assert.All(stage.Placed, d => Assert.Equal(0, map.Walk[d.Y * map.Width + d.X]));
    }

    [Fact]
    public void Of_two_of_the_third_kind_side_by_side_neither_stands()
    {
        var (stage, _, _) = Run(None, new RoomDoodad(20, 20, "rock.ao", Apart3), new RoomDoodad(21, 20, "rock.ao", Apart3),
            new RoomDoodad(60, 20, "rock.ao", Apart3), new RoomDoodad(60, 60, "rock.ao", Apart3), new RoomDoodad(61, 60, "rock.ao", Apart));
        Assert.Equal([(61, 60), (60, 20)], stage.Placed.Select(d => (d.X, d.Y)));
    }

    /// <summary>1.0's .tdt reader 0x142d93f40: after the vertex block come two strings, then the byte.</summary>
    [Fact]
    public void A_tiles_layer_is_read_after_its_last_two_strings()
    {
        byte[] Tile(params byte[] rest)
        {
            var tdt = new byte[8 + 2 + 58 + rest.Length];
            (tdt[0], tdt[4]) = (12, 1);
            tdt[10 + 28] = tdt[10 + 29] = 1;
            rest.CopyTo(tdt, 10 + 58);
            return tdt;
        }
        // flags, restriction, one plane, one sub-tile without map and hull; then (flags 1) four heights, two strings, the byte
        Assert.Equal((byte?)7, TileWalk.LayerOf(Tile(4, 0, 0, 1, 1, 0, 7, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0, 7)));
        Assert.Equal((byte?)7, TileWalk.LayerOf(Tile(5, 0, 0, 1, 1, 0, 7, 0, 0, 9, 9, 9, 9, 1, 0, 0, 0, 2, 0, 0, 0, 7)));
    }

    [Fact]
    public void A_tile_props_scale_is_read_from_the_text_form()
    {
        var o = Assert.Single(TerrainText("version 8\n4 7 0 2 0 0 0 0 1 1 1.5 \"a.ao\" \"\" \"\" \"door\""));
        Assert.Equal((true, 1.5f), (o.Mirror, o.Scale));
        Assert.Equal(1f, Assert.Single(TerrainText("version 7\n4 7 0 2 0 0 0 0 1 \"a.ao\" \"\" \"\" \"door\"")).Scale);
    }

    static List<GameServer.Data.Terrain.TileObject> TerrainText(string text) => [.. GameServer.Data.Terrain.TileObjectFile.ParseText(text)];

    /// <summary>1.0 0x142446890 looks for a post-unique tile's place in the record's whole rectangle: on the client's map of MapFrozenFalls a cliff tile
    /// one column outside the layout's view counts, which moves the unique tile and every draw after it.</summary>
    [Fact]
    public void A_post_unique_tile_may_take_the_place_of_any_tile_of_its_key_in_the_rectangle()
    {
        var key = new TileKey { Width = 1, Height = 1 };
        var (plain, unique) = (new TileDef("plain.tdt", "", key), new TileDef("unique.tdt", "", key));
        var grid = new TileGrid(3, 1);
        grid.Place(plain, 0, 0, 0, 0);
        var store = new TileStore(Files(None), []);
        store.PostUnique.Add((unique, 1));
        PostUniqueTiles.Run(new LevelRandom(1), grid, 0, 0, 3, 1, store, []);
        Assert.Equal("unique.tdt", grid[0, 0]!.Value.Tile.Path);
    }
}
