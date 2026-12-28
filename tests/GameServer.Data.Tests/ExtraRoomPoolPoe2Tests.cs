using System.Buffers.Binary;
using System.Text;
using GameServer.Data.Terrain.Generation;

namespace GameServer.Data.Tests;

/// <summary>The extra room pool's tile store: an ExtraTerrainFeatures row's tiles (StoneCircle's, which most endgame maps
/// roll on one seed in about five) go into the store the fill rooms fall back to
/// (1.0 <c>0x1423e7390</c>, <c>0x1423ea47f</c>).</summary>
public class ExtraRoomPoolPoe2Tests
{
    const string Tile = "Metadata/Terrain/Doodads/StoneCircle/circle_01.tdt", Linked = "Metadata/Terrain/Doodads/StoneCircle/circle_02.tdt";

    static byte[]? Read(string path)
    {
        if (path != "Data/Balance/ExtraTerrainFeatures.datc64") return null;
        const int size = 0x66;
        var rows = new byte[2 * size];
        List<byte> data = [.. Enumerable.Repeat((byte)0xbb, 8)];
        Row(0, "StoneCircle", Tile, link: 1);
        Row(1, "StoneCircleLinked", Linked, link: -1);
        return [.. BitConverter.GetBytes(2), .. rows, .. data];

        ulong Text(string s)
        {
            int at = data.Count;
            data.AddRange(Encoding.Unicode.GetBytes(s + "\0"));
            return (ulong)at;
        }
        void List(Span<byte> row, int at, string value)
        {
            ulong text = Text(value);
            BinaryPrimitives.WriteUInt64LittleEndian(row[at..], 1);
            BinaryPrimitives.WriteUInt64LittleEndian(row[(at + 8)..], (ulong)data.Count);
            data.AddRange(BitConverter.GetBytes(text));
        }
        void Row(int n, string name, string tile, int link)
        {
            var row = rows.AsSpan(n * size, size);
            BinaryPrimitives.WriteUInt64LittleEndian(row, Text(name));
            List(row, 8, "Metadata/Terrain/Rooms/" + name + ".arm");
            List(row, 0x18, tile);
            row[0x49..0x61].Fill(0xfe);   // no linked row, no world area
            if (link >= 0) BinaryPrimitives.WriteUInt64LittleEndian(row[0x49..], (ulong)link);
        }
    }

    [Fact]
    public void A_rolled_rows_tiles_go_into_the_pools_tile_store_with_its_linked_rows()
    {
        var pool = ExtraRoomPool.Create(Read, [new("StoneCircle", 1)]);

        Assert.Equal(["StoneCircle", "StoneCircleLinked"], pool.Rows.Select(r => r.Name));
        Assert.True(pool.HasTiles);
        Assert.Equal([Tile, Linked], pool.Tiles);
        // Once each, however many copies of the row wait.
        Assert.Equal([Tile, Linked], ExtraRoomPool.Create(Read, [new("StoneCircle", 3)]).Tiles);
    }

    [Fact]
    public void A_tile_of_the_pools_store_goes_in_whatever_the_slot_holds()
    {
        // 1.0 0x1423ea4ea: one Next(total), then the place (0x1423fadd0); no look at the entry, no second draw.
        static TileDef Def(string path) => new(path, "", new TileKey { Width = 1, Height = 1 });
        var grid = new TileGrid(2, 2);
        grid.Place(Def("before.tdt"), 0, 1, 1, 0);
        var (rng, same) = (new LevelRandom(7), new LevelRandom(7));
        List<(TileDef Tile, int Orientation, int Weight)> tiles = [(Def("a.tdt"), 0, 1), (Def("b.tdt"), 2, 3)];

        Fill.PlacePoolTile(rng, grid, tiles, 1, 1, 5);

        string drawn = same.Next(4) < 1 ? "a.tdt" : "b.tdt";
        Assert.Equal((drawn, (short)5), (grid[1, 1]!.Value.Tile.Path, grid[1, 1]!.Value.HeightOffset));
        Assert.Equal(same.Next(1000), rng.Next(1000));
    }
}
