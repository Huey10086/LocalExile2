extern alias auth;

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using GameServer.Core.Accounts;
using GameServer.Core.Diagnostics;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using InstanceDirectory = auth::InstanceDirectory;

namespace GameServer.Gateway.Tests;

/// <summary>What goes wrong between the servers: a connection reset before it is accepted, an Auth that does not answer, a call that
/// is done after nobody waits for it any more.</summary>
public sealed partial class Poe2InventorySavesTestsOverlap
{
    // Bound to a free port with the Gateway's calls going there; nobody accepts them unless the test does.
    async Task WithPort(Func<TcpListener, Task> check)
    {
        const string PortVariable = "Game_AUTH_CONTROL_PORT";
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string? before = Environment.GetEnvironmentVariable(PortVariable);
        Environment.SetEnvironmentVariable(PortVariable, $"{((IPEndPoint)listener.LocalEndpoint).Port}");
        try { await check(listener); }
        finally { Environment.SetEnvironmentVariable(PortVariable, before); }
    }

    [Fact]
    public Task A_connection_reset_before_it_was_accepted_does_not_stop_the_saves() => WithPort(async listener =>
    {
        int resets = 2;
        _ = _directory.ServeControlAsync(stop => resets-- > 0
            ? ValueTask.FromException<TcpClient>(new SocketException((int)SocketError.ConnectionReset)) : listener.AcceptTcpClientAsync(stop));
        uint ticket = await Login("Shared", 0);

        var answer = await InstanceControl.CallAsync(new() { Op = "resolve", Ticket = ticket }).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(answer.Ok, answer.Error);
        Assert.Equal("First", answer.Character);
    });

    // The listeners' loops end with their listener, not with an error of one connection.
    [Fact]
    public async Task A_stopped_listener_ends_its_loop()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var waiting = LocalAccept.NextAsync(listener.AcceptTcpClientAsync, "test");
        listener.Stop();
        await Assert.ThrowsAnyAsync<Exception>(() => waiting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(waiting.IsFaulted);

        using var stop = new CancellationTokenSource();
        using var open = new TcpListener(IPAddress.Loopback, 0);
        open.Start();
        var asked = LocalAccept.NextAsync(open.AcceptTcpClientAsync, "test", stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asked.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public Task A_player_is_turned_away_when_Auth_takes_the_call_and_does_not_answer() => WithPort(async _ =>
        Assert.Null(await GatewayCall("ResolvePoe2Ticket", "test", 7u)));

    [Fact]
    public async Task A_connection_closes_also_when_Auth_does_not_answer_that_the_player_left()
    {
        await WithPort(async auth =>
        {
            var held = new List<TcpClient>();
            var asked = new System.Collections.Concurrent.ConcurrentQueue<string>();
            var serving = Task.Run(async () =>
            {
                while (true)
                {
                    var call = await auth.AcceptTcpClientAsync();
                    held.Add(call);
                    string line = (await new StreamReader(call.GetStream()).ReadLineAsync())!;
                    asked.Enqueue(line.Contains("\"leave\"") ? "leave" : "resolve");
                    if (!line.Contains("\"leave\"")) await call.GetStream().WriteAsync("{\"ok\":false,\"error\":\"unknown\"}\n"u8.ToArray());
                }
            });
            using var gateway = new TcpListener(IPAddress.Loopback, 0);
            gateway.Start();
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)gateway.LocalEndpoint);
            var peer = await gateway.AcceptTcpClientAsync();
            var opening = new LoginWriter();
            opening.U16(Poe2Build.Opening(InstanceProtocol.TicketId));
            opening.U32(7);
            opening.U16(Poe2Build.Opening(InstanceProtocol.HelloId));
            await client.GetStream().WriteAsync((byte[])[.. opening.ToArray(), .. new byte[21]]);

            await GatewayCall("HandlePoe2Async", peer, InstanceKeyring.Random(), CancellationToken.None);
            Assert.Equal(["resolve", "resolve", "leave"], asked);
            foreach (var call in held) call.Dispose();
        });
    }

    // Auth stands still (a write that takes long, a computer that slept), the Gateway gives up, and then Auth goes on.
    async Task GivenUp(ControlRequest request)
    {
        object loads = typeof(InstanceDirectory).GetField("_loads", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(_directory)!;
        using var still = new ManualResetEventSlim();
        using var on = new ManualResetEventSlim();
        var standing = Task.Factory.StartNew(() => { lock (loads) { still.Set(); on.Wait(TimeSpan.FromSeconds(30)); } }, TaskCreationOptions.LongRunning);
        Assert.True(still.Wait(TimeSpan.FromSeconds(30)));
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => InstanceControl.CallAsync(request, ct: patience.Token));
        on.Set();
        await standing;
        await Task.Delay(500);   // Auth's turn
    }

