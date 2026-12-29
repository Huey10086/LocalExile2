using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace GameServer.Core.Protocol.Instance;

/// <summary>The types of the monsters by the hash their creation (0x2f7) names. They are in none of the client's tables: it knows a
/// "&lt;variety&gt;@&lt;level&gt;" only once S→C 0x21 has named the pair, and ends at any other ("Unknown object type serialized by server").</summary>
internal static class MonsterTypeNamesPoe2
{
    /// <param name="Rows">Its variety's MonsterVarieties row; more than one only where tests make up rows of their own.</param>
    internal sealed record Named(string Name, byte Level, ImmutableArray<ushort> Rows);

    private static readonly ConcurrentDictionary<(string Variety, ushort Row, byte Level), string> Paths = new();
    private static readonly ConcurrentDictionary<uint, Named> ByHash = new();

    /// <summary>The type's path; from then on its hash is known as a monster's.</summary>
    internal static string Path(string variety, ushort row, byte level) => Paths.GetOrAdd((variety, row, level), static k =>
    {
        string path = MonsterObjectPoe2.TypePath(k.Variety, k.Level);
        ByHash.AddOrUpdate(InstanceEntities.ObjectTypeHash(path), _ => new(path, k.Level, [k.Row]),
            (_, known) => known.Rows.Contains(k.Row) ? known : known with { Rows = known.Rows.Add(k.Row) });
        return path;
    });

    internal static Named? Of(uint hash) => ByHash.GetValueOrDefault(hash);
}

public sealed partial class InstanceSessionPoe2
{
    /// <summary>Game_POE2_TYPES_TOLD: what leaves is checked for a monster whose type the client was not told; the type is then named before it.</summary>
    public static bool TypesTold { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_TYPES_TOLD") != "0";

    // What the 0x21 messages that left have named since the client entered; null before.
    private HashSet<(ushort Row, byte Level)>? _typesTold;

    private const int CreatedTypeAt = 13;      // 0x2f7: u16 id, u32 object, u32, u8, u16, then the type
    private const int TypeRowsAt = 7;          // 0x21: u16 id, u8, u16 count, u16 count, then the rows and the levels

    private IReadOnlyList<byte[]> EnteringTold(IReadOnlyList<byte[]> batch)
    {
        _typesTold = [];
        return WithTypesTold(batch);
    }

    private IReadOnlyList<byte[]> WithTypesTold(IReadOnlyList<byte[]> batch)
    {
        if (!TypesTold || _typesTold is not { } told) return batch;
        List<byte[]>? repaired = null;
        for (int i = 0; i < batch.Count; i++)
        {
            var m = batch[i];
            ushort id = m.Length < 2 ? (ushort)0 : BinaryPrimitives.ReadUInt16BigEndian(m);
            if (id == InstanceProtocolPoe2.MonsterTypesId)
            {
                int count = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(3));
                for (int k = 0; k < count; k++) told.Add((BinaryPrimitives.ReadUInt16LittleEndian(m.AsSpan(TypeRowsAt + 2 * k)), m[TypeRowsAt + 2 * count + k]));
            }
            else if (id == InstanceProtocolPoe2.CreateObjectId && m.Length >= CreatedTypeAt + 4
                && MonsterTypeNamesPoe2.Of(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(CreatedTypeAt))) is { } type && !type.Rows.Any(r => told.Contains((r, type.Level))))
            {
                MonsterTrace?.Invoke($"lab-untold {BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(2))} {type.Name}");      // a rehearsal fails by it
                told.UnionWith(type.Rows.Select(r => (r, type.Level)));
                (repaired ??= [.. batch.Take(i)]).Add(InstanceProtocolPoe2.MonsterTypes([.. type.Rows.Select(r => (r, type.Level))]));
            }
            repaired?.Add(m);
        }
        return repaired ?? batch;
    }
}
