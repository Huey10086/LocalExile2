using GameServer.Core.Protocol.Instance;

namespace GameServer.Core.World;

/// <summary>
/// The Act 1 quest objects of wave 102 (PORTING-POE2.md; the quest audit of wave 97 found them missing), served only with
/// <c>Game_POE2_QUEST_OBJECTS=1</c>: none of them has been seen live. Their components are the client's .ot chains
/// (data/poe2/quest-objects.json, scripts/re/poe2/quest_objects.py; the quest chests from data/poe2/chests.json), each
/// a list <see cref="ServerObjectPoe2"/> or <see cref="ChestObjectPoe2"/> writes in full.
/// <list type="bullet">
/// <item>The Red Vale's three rust obelisks (1_5 QuestChestBase, room lines of encounter_N.arm): a click activates the
/// next one (activate 1, quest_drop 1 then 2, unclickable 1, Transitionable 2), sets TreeOfSoulsRedValeObeliskSeen /
/// …Two / …Three and drops Runed Artifact 1–3. One whose artifact the character does not have is closed again on a later
/// entry (<see cref="Prepare"/>). The last one calls the Rust King (<see cref="RustKingSpot"/>) with Game_POE2_BOSSES.</item>
/// <item>The Tree of Souls' three rune stakes (1_4 TreeOfSoulsNailStake1–3, a tile .tmd's objects): with
/// TreeOfSoulsRunesTakenFromRenly (InteractionAction required_quest_flag) a click sets TreeOfSoulsRuneOne/Two/ThreeSpiked;
/// the third sets TreeOfSoulsMentorReleased (the Spikes item goes, its used flag).</item>
/// <item>The Grim Tangle's summon point (1_6 SummonAlly) and Una there (NPCs row 288, created under that Id with
/// Monsters/NPC/UnaGrimTangleSummon.ot's components, as the Tree's Una: her .ot names the Id in PlayTextAudio; BaseEvents
/// serialisation_start_flag <see cref="GrimTangleSummonFlag"/>): the click opens the point's portal (activated 1, in place),
/// sets UnaGrimTangleSummonAllySummoned and Una comes out of it (spawned 0, then 1: <see cref="Summons"/>); her option 0
/// sets UnaGrimTangleOpenRoots, and its DirtyStateMachine() sends her sing 1 in place (the song).</item>
/// <item>The Tree of Souls' "Summon Una" point (1_4 SummonAlly, a room line of tree_of_souls.arm; Render display_text
/// ControllerObjectDisplayTextSummonUna, Preload Metadata/NPC/Four_Act1/UnaTreeSummon, MinimapIcon hide_flag
/// UnaSummonAllySummoned) and the Una it summons (NPCs row 286, created under that Id with Monsters/NPC/UnaTreeSummon.ot's
/// components): the click sets UnaSummonAllySummoned, the point goes (activated 1) and Una steps out of its portal
/// (the point's model is player_portal/rig.ao, her spawned 0 plays portal_exit_01) at its cell, then spawned 1
/// (<see cref="Summons"/>). She holds the
/// tree's talk: "The Hooded One" (NPCTalk 151, NPCTextAudio 9759 UnaNewTreeQuestGive), "Gather the Runes" … The Hooded
/// One in the tree (NPCs row 300) has no NPCTalk row, no _10 base and no NPCAudios: only the barks HoodedOneHelpWild1–3
/// (NPCTextAudio 7704–7706, "Mortal! Please...!", "Help me...!", "Free me...!"), which no client script plays.</item>
/// <item>The "Summon Finn" points of the Hunting Grounds and Freythorn and the Finn each brings (<see cref="Summons"/>):
/// the click sets activated 1 and Finn (NPCs row 292 FinnHuntingGrounds / 293 FinnCanopy) comes out of the point's
/// portal (emerged 0, emerge_portal_01; emerged 1 at its end) with his options ("Ominous Altars", NPCTalk 208/209, which gives the quest and sends him through his portal;
/// "Freythorn" 210, "The King in the Mists" 211, the reward 212).</item>
/// <item>Leitis in Ogham Village (NPC/Four_Act1/ExecutionerFemaleNPC, villagearena_02.tmd): released 3 (idle, targetable)
/// once ExecutionerSlain is set; her option 1 (ReturnToClearfell, DirtyTransition) transitions her away.</item>
/// <item>The camp's crafting bench (CraftingBenchEzomyte) is <see cref="Poe2Benches"/>' (wave 106, Game_POE2_BENCHES=1):
/// its object, helpers, transition, window and league flag. With the quest objects on, Renly's option 24 (his tools
/// hand-in, globals.craftingbench.DirtyTransition()) still takes the tools and sets <see cref="BenchToolsUsed"/>.</item>
/// <item>The quest chests (<see cref="Chests"/>): Una's Lute Box (a named point of 1_13_1 feature_una_quest_01.arm) gives
/// the Lute and sets UnaLuteSeenLute; the Blacksmith's Chest (1_13 blacksmith.arm) gives Renly's tools (ours: no table
/// names them).</item>
/// <item>The memorial gate: no object of build 26744644 places it (1_7 GraveyardArenaDoor); the gate's blockers
/// (GraveyardArenaDoorBlocker, Positioned unblock_quest_flag_all GraveyardKeysUsed) mark it, and coming near them with
/// both key pieces sets GraveyardKeysUsed (the keys go, their used flag) and BitterGuyGraveyardGateOpened
/// (<see cref="Trigger"/>).</item>
/// </list>
/// Left out: the ritual altars (Buffs and Life components), Lachlann (a monster-shaped NPC), the altars' rituals.
/// </summary>
public static class Poe2QuestObjects
{
    public const string DefaultPath = "data/poe2/quest-objects.json";

    /// <summary>Whether the Gateway serves them (<c>Game_POE2_QUEST_OBJECTS=1</c>).</summary>
    public static bool Enabled => Environment.GetEnvironmentVariable("Game_POE2_QUEST_OBJECTS") == "1";

    /// <summary>The camp's bench: <see cref="Poe2Benches"/> owns it (wave 106); <see cref="Merge"/> leaves its row out.</summary>
    public const string CraftingBench = Poe2Benches.SalvageBenchPath;
    public const string WoundedMan = "Metadata/Terrain/Gallows/Act1/1_1/Objects/TutorialNPCZombie";
    public const string Obelisk = "Metadata/Terrain/Gallows/Act1/1_5/Objects/QuestChestBase";
    public const string SummonAllyGrimTangle = "Metadata/Terrain/Gallows/Act1/1_6/Objects/SummonAlly";
    public const string UnaGrimTangle = "Metadata/NPC/Four_Act1/UnaGrimTangleSummon";
    public const string SummonAllyTree = "Metadata/Terrain/Gallows/Act1/1_4/Objects/SummonAlly";
    public const string UnaTree = "Metadata/NPC/Four_Act1/UnaTreeSummon";

    /// <summary>The flag the Tree of Souls' summon point sets (its MinimapIcon hide_flag).</summary>
    public const string UnaTreeSummoned = "UnaSummonAllySummoned";

    /// <summary>The flag the Grim Tangle's summon point sets.</summary>
    public const string UnaGrimTangleSummoned = "UnaGrimTangleSummonAllySummoned";

    public const string SummonFinnHuntingGrounds = "Metadata/Terrain/Gallows/Act1/1_11/Objects/SummonFinn";
    public const string SummonFinnFreythorn = "Metadata/Terrain/Gallows/Act1/1_12/Objects/SummonFinn";
    public const string SummonFinnBoss = "Metadata/Terrain/Gallows/Act1/1_12/Objects/SummonFinnBoss";
    public const string FinnHuntingGrounds = "Metadata/NPC/Four_Act1/FinnHuntingGrounds";
    public const string FinnCanopy = "Metadata/NPC/Four_Act1/FinnCanopy";

    /// <summary>QuestFlags row 4537, the Hunting Grounds summon's flag. No client file names it; the name follows the
    /// summon points' own hide_flags (3_2_1 SummonAlly SummonedAlvaWaterways, 3_2_2 SummonedServiWaterways, 4_2_2
    /// SummonedTujenJourneysEnd, 4_13 Act4DannigSummonedTreasureIsland), and it is the only Finn summon flag.</summary>
    public const string FinnHuntingGroundsSummoned = "SummonedFinnHuntingGround";

    /// <summary>The flag CanopyBossRitualAltar is cleansed with: QuestStates 94 (Ominous Altars) "You have found the King
    /// in the Mists guarding the final Ritual Altar in Freythorn. Defeat him to cleanse the altar.", 93 "You have
    /// defeated the King in the Mists and cleansed the Ritual Altars in Freythorn"; the treant's kill flag.</summary>
    public const string FreythornBossDefeated = "CanopyQuestBossDefeated";
    public const string Leitis = "Metadata/NPC/Four_Act1/ExecutionerFemaleNPC";
    public const string Lutebox = "Metadata/Chests/QuestChests/Una/Lutebox";
    public const string BlacksmithChest = "Metadata/Terrain/Gallows/Act1/1_13_2/Objects/BlacksmithChest";
    /// <summary>1.0's two Lachlanns, both on one cell of 1_7's arena_gate.arm: the one waiting at the Memorial Gate, who
    /// gives the quest (visible 0 with GraveyardKeysUsed), and the monster-shaped one who takes his place then (visible 1
    /// with it).</summary>
    public const string LachlannAtGate = Poe2ClientFunctions.LachlannGate, LachlannFollowing = Poe2ClientFunctions.Lachlann;
    public const string GateBlocker = "Metadata/Terrain/Gallows/Act1/1_7/Objects/GraveyardArenaDoorBlocker";
    public const string BenchTools = "Metadata/Items/QuestItems/Gallows/Act1/CraftingBenchTools";

    /// <summary>The league flag the bench's client part needs, kept server-side among the character's flags.</summary>
    public const string BenchToolsUsed = "CraftingBenchToolsUsed";

    public static readonly string[] Stakes =
    [
        "Metadata/Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake1",
        "Metadata/Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake2",
        "Metadata/Terrain/Gallows/Act1/1_4/Objects/TreeOfSoulsNailStake3",
    ];

    public static readonly string[] SpikedFlags = ["TreeOfSoulsRuneOneSpiked", "TreeOfSoulsRuneTwoSpiked", "TreeOfSoulsRuneThreeSpiked"];
    public static readonly string[] ObeliskFlags = ["TreeOfSoulsRedValeObeliskSeen", "TreeOfSoulsRedValeObeliskSeenTwo", "TreeOfSoulsRedValeObeliskSeenThree"];
    public static readonly string[] Runes =
    [
        "Metadata/Items/QuestItems/Gallows/Act1/RunedArtifact1",
        "Metadata/Items/QuestItems/Gallows/Act1/RunedArtifact2",
        "Metadata/Items/QuestItems/Gallows/Act1/RunedArtifact3",
    ];

    /// <summary>The quest-object types the server-objects table gets.</summary>
    public static IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> Load(string path = DefaultPath)
    {
        var types = Poe2ServerObjects.Load(path);
        // A file written before 2026-12-01 has the Grim Tangle's Una under her .ot path: she is created under her NPCs
        // Id now (the client keys her options on it), with that row's components and talk.
        if (types.TryGetValue(UnaGrimTangleOt, out var old) && !types.ContainsKey(UnaGrimTangle))
            types = new Dictionary<string, Poe2ServerObjects.ObjectType>(types, StringComparer.OrdinalIgnoreCase)
                { [UnaGrimTangle] = old with { Id = UnaGrimTangle, Ot = UnaGrimTangleOt } };
        return types;
    }

    /// <summary>The Grim Tangle's Una's .ot (NPCs row 288's Metadata), the id an older quest-objects.json has her under.</summary>
    public const string UnaGrimTangleOt = "Metadata/Monsters/NPC/UnaGrimTangleSummon";

    // The gauntlets' goal: its .ot says that the client makes it itself, so it is never sent, whatever quest-objects.json has. The
    // trial takes its place from the room's terrain.
    private const string TrialGoal = "Metadata/Terrain/Leagues/Sanctum/Objects/SanctumProxGoal";

    // Keep the generated trial devices out of the campaign unless its server has enabled the routes.
    private static readonly HashSet<string> TrialObjects = new(StringComparer.OrdinalIgnoreCase)
    {
        "Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumRelicDevice",
        "Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumRelicDeviceDummy",
        "Metadata/Terrain/Gallows/Act2/2_13/Objects/SanctumMapDevice",
        "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumAscendancyDeviceFloor1",
        "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumEncounterTimerLever",
        "Metadata/Terrain/Gallows/Leagues/Sanctum/Objects/SanctumGenericLever",
        "Metadata/Monsters/MarakethSanctumTrial/Hazards/HourglassLethal",
        "Metadata/Monsters/MarakethSanctumTrial/Hazards/PortalRitual",
    };

    /// <summary>The server objects' types with the quest objects' added (the server-objects table wins on a clash). The
    /// camp's bench, which quest-objects.json also holds, is left out: <see cref="Poe2Benches"/> serves it with its
    /// helpers, its transition and its window, only with Game_POE2_BENCHES=1, so one switch decides it. So are the types the
    /// client makes itself (<see cref="Poe2ServerObjects.ObjectType.ClientMade"/>), which must never be sent.</summary>
    public static IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> Merge(IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types,
        IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> quest, bool? desertedPost = null, bool? explosives = null, bool trials = false)
    {
        var merged = new Dictionary<string, Poe2ServerObjects.ObjectType>(StringComparer.OrdinalIgnoreCase);
        bool Served(string type) => (trials || !TrialObjects.Contains(type)) && !string.Equals(type, TrialGoal, StringComparison.OrdinalIgnoreCase)
            && ((desertedPost ?? Poe2DesertedPost.Enabled) || !Poe2DesertedPost.Types.Contains(type))
            && ((explosives ?? Poe2Expedition.Enabled) || !Poe2Expedition.Types.Contains(type));
        foreach (var (k, v) in quest)
            if (Served(k) && !v.ClientMade && !Poe2Benches.Types.Any(b => string.Equals(b.Id, k, StringComparison.OrdinalIgnoreCase))) merged[k] = v;
        foreach (var (k, v) in types) if (Served(k)) merged[k] = v;
        return merged;
    }

    // ---- Act 6's dreams (G6_2, G6_3, G6_4) ----
    // QuestStates 1548 to 1542 and the same for the other two: "Speak to the Hooded One" (AsalaCocoonSeen), "Find a way to free
    // Asala" (A6HoodedOneFirstDreamSeen, or DreamBarrierActivatedJustNow), the boss, "Open the Cocoon"
    // (AsalasNightmareBossKilledJustNow), "Speak to Asala" (AsalasNightmareRescued), then her talk.
    // Before ServerRules, which reads Dreams: static fields are set in the order they stand in.
    /// <summary>A dream: the sleeper at its entrance, the cocoon at its end with the two who stand there, and its flags.</summary>
    public sealed record Dream(string Sleeper, string Cocoon, string Freed, string HoodedMentor, string SeenFlag, string KilledFlag,
        string RescuedFlag, string TalkFlag);

