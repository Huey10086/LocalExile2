using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Which NPCs a click reaches at all (<see cref="Poe2NpcTargets"/>).</summary>
public class NpcTargetsPoe2Tests
{
    const string Folder = "Metadata/NPC/Four_Act1/";
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    static ServerObjectPoe2 Npc(string name, int x, params (string Name, int Value)[] states) => new(Folder + name, x, 200,
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"],
        SharedStates: [.. states.Select(s => s.Value)]) { StateDefaults = [.. states.Select(s => (s.Name, s.Value))] };

    // The .ot files of client 1.0: who can be clicked in which state.
    [Theory]
    [InlineData("HoodedMentorInjured", "visible 0 hide 0 convulse 0", false)]
    [InlineData("HoodedMentorInjured", "visible 1 hide 0 convulse 0", false)]
    [InlineData("HoodedMentorInjured", "visible 1 hide 0 convulse 1", true)]
    [InlineData("HoodedMentorInjured", "visible 1 hide 1 convulse 1", false)]
    [InlineData("UnaHoodedOneInjured", "visible 1 hide 0 convulse 0", true)]
    [InlineData("HoodedMentor", "visible 1 hide 1", false)]
    [InlineData("Finn", "visible 1 return 0", true)]
    [InlineData("Finn", "visible 0 return 0", false)]
    [InlineData("Finn", "visible 0 return 1", true)]
    [InlineData("HoodedMentorOldForest", "released 0 visible 1", false)]
    [InlineData("HoodedMentorOldForest", "released 1 visible 1", false)]
    [InlineData("UnaTreeSummonKneeling", "visible 1 spikesused 0", false)]
    [InlineData("UnaTreeSummonKneeling", "visible 1 spikesused 1", true)]
    [InlineData("UnaTreeSummonKneeling", "visible 0 spikesused 1", false)]
    [InlineData("UnaTreeSummon", "spawned 0 walk 0 visible 1", false)]
    [InlineData("UnaTreeSummon", "spawned 1 walk 0 visible 1", true)]
    [InlineData("UnaTreeSummon", "spawned 1 walk 1 visible 1", false)]
    [InlineData("UnaTreeSummon", "spawned 1 walk 0 visible 0", false)]
    [InlineData("UnaGrimTangleSummon", "spawned 0 sing 0", false)]
    [InlineData("UnaGrimTangleSummon", "spawned 1 sing 1", true)]
    [InlineData("FinnCanopy", "emerged 0 depart 0", false)]
    [InlineData("FinnCanopy", "emerged 1 depart 0", true)]
    [InlineData("FinnCanopy", "emerged 1 depart 1", false)]
    [InlineData("FinnHuntingGrounds", "emerged 0 depart 0", true)]
    [InlineData("FinnHuntingGrounds", "emerged 1 depart 1", false)]
    [InlineData("ExecutionerFemaleNPC", "released 0", false)]
    [InlineData("ExecutionerFemaleNPC", "released 3", true)]
    [InlineData("FlameWraithGlyph", "unlocked 0", false)]
    [InlineData("FlameWraithGlyph", "unlocked 1", true)]
    [InlineData("VampireGlyphAct1", "unlocked 0", false)]
    [InlineData("VampireGlyphAct1", "unlocked 1", true)]
    [InlineData("SomebodyElse", "visible 0", true)]
    public void A_click_opens_the_dialogue_of_the_npcs_the_client_lets_a_player_click(string name, string states, bool talks)
    {
        string[] s = states.Split(' ');
        var npc = Npc(name, 210, [.. Enumerable.Range(0, s.Length / 2).Select(i => (s[2 * i], int.Parse(s[2 * i + 1])))]);
        var session = new InstanceSessionPoe2(new(200, 200, 100), walkSpeed: 10, serverObjects: [npc], area: Poe2Areas.ById("G1_town"));
        session.Handle(AreaGenerated, 0);

        session.Handle(Click(session.ServerObjectId(0)), 0);
        session.Tick(1);

        Assert.Equal(talks ? session.ServerObjectId(0) : 0u, session.TalkingTo);
    }

    [Theory]
    [InlineData("RenlyIntro", false, true)]
    [InlineData("RenlyIntro", true, false)]
    [InlineData("Renly", false, false)]
    [InlineData("Renly", true, true)]
    public void Renly_is_at_the_gate_until_he_is_met_and_then_at_the_forge(string name, bool met, bool talks)
    {
        var npc = Npc(name, 210) with { TransitionFlag = "Met-Renly" };
        var session = new InstanceSessionPoe2(new(200, 200, 100), serverObjects: [npc], questFlags: met ? ["Met-Renly"] : []);
        session.Handle(AreaGenerated, 0);

        session.Handle(Click(session.ServerObjectId(0)), 0);
        session.Tick(1);

        Assert.Equal(talks, session.TalkingTo != 0);
    }
}