    [Fact]
    public Task A_load_nobody_waits_for_does_not_take_the_character_from_its_session() => WithControl(async () =>
    {
        uint ticket = await Login("Shared", 0);
        var playing = Load(ticket);
        await GivenUp(new() { Op = "resolve", Ticket = ticket });

        playing.Saves.Save([Gem], [Coin]);
        Assert.True(await playing.Saves.Drain(), string.Join(", ", playing.Errors));
        Stored("First", [Gem], [Coin], []);
    });

    // A Gateway that is closed right behind a save has not lost it: the save is the newest there is.
    [Fact]
    public Task A_save_nobody_waits_for_is_kept_until_the_character_is_loaded_again() => WithControl(async () =>
    {
        uint ticket = await Login("Shared", 0);
        var playing = Load(ticket);
        await GivenUp(new() { Op = "set_items", Ticket = ticket, Session = playing.Loaded.Session, Items = [Gem] });
        Stored("First", [Gem], [], []);

        var again = Load(ticket);
        Assert.Equal([Gem], again.Loaded.Items!);
        await GivenUp(new() { Op = "set_items", Ticket = ticket, Session = playing.Loaded.Session, Items = [] });
        Stored("First", [Gem], [], []);
    });

    [Fact]
    public async Task A_late_save_does_not_go_over_a_later_one_of_its_session()
    {
        var loaded = (await Enter("Shared", 0, "First")).Loaded;
        var late = new List<ControlRequest>();
        bool lost = true;
        var playing = new Client(loaded, request =>
        {
            if (!lost) return Task.FromResult(Ask(request));
            late.Add(request);
            return Task.FromResult(new ControlResponse { Ok = false, Error = "no answer in time" });
        });
        playing.Saves.Report(new() { Op = "set_quest_flags", Flags = ["Old"] }, _ => { });
        playing.Saves.Report(new() { Op = "set_skill_slots", Values = [1, 2] }, _ => { });
        Assert.True(await playing.Saves.Drain());
        lost = false;
        // A reward: its flags go with the items.
        playing.Saves.WithNextItems(new(null, ["Old", "New"], null));
        playing.Saves.Save([Gem]);
        Assert.True(await playing.Saves.Drain());

        Assert.False(Ask(late[0]).Ok);
        Assert.True(Ask(late[1]).Ok);   // nothing newer: the skill bar is not lost
        var saved = _accounts.FindCharacter("First")!;
        Assert.Equal(["New", "Old"], saved.QuestFlags!);   // as stored: in order
        Assert.Equal([1, 2], saved.SkillSlots!);
        Stored("First", [Gem], [], []);
    }

    // The numbers tell the Gateway which of two sessions is the later one, also when Auth was started again between them.
    [Fact]
    public async Task After_a_restart_of_Auth_the_new_login_stays_and_the_old_session_ends()
    {
        await Enter("Shared", 1, "Second");
        var before = (await Enter("Shared", 0, "First")).Loaded;
        _db.Dispose();
        Start();
        var after = (await Enter("Shared", 0, "First")).Loaded;

        var ended = new List<string>();
        var sessions = new Poe2LiveSessions();
        sessions.Enter("First", before.Session, () => ended.Add("old"));
        sessions.Enter("First", after.Session, () => ended.Add("new"));
        Assert.Equal(["old"], ended);
    }

    [Fact]
    public Task A_gateway_that_starts_empties_the_instances_its_last_run_left_behind() => WithControl(async () =>
    {
        uint ticket = await Login("Shared", 0);
        Load(ticket);
        AreaInstanceState There() => _directory.Registry.Get(_directory.Handle(new() { Op = "resolve", Ticket = ticket }).Instance)!;
        var there = There();
        Assert.Equal(["First"], there.Players);
        Assert.Null(there.EmptySince);

        await Program.TellPoe2AuthOfStart(InstanceControl.Port);
        Assert.Empty(there.Players);
        Assert.NotNull(there.EmptySince);
        // One who had his ticket already is in it again when he connects.
        Assert.Equal(["First"], There().Players);
        Assert.Null(there.EmptySince);
    });