    const string Act6 = "Metadata/NPC/Four_Act6/", Terrain6 = "Metadata/Terrain/Gallows/Act6/";
    public static readonly Dream[] Dreams =
    [
        new(Act6 + "AsalaDream", Terrain6 + "6_2/Objects/AsalaDreamCocoon", Act6 + "AsalaDreamRescue", Act6 + "HoodedMentorAsalaRescue",
            "AsalaCocoonSeen", "AsalasNightmareBossKilledJustNow", "AsalasNightmareRescued", "AsalasNightmareAwokenTalkSeen"),
        new(Act6 + "DoryaniDream", Terrain6 + "6_3/Objects/DoryaniDreamCocoon", Act6 + "DoryaniDreamRescue", Act6 + "HoodedMentorDoryaniRescue",
            "DoryaniCocoonSeen", "DoryaniNightmareBossKilledJustNow", "DoryaniRedRealmRescued", "DoryaniNightmareAwokenTalkSeen"),
        new(Act6 + "TavakaiDream", Terrain6 + "6_4/Objects/TavakaiDreamCocoon", Act6 + "TavakaiDreamRescue", Act6 + "HoodedMentorTavakaiRescue",
            "TavakaiCocoonSeen", "TavakaiNightmareBossKilledJustNow", "TavakaiNightmareRescued", "TavakaiNightmareAwokenTalkSeen"),
    ];
    public const string HoodedMentorCocoon = Act6 + "HoodedMentorCocoon", HoodedMentorExpanse = Act6 + "HoodedMentorPathOfExileSummon",
        DreamBarrier = "Metadata/Effects/Environment/Act6_FOUR/G6_2/TrailOfWorship/DreamBarrier";

    /// <summary>The Hooded One on an island of Act 4, come for the piece of the weapon its boss had (QuestStates 368 to 371
    /// "Witness The Hooded One", 361 to 364): his type, the boss's kill flag, the summon's and the one after which he is gone.</summary>
    public sealed record PieceMentor(string Npc, string Killed, string Summoned, string SeenBefore);

    public static readonly PieceMentor[] PieceMentors =
    [
        new(Port + "HoodedMentorVolcanicWarrensSummon", "Act4GoblinGiantBossKilledJustNow", "Act4HoodedMentorSummonedVolcanicWarrens", "Act4VolcanicWarrensHoodedMentorSeenBefore"),
        new(Port + "HoodedMentorSolitaryConfinementSummon", "Act4PrisonerKilledJustNow", "Act4HoodedMentorSummonedSolitaryConfinement", "Act4PrisonerHoodedMentorSeenBefore"),
        new(Port + "HoodedMentorShrikeIslandSummon", "G4_7-ScourgeSkiesTrophyKilledJustNow", "Act4HoodedMentorSummonedShrikeIsland", "Act4ShrikeIslandHoodedMentorSeenBefore"),
        new(Port + "HoodedMentorSingingCavernsSummon", "Act4SirenKilledJustNow", "Act4HoodedMentorSummonedSingingCaverns", "Act4SirenHoodedMentorSeenBefore"),
    ];

    /// <summary>A visit's own flag: with it the sleeper at a dream's entrance is hidden, in all three dreams, so it does not
    /// outlast the visit.</summary>
    public const string DreamBarrierFlag = "DreamBarrierActivatedJustNow";

    /// <summary>The people whose talk sends their change in place to start a walk along links this server does not send:
    /// they are created again instead, gone.</summary>
    public static readonly IReadOnlySet<string> WalkOff = Dreams.Select(d => d.Freed).ToHashSet(StringComparer.OrdinalIgnoreCase);

    static (string, int, string)[] CocoonRules(Dream d) => [("usable", 1, d.KilledFlag), ("activated", 1, d.RescuedFlag)];
    static (string, int, string)[] FreedRules(Dream d) => [("cocoon", 0, d.RescuedFlag), ("talk_complete", 1, d.TalkFlag)];
    static (string, int, string)[] RescuerRules(Dream d) => [("hidden", 0, d.RescuedFlag), ("talk_complete", 1, d.TalkFlag)];

    /// <summary>The server's own state rules, after the .ot's (a later rule wins): what the real server's scripts set.</summary>
    public static readonly IReadOnlyDictionary<string, (string State, int Value, string Flag)[]> ServerRules =
        new Dictionary<string, (string, int, string)[]>(StringComparer.OrdinalIgnoreCase)
        {
            [WoundedMan] = [("disabled", 1, "SamuelZombieAttackSeen"), ("active", 1, "SamuelZombieAttackSeen")],
            // The Verisium lies in the well then (create_state_activated_1: idle_full).
            [Poe2DesertedPost.Well] = [("activated", 1, Poe2DesertedPost.VerisiumComplete)],
            // Plunder's Point after the detonation: the plunger down, the watchtower's wall gone, whose way opens with the same flag. That
            // the wall falls with the flag and not with a blast near it is ours: nobody can miss it with his explosives.
            [Poe2Expedition.Detonator] = [("activated", 1, Poe2Expedition.Detonated)],
            [Poe2Expedition.Wall] = [("expedition_detonated", 1, Poe2Expedition.Detonated)],
            [Leitis] = [("released", 3, "ExecutionerSlain")],
            // Rudja dead, the cage can be opened; both stay as the click left them once he has spoken.
            [RisuCage] = [("interactable", 1, "RudjaFoundryDefeated"), ("open", 1, "DefectorTalkedToAtGates")],
            [Risu] = [("freed", 1, "DefectorTalkedToAtGates")],
            // The summoned Unas' spawned is the summon's (Summons): 0 out of the portal, 1 at the clip's end; on a later
            // entry Prepare creates them in 1. The points stay gone (create_state_activated_1 hides them).
            [SummonAllyGrimTangle] = [("activated", 1, UnaGrimTangleSummoned)],
            [SummonAllyTree] = [("activated", 1, UnaTreeSummoned)],
            [Stakes[0]] = [("ready", 1, "TreeOfSoulsRunesTakenFromRenly"), ("stabbed", 1, SpikedFlags[0])],
            [Stakes[1]] = [("ready", 1, "TreeOfSoulsRunesTakenFromRenly"), ("stabbed", 1, SpikedFlags[1])],
            [Stakes[2]] = [("ready", 1, "TreeOfSoulsRunesTakenFromRenly"), ("stabbed", 1, SpikedFlags[2])],
            // Summoned already (on a later entry): the point stays gone (create_state_activated_1 hides it).
            [SummonFinnHuntingGrounds] = [("activated", 1, FinnHuntingGroundsSummoned)],
            // The boss altar is cleansed with the King's death (QuestStates 93/94): the point by it shows then.
            [SummonFinnBoss] = [("visible", 1, FreythornBossDefeated)],
            // The Cradle: active 1 makes the sarcophagus a target with the quest indicator, 2 ends that. Innocence and the
            // Hooded One come with its use (spawned 1 plays their entrance, 2 shows their icons: UseQuestObject sends both),
            // his talk "Our Duty" starts the transfer (its script's Delay( 44 ) is cradle_transfer_01's 43.7 s) and the
            // Hooded One's "Sacrifice" ends the sequence: both leave (portal 1; their Positioned unblocks with that flag).
            [CradleSarcophagus] = [("active", 1, "CradleOfTheNineBossDefeatedJustNow"), ("active", 2, "Act5CradleSarcophagusInteracted")],
            [InnocenceCradle] = [("spawned", 2, "Act5CradleSarcophagusInteracted"), ("targetable", 1, "Act5CradleSarcophagusInteracted"),
                ("targetable", 0, "Act5CradleInnocenceTalkSeen"), ("transfer", 1, "Act5CradleInnocenceTalkSeen"), ("portal", 1, "Act5CradleSequenceComplete")],
            [HoodedMentorCradle] = [("spawned", 2, "Act5CradleSarcophagusInteracted"), ("transfer", 1, "Act5CradleInnocenceTalkSeen"),
                ("portal", 1, "Act5CradleSequenceComplete")],
            // migraine 0 cannot be clicked; 1 plays his collapse, after which the client goes on to 2.
            [HoodedMentorHarbour] = [("migraine", 1, "A5HoodedMentorOriathHarbourSeen")],
            // Cedrus: freed 1 (a target after his thanks), 2 once he has spoken (his option's SetStateTo( freed, 2 )).
            [CedrusCross] = [("enabled", 1, "CedrusSeen"), ("enabled", 0, "CedrusFreed")],
            [CedrusHarbour] = [("freed", 1, "CedrusFreed"), ("freed", 2, "CedrusIntroductionSeen")],
            // The town's three play their greeting and the Hooded One's coming (sin_descend, descend), and give way to the
            // people who stay. They would walk there, along links this server does not send, so they are gone at once
            // (create_state_walk_1, create_state_hide_1).
            [CedrusTownIntro] = [("hug", 1, TownGreeting), ("sin_descend", 1, "CedrusIntroductionTownSeen"), ("walk", 1, TownDirections)],
            [ElwynianTownIntro] = [("hug", 1, TownGreeting), ("sin_descend", 1, "CedrusIntroductionTownSeen"), ("walk", 1, TownDirections)],
            [HoodedMentorTownIntro] = [("descend", 1, "CedrusIntroductionTownSeen"), ("hide", 1, TownDirections)],
            [CedrusTown] = [("hide", 0, TownDirections)],
            [ElwynianTown] = [("hide", 0, TownDirections)],
            [HoodedMentorTown] = [("hide", 0, TownDirections), ("cradle_hide", 1, "CradleOfTheNineBossDefeated")],
            [HoodedMentorTownHoodDown] = [("hide", 0, "CradleOfTheNineBossDefeated")],
            [Bust(1)] = [("open", 1, "DominusBustHeldBefore1")], [Bust(2)] = [("open", 1, "DominusBustHeldBefore2")],
            [Bust(3)] = [("open", 1, "DominusBustHeldBefore3")], [Bust(4)] = [("open", 1, "DominusBustHeldBefore4")],
            [Plinth(1)] = [("activated", 1, "DominusBustUsed1")], [Plinth(2)] = [("activated", 1, "DominusBustUsed2")],
            [Plinth(3)] = [("activated", 1, "DominusBustUsed3")], [Plinth(4)] = [("activated", 1, "DominusBustUsed4")],
            // The dreams: the cocoon opens with the click, which frees the sleeper and brings the Hooded One; both are gone once
            // the sleeper has spoken. At the entrance the Hooded One comes (show 1) when the sleeper is seen; 3 is his .ot's own.
            [Dreams[0].Cocoon] = CocoonRules(Dreams[0]), [Dreams[0].Freed] = FreedRules(Dreams[0]), [Dreams[0].HoodedMentor] = RescuerRules(Dreams[0]),
            [Dreams[1].Cocoon] = CocoonRules(Dreams[1]), [Dreams[1].Freed] = FreedRules(Dreams[1]), [Dreams[1].HoodedMentor] = RescuerRules(Dreams[1]),
            [Dreams[2].Cocoon] = CocoonRules(Dreams[2]), [Dreams[2].Freed] = FreedRules(Dreams[2]), [Dreams[2].HoodedMentor] = RescuerRules(Dreams[2]),
            [HoodedMentorCocoon] = [("show", 1, Dreams[0].SeenFlag), ("show", 1, Dreams[1].SeenFlag), ("show", 1, Dreams[2].SeenFlag),
                ("show", 3, "A6HoodedOneFirstDreamSeen")],
            // The Eternal Pantheon: the two show with the summon, Innocence can be spoken to once he is met, and all three
            // leave with Cedrus' directions. Their walk to him is a server script's and is not played.
            [CedrusPantheon] = [("spawned", 1, PantheonSummoned), ("portal", 1, PantheonDirections)],
            [HoodedMentorPantheon] = [("spawned", 1, PantheonSummoned), ("portal", 1, PantheonDirections)],
            [InnocenceTemple] = [("targetable", 1, "Act5PantheonSpeakToInnocence"), ("free", 1, "InnocenceMetSequenceSeen"), ("portal", 1, PantheonDirections)],
            // spawned 2 is where he can be spoken to (his .ot).
            [HoodedMentorLumerius] = [("spawned", 2, "Act5HoodedMentorSummonedLumerius")],
            [HoodedMentorBeast] = [("spawned", 2, "Act6BeastKilledJustNow")],
            [HangingBody] = [("open", 1, BodyDropped)],
            [WaterwaysLever] = [("water_level", 2, "WaterLevelLowered")],
            // The Halani Gates: the mechanisms used, the gates open.
            [GatesSwitch] = [("activated", 1, FirstGateOpened)], [GatesSwitch2] = [("activated", 1, SecondGateOpened)],
            [GatesGate1] = [("open", 1, FirstGateOpened)], [GatesGate2] = [("open", 1, SecondGateOpened)],
            // Jiquani's Machinarium: the small Soul Core placed in the altar.
            [MachinariumPedestal] = [("activate", 1, "UpperMachinariumDoorOpen")],
            // The Hooded One comes for a weapon piece: 3 is where he can be spoken to, 4 (his own rule) the leaving.
            [PieceMentors[0].Npc] = PieceRules(PieceMentors[0]), [PieceMentors[1].Npc] = PieceRules(PieceMentors[1]),
            [PieceMentors[2].Npc] = PieceRules(PieceMentors[2]), [PieceMentors[3].Npc] = PieceRules(PieceMentors[3]),
            // Out of the ground with Magnus dead (create_state_activated_1), pulled (2) and down again.
            // Its client part is targetable only once Cedrus is at his place (cedrus_position), whose walk is not served.
            [SeaGateLever] = [("cedrus_position", 1, "NobleTerracesBossDefeatedJustNow"), ("activated", 1, "NobleTerracesBossDefeatedJustNow"), ("activated", 2, SeaGateOpened)],
            [HoodedMentorDigsite] = [("exists", 1, "ExcavationHoodedMentorSeen"), ("targetable", 1, "ExcavationHoodedMentorWeaponForged")],
            [NavaliBody] = [("active", 1, "NavaliCorpseActivated")],
            // on_or_create_state_active_1 ends its use.
            [KinarhaShrine] = [("active", 1, KinarhaActivated)],
            [WaterWheel] = [("active", 1, WaterWheelRestarted)], [WaterWheelNests] = [("active", 1, WaterWheelRestarted)],
            [NavaliEye] = [("summoned", 1, "NavaliCorpseActivated")],
            [ElderCage] = [("interactable", 1, "G4_1_2GoblinGiantBossKilled"), ("open", 1, ElderCageOpened)],
            [ElderWarrens] = [("freedom", 1, ElderCageOpened)],
            [ElderCaverns] = [("freedom", 2, "G4_3_2SirenBossKilled")],
            [ElderShrike] = [("freedom", 2, "G4_7ScourgeKilled")],
            [SummonAlvaZiggurat] = [("visible", 1, "G3_12KilledBoss"), ("activated", 1, "ZigguratSummonedAlva")],
            // The burned goddess plays burn_01 once (on_state_burned_1); a later entry creates her charred.
            [Poe2LaterQuests.Goddesses[0]] = [("burned", 1, Poe2LaterQuests.GoddessBurned)],
            [Poe2LaterQuests.Goddesses[1]] = [("burned", 1, Poe2LaterQuests.GoddessBurned)],
            [Poe2LaterQuests.Goddesses[2]] = [("burned", 1, Poe2LaterQuests.GoddessBurned)],
        };

