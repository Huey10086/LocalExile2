using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class Poe2WireIdsTests
{
    private static readonly Poe2WireIds Shifted = Poe2WireIds.Parse("9b:1, 2f0:3");

    [Theory]
    [InlineData(0x0e, 0x13)]
    [InlineData(0x11, 0x16)]
    [InlineData(0x5a, 0x65)]
    [InlineData(0x0d, 0x12)]
    [InlineData(0x92, 0x9e)]
    [InlineData(0x95, 0xa1)]
    [InlineData(0xa3, 0xb0)]      // seen live
    [InlineData(InstanceNpcsPoe2.BuyId, 0xb6)]            // seen live 2026-12-20
    [InlineData(InstanceNpcsPoe2.ShopOtherId, 0xb7)]
    [InlineData(InstanceNpcsPoe2.BuyQuantityId, 0xb8)]
    [InlineData(0xac, 0xb9)]
    [InlineData(0xad, 0xba)]
    [InlineData(0xae, 0xbb)]
    [InlineData(InstanceStashPoe2.TabLoadedId, 0xf5)]    // reader case 0x1424d11de; 0xf6 is another message
    [InlineData(0x14a, 0x15c)]
    [InlineData(0x2db, 0x2fc)]
    [InlineData(0x2f4, 0x318)]
    [InlineData(0x2f7, 0x31b)]
    public void One_point_zero_ids_map_both_ways(ushort id, ushort wire)
    {
        Assert.Equal(wire, Poe2WireIds.Client100.ToWire(id));
        Assert.True(Poe2WireIds.Client100.TryFromWire(wire, out ushort decoded));
        Assert.Equal(id, decoded);
    }

    [Theory]
    [InlineData(0x5d, 0x68)]
    [InlineData(0x6a, 0x75)]
    [InlineData(0xa9, 0xb6)]
    [InlineData(0x2fa, 0x31e)]
    [InlineData(0x324, 0x352)]
    [InlineData(0x351, 0x381)]
    [InlineData(0x357, 0x387)]
    public void One_point_zero_one_maps_gamepad_and_late_messages_both_ways(ushort id, ushort wire)
    {
        Assert.Equal(wire, Poe2WireIds.Client101.ToWire(id));
        Assert.True(Poe2WireIds.Client101.TryFromWire(wire, out ushort decoded));
        Assert.Equal(id, decoded);
        Assert.False(Poe2WireIds.Client101.TryFromWire(0x331, out _));
    }

    // Both sides of each shift next to 0x10b, 0x230, 0x2bb and 0x340, paired by their layouts in the 1.0 client
    // (Agents/docs/poe2-client-messages.md, "The 1.0 boundaries").
    [Theory]
    [InlineData(InstanceBenchesPoe2.ThreeToOneMoveId, 0x118)]
    [InlineData(0x10b, 0x119)]    // CtrlClickDivinationTrade, still 14 higher
    [InlineData(0x113, 0x125)]    // the first one 18 higher
    [InlineData(0x114, 0x126)]
    [InlineData(0x200, 0x21b)]
    [InlineData(0x220, 0x23b)]
    [InlineData(0x24f, 0x26f)]
    [InlineData(0x258, 0x278)]
    [InlineData(0x30b, 0x331)]
    [InlineData(0x30f, 0x336)]
    [InlineData(0x317, 0x344)]
    [InlineData(0x358, 0x388)]
    [InlineData(0x36c, 0x39d)]
    [InlineData(0x36d, 0x39e)]
    [InlineData(InstanceShopPoe2.PurchaseId, 0x152)]
    [InlineData(InstanceShopPoe2.PickCosmeticId, 0x247)]
    [InlineData(0x230, 0x24b)]    // the cosmetics panel's messages, still 27 higher
    [InlineData(0x231, 0x24c)]
    [InlineData(InstanceMysteryBoxesPoe2.RecordAddedId, 0x254)]
    [InlineData(InstanceMysteryBoxesPoe2.RecordRemovedId, 0x255)]
    [InlineData(InstanceMysteryBoxesPoe2.OpenId, 0x256)]
    [InlineData(InstanceSessionPoe2.TutorialDoneId, 0x259)]
    [InlineData(0x23e, 0x25b)]
    [InlineData(0x240, 0x25d)]
    [InlineData(InstanceMysteryBoxesPoe2.RevealId, 0x25f)]
    [InlineData(0x247, 0x264)]
    [InlineData(0x248, 0x266)]
    [InlineData(0x24c, 0x26a)]
    [InlineData(0x25c, 0x27c)]
    [InlineData(0x273, 0x293)]
    [InlineData(0x2b8, 0x2d8)]
    [InlineData(InstanceGealPoe2.CallFunctionId, 0x2da)]
    [InlineData(0x2bb, 0x2dc)]    // case 0x1424ef325; 0x2db (0x1424ef2be) was added
    [InlineData(0x2bc, 0x2dd)]
    [InlineData(0x2c3, 0x2e4)]
    [InlineData(0x33d, 0x36a)]
    [InlineData(0x340, 0x36d)]    // the pair one function builds, still 45 higher
    [InlineData(0x341, 0x36e)]
    [InlineData(0x346, 0x373)]
    [InlineData(InstanceCheckpointsPoe2.ListRequestId, 0x380)]
    [InlineData(InstanceCheckpointsPoe2.ListId, 0x381)]
    [InlineData(InstanceCheckpointsPoe2.TravelId, 0x382)]
    [InlineData(InstanceProtocolPoe2.LeavingId, 0x384)]
    [InlineData(0x357, 0x386)]
    [InlineData(0x359, 0x389)]
    [InlineData(Poe2ClientMessages.ShopEventsId, 0x38f)]
    [InlineData(InstancePassivesPoe2.GenesisAllocateId, 0x391)]
    [InlineData(InstancePassivesPoe2.GenesisRefundId, 0x392)]
    [InlineData(InstancePassivesPoe2.RefundAllId, 0x44)]
    [InlineData(InstancePassivesPoe2.AtlasAllocateId, 0x4b)]
    [InlineData(InstancePassivesPoe2.AtlasRefundId, 0x4c)]
    [InlineData(InstancePassivesPoe2.AtlasRefundAllId, 0x4d)]
    [InlineData(0x36a, 0x39a)]
    [InlineData(InstanceBenchesPoe2.CloseUiId, 0x39f)]
    public void One_point_zero_boundaries_map_both_ways(ushort id, ushort wire) =>
        One_point_zero_ids_map_both_ways(id, wire);

    [Theory]
    [InlineData(0x25a)]           // u8 route, u8: added before 0x23e
    [InlineData(0x265)]           // u8 route, u16, u8: added before 0x248
    [InlineData(0x2db)]
    [InlineData(0x387)]
    [InlineData(0xf6)]
    public void Ids_one_point_zero_added_have_no_number_in_the_code(ushort wire) =>
        Assert.False(Poe2WireIds.Client100.TryFromWire(wire, out _));

    [Fact]
    public void No_two_ids_share_a_one_point_zero_wire_id()
    {
        var seen = new Dictionary<ushort, ushort>();
        for (ushort id = 1; id < 0x380; id++)
        {
            ushort wire = Poe2WireIds.Client100.ToWire(id);
            Assert.True(seen.TryAdd(wire, id), $"0x{id:x} and 0x{seen[wire]:x} are both 0x{wire:x}");
            Assert.True(Poe2WireIds.Client100.TryFromWire(wire, out ushort back) && back == id, $"0x{id:x}");
        }
    }

    [Fact]
    public void One_point_zero_tree_requests_shop_log_and_close_are_split_as_themselves()
    {
        // 1.0's log: two events, the second with one pair of strings; before it, two event bytes.
        byte[] shopLog = Convert.FromHexString(Poe2Build.Is100 ? "038F00" + "0002" + "100000" + "280001" + "000141" + "0000" : "038F0000021028");
        byte[] wire = [.. Convert.FromHexString("0391000F6066B9"), .. Convert.FromHexString("0392000F60"),
            .. shopLog, .. Convert.FromHexString("039F0047"), .. Convert.FromHexString("038000")];

        var messages = InstanceSessionPoe2.Split(wire, out int rest, Poe2WireIds.Client100);

        Assert.Equal(wire.Length, rest);
        Assert.Equal(5, messages.Count);
        // The allocate was once split as the shorter refund.
        Assert.Equal(new(InstancePassivesPoe2.OtherTree.Genesis, InstancePassivesPoe2.OtherTreeAction.Allocate, 0x0f60, 0x66b9),
            InstancePassivesPoe2.ReadOtherTree(messages[0]));
        Assert.Equal(new(InstancePassivesPoe2.OtherTree.Genesis, InstancePassivesPoe2.OtherTreeAction.Refund, 0x0f60),
            InstancePassivesPoe2.ReadOtherTree(messages[1]));
        Assert.Equal([0x03, 0x5f, .. shopLog[2..]], messages[2]);
        Assert.Equal((byte)0x47, InstanceBenchesPoe2.ReadCloseUi(messages[3]));
        Assert.Equal([0x03, 0x51, 0], messages[4]);
    }

    [Fact]
    public void One_point_zero_mystery_box_reveal_goes_out_under_the_clients_id()
    {
        byte[] reveal = InstanceMysteryBoxesPoe2.Reveal(0x52A1B144);

        byte[] wire = Poe2WireIds.Client100.ToWire(reveal);

        Assert.Equal([0x02, 0x5f], wire[..2]);
        Assert.Equal(reveal[2..], wire[2..]);
    }

    [Fact]
    public void The_live_one_point_zero_buy_is_read_with_its_cell()
    {
        // Live 2026-12-20: a click on shop item 0x10001, into the main inventory at (1, 0).
        byte[] live = Convert.FromHexString("00B600000100010000000101" + "00000000");

        var messages = InstanceSessionPoe2.Split([.. live, .. live], out int rest, Poe2WireIds.Client100);

        Assert.Equal((32, 2), (rest, messages.Count));
        Assert.Equal(new InstanceNpcsPoe2.Buy(0x10001, 1, 1, 0, 0, 0, 0), InstanceNpcsPoe2.ReadBuy(messages[0]));
        Assert.Null(InstanceNpcsPoe2.ReadBuyQuantity(messages[0]));
        Assert.Empty(InstanceSessionPoe2.Split(live[..15], out int shortRest, Poe2WireIds.Client100));
        Assert.Equal(0, shortRest);
    }

    [Fact]
    public void One_point_zero_ctrl_purchase_has_its_own_layout()
    {
        // Wire 0xb8 (writer 0x1421643f0): route, item 0x10001, inventory 1, tab 5, flags 0, count 300 (compact 0x812c), sequence 0x0201 (low byte first).
        byte[] wire = Convert.FromHexString("00B800" + "00010001" + "00000001" + "05" + "00" + "812C" + "0102");

        if (Poe2Build.Is100)
        {
            var message = Assert.Single(InstanceSessionPoe2.Split(wire, out int rest, Poe2WireIds.Client100));
            Assert.Equal(17, rest);
            Assert.Equal(new InstanceNpcsPoe2.BuyQuantity(0x10001, 1, 5, 0, 300, 0x0201), InstanceNpcsPoe2.ReadBuyQuantity(message));
            Assert.Null(InstanceNpcsPoe2.ReadBuy(message));
            Assert.Empty(InstanceSessionPoe2.Split(wire[..16], out _, Poe2WireIds.Client100));
        }
        // Not exactly it: a byte more, or a flag the writer has not. The first tab is 0.
        byte[] code = [0, 0xab, .. wire[2..]];
        Assert.NotNull(InstanceNpcsPoe2.ReadBuyQuantity(code));
        Assert.Null(InstanceNpcsPoe2.ReadBuyQuantity([.. code, 0]));
        code[12] = 4;
        Assert.Null(InstanceNpcsPoe2.ReadBuyQuantity(code));
        (code[11], code[12]) = (0, 0);
        Assert.Equal(new InstanceNpcsPoe2.BuyQuantity(0x10001, 1, 0, 0, 300, 0x0201), InstanceNpcsPoe2.ReadBuyQuantity(code));
    }

    [Theory]
    [InlineData(0x24, 0x24)]      // below the first inserted id
    [InlineData(0x9a, 0x9a)]
    [InlineData(0x9b, 0x9c)]
    [InlineData(0x2ef, 0x2f0)]
    [InlineData(0x2f0, 0x2f3)]
    [InlineData(0x2f7, 0x2fa)]
    public void An_id_moves_up_by_the_shift_of_its_range_and_comes_back(int id, int wire)
    {
        Assert.Equal((ushort)wire, Shifted.ToWire((ushort)id));
        Assert.True(Shifted.TryFromWire((ushort)wire, out ushort back));
        Assert.Equal((ushort)id, back);
    }

    [Theory]
    [InlineData(0x9b)]            // the id inserted before 0x9b
    [InlineData(0x2f1)]           // the two inserted before 0x2f0
    [InlineData(0x2f2)]
    public void An_id_the_update_added_has_no_number_in_the_code(int wire) =>
        Assert.False(Shifted.TryFromWire((ushort)wire, out _));

    [Theory]
    [InlineData(0x29, 0x29)]      // connect to instance
    [InlineData(0x2db, 0x2db)]    // gold
    [InlineData(0x2e8, 0x2e8)]    // the client still sends it under this id
    [InlineData(0x2f1, 0x2f4)]    // change area: the client took our frame end 0x2f4 for one
    [InlineData(0x2f4, 0x2f7)]    // frame end
    [InlineData(0x2f5, 0x2f8)]    // frame length
    [InlineData(0x2f7, 0x2fa)]    // create object
    [InlineData(0x324, 0x327)]    // weapon records
    [InlineData(0x355, 0x358)]    // the client's leaving
    [InlineData(0x357, 0x35a)]
    public void Client_055f_has_everything_from_the_world_group_up_three_ids_higher(int id, int wire)
    {
        Assert.Equal((ushort)wire, Poe2WireIds.Client055f.ToWire((ushort)id));
        Assert.True(Poe2WireIds.Client055f.TryFromWire((ushort)wire, out ushort back));
        Assert.Equal((ushort)id, back);
    }

    [Fact]
    public void Identity_changes_nothing()
    {
        Assert.Equal(0x2f7, Poe2WireIds.Identity.ToWire(0x2f7));
        Assert.True(Poe2WireIds.Identity.TryFromWire(0x2f7, out ushort id));
        Assert.Equal(0x2f7, id);
        Assert.Equal([0x02, 0xf7, 0x01], Poe2WireIds.Identity.ToWire([0x02, 0xf7, 0x01]));
    }

    [Fact]
    public void A_buffer_gets_its_id_rewritten_in_a_copy()
    {
        byte[] message = [0x02, 0xf7, 0x00, 0x9b];

        byte[] wire = Shifted.ToWire(message);

        Assert.Equal([0x02, 0xfa, 0x00, 0x9b], wire);
        Assert.Equal([0x02, 0xf7, 0x00, 0x9b], message);
    }

    [Fact]
    public void A_buffer_of_equal_messages_gets_every_id_rewritten()
    {
        byte[] three = [.. Enumerable.Repeat(InstanceInventoriesPoe2.AddInventory(1, InstanceInventoriesPoe2.PlayerDefaults[0]), 3).SelectMany(m => m)];
        Assert.Equal(3 * InstanceInventoriesPoe2.AddInventoryLength, three.Length);

        byte[] wire = Shifted.ToWire(three);

        ushort expected = Shifted.ToWire(InstanceInventoriesPoe2.AddInventoryId);
        for (int at = 0; at < wire.Length; at += InstanceInventoriesPoe2.AddInventoryLength)
            Assert.Equal(expected, (ushort)(wire[at] << 8 | wire[at + 1]));
    }

    // A Map tab's pages are 22 bytes, not 14: a fixed step rewrote bytes of their keys and missed most of their ids.
    [Fact]
    public void Of_inventories_with_and_without_a_sub_stash_key_only_the_ids_are_rewritten()
    {
        var slot = InstanceInventoriesPoe2.PlayerDefaults[0];
        byte[][] messages = [InstanceInventoriesPoe2.AddInventory(1, slot), InstanceInventoriesPoe2.AddInventory(2, slot),
            .. Enumerable.Range(0, 6).Select(page => InstanceInventoriesPoe2.AddInventory(0x10400u + (uint)page, slot, subStash: Poe2StashLayouts.MapKey(1, page))),
            InstanceInventoriesPoe2.AddInventory(3, slot)];

        foreach (var ids in new[] { Poe2WireIds.Client100, Poe2WireIds.Client055f })
        {
            byte[] id = [0, (byte)(ids == Poe2WireIds.Client100 ? 0xec : 0xdf)];
            Assert.Equal(messages.SelectMany(m => id.Concat(m[2..])), ids.ToWire([.. messages.SelectMany(m => m)]));
            foreach (var m in messages) Assert.Equal(id.Concat(m[2..]), ids.ToWire(m));   // each alone, as with a purchase
        }
        Assert.Equal(9, InstanceInventoriesPoe2.CountAddInventories([.. messages.SelectMany(m => m)]));
    }

    [Fact]
    public void Shifts_that_shrink_with_the_id_are_refused() =>
        Assert.Throws<ArgumentException>(() => Poe2WireIds.Parse("9b:2,2f0:1"));

    [Fact]
    public void Split_gives_back_the_codes_ids_for_a_shifted_client()
    {
        // C→S 0x1ff (pause request, 4 bytes) as a client three ids up sends it.
        var ids = Poe2WireIds.Parse("1f0:3");
        byte[] fromClient = [0x02, 0x02, 0x00, 0x01];

        var messages = InstanceSessionPoe2.Split(fromClient, out int rest, ids);

        Assert.Equal(4, rest);
        Assert.Equal([0x01, 0xff, 0x00, 0x01], Assert.Single(messages));
        Assert.Empty(InstanceSessionPoe2.Split(fromClient, out _));   // 0x202 means nothing in the code's numbering
    }
}
