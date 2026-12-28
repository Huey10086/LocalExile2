using System.Buffers.Binary;
using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.Tests;

/// <summary>What the client's skill panel needs to show a switched skill rightly (InstanceSessionPoe2.SkillPanel.cs), on the
/// preset: Mirage Deadeye with the arrow socketed in it, War Banner and Wind Dancer.</summary>
public class SkillPanelPoe2Tests
{
    static ushort Id(byte[] m) => (ushort)(m[0] << 8 | m[1]);
    static bool Names(byte[] m, uint skill)
    {
        Span<byte> le = stackalloc byte[4], be = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(le, skill);
        BinaryPrimitives.WriteUInt32BigEndian(be, skill);
        return m.AsSpan().IndexOf(le) >= 0 || m.AsSpan().IndexOf(be) >= 0;
    }

    // The panel's right click: the entry with its sets and the three switches (0x1424f8600).
    static byte[] Switch(uint skill, bool on) => Convert.FromHexString($"006700{skill:X8}0000000000000000" + (on ? "07010101" : "07000000") + new string('0', 96));

    static (InstanceSessionPoe2 Session, List<byte[]> Sent) World()
    {
        var s = PresetWorldPoe2.InWorld(int.MaxValue / 200, (225, 200));
        return (s, [.. s.Tick(0.1), .. s.Tick(0.6)]);
    }

    static byte[] Record(InstanceSessionPoe2 s, uint skill) => InstanceGemsPoe2.ActorSkills(s.PlayerId, [s.PlayerSkills.Single(k => k.Id == skill)]);

    // Off for the client without a skill buff that names it (0x1420cbaf0): the panel then looks for a reason.
    [Fact]
    public void Mirage_Deadeye_is_on_for_the_client_by_its_own_buff()
    {
        if (!PresetWorldPoe2.Ready || !GameServer.Core.Protocol.Poe2Build.Is100) return;
        uint mirage = PresetWorldPoe2.Skill("Mirage Deadeye");
        var (s, sent) = World();
        Assert.Contains("lingering_mirage_deadeye_reservation", s.BuffsOn(s.PlayerId));
        Assert.Contains(sent, m => Id(m) == InstanceBuffsPoe2.AddBuffId && Names(m, mirage));

        s.Handle(Switch(mirage, false), 1);
        Assert.DoesNotContain("lingering_mirage_deadeye_reservation", s.BuffsOn(s.PlayerId));
        s.Handle(Switch(mirage, true), 2);
        Assert.Contains("lingering_mirage_deadeye_reservation", s.BuffsOn(s.PlayerId));
    }

    // "Missing socketed skill" (0x140bfd960) until the Actor has a skill of the gem's slot besides the meta gem's own.
    [Fact]
    public void The_client_gets_the_skill_socketed_in_a_meta_gem_for_the_panel_only()
    {
        if (!PresetWorldPoe2.Ready || !GameServer.Core.Protocol.Poe2Build.Is100) return;
        uint mirage = PresetWorldPoe2.Skill("Mirage Deadeye");
        var (s, sent) = World();
        var inner = Enumerable.Range(0, InstanceGemsPoe2.MaximumSupportSockets).Select(n => InstanceGemsPoe2.SocketedSkillId((int)InstanceGemsPoe2.SlotOf(mirage), n)).ToList();
        uint id = Assert.Single(inner, i => sent.Any(m => Names(m, i)));
        Assert.Equal(mirage & 0xffff0000, id & 0xffff0000);
        // Nothing else takes it for a skill of the player: not the bar, not the list, not a use.
        Assert.DoesNotContain(s.PlayerSkills, k => k.Id == id);
        Assert.DoesNotContain(id, s.SkillBar.Values);
        Assert.DoesNotContain(sent, m => Id(m) == InstanceProtocolPoe2.SkillListId && Names(m, id));
        Assert.DoesNotContain(s.Handle(PresetWorldPoe2.UseAt(id, 20, 0), 1), m => Id(m) == InstanceSkillsPoe2.ActionStartedId);
        // Once: again only when the player's skills change.
        Assert.DoesNotContain(s.Tick(1.2).Concat(s.Tick(1.6)), m => Names(m, id));
    }

    // The panel's "Right Click to activate" / "to deactivate" is written again only for another skill object (0x140be1008).
    [Theory]
    [InlineData("Mirage Deadeye")]
    [InlineData("War Banner")]
    [InlineData("Wind Dancer")]
    public void A_switched_skills_record_goes_out_before_its_buff_changes(string name)
    {
        if (!PresetWorldPoe2.Ready || !GameServer.Core.Protocol.Poe2Build.Is100) return;
        uint skill = PresetWorldPoe2.Skill(name);
        var (s, _) = World();
        foreach (var (on, buff, at) in new[] { (false, InstanceBuffsPoe2.RemoveBuffId, 1.0), (true, InstanceBuffsPoe2.AddBuffId, 2.0) })
        {
            if (!s.ActivePersistent.Contains(skill) && !on) continue;
            var sent = s.Handle(Switch(skill, on), at).ToList();
            int record = sent.FindIndex(m => m.AsSpan().SequenceEqual(Record(s, skill)));
            int changed = sent.FindIndex(m => Id(m) == buff);
            Assert.True(record >= 0 && changed > record, $"{name} {(on ? "on" : "off")}: record {record}, buff {changed}");
        }
    }
}
