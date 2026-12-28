using System.Buffers.Binary;
using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Tests;

/// <summary>
/// The generated catalogue of the client's C→S messages (PORTING-POE2.md, wave 110; <see cref="Poe2ClientLayouts"/>,
/// <c>scripts/re/poe2/msg_catalogue.py</c>): its layouts parse, frame what they say, and agree with the session's own
/// framing wherever a handler frames an id itself.
/// </summary>
[Collection(SharedState.Name)]
public class ClientLayoutsPoe2Tests : SharedState
{
    static Poe2WireIds Ids => Poe2Build.Is100 ? Poe2WireIds.Client100 : Poe2WireIds.Client055f;

    static byte[] Message(ushort id, params byte[] body)
    {
        var m = new byte[2 + body.Length];
        BinaryPrimitives.WriteUInt16BigEndian(m, id);
        body.CopyTo(m, 2);
        return m;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_layout_parses_and_ids_are_unique(bool build100)
    {
        var all = build100 ? Poe2ClientLayouts.All100 : Poe2ClientLayouts.All;
        foreach (var m in all)
            if (m.Layout is not null) Poe2ClientLayouts.Validate(m.Layout);
        Assert.Equal(all.Count, all.Select(m => m.Id).Distinct().Count());
        Assert.Equal(all.Count, all.Select(m => m.WireId).Distinct().Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Code_ids_follow_the_wire_shift(bool build100)
    {
        var ids = build100 ? Poe2WireIds.Client100 : Poe2WireIds.Client055f;
        foreach (var m in build100 ? Poe2ClientLayouts.All100 : Poe2ClientLayouts.All)
        {
            if ((m.Id & Poe2ClientLayouts.InsertedFlag) != 0)
            {
                Assert.False(ids.TryFromWire(m.WireId, out _), $"{m.Name}: 0x{m.WireId:x} has a code id");
                continue;
            }
            Assert.Equal(m.WireId, ids.ToWire(m.Id));
        }
    }

    [Fact]
    public void The_client_has_more_than_three_hundred_messages()
    {
        // 317 classes found by their writers on build 26744644, and the heartbeat built outside the send helper.
        foreach (var all in new[] { Poe2ClientLayouts.All, Poe2ClientLayouts.All100 })
        {
            Assert.True(all.Count >= 300, $"{all.Count} messages");
            Assert.All(all.Where(m => m.Layout is null), m => Assert.Contains(m.Id, new ushort[] { 0x16, 0x1a5 }));
        }
    }

    [Fact]
    public void The_language_frames_counts_strings_and_conditions()
    {
        // 0x0f4 (wire = code): u8 route, u8, u16, n8(u8 u8): two pairs.
        Assert.Equal(2 + 1 + 1 + 2 + 1 + 4, Poe2ClientLayouts.Length(Message(0xf4, 0, 1, 0, 7, 2, 1, 2, 3, 4)));
        // Cut off in the pairs: not in yet.
        Assert.Equal(int.MaxValue, Poe2ClientLayouts.Length(Message(0xf4, 0, 1, 0, 7, 2, 1, 2)));
        // 0x09d: u8 route, wstr (u16 count + characters), u8, u8.
        Assert.Equal(2 + 1 + 2 + 2 + 2, Poe2ClientLayouts.Length(Message(0x9d, 0, 0, 2, (byte)'a', (byte)'b', 1, 0)));
        // A character past 0x7f: 0x80 and a u16.
        Assert.Equal(2 + 1 + 2 + 3 + 2, Poe2ClientLayouts.Length(Message(0x9d, 0, 0, 1, 0x80, 0xe9, 0x00, 1, 0)));
        // 0x035: kind 0 carries three u32, kind 1 two, any other none.
        Assert.Equal(2 + 2 + 12, Poe2ClientLayouts.Length(Message(0x35, [0, 0, .. new byte[12]])));
        Assert.Equal(2 + 2 + 8, Poe2ClientLayouts.Length(Message(0x35, [0, 1, .. new byte[12]])));
        Assert.Equal(2 + 2, Poe2ClientLayouts.Length(Message(0x35, [0, 2, .. new byte[12]])));
        // 0x178: the object only when flags bit 0 is clear.
        Assert.Equal(4, Poe2ClientLayouts.Length(Message(0x178, 0, 1)));
        Assert.Equal(8, Poe2ClientLayouts.Length(Message(0x178, 0, 2, 0, 0, 0, 0)));
        // 0x18d: a compact count of (u32, u32).
        Assert.Equal(2 + 1 + 1 + 16, Poe2ClientLayouts.Length(Message(0x18d, [0, 2, .. new byte[16]])));
        // 0x067: a u8 followed by another only when it is not 0.
        int plain = Poe2ClientLayouts.Length(Message(0x67, new byte[80]))!.Value;
        var withFirst = new byte[80];
        withFirst[1 + 4 + 1 + 5] = 3;
        Assert.Equal(plain + 1, Poe2ClientLayouts.Length(Message(0x67, withFirst)));
        Assert.Null(Poe2ClientLayouts.Length(Message(0x7fff, 0)));
    }

    [Fact]
    public void The_split_frames_every_catalogued_id_as_the_catalogue_does()
    {
        // A zero body: counts 0, strings empty, kinds 0. The session's own handlers must agree with the writers' layouts.
        var disagree = new List<string>();
        foreach (var m in Poe2ClientLayouts.Current)
        {
            if (m.Layout is null) continue;
            var body = Message(m.Id, new byte[96]);
            int length = Poe2ClientLayouts.Length(body)!.Value;
            var wire = Ids;
            var data = new byte[length * 2];
            body.AsSpan(0, length).CopyTo(data);
            body.AsSpan(0, length).CopyTo(data.AsSpan(length));
            // The split takes wire ids: put the client's id in.
            BinaryPrimitives.WriteUInt16BigEndian(data, m.WireId);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(length), m.WireId);
            var messages = InstanceSessionPoe2.Split(data, out int rest, wire);
            if (messages.Count != 2 || rest != data.Length || messages[0].Length != length)
                disagree.Add($"{m.Name} wire 0x{m.WireId:x}: catalogue {length} B, split {string.Join(",", messages.Select(x => x.Length))} (rest {rest})");
        }
        Assert.True(disagree.Count == 0, "The split and the client's writers disagree:\n" + string.Join("\n", disagree));
    }

    [Fact]
    public void An_id_the_update_inserted_is_framed_and_named()
    {
        if (Poe2Build.Is100) return;     // the next test
        // Wire 0x2f1 has no code id (0.5.5f put three ids below 0x2f1's old place); the client sends it (u8 route, u32).
        Assert.True(InstanceSessionPoe2.TryCodeId(Poe2WireIds.Client055f, 0x2f1, out ushort id));
        Assert.Equal(Poe2ClientLayouts.InsertedFlag | 0x2f1, id);
        var messages = InstanceSessionPoe2.Split([0x02, 0xf1, 0, 0, 0, 0, 1, 0x01, 0xac, 0], out int rest, Poe2WireIds.Client055f);
        Assert.Equal(2, messages.Count);
        Assert.Equal(10, rest);
        Assert.Equal(0x1ac, BinaryPrimitives.ReadUInt16BigEndian(messages[1]));
    }

    [Fact]
    public void The_1_0_client_is_framed_by_its_own_catalogue_only()
    {
        var ids = Poe2WireIds.Client100;
        // Wire 0x2f1 is code id 0x2d0 there, not the message 0.5.5f inserted at that number.
        Assert.True(InstanceSessionPoe2.TryCodeId(ids, 0x2f1, out ushort id));
        Assert.Equal(0x2d0, id);
        for (int wire = 0; wire <= 0x3ff; wire++)
            if (InstanceSessionPoe2.TryCodeId(ids, (ushort)wire, out ushort code) && (code & Poe2ClientLayouts.InsertedFlag) != 0)
                Assert.Contains(Poe2ClientLayouts.All100, m => m.Id == code && m.WireId == wire);
        // One 1.0 inserted: wire 0x25a, u8 route, u8.
        Assert.Equal(Poe2Build.Is100, InstanceSessionPoe2.TryCodeId(ids, 0x25a, out _));
        // An id whose place is not known (0x34a-0x350) stops the split instead of being read as a guess.
        Assert.False(InstanceSessionPoe2.TryCodeId(ids, ids.ToWire(0x34c), out _));
        Assert.Empty(InstanceSessionPoe2.Split([0x03, 0x79, .. new byte[40]], out int rest, ids));
        Assert.Equal(0, rest);
    }

    [Fact]
    public void The_messages_1_0_made_longer_are_framed_whole()
    {
        if (!Poe2Build.Is100) return;
        byte[] cut = [0x00, 0x6a, .. new byte[27]], other = [0x02, 0x64, .. new byte[7]], end = [0x01, 0xbe, 0];
        var messages = InstanceSessionPoe2.Split([.. cut, .. other, .. end], out int rest, Poe2WireIds.Client100);
        Assert.Equal([29, 9, 3], messages.Select(m => m.Length));
        Assert.Equal(41, rest);
        // The gem, the uncut gem's inventory and its item come first, as before.
        byte[] code = [0, 0x5f, 0, 0, 0, 0, 7, 0, 0, 0, 1, 0, 0, 0, 9, .. new byte[14]];
        Assert.Equal(new InstanceGemsPoe2.CutGem(7, 1, 9, null), InstanceGemsPoe2.ReadCutGem(code));
    }

    [Fact]
    public void A_catalogued_message_nothing_handles_is_dropped_and_logged()
    {
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 58));
        session.Handle(Convert.FromHexString("009A003533F5D53A64F181"), 0);
        var lines = new List<string>();
        session.CataloguedLog = lines.Add;
        // 0x0f4 with no pairs: framed and ignored.
        Assert.Empty(session.Handle(Message(0xf4, 0, 1, 0, 7, 0), 0));
        Assert.Single(lines);
        Assert.Equal(1, session.CataloguedIgnored[0xf4]);
    }

