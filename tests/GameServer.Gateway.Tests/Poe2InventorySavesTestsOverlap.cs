extern alias auth;

using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using GameServer.Storage;
using InstanceDirectory = auth::InstanceDirectory;

namespace GameServer.Gateway.Tests;

/// <summary>Two sessions of one account at the same time, on Auth's own ticket directory and a disposable database. Auth
/// gives every login a ticket and keeps the old ones, so an earlier session can still save after a later one loaded the
/// character or the stash it shares.</summary>
[Collection(SharedState.Name)]
public sealed partial class Poe2InventorySavesTestsOverlap : SharedState
{
    const uint Tab = 0x800, GuildTab = 0x900;
    static readonly SavedItem Coin = new(1, 0, 0, 123, 4), Gem = new(1, 2, 0, 456, 1);

    readonly string _folder = Path.Combine(Path.GetTempPath(), $"overlap-{Guid.NewGuid():N}");
    SaveDatabase _db;
    AccountService _accounts;
    InstanceDirectory _directory;
    readonly List<TcpClient> _sockets = [];

    public Poe2InventorySavesTestsOverlap()
    {
        Start();
        foreach (var (account, characters) in new[] { ("Shared", new[] { "First", "Second" }), ("Other", ["Stranger"]) })
        {
            var id = _accounts.Register(account, "pw1234").Value!.Id;
            foreach (string name in characters) Assert.True(_accounts.CreateCharacter(id, name, CharacterClass.Witch).Ok);
        }
    }

    // Auth as it starts, on the database it left.
    [MemberNotNull(nameof(_db), nameof(_accounts), nameof(_directory))]
    void Start()
    {
        _db = new SaveDatabase(Path.Combine(_folder, "saves.db"));
        _accounts = new AccountService(new SqliteAccountStore(_db));
        _directory = new InstanceDirectory(new InstanceRegistry(), _accounts);
    }

    public override void Dispose()
    {
        Poe2Endgame.Reset();
        Poe2Areas.ServeEndgame([]);
        (Poe2Endgame.Rules, Poe2Endgame.Enabled) = (null, false);
        foreach (var socket in _sockets) socket.Dispose();
        _db.Dispose();
        Directory.Delete(_folder, recursive: true);
        base.Dispose();
    }

    /// <summary>A character entered through its own login connection, as the Gateway has it: what Auth gave it to load, its
    /// save queue and the reason the queue stopped.</summary>
    sealed class Client(ControlResponse loaded, Func<ControlRequest, Task<ControlResponse>> send)
    {
        public ControlResponse Loaded => loaded;
        public List<string> Errors { get; } = [];
        /// <summary>Set: the next request waits for it on its way to Auth.</summary>
        public TaskCompletionSource? Hold;
        public Poe2InventorySaves Saves => field ??= new(loaded.Ticket, Poe2InventorySaves.InSession(loaded.Session, async (request, _) =>
        {
            if (Interlocked.Exchange(ref Hold, null) is { } hold) await hold.Task;
            return await send(request);
        }), Errors.Add);
    }

