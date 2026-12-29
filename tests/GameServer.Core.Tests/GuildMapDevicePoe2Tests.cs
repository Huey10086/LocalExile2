using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class GuildMapDevicePoe2Tests
{
    const string Offer = "GuildTheForgeMastersMapDevice";
    static readonly Poe2Microtransactions.Mtx Device =
        new("TheForgemastersMapDevice", 8479, 3311923916u, "The Forgemaster's Map Device");

    static byte[] Buy(string id = Offer, bool guild = true) =>
        new LoginWriter().U16(InstanceShopPoe2.PurchaseId).U8(0).WStr(id).WStr("").U32(180).U8((byte)(guild ? 1 : 0)).ToArray();

    static InstanceSessionPoe2 Session(Poe2Microtransactions table, SavedGuild guild, List<SavedGuild?> saved)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58)) { SendOwnedLists = true };
        session.SetUpShop(300, [Device.Hash], table, (_, _) => Assert.Fail("Guild purchase charged the personal account"));
        session.SetUpGuild(true, "Test", guild, [], saved.Add, null);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    [Fact]
    public void Guild_device_retains_the_personal_copy_and_is_only_charged_once()
    {
        var table = new Poe2Microtransactions([Device]);
        var saved = new List<SavedGuild?>();
        var session = Session(table, new SavedGuild("Exiles", "EXL", Points: 400), saved);
        var result = session.Handle(Buy(), 1);
        var owned = InstanceShopPoe2.Owned([Poe2Microtransactions.Record(Device)], InstanceMicrotransactions.StoreSecond);
        Assert.Equal(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.Success), result[^1]);
        Assert.Equal(InstanceShopPoe2.Balance(300, 220), result[^2]);
        Assert.Equal(owned, result[0]);
        var guild = Assert.Single(saved)!;
        Assert.Equal(220u, guild.Points);
        Assert.Equal([Device.Hash], guild.Microtransactions);
        var reloaded = Session(table, guild, saved);
        Assert.Equal(owned, Assert.Single(reloaded.Handle(Convert.FromHexString("02250008"), 1)));
        Assert.Equal(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.AlreadyOwned), reloaded.Handle(Buy(), 2)[^1]);
        Assert.Single(saved);
        Assert.Equal(300u, reloaded.ShopPoints);
        Assert.Equal(220u, reloaded.GuildPoints);
        Assert.Equal([Device.Hash], reloaded.OwnedMicrotransactions);
    }

    [Fact]
    public void The_alias_requires_both_the_exact_id_and_the_mapped_hash()
    {
        foreach (var wrong in new[] { Device with { Id = "Unrelated" }, Device with { Hash = Device.Hash + 1 } })
        {
            var saved = new List<SavedGuild?>();
            var session = Session(new([wrong]), new SavedGuild("Exiles", "EXL", Points: 300), saved);
            Assert.Equal(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist), session.Handle(Buy(), 1)[^1]);
            Assert.Equal(300u, session.GuildPoints);
            Assert.Empty(saved);
        }
        var table = new Poe2Microtransactions([Device]);
        Assert.Null(table.Find("GuildTheFORGEMASTERSMapDevice"));
        Assert.Null(table.Find("TheForgeMastersMapDevice"));
        Assert.Null(table.Find("Guild" + Offer));
        Assert.Same(Device, table.Find(Device.Id));
        var wrongHash = Device with { Hash = Device.Hash + 1 };
        var wrongId = Device with { Id = "Unrelated" };
        Assert.Null(new Poe2Microtransactions([wrongHash, Device]).Find(Offer));
        Assert.Null(new Poe2Microtransactions([wrongId, Device]).Find(Offer));
        var exact = Device with { Id = Offer, Hash = Device.Hash + 2 };
        Assert.Same(exact, new Poe2Microtransactions([Device, exact]).Find(Offer));
    }

    [Fact]
    public void Missing_points_and_wrong_store_preserve_ownership()
    {
        var saved = new List<SavedGuild?>();
        var session = Session(new([Device]), new SavedGuild("Exiles", "EXL", Points: 179), saved);
        Assert.Equal(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.NotEnoughPoints), session.Handle(Buy(), 1)[^1]);
        Assert.Equal(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist), session.Handle(Buy(guild: false), 2)[^1]);
        Assert.Equal(179u, session.GuildPoints);
        Assert.Empty(session.GuildMicrotransactions);
        Assert.Empty(saved);
    }
}
