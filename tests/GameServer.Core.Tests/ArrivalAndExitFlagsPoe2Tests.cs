using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Flags of the moment, as recorded on the official server (28 Dec, 1.0.1): a new character's first steps, and the exits
/// that are off during a fight.</summary>
public class ArrivalAndExitFlagsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181"), WalkEast = Convert.FromHexString("00630080B400000000");

    static InstanceSessionPoe2 Session(string area, string[] flags, params AreaTransitionObjectPoe2[] exits)
    {
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(200, 200, 100), walkSpeed: 10, area: Poe2Areas.ById(area), exits: exits, questFlags: flags,
            quests: new Poe2Quests(["WashedUp", "G1_1AudioStandUp", InstanceSessionPoe2.ExitsOff, "CanopyQuestBossDefeated", "CanopyQuestBossAltarSeen"], []));
        s.Handle(AreaGenerated, 0);
        return s;
    }

    [Fact]
    public void A_new_character_is_washed_up_with_her_first_step_and_stands_up_two_seconds_later()
    {
        var s = Session("G1_1", []);
        s.Tick(1);
        Assert.DoesNotContain("WashedUp", s.QuestFlags);
        s.Handle(WalkEast, 2);
        s.Tick(2.05);
        Assert.Contains("WashedUp", s.QuestFlags);
        s.Tick(4);
        Assert.DoesNotContain("G1_1AudioStandUp", s.QuestFlags);
        s.Tick(4.1);
        Assert.Contains("G1_1AudioStandUp", s.QuestFlags);

        var elsewhere = Session("G1_2", []);
        elsewhere.Handle(WalkEast, 2);
        elsewhere.Tick(2.05);
        Assert.DoesNotContain("WashedUp", elsewhere.QuestFlags);
    }

    [Fact]
    public void The_exits_are_off_until_the_King_is_dead_and_never_at_an_entry()
    {
        var s = Session("G1_12", [InstanceSessionPoe2.ExitsOff], new AreaTransitionObjectPoe2(205, 200, 0x3f70));
        Assert.DoesNotContain(InstanceSessionPoe2.ExitsOff, s.QuestFlags);
        void Click(double at)
        {
            s.Handle(Convert.FromHexString($"{InstanceSkillsPoe2.UseSkillId:X4}002000C2660408FF08{s.ExitId(0):X8}000000CD000000C8"), at);
            s.Tick(at + 2);
        }
        _ = s.SetQuestFlags([InstanceSessionPoe2.ExitsOff]).ToList();
        Click(1);
        Assert.Null(s.LeavingTo);
        _ = s.SetQuestFlags(["CanopyQuestBossDefeated"]).ToList();
        Assert.DoesNotContain(InstanceSessionPoe2.ExitsOff, s.QuestFlags);
        Click(5);
        Assert.Equal((ushort)0x3f70, s.LeavingTo);
    }
}
