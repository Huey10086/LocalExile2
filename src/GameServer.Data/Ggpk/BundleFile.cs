using System.Buffers.Binary;

namespace GameServer.Data.Ggpk;

/// <summary>
/// Reader for the Game bundle container (<c>*.bundle.bin</c>), including the
/// special <c>_.index.bin</c>. Format per Game-tool-dev/ggpk.discussion wiki.
///
/// Header:
///   i32 @ 0   decompressed data size
///   i32 @ 4   size of the chunks in the file
///   i32 @ 12  codec (3: stored)
///   i32 @ 36  chunk count
///   i32 @ 40  compression granularity (uncompressed bytes per chunk)
///   i32 @ 60  chunk compressed sizes[chunkCount]
///   data      starts at 60 + chunkCount*4
/// Stored bundles may contain raw bytes or use Oodle framing around each chunk.
/// </summary>
public static class BundleFile
{
    private const int DecompressedSizeOffset = 0;
    private const int StoredSizeOffset = 4;
    private const int CodecOffset = 12;
    private const int StoredCodec = 3;
    private const int ChunkCountOffset = 36;
    private const int GranularityOffset = 40;
    private const int ChunkSizesOffset = 60;

    public static int DecompressedSize(ReadOnlySpan<byte> bundle)
        => BinaryPrimitives.ReadInt32LittleEndian(bundle[DecompressedSizeOffset..]);

    public static byte[] DecompressWhole(ReadOnlyMemory<byte> bundle, IOodleDecoder decoder)
    {
        ArgumentNullException.ThrowIfNull(decoder);
        return DecompressSlice(bundle, 0, DecompressedSize(bundle.Span), decoder);
    }

    public static byte[] DecompressSlice(ReadOnlyMemory<byte> bundle, int sliceOffset, int sliceSize, IOodleDecoder decoder)
    {
        ArgumentNullException.ThrowIfNull(decoder);
        var layout = Layout.Read((at, size) => Part(at, size).ToArray());
        return layout.Slice(sliceOffset, sliceSize, chunk => layout.Unpack(chunk, Part(layout.Start(chunk), layout.CompressedSize(chunk)), decoder));

        ReadOnlyMemory<byte> Part(long at, int size) => at >= 0 && size >= 0 && at + size <= bundle.Length ? bundle.Slice((int)at, size)
            : throw new GgpkFormatException($"bundle ends at {bundle.Length}, needed up to {at + size}");
    }

    /// <summary>A bundle's header: where each chunk lies in the file, and how much it holds.</summary>
    public sealed class Layout
    {
        private readonly int _granularity;
        private readonly int[] _compressed;
        private readonly long[] _starts;

        // Stored bundles on 1.0 use either plain chunks (0) or a two-byte CC 02 prefix on each chunk (2); -1: compressed.
        private readonly int _prefix;

        public int DecompressedSize { get; }

        private Layout(int decompressedSize, int granularity, int[] compressed, int prefix)
        {
            (DecompressedSize, _granularity, _compressed, _prefix) = (decompressedSize, granularity, compressed, prefix);
            _starts = new long[compressed.Length];
            long at = ChunkSizesOffset + (long)compressed.Length * 4;
            for (int i = 0; i < compressed.Length; at += compressed[i++]) _starts[i] = at;
            if (prefix < 0) return;
            if (granularity <= 0 || compressed.Length != (decompressedSize + (long)granularity - 1) / granularity)
                throw new GgpkFormatException("invalid stored bundle header");
            for (int i = 0; i < compressed.Length; i++)
                if (compressed[i] != Size(i) + prefix) throw new GgpkFormatException($"invalid stored chunk at {i}");
        }

        /// <summary>Reads it through <paramref name="read"/> (offset, size → bytes).</summary>
        public static Layout Read(Func<long, int, byte[]> read)
        {
            ReadOnlySpan<byte> head = read(0, ChunkSizesOffset);
            int chunks = BinaryPrimitives.ReadInt32LittleEndian(head[ChunkCountOffset..]);
            int granularity = BinaryPrimitives.ReadInt32LittleEndian(head[GranularityOffset..]);
            if (chunks < 0 || (chunks > 1 && granularity <= 0)) throw new GgpkFormatException($"{chunks} chunks of {granularity} bytes");
            ReadOnlySpan<byte> table = read(ChunkSizesOffset, chunks * 4);
            var sizes = new int[chunks];
            for (int i = 0; i < chunks; i++) sizes[i] = BinaryPrimitives.ReadInt32LittleEndian(table[(i * 4)..]);
            int decompressed = BinaryPrimitives.ReadInt32LittleEndian(head[DecompressedSizeOffset..]);
            // Never infer the codec from matching sizes alone. Other encodings still need the decoder.
            int stored = BinaryPrimitives.ReadInt32LittleEndian(head[StoredSizeOffset..]);
            int prefix = BinaryPrimitives.ReadInt32LittleEndian(head[CodecOffset..]) != StoredCodec ? -1
                : stored == decompressed ? 0 : stored == decompressed + 2L * chunks ? 2 : -1;
            return new Layout(decompressed, granularity, sizes, prefix);
        }

        /// <summary>A chunk's bytes out of what the file holds of it: a stored one's as they are, else the decoder's.</summary>
        public byte[] Unpack(int chunk, ReadOnlyMemory<byte> packed, IOodleDecoder decoder)
        {
            if (_prefix < 0) return decoder.Decompress(packed, Size(chunk));
            if (_prefix != 0 && (packed.Span[0] != 0xcc || packed.Span[1] != 2)) throw new GgpkFormatException($"invalid stored chunk at {chunk}");
            return packed[_prefix..].ToArray();
        }

        public long Start(int chunk) => _starts[chunk];
        public int CompressedSize(int chunk) => _compressed[chunk];
        public int Size(int chunk) => chunk == _compressed.Length - 1 ? DecompressedSize - chunk * _granularity : _granularity;

        /// <summary>The bundle's bytes from <paramref name="offset"/>, out of the chunks they lie in (<paramref name="unpacked"/>).</summary>
        public byte[] Slice(int offset, int size, Func<int, byte[]> unpacked)
        {
            if (size < 0 || offset < 0 || (long)offset + size > DecompressedSize)
                throw new GgpkFormatException($"slice {offset} + {size} of a bundle of {DecompressedSize} bytes");
            var result = new byte[size];
            for (int done = 0; done < size;)
            {
                int chunk = _compressed.Length == 1 ? 0 : (offset + done) / _granularity, begin = offset + done - chunk * _granularity;
                if (chunk >= _compressed.Length) throw new GgpkFormatException($"bundle slice incomplete: {done} of {size} bytes");
                int part = Math.Min(size - done, Size(chunk) - begin);
                byte[] raw = unpacked(chunk);
                if (raw.Length < begin + part) throw new GgpkFormatException($"chunk produced {raw.Length} bytes, need {begin + part}");
                raw.AsSpan(begin, part).CopyTo(result.AsSpan(done));
                done += part;
            }
            return result;
        }
    }
}
