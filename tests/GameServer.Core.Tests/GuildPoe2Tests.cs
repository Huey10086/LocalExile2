using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;
using GameServer.Storage;

namespace GameServer.Core.Tests;

/// <summary>Guilds (PORTING-POE2.md, wave 60; seen live on 1.0 for CLIENT-05): the guild messages' layouts,
/// creating, renaming and leaving, the guild stash on the camp's GuildStash object, guild points for the shop's guild
/// purchases, and the guild saved with the account through Auth.</summary>
public partial class GuildPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    const uint Main = 1, GuildTab0 = 0x900;
    static readonly Poe2Items.ItemType Wisdom = new("Metadata/Items/Currency/CurrencyIdentification", 2, "Scroll of Wisdom",
        1351093167, 1, 1, 1, 2083, ["Base", "Usable", "Stack"], 40);
    static readonly IReadOnlyDictionary<string, Poe2Items.ItemType> Types = new Dictionary<string, Poe2Items.ItemType> { [Wisdom.Id] = Wisdom };
    static readonly Poe2Microtransactions.Mtx Well = new("KaruiWellDecoration", 4000, 1619268934, "Karui Well Decoration");

    static ServerObjectPoe2 GuildStash(int x, int y) => new(ServerObjectPoe2.GuildStashPath, x, y,
        ["Positioned", "BaseEvents", "Animated", "MinimapIcon", "InteractionAction"]);

    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    static byte[] GridPickUp(uint inventory, uint item) => Convert.FromHexString("002A00" + inventory.ToString("X8") + item.ToString("X8") + "00" + "0000");

    static byte[] GridPlace(uint inventory, uint x, uint y) =>
        Convert.FromHexString("002C00" + inventory.ToString("X8") + x.ToString("X8") + y.ToString("X8") + "00" + "0000");

    static byte[] Str(ushort id, string text) => new LoginWriter().U16(id).U8(0).WStr(text).ToArray();

    static byte[] Chat(string text) => new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr(text).U8(0).ToArray();

    static byte[] Purchase(string item, uint price, bool guild) =>
        new LoginWriter().U16(InstanceShopPoe2.PurchaseId).U8(0).WStr(item).WStr("").U32(price).U8((byte)(guild ? 1 : 0)).ToArray();

    static ushort Id(byte[] m) => BinaryPrimitives.ReadUInt16BigEndian(m);

    sealed class Saves
    {
        public readonly List<SavedGuild?> Guilds = [];
        public readonly List<(IReadOnlyList<SavedItem> Items, IReadOnlyList<SavedItem>? Stash, IReadOnlyList<SavedItem> Guild)> Moves = [];
        public readonly List<IReadOnlyList<SavedItem>> Items = [];
    }

    static InstanceSessionPoe2 InWorld(Saves saves, SavedGuild? guild = null, bool enabled = true, IEnumerable<SavedItem>? items = null,
        IEnumerable<SavedItem>? guildStash = null, uint shopPoints = 0, params ServerObjectPoe2[] objects)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), walkSpeed: 10, itemTypes: Types,
            serverObjects: objects, items: items, onItems: saves.Items.Add);
        session.SetUpShop(shopPoints, [], new([Well]), null);
        session.SetUpGuild(enabled, "Probe", guild, guildStash, saves.Guilds.Add, (i, s, g) => saves.Moves.Add((i, s, g)));
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static string? ChatText(byte[] m)
    {
        if (Id(m) != InstanceShopPoe2.ChatLineId) return null;
        var r = new LoginReader(m);
        r.U16(); r.U8(); r.WStr();
        return r.WStr();
    }

    [Fact]
    public void The_joined_message_is_details_then_counted_members()
    {
        var bytes = InstanceGuildPoe2.Joined(new("Exiles", "EXL", "Hello", 7, 0), [new("Probe", 2)]);

        var r = new LoginReader(bytes);
        Assert.Equal(InstanceGuildPoe2.JoinedId, r.U16());
        Assert.Equal(0, r.U8());
        Assert.Equal("Exiles", r.WStr());
        Assert.Equal("EXL", r.WStr());
        Assert.Equal("Hello", r.WStr());
        Assert.Equal(7ul, r.RawU64());
        Assert.Equal(0, r.U16());
        Assert.Equal(1, r.U16());          // members
        Assert.Equal("Probe", r.WStr());
        Assert.Equal(0ul, r.RawU64());
        Assert.Equal(2, r.U8());           // type
        Assert.Equal(1, r.U8());
        Assert.False(r.Short);
        Assert.Equal(bytes.Length, r.Position);
        Assert.Equal("016900", Convert.ToHexString(InstanceGuildPoe2.Left()));
    }

    [Fact]
    public void The_string_messages_are_framed_by_their_text()
    {
        var create = Str(InstanceGuildPoe2.CreateId, "My Guild");
        byte[] wire = [.. create, .. Convert.FromHexString("01620000" + "03"), .. Str(InstanceGuildPoe2.RemoveMemberId, "Probe")];

        var split = InstanceSessionPoe2.Split(wire, out int rest);

        Assert.Equal(wire.Length, rest);
        Assert.Equal(3, split.Count);
        Assert.Equal(create, split[0]);
        Assert.Equal((true, (ushort)3), InstanceGuildPoe2.ReadInviteAnswer(split[1]));
        Assert.Equal((InstanceGuildPoe2.RemoveMemberId, "Probe"), InstanceGuildPoe2.ReadString(split[2]));
        // Cut off: waits for the rest.
        InstanceSessionPoe2.Split(create[..^1], out int cut);
        Assert.Equal(0, cut);
    }

    [Fact]
    public void Guilds_off_send_nothing_and_keep_the_guild_stash_closed()
    {
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL"), enabled: false, objects: [GuildStash(220, 200)]);

        Assert.DoesNotContain(session.EnterWorld(), m => Id(m) is InstanceGuildPoe2.JoinedId or InstanceGuildPoe2.PlayerInfoId);
        Assert.Empty(session.Handle(Str(InstanceGuildPoe2.CreateId, "Other"), 0));
        Assert.Empty(session.Handle(Click(session.ServerObjectId(0)), 0));   // not usable: no walk
        Assert.Equal(InstanceShopPoe2.NotEnoughPoints, ResultOf(Assert.Single(session.Handle(Purchase(InstanceGuildPoe2.GuildStashTabItem, 50, true), 0))));
        Assert.Empty(saves.Guilds);
    }

    static ushort ResultOf(byte[] m)
    {
        Assert.Equal(InstanceShopPoe2.PurchaseResultId, Id(m));
        return BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(3));
    }

    /// <summary>The 1.0 client reads its own account name from its entry in the area's player list. Without the entry it
    /// finds itself in no guild: the panel lists nobody and has no rename or status box.</summary>
    [Fact]
    public void The_player_info_message_names_the_account_and_the_character()
    {
        var bytes = InstanceGuildPoe2.PlayerInfo("Probe", "Wick", 12, 3);

        var r = new LoginReader(bytes);
        Assert.Equal(InstanceGuildPoe2.PlayerInfoId, r.U16());
        Assert.Equal(0, r.U8());
        Assert.Equal("Probe", r.WStr());
        Assert.Equal("", r.WStr());
        Assert.Equal(0ul, r.RawU64());
        Assert.Equal(InstanceGuildPoe2.PlayerOnline, r.U8());
        Assert.Equal("Wick", r.WStr());
        Assert.Equal((12, 3), (r.U8(), r.U8()));
        Assert.Equal((0, 0), (r.U16(), r.U16()));    // area, not known
        Assert.Equal(("", ""), (r.WStr(), r.WStr()));   // league, not known
        Assert.Equal((0, 0), (r.U8(), r.U8()));      // the last: no optional block
        Assert.False(r.Short);
        Assert.Equal(bytes.Length, r.Position);
    }

    [Fact]
    public void Entering_with_guilds_on_names_the_account_before_the_guild()
    {
        static List<ushort> Sent(SavedGuild? guild) => [.. InWorld(new Saves(), guild).EnterWorld().Select(Id)
            .Where(id => id is InstanceGuildPoe2.PlayerInfoId or InstanceGuildPoe2.JoinedId)];

        Assert.Equal([InstanceGuildPoe2.PlayerInfoId, InstanceGuildPoe2.JoinedId], Sent(new SavedGuild("Exiles", "EXL")));
        // Without a guild too: a guild made later needs the name.
        Assert.Equal([InstanceGuildPoe2.PlayerInfoId], Sent(null));

        var info = InWorld(new Saves()).EnterWorld().Single(m => Id(m) == InstanceGuildPoe2.PlayerInfoId);
        var r = new LoginReader(info);
        r.U16(); r.U8();
        Assert.Equal("Probe", r.WStr());   // the name the guild's one member has
    }

    /// <summary>The client's leader controls all ask for type 3 (build 27491293); with 2 the owner cannot rename.</summary>
    [Fact]
    public void The_leader_has_the_type_the_client_asks_for() => Assert.Equal(3, InstanceGuildPoe2.LeaderType);

    [Fact]
    public void Entering_with_a_guild_sends_it_last_with_the_player_as_leader()
    {
        var session = InWorld(new Saves(), new SavedGuild("Exiles", "EXL", "Welcome", CreatedUnix: 99));

        var sent = session.EnterWorld();

        Assert.Equal(InstanceGuildPoe2.Joined(new("Exiles", "EXL", "Welcome", 99), [new("Probe", InstanceGuildPoe2.LeaderType)]), sent[^1]);
    }

    [Fact]
    public void Creating_a_guild_answers_with_the_guild_and_saves_it()
    {
        var saves = new Saves();
        var session = InWorld(saves);
        Assert.DoesNotContain(session.EnterWorld(), m => Id(m) == InstanceGuildPoe2.JoinedId);

        var sent = session.Handle(Str(InstanceGuildPoe2.CreateId, "  Wraeclast   Wanderers "), 0);

        var guild = Assert.Single(saves.Guilds)!;
        Assert.Equal(("Wraeclast Wanderers", "WRAECL", 1), (guild.Name, guild.Tag, guild.Tabs));
        Assert.Equal(InstanceGuildPoe2.Joined(new(guild.Name, guild.Tag, "", (ulong)guild.CreatedUnix), [new("Probe", InstanceGuildPoe2.LeaderType)]), sent[0]);
        Assert.True(session.HasGuild);
        // A second create is refused with a chat line.
        var again = Assert.Single(session.Handle(Str(InstanceGuildPoe2.CreateId, "Other"), 0));
        Assert.Contains("already in", ChatText(again));
        Assert.Single(saves.Guilds);
    }

    [Fact]
    public void A_bad_name_is_refused()
    {
        var saves = new Saves();
        var session = InWorld(saves);

        Assert.NotNull(ChatText(Assert.Single(session.Handle(Str(InstanceGuildPoe2.CreateId, "<bad>"), 0))));
        Assert.NotNull(ChatText(Assert.Single(session.Handle(Str(InstanceGuildPoe2.CreateId, new string('a', 31)), 0))));
        Assert.Empty(saves.Guilds);
        Assert.False(session.HasGuild);
    }

    [Fact]
    public void Rename_status_and_tag_change_the_details()
    {
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL"));

        var renamed = Assert.Single(session.Handle(Str(InstanceGuildPoe2.RenameId, "Exiles Two"), 0));
        var status = Assert.Single(session.Handle(Str(InstanceGuildPoe2.SetStatusId, "Meet at the camp"), 0));
        var tagged = session.Handle(Chat("/myguild tag EX2"), 0);

        Assert.Equal(InstanceGuildPoe2.DetailsChanged(new("Exiles Two", "EXL", "", 1)), renamed);
        Assert.Equal(InstanceGuildPoe2.DetailsId, Id(status));
        Assert.Equal(InstanceGuildPoe2.DetailsChanged(new("Exiles Two", "EX2", "Meet at the camp", 1)), tagged[0]);
        Assert.Equal(new SavedGuild("Exiles Two", "EX2", "Meet at the camp"), saves.Guilds[^1]);
    }

    [Fact]
    public void Removing_the_own_account_leaves_and_disbands()
    {
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL"));

        var sent = session.Handle(Str(InstanceGuildPoe2.RemoveMemberId, "probe"), 0);

        Assert.Equal(InstanceGuildPoe2.Left(), sent[0]);
        Assert.Null(Assert.Single(saves.Guilds));
        Assert.False(session.HasGuild);
        // Another name is not a member: nothing changes.
        Assert.DoesNotContain(session.Handle(Str(InstanceGuildPoe2.RemoveMemberId, "Someone"), 0), m => Id(m) == InstanceGuildPoe2.LeftId);
    }

    [Fact]
    public void The_guild_stash_opens_on_its_tabs_in_manager_2()
    {
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL"), guildStash: [new(GuildTab0, 3, 4, Wisdom.Hash, 6)],
            objects: [GuildStash(220, 200)]);
        uint stash = session.ServerObjectId(0);

        Assert.Equal("01C8", Convert.ToHexString(Assert.Single(session.Handle(Click(stash), 0)), 0, 2));
        var opened = session.Tick(3);

        Assert.Equal(InstanceInventoriesPoe2.AddInventory(GuildTab0, InstanceStashPoe2.TabSlot, 2), opened[0]);
        Assert.Equal(InstanceInventoriesPoe2.InventoryChangeId, Id(opened[1]));
        Assert.Equal(2, opened[1][3]);                                   // manager 2
        Assert.Equal(GuildTab0, BinaryPrimitives.ReadUInt32BigEndian(opened[1].AsSpan(4)));
        Assert.Equal(InstanceStashPoe2.TabList(InstanceGuildPoe2.Tabs(1), 1), opened[2]);
        Assert.Equal(InstanceWaypointsPoe2.OpenUi(2, stash, InstanceStashPoe2.NoAffinity), opened[3]);
        // The tab list: kind 1, one loaded tab with the guild inventory.
        var r = new LoginReader(opened[2]);
        Assert.Equal(InstanceStashPoe2.TabListId, r.U16()); r.U8();
        Assert.Equal(1, r.U8());
        Assert.Equal(1, r.U16());
        Assert.Equal(GuildTab0, r.U32());
        // The second open: no inventories again.
        session.Handle(Click(stash), 4);
        Assert.Equal([InstanceStashPoe2.TabListId, InstanceWaypointsPoe2.OpenUiId], session.Tick(8).Select(Id));
    }

    [Fact]
    public void The_guild_stash_needs_a_guild()
    {
        var session = InWorld(new Saves(), objects: [GuildStash(220, 200)]);

        session.Handle(Click(session.ServerObjectId(0)), 0);

        Assert.NotNull(ChatText(Assert.Single(session.Tick(3))));
    }

    [Fact]
    public void An_item_moves_into_the_guild_stash_and_is_saved_with_the_inventory_in_one_call()
    {
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL"), items: [new(Main, 0, 0, Wisdom.Hash, 5)], objects: [GuildStash(220, 200)]);
        session.Handle(Click(session.ServerObjectId(0)), 0);
        session.Tick(3);

        session.Handle(GridPickUp(Main, session.MainInventory.Single().Id), 3);
        var placed = session.Handle(GridPlace(GuildTab0, 2, 2), 3);

        Assert.Equal(2, placed.Count);
        Assert.Equal(2, placed[0][3]);                                   // the guild tab's change: manager 2
        var (items, stash, guild) = Assert.Single(saves.Moves);
        Assert.Empty(items);
        Assert.Null(stash);
        Assert.Equal([new SavedItem(GuildTab0, 2, 2, Wisdom.Hash, 5)], guild);
        Assert.Equal(guild, session.SavedGuildStash);
        // And back: picked from the guild tab, the cursor and the guild stash in one call again.
        session.Handle(GridPickUp(GuildTab0, session.GuildStashTab(0).Single().Id), 3);
        Assert.Equal(2, saves.Moves.Count);
        Assert.Empty(saves.Moves[^1].Guild);
    }

    // Shards become their orb in a guild tab once the client has it, and the guild's stash is saved.
    [Fact]
    public void A_full_stack_of_shards_becomes_its_orb_in_an_opened_guild_tab()
    {
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL"), guildStash: [new(GuildTab0, 3, 1, Wisdom.Hash, 10)], objects: [GuildStash(220, 200)]);
        session.CraftingData = new(new Dictionary<string, int>(), [], []) { Shards = new Dictionary<string, (int, string)> { [Wisdom.Id] = (10, Wisdom.Id) } };
        session.Tick(0.1);
        Assert.Equal(10, session.GuildStashTab(0).Single().Item.StackSize);
        session.Handle(Click(session.ServerObjectId(0)), 0.2);
        session.Tick(3);
        session.Tick(3.1);
        Assert.Equal((1, 3, 1), (session.GuildStashTab(0).Single().Item.StackSize, session.GuildStashTab(0).Single().X, session.GuildStashTab(0).Single().Y));
        Assert.Equal([new SavedItem(GuildTab0, 3, 1, Wisdom.Hash, 1)], saves.Moves[^1].Guild);
    }

    [Fact]
    public void Ctrl_click_with_the_guild_stash_open_uses_the_guild_tabs()
    {
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL"), items: [new(Main, 0, 0, Wisdom.Hash, 5)], objects: [GuildStash(220, 200)]);
        session.Handle(Click(session.ServerObjectId(0)), 0);
        session.Tick(3);
        uint item = session.MainInventory.Single().Id;

        // 0x101: u8 route, u16 tab, u32 item, u8 kind 1, u16, u64.
        var moved = session.Handle(Convert.FromHexString("010100" + "0000" + item.ToString("X8") + "01" + "0000" + "0000000000000000"), 3);

        Assert.Equal(2, moved.Count);
        Assert.Single(session.GuildStashTab(0));
        Assert.Empty(session.MainInventory);
        Assert.Single(saves.Moves);
    }

    [Theory]
    [InlineData("GuildKaruiWellDecoration", false, true)]
    [InlineData("KaruiWellDecoration", true, true)]
    [InlineData("GuildMemberSlotBundle", true, true)]
    [InlineData("GuildKaruiWellDecoration", true, false)]
    public void Wrong_shop_or_missing_grants_explain_the_refusal_and_keep_both_balances(string id, bool guild, bool member)
    {
        var saved = new Saves();
        var session = InWorld(saved, member ? new SavedGuild("Exiles", "EXL", Points: 120) : null, shopPoints: 500);
        session.ExplainOfflineShopFailures = true;
        var reply = session.Handle(Purchase(id, 50, guild), 1);
        Assert.Equal(2, reply.Count);
        Assert.Equal(InstanceShopPoe2.ChatLineId, Id(reply[0]));
        Assert.Equal(member ? InstanceShopPoe2.DoesNotExist : InstanceShopPoe2.NotEnoughPoints, ResultOf(reply[^1]));
        Assert.Equal(500u, session.ShopPoints);
        Assert.Equal(member ? 120u : 0u, session.GuildPoints);
        Assert.Empty(session.GuildMicrotransactions);
        Assert.Empty(session.OwnedMicrotransactions);
        Assert.Empty(saved.Guilds);
    }

    [Fact]
    public void Guild_purchases_pay_with_guild_points()
    {
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL", Points: 120), shopPoints: 500, objects: [GuildStash(220, 200)]);

        var tab = session.Handle(Purchase(InstanceGuildPoe2.GuildStashTabItem, 50, true), 0);
        Assert.Equal(InstanceShopPoe2.Success, ResultOf(tab[^1]));
        Assert.Equal(InstanceShopPoe2.Balance(500, 70), tab[^2]);          // the tab's inventory and list, the balance, the result
        Assert.Equal((70u, 2), (saves.Guilds[^1]!.Points, saves.Guilds[^1]!.Tabs));

        // A guild cosmetic: the personal copy's MtxTypes row, kept in the guild's own list.
        var well = session.Handle(Purchase("GuildKaruiWellDecoration", 70, true), 0);
        Assert.Equal(InstanceShopPoe2.Success, ResultOf(well[^1]));
        Assert.Equal([Well.Hash], session.GuildMicrotransactions);
        Assert.Equal(0u, session.GuildPoints);
        Assert.Equal(500u, session.ShopPoints);                          // the account's points are not touched
        Assert.Empty(session.OwnedMicrotransactions);

        // Not enough guild points; an item that is neither a tab nor a cosmetic.
        Assert.Equal(InstanceShopPoe2.NotEnoughPoints, ResultOf(Assert.Single(session.Handle(Purchase(InstanceGuildPoe2.GuildStashTabItem, 50, true), 0))));
        session.Handle(Chat("/myguild points 1000"), 0);
        Assert.Equal(1000u, session.GuildPoints);
        Assert.Equal(InstanceShopPoe2.DoesNotExist, ResultOf(Assert.Single(session.Handle(Purchase("GuildMemberSlotBundle", 100, true), 0))));

        // Opened now, the stash has both tabs; a tab bought while it is open comes with its inventory and the list.
        session.Handle(Click(session.ServerObjectId(0)), 0);
        Assert.Equal(2, session.Tick(3).Count(m => Id(m) == InstanceInventoriesPoe2.AddInventoryId));
        var third = session.Handle(Purchase(InstanceGuildPoe2.GuildStashTabItem, 50, true), 3);
        Assert.Equal([InstanceInventoriesPoe2.AddInventoryId, InstanceStashPoe2.TabListId, InstanceShopPoe2.BalanceId, InstanceShopPoe2.PurchaseResultId],
            third.Select(Id));
        Assert.Equal(InstanceInventoriesPoe2.AddInventory(0x902, InstanceStashPoe2.TabSlot, 2), third[0]);
    }

    static readonly Poe2Microtransactions.Mtx Cache = new("VaalCacheStashSkin", 7701, 1562903633, "Vaal Cache Stash");
    static readonly Poe2Microtransactions.Mtx GuildCache = new("VaalCacheGuildStashSkin", 7702, 3524738902, "Vaal Cache Guild Stash");
    static readonly Poe2ShopBundles.Bundle CacheSet = new("GuildVaalCacheStashBundle", "Vaal Cache", 120, true,
        [new("Guild" + Cache.Id, 1, Cache.Hash), new("Guild" + GuildCache.Id, 1, GuildCache.Hash)]);

    static InstanceSessionPoe2 GuildShop(Saves saves, SavedGuild guild, Poe2ShopBundles.Bundle? offer = null)
    {
        var session = InWorld(saves, guild);
        session.SetUpShop(500, [Cache.Hash], new([Cache, GuildCache, Well]), (_, _) => Assert.Fail("No personal write for a guild purchase."));
        session.SetUpShopBundles(new([offer ?? CacheSet]));
        return session;
    }

    [Theory]
    [InlineData("GuildVaalCacheStashBundle", 120, 1562903633u, 3524738902u)]
    [InlineData("GuildShatteredMirrorStashBundle", 135, 206576451u, 2344565100u)]
    [InlineData("GuildAfflictedAltarStashBundle", 125, 1698175246u, 4067760212u)]
    public void Real_guild_stash_skins_buy_both_parts_in_one_save(string id, uint cost, uint first, uint second)
    {
        var cosmetics = PresetWorldPoe2.Table("mtx.json");
        var bundles = PresetWorldPoe2.Table("mtx-bundles.json");
        if (!File.Exists(cosmetics) || !File.Exists(bundles)) return;
        var saved = new Saves();
        var s = InWorld(saved, new SavedGuild("Exiles", "EXL", Points: 500));
        s.SetUpShop(800, [first], Poe2Microtransactions.Load(cosmetics), (_, _) => Assert.Fail("Wrong balance."));
        s.SetUpShopBundles(Poe2ShopBundles.Load(bundles));

        var answer = s.Handle(Purchase(id, cost, true), 1);
        Assert.Equal(InstanceShopPoe2.Success, ResultOf(answer[^1]));
        Assert.Equal(InstanceShopPoe2.Balance(800, 500 - cost), answer[^2]);
        Assert.Equal([first, second], s.GuildMicrotransactions);
        Assert.Equal([first], s.OwnedMicrotransactions);
        var guild = Assert.Single(saved.Guilds)!;
        Assert.Equal([first, second], guild.Microtransactions);
        Assert.Equal(500 - cost, guild.Points);
        Assert.Equal(1, guild.Tabs);
        Assert.Equal(InstanceShopPoe2.AlreadyOwned, ResultOf(s.Handle(Purchase(id, cost, true), 2)[^1]));
        Assert.Equal(InstanceShopPoe2.DoesNotExist, ResultOf(s.Handle(Purchase("GuildMemberSlotBundle", 100, true), 3)[^1]));
        Assert.Equal(guild.Points, s.GuildPoints);
        Assert.Single(saved.Guilds);
    }

    [Fact]
    public void A_partly_owned_guild_bundle_adds_only_missing_parts_and_cannot_be_billed_again_after_reload()
    {
        var saved = new Saves();
        var s = GuildShop(saved, new SavedGuild("Exiles", "EXL", Points: 300, Microtransactions: [Well.Hash, GuildCache.Hash]));
        Assert.Equal(InstanceShopPoe2.Success, ResultOf(s.Handle(Purchase(CacheSet.Id, 120, true), 1)[^1]));
        var guild = Assert.Single(saved.Guilds)!;
        Assert.Equal(180u, guild.Points);
        Assert.Equal([Cache.Hash, Well.Hash, GuildCache.Hash], guild.Microtransactions);
        var reloaded = GuildShop(saved, guild);
        Assert.Equal(InstanceShopPoe2.AlreadyOwned, ResultOf(reloaded.Handle(Purchase(CacheSet.Id, 120, true), 2)[^1]));
        Assert.Equal(InstanceShopPoe2.AlreadyOwned, ResultOf(reloaded.Handle(Purchase("Guild" + Cache.Id, 50, true), 3)[^1]));
        Assert.Single(saved.Guilds);
        Assert.Equal(180u, reloaded.GuildPoints);
        Assert.Equal(500u, reloaded.ShopPoints);
        Assert.Equal([Cache.Hash], reloaded.OwnedMicrotransactions);
    }

    [Fact]
    public void Guild_bundle_refusals_leave_both_wallets_and_all_ownership_untouched()
    {
        var first = CacheSet.Parts[0];
        var last = CacheSet.Parts[1];
        foreach (var invalid in new[]
        {
            CacheSet with { Guild = false },
            CacheSet with { Parts = [] },
            CacheSet with { Parts = [first, first] },
            CacheSet with { Parts = [first, last with { Hash = 0 }] },
            CacheSet with { Parts = [first, last with { Hash = Well.Hash }] },
            CacheSet with { Parts = [first, last with { Quantity = 2 }] },
            CacheSet with { Parts = [first, last with { Id = GuildCache.Id }] },
            CacheSet with { Parts = [first, last with { Id = "GuildNoSuchSkin" }] },
            CacheSet with { Parts = [first, new("GuildMemberSlot", 10, 0)] }
        })
            Refused(invalid, 300, 120, InstanceShopPoe2.DoesNotExist);
        Refused(CacheSet, 119, 120, InstanceShopPoe2.NotEnoughPoints);
        Refused(CacheSet, 300, 0, InstanceShopPoe2.DoesNotExist);
        Refused(CacheSet, 300, 121, InstanceShopPoe2.DoesNotExist);

        static void Refused(Poe2ShopBundles.Bundle offer, uint points, uint price, ushort code)
        {
            var saved = new Saves();
            var s = GuildShop(saved, new SavedGuild("Exiles", "EXL", Points: points, Microtransactions: [Well.Hash]), offer);
            var reply = s.Handle(Purchase(offer.Id, price, true), 1);
            Assert.Equal(code, ResultOf(Assert.Single(reply)));
            Assert.Equal(points, s.GuildPoints);
            Assert.Equal(500u, s.ShopPoints);
            Assert.Equal([Cache.Hash], s.OwnedMicrotransactions);
            Assert.Equal([Well.Hash], s.GuildMicrotransactions);
            Assert.Empty(saved.Guilds);
        }
    }

    [Fact]
    public void Guild_purchase_cannot_substitute_another_cosmetic_or_strip_the_guild_prefix_twice()
    {
        var saved = new Saves();
        var s = GuildShop(saved, new SavedGuild("Exiles", "EXL", Points: 300));
        Assert.Equal(InstanceShopPoe2.DoesNotExist, s.SpendGuildPoints("Guild" + Cache.Id, 50, Well.Hash));
        Assert.Equal(InstanceShopPoe2.DoesNotExist, s.SpendGuildPoints("GuildUnknown", 50, Cache.Hash));
        Assert.Equal(InstanceShopPoe2.DoesNotExist, s.SpendGuildPoints(Cache.Id, 50, Cache.Hash));
        Assert.Equal(InstanceShopPoe2.DoesNotExist, ResultOf(s.Handle(Purchase("GuildGuild" + Cache.Id, 50, true), 1)[^1]));
        Assert.Empty(saved.Guilds);
        Assert.Empty(s.GuildMicrotransactions);
        Assert.Equal(300u, s.GuildPoints);
    }

    [Theory]
    [InlineData("GuildStashTab", 50)]
    [InlineData("GuildVaalCacheStashBundle", 120)]
    public void A_failed_guild_save_callback_does_not_publish_a_purchase(string id, uint price)
    {
        var guild = new SavedGuild("Exiles", "EXL", Points: 300);
        var s = GuildShop(new Saves(), guild);
        s.SetUpGuild(true, "Probe", guild, [], _ => throw new IOException("Cannot queue save."), null);
        Assert.Equal(InstanceShopPoe2.DoesNotExist, ResultOf(Assert.Single(s.Handle(Purchase(id, price, true), 1))));
        Assert.Equal(guild, s.Guild);
        Assert.Empty(s.GuildMicrotransactions);
        Assert.Equal(300u, s.GuildPoints);
        var saves = new Saves();
        s.SetUpGuild(true, "Probe", s.Guild, [], saves.Guilds.Add, null);
        Assert.Equal(InstanceShopPoe2.Success, ResultOf(s.Handle(Purchase(id, price, true), 2)[^1]));
        Assert.Equal(300 - price, Assert.Single(saves.Guilds)!.Points);
    }

    [Fact]
    public void The_interface_spends_for_the_shop()
    {
        var saves = new Saves();
        IGuildPoints points = InWorld(saves, new SavedGuild("Exiles", "EXL", Points: 60));

        Assert.True(points.HasGuild);
        Assert.Equal(60u, points.GuildPoints);
        Assert.Equal(InstanceShopPoe2.NotEnoughPoints, points.SpendGuildPoints("GuildStashTab", 61, null));
        Assert.Equal(InstanceShopPoe2.Success, points.SpendGuildPoints("GuildStashTab", 60, null));
        Assert.Equal(0u, points.GuildPoints);
        Assert.Equal(2, saves.Guilds[^1]!.Tabs);
    }

    [Fact]
    public void Guild_stash_items_outside_the_tabs_are_kept()
    {
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL"), guildStash: [new(0x905, 1, 1, Wisdom.Hash, 2), new(GuildTab0, 0, 0, 12345, 1)]);

        // The item of tab 5, which the guild does not have, and the unknown type are kept aside, and saved again as they were.
        Assert.Empty(session.GuildStashTab(0));
        Assert.Contains(new SavedItem(0x905, 1, 1, Wisdom.Hash, 2), session.SavedGuildStash);
        Assert.Contains(new SavedItem(GuildTab0, 0, 0, 12345, 1), session.SavedGuildStash);
        Assert.Equal(2, session.SavedGuildStash.Count);
    }

    [Fact]
    public void A_guild_stash_stack_above_the_items_own_size_comes_back_in_stacks_of_it()
    {
        var saves = new Saves();
        var guild = new SavedGuild("Exiles", "EXL");
        var session = InWorld(saves, guild, items: [new(Main, 0, 0, Wisdom.Hash, 5)], guildStash: [new(GuildTab0, 0, 0, Wisdom.Hash, 300)], objects: [GuildStash(220, 200)]);
        Assert.Equal([20, 40, 40, 40, 40, 40, 40, 40], session.GuildStashTab(0).Select(e => (int)e.Item.StackSize).Order());

        session.Handle(Click(session.ServerObjectId(0)), 0);
        session.Tick(3);
        session.Handle(GridPickUp(Main, session.MainInventory.Single().Id), 3);
        session.Handle(GridPlace(GuildTab0, 2, 2), 3);
        Assert.Equal(305, saves.Moves[^1].Guild.Sum(i => i.Stack));

        // One free cell: the rest is kept, and no other item loses its cell to it.
        var full = InWorld(saves, guild, guildStash: [new(GuildTab0, 0, 0, Wisdom.Hash, 300), .. Enumerable.Range(1, 143).Select(i => new SavedItem(GuildTab0, (byte)(i % 12), (byte)(i / 12), Wisdom.Hash, 1))]);
        Assert.Equal(144, full.GuildStashTab(0).Count);
        Assert.Contains(full.SavedGuildStash, i => i.Stack == 260);
        Assert.Equal(443, full.SavedGuildStash.Sum(i => i.Stack));
    }

    [Fact]
    public void The_chat_command_parses()
    {
        Assert.Equal((InstanceGuildPoe2.CommandKind.Show, ""), InstanceGuildPoe2.ParseCommand("/myguild"));
        Assert.Equal((InstanceGuildPoe2.CommandKind.Create, "My Guild MG"), InstanceGuildPoe2.ParseCommand("/MyGuild create My Guild MG"));
        Assert.Equal((InstanceGuildPoe2.CommandKind.Points, "set 5"), InstanceGuildPoe2.ParseCommand("/myguild points set 5"));
        Assert.Null(InstanceGuildPoe2.ParseCommand("/myguilds"));
        Assert.Null(InstanceGuildPoe2.ParseCommand("/guild"));
        var saves = new Saves();
        var session = InWorld(saves);
        session.Handle(Chat("/myguild create My Guild MG"), 0);
        Assert.Equal(("My Guild", "MG"), (saves.Guilds[^1]!.Name, saves.Guilds[^1]!.Tag));
    }

    [Fact]
    public async Task The_guild_and_its_stash_are_saved_with_the_account()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"guild-auth-{Guid.NewGuid():N}");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
        using var peer = await listener.AcceptTcpClientAsync();
        var db = new SaveDatabase(Path.Combine(folder, "saves.db"));
        try
        {
            var accounts = new AccountService(new SqliteAccountStore(db));
            var account = accounts.Register("GuildAccount", "pw1234").Value!;
            accounts.CreateCharacter(account.Id, "GuildProbe", CharacterClass.Witch);
            accounts.CreateCharacter(account.Id, "GuildAlt", CharacterClass.Witch);
            var directory = new InstanceDirectory(new InstanceRegistry(), accounts);
            InstanceDirectory.LoginLink? link = null;
            var session = new LoginServerSession(accounts) { Assign = s => directory.AssignStart(s, link!) };
            link = new InstanceDirectory.LoginLink(peer.GetStream(), session.Keyring.Ciphers(1), session, "test", LoginDialect.Poe2V100);
            session.Handle(new AccountLogin(2, account.Name, new byte[32], AccountService.ClientPasswordDigest("pw1234"),
                new byte[32], false, false, 0x40, 0));
            var info = Assert.IsType<InstanceInfoPoe2>(Assert.Single(session.Handle(new PlayPoe2(0, [new(0, 0)]))));
            var guild = new SavedGuild("Exiles", "EXL", "Hi", 30, 2, 99, [Well.Hash], [0, 7]);

            var set = directory.Handle(new() { Op = "set_guild", Ticket = info.U32_38, Guild = guild });
            var moved = directory.Handle(new() { Op = "set_items", Ticket = info.U32_38, Items = [], GuildStash = [new(GuildTab0, 1, 2, Wisdom.Hash, 3)] });
            var resolved = directory.Handle(new() { Op = "resolve", Ticket = info.U32_38 });

            Assert.True(set.Ok);
            Assert.True(moved.Ok);
            Assert.Equal(guild.Name, resolved.Guild!.Name);
            Assert.Equal([Well.Hash], resolved.Guild.Microtransactions);
            Assert.Equal([new SavedItem(GuildTab0, 1, 2, Wisdom.Hash, 3)], resolved.GuildStash);
            Assert.Null(accounts.GetAccount(account.Id)!.Poe2Stash);       // the personal stash is not touched
            ulong order = 0;
            var cart = GuildShop(new Saves(), resolved.Guild);
            cart.SetUpGuild(true, account.Name, resolved.Guild, resolved.GuildStash, changed =>
                Assert.True(directory.Handle(new() { Op = "set_guild", Ticket = info.U32_38, Session = resolved.Session, Order = ++order, Guild = changed }).Ok), null);
            cart.Handle(Chat("/myguild points 100"), 1);
            Assert.Equal(InstanceShopPoe2.Success, ResultOf(cart.Handle(Purchase(CacheSet.Id, 120, true), 2)[^1]));
            var purchased = directory.Handle(new() { Op = "resolve", Ticket = info.U32_38 }).Guild!;
            Assert.Equal(10u, purchased.Points);
            Assert.Equal([Cache.Hash, Well.Hash, GuildCache.Hash], purchased.Microtransactions);
            Assert.Equal(2, purchased.Tabs);
            Assert.Equal(new byte[] { 0, 7 }, purchased.TabTypes);
            // The account's: the other character has it; leaving removes the guild but keeps its stash.
            Assert.True(accounts.SetGuild("GuildAlt", null).Ok);
            Assert.Null(accounts.GetAccount(account.Id)!.Poe2Guild);
            Assert.Single(accounts.GetAccount(account.Id)!.Poe2GuildStash!);
        }
        finally
        {
            db.Dispose();
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void After_the_guild_stash_a_transfer_goes_to_the_personal_tab_of_the_same_place()
    {
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL"), items: [new(Main, 0, 0, Wisdom.Hash, 5), new(Main, 1, 0, Wisdom.Hash, 7)],
            objects: [GuildStash(220, 200), new(ServerObjectPoe2.StashPath, 180, 200, ["Positioned", "BaseEvents", "Animated", "MinimapIcon", "InteractionAction"])]);
        byte[] Deposit(int stack, byte kind) => Convert.FromHexString("010100" + "0000" + session.MainInventory.Single(e => e.Item.StackSize == stack).Id.ToString("X8") + kind.ToString("X2") + "0000" + "0000000000000000");
        session.Handle(Click(session.ServerObjectId(0)), 0);
        session.Tick(3);
        session.Handle(Deposit(5, 1), 3);
        Assert.Equal((1, 0), (session.GuildStashTab(0).Count, session.SavedStash.Count));
        session.Handle(Click(session.ServerObjectId(1)), 4);
        for (double t = 4; t < 12; t += 0.1) session.Tick(t);
        session.Handle(Deposit(7, 0), 12);
        Assert.Equal((5, 7), ((int)Assert.Single(session.GuildStashTab(0)).Item.StackSize, Assert.Single(session.SavedStash).Stack));
        Assert.Empty(session.MainInventory);

        var next = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58), itemTypes: Types, stash: session.SavedStash);
        next.SetUpGuild(true, "Probe", new SavedGuild("Exiles", "EXL"), session.SavedGuildStash, null, null);
        next.Handle(AreaGenerated, 0);
        Assert.Equal([new SavedItem(0x800, 0, 0, Wisdom.Hash, 7)], next.SavedStash);
        Assert.Equal([new SavedItem(GuildTab0, 0, 0, Wisdom.Hash, 5)], next.SavedGuildStash);
    }

    [Fact]
    public void The_personal_and_the_guild_copy_of_a_product_are_paid_and_owned_apart()
    {
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL", Points: 120), shopPoints: 500, objects: [GuildStash(220, 200)]);
        (uint, uint, int, int) State() => (session.ShopPoints, session.GuildPoints, session.OwnedMicrotransactions.Count, session.GuildMicrotransactions.Count);

        Assert.Equal(InstanceShopPoe2.Success, ResultOf(session.Handle(Purchase("KaruiWellDecoration", 70, false), 0)[^1]));
        Assert.Equal((430u, 120u, 1, 0), State());
        Assert.Equal(InstanceShopPoe2.Success, ResultOf(session.Handle(Purchase("GuildKaruiWellDecoration", 70, true), 1)[^1]));
        Assert.Equal((430u, 50u, 1, 1), State());
        Assert.Equal((Well.Hash, Well.Hash), (session.OwnedMicrotransactions.Single(), session.GuildMicrotransactions.Single()));

        // 50 guild points left and 430 of the player's own: a guild tab for 60 is not paid out of those.
        int guilds = saves.Guilds.Count;
        Assert.Equal(InstanceShopPoe2.NotEnoughPoints, ResultOf(Assert.Single(session.Handle(Purchase(InstanceGuildPoe2.GuildStashTabItem, 60, true), 2))));
        Assert.Equal((430u, 50u, 1, 1), State());
        Assert.Equal((guilds, 50u, 1), (saves.Guilds.Count, saves.Guilds[^1]!.Points, saves.Guilds[^1]!.Tabs));
    }

    [Theory]
    [InlineData(144)]
    [InlineData(1)]
    public void An_item_of_a_guild_tab_that_is_away_is_back_in_it_when_the_tab_is(int visible)
    {
        // The guild's second tab is missing on one visit, on which the first is changed.
        var hidden = new SavedItem(GuildTab0 + 1, 3, 4, Wisdom.Hash, 21);
        var first = Enumerable.Range(0, visible).Select(n => new SavedItem(GuildTab0, (byte)(n % 12), (byte)(n / 12), Wisdom.Hash, 1)).ToList();
        var saves = new Saves();
        var session = InWorld(saves, new SavedGuild("Exiles", "EXL", Tabs: 1), items: [new(Main, 0, 0, Wisdom.Hash, 5)], guildStash: [.. first, hidden], objects: [GuildStash(220, 200)]);
        session.Handle(Click(session.ServerObjectId(0)), 0);
        session.Tick(3);
        session.Handle(GridPickUp(Main, session.MainInventory.Single().Id), 3);
        session.Handle(GridPlace(GuildTab0, 0, 0), 3);                       // onto the stack there: six now
        var next = InWorld(new(), new SavedGuild("Exiles", "EXL", Tabs: 2), guildStash: saves.Moves[^1].Guild);
        Assert.Equal(visible + 5 + 21, next.SavedGuildStash.Sum(s => s.Stack));
        Assert.Equal(6, next.GuildStashTab(0).Single(e => (e.X, e.Y) == (0, 0)).Item.StackSize);
        var back = Assert.Single(next.GuildStashTab(1));
        Assert.Equal((3, 4, 21), (back.X, back.Y, (int)back.Item.StackSize));
        Assert.Empty(next.SavedStash);
    }
}
