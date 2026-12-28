using System.Buffers.Binary;
using System.Text;

namespace GameServer.Data.Terrain.Generation;

/// <summary>A .datc64 table read by byte offset, the way the client reads its rows in memory (an in-memory row is the
/// file's row: strings and lists are 8/16 bytes there too). The generator's port quotes the client's offsets, so it
/// reads them directly instead of through a schema. A table, row, list or string that does not fit its bytes is
/// an <see cref="InvalidDataException"/>.</summary>
public sealed class RawDat
{
    readonly byte[] _data;
    readonly int _rowsAt, _varAt;

    public RawDat(byte[] data)
    {
        _data = data;
        if (data.Length < 4) throw new InvalidDataException($"a table of {data.Length} bytes");
        Count = BinaryPrimitives.ReadInt32LittleEndian(data);
        _rowsAt = 4;
        _varAt = data.AsSpan().IndexOf(stackalloc byte[] { 0xbb, 0xbb, 0xbb, 0xbb, 0xbb, 0xbb, 0xbb, 0xbb });
        RowSize = Count == 0 ? 0 : (_varAt - 4) / Count;
        if (Count < 0 || Count > 0 && (_varAt < 4 || RowSize == 0)) throw new InvalidDataException($"a table of {data.Length} bytes for {(uint)Count} rows");
    }

    public int Count { get; }
    public int RowSize { get; }

    /// <summary>A row's bytes (diagnostics).</summary>
    public byte[] RowBytes(int row) => Row(row).ToArray();

    ReadOnlySpan<byte> Row(int row) => Field(row, 0, RowSize);

    ReadOnlySpan<byte> Field(int row, int at, int size) =>
        row >= 0 && row < Count && at >= 0 && at + size <= RowSize ? _data.AsSpan(_rowsAt + row * RowSize + at, size)
            : throw new InvalidDataException($"no {size} bytes at +0x{at:x} of row {row}: {Count} rows of 0x{RowSize:x}");

    public byte U8(int row, int at) => Field(row, at, 1)[0];
    public bool Bool(int row, int at) => U8(row, at) != 0;
    public int I32(int row, int at) => BinaryPrimitives.ReadInt32LittleEndian(Field(row, at, 4));
    public ushort U16(int row, int at) => BinaryPrimitives.ReadUInt16LittleEndian(Field(row, at, 2));
    ulong U64(int row, int at) => BinaryPrimitives.ReadUInt64LittleEndian(Field(row, at, 8));

    /// <summary>A foreign row (16 bytes: u64 index, u64): the index, or -1 for none.</summary>
    public int Ref(int row, int at)
    {
        ulong v = U64(row, at);
        return v == 0xfefefefefefefefe || v > int.MaxValue ? -1 : (int)v;
    }

    /// <summary>A row of the same table (8 bytes: u64 index): the index, or -1 for none.</summary>
    public int Ref8(int row, int at)
    {
        ulong v = U64(row, at);
        return v > int.MaxValue ? -1 : (int)v;
    }

    public string String(int row, int at) => StringAt(U64(row, at));

    /// <summary>A list (u64 count, u64 offset) of strings.</summary>
    public string[] StringList(int row, int at) => List(row, at, 8, (d, i) => BinaryPrimitives.ReadUInt64LittleEndian(d[i..])).Select(StringAt).ToArray();

    string StringAt(ulong offset)
    {
        if (offset > int.MaxValue) throw new InvalidDataException($"a string at 0x{offset:x}");
        var sb = new StringBuilder();
        for (long at = _varAt + (long)offset; at + 1 < _data.Length; at += 2)
        {
            char c = (char)BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan((int)at));
            if (c == 0) return sb.ToString();
            sb.Append(c);
        }
        throw new InvalidDataException($"a string at 0x{offset:x} without an end: 0x{_data.Length - _varAt:x} bytes there");
    }

    /// <summary>A list (u64 count, u64 offset) of i32.</summary>
    public int[] I32List(int row, int at) => List(row, at, 4, (d, i) => BinaryPrimitives.ReadInt32LittleEndian(d[i..]));

    /// <summary>A list of foreign rows (16 bytes each): their indexes.</summary>
    public int[] RefList(int row, int at) => List(row, at, 16, (d, i) => (int)BinaryPrimitives.ReadUInt64LittleEndian(d[i..]));

    /// <summary>A list of rows of the same table (8 bytes each): their indexes.</summary>
    public int[] RowRefList(int row, int at) => List(row, at, 8, (d, i) => (int)BinaryPrimitives.ReadUInt64LittleEndian(d[i..]));

    T[] List<T>(int row, int at, int size, Func<ReadOnlySpan<byte>, int, T> read)
    {
        ulong count = U64(row, at), offset = U64(row, at + 8), end = (ulong)(_data.Length - _varAt);
        if (count == 0) return [];
        if (offset > end || count > (end - offset) / (ulong)size)
            throw new InvalidDataException($"a list of {count} at 0x{offset:x} in row {row}: 0x{end:x} bytes there");
        var result = new T[count];
        var d = _data.AsSpan(_varAt + (int)offset);
        for (int i = 0; i < result.Length; i++) result[i] = read(d, i * size);
        return result;
    }

    public int Find(Func<int, bool> match)
    {
        for (int i = 0; i < Count; i++) if (match(i)) return i;
        return -1;
    }
}
