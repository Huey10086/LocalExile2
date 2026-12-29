using System.Text.Json;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Gateway.Tests;

public class Poe2ProtocolLogTests
{
    private const uint Ticket = 0x11223344;

    private static List<JsonElement> Record(string source, params string[] reads)
    {
        string path = Path.Combine(Path.GetTempPath(), $"poe2-protocol-{Guid.NewGuid():N}.jsonl");
        try
        {
            using (var log = new Poe2ProtocolLog(path, source, "test"))
            {
                var connection = log.Begin(Ticket, Poe2WireIds.Client);
                byte[] unread = [];
                foreach (string read in reads)       // as the Gateway's read loop does
                {
                    unread = [.. unread, .. Convert.FromHexString(read)];
                    var messages = InstanceSessionPoe2.Split(unread, out int rest, Poe2WireIds.Client);
                    connection.Read(unread, messages, rest);
                    unread = unread[rest..];
                    if (unread.Length >= 2 && !(InstanceSessionPoe2.TryCodeId(Poe2WireIds.Client, (ushort)(unread[0] << 8 | unread[1]), out ushort id)
                        && InstanceSessionPoe2.CanFrame(id))) unread = [];
                }
                connection.End();
            }
            return [.. File.ReadAllLines(path).Select(l => JsonDocument.Parse(l).RootElement)];
        }
        finally { File.Delete(path); }
    }

    private static string? Text(JsonElement e, string name) => e.GetProperty(name).GetString();

    [Fact]
    public void Off_unless_asked_for() => Assert.Null(Poe2ProtocolLog.Current);

    [Fact]
    public void Messages_keep_the_clients_ids_and_their_place_in_the_stream()
    {
        // Heartbeat 0x1c (wire 0x21, 7 bytes) twice in one read, and "area ready" (code 0x357, wire 0x387, 3 bytes) in the next.
        var lines = Record("client", "0021000000000100210000000002", "038700");
        Assert.Equal(["start", "message", "message", "message", "end"], lines.Select(l => Text(l, "e")));
        Assert.Equal("client", Text(lines[0], "source"));
        Assert.Equal((1, 7, "00210000000002"), (lines[2].GetProperty("chunk").GetInt32(), lines[2].GetProperty("at").GetInt32(), Text(lines[2], "hex")));
        Assert.Equal(("0x387", "0x357", 2), (Text(lines[3], "wire"), Text(lines[3], "code"), lines[3].GetProperty("chunk").GetInt32()));
    }

    [Fact]
    public void A_message_in_two_reads_is_one_line_and_what_never_came_is_marked()
    {
        var lines = Record("client", "00210000", "000001", "002100");
        Assert.Equal(["start", "message", "missing", "end"], lines.Select(l => Text(l, "e")));
        Assert.Equal("00210000000001", Text(lines[1], "hex"));
    }

    [Fact]
    public void An_unknown_id_is_written_with_its_bytes()
    {
        var unknown = Record("client", "3FFF0102")[1];
        Assert.Equal(("unknown", "0x3fff", "3FFF0102"), (Text(unknown, "e"), Text(unknown, "wire"), Text(unknown, "hex")));
    }

    [Fact]
    public void Tickets_reports_and_text_are_not_written()
    {
        // The ticket message 0x0f (wire 0x14), a heartbeat that happens to carry the ticket, a party invitation with a name.
        var lines = Record("client", "001411223344", "00210011223344", "00C30000056162636465");
        Assert.Equal((true, null), (lines[1].GetProperty("redacted").GetBoolean(), Text(lines[1], "hex")));
        Assert.Equal("00210000000000", Text(lines[2], "hex"));
        Assert.Equal("00C30000057878787878", Text(lines[3], "hex"));
        // The error report 0x31e (wire 0x34c).
        Assert.Null(Text(Record("client", "034C000003414243")[1], "hex"));
    }
}
