using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

/// <summary>
/// The client's instance messages as they came, one JSON line each, to check them against the layouts read from the client's
/// code (Agents/docs/poe2-update-check.md, "The live check"). Off unless <c>Game_POE2_PROTOCOL_LOG=&lt;file&gt;</c>.
/// <c>Game_POE2_PROTOCOL_SOURCE</c> says who plays: <c>client</c> for the game itself, <c>headless</c> for the test bot's own
/// protocol client, whose messages prove nothing because it sends what this code already believes.
/// <para>Only the instance connection is recorded, after its opening message (which carries the ticket and the keys), and
/// never the login connection. Messages that carry a ticket, a token, a machine id or a free text report are written
/// without their body; the connection's ticket is blanked wherever else it appears, and so is text (chat, names).</para>
/// </summary>
internal sealed class Poe2ProtocolLog : IDisposable
{
    // Code ids written without their body: the instance hello and ticket; 0x135, 32 raw bytes and two strings; the shop's
    // and account's string messages 0x146, 0x150, 0x154, 0x15a (what the strings are is not known); the client's error
    // report and the report it leaves with.
    private static readonly HashSet<ushort> Redacted = [0x0e, 0x0f, 0x135, 0x146, 0x150, 0x154, 0x15a, 0x31e, 0x355];

    private static readonly Lazy<Poe2ProtocolLog?> FromEnvironment = new(() =>
    {
        if (Environment.GetEnvironmentVariable("Game_POE2_PROTOCOL_LOG") is not { Length: > 0 } path) return null;
        try
        {
            var log = new Poe2ProtocolLog(path, Environment.GetEnvironmentVariable("Game_POE2_PROTOCOL_SOURCE") ?? "unmarked", Poe2Build.Is100 ? "1.0" : "0.5.5");
            Console.WriteLine($"[gateway] Game_POE2_PROTOCOL_LOG: the clients' instance messages go to {path}");
            return log;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.WriteLine($"[gateway] Game_POE2_PROTOCOL_LOG: {path} cannot be written ({e.GetType().Name}); nothing is recorded");
            return null;
        }
    });

    /// <summary>The log the environment asks for, or null.</summary>
    public static Poe2ProtocolLog? Current => FromEnvironment.Value;

    private readonly StreamWriter _out;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private bool _failed;
    private int _connections;

    public Poe2ProtocolLog(string path, string source, string build, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
        _out = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
        Write(new { e = "start", t = Now, source, build });
    }

    private long Now => _time.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>A new instance connection; <paramref name="ticket"/> is blanked in everything it sends.</summary>
    public Connection Begin(uint ticket, Poe2WireIds ids) => new(this, Interlocked.Increment(ref _connections), ticket, ids);

