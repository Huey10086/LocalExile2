using GameServer.Core.Accounts;
using GameServer.Core.Protocol.Instance;
using GameServer.Core.World;

namespace GameServer.Core.Tests;

/// <summary>Wave 103, the Act 2 and Act 3 quest audit (Poe2LaterQuests): the quest bosses' seen and kill flags, the
/// items handed to Zarka, Shambrin and Oswald, the "held before" flags, Act 3's forced dialogues, Oswald's transition and
/// the flags entering an area grants. Everything runs only with the later acts (LaterActsTravel, Game_POE2_LATER_ACTS=1).</summary>
public class Act2And3QuestsPoe2Tests
{
    static readonly byte[] AreaGenerated = Convert.FromHexString("009A003533F5D53A64F181");
    static readonly byte[] Goodbye = Convert.FromHexString("00A400");
    static byte[] Option(int index) => Convert.FromHexString("00A100" + index.ToString("X2"));
    static byte[] Click(uint id) => Convert.FromHexString("01A5" + "00" + "2000C266" + "0400" + "FF" + "08" + id.ToString("X8") + "000000D2" + "000000C8");
    static readonly uint Main = InstanceInventoriesPoe2.InventoryId(0);

    static readonly string[] NpcComponents =
        ["Positioned", "Animated", "BaseEvents", "InteractionAction", "NPC", "MinimapIcon", "Transitionable", "StateMachine"];

    const string Ruby = "Metadata/Items/QuestItems/Gallows/Act2/EyeOfTheTitan", Hammer = "Metadata/Items/QuestItems/Gallows/Act3/VaalForgermasterHammer",
        Barya = "Metadata/Items/QuestItems/Sanctum/SanctumKeyQuest";

    static Poe2Items.ItemType Type(string id, uint hash) => new(id, (int)(hash & 0xffff), id[(id.LastIndexOf('/') + 1)..], hash, 1, 1, 1, 1, ["Base", "Quest"]);

    static readonly Dictionary<string, Poe2Items.ItemType> Types = new()
    {
        [Ruby] = Type(Ruby, 0x5000),
        [Hammer] = Type(Hammer, 0x5001),
        [Barya] = Type(Barya, 0x5002),
    };

    static readonly string[] Flags =
    [
        "FlameRubyHeld", "ZarkaA2RubyReceived", "EyeOfTheTitanUsed", "TreasureVaultHamerHeld", "TreasureVaultHamerDelivered",
        "SanctumIntroNewHaveQuestTexts", "SanctumKeyHeldBefore", "DoryaniSanctumConvoOneSeen", "AlvaSanctumConvoOneSeen",
        "OswaldG3IntroSeen", "Visited-G2_town", "Visited-G2_13", "Visited-G2_11", "MarakethMysticVastiriOutskirtsArduraCaravanUnlocked",
        "A2PerennialKingSlain", "HoodedOneRevealIntroduction", "HoodedOneRevealConfessionContinued", "HoodedOneA2Revealed",
        "VaalCrystalHeld", "G3_2_2EntranceOpened", "WaterLevelLowered",
        "InSandstormTown", "AncientGateKeyHeld", "SandstormHornUsed", "SandstormHornBeingUsed",
        "SanctumIntroZarkaAncientTrialSeen", "NEVER_SET", "Visited-G1_town", "Visited-G1_1", "MillerDefeated",
    ];

    static readonly Poe2Quests Quests = new(Flags, [],
        entered: new Dictionary<string, string[]>
        {
            ["G2_town"] = ["Visited-G2_town"], ["G2_13"] = ["Visited-G2_13"], ["G2_11"] = ["Visited-G2_11"], ["G2_1"] = ["Visited-G2_1"],
            ["G1_town"] = ["Visited-G1_town"], ["G1_1"] = ["Visited-G1_1"],
        },
        granted: new Dictionary<string, string[]>
        {
            // quests.json as quests.py wrote it (wave 97).
            ["G2_town"] = ["MarakethMysticVastiriOutskirtsArduraCaravanUnlocked", "Visited-G2_11", "Visited-G2_13"],
            ["G2_11"] = ["NEVER_SET"], ["G2_13"] = ["SanctumIntroZarkaAncientTrialSeen"], ["G2_1"] = ["TravelledToPlainsOfVastiri"],
            ["G1_town"] = ["MillerDefeated", "Visited-G1_1"],
        },
        questItems: new Dictionary<string, Poe2Quests.QuestItem>
        {
            [Ruby] = new("FlameRubyHeld", "EyeOfTheTitanUsed"),
            [Hammer] = new("TreasureVaultHamerHeld", null),
            [Barya] = new("SanctumIntroNewHaveQuestTexts", null),
        });

    static readonly Poe2Areas.Area G2Town = new("G2_town", 0x6a61, 32, ["G2_1", "G2_11", "G2_13", "G3_1"], Town: true, Act: 2);

    // NPCTalk rows of build 26744644 (MarakethMystic #4, OswaldZigguratEncampment #0 / #11, DoryaniPast #0's script on a
    // stand-in, AlvaSanctum #0).
    static readonly Poe2ServerObjects.ObjectType Zarka = new("Metadata/NPC/Four_Act2/MarakethMystic", NpcComponents,
        Talk: [new(4, "Quests", Requires: ["FlameRubyHeld"], Excludes: ["ZarkaA2RubyReceived"], Start: ["ZarkaA2RubyReceived"], Finish: "ZarkaA2RubyReceived")],
        NpcRow: 331);

    static readonly Poe2ServerObjects.ObjectType Oswald = new("Metadata/NPC/Four_Act3/OswaldZigguratEncampment", NpcComponents,
        Talk:
        [
            new(0, "Gossip", Excludes: ["OswaldG3IntroSeen"], Start: ["OswaldG3IntroSeen"], Finish: "OswaldG3IntroSeen",
                Script: "triggerer.FinishNPCChat(); triggerer.SetQuestFlag( OswaldG3IntroSeen ); DirtyTransition();"),
            new(11, "Quests", Requires: ["TreasureVaultHamerHeld"], Start: ["TreasureVaultHamerDelivered"], Finish: "TreasureVaultHamerDelivered",
                Script: "globals.craftingbenchthreetoone.DirtyTransition();"),
            new(12, "Quests", Requires: ["TreasureVaultBossDefeated"], Excludes: ["TreasureVaultHamerDelivered"],
                Start: ["TreasureVaultHamerDelivered"], Finish: "TreasureVaultHamerDelivered", Voiced: true, Text: "Forgemaster"),
        ], NpcRow: 403);

    static readonly Poe2ServerObjects.ObjectType DoryaniTalk = new("Metadata/NPC/Four_Act3/DoryaniStandIn", NpcComponents,
        Talk: [new(0, "Quests", Start: ["DoryaniSanctumConvoOneSeen"], Script: "triggerer.FinishNPCChat(); triggerer.ForceInteractWithNPC( globals.alva_chamber );")]);

    static readonly Poe2ServerObjects.ObjectType AlvaSanctum = new("Metadata/NPC/Four_Act3/AlvaSanctum", NpcComponents,
        Talk: [new(0, "Quests", Requires: ["DoryaniSanctumConvoOneSeen"], Start: ["AlvaSanctumConvoOneSeen"])], NpcRow: 459);

    // Rathbreaker as BossesAct2And3Poe2Tests serves him (bosses.py's shape; the rows are stand-ins).
    const string RathbreakerJson = """
        {"bosses": [
         {"id":"Metadata/Monsters/HyenaMonster/RathbreakerBoss","row":705,"name":"Rathbreaker","areas":[{"area":"G2_1","level":16}],
          "killFlag":"G2_1RathbreakerBossKilled","bar":true,"lifeMultiplier":203,"damageMultiplier":281,
          "skills":[{"effect":200,"id":"MeleeAtAnimationSpeedBoss","active":"melee","castMs":1000,"levels":[[1,900,950]]},{"effect":201,"id":"RathbreakerCharge","active":"drive_by_charge","castMs":1000,"levels":[[1,901,951]],"cooldownMs":8000},{"effect":202,"id":"GARathbreakerEnrageSlam","active":"geometry_attack","castMs":1000,"levels":[[1,902,952]],"cooldownMs":5000},{"effect":203,"id":"GARathbreakerChargeSlash","active":"geometry_attack","castMs":1000,"levels":[[1,903,953]]},{"effect":204,"id":"EGHyenaDogpileBig","active":"execute_geal","castMs":1433,"levels":[[1,904,954]]},{"effect":205,"id":"GTRathbreakerBossSpawnPack","active":"geometry_trigger","castMs":1000,"levels":[[1,905,955]]},{"effect":206,"id":"TCRathbreakerDrivebyCharge","active":"table_charge","castMs":1000,"levels":[[1,906,956]],"cooldownMs":8000},{"effect":207,"id":"GARathbreakerSpearRain","active":"geometry_attack","castMs":1000,"levels":[[1,907,957]]},{"effect":208,"id":"GTRathbreakerSpearRainCascade","active":"geometry_trigger","castMs":1000,"levels":[[1,908,958]]},{"effect":209,"id":"EAARathbreakerLacerateSlam","active":"empty_action_attack","castMs":1000,"levels":[[1,909,959]],"cooldownMs":15000},{"effect":210,"id":"GARathbreakerLacerateLeft","active":"geometry_attack","castMs":1000,"levels":[[1,910,960]]},{"effect":211,"id":"GARathbreakerSlam","active":"geometry_attack","castMs":1000,"levels":[[1,911,961]]},{"effect":212,"id":"GARathbreakerLacerateRight","active":"geometry_attack","castMs":1000,"levels":[[1,912,962]]}]}
        ]}
        """;