    /// <summary>A summon point's ally: the NPC type the point brings (its .ot's Preload preload_object), the state that
    /// shows the NPC once it is there, the flag the click sets (null: none, the summon lasts the instance), and how long
    /// (ms) the ally comes out of the portal before that state goes to 1.
    /// <para>The ally is created in the state's 0, whose client event plays the way out of the portal
    /// (FinnHuntingGrounds / FinnCanopy.ot <c>on_or_create_state_emerged_0</c>: emerge_portal_01;
    /// Monsters/NPC/UnaTreeSummon / UnaGrimTangleSummon.ot <c>on_or_create_state_spawned_0</c>: portal_exit_01, both
    /// untargetable), and the state goes to 1 at that clip's end (<see cref="EmergeMs"/>): the clips are "once" clips of
    /// the rigs (<c>Art/Models/NPC/Finn/rig.amd</c> emerge_portal_01 2666 ms, <c>Art/Models/NPC/Una/rig.amd</c>
    /// portal_exit_01 2666 ms), whose ends the .ot hands to idle_01 itself (<c>on_end_emerge_portal_01</c>), the idle the
    /// state 1 event starts with targeting. The same .ot files time their other hand-overs by their clips' lengths
    /// (Finn's on_state_depart_1 hides him <c>Delay( 2.933 )</c> after leave_through_portal_01, 2933 ms in the same
    /// rig). That the real server's timer is the clip length is that reading; no file states the server's
    /// delay.</para></summary>
    public sealed record Summon(string Npc, string State, string? Flag, int EmergeMs)
    {
        /// <summary>The state's value once the ally is there: Act 5's Cedrus can be spoken to from 2 on (his .ot disables him in
        /// 1, his arrival).</summary>
        public int There { get; init; } = 1;
    }

    /// <summary>emerge_portal_01 of Art/Models/NPC/Finn/rig.amd and portal_exit_01 of Art/Models/NPC/Una/rig.amd
    /// (build 26744644: "once", 2666 ms each).</summary>
    public const int FinnEmergeMs = 2666, UnaPortalExitMs = 2666;

    /// <summary>
    /// The "Summon Finn" points (served since 2026-12-01). Each is a room line of a ritual room, beside the room's ritual
    /// altar: 1_11 ritual_01..05.arm (HuntingGroundsRitualAltar, the point tagged "finn_summon"), 1_12 ritual_1..3_0N.arm
    /// (CanopyRitualAltar), and SummonFinnBoss in 1_12 arena_bloodsparrow.arm (CanopyBossRitualAltar). Their .ot preloads
    /// the Finn they bring (Preload preload_object FinnHuntingGrounds / FinnCanopy: NPCs rows 292 / 293); a click sets
    /// activated 1 (on_state_activated_1 plays the portal) and Finn is created at the point's cell in emerged 1
    /// (on_or_create_state_emerged_1: minimap icon, targetable, idle).
    /// <para>What shows a point is the server's: its visible starts at 0 and, unlike the other summon points
    /// (1_4 / 1_6 SummonAlly: visible = 1 and a per_player_quest_flag_state_visible_0 rule), has no quest-flag rule;
    /// the altars' own StateMachine (current_state 0 inactive, 1 ready, 2 active, 3 finished, 4 finished and bought) is
    /// server_only, and no client file or client string (finn_summon, SummonedFinn) names the link. The boss point is
    /// shown with the boss altar's cleansing (<see cref="FreythornBossDefeated"/>). Freythorn's others are
    /// shown when the altar beside them is finished (recorded on the official server, 28 Dec, 1.0.1: <see cref="Poe2RitualAltars"/>). The Hunting
    /// Grounds' altars are not served: their points are shown from the start (<see cref="ServerDefaults"/>). The altars (HuntingGroundsRitualAltar.ot, CanopyRitualAltar.ot:
    /// InanimateObject with Stats and Life, current_state 0 monsters around, 1 ready, 2 the revived monsters' fight, 3
    /// finished, 4 a reward bought) are the Ritual league's encounter.</para>
    /// <para>The "Summon Una" points of the Tree of Souls (1_4 SummonAlly, Preload UnaTreeSummon) and the Grim Tangle
    /// (1_6 SummonAlly, Preload UnaGrimTangleSummon) are the same kind of object: their on_state_activated_1 opens the
    /// portal (PlayAnimationByIndex 3, then 2) and their Una comes out of it in spawned 0. Before, the Tree's Una was
    /// created at the click already in spawned 1 and the point created again (its create_state_activated_1 only hides
    /// it), and the Grim Tangle's Una stood there from the area's start in spawned 0.</para>
    /// </summary>
    public static readonly IReadOnlyDictionary<string, Summon> Summons = new Dictionary<string, Summon>(StringComparer.OrdinalIgnoreCase)
    {
        [SummonFinnHuntingGrounds] = new(FinnHuntingGrounds, "emerged", FinnHuntingGroundsSummoned, FinnEmergeMs),
        [SummonFinnFreythorn] = new(FinnCanopy, "emerged", null, FinnEmergeMs),
        [SummonFinnBoss] = new(FinnCanopy, "emerged", null, FinnEmergeMs),
        [SummonAllyTree] = new(UnaTree, "spawned", UnaTreeSummoned, UnaPortalExitMs),
        [SummonAllyGrimTangle] = new(UnaGrimTangle, "spawned", UnaGrimTangleSummoned, UnaPortalExitMs),
        // Act 5's points: visible 0 with the flag here (their own .ot rules). Cedrus is there at once: his arrival
        // (portal_arrive_01) is a server script's to play. The Cradle's .ot preloads the Plaza's other Cedrus; its own is the one
        // with the Cradle's options. Elwynian, whom the Estates' point brings too, is an ally that fights and is not served.
        [SummonCedrusPlaza] = new(Act5 + "CedrusPlazaOfPatrons", "spawned", "SummonedCedrusPlazaOfPatrons", 0) { There = 2 },
        [SummonCedrusEstates] = new(Act5 + "CedrusEstates", "spawned", "CedrusSummonedEstates", 0) { There = 2 },
        [SummonCedrusCradle] = new(Act5 + "CedrusCradleOfTheNine", "spawned", "SummonedCedrusCradleOfTheNine", 0) { There = 2 },
        [SummonAlvaZiggurat] = new(AlvaZiggurat, "spawned", "ZigguratSummonedAlva", AlvaEmergeMs),
        // Act 3's and Act 4's other points: the ally is there at once, its way out of the portal (the Emerge action) is a server
        // script's to play. Spawned 1 disables them (their .ot), so they are there in 2, transitioned; Oswald in 1.
        [SummonAlvaWaterways] = new(Act3 + "AlvaWaterwaysSummon__", "spawned", "SummonedAlvaWaterways", 0) { There = 2 },
        [SummonServiWaterways] = new(Act3 + "ServiWaterwaysSummon", "spawned", "SummonedServiWaterways", 0) { There = 2 },
        [SummonAlvaMachinarium] = new(AlvaMachinarium, "spawned", "AlvaG3MachinariumSummonAllySummoned", 0) { There = 2 },
        [SummonAlvaSanctum] = new(AlvaSanctum, "spawned", "AlvaG3_6_2SummonAlvaSummoned", 0) { There = 2 },
        [SummonOswaldVault] = new(Act3 + "OswaldTreasureVaultSummon", "spawned", "TreasureVaultSummonedOswald", 0),
        // Farrow in the Deserted Post: he has no state for his arrival, and stays untargetable (targetable 0): no options of his own.
        [Poe2DesertedPost.Summon] = new(Poe2DesertedPost.Farrow, "targetable", Poe2DesertedPost.FarrowSummoned, 0) { There = 0 },
        [SummonTujenJourneysEnd] = new("Metadata/NPC/Four_Act4/TujenJourneysEndSummon", "spawned", "SummonedTujenJourneysEnd", 0) { There = 2 },
    };

    /// <summary>Whether the type is an ally a summon point brings (created only by the click).</summary>
    public static bool IsSummoned(string type) =>
        Summons.Values.Any(s => string.Equals(s.Npc, type, StringComparison.OrdinalIgnoreCase));

    /// <summary>The state values the server starts a type with over its .ot defaults: the ritual altars' "Summon Finn"
    /// points shown (see <see cref="Summons"/>: the altars are not served, so nothing else would show them).</summary>
    public static readonly IReadOnlyDictionary<string, (string State, int Value)[]> ServerDefaults =
        new Dictionary<string, (string, int)[]>(StringComparer.OrdinalIgnoreCase)
        {
            // The base prisoner and one alternate share a position. Only the base one stands to talk.
        [Rafe] = [("standing", 1)],
        [WoundedMan] = [("disabled", 0)],
            [SummonFinnHuntingGrounds] = [("visible", 1)],
            [SummonFinnFreythorn] = [("visible", 1)],
            // NPCExplorerBase.ot disables her until intro_finished 1; periodic_inspect 1 shows her icon and enables her.
            [AlvaMachinarium] = [("intro_finished", 1), ("periodic_inspect", 1)],
            [AlvaSanctum] = [("intro_finished", 1), ("periodic_inspect", 1)],
        };

    /// <summary>A type's shared states with <see cref="ServerDefaults"/> over the .ot defaults.</summary>
    public static IReadOnlyList<(string Name, int Default)> StatesWithServerDefaults(string type, IReadOnlyList<(string Name, int Default)> states) =>
        ServerDefaults.GetValueOrDefault(type) is not { } set ? states
            : [.. states.Select(s => set.FirstOrDefault(d => d.State == s.Name) is { State: not null } d ? (s.Name, d.Value) : s)];