    private void Write(object line)
    {
        lock (_lock)
        {
            if (_failed) return;
            try { _out.WriteLine(JsonSerializer.Serialize(line)); }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // A full disk must not end the player's session.
                _failed = true;
                Console.WriteLine($"[gateway] Game_POE2_PROTOCOL_LOG stopped: {e.Message}");
            }
        }
    }

    public void Dispose() { lock (_lock) { _failed = true; _out.Dispose(); } }

    /// <summary>One client. Not thread-safe: the connection's read loop calls it.</summary>
    public sealed class Connection(Poe2ProtocolLog log, int number, uint ticket, Poe2WireIds ids)
    {
        private int _chunk = 1;
        private int _at;                 // where in the chunk the unread bytes begin
        private byte[] _waiting = [];

        /// <summary>
        /// One pass of the session's split: the unread bytes with the client's own ids, what the split made of them, and where it
        /// stopped. Lines with the same chunk number are neighbours in the stream, and a chunk begins where the server had
        /// nothing left over, so a message the server measured wrongly can be measured again from the lines.
        /// </summary>
        public void Read(ReadOnlySpan<byte> unread, IReadOnlyList<byte[]> messages, int rest)
        {
            if (unread.Length == 0) return;
            int at = 0;
            foreach (var message in messages)
            {
                var wire = unread.Slice(at, message.Length);
                ushort code = BinaryPrimitives.ReadUInt16BigEndian(message);
                var known = Poe2ClientLayouts.Of(code);
                int? byLayout = Poe2ClientLayouts.Length(message) is int n && n != int.MaxValue ? n : null;
                bool redacted = Redacted.Contains(code);
                log.Write(new
                {
                    e = "message", t = log.Now, c = number, chunk = _chunk, at = _at + at,
                    wire = Hex(BinaryPrimitives.ReadUInt16BigEndian(wire)), code = Hex(code), name = known?.Name,
                    length = message.Length,
                    // The catalogue's layout, unless a reader of the session's own measured it otherwise.
                    layout = known?.Layout is { } layout && byLayout == message.Length ? layout : "handler",
                    layoutLength = byLayout,
                    left = unread.Length - at - message.Length,
                    redacted, hex = redacted ? null : Body(wire, known?.Layout is not { } text || text.Contains("str", StringComparison.Ordinal)),
                });
                at += message.Length;
            }
            _at += rest;
            _waiting = [];
            if (rest >= unread.Length) { NextChunk(); return; }

            var left = unread[rest..];
            if (left.Length < 2) { _waiting = left.ToArray(); return; }
            ushort id = BinaryPrimitives.ReadUInt16BigEndian(left);
            if (InstanceSessionPoe2.TryCodeId(ids, id, out ushort framed) && InstanceSessionPoe2.CanFrame(framed))
            {
                _waiting = left.ToArray();       // cut off: the rest of it is still to come
                return;
            }
            // The Gateway drops these: an id it does not know, or what a wrong length before it left over.
            Unframed("unknown", left);
            NextChunk();
        }

        /// <summary>The connection ends: a message whose rest never came is written as it is.</summary>
        public void End()
        {
            if (_waiting.Length > 0) Unframed("missing", _waiting);
            _waiting = [];
            log.Write(new { e = "end", t = log.Now, c = number });
        }

        private void Unframed(string kind, ReadOnlySpan<byte> bytes)
        {
            string? wire = null, code = null;
            bool redacted = false;
            if (bytes.Length >= 2)
            {
                ushort id = BinaryPrimitives.ReadUInt16BigEndian(bytes);
                wire = Hex(id);
                if (InstanceSessionPoe2.TryCodeId(ids, id, out ushort known)) { code = Hex(known); redacted = Redacted.Contains(known); }
            }
            log.Write(new { e = kind, t = log.Now, c = number, chunk = _chunk, at = _at, wire, code, length = bytes.Length, redacted, hex = redacted ? null : Body(bytes, true) });
        }

        private void NextChunk() { _chunk++; _at = 0; }

        private static string Hex(ushort id) => $"0x{id:x}";

        // The bytes as hex, the ticket (either byte order) as zeros and, where text can be, letters as 'x': lengths stay.
        private string Body(ReadOnlySpan<byte> bytes, bool text)
        {
            byte[] copy = bytes.ToArray();
            Span<byte> secret = stackalloc byte[4];
            if (ticket != 0)
                foreach (bool big in (bool[])[true, false])
                {
                    if (big) BinaryPrimitives.WriteUInt32BigEndian(secret, ticket); else BinaryPrimitives.WriteUInt32LittleEndian(secret, ticket);
                    for (int i = copy.AsSpan(2 <= copy.Length ? 2 : copy.Length).IndexOf(secret); i >= 0; i = copy.AsSpan(2).IndexOf(secret))
                        copy.AsSpan(2 + i, 4).Clear();
                }
            if (text)
                for (int i = 2; i < copy.Length;)
                {
                    int end = i;
                    while (end < copy.Length && copy[end] is >= 0x20 and < 0x7f) end++;
                    if (end - i >= 3) copy.AsSpan(i, end - i).Fill((byte)'x');
                    i = Math.Max(end, i + 1);
                }
            return Convert.ToHexString(copy);
        }
    }
}
