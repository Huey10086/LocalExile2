using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Steps of the campaign that only the quest tracker shows (Agents/docs/poe2-quests.md).</summary>
public class TrackerStepsPoe2Tests
{
    const string Act2 = "Metadata/Terrain/Gallows/Act2/", Act3 = "Metadata/Terrain/Gallows/Act3/";

    static HashSet<string> With(params string[] flags)
    {
        var all = flags.ToHashSet();
        all.UnionWith(Poe2QuestTriggers.Implied(all));
        return all;
    }

    [Fact]
    public void The_Hooded_One_comes_with_a_pieces_boss_and_goes_with_the_talk_about_it()
    {
        var (first, second) = (Poe2QuestObjects.PieceMentors[2], Poe2QuestObjects.PieceMentors[3]);
        var flags = With(first.Killed);
        Assert.Contains(first.Summoned, flags);
        Assert.DoesNotContain(second.Summoned, flags);
        Assert.DoesNotContain(first.SeenBefore, flags);

        Assert.Contains(first.SeenBefore, With([.. flags, "Act4HoodedMentorSummonFirstPieceConvoSeen"]));
        // The second boss before that talk: the talk about the second piece ends both.
        flags = With([.. flags, second.Killed]);
        Assert.DoesNotContain(first.SeenBefore, With([.. flags, "Act4HoodedMentorSummonFirstPieceConvoSeen"]));
        flags = With([.. flags, "Act4HoodedMentorSummonSecondPieceConvoSeen"]);
        Assert.Contains(first.SeenBefore, flags);
        Assert.Contains(second.SeenBefore, flags);
    }

    [Fact]
    public void The_fourth_boss_brings_nobody_once_the_third_piece_is_talked_about() =>
        Assert.All(Poe2QuestObjects.PieceMentors, m => Assert.Contains(m.SeenBefore,
            With([.. Poe2QuestObjects.PieceMentors.Select(k => k.Killed), "Act4HoodedMentorSummonThirdPieceConvoSeen"])));

    [Fact]
    public void He_stands_in_the_bosss_own_room()
    {
        Poe2Areas.PlacedObject Placed(string type, int x) => new(type, null, "Rooms/boss_02.arm", x, 770, 0);
        const string middle = "Metadata/MiscellaneousObjects/ArenaMiddle";
        // Other levels have an ArenaMiddle too.
        Assert.Empty(Poe2QuestObjects.SummonedAllies([Placed(middle, 966)]));
        var he = Assert.Single(Poe2QuestObjects.SummonedAllies([Placed(middle, 966), Placed("Metadata/Terrain/Gallows/Act4/4_5_2/Objects/PrisonerBossArenaBallista", 1045)]));
        Assert.Equal((Poe2QuestObjects.PieceMentors[1].Npc, 966), (he.Type, he.X));
    }

    [Fact]
    public void Each_generator_has_its_flag_and_both_free_the_Large_Soul_Core()
    {
        Poe2Areas.PlacedObject Generator(int y) => new(Act3 + "3_6_2/Objects/GeneratorSeen", null, "Rooms/workshop_generator_01.arm", 1138, y, 0);
        var own = Poe2QuestMarkers.Triggers([Generator(1506), Generator(402)]).Where(t => Poe2QuestMarkers.Generators.Contains(t.Sets[0])).ToList();
        Assert.Equal([(1506, Poe2QuestMarkers.Generators[0]), (402, Poe2QuestMarkers.Generators[1])], own.Select(t => (t.Y, t.Sets[0])));
        Assert.DoesNotContain("MachinariumAll3GeneratorsActive", With(Poe2QuestMarkers.Generators[0]));
        Assert.Contains("MachinariumAll3GeneratorsActive", With(Poe2QuestMarkers.Generators));
    }

