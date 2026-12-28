using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;

namespace GameServer.Gateway.Tests;

/// <summary>The latency answers on a real connection of the Gateway (it needs both servers' ways, so it lives here).</summary>
public sealed partial class Poe2InventorySavesTestsOverlap
{
    // A whole connection on localhost: the opening, then three latency ticks. Without answers the client's F1 network graph
    // climbs. The client says nothing of its area, so no frame runs: what comes back comes from the read loop.
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task A_latency_tick_is_answered_as_it_is_read_and_only_with_the_switch_and_the_clients_table(bool on, bool table)
    {
        byte[] mask = [.. Enumerable.Range(0, 64).Select(i => (byte)(i * 29 + 11))];
        var ids = Poe2Build.Is101 ? Poe2WireIds.Client101 : Poe2Build.Is100 ? Poe2WireIds.Client100 : Poe2WireIds.Client055f;
        var (enabled, before) = (Poe2LatencyAnswers.Enabled, Program.Poe2LatencyMask);
        // A client with another table than the server's sends ticks that do not decrypt.
        (Poe2LatencyAnswers.Enabled, Program.Poe2LatencyMask) = (on, table ? mask : [.. mask.Reverse()]);
        try
        {
            uint ticket = await Login("Shared", 0);
            var keyring = InstanceKeyring.Random();
            await ServeGateway(async () =>
            {
                using var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                using var client = new TcpClient();
                await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
                var serving = (Task)Gateway("HandlePoe2Async").Invoke(null, [await listener.AcceptTcpClientAsync(), keyring, CancellationToken.None])!;
                var stream = client.GetStream();
                var opening = new LoginWriter();
                opening.U16(Poe2Build.Opening(InstanceProtocol.TicketId));
                opening.U32(ticket);
                opening.U16(Poe2Build.Opening(InstanceProtocol.HelloId));
                await stream.WriteAsync((byte[])[.. opening.ToArray(), .. new byte[21]]);
                byte[] plain = new byte[InstanceProtocolPoe2.StartEncryption().Length];
                await stream.ReadExactlyAsync(plain).AsTask().WaitAsync(TimeSpan.FromSeconds(60));
                Assert.Equal(InstanceProtocolPoe2.StartEncryption(), plain);

                // Three ticks, then the exit to the character selection: the server closes once it has read them all. The first four
                // encrypted zeros of the client's side channel, as its writer packs them.
                var ciphers = new ConnectionCiphers(keyring.Key(ticket), isClient: true);
                byte[] idle = new byte[4];
                new ConnectionCiphers(Poe2LatencyAnswers.CarrierKey(keyring.Key(ticket), mask), isClient: true).Send.Process(idle);
                byte[] tick = new LoginWriter().U16(Poe2LatencyAnswers.TickId).U8(0)
                    .U32(BitOperations.RotateLeft(BinaryPrimitives.ReadUInt32LittleEndian(idle), 14)).ToArray();
                byte[] Wire(params byte[] message) => ids.ToWire(message);
                byte[] sent = [.. Wire([.. tick]), .. Wire([.. tick]), .. Wire([.. tick]),
                    .. Wire(Poe2ClientMessages.ExitToCharacterSelectId >> 8, Poe2ClientMessages.ExitToCharacterSelectId & 0xff, 0)];
                ciphers.Send.Process(sent);
                await stream.WriteAsync(sent);
                using var all = new MemoryStream();
                await stream.CopyToAsync(all).WaitAsync(TimeSpan.FromSeconds(60));
                client.Close();
                await serving.WaitAsync(TimeSpan.FromSeconds(30));

                byte[] got = all.ToArray();
                ciphers.Receive.Process(got);
                // Found by all their bytes, as the messages before have no lengths here: the first clears the client's queue.
                var expected = new Poe2LatencyAnswers(keyring.Key(ticket), mask);
                byte[][] answers = [.. Enumerable.Range(0, 3).Select(_ => Wire(expected.Answer(tick)!))];
                Assert.Equal([0xffff, 0, 0], answers.Select(a => (int)BinaryPrimitives.ReadUInt16BigEndian(a.AsSpan(4))));
                int at = 0;
                foreach (byte[] answer in answers)
                {
                    int found = got.AsSpan(at).IndexOf(answer);
                    if (!on || !table) { Assert.Equal(-1, found); continue; }
                    Assert.True(found >= 0, "an answer is missing");
                    at += found + answer.Length;
                }
            });
        }
        finally { (Poe2LatencyAnswers.Enabled, Program.Poe2LatencyMask) = (enabled, before); }
    }
}
