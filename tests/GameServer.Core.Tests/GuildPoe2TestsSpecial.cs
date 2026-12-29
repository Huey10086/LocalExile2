using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public partial class GuildPoe2Tests
{
    static readonly Poe2Items.ItemType Stone = new("Map", 4, "Waystone", 24, 1, 1, 1, 100, ["Base", "Mods"]);
    static readonly Poe2StashLayouts Special = new(
        [new(3, "CurrencyStash", 53, 4), new(7, "QuadStash", 24, 24), new(5, "MapStash", 12, 8),
         new(24, "RelicStash", 12, 12), new(18, "GemStash", 250, 2)],
        [("GuildCurrencyTab", 3), ("GuildQuadTab", 7), ("GuildMapTab", 5), ("GuildGemTab", 18), ("RelicTab", 24)],
        new Dictionary<byte, IReadOnlyList<Poe2StashLayouts.Slot>> { [3] = [new(40, 0, "Wisdom", Wisdom.Id, 1, 1)] },
        new Dictionary<byte, IReadOnlySet<string>> { [18] = new HashSet<string> { "Gem" }, [24] = new HashSet<string> { "Relic" } },
        new Dictionary<string, int> { [Wisdom.Id] = 5000 }, [new(1, "One", null)], new Dictionary<string, int> { [Stone.Id] = 1 });

    static InstanceSessionPoe2 SpecialGuild(Saves saves, SavedGuild? guild = null, SavedItem[]? items = null,
        IEnumerable<SavedItem>? stash = null, Poe2StashLayouts? layouts = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58), walkSpeed: 10,
            itemTypes: new[] { Wisdom, Stone }.ToDictionary(t => t.Id), serverObjects: [GuildStash(220, 200)],
            items: items, stashLayouts: layouts ?? Special);
        session.SetUpShop(500, [], null, null);
        session.SetUpGuild(true, "Test", guild ?? new("Guild", "GDS", Points: 500), stash, saves.Guilds.Add,
            (i, s, g) => saves.Moves.Add((i, s, g)));
        session.Handle(AreaGenerated, 0);
        return session;
    }

    static IReadOnlyList<byte[]> OpenSpecial(InstanceSessionPoe2 session)
    {
        session.Handle(Click(session.ServerObjectId(0)), 0);
        return session.Tick(3);
    }

    static byte[] IntoGuild(ushort tab, uint id) =>
        new LoginWriter().U16(InstanceStashPoe2.QuickDepositId).U8(0).U16(tab).U32(id).U8(1).U16(0).RawU64(0).ToArray();
    static byte[] FromGuild(ushort tab, uint id, bool bulk = false) =>
        new LoginWriter().U16(InstanceStashPoe2.QuickWithdrawId).U8(0).U16(tab).U32(id).U8((byte)(bulk ? 0x81 : 1)).U16(0).ToArray();

    [Theory]
    [InlineData("GuildCurrencyTab", 3)]
    [InlineData("GuildQuadTab", 7)]
    [InlineData("GuildGemTab", 18)]
    [InlineData("GuildRelicTab", 24)]
    public void Special_guild_purchase_refreshes_the_open_grid_and_survives_reload(string id, byte type)
    {
        var saves = new Saves();
        var s = SpecialGuild(saves);
        OpenSpecial(s);
        var messages = s.Handle(Purchase(id, 40, true), 4);
        Assert.Equal(InstanceShopPoe2.Success, ResultOf(messages[^1]));
        Assert.Equal(new ushort[] { 0xdf, 0x14e, 0x14a, 0x141 }, messages.Select(Id));
        Assert.Equal(InstanceInventoriesPoe2.AddInventory(0x901, InstanceStashTabsPoe2.Slot(Special, type), 2), messages[0]);
        var guild = Assert.Single(saves.Guilds)!;
        Assert.Equal(460u, guild.Points);
        Assert.Equal(500u, s.ShopPoints);
        Assert.Equal(2, guild.Tabs);
        var reload = SpecialGuild(new(), System.Text.Json.JsonSerializer.Deserialize<SavedGuild>(
            System.Text.Json.JsonSerializer.Serialize(guild)));
        var opened = OpenSpecial(reload);
        Assert.Contains(opened, m => m.SequenceEqual(messages[0]));
        Assert.Contains(opened, m => m.SequenceEqual(messages[1]));
    }

    [Fact]
    public void A_guild_currency_stack_stays_in_its_slot_and_withdraws_in_normal_stacks()
    {
        var saves = new Saves();
        var s = SpecialGuild(saves, items: [new(Main, 0, 0, Wisdom.Hash, 40), new(Main, 1, 0, Wisdom.Hash, 21)]);
        s.Handle(Purchase("GuildCurrencyTab", 40, true), 0);
        OpenSpecial(s);
        foreach (var item in s.MainInventory.ToArray()) s.Handle(IntoGuild(1, item.Id), 4);
        Assert.Empty(s.MainInventory);
        var saved = Assert.Single(saves.Moves.Last().Guild);
        Assert.Equal((0x901u, 40, 61), (saved.InventoryId, (int)saved.X, saved.Stack));
        var restored = SpecialGuild(new(), saves.Guilds.Last(), stash: [saved]);
        OpenSpecial(restored);
        restored.Handle(FromGuild(1, Assert.Single(restored.GuildStashTab(1)).Id), 4);
        Assert.Equal(40, Assert.Single(restored.MainInventory).Item.StackSize);
        var left = Assert.Single(restored.GuildStashTab(1));
        Assert.Equal(21, left.Item.StackSize);
        restored.Handle(FromGuild(1, left.Id, true), 5);
        Assert.Empty(restored.SavedGuildStash);
        Assert.Equal(61, restored.MainInventory.Sum(i => i.Item.StackSize));
    }

    [Fact]
    public void A_guild_map_tab_has_separate_page_inventories_and_no_personal_storage()
    {
        var saves = new Saves();
        var s = SpecialGuild(saves, items: [new(Main, 0, 0, Stone.Hash, 1)]);
        s.Handle(Purchase("GuildMapTab", 50, true), 0);
        var messages = OpenSpecial(s);
        Assert.Equal(2 + Poe2StashLayouts.MapPages, messages.Count(m => Id(m) == InstanceInventoriesPoe2.AddInventoryId));
        s.Handle(IntoGuild(1, Assert.Single(s.MainInventory).Id), 4);
        var stored = Assert.Single(s.SavedGuildStash);
        Assert.True(stored.InventoryId >= 0x20000);
        Assert.Empty(s.SavedStash);
        var reloaded = SpecialGuild(new(), saves.Guilds.Single(), stash: [stored]);
        OpenSpecial(reloaded);
        reloaded.Handle(FromGuild(1, InstanceStashPoe2.SubStashFirstItemId(0)), 4);
        Assert.Equal(Stone.Hash, Assert.Single(reloaded.MainInventory).Item.TypeHash);
        Assert.Empty(reloaded.SavedGuildStash);
    }

    [Fact]
    public void Missing_guild_layout_retains_stack_and_prevents_an_invalid_replacement_grid()
    {
        var old = new SavedItem(0x901, 40, 0, Wisdom.Hash, 61);
        var guild = new SavedGuild("Guild", "GDS", Points: 500, Tabs: 2, TabTypes: [0, 3]);
        var s = SpecialGuild(new(), guild, stash: [old], layouts: Poe2StashLayouts.Empty);
        Assert.DoesNotContain(OpenSpecial(s), m => Id(m) == InstanceInventoriesPoe2.AddInventoryId);
        Assert.Equal(old, Assert.Single(s.SavedGuildStash));
        Assert.NotEqual(InstanceShopPoe2.Success, ResultOf(s.Handle(Purchase("GuildStashTab", 50, true), 4)[^1]));
        Assert.Equal(500u, s.GuildPoints);
        var restored = SpecialGuild(new(), s.Guild, stash: s.SavedGuildStash);
        Assert.Equal(61, Assert.Single(restored.GuildStashTab(1)).Item.StackSize);
    }

    [Fact]
    public void Failed_guild_tab_save_leaves_no_phantom_grid()
    {
        var s = SpecialGuild(new());
        s.SetUpGuild(true, "Test", s.Guild, [], _ => throw new IOException("save rejected"), null);
        Assert.NotEqual(InstanceShopPoe2.Success, ResultOf(s.Handle(Purchase("GuildQuadTab", 40, true), 0)[^1]));
        Assert.Equal(500u, s.GuildPoints);
        Assert.Single(OpenSpecial(s), m => Id(m) == InstanceInventoriesPoe2.AddInventoryId);
    }

    [Fact]
    public void Wrong_category_and_missing_guild_layout_never_accept_items_or_spend_points()
    {
        var saves = new Saves();
        var s = SpecialGuild(saves, items: [new(Main, 0, 0, Wisdom.Hash, 3)]);
        s.Handle(Purchase("GuildGemTab", 40, true), 0);
        OpenSpecial(s);
        var held = Assert.Single(s.MainInventory);
        s.Handle(IntoGuild(1, held.Id), 4);
        Assert.Single(s.MainInventory);
        s.Handle(GridPickUp(Main, held.Id), 5);
        Assert.Empty(s.Handle(GridPlace(0x901, 2, 2), 6));
        Assert.Empty(s.SavedGuildStash);
        Assert.Empty(saves.Moves);
        var disabled = SpecialGuild(new(), layouts: Poe2StashLayouts.Empty);
        disabled.SetUpShop(500, [], new([new("GuildCurrencyTab", 72, 39, "Placeholder")]), null);
        Assert.Equal(InstanceShopPoe2.DoesNotExist, ResultOf(Assert.Single(disabled.Handle(Purchase("GuildCurrencyTab", 40, true), 5))));
        Assert.Empty(disabled.GuildMicrotransactions);
        Assert.Equal(500u, disabled.GuildPoints);
    }

    [Fact]
    public void Displaced_guild_currency_returns_to_its_own_slot_or_normal_tab_and_logs_overflow()
    {
        var guild = new SavedGuild("Guild", "GDS", Points: 500, Tabs: 2, TabTypes: [0, 3]);
        var personal = new SavedItem(0x800, 0, 0, Wisdom.Hash, 5);
        // 61 Scrolls of Wisdom saved in another currency's cell (1, 0) instead of their own slot (40, 0).
        var displaced = new SavedItem(0x901, 1, 0, Wisdom.Hash, 61);
        var missingPage = new SavedItem(0x20199, 0, 0, Stone.Hash, 1);

        // 1) Own slot free: scrolls return once to slot (40, 0), missing page stays aside, personal stash unchanged.
        var s1 = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58), walkSpeed: 10,
            itemTypes: new[] { Wisdom, Stone }.ToDictionary(t => t.Id), serverObjects: [GuildStash(220, 200)],
            stash: [personal], stashLayouts: Special);
        var logs1 = new List<string>();
        s1.GuildLog = logs1.Add;
        s1.SetUpGuild(true, "Test", guild, [displaced, missingPage], null, null);
        s1.Handle(AreaGenerated, 0);

        var inOwnSlot = Assert.Single(s1.GuildStashTab(1));
        Assert.Equal((40, 0, 61), ((int)inOwnSlot.X, (int)inOwnSlot.Y, (int)inOwnSlot.Item.StackSize));
        Assert.Empty(s1.GuildStashTab(0));
        Assert.Contains(missingPage, s1.SavedGuildStash);
        Assert.Equal(personal, Assert.Single(s1.SavedStash));
        Assert.Empty(logs1);

        // Second load preserves the exact count and slot.
        var s1Reload = SpecialGuild(new(), guild, stash: s1.SavedGuildStash);
        Assert.Equal(61, Assert.Single(s1Reload.GuildStashTab(1)).Item.StackSize);
        Assert.Empty(s1Reload.GuildStashTab(0));

        // 2) Own slot full (5000): displaced 61 scrolls spill into the normal guild tab (40 + 21) and survive reload.
        var fullOwn = new SavedItem(0x901, 40, 0, Wisdom.Hash, 5000);
        var s2 = SpecialGuild(new(), guild, stash: [fullOwn, displaced]);
        Assert.Equal(5000, Assert.Single(s2.GuildStashTab(1)).Item.StackSize);
        Assert.Equal(61, s2.GuildStashTab(0).Sum(e => e.Item.StackSize));
        Assert.Equal(2, s2.GuildStashTab(0).Count);
        var s2Reload = SpecialGuild(new(), guild, stash: s2.SavedGuildStash);
        Assert.Equal(5000, Assert.Single(s2Reload.GuildStashTab(1)).Item.StackSize);
        Assert.Equal(61, s2Reload.GuildStashTab(0).Sum(e => e.Item.StackSize));

        // 3) Own slot full AND normal guild tab completely full: displaced stack stays in overflow and is logged.
        var fullNormal = Enumerable.Range(0, 12)
            .SelectMany(y => Enumerable.Range(0, 12).Select(x => new SavedItem(0x900, (byte)x, (byte)y, Stone.Hash, 1)))
            .ToArray();
        var s3 = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58), walkSpeed: 10,
            itemTypes: new[] { Wisdom, Stone }.ToDictionary(t => t.Id), serverObjects: [GuildStash(220, 200)],
            stashLayouts: Special);
        var logs3 = new List<string>();
        s3.GuildLog = logs3.Add;
        s3.SetUpGuild(true, "Test", guild, [fullOwn, .. fullNormal, displaced], null, null);
        s3.Handle(AreaGenerated, 0);

        Assert.Contains(logs3, line => line.Contains("Scroll of Wisdom") && line.Contains("x61"));
        Assert.Contains(s3.SavedGuildStash, i => i.TypeHash == Wisdom.Hash && i.Stack == 61);
        Assert.Equal(5061, s3.SavedGuildStash.Where(i => i.TypeHash == Wisdom.Hash).Sum(i => i.Stack));
    }
}