    [Fact]
    public async Task A_gateway_without_an_Auth_starts_all_the_same()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await Program.TellPoe2AuthOfStart(port).WaitAsync(TimeSpan.FromSeconds(15));
    }

    // A client that goes to its loading screen and says nothing more, not even that it left (C->S 0x355).
    [Fact]
    public async Task An_area_change_goes_on_when_the_client_says_nothing_more()
    {
        uint ticket = await Login("Shared", 0);
        var keyring = InstanceKeyring.Random();
        var moved = new TaskCompletionSource<ushort>(TaskCreationOptions.RunContinuationsAsynchronously);
        ControlResponse? Watch(ControlRequest request)
        {
            if (request.Op == "transfer") moved.TrySetResult(request.Area);
            if (request.Op != "resolve") return null;
            // An area nobody serves: the server itself sends the player on to the camp, whatever the client says.
            return _directory.Handle(request) with { Area = 0x7777 };
        }
        await ServeGateway(async () =>
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
            using var stop = new CancellationTokenSource();
            var serving = (Task)Gateway("HandlePoe2Async").Invoke(null, [await listener.AcceptTcpClientAsync(), keyring, stop.Token])!;
            var stream = client.GetStream();
            var opening = new LoginWriter();
            opening.U16(Poe2Build.Opening(InstanceProtocol.TicketId));
            opening.U32(ticket);
            opening.U16(Poe2Build.Opening(InstanceProtocol.HelloId));
            await stream.WriteAsync((byte[])[.. opening.ToArray(), .. new byte[21]]);
            await stream.ReadExactlyAsync(new byte[3]).AsTask().WaitAsync(TimeSpan.FromSeconds(60));   // start encryption
            var draining = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (await stream.ReadAsync(buffer) > 0) { } }
                catch (Exception e) when (e is IOException or ObjectDisposedException) { }
            });
            var ids = Poe2Build.Is100 ? Poe2WireIds.Client100 : Poe2WireIds.Client055f;
            byte[] generated = ids.ToWire([0, (byte)InstanceProtocolPoe2.AreaGeneratedId, .. new byte[9]]);
            new ConnectionCiphers(keyring.Key(ticket), isClient: true).Send.Process(generated);
            await stream.WriteAsync(generated);

            // The change area went out, and the client says nothing to it.
            Assert.NotEqual(0, await moved.Task.WaitAsync(TimeSpan.FromSeconds(60)));
            stop.Cancel();
            await serving.WaitAsync(TimeSpan.FromSeconds(30));
            client.Close();
            await draining;
        }, Watch);
    }

    // A character from a league this server does not have (any more): the list again and the reason, on a connection that stays.
    [Fact]
    public async Task Play_with_a_league_that_is_gone_is_refused_and_enters_no_instance()
    {
        var owner = _accounts.FindCharacter("Stranger")!.AccountId;
        Assert.True(_accounts.CreateCharacter(owner, "Relic", CharacterClass.Witch, "Bygone").Ok);

        var answer = await PressPlay("Other", 1);
        Assert.IsType<CharacterListPoe2>(answer[0]);
        Assert.Equal(LoginServerSession.ResultLeagueDoesNotExist, Assert.IsType<ResultPoe2>(answer[1]).Result);
        foreach (var area in Poe2Areas.Towns)
            Assert.DoesNotContain(_directory.Registry.List(area.Hash), i => i.Players.Contains("Relic"));
        Assert.Equal("Bygone", _accounts.FindCharacter("Relic")!.League);
        Assert.Equal("Stranger", (await Enter("Other", 0, "Stranger")).Loaded.Character);
    }

    [Theory]
    [InlineData("Hardcore", "Standard")]
    [InlineData("SSF Hardcore", "SSF Standard")]
    public async Task A_hardcore_death_moves_the_character_with_all_it_has_to_the_parent_league(string league, string parent)
    {
        var owner = _accounts.FindCharacter("Stranger")!.AccountId;
        Assert.True(_accounts.CreateCharacter(owner, "Mortal", CharacterClass.Witch, league).Ok);
        var playing = await Enter("Other", 1, "Mortal");
        Assert.True(playing.Loaded.Hardcore);
        playing.Saves.Save([Gem, Coin]);
        string? moved = null;
        playing.Saves.Report(new() { Op = "set_hardcore_death" }, saved => moved = saved.League ?? saved.Error);
        playing.Saves.SaveProgress(500, 60);   // the death's own loss comes behind it
        playing.Saves.Save([Gem]);
        Assert.True(await playing.Saves.Drain(), string.Join(", ", playing.Errors));

        Assert.Equal(parent, moved);
        var dead = _accounts.FindCharacter("Mortal")!;
        Assert.Equal((parent, league, 500u, 60u), (dead.League, dead.HardcoreDeath!.SourceLeague, dead.Experience, dead.Gold));
        Stored("Mortal", [Gem], [], []);
        Assert.False(Ask(new() { Op = "transfer", Ticket = playing.Loaded.Ticket, Area = 0x9875 }).Ok);

        var again = await Enter("Other", 1, "Mortal");
        Assert.Equal((false, parent), (again.Loaded.Hardcore, again.Loaded.League));
        Assert.Equal([Gem], again.Loaded.Items!);
        playing.Saves.Save([]);
        Assert.False(await playing.Saves.Drain());
        Stored("Mortal", [Gem], [], []);

        // Only a Hardcore character can die for good.
        Assert.False(Ask(new() { Op = "set_hardcore_death", Ticket = again.Loaded.Ticket, Session = again.Loaded.Session }).Ok);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_hardcore_death_through_a_session_moves_the_character_to_the_parent_league_on_exit_and_disconnect(bool disconnectImmediately)
    {
        var owner = _accounts.FindCharacter("Stranger")!.AccountId;
        Assert.True(_accounts.CreateCharacter(owner, "Doomed", CharacterClass.Witch, "Hardcore").Ok);
        var hcStashItem = new SavedItem(Tab, 0, 0, 789, 3);
        var playing = await Enter("Other", 1, "Doomed");
        Assert.True(playing.Loaded.Hardcore);
        Assert.Equal("Hardcore", playing.Loaded.League);
        playing.Saves.Save([Gem, Coin], [hcStashItem]);
        Assert.True(await playing.Saves.Drain(), string.Join(", ", playing.Errors));

        // Kill the Hardcore character through a live InstanceSessionPoe2 wired like Gateway's OnHardcoreDeath.
        var variety = new Poe2Monsters.Variety("Metadata/Monsters/Zombies/CourtGuardZombieUnarmed", 1736,
            [.. MonsterObjectPoe2.BaseComponents], AttackSpeed: 2000, MaximumAttackDistance: 7, MovementSpeed: 7, MaxAgroRange: 40);
        var killer = new Poe2Monster(variety.Id, 1736, 2, new MonsterObjectPoe2(205, 200, 20, MonsterObjectPoe2.BaseComponents),
            variety, null, new Poe2Monsters.Attack(60, 60, 2000, 7, 21391, 26777));
        string? moved = null;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58),
            walkSpeed: 10, monsters: [killer], random: new Random(1))
        {
            OnHardcoreDeath = () => playing.Saves.Report(new() { Op = "set_hardcore_death" },
                saved => moved = saved.League ?? saved.Error),
        };
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), -InstanceSessionPoe2.ArrivalSeconds);
        session.Tick(0);
        session.Tick(1);
        Assert.Equal(0, session.PlayerLife);

        if (!disconnectImmediately)
        {
            // Normal exit to character selection (C->S 0x173) drains saves before closing.
            session.Handle(Convert.FromHexString("017300"), 2);
            Assert.True(session.ExitRequested);
        }
        // Both exit and immediate disconnect drain the session's save queue in Gateway.
        Assert.True(await playing.Saves.Drain(), string.Join(", ", playing.Errors));
        Assert.Equal("Standard", moved);

        // Character selection lists Doomed exactly once, in the parent league.
        var login = new LoginServerSession(_accounts);
        login.Handle(new AccountLogin(2, "Other", new byte[32], AccountService.ClientPasswordDigest("pw1234"),
            new byte[32], false, false, 0x40, 0));
        var list = Assert.IsType<CharacterListPoe2>(Assert.Single(login.Handle(new U32Message(0x18, 1))));
        var entry = Assert.Single(list.Entries, e => e.Name == "Doomed");
        Assert.Equal("Standard", entry.League);

        // Cannot transfer or re-enter the old Hardcore instance via the old ticket.
        Assert.False(Ask(new() { Op = "transfer", Ticket = playing.Loaded.Ticket, Area = 0x9875 }).Ok);
        Assert.False(Ask(new() { Op = "resolve", Ticket = playing.Loaded.Ticket }).Ok);

        // Re-entering loads Doomed in Standard with its items intact and a new non-Hardcore instance.
        var again = await Enter("Other", 1, "Doomed");
        Assert.Equal((false, "Standard"), (again.Loaded.Hardcore, again.Loaded.League));
        Assert.Equal([Gem, Coin], again.Loaded.Items!);
        Assert.NotEqual(playing.Loaded.Instance, again.Loaded.Instance);

        // Account's Hardcore stash is unchanged.
        Assert.Equal([hcStashItem], _accounts.GetAccount(owner)!.Poe2Stash ?? []);
    }

}
