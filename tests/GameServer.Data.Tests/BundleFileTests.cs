using System.Buffers.Binary;
using GameServer.Data.Ggpk;

namespace GameServer.Data.Tests;

public class BundleFileTests
{
    sealed class Decoder : IOodleDecoder
    {
        public int Calls { get; private set; }
        public byte[] Decompress(ReadOnlyMemory<byte> compressed, int uncompressedSize)
        {
            Calls++;
            return [.. compressed.ToArray().Reverse()];
        }
    }

    static byte[] Bundle(int codec = 3)
    {
        var data = new byte[68 + 6];
        void Field(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at), value);
        Field(0, 6);
        Field(4, 6);
        Field(8, 56);
        Field(12, codec);
        Field(28, 6);
        Field(36, 2);
        Field(40, 4);
        Field(60, 4);
        Field(64, 2);
        "abcdef"u8.CopyTo(data.AsSpan(68));
        return data;
    }

    [Fact]
    public void Stored_index_reads_cross_chunk_and_short_final_slices_without_a_decoder()
    {
        var decoder = new Decoder();
        var data = Bundle();
        Assert.Equal("abcdef"u8.ToArray(), BundleFile.DecompressWhole(data, decoder));
        Assert.Equal("def"u8.ToArray(), BundleFile.DecompressSlice(data, 3, 3, decoder));
        Assert.Empty(BundleFile.DecompressSlice(data, 6, 0, decoder));
        Assert.Equal(0, decoder.Calls);
    }

    [Fact]
    public void A_small_slice_does_not_copy_the_other_compressed_chunks()
    {
        // Two plain test chunks, with the requested bytes at the end of the bundle.
        const int size = 1 << 20;
        var data = new byte[68 + size + 2];
        void Field(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at), value);
        Field(0, size + 2);
        Field(4, size + 2);
        Field(12, 9);
        Field(36, 2);
        Field(40, size);
        Field(60, size);
        Field(64, 2);
        "ab"u8.CopyTo(data.AsSpan(68 + size));

        var decoder = new Decoder();
        long before = GC.GetAllocatedBytesForCurrentThread();
        var result = BundleFile.DecompressSlice(data, size, 2, decoder);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal("ba"u8.ToArray(), result);
        Assert.Equal(1, decoder.Calls);
        Assert.True(bytes < size, $"Copied a skipped block while reading 2 bytes ({bytes} allocated)");
    }

    [Fact]
    public void Equal_lengths_alone_never_select_stored_mode()
    {
        var decoder = new Decoder();
        Assert.Equal("dcba"u8.ToArray(), BundleFile.DecompressSlice(Bundle(9), 0, 4, decoder));
        Assert.Equal(1, decoder.Calls);
    }

    [Fact]
    public void Framed_chunks_in_a_stored_bundle_still_use_the_decoder()
    {
        var decoder = new Decoder();
        var data = Bundle();
        data[4] = data[28] = 8;
        data[60] = 6;
        byte[] framed = [.. data[..68], 0xCC, 0x06, .. data[68..]];
        Assert.Equal("dcba"u8.ToArray(), BundleFile.DecompressSlice(framed, 0, 4, decoder));
        Assert.Equal(1, decoder.Calls);
    }

    [Fact]
    public void Stored_prefixes_are_checked_and_stripped_per_chunk()
    {
        var decoder = new Decoder();
        var data = Bundle();
        data[4] = data[28] = 10;
        data[60] = 6;
        data[64] = 4;
        byte[] framed = [.. data[..68], 0xCC, 2, .. data[68..72], 0xCC, 2, .. data[72..]];
        Assert.Equal("abcdef"u8.ToArray(), BundleFile.DecompressWhole(framed, decoder));
        Assert.Equal("cde"u8.ToArray(), BundleFile.DecompressSlice(framed, 2, 3, decoder));
        framed[75] = 0;
        Assert.Throws<GgpkFormatException>(() => BundleFile.DecompressWhole(framed, decoder));
        Assert.Equal(0, decoder.Calls);
    }

    [Fact]
    public void Stored_input_rejects_misaligned_chunks_truncation_and_invalid_ranges()
    {
        var decoder = new Decoder();
        var data = Bundle();
        Assert.Throws<GgpkFormatException>(() => BundleFile.DecompressWhole(data[..^1], decoder));
        Assert.Throws<GgpkFormatException>(() => BundleFile.DecompressSlice(data, -1, 2, decoder));
        Assert.Throws<GgpkFormatException>(() => BundleFile.DecompressSlice(data, int.MaxValue, 2, decoder));
        data[60] = 3;
        data[64] = 3;
        Assert.Throws<GgpkFormatException>(() => BundleFile.DecompressWhole(data, decoder));
        Assert.Equal(0, decoder.Calls);
    }
}
