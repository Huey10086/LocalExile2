using System.Text.Json;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>The scripted steps of Acts 5 and 6 that carry the campaign on.</summary>
public class LateCampaignPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    static InstanceSessionPoe2 Session(IEnumerable<string> flags, IReadOnlyList<ServerObjectPoe2> objects, IReadOnlyList<Poe2QuestObjects.Trigger>? triggers = null) =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10, levelStarts: [0, 1, 2],
            serverObjects: objects, questFlags: flags, area: Poe2Areas.ById("G1_town")) { QuestTriggers = triggers ?? [], LaterActsTravel = true };

    static Poe2ServerObjects.ObjectType Type(string id, string[] components, params string[] states) =>
        new(id, components, "Metadata/a.ao", [.. states.Select(s => new[] { JsonSerializer.SerializeToElement(s), JsonSerializer.SerializeToElement(0) })]);

    static bool Has(IEnumerable<byte[]> sent, byte[] message) => sent.Any(m => m.AsSpan().SequenceEqual(message));

    // ---- Act 5's introduction ----

    static ServerObjectPoe2 With(string id, string[] states, params string[] flags) =>
        Poe2ServerObjects.Of(Type(id, Npc, states), 210, 200).ForFlags(new HashSet<string>(flags));

    [Fact]
    public void The_Hooded_One_in_the_Harbour_can_be_spoken_to_once_he_is_seen()
    {
        var before = With(Poe2QuestObjects.HoodedMentorHarbour, ["migraine"]);
        var seen = before.ForFlags(new HashSet<string> { "A5HoodedMentorOriathHarbourSeen" });
        Assert.Equal((0, 1), (before.State("migraine"), seen.State("migraine")));
        Assert.True(before.UpdatesInPlace(seen, ["A5HoodedMentorOriathHarbourSeen"]));
        Assert.Equal(["A5HoodedMentorOriathHarbourSeen"], Assert.Single(Poe2QuestMarkers.Triggers([new(Poe2QuestObjects.HoodedMentorHarbour, null, null, 1047, 421, 0)])).Sets);
    }

    [Fact]
    public void A_row_without_a_line_runs_at_the_click()
    {
        NpcTalk Row(string? text) => new(0, "Quests", Excludes: ["A6HoodedOneFirstDreamSeen"], Start: ["A6HoodedOneFirstDreamSeen"],
            Finish: "A6HoodedOneFirstDreamSeen", Script: "triggerer.FinishNPCChat(); DirtyStateMachine();", Text: text);
        foreach (var (text, runs) in new[] { ("", true), ("The Dream", false), (null, false) })
        {
            var npc = Poe2ServerObjects.Of(Type(Poe2QuestObjects.HoodedMentorCocoon, Npc), 210, 200) with { Talks = new Dictionary<int, NpcTalk> { [0] = Row(text) } };
            var s = Session([], [npc], []);
            s.Handle(AreaGenerated, 0);
            s.Tick(0);
            s.Handle(Click(s.ServerObjectId(0)), 0.1);
            s.Handle(InstanceCombatPoe2Tests.Release, 0.1);
            for (double t = 0.1; t < 3; t += 0.05) s.Tick(t);
            Assert.Equal(runs, s.QuestFlags.Contains("A6HoodedOneFirstDreamSeen"));
        }
    }

    // His row has a TalkDialogue (1064), and such talks are said (recorded of ten others on the official server, 28 Dec, 1.0.1).
    [Fact]
    public void The_Hooded_Ones_words_before_the_cocoon_start_by_themselves_and_end_with_Continue()
    {
        const string seen = "A6HoodedOneFirstDreamSeen";
        var row = new NpcTalk(0, "Quests", Excludes: [seen], Start: [seen], Finish: seen, Script: "triggerer.FinishNPCChat(); DirtyStateMachine();", Voiced: true, Text: "");
        var npc = Poe2ServerObjects.Of(Type(Poe2QuestObjects.HoodedMentorCocoon, Npc), 210, 200) with { Talks = new Dictionary<int, NpcTalk> { [0] = row } };
        var s = Session([], [npc], []);
        s.Handle(AreaGenerated, 0);
        s.Tick(0);
        s.Handle(Click(s.ServerObjectId(0)), 0.1);
        s.Handle(InstanceCombatPoe2Tests.Release, 0.1);
        var sent = new List<string>();
        for (double t = 0.1; t < 3; t += 0.05) sent.AddRange(s.Tick(t).Select(Convert.ToHexString));
        Assert.Contains(Convert.ToHexString(InstanceNpcsPoe2.Talk(s.ServerObjectId(0), 0)), sent);
        var ended = s.Handle(Convert.FromHexString("00A400"), 3).Select(Convert.ToHexString).ToList();
        Assert.Contains(Convert.ToHexString(InstanceNpcsPoe2.Talk(0)), ended);
        Assert.Contains(seen, s.QuestFlags);
    }

    [Fact]
    public void The_Sea_Gates_lever_opens_the_gate_once_Magnus_is_dead()
    {
        foreach (bool dead in new[] { false, true })
        {
            var lever = Type(Poe2QuestObjects.SeaGateLever, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "StateMachine"], "activated", "cedrus_position");
            var s = Session(dead ? ["NobleTerracesBossDefeatedJustNow"] : [], [Poe2ServerObjects.Of(lever, 210, 200)], []);
            s.Handle(AreaGenerated, 0);
            s.Tick(0);
            s.Handle(Click(s.ServerObjectId(0)), 0.1);
            s.Handle(InstanceCombatPoe2Tests.Release, 0.1);
            for (double t = 0.1; t < 3; t += 0.05) s.Tick(t);
            Assert.Equal(dead, s.QuestFlags.Contains(Poe2QuestObjects.SeaGateOpened));
            Assert.Equal(dead ? 2 : 0, s.ServerObjects[0].State("activated"));
        }
    }

    [Fact]
    public void Cedrus_is_seen_freed_by_a_click_and_spoken_to()
    {
        var cross = Type(Poe2QuestObjects.CedrusCross, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "StateMachine", "MinimapIcon"], "enabled");
        ServerObjectPoe2[] room = [Poe2ServerObjects.Of(cross, 210, 200), Poe2ServerObjects.Of(Type(Poe2QuestObjects.CedrusHarbour, Npc, "freed"), 210, 200)];
        var s = Session([], room, [.. Poe2QuestMarkers.Triggers([new("Metadata/Terrain/Gallows/Act5/5_1/Objects/CedrusRescueTitle", null, null, 255, 200, 0)])]);
        s.Handle(AreaGenerated, 0);
        s.Tick(0);
        Assert.Contains("CedrusSeen", s.QuestFlags);
        Assert.Equal(1, s.ServerObjects[0].State("enabled"));
        s.Handle(Click(s.ServerObjectId(0)), 0.1);
        s.Handle(InstanceCombatPoe2Tests.Release, 0.1);
        for (double t = 0.1; t < 3; t += 0.05) s.Tick(t);
        Assert.Contains("CedrusFreed", s.QuestFlags);
        Assert.Equal((0, 1), (s.ServerObjects[0].State("enabled"), s.ServerObjects[1].State("freed")));
        Assert.Equal(2, With(Poe2QuestObjects.CedrusHarbour, ["freed"], "CedrusFreed", "CedrusIntroductionSeen").State("freed"));
    }

    [Fact]
    public void The_towns_greeting_is_called_once_and_its_people_give_way_to_the_ones_who_stay()
    {
        var s = Session([], [Poe2ServerObjects.Of(Type(Poe2QuestObjects.CedrusTownIntro, Npc, "hide", "hug", "sin_descend", "targetable", "walk"), 210, 200)],
            [.. Poe2QuestMarkers.Triggers([new(Poe2QuestObjects.CedrusTownIntro, null, null, 210, 200, 0)])]);
        s.Handle(AreaGenerated, 0);
        byte[] call = InstanceGealPoe2.CallFunction(s.ServerObjectId(0), "intro_dialogue");
        Assert.True(Has(s.Tick(1), call));
        Assert.False(Has(s.Tick(2), call));
        Assert.Equal(1, s.ServerObjects[0].State("hug"));

        string[] all = ["CedrusElFirstGreeting", "CedrusIntroductionTownSeen", "CedrusIntroductionInterrogationSeen"];
        var descended = With(Poe2QuestObjects.HoodedMentorTownIntro, ["hide", "descend"], all);
        Assert.Equal((0, 1), (descended.State("hide"), descended.State("descend")));
        Assert.True(With(Poe2QuestObjects.HoodedMentorTownIntro, ["hide", "descend"]).UpdatesInPlace(descended, ["CedrusIntroductionTownSeen"]));
        all = [.. all, "CedrusIntroductionDirectionsGiven"];
        Assert.False(descended.UpdatesInPlace(descended.ForFlags(new HashSet<string>(all)), ["CedrusIntroductionDirectionsGiven"]));
        Assert.Equal(1, With(Poe2QuestObjects.HoodedMentorTownIntro, ["hide", "descend"], all).State("hide"));
        Assert.Equal(1, With(Poe2QuestObjects.CedrusTownIntro, ["hug", "sin_descend", "walk"], all).State("walk"));
        Assert.Equal(0, With(Poe2QuestObjects.CedrusTown, ["hide"], all).State("hide"));
        Assert.Contains("CedrusIntroductionDirectionsGiven", Session(["CedrusIntroductionInterrogationSeen"], []).QuestFlags);
    }

    [Fact]
    public void A_dialogue_forced_by_type_path_is_read()
    {
        Assert.Equal("CedrusTownIntro", Poe2QuestTriggers.ForcedNpc("Delay( 0.1, {triggerer.ForceInteractWithNPC( 'Metadata/NPC/Four_Act5/CedrusTownIntro' );});"));
        Assert.Equal("UnaHoodedOneInjured", Poe2QuestTriggers.ForcedNpc("ForceInteractWithNPC( globals.una_injured );"));
    }

    // ---- Act 5's summon points ----

    [Theory]
    [InlineData(Poe2QuestObjects.SummonCedrusPlaza, "CedrusPlazaOfPatrons", "SummonedCedrusPlazaOfPatrons")]
    [InlineData(Poe2QuestObjects.SummonCedrusEstates, "CedrusEstates", "CedrusSummonedEstates")]
    [InlineData(Poe2QuestObjects.SummonCedrusCradle, "CedrusCradleOfTheNine", "SummonedCedrusCradleOfTheNine")]
    public void A_summon_point_brings_a_Cedrus_who_can_be_spoken_to(string point, string npc, string flag)
    {
        var placed = Assert.Single(Poe2QuestObjects.SummonedAllies([new(point, null, null, 210, 200, 0)]));
        Assert.EndsWith("/" + npc, placed.Type);
        var type = Type(point, ["Positioned", "BaseEvents", "Animated", "MinimapIcon", "InteractionAction", "StateMachine"], "activated", "visible");
        type = type with { SharedStates = [type.SharedStates![0], [type.SharedStates[1][0], JsonSerializer.SerializeToElement(1)]] };
        ServerObjectPoe2[] room = [Poe2ServerObjects.Of(type, 210, 200), Poe2ServerObjects.Of(Type(placed.Type, Npc, "spawned"), 210, 200)];
        var s = Session([], room);
        s.Handle(AreaGenerated, 0);
        s.Tick(0);
        Assert.False(s.ServerObjects[1].Present(new HashSet<string>()));
        s.Handle(Click(s.ServerObjectId(0)), 0.1);
        s.Handle(InstanceCombatPoe2Tests.Release, 0.1);
        for (double t = 0.1; t < 4; t += 0.05) s.Tick(t);
        Assert.Contains(flag, s.QuestFlags);
        Assert.Equal((2, (byte)2), (s.ServerObjects[1].State("spawned"), s.ServerObjects[1].TransitionState));
        Assert.True(s.ServerObjects[1].Present(new HashSet<string>()));
        var again = Session([flag], room);   // he stays for a later visit
        Assert.Equal(2, again.ServerObjects[1].State("spawned"));
    }

    [Fact]
    public void The_Pantheons_summon_shows_the_two_and_Innocence_waits_until_he_is_met()
    {
        string[] states = ["spawned", "targetable", "free", "portal"];
        Assert.Equal(1, With(Poe2QuestObjects.CedrusPantheon, states, "CedrusHoodedMentorSummonedEternalPantheon").State("spawned"));
        Assert.Equal(1, With(Poe2QuestObjects.HoodedMentorPantheon, states, "CedrusHoodedMentorSummonedEternalPantheon").State("spawned"));
        var waiting = With(Poe2QuestObjects.InnocenceTemple, states);
        var met = waiting.ForFlags(new HashSet<string> { "Act5PantheonSpeakToInnocence" });
        Assert.Equal((0, 1), (waiting.State("targetable"), met.State("targetable")));
        Assert.True(waiting.UpdatesInPlace(met, ["Act5PantheonSpeakToInnocence"]));
        Assert.True(Poe2QuestObjects.IsUseObject(Poe2QuestObjects.SummonPantheon));
    }

    // ---- The High Templar's Estate ----

    [Fact]
    public void A_bust_stands_at_one_marker_of_its_quarter_is_taken_and_put_on_its_plinth()
    {
        Poe2Areas.PlacedObject At(int x) => new(Poe2QuestObjects.BustQuarters[0], null, null, x, 200, 0);
        var bust = Assert.Single(Poe2QuestObjects.SummonedAllies([At(210), At(400), At(600)]));
        Assert.Equal((Poe2QuestObjects.Bust(1), 210), (bust.Type, bust.X));

        string[] parts = ["Positioned", "BaseEvents", "Animated", "StateMachine", "MinimapIcon", "InteractionAction"];
        ServerObjectPoe2[] room = [Poe2ServerObjects.Of(Type(bust.Type, parts, "open"), 210, 200), Poe2ServerObjects.Of(Type(Poe2QuestObjects.Plinth(1), parts, "activated"), 212, 200)];
        var s = Session([], room);
        s.Handle(AreaGenerated, 0);
        s.Tick(0);
        void Use(int i, double at)
        {
            s.Handle(Click(s.ServerObjectId(i)), at);
            s.Handle(InstanceCombatPoe2Tests.Release, at);
            for (double t = at; t < at + 3; t += 0.05) s.Tick(t);
        }
        Use(1, 0.1);
        Assert.DoesNotContain("DominusBustUsed1", s.QuestFlags);   // nothing to place yet
        Use(0, 4);
        Assert.Contains("DominusBustHeld1", s.QuestFlags);
        Assert.Contains("DominusBustsHeldOrPlacedTotal1", s.QuestFlags);
        Assert.DoesNotContain("DominusBustsHeldOrPlacedTotal2", s.QuestFlags);
        Use(1, 8);
        Assert.Contains("DominusBustUsed1", s.QuestFlags);
        Assert.Equal((1, 1), (s.ServerObjects[0].State("open"), s.ServerObjects[1].State("activated")));
    }

    // ---- Act 6's dreams ----

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void A_dreams_cocoon_frees_its_sleeper_who_leaves_after_the_talk(int k)
    {
        var d = Poe2QuestObjects.Dreams[k];
        var cocoon = Type(d.Cocoon, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "StateMachine"], "activated", "usable");
        var s = Session([d.KilledFlag], [Poe2ServerObjects.Of(cocoon, 210, 200)]);
        s.Handle(AreaGenerated, 0);
        s.Tick(0);
        Assert.Equal((0, 1), (s.ServerObjects[0].State("activated"), s.ServerObjects[0].State("usable")));
        s.Handle(Click(s.ServerObjectId(0)), 0.1);
        s.Handle(InstanceCombatPoe2Tests.Release, 0.1);
        for (double t = 0.1; t < 3; t += 0.05) s.Tick(t);
        Assert.Contains(d.RescuedFlag, s.QuestFlags);
        Assert.Contains("A6NightmareNPCsRescued1", s.QuestFlags);
        Assert.DoesNotContain("A6NightmareNPCsRescued", s.QuestFlags);
        Assert.Equal(1, s.ServerObjects[0].State("activated"));

        var freed = With(d.Freed, ["cocoon", "talk_complete"], d.RescuedFlag);
        Assert.Equal(0, freed.State("cocoon"));
        var gone = freed.ForFlags(new HashSet<string> { d.RescuedFlag, d.TalkFlag });
        Assert.Equal(1, gone.State("talk_complete"));
        Assert.False(freed.UpdatesInPlace(gone, [d.TalkFlag]));
        Assert.Equal(0, With(d.HoodedMentor, ["hidden", "talk_complete"], d.RescuedFlag).State("hidden"));
    }

    [Theory]
    [InlineData("G6_2", "6_2", "Metadata/Monsters/Asala/AsalaDreamBoss")]
    [InlineData("G6_3", "6_3", "Metadata/Monsters/Doryani/DoryaniDreamVersion/DreamDoryani")]
    [InlineData("G6_4", "6_4", "Metadata/Monsters/KaruiJadePalaceBoss/TavakaiDreamBoss")]
    public void The_way_out_of_a_dreams_arena_opens_with_its_bosss_death(string area, string folder, string boss)
    {
        var way = Poe2ScriptedWays.Opened(area, new($"Metadata/Terrain/Gallows/Act6/{folder}/Objects/BossExitTeleport", null, null, 1621, 4696, 0, Way: "teleport2", Scripted: true));
        Assert.Equal((false, null, boss), (way.Scripted, way.OpenFlag, way.OpenedBy));
    }

    [Fact]
    public void All_three_sleepers_send_the_player_back_to_the_Hooded_One()
    {
        var all = Poe2QuestObjects.Dreams.Select(d => d.RescuedFlag).ToHashSet();
        Assert.Equal(["A6NightmareNPCsRescued1", "A6NightmareNPCsRescued2", "A6NightmareNPCsRescued3", "A6NightmareNPCsRescued"], Poe2QuestTriggers.Implied(all));
    }

    [Fact]
    public void The_Expanses_Hooded_One_has_a_step_for_the_first_meeting_and_one_for_the_return()
    {
        var steps = Poe2QuestMarkers.Triggers([new(Poe2QuestObjects.HoodedMentorExpanse, null, null, 1027, 975, 0)]).ToList();
        Assert.Equal(["Act6HoodedMentorSummonedPathOfExile", "A6CorruptedExpanseHoodedMentorOpenOrianasDreamSeen"], steps.SelectMany(t => t.Sets));
        Assert.Equal(["A6NightmareNPCsRescued"], steps[1].Requires);
    }

    [Fact]
    public void The_dreams_barrier_counts_for_one_visit_and_the_Hooded_One_comes_when_the_sleeper_is_seen()
    {
        Assert.DoesNotContain("DreamBarrierActivatedJustNow", Session(["DreamBarrierActivatedJustNow"], []).QuestFlags);
        var hidden = With(Poe2QuestObjects.HoodedMentorCocoon, ["show", "hide"]);
        var comes = hidden.ForFlags(new HashSet<string> { "TavakaiCocoonSeen" });
        Assert.Equal((0, 1), (hidden.State("show"), comes.State("show")));
        Assert.True(hidden.UpdatesInPlace(comes, ["TavakaiCocoonSeen"]));
        Assert.Equal(3, With(Poe2QuestObjects.HoodedMentorCocoon, ["show", "hide"], "TavakaiCocoonSeen", "A6HoodedOneFirstDreamSeen").State("show"));
    }

    // ---- The Cradle of the Nine ----

    static readonly string[] Npc = ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "StateMachine", "Transitionable"];
    static readonly Poe2ServerObjects.ObjectType Sarcophagus = Type(Poe2QuestObjects.CradleSarcophagus,
        ["Positioned", "BaseEvents", "Animated", "MinimapIcon", "InteractionAction", "StateMachine"], "active");
    static readonly Poe2ServerObjects.ObjectType Innocence = Type(Poe2QuestObjects.InnocenceCradle, Npc, "spawned", "targetable", "transfer", "portal");
    static readonly Poe2ServerObjects.ObjectType HoodedOne = Type(Poe2QuestObjects.HoodedMentorCradle, Npc, "spawned", "targetable", "transfer", "portal");

    [Fact]
    public void The_ceremony_is_found_at_the_opening_and_witnessed_when_its_animation_has_ended()
    {
        var triggers = Poe2QuestMarkers.Triggers([new("Metadata/Terrain/Gallows/Act5/5_13/Objects/CradleCutsceneController", null, null, 210, 200, 0)]).ToList();
        var s = Session([], [], triggers);
        s.Handle(AreaGenerated, 0);
        s.Tick(1);
        Assert.Contains("Act5CradleFoundCeremony", s.QuestFlags);
        s.Tick(1 + Poe2QuestObjects.CeremonySeconds - 0.1);
        Assert.DoesNotContain("Act5CradleWitnessCeremony", s.QuestFlags);
        s.Tick(1 + Poe2QuestObjects.CeremonySeconds + 0.1);
        Assert.Contains("Act5CradleWitnessCeremony", s.QuestFlags);
    }

    [Fact]
    public void The_ceremonys_cast_plays_it_in_place()
    {
        foreach (string id in Poe2QuestObjects.CeremonyCast)
        {
            var type = Type(id, ["Positioned", "Animated", "BaseEvents", "StateMachine"], "choosing_sequence") with
                { QuestFlagStates = [[JsonSerializer.SerializeToElement("choosing_sequence"), JsonSerializer.SerializeToElement(1), JsonSerializer.SerializeToElement("Act5CradleFoundCeremony")]] };
            var o = Poe2ServerObjects.Of(type, 210, 200);
            var after = o.ForFlags(new HashSet<string> { "Act5CradleFoundCeremony" });
            Assert.Equal(1, after.State("choosing_sequence"));
            Assert.True(o.UpdatesInPlace(after, ["Act5CradleFoundCeremony"]));
        }
    }

    [Fact]
    public void The_sarcophagus_waits_for_Paulius_and_brings_Innocence_and_the_Hooded_One()
    {
        ServerObjectPoe2[] room = [Poe2ServerObjects.Of(Sarcophagus, 210, 200), Poe2ServerObjects.Of(Innocence, 215, 210), Poe2ServerObjects.Of(HoodedOne, 220, 210)];
        var early = Session([], room);
        early.Handle(AreaGenerated, 0);
        early.Handle(Click(early.ServerObjectId(0)), 0.1);
        early.Handle(InstanceCombatPoe2Tests.Release, 0.1);
        early.Tick(3);
        Assert.Equal(0, early.ServerObjects[0].State("active"));
        Assert.DoesNotContain("Act5CradleSarcophagusInteracted", early.QuestFlags);

        var s = Session(["CradleOfTheNineBossDefeatedJustNow"], room);
        Assert.Equal(1, s.ServerObjects[0].State("active"));
        s.Handle(AreaGenerated, 0);
        s.Tick(0);
        var hidden = s.ServerObjects[1];
        uint id = s.ServerObjectId(1);
        List<byte[]> sent = [.. s.Handle(Click(s.ServerObjectId(0)), 0.1)];
        s.Handle(InstanceCombatPoe2Tests.Release, 0.1);
        for (double t = 0.1; t < 3; t += 0.05) sent.AddRange(s.Tick(t));

        Assert.Contains("Act5CradleSarcophagusInteracted", s.QuestFlags);
        Assert.Equal(2, s.ServerObjects[0].State("active"));
        Assert.Equal((2, 1), (s.ServerObjects[1].State("spawned"), s.ServerObjects[1].State("targetable")));
        Assert.Equal(2, s.ServerObjects[2].State("spawned"));
        // The entrance is spawned 1's event, the icons are 2's: both reach the client, on the same object.
        var machine = (byte)hidden.ComponentIndex("StateMachine");
        Assert.True(Has(sent, InstanceProgressionPoe2.ComponentUpdate(id, machine, hidden.WithState("spawned", 1).StateMachineData())));
        Assert.True(Has(sent, InstanceProgressionPoe2.ComponentUpdate(id, machine, s.ServerObjects[1].StateMachineData())));
        Assert.False(Has(sent, InstanceProtocolPoe2.RemoveObject(id)));
    }

    [Fact]
    public void Innocences_talk_starts_the_transfer_and_the_Hooded_Ones_ends_it()
    {
        var talked = new HashSet<string> { "Act5CradleSarcophagusInteracted", "Act5CradleInnocenceTalkSeen" };
        var done = new HashSet<string>(talked) { "Act5CradleSequenceComplete" };
        foreach (var type in new[] { Innocence, HoodedOne })
        {
            var before = Poe2ServerObjects.Of(type, 210, 200).ForFlags(new HashSet<string> { "Act5CradleSarcophagusInteracted" });
            var during = before.ForFlags(talked);
            Assert.Equal((1, 0), (during.State("transfer"), during.State("portal")));
            Assert.True(before.UpdatesInPlace(during, ["Act5CradleInnocenceTalkSeen"]));
            Assert.Equal(1, during.ForFlags(done).State("portal"));
            Assert.True(during.UpdatesInPlace(during.ForFlags(done), ["Act5CradleSequenceComplete"]));
        }
        Assert.Contains("Act5CradleTransferSeen", Poe2LaterQuests.WithImplied(["Act5CradleSequenceComplete"]));
        Assert.Contains("Act5CradleWitnessCeremony", Poe2LaterQuests.WithImplied(["CradleEssieSeen"]));
    }

    // ---- After Lumerius ----

    [Fact]
    public void The_Hooded_One_comes_to_the_arena_when_Lumerius_has_fallen()
    {
        var npc = Assert.Single(Poe2QuestObjects.SummonedAllies([new("Metadata/Terrain/Gallows/Act5/5_16/Objects/ArenaMiddle", null, null, 2656, 2794, 0)]));
        Assert.Equal((Poe2QuestObjects.HoodedMentorLumerius, 2656, 2794), (npc.Type, npc.X, npc.Y));

        var s = Session([], [Poe2ServerObjects.Of(Type(Poe2QuestObjects.HoodedMentorLumerius, Npc, "spawned"), 210, 200)],
            [new(200, 200, 5, ["Fought"], [], ["Act5BossDefeatedJustNow"]), new(200, 200, 5, [], [], ["Fought"])]);
        s.Handle(AreaGenerated, 0);
        uint id = s.ServerObjectId(0);
        byte[] create = InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(s.ServerObjects[0].CreationPath), []);
        bool Created(IEnumerable<byte[]> sent) => sent.Any(m => m.AsSpan().StartsWith(create.AsSpan(0, 10)));
        Assert.False(s.ServerObjects[0].Present(s.QuestFlags));
        Assert.False(Created(s.Tick(1)));
        Assert.True(Created(s.Tick(2)));
        Assert.Contains("Act5HoodedMentorSummonedLumerius", s.QuestFlags);
        Assert.Equal(2, s.ServerObjects[0].State("spawned"));
        Assert.False(s.ServerObjects[0].Present(new HashSet<string>(s.QuestFlags) { "Visited-G6_Town" }));
    }

    // ---- After the Beast ----

    [Fact]
    public void A_click_on_the_Hooded_One_after_the_Beast_ends_on_the_beach_with_Doryani()
    {
        Poe2Areas.PlacedObject middle = new("Metadata/MiscellaneousObjects/ArenaMiddle2", null, null, 9329, 1432, 0);
        Assert.Empty(Poe2QuestObjects.SummonedAllies([middle]));
        Assert.Equal(Poe2QuestObjects.HoodedMentorBeast, Assert.Single(Poe2QuestObjects.SummonedAllies(
            [middle, new("Metadata/Terrain/Gallows/Act6/6_6_2/Objects/SinDeathCameraController", null, null, 9336, 1506, 0)])).Type);

        string[] npc = ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "StateMachine"];
        var hooded = Type(Poe2QuestObjects.HoodedMentorBeast, npc, "spawned") with { Talk = [new NpcTalk(0, "Quests", Requires: ["NEVER_SET"],
            Script: "triggerer.FinishNPCChat(); DirtyStateMachine(); CallOnClientForPlayer( triggerer, StabSequence ); Delay( 31.2, (){ triggerer.MovePlayerToTelepad( 10 ); } );")] };
        ServerObjectPoe2[] objects = [Poe2ServerObjects.Of(hooded, 210, 200), Poe2ServerObjects.Of(Type(Poe2QuestObjects.DoryaniAtBeach, npc, "introseen") with
            { QuestFlagStates = [[JsonSerializer.SerializeToElement("introseen"), JsonSerializer.SerializeToElement(1), JsonSerializer.SerializeToElement("A6BeastFinalCinematicSeen")]] }, 600, 600)];
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10, levelStarts: [0, 1, 2],
            serverObjects: objects, questFlags: ["Act6BeastKilledJustNow"], area: Poe2Areas.ById("G1_town"))
            { LaterActsTravel = true, Telepads = new Dictionary<int, (int X, int Y)> { [10] = (590, 590) } };
        s.Handle(AreaGenerated, 0);
        s.Tick(0);
        List<byte[]> sent = [.. s.Handle(Click(s.ServerObjectId(0)), 0.1)];
        s.Handle(InstanceCombatPoe2Tests.Release, 0.1);
        for (double t = 0.1; t < 3; t += 0.05) sent.AddRange(s.Tick(t));
        Assert.True(Has(sent, InstanceGealPoe2.CallFunction(s.ServerObjectId(0), "StabSequence")));
        Assert.Contains("A6HoodedOneWeaponUsed", s.QuestFlags);

        s.Tick(31);
        Assert.DoesNotContain("A6BeastMovedToBeach", s.QuestFlags);
        var moved = s.Tick(35).ToList();
        Assert.Contains("A6BeastMovedToBeach", s.QuestFlags);
        Assert.True(Has(moved, InstanceGealPoe2.CallFunction(s.ServerObjectId(1), "WakeUp")));
        Assert.Equal((590, 590), s.Walk.Cell(35));
        Assert.DoesNotContain("A6BeastFinalCinematicSeen", s.QuestFlags);
        s.Tick(48);
        Assert.Contains("A6BeastFinalCinematicSeen", s.QuestFlags);
        Assert.Equal(1, s.ServerObjects[1].State("introseen"));
    }

    [Fact]
    public void The_way_to_the_Ziggurat_Refuge_opens_when_Doryani_has_been_spoken_to()
    {
        var way = Poe2ScriptedWays.Opened("G6_6_2", new("Metadata/Terrain/Gallows/Act6/6_6_2/EndgameTransition/Objects/AreaTransitionEndgameTown",
            null, null, 11452, 1106, 0, Way: "entrance2", Scripted: true));
        Assert.Equal((false, "A6BeastDoryaniSpokenTo"), (way.Scripted, way.OpenFlag));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]    // the endgame is not served: no way to it
    [InlineData(true, false, true)]    // the option is not offered yet
    [InlineData(true, true, false)]    // Game_POE2_QUEST_TRAVEL=0
    public void Doryanis_Travel_to_Utzaal_takes_the_way_to_the_Ziggurat_Refuge(bool served, bool spoken, bool travels)
    {
        // server-objects-later.json, DoryaniEndgameTransition 1.
        const ushort refuge = 0x4a01;
        var doryani = Type(Poe2QuestObjects.DoryaniAtBeach, ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "StateMachine"], "introseen") with
        {
            Talk = [new NpcTalk(1, "Quests", Requires: ["A6BeastDoryaniSpokenTo"], Script: "globals.endgame_transition.TriggerInteraction( triggerer );",
                Sets: ["TravelledToEGZiggurat"], Text: "Travel to Utzaal")],
        };
        var way = new AreaTransitionObjectPoe2(400, 400, refuge, OpenFlag: Poe2ScriptedWays.EndgameWayFlag);
        var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10, levelStarts: [0, 1, 2],
            serverObjects: [Poe2ServerObjects.Of(doryani, 210, 200)], exits: served ? [way] : [], questFlags: spoken ? ["A6BeastDoryaniSpokenTo"] : [],
            area: new("G6_6_2", 0x4a00, 64, [], Act: 6)) { LaterActsTravel = true, QuestTravel = travels };
        s.Handle(AreaGenerated, 0);
        s.Handle(Click(s.ServerObjectId(0)), 0);
        s.Handle(InstanceCombatPoe2Tests.Release, 0);
        s.Tick(2);
        Assert.Equal(s.ServerObjectId(0), s.TalkingTo);

        var sent = s.Handle(Convert.FromHexString("00A10001"), 2);
        bool leaves = served && spoken && travels;
        Assert.Equal((leaves, leaves ? refuge : (ushort?)null), (Has(sent, InstanceProtocolPoe2.ChangeArea(refuge)), s.LeavingTo));
        Assert.Equal(leaves ? way : null, s.LeavingBy);          // its landing place is the way's
        Assert.Equal(leaves, Has(sent, InstanceNpcsPoe2.Talk(0)));
        Assert.Equal(leaves, s.QuestFlags.Contains("TravelledToEGZiggurat"));
        Assert.Equal(spoken && !leaves, Has(sent, InstanceNpcsPoe2.Talk(s.ServerObjectId(0), 1)));   // it only talks
    }

    [Fact]
    public void A_scripts_telepad_and_its_delay_are_read()
    {
        Assert.Equal((10, 31.2), Poe2QuestTriggers.MoveToTelepad("a(); Delay( 31.2, (){ triggerer.MovePlayerToTelepad( 10 ); } );"));
        Assert.Equal((3, 0.0), Poe2QuestTriggers.MoveToTelepad("triggerer.MovePlayerToTelepad( 3 );"));
        Assert.Null(Poe2QuestTriggers.MoveToTelepad("triggerer.FinishNPCChat();"));
    }
}
