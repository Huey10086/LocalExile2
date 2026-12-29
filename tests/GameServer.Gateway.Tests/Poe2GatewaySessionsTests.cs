extern alias auth;

using System.Net;
using System.Net.Sockets;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using GameServer.Storage;
using InstanceDirectory = auth::InstanceDirectory;

namespace GameServer.Gateway.Tests;

public class Poe2GatewaySessionsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stop_waits_for_disconnecting_and_connected_sessions_to_finish_saving(bool alreadyCancelled)
    {
        using var shutdown = new CancellationTokenSource();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var sessions = new Poe2GatewaySessions(shutdown, Assert.Fail);
        var first = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<ControlResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // This client has already disconnected, but its write is still in progress.
        var earlier = new Poe2InventorySaves(1, (_, ct) => first.Task.WaitAsync(ct), Assert.Fail);
        earlier.SaveProgress(10, 12);
        sessions.Run(_ => earlier.Drain());
        sessions.Run(_ => Task.CompletedTask);
        sessions.Run(async stop =>
        {
            var active = new Poe2InventorySaves(2, (_, ct) => second.Task.WaitAsync(ct), Assert.Fail);
            active.SaveProgress(20, 34);
            try { await Task.Delay(Timeout.Infinite, stop); }
            finally
            {
                closing.SetResult();
                Assert.True(await active.Drain());
                released.SetResult();
            }
        });

        if (alreadyCancelled) shutdown.Cancel();
        var drain = sessions.StopAsync(TimeSpan.FromSeconds(5));
        await closing.Task.WaitAsync(deadline.Token);
        Assert.False(drain.IsCompleted);
        second.SetResult(new() { Ok = true });
        await released.Task.WaitAsync(deadline.Token);
        Assert.False(drain.IsCompleted);
        first.SetResult(new() { Ok = true });
        Assert.True(await drain.WaitAsync(deadline.Token));
        Assert.True(await earlier.Drain());
    }

    [Fact]
    public async Task A_stalled_handler_reports_an_incomplete_shutdown_instead_of_waiting_forever()
    {
        using var shutdown = new CancellationTokenSource();
        var reports = new List<string>();
        var sessions = new Poe2GatewaySessions(shutdown, reports.Add);
        var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        sessions.Run(_ => stalled.Task);
        try
        {
            Assert.False(await sessions.StopAsync(TimeSpan.Zero).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(shutdown.IsCancellationRequested);
            Assert.Contains("Saves may be incomplete", Assert.Single(reports));
        }
        finally { stalled.TrySetResult(); }
    }

    [Fact]
    public async Task A_session_that_fails_does_not_end_the_wait_for_anothers_last_save()
    {
        using var shutdown = new CancellationTokenSource();
        var reports = new List<string>();
        var sessions = new Poe2GatewaySessions(shutdown, reports.Add);
        var save = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool saved = false;
        sessions.Run(_ => throw new InvalidDataException("broken"));
        sessions.Run(async _ => { await save.Task; saved = true; });
        var stop = sessions.StopAsync(TimeSpan.FromSeconds(20));
        await Task.Delay(50);
        Assert.False(stop.IsCompleted);
        Assert.Contains("broken", Assert.Single(reports));
        save.SetResult();
        Assert.True(await stop);
        Assert.True(saved);
        Assert.Single(reports);
    }

    [Fact]
    public async Task A_second_stop_after_a_late_save_finds_the_work_done()
    {
        using var shutdown = new CancellationTokenSource();
        var reports = new List<string>();
        var sessions = new Poe2GatewaySessions(shutdown, reports.Add);
        var save = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int entered = 0, saves = 0;
        sessions.Run(async _ => { entered++; await save.Task; saves++; });
        Assert.False(await sessions.StopAsync(TimeSpan.Zero));
        Assert.Contains("1 session(s) pending", Assert.Single(reports));
        save.SetResult();
        Assert.True(await sessions.StopAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal((1, 1, 1), (entered, saves, reports.Count));
    }

    [Fact]
    public async Task The_shutdown_report_counts_the_unfinished_sessions_only()
    {
        using var shutdown = new CancellationTokenSource();
        var reports = new List<string>();
        var sessions = new Poe2GatewaySessions(shutdown, reports.Add);
        var stalled = Enumerable.Range(0, 2).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        var cleaned = new int[4];
        async Task Session(int i, Func<Task> work) { try { await work(); } finally { Interlocked.Increment(ref cleaned[i]); } }
        sessions.Run(_ => Session(0, () => Task.CompletedTask));
        sessions.Run(stop => Session(1, () => Task.Delay(Timeout.Infinite, stop)));
        sessions.Run(_ => Session(2, () => stalled[0].Task));
        sessions.Run(_ => Session(3, () => stalled[1].Task));
        Assert.False(await sessions.StopAsync(TimeSpan.FromMilliseconds(300)));
        Assert.Contains("2 session(s) pending", Assert.Single(reports));
        Assert.Equal([1, 1, 0, 0], cleaned);
        foreach (var one in stalled) one.SetResult();
        Assert.True(await sessions.StopAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal([1, 1, 1, 1], cleaned);
    }

    [Fact]
    public void Party_invite_refuses_unknown_offline_and_own_names_without_closing_or_messaging_others()
    {
        var live = new Poe2LiveSessions();
        bool aliceClosed = false, bobClosed = false;
        var aliceLive = live.Enter("Alice", 1, () => aliceClosed = true);
        var bobLive = live.Enter("Bob", 2, () => bobClosed = true);
        var offlineLive = live.Enter("OfflineChar", 3, () => { });
        live.Leave(offlineLive);

        Assert.True(live.IsOnline("Alice"));
        Assert.True(live.IsOnline("bob"));
        Assert.False(live.IsOnline("OfflineChar"));
        Assert.False(live.IsOnline("NoSuchPlayer"));

        var alice = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58, Name: "Alice"), walkSpeed: 10)
        {
            IsCharacterOnline = live.IsOnline,
        };
        var bob = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58, Name: "Bob"), walkSpeed: 10)
        {
            IsCharacterOnline = live.IsOnline,
        };
        byte[] areaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
        alice.Handle(areaGenerated, 0);
        bob.Handle(areaGenerated, 0);

        static byte[] Invite(string name) =>
            new LoginWriter().U16(Poe2ClientMessages.PartyInviteId).U8(0).WStr(name).ToArray();

        static string ReadChat(byte[] m)
        {
            var r = new LoginReader(m);
            Assert.Equal(InstanceShopPoe2.ChatLineId, r.U16());
            r.U8();
            r.WStr();
            return r.WStr();
        }

        // Unknown name -> exactly one refusal chat line, connection stays open, Bob receives nothing.
        var unknownReply = alice.Handle(Invite("NoSuchPlayer"), 1);
        Assert.Contains("NoSuchPlayer", ReadChat(Assert.Single(unknownReply)));
        Assert.False(alice.ExitRequested);
        Assert.False(aliceClosed);
        Assert.False(bobClosed);
        Assert.Empty(bob.Tick(1));

        // Offline character -> exactly one refusal chat line, connection stays open, Bob receives nothing.
        var offlineReply = alice.Handle(Invite("OfflineChar"), 2);
        Assert.Contains("OfflineChar", ReadChat(Assert.Single(offlineReply)));
        Assert.False(alice.ExitRequested);
        Assert.False(aliceClosed);
        Assert.False(bobClosed);
        Assert.Empty(bob.Tick(2));

        // Sender's own name (case-insensitive) -> exactly one refusal chat line, connection stays open, Bob receives nothing.
        var selfReply = alice.Handle(Invite("alice"), 3);
        Assert.Contains("yourself", ReadChat(Assert.Single(selfReply)));
        Assert.False(alice.ExitRequested);
        Assert.False(aliceClosed);
        Assert.False(bobClosed);
        Assert.Empty(bob.Tick(3));

        live.Leave(aliceLive);
        live.Leave(bobLive);
    }

    [Fact]
    public async Task Two_characters_of_one_league_share_the_same_town_instance_while_another_league_gets_its_own()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"party04-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        var sockets = new List<TcpClient>();
        try
        {
            using var db = new SaveDatabase(Path.Combine(folder, "saves.db"));
            var accounts = new AccountService(new SqliteAccountStore(db));
            var directory = new InstanceDirectory(new InstanceRegistry(), accounts);
            var live = new Poe2LiveSessions();

            var a1 = accounts.Register("PlayerOne", "pw1234").Value!.Id;
            var a2 = accounts.Register("PlayerTwo", "pw1234").Value!.Id;
            var a3 = accounts.Register("PlayerThree", "pw1234").Value!.Id;
            Assert.True(accounts.CreateCharacter(a1, "One", CharacterClass.Witch, "Standard").Ok);
            Assert.True(accounts.CreateCharacter(a2, "Two", CharacterClass.Warrior, "Standard").Ok);
            Assert.True(accounts.CreateCharacter(a3, "HcOne", CharacterClass.Ranger, "Hardcore").Ok);

            async Task<(uint Ticket, ControlResponse Resolved, TcpClient Client, TcpClient Peer, Poe2LiveSessions.Entry Live, Func<bool> IsClosed)> EnterTown(string account)
            {
                using var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                var client = new TcpClient();
                sockets.Add(client);
                await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
                var peer = await listener.AcceptTcpClientAsync();
                sockets.Add(peer);

                InstanceDirectory.LoginLink? link = null;
                var session = new LoginServerSession(accounts) { Assign = s => directory.AssignStart(s, link!) };
                link = new InstanceDirectory.LoginLink(peer.GetStream(), session.Keyring.Ciphers(1), session, account, LoginDialect.Poe2V100);
                session.Handle(new AccountLogin(2, account, new byte[32], AccountService.ClientPasswordDigest("pw1234"),
                    new byte[32], false, false, 0x40, 0));
                var assigned = Assert.IsType<InstanceInfoPoe2>(Assert.Single(session.Handle(new PlayPoe2(0, [new(0, 0)]))));
                var resolved = directory.Handle(new ControlRequest { Op = "resolve", Ticket = assigned.U32_38 });
                Assert.True(resolved.Ok, resolved.Error);
                bool closed = false;
                var entry = live.Enter(resolved.Character!, resolved.Session, () => { closed = true; client.Close(); });
                return (assigned.U32_38, resolved, client, peer, entry, () => closed);
            }

            var one = await EnterTown("PlayerOne");
            var two = await EnterTown("PlayerTwo");
            var hc = await EnterTown("PlayerThree");

            // Two characters in Standard share the exact same town instance, seed, and area.
            Assert.Equal((one.Resolved.Instance, one.Resolved.Seed, one.Resolved.Area),
                (two.Resolved.Instance, two.Resolved.Seed, two.Resolved.Area));

            // A character in Hardcore gets a different town instance number for the same town area.
            Assert.Equal(one.Resolved.Area, hc.Resolved.Area);
            Assert.NotEqual(one.Resolved.Instance, hc.Resolved.Instance);

            // Closing One's local connection leaves Two's connection open and active.
            one.Client.Close();
            one.Peer.Close();
            live.Leave(one.Live);
            Assert.True(directory.Handle(new ControlRequest { Op = "leave", Ticket = one.Ticket }).Ok);
            Assert.False(two.IsClosed());
            Assert.True(two.Client.Connected);
            Assert.True(two.Peer.Connected);
            live.Leave(two.Live);
            live.Leave(hc.Live);
        }
        finally
        {
            foreach (var s in sockets) s.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }
}