    [Fact]
    public void Catalogue_framing_can_be_turned_off()
    {
        bool before = InstanceSessionPoe2.CatalogueFramingOn;
        try
        {
            InstanceSessionPoe2.CatalogueFramingOn = false;
            Assert.False(InstanceSessionPoe2.CanFrame(0xf4));
            Assert.Empty(InstanceSessionPoe2.Split([0x00, 0xf4, 0, 1, 0, 7, 0], out int rest));
            Assert.Equal(0, rest);
        }
        finally { InstanceSessionPoe2.CatalogueFramingOn = before; }
        Assert.True(InstanceSessionPoe2.CanFrame(0xf4));
    }

    // A price message cut off between two reads waits for its rest, as the split measures both by itself.
    [Fact]
    public void A_price_message_in_two_parts_is_kept_without_the_catalogue()
    {
        byte[][] whole =
        [
            new LoginWriter().U16(InstanceAsyncTradePoe2.SetPriceId).U8(0).U32(1).U32(0x80000007u).WStr("~price 5 chaos").ToArray(),
            new LoginWriter().U16(InstanceAsyncTradePoe2.PriceAndMoveId).U8(0).U8(0).U32(7).WStr("~price 5 chaos").U32(1).U8(2).U8(3).ToArray(),
        ];
        bool before = InstanceSessionPoe2.CatalogueFramingOn;
        try
        {
            InstanceSessionPoe2.CatalogueFramingOn = false;
            foreach (var message in whole)
            {
                Assert.Empty(InstanceSessionPoe2.Split(message.AsSpan(0, 15), out int rest));
                Assert.Equal(0, rest);
                Assert.True(InstanceSessionPoe2.CanFrame((ushort)(message[0] << 8 | message[1])));     // else the Gateway drops the part
                Assert.Equal(message, Assert.Single(InstanceSessionPoe2.Split(message, out rest)));
                Assert.Equal(message.Length, rest);
            }
        }
        finally { InstanceSessionPoe2.CatalogueFramingOn = before; }
    }
}