    /// <summary>The flags after which an NPC is no longer created (<see cref="ServerObjectPoe2.GoneFlags"/>): Finn in the
    /// Hunting Grounds has two options (NPCTalk 208 without CanopyQuestReceived, 209 with it), each
    /// <c>triggerer.FinishNPCChat(); SetStateTo(depart, 1);</c>, and leaves through his portal after either. Freythorn's
    /// Finn has no flag of his own: each summon lasts the instance.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> GoneFlags = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        [Poe2DesertedPost.Verisium] = [Poe2DesertedPost.VerisiumComplete],
        [FinnHuntingGrounds] = ["FinnHuntingGroundIntroduced", "FinnHuntingGroundsQuestSummonIfHaveQuestSeen"],
        [HoodedMentorLumerius] = ["Visited-G6_Town"],
        [HoodedMentorBeast] = ["Visited-G_Endgame_Town"],
        // Its .ot has no create event for the used place: created again, the marker would show.
        [ClearSandstorm] = ["SandstormHornUsed"],
        // Used once: its .ot has no event that would hide it, so the click removes it.
        [Poe2LaterQuests.GoddessBurn] = [Poe2LaterQuests.GoddessBurned],
    };

    /// <summary>The people of the camps, towns and islands from Act 2 on who stand there for a part of the act, by type: the flag they
    /// come with and the one they leave with. Each is the block_quest_flag and unblock_quest_flag of the .ot's Positioned (where
    /// that ends later than the icon, or has no end: MinimapIcon's hide_flag); one's end is the next one's start. No client event
    /// hides them, and all of a person's variants have the same options (NPCs `_10`), so all at once put two on a cell and offered
    /// "Travel to Kingsmarch" on the first visit.</summary>
    public static readonly IReadOnlyDictionary<string, (string? From, string? Until)> Windows =
        new Dictionary<string, (string?, string?)>(StringComparer.OrdinalIgnoreCase)
        {
            [CampAlva] = (null, "WaterLevelLowered"),
            ["Metadata/NPC/Four_Act3/AlvaTownFollow"] = ("WaterLevelLowered", "Visited-G3_8"),
            [CampAlva + "SunkenCityEntered"] = ("Visited-G3_8", "QueenOfFilthDefeated"),
            [CampAlva + "ZigguratKeyHeld"] = ("QueenOfFilthDefeated", "Visited-G3_12"),
            [CampAlva + "ZigguratEntered"] = ("Visited-G3_12", "MakeTimePortalVisible"),
            [CampAlva + "NearTimePortal"] = ("MakeTimePortalVisible", "TimePortalEntered"),
            [CampAlva + "AfterTimePortalEntered"] = ("TimePortalEntered", "AlvaCaptured"),
            [CampAlva + "CapturedDoryani"] = ("A3CataclysmStop", "Visited-G4_Town"),
            // At the portal in the past, for the cataclysm only: there from the start, a click on him ended the act before his capture.
            ["Metadata/NPC/Four_Act3/AlvaZigguratEndgameSequence"] = ("DoryaniDefeated", "A3CataclysmStop"),
            ["Metadata/NPC/Four_Act3/DoryaniZigguratEndgameSequence"] = ("DoryaniDefeated", "A3CataclysmStop"),
            [CampAlva + "VisitedAct4"] = ("Visited-G4_Town", null),
            // The two Oswalds before the portal: the client itself shows one of them (the camp's is hidden until transitioned).
            ["Metadata/NPC/Four_Act3/OswaldIntro"] = (null, "MakeTimePortalVisible"),
            [CampOswald] = (null, "MakeTimePortalVisible"),
            [CampOswald + "NearTimePortal"] = ("MakeTimePortalVisible", "TimePortalEntered"),
            [CampOswald + "AfterTimePortalEntered"] = ("TimePortalEntered", null),
            [CampServi] = (null, "MakeTimePortalVisible"),
            [CampServi + "NearTimePortal"] = ("MakeTimePortalVisible", "TimePortalEntered"),
            [CampServi + "AfterTimePortalEntered"] = ("TimePortalEntered", null),
            ["Metadata/NPC/Four_Act3/DoryaniZigguratEncampment"] = ("A3CataclysmStop", null),
            [CampMentor + "Water"] = (null, "MakeTimePortalVisible"),
            [CampMentor + "NearTimePortal"] = ("MakeTimePortalVisible", "TimePortalEntered"),
            [CampMentor + "AfterTimePortalEntered"] = ("TimePortalEntered", "A3CataclysmStop"),
            [CampMentor + "CapturedDoryani"] = ("A3CataclysmStop", "Visited-G4_Town"),
            [CampMentor + "VisitedAct4"] = ("Visited-G4_Town", null),
            // Kingsmarch (Act 4): who receives the player, until Makoru's introduction, and who stands there after it. Rog's own
            // arrival is not here: RogKingsmarchIntro hides itself with the flag the other one comes with (its state hide).
            // Doryani's .ot ends him with MakoruSetSail. Ours: the flag the next one comes with, which Makoru's hire sets together
            // with it. Reaching an island grants MakoruSetSail alone, and without his talk nobody gives the Boat Charter for the hire.
            [Port + "DoryaniTownKingsmarchIntro"] = (null, "Act4TownIntroComplete"),
            [Port + "DoryaniTown"] = ("Act4TownIntroComplete", null),
            [Port + "HoodedMentorKingsmarchIntro"] = (null, "Act4TownIntroComplete"),
            [Port + "HoodedMentorKingsmarch"] = ("Act4TownIntroComplete", null),
            [Port + "AlvaKingsmarchIntroOverBridge"] = (null, "Act4TownIntroComplete"),
            [Port + "Expedition/TujenKingsmarchIntro"] = (null, "MakoruSetSail"),
            [Port + "Expedition/Tujen"] = ("MakoruSetSail", null),
            [Port + "Expedition/Rog"] = ("AlvaKingsmarchFarewellSeen", null),
            // Makoru's ship: her captain has the wheel while she is held, from the ambush in Arastas to Tavakai's defeat.
            [PortCrew + "BoatCaptainFemale"] = (null, "AratasAmbushComplete"),
            [PortCrew + "LilyRothsCrewBrawnTown"] = (null, "AratasAmbushComplete"),
            [PortCrew + "LilyRothsCrewFirstMate"] = (null, "AratasAmbushComplete"),
            [PortCrew + "LilyRothsCrewBrawnTownCaptain"] = ("AratasAmbushComplete", "Act4BossDefeated"),
            [PortCrew + "BoatCaptainFemaleTavakaiDefeated"] = ("Act4BossDefeated", null),
            [PortCrew + "LilyRothsCrewBrawnTownTavakaiDefeated"] = ("Act4BossDefeated", null),
            // The end of the act brings the Karui's boat and the Matriarch.
            [Port + "KaruiElderTavakaiBoat"] = ("Act4CompleteGoToInterlude", null),
            [Port + "KaruiMedicineWomanKingsmarch"] = ("Act4CompleteGoToInterlude", null),
            [Port + "KaruiWarshipCaptainEndOfAct"] = ("Act4CompleteGoToInterlude", null),
            [Port + "MarakethMatriarchKingsmarch"] = ("Act4CompleteGoToInterlude", null),
            // Freed, Freya is Omniphobia.
            [Freya] = (null, FreyaFreed),
            // The islands of Act 4: Matiki on the boat once he is freed, Makoru's man who does not sail, the captives in Arastas, the
            // Karui of the Isle of Kin.
            [Port + "KaruiElderBoat"] = ("KaruiElderFreed", "Visited-G4_4_1"),
            [PortCrew + "LilyRothsCrewBrawnBoatNoTravel"] = (null, "AratasAmbushComplete"),
            // Kanu by the row boats, until Rhodri takes his place there (both .ots: serialisation_stop_flag, serialisation_start_flag).
            [Port + "KaruiFirstMate/KaruiFirstMateDinghy"] = (null, "AratasAmbushComplete"),
            [Port + "KaruiFirstMate/KaruiFirstMateDinghyShore"] = (null, "AratasAmbushComplete"),
            [Port + "G4_8b/KanuArastas"] = (null, "AratasAmbushComplete"),
            [Port + "G4_8b/MakoruArastas"] = (null, "AratasAmbushComplete"),
            [Port + "G4_8b/OverseerArastas"] = (null, "AratasAmbushComplete"),
            [Port + "KaruiMedicineWoman"] = (null, "G4AscendancyIslandRevealed"),
            [Port + "KaruiMedicineWomanMarae"] = ("G4AscendancyIslandRevealed", null),
            [Port + "KaruiElderMarae"] = ("G4AscendancyIslandRevealed", null),
            [Port + "KaruiWarshipCaptainMarae"] = ("G4AscendancyIslandRevealed", null),
            // Two on one cell: the caravan's Hooded One (Act 2), and his and Innocence's places in the Ramparts (Act 5).
            ["Metadata/NPC/Four_Act2/HoodedMentorCaravan"] = (null, "A2PerennialKingSlain"),
            ["Metadata/NPC/Four_Act2/HoodedMentorPostReveal"] = ("Visited-G3_1", null),
            [Act5 + "HoodedMentorRampartEncampment"] = (null, "CradleOfTheNineBossDefeated"),
            [Act5 + "HoodedMentorRampartEncampmentHoodDown"] = ("CradleOfTheNineBossDefeated", null),
            [Act5 + "Innocence/InnocenceTown"] = ("InnocenceEstatesDialogueSeen", "Act5CradleInnocenceMortalTalkSeen"),
            [Act5 + "Innocence/InnocenceTownMortal"] = ("Act5CradleInnocenceMortalTalkSeen", null),
            // Act 6: who is rescued from a nightmare comes to the Expanse and to the town only then.
            [Act6 + "HoodedMentorAct6TownStart"] = (null, "Visited-G6_1"),
            [Act6 + "AsalaExpanse"] = ("AsalasNightmareRescued", "Visited-G6_5"),
            [Act6 + "DoryaniExpanse_"] = ("DoryaniRedRealmRescued", "Visited-G6_5"),
            [Act6 + "TavakaiExpanse"] = ("TavakaiNightmareRescued", "Visited-G6_5"),
            [Act6 + "MarakethMatriarchGoddessTown"] = ("AsalasNightmareRescued", null),
            [Act6 + "DoryaniTown"] = ("DoryaniRedRealmRescued", null),
            [Act6 + "KaruiWarshipCaptainTown"] = ("TavakaiNightmareRescued", null),
        };

    const string Port = "Metadata/NPC/Four_Act4/", PortCrew = Port + "LilyRothsCrew/";

    const string CampAlva = "Metadata/NPC/Four_Act3/AlvaZigguratEncampment", CampOswald = "Metadata/NPC/Four_Act3/OswaldZigguratEncampment",
        CampServi = "Metadata/NPC/Four_Act3/ServiZigguratEncampment", CampMentor = "Metadata/NPC/Four_Act3/HoodedMentorZigguratEncampment";

    /// <summary>The allies of the area's summon points, each at its point's cell and angle (Finn and Una step out of the
    /// point's portal), waiting for the click (<see cref="ServerObjectPoe2.AwaitsSummon"/>). No level line places them;
    /// the Grim Tangle's Una is sent only with her serialisation_start_flag (<see cref="ServerObjectPoe2.AppearFlag"/>).</summary>
    public static IEnumerable<Poe2Areas.PlacedObject> CampHunters(IEnumerable<Poe2Areas.PlacedObject> points) =>
        points.Where(p => p.Type is Gwendolyn or Sebastian);

    /// <summary>The two treasure hunters with a name and wares, in the Troubled Camps of the Jungle Ruins and the Infested Barrens.</summary>
    public const string Gwendolyn = "Metadata/Monsters/TreasureHunters/TreasureHunter_01/GwendolynAlbright",
        Sebastian = "Metadata/Monsters/TreasureHunters/TreasureHunter_03/SebastianCarroway_";

    public static IEnumerable<Poe2Areas.PlacedObject> SummonedAllies(IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        objects.Where(o => Summons.ContainsKey(o.Type))
            .Select(o => new Poe2Areas.PlacedObject(Summons[o.Type].Npc, null, null, o.X, o.Y, o.Rotation))
            .Concat(Arrivals.Where(a => a.With is null || objects.Any(o => string.Equals(o.Type, a.With, StringComparison.OrdinalIgnoreCase))).SelectMany(a => objects.Where(o => string.Equals(o.Type, a.At, StringComparison.OrdinalIgnoreCase)).Take(1)
                .Select(o => new Poe2Areas.PlacedObject(a.Npc, null, null, o.X, o.Y, o.Rotation))));

    /// <summary>The ally of the summon point at index <paramref name="point"/>: the object of its type at the point's cell
    /// (<see cref="SummonedAllies"/>), or -1.</summary>
    public static int AllyOf(IReadOnlyList<ServerObjectPoe2> objects, int point) =>
        Summons.GetValueOrDefault(objects[point].TypePath) is not { } s ? -1
            : objects.ToList().FindIndex(o => string.Equals(o.TypePath, s.Npc, StringComparison.OrdinalIgnoreCase)
                && o.GridX == objects[point].GridX && o.GridY == objects[point].GridY);

    /// <summary>The server rules of a type (none for others).</summary>
    public static IReadOnlyList<(string State, int Value, string Flag)> ServerRulesFor(string type) =>
        ServerRules.GetValueOrDefault(type) ?? [];

    /// <summary>Every type this class names as an object of an area (the camp's bench is <see cref="Poe2Benches"/>', the quest
    /// chests are chests).</summary>
    public static IReadOnlySet<string> ObjectTypes => new HashSet<string>(
        [WoundedMan, Obelisk, Leitis, GateBlocker, Poe2QuestBlocking.GrimTangleRoots, Poe2QuestBlocking.ArenaExitDoor,
            LachlannAtGate, LachlannFollowing, Poe2MentorController.Controller, .. Uses.Keys, .. Summons.Keys, .. Summons.Values.Select(s => s.Npc), .. Arrivals.Select(a => a.Npc)],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>The quest objects among <paramref name="wanted"/> that the server cannot create from these tables, each
    /// with the reason: each one can stop a quest, so the Gateway reports it as an error.</summary>
    public static IEnumerable<(string Type, string Reason)> NotCreated(IEnumerable<string> wanted,
        IReadOnlyDictionary<string, Poe2ServerObjects.ObjectType> types)
    {
        var known = ObjectTypes;
        foreach (string id in wanted.Where(known.Contains).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!types.TryGetValue(id, out var type)) yield return (id, $"not in {DefaultPath}");
            else if (Poe2ServerObjects.LeftOut(type) is { } reason) yield return (id, reason);
    }

    /// <summary>What a click on a quest object does: with every <paramref name="Requires"/> flag and no
    /// <paramref name="Excludes"/> one, <paramref name="Sets"/> are set, and <paramref name="Drop"/> (a quest item type)
    /// falls near it afterwards, on this visit or a later one, until the character has had it.</summary>
    public sealed record Use(string[] Requires, string[] Excludes, string[] Sets, string? Drop = null);

    /// <summary>How near (cells) the player must be for <see cref="Use.Drop"/> to fall. Ours: it then falls where they can
    /// walk, and the cinders are used from at most 36 cells away.</summary>
    public const int DropRadius = Poe2LaterQuests.EssenceRadius;

    /// <summary>The Everburning Cinders by the Water Goddess (G2_4_3, a 2_4_2 room line; Act 2, served with
    /// Game_POE2_LATER_ACTS=1). Client: <c>WaterGoddess_BurnInteract.ot</c> is untargetable untransitioned and targetable
    /// from its on_transition (InteractionAction distance 32, Render display_text G2WaterGoddessBurn). QuestStates 179
    /// "her plea" (WaterGoddessPleaMade, her options 2/3) comes before 178 "You have used the Everburning Cinders to put
    /// the Water Goddess to rest" (WaterGoddessBurned) and 177 "Pick up the Essence of Water"
    /// (WaterGoddessEssenceDropped): the plea transitions the cinders, the click burns her and the Essence drops
    /// (web:poe2wiki.net "The City of Seven Waters": "Use the nearby Everburning Cinders", "Witness the Water Goddess being
    /// put to rest", "Pick up the Essence of Water"). The used cinders are removed: no event of their .ot hides them. When the
    /// Essence falls is in no file: once she has burned (<see cref="GoddessBurnSeconds"/>), else at once. She stands on an
    /// altar whose nearest walkable cell in front is 25 cells away in the levels upstream generated, farther than an item can be taken from: the Essence falls on the first
    /// walkable cell from her towards the player (ours), and again on a later visit while the character has not had it.</summary>
    public const string WaterGoddessCinders = Poe2LaterQuests.GoddessBurn;

    /// <summary>The Water Goddess' NPC types. The shrine's tiles place the last two, both on one cell.</summary>
    public static IReadOnlyList<string> WaterGoddesses => Poe2LaterQuests.Goddesses;

    /// <summary>burn_01 of Art/Models/NPC/WaterGoddess/rig.amd ("once", 10000 ms). The burned state follows WaterGoddessBurned
    /// (seen in the real client on 2026-12-27); that the Essence waits for the clip's end is ours.</summary>
    public const double GoddessBurnSeconds = Poe2LaterQuests.GoddessBurnMs / 1000.0;

    /// <summary>The Essence of Water (QuestItems: held EssenceOfTheWaterGodHeld, used EssenceOfTheWaterGodUsed at Zarka).</summary>
    public const string EssenceOfWater = Poe2LaterQuests.Essence;

    /// <summary>Where the Horn of the Vastiri is blown in the caravan (Act 2; Game_POE2_LATER_ACTS=1). Its .ot names every flag:
    /// it is sent from InSandstormTown (the caravan stop's), a click needs that and AncientGateKeyHeld (the horn), and its
    /// state activated follows SandstormHornUsed, which QuestItems has as the horn's used flag: the horn goes with it.</summary>
    public const string ClearSandstorm = "Metadata/Terrain/Gallows/Act2/2_town/Objects/ClearSandstorm";

    /// <summary>The Stone Altar of the Jungle Ruins (Act 3): its .ot needs VaalCrystalHeld, the large Soul Core, whose used
    /// flag (QuestItems) is G3_2_2EntranceOpened. That flag transitions it, sends WaterwaysTransition and unblocks the ground
    /// before it. (The .ot also takes a team member's flag: not served.)</summary>
    public const string WaterwaysAltar = "Metadata/Terrain/Gallows/Act3/3_2_1/Objects/WaterwaysUnlockControl";

    /// <summary>The lever at the end of The Matlan Waterways (Act 3): water_level 0 can be pulled, 1 is the pull, 2 pulled.
    /// WaterLevelLowered is QuestStates 262's ("You have lowered the water and revealed the Sunken City of Utzaal"); no client
    /// file names its setter, and none the time between 1 and 2: both come at the click (ours).</summary>
    public const string WaterwaysLever = "Metadata/Terrain/Gallows/Act3/3_2_2/Objects/WaterLevelLever_FinalLever";

    /// <summary>The door to the Temple of Kopec in the Ziggurat Encampment (Act 3): its .ot needs ZigguratDoorKeyHeld, whose used
    /// flag (QuestItems) is G3_12EntranceOpened, the flag that ends its targeting.</summary>
    /// <summary>The first mechanism of the Halani Gates (G2_3) is the player's to use (InteractionAction, "Gate Mechanism"); the second has
    /// no interaction of its own. QuestStates 146 "Assist Sekhema Asala in fighting the enemy and opening the Gates".</summary>
    public const string GatesSwitch = "Metadata/QuestObjects/Four_Act2/Gates_Switch", GatesSwitch2 = "Metadata/QuestObjects/Four_Act2/Gates_Switch2",
        GatesGate1 = "Metadata/QuestObjects/Four_Act2/Gates_Gate1", GatesGate2 = "Metadata/QuestObjects/Four_Act2/Gates_Gate2",
        FirstGateOpened = "G2_3FirstGateOpened", SecondGateOpened = "G2_3SecondGateOpened";

    /// <summary>The stone altar at the entrance of Jiquani's Machinarium (G3_6_1): its .ot asks for SmallSoulCoreHeld. QuestStates 274
    /// "Activate the Stone Altar", 273 "You have found a small Soul Core and opened the door".</summary>
    public const string MachinariumPedestal = "Metadata/Terrain/Gallows/Act3/3_6_1/Objects/KeyPedestal_Entrance";

    static (string, int, string)[] PieceRules(PieceMentor m) => [("spawned", 3, m.Summoned), ("spawned", 4, m.SeenBefore)];

    /// <summary>The summons that follow from the flags: no level places a point to summon him by, so he comes with the boss's death
    /// (ours). He is gone with the talk about the piece the character has by then ("First", "Second", "Third Weapon Piece"),
    /// everywhere: after it he has nothing to say.</summary>
    public static IEnumerable<string> PieceFlags(IReadOnlySet<string> flags)
    {
        var come = PieceMentors.Where(m => flags.Contains(m.Killed)).ToList();
        if (come.Count == 0) return [];
        string talk = $"Act4HoodedMentorSummon{(come.Count switch { 1 => "First", 2 => "Second", _ => "Third" })}PieceConvoSeen";
        return come.Select(m => m.Summoned).Concat(flags.Contains(talk) ? come.Select(m => m.SeenBefore) : []);
    }

    /// <summary>The Sea Gate of the Domes (G5_15 exit_01.arm): its lever in the middle of Magnus' arena, and the gate. QuestStates 548
    /// "Open the Sea Gate" (NobleTerracesBossDefeatedJustNow: "Use the lever"), 547 "Enter the Square of the Saviour".</summary>
    public const string SeaGateLever = "Metadata/Terrain/Gallows/Act5/5_15/Objects/SeaGateLever",
        SeaGate = "Metadata/Terrain/Gallows/Act5/5_15/Objects/ExitGate", SeaGateOpened = "Act5SeaGateOpened";

    /// <summary>The Prisoner's arena (G4_5_2, rooms boss_01 and boss_02): three ballistas and a lever before each
    /// (InstanceSessionPoe2.BallistaKneel.cs).</summary>
    public const string ArenaBallista = "Metadata/Terrain/Gallows/Act4/4_5_2/Objects/PrisonerBossArenaBallista",
        BallistaLever = "Metadata/Terrain/Gallows/Act4/4_5_2/Objects/PrisonerBossArenaBallistaButton";

    public const string SunkenDoor = "Metadata/Terrain/Gallows/Act3/3_town/Objects/SunkenDoor";

    /// <summary>The "Summon Alva" point in the arena of the Temple of Kopec and the Alva it brings (its .ot's Preload).
    /// QuestStates 249 "Summon Alva" follows Ketzuli's death (G3_12KilledBoss): the point shows with it. 248 "Speak to Alva"
    /// needs ZigguratSummonedAlva.</summary>
    public const string SummonAlvaZiggurat = "Metadata/Terrain/Gallows/Act3/3_12/Objects/SummonAlva", AlvaZiggurat = "Metadata/NPC/Four_Act3/AlvaZiggurat";

    /// <summary>Her emerge_from_portal_sunken_city_01 (spawned 0): in TreasureHunter.ao a view of emerge_from_portal_walk, 2666 ms
    /// in Art/Models/NPC/Conquista/rig.amd.</summary>
    public const int AlvaEmergeMs = 2666;

    /// <summary>The Hooded One at the Precursor forge (Act 4, The Excavation): he appears in exists 1, whose client event speaks his
    /// four lines, and can be spoken to in targetable 1.</summary>
    public const string HoodedMentorDigsite = "Metadata/NPC/Four_Act4/4_10/HoodedMentorDigsite";

    /// <summary>The Alva beside the time portal in the Ziggurat Encampment.</summary>
    public const string AlvaNearTimePortal = "Metadata/NPC/Four_Act3/AlvaZigguratEncampmentNearTimePortal";

    /// <summary>Risu in the Mawdun Mine and his cage: create_state_freed_0 disables him, and his .ot's enable_targetable is the
    /// server's to call. The cage can be opened with its state interactable 1.</summary>
    public const string Risu = "Metadata/NPC/Four_Act2/Risu", RisuCage = "Metadata/Terrain/Gallows/Act2/2_10_2/Objects/RisuCage";

    const string Act3 = "Metadata/NPC/Four_Act3/", Terrain3 = "Metadata/Terrain/Gallows/Act3/";

    /// <summary>The summon points of the Matlan Waterways' altar (Alva), the Waterways (Servi), Jiquani's Machinarium and Sanctum
    /// (Alva), the Molten Vault (Oswald) and Journey's End (Tujen). Their .ot name the ally (Preload; the Vault's in
    /// preload_object) and the flag of the summon (MinimapIcon hide_flag); the Sanctum's has no visible state.</summary>
    public const string SummonAlvaWaterways = Terrain3 + "3_2_1/Objects/SummonAlly", SummonServiWaterways = Terrain3 + "3_2_2/Objects/SummonAlly",
        SummonAlvaMachinarium = Terrain3 + "3_6_1/Objects/SummonAlly", SummonAlvaSanctum = Terrain3 + "3_6_2/Objects/SummonAlly",
        SummonOswaldVault = Terrain3 + "3_9/Objects/SummonAlly", SummonTujenJourneysEnd = "Metadata/Terrain/Gallows/Act4/4_2_2/Objects/SummonAlly";
    const string AlvaMachinarium = Act3 + "AlvaMachinarium1Summon_", AlvaSanctum = Act3 + "AlvaMachinarium2Summon__";

    /// <summary>The flag that shows the Grim Tangle's summon point (1_6 SummonAlly.ot per_player_quest_flag_state_initial_hide_0)
    /// and its Una (UnaGrimTangleSummon.ot serialisation_start_flag). 1.0 changed it from the camp Una's
    /// UnaHoodedOneInjuredGoToGrimTangle to the Hooded One's release.</summary>
    public static readonly string GrimTangleSummonFlag =
        "TreeOfSoulsMentorReleased";

    // ---- The Cradle of the Nine (G5_13) ----
    // QuestStates of The Siege of Oriath, in order: "Witness the Choosing Ceremony" (Act5CradleFoundCeremony), "Reach the
    // Sarcophagus" (Act5CradleWitnessCeremony), "Speak to Essie" (CradleEssieSeen), "Defeat Paulius" (Act5CradleSarcophagusSeen),
    // "Investigate the Ancient Sarcophagus" (CradleOfTheNineBossDefeatedJustNow), "Speak to Innocence"
    // (Act5CradleSarcophagusInteracted), "Witness the Transference" (Act5CradleInnocenceTalkSeen), "Speak to the Hooded One"
    // (TransferencePartiallyComplete1), "Enter the Procession Hall" (Act5CradleSequenceComplete).
    public const string CradleSarcophagus = "Metadata/Terrain/Gallows/Act5/5_13/Objects/CradleSarcophagus";
    public const string InnocenceCradle = "Metadata/NPC/Four_Act5/Innocence/InnocenceCradle", HoodedMentorCradle = "Metadata/NPC/Four_Act5/HoodedMentorCradle";
    const string Cradle = "Metadata/NPC/Four_Act5/5_13/";

    /// <summary>The choosing ceremony's cast: choosing_sequence 1 with Act5CradleFoundCeremony (their own .ot rule) plays it.</summary>
    public static readonly IReadOnlyList<string> CeremonyCast = [Cradle + "ChoosingCeremonyCradleNPC", Cradle + "ClericCradleA", Cradle + "ClericCradleB",
        Cradle + "ClericCradleC", Cradle + "ClericCradleD", Cradle + "CradleChildA", Cradle + "CradleChildB"];

    /// <summary>The length of cine_choosing_ceremony_01 (75333 ms in the rigs of the Countess, Lumerius and the clerics), at whose
    /// end the cast's .ot deletes them.</summary>
    public const double CeremonySeconds = 75.333;

    // ---- Act 5's introduction: Cedrus in the Harbour (G5_1) and in the town (G5_town) ----
    // QuestStates 614 to 603: "Speak to the Hooded One" (A5HoodedMentorOriathHarbourSeen), "Free the Stranded Man" (CedrusSeen),
    // "Speak to Cedrus" (CedrusFreed), "Reach Cedrus' Hideaway" (CedrusIntroductionSeen); in the town "Speak to Cedrus"
    // (CedrusElFirstGreeting), "Speak to the Hooded One" (CedrusIntroductionTownSeen), then CedrusIntroductionInterrogationSeen.
    public const string CedrusCross = "Metadata/Terrain/Gallows/Act5/5_1/Objects/CedrusCrossInteract";
    public const string HoodedMentorHarbour = "Metadata/NPC/Four_Act5/HoodedMentorHarbour";
    public const string CedrusHarbour = "Metadata/Monsters/NPC/Cedrus/Cedrus";
    const string Act5 = "Metadata/NPC/Four_Act5/";
    public const string Rafe = Act5 + "PrisonerUndergroundPassage";
    public const string RafeStash = "Metadata/Terrain/Gallows/Act5/5_3_1/Objects/WaterfallLandmarkChest",
        NearRafeStash = "G5_3_1NearWaterfallLandmark";
    public const string CedrusTownIntro = Act5 + "CedrusTownIntro", ElwynianTownIntro = Act5 + "Elwallian/ElwynianTownIntro",
        HoodedMentorTownIntro = Act5 + "HoodedMentorTownIntro", CedrusTown = Act5 + "CedrusTown", ElwynianTown = Act5 + "Elwallian/Elwynian",
        HoodedMentorTown = Act5 + "HoodedMentorRampartEncampment", HoodedMentorTownHoodDown = Act5 + "HoodedMentorRampartEncampmentHoodDown";
    public const string TownGreeting = "CedrusElFirstGreeting", TownDirections = "CedrusIntroductionDirectionsGiven";

    // ---- The busts of the High Templar's Estate (G5_11) ----
    // QuestStates 578 to 575 (DominusBustsHeldOrPlacedTotal1 to 4) and 574 "Place the Busts on the Plinths."
    // (DominusEstatesFireplaceSeenWithBusts). Three markers stand in each quarter of the house, a bust at one of them; which
    // bust lies in which quarter, and at which marker, is not in the client's files. Ours: 1 to 4 in this order, at the first.
    const string Estate = "Metadata/Terrain/Gallows/Act5/5_11/Objects/";
    public static readonly string[] BustQuarters = [Estate + "Key_UpperLeft", Estate + "Key_UpperRight", Estate + "Key_LowerLeft", Estate + "Key_LowerRight"];
    public static string Bust(int n) => $"{Estate}KeyBustDispenser{n}";
    public static string Plinth(int n) => $"{Estate}KeySocket{n}";

    // ---- Act 5's summon points ----
    const string Terrain5 = "Metadata/Terrain/Gallows/Act5/";
    public const string SummonCedrusPlaza = Terrain5 + "5_5/Objects/SummonAlly", SummonCedrusEstates = Terrain5 + "5_10/Objects/SummonAlly",
        SummonCedrusCradle = Terrain5 + "5_13/Objects/SummonAlly";

    /// <summary>The Eternal Pantheon's: a room line places Cedrus and the Hooded One beside it already (spawned 0), so its
    /// click only sets the flag.</summary>
    public const string SummonPantheon = Terrain5 + "5_7/Objects/SummonAlly";
    public const string CedrusPantheon = Act5 + "CedrusPantheon", HoodedMentorPantheon = Act5 + "HoodedMentorPantheon",
        InnocenceTemple = Act5 + "Innocence/InnocenceTemple";
    const string PantheonSummoned = "CedrusHoodedMentorSummonedEternalPantheon", PantheonDirections = "CedrusPantheonDirectionsGiven";

    // ---- After Lumerius (G5_16) ----
    public const string HoodedMentorLumerius = "Metadata/NPC/Four_Act5/HoodedMentorLumeriusSummon";

    // ---- After the Beast (G6_6_2) ----
    // QuestStates 1578 "Witness the Hooded One." (Act6BeastKilledJustNow), 1577 "Speak to Doryani." (A6BeastMovedToBeach).
    /// <summary>The Hooded One over the dead Beast. His only option "Freedom" needs NEVER_SET, so the client never offers
    /// it; its script (StabSequence, then telepad 10 after 31.2 s) is what a click on him runs here (ours).</summary>
    public const string HoodedMentorBeast = "Metadata/NPC/Four_Act6/HoodedMentorTheBeastSummon";
    public const string DoryaniAtBeach = "Metadata/NPC/Four_Act6/DoryaniEndgameTransition";
    public const string MovedToBeach = "A6BeastMovedToBeach", FinalCinematicSeen = "A6BeastFinalCinematicSeen";

    /// <summary>When Doryani's WakeUp has ended (its last Delay: HideCinematicState, EnableTargetable).</summary>
    public const double WakeUpSeconds = 12.5;

    /// <summary>An NPC no room line places and no summon point brings: the server creates it at the object
    /// <paramref name="At"/> once the character has its flag (<see cref="AppearFlags"/>, or its own
    /// serialisation_start_flag). <paramref name="With"/>: an object of the same level, for a place other areas have too.</summary>
    public sealed record Arrival(string Npc, string At, string? With = null);

    /// <summary>Where they stand is not in the client's files; the middle of the arena is our choice.</summary>
    public static readonly IReadOnlyList<Arrival> Arrivals =
    [
        // His "Slay the Beast" is the only way to Act 6 (EnableWaypoint, AreaTransitionTo G6_town).
        new(HoodedMentorLumerius, "Metadata/Terrain/Gallows/Act5/5_16/Objects/ArenaMiddle"),
        new(Bust(1), BustQuarters[0]), new(Bust(2), BustQuarters[1]), new(Bust(3), BustQuarters[2]), new(Bust(4), BustQuarters[3]),
        // The bosses' own rooms; the Singing Caverns' ArenaMiddle is out over the water.
        new(PieceMentors[0].Npc, "Metadata/Monsters/Goblins/GoblinGiantBoss/BossRoomMinimapIcon"),
        new(PieceMentors[1].Npc, "Metadata/MiscellaneousObjects/ArenaMiddle", ArenaBallista),
        new(PieceMentors[2].Npc, "Metadata/Terrain/Gallows/Act4/4_7/Objects/BossRoomMinimapIcon"),
        new(PieceMentors[3].Npc, "Metadata/Terrain/Gallows/Act4/4_3_2/Objects/SirenBossRoomMinimapIcon"),
        new(Freya, FreyaEncounter),
        // His StabSequence moves him to the camera controller itself.
        new(HoodedMentorBeast, "Metadata/MiscellaneousObjects/ArenaMiddle2", "Metadata/Terrain/Gallows/Act6/6_6_2/Objects/SinDeathCameraController"),
    ];

    /// <summary>Matiki, held in the Volcanic Warrens (a cage, opened by a click once Krutog is dead), in the Singing Caverns and on
    /// Shrike Island (free with the boss's death; the island's cage has no click in its client script). The first place frees him:
    /// the client hides him in the others (KaruiElderFreed).</summary>
    public const string ElderCage = "Metadata/Terrain/Gallows/Act4/4_1_2/Objects/KaruiElderCage", ElderWarrens = Port + "KaruiElderTrappedVolcanicWarrens",
        ElderCaverns = Port + "KaruiElderTrappedSirenCave", ElderShrike = Port + "KaruiElderTrappedShrikeIsland", ElderCageOpened = "KaruiElderFreedVolcanicWarrens";

    /// <summary>The Eye of Hinekora: the Well of Passing before the barrier, the barrier, Navali's body beyond the last arena (its client
    /// script is done with NavaliCorpseActivated, which gives 5% mana: QuestStaticRewards) and Navali, who comes with that flag.</summary>
    public const string WellOfPassing = "Metadata/Terrain/Gallows/Act4/4_4_2/Objects/TOTA_Bowl", NavaliBody = "Metadata/Terrain/Gallows/Act4/4_4_1/Objects/NavaliCorpse",
        EyeBarrier = "Metadata/Terrain/Gallows/Act4/4_4_1/Objects/EntranceSpiritBarrier", NavaliEye = Port + "NavaliEyeOfHinekora", MatikiEye = Port + "KaruiElder";

    /// <summary>How long the drink at the Well holds the player: its Functions' InterruptActionsForDuration( 5.0, InteractLeanWellStart ).
    /// Its client part takes the weapons away at the start and gives them back only in ShowWeapons, which the server calls.</summary>
    public const double WellSeconds = 5.0;

    /// <summary>States that go through 1 on their way to 2 when a quest flag sets them: on_state_freedom_1 is his getting up, on_or_create_
    /// state_freedom_2 his being there to talk to.</summary>
    public static readonly IReadOnlyDictionary<string, string> ThroughOne = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [ElderCaverns] = "freedom" };

    // ---- The optional places of Acts 2 and 3 whose reward is the character's for good (QuestStaticRewards) ----

    /// <summary>The shrine of the Sisters of Garukhan in the Spires of Deshar (G2_9_2 landmark_02.arm, a tile's object): used once,
    /// KinarhaShrineActivated gives 10% lightning resistance (web: the click gives it). The statues its Functions
    /// add_kinarha_epk wakes are not served.</summary>
    public const string KinarhaShrine = "Metadata/Terrain/Gallows/Act2/2_9_2/Objects/KinarhaActivator", KinarhaIcon = "Metadata/Terrain/Gallows/Act2/2_9_2/Objects/KinarhaMinimapIcon",
        KinarhaActivated = "KinarhaShrineActivated";

    // ---- The optional places of Acts 4 and 5 ----
    /// <summary>Freya Hartlin at Journey's End (G4_2_2 entrance_01.arm), who waits where the room's DeliriumEncounter stands: its
    /// Preload names her (MonsterVarieties 1395) and Omniphobia, whom she becomes. The five Karui totems round her prison ask for
    /// the Verisium Spikes (required_quest_flag Act4DannigRuneSpikesHeld and ImposterWomanShoutAboutSpikesSeen). One spike is
    /// enough (inferred: KaruiPrison.ot has an event for pillar_count 1 only, the shockwave); it uses up the item, whose used
    /// flag is QuestStates 455's "Survive the Madness".</summary>
    public const string Freya = "Metadata/Monsters/DeliriumEncounter/LilyRothMum", FreyaEncounter = "Metadata/Terrain/Gallows/Act4/4_2_2/Objects/DeliriumEncounter",
        FreyaTotem = "Metadata/Terrain/Gallows/Act4/4_2_2/Objects/KaruiPrisonStatue", FreyaFreed = "Act4DeliriumEncounterStarted";

    /// <summary>The Waterwheel of the Cisterns (G5_3_1 landmark_03.arm and its tile): the wheel, the nests on it and its map icon.</summary>
    public const string WaterWheel = "Metadata/Terrain/Gallows/Act5/5_3_1/Objects/WaterWheelCosmetic", WaterWheelNests = "Metadata/Terrain/Gallows/Act5/5_3_1/Objects/WaterWheelBlockerCosmetic",
        WaterWheelIcon = "Metadata/Terrain/Gallows/Act5/5_3_1/Objects/WaterWheelMinimapIcon", WaterWheelRestarted = "A5WaterWheelRestarted";

    /// <summary>The bells of Arastas (G4_8b) and of the Domes (G5_15), tiles' objects, each rung once: the flag its .ot is disabled
    /// by. The bell that swings is an object of its own beside it (BellCosmeticAnimated, active 1).</summary>
    public const string ArastasBell = "Metadata/Terrain/Gallows/Act4/4_8b/Objects/Bell", DomesBell = "Metadata/Terrain/Gallows/Act5/5_15/Objects/Bell",
        SwingingBell = "CosmeticAnimated";

    static Use RungOnce(string flags, bool domes = false) => new([], [domes ? flags + "Reward1" : flags + "Used"], domes ? [flags + "Used", flags + "Reward1"] : [flags + "Used"]);

    /// <summary>The altar of the Valley of the Titans (G2_6): its client part opens the relic window itself (InteractUnique); the
    /// choice comes as <see cref="Protocol.Instance.InstanceSessionPoe2.RelicChoiceId"/>.</summary>
    public const string RelicAltar = "Metadata/Terrain/Gallows/Act2/2_6/Objects/MedallionUI";

    /// <summary>The altar of Aggorat (G3_16 boss_01.arm), two objects on one cell: the heart is placed on it, then the ceremonial
    /// dagger of the chest beside it destroys it. Each names its item's flag (required_quest_flag) and its own
    /// (disable_by_quest_flag); SacrificialHeartDestroyed gives 2 passive and 2 weapon set points.</summary>
    public const string HeartPlace = "Metadata/Terrain/Gallows/Act3/3_16/Objects/SacrificialHeartPlace", HeartDestroy = "Metadata/Terrain/Gallows/Act3/3_16/Objects/SacrificialHeartDestroy",
        DaggerChest = "Metadata/Chests/AggoratQuestItemChest", HeartPlaced = "SacrificialHeartPlaced", HeartDestroyed = "SacrificialHeartDestroyed";

    /// <summary>A clan relic: its item, its used flag, the flag of the choice (whose QuestStaticRewards row holds the stats) and the
    /// passive node that stands for it, a choice of <see cref="RelicNode"/>.</summary>
    public sealed record Relic(string Item, string Used, string Active, ushort Node);

    /// <summary>PassiveSkills QuestFlagRewardPassiveMedallion ("Clan Relics"): the window reads the relic in use from the
    /// character's choice for this node (0x140fb8fc0, build 27491293).</summary>
    public const ushort RelicNode = 0x5924;

    /// <summary>The Goddess of Justice in the Abandoned Prison's chapel (G4_5_1 chapel_01.arm): her client part opens the window
    /// (InteractUnique); the choice comes as <see cref="Protocol.Instance.InstanceSessionPoe2.JusticeChoiceId"/>. Her states
    /// activated_left and activated_right follow the two flags.</summary>
    public const string JusticeStatue = "Metadata/Terrain/Gallows/Act4/4_5_2/Objects/GoddessOfJusticeUI";

    /// <summary>The hanged man of the Gallows (G1_14 gallows_1.arm): a click on the rope lets him fall ("open").</summary>
    public const string HangingBody = "Metadata/Terrain/Gallows/Act1/1_14/Objects/HangingBody", BodyDropped = "GallowsHangingBodyDropped";

    /// <summary>The three urns of the Elemental Offering (G2_4_3 mini_boss.arm), of which one can be opened: all go by its flag.</summary>
    public const string Offering = "Metadata/Terrain/Gallows/Act2/2_4_2/Objects/MarakethOffering", OfferingMade = "KethSanctumOfferingMade";

    /// <summary>The six idols of "Peculiar Fortunes" (G3_14 utzaal_interior_01 to 03.arm, G3_16 filth_pools_01 and idol_end_02, 03.arm): a
    /// click takes the idol itself (the object is gone with GoldIdolHeldN or UsedN), and a vendor buys it.</summary>
    public const string IdolItem = "Metadata/Items/QuestItems/Gallows/Act3/GoldIdol";
    public static string IdolObject(int n) => $"Metadata/Terrain/Gallows/Act3/{(n <= 3 ? "3_14" : "3_16")}/Objects/GoldIdol{n}";

    /// <summary>The quest item an object is, or null.</summary>
    public static string? IdolOf(string type) => Enumerable.Range(1, 6).Where(n => string.Equals(type, IdolObject(n), StringComparison.OrdinalIgnoreCase)).Select(n => IdolItem + n).FirstOrDefault();

    /// <summary>The Trialmaster's Gift at the Chaos Statue (G3_14 landmark_01.arm and its variants): gone with its item's flag.</summary>
    public const string TrialmastersGift = "Metadata/Terrain/Gallows/Act3/3_14/Objects/UltimatumKey", GiftTaken = "UtzaalLandmarkUltimatumKeyPickedUp";

    static Use Idol(int n) => new([], [$"GoldIdolHeld{n}", $"GoldIdolUsed{n}"], []);

    /// <summary>One of her two gifts, exchangeable at any time: the flag whose QuestStaticRewards row holds the stat, and its passive
    /// node, a choice of <see cref="JusticeNode"/> (PassiveSkills QuestFlagRewardPassiveJusticeScaleActive).</summary>
    public sealed record Scale(string Active, ushort Node);

    public const ushort JusticeNode = 0xfd00;

    /// <summary>30% more life, and 30% more mana, recovered from flasks.</summary>
    public static readonly Scale LifeScale = new("JusticeScaleActive1", 0x90fa), ManaScale = new("JusticeScaleActive2", 0xe088);

    /// <summary>The flag both nodes need (PassiveSkills QuestFlag).</summary>
    public const string JusticePowered = "GoddessOfJusticePoweredReceivedBefore";

    public static readonly Relic SerpentRelic = new("Metadata/Items/QuestItems/Gallows/Act2/MedallionSerpentClan", "MedallionSerpentClanUsed", "MedallionSerpentActive", 0xe800),
        HyenaRelic = new("Metadata/Items/QuestItems/Gallows/Act2/MedallionHyenaClan", "MedallionHyenaClanUsed", "MedallionHyenaActive", 0xcfed);

    const string Heart = "Metadata/Items/QuestItems/Gallows/Act3/SacrificialHeart";

    /// <summary>The rooms' server-only places of a quest item that an ordinary monster drops (web: guides name "enemies in" Keth,
    /// the Bone Pits, and Utzaal or Aggorat), by marker type. No file says which monster or how often: that the one nearest the marker
    /// carries it is our choice.</summary>
    public static readonly IReadOnlyDictionary<string, string> DropMarkers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Metadata/Terrain/Gallows/Act2/2_4_1/Objects/SerpentMedallionDrop"] = SerpentRelic.Item,
        ["Metadata/Terrain/Gallows/Act2/2_5_2/Objects/HyenaMedallionDrop"] = HyenaRelic.Item,
        ["Metadata/Terrain/Gallows/Act3/3_14/Objects/SacrificialHeartDrop"] = Heart,
        ["Metadata/Terrain/Gallows/Act3/3_16/Objects/SacrificialHeartDrop"] = Heart,
    };

    public static readonly IReadOnlyDictionary<string, Use> Uses = new Dictionary<string, Use>(StringComparer.OrdinalIgnoreCase)
    {
        [Stakes[0]] = new(["TreeOfSoulsRunesTakenFromRenly"], [SpikedFlags[0], "TreeOfSoulsMentorReleased"], [SpikedFlags[0], "TreeOfSoulsRuneSpiked"]),
        [Stakes[1]] = new(["TreeOfSoulsRunesTakenFromRenly"], [SpikedFlags[1], "TreeOfSoulsMentorReleased"], [SpikedFlags[1], "TreeOfSoulsRuneSpiked"]),
        [Stakes[2]] = new(["TreeOfSoulsRunesTakenFromRenly"], [SpikedFlags[2], "TreeOfSoulsMentorReleased"], [SpikedFlags[2], "TreeOfSoulsRuneSpiked"]),
        [SummonAllyGrimTangle] = new([GrimTangleSummonFlag], ["UnaGrimTangleSummonAllySummoned"], ["UnaGrimTangleSummonAllySummoned"]),
        // No required flag: the point shows (visible 1) until TreeOfSoulsMentorReleased.
        [SummonAllyTree] = new([], [UnaTreeSummoned, "TreeOfSoulsMentorReleased"], [UnaTreeSummoned]),
        // Only with the later acts.
        [Poe2LaterQuests.GoddessBurn] = new([Poe2LaterQuests.GoddessPlea], [Poe2LaterQuests.GoddessBurned], [Poe2LaterQuests.GoddessBurned], Poe2LaterQuests.Essence),
        // SandstormHornBeingUsed is its state visible 0, which takes its label away.
        [ClearSandstorm] = new(["InSandstormTown", "AncientGateKeyHeld"], ["SandstormHornUsed"], ["SandstormHornBeingUsed", "SandstormHornUsed"]),
        [WaterwaysAltar] = new(["VaalCrystalHeld"], ["G3_2_2EntranceOpened"], ["G3_2_2EntranceOpened"]),
        [WaterwaysLever] = new([], ["WaterLevelLowered"], ["WaterLevelLowered"]),
        // Its click sets no flag: it frees Risu, whose talk does (InstanceSessionPoe2.QuestObjects.cs).
        [RisuCage] = new(["RudjaFoundryDefeated"], ["DefectorTalkedToAtGates"], []),
        [GatesSwitch] = new([], [FirstGateOpened], [FirstGateOpened]),
        [MachinariumPedestal] = new(["SmallSoulCoreHeld"], ["UpperMachinariumDoorOpen"], ["UpperMachinariumDoorOpen"]),
        [SeaGateLever] = new(["NobleTerracesBossDefeatedJustNow"], [SeaGateOpened], [SeaGateOpened]),
        [SunkenDoor] = new(["ZigguratDoorKeyHeld"], ["G3_12EntranceOpened"], ["G3_12EntranceOpened"]),
        // Its click sets no flag: it opens the way behind it (Poe2ScriptedWays).
        [Poe2ScriptedWays.BeastArenaDoor] = new([], [], []),
        [Poe2ScriptedWays.SluiceLever] = new([], [], []),
        [Poe2SwitchDoors.CryptSwitch] = new([], [], []),
        [Poe2SwitchDoors.MausoleumSwitch] = new([], [], []),
        [BallistaLever] = new([], [], []),
        [SummonPantheon] = new([], [PantheonSummoned], [PantheonSummoned]),
        [Bust(1)] = new([], ["DominusBustHeldBefore1"], ["DominusBustHeld1", "DominusBustHeldBefore1"]),
        [Bust(2)] = new([], ["DominusBustHeldBefore2"], ["DominusBustHeld2", "DominusBustHeldBefore2"]),
        [Bust(3)] = new([], ["DominusBustHeldBefore3"], ["DominusBustHeld3", "DominusBustHeldBefore3"]),
        [Bust(4)] = new([], ["DominusBustHeldBefore4"], ["DominusBustHeld4", "DominusBustHeldBefore4"]),
        [Plinth(1)] = new(["DominusBustHeld1"], ["DominusBustUsed1"], ["DominusBustUsed1"]),
        [Plinth(2)] = new(["DominusBustHeld2"], ["DominusBustUsed2"], ["DominusBustUsed2"]),
        [Plinth(3)] = new(["DominusBustHeld3"], ["DominusBustUsed3"], ["DominusBustUsed3"]),
        [Plinth(4)] = new(["DominusBustHeld4"], ["DominusBustUsed4"], ["DominusBustUsed4"]),
        [Dreams[0].Cocoon] = new([Dreams[0].KilledFlag], [Dreams[0].RescuedFlag], [Dreams[0].RescuedFlag]),
        [Dreams[1].Cocoon] = new([Dreams[1].KilledFlag], [Dreams[1].RescuedFlag], [Dreams[1].RescuedFlag]),
        [Dreams[2].Cocoon] = new([Dreams[2].KilledFlag], [Dreams[2].RescuedFlag], [Dreams[2].RescuedFlag]),
        // QuestStates "Free the man trapped in a cage in the Volcanic Warrens", then "Speak to Matiki, the man you freed" (this flag).
        [ElderCage] = new(["G4_1_2GoblinGiantBossKilled"], [ElderCageOpened, "KaruiElderFreed"], [ElderCageOpened]),
        // QuestStates "Peer into the Well of Passing", then the tests (this flag, which also opens the barrier).
        [WellOfPassing] = new(["NavaliFirstGreetingSeen"], ["HinekoraEyeBarrierUnlocked"], ["HinekoraEyeBarrierUnlocked"]),
        [NavaliBody] = new([], ["NavaliCorpseActivated"], ["NavaliCorpseActivated"]),
        [KinarhaShrine] = new([], [KinarhaActivated], [KinarhaActivated]),
        [FreyaTotem] = new(["ImposterWomanShoutAboutSpikesSeen", "Act4DannigRuneSpikesHeld"], [FreyaFreed], [FreyaFreed]),
        [ArastasBell + "Exalted"] = RungOnce("TwilightExaltedBell"), [ArastasBell + "Regal"] = RungOnce("TwilightRegalBell"),
        [DomesBell + "Chance"] = RungOnce("Act5NobleTerracesChanceBell", domes: true), [DomesBell + "Alchemy"] = RungOnce("Act5NobleTerracesAlchemyBell", domes: true),
        [DomesBell + "Regal"] = RungOnce("Act5NobleTerracesRegalBell", domes: true),
        [RelicAltar] = new([], ["MedallionUISeen"], ["MedallionUISeen"]),
        [IdolObject(1)] = Idol(1), [IdolObject(2)] = Idol(2), [IdolObject(3)] = Idol(3), [IdolObject(4)] = Idol(4), [IdolObject(5)] = Idol(5), [IdolObject(6)] = Idol(6),
        [HangingBody] = new([], [BodyDropped], [BodyDropped]),
        [Offering + "Fire"] = new([], [OfferingMade], [OfferingMade]),
        [Offering + "Cold"] = new([], [OfferingMade], [OfferingMade]),
        [Offering + "Lightning"] = new([], [OfferingMade], [OfferingMade]),
        [TrialmastersGift] = new([], [GiftTaken], []),
        [JusticeStatue] = new([], ["GoddessOfJusticeUISeen"], ["GoddessOfJusticeUISeen"]),
        [HeartPlace] = new(["SacrificialHeartHeld"], [HeartPlaced], [HeartPlaced]),
        [HeartDestroy] = new([HeartPlaced, "AggoratDaggerHeld"], [HeartDestroyed], [HeartDestroyed, "AggoratDaggerUsed"]),
        [CedrusCross] = new(["CedrusSeen"], ["CedrusFreed"], ["CedrusFreed"]),
        [HoodedMentorBeast] = new(["Act6BeastKilledJustNow"], ["Visited-G_Endgame_Town"], ["A6HoodedOneWeaponUsed"]),
        [CradleSarcophagus] = new(["CradleOfTheNineBossDefeatedJustNow"], ["Act5CradleSarcophagusInteracted"], ["Act5CradleSarcophagusInteracted"]),
    };

    /// <summary>The objects the server creates only once the character has a flag (an ally summoned by a click), by type:
    /// <see cref="ServerObjectPoe2.AppearFlag"/>. The Tree of Souls' Una has no serialisation_start_flag (the Grim
    /// Tangle's has one and is there from the start) and no room line: the summon point's click brings her.</summary>
    public static readonly IReadOnlyDictionary<string, string> AppearFlags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        // The Tree of Souls' Una is a summon point's ally since 2026-12-03 (Summons): the click creates her.
        [HoodedMentorLumerius] = "Act5HoodedMentorSummonedLumerius",
        [HoodedMentorBeast] = "Act6BeastKilledJustNow",
        [PieceMentors[0].Npc] = PieceMentors[0].Summoned, [PieceMentors[1].Npc] = PieceMentors[1].Summoned,
        [PieceMentors[2].Npc] = PieceMentors[2].Summoned, [PieceMentors[3].Npc] = PieceMentors[3].Summoned,
        // Risu travels with the caravan once he is out of the Mine. Their .ot have no condition. The journal sends the player
        // back to the caravan "with the Defector" with DefectorTalkedToAtGates (QuestStates 153), and his quest talk there hides him in the Mine: with
        // Rudja's death alone (before 2026-12-29) whoever went to town first could never free him (see AppearFlagOf).
        ["Metadata/NPC/Four_Act2/RisuCaravan"] = RisuFreed,
        ["Metadata/NPC/Four_Act2/RisuCouncil"] = RisuFreed,
        // On the same cell as the altar's other half, which ends with this flag; it shows the heart from the start.
        [HeartDestroy] = HeartPlaced,
    };

    /// <summary>The flag of Risu's talk after his cage was opened.</summary>
    public const string RisuFreed = "DefectorTalkedToAtGates";

    /// <summary>Whether Risu is in the caravan only once he was freed (env <c>Game_POE2_RISU_FREED_FIRST</c>, on unless "0"); else from Rudja's death on.</summary>
    public static bool RisuFreedFirst { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RISU_FREED_FIRST") != "0";

    /// <summary>The flag of <see cref="AppearFlags"/> a type waits for, or null.</summary>
    public static string? AppearFlagOf(string type) =>
        AppearFlags.GetValueOrDefault(type) is { } flag ? flag == RisuFreed && !RisuFreedFirst ? "RudjaFoundryDefeated" : flag : null;

    /// <summary>Whether a click on the type is a quest object's use (not a dialogue).</summary>
    public static bool IsUseObject(string type) =>
        Uses.ContainsKey(type) || Summons.ContainsKey(type) || Poe2BloodBasin.IsBasin(type) || string.Equals(type, Obelisk, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a summon point can be used now: shown (visible 1) and not used (activated 0), as its client part
    /// is targetable only then (on_state_visible_1 enables it while activated is 0; on_state_activated_1 disables it),
    /// and with its <see cref="Uses"/> flags (the Grim Tangle's point: <see cref="GrimTangleSummonFlag"/>, its
    /// initial_hide 0).</summary>
    public static bool CanSummon(ServerObjectPoe2 point, IReadOnlySet<string> flags) =>
        Summons.ContainsKey(point.TypePath) && point.State("visible") is null or 1 && point.State("activated") == 0
        && (Uses.GetValueOrDefault(point.TypePath) is not { } use
            || use.Requires.All(flags.Contains) && !use.Excludes.Any(flags.Contains));

    /// <summary>A summon point used: activated 1, and its ally no longer waiting, in <see cref="Summon.State"/> 0 while
    /// it comes out of the portal (<paramref name="emerging"/>, the click) or 1 (a later entry, <see cref="Prepare"/>).</summary>
    public static (ServerObjectPoe2 Point, ServerObjectPoe2 Ally) Summoned(ServerObjectPoe2 point, ServerObjectPoe2 ally, bool emerging = false) =>
        Summons[point.TypePath] is var s && emerging && s.EmergeMs > 0
            ? (point.WithState("activated", 1), (ally with { AwaitsSummon = false }).WithState(s.State, 0))
            // Shown only transitioned (the Plaza's and the Cradle's Cedrus: create_untransitioned hides him).
            : (point.WithState("activated", 1), (ally with { AwaitsSummon = false, TransitionState = s.There == 2 ? (byte)2 : ally.TransitionState })
                .WithState(s.State, s.There));

    /// <summary>The Hooded One's release after the last stake and the end of Una's blocking there, as recorded on the official server,
    /// 28 Dec, 1.0.1 (seen once). <c>Game_POE2_TREE_TIMES=0</c>: both at once with the last stake, as until then.</summary>
    public static bool TreeTimes { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_TREE_TIMES") != "0";
    public const double ReleaseSeconds = 4.1, WayOpenSeconds = 0.8;
    public const string TreeWayOpen = "UnaWalkUnblock";

    /// <summary>Renly's tools lie by his toolbox in Ogham Village (<see cref="ToolsPlace"/>, G1_13_2) and the Blacksmith's Chest gives a
    /// rune and an orb only: recorded on the official server, 28 Dec, 1.0.1 (seen once). <c>Game_POE2_RENLYS_TOOLS=0</c>: the chest gives
    /// the tools, as until then.</summary>
    public static bool ToolsApart { get; set; } = Environment.GetEnvironmentVariable("Game_POE2_RENLYS_TOOLS") != "0";

    /// <summary>The toolbox of 1_13's blacksmith.arm: a server-made object with no click. The tools are a ground item near it.</summary>
    public const string ToolsPlace = "Metadata/Terrain/Gallows/Act1/1_13/Objects/RenlysTools";

    /// <summary>The tools at their place, for who has not had them. Shown within the reach of the objects sent before enter area; the
    /// official server showed them when she came near.</summary>
    public static IEnumerable<Trigger> ToolsTriggers(IEnumerable<Poe2Areas.PlacedObject> objects) =>
        !ToolsApart ? [] : objects.Where(o => string.Equals(o.Type, ToolsPlace, StringComparison.OrdinalIgnoreCase)).DistinctBy(o => (o.X, o.Y))
            .Select(o => new Trigger(o.X, o.Y, Protocol.Instance.InstanceSessionPoe2.EnterAreaReach, [], ["CraftingBenchToolsHeld", BenchToolsUsed], [], BenchTools, Lies: true));

    /// <summary>The flags that follow once a use's flags are set: the third stake releases the Hooded One.</summary>
    public static IReadOnlyList<string> AfterUse(IReadOnlySet<string> flags) =>
        SpikedFlags.All(flags.Contains) && !flags.Contains("TreeOfSoulsMentorReleased") ? ["TreeOfSoulsMentorReleased"] : [];

    /// <summary>The Runed Artifact the next obelisk gives (its index in <see cref="Runes"/>): the first one the character
    /// has not <paramref name="had"/>, or -1. The journal counts the artifacts, not the obelisks, in any combination
    /// (QuestStates 28-34, "Collect the 2 remaining ...", by TreeOfSoulsRedValeRunesPickedUp1-3).</summary>
    public static int NextRune(Func<string, bool> had) => Array.FindIndex(Runes, r => !had(r));

    /// <summary>The k-th obelisk activated (0-based): activate 1, quest_drop 1 (the first) or 2, unclickable 1,
    /// transitioned (QuestChestBase.ot's on_transition opens it).</summary>
    public static ServerObjectPoe2 ObeliskUsed(ServerObjectPoe2 o, int k) =>
        o.WithState("activate", 1).WithState("quest_drop", k == 0 ? 1 : 2).WithState("unclickable", 1) with { TransitionState = 2 };

    /// <summary>The Red Vale's boss (MonsterVarieties 278), whom the last obelisk calls.</summary>
    public const string RustKing = "Metadata/Monsters/RustKing/TheRustKingBoss";

    /// <summary>The room point beside each obelisk (1_5 encounter_N.arm) where he stands: the object its type file turns
    /// into him (preload_monster_variety TheRustKingBoss, emerge_01, his RustKingEmerge line).</summary>
    public const string RustKingSpot = "Metadata/Terrain/Gallows/Act1/1_5/Objects/TheRustKingInert";

    public const string RustKingSlain = "TreeOfSoulsRedValeBossSlain";

    /// <summary>The last obelisk activated: its Rune of Power waits for the Rust King's death (QuestStates 26: "Destroy
    /// the Rust King guarding the final Rune of Power").</summary>
    public static ServerObjectPoe2 ObeliskGuarded(ServerObjectPoe2 o) => o.WithState("activate", 1).WithState("unclickable", 1);

    /// <summary>The area's objects as created for the character: as many obelisks used as it has had Runed Artifacts
    /// (<see cref="Poe2Quests.HadItem"/>; one left on the ground does not count, so its obelisk gives it again), and
    /// the allies of the summon points whose flag the character has (Finn in the Hunting Grounds, summoned on an earlier
    /// entry and still there until he has spoken: <see cref="GoneFlags"/>).</summary>
    public static ServerObjectPoe2[] Prepare(ServerObjectPoe2[] objects, IReadOnlySet<string> flags, Poe2Quests quests)
    {
        Poe2BloodBasin.Prepare(objects, flags, quests);
        int done = Runes.Count(r => quests.HadItem(r, flags)), k = 0;
        for (int i = 0; i < objects.Length && k < done; i++)
            if (string.Equals(objects[i].TypePath, Obelisk, StringComparison.OrdinalIgnoreCase)) objects[i] = ObeliskUsed(objects[i], k++);
        for (int i = 0; i < objects.Length; i++)
        {
            if (Summons.GetValueOrDefault(objects[i].TypePath) is not { Flag: { } flag } || !flags.Contains(flag)) continue;
            int ally = AllyOf(objects, i);
            if (ally >= 0) (objects[i], objects[ally]) = Summoned(objects[i], objects[ally]);
        }
        return objects;
    }

    /// <summary>A quest chest: its item, the flags opening it sets, the flags that mean its item was had already, and
    /// whether it gives nothing else (QuestChest.ot drop_slots 0).</summary>
    public sealed record QuestChest(string? Drop, string[] Flags, string[] DoneFlags, bool NoLoot);

    public const string CradleLibrary = "Metadata/Terrain/Gallows/Act5/5_13/Objects/LibraryScrollChest";
    public const string CradleScroll = "Metadata/Items/QuestItems/Gallows/Act5/CradleScroll";
    public const string SirenRoom = "Metadata/Terrain/Gallows/Act4/4_3_2/Objects/";
    public const string SirenShell = SirenRoom + "SirenCaveShellChest";
    public const string SirenPearl = "Metadata/Items/QuestItems/Gallows/Act4/SirenPearl";

    // The room places a controller, absent from Chests. Only its placement uses a clickable Karui chest.
    // Keep the source id for the quest and never turn ordinary Karui chests or egg pods into quest chests.
    public static string ChestTemplate(string placement) => placement.Equals(SirenShell, StringComparison.OrdinalIgnoreCase)
        ? "Metadata/Chests/KaruiChest_01_Redwood" : placement;

    public static readonly IReadOnlyDictionary<string, QuestChest> Chests = new Dictionary<string, QuestChest>(StringComparer.OrdinalIgnoreCase)
    {
        // UnaLuteSeenLute is not "done": QuestStates 66 "You have spotted Una's lute ... Retrieve it for her", and
        // Lutebox.ot shows the box open only with UnaLuteQuestDeliveredLute.
        // Only using the Twilight Doctrine completes the library marker. Opening its chest or carrying it does not.
        [CradleLibrary] = new(CradleScroll, [], ["Act5CradleLibraryScrollHeld", "Act5CradleLibraryScrollUsed"], true),
        [SirenShell] = new(SirenPearl, [], ["Act4SirenPearlHeld", "Act4SirenPearlGiven", "Act4SirenPearlRewardTaken"], true),
        [RafeStash] = new(null, ["A5CisternRafeStashLooted", "Act5PrisonerSuppliesQuestComplete"],
            ["A5CisternRafeStashLooted", "Act5PrisonerSuppliesQuestComplete"], false),
        [Lutebox] = new("Metadata/Items/QuestItems/Gallows/Act1/Lute", ["UnaLuteSeenLute"],
            ["UnaLuteQuestHaveLute", "UnaLuteQuestDeliveredLute"], true),
        [BlacksmithChest] = new(null, [], [], false),   // what it gives: Poe2GemRewards
        [DaggerChest] = new("Metadata/Items/QuestItems/Gallows/Act3/AggoratDagger", [], ["AggoratDaggerHeld", "AggoratDaggerUsed", HeartDestroyed], false),
        // The corpse of the Venom Crypts: QuestStates 299 "Search it" and 298 "Pick up the Corpse-snake Venom". That it is seen is set
        // with the opening: no object of the room is a marker for it.
        [SnakeCorpse] = new("Metadata/Items/QuestItems/Gallows/Act3/SnakeLadyPotion", ["CrazySnakeLadySeen", "CrazySnakeLadyChestOpened"],
            ["CrazySnakeLadyPotionAcquired", "CrazySnakeLadyPotionDelivered"], true),
        // The corpses at the towers of Deshar (QuestStates 199 "Check the base of each tower"; four in the level): the .ot hides each
        // with SuicideNoteHeld and SuicideNoteDelivered (questitemheldhide, questdonehide), and its Chests row drops nothing of its
        // own. That the first one searched has the letter is ours: no file tells them apart.
        [DesharCorpse] = new(FinalLetter, [], ["SuicideNoteHeld", "SuicideNoteUnavailable", "SuicideNoteDelivered"], true),
        // The Runeseeker's four torn maps: each .ot shows its body open with that piece held or used.
        [MapPiece + "1"] = OfMapPiece(1), [MapPiece + "2"] = OfMapPiece(2), [MapPiece + "3"] = OfMapPiece(3), [MapPiece + "4"] = OfMapPiece(4),
    };

    public const string SnakeCorpse = "Metadata/Chests/QuestChests/SnakePit/SnakeLadyPotionChest";

    /// <summary>The four Fallen Dekhara of Deshar (G2_8) and the Final Letter on one of them, for which Shambrin gives a Book of Specialisation.</summary>
    public const string DesharCorpse = "Metadata/Chests/SpireCorpseChest", FinalLetter = "Metadata/Items/QuestItems/Gallows/Act2/SuicideNote";

    const string MapPiece = "Metadata/Chests/QuestChests/IslandMap/IslandMapFragment0";
    static QuestChest OfMapPiece(int n) => new($"Metadata/Items/QuestItems/Gallows/Act4/MapFragment{n}", [], [$"Act4MapFragment{n}Held", $"Act4MapFragment{n}Used"], true);

    /// <summary>The server-only places of a quest chest: each .ot's Preload names the chest it makes. The Isle of Kin and Kedge
    /// Bay have pieces 1 and 2 as chests; Whakapanu Island's room map_piece_01 and Shrike Island's nest have these.</summary>
    public static readonly IReadOnlyDictionary<string, string> ChestSpawners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Metadata/Terrain/Gallows/Act4/4_3_1/Objects/MapPieceChestSpawner"] = MapPiece + "3",
        ["Metadata/Terrain/Gallows/Act4/4_7/Objects/MapPieceNest"] = MapPiece + "4",
        [RafeStash + "Controller"] = RafeStash,
    };

    /// <summary>The quest chests a level places, as points, as objects or by a spawner: each with its chest type.</summary>
    public static IEnumerable<Poe2Areas.PlacedObject> ChestsIn(IEnumerable<Poe2Areas.PlacedObject> placed) =>
        placed.Select(o => ChestSpawners.TryGetValue(o.Type, out var chest) ? o with { Type = chest, Model = null } : o)
            .Where(o => Chests.ContainsKey(o.Type)).DistinctBy(o => (o.Type, o.X, o.Y));

    /// <summary>A quest chest of its chests.json type at a named point, opened when the character is past it.</summary>
    public static ChestObjectPoe2 ChestOf(Poe2Chests.ChestType type, int x, int y, float rotation, IReadOnlySet<string> flags, Random random, string? placement = null)
    {
        var q = !ToolsApart && string.Equals(type.Id, BlacksmithChest, StringComparison.OrdinalIgnoreCase)
            ? new QuestChest(BenchTools, [], ["CraftingBenchToolsHeld", BenchToolsUsed], false) : Chests[placement ?? type.Id];
        var chest = Poe2Chests.Of(type, x, y, rotation, null, Poe2Chests.RarityOf(type, random)) with
        {
            QuestDrop = q.Drop, QuestFlags = q.Flags, NoLoot = q.NoLoot,
        };
        // Its rule states follow the flags (the Lute Box's open 1 once the lute is delivered: shown open, untargetable).
        return (q.DoneFlags.Any(flags.Contains) ? chest.Open() : chest).ForFlags(flags);
    }

    /// <summary>A place that sets flags once the player comes within <paramref name="Radius"/> cells holding every
    /// <paramref name="Requires"/> flag and no <paramref name="Excludes"/> one, and drops <paramref name="Drop"/> there
    /// (an item type, unless the character has had it). <paramref name="Later"/>: a flag it sets that many seconds after.
    /// <paramref name="Lies"/>: the item lies there already and does not fall.</summary>
    public sealed record Trigger(int X, int Y, int Radius, string[] Requires, string[] Excludes, string[] Sets, string? Drop = null,
        (string Flag, double Seconds)? Later = null, bool Lies = false);

    /// <summary>The memorial gate's trigger at each of its blockers.</summary>
    public static IEnumerable<Trigger> GateTriggers(IReadOnlyList<Poe2Areas.PlacedObject> objects) =>
        objects.Where(o => string.Equals(o.Type, GateBlocker, StringComparison.OrdinalIgnoreCase))
            .Select(o => new Trigger(o.X, o.Y, GateRadius, ["GraveyardKey1Held", "GraveyardKey2Held"], ["GraveyardKeysUsed"],
                ["GraveyardKeysUsed", "BitterGuyGraveyardGateOpened"]));

    public const int GateRadius = 20, BossSkipRadius = 25;

    /// <summary>Without the boss framework (<c>Game_POE2_QUEST_KILLS=1</c>): reaching an Act 1 boss's spot sets its seen and
    /// kill flags and drops its quest item, the fight skipped.</summary>
    public static Trigger? BossSkip(int x, int y, IReadOnlyList<string> killFlags, string? drop) =>
        killFlags.Count == 0 ? null
        : new Trigger(x, y, BossSkipRadius, [], [killFlags[0]], [.. Poe2QuestTriggers.SeenFor(killFlags), .. killFlags], drop);
}

/// <summary>
/// The client's screen table (build 26744644, 84 24-byte entries from <c>0x142f6a750</c>, CharacterPassiveTreeScreen's at
/// <c>0x142f6a900</c>: a UTF-16 name, its length and the S→C 0x98 kind; wave 102, the whole table since 2026-12-01): what an
/// NPCTalk script's <c>SendOpenScreen( Name, n )</c> opens (Alva's HideoutSelectionWindow 0x1e, Doryani's AtlasPassiveTreeScreen 0x0d).
/// </summary>
public static class Poe2Screens
{
    public static readonly IReadOnlyDictionary<string, byte> Kinds = new Dictionary<string, byte>(StringComparer.Ordinal)
    {
        ["AdvanceCraftingBenchWindow"] = 0x2c, ["ArchonOfCorruption"] = 0x54,
        ["AscendancyClassSelectorWindow"] = 0x08, ["AsyncTradeStashWindow"] = 0x49, ["AtlasPassiveTreeScreen"] = 0x0d,
        ["AtlasScreen"] = 0x0f, ["BattlePassWindow"] = 0x36, ["BestiaryAltar"] = 0x13,
        ["BestiaryEncounterScreen"] = 0x12, ["BestiaryScreen"] = 0x11, ["BetrayalChoiceWindow"] = 0x1c,
        ["BetrayalSafehouseBYOCraftingWindow"] = 0x1f, ["BetrayalSafehouseCraftingSpreeWindow"] = 0x20,
        ["BetrayalSafehouseStealItemWindow"] = 0x21, ["BetrayalTraitorsWindow"] = 0x1b, ["BrequelExchange"] = 0x4e,
        ["BrequelSkillTree"] = 0x4d, ["CadiroOfferScreen"] = 0x06, ["CharacterPassiveTreeScreen"] = 0x41,
        ["CheckpointScreen"] = 0x2a, ["CorruptionRewardWindow"] = 0x43, ["CosmeticsEquipScreen"] = 0x3d,
        ["CurrencyExchangeWindow"] = 0x44, ["DarkshrineScreen"] = 0x0c, ["DelveMapScreen"] = 0x18,
        ["DelveUpgradeScreen"] = 0x19, ["DexCraftingBench"] = 0x27, ["DexIntCraftingBench"] = 0x28,
        ["DivinationWindow"] = 0x0a, ["EventsScreen"] = 0x09, ["Expedition2RemnantWindow"] = 0x4c,
        ["ExpeditionMapWindow"] = 0x34, ["ExpeditionStorageWindow"] = 0x35, ["GemRecycling"] = 0x57, ["GraphicalItemExchange"] = 0x52,
        ["GuildScreen"] = 0x03, ["GuildStashScreen"] = 0x02, ["HarvestCraftingBench"] = 0x32,
        ["HeistBlueprint"] = 0x2e, ["HeistMission"] = 0x2d, ["HeistNPCInventory"] = 0x2f,
        ["HeistStorageWindow"] = 0x30, ["HideoutItemDisplayCaseWindow"] = 0x3f, ["HideoutMapDeviceScreen"] = 0x23,
        ["HideoutSelectionWindow"] = 0x1e, ["Incursion2DoctorBenchWindow"] = 0x4b,
        ["IncursionCorruptionWindow"] = 0x16, ["IncursionGemWindow"] = 0x17, ["IncursionSacrificeWindow"] = 0x15,
        ["IncursionTempleBlueprintWindow"] = 0x14, ["InstillingWindow"] = 0x22, ["IntCraftingBench"] = 0x29,
        ["InventoryScreen"] = 0x0e, ["KiracMissionUI"] = 0x1a, ["LoreweaveExchange"] = 0x4f,
        ["MapDeviceScreen"] = 0x05, ["MemoryLinesMapDeviceScreen"] = 0x39, ["PVPScreen"] = 0x0b,
        ["PantheonScreen"] = 0x10, ["PublicPartiesScreen"] = 0x04, ["RecipeBenchWindow"] = 0x45,
        ["RecombinatorWindow"] = 0x48, ["RelicAtlar"] = 0x3a, ["RelicCraftingAtlar"] = 0x3e, ["RelicStorage"] = 0x3c,
        ["RitualRewardsDisplay"] = 0x31, ["SalvageWindow"] = 0x47, ["SanctumMapWindow"] = 0x3b,
        ["SentinelSkillsUI"] = 0x37, ["SentinelStorageUI"] = 0x38, ["ShopWishlistScreen"] = 0x4a,
        ["SkillGemCrafting"] = 0x40, ["SkillGemPanel"] = 0x46, ["StashScreen"] = 0x01, ["StrCraftingBench"] = 0x24,
        ["StrDexCraftingBench"] = 0x25, ["StrIntCraftingBench"] = 0x26, ["TalismanWindow"] = 0x07,
        ["UltimatumKeyWindow"] = 0x42, ["UltimatumRewardWindow"] = 0x33, ["UnifiedCraftingBench"] = 0x2b,
        ["UnveilingWindow"] = 0x1d, ["VerisiumCraftingWindow"] = 0x51, ["VerisiumSmithingWindow"] = 0x50,
        ["WaypointScreen"] = 0x00,
    };

    /// <summary>The 0x98 kind and first u32s of a script's <c>SendOpenScreen( CharacterPassiveTreeScreen, 1 )</c> (the
    /// Hooded One's RespecPassivePoints: the tree in refund mode) or <c>SendOpenScreen( WaypointScreen, this, 3 )</c> (Makoru's
    /// Set Sail: the World panel's mode, <see cref="Protocol.Instance.InstanceWaypointsPoe2.CaravanMode"/>), or null.
    /// <paramref name="self"/>: the object id of who speaks (<c>this</c>, <c>GetObjectId()</c>).</summary>
    public static (byte Kind, uint A, uint B, uint C)? Parse(string? script, uint self = 0)
    {
        var m = System.Text.RegularExpressions.Regex.Match(script ?? "",
            @"SendOpenScreen\(\s*(\w+)(?:\s*,\s*(\d+|this|GetObjectId\(\)))*\s*\)");
        if (!m.Success || !Kinds.TryGetValue(m.Groups[1].Value, out byte kind)) return null;
        uint[] a = [.. m.Groups[2].Captures.Select(c => char.IsDigit(c.Value[0]) ? uint.Parse(c.Value) : self), 0, 0, 0];
        return (kind, a[0], a[1], a[2]);
    }
}