    [Theory]
    [InlineData("Metadata/QuestObjects/Four_Act2/Gates_Switch2", "G2_3SecondGateOpened", "G2_3FirstGateOpened")]
    [InlineData("Metadata/QuestObjects/Four_Act2/G2_3_Gate3Trigger", "G2_3ThirdGateBrokenSeen", "G2_3SecondGateOpened")]
    [InlineData(Act2 + "2_6/Objects/AncientSeal2Title", "TitanValleySealActivated", null)]
    [InlineData("Metadata/QuestObjects/Four_Act2/TitanValleyQuestController", "TitanGrottoEntranceOpen", "TitanValleySealActivated")]
    [InlineData(Act2 + "2_town/Objects/CaravanBlocker", "EndOfA2GoingWrongWay", "A2PerennialKingSlain")]
    [InlineData(Act3 + "3_6_1/Objects/VaalKeyGem", "SmallSoulCoreHeld", null)]
    [InlineData("Metadata/NPC/Four_Act4/AlvaKingsmarchIntroOverBridge", "KingsmarchIntroFollowAlva", "KingsmarchDoryaniTheSearchSeen")]
    [InlineData("Metadata/Terrain/Gallows/Act4/4_8b/Objects/ChurchEncounterPriestTrigger", "TwilightOrderCommotionHeard", "TwilightOrderOnTheSpearSeen")]
    public void A_step_waits_for_the_one_before_it(string type, string flag, string? before)
    {
        var trigger = Assert.Single(Poe2QuestMarkers.Triggers([new(type, null, "Rooms/a.arm", 10, 10, 0)]));
        Assert.Equal([flag], trigger.Sets);
        Assert.Equal(before is null ? [] : [before], trigger.Requires);
    }

    [Fact]
    public void The_church_ambush_waits_for_the_commotion()
    {
        var ambush = Assert.Single(Poe2ArenaTests.All, t => t.Area == "G4_8b");
        Assert.False(ambush.Starts(With("TwilightOrderOnTheSpearSeen")));
        Assert.True(ambush.Starts(With("TwilightOrderCommotionHeard")));
        // Whoever has met Torvian already is past it.
        Assert.False(ambush.Starts(With("TwilightOrderCommotionHeard", "ArastasGuardBossSeen")));
        Assert.Equal(["TwilightOrderDoorOpen", "ArastasAmbushStartedTemp"], ambush.Started);
    }

    [Fact]
    public void The_Sea_Gates_lever_can_be_pulled_once_Magnus_is_dead()
    {
        var lever = new ServerObjectPoe2(Poe2QuestObjects.SeaGateLever, 210, 200, ["Positioned", "StateMachine"]) { SharedStates = [0, 0], StateRules = Poe2QuestObjects.ServerRulesFor(Poe2QuestObjects.SeaGateLever),
            StateDefaults = [("activated", 0), ("cedrus_position", 0)] };
        Assert.Equal((0, 0), (lever.State("activated"), lever.State("cedrus_position")));
        var up = lever.ForFlags(With("NobleTerracesBossDefeatedJustNow"));
        // create_state_cedrus_position_0 takes the lever's target away.
        Assert.Equal((1, 1), (up.State("activated"), up.State("cedrus_position")));
        Assert.Equal(2, lever.ForFlags(With("NobleTerracesBossDefeatedJustNow", "Act5SeaGateOpened")).State("activated"));
    }

    [Theory]
    [InlineData("Metadata/NPC/Four_Act3/DoryaniZigguratEndgameSequence", "DoryaniDefeated", "A3CataclysmStop")]   // the act ended at a click on him
    [InlineData("Metadata/NPC/Four_Act4/KaruiElderBoat", "KaruiElderFreed", "Visited-G4_4_1")]
    [InlineData("Metadata/NPC/Four_Act2/HoodedMentorPostReveal", "Visited-G3_1", null)]
    [InlineData("Metadata/NPC/Four_Act6/DoryaniTown", "DoryaniRedRealmRescued", null)]
    public void A_person_stands_there_for_his_part_of_the_act(string type, string from, string? until)
    {
        var person = Poe2ServerObjects.Of(new(type, ["Positioned", "NPC"]), 210, 200);
        Assert.False(person.Present(With()));
        Assert.True(person.Present(With(from)));
        if (until is not null) Assert.False(person.Present(With(from, until)));
    }

    [Fact]
    public void The_altars_and_levers_ask_for_what_their_scripts_ask_for()
    {
        Assert.Equal(["SmallSoulCoreHeld"], Poe2QuestObjects.Uses[Poe2QuestObjects.MachinariumPedestal].Requires);
        Assert.Equal(["NobleTerracesBossDefeatedJustNow"], Poe2QuestObjects.Uses[Poe2QuestObjects.SeaGateLever].Requires);
        Assert.Equal([Poe2QuestObjects.FirstGateOpened], Poe2QuestObjects.Uses[Poe2QuestObjects.GatesSwitch].Sets);
        Assert.Equal(Poe2QuestObjects.FirstGateOpened, Poe2QuestTriggers.TransitionFlags[Poe2QuestObjects.GatesGate1]);
    }
}