    static InstanceSessionPoe2 Session(bool later, IEnumerable<string> flags, IEnumerable<SavedItem>? items, params Poe2ServerObjects.ObjectType[] types) =>
        new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            levelStarts: [0, 1, 2], itemTypes: Types, items: items,
            serverObjects: [.. types.Select((t, i) => Poe2ServerObjects.Of(t, 210 + i, 200))],
            questFlags: flags, quests: Quests, area: G2Town) { LaterActsTravel = later };

    internal static List<byte[]> Open(InstanceSessionPoe2 session, uint npc)
    {
        session.Handle(AreaGenerated, 0);
        return [.. session.Handle(Click(npc), 0), .. session.Handle(InstanceCombatPoe2Tests.Release, 0), .. session.Tick(1)];
    }

    [Fact]
    public void The_quest_bosses_set_the_trackers_seen_and_kill_flags()
    {
        Assert.Equal(["RathbreakerSeen"], Poe2LaterQuests.SeenFlags("Metadata/Monsters/HyenaMonster/RathbreakerBoss"));
        Assert.Equal(["RathbreakerDefeated"], Poe2LaterQuests.KillFlags("Metadata/Monsters/HyenaMonster/RathbreakerBossCampaignSTANDALONE"));
        Assert.Equal(["OpenTheDesertGatesKilledBoss", "DesertSandstormSeen"], Poe2LaterQuests.KillFlags("Metadata/Monsters/PerennialKingHumanBoss"));
        Assert.Equal(["A2PerennialKingSlain", "PerennialKingFinalDefeated"], Poe2LaterQuests.KillFlags("Metadata/Monsters/PerennialKingStage2/PerennialKing"));
        Assert.Equal(["DoryaniDefeated"], Poe2LaterQuests.KillFlags("Metadata/Monsters/DoryaniMechSuit/DoryaniMech"));
        Assert.Empty(Poe2LaterQuests.KillFlags("Metadata/Monsters/Doryani/DoryaniInThePast/DoryaniPast"));   // hands over to the mech
        Assert.Empty(Poe2LaterQuests.SeenFlags("Metadata/Monsters/NoSuchBoss"));
        Assert.Empty(Poe2LaterQuests.SeenFlags(null));
        // Every Act 2/3 boss with quest flags has a script (the fight's start and death set them); the later ones' come from
        // data/poe2/bosses-late.json.
        Assert.All(Poe2LaterQuests.Bosses.Keys.TakeWhile(v => !v.Contains("GoblinGiantBoss")), v => Assert.NotNull(InstanceSessionPoe2.BossScripts.Find(v)));
        Assert.All(Poe2LaterQuests.BossQuestItems.Keys.TakeWhile(v => !v.Contains("CaptainRothBoss")), v => Assert.NotNull(InstanceSessionPoe2.BossScripts.Find(v)));
    }

    [Fact]
    public void Giving_zarka_the_flame_ruby_uses_it_only_with_the_later_acts()
    {
        var ruby = new SavedItem(Main, 0, 0, Types[Ruby].Hash, 1);
        var on = Session(true, ["FlameRubyHeld"], [ruby], Zarka);
        Open(on, 0x1001);
        on.Handle(Option(4), 2);
        var sent = on.Handle(Goodbye, 3);

        Assert.Contains("ZarkaA2RubyReceived", on.QuestFlags);
        Assert.Contains("EyeOfTheTitanUsed", on.QuestFlags);   // "Take the Horn of the Vastiri" needs it
        Assert.DoesNotContain("FlameRubyHeld", on.QuestFlags);
        Assert.Empty(on.MainInventory);
        Assert.Contains(sent, m => m[1] == 0xde);

        var off = Session(false, ["FlameRubyHeld"], [ruby], Zarka);
        Open(off, 0x1001);
        off.Handle(Option(4), 2);
        off.Handle(Goodbye, 3);
        Assert.DoesNotContain("ZarkaA2RubyReceived", off.QuestFlags);    // refused whole: she takes nothing and notes nothing
        Assert.DoesNotContain("EyeOfTheTitanUsed", off.QuestFlags);
        Assert.Contains("FlameRubyHeld", off.QuestFlags);
        Assert.Single(off.MainInventory);

        // The same character with the later acts: the hand-in still works, once.
        var back = Session(true, off.QuestFlags, off.SavedItems, Zarka);
        Open(back, 0x1001);
        back.Handle(Option(4), 2);
        back.Handle(Goodbye, 3);
        Assert.Contains("EyeOfTheTitanUsed", back.QuestFlags);
        Assert.DoesNotContain("FlameRubyHeld", back.QuestFlags);
        Assert.Empty(back.MainInventory);
    }

    [Fact]
    public void Oswald_takes_the_hammer_and_is_shown_once_met()
    {
        var hammer = new SavedItem(Main, 0, 0, Types[Hammer].Hash, 1);
        var session = Session(true, ["TreasureVaultHamerHeld"], [hammer], Oswald);
        Assert.Equal(1, session.ServerObjects[0].TransitionState);   // hidden until his introduction (Renly's rule)
        Open(session, 0x1001);
        session.Handle(Option(11), 2);
        session.Handle(Goodbye, 3);

        Assert.Contains("TreasureVaultHamerDelivered", session.QuestFlags);
        Assert.DoesNotContain("TreasureVaultHamerHeld", session.QuestFlags);
        Assert.Empty(session.MainInventory);

        Assert.Equal(2, Session(true, ["OswaldG3IntroSeen"], null, Oswald).ServerObjects[0].TransitionState);
    }

    static readonly Poe2Monsters.LevelStats Level16 = new(16, 158, 29.93, 100, 0, 0, 0);

    static InstanceSessionPoe2 Fight(bool later, string id = "Metadata/Monsters/HyenaMonster/RathbreakerBoss", Poe2Bosses.LootPlace[]? lootPlaces = null)
    {
        var table = Poe2Bosses.Parse(RathbreakerJson.Replace("Metadata/Monsters/HyenaMonster/RathbreakerBoss", id));
        var v = new Poe2Monsters.Variety(id, 705, [.. MonsterObjectPoe2.BaseComponents, "StateMachine"],
            SharedStates: ["boss_life_bar", "hidden", "dead"], AttackSpeed: 1650, MaximumAttackDistance: 6, MovementSpeed: 30, ObjectSize: 3,
            MaxAgroRange: 60, AttackEffect: 7, AttackLevels: [[1, 700, 800]]);
        var attack = Poe2Monsters.AttackOf(v, Level16);
        var boss = new Poe2Monster(id, 705, 16, new MonsterObjectPoe2(205, 200, 1000, v.Components, SharedStates: v.SharedStates,
            Skills: Poe2Bosses.SkillsFor(table.Find(id)!, 16, attack)), v, Level16, attack);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 50000,
                Skills: Poe2StartingSkills.For(Poe2Classes.Of(CharacterClass.Warrior))),
            monsters: [boss], random: new Random(3), itemTypes: Types, quests: Quests) { BossTable = table, LaterActsTravel = later, LootPlaces = lootPlaces ?? [] };
        session.Handle(AreaGenerated, -InstanceSessionPoe2.ArrivalSeconds);
        for (double t = 0; t <= 0.3; t += 0.05) session.Tick(t);
        _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("DamageMonsterQuietly",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(session, [0, 5000, 0.4])!).ToList();
        for (double t = 0.45; t <= 12; t += 0.05)
        {
            session.Tick(t);
            if (session.MonsterLife(0) > 0)
                _ = ((IEnumerable<byte[]>)typeof(InstanceSessionPoe2).GetMethod("DamageMonsterQuietly",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(session, [0, 5000, t])!).ToList();
        }
        return session;
    }

    [Fact]
    public void A_boss_drops_its_quest_item_at_the_loot_marker_of_its_room()
    {
        const string mektul = "Metadata/Monsters/VaalForgeMaster/VaalForgemaster";
        var item = Assert.Single(Fight(true, mektul, [new(1000, 200), new(230, 210)]).GroundItems.Values, g => g.Item.TypeHash == Types[Hammer].Hash);
        Assert.Equal((230, 210), (item.GridX, item.GridY));
        item = Assert.Single(Fight(true, mektul, [new(1000, 200)]).GroundItems.Values, g => g.Item.TypeHash == Types[Hammer].Hash);
        Assert.NotEqual((1000, 200), (item.GridX, item.GridY));   // another room's
        // The dreams': in the room that the boss's death opens the way to.
        AreaTransitionObjectPoe2 behind = new(210, 200, 1, InAreaTarget: (1010, 230), OpenedBy: mektul);
        var places = Poe2Bosses.LootPlaces([new("Metadata/Terrain/Gallows/Act6/6_2/Objects/BossLootProxy", null, null, 1000, 200, 0)], [behind]);
        item = Assert.Single(Fight(true, mektul, [.. places]).GroundItems.Values, g => g.Item.TypeHash == Types[Hammer].Hash);
        Assert.Equal((1000, 200), (item.GridX, item.GridY));
        Assert.Null(Assert.Single(Poe2Bosses.LootPlaces([new("Metadata/Terrain/Gallows/Act6/6_2/Objects/BossLootProxy", null, null, 1000, 200, 0)],
            [behind with { InAreaTarget = (300, 230) }])).By);
    }

    [Fact]
    public void What_a_boss_drops_can_be_reached()
    {
        // The Queen of Filth's water (G3_11, seed 1): the ground ends 31 cells before her, her room's marker is on it.
        static bool Ground(int x, int y) => y <= 2616;
        int reach = InstanceSessionPoe2.ItemReach;
        Assert.Equal((1483, 2575), Poe2Bosses.LootCell("Metadata/Monsters/QueenOfFilth/QueenofFilfthBoss_", (1483, 2647), (1483, 2647), [new(1483, 2575)], Ground, reach));
        // Without a marker (the Siren): the nearest ground, but only where the player could not reach it.
        Assert.Equal((1483, 2616), Poe2Bosses.LootCell("Metadata/Monsters/QueenOfFilth/QueenofFilfthBoss_", (1483, 2647), (1483, 2647), [], Ground, reach));
        Assert.Equal((1483, 2630), Poe2Bosses.LootCell("Metadata/Monsters/QueenOfFilth/QueenofFilfthBoss_", (1483, 2647), (1483, 2630), [], Ground, reach));
        Assert.Equal((1483, 2600), Poe2Bosses.LootCell("Metadata/Monsters/QueenOfFilth/QueenofFilfthBoss_", (1483, 2647), (1483, 2600), [], Ground, reach));
        Assert.Equal([new Poe2Bosses.LootPlace(1483, 2575)], Poe2Bosses.LootPlaces([new("Metadata/Monsters/QueenOfFilth/Objects/BossLootProxy", null, null, 1483, 2575, 0),
            new("Metadata/Monsters/QueenOfFilth/Objects/BossRoomMinimapIcon", null, null, 1483, 2561, 0)]));
    }

    [Fact]
    public void Rathbreakers_fight_and_death_set_earning_passages_flags_only_with_the_later_acts()
    {
        var on = Fight(true);
        Assert.Equal(0, on.MonsterLife(0));
        Assert.Contains("RathbreakerSeen", on.QuestFlags);
        Assert.Contains("RathbreakerDefeated", on.QuestFlags);   // Zarka's "Earning Passage" (MarakethVastiriOutskirts #1)
        Assert.Contains("G2_1RathbreakerBossKilled", on.QuestFlags);

        var off = Fight(false);
        Assert.Equal(0, off.MonsterLife(0));
        Assert.Contains("G2_1RathbreakerBossKilled", off.QuestFlags);
        Assert.DoesNotContain("RathbreakerSeen", off.QuestFlags);
        Assert.DoesNotContain("RathbreakerDefeated", off.QuestFlags);
    }

    [Fact]
    public void Implied_flags_cover_the_hand_overs_and_the_keys_held_before()
    {
        Assert.Equal(["SanctumIntroNewHaveQuestTexts", "SanctumKeyHeldBefore"], Poe2LaterQuests.WithImplied(["SanctumIntroNewHaveQuestTexts"]));
        Assert.Equal(["ZarkaA2TusksReceived", "MastodonTusksUnavailable", "X"], Poe2LaterQuests.WithImplied(["ZarkaA2TusksReceived", "X", "MastodonTusksUnavailable"]));
        Assert.Equal(["X"], Poe2LaterQuests.WithImplied(["X"]));
    }

    // NPCTalk rows of build 27491293 (HoodedMentorReveal #0-#3), the voiced ones without their talk.
    static readonly Poe2ServerObjects.ObjectType Reveal = new("Metadata/NPC/Four_Act2/HoodedMentorReveal", NpcComponents,
        Talk:
        [
            new(0, "Quests", Requires: ["A2PerennialKingSlain"], Excludes: ["HoodedOneRevealIntroduction"], Start: ["HoodedOneRevealIntroduction"],
                Script: "triggerer.FinishNPCChat(); DirtyStateMachine(); triggerer.waiting_for_anim = 1; Delay( 4.0, { globals.hooded_one_reveal.TriggerInteraction(triggerer); triggerer.waiting_for_anim = null; } );"),
            new(2, "Quests", Requires: ["HoodedOneRevealIntroduction"], Excludes: ["HoodedOneRevealConfessionContinued"], Start: ["HoodedOneRevealConfessionContinued"],
                Script: "triggerer.FinishNPCChat(); globals.hooded_one_reveal.TriggerInteraction(triggerer);"),
            new(3, "Quests", Requires: ["HoodedOneRevealConfessionContinued"], Excludes: ["HoodedOneA2Revealed"], Start: ["HoodedOneA2Revealed"],
                Script: "triggerer.FinishNPCChat(); DirtyStateMachine();"),
            new(4, "Quests", Requires: ["HoodedOneA2Revealed"], Start: ["HoodedOneA2Revealed"], Script: "triggerer.FinishNPCChat();"),
        ], NpcRow: 353);

    [Fact]
    public void The_hooded_ones_confession_goes_on_by_itself()
    {
        Assert.Equal(("HoodedMentorReveal", 4.0), Poe2QuestTriggers.TriggeredInteraction(Reveal.Talk![0].Script));
        Assert.Equal(("HoodedMentorReveal", 0.0), Poe2QuestTriggers.TriggeredInteraction(Reveal.Talk[1].Script));
        Assert.Null(Poe2QuestTriggers.TriggeredInteraction(Reveal.Talk[2].Script));
        Assert.Null(Poe2QuestTriggers.TriggeredInteraction("globals.endgame_transition.TriggerInteraction( triggerer );"));

        var on = Session(true, ["A2PerennialKingSlain"], null, Reveal);
        Open(on, 0x1001);
        on.Handle(Option(0), 2);
        Assert.Equal(0u, on.TalkingTo);
        Assert.DoesNotContain(InstanceNpcsPoe2.Talk(0x1001), on.Tick(5.5));   // the script's four seconds
        Assert.Contains(InstanceNpcsPoe2.Talk(0x1001), on.Tick(6.5));
        on.Handle(Option(2), 7);
        Assert.Contains(InstanceNpcsPoe2.Talk(0x1001), on.Tick(7.1));
        on.Handle(Option(3), 8);
        Assert.Contains("HoodedOneA2Revealed", on.QuestFlags);
        Assert.DoesNotContain(InstanceNpcsPoe2.Talk(0x1001), on.Tick(20));    // told to its end
    }

    [Fact]
    public void A_confession_left_half_told_is_picked_up_near_him()
    {
        var back = Session(true, ["A2PerennialKingSlain", "HoodedOneRevealIntroduction"], null, Reveal);
        back.Handle(AreaGenerated, 0);
        Assert.Contains(InstanceNpcsPoe2.Talk(0x1001), back.Tick(1));
        back.Handle(Goodbye, 2);                                               // closed: not again on the spot
        Assert.DoesNotContain(InstanceNpcsPoe2.Talk(0x1001), back.Tick(10));

        var fresh = Session(true, ["A2PerennialKingSlain"], null, Reveal);
        fresh.Handle(AreaGenerated, 0);
        Assert.DoesNotContain(InstanceNpcsPoe2.Talk(0x1001), fresh.Tick(1));
    }

    [Fact]
    public void The_reward_taken_sends_asalas_walk_to_the_council_in_place()
    {
        // server-objects-later.json's option; the flag comes with the pick in the reward window, not with the option.
        const string walkId = "Metadata/NPC/Four_Act2/MarakethMatriarchWalk", taken = "MatriarchGatesRewardTaken";
        var walk = Poe2ServerObjects.Of(new Poe2ServerObjects.ObjectType(walkId, [.. NpcComponents, "Transitionable"], Talk:
            [new(1, "QuestReward", Excludes: [taken], Start: ["MatriarchGaveGatesReward"], Finish: "MatriarchGaveGatesReward",
                Script: "triggerer.FinishNPCChat(); DirtyTransition();", Text: "Earning Passage Reward", Offer: "CaravanRescue")]), 210, 200);
        var after = walk.ForFlags(new HashSet<string> { taken });
        Assert.NotEqual(walk.TransitionState, after.TransitionState);
        Assert.True(walk.UpdatesInPlace(after, [taken]));
        Assert.False(walk.UpdatesInPlace(after, ["SomeOtherFlag"]));
    }

    [Fact]
    public void One_alva_stands_in_the_ziggurat_encampment_at_a_time()
    {
        const string alva = "Metadata/NPC/Four_Act3/AlvaZigguratEncampment", follow = "Metadata/NPC/Four_Act3/AlvaTownFollow";
        ServerObjectPoe2[] all = [.. Poe2QuestObjects.Windows.Keys.Where(id => id.Contains("/Four_Act3/")).Select(id => Poe2ServerObjects.Of(new Poe2ServerObjects.ObjectType(id, NpcComponents), 210, 200))];
        // The act's flags in their order, and who stands there from each on.
        (string? Flag, string Alva)[] act = [(null, alva), ("WaterLevelLowered", follow), ("Visited-G3_8", alva + "SunkenCityEntered"),
            ("QueenOfFilthDefeated", alva + "ZigguratKeyHeld"), ("Visited-G3_12", alva + "ZigguratEntered"), ("MakeTimePortalVisible", alva + "NearTimePortal"),
            ("TimePortalEntered", alva + "AfterTimePortalEntered"), ("AlvaCaptured", ""),
            ("DoryaniDefeated", "Metadata/NPC/Four_Act3/AlvaZigguratEndgameSequence"), ("A3CataclysmStop", alva + "CapturedDoryani"), ("Visited-G4_Town", alva + "VisitedAct4")];
        var flags = new HashSet<string>();
        foreach (var (flag, name) in act)
        {
            if (flag is not null) flags.Add(flag);
            Assert.Equal(name, string.Join(' ', all.Where(o => o.TypePath.Contains("/Alva") && o.Present(flags)).Select(o => o.TypePath)));
            // Doryani, who offers the way on to Act 4, comes with his capture.
            Assert.Equal(flags.Contains("A3CataclysmStop"), all.Single(o => o.TypePath.EndsWith("/DoryaniZigguratEncampment")).Present(flags));
        }
    }

    [Theory]
    [InlineData("", "BoatCaptainFemale", "DoryaniTownKingsmarchIntro", "HoodedMentorKingsmarchIntro", "TujenKingsmarchIntro")]
    [InlineData("MakoruSetSail", "BoatCaptainFemale", "DoryaniTownKingsmarchIntro", "HoodedMentorKingsmarchIntro", "Tujen")]   // an island reached before the hire
    [InlineData("MakoruSetSail Act4TownIntroComplete", "BoatCaptainFemale", "DoryaniTown", "HoodedMentorKingsmarch", "Tujen")]
    [InlineData("MakoruSetSail Act4TownIntroComplete AratasAmbushComplete", "LilyRothsCrewBrawnTownCaptain", "DoryaniTown", "HoodedMentorKingsmarch", "Tujen")]
    [InlineData("MakoruSetSail Act4TownIntroComplete AratasAmbushComplete Act4BossDefeated", "BoatCaptainFemaleTavakaiDefeated", "DoryaniTown", "HoodedMentorKingsmarch", "Tujen")]
    public void One_of_each_stands_in_kingsmarch_at_a_time(string held, string captain, string doryani, string mentor, string tujen)
    {
        var flags = held.Split(' ').ToHashSet();
        string[] there = [.. Poe2QuestObjects.Windows.Keys.Where(id => id.Contains("/Four_Act4/"))
            .Where(id => Poe2ServerObjects.Of(new Poe2ServerObjects.ObjectType(id, NpcComponents), 210, 200).Present(flags)).Select(id => id.Split('/')[^1])];
        Assert.Equal([captain], there.Where(n => n.StartsWith("BoatCaptain") || n.EndsWith("Captain")));
        Assert.Equal([doryani], there.Where(n => n.StartsWith("Doryani")));
        Assert.Equal([mentor], there.Where(n => n.StartsWith("HoodedMentor")));
        Assert.Equal([tujen], there.Where(n => n.StartsWith("Tujen")));
    }

    [Fact]
    public void Rhodri_takes_Kanus_place_at_the_row_boats_after_the_ambush()
    {
        // server-objects-later.json's rows; the islands' rooms place both on one cell.
        const string act4 = "Metadata/NPC/Four_Act4/";
        foreach (var (kanu, rhodri) in new[] { ("KaruiFirstMateDinghy", "LilyRothsCrewBrawnDinghy"), ("KaruiFirstMateDinghyShore", "LilyRothsCrewBrawnShore") })
        {
            var session = Session(true, [], null, new Poe2ServerObjects.ObjectType(act4 + "KaruiFirstMate/" + kanu, NpcComponents),
                new Poe2ServerObjects.ObjectType(act4 + "LilyRothsCrew/" + rhodri, NpcComponents) { BaseEvents = new("AratasAmbushComplete") });
            session.Handle(AreaGenerated, 0);
            Assert.Equal([true, false], session.ServerObjects.Select(o => o.Present(session.QuestFlags)));
            var sent = session.BossQuestFlags(["AratasAmbushComplete"]).ToList();
            Assert.Equal([false, true], session.ServerObjects.Select(o => o.Present(session.QuestFlags)));
            Assert.Contains(sent, m => m.SequenceEqual(InstanceProtocolPoe2.RemoveObject(0x1001)));
            var came = session.ServerObjects[1];
            Assert.Contains(sent, m => m.SequenceEqual(InstanceProtocolPoe2.CreateObject(0x1002, InstanceEntities.ObjectTypeHash(came.CreationPath), came.Blob())));
        }
    }

    [Fact]
    public void Makoru_on_her_ship_is_spoken_to_through_her_ghost_at_the_pier()
    {
        // server-objects-later.json's option; the cells are G4_town's (seed 1).
        const string makoru = "Metadata/NPC/Four_Act4/LilyRothsCrew/BoatCaptainFemale";
        var type = Row("""{"id":"Metadata/NPC/Four_Act4/LilyRothsCrew/BoatCaptainFemale","components":[],"sharedStates":[["ghost",0]]}""") with
        {
            Components = NpcComponents,
            Talk = [new(3, "Quests", Requires: ["BoatCharterHeld"], Start: ["MakoruSetSail"], Finish: "MakoruSetSail",
                Script: "triggerer.FinishNPCChat(); triggerer.SendOpenScreen( WaypointScreen, 0, 3 );", Text: "Introduction")],
        };
        Poe2Areas.PlacedObject[] placed = [new(Poe2Ghosts.TownAnchor, null, null, 1046, 1346, 0), new(Poe2Ghosts.ShipAnchor, null, null, 2265, 1843, 0), new(makoru, null, null, 2253, 1908, 1)];
        var types = new Dictionary<string, Poe2ServerObjects.ObjectType>(StringComparer.OrdinalIgnoreCase) { [makoru] = type };
        Assert.Single(Poe2ServerObjects.InArea(placed[1..], types, []));   // no pier, no ghost
        var objects = Poe2ServerObjects.InArea(placed, types, []);
        Assert.Equal([(2253, 1908, 0), (1034, 1411, 1)], objects.Select(o => (o.GridX, o.GridY, o.State("ghost")!.Value)));
        Assert.Equal(1, objects[1].ForFlags(new HashSet<string> { "BoatCharterHeld" }).State("ghost"));

        InstanceSessionPoe2 Boarded() => new(new PlayerObjectPoe2(GridX: 1030, GridY: 1405, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            serverObjects: objects, questFlags: ["BoatCharterHeld"], quests: Quests, area: G2Town) { LaterActsTravel = true, OpenScreens = true };
        byte[] next = InstanceGealPoe2.SetValues(0x1002, ("next", InstanceGealPoe2.Value.Object(0x1001)));
        Assert.Contains(Boarded().EnterWorld().ToList(), m => m.AsSpan().SequenceEqual(next));
        var session = Boarded();
        session.Handle(AreaGenerated, 0);
        Open(session, 0x1002);
        var chosen = session.Handle(Option(3), 1);
        Assert.Contains("MakoruSetSail", session.QuestFlags);
        Assert.Contains(chosen, m => m.SequenceEqual(InstanceWaypointsPoe2.OpenUi(InstanceWaypointsPoe2.WorldPanelUi, 0, 3)));
    }

    [Fact]
    public void Makoru_is_hired_after_an_island_was_reached_without_her()
    {
        // server-objects-later.json's option 3. Entering an island granted MakoruSetSail, the Boat Charter's used flag.
        const string charter = "Metadata/Items/QuestItems/Gallows/Act4/BoatCharter";
        var types = new Dictionary<string, Poe2Items.ItemType> { [charter] = Type(charter, 0x5003) };
        var makoru = new Poe2ServerObjects.ObjectType("Metadata/NPC/Four_Act4/LilyRothsCrew/BoatCaptainFemale", NpcComponents,
            Talk: [new(3, "Quests", Requires: ["BoatCharterHeld"], Excludes: ["Act4TownIntroComplete"], Start: ["MakoruSetSail"], Finish: "MakoruSetSail",
                Script: "triggerer.FinishNPCChat(); triggerer.SendOpenScreen( WaypointScreen, 0, 3 );", Sets: ["Act4TownIntroComplete"])]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10, itemTypes: types,
            items: [new SavedItem(Main, 0, 0, types[charter].Hash, 1)], serverObjects: [Poe2ServerObjects.Of(makoru, 210, 200)],
            questFlags: ["MakoruSetSail", "BoatCharterHeld"], area: G2Town, quests: new(["MakoruSetSail", "BoatCharterHeld", "Act4TownIntroComplete"], [],
                questItems: new Dictionary<string, Poe2Quests.QuestItem> { [charter] = new("BoatCharterHeld", "MakoruSetSail") })) { LaterActsTravel = true };
        Open(session, 0x1001);
        session.Handle(Option(3), 1);
        Assert.Contains("Act4TownIntroComplete", session.QuestFlags);
        Assert.DoesNotContain("BoatCharterHeld", session.QuestFlags);
        Assert.Empty(session.MainInventory);
    }

    [Fact]
    public void A_person_whose_part_is_over_leaves_when_the_dialogue_ends()
    {
        var servi = new Poe2ServerObjects.ObjectType("Metadata/NPC/Four_Act3/ServiZigguratEncampment", NpcComponents);
        var next = servi with { Id = servi.Id + "NearTimePortal" };
        byte[] gone = InstanceProtocolPoe2.RemoveObject(0x1001);
        bool Created(IEnumerable<byte[]> sent, uint id)
        {
            var o = Poe2ServerObjects.Of(id == 0x1001 ? servi : next, 210 + (int)(id - 0x1001), 200);
            return sent.Any(m => m.SequenceEqual(InstanceProtocolPoe2.CreateObject(id, InstanceEntities.ObjectTypeHash(o.CreationPath), o.Blob())));
        }

        var away = Session(true, [], null, servi, next);
        Assert.True(Created(away.Handle(AreaGenerated, 0), 0x1001));
        var sent = away.BossQuestFlags(["MakeTimePortalVisible"]).ToList();
        Assert.Contains(sent, m => m.SequenceEqual(gone));
        Assert.True(Created(sent, 0x1002));
        Assert.False(Created(sent, 0x1001));

        var talking = Session(true, [], null, servi, next);
        talking.Handle(AreaGenerated, 0);
        Open(talking, 0x1001);
        Assert.DoesNotContain(talking.BossQuestFlags(["MakeTimePortalVisible"]).ToList(), m => m.SequenceEqual(gone));
        var after = talking.Handle(Goodbye, 1);
        Assert.Contains(after, m => m.SequenceEqual(gone));
        Assert.False(Created(after, 0x1001));
    }

    [Fact]
    public void A_confession_waits_until_the_player_stands_and_is_offered_again()
    {
        byte[] left = Convert.FromHexString("006300BF4C00000000"), stop = Convert.FromHexString("0063000000000000"), talk = InstanceNpcsPoe2.Talk(0x1001);
        var back = Session(true, ["A2PerennialKingSlain", "HoodedOneRevealIntroduction"], null, Reveal);
        back.Handle(AreaGenerated, 0);
        back.Handle(left, 0);
        // The client closes a window at once that opens while it walks.
        Assert.DoesNotContain(back.Tick(0.05), m => m.SequenceEqual(talk));
        Assert.DoesNotContain(back.Tick(0.1), m => m.SequenceEqual(talk));
        back.Handle(stop, 0.15);
        Assert.Contains(back.Tick(0.2), m => m.SequenceEqual(talk));

        // Walked off with the window open: the client closes it, and it opens again where he stops near him.
        back.Handle(left, 0.3);
        back.Handle(Goodbye, 0.35);
        Assert.DoesNotContain(back.Tick(0.4), m => m.SequenceEqual(talk));
        back.Handle(stop, 0.45);
        Assert.Contains(back.Tick(0.5), m => m.SequenceEqual(talk));
    }

    [Fact]
    public void The_horn_blown_in_the_caravan_clears_the_sandstorm()
    {
        // quest-objects.json's row (build 27491293).
        var place = Row("""
            {"id":"Metadata/Terrain/Gallows/Act2/2_town/Objects/ClearSandstorm","components":["Positioned","StateMachine","MinimapIcon","BaseEvents","Animated","InteractionAction","Functions"],
             "model":"Metadata/Effects/misc/summon_npc_marker/summon_01.ao","sharedStates":[["activated",0],["visible",1]],
             "questFlagStates":[["visible",0,"SandstormHornBeingUsed"],["activated",1,"SandstormHornUsed"]],"talk":[],"npcRow":null,
             "baseEvents":{"serialisationStartFlag":"InSandstormTown"},"interaction":{"size":0}}
            """);
        var without = Session(true, ["InSandstormTown"], null, place);
        Open(without, 0x1001);
        Assert.DoesNotContain("SandstormHornUsed", without.QuestFlags);

        var with = Session(true, ["InSandstormTown", "AncientGateKeyHeld"], null, place);
        Open(with, 0x1001);
        Assert.Contains("SandstormHornUsed", with.QuestFlags);
        Assert.Equal(1, with.ServerObjects[0].State("activated"));
        Assert.Equal(0, with.ServerObjects[0].State("visible"));   // without it "Sound the Horn" stays to be clicked
        // Changed in place, so that the client plays the storm's end; not there on a later entry.
        Assert.False(Poe2ServerObjects.Of(place, 210, 200).Present(with.QuestFlags.ToHashSet()));
    }

    static Poe2ServerObjects.ObjectType Row(string json) => System.Text.Json.JsonSerializer.Deserialize<Poe2ServerObjects.ObjectType>(json,
        new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    // The Temple of Kopec's arena: Alva at (210, 200) and the lift's way at (x, 200).
    static InstanceSessionPoe2 Arena(int x, params string[] flags)
    {
        var alva = new Poe2ServerObjects.ObjectType(Poe2QuestObjects.AlvaZiggurat, [.. NpcComponents, "StateMachine"],
            SharedStates: [[System.Text.Json.JsonSerializer.SerializeToElement("spawned"), System.Text.Json.JsonSerializer.SerializeToElement(1)]],
            Talk: [new(0, "Quests", Script: "triggerer.FinishNPCChat(); CallOnBoth(activate_lift);")], NpcRow: 625);
        return new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            exits: [new AreaTransitionObjectPoe2(x, 200, G2Town.Hash, OpenFlag: Poe2ScriptedWays.LiftFlag)],
            serverObjects: [Poe2ServerObjects.Of(alva, 210, 200) with { AwaitsSummon = false }], questFlags: flags, quests: Quests,
            area: new("G3_12", 1, 43, ["G3_town", "G3_town"], Act: 3)) { LaterActsTravel = true };
    }

    [Fact]
    public void The_idol_opens_the_door_to_the_temple_of_Kopec()
    {
        // quest-objects.json's row (build 27491293).
        var door = Row("""
            {"id": "Metadata/Terrain/Gallows/Act3/3_town/Objects/SunkenDoor", "components": ["Positioned", "BaseEvents", "Animated", "InteractionAction", "Transitionable"], "model": null, "sharedStates": [], "questFlagStates": [], "talk": [], "npcRow": null, "baseEvents": {"serialisationStartFlag": null}, "interaction": {"size": 3}}
            """);
        var without = Session(true, [], null, door);
        Open(without, 0x1001);
        Assert.DoesNotContain("G3_12EntranceOpened", without.QuestFlags);

        var with = Session(true, ["ZigguratDoorKeyHeld"], null, door);
        Open(with, 0x1001);
        Assert.Contains("G3_12EntranceOpened", with.QuestFlags);
        Assert.Contains("ZigguratEntranceUnlocked", with.QuestFlags);   // the way behind it (LowerDoorTransition.ot)
        Assert.Equal(2, with.ServerObjects[0].TransitionState);
    }

    [Fact]
    public void Alva_is_summoned_where_Ketzuli_fell()
    {
        // quest-objects.json's row (build 27491293), and Alva at its cell.
        var point = Row("""
            {"id": "Metadata/Terrain/Gallows/Act3/3_12/Objects/SummonAlva", "components": ["Positioned", "InteractionAction", "Animated", "BaseEvents", "StateMachine", "MinimapIcon", "Preload"], "model": null, "sharedStates": [["activated", 0], ["visible", 0]], "questFlagStates": [], "talk": [], "npcRow": null, "baseEvents": {"serialisationStartFlag": null}, "interaction": {"size": 0, "distance": 25}}
            """);
        var alva = new Poe2ServerObjects.ObjectType(Poe2QuestObjects.AlvaZiggurat, [.. NpcComponents, "StateMachine"],
            SharedStates: [[System.Text.Json.JsonSerializer.SerializeToElement("spawned"), System.Text.Json.JsonSerializer.SerializeToElement(0)]]);
        InstanceSessionPoe2 Place(params string[] flags) => new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            serverObjects: [Poe2ServerObjects.Of(point, 210, 200), Poe2ServerObjects.Of(alva, 210, 200)], questFlags: flags, quests: Quests, area: G2Town)
            { LaterActsTravel = true };
        var fighting = Place();
        Open(fighting, 0x1001);
        Assert.DoesNotContain("ZigguratSummonedAlva", fighting.QuestFlags);

        var won = Place("G3_12KilledBoss");
        Open(won, 0x1001);
        Assert.Contains("ZigguratSummonedAlva", won.QuestFlags);
        Assert.False(won.ServerObjects[1].AwaitsSummon);
        Assert.False(Poe2NpcTargets.Clickable(won.ServerObjects[1]));          // still coming out of her portal
        won.Tick(1 + Poe2QuestObjects.AlvaEmergeMs / 1000.0 + 0.1);
        Assert.True(Poe2NpcTargets.Clickable(won.ServerObjects[1]));
    }

    [Theory]
    [InlineData("Act3/3_2_1", "Metadata/NPC/Four_Act3/AlvaWaterwaysSummon__", "SummonedAlvaWaterways", "G3_2_2EntranceSeenNoCrystal", true)]
    [InlineData("Act3/3_6_1", "Metadata/NPC/Four_Act3/AlvaMachinarium1Summon_", "AlvaG3MachinariumSummonAllySummoned", "AlvaG3MachinariumSummonAllySeen", true)]
    [InlineData("Act3/3_6_2", "Metadata/NPC/Four_Act3/AlvaMachinarium2Summon__", "AlvaG3_6_2SummonAlvaSummoned", "AlvaG3_6_2SummonAlvaSeen", false)]
    public void Alva_can_be_summoned_at_the_altars_and_the_symbol(string folder, string npc, string flag, string seen, bool visible)
    {
        // quest-objects.json's rows (build 27491293): the Sanctum's point has no visible state.
        string states = visible ? """[["activated", 0], ["visible", 1]]""" : """[["activated", 0]]""";
        var point = Row($$$"""
            {"id": "Metadata/Terrain/Gallows/{{{folder}}}/Objects/SummonAlly", "components": ["Positioned", "InteractionAction", "Animated", "StateMachine", "MinimapIcon", "BaseEvents", "Preload"], "model": null, "sharedStates": {{{states}}}, "questFlagStates": [], "talk": [], "npcRow": null, "baseEvents": {"serialisationStartFlag": null}, "interaction": {"size": 0, "distance": 25}}
            """);
        System.Text.Json.JsonElement[] State(string name) => [System.Text.Json.JsonSerializer.SerializeToElement(name), System.Text.Json.JsonSerializer.SerializeToElement(0)];
        var alva = new Poe2ServerObjects.ObjectType(npc, [.. NpcComponents, "StateMachine", "Transitionable"], SharedStates: [State("intro_finished"), State("periodic_inspect"), State("spawned")]);
        var session = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            serverObjects: [Poe2ServerObjects.Of(point, 210, 200), Poe2ServerObjects.Of(alva, 210, 200)], quests: Quests, area: G2Town) { LaterActsTravel = true };
        Assert.True(session.ServerObjects[1].AwaitsSummon);
        Open(session, 0x1001);
        Assert.Contains(flag, session.QuestFlags);
        var there = session.ServerObjects[1];
        Assert.False(there.AwaitsSummon);
        Assert.Equal((2, (byte)2), (there.State("spawned"), there.TransitionState));
        // NPCExplorerBase.ot disables the Machinarium's until intro_finished 1.
        if (folder != "Act3/3_2_1") Assert.Equal((1, 1), (there.State("intro_finished"), there.State("periodic_inspect")));
        Assert.Contains(Poe2QuestMarkers.All, m => m.Type == point.Id && m.Sets.Contains(seen));
    }

    [Fact]
    public void Risu_can_be_spoken_to_once_his_cage_is_open()
    {
        var cage = Row("""
            {"id": "Metadata/Terrain/Gallows/Act2/2_10_2/Objects/RisuCage", "components": ["Positioned", "Animated", "BaseEvents", "InteractionAction", "StateMachine", "MinimapIcon", "Transitionable"], "model": null, "sharedStates": [["interactable", 0], ["open", 0]], "questFlagStates": [["open", 1, "DefectorQuestGiveSeen"]], "talk": [], "npcRow": null, "baseEvents": {"serialisationStartFlag": null}, "interaction": {"size": 0, "distance": 25}}
            """);
        System.Text.Json.JsonElement[] State(string name) => [System.Text.Json.JsonSerializer.SerializeToElement(name), System.Text.Json.JsonSerializer.SerializeToElement(0)];
        var risu = new Poe2ServerObjects.ObjectType(Poe2QuestObjects.Risu, [.. NpcComponents, "StateMachine", "Functions"], SharedStates: [State("freed"), State("hide")]);
        InstanceSessionPoe2 Place(params string[] flags) => new(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            serverObjects: [Poe2ServerObjects.Of(cage, 205, 200), Poe2ServerObjects.Of(risu, 205, 201)], questFlags: flags, quests: Quests, area: G2Town) { LaterActsTravel = true };
        var guarded = Place();
        Open(guarded, 0x1001);
        Assert.False(Poe2NpcTargets.Clickable(guarded.ServerObjects[1]));

        var won = Place("RudjaFoundryDefeated");
        Assert.Equal(1, won.ServerObjects[0].State("interactable"));
        Assert.False(Poe2NpcTargets.Clickable(won.ServerObjects[1]));
        Open(won, 0x1001);
        Assert.Equal(1, won.ServerObjects[0].State("open"));
        Assert.True(Poe2NpcTargets.Clickable(won.ServerObjects[1]));
        // Another quest flag before he is spoken to does not lock him in again.
        _ = won.BossQuestFlags(["VampireGlyphAct2Seen"]).ToList();
        Assert.Equal(1, won.ServerObjects[0].State("open"));
        Assert.True(Poe2NpcTargets.Clickable(won.ServerObjects[1]));
    }

    // Before, he stood there from Rudja's death on; his talk there hid him in the Mine, and his cage could not be finished any more.
    [Theory, InlineData("RisuCaravan"), InlineData("RisuCouncil")]
    public void Risu_is_in_the_caravan_only_once_he_was_freed(string place)
    {
        var he = Poe2ServerObjects.Of(new Poe2ServerObjects.ObjectType("Metadata/NPC/Four_Act2/" + place, NpcComponents), 10, 10);
        Assert.False(he.Present(new HashSet<string> { "RudjaFoundryDefeated" }));
        Assert.True(he.Present(new HashSet<string> { "RudjaFoundryDefeated", Poe2QuestObjects.RisuFreed }));
        // A save that has his talk there without the one at the cage.
        Assert.Contains(Poe2QuestObjects.RisuFreed, Poe2QuestTriggers.Implied(new HashSet<string> { "RudjaFoundryDefeated", "DefectorQuestGiveSeen" }));
        Assert.DoesNotContain(Poe2QuestObjects.RisuFreed, Poe2QuestTriggers.Implied(new HashSet<string> { "RudjaFoundryDefeated" }));
    }

    [Theory]
    [InlineData("Water", "MentorG3WaterLevelSeen", "MakeTimePortalVisible")]
    [InlineData("NearTimePortal", "MakeTimePortalVisible", "TimePortalEntered")]
    [InlineData("AfterTimePortalEntered", "TimePortalEntered", "A3CataclysmStop")]
    [InlineData("CapturedDoryani", "A3CataclysmStop", "Visited-G4_Town")]
    [InlineData("VisitedAct4", "Visited-G4_Town", null)]
    public void The_hooded_one_stands_in_one_place_of_the_encampment(string place, string from, string? until)
    {
        string[] order = ["MentorG3WaterLevelSeen", "MakeTimePortalVisible", "TimePortalEntered", "A3CataclysmStop", "Visited-G4_Town"];
        var he = Poe2ServerObjects.Of(new Poe2ServerObjects.ObjectType("Metadata/NPC/Four_Act3/HoodedMentorZigguratEncampment" + place, NpcComponents), 10, 10);
        for (int n = 0; n <= order.Length; n++)
        {
            var flags = order.Take(n).ToHashSet();
            Assert.Equal((place == "Water" || flags.Contains(from)) && (until is null || !flags.Contains(until)), he.Present(flags));
        }
    }

    [Fact]
    public void The_islands_are_explored_from_the_first_one_on()
    {
        Assert.Contains("MakoruHaveSetSail", Poe2QuestTriggers.Implied(new HashSet<string> { "MakoruSetSail", "Visited-G4_Town", "Visited-G4_3_1" }));
        Assert.DoesNotContain("MakoruHaveSetSail", Poe2QuestTriggers.Implied(new HashSet<string> { "MakoruSetSail", "Visited-G4_Town" }));
    }

    [Fact]
    public void Who_has_met_Torvian_has_the_ambush_of_Arastas_behind_him()
    {
        Assert.Contains("AratasAmbushComplete", Poe2QuestTriggers.Implied(new HashSet<string> { "ArastasGuardBossSeen" }));
        Assert.DoesNotContain("AratasAmbushComplete", Poe2QuestTriggers.Implied(new HashSet<string> { "Visited-G4_8b" }));
    }

    [Fact]
    public void The_Consumeds_death_sends_the_player_back_to_Kingsmarch() =>
        Assert.Contains("Act4CompleteGoToInterlude", Poe2LaterQuests.KillFlags("Metadata/Monsters/KaruiChieftain/KaruiCaptainBoss_3"));

    [Fact]
    public void Alvas_lift_takes_up_who_stands_on_it_when_the_screen_is_black()
    {
        var on = Arena(230);
        Open(on, 0x1002);
        Assert.False(on.QuestFlags.Contains(Poe2ScriptedWays.LiftFlag));
        var sent = on.Handle(Option(0), 2);
        Assert.Contains(Poe2ScriptedWays.LiftFlag, on.QuestFlags);
        Assert.Contains(InstanceGealPoe2.CallFunction(0x1002, "activate_lift"), sent);
        on.Tick(2 + InstanceSessionPoe2.LiftRideSeconds - 0.5);
        Assert.Null(on.LeavingTo);
        on.Tick(2 + InstanceSessionPoe2.LiftRideSeconds + 0.1);
        Assert.Equal(G2Town.Hash, on.LeavingTo);

        var middle = Arena(200);                                               // in the way itself as it opens: he rides too
        Open(middle, 0x1002);
        middle.Handle(Option(0), 2);
        middle.Tick(3);
        Assert.Null(middle.LeavingTo);
        middle.Tick(2 + InstanceSessionPoe2.LiftRideSeconds + 0.1);
        Assert.Equal(G2Town.Hash, middle.LeavingTo);

        var off = Arena(260);                                                  // more than its 35 cells away
        Open(off, 0x1002);
        off.Handle(Option(0), 2);
        off.Tick(2 + InstanceSessionPoe2.LiftRideSeconds + 0.1);
        Assert.Null(off.LeavingTo);
    }

    [Fact]
    public void Only_the_lift_leads_out_of_Ketzulis_arena()
    {
        const string animate = "Metadata/MiscellaneousObjects/AreaTransition_Animate", room = "Metadata/Terrain/Gallows/Act3/3_12/Rooms/unique/boss_01.arm";
        const string models = "Metadata/Effects/Environment/area_transition/variants/";
        var lift = Poe2ScriptedWays.Opened("G3_12", new(animate, models + "generic_cylinder_vert.ao", room, 10, 10, 0));
        Assert.Equal(Poe2ScriptedWays.LiftFlag, lift.OpenFlag);
        Assert.True(Poe2ScriptedWays.Opened("G3_12", new(animate, models + "generic_cylinder.ao", room, 10, 10, 0)).Scripted);
        Assert.False(Poe2ScriptedWays.Opened("G3_12", new(animate, models + "generic_cylinder.ao", room, 10, 10, 0, Way: "entrance1")).Scripted);
        Assert.Equal("entrance6", Poe2ScriptedWays.Of("G3_12", new AreaTransitionObjectPoe2(10, 10, 1, OpenFlag: lift.OpenFlag))!.Landing);
    }

    [Fact]
    public void The_time_portal_opens_after_Alvas_talk_and_the_past_ends_on_the_way_back()
    {
        const string portal = "Metadata/Terrain/Gallows/Act3/3_12/Objects/TimePortal";
        var there = new AreaTransitionObjectPoe2(230, 200, G2Town.Hash, OpenFlag: "TimePortalSeen", InAreaTarget: (400, 400));
        var back = new AreaTransitionObjectPoe2(400, 400, G2Town.Hash, OpenFlag: Poe2ScriptedWays.LiftFlag, InAreaTarget: (230, 200));
        var up = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
            exits: [there, back], questFlags: [Poe2ScriptedWays.LiftFlag], quests: Quests, area: new("G3_town", 0xf1ed, 44, [], Town: true, Act: 3))
            { LaterActsTravel = true, QuestTriggers = [.. Poe2QuestMarkers.Triggers([new(portal, null, null, 230, 200, 0)])] };
        up.Handle(AreaGenerated, 0);
        up.Tick(1);
        Assert.Contains("Act3TownAlvaPortalRising", up.QuestFlags);
        up.Tick(18);
        Assert.DoesNotContain("TimePortalSeen", up.QuestFlags);
        up.Tick(20);
        Assert.Contains("TimePortalSeen", up.QuestFlags);
        up.Tick(20.1);

        // The interaction with an exit, as the client's click on it sends it (ExitClickPoe2Tests).
        byte[] Click(int exit, int x, int y) => Convert.FromHexString($"{InstanceSkillsPoe2.UseSkillId:X4}002000C2660408FF08{up.ExitId(exit):X8}{x:X8}{y:X8}");
        up.Walk.Place(230, 200, 21);
        up.Handle(Click(0, 230, 200), 21);
        up.Tick(21.1);
        up.Tick(21.2);   // its flags follow the teleport
        Assert.Equal((400, 400), up.Walk.Cell(21.1));
        Assert.Contains("TimePortalEntered", up.QuestFlags);
        Assert.Contains("G3InThePast", up.QuestFlags);

        up.Handle(Click(1, 400, 400), 23);
        up.Tick(23.1);
        up.Tick(23.2);
        Assert.Equal((230, 200), up.Walk.Cell(23.1));
        Assert.DoesNotContain("G3InThePast", up.QuestFlags);
        Assert.Contains("TimePortalEntered", up.QuestFlags);
    }

    [Fact]
    public void Three_of_the_four_bosses_bring_all_the_weapon_pieces()
    {
        Assert.Empty(Poe2LaterQuests.WeaponPieces(new HashSet<string> { "Act4BossDefeatedJustNow" }));
        Assert.Equal(["Act4WeaponPiecesObtained1", "SpearPieceBossKilledFirstTime"], Poe2LaterQuests.WeaponPieces(new HashSet<string> { "Act4SirenKilledJustNow" }));
        Assert.Equal(["Act4WeaponPiecesObtained2"], Poe2LaterQuests.WeaponPieces(new HashSet<string>
            { "Act4SirenKilledJustNow", "Act4PrisonerKilledJustNow", "Act4WeaponPiecesObtained1", "SpearPieceBossKilledFirstTime" }));
        Assert.Equal(4, Poe2LaterQuests.WeaponPieces(Poe2LaterQuests.WeaponPieceKills.ToHashSet()).Count);
        // Every one of them is a death this server's bosses set.
        Assert.All(Poe2LaterQuests.WeaponPieceKills, k => Assert.Contains(Poe2LaterQuests.Bosses.Values, b => b.Kill.Contains(k)));
        // A save whose bosses died before the pieces were counted has them on its next entry.
        Assert.Contains("Act4WeaponPiecesObtained3", Session(true, Poe2LaterQuests.WeaponPieceKills.Take(3), null, Zarka).QuestFlags);
    }

    [Fact]
    public void The_hooded_one_reforges_the_weapon_before_the_player()
    {
        var mentor = new Poe2ServerObjects.ObjectType(Poe2QuestObjects.HoodedMentorDigsite, [.. NpcComponents, "StateMachine"],
            SharedStates: [.. new[] { "exists", "targetable" }.Select(n => new[] { System.Text.Json.JsonSerializer.SerializeToElement(n), System.Text.Json.JsonSerializer.SerializeToElement(0) })],
            Talk: [new(0, "Quests", Requires: ["ExcavationHoodedMentorWeaponForged"], Start: ["ExcavationHoodedMentorWeaponForgedSeen"], Script: "triggerer.FinishNPCChat();")]);
        InstanceSessionPoe2 Forge(params string[] flags)
        {
            var s = new InstanceSessionPoe2(new PlayerObjectPoe2(GridX: 200, GridY: 200, Life: 100, Mana: 30, ClassRow: 6), walkSpeed: 10,
                serverObjects: [Poe2ServerObjects.Of(mentor, 210, 200)], questFlags: flags, quests: Quests, area: G2Town)
                { LaterActsTravel = true, QuestTriggers = [.. Poe2QuestMarkers.Triggers([new(Poe2QuestObjects.HoodedMentorDigsite, null, null, 210, 200, 0)])] };
            s.Handle(AreaGenerated, 0);
            return s;
        }
        var early = Forge();
        early.Tick(1);
        Assert.Equal(0, early.ServerObjects[0].State("exists"));               // the First Herald still stands

        var on = Forge("ExcavationFirstHeraldDefeated");
        on.Tick(1);
        Assert.Equal((1, 0), (on.ServerObjects[0].State("exists"), on.ServerObjects[0].State("targetable")));
        on.Tick(18);
        Assert.DoesNotContain("ExcavationHoodedMentorWeaponForged", on.QuestFlags);
        on.Tick(18.3);
        Assert.Contains("ExcavationHoodedMentorWeaponForged", on.QuestFlags);
        Assert.Equal(1, on.ServerObjects[0].State("targetable"));
    }

    [Fact]
    public void The_soul_core_in_the_stone_altar_opens_the_waterways()
    {
        // quest-objects.json's row (build 27491293).
        var altar = Row("""
            {"id":"Metadata/Terrain/Gallows/Act3/3_2_1/Objects/WaterwaysUnlockControl","components":["Positioned","BaseEvents","Animated","MinimapIcon","InteractionAction","Transitionable"],
             "model":"Metadata/Terrain/Jungle/JungleExterior/Feature/WWAltar01.ao","interaction":{"size":3,"distance":30}}
            """);
        var without = Session(true, [], null, altar);
        Open(without, 0x1001);
        Assert.DoesNotContain("G3_2_2EntranceOpened", without.QuestFlags);

        var with = Session(true, ["VaalCrystalHeld"], null, altar);
        Assert.Equal(1, with.ServerObjects[0].TransitionState);
        Open(with, 0x1001);
        Assert.Contains("G3_2_2EntranceOpened", with.QuestFlags);
        Assert.Equal(2, with.ServerObjects[0].TransitionState);
    }

    [Fact]
    public void The_waterways_lever_lowers_the_water()
    {
        var lever = Row("""
            {"id":"Metadata/Terrain/Gallows/Act3/3_2_2/Objects/WaterLevelLever_FinalLever","components":["Positioned","BaseEvents","Animated","InteractionAction","StateMachine","MinimapIcon"],
             "model":"Metadata/Terrain/Dungeon/TreasureVault/TreasureVaultFloorLever/VaalLever.ao","sharedStates":[["water_level",0]],"interaction":{"size":5}}
            """);
        var session = Session(true, [], null, lever);
        Assert.Equal(0, session.ServerObjects[0].State("water_level"));
        session.Handle(AreaGenerated, 0);
        session.Handle(Click(0x1001), 0);
        session.Handle(InstanceCombatPoe2Tests.Release, 0);
        var sent = session.Tick(1);
        Assert.Contains("WaterLevelLowered", session.QuestFlags);
        // In place, through 1 (the pull) to 2 (pulled): the client plays both events.
        int machine = session.ServerObjects[0].ComponentIndex("StateMachine");
        int[] updates = [.. new[] { 1, 2 }.Select(v => sent.ToList().FindIndex(m => m.SequenceEqual(
            InstanceProgressionPoe2.ComponentUpdate(0x1001, (byte)machine, session.ServerObjects[0].WithState("water_level", v).StateMachineData()))))];
        Assert.True(updates[0] >= 0 && updates[1] > updates[0], string.Join(", ", updates));
        // Pulled on a later entry.
        Assert.Equal([2], Poe2ServerObjects.States(lever, new HashSet<string> { "WaterLevelLowered" }));
    }

    [Fact]
    public void Doryanis_force_interact_opens_alvas_dialogue_in_the_black_chambers()
    {
        var on = Session(true, [], null, DoryaniTalk, AlvaSanctum);
        Open(on, 0x1001);
        var sent = on.Handle(Option(0), 2);
        Assert.Equal(InstanceNpcsPoe2.Talk(0x1002), sent[^1]);
        Assert.Equal(0x1002u, on.TalkingTo);

        var off = Session(false, [], null, DoryaniTalk, AlvaSanctum);
        Open(off, 0x1001);
        Assert.DoesNotContain(InstanceNpcsPoe2.Talk(0x1002), off.Handle(Option(0), 2));
        Assert.Equal("alva_chamber", Poe2QuestTriggers.ForcedGlobal("triggerer.ForceInteractWithNPC( globals.alva_chamber );"));
        Assert.Null(Poe2QuestTriggers.ForcedNpc("triggerer.ForceInteractWithNPC( globals.alva_chamber );"));   // not an Act 1 global
    }

    [Fact]
    public void Boarding_the_caravan_grants_neither_a_gated_stops_visit_nor_never_set()
    {
        var session = Session(true, [], null);

        Assert.Contains("MarakethMysticVastiriOutskirtsArduraCaravanUnlocked", session.QuestFlags);
        Assert.Contains("Visited-G2_town", session.QuestFlags);
        Assert.DoesNotContain("Visited-G2_13", session.QuestFlags);   // "Find a Relic Altar" before any Barya
        Assert.DoesNotContain("Visited-G2_11", session.QuestFlags);
        Assert.Empty(Poe2LaterQuests.Granted(Quests, new("G2_11", 0x1111, 30, ["G2_town"], Act: 2)));
        // Act 1's camp is unchanged: Visited-G1_1 (the World panel's pin) and MillerDefeated.
        Assert.Equal(["MillerDefeated", "Visited-G1_1"], Poe2LaterQuests.Granted(Quests, new("G1_town", 0x3f70, 15, ["G1_1", "G1_2"], Town: true, Act: 1)));
    }

    [Fact]
    public void Meeting_zarka_without_the_later_acts_leaves_the_ruby_for_one_hand_in()
    {
        var ruby = new SavedItem(Main, 0, 0, Types[Ruby].Hash, 1);
        var off = Session(false, ["FlameRubyHeld"], [ruby], Zarka);
        Open(off, 0x1001);
        off.Handle(Goodbye, 2);
        Assert.Contains("FlameRubyHeld", off.QuestFlags);
        Assert.Single(off.MainInventory);
        var on = Session(true, off.QuestFlags, off.SavedItems, Zarka);
        Open(on, 0x1001);
        int used = 0;
        for (int i = 0; i < 2; i++)
            used += on.Handle(Option(4), 2 + 2 * i).Concat(on.Handle(Goodbye, 3 + 2 * i)).Count(m => m[0] == 0 && m[1] == 0xde);
        Assert.Equal(1, used);
        Assert.Empty(on.MainInventory);
        Assert.Contains("EyeOfTheTitanUsed", on.QuestFlags);
        Assert.DoesNotContain("FlameRubyHeld", on.QuestFlags);
    }

    [Fact]
    public void TalkingAboutTheForgemasterCannotDeliverOrConsumeTheHammer()
    {
        string[] killed = ["OswaldG3IntroSeen", "TreasureVaultBossDefeated"];
        foreach (bool carried in new[] { false, true })
        {
            var s = Session(true, carried ? [.. killed, "TreasureVaultHamerHeld"] : killed,
                carried ? [new SavedItem(Main, 0, 0, Types[Hammer].Hash, 1)] : [], Oswald);
            Open(s, 0x1001);
            var topic = s.ServerObjects[0].Talks[12];
            Assert.True(topic.Available(s.QuestFlags));
            Assert.Empty(topic.StartFlags);
            Assert.Empty(topic.FinishFlags);
            s.Handle(Option(12), 2);
            s.Handle(Goodbye, 3);
            Assert.DoesNotContain("TreasureVaultHamerDelivered", s.QuestFlags);
            Assert.DoesNotContain(Poe2Benches.VaalHammerUsed, s.QuestFlags);
            if (carried) Assert.Single(s.MainInventory);
            else Assert.Empty(s.MainInventory);
        }
        var stale = Session(true, [.. killed, "TreasureVaultHamerHeld"], [], Oswald);
        Open(stale, 0x1001);
        stale.Handle(Option(11), 2);
        stale.Handle(Goodbye, 3);
        Assert.DoesNotContain("TreasureVaultHamerDelivered", stale.QuestFlags);
    }

    [Fact]
    public void Meeting_oswald_is_no_delivery_and_the_hammer_goes_once()
    {
        var met = Session(true, [], null, Oswald);
        Open(met, 0x1001);
        met.Handle(Option(0), 2);
        met.Handle(Goodbye, 3);
        Assert.Contains("OswaldG3IntroSeen", met.QuestFlags);
        Assert.DoesNotContain("TreasureVaultHamerDelivered", met.QuestFlags);
        Assert.Equal(2, met.ServerObjects[0].TransitionState);

        var with = Session(true, [.. met.QuestFlags, "TreasureVaultHamerHeld"], [new SavedItem(Main, 0, 0, Types[Hammer].Hash, 1)], Oswald);
        Open(with, 0x1001);
        Assert.Single(with.MainInventory);                    // the second meeting takes nothing either
        with.Handle(Option(11), 2);
        with.Handle(Goodbye, 3);
        Assert.Empty(with.MainInventory);
        Assert.Contains("TreasureVaultHamerDelivered", with.QuestFlags);
        Assert.DoesNotContain("TreasureVaultHamerHeld", with.QuestFlags);

        var after = Session(true, with.QuestFlags, with.SavedItems, Oswald);
        Open(after, 0x1001);
        var flags = after.QuestFlags.Order().ToArray();
        after.Handle(Option(11), 2);
        after.Handle(Goodbye, 3);
        Assert.Equal(flags, after.QuestFlags.Order());
        Assert.Equal(2, after.ServerObjects[0].TransitionState);
    }

    [Fact]
    public void A_save_with_only_the_delivery_flags_gains_the_history_once_and_no_item()
    {
        foreach (string[] sparse in new[] { ["ZarkaA2RubyReceived"], ["TreasureVaultHamerDelivered"], new[] { "SanctumIntroNewHaveQuestTexts" } })
        {
            var one = Poe2LaterQuests.WithImplied(sparse).ToList();
            Assert.Equal(one, Poe2LaterQuests.WithImplied(one));
            var session = Session(true, one, null, Zarka, Oswald);
            session.Handle(AreaGenerated, 0);
            var again = Session(true, Poe2LaterQuests.WithImplied([.. session.QuestFlags]), session.SavedItems, Zarka, Oswald);
            again.Handle(AreaGenerated, 0);
            Assert.Equal(session.QuestFlags.Order(), again.QuestFlags.Order());
            Assert.Empty(again.MainInventory);
            Assert.DoesNotContain(again.QuestFlags, f => f is "FlameRubyHeld" or "TreasureVaultHamerHeld");
        }
    }
}
