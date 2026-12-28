using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.Protocol.Login;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

public class OfflineHideoutShopPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly Poe2Microtransactions.Mtx CivicSquare = new("CivicSquareHideout", 8334, 88305175, "Civic Square Hideout");
    static readonly Poe2Microtransactions.Mtx Alpine = new("AlpinePlateauHideout", 8335, 1098942694, "Alpine Plateau Hideout");
    static byte[] Purchase(string id, bool guild) =>
        new LoginWriter().U16(InstanceShopPoe2.PurchaseId).U8(0).WStr(guild ? "Guild" + id : id).WStr("").U32(115).U8((byte)(guild ? 1 : 0)).ToArray();

    static void AssertNotice(byte[] message)
    {
        var r = new LoginReader(message);
        Assert.Equal(InstanceShopPoe2.ChatLineId, r.U16());
        Assert.Equal(0, r.U8());
        Assert.Equal("", r.WStr());
        string line = r.WStr();
        Assert.True(line.Contains("藏身处") || line.Contains("hideout", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("MembraneHideout")]
    [InlineData("RedQueensChambersHideout")]
    [InlineData("BlackCathedralHideout")]
    [InlineData("ChaosHideout")]
    [InlineData("TranscendentHideout")]
    [InlineData("HourglassHideout")]
    [InlineData("MonolithHideout")]
    [InlineData("CanopyHideout")]
    [InlineData("TwistedHideout")]
    [InlineData("CivicSquareHideout")]
    [InlineData("AlpinePlateauHideout")]
    [InlineData("VastiriPlainsHideout")]
    [InlineData("MausoleumHideout")]
    public void Refusing_an_unusable_hideout_never_debits_either_balance_or_changes_earlier_grants(string id)
    {
        int writes = 0;
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58)) { ExplainOfflineShopFailures = true };
        session.SetUpShop(500, [Alpine.Hash], new([CivicSquare, Alpine]), (_, _) => writes++);
        session.SetUpGuild(true, "Test", new SavedGuild("Exiles", "EXL", Points: 400, Microtransactions: [Alpine.Hash]), [], _ => writes++, null);
        session.Handle(AreaGenerated, 0);
        int before = writes;
        foreach (bool guild in new[] { false, true })
        {
            var reply = session.Handle(Purchase(id, guild), 1);
            Assert.Equal(2, reply.Count);
            AssertNotice(reply[0]);
            Assert.Equal(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist), reply[1]);
            Assert.Equal(500u, session.ShopPoints);
            Assert.Equal(400u, session.GuildPoints);
            Assert.Equal([Alpine.Hash], session.OwnedMicrotransactions);
            Assert.Equal([Alpine.Hash], session.GuildMicrotransactions);
            Assert.Equal(before, writes);
        }
    }

    [Fact]
    public void Turning_off_notices_keeps_the_guard_and_ordinary_decorations_still_work()
    {
        var decoration = new Poe2Microtransactions.Mtx("HideoutDecoration", 10, 222, "Decoration");
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58));
        session.SetUpShop(500, [], new([CivicSquare, decoration]), null);
        session.Handle(AreaGenerated, 0);
        Assert.Equal(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.DoesNotExist), Assert.Single(session.Handle(Purchase(CivicSquare.Id, false), 1)));
        Assert.Equal(500u, session.ShopPoints);
        session.ExplainOfflineShopFailures = true;
        Assert.Equal(InstanceShopPoe2.PurchaseResult(InstanceShopPoe2.Success), session.Handle(Purchase(decoration.Id, false), 2)[^1]);
        Assert.Equal(385u, session.ShopPoints);
        Assert.DoesNotContain(CivicSquare.Hash, session.OwnedMicrotransactions);
        Assert.Contains(decoration.Hash, session.OwnedMicrotransactions);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("0, GetObjectId()")]
    public void Selecting_a_hideout_finishes_dialogue_with_a_notice_instead_of_an_empty_picker(string args)
    {
        var npc = new ServerObjectPoe2("Metadata/NPC/Four_Act1/HoodedMentor", 210, 200,
            ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon"])
        {
            Talks = new Dictionary<int, NpcTalk>
            {
                [9] = new(9, "Gossip", Script: $"triggerer.SendOpenScreen( HideoutSelectionWindow, {args} ); triggerer.FinishNPCChat();")
            }
        };
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, Life: 58), serverObjects: [npc])
            { OpenScreens = true, ExplainOfflineShopFailures = true };
        session.Handle(AreaGenerated, 0);
        uint id = session.ServerObjectId(0);
        session.Handle(Convert.FromHexString($"01A5002000C2660400FF08{id:X8}000000D2000000C8"), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(1);
        Assert.Equal(id, session.TalkingTo);
        var messages = session.Handle(Convert.FromHexString("00A10009"), 1);
        Assert.NotEqual(id, session.TalkingTo);
        Assert.DoesNotContain(messages, m => (m[0] << 8 | m[1]) == InstanceWaypointsPoe2.OpenUiId);
        AssertNotice(Assert.Single(messages, m => (m[0] << 8 | m[1]) == InstanceShopPoe2.ChatLineId));
    }
}