    // Through the control protocol's JSON, as between the two servers.
    internal ControlResponse Ask(ControlRequest request) => Copy(_directory.Handle(Copy(request)));
    static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, InstanceControl.Json), InstanceControl.Json)!;

    internal async Task<uint> Login(string account, uint character) =>
        Assert.IsType<InstanceInfoPoe2>(Assert.Single(await PressPlay(account, character))).U32_38;

    async Task<IReadOnlyList<ILoginMessage>> PressPlay(string account, uint character)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient();
        _sockets.Add(client);
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
        var peer = await listener.AcceptTcpClientAsync();
        _sockets.Add(peer);
        InstanceDirectory.LoginLink? link = null;
        var session = new LoginServerSession(_accounts) { Assign = s => _directory.AssignStart(s, link!) };
        link = new InstanceDirectory.LoginLink(peer.GetStream(), session.Keyring.Ciphers(1), session, "test", LoginDialect.Poe2V100);
        session.Handle(new AccountLogin(2, account, new byte[32], AccountService.ClientPasswordDigest("pw1234"),
            new byte[32], false, false, 0x40, 0));
        return session.Handle(new PlayPoe2(0, [new(character, 0)]));
    }

    Client Load(uint ticket)
    {
        var loaded = Ask(new() { Op = "resolve", Ticket = ticket });
        Assert.True(loaded.Ok, loaded.Error);
        return new(loaded with { Ticket = ticket }, request => Task.FromResult(Ask(request)));
    }

    async Task<Client> Enter(string account, uint character, string name)
    {
        var client = Load(await Login(account, character));
        Assert.Equal(name, client.Loaded.Character);
        return client;
    }

    void Stored(string character, SavedItem[] items, SavedItem[] stash, SavedItem[] guild)
    {
        var c = _accounts.FindCharacter(character)!;
        var account = _accounts.GetAccount(c.AccountId)!;
        Assert.Equal(items, c.Items ?? []);
        Assert.Equal(stash, account.Poe2Stash ?? []);
        Assert.Equal(guild, account.Poe2GuildStash ?? []);
    }

    [Fact]
    public async Task The_persistent_skills_switches_are_saved_with_the_character()
    {
        var first = await Enter("Shared", 0, "First");
        Assert.Null(first.Loaded.SkillSwitches);                                             // a save from before they were kept
        first.Saves.Report(new() { Op = "set_skill_switches", Values = [0x105, 0x000] }, saved => Assert.True(saved.Ok, saved.Error));
        Assert.True(await first.Saves.Drain());

        Assert.Equal([0x000, 0x105], (await Enter("Shared", 0, "First")).Loaded.SkillSwitches);
        Assert.Null((await Enter("Shared", 1, "Second")).Loaded.SkillSwitches);
    }

    [Fact]
    public async Task The_caravans_stop_is_saved_with_the_character()
    {
        var first = await Enter("Shared", 0, "First");
        Assert.Null(first.Loaded.CaravanStop);                                               // a save from before it was kept
        first.Saves.Report(new() { Op = "set_caravan_stop", CaravanStop = "G2_4_1" }, saved => Assert.True(saved.Ok, saved.Error));
        Assert.True(await first.Saves.Drain());

        Assert.Equal("G2_4_1", (await Enter("Shared", 0, "First")).Loaded.CaravanStop);
        Assert.Null((await Enter("Shared", 1, "Second")).Loaded.CaravanStop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_delayed_stash_save_of_the_character_left_does_not_undo_the_next_ones_transfer(bool guild)
    {
        SavedItem In(SavedItem item) => item with { InventoryId = guild ? GuildTab : Tab };
        Task<bool> Move(Client client, SavedItem[] items, SavedItem[] shared)
        {
            if (guild) client.Saves.Save(items, guild: shared); else client.Saves.Save(items, shared);
            return client.Saves.Drain();
        }
        var first = await Enter("Shared", 0, "First");
        Assert.True(await Move(first, [Gem], [In(Coin)]));

        // First deposits its gem, but Second is in the game before the save reaches Auth.
        var hold = first.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = Move(first, [], [In(Coin), In(Gem)]);
        var second = await Enter("Shared", 1, "Second");
        Assert.Equal([In(Coin)], (guild ? second.Loaded.GuildStash : second.Loaded.Stash)!);
        Assert.True(await Move(second, [Coin], []));
        hold.SetResult();

        Assert.False(await late);
        Assert.Contains("newer session", Assert.Single(first.Errors));
        Stored("Second", [Coin], [], []);   // the coin once, with Second
        Stored("First", [Gem], [], []);     // the gem once, still with First
        Assert.Empty(second.Errors);
    }

    [Fact]
    public void A_superseded_visit_cannot_append_a_late_receipt_twice()
    {
        var ledger = new Poe2MerchantLedger();
        var reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var record = ledger.OpenVisit([], [Gem], () => reply.Task);
        var sale = new InstanceAsyncTradePoe2.Sale(100, Coin.TypeHash, 4, new(Gem.TypeHash, ["Base"], 1));
        record([sale], [Coin], []);
        Assert.Empty(ledger.Sales);
        ledger.OpenVisit([Coin], [], () => Task.FromResult(true));
        Assert.Equal(sale, Assert.Single(ledger.Sales));
        reply.SetResult(true);
        record([sale], [Coin], []);
        Assert.Equal(sale, Assert.Single(ledger.Sales));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_slow_area_open_cannot_displace_a_newer_merchant_visit(bool saleAlreadyQueued, bool disconnecting)
    {
        Assert.True(_accounts.SetItems("First", [], [Gem]).Ok);
        var slow = await Enter("Shared", 0, "First");
        var current = await Enter("Shared", 0, "First");
        Assert.True(slow.Loaded.Session > 0 && slow.Loaded.Session < current.Loaded.Session);
        var ledger = new Poe2MerchantLedger();
        using var closed = new CancellationTokenSource();
        Poe2MerchantLedger.RecordBatch Open(Client c, CancellationToken token = default) =>
            ledger.OpenVisit(c.Loaded.Items, c.Loaded.Stash, c.Saves.Drain, c.Loaded.Session, token);
        var record = Open(current, closed.Token);
        var hold = current.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var sale = new InstanceAsyncTradePoe2.Sale(100, Coin.TypeHash, 4, new(Gem.TypeHash, ["Base"], 1));
        void Sell()
        {
            current.Saves.Save([Coin], []);
            record([sale], [Coin], []);
        }
        if (saleAlreadyQueued) Sell();
        if (disconnecting) closed.Cancel();
        var stale = Open(slow);  // older layout finishes loading after the newer one
        slow.Saves.Save([Coin], []);
        stale([sale with { When = 200 }], [Coin], []);
        Assert.False(await slow.Saves.Drain());
        if (!saleAlreadyQueued) Sell();
        Assert.Empty(ledger.Sales);
        hold.SetResult();
        Assert.True(await current.Saves.Drain());
        Assert.Equal(sale, Assert.Single(ledger.Sales));
        Open(await Enter("Shared", 0, "First"));
        Assert.Equal(sale, Assert.Single(ledger.Sales));
        Stored("First", [Coin], [], []);
    }

    [Fact]
    public void After_disconnect_a_restarted_auth_can_begin_again_at_generation_one()
    {
        var ledger = new Poe2MerchantLedger();
        using var closed = new CancellationTokenSource();
        ledger.OpenVisit([], [Gem], () => Task.FromResult(true), 23, closed.Token);
        closed.Cancel();
        var record = ledger.OpenVisit([], [Gem], () => Task.FromResult(true), 1);
        var sale = new InstanceAsyncTradePoe2.Sale(100, Coin.TypeHash, 4, new(Gem.TypeHash, ["Base"], 1));
        record([sale], [Coin], []);
        Assert.Equal(sale, Assert.Single(ledger.Sales));
    }

    [Fact]
    public void Matching_currency_alone_does_not_confirm_an_unpaid_listing()
    {
        var ledger = new Poe2MerchantLedger();
        var listing = Gem with { InventoryId = 0x804, Note = "~b/o 4 wisdom" };
        var record = ledger.OpenVisit([], [listing], () => Task.FromResult(false));
        record([new(100, Coin.TypeHash, 4, new(Gem.TypeHash, ["Base"], 1))], [Coin], []);
        ledger.OpenVisit([Coin], [listing], () => Task.FromResult(true));
        Assert.Empty(ledger.Sales);
    }

    [Theory]
    [InlineData("saved")]
    [InlineData("rejected")]
    [InlineData("lost before commit")]
    [InlineData("lost reply")]
    public async Task The_merchant_panel_shows_only_the_sale_that_paid_the_backpack(string outcome)
    {
        var wisdom = new Poe2Items.ItemType("Metadata/Items/Currency/CurrencyIdentification", 1, "Scroll", 123,
            1, 1, 1, 1, ["Base", "Stack"], MaxStack: 40);
        var types = new Dictionary<string, Poe2Items.ItemType> { [wisdom.Id] = wisdom };
        var listing = new SavedItem(0x804, 0, 0, wisdom.Hash, 1, Note: "~b/o 3 wisdom");
        Assert.True(_accounts.SetStashTabs("First", [new(InstanceStashPoe2.TradeStash, "Shop")], null).Ok);
        Assert.True(_accounts.SetItems("First", [Coin], [listing]).Ok);
        var stocks = new Poe2VendorStockStore();

        InstanceSessionPoe2 Visit(Client c, ulong time)
        {
            var r = c.Loaded;
            var stock = stocks.Of(r.CharacterId, r.Character!);
            var visit = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58),
                itemTypes: types, items: r.Items, stash: r.Stash, stashTabs: r.StashTabs,
                onStashMove: (items, stash) => c.Saves.Save(items, stash))
            {
                MerchantClock = () => time, VendorStocks = stock,
                RecordMerchantSales = stock.MerchantLedger.OpenVisit(r.Items, r.Stash, c.Saves.Drain, r.Session),
            };
            visit.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            return visit;
        }

        var entered = await Enter("Shared", 0, "First");
        var first = new Client(entered.Loaded, request =>
        {
            if (outcome == "lost before commit") throw new IOException("offline");
            var response = Ask(request);
            if (outcome == "lost reply") throw new IOException("lost reply");
            return Task.FromResult(response);
        });
        var old = Visit(first, 100);
        var hold = first.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        old.Tick(0);
        Assert.False(first.Saves.Drain().IsCompleted);
        Assert.Empty(old.MerchantLedger.Sales);
        if (outcome == "rejected") await Enter("Shared", 1, "Second"); // invalidates the old account stash
        hold.SetResult();
        Assert.Equal(outcome == "saved", await first.Saves.Drain());

        bool paid = outcome is "saved" or "lost reply";
        var payment = Coin with { Stack = 7 };
        Stored("First", [paid ? payment : Coin], paid ? [] : [listing], []);
        var next = await Enter("Shared", 0, "First");
        var current = Visit(next, 200);
        Assert.Equal(paid ? 1 : 0, current.MerchantLedger.Sales.Count);
        current.Tick(0);
        Assert.True(await next.Saves.Drain());
        Stored("First", [payment], [], []);
        var again = Visit(await Enter("Shared", 0, "First"), 300);
        again.Tick(0);
        var sale = Assert.Single(again.MerchantLedger.Sales);
        Assert.Equal((paid ? 100ul : 200ul, wisdom.Hash, 3u), (sale.When, sale.CurrencyHash, sale.Amount));
        Assert.Equal(listing.Note, sale.Item.Note);
        var command = new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr("/merchant").U8(0).ToArray();
        Assert.Equal([InstanceAsyncTradePoe2.SoldItems([sale], false), InstanceWaypointsPoe2.OpenUi(0x49)],
            again.Handle(command, 1));
        Assert.Equal(7, Assert.Single(again.SavedItems).Stack);
        Assert.Empty(again.SavedStash);
    }

    [Fact]
    public async Task Only_the_session_that_last_loaded_the_character_can_commit_a_waystone()
    {
        var earlier = await Enter("Shared", 0, "First");
        var stone = new SavedItem(1, 1, 0, 789, 1);
        earlier.Saves.Save([Coin, stone]);
        Assert.True(await earlier.Saves.Drain());
        var current = await Enter("Shared", 0, "First");

        Assert.False(earlier.Saves.CommitWaystone([Coin]));
        Assert.Contains("newer session", Assert.Single(earlier.Errors));
        Stored("First", [Coin, stone], [], []);
        Assert.True(current.Saves.CommitWaystone([Coin]));
        Stored("First", [Coin], [], []);
    }

    [Fact]
    public async Task A_character_entered_again_is_not_overwritten_by_its_earlier_session()
    {
        var before = await Enter("Shared", 0, "First");
        before.Saves.Save([Coin]);
        Assert.True(await before.Saves.Drain());

        var again = await Enter("Shared", 0, "First");
        again.Saves.Save([], [Coin with { InventoryId = Tab }]);
        Assert.True(await again.Saves.Drain());
        before.Saves.Save([Coin]);   // inventory only: with the stash's coin there would be two

        Assert.False(await before.Saves.Drain());
        Stored("First", [], [Coin with { InventoryId = Tab }], []);
    }

    // A connection can open with a ticket that was already used: Auth keeps tickets, so the ticket does not tell them apart.
    [Fact]
    public async Task Two_connections_on_one_ticket_are_two_sessions()
    {
        uint ticket = await Login("Shared", 0);
        var before = Load(ticket);
        var again = Load(ticket);
        again.Saves.Save([Gem], [Coin]);
        Assert.True(await again.Saves.Drain());
        before.Saves.Save([], []);

        Assert.False(await before.Saves.Drain());
        Stored("First", [Gem], [Coin], []);
    }

    [Fact]
    public async Task Both_characters_keep_their_own_inventory_and_the_stash_follows_the_last_one_to_load_it()
    {
        var first = await Enter("Shared", 0, "First");
        var second = await Enter("Shared", 1, "Second");
        first.Saves.Save([Gem]);
        second.Saves.Save([], [Coin]);
        Assert.True(await first.Saves.Drain());
        Assert.True(await second.Saves.Drain());

        first = await Enter("Shared", 0, "First");   // its next area
        Assert.Equal([Coin], first.Loaded.Stash!);
        first.Saves.Save([Gem, Coin], []);
        Assert.True(await first.Saves.Drain());
        second.Saves.Save([Coin], []);

        Assert.False(await second.Saves.Drain());
        Stored("First", [Gem, Coin], [], []);
        Stored("Second", [], [], []);
    }

    // Runs the check with Auth's directory on the localhost control channel the Gateway calls.
    async Task WithControl(Func<Task> check)
    {
        const string PortVariable = "Game_AUTH_CONTROL_PORT";
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string? before = Environment.GetEnvironmentVariable(PortVariable);
        Environment.SetEnvironmentVariable(PortVariable, $"{port}");
        try
        {
            _ = _directory.ServeControlAsync(listener);
            await check();
        }
        finally { Environment.SetEnvironmentVariable(PortVariable, before); }
    }

    // A property of the ticket as the Gateway's own ResolvePoe2Ticket has it.
    static async Task<T> Resolved<T>(uint ticket, string property)
    {
        var resolve = typeof(Poe2InventorySaves).Assembly.GetType("Program")!
            .GetMethod("ResolvePoe2Ticket", BindingFlags.NonPublic | BindingFlags.Static)!;
        var resolving = (Task)resolve.Invoke(null, ["test", ticket])!;
        await resolving;
        object loaded = resolving.GetType().GetProperty("Result")!.GetValue(resolving)!;
        return (T)loaded.GetType().GetProperty(property)!.GetValue(loaded)!;
    }

    // Over the localhost control channel: without the number every save of an entered character would be refused.
    [Fact]
    public async Task The_gateway_takes_the_sessions_number_from_the_ticket_it_resolves()
    {
        uint ticket = await Login("Shared", 0);
        await WithControl(async () =>
        {
            ulong session = await Resolved<ulong>(ticket, "Session");
            var errors = new List<string>();
            var saves = new Poe2InventorySaves(ticket,
                Poe2InventorySaves.InSession(session, (request, token) => InstanceControl.CallAsync(request, ct: token)), errors.Add);
            saves.Save([Gem], [Coin]);

            Assert.True(await saves.Drain(), string.Join(", ", errors));
            Assert.NotEqual(0ul, session);
            Stored("First", [Gem], [Coin], []);
        });
    }

    // The stocks the Gateway keeps while it runs are the character's own, not the next one's with its name.
    [Fact]
    public async Task The_gateway_gives_a_new_character_with_a_deleted_ones_name_its_own_vendor_stock()
    {
        await WithControl(async () =>
        {
            async Task<Poe2VendorStocks> Enter(string account) => await Resolved<Poe2VendorStocks>(await Login(account, 0), "VendorStocks");
            var old = await Enter("Other");
            Assert.Same(old, await Enter("Other"));
            Assert.NotSame(old, await Enter("Shared"));

            var gone = _accounts.FindCharacter("Stranger")!;
            Assert.True(_accounts.DeleteCharacter(gone.AccountId, gone.Id).Ok);
            Assert.True(_accounts.CreateCharacter(gone.AccountId, "Stranger", CharacterClass.Witch).Ok);

            var fresh = await Enter("Other");
            Assert.NotSame(old, fresh);
            Assert.Same(fresh, await Enter("Other"));
        });
    }

    // The Gateway's calls to Auth go to this directory over the control channel; `answer` can take one first.
    async Task ServeGateway(Func<Task> play, Func<ControlRequest, ControlResponse?>? answer = null)
    {
        const string PortVariable = "Game_AUTH_CONTROL_PORT";
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string? before = Environment.GetEnvironmentVariable(PortVariable);
        Environment.SetEnvironmentVariable(PortVariable, $"{((IPEndPoint)listener.LocalEndpoint).Port}");
        var serving = Task.Run(async () =>
        {
            while (true)
            {
                using var call = await listener.AcceptTcpClientAsync();
                using var reader = new StreamReader(call.GetStream());
                var request = JsonSerializer.Deserialize<ControlRequest>((await reader.ReadLineAsync())!, InstanceControl.Json)!;
                var reply = answer?.Invoke(request) ?? _directory.Handle(request);
                await call.GetStream().WriteAsync(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(reply, InstanceControl.Json) + "\n"));
            }
        });
        try { await play(); }
        finally { Environment.SetEnvironmentVariable(PortVariable, before); }
        Assert.False(serving.IsFaulted, serving.Exception?.ToString());
    }

    static async Task<object?> GatewayCall(string method, params object[] arguments)
    {
        var call = (Task)typeof(Poe2InventorySaves).Assembly.GetType("Program")!
            .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, arguments)!;
        await call.WaitAsync(TimeSpan.FromSeconds(30));
        return call.GetType().GetProperty("Result")?.GetValue(call);
    }

    static T Of<T>(object ticket, string property) => (T)ticket.GetType().GetProperty(property)!.GetValue(ticket)!;

    // The way through both servers: the vendors' stocks go by the character's id, every other memory by MemoryKey. The
    // unclaimed earnings are the account's: they outlive the character that sold.
    [Fact]
    public async Task The_gateways_memory_and_the_last_instance_follow_the_character_not_its_name()
    {
        const ushort clearfell = 0x9875;
        var owner = _accounts.FindCharacter("Stranger")!;
        async Task<(object Ticket, ulong Instance)> Play()
        {
            uint login = await Login("Other", 0);
            uint field = Ask(new() { Op = "transfer", Ticket = login, Area = clearfell }).Ticket;
            object ticket = (await GatewayCall("ResolvePoe2Ticket", "test", field))!;
            Ask(new() { Op = "leave", Ticket = field });
            return (ticket, Of<ulong>(ticket, "Instance"));
        }
        await ServeGateway(async () =>
        {
            var first = await Play();
            Assert.True(_accounts.SetItems("Stranger", [], merchant: new([new(123, 50)])).Ok);

            Assert.True(_accounts.RenameCharacter(owner.AccountId, "Stranger", "Renamed").Ok);
            var renamed = await Play();
            Assert.Equal((first.Instance, Of<string>(first.Ticket, "MemoryKey")), (renamed.Instance, Of<string>(renamed.Ticket, "MemoryKey")));
            Assert.Same(Of<Poe2VendorStocks>(first.Ticket, "VendorStocks"), Of<Poe2VendorStocks>(renamed.Ticket, "VendorStocks"));
            Assert.Equal(50u, Assert.Single(Of<SavedMerchant>(renamed.Ticket, "Merchant").Earnings!).Amount);

            Assert.True(_accounts.DeleteCharacter(owner.AccountId, owner.Id).Ok);
            Assert.True(_accounts.CreateCharacter(owner.AccountId, "Renamed", CharacterClass.Witch).Ok);
            var replacement = await Play();
            Assert.Equal("Renamed", Of<string>(replacement.Ticket, "Character"));
            Assert.NotEqual(renamed.Instance, replacement.Instance);
            Assert.NotEqual(Of<string>(renamed.Ticket, "MemoryKey"), Of<string>(replacement.Ticket, "MemoryKey"));
            Assert.NotSame(Of<Poe2VendorStocks>(renamed.Ticket, "VendorStocks"), Of<Poe2VendorStocks>(replacement.Ticket, "VendorStocks"));
            Assert.Equal(50u, Assert.Single(Of<SavedMerchant>(replacement.Ticket, "Merchant").Earnings!).Amount);
        });
    }

    [Fact]
    public async Task A_ticket_that_does_not_resolve_starts_no_session_and_saves_nothing()
    {
        Assert.True(_accounts.SetItems("First", [Coin], progress: new(500, 600)).Ok);
        Assert.True(_accounts.SetQuestFlags("First", ["Flag"]).Ok);
        Assert.True(_accounts.SetWaypoints("First", ["G1_1"]).Ok);
        Assert.True(_accounts.SetPassives("First", [7]).Ok);
        uint ticket = await Login("Shared", 0);
        string before = JsonSerializer.Serialize(_accounts.FindCharacter("First"));
        int refuse = 2;
        var asked = new System.Collections.Concurrent.ConcurrentQueue<string>();
        ControlResponse? Answer(ControlRequest request)
        {
            asked.Enqueue(request.Op);
            return request.Op == "resolve" && refuse-- > 0 ? new() { Ok = false, Error = "lost" } : null;
        }
        await ServeGateway(async () =>
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
            var peer = await listener.AcceptTcpClientAsync();
            var opening = new LoginWriter();
            opening.U16(Poe2Build.Opening(InstanceProtocol.TicketId));
            opening.U32(ticket);
            opening.U16(Poe2Build.Opening(InstanceProtocol.HelloId));
            await client.GetStream().WriteAsync((byte[])[.. opening.ToArray(), .. new byte[21]]);

            await GatewayCall("HandlePoe2Async", peer, InstanceKeyring.Random(), CancellationToken.None);

            Assert.Equal(0, await client.GetStream().ReadAsync(new byte[1]));   // closed, nothing sent
            Assert.Equal(["resolve", "resolve", "leave"], asked);
            Assert.Equal(before, JsonSerializer.Serialize(_accounts.FindCharacter("First")));

            // One lost answer does not turn the player away.
            refuse = 1;
            object resolved = (await GatewayCall("ResolvePoe2Ticket", "test", ticket))!;
            Assert.Equal(("First", 600u), (Of<string>(resolved, "Character"), Of<uint>(resolved, "Gold")));
        }, Answer);
    }

    // The Gateway's own code against an Auth on a free port that answers with `answer`; what that was asked.
    static async Task<List<string>> AgainstAuth(Func<ControlRequest, ControlResponse> answer, Func<Task> run)
    {
        const string PortVariable = "Game_AUTH_CONTROL_PORT";
        var asked = new List<string>();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string? before = Environment.GetEnvironmentVariable(PortVariable);
        Environment.SetEnvironmentVariable(PortVariable, $"{((IPEndPoint)listener.LocalEndpoint).Port}");
        var serving = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var tcp = await listener.AcceptTcpClientAsync();
                    using var reader = new StreamReader(tcp.GetStream(), leaveOpen: true);
                    var request = JsonSerializer.Deserialize<ControlRequest>((await reader.ReadLineAsync())!, InstanceControl.Json)!;
                    asked.Add(request.Op);
                    await tcp.GetStream().WriteAsync((byte[])[.. JsonSerializer.SerializeToUtf8Bytes(answer(request), InstanceControl.Json), (byte)'\n']);
                }
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { }   // stopped
        });
        try { await run(); }
        finally
        {
            Environment.SetEnvironmentVariable(PortVariable, before);
            listener.Stop();
            await serving;
        }
        return asked;
    }

    static MethodInfo Gateway(string method) =>
        typeof(Poe2InventorySaves).Assembly.GetType("Program")!.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!;

    static async Task<object?> Await(object? call)
    {
        await (Task)call!;
        return call.GetType().GetProperty("Result")?.GetValue(call);
    }

    [Fact]
    public async Task A_refused_area_change_is_told_and_sends_the_client_nowhere()
    {
        var sent = new List<byte[]>();
        Func<byte[], string?, Task> send = (message, _) => { sent.Add(message); return Task.CompletedTask; };
        object? moved = null;
        var asked = await AgainstAuth(_ => new() { Ok = false, Error = "no login connection" }, async () =>
            moved = await Await(Gateway("TransferPoe2").Invoke(null, ["test", 7u, (ushort)1, (ushort)2, false, InstanceKeyring.Random(), send, 0u, 0ul, null, null, null, null])));

        Assert.Equal(["transfer"], asked);
        Assert.Equal(false, moved);
        Assert.Empty(sent);
    }

    // A slow answer used to give the portal or the open map another instance, though the one left was still there.
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Another_instance_is_asked_for_only_when_Auth_says_the_one_left_is_gone(bool portal, bool gone)
    {
        var sent = new List<byte[]>();
        Func<byte[], string?, Task> send = (message, _) => { sent.Add(message); return Task.CompletedTask; };
        var requests = new List<ControlRequest>();
        object? moved = null;
        Poe2Endgame.OpenMap? map = null;
        if (!portal)
        {
            ServeMaps();
            var opened = Poe2Endgame.Activate("First", Poe2Endgame.StateOf("First")!.Runnable[0].Id, Poe2Waystones.Run(5, [])).Map!;
            map = Poe2Endgame.Entered("First", opened.Hash, opened.Seed, 20)!;
        }
        await AgainstAuth(r => { requests.Add(r); return new() { Ok = false, InstanceGone = gone && r.Instance != 0, Error = "no" }; }, async () =>
            moved = await Await(Gateway("TransferPoe2").Invoke(null, ["test", 7u, (ushort)1, (ushort)2, false, InstanceKeyring.Random(), send, 0u, portal ? 20ul : 0ul,
                portal ? new InstanceSessionPoe2.PortalTravel(20, (1, 2)) : null, map, map is null ? null : "First", null])));

        Assert.Equal(gone ? [20ul, 0ul] : new[] { 20ul }, requests.Select(r => r.Instance));
        if (gone && map is not null) Assert.Equal((true, map.Seed), (requests[1].New, requests[1].Seed));   // the same level again
        Assert.Equal((false, 0), (moved, sent.Count));
    }

    [Fact]
    public async Task Auth_says_when_the_instance_asked_for_is_gone()
    {
        uint ticket = await Login("Shared", 0);
        var gone = Ask(new() { Op = "transfer", Ticket = ticket, Area = 1, Instance = 999 });
        Assert.Equal((false, true), (gone.Ok, gone.InstanceGone));
        Assert.False(Ask(new() { Op = "transfer", Ticket = ticket ^ 1, Area = 1, Instance = 999 }).InstanceGone);
    }

    [Fact]
    public async Task Another_accounts_session_neither_stops_a_save_nor_shares_its_stashes()
    {
        var first = await Enter("Shared", 0, "First");
        var stranger = await Enter("Other", 0, "Stranger");
        first.Saves.Save([], [Coin], [Gem]);
        stranger.Saves.Save([Gem], [Gem], [Coin]);

        Assert.True(await first.Saves.Drain());
        Assert.True(await stranger.Saves.Drain());
        Stored("First", [], [Coin], [Gem]);
        Stored("Stranger", [Gem], [Gem], [Coin]);
    }

    // Everything a character or its account keeps is a whole list or balance, so an earlier session's would undo the later one's.
    [Fact]
    public async Task Nothing_an_earlier_session_saves_reaches_a_character_entered_again()
    {
        var before = await Enter("Shared", 0, "First");
        var again = await Enter("Shared", 0, "First");
        var refused = new List<string>();
        ControlRequest[] Every(uint n) =>
        [
            new() { Op = "set_progress", Experience = n, Gold = n }, new() { Op = "set_level", Level = (int)n },
            new() { Op = "set_gems", SkillGems = [new(n, 1, 0)] }, new() { Op = "set_passives", Values = [(int)n] },
            new() { Op = "set_quest_flags", Flags = [$"Flag{n}"] }, new() { Op = "set_waypoints", Flags = [$"Area{n}"] },
            new() { Op = "set_skill_slots", Values = [(int)n] }, new() { Op = "set_weapon_set", WeaponSet = n == 2 ? 1 : 0 },
            new() { Op = "set_shop", ShopPoints = n }, new() { Op = "set_stash_tabs", StashTabs = [new(1, $"{n}")] },
            new() { Op = "set_atlas", AtlasCharacterId = again.Loaded.CharacterId, Atlas = new(n, [(int)n]) },
        ];
        foreach (var request in Every(2)) again.Saves.Report(request, saved => Assert.True(saved.Ok, $"{request.Op}: {saved.Error}"));
        Assert.True(await again.Saves.Drain());
        foreach (var request in Every(3)) before.Saves.Report(request, saved => { if (!saved.Ok) refused.Add(request.Op); });
        Assert.True(await before.Saves.Drain());

        Assert.Equal(Every(3).Select(r => r.Op), refused);
        var kept = _accounts.FindCharacter("First")!;
        Assert.Equal((2u, 2u, 2, 1), (kept.Experience, kept.Gold, kept.Level, kept.WeaponSet));
        Assert.Equal([new SavedGem(2, 1, 0)], kept.SkillGems!);
        Assert.Equal((2, 2, "Flag2", "Area2"), (kept.Passives!.Single(), kept.SkillSlots!.Single(), kept.QuestFlags!.Single(), kept.Waypoints!.Single()));
        Assert.Equal((2u, 2), (kept.Poe2Atlas!.Seed, kept.Poe2Atlas.Completed.Single()));
        var account = _accounts.GetAccount(kept.AccountId)!;
        Assert.Equal((2u, "2"), (account.Poe2ShopPoints, account.Poe2StashTabs!.Single().Name));
    }

    [Fact]
    public async Task Another_character_of_the_account_keeps_saving_its_own_but_no_longer_the_accounts()
    {
        var first = await Enter("Shared", 0, "First");
        await Enter("Shared", 1, "Second");
        var answers = new List<bool>();
        first.Saves.Report(new() { Op = "set_progress", Experience = 5, Gold = 6 }, saved => answers.Add(saved.Ok));
        first.Saves.Report(new() { Op = "set_shop", ShopPoints = 7 }, saved => answers.Add(saved.Ok));
        Assert.True(await first.Saves.Drain());
        Assert.Equal([true, false], answers);
        Assert.Equal(6u, _accounts.FindCharacter("First")!.Gold);
    }

    // A burst of saves over the control port, where each has a connection and a task of its own.
    [Fact]
    public async Task The_last_of_a_burst_of_passive_lists_is_the_one_kept()
    {
        uint ticket = await Login("Shared", 0);
        var loaded = Load(ticket).Loaded;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = _directory.ServeControlAsync(listener);
        var saves = new Poe2InventorySaves(ticket,
            Poe2InventorySaves.InSession(loaded.Session, (request, token) => InstanceControl.CallAsync(request, port, token)), Assert.Fail);
        for (int burst = 0; burst < 20; burst++)
        {
            for (int n = 1; n <= 5; n++)
                saves.Report(new() { Op = "set_passives", Values = [.. Enumerable.Range(1, n)] }, saved => Assert.True(saved.Ok, saved.Error));
            Assert.True(await saves.Drain());
            Assert.Equal(5, _accounts.FindCharacter("First")!.Passives!.Count);
        }
    }

    // The starting weapon and flasks go to a character whose items were never saved: Auth has to tell that from an empty bag.
    [Fact]
    public async Task A_character_never_saved_is_told_from_one_that_carries_nothing()
    {
        var client = await Enter("Shared", 0, "First");
        Assert.Null(client.Loaded.Items);
        client.Saves.Save([], [Coin]);
        Assert.True(await client.Saves.Drain());
        Assert.Empty((await Enter("Shared", 0, "First")).Loaded.Items!);
    }

    // The Merchant's tabs are the account's, and what they earned with them: whoever enters next finds it.
    [Fact]
    public async Task The_merchants_earnings_are_the_accounts_and_an_earlier_session_cannot_take_them_out_again()
    {
        var first = await Enter("Shared", 0, "First");
        Assert.Null(first.Loaded.Merchant);
        first.Saves.Save([], [Coin]);
        first.Saves.MerchantWithNextItems(new([new(123, 50)], [new(1, 123, 50, Coin)]));
        first.Saves.Save([], []);   // the coin sold
        Assert.True(await first.Saves.Drain());

        var second = await Enter("Shared", 1, "Second");
        Assert.Empty(second.Loaded.Stash!);
        Assert.Equal([new SavedEarning(123, 50)], second.Loaded.Merchant!.Earnings);
        Assert.Equal(new SavedSale(1, 123, 50, Coin), Assert.Single(second.Loaded.Merchant.Sales!));
        Assert.Null((await Enter("Other", 0, "Stranger")).Loaded.Merchant);

        second.Saves.MerchantWithNextItems(new([], second.Loaded.Merchant.Sales));
        second.Saves.Save([Coin with { Stack = 50 }]);
        Assert.True(await second.Saves.Drain());
        first.Saves.MerchantWithNextItems(new([]));
        first.Saves.Save([Coin with { Stack = 50 }]);   // its inventory alone would pay the 50 twice

        Assert.False(await first.Saves.Drain());
        Stored("First", [], [], []);
        Stored("Second", [Coin with { Stack = 50 }], [], []);
        Assert.Empty((await Enter("Shared", 0, "First")).Loaded.Merchant!.Earnings!);
    }

    [Fact]
    public async Task A_cut_gem_and_its_uncut_gem_are_stored_in_one_write()
    {
        var client = await Enter("Shared", 0, "First");
        client.Saves.GemsWithNextItems([new(11, 1, 0)]);
        client.Saves.Save([Gem]);
        Assert.True(await client.Saves.Drain());
        Assert.Equal([new SavedGem(11, 1, 0)], _accounts.FindCharacter("First")!.SkillGems!);
        Stored("First", [Gem], [], []);
        client.Saves.Save([]);   // the next item change says nothing about gems
        Assert.True(await client.Saves.Drain());
        Assert.Equal([new SavedGem(11, 1, 0)], _accounts.FindCharacter("First")!.SkillGems!);
    }

    // An endgame of one map; the item stands for the waystone.
    static void ServeMaps()
    {
        Poe2Endgame.Reset();
        Poe2Areas.ServeEndgame([new("G_Endgame_Town", 6510, 65, [], Town: true, Act: 10), new("MapCrypt", 0x4444, 65, [], Act: 10)]);
        (Poe2Endgame.Rules, Poe2Endgame.Enabled) = (new("G_Endgame_Town", ["Grass"],
            [new("MapCrypt", new Dictionary<string, int> { ["Grass"] = 50 })], new Dictionary<string, IReadOnlyList<string>>()), true);
    }

    // As the Gateway does when the character's session begins.
    static Poe2Atlas.State Begin(Client client, string key = "First") =>
        Poe2Endgame.Load(key, client.Loaded.Atlas ?? new(0, []), "First")!;

    static Poe2Endgame.OpenMap OpenMap(Poe2InventorySaves saves, Poe2Atlas.State state, string key = "First")
    {
        var map = Poe2Endgame.Activate(key, state.Runnable[0].Id, Poe2Waystones.Run(5, []), waystone: Gem).Map!;
        saves.AtlasWithNextItems(Poe2Endgame.Save(key)!);
        saves.Save([]);
        return map;
    }

    [Fact]
    public async Task A_waystone_and_the_map_it_opened_are_stored_in_one_write()
    {
        ServeMaps();
        var client = await Enter("Shared", 0, "First");
        client.Saves.Save([Gem]);
        var map = OpenMap(client.Saves, Begin(client));
        Assert.True(await client.Saves.Drain());
        Stored("First", [], [], []);

        Poe2Endgame.Reset();   // the Gateway starts again
        var again = await Enter("Shared", 0, "First");
        Begin(again);
        Assert.Equal(map, Poe2Endgame.OpenOf("First"));

        again.Saves.Save([Coin]);   // an item change without the Atlas leaves it
        again.Saves.Report(new() { Op = "set_atlas", AtlasCharacterId = again.Loaded.CharacterId, Atlas = Poe2Endgame.Save("First")! with { Completed = [] } }, saved => Assert.True(saved.Ok, saved.Error));
        Assert.True(await again.Saves.Drain());
        Assert.Equal(map.Seed, _accounts.FindCharacter("First")!.Poe2Atlas!.Open!.Seed);
        Assert.Equal([0], _accounts.FindCharacter("First")!.Poe2Atlas!.Completed);   // and no write takes a completed node back
    }

    [Theory]
    [InlineData(false)]   // Auth never had the write: the waystone is there and no map is open
    [InlineData(true)]    // it had, only its answer was lost: the waystone is spent and the map is open
    public async Task A_failed_write_keeps_the_waystone_or_the_map_it_opened(bool stored)
    {
        ServeMaps();
        var client = await Enter("Shared", 0, "First");
        client.Saves.Save([Gem]);
        Assert.True(await client.Saves.Drain());
        var errors = new List<string>();
        var saves = new Poe2InventorySaves(client.Loaded.Ticket, Poe2InventorySaves.InSession(client.Loaded.Session, (request, _) =>
        {
            if (stored) Ask(request);
            throw new IOException();
        }), errors.Add);

        OpenMap(saves, Begin(client));
        Assert.False(await saves.Drain());
        Assert.Single(errors);

        var again = await Enter("Shared", 0, "First");
        Begin(again);
        Assert.Equal((stored, stored ? 0 : 1), (Poe2Endgame.OpenOf("First") is not null, again.Loaded.Items!.Count));
    }

    [Fact]
    public async Task The_atlas_comes_back_from_the_database_after_both_servers_restart()
    {
        ServeMaps();
        var first = await Enter("Shared", 0, "First");
        var state = Begin(first);
        int near = state.Runnable[^1].Id;
        Assert.NotNull(state.Complete(near));
        int next = state.Runnable[0].Id;
        Assert.NotNull(state.Complete(next));
        first.Saves.Report(new() { Op = "set_atlas", AtlasCharacterId = first.Loaded.CharacterId, Atlas = new(state.Seed, [near, next, 0, near]) }, saved => Assert.True(saved.Ok, saved.Error));
        Assert.True(await first.Saves.Drain());

        _db.Dispose();
        Start();
        Poe2Endgame.Reset();

        var again = await Enter("Shared", 0, "First");
        Assert.Equal(state.Seed, again.Loaded.Atlas!.Seed);
        Assert.Equal(new[] { 0, near, next }.Order(), again.Loaded.Atlas.Completed);
        var loaded = Begin(again);
        Assert.Equal(state.Completed.Order(), loaded.Completed.Order());
        Assert.Equal(state.Runnable.Select(n => n.Id).Order(), loaded.Runnable.Select(n => n.Id).Order());
        Assert.Null((await Enter("Shared", 1, "Second")).Loaded.Atlas);
    }

    [Theory]
    [InlineData(1, 0)]   // the second try is stored
    [InlineData(2, 1)]   // both fail: the session is told, and the character's next one sends it
    public async Task A_completed_node_is_saved_again_after_a_failure(int failures, int told)
    {
        ServeMaps();
        var client = await Enter("Shared", 0, "First");
        var owner = client.Loaded.CharacterId!.Value;
        string key = owner.ToString("N");
        var state = Begin(client, key);
        var map = OpenMap(client.Saves, state, key);
        Assert.True(await client.Saves.Drain());
        int lost = 0;
        var saves = new Poe2AtlasSaves(client.Loaded.Ticket, owner, "First", (request, _) =>
            failures-- > 0 ? throw new IOException() : Task.FromResult(Ask(request with { Session = client.Loaded.Session })), _ => lost++);
        Assert.Equal(key, saves.Key);

        Assert.NotNull(Poe2Endgame.Complete(key, map.Run));
        saves.Save(Poe2Endgame.Save(key)!);
        Assert.Equal(told == 0, await saves.Drain());

        Assert.Equal(told, lost);
        Assert.Equal(told == 0, _accounts.FindCharacter("First")!.Poe2Atlas!.Completed.Contains(map.Node));
        var again = await Enter("Shared", 0, "First");
        int sent = 0;
        var next = new Poe2AtlasSaves(again.Loaded.Ticket, owner, "First", (request, _) =>
        {
            sent++;
            return Task.FromResult(Ask(request with { Session = again.Loaded.Session }));
        }, _ => lost++);
        Assert.True(await next.Reconnect(again.Loaded.Atlas));
        Assert.Equal(told, sent);
        Assert.True(Begin(again, key).IsCompleted(map.Node));
        var kept = _accounts.FindCharacter("First")!.Poe2Atlas!;
        Assert.Equal((state.Seed, true, true, told), (kept.Seed, kept.Completed.Contains(map.Node), kept.Open!.Completed, lost));
    }

    // SAVE-10, SAVE-11: the later session by a login of its own or by the same ticket used twice.
    async Task<(Client Before, Client Again)> Twice(bool sameTicket)
    {
        uint ticket = await Login("Shared", 0);
        var before = Load(ticket);
        return (before, sameTicket ? Load(ticket) : await Enter("Shared", 0, "First"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_late_progress_save_does_not_undo_the_trade_of_the_session_after_it(bool sameTicket)
    {
        Assert.True(_accounts.SetItems("First", [Coin], progress: new(10, 100)).Ok);
        var (before, again) = await Twice(sameTicket);
        var hold = before.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        before.Saves.SaveProgress(11, 100);
        var late = before.Saves.Drain();
        again.Saves.SaveTrade([Gem], new(12, 60));
        Assert.True(await again.Saves.Drain());
        hold.SetResult();
        await late;
        var reloaded = (await Enter("Shared", 0, "First")).Loaded;
        Assert.Equal((12u, 60u, Gem), (reloaded.Experience, reloaded.Gold, Assert.Single(reloaded.Items!)));
        // The account's other character saves as before, and stops nothing here.
        var other = await Enter("Shared", 1, "Second");
        other.Saves.SaveProgress(5, 6);
        Assert.True(await other.Saves.Drain());
        Assert.Equal((6u, 60u), (_accounts.FindCharacter("Second")!.Gold, _accounts.FindCharacter("First")!.Gold));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Late_quest_waypoint_and_build_saves_do_not_undo_the_newer_ones(bool sameTicket)
    {
        static ControlRequest[] Five(int n) =>
        [
            new() { Op = "set_quest_flags", Flags = [$"Flag{n}"] }, new() { Op = "set_waypoints", Flags = [$"Area{n}"] },
            new() { Op = "set_passives", Values = [n] }, new() { Op = "set_gems", SkillGems = [new((uint)n, 1, 0)] },
            new() { Op = "set_skill_slots", Values = [n] },
        ];
        var (before, again) = await Twice(sameTicket);
        var refused = new List<string>();
        var hold = before.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        foreach (var request in Five(3)) before.Saves.Report(request, saved => { if (!saved.Ok) refused.Add(request.Op); });
        foreach (var request in Five(2)) again.Saves.Report(request, saved => Assert.True(saved.Ok, $"{request.Op}: {saved.Error}"));
        Assert.True(await again.Saves.Drain());
        hold.SetResult();
        await before.Saves.Drain();
        Assert.Equal(Five(3).Select(r => r.Op), refused);
        var kept = (await Enter("Shared", 0, "First")).Loaded;
        Assert.Equal(("Flag2", "Area2", 2, 2u, 2), (kept.QuestFlags!.Single(), kept.Waypoints!.Single(), kept.Passives!.Single(),
            kept.SkillGems!.Single().TypeHash, kept.SkillSlots!.Single()));
        var other = await Enter("Shared", 1, "Second");
        foreach (var request in Five(4)) other.Saves.Report(request, saved => Assert.True(saved.Ok, $"{request.Op}: {saved.Error}"));
        Assert.True(await other.Saves.Drain());
        Assert.Equal("Flag4", _accounts.FindCharacter("Second")!.QuestFlags!.Single());
    }

    // SKILL-14: an uncut gem of level 3 raises the linked gem, or is cut into a new one.
    [Theory]
    [InlineData(true, Answer.Saved)]
    [InlineData(true, Answer.Refused)]
    [InlineData(true, Answer.Lost)]
    [InlineData(false, Answer.Saved)]
    [InlineData(false, Answer.Refused)]
    [InlineData(false, Answer.Lost)]
    public async Task A_gem_is_raised_or_cut_with_its_uncut_gem_or_neither(bool upgrade, Answer answer)
    {
        var uncut = new Poe2Gems.Uncut("Metadata/Items/Gems/SkillGemUncut3", 9, "Uncut 3", 0x2300, 3, Poe2Gems.SkillKind);
        var types = new Dictionary<string, Poe2Items.ItemType>(ItemTypes) { [uncut.Id] = new(uncut.Id, uncut.Row, uncut.Name, uncut.Hash, 1, 1, 1, 9, ["Base", "Usable", "Stack"], 1) };
        SavedGem[] had = upgrade ? [new(Granted.Hash, 1, 0), new(Support.Hash, 1, 0, 0)] : [];
        Assert.True(_accounts.SetItems("First", [new(Bag, 0, 0, uncut.Hash, 1)], gems: had).Ok);
        var loaded = (await Enter("Shared", 0, "First")).Loaded;
        var client = new Client(loaded, request =>
        {
            if (answer == Answer.Refused) return Task.FromResult(new ControlResponse { Error = "refused" });
            var reply = Ask(request);
            return Task.FromResult(answer == Answer.Lost ? new() { Error = "no reply" } : reply);
        });
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), itemTypes: types,
            savedGems: loaded.SkillGems, gemTable: new([Granted, Support], [uncut]), items: loaded.Items, onItems: items => client.Saves.Save(items))
        { OnGemsWithItems = client.Saves.GemsWithNextItems };
        session.Handle(AreaGenerated, 0);
        uint material = session.MainInventory.Single().Id;
        string more = Poe2Build.Is100 ? new string('0', 28) : "";
        Assert.NotEmpty(session.Handle(Hex(upgrade ? $"006000{Bag:X8}{material:X8}{63:X8}{session.SkillSlots.Single(s => s.Item.TypeHash == Granted.Hash).Id:X8}FF"
            : $"005F00{Granted.Hash:X8}{Bag:X8}{material:X8}{more}"), 1));
        Assert.Equal(answer == Answer.Saved, await client.Saves.Drain());
        var kept = _accounts.FindCharacter("First")!;
        bool stored = answer != Answer.Refused;
        Assert.Equal(stored ? 0 : 1, kept.Items!.Count);
        string[] Links(IEnumerable<SavedGem>? gems) => [.. (gems ?? []).Select(g => $"{g.TypeHash} {g.Level} {g.Slot} {g.Socket}").Order()];
        SavedGem raised = new(Granted.Hash, 3, 0);
        Assert.Equal(Links(!stored ? had : upgrade ? [raised, had[1]] : [raised]), Links(kept.SkillGems));
    }
}
