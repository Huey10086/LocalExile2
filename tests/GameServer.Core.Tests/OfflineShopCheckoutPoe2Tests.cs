using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class OfflineShopCheckoutPoe2Tests
{
    static readonly Poe2Microtransactions.Mtx Hat = new("Hat", 4, 105, "Hat");
    static readonly Poe2Microtransactions.Mtx Boots = new("Boots", 6, 107, "Boots");
    static readonly Poe2Microtransactions.Mtx Old = new("Old", 8, 109, "Old");
    static readonly Poe2Microtransactions Items = new([Hat, Boots, Old]);
    static readonly Poe2ShopBundles Packs = new([
        new("Set", "Full set", 200, false, [new("Hat", 1, 105), new("Boots", 1, 107)]),
        new("Legacy", "Legacy", 90, false, [new("Hat", 1, 105), new("Old", 1, 109)])]);

    static byte[] Buy(string id, uint cost) => new LoginWriter().U16(InstanceShopPoe2.PurchaseId)
        .U8(0).WStr(id).WStr("not for logs").U32(cost).U8(0).ToArray();
    static byte[] Equip(byte slot, uint record) => new LoginWriter().U16(InstanceShopPoe2.PickCosmeticId)
        .U8(0).U8(slot).U32(record).U8(0).ToArray();
    static byte[] Chat(string cmd) => new LoginWriter().U16(InstanceShopPoe2.ChatId).U8(0).WStr(cmd).U8(0).ToArray();
    static bool IsNotice(byte[] packet) => new LoginReader(packet).U16() == InstanceShopPoe2.ChatLineId;

    static InstanceSessionPoe2 Start(uint[]? owned = null, Action<uint, IReadOnlyList<uint>>? save = null)
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58))
        {
            ExplainOfflineShopFailures = true,
            CosmeticSlotRules = new([new(7, "Hat", 3, 4, false), new(8, "Boots", 5, 6, false)],
                [new(105, 50, 0, [4], []), new(107, 51, 0, [6], []), new(109, 56, 0, [4], [], Unsupported: true)])
        };
        session.SetUpShop(400, owned, Items, save);
        session.SetUpShopBundles(Packs);
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        return session;
    }

    [Fact]
    public void Discounted_pack_refunds_only_new_parts_only_once_and_only_after_unequipping()
    {
        var s = Start([105]);
        var sale = s.Handle(Buy("Set", 129), 1);
        Assert.Equal(InstanceShopPoe2.PurchaseResult(0), sale[^1]);
        Assert.Contains(sale, IsNotice);
        Assert.Equal(271u, s.ShopPoints);
        s.Handle(Equip(7, 5), 2);
        s.Handle(Equip(8, 7), 3);
        s.Handle(Chat("/shopback 1"), 4);
        Assert.Equal(271u, s.ShopPoints);
        s.Handle(Equip(8, 0), 5);
        s.Handle(Chat("/shopback 1"), 6);
        s.Handle(Chat("/shopback 1"), 7);
        Assert.Equal(400u, s.ShopPoints);
        Assert.Equal([105u], s.OwnedMicrotransactions);
        Assert.Equal(105u, Assert.Single(s.WornCosmetics).Hash);
    }

    [Fact]
    public void Failed_save_before_pack_or_return_is_retryable_without_double_charging()
    {
        bool reject = true;
        var s = Start(save: (_, _) => { if (reject) throw new IOException(); });
        var declined = s.Handle(Buy("Set", 150), 1);
        Assert.Equal(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist), declined[^1]);
        Assert.Empty(s.OwnedMicrotransactions);
        Assert.Equal(400u, s.ShopPoints);
        reject = false;
        s.Handle(Buy("Set", 150), 2);
        reject = true;
        s.Handle(Chat("/shopback 1"), 3);
        Assert.Equal(250u, s.ShopPoints);
        Assert.Equal(2, s.OwnedMicrotransactions.Count);
        reject = false;
        s.Handle(Chat("/shopback 1"), 4);
        Assert.Empty(s.OwnedMicrotransactions);
        Assert.Equal(400u, s.ShopPoints);
    }

    [Theory]
    [InlineData("Old")]
    [InlineData("Legacy")]
    public void Refuse_incompatible_outfits_even_with_rendering_off(string id)
    {
        var s = Start();
        var reply = s.Handle(Buy(id, 50), 1);
        Assert.Equal(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist), reply[^1]);
        Assert.Contains(reply, IsNotice);
        Assert.Empty(s.OwnedMicrotransactions);
        Assert.Equal(400u, s.ShopPoints);
    }

    [Fact]
    public void Invalid_slot_incompatible_model_and_failed_equip_save_retain_previous_selection()
    {
        var s = Start([105, 107, 109]);
        s.SetUpCosmetics([new(7, 105)], _ => throw new IOException());
        foreach (var pick in new[] { Equip(8, 5), Equip(7, 9), Equip(8, 7), Equip(7, 0), Equip(0, 7) })
        {
            var response = s.Handle(pick, 2);
            Assert.Contains(response, IsNotice);
            Assert.Equal(InstanceShopPoe2.WornId, new LoginReader(response[0]).U16());
            Assert.Equal(105u, Assert.Single(s.WornCosmetics).Hash);
        }
    }

    [Fact]
    public void Decoration_is_collectible_but_cannot_replace_worn_equipment()
    {
        var s = Start();
        s.SetUpShop(100, [105], new([Hat, new("IceWaypoint", 10, 110, "Ice Waypoint")]), null);
        s.Handle(Equip(7, 5), 1);
        var messages = s.Handle(Buy("IceWaypoint", 20), 2);
        Assert.Equal(2, messages.Count(IsNotice));
        Assert.Contains(s.Handle(Equip(7, 11), 3), IsNotice);
        Assert.Equal(105u, Assert.Single(s.WornCosmetics).Hash);
        s.Handle(Chat("/shopback 1"), 4);
        Assert.Equal(100u, s.ShopPoints);
        Assert.Equal([105u], s.OwnedMicrotransactions);
    }

    [Fact]
    public void Two_overlapping_purchases_cannot_remove_a_grant_twice()
    {
        var s = Start();
        s.Handle(Buy("Hat", 30), 1);
        s.Handle(Buy("Set", 100), 2);
        s.Handle(Chat("/shopback 1"), 3);
        Assert.Equal(270u, s.ShopPoints);
        s.Handle(Chat("/shopback 2"), 4);
        Assert.Equal(370u, s.ShopPoints);
        Assert.Equal([105u], s.OwnedMicrotransactions);
    }

    [Fact]
    public void Skill_specific_selection_does_not_replace_or_apply_stats_to_the_character()
    {
        var s = Start([105]);
        s.Handle(Equip(7, 5), 1);
        var selection = new LoginWriter().U16(0x7c).U8(0).U32(7).U32(5).U8(1).ToArray();
        Assert.True(IsNotice(Assert.Single(s.Handle(selection, 2))));
        Assert.Empty(s.Handle(selection[..^1], 3));
        Assert.Equal(105u, Assert.Single(s.WornCosmetics).Hash);
        Assert.Equal(400u, s.ShopPoints);
    }

    [Fact]
    public void Receipts_older_than_five_are_listed_without_refunding_anything()
    {
        var s = Start();
        var items = Enumerable.Range(1, 6).Select(i => new Poe2Microtransactions.Mtx($"Skin{i}", i, (uint)i, $"Skin{i}")).ToArray();
        s.SetUpShop(100, null, new(items), null);
        foreach (var m in items) s.Handle(Buy(m.Id, 10), m.Row);
        Assert.Equal(2, s.Handle(Chat("/shopback list 2"), 7).Count(IsNotice));
        Assert.Single(s.Handle(Chat("/shopback list 2147483647"), 8));
        Assert.Equal(40u, s.ShopPoints);
        s.Handle(Chat("/shopback 1"), 9);
        Assert.Equal(50u, s.ShopPoints);
        Assert.DoesNotContain(1u, s.OwnedMicrotransactions);
    }

    [Fact]
    public void Purchase_and_pick_record_only_the_catalogue_result_without_chat_or_extra_fields()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using (var recorder = new CombatMeasurementPoe2(dir.FullName, "test", "shop", new { }))
            {
                var s = Start();
                s.AttachMeasurement(recorder);
                s.Handle(Buy("Set", 100), 1);
                s.Handle(Equip(7, 5), 2);
                s.Handle(Equip(7, 0), 3);
                s.Handle(Chat("/shopback 1"), 4);
                s.Handle(Buy("private input", 1), 5);
            }
            string log = File.ReadAllText(Assert.Single(dir.GetFiles()).FullName);
            Assert.Contains("shop_purchase", log);
            Assert.Contains("shop_cosmetic", log);
            Assert.Contains("shop_return", log);
            Assert.DoesNotContain("not for logs", log);
            Assert.DoesNotContain("private input", log);
        }
        finally { dir.Delete(true); }
    }
}
