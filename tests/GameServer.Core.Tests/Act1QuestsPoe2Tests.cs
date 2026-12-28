using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Wave 97, the Act 1 quest audit: the NPCs' "met" flags and Renly's move to the forge, the rewards' tiered
/// uncut gems, gold and choices, quest items handed over, the end-of-act scripts (EnableWaypoint, AreaTransitionTo),
/// ForceInteractWithNPC, and the quest table's new sections.</summary>
public class Act1QuestsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    [Theory]
    [InlineData(0xfed3, 1, 2)]
    [InlineData(0x818b, 1, 2)]
    [InlineData(0x818b, 2, 2)]
    [InlineData(0x818b, 7, 7)]
    [InlineData(0xcdd8, 1, 3)]
    [InlineData(0xcdd8, 7, 7)]
    [InlineData(0x0f14, 1, 1)]
    public void Campaign_seeds_only_change_known_bad_defaults(ushort area, uint seed, uint expected) =>
        Assert.Equal(expected, Poe2Areas.CampaignSeed(area, seed));

    [Fact]
    public void Campaign_login_keeps_unfinished_Riverbank_visits_and_respects_camp_progress()
    {
        var fresh = new Character(Guid.NewGuid(), Guid.NewGuid(), "Exile", CharacterClass.Warrior,
            1, "Standard", AccountService.StartingArea, default, default);
        Assert.Equal(((ushort)0x0f14, 0u), Poe2Areas.LoginArea(fresh));
        Assert.Equal(((ushort)0x0f14, 0u), Poe2Areas.LoginArea(fresh with { Level = 2, QuestFlags = ["Visited-G1_1", "MillerSeen"] }));
        Assert.Equal(((ushort)0x3f70, 0u), Poe2Areas.LoginArea(fresh with { QuestFlags = ["MillerDefeated"] }));
        Assert.Equal(((ushort)0x3f70, 0u), Poe2Areas.LoginArea(fresh with { QuestFlags = ["Visited-G1_town"] }));
        Assert.Equal(((ushort)0x3f70, 0u), Poe2Areas.LoginArea(fresh with { LastTown = "G1_town" }));
        Assert.Equal(((ushort)0x3f70, 0u), Poe2Areas.LoginArea(fresh with { Waypoints = ["G1_town"] }));
        Assert.Equal(((ushort)0x3f70, 0u), Poe2Areas.LoginArea(null));
    }

    [Theory]
    [InlineData((ushort)0xfed3, 3117172586u)]
    [InlineData((ushort)0x0f14, 1u)]
    [InlineData((ushort)0x1234, 7u)]   // a later act's: only the Gateway knows those
    public void Campaign_login_returns_to_the_area_left_with_its_seed(ushort hash, uint seed)
    {
        var left = new Character(Guid.NewGuid(), Guid.NewGuid(), "Exile", CharacterClass.Warrior, 1, "Standard",
            AccountService.StartingArea, default, default) { QuestFlags = ["MillerDefeated"], Poe2LastArea = new(hash, seed) };

        Assert.Equal((hash, seed), Poe2Areas.LoginArea(left));
    }

    [Fact]
    public void Riverbank_upgrades_a_visit_once_and_resends_the_tracker_on_reconnect()
    {
        var quests = new Poe2Quests(["Visited-G1_1", "SamuelDyingWords", "MillerSeen"], []);
        var saves = new List<string[]>();
        InstanceSessionPoe2 Enter(string[] flags) => new(new(200, 200, 100), quests: quests, area: Poe2Areas.ById("G1_1"),
            questFlags: flags, onQuestFlags: value => saves.Add(value.ToArray()));
        var first = Enter(["Visited-G1_1"]);
        var again = Enter(Assert.Single(saves));
        foreach (var session in new[] { first, again })
            Assert.Contains(session.Handle(AreaGenerated, 0), m => m.SequenceEqual(InstanceQuestsPoe2.PlayerQuestFlags(session.PlayerId, [0, 1])));
        Assert.DoesNotContain("SamuelDyingWords", Enter(["Visited-G1_1", "MillerSeen"]).QuestFlags);
        Assert.Single(saves);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Campaign_exit_requires_the_Miller_kill(bool defeated)
    {
        var session = new InstanceSessionPoe2(new(200, 200, 100), walkSpeed: 10, area: Poe2Areas.ById("G1_1"),
            exits: [new(220, 200, 0x3f70)], questFlags: defeated ? ["MillerDefeated"] : []) { RequireMiller = true };
        session.Handle(AreaGenerated, 0);
        session.Tick(0);
        session.Handle(Convert.FromHexString($"{InstanceSkillsPoe2.UseSkillId:X4}002000C2660408FF08{session.ExitId(0):X8}000000DC000000C8"), 0);
        session.Tick(2);
        Assert.Equal(defeated, session.LeavingTo == 0x3f70);
        Assert.Equal(defeated, session.QuestFlags.Contains("MillerDefeated"));
    }

    static readonly byte[] Goodbye = Convert.FromHexString("00A400");
    static byte[] Option(int index) => Convert.FromHexString("00A100" + index.ToString("X2"));
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");

    static readonly string[] NpcComponents =
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"];

    const string UncutSupport = "Metadata/Items/Gems/SupportGemUncut", UncutSupport1 = "Metadata/Items/Gems/SupportGemUncut1",
        UncutSupport2 = "Metadata/Items/Gems/SupportGemUncut2", UncutSkill = "Metadata/Items/Gems/SkillGemUncut",
        Lute = "Metadata/Items/QuestItems/Gallows/Act1/Lute", Ruby = "Metadata/Items/Flasks/FourCharm8", Topaz = "Metadata/Items/Flasks/FourCharm10";

    static Poe2Items.ItemType Type(string id, uint hash, int drop = 1, string[]? components = null) =>
        new(id, (int)(hash & 0xffff), id[(id.LastIndexOf('/') + 1)..], hash, 1, 1, drop, 1, components ?? ["Base", "Usable", "Stack"]);

    static readonly Dictionary<string, Poe2Items.ItemType> Types = new()
    {
        [UncutSupport] = Type(UncutSupport, 0x1000),
        [UncutSupport1] = Type(UncutSupport1, 0x1001, 1),
        [UncutSupport2] = Type(UncutSupport2, 0x1002, 16),
        [UncutSkill] = Type(UncutSkill, 0x2000),
        [Lute] = Type(Lute, 0x3000, 1, ["Base", "Quest"]),
        [Ruby] = Type(Ruby, 0x4000, 1, ["Base"]),
        [Topaz] = Type(Topaz, 0x4002, 1, ["Base"]),
    };

    static readonly Poe2Gems Gems = new([],
    [
        new(UncutSupport, 3814, "Uncut Support Gem", 0x1000, 0, Poe2Gems.SupportKind),
        new(UncutSupport1, 4922, "Uncut Support Gem (Level 1)", 0x1001, 1, Poe2Gems.SupportKind),
        new(UncutSupport2, 4923, "Uncut Support Gem (Level 2)", 0x1002, 2, Poe2Gems.SupportKind),
    ]);

    static readonly string[] Flags =
    [
        "Visited-G1_town", "Met-Renly", "Met-Una", "MillerDefeated", "MudBurrowerQuestCompleted", "MudBurrowerQuestRewardTaken",
        "MudBurrowerQuestRewardSeen", "OminousAltarsQuestRewardTaken", "CanopyQuestRewardSeen", "UnaLuteQuestHaveLute",
        "UnaLuteQuestDeliveredLute", "HoodedOneEndOfActGossipSeen", "Visited-G2_1", "IronCountKilled",
    ];

    static readonly Poe2Quests Quests = new(Flags,
        [new("G1_town", 0x3f70, 1, true), new("G2_1", 0xf9cf, 2, false)],
        new Dictionary<string, string[]> { ["G1_town"] = ["Visited-G1_town"] },
        questItems: new Dictionary<string, Poe2Quests.QuestItem> { [Lute] = new("UnaLuteQuestHaveLute", "UnaLuteQuestDeliveredLute") },
        offers:
        [
            new("MudBurrower", "MudBurrowerQuestRewardTaken", [(UncutSupport, 4, 1)], Gold: 100),
            new("TheOutcast", "OminousAltarsQuestRewardTaken", [(Ruby, 11, 1), ("Metadata/Items/Flasks/FourCharm9", 11, 1), (Topaz, 11, 1)]),
        ],
        metFlags: new Dictionary<int, string> { [275] = "Met-Renly", [277] = "Met-Renly", [283] = "Met-Una" });

    // server-objects.json's Renly, RenlyIntro (options taken from Renly's, Poe2ServerObjects.WithBaseTalks) and Una.
    static readonly Poe2ServerObjects.ObjectType RenlyType = new("Metadata/NPC/Four_Act1/Renly", NpcComponents,
        Talk:
        [
            new(0, "Gossip", Start: ["RenlyIntroduced"], Finish: "RenlyIntroduced"),
            new(18, "QuestReward", Requires: ["MudBurrowerQuestCompleted"], Excludes: ["MudBurrowerQuestRewardTaken"],
                Start: ["MudBurrowerQuestRewardSeen"], Offer: "MudBurrower"),
            new(17, "QuestReward", Excludes: ["OminousAltarsQuestRewardTaken"], Start: ["CanopyQuestRewardSeen"], Offer: "TheOutcast"),
        ], NpcRow: 275);

    static readonly Poe2ServerObjects.ObjectType RenlyIntroType = RenlyType with
    {
        Id = "Metadata/NPC/Four_Act1/RenlyIntro", NpcRow = 277,
        Components = ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"],
    };

    static readonly Poe2ServerObjects.ObjectType UnaType = new("Metadata/NPC/Four_Act1/Una", NpcComponents,
        Talk:
        [
            new(16, "Quests", Requires: ["UnaLuteQuestHaveLute"], Start: ["UnaLuteQuestDeliveredLute"], Finish: "UnaLuteQuestDeliveredLute",
                Script: "DirtyTransition();"),
        ], NpcRow: 283);

    static readonly Poe2ServerObjects.ObjectType HoodedType = new("Metadata/NPC/Four_Act1/HoodedMentor", NpcComponents,
        Talk:
        [
            new(8, "Quests", Requires: ["HoodedOneEndOfActGossipSeen"], Excludes: ["Visited-G2_1"],
                Script: "triggerer.EnableWaypoint(G2_1); triggerer.AreaTransitionTo(G2_1, false, 0.1); triggerer.FinishNPCChat();"),
        ], NpcRow: 279);

    static readonly Poe2ServerObjects.ObjectType InjuredType = new("Metadata/NPC/Four_Act1/HoodedMentorInjured", NpcComponents,
        Talk: [new(0, "Quests", Start: ["HoodedMentorWakeIntroduction"], Script: "triggerer.FinishNPCChat(); triggerer.ForceInteractWithNPC( globals.una_injured );")],
        NpcRow: 281);

    static readonly Poe2ServerObjects.ObjectType UnaInjuredType = new("Metadata/NPC/Four_Act1/UnaHoodedOneInjured", NpcComponents,
        Talk: [new(3, "Quests", Requires: ["HoodedMentorWakeIntroduction"], Start: ["UnaTheSeedSeen"])], NpcRow: 289);

    // Ids: the first server object is 0x1001.
    static InstanceSessionPoe2 Session(IEnumerable<string> flags, params Poe2ServerObjects.ObjectType[] types) =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            levelStarts: [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], itemTypes: Types, gemTable: Gems,
            serverObjects: [.. types.Select((t, i) => Poe2ServerObjects.Of(t, 210 + i, 200))],
            questFlags: flags, quests: Quests, area: Poe2Areas.ById("G1_town"));

    static void Open(InstanceSessionPoe2 session, uint npc)
    {
        session.Handle(AreaGenerated, 0);
        session.Handle(Click(npc), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        session.Tick(1);
    }

    [Fact]
    public void Renly_is_created_hidden_until_met_and_at_the_forge_after()
    {
        var unmet = Session([], RenlyType, RenlyIntroType);
        var met = Session(["Met-Renly"], RenlyType, RenlyIntroType);

        Assert.All(unmet.ServerObjects, o => Assert.Equal(1, o.TransitionState));
        Assert.All(met.ServerObjects, o => Assert.Equal(2, o.TransitionState));
    }

    [Fact]
    public void Closing_renlys_dialogue_at_the_gate_sets_met_renly_and_creates_him_again_at_the_forge()
    {
        var session = Session([], RenlyType, RenlyIntroType);
        Open(session, 0x1002);                       // RenlyIntro, at the camp gate
        session.Handle(Option(0), 2);
        Assert.DoesNotContain("Met-Renly", session.QuestFlags);
        session.Handle(Goodbye, 3);                  // back to the options

        var sent = session.Handle(Goodbye, 4);       // the dialogue ends

        Assert.Contains("Met-Renly", session.QuestFlags);
        Assert.Contains(InstanceNpcsPoe2.Talk(0), sent);
        // Both Renlys are created again, transitioned: the forge's shown, the gate's hidden.
        Assert.Contains(InstanceProtocolPoe2.RemoveObject(0x1001), sent);
        Assert.Contains(InstanceProtocolPoe2.RemoveObject(0x1002), sent);
        Assert.All(session.ServerObjects, o => Assert.Equal(2, o.TransitionState));
        Assert.Equal(1, sent.Count(m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(0x1002))));
    }

    [Fact]
    public void Treacherous_grounds_reward_is_the_tiered_uncut_support_gem_and_100_gold()
    {
        var session = Session(["MudBurrowerQuestCompleted", "Met-Renly"], RenlyType);
        Open(session, 0x1001);
        uint gold = session.Gold;

        var sent = session.Handle(Option(18), 2);

        // "Uncut Support Gem (iLv4)" (poe2db) is the Level 1 tier: Level 2 needs item level 16.
        var gem = Assert.Single(session.MainInventory);
        Assert.Equal(Types[UncutSupport1].Hash, gem.Item.TypeHash);
        Assert.Equal(4, gem.Item.ItemLevel);
        Assert.Equal(gold + 100, session.Gold);
        Assert.Contains(sent, m => m[1] == 0xde);
        Assert.Contains("MudBurrowerQuestRewardTaken", session.QuestFlags);
    }

    [Fact]
    public void An_offer_of_several_items_gives_the_first_and_closes()
    {
        var session = Session(["Met-Renly"], RenlyType);
        Open(session, 0x1001);

        session.Handle(Option(17), 2);

        var charm = Assert.Single(session.MainInventory);
        Assert.Equal(Types[Ruby].Hash, charm.Item.TypeHash);
        Assert.Contains("OminousAltarsQuestRewardTaken", session.QuestFlags);
        Assert.Empty(session.Handle(Option(17), 3));
    }

    [Fact]
    public void Delivering_the_lute_takes_it_from_the_inventory_and_gives_una_her_lute()
    {
        var lute = new SavedItem(Main, 0, 0, Types[Lute].Hash, 1);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            levelStarts: [0, 1, 2], itemTypes: Types, gemTable: Gems, items: [lute],
            serverObjects: [Poe2ServerObjects.Of(UnaType, 210, 200)], questFlags: ["UnaLuteQuestHaveLute"], quests: Quests,
            area: Poe2Areas.ById("G1_town"));
        Assert.Single(session.MainInventory);
        Assert.Equal(1, session.ServerObjects[0].TransitionState);
        Open(session, 0x1001);

        session.Handle(Option(16), 2);
        var sent = session.Handle(Goodbye, 3);       // the talk heard: its accepted flags

        Assert.Contains("UnaLuteQuestDeliveredLute", session.QuestFlags);
        Assert.DoesNotContain("UnaLuteQuestHaveLute", session.QuestFlags);
        Assert.Empty(session.MainInventory);
        Assert.Contains(sent, m => m[1] == 0xde);
        session.Handle(Goodbye, 4);
        Assert.Equal(2, session.ServerObjects[0].TransitionState);   // with her lute
    }

    static readonly uint Main = InstanceInventoriesPoe2.InventoryId(0);

    // Act 1 alone is served here; LaterActsPoe2Tests has the travel.
    [Fact]
    public void The_hooded_ones_travel_east_only_activates_the_vastiri_waypoint_while_act_two_is_not_served()
    {
        var session = Session(["HoodedOneEndOfActGossipSeen"], HoodedType);
        Open(session, 0x1001);
        var sent = session.Handle(Option(8), 2);
        Assert.Contains("G2_1", session.Waypoints);
        Assert.Contains(sent, m => m[1] == 0x5a);
        Assert.DoesNotContain(InstanceProtocolPoe2.ChangeArea(0xf9cf), sent);
        Assert.Null(session.LeavingTo);
        Assert.Contains("G2_1 is not served", session.TravelRefused);

        // Nor does its lit pin on the World panel.
        Assert.Empty(session.Handle(Convert.FromHexString("005B" + "00" + "F9CF" + "00001002" + "00"), 3));
        Assert.Null(session.LeavingTo);
    }

    [Fact]
    public void Force_interact_opens_the_named_npcs_dialogue()
    {
        var session = Session(["RingOfTheCountUsed"], InjuredType, UnaInjuredType);
        Open(session, 0x1001);

        var sent = session.Handle(Option(0), 2);

        Assert.Contains("HoodedMentorWakeIntroduction", session.QuestFlags);
        Assert.Equal(InstanceNpcsPoe2.Talk(0x1002), sent[^1]);
        Assert.Equal(0x1002u, session.TalkingTo);
        // Una's option now plays in her window.
        Assert.Contains(InstanceNpcsPoe2.Talk(0x1002, 3), session.Handle(Option(3), 3));
    }

    [Fact]
    public void The_triggers_parse_the_act_1_scripts()
    {
        const string travel = "triggerer.EnableWaypoint(G2_1); triggerer.AreaTransitionTo(G2_1, false, 0.1); triggerer.FinishNPCChat();";
        Assert.Equal(["G2_1"], Poe2QuestTriggers.EnabledWaypoints(travel));
        Assert.Equal("G2_1", Poe2QuestTriggers.AreaTransition(travel));
        Assert.Null(Poe2QuestTriggers.AreaTransition("triggerer.FinishNPCChat();"));
        Assert.Equal("UnaHoodedOneInjured", Poe2QuestTriggers.ForcedNpc("triggerer.FinishNPCChat(); triggerer.ForceInteractWithNPC( globals.una_injured );"));
        Assert.Equal("HoodedMentorInjured", Poe2QuestTriggers.ForcedNpc("triggerer.ForceInteractWithNPC( globals.hooded_one_injured );"));
        Assert.Equal(["MudBurrowerQuestSeenMudBurrower"], Poe2QuestTriggers.SeenFor(["MudBurrowerQuestDefeatedMudBurrower"]));
        Assert.Empty(Poe2QuestTriggers.SeenFor(["NoSuchFlag"]));
        Assert.Equal(["BitterGuyTransformationConversationHad"], Poe2QuestTriggers.SeenFor(["BitterGuyDestroyed"]));   // "End Lachlann's Suffering"
    }

    [Fact]
    public void The_journal_uses_present_and_missing_flags_in_order_without_advancing_the_quest()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """
                {"flags":["seen","done"],"definitions":{"test":{"row":0,"act":1,"name":"Test","questId":1,
                "states":[{"row":0,"order":3,"present":["seen"],"missing":[],"text":"later","message":""},
                          {"row":1,"order":2,"present":["seen"],"missing":["done"],"text":"now","message":""}]},
                "RenlysTools":{"row":5,"act":1,"name":"Finding the Forge","questId":5,
                "states":[{"row":57,"order":0,"present":[],"missing":[],"text":"complete","message":"","leaguePresent":[4026]},
                          {"row":58,"order":1,"present":["seen"],"missing":[],"text":"bring","message":"","leagueMissing":[4026]}]}}}
                """);
            var table = Poe2Quests.Load(path);
            var session = new InstanceSessionPoe2(new(200, 200, 100), quests: table, questFlags: ["seen"]);
            Assert.Equal("now", session.QuestStage("test")?.Text);
            Assert.DoesNotContain("done", session.QuestFlags);
            Assert.Equal("later", table.CurrentStage("test", new HashSet<string> { "seen", "done" })?.Text);
            Assert.Null(table.CurrentStage("test", new HashSet<string>()));
            // QuestStates' league flag conditions: complete only with the tools handed back (0xfba, CraftingBenchToolsUsed).
            Assert.Null(table.CurrentStage("RenlysTools", new HashSet<string>()));
            Assert.Equal("bring", table.CurrentStage("RenlysTools", new HashSet<string> { "seen" })?.Text);
            Assert.Equal("complete", table.CurrentStage("RenlysTools", new HashSet<string> { "seen", Poe2Benches.ToolsUsed })?.Text);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void The_quest_table_reads_the_offers_gold_and_the_npcs_met_flags()
    {
        string path = Path.Combine(Path.GetTempPath(), $"quests-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """
                {"flags":["A"],"waypoints":[],"areas":{},"passiveRewards":{},"questItems":{
                  "Lute":{"held":"UnaLuteQuestHaveLute","used":"UnaLuteQuestDeliveredLute","script":""}},
                 "rewardOffers":{"MudBurrower":{"taken":"MudBurrowerQuestRewardTaken","direct":false,"gold":100,
                   "rewards":[{"item":"Metadata/Items/Gems/SupportGemUncut","level":4,"stack":1}]},
                   "Old":{"taken":null,"rewards":[{"item":"X","level":1,"stack":1}]}},
                 "npcMetFlags":{"275":"Met-Renly","283":"Met-Una"}}
                """);
            var q = Poe2Quests.Load(path);
            Assert.Equal(100, q.Offer("MudBurrower")!.Gold);
            Assert.Equal(0, q.Offer("Old")!.Gold);
            Assert.Equal("Met-Renly", q.NpcMetFlag(275));
            Assert.Null(q.NpcMetFlag(1));
            Assert.Null(q.NpcMetFlag(null));
            Assert.Equal(["Lute"], q.QuestItemsUsedBy("UnaLuteQuestDeliveredLute"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void After_the_meeting_the_forge_renly_talks_and_the_gate_one_does_not()
    {
        ServerObjectPoe2[] At() => [Poe2ServerObjects.Of(RenlyType, 230, 200), Poe2ServerObjects.Of(RenlyIntroType, 205, 200)];
        InstanceSessionPoe2 Enter(IEnumerable<string> flags) => new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            levelStarts: [0, 1, 2], itemTypes: Types, gemTable: Gems, serverObjects: At(), questFlags: flags, quests: Quests, area: Poe2Areas.ById("G1_town"));
        void Click2(InstanceSessionPoe2 s, uint id, double at) { s.Handle(Click(id), at); s.Handle(InstanceCombatPoe2Tests.Release, at); s.Tick(at + 4); }
        var session = Enter([]);
        session.Handle(AreaGenerated, 0);
        Click2(session, 0x1002, 0);
        Assert.Equal(0x1002u, session.TalkingTo);
        session.Handle(Option(0), 4);
        session.Handle(Goodbye, 5);
        session.Handle(Goodbye, 6);
        Assert.Contains("Met-Renly", session.QuestFlags);
        var after = session;
        for (int visit = 0; visit < 2; visit++)
        {
            var (forge, gate) = (after.ServerObjects[0], after.ServerObjects[1]);
            Assert.Equal((2, 2), (forge.TransitionState, gate.TransitionState));
            double at = 10 * (visit + 1);
            Click2(after, 0x1002, at);
            uint stale = after.TalkingTo;
            after.Handle(Goodbye, at + 4.5);
            Click2(after, 0x1001, at + 5);
            Assert.Equal((0u, 0x1001u), (stale, after.TalkingTo));
            var again = Enter(after.QuestFlags);
            again.Handle(AreaGenerated, 0);
            after = again;
        }
    }

    [Fact]
    public void The_lute_is_found_wherever_it_lies_when_it_is_handed_over()
    {
        var other = Types.Values.First(t => t.Id != Lute && t.Width == 1 && t.Height == 1);
        var saves = new List<IReadOnlyList<SavedItem>>();
        InstanceSessionPoe2 Enter(IEnumerable<string> flags, IEnumerable<SavedItem> items) => new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            levelStarts: [0, 1, 2], itemTypes: Types, gemTable: Gems, items: items, onItems: saves.Add, serverObjects: [Poe2ServerObjects.Of(UnaType, 210, 200)],
            questFlags: flags, quests: Quests, area: Poe2Areas.ById("G1_town"));
        var session = Enter(["UnaLuteQuestHaveLute"], [new SavedItem(Main, 0, 0, Types[Lute].Hash, 1), new SavedItem(Main, 6, 0, other.Hash, 1)]);
        Open(session, 0x1001);
        void Move(uint hash, int x)
        {
            session.Handle(Convert.FromHexString($"002A00{Main:X8}{session.MainInventory.Single(e => e.Item.TypeHash == hash).Id:X8}000000"), 1);
            session.Handle(Convert.FromHexString($"002C00{Main:X8}{x:X8}00000000000000"), 1);
            Assert.Null(session.Held);
        }
        Move(Types[Lute].Hash, 9);
        Move(other.Hash, 0);
        session.Handle(Option(16), 2);
        session.Handle(Goodbye, 3);
        session.Handle(Goodbye, 4);
        for (int visit = 0; visit < 2; visit++)
        {
            Assert.Equal((other.Hash, 0), session.MainInventory.Select(e => (e.Item.TypeHash, (int)e.X)).Single());
            Assert.Single(session.QuestFlags, "UnaLuteQuestDeliveredLute");
            Assert.DoesNotContain("UnaLuteQuestHaveLute", session.QuestFlags);
            session = Enter(session.QuestFlags, saves[^1]);
        }
    }
}
