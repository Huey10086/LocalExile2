using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using GameServer.Storage;
using Microsoft.Data.Sqlite;

namespace GameServer.Core.Tests;

/// <summary>Login and play through the real session handlers. Sessions run in memory. Saves are in memory or in a temporary database.</summary>
public class LocalSessionPoe2Tests
{
    static ushort Id(byte[] bytes) => BinaryPrimitives.ReadUInt16BigEndian(bytes);

    [Fact]
    public void Login_play_walk_and_move_an_item_then_rejoin_the_same_character()
    {
        var ids = Poe2WireIds.Client;
        var accounts = new AccountService(new JsonAccountStore());
        var scroll = new Poe2Items.ItemType("Metadata/Items/Currency/CurrencyIdentification", 2, "Scroll of Wisdom",
            1351093167, 1, 1, 1, 2083, ["Base", "Usable", "Stack"], 40);
        var items = new Dictionary<string, Poe2Items.ItemType> { [scroll.Id] = scroll };
        const string name = "Wanderer";

        // Exercise both login codecs and the real session handler, with a deterministic local assignment.
        InstanceSessionPoe2 Join(uint ticket, bool first)
        {
            var auth = new LoginServerSession(accounts)
            {
                SteamAccount = "localtest", SteamCharacter = name, Assign = _ => (0x3f70, ticket),
            };
            var up = new LoginMessageStream(LoginDirection.ClientToServer);
            var down = new LoginMessageStream(LoginDirection.ServerToClient);
            List<ILoginMessage> Exchange(ILoginMessage request, int sentId, params int[] replyIds)
            {
                var wire = LoginMessage.Encode(request);
                Assert.Equal(sentId, (int)Id(wire));
                var replies = auth.Handle(Assert.Single(up.Push(wire))).Select(m => LoginMessage.Encode(m)).ToArray();
                Assert.Equal(replyIds, replies.Select(m => (int)Id(m)));
                var messages = down.Push([.. replies.SelectMany(m => m)]);
                Assert.Equal(replyIds.Length, messages.Count);
                Assert.Empty(down.Undecoded);
                return messages;
            }

            var login = Exchange(new TokenLoginPoe2(0, new byte[32], new byte[32], 0, []), 5, 4, 0x1d);
            var result = Assert.IsType<LoginResultPoe2>(login[0]);
            Assert.Equal(LoginServerSession.ResultOk, result.Result);
            Assert.NotEmpty(Assert.IsType<LeagueListPoe2>(login[1]).Leagues);
            if (first) Assert.True(accounts.SetItems(name, [new SavedItem(1, 0, 0, scroll.Hash, 7)]).Ok);
            var list = Assert.IsType<CharacterListPoe2>(Assert.Single(Exchange(new U32Message(0x18, result.U32_10),
                0x1a, 0x17)));
            Assert.Equal(name, Assert.Single(list.Entries).Name);
            var play = new PlayPoe2(0, [new U32Pair(0, list.U32_70)]);
            var assignment = Assert.IsType<InstanceInfoPoe2>(Assert.Single(Exchange(play, 0x10, 0x16)));
            Assert.Equal(ticket, assignment.U32_38);
            Assert.Equal(0x3f70, assignment.AreaHash);
            Assert.Equal(name, auth.CharacterName);
            var character = accounts.FindCharacter(name)!;
            Assert.Equal(character.Id, auth.CharacterId);
            return new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30),
                walkSpeed: 10, itemTypes: items, items: character.Items,
                onItems: saved => Assert.True(accounts.SetItems(character.Name, saved).Ok)) { WaitForClient = true };
        }

        IReadOnlyList<byte[]> Send(InstanceSessionPoe2 session, string hex, double now)
        {
            var wire = Convert.FromHexString(hex);
            var message = Assert.Single(InstanceSessionPoe2.Split(wire, out int consumed, ids));
            Assert.Equal(wire.Length, consumed);
            return session.Handle(message, now);
        }

        void Enter(InstanceSessionPoe2 session)
        {
            var entry = Send(session, "00A6" + "003533F5D53A64F181", 0);
            Assert.True(session.InWorld);
            int[] expected = [0x29, 0xec, 0x71, 0x75, 0x3f, 0x2fc, 0xeb, 0x31b, 0x28, 0x319];
            Assert.Equal(expected, entry.Select(m => (int)Id(ids.ToWire(m))));
            const int width = InstanceInventoriesPoe2.AddInventoryLength;
            var grids = ids.ToWire(entry[1]);
            Assert.Equal((138 + 4) * width, grids.Length);
            for (int i = 0; i < grids.Length; i += width)
                Assert.Equal(expected[1], (int)BinaryPrimitives.ReadUInt16BigEndian(grids.AsSpan(i)));
            Assert.Equal(33, entry[^1][2]);
            Send(session, "023C00", 0.01);
            var frame = ids.ToWire(Assert.Single(new Poe2FrameClock(0).End(0.033)));
            Assert.Equal(0x318, (int)Id(frame));
            Assert.Equal(3, frame.Length);
        }

        var world = Join(123, true);
        Enter(world);
        string move = "006E";
        var start = Assert.Single(Send(world, move + "0080B400000000", 1));
        Assert.Equal(0x6f, (int)Id(ids.ToWire(start)));
        var stop = Assert.Single(Send(world, move + "000000000000", 2));
        Assert.Equal(InstanceMovementPoe2.DirectionMoveEcho(world.PlayerId, 0, 0, 210, 200), stop);

        var stack = Assert.Single(world.MainInventory);
        Assert.Equal(0, stack.X);
        Send(world, "002F" + $"0000000001{stack.Id:X8}000000", 3);
        Assert.NotNull(world.Held);
        Send(world, "0031" + "00000000010000000300000002000000", 4);
        Assert.Null(world.Held);
        var rejoined = Join(456, false);
        Enter(rejoined);
        Assert.Equal(new SavedItem(1, 3, 2, scroll.Hash, 7), Assert.Single(rejoined.SavedItems));
    }

    public enum Outcome { Saved, Rejected, LostBeforeCommit, ReplyLost }

    public static TheoryData<string, Outcome> Trades()
    {
        var all = new TheoryData<string, Outcome>();
        foreach (string trade in new[] { "buy", "sell", "sale window", "buy back" })
            foreach (var outcome in Enum.GetValues<Outcome>()) all.Add(trade, outcome);
        return all;
    }

    [Theory]
    [MemberData(nameof(Trades))]
    public async Task A_vendor_trade_survives_a_rejoin_whole_or_not_at_all(string trade, Outcome outcome)
    {
        using var market = await Market.Open();
        var session = market.Join();
        if (trade != "buy") session.Handle(Market.Buy(Market.FirstLine), 3);
        if (trade == "buy back") session.Handle(Market.CtrlClick(Assert.Single(session.MainInventory).Id), 4);
        if (trade == "sale window") session.Handle(Market.Offer(Assert.Single(session.MainInventory).Id), 4);
        var before = market.Saved();
        uint goldBefore = session.Gold;
        int itemsBefore = session.MainInventory.Count + session.SaleOffer.Count;

        market.Next = outcome;
        market.Sent.Clear();
        session.Handle(trade switch
        {
            "buy" => Market.Buy(Market.FirstLine),
            "sell" => Market.CtrlClick(Assert.Single(session.MainInventory).Id),
            "sale window" => Market.Accept,
            _ => Market.Buy(session.ShopItems.Max()),
        }, 5);

        // The trade happened in the session, and went out as one request.
        Assert.Equal(trade is "buy" or "buy back", session.Gold < goldBefore);
        Assert.Equal(trade is "buy" or "buy back" ? itemsBefore + 1 : itemsBefore - 1, session.MainInventory.Count + session.SaleOffer.Count);
        var request = Assert.Single(market.Sent);
        Assert.Equal(new SavedProgress(session.Experience, session.Gold), request.Progress);
        Assert.Null(request.Stash);
        var after = Market.State(session.Experience, session.Gold, session.SavedItems, market.Stash);
        Assert.NotEqual(before, after);

        var rejoined = market.Join();
        Assert.Equal(outcome is Outcome.Saved or Outcome.ReplyLost ? after : before, market.Saved());
        Assert.Equal(market.Saved(), Market.State(rejoined.Experience, rejoined.Gold, rejoined.SavedItems, market.Stash));
    }

    [Fact]
    public async Task A_retried_purchase_keeps_the_experience_and_stash_saved_since_the_failure()
    {
        using var market = await Market.Open();
        var session = market.Join();
        market.Next = Outcome.Rejected;
        session.Handle(Market.Buy(Market.FirstLine), 3);
        var bought = Assert.Single(session.MainInventory);

        // Another visit earns experience and puts scrolls in the stash before the purchase is tried again.
        var scrolls = new SavedItem(0x800, 1, 2, Market.Scroll.Hash, 5);
        Assert.True(market.Handle(new() { Op = "set_progress", Experience = 175, Gold = 100 }).Ok);
        Assert.True(market.Handle(new() { Op = "set_items", Items = [], Stash = [scrolls] }).Ok);

        var retried = market.Join();
        Assert.Empty(retried.MainInventory);
        Assert.Equal((175u, 100u), (retried.Experience, retried.Gold));
        retried.Handle(Market.Buy(Market.FirstLine), 3);

        var rejoined = market.Join();
        Assert.Equal((175u, session.Gold), (rejoined.Experience, rejoined.Gold));
        Assert.Equal(bought.Item.TypeHash, Assert.Single(rejoined.MainInventory).Item.TypeHash);
        Assert.Equal([scrolls], market.Stash);
    }

    /// <summary>A character with 100 gold before Renly, saving through Auth's control handler into a database of its own.</summary>
    sealed class Market : IDisposable
    {
        public const uint FirstLine = InstanceNpcsPoe2.FirstShopItemId;
        public static byte[] Buy(uint item) => Convert.FromHexString($"00A900{item:X8}000000010000000000");
        public static byte[] CtrlClick(uint item) => Convert.FromHexString($"00AD00{item:X8}00");
        public static byte[] Offer(uint item) => Convert.FromHexString($"00D30000000001{item:X8}0000FFFF3412");
        public static readonly byte[] Accept = Convert.FromHexString("00D70000000001");

        static readonly Poe2Items.ItemType Gold = new(Poe2Items.GoldCoin, 1943, "Gold", 0xaabbccdd, 1, 1, 1, 1, ["Base", "Stack"], MaxStack: 100000);
        static readonly Poe2Items.ItemType Club = new("Metadata/Items/Weapons/OneHandWeapons/OneHandMaces/FourOneHandMace1", 30, "Wooden Club",
            0x33333333, 2, 4, 1, 4, ["Base", "Mods"], Weapon: new(6, 10, 1450, 11, 500), ClassName: "One Hand Mace", Gold: 40);
        public static readonly Poe2Items.ItemType Scroll = new("Metadata/Items/Currency/CurrencyIdentification", 10, "Scroll of Wisdom", 0x11111111,
            1, 1, 1, 2, ["Base", "Usable", "Stack"], MaxStack: 40, Gold: 25);
        static readonly Dictionary<string, Poe2Items.ItemType> Types = new[] { Gold, Club, Scroll }.ToDictionary(t => t.Id);

        readonly string _folder = Path.Combine(Path.GetTempPath(), $"trade-{Guid.NewGuid():N}");
        readonly SaveDatabase _db;
        readonly InstanceDirectory _directory;
        uint _ticket;
        bool _closed;

        /// <summary>What becomes of the next save. The session is closed after any but Saved, as the Gateway does.</summary>
        public Outcome Next;
        public readonly List<ControlRequest> Sent = [];

        Market()
        {
            _db = new SaveDatabase(Path.Combine(_folder, "saves.db"));
            var accounts = new AccountService(new SqliteAccountStore(_db));
            _directory = new InstanceDirectory(new InstanceRegistry(), accounts);
            var account = accounts.Register("TradeAccount", "pw1234").Value!;
            Assert.True(accounts.CreateCharacter(account.Id, "Trader", CharacterClass.Warrior).Ok);
            Assert.True(accounts.SetProgress("Trader", 150, 100).Ok);
            Accounts = accounts;
        }

        AccountService Accounts { get; }

        public static async Task<Market> Open()
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
            using var peer = await listener.AcceptTcpClientAsync();
            var market = new Market();
            InstanceDirectory.LoginLink? link = null;
            var login = new LoginServerSession(market.Accounts) { Assign = s => market._directory.AssignStart(s, link!) };
            link = new(peer.GetStream(), login.Keyring.Ciphers(1), login, "test");
            login.Handle(new AccountLogin(2, "TradeAccount", new byte[32], AccountService.ClientPasswordDigest("pw1234"), new byte[32], false, false, 0x40, 0));
            market._ticket = Assert.IsType<InstanceInfoPoe2>(Assert.Single(login.Handle(new PlayPoe2(0, [new(0, 0)])))).U32_38;
            return market;
        }

        public ControlResponse Handle(ControlRequest request) =>
            _directory.Handle(request with { Ticket = _ticket, Session = _directory.GenerationForTicket(_ticket) });

        public IReadOnlyList<SavedItem> Stash => Handle(new() { Op = "resolve" }).Stash!;

        /// <summary>The character and its stash as the next login finds them.</summary>
        public string Saved()
        {
            var r = Handle(new() { Op = "resolve" });
            return State(r.Experience, r.Gold, r.Items ?? [], r.Stash!);
        }

        public static string State(uint experience, uint gold, IEnumerable<SavedItem> items, IEnumerable<SavedItem> stash) =>
            JsonSerializer.Serialize(new { experience, gold, items, stash });

        void Save(ControlRequest request)
        {
            if (_closed) return;
            Sent.Add(request);
            var outcome = Next;
            Next = Outcome.Saved;
            _closed = outcome != Outcome.Saved;
            if (outcome == Outcome.Rejected)
            {
                Sql("CREATE TRIGGER refuse BEFORE UPDATE ON account_characters BEGIN SELECT RAISE(ABORT, 'refused'); END");
                Assert.Throws<SqliteException>(() => Handle(request));
                Sql("DROP TRIGGER refuse");
            }
            else if (outcome == Outcome.LostBeforeCommit)
                Assert.Throws<IOException>(() => _db.Atomically(() =>
                {
                    Assert.True(Handle(request).Ok);
                    throw new IOException("stopped before the commit");
                }));
            else { var resp = Handle(request); Assert.True(resp.Ok, resp.Error ?? "not ok"); }
        }

        void Sql(string text)
        {
            using var connection = new SqliteConnection($"Data Source={_db.Path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = text;
            command.ExecuteNonQuery();
        }

        /// <summary>Enters the camp with what is saved and opens Renly's window.</summary>
        public InstanceSessionPoe2 Join()
        {
            _closed = false;
            var r = Handle(new() { Op = "resolve" });
            Assert.True(r.Ok);
            var renly = new ServerObjectPoe2("Metadata/NPC/Four_Act1/Renly", 210, 200,
                ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"], SharedStates: [1])
            {
                StateDefaults = [("visible", 1)], Talks = new Dictionary<int, NpcTalk> { [21] = new(21, "BuyItems") },
            };
            var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, Experience: r.Experience), walkSpeed: 10,
                itemTypes: Types, serverObjects: [renly], quests: Poe2Quests.Empty, area: Poe2Areas.ById("G1_town"), gold: r.Gold, items: r.Items,
                random: new Random(0), onItems: items => Save(new() { Op = "set_items", Items = [.. items] }),
                onProgress: (experience, gold) => Save(new() { Op = "set_progress", Experience = experience, Gold = gold }))
            {
                SaleWithShop = true,
                OnTrade = (items, progress) => Save(new() { Op = "set_items", Items = [.. items], Progress = progress }),
            };
            session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
            session.Handle(Convert.FromHexString("01A5002000C2660400FF0800001001000000D2000000C8"), 0);
            session.Handle(InstanceCombatPoe2Tests.Release, 0);
            session.Tick(1);
            session.Handle(Convert.FromHexString("00A10015"), 2);
            Assert.NotEmpty(session.ShopItems);
            return session;
        }

        public void Dispose()
        {
            _db.Dispose();
            Directory.Delete(_folder, recursive: true);
        }
    }
}
