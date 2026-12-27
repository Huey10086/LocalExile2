using System.Net;
using System.Net.Sockets;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Gateway.Tests;

public class Poe2TransferTests
{
    [Fact]
    public async Task A_frame_change_wakes_a_silent_read_and_keeps_the_socket_writable()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var wait = new Poe2LeaveWait(TimeSpan.FromMilliseconds(25), stop.Token);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, stop.Token);
        using var server = await listener.AcceptTcpClientAsync(stop.Token);
        var stream = server.GetStream();
        var buffer = new byte[1];
        var pending = stream.ReadAsync(buffer, wait.ReadToken(false)).AsTask();
        wait.Observe(InstanceProtocolPoe2.FrameEnd());
        Assert.False(wait.Due(true));
        Assert.False(pending.IsCompleted);
        wait.Observe(InstanceProtocolPoe2.ChangeArea(7));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.True(wait.Due(false));
        Assert.False(wait.ReadToken(true).IsCancellationRequested);
        await stream.WriteAsync(new byte[] { 0x29 }, stop.Token);
        Assert.Equal(1, await client.GetStream().ReadAsync(buffer, stop.Token));
        Assert.Equal(0x29, buffer[0]);
    }

    [Fact]
    public void Acknowledgement_moves_immediately_and_shutdown_never_starts_a_transfer()
    {
        using var stop = new CancellationTokenSource();
        using var wait = new Poe2LeaveWait(TimeSpan.FromMinutes(1), stop.Token);
        wait.Observe(InstanceProtocolPoe2.ChangeArea(9));
        Assert.True(wait.Due(true));
        Assert.False(wait.Due(false));
        stop.Cancel();
        Assert.False(wait.Due(true));
        Assert.False(wait.Due(false));
        Assert.True(wait.ReadToken(false).IsCancellationRequested);
    }

    [Fact]
    public async Task Rejected_transfers_end_the_old_connection_instead_of_reporting_success()
    {
        await Assert.ThrowsAsync<IOException>(() => Program.TransferPoe2("test", 5, 6, 7, false, InstanceKeyring.Random(),
            (_, _) => throw new InvalidOperationException("unexpected destination"),
            control: _ => Task.FromResult(new ControlResponse { Error = "rejected" })));
    }

    [Fact]
    public async Task A_failed_destination_write_releases_only_its_unclaimed_ticket()
    {
        const uint next = 0x7fa01001;
        var requests = new List<ControlRequest>();
        try
        {
            await Assert.ThrowsAsync<IOException>(() => Program.TransferPoe2("test", 5, 6, 7, false, InstanceKeyring.Random(),
                (_, _) => throw new IOException("closed"), control: request =>
                {
                    requests.Add(request);
                    return Task.FromResult(new ControlResponse { Ok = true, Area = 7, Ticket = next });
                }));
            Assert.False(Poe2Areas.CameFrom.ContainsKey(next));
            Assert.Equal(new[] { ("transfer", 5u), ("leave", next) }, requests.Select(r => (r.Op, r.Ticket)));
        }
        finally { Poe2Areas.CameFrom.TryRemove(next, out _); }
    }

    [Fact]
    public async Task A_consumed_arrival_is_never_released_again_on_a_late_write_failure()
    {
        const uint next = 0x7fa01003;
        var requests = new List<ControlRequest>();
        await Assert.ThrowsAsync<IOException>(() => Program.TransferPoe2("test", 5, 6, 7, false, InstanceKeyring.Random(),
            (_, _) =>
            {
                Assert.True(Poe2Areas.CameFrom.TryRemove(next, out _));
                throw new IOException("closed after consumption");
            }, control: request =>
            {
                requests.Add(request);
                return Task.FromResult(new ControlResponse { Ok = true, Area = 7, Ticket = next });
            }));
        Assert.Equal("transfer", Assert.Single(requests).Op);
    }

    [Fact]
    public async Task Repeated_crossings_use_each_tickets_own_walkable_return_gate_only_once()
    {
        var keyring = InstanceKeyring.Random();
        for (uint n = 0; n < 32; ++n)
        {
            uint next = 0x7fa01100 + n;
            ushort from = (ushort)(n % 2 == 0 ? 6 : 7), to = (ushort)(13 - from);
            var exits = new AreaTransitionObjectPoe2[] { new(50, 50, from), new(150, 150, from), new(250, 250, to) };
            try
            {
                await Program.TransferPoe2("test", next - 1, from, to, false, keyring, (_, _) => Task.CompletedTask,
                    control: request => Task.FromResult(new ControlResponse { Ok = true, Area = request.Area, Ticket = next }));
                var spawn = Program.Poe2Spawn("test", next, to, exits, [], (x, y) => x >= 140 && y >= 140);
                Assert.InRange(spawn.X, 140, 170);
                Assert.InRange(spawn.Y, 140, 170);
                Assert.False(Poe2Areas.CameFrom.ContainsKey(next));
            }
            finally { Poe2Areas.CameFrom.TryRemove(next, out _); }
        }
    }

    [Fact]
    public void A_blocked_nearest_arrival_marker_does_not_hide_the_next_valid_marker()
    {
        const string marker = "Metadata/MiscellaneousObjects/AreaTransition_Auto";
        var spawn = Poe2Areas.Arrival(6, [new(50, 50, 6)],
            [new(marker, null, null, 51, 50, 0), new(marker, null, null, 75, 50, 0)], (x, y) => x == 75 && y == 50);
        Assert.Equal((75, 50), spawn);
    }

    [Fact]
    public async Task An_expired_portal_retries_once_without_the_old_instances_cell()
    {
        const uint next = 0x7fa01002;
        var requests = new List<ControlRequest>();
        int writes = 0;
        try
        {
            await Program.TransferPoe2("test", 5, 6, 7, false, InstanceKeyring.Random(),
                (_, _) => { writes++; return Task.CompletedTask; }, instance: 11, portal: new(11, (4, 9)), control: request =>
                {
                    requests.Add(request);
                    return Task.FromResult(request.Instance == 11 ? new ControlResponse { Error = "gone" } :
                        new ControlResponse { Ok = true, Area = 7, Ticket = next });
                });
            Assert.Equal(new ulong[] { 11, 0 }, requests.Select(r => r.Instance));
            Assert.Equal(1, writes);
            Assert.Equal(new Poe2Areas.Transfer(6, ByPortal: true), Poe2Areas.CameFrom[next]);
        }
        finally { Poe2Areas.CameFrom.TryRemove(next, out _); }
    }
}
