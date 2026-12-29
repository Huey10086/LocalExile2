using GameServer.Core.Protocol;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>What client 1.0.1 (Steam build 27643583) numbers otherwise than 1.0 (27491293), from both clients' tables and code.</summary>
public class Numbers101Poe2Tests
{
    /// <summary>1.0.1 added wire 0x331; the messages with their own code on both sides of it.</summary>
    [Theory]
    [InlineData(0x2f4, 0x318)]    // frame end
    [InlineData(0x2f9, 0x31d)]
    [InlineData(0x2ff, 0x323)]
    [InlineData(0x303, 0x327)]
    [InlineData(0x30a, 0x32e)]
    [InlineData(0x30b, 0x332)]
    [InlineData(InstanceSkillsPoe2.ActionDataId, 0x335)]
    [InlineData(InstanceExpeditionPoe2.RulesetDataId, 0x337)]
    [InlineData(InstanceExpeditionPoe2.RulesetInputId, 0x338)]
    [InlineData(0x317, 0x345)]
    [InlineData(Poe2ClientMessages.CrossplaySettingId, 0x34a)]
    [InlineData(Poe2ClientMessages.ClientErrorId, 0x34c)]
    [InlineData(0x323, 0x351)]
    [InlineData(InstanceSkillsPoe2.WeaponRecordsId, 0x352)]
    [InlineData(0x36d, 0x39f)]
    public void A_message_has_the_id_of_1_0_1(ushort id, ushort wire)
    {
        Assert.Equal(wire, Poe2WireIds.Client.ToWire(id));
        Assert.True(Poe2WireIds.Client.TryFromWire(wire, out ushort back));
        Assert.Equal(id, back);
    }

    /// <summary>Rows sent as plain numbers: those of Animation moved, the others of the code did not.</summary>
    [Fact]
    public void The_animations_and_the_silent_reason_are_the_clients()
    {
        Assert.Equal(251, StunPoe2.HeavyStunAnimation);
        Assert.Equal(285, InstanceSessionPoe2.ElectrocuteAnimation);
        Assert.Equal(798, World.Poe2WoundedMan.StabAnimation);
        Assert.Equal(743, InstanceProtocolPoe2.NoDisconnectReason);
        Assert.Equal(0x54, World.Poe2Screens.Kinds["ArchonOfCorruption"]);
    }

    /// <summary>Every client message of the catalogue is taken, those without a number in the code too.</summary>
    [Fact]
    public void The_messages_of_the_catalogue_are_taken_under_their_wire_ids()
    {
        foreach (var m in Poe2ClientLayouts.All)
        {
            Assert.True(InstanceSessionPoe2.TryCodeId(Poe2WireIds.Client, m.WireId, out ushort id), $"{m.Name} 0x{m.WireId:x}");
            Assert.Equal(m.Id, id);
        }
        Assert.False(InstanceSessionPoe2.TryCodeId(Poe2WireIds.Client, 0x331, out _));
    }

    [Fact]
    public void The_added_message_has_no_number_in_the_code()
    {
        Assert.False(Poe2WireIds.Client.TryFromWire(0x331, out _));
        Assert.False(Poe2WireIds.Client.TryFromWire(0x388, out _));
    }
}
