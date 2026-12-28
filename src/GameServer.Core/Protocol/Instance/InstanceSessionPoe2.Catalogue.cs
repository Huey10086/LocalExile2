using System.Buffers.Binary;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// The C→S messages of the client's catalogue that no other handler of the session takes (PORTING-POE2.md, wave 110;
/// <see cref="Poe2ClientLayouts"/>): the answers a waiting UI needs, and the log line of the others, which are read whole
/// (framed by their layout) and dropped.
/// </summary>
public sealed partial class InstanceSessionPoe2
{
    /// <summary>Called with each catalogued C→S message nothing handles ("Cs0F3 0x0f3 ignored, 9 B"): the Gateway logs
    /// them with <c>Game_POE2_TRACE=1</c>, so a UI action that needs an answer shows in the log.</summary>
    public Action<string>? CataloguedLog { get; set; }

    private readonly Dictionary<ushort, int> _catalogued = [];

    /// <summary>How many of each catalogued C→S message (code id) nothing handled in this session.</summary>
    public IReadOnlyDictionary<ushort, int> CataloguedIgnored { get { lock (_lock) return new Dictionary<ushort, int>(_catalogued); } }

    // The answer to a catalogued message the other handlers left, or null for a message that is not in the catalogue.
    private IReadOnlyList<byte[]>? HandleCatalogued(ReadOnlySpan<byte> message, double now)
    {
        if (message.Length < 2) return null;
        ushort id = BinaryPrimitives.ReadUInt16BigEndian(message);
        if (Poe2ClientLayouts.Of(id) is not { } entry) return null;
        _catalogued[id] = _catalogued.GetValueOrDefault(id) + 1;
        CataloguedLog?.Invoke($"{entry.Name} 0x{entry.WireId:x3} ignored, {message.Length} B");
        return [];
    }
}
